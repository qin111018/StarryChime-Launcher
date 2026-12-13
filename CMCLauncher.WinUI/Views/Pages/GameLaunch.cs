// ============================================================================
// 文件说明 / File Overview
// ----------------------------------------------------------------------------
// 主窗口（partial）：游戏启动页面部分，提供游戏启动配置与启动操作。
//
// Main  window  (partial):  the  game  launch  page,  providing  game  launch 
// configuration  and  launch  actions.
// ============================================================================

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Pickers;
using Windows.UI.ViewManagement;
using WinRT.Interop;

namespace CMCLauncher.WinUI;

public sealed partial class MainWindow
{
    void StartInstanceDebugLog(Instance instance)
    {
        debugWindow?.CloseSafe();
        debugWindow = null;
        if (!instance.DebugMode)
            return;
        debugWindow = new GameDebugWindow(lightTheme, PrimaryColor, instance.Name, Ui);
        debugWindow.Activate();
    }

    // 修改任意窗口标题；游戏主窗口出现后按设置重命名。
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool SetWindowText(IntPtr hWnd, string text);

    readonly RunningGames runningGames = new();
    Instance? startingInstance;
    static string LaunchKey(Instance instance) => "game-launch:" + instance.Id;
    bool AnyGameLaunching => launching || startingInstance != null;
    Button? launchCardStop;
    bool launching;
    string? launcherExitBehavior;
    GameDebugWindow? debugWindow;
    LaunchStatusWindow? launchStatusWindow;
    TextBlock? launchStatusText;
    ProgressBar? launchCardProgress;
    Button? launchCardCancel;

    // 服务器定制版：一键把整合包装好——没有实例时自动建实例、装加载器、
    // 补齐客户端整合包文件。返回已就绪的实例；失败时抛给调用方提示。
    // Server edition: one-click pack provisioning — creates the instance,
    // installs the loader, and fills the client pack files. Returns the ready
    // instance; failures bubble up to the caller.
    async Task<Instance?> AutoInstallPack()
    {
        if (!AutoProvision.IsConfigured)
            return null;
        // 已经装好且同步过：只把界面锁过去，不弹窗、不联网，避免每次启动闪一下。
        // Already installed and synced: just lock the UI over, no window, no
        // network — nothing to flash on every startup.
        var already = AutoProvision.Find(store);
        if (
            already != null
            && (
                !ModSync.IsConfigured
                || File.Exists(Store.SafePath(store.GameDirectory(already), ModSync.StateFileName))
            )
        )
        {
            await AutoProvision.LockTo(store, already);
            SetSelectedInstance(already);
            await store.Save();
            return already;
        }
        var progress = new Progress<(double Value, string Stage)>(update =>
        {
            if (activeWork is { } work)
            {
                work.Progress = Math.Max(work.Progress ?? 0, update.Value);
                work.Stage = update.Stage;
            }
            launchStatusWindow?.SetProgress(update.Value, Ui(update.Stage));
            RefreshTaskMetrics();
        });
        // 置顶小窗：装整合包本质上就是一串下载，让玩家在哪儿都看得见。
        // Pinned card: provisioning is a long download chain, keep it visible.
        var status = ShowLaunchStatus(Ui("Installing modpack"), null, () => task?.Cancel());
        Instance? created = null;
        try
        {
            await Run(
                async ct =>
                {
                    created = await AutoProvision.Ensure(core, store, progress, AddLog, ct);
                    SetSelectedInstance(created);
                    await store.Save();
                },
                "准备整合包"
            );
        }
        finally
        {
            status.CloseSafe();
        }
        Render();
        return created;
    }

    // 显示（并顺带替掉旧的）置顶启动状态窗。
    // Shows the pinned launch card, replacing any previous one.
    LaunchStatusWindow ShowLaunchStatus(
        string subtitle,
        Func<long>? bytes = null,
        Action? cancel = null
    )
    {
        launchStatusWindow?.CloseSafe();
        var window = new LaunchStatusWindow(
            lightTheme,
            PrimaryColor,
            ServerEdition.Current.LauncherName,
            subtitle,
            bytes,
            cancel,
            Ui
        );
        window.Activate();
        launchStatusWindow = window;
        return window;
    }

