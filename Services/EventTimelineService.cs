using Microsoft.EntityFrameworkCore;

namespace Monitoring.Blazor.Services;

public sealed class EventTimelineService(IDbContextFactory<MonitoringDbContext> dbFactory)
{
    public async Task<List<EventTimelineEntry>> GetRecentEventsAsync(
        int take = 100,
        bool includeSecurityEvents = false,
        CancellationToken ct = default)
    {
        take = take <= 0 ? 100 : Math.Min(take, 500);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var alerts = db.AlertEvents
            .AsNoTracking()
            .OrderByDescending(x => x.TimestampUtc)
            .Take(take)
            .Select(x => new
            {
                Id = x.Id,
                TimestampUtc = x.TimestampUtc,
                Category = "Alert",
                SourceOrder = 0,
                Subject = x.Hostname,
                Title = x.Metric,
                Message = x.Message,
                Detail = string.Empty,
                EventCode = (int)x.Type,
                NumericValue = x.Value
            });

        var loginAttempts = db.MemberLoginAttempts
            .AsNoTracking()
            .OrderByDescending(x => x.CreatedUtc)
            .Take(take)
            .Select(x => new
            {
                Id = x.Id,
                TimestampUtc = x.CreatedUtc,
                Category = "Login",
                SourceOrder = 1,
                Subject = x.UserName,
                Title = x.Reason,
                Message = string.Empty,
                Detail = x.IpAddress ?? string.Empty,
                EventCode = x.Success ? 1 : 0,
                NumericValue = (double)(x.MemberId ?? 0)
            });

        var audits = db.MemberAuditLogs
            .AsNoTracking()
            .OrderByDescending(x => x.CreatedUtc)
            .Take(take)
            .Select(x => new
            {
                Id = x.Id,
                TimestampUtc = x.CreatedUtc,
                Category = "Audit",
                SourceOrder = 2,
                Subject = x.ActorUserName,
                Title = x.Action,
                Message = string.Empty,
                Detail = x.Details ?? string.Empty,
                EventCode = x.Success ? 1 : 0,
                NumericValue = 0d
            });

        var query = alerts;
        if (includeSecurityEvents)
        {
            query = query.Concat(loginAttempts).Concat(audits);
        }

        var recentRows = await query
            .OrderByDescending(x => x.TimestampUtc)
            .ThenBy(x => x.SourceOrder)
            .ThenByDescending(x => x.Id)
            .Take(take)
            .ToListAsync(ct);

        return recentRows.Select(row => new EventTimelineEntry(
            row.TimestampUtc,
            row.Category,
            row.Subject,
            row.Title,
            row.Category == "Alert" ? row.Message : row.EventCode == 1 ? "Success" : "Failed",
            row.Category == "Alert" ? ((AlertType)row.EventCode).ToString() : row.Detail,
            row.NumericValue)).ToList();
    }
}

public sealed record EventTimelineEntry(
    DateTime TimestampUtc,
    string Category,
    string Subject,
    string Title,
    string Message,
    string Detail,
    double NumericValue);

