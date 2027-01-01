using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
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
/// 抖音关注列表读取窗口（v1.5.1 修复版）。
///
/// 历史问题与根因（勿回退）：
///   1. 独立 webview2 用户数据目录拿不到登录 Cookie → 统一 BrowserSession 全局会话。
///   2. 抖音 2026 新版主页移除了 showTab=follow；入口是头部「关注 N」统计块
///      （data-e2e="user-info-follow"），且必须等数字渲染后再点，否则不弹列表。
///   3. 关注列表弹窗是懒加载列表：**一次 scrollTop=scrollHeight 跳到最底只会加载 1 页就卡住**
///      （2027-01 实测只拿到 offset=0/20 共 40 人）。真实鼠标滚轮 / 小步增量滚动才会继续
///      请求 offset=40/60/…，所以这里改为每 450ms 对弹窗列表容器小步向下滚动，
///      并根据「是否真的到容器底部」判断空闲，而不是盲目按轮次判定到底。
///   4. 同一个接口响应会同时被网络层（WebResourceResponseReceived）与页面 hook 捕获两次，
///      旧代码把接口响应次数重复计数；现在按 offset / 内容去重。
///   5. DOM 里的 /user/ 链接包含首页推荐等无关用户（旧日志里多出的 1 条就是），
///      只用于诊断统计，绝不并入结果；结果只来自接口。
///
/// 诊断日志：%LOCALAPPDATA%\ShortVideoDownloader\following-sync.log
/// </summary>
public sealed class UiFollowingSyncForm : Form
{
    private const string FollowUrl = "https://www.douyin.com/user/self";

