using System.Globalization;

namespace Shardwell.Core.Engine;

public sealed record RetentionPolicy
{
    public int Last { get; init; }

    public int Hourly { get; init; }

    public int Daily { get; init; }

    public int Weekly { get; init; }

    public int Monthly { get; init; }

    public int Yearly { get; init; }

    public IReadOnlyList<string> Tags { get; init; } = [];

    public bool IsEmpty => Last + Hourly + Daily + Weekly + Monthly + Yearly == 0 && Tags.Count == 0;
}

public sealed record RetentionDecision(Snapshot Snapshot, IReadOnlyList<string> Reasons)
{
    public bool Keep => Reasons.Count > 0;
}

public static class Retention
{
    public static IReadOnlyList<RetentionDecision> Evaluate(IEnumerable<Snapshot> snapshots, RetentionPolicy policy, TimeZoneInfo zone)
    {
        if (policy.IsEmpty)
        {
            throw new ShardwellException("Give at least one keep rule, otherwise every snapshot would be removed.");
        }

        return snapshots
            .GroupBy(GroupKey)
            .SelectMany(group => EvaluateGroup(group.OrderByDescending(snapshot => snapshot.Document.Created).ToList(), policy, zone))
            .OrderBy(decision => decision.Snapshot.Document.Created)
            .ToList();
    }

    public static IReadOnlyList<RetentionDecision> Apply(Repository repository, RetentionPolicy policy, TimeZoneInfo zone, bool dryRun)
    {
        using var session = repository.OpenForWriting();
        var decisions = Evaluate(session.ListSnapshots(), policy, zone);
        if (!dryRun)
        {
            foreach (var decision in decisions.Where(decision => !decision.Keep))
            {
                session.Store.Delete(Format.ObjectKind.Snapshot, decision.Snapshot.Id);
            }
        }

        return decisions;
    }

    public static Snapshot Remove(Repository repository, string reference)
    {
        using var session = repository.OpenForWriting();
        var snapshot = session.FindSnapshot(reference);
        session.Store.Delete(Format.ObjectKind.Snapshot, snapshot.Id);
        return snapshot;
    }

    private static string GroupKey(Snapshot snapshot) =>
        string.Join('\n', snapshot.Document.Sources.Select(source => source.Path).Prepend(snapshot.Document.Host));

    private static IEnumerable<RetentionDecision> EvaluateGroup(List<Snapshot> newestFirst, RetentionPolicy policy, TimeZoneInfo zone)
    {
        var reasons = newestFirst.ToDictionary(snapshot => snapshot.Id, _ => new List<string>());
        KeepDistinct("last", policy.Last, snapshot => snapshot.Id.ToString());
        KeepDistinct("hourly", policy.Hourly, snapshot => Stamp(snapshot, "yyyyMMddHH"));
        KeepDistinct("daily", policy.Daily, snapshot => Stamp(snapshot, "yyyyMMdd"));
        KeepDistinct("weekly", policy.Weekly, WeekOf);
        KeepDistinct("monthly", policy.Monthly, snapshot => Stamp(snapshot, "yyyyMM"));
        KeepDistinct("yearly", policy.Yearly, snapshot => Stamp(snapshot, "yyyy"));
        foreach (var snapshot in newestFirst)
        {
            reasons[snapshot.Id].AddRange(snapshot.Document.Tags.Where(policy.Tags.Contains).Select(tag => $"tag {tag}"));
        }

        return newestFirst.Select(snapshot => new RetentionDecision(snapshot, reasons[snapshot.Id]));

        void KeepDistinct(string reason, int count, Func<Snapshot, string> period)
        {
            foreach (var newest in newestFirst.DistinctBy(period).Take(count))
            {
                reasons[newest.Id].Add(reason);
            }
        }

        DateTime Local(Snapshot snapshot) => TimeZoneInfo.ConvertTimeFromUtc(snapshot.Document.Created, zone);

        string Stamp(Snapshot snapshot, string format) => Local(snapshot).ToString(format, CultureInfo.InvariantCulture);

        string WeekOf(Snapshot snapshot) => $"{ISOWeek.GetYear(Local(snapshot))}-{ISOWeek.GetWeekOfYear(Local(snapshot))}";
    }
}
