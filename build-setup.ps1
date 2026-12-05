<#
.SYNOPSIS
    Construit l'installateur complet de ScoutLink.

.DESCRIPTION
      1. tests (sauf -SansTests) ;
      2. publication Release win-x64 self-contained en DOSSIER classique (aucun .NET à installer,
         et surtout aucun exécutable « auto-extractible » : c'est ce comportement — un gros exe qui
         décompresse du code dans %TEMP% au démarrage — que les antivirus jugent suspect) ;
      3. signature Authenticode facultative (certificat de signature de code) ;
      4. compilation Inno Setup -> dist\ScoutLink-Setup-<version>.exe (+ signature facultative) ;
      5. analyse Microsoft Defender du résultat quand Defender est disponible ;
      6. empreinte SHA-256.

    Prérequis : SDK .NET 10, Inno Setup 6 (ISCC.exe).

.PARAMETER SansTests
    Ne lance pas les tests (déconseillé).

.PARAMETER CertificatEmpreinte
    Empreinte (thumbprint) d'un certificat de signature de code installé dans le magasin de l'utilisateur.
    Peut aussi être fournie par la variable d'environnement SCOUTLINK_CERT_EMPREINTE.
    Sans certificat, l'installateur fonctionne mais Windows SmartScreen affichera « Éditeur inconnu ».
#>
param(
    [switch]$SansTests,
    [string]$CertificatEmpreinte = $env:SCOUTLINK_CERT_EMPREINTE
)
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

# ------------------------------------------------------------------ signature (facultative)
$signtool = $null
if ($CertificatEmpreinte) {
    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
    if (-not $signtool) { throw 'signtool.exe introuvable (installez le SDK Windows) alors qu''un certificat est demandé.' }
}
function Signer([string[]]$fichiers) {
    if (-not $signtool) { return }
    & $signtool sign /sha1 $CertificatEmpreinte /fd SHA256 /tr 'http://timestamp.digicert.com' /td SHA256 `
        /d 'ScoutLink' /du 'https://github.com/kryshandy/football_evolution' $fichiers | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'La signature a échoué.' }
}

# ------------------------------------------------------------------ 1. tests
if (-not $SansTests) {
    Write-Host '== Tests'
    dotnet test (Join-Path $PSScriptRoot 'ScoutLink.Tests\ScoutLink.Tests.csproj') -c Release --nologo | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Les tests échouent : installateur non construit.' }
}

# ------------------------------------------------------------------ 2. publication en dossier
$sortie = Join-Path $PSScriptRoot 'publish\ScoutLink'
if (Test-Path $sortie) { Remove-Item $sortie -Recurse -Force }
Write-Host "== Publication $version (win-x64, self-contained, dossier classique)"
dotnet publish (Join-Path $PSScriptRoot 'ScoutLink.csproj') -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=false -p:DebugType=none -p:GenerateDocumentationFile=false --output $sortie --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'La publication a échoué.' }
$exe = Join-Path $sortie 'ScoutLink.exe'
if (-not (Test-Path $exe)) { throw 'ScoutLink.exe absent de la publication.' }

# Contrôle : la publication ne doit contenir que des fichiers attendus (aucun script, aucun exécutable inconnu).
$inattendus = Get-ChildItem $sortie -Recurse -File | Where-Object {
    $_.Extension -in '.ps1', '.bat', '.cmd', '.vbs', '.js' -or
    ($_.Extension -eq '.exe' -and $_.Name -notin 'ScoutLink.exe', 'createdump.exe')
}
if ($inattendus) { throw ('Fichiers inattendus dans la publication : ' + ($inattendus.FullName -join ', ')) }
# createdump.exe (outil de vidage du runtime .NET) n'est pas utile à l'utilisateur : on ne l'embarque pas.
Remove-Item (Join-Path $sortie 'createdump.exe') -ErrorAction SilentlyContinue

Signer @($exe, (Join-Path $sortie 'ScoutLink.dll'))

# ------------------------------------------------------------------ 3. installateur
Write-Host '== Installateur Inno Setup'
$argsIscc = @("/DAppVersion=$version")
if ($signtool) {
    $cmd = "`"$signtool`" sign /sha1 $CertificatEmpreinte /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 /d `$qScoutLink`$q `$f"
    $argsIscc += @("/Sscoutlink=$cmd", '/DSignataire=scoutlink')
}
& $iscc @argsIscc (Join-Path $PSScriptRoot 'installer\ScoutLink.iss') | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'La compilation Inno Setup a échoué.' }

$setup = Join-Path $PSScriptRoot "dist\ScoutLink-Setup-$version.exe"
if (-not (Test-Path $setup)) { throw "Installateur introuvable : $setup" }

# ------------------------------------------------------------------ 4. analyse antivirus (Defender)
$mpcmd = Join-Path $env:ProgramFiles 'Windows Defender\MpCmdRun.exe'
$verdict = 'non vérifié (Microsoft Defender indisponible ou désactivé par un autre antivirus)'
if (Test-Path $mpcmd) {
    Write-Host '== Analyse Microsoft Defender'
    $res = & $mpcmd -Scan -ScanType 3 -File $setup -DisableRemediation 2>&1 | Out-String
    if ($LASTEXITCODE -eq 0) { $verdict = 'aucune menace détectée' }
    elseif ($LASTEXITCODE -eq 2 -or $res -match 'found \d+ threats|menace') { throw "Defender signale une menace :`n$res" }
    elseif ($env:CI) { throw "Analyse Defender impossible en intégration continue (code $LASTEXITCODE) :`n$res" }
    else { $verdict = "analyse impossible (code $LASTEXITCODE)" }
}

# ------------------------------------------------------------------ 5. empreinte
$hash = (Get-FileHash $setup -Algorithm SHA256).Hash
Set-Content -Path "$setup.sha256" -Value "$hash  ScoutLink-Setup-$version.exe" -Encoding ascii
$signe = if ($signtool) { 'oui' } else { 'non (aucun certificat fourni)' }
Write-Host ''
Write-Host "Installateur : $setup"
Write-Host ("Taille       : {0:N1} Mo" -f ((Get-Item $setup).Length / 1MB))
Write-Host "SHA-256      : $hash"
Write-Host "Signé        : $signe"
Write-Host "Defender     : $verdict"
