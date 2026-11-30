using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace VideoDownloader.Models;

public sealed class DownloadItem : INotifyPropertyChanged
{
    private string _title = "";
    private string _author = "";
    private string _status = "等待";
    private double _progress;
    private string _speed = "";
    private string _filePath = "";
    private string _error = "";
    private bool _selected = true;
    private DateTime? _published;

    public string Url { get; init; } = "";
    public string Platform { get; set; } = "";
    public string VideoId { get; set; } = "";
    public List<VideoVariant> Variants { get; set; } = new();

    public string Title
    {
        get => _title;
        set
        {
            if (Set(ref _title, value))
                OnPropertyChanged(nameof(DisplayTitle));
        }
    }

    public string Author
    {
        get => _author;
        set => Set(ref _author, value);
    }

    /// <summary>抖音作者 sec_uid；任务档案按它去重并显示头像。</summary>
    public string AuthorSecUid { get; set; } = "";

    /// <summary>抖音作者头像 URL；任务档案展示并本地缓存。</summary>
    public string AuthorAvatar { get; set; } = "";

    public DateTime? Published
    {
        get => _published;
        set
        {
            if (Set(ref _published, value))
                OnPropertyChanged(nameof(PublishedText));
        }
    }

    public string PublishedText => _published?.ToString("yyyy-MM-dd") ?? "-";

    public string Status
    {
        get => _status;
        set => Set(ref _status, value);
    }

    public double Progress
    {
        get => _progress;
        set => Set(ref _progress, value);
    }

    public string Speed
    {
        get => _speed;
        set => Set(ref _speed, value);
    }

    public string FilePath
    {
        get => _filePath;
        set => Set(ref _filePath, value);
    }

    public string Error
    {
        get => _error;
        set => Set(ref _error, value);
    }

    public bool Selected
    {
        get => _selected;
        set => Set(ref _selected, value);
    }

    public string DisplayTitle => string.IsNullOrWhiteSpace(_title) ? Url : _title;

    /// <summary>进度的文本表示，供任务中心等只读表格绑定（首页用 CellPainting 画进度条）。</summary>
    public string ProgressText => $"{_progress:0}%";

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (Equals(field, value))
            return false;

        field = value;
        OnPropertyChanged(name);
        return true;
    }

    private void OnPropertyChanged(string? name)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
