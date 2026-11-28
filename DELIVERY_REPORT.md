# DeskVault 交付報告

> 7 個 Phase 已全部完成，每個 Phase 都實際通過 `dotnet build`（0 錯誤）與 `dotnet test`（全數通過）後才提交。1.0.1 依實機試用回饋修正了深色模式、收納盒拖曳排序、盒子高度與原生圖示開關；1.0.2 補回遺失的選單與折疊圖示、深色主按鈕改為白字，並讓設定頁的選取狀態永遠與實際設定一致；1.0.3 讓系統列〔退出〕在 WPF 關閉失敗時仍會清理並結束（見第 8～10 節）。

## 1. 成品位置

| 項目 | 內容 |
|---|---|
| **免安裝執行檔** | `C:\AI\DeskVault\publish\win-x64\DeskVault.exe`（版本 1.0.3，也附在 GitHub Release v1.0.3） |
| 型式 | 單一檔案、self-contained（內含 .NET 8 執行階段，目標電腦不需安裝 .NET） |
| 大小 | 70.9 MB（70,864,837 bytes） |
| SHA-256 | `DCEB216F1A9BF623FF95AD991746E127BB601E5CCDF1A1B8A94EC12A9EBEA937` |
| 產生指令 | `dotnet publish -c Release -r win-x64 --self-contained true`（或執行 `publish.ps1`） |
| 原始碼 | `C:\AI\DeskVault`（`DeskVault.sln`，148 個 .cs / .xaml，約 1.9 萬行）；GitHub：https://github.com/Carinoasd/DeskVault |
| 使用者資料 | 執行後存在 `%LocalAppData%\DeskVault\`（資料庫、圖示快取、日誌） |

## 2. 測試結果

**184 / 184 全數通過**（Debug 與 Release 各跑一次），測試只在 `%TEMP%\DeskVault_TestSandbox` 內建立檔案並於結束時清除。

| 測試類別 | 數量 | 涵蓋重點 |
|---|---:|---|
| ExitGuardTests | 5 | 1.0.3 新增：〔退出〕失敗或卡住時仍會清理並結束程式（WPF 關閉丟例外、關閉逾時、清理本身失敗、重複要求） |
| ShelfDragAndFitTests | 25 | 1.0.1 新增：拖曳排序與插入位置、拖到其他分頁／盒子（移動、Ctrl 複製、同路徑合併）、排序存入 SQLite 後重開仍一致、盒子高度上下限與欄位重新堆疊、舊版設定遷移 |
| RuleEvaluatorTests | 24 | 冷卻期、白名單、釘選豁免、暫存檔忽略、萬用字元／正則／大小／天數、AND/OR、Downloads 安裝檔規則 |
| TemplateAndTextTests | 20 | 路徑範本變數、語言偵測（zh-CN→簡中、zh-TW/HK→繁中）、三語核心字串、快捷鍵解析、設定備份 |
| TidyExecutorTests | 17 | Dry Run 不動檔、同名編號永不覆蓋、跨目錄搬移＋整批／單檔 Undo、`(復原)` 改名、鎖定檔跳過、回收桶與還原、跨磁碟搬移流程、拖放複製、參照跟隨搬移 |
| CategorizerTests | 15 | 一鍵智慧分類關鍵字（含短字誤判防護） |
| CountdownTests | 13 | 橘紅預警門檻、每月 31 日、閏年、過期多期順延、進度 |
| SearchTests | 13 | 拼音首字母（繁簡）、比對排序、Frecency、三來源搜尋與去重、Debounce、FileWatcher 防抖 |
| LayoutTests | 11 | 8px 網格、邊緣磁吸、八向縮放、拔除螢幕救回、五種版面幾何 |
| CommandLineTests | 9 | 拖檔給 .bat/.cmd/.lnk 的參數安全（安全審查後新增） |
| StorageTests | 8 | SQLite 結構、設定、盒子／分頁／項目、便箋、規則、歷史、快照、暫存架 |
| SourceAuditTests | 10 | 三語資源鍵完整一致、動態鍵、無 TODO／NotImplementedException、無 Win11 專屬或禁用 API、深色模式筆刷必須不透明且所有 Fluent 視窗即時換主題、主按鈕白字對比度 ≥ 4.5:1、圖示一律以 ASCII 跳脫字元撰寫且不可為空 |
| CleanerTests | 6 | 重複檔三段比對（含「頭尾相同中段不同」反例）、大檔 Top-N |
| CoordinatorAndArrangementTests | 6 | 建議／全自動／手動／暫停模式、公用桌面排除、版面合併拆分、套用分類 |
| DropShelfTests | 2 | 參照佇列、ZIP 打包同名處理 |

除單元測試外，`tools/smoke.ps1` 會在沙盒中實際啟動**發布版 exe**，自動走過引導精靈、智慧分類、收納盒插入線與排序、收納盒選單、便箋、暫存架、7 個主控台頁面、Dry Run、極速搜尋，最後在主控台與對話框開著時即時切到深色模式再截圖，並把每個視窗與選單渲染成 PNG（結束碼 0）。挑選後的畫面在 `docs/screenshots/`。

## 3. Git 紀錄（已推送到 https://github.com/Carinoasd/DeskVault ）

```
feat: complete Phase 1 - Core engine
feat: complete Phase 2 - Desktop shelf boxes and Win32 layer
feat: complete Phase 3 - Sticky notes and countdown reminders
feat: complete Phase 4 - Edge drop shelf
feat: complete Phase 5 - Fluent dashboard
feat: complete Phase 6 - Background daemon, quick search and tray
feat: complete Phase 7 - Onboarding, packaging and delivery
fix: …（交付後四輪安全審查修正）
fix: 1.0.1 - dark mode, shelf drag reordering, fitted box height, desktop icon switch
docs: record the repository's git identity
fix: 1.0.2 - restore icon glyphs, readable dark primary buttons, synced settings cards
fix: 1.0.3 - guarded exit
```

所有 commit 的作者都是您的 GitHub 帳號：倉庫內的 git 身分設為 `Carinoasd <46304809+Carinoasd@users.noreply.github.com>`（GitHub 提供的隱私信箱，不會公開您的電子郵件，只影響這個倉庫）。每個 commit 另附 Claude 共同作者標記，所以 GitHub 的貢獻者會同時列出您與 Claude。

## 4. 起床後優先試玩（驗收清單）

- [ ] 雙擊 `DeskVault.exe` → 出現「歡迎使用 DeskVault」三步驟引導（歸檔位置 → 智慧分箱預覽 → 歸檔模式）。**只會記錄參照，不會搬動任何桌面檔案**；預設是「半自動建議模式」。
- [ ] 桌面左側出現分頁收納盒，高度剛好容納最滿的分頁（不再拉滿螢幕）：點分頁切換、點資料夾在盒內鑽入、雙擊標題列捲簾折疊、拖曳標題移動（8px 磁吸）、拖邊角縮放；「…」選單〔貼合內容高度〕可隨時重新貼合。
- [ ] 在同一分頁內拖曳圖示 → 出現藍色插入線與「移到這裡」，放開後順序立即改變，重開 DeskVault 仍維持。
- [ ] 把圖示拖到另一個分頁標籤（停 0.4 秒會切過去，可再精準放到某個位置）或另一個收納盒；按住 Ctrl 為複製參照。
- [ ] 把一個檔案從檔案總管拖到盒內的資料夾圖示中央（Ctrl 為複製）→ 右下角通知附〔一鍵撤銷〕；拖到圖示之間則是在該位置加入參照。
- [ ] 把一個文字檔拖到 Notepad++ / VS Code 之類的工具圖示中央 → 直接以該工具開啟。
- [ ] 從盒內把檔案拖到檔案總管或聊天視窗 → 以一般檔案送出（參照與免安裝工具只會複製，不會被搬走）。
- [ ] 主控台開著時到「設定與備份」切換淺色／深色 → 導覽列、標題列、內容區、卡片與已開啟的對話框立即一起換色，不會出現白底白字。
- [ ] 主控台「桌面收納盒」頁最上方、盒子「…」選單、系統列選單都有「隱藏 Windows 原生桌面圖示（退出時自動恢復）」開關與提醒小字；開啟後從系統列〔退出〕，原生圖示會恢復。
- [ ] 工具圖示右鍵 →「總是以系統管理員身分執行」→ 圖示出現小盾牌。
- [ ] `Alt+Q` 極速搜尋：輸入拼音首字母（例如 `wx` 找微信），`Enter` 開啟、`Ctrl+Enter` 定位、`Tab` 動作列。
- [ ] 拖著檔案碰觸螢幕最右側停一下 → 暫存架滑出；或按 `Alt+W`。試試「複製」後到 QQ / 微信 `Ctrl+V`，以及「打包 ZIP」後拖出。
- [ ] 系統列圖示左鍵開主控台；看看 Start11 風格的 7 個頁面、淺色／深色切換、繁中／簡中／English 即時切換。
- [ ] 主控台「自動歸檔」→〔預覽整理〕：逐筆勾選後才會搬，完成後到「操作歷史與復原」整批或單檔復原。
- [ ] 便箋盒切到「到期提醒」新增一張每月續費卡片，按「已續費 → 下期」看日期自動順延。
- [ ] `Alt+H` 一鍵隱藏／顯示所有盒子與便箋。

## 5. 安全紅線遵守情況

- 自動化測試與煙霧測試**從未**讀寫您真實的 `%USERPROFILE%\Desktop`：所有路徑透過 `DESKVAULT_*` 環境變數導向 `%TEMP%` 下的沙盒，結束後已刪除（已確認真實的 `%LocalAppData%\DeskVault`、`文件\DeskVault_Archive`、HKCU Run 機碼均不存在）。
- 開發過程**從未**隱藏您目前的原生桌面圖示。
- 程式不劫持、不注入 Explorer／WorkerW；不使用 Mica、WebView2、WinRT Toast。
- 所有刪除走系統資源回收桶；收納盒參照拖出只允許複製／連結，絕不擅自搬移免安裝 `.exe`。
- 開發途中自動安全審查回報「拖檔給批次檔時的命令列特殊字元」問題，已修正並加測試（見 `PROGRESS.md` Phase 3）。
- 交付後的安全審查指出：歸檔資料夾若放在 `D:\DeskVault_Archive`，會繼承磁碟根目錄權限，其他本機使用者可能讀到您的截圖與文件。已修正：預設與推薦位置維持個人「文件」資料夾（只有系統碟快滿時才推薦其他磁碟）；其他磁碟改用 `X:\DeskVault_Archive_<使用者名稱>`（不再有共用的上層資料夾），並在建立時一次設定僅限您本人、SYSTEM 與 Administrators 存取、不繼承上層權限的 ACL。若該資料夾已存在但屬於其他帳號或是連結（reparse point），DeskVault 會拒絕使用；引導精靈會自動改回「文件」資料夾，主控台選擇資料夾、預覽整理、全自動歸檔與大檔雷達「移至歸檔」也都經過同一道檢查，失敗時停止並通知，絕不靜默放行。上層每一層資料夾也會檢查（不可為連結、擁有者須為本人／SYSTEM／Administrators／TrustedInstaller）；新建立的歸檔資料夾一律是私人權限；任何已存在、但其他帳號也能存取的資料夾（包括名稱由 DeskVault 產生的），都會先詢問您才使用，DeskVault 不會擅自改動既有資料夾的權限。這段已在使用者設定檔以外的實際資料夾驗證（新建為私人、放寬後回報且不改動、連結與上層連結皆被拒絕）。

## 6. 已知限制與建議

1. **Win10 IoT Enterprise LTSC 2021 尚未實機驗證**：本機是 Windows 11 Pro。程式只使用 Win10 就有的 API 與字型，但仍建議在 LTSC 機器上跑一次驗收清單。
2. **拖放、快捷鍵、托盤選單等滑鼠／鍵盤互動**是以程式邏輯＋沙盒渲染驗證（插入位置、排序寫入、插入線與排序結果的畫面都有測到），沒有用真實滑鼠做自動化拖放，以免在您的桌面上誤搬檔案；請以上方清單手動確認。
3. 不劫持 Explorer 的代價：按 `Win+D`（顯示桌面）時，貼底盒子會和其他視窗一起被收到桌面後方，再按一次 `Win+D` 即恢復。
4. 從資源回收桶「復原」是透過 Shell 介面盡力而為；若找不到該項目，歷史頁會提示改從資源回收桶手動還原。
5. 螢幕邊緣 2px 感應條在一般滑鼠移入時會暫時讓開 1.5 秒，避免擋住最大化視窗的捲軸。
6. 開發機只有 .NET SDK 10，專案以 `net8.0` / `net8.0-windows` 為目標編譯；發布版已內含 .NET 8 執行階段。若要直接執行 Debug 版，需設定 `DOTNET_ROLL_FORWARD=LatestMajor`。
7. 切換介面語言後，已經建立的分頁／盒子名稱屬於您的資料，不會被自動翻譯；新建立的預設名稱會使用新語言。

## 7. 文件

- `README.md`：功能、安全設計、建置與命令列參數
- `PROGRESS.md`：每個 Phase 的新增檔案、測試數與自檢結果
- `SPEC.md`：原始規格書
- `docs/screenshots/`：由發布版 exe 渲染的畫面（主控台 7 頁、Dry Run、極速搜尋、暫存架、收納盒、便箋、通知、引導精靈 3 步、拖曳插入線、收納盒選單、即時切換深色後的設定頁／收納盒頁／對話框、英文深色）

## 8. 1.0.1 更新（實機試用回饋）

1. **深色模式**：即時從淺色切到深色時，主控台左側導覽列與標題列會變成白底白字、右側變灰。原因是 WPF-UI 在沒有背景材質時，會把視窗初始化當下的淺色背景寫死。現在 WPF-UI 的背景、卡片、外框、控制項與文字筆刷在兩種主題都改成不透明的高對比色；主控台、引導精靈與所有對話框載入時與每次切換主題都會重新套用背景與 DWM 深色標題列，不需要重開視窗。已在沙盒先開淺色主控台與對話框，再即時切深色並截下設定頁、收納盒頁與對話框確認（`docs/screenshots/19`～`21`）。
2. **收納盒拖曳**：同一分頁內可以拖曳排序（藍色插入線，順序寫入 SQLite）；也能拖到其他分頁標籤或其他收納盒，Ctrl 為複製；外部檔案拖到資料夾圖示中央為搬入，拖到工具圖示中央為帶參數開啟，拖到圖示之間為加入參照；拖出到檔案總管或聊天軟體維持標準檔案。拖曳時有半透明圖示跟著游標，清單靠邊會自動捲動，停在分頁上會切過去，停在折疊的盒子上會展開。
3. **盒子高度**：新盒子、智慧分類與切換版面後，高度依最滿分頁的實際行數計算（最低 140px、最高螢幕可用高度 65%），同一欄的盒子會緊密排好；1.0.0 留下的高盒子第一次開新版時會自動貼合一次，選單也能隨時〔貼合內容高度〕。
4. **原生圖示開關**：「隱藏 Windows 原生桌面圖示（退出時自動恢復）」放在引導精靈最後一步、主控台「桌面收納盒」頁最上方、收納盒「…」選單最上方與系統列選單，都附一行小字「收納盒僅為參照，請勿手動刪除原桌面檔案」。開關會記住，下次啟動與 Explorer 重啟後自動重新套用，正常退出時恢復。

## 9. 1.0.2 更新（截圖與原始碼審查）

1. **圖示補回**：1.0.1 改寫 `ShelfBoxWindow.xaml.cs` 時，37 個 Segoe MDL2 圖示字元被寫成空字串，收納盒右上角的折疊箭頭與右鍵選單整排圖示都不見了。已依 1.0.0 的原始碼逐一補回，整個 App 專案的圖示也一律改成 ASCII 跳脫字元（C# 的反斜線 u 寫法、XAML 的 `&#x…;`）。`SourceAuditTests` 新增檢查：App 專案不得出現未跳脫的私用區字元，選單項目、圖示按鈕與 `MenuBuilder.Glyph` 不得收到空字串；這條規則套在 1.0.1 的檔案上會抓到 36 行。
2. **深色主按鈕**：WPF-UI 在深色主題把主按鈕配成黑字。`ThemeService` 明確覆寫 `AccentButton*`、`AccentFillColor*` 與 `TextOnAccentFillColor*` 筆刷：深色為 `#1B75D0` 亮藍底配純白字（4.7:1），淺色為 `#005FB8` 配白字（6.3:1），滑過與按下的顏色也都至少 4.5:1，由測試自動計算對比度。
3. **設定頁選取狀態**：設定頁會監聽 `SettingsChanged` 與 `ThemeService.ThemeChanged`，從其他地方（收納盒選單、系統列、匯入備份）改主題、質感或語言後，藍框選中的卡片會立即同步；收納盒頁的質感卡片也一樣。重新擷取的 `docs/screenshots/19-dark-live-settings.png` 顯示即時切換後「深色」卡片被選中。

