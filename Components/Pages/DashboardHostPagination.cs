namespace Monitoring.Blazor.Components.Pages;

internal static class DashboardHostPagination
{
    public const int PageSize = 60;

    public static int GetPageCount(int itemCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(itemCount);
        return Math.Max(1, (int)Math.Ceiling(itemCount / (double)PageSize));
    }

    public static int NormalizePage(int requestedPage, int itemCount) =>
        Math.Clamp(requestedPage, 1, GetPageCount(itemCount));

    public static List<T> GetPage<T>(IReadOnlyList<T> items, int requestedPage)
    {
        ArgumentNullException.ThrowIfNull(items);

        var page = NormalizePage(requestedPage, items.Count);
        return items
            .Skip((page - 1) * PageSize)
            .Take(PageSize)
            .ToList();
    }
}
