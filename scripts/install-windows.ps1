[CmdletBinding()]
param(
    [string]$ArtifactRoot = '',
    [string]$InstallRoot = 'C:/Program Files/NetPanel',
    [string]$ConfigRoot = 'C:/ProgramData/NetPanel/config',
    [string]$DataRoot = 'C:/ProgramData/NetPanel/data',
    [string]$RunRoot = 'C:/ProgramData/NetPanel/run',
    [string]$LogsRoot = 'C:/ProgramData/NetPanel/logs',
    [string]$AdminUsername = 'admin',
    [string]$AdminPasswordHash = 'AQAAAAIAAYagAAAAELae45rlWHVdyfctSrInxxUD/P8uw5luOWh2nTVcOfRCNpjn/Mj3gsRgjKbaR7EOxw==',
    [string]$WebListenUrls = 'http://127.0.0.1:8443'
)

$ErrorActionPreference = 'Stop'

function Resolve-ArtifactRoot([string]$root) {
    if (-not [string]::IsNullOrWhiteSpace($root)) {
        return (Resolve-Path -LiteralPath $root).Path
    }

    $candidates = @(
        (Join-Path (Get-Location) 'artifacts/publish/win-x64'),
        (Join-Path $PSScriptRoot '../artifacts/publish/win-x64')
    )
    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate) {
            return (Resolve-Path -LiteralPath $candidate).Path
        }
    }

    throw 'ArtifactRoot was not provided and artifacts/publish/win-x64 was not found. Publish win-x64 first or pass -ArtifactRoot.'
}

function Copy-PublishTree([string]$source, [string]$destination) {
    if (-not (Test-Path -LiteralPath $source)) {
        throw "Publish directory was not found: $source"
    }

    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    Copy-Item -Path (Join-Path $source '*') -Destination $destination -Recurse -Force
}

function Copy-WorkerBesideDaemon([string]$workerSource, [string]$daemonDestination) {
    # Daemon resolves Worker.Windows.exe from AppContext.BaseDirectory.
    # Copy Worker.Windows.* always; copy other worker files only when missing so shared runtime DLLs are not downgraded.
    Get-ChildItem -LiteralPath $workerSource -Recurse -File | ForEach-Object {
        $relative = $_.FullName.Substring($workerSource.Length).TrimStart('\', '/')
        $target = Join-Path $daemonDestination $relative
        $targetDir = Split-Path -Parent $target
        if (-not (Test-Path -LiteralPath $targetDir)) {
            New-Item -ItemType Directory -Path $targetDir -Force | Out-Null
        }

        if ($_.Name.StartsWith('Worker.Windows', [System.StringComparison]::OrdinalIgnoreCase) -or -not (Test-Path -LiteralPath $target)) {
            Copy-Item -LiteralPath $_.FullName -Destination $target -Force
        }
    }
}

$artifactRoot = Resolve-ArtifactRoot $ArtifactRoot
$daemonSource = Join-Path $artifactRoot 'Supervisor.Daemon'
$webSource = Join-Path $artifactRoot 'Web'
$workerSource = Join-Path $artifactRoot 'Worker.Windows'
foreach ($required in @($daemonSource, $webSource, $workerSource)) {
    if (-not (Test-Path -LiteralPath $required)) {
        throw "Required publish payload was not found: $required"
    }
}

$paths = @(
    $InstallRoot,
    "$InstallRoot/daemon",
    "$InstallRoot/web",
    "$InstallRoot/worker",
    "$InstallRoot/apps",
    $ConfigRoot,
    "$ConfigRoot/data-protection",
    $DataRoot,
    $RunRoot,
    $LogsRoot
)
foreach ($path in $paths) {
    New-Item -ItemType Directory -Path $path -Force | Out-Null
}

Copy-PublishTree $daemonSource "$InstallRoot/daemon"
Copy-PublishTree $webSource "$InstallRoot/web"
Copy-PublishTree $workerSource "$InstallRoot/worker"
Copy-WorkerBesideDaemon $workerSource "$InstallRoot/daemon"

$masterKeyPath = Join-Path $ConfigRoot 'master.key'
if (-not (Test-Path -LiteralPath $masterKeyPath)) {
    $bytes = New-Object byte[] 32
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $rng.GetBytes($bytes)
    }
    finally {
        $rng.Dispose()
    }
    [System.IO.File]::WriteAllBytes($masterKeyPath, $bytes)
}

try {
    if (-not [System.Diagnostics.EventLog]::SourceExists('NetPanelWorker')) {
        [System.Diagnostics.EventLog]::CreateEventSource('NetPanelWorker', 'Application')
    }
}
catch {
    Write-Warning 'Skipping NetPanelWorker Event Log source creation in current context.'
}

