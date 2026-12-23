using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using VideoDownloader.Models;
using VideoDownloader.Services;
using VideoDownloader.UI;

namespace VideoDownloader;

/// <summary>
/// 订阅关注管理窗口：对齐 Douzy following/subscriptions 的核心运行逻辑。
/// 关注列表同步 → 勾选订阅 → 增量追更（新作品加入队列）→ 备注/暂停/删除/清缓存/导出。
/// </summary>
public sealed class UiFollowingManagerForm : Form
{
    private readonly FollowingStore _store = new FollowingStore();
    private readonly BindingList<FollowingEntry> _view = new BindingList<FollowingEntry>();
    private readonly DataGridView _grid;
    private readonly ThemedInput _search;
    private readonly Label _status;
    private readonly FlatButton _syncButton, _chaseButton, _updateNoteButton;
    private readonly ThemedCheck _autoCheck;
    private readonly ThemedInput _intervalBox;

    private const string SettingsSection = "Subscription";

    /// <summary>追更读取到的新作品（主窗口据此加入下载队列）。</summary>
    public List<PlaylistEntry> NewItems { get; } = new List<PlaylistEntry>();

    public UiFollowingManagerForm()
    {
        Text = "订阅关注 · 追更管理";
        ClientSize = new Size(1120, 760);
        MinimumSize = new Size(960, 640);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg;
        Font = Theme.FontUi;
        Icon = AppIcons.MakeIcon();

        _store.Load();
        foreach (var e in _store.Entries) _view.Add(e);

        // ── 顶部工具栏 ──
        var top = new Panel { Dock = DockStyle.Top, Height = 56, BackColor = Theme.Elevated, Padding = new Padding(14, 10, 14, 6) };
        _syncButton = FlatButton.Primary("同步关注列表", "refresh");
        _syncButton.Width = 148; _syncButton.Height = Theme.Metrics.ControlHeight;
        _syncButton.Margin = new Padding(0, 0, 10, 0);
        _syncButton.Click += (_, _) => SyncFollowing();

        _chaseButton = FlatButton.Primary("追更已订阅", "download");
        _chaseButton.Width = 132; _chaseButton.Height = Theme.Metrics.ControlHeight;
        _chaseButton.Margin = new Padding(0, 0, 10, 0);
        _chaseButton.Click += async (_, _) => await ChaseAllAsync();

        _search = new ThemedInput { Width = 220, Placeholder = "搜索昵称 / 抖音号" };
        _search.Margin = new Padding(0, 0, 10, 0);
        _search.Inner.TextChanged += (_, _) => ApplyFilter();

        _autoCheck = new ThemedCheck { Text = "自动追更", Width = 108, Checked = AppSettings.File.GetBool(SettingsSection, "AutoCheck", false) };
        _autoCheck.CheckedChanged += (_, _) => AppSettings.File.Set(SettingsSection, "AutoCheck", _autoCheck.Checked.ToString());
        _intervalBox = new ThemedInput { Width = 52, Text = AppSettings.File.Get(SettingsSection, "IntervalMinutes", "60") };
        var intervalLabel = new Label { Text = "分钟/次", AutoSize = true, ForeColor = Theme.TextMuted, Padding = new Padding(8, 9, 0, 0) };

        var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Theme.Elevated };
        bar.Controls.Add(_syncButton);
        bar.Controls.Add(_chaseButton);
        bar.Controls.Add(_search);
        bar.Controls.Add(_autoCheck);
        bar.Controls.Add(_intervalBox);
        bar.Controls.Add(intervalLabel);
        top.Controls.Add(bar);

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
            EnableHeadersVisualStyles = false
        };
        _grid.Columns.Add(new DataGridViewCheckBoxColumn
        {
            HeaderText = "订阅", DataPropertyName = "Subscribed", Width = 52
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "博主", DataPropertyName = "DisplayName", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, ReadOnly = true
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "备注", DataPropertyName = "Note", Width = 180
        });
        _grid.Columns.Add(new DataGridViewCheckBoxColumn
        {
            HeaderText = "暂停", DataPropertyName = "Paused", Width = 48
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "最近追更", DataPropertyName = "LastCheckText", Width = 140, ReadOnly = true
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "已追更", DataPropertyName = "DownloadedCount", Width = 70, ReadOnly = true
        });
        _grid.DataSource = _view;
        _grid.CellContentClick += Grid_CellContentClick;
        SkinGrid(_grid);
        _skinned = true;

        // ── 底部：备注 / 删除 / 缓存 ──
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 96, BackColor = Theme.Elevated, Padding = new Padding(14, 10, 14, 8) };
        _status = new Label { Dock = DockStyle.Top, Height = 24, ForeColor = Theme.TextMuted, Text = "勾选“订阅”开启追更；双击“备注”列可直接编辑。" };

        var noteRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Theme.Elevated };
        var noteLabel = new Label { Text = "备注：", AutoSize = true, ForeColor = Theme.Text, Padding = new Padding(0, 9, 6, 0) };
        var noteInput = new ThemedInput { Width = 300, Placeholder = "选中博主后填写备注" };
        _updateNoteButton = FlatButton.Secondary("保存备注", "save");
        _updateNoteButton.Width = 110; _updateNoteButton.Margin = new Padding(10, 0, 0, 0);
        _updateNoteButton.Click += (_, _) => SaveNote(noteInput.Text);
        noteRow.Controls.Add(noteLabel);
        noteRow.Controls.Add(noteInput);
        noteRow.Controls.Add(_updateNoteButton);

        var actionRow = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Theme.Elevated };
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
        actionRow.Controls.Add(addManual);
        actionRow.Controls.Add(deleteBtn);
        actionRow.Controls.Add(clearCache);
        actionRow.Controls.Add(exportNotes);
        actionRow.Controls.Add(closeBtn);

        bottom.Controls.Add(actionRow);
        bottom.Controls.Add(noteRow);
        bottom.Controls.Add(_status);

        Controls.Add(_grid);
        Controls.Add(top);
        Controls.Add(bottom);

        // 为计算列提供显示值
        typeof(FollowingEntry).GetProperty("LastCheckText"); // 触发 JIT 解析，属性在下方分部类扩展
    }

    // FollowingEntry 是外部模型，这里用 TypeDescriptor 无法加属性；改用CellFormatting提供显示值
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
        if (!_cellsHooked) { grid.CellFormatting += Grid_CellFormatting; _cellsHooked = true; }
    }
    private bool _cellsHooked;

    private void Grid_CellContentClick(object sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0) return;
        var grid = (DataGridView)sender;
        var col = grid.Columns[e.ColumnIndex].DataPropertyName;
        var entry = grid.Rows[e.RowIndex].DataBoundItem as FollowingEntry;
        if (entry == null) return;

        // 勾选/暂停列：提交编辑后持久化
        if (col == "Subscribed" || col == "Paused")
        {
            grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            if (col == "Subscribed") _store.SetSubscribed(entry.SecUid, entry.Subscribed);
            else _store.SetPaused(entry.SecUid, entry.Paused);
            _status.Text = $"已更新 {entry.Nickname} 的订阅状态";
        }
    }

    private void ApplyFilter()
    {
        var q = (_search.Text ?? "").Trim();
        _grid.DataSource = null;
        _grid.DataSource = string.IsNullOrEmpty(q)
            ? (object)_view
            : _view.Where(e => e.Nickname.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                               e.UniqueId.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        SkinGridOnce();
    }

    private bool _skinned;
    private void SkinGridOnce()
    {
        if (_skinned) return;
        _skinned = true; // CellFormatting 已在构造时绑定，这里仅确保列样式
        SkinColumnStylesOnly();
    }
    private void SkinColumnStylesOnly()
    {
        foreach (DataGridViewColumn c in _grid.Columns)
        {
            c.HeaderCell.Style.BackColor = Theme.SurfaceAlt;
            c.HeaderCell.Style.ForeColor = Theme.HeaderText;
        }
    }

    private FollowingEntry CurrentEntry()
        => _grid.CurrentRow?.DataBoundItem as FollowingEntry;

    private void SaveNote(string note)
    {
        var entry = CurrentEntry();
        if (entry == null) { _status.Text = "请先选中一位博主"; return; }
        _store.SetNote(entry.SecUid, note ?? "");
        entry.Note = note ?? "";
        _grid.Refresh();
        _status.Text = $"已保存 {entry.Nickname} 的备注";
    }

    private void DeleteSelected()
    {
        var entry = CurrentEntry();
        if (entry == null) return;
        if (MessageBox.Show(this, $"确定删除 {entry.DisplayName}？\n已下载的本地文件不受影响。", "删除订阅",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        _store.Delete(entry.SecUid);
        _view.Remove(entry);
        _status.Text = $"已删除 {entry.Nickname}";
    }

    private void ClearCache(bool keepNotes)
    {
        if (MessageBox.Show(this,
                keepNotes ? "清除所有博主的追更记录（保留备注与订阅）？" : "清空全部关注与订阅数据？此操作不可撤销。",
                "清除缓存", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        _store.ClearCache(keepNotes);
        _view.Clear();
        if (keepNotes) foreach (var e in _store.Entries) _view.Add(e);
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
                writer.WriteLine("昵称,抖音号,备注,已订阅,主页");
                foreach (var e in _store.Entries)
                    writer.WriteLine(string.Join(",",
                        Quote(e.Nickname), Quote(e.UniqueId), Quote(e.Note),
                        e.Subscribed ? "是" : "否", Quote(e.ProfileUrl)));
            }
            _status.Text = "已导出：" + path;
        }
        catch (Exception ex) { _status.Text = "导出失败：" + ex.Message; }
    }

    private static string Quote(string s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";

    private void AddManualSubscription()
    {
        var url = Prompt("粘贴博主主页链接（https://www.douyin.com/user/...）", "添加订阅");
        if (string.IsNullOrWhiteSpace(url)) return;
        var secUid = ExtractSecUid(url);
        if (string.IsNullOrWhiteSpace(secUid))
        {
            MessageBox.Show(this, "未能从链接中解析出 sec_uid，请使用完整主页链接。", "提示");
            return;
        }
        var note = Prompt("备注（可留空）", "添加订阅");
        var entry = new FollowingEntry
        {
            SecUid = secUid, Nickname = "手动订阅 " + secUid.Substring(0, Math.Min(8, secUid.Length)),
            Note = note ?? "", Subscribed = true, Followed = false
        };
        _store.AddManual(entry);
        _view.Add(entry);
        _status.Text = $"已添加订阅：{entry.Nickname}";
    }

    private static string ExtractSecUid(string url)
    {
        var m = System.Text.RegularExpressions.Regex.Match(url, @"/user/([A-Za-z0-9_\-]+)");
        return m.Success ? m.Groups[1].Value : "";
    }

    private string Prompt(string text, string title)
    {
        using (var form = new Form
        {
            Text = title, ClientSize = new Size(480, 120), StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            BackColor = Theme.Bg, Font = Theme.FontUi
        })
        {
            var input = new ThemedInput();
            input.Location = new Point(16, 16);
            input.Size = new Size(448, 36);

            var ok = FlatButton.Primary("确定", "check");
            ok.Location = new Point(344, 68);
            ok.Size = new Size(118, 34);
            ok.DialogResult = System.Windows.Forms.DialogResult.OK;

            var cancel = FlatButton.Secondary("取消", "cancel");
            cancel.Location = new Point(218, 68);
            cancel.Size = new Size(118, 34);
            cancel.DialogResult = System.Windows.Forms.DialogResult.Cancel;

            form.Controls.AddRange(new Control[] { input, ok, cancel });
            form.AcceptButton = ok;
            form.CancelButton = cancel;
            return form.ShowDialog(this) == DialogResult.OK ? input.Text : null;
        }
    }

    private async void SyncFollowing()
    {
        // v1.1.0：优先复用软件内已有的全局登录态，避免每开一次窗口都要重新扫码。
        if (!LoginStateStore.IsLoggedIn("douyin"))
        {
            var answer = MessageBox.Show(this,
                "同步关注列表需要先登录抖音。现在打开登录窗口吗？\n" +
                "（登录一次后，Cookie 会在整个软件内全局生效，之后不必重复登录）", "需要登录",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer == DialogResult.Yes)
            {
                using (var login = new UiLoginForm())
                {
                    for (var i = 0; i < login.PlatformCount; i++)
                        if (string.Equals(login.GetPlatformKey(i), "douyin", StringComparison.OrdinalIgnoreCase))
                        { login.SelectPlatform(i); break; }
                    login.ShowDialog(this);
                }
                BrowserSession.RebuildAllCookies();
            }
            if (!LoginStateStore.IsLoggedIn("douyin"))
            {
                _status.Text = "未登录抖音，已取消同步。";
                return;
            }
        }

        // v1.2.0：后台静默读取，抓取数据实时推送到日志窗口，不再弹出浏览器。
        var sync = new UiFollowingSyncForm
        {
            Headless = true,
            AutoStart = false,
            ShowInTaskbar = false
        };
        var main = MdiShell.Host?.MainForm;
        main?.AppendBackgroundLog("[同步关注] 后台读取中，日志显示在主窗口「运行日志」面板。");
        sync.LogLine += line => main?.AppendBackgroundLog(line);
        sync.Completed += (_, _) =>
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
                var added = _store.MergeFollowList(items);
                _view.Clear();
                foreach (var e in _store.Entries.OrderBy(e => e.Followed ? 0 : 1).ThenBy(e => e.Nickname)) _view.Add(e);
                var summary = $"共 {_store.Entries.Count} 位博主，新增 {added} 位  ·  {sync.Diagnostics}";
                main?.AppendBackgroundLog("[完成] " + summary);
                _status.Text = "同步完成：" + summary;
            }
            try { BeginInvoke(new Action(sync.Close)); } catch { /* ignore */ }
        };
        await sync.StartAsync();
    }

    /// <summary>对已订阅且未暂停的博主逐个追更：读取主页作品，增量加入队列。</summary>
    private async Task ChaseAllAsync()
    {
        var targets = _store.Entries.Where(e => e.Subscribed && !e.Paused).ToList();
        if (targets.Count == 0)
        {
            _status.Text = "尚无启用的订阅，请先勾选“订阅”";
            return;
        }
        if (!LoginStateStore.IsLoggedIn("douyin"))
        {
            MessageBox.Show(this, "追更需要先登录抖音，请先在首页获取 Cookie。", "需要登录", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _chaseButton.Enabled = false;
        NewItems.Clear();
        try
        {
            foreach (var entry in targets)
            {
                _status.Text = $"正在追更：{entry.Nickname} ...";
                var items = await ReadProfileOnceAsync(entry.ProfileUrl);
                var freshIds = items.Select(i => i.Id).ToList();
                var newIds = _store.MarkAwemes(entry.SecUid, freshIds);
                var newIdSet = new HashSet<string>(newIds, StringComparer.OrdinalIgnoreCase);
                foreach (var it in items.Where(i => newIdSet.Contains(i.Id)))
                    NewItems.Add(it);
                _status.Text = $"{entry.Nickname}：读取 {items.Count} 条，新增 {newIds.Count} 条";
            }
            _status.Text = $"追更完成：共新增 {NewItems.Count} 条作品（关闭窗口后加入队列）";
        }
        catch (Exception ex)
        {
            _status.Text = "追更出错：" + ex.Message;
        }
        finally
        {
            _chaseButton.Enabled = true;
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
