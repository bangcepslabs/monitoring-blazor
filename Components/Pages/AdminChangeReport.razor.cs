using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class AdminChangeReport : IDisposable
{
    private readonly AsyncDebouncer _filterDebouncer = new(TimeSpan.FromMilliseconds(250));
    private readonly List<MemberAuditLogEntity> _logs = [];
    private string _searchText = string.Empty;
    private string _categoryFilter = string.Empty;
    private DateTime? _fromDate;
    private DateTime? _toDate;
    private int _currentPage = 1;
    private int _totalCount;
    private int _configurationChangeCount;
    private int _securityChangeCount;
    private int _restoreCount;
    private int _accessChangeCount;
    private long _reloadSequence;
    private string? LoadError { get; set; }

    private string GetActionLabel(string action) => AuditActionLabelService.GetLabel(action, Language);

    private string SearchText
    {
        get => _searchText;
        set
        {
            _searchText = MemberAuditLogQueryService.NormalizeSearch(value);
            QueueFilterUpdate();
        }
    }

    private string CategoryFilter
    {
        get => _categoryFilter;
        set
        {
            _categoryFilter = value;
            QueueFilterUpdate();
        }
    }

    private DateTime? FromDate
    {
        get => _fromDate;
        set
        {
            _fromDate = value;
            QueueFilterUpdate();
        }
    }

    private DateTime? ToDate
    {
        get => _toDate;
        set
        {
            _toDate = value;
            QueueFilterUpdate();
        }
    }

    private int TotalPages => Math.Max(1, (int)Math.Ceiling(_totalCount / (double)MemberAuditLogQueryService.PageSize));
    private int DisplayRangeStart => _totalCount == 0 ? 0 : ((_currentPage - 1) * MemberAuditLogQueryService.PageSize) + 1;
    private int DisplayRangeEnd => Math.Min(_currentPage * MemberAuditLogQueryService.PageSize, _totalCount);

    protected override Task OnInitializedAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        try
        {
            var summary = await AuditQuery.GetChangeReportSummaryAsync();
            _configurationChangeCount = summary.ConfigurationChanges;
            _securityChangeCount = summary.SecurityChanges;
            _restoreCount = summary.Restores;
            _accessChangeCount = summary.AccessChanges;
            _currentPage = 1;
            await ReloadAsync();
        }
        catch (Exception exception)
        {
            ShowLoadError("summary", exception);
        }
    }

    private async Task ReloadAsync(bool resetPage = false, CancellationToken cancellationToken = default)
    {
        var reloadSequence = Interlocked.Increment(ref _reloadSequence);
        var requestedPage = resetPage ? 1 : _currentPage;
        var fromUtc = _fromDate?.Date.ToUniversalTime();
        var toUtc = _toDate?.Date.AddDays(1).ToUniversalTime();
        try
        {
            var result = await AuditQuery.GetChangeReportPageAsync(
                _searchText,
                _categoryFilter,
                fromUtc,
                toUtc,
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
                ShowLoadError("records", exception);
            }
        }

        await InvokeAsync(StateHasChanged);
    }

    private void QueueFilterUpdate()
    {
        Interlocked.Increment(ref _reloadSequence);
        _currentPage = 1;
        _ = _filterDebouncer.ScheduleAsync(ApplyFilterUpdateAsync);
    }

    private async Task ApplyFilterUpdateAsync(CancellationToken cancellationToken)
    {
        try
        {
            await ReloadAsync(resetPage: true, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A newer filter value replaced this pending update.
        }
        catch (Exception exception)
        {
            ShowLoadError("filter update", exception);
        }
    }

    private async Task PreviousPageAsync()
    {
        if (_currentPage <= 1)
        {
            return;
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

        _filterDebouncer.Cancel();
        _currentPage++;
        await ReloadAsync();
    }

    private void ClearFilters()
    {
        _searchText = string.Empty;
        _categoryFilter = string.Empty;
        _fromDate = null;
        _toDate = null;
        QueueFilterUpdate();
    }

    private void ShowLoadError(string operation, Exception exception)
    {
        Logger.LogWarning("Change report {Operation} failed ({ErrorType}).", operation, exception.GetType().Name);
        LoadError = Language.T("변경 내역을 불러오지 못했습니다.", "Could not load change report data.");
        _logs.Clear();
        _totalCount = 0;
        _currentPage = 1;
    }

    public void Dispose() => _filterDebouncer.Dispose();
}
