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
!define RUN_KEY "Software\Microsoft\Windows\CurrentVersion\Run"
!define SHORTCUT "$SMPROGRAMS\${TITLE}.lnk"
!define IMPORT_SHORTCUT "$SMPROGRAMS\${TITLE} - 第三方导入.lnk"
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
!define MUI_WELCOMEPAGE_TEXT "将为当前用户安装 Windows x64 版 FurinaChronicle 和公开证书。$\r$\n$\r$\n每个版本使用独立的程序目录。安装和卸载均保留你的游戏档案与备份。$\r$\n$\r$\n若尚未安装 Dakang233 Root CA，安装程序会在复制文件前征求你的同意。拒绝安装证书将退出安装。"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\${APP}"
!define MUI_FINISHPAGE_RUN_NOTCHECKED
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"

Function .onInit
  ${IfNot} ${RunningX64}
  ${OrIfNot} ${AtLeastBuild} 17763
    MessageBox MB_ICONSTOP "需要支持 x64 应用的 Windows 10 1809 或更新版本。" /SD IDOK
    Abort
  ${EndIf}
  SetRegView 64
  SetShellVarContext current
  ReadRegStr $0 HKCU "${UNINSTALL_KEY}" "InstallLocation"
  StrCmp $0 "" +3
    MessageBox MB_ICONSTOP "此版本已安装。请先卸载同一版本，或安装其他版本。" /SD IDOK
    Abort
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
  MessageBox MB_YESNO|MB_ICONEXCLAMATION|MB_DEFBUTTON2 "安装需要信任 Dakang233 Root CA。该证书将添加到当前用户的受信任根证书库，仅用于代码签名。其他由此 CA 签发的代码签名也会受到信任，卸载应用后仍保留此设置。$\r$\n$\r$\n请通过独立渠道核对根证书 SHA-256 指纹。$\r$\n${ROOT_SHA256}$\r$\n$\r$\n是否同意安装此根证书并继续？选择“否”将退出安装。" /SD IDNO IDYES consent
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
    MessageBox MB_ICONSTOP "无法确认 Dakang233 Root CA 或安装程序签名。请检查证书指纹、系统时间与 Windows 信任策略。安装已停止。" /SD IDOK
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
    MessageBox MB_ICONSTOP "请选择空目录，避免覆盖已有文件。" /SD IDOK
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
SectionEnd

; Opening an executable for writing fails while its image is mapped. Do not truncate it.
!macro CheckHostAvailable Host
  ${If} ${FileExists} "$INSTDIR\${Host}"
    System::Call 'kernel32::CreateFileW(w "$INSTDIR\${Host}", i 0x40000000, i 7, p 0, i 3, i 0, p 0) p.r2'
    ${If} $2 == -1
      MessageBox MB_ICONSTOP "请退出 FurinaChronicle 和第三方导入程序后重试。" /SD IDOK
      Abort
    ${EndIf}
    System::Call 'kernel32::CloseHandle(p r2)'
  ${EndIf}
!macroend

Section "Uninstall"
  SetRegView 64
  SetShellVarContext current
  ReadRegStr $0 HKCU "${UNINSTALL_KEY}" "InstallLocation"
  StrCmp $0 "$INSTDIR" +2
    Abort
  !insertmacro CheckHostAvailable "${APP}"
  !insertmacro CheckHostAvailable "FurinaChronicle.Importer.exe"
  Delete "$INSTDIR\${APP}"
  IfFileExists "$INSTDIR\${APP}" 0 +3
    MessageBox MB_ICONSTOP "请退出 FurinaChronicle 后重试。" /SD IDOK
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
