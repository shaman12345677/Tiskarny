; Inno Setup 6 — instalátor Sledování tiskáren (Windows Server x64)
; Sestavení: scripts\sestavit.ps1 (volá ISCC s /DMyAppVersion=…)

#ifndef MyAppVersion
  #define MyAppVersion "0.0.0"
#endif

#define MyAppName "Sledování tiskáren"
#define MyAppPublisher "Tiskarny"
#define MyAppExe "Tiskarny.exe"
#define MyAppURL "https://github.com/shaman12345677/Tiskarny"
#define MyAppId "{{A7C3E9F1-4B2D-4E8A-9C1F-6D5E8A2B3C40}"

[Setup]
AppId={#MyAppId}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
DefaultDirName={autopf}\Tiskarny
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
LicenseFile=
OutputDir=..\dist
OutputBaseFilename=Tiskarny-{#MyAppVersion}-win-x64-setup
SetupIconFile=tiskarny.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
UninstallDisplayName={#MyAppName}
UninstallDisplayIcon={app}\tiskarny.ico
CloseApplications=force
RestartApplications=no
VersionInfoVersion={#MyAppVersion}.0
VersionInfoProductName={#MyAppName}
VersionInfoCompany={#MyAppPublisher}

[Languages]
Name: "czech"; MessagesFile: "compiler:Languages\Czech.isl"

[Tasks]
Name: "desktopicon"; Description: "Vytvořit zástupce na ploše"; GroupDescription: "Další volby:"; Flags: unchecked

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "tiskarny.ico"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\Otevřít {#MyAppName}"; Filename: "{sys}\cmd.exe"; Parameters: "/C start http://localhost:{code:GetPort}"; WorkingDir: "{app}"; IconFilename: "{app}\tiskarny.ico"; IconIndex: 0; Flags: runminimized
Name: "{group}\Odinstalovat {#MyAppName}"; Filename: "{uninstallexe}"; IconFilename: "{app}\tiskarny.ico"; IconIndex: 0
Name: "{autodesktop}\Otevřít {#MyAppName}"; Filename: "{sys}\cmd.exe"; Parameters: "/C start http://localhost:{code:GetPort}"; WorkingDir: "{app}"; IconFilename: "{app}\tiskarny.ico"; IconIndex: 0; Flags: runminimized; Tasks: desktopicon

[Code]
var
  PortPage: TInputQueryWizardPage;
  PortValue: string;

function CmdLineParam(const Name: string): string;
var
  I, Len: Integer;
  S, Prefix: string;
begin
  Result := '';
  Prefix := '/' + Name + '=';
  for I := 1 to ParamCount do
  begin
    S := ParamStr(I);
    Len := Length(Prefix);
    if (Length(S) > Len) and (CompareText(Copy(S, 1, Len), Prefix) = 0) then
    begin
      Result := Copy(S, Len + 1, MaxInt);
      Exit;
    end;
  end;
end;

function GetPort(Param: string): string;
begin
  if PortValue = '' then
    Result := '5080'
  else
    Result := PortValue;
end;

procedure InitializeWizard;
var
  FromCmd: string;
begin
  PortPage := CreateInputQueryPage(wpSelectDir,
    'Port webu',
    'Na kterém TCP portu má běžet webové rozhraní?',
    'Výchozí je 5080. Instalátor otevře tento port ve Windows Firewallu a nastaví službu.');
  PortPage.Add('Port:', False);
  FromCmd := Trim(CmdLineParam('PORT'));
  if FromCmd <> '' then
    PortPage.Values[0] := FromCmd
  else
    PortPage.Values[0] := '5080';
  PortValue := Trim(PortPage.Values[0]);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Port: Integer;
begin
  Result := True;
  if CurPageID = PortPage.ID then
  begin
    Port := StrToIntDef(Trim(PortPage.Values[0]), 0);
    if (Port < 1) or (Port > 65535) then
    begin
      MsgBox('Zadejte port v rozsahu 1–65535.', mbError, MB_OK);
      Result := False;
    end
    else
      PortValue := IntToStr(Port);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): string;
var
  ResultCode: Integer;
begin
  Result := '';
  NeedsRestart := False;
  // Zastavit běžící službu před přepsáním souborů
  Exec(ExpandConstant('{sys}\sc.exe'), 'stop Tiskarny', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(1500);
end;

function Ps(const Args: string): Integer;
var
  ResultCode: Integer;
begin
  if not Exec(
    ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -ExecutionPolicy Bypass ' + Args,
    '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
  begin
    Result := -1;
    Exit;
  end;
  Result := ResultCode;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Port, AppDir, Cmd: string;
  Code: Integer;
begin
  if CurStep <> ssPostInstall then
    Exit;

  PortValue := Trim(PortPage.Values[0]);
  if PortValue = '' then
    PortValue := '5080';
  Port := GetPort('');
  AppDir := ExpandConstant('{app}');

  Cmd :=
    '-File "' + AppDir + '\instalace.ps1" ' +
    '-Zdroj "' + AppDir + '" ' +
    '-Cil "' + AppDir + '" ' +
    '-Port ' + Port;

  Code := Ps(Cmd);
  if Code <> 0 then
    MsgBox(
      'Soubory jsou nainstalované, ale konfigurace služby selhala (kód ' + IntToStr(Code) + ').' + #13#10 +
      'Spusťte jako správce:' + #13#10 +
      'powershell -ExecutionPolicy Bypass -File "' + AppDir + '\instalace.ps1" -Port ' + Port,
      mbError, MB_OK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode: Integer;
  AppDir: string;
begin
  if CurUninstallStep <> usUninstall then
    Exit;

  AppDir := ExpandConstant('{app}');
  // Stejné chování jako odinstalace.ps1 bez -SmazatData: služba pryč, data zůstanou
  if FileExists(AppDir + '\odinstalace.ps1') then
  begin
    Ps('-File "' + AppDir + '\odinstalace.ps1" -PonechatProgram');
  end
  else
  begin
    Exec(ExpandConstant('{sys}\sc.exe'), 'stop Tiskarny', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Sleep(1000);
    Exec(ExpandConstant('{sys}\sc.exe'), 'delete Tiskarny', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end;
end;
