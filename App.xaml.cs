using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using VideoDownloader.Models;
using VideoDownloader.Services;

namespace VideoDownloader;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        // 预置工具：VideoDownloader.exe --prepare-tools
        // 不打开界面，把 yt-dlp / ffmpeg 下载到本地后退出（0 成功，1 失败）。
        if (e.Args.Any(a => string.Equals(a, "--prepare-tools", StringComparison.OrdinalIgnoreCase)))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var exitCode = await PrepareToolsAsync();
            Shutdown(exitCode);
            return;
        }

        // 端到端自检：VideoDownloader.exe --test <url>
        // 解析 + 下载到临时目录，用于排查网络/工具问题（0 成功，1 失败）。
        if (e.Args.Length >= 2 && string.Equals(e.Args[0], "--test", StringComparison.OrdinalIgnoreCase))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var exitCode = await SelfTestAsync(e.Args[1]);
            Shutdown(exitCode);
            return;
        }

        // 抖音主页自检：VideoDownloader.exe --douyin-test <主页链接> [秒数]
        if (e.Args.Length >= 2 &&
            string.Equals(e.Args[0], "--douyin-test", StringComparison.OrdinalIgnoreCase))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var seconds = e.Args.Length >= 3 && int.TryParse(e.Args[2], out var parsed) ? parsed : 40;
            var exitCode = await DouyinTestAsync(e.Args[1], seconds);
            Shutdown(exitCode);
            return;
        }

        // 抖音单链接自检：VideoDownloader.exe --douyin-link-test <视频链接> [输出目录]
        // 打开内置浏览器解析，再用直链下载（验证解析 + 下载整条链路）。
        if (e.Args.Length >= 2 &&
            string.Equals(e.Args[0], "--douyin-link-test", StringComparison.OrdinalIgnoreCase))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var outDir = e.Args.Length >= 3 ? e.Args[2] : Path.Combine(Path.GetTempPath(), "svd-douyin-link");
            var quality = e.Args.Length >= 4 ? e.Args[3] : "best";
            var exitCode = await DouyinLinkTestAsync(e.Args[1], outDir, quality);
            Shutdown(exitCode);
            return;
        }

        // 断点续传自检：--douyin-resume-test <视频链接> [输出目录]
        // 下载到中途取消，验证 .part 保留，再从断点续传直到完成。
        if (e.Args.Length >= 2 &&
            string.Equals(e.Args[0], "--douyin-resume-test", StringComparison.OrdinalIgnoreCase))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var outDir = e.Args.Length >= 3
                ? e.Args[2]
                : Path.Combine(Path.GetTempPath(), "svd-douyin-resume");
            var exitCode = await DouyinResumeTestAsync(e.Args[1], outDir);
            Shutdown(exitCode);
            return;
        }

        // 抖音主页批量下载自检：--douyin-batch-test <主页链接> [输出目录] [最多条数]
        if (e.Args.Length >= 2 &&
            string.Equals(e.Args[0], "--douyin-batch-test", StringComparison.OrdinalIgnoreCase))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var outDir = e.Args.Length >= 3
                ? e.Args[2]
                : Path.Combine(Path.GetTempPath(), "svd-douyin-batch");
            var max = e.Args.Length >= 4 && int.TryParse(e.Args[3], out var m) ? m : 2;
            var exitCode = await DouyinBatchTestAsync(e.Args[1], outDir, max);
            Shutdown(exitCode);
            return;
        }

        base.OnStartup(e);

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    private static async Task<int> PrepareToolsAsync()
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-prepare-tools.log");
        try { File.WriteAllText(logPath, ""); } catch { /* ignore */ }

        void Write(string line)
        {
            try { File.AppendAllText(logPath, line + Environment.NewLine); } catch { /* ignore */ }
        }

        var log = new Progress<string>(Write);
        try
        {
            var tools = new ToolBootstrapper();
            await tools.EnsureAsync(log, CancellationToken.None);
            Write("OK " + tools.ToolsDir);
            return 0;
        }
        catch (Exception ex)
        {
            Write("FAIL " + ex);
            return 1;
        }
    }

    private static async Task<int> SelfTestAsync(string url)
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-selftest.log");
        try { File.WriteAllText(logPath, ""); } catch { /* ignore */ }

        void Write(string line)
        {
            try { File.AppendAllText(logPath, line + Environment.NewLine); } catch { /* ignore */ }
        }

        var log = new Progress<string>(Write);
        var service = new YtDlpService();
        var outDir = Path.Combine(Path.GetTempPath(), "svd-selftest");

        try
        {
            Write("URL " + url);
            await service.EnsureToolsAsync(log, CancellationToken.None);

            var info = await service.GetInfoAsync(url, "none", CancellationToken.None);
            Write($"INFO id={info.Id} platform={YtDlpService.DetectPlatform(info.WebpageUrl)}");
            Write($"INFO title={info.Title}");
            Write($"INFO author={info.Uploader} published={info.PublishedAt:yyyy-MM-dd} duration={info.DurationSeconds}");
            Write($"INFO heights={string.Join(",", info.Heights.Distinct().OrderByDescending(h => h))}");

            Directory.CreateDirectory(outDir);
            var lastPct = -1;
            var progress = new Progress<DownloadProgress>(p =>
            {
                var pct = (int)p.Percent;
                if (pct == lastPct)
                    return;

                lastPct = pct;
                Write($"DL {pct}% {p.Speed} eta={p.Eta}");
            });

            var relative = YtDlpService.BuildRelativePath(
                info.Uploader, info.Title, info.Id, info.PublishedAt);

            await service.DownloadAsync(
                url, outDir, "best", "none", progress, log, CancellationToken.None, relative);

            foreach (var file in Directory.EnumerateFiles(outDir, "*", SearchOption.AllDirectories))
                Write($"FILE {file} {new FileInfo(file).Length:N0} bytes");

            Write("OK");
            return 0;
        }
        catch (Exception ex)
        {
            Write("FAIL " + ex);
            return 1;
        }
    }

    private static async Task<int> DouyinTestAsync(string url, int seconds)
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-douyin-test.log");
        try { File.WriteAllText(logPath, ""); } catch { /* ignore */ }

        void Write(string line)
        {
            try { File.AppendAllText(logPath, line + Environment.NewLine); } catch { /* ignore */ }
        }

        var window = new DouyinProfileWindow(url, 50, null, null, "") { AutoStart = true };
        var stopped = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        window.ReadingStopped += (_, _) => stopped.TrySetResult(true);

        Write("URL " + url);
        window.Show();

        var finished = await Task.WhenAny(stopped.Task, Task.Delay(TimeSpan.FromSeconds(seconds)));

        Write($"RESULT items={window.Items.Count} images={window.ImagePostCount} filtered={window.FilteredCount}");

        foreach (var item in window.Items.Take(10))
            Write($"ITEM {item.Id} | {item.Published:yyyy-MM-dd} | {item.Author} | " +
                  $"variants={item.Variants.Count} | {item.Title}");

        try
        {
            var cookie = await window.ExportCookiesAsync();
            var file = new FileInfo(cookie);
            Write($"COOKIE {cookie} {(file.Exists ? file.Length : 0)} bytes");
        }
        catch (Exception ex)
        {
            Write("COOKIE FAIL " + ex.Message);
        }

        Write(finished == stopped.Task ? "OK stopped" : "TIMEOUT");

        try
        {
            var jsonPath = Path.Combine(Path.GetTempPath(), "svd-douyin-last.json");
            File.WriteAllText(jsonPath, window.LastJson);
            Write("JSON " + jsonPath + " " + window.LastJson.Length + " chars");
        }
        catch (Exception ex)
        {
            Write("JSON FAIL " + ex.Message);
        }

        try { window.Close(); } catch { /* ignore */ }

        return window.Items.Count > 0 ? 0 : 1;
    }

    private static async Task<int> DouyinLinkTestAsync(string url, string outDir, string quality)
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-douyin-link-test.log");
        try { File.WriteAllText(logPath, ""); } catch { /* ignore */ }

        void Write(string line)
        {
            try { File.AppendAllText(logPath, line + Environment.NewLine); } catch { /* ignore */ }
        }

        Write("URL " + url);
        Write("QUALITY " + quality);

        var dialog = new DouyinResolveWindow(new[] { url }) { AutoClose = true };
        var ok = dialog.ShowDialog();

        Write($"DIALOG ok={ok} results={dialog.Results.Count} failed={dialog.Failed.Count}");

        if (!dialog.Results.TryGetValue(url, out var video))
        {
            Write("FAIL no detail");
            return 1;
        }

        Write($"VIDEO {video.Id} | {video.Published:yyyy-MM-dd} | {video.Author} | {video.Title}");

        foreach (var variant in video.Variants)
            Write($"VARIANT {variant.Label} {variant.Width}x{variant.Height} " +
                  $"br={variant.Bitrate} h265={variant.IsH265} hdr={variant.IsHdr}");

        Directory.CreateDirectory(outDir);

        var ext = quality == "audio" ? "mp3" : "mp4";
        var name = YtDlpService.SanitizeFileName(video.Title, 40) + "." + ext;
        var target = Path.Combine(outDir, name);
        var tools = new ToolBootstrapper();
        var progress = new Progress<DownloadProgress>(_ => { });

        try
        {
            var picked = await DouyinDownloader.DownloadAsync(
                video.Variants, quality, target, progress, CancellationToken.None,
                tools.FfmpegPath);

            Write($"PICKED {picked.Label} {picked.Width}x{picked.Height}");
            Write($"FILE {target} {new FileInfo(target).Length:N0} bytes");
            return new FileInfo(target).Length > 1024 ? 0 : 1;
        }
        catch (Exception ex)
        {
            Write("FAIL " + ex);
            return 1;
        }
    }

    /// <summary>同步进度回调，避免自检依赖 UI 消息循环。</summary>
    private sealed class SyncProgress<T> : IProgress<T>
    {
        private readonly Action<T> _action;
        public SyncProgress(Action<T> action) => _action = action;
        public void Report(T value) => _action(value);
    }

    private static async Task<int> DouyinResumeTestAsync(string url, string outDir)
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-douyin-resume-test.log");
        try { File.WriteAllText(logPath, ""); } catch { /* ignore */ }

        void Write(string line)
        {
            try { File.AppendAllText(logPath, line + Environment.NewLine); } catch { /* ignore */ }
        }

        static void Delete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { /* ignore */ }
        }

        try
        {
            Write("URL " + url);

            // 解析出无水印播放地址
            var dialog = new DouyinResolveWindow(new[] { url }) { AutoClose = true };
            dialog.ShowDialog();

            if (!dialog.Results.TryGetValue(url, out var video))
            {
                Write("FAIL no detail");
                return 1;
            }

            Write($"VIDEO {video.Id} variants={video.Variants.Count}");

            Directory.CreateDirectory(outDir);
            var target = Path.Combine(outDir, "resume-test.mp4");
            var part = target + ".part";
            var meta = target + ".part.meta";

            // 清理上次自检残留
            Delete(target);
            Delete(part);
            Delete(meta);

            // ── 阶段 1：下载到约 20% 时取消 ──
            using var cts = new CancellationTokenSource();
            var firstReport = true;
            var cancelProgress = new SyncProgress<DownloadProgress>(p =>
            {
                Write($"P1 {p.Percent:0.0}% {p.Speed}");
                if (firstReport && p.Percent >= 20)
                {
                    firstReport = false;
                    Write("P1 cancel requested");
                    cts.Cancel();
                }
            });
            var log = new SyncProgress<string>(m => Write("LOG " + m));

            try
            {
                await DouyinDownloader.DownloadAsync(
                    video.Variants, "best", target, cancelProgress, cts.Token,
                    log: log);
                Write("WARN phase1 finished before cancel (file too small?)");
            }
            catch (OperationCanceledException)
            {
                Write("P1 cancelled");
            }

            var partLength = File.Exists(part) ? new FileInfo(part).Length : 0;
            var hasMeta = File.Exists(meta);
            Write($"PART bytes={partLength} meta={hasMeta}");

            if (partLength < 1024 || !hasMeta)
            {
                Write("FAIL no resumable part kept");
                return 1;
            }

            // ── 阶段 2：从断点续传 ──
            var sawResume = false;
            var resumeLog = new SyncProgress<string>(m =>
            {
                Write("LOG2 " + m);
                if (m.Contains("处继续"))
                    sawResume = true;
            });
            var progress2 = new SyncProgress<DownloadProgress>(p =>
                Write($"P2 {p.Percent:0.0}% {p.Speed}"));

            await DouyinDownloader.DownloadAsync(
                video.Variants, "best", target, progress2, CancellationToken.None,
                log: resumeLog);

            var finalLength = File.Exists(target) ? new FileInfo(target).Length : 0;
            var cleanedUp = !File.Exists(part) && !File.Exists(meta);
            Write($"FINAL bytes={finalLength}");
            Write($"RESUME {sawResume}");
            Write($"CLEANUP {cleanedUp}");

            if (!sawResume)
            {
                Write("FAIL resume log not seen");
                return 1;
            }

            if (finalLength <= partLength)
            {
                Write("FAIL final file not larger than cached part");
                return 1;
            }

            if (!cleanedUp)
            {
                Write("FAIL temp files not cleaned");
                return 1;
            }

            Write("OK");
            return 0;
        }
        catch (Exception ex)
        {
            Write("FAIL " + ex);
            return 1;
        }
    }

    private static async Task<int> DouyinBatchTestAsync(string profileUrl, string outDir, int max)
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-douyin-batch-test.log");
        try { File.WriteAllText(logPath, ""); } catch { /* ignore */ }

        void Write(string line)
        {
            try { File.AppendAllText(logPath, line + Environment.NewLine); } catch { /* ignore */ }
        }

        var historyPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ShortVideoDownloader", "history.json");
        var original = File.Exists(historyPath) ? File.ReadAllBytes(historyPath) : null;

        try
        {
            Write($"URL {profileUrl} max={max}");

            var window = new DouyinProfileWindow(profileUrl, max, null, null, "") { AutoStart = true };
            var stopped = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            window.ReadingStopped += (_, _) => stopped.TrySetResult(true);

            window.Show();
            await Task.WhenAny(stopped.Task, Task.Delay(TimeSpan.FromSeconds(60)));

            var entries = window.Items.Take(max).ToList();
            Write($"PROFILE read={window.Items.Count} take={entries.Count}");

            try { window.Close(); } catch { /* ignore */ }

            var queue = new ObservableCollection<DownloadItem>();
            foreach (var entry in entries)
            {
                queue.Add(new DownloadItem
                {
                    Url = entry.Url,
                    VideoId = entry.Id,
                    Title = entry.Title,
                    Author = entry.Author,
                    Platform = entry.Platform,
                    Published = entry.Published,
                    Variants = entry.Variants
                });
            }

            var manager = new DownloadManager(new YtDlpService(), new HistoryStore(), queue);
            var progress = new Progress<BatchProgress>(_ => { });
            var log = new Progress<string>(Write);

            for (var round = 1; round <= 2; round++)
            {
                if (round == 2)
                {
                    foreach (var item in queue)
                        item.Status = "等待";
                }

                await manager.RunAsync(
                    outDir, "720", "none", null, null, "", progress, log, CancellationToken.None);

                foreach (var item in queue)
                {
                    var size = File.Exists(item.FilePath)
                        ? new FileInfo(item.FilePath).Length.ToString("N0")
                        : "-";

                    Write($"ROUND{round} {item.Status} | {size} | {item.FilePath} | {item.Error}");
                }
            }

            var allSkipped = queue.Count > 0 &&
                             queue.All(i => i.Status == "跳过(已下载)");

            Write(allSkipped ? "OK skip works" : "WARN second round did not skip");
            return allSkipped ? 0 : 1;
        }
        catch (Exception ex)
        {
            Write("FAIL " + ex);
            return 1;
        }
        finally
        {
            try
            {
                if (original != null)
                    File.WriteAllBytes(historyPath, original);
                else if (File.Exists(historyPath))
                    File.Delete(historyPath);
            }
            catch
            {
                // 恢复历史失败不影响结果
            }
        }
    }
}
