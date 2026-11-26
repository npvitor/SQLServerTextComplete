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

Write-Host '==> Compilando' -ForegroundColor Cyan
dotnet build (Join-Path $root 'src\SqlTextComplete.Ssms\SqlTextComplete.Ssms.csproj') -c Release --nologo "-p:SsmsIdeDir=$SsmsIdeDir"
if ($LASTEXITCODE -ne 0) { throw 'Compilação falhou.' }

$bin = Join-Path $root 'src\SqlTextComplete.Ssms\bin\Release\net472'
if (Test-Path $artifacts) { Remove-Item $artifacts -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item (Join-Path $bin 'SqlTextComplete.dll'), (Join-Path $bin 'extension.vsixmanifest') $stage
if (Test-Path (Join-Path $root 'LICENSE')) { Copy-Item (Join-Path $root 'LICENSE') $stage }

# .vsix (zip) opcional para quem prefere o VSIXInstaller
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$vsix = Join-Path $artifacts 'SqlTextComplete.vsix'
$zip = [System.IO.Compression.ZipFile]::Open($vsix, 'Create')
try {
    foreach ($f in Get-ChildItem $stage -File) {
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.FullName, $f.Name) | Out-Null
    }
    $ct = $zip.CreateEntry('[Content_Types].xml')
    $w = New-Object System.IO.StreamWriter($ct.Open())
    $w.Write('<?xml version="1.0" encoding="utf-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="vsixmanifest" ContentType="text/xml" /><Default Extension="dll" ContentType="application/octet-stream" /><Default Extension="xml" ContentType="text/xml" /><Default Extension="txt" ContentType="text/plain" /><Default Extension="" ContentType="text/plain" /></Types>')
    $w.Dispose()
}
finally { $zip.Dispose() }

$hash = (Get-FileHash (Join-Path $stage 'SqlTextComplete.dll') -Algorithm SHA256).Hash
Write-Host ''
Write-Host "Pronto: $stage" -ForegroundColor Green
Write-Host "        $vsix"
Write-Host "SHA256 (SqlTextComplete.dll): $hash"
Write-Host 'Instale com (PowerShell como Administrador, SSMS fechado):  .\install.ps1'
