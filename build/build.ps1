<#
.SYNOPSIS
    Builds DesktopSort release artifacts into .\artifacts:
      DesktopSort-<version>-<arch>.exe          portable, self-contained single-file app
      DesktopSort-Setup-<version>-<arch>.msi    per-user installer (no admin rights needed)

.EXAMPLE
    .\build\build.ps1                     # version from the project file, x64 and arm64
    .\build\build.ps1 -Version 1.2.0 -Architectures x64
#>
param(
    [string]   $Version,
    [string[]] $Architectures = @('x64', 'arm64'),
    [string]   $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'DesktopSort\DesktopSort.csproj'
$installer = Join-Path $root 'installer\DesktopSort.Installer.wixproj'
$artifacts = Join-Path $root 'artifacts'

if (-not $Version) {
    $Version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
}
$Version = $Version.TrimStart('v')
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.2.3 (got '$Version')." }
Write-Host "Building DesktopSort $Version for $($Architectures -join ', ')" -ForegroundColor Cyan

if (Test-Path $artifacts) { Remove-Item $artifacts -Recurse -Force }
New-Item -ItemType Directory -Force $artifacts | Out-Null

foreach ($arch in $Architectures) {
    $rid = "win-$arch"
    $publishDir = Join-Path $artifacts "publish\$rid\"

    Write-Host "`n== Portable app ($rid)" -ForegroundColor Cyan
    dotnet publish $project -c $Configuration -r $rid -p:PublishSingleFile=true -p:Version=$Version -o $publishDir
    if ($LASTEXITCODE) { throw "dotnet publish failed for $rid" }
    Copy-Item (Join-Path $publishDir 'DesktopSort.exe') (Join-Path $artifacts "DesktopSort-$Version-$arch.exe")

    Write-Host "`n== Installer ($rid)" -ForegroundColor Cyan
    $msiOut = Join-Path $artifacts "msi\$arch\"
    dotnet build $installer -c $Configuration --no-incremental -p:Platform=$arch -p:ProductVersion=$Version "-p:PublishDir=$publishDir" -o $msiOut
    if ($LASTEXITCODE) { throw "Installer build failed for $arch" }
    Copy-Item (Join-Path $msiOut 'DesktopSort-Setup.msi') (Join-Path $artifacts "DesktopSort-Setup-$Version-$arch.msi")
}

Remove-Item (Join-Path $artifacts 'publish'), (Join-Path $artifacts 'msi') -Recurse -Force
Get-ChildItem $artifacts -File | ForEach-Object {
    $hash = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $($_.Name)"
} | Set-Content (Join-Path $artifacts 'SHA256SUMS.txt')

Write-Host "`nArtifacts:" -ForegroundColor Green
Get-ChildItem $artifacts -File | Format-Table Name, @{ n = 'Size (MB)'; e = { [math]::Round($_.Length / 1MB, 1) } } -AutoSize
