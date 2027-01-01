using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using VideoDownloader.Compat;
using VideoDownloader.Models;
using VideoDownloader.Platform;

namespace VideoDownloader.Services
{
    public sealed class BilibiliFollowingResult
    {
        public long UserId { get; set; }
        public string UserName { get; set; } = "";
        public int Total { get; set; }
        public List<FollowingEntry> Entries { get; set; } = new List<FollowingEntry>();
    }

    /// <summary>
    /// B 站关注列表读取：直接用已登录的 Cookie 调官方 Web 接口，不走浏览器自动化。
    ///
    /// 实测（2027-01）：
    ///   GET https://api.bilibili.com/x/web-interface/nav
    ///       → data.isLogin / data.mid / data.uname（用 Cookie 判断登录态并拿到自己的 mid）
    ///   GET https://api.bilibili.com/x/relation/followings?vmid={mid}&pn={page}&ps=50&amp;order=desc&amp;order_type=attention
    ///       → data.total + data.list[]（mid / uname / face / sign）
    /// 未登录返回 code=-101；Cookie 需要 SESSDATA 等 B 站域 Cookie，由全局 Cookie 文件提供。
    /// </summary>
    public static class BilibiliFollowingClient
    {
        private const string NavUrl = "https://api.bilibili.com/x/web-interface/nav";
        private const string FollowingUrl =
            "https://api.bilibili.com/x/relation/followings?vmid={0}&pn={1}&ps=50&order=desc&order_type=attention";

        private const string Ua =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
            "(KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36";

        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            var handler = new CompatHttpClientHandler
            {
                UseProxy = false,
                // 必须关闭 CookieContainer：否则 net48 的 HttpClientHandler 会用自己的空容器
                // 覆盖我们手工加的 Cookie 头，B 站接口一律返回 code=-101（未登录）。
                UseCookies = false,
                AllowAutoRedirect = true,
                ConnectTimeout = TimeSpan.FromSeconds(20),
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
        }

        /// <summary>从 Netscape cookie 文件里拼出 B 站域的 Cookie 请求头（自动跳过过期与空值）。</summary>
        public static string BuildCookieHeader(string cookieFile)
        {
            if (string.IsNullOrWhiteSpace(cookieFile)) return "";
            try
            {
                if (!System.IO.File.Exists(cookieFile)) return "";
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var pairs = new List<string>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var line in CookieJar.ReadValidLines(cookieFile))
                {
                    CookieJar.CookieRow row;
                    if (!CookieJar.TryParseRow(line, out row)) continue;
                    if (string.IsNullOrWhiteSpace(row.Value)) continue;
                    if (row.Expires > 0 && row.Expires < now) continue;
                    var dom = (row.Domain ?? "").TrimStart('.').ToLowerInvariant();
                    if (!(dom == "bilibili.com" || dom.EndsWith(".bilibili.com", StringComparison.Ordinal))) continue;
                    var pair = row.Name + "=" + row.Value;
                    if (seen.Add(pair)) pairs.Add(pair);
                }
                return string.Join("; ", pairs);
            }
            catch { return ""; }
        }

        public static bool HasSessionCookie(string cookieFile)
        {
            var header = BuildCookieHeader(cookieFile);
            return header.IndexOf("SESSDATA=", StringComparison.Ordinal) >= 0;
        }

