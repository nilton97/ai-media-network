# Cria o .env com segredos aleatorios e uma porta livre.
# Uso: powershell -ExecutionPolicy Bypass -File infrastructure\gerar-env.ps1 o-teu-email@dominio.pt
# Sem acentos de proposito: o Windows PowerShell 5.1 le mal ficheiros UTF-8 sem BOM.
param([Parameter(Mandatory = $true)][string]$Email)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$target = Join-Path $root '.env'
if (Test-Path $target) { Write-Host 'Ja existe um .env. Nao foi alterado.'; exit 1 }

$random = [System.Security.Cryptography.RandomNumberGenerator]::Create()
function New-Bytes([int]$count) { $bytes = New-Object byte[] $count; $random.GetBytes($bytes); return ,$bytes }
function New-Hex([int]$count) { return [BitConverter]::ToString((New-Bytes $count)).Replace('-', '').ToLowerInvariant() }

$used = [System.Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | ForEach-Object { $_.Port }
function Find-Port([int]$first) { $port = $first; while ($used -contains $port) { $port++ }; return $port }

$values = @{
    ADMIN_EMAIL = $Email; ADMIN_PASSWORD = New-Hex 10; POSTGRES_PASSWORD = New-Hex 24; RABBIT_PASSWORD = New-Hex 24
    ENCRYPTION_KEY = [Convert]::ToBase64String((New-Bytes 32)); API_KEY = New-Hex 24; INFERENCE_KEY = New-Hex 24
    WEB_PORT = Find-Port 8080; RABBIT_UI_PORT = Find-Port 15672
}
$utf8 = New-Object System.Text.UTF8Encoding($false)
$lines = [System.IO.File]::ReadAllText((Join-Path $root '.env.example'), $utf8) -split "`r?`n" | ForEach-Object {
    $name = ($_ -split '=', 2)[0]
    if ($values.ContainsKey($name)) { "$name=$($values[$name])" } else { $_ }
}
[System.IO.File]::WriteAllText($target, ($lines -join "`n"), $utf8)

Write-Host "Criado o .env. Entra com $Email e com a palavra-passe que esta em ADMIN_PASSWORD."
Write-Host "Depois de 'docker compose up -d --build', abre http://localhost:$($values.WEB_PORT)"
