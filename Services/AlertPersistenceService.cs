using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;
using System.Text.Json;

namespace Monitoring.Blazor.Services;

public sealed class AlertPersistenceService(
    IDbContextFactory<MonitoringDbContext> dbFactory,
    ILogger<AlertPersistenceService> logger,
    MonitoringHealthState healthState)
{
    public const int MaxAttempts = 3;

    public Task<bool> PersistAsync(AlertMessage message, CancellationToken ct) =>
        PersistAsync(message, [], ct);

    public async Task<bool> PersistAsync(
        AlertMessage message,
        IReadOnlyCollection<string> channels,
        CancellationToken ct)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                await using var db = await dbFactory.CreateDbContextAsync(ct);
                var alreadyPersisted = await db.AlertEvents
                    .AnyAsync(alert => alert.AlertId == message.PersistenceId, ct);
                if (!alreadyPersisted)
                {
                    db.AlertEvents.Add(new AlertEventEntity
                    {
                        AlertId = message.PersistenceId,
                        Hostname = message.Hostname,
                        Ip = message.Ip,
                        Os = message.Os,
                        Metric = message.Metric,
                        Value = message.Value,
                        Threshold = message.Threshold,
                        Message = message.Message,
                        Type = message.Type,
                        TimestampUtc = message.TimestampUtc
                    });

                    var nowUtc = DateTime.UtcNow;
                    foreach (var channel in channels.Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        db.AlertNotificationOutbox.Add(new AlertNotificationOutboxEntity
                        {
                            AlertId = message.PersistenceId,
                            Channel = channel,
                            PayloadJson = JsonSerializer.Serialize(message),
                            AttemptCount = 0,
                            NextAttemptUtc = nowUtc,
                            CreatedUtc = nowUtc
                        });
                    }

                    await db.SaveChangesAsync(ct);
                }

                healthState.MarkSuccess("alert-persistence");
                return true;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                if (attempt == MaxAttempts)
                {
                    logger.LogError(
                        "Alert {AlertId} persistence failed after {AttemptCount} attempts ({ErrorType}, SQL error {SqlErrorNumber}).",
                        message.PersistenceId,
                        MaxAttempts,
                        exception.GetType().Name,
                        SqlErrorDiagnostics.FindErrorNumber(exception));
                    healthState.MarkFailure("alert-persistence", exception);
                    return false;
                }

                logger.LogWarning(
                    "Alert {AlertId} persistence attempt {Attempt} of {MaxAttempts} failed ({ErrorType}, SQL error {SqlErrorNumber}); retrying.",
                    message.PersistenceId,
                    attempt,
                    MaxAttempts,
                    exception.GetType().Name,
                    SqlErrorDiagnostics.FindErrorNumber(exception));
                await Task.Delay(TimeSpan.FromMilliseconds(250 * attempt), ct);
            }
        }

        return false;
    }
}
