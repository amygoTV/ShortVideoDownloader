using System;
using System.Drawing;
using System.Reflection;

namespace VideoDownloader.UI
{
    /// <summary>从嵌入资源加载各平台公开图标（白色透明 PNG）。</summary>
    public static class PlatformIcons
    {
        private static readonly Assembly Asm = typeof(PlatformIcons).Assembly;
        private static readonly System.Collections.Generic.Dictionary<string, Image> Cache =
            new System.Collections.Generic.Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);

        public static Image Get(string key, int size = 24)
        {
            if (string.IsNullOrWhiteSpace(key)) return null;
            var cacheKey = key + "@" + size;
            if (Cache.TryGetValue(cacheKey, out var cached)) return cached;

            var resource = "VideoDownloader.Resources.Platforms." + key + ".png";
            using (var stream = Asm.GetManifestResourceStream(resource))
            {
                if (stream == null)
                {
                    // 别名：导航用的短 key 与资源文件名对齐
                    if (key == "bili") return Get("bilibili", size);
                    if (key == "douyin") return Get("tiktok", size);
                    return null;
                }

                var source = new Bitmap(stream);
                if (source.Width == size && source.Height == size)
                {
                    Cache[cacheKey] = source;
                    return source;
                }

                var scaled = new Bitmap(size, size);
                using (var g = Graphics.FromImage(scaled))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
                    g.DrawImage(source, new Rectangle(0, 0, size, size));
                }
                source.Dispose();
                Cache[cacheKey] = scaled;
                return scaled;
            }
        }
    }
}
