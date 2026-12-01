# DeskVault 開發進度

> 依最終定版規格書 V1 開發（內部文件，1.2.1 起不再收錄於 repo）。每個 Phase 完成後皆實際執行 `dotnet build` 與 `dotnet test`，0 錯誤且全數通過才進入下一階段並 `git commit`。

## 環境

| 項目 | 狀態 |
|---|---|
| .NET SDK | 10.0.400（以 `net8.0` / `net8.0-windows` 為目標框架編譯） |
| 已安裝執行階段 | Microsoft.NETCore.App 8.0.21、10.0.11；WindowsDesktop.App 10.0.11 |
| 主要套件 | WPF-UI 4.3.0、CommunityToolkit.Mvvm 8.4.0、Microsoft.Data.Sqlite 8.0.11、TinyPinyin 1.1.0（純託管，支援繁簡中文） |
| 測試沙盒 | `%TEMP%\DeskVault_TestSandbox`（模組初始化時將所有 `DESKVAULT_*` 路徑導向沙盒，測試結束自動清除） |

---

## Phase 1：Core 核心引擎、SQLite、清理掃描器與單元測試 ✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **134 / 134 通過**。

### 新增檔案

- `DeskVault.sln`、`Directory.Build.props`、`global.json`、`.gitignore`
- `src/DeskVault.Core/Models/`：`Enums`、`PixelRect`、`ShelfBox`（含 `ShelfTab` / `ShelfItem`）、`Notes`（`StickyNote` / `ChecklistItem` / `CountdownItem`）、`TidyRule`、`History`、`Layout`、`AppSettings`
- `src/DeskVault.Core/Rules/`：`FileCandidate`、`FileGuards`（白名單、釘選豁免、暫存副檔名、冷卻期）、`RuleEvaluator`（AND/OR、萬用字元、正則、大小、天數、範圍資料夾、Stop Processing）、`DefaultRulePresets`（工程師預設規則包 5 條）、`FilenameTemplateResolver`、`AutoCategorizer`（一鍵智慧分類）
- `src/DeskVault.Core/Engine/`：`Abstractions`（`IRecycleBin` / `IFileLockChecker` / `IShelfLinker` / `IHistoryStore`）、`PathConflictResolver`（`(2)` 編號、`(復原)` 改名）、`SafeFileMover`（跨磁碟：暫存檔→校驗大小→原子改名→移除來源）、`TidyExecutor`（Dry Run / Execute / Batch Undo / 單檔 Undo / 拖放搬移複製 / 回收桶批次）、`TidyCoordinator`（建議／全自動／手動三模式）、`Debouncer`、`FileWatcherService` + `CooldownScheduler`
- `src/DeskVault.Core/Cleaners/`：`DuplicateScanner`（大小分組 → 前後 4KB 局部 SHA256 → 完整串流 SHA256）、`LargeFileScanner`（Top-N 最小堆）
- `src/DeskVault.Core/Search/`：`PinyinHelper`（全拼＋首字母）、`FrecencyRanker`、`UnifiedSearchService`（收納盒／桌面／歷史歸檔三來源）
- `src/DeskVault.Core/Notes/CountdownCalculator.cs`（剩餘天數、橘紅預警、進度、週期順延含 31 日／閏年處理）
- `src/DeskVault.Core/DropShelf/DropShelfQueue.cs`（參照佇列＋`ZipPackager`）
- `src/DeskVault.Core/Layout/`：`LayoutMath`（8px 網格＋邊緣磁吸、多螢幕邊界修正、螢幕組合簽章、五種版面幾何）、`ShelfArrangementService`（套用樣式合併／拆分盒子、套用智慧分類）
- `src/DeskVault.Core/Storage/`：`SchemaMigrations`（`PRAGMA user_version`）、`SqliteRepository`（設定、盒子／分頁／項目、便箋、待辦、到期提醒、規則、歷史批次與明細、布局快照、搜尋常用度、暫存架）
- `src/DeskVault.Core/Infrastructure/`：`CoreText`（核心層繁中／簡中／英文字串與系統語言偵測）、`DataPaths`（含沙盒環境變數覆寫）、`AppLogger`（滾動日誌）、`HotkeyGesture`、`SettingsPorter`（設定匯出匯入）
- `tests/DeskVault.Core.Tests/`：`RuleEvaluatorTests`、`TemplateAndTextTests`、`TidyExecutorTests`、`CleanerTests`、`SearchTests`、`NotesAndShelfTests`、`StorageTests`

### 測試覆蓋重點

冷卻期（建立＋修改時間皆需超過）、白名單（`.lnk/.url/.exe/.rdp/.ini/hosts/desktop.ini`）、釘選豁免、暫存檔忽略、同名自動編號永不覆蓋、跨目錄搬移＋整批／單檔 Undo、原路徑被占用時 `(復原)` 改名、鎖定檔跳過不中斷、回收桶與還原、跨磁碟搬移流程、重複檔三段比對（含「頭尾相同中段不同」反例）、大檔 Top-N、拼音首字母（繁體與簡體）、Frecency、三來源搜尋與去重、Debounce 與 FileSystemWatcher 防抖、週期順延、ZIP 打包同名處理、網格磁吸與多螢幕 Clamp、三模式協調器、公用桌面永不自動修改。

### 已知事項

- 本機只有 WindowsDesktop 10 執行階段；開發時以 `DOTNET_ROLL_FORWARD=LatestMajor` 執行框架相依版本，最終交付為 self-contained（內含 .NET 8 執行階段）。

---

## Phase 2：分頁桌面收納盒與多螢幕 Win32 層 ✅

**自檢閘門**：`dotnet build DeskVault.sln` 0 警告 0 錯誤；`dotnet test` **141 / 141 通過**（新增資源鍵完整性稽核、禁用 API 稽核、`SnapEdges` 測試）。沙盒煙霧測試（`tools/smoke.ps1 -Fresh -ExtraArgs --demo`）實際啟動程式、套用智慧分類並截圖，結束碼 0。

### 新增檔案

- `src/DeskVault.Win32/`：`NativeMethods`、`DesktopLayerHelper`（`WS_EX_TOOLWINDOW`、`WM_WINDOWPOSCHANGING` 強制 `HWND_BOTTOM`、PerMonitorV2 螢幕列舉與 DPI）、`NativeIconToggle`（僅 `ShowWindow` 切換 `SysListView32`，不注入、不改父視窗）、`ShellIconExtractor`（`IShellItemImageFactory` 高畫質圖示＋`SHGetFileInfo` 後備，輸出預乘 BGRA）、`RecycleBinHelper`（`SHFileOperation FO_DELETE + FOF_ALLOWUNDO`，並可從回收桶還原）、`GlobalHotkeyManager`（`RegisterHotKey`）、`FileLockChecker`（`CreateFile` 獨佔探測）、`ProcessLauncher`（一般／`runas`／自訂開啟程式／拖檔帶參數／檔案總管定位）、`StartupManager`（HKCU Run）、`TrayIcon`（`Shell_NotifyIcon`，Explorer 重啟自動補回）
- `src/DeskVault.App/`：`app.manifest`（PerMonitorV2、Win10/11、長路徑）、`Assets/DeskVault.ico`（由 `tools/make-icon.ps1` 產生）、`App.xaml(.cs)`（單一執行個體、例外攔截、語言偵測、`--capture` 診斷截圖）
- `Services/`：`AppHost`、`Loc`（ResourceDictionary 三語即時切換）、`ThemeService`（WPF-UI 淺／深色＋`#005FB8` 強調色＋霧白／暗黑／高透盒體質感）、`IconService`（STA 背景執行緒＋記憶體／磁碟 PNG 快取）、`ShelfWindowManager`、`ShelfCommands`、`ShellActions`、`MessageWindow`、`DesktopServices`（原生圖示安全開關＋退出自動恢復、全域快捷鍵、多螢幕變更偵測＋布局快照＋越界修正）、`ToastService`、`UndoToasts`、`DiagnosticsCapture`、`DemoSteps`（僅沙盒）
- `Controls/`：`DesktopGlassWindow`（貼底、實體像素定位、拖曳＋八向縮放＋8px 網格＋鄰近磁吸、捲簾折疊＋150ms 懸停展開、鎖定）、`MenuBuilder`、`Converters`
- `Views/`：`ShelfBoxWindow`（多分頁、拖到分頁標籤停 300ms 自動切換、資料夾鑽入＋麵包屑＋返回、雙向原生拖放：拖進資料夾搬移／Ctrl 複製並寫入歷史、拖給 .exe/.lnk 當參數開啟、拖出為標準 FileDrop（參照項目僅允許複製／連結，保護免安裝工具原檔）、盒子間拖拉、斷鏈 40% 灰階＋斷鏈標記、管理員小盾牌、完整右鍵選單）、`FloatingToastWindow`、`InputDialog`、`CategorizeView` + `CategorizePreviewDialog`（一鍵智慧分類預覽微調後套用）
- `Strings/Strings.zh-TW.xaml`、`Strings.zh-CN.xaml`、`Strings.en.xaml`
- `tools/smoke.ps1`（沙盒啟動＋截圖）、`tests/.../SourceAuditTests.cs`

---

## Phase 3：透明便箋與到期倒數提醒盒 ✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **150 / 150 通過**（含便箋、待辦、週期順延、31 日／閏年、過期多期順延、資料庫持久化，以及新增的命令列安全測試）。沙盒煙霧測試截圖確認橘（≤7 天）／紅（≤3 天）預警正確。

### 新增檔案

- `Views/StickyNoteWindow.xaml(.cs)`：與收納盒一致的玻璃質感、貼底、拖曳縮放磁吸、捲簾折疊、隨 `Alt+H` 隱藏；三段切換「備忘／待辦／到期提醒」
- `ViewModels/NoteViewModels.cs`：純文字備忘 600ms 防抖自動存檔（髒標記，避免覆蓋）、CheckBox 待辦（勾選後淡化刪除線、一鍵整理已完成）、到期卡片（剩餘天數、進度條、橘紅預警、已完成／已續費自動順延下一期、恢復提醒）
- `Views/CountdownEditDialog.xaml(.cs)`：標題、金額／備註、目標日期、重複週期（單次／每月固定日／每年）
- `Services/NoteWindowManager.cs`（含 `NoteCommands`、跨日自動刷新、開機到期提醒浮動通知）
- `Glass.xaml` 新增 `GlassSegment`、`GlassCheckBox`、`CountToVis`

### 安全修正（自動安全審查回報）

- `ProcessLauncher` 把檔案路徑當參數傳給 `.bat/.cmd/.lnk` 時可能被 cmd.exe 解讀特殊字元。已改由 `Core/Infrastructure/CommandLine.cs` 產生參數：批次檔類目標一律加雙引號，並拒絕含 `% ! ^ "` 的路徑；一般 `.exe` 採 `CommandLineToArgvW` 規則引號。新增 `CommandLineTests` 驗證。

---

## Phase 4：螢幕邊緣檔案暫存架 ✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **150 / 150 通過**（含 `DropShelfQueue` 參照佇列去重／移除／清理、`ZipPackager` 同名編號與資料夾打包）。沙盒煙霧測試截圖確認暫存架顯示縮圖、總數、總大小。

### 新增檔案

- `Views/EdgeTriggerWindow.cs`：最外側左／右螢幕邊緣 2px 透明 `Topmost` 感應條（`AllowDrop`），系統拖放停留 250ms 才滑出暫存架，完全不使用全域滑鼠 Hook；一般滑鼠移入會暫時讓開，避免擋住最大化視窗的捲軸。
- `Views/DropShelfWindow.xaml(.cs)`：多批檔案累積（僅存參照）、縮圖／檔名／大小、單檔拖出、「按住拖出全部檔案」、一鍵複製到剪貼簿（`FileDropList`）、一鍵打包 ZIP 後拖出、釘選不自動隱藏、移出單項、清空。拖出只允許複製／連結，絕不搬動原檔。
- `ViewModels/DropShelfViewModel.cs`、`Services/DropShelfService.cs`（`Alt+W` 在游標附近彈出／隱藏、暫存佇列寫入 SQLite、螢幕變更自動重建感應條、清理一天前的暫存 ZIP）。

---

## Phase 5：Fluent 主控台、規則編輯器、Dry Run、歷史 Undo、重複檔與大檔雷達 ✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **151 / 151 通過**（新增「動態組合資源鍵」稽核：規則欄位／動作、歷史操作／狀態／來源、掃描階段在三語字典皆存在）。沙盒煙霧測試逐頁截圖確認 7 個頁面、Dry Run 與智慧分類對話框皆正常載入（繁中淺色、英文深色各一輪）。

### 新增檔案

- `Views/DashboardWindow.xaml(.cs)`：`FluentWindow`（無 Mica，`WindowBackdropType=None`）＋ WPF-UI `NavigationView`（左側 220px、選中項淡色底塊＋藍色指示條、返回鍵），頁面快取保留狀態；`DashboardLauncher` 單一視窗喚出。
- `Controls/SelectorCard.cs`（Start11 視覺選擇卡：8px 圓角白卡、`#E8EFF7` 柔藍預覽區、粗體標題＋兩行淡灰說明、選中 2px `#005FB8` 邊框＋右下 ✓）、`PageHeader`（28px SemiBold 標題、左側引導副標、右側「開啟 [●]」主開關）
- `Themes/Wireframes.xaml`：17 張純 XAML 向量示意圖（5 種收納盒版面、3 種歸檔模式、3 種盒體質感、3 種主題、3 種暫存架邊緣），高 DPI 永不模糊、隨淺深色切換配色
- `Themes/Dashboard.xaml`：卡片、列、標籤、連結與圖示按鈕樣式
- 七個頁面 `Views/Pages/*` 與 `ViewModels/Dashboard/*`：
  1. **桌面收納盒**：主開關、5 種版面預覽卡（一鍵套用：合併／拆分盒子並重新排版）、外觀展開卡（質感卡、不透明度、圖示大小、磁吸、全域鎖定）、收納盒清單管理、多螢幕版面快照（儲存／套用／刪除／自動套用／救回越界視窗）、原生桌面圖示開關、Alt+H 顯示切換
  2. **自動歸檔**：主開關、建議／全自動／手動三模式卡、立即預覽大掃除（可忽略冷卻期）、歸檔根目錄、暫停 1 小時／今天／恢復、監控資料夾（拒絕公用桌面）、掃描間隔、規則清單（啟用開關、拖曳排序＋上下移、編輯、刪除、還原預設規則包）
  3. **便箋與暫存架**：主開關、便箋盒管理、跨便箋即將到期清單（橘紅預警、已完成／已續費）、開機提醒開關、暫存架開關與邊緣選擇卡、快捷鍵與開啟按鈕
  4. **重複檔清理**：範圍（桌面／Downloads／歸檔／自訂）、保留最新或路徑最短、三段雜湊非同步掃描＋進度＋取消、分組勾選、可釋放空間、每組至少保留一份、送回收桶（寫入歷史可復原）
  5. **大檔雷達**：Top 50、最小大小、副檔名篩選、視覺佔用條、開啟所在位置／移至歸檔／回收桶
  6. **操作歷史與復原**：依批次展開明細、整批／單檔 Undo、定位檔案、清除歷史
  7. **設定與備份**：淺色／深色／跟隨系統主題卡、盒體質感卡、介面語言（繁中／簡中／English 即時切換）、歸檔根目錄、開機自啟、退出恢復原生圖示、全域快捷鍵（按鍵錄製＋衝突偵測）、白名單與釘選豁免管理、設定匯出／匯入、關於與資料／日誌資料夾
- `Views/DryRunPreviewDialog`（逐筆 `[✓] 檔名 | 原路徑 → 目標路徑 | 命中規則`，確認後才動檔，完成通知附一鍵撤銷與查看歷史）、`Views/RuleEditorDialog` + `ViewModels/RuleEditorViewModel`（AND／OR 條件積木、動作、冷卻期、Stop Processing、範圍資料夾、白名單覆寫、正則驗證）

---

## Phase 6：背景守護、拼音極速搜尋、系統托盤與自訂浮動通知 ✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **151 / 151 通過**（`UnifiedSearchService` 三來源搜尋／去重／Frecency、`Debouncer` 與 `FileWatcherService` 防抖、三模式協調器；稽核新增搜尋來源字串）。沙盒煙霧測試截圖確認：輸入 `wx` 命中「微信」；半自動建議模式在背景掃描後彈出「桌面累積了 3 個閒置檔案…〔預覽整理〕〔今天暫停〕」通知。

### 新增檔案

- `Services/BackgroundTidyService.cs`：`FileSystemWatcher`（只監看頂層、Debounce 2 秒）＋ `CooldownScheduler`（預設每 10 分鐘，可調）＋ 啟動 30 秒後首次掃描；建議模式只在出現新的閒置檔時提示並可直接開 Dry Run；全自動模式靜默歸檔後彈出附〔一鍵撤銷〕〔查看歷史〕的通知；暫停與手動模式不動作；設定變更即時重新監看。
- `Services/SearchService.cs`、`ViewModels/QuickSearchViewModel.cs`、`Views/QuickSearchWindow.xaml(.cs)`：`Alt+Q` 於游標所在螢幕上方彈出；120ms 防抖；同時搜尋收納盒工具（含別名）、桌面檔案、SQLite 歷史中已歸檔且仍存在的檔案；拼音首字母＋全拼＋子字串＋模糊比對＋Frecency 排序；`Enter` 開啟、`Shift+Enter` 管理員、`Ctrl+Enter` 定位、`Ctrl+C` 複製路徑、`Tab` 內聯動作列（←/→ 選擇）、`Esc` 關閉、失焦自動隱藏。
- `Services/TrayService.cs`：`Shell_NotifyIcon` 托盤（Explorer 重啟自動補回），左鍵開主控台，右鍵 Fluent 選單：開啟主控台、極速搜尋、暫存架、立即預覽大掃除、顯示／隱藏全部盒子與便箋、切換原生桌面圖示、暫停自動歸檔（1 小時／今天／恢復）、退出（安全恢復原生圖示）。
- `FloatingToastWindow`（Phase 2 起已使用）：不搶焦點、右下角滑入、5 秒自動淡出、滑鼠移入暫停倒數、可內嵌動作按鈕；用於〔預覽整理〕〔查看〕〔一鍵撤銷〕與開機到期提醒。

---

## Phase 7：首次啟動引導精靈、Win10 LTSC 審計、獨立打包與總驗收 ✅

**自檢閘門**：`dotnet build DeskVault.sln -c Release` 0 警告 0 錯誤；`dotnet test -c Release` **151 / 151 通過**；`dotnet publish -c Release -r win-x64 --self-contained true` 成功產出 `publish\win-x64\DeskVault.exe`（單一檔案 70.8 MB，內含 .NET 8 執行階段）。發布版 exe 已在沙盒以繁中、簡中、英文深色實際啟動並截圖，結束碼 0。

### 新增檔案

- `Views/OnboardingWizard.xaml(.cs)` + `ViewModels/OnboardingViewModel.cs`：Step 1 選擇歸檔根目錄（列出固定磁碟與可用空間，推薦空間充足的非系統磁碟）→ Step 2 掃描桌面產生智慧分箱預覽（可調整）＋建議建立「待辦與續費」便箋盒 → Step 3 選擇歸檔模式，「開始使用」立即生效；略過或關閉會採用安全預設且不再打擾；設定頁可重新執行。引導完成前背景歸檔不會運作。
- `publish.ps1`（建置 → 測試 → 發布）、`.github/workflows/build.yml`（`windows-latest`：restore / build / test / publish / 上傳產物與測試結果）、`README.md`、`DELIVERY_REPORT.md`（1.2.1 起移除）、`docs/screenshots/*`（由發布版 exe 在沙盒渲染）

### 審計結果

