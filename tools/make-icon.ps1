# Generates BEdge.ico (multi-resolution) and BEdge.png (512x512) from the vector source Bedge_Icon.ai
# using the native Windows WinRT PDF renderer (since .ai is PDF-1.6-compatible).
param(
    [string]$SourceAi = (Join-Path $PSScriptRoot '..\src\BEdge\Assets\Bedge_Icon.ai'),
    [string]$OutDir   = (Join-Path $PSScriptRoot '..\src\BEdge\Assets')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Runtime.WindowsRuntime

$null = [Windows.Data.Pdf.PdfDocument, Windows.Data.Pdf, ContentType=WindowsRuntime]
$null = [Windows.Data.Pdf.PdfPageRenderOptions, Windows.Data.Pdf, ContentType=WindowsRuntime]
$null = [Windows.Storage.StorageFile, Windows.Storage, ContentType=WindowsRuntime]
$null = [Windows.Storage.Streams.InMemoryRandomAccessStream, Windows.Storage.Streams, ContentType=WindowsRuntime]
$null = [Windows.Storage.Streams.DataReader, Windows.Storage.Streams, ContentType=WindowsRuntime]
$null = [Windows.Graphics.Imaging.BitmapEncoder, Windows.Graphics.Imaging, ContentType=WindowsRuntime]
$null = [Windows.UI.Colors, Windows.UI, ContentType=WindowsRuntime]

$asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
})[0]
$asTaskAction = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction'
})[0]

function Await-Op($WinRtTask, $ResultType) {
    $t = $asTaskGeneric.MakeGenericMethod($ResultType).Invoke($null, @($WinRtTask))
    $t.Wait(-1) | Out-Null
    return $t.Result
}
function Await-Act($WinRtAction) {
    $t = $asTaskAction.Invoke($null, @($WinRtAction))
    $t.Wait(-1) | Out-Null
}

function Render-PagePng($page, [uint32]$size) {
    $opts = New-Object Windows.Data.Pdf.PdfPageRenderOptions
    $opts.DestinationWidth = $size
    $opts.DestinationHeight = [uint32]([Math]::Round($size * $page.Size.Height / $page.Size.Width))
    $opts.BackgroundColor = [Windows.UI.Colors]::Transparent
    $opts.BitmapEncoderId = [Windows.Graphics.Imaging.BitmapEncoder]::PngEncoderId
    $opts.IsIgnoringHighContrast = $true

    $mem = New-Object Windows.Storage.Streams.InMemoryRandomAccessStream
    try {
        Await-Act ($page.RenderToStreamAsync($mem, $opts))
        $len = [uint32]$mem.Size
        $reader = New-Object Windows.Storage.Streams.DataReader($mem.GetInputStreamAt(0))
        try {
            $null = Await-Op ($reader.LoadAsync($len)) ([uint32])
            $buf = New-Object byte[] $len
            $reader.ReadBytes($buf)
            return $buf
        } finally {
            $reader.Dispose()
        }
    } finally {
        $mem.Dispose()
    }
}

$fullSrc = [System.IO.Path]::GetFullPath($SourceAi)
if (-not (Test-Path $fullSrc)) { throw "Source vector file not found: $fullSrc" }
New-Item -ItemType Directory -Force $OutDir | Out-Null

$sf = Await-Op ([Windows.Storage.StorageFile]::GetFileFromPathAsync($fullSrc)) ([Windows.Storage.StorageFile])
$pdf = Await-Op ([Windows.Data.Pdf.PdfDocument]::LoadFromFileAsync($sf)) ([Windows.Data.Pdf.PdfDocument])
$page = $pdf.GetPage(0)

# Save 512x512 crisp transparent PNG for UI branding
$png512 = Render-PagePng $page 512
$pngPath = Join-Path $OutDir 'BEdge.png'
[System.IO.File]::WriteAllBytes($pngPath, $png512)

# Render multi-resolution ICO frames directly from vector
$sizes = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256
$pngs = New-Object 'System.Collections.Generic.List[byte[]]'
foreach ($s in $sizes) {
    $bytes = [byte[]](Render-PagePng $page ([uint32]$s))
    if ($bytes.Length -lt 100) { throw "Unexpectedly small PNG frame for size ${s}: $($bytes.Length) bytes" }
    $pngs.Add($bytes)
}

$icoPath = Join-Path $OutDir 'BEdge.ico'
$fs = [System.IO.File]::Create($icoPath)
$w = New-Object System.IO.BinaryWriter $fs
try {
    $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i]; $d = $pngs[$i]
        $dim = if ($s -ge 256) { 0 } else { [byte]$s }
        $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$d.Length); $w.Write([uint32]$offset)
        $offset += $d.Length
    }
    foreach ($d in $pngs) { $w.Write([byte[]]$d) }
    $w.Flush()
} finally {
    $w.Close()
}
Write-Host "Icon generated from $fullSrc -> $icoPath and $pngPath"
