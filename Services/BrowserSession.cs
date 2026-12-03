using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace VideoDownloader.Services
{
    /// <summary>
    /// 全局 WebView2 会话 + 全局 Cookie 中心（v1.1.0）。
    ///
    /// 解决的问题：
    ///   - 旧版登录窗口用 login-webview2、主页读取/关注同步用 webview2、内置浏览器又单独建环境，
    ///     三份互不共享的 Cookie，导致"登录了却还是拿不到关注列表"、每个窗口都要重新登录。
    ///   - 现在全应用共用唯一 user-data 目录、唯一 CoreWebView2Environment、UA 与设置统一；
    ///     登录成功后导出 cookies/{platform}-cookies.txt，并自动合并成 cookies/all-cookies.txt，
    ///     后者作为下载器（yt-dlp）的默认全局 Cookie 源，一次登录处处生效。
    ///   - 会话被清空或首次启动时，从 all-cookies.txt 把缺失的 Cookie 回灌到浏览器会话，
    ///     避免用户重复扫码登录。
    /// </summary>
    public static class BrowserSession
    {
        /// <summary>全局 UA（与 macOS 版共用同一份定义，避免两端 UA 混用触发风控）。</summary>
        public const string ChromeUA = CookieJar.ChromeUA;

        private static readonly string RootDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ShortVideoDownloader");

        /// <summary>全局唯一的用户数据目录（沿用旧登录窗口目录，保留已有登录态）。</summary>
        public static string UserDataDir => Path.Combine(RootDir, "login-webview2");

        public static string CookiesDir => LoginStateStore.CookiesDir;

        /// <summary>合并后的全局 Cookie 文件：yt-dlp / 所有内置页面共用。</summary>
        public static string AllCookiesPath => Path.Combine(CookiesDir, "all-cookies.txt");

        /// <summary>某平台涉及的域名（与 macOS 版共用同一份映射表）。</summary>
        public static string[] DomainsFor(string platformKey) => CookieJar.DomainsFor(platformKey);

        /// <summary>所有已知平台 key（供登录窗口/自检枚举）。</summary>
        public static IEnumerable<string> PlatformKeys => CookieJar.PlatformKeys;

        // ── 唯一环境：进程内所有 WebView2 控件共享 ──
        private static readonly Lazy<Task<CoreWebView2Environment>> SharedEnvironment =
            new Lazy<Task<CoreWebView2Environment>>(CreateEnvironmentAsync);

        private static async Task<CoreWebView2Environment> CreateEnvironmentAsync()
        {
            Directory.CreateDirectory(UserDataDir);
            return await CoreWebView2Environment.CreateAsync(null, UserDataDir);
        }

        /// <summary>
        /// 把一个 WebView2 控件接入全局会话：统一环境、统一 UA/设置，并在首次接入时恢复 Cookie。
        /// 必须在 UI 线程调用。返回 CoreWebView2 供调用方继续挂事件/注入脚本。
        /// </summary>
        public static async Task<CoreWebView2> AttachAsync(WebView2 browser, bool webMessage = true)
        {
            if (browser == null) throw new ArgumentNullException(nameof(browser));
            var env = await SharedEnvironment.Value;
            await browser.EnsureCoreWebView2Async(env);
            var core = browser.CoreWebView2;
            try
            {
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.UserAgent = ChromeUA;
                if (webMessage) core.Settings.IsWebMessageEnabled = true;
            }
            catch { /* 个别运行时版本设置不支持时忽略 */ }

            await RestoreMissingAsync(core);
            return core;
        }

        // ── Cookie 恢复（防止重复登录） ──
        private static readonly object RestoreGate = new object();
        private static bool _restoreDone;

        /// <summary>
        /// 从全局 Cookie 文件回灌会话中缺失的 Cookie。进程内只执行一次。
        /// 已存在的 Cookie 不覆盖，避免用旧文件冲掉刚登录的新会话。
        /// </summary>
        public static async Task<int> RestoreMissingAsync(CoreWebView2 core)
        {
            lock (RestoreGate)
            {
                if (_restoreDone) return 0;
                _restoreDone = true;
            }
            if (core == null) return 0;

            try
            {
                RebuildAllCookies();
                var lines = ReadValidLines(AllCookiesPath);
                if (lines.Count == 0) return 0;

                var mgr = core.CookieManager;
                var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    var current = await mgr.GetCookiesAsync(null);
                    foreach (var c in current) existing.Add(Key(c.Domain, c.Name, c.Path));
                }
                catch
                {
                    // 极少数运行时版本不允许 null uri：按域逐个查询作为兜底
                    foreach (var key in PlatformKeys)
                        foreach (var domain in DomainsFor(key))
                        {
                            try
                            {
                                var list = await mgr.GetCookiesAsync("https://" + domain.TrimStart('.'));
                                foreach (var c in list) existing.Add(Key(c.Domain, c.Name, c.Path));
                            }
                            catch { /* ignore */ }
                        }
                }

                var added = 0;
                foreach (var line in lines)
                {
                    CookieRow row;
                    if (!TryParseRow(line, out row)) continue;
                    var key = Key(row.Domain, row.Name, row.Path);
                    if (!existing.Add(key)) continue;
                    try
                    {
                        var cookie = mgr.CreateCookie(row.Name, row.Value, row.Domain, row.Path);
                        cookie.IsSecure = row.Secure;
                        if (row.Expires > 0)
                            cookie.Expires = DateTimeOffset.FromUnixTimeSeconds(row.Expires).UtcDateTime;
                        mgr.AddOrUpdateCookie(cookie);
                        added++;
                    }
                    catch { /* 单个非法 Cookie 不影响其它条目 */ }
                }
                WriteLog($"RESTORE from {AllCookiesPath}: +{added} cookies");
                return added;
            }
            catch (Exception ex)
            {
                WriteLog("RESTORE fail " + ex.Message);
                return 0;
            }
        }

        // ── 导出：单平台文件 + 全局合并 ──
        /// <summary>
        /// 登录成功后调用：导出该平台 Cookie 到 cookies/{key}-cookies.txt，
        /// 标记登录状态，并重建全局 all-cookies.txt。
        /// </summary>
        public static async Task<string> ExportPlatformAsync(
            CoreWebView2 core, string platformKey, IEnumerable<string> extraDomains = null)
        {
            if (core == null) throw new ArgumentNullException(nameof(core));
            if (string.IsNullOrWhiteSpace(platformKey)) throw new ArgumentException("platformKey");

            var domains = new HashSet<string>(DomainsFor(platformKey), StringComparer.OrdinalIgnoreCase);
            if (extraDomains != null)
                foreach (var d in extraDomains)
                    if (!string.IsNullOrWhiteSpace(d)) domains.Add(d);

            var manager = core.CookieManager;
            var found = new Dictionary<string, CoreWebView2Cookie>(StringComparer.Ordinal);
            foreach (var domain in domains)
            {
                try
                {
                    var list = await manager.GetCookiesAsync("https://" + domain.TrimStart('.'));
                    foreach (var c in list)
                    {
                        var key = Key(c.Domain, c.Name, c.Path);
                        CoreWebView2Cookie prev;
                        if (!found.TryGetValue(key, out prev) || c.Expires > prev.Expires) found[key] = c;
                    }
                }
                catch { /* 单个域读取失败继续 */ }
            }

            Directory.CreateDirectory(CookiesDir);
            var path = LoginStateStore.CookiePath(platformKey);
            WriteNetscape(path, found.Values);
            LoginStateStore.Mark(platformKey, path);
            var total = RebuildAllCookies();
            WriteLog($"EXPORT {platformKey}: {found.Count} cookies -> {path}; global={total}");
            return path;
        }

        /// <summary>清除某平台在全局会话与文件中的登录态。</summary>
        public static async Task ClearPlatformAsync(CoreWebView2 core, string platformKey)
        {
            if (core != null)
            {
                try
                {
                    var manager = core.CookieManager;
                    foreach (var domain in DomainsFor(platformKey))
                    {
                        var list = await manager.GetCookiesAsync("https://" + domain.TrimStart('.'));
                        foreach (var c in list) manager.DeleteCookie(c);
                    }
                }
                catch { /* ignore */ }
            }
            LoginStateStore.Clear(platformKey);
            RebuildAllCookies();
            WriteLog("CLEAR " + platformKey);
        }

        /// <summary>
        /// 合并所有单平台 Cookie 文件为全量 all-cookies.txt（yt-dlp 默认使用）。
        /// 去重键 domain|name|path；后写入的文件优先。返回最终 Cookie 条数。
        /// </summary>
        public static int RebuildAllCookies()
        {
            try
            {
                MigrateLegacyCookies();
                Directory.CreateDirectory(CookiesDir);
                Directory.CreateDirectory(CookiesDir);
                return MergeCookieFiles(Directory.GetFiles(CookiesDir, "*-cookies.txt"), AllCookiesPath);
            }
            catch (Exception ex)
            {
                WriteLog("REBUILD fail " + ex.Message);
                return 0;
            }
        }

        /// <summary>
        /// 合并任意若干 Netscape cookies.txt 到一个文件（去重键 domain|name|path，后文件优先）。
        /// 公开此方法是为了让 --cookie-selftest 能在隔离的临时目录里验证合并逻辑，不碰用户真实 Cookie。
        /// </summary>
        public static int MergeCookieFiles(IEnumerable<string> inputFiles, string outputPath)
            => CookieJar.MergeCookieFiles(inputFiles, outputPath);

        /// <summary>全局 Cookie 是否可用（有真实数据行）。</summary>
        public static bool HasGlobalCookies() => CookieJar.HasGlobalCookies(AllCookiesPath);

        public static int GlobalCookieCount()
        {
            try { return ReadValidLines(AllCookiesPath).Count; }
            catch { return 0; }
        }

        /// <summary>
        /// 读取文件里的有效 Cookie 数据行（委托核心层 CookieJar）。
        /// 注意：'#HttpOnly_' 前缀的行是合法数据行，不是注释。
        /// </summary>
        private static List<string> ReadValidLines(string path)
            => CookieJar.ReadValidLines(path);

        /// <summary>迁移旧版散落在根目录的 *-cookies.txt（保留原文件作备份，不删除）。</summary>
        private static void MigrateLegacyCookies()
        {
            try
            {
                if (!Directory.Exists(RootDir)) return;
                Directory.CreateDirectory(CookiesDir);
                foreach (var file in Directory.GetFiles(RootDir, "*-cookies.txt"))
                {
                    var dest = Path.Combine(CookiesDir, Path.GetFileName(file));
                    if (!File.Exists(dest) && new FileInfo(file).Length > 0)
                        File.Copy(file, dest, false);
                }
            }
            catch { /* ignore */ }
        }

        // ── Netscape cookies.txt 读写 ──
        /// <summary>
        /// 一行 Netscape 数据。写回浏览器会话时需要完整字段，
        /// 解析实现见核心层 CookieJar（Windows / macOS 共用同一份逻辑）。
        /// </summary>
        private struct CookieRow
        {
            public string Domain;
            public string Name;
            public string Path;
            public string Value;
            public bool Secure;
            public bool HttpOnly;
            public long Expires;
        }

        private static string Key(string domain, string name, string path)
            => CookieJar.Key(domain, name, path);

        private static bool TryParseRow(string line, out CookieRow row)
        {
            CookieJar.CookieRow parsed;
            var ok = CookieJar.TryParseRow(line, out parsed);
            row = new CookieRow
            {
                Domain = parsed.Domain,
                Name = parsed.Name,
                Path = parsed.Path,
                Value = parsed.Value,
                Secure = parsed.Secure,
                HttpOnly = parsed.HttpOnly,
                Expires = parsed.Expires
            };
            return ok;
        }

        /// <summary>
        /// 写 Netscape cookies.txt（委托核心层 CookieJar，与 macOS 版产出格式完全一致）。
        /// WebView2 的 Cookie 类型在这里转成平台无关的 CookieItem。
        /// </summary>
        public static void WriteNetscape(string path, IEnumerable<CoreWebView2Cookie> cookies)
        {
            var items = new List<CookieJar.CookieItem>();
            if (cookies != null)
            {
                foreach (var c in cookies)
                {
                    items.Add(new CookieJar.CookieItem
                    {
                        Name = c.Name,
                        Value = c.Value,
                        Domain = c.Domain,
                        Path = c.Path,
                        Expires = c.IsSession ? (DateTime?)null : c.Expires,
                        IsSecure = c.IsSecure,
                        IsHttpOnly = c.IsHttpOnly
                    });
                }
            }
            CookieJar.WriteNetscape(path, items);
        }

        private static void WriteLog(string message)
        {
            try
            {
                Directory.CreateDirectory(RootDir);
                File.AppendAllText(Path.Combine(RootDir, "session.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
            }
            catch { /* ignore */ }
        }
    }
}
