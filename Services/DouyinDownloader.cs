using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using VideoDownloader.Compat;
using VideoDownloader.Models;

namespace VideoDownloader.Services;

/// <summary>
/// 抖音直链下载。抖音的播放地址是平台自己下发的无水印源（play_addr），
/// 这里只负责按字节下载，不做解密或绕过。
/// </summary>
public static class DouyinDownloader
{
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
        "(KHTML, like Gecko) Chrome/158.0.0.0 Safari/537.36 Edg/158.0.0.0";

    private static readonly HttpClient Http = CreateClient();

    /// <summary>
    /// 下载一条抖音作品。quality 为 best / 1080 / 720 / 480 / audio。
    /// audio 会先下视频再用 ffmpeg 转成 mp3。返回实际选中的那一路流。
    /// 中断后再次调用会复用 .part 断点续传（仅当来源 URL 与上次一致）。
    /// </summary>
    public static async Task<VideoVariant> DownloadAsync(
        IReadOnlyList<VideoVariant> variants,
        string quality,
        string targetPath,
        IProgress<DownloadProgress> progress,
        CancellationToken ct,
        string? ffmpegPath = null,
        IProgress<string>? log = null)
    {
        var variant = VideoVariantPicker.Pick(variants, quality)
            ?? throw new InvalidOperationException("这条抖音作品没有可用的视频源（可能是图文作品）。");

        var dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var audioOnly = quality == "audio" && !string.IsNullOrWhiteSpace(ffmpegPath);
        var videoPath = audioOnly ? targetPath + ".video.mp4" : targetPath;
        var tmp = videoPath + ".part";

        // 注意：这里不能删 .part。取消或网络中断时保留临时文件，下次才能续传。
        await DownloadCoreAsync(variant.Url, tmp, progress, ct, log);
        FileCompat.MoveOverwrite(tmp, videoPath);
        TryDelete(tmp + ".meta");

        if (audioOnly)
        {
            await ExtractAudioAsync(ffmpegPath!, videoPath, targetPath, ct);
            TryDelete(videoPath);
        }

        return variant;
    }

    private static async Task DownloadCoreAsync(
        string url,
        string tmpPath,
        IProgress<DownloadProgress> progress,
        CancellationToken ct,
        IProgress<string>? log)
    {
        var metaPath = tmpPath + ".meta";

        // 断点位置直接取 .part 的真实长度（写入时被取消也会完整 flush），
        // 元数据只用来确认这个 .part 属于同一个播放地址，防止张冠李戴。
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
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            request.Headers.TryAddWithoutValidation("Referer", "https://www.douyin.com/");
            request.Headers.TryAddWithoutValidation("Accept", "*/*");
            if (start > 0)
                request.Headers.TryAddWithoutValidation("Range", "bytes=" + start + "-");

            using var response = await Http.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, ct);

            if (IsRedirect(response.StatusCode))
            {
                var location = response.Headers.Location;
                if (location == null)
                    throw new InvalidOperationException("抖音返回了空跳转地址。");

                current = location.IsAbsoluteUri
                    ? location.ToString()
                    : new Uri(new Uri(current), location).ToString();
                continue;
            }

            // 起点越界：源文件可能已变化，保守起见从头下载。
            if (start > 0 && response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                log?.Report("断点已失效，从头下载。");
                start = 0;
                TryDelete(tmpPath);
                continue;
            }

            // 服务端忽略了 Range 从头返回：必须覆盖，不能追加。
            if (start > 0 && response.StatusCode != HttpStatusCode.PartialContent)
            {
                log?.Report("服务器不支持断点续传，从头下载。");
                start = 0;
                TryDelete(tmpPath);
            }

            response.EnsureSuccessStatusCode();

            var mediaType = response.Content.Headers.ContentType?.MediaType ?? "";
            if (mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) ||
                mediaType.IndexOf("json", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var body = await response.Content.ReadAsStringAsync(ct);
                throw new InvalidOperationException(
                    "抖音返回的不是视频（" + mediaType + "）：" + Shorten(body));
            }

            long total;
            var contentLength = response.Content.Headers.ContentLength ?? 0;
            var range = response.Content.Headers.ContentRange;

            if (start > 0 && range is { From: not null } && range.From.Value == start)
            {
                // Content-Range: bytes 1048576-.../12345678
                total = range.Length ?? (start + contentLength);
            }
            else if (start > 0)
            {
                // 206 但起点不对：拼上去会损坏文件，丢弃重来。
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
                progress.Report(new DownloadProgress(
                    MathCompat.Clamp(start * 100.0 / Math.Max(total, 1), 0, 100), "", ""));

            using (var input = await response.Content.ReadAsStreamAsync(ct))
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

                while ((n = await input.ReadAsync(buffer, ct)) > 0)
                {
                    await output.WriteBytesAsync(buffer, n, ct);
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

                        progress.Report(new DownloadProgress(
                            MathCompat.Clamp(pct, 0, 100), FormatSize(speed) + "/s", eta));
                    }
                }

                if (read < 1024)
                    throw new InvalidOperationException("抖音返回的文件过小，可能已被限制访问。");

                // 只有确认完整了才允许上层把 .part 改名为正式文件。
                // 抛异常时 .part 与 meta 都保留，下次可从断点继续。
                if (total > 0 && read < total)
                    throw new IOException("下载未完成，已保留断点：" + FormatSize(read) + " / " + FormatSize(total));
            }

            progress.Report(new DownloadProgress(100, "", ""));
            return;
        }

        throw new InvalidOperationException("抖音下载跳转次数过多。");
    }

    private static readonly string ResumeMetaHeader = "svd-resume-v1";

    private static bool IsMetaForUrl(string metaPath, string url)
    {
        try
        {
            if (!File.Exists(metaPath))
                return false;

            var lines = File.ReadAllLines(metaPath);
            return lines.Length >= 2 &&
                   string.Equals(lines[0], ResumeMetaHeader, StringComparison.Ordinal) &&
                   string.Equals(lines[1], url, StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static void WriteResumeMeta(string metaPath, string url)
    {
        try
        {
            var dir = Path.GetDirectoryName(metaPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            File.WriteAllLines(metaPath, new[] { ResumeMetaHeader, url });
        }
        catch
        {
            // 元数据写失败只影响下次续传，不影响本次下载
        }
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
            var stderr = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync(ct);

            if (process.ExitCode != 0)
                throw new InvalidOperationException("ffmpeg 提取音频失败：" + Shorten(stderr.Trim()));
        }
    }

    private static bool IsRedirect(HttpStatusCode code)
        => code == HttpStatusCode.MovedPermanently || code == HttpStatusCode.Redirect
            || code == HttpStatusCode.RedirectMethod || code == HttpStatusCode.TemporaryRedirect
            || (int)code == 308; // PermanentRedirect 在 net48 无枚举定义

    private static HttpClient CreateClient()
    {
        var handler = new CompatHttpClientHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(20),
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };

        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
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
        => text.Length > 160 ? text.Substring(0, 160) + "..." : text;

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* ignore */ }
    }
}
