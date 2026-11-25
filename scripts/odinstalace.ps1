# Zastaví a odebere službu. Data v ProgramData\Tiskarny zůstanou, dokud nedáte -SmazatData.
param(
    [switch]$SmazatData,
    [switch]$PonechatProgram
)

$ErrorActionPreference = "Stop"
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Error "Spusťte tento skript v PowerShellu jako správce."
    exit 1
}

$existing = Get-Service -Name "Tiskarny" -ErrorAction SilentlyContinue
if ($existing) {
    if ($existing.Status -ne "Stopped") {
        Stop-Service -Name "Tiskarny" -Force
    }
    & sc.exe delete Tiskarny | Out-Null
}

Get-NetFirewallRule -Name "Tiskarny-web" -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue

if (-not $PonechatProgram) {
    $cil = Join-Path $env:ProgramFiles "Tiskarny"
    if (Test-Path $cil) { Remove-Item $cil -Recurse -Force }
}

if ($SmazatData) {
    $data = Join-Path $env:ProgramData "Tiskarny"
    if (Test-Path $data) { Remove-Item $data -Recurse -Force }
    Write-Host "Služba i data jsou pryč."
}
else {
    Write-Host "Služba je odebraná. Databáze zůstala v $env:ProgramData\Tiskarny."
}
