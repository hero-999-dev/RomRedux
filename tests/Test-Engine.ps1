# Tries the engine on a scratch folder: compress, exclusions, undo, file hashes, the candidate scan,
# memory file, and draws the window's four tabs to PNG files. Touches nothing outside the scratch folder.
#   pwsh -File tests\Test-Engine.ps1 [-Dll path\to\another\RomRedux.dll]
param([string]$Dll)
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot -Parent
if (-not $Dll) { $Dll = "$project\app\RomRedux.dll" }
$t = Join-Path $env:TEMP 'romredux-test'
if (Test-Path -LiteralPath $t) { $t = [IO.Directory]::CreateTempSubdirectory('romredux-test-').FullName }
"Test folder: $t"
New-Item -ItemType Directory -Force "$t\data\keep", "$t\bin" | Out-Null
Copy-Item $Dll "$t\bin\"   # a copy, so the test never locks the app's own dll

$runtime = Get-ChildItem 'C:\Program Files\dotnet\shared\Microsoft.NETCore.App' -Directory | Sort-Object Name | Select-Object -Last 1
$src = Get-ChildItem "$($runtime.FullName)\*.dll" | Sort-Object Length -Descending
$src | Select-Object -First 40 | Copy-Item -Destination "$t\data"
$src | Select-Object -Skip 40 -First 5 | Copy-Item -Destination "$t\data\keep"
Copy-Item $src[0].FullName "$t\data\packed.zip"
Set-Content "$t\data\small.txt" 'kucuk dosya'

$failed = 0
function Check($name, $ok) { if ($ok) { "  ok    $name" } else { "  FAIL  $name"; $script:failed++ } }
function Hashes { (Get-ChildItem "$t\data" -Recurse -File | Sort-Object FullName | ForEach-Object { (Get-FileHash $_.FullName -Algorithm SHA256).Hash }) -join '' }
function Mb($bytes) { [math]::Round($bytes / 1MB, 1) }

Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -Path "$t\bin\RomRedux.dll"
$env:ROMREDUX_LANG = 'tr'   # the checks below read the Turkish window
[RomRedux.L]::Use('tr')
$none = [Threading.CancellationToken]::None
$data = [string[]]@("$t\data")
$keep = [string[]]@("$t\data\keep")
$h0 = Hashes

'--- each method on one file'
$sizes = @{}
foreach ($a in 'Xpress4K', 'Xpress8K', 'Xpress16K', 'Lzx') {
    $one = [string[]]@("$t\data\$($src[1].Name)")
    $r = [RomRedux.Engine]::new($null).Compress($one, [RomRedux.Algorithm]::$a, $none)
    $sizes[$a] = $r[0].DiskAfter
    Check "$a compresses ($(Mb $r[0].DiskBefore) -> $(Mb $r[0].DiskAfter) MB)" ($r[0].Changed -eq 1 -and $r[0].DiskAfter -lt $r[0].DiskBefore)
    [RomRedux.Engine]::new($null).Decompress($one, $none) | Out-Null
}
Check 'LZX is the smallest, XPRESS4K the largest' ($sizes.Lzx -lt $sizes.Xpress16K -and $sizes.Xpress16K -lt $sizes.Xpress8K -and $sizes.Xpress8K -lt $sizes.Xpress4K)

'--- compress the folder, keep\ excluded'
$e = [RomRedux.Engine]::new($keep)
$r = $e.Compress($data, [RomRedux.Algorithm]::Lzx, $none)
"  files=$($r[0].Files) changed=$($r[0].Changed) skipped=$($r[0].Skipped) failed=$($r[0].Failed) $(Mb $r[0].DiskBefore) -> $(Mb $r[0].DiskAfter) MB"
Check '40 dlls compressed, zip and small file skipped, none failed' ($r[0].Changed -eq 40 -and $r[0].Skipped -eq 2 -and $r[0].Failed -eq 0)
Check 'excluded folder not counted' ($r[0].Files -eq 42)
$worth = [RomRedux.Engine].GetMethod('Worth', [Reflection.BindingFlags]'NonPublic, Static')
function Taken($name, [long]$length) { $worth.Invoke($null, @([object]"$t\$name", [object]$length, [object]$false)) }
Check 'video and music are left alone, unpacked sound too' (-not ('a.wav', 'a.mpg', 'a.flv', 'a.M2TS', 'a.aiff', 'a.mp4', 'a.mp3' | Where-Object { Taken $_ 50MB }))
Check 'a large .ts is video and left alone, a small one is source and taken' (-not (Taken 'film.ts' 50MB) -and (Taken 'index.ts' 20KB) -and (Taken 'a.dll' 50MB))
Check 'smaller on disk' ($r[0].DiskAfter -lt $r[0].DiskBefore * 0.8)
Check 'progress counters reached the end' ($e.DoneFiles -eq $e.TotalFiles -and $e.DoneBytes -eq $e.TotalBytes)
Check 'file contents unchanged' ((Hashes) -eq $h0)
$k = [RomRedux.Engine]::new($null).Measure($keep, $none)
Check 'excluded folder untouched on disk' ($k[0].DiskBefore -eq $k[0].Logical -and $k[0].Files -eq 5)
$m = [RomRedux.Engine]::new($null).Measure($data, $none)
Check 'a fresh measure agrees with the run' ($m[0].DiskBefore -eq $r[0].DiskAfter + $k[0].Logical)
$preview = [RomRedux.Engine]::new($keep).Preview($data, $none)
Check 'the selection does not promise space already saved' ($preview[0].EstimatedGain -eq 0 -and $preview[0].Logical -eq $r[0].Logical)
$again = [RomRedux.Engine]::new($keep).Compress($data, [RomRedux.Algorithm]::Lzx, $none)
Check 'second run finds nothing to do' ($again[0].Changed -eq 0 -and $again[0].Failed -eq 0 -and $again[0].Skipped -eq 42)

