namespace Monitoring.Blazor.Services;

public enum SettingsPanelOperation
{
    OllamaConnection,
    LoadSettings,
    SaveSettings,
    CreateBackup,
    LoadReport,
    LogExport,
    RestoreBackup,
    ReadBackupFile
}

public static class SettingsPanelFeedback
{
    public static string Failure(SettingsPanelOperation operation, LanguageState language) => operation switch
    {
        SettingsPanelOperation.OllamaConnection => language.T("Ollama 연결 상태를 확인하지 못했습니다. 설정과 서버 로그를 확인하세요.", "Could not check Ollama connectivity. Review the settings and server logs."),
        SettingsPanelOperation.LoadSettings => language.T("설정을 불러오지 못했습니다. 새로고침 후 다시 시도하세요.", "Settings could not be loaded. Refresh and try again."),
        SettingsPanelOperation.SaveSettings => language.T("설정을 저장하지 못했습니다. 입력 값을 확인하고 다시 시도하세요.", "Settings could not be saved. Check the input and try again."),
        SettingsPanelOperation.CreateBackup => language.T("설정 백업을 생성하지 못했습니다. 다시 시도하세요.", "The settings backup could not be created. Try again."),
        SettingsPanelOperation.LoadReport => language.T("분석 보고서를 불러오지 못했습니다. 다시 시도하세요.", "The analysis report could not be loaded. Try again."),
        SettingsPanelOperation.LogExport => language.T("로그 내보내기를 실행하지 못했습니다. 설정과 서버 상태를 확인하세요.", "Log export could not be started. Check the settings and server status."),
        SettingsPanelOperation.RestoreBackup => language.T("백업을 복원하지 못했습니다. JSON 형식과 버전을 확인하세요.", "The backup could not be restored. Check its JSON format and version."),
        SettingsPanelOperation.ReadBackupFile => language.T("백업 파일을 읽지 못했습니다. 파일 크기와 형식을 확인하세요.", "The backup file could not be read. Check its size and format."),
        _ => language.T("요청을 처리하지 못했습니다. 잠시 후 다시 시도하세요.", "The request could not be completed. Try again shortly.")
    };

    public static string InvalidBackupJson(LanguageState language) =>
        language.T("올바른 백업 JSON이 아닙니다.", "The backup is not valid JSON.");
}
