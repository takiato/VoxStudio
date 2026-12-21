#define CablePS GetEnv("SystemRoot") + "\System32\WindowsPowerShell\v1.0\powershell.exe"
#if Exec(CablePS, '-NoProfile -NonInteractive -File "' + SourcePath + '\Cable.ps1" Build', SourcePath, 1, 0) != 0
  #error VB-CABLE Pack46 download or verification failed
#endif
[Setup]
AppId=VoxStudio5
AppMutex=Local\VoxStudio5
SetupMutex=Local\VoxStudio5-Setup
UsePreviousAppDir=yes
CloseApplications=no
AppName=Vox Studio
AppVersion=7.2.1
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
[CustomMessages]
english.CableOffer=Install VB-CABLE by VB-Audio for games and calls? The original driver is included (Donationware). Support the author at https://vb-audio.com/Cable/.%n%nApprove the Windows prompt and click Install Driver. If you see Remove Driver, close the wizard. Restart Windows afterwards and check your default microphone and playback device. Windows may change them.
russian.CableOffer=Установить VB-CABLE от VB-Audio для игр и звонков? Оригинальный драйвер входит в комплект (Donationware). Поддержать автора можно на https://vb-audio.com/Cable/.%n%nПодтвердите запрос Windows и нажмите Install Driver. Если видите Remove Driver, закройте мастер. После установки перезагрузите ПК и проверьте микрофон и выход по умолчанию. Windows может их изменить.
english.CableUnknown=VB-CABLE installation could not be confirmed. Check Windows devices before retrying. If you installed the driver, restart Windows first. Vox setup will continue.
russian.CableUnknown=Установку VB-CABLE подтвердить не удалось. Проверьте устройства Windows перед повторной попыткой. Если установили драйвер, сначала перезагрузите ПК. Установка Vox продолжится.
english.CableRestart=After restarting, check CABLE Input and CABLE Output in Vox. Keep headphones as your playback device.
russian.CableRestart=После перезагрузки проверьте CABLE Input и CABLE Output в Vox. Оставьте наушники устройством воспроизведения.
[Tasks]
Name: "desktop"; Description: "Создать ярлык на рабочем столе"
[Files]
Source: "Cable.ps1"; Flags: dontcopy
Source: "VBCABLE_Driver_Pack46.zip"; Flags: dontcopy
Source: "..\release\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
Source: "..\docs\README.txt"; DestDir: "{app}"; Flags: ignoreversion; AfterInstall: OfferCable
[Icons]
Name: "{group}\Vox Studio"; Filename: "{app}\Vox.exe"
Name: "{userdesktop}\Vox Studio"; Filename: "{app}\Vox.exe"; Tasks: desktop
[Run]
Filename: "{app}\Vox.exe"; Parameters: "--after-setup"; Flags: postinstall nowait skipifsilent; Description: "Открыть Vox Studio"
Filename: "{app}\Vox.exe"; Parameters: "--after-update"; Flags: nowait skipifnotsilent; Check: RestartVox
[UninstallRun]
Filename: "{app}\Vox.exe"; Parameters: "--remove-startup"; Flags: runhidden waituntilterminated

[Code]
var
  CableRestartRequired: Boolean;

function CableStep(Mode: String): Integer;
var
  Code: Integer;
begin
  Result := 1;
  if Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      '-NoProfile -NonInteractive -File "' + ExpandConstant('{tmp}\Cable.ps1') + '" ' + Mode,
      ExpandConstant('{tmp}'), SW_HIDE, ewWaitUntilTerminated, Code) then
    Result := Code;
  Log(Format('VB-CABLE %s result %d', [Mode, Result]));
end;

procedure OfferCable;
var
  Code: Integer;
begin
  if WizardSilent then Exit;
  try
    ExtractTemporaryFile('Cable.ps1');
    Code := CableStep('Probe');
    if Code = 20 then Exit;
    if Code = 10 then begin
      if MsgBox(CustomMessage('CableOffer'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) <> IDYES then Exit;
      ExtractTemporaryFile('VBCABLE_Driver_Pack46.zip');
      Code := CableStep('Install');
      if Code = 20 then Exit;
      if Code = 30 then begin
        CableRestartRequired := True;
        MsgBox(CustomMessage('CableRestart'), mbInformation, MB_OK);
        Exit;
      end;
    end;
  except
    Log(GetExceptionMessage);
  end;
  MsgBox(CustomMessage('CableUnknown'), mbInformation, MB_OK);
end;

function NeedRestart(): Boolean;
begin
  Result := CableRestartRequired and (not WizardSilent);
end;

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
