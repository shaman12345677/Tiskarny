# Nainstaluje Sledování tiskáren jako službu Windows.
# Spusťte v PowerShellu jako správce:
#   powershell -ExecutionPolicy Bypass -File .\instalace.ps1 -Zdroj C:\temp\publish
param(
    [string]$Zdroj = "",
    [string]$Cil = "$env:ProgramFiles\Tiskarny",
    [int]$Port = 5080
)

$ErrorActionPreference = "Stop"
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Error "Spusťte tento skript v PowerShellu jako správce."
    exit 1
}

if (-not $Zdroj) {
    $here = $PSScriptRoot
    if (Test-Path (Join-Path $here "Tiskarny.exe")) {
        $Zdroj = $here
    }
    else {
        $Zdroj = Join-Path (Split-Path -Parent $here) "publish"
    }
}
$exe = Join-Path $Zdroj "Tiskarny.exe"
if (-not (Test-Path $exe)) {
    Write-Error "Ve složce '$Zdroj' chybí Tiskarny.exe. Nejdřív sestavte balíček (scripts\sestavit.ps1) nebo rozbalte release zip."
    exit 1
}

$existing = Get-Service -Name "Tiskarny" -ErrorAction SilentlyContinue
if ($existing) {
    if ($existing.Status -ne "Stopped") {
        Stop-Service -Name "Tiskarny" -Force
    }
    & sc.exe delete Tiskarny | Out-Null
    Start-Sleep -Seconds 2
}

New-Item -ItemType Directory -Force -Path $Cil | Out-Null
Copy-Item -Path (Join-Path $Zdroj "*") -Destination $Cil -Recurse -Force

$settingsPath = Join-Path $Cil "appsettings.json"
if (Test-Path $settingsPath) {
    $json = Get-Content $settingsPath -Raw -Encoding UTF8
    $json = $json -replace '"Urls"\s*:\s*"[^"]*"', ('"Urls": "http://0.0.0.0:{0}"' -f $Port)
    Set-Content -Path $settingsPath -Value $json -Encoding UTF8
}

$targetExe = Join-Path $Cil "Tiskarny.exe"
& sc.exe create Tiskarny binPath= "`"$targetExe`"" start= auto DisplayName= "Sledování tiskáren"
& sc.exe description Tiskarny "Sleduje stav síťových tiskáren, chyby a hladinu tonerů."
& sc.exe failure Tiskarny reset= 86400 actions= restart/5000/restart/5000/restart/5000

$data = Join-Path $env:ProgramData "Tiskarny"
New-Item -ItemType Directory -Force -Path $data | Out-Null
& icacls $data /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)F" "*S-1-5-32-544:(OI)(CI)F" | Out-Null

try {
    $rule = Get-NetFirewallRule -Name "Tiskarny-web" -ErrorAction SilentlyContinue
    if ($rule) { Remove-NetFirewallRule -Name "Tiskarny-web" }
    New-NetFirewallRule -Name "Tiskarny-web" -DisplayName "Sledování tiskáren (web)" -Direction Inbound -Protocol TCP -LocalPort $Port -Action Allow | Out-Null
}
catch {
    Write-Warning "Pravidlo firewallu se nepodařilo vytvořit. Povolte ručně příchozí TCP $Port."
}

Start-Service -Name "Tiskarny"
$hostname = [System.Net.Dns]::GetHostName()
Write-Host ""
Write-Host "Služba běží. Otevřete http://${hostname}:$Port"
Write-Host "Při prvním otevření nastavíte heslo. Pak přidejte tiskárny nebo prohledejte síť."
Write-Host "Na tiskárnách musí být zapnuté SNMP a server na ně musí dosáhnout (UDP 161)."
