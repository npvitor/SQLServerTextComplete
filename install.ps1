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
    [string]$Source = (Join-Path $PSScriptRoot 'artifacts\SqlTextComplete'),
    # por padrão a extensão desativa o IntelliSense nativo na primeira execução de cada usuário
    [switch]$KeepNativeIntelliSense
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

# Copia SOMENTE os arquivos esperados (o script roda como Administrador: nada além disso vai para Program Files)
$files = @('SqlTextComplete.dll', 'extension.vsixmanifest', 'SqlTextComplete.pkgdef', 'icon.png', 'preview.png', 'SqlTextCompleteSetup.exe', 'LICENSE') |
    ForEach-Object { Join-Path $Source $_ } | Where-Object { Test-Path $_ -PathType Leaf }
if (-not ($files | Where-Object { $_ -like '*extension.vsixmanifest' })) {
    throw "extension.vsixmanifest não encontrado em '$Source'."
}
$dll = Join-Path $Source 'SqlTextComplete.dll'
Write-Host "SHA256 (SqlTextComplete.dll): $((Get-FileHash $dll -Algorithm SHA256).Hash)"

$target = Join-Path $SsmsIdeDir 'Extensions\SqlTextComplete'

# Remoção anterior feita com o SSMS aberto agenda exclusões para a reinicialização (PendingFileRenameOperations):
# instalar na mesma pasta faria o Windows apagar a instalação nova. Só leitura; a lista nunca é alterada.
$pending = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager' -Name PendingFileRenameOperations -ErrorAction SilentlyContinue).PendingFileRenameOperations
$full = [IO.Path]::GetFullPath($target).TrimEnd('\')
if ($pending | Where-Object { $p = $_ -replace '^\\\?\?\\', ''; $p -ieq $full -or $p.StartsWith("$full\", [StringComparison]::OrdinalIgnoreCase) }) {
    throw 'Há uma remoção anterior aguardando a reinicialização do Windows. Reinicie o Windows ou use o SqlTextCompleteSetup.exe (que instala em outra pasta).'
}

New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item $files $target -Force
$disable = if ($KeepNativeIntelliSense) { 'false' } else { 'true' }
Set-Content (Join-Path $target 'install-options.json') "{ `"disableNativeIntelliSense`": $disable }" -Encoding ASCII

# Avisa o SSMS para reconstruir o cache de extensões/MEF na próxima abertura
$flag = Join-Path $SsmsIdeDir 'Extensions\extensions.configurationchanged'
if (Test-Path $flag) { (Get-Item $flag).LastWriteTime = Get-Date } else { New-Item -ItemType File $flag | Out-Null }

Write-Host "Instalado em: $target" -ForegroundColor Green
if ($KeepNativeIntelliSense) {
    Write-Host 'IntelliSense nativo mantido (pode haver duas listas de sugestões).'
} else {
    Write-Host 'O IntelliSense nativo será desativado na primeira consulta aberta (Ferramentas > SQL Text Complete > Pausar religa).'
}
Write-Host "Configurações: $env:APPDATA\SqlTextComplete\settings.json   Log: $env:LOCALAPPDATA\SqlTextComplete\log.txt"
