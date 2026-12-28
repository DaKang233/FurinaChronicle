; Copyright (c) 2026 DaKang233.
; SPDX-License-Identifier: MIT

Unicode true
RequestExecutionLevel user
ManifestDPIAware true
SetCompressor /SOLID lzma
SetCompressorDictSize 32
!include "MUI2.nsh"
!include "x64.nsh"
!include "WinVer.nsh"
!include "CodeSigningRoot.nsh"

!define APP "FurinaChronicle.Windows.exe"
!define TITLE "FurinaChronicle ${VERSION}"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\FurinaChronicle-${VERSION}-x64"
!define PREFERENCES_KEY "Software\FurinaChronicle"
!define APP_LANGUAGE_VALUE "AppLanguage"
!define RUN_KEY "Software\Microsoft\Windows\CurrentVersion\Run"
!define SHORTCUT "$SMPROGRAMS\${TITLE}.lnk"
!define IMPORT_SHORTCUT "$SMPROGRAMS\${TITLE} - $(ImportShortcutName).lnk"
Var InitialAppLanguage
Var AppLanguage
!define LANG_SYSTEM_CHOICE 32767
Name "${TITLE}"
OutFile "${OUTPUT}"
InstallDir "$LOCALAPPDATA\Programs\FurinaChronicle\${VERSION}"
VIProductVersion "${VERSION}"
VIAddVersionKey "ProductName" "FurinaChronicle"
VIAddVersionKey "CompanyName" "Dakang233"
VIAddVersionKey "FileDescription" "FurinaChronicle Setup"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "Copyright (c) 2026 DaKang233"
!uninstfinalize '"${SIGNER}" "%1"' = 0

!define MUI_ICON "${APP_ICON}"
!define MUI_UNICON "${APP_ICON}"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TEXT "$(WelcomeText)"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\${APP}"
!define MUI_FINISHPAGE_RUN_NOTCHECKED
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "SimpChinese"
!insertmacro MUI_RESERVEFILE_LANGDLL

LangString ImportShortcutName ${LANG_ENGLISH} "Third-Party Import"
LangString WelcomeText ${LANG_ENGLISH} "Setup installs FurinaChronicle for the current Windows user, along with its public certificates.$\r$\n$\r$\nEach version uses its own program folder. Installation and removal preserve your game archives and backups.$\r$\n$\r$\nIf Dakang233 Root CA is missing, Setup will ask for your consent before copying program files. Declining exits Setup."
LangString UnsupportedWindows ${LANG_ENGLISH} "FurinaChronicle requires Windows 10 version 1809 or later with x64 application support."
LangString AlreadyInstalled ${LANG_ENGLISH} "This version is already installed. Uninstall it first or install a different version."
LangString TrustPrompt ${LANG_ENGLISH} "Setup requires you to trust Dakang233 Root CA. It will add this certificate to the current user's Trusted Root Certification Authorities store and restrict its use to code signing. Windows will also trust other code signed by this CA. The trust setting remains after you uninstall FurinaChronicle.$\r$\n$\r$\nVerify the root certificate's SHA-256 fingerprint through an independent channel.$\r$\n${ROOT_SHA256}$\r$\n$\r$\nDo you agree to install the root certificate and continue? Choose No to exit Setup."
LangString TrustFailed ${LANG_ENGLISH} "Setup could not verify Dakang233 Root CA or the installer signature. Check the certificate fingerprint, the system clock, and the Windows trust policy."
LangString DestinationNotEmpty ${LANG_ENGLISH} "Choose an empty folder to avoid overwriting existing files."
LangString CloseHosts ${LANG_ENGLISH} "Close FurinaChronicle, Third-Party Import and Embedded Yae, then try again."
LangString CloseApp ${LANG_ENGLISH} "Close FurinaChronicle, then try again."
LangString LanguageWriteFailed ${LANG_ENGLISH} "Setup could not save the language preference. You can choose a language in FurinaChronicle Settings."

