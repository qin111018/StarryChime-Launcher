// ============================================================================
// 文件说明 / File Overview
// ----------------------------------------------------------------------------
// 首次启动引导测试：只验配置层——文案兜底、开关默认值、离线优先标志。
// 弹卡本身属于界面，交给实机截图验证。
//
// First-run guide tests: configuration layer only — wording fallbacks, default
// switches, and the offline-only flag. The card itself is a UI concern verified
// by an actual screenshot run.
// ============================================================================

using CMCLauncher;

static class FirstRunGuideTests
{
    public static void Run(string root, Action<bool, string> check)
    {
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "server-edition.json");

        var previous = Environment.GetEnvironmentVariable("CMC_SERVER_EDITION");
        Environment.SetEnvironmentVariable("CMC_SERVER_EDITION", file);
        try
        {
            // 缺段时用内置文案，不能弹出一张没字的空卡。
            // A missing block falls back to the built-in wording, never an empty card.
            File.WriteAllText(file, """{ "launcherName": "星空长鸣启动器" }""");
            ServerEdition.Reset();
            var fallback = ServerEdition.Current.FirstRunGuide;
            check(fallback.Enabled, "the first-run guide is enabled by default");
            check(fallback.OfflineOnly, "offline identities are allowed by default");
            check(
                fallback.Title.Length > 0
                    && fallback.Message.Length > 0
                    && fallback.PrimaryText.Length > 0
                    && fallback.SkipText.Length > 0,
                "empty guide wording falls back to built-in copy"
            );

            // 自定义文案原样保留，空白字段单独兜底。
            // Custom wording is preserved; only blank fields fall back.
            File.WriteAllText(
                file,
                """
                {
                  "firstRunGuide": {
                    "enabled": true,
                    "title": "  来取个名字  ",
                    "message": "服务器离线验证。",
                    "primaryText": "  ",
                    "skipText": "以后再说",
                    "defaultName": "  Player  ",
                    "offlineOnly": false
                  }
                }
                """
            );
            ServerEdition.Reset();
            var custom = ServerEdition.Current.FirstRunGuide;
            check(custom.Title == "来取个名字", "the guide title is trimmed and kept");
            check(custom.Message == "服务器离线验证。", "the guide message is kept as configured");
            check(custom.PrimaryText == "开始准备", "a blank primary label falls back");
            check(custom.SkipText == "以后再说", "a configured skip label is kept");
            check(custom.DefaultName == "Player", "the default name is trimmed");
            check(!custom.OfflineOnly, "offlineOnly=false restores the upstream gate");

            // 关掉开关就不再弹卡。
            // Turning the switch off stops the card entirely.
            File.WriteAllText(file, """{ "firstRunGuide": { "enabled": false } }""");
            ServerEdition.Reset();
            check(!ServerEdition.Current.FirstRunGuide.Enabled, "the guide can be switched off");
        }
        finally
        {
            Environment.SetEnvironmentVariable("CMC_SERVER_EDITION", previous);
            ServerEdition.Reset();
        }
    }
}
