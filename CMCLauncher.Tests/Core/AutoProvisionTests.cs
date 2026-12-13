// ============================================================================
// 文件说明 / File Overview
// ----------------------------------------------------------------------------
// 自动安装整合包测试：验证配置解析、实例匹配（版本 + 加载器）以及
// 「已有实例就不再动手」的短路行为。
//
// Auto-provision tests: verify config parsing, instance matching (version +
// loader), and the short-circuit when a matching instance already exists.
// ============================================================================

using CMCLauncher;

static class AutoProvisionTests
{
    public static void Run(string root, Action<bool, string> check)
    {
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "server-edition.json");
        File.WriteAllText(
            file,
            """
            {
              "launcherName": "星空长鸣启动器",
              "autoInstall": {
                "enabled": true,
                "onStartup": false,
                "gameVersion": "1.21.1",
                "loader": "NeoForge",
                "loaderVersion": "21.1.268",
                "instanceName": "星空长鸣"
              }
            }
            """
        );

        var previous = Environment.GetEnvironmentVariable("CMC_SERVER_EDITION");
        Environment.SetEnvironmentVariable("CMC_SERVER_EDITION", file);
        ServerEdition.Reset();
        try
        {
            check(AutoProvision.IsConfigured, "auto install is configured from JSON");
            check(
                AutoProvision.Loader == "neoforge",
                "the loader name is normalized to lowercase"
            );
            check(!AutoProvision.OnStartup, "onStartup=false keeps startup provisioning off");

            var store = new Store(Path.Combine(root, "store"));
            check(AutoProvision.Find(store) == null, "an empty profile has no matching instance");

            // 版本不同、加载器不同都不算命中——只有两者都对上才算。
            // A different version or a different loader never matches; both must agree.
            store.Config.Instances.Add(
                new Instance
                {
                    Name = "旧版本",
                    GameVersion = "1.20.1",
                    Loader = "neoforge",
                }
            );
            store.Config.Instances.Add(
                new Instance
                {
                    Name = "原版",
                    GameVersion = "1.21.1",
                    Loader = "vanilla",
                }
            );
            check(
                AutoProvision.Find(store) == null,
                "instances with a different version or loader are ignored"
            );

            var match = new Instance
            {
                Name = "星空长鸣",
                GameVersion = "1.21.1",
                Loader = "NeoForge",
            };
            store.Config.Instances.Add(match);
            check(
                ReferenceEquals(AutoProvision.Find(store), match),
                "the matching instance is found regardless of case and name"
            );

            // 锁定：选中切到整合包实例，其它实例收进隐藏，文件一律不动。
            // Locking points the selection at the pack instance and hides the
            // rest from the list without touching any files.
            AutoProvision.LockTo(store, match).GetAwaiter().GetResult();
            check(
                store.Config.SelectedInstanceId == match.Id,
                "locking selects the pack instance"
            );
            check(
                store
                    .Config.Instances.Where(i => i.Id != match.Id)
                    .All(i => i.HiddenFromInstanceList),
                "locking hides every other instance from the list"
            );
            check(!match.HiddenFromInstanceList, "the pack instance itself stays visible");
            check(
                AutoProvision.Find(store) is { } stillMatched && stillMatched.Id == match.Id,
                "hiding instances never affects which one matches"
            );

            // 关闭开关后一律不动手。
            // With the switch off, nothing is configured at all.
            File.WriteAllText(file, """{ "autoInstall": { "enabled": false, "gameVersion": "1.21.1" } }""");
            ServerEdition.Reset();
            check(!AutoProvision.IsConfigured, "disabling auto install turns the feature off");
            check(AutoProvision.Find(store) == null, "a disabled feature never matches an instance");
        }
        finally
        {
            Environment.SetEnvironmentVariable("CMC_SERVER_EDITION", previous);
            ServerEdition.Reset();
        }
    }
}
