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

    public static (List<T> Items, int TotalCount, int CurrentPage) GetFilteredPage<T>(
        IReadOnlyList<T> source,
        int requestedPage,
        Func<T, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(predicate);

        var page = Math.Max(1, requestedPage);
        var startIndex = (long)(page - 1) * PageSize;
        var pageItems = new List<T>(PageSize);
        var totalCount = 0;
        foreach (var item in source)
        {
            if (!predicate(item))
            {
                continue;
            }

            if (totalCount >= startIndex && pageItems.Count < PageSize)
            {
                pageItems.Add(item);
            }

            totalCount++;
        }

        var currentPage = NormalizePage(page, totalCount);
        if (currentPage != page)
        {
            pageItems.Clear();
            startIndex = (long)(currentPage - 1) * PageSize;
            var matchedCount = 0;
            foreach (var item in source)
            {
                if (!predicate(item))
                {
                    continue;
                }

                if (matchedCount >= startIndex && pageItems.Count < PageSize)
                {
                    pageItems.Add(item);
                }

                matchedCount++;
            }
        }

        return (pageItems, totalCount, currentPage);
    }
}
