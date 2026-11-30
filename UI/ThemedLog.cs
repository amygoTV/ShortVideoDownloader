using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VideoDownloader.UI
{
    /// <summary>
    /// 主题化日志面板：自绘文本行 + 自绘滚动条。
    /// 替代原生多行 TextBox —— 后者带系统白色滚动条与立体边框，深色下极其违和。
    /// 支持鼠标滚轮滚动、Ctrl+End 跳到底部、复制全部。
    /// </summary>
    public sealed class ThemedLog : Control
    {
        private readonly List<string> _lines = new List<string>();
        private int _scroll;
        private bool _hoverScroll;
        private int _hoverScrollIndex = -1;

        public ThemedLog()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Abyss;
            Font = Theme.FontMono;
            TabStop = true;
        }

        private const int LineHeight = 16;
        private const int ScrollBarWidth = 10;
        private const int PadX = 10;
        private const int PadY = 6;

        /// <summary>追加一行并自动滚到底部。</summary>
        public void AppendLine(string line)
        {
            if (line == null) return;
            _lines.Add(line);
            if (_lines.Count > 2000) _lines.RemoveRange(0, 200);
            ScrollToEnd();
            Invalidate();
        }

        public void Clear()
        {
            _lines.Clear();
            _scroll = 0;
            Invalidate();
        }

        public int LineCount => _lines.Count;

        private int MaxScroll => Math.Max(0, _lines.Count - VisibleLines);

        private int VisibleLines
            => Math.Max(1, (Height - PadY * 2) / LineHeight);

        private void ScrollToEnd() => _scroll = MaxScroll;

        public void ScrollToEndPublic() => ScrollToEnd();

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            ScrollBy(-e.Delta / 120 * 3);
            base.OnMouseWheel(e);
        }

        private void ScrollBy(int delta)
        {
            var next = _scroll + delta;
            if (next < 0) next = 0;
            if (next > MaxScroll) next = MaxScroll;
            if (next == _scroll) return;
            _scroll = next;
            Invalidate();
        }

        protected override bool IsInputKey(Keys keyData)
            => keyData == Keys.Up || keyData == Keys.Down ||
               keyData == Keys.PageUp || keyData == Keys.PageDown ||
               keyData == Keys.Home || keyData == Keys.End ||
               base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Up: ScrollBy(-1); e.Handled = true; break;
                case Keys.Down: ScrollBy(1); e.Handled = true; break;
                case Keys.PageUp: ScrollBy(-VisibleLines); e.Handled = true; break;
                case Keys.PageDown: ScrollBy(VisibleLines); e.Handled = true; break;
                case Keys.Home: _scroll = 0; Invalidate(); e.Handled = true; break;
                case Keys.End: ScrollToEnd(); Invalidate(); e.Handled = true; break;
                case Keys.A:
                    if (e.Control)
                    {
                        try { Clipboard.SetText(string.Join(Environment.NewLine, _lines)); } catch { /* ignore */ }
                        e.Handled = true;
                    }
                    break;
            }
            base.OnKeyDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var idx = ScrollThumbIndex(e.X, e.Y);
            if (idx != _hoverScrollIndex)
            {
                _hoverScrollIndex = idx;
                _hoverScroll = idx >= 0;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hoverScroll = false;
            _hoverScrollIndex = -1;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var idx = ScrollThumbIndex(e.X, e.Y);
            if (idx >= 0) ScrollBy(idx == 0 ? -VisibleLines : VisibleLines);
            else Focus();
        }

        private int ScrollThumbIndex(int x, int y)
        {
            if (MaxScroll <= 0) return -1;
            var barX = Width - ScrollBarWidth;
            if (x < barX) return -1;
            var trackH = Height - PadY * 2;
            var thumbH = Math.Max(24, (int)(trackH * (VisibleLines / (float)_lines.Count)));
            var maxTop = trackH - thumbH;
            var top = PadY + (maxTop <= 0 ? 0 : (int)(maxTop * (_scroll / (float)MaxScroll)));
            if (y >= top && y <= top + thumbH) return 1;
            if (y < top) return 0;
            return 2;
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Abyss;
            ForeColor = Theme.LogText;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Abyss);

            var textWidth = Width - PadX * 2 - ScrollBarWidth;
            var visible = VisibleLines;

            for (var i = 0; i < visible; i++)
            {
                var index = _scroll + i;
                if (index >= _lines.Count) break;
                var y = PadY + i * LineHeight;
                var line = _lines[index];
                // 时间戳用弱化色，正文用日志色，形成层次
                var color = Theme.LogText;
                if (line.StartsWith("[", StringComparison.Ordinal))
                {
                    var close = line.IndexOf(']');
                    if (close > 0)
                    {
                        UiPaint.DrawTextLeft(g, line.Substring(0, close + 1), Font,
                            new Rectangle(PadX, y, textWidth, LineHeight), Theme.TextMuted);
                        UiPaint.DrawTextLeft(g, line.Substring(close + 1), Font,
                            new Rectangle(PadX + TextRenderer.MeasureText(line.Substring(0, close + 1), Font).Width,
                                y, textWidth, LineHeight), color);
                        continue;
                    }
                }
                UiPaint.DrawTextLeft(g, line, Font, new Rectangle(PadX, y, textWidth, LineHeight), color);
            }

            if (_lines.Count == 0)
            {
                UiPaint.DrawTextLeft(g, "—", Font,
                    new Rectangle(PadX, PadY, textWidth, LineHeight), Theme.TextMuted);
            }

            // 自绘滚动条
            if (MaxScroll > 0)
            {
                var barX = Width - ScrollBarWidth;
                var track = new Rectangle(barX + 3, PadY, 4, Height - PadY * 2);
                UiPaint.FillRoundRect(g, track, 2, Theme.SurfaceAlt);

                var trackH = track.Height;
                var thumbH = Math.Max(24, (int)(trackH * (visible / (float)_lines.Count)));
                var maxTop = trackH - thumbH;
                var top = track.Y + (maxTop <= 0 ? 0 : (int)(maxTop * (_scroll / (float)MaxScroll)));
                var thumb = new Rectangle(barX + 3, top, 4, thumbH);
                UiPaint.FillRoundRect(g, thumb, 2,
                    _hoverScroll ? Theme.BorderStrong : Theme.TextMuted);
            }
        }
    }

    /// <summary>
    /// 主题化日期字段：文本展示 + 自绘日历弹层。
    /// 替代原生 DateTimePicker —— 后者在深色主题下自带系统白色下拉按钮与日历图标。
    /// </summary>
    public sealed class ThemedDateField : Control
    {
        private DateTime _value = DateTime.Today;
        private bool _hover;
        private Form _popup;
        private ThemedCalendar _calendar;

        public ThemedDateField()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.SurfaceAlt;
            Font = Theme.FontUi;
            Height = Theme.Metrics.ControlHeight;
            Cursor = Cursors.Hand;
            TabStop = true;
            MouseEnter += (_, _) => { _hover = true; Invalidate(); };
            MouseLeave += (_, _) => { _hover = false; Invalidate(); };
            GotFocus += (_, _) => Invalidate();
            LostFocus += (_, _) => Invalidate();
        }

        /// <summary>显示格式。</summary>
        public string Format { get; set; } = "yyyy-MM-dd";

        /// <summary>字段前缀标签（如「从」「至」）。</summary>
        public string Prefix { get; set; } = string.Empty;

        public DateTime Value
        {
            get => _value;
            set
            {
                var v = value;
                if (v < MinDate) v = MinDate;
                if (v > MaxDate) v = MaxDate;
                if (_value == v) return;
                _value = v;
                if (_calendar != null) _calendar.SelectedDate = v;
                Invalidate();
            }
        }

        public DateTime MinDate { get; set; } = DateTime.MinValue;

        public DateTime MaxDate { get; set; } = DateTime.MaxValue;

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

            var text = _value.ToString(Format);
            var prefix = string.IsNullOrEmpty(Prefix) ? string.Empty : Prefix + " ";
            var prefixW = string.IsNullOrEmpty(prefix)
                ? 0
                : TextRenderer.MeasureText(prefix, Font).Width;
            if (!string.IsNullOrEmpty(prefix))
                UiPaint.DrawTextLeft(g, prefix, Font,
                    new Rectangle(11, 0, prefixW + 2, Height),
                    Enabled ? Theme.TextMuted : Theme.DisabledText);

            UiPaint.DrawTextLeft(g, text, Font,
                new Rectangle(11 + prefixW, 0, Math.Max(10, Width - 42 - prefixW), Height),
                Enabled ? Theme.Text : Theme.DisabledText);

            UiPaint.DrawCalendar(g, new Rectangle(Width - 24, (Height - 13) / 2, 13, 13),
                Enabled ? Theme.TextMuted : Theme.DisabledText);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Enabled) return;
            if (_popup != null && _popup.Visible) { ClosePopup(); return; }
            OpenPopup();
        }

        protected override bool IsInputKey(Keys keyData)
            => keyData == Keys.Enter || keyData == Keys.Space ||
               keyData == Keys.Down || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space || e.KeyCode == Keys.Down)
            {
                if (!(_popup?.Visible ?? false)) { OpenPopup(); e.Handled = true; }
                return;
            }
            if (e.KeyCode == Keys.Escape && (_popup?.Visible ?? false))
            {
                ClosePopup();
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }

        private void OpenPopup()
        {
            ClosePopup();

            // 弹层生命周期铁律：Form.Close() 是 PostMessage(WM_CLOSE)，异步销毁。
            // 关闭请求发出后弹层仍会收到 WM_PAINT，因此回调只能依赖
            // 「局部捕获的实例」与 sender，禁止读 _popup / _calendar 字段。
            var calendar = new ThemedCalendar
            {
                MinDate = MinDate,
                MaxDate = MaxDate,
                SelectedDate = _value,
                BackColor = Theme.Surface
            };
            calendar.DatePicked += (_, d) =>
            {
                Value = d;
                ClosePopup();
            };
            calendar.Dismissed += (_, _) => ClosePopup();
            _calendar = calendar;

            var popup = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                BackColor = Theme.Surface,
                MinimizeBox = false,
                MaximizeBox = false,
                Width = calendar.Width + 2,
                Height = calendar.Height + 2
            };
            _popup = popup;
            popup.Controls.Add(calendar);
            calendar.Dock = DockStyle.Fill;
            popup.Paint += (_, e) =>
                UiPaint.DrawRoundRect(e.Graphics, new Rectangle(0, 0, popup.Width - 1, popup.Height - 1),
                    Theme.Metrics.RadiusControl, Theme.BorderStrong, 1F);
            popup.Deactivate += (_, _) => ClosePopup();
            popup.FormClosed += (_, _) =>
            {
                if (ReferenceEquals(_popup, popup))
                {
                    _popup = null;
                    _calendar = null;
                }
            };

            var screen = PointToScreen(new Point(0, Height + 2));
            var work = Screen.FromPoint(screen).WorkingArea;
            var x = Math.Min(screen.X, work.Right - popup.Width);
            var y = screen.Y;
            if (y + popup.Height > work.Bottom) y = Math.Max(work.Top, screen.Y - popup.Height - Height - 4);
            popup.Location = new Point(x, y);
            popup.Show(this);
            calendar.Focus();
        }

        private void ApplyPopupTheme()
        {
            var p = _popup;
            if (p == null) return;
            p.BackColor = Theme.Surface;
            _calendar?.ApplyTheme();
        }

        private void ClosePopup()
        {
            // 不在这里置 null：Close() 是异步销毁的，弹层在真正销毁前仍会收到 Paint，
            // 提前置空会让回调读到 null。字段清理统一交给 popup.FormClosed。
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
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                var p = _popup;
                _popup = null;
                _calendar = null;
                if (p != null && !p.IsDisposed)
                {
                    try { p.Dispose(); } catch { /* ignore */ }
                }
            }
            base.Dispose(disposing);
        }
    }
}
