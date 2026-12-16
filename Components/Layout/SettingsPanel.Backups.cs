using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Layout;

public partial class SettingsPanel
{
    private async Task CreateBackupAsync()
    {
        try
        {
            var backup = await ReadJsonAsync<JsonElement>("api/settings/backup");
            _backupJson = backup.GetRawText();
            SetStatusMessage(Language.T("백업 JSON을 생성했습니다.", "Backup JSON generated."));
        }
        catch (Exception ex)
        {
            SetStatusFailure(ex, SettingsPanelOperation.CreateBackup);
        }

        await InvokeAsync(StateHasChanged);
    }

    private async Task DownloadBackupAsync()
    {
        if (string.IsNullOrWhiteSpace(_backupJson))
        {
            SetStatusMessage(Language.T("백업 JSON을 먼저 생성하거나 파일을 선택하세요.", "Generate backup JSON or choose a file first."));
            await InvokeAsync(StateHasChanged);
            return;
        }

        var fileName = $"settings-backup-{DateTime.Now:yyyyMMdd-HHmmss}.json";
        await JS.InvokeVoidAsync("monitorSettings.downloadText", fileName, _backupJson, "application/json");
        SetStatusMessage(Language.T($"다운로드를 시작했습니다: {fileName}", $"Download started: {fileName}."));
        await InvokeAsync(StateHasChanged);
    }

    private async Task RestoreBackupAsync()
    {
        if (string.IsNullOrWhiteSpace(_backupJson))
        {
            SetStatusMessage(Language.T("백업 JSON을 먼저 생성하거나 파일을 선택하세요.", "Generate backup JSON or choose a file first."));
            await InvokeAsync(StateHasChanged);
            return;
        }

        if (Encoding.UTF8.GetByteCount(_backupJson) > ApiRequestBodyLimits.DefaultMaxBytes)
        {
            SetStatusMessage(
                Language.T("백업 JSON은 UTF-8 기준 16MiB 이하여야 합니다.", "Backup JSON must be 16 MiB or smaller in UTF-8."),
                isError: true);
            await InvokeAsync(StateHasChanged);
            return;
        }

        try
        {
            SettingsBackupPayload? payload;
            try
            {
                payload = JsonSerializer.Deserialize<SettingsBackupPayload>(
                    _backupJson,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web));
            }
            catch (JsonException)
            {
                SetStatusMessage(SettingsPanelFeedback.InvalidBackupJson(Language), isError: true);
                await InvokeAsync(StateHasChanged);
                return;
            }

            if (payload is null)
            {
                SetStatusMessage(SettingsPanelFeedback.InvalidBackupJson(Language), isError: true);
                await InvokeAsync(StateHasChanged);
                return;
            }

            await SaveJsonAsync("api/settings/restore", payload);
            await LoadAsync();
            SetStatusMessage(Language.T("백업을 복원했습니다.", "Backup restored."));
        }
        catch (Exception ex)
        {
            SetStatusFailure(ex, SettingsPanelOperation.RestoreBackup);
        }

        await InvokeAsync(StateHasChanged);
    }

    private async Task LoadBackupFileAsync(InputFileChangeEventArgs args)
    {
        try
        {
            var file = args.File;
            if (file is null)
            {
                return;
            }

            await using var stream = file.OpenReadStream(maxAllowedSize: ApiRequestBodyLimits.DefaultMaxBytes);
            using var reader = new StreamReader(stream);
            _backupJson = await reader.ReadToEndAsync();
            SetStatusMessage(Language.T($"백업 파일을 불러왔습니다: {file.Name}", $"Loaded backup file: {file.Name}."));
        }
        catch (Exception ex)
        {
            SetStatusFailure(ex, SettingsPanelOperation.ReadBackupFile);
        }

        await InvokeAsync(StateHasChanged);
    }

    private Task ClearBackupAsync()
    {
        _backupJson = string.Empty;
        SetStatusMessage(Language.T("백업 JSON 입력을 비웠습니다.", "Backup JSON cleared."));
        return InvokeAsync(StateHasChanged);
    }
}
