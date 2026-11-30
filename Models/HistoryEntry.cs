using System;

namespace VideoDownloader.Models;

public sealed class HistoryEntry
{
    public string Key { get; set; } = "";
    public string Platform { get; set; } = "";
    public string VideoId { get; set; } = "";
    public string Author { get; set; } = "";
    /// <summary>抖音作者 sec_uid，任务档案据此显示头像并从订阅列表追更。</summary>
    public string AuthorSecUid { get; set; } = "";
    /// <summary>作者头像 URL，任务档案本地缓存后展示。</summary>
    public string AuthorAvatar { get; set; } = "";
    public string Title { get; set; } = "";
    public string Published { get; set; } = "";
    public string FilePath { get; set; } = "";
    public DateTime DownloadedAt { get; set; }

    public string DownloadedAtText => DownloadedAt.ToString("yyyy-MM-dd HH:mm");
}
