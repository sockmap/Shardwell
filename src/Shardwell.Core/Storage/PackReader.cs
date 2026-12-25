using System.Buffers.Binary;
using Shardwell.Core.Cryptography;
using Shardwell.Core.Format;

namespace Shardwell.Core.Storage;

internal sealed class PackReader : IDisposable
{
    private readonly Id256 id;
    private readonly FileStream stream;
    private readonly ObjectCipher cipher;
    private readonly DataKeys keys;

    public PackReader(ObjectStore store, DataKeys keys, Id256 id)
    {
        this.id = id;
        this.keys = keys;
        stream = store.OpenRead(ObjectKind.Pack, id);
        cipher = keys.CreateObjectCipher(ObjectKind.Pack, id);
    }

    private string Name => $"pack {id}";

    public byte[] ReadBlob(PackEntry entry, int position, long offset)
    {
        var encoded = cipher.Open((ulong)position, ReadAt(offset, entry.SealedLength));
        var content = ContentEncoding.Decode(encoded, entry.RawLength, Name);
        return keys.Identify(entry.Kind, content) == entry.Id
            ? content
            : throw new DamagedObjectException(Name, "a section does not match its content id");
    }

    public PackRecord ReadRecord()
    {
        ObjectHeader.Require(ReadAt(0, ObjectHeader.Size), ObjectKind.Pack, id);
        var trailerOffset = stream.Length - PackLayout.TrailerSize;
        var footerLength = BinaryPrimitives.ReadUInt32LittleEndian(ReadAt(trailerOffset, PackLayout.TrailerSize));
        var footerOffset = trailerOffset - footerLength;
        if (footerOffset < ObjectHeader.Size || footerLength > int.MaxValue)
        {
            throw new DamagedObjectException(Name, "the recorded footer length is impossible");
        }

        var footer = cipher.Open(ObjectCipher.FooterCounter, ReadAt(footerOffset, (int)footerLength));
        var reader = new ByteReader(footer, Name);
        var record = new PackRecord(id, EntryCodec.ReadEntries(ref reader));
        return reader.IsAtEnd && record.FileSize == stream.Length
            ? record
            : throw new DamagedObjectException(Name, "the footer does not describe the whole file");
    }

    public void Dispose()
    {
        cipher.Dispose();
        stream.Dispose();
    }

    private byte[] ReadAt(long offset, int length)
    {
        if (offset < 0 || offset + length > stream.Length)
        {
            throw new DamagedObjectException(Name, "the file is shorter than recorded");
        }

        var content = new byte[length];
        stream.Position = offset;
        stream.ReadExactly(content);
        return content;
    }
}
