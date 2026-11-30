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
