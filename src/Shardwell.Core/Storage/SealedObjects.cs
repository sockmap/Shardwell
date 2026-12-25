using System.Buffers.Binary;
using Shardwell.Core.Cryptography;
using Shardwell.Core.Format;

namespace Shardwell.Core.Storage;

internal static class SealedObjects
{
    private const int LengthFieldSize = sizeof(int);

    public static Id256 Write(ObjectStore store, DataKeys keys, ObjectKind kind, ReadOnlySpan<byte> content)
    {
        var id = Id256.CreateRandom();
        using var cipher = keys.CreateObjectCipher(kind, id);
        var encoded = ContentEncoding.Encode(content);
        var payload = new byte[LengthFieldSize + encoded.Length];
        BinaryPrimitives.WriteInt32LittleEndian(payload, content.Length);
        encoded.CopyTo(payload.AsSpan(LengthFieldSize));
        using var staged = store.Create(kind, id);
        staged.Write(ObjectHeader.Create(kind));
        staged.Write(cipher.Seal(0, payload));
        staged.Commit();
        return id;
    }

    public static byte[] Read(ObjectStore store, DataKeys keys, ObjectKind kind, Id256 id)
    {
        var name = $"{kind.Name()} {id}";
        byte[] file;
        using (var stream = store.OpenRead(kind, id))
        {
            if (stream.Length is < ObjectHeader.Size or > int.MaxValue / 2)
            {
                throw new DamagedObjectException(name, "the file size is impossible");
            }

            file = new byte[stream.Length];
            stream.ReadExactly(file);
        }

        ObjectHeader.Require(file.AsSpan(0, ObjectHeader.Size), kind, id);
        using var cipher = keys.CreateObjectCipher(kind, id);
        var payload = cipher.Open(0, file.AsSpan(ObjectHeader.Size));
        var length = payload.Length > LengthFieldSize ? BinaryPrimitives.ReadInt32LittleEndian(payload) : -1;
        return length >= 0
            ? ContentEncoding.Decode(payload.AsSpan(LengthFieldSize), length, name)
            : throw new DamagedObjectException(name, "the content is incomplete");
    }
}
