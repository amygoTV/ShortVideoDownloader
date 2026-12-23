using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using VideoDownloader.Models;

namespace VideoDownloader.Services
{
    /// <summary>
    /// 解析抖音"关注列表"接口 /aweme/v1/web/user/following/list/ 的返回（v1.1.0 增强）。
    ///
    /// 线上接口存在多种形态，任何一条不匹配都会导致"同步到 0 位博主"：
    ///   - 顶层 data 包装 / 无 status_code / status_code 为字符串；
    ///   - 列表字段 followings / follow_list / user_list / users / list / data(数组)；
    ///   - 元素可能是用户对象本身，也可能包一层 user / user_info；
    ///   - sec_uid 可能写作 sec_user_id，头像字段可能是 avatar_thumb/medium/larger。
    /// 因此这里全部做兼容，并输出 ParseInfo 诊断信息写入日志。
    /// 另有 ParseDomList 处理"接口完全没抓到、但页面 DOM 里有博主链接"的兜底场景。
    /// </summary>
    public static class DouyinFollowingParser
    {
        public const string FollowingApiPath = "/aweme/v1/web/user/following/list/";

        /// <summary>关注/粉丝相关接口片段，用于 hook 与 WebResourceResponseReceived 匹配。</summary>
        public static readonly string[] ApiFragments =
        {
            "/aweme/v1/web/user/following/list/",
            "/aweme/v1/web/user/following/",
            "/aweme/v1/web/user/follower/list/",
            "/aweme/v1/web/user/follow/",
            "/user/following/list/",
            "/user/follower/list/",
            "/aweme/v2/web/user/following/",
        };

        public static bool IsFollowingApi(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            foreach (var fragment in ApiFragments)
                if (url.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public sealed class ParseInfo
        {
            public int StatusCode = 0;
            public string ListField = "";
            public int RawCount = 0;
            public string ApiMessage = "";
            public override string ToString()
                => $"status={StatusCode} field={ListField} raw={RawCount} msg={ApiMessage}";
        }

        /// <summary>兼容旧调用签名。</summary>
        public static List<FollowingEntry> Parse(string json, out bool hasMore, out int statusCode)
        {
            ParseInfo info;
            return Parse(json, out hasMore, out statusCode, out info);
        }

        public static List<FollowingEntry> Parse(
            string json, out bool hasMore, out int statusCode, out ParseInfo info)
        {
            var result = new List<FollowingEntry>();
            hasMore = false;
            statusCode = 0;
            info = new ParseInfo();
            if (string.IsNullOrWhiteSpace(json)) return result;

            JToken parsed;
            try { parsed = JToken.Parse(json); }
            catch { info.ApiMessage = "非 JSON 响应"; return result; }

            var root = parsed as JObject;
            if (root == null)
            {
                // 有些版本直接返回数组
                var arr = parsed as JArray;
                if (arr == null) { info.ApiMessage = "响应既非对象也非数组"; return result; }
                root = new JObject { ["followings"] = arr };
            }

            var data = Get(root, "data") as JObject;
            var source = data ?? root;

            statusCode = ReadInt(root, "status_code", ReadInt(source, "status_code", 0));
            info.StatusCode = statusCode;
            info.ApiMessage = Str(root, "status_msg") ?? Str(source, "status_msg") ?? "";
            hasMore = ReadBool(root, "has_more") || ReadBool(source, "has_more") ||
                      ReadInt(root, "has_more", ReadInt(source, "has_more", 0)) != 0;

            string fieldName;
            var list = FindList(root, out fieldName) ?? FindList(source, out fieldName);
            if (list != null) info.ListField = fieldName;
            if (list == null)
            {
                // 兜底：扫描任意含 sec_uid 的数组，防止新字段名再次导致 0 条
                list = ScanForUserArray(root);
                if (list != null) info.ListField = "auto";
            }
            if (list == null)
            {
                if (statusCode != 0)
                    info.ApiMessage = string.IsNullOrEmpty(info.ApiMessage)
                        ? $"接口返回 status_code={statusCode}（通常需要登录）" : info.ApiMessage;
                else info.ApiMessage = "未找到用户列表字段";
                return result;
            }
            info.RawCount = list.Count;
            if (string.IsNullOrEmpty(info.ListField)) info.ListField = "list";

            // 只有明确返回错误码且完全没有用户数据时才丢弃
            if (statusCode != 0 && list.Count == 0) return result;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var node in list.OfType<JObject>())
            {
                var user = Get(node, "user") as JObject
                           ?? Get(node, "user_info") as JObject
                           ?? Get(node, "userInfo") as JObject
                           ?? node;

                var secUid = FirstNonEmpty(
                    Str(node, "sec_uid"), Str(user, "sec_uid"),
                    Str(node, "sec_user_id"), Str(user, "sec_user_id"),
                    Str(node, "secUid"), Str(user, "secUid"));
                if (string.IsNullOrWhiteSpace(secUid))
                {
                    // 少数接口只给 id/uid：仍能作为订阅标识（追更时按 /user/{id} 打开）
                    secUid = FirstNonEmpty(Str(node, "id"), Str(user, "id"), Str(node, "uid"), Str(user, "uid"));
                }
                if (string.IsNullOrWhiteSpace(secUid) || !seen.Add(secUid)) continue;

                result.Add(new FollowingEntry
                {
                    SecUid = secUid,
                    UniqueId = FirstNonEmpty(Str(node, "unique_id"), Str(user, "unique_id"),
                                             Str(node, "short_id"), Str(user, "short_id")) ?? "",
                    Nickname = FirstNonEmpty(Str(node, "nickname"), Str(user, "nickname"),
                                             Str(node, "name"), Str(user, "name")) ?? "",
                    Avatar = ReadAvatar(node) ?? ReadAvatar(user) ?? ""
                });
            }
            return result;
        }

        /// <summary>解析注入脚本从页面 DOM 抓到的博主链接数组。</summary>
        public static List<FollowingEntry> ParseDomList(string json)
        {
            var result = new List<FollowingEntry>();
            if (string.IsNullOrWhiteSpace(json)) return result;
            JArray arr;
            try { arr = JArray.Parse(json); }
            catch { return result; }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in arr.OfType<JObject>())
            {
                var sec = FirstNonEmpty(Str(t, "sec"), Str(t, "sec_uid"));
                if (string.IsNullOrWhiteSpace(sec) || !seen.Add(sec)) continue;
                result.Add(new FollowingEntry
                {
                    SecUid = sec,
                    Nickname = Str(t, "name") ?? "",
                    UniqueId = "",
                    Avatar = Str(t, "avatar") ?? ""
                });
            }
            return result;
        }

