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
using VideoDownloader.Models;
using VideoDownloader.Services;
using VideoDownloader.UI;

namespace VideoDownloader;

/// <summary>
/// 解析抖音单条 / 批量作品链接（WinForm）。
/// 让内置浏览器打开视频页，读取页面自己发出的 detail 接口响应，取出无水印播放地址。
/// </summary>
public sealed class UiDouyinResolveForm : Form
{
    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ShortVideoDownloader", "douyin-resolve.log");

    private readonly List<string> _urls;
    private readonly Dictionary<string, DouyinVideo> _results =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _failed = new();

    private readonly WebView2 _browser;
    private readonly Label _status;
    private readonly FlatButton _retryButton, _closeButton, _cancelButton;

    private TaskCompletionSource<DouyinVideo> _pending;
    private string _currentId = "";
    private bool _initialized;
    private bool _running;

    /// <summary>自检用：全部解析完就关闭，失败也不等待人工登录。</summary>
    public bool AutoClose { get; set; }

    public UiDouyinResolveForm(IEnumerable<string> urls)
    {
        _urls = urls.Where(u => !string.IsNullOrWhiteSpace(u))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        Text = "解析抖音视频";
        ClientSize = new Size(960, 700);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg;
        Font = Theme.FontUi;
        Icon = AppIcons.MakeIcon();

        _browser = new WebView2 { Dock = DockStyle.Fill };
        _status = new Label
        {
            Dock = DockStyle.Top, Height = 36, Padding = new Padding(12, 10, 0, 0),
            Text = "正在初始化内置浏览器...", ForeColor = Theme.Text, BackColor = Theme.Surface
        };
        _retryButton = FlatButton.Secondary("重试失败", "refresh");
        _closeButton = FlatButton.Primary("完成", "check");
        _cancelButton = FlatButton.Secondary("取消", "cancel");

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Theme.Surface, Padding = new Padding(10) };
        _cancelButton.Dock = DockStyle.Right;
        _closeButton.Dock = DockStyle.Right;
        _retryButton.Dock = DockStyle.Right;
        bottom.Controls.Add(_cancelButton);
        bottom.Controls.Add(_closeButton);
        bottom.Controls.Add(_retryButton);

        Controls.Add(_browser);
        Controls.Add(_status);
        Controls.Add(bottom);

        _retryButton.Click += Retry_Click;
        _closeButton.Click += Close_Click;
        _cancelButton.Click += Cancel_Click;
        FormClosing += Form_Closing;
        Shown += async (_, _) => await InitializeAsync();
    }

    /// <summary>键是原始链接，值是解析结果。</summary>
    public IReadOnlyDictionary<string, DouyinVideo> Results => _results;
    public IReadOnlyList<string> Failed => _failed;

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
            await _browser.EnsureCoreWebView2Async(environment);

            var core = _browser.CoreWebView2;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.WebResourceResponseReceived += OnResponseReceived;
            core.NewWindowRequested += (_, args) => args.Handled = true;

            _initialized = true;
            Log("INIT ok");

            if (_urls.Count == 0)
            {
                DialogResult = DialogResult.OK;
                return;
            }

            await ResolveAllAsync();
        }
        catch (Exception ex)
        {
            Log("INIT fail " + ex);
            SetStatus("内置浏览器初始化失败：" + ex.Message);
            MessageBox.Show(this,
                "内置浏览器初始化失败：\n" + ex.Message +
                "\n\n请确认系统已安装 Microsoft Edge WebView2 Runtime（Win10/11 通常自带）。",
                "解析抖音视频");
        }
    }

    private async Task ResolveAllAsync()
    {
        if (!_initialized || _running) return;
        _running = true;
        _retryButton.Enabled = false;
        _closeButton.Enabled = false;
        _failed.Clear();

        var targets = _urls.Where(u => !_results.ContainsKey(u)).ToList();
        for (var i = 0; i < targets.Count; i++)
        {
            var url = targets[i];
            SetStatus($"正在解析 {i + 1}/{targets.Count}：{url}");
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
        _closeButton.Enabled = true;

        if (_failed.Count == 0)
        {
            SetStatus($"解析完成，共 {_results.Count} 条。");
            DialogResult = DialogResult.OK;
            return;
        }

        _retryButton.Enabled = true;
        SetStatus($"解析完成：成功 {_results.Count} 条，失败 {_failed.Count} 条。" +
                  "失败的可能是需要登录，请在这个窗口登录后点“重试失败”。");
        if (AutoClose)
            DialogResult = DialogResult.OK;
    }

    private async Task<DouyinVideo> ResolveOneAsync(string url, TimeSpan timeout)
    {
        var tcs = new TaskCompletionSource<DouyinVideo>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _currentId = DouyinAwemeParser.ExtractVideoId(url);
        _pending = tcs;

        try { _browser.Source = new Uri(url); }
        catch { _pending = null; return null; }

        var completed = await Task.WhenAny(tcs.Task, Task.Delay(timeout));
        _pending = null;
        return completed == tcs.Task ? tcs.Task.Result : null;
    }

    private void OnResponseReceived(object sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
    {
        if (_pending == null) return;
        var uri = e.Request.Uri;
        if (uri.IndexOf(DouyinAwemeParser.DetailApiPath, StringComparison.OrdinalIgnoreCase) < 0) return;
        if (e.Response.StatusCode != 200) return;
        _ = ParseDetailAsync(e);
    }

    private async Task ParseDetailAsync(CoreWebView2WebResourceResponseReceivedEventArgs e)
    {
        try
        {
            using (var content = await e.Response.GetContentAsync())
            {
                if (content == null) return;
                using (var reader = new StreamReader(content, Encoding.UTF8))
                {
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
            }
        }
        catch (Exception ex) { Log("DETAIL fail " + ex.Message); }
    }

    private async void Retry_Click(object sender, EventArgs e) => await ResolveAllAsync();

    private void Close_Click(object sender, EventArgs e)
        => DialogResult = _results.Count > 0 ? DialogResult.OK : DialogResult.Cancel;

    private void Cancel_Click(object sender, EventArgs e) => DialogResult = DialogResult.Cancel;

    private void Form_Closing(object sender, FormClosingEventArgs e)
    {
        _pending?.TrySetResult(null);
        try
        {
            if (_browser.CoreWebView2 != null)
                _browser.CoreWebView2.WebResourceResponseReceived -= OnResponseReceived;
            _browser.Dispose();
        }
        catch { /* ignore */ }
    }

    private void SetStatus(string text)
    {
        if (InvokeRequired) { BeginInvoke(new Action(() => _status.Text = text)); return; }
        _status.Text = text;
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
