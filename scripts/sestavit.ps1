# Sestaví samoobsaženou aplikaci pro Windows Server (64 bit), zip a EXE instalátor.
# Na počítači musí být .NET SDK 10. Pro setup.exe i Inno Setup 6 (ISCC).
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "src\Tiskarny\Tiskarny.csproj"
$out = Join-Path $root "publish"
$dist = Join-Path $root "dist"
$iss = Join-Path $root "installer\Tiskarny.iss"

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

$shaPath = "$zipPath.sha256"
$hash = (Get-FileHash -Algorithm SHA256 -Path $zipPath).Hash.ToLowerInvariant()
Set-Content -Path $shaPath -Value ("{0} *{1}" -f $hash, $zipName) -Encoding ascii

Write-Host ""
Write-Host "Sestaveno: $out"
Write-Host "Balíček:   $zipPath"
Write-Host "SHA-256:   $shaPath ($hash)"

function Find-Iscc {
    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $candidates = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
        "${env:LOCALAPPDATA}\Programs\Inno Setup 6\ISCC.exe"
    )
    foreach ($path in $candidates) {
        if (Test-Path $path) { return $path }
    }
    return $null
}

$iscc = Find-Iscc
if (-not $iscc) {
    Write-Warning "Inno Setup (ISCC.exe) nenalezen — setup.exe se nevygeneroval. Nainstalujte Inno Setup 6 nebo ho dejte do PATH."
    Write-Host "Na serveru rozbalte zip a jako správce spusťte instalace.ps1"
    exit 0
}

if (-not (Test-Path $iss)) {
    Write-Error "Chybí Inno skript: $iss"
    exit 1
}

$setupName = "Tiskarny-$version-win-x64-setup.exe"
$setupPath = Join-Path $dist $setupName
if (Test-Path $setupPath) { Remove-Item $setupPath -Force }

Write-Host "Inno Setup: $iscc"
& $iscc "/DMyAppVersion=$version" $iss
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if (-not (Test-Path $setupPath)) {
    Write-Error "ISCC doběhl, ale $setupPath nevznikl."
    exit 1
}

Write-Host "Instalátor: $setupPath"
Write-Host "Na serveru spusťte setup.exe jako správce (nebo zip + instalace.ps1)."
