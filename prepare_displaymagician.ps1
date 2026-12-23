#Requires -Version 5.1
<#
.SYNOPSIS
    One-time developer setup for DisplayMagician code signing and tooling.

.DESCRIPTION
    This script checks the .NET and Windows SDKs and offers to install missing SDKs via WinGet.
    It then:
      1. Installs WiX Toolset v7.0.0 dotnet global tool
      2. Installs ImageMagick portable into the repository-local .tools folder
      3. Restores WiX NuGet SDK packages into the local cache
      3b. Restores Microsoft.Build.NoTargets SDK for the MSIX identity project
      4. Installs the HeatWave VS extension (.wixproj support in Visual Studio)
      5. Creates a self-signed code-signing certificate (CN=LittleBitBig)
      6. Stores the PFX in a developer certificate folder outside the app data
      7. Imports only the public certificate into LocalMachine\TrustedPeople so Windows
         trusts the signed MSIX identity package on this machine
      8. Writes SigningConfig.props so MSBuild can sign the MSIX during build

    The PFX file and SigningConfig.props are both listed in .gitignore and
    will never be committed to the repository.

.NOTES
    Run once per developer machine, or whenever you need a new certificate.
    Re-running is safe - existing entries are detected and skipped.
    Run as your normal user. Windows requests administrator approval only
    if the signing certificate needs to be added to LocalMachine\TrustedPeople.
#>


Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Write-Host ""
Write-Host "=== DisplayMagician Developer Setup ===" -ForegroundColor Cyan
Write-Host ""

function Initialize-DotNetSdk {
    # Handle expected native exit codes ourselves in PowerShell 5.1 and 7.
    $PSNativeCommandUseErrorActionPreference = $false
    $manualInstall = 'Install a compatible .NET SDK from https://dotnet.microsoft.com/download/dotnet/10.0, then open a new PowerShell window and rerun this script.'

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

function Initialize-WindowsSdk {
    $PSNativeCommandUseErrorActionPreference = $false
    $findSdk = Join-Path $PSScriptRoot 'BuildScripts\Find-WindowsSdkBin.ps1'
    $tools = & $findSdk
    if ($tools) { return $tools }

    $manualInstall = 'Install or repair the Windows 11 SDK in Visual Studio Installer (Individual components), then rerun this script.'
    Write-Warning 'No Windows SDK with x64 MakeAppx, MakePri and SignTool was found.'
    $winget = Get-Command winget.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $winget) {
        throw "WinGet is unavailable. $manualInstall"
    }
    try {
        $consent = Read-Host 'Install the Windows 11 SDK (10.0.26100) using WinGet? [y/N]'
    } catch {
        throw "This session cannot prompt for Windows SDK installation. $manualInstall"
    }
    if ([string]::IsNullOrWhiteSpace($consent) -or $consent.Trim() -notmatch '^(y|yes)$') {
        throw "Windows SDK installation skipped. $manualInstall"
    }

    # The SDK bootstrapper supplies x64 tools regardless of its own process architecture.
    try {
        & $winget.Path install --id Microsoft.WindowsSDK.10.0.26100 --exact --source winget | Out-Host
    } catch {
        throw "Could not run WinGet: $($_.Exception.Message) $manualInstall"
    }
    if ($LASTEXITCODE -ne 0) {
        throw "Windows SDK installation failed (WinGet exit code $LASTEXITCODE). $manualInstall"
    }
    $tools = & $findSdk
    if (-not $tools) {
        throw "WinGet finished but the x64 Windows SDK tools are still missing. $manualInstall"
    }
    return $tools
}

Write-Host 'Checking Windows SDK packaging tools...'
$windowsSdkBin = Initialize-WindowsSdk
Write-Host "  Using Windows SDK tools: $windowsSdkBin" -ForegroundColor Green

# ---------------------------------------------------------------------------
# 1. Install WiX Toolset v7.0.0 dotnet global tool
# ---------------------------------------------------------------------------
$requiredWixVersion = '7.0.0'
Write-Host "Checking WiX Toolset dotnet global tool..."