- 全域未捕獲例外：UI 執行緒（顯示通知不崩潰）、AppDomain、未觀察 Task 皆寫入滾動日誌 `%LocalAppData%\DeskVault\logs\`（每日一檔、5 MB 分割、保留 14 份）。
- `SourceAuditTests` 自動檢查：無 `TODO` / `FIXME` / `NotImplementedException`；無 WebView2、WinRT Toast、`Microsoft.UI.Xaml`、Mica／Acrylic／Tabbed backdrop、`SetParent`；三語字典鍵完全一致且無空字串、佔位符一致、中文字典無未翻譯英文。
- Win10 LTSC 相容：只使用 Win32 經典 API（`RegisterHotKey`、`Shell_NotifyIcon`、`SHFileOperation`、`IShellItemImageFactory`、`GetDpiForMonitor`）；圖示字型用 Win10 內建的 `Segoe MDL2 Assets`；`FluentWindow` 一律 `WindowBackdropType=None`；介面字型含 `Segoe UI`／微軟正黑體／微軟雅黑後備。
- 測試與煙霧測試全程只使用 `%TEMP%\DeskVault_TestSandbox` 與 `%TEMP%\DeskVault_Smoke`，結束後已清除；確認真實 `%LocalAppData%\DeskVault`、`文件\DeskVault_Archive`、HKCU Run 機碼都不存在，原生桌面圖示從未被切換。

### 交付後安全修正

- 自動安全審查指出非系統磁碟根目錄的歸檔資料夾會繼承寬鬆權限。新增 `src/DeskVault.Win32/PrivateFolder.cs`：使用者設定檔以外的新歸檔根目錄以私人 ACL 建立（目前使用者、SYSTEM、Administrators 完全控制，停用繼承）；引導精靈預設推薦個人「文件」資料夾，其他磁碟路徑改為 `X:\DeskVault_Archive\<使用者名稱>`。Release build 0 警告 0 錯誤，151 / 151 測試通過，已重新發布 exe。
- 第二輪審查（預先建立資料夾搶占、失敗時放行）：`PrivateFolder.Ensure` 不再建立共用上層資料夾，改為 `X:\DeskVault_Archive_<使用者名稱>`，以私人 ACL 一次建立；既有資料夾若為 reparse point 或擁有者不是本人／SYSTEM／Administrators 即拒絕。新增 `AppHost.TryEnsureArchiveRoot` 作為唯一入口，引導精靈失敗時改回「文件」預設位置；設定／歸檔頁選擇資料夾、開啟歸檔資料夾、Dry Run 確認整理、全自動歸檔與大檔雷達移至歸檔皆先通過檢查，失敗即停止並通知。Release build 0 警告 0 錯誤，151 / 151 通過，發布版沙盒啟動正常。
- 第三輪審查（DACL 未檢查、上層資料夾未完整驗證）：`PrivateFolder.Ensure(path, managed)` 逐層檢查上層資料夾到磁碟根（不可為 reparse point，非根目錄的擁有者須為本人／SYSTEM／Administrators／TrustedInstaller），並讀取 DACL：DeskVault 產生的路徑若權限被放寬就重設為私人；使用者自選且他人可存取的資料夾回傳 `SharedAccess`，由主控台／引導精靈先詢問使用者才採用。另以拋棄式主控台程式在使用者設定檔外的實際資料夾驗證（建立後僅 3 筆 ACE 且受保護、放寬後回報／收回、連結本身與上層連結皆拒絕），測試資料夾已刪除。Release build 0 警告 0 錯誤，151 / 151 通過。
- 第四輪審查（收回權限時未處理資料夾內既有內容）：移除「自動把放寬的資料夾改回私人」行為與 `managed` 參數。既有且非私人的歸檔資料夾一律回報 `SharedAccess`，引導精靈與主控台都會先詢問使用者，絕不擅自改動既有權限。已於設定檔外實際資料夾驗證（新建 → Private、放寬 → SharedAccess 且權限未被改動），Release build 0 警告 0 錯誤，151 / 151 通過，發布版沙盒啟動正常。

---

## 1.0.1：實機試用回饋修正 ✅

**自檢閘門**：`dotnet build DeskVault.sln -c Release` 0 警告 0 錯誤；`dotnet test -c Release` **177 / 177 通過**（新增 26 項）；`publish.ps1` 重新產出 `publish\win-x64\DeskVault.exe`。沙盒走查（`tools/smoke.ps1 -Sandbox C:\DVSandbox -Fresh -ExtraArgs --demo`）實際啟動程式並截圖，結束碼 0。

### 1. 主控台與對話框的深色模式

- 根因：`WindowBackdropType=None` 時，WPF-UI 在視窗初始化把當下主題的背景寫死成視窗的本地值；即時切到深色後背景仍是淺色，導覽列與標題列變成白底白字，右側半透明圖層疊在白底上變灰。
- `ThemeService.ApplyTheme` 另外覆寫 WPF-UI 的 `ApplicationBackgroundBrush`、`SolidBackgroundFillColorBaseBrush`、`NavigationViewContentBackground`、`LayerFillColorDefaultBrush`、`CardBackgroundFillColorDefaultBrush`、`CardBackgroundFillColorSecondaryBrush`、`CardStrokeColorDefaultBrush`、`ControlFillColorDefaultBrush`、`TextFillColorPrimaryBrush`、`TextFillColorSecondaryBrush`，淺／深兩組都是完全不透明的高對比色；`DV.*` 卡片與文字色同步對齊。
- 新增 `Services/FluentWindowTheming.cs`：所有 `FluentWindow`（主控台、引導精靈、預覽整理、規則編輯、智慧分類、到期卡片、輸入對話框）載入時與每次 `ThemeService.ThemeChanged` 都重新指向 `DV.WindowBackground`，主控台的導覽區指向 `DV.NavBackground`，並以 `DWMWA_USE_IMMERSIVE_DARK_MODE` 切換深色標題列（新增 `src/DeskVault.Win32/WindowTheme.cs`）。
- `Application.MainWindow` 固定為一個不顯示的視窗，WPF-UI 換主題時不會再改到透明的桌面收納盒。
- 驗證：沙盒先開淺色主控台與「預覽整理」「智慧分類」對話框，再即時切深色，截下設定頁與收納盒頁：導覽列、標題列、右側內容、CardControl 與對話框都是深色底、高對比文字。`SourceAuditTests` 新增回歸檢查（上述筆刷必須是 `#RRGGBB` 不透明色、啟動時必須註冊 `FluentWindowTheming`）。

### 2. 收納盒拖曳

- 根因：舊版只處理跨分頁移動，同一分頁內拖曳時游標一直是禁止符號，圖示「拉不動」。
- `ShelfBoxWindow` 改為在 `EntriesList` 以 `PreviewMouseLeftButtonDown`／`PreviewMouseMove`／`PreviewMouseLeftButtonUp` 判斷點擊與拖曳（按下時擷取滑鼠，快速拖出盒外也能起拖），整個盒子只用一組 DragOver／Drop 集中判斷放下位置：
  - 同分頁：依游標找出插入位置，顯示藍色插入線，放開後立即在畫面上移動，並以 `SqliteRepository.PlaceItems` 一次交易寫入 `sort_order`。
  - 其他分頁標籤或其他收納盒：標籤高亮，停 0.4 秒自動切到該分頁再精準插入；預設移動參照，按住 Ctrl 為複製參照；同路徑不重複。折疊中的盒子在拖曳停留時自動展開。
  - 外部檔案：拖到資料夾圖示中央為搬入（Ctrl 複製，附一鍵撤銷），拖到工具圖示中央為帶參數開啟，拖到圖示之間為在該位置加入參照（`AddPathsToTabAt`）；資料夾映射盒整個清單區會亮框表示搬入目前資料夾。
  - 拖出：仍是標準檔案清單，檔案總管、聊天軟體都可接收；參照與免安裝工具只允許複製／連結。
  - 拖曳中有半透明圖示跟著游標（`Controls/DragGhostWindow.cs`，click-through，不會擋住放下目標），來源圖示變淡，清單靠近上下緣自動捲動。
- 新增 `Core/Layout/ShelfOrdering.cs`（`ItemOrdering`、`InsertionMath`）。DeskVault 自己完成搬移後回報「無」給來源程式，確保來源不會再刪任何檔案。

### 3. 收納盒高度與原生圖示開關

- 新增 `Core/Layout/BoxFit.cs`：新盒子、智慧分類、切換版面後，依實際量測的項目行數決定高度（最低 140px，最高螢幕可用高度 65%），同一欄的盒子重新緊密堆疊；在視窗顯示前就算好，不會先出現拉滿的高度。1.0.0 留下的「72% 螢幕高」盒子在第一次啟動新版時自動貼合一次；盒子「…」選單新增「貼合內容高度」。
- 「隱藏 Windows 原生桌面圖示（退出時自動恢復）」改為持續性開關（`AppSettings.HideNativeIcons`），放在引導精靈最後一步、主控台「桌面收納盒」頁最上方、收納盒「…」選單最上方與系統列選單，皆附一行小字「收納盒僅為參照，請勿手動刪除原桌面檔案」。啟動時與 Explorer 重啟後依開關重新套用，正常退出時恢復顯示。沙盒執行只記錄開關，不碰真實桌面。

### 新增測試（26 項）

- `ShelfDragAndFitTests`：排序移動（前移、後移、原位、外來項目、邊界）、插入位置（列首、列尾、空白處、最下方、捲動後）、中央／邊緣判斷、高度上下限與 DPI、欄位重新堆疊與超出時等比縮小、左側分頁單盒初始高度 ≤ 65%、`PlaceItems` 同分頁排序與重新開啟資料庫後順序不變、跨分頁移動與複製、同路徑合併、`AddPathsToTabAt` 插入與重複處理、舊版設定的遷移旗標。
- `SourceAuditTests`：深色模式回歸檢查。

---

## 1.0.2：圖示、深色主按鈕與設定頁同步 ✅

**自檢閘門**：`dotnet build DeskVault.sln -c Release` 0 警告 0 錯誤；`dotnet test -c Release` **178 / 178 通過**；`publish.ps1` 產出 `publish\win-x64\DeskVault.exe`（1.0.2）；發布版在沙盒以繁中淺色與英文深色走查並截圖，結束碼 0。

- **圖示**：1.0.1 整檔改寫 `ShelfBoxWindow.xaml.cs` 時，私用區的圖示字元被寫成空字串。依 1.0.0 原始碼補回 37 個（折疊箭頭 2 個、選單 35 個），`TrayService`、`StickyNoteWindow`、`DashboardWindow` 與「貼合內容高度」的 20 個原始字元一併改成 ASCII 跳脫字元。新增 `SourceAuditTests.IconGlyphs_AreAsciiEscapes_AndNeverEmpty`。
- **深色主按鈕**：`ThemeService.ApplyTheme` 覆寫 `AccentButtonBackground`／`PointerOver`／`Pressed`、`AccentButtonForeground*`、`AccentButtonBorderBrushPressed`、`AccentFillColorDefault/Secondary/TertiaryBrush`、`TextOnAccentFillColorPrimary/SecondaryBrush`。主題測試新增 WCAG 對比度計算，確認白字在每一種主按鈕底色上都至少 4.5:1。
- **設定頁同步**：`SettingsPageViewModel` 監聽 `SettingsChanged` 與 `ThemeChanged` 同步主題、質感與語言；`ShelvesPageViewModel` 監聽 `SettingsChanged` 同步質感、版面與外觀數值。同步時只反映狀態，不會重複套用設定。
- **截圖**：更新主控台 7 頁、引導精靈、收納盒（有折疊箭頭）、選單（有圖示）、即時切換深色後的設定頁（「深色」被選中）、收納盒頁與對話框（主按鈕白字）、英文深色。

---

## 1.0.3：〔退出〕保底 ✅

**自檢閘門**：`dotnet build DeskVault.sln -c Release` 0 警告 0 錯誤；`dotnet test -c Release` **184 / 184 通過**（新增 6 項）；`publish.ps1 -Output publish\v1.0.3` 產出 1.0.3（發布時沒有動到正在執行的 1.0.2）。

- 新增 `src/DeskVault.Core/Infrastructure/ExitGuard.cs`：正常關閉 → 失敗時完整清理並 `Environment.Exit` → 逾時 10 秒由看門狗做背景安全的清理（恢復原生圖示）並結束；重複要求與清理失敗都只結束一次。
- `App.xaml.cs`：`ExitApplication` 改走 `ExitGuard`；`OnExit` 的內容抽成可重入一次的 `CleanUp()`；退出期間 Dispatcher 回報的例外交給 `ExitGuard.ShutdownFailed`，不再被吞掉而讓程式停在半關閉狀態。
- 測試：`ExitGuardTests`（正常關閉、關閉丟例外、關閉卡住、清理失敗、重複要求與退出前的錯誤回報）；`SourceAuditTests.ExitApplication_IsGuarded`。
- 端對端重現：沙盒中讓 1.0.3 執行時把 exe 改名並在原路徑放上 1.0.2，結束時 WPF 丟出與 1.0.0 事件相同的 `FileNotFoundException: System.Diagnostics.Tracing`，保底機制完成清理並結束（結束碼 0）。

---

# v1.1 全面升級（分支 `feat/v1.1-power-upgrade`）

> 規格來源：`claude_deskvault_v1_1_spec.md`（v1.1 規格書）。每個 Phase 都實際執行 `dotnet build`（0 警告 0 錯誤）與 `dotnet test`（全數通過）後才提交。基線：`master` 1.0.3，184 / 184 通過。

## Phase A：Core 模型、SQLite v2 無損遷移與純邏輯引擎 ✅

**自檢閘門**：`dotnet build DeskVault.sln` 0 警告 0 錯誤；`dotnet test` **327 / 327 通過**（新增 143 項，含 Theory 案例）。

### SQLite Schema v2（`SchemaMigrations.CurrentVersion = 2`）

- 只新增、不改寫：`items.kind`（系統虛擬項目）、`boxes.view_mode`（格狀／緊湊列表）、`tabs.unread`（未讀徽章），新表 `clipboard_history`、`workspaces`、`workspace_entries`。全部在單一交易內完成；已存在的欄位（中斷過的升級）會被跳過。
- 升級前自動以 SQLite 線上備份把舊版資料庫存到 `backups\deskvault-v1-<時間>.db`（只在真的升級時做一次）。
- 1.0.x 的設定 JSON 沒有 1.1 的鍵：反序列化時保留原值，新開關一律取預設值（自動入盒、Win+D 保持可見、雙擊桌布、剪貼簿歷史、每日檢查更新皆預設開啟）。

### 新增 Core 模組

- `Shelves/DesktopIntake`：新桌面項目的智慧歸類（工具／資料夾依關鍵字分類，未命中與一般檔案進「暫存收件匣」）或統一進收件匣；忽略下載中／Office 暫存／`desktop.ini`／已在任何盒子的路徑；分類分頁三語名稱都認得。`SqliteRepository.IntakeIntoShelves` 會先找任何可見虛擬盒中的同名分頁，否則在收件匣所在的盒子新增分頁，並累加徽章。
- 本機桌面刪除同步 `MayRemoveVanished`：只限**直接位於個人桌面且在本機固定磁碟**的參照；網路路徑、外接／卸除式磁碟、子資料夾與其他位置一律維持斷鏈灰顯保護。
- `Models.VirtualItems`：`virtual://recycle-bin`、`virtual://this-pc`，任何 `virtual://` 參照都不會被當成檔案開啟、搬移或回收。
- `Layout/ShelfSelection`（Ctrl 切換、Shift 範圍、Ctrl+Shift 追加、Ctrl+A、Esc，錨點行為與檔案總管一致）與 `ItemOrdering.MoveBlock`（整批拖曳保持顯示順序，不受點選順序影響）；`PlaceItems` 跨分頁整批移動時也保持來源順序。
- `Workspaces/WorkspaceSafety`：網址只接受含主機、無帳密的 `http(s)`；路徑必須是完整本機或 UNC 路徑（拒絕 `shell:`、`ms-settings:`、`\?\`、`\.\`、ADS）；批次檔／捷徑的參數拒絕 `% ! ^ " & | < > ( )` 與換行；視窗歸位優先回原螢幕，螢幕不在時以 `ScreenClamp` 拉回可見範圍。
- `Backup/FullBackup`：`.deskvault`（標準 ZIP）＝ SQLite 線上備份＋釘選剪貼簿圖片＋`manifest.json`（格式版本、建立時間、DeskVault 版本、Schema 版本、每個檔案的 SHA-256 與大小）。還原前完整驗證：只允許 `manifest.json`／`deskvault.db`／`clip_cache/<安全名稱>.png`，拒絕 `..`、反斜線、磁碟代號、根路徑、子資料夾（Zip-Slip），所有項目都必須宣告且存在，大小上限、逐檔 SHA-256、格式與 Schema 版本相容、SQLite `integrity_check`，任何一步失敗都不留下暫存檔。`SqliteRepository.RestoreFrom` 以線上備份覆寫後再升級到目前 Schema。
- `Updates/*`：`SemVersion`（含預發行版排序）、GitHub 最新 Release 解析、下載網址白名單（僅 `github.com/Carinoasd/DeskVault/releases/download/` 與 `objects.githubusercontent.com`／`release-assets.githubusercontent.com`，必須 https、預設埠、無帳密，**每一次重新導向都重新檢查**）、預期 SHA-256（資產 `digest`、`SHA256SUMS.txt`、Release 說明三個來源必須一致；沒有或互相矛盾就不自動安裝）、64 位元 PE 檢查（`MZ`、`PE\0\0`、AMD64、1 MB～400 MB）、每日最多檢查一次、純 ASCII 的更新腳本（所有路徑都經環境變數傳入，中文使用者資料夾也安全；重新驗證雜湊、備份舊 exe、逐位元比對、失敗即回滾並重新啟動舊版）。
- `Clipboard/ClipboardPolicy`：`ExcludeClipboardContentFromMonitorProcessing`、`Clipboard Viewer Ignore` 一律跳過；`CanIncludeInClipboardHistory`／`CanUploadToCloudClipboard` 為 0 或讀不到時也跳過；空白與超大文字不記錄；拼音首字母搜尋。儲存層合併重複、只修剪未釘選項目並回報要刪除的圖片檔。
- `Infrastructure/ExitResources`：Hook、剪貼簿監聽器與計時器的統一登記處，正常退出與 `ExitGuard` 保底（含看門狗執行緒）都會逐一釋放，每個資源只釋放一次、單一失敗不影響其他。

### 新增測試

`MigrationTests`（真實 1.0.x 資料庫逐表逐欄比對、升級前備份只做一次、欄位已存在、新欄位往返、全新資料庫）、`BackupTests`（備份→還原、v1 備份還原後升級、9 種 Zip-Slip／非法名稱、未宣告項目、雜湊／大小竄改、格式與 Schema 版本、非 DeskVault 資料庫、非 ZIP）、`UpdateTests`（SemVer、白名單 15 例、雜湊來源與衝突、PE 檢查、每日一次、假 GitHub 伺服器的重新導向／錯誤雜湊／非 exe）、`IntakeTests`、`SelectionTests`、`WorkspaceTests`、`ClipboardTests`、`ExitResourcesTests`（含 UI 執行緒與看門狗執行緒同時釋放的競態）。

## Phase B：Win32 層（`Win+D` 喚回、桌布雙擊、系統虛擬項目、剪貼簿監聽、視窗枚舉）✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **335 / 335 通過**（新增 8 項）。

### 新增檔案（`src/DeskVault.Win32/`）

- `DesktopForegroundWatcher`：`SetWinEventHook(EVENT_SYSTEM_FOREGROUND, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS)`，程序外 Hook、不載入任何 DLL 到其他程序，回呼在 UI 執行緒；分辨前景是桌面（`Progman`／`WorkerW`）或其他程式。
- `DesktopLayerHelper.IsBelow`／`ShowAboveDesktop`：只有在「桌面視窗位於收納盒之上」（顯示桌面模式）時，才以 `ShowWindow(SW_SHOWNOACTIVATE)` 與 `SetWindowPos(HWND_TOP, SWP_NOACTIVATE)` 把盒子放到桌面正上方（一般層、非最上層），一般點一下桌面不會觸發；之後任何程式被啟用都會照常蓋過它。規格寫的 `HWND_BOTTOM` 在顯示桌面模式下仍會留在被拉到前面的桌面底下，所以改成「回到桌面正上方、切回其他程式時立刻送回最底層」。
- `DesktopDoubleClickDetector`：`WH_MOUSE_LL` 掛在**獨立背景執行緒**（自有訊息迴圈，UI 忙碌也不會拖慢系統滑鼠）；回呼只用 `DoubleClickTracker`（Core）比對 `GetDoubleClickTime()` 與 4 px 位移，再交給 UI 執行緒判斷。
- `DesktopHitTest`：只用視窗類別判斷是否點在桌面本身（命中 `SysListView32`／`SHELLDLL_DefView`／`Progman`／`WorkerW`，且最上層視窗必須是 `Progman`／`WorkerW`，程式內的清單檢視不算），不對 Explorer 發送任何訊息、不讀寫其他程序記憶體。
- `VirtualShellItems`：資源回收筒空／滿與「此電腦」的實際圖示（先讀使用者自訂的桌面圖示，再讀類別預設，最後用系統庫存圖示）、`SHQueryRecycleBin`、`explorer.exe shell:RecycleBinFolder`／`shell:MyComputerFolder`、`SHEmptyRecycleBin`（只在 DeskVault 自己的確認框之後呼叫）。
- `ClipboardMonitor`：`AddClipboardFormatListener` 掛在既有的 `MessageWindow`（零輪詢）；讀取時以原生 API 先列出格式名稱並套用 `ClipboardPolicy`，私密內容在讀取任何資料前就跳過；純文字寫回剪貼簿。
- `WindowEnumerator`：列出一般可見應用程式視窗（排除隱藏／Cloaked／有擁有者／工具視窗／殼層類別／DeskVault 自身／無法識別執行檔者），取得執行檔、位置、螢幕；還原並以 `SetWindowPos` 歸位。`ShortcutResolver`：唯讀讀取 `.lnk` 目標。
- `ShellIconExtractor.FromIcon`、`GetTypeName`（快速預覽用的類型名稱）。

### 退出保底

- 三種 Hook／監聽器都在建構時登記進 `ExitResources.Shared`，`Dispose` 與保底路徑共用同一個只會執行一次的釋放動作。
- `App.CleanUp()`（正常退出、以及 WPF 關閉失敗時的完整清理）與 `ExitGuard` 看門狗的緊急清理都呼叫 `ExitResources.Shared.ReleaseAll()`。

### 新增測試

- `ExitResourcesTests`：關閉流程丟例外時完整清理會解除全部 Hook；關閉卡住時由看門狗執行緒解除。
- `DoubleClickTrackerTests`：時間／距離門檻、中斷、計時器溢位。
- `SourceAuditTests`：每個安裝 Hook／監聽器的檔案都有對應解除並登記 `ExitResources`，`CleanUp` 與看門狗路徑都會釋放；全專案禁止 `CreateRemoteThread`／`WriteProcessMemory`／`VirtualAllocEx`／`LVM_*` 等注入式 API，`SetWindowsHookEx` 只允許低階 Hook，`SetWinEventHook` 必須是程序外並略過自身；剪貼簿讀取器必須先做隱私判斷才讀取內容。

## Phase C：`ShelfBoxWindow` 全面升級（自動入盒、系統圖示、多選、緊湊列表、盒內過濾）✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **336 / 336 通過**（新增 `RecycleDropGuard` 測試）。沙盒煙霧測試（`tools/smoke.ps1 -Fresh -ExtraArgs --demo`）結束碼 0，日誌記錄「Desktop intake: 3 new item(s)」，截圖確認：未讀徽章（「遠端 & 網管 1」「暫存收件匣 2」）、資源回收筒與此電腦的系統圖示、多選藍框與拖曳殘影數量角標「3」、緊湊列表、拼音首字母篩選（`bj` → 報價單.pdf）、主控台新設定卡片。

### 桌面自動入盒與未讀徽章

- `Services/DesktopIntakeService`：監看個人桌面與公用桌面頂層（1.5 秒防抖）。新檔案／捷徑依「智慧歸類」或「統一進入收件匣」加入收納盒（`SqliteRepository.IntakeIntoShelves`）；桌面上改名的項目以 `Relink` 保留原位；個人本機桌面的檔案被刪除時移除參照（外接、網路、子資料夾與其他路徑維持斷鏈灰顯）。不在啟動時大量掃描，只處理新事件。
- 分頁標籤顯示未讀計數；只有一個分頁時改顯示在盒子標題旁。切換到該分頁、點該分頁標籤或點擊其中項目即歸零。

### 系統虛擬項目

- 收納盒「…」選單與主控台可一鍵加入／移除「資源回收筒」「此電腦」，顯示系統實際圖示；回收筒每 4 秒在背景執行緒查詢一次（只在畫面上有回收筒時），空／滿變化才換圖示。
- 回收筒右鍵：開啟、清空（**一律先跳 DeskVault 自己的危險確認框**，顯示項目數與大小，確認後才 `SHEmptyRecycleBin`）。
- 拖檔到回收筒圖示中央：外部檔案或資料夾映射項目直接送進系統資源回收桶（附一鍵撤銷通知）；盒內參照會先確認「原始檔案也會移到回收桶」，成功後一併移除參照。磁碟根目錄、桌面、使用者資料夾、系統資料夾、歸檔根目錄、資料夾映射根目錄以及它們的上層一律拒絕（`Core/Shelves/RecycleDropGuard`）。
- 虛擬項目不會被拖出成檔案、不會被灰顯為離線、在極速搜尋中也能直接開啟。

