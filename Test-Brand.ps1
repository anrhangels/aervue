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
 if($relative.EndsWith(".Setup.exe")){
  $payload=$assembly.GetManifestResourceStream("Aervue.Payload.zip")
  $zip=[IO.Compression.ZipArchive]::new($payload,[IO.Compression.ZipArchiveMode]::Read)
  try{
   foreach($name in @("Aervue.Host.exe","Aervue.Client.exe","Aervue.Uninstall.exe")){
    $entry=$zip.GetEntry($name);if($null -eq $entry){throw "$name missing in $relative"}
    $entryStream=$entry.Open();$entrySHA=[Security.Cryptography.SHA256]::Create()
    try{$embedded=[BitConverter]::ToString($entrySHA.ComputeHash($entryStream)).Replace("-","")}finally{$entrySHA.Dispose();$entryStream.Dispose()}
    $source=if($name -eq "Aervue.Uninstall.exe"){"tools\setup\$name"}else{"dist\$name"}
    if($embedded -ne (Get-FileHash $source -Algorithm SHA256).Hash){throw "Installer payload differs: $relative / $name"}
   }
  }finally{$zip.Dispose();$payload.Dispose()}
 }
 Write-Host "PASS $relative"
}
Write-Host "All five EXEs and website use identical PNG SHA-256 $canonical"



