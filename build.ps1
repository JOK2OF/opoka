# Builds, tests and publishes OPOKA as a self-contained single-file x64 app in .\dist\OPOKA
param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
if (-not $SkipTests) { dotnet test tests/Opoka.Tests -c Release --nologo; if ($LASTEXITCODE) { throw "Tests failed" } }
# A fresh intermediate folder per run: some antivirus products keep a lock on the copied single-file host.
Get-ChildItem artifacts -Directory -Filter 'obj-*' -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
$obj = Join-Path $PSScriptRoot ("artifacts\obj-" + (Get-Date -Format 'yyyyMMddHHmmss') + "\")
dotnet publish src/Opoka.App -c Release -r win-x64 --self-contained true -p:IntermediateOutputPath=$obj `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
  -p:DebugType=none -o dist/OPOKA --nologo
if ($LASTEXITCODE) { throw "Publish failed" }
Copy-Item installer/*.ps1 dist/OPOKA/ -Force
Copy-Item README.md dist/OPOKA/ -Force -ErrorAction SilentlyContinue
Compress-Archive -Path dist/OPOKA/* -DestinationPath dist/OPOKA-1.0.0-win-x64.zip -Force
Get-ChildItem dist/OPOKA, dist/*.zip | Select-Object Name, @{n='MB';e={[math]::Round($_.Length/1MB,1)}}
