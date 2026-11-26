<#
.SYNOPSIS
  Remove a extensão do SSMS 22. Execute como Administrador, com o SSMS fechado.
  (Também dá para remover pelo SqlTextCompleteSetup.exe, por "Programas e Recursos" ou pelo menu
   Ferramentas > SQL Text Complete > Desinstalar..., que é o único que religa o IntelliSense nativo sozinho.)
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

$extId = 'SqlTextComplete.7f3c2a51-9d4e-4b8a-a6c1-3e5f0d2b9c47'
$extRoot = Join-Path $SsmsIdeDir 'Extensions'
# "SqlTextComplete" e "SqlTextComplete-*" (reinstalação feita com remoção pendente), só se o manifesto for desta extensão
$dirs = Get-ChildItem $extRoot -Directory -Filter 'SqlTextComplete*' -ErrorAction SilentlyContinue | Where-Object {
    ($_.Name -eq 'SqlTextComplete' -or $_.Name -like 'SqlTextComplete-*') -and (
        ((Test-Path (Join-Path $_.FullName 'extension.vsixmanifest')) -and
         (Select-String -Path (Join-Path $_.FullName 'extension.vsixmanifest') -SimpleMatch $extId -Quiet)) -or
        (-not (Test-Path (Join-Path $_.FullName 'extension.vsixmanifest')) -and (Test-Path (Join-Path $_.FullName 'SqlTextComplete.dll'))))
}

if (-not $dirs) {
    Write-Host 'A extensão não está instalada.'
} else {
    foreach ($d in $dirs) {
        Remove-Item $d.FullName -Recurse -Force
        Write-Host "Removido: $($d.FullName)" -ForegroundColor Green
    }
    $flag = Join-Path $extRoot 'extensions.configurationchanged'
    if (Test-Path $flag) { (Get-Item $flag).LastWriteTime = Get-Date } else { New-Item -ItemType File $flag | Out-Null }
    Remove-Item 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\SqlTextComplete' -Recurse -ErrorAction SilentlyContinue
}

Write-Host ''
Write-Host 'IntelliSense nativo: se ele foi desativado na instalação, religue no SSMS em' -ForegroundColor Yellow
Write-Host '  Ferramentas > Opções > Editor de Texto > Transact-SQL > IntelliSense > Habilitar IntelliSense.' -ForegroundColor Yellow
Write-Host "Configurações e log do usuário (se quiser apagar): $env:APPDATA\SqlTextComplete  e  $env:LOCALAPPDATA\SqlTextComplete"
