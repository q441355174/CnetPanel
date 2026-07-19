using CnetPanel.Supervisor.Daemon.Control;

namespace Tests.Unit;

public sealed class ArtifactInspectorTests
{
    [Fact]
    public async Task InspectAsync_RejectsMissingArtifact()
    {
        var inspection = await new ArtifactInspector().InspectAsync(Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}"), CancellationToken.None);

        Assert.False(inspection.IsRunnable);
        Assert.Contains("Artifact does not exist.", inspection.Problems);
    }

    [Fact]
    public async Task InspectAsync_RecognizesPortableExecutable()
    {
        var path = Path.Combine(Path.GetTempPath(), $"netpanel-pe-{Guid.NewGuid():N}.exe");
        try
        {
            await File.WriteAllBytesAsync(path, [0x4D, 0x5A, 0, 0]);
            var inspection = await new ArtifactInspector().InspectAsync(path, CancellationToken.None);

            Assert.Equal(ArtifactFormat.PortableExecutable, inspection.Format);
            Assert.Null(inspection.RuntimeIdentifier);
            if (!OperatingSystem.IsWindows())
            {
                Assert.Contains("Windows PE artifacts cannot run on Linux.", inspection.Problems);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task InspectAsync_ReadsRuntimeIdentifierFromDepsFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"netpanel-rid-{Guid.NewGuid():N}.exe");
        var depsPath = Path.ChangeExtension(path, ".deps.json");
        try
        {
            await File.WriteAllBytesAsync(path, [0x4D, 0x5A, 0, 0]);
            await File.WriteAllTextAsync(depsPath, "{\"runtimeTarget\":{\"name\":\".NETCoreApp,Version=v10.0/win-x64\"}}");

            var inspection = await new ArtifactInspector().InspectAsync(path, CancellationToken.None);

            Assert.Equal("win-x64", inspection.RuntimeIdentifier);
        }
        finally
        {
            File.Delete(path);
            File.Delete(depsPath);
        }
    }

    [Fact]
    public async Task InspectAsync_RecognizesElfArchitecture()
    {
        var path = Path.Combine(Path.GetTempPath(), $"netpanel-elf-{Guid.NewGuid():N}");
        try
        {
            var bytes = new byte[20];
            bytes[0] = 0x7F;
            bytes[1] = 0x45;
            bytes[2] = 0x4C;
            bytes[3] = 0x46;
            bytes[18] = 0x3E;
            await File.WriteAllBytesAsync(path, bytes);
            var inspection = await new ArtifactInspector().InspectAsync(path, CancellationToken.None);

            Assert.Equal(ArtifactFormat.Elf, inspection.Format);
            Assert.Equal("X64", inspection.Architecture);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
