using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using VideoDownloader.Models;

namespace VideoDownloader.Services
{
    /// <summary>
    /// 关注列表与订阅追更状态的本地持久化（对齐 Douzy following/subscriptions 的核心数据）。
    /// 存放于 %LOCALAPPDATA%\ShortVideoDownloader\following.json，原子写入避免损坏。
    /// </summary>
    public sealed class FollowingStore
    {
        private static readonly string DefaultDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ShortVideoDownloader", "following.json");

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
                }
                catch { _entries = new List<FollowingEntry>(); }
            }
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

        /// <summary>
        /// 批量合并从关注页读取到的博主；已存在的保留备注/订阅/已下载状态，
        /// 本次未出现的标记为"已取关"（Followed=false）但不删除。
        /// </summary>
        public int MergeFollowList(IEnumerable<FollowingEntry> fetched)
        {
            lock (_gate)
            {
                var now = DateTime.Now;
                var incoming = fetched.Where(f => !string.IsNullOrWhiteSpace(f.SecUid)).ToList();
                var incomingIds = new HashSet<string>(incoming.Select(f => f.SecUid), StringComparer.OrdinalIgnoreCase);
                var byUid = _entries.ToDictionary(e => e.SecUid, StringComparer.OrdinalIgnoreCase);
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
                        _entries.Add(f);
                        byUid[f.SecUid] = f;
                        added++;
                    }
                }

                foreach (var e in _entries)
                    if (!incomingIds.Contains(e.SecUid))
                        e.Followed = false;

                Save();
                return added;
            }
        }

        public void AddManual(FollowingEntry entry)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.SecUid)) return;
            lock (_gate)
            {
                if (_entries.Any(e => string.Equals(e.SecUid, entry.SecUid, StringComparison.OrdinalIgnoreCase)))
                    return;
                entry.AddedAt = DateTime.Now;
                entry.Followed = true;
                _entries.Add(entry);
                Save();
            }
        }

        public void SetSubscribed(string secUid, bool subscribed)
        {
            lock (_gate)
            {
                var e = _entries.FirstOrDefault(x => string.Equals(x.SecUid, secUid, StringComparison.OrdinalIgnoreCase));
                if (e == null) return;
                e.Subscribed = subscribed;
                e.Paused = false;
                if (subscribed) e.LastCheck = null;
                Save();
            }
        }

        public void SetPaused(string secUid, bool paused)
        {
            lock (_gate)
            {
                var e = _entries.FirstOrDefault(x => string.Equals(x.SecUid, secUid, StringComparison.OrdinalIgnoreCase));
                if (e == null) return;
                e.Paused = paused;
                Save();
            }
        }

        public void SetNote(string secUid, string note)
        {
            lock (_gate)
            {
                var e = _entries.FirstOrDefault(x => string.Equals(x.SecUid, secUid, StringComparison.OrdinalIgnoreCase));
                if (e == null) return;
                e.Note = note ?? "";
                Save();
            }
        }

        public void Delete(string secUid)
        {
            lock (_gate)
            {
                _entries.RemoveAll(x => string.Equals(x.SecUid, secUid, StringComparison.OrdinalIgnoreCase));
                Save();
            }
        }

        /// <summary>清除关注缓存：保留订阅与备注时仅清作品记录，否则整体清空。</summary>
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
        {
            if (string.IsNullOrWhiteSpace(secUid)) return;
            lock (_gate)
            {
                var e = _entries.FirstOrDefault(x => string.Equals(x.SecUid, secUid, StringComparison.OrdinalIgnoreCase));
                if (e == null)
                {
                    e = new FollowingEntry
                    {
                        SecUid = secUid,
                        Nickname = string.IsNullOrWhiteSpace(nickname) ? secUid : nickname,
                        Avatar = avatar ?? "",
                        Subscribed = true,
                        Followed = true,
                        Note = "任务档案头像追更"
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
        {
            if (string.IsNullOrWhiteSpace(secUid) || awemeIds == null) return;
            lock (_gate)
            {
                var e = _entries.FirstOrDefault(x => string.Equals(x.SecUid, secUid, StringComparison.OrdinalIgnoreCase));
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
        {
            lock (_gate)
            {
                var e = _entries.FirstOrDefault(x => string.Equals(x.SecUid, secUid, StringComparison.OrdinalIgnoreCase));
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
