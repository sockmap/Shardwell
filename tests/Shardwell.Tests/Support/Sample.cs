using System.Security.Cryptography;
using System.Text;
using Shardwell.Core;
using Shardwell.Core.Chunking;
using Shardwell.Core.Engine;

namespace Shardwell.Tests.Support;

internal static class Sample
{
    public const string Password = "a long test passphrase";
    public const int FastIterations = 210_000;

    public static RepositoryOptions SmallChunks { get; } = new()
    {
        Chunker = new ChunkerSettings(512, 2048, 8192),
        PackTarget = 32 * 1024,
        Iterations = FastIterations,
    };

    public static RepositoryOptions RealChunks { get; } = new() { Iterations = FastIterations };

    public static byte[] Bytes(int seed, int length)
    {
        var content = new byte[length];
        new Random(seed).NextBytes(content);
        return content;
    }

    public static byte[] Prose(int seed, int length)
    {
        string[] words = ["ledger", "harbour", "quiet", "meadow", "engine", "signal", "copper", "winter", "and", "the", "of", "orbit"];
        var random = new Random(seed);
        var text = new StringBuilder();
        while (text.Length < length)
        {
            text.Append(words[random.Next(words.Length)]).Append(random.Next(12) == 0 ? ".\n" : " ");
        }

        return Encoding.UTF8.GetBytes(text.ToString(0, length));
    }

    public static Snapshot BackUp(Repository repository, TestFolder folder, bool rescan = false) =>
        Backup.Run(repository, new BackupRequest { Sources = [folder.Source], Rescan = rescan });

    public static RestoreResult RestoreAll(Repository repository, Snapshot snapshot, string destination) =>
        Restore.Run(repository, new RestoreRequest { Snapshot = snapshot.Id.ToString(), Destination = destination });

    public static SortedDictionary<string, string> Fingerprint(string folder)
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 };
        foreach (var item in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options))
        {
            item.Refresh();
            var flags = item.Attributes & (FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.Directory);
            var content = item is FileInfo ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(item.FullName))) : "folder";
            result.Add(Path.GetRelativePath(folder, item.FullName), $"{content} {flags} {item.LastWriteTimeUtc.Ticks}");
        }

        return result;
    }

    public static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var folder in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, folder)));
        }

        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)));
        }
    }
}
