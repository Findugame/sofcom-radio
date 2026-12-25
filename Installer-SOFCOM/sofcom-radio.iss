; Installer of SOFCOM Radio, built by publish-sofcom.ps1 with Inno Setup.
; It has its own folder, shortcuts and entry in the Windows program list.
; "Remplacer SRS" only puts the SRS client folder and shortcut away; uninstalling brings them back.
; The SRS server program and the DCS scripts are never touched.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

[Setup]
; Never change AppId: it is how a new version finds and replaces the old one
AppId={{6E0D3C0B-54B7-4E0B-9C57-50FC0A7D10A1}
AppName=SOFCOM Radio
AppVersion={#AppVersion}
AppVerName=SOFCOM Radio {#AppVersion}
AppPublisher=SOFCOM
AppPublisherURL=https://github.com/Findugame/sofcom-radio
DefaultDirName={localappdata}\Programs\SOFCOM Radio
PrivilegesRequired=lowest
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
ShowLanguageDialog=no
WizardStyle=modern
SetupIconFile=..\DCS-SR-Client\Sofcom\logo.ico
UninstallDisplayIcon={app}\SOFCOM Radio.exe
UninstallDisplayName=SOFCOM Radio
OutputDir=..\install-build
OutputBaseFilename=SOFCOM-Radio-{#AppVersion}-Installation
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=no

[Languages]
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"

[Tasks]
Name: "bureau"; Description: "Mettre un raccourci sur le Bureau"
Name: "remplacer"; Description: "Remplacer SRS (tes touches, ton serveur et tes canaux sont repris ; SRS revient si tu désinstalles)"; Check: SrsFound and not IsUpdate

[Files]
Source: "..\sofcom-build\*"; DestDir: "{app}"; Excludes: "SR-ClientRadio.exe,*.pdb,*.so"; Flags: ignoreversion recursesubdirs
Source: "..\sofcom-build\SR-ClientRadio.exe"; DestDir: "{app}"; DestName: "SOFCOM Radio.exe"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\SOFCOM Radio"; Filename: "{app}\SOFCOM Radio.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\SOFCOM Radio"; Filename: "{app}\SOFCOM Radio.exe"; WorkingDir: "{app}"; Tasks: bureau

[Run]
Filename: "{app}\SOFCOM Radio.exe"; WorkingDir: "{app}"; Description: "Ouvrir SOFCOM Radio"; Flags: nowait postinstall skipifsilent
; started by the radio itself, see SofcomUpdate.cs
Filename: "{app}\SOFCOM Radio.exe"; WorkingDir: "{app}"; Flags: nowait; Check: MustReopen

[UninstallDelete]
Type: files; Name: "{app}\clientlog*.txt"

[Code]
const
  ReplacedFolder = 'Client-remplace-par-SOFCOM'; { also in SofcomImport.cs }

function SrsRoot(): String;
begin
  if not RegQueryStringValue(HKCU, 'SOFTWARE\DCS-SR-Standalone', 'SRPathStandalone', Result) or
     not DirExists(Result) then
    Result := ExpandConstant('{commonpf64}\DCS-SimpleRadio-Standalone');
  Result := RemoveBackslashUnlessRoot(Result);
  { this path goes into a command line run as administrator }
  if (Pos('"', Result) > 0) or (Pos('%', Result) > 0) then Result := '';
end;

function IsUpdate(): Boolean;
begin
  Result := ExpandConstant('{param:MAJ|}') <> '';
end;

function MustReopen(): Boolean;
begin
  Result := ExpandConstant('{param:MAJ|}') = 'ouvrir';
end;

function SrsFound(): Boolean;
begin
  Result := (SrsRoot() <> '') and FileExists(SrsRoot() + '\Client\SR-ClientRadio.exe') and
            not DirExists(SrsRoot() + '\' + ReplacedFolder);
end;

{ SRS is in Program Files: Windows asks for the permission }
function RunAsAdmin(Command: String): Boolean;
var
  Code: Integer;
begin
  Result := ShellExec('runas', ExpandConstant('{sys}\cmd.exe'), '/C "' + Command + '"', '', SW_HIDE,
                      ewWaitUntilTerminated, Code) and (Code = 0);
end;

function SrsShortcut(): String;
begin
  Result := ExpandConstant('{commonprograms}\DCS-SRS Client.lnk');
end;

procedure ReplaceSrs();
var
  Away: String;
begin
  Away := SrsRoot() + '\' + ReplacedFolder;
  RunAsAdmin('taskkill /F /IM SR-ClientRadio.exe & ping -n 3 127.0.0.1 >nul & ' +
             'move "' + SrsRoot() + '\Client" "' + Away + '" && ' +
             'if exist "' + SrsShortcut() + '" move "' + SrsShortcut() + '" "' + Away + '\"');
  if not DirExists(Away) then
    SuppressibleMsgBox('SRS est resté en place. La radio est installée à côté, tout va bien.',
                       mbInformation, MB_OK, IDOK);
end;

procedure RestoreSrs();
var
  Away: String;
begin
  Away := SrsRoot() + '\' + ReplacedFolder;
  if (SrsRoot() = '') or not DirExists(Away) or DirExists(SrsRoot() + '\Client') then Exit;

  RunAsAdmin('move "' + Away + '" "' + SrsRoot() + '\Client" && ' +
             'if exist "' + SrsRoot() + '\Client\DCS-SRS Client.lnk" move "' +
             SrsRoot() + '\Client\DCS-SRS Client.lnk" "' + SrsShortcut() + '"');
  if DirExists(Away) and not UninstallSilent() then
    MsgBox('SRS n''a pas été remis en place. Il est gardé dans :' + #13#10 + Away, mbInformation, MB_OK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and WizardIsTaskSelected('remplacer') then ReplaceSrs();
end;

{ The program may be hidden near the clock: ask it to close, then insist }
procedure CloseRadio();
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM "SOFCOM Radio.exe"', '', SW_HIDE, ewWaitUntilTerminated, Code);
  if Code = 0 then
  begin
    Sleep(2000);
    Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM "SOFCOM Radio.exe"', '', SW_HIDE, ewWaitUntilTerminated, Code);
    Sleep(500);
  end;
end;

function IsRadioOpen(): Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{sys}\cmd.exe'),
                 '/C tasklist /FI "IMAGENAME eq SOFCOM Radio.exe" | find /I "SOFCOM Radio.exe"', '', SW_HIDE,
                 ewWaitUntilTerminated, Code) and (Code = 0);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  { the radio is closing by itself }
  if IsUpdate() then Sleep(3000);
  CloseRadio();
  { a radio started as administrator can only be closed by an administrator }
  if IsRadioOpen() then
  begin
    RunAsAdmin('taskkill /F /IM "SOFCOM Radio.exe" & ping -n 2 127.0.0.1 >nul');
    if IsRadioOpen() then
      Result := 'La radio est encore ouverte. Ferme-la, puis relance cette installation.';
  end;
end;

function InitializeUninstall(): Boolean;
begin
  CloseRadio();
  if IsRadioOpen() then RunAsAdmin('taskkill /F /IM "SOFCOM Radio.exe" & ping -n 2 127.0.0.1 >nul');
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then RestoreSrs();

  if (CurUninstallStep = usPostUninstall) and not UninstallSilent() then
    if MsgBox('Effacer aussi tes réglages (touches, serveurs, profils) ?' + #13#10 + #13#10 +
              'Réponds Non si tu vas réinstaller la radio.',
              mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(ExpandConstant('{userappdata}\SOFCOM Radio'), True, True, True);
end;
