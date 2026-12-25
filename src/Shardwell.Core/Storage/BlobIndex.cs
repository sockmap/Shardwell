using Shardwell.Core.Format;

namespace Shardwell.Core.Storage;

internal readonly record struct BlobLocation(int Pack, int Position, long Offset);

internal sealed class BlobIndex
{
    private readonly Dictionary<Id256, BlobLocation> locations = [];
    private readonly List<PackRecord> packs = [];
    private readonly List<PackRecord> unavailablePacks = [];

    public IReadOnlyList<PackRecord> Packs => packs;

    public IReadOnlyList<PackRecord> UnavailablePacks => unavailablePacks;

    public IReadOnlyList<Id256> IndexIds { get; private init; } = [];

    public IReadOnlyList<Id256> SupersededIds { get; private init; } = [];

    public static BlobIndex Load(ObjectStore store, IReadOnlyDictionary<Id256, IndexDocument> documents)
    {
        var superseded = documents.Values.SelectMany(document => document.Supersedes).ToHashSet();
        var index = new BlobIndex
        {
            IndexIds = [.. documents.Keys.Where(id => !superseded.Contains(id))],
            SupersededIds = [.. documents.Keys.Where(superseded.Contains)],
        };
        foreach (var pack in index.IndexIds.SelectMany(id => documents[id].Packs).DistinctBy(pack => pack.Id))
        {
            if (store.SizeOf(ObjectKind.Pack, pack.Id) == pack.FileSize)
            {
                index.Add(pack);
            }
            else
            {
                index.unavailablePacks.Add(pack);
            }
        }

        return index;
    }

    public bool Contains(Id256 id) => locations.ContainsKey(id);

    public bool TryLocate(Id256 id, out BlobLocation location) => locations.TryGetValue(id, out location);

    public PackEntry EntryAt(BlobLocation location) => packs[location.Pack].Entries[location.Position];

    public Id256 PackIdAt(BlobLocation location) => packs[location.Pack].Id;

    private void Add(PackRecord pack)
    {
        var packPosition = packs.Count;
        packs.Add(pack);
        long offset = ObjectHeader.Size;
        for (var position = 0; position < pack.Entries.Count; position++)
        {
            var entry = pack.Entries[position];
            locations.TryAdd(entry.Id, new BlobLocation(packPosition, position, offset));
            offset += entry.SealedLength;
        }
    }
}
