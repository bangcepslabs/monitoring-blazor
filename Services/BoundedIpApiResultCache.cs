using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class BoundedIpApiResultCache
{
    public const int DefaultCapacity = 10_000;

    private readonly object _gate = new();
    private readonly int _capacity;
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<string, LinkedListNode<CacheEntry>> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<CacheEntry> _leastToMostRecentlyUsed = [];

    public BoundedIpApiResultCache(int capacity = DefaultCapacity, TimeProvider? timeProvider = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public bool TryGetValue(string key, out IpApiResult? result)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out var node))
            {
                result = null;
                return false;
            }

            if (node.Value.ExpiresUtc <= _timeProvider.GetUtcNow())
            {
                Remove(node);
                result = null;
                return false;
            }

            _leastToMostRecentlyUsed.Remove(node);
            _leastToMostRecentlyUsed.AddLast(node);
            result = node.Value.Result;
            return true;
        }
    }

    public void Set(string key, IpApiResult result, TimeSpan lifetime)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var existing))
            {
                Remove(existing);
            }

            if (lifetime <= TimeSpan.Zero)
            {
                return;
            }

            if (_entries.Count >= _capacity && _leastToMostRecentlyUsed.First is { } leastRecentlyUsed)
            {
                Remove(leastRecentlyUsed);
            }

            var entry = new CacheEntry(key, result, _timeProvider.GetUtcNow().Add(lifetime));
            var node = _leastToMostRecentlyUsed.AddLast(entry);
            _entries.Add(key, node);
        }
    }

    private void Remove(LinkedListNode<CacheEntry> node)
    {
        _leastToMostRecentlyUsed.Remove(node);
        _entries.Remove(node.Value.Key);
    }

    private sealed record CacheEntry(string Key, IpApiResult Result, DateTimeOffset ExpiresUtc);
}
