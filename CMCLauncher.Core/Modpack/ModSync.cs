// ============================================================================
// 文件说明 / File Overview
// ----------------------------------------------------------------------------
// 模组自动同步：启动游戏前，从自有分发源拉一份清单，把客户端整合包文件补齐到
// 实例目录。支持增量（只下载缺失/哈希不符的文件），失败永不阻断游戏启动。
//
// Mod sync: before launching, fetch a manifest from our own distribution mirror
// and fill the instance directory with the client pack files. Incremental by
// design (only missing or hash-mismatched files are downloaded); failures never
// block the game launch.
// ============================================================================

// 设计要点 / Design notes：
// 1. 只写清单内列出的路径，且都经过 Store.SafePath 校验，杜绝路径穿越。
//    Only paths listed in the manifest are written, always through
//    Store.SafePath, which rules out path traversal.
// 2. 不碰 automodpack/ 目录 —— 服务端模组由 AutoModpack 在连服时自己同步。
//    The automodpack/ directory is never touched: server mods are synced by
//    AutoModpack itself when connecting.
// 3. 多余的本地模组默认只统计不处理（RemoveExtra=false），在日志里点名。
//    Extra local mods are only counted and logged unless RemoveExtra=true.
// 4. 任何异常都在内部吞掉并写日志，绝不向上抛到启动流程。
//    Every exception is swallowed here and logged; nothing propagates to the
//    launch pipeline.

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace CMCLauncher;

// 模组同步的可调参数。
// Tunables for mod syncing.
public sealed class ModSyncSettings
{
    // 总开关。关闭后启动器不会访问分发源。
    // Master switch; when off the launcher never contacts the mirror.
    public bool Enabled { get; set; }

    // 清单地址，形如 https://host/pack/sync-manifest.json
    // Manifest URL, e.g. https://host/pack/sync-manifest.json
    public string ManifestUrl { get; set; } = "";

    // 文件基址，清单里的相对路径会拼接在其后；留空则用清单内的 baseUrl。
    // File base URL; manifest paths are appended to it. Empty means "use the
    // baseUrl recorded inside the manifest".
    public string BaseUrl { get; set; } = "";

    // 是否把清单外、且位于 mods/ 的本地 JAR 移入 mods_disabled/。
    // Whether to move local JARs under mods/ that the manifest does not list
    // into mods_disabled/. False = detect and log only.
    public bool RemoveExtra { get; set; }

    // 并发下载数。
    // Download concurrency.
    public int Concurrency { get; set; } = 8;

    // 清单请求超时（秒）。服务器抽风时不要让玩家干等。
    // Manifest request timeout in seconds.
    public int TimeoutSeconds { get; set; } = 20;

    // 分发源的自签证书 SHA-256 指纹（可逗号分隔多个）。
    // 仅当叶子证书指纹与之完全一致时才放行该连接——比域名匹配更严格，
    // 且不会让启动器在其他站点上放宽 TLS 校验。
    // Self-signed certificate SHA-256 fingerprint(s) of the distribution mirror.
    // A connection is only allowed when the leaf certificate matches a pin
    // exactly — stricter than host matching, and it never loosens TLS checks
    // for any other host.
    public string TrustedCertSha256 { get; set; } = "";
}

// 一次同步的结果摘要。
// Summary of one sync run.
public sealed record ModSyncReport(
    int Total,           // 清单文件总数 / files in the manifest
    int Downloaded,      // 本次下载（含覆盖）/ downloaded (including replaced)
    int Skipped,         // 已存在且一致 / already present and identical
    int Failed,          // 下载失败 / failed downloads
    int Extra,           // 清单外的 mods/*.jar 数量 / extra local mod JARs
    string? Error        // 整体失败原因（null 表示正常）/ top-level failure, null if fine
)
{
    public bool Ok => Error == null && Failed == 0;
}

