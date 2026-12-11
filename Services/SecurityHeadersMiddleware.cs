using Microsoft.AspNetCore.Http;

namespace Monitoring.Blazor.Services;

public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        context.Response.Headers.TryAdd("X-Content-Type-Options", "nosniff");
        context.Response.Headers.TryAdd("X-Frame-Options", "SAMEORIGIN");
        context.Response.Headers.TryAdd("Referrer-Policy", "strict-origin-when-cross-origin");
        context.Response.Headers.TryAdd(
            "Content-Security-Policy",
            "base-uri 'self'; form-action 'self'; frame-ancestors 'self'; object-src 'none'");
        context.Response.Headers.TryAdd("Permissions-Policy", "camera=(), microphone=(), geolocation=()");

        return next(context);
    }
}
