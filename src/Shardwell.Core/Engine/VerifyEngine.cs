using System.Collections.Concurrent;
using Shardwell.Core.Format;
using Shardwell.Core.Storage;

namespace Shardwell.Core.Engine;

public sealed record VerifyProblem(string Item, string Reason);

public sealed record AffectedPath(string Snapshot, string Path);

public sealed record VerifyProgress(int Packs, int TotalPacks, long Bytes);

public sealed record VerifyReport(
    bool ReadAllData,
    int Snapshots,
    int Packs,
    long Chunks,
    long BytesChecked,
    int UnreferencedPacks,
    IReadOnlyList<VerifyProblem> Problems,
    IReadOnlyList<AffectedPath> AffectedPaths)
{
    public bool IsHealthy => Problems.Count == 0;
}

public static class Verify
{
    public static VerifyReport Run(Repository repository, bool readAllData, IProgress<VerifyProgress>? progress = null, CancellationToken cancellation = default)
    {
        using var session = repository.OpenForReading();
        return new VerifyRun(session, readAllData, progress, cancellation).Execute();
    }
}

internal sealed class VerifyRun(RepositorySession session, bool readAllData, IProgress<VerifyProgress>? progress, CancellationToken cancellation)
{
    private const int MaximumAffectedPaths = 1000;
    private const int ParallelReads = 4;

    private readonly ConcurrentQueue<VerifyProblem> problems = new();
    private readonly ConcurrentDictionary<Id256, bool> damagedBlobs = new();
    private readonly Dictionary<Id256, bool> treeHealth = [];
    private readonly List<AffectedPath> affectedPaths = [];
    private long bytesChecked;
    private int packsChecked;

    public VerifyReport Execute()
    {
        Guard(() => RepositoryConfig.Decode(session.Store.ReadConfig()));
        var index = LoadIndex();
        session.UseIndex(index);
        CheckPacks(index);
        var snapshots = session.Store.List(ObjectKind.Snapshot);
        foreach (var id in snapshots)
        {
            cancellation.ThrowIfCancellationRequested();
            Guard(() => CheckSnapshot(session.ReadSnapshot(id)));
        }

        var known = index.Packs.Concat(index.UnavailablePacks).Select(pack => pack.Id).ToHashSet();
        return new VerifyReport(
            readAllData,
            snapshots.Count,
            index.Packs.Count,
            index.Packs.Sum(pack => (long)pack.Entries.Count),
            bytesChecked,
            session.Store.List(ObjectKind.Pack).Count(id => !known.Contains(id)),
            problems.OrderBy(problem => problem.Item, StringComparer.Ordinal).ToList(),
            affectedPaths);
    }

    private BlobIndex LoadIndex()
    {
        var documents = new Dictionary<Id256, IndexDocument>();
        foreach (var id in session.Store.List(ObjectKind.Index))
        {
            Guard(() => documents.Add(id, session.ReadIndexDocument(id)));
        }

        var index = BlobIndex.Load(session.Store, documents);
        foreach (var pack in index.UnavailablePacks)
        {
            problems.Enqueue(new VerifyProblem($"pack {pack.Id}", "the file is missing or has the wrong size"));
        }

        return index;
    }

    private void CheckPacks(BlobIndex index)
    {
        var options = new ParallelOptions { MaxDegreeOfParallelism = ParallelReads, CancellationToken = cancellation };
        Parallel.ForEach(index.Packs, options, pack =>
        {
            Guard(() => CheckPack(pack));
            progress?.Report(new VerifyProgress(Interlocked.Increment(ref packsChecked), index.Packs.Count, Interlocked.Read(ref bytesChecked)));
        });
    }

    private void CheckPack(PackRecord expected)
    {
        using var reader = new PackReader(session.Store, session.Repository.Keys, expected.Id);
        Guard(() =>
        {
            if (!reader.ReadRecord().Entries.SequenceEqual(expected.Entries))
            {
                throw new DamagedObjectException($"pack {expected.Id}", "its own footer and the index disagree");
            }
        });
        if (readAllData)
        {
            CheckBlobs(reader, expected);
        }
    }

