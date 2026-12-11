namespace Monitoring.Blazor.Services;

internal sealed class LogAnalysisDetectionRules
{
    private static readonly string[] DefaultAnalysisExcludedIpPatterns = ["121.131.195.*"];

    private static readonly string[] DefaultAdminProbeTokens =
    [
        "/wp-admin", "/wp-login", "/administrator", "/adminer", "/phpmyadmin", "/manager/html",
        "/console", "/actuator", "/jmx-console", "/solr", "/jenkins", "/cgi-bin/"
    ];

    private static readonly string[] DefaultBackupProbeTokens =
    [
        "backup", "zip", "bak", "old", ".bak", ".zip", ".old", ".backup", ".7z", ".tar", ".gz", ".tgz", ".rar", ".jar", ".war", ".ear", "dump", "db_backup"
    ];

    private static readonly string[] DefaultConfigProbeTokens =
    [
        "web.config", "appsettings.json", ".env", "config.json", "settings.json", "connectionstrings", "secrets",
        "application.properties", "bootstrap.yml", "bootstrap.yaml", "application.yml", "application.yaml",
        "config.php", "settings.php", ".npmrc", ".git/config", "id_rsa", "known_hosts", "credentials.json"
    ];

    private static readonly string[] DefaultScriptProbeTokens =
    [
        "cmd=", "command=", "powershell", "cmd.exe", "/bin/sh", "/bin/bash", "../", "%2e%2e",
        "eval(", "base64_decode", "system(", "exec(", "passthru(", "union select", "xp_cmdshell", "jndi:"
    ];

    private static readonly string[] DefaultPriorityUrlTokens =
    [
        "board", "search", "view", "download", "inform.aspx", "list.aspx", "bbs", "article", "notice", "read"
    ];

    private readonly IReadOnlyList<string> _excludedIpPrefixes;

    internal IReadOnlyList<string> AnalysisExcludedIpPatterns { get; }
    internal IReadOnlyList<string> AdminProbeTokens { get; }
    internal IReadOnlyList<string> BackupProbeTokens { get; }
    internal IReadOnlyList<string> ConfigProbeTokens { get; }
    internal IReadOnlyList<string> ScriptProbeTokens { get; }
    internal IReadOnlyList<string> PriorityUrlTokens { get; }

    internal LogAnalysisDetectionRules(LogAnalysisRuntimeSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        AnalysisExcludedIpPatterns = MergeTokens(DefaultAnalysisExcludedIpPatterns, settings.ExcludedIpPatterns, treatAsPatterns: true);
        _excludedIpPrefixes = AnalysisExcludedIpPatterns
            .Select(ToPrefixFromPattern)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        PriorityUrlTokens = MergeTokens(DefaultPriorityUrlTokens, settings.PriorityUrlTokens);
        AdminProbeTokens = MergeTokens(DefaultAdminProbeTokens, settings.AdminProbeTokens);
        BackupProbeTokens = MergeTokens(DefaultBackupProbeTokens, settings.BackupProbeTokens);
        ConfigProbeTokens = MergeTokens(DefaultConfigProbeTokens, settings.ConfigProbeTokens);
        ScriptProbeTokens = MergeTokens(DefaultScriptProbeTokens, settings.ScriptProbeTokens);
    }

    internal bool IsExcludedAnalysisIp(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip))
        {
            return false;
        }

        var value = ip.Trim();
        return _excludedIpPrefixes.Any(prefix => value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    private static List<string> MergeTokens(IEnumerable<string> defaults, IEnumerable<string>? custom, bool treatAsPatterns = false)
    {
        var values = defaults
            .Concat(custom ?? [])
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return treatAsPatterns ? values.OrderBy(value => value, StringComparer.OrdinalIgnoreCase).ToList() : values;
    }

    private static string ToPrefixFromPattern(string pattern)
    {
        var trimmed = pattern.Trim();
        return trimmed.EndsWith(".*", StringComparison.Ordinal) ? trimmed[..^1] : trimmed;
    }
}
