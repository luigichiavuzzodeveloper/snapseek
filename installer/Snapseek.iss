; Snapseek installer (Inno Setup 6). Built by build\release.ps1, which passes:
;   /DAppVersion=<version> /DSourceDir=<staged portable folder> /O<output folder>
; Per-user install: no administrator rights, installs to %LOCALAPPDATA%\Programs\Snapseek.

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\stage\Snapseek-" + AppVersion
#endif

#define AppName "Snapseek"
#define AppExe "Snapseek.exe"
#define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"

[Setup]
AppId={{0B310666-7A28-4BA2-8B82-8C7E0812D5D4}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Luigi Chiavuzzo
AppCopyright=Copyright (C) 2026 Luigi Chiavuzzo
VersionInfoVersion={#AppVersion}
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
LicenseFile={#SourceDir}\LICENSE.txt
SetupIconFile=..\assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
OutputBaseFilename=Snapseek-{#AppVersion}-win-x64-setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; Close a running Snapseek before files are replaced or removed.
AppMutex=Local\Snapseek.Instance
CloseApplications=yes
RestartApplications=no

[Tasks]
Name: "startup"; Description: "Start Snapseek when I sign in to Windows"; GroupDescription: "Startup:"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Same value the app writes from its settings ("Start with Windows").
Root: HKCU; Subkey: "{#RunKey}"; ValueType: string; ValueName: "{#AppName}"; ValueData: """{app}\{#AppExe}"" --background"; Tasks: startup

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; The index and logs are caches that are rebuilt automatically. Settings (%APPDATA%\Snapseek) and the
; recent items list are kept, as is usual, in case Snapseek is installed again.
Type: files; Name: "{localappdata}\Snapseek\index.bin"
Type: filesandordirs; Name: "{localappdata}\Snapseek\logs"

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  // The app can enable startup from its settings too, so always remove the Run value on uninstall.
  if CurUninstallStep = usPostUninstall then
    RegDeleteValue(HKEY_CURRENT_USER, '{#RunKey}', '{#AppName}');
end;
