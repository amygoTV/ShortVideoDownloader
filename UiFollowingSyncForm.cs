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
using Newtonsoft.Json.Linq;
using VideoDownloader.Models;
using VideoDownloader.Services;
using VideoDownloader.UI;

namespace VideoDownloader;

/// <summary>
/// 关注列表读取窗口（v1.1.0 重构）。
///
/// 之前"同步关注列表永远是 0 位博主"的四个原因与对应修复：
///   1. 用独立 webview2 用户数据目录 → 拿不到登录窗口的 Cookie。现在统一 BrowserSession 全局会话。
///   2. 必须手动点"开始同步"才工作，直接点"完成"就是空列表。现在页面加载后自动开始。
///   3. 只 hook fetch/XHR，接口路径变化或页面用别的方式请求就完全收不到。
///      现在同时用 WebResourceResponseReceived 抓响应体、注入脚本抓 fetch/XHR、DOM 链接兜底。
///   4. 解析器只认顶层 followings + status_code=0。现在兼容 data 包装/多种列表名/嵌套 user 对象。
///
/// 另外：自动点击"关注"标签、滚动所有可滚动容器、点"加载更多"、
/// 未登录时提供窗口内「登录抖音」按钮、详细诊断日志 following-sync.log。
/// </summary>
public sealed class UiFollowingSyncForm : Form
{
    // 抖音 2026 新版个人主页已移除 showTab=follow 标签页；
    // 真正的关注列表入口是主页头部「关注 N」统计块（data-e2e="user-info-follow"），
    // 点击后弹出关注列表并请求 /aweme/v1/web/user/following/list/。
    private const string FollowUrl = "https://www.douyin.com/user/self";

