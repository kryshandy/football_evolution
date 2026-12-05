; Installateur Windows de ScoutLink (Inno Setup 6).
; Compilé par build-setup.ps1 à partir de publish\ScoutLink\ScoutLink.exe.
; Installation par utilisateur : aucun droit administrateur requis.

#ifndef AppVersion
  #define AppVersion "2.0.0"
#endif
#define AppName "ScoutLink"
#define AppExe "ScoutLink.exe"

[Setup]
AppId={{6B0E3C2A-7F4D-4C8E-9B1A-5C0D2E9F4A71}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Tchuente Krys
AppPublisherURL=https://github.com/kryshandy/football_evolution
AppSupportURL=https://github.com/kryshandy/football_evolution/issues
VersionInfoVersion={#AppVersion}
VersionInfoDescription=ScoutLink — observatoire du football
DefaultDirName={localappdata}\Programs\{#AppName}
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
; Ferme proprement une instance en cours (même nom que le mutex d'instance unique de Program.cs).
AppMutex=Local\ScoutLink_{#AppVersion}
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "bureau"; Description: "Créer un raccourci sur le Bureau"; GroupDescription: "Raccourcis :"
Name: "demarrage"; Description: "Lancer ScoutLink à l'ouverture de session (réduit dans la zone de notification)"; GroupDescription: "Options :"; Flags: unchecked

[Files]
Source: "..\publish\ScoutLink\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\README.md"; DestDir: "{app}"; DestName: "LISEZMOI.md"; Flags: ignoreversion
Source: "..\docs\RECHERCHES.md"; DestDir: "{app}\docs"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\Désinstaller {#AppName}"; Filename: "{uninstallexe}"
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: bureau
Name: "{userstartup}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: demarrage

[Run]
Filename: "{app}\{#AppExe}"; Description: "Lancer {#AppName}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{app}"

[Code]
// Les données de l'utilisateur (%LOCALAPPDATA%\ScoutLink : fiches, base mondiale, réglages)
// ne sont supprimées que s'il le demande explicitement.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Donnees: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    Donnees := ExpandConstant('{localappdata}\ScoutLink');
    if DirExists(Donnees) and not UninstallSilent then
      if MsgBox('Supprimer aussi vos données ScoutLink (fiches de joueurs, base mondiale, réglages) ?' + #13#10 +
                Donnees + #13#10#13#10 + 'Choisissez Non pour les conserver en vue d''une réinstallation.',
                mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(Donnees, True, True, True);
  end;
end;
