using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using VideoDownloader.Models;
using VideoDownloader.Platform;
using VideoDownloader.Services;
using VideoDownloader.UI;

namespace VideoDownloader;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // 全局未处理异常捕获：WinForms 默认只弹一个「未将对象引用设置到对象的实例」，
        // 用户看不到堆栈、无从反馈。这里统一落盘到 crash.log，
        // 并弹窗告知日志路径，方便下次直接定位。
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => HandleFatal(e.Exception, "UI 线程");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            HandleFatal(e.ExceptionObject as Exception, "后台线程");

        // 设置存储后端：Windows 用 kernel32 原生 INI（与历史版本行为完全一致）。
        // macOS 版在各自入口注入纯托管实现，核心层通过 AppSettings.File 访问，不感知后端。
        AppSettings.UseStore(new IniSettings(AppSettings.DefaultSettingsPath));

        Theme.Settings.Load();   // 启动即加载 ini 中的主题与用户设置
        L10n.Load();             // 加载多语言偏好

        // 单例运行：命令行自检不参与，避免并行测试互相抢占。
        var commandMode = args.Length > 0 && args[0].StartsWith("--", StringComparison.Ordinal);
        // 自检会模拟点击语言菜单，必须禁止把测试语言写回 settings.ini。
        // v1.2.9 只去掉了 LangGuiSelfTestAsync 里的 Save，仍漏掉主窗体 LanguageSelected 回调里的 Save。
        if (commandMode) UiMainForm.SuppressLanguageSave = true;
        if (!commandMode && !SingleInstance.TryAcquire())
        {
            SingleInstance.Forward(args);
            return;
        }

        // 版本信息：VideoDownloader.exe --version
        // 每次更新必须递增版本号并更新 CHANGELOG.md（详见 AppVersion 类注释）。
        if (args.Length >= 1 && args[0].Equals("--version", StringComparison.OrdinalIgnoreCase))
        {
            var text = AppVersion.Describe();
            Console.WriteLine(text);
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "svd-version.log"), text); }
            catch { /* ignore */ }
            Environment.ExitCode = 0;
            return;
        }

        // 全局 Cookie 合并 / 关注响应解析自检：VideoDownloader.exe --cookie-selftest
        if (args.Length >= 1 && args[0].Equals("--cookie-selftest", StringComparison.OrdinalIgnoreCase))
        {
            Environment.ExitCode = CookieSelfTest();
            return;
        }

        // MDI 宿主自检：VideoDownloader.exe --mdi-selftest（短暂显示后自动关闭）
        if (args.Length >= 1 && args[0].Equals("--mdi-selftest", StringComparison.OrdinalIgnoreCase))
        {
            Environment.ExitCode = Run(MdiSelfTestAsync());
            return;
        }

        // 自动更新自检：VideoDownloader.exe --update-selftest
        // 验证能连上 GitHub Releases API、正确解析版本号与 zip 附件。
        if (args.Length >= 1 && args[0].Equals("--update-selftest", StringComparison.OrdinalIgnoreCase))
        {
            Environment.ExitCode = Run(UpdateSelfTestAsync());
            return;
        }

        // 多语言切换自检：VideoDownloader.exe --lang-selftest
        // 复现 v1.2.1 修复的「切换语言弹空引用」：弹层关闭请求发出后、
        // 窗体尚未真正销毁的窗口期内强制重绘，验证回调不读已置空的字段。
        if (args.Length >= 1 && args[0].Equals("--lang-selftest", StringComparison.OrdinalIgnoreCase))
        {
            Environment.ExitCode = Run(LangSelfTestAsync());
            return;
        }

        // 多语言切换 GUI 级自检：VideoDownloader.exe --lang-gui-test
        // 在真实消息循环里用真实鼠标消息点击弹层列表项，覆盖完整交互路径。
        if (args.Length >= 1 && args[0].Equals("--lang-gui-test", StringComparison.OrdinalIgnoreCase))
        {
            Environment.ExitCode = Run(LangGuiSelfTestAsync());
            return;
        }

        // 页面文案覆盖自检：VideoDownloader.exe --lang-pages-selftest
        // 切到 en/ja/ko 后遍历主窗体全部文本，确认没有创建时写死的中文残留。
        if (args.Length >= 1 && args[0].Equals("--lang-pages-selftest", StringComparison.OrdinalIgnoreCase))
        {
            Environment.ExitCode = Run(LangPagesSelfTestAsync());
            return;
        }

        // 头像追更自检：VideoDownloader.exe --author-chase-selftest
        // 验证"历史作品排重 + 新增作品判定 + 自动订阅"这条纯数据链路。
        if (args.Length >= 1 && args[0].Equals("--author-chase-selftest", StringComparison.OrdinalIgnoreCase))
        {
            Environment.ExitCode = AuthorChaseSelfTest();
            return;
        }

        // 小红书解析离线自检：--xhs-selftest [样本目录]
        // 用内置 SSR 夹具验证双端结构；给了样本目录则额外解析目录里的真实 HTML。
        if (args.Length >= 1 && args[0].Equals("--xhs-selftest", StringComparison.OrdinalIgnoreCase))
        {
            var dir = args.Length >= 2 ? args[1] : null;
            Environment.ExitCode = XiaohongshuSelfTest(dir);
            return;
        }

        // 小红书在线自检：--xhs-url-test <链接> [cookie源] [输出目录] [画质]
        if (args.Length >= 2 && args[0].Equals("--xhs-url-test", StringComparison.OrdinalIgnoreCase))
        {
            var cookie = args.Length >= 3 ? args[2] : "none";
            var outDir = args.Length >= 4 ? args[3] : Path.Combine(Path.GetTempPath(), "svd-xhs-link");
            var quality = args.Length >= 5 ? args[4] : "best";
            Environment.ExitCode = Run(XiaohongshuUrlTestAsync(args[1], cookie, outDir, quality));
            return;
        }

        // 预置工具：VideoDownloader.exe --prepare-tools
        if (args.Any(a => string.Equals(a, "--prepare-tools", StringComparison.OrdinalIgnoreCase)))
        {
            Environment.ExitCode = Run(PrepareToolsAsync());
            return;
        }

        // 端到端自检：--test <url>
        if (args.Length >= 2 && args[0].Equals("--test", StringComparison.OrdinalIgnoreCase))
        {
            Environment.ExitCode = Run(SelfTestAsync(args[1]));
            return;
        }

        // 抖音主页自检：--douyin-test <主页链接> [秒数]
        if (args.Length >= 2 && args[0].Equals("--douyin-test", StringComparison.OrdinalIgnoreCase))
        {
            var seconds = args.Length >= 3 && int.TryParse(args[2], out var p) ? p : 40;
            Environment.ExitCode = Run(DouyinTestAsync(args[1], seconds));
            return;
        }

        // 抖音主页后台读取自检：--douyin-headless-test <主页链接> [秒数]
        // 与任务档案头像追更走完全相同的 Headless 路径，验证作品接口读取。
        if (args.Length >= 2 && args[0].Equals("--douyin-headless-test", StringComparison.OrdinalIgnoreCase))
        {
            var seconds = args.Length >= 3 && int.TryParse(args[2], out var hp) ? hp : 45;
            Environment.ExitCode = Run(DouyinHeadlessTestAsync(args[1], seconds));
            return;
        }

        // 抖音单链接自检：--douyin-link-test <链接> [输出目录] [画质]
        if (args.Length >= 2 && args[0].Equals("--douyin-link-test", StringComparison.OrdinalIgnoreCase))
        {
            var outDir = args.Length >= 3 ? args[2] : Path.Combine(Path.GetTempPath(), "svd-douyin-link");
            var quality = args.Length >= 4 ? args[3] : "best";
            Environment.ExitCode = Run(DouyinLinkTestAsync(args[1], outDir, quality));
            return;
        }

        // 断点续传自检：--douyin-resume-test <链接> [输出目录]
        if (args.Length >= 2 && args[0].Equals("--douyin-resume-test", StringComparison.OrdinalIgnoreCase))
        {
            var outDir = args.Length >= 3 ? args[2] : Path.Combine(Path.GetTempPath(), "svd-douyin-resume");
            Environment.ExitCode = Run(DouyinResumeTestAsync(args[1], outDir));
            return;
        }

        // 订阅关注存储自检：--following-test（纯数据层，不弹 UI）
        if (args.Length >= 1 && args[0].Equals("--following-test", StringComparison.OrdinalIgnoreCase))
        {
            Environment.ExitCode = FollowingStoreSelfTest();
            return;
        }

        // 订阅关注窗口布局自检：--following-ui-selftest（验证底部三行不重叠、不被裁切）
        if (args.Length >= 1 && args[0].Equals("--following-ui-selftest", StringComparison.OrdinalIgnoreCase))
        {
            Environment.ExitCode = FollowingUiSelfTest(args.Length >= 2 ? args[1] : null);
            return;
        }

        // 关注列表同步诊断：--following-sync-test [秒数]（用本机已登录会话实测抖音关注同步，日志 %TEMP%\svd-following-sync-test.log）
        if (args.Length >= 1 && args[0].Equals("--following-sync-test", StringComparison.OrdinalIgnoreCase))
        {
            var secs = args.Length >= 2 && int.TryParse(args[1], out var sec) ? sec : 120;
            Environment.ExitCode = Run(FollowingSyncTestAsync(secs));
            return;
        }

        // B 站关注列表诊断：--bilibili-follow-test [cookie文件]（用已登录 Cookie 读取关注列表，日志 %TEMP%\svd-bili-follow-test.log）
        if (args.Length >= 1 && args[0].Equals("--bilibili-follow-test", StringComparison.OrdinalIgnoreCase))
        {
            var cookieFile = args.Length >= 2 ? args[1] : VideoDownloader.Services.LoginStateStore.CookiePath("bilibili");
            Environment.ExitCode = Run(BilibiliFollowTestAsync(cookieFile));
            return;
        }

        // 多平台登录取 Cookie：--cookie-test [平台key]
        // 不带参数则弹出登录窗口供交互测试；带平台 key 则预选该平台。
        if (args.Length >= 1 && args[0].Equals("--cookie-test", StringComparison.OrdinalIgnoreCase))
        {
            using (var login = new UiLoginForm())
            {
                if (args.Length >= 2)
                {
                    for (var i = 0; i < login.PlatformCount; i++)
                        if (string.Equals(login.GetPlatformKey(i), args[1], StringComparison.OrdinalIgnoreCase))
                        { login.SelectPlatform(i); break; }
                }
                login.ShowDialog();
            }
            return;
        }

        // 抖音主页批量下载自检：--douyin-batch-test <主页链接> [输出目录] [最多条数]
        if (args.Length >= 2 && args[0].Equals("--douyin-batch-test", StringComparison.OrdinalIgnoreCase))
        {
            var outDir = args.Length >= 3 ? args[2] : Path.Combine(Path.GetTempPath(), "svd-douyin-batch");
            var max = args.Length >= 4 && int.TryParse(args[3], out var m) ? m : 2;
            Environment.ExitCode = Run(DouyinBatchTestAsync(args[1], outDir, max));
            return;
        }

        // MDI 宿主：主工作区与所有功能窗口（除登录）都作为 MDI 子窗体运行。
        var host = new UiMdiHostForm();
        MdiShell.Host = host;
        Application.Run(host);
    }

    /// <summary>
    /// 未处理异常的统一出口：写 crash.log（含完整堆栈）并提示用户日志路径。
    /// 不再让程序带着未知状态继续跑 —— 记录后立即退出，用户重启即可。
    /// </summary>
    private static void HandleFatal(Exception ex, string source)
    {
        try
        {
            CrashLog.Write(source, ex);
            MessageBox.Show(
                "程序遇到一个未处理的错误，已记录到日志：\n\n" + CrashLog.FilePath +
                "\n\n请把该文件发给开发者以便定位。",
                "程序错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch { /* 记录失败也不能再抛 */ }
    }

    /// <summary>
    /// 自检命令需要 WinForms 消息循环驱动 WebView2。
    /// 用一个隐藏窗体承载循环；任务完成后在 UI 线程关闭它，Application.Run 随即返回。
    /// </summary>
    private static int Run(Task<int> work)
    {
        var result = new SelfTestResult();
        var host = new Form
        {
            ShowInTaskbar = false,
            WindowState = FormWindowState.Minimized,
            FormBorderStyle = FormBorderStyle.None,
            Opacity = 0
        };
        host.Load += async (_, _) => await DriveAsync(work, result, host);
        Application.Run(host);
        return result.ExitCode;
    }

    private sealed class SelfTestResult
    {
        public int ExitCode { get; set; } = 1;
    }

    private static async Task DriveAsync(Task<int> work, SelfTestResult result, Form host)
    {
        try { result.ExitCode = await work; }
        catch (Exception ex) { Console.WriteLine(ex); result.ExitCode = 1; }
        finally
        {
            try { host.BeginInvoke(new Action(host.Close)); }
            catch { /* 窗口可能已关闭 */ }
        }
    }

    /// <summary>关注/订阅存储自检：验证合并、订阅开关、增量排重、清缓存（用临时数据，不污染用户数据）。</summary>
    /// <summary>MDI 宿主启动自检：确认主工作区作为 MDI 子窗体创建成功，不长期占用界面。</summary>
    private static async Task<int> MdiSelfTestAsync()
    {
        try
        {
            var mdi = new UiMdiHostForm();
            mdi.Show();
            await Task.Delay(1200);
            var children = mdi.MdiChildren.Length;
            Console.WriteLine($"MDI children={children}");
            mdi.Close();
            return children >= 1 ? 0 : 1;
        }
        catch (Exception ex) { Console.WriteLine(ex); return 1; }
    }

    /// <summary>
    /// 头像追更自检（v1.2.6）：纯数据链路，不依赖网络。
    /// 验证自动订阅、历史作品排重、重复检查不重复入队，以及相关多语言词条存在。
    /// </summary>
    private static int AuthorChaseSelfTest()
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-author-chase-selftest.log");
        void Write(string s) { try { File.AppendAllText(logPath, s + Environment.NewLine); } catch { } }
        try
        {
            File.WriteAllText(logPath, "");
            var failures = new List<string>();
            var dataPath = Path.Combine(Path.GetTempPath(),
                "svd-author-chase-" + Guid.NewGuid().ToString("N") + ".json");

            var store = new FollowingStore(dataPath);
            store.Load();
            store.EnsureSubscribedFromArchive("sec-test-001", "测试作者", "http://avatar.test/a.png");
            store.SeedDownloadedIds("sec-test-001", new[] { "old-1", "old-2", "" });

            var fresh = store.MarkAwemes("sec-test-001", new[] { "old-1", "new-1", "old-2", "new-2", "new-1" });
            Write("first fresh=" + string.Join(",", fresh));
            if (fresh.Count != 2 || !fresh.Contains("new-1") || !fresh.Contains("new-2"))
                failures.Add("首次追更应只新增 new-1/new-2，实际：" + string.Join(",", fresh));

            var entry = store.Entries.FirstOrDefault(e => e.SecUid == "sec-test-001");
            if (entry == null) failures.Add("未创建订阅条目");
            else
            {
                if (!entry.Subscribed || entry.Paused) failures.Add("头像追更后订阅未开启或被暂停");
                if (entry.Nickname != "测试作者") failures.Add("作者昵称未写入");
                if (entry.Avatar != "http://avatar.test/a.png") failures.Add("作者头像未写入");
                if (!entry.DownloadedIds.Contains("old-1")) failures.Add("历史作品未写入排重集合");
            }

            var again = store.MarkAwemes("sec-test-001", new[] { "old-1", "new-1", "new-2" });
            Write("second fresh=" + string.Join(",", again));
            if (again.Count != 0) failures.Add("重复追更不应产生新增，实际：" + string.Join(",", again));

            foreach (var key in new[]
            {
                "task.authorChaseHint", "msg.authorNoSecUid", "status.chasingAuthor", "msg.authorChaseDone",
                "title.bindAuthor", "msg.bindAuthor", "msg.invalidProfile", "btn.ok"
            })
                if (string.Equals(L10n.T(key), key, StringComparison.Ordinal))
                    failures.Add("缺少多语言词条：" + key);

            try { File.Delete(dataPath); } catch { /* ignore */ }
            Write(failures.Count == 0 ? "OK" : "FAIL " + string.Join(" | ", failures));
            return failures.Count == 0 ? 0 : 1;
        }
        catch (Exception ex) { Write("FAIL " + ex); return 1; }
    }

    /// <summary>
    /// 小红书解析离线自检：内置桌面端（noteDetailMap）与移动端（noteData）两份 SSR 夹具，
    /// 覆盖 JS 语法清洗、视频流收集/排序/备用地址、图文原图收集、标题兜底与 URL 识别。
    /// 传入样本目录时额外解析目录中的真实 HTML（人工回归用）。
    /// </summary>
    private static int XiaohongshuSelfTest(string samplesDir)
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-xhs-selftest.log");
        void Write(string s) { try { File.AppendAllText(logPath, s + Environment.NewLine); } catch { } }
        try
        {
            File.WriteAllText(logPath, "");
            var failures = new List<string>();

            const string desktopHtml = "<html><body><script>window.__INITIAL_STATE__={" +
                "\"note\":{\"firstNoteId\":\"66aa00000000000000000001\",\"noteDetailMap\":{\"66aa00000000000000000001\":{\"note\":{" +
                "\"noteId\":\"66aa00000000000000000001\",\"title\":\"测试视频笔记\",\"desc\":\"第一行描述\\n第二行\"," +
                "\"time\":1723000000000,\"unused\":undefined," +
                "\"user\":{\"nickname\":\"测试作者\",\"userId\":\"u1\",\"avatar\":\"https://img.test/a.jpg\"}," +
                "\"video\":{\"media\":{\"stream\":{" +
                "\"EF4\":[{\"masterUrl\":\"https://cdn.test/720.mp4\",\"width\":1280,\"height\":720,\"videoBitrate\":2000000,\"videoDuration\":15000}]," +
                "\"EF5\":[{\"masterUrl\":\"https://cdn.test/1080.mp4\",\"backupUrls\":[\"https://b1.test/1080.mp4\"],\"width\":1920,\"height\":1080,\"videoBitrate\":4000000,\"videoCodec\":\"h264\",\"videoDuration\":15000}]" +
                "}}},\"imageList\":[{\"urlDefault\":\"https://img.test/cover.jpg\"}],\"tags\":new Set([1,2])" +
                "}}}}}</script></body></html>";

            const string mobileHtml = "<html><body><script>window.__INITIAL_STATE__={" +
                "\"noteData\":{\"data\":{\"noteData\":{" +
                "\"noteId\":\"66bb00000000000000000002\",\"title\":\"\",\"desc\":\"图文第一行\\n更多\"," +
                "\"time\":1723000001000,\"video\":undefined," +
                "\"user\":{\"nickName\":\"手机作者\",\"userId\":\"u2\",\"avatar\":\"https://img.test/b.jpg\"}," +
                "\"imageList\":[{\"urlDefault\":\"https://img.test/1.jpg\"},{\"urlDefault\":\"https://img.test/2.jpg\"}]" +
                "}}}}</script></body></html>";

            Write("URLCHECK " +
                  $"xhs={XiaohongshuDownloader.IsXiaohongshuUrl("https://www.xiaohongshu.com/explore/66aa00000000000000000001")} " +
                  $"short={XiaohongshuDownloader.IsXiaohongshuUrl("http://xhslink.com/a/abcd")} " +
                  $"other={XiaohongshuDownloader.IsXiaohongshuUrl("https://www.douyin.com/video/123")}");
            if (!XiaohongshuDownloader.IsXiaohongshuUrl("https://www.xiaohongshu.com/explore/66aa00000000000000000001"))
                failures.Add("IsXiaohongshuUrl 未识别 explore 链接");
            if (!XiaohongshuDownloader.IsXiaohongshuUrl("http://xhslink.com/a/abcd"))
                failures.Add("IsXiaohongshuUrl 未识别 xhslink 短链");
            if (XiaohongshuDownloader.IsXiaohongshuUrl("https://www.douyin.com/video/123"))
                failures.Add("IsXiaohongshuUrl 误判抖音链接");
            if (XiaohongshuDownloader.ExtractNoteId("https://www.xiaohongshu.com/discovery/item/66aa00000000000000000001?xsec_token=x")
                != "66aa00000000000000000001")
                failures.Add("ExtractNoteId 解析失败");

            var desktop = XiaohongshuDownloader.ParseHtml(desktopHtml, "https://www.xiaohongshu.com/explore/66aa00000000000000000001");
            if (desktop == null)
            {
                failures.Add("桌面端 SSR 解析失败（返回 null）");
            }
            else
            {
                Write($"DESKTOP id={desktop.Id} title={desktop.Title} author={desktop.Author} " +
                      $"video={desktop.IsVideo} variants={desktop.Variants.Count} images={desktop.Images.Count} " +
                      $"published={desktop.PublishedAt:yyyy-MM-dd}");
                foreach (var v in desktop.Variants) Write($"  VARIANT {v.Width}x{v.Height} br={v.Bitrate} alt={v.AltUrls.Count} {v.Url}");
                if (desktop.Id != "66aa00000000000000000001") failures.Add("桌面端 noteId 错误");
                if (!desktop.IsVideo) failures.Add("桌面端应判定为视频笔记");
                if (desktop.Title != "测试视频笔记") failures.Add("桌面端标题错误");
                if (desktop.Author != "测试作者") failures.Add("桌面端作者错误");
                if (desktop.Variants.Count != 2) failures.Add("桌面端视频源数量应为 2，实际 " + desktop.Variants.Count);
                else
                {
                    if (desktop.Variants[0].Height != 1080) failures.Add("桌面端首个视频源应是最高的 1080P");
                    if (!desktop.Variants[0].AltUrls.Contains("https://b1.test/1080.mp4"))
                        failures.Add("桌面端备用地址未收集");
                }
                if (desktop.Images.Count != 0) failures.Add("视频笔记不应把封面当图集");
                if (desktop.PublishedAt == null || desktop.PublishedAt.Value.Year != 2024)
                    failures.Add("桌面端发布时间解析错误");
                if (desktop.DurationSeconds < 14 || desktop.DurationSeconds > 16)
                    failures.Add("桌面端时长解析错误：" + desktop.DurationSeconds);

                var item = new DownloadItem { Url = "https://www.xiaohongshu.com/explore/66aa00000000000000000001" };
                XiaohongshuDownloader.Apply(item, desktop);
                if (item.Platform != "xiaohongshu" || item.MediaType != "video" || item.Variants.Count != 2)
                    failures.Add("Apply 回写条目失败");
                var back = XiaohongshuDownloader.ToMedia(item);
                if (back == null || !back.IsVideo || back.Variants.Count != 2)
                    failures.Add("ToMedia 还原失败");
            }

            var mobile = XiaohongshuDownloader.ParseHtml(mobileHtml, "https://www.xiaohongshu.com/discovery/item/66bb00000000000000000002");
            if (mobile == null)
            {
                failures.Add("移动端 SSR 解析失败（返回 null）");
            }
            else
            {
                Write($"MOBILE id={mobile.Id} title={mobile.Title} author={mobile.Author} " +
                      $"video={mobile.IsVideo} images={mobile.Images.Count}");
                if (mobile.Id != "66bb00000000000000000002") failures.Add("移动端 noteId 错误");
                if (mobile.IsVideo) failures.Add("移动端图文笔记被误判为视频");
                if (mobile.Images.Count != 2) failures.Add("移动端图文应收集 2 张图，实际 " + mobile.Images.Count);
                if (mobile.Author != "手机作者") failures.Add("移动端作者错误");
                if (mobile.Title != "图文第一行") failures.Add("标题兜底应取描述第一行，实际：" + mobile.Title);
                var item = new DownloadItem { Url = "https://www.xiaohongshu.com/discovery/item/66bb00000000000000000002" };
                XiaohongshuDownloader.Apply(item, mobile);
                if (item.MediaType != "images" || item.Images.Count != 2) failures.Add("图文 Apply 回写失败");
            }

            // 可选：解析真实样本目录（人工回归）
            if (!string.IsNullOrWhiteSpace(samplesDir) && Directory.Exists(samplesDir))
            {
                foreach (var file in Directory.EnumerateFiles(samplesDir, "*.html").OrderBy(f => f))
                {
                    var name = Path.GetFileName(file);
                    if (name.IndexOf("xhs", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    try
                    {
                        var html = File.ReadAllText(file);
                        var m = XiaohongshuDownloader.ParseHtml(html, "https://www.xiaohongshu.com/explore/000000000000000000000000");
                        Write($"SAMPLE {name} -> " + (m == null
                            ? "null"
                            : $"id={m.Id} video={m.IsVideo} variants={m.Variants.Count} images={m.Images.Count} title={m.Title}"));
                    }
                    catch (Exception ex) { Write($"SAMPLE {name} ERROR {ex.Message}"); }
                }
            }

            Write(failures.Count == 0 ? "OK" : "FAIL " + string.Join(" | ", failures));
            return failures.Count == 0 ? 0 : 1;
        }
        catch (Exception ex) { Write("FAIL " + ex); return 1; }
    }

    /// <summary>小红书在线自检：解析 + 下载（视频或图文）一条真实链接。</summary>
    private static async Task<int> XiaohongshuUrlTestAsync(
        string url, string cookieSource, string outDir, string quality)
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-xhs-url-test.log");
        void Write(string s) { try { File.AppendAllText(logPath, s + Environment.NewLine); } catch { } }
        try
        {
            File.WriteAllText(logPath, "");
            Write("URL " + url + " cookie=" + cookieSource + " quality=" + quality);
            var media = await XiaohongshuDownloader.ResolveAsync(url, cookieSource, CancellationToken.None);
            Write($"MEDIA id={media.Id} video={media.IsVideo} author={media.Author} published={media.PublishedAt:yyyy-MM-dd} " +
                  $"title={media.Title}");
            foreach (var v in media.Variants)
                Write($"  VARIANT {v.Width}x{v.Height} br={v.Bitrate} alt={v.AltUrls.Count} {ShortenUrl(v.Url)}");
            Write($"  IMAGES {media.Images.Count}");

            Directory.CreateDirectory(outDir);
            var progress = new Progress<DownloadProgress>(p => { });
            var log = new SyncProgress<string>(m => Write("LOG " + m));
            var ffmpeg = new ToolBootstrapper().FfmpegPath;
            if (media.IsVideo)
            {
                var ext = quality == "audio" ? "mp3" : "mp4";
                var target = Path.Combine(outDir, "xhs-" + media.Id + "." + ext);
                if (File.Exists(target)) File.Delete(target);
                await XiaohongshuDownloader.DownloadVideoAsync(
                    media, quality, target, progress, log, CancellationToken.None, ffmpeg);
                Write($"FILE {target} {new FileInfo(target).Length:N0} bytes");
                return new FileInfo(target).Length > 1024 ? 0 : 1;
            }
            else
            {
                var targetDir = Path.Combine(outDir, "xhs-" + media.Id);
                if (Directory.Exists(targetDir)) Directory.Delete(targetDir, true);
                await XiaohongshuDownloader.DownloadImagesAsync(
                    media, targetDir, progress, log, CancellationToken.None);
                var files = Directory.GetFiles(targetDir);
                foreach (var f in files) Write($"FILE {f} {new FileInfo(f).Length:N0} bytes");
                return files.Length == media.Images.Count && files.All(f => new FileInfo(f).Length > 256) ? 0 : 1;
            }
        }
        catch (Exception ex) { Write("FAIL " + ex); return 1; }
    }

    private static string ShortenUrl(string url)
        => string.IsNullOrEmpty(url) || url.Length <= 80 ? url : url.Substring(0, 80) + "...";

    /// <summary>
    /// 多语言切换 GUI 级自检（v1.2.1）：
    /// 在真实 WinForms 消息循环里，用真实鼠标消息（WM_LBUTTONDOWN/UP）点击弹层列表项，
    /// 走与用户实际点击完全相同的路径，重复 3 轮 × 5 种语言。
    /// 全程监听 Application.ThreadException —— 只要出现任何空引用即判定失败。
    /// </summary>
    private static async Task<int> LangGuiSelfTestAsync()
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-lang-gui-test.log");
        void Write(string s) { try { File.AppendAllText(logPath, s + Environment.NewLine); } catch { } }
        try
        {
            File.WriteAllText(logPath, "");
            var failures = new List<string>();
            var threadErrors = new List<string>();

            var host = new Form
            {
                FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-3000, -3000), Size = new Size(400, 200)
            };
            var menu = new UI.LanguageMenu { Width = 132, Height = 34, Location = new Point(10, 10) };
            host.Controls.Add(menu);
            var selected = new List<string>();
            menu.LanguageSelected += code =>
            {
                selected.Add(code);
                // 模拟主窗体的真实回调：改语言 + 刷新界面。
                // 注意：自检绝不能调用 L10n.Save()，否则最后测到的语言（ko）
                // 会写回 settings.ini，用户下次打开软件就变成韩文（v1.2.9 修复）。
                UI.L10n.Set(code);
                host.Text = UI.L10n.T("app.title");
                host.Invalidate(true);
            };

            // 捕获 UI 线程未处理异常（旧版在这里会抛空引用）
            ThreadExceptionEventHandler guard = (_, e) =>
            {
                threadErrors.Add(e.Exception.GetType().Name + ": " + e.Exception.Message);
            };
            Application.ThreadException += guard;

            host.Show();
            await Task.Delay(400);

            for (var round = 0; round < 3; round++)
            {
                for (var i = 0; i < UI.L10n.Codes.Length; i++)
                {
                    var expect = UI.L10n.Codes[i];
                    var before = selected.Count;

                    menu.OpenPopupForTest();
                    await Task.Delay(90);
                    menu.ClickItemForTest(i);
                    // 让消息循环跑几帧：关闭请求 → 窗体销毁 → 期间的重绘都在这里发生
                    for (var f = 0; f < 10; f++)
                    {
                        Application.DoEvents();
                        await Task.Delay(25);
                    }

                    Write($"round={round} idx={i} expect={expect} current={UI.L10n.Current} " +
                          $"selected={selected.Count} title={host.Text}");
                    if (selected.Count != before + 1)
                        failures.Add($"第 {round} 轮点击第 {i} 项未触发选择回调");
                    if (UI.L10n.Current != expect)
                        failures.Add($"第 {round} 轮期望 {expect}，实际 {UI.L10n.Current}");
                }
            }

            Application.ThreadException -= guard;
            foreach (var err in threadErrors) failures.Add("UI 线程异常：" + err);

            Write(failures.Count == 0 ? "OK" : "FAIL " + string.Join(" | ", failures));
            host.Close();
            return failures.Count == 0 ? 0 : 1;
        }
        catch (Exception ex) { Write("FAIL " + ex); return 1; }
    }

    /// <summary>
    /// 页面文案覆盖自检（v1.2.4）：v1.2.3 及以前 RefreshLanguage 只刷首页，
    /// 平台页/任务中心/设置页的副标题、卡片标题、按钮、表头都是创建时写死的中文。
    /// 本自检切到 en/ja/ko 后遍历主窗体全部文本与表头，确认这些中文残留已消失。
    /// </summary>
    private static async Task<int> LangPagesSelfTestAsync()
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-lang-pages-selftest.log");
        void Write(string s) { try { File.AppendAllText(logPath, s + Environment.NewLine); } catch { } }
        var forbidden = new[]
        {
            "查看下载任务", "进度与失败明细", "功能说明", "快速开始", "登录获取 Cookie",
            "快捷键", "版本与更新", "立即检查", "更新日志", "作者档案", "队列明细",
            "任务统计", "订阅追更", "列表类型", "取消所选", "重下所选", "刷新任务状态",
            "读取喜欢 / 收藏", "打开订阅管理", "下载引导", "回首页下载", "失败原因",
            "这是作者主页链接", "请先粘贴视频链接", "没有识别到有效链接", "请选择保存目录",
            "请先在队列里勾选", "全部处理完成", "正在取消", "准备下载", "队列已清空"
        };
        try
        {
            File.WriteAllText(logPath, "");
            var host = new UiMdiHostForm();
            host.Show();
            await Task.Delay(1500);
            var main = host.MainForm;
            if (main == null) { Write("FAIL 未创建主工作区"); host.Close(); return 1; }

            UI.LanguageMenu menu = null;
            var pending = new Stack<Control>();
            pending.Push(main);
            while (pending.Count > 0 && menu == null)
            {
                var c = pending.Pop();
                if (c is UI.LanguageMenu lm) { menu = lm; break; }
                foreach (Control child in c.Controls) pending.Push(child);
            }
            if (menu == null) { Write("FAIL 未找到 LanguageMenu"); host.Close(); return 1; }

            var failures = new HashSet<string>(StringComparer.Ordinal);
            // 索引 2/3/4 = en / ja / ko；zh-TW 本就含中文，不参与残留检测。
            foreach (var i in new[] { 2, 3, 4 })
            {
                menu.SelectIndex(i);
                await Task.Delay(280);
                var texts = new List<string>();
                CollectUiTexts(main, texts);
                Write($"LANG {UI.L10n.Codes[i]} texts={texts.Count}");
                foreach (var text in texts)
                    foreach (var bad in forbidden)
                        if (text.IndexOf(bad, StringComparison.Ordinal) >= 0)
                            failures.Add($"{UI.L10n.Codes[i]} 残留中文「{bad}」于「{text}」");
            }

            menu.SelectIndex(0);
            await Task.Delay(200);
            Write(failures.Count == 0 ? "OK" : "FAIL " + string.Join(" | ", failures));
            host.Close();
            return failures.Count == 0 ? 0 : 1;
        }
        catch (Exception ex) { Write("FAIL " + ex); return 1; }
    }

    private static void CollectUiTexts(Control root, List<string> texts)
    {
        foreach (Control c in root.Controls)
        {
            if (!string.IsNullOrEmpty(c.Text)) texts.Add(c.Text);
            if (c is DataGridView grid)
                foreach (DataGridViewColumn col in grid.Columns)
                    if (!string.IsNullOrEmpty(col.HeaderText)) texts.Add(col.HeaderText);
            CollectUiTexts(c, texts);
        }
    }

    /// <summary>
    /// 自动更新自检（v1.2.2）：
    /// 真实调用 GitHub Releases API，验证
    ///   1. 内置仓库默认值生效（未在 ini 里配置过也能工作）；
    ///   2. 能正确解析 tag_name / html_url / body / zip 附件；
    ///   3. 版本比较逻辑正确（构造更高版本应判定为「有更新」）。
    /// 注意：会真实发起一次网络请求，但不修改任何用户设置（用 force 绕过当天检查限制）。
    /// </summary>
    private static async Task<int> UpdateSelfTestAsync()
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-update-selftest.log");
        void Write(string s) { try { File.AppendAllText(logPath, s + Environment.NewLine); } catch { } }
        try
        {
            File.WriteAllText(logPath, "");
            var failures = new List<string>();

            Write($"REPO default={UpdateChecker.DefaultRepository} resolved={UpdateChecker.Repository}");
            if (UpdateChecker.Repository != UpdateChecker.DefaultRepository)
                failures.Add("仓库默认值未生效：" + UpdateChecker.Repository);

            // 版本比较逻辑（不依赖网络）
            if (!UpdateChecker.IsNewer("1.2.2", "1.2.1")) failures.Add("IsNewer(1.2.2,1.2.1) 应为 true");
            if (UpdateChecker.IsNewer("1.2.1", "1.2.1")) failures.Add("IsNewer 同版本应为 false");
            if (UpdateChecker.IsNewer("1.1.0", "1.2.1")) failures.Add("IsNewer(旧版本) 应为 false");
            if (!UpdateChecker.IsNewer("v2.0", "1.2.1")) failures.Add("IsNewer 应忽略 v 前缀");
            if (!UpdateChecker.IsNewer("1.3.0-beta", "1.2.1")) failures.Add("IsNewer 应忽略预发布后缀");

            // 真实网络检查
            var result = await UpdateChecker.CheckAsync(force: true).ConfigureAwait(false);
            if (result == null)
            {
                failures.Add("CheckAsync 返回 null（可能未启用或仓库无效）");
            }
            else if (!string.IsNullOrWhiteSpace(result.Error))
            {
                // 网络不可达不算代码失败，但要如实记录
                Write("NETWORK-ERROR " + result.Error);
                failures.Add("GitHub API 请求失败：" + result.Error);
            }
            else
            {
                Write($"RESULT available={result.Available} latest={result.LatestVersion} " +
                      $"url={result.ReleaseUrl} asset={result.AssetName} notes={result.ReleaseNotes.Length} chars");
                if (string.IsNullOrWhiteSpace(result.LatestVersion))
                    failures.Add("未解析到版本号");
                if (string.IsNullOrWhiteSpace(result.ReleaseUrl))
                    failures.Add("未解析到发布页地址");
                if (string.IsNullOrWhiteSpace(result.AssetUrl))
                    failures.Add(PlatformInfo.IsWindows
                        ? "未找到 zip 附件（Release 应包含 win-x64 的 zip）"
                        : "未找到 zip 附件（Release 应包含 macos 的 zip）");
                if (result.LatestVersion != AppVersion.Version)
                    failures.Add($"线上版本 {result.LatestVersion} 与本地 {AppVersion.Version} 不一致");
            }

            Write(failures.Count == 0 ? "OK" : "FAIL " + string.Join(" | ", failures));
            return failures.Count == 0 ? 0 : 1;
        }
        catch (Exception ex) { Write("FAIL " + ex); return 1; }
    }

    /// <summary>
    /// 直接触发控件的 Paint 回调（反射调用 protected OnPaint）。
    /// 用于确定性地命中「字段已置空、但回调仍被调用」的竞态窗口。
    /// </summary>
    private static void InvokePaint(Control control)
    {
        if (control == null) return;
        var method = control.GetType().GetMethod("OnPaint",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Public);
        if (method == null) return;
        using (var bmp = new Bitmap(Math.Max(1, control.Width), Math.Max(1, control.Height)))
        using (var g = Graphics.FromImage(bmp))
        {
            method.Invoke(control, new object[] { new PaintEventArgs(g, new Rectangle(0, 0, control.Width, control.Height)) });
        }
    }

    /// <summary>
    /// 多语言切换自检（v1.2.1）：端到端验证真实主窗体的语言切换路径。
    /// 1. 启动 MDI 宿主，取到主工作区里的 LanguageMenu；
    /// 2. 逐个切到 5 种语言，确认主窗体回调真的把 L10n 状态改掉
    ///    （旧版崩溃点：回调里 L10n.Set -> RefreshLanguage -> ApplyTheme，
    ///     随后弹层关闭请求发出、窗体尚未销毁时收到 WM_PAINT，读到已置空的字段）；
    /// 3. 在「关闭请求已发出但窗体尚未真正销毁」的窗口期强制重绘弹层与列表，
    ///    验证 Paint / MouseMove 回调不会读到 null；
    /// 4. 校验标题里的版本号来自 AppVersion（不是硬编码）。
    /// </summary>
    private static async Task<int> LangSelfTestAsync()
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-lang-selftest.log");
        void Write(string s) { try { File.AppendAllText(logPath, s + Environment.NewLine); } catch { } }
        try
        {
            File.WriteAllText(logPath, "");
            var failures = new List<string>();

            var host = new UiMdiHostForm();
            host.Show();
            await Task.Delay(1500);

            var main = host.MainForm;
            if (main == null) { Write("FAIL 未创建主工作区"); host.Close(); return 1; }

            // 在主窗体控件树里找到语言菜单（无需反射私有字段）
            UI.LanguageMenu menu = null;
            var stack = new Stack<Control>();
            stack.Push(main);
            while (stack.Count > 0 && menu == null)
            {
                var c = stack.Pop();
                if (c is UI.LanguageMenu lm) { menu = lm; break; }
                foreach (Control child in c.Controls) stack.Push(child);
            }
            if (menu == null) { Write("FAIL 未找到 LanguageMenu"); host.Close(); return 1; }

            // 1) 逐个语言切换：主窗体已订阅 LanguageSelected，切换会真正改写 L10n 状态
            var titles = new List<string>();
            for (var i = 0; i < UI.L10n.Codes.Length; i++)
            {
                var expect = UI.L10n.Codes[i];
                menu.SelectIndex(i);
                await Task.Delay(200);
                var windowTitle = main.Text;
                titles.Add(windowTitle);
                Write($"SELECT #{i} expect={expect} current={UI.L10n.Current} title={windowTitle}");
                if (UI.L10n.Current != expect)
                    failures.Add($"切换到 {expect} 后 L10n.Current={UI.L10n.Current}");
                if (!windowTitle.Contains(AppVersion.Version))
                    failures.Add($"切换到 {expect} 后标题缺少版本号：{windowTitle}");
            }
            // 5 种语言的标题必须互不相同（确认真的换了语言，而不是只改了状态位）
            if (titles.Distinct().Count() != UI.L10n.Codes.Length)
                failures.Add("各语言标题存在重复，界面文本未真正刷新：" + string.Join(" / ", titles));

            // 2) 弹层生命周期竞态：打开 → 选中（触发关闭请求）→ 立即强制重绘
            for (var round = 0; round < 8; round++)
            {
                var popup = menu.OpenPopupForTest();
                // 先抓住子控件引用：一旦窗体被销毁，Controls 会被清空
                var children = popup != null ? popup.Controls.Cast<Control>().ToArray() : new Control[0];

                // 关键：SelectIndex 与下面的重绘必须在「同一个消息循环轮次」内同步完成。
                // 中间一旦 await，WM_CLOSE 就会被处理、窗体被销毁、子控件被移除，
                // 竞态窗口随之消失，测不出问题。
                menu.SelectIndex(round % UI.L10n.Codes.Length);
                try
                {
                    InvokePaint(popup);
                    foreach (Control c in children) InvokePaint(c);
                }
                catch (Exception ex)
                {
                    var inner = ex is System.Reflection.TargetInvocationException tie && tie.InnerException != null
                        ? tie.InnerException : ex;
                    failures.Add($"第 {round} 轮弹层重绘异常：" + inner.GetType().Name + " " + inner.Message);
                    Write("REPAINT FAIL " + inner);
                }
                await Task.Delay(120);
            }

            // 3) 切回简体中文并校验标题（版本号必须来自 AppVersion，不能硬编码）
            menu.SelectIndex(0);
            await Task.Delay(200);
            var title = UI.L10n.T("app.title");
            Write($"TITLE {title} expect-version={AppVersion.Version}");
            if (!title.Contains(AppVersion.Version))
                failures.Add($"标题未包含当前版本号：{title}");

            Write(failures.Count == 0 ? "OK" : "FAIL " + string.Join(" | ", failures));
            host.Close();
            return failures.Count == 0 ? 0 : 1;
        }
        catch (Exception ex) { Write("FAIL " + ex); return 1; }
    }

    /// <summary>
    /// 隔离的 Cookie / 关注解析自检：只在临时目录读写，不触碰用户真实 Cookie。
    /// 覆盖 v1.1.0 两处核心修复：#HttpOnly_ Cookie 合并、关注接口多字段兼容。
    /// </summary>
    private static int CookieSelfTest()
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-cookie-selftest.log");
        var dir = Path.Combine(Path.GetTempPath(), "svd-cookie-selftest");
        void Write(string s) { try { File.AppendAllText(logPath, s + Environment.NewLine); } catch { } }
        try
        {
            File.WriteAllText(logPath, "");
            Directory.CreateDirectory(dir);
            var a = Path.Combine(dir, "douyin-cookies.txt");
            var b = Path.Combine(dir, "bilibili-cookies.txt");
            var merged = Path.Combine(dir, "all-cookies.txt");

            File.WriteAllText(a,
                "# Netscape HTTP Cookie File\n" +
                "#HttpOnly_.douyin.com\tTRUE\t/\tTRUE\t0\tsessionid\tabc123\n" +
                ".douyin.com\tTRUE\t/\tFALSE\t0\tuid\t987\n",
                new UTF8Encoding(false));
            File.WriteAllText(b,
                "# Netscape HTTP Cookie File\n" +
                "#HttpOnly_.douyin.com\tTRUE\t/\tTRUE\t0\tsessionid\tabc123\n" +
                ".bilibili.com\tTRUE\t/\tTRUE\t0\tSESSDATA\txyz\n",
                new UTF8Encoding(false));

            var count = BrowserSession.MergeCookieFiles(new[] { a, b }, merged);
            var text = File.ReadAllText(merged);
            Write($"MERGE count={count} hasHttpOnly={text.Contains("#HttpOnly_")} " +
                  $"hasSession={text.Contains("sessionid")} hasSessdata={text.Contains("SESSDATA")}");
            var mergeOk = count == 3 && text.Contains("#HttpOnly_") &&
                          text.Contains("sessionid") && text.Contains("SESSDATA");

            bool hasMore1, hasMore2;
            int status1, status2;
            DouyinFollowingParser.ParseInfo info1, info2;
            var list1 = DouyinFollowingParser.Parse(
                "{\"status_code\":\"0\",\"data\":{\"has_more\":1,\"follow_list\":[" +
                "{\"sec_user_id\":\"sec_v1\",\"nickname\":\"作者甲\",\"user\":{\"unique_id\":\"id001\"}}]}}",
                out hasMore1, out status1, out info1);
            var list2 = DouyinFollowingParser.Parse(
                "{\"status_code\":0,\"followings\":[" +
                "{\"user\":{\"sec_uid\":\"sec_v2\",\"nickname\":\"作者乙\",\"unique_id\":\"id002\"}}]}",
                out hasMore2, out status2, out info2);
            Write($"PARSE wrap={list1.Count}/{info1.ListField}/hasMore={hasMore1}/status={status1} " +
                  $"plain={list2.Count}/{info2.ListField}/status={status2}");
            var parseOk = list1.Count == 1 && list1[0].SecUid == "sec_v1" && list1[0].UniqueId == "id001" &&
                          hasMore1 && status1 == 0 && info1.ListField == "follow_list" &&
                          list2.Count == 1 && list2[0].SecUid == "sec_v2" && list2[0].Nickname == "作者乙";

            var ok = mergeOk && parseOk;
            Write(ok ? "OK" : "FAIL");
            return ok ? 0 : 1;
        }
        catch (Exception ex) { Write("FAIL " + ex); return 1; }
    }

    private static int FollowingStoreSelfTest()
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-following-test.log");
        void Write(string s) { try { File.AppendAllText(logPath, s + Environment.NewLine); } catch { } }
        try
        {
            File.WriteAllText(logPath, "");
            var dataPath = Path.Combine(Path.GetTempPath(), "svd-following-test.json");
            try { if (File.Exists(dataPath)) File.Delete(dataPath); } catch { }
            var store = new FollowingStore(dataPath);
            store.ClearCache(false); // 从干净状态开始（隔离临时文件）
            var a = new Models.FollowingEntry { SecUid = "sec_a", Nickname = "作者A", UniqueId = "a001" };
            var b = new Models.FollowingEntry { SecUid = "sec_b", Nickname = "作者B", UniqueId = "b002" };
            var added = store.MergeFollowList(new[] { a, b });
            Write($"MERGE added={added} total={store.Entries.Count}");
            store.SetSubscribed("sec_a", true);
            store.SetNote("sec_a", "测试备注");
            var sub = store.Entries.First(e => e.SecUid == "sec_a");
            Write($"SUB subscribed={sub.Subscribed} note={sub.Note}");

            var fresh1 = store.MarkAwemes("sec_a", new[] { "v1", "v2" });
            var fresh2 = store.MarkAwemes("sec_a", new[] { "v2", "v3" });
            Write($"AWEME fresh1={fresh1.Count} fresh2={fresh2.Count}");

            // 重新加载验证持久化
            var reloaded = new FollowingStore(dataPath);
            reloaded.Load();
            var r = reloaded.Entries.First(e => e.SecUid == "sec_a");
            var reloadedDownloaded = r.DownloadedIds.Count; // 先取值：ClearCache 会重置同一对象的集合
            Write($"RELOAD total={reloaded.Entries.Count} note={r.Note} downloaded={reloadedDownloaded}");

            // 再次合并：B 消失应标记取关，A 保留状态
            reloaded.MergeFollowList(new[] { new Models.FollowingEntry { SecUid = "sec_a", Nickname = "作者A" } });
            var ua = reloaded.Entries.First(e => e.SecUid == "sec_a");
            var ub = reloaded.Entries.First(e => e.SecUid == "sec_b");
            Write($"UNFOLLOW a.keep={ua.Subscribed} b.followed={ub.Followed}");

            reloaded.ClearCache(true);
            var kept = reloaded.Entries.First(e => e.SecUid == "sec_a");
            Write($"CLEARCACHE total={reloaded.Entries.Count} note={kept.Note} downloaded={kept.DownloadedIds.Count}");

            // ── 多平台隔离（v1.5.1）──
            // 1) B 站条目与抖音条目共存；合并 B 站列表不得把抖音条目误标取关 / 混在一起
            reloaded.MergeFollowList(FollowingPlatform.Douyin, new[]
            {
                new Models.FollowingEntry { Platform = FollowingPlatform.Douyin, SecUid = "sec_shared", Nickname = "抖音号主" }
            });
            reloaded.MergeFollowList(FollowingPlatform.Bilibili, new[]
            {
                new Models.FollowingEntry { Platform = FollowingPlatform.Bilibili, SecUid = "10086", Nickname = "B站UP" },
                new Models.FollowingEntry { Platform = FollowingPlatform.Bilibili, SecUid = "10087", Nickname = "B站UP2" }
            });
            reloaded.SetNote(FollowingPlatform.Bilibili, "10086", "跨平台备注");
            var bili1 = reloaded.Entries.First(e => e.PlatformKey == FollowingPlatform.Bilibili && e.SecUid == "10086");
            var dyShared = reloaded.Entries.First(e => e.PlatformKey == FollowingPlatform.Douyin && e.SecUid == "sec_shared");
            var dyA = reloaded.Entries.First(e => e.PlatformKey == FollowingPlatform.Douyin && e.SecUid == "sec_a");

            // 2) 不完整合并（markMissing=false）不得把未出现的 B 站博主标成已取关
            reloaded.MergeFollowList(FollowingPlatform.Bilibili, new[]
            {
                new Models.FollowingEntry { Platform = FollowingPlatform.Bilibili, SecUid = "10086", Nickname = "B站UP改名" }
            }, false);
            var bili2Partial = reloaded.Entries.First(e => e.PlatformKey == FollowingPlatform.Bilibili && e.SecUid == "10087");
            var partialKept = bili2Partial.Followed && bili1.Nickname == "B站UP改名" && bili1.Note == "跨平台备注";

            // 3) 完整合并才把未出现的同平台条目标记取关，且仍不影响其它平台
            reloaded.MergeFollowList(FollowingPlatform.Bilibili, new[]
            {
                new Models.FollowingEntry { Platform = FollowingPlatform.Bilibili, SecUid = "10086", Nickname = "B站UP" }
            }, true);
            var bili2Gone = reloaded.Entries.First(e => e.PlatformKey == FollowingPlatform.Bilibili && e.SecUid == "10087");
            var platformOk = bili1.ProfileUrl == "https://space.bilibili.com/10086"
                             && dyShared.Followed && dyShared.ProfileUrl == "https://www.douyin.com/user/sec_shared"
                             && dyA.PlatformKey == FollowingPlatform.Douyin && bili1.Note == "跨平台备注"
                             && partialKept && !bili2Gone.Followed
                             && !reloaded.Entries.Any(e => e.SecUid == "sec_shared" && e.PlatformKey == FollowingPlatform.Bilibili);
            Write($"PLATFORM biliUrl={bili1.ProfileUrl} dySharedFollowed={dyShared.Followed} partialKept={partialKept} bili2Gone={!bili2Gone.Followed}");

            // 4) 主页链接识别三个平台（顺序：小红书先于抖音，避免 /user/profile/ 误判）
            string dp, di, du;
            var urlOk =
                FollowingPlatform.TryParseProfileInput("https://www.douyin.com/user/MS4wLjABAAAAxyz123", out dp, out di, out du)
                && dp == FollowingPlatform.Douyin && di == "MS4wLjABAAAAxyz123" && du.StartsWith("https://www.douyin.com/user/")
                && FollowingPlatform.TryParseProfileInput("https://space.bilibili.com/568268570?spm_id_from=333", out dp, out di, out du)
                && dp == FollowingPlatform.Bilibili && di == "568268570" && du == "https://space.bilibili.com/568268570"
                && FollowingPlatform.TryParseProfileInput("https://www.xiaohongshu.com/user/profile/6a8f9587000000001f01c0ad?xsec_token=abc", out dp, out di, out du)
                && dp == FollowingPlatform.Xiaohongshu && di == "6a8f9587000000001f01c0ad"
                && !FollowingPlatform.TryParseProfileInput("https://example.com/whatever", out dp, out di, out du);
            Write($"URL ok={urlOk}");

            // 5) B 站关注接口 JSON 解析
            int biliTotal;
            var biliList = BilibiliFollowingClient.ParseFollowingsJson(
                "{\"code\":0,\"data\":{\"total\":2,\"list\":[" +
                "{\"mid\":10086,\"uname\":\"UP1\",\"face\":\"http://i0.hdslb.com/a.jpg\"}," +
                "{\"mid\":10087,\"uname\":\"UP2\",\"face\":\"\"}]}}", out biliTotal);
            var biliParseOk = biliTotal == 2 && biliList.Count == 2 &&
                              biliList[0].PlatformKey == FollowingPlatform.Bilibili &&
                              biliList[0].SecUid == "10086" && biliList[0].Nickname == "UP1" &&
                              biliList[1].SecUid == "10087";
            Write($"BILIPARSE total={biliTotal} count={biliList.Count} ok={biliParseOk}");

            // 6) 旧版 following.json（无 platform 字段）按抖音兼容读取
            var legacyPath = Path.Combine(Path.GetTempPath(), "svd-following-legacy-" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(legacyPath,
                "[{\"SecUid\":\"sec_legacy\",\"Nickname\":\"老数据\",\"Subscribed\":true,\"DownloadedIds\":[\"v1\"]}]");
            var legacyStore = new FollowingStore(legacyPath);
            legacyStore.Load();
            var legacyOk = legacyStore.Entries.Count == 1 &&
                           legacyStore.Entries[0].PlatformKey == FollowingPlatform.Douyin &&
                           legacyStore.Entries[0].ProfileUrl == "https://www.douyin.com/user/sec_legacy";
            Write($"LEGACY ok={legacyOk}");
            try { File.Delete(legacyPath); } catch { }

            // 恢复干净状态
            reloaded.ClearCache(false);

            var ok = added == 2 && sub.Subscribed && fresh1.Count == 2 && fresh2.Count == 1
                     && reloadedDownloaded == 3 && ua.Subscribed && !ub.Followed
                     && kept.Note == "测试备注" && kept.DownloadedIds.Count == 0
                     && platformOk && urlOk && biliParseOk && legacyOk;
            Write(ok ? "OK" : "FAIL");
            return ok ? 0 : 1;
        }
        catch (Exception ex) { Write("FAIL " + ex); return 1; }
    }

    private static async Task<int> PrepareToolsAsync()
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-prepare-tools.log");
        try { File.WriteAllText(logPath, ""); } catch { /* ignore */ }
        void Write(string line)
        {
            try { File.AppendAllText(logPath, line + Environment.NewLine); } catch { /* ignore */ }
        }

        var log = new Progress<string>(Write);
        try
        {
            var tools = new ToolBootstrapper();
            await tools.EnsureAsync(log, CancellationToken.None);
            Write("OK " + tools.ToolsDir);
            return 0;
        }
        catch (Exception ex) { Write("FAIL " + ex); return 1; }
    }

    private static async Task<int> SelfTestAsync(string url)
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-selftest.log");
        try { File.WriteAllText(logPath, ""); } catch { /* ignore */ }
        void Write(string line)
        {
            try { File.AppendAllText(logPath, line + Environment.NewLine); } catch { /* ignore */ }
        }

        var log = new Progress<string>(Write);
        var service = new YtDlpService();
        var outDir = Path.Combine(Path.GetTempPath(), "svd-selftest");
        try
        {
            Write("URL " + url);
            await service.EnsureToolsAsync(log, CancellationToken.None);
            var info = await service.GetInfoAsync(url, "none", CancellationToken.None);
            Write($"INFO id={info.Id} platform={YtDlpService.DetectPlatform(info.WebpageUrl)}");
            Write($"INFO title={info.Title}");
            Write($"INFO author={info.Uploader} published={info.PublishedAt:yyyy-MM-dd} duration={info.DurationSeconds}");
            Write($"INFO heights={string.Join(",", info.Heights.Distinct().OrderByDescending(h => h))}");

            Directory.CreateDirectory(outDir);
            var lastPct = -1;
            var progress = new Progress<DownloadProgress>(p =>
            {
                var pct = (int)p.Percent;
                if (pct == lastPct) return;
                lastPct = pct;
                Write($"DL {pct}% {p.Speed} eta={p.Eta}");
            });
            var relative = YtDlpService.BuildRelativePath(info.Uploader, info.Title, info.Id, info.PublishedAt);
            await service.DownloadAsync(url, outDir, "best", "none", progress, log, CancellationToken.None, relative);
            foreach (var file in Directory.EnumerateFiles(outDir, "*", SearchOption.AllDirectories))
                Write($"FILE {file} {new FileInfo(file).Length:N0} bytes");
            Write("OK");
            return 0;
        }
        catch (Exception ex) { Write("FAIL " + ex); return 1; }
    }

    private static async Task<int> DouyinTestAsync(string url, int seconds)
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-douyin-test.log");
        try { File.WriteAllText(logPath, ""); } catch { /* ignore */ }
        void Write(string line)
        {
            try { File.AppendAllText(logPath, line + Environment.NewLine); } catch { /* ignore */ }
        }

        var window = new UiDouyinProfileForm(url, 50, null, null, "") { AutoStart = true };
        var stopped = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        window.ReadingStopped += (_, _) => stopped.TrySetResult(true);
        Write("URL " + url);
        window.Show();

        var finished = await Task.WhenAny(stopped.Task, Task.Delay(TimeSpan.FromSeconds(seconds)));
        Write($"RESULT items={window.Items.Count} images={window.ImagePostCount} filtered={window.FilteredCount}");
        foreach (var item in window.Items.Take(10))
            Write($"ITEM {item.Id} | {item.Published:yyyy-MM-dd} | {item.Author} | variants={item.Variants.Count} | {item.Title}");

        try
        {
            var cookie = await window.ExportCookiesAsync();
            var file = new FileInfo(cookie);
            Write($"COOKIE {cookie} {(file.Exists ? file.Length : 0)} bytes");
        }
        catch (Exception ex) { Write("COOKIE FAIL " + ex.Message); }
        Write(finished == stopped.Task ? "OK stopped" : "TIMEOUT");

        try
        {
            var jsonPath = Path.Combine(Path.GetTempPath(), "svd-douyin-last.json");
            File.WriteAllText(jsonPath, window.LastJson);
            Write("JSON " + jsonPath + " " + window.LastJson.Length + " chars");
        }
        catch (Exception ex) { Write("JSON FAIL " + ex.Message); }
        try { window.Close(); } catch { /* ignore */ }
        return window.Items.Count > 0 ? 0 : 1;
    }

    private static int FollowingUiSelfTest(string shotPath = null)
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-following-ui-selftest.log");
        void Write(string s)
        {
            Console.WriteLine(s);
            try { File.AppendAllText(logPath, s + Environment.NewLine); } catch { }
        }
        try
        {
            File.WriteAllText(logPath, "");
            using (var form = new UiFollowingManagerForm())
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-4000, -4000);
                form.Show();
                Application.DoEvents();
                Application.DoEvents();

                var panel = form.LayoutBoundsForTest(out var status, out var note, out var action);
                Write($"PANEL {panel}");
                Write($"STATUS {status}");
                Write($"NOTE {note}");
                Write($"ACTION {action}");

                // 只断言「布局无重叠 / 无裁切」；窗口实际宽度会随 CI runner 的字体与 DPI 缩放
                // （CI 上 minimum 外框 1040 → client 1028），不能对 ClientRectangle.Width 硬编码 1040。
                var ok = status.Top >= panel.Top && status.Bottom <= panel.Bottom &&
                         note.Top >= status.Bottom - 1 && note.Bottom <= action.Top + 1 &&
                         action.Top >= note.Bottom - 1 && action.Bottom <= panel.Bottom &&
                         status.Right <= panel.Right + 1 && note.Right <= panel.Right + 1 &&
                         action.Right <= panel.Right + 1 &&
                         note.Height >= 24 && action.Height >= 24 && status.Height >= 18 &&
                         panel.Width >= 900;
                Write(ok ? "OK" : "FAIL");
                if (!string.IsNullOrWhiteSpace(shotPath))
                {
                    try
                    {
                        using (var bmp = new Bitmap(form.Width, form.Height))
                        {
                            form.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                            bmp.Save(shotPath, System.Drawing.Imaging.ImageFormat.Png);
                            Write("SHOT " + shotPath);
                        }
                    }
                    catch (Exception ex) { Write("SHOTFAIL " + ex.Message); }
                }
                form.Close();
                return ok ? 0 : 1;
            }
        }
        catch (Exception ex) { Write("FAIL " + ex); return 1; }
    }

    private static async Task<int> FollowingSyncTestAsync(int seconds)
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-following-sync-test.log");
        try { File.WriteAllText(logPath, ""); } catch { /* ignore */ }
        void Write(string s) { try { File.AppendAllText(logPath, s + Environment.NewLine); } catch { } }
        var form = new UiFollowingSyncForm { Headless = true, AutoStart = false, ShowInTaskbar = false };
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        form.LogLine += Write;
        form.Completed += (_, _) => done.TrySetResult(true);
        await form.StartAsync();
        var finished = await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(seconds)));
        Write($"RESULT items={form.Items.Count} expected={form.ExpectedTotal} complete={form.IsComplete} api={form.ApiResponses}");
        Write($"DIAG {form.Diagnostics}");
        Write(finished == done.Task ? "DONE" : "TIMEOUT");
        var ok = finished == done.Task && form.Items.Count > 0;
        try { form.Close(); } catch { /* ignore */ }
        return ok ? 0 : 1;
    }

    private static async Task<int> BilibiliFollowTestAsync(string cookieFile)
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-bili-follow-test.log");
        try { File.WriteAllText(logPath, ""); } catch { /* ignore */ }
        void Write(string s) { try { File.AppendAllText(logPath, s + Environment.NewLine); } catch { } }
        try
        {
            var log = new Progress<string>(Write);
            var res = await BilibiliFollowingClient.FetchAsync(cookieFile, log, CancellationToken.None);
            Write($"RESULT user={res.UserName} mid={res.UserId} total={res.Total} entries={res.Entries.Count}");
            foreach (var e in res.Entries.Take(5))
                Write($"ITEM {e.SecUid} | {e.Nickname} | {e.ProfileUrl}");
            return res.Entries.Count > 0 ? 0 : 1;
        }
        catch (Exception ex) { Write("FAIL " + ex); return 1; }
    }

    private static async Task<int> DouyinHeadlessTestAsync(string url, int seconds)
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-douyin-headless-test.log");
        try { File.WriteAllText(logPath, ""); } catch { /* ignore */ }
        void Write(string line)
        {
            try { File.AppendAllText(logPath, line + Environment.NewLine); } catch { /* ignore */ }
        }

        Write("URL " + url);
        var window = new UiDouyinProfileForm(url, 100, null, null, "")
        {
            Headless = true, AutoStart = false, ShowInTaskbar = false
        };
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        window.LogLine += Write;
        window.Completed += (_, _) => done.TrySetResult(true);
        await window.StartAsync();

        var finished = await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(seconds)));
        Write($"RESULT items={window.Items.Count} images={window.ImagePostCount} filtered={window.FilteredCount}");
        foreach (var item in window.Items.Take(10))
            Write($"ITEM {item.Id} | {item.Published:yyyy-MM-dd} | {item.Author} | variants={item.Variants.Count} | {item.Title}");
        Write(finished == done.Task ? "OK stopped" : "TIMEOUT");
        try { window.Close(); } catch { /* ignore */ }
        return window.Items.Count > 0 ? 0 : 1;
    }

    private static async Task<int> DouyinLinkTestAsync(string url, string outDir, string quality)
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-douyin-link-test.log");
        try { File.WriteAllText(logPath, ""); } catch { /* ignore */ }
        void Write(string line)
        {
            try { File.AppendAllText(logPath, line + Environment.NewLine); } catch { /* ignore */ }
        }

        Write("URL " + url);
        Write("QUALITY " + quality);
        var dialog = new UiDouyinResolveForm(new[] { url }) { AutoClose = true };
        dialog.ShowDialog();
        Write($"DIALOG results={dialog.Results.Count} failed={dialog.Failed.Count}");
        if (!dialog.Results.TryGetValue(url, out var video))
        {
            Write("FAIL no detail");
            return 1;
        }

        Write($"VIDEO {video.Id} | {video.Published:yyyy-MM-dd} | {video.Author} | {video.Title}");
        foreach (var v in video.Variants)
            Write($"VARIANT {v.Label} {v.Width}x{v.Height} br={v.Bitrate} h265={v.IsH265} hdr={v.IsHdr}");

        Directory.CreateDirectory(outDir);
        var ext = quality == "audio" ? "mp3" : "mp4";
        var name = YtDlpService.SanitizeFileName(video.Title, 40) + "." + ext;
        var target = Path.Combine(outDir, name);
        var progress = new Progress<DownloadProgress>(_ => { });
        try
        {
            var picked = await DouyinDownloader.DownloadAsync(
                video.Variants, quality, target, progress, CancellationToken.None,
                new ToolBootstrapper().FfmpegPath);
            Write($"PICKED {picked.Label} {picked.Width}x{picked.Height}");
            Write($"FILE {target} {new FileInfo(target).Length:N0} bytes");
            return new FileInfo(target).Length > 1024 ? 0 : 1;
        }
        catch (Exception ex) { Write("FAIL " + ex); return 1; }
    }

    private sealed class SyncProgress<T> : IProgress<T>
    {
        private readonly Action<T> _action;
        public SyncProgress(Action<T> action) { _action = action; }
        public void Report(T value) => _action(value);
    }

    private static async Task<int> DouyinResumeTestAsync(string url, string outDir)
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-douyin-resume-test.log");
        try { File.WriteAllText(logPath, ""); } catch { /* ignore */ }
        void Write(string line)
        {
            try { File.AppendAllText(logPath, line + Environment.NewLine); } catch { /* ignore */ }
        }
        static void Delete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { /* ignore */ }
        }

        try
        {
            Write("URL " + url);
            var dialog = new UiDouyinResolveForm(new[] { url }) { AutoClose = true };
            dialog.ShowDialog();
            if (!dialog.Results.TryGetValue(url, out var video))
            {
                Write("FAIL no detail");
                return 1;
            }
            Write($"VIDEO {video.Id} variants={video.Variants.Count}");

            Directory.CreateDirectory(outDir);
            var target = Path.Combine(outDir, "resume-test.mp4");
            var part = target + ".part";
            var meta = target + ".part.meta";
            Delete(target); Delete(part); Delete(meta);

            using (var cts = new CancellationTokenSource())
            {
                var firstReport = true;
                var cancelProgress = new SyncProgress<DownloadProgress>(p =>
                {
                    Write($"P1 {p.Percent:0.0}% {p.Speed}");
                    if (firstReport && p.Percent >= 20)
                    {
                        firstReport = false;
                        Write("P1 cancel requested");
                        cts.Cancel();
                    }
                });
                var log = new SyncProgress<string>(m => Write("LOG " + m));
                try
                {
                    await DouyinDownloader.DownloadAsync(
                        video.Variants, "best", target, cancelProgress, cts.Token, log: log);
                    Write("WARN phase1 finished before cancel (file too small?)");
                }
                catch (OperationCanceledException) { Write("P1 cancelled"); }

                var partLength = File.Exists(part) ? new FileInfo(part).Length : 0;
                var hasMeta = File.Exists(meta);
                Write($"PART bytes={partLength} meta={hasMeta}");
                if (partLength < 1024 || !hasMeta)
                {
                    Write("FAIL no resumable part kept");
                    return 1;
                }

                var sawResume = false;
                var resumeLog = new SyncProgress<string>(m =>
                {
                    Write("LOG2 " + m);
                    if (m.Contains("处继续")) sawResume = true;
                });
                var progress2 = new SyncProgress<DownloadProgress>(p => Write($"P2 {p.Percent:0.0}% {p.Speed}"));
                await DouyinDownloader.DownloadAsync(
                    video.Variants, "best", target, progress2, CancellationToken.None, log: resumeLog);

                var finalLength = File.Exists(target) ? new FileInfo(target).Length : 0;
                var cleanedUp = !File.Exists(part) && !File.Exists(meta);
                Write($"FINAL bytes={finalLength}");
                Write($"RESUME {sawResume}");
                Write($"CLEANUP {cleanedUp}");
                if (!sawResume) { Write("FAIL resume log not seen"); return 1; }
                if (finalLength <= partLength) { Write("FAIL final file not larger than cached part"); return 1; }
                if (!cleanedUp) { Write("FAIL temp files not cleaned"); return 1; }
                Write("OK");
                return 0;
            }
        }
        catch (Exception ex) { Write("FAIL " + ex); return 1; }
    }

    private static async Task<int> DouyinBatchTestAsync(string profileUrl, string outDir, int max)
    {
        var logPath = Path.Combine(Path.GetTempPath(), "svd-douyin-batch-test.log");
        try { File.WriteAllText(logPath, ""); } catch { /* ignore */ }
        void Write(string line)
        {
            try { File.AppendAllText(logPath, line + Environment.NewLine); } catch { /* ignore */ }
        }

        var historyPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ShortVideoDownloader", "history.json");
        var original = File.Exists(historyPath) ? File.ReadAllBytes(historyPath) : null;
        try
        {
            Write($"URL {profileUrl} max={max}");
            var window = new UiDouyinProfileForm(profileUrl, max, null, null, "") { AutoStart = true };
            var stopped = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            window.ReadingStopped += (_, _) => stopped.TrySetResult(true);
            window.Show();
            await Task.WhenAny(stopped.Task, Task.Delay(TimeSpan.FromSeconds(60)));

            var entries = window.Items.Take(max).ToList();
            Write($"PROFILE read={window.Items.Count} take={entries.Count}");
            try { window.Close(); } catch { /* ignore */ }

            var queue = new ObservableCollection<DownloadItem>();
            foreach (var entry in entries)
            {
                queue.Add(new DownloadItem
                {
                    Url = entry.Url, VideoId = entry.Id, Title = entry.Title, Author = entry.Author,
                    Platform = entry.Platform, Published = entry.Published, Variants = entry.Variants
                });
            }

            var manager = new DownloadManager(new YtDlpService(), new HistoryStore(), queue);
            var progress = new Progress<BatchProgress>(_ => { });
            var log = new Progress<string>(Write);
            for (var round = 1; round <= 2; round++)
            {
                if (round == 2)
                    foreach (var item in queue) item.Status = "等待";
                await manager.RunAsync(outDir, "720", "none", null, null, "", progress, log, CancellationToken.None);
                foreach (var item in queue)
                {
                    var size = File.Exists(item.FilePath)
                        ? new FileInfo(item.FilePath).Length.ToString("N0") : "-";
                    Write($"ROUND{round} {item.Status} | {size} | {item.FilePath} | {item.Error}");
                }
            }
            var allSkipped = queue.Count > 0 && queue.All(i => i.Status == "跳过(已下载)");
            Write(allSkipped ? "OK skip works" : "WARN second round did not skip");
            return allSkipped ? 0 : 1;
        }
        catch (Exception ex) { Write("FAIL " + ex); return 1; }
        finally
        {
            try
            {
                if (original != null) File.WriteAllBytes(historyPath, original);
                else if (File.Exists(historyPath)) File.Delete(historyPath);
            }
            catch { /* ignore */ }
        }
    }
}
