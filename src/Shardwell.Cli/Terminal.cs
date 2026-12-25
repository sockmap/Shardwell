using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shardwell.Cli;

internal static class Terminal
{
    private static readonly string[] Units = ["B", "KiB", "MiB", "GiB", "TiB", "PiB"];

    public static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static void Line(string text = "") => Console.Out.WriteLine(Printable(text));

    public static void Error(string text) => Console.Error.WriteLine(Printable(text));

    public static void Json(object value) => Console.Out.WriteLine(JsonSerializer.Serialize(value, JsonOptions));

    public static string Size(long bytes)
    {
        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{value:0.##} {Units[unit]}");
    }

    public static string Count(long count, string singular, string? plural = null) =>
        string.Create(CultureInfo.InvariantCulture, $"{count:N0} {(count == 1 ? singular : plural ?? singular + "s")}");

    public static string Time(DateTime utc) => utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static string Printable(string text) =>
        string.Concat(text.Select(character => char.IsControl(character) && character is not ('\n' or '\t') ? '\uFFFD' : character));
}

internal sealed class ProgressLine<T>(Func<T, string> describe) : IProgress<T>, IDisposable
{
    private const int RefreshMilliseconds = 100;

    private readonly bool enabled = !Console.IsErrorRedirected;
    private readonly Stopwatch sinceRefresh = Stopwatch.StartNew();
    private readonly object gate = new();
    private int shownLength;

    public void Report(T value)
    {
        lock (gate)
        {
            if (enabled && sinceRefresh.ElapsedMilliseconds >= RefreshMilliseconds)
            {
                Show(describe(value));
                sinceRefresh.Restart();
            }
        }
    }

    public void Dispose()
    {
        if (shownLength > 0)
        {
            Show("");
            Console.Error.Write('\r');
        }
    }

    private void Show(string text)
    {
        var visible = text.Length < Console.WindowWidth ? text : text[..Math.Max(0, Console.WindowWidth - 1)];
        Console.Error.Write($"\r{visible.PadRight(shownLength)}");
        shownLength = visible.Length;
    }
}
