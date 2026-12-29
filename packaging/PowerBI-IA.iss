#define AppVersion "1.2.0"
[Setup]
AppId={{55F3160C-A531-4335-B629-1869B12635DB}
AppName=Power BI + IA
AppVersion={#AppVersion}
AppPublisher=Power BI + IA
DefaultDirName={localappdata}\Programs\PowerBI-IA
DefaultGroupName=Power BI + IA
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\dist\Entrega-1.2.0
OutputBaseFilename=PowerBI-IA-Setup-1.2.0
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\src\PowerBI.IA\Assets\app.ico
UninstallDisplayIcon={app}\PowerBI.IA.exe
CloseApplications=yes
RestartApplications=no
SetupLogging=yes
DisableProgramGroupPage=yes

[Languages]
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: desktopicon; Description: "Crear un acceso directo en el escritorio"; Flags: checkedonce

[Files]
Source: "..\dist\PowerBI-IA\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb,VALIDACION.md"
Source: "Instalar-requisitos.bat"; DestDir: "{app}"; Flags: ignoreversion
Source: "Instalar-requisitos.ps1"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\Power BI + IA"; Filename: "{app}\PowerBI.IA.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\Power BI + IA"; Filename: "{app}\PowerBI.IA.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\Instalar-requisitos.bat"; Description: "Preparar los requisitos (requiere Internet; instala Power BI Desktop si falta)"; Flags: postinstall shellexec skipifsilent unchecked
Filename: "{app}\PowerBI.IA.exe"; Description: "Abrir Power BI + IA"; Flags: postinstall nowait skipifsilent unchecked
