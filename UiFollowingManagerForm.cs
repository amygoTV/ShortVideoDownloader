using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using VideoDownloader.Models;
using VideoDownloader.Services;
using VideoDownloader.UI;

namespace VideoDownloader;

/// <summary>
/// 订阅关注管理窗口：按平台分开管理（抖音 / 小红书 / B 站）。
/// 关注列表同步 → 勾选订阅 → 增量追更（新作品加入队列）→ 备注/暂停/删除/清缓存/导出。
///
/// 布局要点（v1.5.1 修复控件被遮盖）：
///   顶部两行（平台切换 + 工具栏）、中部表格、底部三行（状态 / 备注 / 操作）全部用
///   TableLayoutPanel 固定行高，不再用「固定高度 Panel + 多行 Dock」——旧版 bottom 高 96px
///   放不下 24+40+40 三行，备注输入行被操作按钮行盖住。
/// </summary>
public sealed class UiFollowingManagerForm : Form
{
    private readonly FollowingStore _store = new FollowingStore();
    private readonly BindingList<FollowingEntry> _view = new BindingList<FollowingEntry>();
    private readonly DataGridView _grid;
    private readonly ThemedInput _search;
    private readonly Label _status;
    private readonly Label _platformSummary;
    private readonly FlatButton _syncButton, _chaseButton, _updateNoteButton;
    private readonly ThemedCheck _autoCheck;
    private readonly ThemedInput _intervalBox;
    private readonly Dictionary<string, FlatButton> _platformButtons = new Dictionary<string, FlatButton>(StringComparer.OrdinalIgnoreCase);
    private readonly TableLayoutPanel _bottomPanel;
    private readonly FlowLayoutPanel _noteRow, _actionRow;
    private readonly ThemedInput _noteInput;

    private string _platform = FollowingPlatform.Douyin;
    private bool _syncing;

    private const string SettingsSection = "Subscription";

    /// <summary>追更读取到的新作品（主窗口据此加入下载队列）。</summary>
    public List<PlaylistEntry> NewItems { get; } = new List<PlaylistEntry>();

    public UiFollowingManagerForm()
    {
        Text = "订阅关注 · 追更管理";
        ClientSize = new Size(1160, 780);
        MinimumSize = new Size(1040, 700);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg;
        Font = Theme.FontUi;
        Icon = AppIcons.MakeIcon();

        _store.Load();
        _platform = FollowingPlatform.Normalize(AppSettings.File.Get(SettingsSection, "ActivePlatform", FollowingPlatform.Douyin));

        // ── 根布局：顶部自动 / 表格填充 / 底部自动 ──
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Theme.Bg,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // ── 顶部：第一行平台页签，第二行工具栏 ──
        var top = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Theme.Elevated,
            Padding = new Padding(14, 8, 14, 6),
            Margin = Padding.Empty
        };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        top.RowStyles.Add(new RowStyle(SizeType.Absolute, 40f));
        top.RowStyles.Add(new RowStyle(SizeType.Absolute, 46f));

