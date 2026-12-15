using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.JSInterop;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class AdminAudit
{
    private string GetActionLabel(string action) => AuditActionLabelService.GetLabel(action, Language);

    private readonly List<MemberAuditLogEntity> _logs = new();
    private string _searchText = string.Empty;
    private string _actionFilter = string.Empty;
    private string _statusFilter = string.Empty;
    private DateTime? _fromDateUtc;
    private DateTime? _toDateUtc;
    private DateTime? _fromDate;
    private DateTime? _toDate;
    private bool _preferencesLoaded;
    private const string SearchKey = "adminAudit.searchText";
    private const string ActionKey = "adminAudit.actionFilter";
    private const string StatusKey = "adminAudit.statusFilter";
    private const string FromDateKey = "adminAudit.fromDate";
    private const string ToDateKey = "adminAudit.toDate";

    private string SearchText
    {
        get => _searchText;
        set
        {
            _searchText = value;
            if (_preferencesLoaded) _ = PersistPreferencesAsync();
        }
    }

    private string ActionFilter
    {
        get => _actionFilter;
        set
        {
            _actionFilter = value;
            if (_preferencesLoaded) _ = PersistPreferencesAsync();
        }
    }

    private string StatusFilter
    {
        get => _statusFilter;
        set
        {
            _statusFilter = value;
            if (_preferencesLoaded) _ = PersistPreferencesAsync();
        }
    }

    private DateTime? FromDate
    {
        get => _fromDate;
        set
        {
            _fromDate = value;
            ApplyFilters();
            if (_preferencesLoaded) _ = PersistPreferencesAsync();
        }
    }

    private DateTime? ToDate
    {
        get => _toDate;
        set
        {
            _toDate = value;
            ApplyFilters();
            if (_preferencesLoaded) _ = PersistPreferencesAsync();
        }
    }

    private IEnumerable<MemberAuditLogEntity> _filteredLogs =>
        _logs.Where(log =>
            string.IsNullOrWhiteSpace(_searchText) ||
            log.Action.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ||
            log.ActorUserName.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ||
            (log.TargetUserName?.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ?? false) ||
            (log.Details?.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ?? false))
        .Where(log => string.IsNullOrWhiteSpace(_actionFilter) || string.Equals(log.Action, _actionFilter, StringComparison.OrdinalIgnoreCase))
        .Where(log => string.IsNullOrWhiteSpace(_statusFilter) ||
            (_statusFilter == "success" && log.Success) ||
            (_statusFilter == "failed" && !log.Success))
        .Where(log => !_fromDateUtc.HasValue || log.CreatedUtc >= _fromDateUtc.Value)
        .Where(log => !_toDateUtc.HasValue || log.CreatedUtc < _toDateUtc.Value);

    protected override async Task OnInitializedAsync()
    {
        await LoadAsync();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            return;
        }

        await LoadPreferencesAsync();
        _preferencesLoaded = true;
        await InvokeAsync(StateHasChanged);
    }

    private async Task LoadAsync()
    {
        await using var db = await DbFactory.CreateDbContextAsync();
        _logs.Clear();
        _logs.AddRange(await db.MemberAuditLogs
            .AsNoTracking()
            .OrderByDescending(x => x.CreatedUtc)
            .Take(500)
            .ToListAsync());
    }

    private void ApplyFilters()
    {
        _fromDateUtc = _fromDate?.Date.ToUniversalTime();
        _toDateUtc = _toDate?.Date.AddDays(1).ToUniversalTime();
    }

    private void ClearFilters()
    {
        _searchText = string.Empty;
        _actionFilter = string.Empty;
        _statusFilter = string.Empty;
        _fromDate = null;
        _toDate = null;
        _fromDateUtc = null;
        _toDateUtc = null;
        if (_preferencesLoaded)
        {
            _ = PersistPreferencesAsync();
        }
    }

    private async Task LoadPreferencesAsync()
    {
        _searchText = await JS.InvokeAsync<string>("monitorSettings.get", SearchKey, _searchText) ?? string.Empty;
        _actionFilter = await JS.InvokeAsync<string>("monitorSettings.get", ActionKey, _actionFilter) ?? string.Empty;
        _statusFilter = await JS.InvokeAsync<string>("monitorSettings.get", StatusKey, _statusFilter) ?? string.Empty;
        _fromDate = await LoadDateAsync(FromDateKey);
        _toDate = await LoadDateAsync(ToDateKey);
        ApplyFilters();
    }

    private async Task PersistPreferencesAsync()
    {
        try
        {
            await JS.InvokeVoidAsync("monitorSettings.set", SearchKey, _searchText);
            await JS.InvokeVoidAsync("monitorSettings.set", ActionKey, _actionFilter);
            await JS.InvokeVoidAsync("monitorSettings.set", StatusKey, _statusFilter);
            await JS.InvokeVoidAsync("monitorSettings.set", FromDateKey, _fromDate?.ToString("yyyy-MM-dd"));
            await JS.InvokeVoidAsync("monitorSettings.set", ToDateKey, _toDate?.ToString("yyyy-MM-dd"));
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
}
