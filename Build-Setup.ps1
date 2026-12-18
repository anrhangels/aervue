param([switch]$SkipApplicationBuild,[switch]$Offline)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
if(-not $SkipApplicationBuild){if($Offline){& .\Build.ps1}else{& .\Build.ps1 -SkipRuntime}}
New-Item -ItemType Directory -Force tools\setup,release | Out-Null
$csc="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$refs=@('/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll','/r:Microsoft.VisualBasic.dll','/r:Microsoft.CSharp.dll')
& $csc /nologo /target:winexe /platform:x64 /define:UNINSTALL /main:Aervue.UninstallProgram /win32icon:src\app.ico /win32manifest:src\app.manifest /resource:src\assets\aervue-mark.png,Aervue.Brand.png /out:tools\setup\Aervue.Uninstall.exe @refs src\Launcher.cs src\Installer.cs
if($LASTEXITCODE){throw 'Uninstaller build failed'}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$payload=Join-Path $PSScriptRoot $(if($Offline){'tools\setup\payload-offline.zip'}else{'tools\setup\payload-online.zip'})
if(Test-Path $payload){[IO.File]::Delete($payload)}
$zip=[IO.Compression.ZipFile]::Open($payload,[IO.Compression.ZipArchiveMode]::Create)
try{
 $files=@('Aervue.Host.exe','Aervue.Client.exe','README.md','TEST_REPORT.md');if($Offline){$files+=@('runtime/ffmpeg.exe','runtime/ffplay.exe','runtime/FFmpeg-LICENSE.txt')}
 foreach($file in $files){
  $source=Join-Path (Join-Path $PSScriptRoot 'dist') $file
  [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$source,$file,[IO.Compression.CompressionLevel]::Fastest)
 }
 [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,(Join-Path $PSScriptRoot 'tools\setup\Aervue.Uninstall.exe'),'Aervue.Uninstall.exe',[IO.Compression.CompressionLevel]::Fastest)
}finally{$zip.Dispose()}
foreach($role in @('Host','Client')){
 $name=if($Offline){"release\Aervue.$role.Offline.Setup.exe"}else{"release\Aervue.$role.Setup.exe"}
 & $csc /nologo /target:winexe /platform:x64 /define:SETUP /main:Aervue.SetupProgram /win32icon:src\app.ico /win32manifest:src\app.manifest /resource:src\assets\aervue-mark.png,Aervue.Brand.png "/resource:$payload,Aervue.Payload.zip" "/out:$name" @refs src\Launcher.cs src\Installer.cs
 if($LASTEXITCODE){throw "Setup build failed for $role"}
}
Write-Host 'Host and Client installers built in release/.'



