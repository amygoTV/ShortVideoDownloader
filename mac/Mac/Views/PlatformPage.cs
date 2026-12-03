using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using VideoDownloader.Platform;
using VideoDownloader.Services;
using VideoDownloader.UI;
using Avalonia.Threading;

namespace VideoDownloader.Mac.Views
{
    /// <summary>
    /// 单平台登录卡（居中单卡）。
    ///
    /// 与 Windows 版 v1.3.2 定稿的登录卡结构一致：
    ///   品牌图标 + 平台名称 + 域名 + 登录状态 + 三栏统计 + 登录/刷新/退出 + 说明
    ///
    /// macOS 的登录路径与 Windows 不同（没有 WebView2）：
    ///   - 主路径：直接用 yt-dlp 的 --cookies-from-browser 读系统浏览器（Safari/Chrome/Firefox）
    ///   - 备选：导入 Netscape 格式 cookies.txt
    /// </summary>
    public class PlatformPage : UserControl
    {
        private readonly PlatformDef _def;
        private readonly TextBlock _statusText;
        private readonly Border _statCookie;
        private readonly Border _statSync;
        private readonly Border _statAccount;
        private readonly Button _loginButton;
        private readonly Button _logoutButton;
        private readonly Button _refreshButton;
        private readonly Button _importButton;
        private readonly ComboBox _browserBox;
        private readonly YtDlpService _service = new YtDlpService();

        public PlatformPage(PlatformDef def)
        {
            _def = def;

            var scroll = new ScrollViewer
            {
                Content = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(24)
                }
            };

            var card = new Border
            {
                Classes = { "card" },
                Width = 460
            };
            var panel = new StackPanel { Spacing = 14, HorizontalAlignment = HorizontalAlignment.Stretch };

