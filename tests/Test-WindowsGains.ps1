# A periodic sample can span 4, 8, 16 or 32 KiB windows. Compare the
# in-memory estimates with WOF on isolated NTFS files, never a user's files.
param([Parameter(Mandatory)][string]$Dll)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type -Path $Dll
$root=[IO.Directory]::CreateTempSubdirectory("rr-gains-").FullName
$ct=[Threading.CancellationToken]::None
$mem=[RomRedux.Memory]::Load((Join-Path $root 'profile/memory.json'))
if(!$mem.CanProcess -or $mem.Targets.Count){throw 'Wrong test profile.'}
$stats=[Collections.Generic.List[object]]::new()
foreach($period in (256,4096,8192,16384,32768)){
    $rng=[System.Random]::new(575)
    $chunk=[byte[]]::new($period)
    $rng.NextBytes($chunk)
    foreach($method in ('Xpress4K','Xpress8K','Xpress16K','Lzx')){
        $dir=Join-Path $root "p$period/$method"
        $null=[IO.Directory]::CreateDirectory($dir)
        $target=Join-Path $dir 'sample.dat'
        $stream=[IO.File]::Open($target,'CreateNew','Write','None')
        try{for($p=0;$p -lt 1MB;$p+=$period){$stream.Write($chunk,0,$period)}}finally{$stream.Dispose()}
        $hash=(Get-FileHash -LiteralPath $target).Hash
        $stamp=(Get-Item -LiteralPath $target).LastWriteTimeUtc.Ticks
        $a=$mem.CreateEngine().Preview([string[]]@($dir),$ct)[0]
        if($null -eq $a.Gains.$method -or $a.Gains.$method -lt 0 -or $a.Gains.$method -gt $a.Loose){throw "Missing $method estimate."}
        if($mem.CreateEngine().Measure([string[]]@($dir),$ct)[0].AlreadyCompressed){throw 'Preview modified the file.'}
        $b=$mem.CreateEngine().Compress([string[]]@($dir),[RomRedux.Algorithm]$method,$ct)[0]
        $c=$mem.CreateEngine().Measure([string[]]@($dir),$ct)[0]
        if($b.Failed -or $b.Files -ne 1 -or $a.DiskBefore -ne 1MB -or $b.DiskAfter -ne $c.DiskBefore){throw 'Sample mismatch.'}
        if((Get-FileHash -LiteralPath $target).Hash -ne $hash -or (Get-Item -LiteralPath $target).LastWriteTimeUtc.Ticks -ne $stamp){throw 'Content or time changed.'}
        $stats.Add([pscustomobject]@{period=$period;method=$method;estimated=$a.Gains.$method;saved=($b.DiskBefore-$c.DiskBefore);packed=$c.AlreadyCompressed})
    }
}
foreach($s in $stats){'RRGAIN '+($s|ConvertTo-Json -Compress)}
$example=@($stats | Where-Object period -eq 8192)
if($example[0].estimated -or $example[1].estimated -or $example[2].estimated -lt 360KB -or $example[3].estimated -le $example[2].estimated){throw 'The 8 KiB regression is still present.'}
if($example | Where-Object {[Math]::Abs($_.saved-$_.estimated) -gt 100KB}){throw 'Periodic sample error exceeds tolerance.'}

# A mixed folder: one large file beside many small ones of the opposite kind. A plain mean of
# per-file ratios gets both directions wrong; the estimate has to follow the bytes.
function New-RomReduxMixed([string]$Name,[bool]$LargePacks,[int]$Small){
    $dir=Join-Path $root $Name
    $null=[IO.Directory]::CreateDirectory($dir)
    $rng=[System.Random]::new(911)
    $pattern=[byte[]]::new(256)
    $rng.NextBytes($pattern)
    function Write-Sample([string]$Path,[int]$Length,[bool]$Packs){
        $stream=[IO.File]::Open($Path,'CreateNew','Write','None')
        try{
            $block=[byte[]]::new(64KB)
            for($p=0;$p -lt $Length;$p+=$block.Length){
                if($Packs){for($i=0;$i -lt $block.Length;$i+=256){[Array]::Copy($pattern,0,$block,$i,256)}}else{$rng.NextBytes($block)}
                $stream.Write($block,0,$block.Length)
            }
        }finally{$stream.Dispose()}
    }
    Write-Sample (Join-Path $dir 'large.dat') 24MB $LargePacks
    for($n=0;$n -lt $Small;$n++){Write-Sample (Join-Path $dir "small$n.dat") 64KB (!$LargePacks)}
    $a=$mem.CreateEngine().Preview([string[]]@($dir),$ct)[0]
    $b=$mem.CreateEngine().Compress([string[]]@($dir),[RomRedux.Algorithm]::Xpress8K,$ct)[0]
    $c=$mem.CreateEngine().Measure([string[]]@($dir),$ct)[0]
    $saved=$a.DiskBefore-$c.DiskBefore
    'RRGAIN '+([pscustomobject]@{mixed=$Name;files=$a.Files;estimated=$a.Gains.Xpress8K;saved=$saved}|ConvertTo-Json -Compress)
    if($b.Failed -or $a.Files -ne $Small+1){throw 'Mixed sample mismatch.'}
    if([Math]::Abs($saved-$a.Gains.Xpress8K) -gt 0.15*$a.Logical){throw "Mixed folder estimate is off: $Name."}
}
New-RomReduxMixed 'mixed-large-plain' $false 39
New-RomReduxMixed 'mixed-large-packs' $true 39
New-RomReduxMixed 'mixed-many-plain' $false 300
New-RomReduxMixed 'mixed-many-packs' $true 300
