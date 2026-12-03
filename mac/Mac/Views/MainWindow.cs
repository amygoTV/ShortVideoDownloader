using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using VideoDownloader.Services;
using VideoDownloader.UI;
using Avalonia.Threading;

namespace VideoDownloader.Mac.Views
{
    /// <summary>侧栏导航项定义。</summary>
    public sealed class NavItem
    {
        public string Key;
        public string Text;
        public string Icon;      // 平台图标资源短 key
        public Color Accent;
        public string Group;     // 工作区 / 平台 / 管理
        public bool IsPlatform;
    }

    /// <summary>
    /// macOS 版主窗口。
    ///
    /// 布局与 Windows 版对齐（v1.3.3 定稿）：
    ///   左侧固定导航栏（200px）—— 完整延伸到窗口底部
    ///   右侧内容区 —— 页面宿主 + 底部共享日志栏
    ///
    /// 铁律：日志栏挂在内容区内部，**绝不横跨侧边栏**。
    /// Avalonia 的布局没有 WinForms 的 Dock 顺序坑，但同样要让日志栏与页面
    /// 成为内容区的兄弟节点，而不是把日志栏放进页面宿主里。
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly ObservableCollection<NavItem> _navItems = new ObservableCollection<NavItem>();
        private readonly Dictionary<string, Control> _pages = new Dictionary<string, Control>();
        private readonly Dictionary<string, Button> _navButtons = new Dictionary<string, Button>();
        private Panel _pagesHost;
        private Panel _logDock;
        private TextBox _logBox;
        private Button _logClear;
        private Button _langButton;

        public MainWindow()
        {
            InitializeComponent();
            BuildNav();
            BuildPages();
            ShowPage("home");
            ApplyLanguage();

            // 侧栏按钮的模板要等控件真正渲染后才实例化，
            // 所以窗口显示出来后要再同步一次高亮状态。
            Opened += (_, _) => ShowPage(_currentPage);
        }

        private string _currentPage = "home";