'--- a target that loosened'
$plain = (Get-ChildItem "$t\data\*.dll")[0].FullName
$when = (Get-Item $plain).LastWriteTime; $bytes = [IO.File]::ReadAllBytes($plain); Remove-Item $plain; [IO.File]::WriteAllBytes($plain, $bytes); (Get-Item $plain).LastWriteTime = $when   # what an update does: the file is written anew, plain
$lm = [RomRedux.Engine]::new($keep).Measure($data, $none)
Check "the measure counts the plain file as loose ($($lm[0].LooseFiles))" ($lm[0].LooseFiles -eq 1 -and $lm[0].Loose -gt 0)
$mem = [RomRedux.Memory]::new(); $mem.Targets.Add("$t\data"); $mem.Targets.Add("$t\gone")
$mem.History.Add([RomRedux.HistoryEntry]@{ Action = 'compress'; Path = "$t\data"; When = [DateTime]::Now })
$mem.History.Add([RomRedux.HistoryEntry]@{ Action = 'compress'; Path = "$t\gone"; When = [DateTime]::Now })
$cand = [RomRedux.Recompress]::Candidates($mem)
Check 'only the compressed target that is still there is a candidate' ($cand.Count -eq 1 -and $cand[0] -eq "$t\data")
Check 'the loose list holds it' ([RomRedux.Recompress]::Loose($lm).Count -eq 1)
$fix = [RomRedux.Engine]::new($keep).Compress($data, [RomRedux.Algorithm]::Lzx, $none)
$lm = [RomRedux.Engine]::new($keep).Measure($data, $none)
Check 'compressing again touches only the loose file' ($fix[0].Changed -eq 1 -and $lm[0].LooseFiles -eq 0)

'--- a file held open by another program'
$held = [IO.File]::Open("$t\data\keep\$((Get-ChildItem "$t\data\keep")[0].Name)", 'Open', 'ReadWrite', 'None')
$x = [RomRedux.Engine]::new($null); $hr = $x.Compress($keep, [RomRedux.Algorithm]::Lzx, $none)
$held.Dispose()
Check "reported as failed, the rest done (changed=$($hr[0].Changed) failed=$($hr[0].Failed): $($x.Errors -join '; '))" ($hr[0].Failed -eq 1 -and $hr[0].Changed -eq 4)
$lost = @($hr[0].Failures)
Check 'the failed file is kept with its reason' ($lost.Count -eq 1 -and $lost[0].Path -eq $held.Name -and $lost[0].Reason -eq 'kullanımda')

'--- undo'
$d = [RomRedux.Engine]::new($null).Decompress($data, $none)
Check "everything back to plain size ($(Mb $d[0].DiskBefore) -> $(Mb $d[0].DiskAfter) MB)" ($d[0].DiskAfter -eq $d[0].Logical -and $d[0].Failed -eq 0)
Check 'file contents unchanged' ((Hashes) -eq $h0)

'--- scan for candidates (everything is plain again here)'
$gain = $r[0].DiskBefore - $r[0].DiskAfter
$preview = [RomRedux.Engine]::new($keep).Preview($data, $none)
Check 'the add-folder estimate covers only eligible, unprotected files' ($preview[0].EstimatedGain -gt 0 -and $preview[0].EstimatedGain -le $preview[0].Loose -and $preview[0].Logical -eq $r[0].Logical)
$standalone = [RomRedux.Engine]::new($null).Preview([string[]]@($one[0], "$t\data\packed.zip", "$t\data\small.txt", "$t\missing"), $none)
Check 'individual files also get a preview below the whole-drive threshold' ($standalone[0].EstimatedGain -gt 0 -and $standalone[0].Logical -eq (Get-Item $one[0]).Length)
Check 'already packed formats and tiny files count for size only' ($standalone[1].EstimatedGain -eq 0 -and $standalone[1].Logical -gt 0 -and $standalone[2].EstimatedGain -eq 0)
$away = [RomRedux.Engine]::new($null).Compress([string[]]@("$t\missing"), [RomRedux.Algorithm]::Xpress4K, $none)
Check 'a compression that found no folder leaves no history line' ($away[0].Missed($true) -and -not $away[0].Missed($false) -and -not $standalone[2].Missed($true))
Check 'a missing target is not a measured zero' ($standalone[3].Unavailable -and $null -eq $standalone[3].EstimatedGain)
$held = [IO.File]::Open($one[0], 'Open', 'ReadWrite', 'None')
try {
    $locked = [RomRedux.Engine]::new($null).Preview($one, $none)
    Check 'an unreadable sample does not masquerade as zero saving' ($null -eq $locked[0].EstimatedGain)
} finally { $held.Dispose() }
$scratch = [string[]]@($t)
$s = [RomRedux.Engine]::new($keep); $s.MinGain = 1MB
$found = $s.Suggest($none, $scratch)
Check 'only the data folder is offered, the small bin folder is not' ($found.Count -eq 1 -and $found[0].Path -eq "$t\data")
Check 'its counts leave the protected folder out' ($found[0].Files -eq 42 -and $found[0].Logical -eq $r[0].Logical -and $found[0].Compressible -lt $found[0].Logical)
Check "estimate is near what LZX really freed (estimated $(Mb $found[0].EstimatedGain) MB, real $(Mb $gain) MB)" ($found[0].EstimatedGain -gt $gain * 0.7 -and $found[0].EstimatedGain -lt $gain * 1.3)
Check 'only the file written just now counts as recently changed' ($found[0].RecentBytes -eq (Get-Item "$t\data\small.txt").Length)
Check 'a protected folder is never offered' ([RomRedux.Engine]::new($data).Suggest($none, $scratch).Count -eq 0)
$big = [RomRedux.Engine]::new($null)
Check 'a folder below the smallest gain is not offered' ($big.Suggest($none, $scratch).Count -eq 0)
$m = [RomRedux.Engine]::new($null).Measure($data, $none)
Check 'the scan changed no file' ($m[0].DiskBefore -eq $m[0].Logical -and (Hashes) -eq $h0)
$c = [Threading.CancellationTokenSource]::new(); $c.Cancel()
$threw = $false
try { [RomRedux.Engine]::new($null).Suggest($c.Token, $scratch) | Out-Null } catch { $threw = $_.Exception.InnerException -is [OperationCanceledException] }
Check 'a stopped scan is reported' $threw
$threw = $false
try { [RomRedux.Engine]::new($null).Preview($one, $c.Token) | Out-Null } catch { $threw = $_.Exception.InnerException -is [OperationCanceledException] }
Check 'a preview can be cancelled even for one file' $threw

