<#
.SYNOPSIS
    One-command Git release publisher for BEdge.
    Bumps version metadata, verifies x64/x86 builds and all 12 tests,
    commits, tags v<Version>, and pushes to GitHub to trigger release & push-notification delivery.
.EXAMPLE
    .\tools\Publish-Update.ps1 -Version 1.6.1 -Notes "Improved detection speed and UI polish."
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version,

    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$Notes,

    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root

try {
    $env:Path = "C:\Program Files\Git\cmd;C:\Program Files\GitHub CLI;" + $env:Path

    $git = Get-Command git -ErrorAction SilentlyContinue
    if (-not $git) { throw 'Git is not installed or not found on PATH.' }

    $dotnet = if (Test-Path '.\.tools\dotnet\dotnet.exe') { '.\.tools\dotnet\dotnet.exe' } else { 'dotnet' }

    # Prevent duplicate tags
    $existingTag = (& git tag -l "v$Version" | Out-String).Trim()
    if ($existingTag) {
        throw "Git tag v$Version already exists. Choose a higher version number."
    }

    Write-Host "==> Updating version to v$Version..." -ForegroundColor Cyan

    # 1. BEdge.csproj
    $csprojPath = 'src\BEdge\BEdge.csproj'
    $csproj = Get-Content $csprojPath -Raw -Encoding UTF8
    $csproj = $csproj -replace '<Version>[^<]+</Version>', "<Version>$Version</Version>"
    $csproj = $csproj -replace '<FileVersion>[^<]+</FileVersion>', "<FileVersion>$Version.0</FileVersion>"
    $csproj = $csproj -replace '<AssemblyVersion>[^<]+</AssemblyVersion>', "<AssemblyVersion>$Version.0</AssemblyVersion>"
    [System.IO.File]::WriteAllText((Resolve-Path $csprojPath).Path, $csproj, (New-Object System.Text.UTF8Encoding($false)))

    # 2. installer\BEdge.iss
    $issPath = 'installer\BEdge.iss'
    $iss = Get-Content $issPath -Raw -Encoding UTF8
    $iss = $iss -replace '(#define\s+MyAppVersion\s+")[^"]+(")', "`${1}$Version`$2"
    [System.IO.File]::WriteAllText((Resolve-Path $issPath).Path, $iss, (New-Object System.Text.UTF8Encoding($false)))

    # 3. Design-time fallback strings in MainWindow.xaml & AboutView.xaml
    $mwPath = 'src\BEdge\MainWindow.xaml'
    $mw = Get-Content $mwPath -Raw -Encoding UTF8
    $mw = $mw -replace '(x:Name="VersionText"\s+Text=")\d+\.\d+\.\d+([^"]*")', "`${1}$Version`$2"
    [System.IO.File]::WriteAllText((Resolve-Path $mwPath).Path, $mw, (New-Object System.Text.UTF8Encoding($false)))

    $aboutPath = 'src\BEdge\Views\AboutView.xaml'
    $about = Get-Content $aboutPath -Raw -Encoding UTF8
    $about = $about -replace '(x:Name="AboutVersionBadge"\s+Text="v)\d+\.\d+\.\d+(")', "`${1}$Version`$2"
    $about = $about -replace '(x:Name="FooterVersionText"\s+Text="BEdge v)\d+\.\d+\.\d+(")', "`${1}$Version`$2"
    [System.IO.File]::WriteAllText((Resolve-Path $aboutPath).Path, $about, (New-Object System.Text.UTF8Encoding($false)))

    # 4. Prepend section to RELEASE_NOTES.md
    $notesPath = 'RELEASE_NOTES.md'
    $today = Get-Date -Format 'MMMM d, yyyy'
    $rn = Get-Content $notesPath -Raw -Encoding UTF8
    $rn = $rn -replace '^#\s+Release Notes\s+—\s+BEdge\s+v\d+\.\d+\.\d+', "# Release Notes — BEdge v$Version"
    $rn = $rn -replace '(\*\*Release Date:\*\*\s+)[^\r\n]+', "`$1$today"
    $newSection = "### v$Version — $Notes`r`n- $Notes`r`n"
    $rn = $rn -replace '(## Revision History[^\r\n]*\r?\n\r?\n)', "`$1$newSection`r`n"
    [System.IO.File]::WriteAllText((Resolve-Path $notesPath).Path, $rn, (New-Object System.Text.UTF8Encoding($false)))

    Write-Host "==> Building x64 & x86 Release and running test suite..." -ForegroundColor Cyan
    & $dotnet build src\BEdge\BEdge.csproj -c Release -p:Platform=x64
    if ($LASTEXITCODE -ne 0) { throw 'x64 Release build failed.' }
    & $dotnet build src\BEdge\BEdge.csproj -c Release -p:Platform=x86
    if ($LASTEXITCODE -ne 0) { throw 'x86 Release build failed.' }
    & $dotnet build tests\BEdge.Tests\BEdge.Tests.csproj -c Release -p:Platform=x64 --no-incremental
    if ($LASTEXITCODE -ne 0) { throw 'BEdge.Tests build failed.' }
    & '.\tests\BEdge.Tests\bin\x64\Release\net48\BEdge.Tests.exe'
    if ($LASTEXITCODE -ne 0) { throw 'Automated tests failed.' }

    if ($DryRun) {
        Write-Host "`n[DryRun] Build and tests passed cleanly for v$Version. No git commit/tag/push performed." -ForegroundColor Yellow
        return
    }

    Write-Host "==> Committing, tagging v$Version, and pushing to GitHub..." -ForegroundColor Cyan
    git add src\BEdge\BEdge.csproj installer\BEdge.iss src\BEdge\MainWindow.xaml src\BEdge\Views\AboutView.xaml RELEASE_NOTES.md
    git commit -m "Release v$Version`: $Notes"
    if ($LASTEXITCODE -ne 0) { throw 'git commit failed.' }

    git tag -a "v$Version" -m "BEdge v$Version — $Notes"
    if ($LASTEXITCODE -ne 0) { throw 'git tag failed.' }

    git push origin main
    if ($LASTEXITCODE -ne 0) { throw 'git push origin main failed.' }

    git push origin "v$Version"
    if ($LASTEXITCODE -ne 0) { throw "git push origin v$Version failed." }

    Write-Host "`nDone! GitHub Actions is now building & publishing BEdge v$Version to:" -ForegroundColor Green
    Write-Host "  https://github.com/bomboogalway/BEdge/actions" -ForegroundColor Green
    Write-Host "Once completed, BEdge users will automatically receive push notifications from:" -ForegroundColor Green
    Write-Host "  https://github.com/bomboogalway/BEdge/releases/latest/download/bedge-update.json" -ForegroundColor Green
}
finally {
    Pop-Location
}
