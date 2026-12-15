namespace Monitoring.Blazor.Services;

public sealed class DatabaseInitializationHealthState
{
    private int _status;
    private string? _failureType;

    public bool IsReady => Volatile.Read(ref _status) == 1;

    public string? FailureType => Volatile.Read(ref _failureType);

    public void MarkSucceeded()
    {
        Volatile.Write(ref _failureType, null);
        Volatile.Write(ref _status, 1);
    }

    public void MarkFailed(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        Volatile.Write(ref _status, 2);
        Volatile.Write(ref _failureType, exception.GetType().Name);
    }
}
