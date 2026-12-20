[Setup]
AppId=VoxStudio5
AppMutex=Local\VoxStudio5
CloseApplications=no
AppName=Vox Studio
AppVersion=7.0.0
DefaultDirName={localappdata}\Programs\Vox Studio
DefaultGroupName=Vox Studio
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
OutputDir=installer
OutputBaseFilename=VoxStudio-Setup
SetupIconFile=Vox.ico
UninstallDisplayIcon={app}\Vox.exe
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
[Tasks]
Name: "desktop"; Description: "Создать ярлык на рабочем столе"
[Files]
Source: "release\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
Source: "README.txt"; DestDir: "{app}"
[Icons]
Name: "{group}\Vox Studio"; Filename: "{app}\Vox.exe"
Name: "{userdesktop}\Vox Studio"; Filename: "{app}\Vox.exe"; Tasks: desktop
[Run]
Filename: "{app}\Vox.exe"; Flags: postinstall nowait skipifsilent; Description: "Открыть Vox Studio"
[UninstallRun]
Filename: "{app}\Vox.exe"; Parameters: "--remove-startup"; Flags: runhidden waituntilterminated