        /// <summary>读取当前登录账号的全部关注（自动翻页）。</summary>
        public static async Task<BilibiliFollowingResult> FetchAsync(
            string cookieFile, IProgress<string> log, CancellationToken ct)
        {
            var cookie = BuildCookieHeader(cookieFile);
            if (cookie.Length == 0 || cookie.IndexOf("SESSDATA=", StringComparison.Ordinal) < 0)
                throw new InvalidOperationException("未找到 B 站登录 Cookie（缺少 SESSDATA），请先在平台页登录 B 站。");

            var navJson = await GetAsync(NavUrl, cookie, ct).ConfigureAwait(false);
            var nav = JObject.Parse(navJson);
            var navData = nav["data"] as JObject;
            var code = nav["code"]?.Value<int>() ?? -1;
            if (code != 0 || navData == null || !(navData["isLogin"]?.Value<bool>() ?? false))
                throw new InvalidOperationException(
                    "B 站登录态无效或已过期（code=" + code + "），请到平台页重新登录 B 站。");

            var mid = navData["mid"]?.Value<long>() ?? 0;
            if (mid <= 0) throw new InvalidOperationException("未能获取 B 站账号 mid。");
            var userName = navData["uname"]?.Value<string>() ?? "";

            var result = new BilibiliFollowingResult { UserId = mid, UserName = userName };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            const int pageSize = 50;
            var maxPages = 200; // 最多 10000 人，足够覆盖正常账号
            for (var page = 1; page <= maxPages; page++)
            {
                ct.ThrowIfCancellationRequested();
                var url = string.Format(CultureInfo.InvariantCulture, FollowingUrl, mid, page);
                var json = await GetAsync(url, cookie, ct).ConfigureAwait(false);
                var root = JObject.Parse(json);
                var rcode = root["code"]?.Value<int>() ?? -1;
                if (rcode != 0)
                    throw new InvalidOperationException(
                        "读取 B 站关注列表失败：code=" + rcode + " " + (root["message"]?.Value<string>() ?? ""));
                var data = root["data"] as JObject;
                if (data == null) break;
                var total = data["total"]?.Value<int>() ?? 0;
                if (total > 0) result.Total = total;
                var list = data["list"] as JArray;
                var pageCount = 0;
                if (list != null)
                {
                    foreach (var t in list)
                    {
                        var o = t as JObject;
                        if (o == null) continue;
                        var uid = o["mid"]?.ToString() ?? "";
                        if (string.IsNullOrWhiteSpace(uid) || !seen.Add(uid)) continue;
                        result.Entries.Add(new FollowingEntry
                        {
                            Platform = FollowingPlatform.Bilibili,
                            SecUid = uid,
                            Nickname = o["uname"]?.Value<string>() ?? uid,
                            Avatar = o["face"]?.Value<string>() ?? "",
                            Followed = true
                        });
                        pageCount++;
                    }
                }
                log?.Report(string.Format(
                    "B 站关注列表：第 {0} 页 +{1}，累计 {2}/{3}", page, pageCount, result.Entries.Count, result.Total));

                if (pageCount == 0) break;
                if (result.Total > 0 && result.Entries.Count >= result.Total) break;
                if (list != null && list.Count < pageSize) break;
            }
            return result;
        }

        /// <summary>离线解析关注列表接口 JSON（供自检）。</summary>
        public static List<FollowingEntry> ParseFollowingsJson(string json, out int total)
        {
            total = 0;
            var result = new List<FollowingEntry>();
            if (string.IsNullOrWhiteSpace(json)) return result;
            var root = JObject.Parse(json);
            if ((root["code"]?.Value<int>() ?? -1) != 0) return result;
            var data = root["data"] as JObject;
            if (data == null) return result;
            total = data["total"]?.Value<int>() ?? 0;
            var list = data["list"] as JArray;
            if (list == null) return result;
            foreach (var t in list.OfType<JObject>())
            {
                var uid = t["mid"]?.ToString() ?? "";
                if (string.IsNullOrWhiteSpace(uid)) continue;
                result.Add(new FollowingEntry
                {
                    Platform = FollowingPlatform.Bilibili,
                    SecUid = uid,
                    Nickname = t["uname"]?.Value<string>() ?? uid,
                    Avatar = t["face"]?.Value<string>() ?? "",
                    Followed = true
                });
            }
            return result;
        }

        private static async Task<string> GetAsync(string url, string cookie, CancellationToken ct)
        {
            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                req.Headers.TryAddWithoutValidation("User-Agent", Ua);
                req.Headers.TryAddWithoutValidation("Referer", "https://www.bilibili.com/");
                req.Headers.TryAddWithoutValidation("Origin", "https://www.bilibili.com");
                req.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
                req.Headers.TryAddWithoutValidation("Cookie", cookie);
                using (var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct)
                           .ConfigureAwait(false))
                {
                    resp.EnsureSuccessStatusCode();
                    return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                }
            }
        }
    }
}
