using System;
using System.IO;
using System.Reflection;
using System.Text;

namespace VideoDownloader.Services
{
    /// <summary>
    /// 版本号与更新日志的唯一来源（v1.1.0 起）。
    ///
    /// 【版本迭代铁律】任何一次代码/功能/修复更新都必须：
    ///   1. 递增此处的 Version（并同步 csproj 的 Version / AssemblyVersion / FileVersion）；
    ///   2. 在 CHANGELOG.md 顶部追加对应版本的更新日志（日期 + 变更项）；
    ///   3. 界面标题 Theme.AppTitle 与设置页版本标签会自动读取本类，无需重复硬编码。
    /// </summary>
    public static class AppVersion
    {
        /// <summary>当前语义化版本。发布时递增：修复=补丁号，功能=次版本号，架构=主版本号。</summary>
        public const string Version = "1.5.1";

        /// <summary>本版发布日期（yyyy-MM-dd）。</summary>
        public const string Released = "2027-01-01";

        /// <summary>本版一句话摘要，用于 --version 与关于界面。</summary>
        public const string Summary =
            "修复订阅关注布局与同步：订阅管理窗口改为按平台（抖音 / 小红书 / B 站）分开，修复备注输入行被按钮行遮盖；抖音关注同步改为小步滚动弹窗列表并去重、按总数校验，完整读取全部关注（实测 144/144）；新增 B 站关注列表同步。";

        public static string Display => "v" + Version;

        /// <summary>程序集版本（由 csproj 同步写入），用于自检比对。</summary>
        public static string AssemblyVersionText
        {
            get
            {
                try { return Assembly.GetExecutingAssembly().GetName().Version.ToString(); }
                catch { return Version + ".0"; }
            }
        }

        /// <summary>查找 CHANGELOG.md：优先 exe 同目录，其次逐级向上找项目根（便于开发期直接运行）。</summary>
        public static string ChangelogPath
        {
            get
            {
                var dir = AppDomain.CurrentDomain.BaseDirectory;
                for (var i = 0; i < 6; i++)
                {
                    var candidate = Path.Combine(dir, "CHANGELOG.md");
                    if (File.Exists(candidate)) return candidate;
                    var parent = Directory.GetParent(dir);
                    if (parent == null) break;
                    dir = parent.FullName;
                }
                return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "CHANGELOG.md");
            }
        }

        public static string ReadChangelog()
        {
            try
            {
                var path = ChangelogPath;
                if (File.Exists(path)) return File.ReadAllText(path, Encoding.UTF8);
            }
            catch { /* 回退到内嵌摘要 */ }
            return FallbackChangelog;
        }

