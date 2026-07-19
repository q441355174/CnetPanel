using Microsoft.AspNetCore.Identity;

namespace Web;

public sealed record PanelAuthenticationOptions(string Username, string PasswordHash)
{
    public static PanelAuthenticationOptions FromConfiguration(IConfiguration configuration)
    {
        var username = configuration["Web:Admin:Username"];
        var passwordHash = configuration["Web:Admin:PasswordHash"];
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(passwordHash))
        {
            throw new InvalidOperationException("Web administrator username and password hash must be configured.");
        }

        if (!passwordHash.StartsWith("AQAAAA", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Web administrator password hash is invalid.");
        }

        return new PanelAuthenticationOptions(username, passwordHash);
    }

    public bool VerifyPassword(string password) =>
        new PasswordHasher<PanelAuthenticationOptions>().VerifyHashedPassword(this, PasswordHash, password) is not PasswordVerificationResult.Failed;
}
