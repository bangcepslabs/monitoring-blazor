using System.Collections.Concurrent;
using System.Text.Json;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class MonitorStateService(AlertEvaluator alertEvaluator, MonitoringSnapshotQueue snapshotQueue)
{
    private readonly ConcurrentDictionary<string, HostState> _hosts = new(StringComparer.OrdinalIgnoreCase);
    private readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true };

    public event Action? Changed;

    public void UpdateServer(MonitoringInfo info)
    {
        if (info is null || !IsPersistable(info))
        {
            throw new ArgumentException("Monitoring data does not fit the persisted schema.", nameof(info));
        }

        Upsert(info);
    }

    public bool TryUpdateClientFromJson(string json)
    {
        MonitoringInfo? info;
        try
        {
            info = JsonSerializer.Deserialize<MonitoringInfo>(json, _jsonOptions);
        }
        catch (JsonException)
        {
            return false;
        }

        if (info is null || !IsPersistable(info))
        {
            return false;
        }

        Upsert(info);
        return true;
    }

    public IReadOnlyList<HostState> GetSnapshot(TimeSpan offlineThreshold)
    {
        var now = DateTime.UtcNow;
        return _hosts.Values
            .Select(item => new HostState
            {
                Info = item.Info,
                LastUpdatedUtc = item.LastUpdatedUtc,
                IsOnline = (now - item.LastUpdatedUtc) < offlineThreshold
            })
            .OrderBy(x => x.Info.Hostname, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsPersistable(MonitoringInfo info) =>
        !string.IsNullOrWhiteSpace(info.Hostname) &&
        info.Hostname.Length <= MonitoringInfoLimits.Hostname &&
        info.Ip is not null && info.Ip.Length <= MonitoringInfoLimits.Ip &&
        info.Os is not null && info.Os.Length <= MonitoringInfoLimits.Os &&
        (info.TargetUrl is null || info.TargetUrl.Length <= MonitoringInfoLimits.TargetUrl) &&
        info.Dynamic is not null &&
        info.Dynamic.CpuInfo is not null &&
        info.Dynamic.MemoryInfo is not null &&
        info.Dynamic.DiskInfo is not null &&
        info.Dynamic.NetworkInfo is not null;

    private void Upsert(MonitoringInfo info)
    {
        var now = DateTime.UtcNow;
        _hosts.AddOrUpdate(
            info.Hostname,
            _ => new HostState
            {
                Info = info,
                LastUpdatedUtc = now,
                IsOnline = true
            },
            (_, _) => new HostState
            {
                Info = info,
                LastUpdatedUtc = now,
                IsOnline = true
            });

        snapshotQueue.Enqueue(info, now);
        alertEvaluator.Evaluate(info);
        Changed?.Invoke();
    }
}
