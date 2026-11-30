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
            Set(saved);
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
