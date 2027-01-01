using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using VideoDownloader.Models;
using VideoDownloader.Platform;

namespace VideoDownloader.Services
{
    /// <summary>
    /// 关注列表与订阅追更状态的本地持久化（对齐 Douzy following/subscriptions 的核心数据）。
    /// 存放于 %LOCALAPPDATA%\ShortVideoDownloader\following.json，原子写入避免损坏。
    ///
    /// 多平台：唯一键 = Platform + SecUid（抖音 sec_uid / 小红书 user id / B 站 mid）。
    /// 合并某一平台的关注列表时，只在该平台内部比较 / 标记取关，绝不影响其它平台。
    /// 旧版 following.json 没有 platform 字段，读取时统一按 douyin 兼容。
    /// </summary>
    public sealed class FollowingStore
    {
        private static readonly string DefaultDataPath = Path.Combine(PlatformInfo.AppDataDir, "following.json");

        private readonly string _dataPath;
        private readonly object _gate = new object();
        private List<FollowingEntry> _entries = new List<FollowingEntry>();

        public FollowingStore() : this(DefaultDataPath) { }

        /// <summary>允许注入数据路径，供自检使用隔离的临时文件，不污染用户数据。</summary>
        public FollowingStore(string dataPath)
        {
            _dataPath = string.IsNullOrWhiteSpace(dataPath) ? DefaultDataPath : dataPath;
        }

        public IReadOnlyList<FollowingEntry> Entries
        {
            get { lock (_gate) return _entries.ToList().AsReadOnly(); }
        }

        public void Load()
        {
            lock (_gate)
            {
                try
                {
                    if (!File.Exists(_dataPath)) { _entries = new List<FollowingEntry>(); return; }
                    var json = File.ReadAllText(_dataPath);
                    var list = JsonConvert.DeserializeObject<List<FollowingEntry>>(json);
                    _entries = list ?? new List<FollowingEntry>();
                    foreach (var e in _entries) Normalize(e);
                }
                catch { _entries = new List<FollowingEntry>(); }
            }
        }

        private static void Normalize(FollowingEntry e)
        {
            if (e == null) return;
            e.Platform = FollowingPlatform.Normalize(e.Platform);
            if (e.DownloadedIds == null)
                e.DownloadedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        private static bool Same(FollowingEntry e, string platform, string secUid)
            => string.Equals(FollowingPlatform.Normalize(e.Platform), platform, StringComparison.OrdinalIgnoreCase)
               && string.Equals(e.SecUid, secUid, StringComparison.OrdinalIgnoreCase);

        private FollowingEntry FindLocked(string platform, string secUid)
        {
            var p = FollowingPlatform.Normalize(platform);
            return _entries.FirstOrDefault(x => Same(x, p, secUid));
        }

        private void Save()
        {
            lock (_gate)
            {
                try
                {
                    var dir = Path.GetDirectoryName(_dataPath);
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    var tmp = _dataPath + ".tmp";
                    File.WriteAllText(tmp,
                        JsonConvert.SerializeObject(_entries, Formatting.Indented),
                        new System.Text.UTF8Encoding(false));
                    if (File.Exists(_dataPath)) File.Delete(_dataPath);
                    File.Move(tmp, _dataPath);
                }
                catch { /* 忽略持久化错误，不让 UI 崩溃 */ }
            }
        }

        /// <summary>旧签名：按抖音平台合并（兼容历史调用与自检）。</summary>
        public int MergeFollowList(IEnumerable<FollowingEntry> fetched)
            => MergeFollowList(FollowingPlatform.Douyin, fetched, true);

        /// <summary>
        /// 批量合并某一平台从关注页读取到的博主；已存在的保留备注/订阅/已下载状态。
        /// markMissing=true 时，该平台本次未出现的标记为"已取关"（Followed=false）但不删除；
        /// 结果不完整（例如接口只抓到部分页）时传 false，避免把其余博主误标取关。
        /// 其它平台的条目完全不受影响。
        /// </summary>
        public int MergeFollowList(string platform, IEnumerable<FollowingEntry> fetched, bool markMissing = true)
        {
            var p = FollowingPlatform.Normalize(platform);
            lock (_gate)
            {
                var now = DateTime.Now;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var incoming = new List<FollowingEntry>();
                foreach (var f in fetched ?? Enumerable.Empty<FollowingEntry>())
                {
                    if (f == null || string.IsNullOrWhiteSpace(f.SecUid)) continue;
                    if (!seen.Add(f.SecUid)) continue;
                    f.Platform = p;
                    incoming.Add(f);
                }

                var byUid = _entries
                    .Where(e => string.Equals(FollowingPlatform.Normalize(e.Platform), p, StringComparison.OrdinalIgnoreCase))
                    .GroupBy(e => e.SecUid, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
                var added = 0;

                foreach (var f in incoming)
                {
                    FollowingEntry existing;
                    if (byUid.TryGetValue(f.SecUid, out existing))
                    {
                        existing.UniqueId = f.UniqueId;
                        existing.Nickname = f.Nickname;
                        existing.Avatar = f.Avatar;
                        existing.Followed = true;
                    }
                    else
                    {
                        f.Followed = true;
                        f.AddedAt = now;
                        Normalize(f);
                        _entries.Add(f);
                        byUid[f.SecUid] = f;
                        added++;
                    }
                }

                if (markMissing)
                {
                    foreach (var e in _entries)
                        if (string.Equals(FollowingPlatform.Normalize(e.Platform), p, StringComparison.OrdinalIgnoreCase) &&
                            !seen.Contains(e.SecUid))
                            e.Followed = false;
                }

                Save();
                return added;
            }
        }

        public void AddManual(FollowingEntry entry)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.SecUid)) return;
            lock (_gate)
            {
                Normalize(entry);
                if (_entries.Any(e => Same(e, entry.Platform, entry.SecUid)))
                    return;
                entry.AddedAt = DateTime.Now;
                entry.Followed = true;
                _entries.Add(entry);
                Save();
            }
        }

