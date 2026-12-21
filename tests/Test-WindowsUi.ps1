# Run in a new pwsh process for each theme. No measurement, scan or compression.
param([string]$Dll = "$PSScriptRoot\..\app\RomRedux.dll", [ValidateSet('light','dark')]$Theme = 'light', [string]$Pictures)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type -Path $Dll
[Windows.Forms.Application]::EnableVisualStyles()
$null = [Windows.Forms.Application]::SetHighDpiMode('SystemAware')
[RomRedux.MainForm].Assembly.GetType('RomRedux.Theme').GetMethod('Use').Invoke($null, @($Theme))
$env:ROMREDUX_DISABLE_UPDATE_CHECK = '1'

# Query the real Win32 header, including the native resize cursor area.
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class RomReduxDivider
{
    [StructLayout(LayoutKind.Sequential)] struct Hit { public int x, y, flags, index; }
    [StructLayout(LayoutKind.Sequential)] struct Box { public int left, top, right, bottom; }
    [DllImport("user32.dll", EntryPoint="SendMessageW")] static extern nint Send(nint hwnd, int msg, nint index, nint data);
    [DllImport("user32.dll", EntryPoint="SendMessageW")] static extern nint Send(nint hwnd, int msg, nint index, ref Box data);
    [DllImport("user32.dll", EntryPoint="SendMessageW")] static extern nint Send(nint hwnd, int msg, nint index, ref Hit data);

    public static bool Resizable(nint view, int column)
    {
        const int LVM_GETHEADER = 0x101F, HDM_GETITEMRECT = 0x1207, HDM_HITTEST = 0x1206;
        nint header = Send(view, LVM_GETHEADER, 0, 0);
        Box b = default;
        if (Send(header, HDM_GETITEMRECT, column, ref b) == 0) throw new Exception("Missing header");
        var hit = new Hit { x = b.right - 1, y = (b.top + b.bottom) / 2 };
        Send(header, HDM_HITTEST, 0, ref hit);
        if (hit.index != column) throw new Exception("Header edge outside view");
        return (hit.flags & (4 | 8)) != 0; // HHT_ONDIVIDER | HHT_ONDIVOPEN
    }
}
'@

function Test-TableWidth($view) {
    $gap = $view.ClientSize.Width - ($view.Columns | Measure-Object Width -Sum).Sum
    if ($gap -lt 0 -or $gap -gt 1) { throw "$language $Theme - table gap $gap on $($view.ClientSize)" }
}

function Test-TableDividers($view) {
    Test-TableWidth $view
    $last = $view.Columns.Count - 1
    for ($i = 0; $i -le $last; $i++) {
        if ([RomReduxDivider]::Resizable($view.Handle, $i) -ne ($i -lt $last)) {
            throw "$language $Theme - unexpected resize handle on column $i of $last"
        }
    }
    foreach ($delta in -65,320) {
        $width = $view.Columns[$last].Width
        $drag = [Windows.Forms.ColumnWidthChangingEventArgs]::new($last, $width + $delta)
        $view.GetType().GetMethod('OnColumnWidthChanging', [Reflection.BindingFlags]'NonPublic,Instance').Invoke($view, @($drag))
        if (!$drag.Cancel -or $drag.NewWidth -ne $width) { throw 'Last column accepted a drag' }
    }
    if ($view -eq $list) {
        $sample = [RomRedux.L]::F('Son ölçüm · {0}', @([RomRedux.Fmt]::When([datetime]'2026-12-18T18:51:00')))
        $needed = [Windows.Forms.TextRenderer]::MeasureText($sample, $view.Font).Width + $view.LogicalToDeviceUnits(12)
        if ($view.Columns[4].Width -lt $needed) { throw "$language $Theme - truncated measurement time" }
    }
}

