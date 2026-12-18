# Derive every Windows icon and website mark from Aervue's canonical transparent PNG.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$assets=Join-Path $PSScriptRoot 'src\assets'
New-Item -ItemType Directory -Force $assets | Out-Null
$markPath=Join-Path $assets 'aervue-mark.png'
if(-not (Test-Path $markPath)){throw "Canonical brand PNG missing: $markPath"}
$canonical=[Drawing.Bitmap]::new($markPath)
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
Write-Host "Canonical PNG preserved, ICO generated: $markPath"

