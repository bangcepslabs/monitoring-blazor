namespace Monitoring.Blazor.Services;

/// <summary>Presentation-safe translations for dependency status details.</summary>
public static class DependencyStatusText
{
    public static string Name(string value, LanguageState language) => value switch
    {
        "Database" => language.T("데이터베이스", "Database"),
        "Ollama" => language.T("AI 분석 서버", "Ollama"),
        "Notifications" => language.T("알림 채널", "Notifications"),
        "Paths" => language.T("저장 경로", "Paths"),
        "SQL Targets" => language.T("SQL 연결 대상", "SQL targets"),
        _ => value
    };

    public static string Status(string value, LanguageState language) => value switch
    {
        "Healthy" => language.T("정상", "Healthy"),
        "Unavailable" => language.T("연결 불가", "Unavailable"),
        "Error" => language.T("오류", "Error"),
        "Disabled" => language.T("사용 안 함", "Disabled"),
        "Configured" => language.T("설정 완료", "Configured"),
        "Needs attention" => language.T("확인 필요", "Needs attention"),
        "Ready" => language.T("준비됨", "Ready"),
        "Missing" => language.T("설정 필요", "Missing"),
        _ => value
    };

    public static string Details(DependencyStatusEntry entry, LanguageState language)
    {
        var value = entry.Details;
        if (entry.Name == "Database")
        {
            return value switch
            {
                "Connected to MonitoringDb." => language.T("모니터링 데이터베이스에 연결되었습니다.", value),
                "Cannot connect to MonitoringDb." => language.T("모니터링 데이터베이스에 연결할 수 없습니다.", value),
                _ => language.T("데이터베이스 상태를 확인할 수 없습니다.", "Database status could not be checked.")
            };
        }

        if (entry.Name == "Paths")
        {
            if (value == "Log export is disabled.")
            {
                return language.T("로그 내보내기가 비활성화되어 있습니다.", value);
            }

            return entry.Healthy
                ? language.T("로그와 내보내기 폴더를 사용할 수 있습니다.", "Log and output folders are available.")
                : language.T("로그 또는 내보내기 폴더를 사용할 수 없습니다.", "A log or output folder is unavailable.");
        }

        if (entry.Name == "SMTP")
        {
            return entry.Healthy
                ? language.T("이메일 발송 설정이 완료되었습니다.", "Email delivery is configured.")
                : language.T("이메일 발송을 위한 SMTP 설정을 확인하세요.", "Check the SMTP settings for email delivery.");
        }

        if (entry.Name == "Ollama")
        {
            return value switch
            {
                "Ollama is disabled." => language.T("Ollama 분석이 비활성화되어 있습니다.", value),
                "No Ollama base URL configured." => language.T("Ollama 서버 주소를 설정하세요.", value),
                "Ollama connection check failed." => language.T("Ollama 연결 상태를 확인할 수 없습니다.", "Ollama connection status could not be checked."),
                "Could not reach Ollama. Check settings and server status." => language.T("Ollama 서버에 연결할 수 없습니다. 설정과 서버 상태를 확인하세요.", "Could not reach Ollama. Check the settings and server status."),
                _ when value.StartsWith("HTTP ", StringComparison.Ordinal) => value,
                _ => language.T("Ollama 상태를 확인할 수 없습니다.", "Ollama status could not be checked.")
            };
        }

        const string targetSuffix = " target(s) configured.";
        if (entry.Name == "SQL Targets" && value.EndsWith(targetSuffix, StringComparison.Ordinal)
            && int.TryParse(value[..^targetSuffix.Length], out var count))
        {
            return language.T($"연결 대상 {count}개가 설정되어 있습니다.", $"{count} SQL target{(count == 1 ? " is" : "s are")} configured.");
        }
        return value switch
        {
            "Email/SMTP settings are incomplete." => language.T("이메일 발송을 위한 SMTP 설정을 확인하세요.", "Check the SMTP settings for email delivery."),
            "Enable at least one notification channel." => language.T("알림 채널을 하나 이상 활성화하세요.", value),
            "No SQL target entries configured." => language.T("설정된 SQL 연결 대상이 없습니다.", value),
            _ => value
        };
    }
}
