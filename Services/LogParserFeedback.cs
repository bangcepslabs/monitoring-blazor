namespace Monitoring.Blazor.Services;

public enum LogParserOperation
{
    ParsePreview,
    SaveAggregates,
    WorkspaceQuery,
    Export,
    AiAnalysis
}

public static class LogParserFeedback
{
    public static string ForFailure(LogParserOperation operation, LanguageState language) => ForOperation(operation, language);

    public static string PreviewFailure(Exception exception, LanguageState language)
    {
        if (exception is TextLineLimitExceededException lineLimitException)
        {
            var limit = lineLimitException.Limit.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
            return language.T(
                $"로그 한 줄이 {limit}자 제한을 초과해 분석할 수 없습니다. 파일 형식을 확인하거나 파일을 나누어 다시 시도하세요.",
                $"A log line exceeds the {limit}-character limit. Check the file format or split the file and try again.");
        }

        if (exception is LogAggregateLimitExceededException limitException)
        {
            var limit = limitException.Limit.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
            return language.T(
                $"날짜와 IP 조합이 {limit}개를 넘었습니다. 파일을 나누어 다시 올려 주세요.",
                $"The batch has more than {limit} date/IP groups. Split the files into smaller uploads and try again.");
        }

        return ForOperation(LogParserOperation.ParsePreview, language);
    }

    public static string AiRequestFailure(int statusCode, LanguageState language) => statusCode switch
    {
        StatusCodes.Status400BadRequest => language.T("AI 분석 요청을 처리하지 못했습니다. 분석 내용을 확인하세요.", "The AI analysis request could not be processed. Check the analysis input."),
        StatusCodes.Status429TooManyRequests => language.T("AI 분석 요청이 많습니다. 잠시 후 다시 시도하세요.", "There are too many AI analysis requests. Try again shortly."),
        StatusCodes.Status503ServiceUnavailable => language.T("AI 분석 서비스를 사용할 수 없습니다. 설정과 연결 상태를 확인하세요.", "The AI analysis service is unavailable. Check its settings and connection."),
        _ => ForOperation(LogParserOperation.AiAnalysis, language)
    };

    public static string ExportResult(string? result, LanguageState language)
    {
        if (string.Equals(result, "Log export is disabled.", StringComparison.Ordinal))
        {
            return language.T("로그 내보내기가 비활성화되어 있습니다.", "Log export is disabled.");
        }

        if (string.Equals(result, "Log export skipped. LogFolder/OutputFolder not configured.", StringComparison.Ordinal))
        {
            return language.T("로그 입력 폴더와 출력 폴더를 설정하세요.", "Configure the log input and output folders.");
        }

        if (result?.StartsWith("Already exported for ", StringComparison.Ordinal) == true)
        {
            return language.T("설정한 대상 날짜는 이미 내보냈습니다.", "The configured target date has already been exported.");
        }

        if (result?.StartsWith("No IIS log files matched filename date for ", StringComparison.Ordinal) == true)
        {
            return language.T("대상 날짜에 해당하는 IIS 로그 파일이 없습니다.", "No IIS log files were found for the target date.");
        }

        if (result?.StartsWith("Exported ", StringComparison.Ordinal) == true)
        {
            return language.T("IIS 로그 내보내기가 완료되었습니다.", "IIS log export completed.");
        }

        return language.T("내보내기 작업을 처리했습니다.", "The export request was processed.");
    }

    private static string ForOperation(LogParserOperation operation, LanguageState language) => operation switch
    {
        LogParserOperation.ParsePreview => language.T("로그 파일을 분석하지 못했습니다. 파일 크기와 형식을 확인한 뒤 다시 시도하세요.", "The log files could not be analyzed. Check their size and format, then try again."),
        LogParserOperation.SaveAggregates => language.T("분석 결과를 저장하지 못했습니다. 데이터베이스 연결을 확인하고 다시 시도하세요.", "The analysis results could not be saved. Check the database connection and try again."),
        LogParserOperation.WorkspaceQuery => language.T("저장된 로그 결과를 불러오지 못했습니다. 새로고침 후 다시 시도하세요.", "The saved log results could not be loaded. Refresh the page and try again."),
        LogParserOperation.Export => language.T("로그 내보내기를 완료하지 못했습니다. 설정을 확인하고 다시 시도하세요.", "Log export could not be completed. Check the settings and try again."),
        LogParserOperation.AiAnalysis => language.T("AI 분석을 완료하지 못했습니다. 분석 서비스 설정과 연결을 확인하세요.", "AI analysis could not be completed. Check the analysis service settings and connection."),
        _ => language.T("요청을 처리하지 못했습니다. 잠시 후 다시 시도하세요.", "The request could not be completed. Please try again shortly.")
    };
}
