$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot)
try {
    $version = ([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version | Where-Object { $_ }
    $base = "$PWD\artifacts\release\GlazeShell-$version-win-x64"
    $check = "$PWD\artifacts\verify-$([guid]::NewGuid())"
    $payload = "$PWD\artifacts\rc-publish"
    $hashes = Get-Content artifacts/release/SHA256SUMS.txt
    foreach ($path in "$base.msi","$base.zip") {
        $hash = (Get-FileHash -LiteralPath $path).Hash
        if ("$hash  $(Split-Path $path -Leaf)" -notin $hashes) { throw "Неверная сумма $path" }
    }
    & artifacts/pack-tools/wix.exe msi decompile "$base.msi" -sui -x $check -o "$check.wxs"
    if ($LASTEXITCODE) { throw 'Ошибка при чтении MSI' }
    $xml = [xml](Get-Content -LiteralPath "$check.wxs" -Raw)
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
