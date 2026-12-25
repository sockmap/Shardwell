using System.Buffers;
using System.IO.Compression;

namespace Shardwell.Core.Format;

internal static class ContentEncoding
{
    private const byte Stored = 0;
    private const byte Brotli = 1;
    private const int Quality = 4;
    private const int WindowBits = 22;

    public static byte[] Encode(ReadOnlySpan<byte> content)
    {
        var scratch = ArrayPool<byte>.Shared.Rent(BrotliEncoder.GetMaxCompressedLength(content.Length));
        try
        {
            var compressed = BrotliEncoder.TryCompress(content, scratch, out var written, Quality, WindowBits);
            return compressed && written < content.Length
                ? Prefix(Brotli, scratch.AsSpan(0, written))
                : Prefix(Stored, content);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(scratch, clearArray: true);
        }
    }

    public static byte[] Decode(ReadOnlySpan<byte> encoded, int length, string objectName)
    {
        if (encoded.IsEmpty)
        {
            throw new DamagedObjectException(objectName, "a section has no encoding byte");
        }

        var body = encoded[1..];
        return encoded[0] switch
        {
            Stored when body.Length == length => body.ToArray(),
            Brotli => Decompress(body, length, objectName),
            _ => throw new DamagedObjectException(objectName, "a section has an unknown encoding or length"),
        };
    }

    private static byte[] Decompress(ReadOnlySpan<byte> body, int length, string objectName)
    {
        var content = new byte[length];
        if (!BrotliDecoder.TryDecompress(body, content, out var written) || written != length)
        {
            throw new DamagedObjectException(objectName, "a section does not decompress to its recorded length");
        }

        return content;
    }

    private static byte[] Prefix(byte encoding, ReadOnlySpan<byte> body)
    {
        var result = new byte[body.Length + 1];
        result[0] = encoding;
        body.CopyTo(result.AsSpan(1));
        return result;
    }
}
