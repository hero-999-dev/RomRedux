# Runs the app's computer scan without the window and prints the candidates.
# With -SaveTo the result is also written into that memory file, as the window's own scan would do.
#   pwsh -File tools\Scan.ps1 [-Dll path\to\RomRedux.dll] [-Memory path\to\memory.json] [-SaveTo path\to\memory.json]
param([string]$Dll, [string]$Memory, [string]$SaveTo)
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot -Parent
if (-not $Dll) { $Dll = "$project\app\RomRedux.dll" }
if (-not $Memory) { $Memory = "$project\app\memory.json" }

# A copy is loaded, so the scan never locks the app's own dll.
$copy = Join-Path $env:TEMP "romredux-scan-$PID"
New-Item -ItemType Directory -Force $copy | Out-Null
Copy-Item $Dll $copy
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -Path "$copy\RomRedux.dll"
[Globalization.CultureInfo]::CurrentCulture = [RomRedux.Fmt]::Tr

$mem = [RomRedux.Memory]::Load($Memory)
$engine = [RomRedux.Engine]::new($mem.Excluded)
$watch = [Diagnostics.Stopwatch]::StartNew()
$found = $engine.Suggest([Threading.CancellationToken]::None, $null)
$watch.Stop()

"{0:N0} files looked at in {1}, {2} candidates, estimated total {3}" -f $engine.ScannedFiles, [RomRedux.Fmt]::Duration($watch.Elapsed), $found.Count,
    [RomRedux.Fmt]::Bytes(($found | Measure-Object EstimatedGain -Sum).Sum)
$found | ForEach-Object {
    [pscustomobject]@{
        Gain         = [RomRedux.Fmt]::Bytes($_.EstimatedGain)
        Size         = [RomRedux.Fmt]::Bytes($_.Logical)
        Compressible = [RomRedux.Fmt]::Bytes($_.Compressible)
        Recent       = [RomRedux.Fmt]::Percent($_.RecentBytes, $_.Logical)
        Path         = $_.Path
    }
} | Format-Table -AutoSize | Out-String -Width 220

if ($SaveTo) {
    $target = [RomRedux.Memory]::Load($SaveTo)
    $target.Suggestions = $found
    $target.ScanDate = Get-Date
    "Saved to ${SaveTo}: $($target.Save())"
}
