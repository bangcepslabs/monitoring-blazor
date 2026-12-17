using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class SystemStatus
{
    private List<DependencyStatusEntry> _dependencies = [];
    private List<SettingsBackupArchiveEntry> _backups = [];
    private int _warningCount;
    private int? _memberCount;
    private int? _auditCount;
    private string _latestBackupLabel = "";
    private string _latestBackupAgeLabel = "";
    private string _backupPolicyLabel = "";
    private bool _backupIsStale;
    private string? _message;
    private bool _isError;

    protected override async Task OnInitializedAsync()
    {
        await ReloadAsync();
    }

    private async Task ReloadAsync(bool showRefreshMessage = true)
    {
        try
        {
            _dependencies = await DependencyStatusService.GetStatusesAsync();
            _backups = BackupArchiveService.GetRecentArchives(10);
            var policy = BackupArchiveService.GetPolicy();
            _backupPolicyLabel = Language.T($"파일 {policy.KeepCount}개 / {policy.RetentionDays}일", $"{policy.KeepCount} files / {policy.RetentionDays} days");
            _latestBackupLabel = _backups.FirstOrDefault() is { } backup
                ? backup.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")
                : Language.T("백업 없음", "No backup yet");
            _latestBackupAgeLabel = _backups.FirstOrDefault() is { } latestBackup
                ? FormatBackupAge(latestBackup.CreatedUtc)
                : Language.T("백업 없음", "No backup yet");
            _backupIsStale = _backups.FirstOrDefault() is { } staleBackup && staleBackup.CreatedUtc < DateTime.UtcNow.AddDays(policy.RetentionDays * -1);
            _warningCount = _dependencies.Count(x => !x.Healthy) + (_backups.Count == 0 || _backupIsStale ? 1 : 0);

            await using var db = await DbFactory.CreateDbContextAsync();
            _memberCount = await db.Members.CountAsync();
            _auditCount = await db.MemberAuditLogs.CountAsync();
            if (showRefreshMessage)
            {
                _message = Language.T("시스템 상태를 새로 불러왔습니다.", "System status refreshed.");
                _isError = false;
            }
        }
        catch (Exception exception)
        {
            Logger.LogWarning("System status refresh failed ({ErrorType}).", exception.GetType().Name);
            _dependencies = [];
            _backups = [];
            _warningCount = 0;
            _memberCount = null;
            _auditCount = null;
            _latestBackupLabel = Language.T("사용 불가", "Unavailable");
            _latestBackupAgeLabel = Language.T("사용 불가", "Unavailable");
            _backupPolicyLabel = Language.T("사용 불가", "Unavailable");
            _backupIsStale = false;
            _message = Language.T("상태 정보를 불러오지 못했습니다.", "Could not load system status data.");
            _isError = true;
        }

        await InvokeAsync(StateHasChanged);
    }

    private async Task CreateBackupNowAsync()
    {
        var created = await BackupArchiveService.CreateArchiveAsync();
        if (created is null)
        {
            _message = Language.T("백업을 생성하지 못했습니다.", "Backup creation failed.");
            _isError = true;
        }
        else
        {
            _message = Language.T($"백업을 생성했습니다: {created.FileName}", $"Backup created: {created.FileName}");
            _isError = false;
        }

        await ReloadAsync(showRefreshMessage: false);
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        if (bytes < 1024 * 1024)
        {
            return $"{bytes / 1024d:0.0} KB";
        }

        return $"{bytes / 1024d / 1024d:0.0} MB";
    }

    private string FormatBackupAge(DateTime createdUtc)
    {
        var age = DateTime.UtcNow - createdUtc;
        if (age.TotalHours < 1)
        {
            var minutes = Math.Max(1, (int)Math.Round(age.TotalMinutes));
            return Language.T($"{minutes}분 전", $"{minutes} minute{(minutes == 1 ? "" : "s")} ago");
        }

        if (age.TotalDays < 1)
        {
            var hours = Math.Max(1, (int)Math.Round(age.TotalHours));
            return Language.T($"{hours}시간 전", $"{hours} hour{(hours == 1 ? "" : "s")} ago");
        }

        var days = Math.Max(1, (int)Math.Round(age.TotalDays));
        return Language.T($"{days}일 전", $"{days} day{(days == 1 ? "" : "s")} ago");
    }
}
