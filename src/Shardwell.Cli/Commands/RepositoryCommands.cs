using System.Globalization;
using Shardwell.Core;
using Shardwell.Core.Engine;

namespace Shardwell.Cli.Commands;

internal static class RepositoryCommands
{
    private const int DefaultIterations = 600_000;
    private const int MinimumIterations = 210_000;
    private const int MaximumIterations = 20_000_000;
    private const int ShownPaths = 20;

    public static int Init(CommandContext context)
    {
        context.Arguments.RequirePositionals(0, 0, "no further arguments");
        var iterations = context.Arguments.Number("--iterations", DefaultIterations, MinimumIterations, MaximumIterations);
        var path = context.RepositoryPath;
        using var repository = Repository.Create(path, context.ReadPassword(confirm: true), new RepositoryOptions { Iterations = iterations });
        if (context.Json)
        {
            Terminal.Json(new { repository.Location, repository.Config.RepositoryId });
        }
        else
        {
            Terminal.Line($"Created repository {repository.Config.RepositoryId} in {repository.Location}");
            Terminal.Line("Keep the password safe. Without it the backups cannot be read, and there is no recovery.");
        }

        return ExitCodes.Success;
    }

    public static int Verify(CommandContext context)
    {
        context.Arguments.RequirePositionals(0, 0, "no further arguments");
        using var repository = context.OpenRepository();
        VerifyReport report;
        using (var progress = new ProgressLine<VerifyProgress>(value => $"{value.Packs} of {value.TotalPacks} packs, {Terminal.Size(value.Bytes)}"))
        {
            report = Core.Engine.Verify.Run(repository, !context.Arguments.Has("--quick"), progress, context.Cancellation);
        }

        if (context.Json)
        {
            Terminal.Json(report);
        }
        else
        {
            PrintReport(report);
        }

        return report.IsHealthy ? ExitCodes.Success : ExitCodes.Damaged;
    }

    public static int Prune(CommandContext context)
    {
        context.Arguments.RequirePositionals(0, 0, "no further arguments");
        var dryRun = context.Arguments.Has("--dry-run");
        var wasteLimit = context.Arguments.Number("--max-waste", 10, 0, 100) / 100.0;
        using var repository = context.OpenRepository();
        PrintPrune(context, Core.Engine.Prune.Run(repository, dryRun, wasteLimit, context.Cancellation), dryRun);
        return ExitCodes.Success;
    }

    public static void PrintPrune(CommandContext context, PruneResult result, bool dryRun)
    {
        if (context.Json)
        {
            Terminal.Json(result);
            return;
        }

        Terminal.Line($"{(dryRun ? "Would delete" : "Deleted")} {Terminal.Count(result.DeletedPacks, "unused pack")} and {Terminal.Count(result.AbandonedPacks, "abandoned pack")}, {(dryRun ? "would rewrite" : "rewrote")} {result.RewrittenPacks}, kept {result.KeptPacks}");
        Terminal.Line($"Pack storage {Terminal.Size(result.BytesBefore)} -> {Terminal.Size(result.BytesAfter)}{(dryRun ? " (estimate)" : "")}");
    }

    public static int Reindex(CommandContext context)
    {
        context.Arguments.RequirePositionals(0, 0, "no further arguments");
        using var repository = context.OpenRepository();
        var packs = Core.Engine.Prune.RebuildIndex(repository, context.Cancellation);
        if (context.Json)
        {
            Terminal.Json(new { packs });
        }
        else
        {
            Terminal.Line($"Rebuilt the index from {Terminal.Count(packs, "pack")}");
        }

        return ExitCodes.Success;
    }

    public static int Statistics(CommandContext context)
    {
        context.Arguments.RequirePositionals(0, 0, "no further arguments");
        using var repository = context.OpenRepository();
        using var session = repository.OpenForReading();
        var statistics = session.Measure();
        if (context.Json)
        {
            Terminal.Json(statistics);
            return ExitCodes.Success;
        }

        Terminal.Line($"Snapshots       {statistics.Snapshots}");
        Terminal.Line($"Data protected  {Terminal.Size(statistics.LogicalBytes)} across all snapshots");
        Terminal.Line($"Unique data     {Terminal.Size(statistics.UniqueBytes)} in {Terminal.Count(statistics.Chunks, "chunk")}");
        Terminal.Line($"Stored          {Terminal.Size(statistics.StoredBytes)} in {Terminal.Count(statistics.Packs, "pack")}");
        if (statistics.StoredBytes > 0)
        {
            Terminal.Line(string.Create(CultureInfo.InvariantCulture, $"Reduction       {(double)statistics.LogicalBytes / statistics.StoredBytes:0.0}x"));
        }

        return ExitCodes.Success;
    }

    public static int ChangePassword(CommandContext context)
    {
        context.Arguments.RequirePositionals(0, 0, "no further arguments");
        var current = context.ReadPassword();
        using var repository = Repository.Open(context.RepositoryPath, current);
        var updated = PasswordSource.Read(context.Arguments.Value("--new-password-file"), PasswordSource.NewVariableName, "New password: ", confirm: true);
        repository.ChangePassword(current, updated);
        if (context.Json)
        {
            Terminal.Json(new { changed = true });
        }
        else
        {
            Terminal.Line("Password changed. Copies of the old config.json still open with the old password.");
        }

        return ExitCodes.Success;
    }

    private static void PrintReport(VerifyReport report)
    {
        Terminal.Line($"Checked {Terminal.Count(report.Snapshots, "snapshot")}, {Terminal.Count(report.Packs, "pack")}, {Terminal.Count(report.Chunks, "stored section")}{(report.ReadAllData ? $", {Terminal.Size(report.BytesChecked)} read" : ", file data not read")}");
        if (report.UnreferencedPacks > 0)
        {
            Terminal.Line($"{Terminal.Count(report.UnreferencedPacks, "abandoned pack")} from an interrupted run, 'prune' removes them");
        }

        if (report.IsHealthy)
        {
            Terminal.Line("No damage found");
            return;
        }

        Terminal.Line($"Found {Terminal.Count(report.Problems.Count, "problem")}");
        foreach (var problem in report.Problems)
        {
            Terminal.Line($"  {problem.Item}: {problem.Reason}");
        }

        foreach (var affected in report.AffectedPaths.Take(ShownPaths))
        {
            Terminal.Line($"  affected in {affected.Snapshot[..12]}: {affected.Path}");
        }

        if (report.AffectedPaths.Count > ShownPaths)
        {
            Terminal.Line($"  and {report.AffectedPaths.Count - ShownPaths} more, use --json to see them");
        }
    }
}