    // 注入到每个文档：捕获接口响应 + 等关注数渲染后点开关注列表 + 小步滚动弹窗列表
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
  function send(type, body, url) {
    try {
      var msg = { type: type, body: String(body) };
      if (url) { msg.url = String(url); }
      window.chrome.webview.postMessage(msg);
    } catch (e) { }
  }
  var origFetch = window.fetch;
  if (origFetch) {
    window.fetch = function () {
      var p = origFetch.apply(this, arguments);
      try {
        var a = arguments[0];
        var url = (a && a.url) ? a.url : a;
        if (match(String(url))) {
          p.then(function (r) { return r.clone().text(); }).then(function (t) { send('following', t, String(url)); }).catch(function () { });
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
      this.addEventListener('load', function () { try { send('following', this.responseText, this.__svdUrl); } catch (e) { } });
    }
    return origSend.apply(this, arguments);
  };

  // 打开关注列表弹窗，且只点一次。
  // 必须等「关注 N」里的数字渲染出来再点 —— 骨架屏阶段该节点也有，但点了不弹列表。
  window.__svdTabClicked = false;
  window.__svdOpenFollowList = function () {
    if (window.__svdTabClicked) { return true; }
    try {
      var trigger = document.querySelector('[data-e2e=""user-info-follow""]');
      if (trigger) {
        var label = (trigger.innerText || '').trim().replace(/\s+/g, ' ');
        var r0 = trigger.getBoundingClientRect();
        if (r0.width > 0 && r0.height > 0 && /\d/.test(label)) {
          window.__svdTabClicked = true;
          trigger.click();
          send('diag', 'clicked-user-info-follow:' + label.slice(0, 40));
          var m = label.match(/(\d+)/);
          if (m) { send('total', m[1]); }
          return true;
        }
      }
      // 旧版页面兜底：role=tab 的「关注」标签
      var tabs = document.querySelectorAll('[role=tab]');
      for (var i = 0; i < tabs.length; i++) {
        var t = (tabs[i].innerText || '').trim();
        if (t !== '关注' && t !== '关注列表') { continue; }
        var r = tabs[i].getBoundingClientRect();
        if (r.width <= 0 || r.height <= 0) { continue; }
        window.__svdTabClicked = true;
        tabs[i].click();
        send('diag', 'clicked-follow-tab-once:' + t);
        return true;
      }
    } catch (e) { }
    return false;
  };
  window.__svdClickFollowTab = window.__svdOpenFollowList;

  // 诊断用 DOM 扫描：只计数，不参与保存（接口数据才是唯一可信来源）
  window.__svdScanDom = function () {
    try {
      var n = 0, seen = {};
      var as = document.querySelectorAll('a[href*=""/user/""]');
      for (var i = 0; i < as.length; i++) {
        var m = (as[i].getAttribute('href') || '').match(/\/user\/([A-Za-z0-9_\-]{8,})/);
        if (!m || m[1] === 'self' || seen[m[1]]) { continue; }
        seen[m[1]] = true; n++;
      }
      return n;
    } catch (e) { return 0; }
  };

  // 小步增量滚动关注列表弹窗里的列表容器。
  // 实测：直接 scrollTop = scrollHeight 只会触发第一页；必须按视口高度逐段向下滚，
  // 并在触底后轻微回退再滚到底，让底部懒加载哨兵再次触发。只滚该容器，不滚 window。
  window.__svdListEl = null;
  window.__svdLastScrollAtBottom = null;
  window.__svdScrollFollow = function () {
    try {
      var el = window.__svdListEl;
      if (!el || !el.isConnected) {
        var best = null, bestLinks = 0;
        var all = document.querySelectorAll('div,ul,section');
        for (var i = 0; i < all.length; i++) {
          var e = all[i];
          if (e.scrollHeight - e.clientHeight <= 20) { continue; }
          var ov = '';
          try { ov = getComputedStyle(e).overflowY; } catch (x) { }
          if (ov !== 'auto' && ov !== 'scroll') { continue; }
          var links = e.querySelectorAll('a[href*=""/user/""]').length;
          if (links > bestLinks) { bestLinks = links; best = e; }
        }
        if (!best || bestLinks < 2) { return; }
        el = window.__svdListEl = best;
      }
      var max = el.scrollHeight - el.clientHeight;
      if (max <= 0) { return; }
      var step = Math.max(480, Math.round(el.clientHeight * 1.1));
      var before = el.scrollTop;
      var next = before + step;
      var atBottom = before >= max - 2;
      if (atBottom) {
        // 触底：轻微回退再滚到底，制造新的滚动位置以重新触发懒加载
        el.scrollTop = Math.max(0, max - Math.max(80, Math.round(step * 0.3)));
        el.dispatchEvent(new Event('scroll', { bubbles: true }));
        next = max;
      }
      if (next > max) { next = max; }
      if (next !== el.scrollTop) {
        el.scrollTop = next;
        el.dispatchEvent(new Event('scroll', { bubbles: true }));
      }
      var nowBottom = el.scrollTop >= max - 2;
      // 在底部时每次都上报（重启同步时不依赖旧状态），离开底部只在切换时报一次
      if (nowBottom || nowBottom !== window.__svdLastScrollAtBottom) {
        window.__svdLastScrollAtBottom = nowBottom;
        send('scroll', nowBottom ? 'bottom' : 'moving');
      }
    } catch (e) { }
  };

  var tries = 0;
  var timer = setInterval(function () {
    tries++;
    if (!window.__svdTabClicked) { window.__svdOpenFollowList(); }
    if (window.__svdTabClicked || tries > 40) { clearInterval(timer); }
  }, 800);
  window.addEventListener('load', function () { window.__svdOpenFollowList(); });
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
    private readonly HashSet<string> _seenPayloads = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new object();

    private bool _initialized;
    private bool _reading;
    private bool _tickBusy;
    private int _idleRounds;
    private int _lastCount;
    private int _maxItems;
    private int _scrollTicks;
    private DateTime _startedUtc;

    // 诊断计数（写入日志并在状态栏提示，定位"到底是哪一步没拿到数据"）
    private int _apiResponses;
    private int _webMessages;
    private int _domHits;
    private int _lastStatus;
    private string _lastApiMessage = "";
    private bool _sawLastPage;
    private bool _listAtBottom;
    private int _expectedTotal;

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

    /// <summary>接口返回的博主列表（只来自接口，不含 DOM 兜底）。</summary>
    public List<FollowingEntry> Items
    {
        get { lock (_gate) return _found.Values.OrderBy(e => e.Nickname).ToList(); }
    }

    /// <summary>页面头部「关注 N」解析到的关注总数；0 表示未取到。</summary>
    public int ExpectedTotal => _expectedTotal;

    /// <summary>给管理器的诊断摘要。</summary>
    public string Diagnostics
        => $"接口响应 {_apiResponses} 次 / 页面消息 {_webMessages} 次 / DOM 链接 {_domHits} 次 / " +
           $"总数 {(_expectedTotal > 0 ? _expectedTotal.ToString() : "?")} / 末次 status_code={_lastStatus} {_lastApiMessage}".TrimEnd();

    /// <summary>关注列表接口成功解析的响应次数；为 0 时结果不完整，禁止覆盖已有列表。</summary>
    public int ApiResponses => _apiResponses;

    /// <summary>是否已确认读完整份关注列表（拿到接口最后一页，或数量达到页面显示的总数）。</summary>
    public bool IsComplete
        => _apiResponses > 0 && (_sawLastPage || (_expectedTotal > 0 && _found.Count >= _expectedTotal));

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

        // 450ms 小步滚动：既能让懒加载及时触发，又不会把弹窗滚崩
        _scrollTimer = new Timer { Interval = 450 };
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

    private void ResetReadState()
    {
        _idleRounds = 0;
        _lastCount = 0;
        _scrollTicks = 0;
        _apiResponses = 0;
        _webMessages = 0;
        _domHits = 0;
        _lastStatus = 0;
        _lastApiMessage = "";
        _sawLastPage = false;
        _listAtBottom = false;
        _expectedTotal = 0;
        _startedUtc = DateTime.UtcNow;
        lock (_gate) { _seenPayloads.Clear(); }
    }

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
        Line($"NAV success={e.IsSuccess} status={e.WebErrorStatus} url={_browser.CoreWebView2?.Source ?? _browser.Source?.ToString()}");
        if (!e.IsSuccess) { SetStatus("页面加载失败：" + e.WebErrorStatus); return; }
        if (!AutoStart || _reading || Headless) return;
        // 等页面渲染出「关注」标签后再开始，避免第一轮空跑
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
            if (type == "diag") { Line("DIAG " + body); return; }
            if (type == "total")
            {
                int total;
                if (int.TryParse(body.Trim(), out total) && total > 0)
                {
                    _expectedTotal = total;
                    Line("TOTAL expected=" + total);
                    UpdateStatus();
                }
                return;
            }
            if (type == "scroll")
            {
                _listAtBottom = string.Equals(body.Trim(), "bottom", StringComparison.OrdinalIgnoreCase);
                return;
            }
            if (type == "dom")
            {
                var entries = DouyinFollowingParser.ParseDomList(body);
                _domHits++;
                Line($"DOM links={entries.Count} rawLen={body.Length}");
                return; // 仅诊断：DOM 链接混有首页推荐等无关用户，绝不并入结果
            }
            if (type == "following")
            {
                var url = msg["url"]?.Value<string>() ?? "";
                HandlePayload(body, "hook", url);
            }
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
                    Line($"RESP 200 {uri}");
                    HandlePayload(json, "network", uri);
                }
            }
        }
        catch (Exception ex) { Line("RESP fail " + ex.Message); }
    }

    private static string PayloadKey(string url, string json)
    {
        if (!string.IsNullOrWhiteSpace(url))
        {
            var m = Regex.Match(url, @"[?&]offset=(\d+)", RegexOptions.IgnoreCase);
            if (m.Success) return "offset:" + m.Groups[1].Value;
            // 没有 offset 的其它关注/粉丝接口：用路径 + 长度去重
            var q = url.IndexOf('?');
            var path = q > 0 ? url.Substring(0, q) : url;
            return "path:" + path + ":" + (json?.Length ?? 0);
        }
        var s = json ?? "";
        return "body:" + s.Length + ":" + s.Substring(0, Math.Min(48, s.Length)) +
               ":" + s.Substring(Math.Max(0, s.Length - 24));
    }

    private void HandlePayload(string json, string source, string url)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        bool hasMore;
        int status;
        DouyinFollowingParser.ParseInfo info;
        var entries = DouyinFollowingParser.Parse(json, out hasMore, out status, out info);

        var key = PayloadKey(url, json);
        lock (_gate)
        {
            if (!_seenPayloads.Add(key))
            {
                Line($"API duplicate source={source} key={key} (hook/network 同一条响应只计一次)");
                return;
            }
        }

        _apiResponses++;
        _lastStatus = status;
        _lastApiMessage = info.ApiMessage;
        if (!hasMore) _sawLastPage = true;
        Line($"API source={source} key={key} len={json.Length} entries={entries.Count} hasMore={hasMore} {info}");
        if (entries.Count == 0 && info.RawCount == 0)
            Line("API head=" + json.Substring(0, Math.Min(240, json.Length)).Replace("\n", " "));

        var added = Merge(entries);
        if (added > 0) _idleRounds = 0; // 有新数据，重置空闲计数

        if (status != 0 && status != -1 && _found.Count == 0)
            SetStatus($"接口返回 status_code={status}，通常是未登录或需要滑块验证；请点左下登录按钮后重试。");
        else
            UpdateStatus();
    }

    private int Merge(IEnumerable<FollowingEntry> entries)
    {
        if (entries == null) return 0;
        var added = 0;
        lock (_gate)
        {
            foreach (var entry in entries)
            {
                if (string.IsNullOrWhiteSpace(entry.SecUid)) continue;
                entry.Platform = FollowingPlatform.Douyin;
                FollowingEntry existing;
                if (_found.TryGetValue(entry.SecUid, out existing))
                {
                    // 接口数据优先，但别用空字段覆盖已有好数据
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
        return added;
    }

    private void StartReading()
    {
        if (!_initialized || _reading) return;
        _reading = true;
        ResetReadState();
        _lastCount = _found.Count;
        _startButton.Enabled = false;
        _stopButton.Enabled = true;
        SetStatus("开始同步，正在自动打开关注列表并逐段滚动加载...");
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
        Line($"READ stop items={_found.Count} complete={IsComplete} {reason} {Diagnostics}");
        ReadingStopped?.Invoke(this, EventArgs.Empty);
        Completed?.Invoke(this, EventArgs.Empty);
    }

    private void OnScrollTick(object sender, EventArgs e)
    {
        if (!_reading || _tickBusy) return;
        _tickBusy = true;
        try
        {
            // 1) 新数据计数变化（接口每合并一页都会变）→ 重置空闲
            if (_found.Count != _lastCount)
            {
                _idleRounds = 0;
                _lastCount = _found.Count;
            }
            // 2) 只有「容器真的在底部」才算空闲；还在往下滚时不能提前判到底
            //    （否则页面高 16000px 时会被误判为"连续无新增"而停在 40 人）
            if (_listAtBottom) _idleRounds++;
            else _idleRounds = 0;

            // 3) 终止条件
            if (_expectedTotal > 0 && _found.Count >= _expectedTotal)
            {
                StopReading($"已读取全部 {_expectedTotal} 位关注。");
                return;
            }
            if (_sawLastPage && _apiResponses > 0 && _idleRounds >= 3)
            {
                StopReading("接口已返回最后一页。");
                return;
            }
            if (_found.Count >= _maxItems)
            {
                StopReading("已达到设定上限。");
                return;
            }
            if (_idleRounds >= 16)
            {
                StopReading(_found.Count == 0
                    ? "滚动到底仍无接口数据，请查看 following-sync.log 或点登录按钮。"
                    : "已滚动到列表底部且连续无新增，读取结束。");
                return;
            }
            if ((DateTime.UtcNow - _startedUtc).TotalSeconds > 300)
            {
                StopReading("读取超时（5 分钟）。");
                return;
            }

            _scrollTicks++;
            if (_scrollTicks % 12 == 0)
                Line($"SCROLL ticks={_scrollTicks} found={_found.Count} atBottom={_listAtBottom} " +
                     $"idle={_idleRounds} expected={_expectedTotal} api={_apiResponses}");
            try
            {
                _ = _browser.CoreWebView2?.ExecuteScriptAsync(
                    "window.__svdScrollFollow && window.__svdScrollFollow()");
            }
            catch { /* 页面尚未就绪 */ }
        }
        finally { _tickBusy = false; }
    }

    private void UpdateStatus()
    {
        if (InvokeRequired) { try { BeginInvoke(new Action(UpdateStatus)); } catch { } return; }
        if (_found.Count > 0)
        {
            var total = _expectedTotal > 0 ? $" / {_expectedTotal}" : "";
            SetStatus(_reading
                ? $"正在同步... 已读取 {_found.Count}{total} 位博主（{Diagnostics}）"
                : $"已读取 {_found.Count}{total} 位博主。点「开始同步」继续加载。");
            return;
        }
        if (!LoginStateStore.IsLoggedIn("douyin"))
            SetStatus("尚未检测到抖音登录 Cookie：请点左下「登录 / 重新登录抖音」，登录后会自动重新同步。");
        else if (_apiResponses == 0 && _webMessages == 0)
            SetStatus("页面还在加载。若一直为空，请在页面里手动点开「关注」列表，或点左下登录按钮。");
        else
            SetStatus($"暂未解析出博主（{Diagnostics}）；请确认已在页面内登录并打开关注列表。");
    }

    private void Finish_Click()
    {
        // 接口一次都没抓到时，结果必然不完整；直接保存会把已有 100+ 博主误标「已取关」，必须阻止。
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
        ResetReadState();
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