$wixInstalled = $false
try {
    $wixOutput = & dotnet tool list --global 2>&1
    $wixList = $wixOutput | Select-String 'wix'
    if ($wixList) {
        # Parse the version from the tool list output (columns: Package Id, Version, Commands)
        $installedVersion = ($wixList.Line -split '\s+')[1]
        if ($installedVersion -eq $requiredWixVersion) {
            Write-Host "  WiX $installedVersion is already installed - skipping." -ForegroundColor Green
            $wixInstalled = $true
        } else {
            Write-Host "  WiX $installedVersion found but v$requiredWixVersion is required. Updating..."
        }
    }
} catch {
    # dotnet not found or tool list failed - will attempt install below
}

if (-not $wixInstalled) {
    Write-Host "  Installing WiX Toolset v$requiredWixVersion..."
    try {
        $installOutput = & dotnet tool install --global wix --version $requiredWixVersion 2>&1
        if ($LASTEXITCODE -ne 0) {
            # Tool already exists at a different version - update instead
            $installOutput = & dotnet tool update --global wix --version $requiredWixVersion 2>&1
        }
        Write-Host ($installOutput | Out-String).Trim()
        Write-Host "  WiX v$requiredWixVersion installed." -ForegroundColor Green
    } catch {
        Write-Warning "Could not install WiX automatically: $_"
        Write-Warning "Please install manually: dotnet tool install --global wix --version $requiredWixVersion"
    }
}
Write-Host ""

# ---------------------------------------------------------------------------
# 2. Install ImageMagick portable for deterministic branding asset generation
# ---------------------------------------------------------------------------
$imageMagickVersion = '7.1.2-38'
$imageMagickArchiveUrl = "https://github.com/ImageMagick/ImageMagick/releases/download/$imageMagickVersion/ImageMagick-$imageMagickVersion-portable-Q8-x64.7z"
$imageMagickToolDir = Join-Path $PSScriptRoot '.tools\ImageMagick'
$imageMagickExe = Join-Path $imageMagickToolDir 'magick.exe'
$imageMagickVersionFile = Join-Path $imageMagickToolDir 'version.txt'

