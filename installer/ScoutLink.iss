; Installateur Windows de ScoutLink (Inno Setup 6).
; Compilé par build-setup.ps1 à partir du dossier publish\ScoutLink (publication classique, pas d'exe auto-extractible).
; Installation par utilisateur : aucun droit administrateur requis, aucune clé de registre « Run »,
; aucun service, aucune tâche planifiée : seulement des fichiers et des raccourcis.

#ifndef AppVersion
  #define AppVersion "2.1.0"
#endif
#define AppName "ScoutLink"
#define AppExe "ScoutLink.exe"
#define AppPublisher "Tchuente Krys"
#define AppUrl "https://github.com/kryshandy/football_evolution"

[Setup]
AppId={{6B0E3C2A-7F4D-4C8E-9B1A-5C0D2E9F4A71}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
AppCopyright=© 2026 {#AppPublisher}
VersionInfoVersion={#AppVersion}
VersionInfoProductVersion={#AppVersion}
VersionInfoCompany={#AppPublisher}
VersionInfoProductName={#AppName}
VersionInfoDescription=Installation de ScoutLink - observatoire du football
VersionInfoCopyright=© 2026 {#AppPublisher}
DefaultDirName={localappdata}\Programs\{#AppName}
; Dossier fixe et dédié : la désinstallation peut le supprimer entièrement sans risque pour d'autres fichiers.
DisableDirPage=yes
UsePreviousAppDir=no
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename=ScoutLink-Setup-{#AppVersion}
SetupIconFile=..\ScoutLink.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName} {#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=auto
; Ferme proprement une instance en cours (nom fixe depuis la 2.1, plus l'ancien nom de la 2.0).
AppMutex=Local\ScoutLink_Instance,Local\ScoutLink_2.0.0
CloseApplications=yes
RestartApplications=no
#ifdef Signataire
SignTool={#Signataire}
SignedUninstaller=yes
#endif

[Languages]
Name: "french"; MessagesFile: "compiler:Languages\French.isl"; InfoBeforeFile: "decouvrir-fr.txt"
Name: "english"; MessagesFile: "compiler:Default.isl"; InfoBeforeFile: "decouvrir-en.txt"

[CustomMessages]
french.GroupeRaccourcis=Raccourcis :
french.GroupeOptions=Options :
french.TacheBureau=Créer un raccourci sur le Bureau
french.TacheDemarrage=Lancer ScoutLink à l'ouverture de session (réduit dans la zone de notification)
french.TacheVisite=Montrer la visite guidée au premier lancement (recommandé)
french.LancerApp=Lancer ScoutLink
french.Desinstaller=Désinstaller ScoutLink
french.Guide=Guide de ScoutLink
french.SupprimerDonnees=Supprimer aussi vos données ScoutLink (fiches de joueurs, base mondiale, historique, réglages) ?
french.ConserverDonnees=Choisissez Non pour les conserver en vue d'une réinstallation.
english.GroupeRaccourcis=Shortcuts:
english.GroupeOptions=Options:
english.TacheBureau=Create a desktop shortcut
english.TacheDemarrage=Start ScoutLink when I sign in (minimised to the notification area)
english.TacheVisite=Show the guided tour on first launch (recommended)
english.LancerApp=Launch ScoutLink
english.Desinstaller=Uninstall ScoutLink
english.Guide=ScoutLink guide
english.SupprimerDonnees=Also delete your ScoutLink data (player files, world database, history, settings)?
english.ConserverDonnees=Choose No to keep them for a later reinstall.

[Tasks]
Name: "bureau"; Description: "{cm:TacheBureau}"; GroupDescription: "{cm:GroupeRaccourcis}"
Name: "demarrage"; Description: "{cm:TacheDemarrage}"; GroupDescription: "{cm:GroupeOptions}"; Flags: unchecked
Name: "visite"; Description: "{cm:TacheVisite}"; GroupDescription: "{cm:GroupeOptions}"

[InstallDelete]
; Une mise à jour retire les fichiers des versions précédentes (bibliothèques renommées ou supprimées) avant de copier
; les nouveaux. Liste ciblée : uniquement ce que ScoutLink installe lui-même, jamais un joker sur tout le dossier.
; Les données de l'utilisateur sont rangées ailleurs (%LOCALAPPDATA%\ScoutLink) et ne sont jamais touchées.
Type: files; Name: "{app}\*.dll"
Type: files; Name: "{app}\ScoutLink.exe"
Type: files; Name: "{app}\createdump.exe"
Type: files; Name: "{app}\*.json"
Type: files; Name: "{app}\*.pdb"
Type: files; Name: "{app}\LISEZMOI.md"
Type: filesandordirs; Name: "{app}\docs"
Type: filesandordirs; Name: "{app}\fr"
Type: filesandordirs; Name: "{app}\en"
Type: filesandordirs; Name: "{app}\runtimes"

[Files]
Source: "..\publish\ScoutLink\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\README.md"; DestDir: "{app}"; DestName: "LISEZMOI.md"; Flags: ignoreversion
Source: "..\docs\*.md"; DestDir: "{app}\docs"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\{cm:Guide}"; Filename: "{app}\{#AppExe}"; Parameters: "--visite"
Name: "{group}\{cm:Desinstaller}"; Filename: "{uninstallexe}"
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: bureau
; Démarrage automatique par un simple raccourci dans le dossier Démarrage de l'utilisateur
; (visible et désactivable dans le Gestionnaire des tâches), jamais par une clé de registre.
Name: "{userstartup}\{#AppName}"; Filename: "{app}\{#AppExe}"; Parameters: "--reduit"; Tasks: demarrage

[Run]
Filename: "{app}\{#AppExe}"; Parameters: "--visite"; Description: "{cm:LancerApp}"; Flags: nowait postinstall skipifsilent; Tasks: visite
Filename: "{app}\{#AppExe}"; Description: "{cm:LancerApp}"; Flags: nowait postinstall skipifsilent; Tasks: not visite

[UninstallDelete]
Type: filesandordirs; Name: "{app}"

[Code]
// Les données de l'utilisateur (%LOCALAPPDATA%\ScoutLink) ne sont supprimées que s'il le demande explicitement.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Donnees: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    Donnees := ExpandConstant('{localappdata}\ScoutLink');
    if DirExists(Donnees) and not UninstallSilent then
      if MsgBox(CustomMessage('SupprimerDonnees') + #13#10 + Donnees + #13#10#13#10 + CustomMessage('ConserverDonnees'),
                mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(Donnees, True, True, True);
  end;
end;
