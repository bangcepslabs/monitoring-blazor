using System.Net.NetworkInformation;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed partial class SystemInfoCollector
{
    private NetworkInfo ReadNetworkInfo()
    {
        lock (_netLock)
        {
            var current = ReadNetworkSnapshot();
            var now = DateTime.UtcNow;
            var elapsed = Math.Max((now - _lastNetSampleUtc).TotalSeconds, 1);

            var sentPerSec = CalculatePerSecond(current.BytesSent, _lastNet.BytesSent, elapsed);
            var recvPerSec = CalculatePerSecond(current.BytesRecv, _lastNet.BytesRecv, elapsed);

            _lastNet = current;
            _lastNetSampleUtc = now;

            return new NetworkInfo
            {
                BytesSent = current.BytesSent,
                BytesRecv = current.BytesRecv,
                SentPerSec = sentPerSec,
                RecvPerSec = recvPerSec,
                SentMbps = Math.Round((sentPerSec * 8d) / (1024d * 1024d), 3),
                RecvMbps = Math.Round((recvPerSec * 8d) / (1024d * 1024d), 3),
                PacketsSent = current.PacketsSent,
                PacketsRecv = current.PacketsRecv,
                ErrIn = current.ErrIn,
                ErrOut = current.ErrOut,
                DropIn = current.DropIn,
                DropOut = current.DropOut
            };
        }
    }

    private static long CalculatePerSecond(ulong current, ulong previous, double elapsedSeconds)
    {
        if (current <= previous || elapsedSeconds <= 0)
        {
            return 0;
        }

        var rate = (current - previous) / elapsedSeconds;
        return !double.IsFinite(rate) || rate >= long.MaxValue
            ? long.MaxValue
            : (long)rate;
    }

    private static NetSnapshot ReadNetworkSnapshot()
    {
        ulong bytesSent = 0;
        ulong bytesRecv = 0;
        ulong packetsSent = 0;
        ulong packetsRecv = 0;
        ulong errIn = 0;
        ulong errOut = 0;
        ulong dropIn = 0;
        ulong dropOut = 0;

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            {
                continue;
            }

            try
            {
                var stats = nic.GetIPStatistics();
                bytesSent += (ulong)stats.BytesSent;
                bytesRecv += (ulong)stats.BytesReceived;
                packetsSent += (ulong)stats.UnicastPacketsSent;
                packetsRecv += (ulong)stats.UnicastPacketsReceived;
                errIn += (ulong)stats.IncomingPacketsWithErrors;
                errOut += (ulong)stats.OutgoingPacketsWithErrors;
                dropIn += (ulong)stats.IncomingPacketsDiscarded;
                // Some platforms do not expose OutgoingPacketsDiscarded consistently.
                dropOut += 0;
            }
            catch
            {
                // Ignore NIC failures.
            }
        }

        return new NetSnapshot(bytesSent, bytesRecv, packetsSent, packetsRecv, errIn, errOut, dropIn, dropOut);
    }

    private sealed record NetSnapshot(
        ulong BytesSent,
        ulong BytesRecv,
        ulong PacketsSent,
        ulong PacketsRecv,
        ulong ErrIn,
        ulong ErrOut,
        ulong DropIn,
        ulong DropOut);
}
