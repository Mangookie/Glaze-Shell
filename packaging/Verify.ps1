param([switch]$Candidate)
$folder = if ($Candidate) { 'candidate' } else { 'release' }
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot)
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /main:UpdateTests /codepage:65001 /out:artifacts\UpdateTests.exe /reference:System.Web.Extensions.dll /reference:System.Net.Http.dll packaging\Launcher.cs packaging\Updates.cs packaging\Dependencies.cs packaging\UpdateTests.cs
    if ($LASTEXITCODE) { throw 'Не удалось собрать тесты обновления' }
    & artifacts\UpdateTests.exe "$PWD\artifacts\rc-publish"
    if ($LASTEXITCODE) { throw 'Не прошла проверка обновлений' }
    $version = ([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version | Where-Object { $_ }
    $base = "$PWD\artifacts\$folder\GlazeShell-$version-win-x64"
    $check = "$PWD\artifacts\verify-$([guid]::NewGuid())"
    $payload = "$PWD\artifacts\rc-publish"
    $hashes = Get-Content "artifacts/$folder/SHA256SUMS.txt"
    foreach ($path in "$base.msi","$base.zip") {
        $hash = (Get-FileHash -LiteralPath $path).Hash
        if ("$hash  $(Split-Path $path -Leaf)" -notin $hashes) { throw "Неверная сумма $path" }
    }
    & artifacts/pack-tools/wix.exe msi decompile "$base.msi" -sui -x $check -o "$check.wxs"
    if ($LASTEXITCODE) { throw 'Ошибка при чтении MSI' }
    $xml = [xml](Get-Content -LiteralPath "$check.wxs" -Raw)
    $preference = $xml.SelectSingleNode("//*[local-name()='Property' and @Id='STARTUP_DISABLED']/*[local-name()='RegistrySearch']")
    $component = $xml.SelectSingleNode("//*[local-name()='Component' and @Id='LoginEntry']")
    if ($component.Condition -ne 'NOT STARTUP_DISABLED' -or $preference.Root -ne 'HKCU' -or
        $preference.Key -ne 'Software\GlazeShell\Preferences' -or $preference.Name -ne 'DisableStartup') {
        throw 'Автозапуск не учитывает отказ пользователя'
    }
    $package = $xml.Wix.Package
    if ($package.Version -ne $version -or $package.Scope -ne 'perUser' -or
        $package.UpgradeCode -ne '{D811E2AA-4BB9-4BAD-8944-7518D3FA6170}' -or !$package.MajorUpgrade) {
        throw 'Некорректная версия, область установки или схема обновления MSI'
    }
    $shortcut = $xml.SelectSingleNode("//*[local-name()='Shortcut' and @Id='Launcher']")
    $login = $xml.SelectSingleNode("//*[local-name()='Shortcut' and @Id='LoginShortcut']")
    if ($login.Target -ne '[INSTALLFOLDER]GlazeShell.exe' -or $login.Arguments -ne '--login' -or
        $login.ParentNode.ParentNode.Id -ne 'StartupFolder' -and $login.Directory -ne 'StartupFolder') {
        throw 'Автозапуск должен открывать Glaze Shell без лаунчера'
    }
    $cleanup = $xml.SelectSingleNode("//*[local-name()='RemoveFile' and @Id='ClearStartup']")
    if ($shortcut.Target -ne '[INSTALLFOLDER]GlazeLauncher.exe' -or $shortcut.Directory -ne 'ProgramMenuFolder' -or
        $cleanup.On -ne 'uninstall' -or $cleanup.Directory -ne 'StartupFolder' -or $cleanup.Name -ne 'Glaze Shell (Startup).lnk') {
        throw 'Неверная конфигурация ярлыков MSI'
    }
    if ((Get-Item -LiteralPath "$payload\GlazeShell.dll").VersionInfo.FileVersion -ne "$version.0") {
        throw 'Версия приложения отличается от версии установщика'
    }
    $files = @{}
    foreach ($node in $xml.SelectNodes("//*[local-name()='File']")) {
        $relative = $node.GetAttribute('Name')
        $dir = $node.ParentNode.ParentNode
        while ($dir -and $dir.GetAttribute('Id') -ne 'INSTALLFOLDER') {
            $relative = $dir.GetAttribute('Name') + '/' + $relative
            $dir = $dir.ParentNode
        }
        if (!$dir) { throw "Некорректный путь MSI: $relative" }
        $files.Add($relative, $node.GetAttribute('Id'))
    }
    $zip = [IO.Compression.ZipFile]::OpenRead("$base.zip")
    try {
        $all = Get-ChildItem -LiteralPath $payload -File -Recurse
        if ($all.Count -ne $files.Count -or $all.Count -ne $zip.Entries.Count) { throw 'Набор файлов различается' }
        foreach ($file in $all) {
            $name = [IO.Path]::GetRelativePath($payload, $file.FullName).Replace('\','/')
            $expected = (Get-FileHash -LiteralPath $file.FullName).Hash
            $actual = (Get-FileHash -LiteralPath "$check\File\$($files[$name])").Hash
            if ($actual -ne $expected) { throw "Отличается файл MSI: $name" }
            $stream = $zip.GetEntry($name).Open()
            try {
                if ((Get-FileHash -InputStream $stream).Hash -ne $expected) { throw "Отличается файл ZIP: $name" }
            }
            finally { $stream.Dispose() }
        }
        "Проверено файлов в каждом пакете: $($all.Count)"
    }
    finally { $zip.Dispose() }
}
finally { Pop-Location }
