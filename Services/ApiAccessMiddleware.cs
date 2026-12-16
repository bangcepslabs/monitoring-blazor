using Microsoft.AspNetCore.Http;

namespace Monitoring.Blazor.Services;

public sealed class ApiAccessMiddleware(RequestDelegate next, IConfiguration configuration)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;

        if (ApiAccessPolicy.IsPublicIngest(path))
        {
            var configuredAgentKey = configuration["Monitoring:Ingest:ApiKey"];
            var suppliedAgentKey = context.Request.Headers["X-OpsEye-Agent-Key"].ToString();
            if (!AgentKeyValidator.IsValid(configuredAgentKey, suppliedAgentKey))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsync("Valid agent key required.");
                return;
            }
        }

        if (ApiAccessPolicy.RequiresAdmin(path) && context.User.IsInRole("Admin") != true)
        {
            context.Response.StatusCode = context.User.Identity?.IsAuthenticated == true
                ? StatusCodes.Status403Forbidden
                : StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsync(context.User.Identity?.IsAuthenticated == true
                ? "Administrator role required."
                : "Authentication required.");
            return;
        }

        if (path.StartsWithSegments("/api") &&
            !ApiAccessPolicy.IsPublicIngest(path) &&
            context.User.Identity?.IsAuthenticated != true)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsync("Authentication required.");
            return;
        }

        await next(context);
    }
}
