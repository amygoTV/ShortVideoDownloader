using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using VideoDownloader.Models;
using VideoDownloader.Services;

namespace VideoDownloader;

public partial class MainWindow : Window
{
    private static readonly Regex UrlRegex = new(
        @"https?://[^\s""'<>，。、；;）)]+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly YtDlpService _service = new();
    private readonly HistoryStore _history = new();
    private readonly ObservableCollection<DownloadItem> _queue = new();

    private CancellationTokenSource? _cts;
    private bool _busy;
    private string? _cookieFile;

    public MainWindow()
    {
        InitializeComponent();

        QueueGrid.ItemsSource = _queue;
        HistoryGrid.ItemsSource = _history.Entries;

        FolderBox.Text = LoadLastFolder();

        Log($"工具目录：{_service.Tools.ToolsDir}");
        if (!_service.Tools.IsReady)
            Log("首次使用会自动下载 yt-dlp 与 ffmpeg（约 60 MB），请保持网络畅通。");
        Log("提示：作者主页列表和 B 站高清需要登录，请在“登录状态”里选择你登录过的浏览器。");
    }

    // ───────────── 加入队列 ─────────────

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
            return;

        var text = UrlBox.Text?.Trim() ?? "";
        if (text.Length == 0)
        {
            MessageBox.Show("请先粘贴视频链接。", "提示");
            return;
        }

        SetBusy(true, "读取链接...");
        _cts = new CancellationTokenSource();

        try
        {
            if (AuthorMode.IsChecked == true)
            {
                var max = ParseMaxItems();

                if (YtDlpService.DetectPlatform(text) == "douyin")
                {
                    AddDouyinProfile(text, max);
                    return;
                }

                var entries = await _service.EnumerateAsync(
                    text, CurrentCookieSource(), max, new Progress<string>(Log), _cts.Token);

                var added = 0;
                foreach (var entry in entries)
                {
                    if (IsDuplicate(entry.Url, entry.Id))
                        continue;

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
                    MessageBox.Show("没有识别到有效链接。", "提示");
                    return;
                }

                var profileLinks = urls.Where(IsProfileUrl).ToList();
                if (profileLinks.Count > 0)
                {
                    urls = urls.Except(profileLinks).ToList();
                    Log($"跳过作者主页链接 {profileLinks.Count} 条（请用“作者主页”模式）");

                    if (urls.Count == 0)
                    {
                        MessageBox.Show(
                            "这是作者主页链接，不是单个作品。\n" +
                            "请把上面的输入方式切换成“作者主页”，再点“加入队列”。",
                            "提示");
                        return;
                    }
                }

                var items = new List<DownloadItem>();
                foreach (var url in urls)
                {
                    if (IsDuplicate(url, ""))
                        continue;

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
            StatusText.Text = $"队列共 {_queue.Count} 条";
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "已取消";
        }
        catch (Exception ex)
        {
            StatusText.Text = "读取失败";
            Log("读取失败：" + ex.Message);
            MessageBox.Show(ex.Message, "读取失败");
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            SetBusy(false);
        }
    }

    private void AddDouyinProfile(string url, int max)
    {
        var dialog = new DouyinProfileWindow(
            url, max, FromDate.SelectedDate, ToDate.SelectedDate, KeywordBox.Text?.Trim() ?? "")
        {
            Owner = this
        };

        if (dialog.ShowDialog() != true)
        {
            Log("已取消读取抖音主页。");
            return;
        }

        var added = 0;
        foreach (var entry in dialog.Items)
        {
            if (IsDuplicate(entry.Url, entry.Id))
                continue;

            _queue.Add(ToItem(entry));
            added++;
        }

        Log($"抖音主页读取完成：视频 {dialog.Items.Count} 条，新增 {added} 条，" +
            $"图文跳过 {dialog.ImagePostCount} 条，筛选掉 {dialog.FilteredCount} 条");

        if (!string.IsNullOrWhiteSpace(dialog.CookieFile) && File.Exists(dialog.CookieFile))
        {
            // 抖音下载走直链，不需要这份 Cookie；留着供排查或其它工具使用，
            // 但不切换全局 Cookie 设置，避免影响 B 站下载。
            Log("已导出抖音 Cookie（备用）：" + dialog.CookieFile);
        }
    }

    /// <summary>从整段分享文案里提取链接，顺便去重。</summary>
    private static List<string> ExtractUrls(string text)
    {
        var result = new List<string>();

        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
                continue;

            foreach (Match match in UrlRegex.Matches(line))
            {
                var url = match.Value.TrimEnd('.', ',', '，', '。', ';', '；', ')', '）', '!', '！', '?', '？');
                if (!result.Contains(url, StringComparer.OrdinalIgnoreCase))
                    result.Add(url);
            }
        }

        return result;
    }

    /// <summary>抖音作者主页链接（单链接模式里贴进来时给出提示）。</summary>
    private static bool IsProfileUrl(string url)
        => url.Contains("douyin.com/user/", StringComparison.OrdinalIgnoreCase);

    private bool IsDuplicate(string url, string videoId)    {
        return _queue.Any(i =>
            (!string.IsNullOrWhiteSpace(videoId) &&
             string.Equals(i.VideoId, videoId, StringComparison.OrdinalIgnoreCase)) ||
            string.Equals(i.Url, url, StringComparison.OrdinalIgnoreCase));
    }

    private static DownloadItem ToItem(PlaylistEntry entry) => new()
    {
        Url = entry.Url,
        VideoId = entry.Id,
        Title = entry.Title,
        Author = entry.Author,
        Platform = entry.Platform,
        Published = entry.Published,
        Variants = entry.Variants
    };

    /// <summary>逐条补全标题、作者、发布时间，让队列在下载前就能看清内容。</summary>
    private async Task FillMetadataAsync(List<DownloadItem> items, CancellationToken ct)
    {
        await ResolveDouyinItemsAsync(items);

        for (var i = 0; i < items.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            var item = items[i];
            if (item.Platform == "douyin")
                continue;

            if (!string.IsNullOrWhiteSpace(item.VideoId) && !string.IsNullOrWhiteSpace(item.Title))
                continue;

            StatusText.Text = $"读取视频信息 {i + 1}/{items.Count} ...";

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
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log($"读取失败（{item.Url}）：{ex.Message}");
                item.Status = "信息读取失败";
            }
        }
    }

