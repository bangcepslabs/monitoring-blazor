namespace Monitoring.Blazor.Services;

internal static class PasswordPolicy
{
    internal static string? Validate(string userName, string password)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            return "Password is required.";
        }

        if (password.Length < 12)
        {
            return "Password must be at least 12 characters long.";
        }

        if (password.Any(char.IsWhiteSpace))
        {
            return "Password cannot contain whitespace.";
        }

        if (!password.Any(char.IsUpper))
        {
            return "Password must include at least one uppercase letter.";
        }

        if (!password.Any(char.IsLower))
        {
            return "Password must include at least one lowercase letter.";
        }

        if (!password.Any(char.IsDigit))
        {
            return "Password must include at least one number.";
        }

        if (!password.Any(ch => !char.IsLetterOrDigit(ch)))
        {
            return "Password must include at least one special character.";
        }

        var normalizedUserName = MemberAuthService.NormalizeUserName(userName);
        if (!string.IsNullOrWhiteSpace(normalizedUserName) &&
            password.Contains(normalizedUserName, StringComparison.OrdinalIgnoreCase))
        {
            return "Password cannot contain the user name.";
        }

        return null;
    }
}
