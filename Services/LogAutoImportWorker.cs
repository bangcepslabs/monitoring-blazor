namespace Monitoring.Blazor.Services;

public sealed class LogAutoImportWorker(
    LogAutoImportService importService,
    ILogger<LogAutoImportWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = importService.GetDelayToNextRun();
            await Task.Delay(delay, stoppingToken);

            try
            {
                await importService.RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Log auto import failed ({ErrorType}).", ex.GetType().Name);
            }
        }
    }
}
