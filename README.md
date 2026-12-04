# 桌面黑洞

始终置顶的 Windows 桌面叠加层：一个可以拖动的黑洞。附近的壁纸和文件图标会被引力透镜弯曲；文件拖进去或靠近后，可以吸入并送进回收站。打开黑洞进入「量子清理」：和助手对话、选磁盘、扫描、逐项勾选清单，用户确认后才送进回收站。

- 透明、置顶、可见吸积盘外点击穿透到桌面。
- 删除只走回收站。没有永久删除 API。未确认不会删。系统关键路径即使确认也拒绝。
- 引力透镜和螺旋吸入已经接入。美术按 `#00FF00` 绿幕抠像，缺图也能启动。有 `disk-loop.mp4` 时吸积盘逐帧循环播放。

本环境可以编译并跑核心测试。透明窗口本身要在 64 位 Windows 上启动。

## 环境

- Windows 10 或更高，64 位
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

```powershell
dotnet build DesktopBlackHole.sln -c Release
dotnet test DesktopBlackHole.sln -c Release --no-build
dotnet run --project src/DesktopBlackHole.App
```

`dotnet test` 只跑核心测试，不会代替上面的 `dotnet build`。窗口工程需要被显式编译。

Linux 或 macOS 可以编译（工程打开了 `EnableWindowsTargeting`）并运行核心测试，不能弹出窗口：

```bash
dotnet build DesktopBlackHole.sln -c Release
dotnet test DesktopBlackHole.sln -c Release --no-build
```

启动后，屏幕中央是黑洞（有素材时用事件视界和吸积盘，否则是黑圆加橙色吸积环）。它会在桌面上缓慢自行漂移，碰到工作区边缘再折返；按住盘子拖动、右键菜单打开或量子清理开着时会停住。点在发光的吸积盘上就可以拖动和右键。盘外的透明区域把点击还给桌面。双击圆，或右键「量子清理」打开面板。右键「退出」关闭程序。把文件拖到圆上会先询问，确认后才送入回收站。

量子清理是对话式面板：「量子」先说明规则，选盘后出现用户气泡，扫描期间显示「正在回复 / 正在理解你的意思...」，随后列出候选清单。系统盘不预选、不提供「全选」，需审阅项始终要自己勾。「黑洞」页签只关闭面板回到叠加层，不另开页面。

## 结构

```
src/DesktopBlackHole.Core        安全判定、回收站网关、扫描会话、模块接口
src/DesktopBlackHole.Windows     SHFileOperation 与分层窗口样式
src/DesktopBlackHole.App         WPF 叠加层和量子清理面板
src/DesktopBlackHole.Shaders     引力透镜 HLSL
assets                           事件视界、吸积盘与扭曲参考
tests/DesktopBlackHole.Core.Tests
```

```mermaid
flowchart LR
    overlay[OverlayWindow]
    lens[IGravitationalLens]
    absorb[AbsorbCoordinator]
    anim[ISuctionAnimation]
    clean[CleanupPanelModel]
    session[QuantumCleanupSession]
    gate[RecycleBinGateway]
    shell[ShellRecycleBin]

    overlay --> lens
    overlay --> absorb
    overlay --> clean
    absorb --> anim
    absorb --> gate
    clean --> session
    session --> gate
    gate --> shell
```

组合根在 `src/DesktopBlackHole.App/App.xaml.cs`。换实现时改这里，不要绕过 `RecycleBinGateway`。

## 点击穿透

`OverlayWindow` 是无边框、`AllowsTransparency`、`Topmost` 的分层窗口。`WM_NCHITTEST` 里：

- 指针在可见吸积盘内：窗口接收点击、拖动和文件投放。
- 指针在外面：返回 `HTTRANSPARENT`，点击落到桌面或下面的窗口。
- 正在拖动，或右键菜单开着：暂时不穿透，避免操作被掐断。