Write-Host "Checking ImageMagick portable tool..."
$imageMagickInstalled = (Test-Path $imageMagickExe) -and (Test-Path $imageMagickVersionFile) -and ((Get-Content $imageMagickVersionFile -Raw).Trim() -eq $imageMagickVersion)
if ($imageMagickInstalled) {
    Write-Host "  ImageMagick $imageMagickVersion is already installed - skipping." -ForegroundColor Green
} else {
    $imageMagickArchive = Join-Path $env:TEMP "ImageMagick-$imageMagickVersion-portable-Q8-x64.7z"
    $imageMagickExtractDir = Join-Path $env:TEMP "ImageMagick-$imageMagickVersion-$([Guid]::NewGuid().ToString('N'))"
    try {
        Write-Host "  Downloading ImageMagick $imageMagickVersion portable..."
        Invoke-WebRequest -Uri $imageMagickArchiveUrl -OutFile $imageMagickArchive -UseBasicParsing
        New-Item -ItemType Directory -Path $imageMagickExtractDir -Force | Out-Null
        & tar.exe -xf $imageMagickArchive -C $imageMagickExtractDir
        if ($LASTEXITCODE -ne 0) { throw "Could not extract the downloaded ImageMagick archive (tar exit code $LASTEXITCODE)." }
        $downloadedMagickExe = Get-ChildItem -Path $imageMagickExtractDir -Filter 'magick.exe' -Recurse | Select-Object -First 1
        if ($null -eq $downloadedMagickExe) { throw 'The downloaded ImageMagick archive did not contain magick.exe.' }
        if (Test-Path $imageMagickToolDir) { Remove-Item -LiteralPath $imageMagickToolDir -Recurse -Force }
        New-Item -ItemType Directory -Path $imageMagickToolDir -Force | Out-Null
        Copy-Item -Path (Join-Path $downloadedMagickExe.Directory.FullName '*') -Destination $imageMagickToolDir -Recurse -Force
        Set-Content -Path $imageMagickVersionFile -Value $imageMagickVersion -Encoding ASCII
        & $imageMagickExe -version | Select-Object -First 1 | Write-Host
        if ($LASTEXITCODE -ne 0) { throw "ImageMagick exited with code $LASTEXITCODE after installation." }
        Write-Host "  ImageMagick installed at $imageMagickToolDir." -ForegroundColor Green
    } catch {
        Write-Warning "Could not install ImageMagick automatically: $_"
        Write-Warning "Download manually from: $imageMagickArchiveUrl"
        Write-Warning "Extract its contents so magick.exe is at: $imageMagickExe"
    } finally {
        Remove-Item -LiteralPath $imageMagickArchive -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath $imageMagickExtractDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
Write-Host ""

# ---------------------------------------------------------------------------
# 3. Restore WiX NuGet SDK packages (required by both VS and VS Code)
# ---------------------------------------------------------------------------
Write-Host "Restoring WiX NuGet packages (WixToolset.Sdk, extensions)..."
Write-Host "  This downloads WixToolset.Sdk v$requiredWixVersion and extension packages into the NuGet cache."
Write-Host "  Both Visual Studio and VS Code use this cache when building .wixproj files."

$wixprojPath = Join-Path $PSScriptRoot "DisplayMagicianPackage\DisplayMagicianPackage.wixproj"
try {
    $restoreOutput = & dotnet restore "$wixprojPath" 2>&1
    Write-Host ($restoreOutput | Out-String).Trim()
    if ($LASTEXITCODE -eq 0) {
        Write-Host "  NuGet packages restored." -ForegroundColor Green
    } else {
        Write-Warning "  dotnet restore returned exit code $LASTEXITCODE - check output above."
    }
} catch {
    Write-Warning "Could not restore NuGet packages: $_"
    Write-Warning "Run manually: dotnet restore `"$wixprojPath`""
}
Write-Host ""

# Restore Microsoft.Build.NoTargets SDK for the MSIX identity project
Write-Host "Restoring NuGet packages for DisplayMagicianIdentityPkg (Microsoft.Build.NoTargets)..."
$identityProjPath = Join-Path $PSScriptRoot "DisplayMagicianIdentityPkg\DisplayMagicianIdentityPkg.csproj"
try {
    $restoreOutput = & dotnet restore "$identityProjPath" 2>&1
    Write-Host ($restoreOutput | Out-String).Trim()
    if ($LASTEXITCODE -eq 0) {
        Write-Host "  NuGet packages restored." -ForegroundColor Green
    } else {
        Write-Warning "  dotnet restore returned exit code $LASTEXITCODE - check output above."
    }
} catch {
    Write-Warning "Could not restore NuGet packages for identity project: $_"
    Write-Warning "Run manually: dotnet restore `"$identityProjPath`""
}
Write-Host ""

# ---------------------------------------------------------------------------
# 3. Install HeatWave VS extension (adds .wixproj support to Visual Studio)
# ---------------------------------------------------------------------------
Write-Host "Checking for Visual Studio installations..."

# Find all VS installs using vswhere (ships with VS and Build Tools)
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vsInstalls = @()
if (Test-Path $vswhere) {
    # -prerelease is required to detect VS 2022+ and VS 2026 (channel 18) installs;
    # without it vswhere returns nothing for those versions.
    $vsInstalls = & "$vswhere" -all -prerelease -format json 2>&1 | ConvertFrom-Json
}

if ($vsInstalls.Count -eq 0) {
    Write-Host "  No Visual Studio installations found - skipping HeatWave install." -ForegroundColor Yellow
    Write-Host "  If you install Visual Studio later, re-run this script."
} else {
    # HeatWave ships a separate VSIX per VS generation:
    #   VS 2019 (Dev16) -> FireGiantHeatWaveDev16
    #   VS 2022+ (Dev17) -> FireGiantHeatWaveDev17
    # Map each installed VS major version to the right extension name, query the
    # gallery for that extension's latest VSIX file URL, download, then install.

    # Fetch all HeatWave extensions in one gallery query (filterType 10 = full-text search)
    $galleryBody = '{"filters":[{"criteria":[{"filterType":10,"value":"HeatWave"}],"pageSize":10}],"flags":914}'
    try {
        $galleryResp = Invoke-RestMethod `
            -Uri         'https://marketplace.visualstudio.com/_apis/public/gallery/extensionquery?api-version=7.2-preview.1' `
            -Method      Post `
            -ContentType 'application/json' `
            -Body        $galleryBody `
            -UseBasicParsing
    } catch {
        Write-Warning "  Could not reach VS Marketplace: $_"
        Write-Warning "  Install HeatWave manually from: https://www.firegiant.com/heatwave/"
        $galleryResp = $null
    }

    # Build a lookup: extensionName -> VSIX download URL
    # The marketplace stores the VSIX filename in the Payload.FileName property;
    # use that to match the correct file entry rather than a loose wildcard.
    $extensionMap = @{}
    if ($galleryResp) {
        foreach ($ext in $galleryResp.results[0].extensions) {
            $ver = $ext.versions[0]
            # Prefer the file whose assetType matches the Payload.FileName property value
            $payloadName = ($ver.properties | Where-Object key -eq 'Microsoft.VisualStudio.Services.Payload.FileName').value
            $vsixFile = if ($payloadName) {
                $ver.files | Where-Object { $_.assetType -eq $payloadName } | Select-Object -First 1
            } else {
                $ver.files | Where-Object { $_.assetType -like '*.vsix' } | Select-Object -First 1
            }
            if ($vsixFile) {
                $extensionMap[$ext.extensionName] = $vsixFile.source
            }
        }
    }

    foreach ($vs in $vsInstalls) {
        $vsixInstaller = Join-Path $vs.installationPath 'Common7\IDE\VSIXInstaller.exe'
        if (-not (Test-Path $vsixInstaller)) { continue }

        # Determine VS major version from installationVersion (e.g. "17.x" or "18.x")
        $vsMajor = [int]($vs.installationVersion -split '\.')[0]
        # Dev16 = VS2019 (major 16), Dev17 covers VS2022 and later (major 17+)
        $extName = if ($vsMajor -le 16) { 'FireGiantHeatWaveDev16' } else { 'FireGiantHeatWaveDev17' }

        Write-Host "  Processing $($vs.displayName) (v$($vs.installationVersion)) -> extension: $extName"

        # Check whether HeatWave is already installed for this VS instance.
        # VS stores per-user extensions under:
        #   %LOCALAPPDATA%\Microsoft\VisualStudio\{major}.0_{instanceId}\Extensions\
        # The extension.vsixmanifest <Identity Id> for HeatWave is 'FireGiant.HeatWave'
        # (not the gallery slug). We also accept exit code 1001 from VSIXInstaller
        # as a secondary signal that the extension is already present.
        $instanceId       = $vs.instanceId
        $extensionsRoot   = "$env:LOCALAPPDATA\Microsoft\VisualStudio\${vsMajor}.0_${instanceId}\Extensions"
        $alreadyInstalled = $false
        if (Test-Path $extensionsRoot) {
            $alreadyInstalled = [bool](
                Get-ChildItem "$extensionsRoot\*\extension.vsixmanifest" -ErrorAction SilentlyContinue |
                    Where-Object {
                        $xml = Get-Content $_ -Raw -ErrorAction SilentlyContinue
                        # Match on known HeatWave identity IDs (gallery slug or package Id)
                        $xml -match 'FireGiant\.HeatWave' -or $xml -match 'FireGiantHeatWaveDev1[67]'
                    }
            )
        }

        # Also check the VS installation's own Extensions folder (machine-wide installs)
        if (-not $alreadyInstalled) {
            $vsExtRoot = Join-Path $vs.installationPath 'Common7\IDE\Extensions'
            if (Test-Path $vsExtRoot) {
                $alreadyInstalled = [bool](
                    Get-ChildItem "$vsExtRoot\*\extension.vsixmanifest" -Recurse -ErrorAction SilentlyContinue |
                        Where-Object {
                            $xml = Get-Content $_ -Raw -ErrorAction SilentlyContinue
                            $xml -match 'FireGiant\.HeatWave' -or $xml -match 'FireGiantHeatWaveDev1[67]'
                        }
                )
            }
        }

        if ($alreadyInstalled) {
            Write-Host "    HeatWave already installed - skipping." -ForegroundColor Green
            continue
        }

        # HeatWave is missing - VSIXInstaller cannot run while VS is open.
        # Only check/warn at this point, not before we know installation is needed.
        $runningDevenv = Get-Process -Name 'devenv' -ErrorAction SilentlyContinue
        if ($runningDevenv) {
            Write-Host ""
            Write-Warning "    Visual Studio is currently running."
            Write-Warning "    HeatWave cannot be installed while Visual Studio is open."
            Write-Warning "    Please:"
            Write-Warning "      1. Close Visual Studio completely."
            Write-Warning "      2. Re-run this script from a standalone PowerShell window"
            Write-Warning "         (not the VS integrated terminal or Developer PowerShell)."
            Write-Host ""
            exit 1
        }

        $vsixUrl = $extensionMap[$extName]
        if (-not $vsixUrl) {
            Write-Warning "    No download URL found for $extName - install manually: https://www.firegiant.com/heatwave/"
            continue
        }

        # Use a unique filename each run so a locked leftover from a previous
        # attempt can never block the download.
        $vsixPath = Join-Path $env:TEMP "$extName-$([System.Guid]::NewGuid().ToString('N')).vsix"
        try {
            Write-Host "    Downloading $vsixUrl ..."
            Invoke-WebRequest -Uri $vsixUrl -OutFile $vsixPath -UseBasicParsing
            Write-Host "    Downloaded." -ForegroundColor Green
        } catch {
            Write-Warning "    Download failed: $_ - install manually: https://www.firegiant.com/heatwave/"
            continue
        }

        Write-Host "    Installing HeatWave into $($vs.displayName)..."
        Write-Host "    (A progress window may appear briefly - this is normal)" -ForegroundColor Gray

        $proc = Start-Process -FilePath $vsixInstaller `
                              -ArgumentList "`"$vsixPath`"" `
                              -Wait -PassThru
        Remove-Item $vsixPath -Force -ErrorAction SilentlyContinue

        if ($proc.ExitCode -eq 0 -or $proc.ExitCode -eq 1001) {
            # 0 = success, 1001 = already installed
            Write-Host "    HeatWave installed successfully." -ForegroundColor Green
        } else {
            Write-Warning "    VSIXInstaller exited with code $($proc.ExitCode)."
            Write-Warning "    Try installing manually: https://www.firegiant.com/heatwave/"
        }
    }
}
Write-Host ""

# ---------------------------------------------------------------------------
# 4. Determine PFX path and whether to reuse an existing file
# ---------------------------------------------------------------------------
# Keep developer signing files outside the app-data folder removed by uninstall.
$defaultPfxDir = Join-Path $env:LOCALAPPDATA 'DisplayMagicianDev\Certs'
$pfxPath = Join-Path $defaultPfxDir 'DisplayMagicianCodeSigning.pfx'
$existingPfxPath = $pfxPath
if (-not (Test-Path -LiteralPath $pfxPath -PathType Leaf)) {
    $existingPfxPath = Join-Path $env:LOCALAPPDATA 'DisplayMagician\Certs\DisplayMagicianCodeSigning.pfx'
}

Write-Host "PFX certificate location: $pfxPath"

$pfxExists = Test-Path -LiteralPath $existingPfxPath -PathType Leaf
if ($pfxExists) {
    Write-Host "  An existing PFX was found at $existingPfxPath." -ForegroundColor Yellow
    $reuseInput = Read-Host "  Use the existing PFX? [Y/n]"
    if ([string]::IsNullOrWhiteSpace($reuseInput) -or $reuseInput.Trim() -match '^[Yy]') {
        Write-Host "  Using existing PFX." -ForegroundColor Green
        # $pfxExists stays $true - later steps will skip cert creation and export
    } else {
        Write-Host "  Setup will export a PFX to $pfxPath." -ForegroundColor Yellow
        $pfxExists = $false
    }
} else {
    Write-Host "  No existing PFX found - a new certificate and PFX will be created." -ForegroundColor Green
}
Write-Host ""

# ---------------------------------------------------------------------------
# 5. Choose a secure password (typed hidden, confirmed)
# ---------------------------------------------------------------------------
if ($pfxExists) {
    Write-Host "Enter the password for the existing PFX file."
    Write-Host ""
    $password = Read-Host "  PFX password" -AsSecureString
} else {
    Write-Host "Choose a password to protect the new PFX file."
    Write-Host "  The password will be stored in plain text in the local SigningConfig.props for MSBuild." -ForegroundColor Yellow
    Write-Host ""
    do {
        $password  = Read-Host "  Enter PFX password" -AsSecureString
        $password2 = Read-Host "  Confirm PFX password" -AsSecureString

        $plain1 = [Runtime.InteropServices.Marshal]::PtrToStringAuto(
                      [Runtime.InteropServices.Marshal]::SecureStringToBSTR($password))
        $plain2 = [Runtime.InteropServices.Marshal]::PtrToStringAuto(
                      [Runtime.InteropServices.Marshal]::SecureStringToBSTR($password2))

        if ($plain1 -ne $plain2) {
            Write-Warning "Passwords do not match. Please try again."
        }
    } while ($plain1 -ne $plain2)

    # Clear plain-text copies immediately
    $plain1 = $null
    $plain2 = $null
    [GC]::Collect()
}
Write-Host ""

# ---------------------------------------------------------------------------
# 6. Create the self-signed certificate (if one doesn't already exist)
# ---------------------------------------------------------------------------
$certSubject  = 'CN=AC8F2FDD-977F-4390-B92A-B9CFAEE91973'
$friendlyName = 'Terry MacDonald Code Signing Certificate'

if ($pfxExists) {
    Write-Host "Skipping certificate creation - using existing PFX." -ForegroundColor Green
    # Read the cert from the existing PFX so we have the thumbprint for later steps
    $cert = (Get-PfxData -FilePath $existingPfxPath -Password $password).EndEntityCertificates |
                Select-Object -First 1
    Write-Host "  Thumbprint from existing PFX: $($cert.Thumbprint)" -ForegroundColor Green
} else {
    $existingCert = Get-ChildItem Cert:\CurrentUser\My |
        Where-Object { $_.Subject -eq $certSubject } |
        Sort-Object NotAfter -Descending |
        Select-Object -First 1

    if ($existingCert) {
        Write-Host "Found existing certificate in CurrentUser\My (thumbprint: $($existingCert.Thumbprint))." -ForegroundColor Green
        Write-Host "  Skipping certificate creation - using existing cert."
        $cert = $existingCert
    } else {
        Write-Host "Creating self-signed code-signing certificate ($certSubject)..."
        $cert = New-SelfSignedCertificate `
            -Type Custom `
            -KeyUsage DigitalSignature `
            -CertStoreLocation 'Cert:\CurrentUser\My' `
            -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}') `
            -Subject $certSubject `
            -FriendlyName $friendlyName
        Write-Host "  Created. Thumbprint: $($cert.Thumbprint)" -ForegroundColor Green
    }
}
Write-Host ""

# ---------------------------------------------------------------------------
# 7. Save the PFX in the developer signing directory
# ---------------------------------------------------------------------------
if ($pfxExists -and $existingPfxPath -eq $pfxPath) {
    Write-Host "Skipping PFX export - existing file kept as-is." -ForegroundColor Green
} else {
    $pfxDir = Split-Path $pfxPath -Parent
    if (-not (Test-Path $pfxDir)) {
        try {
            New-Item -Path $pfxDir -ItemType Directory -Force -ErrorAction Stop | Out-Null
        } catch {
            Write-Host ""
            Write-Host "ERROR: Could not create directory '$pfxDir'." -ForegroundColor Red
            exit 1
        }
    }

    if ($pfxExists) {
        Copy-Item -LiteralPath $existingPfxPath -Destination $pfxPath
        Write-Host "Copied the existing PFX to $pfxPath." -ForegroundColor Green
    } else {
        Write-Host "Exporting PFX to $pfxPath ..."
        Export-PfxCertificate `
            -Cert "Cert:\CurrentUser\My\$($cert.Thumbprint)" `
            -FilePath $pfxPath `
            -Password $password | Out-Null
        Write-Host "  Exported." -ForegroundColor Green
    }
}
Write-Host ""

# ---------------------------------------------------------------------------
# 8. Import certificate into LocalMachine\TrustedPeople
# ---------------------------------------------------------------------------
$trustedCertPath = "Cert:\LocalMachine\TrustedPeople\$($cert.Thumbprint)"

if (Test-Path -LiteralPath $trustedCertPath) {
    Write-Host "Certificate already present in LocalMachine\TrustedPeople - skipping import." -ForegroundColor Green
} else {
    Write-Host "Approve the administrator prompt to trust the public signing certificate in LocalMachine\TrustedPeople."
    # Pass only DER certificate bytes to the elevated process, never the PFX or password.
    $publicCert = [Convert]::ToBase64String($cert.RawData)
    $importCommand = @"
`$ErrorActionPreference = 'Stop'
`$certificate = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new([Convert]::FromBase64String('$publicCert'))
`$store = [System.Security.Cryptography.X509Certificates.X509Store]::new('TrustedPeople', 'LocalMachine')
try {
    `$store.Open('ReadWrite')
    `$store.Add(`$certificate)
} finally {
    `$store.Close()
    `$certificate.Dispose()
}
"@
    $encodedCommand = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($importCommand))
    try {
        $import = Start-Process -FilePath "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" `
            -ArgumentList '-NoProfile', '-NonInteractive', '-EncodedCommand', $encodedCommand `
            -Verb RunAs -Wait -PassThru
    } catch {
        throw "Could not start certificate trust setup. Rerun the script and approve the administrator prompt. $($_.Exception.Message)"
    }
    if ($import.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $trustedCertPath)) {
        throw "Could not trust certificate $($cert.Thumbprint) in LocalMachine\TrustedPeople (exit code $($import.ExitCode)). Check administrator permissions and certificate policy."
    }
    Write-Host "  Imported." -ForegroundColor Green
}
Write-Host ""

