#Requires -Version 7.0
using namespace System.Drawing
using namespace System.Drawing.Drawing2D
using namespace System.Drawing.Imaging
using namespace System.IO

param(
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$Output,
    [ValidateRange(0, 1000000)][int]$InsetPixels = 0
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$sourcePath = (Resolve-Path -LiteralPath $Source).ProviderPath
$targetPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if ($sourcePath -eq $targetPath) { throw 'Use a different path for the ICO output.' }
$sizes = 16,20,24,28,32,36,40,44,48,56,60,64,72,80,96,128,256

function Write-IconDib([BinaryWriter]$Writer, [Bitmap]$Bitmap) {
    $n = $Bitmap.Width
    $stride = 4 * $n
    $maskStride = 4 * (($n + 31) -shr 5)
    $mask = [byte[]]::new($maskStride * $n)
    $row = [byte[]]::new($stride)
    # BITMAPINFOHEADER height includes the 1-bit AND mask.
    $Writer.Write(40)
    $Writer.Write($n)
    $Writer.Write($n * 2)
    $Writer.Write([uint16]1)
    $Writer.Write([uint16]32)
    $Writer.Write(0)
    $Writer.Write($stride * $n)
    1..4 | ForEach-Object { $Writer.Write(0) }

    # Ask GDI+ for straight-alpha BGRA. ICO rows and mask rows are bottom-up.
    $bits = $Bitmap.LockBits([Rectangle]::new(0,0,$n,$n), [ImageLockMode]::ReadOnly, [PixelFormat]::Format32bppArgb)
    try {
        for ($y = 0; $y -lt $n; ++$y) {
            $src = [IntPtr]::Add($bits.Scan0, ($n - 1 - $y) * $bits.Stride)
            [Runtime.InteropServices.Marshal]::Copy($src, $row, 0, $stride)
            $Writer.Write($row)
            for ($x = 0; $x -lt $n; ++$x) {
                if (!$row[4 * $x + 3]) {
                    $index = $y * $maskStride + ($x -shr 3)
                    $mask[$index] = $mask[$index] -bor (128 -shr ($x -band 7))
                }
            }
        }
    } finally { $Bitmap.UnlockBits($bits) }
    $Writer.Write($mask)
}

$inputImage = [Bitmap]::new($sourcePath)
try {
    $edge = $inputImage.Width - 2 * $InsetPixels
    if ($inputImage.Width -ne $inputImage.Height -or $edge -le 0) { throw 'Expected a square image with a positive cropped size.' }
    $square = [Bitmap]::new($edge, $edge, [PixelFormat]::Format32bppPArgb)
    $g = [Graphics]::FromImage($square)
    try {
        $g.CompositingMode = [CompositingMode]::SourceCopy
        $g.DrawImageUnscaled($inputImage, -$InsetPixels, -$InsetPixels)
    } finally { $g.Dispose() }
} finally { $inputImage.Dispose() }

$attrs = [ImageAttributes]::new()
$stream = [MemoryStream]::new()
$writer = [BinaryWriter]::new($stream)
try {
    $attrs.SetWrapMode([WrapMode]::TileFlipXY)
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $writer.Write([byte[]]::new(16 * $sizes.Count))
    for ($i = 0; $i -lt $sizes.Count; ++$i) {
        $n = $sizes[$i]
        $start = $stream.Position
        $frame = [Bitmap]::new($n, $n, [PixelFormat]::Format32bppPArgb)
        try {
            $g = [Graphics]::FromImage($frame)
            try {
                $g.CompositingMode = [CompositingMode]::SourceCopy
                $g.InterpolationMode = [InterpolationMode]::HighQualityBicubic
                $g.PixelOffsetMode = [PixelOffsetMode]::Half
                $g.DrawImage($square, [Rectangle]::new(0,0,$n,$n), 0, 0, $edge, $edge, [GraphicsUnit]::Pixel, $attrs)
            } finally { $g.Dispose() }
            if ($n -le 64) { Write-IconDib $writer $frame }
            else {
                # The PNG encoder expects its own stream starting at byte zero.
                $png = [MemoryStream]::new()
                try {
                    $frame.Save($png, [ImageFormat]::Png)
                    $writer.Write($png.ToArray())
                } finally { $png.Dispose() }
            }
        } finally { $frame.Dispose() }
        $end = $stream.Position
        $stream.Position = 6 + 16 * $i
        $writer.Write([byte]($n -band 255))
        $writer.Write([byte]($n -band 255))
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]($end - $start))
        $writer.Write([uint32]$start)
        $stream.Position = $end
    }
    [void][Directory]::CreateDirectory([Path]::GetDirectoryName($targetPath))
    [File]::WriteAllBytes($targetPath, $stream.ToArray())
    Write-Output $targetPath
} finally {
    $writer.Dispose()
    $attrs.Dispose()
    $square.Dispose()
}
