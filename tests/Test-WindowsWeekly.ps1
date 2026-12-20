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
    if($zip.Entries.Count -ne 1 -or $zip.Entries[0].FullName -cne 'RomRedux/RomRedux.exe'){throw 'Unexpected Windows archive.'}
    [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.Entries[0],$exe,$false)
} finally { $zip.Dispose() }
$hash=(Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
$version=(Get-Item -LiteralPath $exe).VersionInfo.ProductVersion.Split('+')[0]
if ($version -ne '0.6.2' -or [RomRedux.Memory].Assembly.GetName().Version.ToString(3) -ne $version){throw 'Version mismatch.'}
$profile=Join-Path $root ('RomRedux-Data\'+[Environment]::MachineName+'\memory.json')
$set=Join-Path $root 'samples'
$protected=Join-Path $set 'protected'
$pending=Join-Path $set 'pending'
$normal=Join-Path $set 'control.bin'
$secret=Join-Path $protected 'sample.bin'
$later=Join-Path $pending 'new.bin'
[IO.Directory]::CreateDirectory($protected)|Out-Null
[IO.Directory]::CreateDirectory($pending)|Out-Null
$bytes=[byte[]]::new(1MB)
for($i=0;$i -lt 256;$i++){$bytes[$i]=65+$i%23}
foreach ($sample in @($secret,$normal)){[IO.File]::WriteAllBytes($sample,$bytes)}
$expected=(Get-FileHash -LiteralPath $secret).Hash
$memory=[RomRedux.Memory]::Load($profile)
$memory.Language='tr'
$memory.Targets.Add($set)
$memory.History.Add([RomRedux.HistoryEntry]@{Action='compress';Path=$set;When=[datetime]::Now.AddHours(-2);Changed=1;Algorithm='LZX'})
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
[IO.File]::WriteAllText($profile,'{')
Test-RomReduxWorker 'weekly-corrupt' 1 0
$recovered=[RomRedux.Memory]::Load($profile)
if(!$recovered.NeedsReview -or $recovered.Excluded.Count -ne 2){throw 'Both exclusions must be recovered.'}
