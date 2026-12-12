#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^DisplayMagicianSetup_v3\.\d+\.\d+\.\d+\.exe$')]
    [string] $InstallerName,

    [switch] $ManualInstall
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$installerPath = Join-Path $PSScriptRoot $InstallerName
$certificatePath = Join-Path $PSScriptRoot 'DisplayMagicianTest.cer'
foreach ($requiredPath in @($installerPath, $certificatePath)) {
    if (-not (Test-Path -LiteralPath $requiredPath -PathType Leaf)) {
        throw "The mapped sandbox file is missing: $requiredPath"
    }
}

Write-Host 'Trusting the local developer signing certificate in Windows Sandbox...'
Import-Certificate -FilePath $certificatePath -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople' | Out-Null

# Burn may reacquire its source during setup. Run it from writable guest storage.
$guestInstaller = Join-Path ([Environment]::GetFolderPath('Desktop')) $InstallerName
Copy-Item -LiteralPath $installerPath -Destination $guestInstaller
Write-Host "Installer ready on the Sandbox desktop: $InstallerName"

if (-not $ManualInstall) {
    Start-Process -FilePath $guestInstaller -WorkingDirectory (Split-Path -Parent $guestInstaller)
}
