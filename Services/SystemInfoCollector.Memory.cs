using System.Runtime.InteropServices;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed partial class SystemInfoCollector
{
    private static MemoryInfo ReadMemoryInfo()
    {
        if (OperatingSystem.IsWindows() && TryReadWindowsMemory(out var winMemory))
        {
            return winMemory;
        }

        if (OperatingSystem.IsLinux() && TryReadLinuxMemory(out var linuxMemory))
        {
            return linuxMemory;
        }

        var gcInfo = GC.GetGCMemoryInfo();
        var total = gcInfo.TotalAvailableMemoryBytes > 0 ? (ulong)gcInfo.TotalAvailableMemoryBytes : 1UL;
        var used = (ulong)GC.GetTotalMemory(false);
        var available = total > used ? total - used : 0UL;

        return new MemoryInfo
        {
            Total = total,
            Available = available,
            Usage = Math.Round((double)used / total * 100d, 2)
        };
    }

    private static bool TryReadLinuxMemory(out MemoryInfo memory)
    {
        memory = new MemoryInfo();
        try
        {
            var map = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in File.ReadLines("/proc/meminfo"))
            {
                var split = line.Split(':', 2, StringSplitOptions.TrimEntries);
                if (split.Length != 2)
                {
                    continue;
                }

                var valuePart = split[1].Trim();
                var number = valuePart.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                if (ulong.TryParse(number, out var parsed))
                {
                    map[split[0]] = parsed * 1024UL;
                }
            }

            if (!map.TryGetValue("MemTotal", out var total) || total == 0)
            {
                return false;
            }

            if (!map.TryGetValue("MemAvailable", out var available))
            {
                available = map.TryGetValue("MemFree", out var free) ? free : 0UL;
            }

            memory = new MemoryInfo
            {
                Total = total,
                Available = available,
                Usage = Math.Round((1d - (double)available / total) * 100d, 2)
            };
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryReadWindowsMemory(out MemoryInfo memory)
    {
        memory = new MemoryInfo();
        var status = new MEMORYSTATUSEX();
        status.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
        if (!GlobalMemoryStatusEx(ref status) || status.ullTotalPhys == 0)
        {
            return false;
        }

        memory = new MemoryInfo
        {
            Total = status.ullTotalPhys,
            Available = status.ullAvailPhys,
            Usage = Math.Round((1d - (double)status.ullAvailPhys / status.ullTotalPhys) * 100d, 2)
        };
        return true;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
}
