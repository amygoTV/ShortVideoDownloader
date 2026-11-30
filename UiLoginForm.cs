using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using VideoDownloader.Services;
using VideoDownloader.UI;

namespace VideoDownloader;

/// <summary>
/// 通用“登录获取 Cookie”窗口（WinForm + WebView2）。
///
/// 机制仿 Douzy（douyin-downloader-desktop）：
///   1. 左侧选平台，右侧内置浏览器加载该平台官网；
///   2. 用户扫码 / 账密登录（在内置浏览器里完成，Cookie 落在全局共享的 user-data 目录）；
///   3. 定时探测平台“登录 marker cookie”；
///   4. 一旦确认登录，导出 Netscape cookies.txt 并合并进全局 Cookie 罐；
///   5. 自动捕获与手动“导出并应用”两条路径，导出后主窗口与所有内置页面立即可用。
///
/// 关键设计（v1.1.0）：
///   - 全应用共用 BrowserSession 的唯一 user-data 目录与环境，登录态天然处处可见；
///   - 已登录的平台直接提示「无需重复登录」，避免用户反复扫码；
///   - UA 伪装成普通 Chrome，避免站点因 WebView2 特征拒绝渲染登录框；
///   - 登录判定用“关键 Cookie 名存在”，并给一个宽松的“手动导出”兜底。
/// </summary>
public sealed class UiLoginForm : Form
{
    /// <summary>平台定义。Marker 为判定已登录的关键 Cookie 名（任意一个存在即认为已登录）。</summary>
    public sealed class Platform
    {
        public string Key;
        public string Name;
        public string Url;
        public string[] Domains;   // 导出时从这些域读取 Cookie
        public string[] Markers;   // 登录态判定 cookie 名
        public Color Brand;        // 平台标识色
        public string Glyph;       // 单字/双字标识
        public string Tip;
    }

    private static readonly Platform[] Platforms =
    {
        new Platform
        {
            Key = "douyin", Name = "抖音", Url = "https://www.douyin.com/",
            Domains = new[] { ".douyin.com", ".iesdouyin.com" },
            Markers = new[] { "sessionid_ss", "sessionid", "sid_guard", "passport_csrf_token" },
            Brand = Color.FromArgb(0xFE, 0x2C, 0x55), Glyph = "抖",
            Tip = "扫码或手机号登录抖音网页版"
        },
        new Platform
        {
            Key = "bilibili", Name = "哔哩哔哩", Url = "https://www.bilibili.com/",
            Domains = new[] { ".bilibili.com" },
            Markers = new[] { "SESSDATA", "bili_jct", "DedeUserID" },
            Brand = Color.FromArgb(0xFB, 0x72, 0x9D), Glyph = "B",
            Tip = "登录后可用 B 站高清画质"
        },
        new Platform
        {
            Key = "youtube", Name = "YouTube", Url = "https://www.youtube.com/",
            Domains = new[] { ".youtube.com", ".google.com" },
            Markers = new[] { "LOGIN_INFO", "SID", "HSID", "SAPISID" },
            Brand = Color.FromArgb(0xFF, 0x00, 0x00), Glyph = "YT",
            Tip = "Google 账号登录，用于年龄/会员限制视频"
        },
        new Platform
        {
            Key = "x", Name = "X (Twitter)", Url = "https://x.com/",
            Domains = new[] { ".x.com", ".twitter.com" },
            Markers = new[] { "auth_token", "ct0" },
            Brand = Color.FromArgb(0x1D, 0x9B, 0xF0), Glyph = "X",
            Tip = "登录 X 后可下载受限内容"
        },
        new Platform
        {
            Key = "weibo", Name = "微博", Url = "https://weibo.com/",
            Domains = new[] { ".weibo.com", ".sina.com.cn" },
            Markers = new[] { "SUB", "SUBP", "ALF" },
            Brand = Color.FromArgb(0xE6, 0x16, 0x2C), Glyph = "微博",
            Tip = "登录微博网页版"
        },
        new Platform
        {
            Key = "xiaohongshu", Name = "小红书", Url = "https://www.xiaohongshu.com/",
            Domains = new[] { ".xiaohongshu.com" },
            Markers = new[] { "web_session", "a1", "gid" },
            Brand = Color.FromArgb(0xFF, 0x24, 0x44), Glyph = "红书",
            Tip = "扫码登录小红书"
        },
        new Platform
        {
            Key = "kuaishou", Name = "快手", Url = "https://www.kuaishou.com/",
            Domains = new[] { ".kuaishou.com" },
            Markers = new[] { "userId", "kuaishou.web.cp.api_ph", "session" },
            Brand = Color.FromArgb(0xFF, 0x66, 0x00), Glyph = "快",
            Tip = "扫码登录快手网页版"
        },
        new Platform
        {
            Key = "zhihu", Name = "知乎", Url = "https://www.zhihu.com/",
            Domains = new[] { ".zhihu.com" },
            Markers = new[] { "z_c0", "SESSIONID" },
            Brand = Color.FromArgb(0x00, 0x62, 0xD0), Glyph = "知",
            Tip = "登录知乎网页版"
        },
    };

