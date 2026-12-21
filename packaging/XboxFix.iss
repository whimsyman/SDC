[Setup]
AppId=SDCXboxUpdate122
AppName=SDC Xbox input fix
AppVersion=1.2.2
AppPublisher=Deckshift
VersionInfoVersion=1.2.2.0
DefaultDirName={localappdata}\Programs\Deckshift
DisableDirPage=no
DisableWelcomePage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.17763
WizardStyle=modern
SetupIconFile=..\src\Deckshift\Assets\Deckshift.ico
Compression=none
CloseApplications=no
RestartApplications=no
AppMutex=Local\Deckshift.Running.SDC
OutputDir=..\..\xbox-fix-output
OutputBaseFilename=SDC-Xbox-Fix-x64
Uninstallable=no
CreateUninstallRegKey=no
UsePreviousAppDir=no
DirExistsWarning=no

[Messages]
WelcomeLabel1=SDC Xbox input fix
WelcomeLabel2=Update the SDC controller app in your existing 1.2.1 folder. Choose the folder that contains SDC.exe. Deck Manager, drivers, startup entries and presets are unchanged.%n%nIn Steam games, Steam now handles the built-in controls by default. To use SDC Xbox, disable Steam Input for that game and link its executable to the Xbox preset.
SetupAppRunningError=Exit SDC from its tray icon, then choose OK to retry.

[Files]
Source: "..\..\xbox-fix-output\SDC.exe"; DestDir: "{app}"; Flags: ignoreversion
[Run]
Filename: "{app}\SDC.exe"; Description: "Open SDC"; Flags: nowait postinstall skipifsilent
[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Version: String;
begin
  Result := 'Select the existing SDC 1.2.1 folder containing SDC.exe, DeckManager.exe and libVIIPER.dll.';
  if not GetVersionNumbersString(ExpandConstant('{app}\SDC.exe'), Version) then Exit;
  if (Version <> '1.2.1.0') and (Version <> '1.2.2.0') then Exit;
  if not FileExists(ExpandConstant('{app}\DeckManager.exe')) then Exit;
  if not FileExists(ExpandConstant('{app}\libVIIPER.dll')) then Exit;
  Result := '';
end;
