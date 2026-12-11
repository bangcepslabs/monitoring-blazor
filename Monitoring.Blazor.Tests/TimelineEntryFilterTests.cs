using System.Collections;
using System.Reflection;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class TimelineEntryFilterTests
{
    [Fact]
    public void ApplyFiltersSearchesCaseInsensitivelyAndRespectsCategoryAndLocalDateBounds()
    {
        var entries = new[]
        {
            Entry(new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Local), "Alert", "app-01", "CPU saturation"),
            Entry(new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Local), "Alert", "app-02", "CPU saturation"),
            Entry(new DateTime(2026, 3, 1, 11, 0, 0, DateTimeKind.Local), "Audit", "app-03", "CPU change"),
            Entry(new DateTime(2026, 2, 28, 23, 59, 0, DateTimeKind.Local), "Alert", "app-04", "CPU saturation"),
            Entry(new DateTime(2026, 3, 2, 0, 0, 0, DateTimeKind.Local), "Alert", "app-05", "CPU saturation"),
            Entry(new DateTime(2026, 3, 1, 13, 0, 0, DateTimeKind.Local), "Alert", "app-06", "Network busy", "CPU threshold")
        };

        var filterType = typeof(EventTimelineService).Assembly.GetType(
            "Monitoring.Blazor.Services.TimelineEntryFilter");
        Assert.NotNull(filterType);
        var apply = filterType!.GetMethod("Apply", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(apply);

        var filtered = Assert.IsAssignableFrom<IEnumerable>(apply!.Invoke(null,
            [entries, "cpu", "Alert", new DateTime(2026, 3, 1), new DateTime(2026, 3, 1)]));

        Assert.Equal(["app-01", "app-02", "app-06"],
            filtered.Cast<EventTimelineEntry>().Select(entry => entry.Subject));
    }

    private static EventTimelineEntry Entry(DateTime localTimestamp, string category, string subject, string title, string message = "") =>
        new(localTimestamp.ToUniversalTime(), category, subject, title, message, string.Empty, 0);
}
