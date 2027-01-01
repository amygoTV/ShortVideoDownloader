using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using VideoDownloader.Models;
using VideoDownloader.Services;
using VideoDownloader.UI;

namespace VideoDownloader.Mac.Views
{
    /// <summary>
    /// 首页：粘贴链接 → 解析 → 选画质 → 加入队列 → 批量下载。
    ///
    /// 功能与 Windows 版首页对等：URL 输入、画质选择、Cookie 源选择、
    /// 保存目录、队列表格（可全选 / 不全选）、下载控制。
    ///
    /// 平台差异：macOS 没有 WebView2，抖音的无水印直链解析不可用，
    /// 统一走 yt-dlp（含 --cookies-from-browser 读取系统浏览器 Cookie）。
    /// </summary>
    public class HomePage : UserControl
    {
        private readonly YtDlpService _service = new YtDlpService();
        private readonly HistoryStore _history = new HistoryStore();
        private readonly ObservableCollection<DownloadItem> _queue = new ObservableCollection<DownloadItem>();
        // 追更入队的条目带自己的画质配置，后续「开始下载」要按条目各自的画质执行。
        private readonly Dictionary<DownloadItem, string> _itemQuality = new Dictionary<DownloadItem, string>();

        private ListBox _queueList;
        private TextBox _urlBox;
        private TextBox _folderBox;
        private ComboBox _qualityBox;
        private ComboBox _cookieBox;
        private Button _startButton;
        private Button _addButton;
        private Button _pickFolderButton;
        private Button _selectAllButton;
        private Button _selectNoneButton;
        private TextBlock _statusText;
        private ProgressBar _overallBar;

        private CancellationTokenSource _cts;
        private bool _busy;

        public HomePage()
        {
            var root = new Grid
            {
                RowDefinitions = new RowDefinitions
                {
                    new RowDefinition { Height = GridLength.Auto },
                    new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }
                },
                Margin = new Thickness(24, 20, 24, 16)
            };

            root.Children.Add(BuildInputCard());

            _queueList = new ListBox
            {
                ItemsSource = _queue,
                Background = new SolidColorBrush(MacTheme.Surface),
                BorderBrush = new SolidColorBrush(MacTheme.Border),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<DownloadItem>((item, _) => BuildQueueRow(item), true)
            };
            Grid.SetRow(_queueList, 1);
            root.Children.Add(_queueList);

            Content = root;

            FillQualityOptions();
            FillCookieOptions();
            _folderBox.Text = AppSettings.SaveFolder;

            _startButton.Click += async (_, _) => await StartAsync();
            _addButton.Click += async (_, _) => await AddToQueueAsync();
            _pickFolderButton.Click += (_, _) => PickFolder();
            _selectAllButton.Click += (_, _) => { foreach (var i in _queue) i.Selected = true; };
            _selectNoneButton.Click += (_, _) => { foreach (var i in _queue) i.Selected = false; };
        }

