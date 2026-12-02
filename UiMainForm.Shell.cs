using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using VideoDownloader.UI;

namespace VideoDownloader;

/// <summary>
/// UiMainForm 的外壳：左侧导航栏 + 右侧多页面内容区。
/// 原 BuildLayout() 构建的下载工作区（_root）作为“首页”页面嵌入，业务代码零改动。
/// </summary>
public sealed partial class UiMainForm
{
    // ── 外壳控件 ──
    private Panel _shellBody;
    private Panel _navPanel;
    private Panel _contentPanel;
    // 页面宿主：只承载各功能页，切页的 BringToFront 不影响同为内容区子控件的日志栏。
    private Panel _pagesHost;
    private FlatButton _themeButton;
    private LanguageMenu _languageButton;
    private Label _topPageTitle;
    private Label _topAbout;
    private readonly System.Collections.Generic.Dictionary<string, Label> _pageLoginLabels =
        new System.Collections.Generic.Dictionary<string, Label>();
    private readonly Dictionary<string, FlatButton> _pageLoginButtons = new Dictionary<string, FlatButton>();
    private readonly Dictionary<string, Panel> _pages = new Dictionary<string, Panel>();
    private readonly Dictionary<string, NavButton> _navButtons = new Dictionary<string, NavButton>();
    // 页面文本绑定：创建时用中文占位，语言切换时统一按 L10n 重新求值。
    // 用 Func<string> 而非字符串，能同时覆盖「固定词条」和「带数量/版本号的动态文本」。
    private readonly Dictionary<Control, Func<string>> _locBindings = new Dictionary<Control, Func<string>>();
    private readonly Dictionary<ThemedCombo, Func<ComboOption[]>> _locComboBindings =
        new Dictionary<ThemedCombo, Func<ComboOption[]>>();
    // 收藏页的列表类型选择器（喜欢 / 收藏 / 合集），RunManagedList 读取其选中项
    private ThemedCombo _favoriteTabCombo;
    // 任务档案头像追更提示（ToolTip 必须长期持有，不能是局部变量）
    private readonly ToolTip _authorChaseTip = new ToolTip { AutoPopDelay = 8000, InitialDelay = 350 };
    // 任务中心：共享首页队列数据源，展示进度/状态/失败明细
    private DataGridView _taskGrid;
    private Label _taskStatsLabel;
    private Label _taskSubLabel;
    private FlowLayoutPanel _taskAuthorPanel;
    private string _currentPage = "home";
    // 命令行自检专用：自检模拟点击语言菜单时必须只改内存语言，不能把测试语言写入 settings.ini。
    // 真实用户点击仍会正常保存偏好。
    internal static bool SuppressLanguageSave;

    // 平台色
    private static readonly Color NavDouyin = Color.FromArgb(0xFE, 0x2C, 0x55);
    private static readonly Color NavBili = Color.FromArgb(0xFB, 0x72, 0x9D);
    private static readonly Color NavYoutube = Color.FromArgb(0xFF, 0x33, 0x33);
    private static readonly Color NavX = Color.FromArgb(0x1D, 0x9B, 0xF0);
    private static readonly Color NavTiktok = Color.FromArgb(0x25, 0xF4, 0xD4);
    private static readonly Color NavTelegram = Color.FromArgb(0x2A, 0xAB, 0xEE);

    /// <summary>导航条目定义。</summary>
    private sealed class NavDef
    {
        public string Key, TextKey, Icon, GroupKey;
        public Color Accent;
        public string Text => L10n.T(TextKey);
        public string GroupText => L10n.T(GroupKey);
    }

