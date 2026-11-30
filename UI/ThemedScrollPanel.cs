using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VideoDownloader.UI
{
    /// <summary>
    /// 主题化滚动容器：内容超出时显示自绘的细滚动条。
    /// 替代原生 AutoScroll —— 后者的滚动条由系统绘制，在深色主题下恒为白色，
    /// 是深色界面里最刺眼的违和来源之一。
    /// 支持鼠标滚轮、拖动滚动条、键盘上下滚动。
    /// </summary>
    public sealed class ThemedScrollPanel : Panel
    {
        private const int BarWidth = 8;

        private int _scroll;
        private bool _dragging;
        private int _dragOffset;

        public ThemedScrollPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Elevated;
            AutoScroll = false;   // 关键：关闭原生滚动条
        }

        /// <summary>可滚动内容的最大偏移（像素）。</summary>
        private int MaxScroll
        {
            get
            {
                var max = 0;
                foreach (Control c in Controls)
                {
                    if (!c.Visible) continue;
                    var bottom = c.Bottom + c.Margin.Bottom;
                    if (bottom > max) max = bottom;
                }
                return Math.Max(0, max - ClientSize.Height);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            _scroll = Math.Max(0, Math.Min(MaxScroll, _scroll - e.Delta / 120 * 48));
            ApplyScroll();
            base.OnMouseWheel(e);
        }

        protected override bool IsInputKey(Keys keyData)
            => keyData == Keys.Up || keyData == Keys.Down ||
               keyData == Keys.PageUp || keyData == Keys.PageDown ||
               base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Up: _scroll = Math.Max(0, _scroll - 24); ApplyScroll(); e.Handled = true; break;
                case Keys.Down: _scroll = Math.Min(MaxScroll, _scroll + 24); ApplyScroll(); e.Handled = true; break;
                case Keys.PageUp: _scroll = Math.Max(0, _scroll - ClientSize.Height); ApplyScroll(); e.Handled = true; break;
                case Keys.PageDown: _scroll = Math.Min(MaxScroll, _scroll + ClientSize.Height); ApplyScroll(); e.Handled = true; break;
                case Keys.Home: _scroll = 0; ApplyScroll(); e.Handled = true; break;
                case Keys.End: _scroll = MaxScroll; ApplyScroll(); e.Handled = true; break;
            }
            base.OnKeyDown(e);
        }

        private void ApplyScroll()
        {
            foreach (Control c in Controls)
                if (c.Dock == DockStyle.None)
                    c.Top = c.Margin.Top - _scroll;
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            _scroll = Math.Max(0, Math.Min(MaxScroll, _scroll));
            ApplyScroll();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var thumb = ThumbRect();
            if (thumb.IsEmpty) return;
            if (thumb.Contains(e.Location))
            {
                _dragging = true;
                _dragOffset = e.Y - thumb.Y;
                Capture = true;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_dragging) return;
            var max = MaxScroll;
            if (max <= 0) return;
            var trackH = ClientSize.Height;
            var thumbH = ThumbRect().Height;
            var usable = Math.Max(1, trackH - thumbH);
            var ratio = (e.Y - _dragOffset) / (float)usable;
            _scroll = Math.Max(0, Math.Min(max, (int)(ratio * max)));
            ApplyScroll();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _dragging = false;
            Capture = false;
        }

        private Rectangle ThumbRect()
        {
            var max = MaxScroll;
            if (max <= 0) return Rectangle.Empty;
            var trackH = ClientSize.Height;
            var thumbH = Math.Max(28, (int)(trackH * (ClientSize.Height / (float)(ClientSize.Height + max))));
            var usable = Math.Max(1, trackH - thumbH);
            var top = (int)(usable * (_scroll / (float)max));
            return new Rectangle(Width - BarWidth - 2, top, 5, thumbH);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Elevated);
            var thumb = ThumbRect();
            if (thumb.IsEmpty) return;
            UiPaint.FillRoundRect(g, thumb, 3, Theme.TextMuted);
        }
    }
}
