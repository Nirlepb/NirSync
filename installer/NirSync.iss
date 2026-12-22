; NirSync Inno Setup Installer Script
; Install Inno Setup 6 (https://jrsoftware.org/isinfo.php) and run:
;   dotnet publish src/NirSync.App/NirSync.App.csproj -c Release -r win-x64 --self-contained false -o publish/app
;   iscc installer/NirSync.iss

[Setup]
AppName=NirSync
AppVersion=0.1.0
AppPublisher=NirSync Contributors
DefaultDirName={autopf}\NirSync
DefaultGroupName=NirSync
OutputDir=output
OutputBaseFilename=NirSync-Setup-0.1.0
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest

[Files]
Source: "..\publish\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\NirSync"; Filename: "{app}\NirSync.exe"
Name: "{autodesktop}\NirSync"; Filename: "{app}\NirSync.exe"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional icons:"; Flags: unchecked

[Run]
Filename: "{app}\NirSync.exe"; Description: "Launch NirSync"; Flags: nowait postinstall skipifsilent