        private Control BuildInputCard()
        {
            var card = new Border { Classes = { "card" } };
            var panel = new StackPanel { Spacing = 12 };

            panel.Children.Add(new TextBlock
            {
                Text = "粘贴视频链接",
                FontSize = 14,
                FontWeight = Avalonia.Media.FontWeight.SemiBold,
                Foreground = new SolidColorBrush(MacTheme.Text)
            });

            // 输入行
            var inputRow = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = new GridLength(110) }
                },
                ColumnSpacing = 10
            };

            _urlBox = new TextBox
            {
                Height = 44,
                Watermark = "粘贴抖音 / B站 / YouTube 等链接，支持多行",
                AcceptsReturn = true
            };
            Grid.SetColumn(_urlBox, 0);
            inputRow.Children.Add(_urlBox);

            _addButton = new Button
            {
                Classes = { "primary" },
                Content = "加入队列",
                Height = 44,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_addButton, 1);
            inputRow.Children.Add(_addButton);
            panel.Children.Add(inputRow);

            // 选项行：画质 / Cookie 源 / 保存目录 / 开始
            var options = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(150) },
                    new ColumnDefinition { Width = new GridLength(170) },
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = new GridLength(120) }
                },
                ColumnSpacing = 10
            };

            _qualityBox = new ComboBox { Height = 36 };
            Grid.SetColumn(_qualityBox, 0);
            options.Children.Add(_qualityBox);

            _cookieBox = new ComboBox { Height = 36 };
            Grid.SetColumn(_cookieBox, 1);
            options.Children.Add(_cookieBox);

            var folderRow = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = new GridLength(90) }
                },
                ColumnSpacing = 8
            };
            _folderBox = new TextBox { Height = 36 };
            Grid.SetColumn(_folderBox, 0);
            folderRow.Children.Add(_folderBox);

            _pickFolderButton = new Button
            {
                Classes = { "secondary" },
                Content = "选择目录",
                Height = 36
            };
            Grid.SetColumn(_pickFolderButton, 1);
            folderRow.Children.Add(_pickFolderButton);
            Grid.SetColumn(folderRow, 2);
            options.Children.Add(folderRow);

            _startButton = new Button
            {
                Classes = { "primary" },
                Content = "开始下载",
                Height = 36,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_startButton, 3);
            options.Children.Add(_startButton);
            panel.Children.Add(options);

            // 状态行
            var statusRow = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = new GridLength(220) }
                },
                ColumnSpacing = 12
            };
            _statusText = new TextBlock
            {
                Text = "就绪",
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.TextMuted),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_statusText, 0);
            statusRow.Children.Add(_statusText);

            _overallBar = new ProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Height = 8,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(MacTheme.Cyan),
                Background = new SolidColorBrush(MacTheme.Abyss)
            };
            Grid.SetColumn(_overallBar, 1);
            statusRow.Children.Add(_overallBar);
            panel.Children.Add(statusRow);

            // 队列操作
            var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            _selectAllButton = new Button { Classes = { "secondary" }, Content = "全选", FontSize = 12, Padding = new Thickness(12, 5) };
            _selectNoneButton = new Button { Classes = { "secondary" }, Content = "全不选", FontSize = 12, Padding = new Thickness(12, 5) };
            tools.Children.Add(_selectAllButton);
            tools.Children.Add(_selectNoneButton);
            panel.Children.Add(tools);

            card.Child = panel;
            return card;
        }

        private void FillQualityOptions()
        {
            _qualityBox.ItemsSource = new[]
            {
                new ComboItem("最高画质", "best"),
                new ComboItem("1080P", "1080"),
                new ComboItem("720P", "720"),
                new ComboItem("仅音频 (MP3)", "audio")
            };
            _qualityBox.SelectedIndex = 0;
        }

        private void FillCookieOptions()
        {
            // macOS 上 Cookie 源：全局 Cookie 罐（平台页登录/导入/刷新后生成）/ Safari / Chrome / Firefox / cookies.txt
            _cookieBox.ItemsSource = new[]
            {
                new ComboItem("不读取 Cookie", "none"),
                new ComboItem("已登录的全局 Cookie", "all"),
                new ComboItem("从 Safari 读取", "safari"),
                new ComboItem("从 Chrome 读取", "chrome"),
                new ComboItem("从 Firefox 读取", "firefox"),
                new ComboItem("cookies.txt 文件", "file")
            };
            // 平台页登录过 → 默认直接用全局 Cookie 罐（"一次登录，全软件生效"）；否则不读取。
            _cookieBox.SelectedIndex = File.Exists(GlobalCookiePath) ? 1 : 0;
        }

        private static string GlobalCookiePath
            => Path.Combine(LoginStateStore.CookiesDir, "all-cookies.txt");

        private Control BuildQueueRow(DownloadItem item)
        {
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(36) },
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = new GridLength(110) },
                    new ColumnDefinition { Width = new GridLength(96) },
                    new ColumnDefinition { Width = new GridLength(120) },
                    new ColumnDefinition { Width = new GridLength(140) }
                },
                ColumnSpacing = 8,
                Margin = new Thickness(12, 6)
            };

            var check = new CheckBox { IsChecked = item.Selected };
            check.IsCheckedChanged += (_, _) => item.Selected = check.IsChecked ?? false;
            Grid.SetColumn(check, 0);
            grid.Children.Add(check);

            var title = new TextBlock
            {
                Text = item.DisplayTitle,
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.Text),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(title, 1);
            grid.Children.Add(title);

            var author = new TextBlock
            {
                Text = item.Author,
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.TextMuted),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(author, 2);
            grid.Children.Add(author);

            var published = new TextBlock
            {
                Text = item.PublishedText,
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.Faint),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(published, 3);
            grid.Children.Add(published);

            var status = new TextBlock
            {
                Text = item.StatusDisplay,
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.TextMuted),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(status, 4);
            grid.Children.Add(status);

            var progress = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = new GridLength(44) }
                },
                ColumnSpacing = 6
            };
            var bar = new ProgressBar
            {
                Minimum = 0, Maximum = 100,
                Height = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(MacTheme.Cyan),
                Background = new SolidColorBrush(MacTheme.Abyss),
                Value = item.Progress
            };
            Grid.SetColumn(bar, 0);
            progress.Children.Add(bar);

            var pct = new TextBlock
            {
                Text = $"{item.Progress:0}%",
                FontSize = 11,
                Foreground = new SolidColorBrush(MacTheme.Faint),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(pct, 1);
            progress.Children.Add(pct);
            Grid.SetColumn(progress, 5);
            grid.Children.Add(progress);

            return grid;
        }

        // ─────────────────────────────────────────────────────────
        //  行为
        // ─────────────────────────────────────────────────────────

        /// <summary>
        /// 供「任务中心 → 追更」调用：把主页枚举到的新增作品直接加入队列。
        /// 按 URL / 视频 ID 排重，避免重复追更同一条作品。
        /// </summary>
        public int Enqueue(IEnumerable<PlaylistEntry> entries, string quality)
        {
            var added = 0;
            foreach (var e in entries ?? Enumerable.Empty<PlaylistEntry>())
            {
                if (e == null || string.IsNullOrWhiteSpace(e.Url)) continue;
                var exists = _queue.Any(x =>
                    (!string.IsNullOrWhiteSpace(x.Url) &&
                     string.Equals(x.Url, e.Url, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(x.VideoId) && !string.IsNullOrWhiteSpace(e.Id) &&
                     string.Equals(x.VideoId, e.Id, StringComparison.OrdinalIgnoreCase)));
                if (exists) continue;

                var item = ToItem(e);
                _queue.Add(item);
                _itemQuality[item] = string.IsNullOrWhiteSpace(quality) ? "best" : quality;
                added++;
            }

            if (added > 0) SetStatus($"追更已入队 {added} 条，点「开始下载」继续");
            return added;
        }

        private async Task AddToQueueAsync()
        {
            if (_busy) return;

            var text = _urlBox.Text ?? "";
            var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToList();

            if (lines.Count == 0)
            {
                SetStatus("请先粘贴链接");
                return;
            }

            _busy = true;
            _startButton.IsEnabled = false;
            try
            {
                var cookieSource = ResolveCookieSource();
                foreach (var line in lines)
                {
                    SetStatus("正在解析：" + line);
                    try
                    {
                        if (YtDlpService.DetectPlatform(line) == "xiaohongshu" ||
                            XiaohongshuDownloader.IsXiaohongshuUrl(line))
                        {
                            // 小红书没有 yt-dlp 提取器：走内置 SSR 解析器。
                            var media = await XiaohongshuDownloader.ResolveAsync(line, cookieSource, CancellationToken.None);
                            var xhs = new DownloadItem { Url = line, Status = "等待" };
                            XiaohongshuDownloader.Apply(xhs, media);
                            _queue.Add(xhs);
                            continue;
                        }

                        var info = await _service.GetInfoAsync(line, cookieSource, CancellationToken.None);
                        _queue.Add(ToItem(info, line));
                    }
                    catch (Exception ex)
                    {
                        var failed = new DownloadItem { Url = line, Title = line };
                        failed.Status = "信息读取失败：" + ex.Message;
                        _queue.Add(failed);
                    }
                }
                SetStatus($"已加入 {_queue.Count} 条任务");
            }
            finally
            {
                _busy = false;
                _startButton.IsEnabled = true;
            }
        }

        private async Task StartAsync()
        {
            if (_busy) return;

            var targets = _queue.Where(i => i.Selected).ToList();
            if (targets.Count == 0)
            {
                SetStatus("请先勾选要下载的任务");
                return;
            }

            var folder = (_folderBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(folder))
            {
                SetStatus("请先选择保存目录");
                return;
            }

            _busy = true;
            _startButton.IsEnabled = false;
            _cts = new CancellationTokenSource();
            try
            {
                AppSettings.SaveFolder = folder;
                var cookieSource = ResolveCookieSource();
                var defaultQuality = SelectedTag(_qualityBox);
                var log = new Progress<string>(SetStatus);

                var done = 0;
                foreach (var item in targets)
                {
                    if (_cts.IsCancellationRequested) break;
                    SetStatus($"正在下载 {done + 1}/{targets.Count}：{item.DisplayTitle}");
                    _overallBar.Value = done * 100.0 / targets.Count;

                    try
                    {
                        var relative = YtDlpService.BuildRelativePath(
                            item.Author, item.Title, item.VideoId, item.Published);
                        var quality = _itemQuality.TryGetValue(item, out var q) ? q : defaultQuality;
                        var ext = quality == "audio" ? "mp3" : "mp4";

                        if (item.Platform == "xiaohongshu")
                        {
                            var media = XiaohongshuDownloader.ToMedia(item);
                            if (media.IsVideo)
                            {
                                var target = Path.Combine(folder, relative.Replace("%(ext)s", ext));
                                await XiaohongshuDownloader.DownloadVideoAsync(
                                    media, quality, target,
                                    new Progress<DownloadProgress>(p => OnProgress(item, p)),
                                    log, _cts.Token, _service.Tools.FfmpegPath);
                                item.FilePath = target;
                            }
                            else
                            {
                                var folderRel = YtDlpService.BuildRelativeFolder(
                                    item.Author, item.Title, item.VideoId, item.Published);
                                var targetDir = Path.Combine(folder, folderRel);
                                await XiaohongshuDownloader.DownloadImagesAsync(
                                    media, targetDir,
                                    new Progress<DownloadProgress>(p => OnProgress(item, p)),
                                    log, _cts.Token);
                                item.FilePath = targetDir;
                            }
                        }
                        else
                        {
                            await _service.DownloadAsync(
                                item.Url, folder, quality, cookieSource,
                                new Progress<DownloadProgress>(p => OnProgress(item, p)),
                                log, _cts.Token, relative);

                            item.FilePath = Path.Combine(folder, relative.Replace("%(ext)s", ext));
                        }

                        item.Status = "完成";
                        item.Progress = 100;

                        _history.Add(new HistoryEntry
                        {
                            Key = HistoryStore.MakeKey(item.Platform, item.VideoId),
                            Platform = item.Platform,
                            VideoId = item.VideoId,
                            Author = item.Author,
                            AuthorSecUid = item.AuthorSecUid,
                            AuthorAvatar = item.AuthorAvatar,
                            Title = item.Title,
                            Published = item.Published?.ToString("yyyy-MM-dd") ?? "",
                            FilePath = item.FilePath,
                            DownloadedAt = DateTime.Now
                        });
                    }
                    catch (OperationCanceledException)
                    {
                        item.Status = "已取消";
                        break;
                    }
                    catch (Exception ex)
                    {
                        item.Status = "失败：" + ex.Message;
                    }
                    done++;
                }

                _overallBar.Value = 100;
                SetStatus($"完成 {done}/{targets.Count}");
            }
            finally
            {
                _busy = false;
                _startButton.IsEnabled = true;
                _cts?.Dispose();
                _cts = null;
            }
        }

        private void OnProgress(DownloadItem item, DownloadProgress p)
        {
            void Apply()
            {
                item.Progress = p.Percent;
                item.Speed = p.Speed;
            }
            if (Dispatcher.UIThread.CheckAccess()) Apply();
            else Dispatcher.UIThread.Post(Apply);
        }

        private static DownloadItem ToItem(VideoInfo info, string url)
        {
            var item = new DownloadItem
            {
                Url = string.IsNullOrWhiteSpace(info.WebpageUrl) ? url : info.WebpageUrl,
                VideoId = info.Id,
                Platform = YtDlpService.DetectPlatform(string.IsNullOrWhiteSpace(info.WebpageUrl) ? url : info.WebpageUrl),
                Title = info.Title,
                Author = info.Uploader,
                Published = info.PublishedAt
            };
            item.Status = "等待";
            return item;
        }

        private static DownloadItem ToItem(PlaylistEntry entry)
        {
            var item = new DownloadItem
            {
                Url = entry.Url,
                VideoId = entry.Id,
                Platform = string.IsNullOrWhiteSpace(entry.Platform)
                    ? YtDlpService.DetectPlatform(entry.Url)
                    : entry.Platform,
                Title = entry.Title,
                Author = entry.Author,
                AuthorSecUid = entry.AuthorSecUid,
                AuthorAvatar = entry.AuthorAvatar,
                Published = entry.Published,
                Variants = entry.Variants ?? new List<VideoVariant>()
            };
            item.Status = "等待";
            return item;
        }

        private string ResolveCookieSource()
        {
            var tag = SelectedTag(_cookieBox);
            if (tag == "none") return "none";
            if (tag == "all")
            {
                var all = GlobalCookiePath;
                return File.Exists(all) ? "file:" + all : "none";
            }
            if (tag == "file")
            {
                var path = AppSettings.CookieFile;
                return string.IsNullOrWhiteSpace(path) ? "none" : "file:" + path;
            }
            return tag;
        }

        private static string SelectedTag(ComboBox box)
        {
            if (box?.SelectedItem is ComboItem item) return item.Tag;
            return "best";
        }

        private void SetStatus(string text)
        {
            void Apply() { if (_statusText != null) _statusText.Text = text; }
            if (Dispatcher.UIThread.CheckAccess()) Apply();
            else Dispatcher.UIThread.Post(Apply);
        }

        private void PickFolder()
        {
            // Avalonia 无内置文件夹选择器；用系统原生对话框（osascript）选择。
            var picked = MacFolderPicker.Pick();
            if (!string.IsNullOrEmpty(picked)) _folderBox.Text = picked;
        }
    }

    /// <summary>下拉项（显示文本 + 业务 tag）。</summary>
    public sealed class ComboItem
    {
        public string Text;
        public string Tag;
        public ComboItem(string text, string tag) { Text = text; Tag = tag; }
        public override string ToString() => Text;
    }
}
