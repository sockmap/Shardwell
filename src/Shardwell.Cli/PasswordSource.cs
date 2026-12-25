using System.Text;
using Shardwell.Core;

namespace Shardwell.Cli;

internal static class PasswordSource
{
    public const string VariableName = "SHARDWELL_PASSWORD";
    public const string NewVariableName = "SHARDWELL_NEW_PASSWORD";

    public static string Read(string? file, string variable, string prompt, bool confirm)
    {
        if (file is not null)
        {
            return FirstLine(file);
        }

        if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } fromEnvironment)
        {
            return fromEnvironment;
        }

        if (Console.IsInputRedirected)
        {
            throw new UsageException($"No password available. Set {variable}, use a password file, or run in a terminal.");
        }

        var password = Prompt(prompt);
        return !confirm || Prompt("Repeat password: ") == password
            ? password
            : throw new ShardwellException("The two passwords are different.");
    }

    private static string FirstLine(string file)
    {
        try
        {
            return File.ReadLines(file).FirstOrDefault() is { Length: > 0 } line
                ? line
                : throw new ShardwellException("The password file is empty.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ShardwellException($"The password file could not be read: {exception.Message}", exception);
        }
    }

    private static string Prompt(string prompt)
    {
        Console.Error.Write(prompt);
        var typed = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.Error.WriteLine();
                return typed.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                typed.Length = Math.Max(0, typed.Length - 1);
            }
            else if (!char.IsControl(key.KeyChar))
            {
                typed.Append(key.KeyChar);
            }
        }
    }
}
