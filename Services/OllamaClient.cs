using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Monitoring.Blazor.Services;

public sealed class OllamaClient(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    RuntimeSettingsRepository runtimeSettingsRepository)
{
    private const int MaxResponseBytes = 4 * 1024 * 1024;
    private const int MaxStreamLineCharacters = 1024 * 1024;
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    public sealed record ConnectionStatus(bool Enabled, bool Reachable, bool ModelAvailable, string Model, string Message);

    public async Task<ConnectionStatus> CheckConnectionAsync(CancellationToken ct)
    {
        var settings = LoadSettings();
        if (!settings.Enabled)
        {
            return new(false, false, false, settings.Model, "Ollama is disabled in the application settings.");
        }

        var validationError = OllamaRuntimeSettingsValidation.Validate(settings);
        if (validationError is not null)
        {
            return new(true, false, false, settings.Model, $"Ollama settings are invalid: {validationError}");
        }

        try
        {
            using var client = httpClientFactory.CreateClient(nameof(OllamaClient));
            client.Timeout = TimeSpan.FromSeconds(10);
            client.BaseAddress = new Uri(settings.BaseUrl);
            using var timeoutCts = new CancellationTokenSource(client.Timeout);
            using var requestCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
            using var response = await client.GetAsync("/api/tags", HttpCompletionOption.ResponseHeadersRead, requestCts.Token);
            if (!response.IsSuccessStatusCode)
            {
                return new(true, false, false, settings.Model, $"Ollama returned HTTP {(int)response.StatusCode}.");
            }

            var responseBytes = await ReadBoundedContentAsync(response.Content, requestCts.Token);
            using var document = JsonDocument.Parse(responseBytes);
            var available = document.RootElement.TryGetProperty("models", out var models) &&
                models.ValueKind == JsonValueKind.Array &&
                models.EnumerateArray().Any(item =>
                    item.TryGetProperty("name", out var name) &&
                    name.ValueKind == JsonValueKind.String &&
                    string.Equals(name.GetString(), settings.Model, StringComparison.OrdinalIgnoreCase));

            return available
                ? new(true, true, true, settings.Model, "Ollama is reachable and the configured model is installed.")
                : new(true, true, false, settings.Model, $"Ollama is reachable, but model '{settings.Model}' is not installed.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or UriFormatException or JsonException or InvalidDataException)
        {
            return new(true, false, false, settings.Model, OllamaAnalysisFeedback.ConnectionFailure);
        }
    }

    public async Task<string> GenerateAsync(string prompt, string? systemPrompt, CancellationToken ct)
    {
        var settings = LoadSettings();
        var enabled = settings.Enabled;
        if (!enabled)
        {
            return "Ollama is disabled in configuration.";
        }

        var validationError = OllamaRuntimeSettingsValidation.Validate(settings);
        if (validationError is not null)
        {
            throw new InvalidOperationException($"Ollama runtime settings are invalid: {validationError}");
        }

        var model = settings.Model;
        var baseUrl = settings.BaseUrl;
        using var client = httpClientFactory.CreateClient(nameof(OllamaClient));
        client.BaseAddress = new Uri(baseUrl);
        var timeoutSeconds = settings.TimeoutSeconds;
        if (timeoutSeconds > 0)
        {
            client.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
        }

        var payload = new OllamaGenerateRequest
        {
            Model = model,
            Prompt = prompt,
            System = systemPrompt,
            Stream = false,
            Options = new OllamaOptions
            {
                Temperature = 0.1,
                TopP = 0.2,
                NumPredict = 900,
                RepeatPenalty = 1.1
            }
        };

        using var timeoutCts = new CancellationTokenSource(client.Timeout);
        using var requestCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/generate")
        {
            Content = JsonContent.Create(payload)
        };
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, requestCts.Token);
        await EnsureSuccessWithDetailsAsync(response, model, requestCts.Token);
        var responseBytes = await ReadBoundedContentAsync(response.Content, requestCts.Token);
        var result = JsonSerializer.Deserialize<OllamaGenerateResponse>(responseBytes, WebJsonOptions);
        return result?.Response ?? string.Empty;
    }

    public async IAsyncEnumerable<string> StreamAsync(
        string prompt,
        string? systemPrompt,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var settings = LoadSettings();
        var enabled = settings.Enabled;
        if (!enabled)
        {
            throw new InvalidOperationException("Ollama is disabled in the application settings. Enable it in Settings > AI Analysis.");
        }

        var validationError = OllamaRuntimeSettingsValidation.Validate(settings);
        if (validationError is not null)
        {
            throw new InvalidOperationException($"Ollama runtime settings are invalid: {validationError}");
        }

        var model = settings.Model;
        var baseUrl = settings.BaseUrl;
        using var client = httpClientFactory.CreateClient(nameof(OllamaClient));
        client.BaseAddress = new Uri(baseUrl);
        var timeoutSeconds = settings.TimeoutSeconds;
        if (timeoutSeconds > 0)
        {
            client.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
        }

        var payload = new OllamaGenerateRequest
        {
            Model = model,
            Prompt = prompt,
            System = systemPrompt,
            Stream = true,
            Options = new OllamaOptions
            {
                Temperature = 0.1,
                TopP = 0.2,
                NumPredict = 900,
                RepeatPenalty = 1.1
            }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/generate")
        {
            Content = JsonContent.Create(payload)
        };

        using var timeoutCts = new CancellationTokenSource(client.Timeout);
        using var requestCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var requestToken = requestCts.Token;

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, requestToken);
        await EnsureSuccessWithDetailsAsync(response, model, requestToken);

        await using var stream = await response.Content.ReadAsStreamAsync(requestToken);
        using var reader = new StreamReader(stream);

        await foreach (var line in ReadBoundedLinesAsync(reader, requestToken))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            string? chunk = null;
            var done = false;

            try
            {
                using var doc = JsonDocument.Parse(line);
                if (doc.RootElement.TryGetProperty("response", out var resp))
                {
                    chunk = resp.GetString();
                }

                if (doc.RootElement.TryGetProperty("done", out var doneProp))
                {
                    done = doneProp.GetBoolean();
                }
            }
            catch (JsonException)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(chunk))
            {
                yield return chunk;
            }

            if (done)
            {
                yield break;
            }
        }
    }

    private static async Task EnsureSuccessWithDetailsAsync(HttpResponseMessage response, string model, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var responseBytes = await ReadBoundedContentAsync(response.Content, ct);
        var responseText = Encoding.UTF8.GetString(responseBytes);
        var detail = TryExtractErrorMessage(responseText);
        if (string.IsNullOrWhiteSpace(detail))
        {
            detail = $"Ollama request failed with status {(int)response.StatusCode} ({response.ReasonPhrase}).";
        }

        if (detail.Contains("not found", StringComparison.OrdinalIgnoreCase) &&
            detail.Contains("model", StringComparison.OrdinalIgnoreCase))
        {
            detail = $"Configured Ollama model '{model}' is not installed. {detail}";
        }

        throw new InvalidOperationException(detail);
    }

    private static async Task<byte[]> ReadBoundedContentAsync(HttpContent content, CancellationToken ct)
    {
        if (content.Headers.ContentLength is > MaxResponseBytes)
        {
            throw new InvalidDataException($"Ollama response exceeded the {MaxResponseBytes:N0}-byte limit.");
        }

        await using var stream = await content.ReadAsStreamAsync(ct);
        using var result = new MemoryStream();
        var buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);
        try
        {
            while (true)
            {
                var remaining = MaxResponseBytes - (int)result.Length;
                var bytesToRead = Math.Min(buffer.Length, remaining + 1);
                var bytesRead = await stream.ReadAsync(buffer.AsMemory(0, bytesToRead), ct);
                if (bytesRead == 0)
                {
                    return result.ToArray();
                }

                if (result.Length + bytesRead > MaxResponseBytes)
                {
                    throw new InvalidDataException($"Ollama response exceeded the {MaxResponseBytes:N0}-byte limit.");
                }

                await result.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static async IAsyncEnumerable<string> ReadBoundedLinesAsync(
        StreamReader reader,
        [EnumeratorCancellation] CancellationToken ct)
    {
        const int bufferSize = 8 * 1024;
        var buffer = ArrayPool<char>.Shared.Rent(bufferSize);
        var line = new StringBuilder();
        var hasCharacters = false;
        var skipLineFeed = false;

        try
        {
            while (true)
            {
                var count = await reader.ReadAsync(buffer.AsMemory(0, bufferSize), ct);
                if (count == 0)
                {
                    if (hasCharacters)
                    {
                        yield return line.ToString();
                    }

                    yield break;
                }

                for (var index = 0; index < count; index++)
                {
                    var character = buffer[index];
                    if (skipLineFeed)
                    {
                        skipLineFeed = false;
                        if (character == '\n')
                        {
                            continue;
                        }
                    }

                    if (character is '\r' or '\n')
                    {
                        yield return line.ToString();
                        line.Clear();
                        hasCharacters = false;
                        skipLineFeed = character == '\r';
                        continue;
                    }

                    if (line.Length >= MaxStreamLineCharacters)
                    {
                        throw new InvalidDataException($"Ollama stream line exceeded the {MaxStreamLineCharacters:N0}-character limit.");
                    }

                    line.Append(character);
                    hasCharacters = true;
                }
            }
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }
    }

    private static string? TryExtractErrorMessage(string? responseText)
    {
        if (string.IsNullOrWhiteSpace(responseText))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(responseText);
            if (document.RootElement.TryGetProperty("error", out var errorElement))
            {
                return errorElement.GetString();
            }
        }
        catch (JsonException)
        {
            // Fall back to raw text below.
        }

        return responseText.Trim();
    }

    private sealed class OllamaGenerateRequest
    {
        public string Model { get; init; } = string.Empty;
        public string Prompt { get; init; } = string.Empty;
        public string? System { get; init; }
        public bool Stream { get; init; }
        public OllamaOptions? Options { get; init; }
    }

    private sealed class OllamaOptions
    {
        public double Temperature { get; init; }
        public double TopP { get; init; }
        public int NumPredict { get; init; }
        public double RepeatPenalty { get; init; }
    }

    private sealed class OllamaGenerateResponse
    {
        public string? Response { get; init; }
        public bool Done { get; init; }
    }

    private OllamaRuntimeSettings LoadSettings()
    {
        var fallback = configuration.GetSection("Monitoring:Ollama").Get<OllamaRuntimeSettings>() ?? new OllamaRuntimeSettings();
        return runtimeSettingsRepository.LoadOllama(fallback);
    }
}
