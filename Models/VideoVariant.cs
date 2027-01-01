using System;
using System.Collections.Generic;
using System.Linq;

namespace VideoDownloader.Models;

/// <summary>抖音下发的一路视频流（不同清晰度 / 编码）。</summary>
public sealed class VideoVariant
{
    public string Gear { get; init; } = "";
    public string Url { get; init; } = "";
    /// <summary>备用地址（例如小红书 CDN 的 backupUrls），主地址失败时依次重试。</summary>
    public List<string> AltUrls { get; init; } = new List<string>();
    public long Bitrate { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public bool IsH265 { get; init; }
    public bool IsHdr { get; init; }

    /// <summary>清晰度按短边算：竖屏 1080x1920 是 1080P，1440x2560 是 1440P。</summary>
    public int ShortSide => Width > 0 && Height > 0 ? Math.Min(Width, Height) : 0;

    public string Label => ShortSide > 0
        ? ShortSide + "P" + (IsH265 ? " H.265" : "")
        : string.IsNullOrWhiteSpace(Gear) ? "默认" : Gear;
}

public static class VideoVariantPicker
{
    /// <summary>按界面上的画质选项挑一路流；挑不到就退到最接近的一路。</summary>
    public static VideoVariant? Pick(IReadOnlyList<VideoVariant> variants, string quality)
    {
        var usable = variants.Where(v => !string.IsNullOrWhiteSpace(v.Url)).ToList();
        if (usable.Count == 0)
            return null;

        var target = quality switch
        {
            "1080" => 1080,
            "720" => 720,
            "480" => 480,
            _ => 0
        };

        var pool = usable;
        if (target > 0)
        {
            var under = usable.Where(v => v.ShortSide > 0 && v.ShortSide <= target).ToList();
            if (under.Count > 0)
                pool = under;
        }

        // 先看分辨率，再优先 H.264（兼容性最好），最后看码率
        return pool
            .OrderByDescending(v => v.ShortSide)
            .ThenBy(v => v.IsH265 ? 1 : 0)
            .ThenBy(v => v.IsHdr ? 1 : 0)
            .ThenByDescending(v => v.Bitrate)
            .FirstOrDefault();
    }
}
