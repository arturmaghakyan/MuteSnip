param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA "Programs\MuteSnip"),
    [switch]$StopRunning
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repoRoot "src\MuteSnip\MuteSnip.csproj"
$targetExe = Join-Path $InstallDir "MuteSnip.exe"
$stagingDir = Join-Path $InstallDir ".staging"

New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null

# Clean up any leftover .old.*.exe files from previous swaps
Get-ChildItem -Path $InstallDir -Filter "MuteSnip.old.*.exe" -ErrorAction SilentlyContinue | ForEach-Object {
    try { Remove-Item $_.FullName -Force -ErrorAction Stop } catch { }
}

if (Test-Path $stagingDir) {
    Remove-Item -Path $stagingDir -Recurse -Force
}

Write-Host "Publishing single-file Release MuteSnip.exe to staging folder ..."
dotnet publish $projectPath `
    -c Release -r win-x64 --self-contained false `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -o $stagingDir `
    -m:1 /p:UseSharedCompilation=false /nodeReuse:false

if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$stagedExe = Join-Path $stagingDir "MuteSnip.exe"
if (-not (Test-Path $stagedExe)) {
    throw "Expected published binary not found at $stagedExe"
}

# Atomic swap: Windows allows renaming a running .exe even if MCP/tray auto-respawns it.
$backupExe = $null
if (Test-Path $targetExe) {
    $backupExe = Join-Path $InstallDir ("MuteSnip.old." + [Guid]::NewGuid().ToString("N").Substring(0, 8) + ".exe")
    Move-Item -Path $targetExe -Destination $backupExe -Force
}

Move-Item -Path $stagedExe -Destination $targetExe -Force

# Copy companion files (e.g., .pdb if present) and remove staging folder
Get-ChildItem -Path $stagingDir -File | ForEach-Object {
    try { Copy-Item -Path $_.FullName -Destination (Join-Path $InstallDir $_.Name) -Force } catch { }
}
Remove-Item -Path $stagingDir -Recurse -Force -ErrorAction SilentlyContinue

if ($StopRunning) {
    Get-Process -Name "MuteSnip" -ErrorAction SilentlyContinue | Where-Object {
        try { $_.Path -eq $backupExe -or $_.Path -eq $targetExe } catch { $false }
    } | Stop-Process -Force
    Start-Sleep -Milliseconds 300
}

if ($backupExe -and (Test-Path $backupExe)) {
    try { Remove-Item -Path $backupExe -Force -ErrorAction Stop } catch {
        Write-Host "Note: Old process still holds $(Split-Path -Leaf $backupExe); it will be cleaned up automatically on next install."
    }
}

Write-Host "Installed: $targetExe"
