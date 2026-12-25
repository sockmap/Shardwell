using System.Reflection;
using Shardwell.Cli.Commands;
using Shardwell.Core;

namespace Shardwell.Cli;

internal static class CommandLine
{
    private static readonly Dictionary<string, Command> Commands = new Command[]
    {
        new("init", RepositoryCommands.Init, ["--iterations"], []),
        new("backup", SnapshotCommands.Backup, ["--exclude", "--tag"], ["--rescan"]),
        new("snapshots", SnapshotCommands.List, [], []),
        new("ls", SnapshotCommands.ListFolder, [], []),
        new("restore", SnapshotCommands.Restore, ["--to", "--path"], ["--overwrite"]),
        new("verify", RepositoryCommands.Verify, [], ["--quick"]),
        new(
            "forget",
            SnapshotCommands.Forget,
            ["--keep-last", "--keep-hourly", "--keep-daily", "--keep-weekly", "--keep-monthly", "--keep-yearly", "--keep-tag"],
            ["--dry-run", "--prune"]),
        new("prune", RepositoryCommands.Prune, ["--max-waste"], ["--dry-run"]),
        new("reindex", RepositoryCommands.Reindex, [], []),
        new("stats", RepositoryCommands.Statistics, [], []),
        new("password", RepositoryCommands.ChangePassword, ["--new-password-file"], []),
        new("ui", Web.UiCommand.RunAsync, ["--port"], []),
    }.ToDictionary(command => command.Name);

    public static async Task<int> RunAsync(string[] arguments, CancellationToken cancellation)
    {
        try
        {
            return await DispatchAsync(arguments, cancellation);
        }
        catch (UsageException exception)
        {
            return Fail($"{exception.Message} Run 'shardwell help' for all options.", ExitCodes.Usage);
        }
        catch (WrongPasswordException exception)
        {
            return Fail(exception.Message, ExitCodes.WrongPassword);
        }
        catch (RepositoryLockedException exception)
        {
            return Fail(exception.Message, ExitCodes.Locked);
        }
        catch (DamagedObjectException exception)
        {
            return Fail($"The repository is damaged. {exception.Message}", ExitCodes.Damaged);
        }
        catch (OperationCanceledException)
        {
            return Fail("Interrupted. Earlier snapshots are unchanged.", ExitCodes.Interrupted);
        }
        catch (Exception exception) when (exception is ShardwellException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Fail(exception.Message, ExitCodes.Failure);
        }
    }

    private static async Task<int> DispatchAsync(string[] arguments, CancellationToken cancellation)
    {
        if (arguments.Length == 0 || arguments[0] is "help" or "--help" or "-h" || arguments.Contains("--help"))
        {
            Terminal.Line(HelpText.Text);
            return arguments.Length == 0 ? ExitCodes.Usage : ExitCodes.Success;
        }

        if (arguments[0] is "version" or "--version")
        {
            Terminal.Line(Assembly.GetExecutingAssembly().GetName().Version!.ToString(3));
            return ExitCodes.Success;
        }

        return Commands.TryGetValue(arguments[0], out var command)
            ? await command.RunAsync(arguments.Skip(1), cancellation)
            : throw new UsageException($"Unknown command '{arguments[0]}'.");
    }

    private static int Fail(string message, int exitCode)
    {
        Terminal.Error($"shardwell: {message}");
        return exitCode;
    }
}
