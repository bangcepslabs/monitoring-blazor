using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class ServerCatalogFeedbackTests
{
    [Fact]
    public void SaveFailureMessageDoesNotExposeStorageDetails()
    {
        var language = new LanguageState();

        var korean = ServerCatalogFeedback.SaveFailed(language);
        language.SetLanguage("en");
        var english = language.Localize(korean);

        Assert.Equal("서버 그룹 정보를 저장하지 못했습니다. 다시 시도하세요.", korean);
        Assert.Equal("Server group data could not be saved. Please try again.", english);
        Assert.DoesNotContain("C:\\", korean, StringComparison.OrdinalIgnoreCase);
    }
}
