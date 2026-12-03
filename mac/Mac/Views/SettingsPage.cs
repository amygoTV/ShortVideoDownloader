using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using VideoDownloader.Platform;
using VideoDownloader.Services;
using VideoDownloader.UI;

namespace VideoDownloader.Mac.Views
{
    /// <summary>
    /// 设置页。
    ///
    /// 与 Windows 版对等：下载目录、画质、Cookie 源、关键词与条数、日期范围、
    /// 自动更新、工具目录与准备工具、关于。
    ///
    /// 所有设置都写进同一个 settings.ini（核心层 AppSettings），
    /// macOS 用 PortableIniStore，文件格式与 Windows 的原生 INI 完全一致。
    /// </summary>
    public class SettingsPage : UserControl
    {
        private TextBox _folderBox;
        private ComboBox _qualityBox;
        private ComboBox _cookieBox;
        private TextBox _cookieFileBox;
        private TextBox _keywordBox;
        private NumericUpDown _maxItemsBox;
        private CheckBox _fromEnabled;
        private CheckBox _toEnabled;
        private DatePicker _fromDate;
        private DatePicker _toDate;
        private CheckBox _updateEnabled;
        private TextBox _repoBox;
        private TextBlock _status;
        private TextBlock _aboutText;
        private Button _saveButton;

        public SettingsPage()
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

