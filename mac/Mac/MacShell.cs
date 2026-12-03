using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace VideoDownloader.Mac
{
    /// <summary>
    /// macOS 系统交互封装（打开文件 / 打开目录 / 在访达中显示）。
    ///
    /// 全部走 /usr/bin/open，不做 Shell 字符串拼接，避免路径里的空格与引号出问题。
    /// </summary>
    public static class MacShell
    {
        /// <summary>用默认程序打开文件。</summary>
        public static bool OpenFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
            return Run("open", "\"" + path.Replace("\"", "\\\"") + "\"");
        }

        /// <summary>用访达打开目录。</summary>
        public static bool OpenFolder(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            var dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return false;
            return Run("open", "\"" + dir.Replace("\"", "\\\"") + "\"");
        }

        /// <summary>在访达中定位到指定文件（不打开它）。</summary>
        public static bool RevealInFinder(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
            return Run("open", "-R \"" + path.Replace("\"", "\\\"") + "\"");
        }

        /// <summary>把文本复制到剪贴板。</summary>
        public static void CopyToClipboard(string text)
        {
            try
            {
                // pbcopy 从 stdin 读，最省事也最安全（不用拼 -c 字符串）
                var psi = new ProcessStartInfo
                {
                    FileName = "pbcopy",
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return;
                    p.StandardInput.Write(text ?? "");
                    p.StandardInput.Close();
                    p.WaitForExit(5000);
                }
            }
            catch
            {
                // 剪贴板失败不影响主流程
            }
        }

        private static bool Run(string fileName, string arguments)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "/usr/bin/" + fileName,
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return false;
                    p.WaitForExit(8000);
                    return p.ExitCode == 0;
                }
            }
            catch
            {
                return false;
            }
        }

        /// <summary>运行时信息（用于设置页展示）。</summary>
        public static string DescribeRuntime()
        {
            try
            {
                var arch = RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
                var os = RuntimeInformation.OSDescription;
                return os + " · " + arch;
            }
            catch
            {
                return "macOS";
            }
        }
    }
}
