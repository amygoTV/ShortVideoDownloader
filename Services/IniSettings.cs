using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using VideoDownloader.Platform;

namespace VideoDownloader.Services
{
    /// <summary>
    /// 基于 Windows 原生 API 的 INI 读写（kernel32），net48 原生支持、无需第三方依赖。
    /// 配置文件：%LOCALAPPDATA%\ShortVideoDownloader\settings.ini
    ///
    /// 实现 ISettingsStore：Windows 版用原生 INI，macOS 版用纯托管实现，
    /// 核心层通过 AppSettings.File 访问，不感知具体后端。
    /// </summary>
    public sealed class IniSettings : ISettingsStore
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

}