    /// <summary>
    /// 抖音链接用内置浏览器解析（yt-dlp 的抖音解析器需要新鲜 Cookie，经常直接 403）。
    /// 解析结果里带无水印播放地址，下载时不再走 yt-dlp。
    /// </summary>
    private Task ResolveDouyinItemsAsync(List<DownloadItem> items, bool includeResolved = false)
    {
        var targets = items
            .Where(i => i.Platform == "douyin" &&
                        i.Variants.Count == 0 &&
                        (includeResolved ||
                         string.IsNullOrWhiteSpace(i.Title) ||
                         string.IsNullOrWhiteSpace(i.VideoId)))
            .ToList();

        if (targets.Count == 0)
            return Task.CompletedTask;

        var dialog = new DouyinResolveWindow(targets.Select(i => i.Url)) { Owner = this };
        var ok = dialog.ShowDialog() == true;

        var resolved = 0;
        foreach (var item in targets)
        {
            if (!dialog.Results.TryGetValue(item.Url, out var video))
                continue;

            item.VideoId = video.Id;
            item.Platform = "douyin";
            item.Title = string.IsNullOrWhiteSpace(video.Title) ? item.Url : video.Title;
            item.Author = video.Author;
            item.Published = video.Published;
            item.Variants = video.Variants;
            resolved++;

            if (!string.IsNullOrWhiteSpace(item.VideoId) && _history.Contains("douyin", item.VideoId))
                item.Status = "等待（已下载过）";
        }

        Log($"抖音链接解析：成功 {resolved} 条，失败 {targets.Count - resolved} 条");

        if (!ok && resolved == 0)
        {
            foreach (var item in targets)
                item.Status = "未解析（请重新加入队列）";
        }

        return Task.CompletedTask;
    }