'--- pause'
$pd = "$t\pause"; New-Item -ItemType Directory -Force $pd | Out-Null
1..60 | ForEach-Object { Set-Content "$pd\f$_.txt" (('pause test line ' * 4000)) }
Add-Type -ReferencedAssemblies "$t\bin\RomRedux.dll", System.Collections, System.Runtime -TypeDefinition 'public static class PauseRun { public static System.Threading.Tasks.Task<object> Start(RomRedux.Engine e, string[] t, System.Threading.CancellationToken ct) => System.Threading.Tasks.Task.Run<object>(() => e.Compress(t, RomRedux.Algorithm.Lzx, ct)); }'
$pe = [RomRedux.Engine]::new($null)
$pe.Pause()
Check 'pause before a run does nothing' (-not $pe.Paused)
$job = [PauseRun]::Start($pe, [string[]]@($pd), $none)
$sw = [Diagnostics.Stopwatch]::StartNew()
while (-not $pe.Working -and $sw.ElapsedMilliseconds -lt 5000) { Start-Sleep -Milliseconds 5 }
$pe.Pause()
Start-Sleep -Milliseconds 300
$held = $pe.DoneFiles; Start-Sleep -Milliseconds 700
Check "a paused run stops taking files ($held of 60 done while paused)" ($pe.Paused -and $pe.DoneFiles -eq $held -and -not $job.IsCompleted)
$pe.Resume()
$null = $job.Wait(60000)
$pr = $job.Result
Check 'a resumed run finishes every file' ($job.IsCompleted -and $pr[0].Files -eq 60 -and $pr[0].Failed -eq 0)
Check 'paused time is counted apart' ($pe.PausedTime.TotalMilliseconds -ge 900 -and -not $pe.Paused)
$pc = [Threading.CancellationTokenSource]::new()
$pe2 = [RomRedux.Engine]::new($null)
[RomRedux.Engine]::new($null).Decompress([string[]]@($pd), $none) | Out-Null
$job2 = [PauseRun]::Start($pe2, [string[]]@($pd), $pc.Token)
$sw.Restart(); while (-not $pe2.Working -and $sw.ElapsedMilliseconds -lt 5000) { Start-Sleep -Milliseconds 5 }
$pe2.Pause(); Start-Sleep -Milliseconds 200; $pc.Cancel()
$stopped = $false; try { $null = $job2.Wait(20000) } catch { $stopped = $true }
Check 'stop works while paused' ($stopped -or $job2.IsCompleted)
Check 'a stopped paused run is no longer paused' (-not $pe2.Paused)
[RomRedux.Engine]::new($null).Decompress([string[]]@($pd), $none) | Out-Null

'--- pause while measuring'
$md = "$t\pause-measure"
1..300 | ForEach-Object { $null = New-Item -ItemType Directory -Force "$md\d$_"; 1..10 | ForEach-Object -Begin { $d = $_ } { Set-Content "$md\d$d\f$_.txt" ('measure line ' * 800) } }
Add-Type -ReferencedAssemblies "$t\bin\RomRedux.dll", System.Collections, System.Runtime -TypeDefinition 'public static class PauseMeasure { public static System.Threading.Tasks.Task<object> Start(RomRedux.Engine e, string[] t, System.Threading.CancellationToken ct) => System.Threading.Tasks.Task.Run<object>(() => e.Preview(t, ct)); }'
$plain = [RomRedux.Engine]::new($null).Preview([string[]]@($md), $none)[0]
$me = [RomRedux.Engine]::new($null)
$job = [PauseMeasure]::Start($me, [string[]]@($md), $none)
$sw.Restart(); while (-not $me.CanPause -and $sw.ElapsedMilliseconds -lt 5000) { [Threading.Thread]::Yield() | Out-Null }
$me.Pause(); Start-Sleep -Milliseconds 300
$held = $me.ScannedFiles; Start-Sleep -Milliseconds 700
Check "a paused measurement stops reading ($held of $($plain.Files) read while paused)" ($me.Paused -and $me.ScannedFiles -eq $held -and $held -lt $plain.Files -and -not $job.IsCompleted)
$clock = [RomRedux.Engine].Assembly.GetType('RomRedux.Activity'); $anyway = [Reflection.BindingFlags]'Public,NonPublic,Instance'
$shown = $clock.GetMethod('Read', $anyway).Invoke([Activator]::CreateInstance($clock, $true), @($me))
Check 'the window says that the measurement is paused' ($shown.Summary.StartsWith('Duraklatıldı') -and $shown.Detail.StartsWith('Kaldığı dosyadan'))
$me.Resume(); $null = $job.Wait(60000); $mr = $job.Result[0]
Check 'a resumed measurement counts everything once' ($mr.Files -eq $plain.Files -and $mr.Logical -eq $plain.Logical -and $mr.DiskBefore -eq $plain.DiskBefore -and $mr.Loose -eq $plain.Loose)
Check 'the pause of a measurement is counted apart' ($me.PausedTime.TotalMilliseconds -ge 900 -and -not $me.Paused -and -not $me.CanPause)
$pc = [Threading.CancellationTokenSource]::new(); $me2 = [RomRedux.Engine]::new($null)
$job2 = [PauseMeasure]::Start($me2, [string[]]@($md), $pc.Token)
$sw.Restart(); while (-not $me2.CanPause -and $sw.ElapsedMilliseconds -lt 5000) { [Threading.Thread]::Yield() | Out-Null }
$me2.Pause(); Start-Sleep -Milliseconds 200; $pc.Cancel()
$stopped = $false; try { $null = $job2.Wait(20000) } catch { $stopped = $_.Exception.InnerException.InnerException -is [OperationCanceledException] }
Check 'a paused measurement can be stopped' ($stopped -and -not $me2.Paused)

'--- stopped before the start'
$c = [Threading.CancellationTokenSource]::new(); $c.Cancel()
$threw = $false
try { [RomRedux.Engine]::new($null).Compress($data, [RomRedux.Algorithm]::Lzx, $c.Token) | Out-Null } catch { $threw = $_.Exception.InnerException -is [OperationCanceledException] }
$m = [RomRedux.Engine]::new($null).Measure($data, $none)
Check 'cancel is reported and no file was touched' ($threw -and $m[0].DiskBefore -eq $m[0].Logical)

