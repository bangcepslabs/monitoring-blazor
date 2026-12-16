using System.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace Monitoring.Blazor.Services;

public static class MonitoringHealthEndpointExtensions
{
    public static WebApplication MapMonitoringHealthEndpoints(this WebApplication app)
    {
        using var process = Process.GetCurrentProcess();
        var processId = process.Id;
        var processStartedUtc = new DateTimeOffset(process.StartTime.ToUniversalTime());
        var buildId = typeof(MonitoringHealthEndpointExtensions).Module.ModuleVersionId.ToString("N");

        app.MapGet("/health", () => Results.Ok(new { status = "ok", check = "live" }));
        app.MapGet("/health/live", () => Results.Ok(new { status = "ok", check = "live" }));
        app.MapGet("/health/ready", async (
            HttpContext context,
            IDbContextFactory<MonitoringDbContext> dbFactory,
            MonitorStateService monitorState,
            MonitoringSnapshotQueue snapshotQueue,
            MonitoringHealthState healthState,
            DatabaseInitializationHealthState databaseInitializationHealth,
            IConfiguration configuration,
            EmailSettingsRepository emailSettingsRepository,
            IHostEnvironment environment,
            CancellationToken ct) =>
        {
            try
            {
                await using var db = await dbFactory.CreateDbContextAsync(ct);
                var databaseReady = await db.Database.CanConnectAsync(ct);
                var databaseInitialized = databaseInitializationHealth.IsReady;
                var hostCount = monitorState.GetSnapshot(TimeSpan.FromSeconds(15)).Count;
                var serverMonitorReady = healthState.IsReady("server-monitor", TimeSpan.FromMinutes(1));
                var snapshotPersistenceReady = !healthState.Get("snapshot-persistence").HasUnresolvedFailure;
                var snapshotQueueReady = snapshotQueue.IsReady;
                var agentKeyConfigured = !string.IsNullOrWhiteSpace(configuration["Monitoring:Ingest:ApiKey"]);
                var emailFallbackSettings = configuration.GetSection("Monitoring:Email").Get<EmailSettings>() ?? new EmailSettings();
                var fallbackEmailLinksEnabled = emailFallbackSettings.Enabled &&
                    (emailFallbackSettings.VerificationEnabled || emailFallbackSettings.PasswordResetEnabled);
                var emailSettingsReadable = true;
                var emailLinksEnabled = fallbackEmailLinksEnabled;
                try
                {
                    emailLinksEnabled = emailSettingsRepository.AreEmailLinksEnabled(emailFallbackSettings);
                }
                catch (Exception exception)
                {
                    emailSettingsReadable = false;
                    app.Logger.LogWarning(
                        "Email link settings could not be checked ({FailureType}).",
                        exception.GetType().Name);
                }

                var emailLinkOriginReady = PublicUrlBuilder.IsOriginPolicySatisfied(configuration, environment);
                var emailLinksReady = emailSettingsReadable
                    ? !emailLinksEnabled || emailLinkOriginReady
                    : !fallbackEmailLinksEnabled;
                var ready = databaseReady && databaseInitialized && serverMonitorReady && snapshotPersistenceReady && snapshotQueueReady && agentKeyConfigured && emailLinksReady;
                if (!ready)
                {
                    if (context.User.IsInRole("Admin") != true)
                    {
                        return Results.Json(new { status = "not_ready" }, statusCode: StatusCodes.Status503ServiceUnavailable);
                    }

                    return Results.Json(new
                    {
                        status = "not_ready",
                        processId,
                        processStartedUtc,
                        buildId,
                        database = databaseReady,
                        databaseInitialized,
                        databaseInitializationFailure = databaseInitializationHealth.FailureType,
                        agentKeyConfigured,
                        emailLinksEnabled,
                        emailSettingsReadable,
                        emailLinkOriginReady,
                        hosts = hostCount,
                        workers = new { serverMonitorReady, snapshotPersistenceReady, snapshotQueueReady }
                    }, statusCode: StatusCodes.Status503ServiceUnavailable);
                }

                if (context.User.IsInRole("Admin") != true)
                {
                    return Results.Json(new { status = "ready" });
                }

                return Results.Ok(new
                {
                    status = "ready",
                    processId,
                    processStartedUtc,
                    buildId,
                    database = true,
                    databaseInitialized = true,
                    databaseInitializationFailure = (string?)null,
                    agentKeyConfigured,
                    emailLinksEnabled,
                    emailSettingsReadable,
                    emailLinkOriginReady,
                    hosts = hostCount,
                    workers = new { serverMonitorReady, snapshotPersistenceReady, snapshotQueueReady }
                });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                app.Logger.LogWarning("Readiness check failed ({ErrorType}).", exception.GetType().Name);
                if (context.User.IsInRole("Admin") != true)
                {
                    return Results.Json(
                        new { status = "not_ready" },
                        statusCode: StatusCodes.Status503ServiceUnavailable);
                }

                return Results.Json(
                    new
                    {
                        status = "not_ready",
                        processId,
                        processStartedUtc,
                        buildId,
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
