using System;
using System.Collections.Generic;

namespace VideoDownloader.Models;

/// <summary>抖音单条作品（由页面自身请求的详情接口解析而来）。</summary>
public sealed class DouyinVideo
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Author { get; init; } = "";
    public string AuthorSecUid { get; init; } = "";
    public string AuthorAvatar { get; init; } = "";
    public DateTime? Published { get; init; }
    public double DurationSeconds { get; init; }
    public List<VideoVariant> Variants { get; init; } = new();
}
