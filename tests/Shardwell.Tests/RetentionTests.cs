using Shardwell.Core;
using Shardwell.Core.Engine;
using Shardwell.Core.Format;
using Shardwell.Tests.Support;

namespace Shardwell.Tests;

public sealed class RetentionTests
{
    private static readonly DateTime Newest = new(2026, 3, 31, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Last_keeps_the_newest() =>
        Assert.Equal([0, 1, 2], KeptDays(Daily(10), new RetentionPolicy { Last = 3 }));

    [Fact]
    public void Daily_keeps_the_newest_of_each_day()
    {
        var snapshots = Enumerable.Range(0, 12).Select(number => At(Newest.AddHours(-6 * number))).ToList();
        var kept = Kept(snapshots, new RetentionPolicy { Daily = 2 });
        Assert.Equal([Newest.AddHours(-18), Newest], kept.Select(snapshot => snapshot.Document.Created));
    }

    [Fact]
    public void Monthly_and_yearly_use_calendar_periods()
    {
        Assert.Equal([0, 31, 59], KeptDays(Daily(100), new RetentionPolicy { Monthly = 3 }));
        Assert.Equal([0, 90], KeptDays(Daily(100), new RetentionPolicy { Yearly = 5 }));
    }

    [Fact]
    public void Weekly_uses_iso_weeks_across_the_new_year()
    {
        var snapshots = new[] { new DateTime(2025, 12, 28), new DateTime(2025, 12, 29), new DateTime(2026, 1, 4), new DateTime(2026, 1, 5) }
            .Select(day => At(DateTime.SpecifyKind(day, DateTimeKind.Utc))).ToList();
        var kept = Kept(snapshots, new RetentionPolicy { Weekly = 10 });
        Assert.Equal([28, 4, 5], kept.Select(snapshot => snapshot.Document.Created.Day));
    }

    [Fact]
    public void Rules_add_up_and_tags_are_always_kept()
    {
        var snapshots = Daily(40);
        snapshots[33] = At(Newest.AddDays(-33), tags: ["release"]);
        var decisions = Retention.Evaluate(snapshots, new RetentionPolicy { Last = 1, Monthly = 2, Tags = ["release"] }, TimeZoneInfo.Utc);
        var kept = decisions.Where(decision => decision.Keep).ToList();
        Assert.Equal(3, kept.Count);
        Assert.Equal(["tag release"], kept[0].Reasons);
        Assert.Equal(["last", "monthly"], kept[^1].Reasons);
    }

    [Fact]
    public void Each_host_and_folder_set_is_judged_alone()
    {
        var snapshots = Daily(3).Concat([At(Newest.AddYears(-1), source: "/other"), At(Newest.AddYears(-2), host: "laptop")]);
        Assert.Equal(3, Kept(snapshots, new RetentionPolicy { Last = 1 }).Count);
    }

    [Fact]
    public void Days_follow_the_given_time_zone()
    {
        var snapshots = new[] { At(new DateTime(2026, 1, 1, 22, 30, 0, DateTimeKind.Utc)), At(new DateTime(2026, 1, 1, 23, 30, 0, DateTimeKind.Utc)) };
        var plusOne = TimeZoneInfo.CreateCustomTimeZone("plus-one", TimeSpan.FromHours(1), "plus-one", "plus-one");
        Assert.Single(Kept(snapshots, new RetentionPolicy { Daily = 5 }));
        Assert.Equal(2, Retention.Evaluate(snapshots, new RetentionPolicy { Daily = 5 }, plusOne).Count(decision => decision.Keep));
    }

    [Fact]
    public void A_policy_without_rules_is_refused() =>
        Assert.Throws<ShardwellException>(() => Retention.Evaluate(Daily(2), new RetentionPolicy(), TimeZoneInfo.Utc));

    [Fact]
    public void Forget_and_prune_free_space_and_keep_the_rest_intact()
    {
        using var folder = new TestFolder();
        using var repository = Repository.Create(folder.Repository, Sample.Password, Sample.SmallChunks);
        folder.Write("shared.bin", Sample.Bytes(100, 60_000));
        for (var version = 0; version < 5; version++)
        {
            folder.Write("changing.bin", Sample.Bytes(version, 100_000));
            Sample.BackUp(repository, folder);
        }

        var expected = Sample.Fingerprint(folder.Source);
        var preview = Retention.Apply(repository, new RetentionPolicy { Last = 1 }, TimeZoneInfo.Utc, dryRun: true);
        Assert.Equal(4, preview.Count(decision => !decision.Keep));
        Assert.Equal(0, Prune.Run(repository, dryRun: true).DeletedPacks);
        Retention.Apply(repository, new RetentionPolicy { Last = 1 }, TimeZoneInfo.Utc, dryRun: false);
        var estimate = Prune.Run(repository, dryRun: true);
        var result = Prune.Run(repository);
        Assert.Equal(estimate.DeletedPacks, result.DeletedPacks);
        Assert.InRange(result.BytesAfter, 160_000, 180_000);
        Assert.True(result.BytesBefore > 550_000);
        Assert.Equal(result.BytesAfter, PackBytes(folder));
        Assert.True(Verify.Run(repository, readAllData: true).IsHealthy);
        Assert.True(Restore.Run(repository, new RestoreRequest { Snapshot = "latest", Destination = folder.Destination }).IsComplete);
        Assert.Equal(expected, Sample.Fingerprint(folder.At("restored", "source")));
        var again = Prune.Run(repository);
        Assert.Equal((0, 0, 0), (again.DeletedPacks, again.RewrittenPacks, again.AbandonedPacks));
        Retention.Remove(repository, "latest");
        Assert.Equal(0, Prune.Run(repository).BytesAfter);
        Assert.Equal(0, PackBytes(folder));
        Assert.Equal(2, Sample.BackUp(repository, folder).Document.Totals.Files);
        Assert.True(Verify.Run(repository, readAllData: true).IsHealthy);
    }

    private static long PackBytes(TestFolder folder) =>
        Directory.EnumerateFiles(folder.At("repository", "packs"), "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length);

    private static List<Snapshot> Daily(int count) => Enumerable.Range(0, count).Select(days => At(Newest.AddDays(-days))).ToList();

    private static List<Snapshot> Kept(IEnumerable<Snapshot> snapshots, RetentionPolicy policy) =>
        Retention.Evaluate(snapshots, policy, TimeZoneInfo.Utc).Where(decision => decision.Keep).Select(decision => decision.Snapshot).ToList();

    private static IEnumerable<int> KeptDays(IEnumerable<Snapshot> snapshots, RetentionPolicy policy) =>
        Kept(snapshots, policy).Select(snapshot => (int)(Newest - snapshot.Document.Created).TotalDays).Order();

    private static Snapshot At(DateTime created, string host = "desktop", string source = "/data", string[]? tags = null) => new(
        Id256.CreateRandom(),
        new SnapshotDocument
        {
            Created = created,
            Host = host,
            Sources = [new SnapshotSource("data", source)],
            Tags = tags ?? [],
            Tree = Id256.CreateRandom(),
            Totals = new SnapshotTotals(0, 0, 0, 0, 0, 0),
            Issues = [],
        });
}
