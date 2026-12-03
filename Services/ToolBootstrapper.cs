using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using VideoDownloader.Compat;
using VideoDownloader.Platform;

namespace VideoDownloader.Services;

/// <summary>
/// 负责 yt-dlp / ffmpeg 的定位与首次下载。
/// 优先使用程序目录下的同名文件（便携部署），否则放到 %LOCALAPPDATA%\ShortVideoDownloader\bin。
/// </summary>
public sealed class ToolBootstrapper
{
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly TimeSpan HeaderTimeout = TimeSpan.FromSeconds(25);

    /// <summary>当前平台的 yt-dlp 下载地址（Windows 用 .exe，macOS 用 yt-dlp_macos）。</summary>
    private static readonly string[] YtDlpUrls = PlatformInfo.IsWindows
        ? new[]
        {
            "https://gh-proxy.com/https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe",
            "https://ghfast.top/https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe",
            "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe"
        }
        : new[]
        {
            "https://gh-proxy.com/https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp_macos",
            "https://ghfast.top/https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp_macos",
            "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp_macos"
        };

    /// <summary>
    /// ffmpeg 的 gzip 直链（npmmirror 的 ffmpeg-static，国内速度快）。
    /// macOS 按 CPU 架构区分 darwin-arm64 / darwin-x64。
    /// </summary>
    private static readonly string FfmpegGzUrl = PlatformInfo.IsWindows
        ? "https://registry.npmmirror.com/-/binary/ffmpeg-static/b6.1.1/ffmpeg-win32-x64.gz"
        : (PlatformInfo.IsMacArm64
            ? "https://registry.npmmirror.com/-/binary/ffmpeg-static/b6.1.1/ffmpeg-darwin-arm64.gz"
            : "https://registry.npmmirror.com/-/binary/ffmpeg-static/b6.1.1/ffmpeg-darwin-x64.gz");

    private static readonly string FfprobeGzUrl = PlatformInfo.IsWindows
        ? "https://registry.npmmirror.com/-/binary/ffmpeg-static/b6.1.1/ffprobe-win32-x64.gz"
        : (PlatformInfo.IsMacArm64
            ? "https://registry.npmmirror.com/-/binary/ffmpeg-static/b6.1.1/ffprobe-darwin-arm64.gz"
            : "https://registry.npmmirror.com/-/binary/ffmpeg-static/b6.1.1/ffprobe-darwin-x64.gz");

    // 备用：BtbN 的完整压缩包（约 205 MB）；仅 Windows 可用（macOS 无对应构建）
    private static readonly string[] FfmpegZipUrls = PlatformInfo.IsWindows
        ? new[]
        {
            "https://gh-proxy.com/https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip",
            "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip"
        }
        : new string[0];

    public string ToolsDir { get; }
    public string YtDlpPath => Path.Combine(ToolsDir, "yt-dlp" + PlatformInfo.ExeSuffix);
    public string FfmpegPath => Path.Combine(ToolsDir, "ffmpeg" + PlatformInfo.ExeSuffix);
    public string FfprobePath => Path.Combine(ToolsDir, "ffprobe" + PlatformInfo.ExeSuffix);
    public bool IsReady => File.Exists(YtDlpPath) && File.Exists(FfmpegPath);

    public ToolBootstrapper()
    {
        var appDir = AppContext.BaseDirectory;
        var portableYtDlp = Path.Combine(appDir, "yt-dlp" + PlatformInfo.ExeSuffix);
        var portableFfmpeg = Path.Combine(appDir, "ffmpeg" + PlatformInfo.ExeSuffix);

        if (File.Exists(portableYtDlp) && File.Exists(portableFfmpeg))
        {
            ToolsDir = appDir;
            return;
        }

        ToolsDir = Path.Combine(PlatformInfo.AppDataDir, "bin");
        Directory.CreateDirectory(ToolsDir);
    }

    public async Task EnsureAsync(IProgress<string> log, CancellationToken ct)
    {
        if (!File.Exists(YtDlpPath))
        {
            log.Report("正在下载 yt-dlp（约 24 MB）...");
            await DownloadFirstAsync(YtDlpUrls, YtDlpPath,
                p => log.Report($"yt-dlp 下载中 {p}%"), log, ct);
            MarkExecutable(YtDlpPath);
            log.Report("yt-dlp 就绪");
        }

        if (!File.Exists(FfmpegPath))
        {
            log.Report("正在下载 ffmpeg（约 30 MB）...");
            var ok = await TryDownloadGzAsync(FfmpegGzUrl, FfmpegPath, "ffmpeg", log, ct);

            if (!ok)
            {
                if (FfmpegZipUrls.Length == 0)
                    throw new InvalidOperationException(
                        "ffmpeg 下载失败，请手动下载后放到 " + ToolsDir);

                log.Report("改用完整压缩包（约 205 MB，较慢）...");
                var zip = Path.Combine(ToolsDir, "ffmpeg.zip");
                await DownloadFirstAsync(FfmpegZipUrls, zip,
                    p => log.Report($"ffmpeg 下载中 {p}%"), log, ct);
                log.Report("正在解压 ffmpeg ...");
                ExtractFromZip(zip, new[]
                {
                    "ffmpeg" + PlatformInfo.ExeSuffix,
                    "ffprobe" + PlatformInfo.ExeSuffix
                });
                TryDelete(zip);
            }

            MarkExecutable(FfmpegPath);
            log.Report("ffmpeg 就绪");
        }

        if (!File.Exists(FfprobePath))
        {
            // ffprobe 不是必需，失败也不影响合并
            await TryDownloadGzAsync(FfprobeGzUrl, FfprobePath, "ffprobe", log, ct);
            MarkExecutable(FfprobePath);
        }
    }

