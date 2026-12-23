# Windows Forms checks with isolated, disposable data. No access to an installed profile.
param([Parameter(Mandatory)][string]$Dll)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$env:ROMREDUX_LANG = 'tr'
$env:ROMREDUX_DISABLE_UPDATE_CHECK = '1'
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type -Path $Dll
[RomRedux.L]::Use('tr')
[Threading.SynchronizationContext]::SetSynchronizationContext([System.Windows.Forms.WindowsFormsSynchronizationContext]::new())
$root = [IO.Directory]::CreateTempSubdirectory("rr-features-").FullName
$profile = Join-Path $root 'memory.json'
$target = Join-Path $root 'Oyunlar & araçlar'
$folder = [IO.Directory]::CreateDirectory((Join-Path $target 'Paketler')).FullName
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
$checks = 0
function Confirm-RomReduxFeature([bool]$ok, [string]$detail) {
    if (!$ok) { throw $detail }
    $script:checks++
    "UXPASS $detail"
}
function Get-RomReduxControl([string]$key) {
    ,$window.GetType().GetField($key, $flags).GetValue($window)
}
function Invoke-RomReduxMeasure([switch]$Startup) {
    # Each PowerShell DoEvents pump can restore the host's context.
    [Threading.SynchronizationContext]::SetSynchronizationContext([System.Windows.Forms.WindowsFormsSynchronizationContext]::new())
    $clock = [Diagnostics.Stopwatch]::StartNew()
    if ($Startup) { $task = $window.GetType().GetMethod('MeasureAtStartup', $flags).Invoke($window, @()) }
    else {
        $parameters = [object[]]::new(2)
        $parameters[0] = 'measure'
        $parameters[1] = [string[]]@($target)
        $task = $window.GetType().GetMethod('RunAsync', $flags).Invoke($window, $parameters)
    }
    while (!$task.IsCompleted) {
        [Windows.Forms.Application]::DoEvents()
        if ($clock.Elapsed.TotalSeconds -gt 40) { throw 'Measurement timeout' }
        [Threading.Thread]::Sleep(3)
    }
    $null = $task.GetAwaiter().GetResult()
    if (Get-RomReduxControl 'busy') { throw 'Busy after measurement' }
    return $clock.ElapsedMilliseconds
}
function Open-RomReduxFixture {
    $script:window = [RomRedux.MainForm]::new($profile)
    $window.StartPosition = 'Manual'
    $window.Location = [Drawing.Point]::new(-6000, 0)
    $window.Show()
    [Windows.Forms.Application]::DoEvents()
    (Get-RomReduxControl 'tick').Stop()
}

$data = [byte[]]::new(256KB)
[Array]::Fill[byte]($data, 65)
foreach ($n in 1..64) { [IO.File]::WriteAllBytes((Join-Path $folder "$n.bin"), $data) }
$original = Join-Path $folder '1.bin'
$before = (Get-FileHash -LiteralPath $original).Hash
$date = [IO.File]::GetLastWriteTimeUtc($original)
$model = [RomRedux.Memory]::Load($profile)
$model.Targets.Add($target)
$model.Language = 'tr'
if (!$model.Save()) { throw 'Test profile not saved' }
Open-RomReduxFixture
try {
    $auto = Get-RomReduxControl 'autoMeasure'
    (Get-RomReduxControl 'tabs').SelectedIndex = 4
    [Windows.Forms.Application]::DoEvents()
    $offered = $auto.Visible
    (Get-RomReduxControl 'tabs').SelectedIndex = 0
    $null = Invoke-RomReduxMeasure -Startup
    Confirm-RomReduxFeature ($offered -and !$auto.Checked -and (Get-RomReduxControl 'totalSize').Text -eq '–') 'No measurement on default startup'
    $fresh = Invoke-RomReduxMeasure
    Confirm-RomReduxFeature ((Get-RomReduxControl 'totalSize').Text -eq [RomRedux.Fmt]::Bytes(16MB) -and !(Get-RomReduxControl 'recentCheck')) 'First preview measures full selection'
    $auto.Checked = $true
    Confirm-RomReduxFeature ([RomRedux.Memory]::Load($profile).MeasureOnStartup) 'Opt-in written to isolated profile'
    $window.Close()
    Open-RomReduxFixture
    $auto = Get-RomReduxControl 'autoMeasure'
    Confirm-RomReduxFeature ($auto.Checked -and (Get-RomReduxControl 'readingNote').Text -like 'Önceki*' -and
        (Get-RomReduxControl 'targets').Items[0].SubItems[4].Text -like 'Son ölçüm*' -and
        (Get-RomReduxControl 'totalSize').Text -eq [RomRedux.Fmt]::Bytes(16MB)) 'Saved figures marked historical before startup check'
    $repeat = Invoke-RomReduxMeasure -Startup
    Confirm-RomReduxFeature ((Get-RomReduxControl 'recentCheck').Length -gt 0 -and
        (Get-RomReduxControl 'readingNote').Text -like '*önceki tahmin*') 'Verified unchanged estimate in Windows form'
    "MEASURE files=64 bytes=16777216 first_ms=$fresh checked_ms=$repeat"
    $auto.Checked = $false
    $window.Close()
    [IO.File]::WriteAllBytes((Join-Path $folder 'additional.bin'), $data)
    Open-RomReduxFixture
    $null = Invoke-RomReduxMeasure -Startup
    Confirm-RomReduxFeature (!(Get-RomReduxControl 'autoMeasure').Checked -and (Get-RomReduxControl 'readingNote').Text -like 'Önceki*' -and
        (Get-RomReduxControl 'totalSize').Text -eq [RomRedux.Fmt]::Bytes(16MB)) 'Opt-out preserved without unrequested rescan'
    $null = Invoke-RomReduxMeasure
    Confirm-RomReduxFeature (!(Get-RomReduxControl 'recentCheck') -and (Get-RomReduxControl 'totalSize').Text -eq
        [RomRedux.Fmt]::Bytes(16MB + 256KB)) 'Nested edit changes total on next preview'
    $window.Close()
    $model = [RomRedux.Memory]::Load($profile)
    $model.Excluded.Add($folder)
    if (!$model.Save()) { throw 'Protection preference not saved' }
    Open-RomReduxFixture
    Confirm-RomReduxFeature ((Get-RomReduxControl 'totalSize').Text -eq '–' -and !(Get-RomReduxControl 'readingNote').Text) 'Changing exclusions clears historical display'
    $null = Invoke-RomReduxMeasure
    Confirm-RomReduxFeature ((Get-RomReduxControl 'totalSize').Text -eq [RomRedux.Fmt]::Bytes(0) -and
        [RomRedux.Memory]::Load($profile).Excluded.Contains($folder)) 'New exclusion honored during preview'
    $held = [IO.File]::Open($profile, 'Open', 'Read', 'Read')
    try { (Get-RomReduxControl 'autoMeasure').Checked = $true } finally { $held.Dispose() }
    Confirm-RomReduxFeature (!(Get-RomReduxControl 'autoMeasure').Checked -and !(Get-RomReduxControl 'memory').CanProcess -and
        ![RomRedux.Memory]::Load($profile).MeasureOnStartup) 'Failed setting save rolls back and blocks operations'
    Confirm-RomReduxFeature ((Get-FileHash -LiteralPath $original).Hash -eq $before -and [IO.File]::GetLastWriteTimeUtc($original) -eq $date) 'Contents and write time unchanged'
} finally { $window.Dispose() }
"Windows feature checks passed. $checks checks."
