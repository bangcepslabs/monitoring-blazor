using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class IpApiResultCacheTests
{
    [Fact]
    public void Set_WhenCapacityIsReached_EvictsLeastRecentlyUsedEntry()
    {
        var cache = new BoundedIpApiResultCache(capacity: 2);
        cache.Set("first", Result("first"), TimeSpan.FromHours(1));
        cache.Set("second", Result("second"), TimeSpan.FromHours(1));

        Assert.True(cache.TryGetValue("first", out _));
        cache.Set("third", Result("third"), TimeSpan.FromHours(1));

        Assert.True(cache.TryGetValue("first", out _));
        Assert.False(cache.TryGetValue("second", out _));
        Assert.True(cache.TryGetValue("third", out _));
    }

    [Fact]
    public void TryGetValue_WhenEntryHasExpired_RemovesItAndReturnsFalse()
    {
        var clock = new TestTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var cache = new BoundedIpApiResultCache(capacity: 2, timeProvider: clock);
        cache.Set("expired", Result("expired"), TimeSpan.FromMinutes(5));
        clock.Advance(TimeSpan.FromMinutes(5));

        Assert.False(cache.TryGetValue("expired", out _));
    }

    private static IpApiResult Result(string query) => new()
    {
        Query = query,
        Status = "success"
    };

    private sealed class TestTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan amount) => _now += amount;
    }
}
