using Microsoft.AspNetCore.Http;

namespace Monitoring.Blazor.Services;

public sealed class SameOriginWriteProtectionMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!IsProtectedWrite(context.Request))
        {
            await next(context);
            return;
        }

        var request = context.Request;
        var fetchSite = request.Headers["Sec-Fetch-Site"].ToString();
        var originValues = request.Headers.Origin;
        var hasForeignFetchSite = string.Equals(fetchSite, "cross-site", StringComparison.OrdinalIgnoreCase);
        var hasForeignOrigin = originValues.Count > 0 && !IsSameOrigin(request, originValues.ToString());
        if (hasForeignFetchSite || hasForeignOrigin)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsync("Cross-origin write requests are not allowed.");
            return;
        }

        await next(context);
    }

    private static bool IsProtectedWrite(HttpRequest request)
    {
        var path = request.Path;
        var protectedPath = path.StartsWithSegments("/api") ||
                            path.StartsWithSegments("/auth") ||
                            path.Equals("/parse-logs") ||
                            path.Equals("/trigger-refresh");
        var unsafeMethod = !HttpMethods.IsGet(request.Method) &&
                           !HttpMethods.IsHead(request.Method) &&
                           !HttpMethods.IsOptions(request.Method) &&
                           !HttpMethods.IsTrace(request.Method);
        return protectedPath && unsafeMethod;
    }

    private static bool IsSameOrigin(HttpRequest request, string originValue)
    {
        if (!Uri.TryCreate(originValue, UriKind.Absolute, out var origin) ||
            (origin.Scheme != Uri.UriSchemeHttp && origin.Scheme != Uri.UriSchemeHttps) ||
            !string.IsNullOrEmpty(origin.UserInfo) ||
            origin.AbsolutePath != "/" ||
            !string.IsNullOrEmpty(origin.Query) ||
            !string.IsNullOrEmpty(origin.Fragment) ||
            string.IsNullOrWhiteSpace(request.Host.Value))
        {
            return false;
        }

        if (!Uri.TryCreate($"{origin.Scheme}://{request.Host.Value}/", UriKind.Absolute, out var requestOrigin))
        {
            return false;
        }

        return string.Equals(
            origin.GetLeftPart(UriPartial.Authority),
            requestOrigin.GetLeftPart(UriPartial.Authority),
            StringComparison.OrdinalIgnoreCase);
    }
}
