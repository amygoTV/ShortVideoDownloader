using System;
using System.Diagnostics;

namespace VideoDownloader.Mac
{
    /// <summary>
    /// macOS 原生文件夹选择器。
    ///
    /// Avalonia 没有内置的文件/文件夹选择器，而 Windows 端用的是 WinForms 的
    /// FolderBrowserDialog。macOS 上用 AppleScript 调系统原生选择面板，
    /// 体验与系统其它应用一致。
    ///
    /// 用户取消时返回空字符串，不抛异常。
    /// </summary>
    public static class MacFolderPicker
    {
        public static string Pick()
        {
            try
            {
                // osascript 调用 NSOpenPanel 的「选择文件夹」模式：
                //   1) 显示面板并等待用户选择
                //   2) 只允许选目录
                //   3) 用户取消时返回空串
                const string script =
                    "tell application \"System Events\"\n" +
                    "  set chosen to choose folder with prompt \"选择保存目录\"\n" +
                    "  return POSIX path of chosen\n" +
                    "end tell";

                var psi = new ProcessStartInfo
                {
                    FileName = "/usr/bin/osascript",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                psi.ArgumentList.Add("-e");
                psi.ArgumentList.Add(script);

                using var process = Process.Start(psi);
                if (process == null) return string.Empty;

                var output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();

                if (process.ExitCode != 0) return string.Empty;
                return (output ?? string.Empty).Trim();
            }
            catch
            {
                return string.Empty;
            }
        }
    }
}