    // 启动器启动时调用：自动装一次，失败只写日志，绝不打断玩家。
    // Called at launcher startup: provisions once; failures are logged only and
    // never interrupt the player.
    async Task AutoInstallOnStartup()
    {
        try
        {
            // 装好（或本来就有）之后把选中切到整合包实例，玩家开机即落在正确存档。
            // Once ready, point the selection at the pack instance so the player
            // lands on the right save every time.
            var instance = await AutoInstallPack();
            if (instance != null)
            {
                SetSelectedInstance(instance);
                await store.Save();
                Render();
            }
        }
        catch (Exception ex)
        {
            AddLog("自动安装整合包失败：" + ex.Message);
            // 启动时的自动安装没有弹窗，状态栏留一行原因便于排查。
            // Startup provisioning has no dialog, so leave the reason in the
            // status bar for diagnosis.
            Report("自动安装整合包失败：" + ex.Message);
        }
    }

    // 先验证账号并补全依赖，出现游戏窗口后才把启动任务标记完成。
    async Task Launch(Instance instance)
    {
        if (updatingModpack)
            throw new IOException(Ui("Wait for the modpack update to finish."));
        if (AnyGameLaunching)
            throw new IOException(Ui("Wait for the current game to finish starting."));
        var key = LaunchKey(instance);
        startingInstance = instance;
        SetTaskButtonsEnabled(task == null);
        StartInstanceDebugLog(instance);
        var launchDebugWindow = debugWindow;
        // 点完启动立刻弹一个置顶小窗：模组同步、资源校验都在这里实时可见，
        // 主窗口切到后台也不影响玩家看进度。
        // Pop a pinned card right after launch: mod sync and asset checks stay
        // visible even when the main window goes behind other windows.
        ShowLaunchStatus(
            Ui("Starting") + " " + instance.Name,
            () => backgroundWork.TryGetValue(key, out var state) ? state.Work.Bytes : 0,
            () =>
            {
                if (backgroundWork.TryGetValue(key, out var work))
                    work.Cancellation.Cancel();
            }
        );
        void ReportLaunch(double value, string stage)
        {
            if (!backgroundWork.TryGetValue(key, out var work))
                return;
            work.Work.Progress = Math.Max(work.Work.Progress ?? 0, value);
            work.Work.Stage = stage;
            launchDebugWindow?.SetProgress(value, Ui(stage));
            launchStatusWindow?.SetProgress(value, Ui(stage));
            RefreshTaskMetrics();
        }
        var progress = new Progress<(double Value, string Stage)>(update =>
            ReportLaunch(update.Value, update.Stage));
        try
        {
            await Run(
                async ct =>
                {
                    var launchStarted = DateTimeOffset.UtcNow;
                    var account =
                        store.Config.Accounts.FirstOrDefault(a =>
                            a.Key == store.Config.SelectedAccount
                        )
                        ?? throw new Exception("请先添加账号");
                    MicrosoftAuth.EnsureAccountAllowed(store.Config.Accounts, account);
                    ReportLaunch(0, "正在验证账号…");
                    if (account.Type == "yggdrasil")
                    {
                        // Refresh the ownership account before sending any third-party token.
                        var owner = store.Config.Accounts.First(
                            MicrosoftAuth.IsVerifiedMinecraftPlayer
                        );
                        var verified = await auth.Refresh(
                            owner,
                            MicrosoftAuth.ConfiguredClientId,
                            ct
                        );
                        store.Config.Accounts[store.Config.Accounts.IndexOf(owner)] = verified;
                        using var external = new ExternalAuth(store.Config.Settings);
                        var refreshed = await external.Refresh(store.Config.Accounts, account, ct);
                        store.Config.Accounts[store.Config.Accounts.IndexOf(account)] = refreshed;
                        account = refreshed;
                        await store.Save();
                    }
                    if (account.Type == "microsoft")
                    {
                        var refreshed = await auth.Refresh(
                            account,
                            MicrosoftAuth.ConfiguredClientId,
                            ct
                        );
                        store.Config.Accounts[store.Config.Accounts.IndexOf(account)] = refreshed;
                        account = refreshed;
                        await store.Save();
                    }
                    var launchedGame = await core.Launch(
                        instance,
                        account,
                        CredentialVault.Read(account),
                        ct,
                        progress
                    );
                    var visibilityOnLaunch = store.Config.Settings.LauncherVisibility;
                    var acknowledgeExit = visibilityOnLaunch is "close" or "hide_close"
                        ? (Action)(() => { })
                        : GameExitRestart.Watch(
                            launchedGame,
                            LauncherUpdateInstaller.Executable,
                            Path.Combine(store.Root, "logs", "game-exit-restart.log")
                        );
                    var running = runningGames.Add(instance, store.GameDirectory(instance), launchedGame);
                    RefreshLaunchCard();
                    // 界面正常处理退出时通知监视进程；只有界面失去响应才由它恢复启动器。
                    var monitoringDone = new TaskCompletionSource(
                        TaskCreationOptions.RunContinuationsAsynchronously
                    );
                    async Task ObserveExit()
                    {
                        try
                        {
                            // Observe kernel exit without waiting for inherited output pipes to close.
                            while (!launchedGame.HasExited)
                                await Task.Delay(250);
                            await monitoringDone.Task;
                            AddLog(instance.Name + ": game exited; applying launcher visibility setting");
                        }
                        catch (Exception ex)
                        {
                            AddLog("Game exit monitoring failed: " + ex.Message);
                        }
                        finally
                        {
                            await monitoringDone.Task;
                            try
                            {
                                acknowledgeExit();
                            }
                            catch (Exception ex)
                            {
                                AddLog("Game-exit acknowledgment failed: " + ex.Message);
                            }
                            launchDebugWindow?.SetProgress(100, Ui("Game exited"));
                            try
                            {
                                if (!ct.IsCancellationRequested && !running.StopRequested)
                                    await HandleGameExit(instance, launchedGame, launchStarted);
                                else
                                    await core.CompleteOptionsLaunch(launchedGame);
                            }
                            catch (Exception ex)
                            {
                                AddLog("Game exit finalization failed: " + ex.Message);
                            }
                            finally
                            {
                                runningGames.Remove(running);
                                launchedGame.Dispose();
                                SetTaskButtonsEnabled(task == null);
                                RefreshLaunchCard();
                                if (!runningGames.Any && !AnyGameLaunching)
                                    ApplyLauncherVisibilityOnExit();
                            }
                        }
                    }
                    _ = ObserveExit();
                    try
                    {
                        instance.LastPlayed = DateTime.Now;
                        await store.Save();
                        ReportLaunch(99, "等待游戏窗口出现…");
                        while (true)
                        {
                            ct.ThrowIfCancellationRequested();
                            if (running.StopRequested)
                                throw new OperationCanceledException();
                            launchedGame.Refresh();
                            if (launchedGame.HasExited)
                                throw new Exception(
                                    $"游戏在窗口出现前退出，退出码 {launchedGame.ExitCode}。请查看运行日志。"
                                );
                            if (launchedGame.MainWindowHandle != IntPtr.Zero)
                                break;
                            await Task.Delay(250, ct);
                        }
                        ReportLaunch(100, "游戏窗口已出现");
                        launchDebugWindow?.SetProgress(100, Ui("Game is running"));
                        if (!string.IsNullOrWhiteSpace(store.Config.Settings.GameWindowTitle))
                            SetWindowText(
                                launchedGame.MainWindowHandle,
                                store.Config.Settings.GameWindowTitle
                            );
                        await Task.Delay(350, ct);
                        if (running.StopRequested)
                            throw new OperationCanceledException();
                        if (launchedGame.HasExited)
                            throw new Exception(
                                $"游戏在启动期间退出，退出码 {launchedGame.ExitCode}。请查看运行日志。"
                            );
                    }
                    catch (OperationCanceledException)
                    {
                        runningGames.Stop(running);
                        await launchedGame.WaitForExitAsync();
                        throw;
                    }
                    finally
                    {
                        monitoringDone.TrySetResult();
                    }
                },
                "启动游戏 · " + instance.Name, backgroundKey: key, isLaunch: true
            );
            Report("游戏正在运行");
            ApplyLaunchVisibility();
        }
        catch (OperationCanceledException)
        {
            launchDebugWindow?.SetProgress(0, Ui("Cancelled"));
            throw;
        }
        catch (Exception ex)
        {
            launchDebugWindow?.SetProgress(0, ex.Message);
            throw;
        }
        finally
        {
            // 游戏窗口已出现（或启动失败），置顶状态窗的使命结束。
            // The pinned card has done its job once the game window appears.
            launchStatusWindow?.CloseSafe();
            launchStatusWindow = null;
            startingInstance = null;
            SetTaskButtonsEnabled(task == null);
            RefreshLaunchCard();
            if (!runningGames.Any && !AnyGameLaunching)
                ApplyLauncherVisibilityOnExit();
        }
    }

