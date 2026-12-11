using Microsoft.EntityFrameworkCore;

namespace Monitoring.Blazor.Services;

public static class DatabaseStartupInitializer
{
    public static Task ExecuteWithRetryAsync(
        MonitoringDbContext db,
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken = default,
        int maxRetryCount = 3,
        TimeSpan? maxRetryDelay = null)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentOutOfRangeException.ThrowIfNegative(maxRetryCount);

        var strategy = new SqlServerRetryingExecutionStrategy(
            db,
            maxRetryCount,
            maxRetryDelay ?? TimeSpan.FromSeconds(5),
            errorNumbersToAdd: null);
        return strategy.ExecuteAsync(operation, cancellationToken);
    }
}
