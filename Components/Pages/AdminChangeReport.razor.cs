using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class AdminChangeReport : IDisposable
{
    private const int PageSize = 50;
    private static readonly string[] ConfigActions =
    [
        "alert_settings_update",
        "security_settings_update",
        "email_settings_update",
        "notification_settings_update",
        "sql_target_update",
        "sql_target_remove"
    ];

    private static readonly string[] SecurityActions =
    [
        "login",
        "logout",
        "two_factor",
        "password_change",
        "password_reset_request",
        "password_reset_confirm",
        "security_settings_update"
    ];

    private static readonly string[] AccessActions =
    [
        "member_role",
        "member_active",
        "member_update",
        "member_display_name",
        "member_create",
        "member_register"
    ];

    private static readonly string[] RestoreActions = ["settings_backup", "settings_restore"];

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

    private string GetActionLabel(string action) => AuditActionLabelService.GetLabel(action, Language);

    private string SearchText
    {
        get => _searchText;
        set
        {
            _searchText = LimitSearch(value);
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

    private int TotalPages => Math.Max(1, (int)Math.Ceiling(_totalCount / (double)PageSize));
    private int DisplayRangeStart => _totalCount == 0 ? 0 : ((_currentPage - 1) * PageSize) + 1;
    private int DisplayRangeEnd => Math.Min(_currentPage * PageSize, _totalCount);

    protected override Task OnInitializedAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        await using var db = await DbFactory.CreateDbContextAsync();
        var counts = await db.MemberAuditLogs
            .AsNoTracking()
            .GroupBy(log => log.Action)
            .Select(group => new { Action = group.Key, Count = group.Count() })
            .ToListAsync();

        _configurationChangeCount = counts.Where(item => ConfigActions.Contains(item.Action, StringComparer.Ordinal)).Sum(item => item.Count);
        _securityChangeCount = counts.Where(item => SecurityActions.Contains(item.Action, StringComparer.Ordinal)).Sum(item => item.Count);
        _restoreCount = counts.Where(item => item.Action == "settings_restore").Sum(item => item.Count);
        _accessChangeCount = counts.Where(item => item.Action is "member_role" or "member_active" or "member_update").Sum(item => item.Count);
        _currentPage = 1;
        await ReloadAsync();
    }

    private async Task ReloadAsync(bool resetPage = false, CancellationToken cancellationToken = default)
    {
        var reloadSequence = Interlocked.Increment(ref _reloadSequence);
        var requestedPage = resetPage ? 1 : _currentPage;
        await using var db = await DbFactory.CreateDbContextAsync(cancellationToken);
        var query = db.MemberAuditLogs.AsNoTracking().AsQueryable();
        var searchText = LimitSearch(_searchText);
        if (!string.IsNullOrWhiteSpace(searchText))
        {
            query = query.Where(log =>
                log.Action.Contains(searchText) ||
                log.ActorUserName.Contains(searchText) ||
                (log.TargetUserName != null && log.TargetUserName.Contains(searchText)) ||
                (log.Details != null && log.Details.Contains(searchText)));
        }

        query = _categoryFilter switch
        {
            "config" => query.Where(log => ConfigActions.Contains(log.Action)),
            "security" => query.Where(log => SecurityActions.Contains(log.Action)),
            "access" => query.Where(log => AccessActions.Contains(log.Action)),
            "restore" => query.Where(log => RestoreActions.Contains(log.Action)),
            _ => query
        };

        if (_fromDate.HasValue)
        {
            var fromUtc = _fromDate.Value.Date.ToUniversalTime();
            query = query.Where(log => log.CreatedUtc >= fromUtc);
        }

        if (_toDate.HasValue)
        {
            var toUtc = _toDate.Value.Date.AddDays(1).ToUniversalTime();
            query = query.Where(log => log.CreatedUtc < toUtc);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)PageSize));
        var currentPage = Math.Clamp(requestedPage, 1, totalPages);
        var logs = await query
            .OrderByDescending(log => log.CreatedUtc)
            .ThenByDescending(log => log.Id)
            .Skip((currentPage - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (reloadSequence != Interlocked.Read(ref _reloadSequence))
        {
            return;
        }

        _totalCount = totalCount;
        _currentPage = currentPage;
        _logs.Clear();
        _logs.AddRange(logs);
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
            Logger.LogWarning("Change report filter update failed ({ErrorType}).", exception.GetType().Name);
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

    private static string LimitSearch(string? value)
    {
        var normalized = value?.Trim() ?? string.Empty;
        return normalized.Length <= 200 ? normalized : normalized[..200];
    }

    public void Dispose() => _filterDebouncer.Dispose();
}
