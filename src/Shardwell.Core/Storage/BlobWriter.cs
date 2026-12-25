using System.Buffers;
using Shardwell.Core.Cryptography;
using Shardwell.Core.Format;

namespace Shardwell.Core.Storage;

internal sealed class BlobWriter : IDisposable
{
    private const int PacksPerIndex = 64;
    private static readonly int WorkerCount = Math.Clamp(Environment.ProcessorCount / 4, 1, 6);

    private readonly ObjectStore store;
    private readonly DataKeys keys;
    private readonly BlobIndex index;
    private readonly int packTarget;
    private readonly IReadOnlyList<Id256> supersedes;
    private readonly HashSet<Id256> added = [];
    private readonly Dictionary<BlobKind, PackWriter> openPacks = [];
    private readonly List<PackRecord> unindexedPacks = [];
    private readonly List<PackRecord> carriedPacks;
    private readonly SemaphoreSlim slots = new(WorkerCount);
    private readonly object gate = new();
    private Exception? failure;
    private long addedBytes;

    public BlobWriter(ObjectStore store, DataKeys keys, BlobIndex index, int packTarget)
        : this(store, keys, index, packTarget, [], [])
    {
    }

    public BlobWriter(
        ObjectStore store,
        DataKeys keys,
        BlobIndex index,
        int packTarget,
        IReadOnlyList<Id256> supersedes,
        IEnumerable<PackRecord> carriedPacks)
    {
        this.store = store;
        this.keys = keys;
        this.index = index;
        this.packTarget = packTarget;
        this.supersedes = supersedes;
        this.carriedPacks = [.. carriedPacks];
    }

    public long AddedBytes => Interlocked.Read(ref addedBytes);

    private bool ReplacesIndexes => supersedes.Count > 0;

    public Id256 Add(BlobKind kind, ReadOnlySpan<byte> content)
    {
        ThrowIfFailed();
        if (content.Length > PackLayout.MaximumRawLength)
        {
            throw new ShardwellException("A single folder or file is too large for this repository format.");
        }

        var id = keys.Identify(kind, content);
        if (!index.Contains(id) && added.Add(id))
        {
            Schedule(kind, id, content);
        }

        return id;
    }

    public void Copy(PackEntry entry, ReadOnlySpan<byte> content)
    {
        ThrowIfFailed();
        if (added.Add(entry.Id))
        {
            Schedule(entry.Kind, entry.Id, content);
        }
    }

    public void Complete()
    {
        WaitForWorkers();
        ThrowIfFailed();
        foreach (var kind in openPacks.Keys.ToList())
        {
            CommitPack(kind);
        }

        if (unindexedPacks.Count > 0 || ReplacesIndexes)
        {
            WriteIndex();
        }
    }

    public void Dispose()
    {
        WaitForWorkers();
        foreach (var pack in openPacks.Values)
        {
            pack.Dispose();
        }

        openPacks.Clear();
        slots.Dispose();
    }

    private void ThrowIfFailed()
    {
        if (failure is not null)
        {
            throw new ShardwellException($"Writing to the repository failed: {failure.Message}", failure);
        }
    }

    private void Schedule(BlobKind kind, Id256 id, ReadOnlySpan<byte> content)
    {
        var length = content.Length;
        var rented = ArrayPool<byte>.Shared.Rent(length);
        content.CopyTo(rented);
        slots.Wait();
        _ = Task.Run(() =>
        {
            try
            {
                var encoded = ContentEncoding.Encode(rented.AsSpan(0, length));
                lock (gate)
                {
                    Append(kind, id, encoded, length);
                }
            }
            catch (Exception exception)
            {
                Interlocked.CompareExchange(ref failure, exception, null);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented, clearArray: true);
                slots.Release();
            }
        });
    }

    private void Append(BlobKind kind, Id256 id, byte[] encoded, int rawLength)
    {
        if (!openPacks.TryGetValue(kind, out var pack))
        {
            pack = new PackWriter(store, keys);
            openPacks.Add(kind, pack);
        }

        pack.Append(kind, id, encoded, rawLength);
        if (pack.Length >= packTarget)
        {
            CommitPack(kind);
        }
    }

    private void CommitPack(BlobKind kind)
    {
        openPacks.Remove(kind, out var pack);
        using (pack)
        {
            var record = pack!.Commit();
            unindexedPacks.Add(record);
            Interlocked.Add(ref addedBytes, record.FileSize);
        }

        if (unindexedPacks.Count >= PacksPerIndex && !ReplacesIndexes)
        {
            WriteIndex();
        }
    }

    private void WriteIndex()
    {
        var document = new IndexDocument(supersedes, [.. carriedPacks, .. unindexedPacks]);
        SealedObjects.Write(store, keys, ObjectKind.Index, document.Encode());
        unindexedPacks.Clear();
    }

    private void WaitForWorkers()
    {
        for (var worker = 0; worker < WorkerCount; worker++)
        {
            slots.Wait();
        }

        slots.Release(WorkerCount);
    }
}
