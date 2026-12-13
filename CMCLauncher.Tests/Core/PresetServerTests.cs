// ============================================================================
// 文件说明 / File Overview
// ----------------------------------------------------------------------------
// 预置服务器测试：验证 servers.dat 的写入、去重、追加与损坏文件保护。
//
// Preset server tests: verify writing, de-duplication, appending, and
// protection of an unreadable servers.dat.
// ============================================================================

using CMCLauncher;

static class PresetServerTests
{
    public static void Run(string root, Action<bool, string> check)
    {
        Directory.CreateDirectory(root);

        // 1. 空目录首次写入：生成 servers.dat，条目可被读取回来。
        // First write into an empty directory: the entry round-trips through Read.
        var fresh = Path.Combine(root, "fresh");
        Directory.CreateDirectory(fresh);
        var written = SavedServers.Ensure(fresh, "星辰大陆", "play.example.com:25565");
        var servers = SavedServers.Read(fresh);
        check(written, "preset server is written into an empty servers.dat");
        check(
            servers.Count == 1
                && servers[0].Name == "星辰大陆"
                && servers[0].Address == "play.example.com:25565",
            "the written entry keeps its name and address"
        );

        // 2. 重复写入同一地址必须幂等：文件不改写，条目数不变。
        // Re-applying the same address is idempotent: no rewrite, no duplicate.
        var again = SavedServers.Ensure(fresh, "星辰大陆", "play.example.com:25565");
        check(!again, "re-applying the same address leaves the file untouched");
        check(SavedServers.Read(fresh).Count == 1, "no duplicate entry is added");

        // 3. 新地址追加到已有列表，原有条目与顺序保持不变。
        // A new address is appended while existing entries and order survive.
        var appended = SavedServers.Ensure(fresh, "二区", "mc2.example.com:25566");
        var merged = SavedServers.Read(fresh);
        check(appended, "a different address is appended");
        check(
            merged.Count == 2
                && merged[0].Address == "play.example.com:25565"
                && merged[1].Address == "mc2.example.com:25566",
            "existing entries keep their order when appending"
        );

        // 4. 地址大小写不同视为同一服务器，避免列表里出现重复项。
        // Addresses differing only in case are the same server, not a duplicate.
        check(
            !SavedServers.Ensure(fresh, "星辰大陆", "PLAY.EXAMPLE.COM:25565"),
            "address matching ignores case"
        );

        // 5. 首次改写会留下一次性备份，便于玩家找回原始列表。
        // The first rewrite leaves a one-shot backup so the original list is recoverable.
        check(
            File.Exists(Path.Combine(fresh, "servers.dat.bak")),
            "the original servers.dat is backed up once"
        );

        // 6. 损坏的 servers.dat 绝不覆盖：宁可不加，也不能毁掉玩家的服务器列表。
        // A malformed servers.dat is never overwritten: skipping the entry is
        // preferable to destroying the player's server list.
        var broken = Path.Combine(root, "broken");
        Directory.CreateDirectory(broken);
        var brokenFile = Path.Combine(broken, "servers.dat");
        File.WriteAllBytes(brokenFile, "not a server list"u8.ToArray());
        var accepted = SavedServers.Ensure(broken, "星辰大陆", "play.example.com:25565");
        check(!accepted, "an unreadable servers.dat is left alone");
        check(
            File.ReadAllText(brokenFile) == "not a server list",
            "the unreadable file keeps its original bytes"
        );

        // 7. 空地址表示不预置，任何情况下都不应产生文件。
        // An empty address means "no preset" and must never create a file.
        var empty = Path.Combine(root, "empty");
        Directory.CreateDirectory(empty);
        check(
            !SavedServers.Ensure(empty, "星辰大陆", "   "),
            "a blank address writes nothing"
        );
        check(
            !File.Exists(Path.Combine(empty, "servers.dat")),
            "no servers.dat is created for a blank address"
        );
    }
}
