Unicode true
ManifestSupportedOS all
RequestExecutionLevel user
SetCompressor /SOLID lzma
SetCompressorDictSize 32
Name "OrbitDesk"
OutFile "${OUTPUT}"
InstallDir "$LOCALAPPDATA\Programs\OrbitDesk"
BrandingText "OrbitDesk  ${VERSION}   /   Windows x64"
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "OrbitDesk"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "FileVersion" "${VERSION}.0"
VIAddVersionKey "FileDescription" "OrbitDesk 桌面工具箱安装程序"
VIAddVersionKey "LegalCopyright" "OrbitDesk contributors"

!include "MUI2.nsh"
!include "x64.nsh"
!include "WinVer.nsh"
!define ARP "Software\Microsoft\Windows\CurrentVersion\Uninstall\OrbitDesk"
!define AUTORUN "Software\Microsoft\Windows\CurrentVersion\Run"
!define WEBVIEW "SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"
!define HOME "https://github.com/Hoshea99/OrbitDesk"
!define MUI_ICON "..\assets\orbit.ico"
!define MUI_UNICON "..\assets\orbit.ico"
!define MUI_WELCOMEFINISHPAGE_BITMAP "${BANNER}"
!define MUI_WELCOMEPAGE_TITLE "安装 OrbitDesk ${VERSION}"
!define MUI_WELCOMEPAGE_TEXT "在桌面上管理快捷方式、待办、便签和双屏壁纸。$\r$\n$\r$\n程序仅安装到当前账户，可从开始菜单打开。升级前，请右键托盘图标，选择「退出 OrbitDesk」。$\r$\n$\r$\n初次启动会把桌面快捷方式收进「常用应用」。原文件留在原处，退出后图标恢复显示。"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TITLE "OrbitDesk 已安装"
!define MUI_FINISHPAGE_TEXT "从开始菜单或托盘图标打开管理器。在「设置」中可开启登录启动。$\r$\n$\r$\n关闭窗口默认保留桌面组件。若要完全退出，请右键托盘图标，选择「退出 OrbitDesk」。"
!define MUI_FINISHPAGE_RUN "$INSTDIR\OrbitDesktop.exe"
!define MUI_FINISHPAGE_RUN_PARAMETERS "--manage"
!define MUI_FINISHPAGE_RUN_TEXT "打开 OrbitDesk 组件管理器"
!insertmacro MUI_PAGE_FINISH
!define MUI_UNCONFIRMPAGE_TEXT_TOP "将移除 OrbitDesk 程序和开始菜单快捷方式。工作记录、分组、壁纸和个人文件将保留。"
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"

; Only change files owned by this installation. A running ZIP copy may use the same workspace.
!macro CheckExecutable
    checkApp:
    IfFileExists "$INSTDIR\OrbitDesktop.exe" 0 ready
    System::Call 'kernel32::CreateFileW(w "$INSTDIR\OrbitDesktop.exe", i 0x40000000, i 0, p 0, i 3, i 0, p 0)p.r0'
    ${If} $0 == -1
        MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "程序文件被占用或无法写入。请右键托盘图标选择「退出 OrbitDesk」，稍候再重试。" /SD IDCANCEL IDRETRY checkApp
        SetErrorLevel 2
        Abort
    ${EndIf}
    System::Call 'kernel32::CloseHandle(p r0)'
    ready:
!macroend

!macro MissingRuntime name url
    MessageBox MB_YESNO|MB_ICONEXCLAMATION "需要 ${name}。打开微软官方下载页吗？安装完成后，请重新运行本安装程序。" /SD IDNO IDNO +2
    ExecShell "open" "${url}"
    SetErrorLevel 3
    Abort
!macroend

Function .onInit
    ${IfNot} ${IsNativeAMD64}
    ${OrIfNot} ${AtLeastBuild} 14393
        MessageBox MB_OK|MB_ICONSTOP "需要 Windows 10（1607 或更高版本）或 Windows 11 的 x64 系统。" /SD IDOK
        SetErrorLevel 3
        Abort
    ${EndIf}
    SetRegView 64
    ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
    ${If} $0 < 528040
        !insertmacro MissingRuntime ".NET Framework 4.8" "https://dotnet.microsoft.com/download/dotnet-framework/net48"
    ${EndIf}
    SetRegView 32
    ReadRegStr $0 HKLM "${WEBVIEW}" "pv"
    ${If} $0 == ""
    ${OrIf} $0 == "0.0.0.0"
        ReadRegStr $0 HKCU "${WEBVIEW}" "pv"
        ${If} $0 == ""
        ${OrIf} $0 == "0.0.0.0"
            !insertmacro MissingRuntime "Microsoft Edge WebView2 Runtime" "https://developer.microsoft.com/microsoft-edge/webview2/#download"
        ${EndIf}
    ${EndIf}
