using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class AdminChangeReport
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
