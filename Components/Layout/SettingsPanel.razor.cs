using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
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
    private string _iisReportSummary = string.Empty;
    private string _iisReportRawJson = string.Empty;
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

    private async Task CheckOllamaConnectionAsync()
    {
        if (IsCheckingOllama) return;
        IsCheckingOllama = true;
        OllamaConnectionMessage = null;
        try
        {
            var status = await ReadJsonAsync<OllamaClient.ConnectionStatus>("api/runtime/ollama/status");
            OllamaConnectionSucceeded = status is { Enabled: true, Reachable: true, ModelAvailable: true };
            OllamaConnectionMessage = status is null
                ? Language.T("Ollama 상태 응답을 받지 못했습니다.", "No Ollama status response was received.")
                : GetOllamaStatusMessage(status);
        }
        catch (Exception ex)
        {
            OllamaConnectionSucceeded = false;
            OllamaConnectionMessage = FailureMessage(ex, SettingsPanelOperation.OllamaConnection);
        }
        finally
        {
            IsCheckingOllama = false;
        }

        await InvokeAsync(StateHasChanged);
        try
        {
            await JS.InvokeVoidAsync("monitorSettings.showToast", OllamaConnectionMessage, OllamaConnectionSucceeded ? "success" : "danger");
        }
        catch (JSException)
        {
            // The inline result remains visible if browser notifications are unavailable.
        }
    }

    private string GetOllamaStatusMessage(OllamaClient.ConnectionStatus status)
    {
        if (!status.Enabled)
        {
            return Language.T("앱 설정에서 Ollama가 비활성화되어 있습니다. AI 분석 설정을 켜고 저장한 뒤 다시 확인하세요.", "Ollama is disabled in the app settings. Enable AI analysis, save, and check again.");
        }

        if (!status.Reachable)
        {
            return Language.T("Ollama 서버에 연결하지 못했습니다. 설정된 주소와 서버 실행 상태를 확인하세요.", "Could not reach Ollama. Check the configured URL and make sure the server is running.");
        }

        if (!status.ModelAvailable)
        {
            return Language.T($"Ollama에는 연결됐지만 '{status.Model}' 모델이 설치되어 있지 않습니다.", $"Ollama is reachable, but model '{status.Model}' is not installed.");
        }

        return Language.T($"Ollama 연결과 '{status.Model}' 모델을 확인했습니다.", $"Ollama is reachable and model '{status.Model}' is available.");
    }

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

    public async Task OpenAsync()
    {
        NavigationManager.NavigateTo("/settings");
    }

    public Task CloseAsync()
    {
        NavigationManager.NavigateTo("/");
        return Task.CompletedTask;
    }

    private async Task ReloadAsync()
    {
        if (IsLoadingSettings || IsSaving)
        {
            return;
        }

        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (IsLoadingSettings)
        {
            return;
        }

        IsLoadingSettings = true;
        SettingsLoaded = false;
        try
        {
            SetStatusMessage(null);
            var settingsTask = ReadJsonAsync<AlertSettings>("api/alerts/settings");
            var securitySettingsTask = ReadJsonAsync<SecuritySettings>("api/security/settings");
            var ollamaSettingsTask = ReadJsonAsync<OllamaRuntimeSettings>("api/runtime/ollama");
            var logExportSettingsTask = ReadJsonAsync<LogExportRuntimeSettings>("api/runtime/log-export");
            var logImportSettingsTask = ReadJsonAsync<LogImportRuntimeSettings>("api/runtime/log-import");
            var logAnalysisSettingsTask = ReadJsonAsync<LogAnalysisRuntimeSettings>("api/runtime/log-analysis-rules");
            var emailSettingsTask = ReadJsonAsync<EmailSettings>("api/email/settings");
            var notificationSettingsTask = ReadJsonAsync<NotificationSettings>("api/notification/settings");

            await Task.WhenAll(
                settingsTask,
                securitySettingsTask,
                ollamaSettingsTask,
                logExportSettingsTask,
                logImportSettingsTask,
                logAnalysisSettingsTask,
                emailSettingsTask,
                notificationSettingsTask);

            AlertSettings = await settingsTask ?? AlertSettings;
            SecuritySettings = await securitySettingsTask ?? SecuritySettings;
            OllamaSettings = await ollamaSettingsTask ?? OllamaSettings;
            LogExportSettings = await logExportSettingsTask ?? LogExportSettings;
            LogImportSettings = await logImportSettingsTask ?? LogImportSettings;
            LogAnalysisSettings = await logAnalysisSettingsTask ?? LogAnalysisSettings;
            EmailSettings = await emailSettingsTask ?? EmailSettings;
            NotificationSettings = await notificationSettingsTask ?? NotificationSettings;
            SettingsLoaded = true;
        }
        catch (Exception ex)
        {
            SetStatusFailure(ex, SettingsPanelOperation.LoadSettings);
        }
        finally
        {
            IsLoadingSettings = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task SaveAsync()
    {
        if (IsSaving || !SettingsLoaded)
        {
            return;
        }

        if (OllamaRuntimeSettingsValidation.Validate(OllamaSettings) is not null)
        {
            SetStatusMessage(
                Language.T("Ollama URL, 모델, 제한 시간, 자동 분석 임계값 또는 저장 폴더 설정을 확인해 주세요.", "Check the Ollama URL, model, timeout, auto-analysis threshold, and output folder settings."),
                isError: true);
            return;
        }

        if (LogExportRuntimeSettingsValidation.Validate(LogExportSettings) is not null ||
            LogImportRuntimeSettingsValidation.Validate(LogImportSettings) is not null)
        {
            SetStatusMessage(
                Language.T("로그 작업 경로, 예약 시각, 날짜 오프셋 또는 서버 이름 설정을 확인해 주세요.", "Check the log job paths, schedule time, date offset, and server name settings."),
                isError: true);
            return;
        }

        IsSaving = true;
        SetStatusMessage(null);
        try
        {
            var operations = new (string Key, string Label, Func<Task> Save)[]
            {
                ("alerts", Language.T("알림", "Alerts"), () => SaveJsonAsync("api/alerts/settings", AlertSettings)),
                ("security", Language.T("보안", "Security"), () => SaveJsonAsync("api/security/settings", SecuritySettings)),
                ("email", Language.T("이메일", "Email"), () => SaveJsonAsync("api/email/settings", EmailSettings)),
                ("notifications", Language.T("외부 알림", "Notifications"), () => SaveJsonAsync("api/notification/settings", NotificationSettings)),
                ("ollama", "Ollama", () => SaveJsonAsync("api/runtime/ollama", OllamaSettings)),
                ("log-export", Language.T("로그 내보내기", "Log export"), () => SaveJsonAsync("api/runtime/log-export", LogExportSettings)),
                ("log-import", Language.T("로그 가져오기", "Log import"), () => SaveJsonAsync("api/runtime/log-import", LogImportSettings)),
                ("analysis-rules", Language.T("분석 규칙", "Analysis rules"), () => SaveJsonAsync("api/runtime/log-analysis-rules", LogAnalysisSettings))
            };
            var failedSettings = new List<string>();
            foreach (var operation in operations)
            {
                try
                {
                    await operation.Save();
                }
                catch (Exception ex)
                {
                    Logger.LogWarning(
                        "Settings panel save section {Section} failed ({ErrorType}).",
                        operation.Key,
                        ex.GetType().Name);
                    failedSettings.Add(operation.Label);
                }
            }

            var allFailed = failedSettings.Count == operations.Length;
            var statusMessage = failedSettings.Count == 0
                ? Language.T("설정을 저장했습니다.", "Settings saved.")
                : allFailed
                    ? Language.T("설정을 저장하지 못한 항목: ", "Settings could not be saved: ") + string.Join(", ", failedSettings)
                    : Language.T("저장하지 못한 항목: ", "Could not save: ") + string.Join(", ", failedSettings) + Language.T(". 나머지 설정은 저장했습니다.", ". The remaining settings were saved.");
            SetStatusMessage(statusMessage, isError: failedSettings.Count > 0);
            try
            {
                await JS.InvokeVoidAsync("monitorSettings.showToast", StatusMessage, failedSettings.Count == 0 ? "success" : "danger");
            }
            catch (JSException)
            {
                // Keep the inline result when browser notifications are unavailable.
            }
        }
        catch (Exception ex)
        {
            SetStatusFailure(ex, SettingsPanelOperation.SaveSettings);
            await JS.InvokeVoidAsync("monitorSettings.showToast", Language.T("설정 저장에 실패했습니다.", "Settings could not be saved."), "danger");
        }
        finally
        {
            IsSaving = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task SaveJsonAsync<T>(string endpoint, T payload)
    {
        var response = await JS.InvokeAsync<BrowserApiResponse>("monitorSettings.postJson", endpoint, payload);
        if (!response.Ok)
        {
            var detail = string.IsNullOrWhiteSpace(response.Body) ? "no response body" : response.Body.Trim();
            throw new InvalidOperationException($"{endpoint} failed ({response.Status}): {detail}");
        }
    }

    private string FailureMessage(Exception exception, SettingsPanelOperation operation)
    {
        Logger.LogWarning("Settings panel operation {Operation} failed ({ErrorType}).", operation, exception.GetType().Name);
        return SettingsPanelFeedback.Failure(operation, Language);
    }

    private void SetStatusMessage(string? message, bool isError = false)
    {
        StatusMessage = message;
        StatusMessageIsError = isError;
    }

    private void SetStatusFailure(Exception exception, SettingsPanelOperation operation)
    {
        SetStatusMessage(FailureMessage(exception, operation), isError: true);
    }

    private sealed record BrowserApiResponse(bool Ok, int Status, string? Body);

    private async Task<T?> ReadJsonAsync<T>(string endpoint)
    {
        var response = await JS.InvokeAsync<BrowserApiResponse>("monitorSettings.getJson", endpoint);
        if (!response.Ok)
            throw new InvalidOperationException(Language.T($"조회에 실패했습니다. (HTTP {response.Status})", $"Could not load data. (HTTP {response.Status})"));
        return string.IsNullOrWhiteSpace(response.Body) ? default : JsonSerializer.Deserialize<T>(response.Body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    private static bool TryParseTimeOnly(string? value, out TimeOnly time)
    {
        if (TimeOnly.TryParse(value, out time))
        {
            return true;
        }

        time = default;
        return false;
    }

    private static List<string> SplitLines(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return [];
        }

        return value
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
