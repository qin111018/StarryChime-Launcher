using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using CMCLauncher.AndroidHost;
using FluentAvalonia.Styling;

namespace CMCLauncher.Avalonia;

/// <summary>Android 单视图应用入口：桌面端的 Window 无法在 Android 上实例化，这里装载手机专用页面。</summary>
public sealed class App : global::Avalonia.Application
{
    public override void Initialize()
    {
        PrepareBundledFiles();
        RequestedThemeVariant = ThemeVariant.Light;
        Styles.Add(new FluentAvaloniaTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is ISingleViewApplicationLifetime single)
            single.MainView = new AndroidHomeView();
        base.OnFrameworkInitializationCompleted();
    }

    // APK 内的文件不在文件系统上，而 CMCLauncher.Core 是从 AppContext.BaseDirectory 或
    // CMC_SERVER_EDITION 指向的位置读 server-edition.json 与 LOGO 的，所以启动时先把
    // 内嵌的那几份解到应用私有目录，再把环境变量指过去。
    static void PrepareBundledFiles()
    {
        try
        {
            var filesDir = global::Android.App.Application.Context.FilesDir?.AbsolutePath;
            if (string.IsNullOrEmpty(filesDir))
                return;
            var bundle = Path.Combine(filesDir, "bundle");
            var assets = Path.Combine(bundle, "assets");
            Directory.CreateDirectory(assets);
            var assembly = typeof(App).Assembly;

            var logo = Path.Combine(assets, "cmc-logo.png");
            Extract(assembly, "AndroidBundle/assets/cmc-logo.png", logo);

            var jsonText = ReadText(assembly, "AndroidBundle/server-edition.json");
            if (jsonText is null)
                return;
            var configPath = Path.Combine(bundle, "server-edition.json");
            try
            {
                var root = System.Text.Json.Nodes.JsonNode.Parse(jsonText)?.AsObject();
                if (root is not null)
                {
                    if (File.Exists(logo))
                        root["logoFile"] = logo.Replace('\\', '/');
                    root["iconFile"] = "";
                    jsonText = root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
                }
            }
            catch
            {
                // 配置解析失败就按原样落盘，让 Core 自行回退默认值。
            }
            File.WriteAllText(configPath, jsonText);
            Environment.SetEnvironmentVariable("CMC_SERVER_EDITION", configPath);
        }
        catch
        {
            // 资源解包失败不阻断启动，Core 会回退到内置默认配置。
        }
    }

    static void Extract(System.Reflection.Assembly assembly, string name, string target)
    {
        try
        {
            using var stream = assembly.GetManifestResourceStream(name);
            if (stream is null)
                return;
            using var file = File.Create(target);
            stream.CopyTo(file);
        }
        catch
        {
            // 忽略：页面会在缺少 LOGO 时回退到文字。
        }
    }

    static string? ReadText(System.Reflection.Assembly assembly, string name)
    {
        try
        {
            using var stream = assembly.GetManifestResourceStream(name);
            if (stream is null)
                return null;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch
        {
            return null;
        }
    }
}
