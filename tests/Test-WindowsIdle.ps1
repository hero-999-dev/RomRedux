# Headless WinForms interaction against an isolated, real NTFS profile.
param([Parameter(Mandatory)][string]$Dll,[Parameter(Mandatory)][string]$Folder,
    [ValidateSet('light','dark')][string]$Theme='light',[string]$Pictures,[switch]$LiveIdle)
$ErrorActionPreference = 'Stop'
if (![IO.Path]::IsPathFullyQualified($Folder) -or (Test-Path -LiteralPath $Folder)) { throw 'New test folder required.' }
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type -Path $Dll
Add-Type -TypeDefinition @'
using System;
using System.Threading.Tasks;
public static class IdleSignalFixture {
    public static Func<Task<TimeSpan?>> Quiet => () => Task.FromResult<TimeSpan?>(TimeSpan.FromMinutes(31));
}
'@
[Windows.Forms.Application]::EnableVisualStyles()
$null = [Windows.Forms.Application]::SetHighDpiMode('SystemAware')
$assembly = [RomRedux.MainForm].Assembly
$assembly.GetType('RomRedux.Theme').GetMethod('Use').Invoke($null,@($Theme))
$env:ROMREDUX_DISABLE_UPDATE_CHECK = '1'
$env:ROMREDUX_LANG = 'tr'
$flags = [Reflection.BindingFlags]'Instance,NonPublic,Public'
$profile = Join-Path $Folder 'profile/memory.json'
$targets = [string[]]@('Oyunlar & Araçlar','Örnekler','Arşiv' | ForEach-Object {
    [IO.Directory]::CreateDirectory((Join-Path $Folder $_)).FullName
})
$excluded = [IO.Directory]::CreateDirectory((Join-Path $targets[0] 'Private')).FullName
$alias = New-Item -ItemType Junction -Path (Join-Path $targets[0] 'Alias') -Target $excluded
$files = @(@($targets) + $excluded | ForEach-Object {Join-Path $_ 'test.bin'})
$bytes = [byte[]]::new(1MB)
[Array]::Fill[byte]($bytes,72)
foreach ($file in $files) { [IO.File]::WriteAllBytes($file,$bytes) }
$digest = (Get-FileHash -LiteralPath $files[0]).Hash
$memory = [RomRedux.Memory]::Load($profile)
$memory.Targets.AddRange($targets)
$memory.Excluded.Add($excluded)
if (!$memory.Save()) { throw 'Unable to save test profile.' }
$checks = 0
function Confirm-IdleTest([bool]$ok,[string]$why) {
    if (!$ok) { throw "$Theme $why" }
    $script:checks++
}
function Get-IdleField([string]$name) {
    $window.GetType().GetField($name,$flags).GetValue($window)
}
function Invoke-IdleMethod([string]$name,[object[]]$params) {
    # DoEvents can restore PowerShell's original context after a modeless form closes.
    [Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Forms.WindowsFormsSynchronizationContext]::new())
    $window.GetType().GetMethod($name,$flags).Invoke($window,$params)
}
function Wait-IdleCompletion($work) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while (!$work.IsCompleted) {
        if ($watch.Elapsed.TotalSeconds -gt 75) { throw 'Idle test timeout' }
        [Windows.Forms.Application]::DoEvents()
        [Threading.Thread]::Sleep(3)
    }
    if ($work.IsFaulted) { throw $work.Exception.ToString() }
    $null = $work.GetAwaiter().GetResult()
    [Windows.Forms.Application]::DoEvents()
}
function Get-IdleControls($parent) {
    foreach ($child in $parent.Controls) {
        if ($child -is [Windows.Forms.CheckBox] -or $child -is [Windows.Forms.Button]) { $child }
        if ($child.HasChildren) { Get-IdleControls $child }
    }
}
function Save-IdleWindow($box,[string]$name) {
    if (!$Pictures -or $env:ROMREDUX_LANG -ne 'tr') { return }
    $file = Join-Path $Pictures "idle-$name-$Theme.png"
    $bmp = [Drawing.Bitmap]::new($box.Width,$box.Height)
    try {
        $box.DrawToBitmap($bmp,[Drawing.Rectangle]::new(0,0,$box.Width,$box.Height))
        $out = [IO.File]::Open($file,'CreateNew','Write','None')
        try { $bmp.Save($out,[Drawing.Imaging.ImageFormat]::Png) } finally { $out.Dispose() }
    } finally { $bmp.Dispose() }
}
function Open-IdleWindow {
    $script:window = [RomRedux.MainForm]::new($profile)
    $window.StartPosition = 'Manual'
    $window.Location = [Drawing.Point]::new(-6200,0)
    $window.Show()
    $window.ClientSize = [Drawing.Size]::new(860,580)
    [Windows.Forms.Application]::DoEvents()
    [Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Forms.WindowsFormsSynchronizationContext]::new())
}
function Test-IdlePacked([string]$path) {
    $assembly.GetType('RomRedux.Native').GetMethod('Probe').Invoke($null,
        [object[]]@($path,([IO.FileInfo]::new($path)).Length)).Item2
}
Open-IdleWindow
try {
    $args2 = [object[]]::new(2)
    $args2[0] = 'compress'
    $args2[1] = $targets
    Wait-IdleCompletion (Invoke-IdleMethod RunAsync $args2)
    Confirm-IdleTest ((Get-IdleField memory).History.Count -eq 3) 'baseline entries'
    Confirm-IdleTest ((Test-IdlePacked $files[0]) -and (Test-IdlePacked $files[1]) -and
        (Test-IdlePacked $files[2]) -and !(Test-IdlePacked $files[3])) 'initial protected packing'
    $window.Close()
} finally { $window.Dispose() }
foreach ($path in $files[0..1]) { [IO.File]::Open($path,'Open','ReadWrite','None').Dispose() }
$profileHash = (Get-FileHash -LiteralPath $profile).Hash
$copyHash = (Get-FileHash -LiteralPath "$profile.protection.json").Hash
$languages = @([RomRedux.L]::Languages | ForEach-Object { $_.Item1 } | Where-Object {$_ -ne 'tr'}) + 'tr'
if ($LiveIdle) { $languages = @('tr') }
foreach ($code in $languages) {
    $env:ROMREDUX_LANG = $code
    Open-IdleWindow
    try {
        if ($LiveIdle) {
            $idle = Get-IdleField idle
            $probe = $assembly.GetType('RomRedux.SessionIdle').GetMethod('ReadAsync',[Reflection.BindingFlags]'Static,NonPublic')
            Confirm-IdleTest ($probe.Invoke($null,@()).GetAwaiter().GetResult() -ge [TimeSpan]::FromMinutes(30)) 'live session must already be idle'
        } else {
            $idle = [Activator]::CreateInstance($assembly.GetType('RomRedux.IdleSavings'),$flags,$null,
                [object[]]@($null,[IdleSignalFixture]::Quiet),$null)
            $window.GetType().GetField('idle',$flags).SetValue($window,$idle)
        }
        $tabs = Get-IdleField tabs
        $tabs.SelectedIndex = 4
        Confirm-IdleTest ((Get-IdleField idleOption).Checked -and (Get-IdleField idleOption).Visible) 'opt-out available'
        $tabs.SelectedIndex = 2
        $window.GetType().GetField('idleReady',$flags).SetValue($window,$true)
        if ($LiveIdle -or $code -eq 'tr') {
            $watch = [Diagnostics.Stopwatch]::StartNew()
            while (!$idle.GetType().GetProperty('Offers',$flags).GetValue($idle).Count -and $watch.Elapsed.TotalSeconds -lt 25) {
                [Windows.Forms.Application]::DoEvents()
                [Threading.Thread]::Sleep(15)
            }
            if ($LiveIdle -and !(Get-IdleField idleStrip).Visible) {
                Confirm-IdleTest ($probe.Invoke($null,@()).GetAwaiter().GetResult() -ge [TimeSpan]::FromMinutes(30)) 'live session became active during test'
            }
            Confirm-IdleTest ((Get-IdleField idleStrip).Visible) ('automatic timer, ticks ' + (Get-IdleField ticks))
        } else {
            Wait-IdleCompletion (Invoke-IdleMethod CheckIdleAsync @($false))
        }
        $offers = $idle.GetType().GetProperty('Offers',$flags).GetValue($idle)
        $strip = Get-IdleField idleStrip
        $review = Get-IdleField reviewIdle
        Confirm-IdleTest ($offers.Count -eq 2 -and $strip.Visible -and $review.Visible -and
            $review.Enabled -and $tabs.SelectedIndex -eq 2 -and !$window.OwnedForms.Count) "non-modal suggestions ($code, offers $($offers.Count), strip $($strip.Visible), review $($review.Visible)/$($review.Enabled), tab $($tabs.SelectedIndex), owned $($window.OwnedForms.Count))"
        Confirm-IdleTest ($alias.LinkType -eq 'Junction' -and $offers[0].Stamp.Files -eq 1 -and $offers[1].Stamp.Files -eq 1) 'junction cannot add the protected file'
        Confirm-IdleTest (!(Test-IdlePacked $files[0]) -and !(Test-IdlePacked $files[1]) -and
            (Get-FileHash -LiteralPath $profile).Hash -eq $profileHash) 'no automatic work'
        Confirm-IdleTest ($review.Right -le $strip.ClientSize.Width -and (Get-IdleField laterIdle).Right -le $strip.ClientSize.Width) "notice fits ($code, review $($review.Right), later $((Get-IdleField laterIdle).Right), strip $($strip.ClientSize.Width))"
        # Never capture local paths. Only the two synthetic standalone rows are rendered.
        $dialogMethod = $window.GetType().GetMethod('IdleDialog',$flags)
        $chosen = [Activator]::CreateInstance($dialogMethod.GetParameters()[1].ParameterType)
        $dialog = $dialogMethod.Invoke($window,[object[]]@($offers,$chosen))
        try {
            $dialog.StartPosition = 'Manual'
            $dialog.Location = [Drawing.Point]::new(-6200,0)
            $dialog.Show()
            [Windows.Forms.Application]::DoEvents()
            $controls = @(Get-IdleControls $dialog)
            $rows = @($controls | Where-Object { $_ -is [Windows.Forms.CheckBox] })
            $button = @($controls | Where-Object { $_ -is [Windows.Forms.Button] -and $_ -ne $dialog.CancelButton })[0]
            Confirm-IdleTest ($rows.Count -eq 2 -and !$rows[0].Checked -and !$rows[1].Checked -and
                !$button.Enabled -and $null -eq $dialog.AcceptButton -and $null -ne $dialog.CancelButton) 'no default approval'
            foreach ($row in $rows) {
                $row.Text = $row.Text.Replace($Folder,'C:\Example')
                Confirm-IdleTest ($row.Height -ge 2*$row.Font.Height -and !$row.Text.Contains($Folder)) 'folder and reason visible'
            }
            $rows[0].Checked = $true
            [Windows.Forms.Application]::DoEvents()
            Confirm-IdleTest ($button.Enabled -and $button.Visible) 'select to enable approval'
            Save-IdleWindow $dialog 'review'
            $dialog.ClientSize = [Drawing.Size]::new(415,280)
            [Windows.Forms.Application]::DoEvents()
            Confirm-IdleTest ($button.Bottom -le $button.Parent.ClientSize.Height -and
                $button.Right -le $button.Parent.ClientSize.Width) 'narrow approval button'
            if ($code -eq 'tr') { $button.PerformClick() } else { $dialog.CancelButton.PerformClick() }
            $dialog.Close()
        } finally { $dialog.Dispose() }
        if ($code -ne 'tr') {
            Confirm-IdleTest (!$chosen.Count -and !(Test-IdlePacked $files[0])) 'cancel leaves both folders alone'
            (Get-IdleField laterIdle).PerformClick()
            Confirm-IdleTest (!$strip.Visible) 'postponement hides banner'
        } else {
            Confirm-IdleTest ($chosen.Count -eq 1) 'only one approved folder'
            $approvedPath = $chosen[0].GetType().GetProperty('Path',$flags).GetValue($chosen[0])
            $params = [object[]]::new(3)
            $params[0] = 'compress'
            $params[1] = [string[]]@($approvedPath)
            $params[2] = $chosen
            Wait-IdleCompletion (Invoke-IdleMethod RunCore $params)
            Confirm-IdleTest ([RomRedux.Memory]::Load($profile).History[-1].TargetKey.Length -eq 64) 'explicit approval binds the actual root'
            $after = [RomRedux.Memory]::Load($profile)
            Confirm-IdleTest ($after.History.Count -eq 4) ('approved operation missing, count ' + $after.History.Count)
            Confirm-IdleTest ($after.History[-1].Path -eq $approvedPath) 'approval changed the wrong history entry'
            Confirm-IdleTest ($after.History[-1].Changed -eq 1) ('approval did not compress, failures ' + $after.History[-1].Failed)
            Confirm-IdleTest (!$strip.Visible) 'approval left a banner visible'
            foreach ($path in $files[0..1]) {
                Confirm-IdleTest ((Test-IdlePacked $path) -eq ((Split-Path -Parent $path) -eq $approvedPath)) 'exact scope'
            }
            # A timer tick just after a partial approval must not immediately
            # repeat the offer for folders the user chose to leave alone.
            Wait-IdleCompletion (Invoke-IdleMethod CheckIdleAsync @($false))
            Confirm-IdleTest (!$strip.Visible) 'no automatic reminder immediately after approval'
            $option = Get-IdleField idleOption
            $option.Checked = $false
            Confirm-IdleTest (![RomRedux.Memory]::Load($profile).SuggestWhenIdle) 'setting persists'
        }
        $window.Close()
    } finally { $window.Dispose() }
}
foreach ($path in $files) { Confirm-IdleTest ((Get-FileHash -LiteralPath $path).Hash -eq $digest) 'hash preserved' }
Confirm-IdleTest ((Get-FileHash -LiteralPath "$profile.protection.json").Hash -eq $copyHash -and
    !(Test-IdlePacked $files[3])) 'excluded contents and protection copy preserved'
"Windows idle savings $Theme passed. $checks checks."