    // 根据「启动器可见性」设置决定游戏启动后对窗口的处置。
    void ApplyLaunchVisibility()
    {
        if (AppWindow.Presenter is not OverlappedPresenter presenter)
            return;
        switch (store.Config.Settings.LauncherVisibility)
        {
            case "hide_close":
                launcherExitBehavior = "close";
                AppWindow.Hide();
                break;
            case "hide_reopen":
                launcherExitBehavior = "reopen";
                AppWindow.Hide();
                break;
            case "minimize":
                presenter.Minimize();
                break;
            case "close":
                Close();
                break;
        }
    }

    // 「隐藏并重新打开」：游戏退出后在弹崩溃报告前先行恢复窗口，
    // 使崩溃对话框有可见的宿主窗口，否则在隐藏窗口上显示会异常或卡住。
    async Task RestoreLauncherWindowAsync()
    {
        if (launcherExitBehavior != "reopen")
            return;
        launcherExitBehavior = null;
        var completion = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                if (AppWindow.Presenter is OverlappedPresenter presenter)
                    AppWindow.Show();
            }
            catch (Exception ex)
            {
                AddLog("Restore launcher window failed: " + ex.Message);
            }
            finally
            {
                completion.TrySetResult();
            }
        });
        await completion.Task;
    }

    // 游戏退出后，依据先前选择的可见性偏好恢复/关闭启动器窗口。
    void ApplyLauncherVisibilityOnExit()
    {
        // 一次性消费：仅当退出前确实设置了退出行为才处理，随后复位，防止重复触发。
        if (launcherExitBehavior is not { } behavior)
            return;
        launcherExitBehavior = null;

        DispatcherQueue.TryEnqueue(() => ApplyWindowBehavior(behavior));
    }

    // 将字符串行为码映射为具体的窗口副作用。
    void ApplyWindowBehavior(string behavior)
    {
        // 分派表：把「行为标识 -> 副作用」的对应关系收敛到一处，方便后续扩展新行为。
        var dispatchTable = new Dictionary<string, Action?>
        {
            ["close"] = Close,
            ["reopen"] = () =>
            {
                if (AppWindow.Presenter is OverlappedPresenter presenter)
                    AppWindow.Show();
            },
        };

        // 未知行为码视为空操作 —— 保守地忽略，避免误关窗或误显示。
        dispatchTable.GetValueOrDefault(behavior)?.Invoke();
    }
//猜你看不懂-—-fuzhu
    // 并发依赖的进度回调可能乱序，显示值只前进，不往回跳。
    void UpdateLaunchProgress(double value, string stage)
    {
        if (!launching)
            return;
        launchProgressValue = Math.Max(launchProgressValue, Math.Clamp(value, 0, 100));
        if (activeWork != null)
        {
            activeWork.Progress = launchProgressValue;
            activeWork.Stage = stage;
            RefreshTaskMetrics();
        }
        RefreshLaunchCard(stage);
    }
}