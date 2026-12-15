using Microsoft.Extensions.Configuration;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class LogAnalysisQuestionPromptTests
{
    [Fact]
    public void ExtractUriReferences_AcceptsPathsWithOrWithoutLeadingSlash()
    {
        var references = LogAnalysisQuestionPrompt.ExtractUriReferences(
            "board/inform.aspx 302 응답과 `/Board/Inform.aspx?bno=210` 요청을 확인해줘");

        Assert.Equal(["/board/inform.aspx", "/Board/Inform.aspx?bno=210"], references);
    }

    [Fact]
    public void FindUriEvidence_AggregatesExactAndPathRowsInOnePass()
    {
        var rows = new[]
        {
            new ParsedLogRow { Uri = "/board/page?id=1", Status = "200", Ip = "192.0.2.1", UserAgent = "Browser A" },
            new ParsedLogRow { Uri = "/board/page?id=1", Status = "200", Ip = "192.0.2.1", UserAgent = "Browser A" },
            new ParsedLogRow { Uri = "/board/page?id=2", Status = "404", Ip = "192.0.2.2", UserAgent = "Browser B" },
            new ParsedLogRow { Uri = "/board/page?id=3", Status = "", Ip = "", UserAgent = "" },
            new ParsedLogRow { Uri = "/account", Status = "500", Ip = "192.0.2.3", UserAgent = "Browser C" }
        };

        var evidence = Assert.Single(LogAnalysisQuestionPrompt.FindUriEvidence(rows, ["/board/page?id=1"]));

        Assert.Equal(2, evidence.ExactUriRequestCount);
        Assert.Equal(4, evidence.PathRequestCount);
        Assert.Equal(
            new[] { new KeyValuePair<string, long>("/board/page?id=1", 2), new KeyValuePair<string, long>("/board/page?id=2", 1), new KeyValuePair<string, long>("/board/page?id=3", 1) },
            evidence.ObservedUriVariants);
        Assert.Equal([new KeyValuePair<string, long>("200", 2)], evidence.ExactStatusCounts);
        Assert.Equal(["(empty)", "200", "404"], evidence.PathStatusCounts.Select(item => item.Key));
        Assert.Equal(2, Assert.Single(evidence.ExactTrafficSources).RequestCount);
        Assert.Equal(3, evidence.PathTrafficSources.Count);
    }

    [Fact]
    public void FindUriEvidence_StopsWhenCanceledDuringEnumeration()
    {
        using var cancellation = new CancellationTokenSource();

        Assert.Throws<OperationCanceledException>(() => LogAnalysisQuestionPrompt.FindUriEvidence(
            CancelAfterFirstRow(cancellation), ["/board/page"], cancellation.Token));

        static IEnumerable<ParsedLogRow> CancelAfterFirstRow(CancellationTokenSource cancellation)
        {
            yield return new ParsedLogRow { Uri = "/board/page?id=1", Status = "200" };
            cancellation.Cancel();
            yield return new ParsedLogRow { Uri = "/board/page?id=2", Status = "200" };
        }
    }

    [Fact]
    public async Task WorkspaceUriEvidence_FindsPathWithin3xxFilter()
    {
        var directory = Path.Combine(Path.GetTempPath(), "uri-evidence-" + Guid.NewGuid().ToString("N"));
        try
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Monitoring:DataDirectory"] = directory })
                .Build();
            var store = new IisLogWorkspaceStore(configuration);
            await using var writer = await store.CreateAsync(0, DateTime.UtcNow, CancellationToken.None, "test-member");
            await writer.AppendAsync(
            [
                new ParsedLogRow
                {
                    Date = "2026-11-24", Time = "10:00:00", Ip = "192.0.2.1", Method = "GET",
                    Uri = "/Board/Inform.aspx?bno=210", Status = "302", Referrer = "-", UserAgent = "TestAgent"
                }
            ], CancellationToken.None);
            await writer.CompleteAsync(CancellationToken.None);

            var result = await store.GetQuestionUriEvidenceAsync(
                writer.Id, new IisLogFilterCriteria { StatusGroup = "3" }, ["/board/inform.aspx"], CancellationToken.None, "test-member");

            Assert.Equal(1, result[0].PathRequestCount);
            Assert.Equal(1, result[0].PathStatusCounts.Single().Value);
            Assert.Equal("302", result[0].PathTrafficSources.Single().Status);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task WorkspaceUriEvidence_ExtractsDeviceModelsAcrossAllPathRows()
    {
        var directory = Path.Combine(Path.GetTempPath(), "uri-devices-" + Guid.NewGuid().ToString("N"));
        try
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Monitoring:DataDirectory"] = directory })
                .Build();
            var store = new IisLogWorkspaceStore(configuration);
            await using var writer = await store.CreateAsync(0, DateTime.UtcNow, CancellationToken.None, "test-member");
            var rows = Enumerable.Range(1, 11).Select(index => new ParsedLogRow
            {
                Date = "2026-11-24",
                Time = "10:00:00",
                Ip = $"192.0.2.{index}",
                Method = "GET",
                Uri = $"/Board/Inform.aspx?bno={index}",
                Status = "200",
                Referrer = "-",
                UserAgent = $"ExampleAgent/{index}"
            }).Append(new ParsedLogRow
            {
                Date = "2026-11-24",
                Time = "10:01:00",
                Ip = "192.0.2.50",
                Method = "GET",
                Uri = "/Board/Inform.aspx?bno=50",
                Status = "200",
                Referrer = "-",
                UserAgent = "Mozilla/5.0+(Linux;+Android+15;+CPH2653)+AppleWebKit/537.36"
            }).ToArray();
            await writer.AppendAsync(rows, CancellationToken.None);
            await writer.CompleteAsync(CancellationToken.None);

            var result = await store.GetQuestionUriEvidenceAsync(
                writer.Id, new IisLogFilterCriteria(), ["/board/inform.aspx"], CancellationToken.None, "test-member");

            var model = Assert.Single(result[0].DeviceModels);
            Assert.Equal("CPH2653", model.Model);
            Assert.Equal(1, model.RequestCount);
            Assert.Equal(1, model.IpCount);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task WorkspaceUriEvidence_LimitsResultsToTenReferences()
    {
        var directory = Path.Combine(Path.GetTempPath(), "uri-evidence-limit-" + Guid.NewGuid().ToString("N"));
        try
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Monitoring:DataDirectory"] = directory })
                .Build();
            var store = new IisLogWorkspaceStore(configuration);
            await using var writer = await store.CreateAsync(0, DateTime.UtcNow, CancellationToken.None, "test-member");
            await writer.CompleteAsync(CancellationToken.None);

            var references = Enumerable.Range(0, 100).Select(index => $"/route/{index}").ToArray();
            var result = await store.GetQuestionUriEvidenceAsync(
                writer.Id, new IisLogFilterCriteria(), references, CancellationToken.None, "test-member");

            Assert.Equal(10, result.Count);
            Assert.Equal("/route/0", result[0].RequestedUri);
            Assert.Equal("/route/9", result[^1].RequestedUri);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Build_PlacesUserQuestionAfterLogEvidenceWithoutFixedReportSections()
    {
        var prompt = LogAnalysisQuestionPrompt.Build("  /board 요청의 급증 원인은?  ", "{\"requests\":123}", 123, 123, false);

        Assert.Contains("{\"requests\":123}", prompt);
        Assert.EndsWith("사용자 질문:\n/board 요청의 급증 원인은?", prompt.Replace("\r\n", "\n", StringComparison.Ordinal));
        Assert.DoesNotContain("[차단 후보]", prompt);
        Assert.DoesNotContain("출력 형식", prompt);
        Assert.Equal("/board 요청의 급증 원인은?", LogAnalysisQuestionPrompt.ExtractQuestion(prompt));
    }

    [Fact]
    public void QuestionSystemPrompt_DoesNotTreatMissingAggregateFieldsAsAbsentFromLogs()
    {
        Assert.Contains("Request counts alone do not establish normal or malicious activity", LogAnalysisQuestionPrompt.QuestionSystemPrompt);
        Assert.Contains("Treat CSS, JavaScript, images, and fonts as static assets, not security candidates", LogAnalysisQuestionPrompt.QuestionSystemPrompt);
        Assert.Contains("prioritize application page requests such as .aspx and .ashx", LogAnalysisQuestionPrompt.QuestionSystemPrompt);
        Assert.Contains("Do not associate a status total with a URL request total", LogAnalysisQuestionPrompt.QuestionSystemPrompt);
        Assert.Contains("A global top-IP list does not identify which IP requested a specific URL", LogAnalysisQuestionPrompt.QuestionSystemPrompt);
        Assert.Contains("If URI evidence includes User-Agent values or detected device models, do not say those fields are absent", LogAnalysisQuestionPrompt.QuestionSystemPrompt);
        Assert.Contains("When asked for mobile or device models, report the supplied counted device-model summary first", LogAnalysisQuestionPrompt.QuestionSystemPrompt);
        Assert.Contains("If a field is not included in the supplied aggregate, say it is unavailable in the analysis evidence", LogAnalysisQuestionPrompt.QuestionSystemPrompt);
        Assert.Contains("do not claim that the original logs lack that field", LogAnalysisQuestionPrompt.QuestionSystemPrompt);
    }

    [Fact]
    public void BuildAggregatePrompt_StatesSampleScopeAndForbidsCrossCorrelatingSeparateTotals()
    {
        var prompt = LogAnalysisPromptDefaults.BuildAggregatePrompt("{\"statusCounts\":[],\"topUrls\":[]}", 251211, 50000, true);

        Assert.Contains("50,000 rows sampled from 251,211 non-static page and endpoint requests", prompt);
        Assert.Contains("Do not associate a status total with a URL request total", prompt);
        Assert.Contains("Do not infer that IPs or User-Agents are absent from the original logs", prompt);
        Assert.Contains("{\"statusCounts\":[],\"topUrls\":[]}", prompt);
    }

    [Fact]
    public void Build_ExplainsSampleScope()
    {
        var prompt = LogAnalysisQuestionPrompt.Build("이상 요청은?", "{}", 326503, 50000, true);

        Assert.Contains("326,503행 중 50,000행", prompt);
        Assert.Contains("표본에 없는 항목", prompt);
    }

    [Fact]
    public void Build_KeepsRequestedStatusEvidenceNearQuestion()
    {
        var evidence = new LogQuestionUriEvidence(
            "/board/inform.aspx?bno=210", 1, 100,
            [], [new("302", 1)], [new("200", 99), new("302", 1)],
            [new("302", "192.0.2.1", "ExactAgent", 1)],
            [new("200", "192.0.2.2", "OtherAgent", 99), new("302", "192.0.2.1", "ExactAgent", 1)]);

        var prompt = LogAnalysisQuestionPrompt.Build("/board/inform.aspx?bno=210 302 요청을 분석해줘", "{}", 100, 100, false, [evidence]);

        Assert.Contains("전체 URI 일치: 1건", prompt);
        Assert.Contains("HTTP 302, IP 192.0.2.1, UA ExactAgent", prompt);
        Assert.DoesNotContain("OtherAgent", prompt);
        Assert.True(prompt.IndexOf("질문 URI 대조 결과:", StringComparison.Ordinal) < prompt.IndexOf("사용자 질문:", StringComparison.Ordinal));
    }

    [Fact]
    public void ExtractDeviceModels_NormalizesAndroidModelNamesAndAggregatesRequestCounts()
    {
        var sources = new[]
        {
            new QuestionUriTrafficSource("200", "192.0.2.1", "Mozilla/5.0 (Linux; Android 15; Pixel+8+Pro) AppleWebKit/537.36 Chrome/131.0 Mobile Safari/537.36", 12),
            new QuestionUriTrafficSource("200", "192.0.2.2", "Mozilla/5.0 (Linux; Android 15; Pixel 8 Pro) AppleWebKit/537.36 Chrome/131.0 Mobile Safari/537.36", 3),
            new QuestionUriTrafficSource("200", "192.0.2.3", "Mozilla/5.0 (Linux; Android 15; CPH2653 Build/ABC123) AppleWebKit/537.36 Chrome/131.0 Mobile Safari/537.36", 7),
            new QuestionUriTrafficSource("200", "192.0.2.4", "Mozilla/5.0 (Linux; Android 15; 23127PN0CC Build/ABC123) AppleWebKit/537.36 Chrome/131.0 Mobile Safari/537.36", 2),
            new QuestionUriTrafficSource("200", "192.0.2.5", "Mozilla/5.0 (compatible; ExampleBot/1.0)", 99)
        };

        var models = LogAnalysisQuestionPrompt.ExtractDeviceModels(sources);

        Assert.Collection(models,
            model =>
            {
                Assert.Equal("Pixel 8 Pro", model.Model);
                Assert.Equal(15, model.RequestCount);
                Assert.Equal(2, model.IpCount);
            },
            model => Assert.Equal("CPH2653", model.Model),
            model => Assert.Equal("23127PN0CC", model.Model));
        Assert.DoesNotContain(models, model => model.Model.Contains("Bot", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Build_IncludesDetectedDeviceEvidenceAndCoverageForRequestedUri()
    {
        var evidence = new LogQuestionUriEvidence(
            "/board/inform.aspx", 0, 1, [], [], [new("200", 1)], [],
            [new("200", "192.0.2.1", "Mozilla/5.0 (Linux; Android 15; Pixel+8+Pro) Mobile Safari/537.36", 4)]);

        var prompt = LogAnalysisQuestionPrompt.Build("/board/inform.aspx mobile device models", "{}", 1, 1, false, [evidence]);

        Assert.Contains("Pixel 8 Pro: 4 requests across 1 IPs", prompt);
        Assert.Contains("counted from all matching same-path User-Agent rows", prompt);
    }
}