function Test-InnerDividers($view) {
    $width = $view.Columns[0].Width
    $view.Columns[0].Width -= 12
    if ($view.Columns[0].Width -ne $width - 12) { throw 'Path divider blocked' }
    Test-TableWidth $view
    $view.Columns[0].Width += 320
    Test-TableWidth $view
    $view.Columns[0].AutoResize([Windows.Forms.ColumnHeaderAutoResizeStyle]::ColumnContent)
    Test-TableWidth $view
    $view.Columns[0].Width = $width - 16
    $height = $form.Height
    $form.Height += 16
    [Windows.Forms.Application]::DoEvents()
    if ($view.Columns[0].Width -ne $width - 16) { throw 'Height-only resize discarded a manual width' }
    $form.Height = $height
    [Windows.Forms.Application]::DoEvents()
    $inner = $view.Columns.Count - 2
    $old = $view.Columns[$inner].Width
    # The longest translated saving heading already occupies its minimum width.
    $delta = if ($view -eq $list) { -12 } else { 12 }
    $view.Columns[$inner].Width += $delta
    if ($view.Columns[$inner].Width -ne $old + $delta) { throw "$language $Theme - last inner divider blocked" }
    Test-TableWidth $view
    if ($view -eq $list) {
        $view.Columns[$inner].Width += 320
        Test-TableWidth $view
        $date = [RomRedux.Fmt]::When([datetime]'2026-12-12T13:50:00')
        $minDate = [Windows.Forms.TextRenderer]::MeasureText($date, $view.Font).Width + $view.LogicalToDeviceUnits(12)
        if ($view.Columns[5].Width -lt $minDate) { throw "$language $Theme - date cut by status divider" }
    }
    $view.Columns[$inner].Width = $old
    [Windows.Forms.Application]::DoEvents()
    if ($view.Columns[0].Width -ne $width - 16) { throw 'Second divider reset the first' }
    $view.Columns[0].Width = $width
    Test-TableDividers $view
}

function Get-UiField($view, $name) {
    ,$view.GetType().GetField($name, 'NonPublic,Instance').GetValue($view)
}

function Invoke-UiMethod($name, [object[]]$arguments) {
    $form.GetType().GetMethod($name, [Reflection.BindingFlags]'NonPublic,Instance').Invoke($form, $arguments)
}

function Test-ControlBounds($parent) {
    foreach ($child in $parent.Controls) {
        if (-not $child.Visible -or $parent.AutoScroll) { continue }
        if ($child.Left -lt 0 -or $child.Top -lt 0 -or $child.Right -gt $parent.ClientSize.Width + 1 -or $child.Bottom -gt $parent.ClientSize.Height + 1) {
            throw "$language $Theme tab $index - $($child.GetType().Name) '$($child.Text)' $($child.Bounds) outside $($parent.ClientSize)"
        }
        Test-ControlBounds $child
    }
}

function Save-RomReduxExample([string]$Name) {
    if (!$Pictures -or $language -ne 'tr') { return }
    $folder = Get-Item -LiteralPath $Pictures
    if (!$folder.PSIsContainer -or $folder.LinkType) { throw 'Use an isolated picture folder' }
    $target = Join-Path $folder.FullName ($Name + '.png')
    $image = [Drawing.Bitmap]::new($form.Width, $form.Height)
    try {
        $form.DrawToBitmap($image, [Drawing.Rectangle]::new(0, 0, $image.Width, $image.Height))
        $stream = [IO.File]::Open($target, 'CreateNew', 'Write', 'None')
        try { $image.Save($stream, [Drawing.Imaging.ImageFormat]::Png) }
        finally { $stream.Dispose() }
    }
    finally { $image.Dispose() }
}

