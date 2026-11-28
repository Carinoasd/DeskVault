# DeskVault 開發進度

> 規格來源：`SPEC.md`（最終定版規格書 V1）。每個 Phase 完成後皆實際執行 `dotnet build` 與 `dotnet test`，0 錯誤且全數通過才進入下一階段並 `git commit`。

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
