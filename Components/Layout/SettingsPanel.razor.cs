using Microsoft.AspNetCore.Components;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Layout;

public partial class SettingsPanel
{
    private AlertSettings AlertSettings { get; set; } = new();
    private SecuritySettings SecuritySettings { get; set; } = new();
    private bool IsOpen { get; set; }
    private bool IsSaving { get; set; }
    private bool SettingsLoaded { get; set; }
    private bool IsLoadingSettings { get; set; }
    private bool IsCheckingOllama { get; set; }
    private bool OllamaConnectionSucceeded { get; set; }
    private string? OllamaConnectionMessage { get; set; }
    private string ActiveSettingsTab { get; set; } = "basic";
    private string? StatusMessage { get; set; }
    private bool StatusMessageIsError { get; set; }
    private EmailSettings EmailSettings { get; set; } = new();
    private NotificationSettings NotificationSettings { get; set; } = new();
    private OllamaRuntimeSettings OllamaSettings { get; set; } = new();
    private LogExportRuntimeSettings LogExportSettings { get; set; } = new();
    private LogImportRuntimeSettings LogImportSettings { get; set; } = new();
    private LogAnalysisRuntimeSettings LogAnalysisSettings { get; set; } = new();
    private string _backupJson = string.Empty;
    private OllamaAnalysisEntry? _iisReportEntry;
    private string _iisReportSummary = string.Empty;
    private string? _iisReportRawJson;
    private bool ShowIisReportJson { get; set; }

