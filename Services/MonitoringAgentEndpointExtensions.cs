using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Monitoring.Blazor.Services;

public static class MonitoringAgentEndpointExtensions
{
    private const int MaxClientMessageBytes = 64 * 1024;

    public static WebApplication MapMonitoringAgentEndpoints(this WebApplication app)
    {
        app.MapGet("/api/monitor/all", (MonitorStateService state) =>
        {
            var data = state.GetSnapshot(TimeSpan.FromSeconds(15));
            return Results.Ok(data);
        }).RequireAuthorization();

        app.MapPost("/api/monitor/client-message", async (HttpRequest request, MonitorStateService state, CancellationToken ct) =>
        {
            var payload = await ReadBoundedPayloadAsync(request, ct);
            if (payload is null)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            if (payload.Length == 0)
            {
                return Results.BadRequest("Empty payload.");
            }

            var json = Encoding.UTF8.GetString(payload);
            return (await state.ProcessClientJsonAsync(json, ct)) switch
            {
                MonitoringIngestResult.Accepted => Results.Ok(),
                MonitoringIngestResult.HostCapacityReached => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
                MonitoringIngestResult.SnapshotPersistenceUnavailable => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
                _ => Results.BadRequest("Invalid payload.")
            };
        }).AllowAnonymous().RequireRateLimiting("ingest");

        app.MapPost("/api/monitor/trigger-refresh", (MonitorStateService state) => CreateRefreshResponse(state))
            .RequireAuthorization();
        app.MapPost("/trigger-refresh", (MonitorStateService state) => CreateRefreshResponse(state))
            .RequireAuthorization();

        return app;
    }

    private static async Task<byte[]?> ReadBoundedPayloadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (request.ContentLength > MaxClientMessageBytes)
        {
            return null;
        }

        var initialCapacity = (int)Math.Clamp(request.ContentLength ?? 0, 0, MaxClientMessageBytes);
        await using var payload = new MemoryStream(initialCapacity);
        var buffer = ArrayPool<byte>.Shared.Rent(8192);
        try
        {
            while (true)
            {
                var remaining = MaxClientMessageBytes - (int)payload.Length;
                var bytesToRead = Math.Min(buffer.Length, remaining + 1);
                var bytesRead = await request.Body.ReadAsync(buffer.AsMemory(0, bytesToRead), cancellationToken);
                if (bytesRead == 0)
                {
                    break;
                }

                if (payload.Length + bytesRead > MaxClientMessageBytes)
                {
                    return null;
                }

                await payload.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
            }

            return payload.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static IResult CreateRefreshResponse(MonitorStateService state)
    {
        var data = state.GetSnapshot(TimeSpan.FromSeconds(15)).Select(x => x.Info).ToList();
        return Results.Ok(new { data });
    }
}
