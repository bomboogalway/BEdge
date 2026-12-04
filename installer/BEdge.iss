; BEdge – Microsoft Edge Removal Tool Installer Script (Inno Setup 7)
; Supports both 64-bit (x64) and 32-bit (x86) builds, plus Installable vs Portable deployment choice.
; Usage:
;   ISCC.exe /DArch=x64 installer\BEdge.iss
;   ISCC.exe /DArch=x86 installer\BEdge.iss

#ifndef Arch
  #define Arch "x64"
#endif

#define MyAppName "BEdge – Microsoft Edge Removal Tool"
#define MyAppShortName "BEdge"
#ifndef MyAppVersion
  #define MyAppVersion "1.6.2"
#endif
#define MyAppPublisher "Bomboo Galway Design Company"
#define MyAppURL "https://bomboogalway.com"
#define MyAppExeName "BEdge.exe"

#if Arch == "x64"
  #define MyArchLabel "64-bit (x64)"
  #define MyBinPath "..\src\BEdge\bin\Release\x64\net48\BEdge.exe"
#else
  #define MyArchLabel "32-bit (x86)"
  #define MyBinPath "..\src\BEdge\bin\Release\x86\net48\BEdge.exe"
#endif

[Setup]
AppId={{8F64D4A2-3B9C-4E1A-9E67-B3D9E010B3D6}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion} ({#MyArchLabel})
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DefaultDirName={autopf}\BEdge
DefaultGroupName=BEdge
AllowNoIcons=yes
#if Arch == "x64"
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
MinVersion=10.0
OutputDir=..\dist
OutputBaseFilename=BEdge_Setup_{#Arch}
SetupIconFile=..\src\BEdge\Assets\BEdge.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName} ({#MyArchLabel})
Uninstallable=IsStandardInstall
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern dynamic
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
DisableProgramGroupPage=yes
CloseApplications=yes
RestartApplications=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked; Check: IsStandardInstall

[Files]
Source: "{#MyBinPath}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\src\BEdge\Assets\BEdge.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\RELEASE_NOTES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "portable.mode"; DestDir: "{app}"; Flags: ignoreversion; Check: IsPortableMode

[Icons]
Name: "{group}\BEdge – Microsoft Edge Removal Tool"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\BEdge.ico"; Check: IsStandardInstall
Name: "{group}\Documentation (README)"; Filename: "{app}\README.md"; Check: IsStandardInstall
Name: "{group}\Release Notes"; Filename: "{app}\RELEASE_NOTES.md"; Check: IsStandardInstall
Name: "{group}\Uninstall BEdge"; Filename: "{uninstallexe}"; Check: IsStandardInstall
Name: "{autodesktop}\BEdge"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\BEdge.ico"; Tasks: desktopicon; Check: IsStandardInstall

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppShortName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent unchecked shellexec
Filename: "{app}\{#MyAppExeName}"; Flags: nowait postinstall skipifnotsilent shellexec

[Code]
var
  InstallTypePage: TInputOptionWizardPage;

function IsPortableMode: Boolean;
begin
  Result := Assigned(InstallTypePage) and (InstallTypePage.SelectedValueIndex = 1);
end;

function IsStandardInstall: Boolean;
begin
  Result := not IsPortableMode;
end;

procedure InitializeWizard;
begin
  InstallTypePage := CreateInputOptionPage(
    wpWelcome,
    'Deployment Mode ({#MyArchLabel})',
    'Choose how you want to deploy BEdge on this computer.',
    'Select Standard Installation to integrate with Windows, or Portable Deployment to run from a standalone folder or USB drive without modifying Windows Apps & Features.',
    True,
    False
  );
  InstallTypePage.Add('Standard Installation (Recommended) — Install to Program Files / AppData with Start Menu shortcuts and an uninstaller.');
  InstallTypePage.Add('Portable Deployment — Extract BEdge with portable.mode to any folder or USB drive (stores logs, backups, and settings in Data\; no shortcuts or uninstaller entries).');
  InstallTypePage.SelectedValueIndex := 0;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID = InstallTypePage.ID then
  begin
    if IsPortableMode then
      WizardForm.DirEdit.Text := ExpandConstant('{userdesktop}\BEdge_Portable_{#Arch}')
    else
      WizardForm.DirEdit.Text := ExpandConstant('{autopf}\BEdge');
  end;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;
  if (PageID = wpSelectTasks) and IsPortableMode then
    Result := True;
end;
