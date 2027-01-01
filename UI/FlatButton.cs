using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VideoDownloader.UI
{
    /// <summary>
    /// 自绘霓虹按钮：主色=青色霓虹渐变+辉光，次色=描边+悬停辉光。
    /// 图文采用精确测量布局，图标与文字不会重叠。
    ///
    /// 无障碍要点：
    /// · 键盘焦点有独立焦点环（不依赖系统默认绘制，自绘控件必须自己画）。
    /// · 禁用态同时降低底色与文字对比度，不单靠颜色区分。
    /// · 次要按钮常态即有描边（深色主题下也清晰可辨）。
    /// </summary>
    public class FlatButton : Button
    {
        private enum Kind { Primary, Secondary, Danger }

        private Kind _kind = Kind.Secondary;
        private string _iconName;
        private bool _hover;
        private bool _pressed;

        public FlatButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.Transparent;
            Font = Theme.FontButton;
            ForeColor = Theme.Text;
            Padding = Padding.Empty;
            Height = Theme.Metrics.ControlHeight;
            AutoSize = false;
            TextAlign = ContentAlignment.MiddleCenter;
            ImageAlign = ContentAlignment.MiddleLeft;
            TextImageRelation = TextImageRelation.ImageBeforeText;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            MouseEnter += (_, _) => { _hover = true; Invalidate(); };
            MouseLeave += (_, _) => { _hover = false; _pressed = false; Invalidate(); };
            MouseDown += (_, _) => { _pressed = true; Invalidate(); };
            MouseUp += (_, _) => { _pressed = false; Invalidate(); };
            EnabledChanged += (_, _) => Invalidate();
            GotFocus += (_, _) => Invalidate();
            LostFocus += (_, _) => Invalidate();
        }

        public static FlatButton Primary(string text, string icon = null)
            => Create(text, icon, Kind.Primary);

        public static FlatButton Secondary(string text, string icon = null)
            => Create(text, icon, Kind.Secondary);

        public static FlatButton Danger(string text, string icon = null)
            => Create(text, icon, Kind.Danger);

        private static FlatButton Create(string text, string icon, Kind kind)
        {
            var b = new FlatButton { _kind = kind, Text = text };
            if (!string.IsNullOrEmpty(icon))
            {
                b._iconName = icon;
                b.Image = AppIcons.Get(icon, 18,
                    kind == Kind.Primary || kind == Kind.Danger ? Color.White : Theme.Text);
            }
            return b;
        }

        /// <summary>在「主按钮 / 次按钮」之间切换（平台页签等选中态使用）。</summary>
        public void SetPrimary(bool primary)
        {
            _kind = primary ? Kind.Primary : Kind.Secondary;
            ApplyTheme();
        }

        /// <summary>主题切换后重绘图标颜色与前景色。</summary>
        public void ApplyTheme()
        {
            if (!string.IsNullOrEmpty(_iconName))
                Image = AppIcons.Get(_iconName, 18,
                    _kind == Kind.Primary || _kind == Kind.Danger ? Color.White : Theme.Text);
            ForeColor = Theme.Text;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color baseColor;
            Color fore;
            Color neon;
            switch (_kind)
            {
                case Kind.Primary:
                    neon = Theme.Cyan;
                    baseColor = _pressed ? Theme.PrimaryDark : Theme.Cyan;
                    fore = Color.White;
                    break;
                case Kind.Danger:
                    neon = Theme.Danger;
                    baseColor = _pressed ? Color.FromArgb(0xA8, 0x22, 0x22) : Theme.Danger;
                    fore = Color.White;
                    break;
                default:
                    neon = Theme.Cyan;
                    baseColor = _pressed ? Theme.ActiveOverlay
                        : _hover ? Theme.SurfaceAlt : Theme.Surface;
                    fore = Theme.Text;
                    break;
            }

            if (!Enabled)
            {
                baseColor = Theme.DisabledBg;
                fore = Theme.DisabledText;
            }

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = RoundRect(rect, Theme.Metrics.RadiusControl))
            {
                if (Enabled && (_hover || _pressed) && _kind != Kind.Secondary)
                {
                    using (var glow = new Pen(Color.FromArgb(0x55, neon.R, neon.G, neon.B), 5))
                        g.DrawPath(glow, path);
                }

                if (_kind == Kind.Primary && Enabled)
                {
                    using (var brush = new LinearGradientBrush(rect, baseColor,
                        Color.FromArgb(baseColor.R / 2, baseColor.G / 2, baseColor.B / 2),
                        LinearGradientMode.Vertical))
                        g.FillPath(brush, path);
                }
                else
                {
                    using (var brush = new SolidBrush(baseColor))
                        g.FillPath(brush, path);
                }

                // 描边：次要按钮常态即描边（深色主题下也可辨），主按钮在悬停时描边
                if (Enabled && (_kind == Kind.Secondary || _hover))
                {
                    var penColor = _hover ? neon : Theme.BorderStrong;
                    using (var pen = new Pen(penColor, _hover ? 1.5F : 1F))
                        g.DrawPath(pen, path);
                }
                else if (!Enabled)
                {
                    using (var pen = new Pen(Theme.Border))
                        g.DrawPath(pen, path);
                }
            }

            DrawContent(g, rect, fore);

            // 键盘焦点环：自绘控件必须自己画，否则 Tab 键用户完全看不到焦点位置
            if (Focused && Enabled)
                DrawFocusRing(g, rect);
        }

        /// <summary>绘制 2px 焦点环（内缩 3px，留出 3px 呼吸空间）。</summary>
        private void DrawFocusRing(Graphics g, Rectangle rect)
        {
            var ring = new Rectangle(rect.X + 3, rect.Y + 3,
                Math.Max(1, rect.Width - 6), Math.Max(1, rect.Height - 6));
            using (var pen = new Pen(Theme.FocusRing, 2F))
                g.DrawRectangle(pen, ring);
        }

        /// <summary>
        /// 精确计算图标与文字位置：
        /// 先测量文字实际像素宽，再把「图标 + 间距 + 文字」作为整体居中，
        /// 文字矩形从图标右边缘之后开始，杜绝任何重叠。
        /// </summary>
        private void DrawContent(Graphics g, Rectangle rect, Color fore)
        {
            const int gap = 6;
            var hasText = !string.IsNullOrEmpty(Text);
            var hasImage = Image != null;
            var measureFlags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            var textSize = hasText
                ? TextRenderer.MeasureText(g, Text, Font, Size.Empty, measureFlags)
                : Size.Empty;

            if (TextImageRelation == TextImageRelation.ImageAboveText && hasImage && hasText)
            {
                var totalH = Image.Height + gap + textSize.Height;
                var imgX = (Width - Image.Width) / 2;
                var imgY = Math.Max(2, (Height - totalH) / 2);
                g.DrawImage(Image, new Rectangle(imgX, imgY, Image.Width, Image.Height));
                var textRect = new Rectangle(2, imgY + Image.Height + gap, Width - 4, textSize.Height + 2);
                TextRenderer.DrawText(g, Text, Font, textRect, fore,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.NoPadding);
                return;
            }

            var contentW = (hasImage ? Image.Width : 0) +
                           (hasImage && hasText ? gap : 0) +
                           (hasText ? textSize.Width : 0);
            var startX = Math.Max(4, (Width - contentW) / 2);

            if (hasImage)
            {
                var imgY = (Height - Image.Height) / 2;
                g.DrawImage(Image, new Rectangle(startX, imgY, Image.Width, Image.Height));
            }

            if (hasText)
            {
                var textX = startX + (hasImage ? Image.Width + gap : 0);
                var textW = Math.Min(textSize.Width + 4, Math.Max(10, Width - textX - 2));
                TextRenderer.DrawText(g, Text, Font, new Rectangle(textX, 0, textW, Height), fore,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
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
