param([switch]$SkipRuntime)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$framework=Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$csc=Join-Path $framework 'csc.exe'
if(-not (Test-Path $csc)){throw 'Windows .NET Framework 4.8 x64 is required.'}
New-Item -ItemType Directory -Force dist,dist\runtime,tools | Out-Null
$refs=@('/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.IO.Compression.FileSystem.dll','/r:Microsoft.VisualBasic.dll')
& $csc /nologo /target:winexe /platform:x64 /define:HOST /win32icon:src\app.ico /win32manifest:src\app.manifest /resource:src\assets\aervue-mark.png,Aervue.Brand.png /out:dist\Aervue.Host.exe @refs src\Launcher.cs
if($LASTEXITCODE){throw 'Host build failed'}
& $csc /nologo /target:winexe /platform:x64 /win32icon:src\app.ico /win32manifest:src\app.manifest /resource:src\assets\aervue-mark.png,Aervue.Brand.png /out:dist\Aervue.Client.exe @refs src\Launcher.cs
if($LASTEXITCODE){throw 'Client build failed'}
if(-not $SkipRuntime){
 $url='https://github.com/BtbN/FFmpeg-Builds/releases/download/autobuild-2026-12-18-12-47/ffmpeg-N-130238-gbd505dec27-win64-gpl.zip'
 $archive=Join-Path $PSScriptRoot 'tools\ffmpeg-pinned.zip'
 $hash='053C0FC56BB5184EC3B19A689DE628E89557B006759FE9CCF449F5E885CA7BC8'
 if(-not (Test-Path $archive) -or (Get-FileHash $archive).Hash -ne $hash){
  curl.exe --fail --location --retry 2 -o $archive $url
  if($LASTEXITCODE -ne 0){throw 'FFmpeg download failed'}
 }
 if((Get-FileHash $archive).Hash -ne $hash){throw 'FFmpeg SHA-256 mismatch'}
 $unpack=Join-Path $PSScriptRoot 'tools\pinned'
 if(-not (Test-Path $unpack)){New-Item -ItemType Directory $unpack|Out-Null; tar.exe -xf $archive -C $unpack;if($LASTEXITCODE -ne 0){throw 'Extraction failed'}}
 $ffmpeg=Get-ChildItem $unpack -Recurse -Filter ffmpeg.exe|Select-Object -First 1
 $ffplay=Get-ChildItem $unpack -Recurse -Filter ffplay.exe|Select-Object -First 1
 $license=Join-Path (Split-Path (Split-Path $ffmpeg.FullName)) 'LICENSE.txt'
 Copy-Item $ffmpeg.FullName,$ffplay.FullName dist\runtime -Force
 Copy-Item $license dist\runtime\FFmpeg-LICENSE.txt -Force
}
Copy-Item README.md,TEST_REPORT.md dist -Force
Write-Host 'Build complete: dist\Aervue.Host.exe and dist\Aervue.Client.exe'