    // 注入到每个文档：捕获接口响应 + 自动点开关注标签 + DOM 兜底扫描博主链接
    private const string HookScript = @"
(function () {
  if (window.__svdFollowHooked) { return; }
  window.__svdFollowHooked = true;
  var frags = ['/aweme/v1/web/user/following/list/', '/aweme/v1/web/user/following/',
               '/aweme/v1/web/user/follower/list/', '/aweme/v1/web/user/follow/',
               '/user/following/list/', '/user/follower/list/', '/aweme/v2/web/user/following/'];
  function match(u) {
    if (typeof u !== 'string') { return false; }
    for (var i = 0; i < frags.length; i++) { if (u.indexOf(frags[i]) >= 0) { return true; } }
    return false;
  }
  function send(type, body) {
    try { window.chrome.webview.postMessage({ type: type, body: String(body) }); } catch (e) { }
  }
  var origFetch = window.fetch;
  if (origFetch) {
    window.fetch = function () {
      var p = origFetch.apply(this, arguments);
      try {
        var a = arguments[0];
        var url = (a && a.url) ? a.url : a;
        if (match(String(url))) {
          p.then(function (r) { return r.clone().text(); }).then(function (t) { send('following', t); }).catch(function () { });
        }
      } catch (e) { }
      return p;
    };
  }
  var origOpen = XMLHttpRequest.prototype.open;
  XMLHttpRequest.prototype.open = function (method, url) { this.__svdUrl = url; return origOpen.apply(this, arguments); };
  var origSend = XMLHttpRequest.prototype.send;
  XMLHttpRequest.prototype.send = function () {
    if (match(String(this.__svdUrl))) {
      this.addEventListener('load', function () { try { send('following', this.responseText); } catch (e) { } });
    }
    return origSend.apply(this, arguments);
  };

  // 打开关注列表弹窗/标签，且只点一次。
  // v1.4.1：抖音 2026 新版个人主页已移除 showTab=follow 标签页，
  // 入口改为主页头部「关注 N」统计块（data-e2e=""user-info-follow""），点击后弹出列表并发 following/list 接口。
  // 旧版只认 role=tab 的「关注」，绝不点顶部导航的「关注」频道链接（会跳到 /follow 空页）。
  window.__svdTabClicked = false;
  window.__svdOpenFollowList = function () {
    if (window.__svdTabClicked) { return true; }
    try {
      var trigger = document.querySelector('[data-e2e=""user-info-follow""]');
      if (trigger) {
        var label = (trigger.innerText || '').trim().replace(/\s+/g, ' ');
        var r0 = trigger.getBoundingClientRect();
        // 骨架屏阶段该节点也存在，但只有「关注」没有数字；此时点击不会弹列表。
        // 必须等关注数（如「关注 145」）渲染出来再点，否则会永久错过入口。
        if (r0.width > 0 && r0.height > 0 && /\d/.test(label)) {
          window.__svdTabClicked = true;
          trigger.click();
          send('diag', 'clicked-user-info-follow:' + label.slice(0, 40));
          return true;
        }
      }
      var tabs = document.querySelectorAll('[role=tab]');
      for (var i = 0; i < tabs.length; i++) {
        var t = (tabs[i].innerText || '').trim();
        if (t !== '关注' && t !== '关注列表') { continue; }
        var r = tabs[i].getBoundingClientRect();
        if (r.width <= 0 || r.height <= 0) { continue; }
        var selected = tabs[i].getAttribute('aria-selected') === 'true' ||
                       (tabs[i].className || '').indexOf('active') >= 0 ||
                       (tabs[i].className || '').indexOf('selected') >= 0;
        window.__svdTabClicked = true;
        if (selected) {
          send('diag', 'follow-tab-already-active');
        } else {
          tabs[i].click();
          send('diag', 'clicked-follow-tab-once:' + t);
        }
        return true;
      }
    } catch (e) { }
    return false;
  };
  window.__svdClickFollowTab = window.__svdOpenFollowList;

  // DOM 兜底：即使一个接口响应都没抓到，页面上的 /user/ 链接也能还原出博主
  window.__svdScanDom = function () {
    try {
      var out = [], seen = {};
      var as = document.querySelectorAll('a[href*=""/user/""]');
      for (var i = 0; i < as.length; i++) {
        var m = (as[i].getAttribute('href') || '').match(/\/user\/([A-Za-z0-9_\-]{8,})/);
        if (!m || m[1] === 'self' || seen[m[1]]) { continue; }
        seen[m[1]] = true;
        var name = (as[i].innerText || '').trim();
        if (!name) {
          var p = as[i].parentElement;
          for (var k = 0; k < 3 && p && !name; k++) {
            var lines = (p.innerText || '').split('\n').map(function (s) { return s.trim(); })
                .filter(function (s) { return s && s.length < 40; });
            if (lines.length) { name = lines[0]; }
            p = p.parentElement;
          }
        }
        var img = as[i].querySelector('img');
        out.push({ sec: m[1], name: name.slice(0, 40), avatar: img ? (img.src || '') : '' });
      }
      if (out.length) { send('dom', JSON.stringify(out)); }
      return out.length;
    } catch (e) { return 0; }
  };

  window.__svdScrollFollow = function () {
    try {
      window.__svdOpenFollowList();
      var se = document.scrollingElement || document.documentElement;
      var h = Math.max(se ? se.scrollHeight : 0, document.body ? document.body.scrollHeight : 0);
      window.scrollTo(0, h); if (se) { se.scrollTop = h; }
      var all = document.querySelectorAll('div,ul,section');
      for (var i = 0; i < all.length; i++) {
        var d = all[i].scrollHeight - all[i].clientHeight;
        if (d > 20 && all[i].clientHeight > 150) { all[i].scrollTop = all[i].scrollHeight; }
      }
      var more = document.querySelectorAll('button,div,span,a');
      for (var j = 0; j < more.length; j++) {
        var t = (more[j].innerText || '').trim();
        if (t === '加载更多' || t === '查看更多' || t === '展开更多') { more[j].click(); break; }
      }
      window.__svdScanDom();
    } catch (e) { }
  };

  var tries = 0;
  var timer = setInterval(function () {
    tries++;
    window.__svdClickFollowTab();
    window.__svdScanDom();
    if (tries > 30) { clearInterval(timer); }
  }, 1200);
  window.addEventListener('load', function () { window.__svdClickFollowTab(); window.__svdScanDom(); });
})();";

    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ShortVideoDownloader", "following-sync.log");