FunctionEnd

Section "OrbitDesk"
    SetShellVarContext current
    SetRegView 64
    ; Keep /D overrides out of other applications' folders. Refuse to adopt an unrelated copy.
    StrCpy $INSTDIR "$LOCALAPPDATA\Programs\OrbitDesk"
    ReadRegStr $1 HKCU "${ARP}" "InstallLocation"
    ${If} $1 != "$INSTDIR"
        IfFileExists "$INSTDIR\Uninstall.exe" conflict
        IfFileExists "$INSTDIR\OrbitDesktop.exe" conflict
        IfFileExists "$SMPROGRAMS\OrbitDesk.lnk" conflict
        Goto proceed
        conflict:
        MessageBox MB_OK|MB_ICONEXCLAMATION "当前账户已有同名程序或开始菜单快捷方式。请先检查并移走冲突的文件，然后重试。" /SD IDOK
        SetErrorLevel 2
        Abort
        proceed:
    ${EndIf}
    !insertmacro CheckExecutable
    SetOutPath "$INSTDIR"
    File "${DIST}\OrbitDesktop.exe"
    File "${DIST}\REVISION"
    File "${DIST}\使用说明.md"
    SetOutPath "$INSTDIR\notices"
    File "${DIST}\notices\*.txt"
    SetOutPath "$INSTDIR"
    ClearErrors
    WriteUninstaller "$INSTDIR\Uninstall.exe"
    CreateShortcut "$SMPROGRAMS\OrbitDesk.lnk" "$INSTDIR\OrbitDesktop.exe" "--manage"
    WriteRegStr HKCU "${ARP}" "DisplayName" "OrbitDesk"
    WriteRegStr HKCU "${ARP}" "DisplayVersion" "${VERSION}"
    WriteRegStr HKCU "${ARP}" "Publisher" "OrbitDesk"
    WriteRegStr HKCU "${ARP}" "URLInfoAbout" "${HOME}"
    WriteRegStr HKCU "${ARP}" "HelpLink" "${HOME}/issues"
    WriteRegStr HKCU "${ARP}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${ARP}" "DisplayIcon" "$INSTDIR\OrbitDesktop.exe,0"
    WriteRegStr HKCU "${ARP}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
    WriteRegStr HKCU "${ARP}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
    WriteRegDWORD HKCU "${ARP}" "EstimatedSize" ${SIZEKB}
    WriteRegDWORD HKCU "${ARP}" "NoModify" 1
    WriteRegDWORD HKCU "${ARP}" "NoRepair" 1
    IfErrors 0 done
    SetErrorLevel 4
    Abort "无法完成安装。请检查当前账户的写入权限后重试。"
    done:
SectionEnd

Section "Uninstall"
    SetShellVarContext current
    SetRegView 64
    ReadRegStr $1 HKCU "${ARP}" "InstallLocation"
    ${If} $1 != "$INSTDIR"
        SetErrorLevel 2
        Abort "安装位置已改变，请在 Windows 设置中检查应用。"
    ${EndIf}
    !insertmacro CheckExecutable
    ClearErrors
    Delete "$INSTDIR\OrbitDesktop.exe"
    IfErrors 0 removed
    SetErrorLevel 2
    Abort "请退出 OrbitDesk 后重试。"
    removed:
    ReadRegStr $0 HKCU "${AUTORUN}" "OrbitDesk"
    ${If} $0 == '"$INSTDIR\OrbitDesktop.exe" --tray'
        DeleteRegValue HKCU "${AUTORUN}" "OrbitDesk"
    ${EndIf}
    Delete "$SMPROGRAMS\OrbitDesk.lnk"
    Delete "$INSTDIR\notices\WebView2-LICENSE.txt"
    Delete "$INSTDIR\notices\WebView2-NOTICE.txt"
    Delete "$INSTDIR\notices\Lucide-LICENSE.txt"
    RMDir "$INSTDIR\notices"
    Delete "$INSTDIR\REVISION"
    Delete "$INSTDIR\使用说明.md"
    Delete "$INSTDIR\Uninstall.exe"
    RMDir "$INSTDIR"
    DeleteRegKey HKCU "${ARP}"
SectionEnd