默认叠加层是 140，事件视界半径 24，可点半径约为叠加层的 0.44 倍（`BlackHoleGeometry.InteractiveRadius`）。弯曲半径略小于窗口半边，外沿在矩形里面淡出。透镜参数、命中和拖动都用设备无关像素；`PointToScreen` 的物理像素要先除掉 DPI 缩放再加到 `Left`/`Top`。透镜画面本身不接收点击，由一层几乎全透明的命中圆接下鼠标。引力透镜把壁纸和附近图标弯进名为 `LensHost` 的网格。背后画面不是每帧藏窗去截，截不到时也不铺黑圆盘。吸入动画画在 `SuctionHost` 里，只是视觉效果。

命中规则的纯逻辑在 `ClickThroughController` 和 `OverlayHitTest`，不依赖窗口。

## 安全删除

所有删除都经过 `RecycleBinGateway`，最后由 `ShellRecycleBin` 调用 `SHFileOperationW`。

- 唯一操作是 `FO_DELETE`，并且必须带 `FOF_ALLOWUNDO`。没有永久删除入口；缺这个标志会直接抛异常。
- 失败就停止，并告诉用户去回收站核对。不会改用 `File.Delete`。
- `UserConfirmed == false` 时网关不会调用回收站。
- `PathRisk.Forbidden`（Windows、System32、Program Files、注册表配置单元、页面文件、磁盘根、网络路径、设备名等）即使出现在确认列表里也会被丢掉。
- `PathRisk.NeedsReview`（`Windows\Temp`、ProgramData）必须出现在显式审阅列表里。
- 量子清理一律只提交「这次扫描结果里、用户勾选的路径」。不能只丢一个盘符进来。
- 系统盘不预选、不提供「全选」。非系统盘的普通项可以预选，但仍要点「确认送入回收站」。需审阅项默认不勾。
- 扫描器如果把系统文件标成普通文件，会话会重新分类并丢掉。
- 第一版扫描器 `UserTempScanner` 只看用户临时目录和 `Windows\Temp`，每个根最多 200 个文件，不遍历整盘，并跳过符号链接和联接。

拖入黑洞的顺序是：播放吸入动画（只是视觉）→ 确认对话框 → 网关 → 回收站。取消时文件留在原地。确认框塞进来的额外路径会被丢掉。

## 队友怎么接

| 模块 | 现在 | 接入 |
| --- | --- | --- |
| 引力透镜 | `SceneGravitationalLens`，HLSL `DistortUv` 与 `LensUvWarp` 同一公式；Windows 上优先 D3D11，否则 CPU 呈现 | 参数仍由叠加层每帧写入。占位实现 `PlaceholderGravitationalLens` 还在。 |
| 吸入动画 | `SpiralSuctionAnimation`，从投放点螺旋进入黑洞 | 有 Dispatcher 时播放短动画，否则同步完成。只做表现，不移动或删除文件。占位实现 `ImmediateSuctionAnimation` 还在。 |
| 量子清理 | 对话面板，脚本台词 `ScriptedCleanupNarrator` | 新的提议实现 `ICleanupScanner`，加进 `App.xaml.cs` 的扫描器列表。不要在扫描器里删除。台词可替换 `ICleanupNarrator`；欢迎、选盘、扫描、扫描后和确认后的节奏都从这里出。 |
| 美术 | 按 `assets/README.md` 加载事件视界和吸积盘，缺失也能启动。有 `disk-loop.mp4` 时逐帧播放，否则有 `loop/` 帧时循环，再否则用静帧 | 透镜会按 `#00FF00` 绿幕抠像。循环视频不是无缝的，播放器会交叉溶解接缝并抵消推近。不要为了占位图去改网关。 |

透镜和吸入是视觉模块，不会改回收站网关或路径安全判定。

## 运行时注意

- 进程是 64 位。回收站结构体按 x64 的 `SHFILEOPSTRUCTW` 锁定了 56 字节，32 位进程会拒绝调用。
- 窗口是工具窗口，不出现在任务栏。右键黑洞可以退出。
- 量子清理只列出固定磁盘，不列网络盘。网络路径本身也会被判定为拒绝，因为它们经常进不了回收站。
