using Microsoft.EntityFrameworkCore;

namespace Monitoring.Blazor.Services;

public interface IDatabaseInitializationRunner
{
    Task InitializeAsync(CancellationToken cancellationToken);
}

public sealed class DatabaseInitializationRunner(
    IDbContextFactory<MonitoringDbContext> dbFactory,
    AlertSuppressor alertSuppressor) : IDatabaseInitializationRunner
{
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await DatabaseStartupInitializer.ExecuteWithRetryAsync(db, async token =>
        {
            await MonitoringSchemaMigrator.MigrateAsync(db, token);
            await alertSuppressor.LoadAsync(token);
        }, cancellationToken);
    }
}

public sealed record DatabaseInitializationRetryOptions(TimeSpan RetryInterval);

public sealed class DatabaseInitializationRecoveryWorker(
    IDatabaseInitializationRunner initializer,
    DatabaseInitializationHealthState healthState,
    DatabaseInitializationRetryOptions options,
    ILogger<DatabaseInitializationRecoveryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (healthState.IsReady)
        {
            return;
        }

        using var timer = new PeriodicTimer(options.RetryInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await initializer.InitializeAsync(stoppingToken);
                healthState.MarkSucceeded();
                logger.LogInformation("Database initialization recovered successfully.");
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                healthState.MarkFailed(exception);
                logger.LogWarning(
                    "Database initialization recovery failed ({ErrorType}); it will retry after {RetryInterval}.",
                    exception.GetType().Name,
                    options.RetryInterval);
            }
        }
    }
}
