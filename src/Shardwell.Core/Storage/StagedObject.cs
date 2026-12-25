namespace Shardwell.Core.Storage;

internal sealed class StagedObject : IDisposable
{
    private readonly FileStream stream;
    private readonly string stagingPath;
    private readonly string finalPath;
    private readonly string relativePath;
    private readonly IStoreObserver observer;
    private bool settled;

    public StagedObject(string stagingPath, string finalPath, string relativePath, IStoreObserver observer)
    {
        this.stagingPath = stagingPath;
        this.finalPath = finalPath;
        this.relativePath = relativePath;
        this.observer = observer;
        stream = new FileStream(stagingPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024);
        observer.Reached(StoreStep.StagingStarted, relativePath);
    }

    public long Length => stream.Position;

    public void Write(ReadOnlySpan<byte> content)
    {
        stream.Write(content);
        observer.Reached(StoreStep.StagingWritten, relativePath);
    }

    public void Commit(bool replace = false)
    {
        stream.Flush(flushToDisk: true);
        observer.Reached(StoreStep.StagingFlushed, relativePath);
        stream.Dispose();
        Directory.CreateDirectory(Path.GetDirectoryName(finalPath)!);
        File.Move(stagingPath, finalPath, replace);
        settled = true;
        observer.Reached(StoreStep.Committed, relativePath);
    }

    public void Dispose()
    {
        stream.Dispose();
        if (!settled)
        {
            settled = true;
            File.Delete(stagingPath);
        }
    }
}
