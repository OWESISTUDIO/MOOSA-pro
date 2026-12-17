; PharmaPro installer — NSIS script (Linux par makensis se banta hai)
; Build:  makensis installer/PharmaPro.nsi
; Output: ~/workspace/your_files/PharmaPro-Setup.exe  (neeche OutFile dekhen)
;
; Data ki hifazat: asal database %AppData%\PharmaPro\pharmacy.db mein rehta hai.
; Installer sirf program files lagata hai; seed DB program folder mein jata hai
; aur app pehli dafa (jab pharmacy.db mojood na ho) wahan se copy karti hai.
; Upgrade / uninstall par customer ka data kabhi delete/overwrite nahi hota.

Unicode True
RequestExecutionLevel admin
; Whisper model pehle se compressed hai — zlib tez hai, size taqreeban wohi
SetCompressor /SOLID lzma

!define APPNAME "MOOSApro"
!define APPVERSION "1.47.0"
!define PUBLISHER "MOOSApro"
!define EXENAME "PharmaPro.exe"
!define DISTDIR "../dist/PharmaPro"
!define ICONFILE "../Pharmacy.App/PharmaPro.ico"
!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\PharmaPro"

Name "${APPNAME}"
OutFile "../../your_files/MOOSApro-Setup-v1.47.exe"
InstallDir "$PROGRAMFILES64\PharmaPro"
InstallDirRegKey HKLM "${UNINSTKEY}" "InstallLocation"
BrandingText "MOOSApro — Pharmacy Software"
VIProductVersion "1.47.0.0"
VIAddVersionKey "ProductName" "MOOSApro"
VIAddVersionKey "CompanyName" "MOOSApro"
VIAddVersionKey "FileDescription" "MOOSApro Setup — Pharmacy Software"
VIAddVersionKey "FileVersion" "${APPVERSION}"
VIAddVersionKey "ProductVersion" "${APPVERSION}"
VIAddVersionKey "LegalCopyright" "MOOSApro"

!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "x64.nsh"

!define MUI_ICON "${ICONFILE}"
!define MUI_UNICON "${ICONFILE}"
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN "$INSTDIR\${EXENAME}"
!define MUI_FINISHPAGE_RUN_TEXT "MOOSApro abhi chalayen"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "English"

; ---------------------------------------------------------------------------
; .NET Framework 4.8 check: Win10/11 mein pehle se hota hai; Win7/8 par
; agar na ho to user ko download page ka link de kar ruk jayen (silently fail nahi).
Function .onInit
  ; 64-bit Windows par Program Files (64-bit) istemal karen; 32-bit par aam wala.
  ${If} ${RunningX64}
    SetRegView 64
    StrCpy $INSTDIR "$PROGRAMFILES64\PharmaPro"
  ${Else}
    SetRegView 32
    StrCpy $INSTDIR "$PROGRAMFILES\PharmaPro"
  ${EndIf}

  ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
  ${If} $0 < 528040
    MessageBox MB_YESNO|MB_ICONEXCLAMATION \
      "MOOSApro ke liye Microsoft .NET Framework 4.8 chahiye, jo is computer par nahi mila.$\r$\n$\r$\nWindows 10/11 mein ye pehle se hota hai; Windows 7/8 par ek dafa install karna hoga (muft hai).$\r$\n$\r$\nDownload page kholen?" \
      IDYES openDotNetPage IDNO abortInstall
    openDotNetPage:
      ExecShell "open" "https://dotnet.microsoft.com/download/dotnet-framework/net48"
    abortInstall:
      MessageBox MB_OK|MB_ICONINFORMATION \
        ".NET Framework 4.8 install karne ke baad MOOSApro Setup dobara chalayen."
      Abort
  ${EndIf}
FunctionEnd

