namespace Monitoring.Blazor.Services;

public sealed class SettingsBackupService(
    AlertSettingsRepository alertSettingsRepository,
    EmailSettingsRepository emailSettingsRepository,
    NotificationSettingsRepository notificationSettingsRepository,
    RuntimeSettingsRepository runtimeSettingsRepository,
    SecuritySettingsRepository securitySettingsRepository,
    SqlTargetSettingsRepository sqlTargetSettingsRepository,
    ServerCatalogRepository serverCatalogRepository,
    IConfiguration configuration)
{
    public SettingsBackupPayload CreateBackup()
    {
        var alerts = alertSettingsRepository.Load(configuration.GetSection("Monitoring:Alerts").Get<AlertSettings>() ?? new AlertSettings());
        var email = emailSettingsRepository.Load(configuration.GetSection("Monitoring:Email").Get<EmailSettings>() ?? new EmailSettings());
        var notifications = notificationSettingsRepository.Load(configuration.GetSection("Monitoring:Notifications").Get<NotificationSettings>() ?? new NotificationSettings());
        var logAnalysis = runtimeSettingsRepository.LoadLogAnalysis(new LogAnalysisRuntimeSettings());
        var security = securitySettingsRepository.Load(configuration.GetSection("Monitoring:Security").Get<SecuritySettings>() ?? new SecuritySettings());
        var sqlTargets = sqlTargetSettingsRepository.LoadAll();
        var serverCatalog = serverCatalogRepository.LoadAll();

        return SettingsBackupSecretPolicy.RedactSecrets(new SettingsBackupPayload
        {
            Alerts = alerts,
            Email = email,
            LogAnalysis = logAnalysis,
            Notifications = notifications,
            Security = security,
            SqlTargets = sqlTargets,
            ServerCatalog = serverCatalog
        });
    }

    public void Restore(SettingsBackupPayload payload)
    {
        var currentEmail = emailSettingsRepository.Load(configuration.GetSection("Monitoring:Email").Get<EmailSettings>() ?? new EmailSettings());
        var currentNotifications = notificationSettingsRepository.Load(configuration.GetSection("Monitoring:Notifications").Get<NotificationSettings>() ?? new NotificationSettings());
        var currentSqlTargets = sqlTargetSettingsRepository.LoadAll();

        alertSettingsRepository.Save(payload.Alerts ?? new AlertSettings());
        emailSettingsRepository.Save(SettingsBackupSecretPolicy.PreserveLocalSecrets(payload.Email ?? new EmailSettings(), currentEmail));
        notificationSettingsRepository.Save(SettingsBackupSecretPolicy.PreserveLocalSecrets(payload.Notifications ?? new NotificationSettings(), currentNotifications));
        runtimeSettingsRepository.SaveLogAnalysis(payload.LogAnalysis ?? new LogAnalysisRuntimeSettings());
        securitySettingsRepository.Save(payload.Security ?? new SecuritySettings());

        sqlTargetSettingsRepository.ReplaceAll(SettingsBackupSecretPolicy.PreserveLocalSecrets(
            payload.SqlTargets ?? new Dictionary<string, SqlTargetSettings>(StringComparer.OrdinalIgnoreCase),
            currentSqlTargets));

        var currentServers = serverCatalogRepository.LoadAll();
        foreach (var key in currentServers.Keys.ToList())
        {
            serverCatalogRepository.Remove(key);
        }

        foreach (var entry in payload.ServerCatalog ?? new Dictionary<string, ServerMetadata>(StringComparer.OrdinalIgnoreCase))
        {
            serverCatalogRepository.Save(entry.Key, entry.Value ?? new ServerMetadata());
        }
    }
}
