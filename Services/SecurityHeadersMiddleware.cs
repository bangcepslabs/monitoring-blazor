using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;

namespace Monitoring.Blazor.Services;

public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public const string CspNonceItemKey = "OpsEye.CspNonce";

    public Task InvokeAsync(HttpContext context)
    {
        var acceptsHtml = context.Request.GetTypedHeaders().Accept?
            .Any(value => string.Equals(value.MediaType.Value, "text/html", StringComparison.OrdinalIgnoreCase)) == true;
        var isHtmlDocument = acceptsHtml && HttpMethods.IsGet(context.Request.Method);
        var nonce = isHtmlDocument ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) : null;
        if (nonce is not null)
        {
            context.Items[CspNonceItemKey] = nonce;
        }

        context.Response.Headers.TryAdd("X-Content-Type-Options", "nosniff");
        context.Response.Headers.TryAdd("X-Frame-Options", "SAMEORIGIN");
        context.Response.Headers.TryAdd("Referrer-Policy", "strict-origin-when-cross-origin");
        var webSocketSource = context.Request.Host.HasValue
            ? $"{(context.Request.IsHttps ? "wss" : "ws")}://{context.Request.Host.ToUriComponent()}"
            : string.Empty;
        var connectSources = string.IsNullOrEmpty(webSocketSource)
            ? "'self'"
            : $"'self' {webSocketSource}";
        var scriptSources = nonce is null ? "'self'" : $"'self' 'nonce-{nonce}'";
        context.Response.Headers.TryAdd(
            "Content-Security-Policy",
            "default-src 'self'; base-uri 'self'; form-action 'self'; frame-ancestors 'self'; object-src 'none'; " +
            $"script-src {scriptSources}; style-src 'self' 'unsafe-inline'; " +
            "img-src 'self' data: blob: https://tile.openstreetmap.org; font-src 'self' data:; " +
            $"connect-src {connectSources}");
        context.Response.Headers.TryAdd("Permissions-Policy", "camera=(), microphone=(), geolocation=()");

        isHtmlDocument |= acceptsHtml && HttpMethods.IsHead(context.Request.Method);
        if (context.Request.Path.StartsWithSegments("/api") ||
            context.Request.Path.StartsWithSegments("/auth") ||
            context.Request.Path.StartsWithSegments("/health") ||
            isHtmlDocument)
        {
            context.Response.Headers.CacheControl = "no-store, max-age=0";
            context.Response.Headers.Pragma = "no-cache";
        }

        return next(context);
    }
}
