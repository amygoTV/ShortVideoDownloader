using System;
using System.Collections.Generic;

namespace VideoDownloader.Models
{
    /// <summary>
    /// 抖音关注列表中的一个博主，同时承载"订阅追更"的本地状态。
    /// 语义对齐 Douzy following/subscriptions：sec_uid 是稳定标识，
    /// DownloadedIds 记录该博主已加入过队列的作品，用于增量追更排重。
    /// </summary>
    public sealed class FollowingEntry
    {
        public string SecUid { get; set; } = "";
        public string UniqueId { get; set; } = "";      // 抖音号
        public string Nickname { get; set; } = "";
        public string Avatar { get; set; } = "";

        public string Note { get; set; } = "";          // 用户备注
        public bool Subscribed { get; set; }            // 是否开启追更
        public bool Paused { get; set; }                // 暂停追更（保留订阅）
        public bool Followed { get; set; } = true;      // 当前是否仍在关注列表

        public DateTime AddedAt { get; set; } = DateTime.Now;
        public DateTime? LastCheck { get; set; }
        public string LastAwemeId { get; set; } = "";   // 最近一次检查到的最新作品

        public HashSet<string> DownloadedIds { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public string ProfileUrl => string.IsNullOrWhiteSpace(SecUid)
            ? "" : "https://www.douyin.com/user/" + SecUid;

        public string DisplayName => string.IsNullOrWhiteSpace(UniqueId)
            ? Nickname : $"{Nickname} (@{UniqueId})";

        // 供 DataGridView 绑定的只读显示列（值在 CellFormatting 中填充）
        public string LastCheckText => LastCheck.HasValue ? LastCheck.Value.ToString("yyyy-MM-dd HH:mm") : "未检查";
        public int DownloadedCount => DownloadedIds?.Count ?? 0;
    }
}