### 多選與整批拖曳

- `Ctrl`＋點擊切換、`Shift`＋點擊範圍、`Ctrl+Shift` 追加範圍、`Ctrl+A` 全選目前顯示的項目、`Esc` 清除；藍色選取底框。點空白處清除選取，一般點擊仍是開啟。
- 拖曳已選取的項目會整批拖曳：同分頁排序（`ItemOrdering.MoveBlock`，畫面立即更新）、移到其他分頁或盒子（按住 Ctrl 為複製）、拖出到檔案總管／聊天視窗／暫存架（標準檔案清單，參照仍只允許複製／連結）、拖到資料夾或回收筒。`DragGhostWindow` 右上角顯示數量角標。
- 多選右鍵批次選單：移至分頁、釘選豁免（全部切換）、複製路徑、從盒子移除（只移除參照，不刪原檔）；資料夾映射盒改為「移至資源回收桶」（沿用既有確認框）。

### 緊湊列表與盒內即時過濾

- 每個盒子可切換「格狀圖示／緊湊列表」（20 px 圖示＋單行檔名，依盒子寬度平均分欄），`boxes.view_mode` 持久化，切換後自動重算貼合高度；收納盒「…」選單與主控台盒子清單皆可切換。
- 收納盒有焦點時直接打字、`Ctrl+F` 或標題列放大鏡按鈕會平滑展開篩選列，以 `SearchMatcher`（子字串、拼音首字母、全拼；排除寬鬆模糊比對）即時過濾目前分頁；`Enter` 開啟第一個結果，`Esc` 或 × 關閉並恢復全部顯示。篩選中拖入的項目一律加在分頁最後，不會插錯位置。

### `Win+D` 與雙擊桌布

- `Services/DesktopBehaviorService`：兩個開關各自掛載／卸載 Hook（關閉設定立即解除）。`Win+D` 時只把被桌面蓋住的盒子與便箋帶回桌面正上方，切回任何程式立刻送回最底層（`DesktopGlassWindow.ShowAboveDesktop`／`ReturnToDesktopLayer`）。雙擊桌布：只有點在桌面本身才處理；桌面圖示可見時，以 UI Automation（唯讀的協助工具 API）確認不是點在圖示上，才切換隱藏／顯示全部盒子與便箋。
- 主控台「桌面收納盒」頁新增「自動入盒與桌面行為」：自動入盒（含歸類策略）、本機桌面刪除同步、`Win + D` 保持可見、雙擊桌面隱藏／顯示、系統項目勾選（皆預設開啟，依介面守則只有標題與開關）。

## Phase D：空白鍵快速預覽（`QuickPreviewWindow`）＋ 暫存架剪貼簿分頁 ✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **342 / 342 通過**（新增 `PreviewTests` 6 項）。沙盒煙霧測試結束碼 0，截圖確認：文字（`nginx.conf`，UTF-8、345 B）、圖片（1600 × 900 像素，限縮解碼）、其他檔案（PDF 類型、位置、大小、修改時間、計算 SHA-256）三種預覽，以及剪貼簿歷史分頁（釘選片段置頂、圖片縮圖、搜尋 `ssh`）。

### 快速預覽

- `Core/Preview/PreviewClassifier`：依副檔名分類（圖片 `.png/.jpg/.jpeg/.webp/.gif/.bmp/.ico`；文字與程式碼 `.txt/.md/.json/.xml/.yaml/.yml/.ini/.cfg/.conf/.log/.bat/.cmd/.ps1/.sh/.cs/.py/.js/.ts/.sql/.csv` 與 `hosts`）；文字**最多讀 256 KB**，截斷處不切壞多位元組字元；編碼依序判斷 BOM、嚴格 UTF-8、系統 ANSI 字碼頁（Big5／GBK…）；資料夾項目計數有上限；SHA-256 串流計算可取消。
- `Views/QuickPreviewWindow`：無邊框浮動視窗、跟隨淺／深色主題，置中於游標所在螢幕。圖片以 `DecodePixelWidth`（上限 1600 px）解碼並顯示解析度與大小；文字以等寬字型唯讀顯示，超過 256 KB 顯示「僅預覽前 256 KB」，提供「複製內容」「開啟原檔」；其他檔案與資料夾顯示高畫質圖示、類型、位置、大小（資料夾為項目數）、修改時間，以及「計算 SHA-256」「開啟」。`Space`／`Esc` 關閉，`←/→`、`↑/↓` 切換相鄰項目，失去焦點即關閉；讀取與解碼都在背景執行緒，快速切換不會互相覆蓋。
- 觸發：收納盒（單一選取項目或滑鼠所在項目按 `Space`、右鍵「快速預覽」）、暫存架（滑鼠所在項目按 `Space`、右鍵選單）、`Alt+Q`（用方向鍵選到結果後按 `Space`，或 `Tab` 動作列的「預覽」；打字時空白鍵仍是空格，預覽關閉後回到搜尋列）。

### 暫存架雙分頁與剪貼簿歷史

- `DropShelfWindow` 頂部改為 `[檔案暫存架 | 剪貼簿歷史]`；檔案拖曳碰邊喚出一律停在檔案分頁且不搶焦點，`Alt+W` 喚出時才取得鍵盤（搜尋框、`Space` 預覽）。
- `Services/ClipboardHistoryService`：`ClipboardMonitor` 掛在既有 `MessageWindow`，只在功能開啟時掛載；暫停時完全不開啟剪貼簿。私密內容在讀取前就略過（日誌只記「已略過」不記內容）。文字存 SQLite；圖片縮到最長邊 1920 px、轉 PNG 存 `%LocalAppData%\DeskVault\clip_cache\`，修剪、清空、刪除時一併刪除不再被引用的圖片，啟動時清掉孤兒檔。DeskVault 自己寫回剪貼簿的內容以序號辨識，不會重複記錄。**沙盒執行一律不讀真實剪貼簿**（示範資料直接寫入沙盒資料庫）。
- 剪貼簿分頁：即時搜尋（子字串＋拼音）、點一下寫回剪貼簿（文字一律以純文字寫回）、釘選常用片段（永遠置頂、不被修剪）、刪除、一鍵清空未釘選、暫停記錄開關；功能關閉時顯示「開啟剪貼簿歷史」按鈕。
- 主控台「便箋與暫存架」頁新增「剪貼簿歷史」：記錄開關（自動略過密碼管理器內容）、記錄截圖與圖片、未釘選保留上限（10～200，預設 50，調低立即修剪）、檢視剪貼簿歷史。

## Phase E：工作場景啟動器、`.deskvault` 完整備份 UI、GitHub 更新器、深色 `ToggleSwitch`、授權與贊助 ✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **346 / 346 通過**（新增工作場景搜尋、深色開關對比度、授權合規稽核）。

### 工作場景啟動器

- 主控台側邊欄新增「工作場景」頁（色標、名稱、程式／資料夾／網址數、啟動、編輯、刪除）。編輯器可新增程式（含參數、系統管理員、已開啟時聚焦）、資料夾、網址，或「擷取目前視窗」（`WindowEnumerator` 列出一般程式視窗，勾選後記錄執行檔、精確位置與螢幕），並可上下排序、清除已記錄的位置；儲存前逐項通過 `WorkspaceSafety` 檢查。
- `Services/WorkspaceLauncher`：依序開啟；網址只用 `http(s)`；程式參數走安全護欄；「已開啟時聚焦」會把既有視窗還原並帶到前景，而不是再開一份；新視窗出現後（最多等 15 秒）以 `SetWindowPos` 歸位，位置先經 `WorkspaceSafety.Place`（回原螢幕，不在就以 `ScreenClamp` 拉回可見範圍）。捷徑會先讀出目標程式再比對視窗。
- 啟動入口：主控台、系統列「工作場景」子選單、收納盒「…」選單、`Alt+Q`（`WorkspaceSearchSource`，輸入名稱或拼音首字母直接命中，排序優先於一般項目）。

### 完整備份與還原（設定與備份頁）

- 「建立完整備份…」：背景執行 `FullBackup.Create`（SQLite 線上備份、釘選剪貼簿圖片、`manifest.json`）。
- 「從完整備份還原…」：先在背景完整驗證（Zip-Slip、宣告清單、大小、SHA-256、格式／Schema 版本、SQLite 完整性），失敗即告知「未做任何變更」；確認後先把目前資料另存到 `%LocalAppData%\DeskVault\backups\pre-restore-<時間>.deskvault`，再 `RestoreFrom`、複製剪貼簿圖片，`AppHost.ReloadAfterRestore` 重新套用設定、語言、主題、快捷鍵、暫存架佇列、盒子、便箋與原生圖示開關，並重新開啟主控台讓每一頁都重新載入。

### GitHub 更新檢查器

- 「關於」卡片新增「檢查更新」，另有「啟動時自動檢查更新（每日最多一次）」開關（預設開啟，啟動 20 秒後在背景檢查，有新版只跳通知不打斷）。
- 更新對話框顯示新版號與 Release 說明摘要，提供「開啟 GitHub 下載頁」（只會開 DeskVault 自己的 Releases 頁）與「自動下載並更新重啟」。後者只在已發布的單一執行檔版本啟用（沙盒與開發版一律停用）：取得 `SHA256SUMS.txt`（若有）→ 三個來源的 SHA-256 必須一致 → `UpdateClient` 下載（每次重新導向都檢查網域）→ 雜湊與 64 位元 PE 驗證 → 寫出純 ASCII 的 `apply-update.cmd`、以環境變數傳入路徑、隱藏啟動 → `ExitGuard` 正常退出 → 腳本等待程序結束、再驗一次雜湊、備份舊 exe、替換、逐位元比對、重新啟動；任何失敗都還原舊 exe 並重新啟動舊版。下次啟動會通知更新結果，並清掉已用完的下載檔。
- 腳本實際演練（scratchpad 內的中文路徑資料夾，以系統內建 exe 的副本代替）：成功替換＋保留備份、雜湊不符不動檔案、目標唯讀時回滾保留舊版、缺少參數不動檔案，四種情況皆符合預期。

### 深色 `ToggleSwitch`

- WPF-UI 深色主題的開啟狀態是黑色圓點配淺色強調色。`ThemeService.ApplyTheme` 統一覆寫 `ToggleSwitchFillOn`／`StrokeOn`／`KnobFillOn`（含滑過與按下）：深色 `#1B75D0`＋白色圓點、淺色 `#005FB8`＋白色圓點，與主按鈕同色；CheckBox 的勾選底色與勾號也改為同一組亮藍＋白色（原本深色是黑勾配淡青色）。`SourceAuditTests` 檢查每個狀態的白色圓點與勾號對比度都 ≥ 4.5:1。

### 授權、第三方聲明與贊助

- 新增 `LICENSE`（`Copyright (c) 2026 Carinoasd` ＋ 從 gnu.org 取得、與 GitHub 授權 API 版本逐字核對一致的 GNU GPL v3 全文）與 `THIRD-PARTY-NOTICES.txt`（.NET 8／WPF、WPF-UI、CommunityToolkit.Mvvm、Microsoft.Data.Sqlite、SQLitePCLRaw、SQLite、TinyPinyin 的授權與著作權行，資料取自本機 NuGet 套件的 nuspec 與授權檔；附 MIT、Apache-2.0 全文與 SQLite 公有領域聲明），兩者都內嵌到 `DeskVault.exe`。`Directory.Build.props` 的 Copyright 改為 `Copyright (c) 2026 Carinoasd`。
- 贊助 QR Code 依指示從 `Carinoasd/tsdm_client` 原封不動下載（JPEG，1213 × 1169，SHA-256 `8AE858CF…`），存為 `src/DeskVault.App/Assets/SponsorQr.jpg`（WPF Resource）與 `docs/sponsor-qr.jpg`，兩份位元組相同。
- 「設定與備份 → 關於」新增兩張卡片：「支持作者／贊助開發」（CardExpander，展開後置中顯示白色圓角底框中的 QR Code 與一行感謝文字，深色模式也能直接掃描；不會在日常使用中彈出）、「開源授權與第三方聲明」（顯示 GNU GPL-3.0，點「檢視」開啟視窗讀取內嵌的第三方聲明與授權全文）。
- `SourceAuditTests.Licenses_AndThirdPartyNotices_AreComplete`：LICENSE 內容、每一個 `PackageReference` 都必須出現在第三方聲明、兩個檔案確實內嵌、QR 圖為 JPEG 且兩份相同、Copyright 正確。

## Phase F：安全自審、截圖、版本 1.1.0 與 Release 建置 ✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **364 / 364 通過**；`publish.ps1`（Release 建置 → 全部測試 → 自封裝單一 exe）成功。

### 安全自審

先自行逐項檢查 1.1 新增的攻擊面，再請一個獨立的審查代理只看程式碼（不給結論）從頭審一次。所有發現都已處理並補上測試：

| # | 發現 | 處理 |
|---|---|---|
| 1 | 圖片快速預覽只限制寬度，極窄極高的圖仍可解碼成巨量像素 | 依最長邊限縮解碼，像素總量超過上限直接拒絕（`8eeef2f`） |
| 2 | 還原別人給的備份後，工作場景可一鍵啟動任意程式 | 還原的資料庫本身就把每個工作場景標成「未確認」，第一次啟動前列出實際會執行的項目（路徑、參數、系統管理員）請使用者確認；確認框只列出會執行的項目；還原確認框加上「只還原信任來源的備份」 |
| 3 | 還原直接採用備份檔的 Schema，可夾帶 trigger／view | 先建立全新 Schema，再以 `trusted_schema=OFF` 逐表逐欄只匯入已知欄位的資料列；已知資料表在備份中若是虛擬表就整個拒絕；`items.kind` 由路徑重新推導 |
| 4 | 帶出用的備份含未釘選剪貼簿，且刪除過的資料殘留在空頁 | 帶出用的備份刪除未釘選剪貼簿並 `VACUUM`（緊急備份留在本機，保留完整）；即時資料庫開啟 `secure_delete`；從 1.0.x 升級（含還原 1.0.x 備份）時剪貼簿歷史預設關閉 |
| 5 | Word 存檔的改名鏈（`Report.docx → ~WRL0001.tmp`、`~WRD0000.tmp → Report.docx`）會把參照改到暫存檔後再被刪除 | `DesktopIntake.ResolveRenames`：合併改名鏈、原路徑又出現就不改、最終名稱是暫存檔或已不存在就不改；大小寫改名照常更新 |
| 6 | 工作場景的網址、路徑、參數可含方向控制或不可見字元，確認框看到的與實際執行的不同 | 一律拒絕 Unicode Format／Control／行段分隔字元與破損的代理字元（含 `U+202E`、`U+2066–2069`、零寬字元、BMP 以外的標籤字元）；百分比編碼的主機名稱拒絕；網址中寫出的主機與實際連線的主機不同時（仿冒字母、數字縮寫的 IP）另外顯示 punycode／實際位址，只比對主機本身，把真名藏在路徑或查詢字串裡也蓋不掉提示 |
| 7 | 更新以裸名稱啟動 `cmd.exe`，腳本裡的 `tasklist`／`certutil`／`fc` 也靠 PATH 尋找 | `cmd.exe` 以 `Environment.SystemDirectory` 完整路徑啟動；腳本所有外部工具改用 `DV_SYS`（`GetSystemDirectory`）完整路徑 |
| 8 | 更新失敗回滾後沒有驗證 | 回滾後再以 `fc /B` 逐位元比對，失敗就不啟動、結果記為 `failed: rollback`，下次啟動提示備份位置 |
| 9 | `.deskvault` 解壓總量沒有上限 | 宣告總量上限 2 GB，並檢查暫存磁碟的可用空間；`manifest.json` 以有上限的方式讀取；備份檔本身上限 2 GB |
| 10 | `SHQUERYRBINFO` 在 x64 用 `Pack = 4`（20 bytes），`SHQueryRecycleBin` 一律回傳 `E_INVALIDARG`，資源回收筒永遠顯示空的圖示 | 先以唯讀呼叫實測確認，再改成 64 位元自然對齊（24 bytes）、32 位元 1 byte 對齊兩種版本；`SourceAuditTests` 固定此配置 |
| 11 | 更新下載的起點也允許 GitHub 的 CDN 網域 | 起點只接受 `github.com/Carinoasd/DeskVault/releases/download/`，CDN 網域只能是它的重新導向目標 |

殘餘風險（PR 中一併說明）：

- Release 沒有 Authenticode 簽章：SHA-256 只能證明檔案與 Release 公布的資料一致，若 GitHub 帳號被盜，攻擊者可同時替換檔案與雜湊。
- 還原來的收納盒項目若設定了自訂開啟方式或指向網路路徑，點開時仍會執行（還原確認框已提醒只還原信任來源）。
- 看門狗執行緒上呼叫 `UnhookWinEvent` 會失敗（Hook 必須在安裝它的執行緒解除）；此時程序隨即結束，系統會一併回收，無實際影響。
- `RecycleDropGuard` 只比對路徑文字，不解析 junction／symlink。
- `SHQUERYRBINFO` 的 32 位元配置依 `shellapi.h` 撰寫，本機只驗證了 64 位元（Release 為 win-x64）。

### 更新腳本演練（修改後重跑）

在 `%TEMP%`（使用者資料夾名稱含中文）另建 `DeskVault_UpdRehearsal_*\<案例>\程式\DeskVault.exe`，以系統內建的 GUI 程式副本代替新舊版本，以 `%SystemRoot%\System32\cmd.exe` 與真實環境變數執行：

| 案例 | 結束碼 | 結果檔 | 目標檔 |
|---|---|---|---|
| 成功 | 0 | `ok` | 換成新版，備份為舊版 |
| 雜湊不符 | 1 | `failed: hash` | 保持舊版 |
| 目標唯讀（回滾並比對） | 1 | `failed: copy` | 保持舊版，備份為舊版 |
| 缺少全部參數 | 2 | （無） | 保持舊版 |
| 缺少 `DV_SYS` | 2 | （無） | 保持舊版 |
| `DV_SYS` 指向沒有系統工具的資料夾 | 2 | （無） | 保持舊版 |

演練結束後沒有殘留程序，沙盒資料夾已刪除。

### 截圖

全部在 `%TEMP%` 沙盒以 `subst` 掛成不含使用者名稱的磁碟代號後拍攝，完成後解除並刪除；真實的 `%LocalAppData%\DeskVault` 未被讀寫。更新 01–11、17–21 與 `dashboard-shelves-en-dark.png`，新增 22–44：自動入盒徽章、多選、拖曳數量、緊湊列表與系統項目、盒內拼音篩選、快速預覽（文字／圖片／資訊）、剪貼簿歷史與搜尋、主控台桌面行為與剪貼簿設定、工作場景與編輯器、關於頁贊助與授權、第三方聲明視窗、更新對話框、深色開關、深色關於頁、深色工作場景，以及英文深色的快速預覽、剪貼簿與列表盒子。

### 版本與發布

- `Directory.Build.props` 版本改為 `1.1.0`；`publish.ps1` 另外輸出 `SHA256SUMS.txt`（附到 GitHub Release，更新器會與資產摘要、Release 說明交叉比對）。
- 因 `publish\win-x64\DeskVault.exe` 正是目前執行中的 1.0.3，本次輸出到 `publish\v1.1.0\`，絕不覆蓋執行中的程式。產物：`DeskVault.exe`（約 67.9 MB，FileVersion `1.1.0.0`）與 `SHA256SUMS.txt`，SHA-256 見 PR 說明。

## 實機試用回饋：收納盒與拖曳絲滑度、暫存架可讀性 ✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **370 / 370 通過**（新增 `ListSyncTests` 與兩項 `SourceAuditTests`）。

### 收納盒與拖曳

- **圖示範本**：格狀與緊湊列表的每個格子原本都多一個「灰階轉換器＋`ImageBrush` 不透明遮罩」的第二張圖（隱藏時綁定仍會執行），現在每格只有一張圖，綁定 `DisplayIcon`。離線項目才由 `IconEffects.Grayscale` 產生保留透明度的灰階圖（每個圖示只做一次並快取），再套 0.45 不透明度。灰階轉換器已移除。
- **拖曳座標快取**：`Tiles()` 在一次拖曳停留中只量一次格子座標，捲動、版面尺寸、項目清單、分頁、篩選、格狀／列表切換時才失效；`OnBoxDragOver` 不再每次移動就對每個格子呼叫兩輪 `TransformToVisual`。
- **拖曳不閃爍**：WPF 在游標跨過盒內子元件時會送出 DragLeave＋DragEnter。現在只有游標真的離開盒子範圍才立即清除插入線與高亮，否則等 30 ms，期間收到 DragOver 就取消（取消拖曳不會再送 DragOver，回饋照樣清掉）。
- **拖曳殘影**：改為全程式共用、拖曳之間只隱藏不關閉的單一視窗（每次拖曳不再新建視窗）；先移到游標位置再顯示，不會在上次結束處閃一下；移除分層視窗上昂貴的 `DropShadowEffect`，改為無模糊的位移陰影層與清楚邊框，並使用彈窗配色；游標沒動就不呼叫 `SetWindowPos`。
- **放開排序不再二次重畫**：重新載入改為「只更新有變的格子」（`ListSync.Apply`）：外觀相同的格子連同圖示、選取狀態與容器原封保留，只換上資料庫的最新紀錄；新增、移除、移動才動到對應格子。拖放已在畫面上排好的分頁，存檔後的重新載入不會有任何變化；`Load` 也只在值真的改變時才發出屬性通知，麵包屑沒變就不重建。未變動的參照不再做任何檔案存取，網路路徑不會卡住 UI。
- 順帶修正（1.0.1 起就有）：重新命名、切換「一律以系統管理員執行」、設定開啟方式後，格子原本要切分頁才更新；另外拖曳排序後若再修改同一項目，會把舊的排序值寫回資料庫。現在比對的是格子當時顯示的內容，並改用資料庫的最新紀錄。
- **切換分頁**：離開分頁時保留它的格子，再次開啟時沿用（不做檔案檢查、圖示立即顯示）；圖示大小改變時才捨棄。
- **移動與縮放盒子**：按下標題列或縮放邊框時一次快取其他盒子邊界、所有螢幕工作區與 DPI，滑鼠移動只讀游標並計算；格線與磁吸讓位置不變時也不重複 `SetWindowPos`。便箋共用同一基底，一併受惠。

### 暫存架（`Alt+W`）

- 新增獨立的彈窗配色 `Popup.*`（跟隨主控台淺／深色，底色約 96% 不透明：淺色 `#F4F7F8FA`、深色 `#F420232A`，外框 `#C9CED6`／`#4A505C`），`ThemeService.ApplyPopupPalette` 讓暫存架（檔案與剪貼簿兩個分頁）和拖曳殘影內的 `Glass.*` 改用這組顏色；收納盒與便箋仍是可調透明度的桌面玻璃。
- 「N 個項目 · 大小」列與標題列拉開間距；空白狀態在圖示下方加上一行三語引導「拖曳檔案到這裡暫存，切視窗後一次拖出」。
- 按住標題列空白處即可拖曳移動暫存架（分頁切換、釘選、關閉按鈕維持原本的點擊）。

