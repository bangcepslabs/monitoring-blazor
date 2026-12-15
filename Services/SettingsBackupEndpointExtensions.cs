using Microsoft.AspNetCore.Mvc;

namespace Monitoring.Blazor.Services;

public static class SettingsBackupEndpointExtensions
{
    public static WebApplication MapSettingsBackupEndpoints(this WebApplication app)
    {
        app.MapGet("/api/settings/backup", async (
            HttpContext context,
            SettingsBackupService backupService,
            AuditLogService auditLogService) =>
        {
            var payload = backupService.CreateBackup();
            await auditLogService.WriteAsync(
                "settings_backup",
                null,
                true,
                "settings backup generated",
                context.RequestAborted);
            return Results.Json(payload);
        });

        app.MapPost("/api/settings/restore", async (
            HttpRequest request,
            SettingsBackupService backupService,
            AuditLogService auditLogService) =>
        {
            var payload = await request.ReadJsonOrNullAsync<SettingsBackupPayload>();
            if (payload is null || !SettingsBackupPayloadValidator.HasAllSections(payload))
            {
                return Results.BadRequest("Invalid backup payload.");
            }

            backupService.Restore(payload);
            await auditLogService.WriteAsync(
                "settings_restore",
                null,
                true,
                "settings restored from backup payload",
                request.HttpContext.RequestAborted);
            return Results.Ok();
        }).WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.DefaultMaxBytes));

        app.MapGet("/api/settings/backups", (SettingsBackupArchiveService archiveService) =>
            Results.Ok(archiveService.GetRecentArchives(20).Select(archive => new
            {
                archive.FileName,
                archive.CreatedUtc,
                archive.SizeBytes,
                archive.Kind
            })));

        return app;
    }
}
