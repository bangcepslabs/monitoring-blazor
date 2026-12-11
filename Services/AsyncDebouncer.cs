namespace Monitoring.Blazor.Services;

public sealed class AsyncDebouncer(TimeSpan delay) : IDisposable
{
    private CancellationTokenSource? _pending;
    private bool _disposed;
    public bool IsPending => Volatile.Read(ref _pending) is not null;

    public Task ScheduleAsync(Func<CancellationToken, Task> callback, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(callback);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var current = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var previous = Interlocked.Exchange(ref _pending, current);
        CancelSafely(previous);
        return RunAsync(current, callback);
    }

    public void Cancel()
    {
        var pending = Interlocked.Exchange(ref _pending, null);
        CancelSafely(pending);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Cancel();
    }

    private async Task RunAsync(CancellationTokenSource current, Func<CancellationToken, Task> callback)
    {
        try
        {
            await Task.Delay(delay, current.Token);
            if (ReferenceEquals(Volatile.Read(ref _pending), current))
            {
                await callback(current.Token);
            }
        }
        finally
        {
            Interlocked.CompareExchange(ref _pending, null, current);
            current.Dispose();
        }
    }

    private static void CancelSafely(CancellationTokenSource? source)
    {
        try
        {
            source?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The scheduled operation completed and disposed its token source concurrently.
        }
    }
}
