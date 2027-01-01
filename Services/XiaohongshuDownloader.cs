using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using VideoDownloader.Compat;
using VideoDownloader.Models;
using VideoDownloader.Platform;

namespace VideoDownloader.Services;

/// <summary>
/// 一条解析后的小红书笔记（视频或图文）。
/// </summary>
public sealed class XiaohongshuMedia
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Author { get; set; } = "";
    public string AuthorId { get; set; } = "";
    public string AuthorAvatar { get; set; } = "";
    public string Thumbnail { get; set; } = "";
    public string WebpageUrl { get; set; } = "";
    public DateTime? PublishedAt { get; set; }
    public double DurationSeconds { get; set; }
    public bool IsVideo { get; set; }
    public List<VideoVariant> Variants { get; set; } = new List<VideoVariant>();
    public List<string> Images { get; set; } = new List<string>();
}

/// <summary>
/// 小红书笔记解析与下载（平台无关，Windows / macOS 共用同一份源码）。
///
/// 为什么不用 yt-dlp：yt-dlp 没有小红书提取器（2026.11.23 实测 Unsupported URL），
/// 所以这里直接解析笔记页 SSR 内嵌的 window.__INITIAL_STATE__。
///
/// 实测结论（2026-12/2027-01 真实笔记验证，勿凭猜测改动）：
///   1. 桌面 UA 访问笔记页经常被重定向到 /login（即使带游客 Cookie）；
///      移动 UA 访问同一链接会 302 到 /discovery/item/... 的 H5 页，SSR 里同样带完整笔记数据，且**无需登录**。
///      所以策略是：先桌面 UA（已登录时有更高码率/完整数据），失败或跳登录页立即用移动 UA 回退。
///   2. 数据结构按端不同：
///      桌面：note.noteDetailMap[note.firstNoteId].note
///      移动：noteData.data.noteData
///   3. 视频流位置：
///      桌面 note.video.media.stream（键是 EF5/EF4…，每个值是数组，条目有 masterUrl/backupUrls/height/videoBitrate）
///      移动 note.video.media.stream（键是 h264 / h265）
///      统一收集所有 stream 属性下的数组条目即可兼容两端。
///   4. SSR 脚本不是合法 JSON：含 `:undefined` 与 `new Set([...])`，需先清洗再解析。
///   5. 链接必须保留 xsec_token / xsec_source 查询参数，否则返回 404 或拦截。
/// </summary>
public static class XiaohongshuDownloader
{
    private const string PcUa =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
        "(KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36";

    private const string MobileUa =
        "Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 " +
        "(KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1";

    private const string Referer = "https://www.xiaohongshu.com/";

    private static readonly HttpClient PageHttp = CreateClient(true);
    private static readonly HttpClient RedirectHttp = CreateClient(false);

    // ─────────────────────────────────────────────────────────────
    //  URL 工具
    // ─────────────────────────────────────────────────────────────

    private static readonly Regex NoteIdRegex = new Regex(
        @"/(?:explore|discovery/item|user/profile)/([0-9a-fA-F]{24})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool IsXiaohongshuUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        try
        {
            var host = new Uri(NormalizeUrl(url)).Host.ToLowerInvariant();
            return host.Contains("xiaohongshu.com") || host.Contains("xhslink.com") || host.Contains("xhslink.cn")
                   || host == "rednote.com" || host.EndsWith(".rednote.com");
        }
        catch { return false; }
    }

    public static string ExtractNoteId(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        var m = NoteIdRegex.Match(url);
        return m.Success ? m.Groups[1].Value : "";
    }

    private static string NormalizeUrl(string url)
    {
        var s = (url ?? "").Trim();
        if (s.StartsWith("//", StringComparison.Ordinal)) s = "https:" + s;
        else if (!s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                 !s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            s = "https://" + s;
        return s;
    }

    // ─────────────────────────────────────────────────────────────
    //  解析入口
    // ─────────────────────────────────────────────────────────────

    /// <summary>解析一条小红书笔记链接（支持 xhslink 短链 / explore / discovery/item）。</summary>
    public static async Task<XiaohongshuMedia> ResolveAsync(
        string url, string cookieSource, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url))
            throw new ArgumentException("链接为空");

        var target = NormalizeUrl(url);
        var cookieHeader = await BuildCookieHeaderAsync(cookieSource, ct).ConfigureAwait(false);

