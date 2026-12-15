; Transmopal — per-user Windows installer (Inno Setup 6).
;
; Built by scripts\release.ps1:
;   ISCC.exe /DAppVersion=1.2.3 /DStage=<staged app folder> /DOut=<output folder> installer\Transmopal.iss
;
; - Installs for the current user only (no admin prompt) into %LOCALAPPDATA%\Programs.
; - Ships the app (self-contained .NET, no runtime needed) and the frozen CAD kernel
;   (Python + CadQuery/OpenCascade + VC++ runtime DLLs), so nothing else has to be installed.
; - WebView2 (ships with Windows 11) is installed per-user only if it is missing.
; - User data lives in %LOCALAPPDATA%\MechDesigner and is never touched by install/update;
;   uninstall asks before removing it (default: keep).
; - The user must accept the license agreement (legal\EULA.txt) on the license page. An
;   interactive install records that acceptance per user in
;   %LOCALAPPDATA%\MechDesigner\eula-accepted.txt, so the app does not ask a second time.
;   Silent installs (the auto-updater) record nothing; the app itself asks again whenever
;   the agreement's version changes.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef Stage
  #define Stage "..\build\stage"
#endif
#ifndef Out
  #define Out "..\build\installer"
#endif
#ifndef EulaVersion
  ; release.ps1 passes the "EULA version:" from legal\EULA.txt; 0 = record nothing, the app asks
  #define EulaVersion "0"
#endif

#define AppName "Transmopal"
#define AppExe "Transmopal.exe"
#define AppUrl "https://github.com/shvmsalunkhe/transmopal"

[Setup]
AppId={{8C3B5E1A-6F2D-4B7E-9A41-3D2C7F0B9E55}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Shivam Salunkhe
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
DisableReadyPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#Out}
OutputBaseFilename=Transmopal-Setup
SetupIconFile=..\app\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
LicenseFile=..\legal\EULA.txt
AppCopyright=Copyright (c) 2026 Shivam Kishor Salunkhe. Non-commercial use only.
Compression=lzma2/max
SolidCompression=yes
LZMANumBlockThreads=4
WizardStyle=modern
AppMutex=Transmopal.SingleInstance,MechanicalTransmissionDesigner.SingleInstance
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[InstallDelete]
; the kernel is replaced as a whole so no stale module from an older version is left behind
Type: filesandordirs; Name: "{app}\kernel"
; upgrading from the old product name (Mechanical Transmission Designer): remove its program file and shortcuts
Type: files; Name: "{app}\MechanicalTransmissionDesigner.exe"
Type: files; Name: "{autoprograms}\Mechanical Transmission Designer.lnk"
Type: files; Name: "{autodesktop}\Mechanical Transmission Designer.lnk"

[Files]
Source: "{#Stage}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Stage}\kernel\*"; DestDir: "{app}\kernel"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\legal\EULA.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\legal\PRIVACY.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
const
  WebView2Id = '{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
  WebView2Url = 'https://go.microsoft.com/fwlink/p/?LinkId=2124703';

function HasWebView2: Boolean;
var v: String;
begin
  Result :=
    (RegQueryStringValue(HKLM, 'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\' + WebView2Id, 'pv', v) and (v <> '') and (v <> '0.0.0.0')) or
    (RegQueryStringValue(HKLM, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\' + WebView2Id, 'pv', v) and (v <> '') and (v <> '0.0.0.0')) or
    (RegQueryStringValue(HKCU, 'Software\Microsoft\EdgeUpdate\Clients\' + WebView2Id, 'pv', v) and (v <> '') and (v <> '0.0.0.0'));
end;

procedure InstallWebView2;
var code: Integer;
begin
  if HasWebView2 then exit;
  WizardForm.StatusLabel.Caption := 'Installing the Microsoft Edge WebView2 Runtime...';
  try
    DownloadTemporaryFile(WebView2Url, 'MicrosoftEdgeWebview2Setup.exe', '', nil);
    if not Exec(ExpandConstant('{tmp}\MicrosoftEdgeWebview2Setup.exe'), '/silent /install', '', SW_HIDE, ewWaitUntilTerminated, code) or (code <> 0) then
      SuppressibleMsgBox('The Microsoft Edge WebView2 Runtime could not be installed (code ' + IntToStr(code) + '). ' +
        'The app needs it to show its window; get it from https://go.microsoft.com/fwlink/p/?LinkId=2124703', mbError, MB_OK, IDOK);
  except
    SuppressibleMsgBox('The Microsoft Edge WebView2 Runtime is missing and could not be downloaded (no internet?). ' +
      'Install it later from https://go.microsoft.com/fwlink/p/?LinkId=2124703', mbError, MB_OK, IDOK);
  end;
end;

procedure RecordEulaAcceptance;
var dir: String;
begin
  { only an interactive install shows the license page, so only that counts as acceptance }
  if WizardSilent or (StrToIntDef('{#EulaVersion}', 0) <= 0) then exit;
  dir := ExpandConstant('{localappdata}\MechDesigner');
  ForceDirectories(dir);
  SaveStringToFile(dir + '\eula-accepted.txt',
    'version={#EulaVersion}' + #13#10 +
    'accepted=' + GetDateTimeString('yyyy-mm-dd hh:nn:ss', '-', ':') + #13#10 +
    'by=installer' + #13#10 +
    'app={#AppVersion}' + #13#10, False);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    RecordEulaAcceptance;
    InstallWebView2;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var data: String;
begin
  if CurUninstallStep <> usPostUninstall then exit;
  data := ExpandConstant('{localappdata}\MechDesigner');
  if not DirExists(data) then exit;
  if UninstallSilent then exit;   { silent uninstall always keeps the data }
  if MsgBox('Also delete your saved projects, settings and backups?' + #13#10 + #13#10 + data + #13#10 + #13#10 +
            'Choose No to keep them (a later install picks them up again).', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    DelTree(data, True, True, True);
end;
