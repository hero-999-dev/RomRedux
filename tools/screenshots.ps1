# Draws the pictures of the GitHub page in docs/images from the real window, filled with example folders.
# Build first, then in a new pwsh for each theme: pwsh tools/screenshots.ps1 -Dll <folder>\RomRedux.dll -Theme light|dark
# Nothing on the computer is measured or compressed; the drives and folders shown are made up.
param([Parameter(Mandatory)][string]$Dll, [ValidateSet('light', 'dark')]$Theme = 'light',
    [string]$Target = "$PSScriptRoot\..\docs\images", [string[]]$Languages = @('en', 'tr'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -Path $Dll
[Windows.Forms.Application]::EnableVisualStyles()
[Windows.Forms.Application]::SetCompatibleTextRenderingDefault($false)
$null = [Windows.Forms.Application]::SetHighDpiMode('SystemAware')
$asm = [RomRedux.MainForm].Assembly
$asm.GetType('RomRedux.Theme').GetMethod('Use').Invoke($null, @($Theme))
$env:ROMREDUX_DISABLE_UPDATE_CHECK = '1'
$any = [Reflection.BindingFlags]'NonPublic,Public,Instance'
$null = New-Item -ItemType Directory -Force $Target

# Path, size, savings with LZX, share changed lately (percent)
$folders = @(
    @('D:\Games\Space Colony', 64.2, 23.1, 1), @('D:\Games\Racing League', 48.7, 14.9, 3), @('D:\Games\Old Kingdom', 31.5, 13.6, 0),
    @('D:\Programs\Photo Studio', 12.8, 5.4, 2), @('D:\Programs\Office Tools', 7.9, 3.7, 6), @('D:\Projects\Archive', 5.6, 3.1, 0))

function Field($name) { , [RomRedux.MainForm].GetField($name, $any).GetValue($form) }
function Call($name, [object[]]$with) { [RomRedux.MainForm].GetMethod($name, $any).Invoke($form, $with) }
function Gains([double]$lzx) {
    $g = [RomRedux.GainEstimates]::new()
    foreach ($m in @(@('Lzx', 1), @('Xpress16K', 0.8), @('Xpress8K', 0.73), @('Xpress4K', 0.62))) {
        [RomRedux.GainEstimates].GetProperty($m[0]).SetValue($g, [Nullable[long]][long]($lzx * $m[1] * 1GB))
    }
    $g
}

function Save($name) {
    $rows = [RomRedux.DiskPanel].GetField('rows', $any).GetValue((Field 'disks'))
    $rows.Clear()
    $rows.Add([ValueTuple[string, string, long, long]]::new('D:\', 'D:  Games', 500GB, 61.4GB))
    $form.Refresh()
    [Windows.Forms.Application]::DoEvents()
    $whole = [Drawing.Bitmap]::new($form.Width, $form.Height)
    $form.DrawToBitmap($whole, [Drawing.Rectangle]::new(0, 0, $whole.Width, $whole.Height))
    # Only the inside: the frame would come out in an old Windows style.
    $corner = $form.PointToScreen([Drawing.Point]::Empty)
    $inside = [Drawing.Rectangle]::new($corner.X - $form.Left, $corner.Y - $form.Top, $form.ClientSize.Width, $form.ClientSize.Height)
    $image = $whole.Clone($inside, [Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $image.Save((Join-Path (Resolve-Path $Target) "$name-$language.png"), [Drawing.Imaging.ImageFormat]::Png)
    $image.Dispose(); $whole.Dispose()
}

foreach ($language in $Languages) {
    $env:ROMREDUX_LANG = $language
    $scratch = Join-Path ([IO.Path]::GetTempPath()) ('romredux-shots-' + [guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory $scratch
    $form = [RomRedux.MainForm]::new((Join-Path $scratch 'memory.json'))
    try {
        $form.StartPosition = 'Manual'
        $form.Location = [Drawing.Point]::new(-6000, 0)
        $form.ClientSize = [Drawing.Size]::new(1120, 620)
        $form.Show()
        [Windows.Forms.Application]::DoEvents()
        (Field 'tick').Stop()
        $tabs = Field 'tabs'
        $memory = Field 'memory'

        if ($Theme -eq 'light') {
            # The scan's own result; the folders must exist, so empty ones stand in and only the shown name is made up.
            foreach ($f in $folders) {
                $s = [RomRedux.Suggestion]::new()
                $s.Path = (New-Item -ItemType Directory (Join-Path $scratch (Split-Path $f[0] -Leaf))).FullName
                $s.Logical = $s.OnDisk = [long]($f[1] * 1GB)
                $s.Compressible = [long]($f[1] * 0.92GB)
                $s.RecentBytes = [long]($f[1] * $f[3] / 100 * 1GB)
                $s.Gains = Gains $f[2]
                $memory.Suggestions.Add($s)
            }
            $memory.ScanDate = [datetime]'2026-12-20T18:30:00'
            (Field 'algorithm').SelectedIndex = 0
            Call 'FillSuggestions' @()
            $list = Field 'suggestions'
            foreach ($row in $list.Items) { $row.SubItems[0].Text = ($folders | Where-Object { (Split-Path $_[0] -Leaf) -eq (Split-Path $row.Text -Leaf) })[0] }
            foreach ($i in 0..3) { $list.Items[$i].Checked = $true }
            Call 'ShowPicked' @()
            $tabs.SelectedIndex = 1
            Save 'suggestions'

            $tabs.SelectedIndex = 0
            $list = Field 'targets'
            foreach ($f in $folders) {
                $null = $list.Items.Add((Call 'NewRow' @($f[0])))
                $r = [RomRedux.TargetResult]::new()
                $r.Path = $f[0]; $r.Files = 1000
                $r.Logical = $r.DiskAfter = [long]($f[1] * 1GB)
                [RomRedux.TargetResult].GetMethod('Estimate', $any).Invoke($r, @((Gains $f[2])))
                Call 'ShowRow' @($r, 'measure', $false)
            }
            Call 'RefreshSelection' @()
            Save 'compress'
        }
        else {
            $day = [datetime]::Today.AddDays(-26).AddHours(20)
            foreach ($f in $folders) {
                $entry = [RomRedux.HistoryEntry]::new()
                $entry.When = $day; $day = $day.AddDays(5)
                $entry.Action = 'compress'; $entry.Algorithm = 'Lzx'; $entry.Path = $f[0]
                $entry.Files = 4200; $entry.Changed = 3900; $entry.Skipped = 300; $entry.Seconds = [int]($f[2] * 100)
                $entry.Before = [long]($f[1] * 1GB); $entry.After = [long](($f[1] - $f[2]) * 1GB)
                $memory.History.Add($entry)
            }
            Call 'FillHistory' @()
            $tabs.SelectedIndex = 2
            (Field 'chartMode').SelectedIndex = 0
            (Field 'chartPeriod').SelectedIndex = 1
            Save 'history'
        }
    }
    finally {
        $form.Dispose()
        Remove-Item -LiteralPath $scratch -Recurse -Force
    }
}
