using Microsoft.AspNetCore.Http;

namespace Monitoring.Blazor.Services;

public sealed class DatabaseInitializationGateMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, DatabaseInitializationHealthState healthState)
    {
        if (healthState.IsReady || !RequiresDatabase(context.Request.Path))
        {
            await next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.Headers.RetryAfter = "30";
        await context.Response.WriteAsJsonAsync(new
        {
            status = "not_ready",
            code = "database_initializing",
            message = "The service is initializing. Please retry shortly."
        }, context.RequestAborted);
    }

    private static bool RequiresDatabase(PathString path) =>
        path.StartsWithSegments("/api") || path.StartsWithSegments("/auth");
}
