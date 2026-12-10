; PatientFlow Čakáreň – inštalátor (Inno Setup 7)
;
; Jeden setup.exe so sprievodcom, ktorý nájde starú ACekarnu, ukáže, čo prevezme, zazálohuje ju
; a prevedie na PatientFlow. Samotnú migráciu robí PatientFlow.Migrate.exe (testovaný automaticky).
;
; Kompilácia:   build\publish.ps1   (dotnet publish + ISCC.exe installer\PatientFlow.iss)
;
; Tichá inštalácia pre IT (GPO, Intune Win32 app):
;   setup.exe /VERYSILENT /SUPPRESSMSGBOXES /MIGRATE=auto /MODE=playlist /CUTOVER=parallel /LOG=C:\Temp\patientflow.log
; Parametre:
;   /MIGRATE=auto|none          auto = migrovať, ak sa nájde CEKARNA.INI (predvolené)
;   /SOURCE=C:\acekarna         kde je stará ACekarna
;   /MODE=playlist|powerpoint|libreoffice
;   /CUTOVER=parallel|replace   súbežný test alebo úplné nahradenie
;   /NOPRESENTATIONS /NOARCHIVE /NOBACKUP /NOSETTINGS
;   /PORT=8080 /APIKEY=... /CENTRAL=https://... /SITE="Názov pracoviska"
; Odinštalácia: unins000.exe /VERYSILENT /ROLLBACK=1  (obnoví starú ACekarnu zo zálohy)

#define AppName "PatientFlow Čakáreň"
#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\publish"
#endif

