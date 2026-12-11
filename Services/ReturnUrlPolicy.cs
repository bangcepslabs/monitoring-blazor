namespace Monitoring.Blazor.Services;

public static class ReturnUrlPolicy
{
    public static string Normalize(string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(returnUrl) ||
            !returnUrl.StartsWith("/", StringComparison.Ordinal) ||
            returnUrl.StartsWith("//", StringComparison.Ordinal) ||
            returnUrl.StartsWith("/\\", StringComparison.Ordinal) ||
            returnUrl.Contains('\\') ||
            returnUrl.Any(char.IsControl))
        {
            return "/";
        }

        return returnUrl;
    }
}