$webServiceAccount = 'NT SERVICE\NetPanelWeb'
$webExe = Join-Path $InstallRoot 'web/Web.exe'
$daemonExe = Join-Path $InstallRoot 'daemon/Supervisor.Daemon.exe'
$workerExe = Join-Path $InstallRoot 'daemon/Worker.Windows.exe'
if (-not (Test-Path -LiteralPath $daemonExe)) {
    throw "Daemon executable was not installed: $daemonExe"
}
if (-not (Test-Path -LiteralPath $workerExe)) {
    throw "Worker executable was not installed beside daemon: $workerExe"
}

# Recreate services so repeated installs refresh binPath.
foreach ($serviceName in @('NetPanelWeb', 'NetPanelDaemon')) {
    $existing = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
    if ($existing) {
        if ($existing.Status -ne 'Stopped') {
            Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
        }
        sc.exe delete $serviceName | Out-Null
        Start-Sleep -Seconds 1
    }
}

function Invoke-ScCreate([string]$name, [string]$binPath, [string]$objectName = '') {
    # sc.exe quoting is hostile under PowerShell; a one-shot .cmd preserves Program Files quotes.
    $cmdPath = Join-Path ([System.IO.Path]::GetTempPath()) ("netpanel-sc-{0}.cmd" -f $name)
    $line = "sc.exe create $name binPath= `"$binPath`" start= auto"
    if (-not [string]::IsNullOrWhiteSpace($objectName)) {
        $line += " obj= `"$objectName`""
    }
    Set-Content -LiteralPath $cmdPath -Value $line -Encoding Ascii
    try {
        $output = & cmd.exe /c "`"$cmdPath`""
        if ($LASTEXITCODE -ne 0) {
            throw ("Failed to create service {0} (sc exit {1}): {2}" -f $name, $LASTEXITCODE, ($output -join ' '))
        }
    }
    finally {
        Remove-Item -LiteralPath $cmdPath -Force -ErrorAction SilentlyContinue
    }
}

if (Test-Path -LiteralPath $webExe) {
    if ([string]::IsNullOrWhiteSpace($AdminPasswordHash)) {
        Write-Warning 'Web service registration skipped: pass -AdminPasswordHash (Identity PasswordHasher AQAAAA...).'
    }
    elseif (-not $AdminPasswordHash.StartsWith('AQAAAA', [System.StringComparison]::Ordinal)) {
        throw 'AdminPasswordHash must be an ASP.NET Identity PasswordHasher value starting with AQAAAA.'
    }
    else {
        # Inside the .cmd: binPath= " "C:\...\Web.exe" --arg="value" "
        $webBinPath = '\"{0}\" --Web:DataProtectionKeyPath=\"{1}\" --Web:Admin:Username=\"{2}\" --Web:Admin:PasswordHash=\"{3}\" --Web:ListenUrls=\"{4}\"' -f $webExe, (Join-Path $ConfigRoot 'data-protection'), $AdminUsername, $AdminPasswordHash, $WebListenUrls
        Invoke-ScCreate -name 'NetPanelWeb' -binPath $webBinPath -objectName $webServiceAccount
        sc.exe failure NetPanelWeb reset= 0 actions= restart/5000 | Out-Null
        icacls.exe (Join-Path $ConfigRoot 'data-protection') /grant "${webServiceAccount}:(OI)(CI)M" | Out-Null
    }
}

$caddyExe = Join-Path $InstallRoot 'caddy/caddy.exe'
$caddyFile = Join-Path $InstallRoot 'caddy/Caddyfile'
$caddyDir = Split-Path -Parent $caddyFile
if (-not (Test-Path -LiteralPath $caddyDir)) {
    New-Item -ItemType Directory -Path $caddyDir -Force | Out-Null
}
if (-not (Test-Path -LiteralPath $caddyFile)) {
    Set-Content -LiteralPath $caddyFile -Value "# NetPanel Caddyfile managed by daemon`r`n" -Encoding utf8
}
# ponytail: optional portable caddy beside install root; fall back to PATH name "caddy".
$caddyPathForDaemon = if (Test-Path -LiteralPath $caddyExe) { $caddyExe } else { 'caddy' }
$daemonBinPath = '\"{0}\" --Ipc:AllowNetPanelWebService=true --Database:Path=\"{1}\" --Deployment:ApplicationRoot=\"{2}\" --Caddy:ExecutablePath=\"{3}\" --Caddy:ConfigurationPath=\"{4}\"' -f $daemonExe, (Join-Path $DataRoot 'netpanel.db'), (Join-Path $InstallRoot 'apps'), $caddyPathForDaemon, $caddyFile
Invoke-ScCreate -name 'NetPanelDaemon' -binPath $daemonBinPath
sc.exe failure NetPanelDaemon reset= 0 actions= restart/5000 | Out-Null

Write-Output "NetPanel Windows install prepared from $artifactRoot."
Write-Output "InstallRoot=$InstallRoot"
Write-Output "Database=$DataRoot/netpanel.db"
Write-Output "MasterKey=$masterKeyPath"