'--- protected folders'
$g = [RomRedux.Engine]::new([string[]]@('C:\Program Files\Example'))
$expect = [ordered]@{
    'C:\Windows' = $true; 'C:\Windows\System32\drivers' = $true; 'C:\Windows2' = $false
    'C:\Program Files\WindowsApps\x' = $true; 'C:\Program Files\Example' = $true; 'C:\Program Files\Example\sub' = $true
    'C:\Program Files\ExampleX' = $false; 'C:\$Recycle.Bin' = $true; 'C:\Program Files' = $false
}
foreach ($path in $expect.Keys) { Check "$path -> $($expect[$path])" ($g.IsProtected($path) -eq $expect[$path]) }
$inside = [RomRedux.Engine]::new($data).Compress($keep, [RomRedux.Algorithm]::Lzx, $none)
Check 'a target inside a protected folder is not entered' ($inside[0].Files -eq 0)

'--- 0.6.2: protected ancestors, nested weekly targets and NTFS links'
$shield = Join-Path $t 'excluded'
$sampleDir = Join-Path $shield 'child'
$aliasDir = Join-Path $t 'junction'
$sample = Join-Path $sampleDir 'demo.bin'
$null = New-Item -ItemType Directory -Path $sampleDir
[IO.File]::WriteAllBytes($sample, [byte[]]::new(1MB))
$sha = (Get-FileHash -LiteralPath $sample).Hash
$link = New-Item -ItemType Junction -Path $aliasDir -Target $shield
try {
    $via = [string[]]@("$aliasDir\child", "$aliasDir\child\demo.bin")
    $guard = [RomRedux.Engine]::new([string[]]@($shield))
    $guard.MinGain = 1
    Check 'junction in an ancestor is protected' ($guard.IsProtected($via[0]) -and $guard.IsProtected($via[1]))
    Check 'preview declines a linked child and file' (@($guard.Preview($via, $none) | Where-Object Unavailable).Count -eq 2)
    Check 'scan does not follow a junction as its starting directory' ($guard.Suggest($none, [string[]]@($aliasDir)).Count -eq 0)
    Check 'compression leaves indirect selections untouched' (@($guard.Compress($via, [RomRedux.Algorithm]::Lzx, $none) | Where-Object Files).Count -eq 0)
    $regular = [RomRedux.Engine]::new($null)
    Check 'independent control compresses plain data' ($regular.Compress([string[]]@($sample), [RomRedux.Algorithm]::Lzx, $none)[0].Changed -eq 1)
    Check 'restore leaves indirect selections untouched' (@($guard.Decompress($via, $none) | Where-Object Files).Count -eq 0)
    Check 'control restores the exact content' ($regular.Decompress([string[]]@($sample), $none)[0].Changed -eq 1 -and (Get-FileHash -LiteralPath $sample).Hash -eq $sha)
    $weekly = [RomRedux.Memory]::new()
    foreach ($path in @($sampleDir,$shield,$via[0],$sample)) {
        $weekly.Targets.Add($path)
        $weekly.History.Add([RomRedux.HistoryEntry]@{Action='compress'; Path=$path})
    }
    $unique = [RomRedux.Recompress]::Candidates($weekly)
    Check 'weekly task only measures the real parent once' ($unique.Count -eq 1 -and $unique[0] -eq $shield -and $regular.Measure($unique,$none)[0].Logical -eq 1MB)
    $hard = Join-Path $t 'hard.bin'
    $null = New-Item -ItemType HardLink -Path $hard -Target $sample
    $hardPreview = $guard.Preview([string[]]@($hard),$none)[0]
    Check 'an NTFS hard link is excluded from gain sampling' ($hardPreview.Loose -eq 0 -and $hardPreview.EstimatedGain -eq 0)
    Check 'a second NTFS name cannot change the protected file' ($guard.Compress([string[]]@($hard),[RomRedux.Algorithm]::Lzx,$none)[0].Changed -eq 0 -and $regular.Measure([string[]]@($sample),$none)[0].AlreadyCompressed -eq 0)
    Check 'volume root is absolute after normalizing' ([RomRedux.Engine]::Normalize([IO.Path]::GetPathRoot($t)) -eq [IO.Path]::GetPathRoot($t))
} finally {
    if ($link.LinkType -eq 'Junction' -and (Get-Item -LiteralPath $aliasDir).Target -eq $shield) { [IO.Directory]::Delete($aliasDir, $false) }
}