            var scroll = new ScrollViewer { VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
            var panel = new StackPanel { Spacing = 14, MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Stretch };
            scroll.Content = panel;

            panel.Children.Add(BuildTitle());
            panel.Children.Add(BuildDownloadCard());
            panel.Children.Add(BuildRangeCard());
            panel.Children.Add(BuildUpdateCard());
            panel.Children.Add(BuildToolsCard());
            panel.Children.Add(BuildAboutCard());

            var footer = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = GridLength.Auto }
                },
                ColumnSpacing = 12
            };
            _status = new TextBlock
            {
                Text = "",
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.TextMuted),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap
            };
            Grid.SetColumn(_status, 0);
            footer.Children.Add(_status);

            _saveButton = new Button { Classes = { "primary" }, Content = "保存设置", Width = 120 };
            _saveButton.Click += (_, _) => Save();
            Grid.SetColumn(_saveButton, 1);
            footer.Children.Add(_saveButton);

            panel.Children.Add(footer);

            root.Children.Add(scroll);
            Content = root;

            Load();
        }

        // ─────────────────────────────────────────────────────────
        //  卡片
        // ─────────────────────────────────────────────────────────
        private static Control BuildTitle()
        {
            return new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock
                    {
                        Text = "设置",
                        FontSize = 16,
                        FontWeight = Avalonia.Media.FontWeight.SemiBold,
                        Foreground = new SolidColorBrush(MacTheme.Text)
                    },
                    new TextBlock
                    {
                        Text = "所有设置保存在 " + AppSettings.DefaultSettingsPath,
                        FontSize = 11,
                        Foreground = new SolidColorBrush(MacTheme.Faint)
                    }
                }
            };
        }

        private Control BuildDownloadCard()
        {
            var panel = new StackPanel { Spacing = 10 };

            // 保存目录
            var folderRow = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(120) },
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = new GridLength(90) }
                },
                ColumnSpacing = 10
            };
            folderRow.Children.Add(Label("保存目录"));
            _folderBox = new TextBox { Height = 34 };
            Grid.SetColumn(_folderBox, 1);
            folderRow.Children.Add(_folderBox);
            var pick = new Button { Classes = { "secondary" }, Content = "选择目录", Height = 34 };
            pick.Click += (_, _) =>
            {
                var p = MacFolderPicker.Pick();
                if (!string.IsNullOrEmpty(p)) _folderBox.Text = p;
            };
            Grid.SetColumn(pick, 2);
            folderRow.Children.Add(pick);
            panel.Children.Add(folderRow);

            // 画质 + Cookie 源
            var row2 = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(120) },
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = new GridLength(120) },
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
                },
                ColumnSpacing = 10
            };
            row2.Children.Add(Label("默认画质"));
            _qualityBox = new ComboBox { Height = 34 };
            Grid.SetColumn(_qualityBox, 1);
            row2.Children.Add(_qualityBox);
            var cookieLabel = Label("Cookie 源");
            Grid.SetColumn(cookieLabel, 2);
            row2.Children.Add(cookieLabel);
            _cookieBox = new ComboBox { Height = 34 };
            Grid.SetColumn(_cookieBox, 3);
            row2.Children.Add(_cookieBox);
            panel.Children.Add(row2);

            // cookies.txt 路径
            var row3 = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(120) },
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
                },
                ColumnSpacing = 10
            };
            row3.Children.Add(Label("cookies.txt"));
            _cookieFileBox = new TextBox { Height = 34, Watermark = "可选：Netscape 格式 Cookie 文件路径" };
            Grid.SetColumn(_cookieFileBox, 1);
            row3.Children.Add(_cookieFileBox);
            panel.Children.Add(row3);

            // 关键词 + 最大条数
            var row4 = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(120) },
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = new GridLength(90) },
                    new ColumnDefinition { Width = new GridLength(120) }
                },
                ColumnSpacing = 10
            };
            row4.Children.Add(Label("关键词"));
            _keywordBox = new TextBox { Height = 34 };
            Grid.SetColumn(_keywordBox, 1);
            row4.Children.Add(_keywordBox);
            var maxLabel = Label("最大条数");
            Grid.SetColumn(maxLabel, 2);
            row4.Children.Add(maxLabel);
            _maxItemsBox = new NumericUpDown { Height = 34, Minimum = 1, Maximum = 10000, Increment = 10 };
            Grid.SetColumn(_maxItemsBox, 3);
            row4.Children.Add(_maxItemsBox);
            panel.Children.Add(row4);

            return Card("下载设置", panel);
        }

        private Control BuildRangeCard()
        {
            var panel = new StackPanel { Spacing = 10 };

            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(120) },
                    new ColumnDefinition { Width = GridLength.Auto },
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = GridLength.Auto },
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
                },
                ColumnSpacing = 10
            };
            row.Children.Add(Label("日期范围"));
            _fromEnabled = new CheckBox { Content = "起始", VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(_fromEnabled, 1);
            row.Children.Add(_fromEnabled);
            _fromDate = new DatePicker { Height = 34 };
            Grid.SetColumn(_fromDate, 2);
            row.Children.Add(_fromDate);
            _toEnabled = new CheckBox { Content = "截止", VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(_toEnabled, 3);
            row.Children.Add(_toEnabled);
            _toDate = new DatePicker { Height = 34 };
            Grid.SetColumn(_toDate, 4);
            row.Children.Add(_toDate);
            panel.Children.Add(row);

            panel.Children.Add(new TextBlock
            {
                Text = "不勾选表示不限。启用后只抓取该日期区间内发布的作品。",
                FontSize = 11,
                Foreground = new SolidColorBrush(MacTheme.Faint)
            });

            return Card("时间过滤", panel);
        }

        private Control BuildUpdateCard()
        {
            var panel = new StackPanel { Spacing = 10 };

            _updateEnabled = new CheckBox { Content = "启动时自动检查更新" };
            panel.Children.Add(_updateEnabled);

            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(120) },
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
                },
                ColumnSpacing = 10
            };
            row.Children.Add(Label("更新仓库"));
            _repoBox = new TextBox { Height = 34, Watermark = UpdateChecker.DefaultRepository };
            Grid.SetColumn(_repoBox, 1);
            row.Children.Add(_repoBox);
            panel.Children.Add(row);

            panel.Children.Add(new TextBlock
            {
                Text = "留空则使用默认仓库 " + UpdateChecker.DefaultRepository +
                       "。macOS 版会自动匹配 -macos- 资产。",
                FontSize = 11,
                Foreground = new SolidColorBrush(MacTheme.Faint)
            });

            return Card("更新", panel);
        }

        private Control BuildToolsCard()
        {
            var panel = new StackPanel { Spacing = 10 };

            var tools = new ToolBootstrapper();
            panel.Children.Add(new TextBlock
            {
                Text = "工具目录：" + tools.ToolsDir,
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.TextMuted)
            });
            panel.Children.Add(new TextBlock
            {
                Text = "yt-dlp：" + (File.Exists(tools.YtDlpPath) ? "已就绪" : "未下载") +
                       " · ffmpeg：" + (File.Exists(tools.FfmpegPath) ? "已就绪" : "未下载"),
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.TextMuted)
            });

            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var prepare = new Button { Classes = { "secondary" }, Content = "下载 / 修复工具" };
            prepare.Click += async (_, _) => await PrepareToolsAsync();
            var check = new Button { Classes = { "secondary" }, Content = "检查更新" };
            check.Click += async (_, _) => await CheckUpdateAsync();
            row.Children.Add(prepare);
            row.Children.Add(check);
            panel.Children.Add(row);

            return Card("工具", panel);
        }

        private Control BuildAboutCard()
        {
            var panel = new StackPanel { Spacing = 6 };
            _aboutText = new TextBlock
            {
                Text = "",
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.TextMuted),
                LineHeight = 20
            };
            panel.Children.Add(_aboutText);
            return Card("关于", panel);
        }

        private static Control Card(string title, Control body)
        {
            var panel = new StackPanel { Spacing = 10 };
            panel.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 13,
                FontWeight = Avalonia.Media.FontWeight.SemiBold,
                Foreground = new SolidColorBrush(MacTheme.Text)
            });
            panel.Children.Add(body);

            return new Border
            {
                Classes = { "card" },
                Child = panel
            };
        }

        private static TextBlock Label(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.TextMuted),
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        // ─────────────────────────────────────────────────────────
        //  载入 / 保存
        // ─────────────────────────────────────────────────────────
        private void Load()
        {
            _folderBox.Text = AppSettings.SaveFolder;

            _qualityBox.ItemsSource = new[]
            {
                new ComboItem("最高画质", "best"),
                new ComboItem("1080P", "1080"),
                new ComboItem("720P", "720"),
                new ComboItem("仅音频 (MP3)", "audio")
            };
            SelectByTag(_qualityBox, AppSettings.Quality);

            _cookieBox.ItemsSource = new[]
            {
                new ComboItem("不读取 Cookie", "none"),
                new ComboItem("从 Safari 读取", "safari"),
                new ComboItem("从 Chrome 读取", "chrome"),
                new ComboItem("从 Firefox 读取", "firefox"),
                new ComboItem("cookies.txt 文件", "file")
            };
            SelectByTag(_cookieBox, AppSettings.CookieSource);

            _cookieFileBox.Text = AppSettings.CookieFile;
            _keywordBox.Text = AppSettings.Keyword;
            _maxItemsBox.Value = Math.Max(1, AppSettings.MaxItems);

            _fromEnabled.IsChecked = AppSettings.FromEnabled;
            _toEnabled.IsChecked = AppSettings.ToEnabled;
            _fromDate.SelectedDate = AppSettings.FromDate;
            _toDate.SelectedDate = AppSettings.ToDate;

            _updateEnabled.IsChecked = UpdateChecker.Enabled;
            _repoBox.Text = UpdateChecker.Repository;

            _aboutText.Text =
                "短视频下载器 ShortVideoDownloader v" + AppVersion.Version +
                "\n" + MacShell.DescribeRuntime() +
                "\n配置目录：" + PlatformInfo.AppDataDir +
                "\n更新仓库：" + UpdateChecker.Repository;
        }

        private static void SelectByTag(ComboBox box, string tag)
        {
            var items = box.ItemsSource as ComboItem[];
            if (items == null) return;
            var index = Array.FindIndex(items, i => string.Equals(i.Tag, tag, StringComparison.OrdinalIgnoreCase));
            box.SelectedIndex = index >= 0 ? index : 0;
        }

        private void Save()
        {
            try
            {
                AppSettings.SaveFolder = (_folderBox.Text ?? "").Trim();
                AppSettings.Quality = SelectedTag(_qualityBox);
                AppSettings.CookieSource = SelectedTag(_cookieBox);
                AppSettings.CookieFile = (_cookieFileBox.Text ?? "").Trim();
                AppSettings.Keyword = (_keywordBox.Text ?? "").Trim();
                AppSettings.MaxItems = (int)(_maxItemsBox.Value ?? 100);

                AppSettings.FromEnabled = _fromEnabled.IsChecked == true;
                AppSettings.ToEnabled = _toEnabled.IsChecked == true;
                if (_fromDate.SelectedDate.HasValue) AppSettings.FromDate = _fromDate.SelectedDate.Value.Date;
                if (_toDate.SelectedDate.HasValue) AppSettings.ToDate = _toDate.SelectedDate.Value.Date;

                UpdateChecker.Enabled = _updateEnabled.IsChecked == true;
                UpdateChecker.Repository = (_repoBox.Text ?? "").Trim();

                SetStatus("设置已保存");
            }
            catch (Exception ex)
            {
                SetStatus("保存失败：" + ex.Message);
            }
        }

        private async Task PrepareToolsAsync()
        {
            SetStatus("正在准备 yt-dlp / ffmpeg ...");
            try
            {
                var service = new YtDlpService();
                await service.EnsureToolsAsync(new Progress<string>(m => SetStatus(m)), CancellationToken.None);
                SetStatus("工具已就绪");
            }
            catch (Exception ex)
            {
                SetStatus("工具准备失败：" + ex.Message);
            }
        }

        private async Task CheckUpdateAsync()
        {
            SetStatus("正在检查更新 ...");
            try
            {
                var res = await UpdateChecker.CheckAsync(CancellationToken.None, true);
                if (res.Available)
                    SetStatus("发现新版本 " + res.LatestVersion + "：" + res.ReleaseUrl);
                else if (!string.IsNullOrEmpty(res.Error))
                    SetStatus("检查失败：" + res.Error);
                else
                    SetStatus("已是最新版本 v" + AppVersion.Version);
            }
            catch (Exception ex)
            {
                SetStatus("检查失败：" + ex.Message);
            }
        }

        private void SetStatus(string text)
        {
            void Apply() { if (_status != null) _status.Text = text; }
            if (Dispatcher.UIThread.CheckAccess()) Apply();
            else Dispatcher.UIThread.Post(Apply);
        }

        private static string SelectedTag(ComboBox box)
            => box?.SelectedItem is ComboItem item ? item.Tag : "";
    }
}
