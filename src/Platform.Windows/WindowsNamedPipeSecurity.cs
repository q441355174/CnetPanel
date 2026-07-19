using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace CnetPanel.Platform.Windows;

public static class WindowsNamedPipeSecurity
{
    public const string WebServiceAccount = @"NT SERVICE\NetPanelWeb";

    [SupportedOSPlatform("windows")]
    public static PipeSecurity CreateForNetPanelWebService()
    {
        var clientSid = (SecurityIdentifier)new NTAccount(WebServiceAccount).Translate(typeof(SecurityIdentifier));
        return CreateForClient(clientSid);
    }

    [SupportedOSPlatform("windows")]
    public static PipeSecurity CreateForClient(SecurityIdentifier clientSid)
    {
        ArgumentNullException.ThrowIfNull(clientSid);
        var daemonSid = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("The daemon process does not have a Windows user SID.");
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new PipeAccessRule(daemonSid, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(clientSid, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
        return security;
    }
}