LangString ImportShortcutName ${LANG_SIMPCHINESE} "第三方导入"
LangString WelcomeText ${LANG_SIMPCHINESE} "将为当前用户安装 Windows x64 版 FurinaChronicle 和公开证书。$\r$\n$\r$\n每个版本使用独立的程序目录。安装和卸载均保留你的游戏档案与备份。$\r$\n$\r$\n若尚未安装 Dakang233 Root CA，安装程序会在复制文件前征求你的同意。拒绝安装证书将退出安装。"
LangString UnsupportedWindows ${LANG_SIMPCHINESE} "需要支持 x64 应用的 Windows 10 1809 或更新版本。"
LangString AlreadyInstalled ${LANG_SIMPCHINESE} "此版本已安装。请先卸载同一版本，或安装其他版本。"
LangString TrustPrompt ${LANG_SIMPCHINESE} "安装需要信任 Dakang233 Root CA。该证书将添加到当前用户的受信任根证书库，仅用于代码签名。其他由此 CA 签发的代码签名也会受到信任，卸载应用后仍保留此设置。$\r$\n$\r$\n请通过独立渠道核对根证书 SHA-256 指纹。$\r$\n${ROOT_SHA256}$\r$\n$\r$\n是否同意安装此根证书并继续？选择“否”将退出安装。"
LangString TrustFailed ${LANG_SIMPCHINESE} "无法确认 Dakang233 Root CA 或安装程序签名。请检查证书指纹、系统时间与 Windows 信任策略。安装已停止。"
LangString DestinationNotEmpty ${LANG_SIMPCHINESE} "请选择空目录，避免覆盖已有文件。"
LangString CloseHosts ${LANG_SIMPCHINESE} "请退出 FurinaChronicle、第三方导入程序和 Embedded Yae 后重试。"
LangString CloseApp ${LANG_SIMPCHINESE} "请退出 FurinaChronicle 后重试。"
LangString LanguageWriteFailed ${LANG_SIMPCHINESE} "安装程序无法保存语言偏好。可在 FurinaChronicle 的设置中选择语言。"

Function SetInstallerLanguage
  StrCpy $LANGUAGE ${LANG_ENGLISH}
  ${If} $AppLanguage == "zh-Hans"
    StrCpy $LANGUAGE ${LANG_SIMPCHINESE}
  ${ElseIf} $AppLanguage == "system"
    System::Call 'kernel32::GetUserDefaultUILanguage() i.r0'
    ; zh-Hans (neutral), zh-CN, zh-SG.
    ${If} $0 == 4
    ${OrIf} $0 == 2052
    ${OrIf} $0 == 4100
      StrCpy $LANGUAGE ${LANG_SIMPCHINESE}
    ${EndIf}
  ${EndIf}
FunctionEnd

Function .onInit
  StrCpy $AppLanguage "system"
  ${If} ${RunningX64}
    SetRegView 64
    ReadRegStr $0 HKCU "${PREFERENCES_KEY}" "${APP_LANGUAGE_VALUE}"
    ${If} $0 == "zh-Hans"
      StrCpy $AppLanguage "zh-Hans"
    ${ElseIf} $0 != ""
    ${AndIf} $0 != "system"
      StrCpy $AppLanguage "en"
    ${EndIf}
  ${EndIf}
  StrCpy $InitialAppLanguage $AppLanguage
  Call SetInstallerLanguage
  ${IfNot} ${RunningX64}
  ${OrIfNot} ${AtLeastBuild} 17763
    MessageBox MB_ICONSTOP "$(UnsupportedWindows)" /SD IDOK
    Abort
  ${EndIf}
  SetRegView 64
  SetShellVarContext current
  ReadRegStr $0 HKCU "${UNINSTALL_KEY}" "InstallLocation"
  StrCmp $0 "" +3
    MessageBox MB_ICONSTOP "$(AlreadyInstalled)" /SD IDOK
    Abort
  IfSilent done
  Call SelectAppLanguage
  done:
