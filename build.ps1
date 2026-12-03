param(
    [ValidateSet("win-x64", "win-arm64")]
    [string]$Runtime = "win-x64",
    [switch]$FrameworkDependent
)

$ErrorActionPreference = "Stop"
$selfContained = if ($FrameworkDependent) { "false" } else { "true" }
$outDir = Join-Path $PSScriptRoot "dist\$Runtime"

Write-Host "Building ChristmasSnow ($Runtime, self-contained=$selfContained)..." -ForegroundColor Cyan

dotnet publish (Join-Path $PSScriptRoot "ChristmasSnow.csproj") `
    -c Release `
    -r $Runtime `
    --self-contained $selfContained `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $outDir

Write-Host "Done: $outDir\ChristmasSnow.exe" -ForegroundColor Green
