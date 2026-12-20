# Windows form and profile persistence checks. No system scheduler calls or live profiles.
param([Parameter(Mandatory)][string]$Dll)
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.Encoding]::UTF8
$env:ROMREDUX_LANG='tr'
$env:ROMREDUX_DISABLE_UPDATE_CHECK='1'
$root=[IO.Directory]::CreateTempSubdirectory("rr-profiles-").FullName
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type -Path $Dll
[RomRedux.L]::Use('tr')
[Threading.SynchronizationContext]::SetSynchronizationContext([System.Windows.Forms.WindowsFormsSynchronizationContext]::new())
$flags=[Reflection.BindingFlags]'Instance,NonPublic'
function Read-RomReduxField($instance,[string]$fieldName){
 $f=$instance.GetType().GetField($fieldName,$flags)
 return ,$f.GetValue($instance)
}
function Invoke-RomReduxWindowTest($form,[string]$method,[object[]]$arguments=@()){
 $m=$form.GetType().GetMethod($method,$flags)
 $pure=[object[]]::new($arguments.Count)
 for($i=0;$i -lt $pure.Count;$i++) { $pure[$i]=[string]$arguments[$i] }
 $m.Invoke($form,$pure)
}
function New-RomReduxLocalFixture([string]$name){
 $test=Join-Path $root $name
 $parent=Join-Path $test 'set'
 $inside=Join-Path $parent 'do-not-touch'
 New-Item -ItemType Directory -Path $inside|Out-Null
 [IO.File]::WriteAllBytes((Join-Path $inside 'sample.bin'),[Byte[]]::new(1MB))
 $path=Join-Path $test 'memory.json'
 $m=[RomRedux.Memory]::Load($path)
 $m.Language='tr';$m.Targets.Add($parent)
 $m.History.Add([RomRedux.HistoryEntry]@{Path=$parent;When=[datetime]::Now.AddHours(-2);Action='compress';Changed=1;Files=1;Algorithm='Lzx'})
 $m.Suggestions.Add([RomRedux.Suggestion]@{Path=$inside;Logical=1MB;OnDisk=1MB;Compressible=1MB;EstimatedGain=900KB;Files=1})
 $m.ScanDate=[datetime]::Now
 if(!$m.Save()){throw 'profile data not saved'}
 return [pscustomobject]@{File=$path;Parent=$parent;Secret=$inside}
}
function Test-RomReduxSuggested($win){
 $list=Read-RomReduxField $win 'suggestions'
 if($list.Items.Count -ne 1){throw 'missing fixture'}
 $list.Items[0].Checked=$true
 if($list.CheckedItems.Count -ne 1){throw 'fixture not checked'}
 $null=Invoke-RomReduxWindowTest $win 'ProtectSuggested'
 return (Read-RomReduxField $win 'scanStatus').Text
}
function Read-RomReduxWeeklyCount($profile){
 $e=$profile.CreateEngine()
 $candidates=[RomRedux.Recompress]::Candidates($profile)
 return [RomRedux.Recompress]::Loose($e.Measure($candidates,[Threading.CancellationToken]::None)).Count
}
function Log-RomReduxTest([string]$what,$measurements){
 Write-Output ("RRFORM "+(@{test=$what;details=$measurements}|ConvertTo-Json -Compress))
}
foreach($disallow in @($false,$true)){
 $fixture=New-RomReduxLocalFixture $(if($disallow){'save-denied'}else{'normal'})
 $win=[RomRedux.MainForm]::new($fixture.File)
 $held=$null
 try{
   if($disallow){$held=[IO.File]::Open($fixture.File,'Open','Read','Read')}
   $message=Test-RomReduxSuggested $win
   $volatile=Read-RomReduxField $win 'memory'
   if($held){$held.Dispose()}
   $saved=[RomRedux.Memory]::Load($fixture.File)
   $incl=$volatile.Excluded.Contains($fixture.Secret)
   $persist=$saved.Excluded.Contains($fixture.Secret)
   $weekly=Read-RomReduxWeeklyCount $saved
   if(!$incl -or !$persist -or $weekly -ne 0 -or $saved.NeedsReview -ne $disallow){throw 'Protection was lost on restart.'}
   $success=($message -eq "1 klasör Korunanlar'a alındı.")
   if($success -eq $disallow -or $volatile.SaveFailed -ne $disallow){throw 'Wrong success message.'}
   Log-RomReduxTest $(if($disallow){'save-failure'}else{'normal-save'}) @{shown=$message;excluded_in_memory=$incl;excluded_on_disk=$persist;weekly_candidates_after_reload=$weekly;needs_review=$saved.NeedsReview}
   if($disallow){
     $null=Invoke-RomReduxWindowTest $win 'ReviewProtection'
     $check=[RomRedux.Memory]::Load($fixture.File)
     if(!$check.CanProcess -or !$check.Excluded.Contains($fixture.Secret) -or (Read-RomReduxWeeklyCount $check)){throw 'Retry not effective.'}
     Log-RomReduxTest 'save-retry' @{can_process=$check.CanProcess;exclusions=$check.Excluded.Count}
   }
 }finally{if($held){$held.Dispose()};$win.Dispose()}
}
$fixture=New-RomReduxLocalFixture 'stale'
$one=[RomRedux.MainForm]::new($fixture.File)
$two=[RomRedux.MainForm]::new($fixture.File)
try{
 $msg=Test-RomReduxSuggested $one
 $before=[RomRedux.Memory]::Load($fixture.File)
 $denied1=Invoke-RomReduxWindowTest $one 'Refusal' @($fixture.Secret)
 $denied2=Invoke-RomReduxWindowTest $two 'Refusal' @($fixture.Secret)
 $null=Invoke-RomReduxWindowTest $two 'SaveTargets'
 $after=[RomRedux.Memory]::Load($fixture.File)
 if(!$denied1 -or !$denied2 -or $before.Excluded.Count -ne 1 -or $after.Excluded.Count -ne 1 -or (Read-RomReduxWeeklyCount $after)){throw 'Stale form bypassed a newer protection.'}
 Log-RomReduxTest 'two-open-forms' @{message=$msg;blocked_in_first=[bool]$denied1;blocked_in_second=[bool]$denied2;exclusions_before=$before.Excluded.Count;exclusions_after=$after.Excluded.Count;weekly_candidates_after_reload=(Read-RomReduxWeeklyCount $after)}
}finally{$one.Dispose();$two.Dispose()}
$fixture=New-RomReduxLocalFixture 'stale-suggestion'
$before=[RomRedux.Memory]::Load($fixture.File)
$before.Excluded.Add($fixture.Secret)
if(!$before.Save()){throw 'memory save'}
$form=[RomRedux.MainForm]::new($fixture.File)
try{
 $list=Read-RomReduxField $form 'suggestions'
 $declined=Invoke-RomReduxWindowTest $form 'Refusal' @($fixture.Secret)
 if($list.Items.Count -ne 0 -or !$declined){throw 'A cached protected suggestion remained active.'}
 Log-RomReduxTest 'cached-suggestions' @{visible_items=$list.Items.Count;rejected_at_add=[bool]$declined}
}finally{$form.Dispose()}

$fixture=New-RomReduxLocalFixture 'damaged'
$before=[RomRedux.Memory]::Load($fixture.File)
$before.Excluded.Add($fixture.Secret)
if(!$before.Save()){throw 'Could not save fixture.'}
[IO.File]::WriteAllText($fixture.File,'{')
$damaged=[RomRedux.MainForm]::new($fixture.File)
try{
 $profile=Read-RomReduxField $damaged 'memory'
 $text=(Read-RomReduxField $damaged 'protectionText').Text
 if(!$profile.NeedsReview -or $profile.CanProcess -or $profile.Save() -or !$profile.Excluded.Contains($fixture.Secret) -or
   (Read-RomReduxField $damaged 'tabs').SelectedIndex -ne 3 -or !$text){throw 'Unsafe damaged profile.'}
 Log-RomReduxTest 'damaged-profile' @{verified=$profile.CanProcess;visible_protection_tab=$true;recovered=$profile.Excluded.Count;shown=$text}
}finally{$damaged.Dispose()}
