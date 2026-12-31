<#
.SYNOPSIS
  Puts screenshots of test runs side by side in one picture (two columns), with the run and file name on each.
.EXAMPLE
  tools\Join-Shots.ps1 -Out out\sheet.png out\runs\ram\ram-BMP2-10.png out\runs\ram-vanilla\ram-BMP2-10.png
#>
[CmdletBinding(PositionalBinding = $false)]
param([Parameter(Mandatory)][string]$Out, [Parameter(Mandatory, Position = 0, ValueFromRemainingArguments)][string[]]$Files, [int]$Width = 960)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$h = [int]($Width * 9 / 16); $cols = [Math]::Min(2, $Files.Count); $rows = [Math]::Ceiling($Files.Count / 2)
$sheet = New-Object Drawing.Bitmap ($Width * $cols), ($h * $rows)
$g = [Drawing.Graphics]::FromImage($sheet); $g.InterpolationMode = 'HighQualityBicubic'; $font = New-Object Drawing.Font 'Segoe UI', 14
for ($i = 0; $i -lt $Files.Count; $i++) {
    $f = (Resolve-Path $Files[$i]).Path; $img = [Drawing.Image]::FromFile($f); $x = ($i % 2) * $Width; $y = [Math]::Floor($i / 2) * $h
    $g.DrawImage($img, $x, $y, $Width, $h); $img.Dispose()
    $label = (Split-Path (Split-Path $f) -Leaf) + ' / ' + (Split-Path $f -Leaf)
    $g.FillRectangle([Drawing.Brushes]::Black, $x, $y, $g.MeasureString($label, $font).Width, 28); $g.DrawString($label, $font, [Drawing.Brushes]::White, $x, $y)
}
$g.Dispose(); $sheet.Save([IO.Path]::GetFullPath((Join-Path (Get-Location) $Out)), [Drawing.Imaging.ImageFormat]::Png); $sheet.Dispose()
