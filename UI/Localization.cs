using System;
using System.Collections.Generic;
using System.Globalization;

namespace VideoDownloader.UI
{
    /// <summary>
    /// 多语言支持：简体中文 / 繁體中文 / English / 日本語 / 한국어。
    /// 语言偏好写入 settings.ini，切换后立即刷新已打开的界面。
    /// </summary>
    public static class L10n
    {
        public static readonly string[] Languages = { "简体中文", "繁體中文", "English", "日本語", "한국어" };
        public static readonly string[] Codes = { "zh-CN", "zh-TW", "en", "ja", "ko" };

        private static string _current = "zh-CN";
        public static string Current => _current;
        public static event Action LanguageChanged;

        public static void Load()
        {
            var saved = VideoDownloader.Services.AppSettings.File.Get("General", "Language", "zh-CN");
            // 非法或遗留的语言值一律回退简体中文，保证「打开软件默认中文」。
            Set(Array.IndexOf(Codes, saved ?? "") >= 0 ? saved : "zh-CN");
        }

        public static void Set(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) code = "zh-CN";
            _current = code;
            CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo(code);
            LanguageChanged?.Invoke();
        }

        public static void SetByIndex(int index)
        {
            if (index >= 0 && index < Codes.Length) Set(Codes[index]);
        }

        public static int CurrentIndex
        {
            get
            {
                for (var i = 0; i < Codes.Length; i++)
                    if (Codes[i] == _current) return i;
                return 0;
            }
        }

        public static void Save()
            => VideoDownloader.Services.AppSettings.File.Set("General", "Language", _current);

        public static string T(string key)
        {
            // 标题带版本号：版本是唯一来源（AppVersion），不能硬编码在词条里，
            // 否则每次发版都要改词条，且界面标题会停留在旧版本号。
            if (string.Equals(key, "app.title", StringComparison.Ordinal))
                return T("app.name") + " v" + VideoDownloader.Services.AppVersion.Version;

            if (_map.TryGetValue(key, out var row) && row.TryGetValue(_current, out var value))
                return value;
            if (_map.TryGetValue(key, out var fallback) && fallback.TryGetValue("en", out var en))
                return en;
            return key;
        }

