using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace VideoDownloader.UI
{
    /// <summary>
    /// 用 GDI+ 绘制的全套矢量图标，零外部依赖、任意尺寸清晰。
    /// 统一线性风格，配合主题色使用。
    /// </summary>
    public static class AppIcons
    {
        private static readonly Color Stroke = Color.FromArgb(0x44, 0x55, 0x66);

        /// <summary>绘制一个 24x24 基准的图标；size 可任意放大。</summary>
        public static Image Get(string name, int size = 24, Color? stroke = null)
        {
            var color = stroke ?? Stroke;
            var bmp = new Bitmap(size, size);
            bmp.SetResolution(96, 96);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                var s = size / 24f;
                g.ScaleTransform(s, s);

                using (var pen = new Pen(color, 1.7f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    Draw(g, pen, color, name);
                }
            }
            return bmp;
        }

        private static void Draw(Graphics g, Pen p, Color c, string name)
        {
            switch (name)
            {
                case "download": // 向下箭头 + 底线
                    g.DrawLine(p, 12, 3, 12, 15);
                    g.DrawLine(p, 7, 10, 12, 15);
                    g.DrawLine(p, 17, 10, 12, 15);
                    g.DrawLine(p, 4, 19, 20, 19);
                    break;
                case "add": // 加号
                    g.DrawLine(p, 12, 5, 12, 19);
                    g.DrawLine(p, 5, 12, 19, 12);
                    break;
                case "play": // 播放三角
                    using (var brush = new SolidBrush(c))
                    {
                        g.FillPolygon(brush, new[]
                        {
                            new PointF(8, 5), new PointF(19, 12), new PointF(8, 19)
                        });
                    }
                    break;
                case "stop": // 方块
                    g.DrawRectangle(p, 6, 6, 12, 12);
                    break;
                case "cancel": // 圆圈 + 叉
                    g.DrawEllipse(p, 4, 4, 16, 16);
                    g.DrawLine(p, 9, 9, 15, 15);
                    g.DrawLine(p, 15, 9, 9, 15);
                    break;
                case "folder":
                    g.DrawLine(p, 3, 7, 9, 7);
                    g.DrawLine(p, 9, 7, 11, 9);
                    g.DrawLine(p, 11, 9, 21, 9);
                    g.DrawRectangle(p, 3, 9, 18, 10);
                    break;
                case "open": // 外链箭头
                    g.DrawRectangle(p, 5, 5, 11, 11);
                    g.DrawLine(p, 11, 4, 20, 4);
                    g.DrawLine(p, 20, 4, 20, 13);
                    g.DrawLine(p, 20, 4, 10, 14);
                    break;
                case "trash": // 垃圾桶
                    g.DrawLine(p, 5, 7, 19, 7);
                    g.DrawLine(p, 9, 7, 9, 4);
                    g.DrawLine(p, 15, 7, 15, 4);
                    g.DrawRectangle(p, 6, 7, 12, 13);
                    g.DrawLine(p, 10, 11, 10, 17);
                    g.DrawLine(p, 14, 11, 14, 17);
                    break;
                case "clear": // 橡皮/X
                    g.DrawLine(p, 6, 6, 18, 18);
                    g.DrawLine(p, 18, 6, 6, 18);
                    break;
                case "history": // 时钟 + 回转箭头
                    g.DrawArc(p, 5, 5, 14, 14, 0, 300);
                    g.DrawLine(p, 12, 8, 12, 12);
                    g.DrawLine(p, 12, 12, 15, 14);
                    g.DrawLine(p, 4, 10, 4, 5);
                    g.DrawLine(p, 4, 5, 9, 5);
                    break;
                case "cookie": // 齿轮
                    g.DrawEllipse(p, 8, 8, 8, 8);
                    for (var i = 0; i < 8; i++)
                    {
                        var a = i * Math.PI / 4;
                        var x1 = 12 + Math.Cos(a) * 7;
                        var y1 = 12 + Math.Sin(a) * 7;
                        var x2 = 12 + Math.Cos(a) * 10;
                        var y2 = 12 + Math.Sin(a) * 10;
                        g.DrawLine(p, (float)x1, (float)y1, (float)x2, (float)y2);
                    }
                    break;
                case "browser": // 地球
                    g.DrawEllipse(p, 4, 4, 16, 16);
                    g.DrawLine(p, 4, 12, 20, 12);
                    g.DrawEllipse(p, 9, 4, 6, 16);
                    break;
                case "refresh": // 循环箭头
                    g.DrawArc(p, 4, 4, 16, 16, 200, 280);
                    g.DrawLine(p, 5, 9, 5, 4);
                    g.DrawLine(p, 5, 4, 10, 4);
                    g.DrawArc(p, 4, 4, 16, 16, 20, 280);
                    g.DrawLine(p, 19, 15, 19, 20);
                    g.DrawLine(p, 19, 20, 14, 20);
                    break;
                case "check": // 对勾
                    g.DrawLine(p, 5, 12, 10, 17);
                    g.DrawLine(p, 10, 17, 19, 7);
                    break;
                case "warning": // 感叹号三角
                    g.DrawLine(p, 12, 4, 21, 20);
                    g.DrawLine(p, 21, 20, 3, 20);
                    g.DrawLine(p, 3, 20, 12, 4);
                    g.DrawLine(p, 12, 10, 12, 15);
                    g.DrawLine(p, 12, 17, 12, 18);
                    break;
                case "search":
                    g.DrawEllipse(p, 4, 4, 11, 11);
                    g.DrawLine(p, 13, 13, 20, 20);
                    break;
                case "link": // 链条
                    g.DrawArc(p, 8, 8, 9, 9, 0, 360);
                    g.DrawArc(p, 7, 7, 9, 9, 0, 360);
                    g.DrawLine(p, 10, 12, 14, 12);
                    break;
                case "user":
                    g.DrawEllipse(p, 9, 4, 6, 6);
                    g.DrawArc(p, 5, 11, 14, 11, 180, 180);
                    break;
                case "video": // 摄像机
                    g.DrawRectangle(p, 3, 6, 13, 12);
                    g.DrawLine(p, 16, 10, 21, 7);
                    g.DrawLine(p, 21, 7, 21, 17);
                    g.DrawLine(p, 21, 17, 16, 14);
                    break;
                case "music": // 音符
                    g.DrawEllipse(p, 6, 15, 5, 4);
                    g.DrawEllipse(p, 15, 13, 5, 4);
                    g.DrawLine(p, 11, 17, 11, 5);
                    g.DrawLine(p, 20, 15, 20, 3);
                    g.DrawLine(p, 11, 5, 20, 3);
                    break;
                case "settings":
                    g.DrawEllipse(p, 9, 9, 6, 6);
                    g.DrawLine(p, 12, 3, 12, 9);
                    g.DrawLine(p, 12, 15, 12, 21);
                    g.DrawLine(p, 3, 12, 9, 12);
                    g.DrawLine(p, 15, 12, 21, 12);
                    break;
                case "app": // 应用主图标：向下箭头在圆内
                    g.DrawEllipse(p, 2, 2, 20, 20);
                    g.DrawLine(p, 12, 6, 12, 16);
                    g.DrawLine(p, 8, 12, 12, 16);
                    g.DrawLine(p, 16, 12, 12, 16);
                    break;
                case "lock": // 锁：锁体 + 锁梁
                    g.DrawRectangle(p, 5, 11, 14, 10);
                    g.DrawArc(p, 8, 4, 8, 10, 180, 180);
                    g.DrawEllipse(p, 11, 14, 2, 2);
                    g.DrawLine(p, 12, 16, 12, 18);
                    break;
                case "key": // 钥匙
                    g.DrawEllipse(p, 5, 6, 8, 8);
                    g.DrawLine(p, 10, 12, 19, 21);
                    g.DrawLine(p, 16, 18, 18, 16);
                    g.DrawLine(p, 18, 20, 20, 18);
                    break;
                case "shield": // 盾牌 + 对勾
                    g.DrawLine(p, 12, 3, 20, 6);
                    g.DrawLine(p, 20, 6, 20, 12);
                    g.DrawLine(p, 20, 12, 12, 21);
                    g.DrawLine(p, 12, 21, 4, 12);
                    g.DrawLine(p, 4, 12, 4, 6);
                    g.DrawLine(p, 4, 6, 12, 3);
                    g.DrawLine(p, 8, 12, 11, 15);
                    g.DrawLine(p, 11, 15, 16, 9);
                    break;
                case "save": // 保存：软盘
                    g.DrawRectangle(p, 4, 4, 16, 16);
                    g.DrawRectangle(p, 8, 4, 8, 6);
                    g.DrawRectangle(p, 7, 13, 10, 7);
                    break;
                case "copy": // 复制：两个叠放的矩形
                    g.DrawRectangle(p, 8, 8, 12, 12);
                    g.DrawLine(p, 5, 16, 5, 4);
                    g.DrawLine(p, 5, 4, 17, 4);
                    break;
                default:
                    g.DrawEllipse(p, 6, 6, 12, 12);
                    break;
            }
        }

        /// <summary>生成应用 .ico（多尺寸），供窗体图标与 exe 使用。</summary>
        public static void SaveIco(string path)
        {
            using (var icon = MakeIcon())
            using (var fs = System.IO.File.Create(path))
                icon.Save(fs);
        }

        private static Icon _appIcon;

        /// <summary>
        /// 应用窗口图标（任务栏 / 标题栏 / Alt+Tab）。
        /// 从嵌入的多尺寸 app.ico 资源流加载，图标句柄由 Icon 自身持有，
        /// 不依赖临时位图的 HICON，避免任务栏在大图标 / DPI 缩放场景下显示空白。
        /// </summary>
        public static Icon MakeIcon()
        {
            if (_appIcon != null) return _appIcon;
            try
            {
                var asm = typeof(AppIcons).Assembly;
                using (var stream = asm.GetManifestResourceStream("VideoDownloader.app.ico"))
                {
                    if (stream != null)
                    {
                        _appIcon = new Icon(stream);
                        return _appIcon;
                    }
                }
            }
            catch { /* 回退到动态绘制 */ }

            // 兜底：资源缺失时用 256x256 多尺寸无关的位图构造（仍比 32x32 稳）。
            using (var bmp = new Bitmap(256, 256))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var bg = new LinearGradientBrush(
                        new Rectangle(0, 0, 256, 256),
                        Color.FromArgb(0x22, 0xD3, 0xEE),
                        Color.FromArgb(0xA8, 0x55, 0xF7), 45f))
                    {
                        g.FillRectangle(bg, 0, 0, 256, 256);
                    }
                    using (var pen = new Pen(Color.White, 15f))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        g.DrawLine(pen, 128, 62, 128, 182);
                        g.DrawLine(pen, 78, 132, 128, 182);
                        g.DrawLine(pen, 178, 132, 128, 182);
                    }
                }
                _appIcon = Icon.FromHandle(bmp.GetHicon());
                return _appIcon;
            }
        }
    }
}
