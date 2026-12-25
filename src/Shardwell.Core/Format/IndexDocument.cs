using System.Buffers.Binary;

namespace Shardwell.Core.Format;

internal sealed record IndexDocument(IReadOnlyList<Id256> Supersedes, IReadOnlyList<PackRecord> Packs)
{
    public byte[] Encode()
    {
        using var output = new MemoryStream();
        WriteCount(output, Supersedes.Count);
        foreach (var id in Supersedes)
        {
            output.Write(id.ToArray());
        }

        WriteCount(output, Packs.Count);
        foreach (var pack in Packs)
        {
            output.Write(pack.Id.ToArray());
            EntryCodec.WriteEntries(output, pack.Entries);
        }

        return output.ToArray();
    }

    public static IndexDocument Decode(ReadOnlySpan<byte> content, string objectName)
    {
        var reader = new ByteReader(content, objectName);
        var supersedes = new Id256[reader.ReadCount(Id256.Size)];
        for (var position = 0; position < supersedes.Length; position++)
        {
            supersedes[position] = reader.ReadId();
        }

        var packs = new PackRecord[reader.ReadCount(Id256.Size + sizeof(uint))];
        for (var position = 0; position < packs.Length; position++)
        {
            packs[position] = new PackRecord(reader.ReadId(), EntryCodec.ReadEntries(ref reader));
        }

        return reader.IsAtEnd ? new IndexDocument(supersedes, packs) : throw reader.Damaged("there is content after the last pack");
    }

    private static void WriteCount(Stream output, int count)
    {
        Span<byte> buffer = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, (uint)count);
        output.Write(buffer);
    }
}