        string host;
        try { host = new Uri(target).Host.ToLowerInvariant(); }
        catch (Exception ex) { throw new InvalidOperationException("链接格式不正确：" + ex.Message); }

        if (host.Contains("xhslink"))
            target = await ResolveShortLinkAsync(target, cookieHeader, ct).ConfigureAwait(false);

        Exception last = null;

        // 1) 桌面 UA：已登录或游客 Cookie 有效时的首选
        try
        {
            using (var resp = await SendPageAsync(target, false, cookieHeader, ct).ConfigureAwait(false))
            {
                var finalUrl = resp.RequestMessage?.RequestUri?.ToString() ?? target;
                var html = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

                if (finalUrl.IndexOf("/login", StringComparison.OrdinalIgnoreCase) < 0 &&
                    finalUrl.IndexOf("/404", StringComparison.OrdinalIgnoreCase) < 0 &&
                    finalUrl.IndexOf("website-login", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    var media = ParseHtml(html, target);
                    if (media != null) return media;
                }
                last = new InvalidOperationException("桌面页面未返回笔记数据（需要登录或笔记不可见）");
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { last = ex; }

        // 2) 移动 UA 回退：公开笔记无需登录即可拿到完整 SSR 数据
        try
        {
            using (var resp = await SendPageAsync(target, true, cookieHeader, ct).ConfigureAwait(false))
            {
                var finalUrl = resp.RequestMessage?.RequestUri?.ToString() ?? target;
                var html = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

                if (finalUrl.IndexOf("website-login", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    finalUrl.IndexOf("/login", StringComparison.OrdinalIgnoreCase) >= 0)
                    throw new InvalidOperationException("小红书要求登录（请在平台页登录小红书或刷新 Cookie 后重试）");

                var media = ParseHtml(html, target);
                if (media != null) return media;
                last = new InvalidOperationException("页面中没有笔记数据（笔记可能已删除、设为私密或需要登录）");
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { last = ex; }

        throw new InvalidOperationException("小红书解析失败：" + (last?.Message ?? "未知原因"));
    }

    /// <summary>把解析结果写回队列条目。</summary>
    public static void Apply(DownloadItem item, XiaohongshuMedia media)
    {
        if (item == null || media == null) return;
        item.Platform = "xiaohongshu";
        if (!string.IsNullOrWhiteSpace(media.Id)) item.VideoId = media.Id;
        if (!string.IsNullOrWhiteSpace(media.Title)) item.Title = media.Title;
        if (!string.IsNullOrWhiteSpace(media.Author)) item.Author = media.Author;
        if (!string.IsNullOrWhiteSpace(media.AuthorAvatar)) item.AuthorAvatar = media.AuthorAvatar;
        if (media.PublishedAt.HasValue) item.Published = media.PublishedAt;
        item.Variants = media.Variants ?? new List<VideoVariant>();
        item.Images = media.Images ?? new List<string>();
        item.MediaType = media.IsVideo ? "video" : "images";
    }

    /// <summary>把队列条目还原成下载对象（批量下载阶段用：解析结果已缓存在条目上）。</summary>
    public static XiaohongshuMedia ToMedia(DownloadItem item)
    {
        if (item == null) return null;
        var variants = item.Variants ?? new List<VideoVariant>();
        var images = item.Images ?? new List<string>();
        var isImages = string.Equals(item.MediaType, "images", StringComparison.OrdinalIgnoreCase)
                       || (variants.Count == 0 && images.Count > 0);
        return new XiaohongshuMedia
        {
            Id = item.VideoId ?? "",
            Title = item.Title ?? "",
            Author = item.Author ?? "",
            AuthorAvatar = item.AuthorAvatar ?? "",
            WebpageUrl = item.Url ?? "",
            PublishedAt = item.Published,
            IsVideo = !isImages,
            Variants = variants,
            Images = images
        };
    }

    // ─────────────────────────────────────────────────────────────
    //  HTTP：页面请求 / 短链解析
    // ─────────────────────────────────────────────────────────────

    private static async Task<HttpResponseMessage> SendPageAsync(
        string url, bool mobile, string cookieHeader, CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", mobile ? MobileUa : PcUa);
        req.Headers.TryAddWithoutValidation("Accept",
            "text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8");
        req.Headers.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9,en;q=0.8");
        req.Headers.TryAddWithoutValidation("Referer", Referer);
        if (!string.IsNullOrEmpty(cookieHeader))
            req.Headers.TryAddWithoutValidation("Cookie", cookieHeader);

        var resp = await PageHttp.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct)
            .ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            var code = (int)resp.StatusCode;
            resp.Dispose();
            throw new InvalidOperationException("小红书返回 HTTP " + code);
        }
        return resp;
    }

    private static async Task<string> ResolveShortLinkAsync(
        string url, string cookieHeader, CancellationToken ct)
    {
        var current = url;
        for (var hop = 0; hop < 6; hop++)
        {
            using (var req = new HttpRequestMessage(HttpMethod.Get, current))
            {
                req.Headers.TryAddWithoutValidation("User-Agent", MobileUa);
                req.Headers.TryAddWithoutValidation("Accept", "text/html,*/*");
                if (!string.IsNullOrEmpty(cookieHeader))
                    req.Headers.TryAddWithoutValidation("Cookie", cookieHeader);

                using (var resp = await RedirectHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false))
                {
                    if (IsRedirect(resp.StatusCode) && resp.Headers.Location != null)
                    {
                        var loc = resp.Headers.Location;
                        var next = loc.IsAbsoluteUri
                            ? loc.ToString()
                            : new Uri(new Uri(current), loc).ToString();
                        current = next;
                        if (ExtractNoteId(current).Length > 0) return current;
                        continue;
                    }
                    return current;
                }
            }
        }
        return current;
    }

    // ─────────────────────────────────────────────────────────────
    //  SSR 解析
    // ─────────────────────────────────────────────────────────────

    /// <summary>从 HTML 中解析笔记；返回 null 表示页面里没有可用的笔记数据。</summary>
    public static XiaohongshuMedia ParseHtml(string html, string sourceUrl)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;

        var state = ExtractInitialStateJson(html);
        if (state == null) return null;

        JObject root;
        try { root = JObject.Parse(state); }
        catch { return null; }

        var note = FindNote(root);
        if (note == null || !note.HasValues) return null;

        var media = new XiaohongshuMedia
        {
            Id = FirstNonEmpty(JStr(note, "noteId"), ExtractNoteId(sourceUrl)),
            Title = JStr(note, "title").Trim(),
            Description = JStr(note, "desc"),
            WebpageUrl = ""
        };

        var user = note["user"] as JObject;
        if (user != null)
        {
            media.Author = FirstNonEmpty(JStr(user, "nickname"), JStr(user, "nickName"), JStr(user, "userName"));
            media.AuthorId = JStr(user, "userId");
            media.AuthorAvatar = JStr(user, "avatar");
        }

        var time = JLong(note, "time");
        if (time > 0)
        {
            try
            {
                // 桌面端是毫秒；极少数情况会是秒
                media.PublishedAt = time > 100000000000L
                    ? DateTimeOffset.FromUnixTimeMilliseconds(time).LocalDateTime
                    : DateTimeOffset.FromUnixTimeSeconds(time).LocalDateTime;
            }
            catch { /* 忽略异常时间 */ }
        }

        // 视频流
        var video = note["video"] as JObject;
        if (video != null) CollectVideo(media, video);

        // 图文
        var images = CollectImages(note);

        media.IsVideo = media.Variants.Count > 0;
        if (media.IsVideo)
        {
            // 视频笔记的 imageList 只是封面/首帧，不当作图集下载
        }
        else if (images.Count > 0)
        {
            media.Images = images;
        }
        else
        {
            // 既没视频也没图片：纯文字/已删除笔记
            return null;
        }

        // 封面
        var cover = note["cover"] as JObject;
        media.Thumbnail = cover != null
            ? FirstNonEmpty(JStr(cover, "urlDefault"), JStr(cover, "url"))
            : "";
        if (string.IsNullOrWhiteSpace(media.Thumbnail) && images.Count > 0)
            media.Thumbnail = images[0];

        // 标题兜底
        if (string.IsNullOrWhiteSpace(media.Title))
        {
            var firstLine = (media.Description ?? "").Split('\n').Select(x => x.Trim())
                .FirstOrDefault(x => x.Length > 0);
            media.Title = !string.IsNullOrWhiteSpace(firstLine)
                ? firstLine.Substring(0, Math.Min(firstLine.Length, 60))
                : "小红书笔记 " + media.Id;
        }

        media.WebpageUrl = "https://www.xiaohongshu.com/explore/" + media.Id;
        return media;
    }

    private static JObject FindNote(JObject root)
    {
        // 桌面端：note.noteDetailMap[firstNoteId].note
        var noteRoot = root["note"] as JObject;
        if (noteRoot != null)
        {
            var map = noteRoot["noteDetailMap"] as JObject;
            var firstId = JStr(noteRoot, "firstNoteId");
            if (map != null)
            {
                if (!string.IsNullOrWhiteSpace(firstId))
                {
                    var n = map[firstId]?["note"] as JObject;
                    if (n != null && n.HasValues) return n;
                }
                foreach (var p in map.Properties())
                {
                    var n = p.Value?["note"] as JObject;
                    if (n != null && n.HasValues) return n;
                }
            }
        }

        // 移动端：noteData.data.noteData
        var mobile = root.SelectToken("noteData.data.noteData") as JObject;
        if (mobile != null && mobile.HasValues) return mobile;

        return null;
    }

    private static void CollectVideo(XiaohongshuMedia media, JObject video)
    {
        var mediaNode = video["media"] as JObject;
        var stream = mediaNode?["stream"] as JObject ?? video["stream"] as JObject;
        long maxDurationMs = 0;

        if (stream != null)
        {
            foreach (var prop in stream.Properties())
            {
                var arr = prop.Value as JArray;
                if (arr == null) continue;

                foreach (var raw in arr)
                {
                    var entry = raw as JObject;
                    if (entry == null) continue;

                    var url = FirstNonEmpty(JStr(entry, "masterUrl"), JStr(entry, "url"));
                    if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                    url = url.Replace("\\u002F", "/");

                    if (media.Variants.Any(v => string.Equals(v.Url, url, StringComparison.OrdinalIgnoreCase)))
                        continue;

                    var width = (int)JLong(entry, "width");
                    var height = (int)JLong(entry, "height");
                    var bitrate = JLong(entry, "videoBitrate");
                    if (bitrate <= 0) bitrate = JLong(entry, "avgBitrate");

                    var codec = FirstNonEmpty(JStr(entry, "videoCodec"), prop.Name);
                    var isH265 = codec.IndexOf("265", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 prop.Name.IndexOf("265", StringComparison.OrdinalIgnoreCase) >= 0;

                    var dur = JLong(entry, "videoDuration");
                    if (dur <= 0) dur = JLong(entry, "duration");
                    if (dur > maxDurationMs) maxDurationMs = dur;

                    var alts = new List<string>();
                    var backups = entry["backupUrls"] as JArray;
                    if (backups != null)
                    {
                        foreach (var b in backups)
                        {
                            var s = (b?.ToString() ?? "").Replace("\\u002F", "/");
                            if (s.StartsWith("http", StringComparison.OrdinalIgnoreCase)) alts.Add(s);
                        }
                    }

                    var gear = FirstNonEmpty(JStr(entry, "streamDesc"), codec);
                    media.Variants.Add(new VideoVariant
                    {
                        Gear = gear,
                        Url = url,
                        AltUrls = alts,
                        Width = width,
                        Height = height,
                        Bitrate = bitrate,
                        IsH265 = isH265
                    });
                }
            }
        }

        if (maxDurationMs > 0)
            media.DurationSeconds = maxDurationMs / 1000.0;

        if (media.DurationSeconds <= 0)
        {
            var d = JLong(mediaNode?["video"] as JObject, "duration");
            if (d > 0) media.DurationSeconds = d > 1000 ? d / 1000.0 : d;
        }
        if (media.DurationSeconds <= 0)
        {
            var capa = video["capa"] as JObject;
            media.DurationSeconds = JLong(capa, "duration");
        }

        // 清晰度从高到低排列，选择器本身也会按短边/码率重排
        media.Variants = media.Variants
            .OrderByDescending(v => v.ShortSide)
            .ThenBy(v => v.IsH265 ? 1 : 0)
            .ThenByDescending(v => v.Bitrate)
            .ToList();
    }

    private static List<string> CollectImages(JObject note)
    {
        var result = new List<string>();
        var arr = note["imageList"] as JArray;
        if (arr == null) return result;

        foreach (var raw in arr)
        {
            var im = raw as JObject;
            if (im == null) continue;

            var url = FirstNonEmpty(JStr(im, "urlDefault"), JStr(im, "url"));
            if (string.IsNullOrWhiteSpace(url))
            {
                var info = im["infoList"] as JArray;
                if (info != null)
                {
                    // 取最后一个有效地址（通常是 WB_DFT 原图）
                    foreach (var it in info.OfType<JObject>().Reverse())
                    {
                        var u = JStr(it, "url");
                        if (u.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { url = u; break; }
                    }
                }
            }

            if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
            url = url.Replace("\\u002F", "/");
            if (!result.Contains(url)) result.Add(url);
        }
        return result;
    }

    /// <summary>提取 window.__INITIAL_STATE__ 的 JSON 文本（清洗 JS 特有语法，使其可被 JSON 解析）。</summary>
    public static string ExtractInitialStateJson(string html)
    {
        const string marker = "window.__INITIAL_STATE__";
        var idx = html.IndexOf(marker, StringComparison.Ordinal);
        if (idx < 0) return null;

        var start = html.IndexOf('{', idx + marker.Length);
        if (start < 0) return null;

        var sb = new StringBuilder(65536);
        var depth = 0;
        var inStr = false;
        var esc = false;

        for (var i = start; i < html.Length; i++)
        {
            var c = html[i];
            if (inStr)
            {
                if (esc) esc = false;
                else if (c == '\\') esc = true;
                else if (c == '"') inStr = false;
            }
            else
            {
                if (c == '"') inStr = true;
                else if (c == '{') depth++;
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        sb.Append(c);
                        break;
                    }
                }
            }
            sb.Append(c);
        }

        if (sb.Length == 0) return null;
        var raw = sb.ToString();

        // JS 对象不是合法 JSON：:undefined → :null；new Set([...]) / new Map(...) → 空容器
        var cleaned = Regex.Replace(raw, @":\s*undefined(?=[,}\]])", ":null");
        cleaned = Regex.Replace(cleaned, @"new\s+Set\s*\(\[[^\]]*\]\)", "[]");
        cleaned = Regex.Replace(cleaned, @"new\s+Map\s*\([^)]*\)", "{}");
        return cleaned;
    }

    // ─────────────────────────────────────────────────────────────
    //  下载
    // ─────────────────────────────────────────────────────────────

    /// <summary>下载视频笔记。quality 为 best / 1080 / 720 / 480 / audio。</summary>
    public static async Task<string> DownloadVideoAsync(
        XiaohongshuMedia media,
        string quality,
        string targetPath,
        IProgress<DownloadProgress> progress,
        IProgress<string> log,
        CancellationToken ct,
        string ffmpegPath = null)
    {
        var variant = VideoVariantPicker.Pick(media?.Variants, quality)
            ?? throw new InvalidOperationException("这条小红书笔记没有可用的视频源。");

        var dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var audioOnly = quality == "audio" && !string.IsNullOrWhiteSpace(ffmpegPath);
        var videoPath = audioOnly ? targetPath + ".video.mp4" : targetPath;
        var tmp = videoPath + ".part";

        var urls = new List<string> { variant.Url };
        if (variant.AltUrls != null) urls.AddRange(variant.AltUrls);

        await DownloadCoreAsync(urls, tmp, progress, ct, log).ConfigureAwait(false);
        FileCompat.MoveOverwrite(tmp, videoPath);
        TryDelete(tmp + ".meta");

        if (audioOnly)
        {
            await ExtractAudioAsync(ffmpegPath, videoPath, targetPath, ct).ConfigureAwait(false);
            TryDelete(videoPath);
        }

        return targetPath;
    }

    /// <summary>下载图文笔记的全部原图到 targetDir（01.jpg / 02.jpg ...）。返回目录路径。</summary>
    public static async Task<string> DownloadImagesAsync(
        XiaohongshuMedia media,
        string targetDir,
        IProgress<DownloadProgress> progress,
        IProgress<string> log,
        CancellationToken ct)
    {
        if (media?.Images == null || media.Images.Count == 0)
            throw new InvalidOperationException("这条小红书笔记没有可下载的图片。");

        Directory.CreateDirectory(targetDir);
        var total = media.Images.Count;

        for (var i = 0; i < total; i++)
        {
            ct.ThrowIfCancellationRequested();
            var index = i;
            var basePath = Path.Combine(targetDir, (i + 1).ToString("00"));
            var tmp = basePath + ".part";

            log?.Report($"下载图片 {i + 1}/{total} ...");
            var ext = await DownloadImageAsync(
                media.Images[i], tmp, index, total, progress, ct).ConfigureAwait(false);

            var target = basePath + ext;
            FileCompat.MoveOverwrite(tmp, target);
            progress?.Report(new DownloadProgress((index + 1) * 100.0 / total, "", ""));
        }

        return targetDir;
    }

    private static async Task<string> DownloadImageAsync(
        string url, string tmpPath, int index, int total,
        IProgress<DownloadProgress> progress, CancellationToken ct)
    {
        for (var hop = 0; hop < 6; hop++)
        {
            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                req.Headers.TryAddWithoutValidation("User-Agent", PcUa);
                req.Headers.TryAddWithoutValidation("Referer", Referer);
                req.Headers.TryAddWithoutValidation("Accept", "image/avif,image/webp,image/*,*/*;q=0.8");

                using (var resp = await PageHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false))
                {
                    if (IsRedirect(resp.StatusCode) && resp.Headers.Location != null)
                    {
                        var loc = resp.Headers.Location;
                        url = loc.IsAbsoluteUri ? loc.ToString() : new Uri(new Uri(url), loc).ToString();
                        continue;
                    }
                    resp.EnsureSuccessStatusCode();

                    var contentType = resp.Content.Headers.ContentType?.MediaType ?? "";
                    if (contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) ||
                        contentType.IndexOf("json", StringComparison.OrdinalIgnoreCase) >= 0)
                        throw new InvalidOperationException("小红书返回的不是图片（" + contentType + "）");

                    var ext = contentType.IndexOf("png", StringComparison.OrdinalIgnoreCase) >= 0 ? ".png"
                        : contentType.IndexOf("webp", StringComparison.OrdinalIgnoreCase) >= 0 ? ".webp"
                        : ".jpg";

                    var contentLength = resp.Content.Headers.ContentLength ?? 0;

                    using (var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
                    using (var output = new FileStream(tmpPath, FileMode.Create, FileAccess.Write,
                        FileShare.None, 81920, true))
                    {
                        var buffer = new byte[81920];
                        long read = 0;
                        int n;
                        while ((n = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                        {
                            await output.WriteBytesAsync(buffer, n, ct).ConfigureAwait(false);
                            read += n;
                            if (contentLength > 0)
                            {
                                var frac = (double)read / contentLength;
                                progress?.Report(new DownloadProgress(
                                    MathCompat.Clamp((index + Math.Min(frac, 1)) * 100.0 / total, 0, 100), "", ""));
                            }
                        }
                        if (read < 256)
                            throw new InvalidOperationException("小红书返回的图片过小，可能已被限制访问。");
                    }
                    return ext;
                }
            }
        }
        throw new InvalidOperationException("小红书的图片跳转次数过多。");
    }

    private static async Task DownloadCoreAsync(
        IReadOnlyList<string> urls,
        string tmpPath,
        IProgress<DownloadProgress> progress,
        CancellationToken ct,
        IProgress<string> log)
    {
        var metaPath = tmpPath + ".meta";
        Exception last = null;

        foreach (var url in urls)
        {
            if (string.IsNullOrWhiteSpace(url)) continue;
            try
            {
                await DownloadOneAsync(url, tmpPath, metaPath, progress, ct, log).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                last = ex;
                log?.Report("小红书下载地址失败，尝试备用地址：" + Shorten(ex.Message));
            }
        }

        throw new InvalidOperationException(
            "小红书视频下载失败：" + (last?.Message ?? "没有可用的下载地址"));
    }

    private static async Task DownloadOneAsync(
        string url,
        string tmpPath,
        string metaPath,
        IProgress<DownloadProgress> progress,
        CancellationToken ct,
        IProgress<string> log)
    {
        // 断点续传：起点取 .part 的真实长度，meta 只用于确认归属同一 URL
        var fileLength = File.Exists(tmpPath) ? new FileInfo(tmpPath).Length : 0;
        var start = IsMetaForUrl(metaPath, url) ? fileLength : 0;

        if (fileLength > 0 && start == 0)
        {
            log?.Report("旧的断点文件与当前视频不匹配，已丢弃。");
            TryDelete(tmpPath);
        }
        else if (start > 0)
        {
            log?.Report($"检测到未完成的下载，从 {FormatSize(start)} 处继续。");
        }

        WriteResumeMeta(metaPath, url);

        var current = url;

        for (var hop = 0; hop < 6; hop++)
        {
            using (var req = new HttpRequestMessage(HttpMethod.Get, current))
            {
                req.Headers.TryAddWithoutValidation("User-Agent", PcUa);
                req.Headers.TryAddWithoutValidation("Referer", Referer);
                req.Headers.TryAddWithoutValidation("Accept", "*/*");
                if (start > 0)
                    req.Headers.TryAddWithoutValidation("Range", "bytes=" + start + "-");

                using (var resp = await PageHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false))
                {
                    if (IsRedirect(resp.StatusCode) && resp.Headers.Location != null)
                    {
                        var loc = resp.Headers.Location;
                        current = loc.IsAbsoluteUri ? loc.ToString() : new Uri(new Uri(current), loc).ToString();
                        continue;
                    }

                    if (start > 0 && resp.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
                    {
                        log?.Report("断点已失效，从头下载。");
                        start = 0;
                        TryDelete(tmpPath);
                        continue;
                    }

                    if (start > 0 && resp.StatusCode != HttpStatusCode.PartialContent)
                    {
                        log?.Report("服务器不支持断点续传，从头下载。");
                        start = 0;
                        TryDelete(tmpPath);
                    }

                    resp.EnsureSuccessStatusCode();

                    var mediaType = resp.Content.Headers.ContentType?.MediaType ?? "";
                    if (mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) ||
                        mediaType.IndexOf("json", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                        throw new InvalidOperationException(
                            "小红书返回的不是视频（" + mediaType + "）：" + Shorten(body));
                    }

                    long total;
                    var contentLength = resp.Content.Headers.ContentLength ?? 0;
                    var range = resp.Content.Headers.ContentRange;

                    if (start > 0 && range != null && range.From.HasValue && range.From.Value == start)
                        total = range.Length ?? (start + contentLength);
                    else if (start > 0)
                    {
                        log?.Report("服务器返回的续传起点不匹配，从头下载。");
                        start = 0;
                        TryDelete(tmpPath);
                        total = contentLength;
                    }
                    else
                    {
                        total = contentLength;
                    }

                    if (start > 0)
                        progress?.Report(new DownloadProgress(
                            MathCompat.Clamp(start * 100.0 / Math.Max(total, 1), 0, 100), "", ""));

                    using (var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
                    using (var output = new FileStream(
                        tmpPath, start > 0 ? FileMode.Append : FileMode.Create,
                        FileAccess.Write, FileShare.None, 81920, true))
                    {
                        var buffer = new byte[81920];
                        long read = start;
                        int n;

                        var watch = Stopwatch.StartNew();
                        long lastBytes = read;
                        var lastTime = TimeSpan.Zero;

                        while ((n = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                        {
                            await output.WriteBytesAsync(buffer, n, ct).ConfigureAwait(false);
                            read += n;

                            var elapsed = watch.Elapsed;
                            if ((elapsed - lastTime).TotalSeconds >= 0.5)
                            {
                                var speed = (read - lastBytes) / Math.Max(0.001, (elapsed - lastTime).TotalSeconds);
                                lastBytes = read;
                                lastTime = elapsed;

                                var pct = total > 0 ? read * 100.0 / total : 0;
                                var eta = total > 0 && speed > 1024
                                    ? TimeSpan.FromSeconds(Math.Max(0, total - read) / speed).ToString(@"mm\:ss")
                                    : "--:--";

                                progress?.Report(new DownloadProgress(
                                    MathCompat.Clamp(pct, 0, 100), FormatSize(speed) + "/s", eta));
                            }
                        }

                        if (read < 1024)
                            throw new InvalidOperationException("小红书返回的文件过小，可能已被限制访问。");

                        if (total > 0 && read < total)
                            throw new IOException("下载未完成，已保留断点：" + FormatSize(read) + " / " + FormatSize(total));
                    }

                    progress?.Report(new DownloadProgress(100, "", ""));
                    return;
                }
            }
        }

        throw new InvalidOperationException("小红书的下载跳转次数过多。");
    }

    private static async Task ExtractAudioAsync(
        string ffmpegPath, string videoPath, string audioPath, CancellationToken ct)
    {
        var info = new ProcessStartInfo(ffmpegPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        info.Arguments = ProcessCompat.BuildArguments(new[]
        {
            "-y", "-i", videoPath, "-vn", "-c:a", "libmp3lame", "-b:a", "192k", audioPath
        });
        info.EnvironmentVariables.Remove("HTTP_PROXY");
        info.EnvironmentVariables.Remove("HTTPS_PROXY");
        info.EnvironmentVariables.Remove("ALL_PROXY");

        using (var process = Process.Start(info)
            ?? throw new InvalidOperationException("无法启动 ffmpeg。"))
        {
            var stderr = await process.StandardError.ReadToEndAsync().ConfigureAwait(false);
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            if (process.ExitCode != 0)
                throw new InvalidOperationException("ffmpeg 提取音频失败：" + Shorten(stderr.Trim()));
        }
    }

    // ─────────────────────────────────────────────────────────────
    //  Cookie
    // ─────────────────────────────────────────────────────────────

    /// <summary>把 cookieSource（file:xxx / safari / chrome / edge ...）转成请求头 Cookie 串。</summary>
    private static async Task<string> BuildCookieHeaderAsync(string cookieSource, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cookieSource) || cookieSource == "none") return "";

        string path = null;
        if (cookieSource.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            path = cookieSource.Substring(5);
        }
        else
        {
            try
            {
                var svc = new YtDlpService();
                var res = await svc.ExportBrowserCookiesAsync(
                    LoginStateStore.CookiesDir, "xiaohongshu", ct, cookieSource).ConfigureAwait(false);
                if (res.Success) path = res.Path;
            }
            catch { /* 浏览器 Cookie 读不到时按无 Cookie 处理，仍有移动 H5 回退 */ }
        }

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return "";

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var pairs = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var line in CookieJar.ReadValidLines(path))
        {
            CookieJar.CookieRow row;
            if (!CookieJar.TryParseRow(line, out row)) continue;
            if (string.IsNullOrWhiteSpace(row.Value)) continue;
            if (row.Expires > 0 && row.Expires < now) continue;

            var dom = row.Domain.TrimStart('.');
            if (!(string.Equals(dom, "xiaohongshu.com", StringComparison.OrdinalIgnoreCase) ||
                  dom.EndsWith(".xiaohongshu.com", StringComparison.OrdinalIgnoreCase)))
                continue;

            var pair = row.Name + "=" + row.Value;
            if (seen.Add(pair)) pairs.Add(pair);
        }

        return string.Join("; ", pairs);
    }

    // ─────────────────────────────────────────────────────────────
    //  杂项
    // ─────────────────────────────────────────────────────────────

    private static bool IsRedirect(HttpStatusCode code)
        => code == HttpStatusCode.MovedPermanently || code == HttpStatusCode.Redirect
           || code == HttpStatusCode.RedirectMethod || code == HttpStatusCode.TemporaryRedirect
           || (int)code == 308;

    private static HttpClient CreateClient(bool allowRedirect)
    {
        var handler = new CompatHttpClientHandler
        {
            UseProxy = false,
            AllowAutoRedirect = allowRedirect,
            ConnectTimeout = TimeSpan.FromSeconds(20),
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
    }

    private const string ResumeMetaHeader = "svd-resume-v1";

    private static bool IsMetaForUrl(string metaPath, string url)
    {
        try
        {
            if (!File.Exists(metaPath)) return false;
            var lines = File.ReadAllLines(metaPath);
            return lines.Length >= 2 &&
                   string.Equals(lines[0], ResumeMetaHeader, StringComparison.Ordinal) &&
                   string.Equals(lines[1], url, StringComparison.Ordinal);
        }
        catch { return false; }
    }

    private static void WriteResumeMeta(string metaPath, string url)
    {
        try
        {
            var dir = Path.GetDirectoryName(metaPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllLines(metaPath, new[] { ResumeMetaHeader, url });
        }
        catch { /* 元数据写失败只影响下次续传 */ }
    }

    private static string JStr(JToken parent, string name)
    {
        var t = parent?[name];
        if (t == null || t.Type == JTokenType.Null) return "";
        if (t.Type == JTokenType.String) return t.Value<string>() ?? "";
        return t.ToString();
    }

    private static long JLong(JToken parent, string name)
    {
        var t = parent?[name];
        if (t == null || t.Type == JTokenType.Null) return 0;
        if (t.Type == JTokenType.Integer) return t.Value<long>();
        if (t.Type == JTokenType.Float) return (long)t.Value<double>();
        long v;
        if (long.TryParse(t.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return v;
        double d;
        if (double.TryParse(t.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return (long)d;
        return 0;
    }

    private static string FirstNonEmpty(params string[] values)
    {
        foreach (var v in values)
            if (!string.IsNullOrWhiteSpace(v)) return v;
        return "";
    }

    private static string FormatSize(double bytes)
    {
        string[] units = { "B", "KB", "MB", "GB" };
        var value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return value.ToString(value >= 100 ? "0" : "0.0") + units[unit];
    }

    private static string Shorten(string text)
    {
        text = text ?? "";
        return text.Length > 160 ? text.Substring(0, 160) + "..." : text;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* ignore */ }
    }
}
