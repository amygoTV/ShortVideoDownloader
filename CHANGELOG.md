# 更新日志 / CHANGELOG

> **版本迭代规则（强制）**：本项目每一次更新（功能、修复、重构、UI 调整）都必须
> ① 递增 `Services/AppVersion.cs` 的 `Version`（修复 → 补丁号，功能 → 次版本号，架构 → 主版本号）；
> ② 同步 `VideoDownloader.csproj` 的 `Version` / `AssemblyVersion` / `FileVersion`；
> ③ 在本文件顶部按同样格式追加一条记录（版本号 + 日期 + 变更明细 + 影响范围）。
> 界面标题、设置页版本标签、自检 `--version` 均自动读取 `AppVersion`，不得再硬编码版本号。

---

## v1.5.1 (2027-01-01)

**主题：订阅关注布局修复 + 同步关注列表完整读取 + 按平台分开管理**

### 修复
- **订阅关注窗口控件被遮盖**：底部「备注：输入框 + 保存备注」整行被操作按钮行盖住（bottom 面板高 96px 放不下 状态 26 + 备注 42 + 操作 42）。改为根 TableLayoutPanel（顶部自动 / 表格填充 / 底部自动），底部三行固定行高，实测面板高 128px、三行矩形互不重叠；顶部改为「平台页签 + 工具栏」两行，最小尺寸 1040×700。
- **抖音关注列表同步不完整**（旧版只读到 42 位，实际 144 位）：
  - 根因 1：关注弹窗是懒加载列表，旧脚本一次 `scrollTop = scrollHeight` 跳到底只会触发 1 页（offset=0/20 共 40 人）；现在每 450ms 对列表容器按视口小步向下滚动，触底后轻微回退再滚到底重新触发加载；
  - 根因 2：同一接口响应被网络层与页面 hook 各捕获一次，接口响应次数重复计数；现在按 offset/内容去重；
  - 根因 3：空闲判定在还没滚到底时就按轮次计满，提前停止；现在只有容器真的在底部才计空闲；
  - 根因 4：DOM 兜底里的 `/user/` 链接混有首页推荐等无关用户（旧结果多出 1 条），现在 DOM 只统计不并入，结果只采信接口；
  - 解析页面「关注 N」总数，读满总数或拿到 `has_more=false` 最后一页即结束；未读完整时仅做增量合并，不把未出现的博主误标「已取关」。
  - 实测：`--following-sync-test` 用本机已登录会话完整读取 **144/144**（8 页接口，complete=True）。

### 新增
- **订阅关注按平台分开（抖音 / 小红书 / B 站）**：
  - `FollowingEntry.Platform` + `FollowingPlatform`（平台规范化 / 主页链接识别），唯一键 = Platform + SecUid；旧版 `following.json` 无 platform 字段自动按抖音兼容；
  - `FollowingStore` 合并/取关/订阅/暂停/备注/删除/追更全部带平台作用域，合并某一平台不会影响其它平台；`MergeFollowList(platform, items, markMissing)` 支持不完整结果不标取关；
  - Windows 订阅窗口新增顶部平台页签（抖音 / 小红书 / B 站）+ 当前平台统计；切换页签过滤列表，表格「博主」列标题随平台变化；
  - macOS 关注页同样新增平台页签与平台字段导出；
  - 手动添加订阅自动识别三种主页链接：`douyin.com/user/…`、`xiaohongshu.com/user/profile/…`、`space.bilibili.com/…`（小红书先于抖音判断，避免 `/user/profile/` 被误判为抖音）；
  - 追更按平台执行：抖音沿用主页读取器；B 站走 yt-dlp 枚举 UP 主投稿（30 条上限）；小红书自动追更暂不支持并给出提示。
