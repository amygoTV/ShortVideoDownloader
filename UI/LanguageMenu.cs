using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VideoDownloader.UI
{
    /// <summary>
    /// 顶栏语言选择下拉菜单。
    ///
    /// 设计要点（对齐现有设计系统）：
    /// · 触发器复用 FlatButton 视觉，右侧带自绘下拉箭头（UiPaint.DrawChevron）。
    /// · 弹层为无边框 Form + 自绘列表，杜绝原生 ListBox/菜单在深色下的白边。
    /// · 当前语言项显示勾选标记并高亮；鼠标悬停有独立反馈。
    /// · 键盘可达：Alt+Down / Down / Up / Enter / Esc + 焦点环。
    /// · 语言名按当前界面语言翻译显示（v1.2.5：此前用母语 endonym，中文界面下仍出现「한국어」等外语）。
    ///
    /// ⚠️ 弹层生命周期铁律（v1.2.1 修复「切换语言崩溃」）：
    ///   Form.Close() 走 PostMessage(WM_CLOSE)，窗体是「异步」销毁的 ——
    ///   ClosePopup() 返回后弹层仍然存活，还会继续收到 WM_PAINT / WM_MOUSEMOVE。
    ///   如果这些回调去读已被置 null 的 _popup / _list 字段，就会抛空引用
    ///   （用户看到的是「未将对象引用设置到对象的实例」，且必现于切换语言时）。
    ///   因此：所有弹层回调只允许依赖「局部捕获的实例」和 sender，禁止读字段。
    /// </summary>
    public sealed class LanguageMenu : Control
    {
        private Form _popup;
        private Panel _list;
        private int _hoverIndex = -1;
        private bool _popupOpen;
        private bool _hoverTrigger;
        private bool _selecting;

        private const int ItemHeight = 34;
        private const int MenuWidth = 168;

        public LanguageMenu()
        {
            Height = Theme.Metrics.ControlHeight;
            Width = 132;
            Font = Theme.FontButton;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            MouseEnter += (_, _) => { _hoverTrigger = true; Invalidate(); };
            MouseLeave += (_, _) => { _hoverTrigger = false; Invalidate(); };
            Click += (_, _) => TogglePopup();
            EnabledChanged += (_, _) => Invalidate();
            GotFocus += (_, _) => Invalidate();
            LostFocus += (_, _) => Invalidate();
        }

        /// <summary>语言选中后回调（参数为新语言 code）。</summary>
        public event Action<string> LanguageSelected;

        public void ApplyTheme() => Invalidate();

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            var baseColor = _popupOpen ? Theme.ActiveOverlay
                : _hoverTrigger ? Theme.SurfaceAlt : Theme.Surface;
            var fore = Enabled ? Theme.Text : Theme.DisabledText;

            using (var path = UiPaint.RoundRect(rect, Theme.Metrics.RadiusControl))
            {
                using (var brush = new SolidBrush(baseColor))
                    g.FillPath(brush, path);
                using (var pen = new Pen(_hoverTrigger || _popupOpen ? Theme.Cyan : Theme.BorderStrong, 1F))
                    g.DrawPath(pen, path);
            }

            // 地球图标（自绘经纬线）
            var globe = new Rectangle(10, (Height - 14) / 2, 14, 14);
            DrawGlobe(g, globe, Enabled ? Theme.AccentText : Theme.DisabledText);

            // 当前语言名称：按界面语言翻译显示（如中文界面下显示「简体中文」而不是「zh-CN」/「한국어」）
            var textRect = new Rectangle(globe.Right + 7, 0, Width - globe.Right - 30, Height);
            UiPaint.DrawTextLeft(g, L10n.T("lang." + L10n.Current), Font, textRect, fore, TextFormatFlags.EndEllipsis);

            // 下拉箭头
            UiPaint.DrawChevron(g, new Rectangle(Width - 26, (Height - 12) / 2, 14, 12),
                Enabled ? Theme.TextMuted : Theme.DisabledText);

            // 键盘焦点环
            if (Focused && Enabled)
                UiPaint.DrawRoundRect(g, new Rectangle(1, 1, Width - 3, Height - 3),
                    Theme.Metrics.RadiusControl, Theme.FocusRing, 1.5F);
        }

        private static void DrawGlobe(Graphics g, Rectangle r, Color color)
        {
            using (var pen = new Pen(color, 1.2F))
            {
                g.DrawEllipse(pen, r);
                g.DrawLine(pen, r.Left + 2, r.Top + r.Height / 2, r.Right - 2, r.Top + r.Height / 2);
                g.DrawArc(pen, r.Left + 3, r.Top, r.Width - 6, r.Height, 270, 180);
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (!Enabled) { base.OnKeyDown(e); return; }
            if (e.Alt || e.KeyCode == Keys.F4 || e.KeyCode == Keys.Down)
            {
                if (!_popupOpen) { OpenPopup(); e.Handled = true; }
            }
            else if (e.KeyCode == Keys.Escape && _popupOpen)
            {
                ClosePopup(); e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        private void TogglePopup()
        {
            if (!Enabled) return;
            if (_popupOpen) ClosePopup(); else OpenPopup();
        }

        private void OpenPopup()
        {
            ClosePopup();
            _hoverIndex = -1;

            // 弹层的所有回调只依赖「局部捕获的实例」与 sender，不读 _popup / _list 字段。
            var list = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Surface,
                Padding = new Padding(4)
            };
            _list = list;
            list.Paint += List_Paint;
            list.MouseMove += List_MouseMove;
            list.MouseLeave += List_MouseLeave;
            // 用 MouseDown 而非 MouseClick：弹层的 Deactivate 可能在 MouseUp 之前触发
            // 并关闭菜单，导致 Click 丢失。MouseDown 在按下瞬间即处理选中。
            list.MouseDown += (_, a) =>
            {
                var me = (MouseEventArgs)a;
                var idx = (me.Y - 4) / ItemHeight;
                if (idx < 0 || idx >= L10n.Codes.Length) return;
                SelectIndex(idx);
            };

            var popup = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                BackColor = Theme.Surface,
                MinimizeBox = false,
                MaximizeBox = false,
                Width = MenuWidth,
                Height = L10n.Codes.Length * ItemHeight + 8
            };
            _popup = popup;
            popup.Controls.Add(list);
            popup.Paint += (_, e) =>
                UiPaint.DrawRoundRect(e.Graphics, new Rectangle(0, 0, popup.Width - 1, popup.Height - 1),
                    Theme.Metrics.RadiusCard, Theme.BorderStrong, 1F);
            popup.Deactivate += (_, _) => { if (!_selecting) ClosePopup(); };
            popup.FormClosed += (_, _) =>
            {
                // 只在「确实是这个弹层」时才清字段，避免旧弹层的关闭回调误清掉新弹层。
                if (ReferenceEquals(_popup, popup))
                {
                    _popup = null;
                    _list = null;
                    _popupOpen = false;
                }
            };

            var screen = PointToScreen(new Point(0, Height + 4));
            var work = Screen.FromPoint(screen).WorkingArea;
            var x = Math.Min(screen.X, work.Right - popup.Width);
            var y = screen.Y;
            if (y + popup.Height > work.Bottom)
                y = Math.Max(work.Top, screen.Y - popup.Height - Height - 4);
            popup.Location = new Point(x, y);
            _popupOpen = true;
            Invalidate();
            popup.Show(this);
        }

        /// <summary>
        /// 选中第 index 项：先触发回调、再关闭弹层（顺序不能反）。
        /// 供鼠标点击与自检共用。
        /// </summary>
        internal void SelectIndex(int index)
        {
            if (index < 0 || index >= L10n.Codes.Length) return;
            var code = L10n.Codes[index];
            // 必须先触发回调、再关闭弹层：ClosePopup 会让列表控件失效，
            // 若在回调之前关闭，正在执行的 MouseDown handler 会被中断（实测回调丢失）。
            _selecting = true;
            try { LanguageSelected?.Invoke(code); }
            finally { ClosePopup(); _selecting = false; }
        }

        /// <summary>
        /// 自检用：打开弹层并返回弹层窗体。
        /// 用于在「弹层已请求关闭但尚未真正销毁」的窗口期强制重绘，
        /// 验证 Paint / MouseMove 回调不会读到已置空的字段。
        /// </summary>
        internal Form OpenPopupForTest() { OpenPopup(); return _popup; }

        /// <summary>
        /// 自检用：以「真实鼠标按下」的坐标语义点击弹层中的第 index 项。
        /// 走的是与用户实际点击完全相同的 MouseDown 判定路径。
        /// </summary>
        internal void ClickItemForTest(int index)
        {
            var list = _list;
            if (list == null) return;
            var y = 4 + index * ItemHeight + 8;
            var pt = new Point(20, y);
            var lParam = (IntPtr)((pt.Y << 16) | (pt.X & 0xFFFF));
            var handle = list.Handle;
            SendMessage(handle, 0x0201, (IntPtr)1, lParam);   // WM_LBUTTONDOWN
            SendMessage(handle, 0x0202, (IntPtr)0, lParam);   // WM_LBUTTONUP
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private void List_MouseMove(object sender, MouseEventArgs e)
        {
            var idx = (e.Y - 4) / ItemHeight;
            if (idx >= 0 && idx < L10n.Codes.Length && idx != _hoverIndex)
            {
                _hoverIndex = idx;
                (sender as Control)?.Invalidate();
            }
        }

        private void List_MouseLeave(object sender, EventArgs e)
        {
            _hoverIndex = -1;
            (sender as Control)?.Invalidate();
        }

        private void List_Paint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var list = sender as Panel;
            var listWidth = list?.Width ?? MenuWidth;
            var current = L10n.CurrentIndex;
            for (var i = 0; i < L10n.Codes.Length; i++)
            {
                var row = new Rectangle(4, 4 + i * ItemHeight, Math.Max(20, listWidth - 8), ItemHeight - 2);
                if (i == _hoverIndex)
                    UiPaint.FillRoundRect(g, row, Theme.Metrics.RadiusControl, Theme.ActiveOverlay);

                var fore = i == current ? Theme.AccentText : Theme.Text;
                var font = i == current
                    ? new Font(Font, FontStyle.Bold) : Font;
                try
                {
                    UiPaint.DrawTextLeft(g, L10n.T("lang." + L10n.Codes[i]), font,
                        new Rectangle(row.X + 10, row.Y, row.Width - 56, row.Height), fore,
                        TextFormatFlags.EndEllipsis);
                }
                finally
                {
                    if (!ReferenceEquals(font, Font)) font.Dispose();
                }

                // 当前语言项的勾选标记（形状编码，不依赖颜色）
                if (i == current)
                    DrawCheck(g, new Rectangle(row.Right - 26, row.Y + (row.Height - 12) / 2, 14, 12),
                        Theme.AccentText);
            }
        }

        private static void DrawCheck(Graphics g, Rectangle r, Color color)
        {
            using (var pen = new Pen(color, 2F))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLines(pen, new[]
                {
                    new PointF(r.Left + 1, r.Top + r.Height / 2),
                    new PointF(r.Left + 5, r.Bottom - 1),
                    new PointF(r.Right, r.Top + 1)
                });
            }
        }

        private void ClosePopup()
        {
            // 不在这里置 null：Form.Close() 是异步销毁的，弹层在真正销毁前
            // 还会收到 Paint / MouseMove，提前置空会让这些回调读到 null。
            // 字段的清理统一交给 popup.FormClosed。
            var p = _popup;
            _popupOpen = false;
            if (p != null && !p.IsDisposed)
            {
                try
                {
                    // 关键：先 Hide 再 Close。
                    // Form.Close() 走 PostMessage(WM_CLOSE)，异步生效；
                    // 若只 Close 不 Hide，弹层在真正销毁前仍然可见、仍能接收点击 ——
                    // 快速连续点击时，下一次点击会落到「上一个尚未销毁的弹层」上，
                    // 导致选择回调丢失或语言切换错乱（实测 Release 版偶发复现）。
                    // Hide 是同步的，能立刻让弹层在视觉与命中上失效。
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
                _popupOpen = false;
                if (p != null && !p.IsDisposed)
                {
                    try { p.Dispose(); } catch { /* ignore */ }
                }
            }
            base.Dispose(disposing);
        }
    }
}
