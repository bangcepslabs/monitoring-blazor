using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.JSInterop;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class AlertHistory
{
    private static string GetAlertTypeBadge(AlertType type) => type switch
    {
        AlertType.Recovery => "text-bg-success",
        AlertType.Anomaly => "text-bg-warning",
        _ => "text-bg-danger"
    };

    private string GetAlertTypeLabel(AlertType type) => type switch
    {
        AlertType.Threshold => Language.T("임계값", "Threshold"),
        AlertType.Recovery => Language.T("복구", "Recovery"),
        AlertType.Anomaly => Language.T("이상 징후", "Anomaly"),
        _ => type.ToString()
    };

    private bool IsAcknowledged(AlertMessage alert) =>
        alert.AcknowledgedUtc.HasValue;

    private async Task AcknowledgeAsync(AlertMessage alert)
    {
        ActionError = null;
        try
        {
            await using var db = await DbFactory.CreateDbContextAsync();
            var entity = await db.AlertEvents.SingleOrDefaultAsync(x => x.Id == alert.Id);
            if (entity is null) return;
            entity.AcknowledgedUtc = DateTime.UtcNow;
            var user = await AuthenticationStateProvider.GetAuthenticationStateAsync();
            entity.AcknowledgedBy = user.User.Identity?.Name ?? "admin";
            await db.SaveChangesAsync();
            await AuditLogService.WriteAsync("alert_acknowledge", null, true, $"Alert {alert.Id} acknowledged.");
            await ReloadAsync(false);
        }
        catch (Exception exception)
        {
            ShowActionError("acknowledge", exception);
        }
    }

    private bool IsSelected(AlertMessage alert) => SelectedAlertIds.Contains(alert.Id);

    private void ToggleSelected(AlertMessage alert, ChangeEventArgs args)
    {
        if (args.Value is true || string.Equals(args.Value?.ToString(), "true", StringComparison.OrdinalIgnoreCase))
            SelectedAlertIds.Add(alert.Id);
        else
            SelectedAlertIds.Remove(alert.Id);
    }

    private async Task AcknowledgeSelectedAsync()
    {
        if (SelectedAlertIds.Count == 0) return;
        ActionError = null;
        try
        {
            await using var db = await DbFactory.CreateDbContextAsync();
            var user = await AuthenticationStateProvider.GetAuthenticationStateAsync();
            var username = user.User.Identity?.Name ?? "admin";
            var acknowledgedUtc = DateTime.UtcNow;
            var acknowledgedCount = await db.AlertEvents
                .Where(x => SelectedAlertIds.Contains(x.Id))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.AcknowledgedUtc, acknowledgedUtc)
                    .SetProperty(x => x.AcknowledgedBy, username));
            await AuditLogService.WriteAsync("alert_acknowledge_bulk", null, true, $"{acknowledgedCount} alert(s) acknowledged.");
            SelectedAlertIds.Clear();
            await ReloadAsync(false);
        }
        catch (Exception exception)
        {
            ShowActionError("bulk acknowledge", exception);
        }
    }

    private async Task UnacknowledgeAsync(AlertMessage alert)
    {
        ActionError = null;
        try
        {
            await using var db = await DbFactory.CreateDbContextAsync();
            var entity = await db.AlertEvents.SingleOrDefaultAsync(x => x.Id == alert.Id);
            if (entity is null) return;
            entity.AcknowledgedUtc = null;
            entity.AcknowledgedBy = null;
            await db.SaveChangesAsync();
            await AuditLogService.WriteAsync("alert_acknowledge_undo", null, true, $"Alert {alert.Id} acknowledgement removed.");
            await ReloadAsync(false);
        }
        catch (Exception exception)
        {
            ShowActionError("undo acknowledge", exception);
        }
    }

    private void ShowActionError(string operation, Exception exception)
    {
        Logger.LogWarning("Alert history {Operation} failed ({ErrorType}).", operation, exception.GetType().Name);
        ActionError = Language.T("\uC54C\uB9BC \uC0C1\uD0DC\uB97C \uBCC0\uACBD\uD558\uC9C0 \uBABB\uD588\uC2B5\uB2C8\uB2E4.", "Could not update alert status.");
    }

}
