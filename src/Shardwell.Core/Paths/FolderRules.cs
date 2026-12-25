namespace Shardwell.Core.Paths;

internal static class FolderRules
{
    public static StringComparison Comparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static StringComparer Comparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    public static bool IsSameOrInside(string path, string folder)
    {
        var normalizedPath = Normalize(path);
        var normalizedFolder = Normalize(folder);
        return normalizedPath.Equals(normalizedFolder, Comparison)
            || normalizedPath.StartsWith(WithSeparator(normalizedFolder), Comparison);
    }

    public static bool IsLink(string path)
    {
        var information = new FileInfo(path);
        return information.Attributes != (FileAttributes)(-1) && information.Attributes.HasFlag(FileAttributes.ReparsePoint);
    }

    private static string WithSeparator(string folder) =>
        Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;
}
