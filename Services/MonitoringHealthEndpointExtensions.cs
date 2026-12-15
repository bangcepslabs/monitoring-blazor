using Microsoft.EntityFrameworkCore;

namespace Monitoring.Blazor.Services;

public static class MonitoringHealthEndpointExtensions
{
    public static WebApplication MapMonitoringHealthEndpoints(this WebApplication app)
    {
        app.MapGet("/health", () => Results.Ok(new { status = "ok", check = "live" }));
        app.MapGet("/health/live", () => Results.Ok(new { status = "ok", check = "live" }));
        app.MapGet("/health/ready", async (
            IDbContextFactory<MonitoringDbContext> dbFactory,
            MonitorStateService monitorState,
            MonitoringHealthState healthState,
            DatabaseInitializationHealthState databaseInitializationHealth,
            IConfiguration configuration,
            CancellationToken ct) =>
        {
            try
            {
                await using var db = await dbFactory.CreateDbContextAsync(ct);
                var databaseReady = await db.Database.CanConnectAsync(ct);
                var databaseInitialized = databaseInitializationHealth.IsReady;
                var hostCount = monitorState.GetSnapshot(TimeSpan.FromSeconds(15)).Count;
                var serverMonitorReady = healthState.IsReady("server-monitor", TimeSpan.FromMinutes(1));
                var agentKeyConfigured = !string.IsNullOrWhiteSpace(configuration["Monitoring:Ingest:ApiKey"]);
                var ready = databaseReady && databaseInitialized && serverMonitorReady && agentKeyConfigured;
                if (!ready)
                {
                    return Results.Json(new
                    {
                        status = "not_ready",
                        database = databaseReady,
                        databaseInitialized,
                        databaseInitializationFailure = databaseInitializationHealth.FailureType,
                        agentKeyConfigured,
                        hosts = hostCount,
                        workers = new { serverMonitorReady }
                    }, statusCode: StatusCodes.Status503ServiceUnavailable);
                }

                return Results.Ok(new
                {
                    status = "ready",
                    database = true,
                    databaseInitialized = true,
                    databaseInitializationFailure = (string?)null,
                    agentKeyConfigured,
                    hosts = hostCount,
                    workers = new { serverMonitorReady }
                });
            }
            catch (Exception exception)
            {
                app.Logger.LogWarning(exception, "Readiness check failed.");
                return Results.Json(
                    new
                    {
                        status = "not_ready",
                        database = false,
                        databaseInitialized = databaseInitializationHealth.IsReady,
                        databaseInitializationFailure = databaseInitializationHealth.FailureType,
                        agentKeyConfigured = false
                    },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        });

        return app;
    }
}
