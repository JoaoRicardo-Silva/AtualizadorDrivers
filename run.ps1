<#
.SYNOPSIS
    Compila (se necessário) e abre o Atualizador de Drivers com elevação.

.DESCRIPTION
    O app precisa de administrador para instalar drivers, criar ponto de
    restauração e exportar drivers. Este script relança o .exe elevado.

.EXAMPLE
    .\run.ps1
    .\run.ps1 -NoBuild
#>
[CmdletBinding()]
param(
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = [Text.UTF8Encoding]::new() } catch { }
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe = Join-Path $root 'src\AtualizadorDrivers\bin\Release\net8.0-windows\AtualizadorDrivers.exe'

if (-not $NoBuild -or -not (Test-Path $exe)) {
    & (Join-Path $root 'build.ps1')
}

if (-not (Test-Path $exe)) {
    throw "Executável não encontrado: $exe"
}

Write-Host '-> Abrindo o Atualizador de Drivers (aceite o UAC)...' -ForegroundColor Yellow
Start-Process -FilePath $exe -Verb RunAs