        var tabRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Theme.Elevated,
            Margin = Padding.Empty
        };
        tabRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        tabRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        var tabs = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Elevated,
            Margin = Padding.Empty,
            Padding = new Padding(0, 3, 0, 0)
        };
        foreach (var p in FollowingPlatform.All)
        {
            var platform = p;
            var btn = FlatButton.Secondary(FollowingPlatform.DisplayName(platform));
            btn.Width = 96;
            btn.Height = 30;
            btn.Margin = new Padding(0, 0, 8, 0);
            btn.Click += (_, _) => SwitchPlatform(platform);
            tabs.Controls.Add(btn);
            _platformButtons[platform] = btn;
        }
        tabRow.Controls.Add(tabs, 0, 0);
        _platformSummary = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = Theme.TextMuted,
            BackColor = Theme.Elevated,
            AutoEllipsis = true,
            Text = ""
        };
        tabRow.Controls.Add(_platformSummary, 1, 0);
        top.Controls.Add(tabRow, 0, 0);

        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Elevated,
            Margin = Padding.Empty,
            Padding = new Padding(0, 4, 0, 0)
        };
        _syncButton = FlatButton.Primary("同步关注列表", "refresh");
        _syncButton.Width = 148; _syncButton.Height = Theme.Metrics.ControlHeight;
        _syncButton.Margin = new Padding(0, 0, 10, 0);
        _syncButton.Click += (_, _) => SyncFollowing();

        _chaseButton = FlatButton.Primary("追更已订阅", "download");
        _chaseButton.Width = 132; _chaseButton.Height = Theme.Metrics.ControlHeight;
        _chaseButton.Margin = new Padding(0, 0, 10, 0);
        _chaseButton.Click += async (_, _) => await ChaseAllAsync();

        _search = new ThemedInput { Width = 220, Placeholder = "搜索昵称 / 账号" };
        _search.Margin = new Padding(0, 0, 10, 0);
        _search.Inner.TextChanged += (_, _) => RebuildView();

        _autoCheck = new ThemedCheck
        {
            Text = "自动追更", Width = 108,
            Checked = AppSettings.File.GetBool(SettingsSection, "AutoCheck", false)
        };
        _autoCheck.CheckedChanged += (_, _) => AppSettings.File.Set(SettingsSection, "AutoCheck", _autoCheck.Checked.ToString());
        _intervalBox = new ThemedInput { Width = 52, Text = AppSettings.File.Get(SettingsSection, "IntervalMinutes", "60") };
        var intervalLabel = new Label
        {
            Text = "分钟/次", AutoSize = true, ForeColor = Theme.TextMuted,
            Padding = new Padding(8, 9, 0, 0)
        };

        bar.Controls.Add(_syncButton);
        bar.Controls.Add(_chaseButton);
        bar.Controls.Add(_search);
        bar.Controls.Add(_autoCheck);
        bar.Controls.Add(_intervalBox);
        bar.Controls.Add(intervalLabel);
        top.Controls.Add(bar, 0, 1);

        // ── 主体表格 ──
        _grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            AutoGenerateColumns = false,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            ReadOnly = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            BackgroundColor = Theme.Surface,
            BorderStyle = BorderStyle.None,
            RowHeadersVisible = false,
            Font = Theme.FontUi,
            ColumnHeadersHeight = 34,
            RowTemplate = { Height = 32 },
            EnableHeadersVisualStyles = false,
            Margin = new Padding(0, 1, 0, 1)
        };
        _grid.Columns.Add(new DataGridViewCheckBoxColumn
        {
            HeaderText = "订阅", DataPropertyName = "Subscribed", Width = 56
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "博主", DataPropertyName = "DisplayName",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 220, ReadOnly = true
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "备注", DataPropertyName = "Note", Width = 220
        });
        _grid.Columns.Add(new DataGridViewCheckBoxColumn
        {
            HeaderText = "暂停", DataPropertyName = "Paused", Width = 52
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "最近追更", DataPropertyName = "LastCheckText", Width = 150, ReadOnly = true
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "已追更", DataPropertyName = "DownloadedCount", Width = 76, ReadOnly = true
        });
        _grid.DataSource = _view;
        _grid.CellContentClick += Grid_CellContentClick;
        SkinGrid(_grid);

        // ── 底部：状态 / 备注 / 操作 三行固定高度，绝不被遮盖 ──
        _bottomPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Theme.Elevated,
            Padding = new Padding(14, 8, 14, 10),
            Margin = Padding.Empty
        };
        _bottomPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        _bottomPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 26f));
        _bottomPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));
        _bottomPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));

        _status = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = Theme.TextMuted,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true,
            BackColor = Theme.Elevated,
            Text = "勾选「订阅」开启追更；双击「备注」列可直接编辑。"
        };
        _bottomPanel.Controls.Add(_status, 0, 0);

        _noteRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Elevated,
            Margin = Padding.Empty,
            Padding = new Padding(0, 3, 0, 0)
        };
        var noteLabel = new Label { Text = "备注：", AutoSize = true, ForeColor = Theme.Text, Padding = new Padding(0, 9, 6, 0) };
        _noteInput = new ThemedInput { Width = 320, Placeholder = "选中博主后填写备注" };
        _updateNoteButton = FlatButton.Secondary("保存备注", "save");
        _updateNoteButton.Width = 110; _updateNoteButton.Margin = new Padding(10, 0, 0, 0);
        _updateNoteButton.Click += (_, _) => SaveNote(_noteInput.Text);
        _noteRow.Controls.Add(noteLabel);
        _noteRow.Controls.Add(_noteInput);
        _noteRow.Controls.Add(_updateNoteButton);
        _bottomPanel.Controls.Add(_noteRow, 0, 1);

        _actionRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Elevated,
            Margin = Padding.Empty,
            Padding = new Padding(0, 3, 0, 0)
        };
        var addManual = FlatButton.Secondary("添加订阅", "plus");
        addManual.Width = 110; addManual.Margin = new Padding(0, 0, 8, 0);
        addManual.Click += (_, _) => AddManualSubscription();
        var deleteBtn = FlatButton.Danger("删除选中", "trash");
        deleteBtn.Width = 110; deleteBtn.Margin = new Padding(0, 0, 8, 0);
        deleteBtn.Click += (_, _) => DeleteSelected();
        var clearCache = FlatButton.Secondary("清缓存(保留备注)", "clear");
        clearCache.Width = 150; clearCache.Margin = new Padding(0, 0, 8, 0);
        clearCache.Click += (_, _) => ClearCache(true);
        var exportNotes = FlatButton.Secondary("导出备注", "save");
        exportNotes.Width = 110; exportNotes.Margin = new Padding(0, 0, 8, 0);
        exportNotes.Click += (_, _) => ExportNotes();
        var closeBtn = FlatButton.Secondary("关闭", "cancel");
        closeBtn.Width = 80;
        closeBtn.Click += (_, _) =>
        {
            AppSettings.File.Set(SettingsSection, "IntervalMinutes", _intervalBox.Text.Trim());
            DialogResult = DialogResult.OK;
        };
        _actionRow.Controls.Add(addManual);
        _actionRow.Controls.Add(deleteBtn);
        _actionRow.Controls.Add(clearCache);
        _actionRow.Controls.Add(exportNotes);
        _actionRow.Controls.Add(closeBtn);
        _bottomPanel.Controls.Add(_actionRow, 0, 2);

        root.Controls.Add(top, 0, 0);
        root.Controls.Add(_grid, 0, 1);
        root.Controls.Add(_bottomPanel, 0, 2);
        Controls.Add(root);

        SwitchPlatform(_platform, false);
        _grid.CellFormatting += Grid_CellFormatting;
        _grid.SelectionChanged += (_, _) => { /* 备注输入由「保存备注」显式写入，避免误覆盖 */ };
    }

    /// <summary>供布局自检读取：底部面板与三行的实际矩形（验证无重叠/无裁切）。</summary>
    public Rectangle LayoutBoundsForTest(out Rectangle status, out Rectangle note, out Rectangle action)
    {
        status = _status.RectangleToScreen(_status.ClientRectangle);
        note = _noteRow.RectangleToScreen(_noteRow.ClientRectangle);
        action = _actionRow.RectangleToScreen(_actionRow.ClientRectangle);
        return _bottomPanel.RectangleToScreen(_bottomPanel.ClientRectangle);
    }

    private void SwitchPlatform(string platform, bool persist = true)
    {
        _platform = FollowingPlatform.Normalize(platform);
        if (persist) AppSettings.File.Set(SettingsSection, "ActivePlatform", _platform);
        foreach (var kv in _platformButtons)
            kv.Value.SetPrimary(string.Equals(kv.Key, _platform, StringComparison.OrdinalIgnoreCase));
        _chaseButton.Enabled = _platform != FollowingPlatform.Xiaohongshu;
        RebuildView();
        if (_platform == FollowingPlatform.Xiaohongshu)
            _status.Text = "小红书：订阅列表与抖音/B 站分开管理；自动同步关注列表暂不支持，可用「添加订阅」粘贴主页链接。";
    }

    private void RebuildView()
    {
        var q = (_search.Text ?? "").Trim();
        var list = _store.Entries
            .Where(e => string.Equals(e.PlatformKey, _platform, StringComparison.OrdinalIgnoreCase))
            .Where(e => q.Length == 0 ||
                        (e.Nickname ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (e.UniqueId ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
            .OrderBy(e => e.Followed ? 0 : 1)
            .ThenBy(e => e.Nickname, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        _view.RaiseListChangedEvents = false;
        _view.Clear();
        foreach (var e in list) _view.Add(e);
        _view.RaiseListChangedEvents = true;
        _view.ResetBindings();

        UpdateSummary();
    }

    private void UpdateSummary()
    {
        var all = _store.Entries.Where(e => string.Equals(e.PlatformKey, _platform, StringComparison.OrdinalIgnoreCase)).ToList();
        var subs = all.Count(e => e.Subscribed);
        _platformSummary.Text = $"{FollowingPlatform.DisplayName(_platform)} · 共 {all.Count} 位 · 已订阅 {subs} 位";
        _grid.Columns[1].HeaderText = FollowingPlatform.DisplayName(_platform) + " · 博主";
    }

    private void Grid_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _grid.Rows.Count) return;
        var entry = _grid.Rows[e.RowIndex].DataBoundItem as FollowingEntry;
        if (entry == null) return;
        var col = _grid.Columns[e.ColumnIndex].DataPropertyName;
        if (col == "LastCheckText")
            e.Value = entry.LastCheck.HasValue ? entry.LastCheck.Value.ToString("yyyy-MM-dd HH:mm") : "未检查";
        else if (col == "DownloadedCount")
            e.Value = entry.DownloadedIds.Count.ToString();
    }

    private void SkinGrid(DataGridView grid)
    {
        grid.BackgroundColor = Theme.Surface;
        grid.GridColor = Theme.Border;
        grid.DefaultCellStyle.BackColor = Theme.Surface;
        grid.DefaultCellStyle.ForeColor = Theme.Text;
        grid.DefaultCellStyle.SelectionBackColor = Theme.ActiveOverlay;
        grid.DefaultCellStyle.SelectionForeColor = Theme.Text;
        grid.AlternatingRowsDefaultCellStyle.BackColor = Theme.SurfaceAlt;
        grid.AlternatingRowsDefaultCellStyle.ForeColor = Theme.Text;
        foreach (DataGridViewColumn c in grid.Columns)
        {
            c.HeaderCell.Style.BackColor = Theme.SurfaceAlt;
            c.HeaderCell.Style.ForeColor = Theme.HeaderText;
            c.SortMode = DataGridViewColumnSortMode.NotSortable;
        }
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
    }

    private void Grid_CellContentClick(object sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0) return;
        var grid = (DataGridView)sender;
        var col = grid.Columns[e.ColumnIndex].DataPropertyName;
        var entry = grid.Rows[e.RowIndex].DataBoundItem as FollowingEntry;
        if (entry == null) return;

        // 勾选/暂停列：提交编辑后持久化（必须带上平台，否则只会改到抖音同名条目）
        if (col == "Subscribed" || col == "Paused")
        {
            grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            if (col == "Subscribed") _store.SetSubscribed(entry.PlatformKey, entry.SecUid, entry.Subscribed);
            else _store.SetPaused(entry.PlatformKey, entry.SecUid, entry.Paused);
            _status.Text = $"已更新 {entry.Nickname} 的订阅状态";
            UpdateSummary();
        }
    }

    private FollowingEntry CurrentEntry()
        => _grid.CurrentRow?.DataBoundItem as FollowingEntry;

    private void SaveNote(string note)
    {
        var entry = CurrentEntry();
        if (entry == null) { _status.Text = "请先选中一位博主"; return; }
        _store.SetNote(entry.PlatformKey, entry.SecUid, note ?? "");
        entry.Note = note ?? "";
        _grid.Refresh();
        _status.Text = $"已保存 {entry.Nickname} 的备注";
    }

    private void DeleteSelected()
    {
        var entry = CurrentEntry();
        if (entry == null) { _status.Text = "请先选中要删除的博主"; return; }
        if (MessageBox.Show(this, $"确定删除 {FollowingPlatform.DisplayName(entry.PlatformKey)} 的 {entry.DisplayName}？\n已下载的本地文件不受影响。", "删除订阅",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        _store.Delete(entry.PlatformKey, entry.SecUid);
        _view.Remove(entry);
        UpdateSummary();
        _status.Text = $"已删除 {entry.Nickname}";
    }

    private void ClearCache(bool keepNotes)
    {
        if (MessageBox.Show(this,
                keepNotes ? "清除所有平台博主的追更记录（保留备注与订阅）？" : "清空全部关注与订阅数据？此操作不可撤销。",
                "清除缓存", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        _store.ClearCache(keepNotes);
        RebuildView();
        _status.Text = "缓存已清除";
    }

    private void ExportNotes()
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShortVideoDownloader");
            var path = Path.Combine(dir, "following-notes.csv");
            using (var writer = new StreamWriter(path, false, new System.Text.UTF8Encoding(true)))
            {
                writer.WriteLine("平台,昵称,账号,备注,已订阅,主页");
                foreach (var e in _store.Entries)
                    writer.WriteLine(string.Join(",",
                        Quote(FollowingPlatform.DisplayName(e.PlatformKey)), Quote(e.Nickname), Quote(e.UniqueId),
                        Quote(e.Note), e.Subscribed ? "是" : "否", Quote(e.ProfileUrl)));
            }
            _status.Text = "已导出：" + path;
        }
        catch (Exception ex) { _status.Text = "导出失败：" + ex.Message; }
    }

    private static string Quote(string s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";

    private void AddManualSubscription()
    {
        var url = Prompt("粘贴博主主页链接（支持抖音 / 小红书 / B 站）", "添加订阅");
        if (string.IsNullOrWhiteSpace(url)) return;
        string platform, id, profileUrl;
        if (!FollowingPlatform.TryParseProfileInput(url, out platform, out id, out profileUrl))
        {
            MessageBox.Show(this,
                "未能识别链接，请粘贴完整的主页链接：\n" +
                "· 抖音：https://www.douyin.com/user/MS4wLjABAAAA...\n" +
                "· 小红书：https://www.xiaohongshu.com/user/profile/…\n" +
                "· B 站：https://space.bilibili.com/123456",
                "无法识别链接", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (_store.Entries.Any(e => string.Equals(e.PlatformKey, platform, StringComparison.OrdinalIgnoreCase) &&
                                    string.Equals(e.SecUid, id, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, $"「{FollowingPlatform.DisplayName(platform)}」里已有这位博主，无需重复添加。", "提示");
            return;
        }
        var note = Prompt("备注（可留空）", "添加订阅");
        var entry = new FollowingEntry
        {
            Platform = platform,
            SecUid = id,
            Nickname = "手动订阅 " + FollowingPlatform.DisplayName(platform) + " " + id.Substring(0, Math.Min(8, id.Length)),
            Note = note ?? "",
            Subscribed = true,
            Followed = true
        };
        _store.AddManual(entry);
        _search.Text = "";
        if (!string.Equals(_platform, platform, StringComparison.OrdinalIgnoreCase)) SwitchPlatform(platform);
        else RebuildView();
        _status.Text = $"已添加 {FollowingPlatform.DisplayName(platform)} 订阅：{entry.Nickname}";
    }

    private string Prompt(string text, string title)
    {
        using (var form = new Form
        {
            Text = title, ClientSize = new Size(480, 156), StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            BackColor = Theme.Bg, Font = Theme.FontUi
        })
        {
            var label = new Label
            {
                Text = text, AutoSize = true, ForeColor = Theme.Text,
                Location = new Point(16, 14), MaximumSize = new Size(448, 0)
            };
            var input = new ThemedInput { Location = new Point(16, 48), Size = new Size(448, 36) };

            var ok = FlatButton.Primary("确定", "check");
            ok.Location = new Point(344, 102);
            ok.Size = new Size(118, 34);
            ok.DialogResult = System.Windows.Forms.DialogResult.OK;

            var cancel = FlatButton.Secondary("取消", "cancel");
            cancel.Location = new Point(218, 102);
            cancel.Size = new Size(118, 34);
            cancel.DialogResult = System.Windows.Forms.DialogResult.Cancel;

            form.Controls.AddRange(new Control[] { label, input, ok, cancel });
            form.AcceptButton = ok;
            form.CancelButton = cancel;
            return form.ShowDialog(this) == DialogResult.OK ? input.Text : null;
        }
    }

    private bool EnsureLoggedIn(string platform, string prompt)
    {
        if (LoginStateStore.IsLoggedIn(platform)) return true;
        var answer = MessageBox.Show(this, prompt, "需要登录", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer == DialogResult.Yes)
        {
            using (var login = new UiLoginForm())
            {
                for (var i = 0; i < login.PlatformCount; i++)
                    if (string.Equals(login.GetPlatformKey(i), platform, StringComparison.OrdinalIgnoreCase))
                    { login.SelectPlatform(i); break; }
                login.ShowDialog(this);
            }
            BrowserSession.RebuildAllCookies();
        }
        return LoginStateStore.IsLoggedIn(platform);
    }

    private async void SyncFollowing()
    {
        if (_syncing) return;
        if (_platform == FollowingPlatform.Xiaohongshu)
        {
            MessageBox.Show(this,
                "小红书暂不支持自动同步关注列表。\n\n" +
                "可以点「添加订阅」，粘贴小红书博主主页链接（https://www.xiaohongshu.com/user/profile/…）单独订阅；\n" +
                "订阅数据与抖音、B 站分开保存。",
                "小红书订阅", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (_platform == FollowingPlatform.Bilibili)
        {
            await SyncBilibiliAsync();
            return;
        }
        await SyncDouyinAsync();
    }

    private async Task SyncDouyinAsync()
    {
        // 优先复用软件内已有的全局登录态，避免每开一次窗口都要重新扫码。
        if (!EnsureLoggedIn(FollowingPlatform.Douyin,
                "同步关注列表需要先登录抖音。现在打开登录窗口吗？\n" +
                "（登录一次后，Cookie 会在整个软件内全局生效，之后不必重复登录）"))
        {
            _status.Text = "未登录抖音，已取消同步。";
            return;
        }

        _syncing = true;
        _syncButton.Enabled = false;
        var sync = new UiFollowingSyncForm
        {
            Headless = true,
            AutoStart = false,
            ShowInTaskbar = false
        };
        var main = MdiShell.Host?.MainForm;
        main?.AppendBackgroundLog("[同步关注] 抖音后台读取中，日志显示在主窗口「运行日志」面板。");
        sync.LogLine += line => main?.AppendBackgroundLog(line);
        sync.Completed += (_, _) =>
        {
            try
            {
                var items = sync.Items;
                if (sync.ApiResponses == 0 || items.Count == 0)
                {
                    var reason = sync.ApiResponses == 0
                        ? "未捕获关注列表接口响应（结果可能残缺）"
                        : "本次未抓到任何博主";
                    var warning = reason + "，已保留原有订阅（不会误标记取关）。" + sync.Diagnostics;
                    main?.AppendBackgroundLog("[警告] " + warning);
                    _status.Text = warning;
                }
                else
                {
                    // 只有确认读完整份关注列表（拿到最后一页或达到页面显示的总数）才更新取关状态；
                    // 否则只做增量补充，避免把未加载出来的博主误标「已取关」。
                    var complete = sync.IsComplete;
                    var added = _store.MergeFollowList(FollowingPlatform.Douyin, items, complete);
                    RebuildView();
                    var douyinCount = _store.Entries.Count(e => e.PlatformKey == FollowingPlatform.Douyin);
                    var partial = complete ? "" : "（未读完整，已保留未出现博主的原状态）";
                    var summary = $"抖音：共 {douyinCount} 位博主，新增 {added} 位{partial}  ·  {sync.Diagnostics}";
                    main?.AppendBackgroundLog("[完成] " + summary);
                    _status.Text = "同步完成：" + summary;
                }
            }
            finally
            {
                _syncing = false;
                _syncButton.Enabled = true;
                try { BeginInvoke(new Action(sync.Close)); } catch { /* ignore */ }
            }
        };
        await sync.StartAsync();
    }

    private async Task SyncBilibiliAsync()
    {
        if (!EnsureLoggedIn(FollowingPlatform.Bilibili,
                "同步 B 站关注列表需要先登录 B 站。现在打开登录窗口吗？\n" +
                "（登录一次后，Cookie 会在整个软件内全局生效）"))
        {
            _status.Text = "未登录 B 站，已取消同步。";
            return;
        }

        _syncing = true;
        _syncButton.Enabled = false;
        _status.Text = "正在读取 B 站关注列表...";
        var main = MdiShell.Host?.MainForm;
        main?.AppendBackgroundLog("[同步关注] 正在读取 B 站关注列表...");
        try
        {
            var cookieFile = LoginStateStore.CookiePath(FollowingPlatform.Bilibili);
            var log = new Progress<string>(line => main?.AppendBackgroundLog("[B站关注] " + line));
            var res = await Task.Run(() => BilibiliFollowingClient.FetchAsync(cookieFile, log, CancellationToken.None));
            var complete = res.Total <= 0 || res.Entries.Count >= res.Total;
            var added = _store.MergeFollowList(FollowingPlatform.Bilibili, res.Entries, complete);
            RebuildView();
            var count = _store.Entries.Count(e => e.PlatformKey == FollowingPlatform.Bilibili);
            var partial = complete ? "" : $"（接口 total={res.Total}，本次只拿到 {res.Entries.Count}，已保留未出现博主的原状态）";
            var summary = $"B 站（{res.UserName}）：共 {count} 位博主，新增 {added} 位{partial}";
            main?.AppendBackgroundLog("[完成] " + summary);
            _status.Text = "同步完成：" + summary;
        }
        catch (Exception ex)
        {
            var msg = "B 站关注同步失败：" + ex.Message;
            main?.AppendBackgroundLog("[警告] " + msg);
            _status.Text = msg;
        }
        finally
        {
            _syncing = false;
            _syncButton.Enabled = true;
        }
    }

    /// <summary>对当前平台已订阅且未暂停的博主逐个追更：读取主页作品，增量加入队列。</summary>
    private async Task ChaseAllAsync()
    {
        if (_platform == FollowingPlatform.Xiaohongshu)
        {
            _status.Text = "小红书暂不支持自动追更，可在首页粘贴笔记链接下载；订阅列表仍按平台分开保存。";
            return;
        }
        var targets = _store.Entries
            .Where(e => string.Equals(e.PlatformKey, _platform, StringComparison.OrdinalIgnoreCase) && e.Subscribed && !e.Paused)
            .ToList();
        if (targets.Count == 0)
        {
            _status.Text = $"「{FollowingPlatform.DisplayName(_platform)}」尚无启用的订阅，请先勾选「订阅」";
            return;
        }
        var loginPrompt = _platform == FollowingPlatform.Bilibili
            ? "追更 B 站订阅需要先登录 B 站，请先在平台页登录。"
            : "追更需要先登录抖音，请先在首页获取 Cookie。";
        if (!LoginStateStore.IsLoggedIn(_platform))
        {
            MessageBox.Show(this, loginPrompt, "需要登录", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _chaseButton.Enabled = false;
        NewItems.Clear();
        try
        {
            if (_platform == FollowingPlatform.Bilibili)
                await ChaseBilibiliAsync(targets);
            else
                await ChaseDouyinAsync(targets);
            _status.Text = $"追更完成：共新增 {NewItems.Count} 条作品（关闭窗口后加入队列）";
        }
        catch (Exception ex)
        {
            _status.Text = "追更出错：" + ex.Message;
        }
        finally
        {
            _chaseButton.Enabled = _platform != FollowingPlatform.Xiaohongshu;
        }
    }

    private async Task ChaseDouyinAsync(List<FollowingEntry> targets)
    {
        foreach (var entry in targets)
        {
            _status.Text = $"正在追更：{entry.Nickname} ...";
            var items = await ReadProfileOnceAsync(entry.ProfileUrl);
            var freshIds = items.Select(i => i.Id).ToList();
            var newIds = _store.MarkAwemes(FollowingPlatform.Douyin, entry.SecUid, freshIds);
            var newIdSet = new HashSet<string>(newIds, StringComparer.OrdinalIgnoreCase);
            foreach (var it in items.Where(i => newIdSet.Contains(i.Id)))
                NewItems.Add(it);
            _status.Text = $"{entry.Nickname}：读取 {items.Count} 条，新增 {newIds.Count} 条";
        }
    }

    private async Task ChaseBilibiliAsync(List<FollowingEntry> targets)
    {
        var service = new YtDlpService();
        var log = new Progress<string>(_ => { });
        await service.EnsureToolsAsync(log, CancellationToken.None);
        var cookie = "file:" + LoginStateStore.CookiePath(FollowingPlatform.Bilibili);
        foreach (var entry in targets)
        {
            _status.Text = $"正在追更：{entry.Nickname} ...";
            var url = entry.ProfileUrl.TrimEnd('/') + "/video";
            var items = await service.EnumerateAsync(url, cookie, 30, log, CancellationToken.None);
            var freshIds = items.Select(i => i.Id).ToList();
            var newIds = _store.MarkAwemes(FollowingPlatform.Bilibili, entry.SecUid, freshIds);
            var newIdSet = new HashSet<string>(newIds, StringComparer.OrdinalIgnoreCase);
            foreach (var it in items.Where(i => newIdSet.Contains(i.Id)))
                NewItems.Add(it);
            _status.Text = $"{entry.Nickname}：读取 {items.Count} 条，新增 {newIds.Count} 条";
        }
    }

    private static async Task<List<PlaylistEntry>> ReadProfileOnceAsync(string url)
    {
        var result = new List<PlaylistEntry>();
        var window = new UiDouyinProfileForm(url, 60, null, null, "") { AutoStart = true, ShowInTaskbar = false };
        var stopped = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        window.ReadingStopped += (_, _) => stopped.TrySetResult(true);
        window.Show();
        await Task.WhenAny(stopped.Task, Task.Delay(TimeSpan.FromSeconds(45)));
        result.AddRange(window.Items);
        try { window.Close(); } catch { /* ignore */ }
        return result;
    }
}
