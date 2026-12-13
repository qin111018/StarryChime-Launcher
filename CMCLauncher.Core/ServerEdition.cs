// ============================================================================
// 文件说明 / File Overview
// ----------------------------------------------------------------------------
// 服务器定制版配置：从可执行文件旁的 server-edition.json 读取品牌信息、
// 预置服务器、功能开关与更新通道，供 WinUI 与 Avalonia 两套前端共用。
//
// Server-edition configuration: reads branding, the preset server, feature
// toggles, and the update channel from server-edition.json beside the
// executable, shared by the WinUI and Avalonia front-ends.
// ============================================================================

// 设计要点 / Design notes：
// 1. 所有定制项集中在一个 JSON 里，换服、换名字不需要改代码。
//    Every customization lives in one JSON file; rebranding needs no code edits.
// 2. 文件缺失或格式错误时回退到上游默认值，启动器永远能启动。
//    A missing or malformed file falls back to upstream defaults; the launcher
//    must always start.
// 3. 不修改任何承重逻辑（下载、认证、启动参数），只做展示与默认值的覆盖。
//    No load-bearing logic (downloads, auth, launch arguments) is altered;
//    only presentation and defaults are overridden.

using System.Text.Json;

namespace CMCLauncher;

// 整合包自动安装的可调参数。玩家机器上没有现成实例时，启动器自己把
// Minecraft + 加载器装好，再由 ModSync 把整合包文件补齐。
// Tunables for the automatic pack install. When the player has no matching
// instance, the launcher installs Minecraft + the loader itself and lets
// ModSync fill in the pack files.
public sealed class AutoInstallSettings
{
    // 总开关。关闭后启动器不会自动建实例。
    // Master switch; when off no instance is created automatically.
    public bool Enabled { get; set; }

    // 是否在启动器启动时（而非玩家点击时）就自动准备环境。
    // Whether to prepare the environment at launcher startup instead of on click.
    public bool OnStartup { get; set; } = true;

    // 目标 Minecraft 版本，如 "1.21.1"。
    // Target Minecraft version, e.g. "1.21.1".
    public string GameVersion { get; set; } = "";

    // 加载器类型：vanilla / fabric / forge / neoforge / optifine。
    // Loader type.
    public string Loader { get; set; } = "neoforge";

    // 加载器构建版本；留空则自动取该版本可用的最新构建。
    // 服务端用哪个构建，这里最好写死同一个，避免版本漂移。
    // Loader build; empty picks the newest build available for that version.
    // Pinning the same build the server runs avoids drift.
    public string LoaderVersion { get; set; } = "";

    // 自动创建的实例名，留空则用启动器名。
    // Name of the auto-created instance; empty uses the launcher name.
    public string InstanceName { get; set; } = "";
}

// 首次启动引导卡的文案与行为。
// Wording and behavior of the first-run guide card.
public sealed class FirstRunGuideSettings
{
    public const string DefaultMessage =
        "输入你进服要用的游戏昵称（3–16 位字母、数字或下划线）。"
        + "服务器使用离线验证，不需要正版账号。"
        + "启动器会自动装好整合包并对齐模组，之后点「启动游戏」就能直接进服。";

    // 总开关：关闭后不弹引导卡，玩家自己去账号页加号。
    // Master switch; off means no guide card — the player adds an account manually.
    public bool Enabled { get; set; } = true;

    public string Title { get; set; } = "欢迎加入服务器";
    public string Message { get; set; } = DefaultMessage;
    public string PrimaryText { get; set; } = "开始准备";
    public string SkipText { get; set; } = "稍后再说";

    // 昵称输入框的预填名，留空则不预填。
    // Pre-filled player name; empty leaves the box blank.
    public string DefaultName { get; set; } = "";

    // 只看离线身份：跳过上游「大陆环境/正版账号」门槛，进服只走离线验证。
    // Offline-only mode: bypasses the upstream mainland/verified-account gate
    // so an offline identity is always usable.
    public bool OfflineOnly { get; set; } = true;
}

// 服务器定制版的全部可调参数。缺省值即上游 CMCLauncher 的行为。
// Every tunable of the server edition. Defaults reproduce upstream behavior.
public sealed class ServerEditionConfig
{
    // 启动器显示名：窗口标题、关于页标题、日志前缀。
    // Display name used by window titles, the about page, and log prefixes.
    public string LauncherName { get; set; } = "CMCLauncher";

    // 首页/关于页的一句话标语，留空则用内置文案。
    // One-line tagline for the home and about pages; empty keeps the built-in text.
    public string Tagline { get; set; } = "";

    // 自定义 LOGO 文件名。支持绝对路径，或相对 assets/ 的文件名；留空沿用内置图标。
    // Custom logo file: an absolute path, or a name relative to assets/; empty
    // keeps the bundled icon.
    public string LogoFile { get; set; } = "";

