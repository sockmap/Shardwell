using Shardwell.Core;
using Shardwell.Core.Format;

namespace Shardwell.Cli.Web;

internal sealed record ErrorBody(string Error);

internal sealed record RestoreBody(string? Snapshot, string? Destination, IReadOnlyList<string>? Paths, bool Overwrite);

internal sealed record VerifyBody(bool Quick);

internal sealed record RepositoryView(string Name, string Location, DateTime Created, RepositoryStatistics Statistics);

internal sealed record SnapshotView(
    Id256 Id,
    DateTime Created,
    string Host,
    IReadOnlyList<string> Sources,
    IReadOnlyList<string> Tags,
    SnapshotTotals Totals,
    IReadOnlyList<SnapshotIssue> Issues)
{
    public static SnapshotView From(Snapshot snapshot) => new(
        snapshot.Id,
        snapshot.Document.Created,
        snapshot.Document.Host,
        snapshot.Document.Sources.Select(source => source.Path).ToList(),
        snapshot.Document.Tags,
        snapshot.Document.Totals,
        snapshot.Document.Issues);
}

internal sealed record EntryView(string Name, EntryKind Kind, long Size, DateTime Modified, string? Target)
{
    public static EntryView From(TreeEntry entry) => new(entry.Name, entry.Kind, entry.Size, entry.Modified, entry.Target);
}
