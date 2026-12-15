using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class BoundedInFlightTaskRegistryTests
{
    [Fact]
    public void TryGetOrAdd_SharesExistingTasksAndRejectsNewKeysAtCapacity()
    {
        var registry = new BoundedInFlightTaskRegistry<string, object>(2, StringComparer.OrdinalIgnoreCase);
        var first = new object();
        var second = new object();
        var duplicate = new object();
        var overflow = new object();

        Assert.True(registry.TryGetOrAdd("first", first, out var storedFirst));
        Assert.Same(first, storedFirst);
        Assert.True(registry.TryGetOrAdd("FIRST", duplicate, out var existingFirst));
        Assert.Same(first, existingFirst);
        Assert.True(registry.TryGetOrAdd("second", second, out var storedSecond));
        Assert.Same(second, storedSecond);

        Assert.False(registry.TryGetOrAdd("third", overflow, out _));
        Assert.Equal(2, registry.Count);
    }

    [Fact]
    public void TryRemove_OnlyRemovesTheExpectedTaskInstance()
    {
        var registry = new BoundedInFlightTaskRegistry<string, object>(1);
        var previous = new object();
        var current = new object();
        var key = "192.0.2.1";

        Assert.True(registry.TryGetOrAdd(key, previous, out _));
        Assert.True(registry.TryRemove(key, previous));
        Assert.True(registry.TryGetOrAdd(key, current, out _));

        Assert.False(registry.TryRemove(key, previous));
        Assert.True(registry.TryGetOrAdd(key, new object(), out var stillCurrent));
        Assert.Same(current, stillCurrent);
        Assert.Equal(1, registry.Count);
    }

    [Fact]
    public void TryGetOrAdd_ConcurrentDistinctKeysNeverExceedCapacity()
    {
        const int capacity = 32;
        var registry = new BoundedInFlightTaskRegistry<int, object>(capacity);
        var accepted = 0;

        Parallel.For(0, 1_000, key =>
        {
            if (registry.TryGetOrAdd(key, new object(), out _))
            {
                Interlocked.Increment(ref accepted);
            }
        });

        Assert.Equal(capacity, accepted);
        Assert.Equal(capacity, registry.Count);
    }
}
