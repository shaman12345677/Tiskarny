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

# APNs pro všechny instalace:
# 1) CI secrets APNS_* → vždy přegenerují apns.sealed (preferováno)
# 2) jinak Security/apns.sealed z publish (csproj CopyToPublishDirectory), pokud je v balíčku
$sealedOut = Join-Path $out "apns.sealed"
$hasApns = $env:APNS_KEY_ID -and $env:APNS_TEAM_ID -and $env:APNS_P8_PEM
if ($hasApns) {
    $tmpDir = Join-Path ([System.IO.Path]::GetTempPath()) ("tiskarny-apns-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Force -Path $tmpDir | Out-Null
    try {
        $p8Path = Join-Path $tmpDir "AuthKey.p8"
        # Secret může být PEM nebo base64 celého PEM.
        $pem = $env:APNS_P8_PEM.Trim()
        if ($pem -notmatch "BEGIN PRIVATE KEY") {
            try {
                $pem = [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($pem))
            } catch {
                # necháme jak je — SealApns si poradí s holým base64 klíčem
            }
        }
        Set-Content -Path $p8Path -Value $pem -Encoding utf8
        $bundleId = if ($env:APNS_BUNDLE_ID) { $env:APNS_BUNDLE_ID } else { "cz.samek.tiskarny" }
        $sealArgs = @(
            "run", "--project", (Join-Path $root "tools\SealApns\SealApns.csproj"), "-c", "Release", "--",
            "--key-id", $env:APNS_KEY_ID.Trim(),
            "--team-id", $env:APNS_TEAM_ID.Trim(),
            "--p8", $p8Path,
            "--bundle-id", $bundleId.Trim(),
            "--distributable",
            "--out", $sealedOut
        )
        if ($env:APNS_SANDBOX -eq "1") { $sealArgs += "--sandbox" } else { $sealArgs += "--production" }
        & dotnet @sealArgs
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        if (-not (Test-Path $sealedOut)) { throw "apns.sealed nevznikl." }
        Write-Host "APNs: přibaleno apns.sealed ze secretů (distributable)."
    }
    finally {
        Remove-Item $tmpDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
elseif (Test-Path $sealedOut) {
    Write-Host "APNs: používám přibalený apns.sealed z publish."
}
elseif (Test-Path (Join-Path $out "Security\apns.sealed")) {
    Copy-Item (Join-Path $out "Security\apns.sealed") $sealedOut -Force
    Write-Host "APNs: zkopírován Security/apns.sealed vedle EXE."
}
elseif ($env:GITHUB_ACTIONS -eq "true") {
    throw "V CI chybí APNS_* secrety i Security/apns.sealed — push u cizích instalací by nefungoval."
}
else {
    Write-Warning "APNS_* env ani apns.sealed nejsou — balíček bez vestavěného push klíče (lze doplnit v Nastavení)."
}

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
