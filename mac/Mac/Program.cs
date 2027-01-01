using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;
using VideoDownloader.Mac.Views;
using VideoDownloader.Models;
using VideoDownloader.Platform;
using VideoDownloader.Services;
using VideoDownloader.UI;

namespace VideoDownloader.Mac
{
    /// <summary>
    /// macOS 版应用入口。
    ///
    /// 与 Windows 版同构：命令行自检绕过单例、单例冲突时转发参数并退出、
    /// 崩溃日志统一落盘。
    /// </summary>
    public class App : Application
    {
        public override void Initialize() => AvaloniaXamlLoader.Load(this);

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                // 设置存储后端：macOS 用纯托管 INI（文件格式与 Windows 的 kernel32 INI 一致）
                AppSettings.UseStore(new PortableIniStore(AppSettings.DefaultSettingsPath));

                MacTheme.IsDark = AppSettings.DarkMode;

                var args = desktop.Args ?? Array.Empty<string>();
                var commandMode = args.Length > 0 && args[0].StartsWith("--", StringComparison.Ordinal);

                // 命令行自检不参与单例，避免并行跑测试互相抢占
                if (!commandMode && !MacSingleInstance.TryAcquire())
                {
                    MacSingleInstance.Forward(args);
                    desktop.Shutdown();
                    return;
                }

                desktop.MainWindow = new MainWindow();
                desktop.ShutdownRequested += (_, _) => OnShutdown();

                // 第二个实例转交的启动参数（例如分享链接）
                desktop.Startup += (_, _) => { };
            }

