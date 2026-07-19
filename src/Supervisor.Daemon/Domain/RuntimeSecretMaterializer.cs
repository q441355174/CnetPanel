using System.Text;
using CnetPanel.Platform.Windows;
using CnetPanel.Supervisor.Daemon.Data;

namespace CnetPanel.Supervisor.Daemon.Domain;

public sealed record RuntimeSecretOptions(string RootPath)
{
    public static RuntimeSecretOptions ForCurrentPlatform() => new(
        OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NetPanel", "run", "app-secrets")
            : "/run/netpanel/app-secrets");
}

public sealed record RuntimeSecretMaterial(string DirectoryPath, string EnvironmentFilePath);

public sealed class RuntimeSecretMaterializer(ISecretProtector secretProtector, RuntimeSecretOptions options)
{
    private const string EnvironmentFileName = ".env";

    public async Task<RuntimeSecretMaterial> MaterializeAsync(Guid appId, IEnumerable<AppSecret> secrets, CancellationToken cancellationToken)
    {
        var directory = Path.Combine(Path.GetFullPath(options.RootPath), appId.ToString("D"));
        RemoveDirectory(directory);
        Directory.CreateDirectory(directory);
        SetDirectoryPermissions(directory);

        try
        {
            var environment = new StringBuilder();
            foreach (var secret in secrets.OrderBy(secret => secret.Name, StringComparer.Ordinal))
            {
                ValidateSecret(secret);
                var path = ResolveSecretPath(directory, secret.FileName);
                var plaintext = secretProtector.Unprotect(secret.EncryptedValue);
                await File.WriteAllTextAsync(path, plaintext, cancellationToken).ConfigureAwait(false);
                SetFilePermissions(path);
                environment.Append(secret.Name).Append('=').Append(EscapeEnvironmentValue(plaintext)).AppendLine();
            }

            var environmentFile = ResolveSecretPath(directory, EnvironmentFileName);
            await File.WriteAllTextAsync(environmentFile, environment.ToString(), Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            SetFilePermissions(environmentFile);
            return new RuntimeSecretMaterial(directory, environmentFile);
        }
        catch
        {
            RemoveDirectory(directory);
            throw;
        }
    }

    public void Remove(Guid appId) => RemoveDirectory(Path.Combine(Path.GetFullPath(options.RootPath), appId.ToString("D")));

    private static void ValidateSecret(AppSecret secret)
    {
        if (string.IsNullOrWhiteSpace(secret.Name) || secret.Name.Contains('=') || secret.Name.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_') ||
            string.IsNullOrWhiteSpace(secret.FileName) || secret.FileName.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, '\0']) >= 0 ||
            string.Equals(secret.FileName, EnvironmentFileName, StringComparison.Ordinal))
        {
            throw new DomainValidationException("Secret metadata is invalid for runtime materialization.");
        }
    }

    private static string ResolveSecretPath(string directory, string fileName)
    {
        var path = Path.GetFullPath(Path.Combine(directory, fileName));
        var prefix = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!path.StartsWith(prefix, StringComparison.Ordinal) || File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
        {
            throw new DomainValidationException("Secret file name escapes the application secret directory.");
        }

        return path;
    }

    private static string EscapeEnvironmentValue(string value) => value
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\r", "\\r", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal);

    private static void RemoveDirectory(string directory)
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void SetDirectoryPermissions(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            WindowsSecretPermissions.RestrictDirectory(directory);
        }
        else
        {
            File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static void SetFilePermissions(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            WindowsSecretPermissions.RestrictFile(path);
        }
        else
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }
}
