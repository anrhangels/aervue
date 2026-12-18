param([switch]$All)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
& .\Build.ps1 -SkipRuntime
$csc="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /out:tests\Pattern.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll tests\Pattern.cs
if($LASTEXITCODE){throw 'Pattern build failed'}
& $csc /nologo /target:exe /platform:x64 /main:Integration /win32manifest:src\app.manifest /resource:src\assets\aervue-mark.png,Aervue.Brand.png /out:dist\Integration.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.FileSystem.dll /r:Microsoft.VisualBasic.dll src\Launcher.cs tests\Integration.cs
if($LASTEXITCODE){throw 'Integration test build failed'}
$env:AERVUE_SETTINGS_DIR=Join-Path $PSScriptRoot 'tests\settings'
try {
 $presets=@(@('720p','30','vulkan'),@('1080p','60','vulkan'),@('1440p','120','sdl'))
 if(-not $All){$presets=@(,@('720p','30','vulkan'))}
 foreach($preset in $presets){
  $env:AERVUE_MEDIA_LOG_DIR=Join-Path $PSScriptRoot ("tests\media-"+$preset[0])
  if($preset[2] -eq 'sdl'){& .\dist\Integration.exe $preset[0] $preset[1] sdl}else{& .\dist\Integration.exe $preset[0] $preset[1]}
  $log="tests\integration-$($preset[0])-$($preset[1]).log"
  Get-Content $log
  if(-not (Select-String -Path $log -Pattern '^\d\d:\d\d:\d\d PASS$')){throw "Integration test failed: $log"}
 }
} finally {
 Remove-Item -LiteralPath (Join-Path $PSScriptRoot 'dist\Integration.exe') -ErrorAction SilentlyContinue
 Remove-Item Env:AERVUE_SETTINGS_DIR,Env:AERVUE_MEDIA_LOG_DIR -ErrorAction SilentlyContinue
}


