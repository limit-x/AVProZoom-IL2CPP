# AVProZoomIL2CPP

作者：limit-x（GitHub：https://github.com/limit-x/AVProZoom-IL2CPP）​‌‌​‌‌​​​‌‌​‌​​‌​‌‌​‌‌​‌​‌‌​‌​​‌​‌‌‌​‌​​​​‌​‌‌​‌​‌‌‌‌​​​

给《你好！我们还有场恋爱没谈-番外篇》（Steam AppID 4161480，IL2CPP 版）用的“鼠标滚轮缩放 / 放大后左键拖拽平移 / 右键复位”便携 Mod。它是 AVProZoom 的 **IL2CPP 分支**，与主游戏《你好！我们还有场恋爱没谈》（Mono）的 `AVProZoom` 是两个独立项目、互不通用：

| | AVProZoom（主游戏） | AVProZoomIL2CPP（番外篇，本项目） |
|---|---|---|
| 游戏构建 | Unity 2021.3.22f1 **Mono** | Unity 2022.3.53f1c1 **IL2CPP + HybridCLR** |
| 加载器 | BepInEx 5.4.23.6 | BepInEx 6.0.0-be.738 IL2CPP (win-x64) |
| 插件目标框架 | netstandard2.0 | net6.0 |
| 适配方式 | 反射访问 DisplayUGUI | 编译期引用 BepInEx 生成的 IL2CPP interop 程序集 |
| 每秒驱动 | 插件自身 Update | Harmony postfix 挂 `EventSystem.Update` |

- 不改游戏原文件、不动视频文件、不改脚本；只修改 AVProVideo `DisplayUGUI` 的 `uvRect` 采样窗口。
- 缩放只作用于视频画面本身，按钮、字幕、UI 布局不受影响。

## 功能

- 播放视频时，鼠标滚轮放大 / 缩小（默认每格 1.15 倍，范围 1x–4x，以鼠标位置为锚点）。
- 放大后按住鼠标左键拖动，平移画面（拖到边缘自动停住）。
- **放大期间禁用原版“点击画面呼出/收起控制栏”的全屏透明点击按钮**：所以放大后按住左键拖动、松开左键，都不会呼出下方控制栏 / 不会让画面变暗；右键复位 1x 后，原版“点击画面切换控制栏”恢复（放大时仍可点击控制栏上的暂停、快进、返回等按钮，它们不受影响）。
- 鼠标右键恢复 1x；切换视频自动复位 1x（可配置关闭）。
- 全程写日志，出错只禁用自己，不影响游戏运行。

## 已验证环境

| 项目 | 状态 |
|---|---|
| Windows 11 x64，Intel 核显（Arc 系列） | 已实机验证：《番外篇》Steam 版 v1.0，Unity 2022.3.53f1c1 (IL2CPP + HybridCLR)，AVProVideo 3.3.3，视频 2048×1152 50fps 约 15Mbps（CG 为 2560×1440 / 1920×1080） |
| Windows x64 AMD CPU | 预期可用：插件是纯托管 .NET 6 程序集（无原生代码、无 CPU / 显卡判断），BepInEx 加载器为通用 win-x64。开发机无 AMD 平台，未实机测试 |
| macOS | 未适配、未验证。本作是否有 macOS 版未确认；BepInEx 6 IL2CPP 有 macos 包，但 interop 程序集需在 mac 上由游戏本体生成、插件需重新编译，本项目未包含 mac 构建 |
| 其他 Unity IL2CPP + AVProVideo 游戏 | 插件引用了本作生成的 interop 程序集，其他游戏需要用自己的 interop 重新编译并实测，不能直接套用 |
| 主游戏《你好！我们还有场恋爱没谈》（Mono） | 请用另一个项目 `AVProZoom`，不要混用 |

## 重要：为什么必须关闭 UnityLogListening

本作 Unity 版本为 **2022.3.53f1c1**（Unity 中国版构建），BepInEx 6 IL2CPP（be.738 / be.793 都一样）在默认设置下会在启动日志钩子处触发 Il2CppInterop 的 AccessViolation 崩溃（`MetadataCache_GetTypeInfoFromTypeDefinitionIndex_Hook`）。安装脚本会把 `BepInEx\config\BepInEx.cfg` 的：

