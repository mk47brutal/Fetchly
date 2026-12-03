<#
.SYNOPSIS
  Packages the Vexrin browser extension for Microsoft Edge Add-ons submission.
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
if ($manifest.manifest_version -ne 3) { throw 'Vexrin requires a Manifest V3 extension.' }
if ([string]::IsNullOrWhiteSpace($manifest.version)) { throw 'Extension manifest has no version.' }

$idPath = Join-Path $sourcePath 'extension-id.txt'
if (-not (Test-Path $idPath)) { throw 'extension-id.txt is missing.' }
$id = (Get-Content $idPath -Raw).Trim()
if ($id -notmatch '^[a-p]{32}

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$zip = Join-Path (Resolve-Path $OutputDirectory).Path "Vexrin-$($manifest.version)-edge-extension.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }

$temp = Join-Path ([IO.Path]::GetTempPath()) "vexrin-edge-$([guid]::NewGuid().ToString('N'))"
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
) { throw "Invalid extension ID: $id" }

# The manifest key determines the stable Chromium extension ID. Verify that the
# packaged key and checked-in ID agree, so a corrupted public key cannot ship.
if ([string]::IsNullOrWhiteSpace($manifest.key)) { throw 'manifest.json is missing the extension key.' }
try {
  $keyBytes = [Convert]::FromBase64String($manifest.key)
  $hash = [Security.Cryptography.SHA256]::Create().ComputeHash($keyBytes)
  $alphabet = 'abcdefghijklmnop'
  $computedId = -join ($hash[0..15] | ForEach-Object {
    $alphabet[($_ -shr 4) -band 0x0f]
    $alphabet[$_ -band 0x0f]
  })
  if ($computedId -ne $id) {
    throw "Manifest key does not match extension ID. Expected $id but computed $computedId."
  }
} catch {
  throw "Invalid extension key: $($_.Exception.Message)"
}

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$zip = Join-Path (Resolve-Path $OutputDirectory).Path "Vexrin-$($manifest.version)-edge-extension.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }

$temp = Join-Path ([IO.Path]::GetTempPath()) "vexrin-edge-$([guid]::NewGuid().ToString('N'))"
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