    /// <summary>
    /// macOS / Linux：下载的可执行文件默认没有执行权限，必须显式 chmod +x，
    /// 否则 yt-dlp 调用会直接失败（Permission denied）。
    /// </summary>
    private static void MarkExecutable(string path)
    {
#if NET8_0_OR_GREATER
        // 必须用 OperatingSystem.IsWindows() 让 CA1416 分析器识别（PlatformInfo.IsWindows 是自定义属性，分析器看不出平台约束）
        if (OperatingSystem.IsWindows()) return;
        try
        {
            // .NET 6+ 提供 UnixFileMode，跨平台设置执行位
            File.SetUnixFileMode(path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
        catch
        {
            // 设置失败不致命：用户可能手动 chmod，或文件系统不支持
        }
#else
        // net48 只有 Windows：下载的 exe 不需要执行位
        if (PlatformInfo.IsWindows) return;
#endif
    }

    private async Task<bool> TryDownloadGzAsync(
        string url, string destExe, string label, IProgress<string> log, CancellationToken ct)
    {
        var tmp = destExe + ".part";
        try
        {
            await DownloadGzAsync(url, tmp, p => log.Report($"{label} 下载中 {p}%"), ct);
            FileCompat.MoveOverwrite(tmp, destExe);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            TryDelete(tmp);
            throw;
        }
        catch (Exception ex)
        {
            log.Report($"{label} 直连下载失败：{Shorten(ex.Message)}");
            TryDelete(tmp);
            return false;
        }
    }

    private void ExtractFromZip(string zipPath, string[] fileNames)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var name in fileNames)
        {
            var entry = FindEntry(archive, name);
            if (entry == null)
                continue;

            var dest = Path.Combine(ToolsDir, name);
            entry.ExtractToFile(dest, overwrite: true);
        }
    }

    private static ZipArchiveEntry? FindEntry(ZipArchive archive, string fileName)
    {
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName.Replace('\\', '/').EndsWith("/bin/" + fileName, StringComparison.OrdinalIgnoreCase))
                return entry;
        }
        return null;
    }

    private static async Task DownloadFirstAsync(
        string[] urls, string dest, Action<int> onPercent, IProgress<string> log, CancellationToken ct)
    {
        Exception? last = null;
        for (var i = 0; i < urls.Length; i++)
        {
            var tmp = dest + ".part";
            try
            {
                if (i > 0)
                    log.Report($"换用备用镜像（{i + 1}/{urls.Length}）...");

                await DownloadFileAsync(urls[i], tmp, onPercent, ct);
                FileCompat.MoveOverwrite(tmp, dest);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                TryDelete(tmp);
                throw;
            }
            catch (Exception ex)
            {
                last = ex;
                log.Report("镜像不可用：" + Shorten(ex.Message));
                TryDelete(tmp);
            }
        }

        throw new InvalidOperationException(
            "下载失败，请检查网络，或手动下载后放到 " + Path.GetDirectoryName(dest), last);
    }

    private static async Task DownloadGzAsync(
        string url, string dest, Action<int> onPercent, CancellationToken ct)
    {
        using (var resp = await GetWithTimeoutAsync(url, ct))
        {
            var total = resp.Content.Headers.ContentLength;

            using (var input = await resp.Content.ReadAsStreamAsync(ct))
            using (var gzip = new GZipStream(input, CompressionMode.Decompress))
            using (var output = new FileStream(
                dest, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
            {
                var buffer = new byte[81920];
                long read = 0;
                int n;
                int lastPct = -1;

                while ((n = await gzip.ReadAsync(buffer, ct)) > 0)
                {
                    await output.WriteBytesAsync(buffer, n, ct);
                    read += n;

                    if (total > 0)
                    {
                        var pct = (int)(read * 100 / total.Value);
                        if (pct != lastPct)
                        {
                            lastPct = pct;
                            onPercent(Math.Min(pct, 100));
                        }
                    }
                }
            }
        }
    }

    private static async Task DownloadFileAsync(
        string url, string path, Action<int> onPercent, CancellationToken ct)
    {
        using (var resp = await GetWithTimeoutAsync(url, ct))
        {
            var total = resp.Content.Headers.ContentLength;
            using (var input = await resp.Content.ReadAsStreamAsync(ct))
            using (var output = new FileStream(
                path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
            {
                var buffer = new byte[81920];
                long read = 0;
                int n;
                int lastPct = -1;

                while ((n = await input.ReadAsync(buffer, ct)) > 0)
                {
                    await output.WriteBytesAsync(buffer, n, ct);
                    read += n;

                    if (total > 0)
                    {
                        var pct = (int)(read * 100 / total.Value);
                        if (pct != lastPct)
                        {
                            lastPct = pct;
                            onPercent(pct);
                        }
                    }
                }
            }
        }
    }

    private static async Task<HttpResponseMessage> GetWithTimeoutAsync(string url, CancellationToken ct)
    {
        using var headerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        headerCts.CancelAfter(HeaderTimeout);

        try
        {
            var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, headerCts.Token);
            resp.EnsureSuccessStatusCode();
            return resp;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("连接超时（25 秒）");
        }
    }

    private static HttpClient CreateHttpClient()
    {
        // 显式不走系统/环境代理：某些工具（例如 OpenCode）会注入 HTTP_PROXY，
        // 该代理通常只服务自己的进程，导致下载全部超时。
        var handler = new CompatHttpClientHandler
        {
            UseProxy = false,
            ConnectTimeout = TimeSpan.FromSeconds(20),
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };

        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) ShortVideoDownloader/1.0");
        return client;
    }

    private static string Shorten(string message)
        => message.Length > 120 ? message.Substring(0, 120) + "..." : message;

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* ignore */ }
    }
}