    private static readonly NavDef[] NavItems =
    {
        new NavDef { Key = "home",      TextKey = "nav.home",      Icon = "home",     GroupKey = "nav.workspace", Accent = Theme.Cyan },
        new NavDef { Key = "douyin",    TextKey = "nav.douyin",    Icon = "douyin",   GroupKey = "nav.platform", Accent = NavDouyin },
        new NavDef { Key = "xiaohongshu", TextKey = "nav.xiaohongshu", Icon = "xiaohongshu", GroupKey = "nav.platform", Accent = Color.FromArgb(0xFF, 0x24, 0x44) },
        new NavDef { Key = "bilibili",  TextKey = "nav.bilibili",  Icon = "bili",     GroupKey = "nav.platform", Accent = NavBili },
        new NavDef { Key = "youtube",   TextKey = "nav.youtube",   Icon = "youtube",  GroupKey = "nav.platform", Accent = NavYoutube },
        new NavDef { Key = "x",         TextKey = "nav.x",         Icon = "x",        GroupKey = "nav.platform", Accent = NavX },
        new NavDef { Key = "tiktok",    TextKey = "nav.tiktok",    Icon = "tiktok",   GroupKey = "nav.platform", Accent = NavTiktok },
        new NavDef { Key = "telegram",  TextKey = "nav.telegram",  Icon = "telegram", GroupKey = "nav.platform", Accent = NavTelegram },
        new NavDef { Key = "tasks",     TextKey = "nav.tasks",     Icon = "tasks",    GroupKey = "nav.manage", Accent = Theme.Violet },
        new NavDef { Key = "favorites", TextKey = "nav.favorites", Icon = "heart",    GroupKey = "nav.manage", Accent = Theme.Magenta },
        new NavDef { Key = "following", TextKey = "nav.following", Icon = "users",    GroupKey = "nav.manage", Accent = Theme.Amber },
        new NavDef { Key = "settings",  TextKey = "nav.settings",  Icon = "settings", GroupKey = "nav.manage", Accent = Theme.TextMuted },
    };

    /// <summary>构建外壳：把原下载工作区包成“首页”。</summary>
    private void BuildAppShell()
    {
        Text = Theme.AppTitle;

        var shell = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Tag = "bg" };
        Controls.Clear();
        Controls.Add(shell);

        // ── 顶部标题栏 ──
        var topBar = new Panel { Dock = DockStyle.Top, Height = 56, BackColor = Theme.Elevated, Tag = "elevated" };
        var logo = new Label
        {
            Text = "  ◆  " + L10n.T("app.name"), Dock = DockStyle.Left, Width = 190,
            Font = Theme.FontLogo, ForeColor = Theme.Cyan,
            TextAlign = ContentAlignment.MiddleLeft
        };
        BindText(logo, () => "  ◆  " + L10n.T("app.name"));
        _topPageTitle = new Label
        {
            Text = "  " + L10n.T("nav.home"), Dock = DockStyle.Fill, Font = new Font("Microsoft YaHei UI", 12F, FontStyle.Bold),
            ForeColor = Theme.Text, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(14, 0, 0, 0)
        };
        _themeButton = new FlatButton
        {
            Text = Theme.IsDark ? L10n.T("top.theme.light") : L10n.T("top.theme.dark"),
            Width = 96, Dock = DockStyle.Right, Height = 34
        };
        _themeButton.Click += (_, _) => ToggleTheme();
        _languageButton = new LanguageMenu
        {
            Width = 132, Dock = DockStyle.Right, Height = 34,
            AccessibleName = L10n.T("top.language")
        };
        _languageButton.LanguageSelected += code =>
        {
            L10n.Set(code);
            if (!SuppressLanguageSave) L10n.Save();
            RefreshLanguage();
        };
        // 右侧不重复品牌名（左侧 logo 已展示），改为展示当前页面的操作提示
        _topAbout = new Label
        {
            Text = L10n.T("app.tagline"), Dock = DockStyle.Right, Width = 210,
            ForeColor = Theme.TextMuted, TextAlign = ContentAlignment.MiddleRight
        };
        topBar.Controls.Add(_topPageTitle);
        topBar.Controls.Add(_topAbout);
        topBar.Controls.Add(_themeButton);
        topBar.Controls.Add(_languageButton);
        topBar.Controls.Add(logo);
        topBar.Paint += (_, e) =>
        {
            using (var pen = new Pen(Theme.Border))
                e.Graphics.DrawLine(pen, 0, topBar.Height - 1, topBar.Width, topBar.Height - 1);
        };

