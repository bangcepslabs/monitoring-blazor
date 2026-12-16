using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class OllamaBaseUrlTests
{
    [Theory]
    [InlineData("http://localhost:11434/ollama", "http://localhost:11434/ollama/api/tags")]
    [InlineData("http://localhost:11434/ollama/", "http://localhost:11434/ollama/api/tags")]
    [InlineData("http://localhost:11434", "http://localhost:11434/api/tags")]
    public void CreateBaseUri_ResolvesOllamaApiUnderConfiguredPath(string baseUrl, string expectedEndpoint)
    {
        var baseUri = OllamaRuntimeSettingsValidation.CreateBaseUri(baseUrl);

        Assert.Equal(new Uri(expectedEndpoint), new Uri(baseUri, "api/tags"));
    }

    [Fact]
    public async Task GenerateAsync_PreservesConfiguredBasePath()
    {
        var handler = new RecordingHandler("{\"response\":\"ok\"}");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitoring:Ollama:Enabled"] = "true",
                ["Monitoring:Ollama:BaseUrl"] = "http://localhost:11434/ollama/",
                ["Monitoring:Ollama:Model"] = "test-model"
            })
            .Build();
        var client = new OllamaClient(new TestHttpClientFactory(handler), configuration, new RuntimeSettingsRepository(configuration));

        var result = await client.GenerateAsync("test prompt", null, CancellationToken.None);

        Assert.Equal("ok", result);
        Assert.Equal(new Uri("http://localhost:11434/ollama/api/generate"), handler.RequestUri);
    }

    [Fact]
    public async Task CheckConnectionAsync_PreservesConfiguredBasePath()
    {
        var handler = new RecordingHandler("{\"models\":[{\"name\":\"test-model\"}]}");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitoring:Ollama:Enabled"] = "true",
                ["Monitoring:Ollama:BaseUrl"] = "http://localhost:11434/ollama",
                ["Monitoring:Ollama:Model"] = "test-model"
            })
            .Build();
        var client = new OllamaClient(new TestHttpClientFactory(handler), configuration, new RuntimeSettingsRepository(configuration));

        var result = await client.CheckConnectionAsync(CancellationToken.None);

        Assert.True(result.Reachable);
        Assert.True(result.ModelAvailable);
        Assert.Equal(new Uri("http://localhost:11434/ollama/api/tags"), handler.RequestUri);
    }

    private sealed class TestHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class RecordingHandler(string responseBody) : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            var content = new StringContent(responseBody, Encoding.UTF8, "application/json");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }
}
