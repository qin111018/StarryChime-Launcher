// ============================================================================
// 文件说明 / File Overview
// ----------------------------------------------------------------------------
// 安装/卸载的全部实际动作：解包载荷、建快捷方式、登记卸载项、写卸载脚本。
// 界面只管画和点，脏活都在这里。
//
// Everything the installer actually does: unpack the payload, create shortcuts,
// register an uninstall entry, and write the uninstall script. The form only
// paints and clicks.
// ============================================================================

using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using Microsoft.Win32;

namespace StarryChimeSetup;

static class Installer
{
    public const string AppName = "星空长鸣启动器";
    public const string LauncherExe = "CMCLauncher.exe";
    public const string UninstallKeyName = "StarryChimeLauncher";
    const string PayloadResource = "payload.zip";

    // 默认装到用户目录，不需要管理员权限，也不往 Program Files 里塞东西。
    // Installs under the user profile: no elevation, nothing dropped into
    // Program Files.
    public static string DefaultDirectory =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            "StarryChimeLauncher"
        );

    public static string StartMenuFolder =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft",
            "Windows",
            "Start Menu",
            "Programs",
            "星空长鸣"
        );

    public static string DesktopShortcut =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            AppName + ".lnk"
        );

    // 载荷里的文件条目数，界面用它算百分比。
    // Entry count in the payload, used by the form to compute percentages.
    public static int PayloadEntryCount()
    {
        using var stream = OpenPayload();
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        return zip.Entries.Count(e => !string.IsNullOrEmpty(e.Name));
    }

    static Stream OpenPayload() =>
        Assembly
            .GetExecutingAssembly()
            .GetManifestResourceStream(PayloadResource)
        ?? throw new InvalidOperationException("安装包内置的启动器文件丢失，请重新下载安装包。");

    // 执行安装。progress 报告 0–100，stage 报告当前在干嘛。
    // Runs the install; progress reports 0–100 and stage describes the step.
    public static void Install(
        string directory,
        bool desktopShortcut,
        IProgress<(int Percent, string Stage)>? progress
    )
    {
        directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(directory);

        using var stream = OpenPayload();
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var entries = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
        var done = 0;
        foreach (var entry in entries)
        {
            var target = Path.GetFullPath(Path.Combine(directory, entry.FullName));
            // 防目录穿越：解包目标必须仍在安装目录内。
            // Guards against path traversal: every target stays inside the install dir.
            if (!target.StartsWith(directory, StringComparison.OrdinalIgnoreCase))
                continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
            done++;
            if (done % 4 == 0 || done == entries.Count)
                progress?.Report((
                    2 + (int)(88.0 * done / Math.Max(1, entries.Count)),
                    $"正在解包 {done}/{entries.Count}"
                ));
        }

        progress?.Report((90, "正在创建快捷方式"));
        var exe = Path.Combine(directory, LauncherExe);
        Directory.CreateDirectory(StartMenuFolder);
        CreateShortcut(Path.Combine(StartMenuFolder, AppName + ".lnk"), exe, directory);
        if (desktopShortcut)
            CreateShortcut(DesktopShortcut, exe, directory);

        progress?.Report((94, "正在登记卸载信息"));
        WriteUninstallEntry(directory);
        WriteUninstallScript(directory);

        progress?.Report((100, "安装完成"));
    }

    // 用 WScript.Shell 建 .lnk，避免自己 P/Invoke IShellLink。
    // Creates the .lnk through WScript.Shell instead of P/Invoking IShellLink.
    static void CreateShortcut(string linkPath, string target, string workingDirectory)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("系统缺少 WScript.Shell，无法创建快捷方式。");
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic link = shell.CreateShortcut(linkPath);
        link.TargetPath = target;
        link.WorkingDirectory = workingDirectory;
        link.IconLocation = target + ",0";
        link.Description = AppName;
        link.Save();
    }

    static void WriteUninstallEntry(string directory)
    {
        using var key = Registry.CurrentUser.CreateSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + UninstallKeyName
        );
        key.SetValue("DisplayName", AppName);
        key.SetValue("DisplayVersion", "0.1.1-beta");
        key.SetValue("Publisher", "星空长鸣");
        key.SetValue("DisplayIcon", Path.Combine(directory, LauncherExe));
        key.SetValue("InstallLocation", directory);
        key.SetValue("UninstallString", "cmd.exe /c \"\"" + Path.Combine(directory, "uninstall.cmd") + "\"\"");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        try
        {
            var sizeKb = new DirectoryInfo(directory)
                .EnumerateFiles("*", SearchOption.AllDirectories)
                .Sum(f => f.Length) / 1024L;
            key.SetValue("EstimatedSize", (int)sizeKb, RegistryValueKind.DWord);
        }
        catch
        {
            // 体积只是显示用，算不出来不影响安装。
            // The size is decorative; failing to compute it never blocks install.
        }
    }

    // 卸载脚本：先退进程，再删快捷方式与注册表项，最后删自己所在的目录。
    // 目标是只删程序，玩家的实例、存档与设置一律保留。
    // The uninstall script stops the launcher, removes shortcuts and the registry
    // entry, then deletes its own folder — leaving instances, saves and settings
    // untouched on purpose.
    static void WriteUninstallScript(string directory)
    {
        var script = string.Join(
            "\r\n",
            "@echo off",
            "chcp 65001 >nul",
            "taskkill /f /im " + LauncherExe + " >nul 2>&1",
            "reg delete \"HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\"
                + UninstallKeyName
                + "\" /f >nul 2>&1",
            "del \"" + DesktopShortcut + "\" >nul 2>&1",
            "del \"" + Path.Combine(StartMenuFolder, AppName + ".lnk") + "\" >nul 2>&1",
            "rd \"" + StartMenuFolder + "\" >nul 2>&1",
            "cd /d \"%TEMP%\"",
            "timeout /t 1 /nobreak >nul",
            "rd /s /q \"%~dp0\"",
            "exit /b 0",
            ""
        );
        File.WriteAllText(Path.Combine(directory, "uninstall.cmd"), script, new System.Text.UTF8Encoding(false));
    }

    // 卸载：界面版走这里；命令行 --uninstall 也走这里。
    // Uninstall: reached from the wizard and from --uninstall.
    public static void Uninstall()
    {
        var directory = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + UninstallKeyName,
                throwOnMissingSubKey: false
            );
            foreach (
                var link in new[]
                {
                    DesktopShortcut,
                    Path.Combine(StartMenuFolder, AppName + ".lnk"),
                }
            )
            {
                if (File.Exists(link))
                    File.Delete(link);
            }
            if (Directory.Exists(StartMenuFolder) && !Directory.EnumerateFileSystemEntries(StartMenuFolder).Any())
                Directory.Delete(StartMenuFolder);
            MessageBox.Show(
                "已删除快捷方式与卸载登记。\n程序目录可手动删除：\n" + directory,
                AppName,
                MessageBoxButtons.OK,
                MessageBoxIcon.Information
            );
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "卸载未完全成功：" + ex.Message,
                AppName,
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning
            );
        }
    }

    public static void Launch(string directory)
    {
        var exe = Path.Combine(directory, LauncherExe);
        if (File.Exists(exe))
            Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = directory, UseShellExecute = true });
    }
}
