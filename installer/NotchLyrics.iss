; Inno Setup script for NotchLyrics  (https://jrsoftware.org/isinfo.php)
; Build:  iscc installer\NotchLyrics.iss          (run AFTER the dotnet publish step, see README)

#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif
#define MyAppName "NotchLyrics"
#define MyAppExe  "NotchLyrics.exe"

[Setup]
; Unique ID of this app. Keep it the same for every version.
AppId={{D73C1AB9-AAB0-441B-921B-E3450EEBDF7D}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher=NotchLyrics
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\{#MyAppExe}
OutputDir=..\installer-output
OutputBaseFilename={#MyAppName}-Setup-{#MyAppVersion}
CloseApplications=yes
; SetupIconFile=..\icon.ico        ; optional: add an icon and uncomment

[Tasks]
Name: "startup"; Description: "Start {#MyAppName} when Windows starts"; Flags: unchecked

[Files]
Source: "..\publish\{#MyAppExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"

[Registry]
; Same key the app's own "Start with Windows" menu item uses, so the two stay in sync.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; \
    ValueName: "{#MyAppName}"; ValueData: """{app}\{#MyAppExe}"""; Tasks: startup; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#MyAppExe}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Make sure the app isn't running (and locking its files) while uninstalling.
Filename: "{cmd}"; Parameters: "/C taskkill /f /im {#MyAppExe}"; Flags: runhidden; RunOnceId: "KillApp"
