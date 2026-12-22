<#
.SYNOPSIS
    Builds the full DisplayMagician solution from the command line.

.DESCRIPTION
    Builds the entire DisplayMagician.sln using MSBuild, which respects the
    project dependency order defined in the solution file.

.PARAMETER Configuration
    Debug (default), Release, or Both to verify Debug followed by Release.

.PARAMETER Platform
    x64 or x86 (default: x64).

.EXAMPLE
    .\build_displaymagician.ps1
    .\build_displaymagician.ps1 -Configuration Release -Platform x64
    .\build_displaymagician.ps1 -Configuration Both
#>
[CmdletBinding()]
param (
    [ValidateSet('Debug','Release','Both')]
    [string] $Configuration = 'Debug',

    [ValidateSet('x64','x86')]
    [string] $Platform = 'x64'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Initialize-DotNetSdk {
    # Handle expected native exit codes ourselves in PowerShell 5.1 and 7.
    $PSNativeCommandUseErrorActionPreference = $false
    $manualInstall = 'Install a compatible Windows SDK from https://dotnet.microsoft.com/download/dotnet/10.0, then open a new PowerShell window and rerun this script.'

    Push-Location -LiteralPath $PSScriptRoot
    try {
        for ($attempt = 0; $attempt -lt 2; $attempt++) {
            $dotnet = Get-Command dotnet.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($dotnet) {
                $selectedSdk = & {
                    $ErrorActionPreference = 'Continue'
                    & $dotnet.Path --version 2>$null
                }
                if ($LASTEXITCODE -eq 0 -and $selectedSdk) {
                    Write-Host "Using .NET SDK $selectedSdk" -ForegroundColor DarkGray
                    return
                }
            }

            $sdkConfig = (Get-Content -LiteralPath 'global.json' -Raw | ConvertFrom-Json).sdk
            $sdkRequirement = ".NET SDK $($sdkConfig.version) (rollForward: $($sdkConfig.rollForward))"
            if ($attempt -gt 0) {
                throw "PowerShell still cannot resolve $sdkRequirement after WinGet completed. Open a new PowerShell window and retry. If resolution still fails, $manualInstall"
            }

            Write-Warning "Could not resolve $sdkRequirement from global.json."
            if ($sdkConfig.version -notmatch '^10\.0\.\d+$' -or $sdkConfig.rollForward -ne 'latestFeature') {
                throw "The automatic install supports the .NET 10 latestFeature policy. Install $sdkRequirement using https://dotnet.microsoft.com/download/dotnet and rerun this script."
            }

            $winget = Get-Command winget.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
            if (-not $winget) {
                throw "WinGet is unavailable. $manualInstall"
            }

            try {
                $consent = Read-Host 'Install or upgrade the .NET 10 x64 SDK using WinGet? [y/N]'
            }
            catch {
                throw "This session cannot prompt for SDK installation. $manualInstall"
            }
            if ([string]::IsNullOrWhiteSpace($consent) -or $consent.Trim() -notmatch '^(y|yes)$') {
                throw "SDK installation skipped. $manualInstall"
            }

            try {
                & $winget.Path install --id Microsoft.DotNet.SDK.10 --exact --source winget --architecture x64
            }
            catch {
                throw "Could not run WinGet: $($_.Exception.Message) $manualInstall"
            }
            if ($LASTEXITCODE -ne 0) {
                throw "WinGet exited with code $LASTEXITCODE. $manualInstall"
            }
        }
    }
    finally {
        Pop-Location
    }
}

Initialize-DotNetSdk

$root = $PSScriptRoot

# ---------------------------------------------------------------------------
# Locate VS MSBuild.exe (required for ResolveComReference in DisplayMagicianShared)
# ---------------------------------------------------------------------------
function Find-MSBuild {
    # Try vswhere first (present with VS 2017+)
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $vsPath = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' 2>$null |
                  Select-Object -First 1
        if ($vsPath -and (Test-Path $vsPath)) { return $vsPath }
    }
    # Fallback: well-known VS 2022/2026 paths
    $candidates = @(
        "${env:ProgramFiles}\Microsoft Visual Studio\2026\Community\MSBuild\Current\Bin\MSBuild.exe",
        "${env:ProgramFiles}\Microsoft Visual Studio\2026\Professional\MSBuild\Current\Bin\MSBuild.exe",
        "${env:ProgramFiles}\Microsoft Visual Studio\2026\Enterprise\MSBuild\Current\Bin\MSBuild.exe",
        "${env:ProgramFiles}\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe",
        "${env:ProgramFiles}\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\MSBuild.exe",
        "${env:ProgramFiles}\Microsoft Visual Studio\2022\Enterprise\MSBuild\Current\Bin\MSBuild.exe"
    )
    foreach ($c in $candidates) { if (Test-Path $c) { return $c } }
    throw "MSBuild.exe not found. Please run from a Visual Studio Developer PowerShell or install Visual Studio."
}

$msbuild = Find-MSBuild
Write-Host "Using MSBuild: $msbuild" -ForegroundColor DarkGray

function Invoke-Step {
    param([string] $Label, [scriptblock] $Action)
    Write-Host ""
    Write-Host "==> $Label" -ForegroundColor Cyan
    & $Action
    if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) {
        Write-Error "Step failed: $Label (exit code $LASTEXITCODE)"
        exit $LASTEXITCODE
    }
}

# ---------------------------------------------------------------------------
# Clean, restore + build the solution (project order is determined by solution dependencies)
# ---------------------------------------------------------------------------
$sln = Join-Path $root 'DisplayMagician.sln'
$configurations = if ($Configuration -eq 'Both') { 'Debug', 'Release' } else { $Configuration }
foreach ($buildConfiguration in $configurations) {
    Invoke-Step "Clean DisplayMagician.sln" {
        & $msbuild $sln -t:Clean -p:Configuration=$buildConfiguration -p:Platform=$Platform -nologo -v:minimal
    }

    Invoke-Step "Restore DisplayMagician.sln" {
        & $msbuild $sln -t:Restore -p:Configuration=$buildConfiguration -p:Platform=$Platform -nologo -v:minimal
    }

    Invoke-Step "Build DisplayMagician.sln ($buildConfiguration|$Platform)" {
        # C# Dev Kit enables project data in the VS Code terminal. Its .NET tasks
        # cannot run in the Visual Studio MSBuild task host for WiX projects.
        & $msbuild $sln -t:Build -p:Configuration=$buildConfiguration -p:Platform=$Platform -p:EnableProjectDataOnBuild=false -nologo -v:minimal
    }

    Write-Host ""
    Write-Host "Build complete: $buildConfiguration|$Platform" -ForegroundColor Green
}
