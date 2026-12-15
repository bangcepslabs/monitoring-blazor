namespace Monitoring.Blazor.Services;

public sealed class ServerMetadata
{
    public string Group { get; set; } = string.Empty;
    public string Tags { get; set; } = string.Empty;
}

public sealed record ServerCatalogEntry(string Group, string Tags);

