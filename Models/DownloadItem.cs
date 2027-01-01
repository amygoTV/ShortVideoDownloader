using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using VideoDownloader.UI;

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
    /// <summary>媒体类型："video"（默认）/ "images"（图文笔记）。</summary>
    public string MediaType { get; set; } = "";
    /// <summary>图文笔记的原图地址列表（小红书图文）。</summary>
    public List<string> Images { get; set; } = new();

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
        set
        {
            if (Set(ref _status, value))
                OnPropertyChanged(nameof(StatusDisplay));
        }
    }

    /// <summary>
    /// 状态的显示文本。内部 Status 保持中文（业务逻辑与历史记录依赖它），
    /// 表格只绑定本属性，切换语言时只需通知 StatusDisplay 变化。
    /// </summary>
    public string StatusDisplay
    {
        get
        {
            var s = _status ?? "";
            if (s.StartsWith("等待（已下载过）", StringComparison.Ordinal)) return L10n.T("status.waitingDownloaded");
            if (s.StartsWith("跳过(已下载)", StringComparison.Ordinal)) return L10n.T("status.skippedDownloaded");
            if (s.StartsWith("跳过(筛选)", StringComparison.Ordinal)) return L10n.T("status.skippedFilter");
            if (s.StartsWith("信息读取失败", StringComparison.Ordinal)) return L10n.T("status.infoFailed");
            if (s.StartsWith("未解析", StringComparison.Ordinal)) return L10n.T("status.unparsed");
            if (s.StartsWith("下载中", StringComparison.Ordinal)) return L10n.T("status.downloading");
            if (s.StartsWith("等待", StringComparison.Ordinal)) return L10n.T("status.waiting");
            if (s.IndexOf("取消", StringComparison.Ordinal) >= 0) return L10n.T("status.cancelled");
            if (s.IndexOf("失败", StringComparison.Ordinal) >= 0 || s.IndexOf("错误", StringComparison.Ordinal) >= 0)
                return L10n.T("status.failed");
            if (s.IndexOf("完成", StringComparison.Ordinal) >= 0 || s.IndexOf("成功", StringComparison.Ordinal) >= 0)
                return L10n.T("status.completed");
            return s;
        }
    }

    /// <summary>语言切换后通知绑定表格重绘状态列。</summary>
    public void RaiseStatusLocalizationChanged() => OnPropertyChanged(nameof(StatusDisplay));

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
