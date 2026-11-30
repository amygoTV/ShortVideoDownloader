using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using VideoDownloader.Compat;

namespace VideoDownloader.Services;

/// <summary>
/// 负责 yt-dlp / ffmpeg 的定位与首次下载。
/// 优先使用程序目录下的同名文件（便携部署），否则放到 %LOCALAPPDATA%\ShortVideoDownloader\bin。
/// </summary>
public sealed class ToolBootstrapper
{
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly TimeSpan HeaderTimeout = TimeSpan.FromSeconds(25);

    // 国内直连 GitHub 经常超时，镜像放前面
    private static readonly string[] YtDlpUrls =
    {
        "https://gh-proxy.com/https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe",
        "https://ghfast.top/https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe",
        "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe"
    };

    // npmmirror 的 ffmpeg-static：单个 exe 的 gzip，约 30 MB，国内速度快
    private const string FfmpegGzUrl =
        "https://registry.npmmirror.com/-/binary/ffmpeg-static/b6.1.1/ffmpeg-win32-x64.gz";
    private const string FfprobeGzUrl =
        "https://registry.npmmirror.com/-/binary/ffmpeg-static/b6.1.1/ffprobe-win32-x64.gz";

    // 备用：BtbN 的完整压缩包（约 205 MB）
    private static readonly string[] FfmpegZipUrls =
    {
        "https://gh-proxy.com/https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip",
        "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip"
    };

    public string ToolsDir { get; }
    public string YtDlpPath => Path.Combine(ToolsDir, "yt-dlp.exe");
    public string FfmpegPath => Path.Combine(ToolsDir, "ffmpeg.exe");
    public string FfprobePath => Path.Combine(ToolsDir, "ffprobe.exe");
    public bool IsReady => File.Exists(YtDlpPath) && File.Exists(FfmpegPath);

    public ToolBootstrapper()
    {
        var appDir = AppContext.BaseDirectory;
        var portableYtDlp = Path.Combine(appDir, "yt-dlp.exe");
        var portableFfmpeg = Path.Combine(appDir, "ffmpeg.exe");

        if (File.Exists(portableYtDlp) && File.Exists(portableFfmpeg))
        {
            ToolsDir = appDir;
            return;
        }

        ToolsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ShortVideoDownloader", "bin");
        Directory.CreateDirectory(ToolsDir);
    }

    public async Task EnsureAsync(IProgress<string> log, CancellationToken ct)
    {
        if (!File.Exists(YtDlpPath))
        {
            log.Report("正在下载 yt-dlp（约 24 MB）...");
            await DownloadFirstAsync(YtDlpUrls, YtDlpPath,
                p => log.Report($"yt-dlp 下载中 {p}%"), log, ct);
            log.Report("yt-dlp 就绪");
        }

        if (!File.Exists(FfmpegPath))
        {
            log.Report("正在下载 ffmpeg（约 30 MB）...");
            var ok = await TryDownloadGzAsync(FfmpegGzUrl, FfmpegPath, "ffmpeg", log, ct);

            if (!ok)
            {
                log.Report("改用完整压缩包（约 205 MB，较慢）...");
                var zip = Path.Combine(ToolsDir, "ffmpeg.zip");
                await DownloadFirstAsync(FfmpegZipUrls, zip,
                    p => log.Report($"ffmpeg 下载中 {p}%"), log, ct);
                log.Report("正在解压 ffmpeg ...");
                ExtractFromZip(zip, new[] { "ffmpeg.exe", "ffprobe.exe" });
                TryDelete(zip);
            }

            log.Report("ffmpeg 就绪");
        }

        if (!File.Exists(FfprobePath))
        {
            // ffprobe 不是必需，失败也不影响合并
            await TryDownloadGzAsync(FfprobeGzUrl, FfprobePath, "ffprobe", log, ct);
        }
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
