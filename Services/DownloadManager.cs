using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VideoDownloader.Models;

namespace VideoDownloader.Services;

public readonly struct BatchProgress
{
    public int Done { get; }
    public int Total { get; }
    public double CurrentPercent { get; }
    public string Status { get; }

    public BatchProgress(int done, int total, double currentPercent, string status)
    {
        Done = done;
        Total = total;
        CurrentPercent = currentPercent;
        Status = status ?? "";
    }
}

public sealed class DownloadManager
{
    private readonly YtDlpService _service;
    private readonly HistoryStore _history;
    private readonly ObservableCollection<DownloadItem> _queue;

    public DownloadManager(
        YtDlpService service, HistoryStore history, ObservableCollection<DownloadItem> queue)
    {
        _service = service;
        _history = history;
        _queue = queue;
    }

    public async Task RunAsync(
        string rootDir,
        string quality,
        string cookieSource,
        DateTime? from,
        DateTime? to,
        string keyword,
        IProgress<BatchProgress> progress,
        IProgress<string> log,
        CancellationToken ct)
    {
        var items = _queue
            .Where(i => i.Selected &&
                        (i.Status.StartsWith("等待", StringComparison.Ordinal) ||
                         i.Status is "失败" or "已取消"))
            .ToList();

        var total = items.Count;
        var done = 0;
        var needDate = from.HasValue || to.HasValue;

        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            progress.Report(new BatchProgress(done, total, 0, $"准备：{item.DisplayTitle}"));

            try
            {
                await EnsureMetadataAsync(item, cookieSource, needDate, ct);

                if (!string.IsNullOrWhiteSpace(item.VideoId) &&
                    _history.Contains(item.Platform, item.VideoId))
                {
                    item.Status = "跳过(已下载)";
                    item.Progress = 100;
                    log.Report($"跳过（历史已有）：{item.Title}");
                    done++;
                    progress.Report(new BatchProgress(done, total, 0, $"进度 {done}/{total}"));
                    continue;
                }

                if (!PassesFilter(item, from, to, keyword))
                {
                    item.Status = "跳过(筛选)";
                    log.Report($"跳过（不符合筛选）：{item.Title}");
                    done++;
                    progress.Report(new BatchProgress(done, total, 0, $"进度 {done}/{total}"));
                    continue;
                }

                item.Status = "下载中";
                item.Progress = 0;

                var relative = YtDlpService.BuildRelativePath(
                    item.Author, item.Title, item.VideoId, item.Published);

                var itemProgress = new Progress<DownloadProgress>(p =>
                {
                    item.Progress = p.Percent;
                    item.Speed = p.Speed;
                    progress.Report(new BatchProgress(
                        done, total, p.Percent,
                        $"下载中：{item.Title}  {p.Percent:0.0}%  {p.Speed}"));
                });

                var ext = quality == "audio" ? "mp3" : "mp4";
                var isDouyin = item.Platform == "douyin";
                var isXhs = item.Platform == "xiaohongshu";

                if (isDouyin)
                {
                    if (item.Variants.Count == 0)
                        throw new InvalidOperationException(
                            "这条抖音链接还没有解析出视频源，请删掉后重新加入队列（会自动打开内置浏览器解析）。");

                    var target = Path.Combine(rootDir, relative.Replace("%(ext)s", ext));
                    var variant = await DouyinDownloader.DownloadAsync(
                        item.Variants, quality, target, itemProgress, ct,
                        _service.Tools.FfmpegPath, log);

                    item.FilePath = target;
                    log.Report($"抖音无水印直链 {variant.Label}：{item.Title}");
                }
                else if (isXhs)
                {
                    var media = XiaohongshuDownloader.ToMedia(item);
                    if (media.IsVideo)
                    {
                        if (media.Variants.Count == 0)
                            throw new InvalidOperationException(
                                "这条小红书笔记还没有解析出视频源，请删掉后重新加入队列。");

                        var target = Path.Combine(rootDir, relative.Replace("%(ext)s", ext));
                        await XiaohongshuDownloader.DownloadVideoAsync(
                            media, quality, target, itemProgress, log, ct,
                            _service.Tools.FfmpegPath);
                        item.FilePath = target;
                    }
                    else
                    {
                        var folderRel = YtDlpService.BuildRelativeFolder(
                            item.Author, item.Title, item.VideoId, item.Published);
                        var targetDir = Path.Combine(rootDir, folderRel);
                        await XiaohongshuDownloader.DownloadImagesAsync(
                            media, targetDir, itemProgress, log, ct);
                        item.FilePath = targetDir;
                        log.Report($"小红书图文 {media.Images.Count} 张：{item.Title}");
                    }
                }

                else
                {
                    await _service.DownloadAsync(
                        item.Url, rootDir, quality, cookieSource, itemProgress, log, ct, relative);

                    item.FilePath = Path.Combine(rootDir, relative.Replace("%(ext)s", ext));
                }

                item.Status = "完成";
                item.Progress = 100;
                item.Speed = "";

                _history.Add(new HistoryEntry
                {
                    Key = HistoryStore.MakeKey(item.Platform, item.VideoId),
                    Platform = item.Platform,
                    VideoId = item.VideoId,
                    Author = item.Author,
                    AuthorSecUid = item.AuthorSecUid,
                    AuthorAvatar = item.AuthorAvatar,
                    Title = item.Title,
                    Published = item.Published?.ToString("yyyy-MM-dd") ?? "",
                    FilePath = item.FilePath,
                    DownloadedAt = DateTime.Now
                });

                log.Report($"完成：{item.Title}");
            }
            catch (OperationCanceledException)
            {
                item.Status = "已取消";
                throw;
            }
            catch (Exception ex)
            {
                item.Status = "失败";
                item.Error = ex.Message;
                log.Report($"失败：{item.DisplayTitle} -> {ex.Message}");
            }

            done++;
            progress.Report(new BatchProgress(done, total, 0, $"进度 {done}/{total}"));
        }
    }

    private async Task EnsureMetadataAsync(
        DownloadItem item, string cookieSource, bool needDate, CancellationToken ct)
    {
        // 抖音不走 yt-dlp：元数据由内置浏览器解析时已经填好，缺了就只补 ID。
        if (item.Platform == "douyin")
        {
            if (string.IsNullOrWhiteSpace(item.VideoId))
                item.VideoId = DouyinAwemeParser.ExtractVideoId(item.Url);

            if (string.IsNullOrWhiteSpace(item.Title))
                item.Title = string.IsNullOrWhiteSpace(item.VideoId)
                    ? "抖音视频"
                    : "抖音视频 " + item.VideoId;

            return;
        }

        // 小红书也不走 yt-dlp（没有提取器）：元数据与直链由 XiaohongshuDownloader 解析。
        if (item.Platform == "xiaohongshu")
        {
            if ((item.Variants == null || item.Variants.Count == 0) &&
                (item.Images == null || item.Images.Count == 0))
            {
                var media = await XiaohongshuDownloader.ResolveAsync(item.Url, cookieSource, ct);
                XiaohongshuDownloader.Apply(item, media);
            }
            if (string.IsNullOrWhiteSpace(item.VideoId))
                item.VideoId = XiaohongshuDownloader.ExtractNoteId(item.Url);
            if (string.IsNullOrWhiteSpace(item.Title))
                item.Title = string.IsNullOrWhiteSpace(item.VideoId)
                    ? "小红书笔记"
                    : "小红书笔记 " + item.VideoId;

            return;
        }

        var needFetch = string.IsNullOrWhiteSpace(item.VideoId)
            || string.IsNullOrWhiteSpace(item.Title)
            || (needDate && item.Published == null);

        if (!needFetch)
            return;

        var info = await _service.GetInfoAsync(item.Url, cookieSource, ct);

        item.VideoId = info.Id;
        item.Platform = YtDlpService.DetectPlatform(info.WebpageUrl);
        item.Title = string.IsNullOrWhiteSpace(info.Title) ? item.Url : info.Title;
        item.Author = info.Uploader;
        item.Published = info.PublishedAt;
    }

    private static bool PassesFilter(
        DownloadItem item, DateTime? from, DateTime? to, string keyword)
    {
        if (from.HasValue && item.Published.HasValue &&
            item.Published.Value.Date < from.Value.Date)
            return false;

        if (to.HasValue && item.Published.HasValue &&
            item.Published.Value.Date > to.Value.Date)
            return false;

        if (!string.IsNullOrWhiteSpace(keyword) &&
            item.Title.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0)
            return false;

        return true;
    }
}