# The profile suite exercises real failing saves. Force the two display states here
# so the complete set of translations is measured with identical fixtures.
function Test-RomReduxProtectionBar([string]$Property, [string]$Name) {
    $profile = Get-UiField $form 'memory'
    $flag = [RomRedux.Memory].GetProperty($Property)
    $flag.SetValue($profile, $true)
    try {
        Invoke-UiMethod 'ShowProtectionState' @()
        [Windows.Forms.Application]::DoEvents()
        $bar = Get-UiField $form 'protectionStrip'
        $action = Get-UiField $form 'protectionAction'
        $message = Get-UiField $form 'protectionText'
        $origin = $form.PointToClient($action.PointToScreen([Drawing.Point]::Empty))
        if (!$bar.Visible -or !$message.Visible -or !$message.Text -or !$action.Visible -or !$action.Enabled -or
            $origin.X -lt 0 -or $origin.Y -lt 0 -or $origin.X + $action.Width -gt $form.ClientSize.Width -or
            $origin.Y + $action.Height -gt $form.ClientSize.Height) { throw "$language $Theme - hidden $Property action" }
        Test-ControlBounds $form
        Save-RomReduxExample $Name
    }
    finally {
        $flag.SetValue($profile, $false)
        Invoke-UiMethod 'ShowProtectionState' @()
    }
}

function Test-RomReduxCharts {
    $auto = Get-UiField $form 'autoMeasure'
    if (!$auto.Visible -or $auto.Checked -or !$auto.Enabled) { throw "$language - startup measurement preference" }
    $profile = Get-UiField $form 'memory'
    if ((Get-UiField $form 'chartBar').Visible) { throw 'Empty chart toolbar' }
    $samples = @(412, -128, 286, 302, -205, 680, 110, -360, 512, 291, -103, 398)
    $day = [DateTime]::Today.AddDays(1 - $samples.Length).AddHours(12)
    foreach ($value in $samples) {
        $entry = [RomRedux.HistoryEntry]::new()
        $entry.When = $day
        $day = $day.AddDays(1)
        $entry.Action = if ($value -gt 0) { 'compress' } else { 'decompress' }
        $entry.Algorithm = 'Lzx'
        $entry.Files = 82; $entry.Changed = 69; $entry.Skipped = 13; $entry.Seconds = 14
        $entry.Path = 'D:\Games\Oyunlar'
        $entry.Before = 2GB; $entry.After = 2GB - $value * 1MB
        $profile.History.Add($entry)
    }
    Invoke-UiMethod 'FillHistory' @()
    $tabs.SelectedIndex = 2
    $chart = Get-UiField $form 'chart'
    $mode = Get-UiField $form 'chartMode'
    $period = Get-UiField $form 'chartPeriod'
    $caption = Get-UiField $form 'chartCaption'
    $period.SelectedIndex = 0
    [Windows.Forms.Application]::DoEvents()
    if (!$chart.Visible -or $chart.Height -lt 70 -or !$mode.Visible -or !$period.Visible -or
        !$caption.Text.Contains([RomRedux.Fmt]::Bytes(1528MB))) { throw "$language - cumulative chart $($caption.Text)" }
    Test-ControlBounds $form
    Save-RomReduxExample '09-savings'
    $mode.SelectedIndex = 1
    $key = [Windows.Forms.KeyEventArgs]::new([Windows.Forms.Keys]::End)
    $chart.GetType().GetMethod('OnKeyDown', [Reflection.BindingFlags]'NonPublic,Instance').Invoke($chart, @($key))
    if (!$key.Handled -or !$caption.Text.Contains([RomRedux.Fmt]::Bytes(398MB))) { throw "$language - chart key $($caption.Text)" }
    [Windows.Forms.Application]::DoEvents()
    Save-RomReduxExample '10-changes'
    foreach ($n in 1..3) { $period.SelectedIndex = $n }
    $tabs.SelectedIndex = 0
}

