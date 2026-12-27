[CmdletBinding()]
param([string]$Configuration='Release')
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
Push-Location -LiteralPath $root
try {
 $dotnet=Get-Command dotnet -ErrorAction Stop
 & $dotnet.Source build src\FlashfireRGB.csproj -c $Configuration
 if($LASTEXITCODE){throw "Build failed ($LASTEXITCODE)"}
 & $dotnet.Source run --project tests\ProtocolTests.csproj -c $Configuration
 if($LASTEXITCODE){throw "Tests failed ($LASTEXITCODE)"}
 & $dotnet.Source publish src\FlashfireRGB.csproj -c $Configuration --self-contained false -o app
 if($LASTEXITCODE){throw "Framework-dependent publish failed ($LASTEXITCODE)"}
 & $dotnet.Source publish src\FlashfireRGB.csproj -c $Configuration -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o standalone
 if($LASTEXITCODE){throw "Self-contained publish failed ($LASTEXITCODE)"}
 Write-Host 'Build, tests and both Windows client publishes passed.'
} finally {Pop-Location}
