<#
.SYNOPSIS
  Opens the supported browser extension installation flow after Fetchly is installed.

  Fetchly cannot silently install or pin an unpacked extension in a normal consumer
  browser. This helper opens the browser's extension-management page and the installed
  extension folder so the user can load it once. Native messaging is registered separately.
#>
[CmdletBinding()]
param(
    [ValidateSet('auto','edge','chrome','brave')]
    [string]$Browser = 'auto',
    [string]$ExtensionPath = (Join-Path $PSScriptRoot 'extension')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-Browser {
    param([string]$Name)
    $candidates = [ordered]@{
        edge = @((Join-Path $env:ProgramFiles 'Microsoft\Edge\Application\msedge.exe'), (Join-Path ${env:ProgramFiles(x86)} 'Microsoft\Edge\Application\msedge.exe'))
        chrome = @((Join-Path $env:ProgramFiles 'Google\Chrome\Application\chrome.exe'), (Join-Path ${env:ProgramFiles(x86)} 'Google\Chrome\Application\chrome.exe'), (Join-Path $env:LOCALAPPDATA 'Google\Chrome\Application\chrome.exe'))
        brave = @((Join-Path $env:ProgramFiles 'BraveSoftware\Brave-Browser\Application\brave.exe'), (Join-Path ${env:ProgramFiles(x86)} 'BraveSoftware\Brave-Browser\Application\brave.exe'), (Join-Path $env:LOCALAPPDATA 'BraveSoftware\Brave-Browser\Application\brave.exe'))
    }
    if ($Name -ne 'auto') { foreach ($path in $candidates[$Name]) { if ($path -and (Test-Path $path)) { return @{ Name = $Name; Path = $path } } }; return $null }
    foreach ($name in 'edge','chrome','brave') { foreach ($path in $candidates[$name]) { if ($path -and (Test-Path $path)) { return @{ Name = $name; Path = $path } } } }
    return $null
}

if (-not (Test-Path $ExtensionPath)) { Write-Warning "Fetchly extension folder was not found: $ExtensionPath"; exit 0 }
$browserInfo = Get-Browser -Name $Browser
if (-not $browserInfo) { Write-Warning 'No supported Chromium browser was detected.'; Write-Host $ExtensionPath; exit 0 }
$managementUrl = switch ($browserInfo.Name) {
    'edge' { 'edge://extensions/' }
    'chrome' { 'chrome://extensions/' }
    'brave' { 'brave://extensions/' }
}
Write-Host "Opening $($browserInfo.Name) extension manager..."
Start-Process -FilePath $browserInfo.Path -ArgumentList $managementUrl
Write-Host "Opening the Fetchly extension folder..."
Start-Process -FilePath explorer.exe -ArgumentList "/select,`"$ExtensionPath`""
Write-Host ""
Write-Host "Fetchly browser integration is ready." -ForegroundColor Green
Write-Host "In the browser: enable Developer mode -> Load unpacked -> select the highlighted extension folder."
Write-Host "After installation, use the extension menu to pin Fetchly to the toolbar."