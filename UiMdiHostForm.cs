using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using VideoDownloader.Services;
using VideoDownloader.UI;

namespace VideoDownloader;

/// <summary>
/// 应用主框架（MDI 容器）。单例运行下只有一个宿主窗口。
/// 主工作区 UiMainForm 作为一个最大化、无边框的 MDI 子窗体存在；
/// 其它功能窗口（浏览器、解析、日志、设置等）也都是 MDI 子窗体，
/// 只有登录窗口保持独立顶层对话框。
/// </summary>
public sealed class UiMdiHostForm : Form
{
    public UiMainForm MainForm { get; private set; }
    private readonly Timer _launchTimer = new Timer { Interval = 600 };

    public UiMdiHostForm()
    {
        IsMdiContainer = true;
        Text = Theme.AppTitle;
        Icon = AppIcons.MakeIcon();
        ClientSize = new Size(1280, 900);
        MinimumSize = new Size(1060, 900);
        WindowState = FormWindowState.Maximized;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Abyss;
        Font = Theme.FontUi;

        foreach (Control c in Controls.OfType<MdiClient>())
        {
            c.BackColor = Theme.Abyss;
            c.Dock = DockStyle.Fill;
        }

        var menu = new MenuStrip { Font = Theme.FontUi };
        var windowMenu = new ToolStripMenuItem("窗口(&W)") { Name = "windowMenu" };
        windowMenu.DropDownItems.Add(new ToolStripMenuItem("层叠", null, (_, _) => LayoutMdi(MdiLayout.Cascade)));
        windowMenu.DropDownItems.Add(new ToolStripMenuItem("水平平铺", null, (_, _) => LayoutMdi(MdiLayout.TileHorizontal)));
        windowMenu.DropDownItems.Add(new ToolStripMenuItem("垂直平铺", null, (_, _) => LayoutMdi(MdiLayout.TileVertical)));
        windowMenu.DropDownItems.Add(new ToolStripSeparator());
        var closeAll = new ToolStripMenuItem("关闭所有子窗口", null, (_, _) =>
        {
            foreach (var child in MdiChildren.ToList())
                if (child != MainForm) child.Close();
        });
        windowMenu.DropDownItems.Add(closeAll);
        menu.Items.Add(windowMenu);
        menu.MdiWindowListItem = windowMenu;
        MainMenuStrip = menu;
        Controls.Add(menu);

        _launchTimer.Tick += (_, _) =>
        {
            var args = SingleInstance.TakePending();
            if (args != null) HandleLaunchArgs(args);
        };
        Shown += (_, _) =>
        {
            CreateMainChild();
            _launchTimer.Start();
            var args = SingleInstance.TakePending();
            if (args != null) HandleLaunchArgs(args);
        };
        FormClosed += (_, _) => { _launchTimer.Stop(); MdiShell.Host = null; };
    }

    private void CreateMainChild()
    {
        if (MainForm != null) return;
        MainForm = new UiMainForm
        {
            MdiParent = this,
            FormBorderStyle = FormBorderStyle.None,
            ControlBox = false,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false,
            Text = "主工作区"
        };
        MainForm.WindowState = FormWindowState.Maximized;
        MainForm.Show();
        MainForm.BringToFront();
    }

    /// <summary>把第二个实例带来的启动参数交给正在运行的主工作区。</summary>
    public void HandleLaunchArgs(string[] args)
    {
        if (MainForm == null || MainForm.IsDisposed) return;
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        MainForm.HandleLaunchArgs(args);
    }
}

/// <summary>MDI 子窗口的统一入口，替代原来的 ShowDialog(this)。</summary>
public static class MdiShell
{
    public static UiMdiHostForm Host { get; internal set; }

    /// <summary>打开一个 MDI 子窗体；关闭后通过 onClosed 回传结果。无宿主时退化为普通窗体。</summary>
    public static T Open<T>(T form, Action<T> onClosed = null) where T : Form
    {
        if (form == null) throw new ArgumentNullException(nameof(form));
        FormClosedEventHandler handler = null;
        handler = (_, _) =>
        {
            form.FormClosed -= handler;
            onClosed?.Invoke(form);
        };
        form.FormClosed += handler;

        if (Host != null && !Host.IsDisposed)
        {
            form.MdiParent = Host;
            form.Show();
            form.BringToFront();
        }
        else
        {
            form.Show();
        }
        return form;
    }

    /// <summary>登录窗口不是 MDI 子窗体：给它一个合适的顶层 Owner。</summary>
    public static Form DialogOwner => Host != null && !Host.IsDisposed ? Host : Form.ActiveForm;
}
