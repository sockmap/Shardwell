using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shardwell.Core.Format;

public enum EntryKind
{
    File = 1,
    Directory = 2,
    Link = 3,
}

public sealed record TreeEntry
{
    public required string Name { get; init; }

    public required EntryKind Kind { get; init; }

    public DateTime Modified { get; init; }

    public long Size { get; init; }

    public bool ReadOnly { get; init; }

    public bool Hidden { get; init; }

    public IReadOnlyList<Id256>? Chunks { get; init; }

    public Id256? Tree { get; init; }

    public string? Target { get; init; }

    public bool TargetIsDirectory { get; init; }
}

public sealed record TreeDocument(IReadOnlyList<TreeEntry> Entries);

public sealed record SnapshotSource(string Name, string Path);

public sealed record SnapshotIssue(string Path, string Reason);

public sealed record SnapshotTotals(long Files, long Directories, long Links, long Bytes, long UnchangedFiles, long AddedBytes);

public sealed record SnapshotDocument
{
    public required DateTime Created { get; init; }

    public required string Host { get; init; }

    public required IReadOnlyList<SnapshotSource> Sources { get; init; }

    public required IReadOnlyList<string> Tags { get; init; }

    public required Id256 Tree { get; init; }

    public required SnapshotTotals Totals { get; init; }

    public required IReadOnlyList<SnapshotIssue> Issues { get; init; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(TreeDocument))]
[JsonSerializable(typeof(SnapshotDocument))]
internal sealed partial class DocumentJson : JsonSerializerContext;

internal static class DocumentCodec
{
    public static byte[] Encode(TreeDocument tree) => JsonSerializer.SerializeToUtf8Bytes(tree, DocumentJson.Default.TreeDocument);

    public static byte[] Encode(SnapshotDocument snapshot) => JsonSerializer.SerializeToUtf8Bytes(snapshot, DocumentJson.Default.SnapshotDocument);

    public static TreeDocument DecodeTree(ReadOnlySpan<byte> content, string objectName)
    {
        var tree = Decode(content, DocumentJson.Default.TreeDocument, objectName);
        TreeValidator.Require(tree, objectName);
        return tree;
    }

    public static SnapshotDocument DecodeSnapshot(ReadOnlySpan<byte> content, string objectName) =>
        Decode(content, DocumentJson.Default.SnapshotDocument, objectName);

    private static T Decode<T>(ReadOnlySpan<byte> content, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type, string objectName)
    {
        try
        {
            return JsonSerializer.Deserialize(content, type) ?? throw new DamagedObjectException(objectName, "the document is empty");
        }
        catch (JsonException exception)
        {
            throw new DamagedObjectException(objectName, "the document is not valid", exception);
        }
    }
}
