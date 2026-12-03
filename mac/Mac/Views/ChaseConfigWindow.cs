using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VideoDownloader.UI;

namespace VideoDownloader.Mac.Views
{
    /// <summary>macOS 版追更配置：读取条数上限（0=不限）与下载画质。</summary>
    public sealed class MacChaseConfig
    {
        public int Limit { get; set; }
        public string Quality { get; set; } = "best";
    }

    /// <summary>
    /// 与 Windows 版 UiChaseConfigForm 对等的轻量配置弹层：
    /// 先选任务数量与画质，再开始后台读取作者主页。
    /// </summary>
    public sealed class ChaseConfigWindow : Window
    {
        private readonly ComboBox _count = new ComboBox { Height = 34 };
        private readonly ComboBox _quality = new ComboBox { Height = 34 };

        public ChaseConfigWindow(string author)
        {
            Title = L10n.T("chase.title");
            Width = 460;
            Height = 300;
            MinWidth = 420;
            MinHeight = 280;
            CanResize = false;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = new SolidColorBrush(MacTheme.Bg);

            var root = new StackPanel { Spacing = 12, Margin = new Thickness(22, 18, 22, 18) };

            root.Children.Add(new TextBlock
            {
                Text = string.Format(L10n.T("chase.author"), author),
                FontSize = 15,
                FontWeight = FontWeight.SemiBold,
                Foreground = new SolidColorBrush(MacTheme.Text)
            });
            root.Children.Add(new TextBlock
            {
                Text = L10n.T("chase.hint"),
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.TextMuted),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 18
            });

            root.Children.Add(new TextBlock
            {
                Text = L10n.T("chase.count"),
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.Text)
            });
            _count.ItemsSource = new[]
            {
                new ComboItem("5", "5"),
                new ComboItem("10", "10"),
                new ComboItem("20", "20"),
                new ComboItem("50", "50"),
                new ComboItem("100", "100"),
                new ComboItem(L10n.T("chase.all"), "0")
            };
            _count.SelectedIndex = 2; // 20
            root.Children.Add(_count);

            root.Children.Add(new TextBlock
            {
                Text = L10n.T("chase.quality"),
                FontSize = 12,
                Foreground = new SolidColorBrush(MacTheme.Text)
            });
            _quality.ItemsSource = new[]
            {
                new ComboItem(L10n.T("chase.q.origin"), "best"),
                new ComboItem("1280P", "1280"),
                new ComboItem("1080P", "1080"),
                new ComboItem("720P", "720")
            };
            _quality.SelectedIndex = 0;
            root.Children.Add(_quality);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0)
            };
            var cancel = new Button { Classes = { "secondary" }, Content = L10n.T("btn.cancel"), Width = 110 };
            var ok = new Button { Classes = { "primary" }, Content = L10n.T("btn.ok"), Width = 110 };
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            root.Children.Add(buttons);

            cancel.Click += (_, _) => Close(null);
            ok.Click += (_, _) => Close(Result);
            Content = root;
        }

        public MacChaseConfig Result
        {
            get
            {
                var limit = 0;
                if (_count.SelectedItem is ComboItem ci)
                    int.TryParse(ci.Tag, out limit);
                var quality = _quality.SelectedItem is ComboItem qi && !string.IsNullOrWhiteSpace(qi.Tag)
                    ? qi.Tag
                    : "best";
                return new MacChaseConfig { Limit = limit, Quality = quality };
            }
        }
    }
}
