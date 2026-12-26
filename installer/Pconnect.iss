; Pconnect installer — Inno Setup 6
#define AppName "Pconnect"
#define AppExeName "Pconnect.exe"
#define AppBinary AddBackslash(SourcePath) + "..\dist\" + AppExeName
#define AppFileVersion GetVersionNumbersString(AppBinary)
; The .NET file version is major.minor.patch.0.
#define AppVersion RemoveFileExt(AppFileVersion)

[Setup]
AppId={{8F1E2B4A-3C7D-4E5F-9A6B-1C2D3E4F5A6B}
AppName={#AppName}
AppVersion={#AppVersion}
VersionInfoVersion={#AppFileVersion}
AppPublisher=Pconnect
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
OutputDir=..\dist
OutputBaseFilename={#AppName}-Setup-{#AppVersion}
SetupIconFile=..\assets\Pconnect.ico
Compression=lzma2
SolidCompression=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
WizardStyle=modern

[Files]
Source: "{#AppBinary}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\config.json"; DestDir: "{app}"; Flags: onlyifdoesntexist
Source: "..\assets\Pconnect.png"; DestDir: "{app}\assets"; Flags: ignoreversion

[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; GroupDescription: "Дополнительно:"

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "Запустить {#AppName}"; Flags: nowait postinstall skipifsilent
