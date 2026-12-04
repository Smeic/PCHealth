<#
.SYNOPSIS
    Instala o desinstala el servicio Windows PCHealthAgent en equipos administrados del dominio.
.EXAMPLE
    .\install-agent.ps1 -BinaryPath "C:\Program Files\PCHealthAgent\PCHealth.Agent.exe" -AuthorizedRole "DOMINIO\PCHealth-Admins" -Port 5443
.EXAMPLE
    .\install-agent.ps1 -Uninstall
#>
[CmdletBinding()]
param(
    [string]$BinaryPath = "C:\Program Files\PCHealthAgent\PCHealth.Agent.exe",
    [string]$AuthorizedRole = "BUILTIN\Administrators",
    [int]$Port = 5443,
    [switch]$Uninstall
)

$ErrorActionPreference = "Stop"
$ServiceName = "PCHealthAgent"
$FirewallRuleName = "PCHealth Agent HTTPS ($Port)"

if ($Uninstall) {
    Write-Host "Deteniendo y eliminando servicio $ServiceName..."
    if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) {
        Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue
        sc.exe delete $ServiceName | Out-Null
    }
    Remove-NetFirewallRule -DisplayName $FirewallRuleName -ErrorAction SilentlyContinue
    Write-Host "PCHealthAgent desinstalado."
    exit 0
}

if (-not (Test-Path $BinaryPath)) {
    throw "No se encontró el binario del agente en: $BinaryPath"
}

$AppSettingsPath = Join-Path (Split-Path -Parent $BinaryPath) "appsettings.json"
if (Test-Path $AppSettingsPath) {
    $json = Get-Content $AppSettingsPath -Raw | ConvertFrom-Json
    $json.Agent.Port = $Port
    $json.Agent.AuthorizedRole = $AuthorizedRole
    $json.Kestrel.Endpoints.Https.Url = "https://0.0.0.0:$Port"
    $json | ConvertTo-Json -Depth 10 | Set-Content -Path $AppSettingsPath -Encoding UTF8
}

if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) {
    Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue
    sc.exe delete $ServiceName | Out-Null
    Start-Sleep -Seconds 2
}

Write-Host "Registrando servicio $ServiceName..."
New-Service `
    -Name $ServiceName `
    -BinaryPathName "`"$BinaryPath`"" `
    -DisplayName "PCHealth Maintenance Agent" `
    -Description "Agente HTTPS autenticado por Kerberos para diagnóstico y mantenimiento seguro PCHealth." `
    -StartupType Automatic | Out-Null

if (-not (Get-NetFirewallRule -DisplayName $FirewallRuleName -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule `
        -DisplayName $FirewallRuleName `
        -Direction Inbound `
        -Protocol TCP `
        -LocalPort $Port `
        -Action Allow `
        -Profile Domain | Out-Null
}

Start-Service -Name $ServiceName
Write-Host "PCHealthAgent instalado e iniciado en https://$($env:COMPUTERNAME):$Port (Rol autorizado: $AuthorizedRole)."
