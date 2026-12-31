<#
.SYNOPSIS
  Copies the built mod to the game's Mods folder, after backing up the version that is there. Touches no other mod and no save.
.EXAMPLE
  tools\Install.ps1
  tools\Install.ps1 -Restore      # puts the previous version back, or removes the mod when there was none
#>
param([string]$GhpcDir = 'E:\SteamLibrary\steamapps\common\Gunner HEAT PC\Bin', [switch]$Restore)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (Get-Process GHPC -ErrorAction SilentlyContinue) { throw 'GHPC is running. Close it first.' }
if (-not (Test-Path "$GhpcDir\Mods")) { throw "No Mods folder in $GhpcDir. Is MelonLoader installed?" }
$dll = "$root\src\GhpcDestruction\bin\Release\net472\GhpcDestruction.dll"
$live = "$GhpcDir\Mods\GhpcDestruction.dll"; $store = "$root\out\install-backup"
New-Item -ItemType Directory -Force $store | Out-Null
if ($Restore) {
    $last = Get-ChildItem $store -File | Sort-Object Name | Select-Object -Last 1
    if (-not $last) { throw 'Nothing to restore.' }
    if ($last.Extension -eq '.none') { if (Test-Path $live) { Remove-Item $live }; 'Mod removed; there was no earlier version.' }
    else { Copy-Item $last.FullName $live -Force; "Restored $($last.Name)" }
    Remove-Item $last.FullName
    return
}
if (-not (Test-Path $dll)) { throw 'Build the mod first: dotnet build src\GhpcDestruction -c Release' }
$hash = (Get-FileHash $dll -Algorithm SHA256).Hash
if ((Test-Path $live) -and (Get-FileHash $live -Algorithm SHA256).Hash -eq $hash) { "Already installed: $hash"; return }
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
if (Test-Path $live) { Copy-Item $live "$store\$stamp.dll" } else { New-Item -ItemType File "$store\$stamp.none" | Out-Null }
Copy-Item $dll $live -Force
if ((Get-FileHash $live -Algorithm SHA256).Hash -ne $hash) { throw 'The installed file does not match the build.' }
"Installed $((Get-Item $live).VersionInfo.FileVersion) to $live"
"SHA-256 $hash"