        // ── 内部工具 ──
        private static readonly string[] ListFields =
        {
            "followings", "follow_list", "user_list", "users", "list", "data", "items", "followings_list"
        };

        private static JArray FindList(JObject obj, out string fieldName)
        {
            fieldName = "";
            if (obj == null) return null;
            foreach (var field in ListFields)
            {
                var arr = Get(obj, field) as JArray;
                if (arr != null && arr.Count > 0)
                {
                    fieldName = field;
                    return arr;
                }
            }
            return null;
        }

        private static JArray ScanForUserArray(JObject root)
        {
            if (root == null) return null;
            foreach (var prop in root.Properties())
            {
                var arr = prop.Value as JArray;
                if (arr != null && arr.Count > 0 &&
                    arr.OfType<JObject>().Any(o =>
                        Get(o, "sec_uid") != null || Get(o, "sec_user_id") != null ||
                        Get(o, "user") != null || Get(o, "nickname") != null))
                    return arr;
                var child = prop.Value as JObject;
                if (child != null)
                {
                    var found = ScanForUserArray(child);
                    if (found != null) return found;
                }
            }
            return null;
        }

        private static string ReadAvatar(JObject node)
        {
            if (node == null) return null;
            foreach (var key in new[] { "avatar_thumb", "avatar_medium", "avatar_larger",
                                        "avatar_168x168", "avatar_300x300", "avatar", "avatar_url" })
            {
                var token = Get(node, key);
                if (token == null) continue;
                if (token.Type == JTokenType.String && !string.IsNullOrWhiteSpace(token.Value<string>()))
                    return token.Value<string>();
                var urls = token is JObject ? Get((JObject)token, "url_list") as JArray : token as JArray;
                if (urls != null)
                    foreach (var u in urls)
                        if (u.Type == JTokenType.String && !string.IsNullOrWhiteSpace(u.Value<string>()))
                            return u.Value<string>();
            }
            return null;
        }

        private static JToken Get(JObject obj, string name)
        {
            if (obj == null) return null;
            JToken v;
            return obj.TryGetValue(name, StringComparison.Ordinal, out v) ? v : null;
        }

        private static int ReadInt(JObject obj, string name, int fallback)
        {
            var t = Get(obj, name);
            if (t == null) return fallback;
            if (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) return t.Value<int>();
            if (t.Type == JTokenType.String)
            {
                int v;
                if (int.TryParse(t.Value<string>(), out v)) return v;
            }
            return fallback;
        }

        private static bool ReadBool(JObject obj, string name)
        {
            var t = Get(obj, name);
            return t != null && t.Type == JTokenType.Boolean && t.Value<bool>();
        }

        private static string Str(JObject obj, string name)
        {
            var t = Get(obj, name);
            if (t == null || t.Type == JTokenType.Null) return null;
            if (t.Type == JTokenType.String) return t.Value<string>();
            if (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) return t.ToString();
            return null;
        }

        private static string FirstNonEmpty(params string[] values)
        {
            foreach (var v in values)
                if (!string.IsNullOrWhiteSpace(v)) return v;
            return null;
        }
    }
}
