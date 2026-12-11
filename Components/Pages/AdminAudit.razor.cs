using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.JSInterop;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class AdminAudit
{
    private string GetActionLabel(string action) => action switch
    {
        "member_create" => Language.T("사용자 생성", "User created"),
        "member_register" => Language.T("회원가입", "User registered"),
        "member_update" => Language.T("사용자 정보 수정", "User updated"),
        "login" => Language.T("로그인", "Sign-in"),
        "logout" => Language.T("로그아웃", "Sign-out"),
        "two_factor" => Language.T("2차 인증 변경", "Two-factor authentication changed"),
        "member_active" => Language.T("계정 상태 변경", "Account status changed"),
        "member_role" => Language.T("사용자 역할 변경", "User role changed"),
        "member_display_name" => Language.T("표시 이름 변경", "Display name changed"),
        "password_change" => Language.T("비밀번호 변경", "Password changed"),
        "password_reset_request" => Language.T("비밀번호 재설정 요청", "Password reset requested"),
        "password_reset_confirm" => Language.T("비밀번호 재설정 완료", "Password reset completed"),
        "alert_settings_update" => Language.T("알림 설정 변경", "Alert settings updated"),
        "security_settings_update" => Language.T("보안 설정 변경", "Security settings updated"),
        "email_settings_update" => Language.T("이메일 설정 변경", "Email settings updated"),
        "sql_target_update" => Language.T("SQL 연결 설정 변경", "SQL connection settings updated"),
        "sql_target_remove" => Language.T("SQL 연결 설정 삭제", "SQL connection settings removed"),
        "settings_backup" => Language.T("설정 백업", "Settings backed up"),
        "settings_restore" => Language.T("설정 복원", "Settings restored"),
        "notification_settings_update" => Language.T("알림 채널 설정 변경", "Notification settings updated"),
        _ => action
    };

    private readonly List<MemberAuditLogEntity> _logs = new();
    private string _searchText = string.Empty;
    private string _actionFilter = string.Empty;
    private string _statusFilter = string.Empty;
    private DateTime? _fromDateUtc;
    private DateTime? _toDateUtc;
    private DateTime? _fromDate;
    private DateTime? _toDate;
    private bool _preferencesLoaded;
    private const string SearchKey = "adminAudit.searchText";
    private const string ActionKey = "adminAudit.actionFilter";
    private const string StatusKey = "adminAudit.statusFilter";
    private const string FromDateKey = "adminAudit.fromDate";
    private const string ToDateKey = "adminAudit.toDate";

    private string SearchText
    {
        get => _searchText;
        set
        {
            _searchText = value;
            if (_preferencesLoaded) _ = PersistPreferencesAsync();
        }
    }

    private string ActionFilter
    {
        get => _actionFilter;
        set
        {
            _actionFilter = value;
            if (_preferencesLoaded) _ = PersistPreferencesAsync();
        }
    }

    private string StatusFilter
    {
        get => _statusFilter;
        set
        {
            _statusFilter = value;
            if (_preferencesLoaded) _ = PersistPreferencesAsync();
        }
    }

    private DateTime? FromDate
    {
        get => _fromDate;
        set
        {
            _fromDate = value;
            ApplyFilters();
            if (_preferencesLoaded) _ = PersistPreferencesAsync();
        }
    }

    private DateTime? ToDate
    {
        get => _toDate;
        set
        {
            _toDate = value;
            ApplyFilters();
            if (_preferencesLoaded) _ = PersistPreferencesAsync();
        }
    }

    private IEnumerable<MemberAuditLogEntity> _filteredLogs =>
        _logs.Where(log =>
            string.IsNullOrWhiteSpace(_searchText) ||
            log.Action.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ||
            log.ActorUserName.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ||
            (log.TargetUserName?.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ?? false) ||
            (log.Details?.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ?? false))
        .Where(log => string.IsNullOrWhiteSpace(_actionFilter) || string.Equals(log.Action, _actionFilter, StringComparison.OrdinalIgnoreCase))
        .Where(log => string.IsNullOrWhiteSpace(_statusFilter) ||
            (_statusFilter == "success" && log.Success) ||
            (_statusFilter == "failed" && !log.Success))
        .Where(log => !_fromDateUtc.HasValue || log.CreatedUtc >= _fromDateUtc.Value)
        .Where(log => !_toDateUtc.HasValue || log.CreatedUtc < _toDateUtc.Value);

    protected override async Task OnInitializedAsync()
    {
        await LoadAsync();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            return;
        }

        await LoadPreferencesAsync();
        _preferencesLoaded = true;
        await InvokeAsync(StateHasChanged);
    }

    private async Task LoadAsync()
    {
        await using var db = await DbFactory.CreateDbContextAsync();
        _logs.Clear();
        _logs.AddRange(await db.MemberAuditLogs
            .OrderByDescending(x => x.CreatedUtc)
            .Take(500)
            .ToListAsync());
    }

    private void ApplyFilters()
    {
        _fromDateUtc = _fromDate?.Date.ToUniversalTime();
        _toDateUtc = _toDate?.Date.AddDays(1).ToUniversalTime();
    }

    private void ClearFilters()
    {
        _searchText = string.Empty;
        _actionFilter = string.Empty;
        _statusFilter = string.Empty;
        _fromDate = null;
        _toDate = null;
        _fromDateUtc = null;
        _toDateUtc = null;
        if (_preferencesLoaded)
        {
            _ = PersistPreferencesAsync();
        }
    }

    private async Task LoadPreferencesAsync()
    {
        _searchText = await JS.InvokeAsync<string>("monitorSettings.get", SearchKey, _searchText) ?? string.Empty;
        _actionFilter = await JS.InvokeAsync<string>("monitorSettings.get", ActionKey, _actionFilter) ?? string.Empty;
        _statusFilter = await JS.InvokeAsync<string>("monitorSettings.get", StatusKey, _statusFilter) ?? string.Empty;
        _fromDate = await LoadDateAsync(FromDateKey);
        _toDate = await LoadDateAsync(ToDateKey);
        ApplyFilters();
    }

    private async Task PersistPreferencesAsync()
    {
        try
        {
            await JS.InvokeVoidAsync("monitorSettings.set", SearchKey, _searchText);
            await JS.InvokeVoidAsync("monitorSettings.set", ActionKey, _actionFilter);
            await JS.InvokeVoidAsync("monitorSettings.set", StatusKey, _statusFilter);
            await JS.InvokeVoidAsync("monitorSettings.set", FromDateKey, _fromDate?.ToString("yyyy-MM-dd"));
            await JS.InvokeVoidAsync("monitorSettings.set", ToDateKey, _toDate?.ToString("yyyy-MM-dd"));
        }
        catch
        {
        }
    }

    private async Task<DateTime?> LoadDateAsync(string key)
    {
        var value = await JS.InvokeAsync<string>("monitorSettings.get", key, null);
        return DateTime.TryParse(value, out var parsed) ? parsed.Date : null;
    }
}
