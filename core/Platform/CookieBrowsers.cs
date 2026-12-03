using System;
using System.Collections.Generic;

namespace VideoDownloader.Platform
{
    /// <summary>
    /// Cookie 浏览器目录 + 平台首页探测地址（两端共用）。
    ///
    /// 背景：Windows 版用 WebView2 内嵌浏览器导出 Cookie；
    /// macOS 没有 WebView2 对应物，改用 yt-dlp 的 --cookies-from-browser
    /// 直接读取系统浏览器（Safari / Chrome / Firefox）的 Cookie 落盘成 Netscape 格式。
    ///
    /// 实测结论（yt-dlp 2026.11.23）：
    ///   - `--cookies-from-browser X --cookies OUT` 会把浏览器里的 Cookie **全量**写进 OUT，
    ///     即使后续提取器失败（例如 "Unsupported URL"）也照样落盘；
    ///   - 浏览器 Cookie 读取失败时（DPAPI 解密失败 / 浏览器数据库被锁 / 浏览器未安装），
    ///     yt-dlp 直接报错并且**不会创建** OUT 文件；
    ///   - 命令必须带至少一个 URL，否则以 "must provide at least one URL" 退出。
    /// 所以：导出时必须附一个首页 URL 触发一次请求，再按平台域名过滤保留的行。
    /// </summary>
    public static class CookieBrowsers
    {
        /// <summary>macOS 上可用的浏览器（yt-dlp --cookies-from-browser 取值）。</summary>
        public static readonly string[] MacOs = { "safari", "chrome", "firefox" };

        /// <summary>Windows 上可用的浏览器。</summary>
        public static readonly string[] Windows = { "edge", "chrome", "firefox" };

        /// <summary>当前平台的浏览器列表。</summary>
        public static string[] ForCurrentPlatform
            => PlatformInfo.IsMacOS ? MacOs : Windows;

        /// <summary>当前平台的默认浏览器。</summary>
        public static string Default
            => PlatformInfo.IsMacOS ? "safari" : "edge";

        /// <summary>浏览器 key 的本地化显示名。</summary>
        public static string DisplayName(string key)
        {
            switch ((key ?? "").Trim().ToLowerInvariant())
            {
                case "safari": return "Safari";
                case "chrome": return "Chrome";
                case "firefox": return "Firefox";
                case "edge": return "Edge";
                case "brave": return "Brave";
                case "opera": return "Opera";
                case "vivaldi": return "Vivaldi";
                case "chromium": return "Chromium";
                default: return string.IsNullOrWhiteSpace(key) ? "" : key;
            }
        }

        private static readonly Dictionary<string, string> HomeUrls =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "douyin", "https://www.douyin.com/" },
                { "xiaohongshu", "https://www.xiaohongshu.com/" },
                { "bilibili", "https://www.bilibili.com/" },
                { "youtube", "https://www.youtube.com/" },
                { "x", "https://x.com/" },
                { "tiktok", "https://www.tiktok.com/" },
                { "telegram", "https://web.telegram.org/" },
                { "weibo", "https://weibo.com/" },
                { "kuaishou", "https://www.kuaishou.com/" },
                { "zhihu", "https://www.zhihu.com/" },
            };

        /// <summary>
        /// 平台首页（探测 URL）。用于让 yt-dlp 真正发一次请求，从而把浏览器 Cookie 落盘。
        /// </summary>
        public static string HomeUrl(string platformKey)
        {
            string url;
            if (!string.IsNullOrWhiteSpace(platformKey) && HomeUrls.TryGetValue(platformKey, out url))
                return url;

            var domains = Services.CookieJar.DomainsFor(platformKey);
            var host = domains.Length > 0 ? domains[0].TrimStart('.') : "example.com";
            return "https://" + host + "/";
        }
    }
}
