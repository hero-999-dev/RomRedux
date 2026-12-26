# Run the shipping executable's --recompress mode with isolated data. No scheduled task is created.
param([Parameter(Mandatory)][string]$Dll,[Parameter(Mandatory)][string]$Archive)
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.Encoding]::UTF8
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type -Path $Dll
$env:ROMREDUX_DISABLE_UPDATE_CHECK='1'
$env:ROMREDUX_LANG='tr'
$root=[IO.Directory]::CreateTempSubdirectory("rr-worker-").FullName
$env:DOTNET_BUNDLE_EXTRACT_BASE_DIR=Join-Path $root 'bundle'
# An isolated process name prevents the user's live window from suppressing this test worker.
$exe=Join-Path $root ("rr-test-"+[Guid]::NewGuid().ToString('N')+'.exe')
$zip=[IO.Compression.ZipFile]::OpenRead((Get-Item -LiteralPath $Archive).FullName)
try {
    if(($zip.Entries.FullName -join '|') -cne 'RomRedux/RomRedux.exe|RomRedux/Uninstall RomRedux.cmd'){throw 'Unexpected Windows archive.'}
    [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.Entries[0],$exe,$false)
} finally { $zip.Dispose() }
$hash=(Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
$version=(Get-Item -LiteralPath $exe).VersionInfo.ProductVersion.Split('+')[0]
if ($version -ne '0.6.10' -or [RomRedux.Memory].Assembly.GetName().Version.ToString(3) -ne $version){throw 'Version mismatch.'}
$profile=Join-Path $root ('RomRedux-Data\'+[Environment]::MachineName+'\memory.json')
$set=Join-Path $root 'samples'
$protected=Join-Path $set 'protected'
$pending=Join-Path $set 'pending'
$normal=Join-Path $set 'control.bin'
$secret=Join-Path $protected 'sample.bin'
$later=Join-Path $pending 'new.bin'
[IO.Directory]::CreateDirectory($protected)|Out-Null
[IO.Directory]::CreateDirectory($pending)|Out-Null
$key=[RomRedux.Engine]::new($null).Compress([string[]]@($set),[RomRedux.Algorithm]::Lzx,[Threading.CancellationToken]::None)[0].TargetKey
if($key -notmatch '^[0-9A-F]{64}$'){throw 'Cannot bind the selected folder.'}
$bytes=[byte[]]::new(1MB)
for($i=0;$i -lt 256;$i++){$bytes[$i]=65+$i%23}
foreach ($sample in @($secret,$normal)){[IO.File]::WriteAllBytes($sample,$bytes)}
$expected=(Get-FileHash -LiteralPath $secret).Hash
$memory=[RomRedux.Memory]::Load($profile)
$memory.Language='tr'
$memory.Targets.Add($set)
$memory.History.Add([RomRedux.HistoryEntry]@{Action='compress';Path=$set;When=[datetime]::Now.AddHours(-2);TargetKey=$key;Algorithm='LZX'})
if(!$memory.Save()){throw 'Initial save failed.'}
$old=[RomRedux.Memory]::Load($profile)
$memory.Excluded.Add($protected)
if(!$memory.Save() -or $old.Save()){throw 'The newer exclusion was lost.'}

function Test-RomReduxPacked([string]$Sample){
    $view=[RomRedux.Engine]::new($null).Measure([string[]]@($Sample),[Threading.CancellationToken]::None)[0]
    if($view.Files -ne 1 -or (Get-FileHash -LiteralPath $Sample).Hash -ne $expected){throw 'Content check failed.'}
    return $view.AlreadyCompressed -eq 1
}
function Test-RomReduxWorker([string]$Label,[int]$ExitCode,[int]$HistoryCount){
    $process=Start-Process -FilePath $exe -ArgumentList '--recompress' -WorkingDirectory $root -WindowStyle Hidden -PassThru
    if(!$process.WaitForExit(30000)){throw 'Worker timeout.'}
    if($process.ExitCode -ne $ExitCode){throw "Wrong return from $Label, exit $($process.ExitCode)."}
    $current=[RomRedux.Memory]::Load($profile)
    $packed=Test-RomReduxPacked $normal
    $changed=Test-RomReduxPacked $secret
    $newFileChanged=(Test-Path -LiteralPath $later) -and (Test-RomReduxPacked $later)
    if(!$packed -or $changed -or $newFileChanged -or $current.History.Count -ne $HistoryCount -or
       (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash -ne $hash){throw 'An unapproved file was processed.'}
    Write-Output ("RRWEEK "+(@{test=$Label;zipExeSha256=$hash;exit=$process.ExitCode;control=$packed;protectedFile=$changed;pendingFile=$newFileChanged;history=$current.History.Count;contentsEqual=$true;needsReview=$current.NeedsReview}|ConvertTo-Json -Compress))
}
Test-RomReduxWorker 'weekly-live' 0 2
$memory=[RomRedux.Memory]::Load($profile)
[IO.File]::WriteAllBytes($later,$bytes)
$memory.Excluded.Add($pending)
$held=[IO.File]::Open($profile,'Open','Read','Read')
try { if($memory.Save()){throw 'Expected the held profile to refuse replacement.'} } finally { $held.Dispose() }
Test-RomReduxWorker 'weekly-failed-save' 1 2
if(!$memory.Save()){throw 'Could not retry the profile write.'}
Test-RomReduxWorker 'weekly-retried' 0 2
$lease=$memory.BeginOperation()
if(!$lease){throw 'The test could not acquire the profile.'}
try { Test-RomReduxWorker 'weekly-other-window' 1 2 } finally { $lease.Dispose() }
$memory=[RomRedux.Memory]::Load($profile)
$expectedPlain=[ordered]@{}
foreach($name in 'replacement','restored','legacy','cancelled','restored-parent','unavailable'){
    $folder=Join-Path $root $name
    $child=Join-Path $folder 'child'
    $null=[IO.Directory]::CreateDirectory($child)
    $selected=if($name -eq 'restored-parent'){$child}else{$folder}
    $memory.Targets.Add($selected)
    $engine=$memory.CreateEngine()
    $binding=$engine.Compress([string[]]@($selected),[RomRedux.Algorithm]::Lzx,[Threading.CancellationToken]::None)[0].TargetKey
    if(!$binding){throw 'Missing root key.'}
    $h=[RomRedux.HistoryEntry]@{Action='compress';Path=$selected;When=[datetime]::Now.AddHours(-2);Algorithm='LZX';TargetKey=$binding}
    if($name -eq 'legacy'){$h.TargetKey=$null}
    if($name -eq 'unavailable'){$h.TargetKey=('F'*64)}
    if($name -eq 'cancelled'){$h.Cancelled=$true}
    $memory.History.Add($h)
    if($name -eq 'replacement'){
        [IO.Directory]::Move($folder,($folder+'-kept'))
        $null=[IO.Directory]::CreateDirectory($child)
    }
    $sample=Join-Path $child 'test.bin'
    [IO.File]::WriteAllBytes($sample,$bytes)
    if($name -in @('restored','restored-parent')){
        $restored=if($name -eq 'restored-parent'){$folder}else{$child}
        $compress=$engine.Compress([string[]]@($selected),[RomRedux.Algorithm]::Lzx,[Threading.CancellationToken]::None)[0]
        $restore=$engine.Decompress([string[]]@($restored),[Threading.CancellationToken]::None)[0]
        if($compress.Changed -ne 1 -or $restore.Changed -ne 1){throw 'Restore control failed.'}
        $memory.History.Add([RomRedux.HistoryEntry]@{Action='decompress';Path=$restored;When=[datetime]::Now.AddHours(-1);Changed=1;TargetKey=$restore.TargetKey})
    }
    $expectedPlain[$sample]=[IO.File]::GetLastWriteTimeUtc($sample).Ticks
}
$fresh=Join-Path $set 'fresh.bin'
[IO.File]::WriteAllBytes($fresh,$bytes)
if(!$memory.Save()){throw 'Could not save mixed weekly fixtures.'}
Test-RomReduxWorker 'weekly-mixed' 0 ($memory.History.Count+1)
if(!(Test-RomReduxPacked $fresh)){throw 'Valid new file was not compressed.'}
Test-RomReduxWorker 'weekly-no-op' 0 ($memory.History.Count+1)
foreach($item in $expectedPlain.GetEnumerator()){
    if((Test-RomReduxPacked $item.Key) -or [IO.File]::GetLastWriteTimeUtc($item.Key).Ticks -ne $item.Value){throw 'An unapproved target changed.'}
}
# A file held open by another program is reported, keeps the target listed and is taken by the next run.
$count=$memory.History.Count+1
$busy=Join-Path $set 'busy.bin'
[IO.File]::WriteAllBytes($busy,$bytes)
$held=[IO.File]::Open($busy,'Open','Read','None')
try { Test-RomReduxWorker 'weekly-file-in-use' 2 ($count+1) } finally { $held.Dispose() }
$line=[RomRedux.Memory]::Load($profile).History[-1]
if($line.Failed -ne 1 -or $line.Busy -ne 1 -or !$line.Repeated -or (Test-RomReduxPacked $busy)){throw 'The open file was not reported as in use.'}
Test-RomReduxWorker 'weekly-after-in-use' 0 ($count+2)
if(!(Test-RomReduxPacked $busy)){throw 'The file was not taken after it was closed.'}
# A file that cannot get smaller is tried once, then left alone until it changes.
$noise=Join-Path $set 'noise.bin'
$random=[byte[]]::new(1MB)
[Random]::new(7).NextBytes($random)
[IO.File]::WriteAllBytes($noise,$random)
Test-RomReduxWorker 'weekly-no-gain' 0 ($count+3)
if([IO.File]::ReadAllText($profile) -notmatch '"NoGain": "[A-Za-z0-9+/=]{12}"'){throw 'The file without gain was not remembered.'}
Test-RomReduxWorker 'weekly-no-gain-remembered' 0 ($count+3)
[Random]::new(8).NextBytes($random)
[IO.File]::WriteAllBytes($noise,$random)
Test-RomReduxWorker 'weekly-no-gain-changed' 0 ($count+4)
[IO.File]::WriteAllText($profile,'{')
Test-RomReduxWorker 'weekly-corrupt' 1 0
$recovered=[RomRedux.Memory]::Load($profile)
if(!$recovered.NeedsReview -or $recovered.Excluded.Count -ne 2){throw 'Both exclusions must be recovered.'}
