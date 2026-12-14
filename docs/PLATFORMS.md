# 多平台构建矩阵

星空长鸣启动器由两套前端组成：Windows 用 **WinUI 3**，Linux / macOS 用 **Avalonia**。
两者共享 `CMCLauncher.Core`，所以玩法、同步、账号逻辑完全一致，只有外壳不同。

## 产物一览（0.1.1-beta）

| 平台 | 前端 | 产物 | 体积 | 运行前提 |
|---|---|---|---|---|
| Windows 10 1809+ / 11 | WinUI 3 | `星空长鸣启动器-安装包.exe` | 127 MB | 无（自包含，免 .NET / 免 Windows App SDK） |
| Linux x64 | Avalonia | `星空长鸣启动器-0.1.1-linux-x64.tar.gz` | 43 MB | glibc 2.28+，需 X11 或 Wayland |
| macOS Apple Silicon | Avalonia | `星空长鸣启动器-0.1.1-osx-arm64.app.tar.gz` | 44 MB | macOS 11+ |
| macOS Intel | Avalonia | `星空长鸣启动器-0.1.1-osx-x64.app.tar.gz` | 46 MB | macOS 11+ |

## 构建命令

```bash
# Windows（WinUI 自包含）
dotnet publish CMCLauncher.WinUI/CMCLauncher.WinUI.csproj -c Release -r win-x64 \
  --self-contained true -p:WindowsAppSDKSelfContained=true -p:WindowsPackageType=None \
  -p:SeedMapLibrary= -p:Platform=x64 -o .artifacts/dist/v0.1.1/win-x64

# Linux
dotnet publish CMCLauncher.Avalonia/CMCLauncher.Avalonia.csproj -c Release -r linux-x64 \
  --self-contained true -p:SeedMapLibrary= -o .artifacts/dist/v0.1.1/linux-x64

# macOS（两个架构分别发布）
dotnet publish CMCLauncher.Avalonia/CMCLauncher.Avalonia.csproj -c Release -r osx-arm64 \
  --self-contained true -p:SeedMapLibrary= -o .artifacts/dist/v0.1.1/osx-arm64
dotnet publish CMCLauncher.Avalonia/CMCLauncher.Avalonia.csproj -c Release -r osx-x64 \
  --self-contained true -p:SeedMapLibrary= -o .artifacts/dist/v0.1.1/osx-x64

# 打包（Linux 补 755 可执行位；macOS 装配 .app）
python -B scripts/package-desktop.py --publish .artifacts/dist/v0.1.1/linux-x64 \
  --output ".artifacts/dist/v0.1.1/星空长鸣启动器-0.1.1-linux-x64.tar.gz" --rid linux-x64
python -B scripts/package-desktop.py --publish .artifacts/dist/v0.1.1/osx-arm64 \
  --output ".artifacts/dist/v0.1.1/星空长鸣启动器-0.1.1-osx-arm64.app.tar.gz" \
  --rid osx-arm64 --app-bundle --app-name "星空长鸣启动器.app"
```

`-p:SeedMapLibrary=` 是必需的：它跳过需要 C++ 工具链的原生种子地图库，服务器版不需要该功能。

## 为什么没有 Android / iOS

不是打包参数的问题，是**工程头不存在**：

1. 仓库只有两个前端工程（`CMCLauncher.WinUI`、`CMCLauncher.Avalonia`），Avalonia 侧只引用了
   `Avalonia.Desktop`。Android 需要 `Avalonia.Android` 工程头（`MainActivity` + `AndroidManifest.xml` + 资源），
   iOS 需要 `Avalonia.iOS` 工程头（`AppDelegate` + `Info.plist`），二者都需要新建。
2. 本机工具链缺口：`dotnet workload list` 为空（未装 `android` / `ios` 工作负载），
   `ANDROID_HOME` 未设置（无 Android SDK/NDK）。装齐约需 2 GB 下载 + 管理员权限。
3. iOS 还有硬门槛：**必须在 macOS + Xcode 上链接签名**，Windows 无法产出可安装的 `.ipa`。

要真正上移动端，需要的工作量大致是：

- 新建 `CMCLauncher.Android`（`net8.0-android`）+ `CMCLauncher.iOS`（`net8.0-ios`）两个工程头；
- 为 `CMCLauncher.Platform.Abstractions` 补一份移动端实现（进程/环境/退出监听三件套）；
- 触屏适配：首页与实例库的布局在手机竖屏下需要重排，启动参数里的 JVM 路径也需按平台切换；
- 签名：Android 需自签 keystore，iOS 需 Apple 开发者账号与描述文件。

Windows 上的 Avalonia 前端被刻意禁止发布（`RejectWindowsAvaloniaPublish` 目标），
因为 Windows 正式产物一律走 WinUI 版，避免两个外壳并存造成支持混乱。

## 玩家侧首次运行注意

**macOS**：包未做代码签名与公证（需要 Apple 开发者账号）。解压后如果提示
「无法打开，因为无法验证开发者」，右键 → 打开，或执行：

```bash
xattr -dr com.apple.quarantine "/Applications/星空长鸣启动器.app"
```

首次启动后若要固定到程序坞，把 `.app` 拖进「应用程序」文件夹即可。
Apple Silicon 机器拿 `osx-arm64`，Intel 机器拿 `osx-x64`；拿错了会在启动时报架构不匹配。

**Linux**：解压后 `chmod +x CMCLauncher.Avalonia`（归档里已带 755，部分解压工具会丢），然后 `./CMCLauncher.Avalonia`。
缺图形库时按发行版补依赖：

```bash
sudo apt install libx11-6 libice6 libsm6 libfontconfig1     # Debian / Ubuntu
sudo dnf install libX11 libICE libSM fontconfig             # Fedora
```

Wayland 会话下 Avalonia 走兼容层运行；如果遇到输入法或缩放异常，可用 `GDK_BACKEND=x11` 启动。
