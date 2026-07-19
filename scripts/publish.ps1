[CmdletBinding()]
param(
    [ValidateSet('linux-x64', 'linux-arm64', 'win-x64', 'win-arm64')]
    [string[]]$RuntimeIdentifiers = @('linux-x64', 'linux-arm64', 'win-x64', 'win-arm64'),
    [string]$Configuration = 'Release',
    [string]$OutputRoot = 'artifacts/publish'
)

$ErrorActionPreference = 'Stop'
$projects = @('src/Supervisor.Daemon/Supervisor.Daemon.csproj', 'src/Web/Web.csproj', 'src/Worker.Windows/Worker.Windows.csproj')

foreach ($rid in $RuntimeIdentifiers) {
    foreach ($project in $projects) {
        if ($project -like '*Worker.Windows*' -and -not $rid.StartsWith('win-')) {
            continue
        }

        $name = [System.IO.Path]::GetFileNameWithoutExtension($project)
        $output = Join-Path $OutputRoot "$rid/$name"
        dotnet publish $project --configuration $Configuration --runtime $rid --self-contained true --output $output
        if ($LASTEXITCODE -ne 0) {
            throw "Publish failed for $project ($rid)."
        }
    }

    $manifestPath = Join-Path $OutputRoot "$rid/SHA256SUMS"
    Get-ChildItem -Path (Join-Path $OutputRoot $rid) -File -Recurse |
        Where-Object { $_.FullName -ne (Join-Path (Get-Location) $manifestPath) } |
        Sort-Object FullName |
        ForEach-Object {
            $hash = (Get-FileHash -Path $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
            $relativePath = $_.FullName.Substring((Join-Path (Get-Location) $OutputRoot).Length).TrimStart('\', '/')
            "$hash  $relativePath"
        } | Set-Content -Path $manifestPath -Encoding utf8
}
