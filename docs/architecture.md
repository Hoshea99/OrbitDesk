# OrbitDesk Desktop 3.0.1

Windows x64 desktop toolbox. See `使用说明.md` for user instructions.

When upgrading, open Settings in the running instance and choose `退出 OrbitDesk` before starting `OrbitDesktop.exe`. Versions 2.x and 3.0 share a single-instance key and workspace at `%LOCALAPPDATA%\OrbitDesk\Desktop`.

## Opening the manager and quitting

Right-click the title of any desktop group or widget, or click its ellipsis, and choose `退出 OrbitDesk` to quit. The same action is available at the top of Settings. Quitting removes the widgets and group frames, restores the original desktop icons and preserves data and layout. If login startup is enabled, the app starts again at the next Windows sign-in.

Choose `打开组件管理器` from a group title menu or relaunch the executable to open the manager. The tray icon has a mint orbit and white dot on a dark background. Left-click it to open the manager or right-click it to quit. By default, the manager’s close button hides the window and keeps OrbitDesk running. Disable `关闭窗口时保留在系统托盘` in Settings to quit when closing the manager.

## Offline build

Use Windows 11 with the built-in .NET Framework 4.8 compiler and the WebView2 runtime. Extract the entire source archive into a writable directory. Run the following from that directory in PowerShell.

```powershell
.\build.ps1
```

The default output is `artifacts\bin\OrbitDesktop.exe`. It starts with its desktop widgets visible and the manager in the tray. Use `--manage` for the visible manager on the first launch. The script invokes `Framework64\v4.0.30319\csc.exe` in C# 5 mode. It embeds the user interface, local assets, WebView2 SDK libraries and licenses. The operating system provides the WebView2 browser runtime. Use `scripts\make-icon.ps1` only when regenerating the included icon.

## Source layout

Paths below refer to the repository root. Native code lives under src/App, src/Groups, src/Tools, src/Wallpaper and src/Widgets. The build resolves embedded UI assets by file name, so resource names must be unique.

- `Host.cs` contains the WinForms shell, WebView2 local resource handler and message bridge, tray, data persistence, settings, and single-instance activation.
- `DesktopPanels.cs` owns the desktop windows, persistence of their geometry and visibility, Z order, and input bridge. A fresh workspace without a group configuration starts with visible `.lnk` files from the user and public desktops in the default group.
- `PlannerWidgets.cs` and `WallpaperWidget.cs` contain native WinForms controls. The desktop and manager use the same workspace and Windows wallpaper service.
- `Wallpapers.cs` handles image decoding, import, thumbnails, desktop snapshots and IDesktopWallpaper.
- `Fences.cs` handles the group windows, icon lookup, drag and drop, unique path membership, layout persistence and the set of visible groups.
- `Recycle.cs` implements a single-item, native menu action with explicit confirmation. It verifies group membership and file identity and calls the Windows Shell ITransferSource.RecycleItem with the system Recycle Bin. There is no fallback to permanent deletion. Stale document scans are discarded across the confirmation dialog.
- `DocumentCollector.cs` identifies eligible documents on the user and public desktops for automatic grouping.
- `DesktopView.cs` queries Windows Explorer's desktop shell view. It enumerates items through `IFolderView` and resolves filesystem paths from their item IDs.
- `DesktopIconFilter.cs` matches paths in visible groups to Explorer desktop items and clips their rectangles from the desktop list window region.
- `SelectionTint.cs` listens for mouse capture on the desktop list thread. During a translucent drag selection, it completes the missing fill and outline using two non-activating, click-through surfaces clipped to the holes in the list region. The surfaces disappear on mouse release, capture loss or mask removal.
- `src/ui` contains the front end. The bundled Lucide UMD distribution is 0.544.0.
- `vendor` contains Lucide and the Microsoft.Web.WebView2 NuGet 1.0.3537.50 net462 binaries and x64 loader, with third-party notices. See the Settings page for bundled notices.

## Desktop utilities

- Kit.cs owns temporary desktop visibility, keyboard shortcuts and double-click detection. The message-only window is independent of the manager's taskbar handle. Only a verified icon-free desktop hit can trigger the gesture. The owned icon region restores on exit.
- QuickPanel.cs handles the launcher and file shelf. The launcher invokes a fixed set of commands or opens files selected by the user. Shelf entries are references. Pasted bitmaps go into the local 中转图片 folder.
- Workspace.cs captures relative rectangles for explicitly selected windows. It stores a digest of each title for matching. Existing remote clients are managed locally. Sessions are never started by layout restore.
- MonitorWidget.cs samples Windows counters in a background task while visible. CalendarWidget.cs shares the planner's task store. WallSchedule.cs handles interval and daily schedules and independent wallpaper pairs.
- ClipHistory.cs and ClipWindow.cs provide opt-in clipboard history. Unpinned content is transient. Persistent pins use the signed-in user's Windows DPAPI scope. ShotOverlay.cs and ShotTools.cs implement selection, markup, local OCR and floating image windows.
- FencePlus.cs provides grouping rules, tabs, folder references, appearance controls, hover and layout snapshots. Membership and geometry have separate lifecycles.
- KitTests.cs extends the QA build with utility, focus, launcher and window layout checks. Test builds do not reserve the global shortcuts. Use a fresh isolated output folder for each test run.