    private readonly WebView2 _browser;
    private readonly Label _status;
    private readonly Timer _scrollTimer;
    private readonly FlatButton _startButton, _stopButton, _finishButton, _cancelButton, _loginButton;
    private readonly Dictionary<string, FollowingEntry> _found =
        new Dictionary<string, FollowingEntry>(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new object();

    private bool _initialized;
    private bool _reading;
    private bool _tickBusy;
    private int _idleRounds;
    private int _lastCount;
    private int _maxItems;

    // 诊断计数（写入日志并在状态栏提示，定位"到底是哪一步没拿到数据"）
    private int _apiResponses;
    private int _webMessages;
    private int _domHits;
    private int _lastStatus;
    private string _lastApiMessage = "";

    /// <summary>页面加载完成后自动开始滚动读取（默认开启）。</summary>
    public bool AutoStart { get; set; } = true;

    /// <summary>
    /// 后台模式：不显示浏览器窗口，只把抓取过程通过 LogLine 推送给日志窗口。
    /// WebView2 仍需要一个不可见的 Form 承载消息循环，主程序循环即可满足。
    /// </summary>
    public bool Headless { get; set; }

    /// <summary>实时日志行（UI 线程外也可能触发，订阅方负责 Invoke）。</summary>
    public event Action<string> LogLine;

    /// <summary>后台读取完成（正常到底、达到上限或手动停止）。</summary>
    public event EventHandler Completed;

    public List<FollowingEntry> Items
    {
        get { lock (_gate) return _found.Values.OrderBy(e => e.Nickname).ToList(); }
    }

    /// <summary>给管理器的诊断摘要。</summary>
    public string Diagnostics
        => $"接口响应 {_apiResponses} 次 / 页面消息 {_webMessages} 次 / DOM 兜底 {_domHits} 次 / 末次 status_code={_lastStatus} {_lastApiMessage}";

    /// <summary>关注列表接口成功解析的响应次数；为 0 时只有 DOM 兜底，结果可能残缺，禁止覆盖已有列表。</summary>
    public int ApiResponses => _apiResponses;

    public UiFollowingSyncForm(int maxItems = 500)
    {
        _maxItems = maxItems > 0 ? maxItems : int.MaxValue;  // 0 = 不限量
        Text = "同步关注列表 · " + AppVersion.Display;
        ClientSize = new Size(1024, 720);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg;
        Font = Theme.FontUi;
        Icon = AppIcons.MakeIcon();

        try { File.WriteAllText(LogPath, ""); } catch { /* ignore */ }
        Line("INIT v" + AppVersion.Version + " session=" + BrowserSession.UserDataDir +
            " globalCookies=" + BrowserSession.GlobalCookieCount() +
            " douyinLoggedIn=" + LoginStateStore.IsLoggedIn("douyin"));

        _browser = new WebView2 { Dock = DockStyle.Fill };
        _status = new Label
        {
            Dock = DockStyle.Top, Height = 44, Padding = new Padding(12, 12, 0, 0),
            Text = "正在初始化内置浏览器...", ForeColor = Theme.Text, BackColor = Theme.Surface,
            AutoSize = false
        };
        _startButton = FlatButton.Primary("开始同步", "refresh");
        _stopButton = FlatButton.Secondary("停止", "stop");
        _finishButton = FlatButton.Primary("完成，保存关注列表", "check");
        _cancelButton = FlatButton.Secondary("取消", "cancel");
        _loginButton = FlatButton.Secondary("登录 / 重新登录抖音", "lock");
        _loginButton.Width = 170;
        _stopButton.Enabled = false;

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Theme.Surface, Padding = new Padding(10) };
        _cancelButton.Dock = DockStyle.Right;
        _finishButton.Dock = DockStyle.Right;
        _stopButton.Dock = DockStyle.Right;
        _startButton.Dock = DockStyle.Right;
        // 两个 Dock=Right 以上的按钮必须放同一 FlowLayoutPanel，直接 Add 会互相覆盖
        var leftButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Left, Width = 190, FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false, BackColor = Theme.Surface, Padding = new Padding(0, 4, 0, 0)
        };
        leftButtons.Controls.Add(_loginButton);
        bottom.Controls.Add(leftButtons);
        bottom.Controls.Add(_cancelButton);
        bottom.Controls.Add(_finishButton);
        bottom.Controls.Add(_stopButton);
        bottom.Controls.Add(_startButton);