# The dialog is modal: a timer inside its message loop reads it and closes it.
function Test-RomReduxNotices {
    $link = Get-UiLinks $form | Where-Object Text -eq ([RomRedux.L]::T('Lisanslar'))
    if (@($link).Count -ne 1 -or -not $link.Visible) { throw "$language $Theme - licence link missing" }
    $seen = @{}
    $timer = [Windows.Forms.Timer]::new()
    $timer.Interval = 200
    $timer.add_Tick({
        $timer.Stop()
        $box = @($form.OwnedForms)[0]
        try {
            $field = $box.Controls[0]
            $seen.Title = $box.Text
            $seen.Text = $field.Text
            $seen.ReadOnly = $field.ReadOnly
            $seen.Inside = $box.ClientSize.Width -le $form.ClientSize.Width -and $box.ClientSize.Height -le $form.ClientSize.Height
            $seen.Lines = $field.GetLineFromCharIndex($field.TextLength) + 1
            if ($Pictures -and $language -eq 'tr') {
                $image = [Drawing.Bitmap]::new($box.Width, $box.Height)
                try {
                    $box.DrawToBitmap($image, [Drawing.Rectangle]::new(0, 0, $image.Width, $image.Height))
                    $stream = [IO.File]::Open((Join-Path (Get-Item -LiteralPath $Pictures).FullName '12-licences.png'), 'CreateNew', 'Write', 'None')
                    try { $image.Save($stream, [Drawing.Imaging.ImageFormat]::Png) } finally { $stream.Dispose() }
                } finally { $image.Dispose() }
            }
        } finally { $box.Close() }
    })
    try {
        $timer.Start()
        Invoke-UiMethod 'ShowNotices' @()
    } finally { $timer.Dispose() }
    $stored = [RomRedux.MainForm].Assembly.GetType('RomRedux.Updater', $true).GetMethod('Notices').Invoke($null, @())
    if ($seen.Title -ne $link.Text -or -not $seen.ReadOnly -or -not $seen.Inside -or
        $seen.Text -cne $stored.Replace("`n", "`r`n") -or $stored.Length -lt 50000 -or $seen.Lines -lt 500 -or
        $stored -notmatch 'MIT License' -or $stored -notmatch '\.NET Runtime' -or $stored -match "`r") {
        throw "$language $Theme - licence window: '$($seen.Title)' $($seen.Lines) lines"
    }
    if (@($form.OwnedForms).Count -ne 0) { throw 'Licence window stayed open' }
}

function Get-UiLinks($parent) {
    foreach ($child in $parent.Controls) {
        if ($child -is [Windows.Forms.LinkLabel]) { $child }
        if ($child.HasChildren) { Get-UiLinks $child }
    }
}

function Test-RomReduxProgress {
    if ($language -ne 'tr') { return }
    $status = [RomRedux.Engine]::new($null)
    $status.Working = $true; $status.Phase = 'Sıkıştırılıyor'
    $status.TotalBytes = 10GB; $status.DoneBytes = 6GB
    $status.TotalFiles = 1250; $status.DoneFiles = 750
    $status.CurrentFile = 'D:\Games\Oyunlar\Paketler\data.bin'
    $prop = $form.GetType().GetField('engine', 'NonPublic,Instance')
    $prop.SetValue($form, $status)
    try {
        Invoke-UiMethod 'SetBusy' @($true)
        $status.Work.Start()
        Start-Sleep -Milliseconds 2100
        Invoke-UiMethod 'OnTick' @($null, [EventArgs]::Empty)
        [Windows.Forms.Application]::DoEvents()
        if ((Get-UiField $form 'progress').Value -ne 600 -or (Get-UiField $form 'progressText').Text -notlike '*kalan*' -or
            (Get-UiField $form 'currentFile').Text -ne $status.CurrentFile -or (Get-UiField $form 'autoMeasure').Enabled) {
            throw 'Live progress or remaining time'
        }
        Test-ControlBounds $form
        Save-RomReduxExample '11-progress'
    }
    finally {
        $status.Work.Stop()
        $prop.SetValue($form, $null)
        Invoke-UiMethod 'SetBusy' @($false)
    }
}

