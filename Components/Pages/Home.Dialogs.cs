using Microsoft.JSInterop;
using Microsoft.AspNetCore.Components.Web;

namespace Monitoring.Blazor.Components.Pages;

public partial class Home
{
    private void ToggleAlertPanel()
    {
        ShowAlertPanel = !ShowAlertPanel;
    }

    private void CloseAlertPanel()
    {
        ShowAlertPanel = false;
    }

    [JSInvokable]
    public Task OnAlertDialogClosedAsync() => InvokeAsync(CloseAlertPanel);

    private void ToggleSqlAccessPanel()
    {
        ShowSqlAccessPanel = !ShowSqlAccessPanel;
        if (ShowSqlAccessPanel && SelectedSqlHost is null && Hosts.Count > 0)
        {
            _ = SelectSqlHost(OrderedHosts.First().Info.Hostname);
        }
    }

    private void CloseSqlAccessPanel()
    {
        ShowSqlAccessPanel = false;
    }

    [JSInvokable]
    public Task OnSqlAccessDialogClosedAsync() => InvokeAsync(() =>
    {
        if (!ShowSqlAccessPanel)
        {
            return;
        }

        ShowSqlAccessPanel = false;
        StateHasChanged();
    });

    private void ToggleManageMenu()
    {
        ShowManageMenu = !ShowManageMenu;
    }

    private void CloseManageMenu()
    {
        ShowManageMenu = false;
    }

    private void HandleManageMenuKeyDown(KeyboardEventArgs args)
    {
        if (args.Key != "Escape" || !ShowManageMenu)
        {
            return;
        }

        ShowManageMenu = false;
        _restoreManageMenuFocus = true;
    }
}
