namespace Monitoring.Blazor.Services;

public enum PageOperation
{
    DashboardDataLoad,
    IpLookup,
    JavaLogRead
}

public static class PageOperationFeedback
{
    public static string For(PageOperation operation, LanguageState language)
    {
        return operation switch
        {
            PageOperation.DashboardDataLoad => language.T(
                "대시보드 데이터를 불러오지 못했습니다. 새로고침 후 다시 시도하세요.",
                "Dashboard data could not be loaded. Refresh the page and try again."),
            PageOperation.IpLookup => language.T(
                "IP 정보를 조회하지 못했습니다. 잠시 후 다시 시도하세요.",
                "IP information could not be retrieved. Please try again shortly."),
            PageOperation.JavaLogRead => language.T(
                "Java 로그를 읽지 못했습니다. 파일 크기와 형식을 확인한 뒤 다시 시도하세요.",
                "The Java logs could not be read. Check the file size and format, then try again."),
            _ => language.T("요청을 처리하지 못했습니다. 잠시 후 다시 시도하세요.", "The request could not be completed. Please try again.")
        };
    }
}
