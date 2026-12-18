# Generate the single Aervue Client brand asset. All app and website marks use these exact PNG bytes.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$assets=Join-Path $PSScriptRoot 'src\assets'
New-Item -ItemType Directory -Force $assets | Out-Null
$markPath=Join-Path $assets 'aervue-mark.png'
$canonical=New-Object Drawing.Bitmap 512,512,([Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g=[Drawing.Graphics]::FromImage($canonical)
$g.Clear([Drawing.Color]::Transparent)
$g.SmoothingMode=[Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.ScaleTransform(5.12,5.12)
$tone=New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(210,201,187))
$g.FillPolygon($tone,[Drawing.Point[]]@([Drawing.Point]::new(8,30),[Drawing.Point]::new(25,13),[Drawing.Point]::new(65,13),[Drawing.Point]::new(54,26),[Drawing.Point]::new(30,26),[Drawing.Point]::new(21,35),[Drawing.Point]::new(21,60),[Drawing.Point]::new(8,73)))
$g.FillPolygon($tone,[Drawing.Point[]]@([Drawing.Point]::new(92,70),[Drawing.Point]::new(75,87),[Drawing.Point]::new(35,87),[Drawing.Point]::new(46,74),[Drawing.Point]::new(70,74),[Drawing.Point]::new(79,65),[Drawing.Point]::new(79,40),[Drawing.Point]::new(92,27)))
$g.FillPolygon($tone,[Drawing.Point[]]@([Drawing.Point]::new(40,35),[Drawing.Point]::new(66,50),[Drawing.Point]::new(40,65)))
$g.Dispose();$tone.Dispose()
$canonical.Save($markPath,[Drawing.Imaging.ImageFormat]::Png)
$target=Join-Path $PSScriptRoot 'src\app.ico'
$dimensions=16,24,32,48,64,128,256
$images=New-Object 'System.Collections.Generic.List[byte[]]'
foreach($dimension in $dimensions){
 $bmp=New-Object Drawing.Bitmap $dimension,$dimension,([Drawing.Imaging.PixelFormat]::Format32bppArgb)
 $g=[Drawing.Graphics]::FromImage($bmp)
 $g.Clear([Drawing.Color]::Transparent)
 $g.InterpolationMode=[Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
 $g.PixelOffsetMode=[Drawing.Drawing2D.PixelOffsetMode]::HighQuality
 $g.DrawImage($canonical,[Drawing.Rectangle]::new(0,0,$dimension,$dimension))
 $g.Dispose()
 $ms=New-Object IO.MemoryStream
 $bmp.Save($ms,[Drawing.Imaging.ImageFormat]::Png)
 $images.Add($ms.ToArray())
 $ms.Dispose();$bmp.Dispose()
}
$canonical.Dispose()
$stream=[IO.File]::Create($target)
$writer=New-Object IO.BinaryWriter $stream
try{
 $writer.Write([UInt16]0);$writer.Write([UInt16]1);$writer.Write([UInt16]$dimensions.Count)
 $offset=6+16*$dimensions.Count
 for($i=0;$i -lt $dimensions.Count;$i++){
  $size=$dimensions[$i];$byteSize=if($size -eq 256){[byte]0}else{[byte]$size}
  $writer.Write($byteSize);$writer.Write($byteSize);$writer.Write([byte]0);$writer.Write([byte]0)
  $writer.Write([UInt16]1);$writer.Write([UInt16]32);$writer.Write([UInt32]$images[$i].Length);$writer.Write([UInt32]$offset)
  $offset+=$images[$i].Length
 }
 foreach($bytes in $images){$writer.Write([byte[]]$bytes)}
}finally{$writer.Dispose();$stream.Dispose()}
Copy-Item $markPath (Join-Path $PSScriptRoot 'docs\assets\mark.png') -Force
Write-Host "Canonical PNG and ICO generated: $markPath"
