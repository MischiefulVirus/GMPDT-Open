; SPDX-License-Identifier: GPL-3.0-or-later
; Data built and smoke-tested by scripts/package-offline.py. Keep editions side by side.
[Setup]
AppId=GMPDT-Offline-{#Edition}
AppName=GMPDT
AppVersion={#Edition}
AppPublisher=GMPDT
DefaultDirName={localappdata}\Programs\GMPDT\{#Edition}
DisableProgramGroupPage=yes
UsePreviousAppDir=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\GMPDT.exe
SetupIconFile={#AppIcon}
OutputDir={#OutputDirPath}
OutputBaseFilename=GMPDT-setup-win-x64
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
ChangesAssociations=yes
[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{userprograms}\GMPDT\GMPDT ({#Edition})"; Filename: "{app}\GMPDT.exe"
[Registry]
; Register an edition-specific handler because editions install side by side.
; Never set an extension's default ProgID or write UserChoice.
Root: HKCU; Subkey: "Software\Classes\GMPDT.Image.{#Edition}"; ValueType: string; ValueData: "GMPDT image"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\GMPDT.Image.{#Edition}\DefaultIcon"; ValueType: string; ValueData: """{app}\GMPDT.exe"",0"
Root: HKCU; Subkey: "Software\Classes\GMPDT.Image.{#Edition}\shell\open\command"; ValueType: string; ValueData: """{app}\GMPDT.exe"" ""%1"""
Root: HKCU; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "GMPDT-{#Edition}"; ValueData: "Software\GMPDT\Editions\{#Edition}\Capabilities"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\GMPDT\Editions\{#Edition}\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "GMPDT ({#Edition})"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\GMPDT\Editions\{#Edition}\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Open and edit supported images in GMPDT."
Root: HKCU; Subkey: "Software\GMPDT\Editions\{#Edition}\Capabilities"; ValueType: string; ValueName: "ApplicationIcon"; ValueData: """{app}\GMPDT.exe"",0"
#include "WindowsImageAssociations.iss"
[Run]
Filename: "{app}\GMPDT.exe"; Description: "Open GMPDT"; Flags: nowait postinstall skipifsilent
Filename: "{code:DefaultAppsUri}"; Description: "Choose GMPDT as the default for supported image types in Windows Settings"; Flags: shellexec nowait postinstall skipifsilent unchecked
[Code]
function DefaultAppsUri(Param: String): String;
var
  Version: TWindowsVersion;
begin
  GetWindowsVersionEx(Version);
  Result := 'ms-settings:defaultapps';
  if (Version.Major = 10) and (Version.Build >= 22000) then
    Result := Result + '?registeredAppUser=GMPDT-{#Edition}';
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  FileEntry: TFindRec;
begin
  Result := '';
  if FindFirst(AddBackslash(ExpandConstant('{app}')) + '*', FileEntry) then
  try
    repeat
      if (FileEntry.Name <> '.') and (FileEntry.Name <> '..') then
      begin
        Result := 'Choose a new empty folder. GMPDT does not overwrite an existing installation or your files.';
        Break;
      end;
    until not FindNext(FileEntry);
  finally
    FindClose(FileEntry);
  end;
end;
