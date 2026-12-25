namespace Shardwell.Core.Format;

internal readonly record struct PackEntry(BlobKind Kind, Id256 Id, int SealedLength, int RawLength);

internal sealed record PackRecord(Id256 Id, IReadOnlyList<PackEntry> Entries)
{
    public long BlobBytes => Entries.Sum(entry => (long)entry.SealedLength);

    public long FileSize => PackLayout.FileSize(BlobBytes, Entries.Count);
}

internal static class PackLayout
{
    public const int TrailerSize = sizeof(uint);
    public const int MaximumRawLength = 256 * 1024 * 1024;

    public static long FileSize(long blobBytes, int entryCount) =>
        ObjectHeader.Size + blobBytes + FooterLength(entryCount) + TrailerSize;

    public static int FooterLength(int entryCount) =>
        checked(sizeof(uint) + (entryCount * EntryCodec.EntrySize) + Cryptography.ObjectCipher.TagSize);
}
