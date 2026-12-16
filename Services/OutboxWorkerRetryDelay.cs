namespace Monitoring.Blazor.Services;

internal static class OutboxWorkerRetryDelay
{
    public const int PollIntervalSeconds = 5;

    public static TimeSpan ForFailure(int consecutiveFailures)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(consecutiveFailures);

        var seconds = PollIntervalSeconds;
        for (var failure = 1; failure < consecutiveFailures && seconds < 300; failure++)
        {
            seconds = Math.Min(seconds * 2, 300);
        }

        return TimeSpan.FromSeconds(seconds);
    }
}
