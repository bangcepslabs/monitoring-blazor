using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.JSInterop;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class AlertHistory : IDisposable
{
    private readonly AsyncDebouncer _filterDebouncer = new(TimeSpan.FromMilliseconds(250));
    private readonly List<AlertMessage> _alerts = [];
    private string _searchText = string.Empty;
    private string _hostFilter = string.Empty;
    private string _typeFilter = string.Empty;
    private string _statusFilter = string.Empty;
    private DateTime? _fromDate;
    private DateTime? _toDate;
    private int _pageSize = 30;
    private int _currentPage = 1;
    private int _totalAlertCount;
    private int _thresholdCount;
    private int _recoveryCount;
    private int _anomalyCount;
    private HashSet<long> SelectedAlertIds { get; } = [];
    private int TotalAlertCount => _totalAlertCount;
    private int ThresholdCount => _thresholdCount;
    private int RecoveryCount => _recoveryCount;
    private int AnomalyCount => _anomalyCount;
    private bool _preferencesLoaded;
    private long _reloadSequence;
    private const string SearchKey = "alertHistory.searchText";
    private const string HostKey = "alertHistory.hostFilter";
    private const string TypeKey = "alertHistory.typeFilter";
    private const string StatusKey = "alertHistory.statusFilter";
    private const string FromDateKey = "alertHistory.fromDate";
    private const string ToDateKey = "alertHistory.toDate";
    private const string PageSizeKey = "alertHistory.pageSize";

    private string SearchText
    {
        get => _searchText;
        set
        {
            _searchText = value;
            _currentPage = 1;
            QueueFilterUpdate();
        }
    }

    private string HostFilter
    {
        get => _hostFilter;
        set
        {
            _hostFilter = value;
            _currentPage = 1;
            QueueFilterUpdate();
        }
    }

    private string TypeFilter
    {
        get => _typeFilter;
        set
        {
            _typeFilter = value;
            _currentPage = 1;
            QueueFilterUpdate();
        }
    }

    private string StatusFilter
    {
        get => _statusFilter;
        set
        {
            _statusFilter = value;
            _currentPage = 1;
            QueueFilterUpdate();
        }
    }

    private DateTime? FromDate
    {
        get => _fromDate;
        set
        {
            _fromDate = value;
            _currentPage = 1;
            QueueFilterUpdate();
        }
    }

    private DateTime? ToDate
    {
        get => _toDate;
        set
        {
            _toDate = value;
            _currentPage = 1;
            QueueFilterUpdate();
        }
    }

    private int PageSize
    {
        get => _pageSize;
        set
        {
            _pageSize = value is 10 or 30 or 50 or 100 ? value : 30;
            _currentPage = 1;
            QueueFilterUpdate();
        }
    }

    private IEnumerable<string> Hosts => _alerts.Select(x => x.Hostname).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x);

    private List<AlertMessage> FilteredAlerts => _alerts;

    private List<AlertMessage> PagedAlerts => FilteredAlerts;

    private int TotalPages => Math.Max(1, (int)Math.Ceiling(_totalAlertCount / (double)_pageSize));
    private bool IsFirstPage => _currentPage <= 1;
    private bool IsLastPage => _currentPage >= TotalPages;
    private int DisplayRangeStart => _totalAlertCount == 0 ? 0 : ((_currentPage - 1) * _pageSize) + 1;
    private int DisplayRangeEnd => Math.Min(_currentPage * _pageSize, _totalAlertCount);

    protected override async Task OnInitializedAsync()
    {
        await ReloadAsync();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            return;
        }

        await LoadPreferencesAsync();
        _preferencesLoaded = true;
        await ReloadAsync(false);
        await InvokeAsync(StateHasChanged);
    }

    private async Task ReloadAsync(bool resetPage = true, CancellationToken cancellationToken = default)
    {
        var reloadSequence = Interlocked.Increment(ref _reloadSequence);
        var pageSize = _pageSize;
        var requestedPage = resetPage ? 1 : _currentPage;
        await using var db = await DbFactory.CreateDbContextAsync(cancellationToken);
        var query = db.AlertEvents.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(_searchText))
        {
            query = query.Where(x => x.Hostname.Contains(_searchText) || x.Metric.Contains(_searchText) || x.Message.Contains(_searchText) || x.Ip.Contains(_searchText));
        }
        if (!string.IsNullOrWhiteSpace(_hostFilter)) query = query.Where(x => x.Hostname == _hostFilter);
        if (Enum.TryParse<AlertType>(_typeFilter, true, out var type)) query = query.Where(x => x.Type == type);
        if (_fromDate.HasValue) query = query.Where(x => x.TimestampUtc >= _fromDate.Value.Date.ToUniversalTime());
        if (_toDate.HasValue) query = query.Where(x => x.TimestampUtc < _toDate.Value.Date.AddDays(1).ToUniversalTime());

        if (_statusFilter == "acknowledged") query = query.Where(x => x.AcknowledgedUtc != null);
        if (_statusFilter == "open") query = query.Where(x => x.AcknowledgedUtc == null);

        var totalAlertCount = await query.CountAsync(cancellationToken);
        var thresholdCount = await query.CountAsync(x => x.Type == AlertType.Threshold, cancellationToken);
        var recoveryCount = await query.CountAsync(x => x.Type == AlertType.Recovery, cancellationToken);
        var anomalyCount = await query.CountAsync(x => x.Type == AlertType.Anomaly, cancellationToken);
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalAlertCount / (double)pageSize));
        var currentPage = Math.Min(requestedPage, totalPages);
        var alerts = await db.AlertEvents
            .Where(x => query.Select(y => y.Id).Contains(x.Id))
            .OrderByDescending(x => x.TimestampUtc)
            .Skip((currentPage - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new AlertMessage(x.Hostname, x.Ip, x.Os, x.Metric, x.Value, x.Threshold, x.Message, x.Type, x.TimestampUtc, x.Id, x.AcknowledgedUtc, x.AcknowledgedBy))
            .ToListAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (reloadSequence != Interlocked.Read(ref _reloadSequence))
        {
            return;
        }

        _totalAlertCount = totalAlertCount;
        _thresholdCount = thresholdCount;
        _recoveryCount = recoveryCount;
        _anomalyCount = anomalyCount;
        _currentPage = currentPage;
        _alerts.Clear();
        _alerts.AddRange(alerts);
        await InvokeAsync(StateHasChanged);
    }

    private void QueueFilterUpdate()
    {
        if (!_preferencesLoaded)
        {
            return;
        }

        Interlocked.Increment(ref _reloadSequence);
        _ = _filterDebouncer.ScheduleAsync(ApplyFilterUpdateAsync);
    }

    private async Task ApplyFilterUpdateAsync(CancellationToken cancellationToken)
    {
        try
        {
            await PersistPreferencesAsync(cancellationToken);
            await ReloadAsync(resetPage: false, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A newer filter value replaced this pending update.
        }
        catch (Exception exception)
        {
            Logger.LogWarning("Alert history filter update failed ({ErrorType}).", exception.GetType().Name);
        }
    }

    private void ClearFilters()
    {
        _searchText = string.Empty;
        _hostFilter = string.Empty;
        _typeFilter = string.Empty;
        _statusFilter = string.Empty;
        _fromDate = null;
        _toDate = null;
        _currentPage = 1;
        if (_preferencesLoaded)
        {
            QueueFilterUpdate();
        }
    }

    private async Task PreviousPage()
    {
        if (_currentPage > 1)
        {
            _currentPage--;
            var pendingFilterUpdate = _filterDebouncer.IsPending;
            _filterDebouncer.Cancel();
            if (pendingFilterUpdate)
            {
                await PersistPreferencesAsync();
            }
            await ReloadAsync(false);
        }
    }

    private async Task NextPage()
    {
        if (_currentPage < TotalPages)
        {
            _currentPage++;
            var pendingFilterUpdate = _filterDebouncer.IsPending;
            _filterDebouncer.Cancel();
            if (pendingFilterUpdate)
            {
                await PersistPreferencesAsync();
            }
            await ReloadAsync(false);
        }
    }

    private async Task LoadPreferencesAsync()
    {
        _searchText = await JS.InvokeAsync<string>("monitorSettings.get", SearchKey, _searchText) ?? string.Empty;
        _hostFilter = await JS.InvokeAsync<string>("monitorSettings.get", HostKey, _hostFilter) ?? string.Empty;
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
        await using var db = await DbFactory.CreateDbContextAsync();
        var entity = await db.AlertEvents.SingleOrDefaultAsync(x => x.Id == alert.Id);
        if (entity is null) return;
        entity.AcknowledgedUtc = DateTime.UtcNow;
        var user = await AuthenticationStateProvider.GetAuthenticationStateAsync();
        entity.AcknowledgedBy = user.User.Identity?.Name ?? "admin";
        await db.SaveChangesAsync();
        await AuditLogService.WriteAsync("alert_acknowledge", null, true, $"Alert {alert.Id} acknowledged.");
        await InvokeAsync(StateHasChanged);
        await ReloadAsync(false);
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
        await using var db = await DbFactory.CreateDbContextAsync();
        var user = await AuthenticationStateProvider.GetAuthenticationStateAsync();
        var username = user.User.Identity?.Name ?? "admin";
        var alerts = await db.AlertEvents.Where(x => SelectedAlertIds.Contains(x.Id)).ToListAsync();
        foreach (var alert in alerts)
        {
            alert.AcknowledgedUtc = DateTime.UtcNow;
            alert.AcknowledgedBy = username;
        }
        await db.SaveChangesAsync();
        await AuditLogService.WriteAsync("alert_acknowledge_bulk", null, true, $"{alerts.Count} alert(s) acknowledged.");
        SelectedAlertIds.Clear();
        await ReloadAsync(false);
    }

    private async Task UnacknowledgeAsync(AlertMessage alert)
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

    public void Dispose()
    {
        _filterDebouncer.Dispose();
        Interlocked.Increment(ref _reloadSequence);
    }
}
