using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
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
/// 读取抖音作者主页的作品列表（WinForm）。
/// 让内置浏览器加载真实主页，由页面自身脚本发起请求，读取返回的 aweme_list，
/// 同时把浏览器 Cookie 导出成 Netscape cookies.txt。
/// </summary>
public sealed class UiDouyinProfileForm : Form
{
    private const string HookScript = @"
(function () {
  if (window.__svdHooked) { return; }
  window.__svdHooked = true;
  var paths = [
    '/aweme/v1/web/aweme/post',
    '/aweme/v1/web/aweme/favorite',
    '/aweme/v1/web/collects/list',
    '/aweme/v1/web/collects/video/list',
    '/aweme/v1/web/aweme/listcollection',
    '/aweme/v1/web/mix/listcollection',
    '/aweme/v1/web/mix/aweme',
    '/aweme/v1/web/series/list',
    '/aweme/v1/web/aweme/detail/',
    '/aweme/v1/web/mix/detail/',
    '/aweme/v1/web/mix/list/',
    '/aweme/v1/web/music/detail/',
    '/aweme/v1/web/music/aweme/',
    '/aweme/v1/web/music/list/'
  ];
  function match(u) {
    if (typeof u !== 'string') { return false; }
    for (var i = 0; i < paths.length; i++) { if (u.indexOf(paths[i]) >= 0) { return true; } }
    return false;
  }
  // v1.2.7：必须把请求 URL 一起回传，否则合集/详情接口会被误判成作品列表，
  // 其 has_more=0 会在作品接口返回前把读取提前掐断（追更读到 0 条的根因）。
  function send(t, u) { try { window.chrome.webview.postMessage({ type: 'aweme', body: t, url: String(u || '') }); } catch (e) { } }
  var origFetch = window.fetch;
  if (origFetch) {
    window.fetch = function () {
      var p = origFetch.apply(this, arguments);
      try {
        var a = arguments[0];
        var url = String((a && a.url) ? a.url : a);
        if (match(url)) {
          p.then(function (r) { return r.clone().text(); })
           .then(function (text) { send(text, url); })
           .catch(function () { });
        }
      } catch (e) { }
      return p;
    };
  }
  var origOpen = XMLHttpRequest.prototype.open;
  XMLHttpRequest.prototype.open = function (method, url) {
    this.__svdUrl = String(url || '');
    return origOpen.apply(this, arguments);
  };
  var origSend = XMLHttpRequest.prototype.send;
  XMLHttpRequest.prototype.send = function () {
    if (match(String(this.__svdUrl || ''))) {
      var self = this;
      this.addEventListener('load', function () {
        try { send(self.responseText, self.__svdUrl); } catch (e) { }
      });
    }
    return origSend.apply(this, arguments);
  };
})();";

    /// <summary>主页加载后主动切到“作品”标签，触发 aweme/post 列表请求。</summary>
    private const string ActivatePostTabScript = @"
(function () {
  try {
    var sels = ['[data-e2e=""user-tab""]', '[data-e2e=""user-tab-post""]', '[role=""tab""]', '.tab-item'];
    for (var i = 0; i < sels.length; i++) {
      var els = document.querySelectorAll(sels[i]);
      for (var j = 0; j < els.length; j++) {
        var t = (els[j].innerText || els[j].textContent || '').trim();
        if (t === '作品' || t.indexOf('作品') >= 0 || t === 'Posts') {
          els[j].click();
          return 'clicked:' + sels[i];
        }
      }
    }
  } catch (e) { }
  return 'no-tab';
})();";

