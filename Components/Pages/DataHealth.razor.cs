using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class DataHealth
{
    private List<DatabaseTableSizeRow> Tables { get; set; } = [];
    private List<ApiMetricSnapshot> ApiMetrics { get; set; } = [];
    private static readonly string[] WorkerNames = ["server-monitor", "snapshot-persistence", "alert-worker", "alert-persistence"];
    private List<string> StaleHosts { get; set; } = [];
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
            Tables = await db.DatabaseTableSizes.FromSqlRaw("""
SELECT t.name AS TableName, SUM(p.rows) AS RowCount,
       CAST(SUM(a.total_pages) * 8.0 / 1024 AS decimal(12,2)) AS SizeMb
FROM sys.tables t JOIN sys.indexes i ON t.object_id=i.object_id
JOIN sys.partitions p ON i.object_id=p.object_id AND i.index_id=p.index_id
JOIN sys.allocation_units a ON p.partition_id=a.container_id
WHERE t.name IN ('HostSnapshots','AlertEvents','LogIpDailyStats','AlertSuppressions','ApiMetricBuckets')
GROUP BY t.name ORDER BY SizeMb DESC
""").AsNoTracking().ToListAsync();
            ApiMetrics = ApiMetricsState.GetSnapshot().ToList();
            StaleHosts = MonitorState.GetSnapshot(TimeSpan.FromSeconds(15)).Where(x => !x.IsOnline).Select(x => x.Info.Hostname).ToList();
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
            await CleanupService.CleanupAsync();
            CleanupMessage = Language.T("정리가 완료되었습니다.", "Cleanup completed.");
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
