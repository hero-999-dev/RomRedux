# Verify test-file attributes without changing NTFS settings or touching user files.
param([Parameter(Mandatory)][string]$Dll)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type -Path $Dll
$base = [IO.Directory]::CreateTempSubdirectory('rr-attributes-')
if ($base.LinkTarget -or (Get-Volume -FilePath $base.FullName).FileSystem -ne 'NTFS') { throw 'NTFS required' }
$hash = (Get-FileHash -LiteralPath $Dll).Hash.ToLowerInvariant()
$token = [Threading.CancellationToken]::None
$engine = [RomRedux.Engine]::new()
foreach ($flag in @('ReadOnly', 'Hidden', 'Offline')) {
    $attrs = [IO.FileAttributes]$flag
    $folder = $base.CreateSubdirectory($flag)
    $f = Join-Path $folder.FullName 'sample.bin'
    $sample = [IO.File]::Open($f, 'CreateNew', 'Write', 'None')
    try { $sample.Write([byte[]]::new(1MB), 0, 1MB) }
    finally { $sample.Dispose() }
    $original = (Get-FileHash -LiteralPath $f).Hash
    [IO.File]::SetAttributes($f, [IO.File]::GetAttributes($f) -bor $attrs)
    if (!([IO.File]::GetAttributes($f).HasFlag($attrs))) { throw "$flag not supported" }
    $direct = $engine.IsProtected($f)
    $preview = $engine.Measure([string[]]@($folder.FullName), $token)[0]
    $result = $engine.Compress([string[]]@($f), [RomRedux.Algorithm]::Lzx, $token)[0]
    $preserved = [IO.File]::GetAttributes($f).HasFlag($attrs)
    if ($flag -eq 'Offline' -and (!$direct -or $preview.Files -or $result.Changed)) { throw 'Offline file processed' }
    if (!$preserved) { throw 'Test attribute changed' }
    $same = $original -eq (Get-FileHash -LiteralPath $f).Hash
    if (!$same) { throw 'File content changed' }
    'RREXTRA ' + ([ordered]@{
        name = $flag; attributePreserved = $preserved; sameHash = $same
        directDenied = $direct; parentFiles = $preview.Files; changed = $result.Changed
        dll = $hash
    } | ConvertTo-Json -Compress)
}

# Some volumes produce no 8.3 alias for a new file. If Program Files has a short
# name, query just the protection decision in each direction. Do not list entries
# or run an engine operation on this folder.
Add-Type -TypeDefinition @'
using System.Runtime.InteropServices;
using System.Text;
public static class RomReduxShortNameCheck {
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true, SetLastError=true)]
    public static extern uint GetShortPathNameW(string input, StringBuilder output, uint size);
}
'@
$dir = [Environment]::GetFolderPath('ProgramFiles')
$sb = [Text.StringBuilder]::new(2048)
$n = [RomReduxShortNameCheck]::GetShortPathNameW($dir, $sb, 2048)
$alias = $sb.ToString()
if (!$n -or $n -ge 2048 -or $alias -eq $dir -or ![IO.Directory]::Exists($alias)) {
    'RREXTRA {"name":"alias-metadata","status":"SKIP"}'
    return
}
$ordinary = !$engine.IsProtected($dir) -and !$engine.IsProtected($alias)
$a = [RomRedux.Engine]::new([string[]]@($dir)).IsProtected($alias)
$b = [RomRedux.Engine]::new([string[]]@($alias)).IsProtected($dir)
if (!$ordinary -or !$a -or !$b) { throw 'Short-name comparison failed' }
'RREXTRA ' + ([ordered]@{
    name = 'alias-metadata'; metadataOnly = $true; unrestrictedBefore = $ordinary
    protectedForward = $a; protectedReverse = $b; dll = $hash
} | ConvertTo-Json -Compress)
