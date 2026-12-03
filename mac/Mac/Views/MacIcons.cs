using System;
using System.Collections.Generic;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using VideoDownloader.Services;

namespace VideoDownloader.Mac.Views
{
    /// <summary>平台元信息（key / 显示名 / 图标 / 主色）。</summary>
    public sealed class PlatformDef
    {
        public string Key;
        public string Name;
        public string Icon;
        public Avalonia.Media.Color Accent;
        public string Domain;
    }

    /// <summary>
    /// macOS 版平台图标加载。
    ///
    /// 资源来自 Resources/Platforms/*.png（与 Windows 版同一批文件），
    /// 以 AvaloniaResource 嵌入到 macOS 工程。
    ///
    /// 注意 Windows 端 PlatformIcons 有个别名映射（douyin→tiktok），
    /// 那是历史遗留（当初没有抖音图标）。这里按真实文件名取，
    /// 避免出现「抖音显示成 TikTok 图标」这类错配。
    /// </summary>
    public static class MacIcons
    {
        private static readonly Dictionary<string, Bitmap> Cache =
            new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);

        /// <summary>七个平台，顺序与 Windows 版侧栏一致。</summary>
        public static readonly PlatformDef[] Platforms =
        {
            new PlatformDef { Key = "douyin",      Name = "抖音",   Icon = "douyin.png",      Accent = Avalonia.Media.Color.Parse("#FE2C55"), Domain = "douyin.com" },
            new PlatformDef { Key = "xiaohongshu", Name = "小红书", Icon = "xiaohongshu.png", Accent = Avalonia.Media.Color.Parse("#FF2442"), Domain = "xiaohongshu.com" },
            new PlatformDef { Key = "bilibili",    Name = "哔哩哔哩", Icon = "bilibili.png",  Accent = Avalonia.Media.Color.Parse("#00A1D6"), Domain = "bilibili.com" },
            new PlatformDef { Key = "youtube",     Name = "YouTube", Icon = "youtube.png",     Accent = Avalonia.Media.Color.Parse("#FF0000"), Domain = "youtube.com" },
            new PlatformDef { Key = "x",           Name = "X",      Icon = "x.png",           Accent = Avalonia.Media.Color.Parse("#111111"), Domain = "x.com" },
            new PlatformDef { Key = "tiktok",      Name = "TikTok", Icon = "tiktok.png",      Accent = Avalonia.Media.Color.Parse("#25F4EE"), Domain = "tiktok.com" },
            new PlatformDef { Key = "telegram",    Name = "Telegram", Icon = "telegram.png",  Accent = Avalonia.Media.Color.Parse("#2AABEE"), Domain = "telegram.org" },
        };

        /// <summary>按资源文件名加载图标（16px）；取不到返回 null，调用方退回首字母色块。</summary>
        public static Bitmap Load(string fileName, int size = 16)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return null;

            var key = fileName + "@" + size;
            if (Cache.TryGetValue(key, out var cached)) return cached;

            try
            {
                // 图标以 AvaloniaResource 嵌入，程序集名与 avares:// 前缀一致
                var uri = new Uri($"avares://ShortVideoDownloader/Assets/Platforms/{fileName}");
                using (var stream = AssetLoader.Open(uri))
                {
                    if (stream == null) return null;
                    var bmp = new Bitmap(stream);
                    Cache[key] = bmp;
                    return bmp;
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