```ini
[Logging]
UnityLogListening = false
```

写入（新建或已有 BepInEx 都会设置）。副作用：Unity 的 `Debug.Log` 不再同步到 BepInEx 控制台/日志；本插件自己的日志仍然会同时写入 `BepInEx\LogOutput.log` 和 `%LOCALAPPDATA%\AVProZoomIL2CPP\zoom.log`。

同理，本作上 Il2CppInterop 的 `ClassInjector.RegisterTypeInIl2Cpp`（自定义 MonoBehaviour 注入）也会触发同一崩溃，因此本插件**不注入自定义组件**，而是用 Harmony postfix 挂到原生的 `UnityEngine.EventSystems.EventSystem.Update` 上作为每帧驱动，并用 interop 直接操作现有的 `DisplayUGUI`。

## 安装（Windows）

1. 完全退出游戏（包括 Steam 里的进程）。
2. 双击项目根目录的 **`install.bat`**。

脚本会自动查找 Steam 库以及 Epic Games（Epic Games Launcher 清单：`%ProgramData%\Epic\EpicGamesLauncher\Data\Manifests`、`%LOCALAPPDATA%\EpicGamesLauncher\Saved\Manifests`、`%LOCALAPPDATA%\com.epicgames.eglv2\import-scan\v1-items`，以及 `C:\Program Files\Epic Games` 默认安装目录）中的 `你好！我们还有场恋爱没谈-番外篇` 目录；找不到时把游戏根目录（包含 `GameAssembly.dll` 和 `*_Data` 文件夹）拖进窗口或粘贴路径后回车；也可传参：`install.bat "D:\Games\你好！我们还有场恋爱没谈-番外篇"`。

安装会额外添加以下文件（**不会修改或覆盖任何游戏原始文件**）：

- `winhttp.dll`、`doorstop_config.ini`、`.doorstop_version`、`changelog.txt`、`dotnet\`、`BepInEx\core\...` —— BepInEx 6.0.0-be.738 IL2CPP win-x64（来自 `third_party\BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.738+af0cba7.zip`，安装前校验 SHA256）；
- `BepInEx\unity-libs\2022.3.53.zip` —— 预置的 Unity 基础库（来自 `third_party\2022.3.53.zip`，安装前校验 SHA256），BepInEx 首次生成 interop 时直接本地解压，不需要联网下载；
- `BepInEx\plugins\AVProZoomIL2CPP\AVProZoomIL2CPP.dll` —— 本插件；
- 写入 `BepInEx\config\BepInEx.cfg` 的 `UnityLogListening = false`（避免 Il2CppInterop 崩溃）与 `[Logging.Console] Enabled = false`（不弹出 BepInEx 控制台黑窗，也避免控制台中文乱码；日志仍写入文件）。

安装后**首次启动游戏**时，BepInEx 6 会自动运行 Cpp2IL/Il2CppInterop 生成 `BepInEx\interop\*.dll`，通常需要等待约 10–30 秒（期间画面可能卡一下），之后正常进入游戏。此时 `%LOCALAPPDATA%\AVProZoomIL2CPP\zoom.log` 应出现插件日志与已发现的 `DisplayUGUI`。

### 卸载

双击 **`uninstall.bat`**（或 `install.bat -Uninstall`）：删除插件与插件配置；如果 BepInEx 6 是本 Mod 安装的且没有其他插件，会连同 `BepInEx\`、`dotnet\`、`winhttp.dll`、`doorstop_config.ini`、`.doorstop_version`、`changelog.txt` 一起删除。检测到其他 BepInEx 插件时只移除本插件并保留加载器。不会动任何游戏原始文件。

## 使用

1. 启动游戏并进入任意视频（CG、剧情播放界面）。
2. 滚轮放大 / 缩小（以鼠标位置为锚点）。
3. 放大后按住左键拖动平移。
4. 右键恢复 1x。
5. 切换视频自动恢复 1x。
6. 原始功能不变的边界：未放大时，点击画面照旧呼出/收起控制栏；放大时控制栏按钮（暂停/快进/返回/设置等）照常可点，只是“点击视频背景切换控制栏”被临时禁用，右键复位后恢复。

### 配置

首次启动游戏后会生成 `BepInEx\config\com.limit-x.avprozoom.il2cpp.cfg`（改完需重启游戏生效）：

```ini
[General]
Enabled = true

