; RomRedux setup for Windows. tools/package_release.py builds it:
;   makensis /INPUTCHARSET UTF8 /DVERSION=0.7.10 /DEXE=<RomRedux.exe> /DREMOVER=<uninstall.cmd> /DOUT=<RomRedux-Setup.exe> RomRedux.nsi
; For the current user only, so no administrator rights. There is no second uninstaller: Windows' list of apps starts
; RomRedux's own removal, and src/Installed.cs keeps the line in that list right after updates inside the app.
; Silent: /S, with /D=<folder> last; it makes no desktop shortcut. Exit code 2: RomRedux was open, or a newer version is installed.
Unicode true
!include MUI2.nsh
!include nsDialogs.nsh
!include LogicLib.nsh
!include FileFunc.nsh
!include WordFunc.nsh
!include x64.nsh
!include WinVer.nsh
!define KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\RomRedux"

Name "RomRedux"
OutFile "${OUT}"
InstallDir "$LOCALAPPDATA\Programs\RomRedux"
InstallDirRegKey HKCU "${KEY}" InstallLocation      ; an update goes where RomRedux already is
RequestExecutionLevel user
AllowSkipFiles off
SetDateSave off
SetCompressor /SOLID lzma
BrandingText "RomRedux ${VERSION}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey ProductName "RomRedux Setup"
VIAddVersionKey FileDescription "RomRedux Setup"
VIAddVersionKey FileVersion "${VERSION}"
VIAddVersionKey ProductVersion "${VERSION}"
VIAddVersionKey LegalCopyright "MIT License"

!define MUI_ICON "..\src\RomRedux.ico"
!define MUI_WELCOMEFINISHPAGE_BITMAP "side.bmp"
!define MUI_FINISHPAGE_RUN "$INSTDIR\RomRedux.exe"
!define MUI_PAGE_CUSTOMFUNCTION_LEAVE CheckFolder
!insertmacro MUI_PAGE_DIRECTORY
Page custom AskDesktop KeepDesktop
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

; The first one is used where Windows speaks none of them.
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "Turkish"
!insertmacro MUI_LANGUAGE "German"
!insertmacro MUI_LANGUAGE "French"
!insertmacro MUI_LANGUAGE "Italian"
!insertmacro MUI_LANGUAGE "Spanish"
!insertmacro MUI_LANGUAGE "Polish"
!insertmacro MUI_LANGUAGE "Portuguese"

LangString DeskTitle ${LANG_ENGLISH} "Desktop shortcut"
LangString DeskTitle ${LANG_TURKISH} "Masaüstü kısayolu"
LangString DeskTitle ${LANG_GERMAN} "Desktopverknüpfung"
LangString DeskTitle ${LANG_FRENCH} "Raccourci sur le bureau"
LangString DeskTitle ${LANG_ITALIAN} "Collegamento sul desktop"
LangString DeskTitle ${LANG_SPANISH} "Acceso directo en el escritorio"
LangString DeskTitle ${LANG_POLISH} "Skrót na pulpicie"
LangString DeskTitle ${LANG_PORTUGUESE} "Atalho no ambiente de trabalho"

LangString DeskAsk ${LANG_ENGLISH} "Should RomRedux have a shortcut on the desktop?"
LangString DeskAsk ${LANG_TURKISH} "Masaüstüne RomRedux kısayolu konsun mu?"
LangString DeskAsk ${LANG_GERMAN} "Soll RomRedux eine Verknüpfung auf dem Desktop bekommen?"
LangString DeskAsk ${LANG_FRENCH} "Faut-il créer un raccourci RomRedux sur le bureau ?"
LangString DeskAsk ${LANG_ITALIAN} "Vuoi un collegamento a RomRedux sul desktop?"
LangString DeskAsk ${LANG_SPANISH} "¿Quieres un acceso directo a RomRedux en el escritorio?"
LangString DeskAsk ${LANG_POLISH} "Czy utworzyć skrót RomRedux na pulpicie?"
LangString DeskAsk ${LANG_PORTUGUESE} "Quer um atalho do RomRedux no ambiente de trabalho?"