; ---------------------------------------------------------------------------
Section "MOOSApro (required)" SecMain
  SectionIn RO

  ; Agar MOOSApro pehle se khula hai to band kar den — warna file
  ; "Error opening file for writing" de kar install rok deti hai.
  DetailPrint "Khula hua MOOSApro band kar rahe hain..."
  nsExec::ExecToLog 'taskkill /IM PharmaPro.exe /F'
  Sleep 800

  SetOutPath "$INSTDIR"

  ; Program + dependencies (dist folder se)
  File "${DISTDIR}/${EXENAME}"
  File "${DISTDIR}/PharmaPro.exe.config"
  File "${DISTDIR}/Pharmacy.Core.dll"
  File "${DISTDIR}/System.Data.SQLite.dll"
  File "${DISTDIR}/ExcelDataReader.dll"
  File "${DISTDIR}/ExcelDataReader.DataSet.dll"

  SetOutPath "$INSTDIR\x64"
  File "${DISTDIR}/x64/SQLite.Interop.dll"
  SetOutPath "$INSTDIR\x86"
  File "${DISTDIR}/x86/SQLite.Interop.dll"

  ; Seed database (23k medicines + rates) — sirf program folder mein.
  ; App pehli dafa %AppData%\PharmaPro\pharmacy.db mein copy karti hai;
  ; existing pharmacy.db installer kabhi nahi chhedta (upgrade-safe).
  SetOutPath "$INSTDIR"
  File /nonfatal "${DISTDIR}/pharmacy-seed.db"

  ; Voice Assistant: Whisper (offline Urdu) exe ke sath bundle hai —
  ; Windows speech Urdu nahi samajhti thi, is liye ye lazmi hai.
  SetOutPath "$INSTDIR\voice"
  File "${DISTDIR}/voice/whisper-cli.exe"
  File "${DISTDIR}/voice/whisper.dll"
  File "${DISTDIR}/voice/ggml.dll"
  File "${DISTDIR}/voice/ggml-base.dll"
  File "${DISTDIR}/voice/ggml-cpu.dll"
  File "${DISTDIR}/voice/ggml-base-q5_1.bin"
  ; MSVCP140 missing fix: whisper/ggml ko Visual C++ runtime
  ; chahiye jo har PC par nahi hota — chaaron DLLs voice folder
  ; mein app-local bundle hain, alag redist install nahi chahiye
  File "${DISTDIR}/voice/msvcp140.dll"
  File "${DISTDIR}/voice/vcruntime140.dll"
  File "${DISTDIR}/voice/vcruntime140_1.dll"
  File "${DISTDIR}/voice/vcomp140.dll"
  ; v1.41 ka bara model upgrade par saaf — warna app sab se bara
  ; model chun kar sust ho jati hai, do model nahi rehne chahyen
  Delete "$INSTDIR\voice\ggml-small-q5_1.bin"

  ; Icon file bhi sath (shortcuts ke liye)
  File "/oname=PharmaPro.ico" "${ICONFILE}"

  ; Purane naam (PharmaPro) ke shortcuts hata den — ab naam MOOSApro hai
  Delete "$DESKTOP\PharmaPro.lnk"
  Delete "$SMPROGRAMS\PharmaPro\PharmaPro.lnk"
  Delete "$SMPROGRAMS\PharmaPro\Uninstall PharmaPro.lnk"
  RMDir "$SMPROGRAMS\PharmaPro"

  ; Shortcuts — Desktop + Start Menu, MOOSApro icon ke sath
  CreateShortcut "$DESKTOP\${APPNAME}.lnk" "$INSTDIR\${EXENAME}" "" "$INSTDIR\PharmaPro.ico"
  CreateDirectory "$SMPROGRAMS\${APPNAME}"
  CreateShortcut "$SMPROGRAMS\${APPNAME}\${APPNAME}.lnk" "$INSTDIR\${EXENAME}" "" "$INSTDIR\PharmaPro.ico"
  CreateShortcut "$SMPROGRAMS\${APPNAME}\Uninstall ${APPNAME}.lnk" "$INSTDIR\Uninstall.exe" "" "$INSTDIR\PharmaPro.ico"

  ; Uninstaller + Add/Remove Programs entry
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayName" "${APPNAME} — Pharmacy Software"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayVersion" "${APPVERSION}"
  WriteRegStr HKLM "${UNINSTKEY}" "Publisher" "${PUBLISHER}"
  WriteRegStr HKLM "${UNINSTKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayIcon" "$INSTDIR\PharmaPro.ico"
  WriteRegStr HKLM "${UNINSTKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKLM "${UNINSTKEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNINSTKEY}" "NoRepair" 1
SectionEnd

; ---------------------------------------------------------------------------
Section "Uninstall"
  ${If} ${RunningX64}
    SetRegView 64
  ${Else}
    SetRegView 32
  ${EndIf}

  nsExec::ExecToLog 'taskkill /IM PharmaPro.exe /F'
  Sleep 800

  ; Sirf program files hatayen.
  ; %AppData%\PharmaPro (pharmacy.db = customer ka data) DELETE NAHI hota.
  Delete "$INSTDIR\${EXENAME}"
  Delete "$INSTDIR\PharmaPro.exe.config"
  Delete "$INSTDIR\Pharmacy.Core.dll"
  Delete "$INSTDIR\System.Data.SQLite.dll"
  Delete "$INSTDIR\ExcelDataReader.dll"
  Delete "$INSTDIR\ExcelDataReader.DataSet.dll"
  Delete "$INSTDIR\pharmacy-seed.db"
  Delete "$INSTDIR\voice\whisper-cli.exe"
  Delete "$INSTDIR\voice\whisper.dll"
  Delete "$INSTDIR\voice\ggml.dll"
  Delete "$INSTDIR\voice\ggml-base.dll"
  Delete "$INSTDIR\voice\ggml-cpu.dll"
  Delete "$INSTDIR\voice\ggml-base-q5_1.bin"
  Delete "$INSTDIR\voice\ggml-small-q5_1.bin"
  Delete "$INSTDIR\voice\msvcp140.dll"
  Delete "$INSTDIR\voice\vcruntime140.dll"
  Delete "$INSTDIR\voice\vcruntime140_1.dll"
  Delete "$INSTDIR\voice\vcomp140.dll"
  RMDir "$INSTDIR\voice"
  Delete "$INSTDIR\PharmaPro.ico"
  Delete "$INSTDIR\x64\SQLite.Interop.dll"
  Delete "$INSTDIR\x86\SQLite.Interop.dll"
  RMDir "$INSTDIR\x64"
  RMDir "$INSTDIR\x86"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"

  Delete "$DESKTOP\${APPNAME}.lnk"
  Delete "$DESKTOP\PharmaPro.lnk"
  Delete "$SMPROGRAMS\PharmaPro\PharmaPro.lnk"
  Delete "$SMPROGRAMS\PharmaPro\Uninstall PharmaPro.lnk"
  RMDir "$SMPROGRAMS\PharmaPro"
  Delete "$SMPROGRAMS\${APPNAME}\${APPNAME}.lnk"
  Delete "$SMPROGRAMS\${APPNAME}\Uninstall ${APPNAME}.lnk"
  RMDir "$SMPROGRAMS\${APPNAME}"

  DeleteRegKey HKLM "${UNINSTKEY}"

  DetailPrint "Note: aap ka pharmacy data %AppData%\PharmaPro mein mehfooz hai, delete nahi hua."
SectionEnd
