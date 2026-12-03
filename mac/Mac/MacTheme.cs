using Avalonia;
using Avalonia.Media;

namespace VideoDownloader.Mac
{
    /// <summary>
    /// macOS 版主题令牌。
    ///
    /// 配色与 Windows 版（UI/Theme.cs）**逐值对齐** —— 两端是同一套设计，
    /// 改一处必须同步改另一处，避免用户跨平台切换时视觉割裂。
    ///
    /// Avalonia 的 Color 没有 System.Drawing 的 FromArgb，这里统一用 Color.Parse。
    /// </summary>
    public static class MacTheme
    {
        public static bool IsDark { get; set; } = true;

        // ── 品牌强调色（明暗通用） ──
        public static Color Cyan => Color.Parse("#29D9EE");
        public static Color Violet => Color.Parse("#9A6BFF");
        public static Color Magenta => Color.Parse("#EC4899");
        public static Color Amber => Color.Parse("#FFC86B");

        public static Color Primary => Cyan;
        public static Color Accent => Violet;
        public static Color Danger => Color.Parse("#FF6B8A");
        public static Color Success => Color.Parse("#43D69B");
        public static Color Warning => Amber;
        public static Color Info => Cyan;

        // ── 语义色板 ──
        public static Color Bg => IsDark ? Color.Parse("#070B14") : Color.Parse("#EEF3FB");
        public static Color Elevated => IsDark ? Color.Parse("#0E1524") : Color.Parse("#F4F8FF");
        public static Color Surface => IsDark ? Color.Parse("#131B2D") : Colors.White;
        public static Color SurfaceAlt => IsDark ? Color.Parse("#162036") : Color.Parse("#F7FAFF");
        public static Color Abyss => IsDark ? Color.Parse("#0A101C") : Color.Parse("#E6EDF8");
        public static Color Border => IsDark ? Color.Parse("#24304A") : Color.Parse("#D5E0F0");
        public static Color BorderStrong => IsDark ? Color.Parse("#3A4C6B") : Color.Parse("#B9C9E0");
        public static Color Text => IsDark ? Color.Parse("#E9F0FC") : Color.Parse("#16243D");
        public static Color TextMuted => IsDark ? Color.Parse("#8796B2") : Color.Parse("#5F7091");
        public static Color Faint => IsDark ? Color.Parse("#5D6B85") : Color.Parse("#8B99B2");
        public static Color FocusRing => IsDark ? Color.Parse("#67E8F9") : Color.Parse("#0E7490");
        public static Color DisabledBg => IsDark ? Color.Parse("#1C1830") : Color.Parse("#EDF0F5");
        public static Color DisabledText => IsDark ? Color.Parse("#635B84") : Color.Parse("#9AA3B2");
        public static Color HoverOverlay => IsDark ? Color.Parse("#14FFFFFF") : Color.Parse("#0A000000");
        public static Color ActiveOverlay => IsDark ? Color.Parse("#2E2752") : Color.Parse("#E4ECF6");

        // ── 语义文字色 ──
        public static Color AccentText => IsDark ? Color.Parse("#7DE9F7") : Color.Parse("#0E7490");
        public static Color SuccessText => IsDark ? Color.Parse("#6EE7B7") : Color.Parse("#047857");
        public static Color WarningText => IsDark ? Color.Parse("#FDE68A") : Color.Parse("#92400E");
        public static Color DangerText => IsDark ? Color.Parse("#FCA5A5") : Color.Parse("#B91C1C");
        public static Color VioletText => IsDark ? Color.Parse("#C9A8FF") : Color.Parse("#6D28D9");
        public static Color HeaderText => IsDark ? Color.Parse("#9FE8F6") : Color.Parse("#1A536B");
        public static Color LogText => IsDark ? Color.Parse("#7EE9B0") : Color.Parse("#0F512E");
        public static Color MagentaText => IsDark ? Color.Parse("#F9A8D4") : Color.Parse("#A62162");

        // ── 度量 ──
        public static class Metrics
        {
            public const int Space1 = 4;
            public const int Space2 = 8;
            public const int Space3 = 12;
            public const int Space4 = 16;
            public const int Space6 = 24;
            public const int Space8 = 32;
            public const int RadiusCard = 14;
            public const int RadiusControl = 10;
            public const int RadiusBadge = 10;
            public const int ControlHeight = 34;
            public const int NavHeight = 42;
            public const int SidebarWidth = 200;
        }
    }
}
