; Installateur Windows4Windows (Inno Setup 6).
; Compilé automatiquement par GitHub Actions : ISCC /DAppVersion=x.y.z /DSourceExe=... Windows4Windows.iss

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceExe
  #define SourceExe "..\publish\Windows4Windows.exe"
#endif

[Setup]
AppId={{8F4B6C2E-5D3A-4E1B-9C7F-2A6D8E0B4F13}
AppName=Windows4Windows
AppVersion={#AppVersion}
AppVerName=Windows4Windows V{#AppVersion}
AppPublisher=Amo182
AppPublisherURL=https://github.com/Amo182/Windows4Windows
AppUpdatesURL=https://github.com/Amo182/Windows4Windows/releases
; Installation pour l'utilisateur courant, sans droits administrateur.
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\Windows4Windows
DisableDirPage=yes
DisableProgramGroupPage=yes
DefaultGroupName=Windows4Windows
OutputDir=..\publish
OutputBaseFilename=Windows4Windows-Setup-V{#AppVersion}
SetupIconFile=..\src\Windows4Windows\app.ico
UninstallDisplayIcon={app}\Windows4Windows.exe
UninstallDisplayName=Windows4Windows
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
; Fermer l'app si elle tourne pendant l'installation (indispensable pour les mises à jour).
CloseApplications=force
RestartApplications=no

[Languages]
Name: "french"; MessagesFile: "compiler:Languages\French.isl"

[Tasks]
Name: "startup"; Description: "Lancer Windows4Windows à l'ouverture de session"; Flags: unchecked

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; DestName: "Windows4Windows.exe"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\Windows4Windows"; Filename: "{app}\Windows4Windows.exe"

[Registry]
; Lancement automatique (même clé que l'option du menu de configuration).
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Windows4Windows"; ValueData: """{app}\Windows4Windows.exe"""; Tasks: startup

[Run]
; Lancer l'app à la fin : case à cocher en installation normale, automatique après une mise à jour silencieuse.
Filename: "{app}\Windows4Windows.exe"; Description: "Lancer Windows4Windows"; Flags: nowait postinstall

[UninstallRun]
; 1. Fermer l'app si elle tourne.
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM Windows4Windows.exe"; Flags: runhidden; RunOnceId: "StopApp"
; 2. Remettre sur le bureau les fichiers rangés dans les zones et réafficher les icônes.
Filename: "{app}\Windows4Windows.exe"; Parameters: "--restore-desktop"; Flags: runhidden waituntilterminated; RunOnceId: "RestoreDesktop"
