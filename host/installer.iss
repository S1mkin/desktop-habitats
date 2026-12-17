; Desktop Habitats installer for Windows (Inno Setup 6)

#ifndef AppVersion
  #define AppVersion "1.1.5"
#endif
#ifndef PayloadDir
  #define PayloadDir "..\dist\payload"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif
#ifndef IconFile
  #define IconFile "Assets\desktop-habitats.ico"
#endif
#ifndef LicenseFile
  #define LicenseFile "..\LICENSE"
#endif
#ifndef OutputBaseName
  #define OutputBaseName "DesktopHabitats-Setup-" + AppVersion
#endif

[Setup]
AppId={{8B3E6F51-3A57-4B6C-9A0E-5D6D4B7C2F10}
AppName=Desktop Habitats
AppVersion={#AppVersion}
AppVerName=Desktop Habitats {#AppVersion}
AppPublisher=Desktop Habitats
AppCopyright=MIT License
DefaultDirName={localappdata}\Programs\Desktop Habitats
DefaultGroupName=Desktop Habitats
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBaseName}
SetupIconFile={#IconFile}
UninstallDisplayIcon={app}\DesktopHabitats.exe
UninstallDisplayName=Desktop Habitats
LicenseFile={#LicenseFile}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
DisableWelcomePage=no
CloseApplications=no
RestartApplications=no
SetupLogging=yes
VersionInfoVersion={#AppVersion}
VersionInfoProductName=Desktop Habitats
VersionInfoDescription=Desktop Habitats Setup

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "autostart"; Description: "Start Desktop Habitats when I sign in"; GroupDescription: "Startup:"
Name: "still"; Description: "Set a still picture of the aquarium as my desktop picture"; GroupDescription: "Desktop picture:"
Name: "launch"; Description: "Start Desktop Habitats after installation"; GroupDescription: "After installation:"
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Desktop Habitats"; Filename: "{app}\DesktopHabitats.exe"; WorkingDir: "{app}"; IconFilename: "{app}\DesktopHabitats.exe"
Name: "{autoprograms}\Uninstall Desktop Habitats"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Desktop Habitats"; Filename: "{app}\DesktopHabitats.exe"; WorkingDir: "{app}"; IconFilename: "{app}\DesktopHabitats.exe"; Tasks: desktopicon

[UninstallDelete]
Type: filesandordirs; Name: "{app}"

[Code]
function HasWebView2Version(RootKey: Integer; const Key: string): Boolean;
var
  Version: string;
begin
  Result := False;
  if RegQueryStringValue(RootKey, Key + '\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version) then
  begin
    if (Version <> '') and (Version <> '0.0.0.0') then
      Result := True;
  end;
end;

function IsWebView2RuntimeInstalled(): Boolean;
var
  Key: string;
begin
  Key := 'Software';
  Result :=
    HasWebView2Version(HKCU, Key) or
    HasWebView2Version(HKLM, Key) or
    HasWebView2Version(HKLM32, Key);
end;

function InitializeSetup(): Boolean;
var
  ErrorCode: Integer;
begin
  Result := True;
  if not IsWebView2RuntimeInstalled() then
  begin
    if MsgBox(
      'Desktop Habitats needs the Microsoft Edge WebView2 Runtime.' + #13#10#13#10 +
      'It is included with Windows 11 and recent Microsoft Edge installations. ' +
      'Open the download page now to install it?' + #13#10#13#10 +
      'You can continue installing Desktop Habitats and install the runtime later.',
      mbConfirmation, MB_YESNO) = IDYES then
      ShellExec('open', 'https://developer.microsoft.com/microsoft-edge/webview2/', '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
  end;
end;

procedure StopRunningApp();
var
  ResultCode: Integer;
begin
  Exec('taskkill.exe', '/F /IM DesktopHabitats.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ErrorCode: Integer;
  Executable: string;
begin
  if CurStep = ssInstall then
    StopRunningApp
  else if CurStep = ssPostInstall then
  begin
    Executable := ExpandConstant('{app}\DesktopHabitats.exe');

    if WizardIsTaskSelected('autostart') then
      RegWriteStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run',
        'Desktop Habitats', '"' + Executable + '"');

    if WizardIsTaskSelected('still') then
    begin
      WizardForm.StatusLabel.Caption := 'Creating the still desktop picture from the aquarium...';
      Exec(Executable, '--capture-still', ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ErrorCode);
    end;

    if WizardIsTaskSelected('launch') then
      Exec(Executable, '', ExpandConstant('{app}'), SW_SHOWNORMAL, ewNoWait, ErrorCode);
  end;
end;

function InitializeUninstall(): Boolean;
begin
  StopRunningApp;
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Desktop Habitats');
end;
