# Draws the app's symbol, a pixel cube, and writes it as src\RomRedux.ico (16, 32, 48, 64, 256).
# The cube is one 16x16 drawing, enlarged without smoothing so the pixels stay square.
#   pwsh -File tools\Make-Icon.ps1 [-Preview some.png]
param([string]$Preview)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

# O outline, T top face, L left face, R right face, . transparent
$rows = @(
    '......OOOO......'
    '....OOTTTTOO....'
    '..OOTTTTTTTTOO..'
    'OOTTTTTTTTTTTTOO'
    'OLOOTTTTTTTTOORO'
    'OLLLOOTTTTOORRRO'
    'OLLLLLOOOORRRRRO'
    'OLLLLLLOORRRRRRO'
    'OLLLLLLOORRRRRRO'
    'OLLLLLLOORRRRRRO'
    'OLLLLLLOORRRRRRO'
    'OLLLLLLOORRRRRRO'
    'OOLLLLLOORRRRROO'
    '..OOLLLOORRROO..'
    '....OOLOOROO....'
    '......OOOO......'
)
$palette = @{
    'O' = 0x16, 0x32, 0x4F
    'T' = 0x7C, 0xC4, 0xFF
    'L' = 0x2F, 0x7D, 0xE1
    'R' = 0x1B, 0x56, 0xA8
}

function Get-Bgra([int]$n) {
    $scale = $n / 16
    $bytes = [byte[]]::new($n * $n * 4)
    for ($y = 0; $y -lt $n; $y++) {
        $row = $rows[[int][math]::Floor($y / $scale)]
        for ($x = 0; $x -lt $n; $x++) {
            $c = [string]$row[[int][math]::Floor($x / $scale)]
            if ($c -eq '.') { continue }
            $rgb = $palette[$c]
            $i = ($y * $n + $x) * 4
            $bytes[$i] = $rgb[2]; $bytes[$i + 1] = $rgb[1]; $bytes[$i + 2] = $rgb[0]; $bytes[$i + 3] = 255
        }
    }
    , $bytes
}

function Get-Png([int]$n) {
    $px = Get-Bgra $n
    $bitmap = [Drawing.Bitmap]::new($n, $n, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $data = $bitmap.LockBits([Drawing.Rectangle]::new(0, 0, $n, $n), 'WriteOnly', $bitmap.PixelFormat)
    [Runtime.InteropServices.Marshal]::Copy($px, 0, $data.Scan0, $px.Length)
    $bitmap.UnlockBits($data)
    $stream = [IO.MemoryStream]::new()
    $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
    , $stream.ToArray()
}

# The small sizes go in as plain bitmaps, which every reader of .ico understands.
function Get-Dib([int]$n) {
    $px = Get-Bgra $n
    $stream = [IO.MemoryStream]::new()
    $w = [IO.BinaryWriter]::new($stream)
    $w.Write([int]40); $w.Write([int]$n); $w.Write([int]($n * 2)); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([int]0); $w.Write([int]($n * $n * 4)); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0)
    for ($y = $n - 1; $y -ge 0; $y--) { $w.Write($px, $y * $n * 4, $n * 4) }
    $w.Write([byte[]]::new([int]([math]::Floor(($n + 31) / 32) * 4 * $n)))
    $w.Flush()
    , $stream.ToArray()
}

$sizes = 16, 32, 48, 64, 256
$images = foreach ($n in $sizes) { if ($n -ge 256) { , (Get-Png $n) } else { , (Get-Dib $n) } }

$target = Join-Path (Split-Path $PSScriptRoot -Parent) 'src\RomRedux.ico'
$file = [IO.File]::Create($target)
$w = [IO.BinaryWriter]::new($file)
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $n = $sizes[$i]
    $w.Write([byte]($n -band 255)); $w.Write([byte]($n -band 255)); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($image in $images) { $w.Write([byte[]]$image) }
$w.Flush(); $file.Dispose()
"Wrote $target ($((Get-Item $target).Length) bytes)"

if ($Preview) {
    [IO.File]::WriteAllBytes($Preview, (Get-Png 256))
    "Preview $Preview"
}
