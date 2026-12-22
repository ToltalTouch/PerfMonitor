$ErrorActionPreference = "Stop"

$outDir = Join-Path $PSScriptRoot "dist\PerfMonitor-Portable-win-x64"
$zipPath = Join-Path $PSScriptRoot "dist\PerfMonitor-Portable-win-x64.zip"

Write-Host "Publicando PerfMonitor Portable (win-x64, self-contained single-file)..." -ForegroundColor Cyan
if (Test-Path $outDir) { Remove-Item -Recurse -Force $outDir }
if (Test-Path $zipPath) { Remove-Item -Force $zipPath }

dotnet publish "$PSScriptRoot\PerfMonitor.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $outDir

if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# Marker file so PerfMonitor stores settings.json locally next to PerfMonitor.exe
Set-Content -Path (Join-Path $outDir "portable.flag") -Value "PerfMonitor Portable Mode - settings.json is stored in this folder."

Compress-Archive -Path "$outDir\*" -DestinationPath $zipPath -Force

Write-Host ""
Write-Host "Versão Portable pronta!" -ForegroundColor Green
Write-Host "  Pasta: $outDir"
Write-Host "  ZIP:   $zipPath"
