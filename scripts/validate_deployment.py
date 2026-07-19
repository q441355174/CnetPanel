from pathlib import Path
import re
import sys

root = Path(__file__).resolve().parents[1]
errors = []

web_program = (root / "src/Web/Program.cs").read_text(encoding="utf-8")
web_project = (root / "src/Web/Web.csproj").read_text(encoding="utf-8")
if "UseUrls(securityOptions.ListenUrls)" not in web_program:
    errors.append("Web must bind through constrained security options.")
if "securityOptions.CookieSecurePolicy" not in web_program:
    errors.append("Web cookie Secure policy must follow configured listen endpoints.")
if "PersistKeysToFileSystem" not in web_program:
    errors.append("Web must persist Data Protection keys.")
if "AddAuthentication" not in web_program or "FallbackPolicy" not in web_program:
    errors.append("Web must require authenticated panel access.")
if web_program.count("ValidateRequestAsync") < 2:
    errors.append("Web login and logout endpoints must require antiforgery validation.")
if "UseHttpsRedirection()" in web_program:
    errors.append("Web must not redirect its Caddy-facing loopback HTTP endpoint.")
if "GrpcChannelFactory.Create" not in web_program:
    errors.append("Web must use the daemon local IPC gRPC channel.")
daemon_program = (root / "src/Supervisor.Daemon/Program.cs").read_text(encoding="utf-8")
ddns_management = (root / "src/Supervisor.Daemon/Control/DdnsManagementService.cs").read_text(encoding="utf-8")
port_checker = (root / "src/Supervisor.Daemon/Domain/PortAvailabilityChecker.cs").read_text(encoding="utf-8")
windows_worker_program = (root / "src/Worker.Windows/Program.cs").read_text(encoding="utf-8")
windows_s4u_process = (root / "src/Worker.Windows/WindowsS4UProcess.cs").read_text(encoding="utf-8")
windows_identity_manager = (root / "src/Platform.Windows/WindowsAppIdentityManager.cs").read_text(encoding="utf-8")
windows_secret_permissions = (root / "src/Platform.Windows/WindowsSecretPermissions.cs").read_text(encoding="utf-8")
if "ListenNamedPipe" not in daemon_program:
    errors.append("Daemon must support the Windows Named Pipe gRPC listener.")
if "UseSystemd()" not in daemon_program or "UseWindowsService" not in daemon_program:
    errors.append("Daemon must integrate with systemd and Windows Service lifetimes.")
if "ValidateOnBuild" not in daemon_program or "DdnsSyncService?" not in ddns_management:
    errors.append("Daemon startup validation must not require an unconfigured optional DDNS backend.")
if "Deployment:ApplicationRoot" not in daemon_program or "new AppValidationOptions" not in daemon_program:
    errors.append("Daemon application path validation must use Deployment:ApplicationRoot.")
if "IPGlobalProperties" not in port_checker or "IPortAvailabilityChecker" not in daemon_program:
    errors.append("Daemon must reject ports already listened on by IPv4 or IPv6 endpoints.")
if "UseNamedPipes" not in daemon_program or "CurrentUserOnly" not in daemon_program:
    errors.append("Windows daemon pipe must configure an explicit account restriction.")
if "AllowNetPanelWebService" not in daemon_program or "PipeSecurity" not in daemon_program:
    errors.append("Windows daemon pipe must use a protected DACL for the Web service account.")
if "PrepareUnixSocketDirectory" not in daemon_program or "RestrictUnixSocket" not in daemon_program:
    errors.append("Linux daemon socket must apply explicit directory and socket permissions.")
if "WindowsS4UProcess.Start" not in windows_worker_program or "application.Start()" in windows_worker_program:
    errors.append("Windows worker must not fall back to its own identity when starting applications.")
if "LsaLogonUser" not in (root / "src/Worker.Windows/WindowsS4ULogon.cs").read_text(encoding="utf-8") or "CreateProcessAsUser" not in windows_s4u_process:
    errors.append("Windows worker must use S4U and CreateProcessAsUser for low-privilege applications.")
if "NetUserAdd" not in windows_identity_manager or "LsaAddAccountRights" not in windows_identity_manager:
    errors.append("Windows app identity provisioning must use native account and LSA APIs.")
if "SeDenyInteractiveLogonRight" not in windows_identity_manager or "SeDenyRemoteInteractiveLogonRight" not in windows_identity_manager:
    errors.append("Windows app identities must deny interactive and remote interactive logon.")
if "ReadAndExecute" not in windows_identity_manager or "AccessControlType.Deny" not in windows_identity_manager:
    errors.append("Windows app identities must receive read/execute access and an explicit no-write ACL.")
