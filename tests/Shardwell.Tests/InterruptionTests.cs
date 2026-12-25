using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Shardwell.Core;
using Shardwell.Core.Engine;
using Shardwell.Tests.Support;

namespace Shardwell.Tests;

public sealed class BackupInterruptionTests : InterruptionTests
{
    [Fact]
    public void Killing_a_backup_at_every_storage_step_keeps_earlier_snapshots()
    {
        Prepare(repository => Sample.BackUp(repository, Folder));
        Folder.Write("changing.bin", Sample.Bytes(50, 90_000));
        Folder.Write("notes.txt", Sample.Prose(51, 40_000));
        KillAtEveryStep("backup", Folder.Source, minimumSteps: 25);
    }
}

public sealed class PruneInterruptionTests : InterruptionTests
{
    [Fact]
    public void Killing_a_prune_at_every_storage_step_keeps_all_snapshots()
    {
        Prepare(repository =>
        {
            for (var version = 0; version < 4; version++)
            {
                Folder.Write("changing.bin", Sample.Bytes(version, 60_000));
                Folder.Write($"small-{version}.bin", Sample.Bytes(version + 10, 3000));
                Sample.BackUp(repository, Folder);
            }

            Retention.Remove(repository, OldestSnapshot(repository));
            Retention.Remove(repository, OldestSnapshot(repository));
        });
        KillAtEveryStep("prune", null, minimumSteps: 25);
    }

    private static string OldestSnapshot(Repository repository)
    {
        using var session = repository.OpenForReading();
        return session.ListSnapshots()[0].Id.ToString();
    }
}

public sealed class MaintenanceInterruptionTests : InterruptionTests
{
    [Fact]
    public void Killing_a_password_change_leaves_exactly_one_working_password()
    {
        Prepare(repository => Sample.BackUp(repository, Folder));
        KillAtEveryStep("password", NewPassword, minimumSteps: 4);
    }

    [Fact]
    public void Killing_an_index_rebuild_keeps_all_snapshots()
    {
        Prepare(repository =>
        {
            Sample.BackUp(repository, Folder);
            Folder.Write("changing.bin", Sample.Bytes(1, 20_000));
            Sample.BackUp(repository, Folder);
        });
        KillAtEveryStep("reindex", null, minimumSteps: 8);
    }
}

public abstract class InterruptionTests : IDisposable
{
    protected const string NewPassword = "a replacement passphrase";
    private readonly List<(string Id, SortedDictionary<string, string> Content)> expected = [];

    internal TestFolder Folder { get; } = new();

    public void Dispose()
    {
        Folder.Dispose();
        GC.SuppressFinalize(this);
    }

    protected void Prepare(Action<Repository> fill)
    {
        Folder.Write("steady.bin", Sample.Bytes(99, 70_000));
        Folder.Write("changing.bin", Sample.Bytes(0, 60_000));
        using var repository = Repository.Create(Folder.Repository, Sample.Password, Sample.SmallChunks);
        fill(repository);
        foreach (var id in SnapshotIds(repository))
        {
            var destination = Folder.At("expected", id[..12]);
            Assert.True(Restore.Run(repository, new RestoreRequest { Snapshot = id, Destination = destination }).IsComplete);
            expected.Add((id, Sample.Fingerprint(destination)));
        }
    }

    protected void KillAtEveryStep(string operation, string? argument, int minimumSteps)
    {
        var kills = new ConcurrentBag<int>();
        var next = 0;
        var completed = 0;
        Parallel.For(0, 3, _ =>
        {
            while (Volatile.Read(ref completed) == 0)
            {
                var step = Interlocked.Increment(ref next);
                var copy = Folder.At($"{operation}-{step}");
                Sample.CopyFolder(Folder.Repository, copy);
                if (RunAndKill(operation, copy, step, argument))
                {
                    kills.Add(step);
                    CheckAfterKill(operation, copy, argument, step);
                }
                else
                {
                    Volatile.Write(ref completed, 1);
                }
            }
        });
        Assert.True(kills.Count >= minimumSteps, $"only {kills.Count} steps were interrupted");
        Assert.Equal(Enumerable.Range(1, kills.Count), kills.Order());
    }

    private static List<string> SnapshotIds(Repository repository)
    {
        using var session = repository.OpenForReading();
        return session.ListSnapshots().Select(snapshot => snapshot.Id.ToString()).ToList();
    }

    private static bool RunAndKill(string operation, string repository, int step, string? argument)
    {
        string[] arguments =
        [
            Path.Combine(AppContext.BaseDirectory, "Shardwell.CrashHost.dll"),
            operation,
            repository,
            Sample.Password,
            step.ToString(CultureInfo.InvariantCulture),
        ];
        var start = new ProcessStartInfo("dotnet", argument is null ? arguments : [.. arguments, argument]) { RedirectStandardOutput = true, UseShellExecute = false };
        using var child = Process.Start(start)!;
        var line = child.StandardOutput.ReadLine();
        if (line == "completed")
        {
            child.WaitForExit();
            Assert.Equal(0, child.ExitCode);
            return false;
        }

        Assert.StartsWith("paused", line, StringComparison.Ordinal);
        child.Kill();
        child.WaitForExit();
        return true;
    }

    private void CheckAfterKill(string operation, string path, string? argument, int step)
    {
        using var repository = OpenAfterKill(operation, path);
        Assert.True(Verify.Run(repository, readAllData: true).IsHealthy, $"{operation} step {step}");
        CheckExpectedSnapshots(repository, $"{path}-restored");
        Finish(operation, repository, argument);
        Assert.True(Verify.Run(repository, readAllData: true).IsHealthy, $"{operation} step {step} after repeating");
        CheckExpectedSnapshots(repository, $"{path}-finished");
    }

    private static Repository OpenAfterKill(string operation, string path)
    {
        if (operation != "password")
        {
            return Repository.Open(path, Sample.Password);
        }

        var working = new[] { Sample.Password, NewPassword }.Where(password => Opens(path, password)).ToList();
        return Repository.Open(path, Assert.Single(working));
    }

    private static bool Opens(string path, string password)
    {
        try
        {
            Repository.Open(path, password).Dispose();
            return true;
        }
        catch (WrongPasswordException)
        {
            return false;
        }
    }

    private void Finish(string operation, Repository repository, string? argument)
    {
        switch (operation)
        {
            case "backup":
                var snapshot = Backup.Run(repository, new BackupRequest { Sources = [argument!] });
                var destination = $"{repository.Location}-new";
                Assert.True(Sample.RestoreAll(repository, snapshot, destination).IsComplete);
                Assert.Equal(Sample.Fingerprint(Folder.Source), Sample.Fingerprint(Path.Combine(destination, "source")));
                Assert.Empty(Directory.EnumerateFiles(Path.Combine(repository.Location, "staging")));
                break;
            case "prune":
                Prune.Run(repository, wasteLimit: 0);
                Assert.Equal(0, Prune.Run(repository, dryRun: true, wasteLimit: 0).AbandonedPacks);
                Assert.Empty(Directory.EnumerateFiles(Path.Combine(repository.Location, "staging")));
                break;
            case "reindex":
                Prune.RebuildIndex(repository);
                break;
        }
    }

    private void CheckExpectedSnapshots(Repository repository, string destination)
    {
        foreach (var (id, content) in expected)
        {
            var target = Path.Combine(destination, id[..12]);
            Assert.True(Restore.Run(repository, new RestoreRequest { Snapshot = id, Destination = target }).IsComplete);
            Assert.Equal(content, Sample.Fingerprint(target));
        }
    }
}
