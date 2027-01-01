# Run in a new pwsh process for each theme. No measurement, scan or compression.
param([string]$Dll = "$PSScriptRoot\..\app\RomRedux.dll", [ValidateSet('light','dark')]$Theme = 'light', [string]$Pictures)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type -Path $Dll
[Windows.Forms.Application]::EnableVisualStyles()
[Windows.Forms.Application]::SetCompatibleTextRenderingDefault($false) # as in the program: it changes the size of a button
$null = [Windows.Forms.Application]::SetHighDpiMode('SystemAware')
[RomRedux.MainForm].Assembly.GetType('RomRedux.Theme').GetMethod('Use').Invoke($null, @($Theme))
$env:ROMREDUX_DISABLE_UPDATE_CHECK = '1'

# Query the real Win32 header, including the native resize cursor area.
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class RomReduxDivider
{
    [DllImport("user32.dll")] static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32.dll")] static extern uint GetPixel(nint dc, int x, int y);
    [DllImport("user32.dll")] public static extern bool ShowWindow(nint hwnd, int how);
    public static void Key(nint hwnd, int key) { Send(hwnd, 0x100, key, 0); }
    public static uint Pixel(nint hwnd, int x, int y)
    {
        nint dc = GetDC(hwnd);
        try { return GetPixel(dc, x, y); } finally { ReleaseDC(hwnd, dc); }
    }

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

# The totals line asks for the protected folders' sizes: answered here, so no test reads the whole Windows folder.
$asm = [RomRedux.MainForm].Assembly
$sizes = $asm.GetType('RomRedux.FolderSizes').GetField('known', [Reflection.BindingFlags]'NonPublic,Static').GetValue($null)
foreach ($path in $asm.GetType('RomRedux.Engine').GetField('BuiltInProtected').GetValue($null)) {
    $sizes[$path] = [ValueTuple[Nullable[long], bool, datetime]]::new(1GB, $false, [datetime]::UtcNow)
}

# The closed window may hold its lock for a moment longer on a busy computer.
function Remove-TestProfile([string]$file) {
    foreach ($suffix in @('', '.protection.json', '.lock')) {
        for ($try = 1; ; $try++) {
            try { [IO.File]::Delete($file + $suffix); break }
            catch { if ($try -ge 50) { throw }; [Threading.Thread]::Sleep(100) }
        }
    }
}
function Test-TableWidth($view) {
    $gap = $view.ClientSize.Width - ($view.Columns | Measure-Object Width -Sum).Sum
    if ($gap -lt 0 -or $gap -gt 1) { throw "$language $Theme - table gap $gap on $($view.ClientSize)" }
}

function Test-TableDividers($view) {
    Test-TableWidth $view
    $last = $view.Columns.Count - 1
    for ($i = 0; $i -le $last; $i++) {
        $edge = if ($view.Columns[$last].Width -eq 0) { $last - 1 } else { $last }
        if ($i -gt $edge) { continue }
        if ([RomReduxDivider]::Resizable($view.Handle, $i) -ne ($i -lt $edge)) {
            throw "$language $Theme - unexpected resize handle on column $i of $last"
        }
    }
    if ($view.Columns[$last].Width -eq 0) { return } # no room beside the methods for the date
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

# "Show desktop" minimises the test's window too, and a minimised window has no inside to check.
function Restore-UiForm {
    if ($form.WindowState -ne 'Minimized') { return }
    $form.WindowState = 'Normal'
    [Windows.Forms.Application]::DoEvents()
}

function Test-ControlBounds($parent) {
    if ($parent -eq $form) {
        Restore-UiForm
        try { Test-ControlsInside $form } catch {
            if ($form.WindowState -ne 'Minimized') { throw }
            Restore-UiForm
            Test-ControlsInside $form
        }
    } else { Test-ControlsInside $parent }
}

function Test-ControlsInside($parent) {
    foreach ($child in $parent.Controls) {
        if (-not $child.Visible -or $parent.AutoScroll) { continue }
        if ($child.GetType().Name -in 'ThemedButton','ThemedCombo' -and $child.Height -ne (Get-UiField $form 'language').Height) {
            throw "$language $Theme tab $index - '$($child.Text)' is $($child.Height) high, not $((Get-UiField $form 'language').Height)"
        }
        if ($child.GetType().Name -eq 'ThemedButton' -and $child.Width -lt $child.GetPreferredSize([Drawing.Size]::Empty).Width) {
            throw "$language $Theme tab $index - '$($child.Text)' is cut off at $($child.Width)"
        }
        if ($child.Left -lt 0 -or $child.Top -lt 0 -or $child.Right -gt $parent.ClientSize.Width + 1 -or $child.Bottom -gt $parent.ClientSize.Height + 1) {
            throw "$language $Theme tab $index - $($child.GetType().Name) '$($child.Text)' $($child.Bounds) outside $($parent.ClientSize)"
        }
        Test-ControlsInside $child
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
    if ($auto.Checked -or !$auto.Enabled) { throw "$language - startup measurement preference" }
    $middles = foreach ($name in 'readingNote', 'remove') {
        $part = Get-UiField $form $name
        $form.PointToClient($part.PointToScreen([Drawing.Point]::Empty)).Y + $part.Height / 2
    }
    $spread = $middles | Measure-Object -Minimum -Maximum
    if ($spread.Maximum - $spread.Minimum -gt 1) { throw "$language $Theme - note and buttons not on one line: $middles" }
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
    # Decompressing a record is on the right-click menu, and only over a record.
    $tree = Get-UiField $form 'history'
    $menu = $tree.ContextMenuStrip
    $opening = $menu.GetType().GetMethod('OnOpening', [Reflection.BindingFlags]'NonPublic,Instance')
    $tree.SelectedNode = $null
    $none = [ComponentModel.CancelEventArgs]::new()
    $opening.Invoke($menu, @($none))
    $tree.SelectedNode = $tree.Nodes[0]
    $some = [ComponentModel.CancelEventArgs]::new()
    $opening.Invoke($menu, @($some))
    if (!$none.Cancel -or $some.Cancel -or $menu.Items.Count -ne 1 -or !$menu.Items[0].Enabled -or
        $menu.Items[0].Text -ne [RomRedux.L]::T('Seçileni geri aç')) { throw "$language - history menu" }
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
    $tabs.SelectedIndex = 4
    [Windows.Forms.Application]::DoEvents()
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
    $tabs.SelectedIndex = 0
}

# The guide: every topic opens in this language, inside the parent window.
function Test-RomReduxGuide {
    $type = [RomRedux.MainForm].Assembly
    $memory = Get-UiField $form 'memory'
    $profile = $memory.GetType().GetProperty('ProfileFile', [Reflection.BindingFlags]'Instance,Public,NonPublic').GetValue($memory)
    $topics = $type.GetType('RomRedux.Guide', $true).GetMethod('Sections', [Reflection.BindingFlags]'Static,NonPublic').Invoke($null, @($profile))
    $tabs.SelectedIndex = 4
    [Windows.Forms.Application]::DoEvents()
    foreach ($text in [RomRedux.L]::T('Rehber'), [RomRedux.L]::T("RomRedux`u{2019}u kaldır")) {
        $found = @(Get-UiLinks $form | Where-Object Text -eq $text)
        if ($found.Count -ne 1 -or -not $found[0].Visible) { throw "$language $Theme - button missing: $text" }
    }
    $seen = @{ Good = 0 }
    $timer = [Windows.Forms.Timer]::new()
    $timer.Interval = 200
    $timer.add_Tick({
        $timer.Stop()
        $box = @($form.OwnedForms)[0]
        try {
            $list = $box.Controls[0].Controls[0].Controls[0]
            $page = $box.Controls[0].Controls[0].Controls[1]
            $seen.Title = $box.Text
            $seen.Inside = $box.ClientSize.Width -le $form.ClientSize.Width -and $box.ClientSize.Height -le $form.ClientSize.Height
            $seen.Names = $list.PreferredSize.Width -le 0 -or @($list.Items | Where-Object { [Windows.Forms.TextRenderer]::MeasureText($_, $list.Font).Width -gt $list.ClientSize.Width })
            for ($i = 0; $i -lt $list.Items.Count; $i++) {
                $list.SelectedIndex = $i
                [Windows.Forms.Application]::DoEvents()
                if ($page.Controls[0].Text -ceq $topics[$i].Item1 -and $page.Controls[1].ReadOnly -and
                    $page.Controls[1].Text -ceq $topics[$i].Item2.Replace("`n", "`r`n")) { $seen.Good++ } else { $seen.Bad = "$i '$($page.Controls[0].Text)' '$($page.Controls[1].Text)'" }
                if ($Pictures -and $language -eq 'tr' -and $i -in 0, 17) {
                    $image = [Drawing.Bitmap]::new($box.Width, $box.Height)
                    try {
                        $box.DrawToBitmap($image, [Drawing.Rectangle]::new(0, 0, $image.Width, $image.Height))
                        $image.Save((Join-Path (Get-Item -LiteralPath $Pictures).FullName "13-guide-$i.png"), [Drawing.Imaging.ImageFormat]::Png)
                    } finally { $image.Dispose() }
                }
            }
        } finally { $box.Close() }
    })
    try {
        $timer.Start()
        Invoke-UiMethod 'ShowGuide' @()
    } finally { $timer.Dispose() }
    if ($seen.Title -ne [RomRedux.L]::T('Rehber') -or -not $seen.Inside -or $topics.Count -ne 19 -or $seen.Good -ne 19) {
        throw "$language $Theme - guide: '$($seen.Title)' $($seen.Good) topics, not $($seen.Bad)"
    }
    if ($seen.Names) { throw "$language $Theme - guide topic cut off: $($seen.Names -join ' | ')" }
    if (@($form.OwnedForms).Count -ne 0) { throw 'Guide stayed open' }
    Save-RomReduxExample '13-settings'
    $tabs.SelectedIndex = 0
}

# The tour: every step by the buttons and the keys, with its card inside the window and beside the part it is about.
function Test-RomReduxTour {
    $bits = [Reflection.BindingFlags]'Static,Instance,Public,NonPublic'
    $steps = @($asm.GetType('RomRedux.Tour').GetMethod('Steps', $bits).Invoke($null, @()))
    $tabs.SelectedIndex = 4
    [Windows.Forms.Application]::DoEvents()
    $start = @(Get-UiLinks $form | Where-Object Text -eq ([RomRedux.L]::T('Turu başlat')))
    if ($start.Count -ne 1 -or -not $start[0].Visible) { throw "$language $Theme - no button for the tour" }
    $start[0].PerformClick()
    [Windows.Forms.Application]::DoEvents()
    $view = Get-UiField $form 'tour'
    if (-not $view -or -not $view.Visible) { throw "$language $Theme - the tour did not open" }
    $card = Get-UiField $view 'card'
    $press = { param($key) $m = [Windows.Forms.Message]::new(); $null = $view.GetType().GetMethod('ProcessCmdKey', $bits).Invoke($view, @($m, [Windows.Forms.Keys]$key)); [Windows.Forms.Application]::DoEvents() }
    $button = { param($name) (Get-UiField $view $name).PerformClick(); [Windows.Forms.Application]::DoEvents() }
    $check = {
        param([int]$i)
        $where = "$language $Theme - tour step $($i + 1)"
        if ((Get-UiField $view 'step') -ne $i -or $tabs.SelectedIndex -ne $steps[$i].Tab) { throw "$where - at $(Get-UiField $view 'step') on tab $($tabs.SelectedIndex)" }
        if ((Get-UiField $view 'title').Text -cne $steps[$i].Title -or (Get-UiField $view 'text').Text -cne $steps[$i].Text) { throw "$where - wrong text" }
        if (-not $view.ClientRectangle.Contains($card.Bounds)) { throw "$where - card outside: $($card.Bounds) in $($view.ClientSize)" }
        foreach ($name in 'title', 'text', 'skip', 'back', 'next') {
            $part = Get-UiField $view $name
            if ($part.Visible -and -not $card.RectangleToScreen($card.ClientRectangle).Contains($part.Parent.RectangleToScreen($part.Bounds))) { throw "$where - $name is cut off" }
        }
        if ((Get-UiField $view 'back').Visible -ne ($i -gt 0) -or (Get-UiField $view 'skip').Visible -ne ($i -lt $steps.Count - 1)) { throw "$where - wrong buttons" }
        $spot = Get-UiField $view 'to'
        if (($i -gt 0) -eq $spot.IsEmpty) { throw "$where - nothing is shown: $spot" }
        # A small part is never covered by its own explanation.
        if ($spot.Height -gt 0 -and $spot.Height -lt $view.Height / 3 -and $spot.IntersectsWith([Drawing.RectangleF]$card.Bounds)) { throw "$where - the card covers it" }
    }
    & $check 0
    for ($i = 1; $i -lt $steps.Count; $i++) { & $button 'next'; & $check $i }
    & $press 'Right'; & $check ($steps.Count - 1)
    & $button 'back'; & $check ($steps.Count - 2)
    & $press 'Left'; & $check ($steps.Count - 3)
    & $press 'Right'; & $check ($steps.Count - 2)
    & $button 'next'
    & $button 'next'
    if ((Get-UiField $form 'tour') -or -not $view.IsDisposed -or $tabs.SelectedIndex -ne 4) { throw "$language $Theme - the tour did not end where it began" }
    foreach ($end in 'skip', 'Escape') {
        Invoke-UiMethod 'StartTour' @(,$null)
        $view = Get-UiField $form 'tour'
        if ($end -eq 'skip') { & $button 'skip' } else { & $press $end }
        if ((Get-UiField $form 'tour') -or $tabs.SelectedIndex -ne 4) { throw "$language $Theme - $end did not close the tour" }
    }
    $tabs.SelectedIndex = 0
}

# What the drives and a result say about themselves.
function Test-RomReduxNotes {
    $bits = [Reflection.BindingFlags]'Static,Public,NonPublic'
    $panel = $asm.GetType('RomRedux.DiskPanel')
    if ($null -ne $panel.GetMethod('Note', $bits).Invoke($null, @('NTFS')) -or $panel.GetMethod('Note', $bits).Invoke($null, @('exFAT')) -notlike '*exFAT*') { throw "$language - drive note" }
    $drive = [ValueTuple[string, string]]
    $scan = $panel.GetMethods($bits) | Where-Object { $_.Name -eq 'ScanNote' -and $_.GetParameters().Count -eq 3 }
    $idea = { param($path) $s = [RomRedux.Suggestion]::new(); $s.Path = $path; $s }
    $say = { param($drives, $roots, $found) $scan.Invoke($null, @([ValueTuple[string, string][]]$drives, [string[]]$roots, [RomRedux.Suggestion[]]$found)) }
    $all = & $say @($drive::new('C:\', 'NTFS'), $drive::new('D:\', 'exFAT'), $drive::new('E:\', 'NTFS'), $drive::new('F:\', 'NTFS')) @('C:\', 'F:\') @((& $idea 'C:\Games\A'), (& $idea 'C:\Games\B'), (& $idea 'F:\C'))
    $each = [RomRedux.L]::T('{0} ({1:N0} öneri)')
    $want = ([RomRedux.L]::T('Taranan diskler: {0}.') -f "$($each -f 'C:', 2), $($each -f 'F:', 1)") + ' ' + ([RomRedux.L]::T('NTFS olmadığı için atlanan: {0}.') -f 'D: (exFAT)') + ' ' + ([RomRedux.L]::T('İşaretli olmadığı için taranmayan: {0}.') -f 'E:')
    if ($all -cne $want) { throw "$language - scan note: $all" }
    # The boxes of the drives: what is ticked is what a scan looks at, and the choice is remembered.
    $disks = Get-UiField $form 'disks'
    $memory = Get-UiField $form 'memory'
    $inside = [Reflection.BindingFlags]'Instance,Public,NonPublic'
    $scans = { ,[string[]]$panel.GetMethod('ToScan', $inside).Invoke($disks, @()) }
    $boxes = (Get-UiField $disks 'boxes')
    $root = [IO.Path]::GetPathRoot([Environment]::SystemDirectory)
    $box = $boxes[$root]
    if (!$box -or !$box.Enabled -or !$box.Checked -or (& $scans) -notcontains $root) { throw "$language - the system drive is not chosen by itself" }
    if (![RomRedux.Memory]::new().GetType().GetMethod('Scans', $inside).Invoke([RomRedux.Memory]::new(), @('Z:\'))) { throw "$language - a newly connected drive is not chosen by itself" }
    if (!$disks.ClientRectangle.Contains($box.Bounds) -or $box.PreferredSize.Height -gt $box.Height) { throw "$language - the drive's box does not fit" }
    $box.Checked = $false
    if ((& $scans) -contains $root -or $memory.ScanDisks[$root] -ne $false) { throw "$language - an unticked drive is scanned" }
    $tall = $disks.Height # other checks here stand in for a computer with many drives
    $disks.Reload()
    $disks.Height = $tall
    if ($box.IsDisposed -or $box.Checked) { throw "$language - reading the drives again lost the choice" }
    $click = [Windows.Forms.MouseEventArgs]::new('Left', 1, $disks.Width - 5, $box.Top + 5, 0)
    $null = $panel.GetMethod('OnMouseClick', $inside).Invoke($disks, @($click))
    if (!$box.Checked -or !$memory.ScanDisks[$root]) { throw "$language - a click on the row did not choose the drive" }
    Invoke-UiMethod 'SetBusy' @($true)
    if ($box.Enabled) { throw "$language - the drives can be changed during a run" }
    Invoke-UiMethod 'SetBusy' @($false)
    if (!$box.Enabled) { throw "$language - the drives stayed locked" }
    $watch = Get-UiField $form 'watchOption'
    if ($watch.Checked -or $memory.WatchFolders) { throw "$language - watching folders is not off by default" }
    $hollow = $asm.GetType('RomRedux.SelectionPreview').GetMethod('HollowNote', $bits)
    $result = { param([long]$before, [long]$after) $r = [RomRedux.TargetResult]::new(); $r.Path = 'D:\Example'; $r.DiskBefore = $before; $r.DiskAfter = $after; $r }
    $note = { param($r) $hollow.Invoke($null, @(,[RomRedux.TargetResult[]]@($r))) }
    if ((& $note (& $result 300MB 2MB)) -notlike "*$([RomRedux.Fmt]::Bytes(300MB))*$([RomRedux.Fmt]::Bytes(2MB))*") { throw "$language - a very large saving is not explained" }
    if ((& $note (& $result 300MB 150MB)) -or (& $note (& $result 20MB 1MB))) { throw "$language - an ordinary saving is explained" }
}

# A question: the application's own font and buttons, inside the screen, and Esc answers no.
function Test-RomReduxMessage([string]$text, [string]$shot, [switch]$Compress) {
    $seen = @{}
    $timer = [Windows.Forms.Timer]::new()
    $timer.Interval = 200
    $timer.add_Tick({
        $timer.Stop()
        $box = @($form.OwnedForms)[0]
        try {
            $seen.Font = $box.CancelButton.Font.Name -eq $form.Font.Name
            $seen.Buttons = $box.AcceptButton.Text -eq [RomRedux.L]::T('Evet') -and $box.CancelButton.Text -eq [RomRedux.L]::T('Hayır')
            $edge = $box.CancelButton.PointToScreen([Drawing.Point]::new($box.CancelButton.Width, $box.CancelButton.Height))
            $seen.Inside = $box.Bounds.Contains($edge) -and $box.Height -le [Windows.Forms.Screen]::FromControl($form).WorkingArea.Height
            if ($Pictures -and $language -eq 'tr') {
                $image = [Drawing.Bitmap]::new($box.Width, $box.Height)
                try {
                    $box.DrawToBitmap($image, [Drawing.Rectangle]::new(0, 0, $image.Width, $image.Height))
                    $stream = [IO.File]::Open((Join-Path (Get-Item -LiteralPath $Pictures).FullName $shot), 'CreateNew', 'Write', 'None')
                    try { $image.Save($stream, [Drawing.Imaging.ImageFormat]::Png) } finally { $stream.Dispose() }
                } finally { $image.Dispose() }
            }
        } finally { $box.CancelButton.PerformClick() }
    })
    try {
        $timer.Start()
        # Compress with every row checked asks by itself; "no" must leave the window idle.
        $answer = if ($Compress) { Invoke-UiMethod 'Start' @('compress'); Get-UiField $form 'busy' } else { Invoke-UiMethod 'Ask' @($text) }
    } finally { $timer.Dispose() }
    if ($answer -ne $false -or -not $seen.Font -or -not $seen.Buttons -or -not $seen.Inside) {
        throw "$language $Theme - message window: answer '$answer', font $($seen.Font), buttons $($seen.Buttons), inside $($seen.Inside)"
    }
}

function Get-UiLinks($parent) {
    foreach ($child in $parent.Controls) {
        if ($child -is [Windows.Forms.Button]) { $child }
        if ($child.HasChildren) { Get-UiLinks $child }
    }
}

# Every method is in view, side by side above the buttons and the list, with its own figures. Text widths are measured as drawn.
# Compress without a method only asks for one. A measurement leaves the settings and the method open, a run does not.
function Test-RomReduxChoice {
    $view = Get-UiField $form 'preview'
    $view.Chosen = $false
    Invoke-UiMethod 'RefreshSelection' @()
    if ((Get-UiField $form 'estimatedGain').Text -ne [RomRedux.L]::T('Yöntem seç')) { throw "$language - gain shown without a method" }
    $seen = @{ Box = $false }
    $timer = [Windows.Forms.Timer]@{ Interval = 100 }
    $timer.add_Tick({ $timer.Stop(); $box = @($form.OwnedForms)[0]; $seen.Box = $null -ne $box; if ($box) { $box.Close() } })
    try { $timer.Start(); Invoke-UiMethod 'Start' @('compress') } finally { $timer.Dispose() }
    if (-not $seen.Box -or (Get-UiField $form 'busy')) { throw "$language - Compress did not ask for a method" }
    $view.Chosen = $true
    Invoke-UiMethod 'RefreshSelection' @()
    $measuring = $form.GetType().GetField('measuring', 'NonPublic, Instance')
    foreach ($reading in $true, $false) {
        $measuring.SetValue($form, $reading)
        Invoke-UiMethod 'SetBusy' @($true)
        foreach ($name in 'algorithm', 'autoMeasure', 'idleOption') {
            if ((Get-UiField $form $name).Enabled -ne $reading) { throw "$language - $name during a run (measuring: $reading)" }
        }
        if ((Get-UiField $form 'theme').Enabled) { throw "$language - theme open during a run" }
        Invoke-UiMethod 'SetBusy' @($false)
    }
}

# A folder with a DirectStorage game: Compress names it, and "no" leaves every file and the window as they were.
function Test-RomReduxGame {
    $base = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName())
    $null = [IO.Directory]::CreateDirectory((Join-Path $base 'bin'))
    try {
        $library = Join-Path $base 'bin\dstorage.dll'
        [IO.File]::WriteAllText($library, 'x' * 200000)
        $seen = @{ Text = $null; Ticks = 0 }
        $timer = [Windows.Forms.Timer]@{ Interval = 100 }
        $timer.add_Tick({
            $box = @($form.OwnedForms)[0]
            if (!$box) { return }
            $timer.Stop()
            $queue = [Collections.Generic.Queue[object]]::new()
            $queue.Enqueue($box)
            $texts = while ($queue.Count) { $c = $queue.Dequeue(); $c.Text; foreach ($child in $c.Controls) { $queue.Enqueue($child) } }
            $seen.Text = ($texts -join "`n").Replace("`r", '')
            $box.CancelButton.PerformClick()
        })
        $clock = [Diagnostics.Stopwatch]::StartNew()
        # The program has this from its message loop; here the closed dialogs have taken it away.
        $context = [Threading.SynchronizationContext]::Current
        [Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Forms.WindowsFormsSynchronizationContext]::new())
        try {
            $timer.Start()
            $task = Invoke-UiMethod 'RunChecked' @('compress', [string[]]@($base), $null, $null)
            while (!$task.IsCompleted -and $clock.Elapsed.TotalSeconds -lt 60) { [Windows.Forms.Application]::DoEvents(); [Threading.Thread]::Sleep(10) }
        } finally { $timer.Dispose(); [Threading.SynchronizationContext]::SetSynchronizationContext($context) }
        if (!$task.IsCompleted -or $task.IsFaulted) { throw "$language - DirectStorage question: $($task.Exception)" }
        if (!$seen.Text -or !$seen.Text.Contains((Join-Path $base 'bin')) -or !$seen.Text.Contains('DirectStorage')) { throw "$language - DirectStorage game not named: $($seen.Text)" }
        if ((Get-UiField $form 'busy') -or (Get-UiField $form 'progressText').Text -ne [RomRedux.L]::T('Hazır')) { throw "$language - window not idle after no" }
        if ((compact.exe $library | Out-String) -notmatch '1[.,]0') { throw "$language - a file was compressed after no" }
    } finally { [IO.Directory]::Delete($base, $true) }
}

# Measures and compresses a real folder: the result and the history say what was estimated and what was saved.
function Test-RomReduxEstimate {
    $base = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName())
    $null = [IO.Directory]::CreateDirectory($base)
    $context = [Threading.SynchronizationContext]::Current
    try {
        [IO.File]::WriteAllText((Join-Path $base 'sample.txt'), 'RomRedux ' * 500000)
        Invoke-UiMethod 'AddTargets' @([string[]]@($base), $false)
        foreach ($action in 'measure', 'compress') {
            # Every wait below ends a message loop, and that takes the context away.
            [Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Forms.WindowsFormsSynchronizationContext]::new())
            $clock = [Diagnostics.Stopwatch]::StartNew()
            $task = Invoke-UiMethod 'RunChecked' @($action, [string[]]@($base), $null, $null)
            while (!$task.IsCompleted -and $clock.Elapsed.TotalSeconds -lt 60) { [Windows.Forms.Application]::DoEvents(); [Threading.Thread]::Sleep(10) }
            if (!$task.IsCompleted -or $task.IsFaulted) { throw "$language - $action for the estimate: $($task.Exception)" }
        }
        $flags = [Reflection.BindingFlags]'Public,NonPublic,Instance,Static'
        $entry = @((Get-UiField $form 'memory').History)[-1]
        if (!($entry.Estimated -gt 0) -or $entry.Before -le $entry.After) { throw "$language - estimate $($entry.Estimated), $($entry.Before) -> $($entry.After)" }
        $run = [Array]::CreateInstance($entry.GetType(), 1); $run[0] = $entry
        $note = [RomRedux.MainForm].Assembly.GetType('RomRedux.SelectionPreview').GetMethod('EstimateNote', $flags).Invoke($null, @(, $run))
        $text = (Get-UiField $form 'result').Text
        if (!$note -or !$text.Contains($note)) { throw "$language - estimate beside the saving: $text" }
        "Windows $Theme - $note"
    } finally { [Threading.SynchronizationContext]::SetSynchronizationContext($context); [IO.Directory]::Delete($base, $true) }
}

function Test-RomReduxMethods {
    $methods = Get-UiField $form 'algorithm'
    $end = $methods.PointToScreen([Drawing.Point]::Empty).Y + $methods.Height
    if (!$methods.Visible -or $methods.Items.Count -ne 4 -or $end -gt $list.PointToScreen([Drawing.Point]::Empty).Y -or
        $end -gt (Get-UiField $form 'measure').PointToScreen([Drawing.Point]::Empty).Y) { throw "$language $Theme - method list place" }
    $first = $methods.GetItemRectangle(0)
    foreach ($n in 0..3) {
        $card = $methods.GetItemRectangle($n)
        if ($card.Top -ne $first.Top -or $card.Left -ne $n * $first.Width -or
            $card.Right -gt $methods.ClientSize.Width + 1 -or $card.Bottom -gt $methods.ClientSize.Height + 1) { throw "$language $Theme - method $n at $card in $($methods.ClientSize)" }
    }
    $bold = [Drawing.Font]::new($methods.Font, [Drawing.FontStyle]::Bold)
    try {
        foreach ($item in $methods.Items) {
            if ($item.ToString() -notlike "*$([RomRedux.L]::T('Tahmini boyut')) ≈*$([RomRedux.L]::T('Kazanç')) ≈*") { throw "$language - method figures: $item" }
            $flags = [Reflection.BindingFlags]'Public,NonPublic,Instance'
            foreach ($pair in @(@('Tahmini boyut','Size',$methods.Font), @('Kazanç','Saving',$bold))) {
                $value = $item.GetType().GetField($pair[1], $flags).GetValue($item)
                $wide = [Windows.Forms.TextRenderer]::MeasureText([RomRedux.L]::T($pair[0]), $methods.Font).Width + [Windows.Forms.TextRenderer]::MeasureText($value, $pair[2]).Width
                if ($wide -gt $first.Width) { throw "$language $Theme - method figure cut: $value ($wide of $($first.Width))" }
            }
        }
    } finally { $bold.Dispose() }
}

# Reads what stands on the screen: a picture taken of the control draws every card anew and hides one left marked.
# Off the screen nothing can be read, so the window is on it, all but transparent and without focus.
function Test-RomReduxMethodMark {
    $window = [Windows.Forms.Form]@{ StartPosition = 'Manual'; ShowInTaskbar = $false; FormBorderStyle = 'None'; Opacity = 0.01 }
    try {
        $window.ClientSize = [Drawing.Size]::new(800, 90)
        $cards = [Activator]::CreateInstance([RomRedux.MainForm].Assembly.GetType('RomRedux.MethodList'), @($window.Font))
        $window.Controls.Add($cards)
        foreach ($label in 'A — a','B — b','C — c','D — d') { $cards.Add($label) }
        $cards.SelectedIndex = 0
        $null = [RomReduxDivider]::ShowWindow($window.Handle, 8) # SW_SHOWNA
        $window.Visible = $true
        $cards.Fit($window.ClientRectangle)
        foreach ($key in 0,0x27,0x27,0x27,0x25,0x25,0x25) {
            if ($key) { [RomReduxDivider]::Key($cards.Handle, $key) }
            [Windows.Forms.Application]::DoEvents()
            $edges = 0..3 | ForEach-Object { $card = $cards.GetItemRectangle($_); [RomReduxDivider]::Pixel($cards.Handle, $card.Left + 1, $card.Top + 20) }
            if ($edges -contains [uint32]::MaxValue) { throw 'Method cards could not be read from the screen' }
            $others = @(0..3 | Where-Object { $_ -ne $cards.SelectedIndex } | ForEach-Object { $edges[$_] } | Sort-Object -Unique)
            if ($others.Count -ne 1 -or $others[0] -eq $edges[$cards.SelectedIndex]) { throw "$Theme - method marks at $($cards.SelectedIndex): $edges" }
        }
    } finally { $window.Dispose() }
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

# Another language or theme puts a new window over the same work: same process, marks, tab and place.
# Explanations are read-only text that can be selected, whole and in the colours of the page around it.
function Test-RomReduxWords($parent) {
    foreach ($child in $parent.Controls) {
        if ($child.GetType().Name -ne 'Words') { Test-RomReduxWords $child; continue }
        if (-not $child.Visible) { continue }
        $text = $child.Controls[0]
        $end = $text.GetPositionFromCharIndex($text.TextLength - 1).Y + [Windows.Forms.TextRenderer]::MeasureText('Ag', $text.Font).Height
        if (-not $text.ReadOnly -or $text.TabStop -or -not $text.CanSelect -or $end -gt $text.ClientSize.Height + 1 -or
            $text.BackColor -ne $child.Parent.BackColor -or $text.ForeColor -ne $child.ForeColor) {
            throw "$language $Theme - text not whole or not selectable: '$($text.Text)' ends at $end in $($text.ClientSize), $($text.BackColor) on $($child.Parent.BackColor)"
        }
    }
}

# A target that is gone is dimmed, leaves the count, comes back with its folder and goes with one click.
function Test-RomReduxMissing {
    $base = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName())
    $here = Join-Path $base 'Here'; $gone = Join-Path $base 'Gone'
    $null = New-Item -ItemType Directory $here
    $file = Join-Path $base 'memory.json'
    foreach ($language in [RomRedux.L]::Languages.Item1) {
        $env:ROMREDUX_LANG = $language
        $seed = [RomRedux.Memory]::Load($file)
        $seed.Targets = [Collections.Generic.List[string]]@($here, $gone)
        if (!$seed.Save()) { throw 'Unable to prepare the missing target' }
        $form = [RomRedux.MainForm]::new($file)
        try {
            $form.StartPosition = 'Manual'
            $form.Location = [Drawing.Point]::new(-6000, 20)
            $form.Show()
            $form.Size = $form.MinimumSize
            [Windows.Forms.Application]::DoEvents()
            $list = Get-UiField $form 'targets'
            $count = Get-UiField $form 'selectedCount'
            $button = Get-UiField $form 'removeMissing'
            function Look { $run = Invoke-UiMethod 'CheckMissing' @(); while (-not $run.IsCompleted) { [Windows.Forms.Application]::DoEvents() }; if ($run.IsFaulted) { throw $run.Exception } }
            $said = [RomRedux.L]::T('Bulunamadı')
            if ($count.Text -ne '1 / 1' -or -not (Get-UiField $form 'diskShare').Visible -or -not $button.Visible -or $list.Items[1].SubItems[4].Text -ne $said -or
                $list.Items[1].ForeColor -eq $list.Items[0].ForeColor -or $list.Items[0].SubItems[4].Text -eq $said) { throw "$language $Theme - missing target not shown: $($count.Text)" }
            Test-ControlBounds $form
            $bar = $button.Parent
            foreach ($part in $bar.Controls) { if ($part.Visible -and $part.Right -gt $bar.ClientSize.Width) { throw "$language $Theme - '$($part.Text)' is cut off beside the remove button" } }
            $right = $count.PointToScreen([Drawing.Point]::Empty).X + $count.Width
            $gain = Get-UiField $form 'estimatedGain'
            if ($gain.PointToScreen([Drawing.Point]::Empty).X + $gain.Width -ge (Get-UiField $form 'measure').PointToScreen([Drawing.Point]::Empty).X -or $right -gt $form.Right) { throw "$language $Theme - totals overlap the buttons" }
            Save-RomReduxExample '16-missing'
            $null = New-Item -ItemType Directory $gone
            Look
            if ($count.Text -ne '2 / 2' -or $button.Visible -or $list.Items[1].SubItems[4].Text -eq $said -or $list.Items[1].ForeColor -ne $list.Items[0].ForeColor) { throw "$language $Theme - returned target not counted: $($count.Text)" }
            [IO.Directory]::Delete($gone)
            Look
            $run = Invoke-UiMethod 'RemoveMissing' @()
            while (-not $run.IsCompleted) { [Windows.Forms.Application]::DoEvents() }
            if ($run.IsFaulted) { throw $run.Exception }
            if ($list.Items.Count -ne 1 -or $list.Items[0].Tag -ne $here -or $count.Text -ne '1 / 1' -or $button.Visible) { throw "$language $Theme - wrong rows removed" }
        } finally { $form.Dispose() }
    }
    Remove-Item -Recurse -LiteralPath $base
    $env:ROMREDUX_LANG = $null
    "Windows $Theme - missing targets passed."
}

function Test-RomReduxSwap {
    $program = [RomRedux.MainForm].Assembly.GetType('RomRedux.Program').GetField('Windows').GetValue($null)
    $env:ROMREDUX_LANG = $null
    $file = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName())
    $seed = [RomRedux.Memory]::Load($file)
    $seed.Language = 'tr'
    if (!$seed.Save()) { throw 'Unable to prepare the swap memory' }
    $start = $program.MainForm = [RomRedux.MainForm]::new($file)
    try {
        $start.StartPosition = 'Manual'
        $start.Location = [Drawing.Point]::new(-6000, 20)
        $start.Show()
        [Windows.Forms.Application]::DoEvents()
        $told = [RomRedux.MainForm].Assembly.GetType('RomRedux.TaskbarIcon').GetMethod('Read', [Reflection.BindingFlags]'NonPublic,Static')
        if ($told.Invoke($null, @($start.Handle, 5)) -ne 'RomRedux.App' -or $told.Invoke($null, @($start.Handle, 3)) -ne ([Environment]::ProcessPath + ',0') -or $null -eq $start.Icon) {
            throw "$Theme - the taskbar was not told where the icon is"
        }
        $form = $start
        # The icon beside the clock brings a minimised window back by a message.
        $bring = Add-Type -PassThru -Namespace RomReduxTest -Name ('Call' + [guid]::NewGuid().ToString('N')) -MemberDefinition '[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr w, uint m, IntPtr a, IntPtr b);'
        $form.WindowState = 'Minimized'
        [Windows.Forms.Application]::DoEvents()
        $call = [RomRedux.MainForm].Assembly.GetType('RomRedux.Tray').GetField('Call', [Reflection.BindingFlags]'NonPublic,Static').GetValue($null)
        $null = $bring::PostMessage($form.Handle, $call, 0, 0)
        [Windows.Forms.Application]::DoEvents()
        if ($form.WindowState -ne 'Normal') { throw "$Theme - the tray icon did not bring the window back" }
        # The keyboard mark comes with the keyboard and goes with a click.
        $native = Add-Type -PassThru -Namespace RomReduxTest -Name ('Cue' + [guid]::NewGuid().ToString('N')) -MemberDefinition '[DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr w, int m, IntPtr a, IntPtr b); [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr w, int m, IntPtr a, IntPtr b);'
        $cue = [Windows.Forms.Control].GetProperty('ShowFocusCues', [Reflection.BindingFlags]'NonPublic,Instance')
        $strip = Get-UiField $form 'tabs'
        [Windows.Forms.Application]::DoEvents()
        # Windows passes on only a change, so the mark is hidden first: it may think the keyboard was used last.
        $null = $native::SendMessage($form.Handle, 0x127, 0x10001, 0)
        $null = $native::SendMessage($form.Handle, 0x127, 0x10002, 0)
        if (-not $cue.GetValue($strip)) { throw "$Theme - the keyboard mark did not appear" }
        # Straight to the filter: while messages are being handled, a key typed at this computer could bring the mark back.
        $ring = [RomRedux.MainForm].Assembly.GetType('RomRedux.FocusRing')
        $press = [Windows.Forms.Message]::Create($strip.SelectedTab.Handle, 0x201, 1, 0)
        $null = $ring.GetMethod('PreFilterMessage').Invoke([Activator]::CreateInstance($ring), @($press))
        if ($cue.GetValue($strip)) { throw "$Theme - the keyboard mark stayed after a click" }
        [Windows.Forms.Application]::DoEvents() # lets the click finish
        $box = Get-UiField $form 'targets'
        foreach ($n in 1..3) {
            $null = $box.Items.Add((Invoke-UiMethod 'NewRow' @("D:\Games\Example\$n")))
            (Get-UiField $form 'memory').Targets.Add("D:\Games\Example\$n")
        }
        $box.Items[1].Checked = $false
        (Get-UiField $form 'tabs').SelectedIndex = 3
        (Get-UiField $form 'algorithm').SelectedIndex = 1
        $place = $form.Bounds
        $other = if ($Theme -eq 'dark') { 1 } else { 2 }
        # A picked row is let go by a click elsewhere, but not by a button; the marks stay.
        $records = Get-UiField $form 'history'
        $strip.SelectedIndex = 0
        $go = Get-UiField $form 'remove'
        $clicked = [RomRedux.MainForm].GetMethod('Clicked', [Reflection.BindingFlags]'NonPublic,Instance')
        $null = $records.Nodes.Add('record')
        $box.Items[0].Selected = $true
        $records.SelectedNode = $records.Nodes[0]
        $null = $clicked.Invoke($form, @($go, [Drawing.Point]::Empty))
        [Windows.Forms.Application]::DoEvents()
        if ($box.SelectedIndices.Count -ne 1 -or -not $go.Enabled -or $null -eq $records.SelectedNode) { throw "$Theme - a button let the picked row go" }
        $marked = $box.CheckedItems.Count
        $null = $native::PostMessage($strip.SelectedTab.Handle, 0x201, 1, 0)
        $null = $native::PostMessage($strip.SelectedTab.Handle, 0x202, 0, 0)
        [Windows.Forms.Application]::DoEvents()
        if ($box.SelectedIndices.Count -ne 0 -or $go.Enabled -or $null -ne $records.SelectedNode -or $box.CheckedItems.Count -ne $marked) {
            throw "$Theme - a click elsewhere kept the picked row"
        }
        $strip.SelectedIndex = 2
        $records.SelectedNode = $records.Nodes[0]
        foreach ($spot in @(@(5, $true), @(($records.Height - 30), $false))) {
            $null = $native::PostMessage($records.Handle, 0x201, 1, [IntPtr](($spot[0] -shl 16) + 60))
            $null = $native::PostMessage($records.Handle, 0x202, 0, [IntPtr](($spot[0] -shl 16) + 60))
            [Windows.Forms.Application]::DoEvents()
            if (($null -ne $records.SelectedNode) -ne $spot[1]) { throw "$Theme - a click in the records at $($spot[0]) picked wrongly" }
        }
        $records.Nodes.RemoveAt($records.Nodes.Count - 1)
        $strip.SelectedIndex = 3
        $steps = @(@('language', 0), @('theme', $other), @('language', 2))
        foreach ($step in $steps) {
            $old = $form
            (Get-UiField $old $step[0]).SelectedIndex = $step[1]
            [Windows.Forms.Application]::DoEvents()
            $form = $program.MainForm
            $box = Get-UiField $form 'targets'
            # Ticked without the handler: the tests leave the real sign-in entry alone.
            $quiet = $form.GetType().GetField('settingBackground', [Reflection.BindingFlags]'NonPublic,Instance')
            $quiet.SetValue($form, $true)
            (Get-UiField $form 'background').Checked = $false
            if (Invoke-UiMethod 'StaysOpen' @([Windows.Forms.CloseReason]::UserClosing)) { throw "$Theme - stays open although the setting is off" }
            (Get-UiField $form 'background').Checked = $true
            $quiet.SetValue($form, $false)
            $swapped = $step[0] -eq 'language'
            if ($swapped -and -not (Get-UiField $old 'replaced') -or -not (Invoke-UiMethod 'StaysOpen' @([Windows.Forms.CloseReason]::UserClosing)) -or
                (Invoke-UiMethod 'StaysOpen' @([Windows.Forms.CloseReason]::WindowsShutDown))) { throw "$Theme - only the user's own closing keeps the program open" }
            if (($form -ne $old) -ne $swapped -or $old.IsDisposed -ne $swapped -or -not $form.Visible -or $form.Bounds -ne $place) { throw "$Theme - $($step[0]) did not swap the window: $($form.Bounds), was $place" }
            if ($box.Items.Count -ne 3 -or $box.CheckedItems.Count -ne 2 -or $box.Items[1].Checked -or (Get-UiField $form 'tabs').SelectedIndex -ne 3) { throw "$Theme - work lost with the $($step[0])" }
            if ((Get-UiField $form 'algorithm').SelectedIndex -ne 1) { throw "$Theme - method lost with the $($step[0])" }
            if ((Get-UiField $form $step[0]).SelectedIndex -ne $step[1]) { throw "$Theme - $($step[0]) box" }
            # Folder sizes being read are not started over.
            $reading = $form.GetType().GetField('sizing', [Reflection.BindingFlags]'NonPublic,Instance')
            if ($reading.GetValue($form).IsCancellationRequested -or $reading.GetValue($form) -ne $reading.GetValue($old)) { throw "$Theme - the folder reading stopped with the $($step[0])" }
            $look = [RomRedux.MainForm].Assembly.GetType('RomRedux.Theme')
            if ($form.BackColor -ne $look.GetProperty('Canvas').GetValue($null) -or $box.BackColor -ne $look.GetProperty('Surface').GetValue($null) -or
                $box.ForeColor -ne $look.GetProperty('Ink').GetValue($null)) { throw "$Theme - colours left behind with the $($step[0])" }
            if ((Get-UiField $form 'compress').Text -ne [RomRedux.L]::T('Sıkıştır')) { throw "$Theme - old language left" }
        }
        if ([RomRedux.L]::Code -ne [RomRedux.L]::Languages[2].Item1 -or [Windows.Forms.Application]::IsDarkModeEnabled -eq ($Theme -eq 'dark')) { throw "$Theme - choice not applied" }
    }
    finally {
        $program.MainForm.Dispose()
        $program.MainForm = $null
        [RomRedux.MainForm].Assembly.GetType('RomRedux.Theme').GetMethod('Use').Invoke($null, @($Theme))
        Remove-TestProfile $file
    }
    "Windows $Theme - language and theme change in place passed."
}

Test-RomReduxMethodMark
$elevated = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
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
        foreach ($pair in @('tabs', 'RomRedux'), @('targets', [RomRedux.L]::T('Klasör / dosya')), @('suggestions', [RomRedux.L]::T('Öneriler')), @('history', [RomRedux.L]::T('Hafıza')), @('excluded', [RomRedux.L]::T('Korunanlar'))) {
            $spoken = (Get-UiField $form $pair[0]).AccessibilityObject.Name
            if ($spoken -cne $pair[1]) { throw "$language - a screen reader calls $($pair[0]) '$spoken'" }
        }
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
            $welcome.HorizontalScroll.Visible -or $welcome.VerticalScroll.Visible) {
            throw "$language - unexpected first run controls"
        }
        # The first screen offers the scan and the step-by-step guide; the buttons that add stay in the row above it.
        $first = @(Get-UiLinks $welcome | Where-Object Visible | ForEach-Object Text) -join '|'
        if ($first -ne (@('Bilgisayarı tara', 'Adım adım rehber' | ForEach-Object { [RomRedux.L]::T($_) }) -join '|')) { throw "$language - first screen offers: $first" }
        $above = @(Get-UiLinks (Get-UiField $form 'toolbar') | Where-Object { $_.Visible -and $_.Enabled } | ForEach-Object Text)
        $wanted = @('Klasör ekle', 'Dosya ekle' | ForEach-Object { [RomRedux.L]::T($_) }) + @(if (-not $elevated) { (Get-UiField $form 'adminStrip').Text })
        if (($above -join '|') -ne ($wanted -join '|')) { throw "$language - buttons above the first screen: $($above -join '|')" }
        Test-ControlBounds $form
        if ((Get-UiField $form 'algorithm').SelectedIndex -ne -1) { throw "$language - a method is marked at the start" }
        (Get-UiField $form 'algorithm').SelectedIndex = 0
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
        Test-RomReduxMethods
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
        Test-RomReduxGuide
        Test-RomReduxTour
        Test-RomReduxNotes
        Test-RomReduxMessage ([RomRedux.L]::T('Bütün geçmiş ve raporlar silinsin mi? Liste, Korunanlar ve dosyalar olduğu gibi kalır; sıkışık dosyalar sıkışık kalır.')) '13-question.png'
        Test-RomReduxMessage -Compress '' '15-compress.png'
        Test-RomReduxChoice
        Test-RomReduxGame
        Test-RomReduxMessage (((1..200 | ForEach-Object { "Example $_" }) -join "`n")) '14-long.png'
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
            foreach ($index in 0..4) {
                $tabs.SelectedIndex = $index
                (Get-UiField $form 'checkNote').Text = [RomRedux.L]::F('GitHub şimdilik yeni soru kabul etmiyor; {0} sonra yeniden dene.', @('17.12.2026 23:12'))
                [Windows.Forms.Application]::DoEvents()
                Test-ControlBounds $form
                Test-RomReduxWords $form
                if ($index -eq 1) { Test-TableDividers $ideas }
                if ($index -eq 4) {
                    foreach ($name in 'language', 'theme', 'background', 'shellMenu', 'autoMeasure', 'idleOption', 'repeat', 'checkNote') {
                        if (-not (Get-UiField $form $name).Visible) { throw "$language $Theme - $name missing from the settings" }
                    }
                    $page = (Get-UiField $form 'background').Parent
                    $kinds = $asm.GetType('RomRedux.FileKinds')
                    $no = $kinds.GetProperty('NoList', [Reflection.BindingFlags]'NonPublic,Static').GetValue($null)
                    $yes = $kinds.GetProperty('YesList', [Reflection.BindingFlags]'NonPublic,Static').GetValue($null)
                    $pair = @($page.Controls | Where-Object { $_.GetType().Name -eq 'KindsTable' })
                    if ($pair.Count -ne 1 -or $pair[0].Top -le (Get-UiField $form 'repeat').Top -or $pair[0].Bottom -gt (Get-UiField $form 'checkNote').Top) { throw "$language $Theme - file kinds are not above the support row" }
                    $left = @($pair[0].Controls | Where-Object { $_.Text -eq $yes })[0]
                    $right = @($pair[0].Controls | Where-Object { $_.Text -eq $no })[0]
                    if ($left.Top -ne $right.Top -or $left.Right -ge $right.Left -or $right.Right -gt $pair[0].Width -or
                        [Math]::Max($left.Bottom, $right.Bottom) -gt $pair[0].Height) { throw "$language $Theme - file kinds are not side by side: $($left.Bounds) $($right.Bounds) in $($pair[0].Size)" }
                    $temp = Get-UiField $form 'tempSize'
                    $clean = [RomRedux.L]::T("Windows’ta temizle")
                    if (-not $temp.Text -or @($page.Controls | Where-Object { $_ -is [Windows.Forms.Button] -and $_.Text -eq $clean }).Count -ne 1) { throw "$language $Theme - temporary files missing from the settings" }
                    if ($page.Parent.HorizontalScroll.Visible -or $page.Width -gt $page.Parent.ClientSize.Width) { throw "$language $Theme - settings wider than the window" }
                }
                if ($index -eq 0) {
                    # Beside Remove, whole or shortened, and never at the cost of the note.
                    $admin = Get-UiField $form 'adminStrip'
                    $note = Get-UiField $form 'readingNote'
                    $kept = $note.Text
                    $note.Text = 'w' * 200
                    if (-not $elevated -and $admin.Text.Contains(':')) { throw "$language $Theme - administrator button '$($admin.Text)' leaves the note no room" }
                    $note.Text = $kept
                    if ($admin.Visible -eq $elevated -or -not $elevated -and ($admin.Top -ne (Get-UiField $form 'remove').Top -or
                        -not [RomRedux.L]::T('Yönetici olarak aç: korumalı klasörler için').StartsWith($admin.Text))) { throw "$language $Theme - administrator button '$($admin.Text)' $($admin.Bounds)" }
                    Test-TableDividers $list
                    if ($list.ClientSize.Height -lt 2 * $list.Font.Height + 16) { throw "$language $Theme - list too short $($list.ClientSize)" }
                    if ($gain.PointToScreen([Drawing.Point]::Empty).X + $gain.Width -ge
                        (Get-UiField $form 'measure').PointToScreen([Drawing.Point]::Empty).X) { throw "$language - totals overlap the buttons" }
                    Invoke-UiMethod 'SetBusy' @($true)
                    [Windows.Forms.Application]::DoEvents()
                    Test-ControlBounds $form
                    if (-not (Get-UiField $form 'pause').Visible) { throw "$language $Theme - no pause during a run or a measurement" }
                    if ((Get-UiField $form 'pause').Top -ne (Get-UiField $form 'stop').Top) { throw "$language $Theme - stop wrapped away from pause" }
                    Invoke-UiMethod 'SetBusy' @($false)
                    if (-not $disks.Parent.VerticalScroll.Visible) { throw 'Extra drives are unreachable' }
                    Test-RomReduxMethods
                    if ($form.Size -eq $normal -and $list.Columns[5].Width -eq 0) { throw "$language - date missing at the normal size" }
                    if ($list.Columns[5].Width -ne 0 -and $list.Columns[5].Width -lt [Windows.Forms.TextRenderer]::MeasureText($list.Columns[5].Text, $list.Font).Width) { throw "$language - clipped date heading" }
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
        Test-RomReduxEstimate
    }
    finally {
        $form.Dispose()
        Remove-TestProfile $file
    }
}
"Windows $Theme - $views views passed."
"Windows $Theme - pinned outer edges, resizable inner dividers, sorting, auto-fit and full timestamps passed."
"Windows $Theme - $protectionViews protection alerts passed."
Test-RomReduxMissing
Test-RomReduxSwap

# Folders from the right-click menu that arrive during a run: none is lost, a repeated one counts once.
function Test-RomReduxFolderQueue {
    $env:ROMREDUX_LANG = 'tr'
    $file = Join-Path ([IO.Path]::GetTempPath()) "RomRedux-queue-$([Guid]::NewGuid().ToString('N')).json"
    $form = [RomRedux.MainForm]::new($file)
    $timer = [Windows.Forms.Timer]::new()
    try {
        $form.StartPosition = 'Manual'
        $form.Location = [Drawing.Point]::new(-6000, 0)
        $form.Show()
        [Windows.Forms.Application]::DoEvents()
        $missing = 'A', 'B', 'C' | ForEach-Object { "$file.$_" }
        $said = [Collections.Generic.List[string]]::new()
        $timer.Interval = 50
        $timer.add_Tick({
            foreach ($box in @($form.OwnedForms)) {
                $parts = [Collections.Generic.Queue[object]]::new(@($box))
                $words = while ($parts.Count) { $part = $parts.Dequeue(); $part.Text; foreach ($c in $part.Controls) { $parts.Enqueue($c) } }
                $said.Add($words -join ' ')
                $box.Close()
            }
        })
        Invoke-UiMethod 'SetBusy' @($true)
        foreach ($path in $missing[0], $missing[1], $missing[0].ToUpperInvariant(), $missing[2]) { Invoke-UiMethod 'OpenFolder' @($path) }
        if ((Get-UiField $form 'result').Text -ne [RomRedux.L]::F('{0} klasör sırada: süren iş bitince teker teker ölçülecek.', @(3))) { throw "Queue text: $((Get-UiField $form 'result').Text)" }
        $timer.Start()
        $wait = [Diagnostics.Stopwatch]::StartNew()
        while ($wait.ElapsedMilliseconds -lt 900) { [Windows.Forms.Application]::DoEvents(); [Threading.Thread]::Sleep(10) }
        if ($said.Count) { throw 'A folder was answered during the run' }
        Invoke-UiMethod 'SetBusy' @($false)
        while ($wait.Elapsed.TotalSeconds -lt 20 -and (Get-UiField $form 'waiting').Enabled) { [Windows.Forms.Application]::DoEvents(); [Threading.Thread]::Sleep(10) }
        if ($said.Count -ne 3) { throw "$($said.Count) of 3 waiting folders answered" }
        foreach ($i in 0..2) { if (-not $said[$i].Contains($missing[$i])) { throw "Wrong order: $($said[$i])" } }
    }
    finally {
        $timer.Dispose()
        $form.Dispose()
        Remove-TestProfile $file
    }
    'Folders sent during a run are answered one by one.'
}
Test-RomReduxFolderQueue
