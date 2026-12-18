param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('Register', 'Unregister', 'SaveRollbackState', 'RestoreRollbackState')]
    [string] $Action,
    [string] $MsixPath,
    [string] $ExternalLocation,
    [Parameter(Mandatory = $true)]
    [string] $PackageName,
    [guid] $RollbackStateKey = [guid]::Empty
)

$ErrorActionPreference = 'Stop'

function Register-IdentityPackage {

    try {
        Add-AppxPackage -Path $MsixPath -ExternalLocation $ExternalLocation -ErrorAction Stop
    }
    catch {
        if (('{0:X8}' -f $_.Exception.HResult) -ne '80073CFB') {
            throw
        }

        Get-AppxPackage -Name $PackageName | Remove-AppxPackage -ErrorAction SilentlyContinue
        Add-AppxPackage -Path $MsixPath -ExternalLocation $ExternalLocation -ErrorAction Stop
    }
}

try {
    if ($Action -in 'SaveRollbackState', 'RestoreRollbackState') {
        if ($RollbackStateKey -eq [guid]::Empty) {
            throw 'An MSI product code is required for identity rollback.'
        }
        $statePath = Join-Path ([IO.Path]::GetTempPath()) "DisplayMagicianIdentity-$($RollbackStateKey.ToString('D')).json"
    }

    switch ($Action) {
        'Register' {
            Register-IdentityPackage
        }
        'Unregister' {
            Get-AppxPackage -Name $PackageName | Remove-AppxPackage -ErrorAction Stop
        }
        'SaveRollbackState' {
            if (Test-Path -LiteralPath $statePath) {
                Remove-Item -LiteralPath $statePath -Force
            }
            $state = @{
                PackageFullNames = @(Get-AppxPackage -Name $PackageName | Select-Object -ExpandProperty PackageFullName)
            }
            $temporaryPath = "$statePath.$([guid]::NewGuid().ToString('N')).tmp"
            try {
                $state | ConvertTo-Json -Compress | Set-Content -LiteralPath $temporaryPath -Encoding UTF8
                Move-Item -LiteralPath $temporaryPath -Destination $statePath
            }
            finally {
                if (Test-Path -LiteralPath $temporaryPath) {
                    Remove-Item -LiteralPath $temporaryPath -Force
                }
            }
        }
        'RestoreRollbackState' {
            # MSI can roll back before the snapshot has been written.
            if (-not (Test-Path -LiteralPath $statePath)) { break }

            $state = Get-Content -Raw -LiteralPath $statePath | ConvertFrom-Json
            if ($null -eq $state.PackageFullNames -or $state.PackageFullNames -isnot [array]) {
                throw 'The saved identity package state is invalid.'
            }
            $originalNames = $state.PackageFullNames
            Get-AppxPackage -Name $PackageName |
                Where-Object { $_.PackageFullName -notin $originalNames } |
                Remove-AppxPackage -ErrorAction Stop

            $currentNames = @(Get-AppxPackage -Name $PackageName | Select-Object -ExpandProperty PackageFullName)
            if (@($originalNames | Where-Object { $_ -notin $currentNames }).Count -gt 0) {
                Register-IdentityPackage
            }
            $currentNames = @(Get-AppxPackage -Name $PackageName | Select-Object -ExpandProperty PackageFullName)
            if (@($originalNames | Where-Object { $_ -notin $currentNames }).Count -gt 0 -or
                @($currentNames | Where-Object { $_ -notin $originalNames }).Count -gt 0) {
                throw 'Identity rollback could not restore the original package registration.'
            }
            Remove-Item -LiteralPath $statePath -Force
        }
    }
}
catch {
    Write-Error $_ -ErrorAction Continue
    exit 1
}
