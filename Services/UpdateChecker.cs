using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using VideoDownloader.Platform;

namespace VideoDownloader.Services
{
    /// <summary>更新包下载进度。</summary>
    public struct UpdateProgress
    {
        public double Percent;
        public long Bytes;
        public long Total;
    }

    /// <summary>
    /// 轻量自动更新检查（对齐 Douzy auto-update 的"启动检查 + 提示 + 打开发布页"流程）。
    ///
    /// 设计取舍：项目没有自建升级服务，因此走 GitHub Releases API。
    /// 仓库地址内置为默认值（DefaultRepository），用户可在设置页改成自己的仓库。
    /// 只做"检查 + 提示"，不自动下载/覆盖文件，避免误升级带来的风险。
    ///
    /// 三种状态：
    ///   · 未配置过     → Enabled 默认 true，直接用内置仓库检查；
    ///   · 用户手动关闭 → Enabled=false，不再发起任何网络请求（尊重用户意愿）；
    ///   · 手动填了仓库 → 覆盖内置默认值。
    /// </summary>
    public static class UpdateChecker
    {
        /// <summary>当前应用版本。唯一来源为 AppVersion.Version（发布时同步 csproj 与 CHANGELOG.md）。</summary>
        public const string Version = AppVersion.Version;

        /// <summary>
        /// 内置的 GitHub 仓库（owner/repo）。新版本发布后在此更新 Release 即可被所有用户检出。
        /// </summary>
        public const string DefaultRepository = "amygoTV/ShortVideoDownloader";

        /// <summary>启用更新检查（写入 ini）。默认开启 —— 仓库已内置，用户无需任何配置。</summary>
        public static bool Enabled
        {
            get => AppSettings.File.GetBool("Update", "Enabled", true);
            set => AppSettings.File.Set("Update", "Enabled", value.ToString());
        }

        /// <summary>
        /// GitHub 仓库，形如 owner/repo。
        /// 未在设置里填写时回退到内置的 DefaultRepository。
        /// </summary>
        public static string Repository
        {
            get
            {
                var custom = (AppSettings.File.Get("Update", "Repository", "") ?? "").Trim();
                return custom.Length > 0 ? custom : DefaultRepository;
            }
            set => AppSettings.File.Set("Update", "Repository", value ?? "");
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

            /// <summary>发行说明（Markdown 原文）。</summary>
            public string ReleaseNotes;

            /// <summary>可直接下载的 zip 附件地址（若有）。</summary>
            public string AssetUrl;

            /// <summary>附件文件名。</summary>
            public string AssetName;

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
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) })
                {
                    http.DefaultRequestHeaders.Add("User-Agent", "VideoDownloader-UpdateCheck");
                    // 不加 Accept 头会被 GitHub API 返回 403（触发限流策略），必须显式声明
                    http.DefaultRequestHeaders.Add("Accept", "application/vnd.github+json");
                    // 绕过 CDN / 客户端缓存：否则发了新 Release 后，程序仍会读到旧版本号，
                    // 导致用户完全收不到更新提示（实测 GitHub API 存在约 1 分钟的缓存窗口）。
                    http.DefaultRequestHeaders.CacheControl =
                        new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
                    http.DefaultRequestHeaders.Pragma.ParseAdd("no-cache");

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

                        var result = new Result
                        {
                            Available = IsNewer(tag, Version),
                            LatestVersion = tag,
                            ReleaseUrl = obj["html_url"]?.ToString() ??
                                         "https://github.com/" + repo + "/releases/latest",
                            ReleaseNotes = obj["body"]?.ToString() ?? ""
                        };

                        // 找出当前平台的 zip 附件，方便用户直接下载。
                        // 必须按平台精确匹配：附件名形如 ShortVideoDownloader-v1.3.4-win-x64.zip，
                        // 若只判 "x64"，macOS 的 ...-macos-x64.zip 会被 Windows 版误匹配，
                        // 导致用户下载到装不上的包。
                        var assets = obj["assets"] as JArray;
                        if (assets != null)
                        {
                            var platformTag = PlatformInfo.IsWindows ? "win" : "macos";
                            foreach (var a in assets)
                            {
                                var name = a["name"]?.ToString() ?? "";
                                var dl = a["browser_download_url"]?.ToString() ?? "";
                                if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                                    name.IndexOf("-" + platformTag + "-", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    result.AssetUrl = dl;
                                    result.AssetName = name;
                                    break;
                                }
                            }
                        }
                        return result;
                    }
                }
            }
            catch (Exception ex)
            {
                return new Result { Error = ex.Message };
            }
        }

        /// <summary>
        /// 下载发行版 zip 到指定目录，返回文件路径；失败抛异常。
        /// 供「下载更新」使用——不自动覆盖正在运行的 exe，避免自锁。
        /// </summary>
        public static async Task<string> DownloadAssetAsync(Result result, string targetDir,
            IProgress<UpdateProgress> progress = null, CancellationToken ct = default)
        {
            if (result == null || string.IsNullOrWhiteSpace(result.AssetUrl))
                throw new InvalidOperationException("该发行版没有可下载的附件");
            Directory.CreateDirectory(targetDir);
            var name = string.IsNullOrWhiteSpace(result.AssetName) ? "update.zip" : result.AssetName;
            var path = Path.Combine(targetDir, name);

            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
            {
                http.DefaultRequestHeaders.Add("User-Agent", "VideoDownloader-UpdateCheck");
                using (var response = await http.GetAsync(result.AssetUrl, HttpCompletionOption.ResponseHeadersRead, ct)
                           .ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                        throw new IOException("下载失败：HTTP " + (int)response.StatusCode);
                    var total = response.Content.Headers.ContentLength ?? 0;
                    var read = 0L;
                    using (var src = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var dst = File.Create(path))
                    {
                        var buffer = new byte[81920];
                        int n;
                        while ((n = await src.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false)) > 0)
                        {
                            await dst.WriteAsync(buffer, 0, n, ct).ConfigureAwait(false);
                            read += n;
                            progress?.Report(new UpdateProgress
                            {
                                Percent = total > 0 ? read * 100.0 / total : 0,
                                Bytes = read,
                                Total = total
                            });
                        }
                    }
                }
            }
            return path;
        }

        /// <summary>比较语义化版本（只比较数字段，忽略 v 前缀与预发布后缀）。</summary>
        public static bool IsNewer(string latest, string current)
        {
            // 容错：线上 tag 通常带 "v" 前缀（v1.2.2），这里统一剥离，
            // 否则 IsNewer("v2.0","1.2.1") 会因为首段解析成 0 而误判为「无更新」。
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
            var core = version.Trim().TrimStart('v', 'V')
                           .Split('-')[0].Split('+')[0];
            var parts = core.Split('.');
            var result = new int[parts.Length];
            for (var i = 0; i < parts.Length; i++)
                int.TryParse(parts[i], out result[i]);
            return result;
        }
    }
}