    private string AlertEnabledChoice
    {
        get => AlertSettings.Enabled ? "Y" : "N";
        set => AlertSettings.Enabled = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string RecoveryEnabledChoice
    {
        get => AlertSettings.RecoveryEnabled ? "Y" : "N";
        set => AlertSettings.RecoveryEnabled = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string AnomalyEnabledChoice
    {
        get => AlertSettings.AnomalyEnabled ? "Y" : "N";
        set => AlertSettings.AnomalyEnabled = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string MaintenanceWindowEnabledChoice
    {
        get => AlertSettings.MaintenanceWindowEnabled ? "Y" : "N";
        set => AlertSettings.MaintenanceWindowEnabled = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string TwoFactorEnabledChoice
    {
        get => SecuritySettings.TwoFactorEnabled ? "Y" : "N";
        set => SecuritySettings.TwoFactorEnabled = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string OllamaEnabledChoice
    {
        get => OllamaSettings.Enabled ? "Y" : "N";
        set => OllamaSettings.Enabled = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string OllamaAutoAnalyzeChoice
    {
        get => OllamaSettings.AutoAnalyzeEnabled ? "Y" : "N";
        set => OllamaSettings.AutoAnalyzeEnabled = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string LogExportEnabledChoice
    {
        get => LogExportSettings.Enabled ? "Y" : "N";
        set => LogExportSettings.Enabled = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string LogImportEnabledChoice
    {
        get => LogImportSettings.Enabled ? "Y" : "N";
        set => LogImportSettings.Enabled = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string EmailEnabledChoice
    {
        get => EmailSettings.Enabled ? "Y" : "N";
        set => EmailSettings.Enabled = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string EmailVerificationChoice
    {
        get => EmailSettings.VerificationEnabled ? "Y" : "N";
        set => EmailSettings.VerificationEnabled = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string EmailPasswordResetChoice
    {
        get => EmailSettings.PasswordResetEnabled ? "Y" : "N";
        set => EmailSettings.PasswordResetEnabled = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string EmailSslChoice
    {
        get => EmailSettings.EnableSsl ? "Y" : "N";
        set => EmailSettings.EnableSsl = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string NotificationsEnabledChoice
    {
        get => NotificationSettings.Enabled ? "Y" : "N";
        set => NotificationSettings.Enabled = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string SlackEnabledChoice
    {
        get => NotificationSettings.SlackEnabled ? "Y" : "N";
        set => NotificationSettings.SlackEnabled = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string TeamsEnabledChoice
    {
        get => NotificationSettings.TeamsEnabled ? "Y" : "N";
        set => NotificationSettings.TeamsEnabled = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string WebhookEnabledChoice
    {
        get => NotificationSettings.WebhookEnabled ? "Y" : "N";
        set => NotificationSettings.WebhookEnabled = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string ExcludedIpPatternsText
    {
        get => string.Join(Environment.NewLine, LogAnalysisSettings.ExcludedIpPatterns);
        set => LogAnalysisSettings.ExcludedIpPatterns = SplitLines(value);
    }

    private string PriorityUrlTokensText
    {
        get => string.Join(Environment.NewLine, LogAnalysisSettings.PriorityUrlTokens);
        set => LogAnalysisSettings.PriorityUrlTokens = SplitLines(value);
    }

    private string AdminProbeTokensText
    {
        get => string.Join(Environment.NewLine, LogAnalysisSettings.AdminProbeTokens);
        set => LogAnalysisSettings.AdminProbeTokens = SplitLines(value);
    }

    private string BackupProbeTokensText
    {
        get => string.Join(Environment.NewLine, LogAnalysisSettings.BackupProbeTokens);
        set => LogAnalysisSettings.BackupProbeTokens = SplitLines(value);
    }

    private string ConfigProbeTokensText
    {
        get => string.Join(Environment.NewLine, LogAnalysisSettings.ConfigProbeTokens);
        set => LogAnalysisSettings.ConfigProbeTokens = SplitLines(value);
    }

    private string ScriptProbeTokensText
    {
        get => string.Join(Environment.NewLine, LogAnalysisSettings.ScriptProbeTokens);
        set => LogAnalysisSettings.ScriptProbeTokens = SplitLines(value);
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender) await LoadAsync();
    }

    private string BasicTabButtonClass => TabButtonClass("basic");
    private string CollectionTabButtonClass => TabButtonClass("collection");
    private string AnalysisTabButtonClass => TabButtonClass("analysis");
    private string IntegrationsTabButtonClass => TabButtonClass("integrations");

    private string TabSummaryTitle => ActiveSettingsTab switch
    {
        "basic" => Language.T("기본 설정", "Basic settings"),
        "collection" => Language.T("IIS 로그 수집·내보내기", "IIS log pipeline"),
        "analysis" => Language.T("AI 분석 및 보고서", "AI analysis and reports"),
        "integrations" => Language.T("백업·이메일·알림 연동", "Backup, email, and notifications"),
        _ => Language.T("설정", "Settings")
    };

    private string TabSummaryText => ActiveSettingsTab switch
    {
        "basic" => Language.T("서버 상태 알림과 계정 보안을 설정합니다.", "Server health alerts and account security."),
        "collection" => Language.T("IIS 로그를 수집하고 내보낼 위치와 실행 시간을 설정합니다.", "Where IIS logs are picked up, exported, and imported."),
        "analysis" => Language.T("Ollama 분석, 탐지 규칙, JSON 보고서 저장 위치를 설정합니다.", "Ollama analysis, detection rules, and where report JSON is stored."),
        "integrations" => Language.T("설정 백업, 이메일 인증·비밀번호 재설정, 외부 알림을 관리합니다.", "Backups, email verification/reset, and outbound notifications."),
        _ => string.Empty
    };

    private string TabSummaryNote => ActiveSettingsTab switch
    {
        "basic" => Language.T("주요 동작을 변경하려면 여기서 시작하세요.", "Start here if you only want to tune the main behavior."),
        "collection" => Language.T("로그가 표시되지 않으면 이 설정을 먼저 확인하세요.", "Check this first if logs are not showing up."),
        "analysis" => Language.T("탐지 조건이나 보고서 저장 방식을 변경할 수 있습니다.", "Tune this when you need custom detection logic or report storage."),
        "integrations" => Language.T("설정 복구와 외부 서비스 연동에 사용합니다.", "Used when you need recovery or external delivery."),
        _ => string.Empty
    };

    private void ShowBasicTab() => ActiveSettingsTab = "basic";
    private void ShowCollectionTab() => ActiveSettingsTab = "collection";
    private void ShowAnalysisTab() => ActiveSettingsTab = "analysis";
    private void ShowIntegrationsTab() => ActiveSettingsTab = "integrations";

    private string TabButtonClass(string tabKey)
        => ActiveSettingsTab == tabKey ? "btn btn-primary btn-sm" : "btn btn-outline-secondary btn-sm";

    private TimeOnly? MaintenanceWindowStartValue
    {
        get => TryParseTimeOnly(AlertSettings.MaintenanceWindowStart, out var value) ? value : null;
        set => AlertSettings.MaintenanceWindowStart = value?.ToString("HH:mm") ?? string.Empty;
    }

    private TimeOnly? MaintenanceWindowEndValue
    {
        get => TryParseTimeOnly(AlertSettings.MaintenanceWindowEnd, out var value) ? value : null;
        set => AlertSettings.MaintenanceWindowEnd = value?.ToString("HH:mm") ?? string.Empty;
    }


}
