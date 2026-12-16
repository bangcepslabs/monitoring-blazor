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
        if (!SettingsBackupPayloadValidator.HasAllSections(payload))
        {
            throw new ArgumentException("The backup payload is missing one or more required sections.", nameof(payload));
        }

        var logAnalysisValidationError = LogAnalysisSettingsLimits.GetValidationError(payload.LogAnalysis);
        if (logAnalysisValidationError is not null)
        {
            throw new ArgumentException(logAnalysisValidationError, nameof(payload));
        }

        var currentEmail = emailSettingsRepository.Load(configuration.GetSection("Monitoring:Email").Get<EmailSettings>() ?? new EmailSettings());
        var currentNotifications = notificationSettingsRepository.Load(configuration.GetSection("Monitoring:Notifications").Get<NotificationSettings>() ?? new NotificationSettings());
        var currentSqlTargets = sqlTargetSettingsRepository.LoadAll();

        alertSettingsRepository.Save(payload.Alerts);
        emailSettingsRepository.Save(SettingsBackupSecretPolicy.PreserveLocalSecrets(payload.Email, currentEmail));
        notificationSettingsRepository.Save(SettingsBackupSecretPolicy.PreserveLocalSecrets(payload.Notifications, currentNotifications));
        runtimeSettingsRepository.SaveLogAnalysis(payload.LogAnalysis);
        securitySettingsRepository.Save(payload.Security);

        sqlTargetSettingsRepository.ReplaceAll(SettingsBackupSecretPolicy.PreserveLocalSecrets(
            payload.SqlTargets,
            currentSqlTargets));

        serverCatalogRepository.ReplaceAll(payload.ServerCatalog);
    }
}
