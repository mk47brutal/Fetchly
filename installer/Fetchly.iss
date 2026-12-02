; Inno Setup script for Fetchly. Build with scripts\build-installer.ps1 (it passes /DAppVersion and /DSourceDir).
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts"
#endif

[Setup]
AppId={{6F3C2A58-91B4-4E7D-A0C5-3B8E1D27F4A9}
AppName=Fetchly
AppVersion={#AppVersion}
AppVerName=Fetchly {#AppVersion}
AppPublisher=Fetchly
DefaultDirName={autopf}\Fetchly
DefaultGroupName=Fetchly
DisableProgramGroupPage=yes
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
SetupIconFile=..\src\DownloadManager.App\Assets\app.ico
UninstallDisplayIcon={app}\Fetchly.exe
UninstallDisplayName=Fetchly
OutputDir={#SourceDir}\installer
OutputBaseFilename=Fetchly-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; Flags: unchecked
Name: "browserintegration"; Description: "Set up Fetchly in your default Chromium browser"; Flags: checkedonce

[Files]
Source: "{#SourceDir}\Fetchly.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\Fetchly.NativeHost.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\extension\*"; DestDir: "{app}\extension"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\scripts\register-native-host.ps1"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\scripts\setup-browser-extension.ps1"; DestDir: "{app}"; Flags: ignoreversion

[Registry]
; Edge external-extension registration. Edge fetches this extension from the
; Microsoft Edge Add-ons store at first browser start after installation.
Root: HKLM; Subkey: "Software\Microsoft\Edge\Extensions\cbafdifjimnbobpngmfljjlhnaklfkpe"; ValueType: string; ValueName: "update_url"; ValueData: "https://edge.microsoft.com/extensionwebstorebase/v1/crx"; Flags: uninsdeletekey

[Icons]
Name: "{group}\Fetchly"; Filename: "{app}\Fetchly.exe"
Name: "{group}\Fetchly browser extension folder"; Filename: "{app}\extension"
Name: "{group}\Uninstall Fetchly"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Fetchly"; Filename: "{app}\Fetchly.exe"; Tasks: desktopicon

[Run]
Filename: "powershell.exe"; \
  Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\register-native-host.ps1"""; \
  Flags: runhidden; StatusMsg: "Connecting Fetchly to Chrome, Edge and Brave..." 
Filename: "powershell.exe"; \
  Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\setup-browser-extension.ps1"" -ExtensionPath ""{app}\extension"""; \
  Flags: postinstall; Tasks: browserintegration; StatusMsg: "Opening browser extension setup..."
Filename: "{app}\Fetchly.exe"; Description: "Launch Fetchly"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "powershell.exe"; \
  Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\register-native-host.ps1"" -Uninstall"; \
  Flags: runhidden; RunOnceId: "UnregisterNativeHost"

[Code]
// Closing Fetchly's window only hides it in the tray, so stop the process before files are replaced or removed.
procedure StopFetchly();
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM Fetchly.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM Fetchly.NativeHost.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopFetchly();
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  StopFetchly();
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
    // Remove "Start with Windows" if the user had turned it on. Downloads and settings in %LocalAppData%\Fetchly are kept.
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Fetchly');
end;
