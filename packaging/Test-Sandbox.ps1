param([switch]$Upgrade)
$ErrorActionPreference = 'Stop'
if ($env:USERNAME -ne 'WDAGUtilityAccount') { throw 'Run this test only inside Windows Sandbox.' }
$install = Join-Path $env:LOCALAPPDATA 'Programs\Glaze Shell'
$start = Join-Path ([Environment]::GetFolderPath('Programs')) 'Glaze Shell.lnk'
$login = Join-Path ([Environment]::GetFolderPath('Startup')) 'Glaze Shell (Startup).lnk'
$preferences = 'HKCU:\Software\GlazeShell\Preferences'
foreach ($path in $install,$start,$login,$preferences,'HKCU:\Software\GlazeShell\Setup') {
    if (Test-Path -LiteralPath $path) { throw "Expected a clean profile: $path" }
}
function Find-PackageFile([string]$folder) {
    $directory = Join-Path $PSScriptRoot $folder
    $items = @(Get-ChildItem -LiteralPath $directory -Filter 'GlazeShell-*-win-x64.msi' -File)
    if ($items.Count -ne 1) { throw "Expected exactly one MSI in $directory" }
    $msi = $items[0]
    $hash = (Get-FileHash -LiteralPath $msi.FullName -Algorithm SHA256).Hash
    if ("$hash  $($msi.Name)" -notin (Get-Content -LiteralPath (Join-Path $directory 'SHA256SUMS.txt'))) {
        throw 'Package checksum mismatch'
    }
    return $msi.FullName
}
function Invoke-PackageTest([string]$operation, [string]$file) {
    $log = Join-Path $env:TEMP ("glaze-" + [guid]::NewGuid() + ".log")
    $process = Start-Process -FilePath "$env:SystemRoot\System32\msiexec.exe" -WindowStyle Hidden -Wait -PassThru -ArgumentList "$operation ""$file"" /qn /norestart /l*v ""$log"""
    if ($process.ExitCode -ne 0) { throw "MSI returned $($process.ExitCode), see $log" }
}
$candidate = Find-PackageFile 'candidate'
$installed = $null
try {
    if ($Upgrade) {
        $prior = Find-PackageFile 'previous'
        Invoke-PackageTest '/i' $prior
        $installed = $prior
        if (!(Test-Path -LiteralPath "$install\GlazeLauncher.exe")) { throw 'Earlier version was not installed' }
        New-Item -Path $preferences -Force | Out-Null
        New-ItemProperty -Path $preferences -Name DisableStartup -Value 'yes' -PropertyType String -Force | Out-Null
    }
    Invoke-PackageTest '/i' $candidate
    $installed = $candidate
    $version = (Get-Item -LiteralPath "$install\GlazeShell.exe").VersionInfo.FileVersion
    if ("GlazeShell-$($version -replace '\.0$','')-win-x64.msi" -ne (Split-Path $candidate -Leaf)) { throw "Unexpected version $version" }
    $shell = New-Object -ComObject WScript.Shell
    if (!(Test-Path -LiteralPath $start) -or $shell.CreateShortcut($start).TargetPath -ne "$install\GlazeLauncher.exe") { throw 'Broken launcher shortcut' }
    if ($Upgrade) {
        if (Test-Path -LiteralPath $login) { throw 'Startup preference was ignored' }
    } else {
        if (!(Test-Path -LiteralPath $login)) { throw 'Missing startup shortcut' }
        $entry = $shell.CreateShortcut($login)
        if ($entry.TargetPath -ne "$install\GlazeShell.exe" -or $entry.Arguments -ne '--login') { throw 'Invalid startup shortcut' }
    }
}
finally {
    if ($installed) { Invoke-PackageTest '/x' $installed }
}
foreach ($path in $login,$start,"$install\GlazeShell.exe","$install\GlazeLauncher.exe") {
    if (Test-Path -LiteralPath $path) { throw "Uninstall left $path" }
}
"MSI checks passed ($version)"
