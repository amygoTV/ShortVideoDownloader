using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace VideoDownloader.Services
{
    /// <summary>
    /// 基于 Windows 原生 API 的 INI 读写（kernel32），net48 原生支持、无需第三方依赖。
    /// 配置文件：%LOCALAPPDATA%\ShortVideoDownloader\settings.ini
    /// </summary>
    public sealed class IniSettings
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetPrivateProfileString(
            string section, string key, string defaultValue,
            StringBuilder buffer, uint size, string filePath);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool WritePrivateProfileString(
            string section, string key, string value, string filePath);

        public string Path { get; }

        public IniSettings(string path)
        {
            Path = path;
            var dir = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
        }

        public string Get(string section, string key, string defaultValue = "")
        {
            var buffer = new StringBuilder(4096);
            GetPrivateProfileString(section, key, defaultValue, buffer, (uint)buffer.Capacity, Path);
            return buffer.ToString();
        }

        public void Set(string section, string key, string value)
        {
            WritePrivateProfileString(section, key, value ?? string.Empty, Path);
        }

        public int GetInt(string section, string key, int defaultValue)
            => int.TryParse(Get(section, key), out var v) ? v : defaultValue;

        public bool GetBool(string section, string key, bool defaultValue)
        {
            var raw = Get(section, key);
            return bool.TryParse(raw, out var v) ? v : defaultValue;
        }

        public DateTime GetDate(string section, string key, DateTime defaultValue)
            => DateTime.TryParse(Get(section, key), out var v) ? v : defaultValue;
    }

    /// <summary>
    /// 应用全部用户设置的强类型访问层。所有设置集中在一个 ini 文件。
    /// </summary>
    public static class AppSettings
    {
        private const string General = "General";
        private const string Appearance = "Appearance";
        private const string Window = "Window";

        public static readonly IniSettings File = new IniSettings(
            System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ShortVideoDownloader", "settings.ini"));

        // ── 外观 ──
        public static bool DarkMode
        {
            get => File.GetBool(Appearance, "DarkMode", true);
            set => File.Set(Appearance, "DarkMode", value.ToString());
        }

        // ── 下载设置 ──
        public static string SaveFolder
        {
            get => File.Get(General, "SaveFolder");
            set => File.Set(General, "SaveFolder", value);
        }

        public static string Quality
        {
            get => File.Get(General, "Quality", "best");
            set => File.Set(General, "Quality", value);
        }

        public static string CookieSource
        {
            get => File.Get(General, "CookieSource", "none");
            set => File.Set(General, "CookieSource", value);
        }

        public static string CookieFile
        {
            get => File.Get(General, "CookieFile");
            set => File.Set(General, "CookieFile", value);
        }

        public static string Keyword
        {
            get => File.Get(General, "Keyword");
            set => File.Set(General, "Keyword", value);
        }

        public static int MaxItems
        {
            get => File.GetInt(General, "MaxItems", 100);
            set => File.Set(General, "MaxItems", value.ToString());
        }

        public static bool FromEnabled
        {
            get => File.GetBool(General, "FromEnabled", false);
            set => File.Set(General, "FromEnabled", value.ToString());
        }

        public static bool ToEnabled
        {
            get => File.GetBool(General, "ToEnabled", false);
            set => File.Set(General, "ToEnabled", value.ToString());
        }

        public static DateTime FromDate
        {
            get => File.GetDate(General, "FromDate", DateTime.Today.AddMonths(-1));
            set => File.Set(General, "FromDate", value.ToString("yyyy-MM-dd"));
        }

        public static DateTime ToDate
        {
            get => File.GetDate(General, "ToDate", DateTime.Today);
            set => File.Set(General, "ToDate", value.ToString("yyyy-MM-dd"));
        }

        public static string Mode
        {
            get => File.Get(General, "Mode", "single");
            set => File.Set(General, "Mode", value);
        }

        // ── 窗口状态 ──
        public static int WindowWidth
        {
            get => File.GetInt(Window, "Width", 1140);
            set => File.Set(Window, "Width", value.ToString());
        }

        public static int WindowHeight
        {
            get => File.GetInt(Window, "Height", 860);
            set => File.Set(Window, "Height", value.ToString());
        }

        public static int WindowX
        {
            get => File.GetInt(Window, "X", -1);
            set => File.Set(Window, "X", value.ToString());
        }

        public static int WindowY
        {
            get => File.GetInt(Window, "Y", -1);
            set => File.Set(Window, "Y", value.ToString());
        }
    }
}
