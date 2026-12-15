using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class DataHealth
{
    private const int MaxStaleHostsToDisplay = 20;
    private List<DatabaseTableSizeRow> Tables { get; set; } = [];
    private List<ApiMetricSnapshot> ApiMetrics { get; set; } = [];
    private static readonly string[] WorkerNames = ["server-monitor", "snapshot-persistence", "alert-worker", "alert-persistence"];
    private List<string> StaleHosts { get; set; } = [];
    private int StaleHostCount { get; set; }
    private bool IsLoading { get; set; }
    private string? LoadError { get; set; }
    private bool IsCleaning { get; set; }
    private string? CleanupMessage { get; set; }
    private int SnapshotDays => Configuration.GetValue("Monitoring:Retention:SnapshotDays", 30);
    private int AlertDays => Configuration.GetValue("Monitoring:Retention:AlertDays", 90);
    private int LogStatsDays => Configuration.GetValue("Monitoring:Retention:LogIpDailyStatDays", 365);
    private int CleanupMinutes => Configuration.GetValue("Monitoring:Retention:CleanupIntervalMinutes", 60);

    protected override Task OnInitializedAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        IsLoading = true;
        LoadError = null;
        try
        {
            await using var db = await DbFactory.CreateDbContextAsync();
            Tables = await db.DatabaseTableSizes
                .FromSqlRaw(AdminMonitoringEndpointExtensions.DatabaseTableSizeQuery)
                .AsNoTracking()
                .ToListAsync();
            ApiMetrics = ApiMetricsState.GetSnapshot().ToList();
            var hosts = MonitorState.GetSnapshot(TimeSpan.FromSeconds(15));
            StaleHostCount = hosts.Count(host => !host.IsOnline);
            StaleHosts = hosts
                .Where(host => !host.IsOnline)
                .Take(MaxStaleHostsToDisplay)
                .Select(host => host.Info.Hostname)
                .ToList();
        }
        catch
        {
            LoadError = Language.T("저장 공간 정보를 불러오지 못했습니다.", "Could not load storage metrics.");
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task CleanupAsync()
    {
        IsCleaning = true;
        CleanupMessage = null;
        try
        {
            var result = await CleanupService.CleanupAsync();
            CleanupMessage = Language.T(
                $"정리 완료: 스냅샷 {result.Snapshots:N0}, 알림 {result.Alerts:N0}, 알림 발송 기록 {result.AlertDeliveries:N0}, 비밀번호 재설정 메일 {result.PasswordResetDeliveries:N0}, IP 통계 {result.Stats:N0}, API 메트릭 {result.ApiMetrics:N0}, 만료 억제 {result.Suppressions:N0}건 삭제.",
                $"Cleanup completed: deleted {result.Snapshots:N0} snapshots, {result.Alerts:N0} alerts, {result.AlertDeliveries:N0} alert deliveries, {result.PasswordResetDeliveries:N0} password reset deliveries, {result.Stats:N0} IP statistics, {result.ApiMetrics:N0} API metrics, and {result.Suppressions:N0} expired suppressions.");
            await LoadAsync();
        }
        catch
        {
            CleanupMessage = Language.T("정리에 실패했습니다. 서버 로그를 확인하세요.", "Cleanup failed. Check the server logs.");
        }
        finally
        {
            IsCleaning = false;
        }
    }
}