## Phase H：收納盒進階互動（框選、鍵盤導覽、色標、滾輪切頁、平滑折疊、新建檔案、外觀微調）✅

### 框選與鍵盤

- 在盒子清單的空白處按住左鍵拖拉，畫出半透明藍色框（`Glass.Marquee`），框到的格子即時選取；按住 `Ctrl` 會保留原本的選取再加選。拖到清單上下邊緣時自動捲動，框的起點固定在內容上。純點空白處仍是清除選取。
- `ShelfSelection` 新增鍵盤游標（Caret）與 `SetExactly`（框選用，沒有變化就不發通知）。`GridNavigation`（Core，有單元測試）只依格子座標決定上下左右：左右照閱讀順序，上下找上一列／下一列中心最接近的格子，格狀與緊湊列表通用；`Home`／`End` 到頭尾，`Shift` 從錨點延伸範圍。
- `F2`：盒內參照改顯示名稱；資料夾映射盒（或盒內鑽入的資料夾）裡的檔案則真的重新命名（同資料夾、不可撞名、只改大小寫可以），並自動更新所有盒子裡指向它的參照。`Enter` 開啟、`Space` 快速預覽、`Delete`：參照移出盒子（不動原檔）；資料夾中的檔案先確認再送進資源回收桶並附撤銷通知。右鍵選單標上對應按鍵。

### 色標

- Schema v3：`items.color`（無損升級，1.1 測試版已在用的 v2 資料庫也會補上欄位並先另存 `deskvault-v2-*.db`）。紅／橘／綠／藍／紫／灰六色，右鍵（單選與多選）設定或清除，格子圖示左上角顯示帶白邊的色點；複製到其他分頁、`.deskvault` 備份還原都會保留。
- 盒內篩選列多了六個色點，點一下只顯示該色（再點取消），可與文字／拼音篩選同時使用；關閉篩選列一併清除。

### 滾輪、折疊動畫、新建、外觀

- 滑鼠停在分頁列上滾動滾輪，切換上一個／下一個分頁。
- 捲簾折疊／展開改為 160 ms 的緩動裁切動畫（不逐幀改視窗大小：收起時先收內容再縮視窗，展開時先放大視窗再展開內容），停留自動展開也一樣；Windows 關閉「視窗內的動畫」時直接切換。便箋共用同一基底。
- 資料夾映射盒與盒內鑽入的資料夾，空白處右鍵新增「新建資料夾」「新建文字檔 (.txt)」「新建 Markdown (.md)」：先詢問名稱（未輸入副檔名會自動補上），名稱驗證比照檔案總管（不可含路徑字元、保留裝置名稱、結尾句點空白），同名時改用「名稱 (2)」，絕不覆蓋既有檔案（`NewItemNames`，有單元測試）。
- 主控台「桌面收納盒」頁的外觀區新增「字體大小」（11–16）與「盒體圓角」（0–16）滑桿，拖動時所有盒子與便箋即時套用（`ThemeService.ApplyBoxShape`）；兩行名稱的高度隨字級調整。

## Phase I：全螢幕免打擾、Alt+Q 計算機／換算／系統指令、規則試算、清理統計、便箋升級 ✅

### 全螢幕免打擾

- `QuietModeService` 每 2 秒以唯讀 API 判斷：`SHQueryUserNotificationState`（全螢幕 Direct3D、簡報模式、全螢幕 App、忙碌）＋前景視窗是否為全螢幕視窗：未最大化、沒有標題列且蓋滿整個螢幕（排除桌面、工作列與 DeskVault 自己）。最大化視窗在工作列自動隱藏時也會蓋滿螢幕（隱形邊框還會超出邊緣），實機上曾因此誤判，現已排除；「Windows 市集 App 執行中」（`QUNS_APP`）也不再視為全螢幕。判斷邏輯在 Core 的 `QuietMode.Decide`（有單元測試），Win10 LTSC 相容。
- 免打擾時：2px 螢幕邊緣感應條隱藏、桌布雙擊不切換、右下角浮動通知不跳出（只寫入日誌，歷史仍完整）；離開全螢幕自動恢復。
- 手動：系統列「免打擾」子選單（1 小時／直到關閉／結束／全螢幕自動免打擾開關）、主控台「設定與備份」的免打擾卡片（顯示目前狀態）、Alt+Q `>` 指令。設定存於 `QuietOnFullScreen`、`QuietUntil`。

### Alt+Q 極速搜尋

- `= 算式`：Core 的 `Calculator` 是手刻遞迴下降解析器（+ − × ÷ % ^、括號、0x／0b、1e3、千分位），右結合乘冪、`-2^2 = -4`；長度 256、巢狀 64 層上限，除以零、溢位與無法辨識都回報錯誤而不丟例外，從不編譯或執行任何程式碼。結果顯示在第一列，`Enter` 複製（不含千分位）。
- `0x1F`／`0b1010`：十進位、十六進位、二進位三列；`512 GB`、`4096 MB`、`1.5 TiB`：位元組、SI（kB/MB/GB）與 IEC（KiB/MiB/GiB）三列（`NumberConversions`）。
- `>`：鎖定電腦、清空資源回收筒（照樣先確認）、立即預覽大掃除、切換深色／淺色、切換免打擾、開啟歸檔資料夾、重新整理全部圖示；名稱支援三語與拼音首字母，另有英文關鍵字。底部按鍵提示加上「= 計算 · > 指令」。

### 規則試算、統計卡

- `RuleTester`（Core，有單元測試）：輸入檔名、大小、天數，完全比照整理引擎（優先順序、Stop、白名單與釘選保護、暫存檔、冷卻期）算出勝出的規則、動作與展開後的完整目標路徑，不碰任何檔案。`RuleTestBox` 放在「自動歸檔」頁（可展開卡片，測試所有已儲存規則）與規則編輯器底部（即時測試正在編輯、尚未儲存的規則）。
- `CleanupStatsCards`：「自動歸檔」與「操作歷史」頁頂部三張卡片：累計歸檔數、累計釋放空間（歸檔＋重複檔＋大檔清理的檔案大小，已復原與失敗的不算）、白名單保護項目數。主控台沒有獨立的「總覽」頁，因此放在整理相關的這兩頁。沙盒走查會真的把 5 個範例檔歸檔一次，截圖顯示實際統計。數字欄位填入後顯示單位（MB／天）。Schema v4 新增 `history_entries.size`（之後的搬移與回收都記錄大小）；清除歷史時統計值會累計保留。

### 便箋

- 右鍵「色條」：黃／紅／綠／藍／紫，便箋頂端顯示 4px 色條（`notes.color`）。
- 待辦項目：滑過時左側出現拖曳把手，按住即可上下拖曳排序，放開後寫回順序。
- 到期提醒編輯框新增「幾天前轉橘色／紅色」（`countdowns.warn_days`／`alert_days`，預設 7／3，紅色不會早於橘色）。
- 右鍵「匯出為 Markdown…」：標題、備忘、待辦（`- [ ]`／`- [x]`）與到期日（剩幾天／今天／已過期）存成 UTF-8 `.md`（`NoteMarkdown`，有單元測試）。
- Schema v4 無損升級（v3 資料庫補欄位前先另存 `deskvault-v3-*.db`，有測試）。

## Phase J：Release 工作流程、壓力測試、品質稽核與截圖 ✅

### GitHub Actions Release

- `.github/workflows/release.yml`：推送 `v*` 標籤 → 檢查標籤與 `Directory.Build.props` 的版本一致 → Release 組態建置與全部測試 → 發布 self-contained 單一 `DeskVault.exe` → 產生 `SHA256SUMS.txt` → `gh release create` 建立 Release（兩個資產，說明列出同一個 SHA-256 與 CHANGELOG 連結）。
- `UpdateTests.ReleaseWorkflow_PublishesAHashTheUpdaterAccepts` 讀取工作流程裡的說明範本並套入雜湊，確認 App 內更新器能從說明、`SHA256SUMS.txt` 與 GitHub 資產 digest 取得同一個值。

### 壓力測試（`StressTests`，6 項）

- 500 個名稱以拼音首字母篩選 10 輪、500 個收納盒項目的統一搜尋、500 項中搬移 250 項的區塊、500 個磚塊反轉同步、200 次方向鍵與整盒框選、單一分頁 500 項寫入／排序／批次色標、382 個檔案的重複檔掃描（含空檔與只差中間位元組的大檔）、20000 個隨機算式。時間上限刻意寬鬆，只抓意外的平方級工作。

### 品質稽核

- WCAG AA 自動稽核 `ThemeTextColours_MeetWcagAA_InBothThemes`：主控台所有文字色 × 卡片／視窗／懸停底色、導覽選取、預覽底、AccentSoft 徽章、彈出視窗（約 96% 不透明，分別疊在白色與黑色桌面上計算）、強調色上的白字、便箋提醒徽章，淺色與深色都要 ≥ 4.5:1。
- 稽核抓到並修正：次要提示字 `DV.TextTertiary` 淺色 #8A919E → #687080（3.2 → 4.5:1 以上）、深色 #8C929E → #9AA0AC（4.2 → 5.1:1）；警告橘 `DV.Warning` 淺色 #D35400 → #B54700（4.2 → 5.4:1），便箋提醒徽章的白字底色同步改用 #B54700。規則試算的單位字改用已稽核的 `DV.TextSecondary`。

### 截圖

- 以 `subst S:` 指向 `%TEMP%` 沙盒重拍繁中淺色與英文深色全套（兩次走查 0 錯誤、截圖不含使用者名稱），更新 15、45–54 與其他受影響的畫面。

### 發布

- 這一輪的 `publish.ps1` 與 Phase K 合併為最後一次發布（見 Phase K），`publish\v1.1.0` 只放最終版本。

## Phase K：資源洩漏稽核、邊界測試、三語文件、`.deskvault` 檔案關聯與 winget 範本 ✅

### 記憶體與 GDI 資源稽核

- **找到並修正的洩漏**：主控台每次關閉再開都會建立新的頁面，但舊頁面的 ViewModel 以 lambda 掛在 `AppHost.SettingsChanged`、`ThemeService.ThemeChanged`、`Loc.LanguageChanged`、`ShelvesChanged`／`WorkspacesChanged`、`NativeIcons.Changed`、`CountdownEvents.Changed` 上，永遠不會被回收，而且之後每次事件都讓已關閉的頁面重查資料庫。改為 `EventSubscriptions`（訂閱時一併記下解除方式），五個頁面 ViewModel 實作 `IDisposable`，`DashboardWindow.Closed` 逐頁釋放；重複檔／大檔掃描在主控台關閉時取消。
- `QuietModeService` 的 2 秒計時器在退出時停止（`AppHost.Dispose`）。
- 逐項檢查且無需修改：`DispatcherTimer` 皆在 Tick 或關閉時停止；`FileSystemWatcher` 皆先停用再 `Dispose`；`SHGetFileInfo`／`IShellItemImageFactory` 取得的 HICON／HBITMAP 都在 `finally` 以 `DestroyIcon`／`DeleteObject` 釋放；主題筆刷與圖示 `BitmapSource` 皆 `Freeze()`；`SystemEvents.DisplaySettingsChanged` 在 `Dispose` 解除；`DropShelfWindow`、拖曳殘影與所有 Fluent 視窗在 `Closed` 解除 `ThemeChanged`；快速預覽關閉時清掉圖片與文字。
- **沙盒實測** `tools\leakcheck.ps1`（`--leakcheck N`，只在沙盒有效）：反覆開關主控台 8 頁、快速預覽（文字與圖片）、Dry Run 與授權視窗並切換深淺色，每 5 輪在完整 GC 後記錄 GDI／USER 物件、控制代碼、受控記憶體，以及已關閉的視窗與頁面 ViewModel 仍存活的數量。30 輪結果：暖機（第 5 輪）後 GDI 物件固定 89、USER 物件固定 59、控制代碼 853–863、受控記憶體 12,396–12,444 KB，已追蹤的 330 個已關閉視窗與 ViewModel 始終只有 3 個仍存活（數量不隨輪數增加，沒有累積）。
- `SourceAuditTests.DashboardPages_ReleaseTheirLongLivedSubscriptions` 防止頁面 ViewModel 再直接 `+=` 長壽命事件。

### 邊界與惡意輸入測試（`EdgeCaseTests`、`BackupTests`、`FileAssociationTests`）

