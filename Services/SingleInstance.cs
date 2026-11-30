using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace VideoDownloader.Services
{
    /// <summary>
    /// 应用单例运行：同用户会话内只允许一个进程。
    /// 第二个实例把启动参数写入请求文件、激活已有窗口后立即退出；
    /// 主框架的定时器读取请求文件并交给 UiMainForm 处理（例如把分享链接入队）。
    /// 命令行自检（--xxx）不参与单例，便于并行跑测试。
    /// </summary>
    public static class SingleInstance
    {
        private const string MutexName = @"Local\ShortVideoDownloader.SingleInstance";
        private static Mutex _mutex;

        public static string RequestPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ShortVideoDownloader", "launch-request.txt");

        /// <summary>获取单例锁；返回 false 表示已有实例在运行。</summary>
        public static bool TryAcquire()
        {
            _mutex = new Mutex(true, MutexName, out var createdNew);
            return createdNew;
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
                var self = Process.GetCurrentProcess().Id;
                foreach (var p in Process.GetProcessesByName("VideoDownloader"))
                {
                    if (p.Id == self || p.MainWindowHandle == IntPtr.Zero) continue;
                    SetForegroundWindow(p.MainWindowHandle);
                    break;
                }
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

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);
    }
}
