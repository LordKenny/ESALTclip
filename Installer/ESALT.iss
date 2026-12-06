#ifndef StageDir
  #error StageDir must be defined by Build-Setup.ps1
#endif
#ifndef AppVersion
  #error AppVersion must be supplied by Build-Setup.ps1
#endif

[Setup]
AppId={{9A25C2A0-2B80-47CD-9529-493F6ABF8479}
AppName=ESALT Clip
AppVersion={#AppVersion}
AppVerName=ESALT Clip {#AppVersion}
AppPublisher=ESALT
DefaultDirName={localappdata}\Programs\ESALT Clip
DefaultGroupName=ESALT Clip
DisableDirPage=yes
UsePreviousAppDir=no
DisableWelcomePage=no
InfoBeforeFile=Setup-Info.txt
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
WizardStyle=modern
SetupIconFile=..\Assets\ESALT.ico
UninstallDisplayIcon={app}\ESALTClip.exe
OutputBaseFilename=ESALTClip-Setup-win-x64
Compression=lzma2/fast
SolidCompression=yes
CloseApplications=yes
CloseApplicationsFilter=*.exe,*.dll
RestartApplications=no
AppMutex=Local\ESALTClip.SingleInstance
SetupLogging=yes

[Languages]
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "startup"; Description: "{cm:ESALTStartup}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[CustomMessages]
french.ESALTStartup=Démarrer ESALT Clip à l'ouverture de session Windows
english.ESALTStartup=Start ESALT Clip when signing in to Windows

[Files]
Source: "{#StageDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\ESALT Clip"; Filename: "{app}\ESALTClip.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\ESALT Clip"; Filename: "{app}\ESALTClip.exe"; WorkingDir: "{app}"; Tasks: desktopicon

Name: "{userstartup}\ESALT Clip"; Filename: "{app}\ESALTClip.exe"; WorkingDir: "{app}"; Tasks: startup

[InstallDelete]
Type: files; Name: "{userdesktop}\ESALT Clip.lnk"; Tasks: not desktopicon
Type: files; Name: "{userstartup}\ESALT Clip.lnk"; Tasks: not startup

[UninstallDelete]
; Only the dedicated installed update store; never portable updates or clips/settings.
Type: filesandordirs; Name: "{app}\Updates"

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if CompareText(ExpandConstant('{app}'), ExpandConstant('{localappdata}\Programs\ESALT Clip')) <> 0 then
    Result := 'ESALT Clip must be installed in its standard per-user directory.';
end;

[Run]
Filename: "{app}\ESALTClip.exe"; Description: "{cm:LaunchProgram,ESALT Clip}"; Flags: nowait postinstall skipifsilent unchecked