    // 窗口/任务栏图标文件（.ico）。规则与 LogoFile 相同；留空沿用内置图标。
    // Window and taskbar icon file (.ico), resolved the same way as LogoFile;
    // empty keeps the bundled icon.
    public string IconFile { get; set; } = "";

    // 预置服务器：显示名与地址（host:port）。地址为空表示不预置。
    // Preset server: display name and address (host:port). An empty address
    // disables presetting.
    public string ServerName { get; set; } = "";
    public string ServerAddress { get; set; } = "";

    // 是否在首次启动时把预置服务器写入每个实例的 servers.dat。
    // Whether to write the preset server into every instance's servers.dat on
    // first run.
    public bool PresetServerOnFirstRun { get; set; } = true;

    // 账号入口开关。关闭后界面不再展示对应登录方式，已存账号仍可正常使用。
    // Account entry toggles. Disabling hides the sign-in method from the UI;
    // already-stored accounts keep working.
    public bool AllowMicrosoftLogin { get; set; } = true;
    public bool AllowOfflineLogin { get; set; } = true;
    public bool AllowExternalAuth { get; set; } = true;

    // 需要隐藏的侧栏路由（可填 WinUI 或 Avalonia 任一路由，如 "modpack"、"mod"、"toolbox"）。
    // Sidebar routes to hide; either front-end's route key works.
    public List<string> HiddenNavRoutes { get; set; } = [];

    // 启动器更新仓库（owner/name）。留空或保持默认即跟随上游 CMCLauncher。
    // Update repository (owner/name). Empty or default keeps following upstream.
    public string UpdateRepository { get; set; } = "CMCLauncher-Dev/CMCLauncher";

    // 整合包直链：首次启动自动下载并导入。留空表示不自动安装。
    // Modpack direct URL: downloaded and imported on first run. Empty disables
    // the automatic install.
    public string ModpackUrl { get; set; } = "";

    // 首次启动的默认游戏版本与内存（MB），0 表示不覆盖。
    // First-run default game version and memory (MB); 0 means "do not override".
    public string DefaultGameVersion { get; set; } = "";
    public int DefaultMemoryMb { get; set; }

    // 首次启动附加的 JVM 参数（如 "-XX:+UseG1GC"）。
    // Extra JVM arguments applied on first run.
    public string DefaultJvmArgs { get; set; } = "";

    // 游戏窗口标题；留空沿用游戏默认。
    // In-game window title; empty keeps the game default.
    public string GameWindowTitle { get; set; } = "";

    // 首页备注/公告文本。
    // Home note or announcement text.
    public string HomeNote { get; set; } = "";

    // 模组自动同步：启动前把客户端整合包文件补齐到实例目录。
    // Mod sync: fills the instance directory with client pack files before launch.
    public ModSyncSettings ModSync { get; set; } = new();

    // 整合包自动安装：没有匹配实例时自动建号装好。
    // Auto pack install: build a ready-to-launch instance when none matches.
    public AutoInstallSettings AutoInstall { get; set; } = new();

    // 首次启动引导：没有账号时弹一张卡，让玩家先取个名字（离线身份），
    // 顺便说明「整合包会自动装好」。
    // First-run guide: shown while no account exists, so the player picks a
    // name (offline identity) and learns that the pack installs itself.
    public FirstRunGuideSettings FirstRunGuide { get; set; } = new();

    // 是否已应用任何可见的定制（用于在界面上决定是否隐藏上游署名入口）。
    // Whether any visible customization is applied (used to decide whether the
    // upstream branding surfaces should still be shown).
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsCustomized =>
        !string.Equals(LauncherName, "CMCLauncher", StringComparison.Ordinal)
        || !string.IsNullOrWhiteSpace(ServerAddress)
        || HiddenNavRoutes.Count > 0;

    // 是否配置了可用的预置服务器。
    // Whether a usable preset server is configured.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasPresetServer =>
        PresetServerOnFirstRun && !string.IsNullOrWhiteSpace(ServerAddress);
}

// 定制配置的加载与全局访问点。
// Loader and global access point for the server-edition configuration.
public static class ServerEdition
{
    public const string FileName = "server-edition.json";

    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    static ServerEditionConfig? current;

    // 当前生效的配置。首次访问时加载，之后复用缓存。
    // The active configuration: loaded on first access, then cached.
    public static ServerEditionConfig Current => current ??= Load();

    // 配置文件路径：优先环境变量（便于测试），否则取可执行文件旁。
    // Configuration path: the environment variable first (for tests), otherwise
    // beside the executable.
    public static string Path_ =>
        Environment.GetEnvironmentVariable("CMC_SERVER_EDITION") is { Length: > 0 } custom
            ? custom
            : System.IO.Path.Combine(AppContext.BaseDirectory, FileName);

