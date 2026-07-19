using System.IO.Compression;

namespace CnetPanel.Supervisor.Daemon.Control;

public sealed record DeploymentOptions(string ApplicationRoot, long MaximumArchiveBytes = 1_073_741_824, int MaximumFileCount = 10_000);

public sealed class DeploymentService(DeploymentOptions options)
{
    public async Task<string> DeployAsync(string archivePath, string applicationId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        ValidateApplicationId(applicationId);
        var archiveInfo = new FileInfo(archivePath);
        if (!archiveInfo.Exists || archiveInfo.Length > options.MaximumArchiveBytes)
        {
            throw new DeploymentException("Deployment archive is missing or exceeds the allowed size.");
        }

        var applicationDirectory = Path.Combine(Path.GetFullPath(options.ApplicationRoot), applicationId);
        var versionsDirectory = Path.Combine(applicationDirectory, "versions");
        var releaseDirectory = Path.Combine(versionsDirectory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(releaseDirectory);

        try
        {
            using var archive = ZipFile.OpenRead(archivePath);
            if (archive.Entries.Count > options.MaximumFileCount)
            {
                throw new DeploymentException("Deployment archive exceeds the allowed file count.");
            }

            long extractedBytes = 0;
            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(entry.Name))
                {
                    continue;
                }

                extractedBytes = checked(extractedBytes + entry.Length);
                if (extractedBytes > options.MaximumArchiveBytes)
                {
                    throw new DeploymentException("Deployment archive exceeds the allowed extracted size.");
                }

                var destination = Path.GetFullPath(Path.Combine(releaseDirectory, entry.FullName));
                if (!IsWithinRoot(destination, releaseDirectory))
                {
                    throw new DeploymentException("Deployment archive contains an unsafe path.");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                await using var source = entry.Open();
                await using var target = File.Create(destination);
                await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
            }

            var currentPath = Path.Combine(applicationDirectory, "current");
            var temporaryCurrentPath = currentPath + ".tmp";
            await File.WriteAllTextAsync(temporaryCurrentPath, releaseDirectory, cancellationToken).ConfigureAwait(false);
            File.Move(temporaryCurrentPath, currentPath, overwrite: true);
            return releaseDirectory;
        }
        catch
        {
            Directory.Delete(releaseDirectory, recursive: true);
            throw;
        }
    }

    private static bool IsWithinRoot(string path, string root)
    {
        var normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return path.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static void ValidateApplicationId(string applicationId)
    {
        if (string.IsNullOrWhiteSpace(applicationId) || applicationId.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-'))
        {
            throw new DeploymentException("Application ID is invalid.");
        }
    }
}

public sealed class DeploymentException(string message) : Exception(message);
