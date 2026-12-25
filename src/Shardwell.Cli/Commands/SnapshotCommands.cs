using Shardwell.Core;
using Shardwell.Core.Engine;
using Shardwell.Core.Format;

namespace Shardwell.Cli.Commands;

internal static class SnapshotCommands
{
    public static int Backup(CommandContext context)
    {
        context.Arguments.RequirePositionals(1, int.MaxValue, "at least one folder to back up");
        var request = new BackupRequest
        {
            Sources = context.Arguments.Positionals,
            Excludes = context.Arguments.Values("--exclude"),
            Tags = context.Arguments.Values("--tag"),
            Rescan = context.Arguments.Has("--rescan"),
        };
        using var repository = context.OpenRepository();
        Snapshot snapshot;
        using (var progress = new ProgressLine<BackupProgress>(value => $"{value.Files} files, {Terminal.Size(value.Bytes)}  {value.Current}"))
        {
            snapshot = Core.Engine.Backup.Run(repository, request, progress, context.Cancellation);
        }

        if (context.Json)
        {
            Terminal.Json(snapshot);
        }
        else
        {
            PrintBackup(snapshot);
        }

        return snapshot.Document.Issues.Count == 0 ? ExitCodes.Success : ExitCodes.Incomplete;
    }

    public static int List(CommandContext context)
    {
        context.Arguments.RequirePositionals(0, 0, "no further arguments");
        using var repository = context.OpenRepository();
        using var session = repository.OpenForReading();
        var snapshots = session.ListSnapshots();
        if (context.Json)
        {
            Terminal.Json(snapshots);
            return ExitCodes.Success;
        }

        if (snapshots.Count == 0)
        {
            Terminal.Line("No snapshots yet");
        }

        foreach (var snapshot in snapshots)
        {
            Terminal.Line(Describe(snapshot));
        }

        return ExitCodes.Success;
    }

    public static int ListFolder(CommandContext context)
    {
        context.Arguments.RequirePositionals(1, 2, "a snapshot and optionally a path");
        using var repository = context.OpenRepository();
        using var session = repository.OpenForReading();
        var snapshot = session.FindSnapshot(context.Arguments.Positionals[0]);
        var entries = session.ListFolder(snapshot, context.Arguments.Positionals.ElementAtOrDefault(1) ?? "");
        if (context.Json)
        {
            Terminal.Json(entries.Select(entry => new { entry.Name, entry.Kind, entry.Size, entry.Modified, entry.Target }));
            return ExitCodes.Success;
        }

        foreach (var entry in entries)
        {
            var size = entry.Kind == EntryKind.File ? Terminal.Size(entry.Size) : entry.Kind == EntryKind.Directory ? "folder" : "link";
            Terminal.Line($"{size,12}  {Terminal.Time(entry.Modified)}  {entry.Name}{(entry.Target is null ? "" : $" -> {entry.Target}")}");
        }

        return ExitCodes.Success;
    }

    public static int Restore(CommandContext context)
    {
        context.Arguments.RequirePositionals(1, 1, "one snapshot");
        var request = new RestoreRequest
        {
            Snapshot = context.Arguments.Positionals[0],
            Destination = context.Arguments.Value("--to") ?? throw new UsageException("Name the restore folder with --to."),
            Paths = context.Arguments.Values("--path"),
            Overwrite = context.Arguments.Has("--overwrite"),
        };
        using var repository = context.OpenRepository();
        RestoreResult result;
        using (var progress = new ProgressLine<RestoreProgress>(value => $"{value.Files} files, {Terminal.Size(value.Bytes)}  {value.Current}"))
        {
            result = Core.Engine.Restore.Run(repository, request, progress, context.Cancellation);
        }

        if (context.Json)
        {
            Terminal.Json(result);
        }
        else
        {
            PrintRestore(result);
        }

        return result.IsComplete ? ExitCodes.Success : ExitCodes.Incomplete;
    }

