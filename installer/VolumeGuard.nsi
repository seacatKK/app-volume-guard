Unicode true

!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"

!ifndef APP_VERSION
  !define APP_VERSION "1.6.1"
!endif

!define APP_NAME "音量平衡"
!define APP_NAME_EN "VolumeGuard"
!define APP_PUBLISHER "VolumeGuard"
!define APP_EXE "VolumeGuard.exe"
!define UNINST_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\VolumeGuard"

Name "${APP_NAME} ${APP_VERSION}"
OutFile "Output\VolumeGuardSetup-${APP_VERSION}.exe"
InstallDir "$LOCALAPPDATA\Programs\VolumeGuard"
InstallDirRegKey HKCU "Software\VolumeGuard" "InstallDir"
RequestExecutionLevel user
SetCompressor /SOLID lzma
SetCompressorDictSize 64
BrandingText "${APP_NAME_EN}"
ShowInstDetails show
ShowUninstDetails show

VIProductVersion "${APP_VERSION}.0"
VIAddVersionKey /LANG=2052 "ProductName" "${APP_NAME}"
VIAddVersionKey /LANG=2052 "FileDescription" "${APP_NAME} 安装程序"
VIAddVersionKey /LANG=2052 "FileVersion" "${APP_VERSION}"
VIAddVersionKey /LANG=2052 "ProductVersion" "${APP_VERSION}"
VIAddVersionKey /LANG=2052 "CompanyName" "${APP_PUBLISHER}"
VIAddVersionKey /LANG=2052 "LegalCopyright" "Copyright (c) 2026 ${APP_PUBLISHER}"

Icon "..\src\VolumeGuard.App\Assets\VolumeGuard.ico"
UninstallIcon "..\src\VolumeGuard.App\Assets\VolumeGuard.ico"

!define MUI_ABORTWARNING
!define MUI_ICON "..\src\VolumeGuard.App\Assets\VolumeGuard.ico"
!define MUI_UNICON "..\src\VolumeGuard.App\Assets\VolumeGuard.ico"
!define MUI_WELCOMEPAGE_TITLE "安装 ${APP_NAME}"
!define MUI_WELCOMEPAGE_TEXT "这个向导将安装 ${APP_NAME} ${APP_VERSION}。$\r$\n$\r$\n它会按应用自动平衡系统音量，安装到当前用户目录，不需要管理员权限。$\r$\n$\r$\n点击“下一步”继续。"
!define MUI_FINISHPAGE_RUN "$INSTDIR\${APP_EXE}"
!define MUI_FINISHPAGE_RUN_TEXT "立即启动 ${APP_NAME}"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "SimpChinese"

Function .onInit
  SetShellVarContext current
  Call CheckDotNet8
FunctionEnd

Function un.onInit
  SetShellVarContext current
FunctionEnd

Function CheckDotNet8
  ; .NET 8 Desktop Runtime 的安装信息在 32 位注册表视图里
  SetRegView 32
  StrCpy $0 0
  ${Do}
    EnumRegValue $1 HKLM "SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App" $0
    ${If} $1 == ""
      ${ExitDo}
    ${EndIf}
    StrCpy $2 $1 2
    ${If} $2 == "8."
      Return
    ${EndIf}
    IntOp $0 $0 + 1
  ${Loop}

  MessageBox MB_ICONEXCLAMATION|MB_OK "未检测到 .NET 8 Desktop Runtime。$\r$\n$\r$\n程序依赖它运行；安装完成后如果无法启动，请先安装 .NET 8 Desktop Runtime（x64）。$\r$\n下载地址：https://dotnet.microsoft.com/download/dotnet/8.0"
FunctionEnd

Section "主程序（必需）" SecMain
  SectionIn RO
  ; 真正开始写文件前再结束正在运行的实例，取消向导不会误关程序
  ExecWait '"$SYSDIR\taskkill.exe" /IM ${APP_EXE} /F' $0
  SetOutPath "$INSTDIR"

  ; 不把用户运行产生的设置/日志打进安装包
  File /r /x "VolumeGuardData" /x "*.pdb" "..\dist\*.*"

  WriteUninstaller "$INSTDIR\Uninstall.exe"

  CreateDirectory "$SMPROGRAMS\${APP_NAME}"
  CreateShortCut "$SMPROGRAMS\${APP_NAME}\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}"
  CreateShortCut "$SMPROGRAMS\${APP_NAME}\卸载 ${APP_NAME}.lnk" "$INSTDIR\Uninstall.exe"

  WriteRegStr HKCU "Software\VolumeGuard" "InstallDir" "$INSTDIR"

  WriteRegStr HKCU "${UNINST_KEY}" "DisplayName" "${APP_NAME} (${APP_NAME_EN})"
  WriteRegStr HKCU "${UNINST_KEY}" "DisplayVersion" "${APP_VERSION}"
  WriteRegStr HKCU "${UNINST_KEY}" "Publisher" "${APP_PUBLISHER}"
  WriteRegStr HKCU "${UNINST_KEY}" "DisplayIcon" "$INSTDIR\${APP_EXE},0"
  WriteRegStr HKCU "${UNINST_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINST_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${UNINST_KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${UNINST_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINST_KEY}" "NoRepair" 1

  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  WriteRegDWORD HKCU "${UNINST_KEY}" "EstimatedSize" "$0"
SectionEnd

Section "桌面快捷方式" SecDesktop
  CreateShortCut "$DESKTOP\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}"
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecMain} "音量平衡主程序、运行库和说明文件。"
  !insertmacro MUI_DESCRIPTION_TEXT ${SecDesktop} "在桌面上创建“${APP_NAME}”快捷方式。"
!insertmacro MUI_FUNCTION_DESCRIPTION_END

Section "Uninstall"
  SetShellVarContext current
  ExecWait '"$SYSDIR\taskkill.exe" /IM ${APP_EXE} /F' $0

  Delete "$DESKTOP\${APP_NAME}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\${APP_NAME}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\卸载 ${APP_NAME}.lnk"
  RMDir "$SMPROGRAMS\${APP_NAME}"

  ; 程序自己的“开机自启”写在 HKCU Run
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "VolumeGuard"
  DeleteRegKey HKCU "${UNINST_KEY}"
  DeleteRegKey HKCU "Software\VolumeGuard"

  ; 默认保留设置和日志；用户明确选择时才删
  IfSilent keep
  MessageBox MB_YESNO|MB_ICONQUESTION "是否同时删除设置和日志（VolumeGuardData）？$\r$\n$\r$\n选择“否”会保留它们，方便以后重新安装。" IDYES deldata IDNO keep

  deldata:
    RMDir /r "$INSTDIR\VolumeGuardData"

  keep:
  ; 只在确认是本程序目录时清理顶层文件，避免用户把程序装进一个还有别的文件的目录
  IfFileExists "$INSTDIR\${APP_EXE}" 0 +2
    Delete "$INSTDIR\*.*"
  RMDir "$INSTDIR"
SectionEnd
