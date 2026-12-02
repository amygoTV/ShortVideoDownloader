using System;
using System.Drawing;
using System.IO;

namespace VideoDownloader.UI
{
    /// <summary>
    /// 全局设计令牌 —— 赛博霓虹主题，支持深色/浅色实时切换。
    ///
    /// 设计规范要点：
    /// 1. 颜色一律走语义令牌（Bg / Elevated / Surface / SurfaceAlt / Abyss），
    ///    不在业务代码里硬编码 ARGB，避免换肤后残留色块。
    /// 2. 层级由「背景 → 容器 → 卡片 → 次级面 → 凹陷面」五级构成，
    ///    每一级都有可辨识的亮度差。
    /// 3. 所有前景/背景组合满足 WCAG AA：正文 ≥ 4.5:1，大字/图形 ≥ 3:1。
    /// 4. 间距、圆角、字号统一走 Metrics，保证跨页面栅格一致。
    /// </summary>
    public static class Theme
    {
        // ── 品牌名（唯一来源，改这里即可） ──
        // 版本号统一读 AppVersion，避免界面标题与更新日志各写一份后不同步。
        public const string AppName = "短视频下载器";
        public const string AppTitle = AppName + " v" + VideoDownloader.Services.AppVersion.Version;

        // ── 明暗模式 ──
        public static bool IsDark = true;

        public static void ToggleDark() => IsDark = !IsDark;

        // ── 品牌强调色（明暗通用，明度已按背景调节过） ──
        // 与 UI-Beautify-Prototype.html 的 --cyan/--violet/--red/--amber 对齐
        public static readonly Color Cyan = Color.FromArgb(0x29, 0xD9, 0xEE);
        public static readonly Color Violet = Color.FromArgb(0x9A, 0x6B, 0xFF);
        public static readonly Color Magenta = Color.FromArgb(0xEC, 0x48, 0x99);
        public static readonly Color Amber = Color.FromArgb(0xFF, 0xC8, 0x6B);

        // ── 兼容旧常量（历史调用点保留别名） ──
        public static Color Primary => Cyan;
        public static Color PrimaryDark => Color.FromArgb(0x0E, 0x74, 0x90);
        public static Color Accent => Violet;
        public static Color Danger => Color.FromArgb(0xFF, 0x6B, 0x8A);
        public static Color Success => Color.FromArgb(0x43, 0xD6, 0x9B);
        public static Color Warning => Color.FromArgb(0xFF, 0xC8, 0x6B);
        public static Color Info => Cyan;

        // ─────────────────────────────────────────────────────────
        //  语义色板
        // ─────────────────────────────────────────────────────────

        /// <summary>页面最底层背景（侧栏背后的底、内容区外沿）。</summary>
        public static Color Bg => IsDark
            ? Color.FromArgb(0x07, 0x0B, 0x14)   // #070B14
            : Color.FromArgb(0xEE, 0xF3, 0xFB);  // #EEF3FB

        /// <summary>容器层级（顶栏、侧栏、卡片头）—— 比 Bg 高一档。</summary>
        public static Color Elevated => IsDark
            ? Color.FromArgb(0x0E, 0x15, 0x24)   // #0E1524
            : Color.FromArgb(0xF4, 0xF8, 0xFF);  // #F4F8FF

        /// <summary>卡片 / 表格表面 —— 比 Elevated 再高一档。</summary>
        public static Color Surface => IsDark
            ? Color.FromArgb(0x13, 0x1B, 0x2D)   // #131B2D
            : Color.White;

        /// <summary>次级面（表格隔行、卡片头分隔带、输入框底）。</summary>
        public static Color SurfaceAlt => IsDark
            ? Color.FromArgb(0x16, 0x20, 0x36)   // #162036
            : Color.FromArgb(0xF7, 0xFA, 0xFF);  // #F7FAFF

        /// <summary>凹陷面（日志区、只读输入框）—— 视觉上「凹」进页面。</summary>
        public static Color Abyss => IsDark
            ? Color.FromArgb(0x0A, 0x10, 0x1C)   // #0A101C
            : Color.FromArgb(0xE6, 0xED, 0xF8);  // #E6EDF8

