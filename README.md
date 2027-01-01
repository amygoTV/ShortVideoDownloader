# 短视频下载器

Windows 与 macOS 桌面下载工具，界面采用深色赛博朋克霓虹风格（含侧边导航多页面布局）。支持抖音、B 站、YouTube、X、TikTok、Telegram 等平台（以及 yt-dlp 覆盖的其他站点）。可以下载单条视频、批量链接，或直接读取作者主页并按条件筛选。

- **Windows**：C# / .NET Framework 4.8 / WinForms，x64；界面为自绘霓虹主题与矢量图标。
- **macOS**：C# / .NET 8 / Avalonia 11，Apple Silicon (`osx-arm64`) 与 Intel (`osx-x64`) 双架构；视觉与 Windows 版对齐。

两端通过 `core/VideoDownloader.Core.csproj` **链接编译同一份业务源码**（下载、解析、历史、关注、更新检查），UI 层各自实现：Windows 用 WinForms + WebView2，macOS 用 Avalonia + 系统浏览器 Cookie。

核心下载由 [yt-dlp](https://github.com/yt-dlp/yt-dlp) 完成，界面、队列、筛选、历史记录与调用逻辑均为本项目原创实现。平台页中 YouTube/X/Telegram 等第三方能力依赖 yt-dlp 插件，本工具提供完整入口与引导。

## 功能

- **霓虹多页面界面**：深色霓虹主题（可切换明暗）、左侧分组导航（工作台 / 平台 / 管理）、首页 + 6 大平台页 + 4 个管理页；“任务中心 / 收藏与喜欢 / 订阅关注 / 设置”提供对应入口与说明
- **多平台**：抖音、哔哩哔哩、YouTube、X (Twitter)、TikTok、Telegram、微博、小红书、快手、知乎的链接均可识别并归类（由 yt-dlp / 内置浏览器 / 内置解析器下载）
- **订阅关注按平台分开**：订阅管理窗口顶部有 抖音 / 小红书 / B 站 页签，各平台关注列表、订阅、备注、暂停、已追更记录完全独立；抖音关注列表一键同步（滚动加载全部），B 站关注列表用已登录 Cookie 自动翻页同步；手动添加订阅自动识别三平台主页链接。
- **小红书**：内置 SSR 解析器（yt-dlp 无小红书提取器），视频笔记下载无水印直链（多清晰度、备用 CDN 自动重试、断点续传、仅音频 MP3），图文笔记整组下载原图到 `01.jpg / 02.webp …`；支持 `xhslink.com` 短链，桌面端被跳登录时自动回退移动端 H5
- **三种输入方式**
  - 单链接：粘贴一条视频链接
  - 批量链接：每行一条，也可以直接粘贴整段分享文案，程序会自动提取其中的链接
  - 作者主页：读取主页下的作品列表，可限制最多读取多少条（B 站直接读取；抖音用内置浏览器读取）
- **筛选**：按发布时间区间、标题关键词过滤；不符合条件的自动跳过
- **画质**：最高画质 / 1080P / 720P / 仅音频（MP3）
- **登录状态**：不读取 / Edge / Chrome / Firefox / 导入 cookies.txt（B 站高清、主页列表需要；抖音改用内置浏览器）
- **登录获取 Cookie**：内置浏览器登录抖音 / B站 / YouTube / X / 微博 / 小红书 / 快手 / 知乎，自动检测登录态并导出 cookies.txt，一键应用到主窗口
- **实时进度**：队列内每条视频独立进度条，底部显示整体进度、速度与剩余时间
- **历史记录**：记录已完成的视频，同一作品再次入队会自动跳过（可在“历史记录”页清空；右键队列条目可单条重新下载）
- **自动整理**：按作者昵称建文件夹，文件名格式为 `发布时间_标题_作品ID`
- **可取消 / 断点续传**：下载中途取消会保留已下载部分（抖音 / 小红书直链），重新下载同一个视频时从断点继续，不重复传输；服务端不支持续传时自动从头下载
- **明暗主题实时切换**：顶栏按钮一键切换深色/浅色，所有界面（含导航、表格、平台页）立即生效，无需重启
- **多国语言**：简体中文 / 繁體中文 / English / 日本語 / 한국어，顶栏语言按钮循环切换，界面文字立即更新
- **用户设置持久化**：保存目录、画质、Cookie 源、关键词、筛选条件、窗口位置、主题、语言等全部写入 `settings.ini`（`%LOCALAPPDATA%\ShortVideoDownloader\settings.ini`），下次启动自动加载
- **平台登录状态**：各平台导航按钮/平台页显示登录状态圆点，登录后自动点亮
- **管理模块真实能力**：任务中心直达实时队列；收藏与喜欢 / 订阅关注通过抖音页面签名通道读取作品并加入队列，与历史记录排重
- **程序图标与平台图标**：exe 自带多尺寸图标，左侧导航使用各平台公开图标（嵌入资源）

## 目录与文件名规则

假设保存目录是 `D:\Videos`，作者昵称是 `某某`，发布时间 2024-05-01，标题 `示例`，作品 ID `7123456789`：

```
D:\Videos\某某\20240501_示例_7123456789.mp4
```

文件名会自动清理 Windows 非法字符并限制长度。

## 运行要求

- Windows 10/11 **x64**（程序固定 x64，因为 WebView2 原生加载器需与进程位数一致）
- **.NET Framework 4.8**（Windows 10/11 自带；无需额外安装运行时）
- Microsoft Edge WebView2 Runtime（Win10/11 通常自带，用于解析抖音）
- 首次运行需要联网下载约 60 MB 工具（yt-dlp 约 24 MB + ffmpeg 约 30 MB）

### macOS

- macOS 12 或更高版本，Apple Silicon (`arm64`) 或 Intel (`x64`)
- 发布包为自包含 `.app`，无需另行安装 .NET 运行时
- 平台登录：先在 Safari / Chrome / Firefox 登录目标站点，再在平台页选择对应浏览器读取 Cookie；也可直接导入 Netscape 格式 `cookies.txt`
- 用户数据目录：`~/Library/Application Support/ShortVideoDownloader`

## 构建与运行

```powershell
dotnet build "VideoDownloader.csproj"
.\bin\Debug\net48\VideoDownloader.exe
```

macOS（在 macOS 上构建，或在 Windows 上交叉编译后放到 macOS 运行）：

```bash
dotnet publish mac/VideoDownloader.Mac.csproj -c Release -r osx-arm64 --self-contained true -o dist/osx-arm64
dotnet publish mac/VideoDownloader.Mac.csproj -c Release -r osx-x64   --self-contained true -o dist/osx-x64
dist/osx-arm64/ShortVideoDownloader --selftest
dist/osx-arm64/ShortVideoDownloader --gui-selftest
```

预置工具（不打开界面，适合部署前准备）：

```powershell
.\bin\Debug\net48\VideoDownloader.exe --prepare-tools
# 日志：%TEMP%\svd-prepare-tools.log
```

端到端自检（解析 + 下载到临时目录，用于排查网络/工具问题）：

```powershell
.\bin\Debug\net48\VideoDownloader.exe --test "https://www.bilibili.com/video/BV1xx411c7xx"
# 日志：%TEMP%\svd-selftest.log
# 文件：%TEMP%\svd-selftest
```

抖音主页自检（自动打开内置浏览器读取，用于排查主页功能）：

```powershell
.\bin\Debug\net48\VideoDownloader.exe --douyin-test "https://www.douyin.com/user/MS4wLjAB..." 45
# 日志：%TEMP%\svd-douyin-test.log
```

订阅关注布局自检（底部备注行/操作行不重叠、不被裁切，已纳入 Windows CI）：

```powershell
.\\bin\\Debug\\net48\\VideoDownloader.exe --following-ui-selftest
# 日志：%TEMP%\\svd-following-ui-selftest.log
```

小红书离线自检（内置桌面 / 移动 SSR 夹具，可附带真实 HTML 样本目录）：

```powershell
.\bin\Debug\net48\VideoDownloader.exe --xhs-selftest
.\bin\Debug\net48\VideoDownloader.exe --xhs-selftest "D://samples"
# 日志：%TEMP%\svd-xhs-selftest.log
```

小红书在线自检（解析 + 下载一条真实笔记，参数：链接 / Cookie 源 / 输出目录 / 画质）：

```powershell
.\bin\Debug\net48\VideoDownloader.exe --xhs-url-test "https://www.xiaohongshu.com/explore/..." "none" "%TEMP%\svd-xhs" best
# 日志：%TEMP%\svd-xhs-url-test.log
```

抖音单链接自检（解析 + 直链下载，第三个参数是画质 best/1080/720/audio）：

```powershell
.\bin\Debug\net48\VideoDownloader.exe --douyin-link-test "https://www.douyin.com/video/7534316807973260587" "%TEMP%\svd-douyin-link" best
# 日志：%TEMP%\svd-douyin-link-test.log
```

断点续传自检（下载到约 20% 取消，再从断点续传并校验文件完整）：

```powershell
.\bin\Debug\net48\VideoDownloader.exe --douyin-resume-test "https://www.douyin.com/video/7534316807973260587" "%TEMP%\svd-douyin-resume"
# 日志：%TEMP%\svd-douyin-resume-test.log
```

多平台登录取 Cookie（可选参数指定预选平台，如 douyin / bilibili / youtube / x / weibo / xiaohongshu / kuaishou / zhihu）：

```powershell
.\bin\Debug\net48\VideoDownloader.exe --cookie-test bilibili
# 日志：%LOCALAPPDATA%\ShortVideoDownloader\login.log
# Cookie：%LOCALAPPDATA%\ShortVideoDownloader\cookies\
```

工具缓存位置：

```
%LOCALAPPDATA%\ShortVideoDownloader\bin\
├─ yt-dlp.exe
├─ ffmpeg.exe
└─ ffprobe.exe
```

如果程序目录下同时存在 `yt-dlp.exe` 和 `ffmpeg.exe`，会优先使用（便携部署）。

下载历史与设置：

```
%LOCALAPPDATA%\ShortVideoDownloader\history.json     已下载记录
%LOCALAPPDATA%\ShortVideoDownloader\last-folder.txt  上次使用的保存目录
```

## 使用说明

1. 选择输入方式（单链接 / 批量链接 / 作者主页），粘贴链接
2. 点“加入队列”，程序会先读取标题、作者、发布时间（作者主页模式只读取列表，不逐条解析；抖音链接会用内置浏览器解析）
3. 需要时填写发布时间区间、标题关键词、最多条数
4. 在“登录状态”里选择你已登录对应平台的浏览器（B 站高清和主页列表基本必需）
5. 选择保存目录，勾选要下载的条目，点“开始下载”
6. 在“历史记录”页可以查看已下载文件，或清空记录

### 关于清晰度

- **B 站**：未登录通常只能拿到 480P/720P；登录后 1080P；4K/HDR/杜比需要大会员。程序不破解权限，只使用你账号已有的能力。
- **小红书**：不走 yt-dlp，直接解析笔记页 SSR；公开笔记未登录也能解析（自动回退移动端 H5），登录后可用更高码率与完整数据；图文笔记按原图逐张下载。
- **抖音**：内置浏览器打开作品页，读取页面自己请求到的 `play_addr`（无水印源），再从平台下发的多路流里挑最高的一路。抖音 1440P 及以上基本只有 H.265，Windows 自带播放器可能打不开，装 HEVC 扩展或用 VLC / PotPlayer 即可；想要兼容性最好的文件，画质选「1080P」，程序会优先挑 H.264。

### 关于水印

- 抖音：无水印源由平台自身提供，程序只是选择该源，不做画面裁剪或涂抹。
- B 站：视频本身不带平台水印。

### 关于断点续传

抖音直链下载支持断点续传：

- 下载中途取消、网络中断或失败时，已下载的部分会保留为 `.part` 文件，旁边有一个同名 `.meta` 记录它属于哪个播放地址。
- 再次下载同一个视频（同一画质、同一播放地址）时，程序从断点处接着下，进度条直接从上次的位置开始，不会重头传输。
- 如果播放地址变了（重新解析换了清晰度 / 换了流），旧的 `.part` 会被丢弃，从头下载，避免把两段不同内容拼在一起。
- 服务端不支持 `Range` 请求、或返回的续传起点与预期不符时，也会自动改为从头下载。
- 只有确认文件完整（收到字节数与服务端声明的总长度一致）才会改名为正式文件；B 站走 yt-dlp，不受此机制影响。

### 关于 Cookie

程序不保存你的账号密码，只是调用 yt-dlp 的 `--cookies-from-browser`（或读取你指定的 cookies.txt），在解析和下载时使用本机浏览器里的 Cookie。

- **抖音**：单条和批量链接都用内置浏览器解析，不需要你另外准备 Cookie；主页模式会把浏览器里的 Cookie 导出到 `douyin-cookies.txt`，下次打开主页不用重新登录。
- **B 站**：1080P、主页列表基本都需要登录 Cookie。
- **Chrome / Edge 127+**：新版 Cookie 加密可能导致 `Failed to decrypt with DPAPI`。此时改用 Firefox，或用浏览器扩展（如 “Get cookies.txt LOCALLY”）导出 cookies.txt，再点界面上的“导入 cookies.txt”。
- 读取浏览器 Cookie 时请关闭对应浏览器，避免数据库被占用。

**不用装扩展、也不用读本机浏览器——直接登录取 Cookie（推荐）**：主窗口点「登录获取 Cookie」，在左侧选平台，右侧内置浏览器打开该平台官网，扫码或账密登录后程序会自动检测登录态并导出 cookies.txt（也可手动点「导出并应用 Cookie」）。导出的文件保存在 `%LOCALAPPDATA%\ShortVideoDownloader\cookies\`，并自动切为主窗口的 Cookie 源，无需手动导入。支持抖音 / B站 / YouTube / X / 微博 / 小红书 / 快手 / 知乎；每个平台独立会话目录，互不串号。此机制仿 Douzy（douyin-downloader-desktop）的登录窗口实现。

### 关于抖音链接（单条 / 批量）

yt-dlp 的抖音解析器要求“新鲜 Cookie”，经常直接返回 403。本程序改成：

1. 粘贴抖音作品链接（`https://www.douyin.com/video/...`，也支持 `v.douyin.com` 短链和分享文案）
2. 点“加入队列”，弹出内置浏览器自动打开作品页
3. 程序读取页面自己请求到的作品详情，取无水印播放地址
4. 解析完成后窗口自动关闭，队列里会显示标题、作者、发布时间

下载阶段直接用这些播放地址下载，不再经过 yt-dlp。如果某条失败（需要登录或风控），窗口会留在前台，登录后点“重试失败”。

诊断日志：`%LOCALAPPDATA%\ShortVideoDownloader\douyin-resolve.log`

### 关于抖音主页

yt-dlp 没有抖音主页解析器，抖音网页接口又需要平台签名参数。本程序不逆向签名，而是内置一个浏览器（WebView2）：

1. 输入方式选“作者主页”，粘贴 `https://www.douyin.com/user/MS4wLjAB...`
2. 点“加入队列”，会弹出内置浏览器加载这个主页
3. 如果提示登录，就在这个窗口里登录（扫码或手机号），登录状态会保存，下次不用再登
4. 点“开始读取”，程序自动滚动加载，读取页面自己请求到的作品列表
5. 点“完成并加入队列”，程序会同时把浏览器 Cookie 导出到文件（备用，抖音下载本身不需要）

说明：

- 只读取视频作品，图文作品会自动跳过（没有视频源）
- 每条作品会带上平台下发的多路清晰度，下载时按画质选项挑选
- 未登录时抖音通常只放出第一页（约 18~21 条），登录后能滚动读取更多
- 导出文件：`%LOCALAPPDATA%\ShortVideoDownloader\douyin-cookies.txt`
- 诊断日志：`%LOCALAPPDATA%\ShortVideoDownloader\douyin-profile.log`
- 首次使用如果提示 WebView2 初始化失败，安装 [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) 即可（Win10/11 一般自带）

B 站主页模式直接读取：粘贴 `https://space.bilibili.com/xxx/video`，选择登录状态即可。

## 常见问题

| 现象 | 处理 |
|---|---|
| 解析报 403 / 412 | 选择浏览器登录状态后重试；确认浏览器里已登录对应平台 |
| 抖音视频解析失败 | 在内置浏览器窗口里登录抖音后点“重试失败”；仍失败可查看 `%LOCALAPPDATA%\ShortVideoDownloader\douyin-resolve.log` |
| 下载的抖音视频打不开 | 1440P 及以上多为 H.265，装 HEVC 扩展或用 VLC/PotPlayer；或画质改选「1080P」 |
| 抖音提示 Fresh cookies are needed | 只会在旧版本出现；新版抖音链接改走内置浏览器，不再依赖 yt-dlp 的抖音解析器 |
| Failed to decrypt with DPAPI | Chrome/Edge 新版 Cookie 加密，改用 Firefox 或导入 cookies.txt |
| 主页列表读取不到 / 412 | B 站主页接口对未登录请求限制严格，必须选择登录状态；稍等几分钟再试 |
| 抖音主页读不到作品 | 在内置浏览器里登录后再点“开始读取”；仍失败可查看 `%LOCALAPPDATA%\ShortVideoDownloader\douyin-profile.log` |
| WebView2 初始化失败 | 安装 Microsoft Edge WebView2 Runtime（Win10/11 一般自带） |
| 只能下到 480P | B 站未登录或账号无权限，属正常限制 |
| 合并失败 / 没有声音 | ffmpeg 未就绪，删除 `%LOCALAPPDATA%\ShortVideoDownloader\bin` 后重启程序重新下载 |
| 首次下载很慢 | 程序会自动切换镜像（npmmirror / gh-proxy / ghfast）；也可手动下载后放入工具目录 |
| 提示 “Unsupported URL” | 该链接不在 yt-dlp 支持范围内，或需要更新 yt-dlp |
| 队列里的条目没有标题 | 单条链接会立即解析标题；主页模式为了速度只读列表，标题会在下载开始时补全 |
| 下载中断后又要从头开始 | 仅 B 站走 yt-dlp 会重下；抖音直链会从 `.part` 断点继续。若换了播放地址则会从头下载 |

更新 yt-dlp：删除 `%LOCALAPPDATA%\ShortVideoDownloader\bin\yt-dlp.exe`，下次启动自动重新下载最新版。

## 项目结构

```
VideoDownloader/
├─ Program.cs                     入口 + 命令行自检（--prepare-tools / --test / --douyin-* / --cookie-test）
├─ UiMainForm.cs                  主窗口（业务逻辑：队列、筛选、历史、下载）
├─ UiMainForm.Shell.cs            外壳：侧边导航 + 多页面 + 主题/换肤
├─ UiMainForm.Shell.Pages.cs      各平台/管理页面内容
├─ UiDouyinProfileForm.cs         抖音主页读取（WebView2 + 捕获接口响应 + 导出 Cookie）
├─ UiDouyinResolveForm.cs         抖音单条/批量链接解析（WebView2 + 捕获详情接口）
├─ UiLoginForm.cs                 通用多平台登录取 Cookie（WebView2 + 登录态检测 + 导出）
├─ UI/
│  ├─ AppIcons.cs                 GDI+ 矢量图标库（零外部图片依赖）
│  ├─ Theme.cs                    配色与字体（赛博霓虹主题）
│  ├─ FlatButton.cs               霓虹自绘按钮
│  └─ NavButton.cs                侧边导航按钮（品牌色 + 霓虹选中条）
├─ Compat/
│  └─ NetCompat.cs                .NET 9 → .NET Framework 4.8 API 兼容层
├─ Models/
│  ├─ VideoInfo.cs                解析结果
│  ├─ PlaylistEntry.cs            主页列表条目
│  ├─ VideoVariant.cs             一路视频流 + 按画质挑选
│  ├─ DouyinVideo.cs              抖音单条作品
│  ├─ DownloadItem.cs             队列条目（含进度、状态）
│  └─ HistoryEntry.cs             历史记录条目
└─ Services/
   ├─ ToolBootstrapper.cs         yt-dlp / ffmpeg 下载、镜像切换、解压
   ├─ YtDlpService.cs             解析、列表枚举、下载、进度解析、取消
   ├─ DouyinDownloader.cs         抖音无水印直链下载 + MP3 提取
   ├─ DownloadManager.cs          批量调度、筛选、跳过、命名
   ├─ DouyinAwemeParser.cs        抖音作品列表 / 详情 JSON 解析
   └─ HistoryStore.cs             历史记录读写
```

## 合规声明

本工具仅用于下载你本人发布、或已获得授权的内容。请遵守各平台服务条款与著作权法，不要用于批量抓取、二次分发或去除权利人标识。程序不包含任何绕过 DRM、付费墙或访问控制的实现。
