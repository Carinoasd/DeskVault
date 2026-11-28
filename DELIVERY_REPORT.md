# DeskVault 交付報告

> 早安！7 個 Phase 已全部完成，每個 Phase 都實際通過 `dotnet build`（0 錯誤）與 `dotnet test`（全數通過）後才提交。以下是起床後最需要知道的事。

## 1. 成品位置

| 項目 | 內容 |
|---|---|
| **免安裝執行檔** | `C:\AI\DeskVault\publish\win-x64\DeskVault.exe` |
| 型式 | 單一檔案、self-contained（內含 .NET 8 執行階段，目標電腦不需安裝 .NET） |
| 大小 | 70.8 MB |
| SHA-256 | `D45B562C58A5E4F2F00611D3C2C7295B4722241224A4EFD2C7CD437CB075A123` |
| 產生指令 | `dotnet publish -c Release -r win-x64 --self-contained true`（或執行 `publish.ps1`） |
| 原始碼 | `C:\AI\DeskVault`（`DeskVault.sln`，131 個 .cs / .xaml，約 1.8 萬行） |
| 使用者資料 | 執行後存在 `%LocalAppData%\DeskVault\`（資料庫、圖示快取、日誌） |

## 2. 測試結果

**151 / 151 全數通過**（Debug 與 Release 各跑一次），測試只在 `%TEMP%\DeskVault_TestSandbox` 內建立檔案並於結束時清除。

| 測試類別 | 數量 | 涵蓋重點 |
|---|---:|---|
| RuleEvaluatorTests | 24 | 冷卻期、白名單、釘選豁免、暫存檔忽略、萬用字元／正則／大小／天數、AND/OR、Downloads 安裝檔規則 |
| TemplateAndTextTests | 20 | 路徑範本變數、語言偵測（zh-CN→簡中、zh-TW/HK→繁中）、三語核心字串、快捷鍵解析、設定備份 |
| TidyExecutorTests | 17 | Dry Run 不動檔、同名編號永不覆蓋、跨目錄搬移＋整批／單檔 Undo、`(復原)` 改名、鎖定檔跳過、回收桶與還原、跨磁碟搬移流程、拖放複製、參照跟隨搬移 |
| CategorizerTests | 15 | 一鍵智慧分類關鍵字（含短字誤判防護） |
| CountdownTests | 13 | 橘紅預警門檻、每月 31 日、閏年、過期多期順延、進度 |
| SearchTests | 13 | 拼音首字母（繁簡）、比對排序、Frecency、三來源搜尋與去重、Debounce、FileWatcher 防抖 |
| LayoutTests | 11 | 8px 網格、邊緣磁吸、八向縮放、拔除螢幕救回、五種版面幾何 |
| CommandLineTests | 9 | 拖檔給 .bat/.cmd/.lnk 的參數安全（安全審查後新增） |
| StorageTests | 8 | SQLite 結構、設定、盒子／分頁／項目、便箋、規則、歷史、快照、暫存架 |
| SourceAuditTests | 7 | 三語資源鍵完整一致、動態鍵、無 TODO／NotImplementedException、無 Win11 專屬或禁用 API |
| CleanerTests | 6 | 重複檔三段比對（含「頭尾相同中段不同」反例）、大檔 Top-N |
| CoordinatorAndArrangementTests | 6 | 建議／全自動／手動／暫停模式、公用桌面排除、版面合併拆分、套用分類 |
| DropShelfTests | 2 | 參照佇列、ZIP 打包同名處理 |

除單元測試外，`tools/smoke.ps1` 會在沙盒中實際啟動**發布版 exe**，自動走過引導精靈、智慧分類、便箋、暫存架、7 個主控台頁面、Dry Run、極速搜尋，並把每個視窗渲染成 PNG（繁中淺色、簡中、英文深色皆已驗證，結束碼 0）。挑選後的畫面在 `docs/screenshots/`。

## 3. Git 紀錄（本地倉庫，未推送）

```
feat: complete Phase 1 - Core engine
feat: complete Phase 2 - Desktop shelf boxes and Win32 layer
feat: complete Phase 3 - Sticky notes and countdown reminders
feat: complete Phase 4 - Edge drop shelf
feat: complete Phase 5 - Fluent dashboard
feat: complete Phase 6 - Background daemon, quick search and tray
feat: complete Phase 7 - Onboarding, packaging and delivery
```

本機沒有設定 git 身分，所以倉庫內設定了 `DeskVault Builder <deskvault@localhost>`（只影響這個倉庫），可用 `git config user.name/user.email` 改成您的名字。

## 4. 起床後優先試玩（驗收清單）

- [ ] 雙擊 `DeskVault.exe` → 出現「歡迎使用 DeskVault」三步驟引導（歸檔位置 → 智慧分箱預覽 → 歸檔模式）。**只會記錄參照，不會搬動任何桌面檔案**；預設是「半自動建議模式」。
- [ ] 桌面左側出現分頁收納盒：點分頁切換、點資料夾在盒內鑽入、雙擊標題列捲簾折疊、拖曳標題移動（8px 磁吸）、拖邊角縮放。
- [ ] 把一個檔案拖到盒內的資料夾圖示上（Ctrl 為複製）→ 右下角通知附〔一鍵撤銷〕。
- [ ] 把一個文字檔拖到 Notepad++ / VS Code 之類的工具圖示上 → 直接以該工具開啟。
- [ ] 工具圖示右鍵 →「總是以系統管理員身分執行」→ 圖示出現小盾牌。
- [ ] `Alt+Q` 極速搜尋：輸入拼音首字母（例如 `wx` 找微信），`Enter` 開啟、`Ctrl+Enter` 定位、`Tab` 動作列。
- [ ] 拖著檔案碰觸螢幕最右側停一下 → 暫存架滑出；或按 `Alt+W`。試試「複製」後到 QQ / 微信 `Ctrl+V`，以及「打包 ZIP」後拖出。
- [ ] 系統列圖示左鍵開主控台；看看 Start11 風格的 7 個頁面、淺色／深色切換、繁中／簡中／English 即時切換。
- [ ] 主控台「自動歸檔」→〔預覽整理〕：逐筆勾選後才會搬，完成後到「操作歷史與復原」整批或單檔復原。
- [ ] 便箋盒切到「到期提醒」新增一張每月續費卡片，按「已續費 → 下期」看日期自動順延。
- [ ] `Alt+H` 一鍵隱藏／顯示所有盒子與便箋；系統列「切換原生桌面圖示」後，從系統列〔退出〕會自動恢復原生圖示。

## 5. 安全紅線遵守情況

- 自動化測試與煙霧測試**從未**讀寫您真實的 `%USERPROFILE%\Desktop`：所有路徑透過 `DESKVAULT_*` 環境變數導向 `%TEMP%` 下的沙盒，結束後已刪除（已確認真實的 `%LocalAppData%\DeskVault`、`文件\DeskVault_Archive`、HKCU Run 機碼均不存在）。
- 開發過程**從未**隱藏您目前的原生桌面圖示。
- 程式不劫持、不注入 Explorer／WorkerW；不使用 Mica、WebView2、WinRT Toast。
- 所有刪除走系統資源回收桶；收納盒參照拖出只允許複製／連結，絕不擅自搬移免安裝 `.exe`。
- 開發途中自動安全審查回報「拖檔給批次檔時的命令列特殊字元」問題，已修正並加測試（見 `PROGRESS.md` Phase 3）。
- 交付後的安全審查指出：歸檔資料夾若放在 `D:\DeskVault_Archive`，會繼承磁碟根目錄權限，其他本機使用者可能讀到您的截圖與文件。已修正：預設與推薦位置維持個人「文件」資料夾（只有系統碟快滿時才推薦其他磁碟）；其他磁碟改用 `X:\DeskVault_Archive_<使用者名稱>`（不再有共用的上層資料夾），並在建立時一次設定僅限您本人、SYSTEM 與 Administrators 存取、不繼承上層權限的 ACL。若該資料夾已存在但屬於其他帳號或是連結（reparse point），DeskVault 會拒絕使用；引導精靈會自動改回「文件」資料夾，主控台選擇資料夾、預覽整理、全自動歸檔與大檔雷達「移至歸檔」也都經過同一道檢查，失敗時停止並通知，絕不靜默放行。上層每一層資料夾也會檢查（不可為連結、擁有者須為本人／SYSTEM／Administrators／TrustedInstaller）；新建立的歸檔資料夾一律是私人權限；任何已存在、但其他帳號也能存取的資料夾（包括名稱由 DeskVault 產生的），都會先詢問您才使用，DeskVault 不會擅自改動既有資料夾的權限。這段已在使用者設定檔以外的實際資料夾驗證（新建為私人、放寬後回報且不改動、連結與上層連結皆被拒絕）。

## 6. 已知限制與建議

1. **Win10 IoT Enterprise LTSC 2021 尚未實機驗證**：本機是 Windows 11 Pro。程式只使用 Win10 就有的 API 與字型，但仍建議在 LTSC 機器上跑一次驗收清單。
2. **拖放、快捷鍵、托盤選單等滑鼠／鍵盤互動**是以程式邏輯＋沙盒渲染驗證，沒有做自動化點擊測試，請以上方清單手動確認。
3. 不劫持 Explorer 的代價：按 `Win+D`（顯示桌面）時，貼底盒子會和其他視窗一起被收到桌面後方，再按一次 `Win+D` 即恢復。
4. 從資源回收桶「復原」是透過 Shell 介面盡力而為；若找不到該項目，歷史頁會提示改從資源回收桶手動還原。
5. 螢幕邊緣 2px 感應條在一般滑鼠移入時會暫時讓開 1.5 秒，避免擋住最大化視窗的捲軸。
6. 開發機只有 .NET SDK 10，專案以 `net8.0` / `net8.0-windows` 為目標編譯；發布版已內含 .NET 8 執行階段。若要直接執行 Debug 版，需設定 `DOTNET_ROLL_FORWARD=LatestMajor`。
7. 切換介面語言後，已經建立的分頁／盒子名稱屬於您的資料，不會被自動翻譯；新建立的預設名稱會使用新語言。

## 7. 文件

- `README.md`：功能、安全設計、建置與命令列參數
- `PROGRESS.md`：每個 Phase 的新增檔案、測試數與自檢結果
- `SPEC.md`：原始規格書
- `docs/screenshots/`：由發布版 exe 渲染的畫面（主控台 7 頁、Dry Run、極速搜尋、暫存架、收納盒、便箋、通知、引導精靈 3 步、英文深色）