'--- memory file'
$mem = [RomRedux.Memory]::Load("$t\memory.json")
$mem.Targets.Add("$t\data"); $mem.Excluded.Add('C:\Örnek Klasör'); $mem.Algorithm = 'Xpress8K'
$entry = [RomRedux.HistoryEntry]::new(); $entry.When = Get-Date; $entry.Action = 'compress'; $entry.Path = "$t\data"; $entry.Algorithm = 'LZX'
$entry.Before = 17956088251; $entry.After = 12228046926; $entry.Changed = 50309; $entry.Files = 50312; $entry.Failed = 3; $entry.Seconds = 1680
$mem.History.Add($entry)
$mem.Suggestions.AddRange($found); $mem.ScanDate = Get-Date
$other = [RomRedux.Suggestion]::new(); $other.Path = $env:ProgramFiles; $other.Logical = 6GB; $other.OnDisk = 6GB; $other.Compressible = 4GB; $other.EstimatedGain = 2GB; $other.RecentBytes = 5GB
$third = [RomRedux.Suggestion]::new(); $third.Path = $env:PUBLIC; $third.Logical = 3GB; $third.OnDisk = 3GB; $third.Compressible = 3GB; $third.EstimatedGain = 1GB
$other.Gains=[RomRedux.GainEstimates]@{Lzx=3GB;Xpress16K=2GB;Xpress8K=2GB;Xpress4K=1GB}
$third.Gains=[RomRedux.GainEstimates]@{Lzx=2GB;Xpress16K=1536MB;Xpress8K=1GB;Xpress4K=0}
$mem.Suggestions.Add($other); $mem.Suggestions.Add($third)
$saved = $mem.Save()
$back = [RomRedux.Memory]::Load("$t\memory.json")
Check 'saved and read back the same' ($saved -and $back.Algorithm -eq 'Xpress8K' -and $back.Targets.Count -eq 1 -and $back.Excluded[0] -eq 'C:\Örnek Klasör' -and $back.History[0].Before -eq 17956088251)
Check 'the scan result is remembered' ($back.ScanDate -and $back.Suggestions.Count -eq 3 -and $back.Suggestions[0].EstimatedGain -eq $found[0].EstimatedGain)
Set-Content "$t\broken.json" '{ not json'
$fresh = [RomRedux.Memory]::Load("$t\broken.json")
Check 'an unreadable profile is backed up and cannot process files or save until reviewed' ((Test-Path "$t\broken.json.bad") -and $fresh.NeedsReview -and -not $fresh.CanProcess -and -not $fresh.Save() -and $null -eq $fresh.BeginOperation() -and $fresh.CreateEngine().IsProtected("$t\data"))
Set-Content "$t\old-memory.json" '{ "Algorithm": "Lzx", "Targets": [], "History": [] }'
Check 'a memory from before 0.5.0 (no language) stays Turkish' (([RomRedux.Memory]::Load("$t\old-memory.json")).Language -eq 'tr')
Set-Content "$t\new-memory.json" '{ "Algorithm": "Lzx", "Language": "" }'
Check 'a memory with an empty language still follows the system' (([RomRedux.Memory]::Load("$t\new-memory.json")).Language -eq '')
# Lines without a run name (written before the reports) are told apart by action and time, the others by their name.
$start = Get-Date
foreach ($line in @('compress', 0, ''), @('compress', 1, ''), @('decompress', 2, ''), @('compress', 60, ''), @('compress', 60, 'a'), @('compress', 60, 'a'), @('compress', 60, 'b')) {
    $h = [RomRedux.HistoryEntry]::new(); $h.Action = $line[0]; $h.When = $start.AddSeconds($line[1]); $h.Run = $line[2]; $fresh.History.Add($h)
}
Check 'history lines are gathered into runs' ((($fresh.Runs() | ForEach-Object { $_.Count }) -join ',') -eq '2,1,1,2,1')
Check 'a run without a report file has none' ($null -eq $fresh.LoadReport('yok') -and $null -eq $fresh.LoadReport(''))

'--- window'
[Windows.Forms.Control]::CheckForIllegalCrossThreadCalls = $true
[Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Forms.WindowsFormsSynchronizationContext]::new())
$f = [RomRedux.MainForm]::new("$t\memory.json")
$f.StartPosition = 'Manual'; $f.Location = [Drawing.Point]::new(-3000, 50); $f.Show(); [Windows.Forms.Application]::DoEvents()
$tabs = $f.Controls[0].Controls | Where-Object { $_ -is [Windows.Forms.TabControl] }
foreach ($i in 0..4) {
    $tabs.SelectedIndex = $i; [Windows.Forms.Application]::DoEvents()
    $b = [Drawing.Bitmap]::new($f.Width, $f.Height); $f.DrawToBitmap($b, [Drawing.Rectangle]::new(0, 0, $f.Width, $f.Height)); $b.Save("$t\window-$i.png"); $b.Dispose()
}
Check "window opened and drawn ($t\window-0..4.png)" ($tabs.TabCount -eq 5 -and (Test-Path "$t\window-4.png"))

