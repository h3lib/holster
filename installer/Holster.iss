; Made by build.ps1, which gives Version, Files and Output.
[Setup]
AppId={{6E0B1C52-3B0B-4E0C-9B57-7A4B5C1D9F28}
AppName=Holster
AppVersion={#Version}
AppVerName=Holster {#Version}
AppPublisher=Tom
AppPublisherURL=https://github.com/h3lib/holster
AppSupportURL=https://github.com/h3lib/holster/issues
AppUpdatesURL=https://github.com/h3lib/holster/releases
VersionInfoVersion={#Version}
; For this user only, so Windows asks for no administrator.
PrivilegesRequired=lowest
; Holster, and Venture from it, would inherit this from the last page, and then can't follow the links in Venture's game folder.
RedirectionGuard=no
DefaultDirName={autopf}\Holster
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
CloseApplications=yes
RestartApplications=no
SetupIconFile=..\src\Holster.App\holster.ico
UninstallDisplayIcon={app}\Holster.exe
UninstallDisplayName=Holster
WizardStyle=modern dynamic
Compression=lzma2/max
SolidCompression=yes
OutputDir={#Output}
OutputBaseFilename=Holster-{#Version}-setup

[Messages]
ConfirmUninstall=Remove %1 from this PC?%n%nThe mods and the mod loader stay in your game, and so do your profiles and save backups. To take the loader out too, choose No and do that in Holster first, under Help.

[Tasks]
Name: desktopicon; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#Files}\Holster.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Files}\*.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "licenses\*.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Holster"; Filename: "{app}\Holster.exe"
Name: "{autodesktop}\Holster"; Filename: "{app}\Holster.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Holster.exe"; Description: "{cm:LaunchProgram,Holster}"; Flags: nowait postinstall skipifsilent
; Holster updates itself with this, and wants to be opened again.
Filename: "{app}\Holster.exe"; Flags: nowait skipifnotsilent; Check: Reopens

[Code]
function Reopens: Boolean;
begin
  Result := ExpandConstant('{param:reopen|no}') = 'yes';
end;
