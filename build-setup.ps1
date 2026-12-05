<#
    Construit l'installateur complet de ScoutLink :
      1. tests (sauf -SansTests) ;
      2. publication Release win-x64, fichier unique self-contained (aucun .NET à installer) ;
      3. compilation Inno Setup → dist\ScoutLink-Setup-<version>.exe
    Prérequis : SDK .NET 10, Inno Setup 6 (ISCC.exe).
#>
param([switch]$SansTests)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

[xml]$proj = Get-Content (Join-Path $PSScriptRoot 'ScoutLink.csproj')
$version = ($proj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $version) { throw 'Version introuvable dans ScoutLink.csproj.' }

$iscc = @(
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
    'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
    'C:\Program Files\Inno Setup 6\ISCC.exe'
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 (ISCC.exe) introuvable : installez-le depuis jrsoftware.org.' }

if (-not $SansTests) {
    Write-Host '== Tests'
    dotnet test (Join-Path $PSScriptRoot 'ScoutLink.Tests\ScoutLink.Tests.csproj') -c Release --nologo | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Les tests échouent : installateur non construit.' }
}

$sortie = Join-Path $PSScriptRoot 'publish\ScoutLink'
if (Test-Path $sortie) { Remove-Item $sortie -Recurse -Force }
Write-Host "== Publication $version (win-x64, self-contained, fichier unique)"
dotnet publish (Join-Path $PSScriptRoot 'ScoutLink.csproj') -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none --output $sortie --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'La publication a échoué.' }
if (-not (Test-Path (Join-Path $sortie 'ScoutLink.exe'))) { throw 'ScoutLink.exe absent de la publication.' }

Write-Host '== Installateur Inno Setup'
& $iscc "/DAppVersion=$version" (Join-Path $PSScriptRoot 'installer\ScoutLink.iss') | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'La compilation Inno Setup a échoué.' }

$setup = Join-Path $PSScriptRoot "dist\ScoutLink-Setup-$version.exe"
$hash = (Get-FileHash $setup -Algorithm SHA256).Hash
Set-Content -Path "$setup.sha256" -Value "$hash  ScoutLink-Setup-$version.exe" -Encoding ascii
Write-Host ''
Write-Host "Installateur : $setup"
Write-Host ("Taille       : {0:N1} Mo" -f ((Get-Item $setup).Length / 1MB))
Write-Host "SHA-256      : $hash"
