<#
.SYNOPSIS
  Registers (or removes) the Fetchly native messaging host for Chrome, Edge and Brave. Per-user only (HKCU), no admin needed.
.EXAMPLE
  .\scripts\register-native-host.ps1
  .\scripts\register-native-host.ps1 -Uninstall
#>
[CmdletBinding()]
param(
    [string]$HostPath,
    [string]$ExtensionId,
    [switch]$Uninstall
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$hostName = 'com.fetchly.nativehost'
$root = Split-Path -Parent $PSScriptRoot
if (-not $HostPath) {
    $HostPath = Join-Path $root 'artifacts\Fetchly.NativeHost.exe'
    if (-not (Test-Path $HostPath)) { $HostPath = Join-Path $PSScriptRoot 'Fetchly.NativeHost.exe' }   # installed layout
}
if (-not $ExtensionId) {
    $idFile = Join-Path $root 'src\DownloadManager.Extension\extension-id.txt'
    if (-not (Test-Path $idFile)) { $idFile = Join-Path $root 'artifacts\extension\extension-id.txt' }
    if (-not (Test-Path $idFile)) { $idFile = Join-Path $PSScriptRoot 'extension\extension-id.txt' }   # installed layout
    $ExtensionId = (Get-Content $idFile -Raw).Trim()
}

$manifestDir  = Join-Path $env:LOCALAPPDATA 'Fetchly\NativeMessaging'
$manifestPath = Join-Path $manifestDir "$hostName.json"

# Browser name -> registry key under HKCU. Chrome, Edge and Brave all read these.
$keys = [ordered]@{
    'Chrome' = "HKCU:\Software\Google\Chrome\NativeMessagingHosts\$hostName"
    'Edge'   = "HKCU:\Software\Microsoft\Edge\NativeMessagingHosts\$hostName"
    'Brave'  = "HKCU:\Software\BraveSoftware\Brave-Browser\NativeMessagingHosts\$hostName"
}

if ($Uninstall) {
    foreach ($name in $keys.Keys) {
        if (Test-Path $keys[$name]) { Remove-Item $keys[$name] -Recurse -Force; Write-Host "Removed registration for $name" }
    }
    if (Test-Path $manifestPath) { Remove-Item $manifestPath -Force; Write-Host "Removed $manifestPath" }
    return
}

if ($ExtensionId -notmatch '^[a-p]{32}$') { throw "Invalid extension ID '$ExtensionId'." }
if (-not (Test-Path $HostPath)) {
    throw "Native host not found at $HostPath. Run scripts\build-exe.ps1 first (or pass -HostPath)."
}

New-Item -ItemType Directory -Force -Path $manifestDir | Out-Null
$manifest = [ordered]@{
    name            = $hostName
    description     = 'Fetchly native messaging host'
    path            = (Resolve-Path $HostPath).Path
    type            = 'stdio'
    allowed_origins = @("chrome-extension://$ExtensionId/")
}
$manifest | ConvertTo-Json | Set-Content -Path $manifestPath -Encoding UTF8

foreach ($name in $keys.Keys) {
    New-Item -Path $keys[$name] -Force | Out-Null
    Set-ItemProperty -Path $keys[$name] -Name '(default)' -Value $manifestPath
    Write-Host "Registered for $name"
}
Write-Host "`nManifest: $manifestPath"
Write-Host "Allowed extension: $ExtensionId"
