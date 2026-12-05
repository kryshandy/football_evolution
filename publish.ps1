<#
    Publie ScoutLink dans un dossier (publication classique, sans exe auto-extractible :
    c'est ce qui évite les faux positifs des antivirus). Pour l'installateur, utilisez build-setup.ps1.
    Essaie d'abord self-contained (aucun .NET à installer chez l'utilisateur).
    Si les packs runtime ne peuvent pas être téléchargés, repli framework-dependent
    (nécessite .NET 10 installé, mais fonctionne hors ligne).
    Résultat : publish\ScoutLink\ScoutLink.exe
#>
$ErrorActionPreference = 'Stop'

$projet = Join-Path $PSScriptRoot 'ScoutLink.csproj'
$sortie = Join-Path $PSScriptRoot 'publish\ScoutLink'

Write-Host 'Nettoyage de la publication précédente…'
if (Test-Path $sortie) { Remove-Item $sortie -Recurse -Force }

# Dossier classique : ScoutLink.exe, ScoutLink.dll et les bibliothèques (dont e_sqlite3.dll) côte à côte.
$commun = @($projet, '--configuration', 'Release', '-p:PublishSingleFile=false', '-p:DebugType=none', '--output', $sortie)
$selfContained = $commun + @('--runtime', 'win-x64', '--self-contained', 'true')
$frameworkDep = $commun + @('--runtime', 'win-x64', '--self-contained', 'false')

Write-Host 'Publication self-contained (win-x64, dossier)…'
dotnet publish @selfContained 2>&1 | Out-Host
$code = $LASTEXITCODE
$mode = 'self-contained'

if ($code -ne 0) {
    Write-Host ''
    Write-Host 'Self-contained impossible (réseau ou packs runtime). Repli framework-dependent…'
    if (Test-Path $sortie) { Remove-Item $sortie -Recurse -Force }
    dotnet publish @frameworkDep 2>&1 | Out-Host
    $code = $LASTEXITCODE
    $mode = 'framework-dependent (.NET 10 requis)'
}

if ($code -ne 0) { throw "La publication a échoué (code $code)." }

$exe = Join-Path $sortie 'ScoutLink.exe'
if (-not (Test-Path $exe)) { throw "Exécutable introuvable : $exe" }

Write-Host ''
Write-Host 'Terminé.'
Write-Host "Mode        : $mode"
Write-Host "Exécutable  : $exe"
Write-Host ("Taille      : {0:N1} Mo" -f ((Get-Item $exe).Length / 1MB))

# Raccourci sur le Bureau (meilleur effort : peut être refusé par la politique de l'entreprise).
try {
    $shell = New-Object -ComObject WScript.Shell
    $lnk = Join-Path $shell.SpecialFolders('Desktop') 'ScoutLink.lnk'
    $raccourci = $shell.CreateShortcut($lnk)
    $raccourci.TargetPath = $exe
    $raccourci.WorkingDirectory = $sortie
    $raccourci.IconLocation = "$exe,0"
    $raccourci.Description = 'ScoutLink — observatoire du football'
    $raccourci.Save()
    Write-Host "Raccourci   : $lnk"
} catch {
    Write-Host "Raccourci non créé : $($_.Exception.Message)"
}
