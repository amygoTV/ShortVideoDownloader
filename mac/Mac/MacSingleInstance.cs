using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace VideoDownloader.Mac
{
    /// <summary>
    /// macOS 版单例实现。
    ///
    /// 与 Windows 版同构：命名 Mutex 保证同一用户会话只有一个实例；
    /// 第二个实例把启动参数写入请求文件并激活已有窗口后退出。
    ///
    /// 差异：Windows 用 user32 的 SetForegroundWindow 激活窗口；
    /// macOS 没有等价 API，这里改用 AppleScript（osascript -e 'tell app ... to activate'），
    /// 由系统负责把应用切到前台。
    /// </summary>
    public static class MacSingleInstance
    {
        // 注意：Mutex 名在 Unix 上不能含反斜杠（'\' 是 Windows 的「本地」前缀语法），
        // 否则会抛 ArgumentException。
        private const string MutexName = "ShortVideoDownloader.SingleInstance";
        private static Mutex _mutex;

        public static string RequestPath => Path.Combine(
            Platform.PlatformInfo.AppDataDir, "launch-request.txt");

        /// <summary>获取单例锁；返回 false 表示已有实例在运行。</summary>
        public static bool TryAcquire()
        {
            try
            {
                _mutex = new Mutex(true, MutexName, out var createdNew);
                return createdNew;
            }
            catch (AbandonedMutexException)
            {
                // 上一个实例异常退出，锁被遗弃：视为可获得。
                return true;
            }
        }

        /// <summary>第二实例：写入启动参数并激活已有窗口。</summary>
        public static void Forward(string[] args)
        {
            try
            {
                var dir = Path.GetDirectoryName(RequestPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllLines(RequestPath, args ?? new string[0], new UTF8Encoding(false));
            }
            catch { /* ignore */ }

            try
            {
                ActivateExistingWindow();
            }
            catch { /* ignore */ }
        }

        /// <summary>读取并删除挂起的启动请求；没有则返回 null。</summary>
        public static string[] TakePending()
        {
            try
            {
                if (!File.Exists(RequestPath)) return null;
                var args = File.ReadAllLines(RequestPath, Encoding.UTF8);
                File.Delete(RequestPath);
                return args.Length > 0 ? args : null;
            }
            catch { return null; }
        }

        /// <summary>
        /// 用 AppleScript 把已运行的应用切到前台。
        /// 失败不影响功能（用户可手动切窗口），因此吞掉异常。
        /// </summary>
        private static void ActivateExistingWindow()
        {
            var psi = new ProcessStartInfo
            {
                FileName = "/usr/bin/osascript",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add("tell application \"ShortVideoDownloader\" to activate");

            using var process = Process.Start(psi);
            process?.WaitForExit(3000);
        }
    }
}
