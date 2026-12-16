using System.Text.Json;
using Microsoft.JSInterop;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Layout;

public partial class SettingsPanel
{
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
