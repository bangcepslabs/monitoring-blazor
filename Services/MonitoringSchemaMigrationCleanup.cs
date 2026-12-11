namespace Monitoring.Blazor.Services;

internal static class MonitoringSchemaMigrationCleanup
{
    public static async Task ReleaseLockAndCloseAsync(
        Func<CancellationToken, Task> releaseLock,
        bool lockAcquired,
        Func<Task>? closeConnection)
    {
        try
        {
            if (lockAcquired)
            {
                await releaseLock(CancellationToken.None);
            }
        }
        finally
        {
            if (closeConnection is not null)
            {
                await closeConnection();
            }
        }
    }
}
