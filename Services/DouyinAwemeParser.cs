using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using VideoDownloader.Models;

namespace VideoDownloader.Services;

public sealed class DouyinParseStats
{
    public int ImagePosts { get; set; }
    public int FilteredOut { get; set; }
    public int StatusCode { get; set; }
    public bool HasMore { get; set; } = true;
}

/// <summary>
/// 解析抖音页面接口返回的 JSON（作品列表 / 单条详情）。
/// 只做字段映射，不涉及签名或请求构造。
/// </summary>
public static class DouyinAwemeParser
{
    public const string PostApiPath = "/aweme/v1/web/aweme/post";
    public const string DetailApiPath = "/aweme/v1/web/aweme/detail";

    /// <summary>从抖音链接里取作品 ID；短链（v.douyin.com）取不到，交给浏览器解析。</summary>
    public static string ExtractVideoId(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return "";

        var m = Regex.Match(url, @"/video/(\d{8,})", RegexOptions.IgnoreCase);
        if (m.Success)
            return m.Groups[1].Value;

        m = Regex.Match(url, @"(?:modal_id|aweme_id|item_id)=(\d{8,})", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : "";
    }

    public static void Parse(
        string json,
        ISet<string> seenIds,
        List<PlaylistEntry> items,
        string keyword,
        DateTime? from,
        DateTime? to,
        int maxItems,
        DouyinParseStats stats)
    {
        if (string.IsNullOrWhiteSpace(json))
            return;

        JObject root;
        try { root = JObject.Parse(json); }
        catch { return; }

        var status = GetToken(root, "status_code");
        if (IsNumber(status))
        {
            stats.StatusCode = status.Value<int>();
            if (stats.StatusCode != 0)
                return;
        }

        var hasMore = GetToken(root, "has_more");
        if (IsNumber(hasMore))
            stats.HasMore = hasMore.Value<int>() != 0;

        var list = GetToken(root, "aweme_list") as JArray;
        if (list == null)
            return;

        foreach (var aweme in list.OfType<JObject>())
        {
            var id = GetString(aweme, "aweme_id");
            if (string.IsNullOrWhiteSpace(id) || !seenIds.Add(id))
                continue;

            // 图文作品没有视频源，yt-dlp 下不了
            var images = GetToken(aweme, "images") as JArray;
            if (images != null && images.Count > 0)
            {
                stats.ImagePosts++;
                continue;
            }

            var title = GetString(aweme, "desc");
            var authorNode = GetToken(aweme, "author") as JObject;
            var author = authorNode != null ? GetString(authorNode, "nickname") : "";
            var authorSecUid = authorNode != null ? GetString(authorNode, "sec_uid") : "";
            var authorAvatar = authorNode != null ? ReadAuthorAvatar(authorNode) : "";

            var published = ReadPublished(aweme);
            var duration = ReadDuration(aweme);
            var video = GetToken(aweme, "video") as JObject;
            var variants = video != null ? ExtractVariants(video) : new List<VideoVariant>();

            if (!PassesFilter(published, title, keyword, from, to))
            {
                stats.FilteredOut++;
                continue;
            }

            items.Add(new PlaylistEntry
            {
                Id = id,
                Url = "https://www.douyin.com/video/" + id,
                Title = title,
                Author = author,
                AuthorSecUid = authorSecUid,
                AuthorAvatar = authorAvatar,
                Platform = "douyin",
                Published = published,
                DurationSeconds = duration,
                Variants = variants
            });

            if (maxItems > 0 && items.Count >= maxItems)
                return;
        }
    }

    /// <summary>解析单条作品详情（/aweme/v1/web/aweme/detail 的返回）。</summary>
    public static DouyinVideo ParseDetail(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        JObject root;
        try { root = JObject.Parse(json); }
        catch { return null; }

        var status = GetToken(root, "status_code");
        if (IsNumber(status) && status.Value<int>() != 0)
            return null;

        var aweme = GetToken(root, "aweme_detail") as JObject;
        if (aweme == null)
            return null;

        var id = GetString(aweme, "aweme_id");
        if (string.IsNullOrWhiteSpace(id))
            return null;

        var authorNode = GetToken(aweme, "author") as JObject;
        var author = authorNode != null ? GetString(authorNode, "nickname") : "";
        var authorSecUid = authorNode != null ? GetString(authorNode, "sec_uid") : "";
        var authorAvatar = authorNode != null ? ReadAuthorAvatar(authorNode) : "";

        var video = GetToken(aweme, "video") as JObject;
        var variants = video != null ? ExtractVariants(video) : new List<VideoVariant>();

        return new DouyinVideo
        {
            Id = id,
            Title = GetString(aweme, "desc"),
            Author = author,
            AuthorSecUid = authorSecUid,
            AuthorAvatar = authorAvatar,
            Published = ReadPublished(aweme),
            DurationSeconds = ReadDuration(aweme),
            Variants = variants
        };
    }

    /// <summary>提取所有可用的视频流。play_addr 是无水印源，download_addr 才带水印。</summary>
    private static List<VideoVariant> ExtractVariants(JObject video)
    {
        var result = new List<VideoVariant>();
        var seenUrls = new HashSet<string>(StringComparer.Ordinal);

        var bitRates = GetToken(video, "bit_rate") as JArray;
        if (bitRates != null)
        {
            foreach (var item in bitRates.OfType<JObject>())
            {
                var url = FirstUrl(item, "play_addr");
                if (string.IsNullOrWhiteSpace(url) || !seenUrls.Add(url))
                    continue;

                var gear = GetString(item, "gear_name");
                var brToken = GetToken(item, "bit_rate");
                var bitrate = IsNumber(brToken) ? brToken.Value<long>() : 0;

                var (width, height) = ReadSize(item, "play_addr");

                result.Add(new VideoVariant
                {
                    Gear = gear,
                    Url = url,
                    Bitrate = bitrate,
                    Width = width,
                    Height = height,
                    IsH265 = ReadFlag(item, "is_h265") || ReadFlag(item, "is_bytevc1"),
                    IsHdr = ReadFlag(item, "HDR_type")
                });
            }
        }

        var mainUrl = FirstUrl(video, "play_addr");
        if (!string.IsNullOrWhiteSpace(mainUrl) && seenUrls.Add(mainUrl))
        {
            var (width, height) = ReadSize(video, "play_addr");

            result.Add(new VideoVariant
            {
                Gear = "default",
                Url = mainUrl,
                Bitrate = 0,
                Width = width,
                Height = height
            });
        }

        return result;
    }

    /// <summary>读取 play_addr 里的宽高；没有就退回 video 自身的 width / height。</summary>
    private static (int Width, int Height) ReadSize(JObject parent, string name)
    {
        var node = GetToken(parent, name) as JObject;
        if (node != null)
        {
            var wToken = GetToken(node, "width");
            var hToken = GetToken(node, "height");
            var w = IsNumber(wToken) ? wToken.Value<int>() : 0;
            var h = IsNumber(hToken) ? hToken.Value<int>() : 0;

            if (w > 0 && h > 0)
                return (w, h);
        }

        var vwToken = GetToken(parent, "width");
        var vhToken = GetToken(parent, "height");
        var vw = IsNumber(vwToken) ? vwToken.Value<int>() : 0;
        var vh = IsNumber(vhToken) ? vhToken.Value<int>() : 0;

        return (vw, vh);
    }

    private static bool ReadFlag(JObject element, string name)
    {
        var value = GetToken(element, name);
        if (value == null)
            return false;

        if (value.Type == JTokenType.Integer)
            return value.Value<long>() != 0;
        if (value.Type == JTokenType.Boolean)
            return value.Value<bool>();
        if (value.Type == JTokenType.String)
        {
            var s = value.Value<string>();
            return s == "1" || string.Equals(s, "true", StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    private static string FirstUrl(JObject parent, string name)
    {
        var node = GetToken(parent, name) as JObject;
        if (node == null)
            return "";

        var urls = GetToken(node, "url_list") as JArray;
        if (urls == null)
            return "";

        foreach (var url in urls)
        {
            if (url.Type == JTokenType.String)
            {
                var value = url.Value<string>();
                if (!string.IsNullOrWhiteSpace(value))
                    return value;
            }
        }

        return "";
    }

    private static DateTime? ReadPublished(JObject aweme)
    {
        var createTime = GetToken(aweme, "create_time");
        if (!IsNumber(createTime))
            return null;

        var seconds = createTime.Value<long>();
        return seconds > 0
            ? DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime
            : null;
    }

    private static double ReadDuration(JObject aweme)
    {
        var video = GetToken(aweme, "video") as JObject;
        if (video == null)
            return 0;

        var duration = GetToken(video, "duration");
        return IsNumber(duration) ? duration.Value<double>() / 1000.0 : 0;
    }

    private static bool PassesFilter(
        DateTime? published, string title, string keyword, DateTime? from, DateTime? to)
    {
        if (from.HasValue && published.HasValue && published.Value.Date < from.Value.Date)
            return false;

        if (to.HasValue && published.HasValue && published.Value.Date > to.Value.Date)
            return false;

        if (!string.IsNullOrWhiteSpace(keyword) &&
            title.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0)
            return false;

        return true;
    }

    private static JToken GetToken(JObject obj, string name)
    {
        if (obj == null)
            return null;
        return obj.TryGetValue(name, StringComparison.Ordinal, out var value) ? value : null;
    }

    private static bool IsNumber(JToken token)
        => token != null && token.Type == JTokenType.Integer || token != null && token.Type == JTokenType.Float;

    private static string GetString(JObject element, string name)
    {
        var value = GetToken(element, name);
        return value != null && value.Type == JTokenType.String ? value.Value<string>() ?? "" : "";
    }

    /// <summary>从 author 节点取头像 URL（兼容 avatar_thumb / medium / larger 的 url_list）。</summary>
    private static string ReadAuthorAvatar(JObject author)
    {
        foreach (var key in new[] { "avatar_larger", "avatar_medium", "avatar_thumb", "avatar" })
        {
            var token = GetToken(author, key);
            if (token == null) continue;
            if (token.Type == Newtonsoft.Json.Linq.JTokenType.String)
            {
                var s = token.Value<string>();
                if (!string.IsNullOrWhiteSpace(s)) return s;
            }
            var list = token is Newtonsoft.Json.Linq.JObject obj
                ? GetToken(obj, "url_list") as Newtonsoft.Json.Linq.JArray
                : token as Newtonsoft.Json.Linq.JArray;
            if (list != null)
                foreach (var u in list)
                    if (u.Type == Newtonsoft.Json.Linq.JTokenType.String &&
                        !string.IsNullOrWhiteSpace(u.Value<string>()))
                        return u.Value<string>();
        }
        return "";
    }
}
