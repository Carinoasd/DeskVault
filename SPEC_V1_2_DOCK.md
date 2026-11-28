# DeskVault v1.2 — DeskDock 浮動 Dock 與全螢幕啟動台規格書（PR 開發指引）

> **給 AI 開發者（Claude）的總指令**：
> 本規格書是在 `master`（`v1.1.0` 已合併、567+ 測試全過）之上打造的 **v1.2 重大視覺與效率更新**：為 DeskVault 加上一套高顏值、極致絲滑、零 Explorer 注入的 **macOS 風格懸浮玻璃 Dock（DeskDock）＋ 全螢幕啟動台（Launchpad）**。
> **分支與交付方式**：
> * **嚴禁直接 commit 或 push 到 `master`！**
> * 請先確認 `master` 已包含 `v1.1.0` 的全部改動並保持乾淨，從最新 `master` 開出新分支 **`feat/v1.2-deskdock`**。
> * 自主連續完成 Phase 1 → Phase 6（每階段強制 `dotnet build` 0 警告 0 錯誤＋`dotnet test` 全過＋更新 `PROGRESS.md`＋commit），最後 push 分支並用 `gh pr create` 建立指向 `master` 的 **Pull Request** 等待人工審查（**不要自行 merge、不要建 Release**）。

---

## 1. 既定紅線與關鍵 WPF / Win32 避坑約束（必讀！）

1. **零劫持、零注入、Win10 IoT LTSC 2021 100% 相容**：
   * **嚴禁隱藏、修改或注入 Windows 原生工作列（`Shell_TrayWnd`）或 `Explorer`/`WorkerW`**（主控台改以貼心提示引導使用者自行開啟 Windows 原生的「自動隱藏工作列」即可）。
   * 嚴禁使用 Win11 專屬 Mica / WinUI 3 / WinRT Toast；全部新 UI 嚴格遵守三語字典（繁中 / 簡中 / English 100% 同步）、ASCII `\uXXXX` 圖示、深淺色 WCAG AA ≥ 4.5:1 對比度與 `ExitGuard`／`ExitResources` 退出清理。
2. **避坑 1（Dock 放大動畫不被裁切 ＋ 上方透明區穿透點擊）**：
   * `DockWindow` 的視窗高度必須預留上方放大空間＋氣泡標籤空間（例如約 135 DIP 透明畫布），玻璃膠囊本體靠底繪製。
   * 透過 `WM_NCHITTEST` 對膠囊與圖示以外的上方空白透明區域回傳 `HTTRANSPARENT`（`-1`），確保滑鼠點擊 Dock 上方空白處時事件直接穿透給底下的應用程式！
3. **避坑 2（`DwmRegisterThumbnail` 不可用在 `AllowsTransparency="True"` 視窗！）**：
   * Windows DWM 規定即時視窗縮圖只能在**一般非分層視窗（`AllowsTransparency="False"`）**上渲染；若放在 `AllowsTransparency="True"` 視窗上縮圖會完全隱形！
   * 因此滑鼠懸停執行中程式彈出的即時縮圖預覽視窗（`DockPreviewWindow`），**必須**設為 `WindowStyle="None"`、`AllowsTransparency="False"`、`WindowChrome`（`GlassFrameThickness="0"`），搭配俐落深／淺實底與細邊框，確保 Win10 LTSC 與 Win11 上都能以 60fps 穩定呈現真實活體視窗預覽！
4. **避坑 3（60–144 FPS 波浪放大零卡頓）**：
   * 放大曲線採純數學平滑餘弦核（Cosine Falloff）搭配 `CompositionTarget.Rendering` 指數平滑內插（Lerp），僅動畫更新 `ScaleTransform` / 輕量佈局偏移；**每幀零配置、零 Win32 查詢、零重型 `DropShadowEffect` 動畫重繪**。

---

## 2. 功能模組完整規格

### 模組 1：macOS 風格懸浮玻璃 Dock（`DockWindow`）