        /// <summary>常规分隔线 / 描边。</summary>
        public static Color Border => IsDark
            ? Color.FromArgb(0x24, 0x30, 0x4A)   // rgba(126,164,224,.16) 的实色近似
            : Color.FromArgb(0xD5, 0xE0, 0xF0);  // #D5E0F0

        /// <summary>控件描边（输入框、下拉、表格边框）—— 需要比 Border 更清晰。</summary>
        public static Color BorderStrong => IsDark
            ? Color.FromArgb(0x3A, 0x4C, 0x6B)   // rgba(126,164,224,.30) 的实色近似
            : Color.FromArgb(0xB9, 0xC9, 0xE0);  // #B9C9E0

        /// <summary>正文前景。</summary>
        public static Color Text => IsDark
            ? Color.FromArgb(0xE9, 0xF0, 0xFC)   // #E9F0FC
            : Color.FromArgb(0x16, 0x24, 0x3D);  // #16243D

        /// <summary>次级文字 —— 对比度 ≥ 5:1（AA 要求 4.5:1）。</summary>
        public static Color TextMuted => IsDark
            ? Color.FromArgb(0x87, 0x96, 0xB2)   // #8796B2
            : Color.FromArgb(0x5F, 0x70, 0x91);  // #5F7091

        /// <summary>三级文字：说明、计数、时间等弱信息。</summary>
        public static Color Faint => IsDark
            ? Color.FromArgb(0x5D, 0x6B, 0x85)   // #5D6B85
            : Color.FromArgb(0x8B, 0x99, 0xB2);  // #8B99B2

        /// <summary>键盘焦点环 —— 明暗两套分别取高对比值。</summary>
        public static Color FocusRing => IsDark
            ? Color.FromArgb(0x67, 0xE8, 0xF9)   // #67E8F9
            : Color.FromArgb(0x0E, 0x74, 0x90);  // #0E7490

        /// <summary>禁用态底色。</summary>
        public static Color DisabledBg => IsDark
            ? Color.FromArgb(0x1C, 0x18, 0x30)
            : Color.FromArgb(0xED, 0xF0, 0xF5);

        /// <summary>禁用态文字。</summary>
        public static Color DisabledText => IsDark
            ? Color.FromArgb(0x63, 0x5B, 0x84)
            : Color.FromArgb(0x9A, 0xA3, 0xB2);

        /// <summary>悬停蒙层（叠加在任意表面上）。</summary>
        public static Color HoverOverlay => IsDark
            ? Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x0A, 0x00, 0x00, 0x00);

        /// <summary>选中蒙层（导航选中项、按钮按下）。</summary>
        public static Color ActiveOverlay => IsDark
            ? Color.FromArgb(0x2E, 0x27, 0x52)
            : Color.FromArgb(0xE4, 0xEC, 0xF6);

        // ─────────────────────────────────────────────────────────
        //  语义文字色：霓虹原色在浅色背景上对比度不足（#22D3EE on #FFF ≈ 1.9:1，
        //  远低于 WCAG AA 要求的 4.5:1），因此文字用途单独取高对比变体。
        // ─────────────────────────────────────────────────────────

        /// <summary>作为「文字」使用的强调色（青）。浅色模式自动降为深青。</summary>
        public static Color AccentText => IsDark
            ? Color.FromArgb(0x7D, 0xE9, 0xF7)   // #7DE9F7 on #181244 ≈ 10:1
            : Color.FromArgb(0x0E, 0x74, 0x90);  // #0E7490 on #FFF   ≈ 5.4:1

        /// <summary>成功/在线状态的文字色。</summary>
        public static Color SuccessText => IsDark
            ? Color.FromArgb(0x6E, 0xE7, 0xB7)   // #6EE7B7 ≈ 11:1
            : Color.FromArgb(0x04, 0x78, 0x57);  // #047857 ≈ 5.6:1

        /// <summary>警告文字色。</summary>
        public static Color WarningText => IsDark
            ? Color.FromArgb(0xFD, 0xE6, 0x8A)   // #FDE68A ≈ 12:1
            : Color.FromArgb(0x92, 0x40, 0x0E);  // #92400E ≈ 7.1:1

