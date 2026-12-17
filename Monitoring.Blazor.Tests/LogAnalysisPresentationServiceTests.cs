using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class LogAnalysisPresentationServiceTests
{
    [Fact]
    public void ParseDisplayedSections_NormalizesMarkdownAndKeepsReportSections()
    {
        const string report = """
            [전체 요약]
            요청 100건

            ## [공격 URL]
            - /api/search 반복

            **의심 IP**
            - 10.0.0.1

            [위험도]
            높음
            """;

        var sections = LogAnalysisPresentationService.ParseDisplayedSections(report);

        Assert.Equal(["공격 URL", "의심 IP"], sections.Select(section => section.Title));
        Assert.Equal("- /api/search 반복", Assert.Single(sections[0].Lines));
    }

    [Fact]
    public void ParseCandidateIps_ExtractsCommaSeparatedValuesWithoutDuplicates()
    {
        var candidates = LogAnalysisPresentationService.ParseCandidateIps(
            "[차단 후보]\r\n즉시 차단: 10.0.0.1, 10.0.0.2, 10.0.0.1\r\n속도 제한: 10.0.0.3",
            "즉시 차단");

        Assert.Equal(["10.0.0.1", "10.0.0.2"], candidates);
        Assert.Empty(LogAnalysisPresentationService.ParseCandidateIps("즉시 차단: 없음", "즉시 차단"));
    }

    [Fact]
    public void GetPreviewLines_CondensesIpRowsAndResponsePlan()
    {
        var ips = new AnalysisSection("의심 IP");
        ips.Lines.Add("- 34.56.201.231 · 차단 검토 · 점수 180 · 요청 118 · 근거 동일 URL 15분 내 60회 반복");
        ips.Lines.Add("의심 쿼리 문자열: " + new string('x', 200));
        Assert.Equal("34.56.201.231 · 차단 검토 · 점수 180 · 요청 118 · 근거 동일 URL 15분 내 60회 반복", Assert.Single(LogAnalysisPresentationService.GetPreviewLines(ips)));

        var plan = new AnalysisSection("대응 방안");
        plan.Lines.Add("URL 단위 속도 제한을 적용하세요. IP 차단을 검토하세요. 서버 로그를 점검하세요. 추가 근거를 확인하세요.");
        Assert.Equal(3, LogAnalysisPresentationService.GetPreviewLines(plan).Count);
        Assert.Equal("URL 단위 속도 제한을 적용하세요.", LogAnalysisPresentationService.GetPreviewLines(plan)[0]);
    }

    [Fact]
    public void GetPreviewLines_ShowsEveryIpCandidate()
    {
        var section = new AnalysisSection("의심 IP");
        for (var index = 1; index <= 7; index++) section.Lines.Add($"- 192.0.2.{index} · 차단 검토 · 점수 100 · 요청 50 · 주요 URL /board");
        Assert.Equal(7, LogAnalysisPresentationService.GetPreviewLines(section).Count);
    }

    [Fact]
    public void ParseBlockCandidateIps_ExcludesRateLimitAndMonitorIps()
    {
        const string report = """
            [의심 IP]
            - 192.0.2.1 · 차단 검토 · 점수 180
            - 192.0.2.2 · 속도 제한 검토 · 점수 80
            [대응 후보]
            차단 검토: 192.0.2.3(Block), 192.0.2.1(Block)
            속도 제한 검토: 192.0.2.4(RateLimit)
            모니터링: 192.0.2.5
            """;
        Assert.Equal(["192.0.2.1", "192.0.2.3"], LogAnalysisPresentationService.ParseBlockCandidateIps(report));
        Assert.Equal(["192.0.2.6"], LogAnalysisPresentationService.ParseBlockCandidateIps("[차단 후보]\n즉시 차단: 192.0.2.6; 속도 제한: 192.0.2.7"));
    }

    [Fact]
    public void ParseActionCandidateIps_ReadsFallbackReportAndKeepsActionsSeparate()
    {
        const string report = """
            표본 분석 (50,000/326,503행, 오류 응답 우선)

            [의심 IP]
            - 192.0.2.1 · 차단 검토 · 점수 180
            - 192.0.2.2 · 속도 제한 검토 · 점수 80
            [대응 후보]
            차단 검토: 192.0.2.3, 192.0.2.1
            속도 제한 검토: 192.0.2.4, 192.0.2.2
            모니터링: 192.0.2.5
            """;

        Assert.Equal(["192.0.2.1", "192.0.2.3"], LogAnalysisPresentationService.ParseBlockCandidateIps(report));
        Assert.Equal(["192.0.2.2", "192.0.2.4"], LogAnalysisPresentationService.ParseRateLimitCandidateIps(report));
    }

    [Fact]
    public void ParseActionCandidateIps_ReadsInlineAndEnglishCandidateSections()
    {
        const string report = """
            [차단 후보]
            즉시 차단: 192.0.2.6; 속도 제한: 192.0.2.7
            [Recommended actions]
            Consider blocking: 192.0.2.8(Block)
            Consider rate limiting: 192.0.2.9(RateLimit)
            """;

        Assert.Equal(["192.0.2.6", "192.0.2.8"], LogAnalysisPresentationService.ParseBlockCandidateIps(report));
        Assert.Equal(["192.0.2.7", "192.0.2.9"], LogAnalysisPresentationService.ParseRateLimitCandidateIps(report));
    }

    [Fact]
    public void ParseActionCandidateIps_ReadsExplicitFreeFormListsOnly()
    {
        const string response = """
            이 IP는 차단하지 마세요: 192.0.2.10
            차단 검토: 192.0.2.11
            속도 제한 대상: 192.0.2.12
            """;

        Assert.Equal(["192.0.2.11"], LogAnalysisPresentationService.ParseBlockCandidateIps(response));
        Assert.Equal(["192.0.2.12"], LogAnalysisPresentationService.ParseRateLimitCandidateIps(response));
    }

    [Fact]
    public void ParseActionCandidateIps_ReturnsBothActionListsTogether()
    {
        const string report = "[Recommended actions]\nConsider blocking: 192.0.2.30(Block)\nConsider rate limiting: 192.0.2.31(RateLimit)";

        var result = LogAnalysisPresentationService.ParseActionCandidateIps(report);

        Assert.Equal(["192.0.2.30"], result.BlockCandidates);
        Assert.Equal(["192.0.2.31"], result.RateLimitCandidates);
    }

    [Fact]
    public void CandidateIpCache_ReusesResultsForSameReportAndRefreshesForNewReport()
    {
        var cache = new LogAnalysisCandidateIpCache();
        var firstReport = new string("[Recommended actions]\nConsider blocking: 192.0.2.20(Block)\nConsider rate limiting: 192.0.2.21(RateLimit)".ToCharArray());

        var firstBlockCandidates = cache.GetBlockCandidates(firstReport);
        var firstRateLimitCandidates = cache.GetRateLimitCandidates(firstReport);

        Assert.Same(firstBlockCandidates, cache.GetBlockCandidates(firstReport));
        Assert.Same(firstRateLimitCandidates, cache.GetRateLimitCandidates(firstReport));
        Assert.Equal(["192.0.2.20"], firstBlockCandidates);
        Assert.Equal(["192.0.2.21"], firstRateLimitCandidates);

        var updatedReport = new string("[Recommended actions]\nConsider blocking: 192.0.2.22(Block)".ToCharArray());
        var updatedBlockCandidates = cache.GetBlockCandidates(updatedReport);

        Assert.NotSame(firstBlockCandidates, updatedBlockCandidates);
        Assert.Equal(["192.0.2.22"], updatedBlockCandidates);
        Assert.Empty(cache.GetRateLimitCandidates(updatedReport));
    }

    [Fact]
    public void SummarizePaths_GroupsQueryVariants()
    {
        var rows = new[]
        {
            new Monitoring.Blazor.Models.ParsedLogRow { Uri = "/board/inform.aspx?id=1", Ip = "192.0.2.1", Status = "200" },
            new Monitoring.Blazor.Models.ParsedLogRow { Uri = "/board/inform.aspx?id=2", Ip = "192.0.2.2", Status = "404" },
            new Monitoring.Blazor.Models.ParsedLogRow { Uri = "/health", Ip = "192.0.2.1", Status = "200" }
        };
        var path = LogAnalysisPresentationService.SummarizePaths(rows)[0];
        Assert.Equal("/board/inform.aspx", path.Path);
        Assert.Equal(2, path.Requests);
        Assert.Equal(2, path.UniqueIps);
        Assert.Equal(1, path.ErrorResponses);
        Assert.Equal(2, path.UriVariants);
    }

    [Fact]
    public void SummarizePaths_ExcludesStaticFilesButKeepsApplicationEndpoints()
    {
        var rows = new[]
        {
            new Monitoring.Blazor.Models.ParsedLogRow { Uri = "/resource/css/basic.css", Ip = "192.0.2.1", Status = "200" },
            new Monitoring.Blazor.Models.ParsedLogRow { Uri = "/JavaScript/renew/gsap.min.js", Ip = "192.0.2.1", Status = "200" },
            new Monitoring.Blazor.Models.ParsedLogRow { Uri = "/Board/Inform.aspx?id=1", Ip = "192.0.2.2", Status = "200" },
            new Monitoring.Blazor.Models.ParsedLogRow { Uri = "/Controls/upload.ashx", Ip = "192.0.2.3", Status = "404" },
            new Monitoring.Blazor.Models.ParsedLogRow { Uri = "/Account/Profile.aspx.cs", Ip = "192.0.2.4", Status = "404" }
        };

        var paths = LogAnalysisPresentationService.SummarizePaths(rows);

        Assert.Equal(["/Account/Profile.aspx.cs", "/Board/Inform.aspx", "/Controls/upload.ashx"], paths.Select(path => path.Path));
    }

    [Fact]
    public void SummarizePaths_StopsWhenCanceledDuringEnumeration()
    {
        using var cancellation = new CancellationTokenSource();

        Assert.Throws<OperationCanceledException>(() => LogAnalysisPresentationService.SummarizePaths(
            CancelAfterFirstRow(cancellation),
            cancellationToken: cancellation.Token));

        static IEnumerable<Monitoring.Blazor.Models.ParsedLogRow> CancelAfterFirstRow(CancellationTokenSource cancellation)
        {
            yield return new Monitoring.Blazor.Models.ParsedLogRow { Uri = "/first", Ip = "192.0.2.1", Status = "200" };
            cancellation.Cancel();
            yield return new Monitoring.Blazor.Models.ParsedLogRow { Uri = "/second", Ip = "192.0.2.2", Status = "200" };
        }
    }

    [Fact]
    public void SummarizePaths_SelectsBoundedTopResultsInExistingOrder()
    {
        var rows = new[]
        {
            new Monitoring.Blazor.Models.ParsedLogRow { Uri = "/z", Ip = "192.0.2.1", Status = "200" },
            new Monitoring.Blazor.Models.ParsedLogRow { Uri = "/a", Ip = "192.0.2.2", Status = "200" },
            new Monitoring.Blazor.Models.ParsedLogRow { Uri = "/middle", Ip = "192.0.2.3", Status = "200" },
            new Monitoring.Blazor.Models.ParsedLogRow { Uri = "/z", Ip = "192.0.2.1", Status = "200" },
            new Monitoring.Blazor.Models.ParsedLogRow { Uri = "/a", Ip = "192.0.2.2", Status = "200" },
            new Monitoring.Blazor.Models.ParsedLogRow { Uri = "/last", Ip = "192.0.2.4", Status = "200" },
            new Monitoring.Blazor.Models.ParsedLogRow { Uri = "/z", Ip = "192.0.2.1", Status = "200" },
            new Monitoring.Blazor.Models.ParsedLogRow { Uri = "/a", Ip = "192.0.2.2", Status = "200" }
        };

        Assert.Equal(["/a", "/z"], LogAnalysisPresentationService.SummarizePaths(rows, take: 2).Select(path => path.Path));
        Assert.Equal("/a", Assert.Single(LogAnalysisPresentationService.SummarizePaths(rows, take: 0)).Path);
    }
}
