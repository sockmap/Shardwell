using Shardwell.Core.Storage;

namespace Shardwell.CrashHost;

internal sealed class PausingObserver(int stopAt) : IStoreObserver
{
    private int reached;

    public void Reached(StoreStep completed, string relativePath)
    {
        if (Interlocked.Increment(ref reached) == stopAt)
        {
            Console.Out.WriteLine($"paused {completed}");
            Console.Out.Flush();
            Thread.Sleep(Timeout.Infinite);
        }
    }
}
