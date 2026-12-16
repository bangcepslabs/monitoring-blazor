namespace Monitoring.Blazor.Services;

public sealed class SettingsBackupWorker(
    SettingsBackupArchiveService archiveService,
    ILogger<SettingsBackupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var succeeded = await CreateBackupIfNeededAsync(stoppingToken);
            await Task.Delay(SettingsBackupRetrySchedule.GetDelay(succeeded), stoppingToken);
        }
    }

    internal async Task<bool> CreateBackupIfNeededAsync(CancellationToken ct)
    {
        try
        {
            var latest = archiveService.GetLatestArchive();
            if (latest is not null && latest.CreatedUtc >= DateTime.UtcNow.AddHours(-20))
            {
                archiveService.CleanupOldArchives();
                return true;
            }

            var created = await archiveService.CreateArchiveAsync(ct);
            if (created is null)
            {
                return false;
            }

            logger.LogInformation("Created automatic settings backup {FileName}", created.FileName);

            var removed = archiveService.CleanupOldArchives();
            if (removed > 0)
            {
                logger.LogInformation("Removed {Count} old backup archive(s).", removed);
            }

            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning("Failed to create automatic settings backup ({ErrorType}).", ex.GetType().Name);
            return false;
        }
    }
}
