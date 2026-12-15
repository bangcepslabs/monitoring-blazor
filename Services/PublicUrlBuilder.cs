using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Monitoring.Blazor.Services;

internal static class PublicUrlBuilder
{
    public static bool IsOriginPolicySatisfied(IConfiguration configuration, IHostEnvironment environment)
    {
        try
        {
            _ = GetConfiguredOrigin(configuration, environment);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public static string BuildAbsoluteUrl(
        HttpContext context,
        string relativePath,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var path = relativePath.StartsWith("/", StringComparison.Ordinal) ? relativePath : "/" + relativePath;
        var origin = GetConfiguredOrigin(configuration, environment);
        if (origin is not null)
        {
            return origin + path;
        }

        return $"{context.Request.Scheme}://{context.Request.Host}{context.Request.PathBase}{path}";
    }

    public static string BuildPublicOrigin(HttpContext context, IConfiguration configuration, IHostEnvironment environment)
    {
        return GetConfiguredOrigin(configuration, environment)
            ?? $"{context.Request.Scheme}://{context.Request.Host}";
    }

    private static string? GetConfiguredOrigin(IConfiguration configuration, IHostEnvironment environment)
    {
        var configuredValue = configuration["Monitoring:PublicBaseUrl"];
        if (configuredValue is null || configuredValue.Length == 0)
        {
            if (!environment.IsDevelopment())
            {
                throw new InvalidOperationException("Monitoring:PublicBaseUrl must be configured outside Development.");
            }

            return null;
        }

        if (!Uri.TryCreate(configuredValue, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && !(environment.IsDevelopment() && uri.Scheme == Uri.UriSchemeHttp))
            || string.IsNullOrWhiteSpace(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || uri.AbsolutePath != "/"
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new InvalidOperationException("Monitoring:PublicBaseUrl must be an absolute HTTPS origin outside Development (HTTP is allowed only in Development), without a path, query, or fragment.");
        }

        return uri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
    }
}
