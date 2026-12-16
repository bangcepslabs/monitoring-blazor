using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class IpApiService
{
    private const int MaxRequestsPerMinute = 40;
    private const int MaxInFlightLookups = 128;
    private const int MaxProviderResponseBytes = 16 * 1024;
    private const int MaxProviderTextFieldLength = 256;
    private static readonly TimeSpan RateWindow = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MaxProviderRateLimitDelay = TimeSpan.FromHours(1);
    private static readonly TimeSpan SuccessCacheDuration = TimeSpan.FromHours(24);
    private static readonly TimeSpan FailureCacheDuration = TimeSpan.FromMinutes(5);
    private static readonly SemaphoreSlim RateGate = new(1, 1);
    private static readonly Queue<DateTimeOffset> RequestWindow = new();
    private static DateTimeOffset _providerRateLimitUntilUtc = DateTimeOffset.MinValue;
    private static readonly BoundedInFlightTaskRegistry<string, Lazy<Task<IpApiResult>>> InFlight =
        new(MaxInFlightLookups, StringComparer.OrdinalIgnoreCase);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _httpClient;
    private readonly BoundedIpApiResultCache _cache;
    private readonly ILogger<IpApiService> _logger;

    public IpApiService(HttpClient httpClient, BoundedIpApiResultCache cache, ILogger<IpApiService> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _logger = logger;
    }

    public Task<IpApiResult> GetIpInfoAsync(string ip)
        => GetIpInfoAsync(ip, CancellationToken.None);

    public async Task<IpApiResult> GetIpInfoAsync(string ip, CancellationToken cancellationToken)
    {
        var normalized = NormalizeIp(ip);
        if (normalized is null)
        {
            return new IpApiResult
            {
                Query = ip?.Trim() ?? string.Empty,
                Status = "error"
            };
        }

        var cacheKey = BuildCacheKey(normalized);
        if (_cache.TryGetValue(cacheKey, out var cached) && cached is not null)
        {
            return cached;
        }

        Lazy<Task<IpApiResult>>? candidate = null;
        candidate = new Lazy<Task<IpApiResult>>(
            () => FetchAndCacheAsync(normalized, () => InFlight.TryRemove(normalized, candidate!)),
            LazyThreadSafetyMode.ExecutionAndPublication);
        if (!InFlight.TryGetOrAdd(normalized, candidate, out var lazy))
        {
            return CreateResult(normalized, "throttled");
        }

        try
        {
            return await lazy.Value.WaitAsync(cancellationToken);
        }
        catch
        {
            if (lazy.IsValueCreated && lazy.Value.IsFaulted)
            {
                InFlight.TryRemove(normalized, lazy);
            }

            throw;
        }
    }

    private async Task<IpApiResult> FetchAndCacheAsync(string ip, Action removeInFlight)
    {
        try
        {
            using var timeoutCts = new CancellationTokenSource(_httpClient.Timeout);
            var timeoutToken = timeoutCts.Token;
            var cacheKey = BuildCacheKey(ip);
            if (_cache.TryGetValue(cacheKey, out var cached) && cached is not null)
            {
                return cached;
            }

            await WaitForRateSlotAsync(timeoutToken);

            using var response = await _httpClient.GetAsync(
                $"http://ip-api.com/json/{Uri.EscapeDataString(ip)}",
                HttpCompletionOption.ResponseHeadersRead,
                timeoutToken);
            await UpdateProviderRateLimitAsync(response);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var throttled = CreateResult(ip, "throttled");
                _cache.Set(cacheKey, throttled, FailureCacheDuration);
                return throttled;
            }

            if (!response.IsSuccessStatusCode)
            {
                var failed = CreateResult(ip, "error");
                _cache.Set(cacheKey, failed, FailureCacheDuration);
                _logger.LogWarning("ip-api request failed with status {StatusCode}.", response.StatusCode);
                return failed;
            }

            var content = await ReadProviderResponseAsync(response.Content, timeoutToken);
            if (content is null)
            {
                var oversized = CreateResult(ip, "error");
                _cache.Set(cacheKey, oversized, FailureCacheDuration);
                _logger.LogWarning("ip-api response exceeded the {MaxResponseBytes}-byte limit.", MaxProviderResponseBytes);
                return oversized;
            }

            var result = JsonSerializer.Deserialize<IpApiResult>(content, JsonOptions) ?? CreateResult(ip, "error");
            NormalizeProviderResult(result, ip);

            var ttl = string.Equals(result.Status, "success", StringComparison.OrdinalIgnoreCase)
                ? SuccessCacheDuration
                : FailureCacheDuration;

            _cache.Set(cacheKey, result, ttl);
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Error fetching IP info ({ErrorType}).", ex.GetType().Name);
            var error = CreateResult(ip, "error");
            _cache.Set(BuildCacheKey(ip), error, FailureCacheDuration);
            return error;
        }
        finally
        {
            removeInFlight();
        }
    }

    private static async Task WaitForRateSlotAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            TimeSpan delay = TimeSpan.Zero;
            await RateGate.WaitAsync(cancellationToken);
            try
            {
                var now = DateTimeOffset.UtcNow;
                if (_providerRateLimitUntilUtc > now)
                {
                    delay = _providerRateLimitUntilUtc - now;
                }
                else
                {
                    _providerRateLimitUntilUtc = DateTimeOffset.MinValue;
                    while (RequestWindow.Count > 0 && now - RequestWindow.Peek() >= RateWindow)
                    {
                        RequestWindow.Dequeue();
                    }

                    if (RequestWindow.Count < MaxRequestsPerMinute)
                    {
                        RequestWindow.Enqueue(now);
                        return;
                    }

                    delay = RequestWindow.Peek() + RateWindow - now;
                    if (delay < TimeSpan.Zero)
                    {
                        delay = TimeSpan.Zero;
                    }
                }
            }
            finally
            {
                RateGate.Release();
            }

            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, cancellationToken);
            }
        }
    }

    private static async Task UpdateProviderRateLimitAsync(HttpResponseMessage response)
    {
        var delay = GetProviderRateLimitDelay(response);
        if (delay == TimeSpan.Zero)
        {
            return;
        }

        var pauseUntilUtc = DateTimeOffset.UtcNow.Add(delay);

        await RateGate.WaitAsync();
        try
        {
            if (pauseUntilUtc > _providerRateLimitUntilUtc)
            {
                _providerRateLimitUntilUtc = pauseUntilUtc;
            }
        }
        finally
        {
            RateGate.Release();
        }
    }

    internal static TimeSpan GetProviderRateLimitDelay(HttpResponseMessage response)
    {
        var isExhausted = response.StatusCode == HttpStatusCode.TooManyRequests ||
            (TryGetHeaderInteger(response, "X-Rl", out var remaining) && remaining == 0);
        if (!isExhausted)
        {
            return TimeSpan.Zero;
        }

        if (!TryGetHeaderInteger(response, "X-Ttl", out var ttlSeconds) || ttlSeconds < 0)
        {
            return RateWindow;
        }

        return TimeSpan.FromSeconds(Math.Min(ttlSeconds, MaxProviderRateLimitDelay.TotalSeconds));
    }

    private static bool TryGetHeaderInteger(HttpResponseMessage response, string name, out int value)
    {
        value = 0;
        return response.Headers.TryGetValues(name, out var values) &&
            int.TryParse(values.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    private static async Task<string?> ReadProviderResponseAsync(HttpContent content, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > MaxProviderResponseBytes)
        {
            return null;
        }

        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[MaxProviderResponseBytes + 1];
        var totalBytesRead = 0;
        while (totalBytesRead < buffer.Length)
        {
            var bytesRead = await stream.ReadAsync(buffer.AsMemory(totalBytesRead), cancellationToken);
            if (bytesRead == 0)
            {
                break;
            }

            totalBytesRead += bytesRead;
        }

        return totalBytesRead > MaxProviderResponseBytes
            ? null
            : Encoding.UTF8.GetString(buffer, 0, totalBytesRead);
    }

    private static void NormalizeProviderResult(IpApiResult result, string requestedIp)
    {
        result.Query = requestedIp;
        result.Status = LimitText(result.Status, 64);
        result.Country = LimitText(result.Country, MaxProviderTextFieldLength);
        result.CountryCode = LimitText(result.CountryCode, MaxProviderTextFieldLength);
        result.Region = LimitText(result.Region, MaxProviderTextFieldLength);
        result.RegionName = LimitText(result.RegionName, MaxProviderTextFieldLength);
        result.City = LimitText(result.City, MaxProviderTextFieldLength);
        result.Zip = LimitText(result.Zip, MaxProviderTextFieldLength);
        result.Timezone = LimitText(result.Timezone, MaxProviderTextFieldLength);
        result.Isp = LimitText(result.Isp, MaxProviderTextFieldLength);
        result.Org = LimitText(result.Org, MaxProviderTextFieldLength);
        result.As = LimitText(result.As, MaxProviderTextFieldLength);

        if (string.IsNullOrWhiteSpace(result.Status))
        {
            result.Status = "error";
        }
    }

    private static string LimitText(string? value, int maxLength)
        => string.IsNullOrEmpty(value) ? string.Empty : value[..Math.Min(value.Length, maxLength)];

    private static string? NormalizeIp(string? ip)
    {
        var value = ip?.Trim();
        if (string.IsNullOrWhiteSpace(value) ||
            value.Length > IpBatchInputLimits.MaxAddressLength ||
            !IPAddress.TryParse(value, out var address))
        {
            return null;
        }

        return address.ToString();
    }

    private static string BuildCacheKey(string ip)
        => $"ip-api:{ip.ToLowerInvariant()}";

    private static IpApiResult CreateResult(string ip, string status)
        => new()
        {
            Query = ip,
            Status = status
        };
}
