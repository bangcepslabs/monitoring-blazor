using System.Net;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class IpApiServiceTests
{
    [Fact]
    public async Task GetIpInfoAsync_EquivalentIpv6FormsShareOneExternalLookup()
    {
        var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new IpApiService(httpClient, cache, NullLogger<IpApiService>.Instance);

        await service.GetIpInfoAsync("2001:0db8:0000:0000:0000:0000:0000:0001");
        await service.GetIpInfoAsync("2001:db8::1");

        Assert.Single(handler.RequestUris);
        Assert.Equal("/json/2001%3Adb8%3A%3A1", handler.RequestUris[0].AbsolutePath);
    }

    [Fact]
    public async Task GetIpInfoAsync_InvalidAddressDoesNotCallExternalService()
    {
        var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new IpApiService(httpClient, cache, NullLogger<IpApiService>.Instance);

        var result = await service.GetIpInfoAsync("not-an-ip");

        Assert.Equal("error", result.Status);
        Assert.Empty(handler.RequestUris);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<Uri> RequestUris { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUris.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"success\",\"query\":\"2001:db8::1\"}")
            });
        }
    }
}
