// ============================================================================
// 文件说明 / File Overview
// ----------------------------------------------------------------------------
// 模组同步的真实网络验证：默认跳过，仅在设置 CMC_SYNC_LIVE=1 时执行。
//
// 它验证四件事，缺一不可：
//   1. 指纹白名单能放行自签证书的分发源（否则玩家拉不到模组）；
//   2. 完整同步能把清单内文件全部落地，且哈希一致；
//   3. 第二次运行必须零下载、全部跳过（幂等，不反复吃流量）；
//   4. 错误的指纹必须被拒绝（证明指纹是有效门禁，而不是摆设）。
//
// Live network verification for mod syncing: skipped by default, runs only
// when CMC_SYNC_LIVE=1. It proves the certificate pin admits our self-signed
// mirror, a full sync lands every listed file with matching hashes, a second
// run downloads nothing, and a wrong pin is actually rejected.
// ============================================================================

using System.Security.Cryptography;
using System.Text.Json.Nodes;
using CMCLauncher;

static class ModSyncLiveTests
{
    // 分发源与指纹由环境变量传入，避免把测试写死在某个服务器上。
    // Mirror and pin come from the environment so the test is not tied to one host.
    const string LiveFlag = "CMC_SYNC_LIVE";
    const string MirrorManifest = "CMC_SYNC_MANIFEST";
    const string MirrorBase = "CMC_SYNC_BASE";
    const string MirrorPin = "CMC_SYNC_PIN";

    public static async Task RunAsync(string root, Action<bool, string> check)
    {
        if (Environment.GetEnvironmentVariable(LiveFlag) != "1")
        {
            Console.WriteLine("SKIP mod sync live tests (set CMC_SYNC_LIVE=1 to run)");
            return;
        }

        var manifestUrl = Environment.GetEnvironmentVariable(MirrorManifest) ?? "";
        var baseUrl = Environment.GetEnvironmentVariable(MirrorBase) ?? "";
        var pin = Environment.GetEnvironmentVariable(MirrorPin) ?? "";
        if (manifestUrl.Length == 0 || baseUrl.Length == 0 || pin.Length == 0)
        {
            Console.WriteLine("SKIP mod sync live tests (mirror variables not set)");
            return;
        }

        Directory.CreateDirectory(root);
        var configPath = Path.Combine(root, "server-edition.json");
        var game = Path.Combine(root, "game");
        Directory.CreateDirectory(game);

        // 用一份独立配置启动，打包与默认值都走真实路径。
        // Runs against a dedicated config so the real loading path is exercised.
        void WriteConfig(string trustedPin)
        {
            var config = new JsonObject
            {
                ["launcherName"] = "Sync Test",
                ["modSync"] = new JsonObject
                {
                    ["enabled"] = true,
                    ["manifestUrl"] = manifestUrl,
                    ["baseUrl"] = baseUrl,
                    ["trustedCertSha256"] = trustedPin,
                    ["removeExtra"] = false,
                    ["concurrency"] = 8,
                    ["timeoutSeconds"] = 30,
                },
            };
            File.WriteAllText(configPath, config.ToJsonString());
            ServerEdition.Reset();
        }

        Environment.SetEnvironmentVariable("CMC_SERVER_EDITION", configPath);

        // --- 1. 正确指纹：应当放行并完成全量同步 ---
        // Correct pin: the mirror must be reachable and the sync must complete.
        WriteConfig(pin);
        var store = new Store(Path.Combine(root, "profile"));
        using (var core = new LauncherCore(store))
        using (var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(20)))
        {
            // 同步引擎不打印，日志走事件；接出来才能在失败时看到具体原因。
            // The engine reports through an event; subscribe so failures are visible.
            core.Log += line => Console.WriteLine("SYNC " + line);
            var report = await ModSync.Run(core, game, null, timeout.Token);
            check(report.Error == null, "pinned mirror is reachable: " + (report.Error ?? "ok"));
            check(report.Total > 1000, $"manifest lists {report.Total} files");
            check(
                report.Failed == 0 && report.Downloaded == report.Total,
                $"first run downloads everything ({report.Downloaded}/{report.Total}, failed {report.Failed})"
            );

            // 抽样核对磁盘上的哈希与清单一致，证明落地的字节是真货。
            // Spot-check hashes on disk against the manifest.
            var manifestText = await core.Http.GetStringAsync(manifestUrl, timeout.Token);
            File.WriteAllText(Path.Combine(root, "manifest.json"), manifestText);
            var manifest = JsonNode.Parse(manifestText);
            var sample = manifest!["files"]!
                .AsArray()
                .Where(node => node!["path"]!.GetValue<string>().StartsWith("mods/", StringComparison.Ordinal))
                .Take(5)
                .ToList();
            check(sample.Count > 0, "manifest contains mods/ entries to spot-check");
            foreach (var node in sample)
            {
                var relative = node!["path"]!.GetValue<string>();
                var expected = node["sha256"]!.GetValue<string>();
                var target = Path.Combine(game, relative.Replace('/', Path.DirectorySeparatorChar));
                check(File.Exists(target), "downloaded: " + relative);
                await using var stream = File.OpenRead(target);
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream));
                check(
                    string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase),
                    "sha256 matches manifest: " + relative
                );
            }

            // --- 2. 幂等：第二次运行不得重新下载 ---
            // Idempotency: a second run must download nothing.
            var second = await ModSync.Run(core, game, null, timeout.Token);
            check(second.Error == null, "second run completes: " + (second.Error ?? "ok"));
            check(
                second.Downloaded == 0 && second.Skipped == second.Total,
                $"second run skips everything ({second.Skipped}/{second.Total} skipped, {second.Downloaded} downloaded)"
            );
        }

        // --- 3. 错误指纹：必须被拒绝 ---
        // Wrong pin: the connection must be refused, proving the pin is enforced.
        WriteConfig(new string('0', 64));
        var blockedStore = new Store(Path.Combine(root, "profile-blocked"));
        using (var blockedCore = new LauncherCore(blockedStore))
        using (var blockedTimeout = new CancellationTokenSource(TimeSpan.FromMinutes(2)))
        {
            var rejected = await ModSync.Run(
                blockedCore,
                Path.Combine(root, "game-blocked"),
                null,
                blockedTimeout.Token
            );
            check(rejected.Error != null, "a wrong pin is rejected: " + (rejected.Error ?? "NOT REJECTED"));
        }

        // 还原：避免影响后续测试读取的配置。
        // Restore so later tests are unaffected.
        Environment.SetEnvironmentVariable("CMC_SERVER_EDITION", null);
        ServerEdition.Reset();
    }
}
