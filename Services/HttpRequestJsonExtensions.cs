using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Monitoring.Blazor.Services;

internal static class HttpRequestJsonExtensions
{
    public static async ValueTask<T?> ReadJsonOrNullAsync<T>(this HttpRequest request)
    {
        try
        {
            return await request.ReadFromJsonAsync<T>(request.HttpContext.RequestAborted);
        }
        catch (JsonException)
        {
            return default;
        }
    }
}
