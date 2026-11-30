using System;
using System.Collections.Generic;
using System.IO;

namespace VideoDownloader.Services
{
    /// <summary>
    /// 平台登录状态：以已导出的 cookies.txt 为准，状态写入 settings.ini。
    /// 与 UiLoginForm 的导出目录约定一致：%LOCALAPPDATA%\ShortVideoDownloader\cookies\{key}-cookies.txt
    ///
    /// 判定比"文件存在即登录"更严格：除文件体积外，还检查 Netscape cookies.txt 中
    /// 是否含该平台的登录标记 Cookie（sessionid / SESSDATA / auth_token ...）。
    /// 这样"点了导出但其实是空会话"或"手动建了个空文件"不会被误判为已登录。
    /// </summary>
    public static class LoginStateStore
    {
        // 登录标记 Cookie 名（与 UiLoginForm.Platforms 保持一致）
        private static readonly Dictionary<string, string[]> LoginMarkers =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                { "douyin",   new[] { "sessionid", "sessionid_ss", "sid_guard", "passport_csrf_token" } },
                { "bilibili", new[] { "SESSDATA", "bili_jct", "DedeUserID" } },
                { "youtube",  new[] { "LOGIN_INFO", "SAPISID", "HSID", "SID", "SSID" } },
                { "x",        new[] { "auth_token", "ct0" } },
                { "tiktok",   new[] { "sessionid", "sessionid_ss", "tt_csrf_token" } },
                { "xiaohongshu", new[] { "web_session", "a1", "gid" } },
                // 网页版没有稳定的登录标记 Cookie，文件含有效条目即视为已登录
                { "telegram", new string[0] },
            };

        public static string CookiesDir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ShortVideoDownloader", "cookies");

        public static string CookiePath(string platformKey)
            => Path.Combine(CookiesDir, platformKey + "-cookies.txt");

        /// <summary>
        /// 是否已登录：文件存在 + 有内容 + 命中任一登录标记 Cookie。
        /// </summary>
        public static bool IsLoggedIn(string platformKey)
        {
            if (string.IsNullOrWhiteSpace(platformKey)) return false;
            try
            {
                var path = CookiePath(platformKey);
                if (!File.Exists(path)) return false;
                if (new FileInfo(path).Length <= 40) return false;

                string[] markers;
                if (!LoginMarkers.TryGetValue(platformKey, out markers) || markers.Length == 0)
                    return true; // 无标记平台：有内容即算登录

                foreach (var line in File.ReadLines(path))
                {
                    // #HttpOnly_ 是合法 Cookie 行（抖音 sessionid 常见），不能当注释跳过。
                    if (string.IsNullOrWhiteSpace(line) ||
                        (line[0] == '#' && !line.StartsWith("#HttpOnly_", StringComparison.OrdinalIgnoreCase))) continue;
                    var cols = line.Split('\t');
                    if (cols.Length < 7) continue;
                    var name = cols[5];
                    var value = cols[6];
                    if (string.IsNullOrWhiteSpace(value)) continue;
                    foreach (var marker in markers)
                        if (string.Equals(name, marker, StringComparison.OrdinalIgnoreCase))
                            return true;
                }
                return false;
            }
            catch { return false; }
        }

        public static DateTime? LastLogin(string platformKey)
        {
            try
            {
                var path = CookiePath(platformKey);
                return File.Exists(path) ? new FileInfo(path).LastWriteTime : (DateTime?)null;
            }
            catch { return null; }
        }

        public static void Mark(string platformKey, string cookieFile)
        {
            if (string.IsNullOrWhiteSpace(platformKey)) return;
            AppSettings.File.Set("Login", platformKey, cookieFile ?? "");
        }

        public static string Get(string platformKey)
            => AppSettings.File.Get("Login", platformKey);

        public static void Clear(string platformKey)
        {
            try
            {
                var path = CookiePath(platformKey);
                if (File.Exists(path)) File.Delete(path);
            }
            catch { /* ignore */ }
            AppSettings.File.Set("Login", platformKey, "");
        }

        public static string StatusText(string platformKey)
        {
            if (!IsLoggedIn(platformKey)) return "未登录";
            var last = LastLogin(platformKey);
            return last.HasValue
                ? $"已登录 · {last.Value:yyyy-MM-dd HH:mm}"
                : "已登录";
        }
    }
}
