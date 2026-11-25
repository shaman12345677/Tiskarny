# Sestaví samoobsaženou aplikaci pro Windows Server (64 bit) a zip pro instalaci.
# Na počítači musí být .NET SDK 10.
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "src\Tiskarny\Tiskarny.csproj"
$out = Join-Path $root "publish"
$dist = Join-Path $root "dist"

$version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { $version = "0.0.0" }

if (Test-Path $out) { Remove-Item $out -Recurse -Force }
dotnet publish $project -c Release -r win-x64 --self-contained true -o $out
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Copy-Item (Join-Path $PSScriptRoot "instalace.ps1") $out -Force
Copy-Item (Join-Path $PSScriptRoot "odinstalace.ps1") $out -Force
Copy-Item (Join-Path $PSScriptRoot "aktualizace.ps1") $out -Force

New-Item -ItemType Directory -Force -Path $dist | Out-Null
$zipName = "Tiskarny-$version-win-x64.zip"
$zipPath = Join-Path $dist $zipName
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }

Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($out, $zipPath)

Write-Host ""
Write-Host "Sestaveno: $out"
Write-Host "Balíček:   $zipPath"
Write-Host "Na serveru rozbalte zip a jako správce spusťte instalace.ps1"
