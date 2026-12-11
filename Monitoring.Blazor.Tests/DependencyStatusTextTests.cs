using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class DependencyStatusTextTests
{
    [Fact]
    public void DatabaseDetailsDoNotExposeConnectionException()
    {
        var details = DependencyStatusText.Details(
            new DependencyStatusEntry("Database", "Error", "SQL connection failed at C:\\private\\monitoring.db", false),
            new LanguageState());

        Assert.Equal("데이터베이스 상태를 확인할 수 없습니다.", details);
        Assert.DoesNotContain("SQL", details, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("monitoring.db", details, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PathDetailsDoNotExposeConfiguredDirectories()
    {
        var details = DependencyStatusText.Details(
            new DependencyStatusEntry("Paths", "Missing", "Log: C:\\private\\logs | Output: D:\\private\\exports", false),
            new LanguageState());

        Assert.Equal("로그 또는 내보내기 폴더를 사용할 수 없습니다.", details);
        Assert.DoesNotContain("C:\\private", details, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("D:\\private", details, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SmtpDetailsDoNotExposeConfiguredHost()
    {
        var details = DependencyStatusText.Details(
            new DependencyStatusEntry("SMTP", "Configured", "mail.internal.example:587", true),
            new LanguageState());

        Assert.Equal("이메일 발송 설정이 완료되었습니다.", details);
        Assert.DoesNotContain("mail.internal.example", details, StringComparison.OrdinalIgnoreCase);
    }
}
