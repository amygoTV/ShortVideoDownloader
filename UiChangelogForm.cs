using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using VideoDownloader.Services;
using VideoDownloader.UI;

namespace VideoDownloader
{
    /// <summary>
    /// 更新日志窗口：读取随程序发布的 CHANGELOG.md，展示完整版本迭代记录。
    /// v1.1.0 起，设置页「自动更新」卡片提供入口。
    /// </summary>
    public sealed class UiChangelogForm : Form
    {
        public UiChangelogForm()
        {
            Text = "更新日志 · " + AppVersion.Display;
            ClientSize = new Size(780, 640);
            MinimumSize = new Size(620, 460);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bg;
            Font = Theme.FontUi;
            Icon = AppIcons.MakeIcon();

            var title = new Label
            {
                Text = "  更新日志", Font = Theme.FontTitle, ForeColor = Theme.Text,
                Dock = DockStyle.Top, Height = 52, Padding = new Padding(16, 12, 0, 0)
            };
            var subtitle = new Label
            {
                Text = $"  当前版本 {AppVersion.Display} · {AppVersion.Released} · 程序集 {AppVersion.AssemblyVersionText}",
                Dock = DockStyle.Top, Height = 30, ForeColor = Theme.AccentText,
                Padding = new Padding(18, 6, 0, 0)
            };

            var scroller = new ThemedScrollPanel
            {
                Dock = DockStyle.Fill, BackColor = Theme.Surface, Padding = new Padding(0)
            };
            var body = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(700, 0),
                Location = new Point(20, 14),
                Margin = new Padding(20, 14, 20, 20),
                Font = new Font("Microsoft YaHei UI", 10F),
                ForeColor = Theme.Text,
                BackColor = Color.Transparent,
                Text = AppVersion.ReadChangelog()
            };
            scroller.Controls.Add(body);
            body.BringToFront();

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Theme.Elevated, Padding = new Padding(12) };
            var openFile = FlatButton.Secondary("打开 CHANGELOG.md", "folder");
            openFile.Width = 170; openFile.Dock = DockStyle.Right;
            openFile.Click += (_, _) =>
            {
                try
                {
                    if (File.Exists(AppVersion.ChangelogPath))
                        Process.Start(new ProcessStartInfo(AppVersion.ChangelogPath) { UseShellExecute = true });
                    else
                        MessageBox.Show(this, "未找到 CHANGELOG.md：" + AppVersion.ChangelogPath, "提示");
                }
                catch (Exception ex) { MessageBox.Show(this, "打开失败：" + ex.Message, "提示"); }
            };
            var close = FlatButton.Primary("关闭", "check");
            close.Width = 96; close.Dock = DockStyle.Right;
            close.Click += (_, _) => Close();
            bottom.Controls.Add(close);
            bottom.Controls.Add(openFile);

            Controls.Add(scroller);
            Controls.Add(subtitle);
            Controls.Add(title);
            Controls.Add(bottom);
        }
    }
}
