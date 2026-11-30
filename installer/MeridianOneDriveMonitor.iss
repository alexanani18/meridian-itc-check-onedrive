; Meridian OneDrive Monitor - per-user installer (Inno Setup 6).
; Build: pwsh -File ./scripts/build-installer.ps1 (publishes the app, then compiles this script).
; Manual compile: ISCC.exe /DAppVersion=1.0.0 installer\MeridianOneDriveMonitor.iss

#ifndef AppVersion
  #error AppVersion is not defined. Run scripts/build-installer.ps1 or pass /DAppVersion=x.y.z to ISCC.
#endif

#define AppName "Meridian OneDrive Monitor"
#define AppPublisher "Meridian-ITC"
#define AppExeName "MeridianOneDriveMonitor.exe"
; Permanent AppId, never change it (also in src/OneDriveMonitor/Startup/InstalledLocation.cs).
#define AppIdGuid "98649B7A-43D2-4BBE-9B13-1867E77B1109"
#define PublishDir "..\artifacts\publish"

; Exit codes of the application's installer commands (src/OneDriveMonitor/Program.cs).
#define ExitInstanceRunning 3

[Setup]
AppId={{{#AppIdGuid}}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppCopyright=© {#AppPublisher}
VersionInfoVersion={#AppVersion}
VersionInfoCompany={#AppPublisher}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} - instalare
VersionInfoCopyright=© {#AppPublisher}

; Per-user install, no administrator rights; cannot be switched to per-machine.
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\Meridian-ITC\OneDriveMonitor
; An existing installation keeps its folder (no duplicates in another location).
DisableDirPage=auto
UsePreviousAppDir=yes
DisableProgramGroupPage=yes
; Startup task stays unchecked by default on every run; an existing startup configuration is left as is.
UsePreviousTasks=no

ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041

LicenseFile=TERMS-AND-CONDITIONS.txt
DisableWelcomePage=no
DisableReadyPage=no
DisableFinishedPage=no
ShowLanguageDialog=no

WizardStyle=modern
SetupIconFile=..\src\OneDriveMonitor\Assets\app.ico
WizardImageFile=assets\WizardImage.bmp,assets\WizardImage@2x.bmp
WizardSmallImageFile=assets\WizardSmallImage.bmp,assets\WizardSmallImage@2x.bmp
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName}

; Files in use are detected through Restart Manager as a fallback to the app's own controlled shutdown.
CloseApplications=yes
RestartApplications=no

OutputDir=..\artifacts\installer
OutputBaseFilename=MeridianOneDriveMonitor_Setup
Compression=lzma2/max
SolidCompression=yes

[Languages]
Name: "ro"; MessagesFile: "languages\Romanian.isl"

[CustomMessages]
ro.WelcomeExtra=Aplicația monitorizează local Microsoft OneDrive și afișează starea în System Tray (lângă ceas).%n%nInstalarea se face doar pentru utilizatorul curent și nu necesită drepturi de administrator.
ro.TaskDesktop=Creează o scurtătură pe Desktop
ro.TaskAutostart=Pornește aplicația odată cu Windows
ro.TaskGroupShortcuts=Scurtături:
ro.TaskGroupStartup=Pornire automată:
ro.LaunchApp=Pornește {#AppName}
ro.SilentNotAllowed=Instalarea silențioasă nu este permisă: termenii de utilizare trebuie acceptați în asistentul de instalare.
ro.DowngradeNotAllowed=Este instalată deja o versiune mai nouă (%1) a aplicației {#AppName}.%n%nInstalarea versiunii %2 a fost oprită pentru a evita revenirea accidentală la o versiune mai veche.
ro.DirNotLocal=Alege un folder local: aplicația nu poate fi instalată pe o locație de rețea.
ro.DirInOneDrive=Alege un folder din afara OneDrive: aplicația nu se instalează în folderele sincronizate de OneDrive.
ro.DataDirNotAllowed=Alege un alt folder: acesta este folderul cu datele aplicației (configurație, istoric, jurnale).
ro.AppStillRunning={#AppName} rulează și nu a putut fi închisă automat.%n%nÎnchide aplicația din System Tray (Închide aplicația), apoi pornește din nou instalarea.
ro.UninstallAppStillRunning={#AppName} rulează și nu a putut fi închisă automat.%n%nÎnchide aplicația din System Tray (Închide aplicația), apoi pornește din nou dezinstalarea.
ro.AutostartFailed=Instalarea s-a încheiat, dar pornirea automată cu Windows nu a putut fi activată.%n%nO poți activa ulterior din aplicație: Setări → Pornește Meridian OneDrive Monitor odată cu Windows.
ro.UninstallCleanupFailed=Sarcina de pornire automată a aplicației nu a putut fi eliminată complet.%n%nVerifică în Task Scheduler sarcina „Meridian.OneDriveMonitor” (descrierea conține ManagedBy=Meridian.OneDriveMonitor) și șterge-o manual.

[Messages]
ro.WelcomeLabel2=Asistentul va instala [name/ver] pe acest calculator.%n%n{cm:WelcomeExtra}

[Tasks]
Name: "desktopicon"; Description: "{cm:TaskDesktop}"; GroupDescription: "{cm:TaskGroupShortcuts}"; Flags: unchecked
Name: "autostart"; Description: "{cm:TaskAutostart}"; GroupDescription: "{cm:TaskGroupStartup}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\{#AppExeName}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchApp}"; WorkingDir: "{app}"; Flags: nowait postinstall skipifsilent

[Code]
const
  AppIdKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{{#AppIdGuid}}_is1';

function AppExe(): String;
begin
  Result := ExpandConstant('{app}\{#AppExeName}');
end;

{ Runs one of the application's installer commands. Returns False when the executable could not be started. }
function RunAppCommand(const Params: String; var ResultCode: Integer): Boolean;
begin
  Result := FileExists(AppExe()) and
            Exec(AppExe(), Params, ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Log(Format('App command "%s": started=%d, exit code=%d', [Params, Ord(Result), ResultCode]));
end;

function InstalledVersion(): String;
begin
  if not RegQueryStringValue(HKCU, AppIdKey, 'DisplayVersion', Result) then
    Result := '';
end;

function InitializeSetup(): Boolean;
var
  Installed: String;
  InstalledPacked, CurrentPacked: Int64;
begin
  Result := True;

  { The terms page must be shown; silent installs would skip it. }
  if WizardSilent() then
  begin
    Log('Silent installation refused: the terms of use must be accepted interactively.');
    SuppressibleMsgBox(CustomMessage('SilentNotAllowed'), mbCriticalError, MB_OK, IDOK);
    Result := False;
    Exit;
  end;

  Installed := InstalledVersion();
  if (Installed <> '') and StrToVersion(Installed, InstalledPacked) and StrToVersion('{#AppVersion}', CurrentPacked) and
     (ComparePackedVersion(InstalledPacked, CurrentPacked) > 0) then
  begin
    MsgBox(FmtMessage(CustomMessage('DowngradeNotAllowed'), [Installed, '{#AppVersion}']), mbError, MB_OK);
    Result := False;
  end;
end;

function IsUnderFolder(const Dir, Parent: String): Boolean;
begin
  Result := (Parent <> '') and (Pos(Lowercase(AddBackslash(Parent)), Lowercase(AddBackslash(Dir))) = 1);
end;

{ OneDrive folders of the current user (personal, work/school). }
function IsInOneDrive(const Dir: String): Boolean;
begin
  Result := IsUnderFolder(Dir, GetEnv('OneDrive')) or IsUnderFolder(Dir, GetEnv('OneDriveConsumer')) or
            IsUnderFolder(Dir, GetEnv('OneDriveCommercial'));
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Dir, Problem: String;
begin
  Result := True;
  if CurPageID <> wpSelectDir then Exit;

  Dir := WizardDirValue();
  Problem := '';
  if Copy(Dir, 1, 2) = '\\' then
    Problem := CustomMessage('DirNotLocal')
  else if IsInOneDrive(Dir) then
    { Synced (and possibly online-only) files are not a reliable place for the executable; OneDrive content is never touched. }
    Problem := CustomMessage('DirInOneDrive')
  else if IsUnderFolder(Dir, ExpandConstant('{localappdata}\Meridian-ITC\OneDriveMonitor')) then
    { The executable is kept apart from the user data folder (config, history, logs). }
    Problem := CustomMessage('DataDirNotAllowed');

  if Problem <> '' then
  begin
    MsgBox(Problem, mbError, MB_OK);
    Result := False;
  end;
end;

{ Before files are replaced: controlled shutdown of the running instance (if an installed copy exists). }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Result := '';
  if RunAppCommand('--shutdown', ResultCode) and (ResultCode = {#ExitInstanceRunning}) then
    Result := CustomMessage('AppStillRunning');
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
begin
  { Startup uses the application's own mechanism (its Task Scheduler task), for the installed executable. }
  if (CurStep = ssPostInstall) and WizardIsTaskSelected('autostart') then
  begin
    if not RunAppCommand('--enable-startup', ResultCode) or (ResultCode <> 0) then
      SuppressibleMsgBox(CustomMessage('AutostartFailed'), mbInformation, MB_OK, IDOK);
  end;
end;

function InitializeUninstall(): Boolean;
var
  ResultCode: Integer;
begin
  Result := True;
  if RunAppCommand('--shutdown', ResultCode) and (ResultCode = {#ExitInstanceRunning}) then
  begin
    SuppressibleMsgBox(CustomMessage('UninstallAppStillRunning'), mbError, MB_OK, IDOK);
    Result := False;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode: Integer;
begin
  if CurUninstallStep <> usUninstall then Exit;

  { Removes only the app's own resources: its startup task, its notification registrations and the stable copy.
    Configuration, history and logs are kept; OneDrive files are never touched. }
  if not RunAppCommand('--uninstall --silent', ResultCode) then Exit;

  { The startup task may have relaunched the app in the meantime: close it once more and retry. }
  if ResultCode = {#ExitInstanceRunning} then
  begin
    RunAppCommand('--shutdown', ResultCode);
    RunAppCommand('--uninstall --silent', ResultCode);
  end;

  if ResultCode <> 0 then
    SuppressibleMsgBox(CustomMessage('UninstallCleanupFailed'), mbInformation, MB_OK, IDOK);
end;
