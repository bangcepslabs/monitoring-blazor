using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class IpRateLimitBucketTests
{
    [Fact]
    public void GetBucket_DistributesManyAddressesAcrossBoundedKeySpace()
    {
        var buckets = Enumerable.Range(0, 65_536)
            .Select(index => IpRateLimitBucket.GetBucket(new IPAddress([10, (byte)(index >> 16), (byte)(index >> 8), (byte)index])))
            .ToArray();

        Assert.All(buckets, bucket => Assert.InRange(bucket, 0, 4095));
        Assert.True(buckets.Distinct().Count() > 3500);
        Assert.DoesNotContain(IpRateLimitBucket.GetBucket(null), buckets);
    }

    [Fact]
    public void GetBucket_MapsIpv4MappedIpv6ToSameBucketAsIpv4()
    {
        var ipv4 = IPAddress.Parse("192.0.2.1");

        Assert.Equal(IpRateLimitBucket.GetBucket(ipv4), IpRateLimitBucket.GetBucket(ipv4.MapToIPv6()));
    }

    [Fact]
    public void GetBucket_DoesNotAllocateForIpv4OrMappedIpv6Address()
    {
        var ipv4 = IPAddress.Parse("192.0.2.1");
        var ipv4MappedIpv6 = ipv4.MapToIPv6();
        var checksum = 0;

        for (var index = 0; index < 100; index++)
        {
            checksum ^= IpRateLimitBucket.GetBucket(ipv4);
            checksum ^= IpRateLimitBucket.GetBucket(ipv4MappedIpv6);
        }

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < 100; index++)
        {
            checksum ^= IpRateLimitBucket.GetBucket(ipv4);
            checksum ^= IpRateLimitBucket.GetBucket(ipv4MappedIpv6);
        }

        var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        GC.KeepAlive(checksum);

        Assert.Equal(0, allocatedBytes);
    }

    [Fact]
    public void PartitionedLimiter_IpsWithSameBucketShareQuota()
    {
        var addressesByBucket = new Dictionary<int, IPAddress>();
        IPAddress? firstAddress = null;
        IPAddress? secondAddress = null;
        foreach (var index in Enumerable.Range(0, 10_000))
        {
            var address = new IPAddress([10, (byte)(index >> 16), (byte)(index >> 8), (byte)index]);
            var bucket = IpRateLimitBucket.GetBucket(address);
            if (addressesByBucket.TryGetValue(bucket, out firstAddress))
            {
                secondAddress = address;
                break;
            }

            addressesByBucket.Add(bucket, address);
        }

        Assert.NotNull(firstAddress);
        Assert.NotNull(secondAddress);
        using var limiter = PartitionedRateLimiter.Create<HttpContext, int>(context =>
            RateLimitPartition.GetFixedWindowLimiter(
                IpRateLimitBucket.GetBucket(context.Connection.RemoteIpAddress),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 1,
                    Window = TimeSpan.FromMinutes(1),
                    AutoReplenishment = false
                }));

        Assert.True(limiter.AttemptAcquire(CreateContext(firstAddress)).IsAcquired);
        Assert.False(limiter.AttemptAcquire(CreateContext(secondAddress)).IsAcquired);
    }

    private static HttpContext CreateContext(IPAddress address)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = address;
        return context;
    }
}