    // 读取配置；文件缺失、不可读或格式错误时一律回退到默认值，绝不让启动器因此失败。
    // Reads the configuration; missing, unreadable, or malformed files fall back
    // to defaults so the launcher never fails because of this file.
    static ServerEditionConfig Load()
    {
        try
        {
            var file = Path_;
            if (!File.Exists(file))
                return new();
            var json = File.ReadAllText(file);
            var loaded = JsonSerializer.Deserialize<ServerEditionConfig>(json, Options);
            if (loaded == null)
                return new();
            loaded.HiddenNavRoutes ??= [];
            // 空字符串的仓库名会让更新检查拼出非法 URL，统一回落。
            // An empty repository would produce an invalid URL, so fall back.
            loaded.UpdateRepository =
                string.IsNullOrWhiteSpace(loaded.UpdateRepository)
                    ? "CMCLauncher-Dev/CMCLauncher"
                    : loaded.UpdateRepository.Trim().Trim('/');
            loaded.LauncherName = string.IsNullOrWhiteSpace(loaded.LauncherName)
                ? "CMCLauncher"
                : loaded.LauncherName.Trim();
            loaded.ServerAddress = loaded.ServerAddress?.Trim() ?? "";
            loaded.ServerName =
                string.IsNullOrWhiteSpace(loaded.ServerName) ? loaded.LauncherName : loaded.ServerName.Trim();
            // 自动安装段同样做一次兜底规范化：缺字段时保持关闭而不是猜一个版本。
            // The auto-install block is normalized too: missing fields keep it off
            // rather than guessing a game version.
            loaded.AutoInstall ??= new();
            loaded.AutoInstall.GameVersion = loaded.AutoInstall.GameVersion?.Trim() ?? "";
            loaded.AutoInstall.Loader = string.IsNullOrWhiteSpace(loaded.AutoInstall.Loader)
                ? "neoforge"
                : loaded.AutoInstall.Loader.Trim().ToLowerInvariant();
            loaded.AutoInstall.LoaderVersion = loaded.AutoInstall.LoaderVersion?.Trim() ?? "";
            loaded.AutoInstall.InstanceName = loaded.AutoInstall.InstanceName?.Trim() ?? "";
            // 引导文案留空时用内置的一套，避免弹出一张没字的空卡。
            // Empty guide wording falls back to the built-in copy.
            loaded.FirstRunGuide ??= new();
            loaded.FirstRunGuide.Title = string.IsNullOrWhiteSpace(loaded.FirstRunGuide.Title)
                ? "欢迎加入服务器"
                : loaded.FirstRunGuide.Title.Trim();
            loaded.FirstRunGuide.Message = string.IsNullOrWhiteSpace(loaded.FirstRunGuide.Message)
                ? FirstRunGuideSettings.DefaultMessage
                : loaded.FirstRunGuide.Message.Trim();
            loaded.FirstRunGuide.PrimaryText = string.IsNullOrWhiteSpace(loaded.FirstRunGuide.PrimaryText)
                ? "开始准备"
                : loaded.FirstRunGuide.PrimaryText.Trim();
            loaded.FirstRunGuide.SkipText = string.IsNullOrWhiteSpace(loaded.FirstRunGuide.SkipText)
                ? "稍后再说"
                : loaded.FirstRunGuide.SkipText.Trim();
            loaded.FirstRunGuide.DefaultName = loaded.FirstRunGuide.DefaultName?.Trim() ?? "";
            return loaded;
        }
        catch
        {
            return new();
        }
    }

    // 控制某个路由是否被隐藏；同时接受 WinUI 与 Avalonia 的两种路由写法。
    // Whether a route is hidden; accepts either front-end's route spelling.
    public static bool IsRouteHidden(string route)
    {
        var hidden = Current.HiddenNavRoutes;
        if (hidden.Count == 0)
            return false;
        foreach (var item in hidden)
        {
            if (string.Equals(item, route, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    // 解析 LOGO 的实际路径：绝对路径直接使用，否则在 assets/ 下查找；不存在则返回 null。
    // Resolves the logo path: absolute paths are used as-is, other names are
    // looked up under assets/; returns null when nothing is found.
    public static string? LogoPath()
    {
        var name = Current.LogoFile;
        if (string.IsNullOrWhiteSpace(name))
            return null;
        if (System.IO.Path.IsPathRooted(name))
            return File.Exists(name) ? name : null;
        var candidate = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", name);
        return File.Exists(candidate) ? candidate : null;
    }

    // 解析图标文件路径，规则与 LogoPath 一致；未配置或不存在时返回 null。
    // Resolves the icon file path with the same rules as LogoPath; null when
    // unset or missing.
    public static string? IconPath()
    {
        var name = Current.IconFile;
        if (string.IsNullOrWhiteSpace(name))
            return null;
        if (System.IO.Path.IsPathRooted(name))
            return File.Exists(name) ? name : null;
        var candidate = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", name);
        return File.Exists(candidate) ? candidate : null;
    }

    // 在测试或热重载场景下丢弃缓存。
    // Drops the cache for tests or hot reload.
    public static void Reset() => current = null;
}
