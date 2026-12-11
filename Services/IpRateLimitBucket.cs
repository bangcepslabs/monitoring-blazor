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

        var address = remoteIpAddress.IsIPv4MappedToIPv6
            ? remoteIpAddress.MapToIPv4()
            : remoteIpAddress;
        var hash = 2166136261u;
        foreach (var octet in address.GetAddressBytes())
        {
            hash = unchecked((hash ^ octet) * 16777619u);
        }

        return (int)(hash % UnknownAddressBucket);
    }
}
