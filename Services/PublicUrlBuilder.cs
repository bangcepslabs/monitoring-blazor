using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace Monitoring.Blazor.Services;

internal static class PublicUrlBuilder
{
    public static string BuildAbsoluteUrl(HttpContext context, string relativePath, IConfiguration configuration)
    {
        var path = relativePath.StartsWith("/", StringComparison.Ordinal) ? relativePath : "/" + relativePath;
        var origin = GetConfiguredOrigin(configuration);
        if (origin is not null)
        {
            return origin + path;
        }

        return $"{context.Request.Scheme}://{context.Request.Host}{context.Request.PathBase}{path}";
    }

    public static string BuildPublicOrigin(HttpContext context, IConfiguration configuration)
    {
        return GetConfiguredOrigin(configuration)
            ?? $"{context.Request.Scheme}://{context.Request.Host}";
    }

    private static string? GetConfiguredOrigin(IConfiguration configuration)
    {
        var configuredValue = configuration["Monitoring:PublicBaseUrl"];
        if (configuredValue is null || configuredValue.Length == 0)
        {
            return null;
        }

        if (!Uri.TryCreate(configuredValue, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrWhiteSpace(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || uri.AbsolutePath != "/"
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new InvalidOperationException("Monitoring:PublicBaseUrl must be an absolute HTTP(S) origin without a path, query, or fragment.");
        }

        return uri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
    }
}