        /// <summary>找不到日志文件时的兜底内容，保证"更新日志"入口永远有东西可看。</summary>
        public const string FallbackChangelog =
            "# 更新日志\n\n" +
            "## v1.5.1 (2027-01-01)\n" +
            "- 布局修复：订阅关注窗口底部「备注输入行」原被操作按钮行遮盖，改为三行固定高度的 TableLayoutPanel；顶部改为「平台页签 + 工具栏」两行，窗口最小尺寸调整为 1040×700。\n" +
            "- 订阅关注按平台分开：新增平台字段（兼容旧 following.json 按抖音读取），抖音 / 小红书 / B 站各自独立列表、独立订阅/备注/暂停/删除，互不影响；Windows 与 macOS 均支持页签切换，手动添加自动识别三平台主页链接。\n" +
            "- 抖音关注同步修复：弹窗列表改为小步增量滚动（一次跳到底只会加载 1 页），hook 与网络层重复捕获的同一响应去重，结果只采信接口并按页面「关注 N」总数 / 最后一页校验完整性；不再把 DOM 里混入的推荐用户当作关注（实测 144/144，接口 8 页）。\n" +
            "- 新增 B 站关注列表同步：使用已登录 Cookie 调官方接口自动翻页（实测 100/100）；未读完整时只增量补充，不把未出现的博主误标「已取关」。\n" +
            "- 新增 `--following-ui-selftest`（订阅窗口布局无重叠自检，已加入 Windows CI）。\n\n" +
            "## v1.5.0 (2027-01-01)\n" +
            "- 新增小红书登录 + 下载：内置 SSR 解析器（yt-dlp 无小红书提取器），支持视频笔记无水印直链（多清晰度 / 备用 CDN / 断点续传 / 仅音频）与图文笔记原图整组下载（01.jpg…），兼容 xhslink 短链、桌面端与移动端两种数据结构，桌面 UA 被跳登录时自动回退移动 UA。\n" +
            "- 新增 Bilibili 登录 + 下载：沿用 yt-dlp 完整提取链路（视频 / 合集 / UP 主主页），登录 Cookie（SESSDATA 等）解锁 1080P 高清。\n" +
            "- 修复小红书登录判定：只认 `web_session`，不再把游客也有的 `a1` / `gid` 误判为已登录。\n" +
            "- macOS 首页 Cookie 源新增「已登录的全局 Cookie」并作为登录后的默认项，与 Windows 端「一次登录，全软件生效」对齐。\n" +
            "- 新增 `--xhs-selftest`（离线解析夹具）与 `--xhs-url-test`（在线解析 + 下载自检）。\n\n" +
            "## v1.4.1 (2026-12-23)\n" +
            "- 修复关注列表同步：抖音 2026 新版个人主页移除了 `showTab=follow` 标签页，入口改为点击主页「关注 N」统计块（`data-e2e=user-info-follow`），并等待关注数渲染后再点击；滚动分页与 DOM 兜底同步增强。\n" +
            "- 新增防误覆盖保护：未捕获到关注列表接口响应时禁止保存残缺结果，避免把已有博主误标「已取关」。\n" +
            "- 修复旧版 Windows 自动更新误下载 macOS 包：Release 资产上传顺序改为 win-x64 优先，让 v1.3.4 及更早版本也能顺利升级到修复版。\n" +
            "- 修复交叉发布产物 `dist/` 污染 Windows net48 编译（CS1069 / CS7069）。\n\n" +
            "## v1.4.0 (2026-12-03)\n" +
            "- 新增 macOS 版：独立工程 `mac/`，Avalonia 11 + net8.0，支持 osx-arm64（Apple Silicon）与 osx-x64（Intel），青紫玻璃主题与 Windows 版对齐。\n" +
            "- 核心业务逻辑抽到 `core/VideoDownloader.Core.csproj`，Windows（net48）与 macOS（net8.0）链接编译同一份源码，不再复制粘贴。\n" +
            "- macOS 登录改为系统浏览器 Cookie（Safari / Chrome / Firefox）+ 导入 cookies.txt 双路径；平台页补齐浏览器选择。\n" +
            "- 追更弹层与增量入队在 macOS 端完整对等：任务数量 5/10/20/50/100/全部、画质选择、历史排重、新增作品自动进首页队列。\n" +
            "- 新增 `--selftest` / `--gui-selftest` / `--prepare-tools` 命令行自检，GitHub Actions macOS runner 真机构建与验证。\n" +
            "- 修复：抖音图标资源误用 TikTok logo；Windows 平台图标别名 `douyin → tiktok` 一并纠正。\n" +
            "- 修复：下载相对路径硬编码 Windows 反斜杠，macOS 上产出错误文件名。\n\n" +
            "## v1.3.4 (2026-12-03)\n" +
            "- 修复任务栏图标偶发消失：图标改为嵌入的多尺寸 app.ico（16~256px 青紫渐变下载箭头），运行时从资源流加载，不再依赖 `Icon.FromHandle(GetHicon())` 的临时句柄。\n" +
            "- 任务栏、窗口标题栏、Alt+Tab 与资源管理器 exe 图标统一为同一套多尺寸图标，DPI 缩放下不再空白。\n\n" +
            "## v1.3.3 (2026-12-03)\n" +
            "- 运行日志栏收进右侧内容区底部，不再覆盖左侧导航栏：新增页面宿主容器隔离切页层级，侧栏完整延伸到底部。\n\n" +
            "## v1.3.2 (2026-12-03)\n" +
            "- 界面移植青紫玻璃主题：主色/文字/边框/圆角等主题令牌对齐 UI 原型；侧栏卡片更紧凑。\n" +
            "- 七个平台页改为居中单平台登录卡：品牌图标、名称、域名、登录状态、状态/账号/Cookie/最近同步统计、登录/刷新 Cookie/退出登录与说明，功能接真实 Cookie 链路。\n" +
            "- 修复哔哩哔哩导航图标在登录卡上缺失（补 bili → bilibili 资源别名）。\n\n" +
            "## v1.3.1 (2026-12-02)\n" +
            "- 提交增量更新前弹出配置层：任务数量 5/10/20/50/100/全部，画质 原画/1280/1080/720。\n" +
            "- 无下载记录时按所选数量与画质读取作者主页；已在下载历史或队列中的作品自动跳过，并写入全局日志。\n\n" +
            "## v1.3.0 (2026-12-02)\n" +
            "- 任务中心作者档案上移到队列明细上方；每个作者头像下方新增「提交增量更新」按钮，点击后后台读取新增作品并加入队列。\n" +
            "- 运行日志改为全局共享底栏，切换任何页面都能看到实时抓取日志，不再只停留在首页。\n" +
            "- 移除任务中心无用的「操作」卡片与底部取消/重试/打开目录工具条。\n" +
            "- 修复 v1.2.9 遗留问题：命令行语言自检模拟点击菜单仍会经主窗体回调把测试语言写入 settings.ini；现在自检一律禁止保存语言偏好。\n\n" +
            "## v1.2.9 (2026-12-02)\n" +
            "- 修复多语言自检把测试语言（ko）写回 settings.ini，导致下次打开软件变韩文。\n\n" +
            "## v1.2.8 (2026-12-01)\n" +
            "- 所有后台读取（头像追更、作者主页、收藏/喜欢、关注同步）的抓取日志直接推送到主窗口「运行日志」面板，不再弹出独立日志窗口。\n" +
            "- 打开软件默认简体中文：settings.ini 中非法或遗留的语言值一律回退 zh-CN。\n" +
            "- 作品读取增加「加载更多/查看更多」自动点击与列表定向滚动，空转阈值放宽，尽量读完整个主页。\n\n" +
            "## v1.2.7 (2026-12-01)\n" +
            "- 修复头像追更读到 0 条：合集/详情接口的 has_more=0 不再被当成作品列表而提前终止读取。\n" +
            "- 后台读取改为等主页导航完成后主动切到“作品”标签再滚动，避免作品接口尚未发出就空转停止。\n\n" +
            "## v1.2.6 (2026-12-01)\n" +
            "- 任务档案作者头像可直接点击：自动订阅该作者，后台读取主页作品，把已下载历史排除后的新增视频加入队列。\n" +
            "- 订阅角标显示追更状态（↻ 可追更 / ✓ 已订阅），鼠标悬停有操作提示。\n" +
            "- 新增 --author-chase-selftest：验证历史排重、新增判定与重复检查不重复入队。\n\n" +
            "## v1.2.5 (2026-12-01)\n" +
            "- 修复最大化后主工作区顶栏被裁掉：无边框 MDI 子窗体改为按 MdiClient 客户区精确贴合。\n" +
            "- 语言按钮与下拉列表改为按当前界面语言翻译显示，中文界面下不再出现「한국어」等外语。\n" +
            "- MDI 宿主「窗口」菜单纳入多语言。\n\n" +
            "## v1.2.4 (2026-12-01)\n" +
            "- 修复语言切换不彻底：平台页副标题、功能说明、卡片标题、按钮、任务中心表头/统计、设置页、更新提示与队列状态全部改为随语言实时刷新。\n" +
            "- 新增 --lang-pages-selftest：切换到英文/日文/韩文后扫描主窗体全部文本，防止写死中文残留。\n\n" +
            "## v1.2.3 (2026-12-01)\n" +
            "- 修复快速连续切换语言时，旧弹层未销毁仍拦截点击，导致选择回调丢失。\n" +
            "- 自动更新接入 GitHub Releases：仓库内置、默认开启，可直接下载更新包。\n" +
            "- 修复版本比较不识别 v 前缀；修复 GitHub API 缓存导致收不到更新提示。\n\n" +
            "## v1.2.1 (2026-11-30)\n" +
            "- 修复切换语言崩溃：弹层关闭请求发出后窗体尚未销毁的窗口期，回调读到了已置空的字段。\n" +
            "- 窗口标题版本号改为实时读取 AppVersion，不再硬编码。\n" +
            "- 新增崩溃日志（crash.log）与多语言切换自检 --lang-selftest。\n\n" +
            "## v1.2.0 (2026-11-30)\n" +
            "- 单例运行 + MDI 多文档窗口（仅登录窗口为独立顶层窗口）。\n" +
            "- 列表读取后台化，实时日志窗口显示抓取数据；修复关注标签被反复点击导致接口不请求。\n" +
            "- 队列标题栏全选复选框、最多条数“不限量”、登录按钮状态化、新增小红书平台。\n" +
            "- 任务档案显示已下载抖音作者头像。\n";

        /// <summary>命令行 --version 输出。</summary>
        public static string Describe()
            => $"短视频下载器 {Display} ({Released}) / assembly {AssemblyVersionText}\n{Summary}\n更新日志：{ChangelogPath}";
    }
}
