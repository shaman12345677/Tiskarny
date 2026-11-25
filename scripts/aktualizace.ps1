# Nahradí soubory v Program Files a restartuje službu Tiskarny.
# Spouští se automaticky updaterem; lze i ručně jako správce:
#   powershell -ExecutionPolicy Bypass -File .\aktualizace.ps1 -Zdroj C:\temp\nova -Cil "$env:ProgramFiles\Tiskarny"
param(
    [Parameter(Mandatory = $true)]
    [string]$Zdroj,
    [string]$Cil = "$env:ProgramFiles\Tiskarny",
    [string]$Sluzba = "Tiskarny"
)

$ErrorActionPreference = "Stop"
$logDir = Join-Path $env:ProgramData "Tiskarny\logs"
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$logFile = Join-Path $logDir ("update-{0:yyyyMMdd-HHmmss}.log" -f (Get-Date))

function Write-Log([string]$message) {
    $line = "{0:yyyy-MM-dd HH:mm:ss} {1}" -f (Get-Date), $message
    Add-Content -Path $logFile -Value $line -Encoding UTF8
}

try {
    Write-Log "Aktualizace ze zdroje: $Zdroj -> $Cil"
    $exe = Join-Path $Zdroj "Tiskarny.exe"
    if (-not (Test-Path $exe)) {
        throw "Ve složce '$Zdroj' chybí Tiskarny.exe."
    }

    Start-Sleep -Seconds 3

    $svc = Get-Service -Name $Sluzba -ErrorAction SilentlyContinue
    if ($svc -and $svc.Status -ne "Stopped") {
        Write-Log "Zastavuji službu $Sluzba"
        Stop-Service -Name $Sluzba -Force -ErrorAction SilentlyContinue
        $deadline = (Get-Date).AddMinutes(2)
        while ((Get-Service -Name $Sluzba).Status -ne "Stopped" -and (Get-Date) -lt $deadline) {
            Start-Sleep -Seconds 1
        }
    }

    $settingsPath = Join-Path $Cil "appsettings.json"
    $preservedUrls = $null
    if (Test-Path $settingsPath) {
        $existing = Get-Content $settingsPath -Raw -Encoding UTF8
        if ($existing -match '"Urls"\s*:\s*"([^"]*)"') {
            $preservedUrls = $Matches[1]
            Write-Log "Zachovávám Urls=$preservedUrls"
        }
    }

    New-Item -ItemType Directory -Force -Path $Cil | Out-Null
    Write-Log "Kopíruji soubory"
    Copy-Item -Path (Join-Path $Zdroj "*") -Destination $Cil -Recurse -Force

    if ($preservedUrls -and (Test-Path $settingsPath)) {
        $json = Get-Content $settingsPath -Raw -Encoding UTF8
        $json = $json -replace '"Urls"\s*:\s*"[^"]*"', ('"Urls": "{0}"' -f $preservedUrls)
        Set-Content -Path $settingsPath -Value $json -Encoding UTF8
    }

    Write-Log "Spouštím službu $Sluzba"
    Start-Service -Name $Sluzba
    Write-Log "Aktualizace dokončena."
}
catch {
    Write-Log ("CHYBA: " + $_.Exception.Message)
    try { Start-Service -Name $Sluzba -ErrorAction SilentlyContinue } catch { }
    exit 1
}
