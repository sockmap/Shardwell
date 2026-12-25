using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Shardwell.Core.Format;

namespace Shardwell.Core.Cryptography;

public sealed class DataKeys : IDisposable
{
    public const int KeySize = 32;
    private const int GearEntries = 256;

    private readonly byte[] dataKey;
    private readonly byte[] identifierKey;

    public DataKeys(ReadOnlySpan<byte> key)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(key.Length, KeySize);
        dataKey = key.ToArray();
        identifierKey = Derive(KeySize, "shardwell/v1/blob-id");
        GearTable = DeriveGearTable();
    }

    internal ulong[] GearTable { get; }

    public static DataKeys CreateRandom()
    {
        var key = RandomNumberGenerator.GetBytes(KeySize);
        try
        {
            return new DataKeys(key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public void CopyKeyTo(Span<byte> destination) => dataKey.CopyTo(destination);

    public Id256 Identify(BlobKind kind, ReadOnlySpan<byte> content)
    {
        using var hash = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, identifierKey);
        hash.AppendData([(byte)kind]);
        hash.AppendData(content);
        Span<byte> digest = stackalloc byte[Id256.Size];
        hash.GetHashAndReset(digest);
        return new Id256(digest);
    }

    internal ObjectCipher CreateObjectCipher(ObjectKind kind, Id256 objectId)
    {
        Span<byte> salt = stackalloc byte[Id256.Size];
        objectId.CopyTo(salt);
        Span<byte> objectKey = stackalloc byte[KeySize];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, dataKey, objectKey, salt, Encoding.ASCII.GetBytes($"shardwell/v1/object/{kind.Name()}"));
        try
        {
            return new ObjectCipher(objectKey, ObjectHeader.Create(kind), objectId, kind);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(objectKey);
        }
    }

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(dataKey);
        CryptographicOperations.ZeroMemory(identifierKey);
        Array.Clear(GearTable);
    }

    private byte[] Derive(int length, string purpose) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, dataKey, length, [], Encoding.ASCII.GetBytes(purpose));

    private ulong[] DeriveGearTable()
    {
        var bytes = Derive(GearEntries * sizeof(ulong), "shardwell/v1/chunk-boundaries");
        var table = new ulong[GearEntries];
        bytes.CopyTo(MemoryMarshal.AsBytes(table.AsSpan()));
        CryptographicOperations.ZeroMemory(bytes);
        return table;
    }
}