$views = 0
$protectionViews = 0
foreach ($item in [RomRedux.L]::Languages) {
    $language = $env:ROMREDUX_LANG = $item.Item1
    $file = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName())
    $form = [RomRedux.MainForm]::new($file)
    try {
        $form.StartPosition = 'Manual'
        $form.Location = [Drawing.Point]::new(-6000, 0)
        $form.Show()
        [Windows.Forms.Application]::DoEvents()
        (Get-UiField $form 'tick').Stop()
        $tabs = Get-UiField $form 'tabs'
        $disks = Get-UiField $form 'disks'
        $disks.Height = 8 * $disks.RowHeight
        $list = Get-UiField $form 'targets'
        $welcome = Get-UiField $form 'welcome'
        $selection = Get-UiField $form 'selectionBar'
        $sizeText = Get-UiField $form 'totalSize'
        $gain = Get-UiField $form 'estimatedGain'
        $count = Get-UiField $form 'selectedCount'
        $compress = Get-UiField $form 'compress'
        $normal = $form.Size
        $form.Size = $form.MinimumSize
        [Windows.Forms.Application]::DoEvents()
        if (-not $welcome.Visible -or -not $welcome.AllowDrop -or $selection.Visible -or $list.Visible -or
            (Get-UiField $form 'algorithm').Visible -or (Get-UiField $form 'progress').Visible -or
            (Get-UiField $form 'adminStrip').Visible -or $welcome.HorizontalScroll.Visible -or $welcome.VerticalScroll.Visible) {
            throw "$language - unexpected first run controls"
        }
        Test-ControlBounds $form
        Save-RomReduxExample '01-start'
        Test-RomReduxProtectionBar 'SaveFailed' '07-retry'
        $tabs.SelectedIndex = 3
        Test-RomReduxProtectionBar 'NeedsReview' '08-review'
        $protectionViews += 2
        $tabs.SelectedIndex = 0
        $form.Size = $normal
        foreach ($n in 1..30) {
            $path = "D:\Games\Example & Tools\$n"
            $null = $list.Items.Add((Invoke-UiMethod 'NewRow' @($path)))
            $r = [RomRedux.TargetResult]::new()
            $r.Path = $path; $r.Files = 4; $r.Logical = 32GB; $r.DiskAfter = 23GB; $r.EstimatedGain = 5GB
            Invoke-UiMethod 'ShowRow' @($r, 'measure', $false)
        }
        Invoke-UiMethod 'RefreshSelection' @()
        $list.Items[0].Selected = $true
        if ($welcome.Visible -or -not $list.Visible -or -not $selection.Visible -or $count.Text -ne '30 / 30' -or
            $sizeText.Text -ne [RomRedux.Fmt]::Bytes(960GB) -or $gain.Text -ne "≈ $([RomRedux.Fmt]::Bytes(150GB))") {
            throw "$language - initial totals or highlighted row changed the selection"
        }
        [Windows.Forms.Application]::DoEvents()
        Test-TableDividers $list
        Test-InnerDividers $list
        Save-RomReduxExample '02-selected'
        $form.Size = $form.MinimumSize
        [Windows.Forms.Application]::DoEvents()
        Test-TableDividers $list
        Save-RomReduxExample '03-compact'
        $tabs.SelectedIndex = 1
        $ideas = Get-UiField $form 'suggestions'
        Invoke-UiMethod 'SortSuggestions' @(4)
        [Windows.Forms.Application]::DoEvents()
        Test-TableDividers $ideas
        $compact = $ideas.Columns[4].Width
        $form.Size = $normal
        [Windows.Forms.Application]::DoEvents()
        if ($ideas.Columns[4].Width -le $compact) { throw 'Suggestion did not grow with the window' }
        Test-InnerDividers $ideas
        $form.Size = $form.MinimumSize
        $tabs.SelectedIndex = 0
        [Windows.Forms.Application]::DoEvents()
        Test-RomReduxCharts
        Test-RomReduxProgress
        Test-RomReduxNotices
        $form.Size = $normal
        foreach ($row in $list.Items) { $row.Checked = $false }
        if ($count.Text -ne '0 / 30' -or $compress.Enabled -or $sizeText.Text -ne '–' -or $gain.Text -ne '–') { throw 'Empty selection' }
        $list.Items[1].Checked = $true
        if (-not $compress.Enabled -or $sizeText.Text -ne [RomRedux.Fmt]::Bytes(32GB) -or
            $gain.Text -ne "≈ $([RomRedux.Fmt]::Bytes(5GB))") { throw 'A checked row did not update the total' }
        $list.Items[0].Checked = $true
        Invoke-UiMethod 'RemoveSelected' @()
        if ($count.Text -ne '1 / 29' -or $sizeText.Text -ne [RomRedux.Fmt]::Bytes(32GB)) { throw 'Stale total after removal' }
        Invoke-UiMethod 'SetBusy' @($true)
        $list.Items[0].Checked = $false
        if (-not $list.Items[0].Checked -or -not (Get-UiField $form 'stop').Visible -or $compress.Visible) { throw 'Run selection changed' }
        Invoke-UiMethod 'SetBusy' @($false)
        (Get-UiField $form 'result').Text = 'Output'
        (Get-UiField $form 'updateText').Text = [RomRedux.L]::F('Yeni sürüm var: RomRedux {0} (bu kopya {1}).', @('1.2.3', '1.2.2'))
        (Get-UiField $form 'updateStrip').Visible = $true
        (Get-UiField $form 'currentFile').Text = 'D:\A & B\' + ('example\' * 24)
        foreach ($size in @($form.Size, $form.MinimumSize, $form.Size)) {
            $form.Size = $size
            foreach ($index in 0..3) {
                $tabs.SelectedIndex = $index
                (Get-UiField $form 'checkNote').Text = [RomRedux.L]::F('GitHub şimdilik yeni soru kabul etmiyor; {0} sonra yeniden dene.', @('17.12.2026 23:12'))
                [Windows.Forms.Application]::DoEvents()
                Test-ControlBounds $form
                if ($index -eq 1) { Test-TableDividers $ideas }
                if ($index -eq 0) {
                    Test-TableDividers $list
                    if ($list.ClientSize.Height -lt 2 * $list.Font.Height + 16) { throw "$language $Theme - list too short $($list.ClientSize)" }
                    if ($gain.PointToScreen([Drawing.Point]::Empty).X + $gain.Width -ge
                        (Get-UiField $form 'measure').PointToScreen([Drawing.Point]::Empty).X) { throw "$language - totals overlap the buttons" }
                    Invoke-UiMethod 'SetBusy' @($true)
                    [Windows.Forms.Application]::DoEvents()
                    Test-ControlBounds $form
                    if ((Get-UiField $form 'pause').Top -ne (Get-UiField $form 'stop').Top) { throw "$language $Theme - stop wrapped away from pause" }
                    Invoke-UiMethod 'SetBusy' @($false)
                    if (-not $disks.Parent.VerticalScroll.Visible) { throw 'Extra drives are unreachable' }
                    if ($list.Columns[5].Width -lt [Windows.Forms.TextRenderer]::MeasureText($list.Columns[5].Text, $list.Font).Width) { throw "$language - clipped date heading" }
                }
                $views++
            }
        }
        # A scaled desktop may be shorter than the design minimum. Every row must still be reachable.
        $area = [Drawing.Rectangle]::new(-6000, 0, 906, 485)
        $form.GetType().GetMethod('FitScreen', [Reflection.BindingFlags]'NonPublic,Instance').Invoke($form, @($area))
        [Windows.Forms.Application]::DoEvents()
        if (-not $area.Contains($form.Bounds) -or -not $form.VerticalScroll.Visible) { throw 'Window exceeds the work area' }
        $form.AutoScrollPosition = [Drawing.Point]::new(0, $form.Controls[0].Height)
        if ($form.Controls[0].Bottom -gt $form.ClientSize.Height + 1) { throw 'Settings are unreachable' }
    }
    finally {
        $form.Dispose()
        foreach ($suffix in @('', '.protection.json', '.lock')) { [IO.File]::Delete($file + $suffix) }
    }
}
"Windows $Theme - $views views passed."
"Windows $Theme - pinned outer edges, resizable inner dividers, sorting, auto-fit and full timestamps passed."
"Windows $Theme - $protectionViews protection alerts passed."