- **B 站关注列表同步**：`BilibiliFollowingClient` 用已登录 Cookie 调 `x/web-interface/nav` + `x/relation/followings` 自动翻页（50/页），实测读取当前账号 **100/100**；Cookie 无效返回明确提示。
- 新增布局自检 `--following-ui-selftest`（检查底部三行矩形无重叠/无裁切，已加入 Windows CI 自检循环）；`--following-test` 扩展多平台隔离、链接识别、B 站 JSON、旧数据兼容断言；mac `--selftest` 增加三平台链接识别断言。

### 说明
- 小红书关注列表接口需要页面签名（x-s / x-t），本版暂不支持自动同步关注列表与自动追更；可在「添加订阅」粘贴小红书主页链接单独订阅，订阅列表与抖音、B 站分开保存。

## v1.5.0 (2027-01-01)

**主题：新增小红书 / Bilibili 登录与下载**

### 新增
- **小红书登录 + 下载**（Windows / macOS 共用 `Services/XiaohongshuDownloader.cs`）：
  - yt-dlp 没有小红书提取器，改为直接解析笔记页 SSR（`window.__INITIAL_STATE__`），并清洗其中的 `:undefined` / `new Set(...)` 等 JS 语法；
  - 同时兼容桌面端 `note.noteDetailMap[firstNoteId].note` 与移动端 `noteData.data.noteData` 两种结构；
  - 视频笔记：收集 `video.media.stream` 全部清晰度（桌面 EF4/EF5、移动 h264/h265），保留 `backupUrls` 作为备用 CDN 依次重试，支持 1080P/720P/480P/最高画质/仅音频（MP3），断点续传沿用 `.part` + `.meta`；
  - 图文笔记：下载全部原图到独立目录（`01.jpg` / `02.webp` …），视频笔记的 `imageList` 仅当封面不当作图集；
  - 链接支持 `xhslink.com` 短链自动跳转，保留 `xsec_token` / `xsec_source` 参数；
  - 桌面 UA 被重定向 `/login` 时自动回退移动 UA（公开笔记无需登录也可解析），登录后使用更高码率与完整数据。
- **Bilibili 登录 + 下载**：沿用 yt-dlp 完整提取链路（单视频 / 合集 / UP 主主页），登录 Cookie（`SESSDATA` / `bili_jct` / `DedeUserID`）解锁 1080P 高清。
- **小红书登录**：内置登录窗口（WebView2）与 macOS 平台页（浏览器 Cookie / 导入 cookies.txt）均已接入，Cookie 写入全局 `all-cookies.txt`，下载按域自动携带。
- **macOS 首页** Cookie 源新增「已登录的全局 Cookie」，检测到平台页登录过则默认选中，与 Windows 端「一次登录，全软件生效」对齐。
- 新增自检 `--xhs-selftest [样本目录]`（内置桌面 / 移动 SSR 夹具离线验证）与 `--xhs-url-test <链接> [cookie源] [输出目录] [画质]`（在线解析 + 下载）。

### 修复
- **小红书登录误判**：登录标记只认 `web_session`；游客也会下发的 `a1` / `gid` 不再算作已登录（避免登录窗口一打开就被自动判定成功并关闭）。
- **小红书视频笔记封面被当图集**：仅在无视频流时才收集 `imageList` 为图文。

### 验证
- 离线自检 `--xhs-selftest`：桌面端 / 移动端夹具 + 3 份真实笔记样本（视频 3 路清晰度、视频 2 路清晰度、图文 8 图）解析全部通过。
- 在线实测 `--xhs-url-test`：真实视频笔记（带 Cookie 与不带 Cookie 两条路径）解析并下载 5.1 MB MP4（ffprobe 校验 h264/aac 720x1280）；真实图文笔记下载 3 张 WebP 原图均校验为有效 RIFF/WEBP。
- Bilibili `--test https://www.bilibili.com/video/BV1GJ411x7h7`：解析与 720P 下载成功（未登录提示 1080P 需 Cookie）。
- Windows / macOS 工程均 0 警告 0 错误。

## v1.4.1 (2026-12-23)

**主题：修复抖音关注列表同步 + 旧版自动更新误下 macOS 包**