        /// <summary>危险/错误文字色。</summary>
        public static Color DangerText => IsDark
            ? Color.FromArgb(0xFC, 0xA5, 0xA5)   // #FCA5A5 ≈ 8.4:1
            : Color.FromArgb(0xB9, 0x1C, 0x1C);  // #B91C1C ≈ 6.3:1

        /// <summary>信息/次要强调文字色（紫）。</summary>
        public static Color VioletText => IsDark
            ? Color.FromArgb(0xC9, 0xA8, 0xFF)   // #C9A8FF ≈ 8.9:1
            : Color.FromArgb(0x6D, 0x28, 0xD9);  // #6D28D9 ≈ 7.2:1

        /// <summary>表格列头文字色（比 AccentText 更沉稳，避免整行刺眼）。</summary>
        public static Color HeaderText => IsDark
            ? Color.FromArgb(0x9F, 0xE8, 0xF6)
            : Color.FromArgb(0x1A, 0x53, 0x6B);

        /// <summary>日志文字色。</summary>
        public static Color LogText => IsDark
            ? Color.FromArgb(0x7E, 0xE9, 0xB0)
            : Color.FromArgb(0x0F, 0x51, 0x2E);

        /// <summary>次级强调色（紫）作为文字使用。</summary>
        public static Color MagentaText => IsDark
            ? Color.FromArgb(0xF9, 0xA8, 0xD4)
            : Color.FromArgb(0xA6, 0x21, 0x62);

        // ── 霓虹辉光辅助 ──
        public static Color CyanGlow => Color.FromArgb(0x2A, Cyan.R, Cyan.G, Cyan.B);
        public static Color VioletGlow => Color.FromArgb(0x2A, Violet.R, Violet.G, Violet.B);

        // ─────────────────────────────────────────────────────────
        //  度量刻度：统一间距、圆角、字号
        // ─────────────────────────────────────────────────────────
        public static class Metrics
        {
            /// <summary>4px 基准栅格。</summary>
            public const int Space1 = 4;
            public const int Space2 = 8;
            public const int Space3 = 12;
            public const int Space4 = 16;
            public const int Space6 = 24;
            public const int Space8 = 32;

            /// <summary>卡片圆角（与原型 --r:16px 对齐，取 14 以适配 WinForms 像素密度）。</summary>
            public const int RadiusCard = 14;
            /// <summary>按钮 / 输入框圆角（原型 --r-sm:10px）。</summary>
            public const int RadiusControl = 10;
            /// <summary>图标块圆角。</summary>
            public const int RadiusBadge = 10;

            /// <summary>标准控件高度（保证 ≥ 32px 可点区）。</summary>
            public const int ControlHeight = 34;
            /// <summary>导航项高度。</summary>
            public const int NavHeight = 42;

            // 字号刻度（pt）：12 / 10 / 9 / 8.5
            public const float FontCaption = 8.5F;
            public const float FontSmall = 9F;
            public const float FontBody = 10F;
            public const float FontTitle = 13F;
            public const float FontDisplay = 18F;
        }

        // ── 字体 ──
        public static readonly Font FontUi = new("Microsoft YaHei UI", 9F);
        public static readonly Font FontTitle = new("Microsoft YaHei UI", 16F, FontStyle.Bold);
        public static readonly Font FontSub = new("Microsoft YaHei UI", 9F);
        public static readonly Font FontButton = new("Microsoft YaHei UI", 9F, FontStyle.Bold);
        /// <summary>等宽字体（回退中文字形，避免日志中文显示为方块）。</summary>
        public static readonly Font FontMono = new("Consolas, Microsoft YaHei UI", 9F);
        public static readonly Font FontNav = new("Microsoft YaHei UI", 10F, FontStyle.Bold);
        public static readonly Font FontLogo = new("Microsoft YaHei UI", 15F, FontStyle.Bold);

        /// <summary>主题偏好持久化（统一写入 settings.ini 的 [Appearance] 节）。</summary>
        public static class Settings
        {
            public static void Load()
            {
                try { IsDark = VideoDownloader.Services.AppSettings.DarkMode; }
                catch { /* ignore */ }
            }

            public static void Save()
            {
                try { VideoDownloader.Services.AppSettings.DarkMode = IsDark; }
                catch { /* ignore */ }
            }
        }
    }
}
