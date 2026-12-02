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
    private MdiClient _mdiClient;
    private ToolStripMenuItem _windowMenu;
    private ToolStripMenuItem _cascadeMenu;
    private ToolStripMenuItem _tileHMenu;
    private ToolStripMenuItem _tileVMenu;
    private ToolStripMenuItem _closeAllMenu;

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

        foreach (var c in Controls.OfType<MdiClient>())
        {
            _mdiClient = c;
            c.BackColor = Theme.Abyss;
            c.Dock = DockStyle.Fill;
        }

        var menu = new MenuStrip { Font = Theme.FontUi };
        _windowMenu = new ToolStripMenuItem("窗口(&W)") { Name = "windowMenu" };
        _cascadeMenu = new ToolStripMenuItem("层叠", null, (_, _) => LayoutMdi(MdiLayout.Cascade));
        _tileHMenu = new ToolStripMenuItem("水平平铺", null, (_, _) => LayoutMdi(MdiLayout.TileHorizontal));
        _tileVMenu = new ToolStripMenuItem("垂直平铺", null, (_, _) => LayoutMdi(MdiLayout.TileVertical));
        _closeAllMenu = new ToolStripMenuItem("关闭所有子窗口", null, (_, _) =>
        {
            foreach (var child in MdiChildren.ToList())
                if (child != MainForm) child.Close();
        });
        _windowMenu.DropDownItems.Add(_cascadeMenu);
        _windowMenu.DropDownItems.Add(_tileHMenu);
        _windowMenu.DropDownItems.Add(_tileVMenu);
        _windowMenu.DropDownItems.Add(new ToolStripSeparator());
        _windowMenu.DropDownItems.Add(_closeAllMenu);
        menu.Items.Add(_windowMenu);
        menu.MdiWindowListItem = _windowMenu;
        MainMenuStrip = menu;
        Controls.Add(menu);
        RefreshLanguage();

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
        Resize += (_, _) => FitMainChild();
        FormClosed += (_, _) => { _launchTimer.Stop(); MdiShell.Host = null; };
    }

    /// <summary>刷新 MDI 宿主菜单文字（主工作区切换语言时同步调用）。</summary>
    public void RefreshLanguage()
    {
        if (_windowMenu == null) return;
        _windowMenu.Text = L10n.T("menu.window");
        _cascadeMenu.Text = L10n.T("menu.cascade");
        _tileHMenu.Text = L10n.T("menu.tileH");
        _tileVMenu.Text = L10n.T("menu.tileV");
        _closeAllMenu.Text = L10n.T("menu.closeAll");
    }

    /// <summary>
    /// 把主工作区精确贴合 MdiClient。
    /// .NET Framework 下无边框 MDI 子窗体设为 Maximized 时，Windows 仍按带标题栏的
    /// 非客户区计算位置，导致子窗体比 MdiClient 上移约 29px —— 顶栏被菜单/标题栏裁掉。
    /// 改为 Normal + 显式 Bounds，宿主缩放时重新贴合即可彻底避免。
    /// </summary>
    private void FitMainChild()
    {
        if (MainForm == null || MainForm.IsDisposed) return;
        if (_mdiClient == null || _mdiClient.IsDisposed) return;
        var rect = _mdiClient.ClientRectangle;
        if (rect.Width <= 0 || rect.Height <= 0) return;
        if (MainForm.WindowState != FormWindowState.Normal)
            MainForm.WindowState = FormWindowState.Normal;
        var desired = new Rectangle(rect.Location, rect.Size);
        if (MainForm.Bounds != desired) MainForm.Bounds = desired;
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
        MainForm.Show();
        FitMainChild();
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
