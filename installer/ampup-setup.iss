; Inno Setup Script for Amp Up
; Download Inno Setup from https://jrsoftware.org/isinfo.php

#define MyAppName "Amp Up"
#include "version.iss"
#define MyAppPublisher "Tyson Wolf"
#define MyAppExeName "AmpUp.exe"
#define MyAppURL "https://github.com/audioslayer/ampup"
#ifndef PublishDir
  #define PublishDir "..\publish"
#endif

[Setup]
AppId={{E7B3F2A1-9C4D-4E8F-B6A2-1D3F5E7A9B0C}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=..\installer\output
OutputBaseFilename=AmpUp-Setup-{#MyAppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayName={#MyAppName}
UninstallDisplayIcon={app}\ampup.ico
SetupIconFile=..\Assets\ampup.ico
VersionInfoVersion={#MyAppFileVersion}
VersionInfoTextVersion={#MyAppVersion}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
; Include all published files from the self-contained publish output
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; Include icon file for shortcuts
Source: "..\Assets\ampup.ico"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\ampup.ico"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\ampup.ico"; Tasks: desktopicon

[Run]
; Lets Amp Up hear Govee lights on the local network without Windows asking the user
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Amp Up (Govee lights)"""; Flags: runhidden
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""Amp Up (Govee lights)"" dir=in action=allow program=""{app}\{#MyAppExeName}"" protocol=UDP localport=4002 remoteip=localsubnet profile=any"; Flags: runhidden
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\schtasks.exe"; Parameters: "/delete /tn ""Amp Up PC lights"" /f"; Flags: runhidden; RunOnceId: "PcLightsTask"
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Amp Up (Govee lights)"""; Flags: runhidden; RunOnceId: "FirewallRule"

[Code]
// Ends Amp Up, without its helper or with it, and waits until the processes are gone so their files can be replaced.
procedure StopAmpUp(Helper: Boolean);
var
  Locator, Service, Processes, One: Variant;
  I, Round: Integer;
  Line: String;
begin
  for Round := 1 to 20 do
  begin
    // Each round on its own: a process that ends while it's being looked at is an error here, and no reason to stop waiting
    try
      Locator := CreateOleObject('WbemScripting.SWbemLocator');
      Service := Locator.ConnectServer('.', 'root\cimv2');
      Processes := Service.ExecQuery('SELECT * FROM Win32_Process WHERE Name = ''AmpUp.exe''');
      if Processes.Count = 0 then Exit;
      for I := 0 to Processes.Count - 1 do
      begin
        One := Processes.ItemIndex(I);
        Line := '';
        if not VarIsNull(One.CommandLine) then Line := One.CommandLine;
        if Helper or (Pos('--pc-lights', Line) = 0) then One.Terminate();
      end;
    except
      Log('StopAmpUp: ' + GetExceptionMessage);
    end;
    Sleep(400);
  end;
end;

function InitializeSetup(): Boolean;
var
  ResultCode: Integer;
begin
  // Ask running instances to close before install/upgrade, then force only
  // as a fallback so config/profile writes get a chance to finish.
  Exec('taskkill', '/im "AmpUp.exe"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(1000);
  // Its helper for RAM and motherboard lights then gives the lights back and ends by itself
  StopAmpUp(False);
  Exec('taskkill', '/f /im "AmpUp.exe"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  StopAmpUp(True);
  Result := True;
end;