## 10. 1.0.3 更新（退出保底）

- **事件**：1.0.0 在系統列按〔退出〕三次都沒有結束。原因是發布 1.0.1 時，正在執行的 exe 被改名、原路徑換成新檔，單一檔案程式之後要載入的元件（WPF 關閉時的 `System.Diagnostics.Tracing`）就讀不到，關閉流程在一開始就丟出例外。
- **保底**：新增 `Core/Infrastructure/ExitGuard.cs`。〔退出〕先走 WPF 正常關閉；若丟出例外（包含關閉後段由 Dispatcher 回報的例外），DeskVault 直接執行完整清理（關閉盒子與便箋、恢復原生圖示、寫入日誌、釋放單一實例鎖）並結束程式；若 10 秒內沒有關完，看門狗在背景恢復原生圖示並結束程式。
- **驗證**：`ExitGuardTests` 5 項；另在沙盒實際重現：讓 1.0.3 執行中把它的 exe 改名、原路徑放上另一個版本，走查結束時 WPF 關閉丟出與當時相同的例外，日誌出現「Shutdown failed; exiting directly」與「DeskVault stopped」，程式自行結束（結束碼 0）。
- **之後更新版本**：請先從系統列〔退出〕DeskVault，再覆蓋 exe；不要在執行中改名或覆蓋。
