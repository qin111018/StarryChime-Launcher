// ============================================================================
// 文件说明 / File Overview
// ----------------------------------------------------------------------------
// 同步进度映射测试：玩家报的「同步模组时进度条不动」，根因是下载段只占总进度的
// 11%→14%。这里把映射钉死，防止哪天又改回一条几乎不动的窄区间。
//
// Sync progress mapping tests: the "frozen bar while syncing" bug came from the
// download stage occupying only 11→14% of the overall bar. These assertions pin
// the mapping so it cannot silently regress to a nearly flat band.
// ============================================================================

using CMCLauncher;

static class ModSyncProgressTests
{
    public static void Run(Action<bool, string> check)
    {
        var start = ModSync.SyncPercent(0, 4827);
        var quarter = ModSync.SyncPercent(1207, 4827);
        var twoThirds = ModSync.SyncPercent(3176, 4827);
        var final = ModSync.SyncPercent(4827, 4827);

        check(start < 25, "an idle sync sits near the start of the bar");
        check(
            final > 95,
            "a finished sync fills the bar instead of leaving it at ~14%"
        );
        check(
            quarter > start + 10 && twoThirds > quarter + 20,
            "progress advances with the file count instead of crawling"
        );
        // 3176/4827 ≈ 66%，落在 20%→96% 区间的 70% 附近。
        // 66% of the files should land around 70% of the bar.
        check(
            twoThirds is > 65 and < 75,
            "two thirds of the files map to roughly two thirds of the bar"
        );
        check(
            ModSync.SyncPercent(6000, 4827) <= 96.0001,
            "an over-count never pushes the bar past the download band"
        );
        check(
            Math.Abs(ModSync.SyncPercent(5, 0) - ModSync.SyncPercent(0, 1)) < 25,
            "an empty manifest does not produce a wild percentage"
        );
    }
}
