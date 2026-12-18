# Generate Aervue's multi-resolution Windows icon from original geometry.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$target=Join-Path $PSScriptRoot 'src\app.ico'
$dimensions=16,24,32,48,64,128,256
$images=New-Object 'System.Collections.Generic.List[byte[]]'
foreach($dimension in $dimensions){
 $bmp=New-Object Drawing.Bitmap $dimension,$dimension,([Drawing.Imaging.PixelFormat]::Format32bppArgb)
 $g=[Drawing.Graphics]::FromImage($bmp)
 $g.Clear([Drawing.Color]::Transparent)
 $g.SmoothingMode=[Drawing.Drawing2D.SmoothingMode]::AntiAlias
 $g.ScaleTransform($dimension/100.0,$dimension/100.0)
 $dark=New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(19,19,19))
 $tone=New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(210,201,187))
 $path=New-Object Drawing.Drawing2D.GraphicsPath
 $path.AddArc(2,2,24,24,180,90);$path.AddArc(74,2,24,24,270,90);$path.AddArc(74,74,24,24,0,90);$path.AddArc(2,74,24,24,90,90);$path.CloseFigure()
 $g.FillPath($dark,$path)
 $g.FillPolygon($tone,[Drawing.Point[]]@([Drawing.Point]::new(8,30),[Drawing.Point]::new(25,13),[Drawing.Point]::new(65,13),[Drawing.Point]::new(54,26),[Drawing.Point]::new(30,26),[Drawing.Point]::new(21,35),[Drawing.Point]::new(21,60),[Drawing.Point]::new(8,73)))
 $g.FillPolygon($tone,[Drawing.Point[]]@([Drawing.Point]::new(92,70),[Drawing.Point]::new(75,87),[Drawing.Point]::new(35,87),[Drawing.Point]::new(46,74),[Drawing.Point]::new(70,74),[Drawing.Point]::new(79,65),[Drawing.Point]::new(79,40),[Drawing.Point]::new(92,27)))
 $g.FillPolygon($tone,[Drawing.Point[]]@([Drawing.Point]::new(40,35),[Drawing.Point]::new(66,50),[Drawing.Point]::new(40,65)))
 $ms=New-Object IO.MemoryStream
 $bmp.Save($ms,[Drawing.Imaging.ImageFormat]::Png)
 $images.Add($ms.ToArray())
 $ms.Dispose();$path.Dispose();$dark.Dispose();$tone.Dispose();$g.Dispose();$bmp.Dispose()
}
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
Write-Host "Created $target"