            base.OnFrameworkInitializationCompleted();
        }

        private void OnShutdown()
        {
            try
            {
                var pending = MacSingleInstance.TakePending();
                // 无需额外处理：参数已在启动时读取
            }
            catch { /* ignore */ }
        }
    }

    /// <summary>
    /// macOS 版的命令行自检入口。
    ///
    /// 与 Windows 版的 --xxx 自检对应，供 GitHub Actions 的 macos runner 实机验证：
    /// 构建产物是否真能启动、版本号是否正确、下载链路是否通。
    /// </summary>
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                if (args.Length >= 1 && args[0].Equals("--version", StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine(AppVersion.Describe());
                    try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "svd-mac-version.log"), AppVersion.Describe()); }
                    catch { /* ignore */ }
                    return 0;
                }

                if (args.Length >= 1 && args[0].Equals("--selftest", StringComparison.OrdinalIgnoreCase))
                {
                    return RunSelfTest(args);
                }

                if (args.Length >= 1 && args[0].Equals("--gui-selftest", StringComparison.OrdinalIgnoreCase))
                {
                    return RunGuiSelfTest();
                }

                if (args.Length >= 1 && args[0].Equals("--prepare-tools", StringComparison.OrdinalIgnoreCase))
                {
                    return PrepareTools().GetAwaiter().GetResult();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("FAIL " + ex);
                return 1;
            }

            // 图形模式
            try
            {
                return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            }
            catch (Exception ex)
            {
                CrashLog.Write("启动", ex);
                Console.WriteLine("FAIL " + ex);
                return 1;
            }
        }

        public static AppBuilder BuildAvaloniaApp()
            => AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .WithInterFont()
                .LogToTrace();

        /// <summary>
        /// 冒烟自检：验证核心能力在 macOS 上真的可用（不依赖图形界面）。
        /// </summary>
        private static int RunSelfTest(string[] args)
        {
            var failures = new List<string>();
            void Write(string s) => Console.WriteLine(s);

            // 同一份自检既在 Windows 交叉编译环境跑，也在 macOS runner 真机跑，
            // 所以断言参照当前真实 OS，而不是写死 "macOS"。
            var onWindows = OperatingSystem.IsWindows();
            var onMacOS = OperatingSystem.IsMacOS();
            Write("RESULT platform=" + (onWindows ? "Windows" : onMacOS ? "macOS" : "other")
                  + " arch=" + System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture);

            // 1) 平台信息（与实际 OS 对照）
            if (PlatformInfo.IsWindows != onWindows)
                failures.Add("PlatformInfo.IsWindows=" + PlatformInfo.IsWindows + " 实际=" + onWindows);
            if (PlatformInfo.IsMacOS != onMacOS)
                failures.Add("PlatformInfo.IsMacOS=" + PlatformInfo.IsMacOS + " 实际=" + onMacOS);
            var expectedSuffix = onWindows ? ".exe" : string.Empty;
            if (PlatformInfo.ExeSuffix != expectedSuffix)
                failures.Add("ExeSuffix 应为 " + expectedSuffix + "，实际=" + PlatformInfo.ExeSuffix);

            // 2) 设置读写往返
            try
            {
                var store = new PortableIniStore(
                    Path.Combine(Path.GetTempPath(), "svd-mac-selftest.ini"));
                store.Set("Selftest", "Key", "值-中文");
                var back = store.Get("Selftest", "Key", "");
                if (back != "值-中文")
                    failures.Add("设置往返失败，实际=" + back);
                Write("SETTINGS ok path=" + store.Path);
            }
            catch (Exception ex)
            {
                failures.Add("设置读写异常：" + ex.Message);
            }

            // 3) Cookie 罐往返（验证 #HttpOnly_ 前缀不被丢弃）
            try
            {
                var jar = Path.Combine(Path.GetTempPath(), "svd-mac-cookie.txt");
                var items = new[]
                {
                    new CookieJar.CookieItem
                    {
                        Name = "sessionid", Value = "abc123",
                        Domain = ".douyin.com", Path = "/",
                        IsHttpOnly = true, IsSecure = true
                    }
                };
                CookieJar.WriteNetscape(jar, items);
                var lines = CookieJar.ReadValidLines(jar);
                if (lines.Count != 1)
                    failures.Add("Cookie 行数应为 1，实际=" + lines.Count);
                else if (!lines[0].Contains("#HttpOnly_.douyin.com"))
                    failures.Add("HttpOnly 前缀丢失：" + lines[0]);

                CookieJar.CookieRow row;
                if (!CookieJar.TryParseRow(lines[0], out row))
                    failures.Add("Cookie 行解析失败");
                else if (row.Domain != ".douyin.com")
                    failures.Add("HttpOnly 前缀未剥离，域名=" + row.Domain);
                Write("COOKIE ok httpOnly=true");
            }
            catch (Exception ex)
            {
                failures.Add("Cookie 往返异常：" + ex.Message);
            }

            // 3.5) 小红书 SSR 解析（与 Windows --xhs-selftest 同一份源码）+ 平台识别
            try
            {
                const string html = "<script>window.__INITIAL_STATE__={\"note\":{\"firstNoteId\":\"66aa00000000000000000001\"," +
                    "\"noteDetailMap\":{\"66aa00000000000000000001\":{\"note\":{\"noteId\":\"66aa00000000000000000001\"," +
                    "\"title\":\"测试\",\"desc\":\"描述\",\"time\":1723000000000,\"unused\":undefined," +
                    "\"user\":{\"nickname\":\"作者\"},\"video\":{\"media\":{\"stream\":{\"EF5\":[{\"masterUrl\":\"https://cdn.test/a.mp4\"," +
                    "\"width\":1920,\"height\":1080,\"videoBitrate\":1000}]}}},\"imageList\":[],\"tags\":new Set([1])}}}}}</script>";
                var media = XiaohongshuDownloader.ParseHtml(html, "https://www.xiaohongshu.com/explore/66aa00000000000000000001");
                if (media == null || !media.IsVideo || media.Variants.Count != 1 || media.Variants[0].Height != 1080)
                    failures.Add("小红书 SSR 解析失败");
                if (YtDlpService.DetectPlatform("https://www.xiaohongshu.com/explore/x") != "xiaohongshu")
                    failures.Add("小红书平台识别失败");
                if (YtDlpService.DetectPlatform("https://www.bilibili.com/video/BV1xx411c7mD") != "bilibili")
                    failures.Add("B 站平台识别失败");
                Write("XHS ok variants=" + (media?.Variants.Count ?? 0));
            }
            catch (Exception ex)
            {
                failures.Add("小红书解析异常：" + ex.Message);
            }

            // 3.6) 关注平台链接识别（v1.5.1：三平台分开，小红书不被误判为抖音）
            try
            {
                string p, i, u;
                if (!FollowingPlatform.TryParseProfileInput("https://space.bilibili.com/568268570?spm_id_from=333", out p, out i, out u) ||
                    p != FollowingPlatform.Bilibili || i != "568268570")
                    failures.Add("B 站主页链接识别失败");
                if (!FollowingPlatform.TryParseProfileInput("https://www.xiaohongshu.com/user/profile/6a8f9587000000001f01c0ad", out p, out i, out u) ||
                    p != FollowingPlatform.Xiaohongshu || i != "6a8f9587000000001f01c0ad")
                    failures.Add("小红书主页链接识别失败（可能被误判为抖音）");
                if (!FollowingPlatform.TryParseProfileInput("https://www.douyin.com/user/MS4wLjABAAAAabc", out p, out i, out u) ||
                    p != FollowingPlatform.Douyin || i != "MS4wLjABAAAAabc")
                    failures.Add("抖音主页链接识别失败");
                Write("FOLLOWPLAT ok");
            }
            catch (Exception ex)
            {
                failures.Add("关注平台识别异常：" + ex.Message);
            }

            // 4) 多语言词条可用
            try
            {
                L10n.Load();
                var title = L10n.T("app.title");
                if (string.IsNullOrWhiteSpace(title))
                    failures.Add("多语言标题为空");
                Write("L10N ok current=" + L10n.Current + " title=" + title);
            }
            catch (Exception ex)
            {
                failures.Add("多语言异常：" + ex.Message);
            }

            // 5) 版本信息
            Write("VERSION " + AppVersion.Version + " released=" + AppVersion.Released);

            if (failures.Count > 0)
            {
                Write("FAIL " + string.Join(" | ", failures));
                return 1;
            }

            Write("OK");
            return 0;
        }

        /// <summary>
        /// 无头 GUI 自检：真正构造主窗口与全部页面，捕捉"能编译但一打开就崩"的问题。
        /// macOS CI runner 没有图形会话，所以用 Avalonia.Headless 跑。
        /// </summary>
        private static int RunGuiSelfTest()
        {
            try
            {
                AppBuilder.Configure<App>()
                    .UseHeadless(new AvaloniaHeadlessPlatformOptions())
                    .SetupWithoutStarting();

                AppSettings.UseStore(new PortableIniStore(AppSettings.DefaultSettingsPath));
                var window = new MainWindow();
                window.Show();

                var pages = window.GetVisualDescendants().OfType<Avalonia.Controls.UserControl>().ToList();
                Console.WriteLine("GUI ok pages=" + pages.Count + " title=" + window.Title);

                window.Close();
                return pages.Count >= 11 ? 0 : 1;
            }
            catch (Exception ex)
            {
                Console.WriteLine("FAIL " + ex);
                return 1;
            }
        }

        /// <summary>下载 yt-dlp / ffmpeg 并验证可执行（macOS runner 上验证真实链路）。</summary>
        private static async Task<int> PrepareTools()
        {
            var tools = new ToolBootstrapper();
            var progress = new Progress<string>(s => Console.WriteLine(s));
            try
            {
                await tools.EnsureAsync(progress, CancellationToken.None);
                Console.WriteLine("OK yt-dlp=" + tools.YtDlpPath + " ffmpeg=" + tools.FfmpegPath);
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("FAIL " + ex.Message);
                return 1;
            }
        }
    }
}
