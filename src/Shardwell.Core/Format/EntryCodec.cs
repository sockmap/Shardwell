using System.Buffers.Binary;
using Shardwell.Core.Cryptography;

namespace Shardwell.Core.Format;

internal static class EntryCodec
{
    public const int EntrySize = 1 + Id256.Size + (2 * sizeof(uint));

    public static void WriteEntries(Stream output, IReadOnlyList<PackEntry> entries)
    {
        Span<byte> buffer = stackalloc byte[EntrySize];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, (uint)entries.Count);
        output.Write(buffer[..sizeof(uint)]);
        foreach (var entry in entries)
        {
            buffer[0] = (byte)entry.Kind;
            entry.Id.CopyTo(buffer[1..]);
            BinaryPrimitives.WriteUInt32LittleEndian(buffer[(1 + Id256.Size)..], (uint)entry.SealedLength);
            BinaryPrimitives.WriteUInt32LittleEndian(buffer[(5 + Id256.Size)..], (uint)entry.RawLength);
            output.Write(buffer);
        }
    }

    public static PackEntry[] ReadEntries(ref ByteReader reader)
    {
        var entries = new PackEntry[reader.ReadCount(EntrySize)];
        for (var position = 0; position < entries.Length; position++)
        {
            var kind = (BlobKind)reader.ReadByte();
            var id = reader.ReadId();
            var sealedLength = reader.ReadUInt32();
            var rawLength = reader.ReadUInt32();
            if (!IsPlausible(kind, sealedLength, rawLength))
            {
                throw reader.Damaged("an entry has an impossible type or length");
            }

            entries[position] = new PackEntry(kind, id, (int)sealedLength, (int)rawLength);
        }

        return entries;
    }

    private static bool IsPlausible(BlobKind kind, uint sealedLength, uint rawLength) =>
        kind is BlobKind.Data or BlobKind.Tree
        && rawLength <= PackLayout.MaximumRawLength
        && sealedLength > ObjectCipher.TagSize
        && sealedLength <= rawLength + 1 + ObjectCipher.TagSize;
}

internal ref struct ByteReader(ReadOnlySpan<byte> content, string objectName)
{
    private ReadOnlySpan<byte> remaining = content;

    public readonly bool IsAtEnd => remaining.IsEmpty;

    public byte ReadByte() => Take(1)[0];

    public uint ReadUInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(sizeof(uint)));

    public Id256 ReadId() => new(Take(Id256.Size));

    public int ReadCount(int itemSize)
    {
        var count = ReadUInt32();
        return count <= (uint)(remaining.Length / itemSize)
            ? (int)count
            : throw Damaged("a count is larger than the object");
    }

    public readonly DamagedObjectException Damaged(string reason) => new(objectName, reason);

    private ReadOnlySpan<byte> Take(int length)
    {
        if (remaining.Length < length)
        {
            throw Damaged("the content ends too early");
        }

        var taken = remaining[..length];
        remaining = remaining[length..];
        return taken;
    }
}
