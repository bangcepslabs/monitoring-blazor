using System.Runtime.InteropServices;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed partial class SystemInfoCollector
{
    private CpuInfo ReadCpuInfo()
    {
        lock (_cpuLock)
        {
            if (OperatingSystem.IsWindows() && TryReadWindowsCpuSample(out var windowsSample))
            {
                return BuildCpuInfoFromSample(windowsSample);
            }

            if (OperatingSystem.IsLinux() && TryReadLinuxCpuSample(out var linuxSample))
            {
                return BuildCpuInfoFromSample(linuxSample);
            }

            return ReadFallbackProcessCpuInfo();
        }
    }

    private CpuInfo BuildCpuInfoFromSample(CpuSample current)
    {
        var usage = 0d;
        if (_lastCpuSample is not null)
        {
            var previous = _lastCpuSample.Value;
            if (current.TotalTicks > previous.TotalTicks && current.IdleTicks >= previous.IdleTicks)
            {
                var totalDelta = current.TotalTicks - previous.TotalTicks;
                var idleDelta = current.IdleTicks - previous.IdleTicks;
                if (idleDelta <= totalDelta)
                {
                    usage = (1d - (double)idleDelta / totalDelta) * 100d;
                }
            }
        }

        _lastCpuSample = current;

        return new CpuInfo
        {
            Usage = Math.Round(Math.Clamp(usage, 0, 100), 2),
            Processor = Environment.ProcessorCount
        };
    }

    private CpuInfo ReadFallbackProcessCpuInfo()
    {
        var now = DateTime.UtcNow;
        using var proc = System.Diagnostics.Process.GetCurrentProcess();
        var currentCpu = proc.TotalProcessorTime;
        var usage = 0d;
        if (_lastProcessCpu is { } previousCpu)
        {
            var elapsedSec = (now - _lastProcessCpuUtc).TotalSeconds;
            var cpuDeltaMs = (currentCpu - previousCpu).TotalMilliseconds;
            if (elapsedSec > 0 && cpuDeltaMs >= 0)
            {
                usage = cpuDeltaMs / (elapsedSec * 1000d * Environment.ProcessorCount) * 100d;
            }
        }

        _lastProcessCpu = currentCpu;
        _lastProcessCpuUtc = now;

        return new CpuInfo
        {
            Usage = Math.Round(Math.Clamp(usage, 0, 100), 2),
            Processor = Environment.ProcessorCount
        };
    }

    private static bool TryReadLinuxCpuSample(out CpuSample sample)
    {
        sample = default;
        try
        {
            var firstLine = File.ReadLines("/proc/stat").FirstOrDefault();
            if (string.IsNullOrWhiteSpace(firstLine) || !firstLine.StartsWith("cpu "))
            {
                return false;
            }

            var parts = firstLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 5)
            {
                return false;
            }

            ulong[] values = parts.Skip(1).Select(p => ulong.TryParse(p, out var v) ? v : 0UL).ToArray();
            var idle = values.Length > 3 ? values[3] : 0UL;
            var iowait = values.Length > 4 ? values[4] : 0UL;
            var total = values.Aggregate(0UL, (sum, value) => sum + value);

            sample = new CpuSample(idle + iowait, total);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryReadWindowsCpuSample(out CpuSample sample)
    {
        sample = default;
        if (!GetSystemTimes(out var idleTime, out var kernelTime, out var userTime))
        {
            return false;
        }

        var idle = FileTimeToUInt64(idleTime);
        var kernel = FileTimeToUInt64(kernelTime);
        var user = FileTimeToUInt64(userTime);
        var total = kernel + user;
        sample = new CpuSample(idle, total);
        return true;
    }

    private static ulong FileTimeToUInt64(FILETIME fileTime)
    {
        return ((ulong)fileTime.dwHighDateTime << 32) | fileTime.dwLowDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

    private readonly record struct CpuSample(ulong IdleTicks, ulong TotalTicks);
}
