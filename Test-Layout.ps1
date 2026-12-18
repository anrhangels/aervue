$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
& .\Build.ps1 -SkipRuntime
$csc="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:exe /platform:x64 /main:LayoutAudit /win32manifest:src\app.manifest /resource:src\assets\aervue-mark.png,Aervue.Brand.png /win32icon:src\app.ico /out:dist\LayoutAudit.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.FileSystem.dll /r:Microsoft.VisualBasic.dll src\Launcher.cs tests\LayoutAudit.cs
if($LASTEXITCODE){throw 'Layout audit build failed'}
$env:AERVUE_SETTINGS_DIR=Join-Path $PSScriptRoot 'tests\layout-settings'
try{
 & .\dist\LayoutAudit.exe
 if($LASTEXITCODE){throw 'Layout audit failed'}
}finally{
 Remove-Item -LiteralPath (Join-Path $PSScriptRoot 'dist\LayoutAudit.exe') -ErrorAction SilentlyContinue
 Remove-Item Env:AERVUE_SETTINGS_DIR -ErrorAction SilentlyContinue
}

