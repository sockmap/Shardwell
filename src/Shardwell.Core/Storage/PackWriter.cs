using System.Buffers.Binary;
using Shardwell.Core.Cryptography;
using Shardwell.Core.Format;

namespace Shardwell.Core.Storage;

internal sealed class PackWriter : IDisposable
{
    private readonly Id256 id = Id256.CreateRandom();
    private readonly List<PackEntry> entries = [];
    private readonly StagedObject staged;
    private readonly ObjectCipher cipher;

    public PackWriter(ObjectStore store, DataKeys keys)
    {
        staged = store.Create(ObjectKind.Pack, id);
        cipher = keys.CreateObjectCipher(ObjectKind.Pack, id);
        staged.Write(ObjectHeader.Create(ObjectKind.Pack));
    }

    public long Length => staged.Length;

    public void Append(BlobKind kind, Id256 blobId, ReadOnlySpan<byte> encoded, int rawLength)
    {
        var sealedBlob = cipher.Seal((ulong)entries.Count, encoded);
        staged.Write(sealedBlob);
        entries.Add(new PackEntry(kind, blobId, sealedBlob.Length, rawLength));
    }

    public PackRecord Commit()
    {
        using var footer = new MemoryStream();
        EntryCodec.WriteEntries(footer, entries);
        var sealedFooter = cipher.Seal(ObjectCipher.FooterCounter, footer.ToArray());
        staged.Write(sealedFooter);
        var trailer = new byte[PackLayout.TrailerSize];
        BinaryPrimitives.WriteUInt32LittleEndian(trailer, (uint)sealedFooter.Length);
        staged.Write(trailer);
        staged.Commit();
        return new PackRecord(id, entries.ToArray());
    }

    public void Dispose()
    {
        cipher.Dispose();
        staged.Dispose();
    }
}
