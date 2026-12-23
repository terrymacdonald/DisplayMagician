#Requires -Version 5.1
# Return only the newest complete x64 SDK tool directory, or no output if setup is needed.
$ErrorActionPreference = 'Stop'
$roots = foreach ($view in 'Registry32', 'Registry64') {
    $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine', $view)
    try {
        $key = $base.OpenSubKey('SOFTWARE\Microsoft\Windows Kits\Installed Roots')
        if ($key) {
            try {
                $key.GetValue('KitsRoot10')
            } finally {
                $key.Dispose()
            }
        }
    } finally {
        $base.Dispose()
    }
}

$versions = foreach ($root in ($roots | Where-Object { $_ } | Sort-Object -Unique)) {
    $bin = Join-Path $root 'bin'
    if (Test-Path -LiteralPath $bin -PathType Container) {
        Get-ChildItem -LiteralPath $bin -Directory -Filter '10.*' |
            Where-Object { $_.Name -match '^10\.\d+\.\d+\.\d+$' }
    }
}

foreach ($version in ($versions | Sort-Object { [version]$_.Name } -Descending)) {
    $tools = Join-Path $version.FullName 'x64'
    if ((Test-Path -LiteralPath "$tools\makeappx.exe" -PathType Leaf) -and
        (Test-Path -LiteralPath "$tools\makepri.exe" -PathType Leaf) -and
        (Test-Path -LiteralPath "$tools\signtool.exe" -PathType Leaf)) {
        return $tools
    }
}
