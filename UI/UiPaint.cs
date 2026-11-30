using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VideoDownloader.UI
{
    /// <summary>
    /// 统一绘制工具：圆角矩形、霓虹辉光、渐变。
    /// 所有自绘控件共用，保证圆角半径、描边粗细在不同控件间完全一致。
    /// </summary>
    public static class UiPaint
    {
        /// <summary>生成圆角矩形路径。</summary>
        public static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            if (radius <= 0)
            {
                path.AddRectangle(r);
                return path;
            }
            var d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        /// <summary>填充圆角矩形。</summary>
        public static void FillRoundRect(Graphics g, Rectangle r, int radius, Color color)
        {
            using (var path = RoundRect(r, radius))
            using (var brush = new SolidBrush(color))
                g.FillPath(brush, path);
        }

        /// <summary>描边圆角矩形。</summary>
        public static void DrawRoundRect(Graphics g, Rectangle r, int radius, Color color, float width = 1F)
        {
            using (var path = RoundRect(r, radius))
            using (var pen = new Pen(color, width))
                g.DrawPath(pen, path);
        }

        /// <summary>绘制霓虹辉光描边（外扩一圈半透明光晕）。</summary>
        public static void DrawGlow(Graphics g, Rectangle r, int radius, Color color, int alpha = 0x55, int spread = 5)
        {
            using (var path = RoundRect(r, radius))
            using (var pen = new Pen(Color.FromArgb(alpha, color.R, color.G, color.B), spread))
                g.DrawPath(pen, path);
        }

        /// <summary>绘制向下的箭头图标（自绘下拉框用）。</summary>
        public static void DrawChevron(Graphics g, Rectangle bounds, Color color)
        {
            using (var pen = new Pen(color, 1.8F))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                var cx = bounds.Left + bounds.Width / 2;
                var cy = bounds.Top + bounds.Height / 2;
                g.DrawLines(pen, new[]
                {
                    new PointF(cx - 4.5f, cy - 2f),
                    new PointF(cx, cy + 2.5f),
                    new PointF(cx + 4.5f, cy - 2f)
                });
            }
        }

        /// <summary>绘制日历图标（自绘日期框用）。</summary>
        public static void DrawCalendar(Graphics g, Rectangle bounds, Color color)
        {
            using (var pen = new Pen(color, 1.4F))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawRectangle(pen, bounds.X, bounds.Y + 2, bounds.Width, bounds.Height - 2);
                g.DrawLine(pen, bounds.X, bounds.Y + 6, bounds.Right, bounds.Y + 6);
                g.DrawLine(pen, bounds.X + 3, bounds.Y, bounds.X + 3, bounds.Y + 4);
                g.DrawLine(pen, bounds.Right - 3, bounds.Y, bounds.Right - 3, bounds.Y + 4);
            }
        }

        /// <summary>在给定矩形内垂直居中绘制文字。</summary>
        public static void DrawTextCentered(Graphics g, string text, Font font, Rectangle bounds, Color color)
        {
            TextRenderer.DrawText(g, text ?? string.Empty, font, bounds, color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter |
                TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }

        /// <summary>在给定矩形内左对齐垂直居中绘制文字。</summary>
        public static void DrawTextLeft(Graphics g, string text, Font font, Rectangle bounds, Color color,
            TextFormatFlags extra = TextFormatFlags.NoPadding)
        {
            TextRenderer.DrawText(g, text ?? string.Empty, font, bounds, color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | extra);
        }
    }
}
