#Requires -Version 5.1
<#
.SYNOPSIS
    Opens a disposable Windows Sandbox for testing a local DisplayMagician v3 installer.

.PARAMETER Configuration
    Selects the newest versioned v3 setup EXE in the Release or Debug x64 output.

.PARAMETER InstallerPath
    Selects a specific local v3 setup EXE. Use the sparse MSIX from the same developer signing setup.

.PARAMETER ManualInstall
    Stages the v3 installer on the Sandbox desktop so an older build can be installed first.

.PARAMETER NoLaunch
    Generates the configuration and stages its files without starting Windows Sandbox.
#>
[CmdletBinding(DefaultParameterSetName = 'BuildOutput')]
param(
    [Parameter(ParameterSetName = 'BuildOutput')]
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release',

    [Parameter(Mandatory = $true, ParameterSetName = 'ExplicitInstaller')]
    [string] $InstallerPath,

    [switch] $ManualInstall,
    [switch] $NoLaunch
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$installerPattern = '^DisplayMagicianSetup_v3\.\d+\.\d+\.\d+\.exe$'

if ($PSCmdlet.ParameterSetName -eq 'ExplicitInstaller') {
    $installer = Get-Item -LiteralPath $InstallerPath
}
else {
    $bundleDirectory = Join-Path $repoRoot "DisplayMagicianBundle\bin\x64\$Configuration"
    $installer = $null
    if (Test-Path -LiteralPath $bundleDirectory -PathType Container) {
        $installer = Get-ChildItem -LiteralPath $bundleDirectory -Filter 'DisplayMagicianSetup_v3*.exe' -File |
            Where-Object Name -Match $installerPattern |
            Sort-Object -Property LastWriteTimeUtc, Name -Descending |
            Select-Object -First 1
    }
    if ($null -eq $installer) {
        throw "No v3 setup EXE was found in '$bundleDirectory'. Run build_displaymagician.ps1 -Configuration $Configuration -Platform x64 first."
    }
}

if ($installer.PSIsContainer -or $installer.Name -notmatch $installerPattern) {
    throw "Select a versioned DisplayMagician v3 setup EXE. Received '$($installer.FullName)'."
}

$msixPath = Join-Path $repoRoot 'DisplayMagicianPackage\Packages\DisplayMagicianIdentityPkg.msix'
if (-not (Test-Path -LiteralPath $msixPath -PathType Leaf)) {
    throw 'The local sparse MSIX is missing. Build the local installer before starting Windows Sandbox.'
}

$signature = Get-AuthenticodeSignature -LiteralPath $msixPath
if ($signature.Status -ne 'Valid' -or $null -eq $signature.SignerCertificate) {
    throw "The local sparse MSIX needs a valid developer signature (current status: $($signature.Status)). Run prepare_displaymagician.ps1 and build again."
}

if (-not $NoLaunch) {
    $sandboxClient = Get-Command WindowsSandbox.exe -CommandType Application -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($null -eq $sandboxClient) {
        throw 'Windows Sandbox is unavailable. Enable Windows Sandbox in Windows Features and restart if prompted.'
    }
}

$runDirectory = Join-Path $PSScriptRoot "Generated\$([Guid]::NewGuid().ToString('N'))"
$stagingDirectory = Join-Path $runDirectory 'Input'
New-Item -ItemType Directory -Path $stagingDirectory -Force | Out-Null
Copy-Item -LiteralPath $installer.FullName -Destination $stagingDirectory
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Scripts\Start-DisplayMagicianSandbox.ps1') -Destination $stagingDirectory

# Export only the public leaf certificate from the local MSIX signature.
$publicCertificate = $signature.SignerCertificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert)
[IO.File]::WriteAllBytes((Join-Path $stagingDirectory 'DisplayMagicianTest.cer'), $publicCertificate)

$manualSwitch = if ($ManualInstall) { ' -ManualInstall' } else { '' }
$guestCommand = 'powershell.exe -NoLogo -NoProfile -NoExit -ExecutionPolicy Bypass -File C:\DisplayMagician\Input\Start-DisplayMagicianSandbox.ps1 -InstallerName "{0}"{1}' -f $installer.Name, $manualSwitch
$hostFolder = [System.Security.SecurityElement]::Escape($stagingDirectory)
$logonCommand = [System.Security.SecurityElement]::Escape($guestCommand)
$configurationPath = Join-Path $runDirectory 'DisplayMagician-v3.wsb'

$configurationXml = @"
<Configuration>
  <VGpu>Disable</VGpu>
  <Networking>Enable</Networking>
  <MappedFolders>
    <MappedFolder>
      <HostFolder>$hostFolder</HostFolder>
      <SandboxFolder>C:\DisplayMagician\Input</SandboxFolder>
      <ReadOnly>true</ReadOnly>
    </MappedFolder>
  </MappedFolders>
  <LogonCommand>
    <Command>$logonCommand</Command>
  </LogonCommand>
</Configuration>
"@
[IO.File]::WriteAllText($configurationPath, $configurationXml, [Text.UTF8Encoding]::new($true))

Write-Host "Staged $($installer.Name) for Windows Sandbox."
if (-not $NoLaunch) {
    Start-Process -FilePath $sandboxClient.Path -ArgumentList ('"{0}"' -f $configurationPath) -WindowStyle Normal
}

Write-Output $configurationPath
