# 桌面黑洞（Desktop Black Hole）

始终置顶的 Windows 桌面引力黑洞与「量子清理」AI 助手：

- **NASA 3D 自转黑洞 + GPU 引力透镜**：使用 NASA Goddard 超算渲染的公有领域 3D 自转黑洞无缝循环素材（`nasa-blackhole-loop.gif`，纯黑背景无绿边），配合 D3D11 HLSL 爱因斯坦 $1/r$ + 史瓦西强场压缩 + 克尔微弱拖拽透镜，实时弯曲黑洞周围的壁纸和桌面图标。
- **零闪烁原色捕获 + 高 DPI 精准对位**：优先通过 Windows `Magnification.dll`（`MagSetWindowFilterList` 排除自身窗口）加余量缓存抓取背后真实桌面，彻底消除藏窗闪屏；全面适配 125% / 150% / 200% Windows 缩放。
- **拖入文件螺旋拉丝吸入**：把文件拖到黑洞上会触发悬停引力暴涨，松手后提取真实 Windows 文件图标做潮汐面条化螺旋吸入 + 金色火花与吞噬光环，再弹出确认框送入回收站。
- **量子清理 AI 面板**：内置 4 类安全扫描器（用户/系统临时文件、Chrome/Edge 与开发缓存、下载目录安装包与大压缩包、系统盘与数据盘大文件），支持按体积排序、实时空间汇总、分类筛选、一键在资源管理器定位，以及**本地智能模式 + 可选直连 DeepSeek / OpenAI 兼容大模型多轮对话**。
- **绝对安全红线**：所有删除只走 Windows 回收站（`SHFileOperationW` + `FOF_ALLOWUNDO`），没有永久删除入口；系统关键目录不可绕过；AI 助手仅有分析/扫描/筛选建议权限，绝无删除接口。

---

## 环境要求与快速启动

- Windows 10 / 11（64 位）
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

```powershell
git clone https://github.com/ymyzwj/desktop-black-hole.git
cd desktop-black-hole
dotnet build DesktopBlackHole.sln -c Release
dotnet test DesktopBlackHole.sln -c Release --no-build
dotnet run --project src/DesktopBlackHole.App -c Release
```

> `dotnet test` 仅运行核心测试，不会替代 `dotnet build`；也可以在 Linux / macOS 上编译并运行全部核心测试（工程已启用 `EnableWindowsTargeting`）。

---

## 使用说明

### 1. 桌面黑洞操控
- **自动漂移与拖动**：启动后小巧黑洞（`200 × 200` 叠加层）会在桌面缓慢自行漂移并碰边折返；**按住黑洞中心可自由拖动**，松手后继续缓慢漂移。黑洞外圈透明区域点击穿透，不挡桌面图标和下层窗口操作。
- **拖入文件回收**：将任意桌面文件或文件夹拖到黑洞上，黑洞会自动暂停漂移并增强引力；松手后播放真实文件图标的螺旋拉丝吸入动画，随后弹出**安全确认框**，点击确认后送入 Windows 回收站（可随时去回收站还原）。
- **右键菜单 / 双击**：**双击黑洞中心**或**右键 →「量子清理」**打开清理与对话面板；**右键 →「退出」**关闭程序。

### 2. 量子清理面板
1. **选择磁盘与扫描**：在「磁盘」下拉框中选择 `C: · 系统盘` 或 `D: · 数据盘`（首次打开不会预选任何盘），即可在后台异步扫描：
   - **临时文件**：`%TEMP%` 与 `C:\Windows\Temp`
   - **浏览器与开发缓存**：Chrome / Edge 缓存、`CrashDumps`、`D3DSCache`、`pip` / `npm` 缓存
   - **下载目录安装包**：`Downloads` 中的 `.exe` / `.msi` / `.msix` / 未完成下载与 >= 50 MB 压缩包
   - **大文件发现**：C 盘安全用户目录（`Downloads` / `Videos` / `Desktop`）与数据盘中的 >= 50 MB 大文件
2. **筛选、核对与定位**：
   - 清单默认**按体积从大到小**排序，顶部实时显示「总计项数与 GB/MB 体积」及「已选可释放空间」。
   - 可通过「分类」下拉框或快捷胶囊筛选特定类别；对不确定的文件可点击每行右侧 **「定位」** 直接在资源管理器中查看原文件。
