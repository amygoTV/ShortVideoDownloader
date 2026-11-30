using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using VideoDownloader.Services;
using VideoDownloader.UI;

namespace VideoDownloader;

public sealed partial class UiMainForm
{
    /// <summary>
    /// 实现各平台/管理页面。平台页提供：平台标识、说明、登录入口、
    /// 以及“粘贴链接回首页下载”的引导（复用已验证的业务逻辑，不重复造轮子）。
    /// </summary>
    private partial void CreatePlatformPage(NavDef def)
    {
        var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Abyss, Padding = new Padding(24, 20, 24, 20), Tag = "bg" };
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Abyss, Tag = "bg" };

        // 用普通 Panel 纵向堆叠（Dock=Top，后加的在上），宽度自适应，避免折行裁剪
        var stack = new Panel { Dock = DockStyle.Top, AutoSize = true, BackColor = Theme.Abyss, Padding = new Padding(0), Tag = "bg" };

        // ── 页头：大图标 + 标题 + 副标题 ──
        var header = new Panel { Height = 96, Dock = DockStyle.Top, BackColor = Theme.Elevated, Margin = new Padding(0, 0, 0, 16), Tag = "elevated" };
        var iconBox = new PlatformBadge(def.Text, def.Icon, def.Accent)
        {
            Location = new Point(20, 20), Size = new Size(56, 56)
        };
        var title = new Label
        {
            Text = def.Text, Location = new Point(92, 18), AutoSize = true,
            Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontDisplay, FontStyle.Bold),
            ForeColor = Theme.Text
        };
        var subtitle = new Label
        {
            Text = SubtitleFor(def.Key), Location = new Point(92, 52), AutoSize = true,
            Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall), ForeColor = Theme.TextMuted
        };
        header.Controls.AddRange(new Control[] { iconBox, title, subtitle });

        // 登录状态标签（平台页显示）
        if (IsPlatform(def.Key))
        {
            var loginLabel = new Label
            {
                Text = "  ● 未登录", AutoSize = true,
                Location = new Point(92, 72),
                Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall, FontStyle.Bold),
                ForeColor = Theme.TextMuted
            };
            header.Controls.Add(loginLabel);
            _pageLoginLabels[def.Key] = loginLabel;
        }
        PaintCardBorder(header);

        // ── 功能说明卡片 ──
        Panel featureCard;
        var featureBody = MakeCard(FeatureTitleFor(def.Key), 0, 150, out featureCard);
        var featureText = new Label
        {
            Text = FeaturesFor(def.Key), Dock = DockStyle.Fill,
            Font = new Font("Microsoft YaHei UI", 10F), ForeColor = Theme.Text,
            Padding = new Padding(16, 8, 16, 8)
        };
        featureBody.Controls.Add(featureText);

        // 平台页：加登录入口 + 下载引导
        if (IsPlatformPage(def.Key))
        {
            Panel actionCard;
            var actionBody = MakeCard("快速开始", 0, 172, out actionCard);
            // 用流式布局替代硬编码坐标：窗口变窄时按钮自动换行，不会错位
            var btnRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top, Height = 46, FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true, BackColor = Theme.Surface, Padding = new Padding(18, 10, 18, 0)
            };
            var loginBtn = FlatButton.Primary("登录获取 Cookie", "lock");
            loginBtn.Width = 170;
            loginBtn.Height = Theme.Metrics.ControlHeight;
            loginBtn.Margin = new Padding(0, 0, 12, 0);
            loginBtn.Click += PlatformLogin_Click;
            _pageLoginButtons[def.Key] = loginBtn;
            var openBtn = FlatButton.Secondary("下载引导", "download");
            openBtn.Width = 140;
            openBtn.Height = Theme.Metrics.ControlHeight;
            openBtn.Margin = new Padding(0, 0, 12, 0);
            openBtn.Click += (_, _) => ShowPage("home", L10n.T("nav.home"));
            btnRow.Controls.Add(loginBtn);
            btnRow.Controls.Add(openBtn);

            var hint = new Label
            {
                Text = "登录后在首页粘贴该平台的链接即可下载； Cookie 会自动应用到下载。",
                Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(18, 6, 18, 0),
                ForeColor = Theme.TextMuted, Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall)
            };
            // Dock=Top 后加者靠上：body 内先加 hint(Dock=Bottom) 再加 btnRow(Dock=Top)
            actionBody.Controls.Add(hint);
            actionBody.Controls.Add(btnRow);
            // stack 内后加者靠上：按 action→feature→header 添加，使 header 显示在最上
            stack.Controls.Add(actionCard);
        }
        else if (def.Key == "settings")
        {
            // 设置页：展示快捷键说明（Douzy global-shortcut 对等能力）。
            // 用卡片 + 行标签展示，而非弹窗，符合整体信息层级。
            Panel shortcutCard;
            var shortcutBody = MakeCard("快捷键", 0, 260, out shortcutCard);
            var names = new[]
            {
                ("paste", "从剪贴板添加链接"), ("start", "开始下载"),
                ("cancel", "取消当前任务"), ("theme", "切换明暗主题"),
                ("language", "切换语言"), ("folder", "打开保存目录")
            };
            // 更新检查卡片：启用开关 + GitHub 仓库输入 + 立即检查。
            // 仓库已内置默认值（amygoTV/ShortVideoDownloader），默认开启，开箱即用；
            // 用户可改成自己的仓库，或关掉开关彻底不再发起网络请求。
            Panel updateCard;
            var updateBody = MakeCard("版本与更新", 0, 150, out updateCard);
            var updateEnable = new ThemedCheck
            {
                Text = "启动时检查更新", Width = 140,
                Checked = VideoDownloader.Services.UpdateChecker.Enabled
            };
            updateEnable.CheckedChanged += (_, _) =>
                VideoDownloader.Services.UpdateChecker.Enabled = updateEnable.Checked;
            var repoInput = new ThemedInput
            {
                Text = VideoDownloader.Services.UpdateChecker.Repository,
                Placeholder = VideoDownloader.Services.UpdateChecker.DefaultRepository, Width = 220
            };
            var repoLabel = new Label
            {
                Text = "仓库", AutoSize = true, ForeColor = Theme.TextMuted,
                Margin = new Padding(14, 9, 6, 0)
            };
            var checkNow = FlatButton.Secondary("立即检查", "refresh");
            checkNow.Width = 116;
            checkNow.Margin = new Padding(14, 0, 0, 0);
            checkNow.Click += (_, _) =>
            {
                var repo = repoInput.Text.Trim();
                // 填回内置默认值等价于"恢复默认"，避免脏值影响后续检查
                VideoDownloader.Services.UpdateChecker.Repository =
                    string.Equals(repo, VideoDownloader.Services.UpdateChecker.DefaultRepository, StringComparison.OrdinalIgnoreCase)
                        ? "" : repo;
                VideoDownloader.Services.UpdateChecker.Enabled = true;
                updateEnable.Checked = true;
                VideoDownloader.Services.UpdateChecker.LastCheck = "";
                _ = CheckUpdateNowAsync();
            };
            var changelogButton = FlatButton.Secondary("更新日志", "history");
            changelogButton.Width = 106;
            changelogButton.Margin = new Padding(8, 0, 0, 0);
            changelogButton.Click += (_, _) =>
            {
                MdiShell.Open(new UiChangelogForm());
            };
            var updateRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top, Height = 44, FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false, BackColor = Theme.Surface, Padding = new Padding(18, 8, 0, 0)
            };
            updateRow.Controls.Add(updateEnable);
            updateRow.Controls.Add(repoLabel);
            updateRow.Controls.Add(repoInput);
            updateRow.Controls.Add(checkNow);
            updateRow.Controls.Add(changelogButton);
            var versionLabel = new Label
            {
                Text = $"当前版本 {VideoDownloader.Services.AppVersion.Display} ({VideoDownloader.Services.AppVersion.Released})" +
                       $"  ·  全局 Cookie {VideoDownloader.Services.BrowserSession.GlobalCookieCount()} 条（一次登录，全窗口生效）",
                Dock = DockStyle.Bottom, Height = 28, ForeColor = Theme.TextMuted,
                Padding = new Padding(18, 6, 0, 0)
            };
            updateBody.Controls.Add(versionLabel);
            updateBody.Controls.Add(updateRow);
            stack.Controls.Add(updateCard);

            for (var i = names.Length - 1; i >= 0; i--)
            {
                var row = new Panel
                {
                    Dock = DockStyle.Top, Height = 34, BackColor = Theme.Surface
                };
                var desc = new Label
                {
                    Text = names[i].Item2, Dock = DockStyle.Left, Width = 240,
                    ForeColor = Theme.Text, Padding = new Padding(18, 9, 0, 0)
                };
                var key = new Label
                {
                    Text = VideoDownloader.Services.Shortcuts.Format(
                        VideoDownloader.Services.Shortcuts.Load(names[i].Item1)),
                    Dock = DockStyle.Right, Width = 160, TextAlign = ContentAlignment.MiddleRight,
                    ForeColor = Theme.AccentText, Font = new Font("Consolas", 10F, FontStyle.Bold),
                    Padding = new Padding(0, 0, 20, 0)
                };
                row.Controls.Add(key);
                row.Controls.Add(desc);
                // Dock=Top 后加者靠上：倒序添加使第一行在最上
                shortcutBody.Controls.Add(row);
            }
            stack.Controls.Add(shortcutCard);
        }
        else if (IsManagedListPage(def.Key))
        {
            // 任务中心 / 收藏与喜欢 / 订阅关注：接入 Douzy 同源运行逻辑
            Panel actionCard;
            var actionBody = MakeCard("操作", 0, 172, out actionCard);
            var btnRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top, Height = 46, FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true, BackColor = Theme.Surface, Padding = new Padding(18, 10, 18, 0)
            };
            var primary = FlatButton.Primary(ActionButtonText(def.Key), "refresh");
            primary.Width = 176;
            primary.Height = Theme.Metrics.ControlHeight;
            primary.Margin = new Padding(0, 0, 12, 0);
            primary.Click += (_, _) => RunManagedList(def.Key);
            var openHome = FlatButton.Secondary("回首页下载", "download");
            openHome.Width = 130;
            openHome.Height = Theme.Metrics.ControlHeight;
            openHome.Margin = new Padding(0, 0, 12, 0);
            openHome.Click += (_, _) => ShowPage("home", L10n.T("nav.home"));
            btnRow.Controls.Add(primary);
            btnRow.Controls.Add(openHome);

            // 收藏页：列表类型选择器（喜欢 / 收藏 / 合集）。
            // 复用 ThemedCombo，深色/浅色下均无原生白边。
            if (def.Key == "favorites")
            {
                var tabLabel = new Label
                {
                    Text = "列表类型", AutoSize = true, ForeColor = Theme.Text,
                    Margin = new Padding(16, 9, 6, 0)
                };
                _favoriteTabCombo = new ThemedCombo { Width = 132 };
                _favoriteTabCombo.SetOptions(new[]
                {
                    new ComboOption("喜欢", "like"),
                    new ComboOption("收藏", "collect"),
                    new ComboOption("合集", "mix")
                }, "like");
                btnRow.Controls.Add(tabLabel);
                btnRow.Controls.Add(_favoriteTabCombo);
            }

            var hint = new Label
            {
                Text = ManagedListHint(def.Key), Dock = DockStyle.Bottom, Height = 46,
                Padding = new Padding(18, 6, 18, 0),
                ForeColor = Theme.TextMuted, Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall)
            };
            actionBody.Controls.Add(hint);
            actionBody.Controls.Add(btnRow);
            stack.Controls.Add(actionCard);

            // 任务中心：统计概览 + 队列明细表格 + 行操作。
            // 与首页队列共享同一个 _queueBinding 数据源，状态实时同步。
            if (def.Key == "tasks")
            {
                // 作者档案：已下载过的抖音作者头像，便于识别并追更下载。
                Panel authorCard;
                var authorBody = MakeCard("作者档案（已下载抖音作者）", 0, 132, out authorCard);
                _taskAuthorPanel = new FlowLayoutPanel
                {
                    Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight,
                    WrapContents = true, AutoScroll = false, BackColor = Theme.Surface,
                    Padding = new Padding(14, 8, 14, 8)
                };
                authorBody.Controls.Add(_taskAuthorPanel);
                stack.Controls.Add(authorCard);

                Panel taskCard;
                var taskBody = MakeCard("队列明细（实时）", 0, 300, out taskCard);

                _taskStatsLabel = new Label
                {
                    Dock = DockStyle.Top, Height = 34, Padding = new Padding(18, 8, 0, 0),
                    Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontBody, FontStyle.Bold),
                    ForeColor = Theme.AccentText, Text = "任务统计：加载中..."
                };
                _taskSubLabel = new Label
                {
                    Dock = DockStyle.Top, Height = 26, Padding = new Padding(18, 4, 0, 0),
                    Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall),
                    ForeColor = Theme.TextMuted, Text = "订阅追更：加载中..."
                };

                _taskGrid = new DataGridView
                {
                    Dock = DockStyle.Fill, AutoGenerateColumns = false, AllowUserToAddRows = false,
                    AllowUserToDeleteRows = false, ReadOnly = true,
                    SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                    BackgroundColor = Theme.Surface, BorderStyle = BorderStyle.None,
                    RowHeadersVisible = false, Font = Theme.FontUi, ColumnHeadersHeight = 32,
                    RowTemplate = { Height = 30 }, EnableHeadersVisualStyles = false
                };
                _taskGrid.Columns.Add(new DataGridViewTextBoxColumn
                {
                    HeaderText = "标题", DataPropertyName = "DisplayTitle",
                    AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, ReadOnly = true
                });
                _taskGrid.Columns.Add(new DataGridViewTextBoxColumn
                {
                    HeaderText = "平台", DataPropertyName = "Platform", Width = 80, ReadOnly = true
                });
                _taskGrid.Columns.Add(new DataGridViewTextBoxColumn
                {
                    HeaderText = "状态", DataPropertyName = "Status", Width = 120, ReadOnly = true
                });
                _taskGrid.Columns.Add(new DataGridViewTextBoxColumn
                {
                    HeaderText = "进度", DataPropertyName = "ProgressText", Width = 130, ReadOnly = true
                });
                _taskGrid.Columns.Add(new DataGridViewTextBoxColumn
                {
                    HeaderText = "失败原因", DataPropertyName = "Error", Width = 200, ReadOnly = true
                });
                _taskGrid.DataSource = _queueBinding;
                _taskGrid.CellPainting += TaskGrid_CellPainting;
                _taskGrid.CellDoubleClick += (_, _) =>
                {
                    // 双击失败项：定位到首页队列以便重试
                    if (_taskGrid.CurrentRow?.DataBoundItem is Models.DownloadItem)
                        ShowPage("home", L10n.T("nav.home"));
                };
                SkinGrid(_taskGrid);

                // 行操作按钮：取消 / 重试 / 打开保存目录
                var taskActions = new FlowLayoutPanel
                {
                    Dock = DockStyle.Bottom, Height = 52, FlowDirection = FlowDirection.LeftToRight,
                    WrapContents = false, BackColor = Theme.Surface, Padding = new Padding(14, 10, 0, 0)
                };
                var cancelTask = FlatButton.Secondary("取消所选", "cancel");
                cancelTask.Width = 110; cancelTask.Margin = new Padding(0, 0, 8, 0);
                cancelTask.Click += (_, _) => Cancel_Click(null, EventArgs.Empty);
                var retryTask = FlatButton.Primary("重下所选", "refresh");
                retryTask.Width = 110; retryTask.Margin = new Padding(0, 0, 8, 0);
                retryTask.Click += (_, _) =>
                {
                    if (_taskGrid?.CurrentRow?.DataBoundItem is Models.DownloadItem ti) RedownloadItem(ti);
                    else MessageBox.Show(this, "请先在下方表格选中一条任务。", "提示");
                };
                var openDir = FlatButton.Secondary("打开目录", "folder");
                openDir.Width = 110;
                openDir.Click += (_, _) => OpenFolder_Click(null, EventArgs.Empty);
                taskActions.Controls.Add(cancelTask);
                taskActions.Controls.Add(retryTask);
                taskActions.Controls.Add(openDir);

                taskBody.Controls.Add(taskActions);
                taskBody.Controls.Add(_taskGrid);
                taskBody.Controls.Add(_taskSubLabel);
                taskBody.Controls.Add(_taskStatsLabel);
                stack.Controls.Add(taskCard);
            }
        }
        stack.Controls.Add(featureCard);
        stack.Controls.Add(header);

        scroll.Controls.Add(stack);
        page.Controls.Add(scroll);
        _pages[def.Key] = page;
        _contentPanel.Controls.Add(page);
        page.SendToBack(); // 首页在最前
    }

    /// <summary>刷新任务中心：统计概览 + 订阅追更摘要 + 表格数据。</summary>
    private void RefreshTaskCenter()
    {
        if (_taskGrid == null) return;
        var items = _queue.ToList();
        var waiting = items.Count(i => i.Status.StartsWith("等待", StringComparison.Ordinal));
        var running = items.Count(i => i.Status.Contains("下载") || i.Status.Contains("解析") || i.Status.Contains("读取"));
        var done = items.Count(i => i.Status.Contains("完成") || i.Status.Contains("成功") || i.Status.Contains("跳过"));
        var failed = items.Count(i => i.Status.Contains("失败") || i.Status.Contains("错误") || i.Status.Contains("取消"));
        if (_taskStatsLabel != null)
            _taskStatsLabel.Text = $"任务统计：共 {items.Count} 条  ·  等待 {waiting}  ·  进行中 {running}  ·  已完成 {done}  ·  失败/取消 {failed}";

        if (_taskSubLabel != null)
        {
            var store = new FollowingStore();
            store.Load();
            var subs = store.Entries.Where(e => e.Subscribed).ToList();
            var active = subs.Count(e => !e.Paused);
            _taskSubLabel.Text = $"订阅追更：已订阅 {subs.Count} 位  ·  启用 {active} 位  ·  " +
                                 (LoginStateStore.IsLoggedIn("douyin") ? "抖音已登录" : "抖音未登录（追更需登录）");
        }

        RefreshTaskAuthors();
        _queueBinding.ResetBindings(false);
        _taskGrid.Refresh();
    }

    /// <summary>任务档案：按抖音作者 sec_uid 去重展示头像与已下载条数。</summary>
    private void RefreshTaskAuthors()
    {
        if (_taskAuthorPanel == null) return;
        _taskAuthorPanel.Controls.Clear();
        var authors = _history.Entries
            .Where(e => e.Platform == "douyin")
            .GroupBy(e => string.IsNullOrWhiteSpace(e.AuthorSecUid) ? e.Author : e.AuthorSecUid,
                      StringComparer.OrdinalIgnoreCase)
            .Select(g => new
            {
                Key = g.Key,
                Name = g.First().Author,
                Avatar = g.First().AuthorAvatar,
                Count = g.Count()
            })
            .Where(a => !string.IsNullOrWhiteSpace(a.Key))
            .OrderByDescending(a => a.Count)
            .Take(40)
            .ToList();

        if (authors.Count == 0)
        {
            _taskAuthorPanel.Controls.Add(new Label
            {
                Text = "  暂无已下载的抖音作者。下载完成后，作者头像会显示在这里。",
                ForeColor = Theme.TextMuted, AutoSize = true, Padding = new Padding(6, 12, 0, 0)
            });
            return;
        }

        foreach (var author in authors)
        {
            var card = new Panel
            {
                Size = new Size(164, 72), BackColor = Theme.SurfaceAlt,
                Margin = new Padding(0, 0, 8, 4)
            };
            var pic = new PictureBox
            {
                Location = new Point(8, 8), Size = new Size(52, 52),
                SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent,
                Image = AuthorAvatarCache.Placeholder(author.Name)
            };
            var name = new Label
            {
                Location = new Point(66, 12), Size = new Size(92, 22),
                Text = author.Name, ForeColor = Theme.Text,
                Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontBody, FontStyle.Bold)
            };
            var count = new Label
            {
                Location = new Point(66, 38), Size = new Size(92, 22),
                Text = $"已下载 {author.Count} 条", ForeColor = Theme.TextMuted,
                Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall)
            };
            card.Controls.Add(pic);
            card.Controls.Add(name);
            card.Controls.Add(count);
            _taskAuthorPanel.Controls.Add(card);
            _ = LoadAvatarAsync(pic, author.Key, author.Avatar, author.Name);
        }
    }

    private static async Task LoadAvatarAsync(PictureBox box, string key, string url, string name)
    {
        var image = await AuthorAvatarCache.GetAsync(key, url, name);
        if (box == null || box.IsDisposed || image == null) return;
        if (box.InvokeRequired) box.BeginInvoke(new Action(() => box.Image = image));
        else box.Image = image;
    }

    /// <summary>任务中心进度列：画进度条（net48 用 CellPainting）。</summary>
    private void TaskGrid_CellPainting(object sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
        var grid = (DataGridView)sender;
        if (grid.Columns[e.ColumnIndex].DataPropertyName != "ProgressText") return;

        e.Paint(e.CellBounds, DataGridViewPaintParts.All & ~DataGridViewPaintParts.ContentForeground);
        double pct = 0;
        if (e.Value != null) double.TryParse(e.Value.ToString().Replace("%", ""), out pct);
        pct = Math.Min(Math.Max(pct, 0), 100);
        var bar = new Rectangle(e.CellBounds.X + 6, e.CellBounds.Y + (e.CellBounds.Height - 12) / 2,
            e.CellBounds.Width - 12, 12);
        UiPaint.FillRoundRect(e.Graphics, bar, 4, Theme.SurfaceAlt);
        if (pct > 0)
            UiPaint.FillRoundRect(e.Graphics,
                new Rectangle(bar.X, bar.Y, Math.Max(3, (int)(bar.Width * pct / 100)), bar.Height),
                4, Theme.Cyan);
        TextRenderer.DrawText(e.Graphics, $"{pct:0}%", Theme.FontUi, bar,
            Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        e.Handled = true;
    }

    private static bool IsPlatformPage(string key)
        => key == "douyin" || key == "xiaohongshu" || key == "bilibili" || key == "youtube" ||
           key == "x" || key == "tiktok" || key == "telegram";

    private static bool IsManagedListPage(string key)
        => key == "tasks" || key == "favorites" || key == "following";

    private static string ActionButtonText(string key)
        => key == "tasks" ? "刷新任务状态"
         : key == "favorites" ? "读取喜欢 / 收藏"
         : "打开订阅管理";

    private static string ManagedListHint(string key)
        => key == "tasks" ? "实时显示队列进度、状态与失败明细，并提供取消 / 重试 / 打开目录。"
         : key == "favorites" ? "打开抖音“喜欢/收藏”页，页面内签名通道读取作品并加入队列。"
         : "同步关注列表、订阅博主、备注与增量追更（对齐 Douzy subscriptions）。";

    /// <summary>
    /// 任务中心：刷新任务视图；订阅关注：打开订阅管理窗口；
    /// 收藏/喜欢：复用抖音主页读取器，页面内 fetch 获取签名（与 Douzy page-bridge 同源）。
    /// </summary>
    private async void RunManagedList(string key)
    {
        if (key == "tasks")
        {
            RefreshTaskCenter();
            return;
        }

        if (key == "following")
        {
            MdiShell.Open(new UiFollowingManagerForm(), manager =>
            {
                // MDI 子窗口关闭后把追更得到的新作品加入下载队列并排重
                var added = 0;
                foreach (var entry in manager.NewItems)
                {
                    if (IsDuplicate(entry.Url, entry.Id)) continue;
                    _queue.Add(ToItem(entry));
                    added++;
                }
                if (added > 0)
                {
                    Log($"订阅追更：新增 {added} 条到下载队列");
                    StatusText.Text = $"订阅追更新增 {added} 条";
                    RefreshGrids();
                }
            });
            return;
        }

        if (_busy)
        {
            MessageBox.Show(this, "当前有任务正在执行，请稍后再试。", "提示");
            return;
        }
        if (!VideoDownloader.Services.LoginStateStore.IsLoggedIn("douyin"))
        {
            var answer = MessageBox.Show(this,
                "读取喜欢 / 收藏需要先登录抖音。现在打开登录窗口吗？\n（登录一次后 Cookie 全软件生效，无需重复登录）", "需要登录",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;
            ShowLoginDialog("douyin");
            if (!VideoDownloader.Services.LoginStateStore.IsLoggedIn("douyin")) return;
            // 登录成功：直接继续读取，不要求用户再点一次按钮
        }

        var targetUrl = "https://www.douyin.com/user/self?showTab=like";
        if (key == "favorites")
        {
            // 按页面选择的列表类型拼接 showTab：
            // like=喜欢 / collect=收藏 / mix=合集。三者都由页面内签名通道捕获。
            var tab = _favoriteTabCombo?.SelectedTag ?? "like";
            targetUrl = "https://www.douyin.com/user/self?showTab=" +
                (tab == "collect" ? "collect" : tab == "mix" ? "mix" : "like");
        }
        else
        {
            targetUrl = "https://www.douyin.com/user/self?showTab=follow";
        }

        SetBusy(true, "读取列表...");
        try
        {
            // 后台读取：WebView2 隐藏运行，抓取过程实时推送到 MDI 日志窗口。
            var reader = new UiDouyinProfileForm(
                targetUrl, ParseMaxItems(),
                FromCheck.Checked ? FromDate.Value : (DateTime?)null,
                ToCheck.Checked ? ToDate.Value : (DateTime?)null,
                KeywordBox.Text.Trim())
            {
                Headless = true,
                AutoStart = false,
                ShowInTaskbar = false
            };
            var logForm = MdiShell.Open(new UiLiveLogForm("读取列表", reader.RequestStop));
            var done = new TaskCompletionSource<bool>();
            reader.LogLine += line => logForm.Append(line);
            reader.Completed += async (_, _) =>
            {
                try { await reader.FinishHeadlessAsync(); } catch { /* ignore */ }
                var added = 0;
                foreach (var entry in reader.Items)
                {
                    if (IsDuplicate(entry.Url, entry.Id)) continue;
                    _queue.Add(ToItem(entry));
                    added++;
                }
                var summary = $"共 {reader.Items.Count} 条，新增 {added} 条";
                logForm.Append("[完成] " + summary);
                logForm.MarkFinished(summary);
                BeginInvoke(new Action(() => { RefreshGrids(); reader.Close(); }));
                Log("列表读取完成：" + summary);
                StatusText.Text = $"新增 {added} 条到下载队列";
                done.TrySetResult(true);
            };
            await reader.StartAsync();
            await done.Task;
        }
        catch (Exception ex)
        {
            Log("读取列表失败：" + ex.Message);
            MessageBox.Show(this, ex.Message, "读取失败");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void PlatformLogin_Click(object sender, EventArgs e)
    {
        // 复用统一登录入口：预选当前平台，导出后按实际所选平台回写状态
        ShowLoginDialog(_currentPage);
    }

    private static string SubtitleFor(string key)
    {
        switch (key)
        {
            case "douyin": return "无水印视频 / 图集 / 音乐  ·  内置浏览器解析";
            case "bilibili": return "B 站视频 / 合集  ·  支持高清画质";
            case "youtube": return "YouTube 视频 / Shorts / 字幕 / MP3";
            case "x": return "X (Twitter) 媒体  ·  需登录";
            case "tiktok": return "TikTok 视频  ·  内置浏览器解析";
            case "telegram": return "Telegram 频道 / 群组媒体";
            case "tasks": return "查看下载任务、进度与失败明细";
            case "favorites": return "收藏夹与喜欢的作品";
            case "following": return "关注的博主更新自动下载";
            case "settings": return "下载、网络与外观设置";
            default: return "粘贴链接，开始下载";
        }
    }

    private static string FeatureTitleFor(string key)
        => key == "home" ? "关于首页" : "功能说明";

    private static string FeaturesFor(string key)
    {
        switch (key)
        {
            case "douyin":
                return "• 单条 / 批量链接解析，内置浏览器绕过风控\n• 作者主页作品列表、收藏与喜欢\n• 最高画质 / 1080P / 720P / 仅音频 MP3\n• 断点续传：中断后从已下载部分继续";
            case "xiaohongshu":
                return "• 笔记 / 视频链接解析与下载\n• 扫码登录 Cookie 全局复用，避免重复登录\n• 内置浏览器可见即可解析\n• 由 yt-dlp 提供解析与下载能力";
            case "bilibili":
                return "• 视频、合集、UP 主主页批量下载\n• 1080P 高清（需登录 Cookie）\n• 按发布时间 / 标题关键词筛选\n• 由 yt-dlp 提供解析与下载能力";
            case "youtube":
                return "• 视频 / Shorts / 播放列表下载\n• 字幕与 MP3 音频提取\n• YouTube 账号登录后解锁受限内容\n• 由 yt-dlp 提供解析与下载能力（需 yt-dlp 插件支持）";
            case "x":
                return "• Post 媒体下载、批量链接队列\n• X 账号登录后下载受限内容\n• 由 yt-dlp 提供下载能力（依赖第三方插件）";
            case "tiktok":
                return "• TikTok 视频解析与下载\n• 内置浏览器绕过访问限制\n• 可配置代理（见设置）";
            case "telegram":
                return "• 频道 / 群组媒体下载\n• 扫码登录 Telegram 账号\n• 由 yt-dlp 提供解析与下载能力";
            case "tasks":
                return "• 首页底部的下载队列即为实时任务视图\n• 每条视频独立进度条，可取消 / 重新下载\n• 历史记录页保留已完成的作品，支持一键重下";
            case "favorites":
                return "• 抖音收藏夹 / 喜欢的作品列表读取需登录\n• 登录后在首页选择“作者主页”模式读取\n• Cookie 由“登录获取 Cookie”窗口自动导出";
            case "following":
                return "• 读取关注列表中博主的最新作品\n• 与历史记录排重，仅下载新增内容\n• 复用页面签名通道，与收藏/喜欢同源";
            case "settings":
                return "• 保存目录：在首页底部设置，自动记忆\n• Cookie 源：浏览器 / cookies.txt / 登录获取\n• 工具（yt-dlp、ffmpeg）首次运行自动下载";
            default:
                return "• 粘贴单条链接或多条链接开始下载\n• 支持抖音、B站、YouTube、X 等平台\n• 画质筛选、标题关键词、发布时间过滤";
        }
    }

    /// <summary>
    /// 创建一张带标题栏的卡片，返回内容容器供调用方填充。
    /// 关键：标题栏与内容体必须用独立容器隔开，否则调用方后加的 Dock=Top 控件
    /// 会抢到标题栏上方（WinForms 中 Dock=Top 后加者更靠上），造成图文错位。
    /// </summary>
    private static Panel MakeCard(string title, int width, int height, out Panel card)
    {
        card = new Panel
        {
            Height = height, Dock = DockStyle.Top, BackColor = Theme.Surface,
            Margin = new Padding(0, 0, 0, 14), Padding = new Padding(0), Tag = "surface"
        };
        if (width > 0) card.Width = width;
        PaintCardBorder(card);

        var titleBar = new Label
        {
            Text = "  " + title, Dock = DockStyle.Top, Height = 38,
            Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontBody, FontStyle.Bold),
            ForeColor = Theme.AccentText, BackColor = Theme.SurfaceAlt, Tag = "surfacealt"
        };
        var body = new Panel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Surface, Tag = "surface",
            Padding = new Padding(0, 6, 0, 6)
        };
        // Dock=Top 后加者靠上：先加 body，再加 titleBar，标题栏才在顶部。
        card.Controls.Add(body);
        card.Controls.Add(titleBar);
        return body;
    }

    private static void PaintCardBorder(Panel card)
    {
        card.Paint += (_, e) =>
        {
            var r = new Rectangle(0, 0, card.Width - 1, card.Height - 1);
            UiPaint.DrawRoundRect(e.Graphics, r, Theme.Metrics.RadiusCard, Theme.Border, 1F);
        };
    }

    /// <summary>平台大图标徽章（自绘品牌色圆角块 + 公开平台图标）。</summary>
    private sealed class PlatformBadge : Control
    {
        private readonly string _glyph;
        private readonly string _iconKey;
        private readonly Color _accent;
        public PlatformBadge(string text, string icon, Color accent)
        {
            _accent = accent;
            _iconKey = icon;
            _glyph = icon == "douyin" ? "抖" : icon == "bili" ? "B" : icon == "youtube" ? "▶"
                : icon == "x" ? "X" : icon == "tiktok" ? "♪" : icon == "telegram" ? "✈"
                : string.IsNullOrEmpty(text) ? "?" : text.Substring(0, 1);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = NavRoundRect(new Rectangle(0, 0, Width - 1, Height - 1), 12))
            using (var brush = new SolidBrush(_accent))
                g.FillPath(brush, path);

            // 优先使用公开平台图标（与侧边导航视觉一致），无图标时回退字形
            var platformIcon = PlatformIcons.Get(_iconKey, 30);
            if (platformIcon != null)
            {
                g.DrawImage(platformIcon,
                    new Rectangle((Width - 30) / 2, (Height - 30) / 2, 30, 30));
            }
            else
            {
                using (var font = new Font("Microsoft YaHei UI", 20F, FontStyle.Bold))
                using (var fore = new SolidBrush(Color.White))
                {
                    var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString(_glyph, font, fore, new RectangleF(0, 0, Width, Height), sf);
                }
            }
        }
        private static GraphicsPath NavRoundRect(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            var d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
