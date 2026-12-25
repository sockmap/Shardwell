namespace Shardwell.Core.Paths;

public static class LinkRules
{
    public static bool StaysInside(string target, int directoryDepth)
    {
        if (string.IsNullOrEmpty(target) || Path.IsPathRooted(target) || target.Contains(':') || target.Contains('\0'))
        {
            return false;
        }

        var climbed = 0;
        var descending = false;
        foreach (var part in target.Split('/', '\\'))
        {
            if (part == "..")
            {
                climbed++;
                if (descending || climbed > directoryDepth)
                {
                    return false;
                }
            }
            else if (part is not ("" or "."))
            {
                descending = true;
            }
        }

        return true;
    }
}
