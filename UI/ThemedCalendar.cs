using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace VideoDownloader.UI
{
    /// <summary>
    /// 主题化月历：完全自绘的月份网格。
    /// 替代原生 MonthCalendar / DateTimePicker —— 后者由操作系统绘制，
    /// 在深色主题下必然残留白色下拉按钮与日历图标。
    /// 支持：上/下月切换、今天、点击选日、方向键移动、Enter 选中、Esc 取消。
    /// </summary>
    public sealed class ThemedCalendar : Control
    {
        private const int CellW = 34;
        private const int CellH = 27;
        private const int HeaderH = 36;
        private const int WeekH = 24;
        private const int Pad = 8;

        private DateTime _month;
        private DateTime _hover;
        private DateTime _today;

        public ThemedCalendar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Theme.FontUi;
            BackColor = Theme.Surface;
            _month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            _today = DateTime.Today;
            Width = Pad * 2 + CellW * 7;
            Height = Pad * 2 + HeaderH + WeekH + CellH * 6;
            TabStop = true;
        }

        /// <summary>当前选中的日期。</summary>
        public DateTime SelectedDate { get; set; } = DateTime.Today;

        public DateTime MinDate { get; set; } = DateTime.MinValue;

        public DateTime MaxDate { get; set; } = DateTime.MaxValue;

        /// <summary>日期被选中时触发。</summary>
        public event EventHandler<DateTime> DatePicked;

        /// <summary>是否应关闭弹层（选中日期或按 Esc）。</summary>
        public event EventHandler Dismissed;

        public void ApplyTheme()
        {
            BackColor = Theme.Surface;
            ForeColor = Theme.Text;
            Invalidate();
        }

        private static string[] WeekdayNames()
        {
            var ci = CultureInfo.CurrentUICulture;
            var names = ci.DateTimeFormat.AbbreviatedDayNames;
            // 以周一为一周起点重新排序（与国内日历习惯一致）
            var offset = (int)ci.DateTimeFormat.FirstDayOfWeek;
            var result = new string[7];
            for (var i = 0; i < 7; i++)
                result[i] = names[(i + offset) % 7];
            return result;
        }

        private int FirstCellDay
        {
            get
            {
                var ci = CultureInfo.CurrentUICulture;
                var offset = (int)ci.DateTimeFormat.FirstDayOfWeek;
                var dow = (int)_month.DayOfWeek;
                return ((dow - offset) + 7) % 7;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Surface);

            var ci = CultureInfo.CurrentUICulture;

            // ── 头部：‹ 2026年11月 › + 今天 ──
            var headerText = _month.ToString("yyyy'年'M'月'", ci);
            var headerRect = new Rectangle(Pad, Pad, Width - Pad * 2 - 92, HeaderH);
            UiPaint.DrawTextCentered(g, headerText, Theme.FontButton, headerRect, Theme.Text);

            DrawArrow(g, new Rectangle(Pad, Pad + 8, 16, 16), false,
                _hover != default && _hover == DateTime.MinValue ? Theme.TextMuted : Theme.TextMuted);
            DrawArrow(g, new Rectangle(Width - Pad - 16, Pad + 8, 16, 16), true, Theme.TextMuted);

            var todayRect = new Rectangle(Width - Pad - 86, Pad + 4, 76, HeaderH - 8);
            UiPaint.FillRoundRect(g, todayRect, 6, Theme.SurfaceAlt);
            UiPaint.DrawTextCentered(g, "今天", Theme.FontUi, todayRect, Theme.AccentText);

            // ── 星期表头 ──
            var weekNames = WeekdayNames();
            var weekTop = Pad + HeaderH;
            for (var i = 0; i < 7; i++)
            {
                var r = new Rectangle(Pad + i * CellW, weekTop, CellW, WeekH);
                UiPaint.DrawTextCentered(g, weekNames[i], Theme.FontUi, r, Theme.TextMuted);
            }

            // ── 日期网格 ──
            var gridTop = weekTop + WeekH;
            var first = FirstCellDay;
            var daysInMonth = DateTime.DaysInMonth(_month.Year, _month.Month);
            var today = _today;

            for (var i = 0; i < 42; i++)
            {
                var col = i % 7;
                var row = i / 7;
                var dayNum = i - first + 1;
                var cell = new Rectangle(Pad + col * CellW, gridTop + row * CellH, CellW, CellH);
                if (dayNum < 1 || dayNum > daysInMonth) continue;

                var date = new DateTime(_month.Year, _month.Month, dayNum);
                var disabled = date < MinDate || date > MaxDate;
                var isToday = date.Date == today.Date;
                var isSelected = date.Date == SelectedDate.Date;
                var isHover = date.Date == _hover.Date;

                if (isSelected)
                    UiPaint.FillRoundRect(g, new Rectangle(cell.X + 2, cell.Y + 1, CellW - 4, CellH - 2), 6, Theme.Cyan);
                else if (isHover && !disabled)
                    UiPaint.FillRoundRect(g, new Rectangle(cell.X + 2, cell.Y + 1, CellW - 4, CellH - 2), 6, Theme.HoverOverlay);

                var color = disabled ? Theme.DisabledText
                    : isSelected ? Color.White
                    : isToday ? Theme.AccentText
                    : Theme.Text;

                UiPaint.DrawTextCentered(g, dayNum.ToString(), Theme.FontUi,
                    new Rectangle(cell.X, cell.Y, CellW, CellH - 1), color);

                if (isToday && !isSelected)
                {
                    var dot = new Rectangle(cell.X + CellW / 2 - 2, cell.Y + CellH - 5, 4, 4);
                    using (var brush = new SolidBrush(Theme.Accent))
                        g.FillEllipse(brush, dot);
                }
            }
        }

        private void DrawArrow(Graphics g, Rectangle bounds, bool right, Color color)
        {
            using (var pen = new Pen(color, 1.8F))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                var cy = bounds.Top + bounds.Height / 2f;
                var cx = bounds.Left + bounds.Width / 2f;
                if (right)
                    g.DrawLines(pen, new[]
                    {
                        new PointF(cx - 3, cy - 5), new PointF(cx + 3, cy), new PointF(cx - 3, cy + 5)
                    });
                else
                    g.DrawLines(pen, new[]
                    {
                        new PointF(cx + 3, cy - 5), new PointF(cx - 3, cy), new PointF(cx + 3, cy + 5)
                    });
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var hit = HitTestDate(e.Location);
            if (hit != _hover) { _hover = hit; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = DateTime.MinValue;
            Invalidate();
        }

        private DateTime HitTestDate(Point p)
        {
            var gridTop = Pad + HeaderH + WeekH;
            var col = (p.X - Pad) / CellW;
            var row = (p.Y - gridTop) / CellH;
            if (col < 0 || col > 6 || row < 0 || row > 5) return DateTime.MinValue;
            var dayNum = row * 7 + col - FirstCellDay + 1;
            var daysInMonth = DateTime.DaysInMonth(_month.Year, _month.Month);
            if (dayNum < 1 || dayNum > daysInMonth) return DateTime.MinValue;
            return new DateTime(_month.Year, _month.Month, dayNum);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();

            var headerTop = Pad;
            var headerBottom = Pad + HeaderH;

            // 今天按钮
            var todayRect = new Rectangle(Width - Pad - 86, Pad + 4, 76, HeaderH - 8);
            if (todayRect.Contains(e.Location))
            {
                _month = new DateTime(_today.Year, _today.Month, 1);
                Pick(_today);
                return;
            }

            if (e.Y >= headerTop && e.Y < headerBottom)
            {
                if (e.X < Pad + 40) { ShiftMonth(-1); return; }
                if (e.X > Width - Pad - 40) { ShiftMonth(1); return; }
                return;
            }

            var date = HitTestDate(e.Location);
            if (date != DateTime.MinValue) Pick(date);
        }

        private void ShiftMonth(int delta)
        {
            _month = _month.AddMonths(delta);
            // 若翻页后当前月已超出可选范围，自动定位到最近合法月份
            if (_month < MinDate) _month = new DateTime(MinDate.Year, MinDate.Month, 1);
            if (_month > MaxDate) _month = new DateTime(MaxDate.Year, MaxDate.Month, 1);
            Invalidate();
        }

        private void Pick(DateTime date)
        {
            if (date < MinDate || date > MaxDate) return;
            SelectedDate = date;
            DatePicked?.Invoke(this, date);
            Dismissed?.Invoke(this, EventArgs.Empty);
        }

        protected override bool IsInputKey(Keys keyData)
            => keyData == Keys.Left || keyData == Keys.Right ||
               keyData == Keys.Up || keyData == Keys.Down ||
               keyData == Keys.Enter || keyData == Keys.Escape ||
               base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Left:
                    SelectedDate = Clamp(SelectedDate.AddDays(-1));
                    _month = new DateTime(SelectedDate.Year, SelectedDate.Month, 1);
                    Invalidate();
                    e.Handled = true;
                    break;
                case Keys.Right:
                    SelectedDate = Clamp(SelectedDate.AddDays(1));
                    _month = new DateTime(SelectedDate.Year, SelectedDate.Month, 1);
                    Invalidate();
                    e.Handled = true;
                    break;
                case Keys.Up:
                    SelectedDate = Clamp(SelectedDate.AddDays(-7));
                    _month = new DateTime(SelectedDate.Year, SelectedDate.Month, 1);
                    Invalidate();
                    e.Handled = true;
                    break;
                case Keys.Down:
                    SelectedDate = Clamp(SelectedDate.AddDays(7));
                    _month = new DateTime(SelectedDate.Year, SelectedDate.Month, 1);
                    Invalidate();
                    e.Handled = true;
                    break;
                case Keys.PageUp:
                    ShiftMonth(-1);
                    e.Handled = true;
                    break;
                case Keys.PageDown:
                    ShiftMonth(1);
                    e.Handled = true;
                    break;
                case Keys.Enter:
                case Keys.Space:
                    Pick(SelectedDate);
                    e.Handled = true;
                    break;
                case Keys.Escape:
                    Dismissed?.Invoke(this, EventArgs.Empty);
                    e.Handled = true;
                    break;
            }
            base.OnKeyDown(e);
        }

        private DateTime Clamp(DateTime d)
        {
            if (d < MinDate) d = MinDate;
            if (d > MaxDate) d = MaxDate;
            return d;
        }
    }
}
