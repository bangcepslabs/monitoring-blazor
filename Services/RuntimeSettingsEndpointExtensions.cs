using System.Globalization;
using Microsoft.AspNetCore.Mvc;

namespace Monitoring.Blazor.Services;

public static class RuntimeSettingsEndpointExtensions
{
    public static WebApplication MapRuntimeSettingsEndpoints(this WebApplication app)
    {
        app.MapGet("/api/runtime/ollama", (RuntimeSettingsRepository repo, IConfiguration config) =>
        {
            var baseSettings = config.GetSection("Monitoring:Ollama").Get<OllamaRuntimeSettings>() ?? new OllamaRuntimeSettings();
            return Results.Ok(repo.LoadOllama(baseSettings));
        });

        app.MapGet("/api/runtime/ollama/status", async (OllamaClient client, CancellationToken ct) =>
            Results.Ok(await client.CheckConnectionAsync(ct))).RequireAuthorization();

        app.MapPost("/api/runtime/ollama", async (HttpRequest request, HttpContext context, RuntimeSettingsRepository repo, AuditLogService auditLogService) =>
        {
            var settings = await request.ReadJsonOrNullAsync<OllamaRuntimeSettings>();
            if (settings is null)
            {
                return Results.BadRequest("Invalid settings");
            }

            var validationError = OllamaRuntimeSettingsValidation.Validate(settings);
            if (validationError is not null)
            {
                return Results.BadRequest(validationError);
            }

            var baseSettings = context.RequestServices.GetRequiredService<IConfiguration>().GetSection("Monitoring:Ollama").Get<OllamaRuntimeSettings>() ?? new OllamaRuntimeSettings();
            var before = repo.LoadOllama(baseSettings);
            repo.SaveOllama(settings);
            await auditLogService.WriteChangeAsync(
                "ollama_runtime_update",
                null,
                [
                    new AuditChange("Enabled", before.Enabled.ToString(), settings.Enabled.ToString()),
                new AuditChange("BaseUrl", before.BaseUrl, settings.BaseUrl),
                new AuditChange("Model", before.Model, settings.Model),
                new AuditChange("TimeoutSeconds", before.TimeoutSeconds.ToString(CultureInfo.InvariantCulture), settings.TimeoutSeconds.ToString(CultureInfo.InvariantCulture)),
                new AuditChange("AutoAnalyzeEnabled", before.AutoAnalyzeEnabled.ToString(), settings.AutoAnalyzeEnabled.ToString()),
                new AuditChange("AutoAnalyzeStatus5xxRatio", before.AutoAnalyzeStatus5xxRatio.ToString(CultureInfo.InvariantCulture), settings.AutoAnalyzeStatus5xxRatio.ToString(CultureInfo.InvariantCulture)),
                new AuditChange("AnalysisOutputFolder", before.AnalysisOutputFolder, settings.AnalysisOutputFolder)
                ],
                true,
                "Ollama runtime settings updated",
                context.RequestAborted);
            return Results.Ok();
        }).WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.SettingsMaxBytes));

        app.MapGet("/api/runtime/log-export", (RuntimeSettingsRepository repo, IConfiguration config) =>
        {
            var baseSettings = config.GetSection("Monitoring:LogExport").Get<LogExportRuntimeSettings>() ?? new LogExportRuntimeSettings();
            return Results.Ok(repo.LoadLogExport(baseSettings));
        });

        app.MapPost("/api/runtime/log-export", async (HttpRequest request, HttpContext context, RuntimeSettingsRepository repo, AuditLogService auditLogService) =>
        {
            var settings = await request.ReadJsonOrNullAsync<LogExportRuntimeSettings>();
            if (settings is null)
            {
                return Results.BadRequest("Invalid settings");
            }

            var validationError = LogExportRuntimeSettingsValidation.Validate(settings);
            if (validationError is not null)
            {
                return Results.BadRequest(validationError);
            }

            var baseSettings = context.RequestServices.GetRequiredService<IConfiguration>().GetSection("Monitoring:LogExport").Get<LogExportRuntimeSettings>() ?? new LogExportRuntimeSettings();
            var before = repo.LoadLogExport(baseSettings);
            repo.SaveLogExport(settings);
            await auditLogService.WriteChangeAsync(
                "log_export_runtime_update",
                null,
                [
                    new AuditChange("Enabled", before.Enabled.ToString(), settings.Enabled.ToString()),
                new AuditChange("LogFolder", before.LogFolder, settings.LogFolder),
                new AuditChange("OutputFolder", before.OutputFolder, settings.OutputFolder),
                new AuditChange("RunHour", before.RunHour.ToString(CultureInfo.InvariantCulture), settings.RunHour.ToString(CultureInfo.InvariantCulture)),
                new AuditChange("RunMinute", before.RunMinute.ToString(CultureInfo.InvariantCulture), settings.RunMinute.ToString(CultureInfo.InvariantCulture)),
                new AuditChange("TargetDateOffsetDays", before.TargetDateOffsetDays.ToString(CultureInfo.InvariantCulture), settings.TargetDateOffsetDays.ToString(CultureInfo.InvariantCulture))
                ],
                true,
                "Log export runtime settings updated",
                context.RequestAborted);
            return Results.Ok();
        }).WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.SettingsMaxBytes));

        app.MapGet("/api/runtime/log-import", (RuntimeSettingsRepository repo, IConfiguration config) =>
        {
            var baseSettings = config.GetSection("Monitoring:LogImport").Get<LogImportRuntimeSettings>() ?? new LogImportRuntimeSettings();
            return Results.Ok(repo.LoadLogImport(baseSettings));
        });

        app.MapPost("/api/runtime/log-import", async (HttpRequest request, HttpContext context, RuntimeSettingsRepository repo, AuditLogService auditLogService) =>
        {
            var settings = await request.ReadJsonOrNullAsync<LogImportRuntimeSettings>();
            if (settings is null)
            {
                return Results.BadRequest("Invalid settings");
            }

            var validationError = LogImportRuntimeSettingsValidation.Validate(settings);
            if (validationError is not null)
            {
                return Results.BadRequest(validationError);
            }

            var baseSettings = context.RequestServices.GetRequiredService<IConfiguration>().GetSection("Monitoring:LogImport").Get<LogImportRuntimeSettings>() ?? new LogImportRuntimeSettings();
            var before = repo.LoadLogImport(baseSettings);
            repo.SaveLogImport(settings);
            await auditLogService.WriteChangeAsync(
                "log_import_runtime_update",
                null,
                [
                    new AuditChange("Enabled", before.Enabled.ToString(), settings.Enabled.ToString()),
                new AuditChange("LogFolder", before.LogFolder, settings.LogFolder),
                new AuditChange("RunHour", before.RunHour.ToString(CultureInfo.InvariantCulture), settings.RunHour.ToString(CultureInfo.InvariantCulture)),
                new AuditChange("RunMinute", before.RunMinute.ToString(CultureInfo.InvariantCulture), settings.RunMinute.ToString(CultureInfo.InvariantCulture)),
                new AuditChange("TargetDateOffsetDays", before.TargetDateOffsetDays.ToString(CultureInfo.InvariantCulture), settings.TargetDateOffsetDays.ToString(CultureInfo.InvariantCulture)),
                new AuditChange("StateFilePath", before.StateFilePath, settings.StateFilePath),
                new AuditChange("ServerName", before.ServerName, settings.ServerName)
                ],
                true,
                "Log import runtime settings updated",
                context.RequestAborted);
            return Results.Ok();
        }).WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.SettingsMaxBytes));

        app.MapGet("/api/runtime/log-analysis-rules", (RuntimeSettingsRepository repo) =>
        {
            return Results.Ok(repo.LoadLogAnalysis(new LogAnalysisRuntimeSettings()));
        });

        app.MapPost("/api/runtime/log-analysis-rules", async (HttpRequest request, HttpContext context, RuntimeSettingsRepository repo, AuditLogService auditLogService) =>
        {
            var settings = await request.ReadJsonOrNullAsync<LogAnalysisRuntimeSettings>();
            if (settings is null)
            {
                return Results.BadRequest("Invalid settings");
            }

            var validationError = LogAnalysisSettingsLimits.GetValidationError(settings);
            if (validationError is not null)
            {
                return Results.BadRequest(validationError);
            }

            var before = repo.LoadLogAnalysis(new LogAnalysisRuntimeSettings());
            repo.SaveLogAnalysis(settings);
            await auditLogService.WriteChangeAsync(
                "log_analysis_runtime_update",
                null,
                [
                    new AuditChange("ExcludedIpPatterns", string.Join(", ", before.ExcludedIpPatterns), string.Join(", ", settings.ExcludedIpPatterns)),
                new AuditChange("PriorityUrlTokens", string.Join(", ", before.PriorityUrlTokens), string.Join(", ", settings.PriorityUrlTokens)),
                new AuditChange("AdminProbeTokens", string.Join(", ", before.AdminProbeTokens), string.Join(", ", settings.AdminProbeTokens)),
                new AuditChange("BackupProbeTokens", string.Join(", ", before.BackupProbeTokens), string.Join(", ", settings.BackupProbeTokens)),
                new AuditChange("ConfigProbeTokens", string.Join(", ", before.ConfigProbeTokens), string.Join(", ", settings.ConfigProbeTokens)),
                new AuditChange("ScriptProbeTokens", string.Join(", ", before.ScriptProbeTokens), string.Join(", ", settings.ScriptProbeTokens))
                ],
                true,
                "Log analysis rule settings updated",
                context.RequestAborted);
            return Results.Ok();
        }).WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.SettingsMaxBytes));

        app.MapGet("/api/security/settings", (SecuritySettingsRepository repo, IConfiguration config) =>
        {
            var baseSettings = config.GetSection("Monitoring:Security").Get<SecuritySettings>() ?? new SecuritySettings();
            return Results.Ok(repo.Load(baseSettings));
        });

        app.MapPost("/api/security/settings", async (HttpRequest request, HttpContext context, SecuritySettingsRepository repo, AuditLogService auditLogService) =>
        {
            var settings = await request.ReadJsonOrNullAsync<SecuritySettings>();
            if (settings is null)
            {
                return Results.BadRequest("Invalid settings");
            }

            var baseSettings = context.RequestServices.GetRequiredService<IConfiguration>().GetSection("Monitoring:Security").Get<SecuritySettings>() ?? new SecuritySettings();
            var before = repo.Load(baseSettings);
            repo.Save(settings);
            await auditLogService.WriteChangeAsync(
                "security_settings_update",
                null,
                [
                    new AuditChange("TwoFactorEnabled", before.TwoFactorEnabled.ToString(), settings.TwoFactorEnabled.ToString())
                ],
                true,
                "Security settings updated",
                context.RequestAborted);
            return Results.Ok();
        }).WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.SettingsMaxBytes));

        return app;
    }
}