### 修复
- **关注列表同步（抖音 2026 新版主页改版）**：个人主页已移除 `showTab=follow` 标签页，导致 `UiFollowingSyncForm` 打开 `/user/self?showTab=follow` 后关注接口 0 次请求、只能靠 DOM 兜底抓到零星 1 位博主。
  - 入口改为打开 `https://www.douyin.com/user/self`，注入脚本点击主页头部 `[data-e2e="user-info-follow"]`（「关注 N」统计块）弹出关注列表；
  - 加入就绪判定（必须等关注数渲染出来，避免骨架屏阶段误点导致永久错过入口）；旧版仅保留 `role=tab` 的「关注」，不再误点顶部导航的「关注」频道；
  - 滚动分页与 DOM 兜底增强（兼容无文字头像链接），空闲判定放宽到 12 轮；解析器补 `avatar_168x168` / `avatar_300x300` 字段。
  - **防误覆盖**：未捕获到关注列表接口响应时，后台同步与「完成，保存」均阻止保存残缺结果，避免把已有博主误标为「已取关」。
- **Windows 旧版自动更新误下载 macOS 包**：v1.3.4 的 `UpdateChecker` 用 `"win" || "x64"` 匹配资产，而 v1.4.0 Release 中 `macos-x64.zip` 排在 `win-x64.zip` 之前，导致旧版用户点「下载更新」拿到装不上的 macOS 包、无法升到已修复精确匹配的 v1.4.0（死锁）。现调整 Release 资产上传顺序，让 `win-x64.zip` 排第一，打破死锁。
- **交叉发布产物污染 Windows 编译**：`dist/osx-arm64/*.dll` 被 SDK 默认 glob 收进 `None` 项，成为 `ResolveAssemblyReference` 的候选程序集，使 net48 编译误引用 .NET 8 的 `System.Drawing.dll` 报 CS1069 / CS7069。已在 `VideoDownloader.csproj` 排除 `dist\**`。

### 验证
- 用真实抖音关注接口响应（270 KB）实测 `DouyinFollowingParser.Parse`：20/20 条昵称与头像完整。
- 用 Chrome CDP 加载真实登录 Cookie 端到端验证新注入脚本：自动点击「关注 N」→ 捕获 `following/list` 200 响应 → 滚动分页持续加载，全部跑通。
- Windows 编译 0 警告 0 错误；macOS 版同步递增版本。

## v1.4.0 (2026-12-03)

**主题：新增 macOS 版 + 核心逻辑跨平台共享**

### 新增
- 独立 macOS 工程 `mac/VideoDownloader.Mac.csproj`：Avalonia 11.3.6 + net8.0，青紫玻璃主题与侧栏布局对齐 Windows 定稿版，支持 `osx-arm64`（Apple Silicon）与 `osx-x64`（Intel）。
- 共享核心库 `core/VideoDownloader.Core.csproj`（`net48;net8.0`）：通过链接编译复用 Models、下载/解析/历史/关注/更新等源码，两端单一真相源；平台专属能力通过 `ISettingsStore` / `IBrowserSession` / `ISingleInstance` 抽象注入。
- macOS 七个平台页：登录卡保留品牌图标、名称、域名、登录状态、统计与登录/刷新/退出；登录走系统浏览器 Cookie（Safari / Chrome / Firefox）并支持浏览器选择，新增「导入 cookies.txt」备选路径。
- macOS 首页、任务中心、关注与追更、设置页与全局日志栏全部落地；日志栏位于内容区底部，不横跨侧栏。
- 追更弹层 macOS 端对等：任务数量 5/10/20/50/100/全部、画质选择、历史排重、新增作品自动进首页队列；全局日志显示跳过与新增数量。
- 命令行自检：`--version` / `--selftest` / `--gui-selftest` / `--prepare-tools`；`--gui-selftest` 用 Avalonia.Headless 真正实例化主窗口与 11 个页面，捕捉「能编译但一打开就崩」。
- GitHub Actions：macos-15 runner 真机构建双架构、跑自检、打包 `.app` 与 zip 并发布 Release。

