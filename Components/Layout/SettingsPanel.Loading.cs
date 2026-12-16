using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Layout;

public partial class SettingsPanel
{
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
}
