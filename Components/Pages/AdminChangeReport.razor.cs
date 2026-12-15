using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class AdminChangeReport
{
    private string GetActionLabel(string action) => AuditActionLabelService.GetLabel(action, Language);

    private readonly List<MemberAuditLogEntity> _logs = new();
    private string _searchText = string.Empty;
    private string _categoryFilter = string.Empty;
    private DateTime? _fromDate;
    private DateTime? _toDate;

    private string SearchText
    {
        get => _searchText;
        set => _searchText = value;
    }

    private string CategoryFilter
    {
        get => _categoryFilter;
        set => _categoryFilter = value;
    }

    private DateTime? FromDate
    {
        get => _fromDate;
        set => _fromDate = value;
    }

    private DateTime? ToDate
    {
        get => _toDate;
        set => _toDate = value;
    }

    private List<MemberAuditLogEntity> FilteredLogs =>
        _logs
            .Where(log =>
                string.IsNullOrWhiteSpace(_searchText) ||
                log.Action.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ||
                log.ActorUserName.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ||
                (log.TargetUserName?.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (log.Details?.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ?? false))
            .Where(log => string.IsNullOrWhiteSpace(_categoryFilter) || MatchesCategory(log.Action, _categoryFilter))
            .Where(log => !_fromDate.HasValue || log.CreatedUtc.ToLocalTime() >= _fromDate.Value.Date)
            .Where(log => !_toDate.HasValue || log.CreatedUtc.ToLocalTime() < _toDate.Value.Date.AddDays(1))
            .OrderByDescending(x => x.CreatedUtc)
            .ToList();

    protected override async Task OnInitializedAsync()
    {
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        await using var db = await DbFactory.CreateDbContextAsync();
        _logs.Clear();
        _logs.AddRange(await db.MemberAuditLogs
            .AsNoTracking()
            .OrderByDescending(x => x.CreatedUtc)
            .Take(500)
            .ToListAsync());
    }

    private void ClearFilters()
    {
        _searchText = string.Empty;
        _categoryFilter = string.Empty;
        _fromDate = null;
        _toDate = null;
    }

    private static bool MatchesCategory(string action, string category) => category switch
    {
        "config" => IsConfigAction(action),
        "security" => IsSecurityAction(action),
        "access" => action is "member_role" or "member_active" or "member_update" or "member_display_name" or "member_create" or "member_register",
        "restore" => action is "settings_backup" or "settings_restore",
        _ => true
    };

    private static bool IsConfigAction(string action) =>
        action is "alert_settings_update" or "security_settings_update" or "email_settings_update" or "notification_settings_update" or "sql_target_update" or "sql_target_remove";

    private static bool IsSecurityAction(string action) =>
        action is "login" or "logout" or "two_factor" or "password_change" or "password_reset_request" or "password_reset_confirm" or "security_settings_update";
}
