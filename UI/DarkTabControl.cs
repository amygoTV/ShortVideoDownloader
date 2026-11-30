using System;
using System.Drawing;
using System.Windows.Forms;

namespace VideoDownloader.UI
{
    /// <summary>
    /// 深色标签控件：解决原生 TabControl 标签栏右侧空白区恒为系统白色的问题。
    /// 通过拦截 WM_ERASEBKGND / WM_PAINT 用主题色填充整个控件，再交给基类绘制标签项。
    /// </summary>
    public sealed class DarkTabControl : TabControl
    {
        private const int WM_ERASEBKGND = 0x0014;

        public DarkTabControl()
        {
            SetStyle(ControlStyles.DoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            DrawMode = TabDrawMode.OwnerDrawFixed;
            SizeMode = TabSizeMode.Fixed;
            ItemSize = new Size(110, 28);
            Padding = new Point(8, 4);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_ERASEBKGND)
            {
                using (var g = Graphics.FromHdc(m.WParam))
                using (var brush = new SolidBrush(Theme.Elevated))
                    g.FillRectangle(brush, ClientRectangle);
                m.Result = new IntPtr(1);
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (var brush = new SolidBrush(Theme.Elevated))
                e.Graphics.FillRectangle(brush, e.ClipRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            // 兜底：把标签栏右侧剩余的空白区涂成主题色
            if (TabCount > 0)
            {
                var last = GetTabRect(TabCount - 1);
                var blank = new Rectangle(last.Right, 0, Math.Max(0, ClientSize.Width - last.Right),
                    Math.Max(last.Height, ItemSize.Height));
                if (blank.Width > 0)
                    using (var brush = new SolidBrush(Theme.Elevated))
                        e.Graphics.FillRectangle(brush, blank);
            }
        }
    }
}
