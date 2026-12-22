[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Path,
    [Parameter(Mandatory)]
    [string] $Artifact,
    [Parameter(Mandatory, ParameterSetName = 'SignPath')]
    [string] $ExpectedPublisher,
    [Parameter(Mandatory, ParameterSetName = 'Runtime')]
    [switch] $MicrosoftRuntime
)

$ErrorActionPreference = 'Stop'
Write-Host "Verifying the signature, publisher and timestamp for $Artifact ($Path)."
$signature = Get-AuthenticodeSignature -LiteralPath $Path
if ($signature.Status -ne 'Valid') {
    throw "$Artifact failed Authenticode verification ($($signature.Status)). $($signature.StatusMessage)"
}

$publisher = $signature.SignerCertificate.Subject
if ($MicrosoftRuntime) {
    if ($publisher -notmatch 'Microsoft Corporation') {
        throw "Unexpected Microsoft runtime publisher '$publisher'."
    }
} elseif ($publisher -cne $ExpectedPublisher) {
    throw "Unexpected publisher '$publisher' for $Artifact. Expected '$ExpectedPublisher'."
}

$sdkBin = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
$signTool = Get-ChildItem -Path "$sdkBin\10.*\x64\signtool.exe" -File |
    Sort-Object { [version]$_.Directory.Parent.Name } -Descending |
    Select-Object -First 1
if (-not $signTool) {
    throw "Windows SDK SignTool was not found under $sdkBin. Cannot verify the timestamp for $Artifact."
}

# /pa uses Authenticode policy. /tw makes a missing timestamp a warning (exit 2).
# Require a clean result so an untimestamped release cannot be published.
& $signTool.FullName verify /pa /tw /v $Path
if ($LASTEXITCODE -ne 0) {
    throw "SignTool signature or timestamp verification failed for $Artifact (exit $LASTEXITCODE)."
}
Write-Host "Verified the signature and timestamp for $Artifact. Publisher '$publisher'."