    private const string ScrollScript = @"
(function () {
  try {
    // 作品列表有时要点「加载更多 / 查看更多」才继续翻页
    var btns = document.querySelectorAll('button,div,span,a');
    for (var b = 0; b < btns.length && b < 400; b++) {
      var txt = (btns[b].innerText || btns[b].textContent || '').trim();
      if (txt === '加载更多' || txt === '查看更多' || txt === '更多作品' || txt === 'Load more') {
        if (btns[b].click) { btns[b].click(); break; }
      }
    }
    var list = document.querySelector('[data-e2e=""scroll-list""]');
    if (list) { try { list.scrollTop = list.scrollHeight; } catch (e) { } }
    var se = document.scrollingElement || document.documentElement;
    var h = Math.max(se ? se.scrollHeight : 0, document.body ? document.body.scrollHeight : 0);
    window.scrollTo(0, h);
    if (se) { se.scrollTop = h; }
    var all = document.querySelectorAll('div');
    var best = null, bestDelta = 0;
    for (var i = 0; i < all.length; i++) {
      var el = all[i];
      var d = el.scrollHeight - el.clientHeight;
      if (d > bestDelta && el.clientHeight > 200) { best = el; bestDelta = d; }
    }
    if (best) { best.scrollTop = best.scrollHeight; }
  } catch (e) { }
})();";

    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ShortVideoDownloader", "douyin-profile.log");

    private readonly string _profileUrl;
    private readonly int _maxItems;
    private readonly DateTime? _from;
    private readonly DateTime? _to;
    private readonly string _keyword;

    private readonly List<PlaylistEntry> _items = new();
    private readonly HashSet<string> _seenIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly DouyinParseStats _stats = new();

    private readonly WebView2 _browser;
    private readonly Timer _scrollTimer;
    private readonly Label _status;
    private readonly FlatButton _startButton, _stopButton, _finishButton, _cancelButton;

    private bool _initialized;
    private bool _reading;
    private bool _tickBusy;
    private int _idleRounds;
    private int _lastCount;
    private readonly TaskCompletionSource<bool> _navReady =
        new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>页面加载完成后自动开始滚动读取（用于自检）。</summary>
    public bool AutoStart { get; set; }

    public UiDouyinProfileForm(string profileUrl, int maxItems, DateTime? from, DateTime? to, string keyword)
    {
        _profileUrl = profileUrl;
        _maxItems = maxItems;
        _from = from;
        _to = to;
        _keyword = keyword ?? "";

        Text = "抖音主页 - 读取作品列表";
        ClientSize = new Size(1080, 760);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg;
        Font = Theme.FontUi;
        Icon = AppIcons.MakeIcon();

        _browser = new WebView2 { Dock = DockStyle.Fill };
        _status = new Label
        {
            Dock = DockStyle.Top, Height = 40, Padding = new Padding(12, 12, 0, 0),
            Text = "正在初始化内置浏览器...", ForeColor = Theme.Text, BackColor = Theme.Surface
        };
        _startButton = FlatButton.Primary("开始读取", "play");
        _stopButton = FlatButton.Secondary("停止", "stop");
        _finishButton = FlatButton.Primary("完成，加入队列", "check");
        _cancelButton = FlatButton.Secondary("取消", "cancel");
        _stopButton.Enabled = false;

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Theme.Surface, Padding = new Padding(10) };
        _cancelButton.Dock = DockStyle.Right;
        _finishButton.Dock = DockStyle.Right;
        _stopButton.Dock = DockStyle.Right;
        _startButton.Dock = DockStyle.Right;
        bottom.Controls.Add(_cancelButton);
        bottom.Controls.Add(_finishButton);
        bottom.Controls.Add(_stopButton);
        bottom.Controls.Add(_startButton);

        Controls.Add(_browser);
        Controls.Add(_status);
        Controls.Add(bottom);

        _scrollTimer = new Timer { Interval = 2000 };
        _scrollTimer.Tick += OnScrollTick;

