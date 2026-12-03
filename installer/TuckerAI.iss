; Tucker AI installer script (Inno Setup 6)
; Branding: deep red / glass identity, custom Tucker AI icon.

#define AppName "Tucker AI"
#define AppVersion "1.1.0"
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
OutputBaseFilename=TuckerAI-Setup-1.1.0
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
Name: "ollama"; Description: "Install the free local AI runtime (Ollama, about 700 MB)"; GroupDescription: "Optional:"

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Tucker AI"; Filename: "{app}\{#AppExe}"; Tasks: startmenu
Name: "{group}\Uninstall Tucker AI"; Filename: "{uninstallexe}"; Tasks: startmenu
Name: "{autodesktop}\Tucker AI"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{sys}\curl.exe"; Parameters: "-L -o ""{tmp}\OllamaSetup.exe"" https://ollama.com/download/OllamaSetup.exe"; Flags: runhidden waituntilterminated; Tasks: ollama; StatusMsg: "Downloading the local AI runtime (Ollama)..."; Check: OllamaMissing
Filename: "{tmp}\OllamaSetup.exe"; Parameters: "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART"; Flags: runhidden; Tasks: ollama; StatusMsg: "Installing the local AI runtime..."
Filename: "{app}\{#AppExe}"; Description: "Launch Tucker AI"; Flags: nowait postinstall skipifsilent

[Code]
function OllamaMissing: Boolean;
begin
  { Only fetch Ollama when it is not already installed. }
  Result := not FileExists(ExpandConstant('{localappdata}\Programs\Ollama\ollama.exe'));
end;

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\TuckerAI"