FunctionEnd

Function SelectAppLanguage
  ; LangDLL preselects the matching list item using $LANGUAGE.
  ${If} $AppLanguage == "system"
    StrCpy $LANGUAGE ${LANG_SYSTEM_CHOICE}
  ${EndIf}
  LangDLL::LangDialog "FurinaChronicle Setup / 安装" "Application language / 应用语言" A \
    "System default / 跟随系统" "${LANG_SYSTEM_CHOICE}" "English" "${LANG_ENGLISH}" "简体中文" "${LANG_SIMPCHINESE}" ""
  Pop $0
  ${If} $0 == "cancel"
    Abort
  ${ElseIf} $0 == "${LANG_ENGLISH}"
    StrCpy $AppLanguage "en"
  ${ElseIf} $0 == "${LANG_SIMPCHINESE}"
    StrCpy $AppLanguage "zh-Hans"
  ${Else}
    StrCpy $AppLanguage "system"
  ${EndIf}
  Call SetInstallerLanguage
FunctionEnd

Function WriteAppLanguage
  ; Keep the latest app preference unless the installer selection changed.
  ReadRegStr $0 HKCU "${PREFERENCES_KEY}" "${APP_LANGUAGE_VALUE}"
  ${If} $InitialAppLanguage == $AppLanguage
  ${AndIf} $0 != ""
    Return
  ${EndIf}
  ClearErrors
  WriteRegStr HKCU "${PREFERENCES_KEY}" "${APP_LANGUAGE_VALUE}" "$AppLanguage"
  ${If} ${Errors}
    MessageBox MB_ICONEXCLAMATION "$(LanguageWriteFailed)" /SD IDOK
  ${EndIf}
FunctionEnd

Function RequireSigningTrust
  InitPluginsDir
  File "/oname=$PLUGINSDIR\${ROOT_FILE}" "${PAYLOAD}\Certificates\${ROOT_FILE}"
  ; CERT_STORE_PROV_SYSTEM_W, CURRENT_USER | OPEN_EXISTING. The logical
  ; store also sees inherited machine roots. Inspect before asking for consent.
  System::Call 'crypt32::CertOpenStore(p 10, i 0, p 0, i 0x14000, w "ROOT") p.R0'
  StrCmp $R0 0 failed
  StrCpy $R1 "$PLUGINSDIR\${ROOT_FILE}"
  StrCpy $R3 ""
  Call CheckCodeSigningRoot
  StrCmp $R2 "present" verify
  StrCmp $R2 "missing" 0 closeFailed
  IfSilent declined
  MessageBox MB_YESNO|MB_ICONEXCLAMATION|MB_DEFBUTTON2 "$(TrustPrompt)" /SD IDNO IDYES consent
  declined:
    System::Call 'crypt32::CertCloseStore(p R0, i 0)'
    SetErrorLevel 1
    Quit
  consent:
    StrCpy $R3 "consent"
    Call CheckCodeSigningRoot
    StrCmp $R2 "added" verify
    StrCmp $R2 "present" verify
  closeFailed:
    System::Call 'crypt32::CertCloseStore(p R0, i 0)'
    Goto failed
  verify:
    System::Call 'crypt32::CertCloseStore(p R0, i 0)'
    ; WINTRUST_FILE_INFO and WINTRUST_DATA (32-bit). Verify the signed
    ; installer offline with the Windows Authenticode policy and no UI.
    System::Call '*(&w${NSIS_MAX_STRLEN} "$EXEPATH") p.r0'
    System::Call '*(i 16, p r0, p 0, p 0) p.r1'
    System::Call '*(i 52, p 0, p 0, i 2, i 0, i 1, p r1, i 0, p 0, p 0, i 0x1000, i 0, p 0) p.r2'
    System::Call 'wintrust::WinVerifyTrust(p -1, g "{00AAC56B-CD44-11D0-8CC2-00C04FC295EE}", p r2) i.r3'
    System::Free $2
    System::Free $1
    System::Free $0
    StrCmp $3 0 done
  failed:
    MessageBox MB_ICONSTOP "$(TrustFailed)" /SD IDOK
    SetErrorLevel 2
    Quit
  done:
