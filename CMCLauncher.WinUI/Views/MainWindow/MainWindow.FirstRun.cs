// ============================================================================
// 文件说明 / File Overview
// ----------------------------------------------------------------------------
// 首次启动引导：玩家第一次打开启动器（还没有任何账号）时弹一张卡，让他取一个
// 进服用的昵称。取完名字立刻建好离线身份并选中 —— 之后点「启动游戏」就直接进服，
// 不必再去账号页摸索。
//
// First-run guide: on the very first start (no account yet) a single card asks
// for the in-game nickname, creates the offline identity, and selects it, so the
// player can go straight from "launch" to the server.
// ============================================================================

// 设计要点 / Design notes：
// 1. 「有没有账号」本身就是幂等开关，不额外落盘一个「已引导」标记。
//    "Has any account" is the idempotency switch; no extra on-disk flag.
// 2. 昵称不合法时主按钮保持禁用，玩家不可能提交一个坏名字。
//    The primary button stays disabled on an invalid name, so bad input cannot
//    be submitted at all.
// 3. 引导只是「顺手帮你建号」，关掉窗口不影响启动器其它流程。
//    Dismissing the card never blocks the rest of the startup pipeline.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace CMCLauncher.WinUI;

public sealed partial class MainWindow
{
    // 首屏导航完成后才跑「引导 + 装包」，这里记一个待办标记。
    // Marks that the guide+provision chain still has to run after first navigation.
    bool guideAndProvisionPending;

    // 昵称规则与 Account.Offline 保持一致：3–16 位字母、数字或下划线。
    // The nickname rule mirrors Account.Offline: 3–16 letters, digits, underscores.
    static bool ValidPlayerName(string? name) =>
        System.Text.RegularExpressions.Regex.IsMatch(name ?? "", "^[A-Za-z0-9_]{3,16}$");

    // 是否需要弹引导卡：开关打开、没有账号、且不在自动验证模式。
    // 调试用 CMC_FORCE_FIRST_RUN=1 可以在已有账号的机器上复现这张卡。
    // Whether the guide should appear: enabled, no account yet, not verifying.
    // CMC_FORCE_FIRST_RUN=1 replays the card on a machine that already has one.
    internal bool ShouldShowFirstRunGuide()
    {
        var guide = ServerEdition.Current.FirstRunGuide;
        var forced = Environment.GetEnvironmentVariable("CMC_FORCE_FIRST_RUN") == "1";
        return guide.Enabled
            && !Verifying
            && (forced || store.Config.Accounts.Count == 0)
            && (forced || MicrosoftAuth.CanUseOffline(store.Config.Accounts));
    }

    // 显示引导卡，返回是否成功建号。
    // Shows the guide card; returns whether an account was created.
    internal async Task<bool> ShowFirstRunGuideAsync()
    {
        var guide = ServerEdition.Current.FirstRunGuide;
        var content = new StackPanel { Spacing = 14, MinWidth = 380 };

        content.Children.Add(Text(guide.Message, 13));

        var nameBox = new TextBox
        {
            Header = Ui("游戏昵称"),
            PlaceholderText = Ui("3–16 位字母、数字或下划线"),
            MaxLength = 16,
            Text = guide.DefaultName,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        content.Children.Add(nameBox);

        var hint = Text("", 12);
        hint.Foreground = new SolidColorBrush(
            lightTheme
                ? Windows.UI.Color.FromArgb(255, 0x9A, 0x51, 0x45)
                : Windows.UI.Color.FromArgb(255, 0xD8, 0x74, 0x74)
        );
        hint.Visibility = Visibility.Collapsed;
        content.Children.Add(hint);

        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = guide.Title,
            Content = content,
            PrimaryButtonText = guide.PrimaryText,
            CloseButtonText = guide.SkipText,
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = ValidPlayerName(nameBox.Text),
        };

        void Validate()
        {
            var name = nameBox.Text?.Trim() ?? "";
            var ok = ValidPlayerName(name);
            dialog.IsPrimaryButtonEnabled = ok;
            // 只在玩家真的敲了字之后才提示，避免一打开就一片红。
            // Only nag once the player has actually typed something.
            hint.Visibility = !ok && name.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (hint.Visibility == Visibility.Visible)
                hint.Text = name.Length is > 0 and < 3
                    ? Ui("昵称至少 3 位")
                    : Ui("只能使用字母、数字和下划线");
        }

        nameBox.TextChanged += (_, _) => Validate();
        Validate();
        if (string.IsNullOrWhiteSpace(nameBox.Text))
            nameBox.Focus(FocusState.Programmatic);

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary)
            return false;

        var picked = nameBox.Text?.Trim() ?? "";
        if (!ValidPlayerName(picked))
            return false;

        try
        {
            var account = Account.Offline(picked);
            store.Config.Accounts.RemoveAll(a => a.Key == account.Key);
            store.Config.Accounts.Add(account);
            store.Config.SelectedAccount = account.Key;
            await store.Save();
            ApplyProfileButtonLabel(account.ToString());
            AddLog("已创建离线身份：" + account.Name + "（" + account.Uuid + "）");
            Report("已创建离线身份：" + account.Name);
            ShowToast("已创建离线身份：" + account.Name);
            return true;
        }
        catch (Exception ex)
        {
            AddLog("创建离线身份失败：" + ex.Message);
            Report("创建离线身份失败：" + ex.Message);
            return false;
        }
    }

    // 启动期串行流程：先引导（无账号时），再准备整合包环境。
    // Startup chain: guide first (when no account exists), then provision the pack.
    async Task StartupGuideAndProvision()
    {
        var created = false;
        AddLog("启动准备：开始（引导 + 整合包）");
        try
        {
            if (ShouldShowFirstRunGuide())
                created = await ShowFirstRunGuideAsync();
        }
        catch (Exception ex)
        {
            // 引导卡片崩了也不能挡住启动器，记日志继续。
            // A failed guide must never block the launcher: log and continue.
            AddLog("首次启动引导失败：" + ex.Message);
        }
        if (created)
        {
            try
            {
                await RenderAsync();
            }
            catch (Exception ex)
            {
                AddLog("刷新界面失败：" + ex.Message);
            }
        }
        if (AutoProvision.OnStartup)
            await AutoInstallOnStartup();
    }
}
