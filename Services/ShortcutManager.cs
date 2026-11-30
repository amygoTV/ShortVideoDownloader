using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace VideoDownloader.Services
{
    /// <summary>
    /// 快捷键定义与解析。
    ///
    /// 设计取舍：Douzy 用 Electron 的全局系统热键（Ctrl+Shift+V 读剪贴板）。
    /// WinForms 里注册系统级热键需要 RegisterHotKey P/Invoke，容易与系统/其他软件冲突，
    /// 且用户切走窗口后仍触发会造成误操作。这里采用「窗口级快捷键」（Focus 时生效），
    /// 覆盖绝大多数实际使用场景，且零冲突、无需管理员权限。
    /// </summary>
    public static class Shortcuts
    {
        /// <summary>动作 → 默认快捷键（WinForms Keys 组合）。</summary>
        public static readonly Dictionary<string, Keys> Defaults = new Dictionary<string, Keys>
        {
            { "paste",    Keys.Control | Keys.Shift | Keys.V }, // 从剪贴板添加链接（对齐 Douzy）
            { "start",    Keys.Control | Keys.Enter },           // 开始下载
            { "cancel",   Keys.Escape },                          // 取消当前任务
            { "theme",    Keys.Control | Keys.Shift | Keys.D },   // 切换明暗主题
            { "language", Keys.Control | Keys.Shift | Keys.L },   // 切换语言
            { "folder",   Keys.Control | Keys.Shift | Keys.O },   // 打开保存目录
        };

        /// <summary>动作的本地化说明键（对应 L10n 的键名）。</summary>
        public static readonly string[] Order =
            { "paste", "start", "cancel", "theme", "language", "folder" };

        /// <summary>把 Keys 组合格式化成可读文本，如 "Ctrl+Shift+V"。</summary>
        public static string Format(Keys keys)
        {
            var parts = new List<string>();
            if ((keys & Keys.Control) != 0) parts.Add("Ctrl");
            if ((keys & Keys.Alt) != 0) parts.Add("Alt");
            if ((keys & Keys.Shift) != 0) parts.Add("Shift");
            var key = keys & Keys.KeyCode;
            if (key == Keys.Enter) parts.Add("Enter");
            else if (key == Keys.Escape) parts.Add("Esc");
            else parts.Add(key.ToString());
            return string.Join("+", parts);
        }

        /// <summary>从 ini 读取自定义快捷键；无配置则用默认值。</summary>
        public static Keys Load(string action)
        {
            var raw = AppSettings.File.Get("Shortcuts", action, "");
            if (string.IsNullOrWhiteSpace(raw)) return Defaults[action];
            return Parse(raw, Defaults[action]);
        }

        /// <summary>保存自定义快捷键。</summary>
        public static void Save(string action, Keys keys)
            => AppSettings.File.Set("Shortcuts", action, keys.ToString());

        /// <summary>解析 "Control+Shift+V" 形式的字符串。</summary>
        public static Keys Parse(string text, Keys fallback)
        {
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            var keys = Keys.None;
            foreach (var part in text.Split('+'))
            {
                var p = part.Trim();
                if (p.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                    p.Equals("Control", StringComparison.OrdinalIgnoreCase)) keys |= Keys.Control;
                else if (p.Equals("Alt", StringComparison.OrdinalIgnoreCase)) keys |= Keys.Alt;
                else if (p.Equals("Shift", StringComparison.OrdinalIgnoreCase)) keys |= Keys.Shift;
                else if (Enum.TryParse(p, true, out Keys k)) keys |= k;
                else return fallback;
            }
            return keys == Keys.None ? fallback : keys;
        }
    }
}
