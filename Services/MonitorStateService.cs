using System.Text.Json;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

internal enum MonitoringIngestResult
{
    Accepted,
    InvalidPayload,
    HostCapacityReached,
    SnapshotPersistenceUnavailable
}

public sealed class MonitorStateService
{
    internal const int MaxHostCount = 10_000;
    internal static readonly TimeSpan HostRetention = TimeSpan.FromDays(30);

    private static readonly TimeSpan CleanupInterval = TimeSpan.FromMinutes(1);

    private readonly object _gate = new();
    private readonly SemaphoreSlim _upsertGate = new(1, 1);
    private readonly Dictionary<string, HostState> _hosts = new(StringComparer.OrdinalIgnoreCase);
    private readonly AlertEvaluator _alertEvaluator;
    private readonly MonitoringSnapshotQueue _snapshotQueue;
    private readonly int _maxHostCount;
    private readonly TimeSpan _hostRetention;
    private readonly Func<DateTime> _utcNow;
    private readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true };
    private DateTime _nextCleanupUtc = DateTime.MinValue;

    public MonitorStateService(AlertEvaluator alertEvaluator, MonitoringSnapshotQueue snapshotQueue)
        : this(alertEvaluator, snapshotQueue, MaxHostCount, HostRetention, () => DateTime.UtcNow)
    {
    }

    internal MonitorStateService(
        AlertEvaluator alertEvaluator,
        MonitoringSnapshotQueue snapshotQueue,
        int maxHostCount,
        TimeSpan hostRetention,
        Func<DateTime> utcNow)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxHostCount);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(hostRetention, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(utcNow);

        _alertEvaluator = alertEvaluator;
        _snapshotQueue = snapshotQueue;
        _maxHostCount = maxHostCount;
        _hostRetention = hostRetention;
        _utcNow = utcNow;
    }

    public event Action? Changed;

    public async Task UpdateServerAsync(MonitoringInfo info, CancellationToken cancellationToken = default)
    {
        if (info is null || !IsPersistable(info))
        {
            throw new ArgumentException("Monitoring data does not fit the persisted schema.", nameof(info));
        }

        var result = await UpsertAsync(info, cancellationToken);
        if (result == MonitoringIngestResult.HostCapacityReached)
        {
            throw new InvalidOperationException("Monitoring host capacity has been reached.");
        }

        if (result == MonitoringIngestResult.SnapshotPersistenceUnavailable)
        {
            throw new IOException("Monitoring snapshot could not be written to the local durable queue.");
        }
    }

    internal async Task<MonitoringIngestResult> ProcessClientJsonAsync(string json, CancellationToken cancellationToken)
    {
        MonitoringInfo? info;
        try
        {
            info = JsonSerializer.Deserialize<MonitoringInfo>(json, _jsonOptions);
        }
        catch (JsonException)
        {
            return MonitoringIngestResult.InvalidPayload;
        }

        if (info is null || !IsPersistable(info))
        {
            return MonitoringIngestResult.InvalidPayload;
        }

        return await UpsertAsync(info, cancellationToken);
    }

    public IReadOnlyList<HostState> GetSnapshot(TimeSpan offlineThreshold)
        => GetSnapshot(offlineThreshold, sortByHostname: true);

    internal IReadOnlyList<HostState> GetSnapshotForCustomOrdering(TimeSpan offlineThreshold)
        => GetSnapshot(offlineThreshold, sortByHostname: false);

    private IReadOnlyList<HostState> GetSnapshot(TimeSpan offlineThreshold, bool sortByHostname)
    {
        var now = _utcNow();
        bool expiredHostsRemoved;
        HostState[] snapshot;
        lock (_gate)
        {
            expiredHostsRemoved = RemoveExpiredHostsIfDue(now);
            snapshot = _hosts.Values.ToArray();
        }

        if (expiredHostsRemoved)
        {
            Changed?.Invoke();
        }

        for (var index = 0; index < snapshot.Length; index++)
        {
            var host = snapshot[index];
            snapshot[index] = new HostState
            {
                Info = host.Info,
                LastUpdatedUtc = host.LastUpdatedUtc,
                IsOnline = (now - host.LastUpdatedUtc) < offlineThreshold
            };
        }

        if (sortByHostname)
        {
            Array.Sort(snapshot, static (left, right) =>
                StringComparer.OrdinalIgnoreCase.Compare(left.Info.Hostname, right.Info.Hostname));
        }

        return snapshot;
    }

    private static bool IsPersistable(MonitoringInfo info)
    {
        if (string.IsNullOrWhiteSpace(info.Hostname) ||
            info.Hostname.Length > MonitoringInfoLimits.Hostname ||
            info.Ip is null || info.Ip.Length > MonitoringInfoLimits.Ip ||
            info.Os is null || info.Os.Length > MonitoringInfoLimits.Os ||
            (info.TargetUrl is not null && info.TargetUrl.Length > MonitoringInfoLimits.TargetUrl) ||
            info.Dynamic?.CpuInfo is not { } cpu ||
            info.Dynamic.MemoryInfo is not { } memory ||
            info.Dynamic.DiskInfo is not { } disk ||
            info.Dynamic.NetworkInfo is not { } network)
        {
            return false;
        }

        return double.IsFinite(cpu.Usage) && cpu.Usage is >= 0 and <= 100 &&
            cpu.Processor > 0 &&
            double.IsFinite(memory.Usage) && memory.Usage is >= 0 and <= 100 &&
            memory.Available <= memory.Total &&
            double.IsFinite(disk.Percent) && disk.Percent is >= 0 and <= 100 &&
            disk.Free <= disk.Total &&
            network.BytesSent <= long.MaxValue &&
            network.BytesRecv <= long.MaxValue &&
            network.SentPerSec >= 0 &&
            network.RecvPerSec >= 0 &&
            double.IsFinite(network.SentMbps) && network.SentMbps >= 0 &&
            double.IsFinite(network.RecvMbps) && network.RecvMbps >= 0;
    }

    private async Task<MonitoringIngestResult> UpsertAsync(MonitoringInfo info, CancellationToken cancellationToken)
    {
        var now = _utcNow();
        await _upsertGate.WaitAsync(cancellationToken);
        try
        {
            bool expiredHostsRemoved;
            bool hostCapacityReached;
            lock (_gate)
            {
                expiredHostsRemoved = RemoveExpiredHostsIfDue(now);
                hostCapacityReached = !_hosts.ContainsKey(info.Hostname) && _hosts.Count >= _maxHostCount;
            }

            if (hostCapacityReached)
            {
                if (expiredHostsRemoved)
                {
                    Changed?.Invoke();
                }

                return MonitoringIngestResult.HostCapacityReached;
            }

            if (!await _snapshotQueue.EnqueueAsync(info, now, cancellationToken))
            {
                if (expiredHostsRemoved)
                {
                    Changed?.Invoke();
                }

                return MonitoringIngestResult.SnapshotPersistenceUnavailable;
            }

            lock (_gate)
            {
                _hosts[info.Hostname] = new HostState
                {
                    Info = info,
                    LastUpdatedUtc = now,
                    IsOnline = true
                };
            }

            _alertEvaluator.Evaluate(info);
            Changed?.Invoke();
            return MonitoringIngestResult.Accepted;
        }
        finally
        {
            _upsertGate.Release();
        }
    }

    private bool RemoveExpiredHostsIfDue(DateTime now)
    {
        if (now < _nextCleanupUtc)
        {
            return false;
        }

        var cutoff = now - _hostRetention;
        var expiredHostnames = _hosts
            .Where(pair => pair.Value.LastUpdatedUtc < cutoff)
            .Select(pair => pair.Key)
            .ToArray();
        var removedAny = false;
        foreach (var hostname in expiredHostnames)
        {
            if (_hosts.Remove(hostname))
            {
                _alertEvaluator.RemoveHostState(hostname);
                removedAny = true;
            }
        }

        _nextCleanupUtc = now + CleanupInterval;
        return removedAny;
    }
}
