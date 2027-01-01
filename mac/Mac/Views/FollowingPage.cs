using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using VideoDownloader.Models;
using VideoDownloader.Platform;
using VideoDownloader.Services;

namespace VideoDownloader.Mac.Views
{
    /// <summary>
    /// 关注管理。
    ///
    /// 与 Windows 版对等：订阅 / 暂停 / 备注 / 删除 / 导出 CSV / 手动添加。
    ///
    /// 数据来自核心层 FollowingStore（纯 JSON，跨平台共享同一份格式），
    /// Windows 版把「在线关注列表」合并进来，macOS 版目前只有本地订阅与
    /// 任务档案导入 —— 在「任务中心」点头像「追更」也会落到这里。
    /// </summary>
    public class FollowingPage : UserControl
    {
        private readonly FollowingStore _store = new FollowingStore();
        private readonly ObservableCollection<FollowingEntry> _items = new ObservableCollection<FollowingEntry>();
        private readonly ListBox _list;
        private readonly TextBlock _summary;
        private readonly TextBlock _empty;
        private readonly Dictionary<string, Button> _platformButtons =
            new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private string _platform = FollowingPlatform.Douyin;

        public FollowingPage()
        {
            var root = new Grid
            {
                RowDefinitions = new RowDefinitions
                {
                    new RowDefinition { Height = GridLength.Auto },
                    new RowDefinition { Height = GridLength.Auto },
                    new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }
                },
                Margin = new Thickness(24, 20, 24, 16)
            };

