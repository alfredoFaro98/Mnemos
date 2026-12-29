# Avvia Mnemos in background sulla porta 5081. Se e gia attivo non crea un'altra istanza.
param([switch]$Open)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$port = 5081
$project = Join-Path $root 'src\Mnemos\Mnemos.csproj'
$logDir = Join-Path $root 'logs'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null

function Test-Port([int]$number) {
    $null -ne (Get-NetTCPConnection -State Listen -LocalPort $number -ErrorAction SilentlyContinue)
}

if (!(Test-Port $port)) {
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $process = Start-Process -FilePath (Get-Command dotnet).Source `
        -ArgumentList @('run', '--no-launch-profile', '--project', "`"$project`"", '--urls', "http://localhost:$port") `
        -WorkingDirectory (Split-Path -Parent $project) -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput (Join-Path $logDir 'mnemos-stdout.log') `
        -RedirectStandardError (Join-Path $logDir 'mnemos-stderr.log')
    for ($i = 0; $i -lt 120 -and !(Test-Port $port); $i++) {
        if ($process.HasExited) { throw "Mnemos si e fermato. Controlla i file in $logDir." }
        Start-Sleep -Seconds 1
    }
    if (!(Test-Port $port)) { throw "Mnemos non risponde sulla porta $port. Controlla i file in $logDir." }
}
Write-Output "Mnemos attivo su http://localhost:$port"
if ($Open) { Start-Process "http://localhost:$port" }
