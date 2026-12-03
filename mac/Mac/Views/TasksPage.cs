using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using VideoDownloader.Models;
using VideoDownloader.Platform;
using VideoDownloader.Services;
using VideoDownloader.UI;

namespace VideoDownloader.Mac.Views
{
    /// <summary>
    /// 任务中心（任务档案）。
    ///
    /// 与 Windows 版对等：列出所有已下载作品，按平台去重展示作者卡片，
    /// 支持打开文件 / 在访达中显示 / 一键追更（订阅该作者）/ 清空档案。
    ///
    /// 追更语义沿用核心层 FollowingStore.EnsureSubscribedFromArchive：
    /// 自动订阅 + 用已下载历史排重，保证老作品不会被当成新增。
    /// </summary>
    public class TasksPage : UserControl
    {
        private readonly HistoryStore _history = new HistoryStore();
        private readonly FollowingStore _following = new FollowingStore();
        private readonly YtDlpService _service = new YtDlpService();
        private readonly Func<IEnumerable<PlaylistEntry>, string, int> _enqueue;
        private readonly Action<string> _log;
        private readonly ObservableCollection<HistoryEntry> _items = new ObservableCollection<HistoryEntry>();
        private readonly ListBox _list;
        private readonly TextBlock _summary;
        private readonly TextBlock _empty;
        private readonly Button _clearButton;
        private bool _busy;

        /// <param name="enqueue">把新增作品交给首页队列的回调（由主窗口注入）。</param>
        /// <param name="log">写全局日志栏的回调（由主窗口注入）。</param>
        public TasksPage(Func<IEnumerable<PlaylistEntry>, string, int> enqueue = null, Action<string> log = null)
        {
            _enqueue = enqueue;
            _log = log;

            var root = new Grid
            {
                RowDefinitions = new RowDefinitions
                {
                    new RowDefinition { Height = GridLength.Auto },
                    new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }
                },
                Margin = new Thickness(24, 20, 24, 16)
            };

