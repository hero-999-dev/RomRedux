# Run against disposable files on an NTFS volume. Check the actual WOF provider
# independently of RomRedux's size-based eligibility test. No real profile is loaded.
param([Parameter(Mandatory)][string]$Dll, [int]$Passes=12)
$ErrorActionPreference='Stop'
if (!$IsWindows -or $Passes -lt 1 -or $Passes -gt 1000) { throw 'Windows and 1..1000 passes required.' }
Add-Type -Path $Dll
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class RetentionWof {
    [DllImport("WofUtil.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern int WofIsExternalFile(string path, out int external, out uint provider, IntPtr info, IntPtr size);
    public static bool Packed(string path) {
        int result = WofIsExternalFile(path, out int external, out uint provider, IntPtr.Zero, IntPtr.Zero);
        if (result != 0) throw new InvalidOperationException("WOF status " + result.ToString("X8"));
        return external != 0 && provider == 2;
    }
}
'@
$dir=[IO.Directory]::CreateTempSubdirectory("rr-read-")
$root=$dir.FullName
$ct=[Threading.CancellationToken]::None
$engine=[RomRedux.Engine]::new($null)
$engine.MinGain=1
$checks=0
function Confirm-Retention([bool]$ok,[string]$detail) {
    if (!$ok) { throw "$method $detail" }
    $script:checks++
}
function Get-RetentionStats([string]$file) {
    $row=$engine.Measure([string[]]@($file),$ct)[0]
    Confirm-Retention ($row.Files -eq 1 -and !$row.Unavailable) 'missing measurement'
    return $row
}
function Confirm-ReadOnly([string]$name) {
    $stat=Get-RetentionStats $file
    Confirm-Retention ([RetentionWof]::Packed($file) -and $stat.AlreadyCompressed -eq 1 -and
        $stat.DiskBefore -eq $packed -and (Get-FileHash -LiteralPath $file).Hash -eq $expected) $name
}
try {
    $seed=[Text.Encoding]::ASCII.GetBytes("romredux-search-token over a large file 0123456789" + [Environment]::NewLine)
    $bytes=[byte[]]::new(4MB)
    $seed.CopyTo($bytes,0)
    for ($i=$seed.Length;$i -lt $bytes.Length;$i*=2) {
        [Array]::Copy($bytes,0,$bytes,$i,[Math]::Min($i,$bytes.Length-$i))
    }
    $expected=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
    $rg=Get-Command rg -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    $term='romredux-search-token'
    $hits=1+[Math]::Floor(($bytes.Length-$term.Length)/$seed.Length)
    foreach ($method in @('Lzx','Xpress4K','Xpress8K','Xpress16K')) {
        $folder=[IO.Directory]::CreateDirectory((Join-Path $root $method)).FullName
        $file=Join-Path $folder 'doc.txt'
        [IO.File]::WriteAllBytes($file,$bytes)
        $result=$engine.Compress([string[]]@($file),$method,$ct)[0]
        $packed=$result.DiskAfter
        Confirm-Retention ($result.Changed -eq 1 -and $packed -lt $bytes.Length) 'compress'
        Confirm-ReadOnly 'initial'
        for($pass=0;$pass -lt $Passes;$pass++) {
            $inputBytes=[IO.File]::ReadAllBytes($file)
            Confirm-Retention ($inputBytes.Length -eq $bytes.Length -and
                [Text.Encoding]::ASCII.GetString($inputBytes).Contains('romredux-search-token')) 'read and search'
            $map=[IO.MemoryMappedFiles.MemoryMappedFile]::CreateFromFile($file,'Open',[NullString]::Value,0,'Read')
            try {
                $view=$map.CreateViewAccessor(0,0,'Read')
                try { Confirm-Retention ($view.ReadByte($bytes.Length-1) -eq $bytes[-1]) 'read-only mapping' }
                finally { $view.Dispose() }
            } finally { $map.Dispose() }
            if ($rg) {
                # Count all matches through a directory walk, including the final block.
                # This is deliberately separate from a short-circuit search.
                $count=& $rg.Source --no-config -j 1 -F --hidden --no-ignore --count-matches --no-filename -- $term $folder
                Confirm-Retention ($LASTEXITCODE -eq 0 -and [long]$count -eq $hits) 'complete directory search'
                Confirm-ReadOnly 'complete ripgrep search'
            }
            $preview=$engine.Preview([string[]]@($folder),$ct)[0]
            Confirm-Retention ($preview.LooseFiles -eq 0 -and $preview.DiskBefore -eq $packed) 'preview'
            $null=$engine.Suggest($ct,[string[]]@($root))
            Confirm-ReadOnly 'preview, suggest, mapping, search, hash'
        }
        $noMatch=Select-String -LiteralPath $file -SimpleMatch -Pattern 'token-not-in-this-fixture' -Quiet
        Confirm-Retention (!$noMatch) 'PowerShell text search'
        Confirm-ReadOnly 'PowerShell search'
        if ($rg) {
            & $rg.Source --no-config -q -F 'romredux-search-token' -- $file
            Confirm-Retention ($LASTEXITCODE -eq 0) 'ripgrep search'
            Confirm-ReadOnly 'ripgrep'
        }
        $index=Join-Path $folder 'index.bin'
        [IO.File]::WriteAllBytes($index,[byte[]]::new(1MB))
        $withIndex=Get-RetentionStats $index
        Confirm-Retention ($withIndex.DiskBefore -ge 1MB) 'separate allocation for index'
        Confirm-ReadOnly 'index creation'
        $stamp=[IO.File]::GetLastWriteTimeUtc($file)
        $open=[IO.File]::Open($file,'Open','Read','ReadWrite')
        $open.Dispose()
        Confirm-ReadOnly 'read access sharing writes'
        $open=[IO.File]::Open($file,'Open','ReadWrite','Read')
        $open.Dispose()
        $afterOpen=[RetentionWof]::Packed($file)
        $openStat=Get-RetentionStats $file
        $sameWrite=[IO.File]::GetLastWriteTimeUtc($file) -eq $stamp
        Confirm-Retention ((Get-FileHash -LiteralPath $file).Hash -eq $expected) 'read-write open without writes'
        # An open with write access alone can materialize WOF data. Isolate that
        # observation from the next single-byte edit. Other Windows builds may differ.
        if (!$afterOpen) {
            Confirm-Retention ($openStat.DiskBefore -gt $packed) 'physical size after writable open'
            $null=$engine.Compress([string[]]@($file),$method,$ct)
        }
        Confirm-ReadOnly 'independent control for write'
        $changed=[byte[]]$bytes.Clone()
        $changed[17]=$changed[17] -bxor 1
        $write=[IO.File]::Open($file,'Open','Write','Read')
        try { $write.Position=17; $write.WriteByte($changed[17]); $write.Flush($true) }
        finally { $write.Dispose() }
        $plain=Get-RetentionStats $file
        $afterWrite=[RetentionWof]::Packed($file)
        $newHash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($changed))
        Confirm-Retention (!$afterWrite -and $plain.DiskBefore -gt $packed -and
            (Get-FileHash -LiteralPath $file).Hash -eq $newHash) 'single changed byte'
        $again=$engine.Compress([string[]]@($file),$method,$ct)[0]
        Confirm-Retention ($again.Changed -eq 1 -and [RetentionWof]::Packed($file) -and
            (Get-FileHash -LiteralPath $file).Hash -eq $newHash) 'recompression preserves new content'
        $replacement=Join-Path $folder 'replacement.tmp'
        [IO.File]::WriteAllBytes($replacement,$bytes)
        [IO.File]::Move($replacement,$file,$true)
        Confirm-Retention (![RetentionWof]::Packed($file) -and
            (Get-FileHash -LiteralPath $file).Hash -eq $expected) 'plain replacement'
        "RRREAD "+([ordered]@{method=$method;passes=$Passes;size=$bytes.Length;packed=$packed;readDelta=0;
            ripgrep=[bool]$rg;fullSearches=$(if ($rg) {$Passes} else {0});matches=$(if ($rg) {$hits} else {0});
            indexBytes=$withIndex.DiskBefore;packedAfterOpen=$afterOpen;openBytes=$openStat.DiskBefore;unchangedTime=$sameWrite;
            packedAfterWrite=$afterWrite;afterWrite=$plain.DiskBefore;recompressed=$again.DiskAfter;
            replacementPlain=$true;checks=$checks}|ConvertTo-Json -Compress)
    }
} finally {
    # Delete only the files created above in this unique fixture.
    if ($dir.Parent.FullName -ne [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -or
        $dir.Name -notlike 'rr-read-*' -or $dir.LinkTarget) { throw 'Unexpected test location.' }
    foreach ($name in @('Lzx','Xpress4K','Xpress8K','Xpress16K')) {
        $part=Join-Path $root $name
        if (![IO.Directory]::Exists($part)) { continue }
        if ([IO.DirectoryInfo]::new($part).LinkTarget) { throw 'Test directory changed.' }
        foreach($leaf in @('doc.txt','index.bin','replacement.tmp')) {
            [IO.File]::Delete((Join-Path $part $leaf))
        }
        [IO.Directory]::Delete($part)
    }
    [IO.Directory]::Delete($root)
}