LangString DeskYes ${LANG_ENGLISH} "Yes, put a shortcut on the desktop"
LangString DeskYes ${LANG_TURKISH} "Evet, masaüstüne kısayol koy"
LangString DeskYes ${LANG_GERMAN} "Ja, eine Verknüpfung auf dem Desktop anlegen"
LangString DeskYes ${LANG_FRENCH} "Oui, créer un raccourci sur le bureau"
LangString DeskYes ${LANG_ITALIAN} "Sì, crea un collegamento sul desktop"
LangString DeskYes ${LANG_SPANISH} "Sí, crear un acceso directo en el escritorio"
LangString DeskYes ${LANG_POLISH} "Tak, utwórz skrót na pulpicie"
LangString DeskYes ${LANG_PORTUGUESE} "Sim, criar um atalho no ambiente de trabalho"

LangString DeskNo ${LANG_ENGLISH} "No, the Start menu is enough"
LangString DeskNo ${LANG_TURKISH} "Hayır, Başlat menüsü yeter"
LangString DeskNo ${LANG_GERMAN} "Nein, das Startmenü genügt"
LangString DeskNo ${LANG_FRENCH} "Non, le menu Démarrer suffit"
LangString DeskNo ${LANG_ITALIAN} "No, basta il menu Start"
LangString DeskNo ${LANG_SPANISH} "No, basta con el menú Inicio"
LangString DeskNo ${LANG_POLISH} "Nie, wystarczy menu Start"
LangString DeskNo ${LANG_PORTUGUESE} "Não, o menu Iniciar chega"

LangString DeskNote ${LANG_ENGLISH} "RomRedux is added to the Start menu either way."
LangString DeskNote ${LANG_TURKISH} "RomRedux her durumda Başlat menüsüne eklenir."
LangString DeskNote ${LANG_GERMAN} "Ins Startmenü kommt RomRedux in jedem Fall."
LangString DeskNote ${LANG_FRENCH} "RomRedux est ajouté au menu Démarrer dans tous les cas."
LangString DeskNote ${LANG_ITALIAN} "RomRedux viene comunque aggiunto al menu Start."
LangString DeskNote ${LANG_SPANISH} "RomRedux se añade al menú Inicio en cualquier caso."
LangString DeskNote ${LANG_POLISH} "RomRedux i tak zostanie dodany do menu Start."
LangString DeskNote ${LANG_PORTUGUESE} "O RomRedux é adicionado ao menu Iniciar em qualquer caso."

LangString Open ${LANG_ENGLISH} "RomRedux is open. Close its window and quit its icon beside the clock, then choose Retry."
LangString Open ${LANG_TURKISH} "RomRedux açık. Penceresini kapat, saatin yanındaki simgesinden de çık, sonra Yeniden Dene'yi seç."
LangString Open ${LANG_GERMAN} "RomRedux ist geöffnet. Schließe das Fenster, beende auch das Symbol neben der Uhr und wähle dann Wiederholen."
LangString Open ${LANG_FRENCH} "RomRedux est ouvert. Fermez sa fenêtre, quittez aussi son icône près de l’horloge, puis choisissez Réessayer."
LangString Open ${LANG_ITALIAN} "RomRedux è aperto. Chiudi la finestra, esci anche dall’icona vicino all’orologio, poi scegli Riprova."
LangString Open ${LANG_SPANISH} "RomRedux está abierto. Cierra su ventana y sal también desde su icono junto al reloj; después elige Reintentar."
LangString Open ${LANG_POLISH} "RomRedux jest otwarty. Zamknij jego okno i zakończ działanie ikony obok zegara, a potem wybierz Ponów próbę."
LangString Open ${LANG_PORTUGUESE} "O RomRedux está aberto. Feche a janela, saia também pelo ícone junto ao relógio e escolha Repetir."

LangString NoWrite ${LANG_ENGLISH} "RomRedux cannot write to this folder. Please choose another one."
LangString NoWrite ${LANG_TURKISH} "RomRedux bu klasöre yazamıyor. Başka bir klasör seç."
LangString NoWrite ${LANG_GERMAN} "RomRedux kann in diesen Ordner nicht schreiben. Wähle einen anderen."
LangString NoWrite ${LANG_FRENCH} "RomRedux ne peut pas écrire dans ce dossier. Choisissez-en un autre."
LangString NoWrite ${LANG_ITALIAN} "RomRedux non può scrivere in questa cartella. Scegline un’altra."
LangString NoWrite ${LANG_SPANISH} "RomRedux no puede escribir en esta carpeta. Elige otra."
LangString NoWrite ${LANG_POLISH} "RomRedux nie może zapisywać w tym folderze. Wybierz inny."
LangString NoWrite ${LANG_PORTUGUESE} "O RomRedux não consegue escrever nesta pasta. Escolha outra."

