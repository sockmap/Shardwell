using System.Text;
using System.Text.RegularExpressions;

namespace Shardwell.Core.Paths;

public sealed class ExcludeRules
{
    private readonly List<Regex> namePatterns = [];
    private readonly List<Regex> pathPatterns = [];

    public ExcludeRules(IEnumerable<string> patterns)
    {
        foreach (var pattern in patterns)
        {
            var normalized = pattern.Replace('\\', '/').Trim('/');
            if (normalized.Length == 0)
            {
                throw new ShardwellException("An exclude pattern is empty.");
            }

            (normalized.Contains('/') ? pathPatterns : namePatterns).Add(Compile(normalized));
        }
    }

    public bool Matches(string name, string relativePath) =>
        namePatterns.Any(pattern => pattern.IsMatch(name)) || pathPatterns.Any(pattern => pattern.IsMatch(relativePath));

    private static Regex Compile(string pattern)
    {
        var expression = new StringBuilder("\\A");
        for (var position = 0; position < pattern.Length; position++)
        {
            if (pattern.AsSpan(position).StartsWith("**/"))
            {
                expression.Append("(?:.*/)?");
                position += 2;
            }
            else if (pattern.AsSpan(position).StartsWith("**"))
            {
                expression.Append(".*");
                position++;
            }
            else
            {
                expression.Append(Translate(pattern[position]));
            }
        }

        expression.Append("\\z");
        var options = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant | RegexOptions.Singleline;
        return new Regex(expression.ToString(), OperatingSystem.IsWindows() ? options | RegexOptions.IgnoreCase : options);
    }

    private static string Translate(char character) => character switch
    {
        '*' => "[^/]*",
        '?' => "[^/]",
        _ => Regex.Escape(character.ToString()),
    };
}
