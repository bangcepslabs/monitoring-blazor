using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class SettingsPanelFeedbackTests
{
    [Theory]
    [InlineData(SettingsPanelOperation.OllamaConnection, "Ollama 연결 상태를 확인하지 못했습니다. 설정과 서버 로그를 확인하세요.")]
    [InlineData(SettingsPanelOperation.LoadSettings, "설정을 불러오지 못했습니다. 새로고침 후 다시 시도하세요.")]
    [InlineData(SettingsPanelOperation.SaveSettings, "설정을 저장하지 못했습니다. 입력 값을 확인하고 다시 시도하세요.")]
    [InlineData(SettingsPanelOperation.CreateBackup, "설정 백업을 생성하지 못했습니다. 다시 시도하세요.")]
    [InlineData(SettingsPanelOperation.LoadReport, "분석 보고서를 불러오지 못했습니다. 다시 시도하세요.")]
    [InlineData(SettingsPanelOperation.LogExport, "로그 내보내기를 실행하지 못했습니다. 설정과 서버 상태를 확인하세요.")]
    [InlineData(SettingsPanelOperation.RestoreBackup, "백업을 복원하지 못했습니다. JSON 형식과 버전을 확인하세요.")]
    [InlineData(SettingsPanelOperation.ReadBackupFile, "백업 파일을 읽지 못했습니다. 파일 크기와 형식을 확인하세요.")]
    public void FailureFeedbackIsContextualAndFixed(SettingsPanelOperation operation, string expected)
    {
        var feedback = SettingsPanelFeedback.Failure(operation, new LanguageState());

        Assert.Equal(expected, feedback);
        Assert.DoesNotContain("C:\\", feedback, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("internal", feedback, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void InvalidBackupJsonHasActionableLocalizedMessage()
    {
        var language = new LanguageState();

        var korean = SettingsPanelFeedback.InvalidBackupJson(language);
        language.SetLanguage("en");

        Assert.Equal("올바른 백업 JSON이 아닙니다.", korean);
        Assert.Equal("The backup is not valid JSON.", language.Localize(korean));
    }
}
