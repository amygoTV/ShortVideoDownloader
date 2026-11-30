using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VideoDownloader.UI
{
    // ══════════════════════════════════════════════════════════════
    //  自绘主题控件库
    //  解决 WinForms 原生控件在深色主题下遗留的白色系统元素：
    //  ComboBox 箭头 / TextBox 立体边框 / CheckBox 方块 / RadioButton 圆点
    //  / ProgressBar 轨道 / TabControl 页签条 / TextBox 滚动条。
    //  全部按设计令牌绘制，明暗主题实时联动，并补齐键盘焦点与无障碍语义。
    // ══════════════════════════════════════════════════════════════

    /// <summary>下拉项：显示友好文字，内部保留 tag 值。</summary>
    public sealed class ComboOption
    {
        public string Text { get; }
        public string Tag { get; }
        public ComboOption(string text, string tag) { Text = text; Tag = tag; }
        public override string ToString() => Text;
    }

    /// <summary>
    /// 主题化输入框：无边框文本框 + 自绘圆角外框 + 聚焦光环。
    /// 解决原生 TextBox 的 3D 立体白边与系统滚动条在深色下的违和。
    /// </summary>
    public class ThemedInput : Panel
    {
        private readonly TextBox _box;
        private bool _hover;

        public ThemedInput(bool multiline = false, bool readOnly = false)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.SurfaceAlt;
            Padding = new Padding(10, multiline ? 6 : 0, 10, multiline ? 6 : 0);
            // 自绘控件默认高度为 0，必须显式给出，否则在 FlowLayoutPanel 中被压扁
            Height = multiline ? 64 : Theme.Metrics.ControlHeight;

            _box = new TextBox
            {
                Multiline = multiline,
                ReadOnly = readOnly,
                BorderStyle = BorderStyle.None,
                BackColor = Theme.SurfaceAlt,
                ForeColor = Theme.Text,
                Font = Theme.FontUi,
                // 原生滚动条在深色下为白色，改为无滚动条并保留滚轮可用
                ScrollBars = multiline ? ScrollBars.None : ScrollBars.None,
                AcceptsReturn = multiline,
                TabStop = true
            };
            _box.TextChanged += (_, _) => Invalidate();
            _box.GotFocus += (_, _) => Invalidate();
            _box.LostFocus += (_, _) => Invalidate();
            _box.MouseEnter += (_, _) => { _hover = true; Invalidate(); };
            _box.MouseLeave += (_, _) => { _hover = false; Invalidate(); };
            EnabledChanged += (_, _) => SyncEnabledState();
            Controls.Add(_box);
            Resize += (_, _) => LayoutBox();
            LayoutBox();
        }

        /// <summary>内部原生文本框（日志追加、选区等高级操作使用）。</summary>
        public TextBox Inner => _box;

        private void LayoutBox()
        {
            if (Multiline)
            {
                _box.Dock = DockStyle.Fill;
                return;
            }
            // 单行：垂直居中，避免文字贴边
            _box.Dock = DockStyle.None;
            _box.Width = Math.Max(10, Width - Padding.Horizontal);
            _box.Height = _box.PreferredHeight;
            _box.Location = new Point(Padding.Left,
                Math.Max(0, (Height - _box.PreferredHeight) / 2));
        }

        /// <summary>是否多行。</summary>
        public bool Multiline
        {
            get => _box.Multiline;
            set
            {
                _box.Multiline = value;
                Padding = new Padding(10, value ? 6 : 0, 10, value ? 6 : 0);
                LayoutBox();
                Invalidate();
            }
        }

        public bool ReadOnly
        {
            get => _box.ReadOnly;
            set { _box.ReadOnly = value; Invalidate(); }
        }

        public override string Text
        {
            get => _box.Text;
            set => _box.Text = value;
        }

        public string Placeholder { get; set; } = string.Empty;

        public void Clear() => _box.Clear();

        public void AppendText(string s) => _box.AppendText(s);

        public int SelectionStart
        {
            get => _box.SelectionStart;
            set => _box.SelectionStart = value;
        }

        public int TextLength => _box.TextLength;

        public void ScrollToCaret() => _box.ScrollToCaret();

        // net48 的 Control.Enabled 不可 override；通过 EnabledChanged 同步内部文本框状态
        private void SyncEnabledState()
        {
            _box.Enabled = base.Enabled;
            Invalidate();
        }

        public void ApplyTheme()
        {
            _box.BackColor = Theme.SurfaceAlt;
            _box.ForeColor = Enabled ? Theme.Text : Theme.DisabledText;
            BackColor = Theme.SurfaceAlt;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Theme.SurfaceAlt);

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            UiPaint.FillRoundRect(g, rect, Theme.Metrics.RadiusControl, Theme.SurfaceAlt);

            var border = !Enabled ? Theme.Border
                : _box.Focused ? Theme.FocusRing
                : _hover ? Theme.BorderStrong
                : Theme.BorderStrong;
            UiPaint.DrawRoundRect(g, rect, Theme.Metrics.RadiusControl, border, _box.Focused ? 1.6F : 1F);

            if (_box.Focused && Enabled)
                UiPaint.DrawGlow(g, rect, Theme.Metrics.RadiusControl, Theme.FocusRing, 0x33, 4);

            if (string.IsNullOrEmpty(_box.Text) && !string.IsNullOrEmpty(Placeholder))
                UiPaint.DrawTextLeft(g, Placeholder, _box.Font,
                    new Rectangle(Padding.Left, 0, Width - Padding.Horizontal, Height),
                    Theme.TextMuted);
        }
    }

    /// <summary>
    /// 主题化下拉框：完全自绘，弹层为无边框窗体 + 自绘列表。
    /// 彻底消除原生 ComboBox 的白色箭头按钮与 3D 边框。
    /// </summary>
    public sealed class ThemedCombo : Control
    {
        private readonly List<ComboOption> _options = new();
        private int _selectedIndex = -1;
        private bool _hover;
        private Form _popup;
        private ListBox _list;

        public ThemedCombo()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.SurfaceAlt;
            Font = Theme.FontUi;
            Height = Theme.Metrics.ControlHeight;
            TabStop = true;
            Cursor = Cursors.Hand;
            MouseEnter += (_, _) => { _hover = true; Invalidate(); };
            MouseLeave += (_, _) => { _hover = false; Invalidate(); };
            GotFocus += (_, _) => Invalidate();
            LostFocus += (_, _) => Invalidate();
        }

        /// <summary>当前选中项的 tag。</summary>
        public string SelectedTag
            => _selectedIndex >= 0 && _selectedIndex < _options.Count ? _options[_selectedIndex].Tag : null;

        public int SelectedIndex
        {
            get => _selectedIndex;
            set
            {
                var v = value;
                if (v < -1 || v >= _options.Count) v = -1;
                if (_selectedIndex == v) return;
                _selectedIndex = v;
                SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
                Invalidate();
            }
        }

        public event EventHandler SelectedIndexChanged;

        /// <summary>重设选项并保持当前 tag（tag 不存在时回退到第一项）。</summary>
        public void SetOptions(IEnumerable<ComboOption> options, string keepTag = null)
        {
            var list = new List<ComboOption>();
            if (options != null) list.AddRange(options);
            _options.Clear();
            _options.AddRange(list);

            var idx = -1;
            if (!string.IsNullOrEmpty(keepTag))
                idx = _options.FindIndex(o => string.Equals(o.Tag, keepTag, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) idx = _options.Count > 0 ? 0 : -1;
            _selectedIndex = idx;
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }

        /// <summary>按 tag 选中。</summary>
        public bool SelectTag(string tag)
        {
            var idx = _options.FindIndex(o => string.Equals(o.Tag, tag, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) return false;
            SelectedIndex = idx;
            return true;
        }

        public void ApplyTheme()
        {
            BackColor = Theme.SurfaceAlt;
            ForeColor = Theme.Text;
            Invalidate();
            if (_popup != null && _popup.Visible) ApplyPopupTheme();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Theme.SurfaceAlt);

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            UiPaint.FillRoundRect(g, rect, Theme.Metrics.RadiusControl, Theme.SurfaceAlt);

            var border = !Enabled ? Theme.Border
                : Focused ? Theme.FocusRing
                : _hover ? Theme.BorderStrong
                : Theme.BorderStrong;
            UiPaint.DrawRoundRect(g, rect, Theme.Metrics.RadiusControl, border, Focused ? 1.6F : 1F);
            if (Focused && Enabled)
                UiPaint.DrawGlow(g, rect, Theme.Metrics.RadiusControl, Theme.FocusRing, 0x33, 4);

            var text = _selectedIndex >= 0 && _selectedIndex < _options.Count
                ? _options[_selectedIndex].Text : string.Empty;
            var textColor = !Enabled ? Theme.DisabledText : Theme.Text;

            var arrowRect = new Rectangle(Width - 26, (Height - 14) / 2, 14, 14);
            var textRect = new Rectangle(11, 0, Math.Max(10, arrowRect.X - 15), Height);
            UiPaint.DrawTextLeft(g, text, Font, textRect, textColor, TextFormatFlags.EndEllipsis);
            UiPaint.DrawChevron(g, arrowRect, !Enabled ? Theme.DisabledText : Theme.TextMuted);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Enabled) return;
            if (_popup != null && _popup.Visible) { ClosePopup(); return; }
            OpenPopup();
        }

        protected override bool IsInputKey(Keys keyData)
            => keyData == Keys.Down || keyData == Keys.Up ||
               keyData == Keys.F4 || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (!Enabled) { base.OnKeyDown(e); return; }
            switch (e.KeyCode)
            {
                case Keys.Down:
                case Keys.F4:
                    if (e.Alt || e.KeyCode == Keys.F4 || !(_popup?.Visible ?? false))
                    { OpenPopup(); e.Handled = true; e.SuppressKeyPress = true; }
                    break;
                case Keys.Up:
                    if (_selectedIndex > 0) { SelectedIndex = _selectedIndex - 1; e.Handled = true; }
                    break;
                case Keys.Escape:
                    if (_popup?.Visible ?? false) { ClosePopup(); e.Handled = true; }
                    break;
                case Keys.Enter:
                case Keys.Space:
                    if (!(_popup?.Visible ?? false)) { OpenPopup(); e.Handled = true; }
                    break;
            }
            base.OnKeyDown(e);
        }

        private void OpenPopup()
        {
            if (_options.Count == 0) return;
            ClosePopup();

            // 弹层生命周期铁律：Form.Close() 是 PostMessage(WM_CLOSE)，异步销毁。
            // 关闭请求发出后弹层仍会收到 WM_PAINT / WM_MOUSEMOVE，
            // 因此所有回调只能依赖「局部捕获的实例」与 sender，禁止读 _popup / _list 字段
            // （否则会抛空引用，表现为点击下拉框/切换主题时随机崩溃）。
            var list = new ListBox
            {
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 28,
                BorderStyle = BorderStyle.None,
                IntegralHeight = false,
                Font = Font,
                BackColor = Theme.Surface,
                ForeColor = Theme.Text
            };
            foreach (var o in _options) list.Items.Add(o);
            list.SelectedIndex = _selectedIndex;
            list.DrawItem += List_DrawItem;
            list.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Escape) { ClosePopup(); e.Handled = true; }
            };
            list.SelectedIndexChanged += (sender, _) =>
            {
                var lb = sender as ListBox;
                if (lb == null || lb.SelectedIndex < 0) return;
                SelectedIndex = lb.SelectedIndex;
            };
            _list = list;

            var popup = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                BackColor = Theme.Surface,
                MinimizeBox = false,
                MaximizeBox = false,
                Width = Math.Max(Width, 160),
                Height = Math.Min(_options.Count * 28 + 8, 300)
            };
            _popup = popup;
            popup.Controls.Add(list);
            list.Dock = DockStyle.Fill;
            popup.Paint += (_, e) =>
                UiPaint.DrawRoundRect(e.Graphics, new Rectangle(0, 0, popup.Width - 1, popup.Height - 1),
                    Theme.Metrics.RadiusControl, Theme.BorderStrong, 1F);
            popup.Deactivate += (_, _) => ClosePopup();
            popup.FormClosed += (_, _) =>
            {
                if (ReferenceEquals(_popup, popup))
                {
                    _popup = null;
                    _list = null;
                }
            };

            var screen = PointToScreen(new Point(0, Height + 2));
            var work = Screen.FromPoint(screen).WorkingArea;
            var x = Math.Min(screen.X, work.Right - popup.Width);
            var y = screen.Y;
            if (y + popup.Height > work.Bottom) y = Math.Max(work.Top, screen.Y - popup.Height - Height - 4);
            popup.Location = new Point(x, y);
            popup.Show(this);
            list.Focus();
        }

        private void ApplyPopupTheme()
        {
            var p = _popup;
            if (p == null) return;
            p.BackColor = Theme.Surface;
            if (_list != null)
            {
                _list.BackColor = Theme.Surface;
                _list.ForeColor = Theme.Text;
            }
            p.Invalidate();
        }

        private void List_DrawItem(object sender, DrawItemEventArgs e)
        {
            var g = e.Graphics;
            if (e.Index < 0 || e.Index >= _options.Count) return;
            var opt = _options[e.Index];
            var bounds = new Rectangle(e.Bounds.X + 2, e.Bounds.Y + 2,
                Math.Max(0, e.Bounds.Width - 4), Math.Max(0, e.Bounds.Height - 4));

            if ((e.State & DrawItemState.Selected) == DrawItemState.Selected)
                UiPaint.FillRoundRect(g, bounds, Theme.Metrics.RadiusControl, Theme.ActiveOverlay);

            UiPaint.DrawTextLeft(g, opt.Text, Font,
                new Rectangle(bounds.X + 8, bounds.Y, bounds.Width - 12, bounds.Height),
                Theme.Text, TextFormatFlags.EndEllipsis);
        }

        private void ClosePopup()
        {
            // 不在这里置 null：Close() 是异步销毁的，弹层在真正销毁前仍会收到
            // Paint / MouseMove，提前置空会让回调读到 null。
            // 字段清理统一交给 popup.FormClosed。
            var p = _popup;
            if (p != null && !p.IsDisposed)
            {
                try
                {
                    // 先 Hide 再 Close：Close() 是异步的，只 Close 不 Hide 时
                    // 弹层在真正销毁前仍会拦截下一次点击。
                    p.Hide();
                    p.Close();
                }
                catch { /* 弹层可能正在销毁 */ }
            }
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                var p = _popup;
                _popup = null;
                _list = null;
                if (p != null && !p.IsDisposed)
                {
                    try { p.Dispose(); } catch { /* ignore */ }
                }
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>主题化进度条：圆角轨道 + 霓虹填充，替代原生白色轨道。</summary>
    public sealed class ThemedProgress : Control
    {
        private int _value;
        private int _maximum = 100;
        private int _minimum;

        public ThemedProgress()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.SurfaceAlt;
            Height = 8;
        }

        public int Value
        {
            get => _value;
            set { _value = Math.Max(_minimum, Math.Min(_maximum, value)); Invalidate(); }
        }

        public int Maximum
        {
            get => _maximum;
            set { _maximum = Math.Max(1, value); _value = Math.Min(_value, _maximum); Invalidate(); }
        }

        public int Minimum
        {
            get => _minimum;
            set { _minimum = value; Invalidate(); }
        }

        public void ApplyTheme()
        {
            BackColor = Theme.SurfaceAlt;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Theme.SurfaceAlt);

            var track = new Rectangle(0, 0, Width, Height);
            UiPaint.FillRoundRect(g, track, Height / 2, Theme.SurfaceAlt);

            var range = Math.Max(1, _maximum - _minimum);
            var ratio = Math.Max(0, Math.Min(1, (_value - _minimum) / (float)range));
            var fillW = (int)(Width * ratio);
            if (fillW > 0)
            {
                var fill = new Rectangle(0, 0, Math.Max(Height, fillW), Height);
                using (var path = UiPaint.RoundRect(fill, Height / 2))
                using (var brush = new LinearGradientBrush(fill, Theme.Cyan,
                    Color.FromArgb(0x7D, 0xE9, 0xF7), LinearGradientMode.Horizontal))
                    g.FillPath(brush, path);
            }
        }
    }

    /// <summary>主题化复选框：自绘圆角方框 + 对勾，勾选态形状可辨。</summary>
    public sealed class ThemedCheck : Control
    {
        private bool _checked;
        private bool _hover;

        public ThemedCheck()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Theme.FontUi;
            Height = Theme.Metrics.ControlHeight;
            Cursor = Cursors.Hand;
            MouseEnter += (_, _) => { _hover = true; Invalidate(); };
            MouseLeave += (_, _) => { _hover = false; Invalidate(); };
        }

        public bool Checked
        {
            get => _checked;
            set { if (_checked == value) return; _checked = value; CheckedChanged?.Invoke(this, EventArgs.Empty); Invalidate(); }
        }

        public event EventHandler CheckedChanged;

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (Enabled) Checked = !Checked;
        }

        public void ApplyTheme() => Invalidate();

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Theme.Surface);

            var box = new Rectangle(0, (Height - 16) / 2, 16, 16);
            var accent = Theme.Accent;
            if (_checked)
            {
                UiPaint.FillRoundRect(g, box, 4, accent);
                using (var pen = new Pen(Color.White, 2F))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLines(pen, new[]
                    {
                        new PointF(box.X + 4, box.Y + 8.5f),
                        new PointF(box.X + 6.8f, box.Y + 11.5f),
                        new PointF(box.X + 12, box.Y + 5)
                    });
                }
            }
            else
            {
                UiPaint.FillRoundRect(g, box, 4, Theme.SurfaceAlt);
                UiPaint.DrawRoundRect(g, box, 4, _hover ? Theme.BorderStrong : Theme.BorderStrong, 1.2F);
            }

            if (!string.IsNullOrEmpty(Text))
                UiPaint.DrawTextLeft(g, Text, Font,
                    new Rectangle(22, 0, Math.Max(10, Width - 24), Height),
                    Enabled ? Theme.Text : Theme.DisabledText);
        }
    }

    /// <summary>主题化单选按钮：自绘圆环 + 实心圆点。</summary>
    public sealed class ThemedRadio : Control
    {
        private static readonly Dictionary<string, List<ThemedRadio>> Groups =
            new Dictionary<string, List<ThemedRadio>>(StringComparer.Ordinal);

        private bool _checked;
        private bool _hover;
        private string _group = "default";

        public ThemedRadio()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Theme.FontUi;
            Height = Theme.Metrics.ControlHeight;
            Cursor = Cursors.Hand;
            MouseEnter += (_, _) => { _hover = true; Invalidate(); };
            MouseLeave += (_, _) => { _hover = false; Invalidate(); };
        }

        /// <summary>分组键：同组互斥。</summary>
        public string Group
        {
            get => _group;
            set
            {
                if (_group == value) return;
                if (Groups.TryGetValue(_group, out var old))
                    old.Remove(this);
                _group = value;
                if (!Groups.TryGetValue(_group, out var list))
                {
                    list = new List<ThemedRadio>();
                    Groups[_group] = list;
                }
                list.Add(this);
            }
        }

        public bool Checked
        {
            get => _checked;
            set
            {
                if (_checked == value) return;
                _checked = value;
                if (_checked && Groups.TryGetValue(_group, out var list))
                    foreach (var r in list)
                        if (!ReferenceEquals(r, this) && r._checked)
                        {
                            r._checked = false;
                            r.CheckedChanged?.Invoke(r, EventArgs.Empty);
                            r.Invalidate();
                        }
                CheckedChanged?.Invoke(this, EventArgs.Empty);
                Invalidate();
            }
        }

        public event EventHandler CheckedChanged;

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (Enabled) Checked = true;
        }

        public void ApplyTheme() => Invalidate();

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Theme.Surface);

            var box = new Rectangle(1, (Height - 16) / 2, 16, 16);
            UiPaint.FillRoundRect(g, box, 8, Theme.SurfaceAlt);
            if (_checked)
            {
                UiPaint.DrawRoundRect(g, box, 8, Theme.Accent, 1.8F);
                var dot = new Rectangle(box.X + 4, box.Y + 4, 8, 8);
                using (var brush = new SolidBrush(Theme.Accent))
                    g.FillEllipse(brush, dot);
            }
            else
            {
                UiPaint.DrawRoundRect(g, box, 8, _hover ? Theme.BorderStrong : Theme.BorderStrong, 1.2F);
            }

            if (!string.IsNullOrEmpty(Text))
                UiPaint.DrawTextLeft(g, Text, Font,
                    new Rectangle(23, 0, Math.Max(10, Width - 25), Height),
                    Enabled ? Theme.Text : Theme.DisabledText);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && Groups.TryGetValue(_group, out var list))
                list.Remove(this);
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// 主题化标签页容器：自绘页签条（霓虹下划线指示）+ 内容区。
    /// 替代原生 TabControl —— 后者在深色主题下页签条恒为系统白色。
    /// </summary>
    public sealed class ThemedTabs : Panel
    {
        private sealed class Entry
        {
            public string Title;
            public Control Content;
            public TabButton Button;
        }

        private readonly List<Entry> _entries = new();
        private readonly Panel _strip;
        private readonly Panel _host;
        private int _selected;

        public ThemedTabs()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Surface;
            // 注意：不要设置 MinimumSize。
            // 本控件放在 TableLayoutPanel 的 Percent 行中，若 MinimumSize 超过该行实际
            // 分配到的高度，TLP 会让控件溢出，从而压到下方卡片上（历史 Bug）。
            // 队列区高度改由主窗体的 MinimumSize 与固定行高度共同保障。

            _strip = new Panel
            {
                Dock = DockStyle.Top,
                Height = 38,
                BackColor = Theme.Surface,
                Tag = "surface"
            };
            // 页签条底部分隔线：让"页签"与"表格内容"在视觉上分层
            _strip.Paint += (_, e) =>
            {
                using (var pen = new Pen(Theme.Border))
                    e.Graphics.DrawLine(pen, 0, _strip.Height - 1, _strip.Width, _strip.Height - 1);
            };
            _host = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Surface,
                Tag = "surface"
            };

            Controls.Add(_host);
            Controls.Add(_strip);
        }

        public int SelectedIndex
        {
            get => _selected;
            set
            {
                if (_selected == value) return;
                _selected = value;
                ShowSelected();
            }
        }

        /// <summary>添加标签页。</summary>
        public void AddTab(string title, Control content)
        {
            var button = new TabButton(title);
            button.Click += (_, _) =>
            {
                SelectedIndex = _entries.FindIndex(e => ReferenceEquals(e.Button, button));
            };
            _strip.Controls.Add(button);
            button.Left = _entries.Count == 0 ? 0
                : _entries[_entries.Count - 1].Button.Right + 2;

            content.Dock = DockStyle.Fill;
            content.Visible = false;
            _host.Controls.Add(content);

            _entries.Add(new Entry { Title = title, Content = content, Button = button });
            if (_entries.Count == 1) ShowSelected();
        }

        public void SetTabText(int index, string text)
        {
            if (index < 0 || index >= _entries.Count) return;
            _entries[index].Title = text;
            _entries[index].Button.Text = text;
        }

        private void ShowSelected()
        {
            for (var i = 0; i < _entries.Count; i++)
            {
                _entries[i].Content.Visible = i == _selected;
                _entries[i].Button.Active = i == _selected;
            }
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Surface;
            _strip.BackColor = Theme.Surface;
            _host.BackColor = Theme.Surface;
            foreach (var e in _entries)
            {
                e.Button.ApplyTheme();
                e.Content.BackColor = Theme.Surface;
            }
            Invalidate();
        }

        /// <summary>页签按钮：真实 Button 语义，支持 Tab 聚焦与 Space/Enter 激活。</summary>
        private sealed class TabButton : Control
        {
            private bool _active;
            private bool _hover;

            public TabButton(string title)
            {
                Text = title;
                Font = Theme.FontButton;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                         ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                Width = Math.Max(96, TextRenderer.MeasureText(title, Font).Width + 34);
                Height = 38;
                Cursor = Cursors.Hand;
                TabStop = true;
                MouseEnter += (_, _) => { _hover = true; Invalidate(); };
                MouseLeave += (_, _) => { _hover = false; Invalidate(); };
                GotFocus += (_, _) => Invalidate();
                LostFocus += (_, _) => Invalidate();
            }

            public bool Active
            {
                get => _active;
                set { _active = value; Invalidate(); }
            }

            public void ApplyTheme() => Invalidate();

            protected override bool IsInputKey(Keys keyData)
                => keyData == Keys.Space || keyData == Keys.Enter || base.IsInputKey(keyData);

            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
                {
                    OnClick(EventArgs.Empty);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                }
                base.OnKeyDown(e);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Theme.Surface);

                var color = _active ? Theme.AccentText
                    : _hover ? Theme.Text
                    : Theme.TextMuted;
                UiPaint.DrawTextCentered(g, Text, Font, new Rectangle(0, 0, Width, Height - 3), color);

                if (_active)
                {
                    var bar = new Rectangle(10, Height - 3, Width - 20, 2);
                    UiPaint.FillRoundRect(g, bar, 1, Theme.Cyan);
                }
                else if (_hover)
                {
                    var bar = new Rectangle(10, Height - 2, Width - 20, 1);
                    UiPaint.FillRoundRect(g, bar, 1, Theme.Border);
                }

                if (Focused)
                {
                    var ring = new Rectangle(1, 1, Width - 3, Height - 3);
                    UiPaint.DrawRoundRect(g, ring, 4, Theme.FocusRing, 1.6F);
                }
            }
        }
    }
}
