using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using Newtonsoft.Json;
using VideoDownloader.Models;

namespace VideoDownloader.Services;

/// <summary>
/// 下载历史：记录已完成的视频，用于批量下载时自动跳过。
/// 以 JSON 保存在 %LOCALAPPDATA%\ShortVideoDownloader\history.json。
/// </summary>
public sealed class HistoryStore
{
    private static readonly JsonSerializerSettings JsonOptions = new()
    {
        Formatting = Formatting.Indented
    };

    private readonly string _path;
    private readonly Dictionary<string, HistoryEntry> _map = new(StringComparer.OrdinalIgnoreCase);

    public ObservableCollection<HistoryEntry> Entries { get; } = new();

    public HistoryStore()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ShortVideoDownloader");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "history.json");
        Load();
    }

    public string StoragePath => _path;

    public bool Contains(string platform, string videoId)
    {
        if (string.IsNullOrWhiteSpace(videoId))
            return false;

        return _map.ContainsKey(MakeKey(platform, videoId));
    }

    public void Add(HistoryEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Key))
            entry.Key = MakeKey(entry.Platform, entry.VideoId);

        _map[entry.Key] = entry;
        Entries.Insert(0, entry);
        Save();
    }

    /// <summary>
    /// 老版本历史只有作者昵称、没有 sec_uid。用户为头像追更绑定主页后回写历史，
    /// 之后作者档案按稳定的 sec_uid 聚合，头像追更可直接定位主页。
    /// </summary>
    public int UpdateAuthorIdentity(string authorName, string secUid, string avatar)
    {
        if (string.IsNullOrWhiteSpace(authorName) || string.IsNullOrWhiteSpace(secUid)) return 0;
        var changed = 0;
        foreach (var entry in Entries)
        {
            if (!string.Equals(entry.Author, authorName, StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.Equals(entry.AuthorSecUid, secUid, StringComparison.OrdinalIgnoreCase))
            {
                entry.AuthorSecUid = secUid;
                changed++;
            }
            if (string.IsNullOrWhiteSpace(entry.AuthorAvatar) && !string.IsNullOrWhiteSpace(avatar))
                entry.AuthorAvatar = avatar;
        }
        if (changed > 0) Save();
        return changed;
    }

    public void Clear()
    {
        _map.Clear();
        Entries.Clear();
        Save();
    }

    public void Remove(string platform, string videoId)
    {
        var key = MakeKey(platform, videoId);
        if (!_map.Remove(key))
            return;

        for (var i = Entries.Count - 1; i >= 0; i--)
        {
            if (string.Equals(Entries[i].Key, key, StringComparison.OrdinalIgnoreCase))
                Entries.RemoveAt(i);
        }

        Save();
    }

    public static string MakeKey(string platform, string videoId)
        => $"{platform}:{videoId}".ToLowerInvariant();

    private void Load()
    {
        if (!File.Exists(_path))
            return;

        try
        {
            var json = File.ReadAllText(_path);
            var list = JsonConvert.DeserializeObject<List<HistoryEntry>>(json, JsonOptions);
            if (list == null)
                return;

            foreach (var entry in list)
            {
                if (string.IsNullOrWhiteSpace(entry.Key))
                    entry.Key = MakeKey(entry.Platform, entry.VideoId);

                _map[entry.Key] = entry;
                Entries.Add(entry);
            }
        }
        catch
        {
            // 历史文件损坏时不影响启动，保留原文件供排查
            try { File.Copy(_path, _path + ".bad", overwrite: true); } catch { /* ignore */ }
        }
    }

    private void Save()
    {
        try
        {
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonConvert.SerializeObject(Entries, JsonOptions));
            VideoDownloader.Compat.FileCompat.MoveOverwrite(tmp, _path);
        }
        catch
        {
            // 历史写入失败不应中断下载
        }
    }
}
