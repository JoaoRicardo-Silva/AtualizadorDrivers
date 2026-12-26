<#
.SYNOPSIS
    Compila o Atualizador de Drivers.

.DESCRIPTION
    Gera o executável em src\AtualizadorDrivers\bin\Release\net8.0-windows\.
    Com -SelfContained gera também um .exe único em .\publish que roda sem
    precisar do .NET instalado na máquina de destino.

.EXAMPLE
    .\build.ps1
    .\build.ps1 -SelfContained
#>
[CmdletBinding()]
param(
    [switch]$SelfContained
)

$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = [Text.UTF8Encoding]::new() } catch { }
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'src\AtualizadorDrivers\AtualizadorDrivers.csproj'

Write-Host '== Atualizador de Drivers: build ==' -ForegroundColor Cyan

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'O SDK do .NET não foi encontrado no PATH. Instale o .NET 8 SDK: https://dotnet.microsoft.com/download/dotnet/8.0'
}

Write-Host '-> Compilando (Release)...' -ForegroundColor Yellow
dotnet build $project -c Release
if ($LASTEXITCODE -ne 0) { throw "Falha na compilação (código $LASTEXITCODE)." }

$exe = Join-Path $root 'src\AtualizadorDrivers\bin\Release\net8.0-windows\AtualizadorDrivers.exe'
Write-Host "OK: $exe" -ForegroundColor Green

if ($SelfContained) {
    Write-Host '-> Publicando executável único (self-contained, win-x64)...' -ForegroundColor Yellow
    $out = Join-Path $root 'publish'
    dotnet publish $project -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -o $out
    if ($LASTEXITCODE -ne 0) { throw "Falha na publicação (código $LASTEXITCODE)." }
    Write-Host "OK: $(Join-Path $out 'AtualizadorDrivers.exe')" -ForegroundColor Green
}

Write-Host ''
Write-Host 'Pronto. Execute com .\run.ps1 (vai pedir elevação/UAC).' -ForegroundColor Cyan
