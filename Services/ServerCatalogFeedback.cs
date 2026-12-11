namespace Monitoring.Blazor.Services;

public static class ServerCatalogFeedback
{
    public static string SaveFailed(LanguageState language) =>
        language.T("서버 그룹 정보를 저장하지 못했습니다. 다시 시도하세요.", "Server group data could not be saved. Please try again.");
}
