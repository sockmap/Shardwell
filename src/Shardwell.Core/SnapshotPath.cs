namespace Shardwell.Core;

public static class SnapshotPath
{
    public static string[] Split(string path)
    {
        var parts = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Any(part => part is "." or "..")
            ? throw new ShardwellException($"'{path}' is not a path inside a snapshot.")
            : parts;
    }

    public static string Join(string parent, string name) => parent.Length == 0 ? name : $"{parent}/{name}";
}
