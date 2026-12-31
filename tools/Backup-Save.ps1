<#
.SYNOPSIS
  Copies the player's campaign save (Documents\My Games\GHPC\Data) and the game's registry settings to saves-backup\<time>.
  Skips the copy when the newest backup already holds the same files. Never writes to the save itself.
.OUTPUTS
  Path of the backup that matches the current save.
#>
param([string]$SaveDir = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'My Games\GHPC\Data'))
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$store = Join-Path $root 'saves-backup'
function Get-Fingerprint([string]$dir) {
    (Get-ChildItem $dir -File -Recurse | Sort-Object FullName | ForEach-Object { $_.FullName.Substring($dir.Length) + '=' + (Get-FileHash $_.FullName -Algorithm SHA256).Hash }) -join "`n"
}
if (-not (Test-Path $SaveDir)) { throw "No save folder at $SaveDir" }
$SaveDir = (Resolve-Path $SaveDir).Path
$now = Get-Fingerprint $SaveDir
$last = Get-ChildItem $store -Directory -ErrorAction SilentlyContinue | Sort-Object Name | Select-Object -Last 1
if ($last -and (Get-Fingerprint (Join-Path $last.FullName 'Data')) -eq $now) { return $last.FullName }
$dest = Join-Path $store (Get-Date -Format 'yyyyMMdd-HHmmss')
New-Item -ItemType Directory -Force $dest | Out-Null
Copy-Item $SaveDir (Join-Path $dest 'Data') -Recurse
if ((Get-Fingerprint (Join-Path $dest 'Data')) -ne $now) { throw "Backup in $dest does not match the save" }
cmd.exe /c "reg export `"HKCU\Software\Radian Simulations LLC\GHPC`" `"$dest\registry.reg`" /y >nul 2>nul"
$dest
