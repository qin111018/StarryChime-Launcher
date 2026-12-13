// ============================================================================
// 文件说明 / File Overview
// ----------------------------------------------------------------------------
// 安装向导界面：一页搞定 —— 选目录、勾快捷方式、点开始、看进度条。
// 不玩「下一步 / 下一步 / 完成」那一套，玩家多点两下就装好了。
//
// The setup wizard UI: one page — pick a folder, tick shortcuts, hit install,
// watch the bar. No next-next-finish ceremony.
// ============================================================================

using System.Drawing.Drawing2D;

namespace StarryChimeSetup;

sealed class SetupForm : Form
{
    static readonly Color Brand = Color.FromArgb(35, 78, 60);
    static readonly Color BrandLight = Color.FromArgb(58, 110, 86);
    static readonly Color Accent = Color.FromArgb(46, 107, 84);

    readonly TextBox pathBox = new();
    readonly CheckBox desktopBox = new();
    readonly CheckBox launchBox = new();
    readonly ProgressBar bar = new();
    readonly Label status = new();
    readonly Button installButton = new();

    bool installed;
    bool busy;

    public SetupForm()
    {
        Text = Installer.AppName + " 安装程序";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(620, 362);
        BackColor = Color.FromArgb(249, 250, 248);
        Font = new Font("Segoe UI", 9f);
        AutoScaleMode = AutoScaleMode.Dpi;
        try
        {
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch
        {
            // 没有图标也能装，不值得为此报错。
            // A missing icon is cosmetic only.
        }

        BuildHeader();
        BuildBody();
        AcceptButton = installButton;
        // 打开时不要把路径整段选中，蓝底看着像出了错。
        // Do not start with the whole path selected; the blue highlight reads as an error.
        Shown += (_, _) =>
        {
            pathBox.SelectionLength = 0;
            pathBox.SelectionStart = pathBox.TextLength;
        };
    }

    void BuildHeader()
    {
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 96,
            BackColor = Brand,
            Padding = new Padding(24, 18, 24, 18),
        };
        header.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(60, BrandLight), 3);
            e.Graphics.DrawLine(pen, 0, header.Height - 2, header.Width, header.Height - 2);
        };

        var logo = new PictureBox
        {
            Size = new Size(56, 56),
            Location = new Point(24, 20),
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.Transparent,
        };
        try
        {
            using var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            if (icon is not null)
                logo.Image = icon.ToBitmap();
        }
        catch
        {
            // 同上：图标缺失忽略。
        }

        var title = new Label
        {
            Text = Installer.AppName,
            ForeColor = Color.White,
            Font = new Font("Segoe UI Semibold", 18f),
            AutoSize = true,
            Location = new Point(94, 18),
            BackColor = Color.Transparent,
        };
        var subtitle = new Label
        {
            Text = "服务器整合包 · 装好即玩 · 模组自动对齐",
            ForeColor = Color.FromArgb(198, 226, 212),
            Font = new Font("Segoe UI", 9.5f),
            AutoSize = true,
            Location = new Point(96, 52),
            BackColor = Color.Transparent,
        };

        header.Controls.Add(logo);
        header.Controls.Add(title);
        header.Controls.Add(subtitle);
        Controls.Add(header);
    }

    void BuildBody()
    {
        var body = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(26, 22, 26, 20),
            BackColor = Color.Transparent,
        };

        var pathLabel = new Label
        {
            Text = "安装位置",
            AutoSize = true,
            Location = new Point(26, 18),
            ForeColor = Color.FromArgb(48, 49, 69),
            Font = new Font("Segoe UI Semibold", 10f),
        };

        pathBox.Text = Installer.DefaultDirectory;
        pathBox.Location = new Point(26, 44);
        pathBox.Size = new Size(462, 26);
        pathBox.BorderStyle = BorderStyle.FixedSingle;

        var browse = new Button
        {
            Text = "浏览…",
            Location = new Point(496, 43),
            Size = new Size(72, 28),
        };
        browse.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog
            {
                Description = "选择安装位置",
                SelectedPath = Directory.Exists(pathBox.Text) ? pathBox.Text : Installer.DefaultDirectory,
                ShowNewFolderButton = true,
            };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                pathBox.Text = Path.Combine(dialog.SelectedPath, "StarryChimeLauncher");
        };

        desktopBox.Text = "在桌面创建快捷方式";
        desktopBox.Checked = true;
        desktopBox.AutoSize = true;
        desktopBox.Location = new Point(26, 86);
        desktopBox.ForeColor = Color.FromArgb(48, 49, 69);

        launchBox.Text = "安装完成后立即启动";
        launchBox.Checked = true;
        launchBox.AutoSize = true;
        launchBox.Location = new Point(26, 112);
        launchBox.ForeColor = Color.FromArgb(48, 49, 69);

        var hint = new Label
        {
            Text = "安装到当前用户目录，不需要管理员权限。卸载只删程序，游戏实例、存档与设置都会保留。",
            AutoSize = false,
            Size = new Size(542, 34),
            Location = new Point(26, 142),
            ForeColor = Color.FromArgb(122, 126, 136),
            Font = new Font("Segoe UI", 8.5f),
        };

        bar.Location = new Point(26, 188);
        bar.Size = new Size(542, 10);
        bar.Style = ProgressBarStyle.Continuous;
        bar.Minimum = 0;
        bar.Maximum = 100;
        bar.Value = 0;

        status.Text = "准备就绪";
        status.AutoSize = false;
        status.Size = new Size(400, 22);
        status.Location = new Point(26, 206);
        status.ForeColor = Color.FromArgb(96, 100, 110);

        installButton.Text = "开始安装";
        installButton.Size = new Size(136, 40);
        installButton.Location = new Point(432, 206);
        installButton.FlatStyle = FlatStyle.Flat;
        installButton.FlatAppearance.BorderSize = 0;
        installButton.BackColor = Accent;
        installButton.ForeColor = Color.White;
        installButton.Font = new Font("Segoe UI Semibold", 10f);
        installButton.Cursor = Cursors.Hand;
        installButton.Click += async (_, _) => await OnPrimaryAsync();

        body.Controls.AddRange(
            new Control[]
            {
                pathLabel,
                pathBox,
                browse,
                desktopBox,
                launchBox,
                hint,
                bar,
                status,
                installButton,
            }
        );
        Controls.Add(body);
        body.BringToFront();

        // 圆角按钮：WinForms 默认是方角，看着太像 2010 年的东西。
        // Rounded button: the default square corners look dated.
        installButton.Paint += (_, e) => RoundedCorners(e, installButton, 6);
    }

    static void RoundedCorners(PaintEventArgs e, Control control, int radius)
    {
        var path = new GraphicsPath();
        var rect = new Rectangle(0, 0, control.Width, control.Height);
        path.AddArc(rect.Left, rect.Top, radius * 2, radius * 2, 180, 90);
        path.AddArc(rect.Right - radius * 2, rect.Top, radius * 2, radius * 2, 270, 90);
        path.AddArc(rect.Right - radius * 2, rect.Bottom - radius * 2, radius * 2, radius * 2, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - radius * 2, radius * 2, radius * 2, 90, 90);
        path.CloseFigure();
        control.Region = new Region(path);
    }

    async Task OnPrimaryAsync()
    {
        if (busy)
            return;
        if (installed)
        {
            if (launchBox.Checked)
                Installer.Launch(pathBox.Text);
            Close();
            return;
        }

        var target = pathBox.Text.Trim();
        if (target.Length == 0)
        {
            MessageBox.Show(this, "请先选择安装位置。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        busy = true;
        SetInputsEnabled(false);
        installButton.Text = "安装中…";
        installButton.BackColor = BrandLight;
        bar.Value = 0;
        status.Text = "正在准备…";

        var progress = new Progress<(int Percent, string Stage)>(update =>
        {
            bar.Value = Math.Clamp(update.Percent, 0, 100);
            status.Text = update.Stage;
        });

        try
        {
            var desktop = desktopBox.Checked;
            await Task.Run(() => Installer.Install(target, desktop, progress));
            installed = true;
            bar.Value = 100;
            status.Text = "安装完成，可以开始玩了。";
            installButton.Text = launchBox.Checked ? "启动并关闭" : "关闭";
            installButton.BackColor = Accent;
            installButton.Enabled = true;
            if (launchBox.Checked)
            {
                await Task.Delay(400);
                Installer.Launch(target);
                Close();
            }
        }
        catch (Exception ex)
        {
            status.Text = "安装失败：" + ex.Message;
            installButton.Text = "重试";
            installButton.BackColor = Accent;
            SetInputsEnabled(true);
            MessageBox.Show(
                this,
                "安装没有完成：\n" + ex.Message + "\n\n可以换一个安装位置再试一次。",
                Text,
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning
            );
        }
        finally
        {
            busy = false;
        }
    }

    void SetInputsEnabled(bool enabled)
    {
        pathBox.Enabled = enabled;
        desktopBox.Enabled = enabled;
        launchBox.Enabled = enabled;
        installButton.Enabled = enabled;
    }
}
