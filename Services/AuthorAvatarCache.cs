using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using VideoDownloader.UI;

namespace VideoDownloader.Services
{
    /// <summary>
    /// 抖音作者头像缓存：历史记录只保存 URL，图片落盘到 %LOCALAPPDATA%\ShortVideoDownloader\avatars，
    /// 任务档案离线也能显示；下载失败时用昵称首字生成占位图。
    /// </summary>
    public static class AuthorAvatarCache
    {
        private static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };

        public static string AvatarDir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ShortVideoDownloader", "avatars");

        public static async Task<Image> GetAsync(string key, string url, string displayName)
        {
            var cacheKey = string.IsNullOrWhiteSpace(key) ? displayName : key;
            if (string.IsNullOrWhiteSpace(cacheKey)) return Placeholder(displayName);

            Directory.CreateDirectory(AvatarDir);
            var path = Path.Combine(AvatarDir, SafeName(cacheKey) + ".img");
            try
            {
                if (File.Exists(path))
                {
                    var bytes = File.ReadAllBytes(path);
                    if (bytes.Length > 0) return ImageFromBytes(bytes);
                }
            }
            catch { /* 缓存损坏则重新下载 */ }

            if (string.IsNullOrWhiteSpace(url)) return Placeholder(displayName);
            try
            {
                var data = await Client.GetByteArrayAsync(url).ConfigureAwait(false);
                if (data == null || data.Length < 32) return Placeholder(displayName);
                var img = ImageFromBytes(data);
                File.WriteAllBytes(path, data);
                return img;
            }
            catch { return Placeholder(displayName); }
        }

        private static Image ImageFromBytes(byte[] bytes)
        {
            var ms = new MemoryStream(bytes);
            return new Bitmap(ms);
        }

        private static string SafeName(string value)
        {
            var sb = new StringBuilder();
            foreach (var c in value)
                sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
            return sb.ToString();
        }

        /// <summary>无头像时的圆形占位图：首字母 + 主题强调色。</summary>
        public static Image Placeholder(string name)
        {
            const int size = 40;
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var brush = new SolidBrush(Theme.Primary))
                    g.FillEllipse(brush, 0, 0, size - 1, size - 1);
                var text = string.IsNullOrWhiteSpace(name) ? "?" : name.Trim().Substring(0, 1).ToUpperInvariant();
                using (var font = new Font("Microsoft YaHei UI", 16F, FontStyle.Bold))
                using (var fore = new SolidBrush(Color.White))
                {
                    var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString(text, font, fore, new RectangleF(0, 0, size, size), sf);
                }
            }
            return bmp;
        }
    }
}
