using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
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
        // 原型对齐：7 个平台页＝一张居中单平台登录卡，不再堆通用说明/快捷卡。
        if (IsPlatformPage(def.Key))
        {
            BuildPlatformLoginPage(def);
            return;
        }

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
        BindText(title, () => def.Text);
        var subtitle = new Label
        {
            Text = SubtitleFor(def.Key), Location = new Point(92, 52), AutoSize = true,
            Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall), ForeColor = Theme.TextMuted
        };
        BindText(subtitle, () => SubtitleFor(def.Key));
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
            BindText(loginLabel, () => "  ● " + LoginStatusText(def.Key));
            header.Controls.Add(loginLabel);
            _pageLoginLabels[def.Key] = loginLabel;
        }
        PaintCardBorder(header);

        // ── 功能说明卡片 ──
        Panel featureCard;
        var featureBody = MakeCard(FeatureTitleKeyFor(def.Key), 0, 150, out featureCard);
        var featureText = new Label
        {
            Text = FeaturesFor(def.Key), Dock = DockStyle.Fill,
            Font = new Font("Microsoft YaHei UI", 10F), ForeColor = Theme.Text,
            Padding = new Padding(16, 8, 16, 8)
        };
        BindText(featureText, () => FeaturesFor(def.Key));
        featureBody.Controls.Add(featureText);

        // 平台页：加登录入口 + 下载引导
        if (IsPlatformPage(def.Key))
        {
            Panel actionCard;
            var actionBody = MakeCard("page.quick", 0, 172, out actionCard);
            // 用流式布局替代硬编码坐标：窗口变窄时按钮自动换行，不会错位
            var btnRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top, Height = 46, FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true, BackColor = Theme.Surface, Padding = new Padding(18, 10, 18, 0)
            };
            var loginBtn = FlatButton.Primary(L10n.T("btn.login"), "lock");
            BindText(loginBtn, () => LoginStateStore.IsLoggedIn(def.Key) ? L10n.T("login.loggedIn") : L10n.T("btn.login"));
            loginBtn.Width = 170;
            loginBtn.Height = Theme.Metrics.ControlHeight;
            loginBtn.Margin = new Padding(0, 0, 12, 0);
            loginBtn.Click += PlatformLogin_Click;
            _pageLoginButtons[def.Key] = loginBtn;
            var openBtn = FlatButton.Secondary(L10n.T("page.downloadGuide"), "download");
            BindText(openBtn, () => L10n.T("page.downloadGuide"));
            openBtn.Width = 140;
            openBtn.Height = Theme.Metrics.ControlHeight;
            openBtn.Margin = new Padding(0, 0, 12, 0);
            openBtn.Click += (_, _) => ShowPage("home", L10n.T("nav.home"));
            btnRow.Controls.Add(loginBtn);
            btnRow.Controls.Add(openBtn);

            var hint = new Label
            {
                Text = L10n.T("page.loginHint"),
                Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(18, 6, 18, 0),
                ForeColor = Theme.TextMuted, Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall)
            };
            BindText(hint, () => L10n.T("page.loginHint"));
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
            var shortcutBody = MakeCard("card.shortcuts", 0, 260, out shortcutCard);
            var names = new[]
            {
                ("paste", "shortcut.paste"), ("start", "shortcut.start"),
                ("cancel", "shortcut.cancel"), ("theme", "shortcut.theme"),
                ("language", "shortcut.language"), ("folder", "shortcut.folder")
            };
            // 更新检查卡片：启用开关 + GitHub 仓库输入 + 立即检查。
            // 仓库已内置默认值（amygoTV/ShortVideoDownloader），默认开启，开箱即用；
            // 用户可改成自己的仓库，或关掉开关彻底不再发起网络请求。
            Panel updateCard;
            var updateBody = MakeCard("card.versionUpdate", 0, 150, out updateCard);
            var updateEnable = new ThemedCheck
            {
                Text = L10n.T("settings.checkUpdate"), Width = 140,
                Checked = VideoDownloader.Services.UpdateChecker.Enabled
            };
            BindText(updateEnable, () => L10n.T("settings.checkUpdate"));
            updateEnable.CheckedChanged += (_, _) =>
                VideoDownloader.Services.UpdateChecker.Enabled = updateEnable.Checked;
            var repoInput = new ThemedInput
            {
                Text = VideoDownloader.Services.UpdateChecker.Repository,
                Placeholder = VideoDownloader.Services.UpdateChecker.DefaultRepository, Width = 220
            };
            var repoLabel = new Label
            {
                Text = L10n.T("settings.repo"), AutoSize = true, ForeColor = Theme.TextMuted,
                Margin = new Padding(14, 9, 6, 0)
            };
            BindText(repoLabel, () => L10n.T("settings.repo"));
            var checkNow = FlatButton.Secondary(L10n.T("settings.checkNow"), "refresh");
            BindText(checkNow, () => L10n.T("settings.checkNow"));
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
            var changelogButton = FlatButton.Secondary(L10n.T("settings.changelog"), "history");
            BindText(changelogButton, () => L10n.T("settings.changelog"));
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
                Text = VersionInfoText(),
                Dock = DockStyle.Bottom, Height = 28, ForeColor = Theme.TextMuted,
                Padding = new Padding(18, 6, 0, 0)
            };
            BindText(versionLabel, VersionInfoText);
            updateBody.Controls.Add(versionLabel);
            updateBody.Controls.Add(updateRow);
            stack.Controls.Add(updateCard);

            for (var i = names.Length - 1; i >= 0; i--)
            {
                var row = new Panel
                {
                    Dock = DockStyle.Top, Height = 34, BackColor = Theme.Surface
                };
                var descKey = names[i].Item2;
                var desc = new Label
                {
                    Text = L10n.T(descKey), Dock = DockStyle.Left, Width = 240,
                    ForeColor = Theme.Text, Padding = new Padding(18, 9, 0, 0)
                };
                BindText(desc, () => L10n.T(descKey));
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
            // 收藏与喜欢 / 订阅关注：保留读取入口（这两页的按钮有实际读取功能）。
            // 任务中心的「操作」卡片只有一个无效的“刷新任务状态”，已从界面移除。
            if (def.Key != "tasks")
            {
                Panel actionCard;
                var actionBody = MakeCard("card.operation", 0, 172, out actionCard);
                var btnRow = new FlowLayoutPanel
                {
                    Dock = DockStyle.Top, Height = 46, FlowDirection = FlowDirection.LeftToRight,
                    WrapContents = true, BackColor = Theme.Surface, Padding = new Padding(18, 10, 18, 0)
                };
                var primary = FlatButton.Primary(ActionButtonText(def.Key), "refresh");
                BindText(primary, () => ActionButtonText(def.Key));
                primary.Width = 176;
                primary.Height = Theme.Metrics.ControlHeight;
                primary.Margin = new Padding(0, 0, 12, 0);
                primary.Click += (_, _) => RunManagedList(def.Key);
                var openHome = FlatButton.Secondary(L10n.T("btn.backHome"), "download");
                BindText(openHome, () => L10n.T("btn.backHome"));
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
                        Text = L10n.T("fav.type"), AutoSize = true, ForeColor = Theme.Text,
                        Margin = new Padding(16, 9, 6, 0)
                    };
                    BindText(tabLabel, () => L10n.T("fav.type"));
                    _favoriteTabCombo = new ThemedCombo { Width = 132 };
                    BindCombo(_favoriteTabCombo, () => new[]
                    {
                        new ComboOption(L10n.T("fav.like"), "like"),
                        new ComboOption(L10n.T("fav.collect"), "collect"),
                        new ComboOption(L10n.T("fav.mix"), "mix")
                    });
                    btnRow.Controls.Add(tabLabel);
                    btnRow.Controls.Add(_favoriteTabCombo);
                }

                var hint = new Label
                {
                    Text = ManagedListHint(def.Key), Dock = DockStyle.Bottom, Height = 46,
                    Padding = new Padding(18, 6, 18, 0),
                    ForeColor = Theme.TextMuted, Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall)
                };
                BindText(hint, () => ManagedListHint(def.Key));
                actionBody.Controls.Add(hint);
                actionBody.Controls.Add(btnRow);
                stack.Controls.Add(actionCard);
            }
            else
            {
                // 任务中心提示并入功能说明卡片，不再单独占一个「操作」栏目。
                var taskHint = new Label
                {
                    Text = ManagedListHint(def.Key), Dock = DockStyle.Bottom, Height = 46,
                    Padding = new Padding(18, 6, 18, 0),
                    ForeColor = Theme.TextMuted, Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall)
                };
                BindText(taskHint, () => ManagedListHint(def.Key));
                featureBody.Controls.Add(taskHint);
            }

            // 任务中心：统计概览 + 队列明细表格。
            // 与首页队列共享同一个 _queueBinding 数据源，状态实时同步。
            if (def.Key == "tasks")
            {
                Panel taskCard;
                var taskBody = MakeCard("card.queueDetail", 0, 300, out taskCard);

                _taskStatsLabel = new Label
                {
                    Dock = DockStyle.Top, Height = 34, Padding = new Padding(18, 8, 0, 0),
                    Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontBody, FontStyle.Bold),
                    ForeColor = Theme.AccentText, Text = "..."
                };
                _taskSubLabel = new Label
                {
                    Dock = DockStyle.Top, Height = 26, Padding = new Padding(18, 4, 0, 0),
                    Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall),
                    ForeColor = Theme.TextMuted, Text = "..."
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
                    HeaderText = L10n.T("col.title"), DataPropertyName = "DisplayTitle",
                    AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, ReadOnly = true
                });
                _taskGrid.Columns.Add(new DataGridViewTextBoxColumn
                {
                    HeaderText = L10n.T("col.platform"), DataPropertyName = "Platform", Width = 80, ReadOnly = true
                });
                _taskGrid.Columns.Add(new DataGridViewTextBoxColumn
                {
                    HeaderText = L10n.T("col.status"), DataPropertyName = "StatusDisplay", Width = 120, ReadOnly = true
                });
                _taskGrid.Columns.Add(new DataGridViewTextBoxColumn
                {
                    HeaderText = L10n.T("col.progress"), DataPropertyName = "ProgressText", Width = 130, ReadOnly = true
                });
                _taskGrid.Columns.Add(new DataGridViewTextBoxColumn
                {
                    HeaderText = L10n.T("col.error"), DataPropertyName = "Error", Width = 200, ReadOnly = true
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

                taskBody.Controls.Add(_taskGrid);
                taskBody.Controls.Add(_taskSubLabel);
                taskBody.Controls.Add(_taskStatsLabel);
                // Dock=Top 后加者靠上：先加队列明细，再加作者档案，档案才会显示在队列上方。
                stack.Controls.Add(taskCard);

                // 作者档案：已下载过的抖音作者头像 + 每个头像下方的「提交增量更新」按钮。
                Panel authorCard;
                var authorBody = MakeCard("card.authorArchive", 0, 260, out authorCard);
                _taskAuthorPanel = new FlowLayoutPanel
                {
                    Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight,
                    WrapContents = true, AutoScroll = false, BackColor = Theme.Surface,
                    Padding = new Padding(14, 8, 14, 8)
                };
                authorBody.Controls.Add(_taskAuthorPanel);
                stack.Controls.Add(authorCard);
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

    /// <summary>语言切换后刷新任务中心表头（列在创建时只赋值一次）。</summary>
    private void RefreshTaskGridHeaders()
    {
        if (_taskGrid == null) return;
        if (_taskGrid.Columns.Count > 0) _taskGrid.Columns[0].HeaderText = L10n.T("col.title");
        if (_taskGrid.Columns.Count > 1) _taskGrid.Columns[1].HeaderText = L10n.T("col.platform");
        if (_taskGrid.Columns.Count > 2) _taskGrid.Columns[2].HeaderText = L10n.T("col.status");
        if (_taskGrid.Columns.Count > 3) _taskGrid.Columns[3].HeaderText = L10n.T("col.progress");
        if (_taskGrid.Columns.Count > 4) _taskGrid.Columns[4].HeaderText = L10n.T("col.error");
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
            _taskStatsLabel.Text = string.Format(L10n.T("task.stats"), items.Count, waiting, running, done, failed);

        if (_taskSubLabel != null)
        {
            var store = new FollowingStore();
            store.Load();
            var subs = store.Entries.Where(e => e.Subscribed).ToList();
            var active = subs.Count(e => !e.Paused);
            var loginText = LoginStateStore.IsLoggedIn("douyin")
                ? L10n.T("task.douyinLoggedIn") : L10n.T("task.douyinLoggedOut");
            _taskSubLabel.Text = string.Format(L10n.T("task.sub"), subs.Count, active, loginText);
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
                Text = L10n.T("task.noAuthors"),
                ForeColor = Theme.TextMuted, AutoSize = true, Padding = new Padding(6, 12, 0, 0)
            });
            return;
        }

        // 头像右上角标记：↻=点击开始追更，✓=已订阅（点击仍可立即检查新增）
        var store = new FollowingStore();
        store.Load();
        var subscribed = new HashSet<string>(
            store.Entries.Where(e => e.Subscribed).Select(e => e.SecUid),
            StringComparer.OrdinalIgnoreCase);

        foreach (var author in authors)
        {
            var card = new Panel
            {
                Size = new Size(164, 92), BackColor = Theme.SurfaceAlt,
                Margin = new Padding(0, 0, 8, 4)
            };
            var pic = new PictureBox
            {
                Location = new Point(8, 6), Size = new Size(44, 44),
                SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent,
                Image = AuthorAvatarCache.Placeholder(author.Name), Cursor = Cursors.Hand
            };
            var name = new Label
            {
                Location = new Point(58, 8), Size = new Size(98, 20),
                Text = author.Name, ForeColor = Theme.Text, Cursor = Cursors.Hand,
                Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall, FontStyle.Bold)
            };
            var count = new Label
            {
                Location = new Point(58, 32), Size = new Size(98, 18),
                Text = string.Format(L10n.T("task.authorCount"), author.Count), ForeColor = Theme.TextMuted,
                Cursor = Cursors.Hand, Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall)
            };
            var isSubscribed = subscribed.Contains(author.Key);
            var badge = new Label
            {
                Location = new Point(132, 6), Size = new Size(26, 18),
                Text = isSubscribed ? "✓" : "↻", TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = isSubscribed ? Theme.SuccessText : Theme.Cyan, Cursor = Cursors.Hand,
                Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontBody, FontStyle.Bold)
            };
            // 头像下方显式按钮：点击后后台抓取该作者的增量作品，日志写入全局共享底栏。
            var chaseBtn = FlatButton.Secondary(L10n.T("btn.submitIncremental"), "refresh");
            chaseBtn.Location = new Point(8, 56);
            chaseBtn.Size = new Size(148, 28);
            chaseBtn.Margin = Padding.Empty;
            chaseBtn.Cursor = Cursors.Hand;

            card.Controls.AddRange(new Control[] { pic, name, count, badge, chaseBtn });
            badge.BringToFront();   // 角标必须盖在昵称 Label 之上，否则会被文字区域挡住
            var hint = L10n.T("task.authorChaseHint");
            foreach (Control c in new Control[] { pic, name, count, badge, chaseBtn })
                _authorChaseTip.SetToolTip(c, hint);

            Action chase = () => ChaseAuthorFromAvatar(author.Key, author.Name, author.Avatar);
            pic.Click += (_, _) => chase();
            name.Click += (_, _) => chase();
            count.Click += (_, _) => chase();
            badge.Click += (_, _) => chase();
            chaseBtn.Click += (_, _) => chase();

            _taskAuthorPanel.Controls.Add(card);
            _ = LoadAvatarAsync(pic, author.Key, author.Avatar, author.Name);
        }
    }

    /// <summary>
    /// 点击任务档案作者头像：像 Douzy 一样把"已下载作者"提交为增量追更源。
    /// 1) 自动订阅该作者；2) 用下载历史排重；3) 后台读取主页作品；4) 新增作品直接入队。
    /// </summary>
    private async void ChaseAuthorFromAvatar(string secUid, string name, string avatar)
    {
        if (_busy)
        {
            MessageBox.Show(this, L10n.T("msg.busy"), L10n.T("title.hint"));
            return;
        }

        // v1.3.1：提交前先配置任务数量与画质（与 UI 原型一致）。
        ChaseConfig chaseConfig;
        using (var configForm = new UiChaseConfigForm(name))
        {
            if (configForm.ShowDialog(this) != System.Windows.Forms.DialogResult.OK) return;
            chaseConfig = configForm.Result;
        }

        var store = new FollowingStore();
        store.Load();

        // 老版本下载历史没有 sec_uid，作者档案按昵称聚合。
        // 优先复用已绑定的订阅；否则让用户填一次主页链接，并回写历史，之后不再询问。
        if (!IsSecUid(secUid))
        {
            var bound = store.Entries.FirstOrDefault(e =>
                string.Equals(e.Nickname, name, StringComparison.OrdinalIgnoreCase) && IsSecUid(e.SecUid));
            if (bound != null)
            {
                secUid = bound.SecUid;
                _history.UpdateAuthorIdentity(name, secUid, avatar);
            }
            else
            {
                var url = PromptForText(L10n.T("title.bindAuthor"),
                    string.Format(L10n.T("msg.bindAuthor"), name));
                if (string.IsNullOrWhiteSpace(url)) return;
                secUid = ExtractSecUid(url);
                if (!IsSecUid(secUid))
                {
                    MessageBox.Show(this, L10n.T("msg.invalidProfile"), L10n.T("title.hint"));
                    return;
                }
                _history.UpdateAuthorIdentity(name, secUid, avatar);
                RefreshTaskAuthors();
            }
        }
        if (string.IsNullOrWhiteSpace(secUid))
        {
            MessageBox.Show(this, L10n.T("msg.authorNoSecUid"), L10n.T("title.hint"));
            return;
        }
        if (!VideoDownloader.Services.LoginStateStore.IsLoggedIn("douyin"))
        {
            var answer = MessageBox.Show(this, L10n.T("msg.loginNeeded"), L10n.T("title.loginNeeded"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;
            ShowLoginDialog("douyin");
            if (!VideoDownloader.Services.LoginStateStore.IsLoggedIn("douyin")) return;
        }

        store.EnsureSubscribedFromArchive(secUid, name, avatar);

        // 历史作品作为"已追更"初值，保证第一次点头像不会把已下载视频再次入队。
        var historyIds = _history.Entries
            .Where(e => e.Platform == "douyin" &&
                        (string.Equals(e.AuthorSecUid, secUid, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(e.Author, name, StringComparison.OrdinalIgnoreCase)))
            .Select(e => e.VideoId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToList();
        store.SeedDownloadedIds(secUid, historyIds);
        if (historyIds.Count == 0) Log("[追更] " + L10n.T("chase.noHistory"));

        var title = string.Format(L10n.T("status.chasingAuthor"), name);
        SetBusy(true, title);
        try
        {
            var reader = new UiDouyinProfileForm(
                "https://www.douyin.com/user/" + secUid, chaseConfig.Limit, null, null, "")
            {
                Headless = true, AutoStart = false, ShowInTaskbar = false
            };
            Log(title);
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            reader.LogLine += line => AppendBackgroundLog(line);
            reader.Completed += async (_, _) =>
            {
                try { await reader.FinishHeadlessAsync(); } catch { /* ignore */ }

                var freshIds = store.MarkAwemes(secUid, reader.Items.Select(i => i.Id));
                var freshSet = new HashSet<string>(freshIds, StringComparer.OrdinalIgnoreCase);
                var added = 0;
                var skipped = 0;
                foreach (var item in reader.Items)
                {
                    // 历史已下载 / 队列已有的一律跳过，不重复入队。
                    if (!freshSet.Contains(item.Id) || _history.Contains("douyin", item.Id) ||
                        IsDuplicate(item.Url, item.Id))
                    {
                        skipped++;
                        continue;
                    }
                    var queued = ToItem(item);
                    queued.Variants = ChooseChaseVariants(queued.Variants, chaseConfig.Quality);
                    _queue.Add(queued);
                    added++;
                }
                if (skipped > 0) Log("[追更] " + string.Format(L10n.T("chase.skipped"), skipped));

                var summary = string.Format(L10n.T("msg.authorChaseDone"), name, reader.Items.Count, added);
                Log("[完成] " + summary);
                BeginInvoke(new Action(() =>
                {
                    RefreshGrids();
                    RefreshTaskCenter();
                    RefreshTaskAuthors();
                    reader.Close();
                }));
                Log(summary);
                StatusText.Text = summary;
                done.TrySetResult(true);
            };
            await reader.StartAsync();
            await done.Task;
        }
        catch (Exception ex)
        {
            Log(L10n.T("log.readFailed") + " " + ex.Message);
            MessageBox.Show(this, ex.Message, L10n.T("title.readFailed"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>
    /// 按弹层所选画质收敛 Variants。下载器最终按"最高画质"挑一路，
    /// 所以这里只保留选定清晰度最接近的一路；原画则保持原始列表不动。
    /// </summary>
    private static List<VideoDownloader.Models.VideoVariant> ChooseChaseVariants(
        List<VideoDownloader.Models.VideoVariant> variants, string quality)
    {
        if (string.Equals(quality, "best", StringComparison.OrdinalIgnoreCase) ||
            !int.TryParse(quality, out var target) || variants == null || variants.Count == 0)
            return variants;

        var pick = variants
            .Where(v => !string.IsNullOrWhiteSpace(v.Url))
            .OrderBy(v => Math.Abs(v.ShortSide - target))
            .ThenBy(v => v.IsH265 ? 1 : 0)
            .ThenByDescending(v => v.Bitrate)
            .FirstOrDefault();
        return pick == null ? variants : new List<VideoDownloader.Models.VideoVariant> { pick };
    }

    private static bool IsSecUid(string value)
        => !string.IsNullOrWhiteSpace(value) &&
           System.Text.RegularExpressions.Regex.IsMatch(value.Trim(), @"^[A-Za-z0-9_-]{8,}$");

    private static string ExtractSecUid(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        var m = System.Text.RegularExpressions.Regex.Match(url, @"/user/([A-Za-z0-9_-]+)");
        return m.Success ? m.Groups[1].Value : "";
    }

    /// <summary>老历史绑定作者主页用的简易输入框（主题一致，不用系统 InputBox）。</summary>
    private string PromptForText(string title, string label)
    {
        using (var form = new Form
        {
            Text = title, ClientSize = new Size(520, 132), StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            BackColor = Theme.Bg, Font = Theme.FontUi, ShowInTaskbar = false
        })
        {
            var tip = new Label
            {
                Text = label, Location = new Point(16, 14), Size = new Size(488, 36),
                ForeColor = Theme.TextMuted, Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall)
            };
            var input = new ThemedInput { Location = new Point(16, 52), Size = new Size(488, 36) };
            var ok = FlatButton.Primary(L10n.T("btn.ok"), "check");
            ok.Location = new Point(384, 94);
            ok.Size = new Size(120, 30);
            ok.DialogResult = System.Windows.Forms.DialogResult.OK;

            var cancel = FlatButton.Secondary(L10n.T("btn.cancel"), "cancel");
            cancel.Location = new Point(252, 94);
            cancel.Size = new Size(120, 30);
            cancel.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            form.Controls.AddRange(new Control[] { tip, input, ok, cancel });
            form.AcceptButton = ok;
            form.CancelButton = cancel;
            return form.ShowDialog(this) == System.Windows.Forms.DialogResult.OK ? input.Text.Trim() : "";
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
        => key == "tasks" ? L10n.T("action.refreshTasks")
         : key == "favorites" ? L10n.T("action.readFavorites")
         : L10n.T("action.openFollowing");

    private static string ManagedListHint(string key)
        => key == "tasks" ? L10n.T("hint.tasks")
         : key == "favorites" ? L10n.T("hint.favorites")
         : L10n.T("hint.following");

    private static string VersionInfoText()
        => string.Format(L10n.T("settings.versionInfo"),
            VideoDownloader.Services.AppVersion.Display,
            VideoDownloader.Services.AppVersion.Released,
            VideoDownloader.Services.BrowserSession.GlobalCookieCount());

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
                    Log(string.Format(L10n.T("log.subscriptionAdded"), added));
                    StatusText.Text = string.Format(L10n.T("status.subscriptionAdded"), added);
                    RefreshGrids();
                }
            });
            return;
        }

        if (_busy)
        {
            MessageBox.Show(this, L10n.T("msg.busy"), L10n.T("title.hint"));
            return;
        }
        if (!VideoDownloader.Services.LoginStateStore.IsLoggedIn("douyin"))
        {
            var answer = MessageBox.Show(this,
                L10n.T("msg.loginNeeded"), L10n.T("title.loginNeeded"),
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

        SetBusy(true, L10n.T("status.reading"));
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
            Log(L10n.T("status.reading"));
            var done = new TaskCompletionSource<bool>();
            reader.LogLine += line => AppendBackgroundLog(line);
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
                var summary = string.Format(L10n.T("summary.read"), reader.Items.Count, added);
                Log(string.Format(L10n.T("log.completed"), summary));
                BeginInvoke(new Action(() => { RefreshGrids(); reader.Close(); }));
                Log(string.Format(L10n.T("log.readDone"), summary));
                StatusText.Text = string.Format(L10n.T("status.added"), added);
                done.TrySetResult(true);
            };
            await reader.StartAsync();
            await done.Task;
        }
        catch (Exception ex)
        {
            Log(string.Format(L10n.T("log.readFailed"), ex.Message));
            MessageBox.Show(this, ex.Message, L10n.T("msg.readFailed"));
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

    // ── 原型同款：单平台登录卡 ──────────────────────────────
    private readonly Dictionary<string, Label> _cardAccountLabels = new();
    private readonly Dictionary<string, Label> _cardCookieLabels = new();
    private readonly Dictionary<string, Label> _cardSyncLabels = new();

    private static string PlatformDomain(string key) => key switch
    {
        "douyin" => "douyin.com", "xiaohongshu" => "xiaohongshu.com",
        "bilibili" => "bilibili.com", "youtube" => "youtube.com",
        "x" => "x.com", "tiktok" => "tiktok.com", "telegram" => "t.me",
        _ => key + ".com"
    };

    private static string PlatformHomeUrl(string key) => key switch
    {
        "douyin" => "https://www.douyin.com/", "xiaohongshu" => "https://www.xiaohongshu.com/",
        "bilibili" => "https://www.bilibili.com/", "youtube" => "https://www.youtube.com/",
        "x" => "https://x.com/", "tiktok" => "https://www.tiktok.com/",
        "telegram" => "https://web.telegram.org/",
        _ => "https://www." + key + ".com/"
    };

    private void BuildPlatformLoginPage(NavDef def)
    {
        var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Abyss, Tag = "bg" };

        // 3×3 网格：中间列固定 460px、中间行固定 446px，两侧/上下 Percent 自动均分 → 卡片真正居中。
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 3,
            BackColor = Theme.Abyss, Tag = "bg", Margin = Padding.Empty
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 460));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 446));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));

        var card = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface, Tag = "surface" };
        PaintCardBorder(card);
        // 原型 login-card::after 的柔光：右上角一圈品牌色晕，不遮挡文字。
        card.Paint += (_, e) =>
        {
            using (var glow = new SolidBrush(Color.FromArgb(18, def.Accent)))
                e.Graphics.FillEllipse(glow, card.Width - 118, -72, 236, 236);
        };

        var accentLine = new Panel { Dock = DockStyle.Top, Height = 3, BackColor = def.Accent };
        var logo = new PlatformBadge(def.Text, def.Icon, def.Accent, 42)
        {
            Location = new Point(191, 26), Size = new Size(78, 78)
        };

        var nameLabel = new Label
        {
            Location = new Point(0, 116), Size = new Size(460, 30), TextAlign = ContentAlignment.MiddleCenter,
            Text = def.Text, ForeColor = Theme.Text,
            Font = new Font("Microsoft YaHei UI", 20F, FontStyle.Bold), BackColor = Color.Transparent
        };
        BindText(nameLabel, () => def.Text);
        var domainLabel = new Label
        {
            Location = new Point(0, 150), Size = new Size(460, 20), TextAlign = ContentAlignment.MiddleCenter,
            Text = PlatformDomain(def.Key), ForeColor = Theme.Faint, BackColor = Color.Transparent,
            Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall)
        };

        var statePill = new Label
        {
            Location = new Point(160, 182), Size = new Size(140, 26),
            TextAlign = ContentAlignment.MiddleCenter, BackColor = Theme.SurfaceAlt,
            ForeColor = Theme.WarningText, Text = "  ● 未登录",
            Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall, FontStyle.Bold)
        };
        _pageLoginLabels[def.Key] = statePill;

        // 信息条：账号 / Cookie 数 / 最近同步，三等分 + 两条竖分隔线。
        var info = new Panel
        {
            Location = new Point(24, 228), Size = new Size(412, 76),
            BackColor = Theme.Abyss, Tag = "bg"
        };
        info.Paint += (_, e) =>
        {
            using (var pen = new Pen(Theme.Border))
            {
                e.Graphics.DrawLine(pen, 137, 10, 137, 66);
                e.Graphics.DrawLine(pen, 274, 10, 274, 66);
            }
        };
        var accountCap = new Label
        {
            Location = new Point(8, 10), Size = new Size(121, 18), TextAlign = ContentAlignment.MiddleCenter,
            Text = L10n.T("login.card.account"), ForeColor = Theme.Faint,
            Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall)
        };
        BindText(accountCap, () => L10n.T("login.card.account"));
        var cookieCap = new Label
        {
            Location = new Point(145, 10), Size = new Size(121, 18), TextAlign = ContentAlignment.MiddleCenter,
            Text = L10n.T("login.card.cookies"), ForeColor = Theme.Faint,
            Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall)
        };
        BindText(cookieCap, () => L10n.T("login.card.cookies"));
        var syncCap = new Label
        {
            Location = new Point(282, 10), Size = new Size(121, 18), TextAlign = ContentAlignment.MiddleCenter,
            Text = L10n.T("login.card.sync"), ForeColor = Theme.Faint,
            Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall)
        };
        BindText(syncCap, () => L10n.T("login.card.sync"));

        var accountVal = NewCardValue(8);
        var cookieVal = NewCardValue(145);
        var syncVal = NewCardValue(282);
        _cardAccountLabels[def.Key] = accountVal;
        _cardCookieLabels[def.Key] = cookieVal;
        _cardSyncLabels[def.Key] = syncVal;
        info.Controls.AddRange(new Control[] { accountCap, cookieCap, syncCap, accountVal, cookieVal, syncVal });

        var loginBtn = FlatButton.Primary(L10n.T("btn.login"), "lock");
        loginBtn.Location = new Point(44, 330);
        loginBtn.Size = new Size(116, 36);
        loginBtn.Click += (_, _) => ShowLoginDialog(def.Key);
        _pageLoginButtons[def.Key] = loginBtn;
        BindText(loginBtn, () => LoginStateStore.IsLoggedIn(def.Key) ? L10n.T("login.loggedIn") : L10n.T("btn.login"));

        var refreshBtn = FlatButton.Secondary(L10n.T("btn.refreshCookie"), "refresh");
        refreshBtn.Location = new Point(172, 330);
        refreshBtn.Size = new Size(116, 36);
        refreshBtn.Click += async (_, _) => await RefreshPlatformCookiesAsync(def.Key);
        BindText(refreshBtn, () => L10n.T("btn.refreshCookie"));

        var logoutBtn = FlatButton.Secondary(L10n.T("btn.logout"), "cancel");
        logoutBtn.Location = new Point(300, 330);
        logoutBtn.Size = new Size(116, 36);
        logoutBtn.Click += async (_, _) => await LogoutPlatformAsync(def.Key);
        BindText(logoutBtn, () => L10n.T("btn.logout"));

        var tip = new Label
        {
            Location = new Point(24, 382), Size = new Size(412, 46),
            TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.TextMuted,
            Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall),
            Text = L10n.T("login.cardTip")
        };
        BindText(tip, () => L10n.T("login.cardTip"));

        card.Controls.AddRange(new Control[]
        {
            logo, nameLabel, domainLabel, statePill, info, loginBtn, refreshBtn, logoutBtn, tip, accentLine
        });
        grid.Controls.Add(card, 1, 1);
        page.Controls.Add(grid);
        _pages[def.Key] = page;
        _contentPanel.Controls.Add(page);
        page.SendToBack();
        RefreshPlatformCard(def.Key, LoginStateStore.IsLoggedIn(def.Key));
    }

    private static Label NewCardValue(int x) => new Label
    {
        Location = new Point(x, 36), Size = new Size(121, 24), TextAlign = ContentAlignment.MiddleCenter,
        ForeColor = Theme.Text, Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontBody, FontStyle.Bold)
    };

    /// <summary>登录状态变化后刷新卡片上的三个统计值。</summary>
    private partial void RefreshPlatformCard(string key, bool loggedIn)
    {
        Label account, cookies, sync;
        if (!_cardAccountLabels.TryGetValue(key, out account)) return;
        cookies = _cardCookieLabels[key];
        sync = _cardSyncLabels[key];
        account.Text = loggedIn ? L10n.T("login.card.yes") : L10n.T("login.card.no");
        account.ForeColor = loggedIn ? Theme.SuccessText : Theme.TextMuted;

        var path = LoginStateStore.CookiePath(key);
        var count = 0;
        try
        {
            if (File.Exists(path))
                count = File.ReadLines(path).Count(l =>
                    !string.IsNullOrWhiteSpace(l) &&
                    (l[0] != '#' || l.StartsWith("#HttpOnly_", StringComparison.OrdinalIgnoreCase)));
        }
        catch { /* ignore */ }
        cookies.Text = count.ToString();
        cookies.ForeColor = count > 0 ? Theme.AccentText : Theme.TextMuted;

        var last = LoginStateStore.LastLogin(key);
        sync.Text = last.HasValue ? last.Value.ToString("MM-dd HH:mm") : "—";
        sync.ForeColor = last.HasValue ? Theme.Text : Theme.TextMuted;
    }

    /// <summary>不弹浏览器，用全局会话重新打开平台首页并导出 Cookie。</summary>
    private async Task RefreshPlatformCookiesAsync(string key)
    {
        if (_busy)
        {
            MessageBox.Show(this, L10n.T("msg.busy"), L10n.T("title.hint"));
            return;
        }
        SetBusy(true, L10n.T("status.refreshingCookie"));
        try
        {
            using (var hidden = new Microsoft.Web.WebView2.WinForms.WebView2 { Visible = false })
            {
                var core = await BrowserSession.AttachAsync(hidden, false);
                var nav = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                core.NavigationCompleted += (_, _) => nav.TrySetResult(true);
                core.Navigate(PlatformHomeUrl(key));
                await Task.WhenAny(nav.Task, Task.Delay(8000));
                await BrowserSession.ExportPlatformAsync(core, key);
            }
            Log("[Cookie] " + string.Format(L10n.T("log.cookieRefreshed"), defName(key)));
            RefreshLoginStates();
        }
        catch (Exception ex)
        {
            Log("[Cookie] " + ex.Message);
            MessageBox.Show(this, ex.Message, L10n.T("title.hint"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { SetBusy(false); }
    }

    private async Task LogoutPlatformAsync(string key)
    {
        var answer = MessageBox.Show(this, string.Format(L10n.T("msg.logoutConfirm"), defName(key)),
            L10n.T("title.hint"), MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;
        if (_busy)
        {
            MessageBox.Show(this, L10n.T("msg.busy"), L10n.T("title.hint"));
            return;
        }
        SetBusy(true, L10n.T("status.loggingOut"));
        try
        {
            using (var hidden = new Microsoft.Web.WebView2.WinForms.WebView2 { Visible = false })
            {
                var core = await BrowserSession.AttachAsync(hidden, false);
                await BrowserSession.ClearPlatformAsync(core, key);
            }
            Log("[Cookie] " + string.Format(L10n.T("log.loggedOut"), defName(key)));
            RefreshLoginStates();
        }
        catch (Exception ex)
        {
            // 浏览器不可用时至少清掉文件与全局 Cookie，避免界面继续显示已登录。
            LoginStateStore.Clear(key);
            BrowserSession.RebuildAllCookies();
            Log("[Cookie] " + ex.Message);
            RefreshLoginStates();
        }
        finally { SetBusy(false); }
    }

    private static string defName(string key)
        => NavItems.FirstOrDefault(n => n.Key == key)?.Text ?? key;

    private static string SubtitleFor(string key)
        => L10n.T("page." + key + ".subtitle");

    private static string FeatureTitleKeyFor(string key)
        => key == "home" ? "page.about" : "card.features";

    private static string FeaturesFor(string key)
        => L10n.T("page." + key + ".features");

    /// <summary>
    /// 创建一张带标题栏的卡片，返回内容容器供调用方填充。
    /// 关键：标题栏与内容体必须用独立容器隔开，否则调用方后加的 Dock=Top 控件
    /// 会抢到标题栏上方（WinForms 中 Dock=Top 后加者更靠上），造成图文错位。
    /// </summary>
    private Panel MakeCard(string titleKey, int width, int height, out Panel card)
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
            Text = "  " + L10n.T(titleKey), Dock = DockStyle.Top, Height = 38,
            Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontBody, FontStyle.Bold),
            ForeColor = Theme.AccentText, BackColor = Theme.SurfaceAlt, Tag = "surfacealt"
        };
        BindText(titleBar, () => "  " + L10n.T(titleKey));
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
        private readonly int _iconSize;
        public PlatformBadge(string text, string icon, Color accent, int iconSize = 30)
        {
            _accent = accent;
            _iconKey = icon;
            _iconSize = iconSize;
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
            var platformIcon = PlatformIcons.Get(_iconKey, _iconSize);
            if (platformIcon != null)
            {
                g.DrawImage(platformIcon,
                    new Rectangle((Width - _iconSize) / 2, (Height - _iconSize) / 2, _iconSize, _iconSize));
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
