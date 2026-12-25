using Shardwell.Core.Format;
using Shardwell.Core.Storage;

namespace Shardwell.Core.Engine;

public sealed record PruneResult(
    int KeptPacks,
    int RewrittenPacks,
    int DeletedPacks,
    int AbandonedPacks,
    long BytesBefore,
    long BytesAfter);

public static class Prune
{
    private const double DefaultWasteLimit = 0.1;

    public static PruneResult Run(Repository repository, bool dryRun = false, double wasteLimit = DefaultWasteLimit, CancellationToken cancellation = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(wasteLimit, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(wasteLimit, 1);
        using var session = repository.OpenForWriting();
        var used = new UsageScan(session, cancellation).FindUsedBlobs();
        return new PruneRun(session, used, wasteLimit, cancellation).Execute(dryRun);
    }

    public static int RebuildIndex(Repository repository, CancellationToken cancellation = default)
    {
        using var session = repository.OpenForWriting();
        var packs = new List<PackRecord>();
        foreach (var id in session.Store.List(ObjectKind.Pack))
        {
            cancellation.ThrowIfCancellationRequested();
            using var reader = new PackReader(session.Store, repository.Keys, id);
            packs.Add(reader.ReadRecord());
        }

        var previous = session.Store.List(ObjectKind.Index);
        SealedObjects.Write(session.Store, repository.Keys, ObjectKind.Index, new IndexDocument(previous, packs).Encode());
        foreach (var id in previous)
        {
            session.Store.Delete(ObjectKind.Index, id);
        }

        return packs.Count;
    }
}

internal sealed class UsageScan(RepositorySession session, CancellationToken cancellation)
{
    private readonly HashSet<Id256> used = [];

    public HashSet<Id256> FindUsedBlobs()
    {
        foreach (var snapshot in session.ListSnapshots())
        {
            Visit(snapshot.Document.Tree, 0);
        }

        return used;
    }

    private void Visit(Id256 treeId, int depth)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!used.Add(treeId))
        {
            return;
        }

        if (depth > RepositorySession.MaximumDepth)
        {
            throw new ShardwellException("A snapshot is nested too deeply to prune safely.");
        }

        foreach (var entry in session.Blobs.ReadTree(treeId).Entries)
        {
            foreach (var chunk in entry.Chunks ?? [])
            {
                RequireAvailable(chunk);
                used.Add(chunk);
            }

            if (entry.Tree is { } child)
            {
                Visit(child, depth + 1);
            }
        }
    }

    private void RequireAvailable(Id256 chunk)
    {
        if (!session.Index.Contains(chunk))
        {
            throw new ShardwellException("A snapshot needs data that is missing, so nothing was pruned. Run 'verify' to see what is affected.");
        }
    }
}

internal sealed class PruneRun(RepositorySession session, HashSet<Id256> used, double wasteLimit, CancellationToken cancellation)
{
    private readonly BlobIndex index = session.Index;

    public PruneResult Execute(bool dryRun)
    {
        var keep = new List<PackRecord>();
        var rewrite = new List<PackRecord>();
        var remove = new List<PackRecord>();
        for (var position = 0; position < index.Packs.Count; position++)
        {
            var wasted = WastedShare(position);
            (wasted >= 1 ? remove : wasted > wasteLimit ? rewrite : keep).Add(index.Packs[position]);
        }

        var known = index.Packs.Select(pack => pack.Id).ToHashSet();
        var abandoned = session.Store.List(ObjectKind.Pack).Where(id => !known.Contains(id)).ToList();
        var before = index.Packs.Sum(pack => pack.FileSize) + abandoned.Sum(id => session.Store.SizeOf(ObjectKind.Pack, id) ?? 0);
        var after = keep.Sum(pack => pack.FileSize) + rewrite.Sum(UsedBytes);
        if (!dryRun)
        {
            after = Apply(keep, rewrite, remove, abandoned);
        }

        return new PruneResult(keep.Count, rewrite.Count, remove.Count, abandoned.Count, before, after);
    }

    private long Apply(List<PackRecord> keep, List<PackRecord> rewrite, List<PackRecord> remove, List<Id256> abandoned)
    {
        session.Store.DeleteStagingLeftovers();
        var bytes = keep.Sum(pack => pack.FileSize);
        var indexChanges = rewrite.Count > 0 || remove.Count > 0 || index.UnavailablePacks.Count > 0 || index.IndexIds.Count > 1;
        if (indexChanges)
        {
            bytes += RewriteInto(keep, rewrite);
            foreach (var id in index.IndexIds)
            {
                session.Store.Delete(ObjectKind.Index, id);
            }
        }

        foreach (var id in index.SupersededIds)
        {
            session.Store.Delete(ObjectKind.Index, id);
        }

        foreach (var id in rewrite.Concat(remove).Select(pack => pack.Id).Concat(abandoned))
        {
            session.Store.Delete(ObjectKind.Pack, id);
        }

        return bytes;
    }

    private long RewriteInto(List<PackRecord> keep, List<PackRecord> rewrite)
    {
        var replaced = index.IndexIds.Concat(index.SupersededIds).ToList();
        using var writer = new BlobWriter(session.Store, session.Repository.Keys, index, session.Repository.Config.PackTarget, replaced, keep);
        foreach (var pack in rewrite)
        {
            foreach (var entry in pack.Entries.Where(entry => used.Contains(entry.Id) && IsChosenCopy(entry.Id, pack.Id)))
            {
                cancellation.ThrowIfCancellationRequested();
                writer.Copy(entry, session.Blobs.Read(entry.Kind, entry.Id));
            }
        }

        writer.Complete();
        session.Blobs.Dispose();
        return writer.AddedBytes;
    }

    private double WastedShare(int packPosition)
    {
        var pack = index.Packs[packPosition];
        var usedBytes = UsedBytes(pack);
        return usedBytes == 0 ? 1 : 1 - ((double)usedBytes / pack.BlobBytes);
    }

    private long UsedBytes(PackRecord pack) =>
        pack.Entries.Where(entry => used.Contains(entry.Id) && IsChosenCopy(entry.Id, pack.Id)).Sum(entry => (long)entry.SealedLength);

    private bool IsChosenCopy(Id256 blob, Id256 pack) =>
        index.TryLocate(blob, out var location) && index.PackIdAt(location) == pack;
}
