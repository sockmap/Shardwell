using Shardwell.Core.Cryptography;
using Shardwell.Core.Format;

namespace Shardwell.Core.Storage;

internal sealed class BlobReader(ObjectStore store, DataKeys keys, BlobIndex index) : IDisposable
{
    private const int MaximumOpenPacks = 16;

    private readonly Dictionary<Id256, PackReader> openPacks = [];
    private readonly Queue<Id256> openOrder = new();

    public BlobIndex Index => index;

    public byte[] Read(BlobKind kind, Id256 id)
    {
        if (!index.TryLocate(id, out var location))
        {
            throw new DamagedObjectException($"{Describe(kind)} {id}", "no available pack contains it");
        }

        var entry = index.EntryAt(location);
        return entry.Kind == kind
            ? OpenPack(index.PackIdAt(location)).ReadBlob(entry, location.Position, location.Offset)
            : throw new DamagedObjectException($"{Describe(kind)} {id}", "it is stored as a different type");
    }

    public TreeDocument ReadTree(Id256 id) => DocumentCodec.DecodeTree(Read(BlobKind.Tree, id), $"folder listing {id}");

    public PackReader OpenPack(Id256 id)
    {
        if (openPacks.TryGetValue(id, out var pack))
        {
            return pack;
        }

        if (openOrder.Count == MaximumOpenPacks && openPacks.Remove(openOrder.Dequeue(), out var oldest))
        {
            oldest.Dispose();
        }

        pack = new PackReader(store, keys, id);
        openPacks.Add(id, pack);
        openOrder.Enqueue(id);
        return pack;
    }

    public void Dispose()
    {
        foreach (var pack in openPacks.Values)
        {
            pack.Dispose();
        }

        openPacks.Clear();
        openOrder.Clear();
    }

    private static string Describe(BlobKind kind) => kind == BlobKind.Tree ? "folder listing" : "chunk";
}
