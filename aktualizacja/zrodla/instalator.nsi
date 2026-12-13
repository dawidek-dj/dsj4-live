; Instalator "Deluxe Ski Jump 4 - Live" (NSIS 3)
; Budowanie (z folderu aktualizacja/zrodla):  makensis instalator.nsi
; Wynik: Deluxe-Ski-Jump-4-Live-instalator.exe
;
; Instalator kopiuje starter do wybranego folderu (domyslnie Program Files), robi skroty,
; wpis w "Aplikacje / Dodaj lub usun programy" i deinstalator.
; Uzytkownicy dostaja prawo zapisu do folderu instalacji (icacls, grupa Users po SID), wiec program,
; ustawienia i aktualizacje leza w folderze instalacji i aktualizacja nie pyta o uprawnienia administratora.
; Instalator dla kolegi z wbudowanym linkiem:  makensis /DLINK="https://...?pokoj=...&widz=1" /DOUT=nazwa.exe instalator.nsi

Unicode true
!include "MUI2.nsh"
!include "nsDialogs.nsh"
!include "LogicLib.nsh"

!define APP "Deluxe Ski Jump 4 - Live"
!define EXE "Deluxe Ski Jump 4 - Live.exe"
!define UNKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\DSJ4Live"
!ifndef VER
  !define VER "13.12.2026-12"
!endif

Name "${APP}"
!ifdef OUT
OutFile "${OUT}"
!else
OutFile "Deluxe-Ski-Jump-4-Live-instalator.exe"
!endif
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
!define MUI_WELCOMEPAGE_TEXT "Instalator zainstaluje program ${APP}: wyniki na żywo z Deluxe Ski Jump 4 dla Ciebie i kolegi.$\r$\n$\r$\nProgram sam pobiera aktualizacje przy każdym uruchomieniu. Ustawienia zmienisz później w Menu Start: ${APP} - Setup.$\r$\n$\r$\nKliknij Dalej, aby kontynuować."
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "Uruchom ${APP}"
!define MUI_FINISHPAGE_RUN_FUNCTION RunApp
!define MUI_FINISHPAGE_TEXT "Program jest zainstalowany.$\r$\n$\r$\nPrzypięcie do paska zadań: po uruchomieniu kliknij prawym przyciskiem ikonę programu na pasku zadań i wybierz „Przypnij do paska zadań”. Windows nie pozwala instalatorom robić tego automatycznie."

!insertmacro MUI_PAGE_WELCOME
Page custom RolePage RolePageLeave
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Polish"

Var hRGracz
Var hRAdmin
Var hPass
Var hLink
Var hLinkLbl
Var hNick
Var hJumper
Var hComps
Var vComps
Var vRole
Var vLink
Var vNick
Var vJumper

Function .onInit
  InitPluginsDir
  File "/oname=$PLUGINSDIR\starter.exe" "..\DSJ4-Live.exe"
  StrCpy $vRole "gracz"
!ifdef LINK
  StrCpy $vLink "${LINK}"
!endif
FunctionEnd

Function RolePage
  !insertmacro MUI_HEADER_TEXT "Kim jesteś?" "Wybór zapisze się na tym komputerze."
  nsDialogs::Create 1018
  Pop $0
  ${NSD_CreateRadioButton} 0 0 100% 12u "Gracz"
  Pop $hRGracz
  ${NSD_CreateRadioButton} 0 14u 100% 12u "Admin (Dawid) - wymaga hasła"
  Pop $hRAdmin
  ${NSD_CreateLabel} 12u 30u 60u 12u "Hasło admina:"
  Pop $0
  ${NSD_CreatePassword} 75u 28u 150u 13u ""
  Pop $hPass
  ${NSD_CreateLabel} 0 50u 100% 12u "Link od admina (admin widzi go w oknie swojego programu):"
  Pop $hLinkLbl
  ${NSD_CreateText} 0 62u 100% 13u "$vLink"
  Pop $hLink
  ${NSD_CreateLabel} 0 84u 120u 12u "Twoja nazwa na tablicy:"
  Pop $0
  ${NSD_CreateText} 125u 82u 120u 13u "$vNick"
  Pop $hNick
  ${NSD_CreateLabel} 0 102u 120u 12u "Twój skoczek (jak w grze):"
  Pop $0
  ${NSD_CreateText} 125u 100u 120u 13u "$vJumper"
  Pop $hJumper
  ${NSD_CreateLabel} 0 120u 120u 12u "Konkursów w sezonie:"
  Pop $0
  ${NSD_CreateNumber} 125u 118u 40u 13u "$vComps"
  Pop $hComps
  ${NSD_CreateLabel} 0 136u 100% 12u "Puste pola możesz uzupełnić później w ${APP} - Setup."
  Pop $0
  ${NSD_OnClick} $hRGracz RoleChanged
  ${NSD_OnClick} $hRAdmin RoleChanged
  ${If} $vRole == "admin"
    ${NSD_Check} $hRAdmin
  ${Else}
    ${NSD_Check} $hRGracz
  ${EndIf}
  Call RoleChanged
!ifdef LINK
  ShowWindow $hLink ${SW_HIDE}
  ${NSD_SetText} $hLinkLbl "Pokój jest już wpisany w tym instalatorze."
!endif
  nsDialogs::Show
FunctionEnd

Function RoleChanged
  ${NSD_GetState} $hRAdmin $0
  ${If} $0 == ${BST_CHECKED}
    EnableWindow $hPass 1
!ifndef LINK
    ${NSD_SetText} $hLinkLbl "Masz już pokój? Wklej swój stary link tablicy (puste = nowy pokój):"
