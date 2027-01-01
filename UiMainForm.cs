using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using VideoDownloader.Models;
using VideoDownloader.Services;
using VideoDownloader.UI;

namespace VideoDownloader;

/// <summary>主窗口（WinForm）。功能与原 WPF 版一致，界面重排为现代扁平风格。</summary>
public sealed partial class UiMainForm : Form
{
    private static readonly Regex UrlRegex = new(
        @"https?://[^\s""'<>，。、；;）)]+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly YtDlpService _service = new();
    private readonly HistoryStore _history = new();
    private readonly ObservableCollection<DownloadItem> _queue = new();
    private readonly BindingSource _queueBinding = new();
    private readonly BindingSource _historyBinding = new();

    private CancellationTokenSource _cts;
    private bool _busy;
    private string _cookieFile;

    // 控件
    private readonly ThemedRadio SingleMode, BatchMode, AuthorMode;
    private readonly ThemedInput UrlBox;
    private readonly FlatButton AddButton;
    private readonly ThemedCombo QualityBox, CookieBox;
    private readonly FlatButton CookieFileButton, LoginButton;
    private readonly ThemedDateField FromDate, ToDate;
    private readonly ThemedCheck FromCheck, ToCheck;
    private readonly ThemedInput KeywordBox;
    private readonly ThemedCombo MaxItemsBox;
    private readonly ThemedTabs Tabs;
    private TableLayoutPanel _root;
    private readonly DataGridView QueueGrid, HistoryGrid;
    private bool _queueHeaderChecked;
    private readonly FlatButton RedownloadButton, RemoveButton, OpenHistoryButton, ClearHistoryButton;
    private readonly ThemedInput FolderBox;
    private readonly FlatButton BrowseButton, OpenFolderButton, ClearQueueButton;
    private readonly ThemedProgress OverallBar;
    private readonly Label StatusText;
    private readonly FlatButton CancelOpButton, StartButton;
    private readonly FlatButton BrowserButton;
    private readonly ThemedLog LogBox;
    private readonly ToolTip _tips;
    private readonly Label _queueEmptyLabel, _historyEmptyLabel;
    private Label _dateHintLabel;

    public UiMainForm()
    {
        Text = Theme.AppTitle;
        ClientSize = new Size(1140, 900);
        // 最小尺寸必须能容纳：固定行(120+138+116=374) + 队列区保底(~260) + 内外边距(~70)。
        // 固定行不能再压缩——选项区三行 + 操作区两行各有内容高度下限，
        // 压低会导致第三行日期筛选和开始按钮被裁切（实测 126/100/92 会复现）。
        // 保障队列区空间的正确做法是提高窗口最小高度，而非压缩固定行。
        MinimumSize = new Size(1060, 900);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Bg;
        Font = Theme.FontUi;
        Icon = AppIcons.MakeIcon();

        // 控件初始化
        SingleMode = new ThemedRadio { Text = "单链接", Group = "mode", Checked = true, Width = 78 };
        BatchMode = new ThemedRadio { Text = "批量链接", Group = "mode", Width = 92 };
        AuthorMode = new ThemedRadio { Text = "作者主页", Group = "mode", Width = 92 };
        UrlBox = new ThemedInput(multiline: true) { Placeholder = L10n.T("input.placeholder"), Height = 66 };
        AddButton = FlatButton.Primary("加入队列", "add");
        BrowserButton = FlatButton.Secondary("内置浏览器", "open");
        BrowserButton.Width = 116;
        QualityBox = new ThemedCombo { Width = 132 };
        CookieBox = new ThemedCombo { Width = 158 };
        CookieFileButton = FlatButton.Secondary("导入 cookies.txt", "cookie");
        CookieFileButton.Width = 152;
        LoginButton = FlatButton.Primary("登录获取 Cookie", "lock");
        LoginButton.Width = 148;
        FromDate = new ThemedDateField { Width = 150, Prefix = L10n.T("date.from") };
        ToDate = new ThemedDateField { Width = 150, Prefix = L10n.T("date.to") };
        FromCheck = new ThemedCheck { Text = L10n.T("date.enable"), Width = 62 };
        ToCheck = new ThemedCheck { Text = L10n.T("date.enable"), Width = 62 };
        KeywordBox = new ThemedInput { Width = 150 };
        MaxItemsBox = new ThemedCombo { Width = 92 };
        MaxItemsBox.SetOptions(new[]
        {
            new VideoDownloader.UI.ComboOption("20", "20"),
            new VideoDownloader.UI.ComboOption("50", "50"),
            new VideoDownloader.UI.ComboOption("100", "100"),
            new VideoDownloader.UI.ComboOption("300", "300"),
            new VideoDownloader.UI.ComboOption("不限量", "0")
        }, "100");
        Tabs = new ThemedTabs { BackColor = Theme.Surface };
        QueueGrid = MakeQueueGrid();
        HistoryGrid = MakeHistoryGrid();
        RedownloadButton = FlatButton.Secondary("重新下载", "refresh");
        RemoveButton = FlatButton.Secondary("移除", "trash");
        OpenHistoryButton = FlatButton.Secondary("打开记录文件", "open");
        ClearHistoryButton = FlatButton.Secondary("清空历史", "clear");
        // 自绘按钮不会自动按文字宽度伸展，必须显式给出足够宽度，否则图标压字
        RedownloadButton.Width = 116;
        RemoveButton.Width = 92;
        OpenHistoryButton.Width = 128;
        ClearHistoryButton.Width = 116;
        FolderBox = new ThemedInput(readOnly: true);
        BrowseButton = FlatButton.Secondary("选择", "folder");
        OpenFolderButton = FlatButton.Secondary("打开目录", "open");
        ClearQueueButton = FlatButton.Secondary("清空队列", "clear");
        BrowseButton.Width = 92;
        OpenFolderButton.Width = 116;
        ClearQueueButton.Width = 116;
        OverallBar = new ThemedProgress { Minimum = 0, Maximum = 100, Height = 8 };
        StatusText = new Label { Text = "就绪", ForeColor = Theme.TextMuted, AutoSize = true };
        CancelOpButton = FlatButton.Secondary("取消", "cancel");
        StartButton = FlatButton.Primary("开始下载", "download");
        CancelOpButton.Width = 100;
        StartButton.Width = 132;
        LogBox = new ThemedLog { Font = Theme.FontMono };
        _tips = new ToolTip { InitialDelay = 350, ReshowDelay = 100 };
        _queueEmptyLabel = new Label
        {
            Text = L10n.T("empty.queue"), ForeColor = Theme.TextMuted,
            Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontBody),
            TextAlign = ContentAlignment.MiddleCenter, Visible = false
        };
        _historyEmptyLabel = new Label
        {
            Text = L10n.T("empty.history"), ForeColor = Theme.TextMuted,
            Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontBody),
            TextAlign = ContentAlignment.MiddleCenter, Visible = false
        };

        BuildLayout();
        BuildAppShell();   // 侧边导航 + 多页面框架（在 Shell 文件里实现）
        WireEvents();

        _queueBinding.DataSource = _queue;
        QueueGrid.DataSource = _queueBinding;
        _historyBinding.DataSource = _history.Entries;
        HistoryGrid.DataSource = _historyBinding;

        QualityBox.SetOptions(new[]
        {
            new ComboOption("最高画质", "best"), new ComboOption("1080P", "1080"),
            new ComboOption("720P", "720"), new ComboOption("仅音频 (MP3)", "audio")
        });
        CookieBox.SetOptions(new[]
        {
            new ComboOption("不读取 Cookie", "none"), new ComboOption("从 Edge 读取", "edge"),
            new ComboOption("从 Chrome 读取", "chrome"), new ComboOption("从 Firefox 读取", "firefox"),
            new ComboOption("cookies.txt 文件", "file")
        });

        FolderBox.Text = LoadLastFolder();
        Log($"工具目录：{_service.Tools.ToolsDir}");
        if (!_service.Tools.IsReady)
            Log("首次使用会自动下载 yt-dlp 与 ffmpeg（约 60 MB），请保持网络畅通。");
        Log("提示：作者主页列表和 B 站高清需要登录，请在“登录状态”里选择你登录过的浏览器。");

