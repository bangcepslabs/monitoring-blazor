using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class Home
{
    private DashboardOverviewCounts _dashboardOverviewCounts;

    private readonly record struct DashboardOverviewCounts(
        int OnlineHosts,
        int OfflineHosts,
        int WarningHosts,
        int CriticalHosts,
        int ThresholdAlerts,
        int RecoveryAlerts,
        int AnomalyAlerts);

    private DashboardOverviewCounts GetDashboardOverviewCounts() => _dashboardOverviewCounts;

    private void RefreshDashboardOverviewCounts()
    {
        var onlineHosts = 0;
        var offlineHosts = 0;
        var warningHosts = 0;
        var criticalHosts = 0;
        foreach (var host in Hosts)
        {
            if (!host.IsOnline)
            {
                offlineHosts++;
                continue;
            }

            onlineHosts++;
            if (IsCritical(host.Info))
                criticalHosts++;
            else if (IsWarning(host.Info))
                warningHosts++;
        }

        var thresholdAlerts = 0;
        var recoveryAlerts = 0;
        var anomalyAlerts = 0;
        foreach (var alert in RecentAlerts)
        {
            switch (alert.Type)
            {
                case AlertType.Threshold:
                    thresholdAlerts++;
                    break;
                case AlertType.Recovery:
                    recoveryAlerts++;
                    break;
                case AlertType.Anomaly:
                    anomalyAlerts++;
                    break;
            }
        }

        _dashboardOverviewCounts = new DashboardOverviewCounts(
            onlineHosts,
            offlineHosts,
            warningHosts,
            criticalHosts,
            thresholdAlerts,
            recoveryAlerts,
            anomalyAlerts);
    }
}
