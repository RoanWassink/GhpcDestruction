<#
.SYNOPSIS
  Runs one or more test scenarios in the real game, without a window and without sound, side by side.
  Every run gets its own MelonLoader directory (out\beds\<n>); the game's own Mods folder is not used.
  The campaign save is backed up before and checked afterwards, registry settings are restored.
.EXAMPLE
  tools\Run-GameTest.ps1                                    # all scenarios with the mod
  tools\Run-GameTest.ps1 -Compare                           # the same, plus each scenario without the mod
  tools\Run-GameTest.ps1 -Scenario battle -Compare -Window   # frame times: one run at a time, in a real window
  tools\Run-GameTest.ps1 -Scenario first -Compare -Repeat 3   # stability: the same run several times, with and without the mod
  tools\Run-GameTest.ps1 -Scenario dart,near72 -Winter -Suffix _snow   # the same tests in snow
  tools\Run-GameTest.ps1 -Scenario ram -ExtraMods 'X:\...\Mods\PactIncreasedLethality.dll'
  tools\Run-GameTest.ps1 -Scenario battle -Compare -Suffix _old -ModFile out\install-backup\<time>.dll   # an earlier build, to compare speed
.NOTES
  Results: out\runs\<scenario>[-vanilla]\ (report.txt, melon.log, player.log, *.png). Exit code 1 when a scenario fails.
