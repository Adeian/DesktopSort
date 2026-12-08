<#
.SYNOPSIS
    Builds DesktopSort release artifacts into .\artifacts:
      DesktopSort-<version>-<arch>.exe          portable, self-contained single-file app
      DesktopSort-Setup-<version>-<arch>.msi    per-user installer (no admin rights needed)

    Code signing is optional. When a certificate is given, DesktopSort.exe is signed before it is packed
    into the installer, and then the .msi itself is signed. Certificate sources, in order:
      -CertificateThumbprint   a code-signing certificate (with private key) in Cert:\CurrentUser\My
      -CertificatePfx          a .pfx file, with -CertificatePassword
      $env:SIGNING_PFX_BASE64  a base64 .pfx, with $env:SIGNING_PFX_PASSWORD (used by the GitHub workflow)

.EXAMPLE
    .\build\build.ps1                     # version from the project file, x64 and arm64
    .\build\build.ps1 -Version 1.2.0 -Architectures x64
    .\build\build.ps1 -CertificateThumbprint 0123456789ABCDEF0123456789ABCDEF01234567
#>
param(
    [string]   $Version,
    [string[]] $Architectures = @('x64', 'arm64'),
    [string]   $Configuration = 'Release',
    [string]   $CertificateThumbprint,
    [string]   $CertificatePfx,
    [securestring] $CertificatePassword,
    [string]   $TimestampUrl = 'http://timestamp.digicert.com'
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

# ---- Code signing setup -------------------------------------------------------------------------------
$tempPfx = $null
if (-not $CertificateThumbprint -and -not $CertificatePfx -and $env:SIGNING_PFX_BASE64) {
    $tempPfx = Join-Path ([IO.Path]::GetTempPath()) "desktopsort-signing-$([guid]::NewGuid()).pfx"
    [IO.File]::WriteAllBytes($tempPfx, [Convert]::FromBase64String($env:SIGNING_PFX_BASE64))
    $CertificatePfx = $tempPfx
    if ($env:SIGNING_PFX_PASSWORD) { $CertificatePassword = ConvertTo-SecureString $env:SIGNING_PFX_PASSWORD -AsPlainText -Force }
}

$signArgs = $null
if ($CertificateThumbprint -or $CertificatePfx) {
    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
        Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
    if (-not $signtool) { throw 'signtool.exe not found. Install the Windows SDK to sign the build.' }

    if ($CertificateThumbprint) {
        $thumb = $CertificateThumbprint -replace '\s', ''
        $cert = Get-Item "Cert:\CurrentUser\My\$thumb" -ErrorAction SilentlyContinue
        if (-not $cert -or -not $cert.HasPrivateKey) { throw "No certificate with a private key and thumbprint $thumb in Cert:\CurrentUser\My." }
        $signArgs = @('/sha1', $thumb, '/s', 'My')
    }
    else {
        $signArgs = @('/f', (Resolve-Path $CertificatePfx).Path)
        if ($CertificatePassword) {
            $signArgs += @('/p', [Net.NetworkCredential]::new('', $CertificatePassword).Password)
        }
    }
    $signArgs += @('/fd', 'sha256', '/d', 'DesktopSort', '/du', 'https://github.com/Adeian/DesktopSort')
    if ($TimestampUrl) { $signArgs += @('/tr', $TimestampUrl, '/td', 'sha256') }
    Write-Host "Signing with $($signtool.FullName)" -ForegroundColor Cyan
}
else {
    Write-Host 'No signing certificate given: the build will be unsigned.' -ForegroundColor Yellow
}

function Invoke-Sign([string] $file) {
    if (-not $signArgs) { return }
    # Timestamp servers occasionally fail; retry a few times before giving up.
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        & $signtool.FullName sign @signArgs $file | Out-Host
        if ($LASTEXITCODE -eq 0) { return }
        Start-Sleep -Seconds (5 * $attempt)
    }
    throw "Signing failed for $file"
}

foreach ($arch in $Architectures) {
    $rid = "win-$arch"
    $publishDir = Join-Path $artifacts "publish\$rid\"

    Write-Host "`n== Portable app ($rid)" -ForegroundColor Cyan
    dotnet publish $project -c $Configuration -r $rid -p:PublishSingleFile=true -p:Version=$Version -o $publishDir
    if ($LASTEXITCODE) { throw "dotnet publish failed for $rid" }
    Invoke-Sign (Join-Path $publishDir 'DesktopSort.exe')   # before it is packed into the installer
    Copy-Item (Join-Path $publishDir 'DesktopSort.exe') (Join-Path $artifacts "DesktopSort-$Version-$arch.exe")

    Write-Host "`n== Installer ($rid)" -ForegroundColor Cyan
    $msiOut = Join-Path $artifacts "msi\$arch\"
    dotnet build $installer -c $Configuration --no-incremental -p:Platform=$arch -p:ProductVersion=$Version "-p:PublishDir=$publishDir" -o $msiOut
    if ($LASTEXITCODE) { throw "Installer build failed for $arch" }
    $msi = Join-Path $artifacts "DesktopSort-Setup-$Version-$arch.msi"
    Copy-Item (Join-Path $msiOut 'DesktopSort-Setup.msi') $msi
    Invoke-Sign $msi
}

if ($tempPfx) { Remove-Item $tempPfx -Force -ErrorAction SilentlyContinue }

Remove-Item (Join-Path $artifacts 'publish'), (Join-Path $artifacts 'msi') -Recurse -Force
Get-ChildItem $artifacts -File | ForEach-Object {
    $hash = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $($_.Name)"
} | Set-Content (Join-Path $artifacts 'SHA256SUMS.txt')

Write-Host "`nArtifacts:" -ForegroundColor Green
Get-ChildItem $artifacts -File | Format-Table Name, @{ n = 'Size (MB)'; e = { [math]::Round($_.Length / 1MB, 1) } } -AutoSize
