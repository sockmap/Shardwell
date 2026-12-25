using Shardwell.Core;

namespace Shardwell.Cli.Web;

internal sealed record JobView(string Id, string Kind, string State, long Files, long Bytes, string Current, object? Result, string? Error);

internal sealed class JobRunner : IDisposable
{
    private readonly object gate = new();
    private Job? current;

    public JobView Start(string kind, Func<Job, object> work)
    {
        lock (gate)
        {
            if (current is { IsRunning: true })
            {
                throw new ShardwellException("Another restore or check is still running.");
            }

            current?.Dispose();
            current = new Job(kind);
            current.Begin(work);
            return current.View();
        }
    }

    public JobView? Find(string id)
    {
        lock (gate)
        {
            return current?.Id == id ? current.View() : null;
        }
    }

    public JobView? Cancel(string id)
    {
        lock (gate)
        {
            if (current?.Id != id)
            {
                return null;
            }

            current.Cancel();
            return current.View();
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            current?.Cancel();
            current?.Wait();
            current?.Dispose();
            current = null;
        }
    }
}

internal sealed class Job(string kind) : IDisposable
{
    private readonly CancellationTokenSource cancellation = new();
    private readonly object gate = new();
    private Task task = Task.CompletedTask;
    private string state = "running";
    private long files;
    private long bytes;
    private string currentItem = "";
    private object? result;
    private string? error;

    public string Id { get; } = Guid.NewGuid().ToString("N");

    public CancellationToken Cancellation => cancellation.Token;

    public bool IsRunning
    {
        get
        {
            lock (gate)
            {
                return state == "running";
            }
        }
    }

    public void Begin(Func<Job, object> work) => task = Task.Run(() => Execute(work));

    public void Cancel() => cancellation.Cancel();

    public void Wait() => task.Wait();

    public void Update(long completedFiles, long completedBytes, string item)
    {
        lock (gate)
        {
            (files, bytes, currentItem) = (completedFiles, completedBytes, item);
        }
    }

    public JobView View()
    {
        lock (gate)
        {
            return new JobView(Id, kind, state, files, bytes, currentItem, result, error);
        }
    }

    public void Dispose() => cancellation.Dispose();

    private void Execute(Func<Job, object> work)
    {
        try
        {
            var completed = work(this);
            Finish("done", completed, null);
        }
        catch (OperationCanceledException)
        {
            Finish("cancelled", null, null);
        }
        catch (Exception exception)
        {
            Finish("failed", null, exception.Message);
        }
    }

    private void Finish(string finalState, object? completed, string? message)
    {
        lock (gate)
        {
            (state, result, error) = (finalState, completed, message);
        }
    }
}

internal sealed class ImmediateProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}
