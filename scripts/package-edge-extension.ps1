<#
.SYNOPSIS
  Packages the Fetchly browser extension for Microsoft Edge Add-ons submission.
#>
[CmdletBinding()]
param(
  [string]$Source = (Join-Path $PSScriptRoot '..\src\DownloadManager.Extension'),
  [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\artifacts\installer')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$sourcePath = (Resolve-Path $Source).Path
$manifestPath = Join-Path $sourcePath 'manifest.json'
if (-not (Test-Path $manifestPath)) { throw "manifest.json not found at $manifestPath" }
$manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
if ($manifest.manifest_version -ne 3) { throw 'Fetchly requires a Manifest V3 extension.' }
if ([string]::IsNullOrWhiteSpace($manifest.version)) { throw 'Extension manifest has no version.' }

$idPath = Join-Path $sourcePath 'extension-id.txt'
if (-not (Test-Path $idPath)) { throw 'extension-id.txt is missing.' }
$id = (Get-Content $idPath -Raw).Trim()
if ($id -notmatch '^[a-p]{32}$') { throw "Invalid extension ID: $id" }

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$zip = Join-Path (Resolve-Path $OutputDirectory).Path "Fetchly-$($manifest.version)-edge-extension.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }

$temp = Join-Path ([IO.Path]::GetTempPath()) "fetchly-edge-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $temp | Out-Null
try {
  Copy-Item (Join-Path $sourcePath '*') $temp -Recurse -Force
  Remove-Item (Join-Path $temp 'extension-id.txt') -Force -ErrorAction SilentlyContinue
  Compress-Archive -Path (Join-Path $temp '*') -DestinationPath $zip -CompressionLevel Optimal
} finally {
  if (Test-Path $temp) { Remove-Item $temp -Recurse -Force }
}
Write-Host "Edge package: $zip"
Write-Host "Extension ID:  $id"
