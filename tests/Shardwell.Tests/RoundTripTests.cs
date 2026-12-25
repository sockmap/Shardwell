using System.Diagnostics;
using System.Text;
using Shardwell.Core;
using Shardwell.Core.Engine;
using Shardwell.Tests.Support;

namespace Shardwell.Tests;

public sealed class RoundTripTests : IDisposable
{
    private readonly TestFolder folder = new();

    public void Dispose() => folder.Dispose();

    [Fact]
    public void Varied_files_return_byte_for_byte_with_times_and_attributes()
    {
        folder.Write("empty.bin", []);
        folder.Write("one.bin", [7]);
        folder.Write("exact.bin", Sample.Bytes(1, 512));
        folder.Write("random.bin", Sample.Bytes(2, 500_000));
        folder.Write("prose.txt", Sample.Prose(3, 400_000));
        folder.Write("zeros.bin", new byte[200_000]);
        folder.Write(Path.Combine("Ünïcödé", "日本語", "emoji 😀🏔.txt"), Encoding.UTF8.GetBytes("mountain"));
        folder.Write(Path.Combine("Ünïcödé", "cafe\u0301.txt"), Encoding.UTF8.GetBytes("decomposed"));
        folder.Write(Path.Combine("Ünïcödé", "caf\u00e9.txt"), Encoding.UTF8.GetBytes("composed"));
        folder.Write("- leading dash.txt", [1]);
        Directory.CreateDirectory(folder.At("source", "empty folder", "nested empty"));
        var old = folder.Write("old.txt", [1, 2, 3]);
        File.SetLastWriteTimeUtc(old, new DateTime(1999, 12, 31, 23, 59, 59, 123, DateTimeKind.Utc).AddTicks(4567));
        File.SetAttributes(old, FileAttributes.ReadOnly | FileAttributes.Hidden);
        AssertRoundTrip(Sample.SmallChunks);
    }

    [Fact]
    public void Paths_far_beyond_260_characters_survive()
    {
        var deep = string.Join(Path.DirectorySeparatorChar, Enumerable.Range(0, 12).Select(number => $"{number:D2}" + new string('p', 98)));
        var path = folder.Write(Path.Combine(deep, new string('f', 240) + ".txt"), Sample.Bytes(9, 5000));
        Assert.True(path.Length > 1400);
        AssertRoundTrip(Sample.SmallChunks);
    }

    [Fact]
    public void A_large_file_survives_with_the_default_chunk_sizes()
    {
        var path = folder.Write("large.bin", Sample.Bytes(10, 150 * 1024 * 1024));
        using (var stream = File.Open(path, FileMode.Append))
        {
            stream.Write(Sample.Prose(11, 60 * 1024 * 1024));
        }

        AssertRoundTrip(Sample.RealChunks);
    }

    [Fact]
    public void Several_sources_with_the_same_name_stay_apart()
    {
        Directory.CreateDirectory(folder.At("one", "docs"));
        Directory.CreateDirectory(folder.At("two", "docs"));
        File.WriteAllText(folder.At("one", "docs", "a.txt"), "first");
        File.WriteAllText(folder.At("two", "docs", "a.txt"), "second");
        using var repository = Repository.Create(folder.Repository, Sample.Password, Sample.SmallChunks);
        var snapshot = Backup.Run(repository, new BackupRequest { Sources = [folder.At("one", "docs"), folder.At("two", "docs")] });
        Sample.RestoreAll(repository, snapshot, folder.Destination);
        Assert.Equal("first", File.ReadAllText(folder.At("restored", "docs", "a.txt")));
        Assert.Equal("second", File.ReadAllText(folder.At("restored", "docs (2)", "a.txt")));
    }

    [Fact]
    public void Each_snapshot_keeps_its_own_version()
    {
        using var repository = Repository.Create(folder.Repository, Sample.Password, Sample.SmallChunks);
        var versions = new List<(Snapshot Snapshot, SortedDictionary<string, string> Expected)>();
        for (var version = 0; version < 4; version++)
        {
            folder.Write("changing.txt", Sample.Prose(version, 50_000));
            folder.Write($"added-{version}.bin", Sample.Bytes(version, 3000));
            if (version > 0)
            {
                File.Delete(folder.At("source", $"added-{version - 1}.bin"));
            }

            versions.Add((Sample.BackUp(repository, folder), Sample.Fingerprint(folder.Source)));
        }

        foreach (var (snapshot, expected) in versions)
        {
            var destination = folder.At(snapshot.Id.ToShortString());
            Assert.True(Sample.RestoreAll(repository, snapshot, destination).IsComplete);
            Assert.Equal(expected, Sample.Fingerprint(Path.Combine(destination, "source")));
        }
    }