        public void SetSubscribed(string secUid, bool subscribed)
            => SetSubscribed(FollowingPlatform.Douyin, secUid, subscribed);

        public void SetSubscribed(string platform, string secUid, bool subscribed)
        {
            lock (_gate)
            {
                var e = FindLocked(platform, secUid);
                if (e == null) return;
                e.Subscribed = subscribed;
                e.Paused = false;
                if (subscribed) e.LastCheck = null;
                Save();
            }
        }

        public void SetPaused(string secUid, bool paused)
            => SetPaused(FollowingPlatform.Douyin, secUid, paused);

        public void SetPaused(string platform, string secUid, bool paused)
        {
            lock (_gate)
            {
                var e = FindLocked(platform, secUid);
                if (e == null) return;
                e.Paused = paused;
                Save();
            }
        }

        public void SetNote(string secUid, string note)
            => SetNote(FollowingPlatform.Douyin, secUid, note);

        public void SetNote(string platform, string secUid, string note)
        {
            lock (_gate)
            {
                var e = FindLocked(platform, secUid);
                if (e == null) return;
                e.Note = note ?? "";
                Save();
            }
        }

        public void Delete(string secUid)
            => Delete(FollowingPlatform.Douyin, secUid);

        public void Delete(string platform, string secUid)
        {
            lock (_gate)
            {
                var p = FollowingPlatform.Normalize(platform);
                _entries.RemoveAll(x => Same(x, p, secUid));
                Save();
            }
        }

        /// <summary>清除关注缓存：保留订阅与备注时仅清作品记录，否则整体清空（所有平台）。</summary>
        public void ClearCache(bool keepNotes)
        {
            lock (_gate)
            {
                if (keepNotes)
                {
                    foreach (var e in _entries)
                    {
                        e.DownloadedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        e.LastAwemeId = "";
                        e.LastCheck = null;
                    }
                }
                else
                {
                    _entries = new List<FollowingEntry>();
                }
                Save();
            }
        }

        /// <summary>
        /// 从"任务档案"点击作者头像时调用：确保该作者存在且订阅开启，
        /// 并用已下载历史作为初值，避免把已经下载过的作品当成新增追更。
        /// </summary>
        public void EnsureSubscribedFromArchive(string secUid, string nickname, string avatar)
            => EnsureSubscribedFromArchive(FollowingPlatform.Douyin, secUid, nickname, avatar, "任务档案头像追更");

        public void EnsureSubscribedFromArchive(string platform, string secUid, string nickname, string avatar, string note = null)
        {
            if (string.IsNullOrWhiteSpace(secUid)) return;
            var p = FollowingPlatform.Normalize(platform);
            lock (_gate)
            {
                var e = FindLocked(p, secUid);
                if (e == null)
                {
                    e = new FollowingEntry
                    {
                        Platform = p,
                        SecUid = secUid,
                        Nickname = string.IsNullOrWhiteSpace(nickname) ? secUid : nickname,
                        Avatar = avatar ?? "",
                        Subscribed = true,
                        Followed = true,
                        Note = note ?? ""
                    };
                    e.AddedAt = DateTime.Now;
                    _entries.Add(e);
                }
                else
                {
                    e.Subscribed = true;
                    e.Paused = false;
                    e.Followed = true;
                    if (string.IsNullOrWhiteSpace(e.Avatar) && !string.IsNullOrWhiteSpace(avatar))
                        e.Avatar = avatar;
                }
                Save();
            }
        }

        /// <summary>
        /// 把已下载历史中的作品 ID 作为"已追更"初值写入（不更新 LastCheck），
        /// 这样首次从头像追更时不会把历史作品重复加入队列。
        /// </summary>
        public void SeedDownloadedIds(string secUid, IEnumerable<string> awemeIds)
            => SeedDownloadedIds(FollowingPlatform.Douyin, secUid, awemeIds);

        public void SeedDownloadedIds(string platform, string secUid, IEnumerable<string> awemeIds)
        {
            if (string.IsNullOrWhiteSpace(secUid) || awemeIds == null) return;
            lock (_gate)
            {
                var e = FindLocked(platform, secUid);
                if (e == null) return;
                var changed = false;
                foreach (var id in awemeIds)
                {
                    if (string.IsNullOrWhiteSpace(id)) continue;
                    if (e.DownloadedIds.Add(id)) changed = true;
                }
                if (changed) Save();
            }
        }

        /// <summary>记录某博主已追更到的作品，返回其中真正新增（此前未记录）的 ID。</summary>
        public List<string> MarkAwemes(string secUid, IEnumerable<string> awemeIds)
            => MarkAwemes(FollowingPlatform.Douyin, secUid, awemeIds);

        public List<string> MarkAwemes(string platform, string secUid, IEnumerable<string> awemeIds)
        {
            lock (_gate)
            {
                var e = FindLocked(platform, secUid);
                var fresh = new List<string>();
                if (e == null) return fresh;
                foreach (var id in awemeIds)
                {
                    if (string.IsNullOrWhiteSpace(id)) continue;
                    if (e.DownloadedIds.Add(id)) fresh.Add(id);
                }
                e.LastCheck = DateTime.Now;
                Save();
                return fresh;
            }
        }
    }
}
