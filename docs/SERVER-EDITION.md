# 服务器定制版运维手册

本文档写给**服主**，说明星空长鸣启动器如何分发客户端文件，以及换整合包时怎么更新。
玩家不需要看这里。

---

## 一、整体结构

```
玩家电脑                                    服务器 (43.226.59.11)
┌──────────────────────┐                   ┌──────────────────────────────┐
│ 启动器                │                   │ nginx :8080 (HTTPS 自签)      │
│  1. 拉 sync-manifest │ ── HTTPS 50505 ─▶ │   /modpack/sync-manifest.json │
│  2. 逐文件比对 sha256 │                   │   /modpack/files/…            │
│  3. 补齐缺失/不符文件 │                   │      ↑ /data/modpack-dist/files│
│  4. 启动游戏          │                   └──────────────────────────────┘
└──────────────────────┘
```

- **内网端口** `8080`，机房映射到公网 `50505`。启动器里填的是 `50505`。
- 站点使用**自签证书**（CN=mcmsoo.top）。启动器只信任配置中钉死的证书指纹，
  不放宽任何其他站点的 TLS 校验 —— 玩家无需勾选「忽略 SSL 错误」。
- 证书换了（重签）就必须同步更新 `server-edition.json` 的 `trustedCertSha256`，
  否则玩家会拉不到模组。取指纹的命令：

```bash
openssl x509 -in /etc/nginx/ssl/mcmsoo.crt -noout -fingerprint -sha256
# 输出的 33:6A:ED:…:D5 去掉冒号，即为 trustedCertSha256
```

---

## 二、职责边界（重要）

| 谁管 | 管什么 | 说明 |
|---|---|---|
| **AutoModpack** | 服务端 77 个模组 | 玩家连服时由它自己同步，启动器**绝不碰** `automodpack/` 目录 |
| **启动器（本机制）** | 客户端 45 个模组 + config + tacz 资源包光影 | 共 **4827 个文件 / 202.3 MB** |

两套机制各管一摊，互不覆盖。若让启动器也去写 `automodpack/`，
两边会争抢同一目录，导致玩家反复下载、连服失败。

---

## 三、换整合包 / 更新文件（三步）

在本机仓库根目录执行。

### 1. 重新生成清单

```bash
python _tools/gen-modpack-manifest.py \
  "C:/Users/你/Downloads/新整合包.zip" \
  CMCLauncher/modpack/sync-manifest.json
```

脚本采用**白名单**，只有 `mods / config / defaultconfigs / resourcepacks /
shaderpacks / tacz` 会被分发，其余一律不出门；并额外排除按世界/服务器命名的
本地状态（`config/jei/world`、`config/minihud`、`config/litematica`、
`config/inventoryprofilesnext`），避免把上传者的书签、投影、交易记录发给全服。

> **绝不要改回黑名单。** 之前用黑名单时，微软账号凭据
> `launcher_msa_credentials_microsoft_store.bin`、皮肤、日志全都混进了分发目录。

### 2. 打包

```bash
python _tools/build-client-pack.py \
  "C:/Users/你/Downloads/新整合包.zip" \
  CMCLauncher/modpack/sync-manifest.json \
  .artifacts/dist/client-pack.tar.gz
```

用 **tar.gz 而不是 zip**：zip 的中文文件名依赖「UTF-8 标志位」，解压端按本地
代码页解释就会变乱码，进而 404。tar 的文件名是原始字节，逐字节保真。
包内文件权限固定 `644`，否则 root 的 umask 会让 nginx（www-data）读不到。

### 3. 上传并重建文件树

```bash
KEY='D:\workbuddy\2026-12-13-19-57-33\_tools\keys\mcmsoo.key'
scp -i "$KEY" -P 29201 .artifacts/dist/client-pack.tar.gz \
  CMCLauncher/modpack/sync-manifest.json root@mcmsoo.top:/data/modpack-dist/

ssh -i "$KEY" -p 29201 root@mcmsoo.top '
  cd /data/modpack-dist && rm -rf files && mkdir -p files
  tar -xzf client-pack.tar.gz -C files && chmod -R a+rX files
  find files -type f | wc -l'
```

**不要漏掉 `chmod -R a+rX`**：tar 解压出的权限若为 `600`，
nginx 会以 403 拒绝，而错误日志里只写 `Permission denied`，很容易被误判成配置问题。

### 4. 验证

```bash
python _tools/probe-mirror.py    # 全量巡检，应输出 bad=0
```

---

## 四、玩家侧的同步规则

- 只补不删：清单外的本地模组仅记录日志，不删除、不移动。
- 幂等：第二次启动 0 下载、全部跳过（实测 4827/4827 skipped）。
- 失败不阻断：清单拉不到、单个文件下载失败都只记日志，游戏照常启动。
- 状态记录：实例根目录 `.cmc-mod-sync.json`，记录上次同步时间与数量，仅供诊断。

---

## 五、自动安装整合包（新玩家零操作）

配置在 `server-edition.json` 的 `autoInstall` 段：

```json
"autoInstall": {
  "enabled": true,
  "onStartup": true,
  "gameVersion": "1.21.1",
  "loader": "neoforge",
  "loaderVersion": "21.1.268",
  "instanceName": "星空长鸣"
}
```

