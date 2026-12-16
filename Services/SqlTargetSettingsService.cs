namespace Monitoring.Blazor.Services;

public sealed class SqlTargetSettingsService(
    IConfiguration configuration,
    SqlTargetSettingsRepository sqlTargetSettingsRepository,
    AuditLogService auditLogService)
{
    public string? ResolveConnectionString(string hostname)
    {
        var settings = sqlTargetSettingsRepository.Get(hostname, GetFallbackSettings(hostname));
        var connectionString = settings.BuildConnectionString();
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            return connectionString;
        }

        var section = configuration.GetSection("Monitoring:SqlTargets");
        if (section.Exists())
        {
            var byHost = section[hostname];
            if (!string.IsNullOrWhiteSpace(byHost))
            {
                return byHost;
            }

            var lower = hostname.ToLowerInvariant();
            foreach (var child in section.GetChildren())
            {
                if (string.Equals(child.Key, lower, StringComparison.OrdinalIgnoreCase))
                {
                    return child.Value;
                }
            }
        }

        return configuration.GetConnectionString("MonitoringDb");
    }

    public SqlTargetSettings GetSettings(string hostname)
    {
        return sqlTargetSettingsRepository.Get(hostname, GetFallbackSettings(hostname));
    }

    public IReadOnlyDictionary<string, SqlTargetSummary> GetSummaries(IEnumerable<string> hostnames)
    {
        ArgumentNullException.ThrowIfNull(hostnames);

        var savedSettings = sqlTargetSettingsRepository.LoadAll();
        var summaries = new Dictionary<string, SqlTargetSummary>(StringComparer.OrdinalIgnoreCase);
        foreach (var hostname in hostnames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var settings = savedSettings.TryGetValue(hostname, out var saved) && saved is not null
                ? saved
                : GetFallbackSettings(hostname);
            if (!string.IsNullOrWhiteSpace(settings.Server))
            {
                summaries[hostname] = new SqlTargetSummary(settings.Server, settings.Database);
            }
        }

        return summaries;
    }

    public async Task SaveAsync(string hostname, SqlTargetSettings settings)
    {
        var before = sqlTargetSettingsRepository.LoadAll().TryGetValue(hostname, out var existing) ? existing : null;
        sqlTargetSettingsRepository.Save(hostname, settings);
        await auditLogService.WriteChangeAsync(
            "sql_target_update",
            hostname,
            [
                new AuditChange("Server", before?.Server, settings.Server),
                new AuditChange("Port", before?.Port.ToString(), settings.Port.ToString()),
                new AuditChange("Database", before?.Database, settings.Database),
                new AuditChange("Username", before?.Username, settings.Username),
                new AuditChange("IntegratedSecurity", before?.IntegratedSecurity.ToString(), settings.IntegratedSecurity.ToString()),
                new AuditChange("Encrypt", before?.Encrypt.ToString(), settings.Encrypt.ToString()),
                new AuditChange("TrustServerCertificate", before?.TrustServerCertificate.ToString(), settings.TrustServerCertificate.ToString())
            ],
            true,
            "SQL access settings updated",
            CancellationToken.None);
    }

    public async Task RemoveAsync(string hostname)
    {
        var before = sqlTargetSettingsRepository.LoadAll().TryGetValue(hostname, out var existing) ? existing : null;
        sqlTargetSettingsRepository.Remove(hostname);
        await auditLogService.WriteChangeAsync(
            "sql_target_remove",
            hostname,
            [
                new AuditChange("Server", before?.Server, null),
                new AuditChange("Database", before?.Database, null),
                new AuditChange("Username", before?.Username, null)
            ],
            true,
            "SQL access settings removed",
            CancellationToken.None);
    }

    private SqlTargetSettings GetFallbackSettings(string hostname)
    {
        var section = configuration.GetSection("Monitoring:SqlTargets");
        var byHost = section[hostname];
        if (!string.IsNullOrWhiteSpace(byHost))
        {
            return SqlTargetSettings.FromConnectionString(byHost);
        }

        var lower = hostname.ToLowerInvariant();
        foreach (var child in section.GetChildren())
        {
            if (string.Equals(child.Key, lower, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(child.Value))
            {
                return SqlTargetSettings.FromConnectionString(child.Value);
            }
        }

        var monitoringDb = configuration.GetConnectionString("MonitoringDb");
        return string.IsNullOrWhiteSpace(monitoringDb)
            ? new SqlTargetSettings()
            : SqlTargetSettings.FromConnectionString(monitoringDb);
    }
}
