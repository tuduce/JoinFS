# Draws the installer's wizard images from the app's own moth (JoinFS.UI/Styles/Moth.axaml) in the colours of the
# app's sidebar (JoinFS.UI/Styles/Tokens.axaml), at the sizes Inno Setup picks from for each DPI setting.
# Run it again when the moth or the colours change, and commit the PNGs: the build doesn't run it.
#
#   powershell -ExecutionPolicy Bypass -File JoinFS\Installer\images\make-images.ps1
#
# Windows PowerShell 5.1 (powershell.exe), not pwsh: it draws with WPF.

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$moth = [xml](Get-Content (Join-Path $here '..\..\..\JoinFS.UI\Styles\Moth.axaml') -Raw)
function Get-MothPath([string]$key) {
    $node = $moth.ResourceDictionary.StreamGeometry | Where-Object { $_.Key -eq $key }
    [System.Windows.Media.Geometry]::Parse($node.InnerText.Trim())
}
$body = Get-MothPath 'MothBodyGeometry'
$wings = Get-MothPath 'MothWingsGeometry'

function New-Brush([string]$hex) { [System.Windows.Media.SolidColorBrush]([System.Windows.Media.ColorConverter]::ConvertFromString($hex)) }
$sidebar = New-Brush '#11161D'      # SidebarBackgroundBrush
$sidebarText = New-Brush '#E2E5E8'  # SidebarTextBrush
$mothBody = New-Brush '#6A727D'     # SidebarMothBodyBrush
$accent = New-Brush '#0091CE'       # AccentBrush
$text2 = New-Brush '#44484D'        # Text2Brush, the moth in the main window's title bar

function Save-Png($visual, [int]$width, [int]$height, [string]$name) {
    $bitmap = New-Object System.Windows.Media.Imaging.RenderTargetBitmap($width, $height, 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = [System.IO.File]::Create((Join-Path $here $name))
    try { $encoder.Save($stream) } finally { $stream.Close() }
}

# the moth is drawn in a 64 x 64 box
function Add-Moth($dc, [double]$x, [double]$y, [double]$size, $bodyBrush, $wingsBrush) {
    $k = $size / 64
    $dc.PushTransform((New-Object System.Windows.Media.MatrixTransform($k, 0, 0, $k, $x, $y)))
    $dc.DrawGeometry($bodyBrush, $null, $body)
    $dc.DrawGeometry($wingsBrush, $null, $wings)
    $dc.Pop()
}

# The side image of the Welcome and Finished pages: the sidebar, the moth over the name, an accent line.
# Inno keeps the 202:386 ratio; one file per DPI step (100, 125, 150, 175, 200, 225, 250 %).
foreach ($size in '202x386', '269x515', '336x643', '403x772', '430x824', '498x953', '534x1022') {
    $w, $h = $size -split 'x' | ForEach-Object { [int]$_ }
    $u = $w / 202
    $visual = New-Object System.Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()
    $dc.DrawRectangle($sidebar, $null, (New-Object System.Windows.Rect(0, 0, $w, $h)))
    $mothSize = 120 * $u
    Add-Moth $dc (($w - $mothSize) / 2) (96 * $u) $mothSize $mothBody $sidebarText
    $typeface = New-Object System.Windows.Media.Typeface((New-Object System.Windows.Media.FontFamily('Segoe UI')), [System.Windows.FontStyles]::Normal, [System.Windows.FontWeights]::SemiBold, [System.Windows.FontStretches]::Normal)
    # PowerShell binds "," tighter than arithmetic: every computed argument goes through a variable
    $fontSize = 30 * $u
    $name = New-Object System.Windows.Media.FormattedText('JoinFS', [Globalization.CultureInfo]::InvariantCulture, [System.Windows.FlowDirection]::LeftToRight, $typeface, $fontSize, $sidebarText, 1.0)
    $nameX = ($w - $name.Width) / 2; $nameY = 228 * $u
    $dc.DrawText($name, (New-Object System.Windows.Point($nameX, $nameY)))
    $lineW = 40 * $u; $lineX = ($w - $lineW) / 2; $lineY = 276 * $u; $lineH = 3 * $u
    $dc.DrawRectangle($accent, $null, (New-Object System.Windows.Rect($lineX, $lineY, $lineW, $lineH)))
    $dc.Close()
    Save-Png $visual $w $h ("wizard-{0}.png" -f $w)
}

# The small image at the top right of the other pages, on the white header: the moth alone, as in the title bar.
foreach ($s in @(58, 77, 97, 116, 124, 143, 159)) {
    $visual = New-Object System.Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()
    Add-Moth $dc 0 0 $s $text2 $text2
    $dc.Close()
    Save-Png $visual $s $s ("small-{0}.png" -f $s)
}

Write-Host "Wrote the wizard images to $here"
