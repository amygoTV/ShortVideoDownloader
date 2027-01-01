using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using VideoDownloader.Compat;
using VideoDownloader.Models;
using VideoDownloader.Platform;

namespace VideoDownloader.Services;

public readonly struct DownloadProgress
{
    public double Percent { get; }
    public string Speed { get; }
    public string Eta { get; }

    public DownloadProgress(double percent, string speed, string eta)
    {
        Percent = percent;
        Speed = speed ?? "";
        Eta = eta ?? "";
    }
}

/// <summary>浏览器 Cookie 导出结果。</summary>
public sealed class CookieExportResult
{
    /// <summary>是否成功导出（文件已生成且含有效数据行）。</summary>
    public bool Success { get; set; }

    /// <summary>导出的 cookies.txt 路径（失败时为空）。</summary>
    public string Path { get; set; }

    /// <summary>保留下来的 Cookie 条数。</summary>
    public int Count { get; set; }

    /// <summary>失败原因（成功时为空）。</summary>
    public string Message { get; set; }

    public override string ToString()
        => Success ? ("成功：" + Count + " 条 · " + Path) : ("失败：" + Message);
}

public sealed class YtDlpService
{
    private static readonly string[] ProxyVariables =
    {
        "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY",
        "http_proxy", "https_proxy", "all_proxy"
    };

    private readonly ToolBootstrapper _tools = new();

    public ToolBootstrapper Tools => _tools;

    public Task EnsureToolsAsync(IProgress<string> log, CancellationToken ct)
        => _tools.EnsureAsync(log, ct);

    /// <summary>解析单个视频的完整元数据。</summary>
    public async Task<VideoInfo> GetInfoAsync(string url, string cookieSource, CancellationToken ct)
    {
        var args = new List<string>
        {
            "--dump-single-json",
            "--no-playlist",
            "--no-warnings",
            "--socket-timeout", "30"
        };
        AddCookieArgs(args, cookieSource);
        args.Add(url);

        var json = await RunCaptureAsync(args, ct);
        JObject root;
        try { root = JObject.Parse(json); }
        catch { root = new JObject(); }

        var heights = new List<int>();
        var formats = root["formats"] as JArray;
        if (formats != null)
        {
            foreach (var f in formats.OfType<JObject>())
            {
                var hToken = f["height"];
                if (hToken == null || hToken.Type != JTokenType.Integer)
                    continue;
                var vToken = f["vcodec"];
                if (vToken != null && vToken.Type == JTokenType.String && vToken.Value<string>() == "none")
                    continue;
                heights.Add(hToken.Value<int>());
            }
        }

        var webpage = GetString(root, "webpage_url");
        var durationToken = root["duration"];

        return new VideoInfo
        {
            Id = GetString(root, "id"),
            Title = GetString(root, "title"),
            Description = GetString(root, "description"),
            Uploader = FirstNonEmpty(
                GetString(root, "uploader"),
                GetString(root, "channel"),
                GetString(root, "creator")),
            Thumbnail = GetString(root, "thumbnail"),
            WebpageUrl = string.IsNullOrWhiteSpace(webpage) ? url : webpage,
            Extractor = GetString(root, "extractor_key"),
            PublishedAt = ParseDate(root),
            DurationSeconds = durationToken != null && durationToken.Type == JTokenType.Float
                ? durationToken.Value<double>() : 0,
            Heights = heights
        };
    }