1. **視覺設計（對標附圖的懸浮圓角玻璃膠囊）**
   * 圓角 `18px` 懸浮玻璃膠囊（距離螢幕邊緣留 `8px` 呼吸空隙），具柔和 1px 頂部微光邊框與質感底色。
   * 提供三種視覺樣式（在主控台視覺預覽卡片一鍵切換）：
     * **經典懸浮玻璃**（跟隨深／淺主題的精緻高透半透明膠囊）
     * **深邃暗黑玻璃**（類附圖深藍／暗黑微光質感，配任何深色或二次元桌布都極美）
     * **極簡平貼膠囊**（較高不透明度與低調邊框，商務清爽風）
   * 支援位置切換：**底部（預設）／左側／右側**；支援多螢幕設定（**僅主螢幕**／**跟隨滑鼠所在螢幕**）。

2. **三段式結構（由左至右）**
   * **左段：系統與內建快捷（可個別開關）**
     * **此電腦**（開啟檔案總管）
     * **🚀 啟動台（Launchpad）**（呼叫模組 3 全螢幕啟動台）
     * **📅 動態即時日曆圖示**（純 XAML 向量精繪：頂部色條顯示當月如 `11月`、中央粗體顯示當日如 `29`，跨午夜自動更新；點擊開啟 DeskVault 便箋／到期提醒盒或系統行事曆）
   * **中段：釘選常用程式 ＋ 執行中程式**
     * 整合既有的 `WindowEnumerator` 與 `SetWinEventHook`（`EVENT_OBJECT_SHOW/HIDE/DESTROY`、`EVENT_SYSTEM_FOREGROUND`，`WINEVENT_OUTOFCONTEXT` ＋ 防抖合併）即時追蹤目前開啟的一般應用程式（依 `ExePath` 合併同程式多視窗）。
     * **執行中指示圓點**：所有正在執行的程式圖示正下方顯示精緻發亮小圓點（目前活躍視窗圓點略加寬為小橫條）。
     * **互動操作**：
       * 左鍵點擊：未開啟則啟動（附經典輕快**彈跳動畫 Bounce**）；已開啟則聚焦／還原，若目前已在前景則最小化；若同程式開了多個視窗則輪流切換或展開預覽列。
       * 中鍵點擊：開啟新實例（支援管理員權限屬性）。
       * 右鍵選單：開啟／新視窗、釘選到 Dock／取消釘選、總是以系統管理員執行、開啟檔案所在位置、關閉全部視窗。
       * **原生拖放**：拖曳外部 `.exe`/`.lnk`/資料夾進 Dock 立即釘選；Dock 內自由拖曳重新排序（持久化至 SQLite）；把已釘選圖示拖出 Dock 距離超過 60px 放開即取消釘選（附淡出提示）；把檔案拖到 Dock 上某個工具圖示上直接帶參數開啟！
     * **可選內建功能圖示**：⚙️ DeskVault 主控台（點擊開啟）、🔍 極速搜尋（`Alt+Q`），若有待整理檔案或即將到期提醒時可在圖示右上角顯示精緻紅色數字徽章！
   * **細垂直分隔線 `|` 右段：資料夾堆疊（Stacks）＋ 動態資源回收筒**
     * **資料夾堆疊（Stacks）**：預設可放「暫存收件匣 / 下載 / 桌面歸檔」（使用者可任意新增其他資料夾或收納盒分頁）；左鍵點擊在該圖示正上方平滑向上彈出 **`DockStackPopup`**（高不透明度格狀卡片列出前 24 個項目，按修改時間新到舊排，點擊直接開啟、按 `Space` 直接呼叫既有 `QuickPreviewWindow`、右上角一鍵開資料夾）。
     * **🗑️ 動態資源回收筒**：重用既有 `VirtualShellItems` 顯示空／滿動態圖示；**直接把外部檔案拖到 Dock 回收筒放開即可送進系統回收桶（受 `RecycleDropGuard` 保護＋右下角撤銷通知）**；右鍵支援開啟與確認清空。

3. **波浪放大動畫 ＋ 氣泡名稱標籤**
   * 滑鼠移過 Dock 圖示時，依指標中心距離計算平滑餘弦放大曲線（放大倍率可在主控台調整 `1.0×`～`1.7×`，預設 `1.45×`；設為 `1.0×` 即關閉放大）。
   * 滑鼠所在圖示正上方顯示簡潔膠囊標籤（名稱），平滑跟隨不閃爍。

