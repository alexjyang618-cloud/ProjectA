; CueSetup.exe: puts Cue where it lives, over the version that is there, and starts it. For one owner, without an administrator.
; Built with Inno Setup 7 by build.ps1:  ISCC /DVersion=0.2.7 /DFiles=..\out\Cue /O..\out\setup Cue.iss

#ifndef Version
  #error Say which version it is: /DVersion=0.2.7
#endif
#ifndef Files
  #error Say where the published Cue is: /DFiles=..\out\Cue
#endif

[Setup]
; Windows knows Cue by this. It must never change, or an update would become a second program.
AppId={{6E0F4F0B-3C1B-4B57-9C39-5C5E2B7C0C1E}
AppName=Cue
AppVersion={#Version}
AppVerName=Cue {#Version}
AppPublisher=Cue
VersionInfoVersion={#Version}
UninstallDisplayName=Cue
UninstallDisplayIcon={app}\Cue.exe

; The folder that Cue also chose for itself before there was an installer (Start/Place.cs).
DefaultDirName={localappdata}\Programs\Cue
UsePreviousAppDir=no
PrivilegesRequired=lowest
MinVersion=10.0.19041
SetupArchitecture=x64
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

; There is nothing to decide, so there is one page with one button. A few seconds later Cue is there.
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
DisableFinishedPage=yes
; Cue is asked to leave below. It has no window that Windows could close.
CloseApplications=no

WizardStyle=modern dynamic
WizardSmallImageFile=orb.png
SetupIconFile=..\src\Cue.App\Ui\Assets\cue.ico
OutputBaseFilename=CueSetup
Compression=lzma2/max
SolidCompression=yes

[Messages]
SetupAppTitle=Cue
SetupWindowTitle=Cue {#Version}
WizardReady=Install Cue {#Version}
ReadyLabel1=This takes a few seconds. Then Cue starts.
ReadyLabel2b=If you have Cue already, this updates it: a Cue that is running closes and comes back, and your scenes, your settings and the speech model stay.
ConfirmUninstall=Remove Cue from this PC? You are asked about your scenes and settings separately.

[InstallDelete]
; Libraries that an older version had and this one has not. Only the program is in this folder: scenes, settings and speech are elsewhere.
Type: files; Name: "{app}\*.dll"
Type: files; Name: "{app}\*.json"
Type: files; Name: "{app}\*.pdb"

[Files]
Source: "{#Files}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Cue"; Filename: "{app}\Cue.exe"; WorkingDir: "{app}"; Comment: "Hold a key, say what you want"

[Registry]
; "Start with Windows" is a switch in Cue's settings. Here it is only taken away with Cue.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "Cue"; Flags: uninsdeletevalue dontcreatekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"; ValueType: none; ValueName: "Cue"; Flags: uninsdeletevalue dontcreatekey

[Run]
Filename: "{app}\Cue.exe"; Flags: nowait

[UninstallDelete]
Type: files; Name: "{app}\*.dll"
Type: files; Name: "{app}\*.json"
Type: files; Name: "{app}\*.pdb"
Type: dirifempty; Name: "{app}"

[Code]
const
  { The names are in Program.cs. }
  Running = 'Local\Cue.OneAtATime';
  Leave = 'Local\Cue.Leave';
  MayChange = 2;

function OpenEvent(Access: DWORD; Inherit: BOOL; Name: String): THandle; external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(Event: THandle): BOOL; external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): BOOL; external 'CloseHandle@kernel32.dll stdcall';

{ Asks the Cue that runs to leave, wherever it was started from, and waits until it is gone. It saves what it has to by itself. }
function CueIsGone: Boolean;
var
  Event: THandle;
  Tries: Integer;
begin
  for Tries := 1 to 60 do
  begin
    if not CheckForMutexes(Running) then
    begin
      { Its files stay locked for a moment longer. }
      if Tries > 1 then Sleep(700);
      Result := True;
      Exit;
    end;
    { Again now and then: a Cue that is only just starting forgets old wishes to leave. }
    if Tries mod 10 = 1 then
    begin
      Event := OpenEvent(MayChange, False, Leave);
      if Event <> 0 then
      begin
        SetEvent(Event);
        CloseHandle(Event);
      end;
    end;
    Sleep(250);
  end;
  Result := False;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  if CueIsGone then
    Result := ''
  else
    Result := 'Cue is still running and did not close by itself. Quit it from its icon by the clock, then open this file again.';
end;

function InitializeUninstall: Boolean;
begin
  Result := CueIsGone;
  if not Result then
    SuppressibleMsgBox('Cue is still running and did not close by itself. Quit it from its icon by the clock, then try again.', mbError, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
  if (Step <> usPostUninstall) or UninstallSilent then Exit;
  { What the owner made is theirs. It goes only when they say so, and the button that keeps it is the one Enter presses. }
  if MsgBox('Cue is removed.' + #13#10#13#10 + 'Do you also want to delete your scenes, your settings, what Cue remembers, the requests it kept with their sound, and the speech model? This cannot be undone.',
    mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
  begin
    DelTree(ExpandConstant('{userappdata}\Cue'), True, True, True);
    DelTree(ExpandConstant('{localappdata}\Cue'), True, True, True);
  end;
end;
