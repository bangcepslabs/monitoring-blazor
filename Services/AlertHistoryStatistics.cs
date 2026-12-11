using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed record AlertHistoryCounts(int Total, int Threshold, int Recovery, int Anomaly);

public static class AlertHistoryStatistics
{
    public static async Task<AlertHistoryCounts> LoadAsync(
        IQueryable<AlertEventEntity> filteredAlerts,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filteredAlerts);

        var groupedCounts = await filteredAlerts
            .GroupBy(alert => alert.Type)
            .Select(group => new { Type = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);

        var total = 0;
        var threshold = 0;
        var recovery = 0;
        var anomaly = 0;
        foreach (var group in groupedCounts)
        {
            total += group.Count;
            switch (group.Type)
            {
                case AlertType.Threshold:
                    threshold = group.Count;
                    break;
                case AlertType.Recovery:
                    recovery = group.Count;
                    break;
                case AlertType.Anomaly:
                    anomaly = group.Count;
                    break;
            }
        }

        return new AlertHistoryCounts(total, threshold, recovery, anomaly);
    }
}
