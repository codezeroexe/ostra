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
  !define VERSION "1.0.0"
!endif
!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\Ostra"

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