### 修复
- 抖音图标资源实际是 TikTok logo：替换为真正的抖音 SVG 并重新栅格化 PNG，同时修正 Windows `PlatformIcons.Get("douyin")` 错误别名到 `tiktok`。
- 下载相对路径 `BuildRelativePath` 硬编码 Windows `\`，macOS 上会产出含反斜杠的错误文件名；改为按平台使用 `Path.DirectorySeparatorChar`。
- 平台页统计卡片曾把同一个 TextBlock 同时挂到 StackPanel 和 Grid，打开平台页必崩；无头 GUI 自检已复现并修复。
- Cookie 导出按平台域名过滤，`#HttpOnly_` 前缀在读写两端均完整保留。
- `UpdateChecker` 资产匹配原来同时接受 `win`/`x64` 关键字，会让 Windows 版误匹配 macOS 包；改为按 `-win-` / `-macos-` 精确匹配。

### 影响范围
- 新增：`core/`、`mac/`、`.github/workflows/`。
- 修改：`Services/*`、`Compat/NetCompat.cs`、`UI/PlatformIcons.cs`、`Resources/Platforms/douyin.*`、`VideoDownloader.csproj`、`README.md`、版本与更新日志。
- Windows 版功能零删减，九项命令行自检保持全绿；版本号统一递增到 v1.4.0。

## v1.3.4 (2026-12-03)

**主题：任务栏图标稳定显示**

### 修复
- 用户反馈任务栏按钮图标消失。根因：`AppIcons.MakeIcon()` 用 `Icon.FromHandle(bmp.GetHicon())` 从 32×32 临时位图构造图标，只含单一尺寸，任务栏按 DPI 请求大图标（或图标句柄被 GC/释放）时可能显示空白或通用图标。
- 改为把多尺寸 `app.ico`（16/20/24/32/40/48/64/96/128/256，青紫渐变圆角方块 + 白色下载箭头）作为嵌入资源，运行时从资源流构造 `Icon`，句柄由 `Icon` 自身持有，静态缓存复用。
- 图标视觉与青紫主题统一，任务栏、窗口标题栏、Alt+Tab、资源管理器 exe 文件均为同一套图标。

### 影响范围
- `app.ico`、`UI/AppIcons.cs`、`VideoDownloader.csproj`、`Services/AppVersion.cs`。

## v1.3.3 (2026-12-03)

**主题：日志栏不再跨越侧边栏**

### 修复
- 底部「运行日志」栏原来挂在 `_shellBody`，Dock=Bottom 横跨整个工作区，把左侧导航栏底部（「设置」项与运行状态文字）盖住。
- 日志栏改为挂在右侧内容区 `_contentPanel` 内；新增 `_pagesHost` 页面宿主容器承载所有功能页，隔离切页时的 `BringToFront()`，避免日志栏被页面盖住或 Dock 层级错乱。
- 验收：首页与抖音页截图确认日志栏左边缘对齐内容区起点，侧栏完整延伸到底部，切页后布局稳定。

### 影响范围
- `UiMainForm.Shell.cs`、`UiMainForm.Shell.Pages.cs`、`Services/AppVersion.cs`、`VideoDownloader.csproj`。

## v1.3.2 (2026-12-03)

**主题：把 UI 原型的外观移植进 WinForms**

### 调整
- 主题令牌对齐 `UI-Beautify-Prototype.html` 的青紫玻璃配色：主色、状态色、背景层级、文字与边框对比度、卡片/控件/图标圆角统一更新，明暗两套主题同步。
- 七个平台页从通用页头 + 功能卡改为居中的单平台登录卡：顶部品牌图标（按平台强调色描边）、名称、域名、登录状态徽标，状态/账号/Cookie 数/最近同步四栏统计，登录/刷新 Cookie/退出登录按钮与底部说明。
- 登录卡全部接真实 Cookie 链路：登录打开统一登录窗口并预选当前平台，刷新 Cookie 重建全局 Cookie，退出登录清除该平台状态并回写登录状态；切换语言时卡片文案同步刷新。