    private static readonly string RootDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShortVideoDownloader");
    private static readonly string CookieDir = Path.Combine(RootDir, "cookies");
    private static readonly string LogPath = Path.Combine(RootDir, "login.log");

    private readonly WebView2 _browser;
    private readonly ListBox _platformList;
    private readonly Label _title, _tip, _stateLabel, _cookieInfo;
    private readonly FlatButton _exportButton, _openFolderButton, _clearButton, _closeButton;
    private readonly Timer _detectTimer;
    private readonly FlowLayoutPanel _header;

    private CoreWebView2CookieManager _cookieManager;
    private Platform _current;
    private bool _ready;
    private bool _autoCaptured;
    private string _lastCookieFile = "";

    /// <summary>最近一次成功导出的 cookies.txt 路径（供主窗口对接）。</summary>
    public string CookieFile => _lastCookieFile;

    /// <summary>当前选中的平台 key（供主窗口按平台刷新登录状态）。</summary>
    public string CurrentPlatformKey => _current?.Key ?? "";

    /// <summary>平台数量（供命令行自检预选平台）。</summary>
    public int PlatformCount => Platforms.Length;

    public string GetPlatformKey(int index) => Platforms[index].Key;

    public void SelectPlatform(int index)
    {
        if (index >= 0 && index < _platformList.Items.Count)
            _platformList.SelectedIndex = index;
    }

    /// <summary>关闭后主窗口刷新 Cookie 源用。</summary>
    public event EventHandler CookiesReady;

    public UiLoginForm()
    {
        Text = "登录获取 Cookie";
        ClientSize = new Size(1080, 720);
        MinimumSize = new Size(900, 600);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg;
        Font = Theme.FontUi;
        Icon = AppIcons.MakeIcon();

        // ── 顶部标题 ──
        _title = new Label
        {
            Text = "登录获取 Cookie", Font = Theme.FontTitle, ForeColor = Theme.Text,
            Dock = DockStyle.Top, Height = 52, Padding = new Padding(20, 12, 0, 0)
        };
        _header = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, Height = 44, BackColor = Theme.Surface,
            FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Padding = new Padding(14, 6, 0, 0)
        };
        _exportButton = FlatButton.Primary("导出并应用 Cookie", "save");
        _exportButton.Width = 150;
        _openFolderButton = FlatButton.Secondary("打开 Cookie 目录", "folder");
        _openFolderButton.Width = 130;
        _clearButton = FlatButton.Secondary("清除本站登录", "clear");
        _clearButton.Width = 120;
        _closeButton = FlatButton.Secondary("关闭", "cancel");
        _closeButton.Width = 80;
        // 先加 Fill/Right 顺序：按钮靠右
        _header.Controls.Add(_closeButton);
        _header.Controls.Add(_clearButton);
        _header.Controls.Add(_openFolderButton);
        _header.Controls.Add(_exportButton);

        // ── 左侧平台列表 ──
        _platformList = new ListBox
        {
            Dock = DockStyle.Left, Width = 190, BackColor = Theme.Surface,
            BorderStyle = BorderStyle.None, IntegralHeight = false,
            Font = new Font("Microsoft YaHei UI", 10F)
        };
        _platformList.DrawMode = DrawMode.OwnerDrawFixed;
        _platformList.ItemHeight = 46;
        _platformList.DrawItem += PlatformList_DrawItem;

        // ── 右侧浏览器 ──
        _browser = new WebView2 { Dock = DockStyle.Fill };

        _tip = new Label
        {
            Dock = DockStyle.Bottom, Height = 44, BackColor = Theme.Surface,
            ForeColor = Theme.TextMuted, Padding = new Padding(14, 12, 0, 0), AutoSize = false
        };
        _stateLabel = new Label
        {
            Text = "正在初始化浏览器...", Dock = DockStyle.Top, Height = 34,
            BackColor = Color.FromArgb(0xFF, 0xF7, 0xE7), ForeColor = Color.FromArgb(0x9C, 0x66, 0x00),
            Padding = new Padding(14, 8, 0, 0), AutoSize = false
        };
        _cookieInfo = new Label
        {
            Text = "尚未导出 Cookie", Dock = DockStyle.Bottom, Height = 30,
            BackColor = Theme.Surface, ForeColor = Theme.TextMuted,
            Padding = new Padding(14, 6, 0, 0), AutoSize = false
        };

