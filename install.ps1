<#
.SYNOPSIS
  Instala a extensão no SSMS 22 (todos os usuários). Execute como Administrador, com o SSMS fechado.
.EXAMPLE
  .\install.ps1
  .\install.ps1 -SsmsIdeDir "D:\SSMS\Release\Common7\IDE"
#>
#Requires -RunAsAdministrator
[CmdletBinding()]
param(
    [string]$SsmsIdeDir = "$env:ProgramW6432\Microsoft SQL Server Management Studio 22\Release\Common7\IDE",
    [string]$Source = (Join-Path $PSScriptRoot 'artifacts\SqlTextComplete')
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path (Join-Path $SsmsIdeDir 'SSMS.exe'))) {
    throw "SSMS 22 não encontrado em '$SsmsIdeDir'. Use -SsmsIdeDir."
}
if (-not (Test-Path (Join-Path $Source 'SqlTextComplete.dll'))) {
    throw "Arquivos não encontrados em '$Source'. Rode .\build.ps1 primeiro."
}
if (Get-Process -Name 'SSMS' -ErrorAction SilentlyContinue) {
    throw 'Feche o SSMS antes de instalar.'
}

$target = Join-Path $SsmsIdeDir 'Extensions\SqlTextComplete'
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item (Join-Path $Source '*') $target -Force

# Avisa o SSMS para reconstruir o cache de extensões/MEF na próxima abertura
$flag = Join-Path $SsmsIdeDir 'Extensions\extensions.configurationchanged'
if (Test-Path $flag) { (Get-Item $flag).LastWriteTime = Get-Date } else { New-Item -ItemType File $flag | Out-Null }

Write-Host "Instalado em: $target" -ForegroundColor Green
Write-Host 'Abra o SSMS. Dica: para não ver duas listas, desative o IntelliSense nativo em'
Write-Host '  Ferramentas > Opções > Editor de Texto > Transact-SQL > IntelliSense > Habilitar IntelliSense.'
Write-Host "Configurações: $env:APPDATA\SqlTextComplete\settings.json   Log: $env:LOCALAPPDATA\SqlTextComplete\log.txt"
