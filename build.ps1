<#
.SYNOPSIS
  Testa, compila e empacota a extensão em .\artifacts.
.EXAMPLE
  .\build.ps1
  .\build.ps1 -SsmsIdeDir "D:\SSMS\Release\Common7\IDE"
#>
[CmdletBinding()]
param(
    [string]$SsmsIdeDir = "$env:ProgramW6432\Microsoft SQL Server Management Studio 22\Release\Common7\IDE",
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$artifacts = Join-Path $root 'artifacts'
$stage = Join-Path $artifacts 'SqlTextComplete'

if (-not $SkipTests) {
    Write-Host '==> Testes' -ForegroundColor Cyan
    dotnet test (Join-Path $root 'tests\SqlTextComplete.Core.Tests') -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Testes falharam.' }
}

Write-Host '==> Compilando (extensão + instalador)' -ForegroundColor Cyan
# o instalador referencia a extensão: compila as duas
dotnet build (Join-Path $root 'src\SqlTextComplete.Setup\SqlTextComplete.Setup.csproj') -c Release --nologo "-p:SsmsIdeDir=$SsmsIdeDir"
if ($LASTEXITCODE -ne 0) { throw 'Compilação falhou.' }
$setupExe = Join-Path $root 'src\SqlTextComplete.Setup\bin\Release\net472\SqlTextCompleteSetup.exe'

$bin = Join-Path $root 'src\SqlTextComplete.Ssms\bin\Release\net472'
if (Test-Path $artifacts) { Remove-Item $artifacts -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item (Join-Path $bin 'SqlTextComplete.dll'), (Join-Path $bin 'extension.vsixmanifest'), (Join-Path $bin 'SqlTextComplete.pkgdef'),
          (Join-Path $bin 'icon.png'), (Join-Path $bin 'preview.png') $stage
if (Test-Path (Join-Path $root 'LICENSE')) { Copy-Item (Join-Path $root 'LICENSE') $stage }
# instalador de arquivo único (para enviar a outras pessoas) e uma cópia junto da extensão (item "Desinstalar..." do menu)
Copy-Item $setupExe $artifacts
Copy-Item $setupExe $stage

# .vsix (zip) opcional para quem prefere o VSIXInstaller
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$vsix = Join-Path $artifacts 'SqlTextComplete.vsix'
$zip = [System.IO.Compression.ZipFile]::Open($vsix, 'Create')
try {
    foreach ($f in Get-ChildItem $stage -File | Where-Object { $_.Extension -ne '.exe' }) {
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.FullName, $f.Name) | Out-Null
    }
    $ct = $zip.CreateEntry('[Content_Types].xml')
    $w = New-Object System.IO.StreamWriter($ct.Open())
    $w.Write('<?xml version="1.0" encoding="utf-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="vsixmanifest" ContentType="text/xml" /><Default Extension="dll" ContentType="application/octet-stream" /><Default Extension="xml" ContentType="text/xml" /><Default Extension="pkgdef" ContentType="text/plain" /><Default Extension="png" ContentType="image/png" /><Default Extension="txt" ContentType="text/plain" /><Default Extension="" ContentType="text/plain" /></Types>')
    $w.Dispose()
}
finally { $zip.Dispose() }

$hash = (Get-FileHash (Join-Path $stage 'SqlTextComplete.dll') -Algorithm SHA256).Hash
$setupHash = (Get-FileHash (Join-Path $artifacts 'SqlTextCompleteSetup.exe') -Algorithm SHA256).Hash
Write-Host ''
Write-Host "Pronto: $(Join-Path $artifacts 'SqlTextCompleteSetup.exe')   <- instalador para enviar" -ForegroundColor Green
Write-Host "        $stage"
Write-Host "        $vsix"
Write-Host "SHA256 (SqlTextCompleteSetup.exe): $setupHash"
Write-Host "SHA256 (SqlTextComplete.dll):      $hash"
