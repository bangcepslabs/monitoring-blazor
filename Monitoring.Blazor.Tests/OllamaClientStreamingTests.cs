using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class OllamaClientStreamingTests
{
    [Fact]
    public async Task StreamAsync_EnforcesTotalResponseByteLimitAcrossChunks()
    {
        const int chunkLength = 900_000;
        var chunk = new string('x', chunkLength);
        var body = string.Join('\n', Enumerable.Range(0, 5).Select(index => JsonSerializer.Serialize(new
        {
            response = chunk,
            done = index == 4
        })));
        var client = CreateClient(body);
        var yielded = new StringBuilder();

        var exception = await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            await foreach (var responseChunk in client.StreamAsync("prompt", null, CancellationToken.None))
            {
                yielded.Append(responseChunk);
            }
        });

        Assert.Contains("Ollama response exceeded the", exception.Message, StringComparison.Ordinal);
        Assert.Contains("byte limit", exception.Message, StringComparison.Ordinal);
        Assert.Equal(4 * chunkLength, yielded.Length);
    }

    [Fact]
    public async Task StreamAsync_AllowsResponseWithinTotalByteLimit()
    {
        const string body = "{\"response\":\"first\",\"done\":false}\n{\"response\":\"second\",\"done\":true}";
        var client = CreateClient(body);
        var chunks = new List<string>();

        await foreach (var chunk in client.StreamAsync("prompt", null, CancellationToken.None))
        {
            chunks.Add(chunk);
        }

        Assert.Equal(["first", "second"], chunks);
    }

    private static OllamaClient CreateClient(string body)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitoring:Ollama:Enabled"] = "true",
                ["Monitoring:Ollama:BaseUrl"] = "http://localhost:11434",
                ["Monitoring:Ollama:Model"] = "test-model"
            })
            .Build();

        return new OllamaClient(new TestHttpClientFactory(new ResponseHandler(body)), configuration, new RuntimeSettingsRepository(configuration));
    }

    private sealed class TestHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class ResponseHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/x-ndjson")
            };
            return Task.FromResult(response);
        }
    }
}
