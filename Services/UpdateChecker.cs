using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace VideoDownloader.Services
{
    /// <summary>
    /// 轻量自动更新检查（对齐 Douzy auto-update 的"启动检查 + 提示 + 打开发布页"流程）。
    ///
    /// 设计取舍：项目没有自建升级服务，因此走可配置的 GitHub Releases API。
    /// 默认未配置仓库时直接跳过，不产生任何网络请求（离线优先、零打扰）。
    /// 只做"检查 + 提示"，不自动下载/覆盖文件，避免误升级带来的风险。
    /// </summary>
    public static class UpdateChecker
    {
        /// <summary>当前应用版本。唯一来源为 AppVersion.Version（发布时同步 csproj 与 CHANGELOG.md）。</summary>
        public const string Version = AppVersion.Version;

        /// <summary>启用更新检查（写入 ini）。</summary>
        public static bool Enabled
        {
            get => AppSettings.File.GetBool("Update", "Enabled", false);
            set => AppSettings.File.Set("Update", "Enabled", value.ToString());
        }

        /// <summary>GitHub 仓库，形如 owner/repo。为空则不检查。</summary>
        public static string Repository
        {
            get => AppSettings.File.Get("Update", "Repository", "");
            set => AppSettings.File.Set("Update", "Repository", value);
        }

        /// <summary>上次检查时间（yyyy-MM-dd），用于"每天最多一次"。</summary>
        public static string LastCheck
        {
            get => AppSettings.File.Get("Update", "LastCheck", "");
            set => AppSettings.File.Set("Update", "LastCheck", value);
        }

        public sealed class Result
        {
            public bool Available;
            public string LatestVersion;
            public string ReleaseUrl;
            public string Error;
        }

        /// <summary>
        /// 异步检查。返回 null 表示本次跳过（未启用/已检查过/无仓库）。
        /// </summary>
        public static async Task<Result> CheckAsync(CancellationToken ct = default, bool force = false)
        {
            if (!Enabled) return null;
            if (!force && LastCheck == DateTime.Today.ToString("yyyy-MM-dd")) return null;
            var repo = (Repository ?? "").Trim();
            if (repo.Length == 0 || !repo.Contains("/")) return null;

            LastCheck = DateTime.Today.ToString("yyyy-MM-dd");
            try
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) })
                {
                    http.DefaultRequestHeaders.Add("User-Agent", "VideoDownloader-UpdateCheck");
                    var url = "https://api.github.com/repos/" + repo + "/releases/latest";
                    // net48 的 GetStringAsync 无 CancellationToken 重载，改用 GetAsync + ReadAsStringAsync
                    using (var response = await http.GetAsync(url, ct).ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode)
                            return new Result { Error = "HTTP " + (int)response.StatusCode };
                        var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    var obj = JObject.Parse(json);
                    var tag = (obj["tag_name"]?.ToString() ?? "").TrimStart('v', 'V');
                    if (tag.Length == 0) return new Result { Error = "发布信息缺少版本号" };
                    return new Result
                    {
                        Available = IsNewer(tag, Version),
                        LatestVersion = tag,
                        ReleaseUrl = obj["html_url"]?.ToString() ??
                                     "https://github.com/" + repo + "/releases/latest"
                    };
                    }
                }
            }
            catch (Exception ex)
            {
                return new Result { Error = ex.Message };
            }
        }

        /// <summary>比较语义化版本（只比较数字段，忽略预发布后缀）。</summary>
        internal static bool IsNewer(string latest, string current)
        {
            var a = Parse(latest);
            var b = Parse(current);
            for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
            {
                var x = i < a.Length ? a[i] : 0;
                var y = i < b.Length ? b[i] : 0;
                if (x != y) return x > y;
            }
            return false;
        }

        private static int[] Parse(string version)
        {
            if (string.IsNullOrWhiteSpace(version)) return new int[0];
            var core = version.Split('-')[0].Split('+')[0];
            var parts = core.Split('.');
            var result = new int[parts.Length];
            for (var i = 0; i < parts.Length; i++)
                int.TryParse(parts[i], out result[i]);
            return result;
        }
    }
}