LangString Newer ${LANG_ENGLISH} "A newer RomRedux ($1) is already in this folder. This setup would bring back ${VERSION}. Continue?"
LangString Newer ${LANG_TURKISH} "Bu klasörde daha yeni bir RomRedux ($1) var. Bu kurulum ${VERSION} sürümüne geri döndürür. Devam edilsin mi?"
LangString Newer ${LANG_GERMAN} "In diesem Ordner liegt bereits ein neueres RomRedux ($1). Dieses Setup würde ${VERSION} zurückbringen. Fortfahren?"
LangString Newer ${LANG_FRENCH} "Un RomRedux plus récent ($1) se trouve déjà dans ce dossier. Cette installation remettrait la version ${VERSION}. Continuer ?"
LangString Newer ${LANG_ITALIAN} "In questa cartella c’è già un RomRedux più recente ($1). Questa installazione riporterebbe la versione ${VERSION}. Continuare?"
LangString Newer ${LANG_SPANISH} "En esta carpeta ya hay un RomRedux más reciente ($1). Este instalador volvería a la versión ${VERSION}. ¿Continuar?"
LangString Newer ${LANG_POLISH} "W tym folderze jest już nowszy RomRedux ($1). Ten instalator przywróci wersję ${VERSION}. Kontynuować?"
LangString Newer ${LANG_PORTUGUESE} "Já existe um RomRedux mais recente ($1) nesta pasta. Esta instalação voltaria à versão ${VERSION}. Continuar?"

LangString System ${LANG_ENGLISH} "RomRedux needs 64-bit Windows 10 or 11."
LangString System ${LANG_TURKISH} "RomRedux için 64 bit Windows 10 ya da 11 gerekir."
LangString System ${LANG_GERMAN} "RomRedux benötigt Windows 10 oder 11 mit 64 Bit."
LangString System ${LANG_FRENCH} "RomRedux nécessite Windows 10 ou 11 en 64 bits."
LangString System ${LANG_ITALIAN} "RomRedux richiede Windows 10 o 11 a 64 bit."
LangString System ${LANG_SPANISH} "RomRedux necesita Windows 10 u 11 de 64 bits."
LangString System ${LANG_POLISH} "RomRedux wymaga 64-bitowego systemu Windows 10 lub 11."
LangString System ${LANG_PORTUGUESE} "O RomRedux precisa do Windows 10 ou 11 de 64 bits."

Var Desk      ; the answer about the desktop; empty until it was asked
Var DeskYes
Var DeskNo

Function .onInit
  ${IfNot} ${RunningX64}
  ${OrIfNot} ${AtLeastWin10}
    MessageBox MB_OK|MB_ICONSTOP "$(System)" /SD IDOK
    SetErrorLevel 2
    Quit
  ${EndIf}
FunctionEnd

; RomRedux keeps its lists beside the program, so it must be able to write there.
Function CheckFolder
  ClearErrors
  CreateDirectory "$INSTDIR"
  FileOpen $0 "$INSTDIR\romredux-write-test.tmp" w
  ${If} ${Errors}
    RMDir "$INSTDIR"
    MessageBox MB_OK|MB_ICONEXCLAMATION "$(NoWrite)"
    Abort
  ${EndIf}
  FileClose $0
  Delete "$INSTDIR\romredux-write-test.tmp"
  RMDir "$INSTDIR"      ; only when it is empty: nothing stays of a setup that is cancelled here
FunctionEnd

