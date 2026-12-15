namespace Monitoring.Blazor.Services;

internal sealed class BoundedInFlightTaskRegistry<TKey, TValue> where TKey : notnull where TValue : class
{
    private readonly object _sync = new();
    private readonly Dictionary<TKey, TValue> _entries;
    private readonly int _capacity;

    public BoundedInFlightTaskRegistry(int capacity, IEqualityComparer<TKey>? comparer = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
        _entries = new Dictionary<TKey, TValue>(comparer);
    }

    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _entries.Count;
            }
        }
    }

    public bool TryGetOrAdd(TKey key, TValue candidate, out TValue value)
    {
        lock (_sync)
        {
            if (_entries.TryGetValue(key, out value!))
            {
                return true;
            }

            if (_entries.Count >= _capacity)
            {
                value = null!;
                return false;
            }

            _entries.Add(key, candidate);
            value = candidate;
            return true;
        }
    }

    public bool TryRemove(TKey key, TValue expectedValue)
    {
        lock (_sync)
        {
            if (!_entries.TryGetValue(key, out var current) || !ReferenceEquals(current, expectedValue))
            {
                return false;
            }

            return _entries.Remove(key);
        }
    }
}
