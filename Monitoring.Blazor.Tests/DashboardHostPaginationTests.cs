using Monitoring.Blazor.Components.Pages;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class DashboardHostPaginationTests
{
    [Fact]
    public void EmptyListStillHasOnePageAndReturnsNoItems()
    {
        Assert.Equal(1, DashboardHostPagination.GetPageCount(0));
        Assert.Equal(1, DashboardHostPagination.NormalizePage(5, 0));
        Assert.Empty(DashboardHostPagination.GetPage(Array.Empty<int>(), 5));
    }

    [Fact]
    public void GetPage_UsesFixedBoundariesAndClampsPageNumber()
    {
        var items = Enumerable.Range(1, 61).ToArray();

        Assert.Equal(2, DashboardHostPagination.GetPageCount(items.Length));
        Assert.Equal(Enumerable.Range(1, 60), DashboardHostPagination.GetPage(items, 1));
        Assert.Equal([61], DashboardHostPagination.GetPage(items, 2));
        Assert.Equal([61], DashboardHostPagination.GetPage(items, 99));
    }

    [Fact]
    public void GetPageCount_HandlesMaximumConfiguredHostCapacity()
    {
        Assert.Equal(167, DashboardHostPagination.GetPageCount(10_000));
    }
}
