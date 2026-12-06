#ifndef StageDir
  #error StageDir must be defined by Build-Setup.ps1
#endif
#define AppVersion "0.3.7"

[Setup]
AppId={{9A25C2A0-2B80-47CD-9529-493F6ABF8479}
AppName=ESALT Clip
AppVersion={#AppVersion}
AppVerName=ESALT Clip {#AppVersion}
AppPublisher=ESALT
DefaultDirName={localappdata}\Programs\ESALT Clip
DefaultGroupName=ESALT Clip
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
WizardStyle=modern
SetupIconFile=..\Assets\ESALT.ico
UninstallDisplayIcon={app}\ESALTClip.exe
OutputBaseFilename=ESALT-Clip-Setup-{#AppVersion}-x64
Compression=lzma2/fast
SolidCompression=yes
CloseApplications=yes
CloseApplicationsFilter=*.exe,*.dll
RestartApplications=no
AppMutex=Local\ESALTClip.SingleInstance
UsePreviousAppDir=yes
SetupLogging=yes

[Languages]
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#StageDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\ESALT Clip"; Filename: "{app}\ESALTClip.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\ESALT Clip"; Filename: "{app}\ESALTClip.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\ESALTClip.exe"; Description: "{cm:LaunchProgram,ESALT Clip}"; Flags: nowait postinstall skipifsilent unchecked
