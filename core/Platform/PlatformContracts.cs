using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace VideoDownloader.Platform
{
    /// <summary>
    /// 跨平台设置存取契约。
    ///
    /// Windows 版用 kernel32 的 INI 原生 API（见 Windows 实现）；
    /// macOS 没有 INI，改用纯托管的键值文件，行为对上层完全一致。
    /// </summary>
    public interface ISettingsStore
    {
        string Get(string section, string key, string defaultValue = "");
        void Set(string section, string key, string value);
        int GetInt(string section, string key, int defaultValue);
        bool GetBool(string section, string key, bool defaultValue);
        DateTime GetDate(string section, string key, DateTime defaultValue);
    }

    /// <summary>
    /// 浏览器会话契约：登录、导出 Cookie、回灌 Cookie。
    ///
    /// Windows 版基于 WebView2（Services/BrowserSession.cs）；
    /// macOS 版基于 WebKit（WKWebView）。
    /// 核心层只依赖这个接口，不感知具体浏览器内核。
    /// </summary>
    public interface IBrowserSession
    {
        /// <summary>登录成功后导出该平台 Cookie 到 cookies/{key}-cookies.txt。</summary>
        Task ExportCookiesAsync(string platformKey, IEnumerable<string> extraDomains = null);

        /// <summary>从全局 Cookie 罐回灌缺失的 Cookie。</summary>
        Task<int> RestoreMissingAsync(IEnumerable<string> domains);

        /// <summary>清除指定平台的 Cookie。</summary>
        Task ClearPlatformAsync(string platformKey);

        /// <summary>标记某平台已登录。</summary>
        void MarkLoggedIn(string platformKey);

        /// <summary>某平台当前是否已登录。</summary>
        bool IsLoggedIn(string platformKey);
    }

    /// <summary>
    /// 单例（只允许一个实例运行）契约。
    /// Windows 版用命名 Mutex + user32 激活窗口；macOS 用命名 Mutex + AppleScript 激活。
    /// </summary>
    public interface ISingleInstance
    {
        /// <summary>获取单例锁；返回 false 表示已有实例在运行。</summary>
        bool TryAcquire();

        /// <summary>第二实例：把参数转交已有实例并激活其窗口。</summary>
        void Forward(string[] args);

        /// <summary>读取并删除挂起的启动请求；没有则返回 null。</summary>
        string[] TakePending();
    }

    /// <summary>
    /// 平台信息：路径分隔符、可执行文件后缀、默认数据目录。
    /// </summary>
    public static class PlatformInfo
    {
        /// <summary>当前是否为 Windows。</summary>
        public static bool IsWindows
        {
            get
            {
#if NET8_0_OR_GREATER
                return OperatingSystem.IsWindows();
#else
                return true;
#endif
            }
        }

        /// <summary>可执行文件后缀：Windows 是 .exe，macOS 无后缀。</summary>
        public static string ExeSuffix => IsWindows ? ".exe" : string.Empty;

        /// <summary>当前是否为 macOS。</summary>
        public static bool IsMacOS
        {
            get
            {
#if NET8_0_OR_GREATER
                return OperatingSystem.IsMacOS();
#else
                return false;
#endif
            }
        }

        /// <summary>macOS 是否为 Apple Silicon（arm64）。影响 ffmpeg 等二进制包的架构选择。</summary>
        public static bool IsMacArm64
        {
            get
            {
#if NET8_0_OR_GREATER
                return OperatingSystem.IsMacOS() && System.Runtime.InteropServices.RuntimeInformation
                    .ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64;
#else
                return false;
#endif
            }
        }

        /// <summary>
        /// 用户数据根目录。
        /// Windows: %LOCALAPPDATA%\ShortVideoDownloader
        /// macOS:   ~/Library/Application Support/ShortVideoDownloader
        /// </summary>
        public static string AppDataDir
        {
            get
            {
                if (IsWindows)
                {
                    return System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "ShortVideoDownloader");
                }

                return System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "Library", "Application Support", "ShortVideoDownloader");
            }
        }
    }
}
