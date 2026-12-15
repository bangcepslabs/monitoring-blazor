using System.Globalization;
using Microsoft.AspNetCore.Mvc;

namespace Monitoring.Blazor.Services;

public static class NotificationSettingsEndpointExtensions
{
    public static WebApplication MapNotificationSettingsEndpoints(this WebApplication app)
    {
        app.MapGet("/api/alerts/settings", (AlertSettingsRepository repo, IConfiguration config) =>
        {
            var baseSettings = config.GetSection("Monitoring:Alerts").Get<AlertSettings>() ?? new AlertSettings();
            return Results.Ok(repo.Load(baseSettings));
        });


        app.MapPost("/api/alerts/settings", async (HttpRequest request, HttpContext context, AlertSettingsRepository repo, AuditLogService auditLogService) =>
        {
            var settings = await request.ReadJsonOrNullAsync<AlertSettings>();
            if (settings is null)
            {
                return Results.BadRequest("Invalid settings");
            }

            var baseSettings = context.RequestServices.GetRequiredService<IConfiguration>().GetSection("Monitoring:Alerts").Get<AlertSettings>() ?? new AlertSettings();
            var before = repo.Load(baseSettings);
            repo.Save(settings);
            await auditLogService.WriteChangeAsync(
                "alert_settings_update",
                null,
                [
                    new AuditChange("Enabled", before.Enabled.ToString(), settings.Enabled.ToString()),
            new AuditChange("CpuThreshold", before.CpuThreshold.ToString(CultureInfo.InvariantCulture), settings.CpuThreshold.ToString(CultureInfo.InvariantCulture)),
            new AuditChange("RamThreshold", before.RamThreshold.ToString(CultureInfo.InvariantCulture), settings.RamThreshold.ToString(CultureInfo.InvariantCulture)),
            new AuditChange("DiskThreshold", before.DiskThreshold.ToString(CultureInfo.InvariantCulture), settings.DiskThreshold.ToString(CultureInfo.InvariantCulture)),
            new AuditChange("CooldownMinutes", before.CooldownMinutes.ToString(CultureInfo.InvariantCulture), settings.CooldownMinutes.ToString(CultureInfo.InvariantCulture)),
            new AuditChange("RecoveryEnabled", before.RecoveryEnabled.ToString(), settings.RecoveryEnabled.ToString()),
            new AuditChange("AnomalyEnabled", before.AnomalyEnabled.ToString(), settings.AnomalyEnabled.ToString()),
            new AuditChange("MaintenanceWindowEnabled", before.MaintenanceWindowEnabled.ToString(), settings.MaintenanceWindowEnabled.ToString())
                ],
                true,
                "Alert settings updated",
                context.RequestAborted);
            return Results.Ok();
        }).WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.SettingsMaxBytes));

        app.MapGet("/api/email/settings", (EmailSettingsRepository repo, IConfiguration config) =>
        {
            var baseSettings = config.GetSection("Monitoring:Email").Get<EmailSettings>() ?? new EmailSettings();
            return Results.Ok(repo.Load(baseSettings));
        });

        app.MapPost("/api/email/settings", async (HttpRequest request, HttpContext context, EmailSettingsRepository repo, AuditLogService auditLogService) =>
        {
            var settings = await request.ReadJsonOrNullAsync<EmailSettings>();
            if (settings is null)
            {
                return Results.BadRequest("Invalid settings");
            }

            var baseSettings = context.RequestServices.GetRequiredService<IConfiguration>().GetSection("Monitoring:Email").Get<EmailSettings>() ?? new EmailSettings();
            var before = repo.Load(baseSettings);
            repo.Save(settings);
            await auditLogService.WriteChangeAsync(
                "email_settings_update",
                null,
                [
                    new AuditChange("Enabled", before.Enabled.ToString(), settings.Enabled.ToString()),
            new AuditChange("VerificationEnabled", before.VerificationEnabled.ToString(), settings.VerificationEnabled.ToString()),
            new AuditChange("PasswordResetEnabled", before.PasswordResetEnabled.ToString(), settings.PasswordResetEnabled.ToString()),
            new AuditChange("SmtpHost", before.SmtpHost, settings.SmtpHost),
            new AuditChange("SmtpPort", before.SmtpPort.ToString(CultureInfo.InvariantCulture), settings.SmtpPort.ToString(CultureInfo.InvariantCulture)),
            new AuditChange("EnableSsl", before.EnableSsl.ToString(), settings.EnableSsl.ToString()),
            new AuditChange("UseDefaultCredentials", before.UseDefaultCredentials.ToString(), settings.UseDefaultCredentials.ToString()),
            new AuditChange("FromAddress", before.FromAddress, settings.FromAddress),
            new AuditChange("FromName", before.FromName, settings.FromName)
                ],
                true,
                "Email settings updated",
                context.RequestAborted);
            return Results.Ok();
        }).WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.SettingsMaxBytes));

        app.MapGet("/api/notification/settings", (NotificationSettingsRepository repo, IConfiguration config) =>
        {
            var baseSettings = config.GetSection("Monitoring:Notifications").Get<NotificationSettings>() ?? new NotificationSettings();
            return Results.Ok(repo.Load(baseSettings));
        });

        app.MapPost("/api/notification/settings", async (HttpRequest request, HttpContext context, NotificationSettingsRepository repo, AuditLogService auditLogService) =>
        {
            var settings = await request.ReadJsonOrNullAsync<NotificationSettings>();
            if (settings is null)
            {
                return Results.BadRequest("Invalid settings");
            }

            var baseSettings = context.RequestServices.GetRequiredService<IConfiguration>().GetSection("Monitoring:Notifications").Get<NotificationSettings>() ?? new NotificationSettings();
            var before = repo.Load(baseSettings);
            repo.Save(settings);
            await auditLogService.WriteChangeAsync(
                "notification_settings_update",
                null,
                [
                    new AuditChange("Enabled", before.Enabled.ToString(), settings.Enabled.ToString()),
            new AuditChange("SlackEnabled", before.SlackEnabled.ToString(), settings.SlackEnabled.ToString()),
            new AuditChange("SlackWebhookUrl", before.SlackWebhookUrl, settings.SlackWebhookUrl),
            new AuditChange("TeamsEnabled", before.TeamsEnabled.ToString(), settings.TeamsEnabled.ToString()),
            new AuditChange("TeamsWebhookUrl", before.TeamsWebhookUrl, settings.TeamsWebhookUrl),
            new AuditChange("DoorayEnabled", before.DoorayEnabled.ToString(), settings.DoorayEnabled.ToString()),
            new AuditChange("DoorayChannelId", before.DoorayChannelId, settings.DoorayChannelId),
            new AuditChange("DoorayApiToken", before.DoorayApiToken, settings.DoorayApiToken),
            new AuditChange("DiscordEnabled", before.DiscordEnabled.ToString(), settings.DiscordEnabled.ToString()),
            new AuditChange("KakaoWorkEnabled", before.KakaoWorkEnabled.ToString(), settings.KakaoWorkEnabled.ToString()),
            new AuditChange("WebhookEnabled", before.WebhookEnabled.ToString(), settings.WebhookEnabled.ToString()),
            new AuditChange("WebhookUrl", before.WebhookUrl, settings.WebhookUrl)
                ],
                true,
                "Notification settings updated",
                context.RequestAborted);
            return Results.Ok();
        }).WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.SettingsMaxBytes));

        app.MapRuntimeSettingsEndpoints();

        return app;
    }
}
