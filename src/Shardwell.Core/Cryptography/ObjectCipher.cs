using System.Buffers.Binary;
using System.Security.Cryptography;
using Shardwell.Core.Format;

namespace Shardwell.Core.Cryptography;

internal sealed class ObjectCipher : IDisposable
{
    public const int TagSize = 16;
    public const ulong FooterCounter = ulong.MaxValue;
    private const int NonceSize = 12;

    private readonly AesGcm aes;
    private readonly byte[] header;
    private readonly string objectName;

    public ObjectCipher(ReadOnlySpan<byte> key, byte[] header, Id256 objectId, ObjectKind kind)
    {
        aes = new AesGcm(key, TagSize);
        this.header = header;
        objectName = $"{kind.Name()} {objectId}";
    }

    public byte[] Seal(ulong counter, ReadOnlySpan<byte> plaintext)
    {
        var sealedBytes = new byte[plaintext.Length + TagSize];
        Span<byte> nonce = stackalloc byte[NonceSize];
        WriteNonce(nonce, counter);
        aes.Encrypt(nonce, plaintext, sealedBytes.AsSpan(0, plaintext.Length), sealedBytes.AsSpan(plaintext.Length), header);
        return sealedBytes;
    }

    public byte[] Open(ulong counter, ReadOnlySpan<byte> sealedBytes)
    {
        if (sealedBytes.Length < TagSize)
        {
            throw new DamagedObjectException(objectName, "a sealed section is too short");
        }

        var plaintext = new byte[sealedBytes.Length - TagSize];
        Span<byte> nonce = stackalloc byte[NonceSize];
        WriteNonce(nonce, counter);
        try
        {
            aes.Decrypt(nonce, sealedBytes[..plaintext.Length], sealedBytes[plaintext.Length..], plaintext, header);
        }
        catch (AuthenticationTagMismatchException exception)
        {
            throw new DamagedObjectException(objectName, "authentication failed, the content was changed", exception);
        }

        return plaintext;
    }

    public void Dispose() => aes.Dispose();

    private static void WriteNonce(Span<byte> nonce, ulong counter)
    {
        nonce.Clear();
        BinaryPrimitives.WriteUInt64LittleEndian(nonce[4..], counter);
    }
}
