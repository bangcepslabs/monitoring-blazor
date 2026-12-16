using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

internal static class MonitoringInfoValidator
{
    internal static bool IsPersistable(MonitoringInfo? info)
    {
        if (info is null ||
            string.IsNullOrWhiteSpace(info.Hostname) ||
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
}
