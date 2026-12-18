<#
.SYNOPSIS
    Creates Desktop and/or Start Menu shortcuts for MuteSnip.
.EXAMPLE
    .\scripts\Create-Shortcut.ps1
    .\scripts\Create-Shortcut.ps1 -Desktop -StartMenu
    .\scripts\Create-Shortcut.ps1 -ExePath "C:\Tools\MuteSnip\MuteSnip.exe" -Desktop
#>
[CmdletBinding()]
param(
    [string]$ExePath = "",
    [switch]$Desktop,
    [switch]$StartMenu
)

$ErrorActionPreference = "Stop"

if (-not $Desktop -and -not $StartMenu) {
    $Desktop = $true
    $StartMenu = $true
}

if ([string]::IsNullOrWhiteSpace($ExePath)) {
    $repoRoot = Split-Path -Parent $PSScriptRoot
    $ExePath = Join-Path $repoRoot "artifacts\release\MuteSnip.exe"
}

$resolvedExe = (Resolve-Path -Path $ExePath -ErrorAction SilentlyContinue)
if (-not $resolvedExe) {
    throw "Executable not found at '$ExePath'. Build the Release binary first (see README.md)."
}

$targetPath = $resolvedExe.Path
if (-not (Test-Path -Path $targetPath -PathType Leaf)) {
    throw "Path '$targetPath' is not an existing file. Provide a valid MuteSnip.exe path via -ExePath."
}

if (-not [string]::Equals([System.IO.Path]::GetExtension($targetPath), ".exe", [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "File '$targetPath' is not an .exe. Provide the path to MuteSnip.exe via -ExePath."
}

$workingDir = Split-Path -Parent $targetPath
$appName = [System.IO.Path]::GetFileNameWithoutExtension($targetPath)

$wsh = New-Object -ComObject WScript.Shell

function New-AppShortcut([string]$lnkPath) {
    $dir = Split-Path -Parent $lnkPath
    if (-not (Test-Path $dir)) {
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
    }

    $shortcut = $wsh.CreateShortcut($lnkPath)
    $shortcut.TargetPath = $targetPath
    $shortcut.WorkingDirectory = $workingDir
    $shortcut.IconLocation = "$targetPath,0"
    $shortcut.Description = "$appName - Local-first QA screenshot & PII redaction tool"
    $shortcut.Save()
    Write-Host "Created shortcut: $lnkPath"
}

if ($Desktop) {
    $desktopDir = [Environment]::GetFolderPath("Desktop")
    New-AppShortcut (Join-Path $desktopDir "$appName.lnk")
}

if ($StartMenu) {
    $programsDir = [Environment]::GetFolderPath("Programs")
    New-AppShortcut (Join-Path $programsDir "$appName.lnk")
}
