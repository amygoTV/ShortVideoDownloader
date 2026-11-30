using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using VideoDownloader.Models;
using VideoDownloader.Services;

namespace VideoDownloader;

/// <summary>
/// 读取抖音作者主页的作品列表。
///
/// 抖音网页接口需要平台签名参数，这里不逆向签名：让内置浏览器加载真实主页，
/// 由页面自身的脚本发起请求，我们只读取返回的 aweme_list。
/// 同时把浏览器里的 Cookie 导出成 Netscape cookies.txt，供 yt-dlp 下载时使用。
/// </summary>
public partial class DouyinProfileWindow : Window
{
    /// <summary>在页面脚本执行前注入，捕获页面自己发出的作品列表请求。</summary>
    private const string HookScript = """
        (function () {
          if (window.__svdHooked) { return; }
          window.__svdHooked = true;

          var path = '/aweme/v1/web/aweme/post';
          function match(u) { return typeof u === 'string' && u.indexOf(path) >= 0; }
          function send(t) {
            try { window.chrome.webview.postMessage({ type: 'aweme', body: t }); } catch (e) { }
          }

          var origFetch = window.fetch;
          if (origFetch) {
            window.fetch = function () {
              var p = origFetch.apply(this, arguments);
              try {
                var a = arguments[0];
                var url = (a && a.url) ? a.url : a;
                if (match(String(url))) {
                  p.then(function (r) { return r.clone().text(); }).then(send).catch(function () { });
                }
              } catch (e) { }
              return p;
            };
          }

          var origOpen = XMLHttpRequest.prototype.open;
          XMLHttpRequest.prototype.open = function (method, url) {
            this.__svdUrl = url;
            return origOpen.apply(this, arguments);
          };

          var origSend = XMLHttpRequest.prototype.send;
          XMLHttpRequest.prototype.send = function () {
            if (match(String(this.__svdUrl))) {
              this.addEventListener('load', function () {
                try { send(this.responseText); } catch (e) { }
              });
            }
            return origSend.apply(this, arguments);
          };
        })();
        """;

    private const string ScrollScript = """
        (function () {
          try {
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
        })();
        """;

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

    private DispatcherTimer? _scrollTimer;
    private bool _initialized;
    private bool _reading;
    private bool _tickBusy;
    private int _idleRounds;
    private int _lastCount;

    public DouyinProfileWindow(
        string profileUrl, int maxItems, DateTime? from, DateTime? to, string keyword)
    {
        InitializeComponent();

        _profileUrl = profileUrl;
        _maxItems = maxItems;
        _from = from;
        _to = to;
        _keyword = keyword ?? "";
    }

    public List<PlaylistEntry> Items => _items;
    public string CookieFile { get; private set; } = "";
    public int ImagePostCount => _stats.ImagePosts;
    public int FilteredCount => _stats.FilteredOut;
    public string LastJson { get; private set; } = "";

    /// <summary>页面加载完成后自动开始滚动读取（用于自检）。</summary>
    public bool AutoStart { get; init; }

    public event EventHandler? ReadingStopped;

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        await InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        try
        {
            try { File.WriteAllText(LogPath, ""); } catch { /* ignore */ }
            Log("INIT start url=" + _profileUrl);

            var userData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ShortVideoDownloader", "webview2");
            Directory.CreateDirectory(userData);

            var environment = await CoreWebView2Environment.CreateAsync(null, userData);
            await Browser.EnsureCoreWebView2Async(environment);

            var core = Browser.CoreWebView2;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsWebMessageEnabled = true;

            core.WebResourceResponseReceived += OnResponseReceived;
            core.WebMessageReceived += OnWebMessageReceived;
            core.NavigationCompleted += OnNavigationCompleted;
            core.NewWindowRequested += (_, args) => args.Handled = true;

            await core.AddScriptToExecuteOnDocumentCreatedAsync(HookScript);

            _scrollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _scrollTimer.Tick += OnScrollTick;

            _initialized = true;
            Browser.Source = new Uri(_profileUrl);
            StatusText.Text = "正在加载主页...";
            Log("INIT ok");
        }
        catch (Exception ex)
        {
            Log("INIT fail " + ex);
            StatusText.Text = "内置浏览器初始化失败：" + ex.Message;
            MessageBox.Show(
                "内置浏览器初始化失败：\n" + ex.Message +
                "\n\n请确认系统已安装 Microsoft Edge WebView2 Runtime（Win10/11 通常自带）。",
                "抖音主页");
        }
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        var url = Browser.Source?.ToString() ?? "";
        Log($"NAV success={e.IsSuccess} status={e.WebErrorStatus} url={url}");