!endif
  ${Else}
    EnableWindow $hPass 0
!ifndef LINK
    ${NSD_SetText} $hLinkLbl "Link od admina (admin widzi go w oknie swojego programu):"
!endif
  ${EndIf}
FunctionEnd

Function RolePageLeave
  ${NSD_GetText} $hLink $vLink
  ${NSD_GetText} $hNick $vNick
  ${NSD_GetText} $hJumper $vJumper
  ${NSD_GetText} $hComps $vComps
  ${NSD_GetState} $hRAdmin $0
  ${If} $0 == ${BST_CHECKED}
    ${NSD_GetText} $hPass $1
    nsExec::ExecToStack '"$PLUGINSDIR\starter.exe" "--sprawdz-haslo=$1"'
    Pop $2
    Pop $3
    ${If} $2 != "0"
      MessageBox MB_OK|MB_ICONEXCLAMATION "Złe hasło admina. Jeśli jesteś zwykłym graczem, zaznacz „Gracz”."
      Abort
    ${EndIf}
    StrCpy $vRole "admin"
  ${Else}
    StrCpy $vRole "gracz"
    ${If} $vLink == ""
      MessageBox MB_OK|MB_ICONINFORMATION "Wklej link od admina. Admin widzi go w oknie programu jako „Link dla kolegi do instalacji” albo na tablicy w panelu admina jako „Link dla widzów”."
      Abort
    ${EndIf}
  ${EndIf}
FunctionEnd

Section "Program (wymagany)" SecMain
  SectionIn RO
  SetOutPath "$INSTDIR"
  File "/oname=${EXE}" "..\DSJ4-Live.exe"
  FileOpen $0 "$INSTDIR\wybor.txt" w
  FileWriteWord $0 0xFEFF
  FileWriteUTF16LE $0 "rola=$vRole$\r$\nlink=$vLink$\r$\nnick=$vNick$\r$\nskoczek=$vJumper$\r$\nkonkursy=$vComps$\r$\n"
  FileClose $0
  FileOpen $0 "$INSTDIR\instalator.txt" w
  FileWrite $0 "Zainstalowane instalatorem. Program i ustawienia: %LOCALAPPDATA%\${APP}$\r$\n"
  FileClose $0
  WriteUninstaller "$INSTDIR\Odinstaluj.exe"
  ; zapis dla grupy Uzytkownicy (SID S-1-5-32-545 dziala w kazdej wersji jezykowej Windows)
  nsExec::ExecToStack 'icacls "$INSTDIR" /grant *S-1-5-32-545:(OI)(CI)M /T /Q'
  Pop $0
  Pop $1
  CreateShortcut "$INSTDIR\${APP} - Setup.lnk" "$INSTDIR\${EXE}" "--ustawienia" "$INSTDIR\${EXE}" 0

  SetShellVarContext all
  Delete "$SMPROGRAMS\${APP} - folder ustawień.lnk"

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

Section "Skrót w Menu Start" SecStart
  SetShellVarContext all
  CreateShortcut "$SMPROGRAMS\${APP}.lnk" "$INSTDIR\${EXE}" "" "$INSTDIR\${EXE}" 0
  CreateShortcut "$SMPROGRAMS\${APP} - Setup.lnk" "$INSTDIR\${EXE}" "--ustawienia" "$INSTDIR\${EXE}" 0
SectionEnd

Section "Skrót na Pulpicie" SecDesktop
  SetShellVarContext all
  CreateShortcut "$DESKTOP\${APP}.lnk" "$INSTDIR\${EXE}" "" "$INSTDIR\${EXE}" 0
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecMain} "Program ${APP}."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecStart} "Skróty do programu i do okna ustawień (Setup) w Menu Start."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecDesktop} "Skrót do programu na Pulpicie."
!insertmacro MUI_FUNCTION_DESCRIPTION_END

; uruchomienie bez uprawnien administratora (przez Eksploratora), zeby program dzialal jako zwykly uzytkownik
Function RunApp
  Exec '"$WINDIR\explorer.exe" "$INSTDIR\${EXE}"'
FunctionEnd

Section "Uninstall"
  SetShellVarContext all
  Delete "$SMPROGRAMS\${APP}.lnk"
  Delete "$SMPROGRAMS\${APP} - Setup.lnk"
  Delete "$SMPROGRAMS\${APP} - folder ustawień.lnk"
  Delete "$DESKTOP\${APP}.lnk"
  DeleteRegKey HKLM "${UNKEY}"
  SetShellVarContext current
  Delete "$SMPROGRAMS\${APP}.lnk"
  Delete "$SMPROGRAMS\${APP} - Setup.lnk"
  Delete "$DESKTOP\${APP}.lnk"

  MessageBox MB_YESNO|MB_ICONQUESTION "Usunąć też Twoje ustawienia, link do tablicy i pobrane pliki programu?$\r$\n$\r$\n(Tak = wszystko znika. Nie = ustawienia zostają w folderze programu i wrócą przy ponownej instalacji.)" /SD IDNO IDNO keep
    RMDir /r "$INSTDIR"
    RMDir /r "$LOCALAPPDATA\${APP}"
    Goto done
  keep:
    Delete "$INSTDIR\${EXE}"
    Delete "$INSTDIR\${APP} - Setup.lnk"
    Delete "$INSTDIR\instalator.txt"
    Delete "$INSTDIR\wybor.txt"
    Delete "$INSTDIR\Odinstaluj.exe"
  done:
SectionEnd
