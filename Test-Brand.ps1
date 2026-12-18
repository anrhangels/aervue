$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
Add-Type -AssemblyName System.IO.Compression.FileSystem
$canonical=(Get-FileHash src\assets\aervue-mark.png -Algorithm SHA256).Hash
if((Get-FileHash docs\assets\mark.png -Algorithm SHA256).Hash -ne $canonical){throw 'Website asset differs from Client brand'}
foreach($relative in @('dist\Aervue.Host.exe','dist\Aervue.Client.exe','release\Aervue.Host.Setup.exe','release\Aervue.Client.Setup.exe','tools\setup\Aervue.Uninstall.exe')){
 $assembly=[Reflection.Assembly]::LoadFile((Resolve-Path $relative).Path)
 $stream=$assembly.GetManifestResourceStream('Aervue.Brand.png')
 if($null -eq $stream){throw "Brand asset missing: $relative"}
 $sha=[Security.Cryptography.SHA256]::Create()
 try{$actual=[BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','')}finally{$stream.Dispose();$sha.Dispose()}
 if($actual -ne $canonical){throw "Brand bytes differ: $relative"}
 Write-Host "PASS $relative"
}
Write-Host "All five EXEs and website use identical PNG SHA-256 $canonical"

