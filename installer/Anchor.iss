; Per-user installer. Built by scripts\package.ps1, which passes AppVersion.
#ifndef AppVersion
  #define AppVersion "1.0.4"
#endif

[Setup]
; Never change AppId: it is how an upgrade finds the installed copy, also one from when the app was called Stickly.
; An upgrade stays in the folder of the installed copy.
AppId={{6E0B7E0C-6B1B-4B1C-9B57-3C2A5D9E41F7}
AppName=Anchor
AppVersion={#AppVersion}
AppVerName=Anchor {#AppVersion}
VersionInfoVersion={#AppVersion}
PrivilegesRequired=lowest
DefaultDirName={autopf}\Anchor
DisableProgramGroupPage=yes
DefaultGroupName=Anchor
UninstallDisplayIcon={app}\Anchor.exe
UninstallDisplayName=Anchor
; Microsoft allows seven of the bundled files to be passed on only to people who agree to terms.
LicenseFile=..\assets\Terms-of-Use.txt
SetupIconFile=..\assets\icons\anchor.ico
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
OutputDir=..\release
OutputBaseFilename=Anchor-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; An upgrade asks a running Anchor to save and close through the Windows Restart Manager.
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

; What Stickly, the old name, leaves in the same folder. Its notes are never touched here. The shortcuts come first: the check looks for the old program.
[InstallDelete]
Type: files; Name: "{autoprograms}\Stickly.lnk"; Check: HasStickly
Type: files; Name: "{autodesktop}\Stickly.lnk"; Check: HasStickly
Type: files; Name: "{app}\Stickly.exe"
Type: files; Name: "{app}\Stickly.dll"
Type: files; Name: "{app}\Stickly.deps.json"
Type: files; Name: "{app}\Stickly.runtimeconfig.json"
Type: files; Name: "{app}\Stickly.Core.dll"
Type: files; Name: "{app}\Stickly.Infrastructure.dll"
Type: files; Name: "{app}\Stickly.Windows.dll"

[Files]
Source: "..\release\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
Source: "..\assets\Terms-of-Use.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\assets\Third-Party-Licences.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Anchor"; Filename: "{app}\Anchor.exe"
Name: "{autodesktop}\Anchor"; Filename: "{app}\Anchor.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Anchor.exe"; Description: "{cm:LaunchProgram,Anchor}"; Flags: nowait postinstall skipifsilent

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  ApprovedKey = 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run';

function HasStickly(): Boolean;
begin
  Result := FileExists(ExpandConstant('{app}\Stickly.exe'));
end;

{ Start at sign-in moves to the new name, together with an "off" chosen in Task Manager. Another program called Stickly is left alone. }
procedure CurStepChanged(CurStep: TSetupStep);
var
  Old: String;
  State: AnsiString;
begin
  if (CurStep = ssPostInstall) and RegQueryStringValue(HKCU, RunKey, 'Stickly', Old)
    and (Pos(Lowercase(ExpandConstant('{app}\Stickly.exe')), Lowercase(Old)) > 0) then
  begin
    RegWriteStringValue(HKCU, RunKey, 'Anchor', '"' + ExpandConstant('{app}\Anchor.exe') + '" --startup');
    if RegQueryBinaryValue(HKCU, ApprovedKey, 'Stickly', State) then
      RegWriteBinaryValue(HKCU, ApprovedKey, 'Anchor', State);
    RegDeleteValue(HKCU, RunKey, 'Stickly');
    RegDeleteValue(HKCU, ApprovedKey, 'Stickly');
  end;
end;

function InitializeUninstall(): Boolean;
begin
  Result := True;
  while Result and CheckForMutexes('Anchor-installed-running') do
    if UninstallSilent then
      Result := False
    else
      Result := MsgBox('Anchor is running. Right-click its icon near the clock and choose Exit, then press OK.', mbInformation, MB_OKCANCEL) = IDOK;
end;

function Holds(Pattern: String): Boolean;
var
  Found: TFindRec;
begin
  Result := FindFirst(Pattern, Found);
  if Result then FindClose(Found);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Data, OldData, Command: String;
  HasData, HasOld: Boolean;
begin
  { Anchor itself writes this when "Open at sign-in" is turned on. An entry that starts another program is left alone. }
  if (CurUninstallStep = usUninstall) and RegQueryStringValue(HKCU, RunKey, 'Anchor', Command)
    and (Pos(Lowercase(ExpandConstant('{app}\Anchor.exe')), Lowercase(Command)) > 0) then
  begin
    RegDeleteValue(HKCU, RunKey, 'Anchor');
    RegDeleteValue(HKCU, ApprovedKey, 'Anchor');
  end;

  Data := ExpandConstant('{localappdata}\Anchor');
  OldData := ExpandConstant('{localappdata}\Stickly'); { the originals that Anchor copied on its first start }
  HasData := Holds(Data + '\anchor.db*') or Holds(Data + '\backups\*.anchorbackup'); { otherwise the folder belongs to another program }
  HasOld := FileExists(OldData + '\stickly.db');
  { Notes are kept unless the user chooses otherwise. "No" is the default, and a silent uninstall never asks. }
  if (CurUninstallStep = usPostUninstall) and (not UninstallSilent) and (HasData or HasOld) then
    if MsgBox('Your notes are still on this PC, so you can reinstall Anchor later.' + #13#10#13#10 + 'Do you also want to delete all notes, settings and automatic backups, including those from Stickly? This cannot be undone.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    begin
      if HasData then DelTree(Data, True, True, True);
      if HasOld then DelTree(OldData, True, True, True);
    end;
end;