    private void CheckBlobs(PackReader reader, PackRecord pack)
    {
        long offset = ObjectHeader.Size;
        for (var position = 0; position < pack.Entries.Count; position++)
        {
            cancellation.ThrowIfCancellationRequested();
            var entry = pack.Entries[position];
            var intact = Guard(() => reader.ReadBlob(entry, position, offset));
            if (!intact)
            {
                damagedBlobs.TryAdd(entry.Id, true);
            }

            offset += entry.SealedLength;
            Interlocked.Add(ref bytesChecked, entry.SealedLength);
        }
    }

    private void CheckSnapshot(Snapshot snapshot)
    {
        if (!IsTreeHealthy(snapshot.Document.Tree, 0))
        {
            problems.Enqueue(new VerifyProblem($"snapshot {snapshot.Id}", "some of its files or folders cannot be restored"));
            CollectAffected(snapshot, snapshot.Document.Tree, "");
        }
    }

    private bool IsTreeHealthy(Id256 id, int depth)
    {
        if (treeHealth.TryGetValue(id, out var known))
        {
            return known;
        }

        cancellation.ThrowIfCancellationRequested();
        var healthy = depth <= RepositorySession.MaximumDepth && TryReadTree(id, out var tree) && AreEntriesHealthy(tree, depth);
        treeHealth[id] = healthy;
        return healthy;
    }

    private bool AreEntriesHealthy(TreeDocument tree, int depth)
    {
        var healthy = true;
        foreach (var entry in tree.Entries)
        {
            healthy &= entry.Kind != EntryKind.Directory || IsTreeHealthy(entry.Tree!.Value, depth + 1);
            healthy &= entry.Kind != EntryKind.File || IsFileHealthy(entry);
        }

        return healthy;
    }

    private bool IsFileHealthy(TreeEntry file)
    {
        long size = 0;
        foreach (var chunk in file.Chunks ?? [])
        {
            if (damagedBlobs.ContainsKey(chunk) || !session.Index.TryLocate(chunk, out var location))
            {
                return false;
            }

            size += session.Index.EntryAt(location).RawLength;
        }

        return size == file.Size;
    }

    private void CollectAffected(Snapshot snapshot, Id256 treeId, string path)
    {
        if (!TryReadTree(treeId, out var tree))
        {
            AddAffected(snapshot, path.Length == 0 ? "/" : path);
            return;
        }

        foreach (var entry in tree.Entries)
        {
            var entryPath = SnapshotPath.Join(path, entry.Name);
            if (entry.Kind == EntryKind.Directory && !treeHealth[entry.Tree!.Value])
            {
                CollectAffected(snapshot, entry.Tree.Value, entryPath);
            }
            else if (entry.Kind == EntryKind.File && !IsFileHealthy(entry))
            {
                AddAffected(snapshot, entryPath);
            }
        }
    }

    private void AddAffected(Snapshot snapshot, string path)
    {
        if (affectedPaths.Count < MaximumAffectedPaths)
        {
            affectedPaths.Add(new AffectedPath(snapshot.Id.ToString(), path));
        }
    }

    private bool TryReadTree(Id256 id, out TreeDocument tree)
    {
        try
        {
            tree = session.Blobs.ReadTree(id);
            return true;
        }
        catch (Exception exception) when (IsDamage(exception))
        {
            tree = new TreeDocument([]);
            return false;
        }
    }

    private bool Guard(Action check)
    {
        try
        {
            check();
            return true;
        }
        catch (DamagedObjectException exception)
        {
            problems.Enqueue(new VerifyProblem(exception.ObjectName, exception.Reason));
            return false;
        }
        catch (Exception exception) when (IsDamage(exception))
        {
            problems.Enqueue(new VerifyProblem("storage", exception.Message));
            return false;
        }
    }

    private static bool IsDamage(Exception exception) =>
        exception is DamagedObjectException or IOException or UnauthorizedAccessException;
}
