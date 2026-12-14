; Stage extracted MOOSApro-Preview under dist, then run makensis installer/NordicPreview.nsi
Unicode True
RequestExecutionLevel user
SetCompressor /SOLID lzma

!define APPNAME "MOOSApro Nordic Preview"
!define APPVERSION "1.28.0"
!define PUBLISHER "MOOSApro"
!define EXENAME "PharmaPro.exe"
!define DISTDIR "../dist/MOOSApro-Preview"
!define ICONFILE "../Pharmacy.App/PharmaPro.ico"
!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\MOOSAproNordicPreview"

Name "${APPNAME}"
OutFile "../dist/MOOSApro-Nordic-Setup.exe"
InstallDir "$LOCALAPPDATA\Programs\MOOSApro-Nordic-Preview"
BrandingText "MOOSApro — Pharmacy Software"
VIProductVersion "1.28.0.0"
VIAddVersionKey "ProductName" "MOOSApro"
VIAddVersionKey "CompanyName" "MOOSApro"
VIAddVersionKey "FileDescription" "MOOSApro Nordic Preview Setup"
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

!define MUI_WELCOMEPAGE_TITLE "MOOSApro Nordic Preview"
!define MUI_WELCOMEPAGE_TEXT "Install the Nordic Blue test version for your Windows account.$\r$\n$\r$\nUse sample data only. This preview shares its database with the portable Nordic Preview. Your regular MOOSApro installation stays separate.$\r$\n$\r$\nClose the preview before installing. Reinstalling or uninstalling keeps your preview data."
!insertmacro MUI_PAGE_WELCOME

!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "English"

Function .onInit
  ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
  ${If} $0 < 528040
    MessageBox MB_YESNO|MB_ICONEXCLAMATION "Microsoft .NET Framework 4.8 is required. Open the Microsoft download page?" /SD IDNO IDNO stop
    ExecShell "open" "https://dotnet.microsoft.com/download/dotnet-framework/net48"
    stop:
    Abort
  ${EndIf}
FunctionEnd

!macro CheckClosed
  IfFileExists "$INSTDIR\PharmaPro.exe" 0 ready
  retryCheck:
    ClearErrors
    FileOpen $0 "$INSTDIR\PharmaPro.exe" a
    IfErrors busy
    FileClose $0
    Goto ready
  busy:
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "Save your work and close MOOSApro Nordic Preview first." /SD IDCANCEL IDRETRY retryCheck
    Abort
  ready:
!macroend

Section "MOOSApro (required)" SecMain
  SectionIn RO

  !insertmacro CheckClosed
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

  SetOutPath "$INSTDIR"
  File "${DISTDIR}/PREVIEW.txt"
  ; Icon file bhi sath (shortcuts ke liye)
  File "/oname=PharmaPro.ico" "${ICONFILE}"

  ; Shortcuts — Desktop + Start Menu, MOOSApro icon ke sath
  CreateShortcut "$DESKTOP\${APPNAME}.lnk" "$INSTDIR\${EXENAME}" "" "$INSTDIR\PharmaPro.ico"
  CreateDirectory "$SMPROGRAMS\${APPNAME}"
  CreateShortcut "$SMPROGRAMS\${APPNAME}\${APPNAME}.lnk" "$INSTDIR\${EXENAME}" "" "$INSTDIR\PharmaPro.ico"
  CreateShortcut "$SMPROGRAMS\${APPNAME}\Uninstall ${APPNAME}.lnk" "$INSTDIR\Uninstall.exe" "" "$INSTDIR\PharmaPro.ico"

  ; Uninstaller + Add/Remove Programs entry
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayName" "${APPNAME} — Pharmacy Software"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayVersion" "${APPVERSION}"
  WriteRegStr HKCU "${UNINSTKEY}" "Publisher" "${PUBLISHER}"
  WriteRegStr HKCU "${UNINSTKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayIcon" "$INSTDIR\PharmaPro.ico"
  WriteRegStr HKCU "${UNINSTKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKCU "${UNINSTKEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTKEY}" "NoRepair" 1
SectionEnd

; ---------------------------------------------------------------------------
Section "Uninstall"
  !insertmacro CheckClosed
  Delete "$INSTDIR\${EXENAME}"
  Delete "$INSTDIR\PharmaPro.exe.config"
  Delete "$INSTDIR\Pharmacy.Core.dll"
  Delete "$INSTDIR\System.Data.SQLite.dll"
  Delete "$INSTDIR\ExcelDataReader.dll"
  Delete "$INSTDIR\ExcelDataReader.DataSet.dll"
  Delete "$INSTDIR\PREVIEW.txt"
  Delete "$INSTDIR\PharmaPro.ico"
  Delete "$INSTDIR\x64\SQLite.Interop.dll"
  Delete "$INSTDIR\x86\SQLite.Interop.dll"
  RMDir "$INSTDIR\x64"
  RMDir "$INSTDIR\x86"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"

  Delete "$DESKTOP\${APPNAME}.lnk"
  Delete "$SMPROGRAMS\${APPNAME}\${APPNAME}.lnk"
  Delete "$SMPROGRAMS\${APPNAME}\Uninstall ${APPNAME}.lnk"
  RMDir "$SMPROGRAMS\${APPNAME}"

  DeleteRegKey HKCU "${UNINSTKEY}"

  DetailPrint "Preview data retained in AppData."
SectionEnd
