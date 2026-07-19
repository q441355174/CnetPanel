using System.Runtime.InteropServices;
using System.Text.Json;

namespace CnetPanel.Supervisor.Daemon.Control;

public enum ArtifactFormat { Unknown, Elf, PortableExecutable }
public enum ArtifactPublishMode { Unknown, FrameworkDependent, SelfContained, NativeAot }

public sealed record ArtifactInspection(
    string Path,
    ArtifactFormat Format,
    ArtifactPublishMode PublishMode,
    string? TargetFramework,
    string? RuntimeIdentifier,
    string? Architecture,
    bool ArchitectureMatchesHost,
    bool IsExecutable,
    bool IsRunnable,
    IReadOnlyList<string> Problems);

public sealed class ArtifactInspector
{
    public async Task<ArtifactInspection> InspectAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            return new ArtifactInspection(fullPath, ArtifactFormat.Unknown, ArtifactPublishMode.Unknown, null, null, null, false, false, false, ["Artifact does not exist."]);
        }

        var format = await DetectFormatAsync(fullPath, cancellationToken).ConfigureAwait(false);
        var architecture = format == ArtifactFormat.Elf ? await ReadElfArchitectureAsync(fullPath, cancellationToken).ConfigureAwait(false) : null;
        var runtimeConfigPath = Path.ChangeExtension(fullPath, ".runtimeconfig.json");
        var runtimeConfiguration = await ReadRuntimeConfigurationAsync(runtimeConfigPath, cancellationToken).ConfigureAwait(false);
        var runtimeIdentifier = await ReadRuntimeIdentifierAsync(Path.ChangeExtension(fullPath, ".deps.json"), cancellationToken).ConfigureAwait(false);
        var mode = runtimeConfiguration is null ? ArtifactPublishMode.NativeAot : runtimeConfiguration.IncludedFrameworks ? ArtifactPublishMode.SelfContained : ArtifactPublishMode.FrameworkDependent;
        var executable = OperatingSystem.IsWindows() || (File.GetUnixFileMode(fullPath) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
        var architectureMatches = architecture is null || string.Equals(architecture, RuntimeInformation.OSArchitecture.ToString(), StringComparison.OrdinalIgnoreCase);
        var problems = new List<string>();
        if (format == ArtifactFormat.Unknown)
        {
            problems.Add("Artifact is not a supported native executable.");
        }

        if (!architectureMatches)
        {
            problems.Add("Artifact architecture does not match the host.");
        }

        if (!executable)
        {
            problems.Add("Artifact is missing the executable permission bit.");
        }

        if (format == ArtifactFormat.PortableExecutable && !OperatingSystem.IsWindows())
        {
            problems.Add("Windows PE artifacts cannot run on Linux.");
        }

        if (format == ArtifactFormat.Elf && OperatingSystem.IsWindows())
        {
            problems.Add("Linux ELF artifacts cannot run on Windows.");
        }

        return new ArtifactInspection(fullPath, format, mode, runtimeConfiguration?.TargetFramework, runtimeIdentifier, architecture, architectureMatches, executable, problems.Count == 0, problems);
    }

    private static async Task<ArtifactFormat> DetectFormatAsync(string path, CancellationToken cancellationToken)
    {
        var buffer = new byte[4];
        await using var stream = File.OpenRead(path);
        if (await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false) < 2)
        {
            return ArtifactFormat.Unknown;
        }

        return buffer[0] == 0x7F && buffer[1] == 0x45 && buffer[2] == 0x4C && buffer[3] == 0x46
            ? ArtifactFormat.Elf
            : buffer[0] == 0x4D && buffer[1] == 0x5A ? ArtifactFormat.PortableExecutable : ArtifactFormat.Unknown;
    }

    private static async Task<string?> ReadElfArchitectureAsync(string path, CancellationToken cancellationToken)
    {
        var buffer = new byte[20];
        await using var stream = File.OpenRead(path);
        if (await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false) < buffer.Length)
        {
            return null;
        }

        var machine = BitConverter.ToUInt16(buffer, 18);
        return machine switch { 0x3E => "X64", 0xB7 => "Arm64", _ => null };
    }

    private static async Task<RuntimeConfiguration?> ReadRuntimeConfigurationAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        await using var stream = File.OpenRead(path);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!document.RootElement.TryGetProperty("runtimeOptions", out var options))
        {
            return null;
        }

        return new RuntimeConfiguration(
            options.TryGetProperty("tfm", out var tfm) ? tfm.GetString() : null,
            options.TryGetProperty("includedFrameworks", out _));
    }

    private static async Task<string?> ReadRuntimeIdentifierAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        await using var stream = File.OpenRead(path);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!document.RootElement.TryGetProperty("runtimeTarget", out var runtimeTarget) || !runtimeTarget.TryGetProperty("name", out var name))
        {
            return null;
        }

        var value = name.GetString();
        var separator = value?.IndexOf('/') ?? -1;
        return separator is >= 0 && separator < value!.Length - 1 ? value[(separator + 1)..] : null;
    }

    private sealed record RuntimeConfiguration(string? TargetFramework, bool IncludedFrameworks);
}
