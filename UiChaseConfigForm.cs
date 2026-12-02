using System;
using System.Drawing;
using System.Windows.Forms;
using VideoDownloader.UI;

namespace VideoDownloader;

/// <summary>增量追更的本次配置：读取条数上限（0=不限）与下载画质。</summary>
public sealed class ChaseConfig
{
    public int Limit { get; init; }
    public string Quality { get; init; } = "best";
}

/// <summary>
/// 提交增量更新前的轻量配置弹层：先选任务数量与画质，再开始后台读取主页。
/// 与原型一致：5 / 10 / 20 / 50 / 100 / 全部；原画 / 1280 / 1080 / 720。
/// </summary>
public sealed class UiChaseConfigForm : Form
{
    private readonly ThemedCombo _count = new ThemedCombo();
    private readonly ThemedCombo _quality = new ThemedCombo();

    public ChaseConfig Result => new ChaseConfig
    {
        Limit = int.TryParse(_count.SelectedTag, out var n) ? n : 0,
        Quality = string.IsNullOrWhiteSpace(_quality.SelectedTag) ? "best" : _quality.SelectedTag
    };

    public UiChaseConfigForm(string author)
    {
        Text = L10n.T("chase.title");
        ClientSize = new Size(460, 286);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Bg;
        Font = Theme.FontUi;

        var title = new Label
        {
            Location = new Point(20, 16), Size = new Size(420, 26),
            Text = string.Format(L10n.T("chase.author"), author),
            ForeColor = Theme.Text,
            Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontTitle, FontStyle.Bold)
        };
        var hint = new Label
        {
            Location = new Point(20, 46), Size = new Size(420, 34),
            Text = L10n.T("chase.hint"), ForeColor = Theme.TextMuted,
            Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontSmall)
        };
        var countLabel = new Label
        {
            Location = new Point(20, 96), Size = new Size(90, 24),
            Text = L10n.T("chase.count"), ForeColor = Theme.Text,
            Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontBody)
        };
        var qualityLabel = new Label
        {
            Location = new Point(20, 146), Size = new Size(90, 24),
            Text = L10n.T("chase.quality"), ForeColor = Theme.Text,
            Font = new Font("Microsoft YaHei UI", Theme.Metrics.FontBody)
        };

        _count.Location = new Point(116, 92);
        _count.Size = new Size(324, Theme.Metrics.ControlHeight);
        _count.SetOptions(new[]
        {
            new ComboOption("5", "5"), new ComboOption("10", "10"),
            new ComboOption("20", "20"), new ComboOption("50", "50"),
            new ComboOption("100", "100"), new ComboOption(L10n.T("chase.all"), "0")
        }, "20");

        _quality.Location = new Point(116, 142);
        _quality.Size = new Size(324, Theme.Metrics.ControlHeight);
        _quality.SetOptions(new[]
        {
            new ComboOption(L10n.T("chase.q.origin"), "best"),
            new ComboOption("1280P", "1280"), new ComboOption("1080P", "1080"),
            new ComboOption("720P", "720")
        }, "best");

        var ok = FlatButton.Primary(L10n.T("btn.ok"), "check");
        ok.Location = new Point(320, 236);
        ok.Size = new Size(120, 32);
        ok.DialogResult = System.Windows.Forms.DialogResult.OK;
        var cancel = FlatButton.Secondary(L10n.T("btn.cancel"), "cancel");
        cancel.Location = new Point(188, 236);
        cancel.Size = new Size(120, 32);
        cancel.DialogResult = System.Windows.Forms.DialogResult.Cancel;

        Controls.AddRange(new Control[]
        {
            title, hint, countLabel, qualityLabel, _count, _quality, ok, cancel
        });
        AcceptButton = ok;
        CancelButton = cancel;
    }
}
