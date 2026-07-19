using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using CnetPanel.Platform.Windows;

namespace Tests.Integration.Windows;

public sealed class WindowsNamedPipeSecurityTests
{
    [Fact]
    public void CreateForClient_ProtectsDaclAndGrantsOnlyExplicitSids()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        AssertSecurity();
    }

    [SupportedOSPlatform("windows")]
    private static void AssertSecurity()
    {
        var clientSid = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        var daemonSid = WindowsIdentity.GetCurrent().User!;

        var security = WindowsNamedPipeSecurity.CreateForClient(clientSid);
        var rules = security.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier))
            .Cast<PipeAccessRule>()
            .ToArray();

        Assert.True(security.AreAccessRulesProtected);
        Assert.Contains(rules, rule => rule.IdentityReference == daemonSid && rule.PipeAccessRights.HasFlag(PipeAccessRights.FullControl));
        Assert.Contains(rules, rule => rule.IdentityReference == clientSid && rule.PipeAccessRights.HasFlag(PipeAccessRights.ReadWrite));
        Assert.All(rules, rule => Assert.Equal(AccessControlType.Allow, rule.AccessControlType));
    }
}
