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
[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{userprograms}\GMPDT\GMPDT ({#Edition})"; Filename: "{app}\GMPDT.exe"
[Run]
Filename: "{app}\GMPDT.exe"; Description: "Open GMPDT"; Flags: nowait postinstall skipifsilent
[Code]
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
