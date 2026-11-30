# 更新日志 / CHANGELOG

> **版本迭代规则（强制）**：本项目每一次更新（功能、修复、重构、UI 调整）都必须
> ① 递增 `Services/AppVersion.cs` 的 `Version`（修复 → 补丁号，功能 → 次版本号，架构 → 主版本号）；
> ② 同步 `VideoDownloader.csproj` 的 `Version` / `AssemblyVersion` / `FileVersion`；
> ③ 在本文件顶部按同样格式追加一条记录（版本号 + 日期 + 变更明细 + 影响范围）。
> 界面标题、设置页版本标签、自检 `--version` 均自动读取 `AppVersion`，不得再硬编码版本号。

---

## v1.2.3 (2026-12-01)

**主题：修复快速连续切换语言时弹层拦截点击**

### 修复
- **快速连续切换语言时选择回调丢失**：`Form.Close()` 走 `PostMessage(WM_CLOSE)`，异步生效；
  旧版只 Close 不 Hide，弹层在真正销毁前仍然可见、仍能接收点击 —— 下一次点击会落到
  「上一个尚未销毁的弹层」上，导致回调不触发或语言切换错乱（Release 版实测约 1/4 概率复现）。
  修复：三个弹层统一改为「先 Hide（同步，立即失效）再 Close」。

---

## v1.2.2 (2026-12-01)

**主题：自动更新接入 GitHub Releases**

### 新增
- **自动更新默认开启、仓库内置**：无需任何配置即可检查更新。仓库地址内置为 `amygoTV/ShortVideoDownloader`
  （`UpdateChecker.DefaultRepository`），设置页仍可改为自己���仓库；用户关闭开关后彻底不再发起网络请求。
