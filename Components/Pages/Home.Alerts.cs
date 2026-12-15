using Microsoft.EntityFrameworkCore;
using Microsoft.JSInterop;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class Home
{
    private void LoadAlertSettings()
    {
        var baseSettings = Configuration.GetSection("Monitoring:Alerts").Get<AlertSettings>() ?? new AlertSettings();
        AlertSettings = AlertSettingsRepository.Load(baseSettings);
    }

    private async Task SaveAlertSettings()
    {
        try
        {
            AlertSettingsRepository.Save(AlertSettings);
            await AuditLogService.WriteAsync(
                "alert_settings_update",
                null,
                true,
                "Alert settings updated from the dashboard.",
                CancellationToken.None);
            await JS.InvokeVoidAsync("monitorSettings.showToast", Language.T("알림 규칙을 저장했습니다.", "Alert rules saved."), "success");
        }
        catch
        {
            await JS.InvokeVoidAsync("monitorSettings.showToast", Language.T("알림 규칙 저장에 실패했습니다.", "Alert rules could not be saved."), "danger");
        }
    }

    private async Task LoadRecentAlertsAsync()
    {
        try
        {
            await using var db = await DbFactory.CreateDbContextAsync();
            RecentAlerts = await db.AlertEvents
                .AsNoTracking()
                .OrderByDescending(x => x.TimestampUtc)
                .Take(5)
                .ToListAsync();
        }
        catch
        {
            RecentAlerts = [];
        }
        finally
        {
            RefreshDashboardOverviewCounts();
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task LoadRecentLoginFailuresAsync()
    {
        try
        {
            await using var db = await DbFactory.CreateDbContextAsync();
            RecentLoginFailures = await db.MemberLoginAttempts
                .AsNoTracking()
                .Where(x => !x.Success)
                .OrderByDescending(x => x.CreatedUtc)
                .Take(5)
                .ToListAsync();
        }
        catch
        {
            RecentLoginFailures = [];
        }
        finally
        {
            await InvokeAsync(StateHasChanged);
        }
    }

    private static bool IsWarning(MonitoringInfo info) =>
        !IsCritical(info)
        && (info.Dynamic.CpuInfo.Usage >= 60 || info.Dynamic.MemoryInfo.Usage >= 75 || info.Dynamic.DiskInfo.Percent >= 85);

    private static bool IsCritical(MonitoringInfo info) =>
        info.Dynamic.CpuInfo.Usage >= 85 || info.Dynamic.MemoryInfo.Usage >= 90 || info.Dynamic.DiskInfo.Percent >= 95;

    private bool IsAlertAcknowledged(AlertEventEntity alert) =>
        AcknowledgedAlerts.Contains(BuildAlertKey(alert.Hostname, alert.Metric));

    private async Task AcknowledgeAlert(AlertEventEntity alert)
    {
        await AlertSuppressor.SetPersistedAsync(
            alert.Hostname,
            alert.Metric,
            DateTime.UtcNow.AddHours(24),
            "Acknowledged from dashboard",
            "ack");
        AcknowledgedAlerts.Add(BuildAlertKey(alert.Hostname, alert.Metric));
    }

    private static string BuildAlertKey(string hostname, string metric) => $"{hostname}::{metric}";

    private static int GetHostSeverity(HostState host)
    {
        if (!host.IsOnline)
        {
            return 3;
        }

        if (IsCritical(host.Info))
        {
            return 2;
        }

        if (IsWarning(host.Info))
        {
            return 1;
        }

        return 0;
    }
}
