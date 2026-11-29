<#
.SYNOPSIS
    Commits the port project and pushes it to GitHub from your own PC.

.DESCRIPTION
    One-time setup for publishing this repository. Initializes git (if
    needed), commits everything (respecting .gitignore) and pushes to the
    BusSimulator repository. Run it from a regular PowerShell window in the
    repository root:

        .\tools\publish.ps1

    You need git for Windows installed and a GitHub login (a Personal Access
    Token with 'repo' scope, or GitHub Desktop / credential manager already
    signed in). After the first push, configure the CI secrets described in
    docs/CI_BUILD.md so the Build & Test workflow turns green.
#>
[CmdletBinding()]
param(
    [string]$RemoteUrl = "https://github.com/RohanDaCoder/BusSimulator.git",
    [string]$Branch = "main",
    [string]$Message = "Bus Simulator Indonesia - native Windows port (Unity 2022.3.62f2)"
)

$ErrorActionPreference = "Continue"

$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot
Write-Host "Repository root: $repoRoot"

git --version 2>&1 | Out-Null
if ($LASTEXITCODE -ne 0) {
    throw "git not found. Install Git for Windows: https://git-scm.com/download/windows"
}

if (-not (Test-Path (Join-Path $repoRoot ".git"))) {
    Write-Host "Initializing repository on branch $Branch..."
    git init -b $Branch
    if ($LASTEXITCODE -ne 0) {
        git init
        git symbolic-ref HEAD "refs/heads/$Branch"
    }
}

git add -A
git diff --cached --quiet
if ($LASTEXITCODE -eq 0) {
    Write-Host "Nothing new to commit."
}
else {
    git commit -m $Message
    if ($LASTEXITCODE -ne 0) {
        throw "git commit failed. Configure your name/email (git config --global user.name / user.email) and retry."
    }
}

$hasOrigin = (git remote) -contains "origin"
if ($hasOrigin) {
    git remote set-url origin $RemoteUrl
}
else {
    git remote add origin $RemoteUrl
}

Write-Host "Pushing to $RemoteUrl (branch $Branch)..."
git push -u origin $Branch
if ($LASTEXITCODE -eq 0) {
    Write-Host ""
    Write-Host "Pushed. Open the repository at: $RemoteUrl"
    Write-Host "Next: follow docs/CI_BUILD.md to add the UNITY_LICENSE secret"
    Write-Host "and set the CI_ENABLED variable so GitHub Actions builds the game."
}
else {
    Write-Warning "Push failed - check your GitHub credentials (PAT with 'repo' scope)."
}