3. **确认送入回收站**：
   - **系统盘**永不预选，也不提供「全选」；**数据盘**的大文件与下载安装包同样不会自动预选。
   - 勾选确认无误后点击 **「确认送入回收站」**，回收完成后会提示本次释放的空间并自动刷新清单。

### 3. 量子 AI 对话配置（可选）
- **开箱即用（本地智能模式）**：不填任何 API Key 即可直接在输入框打字或点快捷胶囊，如「帮我扫 D 盘」「分析当前清单哪些可以安全清理」「只看大文件」「清空勾选」「会永久删除吗」。
- **接入 DeepSeek / OpenAI 兼容大模型**：
  - 点击面板右上角 **「AI 配置」**，填入 API Key（默认已预填 DeepSeek 接口 `https://api.deepseek.com/v1/chat/completions` 与模型 `deepseek-chat`，也可改成任意 OpenAI 兼容接口）并保存。
  - 配置保存在本机 `%LocalAppData%\DesktopBlackHole\ai-config.json`（不会写入仓库），也支持直接通过环境变量 `DEEPSEEK_API_KEY`、`OPENAI_API_KEY` 或 `DESKTOP_BLACKHOLE_API_KEY` 注入。
  - 接入后支持**多轮上下文通用聊天**（日常问答、编程、百科均可）并实时感知当前磁盘扫描清单；若断网或未填 Key 自动无缝回退到本地智能模式。

---

## 项目结构

```text
src/DesktopBlackHole.Core        安全判定、回收站网关、4 类安全扫描器、本地助手、透镜数学与漂移逻辑
src/DesktopBlackHole.Windows     SHFileOperationW 回收站、Magnification API 零闪烁捕获与分层窗口
src/DesktopBlackHole.App         WPF 叠加层、D3D11 GPU 渲染器、NASA 循环播放、拉丝吸入动画、量子清理与 LLM 接入
src/DesktopBlackHole.Shaders     引力透镜 HLSL（爱因斯坦/史瓦西偏折 + 亮度/绿幕双模式合成）
assets                           NASA 3D 自转黑洞循环（公有领域，SVS #13326）及备用素材
tests/DesktopBlackHole.Core.Tests 100 项核心安全、回收站、扫描、透镜、漂移与助手单元测试
```

```mermaid
flowchart LR
    overlay[OverlayWindow]
    lens[SceneGravitationalLens + D3D11]
    mag[MagnifierScreenCapture]
    absorb[AbsorbCoordinator]
    anim[WpfSuctionPlaybackHost]
    clean[CleanupPanelModel]
    ai[ICleanupAssistant]
    session[QuantumCleanupSession]
    gate[RecycleBinGateway]
    shell[ShellRecycleBin]

    overlay --> lens
    lens --> mag
    overlay --> absorb
    overlay --> clean
    clean --> ai
    absorb --> anim
    absorb --> gate
    clean --> session
    session --> gate
    gate --> shell
```

---

## 安全删除保证

所有删除动作均须经过 `RecycleBinGateway` → `ShellRecycleBin` → `SHFileOperationW`：

- 唯一允许的操作是 `FO_DELETE` 且强制携带 `FOF_ALLOWUNDO`（x64 锁定 56 字节结构体布局），无永久删除 API。
- `UserConfirmed == false` 时网关拒绝执行；失败时立刻停止并提示用户核对回收站，绝不降级为 `File.Delete`。
- `PathRisk.Forbidden`（`Windows`、`System32`、`Program Files`、注册表配置单元、页面文件、磁盘根、网络路径、设备名等）即使在确认清单中也会被强制剔除。
- `PathRisk.NeedsReview`（`Windows\Temp`、`ProgramData`）必须显式审阅后才允许提交；扫描自动跳过符号链接与 NTFS 目录联接。
- AI 助手返回模型 `CleanupAssistantReply` 从类型层面不包含任何删除或提交字段，确保大模型绝无越权删除路径。

---

## 素材致谢

- `assets/accretion-disk/nasa-blackhole-loop.gif`：改编自 NASA Goddard Space Flight Center Scientific Visualization Studio（SVS #13326，Public Domain）。
