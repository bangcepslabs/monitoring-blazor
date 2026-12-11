using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class IncidentTimeline
{
    private readonly List<EventTimelineEntry> _items = [];
    private string _searchText = string.Empty;
    private string _categoryFilter = string.Empty;
    private string _severityFilter = string.Empty;
    private DateTime? _fromDate;
    private DateTime? _toDate;
    private int _pageSize = 30;
    private int _currentPage = 1;

    private string SearchText
    {
        get => _searchText;
        set { _searchText = value; _currentPage = 1; }
    }

    private string CategoryFilter
    {
        get => _categoryFilter;
        set { _categoryFilter = value; _currentPage = 1; }
    }

    private string SeverityFilter
    {
        get => _severityFilter;
        set { _severityFilter = value; _currentPage = 1; }
    }

    private DateTime? FromDate
    {
        get => _fromDate;
        set { _fromDate = value; _currentPage = 1; }
    }

    private DateTime? ToDate
    {
        get => _toDate;
        set { _toDate = value; _currentPage = 1; }
    }

    private int PageSize
    {
        get => _pageSize;
        set
        {
            _pageSize = value is 10 or 30 or 50 or 100 ? value : 30;
            _currentPage = 1;
        }
    }

    private List<IncidentRow> FilteredRows =>
        _items
            .Select(MapRow)
            .Where(row =>
                string.IsNullOrWhiteSpace(_searchText) ||
                row.Subject.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ||
                row.Title.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ||
                row.Message.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ||
                row.Detail.Contains(_searchText, StringComparison.OrdinalIgnoreCase))
            .Where(row => string.IsNullOrWhiteSpace(_categoryFilter) || string.Equals(row.Category, _categoryFilter, StringComparison.OrdinalIgnoreCase))
            .Where(row => string.IsNullOrWhiteSpace(_severityFilter) || string.Equals(row.Severity, _severityFilter, StringComparison.OrdinalIgnoreCase))
            .Where(row => !_fromDate.HasValue || row.TimestampUtc.ToLocalTime() >= _fromDate.Value.Date)
            .Where(row => !_toDate.HasValue || row.TimestampUtc.ToLocalTime() < _toDate.Value.Date.AddDays(1))
            .OrderByDescending(row => row.Priority)
            .ThenByDescending(row => row.TimestampUtc)
            .ToList();

    private List<IncidentRow> IncidentRows => FilteredRows;

    private List<IncidentRow> PagedRows =>
        FilteredRows
            .Skip((_currentPage - 1) * _pageSize)
            .Take(_pageSize)
            .ToList();

    private int TotalPages => Math.Max(1, (int)Math.Ceiling(FilteredRows.Count / (double)_pageSize));
    private bool IsFirstPage => _currentPage <= 1;
    private bool IsLastPage => _currentPage >= TotalPages;
    private int DisplayRangeStart => FilteredRows.Count == 0 ? 0 : ((_currentPage - 1) * _pageSize) + 1;
    private int DisplayRangeEnd => Math.Min(_currentPage * _pageSize, FilteredRows.Count);

    protected override async Task OnInitializedAsync()
    {
        await ReloadAsync();
    }

    private async Task ReloadAsync()
    {
        _items.Clear();
        _items.AddRange(await TimelineService.GetRecentEventsAsync(200));
        _currentPage = 1;
        await InvokeAsync(StateHasChanged);
    }

    private void ClearFilters()
    {
        _searchText = string.Empty;
        _categoryFilter = string.Empty;
        _severityFilter = string.Empty;
        _fromDate = null;
        _toDate = null;
        _currentPage = 1;
    }

    private void PreviousPage()
    {
        if (_currentPage > 1)
        {
            _currentPage--;
        }
    }

    private void NextPage()
    {
        if (_currentPage < TotalPages)
        {
            _currentPage++;
        }
    }

    private static IncidentRow MapRow(EventTimelineEntry item)
    {
        var severity = GetSeverity(item);
        var priority = severity switch
        {
            "Critical" => 4,
            "High" => 3,
            "Medium" => 2,
            _ => 1
        };

        return new IncidentRow
        {
            TimestampUtc = item.TimestampUtc,
            Category = item.Category,
            Subject = item.Subject,
            Title = item.Title,
            Message = item.Message,
            Detail = item.Detail,
            Severity = severity,
            Priority = priority,
            IsActive = severity is "Critical" or "High"
        };
    }

    private string GetCategoryLabel(string category) => category switch
    {
        "Alert" => Language.T("알림", "Alert"),
        "Login" => Language.T("로그인", "Sign-in"),
        "Audit" => Language.T("감사 기록", "Audit"),
        _ => category
    };

    private string GetSeverityLabel(string severity) => severity switch
    {
        "Critical" => Language.T("긴급", "Critical"),
        "High" => Language.T("높음", "High"),
        "Medium" => Language.T("보통", "Medium"),
        "Low" => Language.T("낮음", "Low"),
        _ => severity
    };

    private static string GetSeverity(EventTimelineEntry item)
    {
        if (item.Category == "Alert")
        {
            return item.Title.Contains("Recovery", StringComparison.OrdinalIgnoreCase) ? "Low"
                : item.Title.Contains("Anomaly", StringComparison.OrdinalIgnoreCase) ? "High"
                : "High";
        }

        if (item.Category == "Login")
        {
            return string.Equals(item.Message, "Failed", StringComparison.OrdinalIgnoreCase) ? "Medium" : "Low";
        }

        if (item.Category == "Audit")
        {
            if (item.Title.Contains("settings_restore", StringComparison.OrdinalIgnoreCase) ||
                item.Title.Contains("member_role", StringComparison.OrdinalIgnoreCase) ||
                item.Title.Contains("security_settings_update", StringComparison.OrdinalIgnoreCase))
            {
                return "Critical";
            }

            if (item.Title.Contains("notification_settings_update", StringComparison.OrdinalIgnoreCase) ||
                item.Title.Contains("email_settings_update", StringComparison.OrdinalIgnoreCase) ||
                item.Title.Contains("sql_target_update", StringComparison.OrdinalIgnoreCase) ||
                item.Title.Contains("member_active", StringComparison.OrdinalIgnoreCase))
            {
                return "High";
            }

            return "Medium";
        }

        return "Low";
    }

    private static string GetSeverityBadge(string severity) => severity switch
    {
        "Critical" => "text-bg-danger",
        "High" => "text-bg-warning",
        "Medium" => "text-bg-primary",
        _ => "text-bg-secondary"
    };

    private sealed class IncidentRow
    {
        public DateTime TimestampUtc { get; set; }
        public string Category { get; set; } = string.Empty;
        public string Subject { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public string Detail { get; set; } = string.Empty;
        public string Severity { get; set; } = string.Empty;
        public int Priority { get; set; }
        public bool IsActive { get; set; }
    }
}
