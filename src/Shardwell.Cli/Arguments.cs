using System.Globalization;

namespace Shardwell.Cli;

internal sealed class UsageException(string message) : Exception(message);

internal sealed class Arguments
{
    private readonly Dictionary<string, List<string>> options = new(StringComparer.Ordinal);
    private readonly HashSet<string> flags = new(StringComparer.Ordinal);
    private readonly List<string> positionals = [];

    public IReadOnlyList<string> Positionals => positionals;

    public static Arguments Parse(IEnumerable<string> tokens, IReadOnlySet<string> valueOptions, IReadOnlySet<string> flagOptions)
    {
        var parsed = new Arguments();
        using var remaining = tokens.GetEnumerator();
        var onlyPositionals = false;
        while (remaining.MoveNext())
        {
            var token = remaining.Current;
            if (onlyPositionals || !token.StartsWith('-') || token == "-")
            {
                parsed.positionals.Add(token);
            }
            else if (token == "--")
            {
                onlyPositionals = true;
            }
            else
            {
                parsed.AddOption(token, remaining, valueOptions, flagOptions);
            }
        }

        return parsed;
    }

    public bool Has(string flag) => flags.Contains(flag);

    public string? Value(string option)
    {
        var values = Values(option);
        return values switch
        {
            [] => null,
            [var single] => single,
            _ => throw new UsageException($"{option} can be given only once."),
        };
    }

    public IReadOnlyList<string> Values(string option) => options.TryGetValue(option, out var values) ? values : [];

    public int Number(string option, int fallback, int minimum, int maximum)
    {
        if (Value(option) is not { } text)
        {
            return fallback;
        }

        var valid = int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= minimum && number <= maximum;
        return valid ? number : throw new UsageException($"{option} needs a whole number from {minimum} to {maximum}.");
    }

    public void RequirePositionals(int minimum, int maximum, string description)
    {
        if (positionals.Count < minimum || positionals.Count > maximum)
        {
            throw new UsageException($"This command needs {description}.");
        }
    }

    private void AddOption(string token, IEnumerator<string> remaining, IReadOnlySet<string> valueOptions, IReadOnlySet<string> flagOptions)
    {
        var separator = token.IndexOf('=', StringComparison.Ordinal);
        var name = separator < 0 ? token : token[..separator];
        if (flagOptions.Contains(name) && separator < 0)
        {
            flags.Add(name);
            return;
        }

        if (!valueOptions.Contains(name))
        {
            throw new UsageException($"Unknown option '{token}'.");
        }

        if (separator < 0 && !remaining.MoveNext())
        {
            throw new UsageException($"{name} needs a value.");
        }

        if (!options.TryGetValue(name, out var values))
        {
            values = [];
            options.Add(name, values);
        }

        values.Add(separator < 0 ? remaining.Current : token[(separator + 1)..]);
    }
}