    // ───────────── 开始 / 取消 ─────────────

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
            return;

        if (!_queue.Any(i => i.Selected))
        {
            MessageBox.Show("请先在队列里勾选要下载的视频。", "提示");
            return;
        }

        var folder = FolderBox.Text?.Trim() ?? "";
        if (folder.Length == 0)
        {
            MessageBox.Show("请选择保存目录。", "提示");
            return;
        }

        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex)
        {
            MessageBox.Show("保存目录不可用：" + ex.Message, "提示");
            return;
        }

        SaveLastFolder(folder);
        SetBusy(true, "准备下载...");
        OverallBar.Value = 0;
        _cts = new CancellationTokenSource();

        try
        {
            await _service.EnsureToolsAsync(new Progress<string>(Log), _cts.Token);

            var manager = new DownloadManager(_service, _history, _queue);

            var overall = new Progress<BatchProgress>(p =>
            {
                var total = Math.Max(p.Total, 1);
                OverallBar.Value = Math.Clamp(
                    (p.Done + Math.Clamp(p.CurrentPercent, 0, 100) / 100.0) * 100.0 / total, 0, 100);
                StatusText.Text = p.Status;
            });

            await manager.RunAsync(
                folder,
                SelectedTag(QualityBox),
                CurrentCookieSource(),
                FromDate.SelectedDate,
                ToDate.SelectedDate,
                KeywordBox.Text?.Trim() ?? "",
                overall,
                new Progress<string>(Log),
                _cts.Token);

            OverallBar.Value = 100;
            StatusText.Text = "全部处理完成";
            Log("队列处理完成。");
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "已取消";
            Log("已取消");
        }
        catch (Exception ex)
        {
            StatusText.Text = "下载失败";
            Log("下载失败：" + ex.Message);
            MessageBox.Show(ex.Message, "下载失败");
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            SetBusy(false);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        StatusText.Text = "正在取消...";
        _cts?.Cancel();
    }

    // ───────────── 目录 / 队列 / 历史 ─────────────

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "选择保存目录",
            InitialDirectory = Directory.Exists(FolderBox.Text) ? FolderBox.Text : ""
        };

        if (dialog.ShowDialog() == true)
        {
            FolderBox.Text = dialog.FolderName;
            SaveLastFolder(dialog.FolderName);
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var folder = FolderBox.Text?.Trim() ?? "";
        if (folder.Length == 0 || !Directory.Exists(folder))
        {
            MessageBox.Show("保存目录还不存在。", "提示");
            return;
        }

        try
        {
            Process.Start("explorer.exe", $"\"{folder}\"");
        }
        catch (Exception ex)
        {
            Log("打开目录失败：" + ex.Message);
        }
    }

    private void CookieFile_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
            return;

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择导出的 cookies.txt",
            Filter = "Cookies 文件 (*.txt)|*.txt|所有文件 (*.*)|*.*"
        };

        if (dialog.ShowDialog() != true)
            return;

        _cookieFile = dialog.FileName;
        SelectCookieTag("file");

        Log("已选择 Cookie 文件：" + _cookieFile);
    }

    private void SelectCookieTag(string tag)
    {
        foreach (ComboBoxItem item in CookieBox.Items)
        {
            if ((item.Tag as string) == tag)
            {
                CookieBox.SelectedItem = item;
                return;
            }
        }
    }

    private void Redownload_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
            return;

        if (QueueGrid.SelectedItem is not DownloadItem item)
            return;

        if (item.Platform == "douyin" && item.Variants.Count == 0)
        {
            ResolveDouyinItemsAsync(new List<DownloadItem> { item }, includeResolved: true);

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
    }

    private void RemoveFromQueue_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
            return;

        if (QueueGrid.SelectedItem is DownloadItem item)
        {
            _queue.Remove(item);
            StatusText.Text = $"队列共 {_queue.Count} 条";
        }
    }

    private void ClearQueue_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
            return;

        _queue.Clear();
        StatusText.Text = "队列已清空";
    }

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
            return;

        var result = MessageBox.Show(
            "清空后已下载记录会丢失，下次批量下载将不再自动跳过。确定清空？",
            "清空历史", MessageBoxButton.YesNo, MessageBoxImage.Warning);

        if (result != MessageBoxResult.Yes)
            return;

        _history.Clear();
        Log("历史记录已清空。");
    }

    private void HistoryGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (HistoryGrid.SelectedItem is not HistoryEntry entry)
            return;

        try
        {
            if (File.Exists(entry.FilePath))
                Process.Start(new ProcessStartInfo(entry.FilePath) { UseShellExecute = true });
            else
                MessageBox.Show("文件不存在：" + entry.FilePath, "提示");
        }
        catch (Exception ex)
        {
            Log("打开文件失败：" + ex.Message);
        }
    }

    private void OpenHistory_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (File.Exists(_history.StoragePath))
                Process.Start("explorer.exe", $"/select,\"{_history.StoragePath}\"");
            else
                Process.Start("explorer.exe", Path.GetDirectoryName(_history.StoragePath)!);
        }
        catch (Exception ex)
        {
            Log("打开失败：" + ex.Message);
        }
    }

    // ───────────── 辅助 ─────────────

    private static string SettingsFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ShortVideoDownloader", "last-folder.txt");

    private static string LoadLastFolder()
    {
        try
        {
            if (File.Exists(SettingsFile))
            {
                var saved = File.ReadAllText(SettingsFile).Trim();
                if (saved.Length > 0 && Directory.Exists(saved))
                    return saved;
            }
        }
        catch
        {
            // 读不到就用默认目录
        }

        var fallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "短视频下载");
        Directory.CreateDirectory(fallback);
        return fallback;
    }

    private static void SaveLastFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, path);
        }
        catch
        {
            // 记住目录失败不影响下载
        }
    }

    private int ParseMaxItems()
    {
        if (int.TryParse(MaxItemsBox.Text?.Trim(), out var value))
            return Math.Clamp(value, 1, 5000);

        return 100;
    }

    private void SetBusy(bool busy, string? status = null)
    {
        _busy = busy;

        AddButton.IsEnabled = !busy;
        BrowseButton.IsEnabled = !busy;
        StartButton.IsEnabled = !busy;
        ClearQueueButton.IsEnabled = !busy;
        CookieFileButton.IsEnabled = !busy;
        CancelButton.IsEnabled = busy;

        UrlBox.IsEnabled = !busy;
        QualityBox.IsEnabled = !busy;
        CookieBox.IsEnabled = !busy;
        FromDate.IsEnabled = !busy;
        ToDate.IsEnabled = !busy;
        KeywordBox.IsEnabled = !busy;
        MaxItemsBox.IsEnabled = !busy;
        SingleMode.IsEnabled = !busy;
        BatchMode.IsEnabled = !busy;
        AuthorMode.IsEnabled = !busy;

        if (status != null)
            StatusText.Text = status;
    }

    private string CurrentCookieSource()
    {
        var tag = SelectedTag(CookieBox);
        if (tag != "file")
            return tag;

        if (!string.IsNullOrWhiteSpace(_cookieFile) && File.Exists(_cookieFile))
            return "file:" + _cookieFile;

        return "none";
    }

    private static string SelectedTag(ComboBox box)
        => (box.SelectedItem as ComboBoxItem)?.Tag as string ?? "none";

    private void Log(string message)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => Log(message));
            return;
        }

        LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        LogBox.ScrollToEnd();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        base.OnClosing(e);
    }
}
