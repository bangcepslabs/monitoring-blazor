using System.Runtime.ExceptionServices;

namespace Monitoring.Blazor.Services;

internal static class MonitoringSchemaMigrationCleanup
{
    public static Task ReleaseLockAndCloseAsync(
        Func<CancellationToken, Task> releaseLock,
        bool lockAcquired,
        Func<Task>? closeConnection)
    {
        return RunWithCleanupAsync(
            () => lockAcquired ? releaseLock(CancellationToken.None) : Task.CompletedTask,
            () => closeConnection?.Invoke() ?? Task.CompletedTask);
    }

    public static async Task RunWithCleanupAsync(Func<Task> operation, Func<Task> cleanup)
    {
        Exception? operationFailure = null;
        try
        {
            await operation();
        }
        catch (Exception exception)
        {
            operationFailure = exception;
        }

        Exception? cleanupFailure = null;
        try
        {
            await cleanup();
        }
        catch (Exception exception)
        {
            cleanupFailure = exception;
        }

        if (operationFailure is not null && cleanupFailure is not null)
        {
            throw new AggregateException(
                "The operation and its cleanup both failed.",
                operationFailure,
                cleanupFailure);
        }

        if (operationFailure is not null)
        {
            ExceptionDispatchInfo.Capture(operationFailure).Throw();
        }

        if (cleanupFailure is not null)
        {
            ExceptionDispatchInfo.Capture(cleanupFailure).Throw();
        }
    }
}