- 超過 260 字元的路徑：歸檔、復原、重複檔掃描與「下一個可用檔名」都正常（目的地也超過 300 字元）。
- emoji（含 ZWJ 家庭表情）、各種符號、前置空白、方向覆寫字元的檔名：搬移與復原後檔名與內容完全一致。
- 只能用 `\?\` 建立的「結尾空白／句點」檔名：歸檔與拖放搬移可能失敗，但絕不丟例外、檔案絕不遺失。
- 新建名稱：`CON .txt`（裝置名加空白）等 Windows 不接受的名稱一律拒絕（同時修正了這個漏網情況）。
- 設定檔：非 JSON、`null`、陣列、截斷、未知列舉字串、無效日期、超大數字、10 萬層巢狀 → 一律回到預設值；合法 JSON 但值不合理（null 清單、未知列舉數字、超出範圍、無效歸檔根目錄、null 快捷鍵）→ 新增 `AppSettings.Normalize()` 逐項校正，匯入的設定檔也一樣。
- **縱深防禦**：歸檔根目錄空白時，`{ArchiveRoot}\文件` 會變成目前磁碟機根目錄下的 `\文件`；規則目的地改為必須是完整路徑（`Path.IsPathFullyQualified`），不再只靠執行前的根目錄檢查。
- `.deskvault`：真實備份在 11 個位置截斷一律拒絕；隨機翻轉 60 次位元組時，只有翻到 ZIP 中繼資料（時間戳記等）才可能通過，且此時解出的資料庫與圖片和原本逐位元相同；任何損毀都不留下暫存檔。ZIP／Deflate 讀取時可能丟出的 `ArgumentException`、`EndOfStreamException` 等一律轉成「未通過驗證」。
- 計算機與換算：emoji、全形數字、NUL、方向覆寫、`9^9^9`、超長 0x／0b、64 層括號、1 萬個空白、`NaN GB` 等全部不丟例外、不輸出非有限值，另有 2 萬筆隨機換算輸入。

### 三語文件

- `README.md`（繁中）、`README.zh-CN.md`、`README.en.md`：語言切換列、Build／Release／GPL-3.0 徽章、雙欄截圖、功能、快速開始（下載、SHA-256 驗證、快捷鍵、資料位置、移除方式）、安全設計、從原始碼建置、命令列參數、授權與贊助 QR Code。
- `CHANGELOG.md`（1.0.0 → 1.1.0）、`SECURITY.md`（支援版本、私下回報、範圍、驗證下載檔）、`CONTRIBUTING.md`（開發環境、分支與 PR、必須遵守的規則、授權）、`.github/ISSUE_TEMPLATE/`（問題回報、功能建議、安全問題導向 Security 分頁）。

### `.deskvault` 檔案關聯（設定與備份）

- 開關「關聯 .deskvault 備份檔（雙擊即可開啟還原確認）」，預設關閉；只寫入 `HKCU\Software\Classes`（`.deskvault` → `DeskVault.Backup`、圖示、`"DeskVault.exe" "%1"`），關閉時只移除自己的 ProgID，副檔名的預設值仍指向 DeskVault 時才清除；沙盒執行完全不寫登錄。開啟狀態下 exe 換了位置，下次啟動自動更新路徑。
- 命令列參數 `<檔案>.deskvault`：嚴格辨識（必須是完整路徑與 `.deskvault` 副檔名，略過選項與其值），再走與設定頁相同的完整驗證與危險確認框（標題點名檔案）；同時只允許一個還原確認。新電腦第一次啟動時先處理還原，未還原才顯示引導精靈。
- DeskVault 已在執行時，第二個執行個體經具名管道把檔案交給它：管道名稱含使用者 SID 雜湊與工作階段，雙方都用 `PipeOptions.CurrentUserOnly`，單次最多 8 KB、2 秒逾時，收到後照樣檢查路徑；監聽器登記在退出保底機制中。沙盒走查實際經由管道開出還原確認（截圖 55）。
- `FileAssociationTests` 與 `SourceAuditTests.BackupAssociation_IsPerUser_SandboxSafe_AndConfirmed` 檢查只寫 HKCU、沙盒不寫、驗證先於確認、確認先於還原。

### winget

- `packaging/winget/templates/`：版本、安裝程式（portable、x64、`deskvault` 命令、Windows 10 2004 以上）、繁中預設語系（GPL-3.0、發行者、說明、標籤、更新紀錄連結）、簡中與英文語系；`New-WingetManifest.ps1` 依版本與 Release 的 SHA-256 產生 `manifests\c\Carinoasd\DeskVault\<版本>\`，`README.md` 說明送審步驟。以假雜湊產生的清單已通過 `winget validate`。

## 多筆寫入合併為單一 SQLite 交易 ✅

CI 的壓力測試顯示，在較慢的磁碟上每筆獨立寫入約 33 ms（每筆一次磁碟同步），逐筆寫入 500 個項目要 16.6 秒；拖入 100 個檔案約卡 3 秒。

- `SqliteRepository.RunInTransaction`：同一執行緒在交易期間的所有讀寫共用一個連線與交易（讀得到交易內剛寫入的資料，例如下一個排序位置），全部成功或全部回復，`ShelvesChanged`／`ClipboardChanged`／`WorkspacesChanged` 延到提交後只發一次；巢狀呼叫加入外層交易，其他執行緒只看得到已提交的資料、寫入會等提交後再進行。原本自行開交易的方法（規則、歷史、暫存架、工作場景）改走同一機制，所以也能加入外層交易；備份與還原不允許在交易內執行。
- **儲存庫**：拖入多檔（`AddPathsToTab`／`AddPathsToTabAt`）、整批移動／複製（`PlaceItems`）、移到分頁、刪除收納盒／分頁／便箋、資料夾改名後的參照（`Relink`）、自動入盒批次（`IntakeIntoShelves`）、剪貼簿記錄與修剪、清除歷史、預設規則；批次上色與批次移除原本就是單一交易。新增收納盒、分頁、項目與待辦時「讀取下一個排序位置＋寫入」也在同一交易，修正兩個執行緒同時新增時可能拿到相同排序的競態。
- **整理引擎**：檔案搬完後，跟著檔案走的收納盒參照（改名、加入收納盒）與歷史批次一起寫入同一交易（檔案搬移期間不佔住資料庫）；寫入失敗時仍單獨保存歷史，已搬移的檔案一定可以復原。復原維持每個項目一個交易（該項目的參照與歷史一起），中途中斷也不會讓歷史誤以為檔案還在歸檔區。
- **智慧分類、版面樣式、建立收納盒**（`ShelfArrangementService`）各為單一交易。
- **App**：自動入盒的一次桌面變動（改名＋新增＋刪除）、便箋與其編輯過的待辦、規則重新排序、貼合高度與套用版面快照的所有視窗位置、建立收納盒／分頁、刪除分頁、轉為虛擬盒、加入資源回收筒／此電腦、匯入設定與規則。
- 測試：`TransactionTests`（17 項，以提交次數與通知次數驗證：500 個檔案一次提交且排序 1…500 連續、失敗全部回復且不發通知、巢狀交易、跨儲存庫、跨執行緒看不到未提交資料且寫入排在提交後、整理引擎一次提交、復原逐項提交、備份還原拒絕在交易內執行）、`SourceAuditTests.MultiRowWrites_InTheApp_AreOneTransaction`；壓力測試改為計時「拖入 500 個檔案」並確認只提交一次。

## 主控台捲動修正 ✅

- **根因**：WPF-UI 4.3 的 `NavigationViewContentPresenter` 預設已把頁面包在 `DynamicScrollViewer` 裡，8 個頁面又各自包一層 `<ScrollViewer VerticalScrollBarVisibility="Auto">`。內層拿到無限高度、永遠不會捲動，但 WPF 的 `ScrollViewer` 不論能否捲動都會把滾輪事件標成已處理，外層的 `DynamicScrollViewer` 因此收不到滾輪；頁面一旦被捲到半截（例如 BringIntoView），就無法用滾輪捲回去。
- **修正**：移除 8 個頁面（收納盒、自動歸檔、便箋與暫存架、工作場景、重複檔、大檔雷達、操作歷史、設定與備份）最外層的 `ScrollViewer`，整個內容區只剩 NavigationView 內建的那一層 `DynamicScrollViewer`（Fluent 捲軸，捲動或滑過時顯示）。版面邊距不變。
- **`WheelRouting`**（主控台視窗）：滾輪交給游標下方「由內而外第一個還能往該方向捲動」的捲動容器；不能動的內層（沒有高度上限的清單、已到底的文字框）不再吞掉滾輪，彈出式下拉選單維持自己的滾輪。
- **切換左側導覽時自動回到頁首**（`Navigated` → `ScrollToTop`）。
- **收納盒**：滾輪切分頁只掛在分頁列（`TabStrip`），項目區是獨立的捲動容器、照常上下捲動（原本即是如此，已加稽核）。**暫存架**：分頁列（檔案／剪貼簿歷史）加上同樣的滾輪切換，清單區照常捲動。
- **驗證**：沙盒走查以輸入系統相同的順序（Preview 再 Bubble）在「設定與備份」頁末段的開關上轉動滾輪，記錄頁面位移；唯一的捲動容器是 `DynamicScrollViewer`（設定頁可捲 1027 px），滾輪往下再往上，頁面位移 673 → 721 → 673，捲動當下右側顯示 Fluent 細捲軸；再切到「自動歸檔」位移為 0（從頁首開始）。收納盒頁、便箋頁、規則試算、備份區與關於區的定位走查也都正常。
- **稽核**：`SourceAuditTests.DashboardPages_ScrollInOneContainer_AndTheWheelIsNeverSwallowed`：頁面內容不得包在任何捲動容器裡、不得關閉 NavigationView 的捲動、頁內捲動元件必須有高度上限；主控台必須掛上滾輪轉送與切頁回頁首；收納盒與暫存架的滾輪處理只能在分頁列上。

## 收納盒拖曳絲滑度（實機回饋）✅

- **拖曳時不再一格一格跳**：原本拖曳中每次滑鼠移動都把 `GridSnap` 傳給 `SnapCalculator.SnapMove`，150% 縮放時網格是 12 px，盒子每移動 12 px 才跳一格。新增 Core 的 `MoveGesture`：拖曳中盒子 1:1 逐像素跟著游標，只保留靠近螢幕邊緣與鄰近盒子的磁吸；放開滑鼠時（或拖曳中失去滑鼠擷取時）若開啟網格才把最終位置對齊 8 px 網格（磁吸範圍內仍以磁吸為準）再存檔；單純點一下標題列不會移動。
- **純移動不再每像素重排 Z-Order**：`DesktopLayerHelper.HandleMessage` 原本的條件 `(flags & SWP_NOZORDER) == 0 || hwndInsertAfter != HWND_BOTTOM` 讓帶 `SWP_NOZORDER` 的純移動也被改寫成移到最底層，拖曳時每個像素都重排一次 Z-Order。改為 `DesktopZOrder.ShouldPinToBottom`：只有真的要改 Z-Order（沒有 `SWP_NOZORDER`）且目標不是 `HWND_BOTTOM` 時才改寫；啟用、點擊、其他程式把它拉到前面時照樣壓回最底層。
- **只移動、不改大小**：新增 `DesktopLayerHelper.MoveWindow(hwnd, x, y)`（`SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE`），拖曳一律用它，不再每次帶寬高觸發透明分層視窗重繪；跨不同 DPI 的螢幕時也不再和 WPF 自己的縮放互相拉扯。
- **折疊成細條時拖曳也走快取**：拖曳中不再呼叫 `VisibleBounds()`（折疊時它會查詢螢幕 DPI），只用拖曳開始時量好的 `_gestureScale`、其他盒子與工作區；高頻率滑鼠（500～1000 Hz）重複回報同一座標時不動作，只有位置真的改變才 `MoveWindow`。
- **拉邊框縮放也一樣**：新增 Core 的 `ResizeGesture`，拖動中被拉動的邊 1:1 逐像素跟著游標，只保留靠邊與鄰近盒子的磁吸和最小尺寸（180 × 120 DIP），放開滑鼠（或失去滑鼠擷取）時若開啟網格才把被拉動的邊對齊 8 px 網格再存檔；單純點一下邊框不改大小，同一座標重複回報不重設大小。
- 測試：`DragTests`（縮放：30 次 1 px 拉動得到 30 個逐像素寬度、對照舊做法只落在 12 px 間隔、角落兩邊同時移動、磁吸到鄰近盒子與螢幕邊緣、最小寬度、放開時被拉動的邊對齊網格、單純點擊不變；移動：150% 縮放下 30 次 1 px 移動得到 30 個逐像素位置)、對照舊做法只剩少數幾個 12 px 間隔的位置；同一座標重複回報不移動；磁吸到鄰近盒子與螢幕邊緣；放開時對齊網格、關閉網格時維持原位、單純點擊不移動；8 種 `WINDOWPOS` 組合的 Z-Order 判斷），並擴充 `SourceAuditTests.ShelfBoxes_StaySmooth_WhileDrawingDraggingAndMoving`。

---

# 1.2：DeskDock 浮動 Dock、DWM 即時預覽、資料夾堆疊、全螢幕啟動台

> 規格來源：v1.2 DeskDock 規格書（開發用，未收錄於 repo）。分支 `feat/v1.2-deskdock`，每個 Phase 皆 `dotnet build` 0 警告 0 錯誤＋`dotnet test` 全過後才 commit。

## Phase 1：Core 模型、SQLite Schema v5 無損遷移與波浪數學引擎 ✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **599 / 599 通過**（新增 35 項）。

> 規格寫「Schema v4」，但 1.1.0 已經用掉 v4（便箋色條、到期提醒天數、歷史檔案大小），所以 Dock 的表是 **v5**。

### SQLite Schema v5（`SchemaMigrations.CurrentVersion = 5`）

- 新表 `dock_items`（`kind`：釘選程式／資料夾堆疊／收納盒分頁堆疊、`path`、`tab_id`、`alias`、`run_as_admin`、`sort_order`、`added_at`），只新增、不動任何舊資料；升級前照舊自動另存 `backups\deskvault-v4-*.db`。
- `SqliteRepository`：`GetDockItems`、`InsertDockItem`（可指定插入位置，同區段後面的項目同一個交易內往後挪）、`UpdateDockItem`、`DeleteDockItem`、`ReorderDockItems`（單一交易）、`IsPinnedToDock`、`EnsureDefaultDockItems`（預設堆疊只播種一次，與「已播種」標記同一交易，使用者刪掉後不會再冒出來）、`DockChanged` 事件（交易內延到提交後只發一次；還原備份後也會通知）。`.deskvault` 備份與還原自動帶上 `dock_items`。
- `AppSettings`：`DockEnabled`（**預設關閉**：1.1.0 升級者的設定檔沒有這個欄位，因此維持關閉；新安裝由引導精靈選擇）、樣式、停靠邊、顯示模式、多螢幕、圖示大小 36–64、放大倍率 1.0–1.7、膠囊不透明度 0.4–1.0、六個內建圖示開關、顯示執行中程式、`HotkeyLaunchpad = "Alt+L"`；`Normalize()` 校正損毀值（未知列舉、超出範圍、NaN、null 快捷鍵）。

### 新增 Core 模組（`src/DeskVault.Core/Dock/`）

- `DockMagnification`：半週期餘弦衰減（指標正下方最大、到半徑處斜率為零回到 1×，無折點）；`Layout` 以呼叫端提供的 `Span` 計算每格縮放與位置（**每幀零配置**，測試以 `GC.GetAllocatedBytesForCurrentThread` 驗證）；指標下的圖示中心永遠留在指標下（整列圍繞它展開，不會追著滑鼠跑）；分隔線不放大；`MaxLength`／`FitIconSize`（圖示太多時自動縮小，最大放大時也不超出螢幕）；`ClampStart`；`Approach`（指數平滑，60／120／144 FPS 手感一致）。
- `DockGeometry`：底／左／右三邊的視窗、膠囊、2 px 感應條位置（實體像素與 DIP、高 DPI），上方預留 135 DIP 透明空間、距邊 8 DIP；自動隱藏判斷用的「保留區」只算膠囊，不含透明頭頂空間。
- `DockAutoHidePolicy`：免打擾一律隱藏；使用者正在操作（指標在 Dock／預覽／堆疊上、選單開著、拖曳中）或邊緣喚出時一律顯示；永遠顯示／永遠自動隱藏／智慧隱藏（一般視窗實際重疊膠囊或同螢幕最大化才隱藏，忽略 8 px 隱形縮放邊框，最小化不算，其他螢幕的最大化不算）。
- `DockModel`：釘選項目依序在前、執行中程式依 `ExePath` 合併同程式多視窗、重複釘選去重、捷徑解析到目標 exe、未釘選的執行中圖示保留上一次的位置；左鍵行為（啟動／聚焦／最小化／輪流切換）、下一個視窗、重新排序、放下位置、拖出超過 60 DIP 取消釘選、可釘選的類型。另有 `DockBadge`（99+）、`DockStack`（前 24 個非隱藏項目，新到舊）、`DockCalendar`（「11月」／「NOV」與到午夜的時間）。

### 新增測試（`DockTests.cs`）

放大曲線單調性、對稱性、邊緣平滑、關閉／無效值、靜止排列、指標錨定、整列對稱展開、掃過整列無跳動、分隔線不放大、零配置、最大長度與自動縮小、夾限、跨幀率一致；三邊幾何與高 DPI、長度夾限、保留區；智慧隱藏（重疊、最大化、最小化、其他螢幕、隱形邊框）、各模式、免打擾優先；合併去重與排序、保留位置、點擊行為、輪流切換、重新排序與拖出；徽章、堆疊、日曆；**1.1.0（v4）資料庫升級到 v5 全部資料保留且 Dock 預設關閉**、項目增刪改排序與通知、預設堆疊只播種一次且單一交易、備份還原帶上 Dock、損毀設定校正。

## Phase 2：Win32 層（DWM 縮圖、視窗生命週期監聽、穿透點擊）✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **604 / 604 通過**。

### 新增檔案（`src/DeskVault.Win32/`）

- `DwmThumbnailHelper.cs`（`DwmThumbnail`）：封裝 `DwmRegisterThumbnail`／`DwmQueryThumbnailSourceSize`／`DwmUpdateThumbnailProperties`／`DwmUnregisterThumbnail`。每個縮圖在註冊當下就登記到 `ExitResources`，`Dispose` 或任何退出路徑（含看門狗）都只釋放一次；`LiveCount` 供沙盒洩漏檢查。縮圖等比例置中（`DockPreviewLayout.Fit`）。目的視窗必須是非分層視窗（DWM 不會把縮圖畫進 `AllowsTransparency="True"` 的分層視窗）。
- `WindowLifecycleWatcher.cs`：四組 `SetWinEventHook(…, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS)`——前景變更、最小化開始／結束、`EVENT_OBJECT_DESTROY/SHOW/HIDE`、`EVENT_OBJECT_LOCATIONCHANGE/NAMECHANGE`；只看整個視窗（`OBJID_WINDOW`、`CHILDID_SELF`，顯示／隱藏／改名與移動只看頂層視窗），一段時間內的變化合併成一次 `Changed(WindowChangeKinds)`，在建立它的 UI 執行緒上觸發。不載入任何東西到其他程序；登記到 `ExitResources`。
- `DockHitTestHelper.cs`：`WM_NCHITTEST` 對膠囊與圖示以外的透明頭頂空間回傳 `HTTRANSPARENT (-1)`（座標以有號 16 位元解讀，左側／上方螢幕的負座標正確）；`GentleClose` 以 `PostMessage(WM_CLOSE)` 請視窗自行關閉（跟按它自己的 × 一樣，絕不結束程序）；`Activate`（最小化先還原再帶到前景）、`Minimize`（`ShowWindowAsync`，無回應的程式不會卡住 Dock）。
- `src/DeskVault.Core/Dock/DockPreviewLayout.cs`：預覽卡片寬度（依螢幕寬度自動縮小）、整列寬度、彈窗在圖示正上方置中且不超出螢幕。

> 關於穿透：`HTTRANSPARENT` 只會把滑鼠訊息轉給同一個執行緒底下的視窗；Dock 是 `AllowsTransparency="True"` 的分層視窗，Windows 對 alpha 為 0 的像素本來就會讓點擊直接穿透到其他程式。兩者並用：透明像素由系統穿透，其餘非實體區域（淡陰影等）由 `WM_NCHITTEST` 明確標成透明。

### 稽核

- `SourceAuditTests.NativeHooksAndListeners_AreReleasedOnEveryExitPath`：安裝 Hook 的檔案由 3 個變成 4 個，全部配對解除並登記 `ExitResources`；`NoInjection_OnlyLowLevelAndOutOfContextHooks` 涵蓋新 Hook。
- `DockWin32AuditTests`（5 項）：DWM 縮圖只能透過封裝註冊且必定登記退出清單；生命週期 Hook 全部為 out-of-context＋跳過自己的程序、去抖、退出解除；**整個產品不得呼叫 `SHAppBarMessage`／`ABM_SETSTATE`／`FindWindow("Shell_TrayWnd")`／`TerminateProcess`／`Process.Kill`**，`Shell_TrayWnd` 只能出現在既有的兩個「排除工作列」比對清單裡；關閉視窗只用 `WM_CLOSE`；`HTTRANSPARENT` 與負座標；預覽卡片等比例與螢幕夾限。

## Phase 3：`DockWindow` 本體（玻璃膠囊、波浪放大、動態日曆、拖放、智慧自動隱藏）✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **608 / 608 通過**；沙盒煙霧測試（`tools/smoke.ps1 -Fresh -ExtraArgs --demo,--only,…dock_*`）截圖確認淺色經典玻璃、深邃暗黑玻璃、深色極簡平貼、左側停靠與波浪放大皆正確渲染，結束碼 0。

### 新增檔案

- `Views/DockWindow.cs`：`AllowsTransparency="True"`、`Topmost`、不搶焦點（`WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`）的工具視窗。膠囊靠螢幕邊繪製（圓角 18、距邊 8 DIP、1 px 頂部微光漸層邊框），上方預留至少 135 DIP 透明空間給放大圖示與氣泡標籤；`WM_NCHITTEST` 只把膠囊（以及指標在 Dock 上時的放大區）視為實體，其餘回傳 `HTTRANSPARENT`。
  - **波浪放大**：`MouseMove` 只算一次目標排列（`DockMagnification.Layout` 寫進預先配置的陣列），`CompositionTarget.Rendering` 以指數平滑逐幀逼近，只改 `ScaleTransform`／`TranslateTransform` 與膠囊長度；收斂後立即退訂。逐幀程式碼不建立任何物件、不呼叫任何 Win32、沒有任何 `Effect`（稽核測試鎖定；WPF 相依屬性指派本身的裝箱除外）。滑過圖示之間的空隙不會「掉出」Dock：指標在 Dock 上時放大區會鋪一層 alpha=1 的感應底。
  - 底／左／右三邊；三種樣式（經典玻璃隨深淺主題、深邃暗黑玻璃、極簡平貼）；圖示太多時自動縮小，最大放大時也不超出螢幕。
  - 懸停膠囊氣泡標籤（名稱改變時才重新量測）、啟動時的彈跳動畫、執行中小圓點（目前前景視窗的圓點加寬為小橫條）、右上角紅色數字徽章。
  - 拖放：外部 `.exe/.lnk/.url/.bat/.cmd/.ps1/.msc/.rdp`／資料夾拖進中段立即釘選（顯示插入位置），資料夾拖到右段變成資料夾堆疊；Dock 內拖曳重新排序（寫入 SQLite）；拖出 Dock 超過 60 DIP 放開即取消釘選（附撤銷通知）；把檔案拖到程式圖示上直接帶參數開啟；拖到 Dock 資源回收筒走既有的 `RecycleDropGuard`＋撤銷通知流程。
  - 滑出／收回：內容以 180 ms 緩動滑向螢幕邊後隱藏視窗（不移到螢幕外，所以不會跑到相鄰螢幕）。
- `Views/DockIcons.cs`：純向量內建圖示——火箭啟動台、動態日曆（紅色色條顯示「11月」／「NOV」、中央粗體日期）、搜尋、收納盒分頁堆疊；畫在 64×64 再放進 Viewbox，放大不糊。
- `Views/DockEdgeTrigger.cs`：只和 Dock 一樣長的 2 px 透明感應條（邊緣其他部分留給 Windows 工作列自己的自動隱藏），停留 120 ms 或拖檔進入即滑出 Dock；路過會短暫讓開，不擋點擊；沒有全域滑鼠 Hook。
- `Services/DockService.cs`：Dock 開關（**預設關閉**；引導精靈完成前不啟動）、預設堆疊播種（收納盒「暫存收件匣」分頁、下載、桌面歸檔）、`WindowLifecycleWatcher` 事件去抖後重建圖示（釘選＋執行中合併、捷徑解析快取）、智慧自動隱藏判斷（`DockAutoHidePolicy`）、全螢幕免打擾時 Dock 與感應條完全靜默、多螢幕（僅主螢幕／跟隨滑鼠：每個螢幕一條感應條，在哪個螢幕碰邊 Dock 就移過去）、跨午夜更新日曆、徽章（即將到期提醒＋背景整理建議的檔案數）、左鍵（啟動並彈跳／聚焦還原／已在前景則最小化／多視窗輪流切換）、中鍵開新實例、右鍵選單（開啟或新視窗、以系統管理員執行、總是以系統管理員執行、釘選／取消釘選、開啟檔案所在位置、關閉全部視窗〔`WM_CLOSE`〕、堆疊與資源回收筒〔確認後清空〕、Dock 設定、關閉 Dock）。
- `Services/DockTheme.cs`：Dock、氣泡、徽章、日曆、啟動台、預覽卡的深／淺色調色盤。
- `Services/DockDemoSteps.cs`：沙盒走查步驟；**截圖用虛擬的執行中視窗**，絕不列出拍攝電腦上真正開著的程式或視窗標題。
- 其他：`AppHost` 啟動／退出 Dock；`BackgroundTidyService.PendingCount`；`DiagnosticsCapture` 為 Dock 畫上桌布漸層底；`EnsureDefaultDockItems` 改為各區段為空時才播種。三語字典新增 17 個 `S.Dock.*`。

### 新增測試（`DockAppAuditTests`，4 項）

Dock 全部文字／底色組合在三種樣式與深淺色、黑白桌布上都 ≥ 4.5:1；預覽視窗配色必須不透明；穿透點擊與 135 DIP 頭頂空間；動畫只在移動時訂閱、逐幀程式碼不得 `new`／LINQ／Win32 查詢、整個 Dock 不得使用陰影或模糊特效；啟動、免打擾、退出與沙盒截圖保護的接線。

## Phase 4：DWM 即時視窗預覽（`DockPreviewWindow`）＋ 資料夾堆疊彈窗（`DockStackPopup`）✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **612 / 612 通過**；沙盒截圖確認堆疊彈窗與預覽窗框架；沙盒實測 DWM 縮圖（以 DeskVault 自己的收納盒視窗為來源）成功註冊進非分層預覽窗，收起後 `DwmThumbnail.LiveCount` 立即歸零（日誌：`dwmcheck: registered 1, live 1` → `after dismiss live 0`）。

### 新增檔案

- `Views/DockPreviewWindow.cs`：**非分層視窗**（`AllowsTransparency="False"`、`WindowStyle="None"`、`WindowChrome` 的 `GlassFrameThickness="0"`），不透明深／淺實底＋細邊框，Windows 11 由 DWM 圓角（`DWMWA_WINDOW_CORNER_PREFERENCE`，Windows 10 自動忽略為直角）。同程式每個視窗一張卡片（標題、右上角 `×`、DWM 活體縮圖，等比例置中）；卡片寬度依螢幕寬度自動縮小；最小化的視窗沒有活體內容，改顯示程式圖示。點卡片還原並聚焦該視窗後收起；`×` 以 `WM_CLOSE` 請該視窗自行關閉並移除卡片。底部 Dock 顯示在圖示正上方，左／右 Dock 顯示在旁邊，皆夾在工作區內。換程式、收起、關閉、退出時全部 `DwmUnregisterThumbnail`（另有 `ExitResources` 保底）。
- `Views/DockStackPopup.cs`：在堆疊圖示正上方以 160 ms 緩動升起的高不透明度圓角卡片（沿用 `Popup.*` 調色盤），4 欄格狀列出資料夾最新 24 個非隱藏項目（收納盒分頁堆疊則列出該分頁的項目）；點擊開啟、`Space` 呼叫既有 `QuickPreviewWindow`、方向鍵／`Enter`／`Esc`、右上角一鍵開資料夾；失去焦點即收起（快速預覽開著時除外）；空資料夾顯示提示。
- `Services/DockPopups.cs`（`DockPopupController`）：懸停執行中程式 260 ms 彈出預覽；預覽已開時移到另一個執行中程式立即切換；指標離開 Dock 與預覽 350 ms 後收起並釋放全部縮圖；點擊或右鍵 Dock 圖示時預覽讓開；預覽或堆疊開著時 Dock 不會自動隱藏（`ExtraEngagement`）；Dock 關閉時一併關閉。
- `Win32/WindowTheme.TryRoundCorners`；`Core/Dock/DockStack.MoveInGrid`（堆疊格狀方向鍵）。
- 沙盒走查新增 `dock_stack`、`dock_preview`、`dock_preview_close`、`dock_dwmcheck`；三語新增 `S.Dock.StackEmpty`。

### 新增測試（`DockPopupTests`，4 項）

預覽窗必須非分層（不得 `AllowsTransparency = true`、不得動畫 `Opacity`）、只有預覽窗會註冊 DWM 縮圖；縮圖在收起、關閉、切換、移除卡片時都釋放，260／350 ms 延遲、Dock 關閉時全部關閉；堆疊前 24 項、`Space` 快速預覽；格狀方向鍵（含最後一列較短）。

## Phase 5：全螢幕啟動台（`LaunchpadWindow`）＋ 主控台「浮動 Dock」設定頁 ✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **618 / 618 通過**（含三語完整性、ASCII `\uXXXX` 圖示與對比度稽核）；沙盒截圖確認啟動台（輸入 `wx` 以拼音首字母命中「微信」、分類膠囊）、主控台「浮動 Dock」頁與引導精靈的 Dock 開關。

### 新增檔案

- `Core/Dock/LaunchpadCatalog.cs`：啟動台目錄＝全部收納盒項目（依收納盒、分頁、項目順序；虛擬項目除外）＋釘選在 Dock 的程式，同一路徑只出現一次並合併所屬分頁；分類膠囊＝分頁名稱；篩選沿用極速搜尋的 `SearchMatcher`（全拼、首字母、子字串、模糊），別名命中時略高於名稱命中。
- `Views/LaunchpadWindow.cs`：在滑鼠所在螢幕展開的半透明磨砂全螢幕覆蓋層（`Topmost`，深／淺主題，淡入 140 ms、淡出 100 ms）。頂部居中圓角搜尋列一開啟即取得焦點，直接打字即過濾；下方是「全部」＋各分頁膠囊（`Tab`／`Shift+Tab` 切換）；中央 64 px 大圖示網格，方向鍵選擇、`Enter` 開啟、`Space` 呼叫 `QuickPreviewWindow`；點圖示開啟後自動關閉，點背景空白處或 `Esc`（搜尋列有字時先清空）立即淡出；失去焦點也會關閉（快速預覽開著時除外）。開啟時 Dock 保持在它上方，仍可直接點擊。
- `Views/Pages/DockPage.xaml(.cs)`、`ViewModels/Dashboard/DockPageViewModel.cs`：主控台左側導覽「桌面收納盒」正下方新增「浮動 Dock」頁——頁首主開關、搭配 Windows「自動隱藏工作列」的提示卡（一鍵開啟 `ms-settings:taskbar`）、三張純 XAML 向量樣式選擇卡（`Themes/Wireframes.xaml` 新增 `WF.Dock.Glass/DeepDark/Flat`）、停靠邊緣／顯示模式／多螢幕、圖示大小 36–64 px／波浪放大 1.0×（關閉）–1.7×／膠囊不透明度滑桿（即時生效）、七個內建圖示開關、資料夾堆疊清單（加入資料夾、加入收納盒分頁、上移、下移、移除）。依使用者介面通則，不加多餘的副標題與說明小字。
- `Alt+L`：`HotkeyKind.Launchpad`，**只在浮動 Dock 開啟時註冊**——從 1.1 升級的使用者不會無預警被搶走其他程式的 `Alt+L`；Dock 開關時自動重新註冊。設定頁「全域快捷鍵」可自訂；系統托盤選單新增「啟動台」與「浮動 Dock」開關；Dock 的火箭圖示開啟啟動台。
- 引導精靈第 3 步新增「開啟浮動 Dock 與全螢幕啟動台」開關（新安裝預設開啟）；升級使用者的設定沒有這個欄位，維持關閉。
- 三語字典新增 42 個鍵（`S.Nav.Dock`、`S.Dock.*`、`S.Launchpad.*`、`S.Tray.Launchpad`、`S.Tray.Dock`、`S.Set.HotkeyLaunchpad`、`S.Onb.EnableDock`），三份字典各 689 個鍵完全一致。

### 沙盒發現並修正

- **啟動台誤觸全螢幕免打擾**：DeskVault 自己的全螢幕覆蓋層讓 Windows 回報「忙碌」（`QUNS_BUSY`），開啟期間 Dock、邊緣感應條與通知都被收起（沙盒日誌 `Quiet mode: FullScreen`）。`QuietModeService` 改為啟動台開著或前景是 DeskVault 自己的視窗時不採計此狀態（新增 `FullScreenDetector.ForegroundIsOwnProcess`）；重跑後不再出現。
- **有別名的項目在任何搜尋都會命中**：別名分數為 0 時也被加了 2 分；改為只有真的命中才加分（測試抓到）。

### 新增測試（`LaunchpadTests`，6 項）

目錄順序、去重與分類合併、虛擬項目與堆疊排除、釘選程式加入；分類篩選、拼音首字母／全拼／別名搜尋、無結果；名稱取法；啟動台的螢幕、淡入、焦點、`Esc`／`Space`、背景點擊、不觸發免打擾、Dock 在上方；`Alt+L` 只在 Dock 開啟時註冊、托盤與設定頁；Dock 頁位置與每個設定、樣式示意圖、引導精靈開關、`AppSettings.DockEnabled` 預設為關閉。稽核 `DashboardPages_ScrollInOneContainer…` 的頁面數由 8 更新為 9。

## Phase 6：安全與資源自審、獨立審查、截圖、版本 1.2.0 與 Release 打包 ✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **625 / 625 通過**；`publish.ps1 -Output publish\v1.2.0`（Release 建置 → 全部測試 → 自封裝單一 exe）成功：`publish\v1.2.0\DeskVault.exe`（68.1 MB）、`SHA256SUMS.txt`（`174461D876430CDEB41C95EDDBC2D1A878D159C970387606C7F15474B944F78A`）；以前一版打包的 exe（差異僅在截圖用的 `WindowSnapshot` 加上「只限自己程序」檢查）在沙盒走查 Dock、堆疊、啟動台與 DWM 實測皆正常。

### 自審（效能與資源）

- **移除系統層級的高頻事件**：`EVENT_OBJECT_LOCATIONCHANGE` 連游標每次移動都會觸發，`NAMECHANGE` 也很頻繁；`WindowLifecycleWatcher` 改用 `EVENT_SYSTEM_MOVESIZEEND`，隱藏／銷毀／最小化只理會 Dock 目前顯示的視窗（`Track`），顯示只理會一般的無擁有者頂層視窗。智慧自動隱藏改為每 400 ms 對前景視窗做三個唯讀查詢，只有「是否蓋住 Dock」改變時才重讀完整視窗清單。
- **視窗事件不再讀 SQLite**：釘選項目、分頁名稱與徽章數只在 `DockChanged`／`ShelvesChanged`／提醒變更時重讀。
- **Dock 的視窗、感應條、計時器與波浪動畫登記到 `ExitResources`**（退出清單可能在看門狗執行緒執行，因此交給 UI 執行緒處理）。
- 右鍵選單加上前景擁有者（Dock 永不搶焦點，否則選單點別處不會關閉）；圖示清單在指標下重建時波浪不會縮回；指標移入時更新資源回收筒空／滿圖示。
- **沙盒資源洩漏檢查**（`tools\leakcheck.ps1`，`LeakProbe` 每輪新增：Dock 關閉再開啟、以 DeskVault 自己的視窗開啟 DWM 即時預覽再收起、啟動台、堆疊彈窗；日誌多記錄存活的 DWM 縮圖數與退出清單項目數）：30 輪結果 GDI 物件固定 113、USER 物件 77–79、控制代碼 895–908、受控記憶體約 12.6 MB、已關閉物件存活數固定 3、**DWM 縮圖 0、退出清單固定 5 項**（30 次開關 Dock 沒有累積）。下面的審查修正之後重跑：10 輪時 DWM 縮圖 0、退出清單固定 5、存活數固定 4，控制代碼 838 → 910 → 950；接著的 30 輪重跑被中斷，修正後的控制代碼是否已經穩定尚未確認。

### 獨立審查（只給程式碼、不給結論的審查代理）

| # | 發現 | 處理 |
|---|---|---|
| 1 | 自動隱藏模式下用過預覽、堆疊、選單或拖曳後，邊緣喚出的 Dock 不會再收起 | 互動結束時（`EngagementEnded`）指標不在 Dock 上就重新計時，時間到即可收起 |
| 2 | 工作列移動、縮放或切換自動隱藏（`SPI_SETWORKAREA`）後，Dock 與感應條停在舊位置 | Dock 視窗攔 `WM_SETTINGCHANGE`／`SPI_SETWORKAREA`，以新的工作區重新定位並重建感應條 |
| 3 | DeskVault 自己的視窗在前景時（Hook 跳過自己的程序），點程式圖示會誤把它最小化 | 點擊當下以 `GetForegroundWindow()` 判斷；DeskVault 自己取得／失去焦點時也重新整理執行中圓點 |
| 4 | 啟動台搜尋框打不出空白、左右鍵移不動游標 | 只有搜尋框為空或正在用方向鍵選圖示時才攔截 `Space`／左右鍵（比照 `Alt+Q`） |
| 5 | 排序與插入位置以畫面上的圖示計算，卻套用到資料庫整段（含看不到的列） | 以畫面上的圖示換算儲存位置；刪除收納盒／分頁時一併移除指向它的分頁堆疊；「釘選到 Dock」不重複 |
| 6 | 混合 DPI 多螢幕：WPF 套用 Windows 建議矩形後與 Dock 自己的位置打架（推測） | Dock、感應條、啟動台在 `WM_DPICHANGED` 後重新套用自己的位置 |
| — | 重建圖示時沒有清掉按下的索引，可能越界 | 重建時清除並加上界限檢查 |

沙盒截圖時另外發現並修正：`Relayout`（換螢幕、改設定）把指標位置重設後沒有收起名稱氣泡，滑鼠離開時又因「位置沒變」提早返回，氣泡會卡在畫面上；改為離開時一律收起，重新排版時氣泡跟著指標下的圖示。

### 截圖（`docs/screenshots/57`–`63`）

- 淺色經典玻璃＋波浪放大、深邃暗黑玻璃、資料夾堆疊、全螢幕啟動台、主控台「浮動 Dock」頁（淺／深）、左側停靠＋深色極簡平貼。
- 在 `%TEMP%\DeskVault_Shots` 沙盒以 `subst` 對應成磁碟機代號拍攝，畫面與路徑不含使用者名稱；執行中程式是沙盒專用的虛擬視窗（`DockService.DemoWindows`），不會出現拍攝電腦上真正開著的程式。沙盒截圖模式下 Dock 忽略真實滑鼠（`DockWindow.StagedOnly`）。
- `DiagnosticsCapture.CaptureComposite`：把 DeskVault 自己的桌面視窗依實際位置疊在桌布漸層上。WPF 的 `VisualBrush` 擷取拿到的是 Dock 波浪的舊縮放值（元素邊界與真實畫面都已放大），所以 Dock 改用 `PrintWindow(PW_RENDERFULLCONTENT)` 取得 Windows 實際合成的像素（`Win32/WindowSnapshot.cs`，只擷取 DeskVault 自己的那一個視窗，絕非螢幕擷取）；擷取前暫時把 Dock 底色設成同一張合成底圖的裁切，接縫完全吻合。

### 版本與文件

- `Directory.Build.props` 版本 1.2.0；`CHANGELOG.md` 新增 1.2.0；三語 README 新增截圖、功能、`Alt+L` 與「不動 Windows 工作列」的安全說明；`SECURITY.md` 支援版本與範圍加入 1.2／浮動 Dock。

### 新增測試

`DockResourceAuditTests`（6 項：退出清單、視窗事件不讀 SQLite、輕量的智慧隱藏、選單擁有者、截圖像素只取 DeskVault 自己的視窗且僅限沙盒、洩漏檢查涵蓋 Dock、審查發現逐項鎖定）、`DockStorageTests.TabStacks_GoWithTheirTab_OrBox`，並更新 Win32 稽核（不得訂閱 `LOCATIONCHANGE`／`NAMECHANGE`）與啟動台按鍵測試。

## PR #2 審查回饋修正 ✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **633 / 633 通過**；30 輪沙盒資源洩漏檢查完整跑完；`publish.ps1 -Output publish\v1.2.0` 成功（`SHA256SUMS.txt`：`6BC20DC5AFCC320822E415CEEE892A738F286386946DD8A017EBE38A9AFB851B`）。

| # | 問題（實機操作會遇到） | 修正 |
|---|---|---|
| 1 | Dock 剛啟動、滑鼠還沒滑過時，上方放大區的感應底（alpha 1）預設是可見的，`IsSolidAt` 把它當成實心，吃掉 Dock 上方的點擊 | `_hoverBand` 初始化為 `Collapsed`；`ResetToRest()` 在指標不在 Dock 上時維持 `Collapsed` |
| 2 | 開機時 `Dock.Start()` 先建圖示，之後才設 `LaunchpadAvailable = true` 且沒有重整，火箭圖示缺席 | 移除過渡旗標；`Dock.LaunchpadRequested` 改在 `Dock.Start()` 之前綁定。以發行版 exe 在沙盒以「Dock 已開啟」重新啟動，第一次畫出的圖示就有火箭 |
| 3 | 預覽窗與堆疊彈窗以 `Hide()`／`Show()` 重用，`SetWindowPos` 帶寬高會讓 WPF 把 `SizeToContent` 變成 `Manual`，下次內容變多時被舊尺寸裁切 | 每次 `ShowFor`（與 `RemoveCard`）後重設 `SizeToContent`、`Measure(∞)` 依內容的 `DesiredSize` 計算新寬高再定位；關掉卡片後重新置中並更新剩餘縮圖位置；只在卡片之間留 `Gap`（最後一張不加）；`OnDpiChanged` 時重新量測、定位，並以視窗實際 DPI 更新縮圖矩形。沙盒走查：先開 1 張預覽再開 2 張、先開空堆疊再開 8 個項目的堆疊，第二次都完整顯示 |
| 4 | 還原 `.deskvault` 後，開著的 Dock 要等下一次變動才反映還原的釘選與堆疊 | `DockService.ReloadAfterRestore()`（清掉捷徑目標與排序快取，`ReloadData(); Refresh();`），由 `AppHost.ReloadAfterRestore` 呼叫；資料庫還原本身也會發出 `DockChanged` |
| 5 | repo 根目錄的 v1.2 開發規格檔含本機路徑與內部開發提示詞 | 自 repo 移除（`PROGRESS.md` 改為只寫「v1.2 DeskDock 規格書，未收錄於 repo」） |

- **30 輪沙盒資源洩漏檢查**（修正後完整跑完）：GDI 物件固定 113、USER 物件 77–79、控制代碼 898–905（暖機後不再上升）、受控記憶體 12,643–12,764 KB、已關閉的視窗與 ViewModel 存活數固定 3 / 510、DWM 縮圖 0、退出清單固定 5 項。先前 10 輪時的 950 是暖機期間的波動，30 輪內沒有累積。
- **新增測試**：`DockFieldFixTests`（8 項）：感應底初始與靜止時收起、火箭圖示在第一次就出現、重用彈窗每次重新量測（兩個視窗）與定位不用舊尺寸、關卡片後重新置中、卡片間距、DPI 變更、還原後重讀 Dock、repo 根目錄不含開發規格。
- 沙盒走查新增 `dock_stack_small`、`dock_preview_one`（先小後大的重用檢查）。

---

## Phase 7：1.2 加值 — 確認視窗修正、紅色危險按鈕、回收筒同步與核心模組 ✅

> 規格來源：1.2 加值規格書（扇形堆疊、神燈下收、頂部狀態列、天氣），未收錄於 repo。

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **691 / 691 通過**。

### 修正（實機回報）

| # | 問題 | 修正 |
|---|---|---|
| 1 | 「清空資源回收筒」確認視窗的紅色按鈕是亮紅底黑字 | 新樣式 `DV.DangerButton`：Secondary 外觀＋`DV.DangerFill`（一般／懸停／按下）底色與邊框＋白字 `DV.OnDanger`；`InputDialog.Confirm(danger: true)` 與重複檔「送進資源回收桶」按鈕改用此樣式。淺色 `#C42B1C`／`#B02518`／`#961E14`、深色 `#C42B1C`／`#D13438`／`#A4262C`；白字對比 5.66／6.72／8.43 與 5.66／4.93／7.26 : 1（皆 ≥ 4.5） |
| 2 | 按鈕下方多一大塊空白 | FluentWindow 自帶的最小高度卡住 `SizeToContent="Height"`：`InputDialog`、`CountdownEditDialog`、`UpdateDialog` 設 `MinHeight="0"`，InputDialog 底邊距 20 DIP。其餘 FluentWindow 都是可調整大小的固定尺寸清單視窗，不受影響 |
| 3 | 從收納盒清空回收筒後，Dock 的回收筒圖示仍是滿的（反之亦然） | `ShelfCommands.RecycleBinChanged()` 同時重整收納盒圖塊與 Dock；清空、拖進回收筒、收納盒送回收都會呼叫。Dock 回收筒右鍵「清空」在回收筒已空時停用 |
| 4 | 上一輪審查表寫出被移除規格檔的檔名，`RepositoryRoot_HoldsNoDevelopmentSpec` 在 CI 失敗 | 改寫為「v1.2 開發規格檔」 |

