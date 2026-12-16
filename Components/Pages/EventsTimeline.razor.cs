using Microsoft.JSInterop;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class EventsTimeline
{
    private List<EventTimelineEntry> _items = [];
    private string _searchText = string.Empty;
    private string _categoryFilter = string.Empty;
    private DateTime? _fromDate;
    private DateTime? _toDate;
    private int _pageSize = 30;
    private int _currentPage = 1;
    private bool _preferencesLoaded;
    private const string SearchKey = "eventsTimeline.searchText";
    private const string CategoryKey = "eventsTimeline.categoryFilter";
    private const string FromDateKey = "eventsTimeline.fromDate";
    private const string ToDateKey = "eventsTimeline.toDate";
    private const string PageSizeKey = "eventsTimeline.pageSize";
    private const int MaxSearchLength = 200;

    private string SearchText
    {
        get => _searchText;
        set
        {
            _searchText = LimitSearchText(value);
            _currentPage = 1;
            if (_preferencesLoaded) _ = PersistPreferencesAsync();
        }
    }

    private string CategoryFilter
    {
        get => _categoryFilter;
        set
        {
            _categoryFilter = value;
            _currentPage = 1;
            if (_preferencesLoaded) _ = PersistPreferencesAsync();
        }
    }

    private DateTime? FromDate
    {
        get => _fromDate;
        set
        {
            _fromDate = value;
            _currentPage = 1;
            if (_preferencesLoaded) _ = PersistPreferencesAsync();
        }
    }

    private DateTime? ToDate
    {
        get => _toDate;
        set
        {
            _toDate = value;
            _currentPage = 1;
            if (_preferencesLoaded) _ = PersistPreferencesAsync();
        }
    }

    private int PageSize
    {
        get => _pageSize;
        set
        {
            _pageSize = value is 10 or 30 or 50 or 100 ? value : 30;
            _currentPage = 1;
            if (_preferencesLoaded) _ = PersistPreferencesAsync();
        }
    }

    private List<EventTimelineEntry> FilteredItems =>
        TimelineEntryFilter.Apply(_items, _searchText, _categoryFilter, _fromDate, _toDate).ToList();

    private int TotalPages => Math.Max(1, (int)Math.Ceiling(FilteredItems.Count / (double)_pageSize));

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
        await InvokeAsync(StateHasChanged);
    }

    private async Task ReloadAsync()
    {
        var authenticationState = await AuthenticationStateProvider.GetAuthenticationStateAsync();
        _items = await TimelineService.GetRecentEventsAsync(120, authenticationState.User.IsInRole("Admin"));
        _currentPage = 1;
        await InvokeAsync(StateHasChanged);
    }

    private void ClearFilters()
    {
        _searchText = string.Empty;
        _categoryFilter = string.Empty;
        _fromDate = null;
        _toDate = null;
        _currentPage = 1;
        if (_preferencesLoaded)
        {
            _ = PersistPreferencesAsync();
        }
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

    private async Task LoadPreferencesAsync()
    {
        _searchText = LimitSearchText(await JS.InvokeAsync<string>("monitorSettings.get", SearchKey, _searchText));
        _categoryFilter = await JS.InvokeAsync<string>("monitorSettings.get", CategoryKey, _categoryFilter) ?? string.Empty;
        _fromDate = await LoadDateAsync(FromDateKey);
        _toDate = await LoadDateAsync(ToDateKey);
        _pageSize = await JS.InvokeAsync<int>("monitorSettings.get", PageSizeKey, _pageSize);
        _pageSize = _pageSize is 10 or 30 or 50 or 100 ? _pageSize : 30;
        _currentPage = 1;
    }

    private async Task PersistPreferencesAsync()
    {
        try
        {
            await JS.InvokeVoidAsync("monitorSettings.set", SearchKey, _searchText);
            await JS.InvokeVoidAsync("monitorSettings.set", CategoryKey, _categoryFilter);
            await JS.InvokeVoidAsync("monitorSettings.set", FromDateKey, _fromDate?.ToString("yyyy-MM-dd"));
            await JS.InvokeVoidAsync("monitorSettings.set", ToDateKey, _toDate?.ToString("yyyy-MM-dd"));
            await JS.InvokeVoidAsync("monitorSettings.set", PageSizeKey, _pageSize);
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

    private static string LimitSearchText(string? value) =>
        string.IsNullOrEmpty(value) || value.Length <= MaxSearchLength ? value ?? string.Empty : value[..MaxSearchLength];
}
