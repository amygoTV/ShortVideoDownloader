using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VideoDownloader.UI
{
    /// <summary>
    /// 侧边导航按钮：品牌色图标块 + 霓虹选中条 + 悬停辉光，随明暗主题联动。
    ///
    /// 无障碍要点：
    /// · 可 Tab 聚焦，Space/Enter 可激活（原本只能用鼠标点击）。
    /// · 焦点有独立焦点环。
    /// · 登录状态用「实心圆 / 空心环」形状区分，不单靠颜色（色盲友好）。
    /// </summary>
    public sealed class NavButton : Control
    {
        private readonly string _glyph;
        private readonly string _iconKey;
        private readonly Color _accent;
        private bool _hover;
        private bool _active;

        public bool Active
        {
            get => _active;
            set { _active = value; Invalidate(); }
        }

        public NavButton(string text, string icon, Color accent)
        {
            Text = text;
            _accent = accent;
            _iconKey = icon;
            _glyph = GlyphFor(icon, text);
            Font = Theme.FontNav;
            Cursor = Cursors.Hand;
            TabStop = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            MouseEnter += (_, _) => { _hover = true; Invalidate(); };
            MouseLeave += (_, _) => { _hover = false; Invalidate(); };
            GotFocus += (_, _) => Invalidate();
            LostFocus += (_, _) => Invalidate();
        }

        /// <summary>登录状态点：null=不显示，true=已登录，false=未登录。</summary>
        public bool? LoginState { get; set; }

        /// <summary>主题切换后强制重绘。</summary>
        public void ApplyTheme() => Invalidate();

        /// <summary>设置导航文本（多语言切换时调用）。</summary>
        public void SetText(string text)
        {
            Text = text;
            Invalidate();
        }

        /// <summary>键盘激活（Space / Enter），与鼠标点击等价。</summary>
        protected override bool IsInputKey(Keys keyData)
            => keyData == Keys.Space || keyData == Keys.Enter ||
               base.IsInputKey(keyData);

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

        private static string GlyphFor(string icon, string text)
        {
            switch (icon)
            {
                case "douyin": return "抖";
                case "bili": return "B";
                case "youtube": return "▶";
                case "x": return "X";
                case "tiktok": return "♪";
                case "telegram": return "✈";
                case "home": return "⌂";
                case "tasks": return "≡";
                case "heart": return "♥";
                case "users": return "◎";
                case "settings": return "⚙";
                default:
                    return string.IsNullOrEmpty(text) ? "?" : text.Substring(0, 1);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Elevated);

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);

            if (_active)
            {
                using (var bg = new SolidBrush(Color.FromArgb(0x22, _accent.R, _accent.G, _accent.B)))
                    g.FillRectangle(bg, rect);
                using (var bar = new SolidBrush(_accent))
                    g.FillRectangle(bar, 0, 4, 3, Height - 8);
            }
            else if (_hover)
            {
                using (var bg = new SolidBrush(Theme.HoverOverlay))
                    g.FillRectangle(bg, rect);
            }

            var box = new Rectangle(12, (Height - 24) / 2, 24, 24);
            using (var path = RoundRect(box, Theme.Metrics.RadiusBadge))
            using (var brush = new SolidBrush(_accent))
                g.FillPath(brush, path);

            // 平台图标优先用公开图标（白色透明 PNG），通用项用字形
            var platformIcon = PlatformIcons.Get(_iconKey, 18);
            if (platformIcon != null)
            {
                g.DrawImage(platformIcon,
                    new Rectangle(box.X + (box.Width - 18) / 2, box.Y + (box.Height - 18) / 2, 18, 18));
            }
            else
            {
                var glyphFont = new Font("Microsoft YaHei UI", _glyph.Length > 1 ? 9F : 12F, FontStyle.Bold);
                using (glyphFont)
                using (var fore = new SolidBrush(Color.White))
                {
                    var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString(_glyph, glyphFont, fore, box, sf);
                }
            }

            // 选中项文字：深色用白，浅色用主色，保证可读
            var textColor = _active
                ? (Theme.IsDark ? Color.White : Theme.Cyan)
                : Theme.Text;
            var textRight = Width - 6;
            if (LoginState.HasValue)
            {
                // 已登录=实心圆，未登录=空心环：形状可辨，不依赖颜色
                var dotColor = LoginState.Value ? Theme.Success : Theme.TextMuted;
                var dot = new Rectangle(Width - 20, (Height - 8) / 2, 8, 8);
                if (LoginState.Value)
                {
                    using (var brush = new SolidBrush(dotColor))
                        g.FillEllipse(brush, dot);
                }
                else
                {
                    using (var pen = new Pen(dotColor, 1.2F))
                        g.DrawEllipse(pen, dot);
                }
                textRight = dot.X - 4;
            }
            TextRenderer.DrawText(g, Text, Font,
                new Rectangle(44, 0, Math.Max(20, textRight - 44), Height), textColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);

            // 键盘焦点环
            if (Focused)
            {
                var ring = new Rectangle(3, 3, Math.Max(1, Width - 7), Math.Max(1, Height - 7));
                using (var pen = new Pen(Theme.FocusRing, 2F))
                    g.DrawRectangle(pen, ring);
            }
        }

        private static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            var d = radius * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
