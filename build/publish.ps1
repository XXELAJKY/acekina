# Zostaví PatientFlow Čakáreň pre Windows x64 a inštalátor (Inno Setup 7).
#   pwsh build\publish.ps1 [-Version 0.1.0] [-NoInstaller]
param(
    [string]$Version = "0.1.0",
    [switch]$NoInstaller
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root "publish"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

$common = @("-c", "Release", "-r", "win-x64", "--self-contained", "true", "-p:Version=$Version", "-p:DebugType=none")

# služba: self-contained (na mini-PC netreba inštalovať .NET)
dotnet publish "$root\src\PatientFlow.Service" @common -o "$out\service"
# prehrávač: WinForms + WebView2
dotnet publish "$root\src\PatientFlow.Player" @common -o "$out\player"
# migračný nástroj: jeden súbor
dotnet publish "$root\src\PatientFlow.Migrate" @common -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "$out\migrate"

if ($NoInstaller) { return }

$iscc = @(
    "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 7\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 7 (ISCC.exe) sa nenašiel. Stiahnite ho z https://jrsoftware.org/isdl.php" }

& $iscc "/DAppVersion=$Version" "/DPublishDir=$out" "$root\installer\PatientFlow.iss"
if ($LASTEXITCODE -ne 0) { throw "ISCC skončil s chybou $LASTEXITCODE" }
Write-Host "Inštalátor: $root\installer\Output"
