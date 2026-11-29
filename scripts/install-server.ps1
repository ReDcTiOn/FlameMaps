# Installs or updates RustDedicated through SteamCMD, then (re)installs Oxide on top.
# Run after every Rust update: SteamCMD "validate" restores the original game DLLs and removes Oxide.
param(
    [string]$Root = "C:\RustMapGen",
    [switch]$SkipServer
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
$steamDir = Join-Path $Root "steamcmd"
$serverDir = Join-Path $Root "server"
New-Item -ItemType Directory -Force $steamDir, $serverDir | Out-Null

$steamExe = Join-Path $steamDir "steamcmd.exe"
if (-not (Test-Path $steamExe)) {
    Write-Host "Downloading SteamCMD..."
    $zip = Join-Path $steamDir "steamcmd.zip"
    Invoke-WebRequest "https://steamcdn-a.akamaihd.net/client/installer/steamcmd.zip" -OutFile $zip
    Expand-Archive $zip -DestinationPath $steamDir -Force
}

if (-not $SkipServer) {
    Write-Host "Installing / updating RustDedicated (app 258550)..."
    & $steamExe +force_install_dir $serverDir +login anonymous +app_update 258550 validate +quit
}

Write-Host "Installing Oxide..."
$oxideZip = Join-Path $Root "Oxide.Rust.zip"
Invoke-WebRequest "https://github.com/OxideMod/Oxide.Rust/releases/latest/download/Oxide.Rust.zip" -OutFile $oxideZip
Expand-Archive $oxideZip -DestinationPath $serverDir -Force
Remove-Item $oxideZip

if (Test-Path (Join-Path $serverDir "RustDedicated_Data\Managed\Oxide.Rust.dll")) {
    Write-Host "Done. Server: $serverDir"
} else {
    throw "Oxide.Rust.dll not found after install"
}
