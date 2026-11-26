<#
.SYNOPSIS
  Gera o ícone do projeto (desenho original, vetorial via GDI+) em todos os tamanhos:
    assets\icon.png                                   256 px (README)
    src\SqlTextComplete.Setup\app.ico                 16..256 px (instalador / Programas e Recursos)
    src\SqlTextComplete.Ssms\Resources\icon.png       128 px (ícone da extensão no SSMS)
    src\SqlTextComplete.Ssms\Resources\preview.png    200 px (imagem de visualização da extensão)
  Uso (Windows PowerShell 5.1 ou PowerShell 7 no Windows):  .\tools\icon\Build-Icon.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')

function New-RoundedRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function Color([string]$hex, [int]$a = 255) {
    $c = [System.Drawing.ColorTranslator]::FromHtml($hex)
    return [System.Drawing.Color]::FromArgb($a, $c.R, $c.G, $c.B)
}

# Desenha o ícone num quadrado de $size px. Coordenadas pensadas em 256 e escaladas.
function Draw-Icon([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 256.0
    $g.ScaleTransform($s, $s)
    $small = $size -le 24

    # fundo: quadrado arredondado azul com degradê
    $bg = New-RoundedRect 4 4 248 248 52
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush((New-Object System.Drawing.PointF(0, 0)), (New-Object System.Drawing.PointF(0, 256)), (Color '#2F6FD6'), (Color '#123A7A'))
    $g.FillPath($grad, $bg)

    # cilindro de banco de dados (branco)
    $cx = 104; $rx = 54; $ry = 17; $top = 58; $bottom = 182
    if ($small) { $cx = 100; $rx = 62; $ry = 20; $top = 50; $bottom = 196 }
    $white = New-Object System.Drawing.SolidBrush((Color '#FFFFFF'))
    $body = New-Object System.Drawing.Drawing2D.GraphicsPath
    $body.AddArc($cx - $rx, $bottom - $ry, 2 * $rx, 2 * $ry, 0, 180)
    $body.AddLine($cx - $rx, $bottom, $cx - $rx, $top)
    $body.AddArc($cx - $rx, $top - $ry, 2 * $rx, 2 * $ry, 180, -180)
    $body.CloseFigure()
    $g.FillPath($white, $body)
    $g.FillEllipse((New-Object System.Drawing.SolidBrush((Color '#DCE6F5'))), $cx - $rx, $top - $ry, 2 * $rx, 2 * $ry)
    if (-not $small) {
        $band = New-Object System.Drawing.Pen((Color '#B7C8E3'), 6)
        foreach ($y in 100, 141) { $g.DrawArc($band, $cx - $rx, $y - $ry, 2 * $rx, 2 * $ry, 0, 180) }
    }

    # lista de sugestões (completação), sobreposta no canto inferior direito
    $amber = Color '#F59E0B'
    if ($small) {
        $card = New-RoundedRect 128 124 116 112 22
        $g.FillPath((New-Object System.Drawing.SolidBrush($amber)), $card)
        $g.FillRectangle($white, 150, 160, 72, 22)
    } else {
        $shadow = New-RoundedRect 136 128 106 96 16
        $g.FillPath((New-Object System.Drawing.SolidBrush((Color '#0B2552' 90))), $shadow)
        $card = New-RoundedRect 128 120 106 96 16
        $g.FillPath($white, $card)
        $g.DrawPath((New-Object System.Drawing.Pen($amber, 7)), $card)
        $g.FillPath((New-Object System.Drawing.SolidBrush($amber)), (New-RoundedRect 142 136 78 18 6))
        $gray = New-Object System.Drawing.SolidBrush((Color '#9FB2D0'))
        $g.FillPath($gray, (New-RoundedRect 142 164 60 12 5))
        $g.FillPath($gray, (New-RoundedRect 142 186 70 12 5))
    }

    $g.Dispose()
    return $bmp
}

function Save-Png([System.Drawing.Bitmap]$bmp, [string]$path) {
    New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
}

# ICO com entradas BMP (32 bpp com alfa) até 128 px e PNG em 256 px: compatível com o compilador e o Explorer
function Save-Ico([int[]]$sizes, [string]$path) {
    $images = @()
    foreach ($sz in $sizes) {
        $bmp = Draw-Icon $sz
        if ($sz -ge 256) {
            $ms = New-Object System.IO.MemoryStream
            $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
            $images += , @($sz, $ms.ToArray())
        } else {
            $rect = New-Object System.Drawing.Rectangle(0, 0, $sz, $sz)
            $data = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
            $stride = $data.Stride
            $pixels = New-Object byte[] ($stride * $sz)
            [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pixels, 0, $pixels.Length)
            $bmp.UnlockBits($data)
            $ms = New-Object System.IO.MemoryStream
            $w = New-Object System.IO.BinaryWriter($ms)
            # BITMAPINFOHEADER (altura dobrada: imagem + máscara AND)
            $w.Write([int]40); $w.Write([int]$sz); $w.Write([int]($sz * 2)); $w.Write([int16]1); $w.Write([int16]32)
            $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0)
            for ($y = $sz - 1; $y -ge 0; $y--) { $w.Write($pixels, $y * $stride, $sz * 4) }   # de baixo para cima, BGRA
            $maskRow = [int]([Math]::Ceiling($sz / 32.0) * 4)
            $w.Write((New-Object byte[] ($maskRow * $sz)))                                     # máscara vazia (o alfa manda)
            $w.Flush()
            $images += , @($sz, $ms.ToArray())
        }
        $bmp.Dispose()
    }
    New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
    $fs = [System.IO.File]::Create($path)
    $bw = New-Object System.IO.BinaryWriter($fs)
    $bw.Write([int16]0); $bw.Write([int16]1); $bw.Write([int16]$images.Count)
    $offset = 6 + 16 * $images.Count
    foreach ($img in $images) {
        $sz = $img[0]; $bytes = $img[1]
        $dim = if ($sz -ge 256) { 0 } else { $sz }
        $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([int16]1); $bw.Write([int16]32); $bw.Write([int]$bytes.Length); $bw.Write([int]$offset)
        $offset += $bytes.Length
    }
    foreach ($img in $images) { $bw.Write([byte[]]$img[1]) }
    $bw.Dispose()
}

Save-Png (Draw-Icon 256) (Join-Path $root 'assets\icon.png')
Save-Png (Draw-Icon 128) (Join-Path $root 'src\SqlTextComplete.Ssms\Resources\icon.png')

# imagem de visualização: o ícone centralizado num fundo claro 200x200
$preview = New-Object System.Drawing.Bitmap(200, 200)
$pg = [System.Drawing.Graphics]::FromImage($preview)
$pg.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$pg.Clear((Color '#F3F6FB'))
$ic = Draw-Icon 160
$pg.DrawImage($ic, 20, 20, 160, 160)
$pg.Dispose(); $ic.Dispose()
Save-Png $preview (Join-Path $root 'src\SqlTextComplete.Ssms\Resources\preview.png')

Save-Ico @(16, 24, 32, 48, 64, 128, 256) (Join-Path $root 'src\SqlTextComplete.Setup\app.ico')

Write-Host 'Ícones gerados:'
Get-Item (Join-Path $root 'assets\icon.png'), (Join-Path $root 'src\SqlTextComplete.Setup\app.ico'),
         (Join-Path $root 'src\SqlTextComplete.Ssms\Resources\icon.png'), (Join-Path $root 'src\SqlTextComplete.Ssms\Resources\preview.png') |
    ForEach-Object { '  {0}  ({1:N0} bytes)' -f $_.FullName.Replace("$root\", ''), $_.Length }