## Automatic document collection

Right-click a group title and choose `自动收集桌面文档`, or enable the option when creating or editing a group in the manager. Collection is off by default. Only one group can collect at a time. Switching groups or choosing `停止自动收集文档` keeps existing memberships intact.

The app checks the top level of the user and public desktops at startup and every few seconds while running. It skips directories, hidden, system and temporary files, and items already in a group. Returning a document to the desktop excludes its path from collection. Drag it back into the group to include it again.

## Desktop icon visibility

Each path can belong to one group. Adding it to another group transfers membership. When the group is visible, the filter hides just the matching desktop shortcut, file or folder in Explorer's desktop view. Unrelated icons, including the Recycle Bin, remain visible. Paths outside the user and public desktop folders are references only. Grouping preserves the original files, attributes, shortcut targets and icon positions.

Dragging a grouped icon onto blank desktop space removes it from the group and restores its Explorer icon at its existing position. The drop point does not reposition the icon. The context menu command `还原到桌面` and removing a desktop item through the manager have the same effect. Hiding or dissolving a group restores its desktop icons. A normal application exit restores all filtered icons. Closing the manager normally keeps OrbitDesk running in the tray.

**Check selections before bulk operations.** The filter affects only the visible region of Explorer's desktop list. Explorer still holds all the items, so Ctrl+A on the desktop can include filtered icons. Hide the groups and verify the selected items before deleting, cutting or moving files in bulk.

## Automated checks

Run `.\scripts\test.ps1` from the repository root in an interactive Windows desktop session. Use `-Suite Integration` for the WebView2 and native widget checks or `-Suite Components` for file groups, clipboard and screenshots. The release compiler excludes the entire tests directory. Test builds place the isolated workspace in `qa-desktop` next to the test binary. The script creates a fresh run folder under `artifacts/tests`. Its logs and control renders stay out of Git.

`tests/Integration/MaskTests.cs` simulates screen changes on a hidden window. It never changes the physical monitor arrangement. The live Explorer layout still merits a manual check when changing desktop integration.

## Artwork

The built-in imagegen tool generated `assets/aurora.png` for this app. OrbitDesk includes it in the executable and extracts it as `Builtin\极光海岸.png` inside the data folder. The ten 32∶9 JPG files in `assets/Wallpack` are embedded at build time. At launch OrbitDesk installs them under `Builtin\Dual4K` in the library. The manager and the wallpaper widget both default to Span for these panoramas. The preview guide is an overlay only. See [双屏壁纸-创作提示词.md](双屏壁纸-创作提示词.md) for source dimensions, processing and prompts. The isolated test checks all ten images, five style filters, preview mode and the divider control.

Additional wallpaper images are read from Windows on the target machine.

### Final image prompt

Use case: stylized-concept
Asset type: a beautiful high fidelity full bleed 16:9 4K desktop wallpaper, will also be cropped to a wide horizontal strip in the middle.
Primary request: "Aurora Coast", a cinematic quiet panoramic at blue hour of a distant luminous white lighthouse with a glowing amber light and a tiny keeper's house on a dark rocky promontory surrounded by a calm midnight blue ocean. The coastal headland ENTERS FROM THE RIGHT and the lighthouse is at x=72%, y=45%, a strong clean recognizable focal silhouette. Behind, layer upon layer of majestic jagged alpine islands fading into dusk haze across the water. Delicate mint-green aurora borealis arcs diagonally across a rich navy and deep turquoise starry sky. A fine golden peach glow along the far horizon. Sparse dark evergreen pines near the right cliff. Silvery rippled highlights on the still water with thin ivory breakers. The entire left third is much darker quiet open water and shadowy misty ridges.
Style: high-end digital landscape illustration, finely crafted painterly environment art, slightly stylized angular shapes, graphic clarity, atmospheric perspective, refined grain, mysterious and tranquil. Deep ink and petrol shadows, gorgeous cool teal light, subtle warm amber contrast. Make this gorgeous even when viewed as a thin horizontal website banner with just the central 42 percent of the vertical frame. Sky and sea horizon at 56% of the frame height. Seamless edge to edge artwork, no border. No text, UI, words, logo, people or watermark.
