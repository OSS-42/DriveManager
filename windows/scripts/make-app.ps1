<#
.SYNOPSIS
Builds DriveManager for Windows into dist\DriveManager, and optionally installs it or zips it.

.EXAMPLE
.\scripts\make-app.ps1 -Install
Builds, copies DriveManager to your Programs folder and adds it to the Start menu.

.EXAMPLE
.\scripts\make-app.ps1 -Zip
Builds and makes dist\DriveManager-<version>-<runtime>.zip to share with a friend.
#>
param(
    [switch]$Install,
    [switch]$Zip,
    # win-x64 for most PCs, win-arm64 for Snapdragon PCs.
    [ValidateSet("win-x64", "win-arm64")]
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root "dist\DriveManager"

if (Test-Path $out) { Remove-Item -Recurse -Force $out }

# One self-contained file each: no .NET install needed on the PC that runs it.
$common = @("-c", "Release", "-r", $Runtime, "--self-contained", "true",
    "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true",
    "-p:EnableCompressionInSingleFile=true", "-p:DebugType=none", "-o", $out)
dotnet publish (Join-Path $root "src\DriveManager\DriveManager.csproj") @common
if ($LASTEXITCODE -ne 0) { throw "Building DriveManager failed" }
dotnet publish (Join-Path $root "src\DriveScan\DriveScan.csproj") @common
if ($LASTEXITCODE -ne 0) { throw "Building drive-scan failed" }

$version = (Get-Item (Join-Path $out "DriveManager.exe")).VersionInfo.ProductVersion -replace '\+.*', ''
Write-Host "Built DriveManager $version in $out"

if ($Zip) {
    $zipPath = Join-Path $root "dist\DriveManager-$version-$Runtime.zip"
    if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
    Compress-Archive -Path (Join-Path $out "*") -DestinationPath $zipPath
    Write-Host "Made $zipPath"
}

if ($Install) {
    $target = Join-Path $env:LOCALAPPDATA "Programs\DriveManager"
    if (Get-Process DriveManager -ErrorAction SilentlyContinue) {
        throw "DriveManager is open. Close it, then run this again."
    }
    New-Item -ItemType Directory -Force $target | Out-Null
    Copy-Item -Force (Join-Path $out "*") $target

    $shortcutPath = Join-Path ([Environment]::GetFolderPath("Programs")) "DriveManager.lnk"
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($shortcutPath)
    $shortcut.TargetPath = Join-Path $target "DriveManager.exe"
    $shortcut.WorkingDirectory = $target
    $shortcut.Description = "See what takes space on your drive and clear it safely"
    $shortcut.Save()
    Write-Host "Installed in $target. Open it from the Start menu: DriveManager."
}
