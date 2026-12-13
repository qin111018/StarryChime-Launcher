// ============================================================================
// 文件说明 / File Overview
// ----------------------------------------------------------------------------
// 整合包自动安装：玩家机器上没有匹配实例时，启动器自己新建实例、装好
// Minecraft 与加载器，再由 ModSync 把客户端整合包文件补齐——玩家装完启动器
// 直接登录就能进服，不必手动挑版本、挑加载器、拖 mod。
//
// Auto pack provisioning: when no matching instance exists on the player's
// machine, the launcher creates one, installs Minecraft and the loader, then
// lets ModSync fill in the client pack files. Players can just sign in and play.
// ============================================================================

// 设计要点 / Design notes：
// 1. 只有「找不到匹配实例」时才动手，已有实例一律不碰（存档最要紧）。
//    It only acts when no matching instance exists; existing instances are
//    never touched (saves matter most).
// 2. 安装失败由 InstallNewGame 自己回滚目录，这里也不往配置里写半成品。
//    InstallNewGame rolls the directory back on failure, and nothing half-built
//    is written into the config here either.
// 3. 加载器构建版本可以写死（与服务器一致），也可以留空取最新。
//    The loader build may be pinned (matching the server) or left empty to take
//    the newest available.

namespace CMCLauncher;

// 自动安装的对外入口。
// Public entry point for automatic provisioning.
public static class AutoProvision
{
    static AutoInstallSettings Settings => ServerEdition.Current.AutoInstall;

    // 是否配置到可以执行的程度。
    // Whether the feature is configured enough to run.
    public static bool IsConfigured =>
        Settings.Enabled && !string.IsNullOrWhiteSpace(Settings.GameVersion);

    // 是否需要在启动器启动时就把环境准备好。
    // Whether the environment should be prepared at launcher startup.
    public static bool OnStartup => IsConfigured && Settings.OnStartup;

    // 生效的加载器类型。
    // The effective loader type.
    public static string Loader =>
        string.IsNullOrWhiteSpace(Settings.Loader)
            ? "neoforge"
            : Settings.Loader.Trim().ToLowerInvariant();

    // 找现成的匹配实例：版本与加载器都对得上就算命中，名字不参与判断。
    // Finds an existing matching instance: same game version and same loader —
    // the name is irrelevant.
    public static Instance? Find(Store store)
    {
        if (!IsConfigured)
            return null;
        var version = Settings.GameVersion;
        var loader = Loader;
        return store.Config.Instances.FirstOrDefault(instance =>
            string.Equals(instance.GameVersion, version, StringComparison.OrdinalIgnoreCase)
            && string.Equals(
                (instance.Loader ?? "").Trim(),
                loader,
                StringComparison.OrdinalIgnoreCase
            )
        );
    }

