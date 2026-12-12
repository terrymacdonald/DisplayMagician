
<#
.SYNOPSIS
    DisplayMagician v3 - Test Build Installer

.DESCRIPTION
    This script helps beta testers install development and test
    versions of DisplayMagician v3.

    DisplayMagician test builds are digitally signed using a
    SignPath test certificate rather than a production certificate.

    Windows does not automatically trust the SignPath test
    certificate, so it must be installed before the installer
    signature can be validated successfully.

    WHAT THIS SCRIPT DOES
    ---------------------
    1. Explains the installation process and asks whether to continue.
    2. Checks for Administrator privileges.
    3. Locates the SignPath test certificate.
    4. Automatically finds the DisplayMagician installer EXE.
    5. Verifies the certificate's SHA-256 fingerprint.
    6. Confirms the installer was signed with that certificate.
    7. Explains the security implications and requests permission.
    8. Installs the certificate into the Windows Trusted Root store.
    9. Verifies the installer signature.
   10. Launches the WiX installer.

    IMPORTANT SECURITY INFORMATION
    ------------------------------
    Installing a test certificate into Trusted Root Certification
    Authorities makes it a trusted root on your computer.

    Only run this script if you obtained it from the official
    DisplayMagician project or a trusted project maintainer.

    Remove the certificate when you no longer need to install
    DisplayMagician test builds.

    This script does not disable Windows Defender, SmartScreen,
    User Account Control (UAC), or other Windows security features.

.NOTES
    Project:       DisplayMagician
    Version:       3.x Test Builds
    Requirements:  Windows 10 or Windows 11
                   Windows PowerShell 5.1 or later
                   Administrator privileges

    Required files in the same directory:
      - DisplayMagician-Test.cer
      - DisplayMagician test installer EXE

    This script is intended for beta testing only.
#>

$ErrorActionPreference = "Stop"

# ============================================================
# CONFIGURATION
# ============================================================

$CertificateFileName = "DisplayMagician-Test.cer"

# IMPORTANT:
# Replace this with the actual SHA-256 fingerprint of the DER
# encoded SignPath test certificate before distributing.
$ExpectedCertificateSHA256 = "REPLACE_WITH_CERTIFICATE_SHA256"

# Automatically find the WiX installer.
# Adjust this pattern if your filename is different.
$InstallerPattern = "DisplayMagician*.exe"

# ============================================================
# HELPER FUNCTIONS
# ============================================================

function Write-Step {
    param([string]$Message)

    Write-Host ""
    Write-Host ">> $Message" -ForegroundColor Cyan
}

function Write-Success {
    param([string]$Message)

    Write-Host "[OK] $Message" -ForegroundColor Green
}

function Write-Failure {
    param([string]$Message)

    Write-Host ""
    Write-Host "[ERROR] $Message" -ForegroundColor Red
}

function Get-CertificateSHA256 {
    param(
        [System.Security.Cryptography.X509Certificates.X509Certificate2]
        $Certificate
    )

    $sha256 = [System.Security.Cryptography.SHA256]::Create()

    try {
        $hash = $sha256.ComputeHash($Certificate.RawData)
        return [BitConverter]::ToString($hash).Replace("-", "")
    }
    finally {
        $sha256.Dispose()
    }
}

# ============================================================
# DISPLAY WELCOME SCREEN
# ============================================================

Clear-Host

Write-Host ""
Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "           DisplayMagician v3 Test Build Installer" -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan
Write-Host ""
Write-Host "Welcome to the DisplayMagician test build installer."
Write-Host ""
Write-Host "You are installing a TEST version of DisplayMagician." -ForegroundColor Yellow
Write-Host ""
Write-Host "Test builds may contain unfinished features, bugs, or"
Write-Host "unexpected behaviour."
Write-Host ""
Write-Host "This script will:"
Write-Host "  1. Check the SignPath test certificate"
Write-Host "  2. Ask permission to trust the certificate"
Write-Host "  3. Verify the DisplayMagician installer signature"
Write-Host "  4. Launch the DisplayMagician setup program"
Write-Host ""
Write-Host "------------------------------------------------------------"
Write-Host ""
Write-Host "IMPORTANT SECURITY INFORMATION" -ForegroundColor Yellow
Write-Host ""
Write-Host "This test build uses a SignPath test certificate that"
Write-Host "Windows does not automatically trust."
Write-Host ""
Write-Host "To install this test build, you will be asked to trust"
Write-Host "the certificate on your computer."
Write-Host ""
Write-Host "Only continue if you obtained these files from a trusted"
Write-Host "DisplayMagician project source."
Write-Host ""
Write-Host "------------------------------------------------------------"
Write-Host ""

