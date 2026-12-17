; PharmaPro installer — Inno Setup 6 script
; Build (Windows par, ek command):
;   ISCC.exe installer\PharmaPro.iss
; Output: installer\Output\PharmaPro-Setup.exe
;
; Data ki hifazat: asal database %AppData%\PharmaPro\pharmacy.db mein rehta hai.
; Installer sirf program files lagata hai; seed DB program folder mein jata hai
; aur app pehli dafa (jab pharmacy.db mojood na ho) wahan se copy karti hai.
; Upgrade par customer ka data kabhi overwrite nahi hota.

#define MyAppName "PharmaPro"
#define MyAppVersion "1.29.0"
#define MyAppPublisher "PharmaPro"
#define MyAppExeName "PharmaPro.exe"
#define DistDir "..\dist\PharmaPro"

[Setup]
AppId={{8F3A2C41-6B7D-4E1A-9C52-1A2B3C4D5E6F}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=Output
OutputBaseFilename=PharmaPro-Setup
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
; Windows 7 SP1 se aage sab par chale
MinVersion=6.1sp1
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
UninstallDisplayName={#MyAppName} — Pharmacy Software
; Data folder uninstall par delete NAHI hota (customer ka data mehfooz rahe)

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Desktop par PharmaPro ka shortcut banayen"; GroupDescription: "Shortcuts:"

[Files]
; Program + dependencies (dist folder se; pehle Release build karke dist refresh karen)
Source: "{#DistDir}\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#DistDir}\PharmaPro.exe.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#DistDir}\Pharmacy.Core.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#DistDir}\System.Data.SQLite.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#DistDir}\ExcelDataReader.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#DistDir}\ExcelDataReader.DataSet.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#DistDir}\x64\SQLite.Interop.dll"; DestDir: "{app}\x64"; Flags: ignoreversion
Source: "{#DistDir}\x86\SQLite.Interop.dll"; DestDir: "{app}\x86"; Flags: ignoreversion
; Seed database (23k medicines + rates) — sirf program folder mein; app pehli
; dafa %AppData% mein copy karti hai. Existing pharmacy.db kabhi nahi chhedti.
Source: "{#DistDir}\pharmacy-seed.db"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "PharmaPro abhi chalayen"; Flags: nowait postinstall skipifsilent

[Code]
// .NET Framework 4.8 check: Win10/11 mein pehle se hota hai; Win7/8 par
// agar na ho to user ko download page ka link de kar ruk jayen.
function IsDotNet48Installed: Boolean;
var
  release: Cardinal;
begin
  Result := False;
  if RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full',
       'Release', release) then
    Result := release >= 528040;  // 4.8 = 528040 (Win10+), 528049 (Win7/8)
end;

function InitializeSetup: Boolean;
var
  errCode: Integer;
begin
  Result := True;
  if not IsDotNet48Installed then
  begin
    if MsgBox('PharmaPro ke liye Microsoft .NET Framework 4.8 chahiye, jo is computer par nahi mila.' + #13#10 +
              'Windows 10/11 mein ye pehle se hota hai; Windows 7/8 par ek dafa install karna hoga (muft hai).' + #13#10#13#10 +
              'Download page kholen?',
              mbConfirmation, MB_YESNO) = IDYES then
      ShellExec('open', 'https://dotnet.microsoft.com/download/dotnet-framework/net48',
                '', '', SW_SHOWNORMAL, ewNoWait, errCode);
    Result := False;  // pehle .NET lagayen, phir installer dobara chalayen
  end;
end;
