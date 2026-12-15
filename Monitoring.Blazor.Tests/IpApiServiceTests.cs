using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.Logging;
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
        var cache = new BoundedIpApiResultCache();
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
        var cache = new BoundedIpApiResultCache();
        var service = new IpApiService(httpClient, cache, NullLogger<IpApiService>.Instance);

        var result = await service.GetIpInfoAsync("not-an-ip");

        Assert.Equal("error", result.Status);
        Assert.Empty(handler.RequestUris);
    }

    [Fact]
    public async Task GetIpInfoAsync_HonorsProviderRateLimitResetHeaders()
    {
        var handler = new RateLimitHeaderHandler();
        using var httpClient = new HttpClient(handler);
        var cache = new BoundedIpApiResultCache();
        var service = new IpApiService(httpClient, cache, NullLogger<IpApiService>.Instance);

        await service.GetIpInfoAsync("192.0.2.10");
        await service.GetIpInfoAsync("192.0.2.11");

        var requestTimes = handler.RequestTimes.ToArray();
        Assert.Equal(2, requestTimes.Length);
        Assert.True(requestTimes[1] - requestTimes[0] >= TimeSpan.FromMilliseconds(800));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetIpInfoAsync_FailureLogsDoNotIncludeQueriedIp(bool throwException)
    {
        const string queriedIp = "198.51.100.7";
        var handler = new FailureHandler(queriedIp, throwException);
        var logger = new RecordingLogger();
        using var httpClient = new HttpClient(handler);
        var cache = new BoundedIpApiResultCache();
        var service = new IpApiService(httpClient, cache, logger);

        await service.GetIpInfoAsync(queriedIp);

        Assert.NotEmpty(logger.Messages);
        Assert.All(logger.Messages, message => Assert.DoesNotContain(queriedIp, message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task GetIpInfoAsync_OversizedProviderResponseReturnsError()
    {
        var handler = new PayloadHandler($"{{\"status\":\"success\",\"city\":\"{new string('x', 20_000)}\"}}", omitContentLength: true);
        using var httpClient = new HttpClient(handler);
        var service = new IpApiService(httpClient, new BoundedIpApiResultCache(), NullLogger<IpApiService>.Instance);

        var result = await service.GetIpInfoAsync("198.51.100.8");

        Assert.Equal("error", result.Status);
        Assert.Equal(string.Empty, result.City);
    }

    [Fact]
    public async Task GetIpInfoAsync_AppliesHttpTimeoutWhileReadingResponseBody()
    {
        using var httpClient = new HttpClient(new DelayedBodyHandler(TimeSpan.FromMilliseconds(150)))
        {
            Timeout = TimeSpan.FromMilliseconds(40)
        };
        var service = new IpApiService(httpClient, new BoundedIpApiResultCache(), NullLogger<IpApiService>.Instance);

        var result = await service.GetIpInfoAsync("192.0.2.99");

        Assert.Equal("error", result.Status);
    }

    [Fact]
    public async Task GetIpInfoAsync_ProviderTextFieldsAreCappedBeforeCaching()
    {
        var handler = new PayloadHandler($"{{\"status\":\"success\",\"query\":\"203.0.113.1\",\"city\":\"{new string('x', 2_000)}\"}}");
        using var httpClient = new HttpClient(handler);
        var service = new IpApiService(httpClient, new BoundedIpApiResultCache(), NullLogger<IpApiService>.Instance);

        var result = await service.GetIpInfoAsync("203.0.113.1");

        Assert.Equal("203.0.113.1", result.Query);
        Assert.Equal(256, result.City.Length);
    }

    [Theory]
    [InlineData("61", 61)]
    [InlineData("3600", 3600)]
    [InlineData("7200", 3600)]
    public void GetProviderRateLimitDelay_UsesProviderTtlUpToOneHour(string ttl, int expectedSeconds)
    {
        using var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        response.Headers.TryAddWithoutValidation("X-Ttl", ttl);

        var delay = IpApiService.GetProviderRateLimitDelay(response);

        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), delay);
    }

    [Fact]
    public void GetProviderRateLimitDelay_UsesFallbackForMissingOrInvalidTtl()
    {
        using var missing = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        using var invalid = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        invalid.Headers.TryAddWithoutValidation("X-Ttl", "invalid");

        Assert.Equal(TimeSpan.FromMinutes(1), IpApiService.GetProviderRateLimitDelay(missing));
        Assert.Equal(TimeSpan.FromMinutes(1), IpApiService.GetProviderRateLimitDelay(invalid));
    }

    [Fact]
    public void GetProviderRateLimitDelay_ReturnsZeroWhenProviderHasCapacity()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK);
        response.Headers.TryAddWithoutValidation("X-Rl", "2");

        Assert.Equal(TimeSpan.Zero, IpApiService.GetProviderRateLimitDelay(response));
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

    private sealed class RateLimitHeaderHandler : HttpMessageHandler
    {
        private int _requestCount;

        public ConcurrentQueue<DateTimeOffset> RequestTimes { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestTimes.Enqueue(DateTimeOffset.UtcNow);
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"success\",\"query\":\"192.0.2.10\"}")
            };

            if (Interlocked.Increment(ref _requestCount) == 1)
            {
                response.Headers.TryAddWithoutValidation("X-Rl", "0");
                response.Headers.TryAddWithoutValidation("X-Ttl", "1");
            }

            return Task.FromResult(response);
        }
    }

    private sealed class FailureHandler(string queriedIp, bool throwException) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (throwException)
            {
                throw new HttpRequestException($"Request failed for {queriedIp}.");
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
        }
    }

    private sealed class PayloadHandler(string payload, bool omitContentLength = false) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = new StringContent(payload);
            if (omitContentLength)
            {
                content.Headers.ContentLength = null;
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    private sealed class DelayedBodyHandler(TimeSpan delay) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new DelayedBodyContent("{\"status\":\"success\",\"query\":\"192.0.2.99\"}", delay)
            });
    }

    private sealed class DelayedBodyContent(string payload, TimeSpan delay) : HttpContent
    {
        protected override Task<Stream> CreateContentReadStreamAsync() =>
            Task.FromResult<Stream>(new DelayedBodyStream(System.Text.Encoding.UTF8.GetBytes(payload), delay));

        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) =>
            throw new NotSupportedException();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private sealed class DelayedBodyStream(byte[] payload, TimeSpan delay) : Stream
    {
        private bool _sent;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => payload.Length;
        public override long Position { get => _sent ? payload.Length : 0; set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_sent)
            {
                return 0;
            }

            await Task.Delay(delay, cancellationToken);
            var count = Math.Min(buffer.Length, payload.Length);
            payload.AsMemory(0, count).CopyTo(buffer);
            _sent = true;
            return count;
        }
    }

    private sealed class RecordingLogger : ILogger<IpApiService>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
            if (exception is not null)
            {
                Messages.Add(exception.ToString());
            }
        }
    }
}
