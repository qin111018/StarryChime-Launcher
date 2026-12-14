# 安装包

星空长鸣启动器的 Windows 安装包：单个 `.exe`，双击即装，不需要管理员权限、不需要预装 .NET 或 Windows App SDK。

产物文件名：`星空长鸣启动器-安装包.exe`（约 130 MB，内含自包含启动器 + 全部依赖）。

---

## 一、构建

```bash
# 一次到底：发布启动器 → 打载荷 → 发布安装器 → 复制到仓库根目录
python -B scripts/build-installer.py

# 载荷已经打好了，只重打安装器（改了界面/文案时用）
python -B scripts/build-installer.py --skip-publish
```

脚本做四件事：

1. `dotnet publish CMCLauncher.WinUI`，`win-x64` + `--self-contained` + `WindowsAppSDKSelfContained=true` + `WindowsPackageType=None`（自包含、免打包）；
2. 把发布目录压成 `.artifacts/payload.zip`（丢掉 `.pdb` / `.xml`，约 63 MB）；
3. `dotnet publish installer/StarryChimeSetup`，载荷作为嵌入资源打进安装器，单文件自包含；
4. 产物复制成仓库根目录的 `星空长鸣启动器-安装包.exe`。

载荷路径可以用 `-p:PayloadZip=<路径>` 覆盖，方便 CI 从别的位置取。

> 安装器工程在 `installer/StarryChimeSetup/`，是纯 WinForms 单页向导，没有第三方依赖；
> 不依赖 Inno Setup / NSIS / WiX 之类的打包工具链。

---

## 二、安装行为

- **装到哪里**：默认 `%LOCALAPPDATA%\Programs\StarryChimeLauncher`，可在界面上改。
  走用户目录的意义是**不需要 UAC**，玩家双击就能装。
- **快捷方式**：开始菜单固定建一个（`开始菜单\星空长鸣\星空长鸣启动器.lnk`）；桌面可选。
- **卸载**：安装目录里的 `uninstall.cmd`，并登记在「设置 → 应用 → 已安装的应用」里，
  显示名「星空长鸣启动器」、版本 `0.1.1-beta`。
- **卸载只删程序**：快捷方式、注册表项、程序目录会被清掉；
  **游戏实例、存档、启动器设置一律保留**（分别在 Minecraft 目录与 `%APPDATA%\CMCLauncher.Native`）。

---

## 三、静默安装（给服主批量部署）

```bat
星空长鸣启动器-安装包.exe --silent --dir=D:\Games\StarryChime --desktop --launch
```

| 参数 | 作用 |
|---|---|
| `--silent` | 不显示界面，装完直接退出（失败时退出码 1） |
| `--dir=<路径>` | 安装目录，缺省为 `%LOCALAPPDATA%\Programs\StarryChimeLauncher` |
| `--desktop` | 同时建桌面快捷方式 |
| `--launch` | 装完立刻启动启动器 |
| `--uninstall` | 删除快捷方式与卸载登记（程序目录留在原处，提示手动清理） |

---

## 四、玩家侧的完整体验

1. 双击安装包 → 点「开始安装」→ 十几秒装完（本地解包，不联网）；
2. 启动器首次启动弹引导卡：取一个进服昵称（离线身份，无需正版）；
3. 启动器自动建实例、装 NeoForge 21.1.268、拉客户端整合包（约 200 MB，置顶小窗显示进度，可最小化）；
4. 之后每次启动前增量对齐模组；点「启动游戏」直接进服。

---

## 五、体积与内容

| 组成 | 大小 |
|---|---|
| 安装器本体（WinForms 运行时，自包含单文件） | ~70 MB |
| 启动器载荷（167 MB 发布产物，deflate 压缩） | ~63 MB |
| **成品 `.exe`** | **~127–133 MB** |

安装后占用约 167 MB。启动器的 `.pdb` 与 `.xml` 文档不进包。