windows_secret_materializer = (root / "src/Platform.Windows/WindowsSecretPermissions.cs").read_text(encoding="utf-8")
if "WindowsSecretPermissions" not in (root / "src/Supervisor.Daemon/Domain/RuntimeSecretMaterializer.cs").read_text(encoding="utf-8"):
    errors.append("Windows runtime secrets must use the protected ACL helper.")
if "ReparsePoint" not in windows_secret_materializer or "DirectoryNotFoundException" not in windows_secret_materializer:
    errors.append("Windows runtime secret ACLs must reject missing and reparse-point paths.")
windows_adapter = (root / "src/Platform.Windows/WindowsPlatformAdapter.cs").read_text(encoding="utf-8")
if "EnsureCreatedAsync" not in windows_adapter or "GrantLaunchAccessAsync" not in windows_adapter:
    errors.append("Windows adapter must provision identity and launch ACLs before starting workers.")
if "PasswordHash" not in (root / "src/Web/PanelAuthenticationOptions.cs").read_text(encoding="utf-8"):
    errors.append("Web must require a password hash rather than a plaintext password.")
if re.search(r"EntityFramework|Sqlite", web_project, flags=re.IGNORECASE):
    errors.append("Web must not reference EF Core or SQLite.")
web_security_options = (root / "src/Web/WebSecurityOptions.cs").read_text(encoding="utf-8")
if "http://127.0.0.1" not in web_security_options:
    errors.append("Web must default to a loopback endpoint.")

publish_script = (root / "scripts/publish.ps1").read_text(encoding="utf-8")
for rid in ("linux-x64", "linux-arm64", "win-x64", "win-arm64"):
    if rid not in publish_script:
        errors.append(f"Publish script must support the {rid} self-contained artifact.")
if "--self-contained true" not in publish_script:
    errors.append("Publish script must produce self-contained artifacts.")
if "SHA256SUMS" not in publish_script:
    errors.append("Publish script must generate SHA256SUMS.")
ci_workflow = (root / ".github/workflows/ci.yml").read_text(encoding="utf-8")
if "validate_deployment.py" not in ci_workflow or "linux-arm64" not in ci_workflow or "win-arm64" not in ci_workflow:
    errors.append("CI must validate deployment configuration and publish all supported RIDs.")
install_script = (root / "scripts/install.sh")
windows_install_script = (root / "scripts/install-windows.ps1")
daemon_unit = (root / "scripts/netpanel-daemon.service")
if not install_script.exists() or "systemctl enable netpanel-daemon.service" not in install_script.read_text(encoding="utf-8"):
    errors.append("Linux install script must prepare and enable the daemon service.")
if not windows_install_script.exists() or "NetPanelDaemon" not in windows_install_script.read_text(encoding="utf-8"):
    errors.append("Windows install script must register the NetPanelDaemon service.")
windows_install_content = windows_install_script.read_text(encoding="utf-8")
if "NetPanelWeb" not in windows_install_content or "NT SERVICE\\NetPanelWeb" not in windows_install_content or "icacls.exe" not in windows_install_content:
    errors.append("Windows install script must register the restricted NetPanelWeb virtual service account.")
if "ArtifactRoot" not in windows_install_content or "Copy-Item" not in windows_install_content:
    errors.append("Windows install script must copy published daemon/web/worker artifacts into the install prefix.")
if "Copy-WorkerBesideDaemon" not in windows_install_content or "Worker.Windows.exe" not in windows_install_content:
    errors.append("Windows install script must stage Worker.Windows beside the daemon executable.")
if "Database:Path" not in windows_install_content or "Deployment:ApplicationRoot" not in windows_install_content:
    errors.append("Windows install script must configure daemon database and application root paths.")
if "Caddy:ExecutablePath" not in windows_install_content or "Caddy:ConfigurationPath" not in windows_install_content:
    errors.append("Windows install script must wire Caddy executable and configuration paths for the daemon.")
if not daemon_unit.exists() or "ExecStart=__PREFIX__/daemon/Supervisor.Daemon" not in daemon_unit.read_text(encoding="utf-8"):
    errors.append("systemd unit template must launch Supervisor.Daemon from the install prefix.")
if "Type=notify" not in daemon_unit.read_text(encoding="utf-8"):
    errors.append("systemd unit template must wait for daemon readiness notification.")
if "restorecon" not in install_script.read_text(encoding="utf-8"):
    errors.append("Linux install script must include SELinux restorecon guidance.")
if "groupadd --system" not in install_script.read_text(encoding="utf-8") or "-m 0750" not in install_script.read_text(encoding="utf-8"):
    errors.append("Linux install script must provision a restricted IPC group and runtime directory.")
if "master.key" not in install_script.read_text(encoding="utf-8") or "master.key" not in windows_install_script.read_text(encoding="utf-8"):
    errors.append("Install scripts must provision the master key outside SQLite.")

if errors:
    print("\n".join(errors))
    sys.exit(1)

print("Deployment security configuration validated.")
