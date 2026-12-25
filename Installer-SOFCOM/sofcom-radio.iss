; Installer of SOFCOM Radio, built by publish-sofcom.ps1 with Inno Setup.
; It never touches SRS: other folder, other shortcuts, other entry in the Windows program list.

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
OutputBaseFilename=SOFCOM-Radio-Installation
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=no

[Languages]
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"

[Tasks]
Name: "bureau"; Description: "Mettre un raccourci sur le Bureau"

[Files]
Source: "..\sofcom-build\*"; DestDir: "{app}"; Excludes: "SR-ClientRadio.exe,*.pdb,*.so"; Flags: ignoreversion recursesubdirs
Source: "..\sofcom-build\SR-ClientRadio.exe"; DestDir: "{app}"; DestName: "SOFCOM Radio.exe"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\SOFCOM Radio"; Filename: "{app}\SOFCOM Radio.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\SOFCOM Radio"; Filename: "{app}\SOFCOM Radio.exe"; WorkingDir: "{app}"; Tasks: bureau

[Run]
Filename: "{app}\SOFCOM Radio.exe"; WorkingDir: "{app}"; Description: "Ouvrir SOFCOM Radio"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: files; Name: "{app}\clientlog*.txt"

[Code]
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

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  CloseRadio();
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  CloseRadio();
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent() then
    if MsgBox('Effacer aussi tes réglages (touches, serveurs, profils) ?' + #13#10 + #13#10 +
              'Réponds Non si tu vas réinstaller la radio.',
              mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(ExpandConstant('{userappdata}\SOFCOM Radio'), True, True, True);
end;
