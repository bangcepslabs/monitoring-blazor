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
        }
        catch (Exception exception)
        {
            Logger.LogWarning("Alert rule settings save failed ({ErrorType}).", exception.GetType().Name);
            await JS.InvokeVoidAsync("monitorSettings.showToast", Language.T("알림 규칙 저장에 실패했습니다.", "Alert rules could not be saved."), "danger");
            return;
        }

        await AuditLogService.WriteAsync(
            "alert_settings_update",
            null,
            true,
            "Alert settings updated from the dashboard.",
            CancellationToken.None);
        try
        {
            await JS.InvokeVoidAsync("monitorSettings.showToast", Language.T("알림 규칙을 저장했습니다.", "Alert rules saved."), "success");
        }
        catch (JSException)
        {
            // The settings are already persisted; the browser toast is supplementary feedback.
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
        catch (Exception exception)
        {
            Logger.LogWarning("Recent alert history load failed ({ErrorType}).", exception.GetType().Name);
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
        catch (Exception exception)
        {
            Logger.LogWarning("Recent login failure history load failed ({ErrorType}).", exception.GetType().Name);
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
        var persisted = await AlertSuppressor.SetPersistedAsync(
            alert.Hostname,
            alert.Metric,
            DateTime.UtcNow.AddHours(24),
            "Acknowledged from dashboard",
            "ack");
        if (!persisted)
        {
            try
            {
                await JS.InvokeVoidAsync(
                    "monitorSettings.showToast",
                    Language.T("알림 확인을 저장하지 못했습니다. 잠시 후 다시 시도하세요.", "The alert acknowledgement could not be saved. Try again shortly."),
                    "danger");
            }
            catch (JSException)
            {
                // The failed save must not be represented as acknowledged when browser feedback is unavailable.
            }

            return;
        }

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
