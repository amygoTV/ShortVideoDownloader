using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using VideoDownloader.Services;
using VideoDownloader.UI;

namespace VideoDownloader;

/// <summary>
/// 内置浏览器弹窗（对齐 Douzy browser-popup）。
///
/// 用途：在应用内打开平台视频页，复用登录会话，用户可正常播放/查看；
/// 页面内注入脚本自动识别当前视频链接（canonical / og:url / &lt;video src&gt;），
/// 点「加入下载队列」即可把捕获的链接交给主窗口处理。
///
/// 会话（v1.1.0）：接入 BrowserSession 全局唯一 user-data 目录，
/// 与登录窗口 / 主页读取 / 关注同步共享同一份 Cookie，一次登录处处可用。
/// </summary>
public sealed class UiBrowserPopupForm : Form
{
    // 捕获链接的脚本：从 canonical / og:url / video[src] 中提取候选 URL。
    private const string CaptureScript = @"(function(){
      var out=[];
      function push(u){ if(typeof u==='string' && /^https?:\/\//.test(u) && out.indexOf(u)<0) out.push(u); }
      try{
        var c=document.querySelector('link[rel=canonical]'); if(c) push(c.href);
        var og=document.querySelector('meta[property=""og:url""]'); if(og) push(og.content);
        var vs=document.querySelectorAll('video[src],video source[src]');
        for(var i=0;i<vs.length;i++){ push(vs[i].src||vs[i].getAttribute('src')); }
        push(location.href);
      }catch(e){}
      return JSON.stringify(out);
    })()";

    private readonly WebView2 _browser;
    private readonly TextBox _urlBox;
    private readonly FlatButton _goButton;
    private readonly FlatButton _addButton;
    private readonly Label _status;
    private readonly List<string> _candidates = new List<string>();
    private bool _ready;
    private string _initialUrl;

    /// <summary>用户点击「加入下载队列」时返回捕获的链接。</summary>
    public string CapturedUrl { get; private set; }

    public UiBrowserPopupForm(string url)
    {
        _initialUrl = url;
        Text = "内置浏览器 · 解析视频链接";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(1000, 720);
        MinimumSize = new Size(760, 520);
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;

        _urlBox = new TextBox
        {
            Text = url ?? "", Dock = DockStyle.Left, Width = 700,
            BackColor = Theme.SurfaceAlt, ForeColor = Theme.Text,
            BorderStyle = BorderStyle.FixedSingle, Font = Theme.FontUi
        };
        _goButton = FlatButton.Secondary("打开", "open");
        _goButton.Width = 88; _goButton.Dock = DockStyle.Right;
        _goButton.Click += (_, _) => Navigate(_urlBox.Text.Trim());

        var top = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = Theme.Elevated, Padding = new Padding(10, 5, 10, 5) };
        top.Controls.Add(_urlBox);
        top.Controls.Add(_goButton);

        _status = new Label
        {
            Text = "正在启动内置浏览器...", Dock = DockStyle.Bottom, Height = 30,
            ForeColor = Theme.TextMuted, Padding = new Padding(10, 7, 0, 0)
        };

        _browser = new WebView2 { Dock = DockStyle.Fill };
        _browser.NavigationCompleted += Browser_NavigationCompleted;

        _addButton = FlatButton.Primary("加入下载队列", "add");
        _addButton.Width = 140; _addButton.Dock = DockStyle.Bottom;
        _addButton.Height = 40;
        _addButton.Click += AddButton_Click;

        Controls.Add(_browser);
        Controls.Add(_addButton);
        Controls.Add(_status);
        Controls.Add(top);

        Shown += async (_, _) => await InitAsync();
        FormClosing += (_, _) => { try { _browser.Dispose(); } catch { /* ignore */ } };
    }

    private async Task InitAsync()
    {
        try
        {
            // 全局共享会话：登录窗口取到的 Cookie 在这里直接可用。
            var core = await BrowserSession.AttachAsync(_browser);
            core.NewWindowRequested += (_, a) => { a.Handled = true; Navigate(a.Uri); };
            _ready = true;
            SetStatus("已就绪。打开视频页后会自动识别链接。");
            if (!string.IsNullOrWhiteSpace(_initialUrl)) Navigate(_initialUrl);
        }
        catch (Exception ex)
        {
            SetStatus("内置浏览器初始化失败：" + ex.Message);
        }
    }

    private void Navigate(string url)
    {
        if (!_ready || string.IsNullOrWhiteSpace(url)) return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            SetStatus("请输入有效的 http/https 链接。");
            return;
        }
        _candidates.Clear();
        SetStatus("正在打开：" + url);
        _browser.CoreWebView2.Navigate(url);
    }

    private async void Browser_NavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess) { SetStatus("页面加载失败：" + e.WebErrorStatus); return; }
        try
        {
            var json = await _browser.CoreWebView2.ExecuteScriptAsync(CaptureScript);
            var arr = Newtonsoft.Json.Linq.JArray.Parse(json);
            _candidates.Clear();
            foreach (var t in arr)
            {
                var u = t.ToString();
                if (!_candidates.Contains(u)) _candidates.Add(u);
            }
            SetStatus(_candidates.Count > 0
                ? "识别到 " + _candidates.Count + " 个候选链接，点「加入下载队列」使用第一个。"
                : "未自动识别到视频链接，请确认页面已加载完成。");
        }
        catch { SetStatus("链接识别失败，可直接复制地址栏链接回首页下载。"); }
    }

    private void AddButton_Click(object sender, EventArgs e)
    {
        // 优先用当前页地址（最可靠），其次用候选里第一个非本页链接。
        var current = _browser.Source?.ToString();
        var pick = _candidates.FirstOrDefault(u => u != current) ?? current ?? _candidates.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(pick))
        {
            MessageBox.Show(this, "尚未识别到可下载的链接。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        CapturedUrl = pick;
        DialogResult = DialogResult.OK;
        Close();
    }

    private void SetStatus(string text)
    {
        if (InvokeRequired) { BeginInvoke(new Action(() => SetStatus(text))); return; }
        _status.Text = "  " + text;
    }
}
