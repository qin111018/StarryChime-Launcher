// ============================================================================
// 文件说明 / File Overview
// ----------------------------------------------------------------------------
// 安装程序入口：默认走图形向导；带 --uninstall 时不走界面，直接清干净。
// Setup entry point: the graphical wizard by default; with --uninstall it
// removes the installation without showing any UI.
// ============================================================================

namespace StarryChimeSetup;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase)))
        {
            Installer.Uninstall();
            return;
        }
        // 静默安装：给服主批量部署用，也给自动化测试用。
        // --silent [--dir=<路径>] [--desktop] [--launch]
        // Silent install for bulk deployment and automated tests.
        if (args.Any(a => a.Equals("--silent", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var dir =
                    args.FirstOrDefault(a => a.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase))
                        ?["--dir=".Length..]
                    ?? Installer.DefaultDirectory;
                var desktop = args.Any(a => a.Equals("--desktop", StringComparison.OrdinalIgnoreCase));
                Installer.Install(dir, desktop, null);
                if (args.Any(a => a.Equals("--launch", StringComparison.OrdinalIgnoreCase)))
                    Installer.Launch(dir);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("安装失败：" + ex.Message);
                Environment.ExitCode = 1;
            }
            return;
        }
        Application.Run(new SetupForm());
    }
}
