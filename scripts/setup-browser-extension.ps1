# Fetchly browser-extension setup helper
[CmdletBinding()]
param(
    [ValidateSet('auto','edge','chrome','brave')]
    [string]$Browser = 'auto',
    [string]$ExtensionPath = (Join-Path $PSScriptRoot 'extension')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-BrowserCandidates {
    $programFilesX86 = [Environment]::GetEnvironmentVariable('ProgramFiles(x86)')
    @{
        edge = @(
            (Join-Path $env:ProgramFiles 'Microsoft\Edge\Application\msedge.exe'),
            (Join-Path $programFilesX86 'Microsoft\Edge\Application\msedge.exe')
        )
        chrome = @(
            (Join-Path $env:ProgramFiles 'Google\Chrome\Application\chrome.exe'),
            (Join-Path $programFilesX86 'Google\Chrome\Application\chrome.exe'),
            (Join-Path $env:LOCALAPPDATA 'Google\Chrome\Application\chrome.exe')
        )
        brave = @(
            (Join-Path $env:ProgramFiles 'BraveSoftware\Brave-Browser\Application\brave.exe'),
            (Join-Path $programFilesX86 'BraveSoftware\Brave-Browser\Application\brave.exe'),
            (Join-Path $env:LOCALAPPDATA 'BraveSoftware\Brave-Browser\Application\brave.exe')
        )
    }
}

function Get-DefaultBrowserName {
    try {
        $progId = (Get-ItemPropertyValue -Path 'HKCU:\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice' -Name 'ProgId' -ErrorAction Stop).ToLowerInvariant()
        switch -Regex ($progId) {
            '^mse?dgehtm' { return 'edge' }
            '^chromehtml' { return 'chrome' }
            '^bravehtml' { return 'brave' }
        }
    } catch { }
    return $null
}

function Get-Browser {
    param([string]$Name)
    $candidates = Get-BrowserCandidates
    if ($Name -ne 'auto') {
        foreach ($path in $candidates[$Name]) {
            if ($path -and (Test-Path $path)) { return @{ Name = $Name; Path = $path } }
        }
        return $null
    }
    $defaultName = Get-DefaultBrowserName
    if ($defaultName) {
        foreach ($path in $candidates[$defaultName]) {
            if ($path -and (Test-Path $path)) { return @{ Name = $defaultName; Path = $path } }
        }
    }
    foreach ($name in 'edge','chrome','brave') {
        foreach ($path in $candidates[$name]) {
            if ($path -and (Test-Path $path)) { return @{ Name = $name; Path = $path } }
        }
    }
    return $null
}

if (-not (Test-Path $ExtensionPath)) { Write-Warning "Fetchly extension folder was not found: $ExtensionPath"; exit 0 }
$browserInfo = Get-Browser -Name $Browser
if (-not $browserInfo) { Write-Warning 'No supported Chromium browser was detected.'; Write-Host "Fetchly extension folder: $ExtensionPath"; exit 0 }
$managementUrl = switch ($browserInfo.Name) {
    'edge' { 'edge://extensions/' }
    'chrome' { 'chrome://extensions/' }
    'brave' { 'brave://extensions/' }
}

Write-Host "Fetchly is installed." -ForegroundColor Green
Write-Host "Opening $($browserInfo.Name) extension manager..."
Start-Process -FilePath $browserInfo.Path -ArgumentList $managementUrl
Write-Host 'Opening the Fetchly extension folder...'
Start-Process -FilePath explorer.exe -ArgumentList ('/select,' + $ExtensionPath)
Write-Host ''
Write-Host 'One-time browser setup:' -ForegroundColor Cyan
Write-Host '  1. Turn on Developer mode.'
Write-Host '  2. Click Load unpacked.'
Write-Host '  3. Select the highlighted Fetchly extension folder.'
Write-Host '  4. Open the Extensions menu and pin Fetchly if you want it on the toolbar.'
Write-Host ''
Write-Host 'Native messaging is already registered for Chrome, Edge and Brave.'
