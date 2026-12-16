namespace Monitoring.Blazor.Services;

internal static class WorkerRetryDelayPolicy
{
    public const int PollIntervalSeconds = 5;

    public static TimeSpan ForFailure(int consecutiveFailures)
        => ForFailure(consecutiveFailures, TimeSpan.FromSeconds(PollIntervalSeconds));

    public static TimeSpan ForFailure(int consecutiveFailures, TimeSpan initialDelay)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(consecutiveFailures);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(initialDelay, TimeSpan.Zero);

        var delay = initialDelay;
        var maxDelay = TimeSpan.FromMinutes(5);
        for (var failure = 1; failure < consecutiveFailures && delay < maxDelay; failure++)
        {
            delay = delay >= TimeSpan.FromTicks(maxDelay.Ticks / 2)
                ? maxDelay
                : delay + delay;
        }

        return delay > maxDelay ? maxDelay : delay;
    }
}
