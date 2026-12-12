; Ostra installer for Windows x64, per user (no administrator rights).
; Build (from desktop/):
;   dotnet publish src/Ostra.Desktop -c Release -r win-x64 --self-contained \
;     -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish/win-x64
;   makensis installer/ostra.nsi
; Not signed. The books in %LOCALAPPDATA%\Ostra are never touched.

Unicode true
SetCompressor /SOLID lzma
RequestExecutionLevel user

!ifndef VERSION
  !define VERSION "1.0.1"
!endif
!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\Ostra"

!include "FileFunc.nsh"

Name "Ostra"
OutFile "Ostra-Setup-${VERSION}.exe"
; Kept apart from the books folder, %LOCALAPPDATA%\Ostra.
InstallDir "$LOCALAPPDATA\Programs\Ostra"
Icon "..\src\Ostra.Desktop\Assets\ostra.ico"
UninstallIcon "..\src\Ostra.Desktop\Assets\ostra.ico"
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "Ostra"
VIAddVersionKey "CompanyName" "Ostra"
VIAddVersionKey "FileDescription" "Ostra setup"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "Ostra"

Page instfiles
UninstPage uninstConfirm
UninstPage instfiles

; A running copy keeps Ostra.exe locked, so it cannot be opened for writing.
!macro StopIfRunning
  IfFileExists "$INSTDIR\Ostra.exe" 0 +7
  ClearErrors
  FileOpen $0 "$INSTDIR\Ostra.exe" a
  IfErrors 0 +4
  MessageBox MB_OK|MB_ICONEXCLAMATION "Close Ostra first." /SD IDOK
  SetErrorLevel 2
  Abort
  FileClose $0
!macroend

Function .onInit
  !insertmacro StopIfRunning
FunctionEnd

Function un.onInit
  !insertmacro StopIfRunning
FunctionEnd

Section
  SetOutPath "$INSTDIR"
  File "..\publish\win-x64\Ostra.exe"
  File "..\publish\win-x64\questpdf_fonts_lato.br"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "$SMPROGRAMS\Ostra.lnk" "$INSTDIR\Ostra.exe"
  CreateShortcut "$DESKTOP\Ostra.lnk" "$INSTDIR\Ostra.exe"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayName" "Ostra"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINSTKEY}" "Publisher" "Ostra"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayIcon" "$INSTDIR\Ostra.exe"
  WriteRegStr HKCU "${UNINSTKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${UNINSTKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTKEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  IntFmt $0 "0x%08X" $0
  WriteRegDWORD HKCU "${UNINSTKEY}" "EstimatedSize" "$0"
  WriteRegDWORD HKCU "${UNINSTKEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTKEY}" "NoRepair" 1
SectionEnd

; Removes only what the installer wrote, by name.
Section "Uninstall"
  Delete "$INSTDIR\Ostra.exe"
  Delete "$INSTDIR\questpdf_fonts_lato.br"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  Delete "$SMPROGRAMS\Ostra.lnk"
  Delete "$DESKTOP\Ostra.lnk"
  DeleteRegKey HKCU "${UNINSTKEY}"
SectionEnd