// 同步引擎本体。
// The sync engine itself.
public static class ModSync
{
    // 记录上次同步状态，便于诊断（不参与决策）。
    // 公开给前端判断「该实例是否已经同步过」。
    // Records the last run for diagnostics (never used for decisions). Public so
    // front-ends can tell whether an instance was synced before.
    public const string StateFileName = ".cmc-mod-sync.json";

    // 是否已配置到可执行的程度。
    // Whether the feature is configured enough to run.
    public static bool IsConfigured
    {
        get
        {
            var s = ServerEdition.Current.ModSync;
            return s.Enabled && !string.IsNullOrWhiteSpace(s.ManifestUrl);
        }
    }

    // 同步阶段在总进度条上占的区间。整合包同步动辄几千个文件，如果只给它
    // 11%→14% 这一小段，玩家看到的就是「进度条卡住不动」。
    // Span this stage occupies on the overall bar. A pack sync moves thousands of
    // files; squeezing it into 11→14% is exactly what makes the bar look frozen.
    const double VerifyStart = 8;
    const double VerifyEnd = 20;
    const double DownloadStart = 20;
    const double DownloadEnd = 96;

    // 下载段进度：done/total 个文件对应总进度条上的百分比。
    // 抽成纯函数是为了能被测试钉住 —— 「进度条不动」正是这里算错导致的。
    // Download-stage percentage for done/total files. Kept as a pure function so
    // tests can pin it: a wrong formula here is exactly what freezes the bar.
    public static double SyncPercent(int done, int total)
    {
        if (total <= 0)
            return DownloadStart;
        var ratio = Math.Clamp((double)done / total, 0, 1);
        return DownloadStart + (DownloadEnd - DownloadStart) * ratio;
    }

    // 执行一次同步。game 为实例的游戏根目录。异常一律内部消化。
    // Runs one sync against the instance game directory. All exceptions are
    // handled internally.
    public static async Task<ModSyncReport> Run(
        LauncherCore core,
        string game,
        IProgress<(double Value, string Stage)>? progress,
        CancellationToken ct
    )
    {
        var settings = ServerEdition.Current.ModSync;
        var empty = new ModSyncReport(0, 0, 0, 0, 0, null);
        if (!IsConfigured)
            return empty;

        try
        {
            progress?.Report((VerifyStart, "读取模组清单"));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(settings.TimeoutSeconds, 5, 120)));
            var manifest = await FetchManifest(core, settings.ManifestUrl, timeout.Token);
            if (manifest?["files"] is not JsonArray files)
                throw new IOException("清单缺少 files 数组");

            var baseUrl = (
                string.IsNullOrWhiteSpace(settings.BaseUrl)
                    ? manifest["baseUrl"]?.GetValue<string>()
                    : settings.BaseUrl
            )?.TrimEnd('/') ?? "";
            if (baseUrl.Length == 0)
                throw new IOException("清单未提供下载基址");

            // 逐条比对本地文件：大小不符直接判缺失，大小相符再比 SHA-256。
            // Compare local files: a size mismatch means "missing"; matching
            // sizes are verified by SHA-256 before being trusted.
            var pending = new List<(string Path, string Hash, long Size)>();
            var skipped = 0;
            var total = files.Count;
            var checkedCount = 0;
            foreach (var node in files)
            {
                if (node is not JsonObject file)
                    continue;
                var relative = file["path"]?.GetValue<string>();
                var hash = file["sha256"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(relative) || string.IsNullOrWhiteSpace(hash))
                    continue;
                long size = file["size"]?.GetValue<long>() ?? -1;

                checkedCount++;
                if ((checkedCount & 31) == 0)
                    progress?.Report(
                        (
                            VerifyStart + (VerifyEnd - VerifyStart) * checkedCount / Math.Max(1, total),
                            $"校验本地文件 {checkedCount}/{total}"
                        )
                    );

                var target = Store.SafePath(game, relative);
                if (File.Exists(target))
                {
                    var info = new FileInfo(target);
                    if (size < 0 || info.Length == size)
                    {
                        if (
                            string.Equals(
                                await Sha256Hex(target, ct),
                                hash,
                                StringComparison.OrdinalIgnoreCase
                            )
                        )
                        {
                            skipped++;
                            continue;
                        }
                    }
                }
                pending.Add((relative, hash, size < 0 ? 0 : size));
            }

