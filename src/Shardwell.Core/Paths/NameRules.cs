using System.Buffers;

namespace Shardwell.Core.Paths;

public static class NameRules
{
    private static readonly SearchValues<char> WindowsForbidden = SearchValues.Create("\\/:*?\"<>|");

    private static readonly HashSet<string> WindowsDevices = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    };

    public static bool IsStorable(string? name) =>
        !string.IsNullOrEmpty(name)
        && name is not "." and not ".."
        && !name.Contains('/')
        && !name.Contains('\0')
        && IsWellFormed(name);

    public static bool IsRestorable(string name) =>
        IsStorable(name) && (!OperatingSystem.IsWindows() || IsValidOnWindows(name));

    internal static bool IsValidOnWindows(string name) =>
        !name.AsSpan().ContainsAny(WindowsForbidden)
        && !name.Any(character => character < ' ')
        && !name.EndsWith('.')
        && !name.EndsWith(' ')
        && !WindowsDevices.Contains(name.Split('.')[0].TrimEnd(' '));

    private static bool IsWellFormed(string name)
    {
        for (var position = 0; position < name.Length; position++)
        {
            if (char.IsHighSurrogate(name[position]) && position + 1 < name.Length && char.IsLowSurrogate(name[position + 1]))
            {
                position++;
            }
            else if (char.IsSurrogate(name[position]))
            {
                return false;
            }
        }

        return true;
    }
}
