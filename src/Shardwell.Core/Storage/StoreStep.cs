namespace Shardwell.Core.Storage;

public enum StoreStep
{
    StagingStarted,
    StagingWritten,
    StagingFlushed,
    Committed,
    Deleting,
    Deleted,
}

public interface IStoreObserver
{
    void Reached(StoreStep completed, string relativePath);
}

internal sealed class SilentObserver : IStoreObserver
{
    public static SilentObserver Instance { get; } = new();

    public void Reached(StoreStep completed, string relativePath)
    {
    }
}
