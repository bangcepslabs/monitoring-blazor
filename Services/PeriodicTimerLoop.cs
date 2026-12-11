namespace Monitoring.Blazor.Services;

public static class PeriodicTimerLoop
{
    public static async Task RunAsync(
        PeriodicTimer timer,
        Func<CancellationToken, Task> onTickAsync,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(timer);
        ArgumentNullException.ThrowIfNull(onTickAsync);

        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                await onTickAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Component shutdown ends the refresh loop normally.
        }
    }
}
