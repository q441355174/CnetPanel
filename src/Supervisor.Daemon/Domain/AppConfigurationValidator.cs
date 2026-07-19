using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using CnetPanel.Supervisor.Daemon.Data;

namespace CnetPanel.Supervisor.Daemon.Domain;

public sealed record AppConfiguration(
    Guid Id,
    string Name,
    ManagedAppType Type,
    bool Enabled,
    string ExecPath,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    string RunAsUser,
    int ListenPort,
    string UpstreamTarget,
    IReadOnlyDictionary<string, string> EnvironmentVariables,
    IReadOnlyList<string> Domains,
    ManagedAppRestartPolicy RestartPolicy = ManagedAppRestartPolicy.OnFailure,
    int MaxRestarts = 5,
    int RestartBackoffBaseMs = 1000,
    int RestartBackoffMaxMs = 60000,
    int GracefulStopTimeoutSec = 30,
    string AspNetCoreEnvironment = "Production",
    string? HealthCheckUrl = null,
    int HealthCheckIntervalSec = 10,
    int ReadinessFailureThreshold = 3,
    int? CpuLimitPercent = null,
    int? MemoryLimitMb = null,
    bool EnableHttps = false,
    UnavailableRouteMode UnavailableRouteMode = UnavailableRouteMode.Maintenance);

public sealed record AppValidationOptions(IReadOnlyList<string> AllowedApplicationRoots)
{
    // Tests/fallback only. Production DI must bind Deployment:ApplicationRoot.
    public static AppValidationOptions Default { get; } = new([Path.Combine(AppContext.BaseDirectory, "apps")]);
}

public sealed class AppConfigurationValidator(AppValidationOptions options)
{
    private static readonly HashSet<string> ShellFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "bash", "sh", "zsh", "fish", "cmd", "cmd.exe", "powershell", "powershell.exe", "pwsh", "pwsh.exe",
    };

    public void Validate(AppConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ValidatePath(configuration.ExecPath, nameof(configuration.ExecPath), requireFileName: true);
        ValidatePath(configuration.WorkingDirectory, nameof(configuration.WorkingDirectory), requireFileName: false);

        if (string.IsNullOrWhiteSpace(configuration.Name) || configuration.Name.Length > 128)
        {
            throw new DomainValidationException("Application name is required and cannot exceed 128 characters.");
        }

        if (string.IsNullOrWhiteSpace(configuration.RunAsUser) || IsPrivilegedIdentity(configuration.RunAsUser))
        {
            throw new DomainValidationException("A non-privileged run-as identity is required.");
        }

        if (configuration.ListenPort is < 1 or > 65535)
        {
            throw new DomainValidationException("Listen port must be between 1 and 65535.");
        }

        if (configuration.Arguments.Any(argument => string.IsNullOrWhiteSpace(argument) || argument.Contains('\0')))
        {
            throw new DomainValidationException("Arguments must be non-empty structured values without NUL characters.");
        }

        if (configuration.EnvironmentVariables.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Key.Contains('=') || pair.Key.Contains('\0') || pair.Value.Contains('\0')))
        {
            throw new DomainValidationException("Environment variable names and values are invalid.");
        }

        if (configuration.EnvironmentVariables.Keys.Any(IsSensitiveEnvironmentVariableName))
        {
            throw new DomainValidationException("Sensitive environment variables must be configured through application secrets.");
        }

        ValidateUpstream(configuration.UpstreamTarget, configuration.ListenPort);
        ValidateDomains(configuration.Domains, configuration.Type);
        ValidateLimits(configuration);
    }

    public string SerializeArguments(IReadOnlyList<string> arguments) => JsonSerializer.Serialize(arguments);

    private void ValidatePath(string path, string fieldName, bool requireFileName)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
        {
            throw new DomainValidationException($"{fieldName} must be an absolute path.");
        }

        var normalizedPath = Path.GetFullPath(path);
        var allowed = options.AllowedApplicationRoots.Any(root => IsWithinRoot(normalizedPath, Path.GetFullPath(root)));
        if (!allowed)
        {
            throw new DomainValidationException($"{fieldName} is outside an allowed application root.");
        }

        if (requireFileName && ShellFileNames.Contains(Path.GetFileName(normalizedPath)))
        {
            throw new DomainValidationException("Shell interpreters cannot be managed applications.");
        }
    }

    private static bool IsWithinRoot(string path, string root)
    {
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || string.Equals(path, root, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPrivilegedIdentity(string identity) =>
        string.Equals(identity, "root", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(identity, "administrator", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(identity, "system", StringComparison.OrdinalIgnoreCase) ||
        identity.EndsWith("\\administrator", StringComparison.OrdinalIgnoreCase);

    private static void ValidateUpstream(string target, int port)
    {
        if (!Uri.TryCreate($"http://{target}", UriKind.Absolute, out var uri) || uri.Port != port || !IsLoopback(uri.Host))
        {
            throw new DomainValidationException("Upstream target must use an explicit loopback address and the listen port.");
        }
    }

    private static bool IsLoopback(string host) => IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address) &&
        (address.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6);

    private static bool IsSensitiveEnvironmentVariableName(string name)
    {
        var normalized = name.Replace("_", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal);
        return normalized.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("password", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("token", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("credential", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("apikey", StringComparison.OrdinalIgnoreCase);
    }

    private static void ValidateDomains(IReadOnlyList<string> domains, ManagedAppType type)
    {
        if (type != ManagedAppType.Website && domains.Count != 0)
        {
            throw new DomainValidationException("Only website applications can have domains.");
        }

        foreach (var domain in domains)
        {
            if (domain.Length is < 1 or > 253 || domain.EndsWith('.') || domain.Split('.').Any(label => label.Length is < 1 or > 63 || label[0] == '-' || label[^1] == '-' || label.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-')))
            {
                throw new DomainValidationException("Application domains must be valid fully qualified domain names.");
            }
        }
    }

    private static void ValidateLimits(AppConfiguration configuration)
    {
        if (configuration.MaxRestarts is < 0 or > 100 || configuration.RestartBackoffBaseMs is < 1 or > 60000 || configuration.RestartBackoffMaxMs < configuration.RestartBackoffBaseMs || configuration.GracefulStopTimeoutSec is < 1 or > 3600 || configuration.HealthCheckIntervalSec is < 1 or > 3600 || configuration.ReadinessFailureThreshold is < 1 or > 100 || configuration.CpuLimitPercent is <= 0 or > 100 || configuration.MemoryLimitMb is <= 0)
        {
            throw new DomainValidationException("Application runtime limits are invalid.");
        }
    }
}

public sealed class DomainValidationException(string message) : Exception(message);
public sealed class VersionConflictException(string message) : Exception(message);
