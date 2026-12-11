using System.Net;

namespace Monitoring.Blazor.Services;

internal static class IpRateLimitBucket
{
    private const int BucketCount = 4096;
    private const int UnknownAddressBucket = BucketCount - 1;

    public static int GetBucket(IPAddress? remoteIpAddress)
    {
        if (remoteIpAddress is null)
        {
            return UnknownAddressBucket;
        }

        Span<byte> addressBytes = stackalloc byte[16];
        if (!remoteIpAddress.TryWriteBytes(addressBytes, out var bytesWritten))
        {
            return UnknownAddressBucket;
        }

        var bytesToHash = addressBytes[..bytesWritten];
        if (remoteIpAddress.IsIPv4MappedToIPv6)
        {
            bytesToHash = bytesToHash[^4..];
        }

        var hash = 2166136261u;
        foreach (var octet in bytesToHash)
        {
            hash = unchecked((hash ^ octet) * 16777619u);
        }

        return (int)(hash % UnknownAddressBucket);
    }
}