        Controls.Add(_browser);
        Controls.Add(_status);
        Controls.Add(bottom);

        _scrollTimer = new Timer { Interval = 1800 };
        _scrollTimer.Tick += OnScrollTick;

        _startButton.Click += (_, _) => StartReading();
        _stopButton.Click += (_, _) => StopReading("已手动停止。");
        _finishButton.Click += (_, _) => Finish_Click();
        _cancelButton.Click += (_, _) => DialogResult = DialogResult.Cancel;
        _loginButton.Click += (_, _) => OpenLogin();
        FormClosing += (_, _) => { _scrollTimer.Stop(); try { _browser.Dispose(); } catch { } };
        Shown += async (_, _) => await InitializeAsync();
    }

    public event EventHandler ReadingStopped;

    /// <summary>日志窗口「停止读取」按钮调用。</summary>
    public void RequestStop() => StopReading("用户手动停止。");

    /// <summary>供后台模式调用：初始化浏览器（若尚未初始化）并开始读取。</summary>
    public async Task StartAsync()
    {
        if (!_initialized) await InitializeAsync();
        if (_initialized) StartReading();
    }

    private async Task InitializeAsync()
    {
        if (_initialized) return;
        try
        {
            // 全局会话：与登录窗口共享 Cookie，不再需要在此窗口重复登录。
            var core = await BrowserSession.AttachAsync(_browser);
            core.WebMessageReceived += OnWebMessage;
            core.WebResourceResponseReceived += OnResponseReceived;
            core.NavigationCompleted += OnNavigationCompleted;
            core.NewWindowRequested += (_, args) => args.Handled = true;
            await core.AddScriptToExecuteOnDocumentCreatedAsync(HookScript);

            _initialized = true;
            _browser.Source = new Uri(FollowUrl);
            SetStatus(LoginStateStore.IsLoggedIn("douyin")
                ? "已加载全局登录 Cookie，正在打开关注页..."
                : "尚未检测到抖音登录态，建议点左下「登录 / 重新登录抖音」。");
            Line("INIT ok url=" + FollowUrl);
        }
        catch (Exception ex)
        {
            Line("INIT fail " + ex);
            SetStatus("内置浏览器初始化失败：" + ex.Message);
        }
    }

    private void OnNavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        Line($"NAV success={e.IsSuccess} status={e.WebErrorStatus} url={_browser.Source}");
        if (!e.IsSuccess) { SetStatus("页面加载失败：" + e.WebErrorStatus); return; }
        if (!AutoStart || _reading || Headless) return;
        // 等页面渲染出"关注"标签后再开始，避免第一轮空跑
        var timer = new Timer { Interval = 2000 };
        timer.Tick += (_, __) =>
        {
            timer.Stop();
            timer.Dispose();
            if (!IsDisposed && AutoStart && !_reading) StartReading();
        };
        timer.Start();
    }

    private void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            var msg = JObject.Parse(e.WebMessageAsJson);
            var type = msg["type"]?.Value<string>() ?? "";
            var body = msg["body"]?.Value<string>();
            if (string.IsNullOrWhiteSpace(body)) return;
            _webMessages++;
            if (type == "dom")
            {
                var entries = DouyinFollowingParser.ParseDomList(body);
                _domHits++;
                Line($"DOM entries={entries.Count} rawLen={body.Length} raw={body.Substring(0, Math.Min(200, body.Length))}");
                Merge(entries);
                return;
            }
            if (type == "diag") { Line("DIAG " + body); return; }
            if (type == "following") HandlePayload(body, "hook");
        }
        catch (Exception ex) { Line("MSG fail " + ex.Message); }
    }

    /// <summary>网络层直接读响应体：即使页面不经过 fetch/XHR hook 也能拿到数据。</summary>
    private async void OnResponseReceived(object sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
    {
        try
        {
            var uri = e.Request.Uri;
            if (!DouyinFollowingParser.IsFollowingApi(uri)) return;
            if (e.Response.StatusCode != 200) { Line($"RESP {e.Response.StatusCode} {uri}"); return; }
            using (var content = await e.Response.GetContentAsync())
            {
                if (content == null) return;
                using (var reader = new StreamReader(content, Encoding.UTF8))
                {
                    var json = await reader.ReadToEndAsync();
                    Line($"RESP 200 {uri} len={json.Length}");
                    HandlePayload(json, "network");
                }
            }
        }
        catch (Exception ex) { Line("RESP fail " + ex.Message); }
    }

    private void HandlePayload(string json, string source)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        bool hasMore;
        int status;
        DouyinFollowingParser.ParseInfo info;
        var entries = DouyinFollowingParser.Parse(json, out hasMore, out status, out info);
        _apiResponses++;
        _lastStatus = status;
        _lastApiMessage = info.ApiMessage;
        Line($"API source={source} len={json.Length} entries={entries.Count} hasMore={hasMore} {info}");
        if (entries.Count == 0 && info.RawCount == 0)
            Line("API head=" + json.Substring(0, Math.Min(240, json.Length)).Replace("\n", " "));
        Merge(entries);
        if (status != 0 && status != -1 && _found.Count == 0)
            SetStatus($"接口返回 status_code={status}，通常是未登录或需要滑块验证；请点左下登录按钮后重试。");
        else
            UpdateStatus();
    }

    private void Merge(IEnumerable<FollowingEntry> entries)
    {
        if (entries == null) return;
        var added = 0;
        lock (_gate)
        {
            foreach (var entry in entries)
            {
                if (string.IsNullOrWhiteSpace(entry.SecUid)) continue;
                FollowingEntry existing;
                if (_found.TryGetValue(entry.SecUid, out existing))
                {
                    // 接口数据优先：DOM 兜底可能只有昵称，别把好数据覆盖掉
                    if (string.IsNullOrWhiteSpace(existing.UniqueId) && !string.IsNullOrWhiteSpace(entry.UniqueId))
                        existing.UniqueId = entry.UniqueId;
                    if (string.IsNullOrWhiteSpace(existing.Nickname) && !string.IsNullOrWhiteSpace(entry.Nickname))
                        existing.Nickname = entry.Nickname;
                    if (string.IsNullOrWhiteSpace(existing.Avatar) && !string.IsNullOrWhiteSpace(entry.Avatar))
                        existing.Avatar = entry.Avatar;
                }
                else { _found[entry.SecUid] = entry; added++; }
            }
        }
        if (added > 0) Line($"MERGE +{added} total={_found.Count}");
        UpdateStatus();
    }

    private void StartReading()
    {
        if (!_initialized || _reading) return;
        _reading = true;
        _idleRounds = 0;
        _lastCount = _found.Count;
        _startButton.Enabled = false;
        _stopButton.Enabled = true;
        SetStatus("开始同步，正在自动打开关注标签并滚动加载...");
        Line("READ start auto=" + AutoStart);
        _scrollTimer.Start();
    }

    private void StopReading(string reason)
    {
        if (!_reading) return;
        _reading = false;
        _scrollTimer.Stop();
        _startButton.Enabled = true;
        _stopButton.Enabled = false;
        SetStatus($"已读取 {_found.Count} 位博主。{reason}  {Diagnostics}");
        Line($"READ stop items={_found.Count} {reason} {Diagnostics}");
        ReadingStopped?.Invoke(this, EventArgs.Empty);
        Completed?.Invoke(this, EventArgs.Empty);
    }

    private void OnScrollTick(object sender, EventArgs e)
    {
        if (!_reading || _tickBusy) return;
        _tickBusy = true;
        try
        {
            if (_found.Count == _lastCount) _idleRounds++;
            else { _idleRounds = 0; _lastCount = _found.Count; }

            if (_idleRounds >= 12 || _found.Count >= _maxItems)
            {
                StopReading(_found.Count >= _maxItems
                    ? "已达到设定上限。"
                    : (_found.Count == 0 ? "持续无数据，请查看 following-sync.log 或点登录按钮。" : "连续多次滚动无新增，可能已到底。"));
                return;
            }
            _ = _browser.CoreWebView2.ExecuteScriptAsync("window.__svdScrollFollow && window.__svdScrollFollow()");
        }
        catch { /* ignore */ }
        finally { _tickBusy = false; }
    }

    private void UpdateStatus()
    {
        if (_found.Count > 0)
        {
            SetStatus(_reading
                ? $"正在同步... 已读取 {_found.Count} 位博主（{Diagnostics}）"
                : $"已读取 {_found.Count} 位博主。点「开始同步」继续加载。");
            return;
        }
        if (!LoginStateStore.IsLoggedIn("douyin"))
            SetStatus("尚未检测到抖音登录 Cookie：请点左下「登录 / 重新登录抖音」，登录后会自动重新同步。");
        else if (_apiResponses == 0 && _webMessages == 0)
            SetStatus("页面还在加载。若一直为空，请在页面里手动点开「关注」标签，或点左下登录按钮。");
        else
            SetStatus($"暂未解析出博主（{Diagnostics}）；请确认已在页面内登录并打开关注列表。");
    }

    private void Finish_Click()
    {
        // 接口一次都没抓到时，DOM 兜底可能只有零星几个链接；
        // 直接保存会把已有 100+ 博主误标「已取关」，必须阻止。
        if (_apiResponses == 0)
        {
            MessageBox.Show(this,
                "尚未捕获到关注列表接口响应，当前结果不完整。\n\n" + Diagnostics +
                "\n\n为避免把已有博主误标为「已取关」，本次不保存。\n" +
                "请等待页面加载、点左下「登录 / 重新登录抖音」后重试。",
                "结果不完整，已阻止保存", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (_found.Count == 0)
        {
            var answer = MessageBox.Show(this,
                "本次没有读取到任何博主。\n\n" + Diagnostics +
                "\n\n保存空列表会把现有博主标记为「已取关」，确定继续吗？\n" +
                "选「否」可以留在本窗口继续等待加载。",
                "确认保存空列表", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (answer != DialogResult.Yes) return;
        }
        StopReading("");
        DialogResult = DialogResult.OK;
    }

    /// <summary>窗口内直接登录：复用全局会话，登录后自动重新加载关注页。</summary>
    private void OpenLogin()
    {
        StopReading("准备重新登录。");
        using (var login = new UiLoginForm())
        {
            for (var i = 0; i < login.PlatformCount; i++)
                if (string.Equals(login.GetPlatformKey(i), "douyin", StringComparison.OrdinalIgnoreCase))
                { login.SelectPlatform(i); break; }
            login.ShowDialog(this);
        }
        BrowserSession.RebuildAllCookies();
        Line("LOGIN dialog closed loggedIn=" + LoginStateStore.IsLoggedIn("douyin") +
            " globalCookies=" + BrowserSession.GlobalCookieCount());
        _apiResponses = 0; _webMessages = 0; _domHits = 0;
        _lastStatus = 0; _lastApiMessage = "";
        AutoStart = true;
        if (_initialized)
        {
            _browser.CoreWebView2.Reload();
            SetStatus(LoginStateStore.IsLoggedIn("douyin")
                ? "登录态已全局生效，正在重新加载关注页..."
                : "仍未检测到登录态，可在页面内扫码登录后再点「开始同步」。");
        }
    }

    private void SetStatus(string text)
    {
        if (InvokeRequired) { BeginInvoke(new Action(() => SetStatus(text))); return; }
        _status.Text = text;
    }

    private void Line(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
            File.AppendAllText(LogPath, line + Environment.NewLine);
        }
        catch { /* ignore */ }
        try { LogLine?.Invoke(line); } catch { /* 日志窗口已关闭时忽略 */ }
    }
}
