namespace Shardwell.Core.Format;

public enum BlobKind : byte
{
    Data = 1,
    Tree = 2,
}

internal enum ObjectKind : byte
{
    Pack = 1,
    Index = 2,
    Snapshot = 3,
}

internal static class ObjectKindExtensions
{
    public static string Name(this ObjectKind kind) => kind switch
    {
        ObjectKind.Pack => "pack",
        ObjectKind.Index => "index",
        ObjectKind.Snapshot => "snapshot",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}

internal static class ObjectHeader
{
    public const int Size = 8;
    private const byte FormatVersion = 1;

    public static byte[] Create(ObjectKind kind) =>
        [(byte)'S', (byte)'H', (byte)'W', (byte)'L', FormatVersion, (byte)kind, 0, 0];

    public static void Require(ReadOnlySpan<byte> header, ObjectKind kind, Id256 id)
    {
        if (!header.SequenceEqual(Create(kind)))
        {
            throw new DamagedObjectException($"{kind.Name()} {id}", "the header is not a version 1 Shardwell header");
        }
    }
}