    /// <summary>枚举主页/合集下的所有条目（不下载）。</summary>
    public async Task<List<PlaylistEntry>> EnumerateAsync(
        string url, string cookieSource, int maxItems, IProgress<string> log, CancellationToken ct)
    {
        var args = new List<string>
        {
            "--flat-playlist",
            "--dump-single-json",
            "--no-warnings",
            "--socket-timeout", "30"
        };
        AddCookieArgs(args, cookieSource);
        args.Add(url);

        log.Report("正在读取列表（这一步不下载视频）...");
        var json = await RunCaptureAsync(args, ct);

        JObject root;
        try { root = JObject.Parse(json); }
        catch { root = new JObject(); }

        var result = new List<PlaylistEntry>();
        var entries = root["entries"] as JArray;

        if (entries != null)
        {
            foreach (var entry in entries.OfType<JObject>())
            {
                var item = ParseEntry(entry, url);
                if (!string.IsNullOrWhiteSpace(item.Url))
                    result.Add(item);

                if (maxItems > 0 && result.Count >= maxItems)
                    break;
            }
        }
        else
        {
            result.Add(ParseEntry(root, url));
        }

        log.Report($"列表读取完成，共 {result.Count} 条");
        return result;
    }

    /// <summary>下载单个视频。relativeTemplate 为相对保存目录的输出模板。</summary>
    public async Task DownloadAsync(
        string url,
        string outputDir,
        string quality,
        string cookieSource,
        IProgress<DownloadProgress> progress,
        IProgress<string> log,
        CancellationToken ct,
        string relativeTemplate = null)
    {
        Directory.CreateDirectory(outputDir);

        var args = new List<string>
        {
            "--no-playlist",
            "--newline",
            "--concurrent-fragments", "4",
            "--ffmpeg-location", _tools.ToolsDir,
            "-P", outputDir,
            "-o", string.IsNullOrWhiteSpace(relativeTemplate)
                ? "%(uploader,channel|未知作者)s/%(upload_date>%Y%m%d)s_%(title)s_%(id)s.%(ext)s"
                : relativeTemplate,
            "--windows-filenames",
            "--trim-filenames", "120",
            "--progress-template", "DL|%(progress._percent_str)s|%(progress._speed_str)s|%(progress._eta_str)s"
        };

        switch (quality)
        {
            case "audio":
                args.AddRange(new[] { "-f", "ba/b", "-x", "--audio-format", "mp3" });
                break;
            case "1080":
                args.AddRange(new[] { "-f", "bv*[height<=1080]+ba/b[height<=1080]", "--merge-output-format", "mp4" });
                break;
            case "720":
                args.AddRange(new[] { "-f", "bv*[height<=720]+ba/b[height<=720]", "--merge-output-format", "mp4" });
                break;
            default:
                args.AddRange(new[] { "-f", "bv*+ba/b", "--merge-output-format", "mp4" });
                break;
        }

        AddCookieArgs(args, cookieSource);
        args.Add(url);

        var exitCode = await RunStreamingAsync(args, line =>
        {
            if (line.StartsWith("DL|", StringComparison.Ordinal))
            {
                var parts = line.Split('|');
                if (parts.Length >= 4 && double.TryParse(parts[1].Trim().TrimEnd('%'),
                        NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
                {
                    progress.Report(new DownloadProgress(pct, parts[2].Trim(), parts[3].Trim()));
                    return;
                }
            }

            if (!string.IsNullOrWhiteSpace(line))
                log.Report(line.TrimEnd());
        }, ct);

        if (exitCode != 0)
            throw new InvalidOperationException("yt-dlp 退出码 " + exitCode + "，请查看日志。");
    }

    public static string DetectPlatform(string url)
    {
        try
        {
            var host = new Uri(url).Host.ToLowerInvariant();
            // 仿 Douzy 的多平台识别（规范化平台名，用于归一与日志）
            if (host.Contains("bilibili") || host.Contains("b23.tv")) return "bilibili";
            if (host.Contains("douyin") || host.Contains("iesdouyin")) return "douyin";
            if (host.Contains("tiktok")) return "tiktok";
            if (host.Contains("youtube") || host.Contains("youtu.be")) return "youtube";
            if (host.Contains("twitter.com") || host == "x.com" || host.EndsWith(".x.com")) return "x";
            if (host.Contains("weibo")) return "weibo";
            if (host.Contains("xiaohongshu") || host.Contains("xhslink") || host.EndsWith("rednote.com")) return "xiaohongshu";
            if (host.Contains("kuaishou")) return "kuaishou";
            if (host.Contains("zhihu")) return "zhihu";
            if (host.Contains("t.me") || host.Contains("telegram")) return "telegram";
            return host;
        }
        catch
        {
            return "unknown";
        }
    }

    /// <summary>不带扩展名的相对输出前缀（图文笔记用：整条笔记落在一个目录里）。</summary>
    public static string BuildRelativeFolder(
        string author, string title, string videoId, DateTime? published)
    {
        var a = SanitizeFileName(string.IsNullOrWhiteSpace(author) ? "未知作者" : author, 40);
        var t = SanitizeFileName(string.IsNullOrWhiteSpace(title) ? videoId : title, 60);
        var id = SanitizeFileName(videoId, 40);
        var date = published?.ToString("yyyyMMdd") ?? "00000000";
        var sep = PlatformInfo.IsWindows ? "\\" : "/";
        return $"{a}{sep}{date}_{t}_{id}";
    }

    public static string BuildRelativePath(
        string author, string title, string videoId, DateTime? published)
    {
        return BuildRelativeFolder(author, title, videoId, published) + ".%(ext)s";
    }

    /// <summary>清理 Windows 文件名中的非法字符，并处理 yt-dlp 模板符号 %。</summary>
    public static string SanitizeFileName(string name, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "未命名";

        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            if (ch == '%')
                sb.Append('％');
            else if (Array.IndexOf(invalid, ch) >= 0)
                sb.Append('_');
            else
                sb.Append(ch);
        }

        var value = Regex.Replace(sb.ToString(), @"\s+", " ").Trim().TrimEnd('.');
        if (value.Length > maxLength)
            value = value.Substring(0, maxLength).Trim();

        return string.IsNullOrWhiteSpace(value) ? "未命名" : value;
    }

    private static PlaylistEntry ParseEntry(JObject entry, string pageUrl)
    {
        var id = GetString(entry, "id");
        var title = GetString(entry, "title");
        var author = FirstNonEmpty(
            GetString(entry, "uploader"),
            GetString(entry, "channel"),
            GetString(entry, "creator"));

        var url = GetString(entry, "url");
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            url = GetString(entry, "webpage_url");

        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            url = BuildUrlFromId(pageUrl, id);

        var platform = DetectPlatform(string.IsNullOrWhiteSpace(url) ? pageUrl : url);
        var durationToken = entry["duration"];
        var duration = durationToken != null && durationToken.Type == JTokenType.Float
            ? durationToken.Value<double>() : 0;

        return new PlaylistEntry
        {
            Id = id,
            Title = title,
            Author = author,
            Url = url,
            Platform = platform,
            Published = ParseDate(entry),
            DurationSeconds = duration
        };
    }

    private static string BuildUrlFromId(string pageUrl, string id)
    {
        var platform = DetectPlatform(pageUrl);
        if (platform == "bilibili" && !string.IsNullOrWhiteSpace(id))
            return $"https://www.bilibili.com/video/{id}";
        return "";
    }

    private static DateTime? ParseDate(JObject element)
    {
        foreach (var name in new[] { "timestamp", "release_timestamp" })
        {
            var ts = element[name];
            if (ts != null && ts.Type == JTokenType.Float || ts != null && ts.Type == JTokenType.Integer)
            {
                try
                {
                    return DateTimeOffset.FromUnixTimeSeconds((long)ts.Value<double>()).LocalDateTime;
                }
                catch
                {
                    // 忽略异常时间戳
                }
            }
        }

        var uploadDate = GetString(element, "upload_date");
        if (uploadDate.Length == 8 &&
            DateTime.TryParseExact(uploadDate, "yyyyMMdd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed))
        {
            return parsed;
        }

        return null;
    }

    private static void AddCookieArgs(List<string> args, string cookieSource)
    {
        if (string.IsNullOrWhiteSpace(cookieSource) || cookieSource == "none")
            return;

        if (cookieSource.StartsWith("file:", StringComparison.Ordinal))
        {
            var path = cookieSource.Substring(5);
            if (File.Exists(path))
                args.AddRange(new[] { "--cookies", path });
            return;
        }

        args.AddRange(new[] { "--cookies-from-browser", cookieSource });
    }

    /// <summary>
    /// 从系统浏览器导出 Cookie 为 Netscape cookies.txt。
    ///
    /// macOS 没有 WebView2，这是登录的主路径；Windows 版也可作为 WebView2 失败时的降级路径。
    ///
    /// 关键实现要点（全部来自 yt-dlp 2026.11.23 实测，勿凭猜测改动）：
    ///   1. 必须同时给 --cookies-from-browser 与 --cookies，前者提供来源、后者指定落地文件；
    ///      只有 --cookies-from-browser 时 yt-dlp 不会写任何文件。
    ///   2. 必须附一个 URL，否则 yt-dlp 以 "must provide at least one URL" 退出。
    ///      URL 用平台首页即可，提取器失败（Unsupported URL）不影响 Cookie 落盘。
    ///   3. 浏览器 Cookie 读取失败（DPAPI / 数据库被锁 / 未安装）时 yt-dlp 直接报错，
    ///      此时**不会创建**输出文件 → 只能靠"文件是否存在"判断成败。
    ///   4. 导出的是浏览器**全量** Cookie，必须按平台域名过滤后再落地。
    /// </summary>
    public async Task<CookieExportResult> ExportBrowserCookiesAsync(
        string cookiesDir,
        string platformKey,
        CancellationToken ct,
        string browser = null)
    {
        var result = new CookieExportResult();
        if (string.IsNullOrWhiteSpace(cookiesDir) || string.IsNullOrWhiteSpace(platformKey))
        {
            result.Message = "参数无效";
            return result;
        }

        var browserKey = string.IsNullOrWhiteSpace(browser)
            ? CookieBrowsers.Default
            : browser.Trim().ToLowerInvariant();

        try
        {
            Directory.CreateDirectory(cookiesDir);
        }
        catch (Exception ex)
        {
            result.Message = "无法创建 Cookie 目录：" + ex.Message;
            return result;
        }

        var outPath = Path.Combine(cookiesDir, platformKey + "-cookies.txt");
        var rawPath = Path.Combine(cookiesDir, platformKey + "-cookies.raw.txt");

        try { if (File.Exists(rawPath)) File.Delete(rawPath); } catch { /* ignore */ }

        var args = new List<string>
        {
            "--cookies-from-browser", browserKey,
            "--cookies", rawPath,
            "--skip-download",
            "--no-playlist",
            "--no-warnings",
            "--socket-timeout", "30"
        };
        args.Add(CookieBrowsers.HomeUrl(platformKey));

        string diagnostic = "";
        try
        {
            await RunCaptureAsync(args, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (InvalidOperationException ex)
        {
            // 浏览器 Cookie 读取失败时 yt-dlp 直接报错；但只要 raw 文件已写出，
            // 下面的"文件存在 + 域名过滤"仍然能判定成功，所以这里不直接返回失败。
            diagnostic = ex.Message;
        }
        catch (Exception ex)
        {
            diagnostic = ex.Message;
        }

        if (!File.Exists(rawPath))
        {
            result.Message = string.IsNullOrWhiteSpace(diagnostic)
                ? "未能从 " + CookieBrowsers.DisplayName(browserKey) + " 读取 Cookie"
                : SimplifyError(diagnostic);
            return result;
        }

        int kept;
        try
        {
            kept = CookieJar.FilterByDomains(rawPath, outPath, CookieJar.DomainsFor(platformKey));
        }
        catch (Exception ex)
        {
            result.Message = "Cookie 文件写入失败：" + ex.Message;
            return result;
        }
        finally
        {
            try { if (File.Exists(rawPath)) File.Delete(rawPath); } catch { /* ignore */ }
        }

        if (kept <= 0)
        {
            try { if (File.Exists(outPath)) File.Delete(outPath); } catch { /* ignore */ }
            result.Message = "在 " + CookieBrowsers.DisplayName(browserKey) + " 里没有找到本平台的登录 Cookie";
            return result;
        }

        result.Success = true;
        result.Path = outPath;
        result.Count = kept;
        return result;
    }

    private async Task<string> RunCaptureAsync(List<string> args, CancellationToken ct)
    {
        var psi = CreateStartInfo();
        psi.Arguments = ProcessCompat.BuildArguments(args);

        using (var process = new Process { StartInfo = psi })
        {
            process.Start();

            using (ct.Register(() => TryKill(process)))
            {
                var stdoutTask = process.StandardOutput.ReadToEndAsync();
                var stderrTask = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync(ct);
                var stdout = await stdoutTask;
                var stderr = await stderrTask;

                ct.ThrowIfCancellationRequested();

                if (process.ExitCode != 0)
                {
                    var msg = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
                    throw new InvalidOperationException(SimplifyError(msg));
                }

                return stdout;
            }
        }
    }

    private async Task<int> RunStreamingAsync(List<string> args, Action<string> onLine, CancellationToken ct)
    {
        var psi = CreateStartInfo();
        psi.Arguments = ProcessCompat.BuildArguments(args);

        using (var process = new Process { StartInfo = psi })
        {
            process.Start();

            using (ct.Register(() => TryKill(process)))
            {
                var outTask = Task.Run(async () =>
                {
                    string line;
                    while ((line = await process.StandardOutput.ReadLineAsync()) != null)
                        onLine(line);
                });

                var errTask = Task.Run(async () =>
                {
                    string line;
                    while ((line = await process.StandardError.ReadLineAsync()) != null)
                        onLine(line);
                });

                await Task.WhenAll(outTask, errTask);
                await process.WaitForExitAsync(ct);

                ct.ThrowIfCancellationRequested();
                return process.ExitCode;
            }
        }
    }

    private ProcessStartInfo CreateStartInfo()
    {
        var psi = new ProcessStartInfo
        {
            FileName = _tools.YtDlpPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var name in ProxyVariables)
            psi.EnvironmentVariables.Remove(name);

        return psi;
    }

    private static string SimplifyError(string message)
    {
        var lines = message.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var text = lines.Count > 0 ? string.Join(" | ", lines) : message.Trim();

        if (text.IndexOf("Fresh cookies", StringComparison.OrdinalIgnoreCase) >= 0)
            return "抖音需要浏览器 Cookie：请在“登录状态”里选择登录过抖音的浏览器，或导入 cookies.txt 后重试。";

        if (text.IndexOf("Failed to decrypt with DPAPI", StringComparison.OrdinalIgnoreCase) >= 0)
            return "浏览器 Cookie 解密失败（Chrome/Edge 新版加密）。请改用 Firefox，或用扩展导出 cookies.txt 后点“导入 cookies.txt”。";

        if (text.IndexOf("Unsupported URL", StringComparison.OrdinalIgnoreCase) >= 0)
            return "不支持该链接（抖音主页列表暂不支持，请改用批量链接逐条粘贴作品链接）：" + text;

        if (text.Contains("412") || text.Contains("403"))
            return text + "（平台风控：请在“登录状态”里选择已登录的浏览器，或稍后重试）";

        return text;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill();
        }
        catch
        {
            // 进程可能已退出
        }
    }

    private static string GetString(JObject root, string name)
    {
        var v = root[name];
        return v != null && v.Type == JTokenType.String ? v.Value<string>() ?? "" : "";
    }

    private static string FirstNonEmpty(params string[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";
}