### 修复
- 哔哩哔哩、小红书等短 key 导航对应的登录卡图标缺失：`PlatformIcons` 补 `bili → bilibili` 资源别名，卡片图标按平台 key 正确加载。

### 影响范围
- `UI/Theme.cs`、`UI/PlatformIcons.cs`、`UI/Localization.cs`、`UiMainForm.Shell.cs`、`UiMainForm.Shell.Pages.cs`、`Services/AppVersion.cs`、`VideoDownloader.csproj`。

## v1.3.1 (2026-12-02)

**主题：追更配置量化——数量与画质可先选再抓取**

### 新增
- 点击任务档案作者头像或「提交增量更新」时，先弹出配置层：任务数量 5 / 10 / 20 / 50 / 100 / 全部（不限量），画质 原画 / 1280P / 1080P / 720P。五语言文案同步。
- 按所选数量读取作者主页；所选画质在入队时收敛为对应视频流，下载时按该画质执行。
- 无下载记录时按配置数量与画质全量读取主页；已在下载历史或当前队列的作品自动跳过，跳过条数写入全局日志（新增 `chase.noHistory` / `chase.skipped`）。

### 影响范围
- 新增 `UiChaseConfigForm.cs`、`UiMainForm.Shell.Pages.cs`、`UI/Localization.cs`、`Services/AppVersion.cs`、`VideoDownloader.csproj`。

## v1.3.0 (2026-12-02)

**主题：任务中心作者档案与全局日志**

### 调整
- 任务中心「作者档案（已下载抖音作者）」上移到队列明细上方，进入页面第一眼就能看到作者头像。
- 每个作者头像下方新增「提交增量更新」按钮：点击后自动订阅该作者、后台读取主页新增作品并加入下载队列，抓取日志实时写入全局日志栏。原来的点击头像追更继续保留。
- 运行日志从首页专属卡片移到主窗口底部全局共享栏：切换下载/平台/收藏/关注/任务等任意页面都可见，后台读取日志不再“只在首页能看到”。
- 移除任务中心无用的「操作」卡片（只有一个无效的“刷新任务状态”）与底部「取消所选 / 重下所选 / 打开目录」工具条；这些操作在首页队列中已有入口。收藏/关注页的读取按钮保留（是触发读取的唯一入口）。
- 修复 v1.2.9 的语言自检残留问题：自检模拟点击语言菜单时仍会经主窗体回调把测试语言写回 `settings.ini`（实测跑完变成 ja）。现在命令行自检一律禁止保存语言偏好，只在内存中切换。

### 影响范围
- `UiMainForm.cs`、`UiMainForm.Shell.cs`、`UiMainForm.Shell.Pages.cs`、`UI/Localization.cs`。

## v1.2.9 (2026-12-02)

- 修复多语言 GUI 自检调用 `L10n.Save()` 把最后测试的语言（ko）写回 settings.ini，导致下次打开软件界面变韩文、非默认中文。自检现在只切换内存语言、不落盘。
- 已将当前配置重置为 `Language=zh-CN`。

## v1.2.8 (2026-12-01)

- 后台读取（头像追更、作者主页、收藏/喜欢、关注同步）抓取日志改为直接写入主窗口「运行日志」滚动面板，不再弹出独立日志窗口；读取期间可正常操作其它页面。
- 打开软件默认简体中文：`L10n.Load()` 对非法/遗留语言值回退 `zh-CN`。
- 作品读取时自动点击「加载更多 / 查看更多」并定向滚动作品列表容器，空转阈值放宽到 12 轮，尽量读完整主页。

## v1.2.7 (2026-12-01)