    public static int Forget(CommandContext context)
    {
        var policy = ReadPolicy(context.Arguments);
        var dryRun = context.Arguments.Has("--dry-run");
        var named = context.Arguments.Positionals;
        if (named.Count > 0 && !policy.IsEmpty)
        {
            throw new UsageException("Give either snapshots or keep rules, not both.");
        }

        if (named.Count == 0 && policy.IsEmpty)
        {
            throw new UsageException("Give a snapshot id or at least one keep rule.");
        }

        if (named.Count > 0 && dryRun)
        {
            throw new UsageException("--dry-run works with keep rules only.");
        }

        using var repository = context.OpenRepository();
        var decisions = named.Count > 0
            ? named.Select(reference => new RetentionDecision(Retention.Remove(repository, reference), [])).ToList()
            : Retention.Apply(repository, policy, TimeZoneInfo.Local, dryRun);
        var prune = context.Arguments.Has("--prune") && !dryRun ? Core.Engine.Prune.Run(repository, cancellation: context.Cancellation) : null;
        PrintForget(context, decisions, dryRun, prune);
        return ExitCodes.Success;
    }

    private static void PrintForget(CommandContext context, IReadOnlyList<RetentionDecision> decisions, bool dryRun, PruneResult? prune)
    {
        if (context.Json)
        {
            Terminal.Json(new { dryRun, decisions = decisions.Select(decision => new { decision.Snapshot.Id, decision.Keep, decision.Reasons }), prune });
            return;
        }

        foreach (var decision in decisions)
        {
            var action = decision.Keep ? $"keep ({string.Join(", ", decision.Reasons)})" : dryRun ? "would remove" : "removed";
            Terminal.Line($"{decision.Snapshot.Id.ToShortString()}  {Terminal.Time(decision.Snapshot.Document.Created)}  {action}");
        }

        if (prune is not null)
        {
            RepositoryCommands.PrintPrune(context, prune, dryRun: false);
        }
    }

    private static RetentionPolicy ReadPolicy(Arguments arguments)
    {
        return new RetentionPolicy
        {
            Last = Rule("--keep-last"),
            Hourly = Rule("--keep-hourly"),
            Daily = Rule("--keep-daily"),
            Weekly = Rule("--keep-weekly"),
            Monthly = Rule("--keep-monthly"),
            Yearly = Rule("--keep-yearly"),
            Tags = arguments.Values("--keep-tag"),
        };

        int Rule(string option) => arguments.Number(option, 0, 1, 100_000);
    }

    private static void PrintBackup(Snapshot snapshot)
    {
        var totals = snapshot.Document.Totals;
        Terminal.Line($"Snapshot {snapshot.Id.ToShortString()} saved");
        Terminal.Line($"  {Terminal.Count(totals.Files, "file")}, {Terminal.Count(totals.Directories, "folder")}, {Terminal.Size(totals.Bytes)}");
        Terminal.Line($"  {Terminal.Count(totals.UnchangedFiles, "unchanged file")} not read again, {Terminal.Size(totals.AddedBytes)} added to the repository");
        PrintIssues(snapshot.Document.Issues);
    }

    private static void PrintRestore(RestoreResult result)
    {
        Terminal.Line($"Restored {Terminal.Count(result.Files, "file")}, {Terminal.Count(result.Directories, "folder")}, {Terminal.Size(result.Bytes)}");
        foreach (var path in result.KeptExisting)
        {
            Terminal.Line($"  kept existing: {path}");
        }

        PrintIssues(result.Issues);
    }

    private static void PrintIssues(IReadOnlyList<SnapshotIssue> issues)
    {
        foreach (var issue in issues)
        {
            Terminal.Line($"  {issue.Path}: {issue.Reason}");
        }
    }

    private static string Describe(Snapshot snapshot)
    {
        var document = snapshot.Document;
        var tags = document.Tags.Count > 0 ? $"  [{string.Join(", ", document.Tags)}]" : "";
        var issues = document.Issues.Count > 0 ? $"  {Terminal.Count(document.Issues.Count, "issue")}" : "";
        return $"{snapshot.Id.ToShortString()}  {Terminal.Time(document.Created)}  {Terminal.Size(document.Totals.Bytes),11}  {string.Join(", ", document.Sources.Select(source => source.Path))}{tags}{issues}";
    }
}