FunctionEnd

Function CheckDestination
  FindFirst $0 $1 "$INSTDIR\*.*"
  loop:
    StrCmp $1 "" empty
    StrCmp $1 "." next
    StrCmp $1 ".." next
    FindClose $0
    MessageBox MB_ICONSTOP "$(DestinationNotEmpty)" /SD IDOK
    SetErrorLevel 3
    Quit
  next:
    FindNext $0 $1
    Goto loop
  empty:
    FindClose $0
    ClearErrors
FunctionEnd

Section "FurinaChronicle"
  Call CheckDestination
  Call RequireSigningTrust
  ClearErrors
  SetOutPath "$INSTDIR"
  SetOverwrite off
  File /r "${PAYLOAD}\*"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "${SHORTCUT}" "$INSTDIR\${APP}"
  CreateShortcut "${IMPORT_SHORTCUT}" "$INSTDIR\FurinaChronicle.Importer.exe"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayName" "${TITLE} (x64)"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "Publisher" "Dakang233"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\${APP}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoRepair" 1
  WriteRegStr HKCU "${UNINSTALL_KEY}" "InstallerLanguage" "$LANGUAGE"
  ${IfNot} ${Errors}
    Call WriteAppLanguage
  ${EndIf}
SectionEnd

; Opening an executable for writing fails while its image is mapped. Do not truncate it.
!macro CheckHostAvailable Host
  ${If} ${FileExists} "$INSTDIR\${Host}"
    System::Call 'kernel32::CreateFileW(w "$INSTDIR\${Host}", i 0x40000000, i 7, p 0, i 3, i 0, p 0) p.r2'
    ${If} $2 == -1
      MessageBox MB_ICONSTOP "$(CloseHosts)" /SD IDOK
      Abort
    ${EndIf}
    System::Call 'kernel32::CloseHandle(p r2)'
  ${EndIf}
!macroend

Function un.onInit
  SetRegView 64
  ReadRegStr $0 HKCU "${UNINSTALL_KEY}" "InstallerLanguage"
  StrCpy $LANGUAGE ${LANG_ENGLISH}
  ${If} $0 == "${LANG_SIMPCHINESE}"
    StrCpy $LANGUAGE ${LANG_SIMPCHINESE}
  ${EndIf}
FunctionEnd

Section "Uninstall"
  SetRegView 64
  SetShellVarContext current
  ReadRegStr $0 HKCU "${UNINSTALL_KEY}" "InstallLocation"
  StrCmp $0 "$INSTDIR" +2
    Abort
  !insertmacro CheckHostAvailable "${APP}"
  !insertmacro CheckHostAvailable "FurinaChronicle.Importer.exe"
  !insertmacro CheckHostAvailable "EmbeddedYae\FurinaChronicle.Yae.exe"
  Delete "$INSTDIR\${APP}"
  IfFileExists "$INSTDIR\${APP}" 0 +3
    MessageBox MB_ICONSTOP "$(CloseApp)" /SD IDOK
    Abort
  ; A newer installation or portable copy may now own this user's login entry.
  ReadRegStr $1 HKCU "${RUN_KEY}" "FurinaChronicle.Windows"
  StrCmp $1 '"$INSTDIR\${APP}"' 0 +2
    DeleteRegValue HKCU "${RUN_KEY}" "FurinaChronicle.Windows"
  ; Build-generated exact paths. Do not remove arbitrary files or user data.
  !include "${REMOVE_LIST}"
  Delete "${SHORTCUT}"
  Delete "${IMPORT_SHORTCUT}"
  DeleteRegKey HKCU "${UNINSTALL_KEY}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd
