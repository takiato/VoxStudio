[Setup]
AppId=VoxStudio5
AppMutex=Local\VoxStudio5
SetupMutex=Local\VoxStudio5-Setup
UsePreviousAppDir=yes
CloseApplications=no
AppName=Vox Studio
AppVersion=7.1.1
DefaultDirName={localappdata}\Programs\Vox Studio
DefaultGroupName=Vox Studio
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
OutputDir=..\installer
OutputBaseFilename=VoxStudio-Setup
SetupIconFile=..\src\Vox.ico
UninstallDisplayIcon={app}\Vox.exe
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
[Tasks]
Name: "desktop"; Description: "Создать ярлык на рабочем столе"
[Files]
Source: "..\release\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
Source: "..\docs\README.txt"; DestDir: "{app}"
[Icons]
Name: "{group}\Vox Studio"; Filename: "{app}\Vox.exe"
Name: "{userdesktop}\Vox Studio"; Filename: "{app}\Vox.exe"; Tasks: desktop
[Run]
Filename: "{app}\Vox.exe"; Parameters: "--after-setup"; Flags: postinstall nowait skipifsilent; Description: "Открыть Vox Studio"
Filename: "{app}\Vox.exe"; Parameters: "--after-update"; Flags: nowait skipifnotsilent; Check: RestartVox
[UninstallRun]
Filename: "{app}\Vox.exe"; Parameters: "--remove-startup"; Flags: runhidden waituntilterminated

[Code]
function RestartVox(): Boolean;
var
  Mode: String;
  Preferences: AnsiString;
begin
  Mode := ExpandConstant('{param:VOXRESTART|legacy}');
  Result := Mode = '1';
  { Older versions used the same silent flags for both update modes.
    Restrict compatibility handling to Vox's own download directory. }
  if (Mode = 'legacy') and WizardSilent and
     (CompareText(ExtractFileDir(ExpandConstant('{srcexe}')),
       ExpandConstant('{localappdata}\VoxStudio\Updates')) = 0) then
  begin
    if LoadStringFromFile(ExpandConstant('{localappdata}\VoxStudio\settings.json'), Preferences) then
      Result := Pos('"InstallOnExit":false', String(Preferences)) > 0;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  I: Integer;
begin
  Result := '';
  for I := 1 to 600 do
  begin
    if not CheckForMutexes('Local\VoxStudio5-UpdatePending') then
      Break;
    Sleep(100);
  end;
  if CheckForMutexes('Local\VoxStudio5-UpdatePending') or CheckForMutexes('Local\VoxStudio5') then
    Result := 'Закройте Vox Studio через значок в трее и повторите установку.';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  InstalledVersion: String;
begin
  if CurStep = ssPostInstall then
  begin
    if not GetVersionNumbersString(ExpandConstant('{app}\Vox.exe'), InstalledVersion) or
       (InstalledVersion <> '{#SetupSetting("AppVersion")}.0') then
      RaiseException('Версия установленного Vox.exe не совпадает с версией выпуска.');
    Log('Verified Vox.exe ' + InstalledVersion);
  end;
end;