# The suggestions: Program Files (changed too much) and the Public folder (suitable). The scratch data folder
# is in the compress list, so it is not shown as a suggestion. The window's own methods are called, since nothing here can click.
$list = $tabs.TabPages[1].Controls[0].Controls | Where-Object { $_ -is [Windows.Forms.ListView] }
function Call($name, [object[]]$with) { $f.GetType().GetMethod($name, [Reflection.BindingFlags]'NonPublic, Instance').Invoke($f, $with) | Out-Null }
function Paths { ($list.Items | ForEach-Object { $_.Text }) -join ' | ' }
Check 'suggestions start with the largest estimated gain, without the folder that is in the compress list' ((Paths) -eq "$env:ProgramFiles | $env:PUBLIC")
Call 'SortSuggestions' 4
Check 'a click on the Öneri head puts the suitable ones first, the unadvised last' ((Paths) -eq "$env:PUBLIC | $env:ProgramFiles" -and $list.Columns[4].Text -eq 'Öneri ▲')
Call 'SortSuggestions' 4
Check 'a second click turns the order round' ($list.Items[0].Text -eq $env:ProgramFiles -and $list.Columns[4].Text -eq 'Öneri ▼')
Call 'SortSuggestions' 1
Check 'a click on Boyut puts the largest folder first' ((Paths) -eq "$env:ProgramFiles | $env:PUBLIC" -and $list.Columns[4].Text -eq 'Öneri')
Call 'SortSuggestions' 0
$byName = [string[]]@($env:ProgramFiles, $env:PUBLIC)
[Array]::Sort($byName, [StringComparer]::Create([RomRedux.Fmt]::Culture, $true))
Check 'a click on Klasör sorts by name' ((Paths) -eq ($byName -join ' | ') -and $list.Columns[0].Text -eq 'Klasör ▲')
Call 'CheckAdvised' @()
Check 'select all ticks only the suitable folder' (($list.CheckedItems | ForEach-Object { $_.Text }) -join '|' -eq $env:PUBLIC)
Call 'SortSuggestions' 3
Check 'ticks survive a sort' ($list.CheckedItems.Count -eq 1 -and $list.CheckedItems[0].Text -eq $env:PUBLIC)
$tabs.SelectedIndex = 1; [Windows.Forms.Application]::DoEvents()
$b = [Drawing.Bitmap]::new($f.Width, $f.Height); $f.DrawToBitmap($b, [Drawing.Rectangle]::new(0, 0, $f.Width, $f.Height)); $b.Save("$t\window-1.png"); $b.Dispose()
$picked = $tabs.TabPages[1].Controls[0].Controls | Where-Object { $_ -is [Windows.Forms.Label] -and $_.Text -like 'İşaretli*' }
Check 'the ticked rows are added up under the list' ($picked.Text -eq 'İşaretli: 1 klasör · 3,00 GB · tahmini kazanç ≈ 1,00 GB')
$picker=$f.GetType().GetField('algorithm', [Reflection.BindingFlags]'NonPublic, Instance').GetValue($f)
Check 'no method is marked until one is picked' ($picker.SelectedIndex -eq -1)
$picker.SelectedIndex=0
Check 'scan rows and checked gains follow LZX without losing the selection' ($picked.Text -eq 'İşaretli: 1 klasör · 3,00 GB · tahmini kazanç ≈ 2,00 GB' -and $list.CheckedItems.Count -eq 1)
$picker.SelectedIndex=2
$list.Items | Where-Object { $_.Text -eq $env:ProgramFiles } | ForEach-Object { $_.Checked = $true }
Check 'a tick by hand is added to the sum' ($picked.Text -eq 'İşaretli: 2 klasör · 9,00 GB · tahmini kazanç ≈ 3,00 GB')
Call 'UncheckSuggestions' @()
Check 'clear removes every tick' ($list.CheckedItems.Count -eq 0 -and $picked.Text -eq 'İşaretli klasör yok.')
$list.Items | Where-Object { $_.Text -eq $env:PUBLIC } | ForEach-Object { $_.Checked = $true }
Call 'AddSuggested' @()
$wanted = $f.GetType().GetField('targets', [Reflection.BindingFlags]'NonPublic, Instance').GetValue($f)
$row = $wanted.Items | Where-Object { $_.Text -eq $env:PUBLIC }
$running = $f.GetType().GetField('busy', [Reflection.BindingFlags]'NonPublic, Instance').GetValue($f)
Check 'a ticked suggestion goes to the compress list with the scan''s numbers' ($row.SubItems[1].Text -eq '3,00 GB' -and $row.SubItems[2].Text -eq '3,00 GB' -and $row.SubItems[4].Text -eq 'taramadan · tahmini ≈ 1,00 GB')
Check 'and nothing is measured a second time' (-not $running -and $list.CheckedItems.Count -eq 0)
$sizeLabel = $f.GetType().GetField('totalSize', [Reflection.BindingFlags]'NonPublic, Instance').GetValue($f)
$gainLabel = $f.GetType().GetField('estimatedGain', [Reflection.BindingFlags]'NonPublic, Instance').GetValue($f)
$dataRow = $wanted.Items | Where-Object { $_.Text -eq "$t\data" }
$dataRow.Checked = $false
Check 'the selection beside Compress uses the scan estimate immediately' ($sizeLabel.Text -eq '3,00 GB' -and $gainLabel.Text -eq '≈ 1,00 GB')
$picker.SelectedIndex=1
Check 'an added scan row and the total switch to XPRESS16K' ($row.SubItems[4].Text -eq 'taramadan · tahmini ≈ 1,50 GB' -and $gainLabel.Text -eq '≈ 1,50 GB')
$picker.SelectedIndex=3
Check 'a method with no saving shows zero' ($gainLabel.Text -eq '≈ '+[RomRedux.Fmt]::Bytes(0))
$picker.SelectedIndex=2
$dataRow.Checked = $true
Check 'an unmeasured row prevents a misleading partial total' ($sizeLabel.Text -ne '3,00 GB' -and $gainLabel.Text -ne '≈ 1,00 GB')
Check 'once in the compress list it is no longer a suggestion' ((Paths) -eq $env:ProgramFiles)
$row.Selected = $true
Call 'RemoveSelected' @()
Check 'taken out of the compress list it is a suggestion again' ((Paths) -eq "$env:ProgramFiles | $env:PUBLIC")
$list.Items | Where-Object { $_.Text -eq $env:PUBLIC } | ForEach-Object { $_.Checked = $true }
Call 'ProtectSuggested' @()
$kept = [RomRedux.Memory]::Load("$t\memory.json")
$box = $tabs.TabPages[3].Controls[0].Controls | Where-Object { $_ -is [Windows.Forms.ListView] }
$shielded = $box.Items | Where-Object { $_.Text -eq $env:PUBLIC }
Check 'ticked suggestions move to Korunanlar' ($kept.Excluded -contains $env:PUBLIC -and $shielded)
Check 'a size is not read while the page is out of view' ($shielded.SubItems[1].Text -eq '…')
$null = $f.Handle
$tabs.SelectedIndex = 3
Call 'ReadProtectedSizes' @()
$until = [DateTime]::UtcNow.AddSeconds(60)
while ($shielded.SubItems[1].Text -eq '…' -and [DateTime]::UtcNow -lt $until) { [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 20 }
Check 'the page shows what a protected folder takes' ($shielded.SubItems[1].Text -match '\d')
$sized = [IO.Directory]::CreateDirectory("$t\sized\inner").Parent.FullName
$noise = [byte[]]::new(1MB); [Random]::new(7).NextBytes($noise)
[IO.File]::WriteAllBytes("$sized\one.bin", $noise); [IO.File]::WriteAllBytes("$sized\inner\two.bin", $noise)
$null = New-Item -ItemType HardLink -Path "$sized\inner\again.bin" -Target "$sized\one.bin"
$null = New-Item -ItemType Junction -Path "$sized\alias" -Target "$sized\inner"
$measure = [RomRedux.Memory].Assembly.GetType('RomRedux.FolderSizes').GetMethod('Measure', [Reflection.BindingFlags]'NonPublic,Static')
$answer = $measure.Invoke($null, @($sized, [Threading.CancellationToken]::None, $null))
Check 'a file with two names counts once and links are not followed' ($answer.Item1 -eq 2MB -and -not $answer.Item2)
Check 'a folder that is gone has no size' ($null -eq $measure.Invoke($null, @("$t\gone", [Threading.CancellationToken]::None, $null)).Item1)
$sizesType = $measure.DeclaringType; $static = [Reflection.BindingFlags]'NonPublic,Public,Static'
$known = $sizesType.GetField('known', $static).GetValue($null)
$null = [IO.Directory]::CreateDirectory("$t\beside"); $beside = [RomRedux.Memory]::Load("$t\beside\memory.json"); $null = $beside.Save()
$known[$sized] = [ValueTuple[Nullable[long], bool, datetime]]::new(2MB, $false, [datetime]::UtcNow)
$sizesType.GetMethod('KeepBeside', $static).Invoke($null, @($beside)); $sizesType.GetMethod('Save', $static).Invoke($null, @())
$known.Clear(); $sizesType.GetMethod('KeepBeside', $static).Invoke($null, @($beside))
Check 'the sizes read once are there for the next window' ($known.Count -ge 1 -and $known[$sized].Item1 -eq 2MB)
$known.Clear(); [IO.File]::WriteAllText("$t\beside\sizes.json", '{broken'); $sizesType.GetMethod('KeepBeside', $static).Invoke($null, @($beside))
Check 'a broken size file only means reading again' ($known.Count -eq 0)
$sizesType.GetField('keeper', $static).SetValue($null, $null)
Check 'and leave the suggestions and the compress list' ((Paths) -eq $env:ProgramFiles -and $kept.Suggestions.Count -eq 2 -and $kept.Targets -notcontains $env:PUBLIC)
$tabs.SelectedIndex = 1; [Windows.Forms.Application]::DoEvents()
$b = [Drawing.Bitmap]::new($f.Width, $f.Height); $f.DrawToBitmap($b, [Drawing.Rectangle]::new(0, 0, $f.Width, $f.Height)); $b.Save("$t\window-1.png"); $b.Dispose()

'--- a run from the window and its report'
# Hafıza holds one closed line per run; opening it shows the run's report. One file is held open, so the run has a failure to report.
$tree = $tabs.TabPages[2].Controls[0].Controls | Where-Object { $_ -is [Windows.Forms.TreeView] }
$summary = $tabs.TabPages[2].Controls[0].Controls | Where-Object { $_ -is [Windows.Forms.Label] }
function Lines($node) { ($node.Nodes | ForEach-Object { $_.Text }) -join "`n" }
$dataRow = $wanted.Items | Where-Object { $_.Text -eq "$t\data" }
Check 'the old history line is one closed run' ($tree.Nodes.Count -eq 1 -and -not $tree.Nodes[0].IsExpanded -and $tree.Nodes[0].Text -like '* · Sıkıştırma · LZX · 1 hedef · kazanç 5,33 GB · süre 28 dk 0 sn · 3 başarısız')
Check 'the compress list shows when each folder was last compressed' ($wanted.Columns[5].Text -eq 'Son sıkıştırma' -and $dataRow.SubItems[5].Text -eq $entry.When.ToString('dd.MM.yyyy HH:mm'))
$tree.Nodes[0].Expand()
$old = $tree.Nodes[0].Nodes | Where-Object { $_.Text -like 'Başarısız*' }
Check 'a run from before the reports says the names were not kept and still names the target with its count' ($old.Text -eq 'Başarısız dosyalar: 3' -and $old.Nodes.Count -eq 2 -and $old.Nodes[0].Text -like '*tutulmadı*' -and $old.Nodes[1].Text -eq "$($entry.Path) · 3 dosya")
$tree.Nodes[0].Collapse()

$held = [IO.File]::Open("$t\data\keep\$((Get-ChildItem "$t\data\keep")[0].Name)", 'Open', 'ReadWrite', 'None')
# Under Application.Run the end of a run comes back to the window's thread by itself; here that has to be asked for.
[Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Forms.WindowsFormsSynchronizationContext]::new())
Call 'Start' 'compress'
$busy =$f.GetType().GetField('busy', [Reflection.BindingFlags]'NonPublic, Instance')
$wait = [Diagnostics.Stopwatch]::StartNew()
while ($busy.GetValue($f) -and $wait.Elapsed.TotalSeconds -lt 120) { [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 50 }
$held.Dispose()
"  run took $([math]::Round($wait.Elapsed.TotalSeconds, 1)) s, still busy: $($busy.GetValue($f))"
"  $((Lines $tree) -replace "`n", "`n  ")"
$kept = [RomRedux.Memory]::Load("$t\memory.json")
$run = $kept.History[-1].Run
$report = $kept.LoadReport($run)
Check "the run wrote a report file ($run)" ($run -like '*-compress' -and (Test-Path "$t\reports\$run.txt"))
Check 'the report holds the free space and the failed file with its reason' ($report.Free.Count -eq 1 -and $report.Failed.Count -eq 1 -and $report.Failed[0].Item1 -eq "$t\data" -and $report.Failed[0].Item2[0].Path -eq $held.Name -and $report.Failed[0].Item2[0].Reason -eq 'kullanımda')
Check 'the new run is the first line, closed' ($tree.Nodes.Count -eq 2 -and -not $tree.Nodes[0].IsExpanded -and $tree.Nodes[0].Text -like '* · Sıkıştırma · XPRESS8K · 1 hedef · kazanç * · 1 başarısız')
Check 'the summary names the last compression' ($summary.Text -like "2 işlem · son sıkıştırma: $($kept.History[-1].When.ToString('dd.MM.yyyy HH:mm'))")
$tree.Nodes[0].Expand()
$shown = Lines $tree.Nodes[0]
"  $($shown -replace "`n", "`n  ")"
Check 'opened, it shows the totals, the free space and how it ran' ($shown -like "Diskte: *kazanç*`nDosyalar: 44 sıkıştırıldı · 2 atlandı · 1 başarısız`nBoş alan (*): * → *`nYönetici *`nBaşarısız dosyalar: 1`nHedefler: 1")
$bad = $tree.Nodes[0].Nodes | Where-Object { $_.Text -like 'Başarısız*' }
$bad.Expand(); $bad.Nodes[0].Expand()
Check 'the failed files open by target, then by file' ($bad.Nodes[0].Text -eq "$t\data · 1 kullanımda" -and $bad.Nodes[0].Nodes[0].Text -eq "keep\$(Split-Path $held.Name -Leaf)")
$each = $tree.Nodes[0].Nodes | Where-Object { $_.Text -like 'Hedefler*' }
Check 'and each target has its own line' ($each.Nodes.Count -eq 1 -and $each.Nodes[0].Text -like "$t\data · * → * · kazanç * · 44 sıkıştırıldı · 2 atlandı · 1 başarısız")
$tabs.SelectedIndex = 2; $each.Expand(); [Windows.Forms.Application]::DoEvents()
$b = [Drawing.Bitmap]::new($f.Width, $f.Height); $f.DrawToBitmap($b, [Drawing.Rectangle]::new(0, 0, $f.Width, $f.Height)); $b.Save("$t\window-2.png"); $b.Dispose()
$tabs.SelectedIndex = 0; [Windows.Forms.Application]::DoEvents()
$b = [Drawing.Bitmap]::new($f.Width, $f.Height); $f.DrawToBitmap($b, [Drawing.Rectangle]::new(0, 0, $f.Width, $f.Height)); $b.Save("$t\window-0.png"); $b.Dispose()
$tree.SelectedNode = $bad.Nodes[0].Nodes[0]
Call 'DeleteHistoryEntry' @()
Check 'deleting a run takes its report file with it' ($tree.Nodes.Count -eq 1 -and -not (Test-Path "$t\reports\$run.txt") -and [RomRedux.Memory]::Load("$t\memory.json").History.Count -eq 1)

$wipe = [RomRedux.Memory]::Load("$t\memory.json")
$wipe.Excluded.Add("$t\kept-out")
Set-Content "$t\reports\older-run.txt" 'x'
$listed = $wipe.Targets.Count
$left = $wipe.ClearHistory(); $null = $wipe.Save()
$after = [RomRedux.Memory]::Load("$t\memory.json")
Check 'clearing history keeps unrelated notes, the list and protected folders' ($left -eq 0 -and $after.History.Count -eq 0 -and @(Get-ChildItem "$t\reports" -Filter *.txt).Count -eq 1 -and (Get-Content "$t\reports\older-run.txt" -Raw).Trim() -eq 'x' -and $after.Targets.Count -eq $listed -and $after.Excluded -contains "$t\kept-out")
$sizes = [Drawing.Icon]::new($f.Icon, 16, 16).Width, [Drawing.Icon]::new($f.Icon, 48, 48).Width
Check "the window carries the cube icon in small and large ($($sizes -join ', '))" ($sizes[0] -eq 16 -and $sizes[1] -eq 48)
$f.Close(); $f.Dispose()

'--- first use: a folder, a nested file, a sibling, and back to the empty state'
[Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Forms.WindowsFormsSynchronizationContext]::new())
$f = [RomRedux.MainForm]::new("$t\start.json")
try {
    $f.StartPosition = 'Manual'; $f.Location = [Drawing.Point]::new(-3000, 50)
    $f.Show(); [Windows.Forms.Application]::DoEvents()
    # This second window also runs without Application.Run. Finish its preview on the UI thread.
    [Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Forms.WindowsFormsSynchronizationContext]::new())
    function Get-FirstUseControl($name) { ,$f.GetType().GetField($name, 'NonPublic, Instance').GetValue($f) }
    $welcome = Get-FirstUseControl 'welcome'
    $items = Get-FirstUseControl 'targets'
    $size = Get-FirstUseControl 'totalSize'
    $estimate = Get-FirstUseControl 'estimatedGain'
    (Get-FirstUseControl 'algorithm').SelectedIndex = 0
    Check 'an empty list opens directly on the drop area' ($welcome.Visible -and $welcome.AllowDrop -and -not $items.Visible)
    [void][IO.Directory]::CreateDirectory("$t\Games")
    [void][IO.Directory]::CreateDirectory("$t\Games2")
    [IO.File]::WriteAllText("$t\Games\one.txt", ('abcdefgh' * 32768))
    [IO.File]::WriteAllText("$t\Games\two.txt", ('12345678' * 32768))
    [IO.File]::WriteAllText("$t\Games2\photo.jpg", ('abcdefgh' * 32768))
    $paths = [string[]]@("$t\Games", "$t\Games\one.txt", "$t\Games2", "$t\Games\")
    Call 'AddTargets' @($paths, $true)
    $wait.Restart()
    while ($busy.GetValue($f) -and $wait.Elapsed.TotalSeconds -lt 15) { [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 15 }
    Check "adding targets includes a nested file once ($($items.Items.Count) rows, $($size.Text), $($estimate.Text))" (-not $busy.GetValue($f) -and $items.Items.Count -eq 3 -and $size.Text -eq '768 KB' -and $estimate.Text -eq '≈ 504 KB')
    Check 'the first preview writes no compression history' (([RomRedux.Memory]::Load("$t\start.json")).History.Count -eq 0)
    $items.Items[0].Checked = $false
    Check 'unticking the parent immediately uses the child and sibling' ($size.Text -eq '512 KB' -and $estimate.Text -eq '≈ 252 KB')
    # DoEvents restores PowerShell's context. Reinstall the UI context and wait for the whole
    # continuation, including button layout, before removing the rows or disposing the window.
    [Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Forms.WindowsFormsSynchronizationContext]::new())
    $start = $f.GetType().GetMethod('RunAsync', [Reflection.BindingFlags]'NonPublic, Instance')
    $pending = $start.Invoke($f, @('compress', [string[]]@($paths[1], $paths[2])))
    Call 'StopRun' @()
    $wait.Restart()
    while (-not $pending.IsCompleted -and $wait.Elapsed.TotalSeconds -lt 15) { [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 15 }
    if (-not $pending.IsCompleted) { throw 'Timed out waiting for Stop' }
    $pending.GetAwaiter().GetResult() | Out-Null
    Check 'Stop during the initial program check prevents the write and preserves the preview' (-not $busy.GetValue($f) -and $estimate.Text -eq '≈ 252 KB' -and ([RomRedux.Memory]::Load("$t\start.json")).History.Count -eq 0)
    foreach ($row in $items.Items) { $row.Selected = $true }
    Call 'RemoveSelected' @()
    [Windows.Forms.Application]::DoEvents()
    Check 'removing every row returns to the start screen' ($welcome.Visible -and -not $items.Visible -and -not (Get-FirstUseControl 'selectionBar').Visible)
} finally { $f.Dispose() }

if ($failed) { "FAILED: $failed check(s)"; exit 1 } else { 'All checks passed.' }
