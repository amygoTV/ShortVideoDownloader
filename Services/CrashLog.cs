using System;
using System.IO;
using System.Text;

namespace VideoDownloader.Services
{
    /// <summary>
    /// 崩溃日志（v1.2.1 起）。
    ///
    /// 背景：WinForms 未处理异常只弹一个「未将对象引用设置到对象的实例」对话框，
    /// 没有堆栈、用户也看不到根因，排查只能靠猜。这里把异常类型、消息、完整堆栈
    /// 落盘到 %LOCALAPPDATA%\ShortVideoDownloader\crash.log，
    /// 同时在弹窗里给出日志路径，用户把文件发回来即可精确定位。
    /// </summary>
    public static class CrashLog
    {
        private static readonly object Gate = new object();

        public static string Directory
            => Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ShortVideoDownloader");

        public static string FilePath => Path.Combine(Directory, "crash.log");

        /// <summary>写一条崩溃记录（永不抛异常）。</summary>
        public static void Write(string source, Exception ex)
        {
            try
            {
                lock (Gate)
                {
                    System.IO.Directory.CreateDirectory(Directory);
                    var sb = new StringBuilder();
                    sb.AppendLine("==== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") +
                                  " [" + source + "] ====");
                    if (ex != null)
                    {
                        sb.AppendLine(ex.GetType().FullName + ": " + ex.Message);
                        sb.AppendLine(ex.StackTrace);
                        var inner = ex.InnerException;
                        while (inner != null)
                        {
                            sb.AppendLine("--- inner ---");
                            sb.AppendLine(inner.GetType().FullName + ": " + inner.Message);
                            sb.AppendLine(inner.StackTrace);
                            inner = inner.InnerException;
                        }
                    }
                    sb.AppendLine();
                    File.AppendAllText(FilePath, sb.ToString(), new UTF8Encoding(true));
                }
            }
            catch { /* 记日志本身不能影响主流程 */ }
        }
    }
}