        ApplyTheme();        // 原生控件统一主题配色（支持深色/浅色实时切换）
        LoadUserSettings();  // 从 settings.ini 恢复用户上次的选择
        RestoreWindowState();
    }

    // ───────────────── 布局 ─────────────────

    private void BuildLayout()
    {
        var root = _root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4,
            Padding = new Padding(Theme.Metrics.Space4), BackColor = Theme.Bg
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        // 行高分配原则：固定行按内容实际所需高度设置（不能低于内容下限），
        // 剩余空间全部留给队列 Percent 行。窗口最小高度 900 保证队列区 >= ~260px。
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 120)); // 输入
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 138)); // 选项（三行）
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));  // 队列
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 116)); // 目录/操作（日志已移到全局共享底栏）
        Controls.Add(root);

        // ── 输入卡片 ──
        var inputCard = Card(0);
        var modeRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, FlowDirection = FlowDirection.LeftToRight,
            Height = 30, WrapContents = false, BackColor = Theme.Surface
        };
        modeRow.Controls.AddRange(new Control[] { SingleMode, BatchMode, AuthorMode });
        var modeHint = new Label
        {
            Text = L10n.T("hint.mode"), Tag = "hint.mode",
            ForeColor = Theme.TextMuted, AutoSize = true, Padding = new Padding(24, 7, 0, 0)
        };
        modeRow.Controls.Add(modeHint);
        var urlRow = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 0), BackColor = Theme.Surface };
        UrlBox.Dock = DockStyle.Fill;
        AddButton.Dock = DockStyle.Right;
        AddButton.Width = 120;
        // Dock=Fill 的控件要先 Add（处于 z-order 底层），右侧按钮后 Add，
        // 否则按钮会浮在输入框上方、把文字遮住。
        // 用 FlowLayoutPanel 承载右侧两个按钮，避免两个 Dock=Right 控件互相覆盖。
        var urlButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Right, FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.Surface, Padding = new Padding(0)
        };
        BrowserButton.Dock = DockStyle.None;
        AddButton.Dock = DockStyle.None;
        urlButtons.Controls.Add(BrowserButton);
        urlButtons.Controls.Add(AddButton);
        urlRow.Controls.Add(UrlBox);
        urlRow.Controls.Add(urlButtons);
        inputCard.Controls.Add(urlRow);
        inputCard.Controls.Add(modeRow);

        // ── 选项卡片（拆三行，避免一行过宽被裁剪） ──
        var optCard = Card(1);
        var optRow1 = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, Height = 38, FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false, Padding = new Padding(2, 2, 0, 0), BackColor = Theme.Surface
        };
        AddField(optRow1, "画质", QualityBox, locKey: "field.quality");
        AddField(optRow1, "登录状态", CookieBox, 16, "field.cookie");
        optRow1.Controls.Add(LoginButton);

        var optRow2 = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, Height = 38, FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false, Padding = new Padding(2, 2, 0, 0), BackColor = Theme.Surface
        };
        AddField(optRow2, "标题关键词", KeywordBox, locKey: "field.keyword");
        AddField(optRow2, "最多条数", MaxItemsBox, 16, "field.max");

        var optRow3 = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, Height = 38, FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false, Padding = new Padding(2, 2, 0, 0), BackColor = Theme.Surface
        };
        optRow3.Controls.Add(CookieFileButton);
        // 日期筛选：复选框独立成组，日期框自带「从 / 至」前缀，
        // 避免出现"标签 - 孤立方块 - 日期"的无关联排布。
        optRow3.Controls.Add(FromCheck);
        optRow3.Controls.Add(FromDate);
        optRow3.Controls.Add(ToCheck);
        optRow3.Controls.Add(ToDate);
        _dateHintLabel = new Label
        {
            Text = L10n.T("date.hint"), AutoSize = true, ForeColor = Theme.TextMuted,
            Margin = new Padding(10, 9, 0, 3)
        };
        optRow3.Controls.Add(_dateHintLabel);

        // Dock=Top 遵循“后加先停靠”：越晚 Add 越靠上。
        // 因此先加 row3，再加 row2，最后加 row1（自上而下）。
        optCard.Controls.Add(optRow3);
        optCard.Controls.Add(optRow2);
        optCard.Controls.Add(optRow1);

        // ── 队列 / 历史 ──
        var qPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface };
        QueueGrid.Dock = DockStyle.Fill;
        var qTools = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft,
            Height = 42, Padding = new Padding(0, 8, 0, 0), BackColor = Theme.Surface
        };
        qTools.Controls.AddRange(new Control[] { RemoveButton, RedownloadButton });
        qPanel.Controls.Add(QueueGrid);
        qPanel.Controls.Add(qTools);
        // 分隔线：明确"队列工具条"与"表格内容"的归属，避免视觉上与下方操作卡片混淆
        var qDivider = new Panel
        {
            Dock = DockStyle.Bottom, Height = 1, BackColor = Theme.Border
        };
        qPanel.Controls.Add(qDivider);
        // 空状态引导层（覆盖在表格之上）
        // WinForms 中先加入的控件在 z-order 上层，QueueGrid 会遮住后加入的标签，
        // 必须显式 BringToFront（标签 Dock=None，不影响其他 Dock 控件的停靠顺序）。
        _queueEmptyLabel.Dock = DockStyle.None;
        _queueEmptyLabel.BackColor = Color.Transparent;
        qPanel.Controls.Add(_queueEmptyLabel);
        _queueEmptyLabel.BringToFront();

        var hPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface };
        HistoryGrid.Dock = DockStyle.Fill;
        var hTools = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft,
            Height = 42, Padding = new Padding(0, 8, 0, 0), BackColor = Theme.Surface
        };
        hTools.Controls.AddRange(new Control[] { ClearHistoryButton, OpenHistoryButton });
        hPanel.Controls.Add(HistoryGrid);
        hPanel.Controls.Add(hTools);
        var hDivider = new Panel
        {
            Dock = DockStyle.Bottom, Height = 1, BackColor = Theme.Border
        };
        hPanel.Controls.Add(hDivider);
        _historyEmptyLabel.Dock = DockStyle.None;
        _historyEmptyLabel.BackColor = Color.Transparent;
        hPanel.Controls.Add(_historyEmptyLabel);
        _historyEmptyLabel.BringToFront();

        Tabs.Dock = DockStyle.Fill;
        Tabs.AddTab("下载队列", qPanel);
        Tabs.AddTab("历史记录", hPanel);
        // 队列区同样使用卡片外壳，与其它区块保持一致的圆角+边框+内边距。
        // 注意不能把 Padding 设为 0 —— 那会让 Tabs 完全覆盖卡片，把圆角边框遮掉。
        var queueCard = Card(2);
        queueCard.Controls.Add(Tabs);

        // ── 目录/操作卡片 ──
        var actionCard = Card(3);
        // 目录行改为比例布局：路径框自适应拉伸、按钮固定列宽，避免硬编码坐标造成重叠/裁剪
        var folderRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top, Height = 44, BackColor = Theme.Surface,
            ColumnCount = 5, RowCount = 1, Margin = Padding.Empty,
            CellBorderStyle = TableLayoutPanelCellBorderStyle.None
        };
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
        folderRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var folderLabel = new Label
        {
            Text = L10n.T("field.saveTo"), Tag = "field.saveTo", AutoSize = true, ForeColor = Theme.Text,
            Padding = new Padding(2, 12, 8, 0), Margin = Padding.Empty
        };
        FolderBox.Dock = DockStyle.Fill;
        FolderBox.Margin = new Padding(0, 7, 6, 7);
        var btnMargin = new Padding(4, 5, 4, 5);
        BrowseButton.Dock = DockStyle.Fill; BrowseButton.Margin = btnMargin;
        OpenFolderButton.Dock = DockStyle.Fill; OpenFolderButton.Margin = btnMargin;
        ClearQueueButton.Dock = DockStyle.Fill; ClearQueueButton.Margin = btnMargin;
        folderRow.Controls.Add(folderLabel, 0, 0);
        folderRow.Controls.Add(FolderBox, 1, 0);
        folderRow.Controls.Add(BrowseButton, 2, 0);
        folderRow.Controls.Add(OpenFolderButton, 3, 0);
        folderRow.Controls.Add(ClearQueueButton, 4, 0);

        var progressRow = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4, 4, 4, 0), BackColor = Theme.Surface };
        var progressWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 10, 0, 0), BackColor = Theme.Surface };
        OverallBar.Dock = DockStyle.Top;
        StatusText.Dock = DockStyle.Top;
        StatusText.Padding = new Padding(0, 10, 0, 0);
        progressWrap.Controls.Add(StatusText);
        progressWrap.Controls.Add(OverallBar);
        CancelOpButton.Dock = DockStyle.Right;
        StartButton.Dock = DockStyle.Right;
        progressRow.Controls.Add(progressWrap);
        progressRow.Controls.Add(StartButton);
        progressRow.Controls.Add(CancelOpButton);
        actionCard.Controls.Add(progressRow);
        actionCard.Controls.Add(folderRow);
        // 日志面板不再属于首页：已移到 _shellBody 底部，所有页面共享（见 BuildAppShell）。
    }

    private Panel Card(int row)
    {
        // 关键：host 必须 Dock=Fill，否则在 TableLayoutPanel 单元格里只有默认小尺寸，
        // 导致整张卡片连同内容缩在左上角（控件“重叠”的根源）。
        var host = new Panel
        {
            Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 4),
            BackColor = Theme.Bg
        };
        var card = new Panel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Surface,
            Padding = new Padding(Theme.Metrics.Space4), Tag = "surface"
        };
        card.Paint += (_, e) =>
        {
            var r = new Rectangle(0, 0, card.Width - 1, card.Height - 1);
            UiPaint.DrawRoundRect(e.Graphics, r, Theme.Metrics.RadiusCard, Theme.Border, 1F);
        };
        host.Controls.Add(card);
        _root.Controls.Add(host, 0, row);
        return card;
    }

    /// <summary>
    /// 添加「标签 + 控件」字段。
    /// 标签使用 AutoSize，避免固定宽度在多语言（英/日/韩）下截断文字。
    /// </summary>
    /// <param name="locKey">多语言键；Label 以 Tag 保存，RefreshHomeTexts 按 Tag 实时刷新。</param>
    private static void AddField(FlowLayoutPanel parent, string labelText, Control control,
        int marginLeft = 0, string locKey = null)
    {
        // 间距用 Margin 而非 Padding：Padding 会挤占 label 的文字区，导致“登录状态”被截断。
        parent.Controls.Add(new Label
        {
            Text = locKey == null ? labelText : L10n.T(locKey),
            Tag = locKey, AutoSize = true,
            Margin = new Padding(marginLeft + 3, 9, 6, 3), ForeColor = Theme.Text
        });
        control.Margin = new Padding(0, 3, 8, 3);
        parent.Controls.Add(control);
    }

    private static DataGridView MakeQueueGrid() => new()
    {
        AllowUserToAddRows = false, AllowUserToDeleteRows = false, ReadOnly = false,
        AutoGenerateColumns = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        BackgroundColor = Theme.Surface, BorderStyle = BorderStyle.None,
        RowHeadersVisible = false, Font = Theme.FontUi,
        ColumnHeadersHeight = 34,
        RowTemplate = { Height = 30 },
        EnableHeadersVisualStyles = false,
        DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.Surface, ForeColor = Theme.Text,
            SelectionBackColor = Theme.ActiveOverlay, SelectionForeColor = Theme.Text,
            Padding = new Padding(4, 0, 4, 0)
        },
        AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.SurfaceAlt, ForeColor = Theme.Text,
            SelectionBackColor = Theme.ActiveOverlay, SelectionForeColor = Theme.Text
        }
    };

    private void InitQueueColumns()
    {
        if (QueueGrid.Columns.Count > 0) { SkinGrid(QueueGrid); return; }
        QueueGrid.Columns.Add(new DataGridViewCheckBoxColumn
        {
            HeaderText = "选", DataPropertyName = "Selected", Width = 40
        });
        QueueGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "标题", DataPropertyName = "DisplayTitle", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, ReadOnly = true
        });
        QueueGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "作者", DataPropertyName = "Author", Width = 120, ReadOnly = true
        });
        QueueGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "发布时间", DataPropertyName = "PublishedText", Width = 95, ReadOnly = true
        });
        QueueGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = L10n.T("col.status"), DataPropertyName = "StatusDisplay", Width = 110, ReadOnly = true
        });
        QueueGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "进度", DataPropertyName = "Progress", Width = 150, ReadOnly = true
        });
        SkinGrid(QueueGrid);
    }

    private static DataGridView MakeHistoryGrid() => new()
    {
        AllowUserToAddRows = false, AllowUserToDeleteRows = false, ReadOnly = true,
        AutoGenerateColumns = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        BackgroundColor = Theme.Surface, BorderStyle = BorderStyle.None,
        RowHeadersVisible = false, Font = Theme.FontUi,
        ColumnHeadersHeight = 34,
        RowTemplate = { Height = 30 },
        EnableHeadersVisualStyles = false,
        DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.Surface, ForeColor = Theme.Text,
            SelectionBackColor = Theme.ActiveOverlay, SelectionForeColor = Theme.Text,
            Padding = new Padding(4, 0, 4, 0)
        },
        AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.SurfaceAlt, ForeColor = Theme.Text,
            SelectionBackColor = Theme.ActiveOverlay, SelectionForeColor = Theme.Text
        }
    };

    private void InitHistoryColumns()
    {
        if (HistoryGrid.Columns.Count > 0) { SkinGrid(HistoryGrid); return; }
        HistoryGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "作者", DataPropertyName = "Author", Width = 120 });
        HistoryGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "标题", DataPropertyName = "Title", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        HistoryGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "发布时间", DataPropertyName = "Published", Width = 95 });
        HistoryGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "下载时间", DataPropertyName = "DownloadedAtText", Width = 130 });
        HistoryGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "文件", DataPropertyName = "FilePath", Width = 280 });
        SkinGrid(HistoryGrid);
    }

    private void WireEvents()
    {
        AddButton.Click += Add_Click;
        BrowserButton.Click += BrowserButton_Click;
        LoginButton.Click += LoginButton_Click;
        CookieFileButton.Click += CookieFile_Click;
        BrowseButton.Click += Browse_Click;
        OpenFolderButton.Click += OpenFolder_Click;
        ClearQueueButton.Click += ClearQueue_Click;
        RedownloadButton.Click += Redownload_Click;
        RemoveButton.Click += RemoveFromQueue_Click;
        OpenHistoryButton.Click += OpenHistory_Click;
        ClearHistoryButton.Click += ClearHistory_Click;
        HistoryGrid.CellDoubleClick += HistoryGrid_DoubleClick;
        StartButton.Click += Start_Click;
        CancelOpButton.Click += Cancel_Click;
        QueueGrid.DataBindingComplete += (_, _) => InitQueueColumns();
        QueueGrid.CellPainting += QueueGrid_CellPainting;
        QueueGrid.CellMouseDown += QueueGrid_CellMouseDown;
        QueueGrid.CellValueChanged += (_, e) => { if (e.ColumnIndex == 0) UpdateHeaderCheckState(); };
        QueueGrid.Resize += (_, _) => UpdateEmptyStates();
        HistoryGrid.DataBindingComplete += (_, _) => InitHistoryColumns();
        HistoryGrid.Resize += (_, _) => UpdateEmptyStates();
        // 启动时按 ini 中的语言刷新首页文本：控件创建时用的是中文默认值，
        // 若启动时就是英文/日文，必须在这里统一刷新一次（否则只有导航是英文）。
        Load += (_, _) =>
        {
            InitQueueColumns(); InitHistoryColumns(); UpdateEmptyStates();
            RefreshHomeTexts();
            RefreshLoginStates();   // 启动时按已导出的 cookies.txt 恢复各平台登录状态
            _ = CheckUpdateAsync();
        };

        // 键盘快捷键：Enter 加入队列 / Ctrl+Enter 开始下载（URL 框内 Enter 为换行，不冲突）
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            if (e.Control)
            {
                StartButton.PerformClick();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            else if (UrlBox.Inner.Focused)
            {
                AddButton.PerformClick();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };

        // 无障碍：为关键控件提供可读名称
        UrlBox.AccessibleName = "视频链接";
        UrlBox.Inner.AccessibleName = "视频链接";
        QualityBox.AccessibleName = "画质";
        CookieBox.AccessibleName = "登录状态";
        KeywordBox.AccessibleName = "标题关键词";
        MaxItemsBox.AccessibleName = "最多条数";
        FolderBox.AccessibleName = "保存目录";
        FromDate.AccessibleName = "起始日期";
        ToDate.AccessibleName = "结束日期";
        FromCheck.AccessibleName = "启用起始日期筛选";
        ToCheck.AccessibleName = "启用结束日期筛选";
        QueueGrid.AccessibleName = "下载队列";
        HistoryGrid.AccessibleName = "历史记录";
        LogBox.AccessibleName = "运行日志";

        // 工具提示：解释含义不直观的控件
        _tips.SetToolTip(FromCheck, "勾选后按起始日期筛选");
        _tips.SetToolTip(ToCheck, "勾选后按结束日期筛选");
        _tips.SetToolTip(MaxItemsBox, "单次最多读取的作品数量；选择「不限量」则读取全部");
        _tips.SetToolTip(CookieFileButton, "导入 Netscape 格式的 cookies.txt");
        _tips.SetToolTip(CancelOpButton, "中止当前任务（已下载部分会保留）");
        _tips.SetToolTip(OpenHistoryButton, "在资源管理器中定位历史记录文件");

        FormClosing += (_, _) =>
        {
            try { _cts?.Cancel(); } catch { /* ignore */ }
            SaveUserSettings();   // 关闭时把用户选择写回 settings.ini
        };
    }

    // ───────────────── 业务逻辑（与原 WPF 版一致） ─────────────────

    /// <summary>
    /// 打开内置浏览器弹窗：把输入框首行链接带过去，用户在弹窗内浏览/登录后，
    /// 点「加入下载队列」把识别到的链接回填到首页并加入队列。
    /// </summary>
    private void BrowserButton_Click(object sender, EventArgs e)
    {
        if (_busy) return;
        var first = (UrlBox.Text ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t))?.Trim() ?? "";
        MdiShell.Open(new UiBrowserPopupForm(first), popup =>
        {
            if (popup.DialogResult != DialogResult.OK || string.IsNullOrWhiteSpace(popup.CapturedUrl)) return;
            UrlBox.Text = popup.CapturedUrl;
            Log("内置浏览器识别链接：" + popup.CapturedUrl);
            // 主页链接自动切到“作者主页”模式，避免误入单条模式后被提示切换
            if (IsProfileUrl(popup.CapturedUrl))
            {
                AuthorMode.Checked = true;
                Log("识别为主页链接，已自动切换到作者主页模式");
            }
            Add_Click(null, EventArgs.Empty);
        });
    }

    private async void Add_Click(object sender, EventArgs e)
    {
        if (_busy) return;
        var text = UrlBox.Text.Trim();
        if (text.Length == 0)
        {
            MessageBox.Show(this, L10n.T("msg.pasteLink"), L10n.T("title.hint"));
            return;
        }

        SetBusy(true, L10n.T("status.readingLinks"));
        _cts = new CancellationTokenSource();
        try
        {
            if (AuthorMode.Checked)
            {
                var max = ParseMaxItems();
                // 作者主页模式：从分享文本里提取真正的 URL（用户常粘贴带文案的分享）
                var profileUrl = ExtractUrls(text).FirstOrDefault() ?? text.Trim();
                if (YtDlpService.DetectPlatform(profileUrl) == "douyin")
                {
                    await AddDouyinProfile(profileUrl, max);
                    return;
                }

                var entries = await _service.EnumerateAsync(
                    profileUrl, CurrentCookieSource(), max, new Progress<string>(Log), _cts.Token);
                var added = 0;
                foreach (var entry in entries)
                {
                    if (IsDuplicate(entry.Url, entry.Id)) continue;
                    _queue.Add(ToItem(entry));
                    added++;
                }
                Log($"主页读取完成：共 {entries.Count} 条，新增 {added} 条");
            }
            else
            {
                var urls = ExtractUrls(text);
                if (urls.Count == 0)
                {
                    MessageBox.Show(this, L10n.T("msg.noLink"), L10n.T("title.hint"));
                    return;
                }

                var profileLinks = urls.Where(IsProfileUrl).ToList();
                if (profileLinks.Count > 0)
                {
                    urls = urls.Except(profileLinks).ToList();
                    Log($"跳过作者主页链接 {profileLinks.Count} 条（请用“作者主页”模式）");
                    if (urls.Count == 0)
                    {
                        MessageBox.Show(this,
                            L10n.T("msg.profileHint") + "\n" + L10n.T("msg.switchProfile"),
                            L10n.T("title.hint"));
                        return;
                    }
                }

                var items = new List<DownloadItem>();
                foreach (var url in urls)
                {
                    if (IsDuplicate(url, "")) continue;
                    var item = new DownloadItem
                    {
                        Url = url,
                        Platform = YtDlpService.DetectPlatform(url)
                    };
                    _queue.Add(item);
                    items.Add(item);
                }
                Log($"已加入 {items.Count} 条链接");
                await FillMetadataAsync(items, _cts.Token);
            }

            UrlBox.Clear();
            StatusText.Text = string.Format(L10n.T("msg.queueCount"), _queue.Count);
            RefreshGrids();
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = L10n.T("msg.cancelled");
        }
        catch (Exception ex)
        {
            StatusText.Text = L10n.T("msg.readFailed");
            Log(L10n.T("msg.readFailed") + "：" + ex.Message);
            MessageBox.Show(this, ex.Message, L10n.T("msg.readFailed"));
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            SetBusy(false);
        }
    }

    /// <summary>第二个应用实例带来的启动参数（通常是分享链接）：回填并自动入队。</summary>
    public void HandleLaunchArgs(string[] args)
    {
        if (InvokeRequired) { BeginInvoke(new Action<string[]>(HandleLaunchArgs), args); return; }
        var url = args?.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a) && !a.StartsWith("--", StringComparison.Ordinal));
        if (string.IsNullOrWhiteSpace(url)) return;
        if (_busy)
        {
            Log("已有任务执行中，启动链接暂未入队：" + url);
            return;
        }
        ShowPage("home", "首页");
        UrlBox.Text = url;
        Log("收到新实例的启动链接：" + url);
        Add_Click(null, EventArgs.Empty);
    }

    private async Task AddDouyinProfile(string url, int max)
    {
        // 后台读取：不弹浏览器窗口，抓取过程实时显示在 MDI 日志窗口。
        var reader = new UiDouyinProfileForm(
            url, max, FromCheck.Checked ? FromDate.Value : (DateTime?)null,
            ToCheck.Checked ? ToDate.Value : (DateTime?)null, KeywordBox.Text.Trim())
        {
            Headless = true,
            AutoStart = false,
            ShowInTaskbar = false
        };
        Log(L10n.T("status.readingProfile"));
        var done = new TaskCompletionSource<bool>();
        reader.LogLine += line => AppendBackgroundLog(line);
        reader.Completed += async (_, _) =>
        {
            try { await reader.FinishHeadlessAsync(); } catch { /* ignore */ }
            var added = 0;
            foreach (var entry in reader.Items)
            {
                if (IsDuplicate(entry.Url, entry.Id)) continue;
                _queue.Add(ToItem(entry));
                added++;
            }
            var summary = $"视频 {reader.Items.Count} 条，新增 {added} 条，" +
                          $"图文跳过 {reader.ImagePostCount} 条，筛选掉 {reader.FilteredCount} 条";
            Log("[完成] " + summary);
            BeginInvoke(new Action(() => { RefreshGrids(); reader.Close(); }));
            Log("抖音主页读取完成：" + summary);
            if (!string.IsNullOrWhiteSpace(reader.CookieFile) && File.Exists(reader.CookieFile))
                Log("已导出抖音 Cookie（备用）：" + reader.CookieFile);
            done.TrySetResult(true);
        };
        await reader.StartAsync();
        await done.Task;
    }

    private static List<string> ExtractUrls(string text)
    {
        var result = new List<string>();
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0) continue;
            foreach (Match match in UrlRegex.Matches(line))
            {
                var url = match.Value.TrimEnd('.', ',', '，', '。', ';', '；', ')', '）', '!', '！', '?', '？');
                if (!result.Contains(url, StringComparer.OrdinalIgnoreCase))
                    result.Add(url);
            }
        }
        return result;
    }

    private static bool IsProfileUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var checks = new[]
        {
            "douyin.com/user/",          // 抖音主页
            "v.douyin.com",              // 抖音短链（可能是主页也可能是视频，宁可提示切换）
            "space.bilibili.com",        // B 站 UP 主主页
            "youtube.com/@",             // YouTube 频道
            "youtube.com/channel/",
            "youtube.com/c/",
            "youtube.com/user/",
            "tiktok.com/@",              // TikTok 用户主页
        };
        return checks.Any(c => url.IndexOf(c, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private bool IsDuplicate(string url, string videoId)
        => _queue.Any(i =>
            (!string.IsNullOrWhiteSpace(videoId) &&
             string.Equals(i.VideoId, videoId, StringComparison.OrdinalIgnoreCase)) ||
            string.Equals(i.Url, url, StringComparison.OrdinalIgnoreCase));

    private static DownloadItem ToItem(PlaylistEntry entry) => new()
    {
        Url = entry.Url,
        VideoId = entry.Id,
        Title = entry.Title,
        Author = entry.Author,
        AuthorSecUid = entry.AuthorSecUid,
        AuthorAvatar = entry.AuthorAvatar,
        Platform = entry.Platform,
        Published = entry.Published,
        Variants = entry.Variants
    };

    private async Task FillMetadataAsync(List<DownloadItem> items, CancellationToken ct)
    {
        await ResolveDouyinItemsAsync(items);
        for (var i = 0; i < items.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var item = items[i];
            if (item.Platform == "douyin") continue;
            if (!string.IsNullOrWhiteSpace(item.VideoId) && !string.IsNullOrWhiteSpace(item.Title)) continue;

            // 小红书没有 yt-dlp 提取器：走内置 SSR 解析器（视频直链 + 图文原图）。
            if (item.Platform == "xiaohongshu" || XiaohongshuDownloader.IsXiaohongshuUrl(item.Url))
            {
                StatusText.Text = string.Format(L10n.T("status.readingInfo"), i + 1, items.Count);
                try
                {
                    var media = await XiaohongshuDownloader.ResolveAsync(item.Url, CurrentCookieSource(), ct);
                    XiaohongshuDownloader.Apply(item, media);
                    if (!string.IsNullOrWhiteSpace(item.VideoId) && _history.Contains("xiaohongshu", item.VideoId))
                        item.Status = "等待（已下载过）";
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    Log($"读取失败（{item.Url}）：{ex.Message}");
                    item.Status = "信息读取失败";
                }
                continue;
            }

            StatusText.Text = string.Format(L10n.T("status.readingInfo"), i + 1, items.Count);
            try
            {
                var info = await _service.GetInfoAsync(item.Url, CurrentCookieSource(), ct);
                item.VideoId = info.Id;
                item.Platform = YtDlpService.DetectPlatform(
                    string.IsNullOrWhiteSpace(info.WebpageUrl) ? item.Url : info.WebpageUrl);
                item.Title = string.IsNullOrWhiteSpace(info.Title) ? item.Url : info.Title;
                item.Author = info.Uploader;
                item.Published = info.PublishedAt;
                if (!string.IsNullOrWhiteSpace(item.VideoId) && _history.Contains(item.Platform, item.VideoId))
                    item.Status = "等待（已下载过）";
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log($"读取失败（{item.Url}）：{ex.Message}");
                item.Status = "信息读取失败";
            }
        }
    }

    private Task ResolveDouyinItemsAsync(List<DownloadItem> items, bool includeResolved = false)
    {
        var targets = items
            .Where(i => i.Platform == "douyin" && i.Variants.Count == 0 &&
                        (includeResolved ||
                         string.IsNullOrWhiteSpace(i.Title) ||
                         string.IsNullOrWhiteSpace(i.VideoId)))
            .ToList();
        if (targets.Count == 0) return Task.CompletedTask;

        var dialog = new UiDouyinResolveForm(targets.Select(i => i.Url));
        var done = new TaskCompletionSource<bool>();
        MdiShell.Open(dialog, form =>
        {
            var ok = form.DialogResult == DialogResult.OK;
            var resolved = 0;
            foreach (var item in targets)
            {
                if (!form.Results.TryGetValue(item.Url, out var video)) continue;
                item.VideoId = video.Id;
                item.Platform = "douyin";
                item.Title = string.IsNullOrWhiteSpace(video.Title) ? item.Url : video.Title;
                item.Author = video.Author;
                item.AuthorSecUid = video.AuthorSecUid;
                item.AuthorAvatar = video.AuthorAvatar;
                item.Published = video.Published;
                item.Variants = video.Variants;
                resolved++;
                if (!string.IsNullOrWhiteSpace(item.VideoId) && _history.Contains("douyin", item.VideoId))
                    item.Status = "等待（已下载过）";
            }
            Log($"抖音链接解析：成功 {resolved} 条，失败 {targets.Count - resolved} 条");
            if (!ok && resolved == 0)
                foreach (var item in targets)
                    item.Status = "未解析（请重新加入队列）";
            RefreshGrids();
            done.TrySetResult(true);
        });
        return done.Task;
    }

    private async void Start_Click(object sender, EventArgs e)
    {
        if (_busy) return;
        if (!_queue.Any(i => i.Selected))
        {
            MessageBox.Show(this, L10n.T("msg.selectItems"), L10n.T("title.hint"));
            return;
        }
        var folder = FolderBox.Text.Trim();
        if (folder.Length == 0)
        {
            MessageBox.Show(this, L10n.T("msg.selectFolder"), L10n.T("title.hint"));
            return;
        }
        try { Directory.CreateDirectory(folder); }
        catch (Exception ex)
        {
            MessageBox.Show(this, string.Format(L10n.T("msg.folderUnavailable"), ex.Message), L10n.T("title.hint"));
            return;
        }

        SaveLastFolder(folder);
        SetBusy(true, L10n.T("status.preparing"));
        OverallBar.Value = 0;
        _cts = new CancellationTokenSource();
        try
        {
            await _service.EnsureToolsAsync(new Progress<string>(Log), _cts.Token);
            var manager = new DownloadManager(_service, _history, _queue);
            var overall = new Progress<BatchProgress>(p =>
            {
                var total = Math.Max(p.Total, 1);
                OverallBar.Value = (int)VideoDownloader.Compat.MathCompat.Clamp(
                    (p.Done + Math.Min(Math.Max(p.CurrentPercent, 0), 100) / 100.0) * 100.0 / total, 0, 100);
                StatusText.Text = LocalizeBatchStatus(p.Status);
            });

            await manager.RunAsync(folder, SelectedTag(QualityBox), CurrentCookieSource(),
                FromCheck.Checked ? FromDate.Value : (DateTime?)null,
                ToCheck.Checked ? ToDate.Value : (DateTime?)null,
                KeywordBox.Text.Trim(), overall, new Progress<string>(Log), _cts.Token);

            OverallBar.Value = 100;
            StatusText.Text = L10n.T("msg.done");
            Log(L10n.T("msg.done"));
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = L10n.T("msg.cancelled");
            Log(L10n.T("msg.cancelled"));
        }
        catch (Exception ex)
        {
            StatusText.Text = L10n.T("msg.downloadFailed");
            Log(L10n.T("msg.downloadFailed") + "：" + ex.Message);
            MessageBox.Show(this, ex.Message, L10n.T("msg.downloadFailed"));
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            SetBusy(false);
            RefreshGrids();
        }
    }

    private void Cancel_Click(object sender, EventArgs e)
    {
        StatusText.Text = L10n.T("status.cancelling");
        _cts?.Cancel();
    }

    private void Browse_Click(object sender, EventArgs e)
    {
        using (var dialog = new FolderBrowserDialog { Description = "选择保存目录", SelectedPath = Directory.Exists(FolderBox.Text) ? FolderBox.Text : "" })
        {
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                FolderBox.Text = dialog.SelectedPath;
                SaveLastFolder(dialog.SelectedPath);
            }
        }
    }

    private void OpenFolder_Click(object sender, EventArgs e)
    {
        var folder = FolderBox.Text.Trim();
        if (folder.Length == 0 || !Directory.Exists(folder))
        {
            MessageBox.Show(this, L10n.T("msg.folderMissing"), L10n.T("title.hint"));
            return;
        }
        try { Process.Start("explorer.exe", $"\"{folder}\""); }
        catch (Exception ex) { Log("打开目录失败：" + ex.Message); }
    }

    /// <summary>
    /// 统一的登录入口：按"当前登录窗口所选平台"回写登录状态，而不是用页面 key。
    /// 三个入口（首页按钮 / 平台页按钮 / 管理页需要登录）共用，避免状态不一致。
    /// </summary>
    private bool ShowLoginDialog(string preselect = null)
    {
        // v1.1.0：已登录平台不再强制重复登录，直接复用软件内全局 Cookie。
        if (!string.IsNullOrWhiteSpace(preselect) && LoginStateStore.IsLoggedIn(preselect))
        {
            var answer = MessageBox.Show(this,
                string.Format(L10n.T("msg.reuseCookie"), preselect, BrowserSession.GlobalCookieCount()),
                L10n.T("title.alreadyLoggedIn"), MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer == DialogResult.Yes)
            {
                BrowserSession.RebuildAllCookies();
                _cookieFile = BrowserSession.AllCookiesPath;
                SelectCookieTag("file");
                RefreshLoginStates();
                Log($"已复用 {preselect} 的全局 Cookie：" + _cookieFile);
                return true;
            }
        }

        using (var login = new UiLoginForm())
        {
            if (!string.IsNullOrWhiteSpace(preselect))
            {
                for (var i = 0; i < login.PlatformCount; i++)
                    if (string.Equals(login.GetPlatformKey(i), preselect, StringComparison.OrdinalIgnoreCase))
                    { login.SelectPlatform(i); break; }
            }
            login.CookiesReady += (_, _) =>
            {
                var platformKey = login.CurrentPlatformKey;  // 以登录窗口实际所选平台为准
                if (!string.IsNullOrWhiteSpace(login.CookieFile) && File.Exists(login.CookieFile))
                {
                    // 主窗口永远指向合并后的全局 Cookie 罐，而不是单个平台文件
                    _cookieFile = BrowserSession.AllCookiesPath;
                    if (!string.IsNullOrWhiteSpace(platformKey))
                        LoginStateStore.Mark(platformKey, login.CookieFile);
                    SelectCookieTag("file");
                    Log($"已应用 {platformKey} 的 Cookie（全局 {BrowserSession.GlobalCookieCount()} 条）");
                    RefreshLoginStates();
                    StatusText.Text = string.Format(L10n.T("status.cookieGlobal"), Path.GetFileName(_cookieFile));
                }
            };
            login.ShowDialog(this);
            // 窗口关闭后无条件刷新：用户可能在窗口内"清除本站登录"
            RefreshLoginStates();
            return !string.IsNullOrWhiteSpace(login.CookieFile) && File.Exists(login.CookieFile);
        }
    }

    private void LoginButton_Click(object sender, EventArgs e)
    {
        if (_busy) return;
        ShowLoginDialog();
    }

    private void CookieFile_Click(object sender, EventArgs e)
    {
        if (_busy) return;
        using (var dialog = new OpenFileDialog { Title = "选择导出的 cookies.txt", Filter = "Cookies 文件 (*.txt)|*.txt|所有文件 (*.*)|*.*" })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            _cookieFile = dialog.FileName;
            SelectCookieTag("file");
            Log("已选择 Cookie 文件：" + _cookieFile);
        }
    }

    private void SelectCookieTag(string tag)
    {
        if (!string.IsNullOrEmpty(tag) && CookieBox.SelectTag(tag)) return;
        if (CookieBox.SelectedIndex < 0) CookieBox.SelectedIndex = 0;
    }

    private void Redownload_Click(object sender, EventArgs e)
    {
        if (_busy) return;
        if (QueueGrid.CurrentRow?.DataBoundItem is not DownloadItem item) return;
        RedownloadItem(item);
    }

    /// <summary>重置单条任务为待下载，供首页队列与任务中心共用。</summary>
    private async void RedownloadItem(DownloadItem item)
    {
        if (_busy || item == null) return;
        if (item.Platform == "douyin" && item.Variants.Count == 0)
        {
            await ResolveDouyinItemsAsync(new List<DownloadItem> { item }, true);
            if (item.Variants.Count == 0)
            {
                Log("抖音重新解析失败，暂时无法下载：" + item.DisplayTitle);
                return;
            }
        }
        if (!string.IsNullOrWhiteSpace(item.VideoId))
            _history.Remove(item.Platform, item.VideoId);
        item.Status = "等待";
        item.Progress = 0;
        item.Speed = "";
        item.Error = "";
        Log("已重置为待下载：" + item.DisplayTitle);
        RefreshGrids();
    }

    private void RemoveFromQueue_Click(object sender, EventArgs e)
    {
        if (_busy) return;
        if (QueueGrid.CurrentRow?.DataBoundItem is DownloadItem item)
        {
            _queue.Remove(item);
            StatusText.Text = string.Format(L10n.T("msg.queueCount"), _queue.Count);
            RefreshGrids();
        }
    }

    private void ClearQueue_Click(object sender, EventArgs e)
    {
        if (_busy) return;
        _queue.Clear();
        StatusText.Text = L10n.T("status.queueCleared");
        RefreshGrids();
    }

    private void ClearHistory_Click(object sender, EventArgs e)
    {
        if (_busy) return;
        var result = MessageBox.Show(this,
            L10n.T("msg.clearHistoryConfirm"),
            L10n.T("title.clearHistory"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (result != DialogResult.Yes) return;
        _history.Clear();
        Log("历史记录已清空。");
        RefreshGrids();
    }

    private void HistoryGrid_DoubleClick(object sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= HistoryGrid.Rows.Count) return;
        if (HistoryGrid.Rows[e.RowIndex].DataBoundItem is not HistoryEntry entry) return;
        try
        {
            if (File.Exists(entry.FilePath))
                Process.Start(new ProcessStartInfo(entry.FilePath) { UseShellExecute = true });
            else
                MessageBox.Show(this, string.Format(L10n.T("msg.fileMissing"), entry.FilePath), L10n.T("title.hint"));
        }
        catch (Exception ex) { Log("打开文件失败：" + ex.Message); }
    }

    private void OpenHistory_Click(object sender, EventArgs e)
    {
        try
        {
            if (File.Exists(_history.StoragePath))
                Process.Start("explorer.exe", $"/select,\"{_history.StoragePath}\"");
            else
                Process.Start("explorer.exe", Path.GetDirectoryName(_history.StoragePath));
        }
        catch (Exception ex) { Log("打开失败：" + ex.Message); }
    }

    /// <summary>把下载管理器的中文进度提示转成当前语言（内部状态不改动）。</summary>
    private static string LocalizeBatchStatus(string status)
    {
        if (string.IsNullOrEmpty(status)) return status;
        if (status.StartsWith("准备：", StringComparison.Ordinal))
            return string.Format(L10n.T("batch.preparing"), status.Substring(3));
        var m = Regex.Match(status, @"^进度 (\d+)/(\d+)$");
        if (m.Success)
            return string.Format(L10n.T("batch.progress"), m.Groups[1].Value, m.Groups[2].Value);
        m = Regex.Match(status, @"^下载中：(.+?)\s+([\d.]+)%\s+(.*)$");
        if (m.Success)
            return string.Format(L10n.T("batch.downloading"), m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value);
        return status;
    }

    /// <summary>语言切换后刷新首页所有可见文本（不重建界面，保留队列状态）。</summary>
    private void RefreshHomeTexts()
    {
        if (InvokeRequired) { BeginInvoke(new Action(RefreshHomeTexts)); return; }
        try
        {
            UrlBox.Placeholder = L10n.T("input.placeholder");
            SingleMode.Text = L10n.T("mode.single");
            BatchMode.Text = L10n.T("mode.batch");
            AuthorMode.Text = L10n.T("mode.author");
            AddButton.Text = L10n.T("btn.add");
            BrowserButton.Text = L10n.T("btn.browser");
            LoginButton.Text = L10n.T("btn.login");
            CookieFileButton.Text = L10n.T("btn.importCookie");
            RedownloadButton.Text = L10n.T("btn.redownload");
            RemoveButton.Text = L10n.T("btn.remove");
            OpenHistoryButton.Text = L10n.T("btn.openHistory");
            ClearHistoryButton.Text = L10n.T("btn.clearHistory");
            BrowseButton.Text = L10n.T("btn.browse");
            OpenFolderButton.Text = L10n.T("btn.openFolder");
            ClearQueueButton.Text = L10n.T("btn.clearQueue");
            StartButton.Text = L10n.T("btn.start");
            CancelOpButton.Text = L10n.T("btn.cancel");

            Tabs.SetTabText(0, L10n.T("tab.queue"));
            Tabs.SetTabText(1, L10n.T("tab.history"));
            var q = QueueGrid.Columns;
            if (q.Count > 0) q[0].HeaderText = L10n.T("col.select");
            if (q.Count > 1) q[1].HeaderText = L10n.T("col.title");
            if (q.Count > 2) q[2].HeaderText = L10n.T("col.author");
            if (q.Count > 3) q[3].HeaderText = L10n.T("col.published");
            if (q.Count > 4) q[4].HeaderText = L10n.T("col.status");
            if (q.Count > 5) q[5].HeaderText = L10n.T("col.progress");
            var h = HistoryGrid.Columns;
            if (h.Count > 0) h[0].HeaderText = L10n.T("col.author");
            if (h.Count > 1) h[1].HeaderText = L10n.T("col.title");
            if (h.Count > 2) h[2].HeaderText = L10n.T("col.published");
            if (h.Count > 3) h[3].HeaderText = L10n.T("col.downloaded");
            if (h.Count > 4) h[4].HeaderText = L10n.T("col.file");

            StatusText.Text = _busy ? StatusText.Text : L10n.T("status.ready");
            _queueEmptyLabel.Text = L10n.T("empty.queue");
            _historyEmptyLabel.Text = L10n.T("empty.history");
            FromCheck.Text = L10n.T("date.enable");
            ToCheck.Text = L10n.T("date.enable");
            FromDate.Prefix = L10n.T("date.from");
            ToDate.Prefix = L10n.T("date.to");
            _dateHintLabel.Text = L10n.T("date.hint");

            // 字段标签/提示语：以 Tag 保存多语言键，统一刷新（避免遗漏匿名 Label）。
            // 跳过非本地化用途的 Tag：主题角色标记（bg/elevated/surface/surfacealt）
            // 与导航分组标记（navgroup，由 Shell 按 NavDef 刷新）。
            foreach (Control c in AllControls(this))
                if (c is Label lab && lab.Tag is string key && !string.IsNullOrEmpty(key) &&
                    key != "navgroup" && key != "bg" && key != "elevated" &&
                    key != "surface" && key != "surfacealt")
                    lab.Text = L10n.T(key);

            var currentQuality = SelectedTag(QualityBox);
            var currentCookie = SelectedTag(CookieBox);
            QualityBox.SetOptions(new[]
            {
                new ComboOption(L10n.T("quality.best"), "best"), new ComboOption("1080P", "1080"),
                new ComboOption("720P", "720"), new ComboOption(L10n.T("quality.audio"), "audio")
            }, currentQuality);

            CookieBox.SetOptions(new[]
            {
                new ComboOption(L10n.T("cookie.none"), "none"), new ComboOption(L10n.T("cookie.edge"), "edge"),
                new ComboOption(L10n.T("cookie.chrome"), "chrome"), new ComboOption(L10n.T("cookie.firefox"), "firefox"),
                new ComboOption(L10n.T("cookie.file"), "file")
            }, currentCookie);
            RefreshGrids();
        }
        catch { /* ignore */ }
    }

    // ───────────────── 用户设置（settings.ini） ─────────────────

    private void LoadUserSettings()
    {
        try
        {
            FolderBox.Text = LoadLastFolder();
            SelectQuality(AppSettings.Quality);

            var cookieTag = AppSettings.CookieSource;
            var cookiePath = AppSettings.CookieFile;
            if (cookieTag == "file" && (string.IsNullOrWhiteSpace(cookiePath) || !File.Exists(cookiePath)))
            {
                // v1.1.0：全局 Cookie 罐存在时无需用户手工选择，自动继承上次的登录态
                if (BrowserSession.HasGlobalCookies()) cookiePath = BrowserSession.AllCookiesPath;
                else cookieTag = "none";
            }
            if (!string.IsNullOrWhiteSpace(cookiePath) && File.Exists(cookiePath))
                _cookieFile = cookiePath;
            SelectCookieTag(cookieTag);

            KeywordBox.Text = AppSettings.Keyword;
            var max = AppSettings.MaxItems;
            MaxItemsBox.SelectTag(max > 0 ? max.ToString() : "0");
            FromCheck.Checked = AppSettings.FromEnabled;
            ToCheck.Checked = AppSettings.ToEnabled;
            var fromDate = AppSettings.FromDate;
            var toDate = AppSettings.ToDate;
            FromDate.Value = fromDate < FromDate.MinDate || fromDate > FromDate.MaxDate ? FromDate.MinDate : fromDate;
            ToDate.Value = toDate < ToDate.MinDate || toDate > ToDate.MaxDate ? ToDate.MaxDate : toDate;

            switch (AppSettings.Mode)
            {
                case "batch": BatchMode.Checked = true; break;
                case "author": AuthorMode.Checked = true; break;
                default: SingleMode.Checked = true; break;
            }
        }
        catch { /* 配置损坏时使用界面默认值 */ }
    }

    private void SaveUserSettings()
    {
        try
        {
            AppSettings.SaveFolder = FolderBox.Text.Trim();
            AppSettings.Quality = SelectedTag(QualityBox);
            AppSettings.CookieSource = SelectedTag(CookieBox);
            AppSettings.CookieFile = _cookieFile ?? string.Empty;
            AppSettings.Keyword = KeywordBox.Text.Trim();
            AppSettings.MaxItems = ParseMaxItems();
            AppSettings.FromEnabled = FromCheck.Checked;
            AppSettings.ToEnabled = ToCheck.Checked;
            AppSettings.FromDate = FromDate.Value;
            AppSettings.ToDate = ToDate.Value;
            AppSettings.Mode = AuthorMode.Checked ? "author" : BatchMode.Checked ? "batch" : "single";

            if (WindowState == FormWindowState.Normal)
            {
                AppSettings.WindowWidth = ClientSize.Width;
                AppSettings.WindowHeight = ClientSize.Height;
                AppSettings.WindowX = Location.X;
                AppSettings.WindowY = Location.Y;
            }
        }
        catch { /* ignore */ }
    }

    private void RestoreWindowState()
    {
        try
        {
            var width = Math.Max(MinimumSize.Width, AppSettings.WindowWidth);
            var height = Math.Max(MinimumSize.Height, AppSettings.WindowHeight);
            ClientSize = new Size(width, height);
            var x = AppSettings.WindowX;
            var y = AppSettings.WindowY;
            if (x >= 0 && y >= 0)
            {
                var area = Screen.FromPoint(new Point(x + 40, y + 40)).WorkingArea;
                if (x + 100 < area.Right && y + 40 < area.Bottom)
                    Location = new Point(x, y);
            }
        }
        catch { /* ignore */ }
    }

    private void SelectQuality(string tag)
    {
        if (!string.IsNullOrEmpty(tag) && QualityBox.SelectTag(tag)) return;
        if (QualityBox.SelectedIndex < 0) QualityBox.SelectedIndex = 0;
    }

    // ───────────────── 辅助 ─────────────────

    private static string SettingsFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ShortVideoDownloader", "last-folder.txt");

    private static string LoadLastFolder()
    {
        try
        {
            // 优先从 ini 读取；兼容旧版 last-folder.txt
            var saved = AppSettings.SaveFolder;
            if (!string.IsNullOrWhiteSpace(saved) && Directory.Exists(saved)) return saved;
            if (File.Exists(SettingsFile))
            {
                var legacy = File.ReadAllText(SettingsFile).Trim();
                if (legacy.Length > 0 && Directory.Exists(legacy)) return legacy;
            }
        }
        catch { /* ignore */ }
        var fallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "短视频下载");
        Directory.CreateDirectory(fallback);
        return fallback;
    }

    private static void SaveLastFolder(string path)
    {
        try { AppSettings.SaveFolder = path; }
        catch { /* ignore */ }
    }

    /// <summary>0 表示不限量；其余值限制在 1~5000。</summary>
    private int ParseMaxItems()
    {
        var tag = MaxItemsBox.SelectedTag ?? "100";
        if (tag == "0" || string.Equals(tag, "不限量", StringComparison.Ordinal)) return 0;
        return int.TryParse(tag, out var value) ? Math.Min(Math.Max(value, 1), 5000) : 100;
    }

    private void SetBusy(bool busy, string status = null)
    {
        _busy = busy;
        AddButton.Enabled = !busy;
        BrowseButton.Enabled = !busy;
        StartButton.Enabled = !busy;
        ClearQueueButton.Enabled = !busy;
        CookieFileButton.Enabled = !busy;
        LoginButton.Enabled = !busy;
        CancelOpButton.Enabled = busy;
        UrlBox.Enabled = !busy;
        QualityBox.Enabled = !busy;
        CookieBox.Enabled = !busy;
        FromDate.Enabled = !busy;
        ToDate.Enabled = !busy;
        FromCheck.Enabled = !busy;
        ToCheck.Enabled = !busy;
        KeywordBox.Enabled = !busy;
        MaxItemsBox.Enabled = !busy;
        SingleMode.Enabled = !busy;
        BatchMode.Enabled = !busy;
        AuthorMode.Enabled = !busy;
        RefreshLoginStates();   // 已登录平台按钮保持禁用，忙碌时其它平台也禁用
        if (status != null) StatusText.Text = status;
    }

    /// <summary>
    /// 全局 Cookie 源：用户手动导入的 cookies.txt 优先，其次用 BrowserSession 合并出的
    /// 全局 Cookie 罐（all-cookies.txt）。后者包含所有已登录平台的 Cookie，下载时按域自动匹配，
    /// 因此"一次登录，全软件生效"，也不会出现切平台后仍拿着另一个站点的 Cookie。
    /// </summary>
    private string CurrentCookieSource()
    {
        var tag = SelectedTag(CookieBox);
        if (tag != "file") return tag;

        var all = BrowserSession.AllCookiesPath;
        var custom = _cookieFile;
        var isGlobal = !string.IsNullOrWhiteSpace(custom) &&
                       string.Equals(custom, all, StringComparison.OrdinalIgnoreCase);
        if (!isGlobal && !string.IsNullOrWhiteSpace(custom) && File.Exists(custom))
            return "file:" + custom;                    // 用户显式导入的文件优先
        if (BrowserSession.HasGlobalCookies())
            return "file:" + all;
        if (!string.IsNullOrWhiteSpace(custom) && File.Exists(custom))
            return "file:" + custom;
        return "none";
    }

    private static string SelectedTag(ThemedCombo box)
        => box.SelectedTag ?? "none";

    private void Log(string message)
    {
        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => Log(message)));
            return;
        }
        LogBox.AppendLine($"[{DateTime.Now:HH:mm:ss}] {message}");
    }

    /// <summary>
    /// 后台读取日志：直接写入主窗口「运行日志」滚动面板，不再弹出独立日志窗口。
    /// 公开给 MDI 中的其它子窗体（如订阅管理）调用。
    /// </summary>
    public void AppendBackgroundLog(string line)
    {
        if (string.IsNullOrEmpty(line)) return;
        if (InvokeRequired) { BeginInvoke(new Action<string>(AppendBackgroundLog), line); return; }
        if (LogBox != null && !LogBox.IsDisposed) LogBox.AppendLine(line);
    }

    private void RefreshGrids()
    {
        if (InvokeRequired) { BeginInvoke(new Action(RefreshGrids)); return; }
        UpdateHeaderCheckState();
        _queueBinding.ResetBindings(false);
        _historyBinding.ResetBindings(false);
        QueueGrid.Refresh();
        HistoryGrid.Refresh();
        UpdateEmptyStates();
    }

    /// <summary>根据各行的 Selected 状态刷新第一列标题栏复选框。</summary>
    private void UpdateHeaderCheckState()
    {
        var was = _queueHeaderChecked;
        _queueHeaderChecked = _queue.Count > 0 && _queue.All(i => i.Selected);
        if (was != _queueHeaderChecked && QueueGrid.Columns.Count > 0)
            QueueGrid.InvalidateColumn(0);
    }

    /// <summary>点击第一列标题栏：全选 / 取消全选。</summary>
    private void QueueGrid_CellMouseDown(object sender, DataGridViewCellMouseEventArgs e)
    {
        if (e.RowIndex != -1 || e.ColumnIndex != 0 || e.Button != MouseButtons.Left) return;
        var select = !_queueHeaderChecked;
        foreach (var item in _queue) item.Selected = select;
        _queueHeaderChecked = select;
        QueueGrid.InvalidateColumn(0);
        RefreshGrids();
    }

    /// <summary>给"进度"列画一个进度条（用 CellPainting 事件，兼容 net48）。</summary>
    private void QueueGrid_CellPainting(object sender, DataGridViewCellPaintingEventArgs e)
    {
        // 第一列标题栏画自绘复选框（原生 DataGridView 表头不支持 CheckBox）。
        if (e.RowIndex == -1 && e.ColumnIndex == 0)
        {
            e.Paint(e.CellBounds, DataGridViewPaintParts.All & ~DataGridViewPaintParts.ContentForeground);
            var box = new Rectangle(e.CellBounds.X + (e.CellBounds.Width - 14) / 2,
                e.CellBounds.Y + (e.CellBounds.Height - 14) / 2, 14, 14);
            UiPaint.FillRoundRect(e.Graphics, box, 3, _queueHeaderChecked ? Theme.Primary : Theme.SurfaceAlt);
            using (var pen = new Pen(Theme.TextMuted, 1))
                e.Graphics.DrawRectangle(pen, box);
            if (_queueHeaderChecked)
                TextRenderer.DrawText(e.Graphics, "✓", Theme.FontUi, box, Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            e.Handled = true;
            return;
        }

        if (e.RowIndex < 0 || e.ColumnIndex < 0)
            return;

        // 进度列（索引 5）
        if (e.ColumnIndex != 5)
            return;

        e.Paint(e.CellBounds, DataGridViewPaintParts.All & ~DataGridViewPaintParts.ContentForeground);

        double pct = 0;
        if (e.Value != null) double.TryParse(e.Value.ToString(), out pct);
        pct = Math.Min(Math.Max(pct, 0), 100);

        var bar = new Rectangle(e.CellBounds.X + 6, e.CellBounds.Y + (e.CellBounds.Height - 14) / 2,
            e.CellBounds.Width - 12, 14);
        // 进度槽底色跟随主题，避免深色下露出白条
        UiPaint.FillRoundRect(e.Graphics, bar, 4, Theme.SurfaceAlt);
        if (pct > 0)
        {
            var fill = new Rectangle(bar.X, bar.Y, Math.Max(4, (int)(bar.Width * pct / 100)), bar.Height);
            UiPaint.FillRoundRect(e.Graphics, fill, 4, Theme.Cyan);
        }
        TextRenderer.DrawText(e.Graphics, pct.ToString("0") + "%", Theme.FontUi, bar,
            Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        e.Handled = true;
    }

    /// <summary>
    /// 空状态引导层：队列/历史为空时在表格上方显示提示文案。
    /// DataGridView 在无数据行时不会触发 CellPainting，因此用独立覆盖层实现。
    /// </summary>
    private void UpdateEmptyStates()
    {
        SetEmptyState(QueueGrid, _queueEmptyLabel, L10n.T("empty.queue"));
        SetEmptyState(HistoryGrid, _historyEmptyLabel, L10n.T("empty.history"));
    }

    private static void SetEmptyState(DataGridView grid, Label label, string text)
    {
        if (label == null) return;
        var empty = grid.RowCount == 0;
        label.Visible = empty;
        label.Text = text;
        if (empty)
        {
            // 在表头下方的数据区内垂直居中；空间不足时退化为贴着表头，
            // 始终限制在表格范围内，避免溢出到下方工具条造成重叠。
            const int h = 26;
            var dataTop = grid.ColumnHeadersHeight;
            var dataH = Math.Max(0, grid.Height - dataTop);
            label.Left = 0;
            label.Width = grid.Width;
            label.Height = h;
            label.Top = dataTop + Math.Max(0, (dataH - h) / 2);
        }
    }

    /// <summary>
    /// 启动时异步检查更新（默认开启，仓库内置为 GitHub Release 地址）。
    /// 静默失败，绝不打断用户；发现新版本才提示。
    /// </summary>
    /// <summary>设置页「立即检查」用：忽略当天已检查的限制。</summary>
    internal async Task CheckUpdateNowAsync()
    {
        try
        {
            var result = await UpdateChecker.CheckAsync(force: true);
            if (InvokeRequired) { BeginInvoke(new Action(() => HandleUpdateResult(result))); return; }
            HandleUpdateResult(result);
        }
        catch { /* ignore */ }
    }

    private void HandleUpdateResult(UpdateChecker.Result result)
    {
        if (result == null) return;
        if (result.Available && !string.IsNullOrWhiteSpace(result.ReleaseUrl))
            ShowUpdatePrompt(result);
        else if (!string.IsNullOrWhiteSpace(result.Error))
            MessageBox.Show(this, string.Format(L10n.T("msg.updateFailed"), result.Error), L10n.T("title.checkUpdate"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        else
            MessageBox.Show(this, string.Format(L10n.T("msg.latestVersion"), "v" + UpdateChecker.Version),
                L10n.T("title.checkUpdate"));
    }

    private async Task CheckUpdateAsync()
    {
        try
        {
            var result = await UpdateChecker.CheckAsync();
            if (result == null || !result.Available || string.IsNullOrWhiteSpace(result.ReleaseUrl)) return;
            if (InvokeRequired) { BeginInvoke(new Action(() => ShowUpdatePrompt(result))); return; }
            ShowUpdatePrompt(result);
        }
        catch { /* 更新检查失败完全静默，不影响使用 */ }
    }

    private void ShowUpdatePrompt(UpdateChecker.Result result)
    {
        try
        {
            var notes = (result.ReleaseNotes ?? "").Trim();
            if (notes.Length > 600) notes = notes.Substring(0, 600) + L10n.T("note.notesTruncated");

            var hasAsset = !string.IsNullOrWhiteSpace(result.AssetUrl);
            var message = string.Format(L10n.T("msg.newVersion"), result.LatestVersion, UpdateChecker.Version);
            if (notes.Length > 0) message += "\n\n" + notes;
            message += hasAsset ? "\n\n" + L10n.T("msg.downloadAsset") : "\n\n" + L10n.T("msg.openRelease");

            var answer = MessageBox.Show(this, message, L10n.T("title.newVersion"),
                hasAsset ? MessageBoxButtons.YesNoCancel : MessageBoxButtons.YesNo,
                MessageBoxIcon.Information);
            if (answer != DialogResult.Yes) return;

            if (hasAsset)
            {
                _ = DownloadUpdateAsync(result);
                return;
            }
            Process.Start(new ProcessStartInfo(result.ReleaseUrl) { UseShellExecute = true });
        }
        catch { /* ignore */ }
    }

    /// <summary>
    /// 下载更新包到「下载\updates」目录。
    /// 刻意不覆盖正在运行的 exe（会自锁），下载完提示用户关闭程序后手动替换。
    /// </summary>
    private async Task DownloadUpdateAsync(UpdateChecker.Result result)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Downloads", "updates");
            Directory.CreateDirectory(dir);

            SetBusy(true, L10n.T("status.downloadingUpdate"));
            var progress = new Progress<UpdateProgress>(p => ReportUpdateProgress(p));
            Log($"开始下载更新包：{result.AssetName}");

            var path = await UpdateChecker.DownloadAssetAsync(result, dir, progress).ConfigureAwait(true);

            SetBusy(false);
            var size = new FileInfo(path).Length;
            Log($"更新包下载完成：{path}（{size / 1024.0 / 1024.0:0.0} MB）");
            var answer = MessageBox.Show(this,
                string.Format(L10n.T("msg.updateDownloaded"), path, $"{size / 1024.0 / 1024.0:0.0}"),
                L10n.T("title.updateDownloaded"), MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (answer == DialogResult.Yes)
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"")
                { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SetBusy(false);
            Log(string.Format(L10n.T("msg.updateDownloadFailed"), ex.Message));
            MessageBox.Show(this, string.Format(L10n.T("msg.updateDownloadFailed"), ex.Message), L10n.T("title.checkUpdate"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>把下载进度写进主界面状态栏（避免额外弹窗干扰）。</summary>
    private void ReportUpdateProgress(UpdateProgress value)
    {
        try
        {
            if (StatusText == null || StatusText.IsDisposed) return;
            var text = value.Total > 0
                ? $"下载中 {value.Percent:0}%（{value.Bytes / 1024.0 / 1024.0:0.0} / {value.Total / 1024.0 / 1024.0:0.0} MB）"
                : $"下载中 {value.Bytes / 1024.0 / 1024.0:0.0} MB";
            if (StatusText.InvokeRequired) StatusText.BeginInvoke(new Action(() => StatusText.Text = text));
            else StatusText.Text = text;
        }
        catch { /* ignore */ }
    }

    /// <summary>
    /// 窗口级快捷键处理（对齐 Douzy global-shortcut 的动作集合）。
    /// 用 ProcessCmdKey 而非 KeyDown：可拦截 TextBox/ComboBox 内的按键，
    /// 且只在主窗口聚焦时生效，不会与系统全局热键冲突。
    /// </summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // 弹层/对话框中的按键交给子窗体处理（如 ThemedCombo 的下拉导航）
        if (ActiveControl is ThemedInput && keyData == Shortcuts.Load("cancel"))
        {
            // Esc 在输入框里先交给输入框（清空/退出编辑），不拦截
            return base.ProcessCmdKey(ref msg, keyData);
        }

        if (Matches("paste", keyData))
        {
            try
            {
                var text = Clipboard.GetText();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    UrlBox.Text = text;
                    Log("已从剪贴板粘贴 " + text.Split('\n').Length + " 行链接");
                    Add_Click(null, EventArgs.Empty);
                }
            }
            catch (Exception ex) { Log("读取剪贴板失败：" + ex.Message); }
            return true;
        }
        if (Matches("start", keyData)) { if (!_busy) Start_Click(null, EventArgs.Empty); return true; }
        if (Matches("cancel", keyData)) { if (_busy) Cancel_Click(null, EventArgs.Empty); return true; }
        if (Matches("theme", keyData)) { ToggleTheme(); return true; }
        if (Matches("language", keyData)) { CycleLanguage(); return true; }
        if (Matches("folder", keyData)) { OpenFolder_Click(null, EventArgs.Empty); return true; }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    private static bool Matches(string action, Keys keyData)
        => keyData == Services.Shortcuts.Load(action);
}
