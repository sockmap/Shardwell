using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Shardwell.Tests.Support;

namespace Shardwell.Tests;

public sealed class CommandLineTests : IDisposable
{
    private readonly TestFolder folder = new();

    public void Dispose() => folder.Dispose();

    [Fact]
    public void The_whole_cycle_works_from_the_command_line()
    {
        folder.Write("a.txt", [1, 2, 3]);
        folder.Write("日本語.txt", [4]);
        Assert.Equal(0, Run("init", "--iterations", "210000").Code);
        Assert.Equal(0, Run("backup", folder.Source, "--tag", "daily").Code);
        folder.Write("b.txt", [5]);
        Assert.Equal(0, Run("backup", folder.Source).Code);
        var listed = JsonDocument.Parse(Run("snapshots", "--json").Output).RootElement;
        Assert.Equal(2, listed.GetArrayLength());
        Assert.Contains("日本語.txt", Run("ls", "latest", "source").Output, StringComparison.Ordinal);
        Assert.Equal(0, Run("restore", "latest", "--to", folder.Destination).Code);
        Assert.Equal(Sample.Fingerprint(folder.Source), Sample.Fingerprint(folder.At("restored", "source")));
        Assert.Equal(3, Run("restore", "latest", "--to", folder.Destination).Code);
        Assert.Equal(0, Run("restore", "latest", "--to", folder.Destination, "--overwrite").Code);
        Assert.Contains("would remove", Run("forget", "--keep-last", "1", "--dry-run").Output, StringComparison.Ordinal);
        Assert.Equal(0, Run("forget", "--keep-last", "1", "--prune").Code);
        Assert.Contains("No damage found", Run("verify").Output, StringComparison.Ordinal);
        Assert.Contains("Snapshots       1", Run("stats").Output, StringComparison.Ordinal);
        Assert.Equal(0, Run("reindex").Code);
        Assert.Equal(0, Run("verify", "--quick").Code);
    }

    [Fact]
    public void Failures_have_their_own_exit_codes()
    {
        folder.Write("a.txt", [1]);
        Assert.Equal(1, Run("snapshots").Code);
        Assert.Equal(0, Run("init", "--iterations", "210000").Code);
        Assert.Equal(1, Run("init").Code);
        Assert.Equal(0, Run("backup", folder.Source).Code);
        Assert.Equal(4, RunWith("not the password", "snapshots").Code);
        using (new FileStream(folder.At("repository", "lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(5, Run("snapshots").Code);
        }

        var pack = Directory.EnumerateFiles(folder.At("repository", "packs"), "*", SearchOption.AllDirectories).First();
        File.WriteAllBytes(pack, [.. File.ReadAllBytes(pack), 0]);
        Assert.Equal(6, Run("verify").Code);
    }

    [Theory]
    [InlineData]
    [InlineData("unknown")]
    [InlineData("backup")]
    [InlineData("backup", "x", "--bogus")]
    [InlineData("restore", "latest")]
    [InlineData("forget")]
    [InlineData("forget", "latest", "--keep-last", "1")]
    [InlineData("forget", "--keep-last", "0")]
    [InlineData("forget", "--keep-last", "-1")]
    [InlineData("forget", "--keep-last")]
    [InlineData("prune", "--max-waste", "101")]
    [InlineData("verify", "extra")]
    [InlineData("init", "--iterations", "1000")]
    [InlineData("ui", "--port", "80")]
    public void Wrong_usage_is_explained(params string[] arguments)
    {
        var result = Run(arguments);
        Assert.Equal(2, result.Code);
        Assert.NotEmpty(result.Output);
    }

    [Fact]
    public void Killing_the_real_program_during_backup_and_prune_keeps_earlier_snapshots()
    {
        folder.Write("steady.bin", Sample.Bytes(1, 3_000_000));
        Assert.Equal(0, Run("init", "--iterations", "210000").Code);
        Assert.Equal(0, Run("backup", folder.Source).Code);
        var expected = Sample.Fingerprint(folder.Source);
        var first = JsonDocument.Parse(Run("snapshots", "--json").Output).RootElement[0].GetProperty("id").GetString()!;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var wanted = CountPacks() + 1 + attempt;
            folder.Write("big.bin", Sample.Bytes(100 + attempt, 200_000_000));
            KillWhen(() => CountPacks() >= wanted, "backup", folder.Source);
            CheckFirstSnapshot(first, expected, $"backup-{attempt}");
        }

        var abandoned = CountPacks();
        KillWhen(() => CountPacks() < abandoned, "prune");
        CheckFirstSnapshot(first, expected, "prune");
        Assert.Equal(0, Run("prune").Code);
        Assert.InRange(CountPacks(), 1, 3);
        CheckFirstSnapshot(first, expected, "pruned");
    }

    private void CheckFirstSnapshot(string id, SortedDictionary<string, string> expected, string name)
    {
        Assert.Equal(0, Run("verify").Code);
        Assert.Equal(0, Run("restore", id, "--to", folder.At(name)).Code);
        Assert.Equal(expected, Sample.Fingerprint(folder.At(name, "source")));
    }

    private int CountPacks() => Directory.EnumerateFiles(folder.At("repository", "packs"), "*", SearchOption.AllDirectories).Count();

    private void KillWhen(Func<bool> condition, params string[] arguments)
    {
        using var child = Process.Start(StartInfo(Sample.Password, arguments))!;
        var waiting = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.False(child.HasExited, "the program finished before it could be stopped");
            Assert.True(waiting.Elapsed < TimeSpan.FromMinutes(1));
        }

        child.Kill();
        child.WaitForExit();
        Assert.NotEqual(0, child.ExitCode);
    }

    private (int Code, string Output) Run(params string[] arguments) => RunWith(Sample.Password, arguments);

    private (int Code, string Output) RunWith(string password, params string[] arguments)
    {
        using var child = Process.Start(StartInfo(password, arguments))!;
        var errors = child.StandardError.ReadToEndAsync();
        var output = child.StandardOutput.ReadToEnd();
        child.WaitForExit();
        return (child.ExitCode, output + errors.Result);
    }

    private ProcessStartInfo StartInfo(string password, string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "shardwell.exe"), arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            UseShellExecute = false,
        };
        start.Environment["SHARDWELL_PASSWORD"] = password;
        start.Environment["SHARDWELL_REPO"] = folder.Repository;
        return start;
    }
}
