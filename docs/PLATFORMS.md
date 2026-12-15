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
| Android 7.0+ (arm64) | Avalonia.Android（单视图） | `星空长鸣启动器-0.1.1-android.apk` | 68 MB | 允许安装未知来源应用；仅提供服务器信息 / 公告 / 离线昵称的伴侣页 |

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

# Android（.NET 10 SDK + android 工作负载 + Android SDK）
dotnet publish CMCLauncher.Android/CMCLauncher.Android.csproj -f net10.0-android -c Release \
  -p:AndroidSdkDirectory=D://android-sdk -p:JavaSdkDirectory="C://Program Files//Java//jdk-21"
# 产物：CMCLauncher.Android/bin/Release/net10.0-android/cn.rainplay.starrychime.launcher-Signed.apk
# 首次准备工具链：
#   dotnet workload install android
#   dotnet build CMCLauncher.Android/CMCLauncher.Android.csproj -t:InstallAndroidDependencies -f net10.0-android \
#     -p:AndroidSdkDirectory=D://android-sdk -p:AcceptAndroidSDKLicenses=True -p:JavaSdkDirectory="C://Program Files//Java//jdk-21"

## Android 预览版（伴侣页）

产物：`星空长鸣启动器-0.1.1-android.apk`（`cn.rainplay.starrychime.launcher`，versionCode 2，minSdk 24 / targetSdk 36，
arm64-v8a + x86_64，debug 签名，68 MB）。

**为什么不是完整的启动器界面**：桌面版的 21k 行 Avalonia 界面全部建立在 `Avalonia.Controls.Window` 上
（主窗口、任务抽屉、各确认弹窗都是 `new Window`），而 Android 的单视图宿主 `ISingleViewApplicationLifetime`
不允许实例化 `Window`（`WindowingPlatformStub.CreateWindow` 直接抛 `NotSupportedException`）；即便重写成单视图，
启动 Minecraft Java 版还依赖桌面 JVM 与显卡环境，手机上也跑不起来。所以安卓版做成**伴侣页**：

- 品牌头（LOGO / 名称 / 标语 / `0.1.1-beta` 版本号）与 `server-edition.json` 同源；
- 服务器卡片：名称、地址、目标版本，一键复制地址到剪贴板；
- 公告：`homeNote`；
- 进服昵称（离线）：写入与桌面版同结构的 `settings.json`（`Account.Offline` 规则、3–16 位字母数字下划线）；
- 关于：说明手机端的能力边界。

**工程结构**（`CMCLauncher.Android/`）：

| 文件 | 作用 |
|---|---|
| `CMCLauncher.Android.csproj` | `net10.0-android`，引用 `CMCLauncher.Core` + `Avalonia.Android`；关闭 Android SDK 注入的 `Android.App/Widget` 全局 using（与 Avalonia 控件同名）；`PublishTrimmed=false`、`RunAOTCompilation=false`、`AndroidEnableMarshalMethods=false` |
| `AndroidProgram.cs` | `App : Application`（单视图）+ `PrepareBundledFiles()`：把内嵌的 `server-edition.json` 与 LOGO 解到应用私有目录并设 `CMC_SERVER_EDITION`，因为 `CMCLauncher.Core` 只从文件系统读这两样 |
| `MainActivity.cs` | `AvaloniaMainActivity<App>`，主题必须是 `Theme.AppCompat.*`（AvaloniaActivity 继承 AppCompatActivity），INTERNET 权限用程序集特性声明 |
| `AndroidHomeView.cs` | 单视图首页（纯代码构建），不依赖 `Window` |

**踩过的坑**（改动时别踩回去）：

1. `Theme = "@android:style/Theme.Material..."` 会在 `AppCompatDelegateImpl.createSubDecor` 崩，必须用 AppCompat 主题。
2. Release 默认开启的 marshal methods 会让启动时报 `UnsatisfiedLinkError: AvaloniaActivity.n_onCreate`，关掉即可。
3. 粗体（`FontWeight.SemiBold`）中文在 `WithInterFont()` 下回退不到系统 CJK 字体，会渲染成豆腐块；标题只用字号区分层级。
4. Debug 版默认走 Fast Deployment（APK 里不带程序集），要独立安装包需加 `-p:EmbedAssembliesIntoApk=true`。
5. SkiaSharp 2.88.9 的 `libSkiaSharp.so` 不是 16 KB 页对齐，Android 15+ 的 16 KB 页设备（少数新机/开发版）可能装不上或启动失败，等 SkiaSharp 升级。
6. `adb` 模拟器中 `MSYS_NO_PATHCONV=1` 才能把 `/data/user/0/...` 原样传给 `adb shell`。

**iOS 仍然没有**：必须在 macOS + Xcode 上链接签名，Windows 无法产出 `.ipa`；同样需要新写 `Avalonia.iOS` 工程头。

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

**Android**：把 `星空长鸣启动器-0.1.1-android.apk` 传到手机，点开允许「安装未知来源应用」即可安装（`adb install -r` 亦可）。
包是项目自签的 debug 签名，部分手机管家会提示「未知开发者」，选继续安装。适合 Android 7.0+ 的 arm64 手机；
模拟器（x86_64）同样可装。打开后是伴侣页：看服务器地址/版本、一键复制地址、改离线昵称，不能启动游戏。
