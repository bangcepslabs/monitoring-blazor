using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class LogAutoServiceLoggingTests
{
    [Fact]
    public async Task ImportLogs_FileNameWithoutAbsoluteDirectory()
    {
        await using var fixture = await ImportFixture.CreateAsync();
        var logName = $"u_ex{DateTime.Today:yyMMdd}.log";
        var logPath = Path.Combine(fixture.LogFolder, logName);
        await File.WriteAllTextAsync(logPath, string.Empty);

        await fixture.Service.RunOnceAsync(CancellationToken.None);
        await File.AppendAllTextAsync(logPath, "revised");
        await fixture.Service.RunOnceAsync(CancellationToken.None);

        Assert.Contains(fixture.Logger.Messages, message => message.Contains(logName, StringComparison.Ordinal));
        Assert.Contains(fixture.Logger.Messages, message => message.Contains("Skipped changed IIS log file", StringComparison.Ordinal));
        Assert.All(fixture.Logger.Messages, message => Assert.DoesNotContain(fixture.RootPath, message, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ImportLogs_ConcurrentRunsProcessTheSameFileOnlyOnce()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opseye-concurrent-log-import-{Guid.NewGuid():N}");
        var logFolder = Path.Combine(root, "logs");
        Directory.CreateDirectory(logFolder);
        var logName = $"u_ex{DateTime.Today:yyMMdd}.log";
        await File.WriteAllTextAsync(Path.Combine(logFolder, logName), string.Empty);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Monitoring:DataDirectory"] = Path.Combine(root, "data"),
            ["Monitoring:LogImport:Enabled"] = "true",
            ["Monitoring:LogImport:LogFolder"] = logFolder,
            ["Monitoring:LogImport:StateFilePath"] = Path.Combine(root, "state", "import.json"),
            ["Monitoring:LogImport:TargetDateOffsetDays"] = "0"
        }).Build();
        var factory = new BlockingDbContextFactory();
        var service = new LogAutoImportService(
            configuration,
            new RuntimeSettingsRepository(configuration),
            factory,
            NullLogger<LogAutoImportService>.Instance);

        try
        {
            var firstRun = service.RunOnceAsync(CancellationToken.None);
            await factory.FirstCreateStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var concurrentRun = service.RunOnceAsync(CancellationToken.None);
            factory.ReleaseFirstCreate();

            var results = await Task.WhenAll(firstRun, concurrentRun);

            Assert.Contains(results, result => result.StartsWith("Imported 1 file", StringComparison.Ordinal));
            Assert.Contains(results, result => result.StartsWith("No new IIS log files", StringComparison.Ordinal));
        }
        finally
        {
            factory.ReleaseFirstCreate();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ExportLogs_FileNameWithoutAbsoluteDirectory()
    {
        await using var fixture = await ExportFixture.CreateAsync();

        await fixture.Service.RunOnceAsync(CancellationToken.None);

        var outputName = $"iis-log-{DateTime.Today:yyyyMMdd}.csv";
        Assert.Contains(fixture.Logger.Messages, message => message.Contains(outputName, StringComparison.Ordinal));
        Assert.All(fixture.Logger.Messages, message => Assert.DoesNotContain(fixture.RootPath, message, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ExportLogs_CancellationDuringAutoAnalysisIsPropagatedAndCanBeRetried()
    {
        var handler = new WaitingHttpMessageHandler();
        await using var fixture = await ExportFixture.CreateAsync(handler, autoAnalyze: true);
        using var cancellation = new CancellationTokenSource();

        var run = fixture.Service.RunOnceAsync(cancellation.Token);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.True(handler.RequestCancelled);
        Assert.False(File.Exists(Path.Combine(fixture.OutputFolder, "log-export-state.json")));

        await fixture.Service.RunOnceAsync(CancellationToken.None);

        Assert.True(File.Exists(Path.Combine(fixture.OutputFolder, "log-export-state.json")));
    }

    [Fact]
    public async Task ExportLogs_ConcurrentRunsExportAndAnalyzeOnlyOnce()
    {
        var handler = new WaitingHttpMessageHandler();
        await using var fixture = await ExportFixture.CreateAsync(handler, autoAnalyze: true);

        var firstRun = fixture.Service.RunOnceAsync(CancellationToken.None);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var concurrentRun = fixture.Service.RunOnceAsync(CancellationToken.None);

        await Task.Delay(TimeSpan.FromMilliseconds(100));
        var secondRunWaited = !concurrentRun.IsCompleted && handler.RequestCount == 1;
        handler.ReleaseFirstRequest();

        var results = await Task.WhenAll(firstRun, concurrentRun);

        Assert.True(secondRunWaited);
        Assert.Contains(results, result => result.StartsWith("Already exported for", StringComparison.Ordinal));
        Assert.Contains(results, result => result.StartsWith("Exported", StringComparison.Ordinal));
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task ExportLogs_RejectsAnIisLogLineThatExceedsTheSharedLimit()
    {
        await using var fixture = await ExportFixture.CreateAsync();
        var logPath = Path.Combine(fixture.RootPath, "logs", $"u_ex{DateTime.Today:yyMMdd}.log");
        await File.WriteAllTextAsync(logPath, new string('x', 1_048_577));

        await Assert.ThrowsAsync<TextLineLimitExceededException>(
            () => fixture.Service.RunOnceAsync(CancellationToken.None));

        Assert.False(File.Exists(Path.Combine(fixture.OutputFolder, $"iis-log-{DateTime.Today:yyyyMMdd}.csv")));
    }

    private sealed class ImportFixture(string rootPath, string logFolder, LogAutoImportService service, RecordingLogger<LogAutoImportService> logger) : IAsyncDisposable
    {
        public string RootPath { get; } = rootPath;
        public string LogFolder { get; } = logFolder;
        public LogAutoImportService Service { get; } = service;
        public RecordingLogger<LogAutoImportService> Logger { get; } = logger;

        public static Task<ImportFixture> CreateAsync()
        {
            var root = Path.Combine(Path.GetTempPath(), $"opseye-private-log-root-{Guid.NewGuid():N}");
            var logFolder = Path.Combine(root, "logs");
            Directory.CreateDirectory(logFolder);
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitoring:DataDirectory"] = Path.Combine(root, "data"),
                ["Monitoring:LogImport:Enabled"] = "true",
                ["Monitoring:LogImport:LogFolder"] = logFolder,
                ["Monitoring:LogImport:StateFilePath"] = Path.Combine(root, "state", "import.json"),
                ["Monitoring:LogImport:TargetDateOffsetDays"] = "0"
            }).Build();
            var logger = new RecordingLogger<LogAutoImportService>();
            var service = new LogAutoImportService(
                configuration,
                new RuntimeSettingsRepository(configuration),
                new EmptyDbContextFactory(),
                logger);
            return Task.FromResult(new ImportFixture(root, logFolder, service, logger));
        }

        public ValueTask DisposeAsync()
        {
            if (Directory.Exists(RootPath))
            {
                Directory.Delete(RootPath, recursive: true);
            }

            return ValueTask.CompletedTask;
        }
    }

    private sealed class ExportFixture(string rootPath, string outputFolder, LogAutoExportService service, RecordingLogger<LogAutoExportService> logger) : IAsyncDisposable
    {
        public string RootPath { get; } = rootPath;
        public string OutputFolder { get; } = outputFolder;
        public LogAutoExportService Service { get; } = service;
        public RecordingLogger<LogAutoExportService> Logger { get; } = logger;

        public static Task<ExportFixture> CreateAsync(HttpMessageHandler? handler = null, bool autoAnalyze = false)
        {
            var root = Path.Combine(Path.GetTempPath(), $"opseye-private-export-root-{Guid.NewGuid():N}");
            var logFolder = Path.Combine(root, "logs");
            var outputFolder = Path.Combine(root, "private-output");
            Directory.CreateDirectory(logFolder);
            var logContent = autoAnalyze
                ? "#Fields: date time s-ip cs-method cs-uri-stem cs-uri-query s-port cs-username c-ip cs(User-Agent) cs(Referer) sc-status sc-substatus sc-win32-status time-taken\n" +
                    $"{DateTime.Today:yyyy-MM-dd} 01:02:03 10.0.0.2 GET /health - 80 - 192.0.2.1 - - 500 0 0 1\n"
                : string.Empty;
            File.WriteAllText(Path.Combine(logFolder, $"u_ex{DateTime.Today:yyMMdd}.log"), logContent);
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitoring:DataDirectory"] = Path.Combine(root, "data"),
                ["Monitoring:LogExport:Enabled"] = "true",
                ["Monitoring:LogExport:LogFolder"] = logFolder,
                ["Monitoring:LogExport:OutputFolder"] = outputFolder,
                ["Monitoring:LogExport:TargetDateOffsetDays"] = "0",
                ["Monitoring:Ollama:Enabled"] = autoAnalyze ? "true" : "false",
                ["Monitoring:Ollama:AutoAnalyzeStatus5xxRatio"] = "0"
            }).Build();
            var logger = new RecordingLogger<LogAutoExportService>();
            var settingsRepository = new RuntimeSettingsRepository(configuration);
            var service = new LogAutoExportService(
                configuration,
                settingsRepository,
                logger,
                new OllamaClient(new EmptyHttpClientFactory(handler), configuration, settingsRepository),
                new OllamaAnalysisStore(configuration, settingsRepository, new RecordingLogger<OllamaAnalysisStore>()));
            return Task.FromResult(new ExportFixture(root, outputFolder, service, logger));
        }

        public ValueTask DisposeAsync()
        {
            if (Directory.Exists(RootPath))
            {
                Directory.Delete(RootPath, recursive: true);
            }

            return ValueTask.CompletedTask;
        }
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
        }
    }

    private sealed class EmptyDbContextFactory : IDbContextFactory<MonitoringDbContext>
    {
        private readonly DbContextOptions<MonitoringDbContext> _options = new DbContextOptionsBuilder<MonitoringDbContext>()
            .UseInMemoryDatabase($"log-import-{Guid.NewGuid():N}")
            .Options;

        public MonitoringDbContext CreateDbContext() => new(_options);

        public Task<MonitoringDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(CreateDbContext());
        }
    }

    private sealed class BlockingDbContextFactory : IDbContextFactory<MonitoringDbContext>
    {
        private readonly DbContextOptions<MonitoringDbContext> _options = new DbContextOptionsBuilder<MonitoringDbContext>()
            .UseInMemoryDatabase($"concurrent-log-import-{Guid.NewGuid():N}")
            .Options;
        private readonly TaskCompletionSource _firstCreateStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _releaseFirstCreate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _createAttempts;

        public TaskCompletionSource FirstCreateStarted => _firstCreateStarted;

        public void ReleaseFirstCreate() => _releaseFirstCreate.TrySetResult();

        public MonitoringDbContext CreateDbContext() => new(_options);

        public async Task<MonitoringDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _createAttempts) == 1)
            {
                _firstCreateStarted.TrySetResult();
                await _releaseFirstCreate.Task.WaitAsync(cancellationToken);
            }

            return new MonitoringDbContext(_options);
        }
    }

    private sealed class EmptyHttpClientFactory(HttpMessageHandler? handler = null) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => handler is null
            ? new HttpClient()
            : new HttpClient(handler, disposeHandler: false);
    }

    private sealed class WaitingHttpMessageHandler : HttpMessageHandler
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool RequestCancelled { get; private set; }
        public int RequestCount => Volatile.Read(ref _requestCount);
        private int _requestCount;
        private readonly TaskCompletionSource _releaseFirstRequest = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ReleaseFirstRequest() => _releaseFirstRequest.TrySetResult();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _requestCount) == 1)
            {
                Started.TrySetResult();
                try
                {
                    await _releaseFirstRequest.Task.WaitAsync(cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    RequestCancelled = true;
                    throw;
                }
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"response\":\"analysis complete\"}", Encoding.UTF8, "application/json")
            };
        }
    }
}