        // 键 | zh-CN | zh-TW | en | ja | ko
        private static readonly Dictionary<string, Dictionary<string, string>> _map =
            Build(new[]
            {
                // 通用
                "app.name|短视频下载器|短視頻下載器|Video Downloader|動画ダウンローダー|동영상 다운로더",
                "app.tagline|本地运行 · 数据仅存本机|本機執行 · 資料僅存本機|Local only · data stays on device|ローカル実行 · データは端末内|로컬 실행 · 데이터는 기기 보관",
                "nav.workspace|工作台|工作台|Workspace|ワークスペース|워크스페이스",
                "nav.platform|平台|平台|Platforms|プラットフォーム|플랫폼",
                "nav.manage|管理|管理|Manage|管理|관리",
                "nav.home|首页|首頁|Home|ホーム|홈",
                "nav.douyin|抖音|抖音|Douyin|抖音|Douyin",
                "nav.xiaohongshu|小红书|小紅書|RedNote|RED|RedNote",
                "nav.bilibili|哔哩哔哩|嗶哩嗶哩|Bilibili|ビリビリ|Bilibili",
                "nav.youtube|YouTube|YouTube|YouTube|YouTube|YouTube",
                "nav.x|X (Twitter)|X (Twitter)|X (Twitter)|X (Twitter)|X (Twitter)",
                "nav.tiktok|TikTok|TikTok|TikTok|TikTok|TikTok",
                "nav.telegram|Telegram|Telegram|Telegram|Telegram|Telegram",
                "nav.tasks|任务中心|任務中心|Tasks|タスク|작업",
                "nav.favorites|收藏与喜欢|收藏與喜歡|Favorites|お気に入り|즐겨찾기",
                "nav.following|订阅关注|訂閱關注|Following|フォロー|팔로우",
                "nav.settings|设置|設定|Settings|設定|설정",
                "top.theme.light|☀ 浅色|☀ 淺色|☀ Light|☀ ライト|☀ 라이트",
                "top.theme.dark|☾ 深色|☾ 深色|☾ Dark|☾ 다크|☾ 다크",
                "top.language|语言|語言|Language|言語|언어",
                // 语言名称按当前界面语言显示，避免中文界面下拉里仍出现「한국어」等外语
                "lang.zh-CN|简体中文|簡體中文|Simplified Chinese|簡体字中国語|간체 중국어",
                "lang.zh-TW|繁体中文|繁體中文|Traditional Chinese|繁体字中国語|번체 중국어",
                "lang.en|英语|英語|English|英語|영어",
                "lang.ja|日语|日語|Japanese|日本語|일본어",
                "lang.ko|韩语|韓語|Korean|韓国語|한국어",
                // MDI 宿主菜单
                "menu.window|窗口(&W)|視窗(&W)|Window(&W)|ウィンドウ(&W)|창(&W)",
                "menu.cascade|层叠|重疊|Cascade|カスケード|계단식",
                "menu.tileH|水平平铺|水平並排|Tile horizontally|横方向に並べる|가로로 배치",
                "menu.tileV|垂直平铺|垂直並排|Tile vertically|縦方向に並べる|세로로 배치",
                "menu.closeAll|关闭所有子窗口|關閉所有子視窗|Close all child windows|すべての子ウィンドウを閉じる|모든 자식 창 닫기",
                "status.local|本地运行|本機執行|Local only|ローカル実行|로컬 실행",
                "status.data|数据仅存于本机|資料僅存於本機|Data stays local|データはローカルのみ|데이터는 로컬에 저장",

                // 首页
                "input.hint|批量模式每行一个链接；作者主页会读取该主页下的作品列表|批量模式每行一個連結；作者主頁會讀取該主頁下的作品清單|One link per line in batch mode; profile mode reads all posts from the author page|バッチモードは1行1リンク、作者モードは投稿一覧を読み込み|일괄 모드는 한 줄에 하나, 작성자 모드는 게시물 목록을 읽습니다",
                "btn.add|加入队列|加入佇列|Add to Queue|キューに追加|대기열 추가",
                "btn.browser|内置浏览器|內建瀏覽器|Built-in browser|内蔵ブラウザ|내장 브라우저",
                "mode.single|单链接|單連結|Single|単一リンク|단일 링크",
                "mode.batch|批量链接|批量連結|Batch|複数リンク|일괄 링크",
                "mode.author|作者主页|作者主頁|Profile|作者ページ|작성자 홈",
                "field.quality|画质|畫質|Quality|画質|화질",
                "field.cookie|登录状态|登入狀態|Login|ログイン|로그인",
                "btn.login|登录获取 Cookie|登入取得 Cookie|Get Cookie|Cookie 取得|Cookie 가져오기",
                "field.keyword|标题关键词|標題關鍵詞|Keyword|キーワード|제목 키워드",
                "field.max|最多条数|最多筆數|Max items|最大件数|최대 개수",
                "hint.mode|批量模式每行一个链接；作者主页会读取该主页下的作品列表|批量模式每行一個連結；作者主頁會讀取該主頁下的作品列表|One link per line in batch mode; profile mode reads all works|バッチモードは1行1リンク。作者ページは作品一覧を取得|일괄 모드는 한 줄에 하나, 작성자 모드는 작품 목록을 읽습니다",
                "field.saveTo|保存到|儲存到|Save to|保存先|저장 위치",
                "btn.importCookie|导入 cookies.txt|匯入 cookies.txt|Import cookies.txt|cookies.txt を読み込む|cookies.txt 가져오기",
                "field.published|发布时间|發布時間|Published|投稿日|게시일",
                "label.to|至|至|to|～|~",
                "tab.queue|下载队列|下載佇列|Queue|ダウンロードキュー|다운로드 대기열",
                "tab.history|历史记录|歷史記錄|History|履歴|기록",
                "col.select|选|選|Sel|選択|선택",
                "col.title|标题|標題|Title|タイトル|제목",
                "col.author|作者|作者|Author|投稿者|작성자",
                "col.published|发布时间|發布時間|Published|投稿日|게시일",
                "col.status|状态|狀態|Status|状態|상태",
                "col.progress|进度|進度|Progress|進捗|진행",
                "col.platform|平台|平台|Platform|プラットフォーム|플랫폼",
                "col.error|失败原因|失敗原因|Error|失敗理由|실패 이유",
                "col.downloaded|下载时间|下載時間|Downloaded|ダウンロード日時|다운로드 시간",
                "col.file|文件|檔案|File|ファイル|파일",
                "btn.redownload|重新下载|重新下載|Redownload|再ダウンロード|다시 다운로드",
                "btn.remove|移除|移除|Remove|削除|제거",
                "btn.openHistory|打开记录文件|開啟記錄檔|Open history file|履歴ファイルを開く|기록 파일 열기",
                "btn.clearHistory|清空历史|清空歷史|Clear history|履歴を消去|기록 지우기",
                "label.saveTo|保存到|儲存到|Save to|保存先|저장 위치",
                "btn.browse|选择|選擇|Browse|選択|찾아보기",
                "btn.openFolder|打开目录|開啟資料夾|Open folder|フォルダーを開く|폴더 열기",
                "btn.clearQueue|清空队列|清空佇列|Clear queue|キューを消去|대기열 지우기",
                "btn.start|开始下载|開始下載|Start|ダウンロード開始|다운로드 시작",
                "btn.cancel|取消|取消|Cancel|キャンセル|취소",
                "status.ready|就绪|就緒|Ready|準備完了|준비",
                "empty.queue|队列为空 —— 在上方粘贴链接后点「加入队列」|佇列為空 —— 在上方貼上連結後點「加入佇列」|Queue is empty — paste a link above and click Add to Queue|キューは空です。上にリンクを貼り付けて「キューに追加」|대기열이 비어 있습니다. 위에 링크를 붙여넣고 추가하세요",
                "empty.history|暂无下载记录|暫無下載記錄|No downloads yet|ダウンロード履歴はまだありません|다운로드 기록이 없습니다",
                "date.enable|启用|啟用|Enable|有効|사용",
                "date.from|从|從|From|から|부터",
                "date.to|至|至|To|まで|까지",
                "date.hint|勾选后按发布时间筛选|勾選後按發布時間篩選|Check to filter by publish date|チェックすると公開日で絞り込み|선택하면 게시일로 필터링",

                // 画质 / Cookie
                "quality.best|最高画质|最高畫質|Best|最高画質|최고 화질",
                "quality.audio|仅音频 (MP3)|僅音訊 (MP3)|Audio only (MP3)|音声のみ (MP3)|오디오만 (MP3)",
                "cookie.none|不读取 Cookie|不讀取 Cookie|No Cookie|Cookie なし|Cookie 사용 안 함",
                "cookie.edge|从 Edge 读取|從 Edge 讀取|From Edge|Edge から|Edge에서",
                "cookie.chrome|从 Chrome 读取|從 Chrome 讀取|From Chrome|Chrome から|Chrome에서",
                "cookie.firefox|从 Firefox 读取|從 Firefox 讀取|From Firefox|Firefox から|Firefox에서",
                "cookie.file|cookies.txt 文件|cookies.txt 檔案|cookies.txt file|cookies.txt ファイル|cookies.txt 파일",

                // 功能页
                "page.quick|快速开始|快速開始|Quick start|クイックスタート|빠른 시작",
                "page.loginHint|登录后在首页粘贴该平台的链接即可下载； Cookie 会自动应用到下载。|登入後在首頁貼上該平台的連結即可下載； Cookie 會自動套用。|Log in, then paste a link on the Home page. Cookies are applied automatically.|ログイン後、ホームでリンクを貼り付けてください。Cookie は自動適用されます。|로그인 후 홈에서 링크를 붙여넣으세요. 쿠키는 자동 적용됩니다.",
                "page.downloadGuide|下载引导|下載引導|Download guide|ダウンロードガイド|다운로드 안내",
                "page.features|功能说明|功能說明|Features|機能|기능",
                "page.about|关于首页|關於首頁|About Home|ホームについて|홈 정보",

                // 消息
                "msg.pasteLink|请先粘贴视频链接。|請先貼上影片連結。|Please paste a video link first.|動画リンクを貼り付けてください。|먼저 동영상 링크를 붙여넣으세요.",
                "msg.noLink|没有识别到有效链接。|沒有辨識到有效連結。|No valid link found.|有効なリンクがありません。|유효한 링크가 없습니다.",
                "msg.selectItems|请先在队列里勾选要下载的视频。|請先在佇列中勾選要下載的影片。|Please select videos in the queue first.|先にキューで動画を選択してください。|먼저 대기열에서 동영상을 선택하세요.",
                "msg.selectFolder|请选择保存目录。|請選擇儲存目錄。|Please choose a save folder.|保存先フォルダーを選択してください。|저장 폴더를 선택하세요.",
                "msg.folderMissing|保存目录还不存在。|儲存目錄還不存在。|The save folder does not exist yet.|保存先フォルダーがありません。|저장 폴더가 없습니다.",
                "msg.done|全部处理完成|全部處理完成|All done|すべて完了|모두 완료",
                "msg.cancelled|已取消|已取消|Cancelled|キャンセル|취소됨",
                "msg.failed|下载失败|下載失敗|Download failed|ダウンロード失敗|다운로드 실패",
                "msg.clearHistoryConfirm|清空后已下载记录会丢失，下次批量下载将不再自动跳过。确定清空？|清空後已下載記錄會遺失，下次批次下載將不再自動略過。確定清空？|Clearing history loses downloaded records and items will no longer be skipped. Continue?|履歴を消去するとダウンロード記録が失われます。続けますか？|기록을 지우면 다운로드 기록이 사라집니다. 계속하시겠습니까?",
                "msg.profileHint|这是作者主页链接，不是单个作品。|這是作者主頁連結，不是單個作品。|This is a profile link, not a single video.|これは作者ページのリンクで、個別の動画ではありません。|이것은 작성자 홈 링크이며 단일 동영상이 아닙니다.",
                "msg.switchProfile|请把上面的输入方式切换成“作者主页”，再点“加入队列”。|請將上面的輸入方式切換成「作者主頁」，再點「加入佇列」。|Switch to profile mode above, then click Add to Queue.|上の入力を「作者モード」に切り替えてから追加してください。|위 입력을 작성자 모드로 전환한 후 추가하세요.",

                // 登录状态 / 卡片标题 / 设置页
                "login.loggedOut|未登录|未登入|Not logged in|ログインなし|로그인 안 됨",
                "login.loggedIn|已登录|已登入|Logged in|ログイン済み|로그인됨",
                "login.loggedInAt|已登录 · {0}|已登入 · {0}|Logged in · {0}|ログイン済み · {0}|로그인됨 · {0}",
                "card.features|功能说明|功能說明|Features|機能|기능",
                "card.shortcuts|快捷键|快捷鍵|Shortcuts|ショートカット|단축키",
                "card.versionUpdate|版本与更新|版本與更新|Version & updates|バージョンと更新|버전 및 업데이트",
                "card.operation|操作|操作|Actions|操作|작업",
                "card.log|运行日志（所有页面共享）|執行日誌（所有頁面共用）|Activity log (shared by all pages)|動作ログ（全画面共通）|실행 로그(모든 페이지 공유)",
                "card.authorArchive|作者档案（已下载抖音作者）|作者檔案（已下載抖音作者）|Author archive (downloaded Douyin creators)|作者アーカイブ（ダウンロード済み）|작성자 아카이브(다운로드 완료)",
                "card.queueDetail|队列明细（实时）|佇列明細（即時）|Queue details (live)|キュー詳細（リアルタイム）|대기열 상세(실시간)",
                "settings.checkUpdate|启动时检查更新|啟動時檢查更新|Check for updates on startup|起動時に更新を確認|시작 시 업데이트 확인",
                "settings.repo|仓库|倉庫|Repository|リポジトリ|저장소",
                "settings.checkNow|立即检查|立即檢查|Check now|今すぐ確認|지금 확인",
                "settings.changelog|更新日志|更新日誌|Changelog|更新履歴|업데이트 로그",
                "settings.versionInfo|当前版本 {0} ({1})  ·  全局 Cookie {2} 条（一次登录，全窗口生效）|目前版本 {0} ({1})  ·  全域 Cookie {2} 筆（一次登入，所有視窗生效）|Current version {0} ({1})  ·  {2} global cookies (one login for all windows)|現在のバージョン {0} ({1})  ·  グローバル Cookie {2} 件（一度のログインで全画面に適用）|현재 버전 {0} ({1})  ·  전역 쿠키 {2}개(한 번 로그인하면 모든 창에 적용)",
                "shortcut.paste|从剪贴板添加链接|從剪貼簿新增連結|Add links from clipboard|クリップボードからリンクを追加|클립보드에서 링크 추가",
                "shortcut.start|开始下载|開始下載|Start download|ダウンロード開始|다운로드 시작",
                "shortcut.cancel|取消当前任务|取消目前任務|Cancel current task|現在のタスクをキャンセル|현재 작업 취소",
                "shortcut.theme|切换明暗主题|切換明暗主題|Toggle light/dark theme|明暗テーマを切り替え|밝기 테마 전환",
                "shortcut.language|切换语言|切換語言|Switch language|言語を切り替え|언어 전환",
                "shortcut.folder|打开保存目录|開啟儲存目錄|Open save folder|保存フォルダーを開く|저장 폴더 열기",
                "fav.type|列表类型|清單類型|List type|リスト種別|목록 유형",
                "fav.like|喜欢|喜歡|Liked|いいね|좋아요",
                "fav.collect|收藏|收藏|Saved|お気に入り|저장됨",
                "fav.mix|合集|合集|Collection|コレクション|모음집",
                "action.refreshTasks|刷新任务状态|重新整理任務狀態|Refresh task status|タスク状態を更新|작업 상태 새로고침",
                "action.readFavorites|读取喜欢 / 收藏|讀取喜歡 / 收藏|Read liked / saved|いいね / お気に入りを読み込む|좋아요 / 저장됨 읽기",
                "action.openFollowing|打开订阅管理|開啟訂閱管理|Open subscriptions|フォロー管理を開く|구독 관리 열기",
                "hint.tasks|实时显示队列进度、状态与失败明细；作者档案点头像或按钮即可后台追更。|即時顯示佇列進度、狀態與失敗明細；作者檔案點頭像或按鈕即可背景追更。|Live queue progress, status and errors; chase creators from the archive with one click.|キューの進捗・状態・失敗詳細をリアルタイム表示。作者アーカイブからワンクリックで差分更新。|대기열 진행률·상태·실패 내역을 실시간 표시하며 작성자 아카이브에서 원클릭 추적 가능.",
                "hint.favorites|打开抖音“喜欢/收藏”页，页面内签名通道读取作品并加入队列。|開啟抖音「喜歡/收藏」頁，頁面內簽章通道讀取作品並加入佇列。|Open the Douyin liked/saved page and read posts through the in-page signing channel.|抖音の「いいね/お気に入り」ページを開き、ページ内の署名チャネルで投稿を読み込みます。|Douyin '좋아요/저장됨' 페이지를 열고 페이지 내 서명 채널로 게시물을 읽습니다.",
                "hint.following|同步关注列表、订阅博主、备注与增量追更（对齐 Douzy subscriptions）。|同步追蹤清單、訂閱作者、備註與增量追更（對齊 Douzy subscriptions）。|Sync following list, subscriptions, notes and incremental updates.|フォロー一覧、購読、メモ、差分更新を同期します。|팔로우 목록, 구독, 메모, 증분 업데이트를 동기화합니다.",
                "btn.backHome|回首页下载|回首頁下載|Back to download|ダウンロード画面へ|다운로드 홈으로",
                "btn.cancelSelected|取消所选|取消所選|Cancel selected|選択をキャンセル|선택 취소",
                "btn.retrySelected|重下所选|重下所選|Retry selected|選択を再ダウンロード|선택 다시 다운로드",
                "msg.selectTask|请先在下方表格选中一条任务。|請先在下方表格選取一條任務。|Please select a task in the table first.|先に下の表でタスクを選択してください。|먼저 아래 표에서 작업을 선택하세요.",
                "task.stats|任务统计：共 {0} 条  ·  等待 {1}  ·  进行中 {2}  ·  已完成 {3}  ·  失败/取消 {4}|任務統計：共 {0} 筆  ·  等待 {1}  ·  進行中 {2}  ·  已完成 {3}  ·  失敗/取消 {4}|Tasks: {0} total  ·  {1} waiting  ·  {2} running  ·  {3} done  ·  {4} failed/cancelled|タスク統計：全 {0} 件  ·  待機 {1}  ·  進行中 {2}  ·  完了 {3}  ·  失敗/キャンセル {4}|작업 통계: 총 {0}건  ·  대기 {1}  ·  진행 {2}  ·  완료 {3}  ·  실패/취소 {4}",
                "task.sub|订阅追更：已订阅 {0} 位  ·  启用 {1} 位  ·  {2}|訂閱追更：已訂閱 {0} 位  ·  啟用 {1} 位  ·  {2}|Subscriptions: {0} followed  ·  {1} active  ·  {2}|フォロー更新：{0} 人登録  ·  {1} 人有効  ·  {2}|구독 추적: {0}명 구독  ·  {1}명 활성  ·  {2}",
                "task.douyinLoggedIn|抖音已登录|抖音已登入|Douyin logged in|抖音ログイン済み|Douyin 로그인됨",
                "task.douyinLoggedOut|抖音未登录（追更需登录）|抖音未登入（追更需登入）|Douyin not logged in (required for updates)|抖音未ログイン（更新追跡にはログイン必要）|Douyin 로그인 안 됨(추적 시 필요)",
                "task.noAuthors|  暂无已下载的抖音作者。下载完成后，作者头像会显示在这里。|  暫無已下載的抖音作者。下載完成後，作者頭像會顯示在這裡。|  No downloaded Douyin creators yet. Avatars appear here after a download.|  ダウンロード済みの抖音作者はいません。完了するとここに表示されます。|  다운로드한 Douyin 작성자가 없습니다. 완료 후 여기에 표시됩니다.",
                "task.authorCount|已下载 {0} 条|已下載 {0} 筆|{0} downloaded|{0} 件ダウンロード|{0}건 다운로드",
                "btn.submitIncremental|提交增量更新|提交增量更新|Submit incremental update|差分更新を送信|증분 업데이트 제출",
                "task.authorChaseHint|点击头像或下方按钮：后台读取该作者新增作品并加入队列|點頭像或下方按鈕：背景讀取該作者新增作品並加入佇列|Click avatar or button below: read new posts in background and add to queue|アバターまたは下のボタン：新着作品をバックグラウンドで読み込みキューへ|아바타 또는 아래 버튼: 새 작품을 백그라운드로 읽어 대기열에 추가",
                "chase.title|提交增量更新|提交增量更新|Submit incremental update|差分更新を送信|증분 업데이트 제출",
                "chase.author|作者：{0}|作者：{0}|Creator: {0}|作者: {0}|작성자: {0}",
                "chase.count|任务数量|任務數量|Post count|作品数|작품 수",
                "chase.quality|下载画质|下載畫質|Quality|画質|화질",
                "chase.all|全部（不限量）|全部（不限量）|All (unlimited)|すべて（無制限）|전체 (무제한)",
                "chase.q.origin|原画（最高画质）|原畫（最高畫質）|Original (best)|オリジナル（最高画質）|원화 (최고 화질)",
                "chase.hint|按所选数量与画质读取主页；下载历史中已有的作品会自动跳过。|依所選數量與畫質讀取主頁；下載記錄中已有的作品會自動跳過。|Read the profile with the selected count and quality; posts already in history are skipped.|選択した件数と画質でホームを読み込み、履歴済みの作品は自動的にスキップします。|선택한 수량과 화질로 홈을 읽고, 이미 다운로드한 작품은 자동으로 건너뜁니다.",
                "chase.noHistory|无下载记录，按配置数量与画质全量读取主页|無下載記錄，依設定數量與畫質全量讀取主頁|No download history: reading the profile with the configured count and quality|ダウンロード履歴がないため、設定した件数と画質で全件読み込み|다운로드 기록이 없어 설정한 수량과 화질로 전체를 읽습니다",
                "chase.skipped|已下载作品跳过 {0} 条|已下載作品跳過 {0} 筆|Skipped {0} already-downloaded posts|ダウンロード済みを {0} 件スキップ|이미 다운로드한 작품 {0}건 건너뜀",
                "login.card.account|账号|帳號|Account|アカウント|계정",
                "login.card.cookies|Cookie 数|Cookie 數|Cookies|Cookie 수|쿠키 수",
                "login.card.sync|最近同步|最近同步|Last sync|最終同期|최근 동기화",
                "login.card.yes|已登录|已登入|Logged in|ログイン済み|로그인됨",
                "login.card.no|未登录|未登入|Not logged in|未ログイン|로그인 안 됨",
                "login.cardTip|一次登录，全软件共用 Cookie。刷新会从全局浏览器会话重新导出；退出只清除本平台登录态。|一次登入，全軟體共用 Cookie。重新整理會從全域瀏覽器工作階段重新匯出；登出只清除本平台登入狀態。|One login, cookies shared app-wide. Refresh re-exports from the global browser session; sign out clears only this platform.|一度ログインすれば Cookie はアプリ全体で共有。更新はグローバルセッションから再エクスポート、ログアウトはこのプラットフォームのみ解除。|한 번 로그인하면 앱 전체에서 쿠키를 공유합니다. 새로고침은 전역 세션에서 다시 내보내고, 로그아웃은 이 플랫폼만 해제합니다.",
                "btn.refreshCookie|刷新 Cookie|重新整理 Cookie|Refresh cookies|Cookie 更新|쿠키 새로고침",
                "btn.logout|退出登录|登出|Sign out|ログアウト|로그아웃",
                "status.refreshingCookie|正在刷新 Cookie ...|正在重新整理 Cookie ...|Refreshing cookies ...|Cookie を更新中...|쿠키 새로고침 중...",
                "status.loggingOut|正在退出登录 ...|正在登出 ...|Signing out ...|ログアウト中...|로그아웃 중...",
                "msg.logoutConfirm|确定退出「{0}」的登录吗？只会清除本平台 Cookie，其它平台不受影响。|確定登出「{0}」嗎？只會清除本平台 Cookie，其它平台不受影響。|Sign out of {0}? Only this platform's cookies are cleared.|「{0}」からログアウトしますか？このプラットフォームの Cookie のみ削除されます。|'{0}'에서 로그아웃할까요? 이 플랫폼의 쿠키만 삭제됩니다.",
                "log.cookieRefreshed|{0} Cookie 已刷新并写回全局会话|{0} Cookie 已重新整理並寫回全域工作階段|{0} cookies refreshed and written back to the global session|{0} の Cookie を更新しグローバルセッションへ書き戻しました|{0} 쿠키를 새로고침하여 전역 세션에 다시 기록",
                "log.loggedOut|{0} 已退出登录，全局 Cookie 已重建|{0} 已登出，全域 Cookie 已重建|{0} signed out; global cookies rebuilt|{0} をログアウトし、グローバル Cookie を再構築しました|{0} 로그아웃, 전역 쿠키 재구성",
                "msg.authorNoSecUid|该作者缺少主页标识，请重新下载其作品后再追更。|該作者缺少主頁識別碼，請重新下載其作品後再追更。|This author has no profile ID. Re-download one of their posts first.|この作者にはページ ID がありません。作品を再ダウンロードしてください.|이 작성자에게 홈 ID가 없습니다. 작품을 다시 다운로드하세요.",
                "status.chasingAuthor|正在追更 {0} ...|正在追更 {0} ...|Chasing {0} ...|{0} の新着を確認中...|{0} 추적 중...",
                "msg.authorChaseDone|{0} 追更完成：读取 {1} 条，新增 {2} 条已加入队列|{0} 追更完成：讀取 {1} 筆，新增 {2} 筆已加入佇列|{0} chase done: read {1}, added {2} to the queue|{0} 更新確認完了：{1} 件読み取り、{2} 件追加|{0} 추적 완료: {1}건 확인, {2}건 대기열 추가",
                "title.bindAuthor|绑定作者主页|綁定作者主頁|Bind author profile|作者ページを紐付け|작성자 홈 연결",
                "msg.bindAuthor|作者「{0}」的旧下载记录没有主页标识，请粘贴其抖音主页链接（只需填一次）：|作者「{0}」的舊下載記錄沒有主頁識別碼，請貼上其抖音主頁連結（只需填一次）：|Old downloads for \"{0}\" have no profile ID. Paste the Douyin profile URL once:|「{0}」の古い履歴にはページ ID がありません。抖音のホーム URL を一度入力してください:|'{0}'의 이전 기록에 홈 ID가 없습니다. Douyin 홈 링크를 한 번 입력하세요:",
                "msg.invalidProfile|未能从链接中解析出主页标识，请使用 https://www.douyin.com/user/... 形式的完整链接。|無法從連結解析出主頁識別碼，請使用 https://www.douyin.com/user/... 形式的完整連結。|No profile ID found. Use a full https://www.douyin.com/user/... link.|ホーム ID を解析できませんでした。https://www.douyin.com/user/... の完全なリンクを使ってください.|홈 ID를 찾을 수 없습니다. https://www.douyin.com/user/... 형식의 전체 링크를 사용하세요.",
                "btn.ok|确定|確定|OK|OK|확인",
                "msg.busy|当前有任务正在执行，请稍后再试。|目前有任務正在執行，請稍後再試。|A task is running. Please try again later.|現在タスクを実行中です。しばらくしてからお試しください。|작업이 실행 중입니다. 나중에 다시 시도하세요.",
                "msg.loginNeeded|读取喜欢 / 收藏需要先登录抖音。现在打开登录窗口吗？\\n（登录一次后 Cookie 全软件生效，无需重复登录）|讀取喜歡 / 收藏需要先登入抖音。現在開啟登入視窗嗎？\\n（登入一次後 Cookie 全軟體生效，無需重複登入）|Reading liked/saved requires Douyin login. Open the login window now?\\n(One login applies everywhere.)|いいね / お気に入りの読み込みには抖音ログインが必要です。ログイン画面を開きますか？\\n（一度ログインすれば全画面で有効です）|좋아요/저장됨을 읽으려면 Douyin 로그인이 필요합니다. 로그인 창을 열까요?\\n(한 번 로그인하면 모든 창에 적용됩니다)",
                "title.loginNeeded|需要登录|需要登入|Login required|ログインが必要|로그인 필요",
                "status.reading|读取列表...|讀取清單...|Reading list...|リストを読み込み中...|목록 읽는 중...",
                "title.readFailed|读取失败|讀取失敗|Read failed|読み込み失敗|읽기 실패",
                "summary.read|共 {0} 条，新增 {1} 条|共 {0} 筆，新增 {1} 筆|{0} total, {1} new|全 {0} 件、新規 {1} 件|총 {0}건, 신규 {1}건",
                "log.completed|[完成] {0}|[完成] {0}|[Done] {0}|[完了] {0}|[완료] {0}",
                "log.readDone|列表读取完成：{0}|清單讀取完成：{0}|List read complete: {0}|リスト読み込み完了：{0}|목록 읽기 완료: {0}",
                "log.readFailed|读取列表失败：{0}|讀取清單失敗：{0}|Failed to read list: {0}|リスト読み込み失敗：{0}|목록 읽기 실패: {0}",
                "status.added|新增 {0} 条到下载队列|新增 {0} 筆到下載佇列|{0} added to the queue|ダウンロードキューに {0} 件追加|다운로드 대기열에 {0}건 추가",
                "log.subscriptionAdded|订阅追更：新增 {0} 条到下载队列|訂閱追更：新增 {0} 筆到下載佇列|Subscription update: {0} added to the queue|フォロー更新：キューに {0} 件追加|구독 추적: 대기열에 {0}건 추가",
                "status.subscriptionAdded|订阅追更新增 {0} 条|訂閱追更新增 {0} 筆|Subscription update added {0}|フォロー更新で {0} 件追加|구독 추적으로 {0}건 추가",

                // 队列状态（内部值保留中文，仅显示层本地化）
                "status.waiting|等待|等待|Waiting|待機|대기",
                "status.downloading|下载中|下載中|Downloading|ダウンロード中|다운로드 중",
                "status.completed|完成|完成|Completed|完了|완료",
                "status.failed|失败|失敗|Failed|失敗|실패",
                "status.cancelled|已取消|已取消|Cancelled|キャンセル済み|취소됨",
                "status.skippedDownloaded|跳过(已下载)|略過(已下載)|Skipped (downloaded)|スキップ(ダウンロード済み)|건너뜀(다운로드 완료)",
                "status.skippedFilter|跳过(筛选)|略過(篩選)|Skipped (filtered)|スキップ(フィルター)|건너뜀(필터)",
                "status.waitingDownloaded|等待（已下载过）|等待（已下載過）|Waiting (already downloaded)|待機（ダウンロード済み）|대기(이미 다운로드됨)",
                "status.infoFailed|信息读取失败|資訊讀取失敗|Info read failed|情報読み込み失敗|정보 읽기 실패",
                "status.unparsed|未解析（请重新加入队列）|未解析（請重新加入佇列）|Unparsed (add to queue again)|未解析（再キューへ）|분석 안 됨(다시 추가)",
                "title.hint|提示|提示|Hint|ヒント|힌트",
                "msg.readFailed|读取失败|讀取失敗|Read failed|読み込み失敗|읽기 실패",
                "msg.downloadFailed|下载失败|下載失敗|Download failed|ダウンロード失敗|다운로드 실패",
                "status.readingLinks|读取链接...|讀取連結...|Reading links...|リンクを読み込み中...|링크 읽는 중...",
                "status.readingProfile|读取抖音主页|讀取抖音主頁|Reading Douyin profile|抖音ページを読み込み中|Douyin 홈 읽는 중",
                "status.readingInfo|读取视频信息 {0}/{1} ...|讀取影片資訊 {0}/{1} ...|Reading video info {0}/{1} ...|動画情報 {0}/{1} を読み込み中...|동영상 정보 {0}/{1} 읽는 중...",
                "batch.preparing|准备：{0}|準備：{0}|Preparing: {0}|準備中：{0}|준비: {0}",
                "batch.progress|进度 {0}/{1}|進度 {0}/{1}|Progress {0}/{1}|進行 {0}/{1}|진행 {0}/{1}",
                "batch.downloading|下载中：{0}  {1}%  {2}|下載中：{0}  {1}%  {2}|Downloading: {0}  {1}%  {2}|ダウンロード中：{0}  {1}%  {2}|다운로드 중: {0}  {1}%  {2}",

                // 首页状态 / 对话框 / 更新
                "input.placeholder|粘贴视频链接，每行一个（批量模式）|貼上影片連結，每行一個（批量模式）|Paste video links, one per line (batch mode)|動画リンクを1行ずつ貼り付け（一括モード）|동영상 링크를 한 줄에 하나씩 붙여넣기(일괄 모드)",
                "msg.queueCount|队列共 {0} 条|佇列共 {0} 筆|{0} items in queue|キューに {0} 件|대기열 {0}건",
                "status.preparing|准备下载...|準備下載...|Preparing download...|ダウンロード準備中...|다운로드 준비 중...",
                "status.cancelling|正在取消...|正在取消...|Cancelling...|キャンセル中...|취소 중...",
                "status.queueCleared|队列已清空|佇列已清空|Queue cleared|キューを消去しました|대기열이 비어 있습니다",
                "status.cookieGlobal|Cookie 已全局生效：{0}|Cookie 已全域生效：{0}|Cookie applied globally: {0}|Cookie が全体で有効：{0}|쿠키가 전역 적용됨: {0}",
                "title.alreadyLoggedIn|已登录|已登入|Already logged in|ログイン済み|이미 로그인됨",
                "msg.reuseCookie|{0} 的登录 Cookie 已在软件内全局生效（{1} 条），无需重复登录。\\n\\n点「是」直接沿用现有登录态；点「否」打开登录窗口以便换账号。|{0} 的登入 Cookie 已在軟體內全域生效（{1} 筆），無需重複登入。\\n\\n點「是」直接沿用現有登入狀態；點「否」開啟登入視窗以便換帳號。|{0} login cookies are already active globally ({1} entries). No need to sign in again.\\n\\nYes: reuse the current session. No: open the login window to switch accounts.|{0} のログイン Cookie は既に全体で有効です（{1} 件）。再ログインは不要です。\\n\\n「はい」で既存セッションを再利用、「いいえ」でログイン画面を開きます。|{0} 로그인 쿠키가 전역 적용 중입니다({1}개). 다시 로그인할 필요가 없습니다.\\n\\n'예'는 기존 세션 사용, '아니요'는 로그인 창을 엽니다.",
                "title.clearHistory|清空历史|清空歷史|Clear history|履歴を消去|기록 지우기",
                "msg.folderUnavailable|保存目录不可用：{0}|儲存目錄不可用：{0}|Save folder unavailable: {0}|保存フォルダーが使用できません：{0}|저장 폴더를 사용할 수 없습니다: {0}",
                "msg.fileMissing|文件不存在：{0}|檔案不存在：{0}|File not found: {0}|ファイルがありません：{0}|파일이 없습니다: {0}",
                "title.checkUpdate|检查更新|檢查更新|Check for updates|更新を確認|업데이트 확인",
                "msg.updateFailed|检查更新失败：{0}|檢查更新失敗：{0}|Update check failed: {0}|更新確認に失敗：{0}|업데이트 확인 실패: {0}",
                "msg.latestVersion|当前已是最新版本（{0}）。|目前已是最新版本（{0}）。|You are up to date ({0}).|最新バージョンです（{0}）。|현재 최신 버전입니다({0}).",
                "msg.newVersion|发现新版本 {0}（当前 {1}）。|發現新版本 {0}（目前 {1}）。|New version {0} available (current {1}).|新しいバージョン {0} があります（現在 {1}）。|새 버전 {0}이 있습니다(현재 {1}).",
                "msg.downloadAsset|是否下载更新包？|是否下載更新包？|Download the update package?|更新パッケージをダウンロードしますか？|업데이트 패키지를 다운로드할까요?",
                "msg.openRelease|是否打开发布页面？|是否開啟發布頁面？|Open the release page?|リリースページを開きますか？|릴리스 페이지를 열까요?",
                "title.newVersion|发现新版本|發現新版本|New version available|新しいバージョン|새 버전",
                "note.notesTruncated|\\n…（完整内容见发布页）|\\n…（完整內容見發布頁）|\\n… (full notes on the release page)|\\n…（全文はリリースページへ）|\\n…(전체 내용은 릴리스 페이지)",
                "status.downloadingUpdate|正在下载更新包...|正在下載更新包...|Downloading update package...|更新パッケージをダウンロード中...|업데이트 패키지 다운로드 중...",
                "msg.updateDownloaded|更新包已下载到：\\n{0}\\n\\n大小 {1} MB。\\n\\n请关闭本程序后，解压覆盖程序目录即可完成升级。\\n\\n现在打开所在文件夹吗？|更新包已下載到：\\n{0}\\n\\n大小 {1} MB。\\n\\n請關閉本程式後，解壓覆蓋程式目錄即可完成升級。\\n\\n現在開啟所在資料夾嗎？|Update package downloaded to:\\n{0}\\n\\nSize {1} MB.\\n\\nClose this app, then extract over the program folder to upgrade.\\n\\nOpen the folder now?|更新パッケージをダウンロードしました：\\n{0}\\n\\nサイズ {1} MB。\\n\\nプログラムを終了し、プログラムフォルダーに上書き展開してください。\\n\\nフォルダーを開きますか？|업데이트 패키지 다운로드 완료:\\n{0}\\n\\n크기 {1} MB.\\n\\n프로그램을 종료한 뒤 압축을 풀어 프로그램 폴더에 덮어쓰세요.\\n\\n폴더를 열까요?",
                "title.updateDownloaded|更新包已下载|更新包已下載|Update downloaded|更新パッケージをダウンロードしました|업데이트 다운로드 완료",
                "msg.updateDownloadFailed|下载更新包失败：\\n{0}|下載更新包失敗：\\n{0}|Failed to download update package:\\n{0}|更新パッケージのダウンロードに失敗：\\n{0}|업데이트 패키지 다운로드 실패:\\n{0}",

                // 各页面副标题
                "page.home.subtitle|粘贴链接，开始下载|貼上連結，開始下載|Paste a link and start downloading|リンクを貼り付けてダウンロード開始|링크를 붙여넣고 다운로드 시작",
                "page.douyin.subtitle|无水印视频 / 图集 / 音乐  ·  内置浏览器解析|無浮水印影片 / 圖集 / 音樂  ·  內建瀏覽器解析|Watermark-free videos / albums / music  ·  built-in browser|ウォーターマークなし動画 / アルバム / 音楽  ·  内蔵ブラウザ|워터마크 없는 동영상 / 앨범 / 음악  ·  내장 브라우저",
                "page.xiaohongshu.subtitle|笔记 / 视频链接解析与下载|筆記 / 影片連結解析與下載|Note / video link parsing and download|ノート / 動画リンクの解析とダウンロード|노트 / 동영상 링크 분석 및 다운로드",
                "page.bilibili.subtitle|B 站视频 / 合集  ·  支持高清画质|B 站影片 / 合集  ·  支援高畫質|Bilibili videos / collections  ·  HD supported|B 站動画 / コレクション  ·  高画質対応|Bilibili 동영상 / 모음  ·  HD 지원",
                "page.youtube.subtitle|YouTube 视频 / Shorts / 字幕 / MP3|YouTube 影片 / Shorts / 字幕 / MP3|YouTube videos / Shorts / subtitles / MP3|YouTube 動画 / Shorts / 字幕 / MP3|YouTube 동영상 / Shorts / 자막 / MP3",
                "page.x.subtitle|X (Twitter) 媒体  ·  需登录|X (Twitter) 媒體  ·  需登入|X (Twitter) media  ·  login required|X (Twitter) メディア  ·  ログイン必要|X(Twitter) 미디어  ·  로그인 필요",
                "page.tiktok.subtitle|TikTok 视频  ·  内置浏览器解析|TikTok 影片  ·  內建瀏覽器解析|TikTok videos  ·  built-in browser|TikTok 動画  ·  内蔵ブラウザ|TikTok 동영상  ·  내장 브라우저",
                "page.telegram.subtitle|Telegram 频道 / 群组媒体|Telegram 頻道 / 群組媒體|Telegram channel / group media|Telegram チャンネル / グループメディア|Telegram 채널 / 그룹 미디어",
                "page.tasks.subtitle|查看下载任务、进度与失败明细|檢視下載任務、進度與失敗明細|View download tasks, progress and failures|ダウンロードタスク、進捗、失敗詳細を確認|다운로드 작업, 진행률, 실패 내역 확인",
                "page.favorites.subtitle|收藏夹与喜欢的作品|收藏夾與喜歡的作品|Saved and liked posts|お気に入りといいねした投稿|저장됨 및 좋아요한 게시물",
                "page.following.subtitle|关注的博主更新自动下载|追蹤的作者更新自動下載|Auto-download updates from followed creators|フォロー作者の更新を自動ダウンロード|팔로우 작성자의 새 게시물 자동 다운로드",
                "page.settings.subtitle|下载、网络与外观设置|下載、網路與外觀設定|Download, network and appearance settings|ダウンロード、ネットワーク、外観の設定|다운로드, 네트워크, 외형 설정",

                // 各页面功能说明
                "page.home.features|• 粘贴单条链接或多条链接开始下载\\n• 支持抖音、B站、YouTube、X 等平台\\n• 画质筛选、标题关键词、发布时间过滤|• 貼上單條或多條連結開始下載\\n• 支援抖音、B站、YouTube、X 等平台\\n• 畫質篩選、標題關鍵詞、發布時間過濾|• Paste one or multiple links to start\\n• Supports Douyin, Bilibili, YouTube, X and more\\n• Quality, keyword and publish-date filters|• 単一または複数のリンクを貼り付けて開始\\n• 抖音、B站、YouTube、X などに対応\\n• 画質・キーワード・投稿日で絞り込み|• 하나 또는 여러 링크를 붙여넣어 시작\\n• Douyin, Bilibili, YouTube, X 등 지원\\n• 화질, 제목 키워드, 게시일 필터",
                "page.douyin.features|• 单条 / 批量链接解析，内置浏览器绕过风控\\n• 作者主页作品列表、收藏与喜欢\\n• 最高画质 / 1080P / 720P / 仅音频 MP3\\n• 断点续传：中断后从已下载部分继续|• 單條 / 批量連結解析，內建瀏覽器繞過風控\\n• 作者主頁作品清單、收藏與喜歡\\n• 最高畫質 / 1080P / 720P / 僅音訊 MP3\\n• 斷點續傳：中斷後從已下載部分繼續|• Single / batch link parsing with built-in browser\\n• Author profile posts, saved and liked lists\\n• Best / 1080P / 720P / audio-only MP3\\n• Resume: continue from the downloaded part|• 単一 / 一括リンク解析、内蔵ブラウザで制限を回避\\n• 作者ページの投稿一覧、お気に入り、いいね\\n• 最高画質 / 1080P / 720P / 音声のみ MP3\\n• レジューム：途中から再開|• 단일 / 일괄 링크 분석, 내장 브라우저로 차단 우회\\n• 작성자 홈 게시물, 저장됨, 좋아요\\n• 최고 화질 / 1080P / 720P / 오디오 전용 MP3\\n• 이어받기: 다운로드한 부분부터 계속",
                "page.xiaohongshu.features|• 笔记 / 视频链接解析与下载\\n• 扫码登录 Cookie 全局复用，避免重复登录\\n• 内置浏览器可见即可解析\\n• 由 yt-dlp 提供解析与下载能力|• 筆記 / 影片連結解析與下載\\n• 掃碼登入 Cookie 全域重用，避免重複登入\\n• 內建瀏覽器可見即可解析\\n• 由 yt-dlp 提供解析與下載能力|• Note / video link parsing and download\\n• One QR login reused globally, no repeated logins\\n• Anything visible in the built-in browser can be parsed\\n• Parsing and download powered by yt-dlp|• ノート / 動画リンクの解析とダウンロード\\n• QR ログインの Cookie を全体で再利用\\n• 内蔵ブラウザで表示できるものを解析\\n• 解析とダウンロードは yt-dlp が担当|• 노트 / 동영상 링크 분석 및 다운로드\\n• QR 로그인 쿠키 전역 재사용, 중복 로그인 방지\\n• 내장 브라우저에서 보이는 항목 분석\\n• 분석 및 다운로드는 yt-dlp 사용",
                "page.bilibili.features|• 视频、合集、UP 主主页批量下载\\n• 1080P 高清（需登录 Cookie）\\n• 按发布时间 / 标题关键词筛选\\n• 由 yt-dlp 提供解析与下载能力|• 影片、合集、UP 主主頁批量下載\\n• 1080P 高畫質（需登入 Cookie）\\n• 依發布時間 / 標題關鍵詞篩選\\n• 由 yt-dlp 提供解析與下載能力|• Videos, collections and UP-owner profiles in batch\\n• 1080P HD (login cookie required)\\n• Filter by publish date / title keyword\\n• Parsing and download powered by yt-dlp|• 動画、コレクション、UP 主ページを一括ダウンロード\\n• 1080P 高画質（ログイン Cookie 必要）\\n• 投稿日 / タイトルキーワードで絞り込み\\n• 解析とダウンロードは yt-dlp が担当|• 동영상, 모음, UP主的 홈 일괄 다운로드\\n• 1080P HD (로그인 쿠키 필요)\\n• 게시일 / 제목 키워드로 필터\\n• 분석 및 다운로드는 yt-dlp 사용",
                "page.youtube.features|• 视频 / Shorts / 播放列表下载\\n• 字幕与 MP3 音频提取\\n• YouTube 账号登录后解锁受限内容\\n• 由 yt-dlp 提供解析与下载能力（需 yt-dlp 插件支持）|• 影片 / Shorts / 播放清單下載\\n• 字幕與 MP3 音訊提取\\n• YouTube 帳號登入後解鎖受限內容\\n• 由 yt-dlp 提供解析與下載能力（需 yt-dlp 外掛支援）|• Videos / Shorts / playlists\\n• Subtitles and MP3 extraction\\n• Sign in to unlock restricted content\\n• Powered by yt-dlp (requires yt-dlp plugins)|• 動画 / Shorts / プレイリストをダウンロード\\n• 字幕と MP3 音声を抽出\\n• ログインで制限付きコンテンツを解除\\n• yt-dlp を使用（プラグインが必要な場合あり）|• 동영상 / Shorts / 재생목록 다운로드\\n• 자막 및 MP3 오디오 추출\\n• 로그인하면 제한 콘텐츠 이용 가능\\n• yt-dlp 사용(플러그인 필요)",
                "page.x.features|• Post 媒体下载、批量链接队列\\n• X 账号登录后下载受限内容\\n• 由 yt-dlp 提供下载能力（依赖第三方插件）|• Post 媒體下載、批量連結佇列\\n• X 帳號登入後下載受限內容\\n• 由 yt-dlp 提供下載能力（依賴第三方外掛）|• Post media download and batch queue\\n• Sign in to download restricted content\\n• Powered by yt-dlp (third-party plugins required)|• Post メディアと一括キューに対応\\n• ログインで制限付きコンテンツをダウンロード\\n• yt-dlp を使用（サードパーティ製プラグインが必要）|• 게시물 미디어 및 일괄 대기열\\n• 로그인 후 제한 콘텐츠 다운로드\\n• yt-dlp 사용(타사 플러그인 필요)",
                "page.tiktok.features|• TikTok 视频解析与下载\\n• 内置浏览器绕过访问限制\\n• 可配置代理（见设置）|• TikTok 影片解析與下載\\n• 內建瀏覽器繞過存取限制\\n• 可設定代理（見設定）|• TikTok video parsing and download\\n• Built-in browser bypasses access limits\\n• Configurable proxy (see settings)|• TikTok 動画の解析とダウンロード\\n• 内蔵ブラウザでアクセス制限を回避\\n• プロキシ設定可能（設定参照）|• TikTok 동영상 분석 및 다운로드\\n• 내장 브라우저로 접근 제한 우회\\n• 프록시 설정 가능(설정 참조)",
                "page.telegram.features|• 频道 / 群组媒体下载\\n• 扫码登录 Telegram 账号\\n• 由 yt-dlp 提供解析与下载能力|• 頻道 / 群組媒體下載\\n• 掃碼登入 Telegram 帳號\\n• 由 yt-dlp 提供解析與下載能力|• Channel / group media download\\n• QR login for Telegram\\n• Parsing and download powered by yt-dlp|• チャンネル / グループメディアをダウンロード\\n• QR で Telegram にログイン\\n• 解析とダウンロードは yt-dlp が担当|• 채널 / 그룹 미디어 다운로드\\n• QR로 Telegram 로그인\\n• 분석 및 다운로드는 yt-dlp 사용",
                "page.tasks.features|• 首页底部的下载队列即为实时任务视图\\n• 每条视频独立进度条，可取消 / 重新下载\\n• 历史记录页保留已完成的作品，支持一键重下|• 首頁底部的下載佇列即為即時任務檢視\\n• 每條影片獨立進度條，可取消 / 重新下載\\n• 歷史記錄頁保留已完成的作品，支援一鍵重下|• The queue at the bottom of Home is the live task view\\n• Each video has its own progress bar with cancel / redownload\\n• Finished posts stay in History for one-click redownload|• ホーム下部のキューがリアルタイムのタスク表示です\\n• 動画ごとに進捗バーがあり、キャンセル / 再ダウンロード可能\\n• 完了した投稿は履歴に残り、ワンクリックで再取得|• 홈 하단의 대기열이 실시간 작업 보기입니다\\n• 각 동영상별 진행률 표시, 취소 / 다시 다운로드 가능\\n• 완료된 게시물은 기록에 남아 한 번으로 다시 다운로드",
                "page.favorites.features|• 抖音收藏夹 / 喜欢的作品列表读取需登录\\n• 登录后在首页选择“作者主页”模式读取\\n• Cookie 由“登录获取 Cookie”窗口自动导出|• 抖音收藏夾 / 喜歡的作品清單讀取需登入\\n• 登入後在首頁選擇「作者主頁」模式讀取\\n• Cookie 由「登入取得 Cookie」視窗自動匯出|• Reading Douyin saved / liked lists requires login\\n• Choose Profile mode on Home after logging in\\n• Cookies are exported automatically by the login window|• 抖音のお気に入り / いいね一覧の読み込みにはログインが必要\\n• ログイン後、ホームで作者モードを選択\\n• Cookie はログイン画面から自動エクスポート|• Douyin 저장됨 / 좋아요 목록은 로그인 필요\\n• 로그인 후 홈에서 작성자 모드 선택\\n• 쿠키는 로그인 창에서 자동 내보내기",
                "page.following.features|• 读取关注列表中博主的最新作品\\n• 与历史记录排重，仅下载新增内容\\n• 复用页面签名通道，与收藏/喜欢同源|• 讀取追蹤清單中作者的最新作品\\n• 與歷史記錄排重，僅下載新增內容\\n• 重用頁面簽章通道，與收藏/喜歡同源|• Read the latest posts from followed creators\\n• Skip items already in History, download only new ones\\n• Shares the page signing channel with saved / liked lists|• フォロー中の作者の最新投稿を読み込む\\n• 履歴と重複を除外し、新着のみダウンロード\\n• お気に入り / いいねと同じ署名チャネルを使用|• 팔로우 작성자의 최신 게시물 읽기\\n• 기록과 중복 제외, 새 항목만 다운로드\\n• 저장됨/좋아요와 동일한 서명 채널 사용",
                "page.settings.features|• 保存目录：在首页底部设置，自动记忆\\n• Cookie 源：浏览器 / cookies.txt / 登录获取\\n• 工具（yt-dlp、ffmpeg）首次运行自动下载|• 儲存目錄：在首頁底部設定，自動記憶\\n• Cookie 來源：瀏覽器 / cookies.txt / 登入取得\\n• 工具（yt-dlp、ffmpeg）首次執行自動下載|• Save folder: set at the bottom of Home, remembered automatically\\n• Cookie source: browser / cookies.txt / login\\n• Tools (yt-dlp, ffmpeg) download automatically on first run|• 保存先：ホーム下部で設定し、自動で記憶\\n• Cookie 元：ブラウザ / cookies.txt / ログイン\\n• ツール（yt-dlp、ffmpeg）は初回起動時に自動ダウンロード|• 저장 위치: 홈 하단에서 설정하고 자동 저장\\n• 쿠키 원본: 브라우저 / cookies.txt / 로그인\\n• 도구(yt-dlp, ffmpeg)는 첫 실행 시 자동 다운로드",
            });

        private static Dictionary<string, Dictionary<string, string>> Build(string[] rows)
        {
            var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                var parts = row.Split('|');
                if (parts.Length < 6) continue;
                var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (var i = 1; i < parts.Length && i <= 5; i++)
                    dict[Codes[i - 1]] = parts[i];
                result[parts[0]] = dict;
            }
            return result;
        }
    }
}