            // ── 品牌区：图标 + 名称 + 域名 ──
            var brand = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center };
            var logo = new Border
            {
                Width = 76,
                Height = 76,
                CornerRadius = new CornerRadius(20),
                Background = new SolidColorBrush(def.Accent),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = BuildLogo()
            };
            brand.Children.Add(logo);
            brand.Children.Add(new TextBlock
            {
                Text = def.Name,
                FontSize = 20,
                FontWeight = Avalonia.Media.FontWeight.SemiBold,
                Foreground = new SolidColorBrush(MacTheme.Text),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            brand.Children.Add(new TextBlock
            {
                Text = def.Domain,
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.Faint),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            panel.Children.Add(brand);

            // ── 登录状态 ──
            _statusText = new TextBlock
            {
                Text = "未登录",
                FontSize = 13,
                Foreground = new SolidColorBrush(MacTheme.TextMuted),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            panel.Children.Add(_statusText);

            // ── 三栏统计 ──
            var stats = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
                },
                ColumnSpacing = 10
            };
            _statAccount = MakeStat("账号", "-");
            _statCookie = MakeStat("Cookie 数", "-");
            _statSync = MakeStat("最近同步", "-");
            Grid.SetColumn(_statAccount, 0);
            Grid.SetColumn(_statCookie, 1);
            Grid.SetColumn(_statSync, 2);
            stats.Children.Add(_statAccount);
            stats.Children.Add(_statCookie);
            stats.Children.Add(_statSync);
            panel.Children.Add(stats);

            // ── 浏览器选择 ──
            var browserRow = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = new GridLength(150) }
                },
                ColumnSpacing = 10
            };
            browserRow.Children.Add(new TextBlock
            {
                Text = "从哪个浏览器读取 Cookie",
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.TextMuted),
                VerticalAlignment = VerticalAlignment.Center
            });
            _browserBox = new ComboBox { Height = 34 };
            Grid.SetColumn(_browserBox, 1);
            browserRow.Children.Add(_browserBox);
            panel.Children.Add(browserRow);

            // ── 操作按钮 ──
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center };
            _loginButton = new Button { Classes = { "primary" }, Content = "登录" };
            _refreshButton = new Button { Classes = { "secondary" }, Content = "刷新 Cookie" };
            _importButton = new Button { Classes = { "secondary" }, Content = "导入 cookies.txt" };
            _logoutButton = new Button { Classes = { "danger" }, Content = "退出登录" };
            _loginButton.Click += async (_, _) => await LoginAsync();
            _refreshButton.Click += async (_, _) => await RefreshAsync();
            _importButton.Click += async (_, _) => await ImportCookiesAsync();
            _logoutButton.Click += (_, _) => Logout();
            actions.Children.Add(_loginButton);
            actions.Children.Add(_refreshButton);
            actions.Children.Add(_importButton);
            actions.Children.Add(_logoutButton);
            panel.Children.Add(actions);

            // ── 说明 ──
            panel.Children.Add(new TextBlock
            {
                Text = "macOS 上请先在系统浏览器（Safari / Chrome / Firefox）登录本平台，" +
                       "然后点「登录」由 yt-dlp 直接读取浏览器 Cookie；" +
                       "也可点「导入 cookies.txt」使用 Netscape 格式的 Cookie 文件。",
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.TextMuted),
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                LineHeight = 18
            });

            card.Child = panel;
            scroll.Content = card;
            Content = scroll;

            FillBrowserOptions();
            RefreshState();
        }

        /// <summary>填充可选的系统浏览器（yt-dlp --cookies-from-browser 取值）。</summary>
        private void FillBrowserOptions()
        {
            var items = CookieBrowsers.ForCurrentPlatform
                .Select(b => new ComboItem(CookieBrowsers.DisplayName(b), b))
                .ToList();
            _browserBox.ItemsSource = items;

            var saved = AppSettings.File.Get("Login", _def.Key + "-browser");
            var index = items.FindIndex(i => string.Equals(i.Tag, saved, StringComparison.OrdinalIgnoreCase));
            _browserBox.SelectedIndex = index >= 0 ? index : 0;
        }

        private string SelectedBrowser()
            => _browserBox?.SelectedItem is ComboItem item ? item.Tag : CookieBrowsers.Default;

        private Control BuildLogo()
        {
            var bmp = MacIcons.Load(_def.Icon, 40);
            if (bmp != null)
                return new Image { Source = bmp, Width = 40, Height = 40 };

            return new TextBlock
            {
                Text = _def.Name.Substring(0, 1),
                FontSize = 22,
                FontWeight = Avalonia.Media.FontWeight.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private Border MakeStat(string label, string value)
        {
            var box = new Border
            {
                Background = new SolidColorBrush(MacTheme.SurfaceAlt),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 8),
                Child = new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = label,
                            FontSize = 11,
                            Foreground = new SolidColorBrush(MacTheme.Faint),
                            HorizontalAlignment = HorizontalAlignment.Center
                        },
                        new TextBlock
                        {
                            Name = "v",
                            Text = value,
                            FontSize = 13,
                            Foreground = new SolidColorBrush(MacTheme.Text),
                            HorizontalAlignment = HorizontalAlignment.Center
                        }
                    }
                }
            };
            return box;
        }

        private void SetStat(Border card, string value)
        {
            void Apply()
            {
                if (card?.Child is StackPanel stack &&
                    stack.Children.Count > 1 &&
                    stack.Children[1] is TextBlock text)
                    text.Text = value;
            }
            if (Dispatcher.UIThread.CheckAccess()) Apply();
            else Dispatcher.UIThread.Post(Apply);
        }

        private void SetStat(TextBlock block, string value)
        {
            void Apply() { if (block != null) block.Text = value; }
            if (Dispatcher.UIThread.CheckAccess()) Apply();
            else Dispatcher.UIThread.Post(Apply);
        }

        private void RefreshState()
        {
            var logged = LoginStateStore.IsLoggedIn(_def.Key);
            SetStat(_statusText, logged ? "已登录" : "未登录");
            SetStat(_statAccount, logged ? "已绑定" : "-");

            int count = 0;
            try
            {
                var path = LoginStateStore.CookiePath(_def.Key);
                if (File.Exists(path)) count = CookieJar.ReadValidLines(path).Count;
            }
            catch { /* ignore */ }
            SetStat(_statCookie, logged ? count + " 条" : "-");

            var last = LoginStateStore.LastLogin(_def.Key);
            SetStat(_statSync, last.HasValue ? last.Value.ToString("MM-dd HH:mm") : "-");

            _logoutButton.IsEnabled = logged;
            _refreshButton.IsEnabled = logged;
        }

        /// <summary>登录：调用 yt-dlp 读取系统浏览器 Cookie 并落地到 cookies 目录。</summary>
        private async Task LoginAsync()
        {
            try
            {
                _loginButton.IsEnabled = false;
                _refreshButton.IsEnabled = false;
                SetStat(_statusText, "正在从 " + CookieBrowsers.DisplayName(SelectedBrowser()) + " 读取 Cookie...");

                var browser = SelectedBrowser();
                AppSettings.File.Set("Login", _def.Key + "-browser", browser);

                var dir = LoginStateStore.CookiesDir;
                Directory.CreateDirectory(dir);

                // yt-dlp 能把浏览器里的 Cookie 直接导出成 Netscape 格式
                var res = await _service.ExportBrowserCookiesAsync(dir, _def.Key, CancellationToken.None, browser);

                if (!res.Success)
                {
                    SetStat(_statusText, res.Message);
                    return;
                }

                LoginStateStore.Mark(_def.Key, res.Path);
                MergeAllCookies(dir);
                SetStat(_statusText, "已登录");
                RefreshState();
            }
            catch (Exception ex)
            {
                SetStat(_statusText, "登录失败：" + ex.Message);
            }
            finally
            {
                _loginButton.IsEnabled = true;
                _refreshButton.IsEnabled = true;
            }
        }

        private async Task RefreshAsync()
        {
            try
            {
                _refreshButton.IsEnabled = false;
                SetStat(_statusText, "正在刷新 Cookie...");
                var browser = SelectedBrowser();
                AppSettings.File.Set("Login", _def.Key + "-browser", browser);

                var res = await _service.ExportBrowserCookiesAsync(
                    LoginStateStore.CookiesDir, _def.Key, CancellationToken.None, browser);
                if (res.Success)
                {
                    LoginStateStore.Mark(_def.Key, res.Path);
                    MergeAllCookies(LoginStateStore.CookiesDir);
                    SetStat(_statusText, "已刷新");
                }
                else
                {
                    SetStat(_statusText, "刷新失败：" + res.Message);
                }
            }
            catch (Exception ex)
            {
                SetStat(_statusText, "刷新失败：" + ex.Message);
            }
            finally
            {
                _refreshButton.IsEnabled = true;
                RefreshState();
            }
        }

        /// <summary>合并所有平台 Cookie 到全局 all-cookies.txt。</summary>
        private static void MergeAllCookies(string dir)
        {
            try
            {
                CookieJar.MergeCookieFiles(
                    Directory.GetFiles(dir, "*-cookies.txt"),
                    Path.Combine(dir, "all-cookies.txt"));
            }
            catch { /* ignore */ }
        }

        /// <summary>备选登录路径：导入 Netscape 格式的 cookies.txt，只保留本平台域名。</summary>
        private async Task ImportCookiesAsync()
        {
            var window = VisualRoot as Window;
            if (window == null) return;

            try
            {
                var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "选择 cookies.txt",
                    AllowMultiple = false,
                    FileTypeFilter = new[]
                    {
                        new FilePickerFileType("Netscape Cookie 文件")
                        {
                            Patterns = new[] { "*.txt", "*.cookies" }
                        },
                        FilePickerFileTypes.All
                    }
                });
                if (files == null || files.Count == 0) return;

                var source = files[0].TryGetLocalPath();
                if (string.IsNullOrWhiteSpace(source)) return;

                var dir = LoginStateStore.CookiesDir;
                Directory.CreateDirectory(dir);
                var dest = LoginStateStore.CookiePath(_def.Key);
                var kept = CookieJar.FilterByDomains(source, dest, CookieJar.DomainsFor(_def.Key));
                if (kept <= 0)
                {
                    try { if (File.Exists(dest)) File.Delete(dest); } catch { /* ignore */ }
                    SetStat(_statusText, "文件里没有找到本平台的登录 Cookie");
                    return;
                }

                LoginStateStore.Mark(_def.Key, dest);
                MergeAllCookies(dir);
                SetStat(_statusText, "已导入 " + kept + " 条 Cookie");
                RefreshState();
            }
            catch (Exception ex)
            {
                SetStat(_statusText, "导入失败：" + ex.Message);
            }
        }

        private void Logout()
        {
            LoginStateStore.Clear(_def.Key);
            try
            {
                var dir = LoginStateStore.CookiesDir;
                var path = LoginStateStore.CookiePath(_def.Key);
                if (File.Exists(path)) File.Delete(path);
                MergeAllCookies(dir);
            }
            catch { /* ignore */ }
            SetStat(_statusText, "已退出登录");
            RefreshState();
        }
    }
}
