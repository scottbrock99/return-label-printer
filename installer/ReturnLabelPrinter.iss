#define MyAppName "Return Label Printer"
#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif
#define MyAppExeName "ReturnLabelPrinter.exe"
; Version is passed in by build-installer.ps1 (read from the .csproj).
; Requires Inno Setup 6.3+ for PNG wizard images.

[Setup]
AppId={{E2B7C4A9-3F61-4D8E-9A52-7C1D0B6F4E83}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher=Return Label Printer
VersionInfoVersion={#MyAppVersion}
DefaultDirName={autopf}\Return Label Printer
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=output
OutputBaseFilename=ReturnLabelPrinter-Setup-{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\assets\AppIcon.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
WizardSmallImageFile=..\assets\WizardSmall.png
WizardImageFile=..\assets\WizardImage.png
; Installs for the current user without an administrator prompt; the user can still choose "all users".
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
ChangesAssociations=yes
CloseApplications=yes

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked
Name: "openwith"; Description: "Add Return Label Printer to ""Open with"" for PDF files (doesn't change your default PDF app)"

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
; "Open with" entry only - the default PDF viewer is left alone.
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "{#MyAppName}"; Flags: uninsdeletekey; Tasks: openwith
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".pdf"; ValueData: ""; Tasks: openwith
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\DefaultIcon"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: openwith
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\shell\open\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: openwith
Root: HKA; Subkey: "Software\Classes\.pdf\OpenWithList\{#MyAppExeName}"; ValueType: none; Flags: uninsdeletekey; Tasks: openwith

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent

[Code]
// Offer to remove version 1.0.x, which was installed as "Amazon Return Label Printer".
const
  OldUninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{6BC558C8-BE87-4A8B-B555-6E0D87898514}_is1';

function FindOldUninstaller(var Cmd: String): Boolean;
begin
  Result := RegQueryStringValue(HKLM64, OldUninstallKey, 'UninstallString', Cmd) or
            RegQueryStringValue(HKLM32, OldUninstallKey, 'UninstallString', Cmd) or
            RegQueryStringValue(HKCU, OldUninstallKey, 'UninstallString', Cmd);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Cmd: String;
  Code: Integer;
begin
  if (CurStep = ssPostInstall) and FindOldUninstaller(Cmd) then
  begin
    if SuppressibleMsgBox('The previous version, "Amazon Return Label Printer", is still installed.' + #13#10 + #13#10 +
         'Remove it now? Your new version is already installed and isn''t affected.',
         mbConfirmation, MB_YESNO, IDYES) = IDYES then
    begin
      // The old copy was installed for all users, so Windows may ask for permission.
      if not ShellExec('', RemoveQuotes(Cmd), '/SILENT /NORESTART', '', SW_SHOW, ewWaitUntilTerminated, Code) then
        SuppressibleMsgBox('The previous version couldn''t be removed automatically. You can remove it from Settings > Apps.',
          mbInformation, MB_OK, IDOK);
    end;
  end;
end;
