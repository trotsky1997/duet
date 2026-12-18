[CmdletBinding()]
param(
    [string]$Dotnet = 'dotnet',
    [string]$BuildDirectory = (Join-Path ([System.IO.Path]::GetTempPath()) 'Duet-build')
)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'src\Duet.csproj'
$files = Join-Path $BuildDirectory 'publish'
& $Dotnet publish $project -r win-x64 -c Release --self-contained true --artifacts-path (Join-Path $BuildDirectory 'artifacts') -o $files -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'Duet publish failed.' }
$binary = Join-Path $files 'Duet.exe'
Copy-Item -LiteralPath $binary -Destination (Join-Path $PSScriptRoot 'Duet.exe') -Force
Get-FileHash -LiteralPath $binary -Algorithm SHA256 | Select-Object Algorithm,Hash
