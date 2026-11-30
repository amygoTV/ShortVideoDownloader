using System;
using System.Drawing;
using System.Windows.Forms;
using VideoDownloader.Services;
using VideoDownloader.UI;

namespace VideoDownloader;

/// <summary>
/// 后台任务实时日志窗口（MDI 子窗体）。
/// 列表读取不再弹出浏览器窗口：抓取过程逐行推送到这里，用户可随时最小化/切换。
/// </summary>
public sealed class UiLiveLogForm : Form
{
    private readonly ThemedLog _log;
    private readonly Label _status;
    private readonly FlatButton _stopButton, _clearButton, _closeButton;
    private readonly Action _stop;
    private int _lines;

    public UiLiveLogForm(string title, Action stopAction = null)
    {
        _stop = stopAction;
        Text = title + " · 实时日志";
        ClientSize = new Size(900, 620);
        MinimumSize = new Size(640, 420);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg;
        Font = Theme.FontUi;
        Icon = AppIcons.MakeIcon();

        var header = new Label
        {
            Dock = DockStyle.Top, Height = 46,
            Text = "  " + title + "  ·  后台读取中，抓取数据会实时显示在这里",
            ForeColor = Theme.AccentText, BackColor = Theme.Elevated,
            Padding = new Padding(14, 13, 0, 0)
        };

        _log = new ThemedLog { Dock = DockStyle.Fill };

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Theme.Surface, Padding = new Padding(10) };
        _status = new Label
        {
            Dock = DockStyle.Left, Width = 420, Text = "  已接收 0 行",
            ForeColor = Theme.TextMuted, Padding = new Padding(6, 15, 0, 0)
        };
        _stopButton = FlatButton.Secondary("停止读取", "stop");
        _stopButton.Width = 110; _stopButton.Dock = DockStyle.Right;
        _stopButton.Enabled = stopAction != null;
        _stopButton.Click += (_, _) => { _stop?.Invoke(); Append("[系统] 已发送停止指令。"); };
        _clearButton = FlatButton.Secondary("清空", "clear");
        _clearButton.Width = 88; _clearButton.Dock = DockStyle.Right;
        _clearButton.Click += (_, _) => { _log.Clear(); _lines = 0; UpdateStatus(); };
        _closeButton = FlatButton.Primary("关闭", "check");
        _closeButton.Width = 88; _closeButton.Dock = DockStyle.Right;
        _closeButton.Click += (_, _) => Close();
        bottom.Controls.Add(_status);
        bottom.Controls.Add(_closeButton);
        bottom.Controls.Add(_clearButton);
        bottom.Controls.Add(_stopButton);

        Controls.Add(_log);
        Controls.Add(bottom);
        Controls.Add(header);
    }

    /// <summary>线程安全地追加一行日志并自动滚到底部。</summary>
    public void Append(string line)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(new Action<string>(Append), line); return; }
        _log.AppendLine(line);
        _lines++;
        UpdateStatus();
    }

    /// <summary>读取结束后把停止按钮置灰，状态栏给出最终提示。</summary>
    public void MarkFinished(string summary)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(new Action<string>(MarkFinished), summary); return; }
        _stopButton.Enabled = false;
        _status.Text = "  已完成 · " + summary;
    }

    private void UpdateStatus()
    {
        if (_status == null) return;
        _status.Text = $"  已接收 {_lines} 行" + (_stopButton != null && !_stopButton.Enabled ? "  ·  读取已结束" : "");
    }
}