- **更新包直接下载**：发现新版本时弹窗展示发行说明（Markdown 摘要），并提供「下载更新包」——
  zip 附件下载到 `%USERPROFILE%\Downloads\updates\`，进度显示在主界面状态栏。
  刻意不覆盖正在运行的 exe（避免自锁），下载完成后提示用户关闭程序手动替换。
- **自检 `--update-selftest`**：真实调用 GitHub Releases API，校验仓库默认值、版本解析、
  zip 附件识别与版本比较逻辑。

### 修复
- **版本比较不识别 `v` 前缀**：`IsNewer("v2.0", "1.2.1")` 原会误判为「无更新」，现统一剥离前缀。
- **GitHub API 缓存导致收不到更新提示**：请求未带 `Accept` 头会触发限流 403；
  且 API 存在缓存窗口，发了新 Release 后程序仍读到旧版本号。现已显式声明 Accept 并绕过缓存
  （`Cache-Control: no-cache` + `Pragma: no-cache`）。

---

## v1.2.1 (2026-11-30)

**主题：修复切换语言崩溃、弹层生命周期重构、崩溃日志落盘**

### 修复
- **切换语言报「未将对象引用设置到对象的实例」（用户报告的崩溃）**：
  根因是自绘弹层的生命周期竞态 —— `Form.Close()` 内部走 `PostMessage(WM_CLOSE)`，窗体是**异步**销毁的，
  而 `ClosePopup()` 立刻把 `_popup` / `_list` 字段置为 `null`；在窗体真正销毁前弹层仍会收到
  `WM_PAINT` / `WM_MOUSEMOVE`，回调里读已置空的字段即抛空引用。
  修复：`LanguageMenu` / `ThemedCombo` / `ThemedDateField` 三个弹层的所有回调改为只依赖
  「局部捕获的实例」与 `sender`，字段清理统一交给 `FormClosed`，并用 `ReferenceEquals` 防止旧弹层
  误清掉新弹层。
- 窗口标题的版本号原先硬编码在多语言词条里（永远显示 v1.0），现改为从 `AppVersion` 实时读取，
  切换语言后标题显示当前真实版本。

### 新增
- **全局崩溃日志** `Services/CrashLog.cs`：未处理异常（UI 线程 + 后台线程）自动落盘到
  `%LOCALAPPDATA%\ShortVideoDownloader\crash.log`，含完整堆栈；弹窗告知日志路径，
  用户把文件发回即可精确定位，不再出现"只有一句报错、无从查证"的情况。
- **自检 `--lang-selftest`**：端到端验证真实主窗体的多语言切换路径 ——
  逐个切换 5 种语言并校验窗口标题、并在「关闭请求已发出但窗体尚未销毁」的窗口期
  强制触发 Paint 回调，确保竞态不会再复发。

---

## v1.2.0 (2026-11-30)

**主题：单例 + MDI 架构、后台读取与实时日志、交互补齐**

### 新增
- 应用单例运行：同用户会话只允许一个进程；第二个实例的分享链接通过启动请求文件转发给已运行窗口并自动入队。命令行自检不受单例限制。
- MDI 多文档架构：新增 `UiMdiHostForm` 主框架，主工作区与浏览器/解析/收藏/订阅/日志/更新日志等窗口均为 MDI 子窗体；登录窗口保持独立顶层对话框。
- 后台列表读取 + 实时日志窗口：抖音主页 / 喜欢 / 收藏 / 关注读取全部隐藏 WebView2 执行，抓取数据逐行推送到 `UiLiveLogForm`，不再弹出浏览器窗口。
- 下载队列第一列标题栏加入自绘复选框，支持一键全选 / 取消全选。
- 「最多条数」改为下拉选择，新增「不限量」（0 = 不限制）。
- 平台页登录按钮在检测到已登录状态后显示「已登录」并禁用；登录状态变化实时同步。
- 新增小红书平台，导航位置在抖音与哔哩哔哩之间，复用全局登录与 Cookie 体系。
- 任务中心新增「作者档案」卡片：按抖音作者 sec_uid 去重显示头像与已下载条数，头像本地缓存，便于识别并追更下载。

### 修复
- 订阅关注列表仍拉取不到的关键原因：自动点击「关注」标签每 1.2 秒重复执行，把已选中的标签又切回作品页，导致关注接口始终不发请求。现在只点击一次并检查 `aria-selected` / active 状态。
- DOM 兜底会把 `/user/self` 误当成博主，已排除。
- 后台读取期间日志窗口可随时最小化/切换，不再阻塞主界面。

---

## v1.1.0 (2026-11-30)

**主题：全局登录会话、Cookie 复用、订阅关注修复**

### 新增
- `Services/BrowserSession.cs`：全应用唯一 WebView2 用户数据目录与 `CoreWebView2Environment`，
  统一 UA / 状态栏 / WebMessage 设置。登录窗口、抖音主页读取、关注同步、内置浏览器全部接入同一会话。
- 全局 Cookie 罐 `cookies/all-cookies.txt`：任意平台登录成功后自动合并所有平台 Cookie，
  作为 yt-dlp 默认 Cookie 源，一次登录在软件内处处生效。
- Cookie 回灌：会话被清空或首次启动时，从 `all-cookies.txt` 把缺失的 Cookie 注入浏览器，
  避免重复扫码登录；旧版散落在根目录的 `*-cookies.txt` 自动迁移到 `cookies/`。
- `Services/AppVersion.cs` + `CHANGELOG.md` + `UiChangelogForm`：版本号单一来源、
  设置页「更新日志」入口、命令行 `--version`。
- 程序集版本写入 csproj（此前 `GenerateAssemblyInfo=false` 导致程序集版本恒为 0.0.0.0）。

### 修复
- **订阅关注无法获取关注列表**（核心问题）：
  - 根因 1：关注同步窗口用独立 `webview2` 目录，读不到登录窗口 `login-webview2` 的 Cookie，
    页面始终处于未登录态，关注接口返回异常。→ 统一全局会话。
  - 根因 2：同步窗口默认不自动开始（`AutoStart` 未设置），用户直接点「完成」会得到空列表。
    → 页面加载后自动开始读取。
  - 根因 3：仅靠 fetch/XHR hook 捕获响应，页面改用其它请求方式或接口路径变化时会完全收不到数据。
    → 增加 `WebResourceResponseReceived` 响应体抓取 + DOM 链接兜底 + 自动点击「关注」标签页。
  - 根因 4：解析器只认 `followings` 且要求顶层 `status_code=0`，兼容不了 `data` 包装、
    `user_list` / `follow_list` / 用户对象嵌套等变体。→ 全面扩展解析与诊断日志。
- 登录窗口与抖音主页窗口导出的 Cookie 路径不一致（根目录 vs `cookies/`），
  现在统一走 `BrowserSession.ExportPlatformAsync`。
- Netscape cookies.txt 中 `#HttpOnly_` 开头的合法数据行（抖音 `sessionid` 常见形态）
  被当作注释丢弃，导致登录态误判与全局 Cookie 罐缺少关键 Cookie；导出时现在也会写回该前缀。
- 收藏/喜欢页读取前若未登录，会引导登录并复用同一会话。

### 变更
- 已登录平台再次点「登录」时给出提示，可直接使用现有全局 Cookie，不再强制重复登录。
- 关注同步窗口新增「登录 / 重新登录」按钮、诊断状态与 `following-sync.log` 详细日志。
- 版本号从 1.0.0 迭代到 1.1.0；`UpdateChecker.Version` 改为引用 `AppVersion.Version`。

### 自检
- 新增 `--version`、`--cookie-selftest` 命令行自检；`--following-test` 保持不变。

---

## v1.0.0 (2026-11-29 ~ 2026-11-30)

首个 .NET Framework 4.8 + WinForm 版本（从 .NET 9 / WPF 完整迁移）。

- 侧边分组导航多页面外壳、赛博霓虹明暗主题、5 语言实时切换、自绘主题控件库。
- 抖音主页 / 喜欢 / 收藏 / 合集读取、直链解析与断点续传下载、任务中心与队列进度。
- 多平台登录取 Cookie、登录状态指示、内置浏览器、快捷键、自动更新检查。
- 订阅关注：关注列表同步、订阅勾选 / 备注 / 暂停 / 追更 / 导出 CSV（`following.json` 原子写）。
