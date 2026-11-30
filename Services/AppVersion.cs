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
        public const string Version = "1.2.2";

        /// <summary>本版发布日期（yyyy-MM-dd）。</summary>
        public const string Released = "2026-12-01";

        /// <summary>本版一句话摘要，用于 --version 与关于界面。</summary>
        public const string Summary =
            "自动更新接入 GitHub Releases：仓库内置默认开启，支持发行说明展示与更新包直接下载。";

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
            "## v1.2.2 (2026-12-01)\n" +
            "- 自动更新接入 GitHub Releases：仓库内置为 amygoTV/ShortVideoDownloader，默认开启。\n" +
            "- 更新提示展示发行说明，可直接下载 win-x64 更新包（不覆盖运行中的 exe）。\n" +
            "- 修复版本比较不识别 v 前缀；修复 GitHub API 缓存导致收不到更新提示。\n" +
            "- 新增自检 --update-selftest（真实调用 GitHub API 校验）。\n\n" +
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