- 修复任务档案点头像追更读取不到作品：合集/详情等接口的 `has_more=0` 不再被误当成作品列表，避免作品接口返回前就提前停止。
- 后台读取改为等主页导航完成后主动切到「作品」标签再滚动，并延长空转判定；Hook 消息回传请求 URL，只解析 `/aweme/v1/web/aweme/post`。

## v1.2.6 (2026-12-01)

**主题：任务档案头像一键增量追更**

### 新增
- 任务档案的作者卡片整体可点击（头像、昵称、条数、角标均可）：像 Douzy 一样把“已下载作者”提交为增量追更源。
  - 自动写入订阅（未订阅则开启，已暂停则恢复），无需先去订阅页手动添加；
  - 先用下载历史中的视频 ID 初始化排重集合，首次追更不会把已下载作品重复入队；
  - 后台静默读取该作者主页作品，实时日志窗口显示进度，可随时停止；
  - 读取到的新作品直接加入下载队列，并同步刷新任务统计与订阅摘要。
- 作者卡片右上角角标：`↻` 表示可追更，`✓` 表示已订阅；鼠标悬停显示操作说明。
- 修复任务中心首次打开时作者档案/统计为空：进入页面与启动时都会刷新一次。
- 老版本历史缺少 `sec_uid` 时点击头像会询问一次主页链接并回写历史，之后直接追更。
- 新增 `--author-chase-selftest`：用隔离数据验证自动订阅、历史排重、新增判定与重复追更不重复入队。

### 影响范围
- `UiMainForm.Shell.Pages.cs`、`Services/FollowingStore.cs`、`UI/Localization.cs`、`Program.cs`。

## v1.2.5 (2026-12-01)

**主题：修复顶栏裁切与语言列表残留外语**

### 修复
- **最大化后看不到第一行**：无边框 MDI 子窗体设为 `Maximized` 时，Windows 仍按带标题栏的非客户区计算位置，
  子窗体比 `MdiClient` 客户区上移约 29px，导致顶栏（主题、语言按钮）被裁掉。
  现改为 `Normal` + 按 `MdiClient.ClientRectangle` 精确贴合，并在宿主缩放时重新贴合。
- **语言列表仍显示韩文**：此前语言按钮与下拉项用各自母语（endonym）显示，中文界面下仍出现「한국어」等外语。
  现改为按当前界面语言翻译显示（如中文界面显示「韩语」）。
- MDI 宿主「窗口」菜单（层叠 / 平铺 / 关闭所有子窗口）此前写死中文，现纳入多语言。

### 影响范围
- `UiMdiHostForm`、`UiMainForm.Shell`、`UI/LanguageMenu`、`UI/Localization`。
- 自检：`--lang-selftest`、`--lang-gui-test`、`--lang-pages-selftest`、`--mdi-selftest` 全部通过。

## v1.2.4 (2026-12-01)

**主题：修复语言切换不彻底**

### 修复
- **此前 `RefreshLanguage()` 只刷新首页与导航**（代码注释曾明确写「平台/管理页为说明性内容，保持创建时语言」），
  导致切到韩文/英文/日文后，任务中心副标题仍是「查看下载任务、进度与失败明细」、平台页功能说明、
  设置页文案、卡片标题与按钮全部停留在中文。现改为统一的文本绑定机制：
  - 所有页面文本用 `Func<string>` 绑定，语言切换时重新求值，覆盖动态统计与版本号文本；
  - 任务中心表头、统计摘要、订阅追更摘要、作者档案计数、收藏页下拉选项同步刷新；
  - 队列状态列改为绑定 `StatusDisplay`，内部 `Status` 保留中文供业务逻辑判断，显示层按语言输出；
  - 平台登录状态、首页对话框/状态栏与更新检查提示全部接入多语言表。

### 新增
- 自检 `--lang-pages-selftest`：切换到英文/日文/韩文后遍历主窗体所有文本与 DataGridView 表头，
  检查是否残留写死的中文，防止后续页面再漏接多语言。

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
