namespace Shardwell.Tests.Support;

internal sealed class TestFolder : IDisposable
{
    public TestFolder()
    {
        Root = Path.Combine(Path.GetTempPath(), "shardwell-tests", Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string Source => Path.Combine(Root, "source");

    public string Repository => Path.Combine(Root, "repository");

    public string Destination => Path.Combine(Root, "restored");

    public string At(params string[] parts) => Path.Combine([Root, .. parts]);

    public string Write(string relativePath, byte[] content)
    {
        var path = At("source", relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    public void Dispose()
    {
        foreach (var item in new DirectoryInfo(Root).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }).ToList())
        {
            if (item.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                item.Delete();
                continue;
            }

            if (item.Attributes.HasFlag(FileAttributes.ReadOnly))
            {
                item.Attributes &= ~FileAttributes.ReadOnly;
            }
        }

        Directory.Delete(Root, recursive: true);
    }
}
