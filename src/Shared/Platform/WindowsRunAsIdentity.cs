namespace CnetPanel.Shared.Platform;

public static class WindowsRunAsIdentity
{
    public const string AppUserPrefix = "netpanel-app-";

    // ponytail: Windows SAM account names are limited to 20 chars.
    public static bool IsValidAppUser(string? identity) =>
        identity is { Length: > 14 and <= 20 } &&
        identity.StartsWith(AppUserPrefix, StringComparison.OrdinalIgnoreCase) &&
        identity[AppUserPrefix.Length..].All(char.IsAsciiLetterOrDigit);
}
