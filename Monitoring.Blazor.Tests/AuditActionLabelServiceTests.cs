using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AuditActionLabelServiceTests
{
    [Theory]
    [InlineData("member_create", "사용자 생성", "User created")]
    [InlineData("sql_target_update", "SQL 연결 설정 변경", "SQL connection settings updated")]
    [InlineData("notification_settings_update", "알림 채널 설정 변경", "Notification settings updated")]
    public void KnownActionUsesTheExistingLocalizedLabel(string action, string korean, string english)
    {
        var language = new LanguageState();
        Assert.Equal(korean, AuditActionLabelService.GetLabel(action, language));

        language.SetLanguage("en");
        Assert.Equal(english, AuditActionLabelService.GetLabel(action, language));
    }

    [Fact]
    public void UnknownActionIsReturnedUnmodified()
    {
        const string action = "custom_action_id";
        Assert.Equal(action, AuditActionLabelService.GetLabel(action, new LanguageState()));
    }
}
