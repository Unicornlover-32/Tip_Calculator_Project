; Inno Setup script for Tip Calculator (Inno Setup 6.3+ or 7).
; Normally run by build.ps1, which publishes the app first. To run it by hand:
;   ISCC.exe installer\TipCalculator.iss /DSourceDir=<dotnet publish output folder> /DAppVersion=1.1.0

#ifndef SourceDir
  #error SourceDir must point at the folder produced by "dotnet publish" (build.ps1 does this for you).
#endif
#ifndef AppVersion
  #define AppVersion "1.1.0"
#endif

#define AppName "Tip Calculator"
#define AppExe "TipCalculator.exe"

[Setup]
; The AppId identifies the app for upgrades and uninstalling. Never change it.
AppId={{6C3F2D7E-4B8A-4F1E-9C2D-7A5B1E8F3C40}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Tip Calculator
VersionInfoVersion={#AppVersion}
VersionInfoDescription={#AppName} Setup
; Installs for the current Windows user only, so no administrator password is needed.
PrivilegesRequired=lowest
DefaultDirName={autopf}\Tip Calculator
DisableDirPage=yes
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableReadyPage=yes
OutputDir=..\dist
OutputBaseFilename=TipCalculatorSetup
SetupIconFile=..\src\TipCalculator.App\Assets\TipCalculator.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
; Windows 10 or 11, 64-bit.
MinVersion=10.0
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Close Tip Calculator if it is open while installing an update.
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
// The tip records (in %LOCALAPPDATA%\TipCalculator) are never deleted by the uninstaller,
// so reinstalling brings everything back. Tell the user where they are.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and (not UninstallSilent) then
    MsgBox('Tip Calculator has been removed.' + #13#10 + #13#10 +
      'Your tip records have been kept, still locked with your password, in case you install it again. They are in:' + #13#10 +
      ExpandConstant('{localappdata}\TipCalculator'), mbInformation, MB_OK);
end;