[Zoom]
Step = 1.15
MaxZoom = 4
RightClickReset = true
ResetOnMediaChange = true
LeftDragPan = true

[Log]
Verbose = true
```

## 日志

- Mod 日志：`%LOCALAPPDATA%\AVProZoomIL2CPP\zoom.log`（回退 `%TEMP%\AVProZoomIL2CPP\zoom.log` → 插件目录 `logs\zoom.log`）
- BepInEx 日志：`BepInEx\LogOutput.log`（插件的 Info/Warn/Error 会同步一份；`UnityLogListening=false` 时 Unity 自己的 Debug.Log 不会出现，属正常）

日志包含运行环境、发现的每个 `DisplayUGUI`（层级路径、`scaleMode`、`uvRect`、RectTransform、Canvas）、每次缩放 / 拖拽 / 右键复位 / 禁用背景点击按钮 / 媒体切换复位。反馈问题请附上 `zoom.log` 与 `LogOutput.log`。

## 从源码构建（Windows）

前置：`.NET SDK 8`（首次构建 net6.0 需要联网还原 `Microsoft.NETCore.App.Ref 6.0`）；游戏目录已安装 BepInEx 6 并至少启动过一次（生成 `BepInEx\interop`）。

1. 双击 **`build.bat`**（自动定位游戏目录；把 `BepInEx\core` 与 `BepInEx\interop` 作为编译引用；`dotnet build` → `dist\AVProZoomIL2CPP.dll`；校验水印并打印 SHA256）。
2. 或者手动执行：

```powershell
dotnet build src\AVProZoomIL2CPP.csproj -c Release -o dist "-p:RefsDir=D:\Games\你好！我们还有场恋爱没谈-番外篇\BepInEx"
```

> 注意：`BepInEx\interop` 是用游戏自己的 `global-metadata.dat` 生成的，构建必须指向安装了本游戏的 BepInEx 目录。

## 工作原理

- 本作视频同样由 AVProVideo 的 `DisplayUGUI` 绘制（`PlayForm` / `MainGameForm` 等，`ScaleMode.ScaleAndCrop` 全屏显示）。`DisplayUGUI.uvRect` 决定采样哪一块视频纹理。
- 插件（BepInEx 6 IL2CPP `BasePlugin`）在 `Load()` 里用 Harmony 给 `EventSystem.Update` 加 Postfix，每帧调用 Tick；0.25s 扫描一次 `UnityEngine.Object.FindObjectsOfType<DisplayUGUI>()`，读取 `CurrentMediaPlayer`、`ScaleMode`、`mainTexture`、`MediaPath`，收到滚轮/拖拽/右键时按与主游戏版相同的几何算法修改 `uvRect`（ScaleAndCrop 居中裁剪系数、ScaleToFit 等比适配、StretchToFill 全 rect），只改 UV 采样窗口，不动 Transform / Canvas / 遮罩。
- 放大时（存在 `Zoom > 1` 的缩放状态）禁用与 `DisplayUGUI` 同级、锚点全拉伸的全屏背景 `Button`（本作 PlayForm 里是透明 `Image` 点击层，原版点击它切换 `GaFunction` 控制栏）的 `enabled`，右键复位或缩放回 1x 时恢复；控制栏自身的按钮是孙级对象，不受影响。
- 首次启动的 interop 生成由 BepInEx 自动完成，插件不依赖任何原生代码。

## 许可与第三方

- 本插件源码与 `dist/AVProZoomIL2CPP.dll`：MIT，见 `LICENSE`。
- `third_party/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.738+af0cba7.zip` 为 BepInEx 官方 bleeding-edge 构建原样分发，许可证 LGPL-2.1，见 `third_party/BepInEx-LICENSE.txt`。
  - SHA256：`fad35df35209ff667512962bbf7874495ba124e4c1b5cd12096fc09b5b9b34b3`
- 水印：`AVProZoomIL2CPP.dll` 内包含 `limit-x|github.com/limit-x/AVProZoom-IL2CPP|avprozoom-il2cpp-2026`，启动日志也会输出 `build=limit-x|...`；安装脚本复制前会校验。