[Setup]
AppId={{8B7C2A4E-5D1F-4C3B-9A6E-2F0D1C7B9E41}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=PatientFlow
DefaultDirName={autopf}\PatientFlow
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
UsePreviousAppDir=yes
OutputDir=Output
OutputBaseFilename=PatientFlow-Cakaren-Setup-{#AppVersion}
; 64-bit inštalátor (Inno Setup 7): ArchitecturesAllowed a InstallIn64BitMode = x64compatible
SetupArchitecture=x64
PrivilegesRequired=admin
; Windows 10 1809 a novší, Windows 11
MinVersion=10.0.17763
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
SetupLogging=yes
CloseApplications=yes
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\player\PatientFlow.Player.exe
; Podpis certifikátom (inak SmartScreen varuje). Nastavte SignTool v ISCC: /Ssigntool="signtool.exe sign /fd sha256 /tr http://timestamp.example /td sha256 $f"
#ifdef SignToolName
SignTool={#SignToolName}
#endif

[Languages]
#if FileExists(CompilerPath + "Languages\Slovak.isl")
Name: "sk"; MessagesFile: "compiler:Languages\Slovak.isl"
#else
Name: "cs"; MessagesFile: "compiler:Languages\Czech.isl"
#endif

[Files]
Source: "{#PublishDir}\service\*"; DestDir: "{app}\service"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#PublishDir}\player\*"; DestDir: "{app}\player"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#PublishDir}\migrate\*"; DestDir: "{app}\tools"; Flags: ignoreversion recursesubdirs createallsubdirs
#if FileExists(SourcePath + "redist\MicrosoftEdgeWebview2Setup.exe")
Source: "redist\MicrosoftEdgeWebview2Setup.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall; Check: NeedsWebView2
#define HasWebView2Bootstrapper
#endif

[Dirs]
Name: "{commonappdata}\PatientFlow"
; personál môže kopírovať médiá do priečinka import
Name: "{commonappdata}\PatientFlow\import"; Permissions: users-modify

[Registry]
; prehrávač sa spúšťa pri prihlásení (služba nemôže kresliť na obrazovku); adresu si zistí z endpoint.json
Root: HKLM; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "PatientFlowPlayer"; ValueData: """{app}\player\PatientFlow.Player.exe"""; Flags: uninsdeletevalue

[INI]
Filename: "{group}\Konzola PatientFlow.url"; Section: "InternetShortcut"; Key: "URL"; String: "http://localhost:{code:GetPort}/"

[Icons]
Name: "{group}\Prehrávač PatientFlow"; Filename: "{app}\player\PatientFlow.Player.exe"
Name: "{group}\Odinštalovať {#AppName}"; Filename: "{uninstallexe}"

[Run]
#ifdef HasWebView2Bootstrapper
Filename: "{tmp}\MicrosoftEdgeWebview2Setup.exe"; Parameters: "/silent /install"; StatusMsg: "Inštalujem WebView2 runtime..."; Flags: waituntilterminated; Check: NeedsWebView2
#endif
Filename: "{app}\tools\PatientFlow.Migrate.exe"; Parameters: "{code:MigrateParams}"; StatusMsg: "Preberám nastavenia a prezentácie zo starej ACekarny..."; Flags: runhidden waituntilterminated; Check: ShouldRunMigrate
Filename: "{sys}\sc.exe"; Parameters: "create PatientFlow binPath= ""{app}\service\PatientFlow.Service.exe"" start= delayed-auto DisplayName= ""PatientFlow Čakáreň"""; Flags: runhidden waituntilterminated; Check: not ServiceExists
Filename: "{sys}\sc.exe"; Parameters: "description PatientFlow ""Vyvolávanie pacientov v čakárni: číta XML z NIS, REST API a webová konzola."""; Flags: runhidden waituntilterminated
Filename: "{sys}\sc.exe"; Parameters: "failure PatientFlow reset= 86400 actions= restart/5000/restart/10000/restart/60000"; Flags: runhidden waituntilterminated
Filename: "{sys}\sc.exe"; Parameters: "start PatientFlow"; StatusMsg: "Spúšťam službu PatientFlow..."; Flags: runhidden waituntilterminated
Filename: "{app}\player\PatientFlow.Player.exe"; StatusMsg: "Spúšťam prehrávač..."; Flags: nowait runasoriginaluser skipifsilent
Filename: "http://localhost:{code:GetPort}/"; Description: "Otvoriť konzolu PatientFlow"; Flags: shellexec postinstall nowait skipifsilent
Filename: "{sys}\curl.exe"; Parameters: "-s -X POST -H ""Content-Type: application/json"" -d ""{{\""patientNo\"":\""999\""}"" http://localhost:{code:GetPort}/api/v1/calls"; Description: "Testovacie vyvolanie (číslo 999 na TV)"; Flags: postinstall runhidden unchecked skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/IM PatientFlow.Player.exe /F"; Flags: runhidden; RunOnceId: "KillPlayer"
Filename: "{sys}\sc.exe"; Parameters: "stop PatientFlow"; Flags: runhidden waituntilterminated; RunOnceId: "StopService"
Filename: "{sys}\sc.exe"; Parameters: "delete PatientFlow"; Flags: runhidden waituntilterminated; RunOnceId: "DeleteService"

[Code]
var
  LegacyPage: TInputOptionWizardPage;
  LegacyDirPage: TInputDirWizardPage;
  ItemsPage: TInputOptionWizardPage;
  ModePage: TInputOptionWizardPage;
  CutoverPage: TInputOptionWizardPage;
  ConsolePage: TInputQueryWizardPage;
  IsUpgrade: Boolean;

function Param(const Name, Default: String): String;
begin
  Result := ExpandConstant('{param:' + Name + '|' + Default + '}');
end;

function HasSwitch(const Name: String): Boolean;
var I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), '/' + Name) = 0 then Result := True;
end;

function IniFile: String;
begin
  Result := AddBackslash(LegacyDirPage.Values[0]) + 'CEKARNA.INI';
end;

function LegacyFound(const Dir: String): Boolean;
begin
  Result := FileExists(AddBackslash(Dir) + 'CEKARNA.INI');
end;

function HasPowerPoint: Boolean;
begin
  Result := RegKeyExists(HKCR, 'PowerPoint.Application\CLSID');
end;

function HasLibreOffice: Boolean;
begin
  Result := FileExists(ExpandConstant('{commonpf64}\LibreOffice\program\soffice.exe')) or
            FileExists(ExpandConstant('{commonpf32}\LibreOffice\program\soffice.exe'));
end;

