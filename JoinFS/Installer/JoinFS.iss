; The installer of every variant but CONSOLE (docs/installer/installer-plan.md §4.1). Built by JoinFS\util\package.ps1:
;
;   ISCC /DVariant=FS2024 /DAppVersion=26.9 /DSourceDir=<the build's output folder> /DOutputDir=<folder> JoinFS.iss
;
; Inno Setup 6.7 or later.

#ifndef Variant
  #error Pass /DVariant=FS2024 (or FS2020, FSX, P3D, XPLANE)
#endif
#ifndef AppVersion
  #error Pass /DAppVersion=<version>, e.g. 26.9
#endif
#ifndef SourceDir
  #error Pass /DSourceDir=<the folder of the built JoinFS-<variant>.exe>
#endif
#ifndef OutputDir
  #define OutputDir "bin"
#endif

#include "variants.iss"

#define AppId "{" + AppGuid + "}"
#define AppName "JoinFS-" + Variant
#define ExeName AppName + ".exe"
; Microsoft's evergreen links: always the newest 10.0 patch
#define RuntimeUrl "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-" + Arch + ".exe"

[Setup]
AppId={#StringChange(AppId, "{", "{{")}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=JoinFS Contributors
AppPublisherURL=https://github.com/tuduce/JoinFS
AppSupportURL=https://github.com/tuduce/JoinFS/issues
AppUpdatesURL=https://github.com/tuduce/JoinFS/releases
VersionInfoVersion={#AppVersion}
; "Install for me only" or "for all users"; a later run keeps the scope it finds (UsePreviousPrivileges), and
; /CURRENTUSER or /ALLUSERS choose it on the command line
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
; per user: %LOCALAPPDATA%\Programs\JoinFS\...; for all users: the Program Files folder the MSIs used, so the settings
; of an MSI install stay with the same exe path
DefaultDirName={autopf}\JoinFS\{#AppName}
DisableProgramGroupPage=yes
DisableWelcomePage=no
#if Arch == "x64"
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
LicenseFile=License.rtf
; JoinFS holds these while it runs (JoinFS/Install/RunningMarker.cs)
AppMutex={#AppName}.Running,Global\{#AppName}.Running
SetupMutex={#AppName}.Setup
CloseApplications=yes
RestartApplications=no
SetupIconFile=..\Resources\App.ico
#ifdef SignTool
; package.ps1 defines it when signing is on (JoinFS\util\sign.ps1): the setup and its uninstaller get signed
SignTool={#SignTool}
SignedUninstaller=yes
#endif
UninstallDisplayIcon={app}\{#ExeName}
OutputDir={#OutputDir}
OutputBaseFilename={#AppName}-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
; the look of the app: light pages, its dark sidebar with the moth on the first and last page (images\make-images.ps1)
WizardStyle=modern windows11
WizardImageFile=images\wizard-202.png,images\wizard-269.png,images\wizard-336.png,images\wizard-403.png,images\wizard-430.png,images\wizard-498.png,images\wizard-534.png
WizardSmallImageFile=images\small-58.png,images\small-77.png,images\small-97.png,images\small-116.png,images\small-124.png,images\small-143.png,images\small-159.png

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
StartMenuIcon=Create a shortcut in the Start menu
RemovedFirst=Removed first:
OtherScopeMachine=%1, installed for all users
OtherScopeUser=%1, installed for you only
RuntimeNeeded=Microsoft .NET 10 Desktop Runtime ({#Arch}), downloaded from Microsoft and installed
StillRunning=Please close every {#AppName} (an older version too), then click Retry.
StillRunningError={#AppName} is still running.
OldRemoveFailed=Could not remove %1. Remove it under Settings > Apps, then run Setup again.
RuntimeFailed=Could not install the Microsoft .NET 10 Desktop Runtime. Install it from https://dotnet.microsoft.com/download/dotnet/10.0, then run Setup again.
DeleteData=Also delete your {#AppName} settings, logs and recordings?%n%n%1%n%2%n%nChoose No to keep them for a later install.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "startmenuicon"; Description: "{cm:StartMenuIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
; the native libraries Avalonia carries for Linux and macOS are never loaded on Windows
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "\runtimes\linux*,\runtimes\osx*"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "License.rtf"; DestDir: "{app}\agreements"; DestName: "license.rtf"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\JoinFS\{#AppName}"; Filename: "{app}\{#ExeName}"; Tasks: startmenuicon
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#ExeName}"; Tasks: desktopicon

[Run]
; an update (/UPDATE) starts JoinFS again with the arguments it ran with, as the user who started Setup, never elevated
Filename: "{app}\{#ExeName}"; Parameters: "{code:RestartArgs}"; Flags: nowait runasoriginaluser; Check: IsUpdate
Filename: "{app}\{#ExeName}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent runasoriginaluser; Check: not IsUpdate

[Code]
const
  AGREEMENTS_KEY = 'Software\JoinFS\Agreements';
  UNINSTALL_KEY = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#AppId}_is1';
  INSTALLSTATE_DEFAULT = 5;
  BM_CLICK = $00F5;

{ ---- Agreements (the list is in agreements.iss) ---- }

type
  TAgreement = record
    Id, Version, FileName, Title, Description: String;
    Required: Boolean;
    Page: TWizardPage;
    Accept, Decline: TNewRadioButton;
  end;

var
  Agreements: array of TAgreement;

procedure AddAgreement(Id, Version, FileName, Title, Description: String; Required: Boolean);
var
  N: Integer;
begin
  N := GetArrayLength(Agreements);
  SetArrayLength(Agreements, N + 1);
  Agreements[N].Id := Id;
  Agreements[N].Version := Version;
  Agreements[N].FileName := FileName;
  Agreements[N].Title := Title;
  Agreements[N].Description := Description;
  Agreements[N].Required := Required;
end;

#include "agreements.iss"

[Code]

{ ---- Older installs of this variant ---- }

function MsiEnumRelatedProducts(UpgradeCode: String; Reserved: Cardinal; Index: Cardinal; ProductBuf: String): Cardinal;
  external 'MsiEnumRelatedProductsW@msi.dll stdcall';
function MsiGetProductInfo(Product: String; Prop: String; ValueBuf: String; var ValueLen: Cardinal): Cardinal;
  external 'MsiGetProductInfoW@msi.dll stdcall';
function MsiQueryProductState(Product: String): Integer;
  external 'MsiQueryProductStateW@msi.dll stdcall';

var
  { one line per MSI found: product code, tab, "1" when per-machine, tab, name and version }
  OldProducts: TStringList;
  { the uninstaller of this variant installed in the other scope (for me / for everyone), or '' }
  OtherScopeUninstaller: String;
  OtherScopeIsMachine: Boolean;
  RuntimeMissing: Boolean;
  DownloadPage: TDownloadWizardPage;

function TrimZero(S: String): String;
var
  P: Integer;
begin
  P := Pos(#0, S);
  if P > 0 then Result := Copy(S, 1, P - 1) else Result := S;
end;

function ProductInfo(Code, Prop: String): String;
var
  Buf: String;
  Len: Cardinal;
begin
  Len := 256;
  Buf := StringOfChar(#0, Len);
  if MsiGetProductInfo(Code, Prop, Buf, Len) = 0 then Result := TrimZero(Buf) else Result := '';
end;

{ The MSIs installed by the earlier installers (variants.iss): every per-machine one, and the per-user ones of this
  Windows user; Windows Installer doesn't show the per-user installs of other users. }
procedure FindOldProducts;
var
  Codes: TStringList;
  I, Index: Integer;
  Buf, Code: String;
begin
  OldProducts := TStringList.Create;
  Codes := TStringList.Create;
  try
    Codes.CommaText := '{#OldUpgradeCodes}';
    for I := 0 to Codes.Count - 1 do begin
      Index := 0;
      repeat
        Buf := StringOfChar(#0, 39);
        if MsiEnumRelatedProducts(Codes[I], 0, Index, Buf) <> 0 then Break;
        Code := TrimZero(Buf);
        OldProducts.Add(Code + #9 + ProductInfo(Code, 'AssignmentType') + #9 +
          ProductInfo(Code, 'ProductName') + ' ' + ProductInfo(Code, 'VersionString'));
        Log('Found an earlier install: ' + OldProducts[OldProducts.Count - 1]);
        Index := Index + 1;
      until False;
    end;
  finally
    Codes.Free;
  end;
end;

function Field(Line: String; N: Integer): String;
var
  P: Integer;
begin
  while N > 0 do begin
    P := Pos(#9, Line);
    if P = 0 then begin Result := ''; Exit; end;
    Delete(Line, 1, P);
    N := N - 1;
  end;
  P := Pos(#9, Line);
  if P > 0 then Result := Copy(Line, 1, P - 1) else Result := Line;
end;

function OtherScopeRoot: Integer;
begin
  if not OtherScopeIsMachine then Result := HKCU
  else if Is64BitInstallMode then Result := HKLM64
  else Result := HKLM32;
end;

{ This variant installed by this installer in the other scope: Setup only switches scope on the command line
  (/ALLUSERS, /CURRENTUSER), and then the other copy goes, so there is one JoinFS-<variant>. }
procedure FindOtherScope;
begin
  OtherScopeUninstaller := '';
  OtherScopeIsMachine := not IsAdminInstallMode;
  if RegQueryStringValue(OtherScopeRoot, UNINSTALL_KEY, 'UninstallString', OtherScopeUninstaller) then
    Log('Found this variant in the other scope: ' + OtherScopeUninstaller);
end;

{ Runs a program and waits for it, elevated (UAC) when asked and Setup isn't. An elevated run gives no exit code, so
  the callers judge by what it leaves behind. False when it didn't start, or the user said no to UAC. }
function RunWaiting(Elevate: Boolean; FileName, Params: String): Boolean;
var
  Code: Integer;
begin
  if Elevate and not IsAdmin then
    Result := ShellExec('runas', FileName, Params, '', SW_SHOWNORMAL, ewWaitUntilTerminated, Code)
  else
    Result := Exec(FileName, Params, '', SW_SHOWNORMAL, ewWaitUntilTerminated, Code);
  Log(Format('Ran %s %s: started %d, code %d', [FileName, Params, Ord(Result), Code]));
end;

{ ---- The .NET 10 Desktop Runtime ---- }

function HasRuntime: Boolean;
var
  Shared: String;
  Rec: TFindRec;
begin
#if Arch == "x64"
  if IsArm64 then
    Shared := ExpandConstant('{commonpf64}\dotnet\x64\shared\Microsoft.WindowsDesktop.App')
  else
    Shared := ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App');
#else
  Shared := ExpandConstant('{commonpf32}\dotnet\shared\Microsoft.WindowsDesktop.App');
#endif
  Result := FindFirst(Shared + '\10.*', Rec);
  if Result then FindClose(Rec);
  Log(Format('.NET 10 Desktop Runtime in %s: %d', [Shared, Ord(Result)]));
end;

function RuntimeFile: String;
begin
  Result := ExpandConstant('{tmp}\windowsdesktop-runtime-win-{#Arch}.exe');
end;

{ ---- Running copies ---- }

{ Copies of JoinFS older than 26.9 don't hold the AppMutex, so look for the process itself. }
function RunningCopies: Integer;
var
  Locator, Service, Items: Variant;
begin
  Result := 0;
  try
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Service := Locator.ConnectServer('.', 'root\CIMV2');
    Items := Service.ExecQuery('SELECT ProcessId FROM Win32_Process WHERE Name = ''{#ExeName}''');
    Result := Items.Count;
  except
    Log('Could not look for running copies: ' + GetExceptionMessage);
  end;
end;

{ ---- Update mode: JoinFS's updater starts Setup with /UPDATE (docs/installer/installer-plan.md §4.1) ---- }

var
  UpdateMode: Boolean;

function IsUpdate: Boolean;
begin
  Result := UpdateMode;
end;

function HasSwitch(Name: String): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), Name) = 0 then Result := True;
end;

{ /RESTARTARGS=<hex>: JoinFS's command line as four hex digits per UTF-16 unit (JoinFS/Install/UpdateRelease.cs), so no
  quote or space reaches Setup's own command line }
function RestartArgs(Param: String): String;
var
  Hex: String;
  I: Integer;
begin
  Result := '';
  Hex := ExpandConstant('{param:RESTARTARGS}');
  I := 1;
  while I + 3 <= Length(Hex) do begin
    Result := Result + Chr(StrToIntDef('$' + Copy(Hex, I, 4), 32));
    I := I + 4;
  end;
end;

{ JoinFS started Setup and is closing now: wait for it, rather than tell the user it is running }
procedure WaitForJoinFS;
var
  Waited: Integer;
begin
  Waited := 0;
  while CheckForMutexes('{#AppName}.Running,Global\{#AppName}.Running') and (Waited < 60) do begin
    Sleep(500);
    Waited := Waited + 1;
  end;
end;

var
  LicenseChecked, LicenseDiffers: Boolean;

{ the license this user accepted is recorded as the SHA-256 of its text: a changed text is asked for again. Unpacking it
  takes a while in a solid archive, and the wizard asks often, so once. }
function LicenseChanged: Boolean;
var
  Accepted: String;
begin
  if not LicenseChecked then begin
    LicenseChecked := True;
    LicenseDiffers := True;
    if RegQueryStringValue(HKCU, AGREEMENTS_KEY, 'License', Accepted) then begin
      ExtractTemporaryFile('license.rtf');
      LicenseDiffers := CompareText(Accepted, GetSHA256OfFile(ExpandConstant('{tmp}\license.rtf'))) <> 0;
    end;
    Log('License changed since this user accepted it: ' + IntToStr(Ord(LicenseDiffers)));
  end;
  Result := LicenseDiffers;
end;

{ ---- Wizard ---- }

function InitializeSetup: Boolean;
begin
  UpdateMode := HasSwitch('/UPDATE');
  if UpdateMode then WaitForJoinFS;
  FindOldProducts;
  FindOtherScope;
  RuntimeMissing := not HasRuntime;
  Result := True;
end;

function AgreementOf(PageID: Integer): Integer;
var
  I: Integer;
begin
  Result := -1;
  for I := 0 to GetArrayLength(Agreements) - 1 do
    if Agreements[I].Page.ID = PageID then Result := I;
end;

function AgreementAnswered(I: Integer): Boolean;
begin
  Result := Agreements[I].Accept.Checked or (not Agreements[I].Required and Agreements[I].Decline.Checked);
end;

{ this user already answered this version of the agreement }
function AgreementKnown(I: Integer): Boolean;
var
  Answer: String;
begin
  Result := RegQueryStringValue(HKCU, AGREEMENTS_KEY, Agreements[I].Id, Answer)
    and ((Answer = Agreements[I].Version) or (Answer = 'declined:' + Agreements[I].Version));
end;

procedure AgreementChoiceClick(Sender: TObject);
var
  I: Integer;
begin
  I := AgreementOf(WizardForm.CurPageID);
  if I >= 0 then WizardForm.NextButton.Enabled := AgreementAnswered(I);
end;

procedure CreateAgreementPages;
var
  I, After: Integer;
  Page: TWizardPage;
  Viewer: TRichEditViewer;
  Rtf: AnsiString;
begin
  After := wpLicense;
  for I := 0 to GetArrayLength(Agreements) - 1 do begin
    Page := CreateCustomPage(After, Agreements[I].Title, Agreements[I].Description);
    ExtractTemporaryFile(Agreements[I].FileName);
    LoadStringFromFile(ExpandConstant('{tmp}\' + Agreements[I].FileName), Rtf);

    Viewer := TRichEditViewer.Create(Page);
    Viewer.Parent := Page.Surface;
    Viewer.ReadOnly := True;
    Viewer.ScrollBars := ssVertical;
    Viewer.SetBounds(0, 0, Page.SurfaceWidth, Page.SurfaceHeight - ScaleY(48));
    Viewer.Anchors := [akLeft, akTop, akRight, akBottom];
    Viewer.RTFText := Rtf;

    { neither is chosen at first: an optional agreement is an explicit choice too }
    Agreements[I].Accept := TNewRadioButton.Create(Page);
    Agreements[I].Accept.Parent := Page.Surface;
    Agreements[I].Accept.Caption := SetupMessage(msgLicenseAccepted);
    Agreements[I].Accept.SetBounds(0, Viewer.Top + Viewer.Height + ScaleY(6), Page.SurfaceWidth, ScaleY(18));
    Agreements[I].Accept.Anchors := [akLeft, akRight, akBottom];
    Agreements[I].Accept.OnClick := @AgreementChoiceClick;

    Agreements[I].Decline := TNewRadioButton.Create(Page);
    Agreements[I].Decline.Parent := Page.Surface;
    Agreements[I].Decline.Caption := SetupMessage(msgLicenseNotAccepted);
    Agreements[I].Decline.SetBounds(0, Agreements[I].Accept.Top + ScaleY(22), Page.SurfaceWidth, ScaleY(18));
    Agreements[I].Decline.Anchors := [akLeft, akRight, akBottom];
    Agreements[I].Decline.OnClick := @AgreementChoiceClick;

    Agreements[I].Page := Page;
    After := Page.ID;
  end;
end;

procedure InitializeWizard;
begin
  DeclareAgreements;
  CreateAgreementPages;
  DownloadPage := CreateDownloadPage(SetupMessage(msgWizardPreparing), SetupMessage(msgPreparingDesc), nil);
  DownloadPage.ShowBaseNameInsteadOfUrl := True;
end;

{ an update shows only what is new to this user (D6): a changed license, an agreement not answered at its version, and
  the progress }
function ShouldSkipPage(PageID: Integer): Boolean;
var
  I: Integer;
begin
  Result := False;
  if not UpdateMode then Exit;
  if PageID = wpLicense then
    Result := not LicenseChanged
  else begin
    I := AgreementOf(PageID);
    if I >= 0 then Result := AgreementKnown(I)
    else Result := True;
  end;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  AgreementChoiceClick(nil);
  { the wizard always stops on the Ready page as it starts, whatever ShouldSkipPage says: an update goes on by itself }
  if UpdateMode and (CurPageID = wpReady) then PostMessage(WizardForm.NextButton.Handle, BM_CLICK, 0, 0);
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo, MemoComponentsInfo,
  MemoGroupInfo, MemoTasksInfo: String): String;
var
  I: Integer;
  Removed: String;
begin
  Result := MemoDirInfo;
  if MemoTasksInfo <> '' then Result := Result + NewLine + NewLine + MemoTasksInfo;
  for I := 0 to OldProducts.Count - 1 do
    Removed := Removed + NewLine + Space + Field(OldProducts[I], 2);
  if OtherScopeUninstaller <> '' then
    if OtherScopeIsMachine then Removed := Removed + NewLine + Space + FmtMessage(CustomMessage('OtherScopeMachine'), ['{#AppName}'])
    else Removed := Removed + NewLine + Space + FmtMessage(CustomMessage('OtherScopeUser'), ['{#AppName}']);
  if Removed <> '' then Result := Result + NewLine + NewLine + CustomMessage('RemovedFirst') + Removed;
  if RuntimeMissing then Result := Result + NewLine + NewLine + CustomMessage('RuntimeNeeded');
end;

function DownloadRuntime: Boolean;
begin
  Result := True;
  DownloadPage.Clear;
  DownloadPage.Add('{#RuntimeUrl}', ExtractFileName(RuntimeFile), '');
  DownloadPage.Show;
  try
    try
      DownloadPage.Download;
    except
      if not DownloadPage.AbortedByUser then
        SuppressibleMsgBox(AddPeriod(GetExceptionMessage), mbCriticalError, MB_OK, IDOK);
      Result := False;
    end;
  finally
    DownloadPage.Hide;
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  I: Integer;
begin
  Result := True;
  I := AgreementOf(CurPageID);
  if I >= 0 then Result := AgreementAnswered(I);
  if (CurPageID = wpReady) and RuntimeMissing and not FileExists(RuntimeFile) then Result := DownloadRuntime;
end;

{ ---- Before the files: running copies, old installs, the runtime ---- }

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  I, Waited: Integer;
  Code, Name: String;
begin
  Result := '';

  Log('Looking for running copies');
  while RunningCopies > 0 do
    if SuppressibleMsgBox(CustomMessage('StillRunning'), mbError, MB_RETRYCANCEL, IDCANCEL) = IDCANCEL then begin
      Result := CustomMessage('StillRunningError');
      Exit;
    end;

  { the MSIs: /passive shows Windows Installer's progress; a per-machine one asks for elevation when Setup runs per user }
  for I := 0 to OldProducts.Count - 1 do begin
    Code := Field(OldProducts[I], 0);
    Name := Field(OldProducts[I], 2);
    RunWaiting(Field(OldProducts[I], 1) = '1', 'msiexec.exe', '/x ' + Code + ' /passive /norestart');
    if MsiQueryProductState(Code) = INSTALLSTATE_DEFAULT then begin
      Result := FmtMessage(CustomMessage('OldRemoveFailed'), [Name]);
      Exit;
    end;
  end;

  { this variant in the other scope; silent, its uninstaller keeps the settings. It hands over to a copy of itself
    and may return before that copy is done: wait for its uninstall entry to go. }
  if OtherScopeUninstaller <> '' then begin
    RunWaiting(OtherScopeIsMachine, RemoveQuotes(OtherScopeUninstaller), '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART');
    Waited := 0;
    while RegKeyExists(OtherScopeRoot, UNINSTALL_KEY) and (Waited < 60) do begin
      Sleep(500);
      Waited := Waited + 1;
    end;
    if RegKeyExists(OtherScopeRoot, UNINSTALL_KEY) then begin
      Result := FmtMessage(CustomMessage('OldRemoveFailed'), ['{#AppName}']);
      Exit;
    end;
  end;

  { the runtime; a silent Setup never saw the Ready page, so it downloads here }
  if RuntimeMissing then begin
    if not FileExists(RuntimeFile) then
      try
        DownloadTemporaryFile('{#RuntimeUrl}', ExtractFileName(RuntimeFile), '', nil);
      except
        Log('Runtime download failed: ' + GetExceptionMessage);
      end;
    if FileExists(RuntimeFile) then RunWaiting(True, RuntimeFile, '/install /quiet /norestart');
    if not HasRuntime then begin
      Result := CustomMessage('RuntimeFailed');
      Exit;
    end;
  end;
end;

{ ---- After the files: record what this user accepted ---- }

procedure CurStepChanged(CurStep: TSetupStep);
var
  I: Integer;
  Answer: String;
begin
  if CurStep <> ssPostInstall then Exit;
  { the license by the hash of its text, so the updater can tell when it changed }
  RegWriteStringValue(HKCU, AGREEMENTS_KEY, 'License', GetSHA256OfFile(ExpandConstant('{app}\agreements\license.rtf')));
  for I := 0 to GetArrayLength(Agreements) - 1 do begin
    { a page an update skipped was answered before: that answer stays }
    if not Agreements[I].Accept.Checked and not Agreements[I].Decline.Checked then Continue;
    if Agreements[I].Accept.Checked then Answer := Agreements[I].Version
    else Answer := 'declined:' + Agreements[I].Version;
    RegWriteStringValue(HKCU, AGREEMENTS_KEY, Agreements[I].Id, Answer);
  end;
end;

procedure DeinitializeSetup;
begin
  if OldProducts <> nil then OldProducts.Free;
end;

{ ---- Uninstall ---- }

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Data, Documents: String;
begin
  if (CurUninstallStep <> usPostUninstall) or UninstallSilent then Exit;
  Data := ExpandConstant('{localappdata}\{#AppName}');
  Documents := ExpandConstant('{userdocs}\{#AppName}');
  if not DirExists(Data) and not DirExists(Documents) then Exit;
  if MsgBox(FmtMessage(CustomMessage('DeleteData'), [Data, Documents]), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then begin
    DelTree(Data, True, True, True);
    DelTree(Documents, True, True, True);
  end;
end;
