using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.JSInterop;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class AlertHistory
{
    private async Task LoadPreferencesAsync()
    {
        _searchText = LimitSearchText(await JS.InvokeAsync<string>("monitorSettings.get", SearchKey, _searchText));
        _hostFilter = LimitSearchText((await JS.InvokeAsync<string>("monitorSettings.get", HostKey, _hostFilter))?.Trim());
        _typeFilter = await JS.InvokeAsync<string>("monitorSettings.get", TypeKey, _typeFilter) ?? string.Empty;
        _statusFilter = await JS.InvokeAsync<string>("monitorSettings.get", StatusKey, _statusFilter) ?? string.Empty;
        _fromDate = await LoadDateAsync(FromDateKey);
        _toDate = await LoadDateAsync(ToDateKey);
        _pageSize = await JS.InvokeAsync<int>("monitorSettings.get", PageSizeKey, _pageSize);
        _pageSize = _pageSize is 10 or 30 or 50 or 100 ? _pageSize : 30;
        _currentPage = 1;
    }

    private async Task PersistPreferencesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await JS.InvokeVoidAsync("monitorSettings.set", cancellationToken, SearchKey, _searchText);
            await JS.InvokeVoidAsync("monitorSettings.set", cancellationToken, HostKey, _hostFilter);
            await JS.InvokeVoidAsync("monitorSettings.set", cancellationToken, TypeKey, _typeFilter);
            await JS.InvokeVoidAsync("monitorSettings.set", cancellationToken, StatusKey, _statusFilter);
            await JS.InvokeVoidAsync("monitorSettings.set", cancellationToken, FromDateKey, _fromDate?.ToString("yyyy-MM-dd"));
            await JS.InvokeVoidAsync("monitorSettings.set", cancellationToken, ToDateKey, _toDate?.ToString("yyyy-MM-dd"));
            await JS.InvokeVoidAsync("monitorSettings.set", cancellationToken, PageSizeKey, _pageSize);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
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

    private static string LimitSearchText(string? value)
    {
        var searchText = value ?? string.Empty;
        return searchText.Length <= MaxSearchLength ? searchText : searchText[..MaxSearchLength];
    }

}