        private void InitializeComponent()
        {
            Title = "短视频下载器";
            Width = 1180;
            Height = 880;
            MinWidth = 1060;
            MinHeight = 900;
            Background = new SolidColorBrush(MacTheme.Bg);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var root = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(MacTheme.Metrics.SidebarWidth) },
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
                }
            };

            // ── 左侧导航栏（完整延伸到窗口底部） ──
            var sidebar = new Border
            {
                Background = new SolidColorBrush(MacTheme.Elevated),
                BorderBrush = new SolidColorBrush(MacTheme.Border),
                BorderThickness = new Thickness(0, 0, 1, 0),
                Child = BuildSidebar()
            };
            Grid.SetColumn(sidebar, 0);
            root.Children.Add(sidebar);

            // ── 右侧内容区：页面宿主(Fill) + 日志栏(Bottom) ──
            var contentGrid = new Grid
            {
                RowDefinitions = new RowDefinitions
                {
                    new RowDefinition { Height = new GridLength(1, GridUnitType.Star) },
                    new RowDefinition { Height = new GridLength(140) }
                }
            };

            _pagesHost = new Panel { Background = new SolidColorBrush(MacTheme.Bg) };
            Grid.SetRow(_pagesHost, 0);
            contentGrid.Children.Add(_pagesHost);

            _logDock = BuildLogDock();
            Grid.SetRow(_logDock, 1);
            contentGrid.Children.Add(_logDock);

            Grid.SetColumn(contentGrid, 1);
            root.Children.Add(contentGrid);

            Content = root;
        }

        // ─────────────────────────────────────────────────────────
        //  侧栏
        // ─────────────────────────────────────────────────────────
        private Control BuildSidebar()
        {
            var panel = new StackPanel { Margin = new Thickness(0, 14, 0, 0), Spacing = 2 };

            // 品牌区
            var brand = new StackPanel { Margin = new Thickness(18, 0, 18, 18), Spacing = 2 };
            brand.Children.Add(new TextBlock
            {
                Text = "短视频下载器",
                FontSize = 15,
                FontWeight = Avalonia.Media.FontWeight.SemiBold,
                Foreground = new SolidColorBrush(MacTheme.Text)
            });
            brand.Children.Add(new TextBlock
            {
                Text = "ShortVideoDownloader",
                FontSize = 11,
                Foreground = new SolidColorBrush(MacTheme.Faint)
            });
            panel.Children.Add(brand);

            var list = new ListBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                ItemsSource = _navItems
            };
            list.ItemTemplate = new FuncDataTemplate<NavItem>((item, _) =>
            {
                var btn = new Button
                {
                    Classes = { "nav" },
                    Height = MacTheme.Metrics.NavHeight,
                    Margin = new Thickness(8, 1, 8, 1),
                    Content = BuildNavRow(item)
                };
                btn.Click += (_, _) => ShowPage(item.Key);
                _navButtons[item.Key] = btn;
                return btn;
            }, true);
            list.ItemsPanel = new FuncTemplate<Panel>(BuildNavPanel);
            panel.Children.Add(list);

            // 底部：设置
            var settings = new Button
            {
                Classes = { "nav" },
                Height = MacTheme.Metrics.NavHeight,
                Margin = new Thickness(8, 8, 8, 8),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = new TextBlock
                {
                    Text = "设置",
                    FontSize = 13,
                    Foreground = new SolidColorBrush(MacTheme.TextMuted)
                }
            };
            settings.Click += (_, _) => ShowPage("settings");
            _navButtons["settings"] = settings;
            panel.Children.Add(settings);

            // 状态文字（贴在侧栏底部，与 Windows 版一致）
            panel.Children.Add(new TextBlock
            {
                Text = "v" + AppVersion.Version,
                Margin = new Thickness(18, 4, 0, 12),
                FontSize = 11,
                Foreground = new SolidColorBrush(MacTheme.Faint)
            });

            return new ScrollViewer
            {
                Content = panel,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
            };
        }

        /// <summary>
        /// 导航列表项的排版：分组标题 + 图标 + 文字。
        /// 用 StackPanel 手工排版，避免 ItemsPanel 模板的分组难题。
        /// </summary>
        private static Panel BuildNavPanel()
        {
            return new StackPanel { Spacing = 2 };
        }

        private Control BuildNavRow(NavItem item)
        {
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(28) },
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
                },
                Height = MacTheme.Metrics.NavHeight
            };

            // 图标块
            var iconWrap = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(item.Accent),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = BuildPlatformIcon(item)
            };
            Grid.SetColumn(iconWrap, 0);
            row.Children.Add(iconWrap);

            var text = new TextBlock
            {
                Text = item.Text,
                FontSize = 13,
                Foreground = new SolidColorBrush(MacTheme.TextMuted),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            Grid.SetColumn(text, 1);
            row.Children.Add(text);

            return row;
        }

        /// <summary>平台图标：优先用嵌入的 PNG 资源，取不到时退回首字母色块。</summary>
        private Control BuildPlatformIcon(NavItem item)
        {
            var bitmap = MacIcons.Load(item.Icon, 16);
            if (bitmap != null)
                return new Image { Source = bitmap, Width = 16, Height = 16 };

            return new TextBlock
            {
                Text = string.IsNullOrEmpty(item.Text) ? "?" : item.Text.Substring(0, 1),
                FontSize = 11,
                FontWeight = Avalonia.Media.FontWeight.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        // ─────────────────────────────────────────────────────────
        //  页面
        // ─────────────────────────────────────────────────────────
        private void BuildNav()
        {
            _navItems.Clear();
            _navItems.Add(new NavItem { Key = "home", Text = "首页", Icon = "home", Accent = MacTheme.Cyan, Group = "工作区" });
            _navItems.Add(new NavItem { Key = "tasks", Text = "任务中心", Icon = "tasks", Accent = MacTheme.Violet, Group = "工作区" });
            _navItems.Add(new NavItem { Key = "following", Text = "关注与追更", Icon = "following", Accent = MacTheme.Cyan, Group = "工作区" });

            foreach (var p in MacIcons.Platforms)
                _navItems.Add(new NavItem
                {
                    Key = p.Key,
                    Text = p.Name,
                    Icon = p.Icon,
                    Accent = p.Accent,
                    Group = "平台",
                    IsPlatform = true
                });
        }

        private void BuildPages()
        {
            var home = new HomePage();
            _pages["home"] = home;
            _pages["tasks"] = new TasksPage(home.Enqueue, AppendLog);
            _pages["following"] = new FollowingPage();
            _pages["settings"] = new SettingsPage();
            foreach (var p in MacIcons.Platforms)
                _pages[p.Key] = new PlatformPage(p);

            foreach (var kv in _pages)
            {
                kv.Value.Opacity = 0;
                _pagesHost.Children.Add(kv.Value);
            }
        }

        private void ShowPage(string key)
        {
            if (!_pages.TryGetValue(key, out var page)) return;
            _currentPage = key;

            foreach (var kv in _pages)
            {
                if (kv.Value == page)
                {
                    kv.Value.Opacity = 1;
                    kv.Value.IsVisible = true;
                }
                else
                {
                    kv.Value.Opacity = 0;
                    kv.Value.IsVisible = false;
                }
            }
            page.IsVisible = true;

            // 侧栏高亮当前页（"selected" 类对应 App.axaml 里的 Button.nav.selected 样式）
            foreach (var kv in _navButtons)
            {
                if (kv.Value == null) continue;
                if (string.Equals(kv.Key, key, StringComparison.Ordinal))
                    kv.Value.Classes.Set("selected", true);
                else
                    kv.Value.Classes.Set("selected", false);
            }
        }

        // ─────────────────────────────────────────────────────────
        //  全局日志栏（只占内容区，不跨侧边栏）
        // ─────────────────────────────────────────────────────────
        private Panel BuildLogDock()
        {
            var panel = new Panel
            {
                Background = new SolidColorBrush(MacTheme.Elevated),
                Margin = new Thickness(0)
            };

            var header = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = new GridLength(80) },
                    new ColumnDefinition { Width = new GridLength(90) }
                },
                Margin = new Thickness(12, 8, 12, 4)
            };

            header.Children.Add(new TextBlock
            {
                Text = "运行日志",
                FontSize = 12,
                FontWeight = Avalonia.Media.FontWeight.SemiBold,
                Foreground = new SolidColorBrush(MacTheme.TextMuted),
                VerticalAlignment = VerticalAlignment.Center
            });

            _logClear = new Button
            {
                Classes = { "secondary" },
                Content = "清空",
                FontSize = 12,
                Padding = new Thickness(10, 4),
                HorizontalAlignment = HorizontalAlignment.Right
            };
            _logClear.Click += (_, _) => { if (_logBox != null) _logBox.Text = ""; };
            Grid.SetColumn(_logClear, 1);
            header.Children.Add(_logClear);

            _langButton = new Button
            {
                Classes = { "secondary" },
                Content = "语言",
                FontSize = 12,
                Padding = new Thickness(10, 4),
                HorizontalAlignment = HorizontalAlignment.Right
            };
            _langButton.Click += (_, _) => CycleLanguage();
            Grid.SetColumn(_langButton, 2);
            header.Children.Add(_langButton);
            panel.Children.Add(header);

            _logBox = new TextBox
            {
                Background = new SolidColorBrush(MacTheme.Abyss),
                Foreground = new SolidColorBrush(MacTheme.LogText),
                BorderThickness = new Thickness(0),
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = Avalonia.Media.TextWrapping.NoWrap,
                FontFamily = new FontFamily("Menlo, Consolas, monospace"),
                FontSize = 11,
                Margin = new Thickness(12, 0, 12, 10),
                VerticalAlignment = VerticalAlignment.Stretch
            };
            panel.Children.Add(_logBox);

            return panel;
        }

        /// <summary>追加一行日志（全局共享，所有页面可见）。</summary>
        public void AppendLog(string message)
        {
            void Append()
            {
                if (_logBox == null) return;
                _logBox.Text += $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}";
            }

            if (Dispatcher.UIThread.CheckAccess()) Append();
            else Dispatcher.UIThread.Post(Append);
        }

        private void CycleLanguage()
        {
            var next = (L10n.CurrentIndex + 1) % L10n.Codes.Length;
            L10n.SetByIndex(next);
            L10n.Save();
            ApplyLanguage();
            AppendLog("LANGUAGE " + L10n.Current);
        }

        private void ApplyLanguage()
        {
            Title = L10n.T("app.title");
            if (_langButton != null)
                _langButton.Content = L10n.T("lang.switch");
        }
    }
}
