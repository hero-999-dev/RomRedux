# Windows form and WOF integration, with no live settings or user documents.
param([Parameter(Mandatory)][string]$Dll,[Parameter(Mandatory)][string]$Folder,
    [ValidateSet('light','dark')][string]$Theme='light',[string]$Pictures)
$ErrorActionPreference='Stop'
if (![IO.Path]::IsPathFullyQualified($Folder) -or (Test-Path -LiteralPath $Folder)) { throw 'New test folder required.' }
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type -Path $Dll
[Windows.Forms.Application]::EnableVisualStyles()
$null=[Windows.Forms.Application]::SetHighDpiMode('SystemAware')
$assembly=[RomRedux.MainForm].Assembly
$assembly.GetType('RomRedux.Theme').GetMethod('Use').Invoke($null,@($Theme))
$env:ROMREDUX_DISABLE_UPDATE_CHECK='1'
$env:ROMREDUX_LANG='tr'
$flags=[Reflection.BindingFlags]'Instance,NonPublic,Public'
$space=$assembly.GetType('RomRedux.SpaceReview',$true)
$inspect=$space.GetMethod('Measure',[Reflection.BindingFlags]'Static,NonPublic')
$token=[Threading.CancellationToken]::None
$profile=Join-Path $Folder 'profile/memory.json'
$target=[IO.Directory]::CreateDirectory((Join-Path $Folder 'Example')).FullName
$skip=[IO.Directory]::CreateDirectory((Join-Path $target 'Excluded')).FullName
$normal=Join-Path $target 'document.txt'
$secret=Join-Path $skip 'secret.txt'
$bytes=[byte[]]::new(1MB)
[Array]::Fill[byte]($bytes,72)
[IO.File]::WriteAllBytes($normal,$bytes)
[IO.File]::WriteAllBytes($secret,$bytes)
$hash=(Get-FileHash -LiteralPath $normal).Hash
$before=[IO.File]::GetLastWriteTimeUtc($normal)
$memory=[RomRedux.Memory]::Load($profile)
$memory.Targets.Add($target)
$memory.Excluded.Add($skip)
if (!$memory.Save()) { throw 'Could not save the test profile.' }
$checks=0
function Confirm-Space([bool]$ok,[string]$message) {
    if (!$ok) { throw "$Theme $message" }
    $script:checks++
}
function Get-SpaceValue($obj,[string]$property) {
    return $obj.GetType().GetProperty($property,$flags).GetValue($obj)
}
function Open-SpaceFixture {
    $script:window=[RomRedux.MainForm]::new($profile)
    $window.StartPosition='Manual'
    $window.Location=[Drawing.Point]::new(-6000,0)
    $window.Show()
    [Windows.Forms.Application]::DoEvents()
}
function Read-Space {
    $lease=$memory.BeginOperation()
    if (!$lease) { throw 'No review lease' }
    try {
        $paths=[RomRedux.Recompress]::Candidates($memory)
        return $inspect.Invoke($null,[object[]]@($memory,$memory.CreateEngine(),$paths,$token))
    } finally { $lease.Dispose() }
}
function Get-Fields($parent) {
    foreach ($child in $parent.Controls) {
        if ($child -is [Windows.Forms.TextBox]) { $child }
        if ($child.HasChildren) { Get-Fields $child }
    }
}
function Save-View($box,[string]$name) {
    if (!$Pictures -or $env:ROMREDUX_LANG -ne 'tr') { return }
    $out=(Get-Item -LiteralPath $Pictures).FullName
    # Paths in target details are local. Only render the path-free overview.
    $bmp=[Drawing.Bitmap]::new($box.Width,$box.Height)
    try {
        $box.DrawToBitmap($bmp,[Drawing.Rectangle]::new(0,0,$box.Width,$box.Height))
        $stream=[IO.File]::Open((Join-Path $out "review-$name-$Theme.png"),'CreateNew','Write','None')
        try { $bmp.Save($stream,[Drawing.Imaging.ImageFormat]::Png) } finally { $stream.Dispose() }
    } finally { $bmp.Dispose() }
}
Open-SpaceFixture
try {
    [Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Forms.WindowsFormsSynchronizationContext]::new())
    $args2=[object[]]::new(2)
    $args2[0]='compress'
    $args2[1]=[string[]]@($target)
    $task=$window.GetType().GetMethod('RunAsync',$flags).Invoke($window,$args2)
    $watch=[Diagnostics.Stopwatch]::StartNew()
    while (!$task.IsCompleted) {
        if ($watch.Elapsed.TotalSeconds -gt 75) { throw 'Compression timeout' }
        [Windows.Forms.Application]::DoEvents()
        [Threading.Thread]::Sleep(2)
    }
    $null=$task.GetAwaiter().GetResult()
    $window.Close()
} finally { $window.Dispose() }
$memory=[RomRedux.Memory]::Load($profile)
$row=$memory.History[0]
Confirm-Space ($row.Action -eq 'compress' -and $row.Files -eq 1 -and $row.LogicalBytes -eq 1MB -and
    $row.PackedFiles -eq 1 -and $row.After -lt 1MB -and $row.Scope.Length -eq 64) 'saved compression baseline'