        _startButton.Click += (_, _) => StartReading();
        _stopButton.Click += (_, _) => StopReading("已手动停止。");
        _finishButton.Click += Finish_Click;
        _cancelButton.Click += (_, _) => DialogResult = DialogResult.Cancel;
        FormClosing += Form_Closing;
        Shown += async (_, _) => await InitializeAsync();
    }

    public List<PlaylistEntry> Items => _items;
    public string CookieFile { get; private set; } = "";
    public int ImagePostCount => _stats.ImagePosts;
    public int FilteredCount => _stats.FilteredOut;
    public string LastJson { get; private set; } = "";

    public event EventHandler ReadingStopped;

    /// <summary>后台模式：不显示浏览器窗口，抓取日志通过 LogLine 推送。</summary>
    public bool Headless { get; set; }

    public event Action<string> LogLine;

    /// <summary>后台读取完成（到底 / 达到上限 / 手动停止）。</summary>
    public event EventHandler Completed;

    /// <summary>供后台模式调用：初始化并开始读取。</summary>
    public async Task StartAsync()
    {
        if (!_initialized) await InitializeAsync();
        if (!_initialized) return;

        // 后台追更不能抢跑：必须等主页真的加载完，并主动切到“作品”标签，
        // 否则页面还在渲染框架就滚动，作品接口尚未发出，读取会空转后被误判到底。
        if (Headless)
        {
            await Task.WhenAny(_navReady.Task, Task.Delay(15000));
            await ActivatePostTabAsync();
            await Task.Delay(800);
        }
        StartReading();
    }

    private async Task ActivatePostTabAsync()
    {
        try
        {
            var result = await _browser.CoreWebView2.ExecuteScriptAsync(ActivatePostTabScript);
            Line("TAB " + result);
        }
        catch (Exception ex) { Line("TAB fail " + ex.Message); }
    }

    /// <summary>后台读取完成/停止时导出 Cookie，不重复触发 Completed。</summary>
    public async Task FinishHeadlessAsync()
    {
        if (!_initialized) return;
        try
        {
            CookieFile = await ExportCookiesAsync();
            Line("COOKIE ok " + CookieFile);
        }
        catch (Exception ex) { Line("COOKIE fail " + ex.Message); }
    }

    /// <summary>日志窗口「停止读取」按钮调用。</summary>
    public void RequestStop() => StopReading("用户手动停止。");

    private async Task InitializeAsync()
    {
        if (_initialized) return;
        try
        {
            try { File.WriteAllText(LogPath, ""); } catch { /* ignore */ }
            Line("INIT start url=" + _profileUrl);

            // v1.1.0：接入全局会话，登录窗口取到的 Cookie 直接可用，无需在此重复登录。
            var core = await BrowserSession.AttachAsync(_browser);
            core.WebResourceResponseReceived += OnResponseReceived;
            core.WebMessageReceived += OnWebMessageReceived;
            core.NavigationCompleted += OnNavigationCompleted;
            core.NewWindowRequested += (_, args) => args.Handled = true;

            // 首次在隐藏窗体里初始化 WebView2 时，脚本注入偶发长时间无响应。
            // 超时后不阻塞：WebResourceResponseReceived 本身也会捕获作品接口响应。
            try
            {
                var hook = core.AddScriptToExecuteOnDocumentCreatedAsync(HookScript);
                if (await Task.WhenAny(hook, Task.Delay(10000)) == hook)
                    await hook;
                else
                    Line("HOOK timeout; fallback to response capture");
            }
            catch (Exception ex) { Line("HOOK fail " + ex.Message); }

            _initialized = true;
            _browser.Source = new Uri(_profileUrl);
            SetStatus("正在加载主页...");
            Line("INIT ok");
        }
        catch (Exception ex)
        {
            Line("INIT fail " + ex);
            SetStatus("内置浏览器初始化失败：" + ex.Message);
            if (!Headless)
                MessageBox.Show(this,
                    "内置浏览器初始化失败：\n" + ex.Message +
                    "\n\n请确认系统已安装 Microsoft Edge WebView2 Runtime（Win10/11 通常自带）。",
                    "抖音主页");
        }
    }

    private void OnNavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        var url = _browser.Source?.ToString() ?? "";
        Line($"NAV success={e.IsSuccess} status={e.WebErrorStatus} url={url}");
        _navReady.TrySetResult(true);
        if (!e.IsSuccess)
        {
            SetStatus("页面加载失败：" + e.WebErrorStatus);
            return;
        }
        if (url.IndexOf("/user/", StringComparison.OrdinalIgnoreCase) < 0)
            SetStatus("当前页面不是作者主页。请确认链接形如 https://www.douyin.com/user/MS4wLjAB...");
        else
            SetStatus("页面已加载。需要登录时先登录，然后点“开始读取”。");

        if (AutoStart && !_reading && !Headless)
            StartReading();
    }

    private void OnWebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            var message = JObject.Parse(e.WebMessageAsJson);
            var body = message["body"];
            if (body == null || body.Type != JTokenType.String) return;
            var json = body.Value<string>() ?? "";
            var url = message["url"]?.Value<string>() ?? "";
            Line($"MSG aweme url={url} body={json.Length}");
            // 只认作品列表接口。合集/喜欢/详情等接口的 has_more 与作品列表无关，
            // 误解析会在作品接口返回前触发 StopReading，导致追更读到 0 条。
            if (url.IndexOf(DouyinAwemeParser.PostApiPath, StringComparison.OrdinalIgnoreCase) < 0)
            {
                // 兼容旧 Hook 未回传 URL：只有确实含 aweme_list 的响应才按作品列表处理。
                if (!string.IsNullOrEmpty(url) ||
                    json.IndexOf("\"aweme_list\"", StringComparison.Ordinal) < 0) return;
            }
            ParseAwemeList(json);
        }
        catch (Exception ex) { Line("MSG fail " + ex.Message); }
    }

    private async void OnResponseReceived(object sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
    {
        try
        {
            var uri = e.Request.Uri;
            if (uri.IndexOf("/aweme/", StringComparison.OrdinalIgnoreCase) >= 0)
                Line($"RESP {e.Response.StatusCode} {uri}");
            if (uri.IndexOf(DouyinAwemeParser.PostApiPath, StringComparison.OrdinalIgnoreCase) < 0) return;
            if (e.Response.StatusCode != 200) return;

            using (var content = await e.Response.GetContentAsync())
            {
                if (content == null) return;
                using (var reader = new StreamReader(content, Encoding.UTF8))
                {
                    var json = await reader.ReadToEndAsync();
                    ParseAwemeList(json);
                }
            }
        }
        catch { /* ignore */ }
    }

    private void ParseAwemeList(string json)
    {
        try
        {
            if (json.Length > LastJson.Length) LastJson = json;
            var before = _items.Count;
            DouyinAwemeParser.Parse(json, _seenIds, _items, _keyword, _from, _to, _maxItems, _stats);
            Line($"PARSE items={_items.Count} (+{_items.Count - before}) status={_stats.StatusCode} " +
                $"images={_stats.ImagePosts} filtered={_stats.FilteredOut} hasMore={_stats.HasMore}");

            if (_stats.StatusCode != 0)
            {
                SetStatus($"接口返回异常（status_code={_stats.StatusCode}），可能需要登录或稍后重试。");
                return;
            }
            if (!_stats.HasMore)
                StopReading("接口返回没有更多作品。");
            else if (_maxItems > 0 && _items.Count >= _maxItems)
                StopReading("已达到设定的最多条数。");
            else
                UpdateStatus();
        }
        catch (Exception ex) { Line("PARSE fail " + ex); }
    }

    private void UpdateStatus()
    {
        var extra = "";
        if (_stats.ImagePosts > 0) extra += $"，跳过图文 {_stats.ImagePosts} 条";
        if (_stats.FilteredOut > 0) extra += $"，筛选掉 {_stats.FilteredOut} 条";
        SetStatus(_reading
            ? $"正在读取... 已获取 {_items.Count} 条视频{extra}"
            : $"已读取 {_items.Count} 条视频{extra}。点“开始读取”继续加载。");
    }

    private void StartReading()
    {
        if (!_initialized || _reading) return;
        _reading = true;
        _idleRounds = 0;
        _lastCount = _items.Count;
        _startButton.Enabled = false;
        _stopButton.Enabled = true;
        SetStatus("开始读取，正在滚动加载...");
        Line("READ start");
        _scrollTimer.Start();
    }

    private void StopReading(string reason)
    {
        if (!_reading) return;
        _reading = false;
        _scrollTimer.Stop();
        _startButton.Enabled = true;
        _stopButton.Enabled = false;

        var extra = "";
        if (_stats.ImagePosts > 0) extra += $"，跳过图文 {_stats.ImagePosts} 条";
        if (_stats.FilteredOut > 0) extra += $"，筛选掉 {_stats.FilteredOut} 条";
        SetStatus($"读取结束：{_items.Count} 条视频{extra}。{reason}");
        Line($"READ stop items={_items.Count} reason={reason}");
        ReadingStopped?.Invoke(this, EventArgs.Empty);
        Completed?.Invoke(this, EventArgs.Empty);
    }

    private void OnScrollTick(object sender, EventArgs e)
    {
        if (!_reading || _tickBusy) return;
        _tickBusy = true;
        try
        {
            if (_items.Count == _lastCount) _idleRounds++;
            else { _idleRounds = 0; _lastCount = _items.Count; }

            if (_idleRounds >= 12)
            {
                StopReading("连续多次滚动没有新作品，可能已到底，或需要在页面里登录。");
                _ = RefreshLoginHintAsync();
                return;
            }
            _ = _browser.CoreWebView2.ExecuteScriptAsync(ScrollScript);
        }
        catch { /* ignore */ }
        finally { _tickBusy = false; }
    }

    private async Task RefreshLoginHintAsync()
    {
        try
        {
            var result = await _browser.CoreWebView2.ExecuteScriptAsync(
                "document.body && document.body.innerText ? (document.body.innerText.indexOf('登录后查看更多') >= 0) : false");
            if (result == "true")
            {
                SetStatus($"已读取 {_items.Count} 条。页面提示“登录后查看更多”，请登录后重新点“开始读取”。");
                Line("LOGIN required hint shown");
            }
        }
        catch { /* ignore */ }
    }

    private async void Finish_Click(object sender, EventArgs e)
    {
        if (!_initialized) { DialogResult = DialogResult.Cancel; return; }
        if (_items.Count == 0)
        {
            var result = MessageBox.Show(this, "还没有读取到视频，仍然返回吗？",
                "提示", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (result != DialogResult.Yes) return;
        }
        try
        {
            CookieFile = await ExportCookiesAsync();
            Line("COOKIE ok " + CookieFile);
        }
        catch (Exception ex)
        {
            Line("COOKIE fail " + ex);
            MessageBox.Show(this, "导出 Cookie 失败：" + ex.Message + "\n\n仍可加入队列，但抖音下载可能失败。", "提示");
        }
        DialogResult = DialogResult.OK;
    }

    public async Task<string> ExportCookiesAsync()
    {
        // v1.1.0：统一走全局 Cookie 中心，路径与其它窗口一致（cookies/douyin-cookies.txt）。
        return await BrowserSession.ExportPlatformAsync(
            _browser.CoreWebView2, "douyin", new[] { ".douyin.com", ".iesdouyin.com" });
    }

    private void Form_Closing(object sender, FormClosingEventArgs e)
    {
        _scrollTimer.Stop();
        try
        {
            if (_browser.CoreWebView2 != null)
            {
                _browser.CoreWebView2.WebResourceResponseReceived -= OnResponseReceived;
                _browser.CoreWebView2.WebMessageReceived -= OnWebMessageReceived;
                _browser.CoreWebView2.NavigationCompleted -= OnNavigationCompleted;
            }
            _browser.Dispose();
        }
        catch { /* ignore */ }
    }

    private void SetStatus(string text)
    {
        if (InvokeRequired) { BeginInvoke(new Action(() => _status.Text = text)); return; }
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
        try { LogLine?.Invoke(line); } catch { /* ignore */ }
    }
}