### 新設定（`AppSettings`，舊設定檔自動補預設值）

`DockStackStyle`（Auto／Fan／Grid，預設 Auto）、`DockMinimizeEffect`（Genie／Scale／None，預設 Genie）、`DockShowMinimized`（預設開）、`TopBarEnabled`（預設**關**）、`TopBarVisibility`（AlwaysShow／AutoHide／HideWhenMaximized）、`TopBarAllMonitors`、`TopBarShowNetwork`／`System`／`Shortcuts`／`Clock`、`DockShowWeather`（預設**關**）、`DockWeatherCity`、`DockWeatherUseFahrenheit`，以及城市查到的座標快取（`DockWeatherLatitude`／`Longitude`／`ResolvedName`／`ResolvedFor`）。`Normalize()` 修正無效列舉、清理城市名稱、座標不合法時清空。

### 新增 Core 模組（純運算，無 I/O）

- `Core/Dock/DockFanLayout.cs`：扇形堆疊弧線（最多 8 項、48 px 圖示、0°～±10° 傾斜、拋物線外彎、名稱膠囊放在較寬的一側、螢幕太矮時縮小間距、放不下回報 `Fits = false` 改用格狀；左右 Dock 一律格狀）。
- `Core/Dock/GenieMeshMath.cs`：神燈網格 13 × 17 頂點，先收成漏斗（進度 0→0.5）再滑入 Dock（0.25→1），還原為反向播放；呼叫端提供緩衝區，每格零配置，退化輸入不產生 NaN。
- `Core/Dock/SystemMetricsFormatter.cs`：網速（`42 B/s`、`↑ 0.4 KB/s`、`↓ 12.8 KB/s`、`1.5 MB/s`，小數點前最多三位數）、`GetSystemTimes` 差值換算 CPU、`CPU 14%`／`MEM 46%`、三語時鐘（`11月29日 週日 08:45`）。
- `Core/Dock/WeatherModel.cs`：Open-Meteo 兩個 HTTPS 端點（地理編碼、預報）與主機白名單、JSON 解析（任何異常回傳 null）、WMO 天氣代碼對應 8 種圖示、三語天氣字詞（`CoreText` 新增 `Weather.*`）、°C／°F、30 分鐘快取判斷、8 秒逾時。

### 新增測試

`AddonCoreTests`（扇形、神燈、指標、天氣、設定，54 項含資料列）、`AddonAuditTests`（內容自適應對話框 `MinHeight="0"`、回收筒同步）、`SourceAuditTests` 新增 2 項（Danger 白字紅底 WCAG AA、全 App 不再使用 WPF-UI 的 Danger 外觀）。

---

## Phase 8：扇形展開堆疊（`DockFanPopup`） ✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **692 / 692 通過**；沙盒走查（`--only wizard_finish,dock_on,dock_fan,dock_fan_close,shot_fan,shot_fan_cap`）日誌「fan: open True, entries 8」、收起後「open False」，截圖確認 8 個下載項目沿弧線由 Dock 圖示升起、名稱膠囊在較寬的左側、頂端深藍圓鈕與「在檔案總管開啟」。

- `Views/DockFanPopup.cs`：透明分層視窗（項目之間 alpha 0，點擊直接穿透到下方視窗，扇形失焦即收起）；每項 48 px 圖示＋名稱膠囊，整列以圖示中心依弧線角度傾斜（0°～±10°）；選取／懸停時膠囊變藍底白字、加邊框並放大 1.08 倍；頂端 40 px 深藍圓鈕（`\uE8A7`）＋「在檔案總管開啟」（分頁堆疊為「開啟收納盒」）。
- 動畫：展開 200 ms（每項 150 ms，起點錯開 50 ms，`CubicEase` EaseOut，從 Dock 圖示中心位移＋0.35→1 縮放＋角度＋淡入）；收起 120 ms（EaseIn 縮回圖示並淡出），結束後隱藏視窗並釋放所有項目；收起途中再次展開以世代編號避免舊的收起把新扇形關掉。
- 鍵盤：`↑`／`↓` 切換（往上到頂端按鈕）、`Enter` 開啟、`Space` 以快速預覽開啟（預覽期間扇形不關閉，預覽關閉後重新取得焦點）、`Esc` 收起。
- 視窗範圍以每列最終傾斜角度與懸停放大後的外框聯集計算，並包含 Dock 圖示中心（展開動畫的起點），不會裁切；換螢幕 DPI 時重新定位。
- `DockPopupController.ShowStack`：讀取一次項目後依 `DockStackStyle` 決定（Auto ≤ 8 項扇形、> 8 項格狀；Fan 一律扇形，取最新 8 項；Grid 一律格狀）；左右停靠、空堆疊或螢幕太矮（`Fits = false`）自動改用格狀；再點一次同一個堆疊即收起；扇形開啟時不彈即時預覽；`CloseAll` 一併關閉扇形；`DockStackPopup.ShowFor` 可接收已讀取的項目。
- 配色（`DockTheme`）：`Fan.Label.*`、`Fan.Button.*`，淺色為淺膠囊深字、深色 Dock 或深色主題為深膠囊白字；`DockColours_MeetWcagAA_InBothThemes` 新增三組對比（皆 ≥ 4.5:1，半透明膠囊以黑／白桌面合成計算）。
- 三語字串 `S.Dock.OpenShelf`；截圖合成納入扇形視窗；沙盒走查新增 `dock_fan`、`dock_fan_close`、`shot_fan`（`65-dock-fan-stack`）；`shot_stack`（59）固定為格狀；`LeakProbe` 每輪以扇形與格狀各開關一次下載堆疊。
- 測試：`AddonAuditTests.Stacks_OpenAsAFanOrAGrid_AndTheFanIsReleasedLikeTheOtherPopups`、配色對比、引擎參與稽核更新。

---

## Phase 9：神燈下收動畫＋右段最小化視窗停靠區 ✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **701 / 701 通過**；沙盒走查（`--only wizard_finish,dock_on,dock_minimized,dock_genie_hold,dock_genie_hold_cap,dock_genie_run,dock_genie_restore,dock_genie_check`）日誌「genie: minimise picture 320x380 → finished」「restore → finished」「genie: live 0」，半途凍結截圖確認視窗底部先被拉進漏斗頸部、頂部隨後跟上的弧形曲面，Dock 右段出現 4 個最小化圖磚（2 張範例縮圖＋2 個毛玻璃佔位，右下角 18 px 程式徽章）。

### 純記憶體擷取（`Win32/GenieFrameCapture.cs`）

- 只讀取「正從 Dock 最小化的那一個視窗」：`PrintWindow(PW_RENDERFULLCONTENT)` 畫進記憶體 DIB，裁成 DWM 可見外框，再以 GDI halftone 縮到長邊 1280 px，複製成受控記憶體的 Bgr32 像素；`finally` 釋放兩個 DIB、兩個記憶體 DC 與螢幕 DC。
- **零磁碟寫入**：不使用任何檔案、資料流、剪貼簿或編碼器（稽核測試鎖定）；不擷取螢幕；不注入任何程式。既有 `WindowSnapshot.cs`（只拍 DeskVault 自己的視窗、僅限沙盒）完全不動。
- 失敗即降級：視窗最小化中、程式無回應（`IsHungAppWindow`）、`PrintWindow` 失敗或畫面近乎全黑（受保護影片）→ 回傳 null，改用「程式圖示＋毛玻璃卡片」跑同樣的動畫；擷取在背景執行緒進行，160 ms 內沒完成就放棄，點擊永不卡住。
- 新增 `DockHitTestHelper.RestoredBounds`（`GetWindowPlacement` 唯讀查詢還原位置；最大化視窗為工作區，一般視窗由工作區座標換回螢幕座標）。

### 神燈疊層（`Views/GenieOverlayWindow.cs`）

