$ErrorActionPreference = 'Stop'
$env:Path = "$HOME\.cargo\bin;$env:Path"
$bin = Get-Item "$env:LOCALAPPDATA\Microsoft\WinGet\Packages\*WinLibs*\mingw64\bin\as.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
if ($bin) { $env:Path = "$($bin.DirectoryName);$env:Path" }
$env:CARGO_TARGET_DIR = "$env:TEMP\GlazeRustBuild"
Set-Location $PSScriptRoot
cargo test --release --locked
if ($LASTEXITCODE) { exit $LASTEXITCODE }
cargo build --release --locked
if ($LASTEXITCODE) { exit $LASTEXITCODE }
New-Item -ItemType Directory -Force target\release | Out-Null
Copy-Item "$env:CARGO_TARGET_DIR\release\glaze-tasks.exe" target\release\glaze-tasks.exe -Force
