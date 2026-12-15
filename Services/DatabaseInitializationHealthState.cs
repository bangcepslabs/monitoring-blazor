namespace Monitoring.Blazor.Services;

public sealed class DatabaseInitializationHealthState
{
    private readonly object _gate = new();
    private int _status;
    private string? _failureType;
    private TaskCompletionSource _readySignal = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool IsReady => Volatile.Read(ref _status) == 1;

    public string? FailureType => Volatile.Read(ref _failureType);

    public void MarkSucceeded()
    {
        lock (_gate)
        {
            Volatile.Write(ref _failureType, null);
            Volatile.Write(ref _status, 1);
            _readySignal.TrySetResult();
        }
    }

    public void MarkFailed(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        lock (_gate)
        {
            Volatile.Write(ref _status, 2);
            Volatile.Write(ref _failureType, exception.GetType().Name);
            _readySignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    public async Task WaitUntilReadyAsync(CancellationToken cancellationToken)
    {
        Task readyTask;
        lock (_gate)
        {
            if (IsReady)
            {
                return;
            }

            readyTask = _readySignal.Task;
        }

        await readyTask.WaitAsync(cancellationToken);
    }
}