$plain=[RomRedux.Engine]::new($null)
Confirm-Space ($plain.Measure([string[]]@($secret),$token)[0].AlreadyCompressed -eq 0) 'excluded file compressed'
$first=Read-Space
$base=@(Get-SpaceValue $first Rows)[0]
Confirm-Space ((Get-SpaceValue $base DiskChange) -eq 0 -and (Get-SpaceValue $base LogicalChange) -eq 0 -and
    (Get-SpaceValue $base PackedChange) -eq 0) 'no change after compression'
Confirm-Space ((Get-SpaceValue $first Summary).Contains('Tüm sürücüde boş alan')) 'matching drive once'
$source=(Get-FileHash -LiteralPath $profile).Hash
$copy=Join-Path $target 'search-index.bin'
[IO.File]::WriteAllBytes($copy,[byte[]]::new(2MB))
$copyHash=(Get-FileHash -LiteralPath $copy).Hash
[IO.File]::WriteAllBytes($normal,$bytes)
[IO.File]::SetLastWriteTimeUtc($normal,$before)
foreach ($lang in [RomRedux.L]::Languages) {
    $env:ROMREDUX_LANG=$lang.Item1
    Open-SpaceFixture
    try {
        $review=Read-Space
        $measured=@(Get-SpaceValue $review Rows)[0]
        Confirm-Space ((Get-SpaceValue $measured DiskChange) -eq (3MB-$row.After) -and
            (Get-SpaceValue $measured LogicalChange) -eq 2MB -and
            (Get-SpaceValue $measured SavingsChange) -eq ($row.After-1MB) -and
            (Get-SpaceValue $measured PackedChange) -eq -1) 'separate logical growth and loss of savings'
        $dlg=$window.GetType().GetMethod('ReviewDialog',$flags).Invoke($window,@($review))
        try {
            $dlg.StartPosition='Manual'
            $dlg.Location=[Drawing.Point]::new(-6000,0)
            $dlg.Show()
            [Windows.Forms.Application]::DoEvents()
            $tabs=@($dlg.Controls[0].Controls|Where-Object {$_ -is [Windows.Forms.TabControl]})[0]
            $head=@(Get-Fields $tabs.TabPages[0])[0]
            Confirm-Space ($head.ReadOnly -and $head.Text -eq (Get-SpaceValue $review Overview) -and
                !$head.Text.Contains($Folder) -and $head.Height -gt 90) 'private details excluded from overview'
            Save-View $dlg 'summary'
            $dlg.ClientSize=[Drawing.Size]::new(420,310)
            [Windows.Forms.Application]::DoEvents()
            Confirm-Space ($head.Text -eq (Get-SpaceValue $review Summary) -and $head.Height -gt 85) 'small summary includes metrics'
            $tabs.SelectedIndex=1
            [Windows.Forms.Application]::DoEvents()
            $fields=@(Get-Fields $tabs.TabPages[1])
            $filter=@($fields|Where-Object {!$_.ReadOnly})[0]
            $detail=@($fields|Where-Object ReadOnly)[0]
            Confirm-Space ($detail.Text.Contains($target) -and !$detail.Text.Contains($secret) -and
                $detail.Visible -and $filter.Visible -and $detail.Height -gt 80) 'narrow review targets'
            $filter.Text='unknown group'
            Confirm-Space (!$detail.Text.Contains($target)) 'filter existing rows'
            $filter.Text='exAmPle'
            Confirm-Space ($detail.Text.Contains($target)) 'case insensitive filter'
            $dlg.Close()
        } finally { $dlg.Dispose() }
        $window.Close()
    } finally { $window.Dispose() }
}
Confirm-Space ($source -eq (Get-FileHash -LiteralPath $profile).Hash -and (Get-FileHash -LiteralPath $secret).Hash -eq $hash -and
    (Get-FileHash -LiteralPath $normal).Hash -eq $hash -and (Get-FileHash -LiteralPath $copy).Hash -eq $copyHash) 'review mutated data'
"Windows space review $Theme passed. $checks checks."
