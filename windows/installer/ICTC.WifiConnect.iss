; ICTC WiFi Connect PRO — Inno Setup 6 Installer Script
; Automatically closes running instance, replaces old binaries cleanly, and preserves user data.

#ifndef AppVersion
  #define AppVersion "1.1.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\..\artifacts\windows"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\artifacts\installer"
#endif

[Setup]
AppId={{8C4E2A91-6F3B-4D18-9E27-3A7B5C1D0E4F}
AppName=ICTC WiFi Connect PRO
AppVersion={#AppVersion}
AppVerName=ICTC WiFi Connect PRO {#AppVersion}
UninstallDisplayName=ICTC WiFi Connect PRO
UsePreviousAppDir=yes
UsePreviousGroup=yes
AppPublisher=ICTC
AppPublisherURL=https://github.com/huyictc-source/ictc-wifi-connect
AppSupportURL=https://github.com/huyictc-source/ictc-wifi-connect/issues
AppUpdatesURL=https://github.com/huyictc-source/ictc-wifi-connect/releases
DefaultDirName={localappdata}\ICTC-WiFi-Connect
DefaultGroupName=ICTC WiFi Connect PRO
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
DisableDirPage=yes
OutputDir={#OutputDir}
OutputBaseFilename=ICTC-WiFi-Connect-Setup-{#AppVersion}
SetupIconFile=..\ICTC.WifiConnect\Assets\app.ico
UninstallDisplayIcon={app}\ICTC.WifiConnect.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=force
CloseApplicationsFilter=ICTC.WifiConnect.exe
RestartApplications=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a Desktop shortcut (ICTC WiFi Connect PRO)"; GroupDescription: "Shortcuts:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\ICTC WiFi Connect PRO"; Filename: "{app}\ICTC.WifiConnect.exe"; IconFilename: "{app}\ICTC.WifiConnect.exe"
Name: "{group}\Gỡ cài đặt ICTC WiFi Connect PRO"; Filename: "{uninstallexe}"
Name: "{autodesktop}\ICTC WiFi Connect PRO"; Filename: "{app}\ICTC.WifiConnect.exe"; IconFilename: "{app}\ICTC.WifiConnect.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\ICTC.WifiConnect.exe"; Description: "Mở ICTC WiFi Connect PRO ngay"; Flags: nowait postinstall skipifsilent
; Auto-relaunch after silent Auto-Update
Filename: "{app}\ICTC.WifiConnect.exe"; Flags: nowait skipifnotsilent
