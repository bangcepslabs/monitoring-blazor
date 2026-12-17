using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class AlertSuppressor(
    IDbContextFactory<MonitoringDbContext> dbFactory,
    ILogger<AlertSuppressor>? logger = null)
{
    private const int MaxEntries = 50_000;
    private readonly object _writeLock = new();
    private readonly SemaphoreSlim _persistedWriteGate = new(1, 1);
    private readonly ConcurrentDictionary<string, SuppressionEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _reservedKeys = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _nextCapacityPruneUtc;

    public bool IsSuppressed(string host, string metric, DateTime now, out SuppressionEntry? entry)
    {
        entry = null;
        var key = BuildKey(host, metric);
        if (_entries.TryGetValue(key, out var existing))
        {
            if (existing.UntilUtc > now)
            {
                entry = existing;
                return true;
            }

            ((ICollection<KeyValuePair<string, SuppressionEntry>>)_entries).Remove(new(key, existing));
        }

        return false;
    }

    public bool Set(string host, string metric, DateTime untilUtc, string reason, string kind)
    {
        if (!HasValidLengths(host, metric, reason, kind))
        {
            return false;
        }

        var key = BuildKey(host, metric);
        lock (_writeLock)
        {
            var now = DateTime.UtcNow;
            if (!_entries.ContainsKey(key) && !_reservedKeys.Contains(key) && GetOccupiedEntryCount() >= MaxEntries)
            {
                if (now >= _nextCapacityPruneUtc)
                {
                    PruneExpired(now);
                    _nextCapacityPruneUtc = now.AddMinutes(1);
                }

                if (GetOccupiedEntryCount() >= MaxEntries)
                {
                    return false;
                }
            }

            _entries[key] = new SuppressionEntry(host, metric, untilUtc, reason, kind);
            return true;
        }
    }

    public async Task LoadAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var now = DateTime.UtcNow;
        var entries = await db.AlertSuppressions
            .Where(x => x.UntilUtc > now)
            .OrderByDescending(x => x.UntilUtc)
            .AsNoTracking()
            .Take(MaxEntries + 1)
            .ToListAsync(ct);
        if (entries.Count > MaxEntries)
        {
            logger?.LogWarning("Alert suppression cache reached its {MaxEntries} entry limit; additional persisted entries remain in the database but are not loaded into memory.", MaxEntries);
            entries.RemoveAt(entries.Count - 1);
        }

        foreach (var entry in entries)
        {
            Set(entry.Hostname, entry.Metric, entry.UntilUtc, entry.Reason, entry.Kind);
        }
    }

    public async Task<bool> SetPersistedAsync(string host, string metric, DateTime untilUtc, string reason, string kind, CancellationToken ct = default)
    {
        if (!HasValidLengths(host, metric, reason, kind))
        {
            return false;
        }

        var key = BuildKey(host, metric);
        await _persistedWriteGate.WaitAsync(ct);
        try
        {
            if (!TryReserveKey(key))
            {
                return false;
            }

            try
            {
                await using var db = await dbFactory.CreateDbContextAsync(ct);
                var existing = await db.AlertSuppressions.SingleOrDefaultAsync(x => x.Hostname == host && x.Metric == metric, ct);
                if (existing is null)
                {
                    db.AlertSuppressions.Add(new AlertSuppressionEntity { Hostname = host, Metric = metric, UntilUtc = untilUtc, Reason = reason, Kind = kind, CreatedUtc = DateTime.UtcNow });
                }
                else
                {
                    existing.UntilUtc = untilUtc;
                    existing.Reason = reason;
                    existing.Kind = kind;
                }
                await db.SaveChangesAsync(ct);
                CompleteReservedKey(key, new SuppressionEntry(host, metric, untilUtc, reason, kind));
                return true;
            }
            catch
            {
                ReleaseReservedKey(key);
                throw;
            }
        }
        finally
        {
            _persistedWriteGate.Release();
        }
    }

    public async Task<bool> ClearAsync(string host, string metric, CancellationToken ct = default)
    {
        var key = BuildKey(host, metric);
        await _persistedWriteGate.WaitAsync(ct);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var persisted = await db.AlertSuppressions
                .SingleOrDefaultAsync(x => x.Hostname == host && x.Metric == metric, ct);
            if (persisted is not null)
            {
                db.AlertSuppressions.Remove(persisted);
                await db.SaveChangesAsync(ct);
            }

            var removedFromMemory = _entries.TryRemove(key, out _);
            return persisted is not null || removedFromMemory;
        }
        finally
        {
            _persistedWriteGate.Release();
        }
    }

    public IReadOnlyCollection<SuppressionEntry> List()
    {
        var now = DateTime.UtcNow;
        var activeEntries = new List<SuppressionEntry>();
        var entries = (ICollection<KeyValuePair<string, SuppressionEntry>>)_entries;
        foreach (var item in _entries)
        {
            if (item.Value.UntilUtc > now)
            {
                activeEntries.Add(item.Value);
            }
            else
            {
                entries.Remove(item);
            }
        }

        return activeEntries;
    }

    private void PruneExpired(DateTime now)
    {
        var entries = (ICollection<KeyValuePair<string, SuppressionEntry>>)_entries;
        foreach (var item in _entries)
        {
            if (item.Value.UntilUtc <= now)
            {
                entries.Remove(item);
            }
        }
    }

    private bool TryReserveKey(string key)
    {
        lock (_writeLock)
        {
            if (!_entries.ContainsKey(key) && !_reservedKeys.Contains(key))
            {
                if (GetOccupiedEntryCount() >= MaxEntries)
                {
                    PruneExpired(DateTime.UtcNow);
                }

                if (GetOccupiedEntryCount() >= MaxEntries)
                {
                    return false;
                }
            }

            _reservedKeys.Add(key);
            return true;
        }
    }

    private void CompleteReservedKey(string key, SuppressionEntry entry)
    {
        lock (_writeLock)
        {
            _reservedKeys.Remove(key);
            _entries[key] = entry;
        }
    }

    private void ReleaseReservedKey(string key)
    {
        lock (_writeLock)
        {
            _reservedKeys.Remove(key);
        }
    }

    private int GetOccupiedEntryCount()
    {
        var count = _entries.Count;
        foreach (var key in _reservedKeys)
        {
            if (!_entries.ContainsKey(key))
            {
                count++;
            }
        }

        return count;
    }

    private static bool HasValidLengths(string host, string metric, string reason, string kind) =>
        !string.IsNullOrWhiteSpace(host) && host.Length <= 200 &&
        !string.IsNullOrWhiteSpace(metric) && metric.Length <= 200 &&
        reason is not null && reason.Length <= 500 &&
        kind is not null && kind.Length <= 50;

    private static string BuildKey(string host, string metric) =>
        FormattableString.Invariant($"{host.Length}:{host}{metric.Length}:{metric}");
}

public sealed record SuppressionEntry(
    string Hostname,
    string Metric,
    DateTime UntilUtc,
    string Reason,
    string Kind);