    [Fact]
    public void Unchanged_files_are_not_read_again_unless_asked()
    {
        var path = folder.Write("steady.bin", Sample.Bytes(1, 50_000));
        var time = File.GetLastWriteTimeUtc(path);
        using var repository = Repository.Create(folder.Repository, Sample.Password, Sample.SmallChunks);
        Sample.BackUp(repository, folder);
        Assert.Equal(1, Sample.BackUp(repository, folder).Document.Totals.UnchangedFiles);
        File.WriteAllBytes(path, Sample.Bytes(2, 50_000));
        File.SetLastWriteTimeUtc(path, time);
        var rescanned = Sample.BackUp(repository, folder, rescan: true);
        Assert.Equal(0, rescanned.Document.Totals.UnchangedFiles);
        Sample.RestoreAll(repository, rescanned, folder.Destination);
        Assert.Equal(Sample.Bytes(2, 50_000), File.ReadAllBytes(folder.At("restored", "source", "steady.bin")));
    }

    [Fact]
    public void Excludes_locked_files_and_the_repository_itself_are_handled()
    {
        folder.Write("keep.txt", [1]);
        folder.Write("skip.tmp", [2]);
        folder.Write(Path.Combine("cache", "skip.txt"), [3]);
        var locked = folder.Write("locked.txt", [4]);
        using var hold = new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var repository = Repository.Create(folder.At("source", "backups"), Sample.Password, Sample.SmallChunks);
        var snapshot = Backup.Run(repository, new BackupRequest { Sources = [folder.Source], Excludes = ["*.tmp", "cache"] });
        using var session = repository.OpenForReading();
        Assert.Equal(["keep.txt"], session.ListFolder(snapshot, "source").Select(entry => entry.Name));
        Assert.Equal("source/locked.txt", Assert.Single(snapshot.Document.Issues).Path);
    }

    [Fact]
    public void Junctions_are_recorded_but_never_followed()
    {
        Directory.CreateDirectory(folder.At("outside"));
        File.WriteAllText(folder.At("outside", "private.txt"), "outside");
        folder.Write("inside.txt", [1]);
        Junction.Create(folder.At("source", "junction"), folder.At("outside"));
        using var repository = Repository.Create(folder.Repository, Sample.Password, Sample.SmallChunks);
        var snapshot = Sample.BackUp(repository, folder);
        Assert.Equal(1, snapshot.Document.Totals.Files);
        Assert.Equal(1, snapshot.Document.Totals.Links);
        var result = Sample.RestoreAll(repository, snapshot, folder.Destination);
        Assert.Contains("outside the restore folder", Assert.Single(result.Issues).Reason, StringComparison.Ordinal);
        Assert.False(Directory.Exists(folder.At("restored", "source", "junction")));
    }

    [Fact]
    public void Backing_up_the_repository_folder_is_refused()
    {
        using var repository = Repository.Create(folder.Repository, Sample.Password, Sample.SmallChunks);
        Assert.Throws<ShardwellException>(() => Backup.Run(repository, new BackupRequest { Sources = [folder.At("repository", "packs")] }));
        Assert.Throws<ShardwellException>(() => Backup.Run(repository, new BackupRequest { Sources = [folder.At("missing")] }));
        Assert.Throws<ShardwellException>(() => Backup.Run(repository, new BackupRequest { Sources = [] }));
    }

    private void AssertRoundTrip(RepositoryOptions options)
    {
        var before = Sample.Fingerprint(folder.Source);
        using (var repository = Repository.Create(folder.Repository, Sample.Password, options))
        {
            Assert.Empty(Sample.BackUp(repository, folder).Document.Issues);
        }

        Assert.Equal(before, Sample.Fingerprint(folder.Source));
        using var reopened = Repository.Open(folder.Repository, Sample.Password);
        Assert.True(Verify.Run(reopened, readAllData: true).IsHealthy);
        var result = Restore.Run(reopened, new RestoreRequest { Snapshot = "latest", Destination = folder.Destination });
        Assert.True(result.IsComplete);
        Assert.Equal(before, Sample.Fingerprint(folder.At("restored", "source")));
    }
}

internal static class Junction
{
    public static void Create(string path, string target)
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", path, target]) { RedirectStandardOutput = true, UseShellExecute = false })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }
}