; Asked before anything is copied. A shortcut that is already there stays as it is, so there is nothing to ask.
Function AskDesktop
  ${If} ${FileExists} "$DESKTOP\RomRedux.lnk"
    StrCpy $Desk ""
    Abort
  ${EndIf}
  ${If} $Desk == ""
    StrCpy $Desk ${BST_CHECKED}
    ${If} ${FileExists} "$INSTDIR\RomRedux.exe"      ; an update, and the user keeps none
      StrCpy $Desk ${BST_UNCHECKED}
    ${EndIf}
  ${EndIf}
  !insertmacro MUI_HEADER_TEXT "$(DeskTitle)" ""
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    Abort
  ${EndIf}
  ${NSD_CreateLabel} 0 0 100% 20u "$(DeskAsk)"
  Pop $0
  ${NSD_CreateRadioButton} 8u 26u -8u 12u "$(DeskYes)"
  Pop $DeskYes
  ${NSD_AddStyle} $DeskYes ${WS_GROUP}
  ${NSD_CreateRadioButton} 8u 42u -8u 12u "$(DeskNo)"
  Pop $DeskNo
  ${NSD_CreateLabel} 0 66u 100% 20u "$(DeskNote)"
  Pop $0
  ${If} $Desk == ${BST_CHECKED}
    ${NSD_Check} $DeskYes
    ${NSD_SetFocus} $DeskYes
  ${Else}
    ${NSD_Check} $DeskNo
    ${NSD_SetFocus} $DeskNo
  ${EndIf}
  nsDialogs::Show
FunctionEnd

Function KeepDesktop
  ${NSD_GetState} $DeskYes $Desk
FunctionEnd

Section
  ${If} ${FileExists} "$INSTDIR\RomRedux.exe"
    ; The app updates itself, so an old setup file may meet a newer program.
    ${GetFileVersion} "$INSTDIR\RomRedux.exe" $1
    ${VersionCompare} "$1" "${VERSION}.0" $2
    ${If} $2 == 1
    ${AndIf} ${Cmd} `MessageBox MB_YESNO|MB_ICONQUESTION|MB_DEFBUTTON2 "$(Newer)" /SD IDNO IDNO`
      SetErrorLevel 2
      Quit
    ${EndIf}
    ; It may be at work on the user's files, so it is never ended from here.
    ${Do}
      ClearErrors
      FileOpen $0 "$INSTDIR\RomRedux.exe" a
      ${IfNot} ${Errors}
        FileClose $0
        ${Break}
      ${EndIf}
      ${If} ${Cmd} `MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "$(Open)" /SD IDCANCEL IDCANCEL`
        SetErrorLevel 2
        Quit
      ${EndIf}
    ${Loop}
  ${EndIf}

  ; The old program stays whole until the new one is completely there.
  SetOutPath "$INSTDIR"
  File "/oname=RomRedux.exe.setup" "${EXE}"
  ClearErrors
  Delete "$INSTDIR\RomRedux.exe"
  Rename "$INSTDIR\RomRedux.exe.setup" "$INSTDIR\RomRedux.exe"
  ${If} ${Errors}
    Delete "$INSTDIR\RomRedux.exe.setup"
    MessageBox MB_OK|MB_ICONSTOP "$(NoWrite)" /SD IDOK
    SetErrorLevel 2
    Quit
  ${EndIf}
  File "/oname=Uninstall RomRedux.cmd" "${REMOVER}"
  CreateShortcut "$SMPROGRAMS\RomRedux.lnk" "$INSTDIR\RomRedux.exe"
  ${If} $Desk == ${BST_CHECKED}
    CreateShortcut "$DESKTOP\RomRedux.lnk" "$INSTDIR\RomRedux.exe"
  ${EndIf}

  WriteRegStr HKCU "${KEY}" DisplayName "RomRedux"
  WriteRegStr HKCU "${KEY}" DisplayVersion "${VERSION}"
  WriteRegStr HKCU "${KEY}" Publisher "hero-999-dev"
  WriteRegStr HKCU "${KEY}" DisplayIcon "$INSTDIR\RomRedux.exe"
  WriteRegStr HKCU "${KEY}" InstallLocation "$INSTDIR"
  WriteRegStr HKCU "${KEY}" URLInfoAbout "https://github.com/hero-999-dev/RomRedux"
  WriteRegStr HKCU "${KEY}" UninstallString '"$INSTDIR\RomRedux.exe" --uninstall'
  WriteRegDWORD HKCU "${KEY}" EstimatedSize ${SIZE}
  WriteRegDWORD HKCU "${KEY}" NoModify 1
  WriteRegDWORD HKCU "${KEY}" NoRepair 1
SectionEnd
