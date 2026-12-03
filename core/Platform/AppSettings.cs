using System;
using System.IO;
using VideoDownloader.Platform;

namespace VideoDownloader.Services
{
    /// <summary>
    /// 应用全部用户设置的强类型访问层。所有设置集中在一个 ini 文件。
    ///
    /// 存储后端由平台注入：
    ///   Windows → Services/IniSettings.cs 的 kernel32 原生 INI（行为与历史版本一致）
    ///   macOS   → Platform/PortableIniStore 的纯托管 INI（文件格式完全相同）
    ///
    /// 未注入时回退到纯托管实现，保证任何宿主都能正常读写设置。
    /// </summary>
    public static class AppSettings
    {
        private const string General = "General";
        private const string Appearance = "Appearance";
        private const string Window = "Window";

        private static ISettingsStore _file;

        /// <summary>
        /// 设置文件存储后端。
        /// </summary>
        /// <remarks>
        /// 静态构造先落回退实现（纯托管），再由各平台在启动时通过
        /// <see cref="UseStore"/> 换成原生实现，避免静态初始化顺序问题。
        /// </remarks>
        public static ISettingsStore File
        {
            get
            {
                if (_file == null)
                {
                    _file = new PortableIniStore(DefaultSettingsPath);
                }
                return _file;
            }
            set { _file = value ?? new PortableIniStore(DefaultSettingsPath); }
        }

        /// <summary>注入平台存储后端。必须在任何读取设置之前调用。</summary>
        public static void UseStore(ISettingsStore store) => File = store;

        /// <summary>设置文件默认路径（Windows: %LOCALAPPDATA%；macOS: ~/Library/Application Support）。</summary>
        public static string DefaultSettingsPath => Path.Combine(
            PlatformInfo.AppDataDir, "settings.ini");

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
