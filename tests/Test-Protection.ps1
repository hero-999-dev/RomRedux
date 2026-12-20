# Run the post-build exclusions suite on a fresh NTFS fixture. The caller retains the evidence.
param([Parameter(Mandatory)][string]$Driver, [Parameter(Mandatory)][string]$Dll)
$ErrorActionPreference = 'Stop'
$root = [IO.Directory]::CreateTempSubdirectory('rr-audit-').FullName
if ((Get-Volume -FilePath $root).FileSystem -ne 'NTFS') { throw 'NTFS required' }
$rootItem = Get-Item -LiteralPath $root
if ($rootItem.LinkType -or (Get-ChildItem -LiteralPath $root -Force)) { throw 'Use an empty test folder.' }
$exe = Get-Item -LiteralPath $Driver
$digest = (Get-FileHash -LiteralPath $Dll -Algorithm SHA256).Hash
if ((Get-FileHash -LiteralPath (Join-Path $exe.DirectoryName 'RomRedux.dll')).Hash -ne $digest) { throw 'Wrong test input' }
$env:RR_EXPECT_DLL = $digest.ToLowerInvariant()
$env:DOTNET_PROCESSOR_COUNT = '2'
$env:ROMREDUX_LANG = 'tr'
$env:ROMREDUX_DISABLE_UPDATE_CHECK = '1'
$token = [Guid]::NewGuid().ToString('N')
[IO.File]::WriteAllText((Join-Path $root '.rr-isolated'), $token)
foreach ($name in @('link-protected','redirected','report-only-fixtures','volume')) {
    New-Item -ItemType Directory -Path (Join-Path $root $name) | Out-Null
}
New-Item -ItemType Junction -Path (Join-Path $root 'junction') -Target (Join-Path $root 'link-protected') | Out-Null
New-Item -ItemType Junction -Path (Join-Path $root 'redirected\reports') -Target (Join-Path $root 'report-only-fixtures') | Out-Null
$volume = Join-Path $root 'volume'
[IO.File]::WriteAllText((Join-Path $volume '.mapped-id'), $token)
$drive = 90..68 | ForEach-Object { [string][char]$_ + ':' } | Where-Object { ($_ + '\') -notin [IO.DriveInfo]::GetDrives().Name } | Select-Object -First 1
if (!$drive) { throw 'A free local drive letter is required for the alias check.' }
subst.exe $drive $volume
if ($LASTEXITCODE) { throw 'Could not create an isolated drive alias.' }
$env:RR_AUDIT_ALIAS = $drive + '\'
try {
    & $exe.FullName $root
    if ($LASTEXITCODE) { throw 'One or more protection checks failed.' }
}
finally {
    if ([IO.File]::ReadAllText(($drive + '\.mapped-id')) -ne $token) { throw 'The test mapping changed.' }
    subst.exe $drive /D
    if ($LASTEXITCODE -or ($drive + '\') -in [IO.DriveInfo]::GetDrives().Name) { throw 'Check the test mapping.' }
}
