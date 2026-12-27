[CmdletBinding()]
param(
 [Parameter(Mandatory)][string]$OpenRgbZip,
 [Parameter(Mandatory)][string]$OpenRgbSourceZip,
 [Parameter(Mandatory)][string]$OutputZip
)
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
if((Get-FileHash -Algorithm SHA256 -LiteralPath $OpenRgbZip).Hash -ne '63291726C6FC84EB479EF2EE752E97E1187F6CE9C49FD27EEE40DED588A8172A'){throw 'Use the original verified OpenRGB 1.1 Windows x64 binary ZIP.'}
if((Get-FileHash -Algorithm SHA256 -LiteralPath $OpenRgbSourceZip).Hash -ne '41787425923B7E1E9F314BC4F09B7E0C31DA5DB94C10858F37AE7366C31655D2'){throw 'Use the matching verified OpenRGB 1.1 source ZIP.'}
if(!(Test-Path -LiteralPath "$root\standalone\FlashfireRGB.exe")){throw 'Run Build-Windows.ps1 first.'}
if(Test-Path -LiteralPath $OutputZip){throw 'Output ZIP already exists; use a new name.'}
$stage=Join-Path $root ("dist\FlashfireRGB-"+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path "$stage\backend","$stage\config","$stage\licenses" | Out-Null
Copy-Item -LiteralPath "$root\standalone\FlashfireRGB.exe","$root\README.md" -Destination $stage
Copy-Item -LiteralPath "$root\config\backend-manifest.json","$root\config\tested-detectors.json" -Destination "$stage\config"
Expand-Archive -LiteralPath $OpenRgbZip -DestinationPath "$stage\backend"
Copy-Item -LiteralPath $OpenRgbSourceZip -Destination "$stage\licenses\OpenRGB-release_1.1-source.zip"
Add-Type -AssemblyName System.IO.Compression.FileSystem
$source=[IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $OpenRgbSourceZip))
try {
 $entry=@($source.Entries|Where-Object {$_.FullName -eq 'openrgb/LICENSE'})
 if($entry.Count-ne 1){throw 'Missing OpenRGB license.'}
 [IO.Compression.ZipFileExtensions]::ExtractToFile($entry[0],"$stage\licenses\OpenRGB-LICENSE.txt")
}finally{$source.Dispose()}
$manifest=Get-Content -LiteralPath "$stage\config\backend-manifest.json" -Raw|ConvertFrom-Json -AsHashtable
foreach($k in $manifest.files.Keys){
 $path=Join-Path "$stage\backend\OpenRGB Windows 64-bit" $k
 if((Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash -ne $manifest.files[$k]){throw "Packaged backend differs: $k"}
}
$actual=@(Get-ChildItem "$stage\backend" -Recurse -File)
if($actual.Count-ne $manifest.files.Count){throw 'Unexpected binary files in backend archive.'}
[IO.Compression.ZipFile]::CreateFromDirectory($stage,[IO.Path]::GetFullPath($OutputZip),[IO.Compression.CompressionLevel]::Optimal,$false)
Write-Host "Package ready: $OutputZip"
Write-Host "SHA256: $((Get-FileHash -Algorithm SHA256 -LiteralPath $OutputZip).Hash)"
Write-Host "Staged package retained: $stage"
