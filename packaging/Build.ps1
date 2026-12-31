param([switch]$PackageOnly, [switch]$Offline, [switch]$Candidate)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot)
try {
    function Confirm-ExitCode {
        if ($LASTEXITCODE) { throw "Сбой инструмента ($LASTEXITCODE)" }
    }
    $version = ([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version | Where-Object { $_ }
    $dist = 'artifacts\rc-publish'
    $release = if ($Candidate) { 'artifacts\candidate' } else { 'artifacts\release' }
    New-Item -ItemType Directory -Force $release | Out-Null
    if (!$PackageOnly) {
        & pwsh -NoProfile -File src/GlazeShell.TaskManager/build.ps1
        Confirm-ExitCode
        if (Test-Path $dist) { Move-Item -LiteralPath $dist -Destination "artifacts\previous-$([guid]::NewGuid())" }
        $restore = @()
        if ($Offline) { $restore = @('--source', "$HOME\.nuget\packages", '-p:NuGetAudit=false') }
        dotnet publish src/GlazeShell.App -c Release --artifacts-path artifacts/rc-build -o $dist --self-contained true -r win-x64 -m:1 @restore
        Confirm-ExitCode
    }
    $bin = 'artifacts\rc-build\bin\GlazeShell.App\release_win-x64'
    Copy-Item "$bin\*.xbf","$bin\GlazeShell.pri" -Destination $dist -Force
    Copy-Item "$bin\Assets" -Destination $dist -Recurse -Force
    Get-ChildItem -LiteralPath $dist -Filter '*.pdb' -File | ForEach-Object {
        Move-Item -LiteralPath $_.FullName -Destination "artifacts\$($_.Name)" -Force
    }
    foreach ($file in 'GlazeShell.exe','GlazeShell.dll','coreclr.dll','Microsoft.UI.Xaml.dll','glaze-tasks.exe','GlazeShell.pri','App.xbf','ExplorerWindow.xbf','SettingsWindow.xbf') {
        if (!(Test-Path "$dist\$file")) { throw "Не найден $file" }
    }
    $wix = 'artifacts\pack-tools\wix.exe'
    if (!(Test-Path $wix)) {
        dotnet tool install wix --version 5.0.2 --tool-path artifacts/pack-tools
        Confirm-ExitCode
    }
    if (!(Test-Path '.wix/extensions/WixToolset.UI.wixext/5.0.2')) {
        & $wix extension add WixToolset.UI.wixext/5.0.2
        Confirm-ExitCode
    }
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /codepage:65001 /win32icon:src\GlazeShell.App\Assets\app.ico "/out:$dist\GlazeLauncher.exe" /reference:System.Web.Extensions.dll /reference:System.Net.Http.dll packaging\Launcher.cs packaging\Updates.cs packaging\Dependencies.cs
    Confirm-ExitCode
    Copy-Item packaging\Guide.txt,LICENSE -Destination $dist -Force
    $license = (Get-Content LICENSE) -join '\par '
    [IO.File]::WriteAllText("$PWD\artifacts\license.rtf", "{\rtf1\ansi\fs20 $license}")
    $base = "$release\GlazeShell-$version-win-x64"
    & $wix build packaging\Glaze.wxs -arch x64 -ext WixToolset.UI.wixext -culture ru-RU -d "Version=$version" -d "Payload=$PWD\$dist" -wx8601 -o "$base.msi" -intermediateFolder artifacts\wix-build -pdbtype none
    Confirm-ExitCode
    if ((Get-Item "$base.msi").Length -lt 30000000) { throw "Неполный MSI" }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = "$PWD\$base.zip"
    if (Test-Path $zip) { Move-Item -LiteralPath $zip -Destination "artifacts\previous-$([guid]::NewGuid()).zip" }
    [IO.Compression.ZipFile]::CreateFromDirectory("$PWD\$dist", $zip)
    Get-FileHash "$base.msi","$base.zip" | ForEach-Object { "$($_.Hash)  $(Split-Path $_.Path -Leaf)" } |
        Set-Content "$release\SHA256SUMS.txt" -Encoding ascii
}
finally { Pop-Location }
