<#
.SYNOPSIS
    Extracts Bus Simulator Indonesia (BUSSID) game assets for the Windows port.

.DESCRIPTION
    Windows wrapper around extract_assets.py (UnityPy). Finds Python, installs
    UnityPy if missing, reads the XAPK you downloaded, and writes PNG / OBJ /
    WAV / JSON files into the Unity project's Content folder, which is
    excluded by .gitignore (game assets must never be committed).

    Examples:
      .\tools\extract-assets.ps1 -XapkPath C:\Downloads\BusSimulatorIndonesia_4.7.1.xapk
      .\tools\extract-assets.ps1 -XapkPath .\game.xapk -Packs default,d_jateng
      .\tools\extract-assets.ps1 -XapkPath .\game.xapk -ListPacks
      .\tools\extract-assets.ps1 -XapkPath .\game.xapk -Packs d_bali -Inventory

    Requires: Python 3.9+ on PATH or the py launcher, and your own legally
    obtained copy of the game (personal use only).
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$XapkPath,

    [string]$OutDir = "",

    [string]$Packs = "",

    [switch]$IncludeData,

    [string]$Types = "tex,mesh,audio,text,mono,objects",

    [int]$Limit = 0,

    [switch]$Inventory,

    [switch]$ListPacks
)

$ErrorActionPreference = "Continue"

# The script lives in tools\, the repo root is one level up.
$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrEmpty($OutDir)) {
    $OutDir = Join-Path $repoRoot "Assets\_BusSim\Content"
}
$worker = Join-Path $PSScriptRoot "extract_assets.py"

if (-not (Test-Path $XapkPath)) {
    $candidate = Join-Path (Get-Location) $XapkPath
    if (Test-Path $candidate) {
        $XapkPath = $candidate
    }
    else {
        throw "XAPK not found: $XapkPath"
    }
}
$XapkPath = (Resolve-Path $XapkPath).Path

# ---- find a suitable Python (3.9+) ----------------------------------------
$python = $null
$candidates = @( @("python"), @("python3"), @("py", "-3") )
foreach ($exe in $candidates) {
    try {
        $out = & $exe[0] $exe[1..($exe.Length - 1)] --version 2>&1 | Out-String
    }
    catch {
        continue
    }
    if ($out -match "Python 3\.(\d+)") {
        $minor = [int]$Matches[1]
        if ($minor -ge 9) {
            $python = $exe
            break
        }
        Write-Warning "$($out.Trim()) found - need Python 3.9 or newer."
    }
}
if ($null -eq $python) {
    throw "Python 3.9+ not found. Install from https://www.python.org/ (tick 'Add to PATH') and retry."
}
Write-Host "Using Python: $($python -join ' ')"

# ---- make sure UnityPy is available ---------------------------------------
& $python[0] $python[1..($python.Length - 1)] -c "import UnityPy" 2>$null
if ($LASTEXITCODE -ne 0) {
    Write-Host "Installing UnityPy (one time)..."
    & $python[0] $python[1..($python.Length - 1)] -m pip install --user --quiet "UnityPy>=1.25"
    if ($LASTEXITCODE -ne 0) {
        throw "Could not install UnityPy. Try: python -m pip install `"UnityPy>=1.25`""
    }
}

# ---- run the worker --------------------------------------------------------
$workerArgs = @($worker, "--input", $XapkPath, "--out", $OutDir, "--types", $Types)
if ($Packs) { $workerArgs += @("--packs", $Packs) }
if ($IncludeData) { $workerArgs += "--include-data" }
if ($Limit -gt 0) { $workerArgs += @("--limit", "$Limit") }
if ($Inventory) { $workerArgs += "--inventory" }
if ($ListPacks) { $workerArgs += "--list-packs" }

& $python[0] $python[1..($python.Length - 1)] @workerArgs
$code = $LASTEXITCODE

if ($code -eq 0 -and -not $Inventory -and -not $ListPacks) {
    Write-Host ""
    Write-Host "Assets extracted to: $OutDir"
    Write-Host "Unity will import them automatically when the project is open."
    Write-Host "Reminder: extracted game assets are for personal use only -"
    Write-Host "the Content folder is excluded by .gitignore, keep it that way."
}
exit $code
