using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace CMCLauncher.AndroidHost;

/// <summary>
/// Android 端首页（单视图）：展示服务器资料、欢迎语，并允许设置离线昵称。
/// 桌面版的 Window 界面无法在 Android 单视图宿主上实例化，因此这里用独立页面承载移动端入口。
/// </summary>
public sealed class AndroidHomeView : UserControl
{
    static readonly IBrush PageBrush = new SolidColorBrush(Color.Parse("#F6F7F9"));
    static readonly IBrush CardBrush = new SolidColorBrush(Color.Parse("#FFFFFF"));
    static readonly IBrush BorderBrush = new SolidColorBrush(Color.Parse("#E6E8F0"));
    static readonly IBrush TextBrush = new SolidColorBrush(Color.Parse("#202124"));
    static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#5F6368"));
    static readonly IBrush AccentBrush = new SolidColorBrush(Color.Parse("#416D37"));

    readonly Store store;
    readonly TextBox nicknameBox = new() { MaxLength = 16, Watermark = "3–16 位字母、数字或下划线" };
    readonly TextBlock nicknameHint = new() { FontSize = 12, Foreground = MutedBrush, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock copyHint = new() { FontSize = 12, Foreground = MutedBrush };

    public AndroidHomeView()
    {
        var edition = ServerEdition.Current;
        try
        {
            var filesDir = global::Android.App.Application.Context.FilesDir?.AbsolutePath;
            var root = string.IsNullOrEmpty(filesDir)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CMCLauncher")
                : Path.Combine(filesDir, "launcher");
            store = new Store(root);
        }
        catch
        {
            store = new Store();
        }

        Background = PageBrush;

        var page = new StackPanel { Spacing = 14, Margin = new Thickness(18, 26, 18, 26) };

        // 品牌头
        var headerText = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        headerText.Children.Add(Label(edition.LauncherName, 22, true, TextBrush));
        if (!string.IsNullOrWhiteSpace(edition.Tagline))
            headerText.Children.Add(Label(edition.Tagline, 13, false, MutedBrush));
        headerText.Children.Add(Label($"Android 预览版 · {BuildVersion()}", 12, false, MutedBrush));
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var logo = LoadLogo();
        if (logo is not null)
        {
            var frame = new Border
            {
                Width = 60,
                Height = 60,
                CornerRadius = new CornerRadius(14),
                ClipToBounds = true,
                Margin = new Thickness(0, 0, 14, 0),
                Child = new Image { Source = logo, Stretch = Stretch.UniformToFill },
            };
            Grid.SetColumn(frame, 0);
            header.Children.Add(frame);
            Grid.SetColumn(headerText, 1);
        }
        else
        {
            Grid.SetColumnSpan(headerText, 2);
        }
        header.Children.Add(headerText);
        page.Children.Add(header);

        // 服务器卡片
        if (!string.IsNullOrWhiteSpace(edition.ServerAddress))
        {
            var server = new StackPanel { Spacing = 8 };
            server.Children.Add(Label("服务器", 15, true, TextBrush));
            server.Children.Add(KeyValue("名称", string.IsNullOrWhiteSpace(edition.ServerName) ? edition.LauncherName : edition.ServerName));
            server.Children.Add(KeyValue("地址", edition.ServerAddress));
            if (!string.IsNullOrWhiteSpace(edition.DefaultGameVersion))
                server.Children.Add(KeyValue("版本", edition.DefaultGameVersion));
            var copy = new Button
            {
                Content = "复制服务器地址",
                HorizontalAlignment = HorizontalAlignment.Left,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 8),
                Background = AccentBrush,
                Foreground = Brushes.White,
            };
            copy.Click += async (_, _) =>
            {
                try
                {
                    var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
                    if (clipboard is not null)
                    {
                        await clipboard.SetTextAsync(edition.ServerAddress);
                        copyHint.Text = "已复制到剪贴板";
                    }
                    else
                        copyHint.Text = "当前环境无法访问剪贴板";
                }
                catch
                {
                    copyHint.Text = "复制失败，请手动记录地址";
                }
            };
            server.Children.Add(copy);
            server.Children.Add(copyHint);
            page.Children.Add(Card(server));
        }

        // 欢迎语
        if (!string.IsNullOrWhiteSpace(edition.HomeNote))
        {
            var note = new StackPanel { Spacing = 8 };
            note.Children.Add(Label("公告", 15, true, TextBrush));
            note.Children.Add(Label(edition.HomeNote, 14, false, TextBrush));
            page.Children.Add(Card(note));
        }

        // 离线昵称
        var accountCard = new StackPanel { Spacing = 8 };
        accountCard.Children.Add(Label("进服昵称（离线）", 15, true, TextBrush));
        var existing = store.Config.Accounts.FirstOrDefault(a => a.Key == store.Config.SelectedAccount)
            ?? store.Config.Accounts.FirstOrDefault();
        if (existing is not null)
            nicknameBox.Text = existing.Name;
        nicknameBox.FontSize = 15;
        nicknameBox.CornerRadius = new CornerRadius(10);
        accountCard.Children.Add(nicknameBox);
        var save = new Button
        {
            Content = "保存昵称",
            HorizontalAlignment = HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 8),
            Background = AccentBrush,
            Foreground = Brushes.White,
        };
        save.Click += async (_, _) => await SaveNicknameAsync();
        accountCard.Children.Add(save);
        if (existing is not null)
            nicknameHint.Text = $"当前昵称：{existing.Name}";
        accountCard.Children.Add(nicknameHint);
        page.Children.Add(Card(accountCard));