        _shellBody = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Tag = "bg" };

        // ── 左侧导航 ──
        _navPanel = new Panel { Dock = DockStyle.Left, Width = 200, BackColor = Theme.Elevated, Tag = "elevated" };
        BuildNav();

        // ── 右侧内容区 ──
        _contentPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Tag = "bg" };
        // 页面宿主与日志栏是内容区的两个子控件：页面 Fill，日志 Bottom。
        // 这样日志只占内容区底部，不覆盖左侧导航栏；切页 BringToFront 只作用于页面宿主内部。
        _pagesHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Tag = "bg" };

        var homePage = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(10), Tag = "bg" };
        _root.Dock = DockStyle.Fill;
        homePage.Controls.Add(_root);
        _pages["home"] = homePage;
        _pagesHost.Controls.Add(homePage);

        foreach (var def in NavItems)
            if (def.Key != "home")
                CreatePlatformPage(def);

        // ── 全局运行日志底栏 ──
        // 日志不属于任何页面：切换侧边导航时始终可见，后台任务的实时日志所有页面共享。
        // 挂在内容区（而非 _shellBody）内，Bottom 贴边且只在侧栏右侧，不跨越导航栏。
        var logDock = new Panel
        {
            Dock = DockStyle.Bottom, Height = 140, BackColor = Theme.Elevated,
            Padding = new Padding(10, 6, 10, 8), Tag = "elevated"
        };
        var logTitle = new Label
        {
            Text = "  " + L10n.T("card.log"), Dock = DockStyle.Top, Height = 24,
            Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontBody, FontStyle.Bold),
            ForeColor = Theme.AccentText, BackColor = Color.Transparent
        };
        BindText(logTitle, () => "  " + L10n.T("card.log"));
        LogBox.Dock = DockStyle.Fill;
        // Dock=Fill 先 Add 才能填满标题栏以下的区域。
        logDock.Controls.Add(LogBox);
        logDock.Controls.Add(logTitle);

        // Dock 规则：Fill 先 Add、Bottom 后 Add 才贴底；内容区先加页面宿主再加日志栏。
        _contentPanel.Controls.Add(_pagesHost);
        _contentPanel.Controls.Add(logDock);

        // 内容区先加（Fill）、导航后加（Left）才能贴左；两者都在日志栏之外，日志不会跨越侧栏。
        _shellBody.Controls.Add(_contentPanel);
        _shellBody.Controls.Add(_navPanel);

        shell.Controls.Add(_shellBody);
        shell.Controls.Add(topBar);

        // 首屏就填好任务统计与作者档案，避免第一次进任务中心看到空白
        RefreshTaskCenter();
    }

    /// <summary>创建平台/管理页面（实现在 Shell.Pages.cs）。</summary>
    private partial void CreatePlatformPage(NavDef def);
    private partial void RefreshPlatformCard(string key, bool loggedIn);

    /// <summary>构建左侧导航栏（分组 + 霓虹选中条）。</summary>
    private void BuildNav()
    {
        // 自绘滚动容器：避免原生 AutoScroll 的系统白色滚动条破坏深色主题
        var scroll = new ThemedScrollPanel { Dock = DockStyle.Fill, BackColor = Theme.Elevated, Tag = "elevated" };
        var stack = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown, WrapContents = false,
            Padding = new Padding(0, 12, 0, 12), BackColor = Theme.Elevated, Tag = "elevated"
        };

        string lastGroup = null;
        foreach (var def in NavItems)
        {
            if (def.GroupKey != lastGroup)
            {
                lastGroup = def.GroupKey;
                var groupLabel = new Label
                {
                    Text = "  " + def.GroupText, AutoSize = true,
                    Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontCaption, FontStyle.Bold),
                    ForeColor = Theme.TextMuted, Padding = new Padding(0, 16, 0, 6),
                    Margin = new Padding(0, 0, 0, 0),
                    Tag = "navgroup"   // 显式标记：多语言刷新时按标记定位，不依赖字号推断
                };
                stack.Controls.Add(groupLabel);
            }

            var btn = new NavButton(def.Text, def.Icon, def.Accent)
            {
                Width = 184, Height = 42, Margin = new Padding(8, 2, 8, 2)
            };
            btn.Click += (_, _) => ShowPage(def.Key, def.Text);
            _navButtons[def.Key] = btn;
            stack.Controls.Add(btn);
        }

        scroll.Controls.Add(stack);
        _navPanel.Controls.Add(scroll);

        var foot = new Panel { Dock = DockStyle.Bottom, Height = 74, BackColor = Theme.Elevated, Padding = new Padding(12), Tag = "elevated" };
        var statusIcon = new Label { Text = "●", Dock = DockStyle.Left, Width = 20, ForeColor = Theme.SuccessText, Font = new Font("Microsoft YaHei UI", 10F) };
        var statusText = new Label
        {
            Text = L10n.T("status.local") + "\n" + L10n.T("status.data"), Dock = DockStyle.Fill,
            ForeColor = Theme.TextMuted, Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontCaption)
        };
        BindText(statusText, () => L10n.T("status.local") + "\n" + L10n.T("status.data"));
        foot.Controls.Add(statusText);
        foot.Controls.Add(statusIcon);
        _navPanel.Controls.Add(foot);

        _navButtons["home"].Active = true;
    }

    /// <summary>切换页面。</summary>
    private void ShowPage(string key, string title)
    {
        if (!_pages.TryGetValue(key, out var page)) return;
        page.BringToFront();
        _currentPage = key;
        if (_topPageTitle != null) _topPageTitle.Text = "  " + title;
        foreach (var kv in _navButtons)
            kv.Value.Active = kv.Key == key;

        // 任务中心的数据源是共享队列与历史，进入页面时实时刷新一次
        if (key == "tasks") RefreshTaskCenter();
    }

    // ───────────────── 明暗主题（实时生效） ─────────────────

    // 切换前捕获的颜色，切换后用于把每个控件上的旧色映射到新色
    private Color[] _paletteBefore;

    private static Color[] Palette() => new[]
    {
        Theme.Bg, Theme.Surface, Theme.SurfaceAlt, Theme.Border,
        Theme.Text, Theme.TextMuted, Theme.Elevated, Theme.Abyss,
        Color.FromArgb(0x0E, Theme.Elevated.R, Theme.Elevated.G, Theme.Elevated.B)
    };

    private void CapturePalette() => _paletteBefore = Palette();

    private Color MapThemeColor(Color c)
    {
        if (_paletteBefore == null) return c;
        var after = Palette();
        for (var i = 0; i < _paletteBefore.Length && i < after.Length; i++)
            if (c == _paletteBefore[i]) return after[i];
        return c;
    }

    private void ToggleTheme()
    {
        CapturePalette();
        Theme.ToggleDark();
        Theme.Settings.Save();
        ApplyTheme();
        UpdateTopBarTexts();
    }

    private void UpdateTopBarTexts()
    {
        if (_themeButton != null)
            _themeButton.Text = Theme.IsDark ? L10n.T("top.theme.light") : L10n.T("top.theme.dark");
        // LanguageMenu 是自绘控件，文本由 OnPaint 直接读 L10n.Current，无需赋值；
        // 这里只刷新可访问名称并触发重绘。
        if (_languageButton != null)
        {
            _languageButton.AccessibleName = L10n.T("top.language");
            _languageButton.ApplyTheme();
        }
        if (_topAbout != null)
            _topAbout.Text = "  " + L10n.T("app.tagline") + "  ";
    }

    /// <summary>循环切换语言并立即刷新已打开界面（无弹框）。</summary>
    private void CycleLanguage()
    {
        var next = (L10n.CurrentIndex + 1) % L10n.Codes.Length;
        L10n.SetByIndex(next);
        L10n.Save();
        RefreshLanguage();
    }

    /// <summary>语言切换后刷新所有可见文本。</summary>
    private void RefreshLanguage()
    {
        Text = L10n.T("app.title");

        // 导航分组标题 + 导航按钮文本
        var navLabels = new List<Label>();
        foreach (Control c in AllControls(_navPanel))
            if (c is Label lab && Equals(lab.Tag, "navgroup"))
                navLabels.Add(lab);
        for (var i = 0; i < NavItems.Length && i < navLabels.Count; i++)
            navLabels[i].Text = "  " + NavItems[i].GroupText;

        foreach (var def in NavItems)
            if (_navButtons.TryGetValue(def.Key, out var btn))
                btn.SetText(def.Text);

        if (_currentPage != null && _navButtons.TryGetValue(_currentPage, out var nav))
            if (_topPageTitle != null) _topPageTitle.Text = "  " + nav.Text;

        UpdateTopBarTexts();

        // 首页控件文本 + 所有平台/管理页的文本绑定（v1.2.4：此前只刷首页，页面副标题一直停留中文）
        RefreshHomeTexts();
        RefreshBoundTexts();
        RefreshLoginStates();
        RefreshTaskGridHeaders();
        foreach (var item in _queue) item.RaiseStatusLocalizationChanged();
        RefreshTaskCenter();
        ApplyTheme();
        MdiShell.Host?.RefreshLanguage();
    }

    /// <summary>注册一个随语言实时刷新的文本绑定。</summary>
    private void BindText(Control control, Func<string> text)
    {
        if (control == null || text == null) return;
        _locBindings[control] = text;
        control.Text = text();
    }

    /// <summary>注册一个随语言实时刷新的下拉选项绑定。</summary>
    private void BindCombo(ThemedCombo combo, Func<ComboOption[]> options)
    {
        if (combo == null || options == null) return;
        _locComboBindings[combo] = options;
        combo.SetOptions(options());
    }

    /// <summary>重新求值所有页面文本绑定；下拉框保留当前选中项。</summary>
    private void RefreshBoundTexts()
    {
        foreach (var kv in _locBindings.ToArray())
        {
            if (kv.Key.IsDisposed) { _locBindings.Remove(kv.Key); continue; }
            kv.Key.Text = kv.Value();
        }
        foreach (var kv in _locComboBindings.ToArray())
        {
            if (kv.Key.IsDisposed) { _locComboBindings.Remove(kv.Key); continue; }
            var selected = kv.Key.SelectedTag;
            kv.Key.SetOptions(kv.Value(), selected);
        }
    }

    /// <summary>平台登录状态文本（多语言）。</summary>
    private static string LoginStatusText(string platformKey)
    {
        if (!VideoDownloader.Services.LoginStateStore.IsLoggedIn(platformKey))
            return L10n.T("login.loggedOut");
        var last = VideoDownloader.Services.LoginStateStore.LastLogin(platformKey);
        return last.HasValue
            ? string.Format(L10n.T("login.loggedInAt"), last.Value.ToString("yyyy-MM-dd HH:mm"))
            : L10n.T("login.loggedIn");
    }

    /// <summary>刷新各平台导航按钮与平台页的登录状态显示。</summary>
    private void RefreshLoginStates()
    {
        foreach (var def in NavItems)
        {
            if (!IsPlatform(def.Key)) continue;
            var loggedIn = VideoDownloader.Services.LoginStateStore.IsLoggedIn(def.Key);
            if (_navButtons.TryGetValue(def.Key, out var btn))
                btn.LoginState = loggedIn;
            if (_pageLoginLabels.TryGetValue(def.Key, out var label))
            {
                label.Text = "  ● " + LoginStatusText(def.Key);
                label.ForeColor = loggedIn ? Theme.Success : Theme.TextMuted;
            }
            if (_pageLoginButtons.TryGetValue(def.Key, out var loginBtn))
            {
                loginBtn.Text = loggedIn ? L10n.T("login.loggedIn") : L10n.T("btn.login");
                loginBtn.Enabled = !loggedIn && !_busy;
                loginBtn.AccessibleName = def.Text + loginBtn.Text;
            }
            RefreshPlatformCard(def.Key, loggedIn);
        }
    }

    private static bool IsPlatform(string key)
        => key == "douyin" || key == "xiaohongshu" || key == "bilibili" || key == "youtube" ||
           key == "x" || key == "tiktok" || key == "telegram";

    /// <summary>
    /// 把当前主题应用到所有控件（双向：深色↔浅色）。
    /// 采用旧色→新色映射，保留不同容器的层次配色而不重建界面。
    /// </summary>
    private void ApplyTheme()
    {
        BackColor = Theme.Bg;

        foreach (Control c in AllControls(this))
        {
            // 显式角色标记优先：容器背景必须随主题切换，不能依赖颜色映射
            if (c is Panel && c.Tag is string role)
            {
                c.BackColor = role == "elevated" ? Theme.Elevated
                    : role == "bg" ? Theme.Bg
                    : role == "surface" ? Theme.Surface
                    : MapThemeColor(c.BackColor);
            }
            else
            {
                c.BackColor = MapThemeColor(c.BackColor);
            }
            c.ForeColor = MapThemeColor(c.ForeColor);

            switch (c)
            {
                case FlatButton fb:
                    fb.ApplyTheme();
                    break;
                case NavButton nb:
                    nb.ApplyTheme();
                    break;
                case LanguageMenu lm:
                    lm.ApplyTheme();
                    break;
                case ThemedInput ti:
                    ti.ApplyTheme();
                    break;
                case ThemedCombo tc:
                    tc.ApplyTheme();
                    break;
                case ThemedProgress tp:
                    tp.ApplyTheme();
                    break;
                case ThemedCheck ck:
                    ck.ApplyTheme();
                    break;
                case ThemedRadio rb:
                    rb.ApplyTheme();
                    break;
                case ThemedDateField df:
                    df.ApplyTheme();
                    break;
                case ThemedLog tl:
                    tl.ApplyTheme();
                    break;
                case ThemedTabs tt:
                    tt.ApplyTheme();
                    break;
                case DataGridView grid:
                    SkinGrid(grid);
                    break;
            }

            c.Invalidate();
        }

        // 日志区与只读目录框使用更深一档底色
        if (LogBox != null)
        {
            LogBox.BackColor = Theme.Abyss;
            LogBox.ForeColor = Theme.LogText;
            LogBox.Invalidate();
        }
        if (FolderBox != null)
        {
            FolderBox.ReadOnly = true;
            FolderBox.BackColor = Theme.SurfaceAlt;
            FolderBox.ForeColor = Theme.Text;
        }

        // 表格行样式 / 网格线随主题刷新
        SkinGrid(QueueGrid);
        SkinGrid(HistoryGrid);
    }

    private void Grid_RowPrePaint(object sender, DataGridViewRowPrePaintEventArgs e)
    {
        var grid = (DataGridView)sender;
        var row = grid.Rows[e.RowIndex];
        var dark = e.RowIndex % 2 == 1 ? Theme.SurfaceAlt : Theme.Surface;
        row.DefaultCellStyle.BackColor = dark;
        row.DefaultCellStyle.ForeColor = Theme.Text;
    }

    private static IEnumerable<Control> AllControls(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var child in AllControls(c))
                yield return child;
        }
    }

    private static void SkinGrid(DataGridView grid)
    {
        grid.BackgroundColor = Theme.Surface;
        grid.GridColor = Theme.Border;
        grid.BorderStyle = BorderStyle.None;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.GridColor = Theme.Border;
        grid.DefaultCellStyle.BackColor = Theme.Surface;
        grid.DefaultCellStyle.ForeColor = Theme.Text;
        grid.DefaultCellStyle.SelectionBackColor = Theme.ActiveOverlay;
        grid.DefaultCellStyle.SelectionForeColor = Theme.Text;
        grid.AlternatingRowsDefaultCellStyle.BackColor = Theme.SurfaceAlt;
        grid.AlternatingRowsDefaultCellStyle.ForeColor = Theme.Text;
        grid.AlternatingRowsDefaultCellStyle.SelectionBackColor = Theme.ActiveOverlay;
        grid.AlternatingRowsDefaultCellStyle.SelectionForeColor = Theme.Text;
        grid.RowHeadersVisible = false;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        foreach (DataGridViewColumn col in grid.Columns)
        {
            col.HeaderCell.Style.BackColor = Theme.SurfaceAlt;
            col.HeaderCell.Style.ForeColor = Theme.HeaderText;
            col.HeaderCell.Style.SelectionBackColor = Theme.SurfaceAlt;
            col.HeaderCell.Style.SelectionForeColor = Theme.HeaderText;
            col.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleLeft;
            col.HeaderCell.Style.Padding = new Padding(6, 0, 6, 0);
            col.SortMode = DataGridViewColumnSortMode.NotSortable;
        }
        // 清除原生表头边框：native 绘制的白色边框在深色主题下非常刺眼
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.EnableHeadersVisualStyles = false;
    }

    private void TabControl_DrawItem(object sender, DrawItemEventArgs e)
    {
        // 保留兼容：原生 TabControl 已不再使用（改用 ThemedTabs），此方法仅作兜底。
        var tc = (TabControl)sender;
        if (e.Index < 0 || e.Index >= tc.TabPages.Count) return;
        var page = tc.TabPages[e.Index];
        var selected = e.Index == tc.SelectedIndex;
        using (var brush = new SolidBrush(selected ? Theme.Surface : Theme.Elevated))
            e.Graphics.FillRectangle(brush, e.Bounds);
        if (selected)
        {
            using (var pen = new Pen(Theme.Cyan, 2))
                e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Top, e.Bounds.Left, e.Bounds.Bottom);
        }
        TextRenderer.DrawText(e.Graphics, page.Text, Theme.FontButton,
            e.Bounds, selected ? Theme.AccentText : Theme.TextMuted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}
