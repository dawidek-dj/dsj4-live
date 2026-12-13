; Instalator "Deluxe Ski Jump 4 - Live" (NSIS 3)
; Budowanie (z folderu aktualizacja/zrodla):  makensis instalator.nsi
; Wynik: Deluxe-Ski-Jump-4-Live-instalator.exe
;
; Instalator kopiuje starter do wybranego folderu (domyslnie Program Files), robi skroty,
; wpis w "Aplikacje / Dodaj lub usun programy" i deinstalator.
; Program, ustawienia i aktualizacje starter trzyma w %LOCALAPPDATA%\Deluxe Ski Jump 4 - Live,
; dlatego aktualizacje nie potrzebuja uprawnien administratora.

Unicode true
!include "MUI2.nsh"

!define APP "Deluxe Ski Jump 4 - Live"
!define EXE "Deluxe Ski Jump 4 - Live.exe"
!define UNKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\DSJ4Live"
!ifndef VER
  !define VER "13.12.2026-7"
!endif

Name "${APP}"
OutFile "Deluxe-Ski-Jump-4-Live-instalator.exe"
InstallDir "$PROGRAMFILES\${APP}"
InstallDirRegKey HKLM "${UNKEY}" "InstallLocation"
RequestExecutionLevel admin
SetCompressor /SOLID lzma
BrandingText "${APP}"

VIProductVersion "1.0.0.0"
VIAddVersionKey /LANG=1045 "ProductName" "${APP}"
VIAddVersionKey /LANG=1045 "FileDescription" "Instalator ${APP}"
VIAddVersionKey /LANG=1045 "FileVersion" "${VER}"
VIAddVersionKey /LANG=1045 "ProductVersion" "${VER}"
VIAddVersionKey /LANG=1045 "LegalCopyright" "Dawid"

!define MUI_ICON "DSJ4-Live.ico"
!define MUI_UNICON "DSJ4-Live.ico"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TEXT "Instalator zainstaluje program ${APP}: wyniki na żywo z Deluxe Ski Jump 4 dla Ciebie i kolegi.$\r$\n$\r$\nProgram sam pobiera aktualizacje przy każdym uruchomieniu. Twoje ustawienia i link do tablicy zapisują się w Twoim profilu Windows (AppData).$\r$\n$\r$\nKliknij Dalej, aby kontynuować."
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "Uruchom ${APP}"
!define MUI_FINISHPAGE_RUN_FUNCTION RunApp

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Polish"

Section "Program (wymagany)" SecMain
  SectionIn RO
  SetOutPath "$INSTDIR"
  File "/oname=${EXE}" "..\DSJ4-Live.exe"
  FileOpen $0 "$INSTDIR\instalator.txt" w
  FileWrite $0 "Zainstalowane instalatorem. Program i ustawienia: %LOCALAPPDATA%\${APP}$\r$\n"
  FileClose $0
  WriteUninstaller "$INSTDIR\Odinstaluj.exe"

  SetShellVarContext all
  CreateShortcut "$SMPROGRAMS\${APP}.lnk" "$INSTDIR\${EXE}" "" "$INSTDIR\${EXE}" 0
  CreateShortcut "$SMPROGRAMS\${APP} - folder ustawień.lnk" "$INSTDIR\${EXE}" "--pokaz-folder" "$INSTDIR\${EXE}" 0

  WriteRegStr HKLM "${UNKEY}" "DisplayName" "${APP}"
  WriteRegStr HKLM "${UNKEY}" "DisplayIcon" "$INSTDIR\${EXE},0"
  WriteRegStr HKLM "${UNKEY}" "DisplayVersion" "${VER}"
  WriteRegStr HKLM "${UNKEY}" "Publisher" "Dawid"
  WriteRegStr HKLM "${UNKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${UNKEY}" "UninstallString" '"$INSTDIR\Odinstaluj.exe"'
  WriteRegDWORD HKLM "${UNKEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNKEY}" "NoRepair" 1
  WriteRegDWORD HKLM "${UNKEY}" "EstimatedSize" 400
SectionEnd

Section "Skrót na Pulpicie" SecDesktop
  SetShellVarContext all
  CreateShortcut "$DESKTOP\${APP}.lnk" "$INSTDIR\${EXE}" "" "$INSTDIR\${EXE}" 0
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecMain} "Program ${APP} ze skrótem w Menu Start."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecDesktop} "Skrót do programu na Pulpicie."
!insertmacro MUI_FUNCTION_DESCRIPTION_END

; uruchomienie bez uprawnien administratora (przez Eksploratora), zeby program dzialal jako zwykly uzytkownik
Function RunApp
  Exec '"$WINDIR\explorer.exe" "$INSTDIR\${EXE}"'
FunctionEnd

Section "Uninstall"
  SetShellVarContext all
  Delete "$SMPROGRAMS\${APP}.lnk"
  Delete "$SMPROGRAMS\${APP} - folder ustawień.lnk"
  Delete "$DESKTOP\${APP}.lnk"
  Delete "$INSTDIR\${EXE}"
  Delete "$INSTDIR\instalator.txt"
  Delete "$INSTDIR\Odinstaluj.exe"
  RMDir "$INSTDIR"
  DeleteRegKey HKLM "${UNKEY}"

  SetShellVarContext current
  Delete "$SMPROGRAMS\${APP}.lnk"
  Delete "$DESKTOP\${APP}.lnk"
  MessageBox MB_YESNO|MB_ICONQUESTION "Usunąć też Twoje ustawienia, link do tablicy i pobrane pliki programu?$\r$\n$\r$\n(Tak = wszystko znika. Nie = przy ponownej instalacji wszystko wróci.)" /SD IDNO IDNO keep
    RMDir /r "$LOCALAPPDATA\${APP}"
  keep:
SectionEnd