4. **智慧自動隱藏（Smart Auto-Hide）與免打擾整合**
   * 三種顯示模式：
     * **智慧自動隱藏（預設推薦）**：沒有一般視窗蓋到 Dock 範圍時優雅常駐顯示；當有視窗最大化或移動重疊到 Dock 區域時，自動以 180ms 緩動滑出螢幕隱藏；滑鼠移到螢幕對應邊緣 2px 感應條停留 120ms 即平滑滑出！
     * **永遠自動隱藏**：平時藏在邊緣，碰邊才滑出。
     * **永遠顯示**：始終浮動於最上層。
   * **全螢幕免打擾聯動**：當既有 `FullScreenDetector` 或手動免打擾模式開啟時，邊緣感應條與 Dock 完全靜默隱藏，打全螢幕遊戲絕不誤觸！

---

### 模組 2：DWM 即時視窗縮圖預覽（`DockPreviewWindow`）

* 滑鼠懸停在 Dock 上任何「執行中程式」圖示約 260ms，於該圖示正上方彈出水平排列的視窗預覽卡片列（若該程式開了 3 個視窗就並排顯示 3 張卡片）。
* **技術實作**：
  * 使用非分層視窗（`AllowsTransparency="False"`）＋ Win32 `dwmapi.dll` 的 `DwmRegisterThumbnail` / `DwmQueryThumbnailSourceSize` / `DwmUpdateThumbnailProperties` / `DwmUnregisterThumbnail` 繪製真實 60fps 活體視窗預覽！
  * 每張卡片頂部顯示視窗標題與右上角關閉按鈕 `×`（以溫和的 `WM_CLOSE` 關閉該視窗，絕不粗暴殺進程）。
  * 點擊預覽卡片直接還原並聚焦該視窗、自動收起預覽列；滑鼠移離 Dock 與預覽列 350ms 後自動關閉並即時 `DwmUnregisterThumbnail` 釋放全部縮圖控制代碼（同時納入 `ExitResources` 確保退出零洩漏）。

---

### 模組 3：全螢幕「啟動台（LaunchpadWindow）」

* **觸發方式**：點擊 Dock 上的 🚀 啟動台圖示，或全域快捷鍵（預設 `Alt + L`，可於設定頁自訂）。
* **體驗設計**：
  * 在滑鼠所在螢幕展開半透明磨砂全螢幕覆蓋層（`Topmost`，支援深／淺主題，淡入 140ms）。
  * 頂部居中置放圓角搜尋列（打開即聚焦，直接打字即用 `PinyinHelper` 模糊＋拼音首字母過濾全部項目），搜尋列下方顯示所有收納盒分頁膠囊標籤（`全部`｜`常用`｜`遠端 & 網管`｜`硬體 & 系統工具`…）。
  * 中央大圖示（64px）整齊網格排列，支援鍵盤方向鍵選擇、`Enter` 開啟、`Space` 快速預覽；點擊任何圖示啟動後自動關閉啟動台，點擊背景空白處或按 `Esc` 立即淡出關閉。

---

### 模組 4：主控台「浮動 Dock」設定頁（Start11 Fluent 風格）

* 在 `DashboardWindow` 左側導覽列（`桌面收納盒` 下方）新增 **`浮動 Dock`** 分頁（Fluent 圖示，預設可於引導與主控台開關，**升級既有 1.1.0 使用者預設為關閉，讓使用者主動開啟；新安裝可選擇開啟**）：
  * 頂部 `PageHeader` 含主開關（`開啟`）。
  * 一張溫馨提示卡：「提示：搭配 Windows 系統『自動隱藏工作列』使用效果最佳」（附一鍵開啟系統工作列設定按鈕 `ms-settings:taskbar`）。
  * **視覺樣式選擇卡片**：`經典懸浮玻璃`、`深邃暗黑玻璃`、`極簡平貼膠囊`（純 XAML 向量迷你示意圖）。
  * **位置與隱藏模式**：停靠邊緣（底／左／右）、顯示模式（智慧自動隱藏／永遠自動隱藏／永遠顯示）、多螢幕行為（僅主螢幕／跟隨滑鼠）。
  * **外觀微調滑桿（即時生效）**：基礎圖示大小（36–64px）、波浪放大倍率（1.0×–1.7×）、膠囊透明度。
  * **內建圖示與資料夾堆疊管理**：開關「此電腦、啟動台、動態日曆、主控台、資源回收筒」，管理右側資料夾堆疊清單（新增／移除／排序）。