# ---------------------------------------------------------------------------
# 9. Write SigningConfig.props (plain-text password stored here only)
# ---------------------------------------------------------------------------
$repoRoot       = $PSScriptRoot
$signingProps   = Join-Path $repoRoot 'SigningConfig.props'

# Extract the password string to write into the props file
$plainPassword = [Runtime.InteropServices.Marshal]::PtrToStringAuto(
                     [Runtime.InteropServices.Marshal]::SecureStringToBSTR($password))

$propsContent = @"
<!--
  LOCAL DEVELOPER SIGNING CONFIGURATION
  Generated by prepare_displaymagician.ps1 - DO NOT COMMIT.
  This file is listed in .gitignore.
-->
<Project>
  <PropertyGroup>
    <SigningCertificatePfx>$pfxPath</SigningCertificatePfx>
    <SigningCertificatePassword>$plainPassword</SigningCertificatePassword>
    <!-- Optional: set to a timestamp server URL for production builds, e.g. http://timestamp.digicert.com -->
    <SigningTimestampUrl></SigningTimestampUrl>
  </PropertyGroup>
</Project>
"@

# Overwrite immediately and clear the plain-text variable
$propsContent | Set-Content -Path $signingProps -Encoding UTF8
$plainPassword = $null
[GC]::Collect()