| 字段 | 作用 |
|---|---|
| `enabled` | 总开关，关掉即回到上游行为（玩家自己建实例） |
| `onStartup` | 启动器一打开就自动准备；`false` 则改为点首页按钮时才装 |
| `gameVersion` | 目标版本，同时是「匹配已有实例」的依据 |
| `loader` | `neoforge` / `forge` / `fabric` / `vanilla` / `optifine` |
| `loaderVersion` | **建议钉死与服务端同一构建**（服端 `21.1.268`），留空则取最新，会有漂移风险 |
| `instanceName` | 新建实例的显示名，留空用启动器名；重名会自动加后缀 |

行为约定：

1. **只认「版本 + 加载器」**：已有 `1.21.1 + NeoForge` 实例就直接复用，绝不覆盖玩家存档。
2. 没有匹配实例时：新建实例 → 装 NeoForge（含 Java 自动匹配）→ 下游戏文件 → 拉一次模组同步。
3. **界面锁到整合包**：装好（或复用）后把选中实例切到它，并把其它实例写入 `hiddenFromInstanceList`，
   首页下拉与实例列表里只剩整合包这一个。文件与存档分毫未动，玩家在实例库的「隐藏实例」筛选里可自行取消隐藏。
4. 已有实例但**从未同步过**（缺少 `.cmc-mod-sync.json`）时，启动器会先补一次全量同步，保证首次点启动就是完整状态。
5. 安装失败由 `InstallNewGame` 回滚目录，配置里不留半成品；启动时自动安装失败只写日志 + 状态栏提示。
6. 装好之后每次启动仍会在 `Launch` 前跑一次增量同步，等价于「自动更新整合包」。
7. 换服端整合包版本（例如升到 1.21.4）时，改 `gameVersion` / `loaderVersion` 即可 ——
   旧实例因版本不匹配会被无视，启动器会另建一个新实例，玩家存档原样保留。

### 置顶下载状态窗

点「启动游戏」或自动装包时，会在屏幕下方弹一个**置顶**小卡片（`LaunchStatusWindow`）：

```
星空长鸣启动器
正在同步模组 1234/4827
[████████░░░░░░░░]  45%   42.6 MB · 1.8 MB/s
```

- 置顶由 Win32 `SetWindowPos(HWND_TOPMOST)` 实现（WinUI 3 无托管 API）。
- 游戏窗口出现、安装完成或失败时自动关闭；取消按钮会中断当前任务；窗口可**最小化**收进任务栏。
- 进度条只进不退：游戏本体安装 → 加载器 → 整合包同步各段起点不同，卡片内部做了单调钳制，
  阶段切换不会回跳。
- 同步整合包时按「已处理文件数」推进（校验段 8%→20%、下载段 20%→96%），
  每 8 个文件上报一次 —— 早期版本把这段挤在 11%→14%，玩家看到的就是「进度条不动」。
- 排查玩家「卡在下载」时，让他报这个窗上的数字即可定位到具体阶段。

### 首次启动引导

配置在 `server-edition.json` 的 `firstRunGuide` 段。玩家第一次打开（还没有任何账号）时弹一张卡：

- 取一个进服昵称（3–16 位字母、数字或下划线），立刻建离线身份并选中，之后点「启动游戏」直接进服；
- 昵称不合规时主按钮保持禁用，提交不出坏名字；
- `offlineOnly: true`（默认）会跳过上游「大陆环境 / 已有正版账号」的离线门槛 —— 目标服本身是离线验证；
- 关掉 `enabled` 就退回上游行为，玩家自己去账号页加号；
- 调试：`set CMC_FORCE_FIRST_RUN=1` 后启动，可在已有账号的机器上复现这张卡。

---

## 六、自动化验证

真实网络验证默认跳过（CI 无外网），手工执行：

```bash
CMC_SYNC_LIVE=1 \
CMC_SYNC_MANIFEST="https://zjs.rainplay.cn:50505/modpack/sync-manifest.json" \
CMC_SYNC_BASE="https://zjs.rainplay.cn:50505/modpack/files" \
CMC_SYNC_PIN="336AED7A61F881F626C2257E91263E8790148910B77B9A283DA59D863424A5D5" \
dotnet run --project CMCLauncher.Tests/Core/CMCLauncher.Core.Tests.csproj -c Release
```

它会验证四件事：指纹放行 → 全量下载且哈希一致 → 二次运行零下载 →
**错误指纹被拒绝**（证明指纹是有效门禁而非摆设）。

---

## 七、构建

```bash
# 本机无 C++ 工具链，必须跳过原生种子地图库
dotnet build CMCLauncher.WinUI/CMCLauncher.WinUI.csproj -c Release \
  -p:Platform=x64 -p:SeedMapLibrary=
dotnet build CMCLauncher.Avalonia/CMCLauncher.Avalonia.csproj -c Release \
  -p:SeedMapLibrary=
```

代价：种子地图功能不可用；服务器版无需该功能。

### 打成安装包（发给玩家）

```bash
python -B scripts/build-installer.py            # 全流程：发布 → 打载荷 → 打安装器
python -B scripts/build-installer.py --skip-publish   # 只重打安装器
```

产物：`星空长鸣启动器-安装包.exe`（约 127 MB，单文件自包含，Windows 双击即装）。
详见 `docs/INSTALLER.md`，含静默安装参数（`--silent --dir=... --desktop --launch`）。