        // 说明
        var about = new StackPanel { Spacing = 8 };
        about.Children.Add(Label("关于手机版", 15, true, TextBrush));
        about.Children.Add(
            Label(
                "Minecraft Java 版需要桌面 JVM 环境，手机端只提供服务器信息与昵称设置的伴侣页。"
                    + "启动游戏、同步模组请在 Windows / Linux / macOS 电脑上使用完整版启动器。",
                13,
                false,
                MutedBrush
            )
        );
        page.Children.Add(Card(about));

        Content = new ScrollViewer
        {
            Content = page,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
    }

    static string BuildVersion()
    {
        var raw =
            typeof(AndroidHomeView)
                .Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
                .FirstOrDefault()
                ?.InformationalVersion
            ?? "0.1.1";
        // SDK 会把源码提交号以 "+hash" 追加在版本号后面，界面上只保留语义化版本。
        var plus = raw.IndexOf('+');
        return plus > 0 ? raw[..plus] : raw;
    }

    static Bitmap? LoadLogo()
    {
        try
        {
            var path = ServerEdition.LogoPath();
            return string.IsNullOrEmpty(path) ? null : new Bitmap(path);
        }
        catch
        {
            return null;
        }
    }

    static TextBlock Label(string text, double size, bool bold, IBrush brush) =>
        new()
        {
            Text = text,
            FontSize = size,
            // Inter 没有中日韩字形：粗体回退匹配不到系统字体时会渲染成豆腐块，所以标题只用字号区分层级。
            FontWeight = FontWeight.Normal,
            Foreground = brush,
            TextWrapping = TextWrapping.Wrap,
        };

    static Control KeyValue(string key, string value)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("56,*") };
        var k = new TextBlock { Text = key, FontSize = 13, Foreground = MutedBrush, VerticalAlignment = VerticalAlignment.Center };
        var v = new TextBlock
        {
            Text = value,
            FontSize = 14,
            Foreground = TextBrush,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(k, 0);
        Grid.SetColumn(v, 1);
        grid.Children.Add(k);
        grid.Children.Add(v);
        return grid;
    }

    static Border Card(Control content) =>
        new()
        {
            Background = CardBrush,
            BorderBrush = BorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16, 14),
            Child = content,
        };

    async Task SaveNicknameAsync()
    {
        try
        {
            var name = nicknameBox.Text?.Trim() ?? "";
            var account = Account.Offline(name);
            var accounts = store.Config.Accounts;
            var existing = accounts.FirstOrDefault(a => a.Key == account.Key);
            if (existing is null)
                accounts.Add(account);
            store.Config.SelectedAccount = account.Key;
            await store.Save();
            nicknameHint.Text = $"已保存昵称：{name}";
        }
        catch (Exception error)
        {
            nicknameHint.Text = error.Message;
        }
    }
}