- 無邊框透明、Topmost、`ShowActivated = false`，`ApplyClickThroughStyle` 設定 `WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED`，滑鼠完全穿透；視窗只涵蓋「原視窗＋Dock 插槽」的範圍。
- `Viewport3D`＋`OrthographicCamera`＋13 × 17 頂點 `MeshGeometry3D`＋`ImageBrush` 材質（正反面同材質）；`CompositionTarget.Rendering` 每幀只把 `GenieMeshMath` 的結果寫進預先配置的陣列，兩個 `Point3DCollection` 交替指派給 `Positions`，並更新不透明度。下收 280 ms、還原 240 ms（反向播放）。
- 結束、安全逾時（時長＋600 ms）或程式結束（退出清單）時：停止影格迴圈、清空頂點／索引／材質／場景、關閉視窗、移除退出清單登記；`LiveCount` 供沙盒檢查歸零。
- `GenieMeshMath` 調整：靠近 Dock 的列先開始滑動（0.25→0.7），最遠的一列最後（0.55→1），視窗被拉長後經漏斗頸部「倒進」Dock；新增 `ComputeScale`（簡約縮放效果）與 `TextureAt`（各停靠方向的材質座標）。

### 最小化視窗停靠區（`DockSlotKind.MinimizedWindow`）

- `DockShowMinimized`（預設開）：Dock 右段在資料夾堆疊與資源回收筒之間，列出最小化的一般程式視窗，最近最小化的排最後（緊鄰回收筒），最多 6 個（`Core/Dock/DockMinimized.cs` 的 `MinimizedWindowOrder`）。
- 圖磚：有從 Dock 下收時留下的記憶體縮圖（長邊 ≤ 400 px，`MinimizedThumbnails`）就顯示圓角縮圖，否則是深／淺毛玻璃小視窗框；右下角 18 px 程式圖示徽章；懸停顯示視窗標題；左鍵播放反向神燈後 `DockHitTestHelper.Activate`；右鍵「還原視窗」「關閉視窗」（`WM_CLOSE`，不結束程式）。
- 縮圖在視窗還原、關閉（下次重新整理時，2 秒緩衝避免與最小化本身競速）、Dock 關閉時立即釋放；保留期間在退出清單登記一項，清空即移除。
- 觸發：點擊 Dock 上目前前景程式的圖示 → 擷取＋疊層覆蓋視窗 → 視窗在下方最小化（`DockMinimizeEffect`：Genie 預設、Scale、None 直接最小化）；最小化區關閉時飛進該程式自己的圖示。
- 三語字串 `S.Dock.RestoreWindow`、`S.Dock.CloseWindow`；配色 `Dock.Min.*`、`Genie.Card*`（無文字）。
- 沙盒：截圖合成納入神燈疊層；走查以程式繪製的範例縮圖代表最小化視窗（從不顯示真實視窗）、對 DeskVault 自己的便箋播放神燈；`LeakProbe` 每輪加入最小化圖磚＋縮圖、神燈下收與還原，日誌新增 `genie=`、`thumbnails=`。
- 測試：`GenieScaleAndTextureTests`、`MinimizedAreaTests`（排序、上限、黑畫面判定、縮放尺寸）、`AddonAuditTests` 三項（零磁碟寫入與 GDI 釋放、疊層穿透與釋放、下收／還原／選單流程）、`SandboxResourceCheck_CyclesTheDock` 更新。

---

## Phase 10：頂部狀態列＋Dock 天氣＋主控台設定擴充 ✅

**自檢閘門**：`dotnet build` 0 警告 0 錯誤；`dotnet test` **717 / 717 通過**；沙盒走查日誌「Top bar started (1 monitor(s), AlwaysShow)」「topbar: 1 bar(s), shown 1, name "記事本", sampling True」「Top bar stopped」，截圖確認頂部狀態列三段排版、Dock 天氣圖磚（多雲＋紅色 21° 徽章）、天氣詳情卡、白字紅底確認框（按鈕下無空白）與主控台新區段。

### 頂部狀態列（預設關閉）

- `Win32/SystemMetricsReader.cs`：`GetSystemTimes`（CPU）、`GlobalMemoryStatusEx`（記憶體負載）、`NetworkInterface`（啟用中的介面，排除 Loopback／Tunnel）位元組計數；全 repo 稽核不得出現 WMI 或 `PerformanceCounter`。
- `Views/TopBarWindow.cs`：28 DIP、Topmost、不搶焦點（`WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`）、跟隨 Dock 樣式（經典玻璃／深邃暗黑／極簡平貼）與深淺主題、1 px 底邊框。左：DeskVault 圖示（選單：開啟主控台、啟動台、極速搜尋、整理桌面、免打擾、關閉頂部狀態列）＋前景程式名稱（粗體，取程式版本資訊的描述，如「記事本」「Google Chrome」；桌面顯示「桌面」）。右（各自可關）：雙行網速、CPU／MEM、搜尋／啟動台／免打擾（啟用時亮藍）／音量（`ms-settings:sound`）、日期時間（點擊開啟便箋與到期提醒頁）。
- 顯示方式 `TopBarVisibility`：**永遠顯示**時以 Windows 標準「桌面工具列」API 保留自己的頂端空間（`Win32/TopBarReservation.cs` 只用 `ABM_NEW`／`ABM_QUERYPOS`／`ABM_SETPOS`／`ABM_REMOVE`，最大化視窗從狀態列下方開始，不再被蓋住標題列）；**自動隱藏**與**視窗最大化時隱藏**不保留空間，滑鼠停在螢幕頂端 2 DIP 感應條（避開兩側角落，最大化視窗的關閉鈕照常可按）120 ms 滑下，離開 400 ms 後收回。
- 免打擾聯動：全螢幕遊戲／影片／簡報（`QuietModeService`）或系統通知的全螢幕程式（`ABN_FULLSCREENAPP`）時完全隱藏。
- `Services/TopBarService.cs`：每秒讀數只在狀態列顯示中且網速或 CPU／MEM 開啟時進行；時鐘在整分鐘翻頁；前景程式以 out-of-context `EVENT_SYSTEM_FOREGROUND` 追蹤；視窗、保留空間、計時器、前景 Hook、選單錨點全部在關閉時釋放，退出清單在任何結束路徑立即歸還保留空間（任何執行緒皆可）。
- 原有稽核 `Dock_NeverTouchesTheTaskbar_NorKillsAProcess` 收斂為：`SHAppBarMessage` 只能出現在 `TopBarReservation.cs`、只能用上述四個訊息；仍禁止尋找／隱藏／修改 `Shell_TrayWnd`、`ABM_SETSTATE`、`ABM_SETAUTOHIDEBAR`。

### Dock 天氣（預設關閉）

- `Services/WeatherService.cs`：關閉或未設定城市時**不建立 HttpClient、不發任何請求**；開啟並有城市後才連 Open-Meteo（HTTPS、免 Key）：第一次查城市座標（存入設定，之後不再查）、每 30 分鐘取目前天氣與今日高低溫；只傳城市名或座標，不帶 Cookie、不跟隨轉址、只允許兩個 Open-Meteo 主機（`WeatherModel.IsAllowed`）、每次 8 秒逾時；離線或查無城市不跳錯誤視窗，保留最後結果並在 Dock 標示「目前離線」。關閉時取消進行中的請求、停止計時器並釋放連線；退出清單亦會釋放。
- `DockIcons.Weather`：向量天氣圖磚（晴天藍天金色太陽、晴夜月亮、多雲、陰天、霧、毛毛雨、雨、雪、雷雨），底部顯示精簡天氣字，溫度放在 Dock 的紅色徽章（如 `21°`）；位置在日曆圖磚之後。
- `Views/DockWeatherPopup.cs`：點擊圖磚彈出詳情卡（地點、大字溫度、天氣描述、體感、濕度、今日高低溫、更新時間、「重新整理」「切換城市」）；未設定城市／查無城市／離線時顯示對應狀態。

### 主控台與托盤

- 「浮動 Dock」頁新增：內建圖示「最小化視窗縮圖」；「動畫與堆疊」（堆疊展開方式：自動／扇形／格狀；最小化效果：神燈／縮放／無）；「天氣」（顯示天氣圖示、城市＋套用、°C／°F）；頁面最底部「頂部狀態列」（開關、顯示方式、每個螢幕都顯示、網速／CPU 與記憶體／快捷按鈕／日期與時間）。
- 系統托盤新增「頂部狀態列」勾選項；三語字串同步新增 42 個鍵。

### 沙盒與測試

- 沙盒走查中頂部狀態列不保留真實螢幕的空間（`TopBarWindow.NoReservation`，不推動使用者的視窗）、程式名稱以示範名稱代替；天氣使用示範資料完全不連網（`WeatherService.DemoNoNetwork`）；回收筒確認框以非模態示範並直接關閉（不會真的清空回收筒）；走查關閉「全螢幕自動免打擾」，避免本機正在全螢幕的程式讓 Dock 與狀態列在截圖時隱藏。
- `LeakProbe` 每輪加入天氣圖磚與詳情卡、頂部狀態列開關，日誌新增 `topBars=`、`weatherClient=`。
- 測試：`TopBarLayoutTests`（三種顯示方式、免打擾、感應條避開角落、程式名稱）、`AddonAuditTests` 四項（零 WMI 與狀態列釋放、天氣預設關閉零連線與主機白名單、狀態列與天氣字 WCAG AA、主控台設定綁定）、`TopBar_ReservesOnlyItsOwnStrip_AndGivesItBack`。

---

## Phase 11：稽核、截圖、文件、資源洩漏檢查與發布 ✅

**自檢閘門**：Debug 與 Release `dotnet build` 皆 0 警告 0 錯誤；`dotnet test` **717 / 717 通過**（加值前 633 項）。

### 稽核（Phase 7–10 已加入，於此彙整）

- Danger 按鈕白字紅底 WCAG AA、全 App 不再使用 WPF-UI 的 Danger 外觀（`SourceAuditTests`）；內容自適應對話框 `MinHeight="0"`；回收筒圖示同步。
- 神燈：擷取零磁碟寫入、只畫正被最小化的那個視窗、`finally` 釋放所有 GDI 物件；疊層 `WS_EX_TRANSPARENT | WS_EX_NOACTIVATE`、每幀只寫頂點、結束即釋放；`WindowSnapshot.cs` 沙盒鎖不變。
- 頂部狀態列：全 repo 零 WMI／`PerformanceCounter`、預設關閉、只在顯示時讀數、退出清單釋放；`SHAppBarMessage` 只在 `TopBarReservation.cs` 且只用四個訊息。
- 天氣：預設關閉零連線（關閉時不建立 `HttpClient`）、只允許兩個 Open-Meteo HTTPS 主機、無 Cookie、無轉址、8 秒逾時、退出清單釋放。
- 新配色（扇形膠囊、頂部狀態列、天氣字）在黑／白桌面上皆達 WCAG AA。

### 截圖與文件

- `%TEMP%` 沙盒（以 `subst` 對應磁碟機，路徑不含使用者名稱）拍攝 `64-recycle-confirm`、`65-dock-fan-stack`、`66-dock-minimized-weather`、`67-topbar-and-dock`、`68-dashboard-dock-v12`，存入 `docs/screenshots/`（未覆蓋既有截圖）。畫面中的執行中程式、最小化縮圖、狀態列程式名稱與天氣都是示範資料；確認框從未按下確認。
- 三語 README（截圖、功能表、安全設計：停駐工具列空間、神燈與天氣隱私）、`CHANGELOG.md` 1.2.0（新增與修正）、`THIRD-PARTY-NOTICES.txt`（Open-Meteo 天氣資料 CC BY 4.0，僅在開啟天氣時使用）。

### 資源洩漏檢查（`tools\leakcheck.ps1`）

每輪除原有項目外，加入扇形與格狀堆疊開關、最小化圖磚與縮圖、神燈下收與還原、天氣圖磚與詳情卡、頂部狀態列開關（沙盒中不保留真實螢幕空間、天氣不連網）。

| 檢查 | GDI 物件 | USER 物件 | 控制代碼 | 受控記憶體 | 已關閉視窗／ViewModel 存活 | DWM／神燈／縮圖／狀態列／天氣連線 | 退出清單 |
|---|---|---|---|---|---|---|---|
| 30 輪 | 137 → 145（第 5→10 輪 +3、第 20→25 輪 +5，其餘持平） | 82–88 | 921–931 | 13.87–13.99 MB | 3 / 510 | 皆 0／關閉 | 固定 5 |
| 60 輪（確認） | **第 5 輪起固定 140，直到第 60 輪** | 84–89 | 921–931 | 13.73–13.96 MB | 2–3 / 1020 | 皆 0／關閉 | 固定 5 |

30 輪時 GDI 的兩次階梯是暖機期間的快取成長；60 輪的確認檢查中 55 輪完全沒有增加，全部指標走平。

### 發布

- `publish.ps1 -Output publish\v1.2.0`：自封裝單一 `DeskVault.exe`（68.2 MB），`SHA256SUMS.txt`：`847A7B8E38D9655997BF4710644663FBE38951685633BB012781482F372AF31C`。
- 以 ISO-8859-1 逐位元組比對 UTF-8 與 UTF-16 兩種編碼，確認 exe 與 `SHA256SUMS.txt` 不含使用者資料夾名稱、`C:\Users\` 路徑或 Email。
- `publish\win-x64` 未變動；未建立 Release、未合併。

---

# 1.2.1：收尾、命令列遙控與微優化

> 分支 `feat/v1.2.1-polish-and-cli`。`dotnet build` 0 警告 0 錯誤＋`dotnet test` 全過後才提交；未合併、未建立 Release。

**自檢閘門**：`dotnet build DeskVault.sln -c Release` 0 警告 0 錯誤；`dotnet test` **747 / 747 通過**（1.2.0 為 717 項）。

### 公開門面與 winget

- 移除內部文件 `DELIVERY_REPORT.md`、`SPEC.md`（沒有測試引用，本檔的出處說明同步改寫）；`CHANGELOG.md` 的「macOS 式」改為「懸浮弧線」。
- winget：`DefaultLocale` 改為 `en-US`；`PublisherUrl`、`PublisherSupportUrl`、`Author`、`PackageUrl`、`LicenseUrl`、`Copyright`、`CopyrightUrl`、`Moniker` 移到 `locale.en-US.yaml`（`defaultLocale`），`zh-TW`／`zh-CN` 為一般 `locale`。schema 由 1.9.0 升到 winget-pkgs 建議的 1.28.0。`New-WingetManifest.ps1 -Version 1.2.0 -FromRelease` 產生清單（發行日期改取 Release 的 2026-11-29；SHA-256 與 GitHub 對 Release 資產計算的 digest 一致），`winget validate` 通過。

### 命令列遙控 `--cmd`

- `Core/Infrastructure/RemoteCommand.cs`：11 個指令的白名單（大小寫不拘）、`dashboard` 的 9 個頁面、工作場景名稱（1–100 字、不含控制字元、可不加引號跨多個字）、管道訊息（`|cmd|` 開頭；`|` 不可能出現在檔案路徑，不會被當成 `.deskvault`）與結束碼。
- `App.xaml.cs`：`--cmd` 在建立單一執行個體 mutex 之前處理：先驗證（無效 → 1），再以 `Mutex.TryOpenExisting` 確認 DeskVault 是否執行（沒有 → 2，不等待管道、不啟動），最後經 `OpenRequestListener.TrySend` 送出（→ 0）。
- `OpenRequestListener`：同一條 `PipeOptions.CurrentUserOnly` 管道、同樣的大小與時間上限；`|cmd|` 開頭的訊息只交給白名單再驗一次，其餘照舊走 `.deskvault` 檢查；`AllowNextActivation()` 與退出清單不變。
- `Services/RemoteCommands.cs`：在 UI 執行緒執行與快速鍵、托盤、Alt+Q 相同的動作；工作場景經 `WorkspaceLauncher`（安全檢查、還原後確認），找不到名稱只顯示提示；深淺切換抽成 `ThemeService.ToggleLightDark()` 與 Alt+Q 共用。三語 README 補指令表。

### Dock 與頂部狀態列

- `WindowEnumerator`：可見、未 cloaked 的 `ApplicationFrameWindow` 以唯讀 `EnumChildWindows` 找出不屬於 `ApplicationFrameHost.exe` 的子視窗，以該程式顯示；空框架略過；最小化後沿用先前辨識到的程式（程式結束即失效）。工作場景擷取（`includeFrameHosted: false`）維持不收 UWP；Dock 對 UWP 程式停用新視窗、系統管理員、釘選、開啟位置與拖檔啟動；頂部狀態列以 `ProgramProcessOf` 顯示 UWP 程式名稱。
- `DockService`：`DockClickAction.Activate` 遇到最小化視窗改走 `RestoreWithEffect`（與最小化圖磚共用：反向神燈／縮放後再 `Activate`；效果為「無」時直接還原）。
- `QuietModeService.AutomaticReason`＋`TopBarLayout.StepsAsideForQuiet`：頂部狀態列只為全螢幕程式或簡報讓位，手動免打擾時維持顯示並亮起月亮；任何入口切換免打擾都會更新月亮。

### 測試與實測

- 新增 `RemoteCommandTests`（解析、拒絕清單、訊息往返與偽造訊息、送出端與執行端稽核、三語 README）與 `PolishAuditTests`（頂部狀態列讓位規則、UWP 唯讀辨識、反向神燈、winget 清單結構、公開檔案）；`AddonAuditTests` 跟著新的還原與讓位寫法更新。
- `%TEMP%` 沙盒跨行程實測：未執行時 `--cmd toggle-dock` 結束碼 2（約 1.1 秒，沒有等待管道）、`format` 與缺名稱的 `workspace` 為 1；沙盒 DeskVault 執行中 11 個指令（19 次呼叫）皆為 0，日誌依序出現 `Command line: …`、`Dock stopped`／`started`、`Top bar started`／`stopped`、`Quiet mode: Manual`／`None`；`toggle-dock now` 為 1 且未送出；直接寫進管道的偽造 `|cmd|format c:` 被丟棄並記錄警告；沒有錯誤。
- 以產品的 `WindowEnumerator` 對自行開啟的一個計算機視窗實測：辨識為 `CalculatorApp.exe`（與框架擁有者的 PID 不同），最小化後仍辨識、還原正常、工作場景擷取不含它，測完以 `WM_CLOSE` 關閉。

---

# 1.3：一鍵美學主題、桌布取色與全球 10 語

> 分支 `feat/v1.3-themes-and-i18n`（疊在尚未合併的 1.2.1 分支之上）。每個 Phase 都在 `dotnet build` 0 警告 0 錯誤、`dotnet test` 全過之後才提交；未合併、未建立 Release。

## Phase 1：Core 色彩引擎（預設、全色環 WCAG AA 派色、主色抽取）與 Win32 桌布讀取 ✅

**自檢閘門**：`dotnet build DeskVault.sln`（Debug／Release）0 警告 0 錯誤；`dotnet test` **793 / 793 通過**（1.2.1 為 747 項）。

### 新增檔案

- `Core/Theming/ColorMath.cs`：`Rgb`（`#RRGGBB`／`RRGGBB`／`#RGB` 解析）、HSL 互轉、WCAG 相對亮度與對比度（與原始碼稽核相同的 0.03928 門檻）、`Surface`（半透明底色分別疊在黑、白桌面上計算，雙精度、不先取整）。
- `Core/Theming/AccentPalette.cs`：
  - 淺色與深色各九種色階：`Button`／`ButtonHover`／`ButtonPressed`（白字）、`Text`（強調字）、`Soft`（柔和選取底）、`OnText`（強調色徽章上的字）、`BarActive`（頂部狀態列亮起的圖示）、`Outline`、`Wire`，另有透明玻璃材質的強調色。
  - 派色只移動 HSL 明度、保留色相與飽和度：以二分法找出「最接近原色、且對每一個底色都達到 4.6:1」的明度。明度增加時亮度單調不減，所以黑色（變暗時）或白色（變亮時）永遠是合格的端點，二分法的結果一定合格。懸停與按下若無法再變亮，就改為變暗，確保看得出回饋。
  - 保證的底色集中在 `AccentPalette.Surfaces`：淺色的卡片、視窗、懸停卡片與導覽內容，深色的四種底色，加上自己的 `Soft`；頂部狀態列淺色的玻璃（疊黑／白）與平面，深色的玻璃、平面與兩種主題下的深邃黑。
  - 空字串、無效值與 `#005FB8` 本身都對應 1.2 手調的經典色盤（`Classic`），既有使用者畫面一個像素都不變；其餘顏色一律由演算法派生。
  - `ThemeResources`（23 個主控台資源鍵）、`DockResources`（5 個 Dock／啟動台／扇形／頂部狀態列鍵）與 `GlassResources(材質)`：強調色與資源鍵的對應集中在 Core，App 只負責套用，測試能直接驗證。
  - 8 顆精選色票 `Swatches`。
- `Core/Theming/DominantColor.cs`：排除亮度 < 0.12、> 0.90 與飽和度 < 0.18 的像素，依 24 個 15° 色相桶以「中飽和、中明度最重」加權累計，取最強的桶（含左右鄰桶各半）做環狀平均，再把飽和度限制在 0.35–0.78、明度限制在 0.36–0.62。彩色像素少於 3% 時（純黑、純白、純灰、只有一小角有顏色）回傳 `null`，不硬配色。`FitWithin` 計算最長邊 ≤ 96 的取樣尺寸。
- `Core/Theming/StylePresets.cs`：五套預設（極簡白霜、深夜流光、通透光影、極暗專注、商務平貼）依規格表定值。`ApplyTo` 只寫主題、材質、不透明度、圓角、Dock 樣式與不透明度、強調色，並關閉「隨桌布取色」（預設自帶強調色）；Dock 開關／位置／圖示大小、頂部狀態列開關、收納盒座標等一律不動。`Match` 只有在預設的每個值都還在時才回傳該預設，任何微調都會自動取消選取。
- `Win32/WallpaperAccentExtractor.cs`：
  - `SystemParametersInfo(SPI_GETDESKWALLPAPER)` 取得桌布檔；檔案不見時改用 Windows 的 `TranscodedWallpaper`；純色背景（路徑為空）不取色。
  - 以 `FileShare.ReadWrite | FileShare.Delete` 唯讀開啟，複製進記憶體後立刻關檔（不鎖桌布、不寫磁碟），再交給 WIC 從記憶體解碼，直接縮放到最長邊 ≤ 96 px（Fant），轉成 BGRA；`finally` 以 `Marshal.FinalReleaseComObject` 釋放全部 COM 物件。
  - 不截圖、不記錄路徑；沙盒（`DESKVAULT_DESKTOP`）只讀 `DESKVAULT_WALLPAPER` 指定的測試圖，永遠碰不到真實桌布。
