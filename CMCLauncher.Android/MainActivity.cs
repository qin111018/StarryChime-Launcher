using Android.App;
using Android.Content.PM;
using Avalonia;
using Avalonia.Android;
using CMCLauncher.Avalonia;

[assembly: global::Android.App.UsesPermission(global::Android.Manifest.Permission.Internet)]
[assembly: global::Android.App.UsesPermission(global::Android.Manifest.Permission.AccessNetworkState)]

namespace CMCLauncher.AndroidHost;

[Activity(
    Label = "星空长鸣启动器",
    Theme = "@style/Theme.AppCompat.Light.NoActionBar",
    Icon = "@mipmap/appicon",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation
        | ConfigChanges.ScreenSize
        | ConfigChanges.UiMode
        | ConfigChanges.ScreenLayout
        | ConfigChanges.SmallestScreenSize
        | ConfigChanges.Keyboard
        | ConfigChanges.KeyboardHidden
        | ConfigChanges.Navigation)]
public class MainActivity : AvaloniaMainActivity<App>
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        return base.CustomizeAppBuilder(builder).WithInterFont();
    }
}
