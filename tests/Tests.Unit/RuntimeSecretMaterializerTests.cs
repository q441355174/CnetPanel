using CnetPanel.Supervisor.Daemon.Data;
using CnetPanel.Supervisor.Daemon.Domain;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using CnetPanel.Platform.Windows;

namespace Tests.Unit;

public sealed class RuntimeSecretMaterializerTests : IAsyncLifetime
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"netpanel-runtime-secrets-{Guid.NewGuid():N}");
    private readonly RuntimeSecretMaterializer materializer;

    public RuntimeSecretMaterializerTests()
    {
        materializer = new RuntimeSecretMaterializer(new TestSecretProtector(), new RuntimeSecretOptions(directory));
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task Materialize_WritesRestrictedFilesAndEnvironmentFile()
    {
        var appId = Guid.NewGuid();
        var secret = new AppSecret { Name = "API_KEY", FileName = "api-key", EncryptedValue = [1] };

        var material = await materializer.MaterializeAsync(appId, [secret], CancellationToken.None);

        Assert.True(File.Exists(Path.Combine(material.DirectoryPath, "api-key")));
        Assert.True(File.Exists(material.EnvironmentFilePath));
        Assert.Equal("value", await File.ReadAllTextAsync(Path.Combine(material.DirectoryPath, "api-key")));
        Assert.Equal("API_KEY=value" + Environment.NewLine, await File.ReadAllTextAsync(material.EnvironmentFilePath));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(material.EnvironmentFilePath));
        }
        else
        {
            AssertWindowsSecretAcl(material.DirectoryPath, material.EnvironmentFilePath);
        }
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("nested/file")]
    [InlineData(".env")]
    public async Task Materialize_RejectsUnsafeFileNames(string fileName)
    {
        var secret = new AppSecret { Name = "API_KEY", FileName = fileName, EncryptedValue = [1] };

        await Assert.ThrowsAsync<DomainValidationException>(() => materializer.MaterializeAsync(Guid.NewGuid(), [secret], CancellationToken.None));
    }

    [Fact]
    public async Task Remove_DeletesRuntimeSecretDirectory()
    {
        var appId = Guid.NewGuid();
        await materializer.MaterializeAsync(appId, [new AppSecret { Name = "API_KEY", FileName = "api-key", EncryptedValue = [1] }], CancellationToken.None);

        materializer.Remove(appId);

        Assert.False(Directory.Exists(Path.Combine(directory, appId.ToString("D"))));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void WindowsSecretPermissions_RejectsMissingPaths()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Throws<DirectoryNotFoundException>(() => WindowsSecretPermissions.RestrictDirectory(Path.Combine(directory, "missing")));
        Assert.Throws<FileNotFoundException>(() => WindowsSecretPermissions.RestrictFile(Path.Combine(directory, "missing.env")));
    }

    private sealed class TestSecretProtector : ISecretProtector
    {
        public byte[] Protect(string plaintext) => [1];
        public string Unprotect(byte[] ciphertext) => "value";
    }

    [SupportedOSPlatform("windows")]
    private static void AssertWindowsSecretAcl(string directoryPath, string filePath)
    {
        var forbiddenSids = new[]
        {
            new SecurityIdentifier(WellKnownSidType.WorldSid, null),
            new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
        };
        var directorySecurity = new DirectoryInfo(directoryPath).GetAccessControl(AccessControlSections.Access);
        var fileSecurity = new FileInfo(filePath).GetAccessControl(AccessControlSections.Access);
        Assert.True(directorySecurity.AreAccessRulesProtected);
        Assert.True(fileSecurity.AreAccessRulesProtected);
        foreach (var security in new FileSystemSecurity[] { directorySecurity, fileSecurity })
        {
            var rules = security.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .ToArray();
            Assert.NotEmpty(rules);
            Assert.DoesNotContain(rules, rule => forbiddenSids.Contains(rule.IdentityReference));
            Assert.All(rules, rule => Assert.Equal(AccessControlType.Allow, rule.AccessControlType));
        }
    }
}
