; Tucker AI installer script (Inno Setup 6)
; Branding: deep red / glass identity, custom Tucker AI icon.

#define AppName "Tucker AI"
#define AppVersion "1.0.1"
#define AppPublisher "Tucker AI"
#define AppExe "TuckerAI.exe"

[Setup]
AppId={{7C2E9B14-8A3D-4F52-9C61-2D8E0B77A4F1}}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={autopf}\Tucker AI
DefaultGroupName=Tucker AI
UninstallDisplayName=Tucker AI
UninstallDisplayIcon={app}\{#AppExe}
SetupIconFile=..\src\TuckerAI.App\Assets\app.ico
OutputBaseFilename=TuckerAI-Setup-1.0.1
OutputDir=Output
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
ArchitecturesInstallIn64BitMode=x64compatible
LicenseFile=..\docs\LICENSE.txt
WizardImageFile=..\src\TuckerAI.App\Assets\splash.bmp

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Additional icons:"
Name: "startmenu"; Description: "Create a &Start Menu shortcut"; GroupDescription: "Additional icons:"; Flags: checkedonce

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Tucker AI"; Filename: "{app}\{#AppExe}"; Tasks: startmenu
Name: "{group}\Uninstall Tucker AI"; Filename: "{uninstallexe}"; Tasks: startmenu
Name: "{autodesktop}\Tucker AI"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "Launch Tucker AI"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\TuckerAI"
