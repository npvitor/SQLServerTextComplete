<#
.SYNOPSIS
  Remove a extensão do SSMS 22. Execute como Administrador, com o SSMS fechado.
#>
#Requires -RunAsAdministrator
[CmdletBinding()]
param(
    [string]$SsmsIdeDir = "$env:ProgramW6432\Microsoft SQL Server Management Studio 22\Release\Common7\IDE"
)

$ErrorActionPreference = 'Stop'
if (Get-Process -Name 'SSMS' -ErrorAction SilentlyContinue) {
    throw 'Feche o SSMS antes de desinstalar.'
}

$target = Join-Path $SsmsIdeDir 'Extensions\SqlTextComplete'
if (Test-Path (Join-Path $target 'SqlTextComplete.dll')) {
    Remove-Item $target -Recurse -Force
    $flag = Join-Path $SsmsIdeDir 'Extensions\extensions.configurationchanged'
    if (Test-Path $flag) { (Get-Item $flag).LastWriteTime = Get-Date } else { New-Item -ItemType File $flag | Out-Null }
    Write-Host "Removido: $target" -ForegroundColor Green
} else {
    Write-Host 'A extensão não está instalada.'
}
Write-Host "Configurações e log do usuário (se quiser apagar): $env:APPDATA\SqlTextComplete  e  $env:LOCALAPPDATA\SqlTextComplete"
