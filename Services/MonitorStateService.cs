using System.Collections.Concurrent;
using System.Text.Json;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class MonitorStateService(AlertEvaluator alertEvaluator, MonitoringSnapshotQueue snapshotQueue)
{
    private readonly ConcurrentDictionary<string, HostState> _hosts = new(StringComparer.OrdinalIgnoreCase);
    private readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true };

    public event Action? Changed;

    public void UpdateServer(MonitoringInfo info) => Upsert(info);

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

        if (info is null || string.IsNullOrWhiteSpace(info.Hostname))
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

        snapshotQueue.Enqueue(info);
        alertEvaluator.Evaluate(info);
        Changed?.Invoke();
    }
}