Write-Host "SigningConfig.props written to: $signingProps" -ForegroundColor Green
Write-Host "  (This file is gitignored and will not be committed.)" -ForegroundColor Yellow
Write-Host ""

# ---------------------------------------------------------------------------
# Download the current .NET 10 Desktop Runtime installer and write the exact
# version/filename consumed by the WiX bundle. ASP.NET Core is not bundled.
# ---------------------------------------------------------------------------
$runtimeChannel = '10.0'
$bundlePackagesDir = Join-Path $PSScriptRoot 'DisplayMagicianBundle\Packages'
$temporaryRuntimePath = Join-Path $env:TEMP "windowsdesktop-runtime-$([Guid]::NewGuid().ToString('N')).exe"
$runtimeConfigPath = Join-Path $PSScriptRoot 'DisplayMagicianBundle\RuntimeConfig.props'

try {
    New-Item -ItemType Directory -Force -Path $bundlePackagesDir | Out-Null
    Write-Host "Downloading the current .NET $runtimeChannel Desktop Runtime installer from Microsoft..."
    Invoke-WebRequest `
        -Uri "https://aka.ms/dotnet/$runtimeChannel/windowsdesktop-runtime-win-x64.exe" `
        -OutFile $temporaryRuntimePath `
        -UseBasicParsing

    $runtimeFile = Get-Item -LiteralPath $temporaryRuntimePath
    if ($runtimeFile.Length -lt 5MB) {
        throw "The downloaded .NET Desktop Runtime installer is unexpectedly small: $($runtimeFile.Length) bytes."
    }

    $runtimeSignature = Get-AuthenticodeSignature -FilePath $temporaryRuntimePath
    if ($runtimeSignature.Status -ne 'Valid') {
        throw "The downloaded .NET Desktop Runtime installer has an invalid Authenticode signature: $($runtimeSignature.Status)."
    }

    $productVersion = $runtimeFile.VersionInfo.ProductVersion
    if ($productVersion -notmatch '^(?<version>\d+\.\d+\.\d+)') {
        throw "Could not determine the .NET Desktop Runtime version from '$productVersion'."
    }

    $runtimeVersion = $Matches.version
    $runtimeFilename = "windowsdesktop-runtime-$runtimeVersion-win-x64.exe"
    $runtimeDestination = Join-Path $bundlePackagesDir $runtimeFilename

    Get-ChildItem `
        -LiteralPath $bundlePackagesDir `
        -Filter 'windowsdesktop-runtime-10.0.*-win-x64.exe' `
        -File `
        -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -ne $runtimeDestination } |
        Remove-Item -Force

    Move-Item -LiteralPath $temporaryRuntimePath -Destination $runtimeDestination -Force

    @"
<Project>
  <PropertyGroup>
    <DotNetDesktopRuntimeVersion>$runtimeVersion</DotNetDesktopRuntimeVersion>
    <DotNetDesktopRuntimeFilename>$runtimeFilename</DotNetDesktopRuntimeFilename>
  </PropertyGroup>
</Project>
"@ | Set-Content -LiteralPath $runtimeConfigPath -Encoding UTF8

    Write-Host "  .NET Desktop Runtime $runtimeVersion is ready: $runtimeDestination" -ForegroundColor Green
    Write-Host "  Bundle runtime configuration written: $runtimeConfigPath" -ForegroundColor Green
}
catch {
    Remove-Item -LiteralPath $temporaryRuntimePath -Force -ErrorAction SilentlyContinue
    throw
}
Write-Host ""

# ---------------------------------------------------------------------------
# Done
# ---------------------------------------------------------------------------
Write-Host "=== Setup complete ===" -ForegroundColor Cyan
Write-Host ""
Write-Host "You can now build DisplayMagicianPackage or DisplayMagicianBundle in Visual Studio"
Write-Host "and the MSIX identity package will be packed and signed automatically."
Write-Host ""
Write-Host "Tools installed:" -ForegroundColor White
Write-Host "  Windows SDK x64 packaging tools ($windowsSdkBin)"
Write-Host "  WiX Toolset v$requiredWixVersion (dotnet global tool)"
Write-Host "  ImageMagick $imageMagickVersion portable ($imageMagickToolDir)"
Write-Host "  HeatWave VS extension (.wixproj support in Visual Studio)"
Write-Host "  Microsoft.Build.NoTargets SDK (DisplayMagicianIdentityPkg NuGet restore)"
Write-Host "  .NET $runtimeVersion Desktop Runtime installer (DisplayMagicianBundle\Packages\)"
Write-Host ""
Write-Host "Files created/updated:" -ForegroundColor White
Write-Host "  $pfxPath"
Write-Host "  $signingProps"
Write-Host "  $runtimeConfigPath"
Write-Host ""
Write-Host "REMINDER: Keep your PFX file safe. If you lose it you will need to re-run" -ForegroundColor Yellow
Write-Host "this script and reinstall your application on all test machines." -ForegroundColor Yellow
Write-Host ""
