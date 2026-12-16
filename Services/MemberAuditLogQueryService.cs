using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed record MemberAuditLogPage(IReadOnlyList<MemberAuditLogEntity> Items, int TotalCount, int CurrentPage);

public sealed record ChangeReportSummary(
    int ConfigurationChanges,
    int SecurityChanges,
    int Restores,
    int AccessChanges);

public sealed class MemberAuditLogQueryService(IDbContextFactory<MonitoringDbContext> dbFactory)
{
    public const int PageSize = 50;
    public const int MaxSearchLength = 200;

    private static readonly string[] ConfigActions =
    [
        "alert_settings_update",
        "security_settings_update",
        "email_settings_update",
        "notification_settings_update",
        "sql_target_update",
        "sql_target_remove"
    ];

    private static readonly string[] SecurityActions =
    [
        "login",
        "logout",
        "two_factor",
        "password_change",
        "password_reset_request",
        "password_reset_confirm",
        "security_settings_update"
    ];

    private static readonly string[] AccessActions =
    [
        "member_role",
        "member_active",
        "member_update",
        "member_display_name",
        "member_create",
        "member_register"
    ];

    private static readonly string[] RestoreActions = ["settings_restore"];

    public async Task<MemberAuditLogPage> GetAuditPageAsync(
        string? searchText,
        string? action,
        string? status,
        DateTime? fromUtc,
        DateTime? toUtc,
        int page,
        CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var query = ApplySearch(db.MemberAuditLogs.AsNoTracking(), searchText);

        if (!string.IsNullOrWhiteSpace(action))
        {
            query = query.Where(log => log.Action == action);
        }

        if (status == "success")
        {
            query = query.Where(log => log.Success);
        }
        else if (status == "failed")
        {
            query = query.Where(log => !log.Success);
        }

        return await GetPageAsync(query, page, cancellationToken);
    }

    public async Task<MemberAuditLogPage> GetChangeReportPageAsync(
        string? searchText,
        string? category,
        DateTime? fromUtc,
        DateTime? toUtc,
        int page,
        CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var query = ApplySearch(db.MemberAuditLogs.AsNoTracking(), searchText);
        query = category switch
        {
            "config" => query.Where(log => ConfigActions.Contains(log.Action)),
            "security" => query.Where(log => SecurityActions.Contains(log.Action)),
            "access" => query.Where(log => AccessActions.Contains(log.Action)),
            "restore" => query.Where(log => RestoreActions.Contains(log.Action)),
            _ => query
        };

        if (fromUtc.HasValue)
        {
            query = query.Where(log => log.CreatedUtc >= fromUtc.Value);
        }

        if (toUtc.HasValue)
        {
            query = query.Where(log => log.CreatedUtc < toUtc.Value);
        }

        return await GetPageAsync(query, page, cancellationToken);
    }

    public async Task<ChangeReportSummary> GetChangeReportSummaryAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var counts = await db.MemberAuditLogs
            .AsNoTracking()
            .GroupBy(log => log.Action)
            .Select(group => new { Action = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);

        return new ChangeReportSummary(
            counts.Where(item => ConfigActions.Contains(item.Action, StringComparer.Ordinal)).Sum(item => item.Count),
            counts.Where(item => SecurityActions.Contains(item.Action, StringComparer.Ordinal)).Sum(item => item.Count),
            counts.Where(item => RestoreActions.Contains(item.Action, StringComparer.Ordinal)).Sum(item => item.Count),
            counts.Where(item => AccessActions.Contains(item.Action, StringComparer.Ordinal)).Sum(item => item.Count));
    }

    public static string NormalizeSearch(string? value)
    {
        var normalized = value?.Trim() ?? string.Empty;
        return normalized.Length <= MaxSearchLength ? normalized : normalized[..MaxSearchLength];
    }

    private static IQueryable<MemberAuditLogEntity> ApplySearch(
        IQueryable<MemberAuditLogEntity> query,
        string? searchText)
    {
        var normalized = NormalizeSearch(searchText);
        return string.IsNullOrWhiteSpace(normalized)
            ? query
            : query.Where(log =>
                log.Action.Contains(normalized) ||
                log.ActorUserName.Contains(normalized) ||
                (log.TargetUserName != null && log.TargetUserName.Contains(normalized)) ||
                (log.Details != null && log.Details.Contains(normalized)));
    }

    private static async Task<MemberAuditLogPage> GetPageAsync(
        IQueryable<MemberAuditLogEntity> query,
        int requestedPage,
        CancellationToken cancellationToken)
    {
        var totalCount = await query.CountAsync(cancellationToken);
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)PageSize));
        var currentPage = Math.Clamp(requestedPage, 1, totalPages);
        var items = await query
            .OrderByDescending(log => log.CreatedUtc)
            .ThenByDescending(log => log.Id)
            .Skip((currentPage - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync(cancellationToken);

        return new MemberAuditLogPage(items, totalCount, currentPage);
    }
}