#>
param(
    [string[]]$Scenario = @('dart', 'artillery', 'missile', 'ram', 'loose', 'loose2', 'barrel', 'barrel2', 'pass', 'through', 'through2', 'near72', 'freecam', 'wheels', 'wheels3', 'wheels4', 'wheels5', 'tracks', 'tracks2', 'corner', 'redraw'),
    [switch]$Compare,
    [switch]$NoMod,
    [string]$Mission = 'TankRange01_Scene,TR01_M1_Range',
    [string]$GhpcDir = 'E:\SteamLibrary\steamapps\common\Gunner HEAT PC\Bin',
    [string[]]$ExtraMods = @(),
    [string]$ModFile = '',
    [string]$Suffix = '',
    [switch]$Window,
    [switch]$Winter,
    [int]$Repeat = 1,
    [int]$TimeoutSec = 150,
    [int]$MaxParallel = 3
)
$ErrorActionPreference = 'Stop'
# Frame times mean nothing while other games compete for the processor.
if ($Window -or ($Scenario -join ',') -match 'battle') { $MaxParallel = 1 }
$root = Split-Path $PSScriptRoot -Parent
if (-not $ModFile) { $ModFile = "$root\src\GhpcDestruction\bin\Release\net472\GhpcDestruction.dll" }
# Two tests that start together would write in each other's test directories. The second one waits for its turn.
$turn = New-Object System.Threading.Mutex($false, 'GhpcGameTest')
try { if (-not $turn.WaitOne(0)) { 'another test is running, waiting for it'; if (-not $turn.WaitOne(600000)) { throw 'The other test did not finish within ten minutes.' } } } catch [System.Threading.AbandonedMutexException] { }
trap { try { $turn.ReleaseMutex() } catch { }; break }
# The last game of an earlier test may still be closing.
for ($i = 0; $i -lt 20 -and (Get-Process GHPC -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 500 }
if (Get-Process GHPC -ErrorAction SilentlyContinue) { throw 'GHPC is already running. Close it first; this script never stops a game it did not start.' }

$saveDir = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'My Games\GHPC\Data'
$saveBackup = & "$PSScriptRoot\Backup-Save.ps1" -SaveDir $saveDir
$reg = 'HKCU\Software\Radian Simulations LLC\GHPC'
$regBackup = Join-Path $root 'out\playerprefs.reg'
New-Item -ItemType Directory -Force "$root\out" | Out-Null
cmd.exe /c "reg export `"$reg`" `"$regBackup`" /y >nul 2>nul"

$jobs = @()
# -File passes "a,b" as one string.
foreach ($i in 1..$Repeat) { foreach ($s in ($Scenario -split ',')) {
    $nr = if ($Repeat -gt 1) { "-$i" } else { '' }
    if (-not $NoMod) { $jobs += @{ Scenario = $s; Name = "$s$Suffix$nr"; Mod = $true } }
    if ($NoMod -or $Compare) { $jobs += @{ Scenario = $s; Name = "$s-vanilla$Suffix$nr"; Mod = $false } }
} }
$queue = New-Object System.Collections.Queue; $jobs | ForEach-Object { $queue.Enqueue($_) }
$free = New-Object System.Collections.Queue; 1..$MaxParallel | ForEach-Object { $free.Enqueue($_) }
$running = @(); $clock = [Diagnostics.Stopwatch]::StartNew()

function Start-Run($job, [int]$slot) {
    $bed = Join-Path $root "out\beds\$slot"; $run = Join-Path $root "out\runs\$($job.Name)"
    New-Item -ItemType Directory -Force $bed, "$bed\Mods", "$bed\Plugins", "$bed\UserLibs", "$bed\UserData", $run | Out-Null
    if (-not (Test-Path "$bed\MelonLoader\net35\MelonLoader.dll")) { Copy-Item "$GhpcDir\MelonLoader" $bed -Recurse -Force }
    Get-ChildItem "$bed\Mods" | Remove-Item -Force -Recurse
    Get-ChildItem "$bed\UserData" -File | Remove-Item -Force
    Get-ChildItem $run -File | Remove-Item -Force
    Copy-Item "$root\tests\GameTest\bin\Release\net472\GhpcDestruction.GameTest.dll" "$bed\Mods"
    if ($job.Mod) { Copy-Item $ModFile "$bed\Mods\GhpcDestruction.dll" }
    foreach ($m in $ExtraMods) { Copy-Item $m "$bed\Mods" -Recurse }
    $env:GHPC_TEST_OUT = $run; $env:GHPC_TEST_SCENARIO = $job.Scenario; $env:GHPC_TEST_MISSION = $Mission; $env:GHPC_TEST_WINTER = [string][int][bool]$Winter
    [string[]]$show = if ($Window) { '-screen-fullscreen', '0', '-screen-width', '1920', '-screen-height', '1080' } else { '-batchmode' }
    # A game that just stopped can hold its log a moment longer.
    for ($try = 0; (Test-Path "$bed\MelonLoader\Latest.log"); $try++) { try { Remove-Item "$bed\MelonLoader\Latest.log" -Force } catch { if ($try -ge 20) { throw }; Start-Sleep -Milliseconds 250 } }
    $p = Start-Process "$GhpcDir\GHPC.exe" -WorkingDirectory $GhpcDir -PassThru -WindowStyle $(if ($Window) { 'Normal' } else { 'Hidden' }) -ArgumentList ($show + @(
        "--melonloader.basedir=$bed", '--melonloader.hideconsole', '-logFile', "`"$run\player.log`""))
    $null = $p.Handle
    @{ P = $p; Job = $job; Slot = $slot; Bed = $bed; Run = $run; Start = $clock.Elapsed.TotalSeconds; Peak = 0 }
}

$bad = 0
try {
    while ($queue.Count -or $running.Count) {
        while ($queue.Count -and $free.Count) { $running += Start-Run $queue.Dequeue() $free.Dequeue() }
        Start-Sleep -Milliseconds 500
        foreach ($r in @($running)) {
            $took = $clock.Elapsed.TotalSeconds - $r.Start
            if (-not $r.P.HasExited) {
                $r.P.Refresh(); $r.Peak = [Math]::Max($r.Peak, $r.P.WorkingSet64 / 1GB)
                # No log means the game did not take the test directory: it runs with the player's own mods and sound. Stop it at once.
                $lost = $took -gt 15 -and -not (Test-Path "$($r.Bed)\MelonLoader\Latest.log")
                if ($took -lt $TimeoutSec -and -not $lost) { continue }
                Stop-Process -Id $r.P.Id -Force; $null = $r.P.WaitForExit(5000)
            }
            if (Test-Path "$($r.Bed)\MelonLoader\Latest.log") { Copy-Item "$($r.Bed)\MelonLoader\Latest.log" "$($r.Run)\melon.log" -Force }
            $res = if (Test-Path "$($r.Run)\result.txt") { Get-Content "$($r.Run)\result.txt" } else { @('99', 'no result (timeout or crash)') }
            $errors = @(Select-String -Path "$($r.Run)\melon.log" -Pattern '\[GHPC_Destruction\].*(error|exception)' -ErrorAction SilentlyContinue).Count
            # Unity itself reports a mesh that came out wrong.
            $errors += @(Select-String -Path "$($r.Run)\player.log" -Pattern "\(damaged\)'" -ErrorAction SilentlyContinue).Count
            if ($res[0] -ne '0' -or $errors) { $bad++ }
            '{0,-22} {1,-5} {2,4:0} s {3,5:0.0} GB  mod errors: {4}  {5}' -f $r.Job.Name, $(if ($res[0] -eq '0' -and -not $errors) { 'OK' } else { 'FAIL' }), $took, $r.Peak, $errors, (($res | Select-Object -Skip 1) -join ' ').Substring(0, [Math]::Min(400, (($res | Select-Object -Skip 1) -join ' ').Length))
            $free.Enqueue($r.Slot); $running = @($running | Where-Object { $_.P.Id -ne $r.P.Id })
        }
    }
} finally {
    foreach ($r in $running) { if (-not $r.P.HasExited) { Stop-Process -Id $r.P.Id -Force } }
    if (Test-Path $regBackup) { cmd.exe /c "reg import `"$regBackup`" >nul 2>nul" }
    foreach ($f in Get-ChildItem "$saveBackup\Data" -File -Recurse) {
        $live = Join-Path $saveDir $f.FullName.Substring("$saveBackup\Data\".Length)
        if (-not (Test-Path $live) -or (Get-FileHash $live).Hash -ne (Get-FileHash $f.FullName).Hash) { Copy-Item $f.FullName $live -Force; "RESTORED save file $($f.Name)" }
    }
}
$turn.ReleaseMutex()
"all runs done in $([int]$clock.Elapsed.TotalSeconds) s"
exit [int]($bad -gt 0)
