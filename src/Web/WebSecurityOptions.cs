using Microsoft.AspNetCore.Http;

namespace Web;

public sealed record WebSecurityOptions(string DataProtectionKeyPath, string[] ListenUrls, CookieSecurePolicy CookieSecurePolicy)
{
    public static WebSecurityOptions FromConfiguration(IConfiguration configuration)
    {
        var defaultKeyPath = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NetPanel", "web-keys")
            : "/var/lib/netpanel/web-keys";
        var configuredUrls = configuration.GetSection("Web:ListenUrls").Get<string[]>();
        var urls = configuredUrls is { Length: > 0 } ? configuredUrls : ["http://127.0.0.1:8443"];
        if (urls.Any(url => !IsLoopbackUrl(url)))
        {
            throw new InvalidOperationException("Web panel endpoints must use loopback addresses.");
        }

        // Loopback HTTP acceptance installs must keep cookies usable; force Secure only when every endpoint is HTTPS.
        var cookieSecurePolicy = urls.All(IsHttpsUrl) ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
        return new WebSecurityOptions(configuration["Web:DataProtectionKeyPath"] ?? defaultKeyPath, urls, cookieSecurePolicy);
    }

    private static bool IsLoopbackUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Host == "127.0.0.1" || uri.Host == "::1" || uri.Host == "localhost");

    private static bool IsHttpsUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
}
