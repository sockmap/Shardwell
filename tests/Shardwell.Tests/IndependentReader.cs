using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Shardwell.Tests;

internal static class IndependentReader
{
    private const int TagSize = 16;

    public static byte[] ReadOnlyFile(string repository, string password)
    {
        var dataKey = UnlockDataKey(File.ReadAllText(Path.Combine(repository, "config.json")), password);
        var blobs = Directory.EnumerateFiles(Path.Combine(repository, "packs"), "*", SearchOption.AllDirectories)
            .SelectMany(path => ReadPack(path, dataKey))
            .ToDictionary(blob => blob.Id, blob => blob.Content);
        var snapshotPath = Directory.EnumerateFiles(Path.Combine(repository, "snapshots")).Single();
        var snapshotFile = File.ReadAllBytes(snapshotPath);
        var payload = Decrypt(ObjectKey(dataKey, snapshotPath, "snapshot"), 0, snapshotFile[..8], snapshotFile[8..]);
        var snapshot = JsonDocument.Parse(Expand(payload[4..], BinaryPrimitives.ReadInt32LittleEndian(payload))).RootElement;
        var root = JsonDocument.Parse(blobs[snapshot.GetProperty("tree").GetString()!]).RootElement;
        var source = JsonDocument.Parse(blobs[root.GetProperty("entries")[0].GetProperty("tree").GetString()!]).RootElement;
        var chunks = source.GetProperty("entries")[0].GetProperty("chunks").EnumerateArray();
        return chunks.SelectMany(chunk => blobs[chunk.GetString()!]).ToArray();
    }

    private static byte[] UnlockDataKey(string configText, string password)
    {
        var config = JsonDocument.Parse(configText).RootElement;
        var wrapped = Convert.FromHexString(config.GetProperty("wrappedKey").GetString()!);
        var salt = Convert.FromHexString(config.GetProperty("salt").GetString()!);
        var associated = configText
            .Replace(config.GetProperty("wrappedKey").GetString()!, "", StringComparison.Ordinal)
            .Replace(config.GetProperty("checksum").GetString()!, "", StringComparison.Ordinal);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, config.GetProperty("iterations").GetInt32(), HashAlgorithmName.SHA512, 32);
        return Decrypt(key, 0, Encoding.UTF8.GetBytes(associated), wrapped);
    }

    private static IEnumerable<(string Id, byte[] Content)> ReadPack(string path, byte[] dataKey)
    {
        var file = File.ReadAllBytes(path);
        var key = ObjectKey(dataKey, path, "pack");
        var header = file[..8];
        var footerLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(file.Length - 4));
        var footer = Decrypt(key, ulong.MaxValue, header, file[^(4 + footerLength)..^4]);
        var offset = 8;
        for (var position = 0; position < BinaryPrimitives.ReadInt32LittleEndian(footer); position++)
        {
            var entry = footer.AsSpan(4 + (position * 41), 41).ToArray();
            var sealedLength = BinaryPrimitives.ReadInt32LittleEndian(entry.AsSpan(33));
            var encoded = Decrypt(key, (ulong)position, header, file[offset..(offset + sealedLength)]);
            yield return (Convert.ToHexString(entry[1..33]).ToLowerInvariant(), Expand(encoded, BinaryPrimitives.ReadInt32LittleEndian(entry.AsSpan(37))));
            offset += sealedLength;
        }
    }

    private static byte[] ObjectKey(byte[] dataKey, string path, string kind) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, dataKey, 32, Convert.FromHexString(Path.GetFileName(path)), Encoding.ASCII.GetBytes($"shardwell/v1/object/{kind}"));

    private static byte[] Decrypt(byte[] key, ulong counter, byte[] associated, byte[] content)
    {
        var nonce = new byte[12];
        BinaryPrimitives.WriteUInt64LittleEndian(nonce.AsSpan(4), counter);
        var plaintext = new byte[content.Length - TagSize];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(nonce, content.AsSpan(0, plaintext.Length), content.AsSpan(plaintext.Length), plaintext, associated);
        return plaintext;
    }

    private static byte[] Expand(byte[] encoded, int length)
    {
        if (encoded[0] == 0)
        {
            return encoded[1..];
        }

        using var brotli = new BrotliStream(new MemoryStream(encoded, 1, encoded.Length - 1), CompressionMode.Decompress);
        var content = new byte[length];
        brotli.ReadExactly(content);
        return content;
    }
}
