using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using VideoDownloader.Models;
using VideoDownloader.Services;

namespace VideoDownloader;

/// <summary>
/// 解析抖音单条 / 批量作品链接。
///
/// 抖音详情接口需要平台签名参数，这里同样不逆向：让内置浏览器打开视频页，
/// 读取页面自己发出的 /aweme/v1/web/aweme/detail/ 响应，从中取出无水印播放地址。
/// </summary>
public partial class DouyinResolveWindow : Window
{
    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ShortVideoDownloader", "douyin-resolve.log");

    private readonly List<string> _urls;
    private readonly Dictionary<string, DouyinVideo> _results =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _failed = new();

    private TaskCompletionSource<DouyinVideo?>? _pending;
    private string _currentId = "";
    private bool _initialized;
    private bool _running;

    public DouyinResolveWindow(IEnumerable<string> urls)
    {
        InitializeComponent();

        _urls = urls
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>键是原始链接，值是解析结果。</summary>
    public IReadOnlyDictionary<string, DouyinVideo> Results => _results;

    public IReadOnlyList<string> Failed => _failed;

    /// <summary>自检用：全部解析完就关闭，失败也不等待人工登录。</summary>
    public bool AutoClose { get; init; }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        await InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        try
        {
            try { File.WriteAllText(LogPath, ""); } catch { /* ignore */ }
            Log($"INIT links={_urls.Count}");

            var userData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ShortVideoDownloader", "webview2");
            Directory.CreateDirectory(userData);

            var environment = await CoreWebView2Environment.CreateAsync(null, userData);
            await Browser.EnsureCoreWebView2Async(environment);

            var core = Browser.CoreWebView2;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.WebResourceResponseReceived += OnResponseReceived;
            core.NewWindowRequested += (_, args) => args.Handled = true;

            _initialized = true;
            Log("INIT ok");

            if (_urls.Count == 0)
            {
                DialogResult = true;
                return;
            }

            await ResolveAllAsync();
        }
        catch (Exception ex)
        {
            Log("INIT fail " + ex);
            StatusText.Text = "内置浏览器初始化失败：" + ex.Message;
            MessageBox.Show(
                "内置浏览器初始化失败：\n" + ex.Message +
                "\n\n请确认系统已安装 Microsoft Edge WebView2 Runtime（Win10/11 通常自带）。",
                "解析抖音视频");
        }
    }

    private async Task ResolveAllAsync()
    {
        if (!_initialized || _running)
            return;

        _running = true;
        RetryButton.IsEnabled = false;
        CloseButton.IsEnabled = false;
        _failed.Clear();

        var targets = _urls.Where(u => !_results.ContainsKey(u)).ToList();

        for (var i = 0; i < targets.Count; i++)
        {
            var url = targets[i];
            StatusText.Text = $"正在解析 {i + 1}/{targets.Count}：{url}";

            var video = await ResolveOneAsync(url, TimeSpan.FromSeconds(20));
            if (video == null)
            {
                _failed.Add(url);
                Log("FAIL " + url);
            }
            else
            {
                _results[url] = video;
                Log($"OK {video.Id} variants={video.Variants.Count} {video.Title}");
            }
        }

        _running = false;
        CloseButton.IsEnabled = true;

        if (_failed.Count == 0)
        {
            StatusText.Text = $"解析完成，共 {_results.Count} 条。";
            DialogResult = true;
            return;
        }

        RetryButton.IsEnabled = true;
        StatusText.Text =
            $"解析完成：成功 {_results.Count} 条，失败 {_failed.Count} 条。" +
            "失败的可能是需要登录，请在这个窗口登录后点“重试失败”。";

        if (AutoClose)
            DialogResult = false;
    }

    private async Task<DouyinVideo?> ResolveOneAsync(string url, TimeSpan timeout)
    {
        var tcs = new TaskCompletionSource<DouyinVideo?>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        _currentId = DouyinAwemeParser.ExtractVideoId(url);
        _pending = tcs;

        try
        {
            Browser.Source = new Uri(url);
        }
        catch
        {
            _pending = null;
            return null;
        }

        var completed = await Task.WhenAny(tcs.Task, Task.Delay(timeout));
        _pending = null;

        return completed == tcs.Task ? tcs.Task.Result : null;
    }

    private void OnResponseReceived(
        object? sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
    {
        if (_pending == null)
            return;

        var uri = e.Request.Uri;
        if (uri.IndexOf(DouyinAwemeParser.DetailApiPath, StringComparison.OrdinalIgnoreCase) < 0)
            return;

        if (e.Response.StatusCode != 200)
            return;

        _ = ParseDetailAsync(e);
    }

    private async Task ParseDetailAsync(CoreWebView2WebResourceResponseReceivedEventArgs e)
    {
        try
        {
            using var content = await e.Response.GetContentAsync();
            if (content == null)
                return;

            using var reader = new StreamReader(content, Encoding.UTF8);
            var json = await reader.ReadToEndAsync();

            var video = DouyinAwemeParser.ParseDetail(json);
            if (video == null)
            {
                Log("DETAIL parse null len=" + json.Length);
                return;
            }

            if (!string.IsNullOrEmpty(_currentId) &&
                !string.Equals(video.Id, _currentId, StringComparison.Ordinal))
            {
                Log($"DETAIL id mismatch {video.Id} != {_currentId}");
                return;
            }

            _pending?.TrySetResult(video);
        }
        catch (Exception ex)
        {
            Log("DETAIL fail " + ex.Message);
        }
    }

    private async void Retry_Click(object sender, RoutedEventArgs e)
    {
        await ResolveAllAsync();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = _results.Count > 0;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _pending?.TrySetResult(null);

        try
        {
            if (Browser.CoreWebView2 != null)
                Browser.CoreWebView2.WebResourceResponseReceived -= OnResponseReceived;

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
