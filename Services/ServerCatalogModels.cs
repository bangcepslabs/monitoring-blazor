namespace Monitoring.Blazor.Services;

public static class ServerMetadataLimits
{
    public const int GroupLength = 100;
    public const int TagsLength = 500;
}

public sealed class ServerMetadata
{
    public string Group { get; set; } = string.Empty;
    public string Tags { get; set; } = string.Empty;
}

public sealed record ServerCatalogEntry
{
    public ServerCatalogEntry(string group, string tags)
    {
        Group = group;
        Tags = tags;
        TagList = Array.AsReadOnly(tags
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .ToArray());
    }

    public string Group { get; }
    public string Tags { get; }
    public IReadOnlyList<string> TagList { get; }
}