            // 清单外的本地 mods/*.jar —— 只点名，不动手（除非显式开启 RemoveExtra）。
            // Local JARs under mods/ that the manifest does not list — reported
            // only, unless RemoveExtra is explicitly enabled.
            var listed = new HashSet<string>(
                files
                    .OfType<JsonObject>()
                    .Select(f => f["path"]?.GetValue<string>() ?? "")
                    .Where(p => p.Length > 0),
                StringComparer.OrdinalIgnoreCase
            );
            var extra = FindExtraMods(game, listed);
            if (extra.Count > 0)
            {
                foreach (var name in extra.Take(10))
                    LogRaw("清单外模组：" + name);
                if (extra.Count > 10)
                    LogRaw($"……另有 {extra.Count - 10} 个清单外模组");
                if (settings.RemoveExtra)
                    extra = MoveExtraMods(game, extra);
            }

            if (pending.Count == 0)
            {
                progress?.Report((DownloadEnd, "模组已是最新"));
                await WriteState(game, manifest, skipped, 0, extra.Count, ct);
                return new ModSyncReport(total, 0, skipped, 0, extra.Count, null);
            }

            // 并发下载：每个文件都带 SHA-256 与字节数校验，由 LauncherCore 的
            // 下载器负责重试与断点续传。
            // Concurrent downloads; LauncherCore handles retries and resume,
            // and every file is verified by SHA-256 and size.
            LogRaw($"开始同步 {pending.Count} 个文件（已一致 {skipped} 个）");
            var done = 0;
            var failed = new ConcurrentBag<string>();
            var options = new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Clamp(settings.Concurrency, 1, 32),
                CancellationToken = ct,
            };
            await Parallel.ForEachAsync(
                pending,
                options,
                async (item, token) =>
                {
                    var target = Store.SafePath(game, item.Path);
                    var url = baseUrl + "/" + EncodePath(item.Path);
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        await core.Download(
                            url,
                            target,
                            item.Hash,
                            "sha256",
                            item.Size > 0 ? item.Size : null,
                            token
                        );
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        failed.Add(item.Path + "：" + ex.Message);
                    }
                    finally
                    {
                        var n = Interlocked.Increment(ref done);
                        if ((n & 7) == 0 || n == pending.Count)
                        {
                            // 进度按「已处理文件数」推进，并且每处理完一个就报一次
                            // （每 8 个节流一次减少 UI 压力），条子才会真的在动。
                            // Progress tracks processed files and is reported per file
                            // (throttled to every 8th) so the bar visibly advances.
                            progress?.Report((SyncPercent(n, pending.Count), $"同步模组 {n}/{pending.Count}"));
                        }
                    }
                }
            );

            foreach (var item in failed.Take(10))
                LogRaw("下载失败：" + item);
            await WriteState(game, manifest, skipped, pending.Count - failed.Count, extra.Count, ct);
            LogRaw(
                $"模组同步完成：下载 {pending.Count - failed.Count}，跳过 {skipped}，失败 {failed.Count}"
            );
            progress?.Report((100, "模组同步完成"));
            return new ModSyncReport(total, pending.Count - failed.Count, skipped, failed.Count, extra.Count, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogRaw("模组同步失败（不影响启动）：" + ex.Message);
            return empty with { Error = ex.Message };
        }
    }

    // 拉取清单，允许 http 与 https（清单自身可含哈希校验，明文不致命）。
    // Fetches the manifest over http or https; it carries its own hashes.
    static async Task<JsonNode?> FetchManifest(LauncherCore core, string url, CancellationToken ct)
    {
        using var response = await core.Http.GetAsync(url, ct);
        response.EnsureSuccessStatusCode();
        var text = await response.Content.ReadAsStringAsync(ct);
        return JsonNode.Parse(text);
    }

    // 计算文件的 SHA-256（小写十六进制）。
    // Computes a file's SHA-256 as lowercase hex.
    static async Task<string> Sha256Hex(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            64 * 1024,
            true
        );
        var digest = await StreamHash.ComputeAsync(SHA256.Create(), stream, ct);
        return Convert.ToHexString(digest);
    }

    // 逐段 URL 编码，保留路径分隔符。
    // Escapes each path segment, keeping the separators intact.
    static string EncodePath(string relative) =>
        string.Join('/', relative.Replace('\\', '/').Split('/').Select(Uri.EscapeDataString));

    // 找出 mods/ 下不在清单里的顶层 JAR。
    // Finds top-level JARs under mods/ that the manifest does not list.
    static List<string> FindExtraMods(string game, HashSet<string> listed)
    {
        var extra = new List<string>();
        try
        {
            var mods = Store.SafePath(game, "mods");
            if (!Directory.Exists(mods))
                return extra;
            foreach (var file in Directory.EnumerateFiles(mods, "*.jar"))
            {
                var relative = "mods/" + Path.GetFileName(file);
                if (!listed.Contains(relative))
                    extra.Add(relative);
            }
        }
        catch
        {
            // 只读探测失败不算同步失败。
            // A failed read-only probe never counts as a sync failure.
        }
        return extra;
    }

    // 把多余 JAR 移到 mods_disabled/，不删除，随时可恢复。
    // Moves extra JARs into mods_disabled/ rather than deleting them.
    static List<string> MoveExtraMods(string game, List<string> extra)
    {
        var moved = new List<string>();
        var folder = Store.SafePath(game, "mods_disabled");
        try
        {
            Directory.CreateDirectory(folder);
            foreach (var relative in extra)
            {
                try
                {
                    File.Move(
                        Store.SafePath(game, relative),
                        Store.SafePath(folder, Path.GetFileName(relative)),
                        overwrite: true
                    );
                    moved.Add(relative);
                }
                catch (Exception ex)
                {
                    LogRaw("移出多余模组失败：" + relative + "：" + ex.Message);
                }
            }
        }
        catch (Exception ex)
        {
            LogRaw("创建 mods_disabled 失败：" + ex.Message);
        }
        return moved;
    }

    // 记录上次同步状态（诊断用）。
    // Records the last run for diagnostics.
    static async Task WriteState(
        string game,
        JsonNode manifest,
        int skipped,
        int downloaded,
        int extra,
        CancellationToken ct
    )
    {
        try
        {
            var state = new JsonObject
            {
                ["pack"] = manifest["packVersion"]?.GetValue<string>() ?? "",
                ["fileCount"] = manifest["fileCount"]?.GetValue<long>() ?? 0,
                ["downloaded"] = downloaded,
                ["skipped"] = skipped,
                ["extra"] = extra,
                ["time"] = DateTimeOffset.Now.ToString("O"),
            };
            await File.WriteAllTextAsync(
                Store.SafePath(game, StateFileName),
                state.ToJsonString(new() { WriteIndented = true }),
                ct
            );
        }
        catch
        {
            // 状态文件写失败无关紧要。
            // Failing to write the state file is harmless.
        }
    }

    // 同步模块自己的日志出口，由 LauncherCore 在调用前挂上。
    // 用 AsyncLocal 而非 ThreadStatic：日志在 await 之后仍需可达。
    // Log sink wired by LauncherCore before the run. AsyncLocal, not
    // ThreadStatic, so the sink survives await continuations.
    static readonly System.Threading.AsyncLocal<Action<string>?> logSink = new();

    internal static void AttachLog(Action<string>? sink) => logSink.Value = sink;

    static void LogRaw(string message) => logSink.Value?.Invoke(message);
}