---

## 3. 6 階段交付計畫（分支 `feat/v1.2-deskdock`）

> 請依序自主執行 Phase 1 → Phase 6，每階段必過 `dotnet build`（0 警告 0 錯誤）＋ `dotnet test`（全過），更新 `PROGRESS.md` 並在 `feat/v1.2-deskdock` 分支 commit，最後建立 PR 等待審查。

### Phase 1：Core 模型、SQLite Schema v4 無損遷移與波浪數學引擎
* 實作 SQLite `SchemaMigrations` 無損新增 Dock 設定、釘選項目表（`dock_items`：一般程式／資料夾堆疊／排序）與遷移測試（確保 1.1.0 DB 零遺失升級）。
* 實作純 Core 模組：
  * `DockMagnification`（餘弦平滑放大曲線、圖示間距、不溢出螢幕寬度計算）
  * `DockAutoHidePolicy`（判斷視窗重疊／最大化／免打擾狀態是否應隱藏）
  * `DockModel`（合併釘選項目與執行中視窗列表、分組去重、保留排序）
* **自檢閘門**：`dotnet build` ＋ `dotnet test` 全過（含放大曲線單調性／對稱性、自動隱藏重疊判斷、合併去重與 DB 無損遷移測試）。

### Phase 2：Win32 層（DWM 縮圖封裝、即時視窗生命週期監聽、Dock 穿透點擊）
* 在 `DeskVault.Win32` 新增：
  * `DwmThumbnailHelper`（封裝 `DwmRegisterThumbnail` / `DwmQueryThumbnailSourceSize` / `DwmUpdateThumbnailProperties` / `DwmUnregisterThumbnail`，全部註冊至 `ExitResources`）
  * `WindowLifecycleWatcher`（`SetWinEventHook` 監聽視窗開啟／關閉／前景變化，去抖回報給 Dock，納入 `ExitResources`）
  * `DockHitTestHelper`（`WM_NCHITTEST` 上方空白區穿透 `HTTRANSPARENT`）與溫和關閉視窗（`PostMessage(WM_CLOSE)`）
* **自檢閘門**：`dotnet build` ＋ `dotnet test` 全過（含 `ExitResources` 釋放與 `SourceAuditTests` 零注入稽核）。

### Phase 3：`DockWindow` 本體（玻璃膠囊、波浪放大、動態日曆、拖放、智慧自動隱藏）
* 實作 `DockWindow`（底／左／右三邊支援、三種玻璃樣式、60fps `CompositionTarget.Rendering` 平滑波浪放大、懸停膠囊氣泡、點擊彈跳動畫、動態即時日曆圖示、執行中圓點、右鍵選單、拖入釘選／拖曳排序／拖出移除／拖檔餵工具、拖檔進回收筒）。
* 實作 `DockEdgeTrigger`（複用 2px 感應條概念）＋ 智慧自動隱藏動畫 ＋ 全螢幕免打擾聯動。
* **自檢閘門**：`dotnet build` ＋ `dotnet test` 全過，沙盒截圖驗證深／淺色懸浮 Dock 與波浪放大渲染。

### Phase 4：DWM 即時視窗預覽（`DockPreviewWindow`）＋ 資料夾堆疊彈窗（`DockStackPopup`）
* 實作非分層 `DockPreviewWindow`（並排顯示同程式多個視窗的 DWM 活體縮圖、標題、點擊聚焦、`×` 關閉、自動釋放縮圖控制代碼）。
* 實作 `DockStackPopup`（點擊右側堆疊圖示向上彈出高不透明度格狀預覽、支援空白鍵呼叫 `QuickPreviewWindow`、一鍵開資料夾）。
* **自檢閘門**：`dotnet build` ＋ `dotnet test` 全過，沙盒截圖驗證堆疊彈窗與預覽窗框架。