            // ── 顶部工具条 ──
            var toolbar = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = GridLength.Auto }
                },
                ColumnSpacing = 10
            };

            var titleBox = new StackPanel { Spacing = 2 };
            titleBox.Children.Add(new TextBlock
            {
                Text = "任务档案",
                FontSize = 16,
                FontWeight = Avalonia.Media.FontWeight.SemiBold,
                Foreground = new SolidColorBrush(MacTheme.Text)
            });
            _summary = new TextBlock
            {
                Text = "共 0 条",
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.Faint)
            };
            titleBox.Children.Add(_summary);
            Grid.SetColumn(titleBox, 0);
            toolbar.Children.Add(titleBox);

            var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            var openFolder = new Button { Classes = { "secondary" }, Content = "打开下载目录", FontSize = 12, Padding = new Thickness(12, 5) };
            openFolder.Click += (_, _) => OpenDownloadFolder();
            _clearButton = new Button { Classes = { "danger" }, Content = "清空档案", FontSize = 12, Padding = new Thickness(12, 5) };
            _clearButton.Click += (_, _) => ClearAll();
            tools.Children.Add(openFolder);
            tools.Children.Add(_clearButton);
            Grid.SetColumn(tools, 1);
            toolbar.Children.Add(tools);

            root.Children.Add(toolbar);

            // ── 列表 ──
            var listPanel = new Grid();
            _list = new ListBox
            {
                ItemsSource = _items,
                Background = new SolidColorBrush(MacTheme.Surface),
                BorderBrush = new SolidColorBrush(MacTheme.Border),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                ItemTemplate = new FuncDataTemplate<HistoryEntry>((item, _) => BuildRow(item), true)
            };
            listPanel.Children.Add(_list);

            _empty = new TextBlock
            {
                Text = "还没有下载记录\n在「首页」粘贴链接开始下载后，这里会出现任务档案。",
                FontSize = 13,
                Foreground = new SolidColorBrush(MacTheme.Faint),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                LineHeight = 22,
                IsVisible = false
            };
            listPanel.Children.Add(_empty);

            Grid.SetRow(listPanel, 1);
            root.Children.Add(listPanel);
            Content = root;

            _history.Entries.CollectionChanged += (_, _) => Reload();
            Reload();
        }

        private void Reload()
        {
            _items.Clear();
            foreach (var e in _history.Entries.OrderByDescending(x => x.DownloadedAt))
                _items.Add(e);

            _summary.Text = $"共 {_items.Count} 条";
            _empty.IsVisible = _items.Count == 0;
            _clearButton.IsEnabled = _items.Count > 0;
        }

        private Control BuildRow(HistoryEntry entry)
        {
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(34) },
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = new GridLength(150) },
                    new ColumnDefinition { Width = new GridLength(120) },
                    new ColumnDefinition { Width = GridLength.Auto }
                },
                ColumnSpacing = 10,
                Margin = new Thickness(12, 8)
            };

            // 平台图标
            var iconWrap = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(7),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = BuildPlatformIcon(entry.Platform)
            };
            Grid.SetColumn(iconWrap, 0);
            grid.Children.Add(iconWrap);

            // 标题 + 文件路径
            var titleBox = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            titleBox.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(entry.Title) ? entry.VideoId : entry.Title,
                FontSize = 13,
                Foreground = new SolidColorBrush(MacTheme.Text),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            titleBox.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(entry.FilePath) ? "-" : entry.FilePath,
                FontSize = 11,
                Foreground = new SolidColorBrush(MacTheme.Faint),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(titleBox, 1);
            grid.Children.Add(titleBox);

            // 作者
            var author = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(entry.Author) ? "-" : entry.Author,
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.TextMuted),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(author, 2);
            grid.Children.Add(author);

            // 下载时间
            var time = new TextBlock
            {
                Text = entry.DownloadedAtText,
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.Faint),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(time, 3);
            grid.Children.Add(time);

            // 操作
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            if (!string.IsNullOrWhiteSpace(entry.AuthorSecUid))
            {
                var chase = new Button { Classes = { "secondary" }, Content = "追更", FontSize = 11, Padding = new Thickness(10, 3) };
                chase.Click += (_, _) => Chase(entry);
                actions.Children.Add(chase);
            }
            var open = new Button { Classes = { "secondary" }, Content = "打开", FontSize = 11, Padding = new Thickness(10, 3) };
            open.Click += (_, _) => MacShell.OpenFile(entry.FilePath);
            actions.Children.Add(open);
            Grid.SetColumn(actions, 4);
            grid.Children.Add(actions);

            return grid;
        }

        private Control BuildPlatformIcon(string platform)
        {
            var def = MacIcons.Platforms.FirstOrDefault(p =>
                string.Equals(p.Key, platform, StringComparison.OrdinalIgnoreCase));
            if (def != null)
            {
                var bmp = MacIcons.Load(def.Icon, 16);
                if (bmp != null) return new Image { Source = bmp, Width = 16, Height = 16 };
                return new TextBlock
                {
                    Text = def.Name.Substring(0, 1),
                    FontSize = 11,
                    FontWeight = Avalonia.Media.FontWeight.Bold,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }

            return new TextBlock
            {
                Text = "?",
                FontSize = 11,
                Foreground = new SolidColorBrush(MacTheme.Faint),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        /// <summary>
        /// 追更：先弹配置层选数量/画质，再订阅 + 历史排重 + 后台读取主页 + 新增入队。
        /// 与 Windows 版 v1.3.1 的语义完全一致。
        /// </summary>
        private async void Chase(HistoryEntry entry)
        {
            if (_busy)
            {
                _summary.Text = "正在追更，请稍候";
                return;
            }

            var owner = VisualRoot as Window;
            if (owner == null) return;

            var who = string.IsNullOrWhiteSpace(entry.Author) ? entry.AuthorSecUid : entry.Author;
            MacChaseConfig config;
            try
            {
                config = await new ChaseConfigWindow(who).ShowDialog<MacChaseConfig>(owner);
            }
            catch
            {
                config = null;
            }
            if (config == null) return;

            var secUid = entry.AuthorSecUid ?? "";
            _following.EnsureSubscribedFromArchive(secUid, entry.Author, entry.AuthorAvatar);

            // 历史作品作为“已追更”初值，保证第一次追更不会把老作品再次入队。
            var seed = _history.Entries
                .Where(x => string.Equals(x.AuthorSecUid, secUid, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(x.Author, entry.Author, StringComparison.OrdinalIgnoreCase))
                .Select(x => x.VideoId)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToList();
            _following.SeedDownloadedIds(secUid, seed);
            if (seed.Count == 0)
                _log?.Invoke(L10n.T("chase.noHistory"));

            _busy = true;
            _summary.Text = $"正在追更 {who}...";
            try
            {
                var cookiePath = LoginStateStore.CookiePath("douyin");
                var cookieSource = File.Exists(cookiePath) ? "file:" + cookiePath : "none";
                var profileUrl = "https://www.douyin.com/user/" + secUid;
                var progress = new Progress<string>(s => _log?.Invoke("[追更] " + s));

                var entries = await _service.EnumerateAsync(
                    profileUrl, cookieSource, config.Limit, progress, CancellationToken.None);

                // yt-dlp 的平铺结果不带 sec_uid / 头像，追更来源信息由历史档案补齐。
                var prepared = entries.Select(e => new PlaylistEntry
                {
                    Url = e.Url,
                    Id = e.Id,
                    Title = e.Title,
                    Author = string.IsNullOrWhiteSpace(e.Author) ? entry.Author : e.Author,
                    AuthorSecUid = secUid,
                    AuthorAvatar = entry.AuthorAvatar,
                    Platform = "douyin",
                    Published = e.Published,
                    DurationSeconds = e.DurationSeconds,
                    Variants = e.Variants
                }).ToList();

                var freshIds = _following.MarkAwemes(secUid, prepared.Select(x => x.Id));
                var freshSet = new HashSet<string>(freshIds, StringComparer.OrdinalIgnoreCase);
                var fresh = prepared.Where(x => freshSet.Contains(x.Id)).ToList();

                var skipped = prepared.Count - fresh.Count;
                if (skipped > 0)
                    _log?.Invoke(string.Format(L10n.T("chase.skipped"), skipped));

                var added = _enqueue?.Invoke(fresh, config.Quality) ?? 0;
                _summary.Text = $"已订阅 {who} · 新增 {added} 条入队 · 共订阅 {_following.Entries.Count} 位作者";
                _log?.Invoke($"[追更] {who}：新增 {added} 条，跳过 {skipped} 条");
            }
            catch (OperationCanceledException)
            {
                _summary.Text = "追更已取消";
            }
            catch (Exception ex)
            {
                _summary.Text = "追更失败：" + ex.Message;
                _log?.Invoke("[追更] 失败：" + ex.Message);
            }
            finally
            {
                _busy = false;
            }
        }

        private void OpenDownloadFolder()
        {
            var folder = AppSettings.SaveFolder;
            if (string.IsNullOrWhiteSpace(folder) || !MacShell.OpenFolder(folder))
                MacShell.OpenFolder(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile) + "/Downloads");
        }

        private void ClearAll()
        {
            _history.Clear();
            Reload();
        }
    }
}
