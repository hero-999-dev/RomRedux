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
function Get-SpaceStatic([string]$property) {
    return $space.GetProperty($property,[Reflection.BindingFlags]'Static,NonPublic').GetValue($null)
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
function Get-Buttons($parent) {
    foreach ($child in $parent.Controls) {
        if ($child -is [Windows.Forms.Button]) { $child }
        if ($child.HasChildren) { Get-Buttons $child }
    }
}
# Presses "What filled up again?" as in the program: a dialog inside the running message loop.
function Open-Kept {
    $loop=[Windows.Forms.ApplicationContext]::new()
    $limit=[DateTime]::UtcNow.AddSeconds(30)
    $guard=[Windows.Forms.Timer]@{Interval=20}
    $guard.add_Tick({
        if (!$seen.Task) { $seen.Task='opening'; $seen.Task=$form.GetMethod('OpenReview',$flags).Invoke($window,@()) }
        elseif ([DateTime]::UtcNow -gt $limit -or $seen.Task -is [Threading.Tasks.Task] -and $seen.Task.IsCompleted) {
            $guard.Stop(); $seen.Page=$pages.SelectedIndex; $loop.ExitThread()
        }
    })
    try {
        $timer.Start(); $guard.Start()
        [Windows.Forms.Application]::Run($loop)
        if ($seen.Task -isnot [Threading.Tasks.Task] -or !$seen.Task.IsCompleted) { throw 'kept review timeout' }
        $null=$seen.Task.GetAwaiter().GetResult()
    } finally { $timer.Dispose(); $guard.Dispose(); $loop.Dispose() }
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
        $dlg=$window.GetType().GetMethod('ReviewDialog',$flags).Invoke($window,[object[]]@($review,$null))
        try {
            $dlg.StartPosition='Manual'
            $dlg.Location=[Drawing.Point]::new(-6000,0)
            $dlg.Show()
            [Windows.Forms.Application]::DoEvents()
            $fields=@(Get-Fields $dlg)
            $list=@($fields|Where-Object AccessibleName -eq (Get-SpaceStatic Growing))[0]
            $detail=@($fields|Where-Object AccessibleName -eq (Get-SpaceStatic More))[0]
            $filter=@($fields|Where-Object {!$_.ReadOnly})[0]
            Confirm-Space ($fields[0].Text -eq (Get-SpaceValue $review Headline) -and $list.Visible -and !$detail.Visible -and
                $list.Text -eq (Get-SpaceValue $review Grown) -and $list.Text.Contains($target) -and
                !$list.Text.Contains($secret)) 'the answer first, then what grew'
            # Paths in the list are local; the picture gets invented ones.
            $list.Text="+2,1 GB   D:\Oyunlar\Örnek`r`n+640,0 MB   D:\Belgeler"
            Save-View $dlg 'summary'
            $dlg.ClientSize=[Drawing.Size]::new(420,310)
            [Windows.Forms.Application]::DoEvents()
            $buttons=@($dlg.Controls[0].Controls|Where-Object {$_ -is [Windows.Forms.TableLayoutPanel]}|ForEach-Object {$_.Controls}|Where-Object {$_ -is [Windows.Forms.Button]})
            Confirm-Space ($buttons.Count -eq 3 -and !@($buttons|Where-Object {!$_.Visible -or $_.Right -gt $_.Parent.Width}) -and
                $list.Height -gt 60) 'every button fits the narrow window'
            Save-View $dlg 'narrow'
            @($buttons|Where-Object Text -eq (Get-SpaceStatic More))[0].PerformClick()
            [Windows.Forms.Application]::DoEvents()
            Confirm-Space ($detail.Text -eq $review.GetType().GetMethod('Full',$flags).Invoke($review,@($null)) -and
                $detail.Text.Contains($target) -and !$detail.Text.Contains($secret) -and
                $detail.Visible -and $filter.Visible -and !$list.Visible -and $detail.Height -gt 50) 'details on request'
            $filter.Text='unknown group'
            Confirm-Space (!$detail.Text.Contains($target)) 'filter existing rows'
            $filter.Text='exAmPle'
            Confirm-Space ($detail.Text.Contains($target)) 'case insensitive filter'
            $dlg.Close()
        } finally { $dlg.Dispose() }
        # The button's own path: progress, the way to stop and the answer all stay in the history tab.
        $form=$window.GetType()
        $pages=$form.GetField('tabs',$flags).GetValue($window)
        $line=$form.GetField('historySummary',$flags).GetValue($window)
        $halt=$form.GetField('stopReview',$flags).GetValue($window)
        $open=$form.GetField('spaceReview',$flags).GetValue($window)
        $pages.SelectedIndex=2
        [Windows.Forms.Application]::DoEvents()
        $standing=$line.Text
        $seen=@{}
        $timer=[Windows.Forms.Timer]@{Interval=100}
        $timer.add_Tick({
            $box=@($window.OwnedForms)[0]
            if ($box) { $timer.Stop(); $seen.Title=$box.Text; $seen.Tab=$pages.SelectedIndex; $seen.Line=$line.Text; $box.Close() }
        })
        try {
            [Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Forms.WindowsFormsSynchronizationContext]::new())
            $timer.Start()
            $task=$form.GetMethod('ReviewLoose',$flags).Invoke($window,[object[]]@($true,$null))
            Confirm-Space ($pages.SelectedIndex -eq 2 -and $halt.Visible -and $halt.Enabled -and !$open.Visible -and
                $line.Text -eq [RomRedux.L]::T('Taranıyor')) 'review progress in the history tab'
            $limit=[DateTime]::UtcNow.AddSeconds(30)
            while (!$task.IsCompleted) {
                if ([DateTime]::UtcNow -gt $limit) { throw 'space review timeout' }
                [Windows.Forms.Application]::DoEvents()
                [Threading.Thread]::Sleep(2)
            }
            $null=$task.GetAwaiter().GetResult()
        } finally { $timer.Dispose() }
        Confirm-Space ($seen.Title -eq (Get-SpaceStatic Title) -and $seen.Tab -eq 2 -and $seen.Line -eq $standing -and
            $pages.SelectedIndex -eq 2 -and !$halt.Visible -and $open.Visible) 'review opens over the history tab'
        # Pressed again it answers at once, from what was kept, and reads no folder.
        $watchLine=$form.GetField('watchLine',$flags).GetValue($window)
        Confirm-Space ($watchLine.Visible -and $watchLine.Text.Contains($assembly.GetType('RomRedux.FolderWatch').GetProperty('Option',[Reflection.BindingFlags]'Static,NonPublic,Public').GetValue($null))) 'the history tab says that watching is off'
        $last=$assembly.GetType('RomRedux.LastReview')
        $scanAll=$last.GetProperty('ScanAll',[Reflection.BindingFlags]'Static,NonPublic').GetValue($null)
        $seen=@{Scans=0;Opened=0}
        $timer=[Windows.Forms.Timer]@{Interval=50}
        $timer.add_Tick({
            if ($halt.Visible) { $seen.Scanned=$true }
            $box=@($window.OwnedForms)[0]
            if (!$box) { return }
            $all=@(Get-Buttons $box)
            $seen.Opened++
            $timer.Stop() # this step pumps messages itself
            if ($seen.Opened -eq 1) {
                $seen.Early=[bool]$seen.Scanned
                $box.ClientSize=[Drawing.Size]::new(420,380)
                [Windows.Forms.Application]::DoEvents()
                $seen.Fits=!@($all|Where-Object {$_.Visible -and $_.Right -gt $_.Parent.Width})
                $seen.List=@(Get-Fields $box|Where-Object AccessibleName -eq (Get-SpaceStatic Growing))[0].Height
                $seen.All=@($all|Where-Object Text -eq $scanAll).Count
                Save-View $box 'kept'
                @($all|Where-Object Text -eq $scanAll)[0].PerformClick()
                $timer.Start()
            } else { $box.Close() }
        })
        Open-Kept
        Confirm-Space (!$seen.Early -and $seen.All -eq 1 -and $seen.Fits -and $seen.List -gt 60) 'the kept answer opens at once and fits'
        Confirm-Space ($seen.Opened -eq 2 -and $seen.Page -eq 2) 'a new scan on request'
        # With watching on, a folder that changed can be looked at alone. The copy beside the clock is played by this test.
        # The end of a message loop closes its windows, so this takes a new one.
        $window.Dispose()
        Open-SpaceFixture
        $pages=$form.GetField('tabs',$flags).GetValue($window)
        $halt=$form.GetField('stopReview',$flags).GetValue($window)
        $watchLine=$form.GetField('watchLine',$flags).GetValue($window)
        $pages.SelectedIndex=2
        [Windows.Forms.Application]::DoEvents()
        $inner=$form.GetField('memory',$flags).GetValue($window)
        $static=[Reflection.BindingFlags]'Static,NonPublic,Public'
        $held=[IO.File]::Open($assembly.GetType('RomRedux.Background').GetMethod('LockOf',$static).Invoke($null,[object[]]@([string]$profile.PSObject.BaseObject)),'OpenOrCreate','ReadWrite','None')
        $notes=Join-Path (Split-Path $profile) 'watching.json'
        # A scan this small can be over between two ticks; the kept answer shows that it ran.
        $answer=Join-Path (Split-Path $profile) 'review.json'
        $kept=(Get-FileHash -LiteralPath $answer).Hash
        try {
            $inner.WatchFolders=$true
            $now=[DateTime]::UtcNow
            [IO.File]::WriteAllText($notes,(ConvertTo-Json -Depth 4 @{Protection=$null;Process=$PID;Readings=@();
                Folders=@(@{Path=$target;SinceUtc=$now.AddDays(-1).ToString('o');NoticedUtc=$now.ToString('o')})}))
            $form.GetMethod('UpdateWatchLine',$flags).Invoke($window,@())
            $told=$watchLine.Text
            $some=$last.GetMethod('CheckChanged',$static).Invoke($null,@(1))
            $seen=@{Opened=0}
            $timer=[Windows.Forms.Timer]@{Interval=50}
            $timer.add_Tick({
                if ($halt.Visible) { $seen.Scanned=$true }
                $box=@($window.OwnedForms)[0]
                if (!$box) { return }
                $seen.Opened++
                $timer.Stop()
                $one=@(Get-Buttons $box|Where-Object Text -eq $some)
                if ($seen.Opened -eq 1) {
                    $seen.Early=[bool]$seen.Scanned; $seen.One=$one.Count
                    $box.ClientSize=[Drawing.Size]::new(420,380)
                    [Windows.Forms.Application]::DoEvents()
                    $seen.Fits=!@(Get-Buttons $box|Where-Object {$_.Visible -and $_.Right -gt $_.Parent.Width})
                    Save-View $box 'changed'
                    if ($one) { $one[0].PerformClick(); $timer.Start() } else { $box.Close() }
                } else { $seen.Left=$one.Count; $seen.Again=(Get-FileHash -LiteralPath $answer).Hash -ne $kept; $box.Close() }
            })
            Open-Kept
            Confirm-Space ($told.Contains([RomRedux.L]::T('İzleniyor: {0:N0} klasör.').Replace('{0:N0}','1')) -and $told.Contains([RomRedux.L]::T('O zamandan beri {0:N0} klasör değişti.').Replace('{0:N0}','1'))) 'the history tab says what watching saw'
            Confirm-Space (!$seen.Early -and $seen.One -eq 1 -and $seen.Fits) 'a changed folder can be checked alone'
            Confirm-Space ($seen.Opened -eq 2 -and $seen.Again -and $seen.Left -eq 0 -and $seen.Page -eq 2) 'once checked it no longer counts as changed'
        } finally { $inner.WatchFolders=$false; $held.Dispose(); [IO.File]::Delete($notes) }
        # An offer found while no window was open waits on its line. The icon only opens the window; the notification shows the kept answer.
        $window.Dispose()
        Open-SpaceFixture
        $halt=$form.GetField('stopReview',$flags).GetValue($window)
        $strip=$form.GetField('idleStrip',$flags).GetValue($window)
        $inner=$form.GetField('memory',$flags).GetValue($window)
        $tray=$assembly.GetType('RomRedux.Tray')
        $waiting=$assembly.GetType('RomRedux.WaitingOffers')
        $kind=$assembly.GetType('RomRedux.IdleOffer')
        $base=$kind.GetMethod('Baselines',$static).Invoke($null,[object[]]@($inner,$true))[$target]
        $node=[Activator]::CreateInstance($assembly.GetType('RomRedux.NodeId'))
        $stamp=[Activator]::CreateInstance($assembly.GetType('RomRedux.Measurement'),$flags,$null,[object[]]@($target,$node,[long]1,[DateTime]::UtcNow,1,[long]1,[long]1,[long]1,'x',$null),$null)
        $offers=[Array]::CreateInstance($kind,1)
        $offers[0]=[Activator]::CreateInstance($kind,$flags,$null,[object[]]@($target,$base,$stamp,1,0,[long]1MB,[long]2MB),$null)
        $waiting.GetMethod('Keep',$static).Invoke($null,[object[]]@($inner,$offers,$null,[string[]]@()))
        $inner.SuggestWhenIdle=$true
        $form.GetField('idleReady',$flags).SetValue($window,$true)
        $form.GetMethod('UpdateIdleStrip',$flags).Invoke($window,@())
        Confirm-Space ($strip.Visible) 'the waiting offer has its line'
        function Send-Tray([string]$name) {
            $message=[Windows.Forms.Message]::Create($window.Handle,[int]$tray.GetField($name,$static).GetValue($null),[IntPtr]::Zero,[IntPtr]::Zero)
            $null=$form.GetMethod('WndProc',$flags).Invoke($window,[object[]]@($message))
        }
        $seen=@{}
        $timer=[Windows.Forms.Timer]@{Interval=50}
        $timer.add_Tick({
            if ($halt.Visible) { $seen.Scanned=$true }
            $box=@($window.OwnedForms)[0]
            if (!$box) { return }
            $timer.Stop()
            $seen.Text=@(Get-Fields $box|Where-Object AccessibleName -eq (Get-SpaceStatic Growing))[0].Text
            $box.Close()
        })
        try {
            $timer.Start()
            foreach ($name in 'Call','Review') {
                Send-Tray $name
                $limit=[DateTime]::UtcNow.AddSeconds($(if ($name -eq 'Call') { 1 } else { 10 }))
                while (!$seen.Text -and [DateTime]::UtcNow -lt $limit) { [Windows.Forms.Application]::DoEvents(); [Threading.Thread]::Sleep(5) }
                if ($name -eq 'Call') { Confirm-Space (!$seen.Text -and !$seen.Scanned -and $strip.Visible) 'the icon only opens the window' }
            }
        } finally { $timer.Dispose() }
        Confirm-Space (!$seen.Scanned -and $seen.Text -and $seen.Text.IndexOf($target) -ge 0 -and $seen.Text.Contains([string][char]0x2248)) 'the notification shows its folders without a scan'
        $form.GetMethod('PostponeIdle',$flags).Invoke($window,@())
        $form.GetMethod('UpdateIdleStrip',$flags).Invoke($window,@())
        Confirm-Space (!$strip.Visible) 'later hides the line'
        [IO.File]::Delete((Join-Path (Split-Path $profile) 'offers.json')) # the next size starts anew
        $inner.SuggestWhenIdle=$false
        $window.Close()
    } finally { $window.Dispose() }
}
Confirm-Space ($source -eq (Get-FileHash -LiteralPath $profile).Hash -and (Get-FileHash -LiteralPath $secret).Hash -eq $hash -and
    (Get-FileHash -LiteralPath $normal).Hash -eq $hash -and (Get-FileHash -LiteralPath $copy).Hash -eq $copyHash) 'review mutated data'
"Windows space review $Theme passed. $checks checks."
