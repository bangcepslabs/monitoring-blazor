namespace Monitoring.Blazor.Services;

internal static class TimelineEntryFilter
{
    public static IEnumerable<EventTimelineEntry> Apply(
        IEnumerable<EventTimelineEntry> entries,
        string searchText,
        string categoryFilter,
        DateTime? fromDate,
        DateTime? toDate)
    {
        return entries
            .Where(item =>
                string.IsNullOrWhiteSpace(searchText) ||
                item.Title.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
                item.Subject.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
                item.Message.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
                item.Detail.Contains(searchText, StringComparison.OrdinalIgnoreCase))
            .Where(item => string.IsNullOrWhiteSpace(categoryFilter) ||
                string.Equals(item.Category, categoryFilter, StringComparison.OrdinalIgnoreCase))
            .Where(item => !fromDate.HasValue || item.TimestampUtc.ToLocalTime() >= fromDate.Value.Date)
            .Where(item => !toDate.HasValue || item.TimestampUtc.ToLocalTime() < toDate.Value.Date.AddDays(1));
    }
}
