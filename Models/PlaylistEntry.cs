using System;
using System.Collections.Generic;

namespace VideoDownloader.Models;

public sealed class PlaylistEntry
{
    public string Url { get; init; } = "";
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Author { get; init; } = "";
    /// <summary>抖音作者 sec_uid，用于任务档案去重与追更。</summary>
    public string AuthorSecUid { get; init; } = "";
    /// <summary>抖音作者头像 URL，用于任务档案展示。</summary>
    public string AuthorAvatar { get; init; } = "";
    public string Platform { get; init; } = "";
    public DateTime? Published { get; init; }
    public double DurationSeconds { get; init; }
    public List<VideoVariant> Variants { get; init; } = new();
}