### Phase 5：全螢幕啟動台（`LaunchpadWindow`）＋ 主控台「浮動 Dock」設定頁
* 實作 `LaunchpadWindow`（`Alt+L` 或 Dock 🚀 觸發、半透明全螢幕大圖示網格、分類分頁膠囊、即時拼音搜尋、方向鍵導覽＋`Space` 預覽）。
* 主控台新增 Start11 風格的 `DockPage`（含 3 張純 XAML 向量樣式選擇卡片、位置／自動隱藏／多螢幕／大小與放大滑桿／內建圖示與堆疊管理）。
* 補齊三語字典（繁中 / 簡中 / English 100% 同步）、`Alt+L` 快捷鍵設定與系統托盤選單項目。
* **自檢閘門**：`dotnet build` ＋ `dotnet test` 全過（含三語完整性、ASCII `\uXXXX` 與對比度稽核）。

### Phase 6：安全與記憶體洩漏自審、截圖更新、Release 打包與建立 PR
* 全面檢查 DWM 縮圖控制代碼、Hook、動畫計時器零洩漏並全入 `ExitResources`。
* 更新版本號至 `1.2.0`，在沙盒拍攝所有新功能截圖（深／淺色懸浮 Dock、波浪放大、資料夾堆疊、全螢幕啟動台、主控台「浮動 Dock」頁）存至 `docs/screenshots/`，更新三語 README 與 `CHANGELOG.md`。
* 執行 `publish.ps1` 確認 Release build / test（0 警告 0 錯誤）並輸出 `publish\v1.2.0\DeskVault.exe` + `SHA256SUMS.txt`。
* 推送 `feat/v1.2-deskdock` 並以 `gh pr create` 建立指向 `master` 的 **Pull Request**（繁體中文詳細說明、新截圖與人工驗收清單），**停在建立 PR 完成，不要自行 merge！**

---

## 4. 可直接貼給 Claude 的 v1.2 開工提示詞（請在 PR #1 合併進 master 後再啟動！）

```text
請先確認 git checkout master && git pull 並確認工作樹乾淨（包含已合併的 v1.1.0），再完整閱讀 C:\AI\DeskVault\SPEC_V1_2_DOCK.md（並參考附上的懸浮 Dock 視覺風格圖）。

我們要在全新分支 feat/v1.2-deskdock 上打造 DeskVault v1.2「DeskDock 浮動工具列 ＋ DWM 即時預覽 ＋ 資料夾堆疊 ＋ 全螢幕啟動台」。請開啟「全自動一條龍 PR 開發模式」並嚴守紀律：
1. 【分支與 PR】絕不直接改 master；請從最新 master 開出 feat/v1.2-deskdock，依序自主完成 Phase 1 → Phase 6，不要中途停下來問我。每階段必須 0 Error 0 Warning 且 dotnet test 全過才 commit 並更新 PROGRESS.md。全部完成後 push 並用 gh pr create 建 PR 指向 master，不要自行 merge，也不要建 Release。
2. 【關鍵技術避坑】
   - DockWindow 上方預留波浪放大與氣泡標籤的透明空間，並以 WM_NCHITTEST 讓空白區回傳 HTTRANSPARENT 穿透滑鼠點擊。
   - DockPreviewWindow（DWM 即時縮圖）必須使用 AllowsTransparency="False" 的非分層視窗，確保 DwmRegisterThumbnail 在 Win10 LTSC 與 Win11 皆正常顯示。
   - 嚴禁隱藏或劫持 Windows 原生工作列（Shell_TrayWnd）或注入 Explorer；所有新增 Hook 與 DWM 縮圖控制代碼全數納入 ExitResources。
3. 【既有紅線】全程繁體中文回覆；所有 .cs 圖示一律 ASCII \uXXXX；三語（繁中／簡中／English）100% 同步；維持 WCAG AA 對比度；所有測試與截圖只在 %TEMP% 沙盒執行，絕不碰真實桌面或使用者名稱。

請先檢查 master 基線並開分支，直接從 Phase 1 一路做到建立 PR 為止！
```
