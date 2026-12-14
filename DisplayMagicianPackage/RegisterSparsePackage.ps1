param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('Register', 'Unregister', 'SaveRollbackState', 'RestoreRollbackState')]
    [string] $Action,
    [string] $MsixPath,
    [string] $ExternalLocation,
    [guid] $RollbackStateKey,
    [Parameter(Mandatory = $true)]
    [string] $PackageName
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

        Get-AppxPackage -Name $PackageName | Remove-AppxPackage -ErrorAction Stop
        Add-AppxPackage -Path $MsixPath -ExternalLocation $ExternalLocation -ErrorAction Stop
    }
}

try {
    if ($Action -in 'SaveRollbackState', 'RestoreRollbackState') {
        if ($RollbackStateKey -eq [guid]::Empty) {
            throw 'The rollback action requires the MSI product code.'
        }
        $rollbackStatePath = Join-Path ([IO.Path]::GetTempPath()) ("DisplayMagicianIdentity$RollbackStateKey.json")
    }

    switch ($Action) {
        'Register' {
            Register-IdentityPackage
        }
        'Unregister' {
            Get-AppxPackage -Name $PackageName | Remove-AppxPackage -ErrorAction Stop
        }
        'SaveRollbackState' {
            $registered = @(Get-AppxPackage -Name $PackageName | Select-Object -ExpandProperty PackageFullName)
            @{ PackageFullNames = $registered } | ConvertTo-Json | Set-Content -LiteralPath $rollbackStatePath -Encoding UTF8
        }
        'RestoreRollbackState' {
            if (Test-Path -LiteralPath $rollbackStatePath) {
                $state = Get-Content -LiteralPath $rollbackStatePath -Raw | ConvertFrom-Json
                if ($null -eq $state.PackageFullNames) {
                    throw 'The saved package identity state is missing its package list.'
                }
                $previouslyRegistered = $state.PackageFullNames
                $currentlyRegistered = @(Get-AppxPackage -Name $PackageName)
                $currentlyRegistered | Where-Object { $_.PackageFullName -notin $previouslyRegistered } | Remove-AppxPackage -ErrorAction Stop
                if ($previouslyRegistered | Where-Object { $_ -notin $currentlyRegistered.PackageFullName }) {
                    Register-IdentityPackage
                }
                Remove-Item -LiteralPath $rollbackStatePath -Force
            }
        }
    }
}
catch {
    Write-Error $_ -ErrorAction Continue
    exit 1
}
