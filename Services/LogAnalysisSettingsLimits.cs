namespace Monitoring.Blazor.Services;

public static class LogAnalysisSettingsLimits
{
    public const int MaxTextCharacters = 16_384;
    public const int MaxTokenLength = 200;
    public const int MaxTokensPerCategory = 64;
    public const int MaxTotalTokens = 256;

    public static string? GetValidationError(LogAnalysisRuntimeSettings? settings)
    {
        if (settings is null)
        {
            return "Log analysis settings are required.";
        }

        if (settings.AnalysisSystemPrompt?.Length > MaxTextCharacters)
        {
            return $"The analysis system prompt cannot exceed {MaxTextCharacters} characters.";
        }

        var categories = new (string Name, List<string>? Tokens)[]
        {
            (nameof(settings.ExcludedIpPatterns), settings.ExcludedIpPatterns),
            (nameof(settings.PriorityUrlTokens), settings.PriorityUrlTokens),
            (nameof(settings.AdminProbeTokens), settings.AdminProbeTokens),
            (nameof(settings.BackupProbeTokens), settings.BackupProbeTokens),
            (nameof(settings.ConfigProbeTokens), settings.ConfigProbeTokens),
            (nameof(settings.ScriptProbeTokens), settings.ScriptProbeTokens)
        };

        var totalTokens = 0;
        foreach (var (name, tokens) in categories)
        {
            if (tokens is null)
            {
                return $"{name} is required.";
            }

            if (tokens.Count > MaxTokensPerCategory)
            {
                return $"{name} cannot contain more than {MaxTokensPerCategory} entries.";
            }

            totalTokens += tokens.Count;
            if (tokens.Any(token => token is { Length: > MaxTokenLength }))
            {
                return $"Entries in {name} cannot exceed {MaxTokenLength} characters.";
            }
        }

        return totalTokens > MaxTotalTokens
            ? $"Log analysis rules cannot contain more than {MaxTotalTokens} entries in total."
            : null;
    }
}
