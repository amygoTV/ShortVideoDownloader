using System;
using System.Collections.Generic;
using System.Linq;

namespace VideoDownloader.Models;

public sealed class VideoInfo
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public string Uploader { get; init; } = "";
    public string Thumbnail { get; init; } = "";
    public string WebpageUrl { get; init; } = "";
    public string Extractor { get; init; } = "";
    public DateTime? PublishedAt { get; init; }
    public double DurationSeconds { get; init; }
    public List<int> Heights { get; init; } = new();

    public string DurationText =>
        DurationSeconds > 0 ? TimeSpan.FromSeconds(DurationSeconds).ToString(@"mm\:ss") : "-";

    public string MaxQualityText
    {
        get
        {
            var max = Heights.Count == 0 ? 0 : Heights.Max();
            return max > 0 ? $"{max}P" : "未知";
        }
    }
}