- `AppSettings`：`AccentColorHex`（預設 `""` = 經典藍，`Normalize` 統一為大寫 `#RRGGBB`，經典藍與無效值存成 `""`）與 `AutoWallpaperAccent`（預設關閉）。兩者隨設定 JSON、`.deskvault` 完整備份與設定匯出一起往返；1.2 的舊檔沒有這兩個欄位時取預設值。

### 測試

- `ThemingTests`（44 項）：
  - 全色環每 5°、4 種飽和度、7 種明度，加上黑、白、灰、螢光綠／黃／洋紅等極端色，以及 8 顆色票與 5 套預設，共 2,000 組以上色盤。逐一驗證淺／深色按鈕三態的白字、強調字在所有底色與 `Soft` 上、徽章字、頂部狀態列，全部 ≥ 4.6:1（另一項以 WCAG AA 的 4.5:1 再驗一次）。
  - 經典色盤逐值等於 1.2 的配色且同樣合格；色相保持（±6°）；懸停／按下與按鈕必定不同；資源對應表完整且格式正確。
  - `DominantColor` 的單色、漸層、兩色面積比較、純黑白灰降級、3% 門檻、透明像素、螢光色收斂，以及 `FitWithin`。
  - 五套預設的定值、只改外觀、任何微調取消選取，以及設定 JSON／匯出匯入／`.deskvault` 備份往返與舊檔預設。
- `ThemeAccentAuditTests`：桌布讀取的唯讀共用開檔、先關檔再解碼、`finally` 釋放每個 COM 物件、零截圖／零寫檔／日誌不含路徑、沙盒替身圖；色彩引擎不含任何 P/Invoke 或截圖 API。

## Phase 2：全 App 動態強調色連動＋主控台一鍵美學預設與桌布取色 UI ✅

**自檢閘門**：`dotnet build DeskVault.sln`（Debug／Release）0 警告 0 錯誤；`dotnet test` **799 / 799 通過**。

### 強調色連動

- `ThemeService`：`ApplyTheme(mode, accentHex)` 與保留目前強調色的 `ApplyTheme(mode)`、`ApplyAccent(hex)`。按鈕、`ToggleSwitch`、`CheckBox` 三態、`DV.Accent`／`DV.AccentSoft`／`DV.OnAccent`／`DV.WireAccent`、`Popup.Hover`／`Selected`／`Accent` 一律由 `AccentPalette.ThemeResources` 套用；WPF-UI 的系統強調色同步。白字、白色開關鈕與白色勾選固定為 `#FFFFFF`（按下時的文字也由 `#F2F7FD` 改為純白：經典色盤原本在按下狀態只有 4.39:1）。
- 桌面玻璃：`ApplyMaterial` 記住目前材質，`Glass.Accent`／`Glass.Marquee`（霧白材質另含 `Glass.Hover`／`Glass.Selected`）由 `AccentPalette.GlassResources(材質)` 套用，切換主題或強調色時一併更新。
- `DockTheme.UseAccent`：啟動台選中膠囊（也是 Dock 拖放插入標記）、啟動台選取框、頂部狀態列亮起的圖示、扇形選中膠囊與外框，在 `ThemeChanged` 之前換成新強調色；原本的 `P(...)` 保留經典藍，1.2 的 Dock 對比稽核照常檢查。
- 啟動、`.deskvault` 還原與設定匯入都會帶入備份中的強調色。

### 主控台設定頁

- 頁首下方依序為「一鍵美學主題」（5 張預設卡）→「強調色與桌布取色」→「主控台主題」→「桌面盒子與便箋質感」。`SelectorCard` 沒有說明文字時自動收起說明列，預設卡只放圖與名稱。
- `Wireframes.xaml`：5 幅純 XAML 向量示意圖，各有專屬漸層桌布，加上該預設的玻璃材質、透明度與圓角收納盒、該主題的迷你主控台（強調色按鈕與開關），以及該樣式與透明度的 Dock。
- 8 顆圓形色票（`DV.Swatch`：選中時外圈＋白勾，鍵盤焦點也會顯示外圈）。強調色不在 8 色之中（來自桌布或預設）時，多一顆「目前的強調色」。「取色」與「重設為預設藍」按鈕，以及「更換桌布時自動取色」開關。
- `Services/Appearance.cs`：`ApplyPreset` 一次套用主題、材質、圓角並存檔（Dock 依存檔後的設定換樣式與透明度）；`SetAccent`（色票、重設）會關閉「隨桌布取色」；`PickFromWallpaperAsync` 在背景執行緒取色，沒有桌布圖或沒有明顯顏色時以通知說明，強調色保持不變。
- `Services/WallpaperAccentService.cs`：只有在設定開啟時才訂閱 `SystemEvents.UserPreferenceChanged`，只處理 `Desktop` 類別，600 ms 防抖後在背景取色，較舊的結果直接丟棄。訂閱同時登記到 `ExitResources`（強制退出也會解除），關閉設定或 `Dispose` 時解除；`AppHost.Dispose` 第一個釋放它。開啟設定時立即取色一次，啟動時若已開啟也會取色。
- 三語新增 24 個字串鍵（預設名稱、色票名稱、取色提示等）。

### 稽核與測試

- `SourceAuditTests` 改寫三項配色稽核：從 `ThemeService.cs` 讀出真實底色後，與經典色盤及全色環 2,000 多組派生色盤逐一合併，檢查所有文字／底色配對、按鈕三態白字、開關與核取方塊（白鈕、白勾、與按鈕同色）。
- `ThemeAccentAuditTests` 新增：`AccentPalette.Surfaces` 必須等於 App 的真實底色與頂部狀態列底色；`DockTheme` 經典值等於經典色盤；全色環下的啟動台膠囊、扇形膠囊與三種頂部狀態列（黑／白桌面）皆達 AA；`ThemeService` 先套用玻璃與 Dock 再發出 `ThemeChanged`；桌布監聽的防抖、只在開啟時訂閱、`Dispose` 與 `ExitResources` 釋放；設定頁的 5 張預設卡、色票、取色與開關綁定，以及版面順序。

### 沙盒實機驗證（`S:` = `%TEMP%\DeskVault_Shots`）

- **抓到並修正一個嚴重錯誤**：第一次沙盒取色時程式以 `0xC0000374`（堆積損毀）結束。另寫獨立測試程式逐步追蹤，確認是 WIC `CopyPixels` 的 `byte[]` 在 COM 介面中預設以 SAFEARRAY 封送，WIC 把像素寫進 SAFEARRAY 結構而毀損記憶體。改為 `[MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)]` 後，MTA 與 STA 各連續取樣 200 次皆正常；另新增稽核，禁止再出現未標記的 `[Out] byte[]`。
- 以程式繪製的原創「暮色漸層」1920×1080 PNG（`DESKVAULT_WALLPAPER`）取色得到 `#6A2D8A`：預設卡自動取消選取，第 9 顆「目前的強調色」出現並打勾，按鈕與導覽指示改為紫色。
- 依序套用 5 套預設，截取主控台與桌面合成圖；再於淺色、深色主題各套用 8 顆色票：按鈕白字、強調字、開關都清楚可讀（例如深色琥珀按鈕自動壓暗為 `#A96517`）。
- 「更換桌布時自動取色」：開啟後掛上監聽，約 0.64 秒後套用桌布色，退出清單由 5 變 6；關閉後解除，退出清單回到 5；結束碼 0。

## Phase 3：Core 層全球 10 語基礎設施 ✅

**自檢閘門**：`dotnet build DeskVault.sln`（Debug／Release）0 警告 0 錯誤；`dotnet test` **872 / 872 通過**。

### 變更

- `CoreText`：
  - `SupportedLanguages` 擴充為 10 語（zh-TW、zh-CN、en、ja、ko、de、ru、es、pt-BR、fr），每列翻譯依此順序排列。
  - 預設分類、收納盒、分頁、便箋、預設規則、歸檔子資料夾、處理訊息、操作歷史批次說明、Dock 天氣短詞，共 53 個詞條，皆補齊 7 種新語言的道地翻譯。系統名稱沿用各語言 Windows 的官方用語（ごみ箱、휴지통、Papierkorb、Корзина、Papelera de reciclaje、Lixeira、Corbeille；PC、내 PC、Dieser PC、Этот компьютер、Este equipo、Este Computador、Ce PC）；俄文的數量寫成「(элементов: {0})」，避開複數變格；天氣詞選用 Dock 圖磚放得下的預報短詞（Малооблачно、Éclaircies、Poucas nuvens 等）。
  - 系統語系偵測只比對語言主標籤：ja→ja、ko→ko、de→de、ru→ru、es→es、pt→pt-BR、fr→fr、zh-Hans/CN/SG→zh-CN、其他中文→zh-TW，其餘一律英文。`kok`、`dsb`、`frr` 這類開頭字母相同的語言不會被誤判。
  - 新增 `Supported()`（只接受完全相符的語言碼）與 `Keys`；`AllTranslations` 涵蓋 10 語，任何語言建立的預設收件匣與分類分頁都能被認出。
- `AppSettings.Normalize`：語言白名單改讀 `CoreText.Supported`，不再寫死三語。
- `Dock/DateWords.cs`（新）：德、俄、西、葡、法的月份與星期縮寫直接寫在程式裡，不依賴各版 Windows 不同的 NLS／ICU 資料。俄文日曆圖磚用主格（май），日期中用屬格（4 мая）。
- `DockCalendar.MonthLabel`：日 `12月`、韓 `12월`、德 `Dez.`、俄 `дек.`、西 `dic.`、葡 `dez.`、法 `déc.`（中英文不變）。
- `SystemMetricsFormatter.Clock`：日 `12月1日(火) 11:34`、韓 `12월 1일 (화) 11:34`、德 `Di., 1. Dez. 11:34`、俄 `вт, 1 дек. 11:34`、西 `mar., 1 dic. 11:34`、葡 `ter., 1 de dez. 11:34`、法 `mar. 1 déc. 11:34`，一律 24 小時制。
- `WeatherModel.GeocodingLanguage`：Open-Meteo 地名語言依介面語言傳 `zh`／`en`／`ja`／`ko`／`de`／`ru`／`es`／`pt`／`fr`。
- `DockService.SeedDefaults`：預設收件匣分頁名稱改讀 `CoreText.SupportedLanguages`。
- `Loc.Apply`：某語言的字典讀不到時改用英文並記錄警告，介面不會變成沒有文字。

### 測試

- 新增 `I18nCoreTests`（72 項）：10 語順序；31 種系統語系的偵測（含 `es-419`、`pt-PT`、`zh_CN`、`kok-IN`、`dsb-DE`、空字串）；`Normalize`／`Supported`；每個 Core 詞條 10 語皆有內容、佔位符一致、使用該語言的文字系統，日、韓、俄文沒有直接沿用英文；歸檔資料夾名稱在 10 語下都是合法檔名；各語言的預設名稱辨識與預設規則；日曆月份（含俄文主格與長度上限）；頂部狀態列時鐘（含俄文屬格與一整週）；天氣地名語言與請求網址；語言設定經 `Normalize`、資料庫與設定匯出往返。
- 既有測試配合規格更新：`ja-JP` 的偵測結果改為 `ja`（另以 `it-IT` 驗證未支援語系仍為英文）；天氣詞改為依語言檢查文字系統；設定修復測試的「無效語言」由已支援的 `fr` 改為 `it`。

## Phase 4：App 層 7 份完整字典、字型、引導精靈、10 語稽核與防截字檢查 ✅

**自檢閘門**：`dotnet build DeskVault.sln`（Debug／Release）0 警告 0 錯誤；`dotnet test` **883 / 883 通過**。

### 7 份新字典

- `Strings.{ja,ko,de,ru,es,pt-BR,fr}.xaml`：各 759 條，鍵與順序和 `Strings.zh-TW.xaml`／`en` 完全一致，含 Phase 2 新增的美學預設、色票與桌布取色字串。
- 由 7 個翻譯代理平行完成。每份都附語言專屬術語表，與 Core 已用的分類名稱、收件匣、預設便箋名一致，並一律採用該語言 Windows 的正式用語（設定、資源回收筒、此電腦、檔案總管、桌面、下載、工作列、以系統管理員執行、深淺色等）。
- 各語言語氣：日文です／ます、韓文 -습니다、德文 Sie、法文 vous、西文與葡文採目前 Windows 的 tú／você、俄文 вы 且不用 ё；各用自己的引號。法文在 `: ; ! ?` 前與 « » 內使用不換行空格。俄文數量寫成「Элементов: {0}」，避開複數變格。
- 每份都通過自訂驗證腳本：鍵順序、`{0}` 佔位符、`{ArchiveRoot}` 等範本變數、換行數、UTF-8 無 BOM。與英文相同的條目逐一確認，只限產品名、單位，以及該語言 Windows 原樣使用的詞（如德文 Desktop／Downloads／Backup、法文 Volume）。

### 字型、語言選單與引導精靈

- `Loc.FontStack`：日文 `Segoe UI Variable Text, Segoe UI, Yu Gothic UI, Meiryo UI`，韓文 `…, Malgun Gothic`，德、俄、西、葡、法與英文 `Segoe UI Variable Text, Segoe UI`，中文維持原樣。
- `Loc.Languages`：10 語母語自稱（繁體中文、简体中文、English、日本語、한국어、Deutsch、Русский、Español、Português (Brasil)、Français），設定頁與引導精靈共用。
- 歡迎精靈：步驟指示列右側加上地球圖示＋語言下拉選單，每一步都看得到。切換後整個介面立即換語言並存檔；以舊語言產生的磁碟標籤與智慧分類預覽會重新產生，已選的歸檔位置保留。
- `DeskVault.App.csproj` 的 `SatelliteResourceLanguages` 加上 7 種新語言，自封裝執行檔也帶上 .NET／WPF 內建文字（例如文字框的剪下、複製、貼上選單）。目標框架不變。
- 清單分隔符號改用 `Loc.JoinList`：中文與日文用「、」，其他語言用「, 」（快捷鍵衝突訊息）。

### 實機檢查時抓到並修正的問題（其中三個早在 1.2 就存在）

1. **主控台頁面一直沒吃到介面字型**：WPF-UI 以 Frame 承載頁面，而 Frame 會切斷繼承（`InheritanceBehavior.SkipToAppNow`），所以頁面使用的是系統訊息字型（中文 Windows 上是 Microsoft JhengHei UI）。結果日文漢字被畫成中文字形，俄文半粗體標題的西里爾字變成細體。改為建立頁面時直接 `SetResourceReference(TextElement.FontFamilyProperty, "DV.FontFamily")`，並加入稽核。
2. **XAML 會吃掉字串前後的空白**：所有語言的規則摘要都黏成「…jpgandName contains…」，冷卻期後綴也黏在前一個字上；兩行的共用資料夾警告被壓成一行。10 份字典的 `S.Rule.And`／`S.Rule.Or`／`S.Rule.CooldownShort`／`S.Set.SharedFolderDetail` 都加上 `xml:space="preserve"`，並以稽核要求日後凡有前後空白或換行的字串都必須標記。
3. **英文本身就有截字**：選擇卡「Suggest mode (recommended)」需要 197–210 px，卡片只有 188 px，改為「Suggest (recommended)」。快速搜尋視窗的按鍵說明列在英文與所有語言都會被截斷，改為可換行。
4. 操作歷史的操作小標籤原本固定 64 px，迫使西、德、俄文改用不自然的縮寫。改用 `SharedSizeGroup`，所有小標籤自動取該語言最寬的寬度，換回「Renombrar」「Verschoben／Umbenannt」「Переименование」。
5. 依量測縮短個別譯文：俄文「Место по умолчанию」、德文與法文的選擇卡說明、巴葡的 ZIP 按鈕與「Não incomodar」（Windows 11 巴西版用語）。
6. Core 用詞對齊介面：韓文「자동 정리」、日文「自動整理」、西文「agregar」「Copiado en」，法文大寫「Bureau」「Corbeille」並加不換行空格。

### 自動截字掃描與目視檢查

- 新增 `TruncationScan`（只在沙盒示範中使用）：依文字本身的字型量測每個可見 TextBlock，單行文字超出可用寬度，或換行文字超出高度上限，就記入日誌。
- `ThemeDemoSteps` 依序走過：歡迎精靈 3 步、主控台 9 頁、設定頁捲到 700／1400／2100、Dock 頁捲到 700／1400、收納盒頁捲到 700、快速搜尋、暫存架，每種語言 20 個畫面。
- 結果：修正後，**10 種語言 × 20 個畫面，共 200 個畫面截字 0、錯誤日誌 0**。
- 在 `%TEMP%` 沙盒（`S:`）目視檢查日、韓、德、俄的主控台、設定頁（預設卡、色票、主題與材質卡）、Dock 設定頁與歡迎精靈：零缺字方塊、零截字、零版面重疊。日文使用 Yu Gothic UI 的日文字形，俄文標題的西里爾字為正確半粗體。

### 稽核與測試

- `SourceAuditTests` 的 `Languages` 擴充為 10 語：10 份字典鍵集合一致、使用中的鍵都存在、動態鍵族完整、沒有空值、佔位符一致、XML 合法。
- 新增 `I18nAppAuditTests`：
  - 日、韓、俄文每條都含該語言的文字系統，例外只有日文 Windows 寫作「PC」的此電腦。
  - 德、西、葡、法文沒有遺留英文（逐條列出允許的同形字），且確實使用該語言的重音字母。
  - 每個需要空白或換行的字串都有 `xml:space="preserve"`。
  - 各語言字型堆疊正確，主控台頁面自行套用介面字型。
  - 設定頁與歡迎精靈的語言選單列出 10 語母語自稱，精靈切換語言時會套用、存檔並重新產生內容。
  - `SatelliteResourceLanguages` 含 10 語，目標框架不變。
- `DockResourceAuditTests` 配合 `CaptureComposite` 新增的選用參數調整簽章比對。

## Phase 5：30 輪資源檢查、截圖、文件與發布 ✅

**自檢閘門**：`dotnet build`（Debug／Release）0 警告 0 錯誤；`dotnet test` **883 / 883 通過**；30 輪沙盒資源檢查全部走平；`publish.ps1 -Output publish\v1.3.0` 成功。

### 版本與介面收尾

- `Directory.Build.props` 版本改為 1.3.0。
- 設定頁移除頁首的「主控台要使用哪種主題？」：1.3 起頁面最上方是一鍵美學主題，這句只描述下方的主控台主題區段。10 份字典同步刪除 `S.Set.Question`（各 758 條）；`PageHeader` 沒有副標題也沒有開關時收起第二列，標題下不留空白。

### 30 輪沙盒資源檢查（`tools\leakcheck.ps1 -Rounds 30`）

`LeakProbe` 每輪新增 1.3 的外觀操作：依序套用 5 套美學預設、換一顆色票、從沙盒測試圖（程式自繪的漸層，不是真實桌布）取色、開啟「更換桌布時自動取色」900 ms 後關閉，最後回到極簡白霜與預設強調色。日誌新增 `wallpaperListener`（是否仍訂閱 `UserPreferenceChanged`）與 `accent`。

| 輪 | GDI 物件 | USER 物件 | 控制代碼 | 受控記憶體 | 已關閉視窗／ViewModel 存活 |
|---|---|---|---|---|---|
| 0 | 108 | 66 | 869 | 9,135 KB | 0 / 0 |
| 5 | 143 | 83 | 923 | 13,906 KB | 3 / 85 |
| 10 | 149 | 86 | 923 | 13,938 KB | 3 / 170 |
| 15 | 147 | 86 | 923 | 14,026 KB | 3 / 255 |
| 20 | 147 | 86 | 930 | 13,978 KB | 3 / 340 |
| 25 | 149 | 86 | 925 | 13,984 KB | 3 / 425 |
| 30 | 149 | 85 | 923 | 13,995 KB | 3 / 510 |

- 每次記錄時 DWM 縮圖、神燈、最小化縮圖、頂部狀態列皆為 0，天氣連線與桌布監聽皆關閉，強調色回到 `#005FB8`，退出清單固定 5 項，日誌零錯誤。
- 第 0 輪是尚未開過任何頁面的基準。第 10 輪起 GDI 在 147–149 之間來回、控制代碼 923–930、受控記憶體 13.9–14.0 MB，存活數固定 3，沒有隨輪數累積。與 1.2 的結果（GDI 137–145、控制代碼 921–931、13.87–13.99 MB）相當。

### 截圖

- 每張都在 `%TEMP%` 沙盒（`subst` 磁碟機 `S:`，路徑不含使用者名稱）全新建立，桌面只放示範捷徑（`.url` 指向 example.com，圖示取自 `shell32.dll`）。
- `69-presets-and-accent`：繁中設定頁（極簡白霜、預設藍）。
- `70-preset-midnight-glow`：深夜流光同時套用在主控台、收納盒、便箋與 Dock 的合成畫面；背景是程式自繪的漸層，不是桌布。
- `71-i18n-japanese`：日文設定頁。`72-i18n-german`：德文 Dock 設定頁。
- 四張圖逐位元組確認不含使用者資料夾名稱、`C:\Users\` 或 Email。

### 文件

- 三語 README：介紹、10 種語言、69–72 截圖、功能表（一鍵美學主題、強調色與桌布取色、10 種語言）、安全設計（桌布取色只讀圖片檔）、`--lang` 的 10 個語言碼。
- `CHANGELOG.md`：`[1.3.0] - 待發布`，尚未發布的 1.2.1 項目一併列入。
- `CONTRIBUTING.md`：十語同步規則、新增或改進語言的步驟、網路規則加上桌布取色。

### 發布

- `publish.ps1 -Output publish\v1.3.0`（Release 建置 0 警告 0 錯誤 → 883 項測試 → 自封裝單一 exe）：`DeskVault.exe` 71.3 MB（74,790,819 位元組），檔案版本 1.3.0.0；`SHA256SUMS.txt`：`AB830F940274AE7DA57CB1532C5797D2A1E4C731974618F899CB4545505320B8`。
- 以本提交前的工作目錄建置，程式內容與本提交相同，因此 ProductVersion 中的提交編號是 `d03076f`。
- 以 ISO-8859-1 逐位元組比對 UTF-8 與 UTF-16 兩種編碼，確認 exe 與 `SHA256SUMS.txt` 不含使用者資料夾名稱、`C:\Users\` 路徑或 Email。
- `publish\win-x64` 未變動；未建立 Release、未合併。
