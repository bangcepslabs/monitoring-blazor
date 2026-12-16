using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Hosting;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed partial class SystemInfoCollector(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    IHostEnvironment environment)
{
    private readonly object _cpuLock = new();
    private readonly object _netLock = new();
    private CpuSample? _lastCpuSample;
    private DateTime _lastNetSampleUtc = DateTime.UtcNow;
    private NetSnapshot _lastNet = ReadNetworkSnapshot();
    private TimeSpan? _lastProcessCpu;
    private DateTime _lastProcessCpuUtc;

    public async Task<MonitoringInfo> GetServerInfoAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var hostName = Dns.GetHostName();
        var ip = "unknown";
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(hostName, cancellationToken);
            ip = addresses.FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork)?.ToString() ?? ip;
        }
        catch (SocketException)
        {
            // DNS is not required for collecting local resource metrics.
        }

        var os = RuntimeInformation.OSDescription;

        int? status = null;
        var targetAddress = configuration["Monitoring:TargetAddress"] ?? "https://dev.grac.or.kr";
        var shouldProbeTarget = !environment.IsDevelopment() ||
            configuration.GetValue<bool>("Monitoring:AllowExternalTargetProbeInDevelopment");
        if (shouldProbeTarget)
        {
            try
            {
                var client = httpClientFactory.CreateClient(nameof(SystemInfoCollector));
                using var response = await client.GetAsync(
                    targetAddress,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken);
                status = (int)response.StatusCode;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                status = null;
            }
        }

        return new MonitoringInfo
        {
            Hostname = hostName,
            Ip = ip,
            Os = os,
            Status = status,
            TargetUrl = targetAddress,
            Dynamic = new DynamicInfo
            {
                CpuInfo = ReadCpuInfo(),
                MemoryInfo = ReadMemoryInfo(),
                DiskInfo = ReadDiskInfo(),
                NetworkInfo = ReadNetworkInfo()
            }
        };
    }

    private static DiskInfo ReadDiskInfo()
    {
        try
        {
            var systemRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "/";
            var drive = DriveInfo.GetDrives().FirstOrDefault(x => x.IsReady && string.Equals(x.RootDirectory.FullName, systemRoot, StringComparison.OrdinalIgnoreCase))
                        ?? DriveInfo.GetDrives().FirstOrDefault(x => x.IsReady);

            if (drive is null)
            {
                return new DiskInfo();
            }

            var total = (ulong)drive.TotalSize;
            var free = (ulong)drive.AvailableFreeSpace;
            return new DiskInfo
            {
                Total = total,
                Free = free,
                Percent = total == 0 ? 0 : Math.Round((double)(total - free) / total * 100d, 2)
            };
        }
        catch
        {
            return new DiskInfo();
        }
    }
}
