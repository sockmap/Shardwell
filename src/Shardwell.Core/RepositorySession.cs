using Shardwell.Core.Format;
using Shardwell.Core.Storage;

namespace Shardwell.Core;

public sealed record Snapshot(Id256 Id, SnapshotDocument Document);

public sealed record RepositoryStatistics(int Snapshots, long LogicalBytes, long UniqueBytes, long StoredBytes, int Packs, int Chunks);

public sealed class RepositorySession : IDisposable
{
    public const int MaximumDepth = 1000;
    private const int MinimumPrefix = 4;

    private readonly IDisposable heldLock;
    private BlobReader? blobs;

    internal RepositorySession(Repository repository, IDisposable heldLock)
    {
        Repository = repository;
        this.heldLock = heldLock;
    }

    internal Repository Repository { get; }

    internal ObjectStore Store => Repository.Store;

    internal BlobReader Blobs => blobs ??= new BlobReader(Store, Repository.Keys, LoadIndex());

    internal BlobIndex Index => Blobs.Index;

    public IReadOnlyList<Snapshot> ListSnapshots() =>
        Store.List(ObjectKind.Snapshot).Select(ReadSnapshot).OrderBy(snapshot => snapshot.Document.Created).ThenBy(snapshot => snapshot.Id).ToList();

    public Snapshot FindSnapshot(string reference)
    {
        if (reference == "latest")
        {
            return ListSnapshots() is [.., var latest] ? latest : throw new ShardwellException("The repository has no snapshots yet.");
        }

        var matches = reference.Length < MinimumPrefix
            ? []
            : Store.List(ObjectKind.Snapshot).Where(id => id.ToString().StartsWith(reference, StringComparison.OrdinalIgnoreCase)).ToList();
        return matches.Count switch
        {
            1 => ReadSnapshot(matches[0]),
            0 => throw new ShardwellException($"No snapshot matches '{reference}'. Use 'latest' or at least {MinimumPrefix} characters of an id."),
            _ => throw new ShardwellException($"'{reference}' matches {matches.Count} snapshots. Use more characters of the id."),
        };
    }

    public IReadOnlyList<TreeEntry> ListFolder(Snapshot snapshot, string path)
    {
        var tree = Blobs.ReadTree(snapshot.Document.Tree);
        foreach (var part in SnapshotPath.Split(path))
        {
            var next = tree.Entries.FirstOrDefault(entry => entry.Name == part);
            tree = next?.Tree is { } id
                ? Blobs.ReadTree(id)
                : throw new ShardwellException($"'{path}' is not a folder in this snapshot.");
        }

        return tree.Entries;
    }

    public RepositoryStatistics Measure()
    {
        var snapshots = ListSnapshots();
        var entries = Index.Packs.SelectMany(pack => pack.Entries).ToList();
        return new RepositoryStatistics(
            snapshots.Count,
            snapshots.Sum(snapshot => snapshot.Document.Totals.Bytes),
            entries.Where(entry => entry.Kind == BlobKind.Data).Sum(entry => (long)entry.RawLength),
            Index.Packs.Sum(pack => pack.FileSize),
            Index.Packs.Count,
            entries.Count(entry => entry.Kind == BlobKind.Data));
    }

    public void Dispose()
    {
        blobs?.Dispose();
        heldLock.Dispose();
    }

    internal Snapshot ReadSnapshot(Id256 id) =>
        new(id, DocumentCodec.DecodeSnapshot(SealedObjects.Read(Store, Repository.Keys, ObjectKind.Snapshot, id), $"snapshot {id}"));

    internal IndexDocument ReadIndexDocument(Id256 id) =>
        IndexDocument.Decode(SealedObjects.Read(Store, Repository.Keys, ObjectKind.Index, id), $"index {id}");

    internal void UseIndex(BlobIndex index)
    {
        blobs?.Dispose();
        blobs = new BlobReader(Store, Repository.Keys, index);
    }

    private BlobIndex LoadIndex() => BlobIndex.Load(Store, Store.List(ObjectKind.Index).ToDictionary(id => id, ReadIndexDocument));
}
