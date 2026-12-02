# Fetchly browser-extension setup helper
[CmdletBinding()]
param(
    [ValidateSet('auto','edge','chrome','brave')]
    [string]$Browser = 'auto',
    [string]$ExtensionPath = (Join-Path $PSScriptRoot 'extension')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$extensionId = 'cbafdifjimnbobpngmfljjlhnaklfkpe'
$edgeStoreUpdateUrl = 'https://edge.microsoft.com/extensionwebstorebase/v1/crx'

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

if (-not (Test-Path $ExtensionPath)) {
    Write-Warning "Fetchly extension folder was not found: $ExtensionPath"
    exit 0
}

$browserInfo = Get-Browser -Name $Browser
if (-not $browserInfo) {
    Write-Warning 'No supported Chromium browser was detected.'
    exit 0
}

if ($browserInfo.Name -eq 'edge') {
    # The installer registers this same entry in HKLM. Keep the script usable
    # for portable/manual installs too.
    $regPath = 'HKLM:\Software\Microsoft\Edge\Extensions\' + $extensionId
    try {
        if (-not (Test-Path $regPath)) { New-Item -Path $regPath -Force | Out-Null }
        New-ItemProperty -Path $regPath -Name 'update_url' -Value $edgeStoreUpdateUrl -PropertyType String -Force | Out-Null
        Write-Host "Fetchly Edge extension registration is installed." -ForegroundColor Green
        Write-Host "Edge will install/update Fetchly from Microsoft Edge Add-ons."
    } catch {
        Write-Warning "Could not register the Edge extension automatically. Run this installer as administrator. Error: $($_.Exception.Message)"
    }

    Start-Process -FilePath $browserInfo.Path -ArgumentList 'edge://extensions/'
    exit 0
}

Write-Host "Fetchly native messaging is already registered for Chrome, Edge and Brave." -ForegroundColor Green
Write-Host "For $($browserInfo.Name), the extension is currently distributed as an unpacked developer extension."
Start-Process -FilePath $browserInfo.Path -ArgumentList "$($browserInfo.Name)://extensions/"
