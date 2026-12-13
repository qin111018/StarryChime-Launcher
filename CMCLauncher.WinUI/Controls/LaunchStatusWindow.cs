// ============================================================================
// 文件说明 / File Overview
// ----------------------------------------------------------------------------
// 启动状态置顶窗：点「启动游戏」之后弹在最前面的小卡片，实时显示当前阶段、
// 进度百分比、累计下载量与速度。启动器主窗口被切走也依然可见。
//
// Pinned launch status window: a small always-on-top card shown after the
// player hits launch, reporting the current stage, percentage, bytes and speed
// even when the main launcher window is behind other windows.
// ============================================================================

// 设计要点 / Design notes：
// 1. 纯展示窗口，不持有启动逻辑；进度由 GameLaunch 推过来。
//    Pure presentation; the launch pipeline pushes progress into it.
// 2. 置顶靠 Win32 SetWindowPos(HWND_TOPMOST)，WinUI 3 没有现成的顶层 API。
//    Topmost comes from Win32 SetWindowPos; WinUI 3 has no managed API for it.
// 3. 关闭一律走 CloseSafe，任何线程都能调用。
//    Always close through CloseSafe, which is safe on any thread.

using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;

namespace CMCLauncher.WinUI;

// 置顶的启动/下载状态小窗。
// The always-on-top launch/download status card.
public sealed class LaunchStatusWindow : Window
{
    const int Width = 460;
    const int Height = 196;

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint flags
    );

    static readonly IntPtr Topmost = new(-1);
    const uint NoMove = 0x0002;
    const uint NoSize = 0x0001;
    const uint NoActivate = 0x0010;

    readonly TextBlock stageText;
    readonly ProgressBar progressBar;
    readonly TextBlock percentText;
    readonly TextBlock detailText;
    readonly Button? cancelButton;
    readonly DispatcherTimer timer;
    readonly Func<long>? byteReader;
    readonly Action? cancelAction;
    bool closed;
    bool pinned;
    double shown;
    long lastBytes;
    DateTime lastSample = DateTime.UtcNow;
    double speed;

    // bytes：已下载字节数的读取回调；cancel：点取消时执行的动作（可为空）。
    // bytes: reads the downloaded byte count; cancel: invoked by the cancel
    // button when supplied.
    public LaunchStatusWindow(
        bool lightTheme,
        string accentHex,
        string title,
        string subtitle,
        Func<long>? bytes = null,
        Action? cancel = null,
        Func<string, string>? translate = null
    )
    {
        string T(string value) => translate?.Invoke(value) ?? value;
        byteReader = bytes;
        cancelAction = cancel;
        Title = title + " · " + T("Download status");

        var bg = FromHex(lightTheme ? ThemeTokens.LightBg : ThemeTokens.DarkBg);
        var surface = FromHex(lightTheme ? ThemeTokens.LightSurface : ThemeTokens.DarkSurface);
        var text = FromHex(lightTheme ? ThemeTokens.LightText : ThemeTokens.DarkText);
        var muted = FromHex(lightTheme ? ThemeTokens.LightMuted : ThemeTokens.DarkMuted);
        var border = FromHex(lightTheme ? ThemeTokens.LightBorder : ThemeTokens.DarkBorder);
        var accent = FromHex(accentHex);

        var root = new Grid
        {
            Background = new SolidColorBrush(bg),
            Padding = new Thickness(18, 16, 18, 14),
            RowSpacing = 8,
            RowDefinitions =
            {
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = GridLength.Auto },
            },
        };
        root.RequestedTheme = lightTheme ? ElementTheme.Light : ElementTheme.Dark;

        var heading = new StackPanel { Spacing = 2 };
        heading.Children.Add(
            new TextBlock
            {
                Text = title,
                Foreground = new SolidColorBrush(text),
                FontSize = 16,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            }
        );
        stageText = new TextBlock
        {
            Text = subtitle,
            Foreground = new SolidColorBrush(muted),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        heading.Children.Add(stageText);

        progressBar = new ProgressBar
        {
            Height = 6,
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Foreground = new SolidColorBrush(accent),
            Background = new SolidColorBrush(surface),
            BorderBrush = new SolidColorBrush(border),
        };

        var footer = new Grid { ColumnSpacing = 8 };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(
            new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
        );
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        percentText = new TextBlock
        {
            Text = "0%",
            Foreground = new SolidColorBrush(text),
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        detailText = new TextBlock
        {
            Text = "",
            Foreground = new SolidColorBrush(muted),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        footer.Children.Add(percentText);
        Grid.SetColumn(detailText, 1);
        footer.Children.Add(detailText);
        if (cancel is not null)
        {
            cancelButton = new Button
            {
                Content = T("Cancel"),
                MinWidth = 68,
                Height = 28,
                Padding = new Thickness(10, 2, 10, 2),
                FontSize = 12,
                CornerRadius = new CornerRadius(5),
            };
            cancelButton.Click += (_, _) =>
            {
                cancelButton.IsEnabled = false;
                cancelButton.Content = T("Cancelling…");
                try
                {
                    cancelAction?.Invoke();
                }
                catch
                {
                    // 取消失败不该让状态窗崩掉。
                    // A failed cancel must not break the status card.
                }
            };
            Grid.SetColumn(cancelButton, 2);
            footer.Children.Add(cancelButton);
        }

        Grid.SetRow(heading, 0);
        Grid.SetRow(progressBar, 1);
        Grid.SetRow(footer, 2);
        root.Children.Add(heading);
        root.Children.Add(progressBar);
        root.Children.Add(footer);
        Content = root;

        AppWindow.Resize(new SizeInt32(Width, Height));
        var icon = Path.Combine(AppContext.BaseDirectory, "assets", "cmc-logo.ico");
        if (File.Exists(icon))
            AppWindow.SetIcon(icon);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            // 允许最小化：下载可能要跑很久，玩家有权把它收进任务栏。
            // Minimizing is allowed: a long download should be able to get out of
            // the way without being closed.
            presenter.IsMinimizable = true;
        }
        // 贴屏幕下方居中，像一条不挡视野的下载进度条。
        // Sits centred near the bottom of the work area, out of the way.
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest);
        var work = area.WorkArea;
        AppWindow.Move(
            new PointInt32(
                work.X + Math.Max(0, (work.Width - Width) / 2),
                work.Y + Math.Max(0, work.Height - Height - 96)
            )
        );

        Activated += (_, _) => Pin();
        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => Sample();
        timer.Start();
        Closed += (_, _) =>
        {
            closed = true;
            timer.Stop();
        };
    }

    // 置顶。Window 的 HWND 在构造后即可用，重复调用无副作用。
    // Pins the window above everything; idempotent.
    void Pin()
    {
        if (pinned)
            return;
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (
                hwnd != IntPtr.Zero
                && SetWindowPos(hwnd, Topmost, 0, 0, 0, 0, NoMove | NoSize | NoActivate)
            )
                pinned = true;
        }
        catch
        {
            // 置顶失败只是体验差一点，不影响启动。
            // Failing to pin only costs polish; launching continues.
        }
    }

    // 更新进度与阶段文字；可从任意线程调用。
    // 进度条只进不退：启动流程里「装游戏 → 装加载器 → 同步整合包」各段起点
    // 不同，直接写值会让条子往回跳。
    // Updates progress and stage text; safe from any thread. The bar only moves
    // forward, because the launch pipeline's stages start at different offsets.
    public void SetProgress(double value, string stage)
    {
        if (closed)
            return;
        void Apply()
        {
            var clamped = Math.Clamp(value, 0, 100);
            shown = Math.Max(shown, clamped);
            progressBar.Value = shown;
            percentText.Text = $"{(int)Math.Round(shown)}%";
            if (!string.IsNullOrWhiteSpace(stage))
                stageText.Text = stage;
        }
        if (DispatcherQueue.HasThreadAccess)
            Apply();
        else
            DispatcherQueue.TryEnqueue(Apply);
    }

    // 采样已下载字节，算出瞬时速度并写到底部说明行。
    // Samples downloaded bytes, derives a speed, and refreshes the detail line.
    void Sample()
    {
        if (closed)
            return;
        var current = byteReader?.Invoke() ?? 0;
        var now = DateTime.UtcNow;
        var seconds = (now - lastSample).TotalSeconds;
        if (current > 0)
        {
            if (seconds > 0.2 && lastBytes > 0 && current >= lastBytes)
                speed = 0.7 * speed + 0.3 * ((current - lastBytes) / seconds);
            lastBytes = current;
        }
        lastSample = now;
        if (current <= 0)
            return;
        detailText.Text =
            Size(current) + (speed > 1024 ? " · " + Size(speed) + "/s" : "");
    }

    static string Size(double bytes) =>
        bytes >= 1024 * 1024 * 1024 ? $"{bytes / (1024 * 1024 * 1024):0.00} GB"
        : bytes >= 1024 * 1024 ? $"{bytes / (1024 * 1024):0.0} MB"
        : bytes >= 1024 ? $"{bytes / 1024:0} KB"
        : $"{bytes:0} B";

    // 从任意线程安全地关闭窗口。
    // Closes the window from any thread.
    public void CloseSafe()
    {
        if (closed)
            return;
        closed = true;
        try
        {
            timer.Stop();
        }
        catch
        {
            // 定时器可能已随窗口销毁。
            // The timer may already be gone with the window.
        }
        DispatcherQueue.TryEnqueue(Close);
    }

    static Color FromHex(string hex) =>
        Color.FromArgb(
            255,
            Convert.ToByte(hex[1..3], 16),
            Convert.ToByte(hex[3..5], 16),
            Convert.ToByte(hex[5..7], 16)
        );
}