# ============================================================
# USER CONFIRMATION
# ============================================================

Write-Host "Do you want to continue with the DisplayMagician test build?"
Write-Host ""

$Continue = Read-Host "Continue? (Y/N)"

if ($Continue -notmatch '^[Yy]$') {
    Write-Host ""
    Write-Host "Installation cancelled by user." -ForegroundColor Yellow
    Write-Host ""
    Read-Host "Press Enter to close"
    exit 0
}

Write-Host ""
Write-Host "Continuing with DisplayMagician installation..." -ForegroundColor Green

# ============================================================
# MAIN INSTALLATION
# ============================================================

try {

    # --------------------------------------------------------
    # STEP 1: Check administrator privileges
    # --------------------------------------------------------

    Write-Step "Checking Administrator privileges..."

    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()

    $principal = New-Object Security.Principal.WindowsPrincipal(
        $identity
    )

    $isAdmin = $principal.IsInRole(
        [Security.Principal.WindowsBuiltInRole]::Administrator
    )

    if (-not $isAdmin) {
        throw @"
Administrator privileges are required.

Please open Windows PowerShell as Administrator,
navigate to the extracted test build folder, and run:

.\DisplayMagician-Test-Build-Installer.ps1
"@
    }

    Write-Success "Running with Administrator privileges."

    # --------------------------------------------------------
    # STEP 2: Locate the certificate
    # --------------------------------------------------------

    Write-Step "Locating the SignPath test certificate..."

    $CertificatePath = Join-Path `
        $PSScriptRoot `
        $CertificateFileName

    if (-not (Test-Path -LiteralPath $CertificatePath -PathType Leaf)) {
        throw "Certificate file not found: $CertificateFileName"
    }

    $Certificate = New-Object `
        System.Security.Cryptography.X509Certificates.X509Certificate2(
            $CertificatePath
        )

    Write-Success "Certificate found."

    # --------------------------------------------------------
    # STEP 3: Verify certificate fingerprint
    # --------------------------------------------------------

    Write-Step "Checking certificate identity..."

    $ExpectedCertificateSHA256 = (
        $ExpectedCertificateSHA256 -replace "[^a-fA-F0-9]", ""
    ).ToUpperInvariant()

    if ($ExpectedCertificateSHA256.Length -ne 64) {
        throw @"
The expected certificate SHA-256 fingerprint is not configured.

The script maintainer must configure the correct fingerprint
before distributing this installer.
"@
    }

    $ActualCertificateSHA256 = Get-CertificateSHA256 `
        -Certificate $Certificate

    if ($ActualCertificateSHA256 -ne $ExpectedCertificateSHA256) {
        throw @"
Certificate fingerprint mismatch!

Expected: $ExpectedCertificateSHA256
Actual:   $ActualCertificateSHA256

The certificate may be incorrect or modified.
Installation has been cancelled.
"@
    }

    Write-Success "Certificate fingerprint verified."

    Write-Host ""
    Write-Host "Certificate details:"
    Write-Host "  Subject: $($Certificate.Subject)"
    Write-Host "  Issuer:  $($Certificate.Issuer)"
    Write-Host "  Expires: $($Certificate.NotAfter)"
    Write-Host "  SHA256:  $ActualCertificateSHA256"

    # --------------------------------------------------------
    # STEP 4: Locate installer
    # --------------------------------------------------------

    Write-Step "Searching for DisplayMagician installer..."

    $Installers = @(
        Get-ChildItem `
            -LiteralPath $PSScriptRoot `
            -Filter $InstallerPattern `
            -File |
        Where-Object {
            $_.Extension -ieq ".exe"
        }
    )

    if ($Installers.Count -eq 0) {
        throw @"
No DisplayMagician installer EXE was found.

Place the WiX bootstrapper EXE in the same folder as this script.
"@
    }

    if ($Installers.Count -gt 1) {
        Write-Host ""
        Write-Host "Multiple installers were found:" -ForegroundColor Yellow

        foreach ($Installer in $Installers) {
            Write-Host "  $($Installer.Name)"
        }

        throw "Please keep only one DisplayMagician installer EXE in this folder."
    }

    $Installer = $Installers[0]

    Write-Success "Found installer: $($Installer.Name)"

    # --------------------------------------------------------
    # STEP 5: Check installer certificate
    # --------------------------------------------------------

    Write-Step "Checking installer digital signature..."

    $Signature = Get-AuthenticodeSignature `
        -LiteralPath $Installer.FullName

    if ($Signature.Status -eq "NotSigned" -or
        $null -eq $Signature.SignerCertificate) {

        throw "The DisplayMagician installer is not digitally signed."
    }

    # Compare signer certificate identities.
    # The certificate thumbprint is a SHA-1 identifier, not
    # the algorithm used to verify the file signature.

    if ($Signature.SignerCertificate.Thumbprint -ne
        $Certificate.Thumbprint) {

        throw @"
The installer was not signed with the expected test certificate.

Installation cancelled to prevent running an unexpected installer.
"@
    }

    Write-Success "Installer uses the expected SignPath test certificate."

    # --------------------------------------------------------
    # STEP 6: Request permission
    # --------------------------------------------------------

    Write-Step "Certificate trust permission"

    $TrustedCertificate = Get-ChildItem `
        Cert:\LocalMachine\Root |
        Where-Object {
            $_.Thumbprint -eq $Certificate.Thumbprint
        }

    if (-not $TrustedCertificate) {

        Write-Host ""
        Write-Host "IMPORTANT SECURITY INFORMATION" -ForegroundColor Yellow
        Write-Host "------------------------------------------------------------"
        Write-Host ""
        Write-Host "Windows does not currently trust this test certificate."
        Write-Host ""
        Write-Host "To install this test build, the certificate must be added"
        Write-Host "to Windows Trusted Root Certification Authorities."
        Write-Host ""
        Write-Host "This grants system-wide trust to this certificate."
        Write-Host ""
        Write-Host "Only proceed if you trust the DisplayMagician project"
        Write-Host "and have independently checked the certificate fingerprint."
        Write-Host ""
        Write-Host "You should remove this certificate when testing ends."
        Write-Host ""
        Write-Host "------------------------------------------------------------"
        Write-Host ""

        $Confirmation = Read-Host `
            "Type TRUST to approve certificate installation"

        if ($Confirmation -cne "TRUST") {
            throw "Certificate installation declined by user."
        }

        # ----------------------------------------------------
        # STEP 7: Install certificate
        # ----------------------------------------------------

        Write-Step "Installing SignPath test certificate..."

        Import-Certificate `
            -FilePath $CertificatePath `
            -CertStoreLocation "Cert:\LocalMachine\Root" |
            Out-Null

        Write-Success "Test certificate installed successfully."
    }
    else {
        Write-Success "Test certificate is already trusted."
    }

    # --------------------------------------------------------
    # STEP 8: Verify installer signature
    # --------------------------------------------------------

    Write-Step "Verifying installer signature..."

    $Signature = Get-AuthenticodeSignature `
        -LiteralPath $Installer.FullName

    if ($Signature.Status -ne "Valid") {

        throw @"
Installer signature verification failed.

Signature status: $($Signature.Status)

The installer will not be launched.
"@
    }

    Write-Success "Installer digital signature is valid."

    # --------------------------------------------------------
    # STEP 9: Launch installer
    # --------------------------------------------------------

    Write-Step "Launching DisplayMagician setup..."

    Write-Host ""
    Write-Host "Installer: $($Installer.Name)"
    Write-Host ""
    Write-Host "The standard DisplayMagician installation wizard"
    Write-Host "will now open."
    Write-Host ""

    $Process = Start-Process `
        -FilePath $Installer.FullName `
        -WorkingDirectory $PSScriptRoot `
        -Wait `
        -PassThru

    # --------------------------------------------------------
    # STEP 10: Check installation result
    # --------------------------------------------------------

    Write-Host ""

    switch ($Process.ExitCode) {

        0 {
            Write-Success "DisplayMagician installation completed successfully!"
        }

        3010 {
            Write-Success "DisplayMagician installation completed."
            Write-Host "A Windows restart is required." -ForegroundColor Yellow
        }

        1641 {
            Write-Success "Installation initiated a Windows restart."
        }

        1602 {
            Write-Host "Installation was cancelled." -ForegroundColor Yellow
        }

        default {
            throw "Installer exited with error code $($Process.ExitCode)."
        }
    }

    Write-Host ""
    Write-Host "============================================================" -ForegroundColor Green
    Write-Host "           DisplayMagician Test Setup Finished" -ForegroundColor Green
    Write-Host "============================================================" -ForegroundColor Green
    Write-Host ""
    Write-Host "Thank you for helping test DisplayMagician!"
    Write-Host ""
    Write-Host "Remember to remove the SignPath test certificate"
    Write-Host "when you no longer need to install test builds."
    Write-Host ""
}
catch {

    Write-Failure $_.Exception.Message

    Write-Host ""
    Write-Host "Installation did not complete successfully."
    Write-Host ""

}
finally {

    Write-Host ""
    Read-Host "Press Enter to close"
}