        if (!e.IsSuccess)
        {
            StatusText.Text = "页面加载失败：" + e.WebErrorStatus;
            return;
        }

        if (url.IndexOf("/user/", StringComparison.OrdinalIgnoreCase) < 0)
            StatusText.Text = "当前页面不是作者主页。请确认链接形如 https://www.douyin.com/user/MS4wLjAB...";
        else
            StatusText.Text = "页面已加载。需要登录时先登录，然后点“开始读取”。";

        if (AutoStart && !_reading)
            StartReading();
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var message = JsonDocument.Parse(e.WebMessageAsJson);
            if (!message.RootElement.TryGetProperty("body", out var body) ||
                body.ValueKind != JsonValueKind.String)
                return;

            var json = body.GetString() ?? "";
            Log($"MSG aweme body={json.Length}");
            ParseAwemeList(json);
        }
        catch (Exception ex)
        {
            Log("MSG fail " + ex.Message);
        }
    }

    private async void OnResponseReceived(
        object? sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
    {
        try
        {
            var uri = e.Request.Uri;
            if (uri.IndexOf("/aweme/", StringComparison.OrdinalIgnoreCase) >= 0)
                Log($"RESP {e.Response.StatusCode} {uri}");

            if (uri.IndexOf(DouyinAwemeParser.PostApiPath, StringComparison.OrdinalIgnoreCase) < 0)
                return;

            if (e.Response.StatusCode != 200)
                return;

            using var content = await e.Response.GetContentAsync();
            if (content == null)
                return;

            using var reader = new StreamReader(content, Encoding.UTF8);
            var json = await reader.ReadToEndAsync();
            ParseAwemeList(json);
        }
        catch
        {
            // 响应体可能已释放，或返回的不是 JSON，忽略这一条
        }
    }

    private void ParseAwemeList(string json)
    {
        try
        {
            LastJson = json.Length > LastJson.Length ? json : LastJson;
            var before = _items.Count;
            DouyinAwemeParser.Parse(json, _seenIds, _items, _keyword, _from, _to, _maxItems, _stats);

            Log($"PARSE items={_items.Count} (+{_items.Count - before}) status={_stats.StatusCode} " +
                $"images={_stats.ImagePosts} filtered={_stats.FilteredOut} hasMore={_stats.HasMore}");

            if (_stats.StatusCode != 0)
            {
                StatusText.Text = $"接口返回异常（status_code={_stats.StatusCode}），可能需要登录或稍后重试。";
                return;
            }

            if (!_stats.HasMore)
                StopReading("接口返回没有更多作品。");
            else if (_maxItems > 0 && _items.Count >= _maxItems)
                StopReading("已达到设定的最多条数。");
            else
                UpdateStatus();
        }
        catch (Exception ex)
        {
            Log("PARSE fail " + ex);
        }
    }

    private void UpdateStatus()
    {
        var extra = "";
        if (_stats.ImagePosts > 0)
            extra += $"，跳过图文 {_stats.ImagePosts} 条";
        if (_stats.FilteredOut > 0)
            extra += $"，筛选掉 {_stats.FilteredOut} 条";

        StatusText.Text = _reading
            ? $"正在读取... 已获取 {_items.Count} 条视频{extra}"
            : $"已读取 {_items.Count} 条视频{extra}。点“开始读取”继续加载。";
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        StartReading();
    }

    private void StartReading()
    {
        if (!_initialized || _reading)
            return;

        _reading = true;
        _idleRounds = 0;
        _lastCount = _items.Count;

        StartButton.IsEnabled = false;
        StopButton.IsEnabled = true;
        StatusText.Text = "开始读取，正在滚动加载...";
        Log("READ start");
        _scrollTimer?.Start();
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        StopReading("已手动停止。");
    }

    private void OnScrollTick(object? sender, EventArgs e)
    {
        if (!_reading || _tickBusy)
            return;

        _tickBusy = true;
        try
        {
            if (_items.Count == _lastCount)
            {
                _idleRounds++;
            }
            else
            {
                _idleRounds = 0;
                _lastCount = _items.Count;
            }

            if (_idleRounds >= 6)
            {
                StopReading("连续多次滚动没有新作品，可能已到底，或需要在页面里登录。");
                _ = RefreshLoginHintAsync();
                return;
            }

            _ = Browser.CoreWebView2.ExecuteScriptAsync(ScrollScript);
        }
        catch
        {
            // 页面可能正在跳转
        }
        finally
        {
            _tickBusy = false;
        }
    }

    private void StopReading(string reason)
    {
        if (!_reading)
            return;

        _reading = false;
        _scrollTimer?.Stop();

        StartButton.IsEnabled = true;
        StopButton.IsEnabled = false;

        var extra = "";
        if (_stats.ImagePosts > 0)
            extra += $"，跳过图文 {_stats.ImagePosts} 条";
        if (_stats.FilteredOut > 0)
            extra += $"，筛选掉 {_stats.FilteredOut} 条";

        StatusText.Text = $"读取结束：{_items.Count} 条视频{extra}。{reason}";
        Log($"READ stop items={_items.Count} reason={reason}");

        ReadingStopped?.Invoke(this, EventArgs.Empty);
    }

    private async Task RefreshLoginHintAsync()
    {
        try
        {
            var result = await Browser.CoreWebView2.ExecuteScriptAsync(
                "document.body && document.body.innerText ? (document.body.innerText.indexOf('登录后查看更多') >= 0) : false");

            if (result == "true")
            {
                StatusText.Text =
                    $"已读取 {_items.Count} 条。页面提示“登录后查看更多”，请登录后重新点“开始读取”。";
                Log("LOGIN required hint shown");
            }
        }
        catch
        {
            // 页面可能已跳转
        }
    }

    private async void Finish_Click(object sender, RoutedEventArgs e)
    {
        if (!_initialized)
        {
            DialogResult = false;
            return;
        }

        if (_items.Count == 0)
        {
            var result = MessageBox.Show(
                "还没有读取到视频，仍然返回吗？",
                "提示", MessageBoxButton.YesNo, MessageBoxImage.Question);

            if (result != MessageBoxResult.Yes)
                return;
        }

        try
        {
            CookieFile = await ExportCookiesAsync();
            Log("COOKIE ok " + CookieFile);
        }
        catch (Exception ex)
        {
            Log("COOKIE fail " + ex);
            MessageBox.Show(
                "导出 Cookie 失败：" + ex.Message + "\n\n仍可加入队列，但抖音下载可能失败。",
                "提示");
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    public async Task<string> ExportCookiesAsync()
    {
        var cookies = await Browser.CoreWebView2.CookieManager.GetCookiesAsync(
            "https://www.douyin.com");

        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ShortVideoDownloader");
        Directory.CreateDirectory(dir);

        var path = Path.Combine(dir, "douyin-cookies.txt");

        var sb = new StringBuilder();
        sb.AppendLine("# Netscape HTTP Cookie File");
        sb.AppendLine("# Generated by ShortVideoDownloader");

        foreach (var cookie in cookies)
        {
            var domain = cookie.Domain;
            var includeSub = domain.StartsWith(".", StringComparison.Ordinal) ? "TRUE" : "FALSE";

            long expiry = 0;
            if (!cookie.IsSession && cookie.Expires.Year >= 1970)
                expiry = new DateTimeOffset(cookie.Expires.ToUniversalTime()).ToUnixTimeSeconds();

            var secure = cookie.IsSecure ? "TRUE" : "FALSE";

            sb.AppendLine(string.Join('\t',
                domain, includeSub, cookie.Path, secure, expiry.ToString(),
                cookie.Name, cookie.Value));
        }

        await File.WriteAllTextAsync(path, sb.ToString(), new UTF8Encoding(false));
        return path;
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _scrollTimer?.Stop();

        try
        {
            if (Browser.CoreWebView2 != null)
            {
                Browser.CoreWebView2.WebResourceResponseReceived -= OnResponseReceived;
                Browser.CoreWebView2.WebMessageReceived -= OnWebMessageReceived;
                Browser.CoreWebView2.NavigationCompleted -= OnNavigationCompleted;
            }

            Browser.Dispose();
        }
        catch
        {
            // 关闭阶段忽略
        }
    }

    private static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath,
                $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch
        {
            // 诊断日志失败不影响主流程
        }
    }
}