        Controls.Add(_browser);
        Controls.Add(_platformList);
        Controls.Add(_stateLabel);
        Controls.Add(_tip);
        Controls.Add(_cookieInfo);
        Controls.Add(_header);
        Controls.Add(_title);

        _detectTimer = new Timer { Interval = 1500 };
        _detectTimer.Tick += DetectTimer_Tick;

        // 平台列表填充
        foreach (var p in Platforms) _platformList.Items.Add(p);
        if (_platformList.Items.Count > 0) _platformList.SelectedIndex = 0;

        _platformList.SelectedIndexChanged += PlatformList_SelectedIndexChanged;
        _exportButton.Click += (_, _) => ExportAndApply();
        _openFolderButton.Click += (_, _) => OpenCookieFolder();
        _clearButton.Click += (_, _) => ClearCurrentSite();
        _closeButton.Click += (_, _) => Close();
        Shown += async (_, _) => await InitAsync();
        FormClosing += (_, _) => { _detectTimer.Stop(); _browser.Dispose(); };
    }

    private void PlatformList_DrawItem(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _platformList.Items.Count) return;
        var p = (Platform)_platformList.Items[e.Index];
        var selected = (e.State & DrawItemState.Selected) != 0;
        e.DrawBackground();
        using (var bg = new SolidBrush(selected ? Theme.Primary : Theme.Surface))
            e.Graphics.FillRectangle(bg, e.Bounds);

        // 品牌圆角方块 + 单字
        var box = new Rectangle(e.Bounds.X + 10, e.Bounds.Y + 7, 30, 30);
        using (var brush = new SolidBrush(p.Brand))
            e.Graphics.FillRectangle(brush, box);
        var glyphFont = new Font("Microsoft YaHei UI", p.Glyph.Length > 1 ? 11F : 15F, FontStyle.Bold);
        using (glyphFont)
        using (var fore = new SolidBrush(Color.White))
        {
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            e.Graphics.DrawString(p.Glyph, glyphFont, fore, box, sf);
        }
        using (var text = new SolidBrush(selected ? Color.White : Theme.Text))
            e.Graphics.DrawString(p.Name, new Font("Microsoft YaHei UI", 10F), text,
                new PointF(e.Bounds.X + 48, e.Bounds.Y + 14));
    }

    private void PlatformList_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (_platformList.SelectedIndex < 0) return;
        _current = (Platform)_platformList.Items[_platformList.SelectedIndex];
        _tip.Text = "  " + _current.Tip + "  ·  登录成功后会自动导出 Cookie（也可手动点“导出并应用”）";
        _autoCaptured = LoginStateStore.IsLoggedIn(_current.Key);
        _lastCookieFile = _autoCaptured ? LoginStateStore.CookiePath(_current.Key) : "";
        UpdateCookieInfo();
        if (_ready) NavigateCurrent();
    }

    private async Task InitAsync()
    {
        try
        {
            Log("INIT start");
            Directory.CreateDirectory(CookieDir);
            var core = await BrowserSession.AttachAsync(_browser);
            core.NewWindowRequested += (_, args) => args.Handled = true;

            _cookieManager = core.CookieManager;
            _ready = true;
            BrowserSession.RebuildAllCookies();
            Log("INIT ok ua=" + core.Settings.UserAgent + " global-cookies=" + BrowserSession.GlobalCookieCount());
            NavigateCurrent();
            _detectTimer.Start();
        }
        catch (Exception ex)
        {
            Log("INIT fail " + ex);
            SetState("内置浏览器初始化失败：" + ex.Message, false);
            MessageBox.Show(this,
                "内置浏览器初始化失败：\n" + ex.Message +
                "\n\n请确认已安装 Microsoft Edge WebView2 Runtime（Win10/11 通常自带）。",
                "登录获取 Cookie", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void NavigateCurrent()
    {
        if (_current == null) return;
        if (LoginStateStore.IsLoggedIn(_current.Key))
            SetState("✓ " + _current.Name + " 已登录，Cookie 在软件内全局生效，无需重复登录；换账号请点「清除本站登录」。", true);
        else
            SetState("请在本窗口中登录 " + _current.Name + " ...", false);
        Log("NAV " + _current.Url);
        _browser.Source = new Uri(_current.Url);
    }

    /// <summary>探测当前平台是否出现登录 marker cookie；首次出现时自动导出。</summary>
    private async void DetectTimer_Tick(object sender, EventArgs e)
    {
        if (!_ready || _current == null || _autoCaptured) return;
        try
        {
            var logged = await HasLoginMarkers(_current);
            if (logged)
            {
                SetState("✓ 已检测到 " + _current.Name + " 登录态，正在同步全局 Cookie...", true);
                var path = await BrowserSession.ExportPlatformAsync(
                    _browser.CoreWebView2, _current.Key, _current.Domains);
                _lastCookieFile = path;
                _autoCaptured = true;
                UpdateCookieInfo();
                CookiesReady?.Invoke(this, EventArgs.Empty);
                Log("AUTO capture " + path);
            }
        }
        catch (Exception ex) { Log("DETECT fail " + ex.Message); }
    }

    private async Task<bool> HasLoginMarkers(Platform p)
    {
        foreach (var domain in p.Domains)
        {
            var cookies = await _cookieManager.GetCookiesAsync("https://" + domain.TrimStart('.'));
            foreach (var marker in p.Markers)
            {
                if (cookies.Any(c => string.Equals(c.Name, marker, StringComparison.OrdinalIgnoreCase)
                                     && !string.IsNullOrEmpty(c.Value)))
                    return true;
            }
        }
        return false;
    }

    private async void ExportAndApply()
    {
        if (!_ready || _current == null) return;
        try
        {
            var path = await BrowserSession.ExportPlatformAsync(
                _browser.CoreWebView2, _current.Key, _current.Domains);
            _lastCookieFile = path;
            UpdateCookieInfo();
            CookiesReady?.Invoke(this, EventArgs.Empty);
            SetState("✓ Cookie 已导出并应用，可关闭窗口返回下载。", true);
            Log("MANUAL capture " + path);
            MessageBox.Show(this,
                "已导出 " + _current.Name + " 的 Cookie：\n" + path +
                "\n\n主窗口的“登录状态”已自动切换为该 cookies.txt。",
                "导出成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            Log("EXPORT fail " + ex);
            MessageBox.Show(this, "导出 Cookie 失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // Cookie 导出统一由 BrowserSession 完成：单平台文件 + 全局 all-cookies.txt 同步更新。

    private async void ClearCurrentSite()
    {
        if (!_ready || _current == null) return;
        var result = MessageBox.Show(this,
            "确定清除 " + _current.Name + " 在本工具的登录状态吗？\n下次需要重新登录。",
            "清除登录", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (result != DialogResult.Yes) return;
        try
        {
            // 全局会话 + 单平台文件 + 全局 Cookie 罐一起清除，避免"清了又自动回来"
            await BrowserSession.ClearPlatformAsync(_browser.CoreWebView2, _current.Key);
            _autoCaptured = false;
            _lastCookieFile = "";
            UpdateCookieInfo();
            NavigateCurrent();
            SetState("已清除 " + _current.Name + " 登录状态，请重新登录。", false);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "清除失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OpenCookieFolder()
    {
        try
        {
            Directory.CreateDirectory(CookieDir);
            System.Diagnostics.Process.Start("explorer.exe", "\"" + CookieDir + "\"");
        }
        catch (Exception ex) { Log("OPEN fail " + ex.Message); }
    }

    private void UpdateCookieInfo()
    {
        var global = BrowserSession.GlobalCookieCount();
        var tail = $"  ·  全局 Cookie {global} 条，所有内置窗口共享";
        if (string.IsNullOrEmpty(_lastCookieFile) || !File.Exists(_lastCookieFile))
        {
            _cookieInfo.Text = "  Cookie 状态：未导出" + tail;
            return;
        }
        var fi = new FileInfo(_lastCookieFile);
        _cookieInfo.Text = $"  Cookie 状态：已导出 {fi.Length:N0} 字节  ·  {_lastCookieFile}{tail}";
    }

    private void SetState(string text, bool success)
    {
        if (InvokeRequired) { BeginInvoke(new Action(() => SetState(text, success))); return; }
        _stateLabel.Text = "  " + text;
        _stateLabel.ForeColor = success ? Theme.Success : Color.FromArgb(0x9C, 0x66, 0x00);
        _stateLabel.BackColor = success ? Color.FromArgb(0xE7, 0xF6, 0xEC) : Color.FromArgb(0xFF, 0xF7, 0xE7);
    }

    private static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
            File.AppendAllText(LogPath, $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch { /* ignore */ }
    }
}