            // ── 工具条 ──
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
                Text = "关注与追更",
                FontSize = 16,
                FontWeight = Avalonia.Media.FontWeight.SemiBold,
                Foreground = new SolidColorBrush(MacTheme.Text)
            });
            _summary = new TextBlock
            {
                Text = "共 0 位",
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.Faint)
            };
            titleBox.Children.Add(_summary);
            Grid.SetColumn(titleBox, 0);
            toolbar.Children.Add(titleBox);

            var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            var add = new Button { Classes = { "primary" }, Content = "手动添加", FontSize = 12, Padding = new Thickness(12, 5) };
            add.Click += (_, _) => AddManual();
            var export = new Button { Classes = { "secondary" }, Content = "导出 CSV", FontSize = 12, Padding = new Thickness(12, 5) };
            export.Click += (_, _) => ExportCsv();
            tools.Children.Add(add);
            tools.Children.Add(export);
            Grid.SetColumn(tools, 1);
            toolbar.Children.Add(tools);

            root.Children.Add(toolbar);

            // ── 平台页签：抖音 / 小红书 / B 站 分开管理 ──
            var tabs = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Margin = new Thickness(0, 12, 0, 12)
            };
            foreach (var p in FollowingPlatform.All)
            {
                var key = p;
                var tab = new Button
                {
                    Content = FollowingPlatform.DisplayName(key),
                    FontSize = 12,
                    Padding = new Thickness(16, 5)
                };
                tab.Click += (_, _) => SwitchPlatform(key);
                tabs.Children.Add(tab);
                _platformButtons[key] = tab;
            }
            Grid.SetRow(tabs, 1);
            root.Children.Add(tabs);

            // ── 列表 ──
            var listPanel = new Grid();
            _list = new ListBox
            {
                ItemsSource = _items,
                Background = new SolidColorBrush(MacTheme.Surface),
                BorderBrush = new SolidColorBrush(MacTheme.Border),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                ItemTemplate = new FuncDataTemplate<FollowingEntry>((item, _) => BuildRow(item), true)
            };
            listPanel.Children.Add(_list);

            _empty = new TextBlock
            {
                Text = "还没有关注任何作者\n可以在「任务中心」对已下载作品点「追更」，或在这里手动添加。",
                FontSize = 13,
                Foreground = new SolidColorBrush(MacTheme.Faint),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                LineHeight = 22,
                IsVisible = false
            };
            listPanel.Children.Add(_empty);

            Grid.SetRow(listPanel, 2);
            root.Children.Add(listPanel);
            Content = root;

            _store.Load();
            // 平台页签默认选中抖音；兼容旧数据（无 platform 字段 → douyin）
            ApplyPlatformTabStyles();
            Reload();
        }

        private void SwitchPlatform(string platform)
        {
            _platform = FollowingPlatform.Normalize(platform);
            ApplyPlatformTabStyles();
            Reload();
        }

        private void ApplyPlatformTabStyles()
        {
            foreach (var kv in _platformButtons)
            {
                var active = string.Equals(kv.Key, _platform, StringComparison.OrdinalIgnoreCase);
                kv.Value.Classes.Clear();
                kv.Value.Classes.Add(active ? "primary" : "secondary");
            }
        }

        private void Reload()
        {
            _items.Clear();
            foreach (var e in _store.Entries
                         .Where(x => string.Equals(x.PlatformKey, _platform, StringComparison.OrdinalIgnoreCase))
                         .OrderByDescending(x => x.AddedAt))
                _items.Add(e);

            var subscribed = _items.Count(x => x.Subscribed && !x.Paused);
            _summary.Text = $"{FollowingPlatform.DisplayName(_platform)} · 共 {_items.Count} 位 · 追更中 {subscribed} 位";
            _empty.IsVisible = _items.Count == 0;
        }

        private Control BuildRow(FollowingEntry entry)
        {
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = new GridLength(130) },
                    new ColumnDefinition { Width = new GridLength(90) },
                    new ColumnDefinition { Width = new GridLength(110) },
                    new ColumnDefinition { Width = GridLength.Auto }
                },
                ColumnSpacing = 10,
                Margin = new Thickness(12, 8)
            };

            // 昵称 + 备注
            var nameBox = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            nameBox.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(entry.Nickname) ? entry.SecUid : entry.Nickname,
                FontSize = 13,
                Foreground = new SolidColorBrush(MacTheme.Text),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            nameBox.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(entry.Note) ? entry.ProfileUrl : entry.Note,
                FontSize = 11,
                Foreground = new SolidColorBrush(MacTheme.Faint),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(nameBox, 0);
            grid.Children.Add(nameBox);

            // 抖音号
            var uid = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(entry.UniqueId) ? "-" : entry.UniqueId,
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.TextMuted),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(uid, 1);
            grid.Children.Add(uid);

            // 已追更数
            var count = new TextBlock
            {
                Text = "已追更 " + entry.DownloadedCount,
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.TextMuted),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(count, 2);
            grid.Children.Add(count);

            // 上次检查
            var last = new TextBlock
            {
                Text = entry.LastCheckText,
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.Faint),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(last, 3);
            grid.Children.Add(last);

            // 操作
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };

            var toggle = new Button
            {
                Classes = { entry.Subscribed && !entry.Paused ? "danger" : "secondary" },
                Content = entry.Subscribed && !entry.Paused ? "暂停" : "订阅",
                FontSize = 11,
                Padding = new Thickness(10, 3)
            };
            toggle.Click += (_, _) =>
            {
                var on = !(entry.Subscribed && !entry.Paused);
                _store.SetSubscribed(entry.PlatformKey, entry.SecUid, on);
                Reload();
            };
            actions.Children.Add(toggle);

            var note = new Button { Classes = { "secondary" }, Content = "备注", FontSize = 11, Padding = new Thickness(10, 3) };
            note.Click += (_, _) => EditNote(entry);
            actions.Children.Add(note);

            var copy = new Button { Classes = { "secondary" }, Content = "复制链接", FontSize = 11, Padding = new Thickness(10, 3) };
            copy.Click += (_, _) => MacShell.CopyToClipboard(entry.ProfileUrl);
            actions.Children.Add(copy);

            var del = new Button { Classes = { "danger" }, Content = "删除", FontSize = 11, Padding = new Thickness(10, 3) };
            del.Click += (_, _) =>
            {
                _store.Delete(entry.PlatformKey, entry.SecUid);
                Reload();
            };
            actions.Children.Add(del);

            Grid.SetColumn(actions, 4);
            grid.Children.Add(actions);

            return grid;
        }

        /// <summary>手动添加作者：输入主页链接或 sec_uid。</summary>
        private void AddManual()
        {
            var input = new TextBox { Watermark = "粘贴主页链接（抖音 / 小红书 / B 站）" };
            var nickname = new TextBox { Watermark = "昵称（可选）" };

            var dialog = new Window
            {
                Title = "手动添加作者",
                Width = 520,
                Height = 260,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(MacTheme.Bg),
                CanResize = false
            };

            var panel = new StackPanel { Spacing = 12, Margin = new Thickness(20) };
            panel.Children.Add(new TextBlock
            {
                Text = "输入博主主页链接（抖音 / 小红书 / B 站）",
                FontSize = 13,
                Foreground = new SolidColorBrush(MacTheme.Text)
            });
            panel.Children.Add(input);
            panel.Children.Add(nickname);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Classes = { "secondary" }, Content = "取消" };
            var ok = new Button { Classes = { "primary" }, Content = "添加" };
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            panel.Children.Add(buttons);

            dialog.Content = panel;

            cancel.Click += (_, _) => { dialog.Hide(); dialog.Close(); };
            ok.Click += (_, _) =>
            {
                var text = (input.Text ?? "").Trim();
                if (text.Length == 0) return;

                string platform, secUid, profileUrl;
                if (!FollowingPlatform.TryParseProfileInput(text, out platform, out secUid, out profileUrl)) return;

                _store.AddManual(new FollowingEntry
                {
                    Platform = platform,
                    SecUid = secUid,
                    Nickname = (nickname.Text ?? "").Trim(),
                    Subscribed = true,
                    Followed = true
                });
                _platform = platform;
                ApplyPlatformTabStyles();
                Reload();
                dialog.Hide();
                dialog.Close();
            };

            dialog.Show();
        }

        /// <summary>从主页链接或裸 sec_uid 里抽出 sec_uid。</summary>
        public static string ExtractSecUid(string text)
        {
            var t = (text ?? "").Trim();
            if (t.Length == 0) return "";

            var marker = "/user/";
            var idx = t.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                var rest = t.Substring(idx + marker.Length);
                var end = rest.IndexOfAny(new[] { '/', '?', '#' });
                if (end >= 0) rest = rest.Substring(0, end);
                return rest.Trim();
            }

            // 裸 sec_uid：抖音的 sec_uid 以 "MS4wLjABAAAA" 开头
            if (t.StartsWith("MS4wLjABAAAA", StringComparison.OrdinalIgnoreCase))
                return t;

            return "";
        }

        private void EditNote(FollowingEntry entry)
        {
            var input = new TextBox { Text = entry.Note ?? "", Watermark = "备注" };
            var dialog = new Window
            {
                Title = "编辑备注",
                Width = 420,
                Height = 200,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(MacTheme.Bg),
                CanResize = false
            };

            var panel = new StackPanel { Spacing = 12, Margin = new Thickness(20) };
            panel.Children.Add(input);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Classes = { "secondary" }, Content = "取消" };
            var ok = new Button { Classes = { "primary" }, Content = "保存" };
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            panel.Children.Add(buttons);
            dialog.Content = panel;

            cancel.Click += (_, _) => { dialog.Hide(); dialog.Close(); };
            ok.Click += (_, _) =>
            {
                _store.SetNote(entry.PlatformKey, entry.SecUid, (input.Text ?? "").Trim());
                Reload();
                dialog.Hide();
                dialog.Close();
            };

            dialog.Show();
        }

        /// <summary>导出订阅列表为 CSV（UTF-8 BOM，Excel 直接可读）。</summary>
        private void ExportCsv()
        {
            try
            {
                var dir = PlatformInfo.AppDataDir;
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, "following-export-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".csv");

                var sb = new StringBuilder();
                sb.AppendLine("平台,昵称,账号,备注,标识,已订阅,已暂停,已追更数,添加时间,主页链接");
                foreach (var e in _store.Entries)
                {
                    sb.AppendLine(string.Join(",", new[]
                    {
                        Csv(FollowingPlatform.DisplayName(e.PlatformKey)),
                        Csv(e.Nickname),
                        Csv(e.UniqueId),
                        Csv(e.Note),
                        Csv(e.SecUid),
                        e.Subscribed ? "是" : "否",
                        e.Paused ? "是" : "否",
                        e.DownloadedCount.ToString(CultureInfo.InvariantCulture),
                        e.AddedAt.ToString("yyyy-MM-dd HH:mm"),
                        Csv(e.ProfileUrl)
                    }));
                }
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));

                MacShell.OpenFolder(path);
            }
            catch (Exception ex)
            {
                _summary.Text = "导出失败：" + ex.Message;
            }
        }

        private static string Csv(string value)
        {
            var v = value ?? "";
            if (v.IndexOfAny(new[] { ',', '"', '\n' }) < 0) return v;
            return "\"" + v.Replace("\"", "\"\"") + "\"";
        }
    }
}