    // 确保存在一个可启动的实例：没有就建一个并补齐整合包文件，有就直接返回。
    // Ensures a launchable instance exists: creates and fills one when missing,
    // returns the existing one otherwise.
    public static async Task<Instance> Ensure(
        LauncherCore core,
        Store store,
        IProgress<(double Value, string Stage)>? progress,
        Action<string>? log,
        CancellationToken ct
    )
    {
        if (!IsConfigured)
            throw new InvalidOperationException("尚未配置自动安装整合包。");

        var existing = Find(store);
        if (existing != null)
        {
            // 已有实例也要把界面锁到它身上：玩家看到的就是整合包这一个。
            // Even an existing instance gets the UI locked onto it, so the pack
            // instance is the only one the player sees.
            await LockTo(store, existing);
            log?.Invoke(
                "已锁定整合包实例：" + existing.Name + "（" + existing.GameVersion + " · " + existing.Loader + "）"
            );
            // 从没同步过（没有状态文件）就当作首次准备，先拉一遍整合包，
            // 让玩家第一次点启动就是完整状态。
            // With no state file the pack was never synced, so run it once now
            // and the very first launch is already complete.
            var game = store.GameDirectory(existing);
            if (
                ModSync.IsConfigured
                && !File.Exists(Store.SafePath(game, ModSync.StateFileName))
            )
            {
                // 起点与 ModSync 的校验段起点一致，进度条不会先跳到 13% 再回落。
                // Matches ModSync's verify start so the bar never jumps back.
                progress?.Report((8, "同步整合包文件"));
                ModSync.AttachLog(log);
                await ModSync.Run(core, game, progress, ct);
            }
            return existing;
        }

        var gameVersion = Settings.GameVersion;
        var loader = Loader;
        var build = Settings.LoaderVersion;
        if (string.IsNullOrWhiteSpace(build))
        {
            progress?.Report((1, "查询加载器版本"));
            var builds = await core.LoaderBuilds(gameVersion, loader, ct);
            build =
                builds.FirstOrDefault()
                ?? throw new IOException(
                    $"Minecraft {gameVersion} 没有可用的 {loader} 加载器版本。"
                );
        }

        // NeoForge 的构建号本身就是 "21.1.268"；Forge 需要剥掉 "1.21.1-" 前缀。
        // NeoForge build ids look like "21.1.268"; Forge ids need the game
        // version prefix stripped for display.
        var loaderVersion =
            loader == "forge" && build.StartsWith(gameVersion + "-", StringComparison.Ordinal)
                ? build[(gameVersion.Length + 1)..]
                : build;

        var instance = new Instance
        {
            Name = string.IsNullOrWhiteSpace(Settings.InstanceName)
                ? ServerEdition.Current.LauncherName
                : Settings.InstanceName,
            GameVersion = gameVersion,
            Loader = loader,
            LoaderVersion = loaderVersion,
        };
        store.EnsureUniqueInstanceName(instance);
        log?.Invoke($"自动安装：Minecraft {gameVersion} · {loader} {loaderVersion}");

        progress?.Report((2, $"安装 Minecraft {gameVersion}"));
        await core.InstallNewGame(instance, build, ct);

        // 实例装好后才落进配置：失败时配置里不会留下影子实例。
        // The instance only enters the config once it is fully installed, so a
        // failure never leaves a phantom entry behind.
        store.Config.Instances.Add(instance);
        store.Config.SelectedInstanceId = instance.Id;
        await store.Save();
        await LockTo(store, instance);
        log?.Invoke("游戏环境已装好：" + instance.Name);

        if (ModSync.IsConfigured)
        {
            // 同上：交给 ModSync 接管进度，不从 13% 起跳。
            // Same as above: hand the bar to ModSync without a jump to 13%.
            progress?.Report((8, "同步整合包文件"));
            ModSync.AttachLog(log);
            await ModSync.Run(core, store.GameDirectory(instance), progress, ct);
        }
        log?.Invoke("整合包已就绪，可直接启动游戏。");
        return instance;
    }

    // 把界面锁到整合包实例：选中它，并把其它实例收进「隐藏」——列表与选择器
    // 里就只剩整合包这一个，玩家不会点错版本。文件与存档原样保留，
    // 想找回时在实例库的「隐藏实例」筛选中可以随时取消隐藏。
    // Locks the UI onto the pack instance: selects it and hides every other
    // instance from the list. Files and saves are untouched; they can be
    // restored from the "hidden instances" filter later.
    public static async Task LockTo(Store store, Instance keep)
    {
        if (keep.HiddenFromInstanceList)
            await store.SetInstanceListHidden(keep, false);
        store.Config.SelectedInstanceId = keep.Id;
        var others = store.Config.Instances.Where(instance =>
            !string.Equals(instance.Id, keep.Id, StringComparison.Ordinal)
            && !instance.HiddenFromInstanceList
        );
        foreach (var instance in others.ToArray())
            await store.SetInstanceListHidden(instance, true);
        await store.Save();
    }
}
