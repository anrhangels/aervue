$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
& .\Build.ps1 -SkipRuntime
$csc="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:exe /platform:x64 /main:ComboAudit /win32manifest:src\app.manifest /resource:src\assets\aervue-mark.png,Aervue.Brand.png /win32icon:src\app.ico /out:dist\ComboAudit.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.FileSystem.dll /r:Microsoft.VisualBasic.dll src\Launcher.cs tests\ComboAudit.cs
if($LASTEXITCODE){throw 'Combo audit build failed'}
$env:AERVUE_SETTINGS_DIR=Join-Path $PSScriptRoot 'tests\combo-settings'
try{$process=Start-Process .\dist\ComboAudit.exe -PassThru -Wait;Get-Content tests\combo-audit.log;if($process.ExitCode -ne 0){throw "Combo audit failed ($($process.ExitCode))"}}finally{
 Remove-Item -LiteralPath (Join-Path $PSScriptRoot 'dist\ComboAudit.exe') -ErrorAction SilentlyContinue
 Remove-Item Env:AERVUE_SETTINGS_DIR -ErrorAction SilentlyContinue
}

