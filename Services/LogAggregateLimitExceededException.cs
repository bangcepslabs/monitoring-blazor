namespace Monitoring.Blazor.Services;

public sealed class LogAggregateLimitExceededException : Exception
{
    public LogAggregateLimitExceededException(int limit)
        : base($"The batch exceeded the configured maximum of {limit:N0} date/IP groups.")
    {
        Limit = limit;
    }

    public int Limit { get; }
}
