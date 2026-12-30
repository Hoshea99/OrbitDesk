# OrbitDesk

Windows x64 桌面工具箱。图标分组、日历、待办、便签、系统监控和壁纸预览常驻桌面。管理器提供剪贴板、截图贴图、快速启动、文件中转和多屏布局管理。

[使用说明](docs/使用说明.md) · [模块与运行机制](docs/architecture.md) · [壁纸创作记录](docs/双屏壁纸-创作提示词.md)

## 下载安装

**[下载 Windows x64 安装包](https://github.com/Hoshea99/OrbitDesk/releases/download/v3.0.2/OrbitDesk-3.0.2-win-x64-Setup.exe)** · [免安装 ZIP](https://github.com/Hoshea99/OrbitDesk/releases/download/v3.0.2/OrbitDesk-3.0.2-win-x64.zip) · [最新版本与 SHA-256 校验文件](https://github.com/Hoshea99/OrbitDesk/releases/latest)

适用于 Windows 10 / 11 x64，需 .NET Framework 4.8 和 Microsoft Edge WebView2 Runtime。安装包尚未进行代码签名，Windows 可能提示发布者未知。

1. 双击安装包，完成后从开始菜单打开 OrbitDesk。使用免安装版时请先解压，双击 `OrbitDesktop.exe`，再点托盘图标打开管理器。
2. 首次启动会收纳桌面快捷方式。隐藏分组或退出程序即可恢复原图标。**桌面按 Ctrl + A 可能同时选中组内文件，批量删除或移动前请检查选中范围。**
3. 更新或卸载前，右键托盘图标选择「退出 OrbitDesk」。两个版本共用本机数据，卸载保留分组、壁纸和工作记录。

## 从源码构建

在已安装 .NET Framework 4.8 和 Microsoft Edge WebView2 Runtime 的 Windows x64 电脑上，打开仓库根目录。推荐使用 PowerShell 7。项目随仓库提供 WebView2 开发依赖与许可，不需要联网安装 NuGet 或 npm 包。

```powershell
.\build.ps1
```

默认输出为 `artifacts\bin\OrbitDesktop.exe`。构建只生成新文件，不会切换当前运行版本，也不会修改登录启动设置。用 `-OutFile` 可以指定输出路径。

正常版本使用同一个工作区和单实例锁。运行中的版本会接管第二次启动请求。要验证新功能，请先用隔离测试。若需实际切换版本，先从托盘退出旧版，再运行新程序。更换常用 EXE 路径后，在「设置」重新启用登录启动。

## 测试

```powershell
.\scripts\test.ps1
.\scripts\test.ps1 -Suite Integration
.\scripts\test.ps1 -Suite Components
```

第一条命令运行全部测试，后两条可单独运行。每次新建 `artifacts\tests\<时间与编号>`。集成测试使用单独的工作区，临时显示测试组件，完成后自动退出。测试需要交互式 Windows 桌面。组件测试使用模拟的文件、剪贴板内容及截图，识字测试依赖本机 Windows OCR。检测到 Node.js 时会附加 JavaScript 语法检查。

| 目录 | 内容 |
| --- | --- |
| `src/App` | Windows 主程序、消息桥、托盘、快捷键、组件布局 |
| `src/Groups` | Explorer 图标显示、分组、映射、收集规则与回收站 |
| `src/Widgets` | 桌面日历、监控、待办、便签和壁纸组件 |
| `src/Tools` | 剪贴板、截图、启动器、中转站、应用窗口布局 |
| `src/Wallpaper` | 图库、壁纸设置、自动轮换 |
| `src/ui` | WebView2 本地页面、JavaScript 和 CSS |
| `assets` | 应用图标、极光海岸、双屏全景壁纸 |
| `vendor` | WebView2 DLL、Lucide 与许可文件 |
| `tests` | 集成测试与独立组件测试 |
| `scripts` | 测试、打包与图标生成脚本 |
| `artifacts` | 本地生成的程序、日志、测试数据与发布包，Git 忽略此目录 |

## 版本管理和打包

主分支为 `main`。标签 `v3.0.1` 是整理前的发布源码快照，原构建脚本在 `src/build.ps1`。此后的开发请从 `main` 开新分支。在工作区干净且变更已提交后，从仓库根目录运行以下命令。

```powershell
git status --short --branch
.\scripts\package.ps1
```

打包脚本从当前提交导出源码，在新目录重新构建，写入 `artifacts\releases`。每次输出源码 ZIP、Windows x64 程序 ZIP 和 SHA-256 校验文件。程序包包含使用说明、提交编号和依赖许可。脚本不推送仓库、不发布版本、不更新正在运行的应用。

需要生成安装包时，使用 [NSIS](https://nsis.sourceforge.io/Download) 3.13 的 Unicode 编译器。将 `makensis.exe` 加入 PATH 或传入它的完整路径。

```powershell
.\scripts\package.ps1 -MakeNSIS makensis.exe
```

发布时上传同一目录的 `*-Setup.exe`、`*-win-x64.zip` 和 `SHA256SUMS`。此模式下校验文件只列出这两个二进制包，源码归档由 GitHub 根据标签生成。

## 数据边界

常规版本的工作记录和分组保存在 `%LOCALAPPDATA%\OrbitDesk\Desktop`，壁纸及历史在上一级。备份或迁移用户数据时请单独处理。不要提交用户配置、剪贴板记录、截图、WebView 缓存或本机诊断输出。
