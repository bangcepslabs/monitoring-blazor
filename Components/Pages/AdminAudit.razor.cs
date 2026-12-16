using System.Globalization;
using Microsoft.JSInterop;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class AdminAudit : IDisposable
{
    private string GetActionLabel(string action) => AuditActionLabelService.GetLabel(action, Language);

    private readonly AsyncDebouncer _filterDebouncer = new(TimeSpan.FromMilliseconds(250));
    private readonly List<MemberAuditLogEntity> _logs = new();
    private string _searchText = string.Empty;
    private string _actionFilter = string.Empty;
    private string _statusFilter = string.Empty;
    private DateTime? _fromDateUtc;
    private DateTime? _toDateUtc;
    private DateTime? _fromDate;
    private DateTime? _toDate;
    private bool _preferencesLoaded;
    private int _currentPage = 1;
    private int _totalCount;
    private long _reloadSequence;
    private string? LoadError { get; set; }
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
            _searchText = MemberAuditLogQueryService.NormalizeSearch(value);
            _currentPage = 1;
            QueueFilterUpdate();
        }
    }

    private string ActionFilter
    {
        get => _actionFilter;
        set
        {
            _actionFilter = value;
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
            ApplyFilters();
        }
    }

    private DateTime? ToDate
    {
        get => _toDate;
        set
        {
            _toDate = value;
            ApplyFilters();
        }
    }

    private int TotalPages => Math.Max(1, (int)Math.Ceiling(_totalCount / (double)MemberAuditLogQueryService.PageSize));
    private int DisplayRangeStart => _totalCount == 0 ? 0 : ((_currentPage - 1) * MemberAuditLogQueryService.PageSize) + 1;
    private int DisplayRangeEnd => Math.Min(_currentPage * MemberAuditLogQueryService.PageSize, _totalCount);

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

        try
        {
            await LoadPreferencesAsync();
        }
        catch (Exception exception)
        {
            Logger.LogWarning("Admin audit preferences could not be loaded ({ErrorType}).", exception.GetType().Name);
        }
        _preferencesLoaded = true;
        await ReloadAsync();
        await InvokeAsync(StateHasChanged);
    }

    private async Task LoadAsync()
    {
        _currentPage = 1;
        await ReloadAsync();
    }

    private async Task ReloadAsync(bool resetPage = false, CancellationToken cancellationToken = default)
    {
        var reloadSequence = Interlocked.Increment(ref _reloadSequence);
        var requestedPage = resetPage ? 1 : _currentPage;
        try
        {
            var result = await AuditQuery.GetAuditPageAsync(
                _searchText,
                _actionFilter,
                _statusFilter,
                _fromDateUtc,
                _toDateUtc,
                requestedPage,
                cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (reloadSequence != Interlocked.Read(ref _reloadSequence))
            {
                return;
            }

            _totalCount = result.TotalCount;
            _currentPage = result.CurrentPage;
            _logs.Clear();
            _logs.AddRange(result.Items);
            LoadError = null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            if (reloadSequence == Interlocked.Read(ref _reloadSequence))
            {
                ShowLoadError(exception);
            }
        }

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
            await ReloadAsync(resetPage: true, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A newer filter value replaced this pending update.
        }
        catch (Exception exception)
        {
            ShowLoadError(exception);
        }
    }

    private async Task PreviousPageAsync()
    {
        if (_currentPage <= 1)
        {
            return;
        }

        if (_filterDebouncer.IsPending)
        {
            await PersistPreferencesAsync();
        }
        _filterDebouncer.Cancel();
        _currentPage--;
        await ReloadAsync();
    }

    private async Task NextPageAsync()
    {
        if (_currentPage >= TotalPages)
        {
            return;
        }

        if (_filterDebouncer.IsPending)
        {
            await PersistPreferencesAsync();
        }
        _filterDebouncer.Cancel();
        _currentPage++;
        await ReloadAsync();
    }

    private void ApplyFilters()
    {
        _fromDateUtc = _fromDate?.Date.ToUniversalTime();
        _toDateUtc = _toDate?.Date.AddDays(1).ToUniversalTime();
        _currentPage = 1;
        QueueFilterUpdate();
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
        _currentPage = 1;
        QueueFilterUpdate();
    }

    private async Task LoadPreferencesAsync()
    {
        _searchText = MemberAuditLogQueryService.NormalizeSearch(await JS.InvokeAsync<string>("monitorSettings.get", SearchKey, _searchText));
        _actionFilter = await JS.InvokeAsync<string>("monitorSettings.get", ActionKey, _actionFilter) ?? string.Empty;
        _statusFilter = await JS.InvokeAsync<string>("monitorSettings.get", StatusKey, _statusFilter) ?? string.Empty;
        _fromDate = await LoadDateAsync(FromDateKey);
        _toDate = await LoadDateAsync(ToDateKey);
        ApplyFilters();
    }

    private async Task PersistPreferencesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await JS.InvokeVoidAsync("monitorSettings.set", cancellationToken, SearchKey, _searchText);
            await JS.InvokeVoidAsync("monitorSettings.set", cancellationToken, ActionKey, _actionFilter);
            await JS.InvokeVoidAsync("monitorSettings.set", cancellationToken, StatusKey, _statusFilter);
            await JS.InvokeVoidAsync("monitorSettings.set", cancellationToken, FromDateKey, _fromDate?.ToString("yyyy-MM-dd"));
            await JS.InvokeVoidAsync("monitorSettings.set", cancellationToken, ToDateKey, _toDate?.ToString("yyyy-MM-dd"));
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

    private void ShowLoadError(Exception exception)
    {
        Logger.LogWarning("Admin audit query failed ({ErrorType}).", exception.GetType().Name);
        LoadError = Language.T("조회에 실패했습니다.", "Could not load audit log data.");
        _logs.Clear();
        _totalCount = 0;
        _currentPage = 1;
    }

    public void Dispose() => _filterDebouncer.Dispose();
}
