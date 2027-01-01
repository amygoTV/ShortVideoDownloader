using System;
using System.Text.RegularExpressions;

namespace VideoDownloader.Models
{
    /// <summary>
    /// 订阅关注支持的平台：抖音 / 小红书 / Bilibili。
    /// 不同平台的博主标识（抖音 sec_uid、小红书 user id、B 站 mid）互不相通，
    /// 订阅数据与界面都必须按平台隔离，不能混在同一张列表里。
    /// </summary>
    public static class FollowingPlatform
    {
        public const string Douyin = "douyin";
        public const string Xiaohongshu = "xiaohongshu";
        public const string Bilibili = "bilibili";

        /// <summary>界面展示顺序：抖音、小红书、B 站。</summary>
        public static readonly string[] All = { Douyin, Xiaohongshu, Bilibili };

        public static string Normalize(string platform)
        {
            switch ((platform ?? "").Trim().ToLowerInvariant())
            {
                case "bilibili":
                case "bili":
                case "b站":
                    return Bilibili;
                case "xiaohongshu":
                case "xhs":
                case "rednote":
                case "小红书":
                    return Xiaohongshu;
                default:
                    return Douyin; // 兼容旧版 following.json（没有 platform 字段）
            }
        }

        public static string DisplayName(string platform)
        {
            switch (Normalize(platform))
            {
                case Bilibili: return "B 站";
                case Xiaohongshu: return "小红书";
                default: return "抖音";
            }
        }

        public static string BuildProfileUrl(string platform, string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return "";
            switch (Normalize(platform))
            {
                case Bilibili: return "https://space.bilibili.com/" + id;
                case Xiaohongshu: return "https://www.xiaohongshu.com/user/profile/" + id;
                default: return "https://www.douyin.com/user/" + id;
            }
        }

        private static readonly Regex DouyinUser = new Regex(
            @"/user/(?!profile/)([A-Za-z0-9_\-]{6,})", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex BilibiliSpace = new Regex(
            @"(?:space\.bilibili\.com/|bilibili\.com/space/)(\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex XhsProfile = new Regex(
            @"xiaohongshu\.com/user/profile/([0-9a-fA-F]{16,32})", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>
        /// 从用户输入的主页链接（或裸 ID）识别平台并抽出稳定标识：
        /// 抖音 sec_uid（MS4wLjABAAAA…）/ B 站 mid（纯数字）/ 小红书 user id（24 位十六进制）。
        /// </summary>
        public static bool TryParseProfileInput(string input, out string platform, out string id, out string profileUrl)
        {
            platform = "";
            id = "";
            profileUrl = "";
            var t = (input ?? "").Trim();
            if (t.Length == 0) return false;

            // 小红书必须先于抖音判断：/user/profile/xxx 里也含有 /user/ 片段
            var m = XhsProfile.Match(t);
            if (m.Success)
            {
                platform = Xiaohongshu;
                id = m.Groups[1].Value;
                profileUrl = BuildProfileUrl(platform, id);
                return true;
            }

            m = BilibiliSpace.Match(t);
            if (m.Success)
            {
                platform = Bilibili;
                id = m.Groups[1].Value;
                profileUrl = BuildProfileUrl(platform, id);
                return true;
            }

            m = DouyinUser.Match(t);
            if (m.Success && !string.Equals(m.Groups[1].Value, "self", StringComparison.OrdinalIgnoreCase))
            {
                platform = Douyin;
                id = m.Groups[1].Value;
                profileUrl = BuildProfileUrl(platform, id);
                return true;
            }

            // 裸标识
            if (t.StartsWith("MS4wLjABAAAA", StringComparison.OrdinalIgnoreCase))
            {
                platform = Douyin;
                id = t;
                profileUrl = BuildProfileUrl(platform, id);
                return true;
            }
            if (Regex.IsMatch(t, @"^[0-9a-fA-F]{24}$"))
            {
                platform = Xiaohongshu;
                id = t;
                profileUrl = BuildProfileUrl(platform, id);
                return true;
            }
            if (Regex.IsMatch(t, @"^\d{1,15}$"))
            {
                platform = Bilibili;
                id = t;
                profileUrl = BuildProfileUrl(platform, id);
                return true;
            }
            return false;
        }
    }
}
