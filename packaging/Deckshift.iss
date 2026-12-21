#ifndef Stage
#define Stage "..\artifacts\stage"
#endif
#ifndef Release
#define Release GetVersionNumbersString(Stage + "\SDC.exe")
#endif

[Setup]
AppId={{DF669DE7-28C6-4979-8DEA-074A04B3941C}
AppName=SDC and Deck Manager
AppVersion={#Release}
AppVerName=SDC and Deck Manager {#Release}
AppPublisher=Deckshift
VersionInfoVersion={#Release}
VersionInfoDescription=Steam Deck controls and management for Windows
DefaultDirName={localappdata}\Programs\Deckshift
DefaultGroupName=Deckshift
DisableProgramGroupPage=yes
DisableWelcomePage=no
DisableDirPage=auto
AllowNoIcons=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.17763
WizardStyle=modern
SetupIconFile=..\src\Deckshift\Assets\Deckshift.ico
UninstallDisplayIcon={app}\SDC.exe
Compression=lzma2/fast
SolidCompression=yes
CloseApplications=no
RestartApplications=no
AppMutex=Local\Deckshift.Running.SDC,Local\Deckshift.Running.DeckManager
#ifdef ValidatePayload
OutputDir=..\artifacts
OutputBaseFilename=PayloadCheck
Uninstallable=no
CreateUninstallRegKey=no
UsePreviousAppDir=no
#else
OutputDir=..\dist
OutputBaseFilename=SDC-Setup-x64
#endif

[Messages]
WelcomeLabel1=SDC and Deck Manager
WelcomeLabel2=Set up Windows controls, drivers and quick settings for your Steam Deck.%n%nBoth apps can start quietly when you sign in. Choose your startup options on the next pages.%n%nDevice drivers are a separate step in Deck Manager. Setup will leave your drivers and cooling settings alone.
SetupAppRunningError=Close SDC and Deck Manager before continuing. Right-click each tray icon and choose Exit.%n%nClick OK to try again or Cancel to quit setup.

[Files]
Source: "{#Stage}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

#ifndef ValidatePayload

[Tasks]
Name: "sdcstartup"; Description: "Start SDC in the background"; GroupDescription: "When I sign in to Windows"
Name: "managerstartup"; Description: "Start Deck Manager in the background"; GroupDescription: "When I sign in to Windows"
Name: "desktopicon"; Description: "Create shortcuts for both apps"; GroupDescription: "Desktop"; Flags: unchecked

[Icons]
Name: "{group}\SDC"; Filename: "{app}\SDC.exe"; WorkingDir: "{app}"
Name: "{group}\Deck Manager"; Filename: "{app}\DeckManager.exe"; WorkingDir: "{app}"
Name: "{group}\Quick start"; Filename: "{app}\Start here.txt"
Name: "{userdesktop}\SDC"; Filename: "{app}\SDC.exe"; Tasks: desktopicon
Name: "{userdesktop}\Deck Manager"; Filename: "{app}\DeckManager.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "SDC"; ValueData: """{app}\SDC.exe"" --tray"; Tasks: sdcstartup
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "DeckManager"; ValueData: """{app}\DeckManager.exe"" --tray"; Tasks: managerstartup

[Run]
Filename: "{app}\DeckManager.exe"; Parameters: "--tray"; Flags: nowait skipifsilent; Tasks: managerstartup
Filename: "{app}\SDC.exe"; Description: "Open SDC"; Flags: nowait postinstall skipifsilent
Filename: "{app}\Start here.txt"; Description: "Read the quick start guide"; Flags: shellexec postinstall skipifsilent unchecked

[Code]
const
  LoginKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

procedure RemoveOwnStartup(const AppName: String);
var
  Existing, Expected: String;
begin
  Expected := '"' + ExpandConstant('{app}\') + AppName + '.exe" --tray';
  if RegQueryStringValue(HKCU, LoginKey, AppName, Existing) and (CompareText(Existing, Expected) = 0) then
    RegDeleteValue(HKCU, LoginKey, AppName);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then begin
    if not WizardIsTaskSelected('sdcstartup') then RemoveOwnStartup('SDC');
    if not WizardIsTaskSelected('managerstartup') then RemoveOwnStartup('DeckManager');
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then begin
    RemoveOwnStartup('SDC');
    RemoveOwnStartup('DeckManager');
  end;
end;
#endif