function NeedsWebView2: Boolean;
begin
  // WebView2 Evergreen runtime (na Windows 10/11 býva už nainštalovaný)
  Result := not (RegValueExists(HKLM, 'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv') or
                 RegValueExists(HKCU, 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv'));
end;

function ServiceExists: Boolean;
begin
  Result := RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\PatientFlow');
end;

function NewApiKey: String;
var I: Integer;
begin
  Result := '';
  for I := 1 to 48 do
    Result := Result + Copy('0123456789abcdef', Random(16) + 1, 1);
end;

function Migrating: Boolean;
begin
  Result := LegacyPage.SelectedValueIndex = 0;
end;

function ShouldRunMigrate: Boolean;
begin
  // pri aktualizácii sa nastavenia nemenia, iba ak si to používateľ výslovne zvolil
  Result := (not IsUpgrade) or Migrating;
end;

function GetPort(Param: String): String;
begin
  Result := ConsolePage.Values[0];
  if Result = '' then Result := '8080';
end;

function IniValue(const Key: String): String;
begin
  Result := GetIniString('CEKARNA', Key, '', IniFile);
  if Result = '' then Result := '(chýba)';
end;

function PresentationLabel(const Caption, Key: String): String;
var P: String;
begin
  P := GetIniString('CEKARNA', Key, '', IniFile);
  if P = '' then
    Result := Caption + ': nenastavená'
  else
  begin
    if (Pos(':', P) = 0) and (Copy(P, 1, 2) <> '\\') then P := AddBackslash(LegacyDirPage.Values[0]) + P;
    if FileExists(P) then
      Result := Caption + ': ' + ExtractFileName(P)
    else
      Result := Caption + ': ' + ExtractFileName(P) + '  (CHÝBA)';
  end;
end;

procedure InitializeWizard;
var Dir, Mode, Cutover: String;
begin
  IsUpgrade := RegKeyExists(HKLM, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{8B7C2A4E-5D1F-4C3B-9A6E-2F0D1C7B9E41}_is1');
  Dir := Param('SOURCE', 'C:\acekarna');

  LegacyPage := CreateInputOptionPage(wpSelectDir, 'Stará ACekarna',
    'Prevzatie nastavení a prezentácií zo starej ACekarny',
    'Sprievodca hľadá starú ACekarnu (CEKARNA.INI, prezentácie, autoštart). Pred každou zmenou ju zazálohuje, pôvodné súbory nemaže.',
    True, False);
  if LegacyFound(Dir) then
    LegacyPage.Add('Previesť starú ACekarnu z ' + Dir + ' na PatientFlow (odporúčané)')
  else
    LegacyPage.Add('Previesť starú ACekarnu na PatientFlow (cestu zadáte na ďalšej stránke)');
  LegacyPage.Add('Čistá inštalácia bez migrácie');
  if (CompareText(Param('MIGRATE', 'auto'), 'none') = 0) or IsUpgrade or not LegacyFound(Dir) then
    LegacyPage.SelectedValueIndex := 1
  else
    LegacyPage.SelectedValueIndex := 0;

  LegacyDirPage := CreateInputDirPage(LegacyPage.ID, 'Umiestnenie starej ACekarny',
    'Kde je nainštalovaná ACekarna?', 'Priečinok, v ktorom je CEKARNA.INI:', False, '');
  LegacyDirPage.Add('');
  LegacyDirPage.Values[0] := Dir;

  ItemsPage := CreateInputOptionPage(LegacyDirPage.ID, 'Čo sa prevezme',
    'Vyberte, čo sa prenesie do PatientFlow', 'Chýbajúci súbor je označený ako CHÝBA.', False, False);
  ItemsPage.Add('Nastavenia z CEKARNA.INI');
  ItemsPage.Add('Prezentácie (Presentace1, Presentace2) do knižnice médií');
  ItemsPage.Add('Celý priečinok prezentace do zálohy (staré verzie)');
  ItemsPage.Add('Záloha starej ACekarny do C:\ProgramData\PatientFlow\backup');
  ItemsPage.Values[0] := not HasSwitch('NOSETTINGS');
  ItemsPage.Values[1] := not HasSwitch('NOPRESENTATIONS');
  ItemsPage.Values[2] := not HasSwitch('NOARCHIVE');
  ItemsPage.Values[3] := not HasSwitch('NOBACKUP');

  ModePage := CreateInputOptionPage(ItemsPage.ID, 'Režim zobrazenia',
    'Ako sa bude obsah zobrazovať na TV?', 'Režim sa dá neskôr zmeniť v konzole pre každú obrazovku zvlášť.', True, False);
  ModePage.Add('Playlist obrázkov a videí (odporúčané, najľahšie pre mini-PC)');
  ModePage.Add('MS PowerPoint (ako stará ACekarna)');
  ModePage.Add('LibreOffice Impress');
  ModePage.CheckListBox.ItemEnabled[1] := HasPowerPoint;
  ModePage.CheckListBox.ItemEnabled[2] := HasLibreOffice;
  if not HasPowerPoint then ModePage.CheckListBox.ItemCaption[1] := 'MS PowerPoint (nenájdený)';
  if not HasLibreOffice then ModePage.CheckListBox.ItemCaption[2] := 'LibreOffice Impress (nenájdený)';
  Mode := Lowercase(Param('MODE', 'playlist'));
  if Mode = 'powerpoint' then ModePage.SelectedValueIndex := 1
  else if Mode = 'libreoffice' then ModePage.SelectedValueIndex := 2
  else ModePage.SelectedValueIndex := 0;

  CutoverPage := CreateInputOptionPage(ModePage.ID, 'Spôsob prechodu',
    'Ako nahradiť starú ACekarnu?', '', True, False);
  CutoverPage.Add('Súbežný test: stará ACekarna beží ďalej a dostáva kópie volaní (odporúčané na prvé dni)');
  CutoverPage.Add('Úplné nahradenie: stará ACekarna sa zastaví a odstráni z Po spustení, súbory ostanú ako záloha');
  Cutover := Lowercase(Param('CUTOVER', 'parallel'));
  if Cutover = 'replace' then CutoverPage.SelectedValueIndex := 1 else CutoverPage.SelectedValueIndex := 0;

  ConsolePage := CreateInputQueryPage(CutoverPage.ID, 'Konzola a API',
    'Prístup ku konzole a centrálnemu monitoringu',
    'Konzola je predvolene dostupná len z tohto PC. API kľúč slúži na prístup z centrály.');
  ConsolePage.Add('Port konzoly:', False);
  ConsolePage.Add('API kľúč:', False);
  ConsolePage.Add('Adresa centrálnej aplikácie pre heartbeat (voliteľné):', False);
  ConsolePage.Add('Názov pracoviska:', False);
  ConsolePage.Values[0] := Param('PORT', '8080');
  ConsolePage.Values[1] := Param('APIKEY', NewApiKey);
  ConsolePage.Values[2] := Param('CENTRAL', '');
  ConsolePage.Values[3] := Param('SITE', GetComputerNameString);
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;
  if IsUpgrade and ((PageID = ModePage.ID) or (PageID = ConsolePage.ID)) and not Migrating then
    Result := True;
  if ((PageID = LegacyDirPage.ID) or (PageID = ItemsPage.ID) or (PageID = CutoverPage.ID)) and not Migrating then
    Result := True;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = ItemsPage.ID then
  begin
    ItemsPage.CheckListBox.ItemCaption[0] := 'Nastavenia z INI: adresár ' + IniValue('Adresar') + ', *.' + IniValue('Pripona') +
      ', interval ' + IniValue('Interval') + ' s, doba ' + IniValue('Doba') + ' s, riadky ' + IniValue('Radky') + ', expirácia ' + IniValue('Expirace') + ' s';
    ItemsPage.CheckListBox.ItemCaption[1] := 'Prezentácie do knižnice médií – ' +
      PresentationLabel('slučka', 'Presentace1') + '; ' + PresentationLabel('vyvolanie', 'Presentace2');
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var Port: Integer;
begin
  Result := True;
  if (CurPageID = LegacyDirPage.ID) and not LegacyFound(LegacyDirPage.Values[0]) then
  begin
    MsgBox('V priečinku ' + LegacyDirPage.Values[0] + ' sa nenašiel CEKARNA.INI.', mbError, MB_OK);
    Result := False;
  end;
  if CurPageID = ConsolePage.ID then
  begin
    Port := StrToIntDef(ConsolePage.Values[0], 0);
    if (Port < 1) or (Port > 65535) then
    begin
      MsgBox('Zadajte platný port (1 až 65535).', mbError, MB_OK);
      Result := False;
    end
    else if Length(ConsolePage.Values[1]) < 16 then
    begin
      MsgBox('API kľúč musí mať aspoň 16 znakov.', mbError, MB_OK);
      Result := False;
    end;
  end;
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo, MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
var S: String;
begin
  S := MemoDirInfo + NewLine + NewLine;
  if Migrating then
  begin
    S := S + 'Migrácia z: ' + LegacyDirPage.Values[0] + NewLine;
    if CutoverPage.SelectedValueIndex = 0 then S := S + Space + 'súbežný test (stará ACekarna dostáva kópie volaní)' + NewLine
    else S := S + Space + 'úplné nahradenie (stará ACekarna sa zastaví)' + NewLine;
  end
  else if IsUpgrade then
    S := S + 'Aktualizácia: nastavenia a médiá ostanú bez zmeny.' + NewLine
  else
    S := S + 'Čistá inštalácia bez migrácie.' + NewLine;
  if not (IsUpgrade and not Migrating) then
  begin
    S := S + 'Režim: ' + ModePage.CheckListBox.ItemCaption[ModePage.SelectedValueIndex] + NewLine;
    S := S + 'Konzola: http://localhost:' + GetPort('') + '/' + NewLine;
    if ConsolePage.Values[2] <> '' then S := S + 'Heartbeat do: ' + ConsolePage.Values[2] + NewLine;
  end;
  Result := S;
end;

function MigrateParams(Param: String): String;
var S, Mode, Source: String;
begin
  if Migrating then Source := LegacyDirPage.Values[0]
  else Source := ExpandConstant('{app}\bez-migracie'); // neexistuje -> len nastavenia
  case ModePage.SelectedValueIndex of
    1: Mode := 'powerpoint';
    2: Mode := 'libreoffice';
  else
    Mode := 'playlist';
  end;
  S := 'run --source ' + AddQuotes(Source) + ' --data ' + AddQuotes(ExpandConstant('{commonappdata}\PatientFlow')) + ' --mode ' + Mode;
  if CutoverPage.SelectedValueIndex = 1 then S := S + ' --cutover replace' else S := S + ' --cutover parallel';
  if not ItemsPage.Values[0] then S := S + ' --no-settings';
  if not ItemsPage.Values[1] then S := S + ' --no-presentations';
  if not ItemsPage.Values[2] then S := S + ' --no-archive';
  if not ItemsPage.Values[3] then S := S + ' --no-backup';
  S := S + ' --port ' + GetPort('') + ' --api-key ' + AddQuotes(ConsolePage.Values[1]);
  if ConsolePage.Values[2] <> '' then S := S + ' --central ' + AddQuotes(ConsolePage.Values[2]);
  if ConsolePage.Values[3] <> '' then S := S + ' --site ' + AddQuotes(ConsolePage.Values[3]);
  Log('PatientFlow.Migrate ' + S);
  Result := S;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var Code: Integer;
begin
  // aktualizácia: zastaviť službu a prehrávač, aby sa dali prepísať súbory
  Exec(ExpandConstant('{sys}\sc.exe'), 'stop PatientFlow', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM PatientFlow.Player.exe /F', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(2000);
  Result := '';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var Code: Integer; Rollback: Boolean;
begin
  if CurUninstallStep = usUninstall then
  begin
    if UninstallSilent then
      Rollback := ExpandConstant('{param:ROLLBACK|0}') = '1'
    else
      Rollback := MsgBox('Obnoviť starú ACekarnu zo zálohy (CEKARNA.INI a autoštart)?', mbConfirmation, MB_YESNO) = IDYES;
    if Rollback then
      Exec(ExpandConstant('{app}\tools\PatientFlow.Migrate.exe'),
        'rollback --data ' + AddQuotes(ExpandConstant('{commonappdata}\PatientFlow')), '', SW_HIDE, ewWaitUntilTerminated, Code);
    // C:\ProgramData\PatientFlow (databáza, médiá, zálohy) ostáva; zmazať ručne, ak už nie je potrebný
  end;
end;
