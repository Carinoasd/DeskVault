# DeskVault — Windows 全能桌面收納、便箋與智能歸檔管家（最終定版規格書 V1）

> **給 AI 開發者（Claude）的總指令**：
> 請嚴格依照本規格書設計與實作 **DeskVault**。目標使用者是 Windows 重度工程師／網管／硬體玩家（雙螢幕、桌面有大量軟體捷徑、免安裝 `.exe` 工具、`.rdp`、`hosts`、截圖、PDF、韌體 `.bin`/`.zip`、散落資料夾、伺服器續費便箋）。
> **核心原則**：
> 1. **極致好用、Start11 / Win11 設定級視覺質感**：主控台採用現代 Fluent Design 風格（乾淨留白、左側導覽列＋藍色選中指示條、頂部總開關、帶示意預覽圖的選中卡片、底部展開式設定卡；預設清爽淺色主題並支援一鍵切換深色），桌面收納盒與便箋採半透明玻璃質感（淺色霧白／深色磨砂可切）。
> 2. **零破壞與高安全感**：不亂搬免安裝 `.exe`、支援半自動建議模式、動檔前必有 Dry Run 預覽、隨時可批次一鍵 Undo、所有刪除一律走系統資源回收桶。
> 3. **Win10 LTSC 開箱即用**：在 **Windows 10 IoT Enterprise LTSC 2021** 與 **Windows 11** 上免裝外部環境即可獨立執行。

---

## 1. 技術棧、相容性與邊界約束（嚴格遵守）

| 項目 | 指定方案 | 硬性約束與避坑理由 |
| :--- | :--- | :--- |
| **語言與框架** | **C# / .NET 8 / WPF** + `CommunityToolkit.Mvvm` | Windows 原生 Win32/Shell 支援度最高、高畫質圖示與原生拖放最穩定 |
| **UI 元件庫與設計語言** | **`WPF-UI` (`Wpf.Ui` NuGet)** ＋ 自訂 Fluent 卡片樣式 | 原生支援 Win10 LTSC 與 Win11，提供開箱即用的 `FluentWindow`、`NavigationView`、`CardControl`、`CardExpander`、`ToggleSwitch`、`SymbolIcon`。**嚴禁依賴 Win11 專屬 Mica / WinUI 3、Microsoft Store、WebView2 或 WinRT Toast API**；Win10 下主控台自動採柔和淺色底 `#F3F4F8`（深色模式 `#1C1E24`），桌面半透明盒子採 WPF `AllowsTransparency="True"` ＋ 圓角 ＋ 1px 邊框，避免 Win10 模糊拖曳卡頓 Bug |
| **多螢幕與 DPI** | `app.manifest` 宣告 `PerMonitorV2` | 必須完整支援雙螢幕跨不同縮放比（100% / 125% / 150%）；拔除副螢幕時自動將超出螢幕的視窗安全收進主螢幕 |
| **本地資料庫** | **SQLite**（`Microsoft.Data.Sqlite`） | 持久化收納盒／分頁／項目、規則、便箋與到期提醒、歸檔批次歷史、布局快照、搜尋常用度 |
| **中文拼音搜尋** | 純託管 C# 拼音庫（如 `TinyPinyin.Net` 或 `NPinyin`，無原生 DLL 相依） | 支援中文全拼與拼音首字母搜尋（如輸入 `yc` 命中 `远程桌面连接`） |
| **目標框架與建置** | `Core` 用 `net8.0`；`Win32` / `App` 用 `net8.0-windows` ＋ `<EnableWindowsTargeting>true</EnableWindowsTargeting>` | 確保在 Windows 本機可直接 `dotnet run` 實測，即使在 Linux / 雲端環境也能交叉編譯與執行 `Core` 單元測試 |
| **發布方式** | `dotnet publish -c Release -r win-x64 --self-contained true`（另附 `.github/workflows/build.yml` 使用 `windows-latest` 自動編譯產出 Artifacts） | 產出免安裝獨立版，目標電腦無需預裝 .NET Runtime |
| **架構紅線** | **嚴禁劫持或注入 Explorer / WorkerW 進程** | 避免更新崩潰與圖示災難；改採貼底層獨立視窗 ＋ 安全切換原生圖示顯示 |

### 1.1 主控台視覺設計規範（對標 Start11 / Windows 11 設定風格）
主控台（`DashboardWindow`）必須做出高完成度的現代 Fluent 視覺體驗，嚴格遵循以下規範：
* **整體骨架**：無邊框自訂標題列（`FluentWindow`，左上角小圖示、右上角現代化最小化／最大化／關閉按鈕）；左側固定 220px 導覽列（`NavigationView`），每個項目為「Fluent 圖示 ＋ 名稱」，選中項有淡色圓角底塊與左側 **3px 垂直圓角藍色指示條（`#005FB8`）**。
* **右側內容區**：充足留白（Padding `32,24`），頂部為 `28px SemiBold` 大標題，標題下方左側為簡潔引導副標、右側放置該模組的**主開關（`開啟 [● ]` 藍色膠囊 `ToggleSwitch`）**。
* **視覺化樣式選擇卡片（Visual Selector Cards）**：
  * 類似 Start11 的樣式格網：圓角 `8px` 純白卡片（深色模式 `#272A30`）、1px 淡灰邊框，內部上方為柔藍底 `#E8EFF7` 的**純 XAML 向量迷你示意圖（Wireframe Preview，高 DPI 永不模糊）**，下方為粗體標題與兩行以內的淡灰說明。
  * **選中態**：顯示 `2px` Fluent 藍邊框（`#005FB8`）與卡片右下角藍色打勾圖示 `✓`。
  * 應用位置：
    1. **收納盒樣式頁**：提供視覺化預覽卡讓使用者一鍵套用風格（如 `左側分頁單盒（最露桌布）`、`雙欄經典工具盒`、`極簡折疊細條`、`左右對稱雙區`、`自由多盒`）。
    2. **自動歸檔頁**：視覺化模式選擇卡（`半自動建議模式（推薦）`、`全自動靜默模式`、`僅手動大掃除`）。
    3. **外觀主題頁**：視覺化質感選擇卡（`清新霧白玻璃`、`深邃暗黑磨砂`、`高透桌布優先`）。
* **底部設定操作卡（`CardControl` / `CardExpander`）**：滿寬圓角卡片，左側 Fluent 圖示、中間主標題＋淡灰小字副標、右側放箭頭 `>`、開關或下拉選單（例如「調整顏色、透明度、圖示大小等細節設定 >」）。
* **淺色／深色雙主題**：主控台預設採清爽明亮的 **Fluent 淺色模式**（與 Start11 / Win11 設定一致），設定頁可一鍵切換「淺色 / 深色 / 跟隨系統」；桌面收納盒與便箋盒則支援獨立選擇「霧白半透明」或「深色半透明」以搭配任意桌布。

### 明確 Out of Scope（V1 不做，守住品質）
* 不做雲端帳號同步或跨裝置連線
* 不內嵌重型本地 AI / OCR 模型（維持輕量體積與 Win10 LTSC 相容）
* 不做系統硬體監控（CPU / 網速 / 溫度，避免與現有工具重複）
* 不做完整 Windows 檔案總管替代品

---

## 2. 完整功能模組規格（V1 全部必做）

### 模組 A：分頁式桌面半透明「收納盒（Tabbed Shelf Boxes）」

1. **零破壞虛擬收納 ＋ 兩種盒體模式**
   * 掃描 `%USERPROFILE%\Desktop`（個人桌面）與 `C:\Users\Public\Desktop`（公用桌面）。
   * **虛擬分組模式（預設）**：收納軟體捷徑（`.lnk`/`.url`）、免安裝 `.exe`、`.rdp`、`hosts` 等，**僅記錄實體路徑參照，絕對不搬移實體 `.exe` 位置**，保護免安裝軟體的同目錄設定檔與 DLL。
   * **資料夾映射模式（Folder Portal）**：直接即時映射單一實體資料夾（例如「暫存收件匣」或「桌面歸檔」），檔案增刪即時同步。
2. **分頁（Tabs）與智慧分箱**
   * 每個收納盒支援 **單頁** 或 **多分頁切換**（例如螢幕左側只需擺 1 個盒子，頂部切 `[常用 | 網管遠端 | 硬體燒錄 | 設計開發]`，把桌布空間最大化還給使用者）。
   * 支援分頁新增、改名、排序，以及**把項目拖到分頁標籤上懸停 300ms 自動切換並移入該分頁**。
   * 首次啟動內建「一鍵智慧分類」引擎（使用者預覽微調後套用）：
     * `遠端 & 網管`：putty, vnc, winscp, rdp, winbox, proxifier, v2ray, clash, todesk, hosts, zabbix, tftpd, best trace, wireguard, wireshark, navicat, sqlyog, workbench...
     * `硬體 & 系統工具`：ch341, xgpro, neoprogrammer, rufus, ultraiso, etcher, diskgenius, chipgenius, crystaldisk, aida64, dism, flashtool, winhex, mcp2221, niimbot, as ssd, hfs...
     * `開發 & 設計`：photoshop, after effects, premiere, illustrator, audition, lightroom, coreldraw, idea, webstorm, android studio, vscode, arduino, altium, mastercam, bambu, vmware, screentogif, gifcam, waifu2x...
     * `日常 & 通訊`：qq, wechat, 微信, 64gram, telegram, potplayer, vlc, steam, 網盤, chrome, edge...
     * `暫存收件匣`：未達冷卻期的散落工作檔。
3. **極致順手的原生操作手感**
   * **盒內資料夾鑽入**：點擊盒內資料夾項目可直接在當前盒子內展開瀏覽子目錄（頂部顯示路徑麵包屑與「返回上一層」按鈕）；滑鼠中鍵或右鍵可開系統檔案總管。
   * **雙向原生拖放（Drag & Drop）**：
     * 外部檔案拖到盒內某個**資料夾圖示**上 → 高亮外框提示，放開即搬移進去（按住 `Ctrl` 為複製，搬移同樣寫入 Undo 歷史）。
     * 外部檔案拖到盒內某個 **`.exe` / `.lnk` 工具圖示**上 → 高亮提示「以 XXX 開啟」，放開即把檔案路徑作為參數啟動該工具。
     * 盒內任何檔案／資料夾可直接拖出到 QQ、瀏覽器、檔案總管（標準 `DataFormats.FileDrop`）。
     * 盒子之間支援拖拉搬移項目。
   * **記住以系統管理員執行 ＆ 自訂開啟方式**：
     * 任一項目右鍵可勾選「**總是以系統管理員身分執行**」（`UseShellExecute = true, Verb = "runas"`），圖示右下角顯示迷你盾牌標記，左鍵點擊直接提權啟動（適合 `Dism++`、`DiskGenius`、`Rufus`、`WinHex`）。
     * 支援針對特殊檔（如無副檔名的 `hosts`、`grub.cfg`）設定「**自訂開啟程式**」（如指定記事本 / VS Code / Notepad++ 並可搭配提權）。
   * **斷鏈與外接硬碟保護**：
     * 背景非同步驗證項目路徑是否存在；拔除隨身硬碟或原檔暫時不存在時，圖示轉為 **40% 灰階半透明＋小斷鏈標記**（懸停提示「路徑暫時離線」），**絕不自動刪除項目**，接回後自動恢復。
   * **貼底、折疊、磁吸與版面快照（取代 IconRestorer）**：
     * Win32 `WS_EX_TOOLWINDOW` + `WM_WINDOWPOSCHANGING` 維持 `HWND_BOTTOM` 貼在桌布層；不進 Alt+Tab、不搶焦點。
     * **捲簾折疊（Roll-up）**：雙擊標題列或啟用自動折疊，收合成 32px 標題細條；滑鼠移入（150ms 防誤觸）平滑展開，移出自動收合。
     * 自由拖曳與四角縮放，支援 **8px 網格與鄰近盒子邊緣磁吸**、鎖定排版防誤拖。
     * 支援命名版面快照（記錄多螢幕解析度組合與每個盒子／便箋座標），螢幕切換時自動套用對應布局或做邊界安全修正。
   * **原生桌面圖示安全開關**：
     * 一鍵或快捷鍵 `Alt + H` 切換隱藏／顯示原生桌面圖示與收納盒。
     * 正常退出程式時，若原生圖示是由本軟體隱藏的，預設**自動恢復顯示原生圖示**（可在設定關閉），絕不讓使用者覺得桌面空了。

---

### 模組 B：透明風格「便箋與到期提醒盒（Sticky & Countdown Notes）」
取代桌面上突兀的系統黃色便箋，採用與收納盒一致的半透明玻璃質感（支援霧白／深色磨砂切換）、貼底層、可拖拉縮放折疊、可與收納盒同步透過 `Alt + H` 隱藏。

1. **多便箋盒支援**：可建立多個便箋盒（如「伺服器與續費」「追番與待辦」），所有內容即時自動寫入 SQLite。
2. **雙模式內容**：
   * **待辦／自由備忘模式**：支援純文字筆記與可點擊勾選的 CheckBox 清單（勾選後自動淡化刪除線，支援一鍵整理已完成項目）。
   * **到期日／週期提醒卡片模式**（專治伺服器續費、每月會員領取）：
     * 欄位：標題、金額／備註（選填）、目標日期、重複週期（單次 / 每月固定日 / 每年）。
     * 自動顯示「剩餘 X 天」與進度條；剩餘 `≤ 7 天` 變橘色警示、`≤ 3 天` 或過期變紅色警示；開機啟動時自動檢查即將到期項目並在右下角彈輕量提醒。
     * 點擊「已完成／已續費」：若是週期項目，自動將目標日期順延到下一個週期！

---

### 模組 C：螢幕邊緣「檔案暫存架（Drop Shelf — Windows 版 Dropover）」
解決在 QQ、瀏覽器、多個資料夾間反覆切換拖放多個檔案的痛點。

1. **零 Hook 雙重喚出機制**
   * **螢幕邊緣拖曳自動滑出**：在螢幕左／右邊緣（可在設定選邊與開關）放置一條 2px 寬的透明 `Topmost` 感應條（`AllowDrop="True"`），僅在系統原生拖放檔案碰觸邊緣並停留 250ms 時自動滑出暫存架（完全不需不穩定的全域滑鼠 Hook！）。
   * **全域快捷鍵喚出**：預設 `Alt + W` 在滑鼠游標附近直接彈出／隱藏暫存架。
2. **超實用暫存操作**
   * 可從不同資料夾連續拖入多批檔案／圖片（僅存參照，不動原檔），顯示檔案縮圖、檔名、總數與總大小。
   * **一鍵全部拖出 / 單檔拖出**：切到 QQ 或目標資料夾後直接拖過去（標準 `FileDrop`）。
   * **一鍵複製全部檔案到剪貼簿**：點一下直接去 QQ / 微信按 `Ctrl + V` 貼出傳送。
   * **一鍵打包成 `.zip` 並拖出**：把暫存架裡的十幾個零散檔案瞬間打成一個暫存壓縮檔方便傳送。
   * 支援釘選不自動隱藏、移出單項、清空托盤。

---

### 模組 D：帶「冷卻期」與「建議模式」的 Hazel 自動歸檔引擎

1. **三種運行模式（可全域設定，預設推薦「半自動建議模式」）**
   * **半自動建議模式（Suggest — 預設）**：偵測到超過冷卻期的閒置雜檔時**不擅自搬動**，僅在右下角跳輕量提示「桌面累積了 N 個閒置檔案，要檢視預覽並一鍵整理嗎？」，點下去直接進 `DryRunPreviewDialog`。
   * **全自動模式（Auto）**：符合條件且超過冷卻期自動靜默歸檔，並在右下角彈附「一鍵撤銷」的輕量通知。
   * **手動模式（Manual）**：僅於使用者手動觸發大掃除時執行。
2. **冷卻期（Grace Period）與寫入保護**
   * 每條規則可設定冷卻時間（預設 3～5 天）：檔案建立時間與最後修改時間均超過冷卻期才命中，保護正在編輯的工作檔。
   * 手動大掃除時可勾選「套用冷卻期」或「忽略冷卻期（全部掃描）」。
   * `FileSystemWatcher` ＋ Debounce 2 秒 ＋ 每 10 分鐘排程掃描 ＋ 檔案獨佔鎖檢查（`FileShare.None` 探測，寫入中自動延後）＋ 忽略暫存副檔名（`.crdownload`, `.part`, `.tmp`, `.download`, `.partial`, `~$*`）。
   * **禁止自動修改 `C:\Users\Public\Desktop`**；可自行新增監控 `Downloads` 或其他資料夾。
3. **最高優先級「全域白名單」**
   * 預設永不自動移動或刪除：`.lnk`, `.url`, `.exe`, `.rdp`, `.ini`, `hosts`, `desktop.ini`，以及所有被「釘選豁免（Pinned）」的項目。
4. **開箱即用工程師預設規則包**（歸檔根目錄預設 `%USERPROFILE%\Documents\DeskVault_Archive`，首次引導可自選至 D 槽等）
   * **截圖與圖片**：`Snipaste_*`, `QQ圖片*`, `QQ图片*`, `IMG*`, `photo_*` 或 `.png/.jpg/.jpeg/.webp/.gif/.bmp` → `{ArchiveRoot}\圖片截圖\{YYYY-MM}\`（冷卻 3 天）
   * **文件與表格**：`.pdf/.doc/.docx/.xls/.xlsx/.ppt/.pptx/.txt/.md/.csv` → `{ArchiveRoot}\文件\{YYYY-MM}\`（冷卻 5 天）
   * **工程、韌體與壓縮包**：`.bin/.hex/.img/.iso/.step/.stp/.cfg/.conf/.bat/.sh/.zip/.7z/.rar/.tar/.gz` → `{ArchiveRoot}\工程與壓縮包\{YYYY-MM}\`（冷卻 5 天）
   * **過期桌面資料夾**（預設關閉）：超過 14 天未修改的散落資料夾 → `{ArchiveRoot}\舊資料夾\{YYYY-MM}\`
   * **Downloads 過期安裝包**（預設關閉）：超過 14 天的 `.msi/.exe` → 移至**系統資源回收桶**
5. **視覺化規則編輯器**
   * 卡片式積木編輯（支援 `AND` / `OR` 條件：類型、副檔名集合、檔名包含／開頭／結尾／正則、未修改天數、檔案大小）。
   * 動作：移動到路徑（支援 `{YYYY}`, `{MM}`, `{DD}`, `{EXT}` 變數）、重新命名（`{NAME}`, `{YYYYMMDD}`, `{EXT}`）、加入指定收納盒、移至系統資源回收桶。
   * 支援拖曳排優先序 ＋ 「命中後停止後續匹配（Stop Processing）」防迴圈。

---

### 模組 E：安全感三件套 ＋ 清理雙寶（重複檔 & 大檔雷達）

1. **Dry Run 強制預覽視窗**：每次手動整理或從建議模式進入前，逐筆列出 `[✓] 檔名 | 原路徑 → 目標路徑 | 命中規則`，可自由取消勾選，按確認才動檔。
2. **批次歷史 ＋ 一鍵撤銷（Batch Undo）**：SQLite 記錄每次操作批次與明細，支援「整批復原」與「單檔復原」；原路徑衝突時安全改名為 `檔名 (復原).ext`，絕不覆蓋。
3. **檔案操作防踩雷底線**：
   * 同名衝突預設自動編號 `檔名 (2).ext`（或跳過），**永不靜默覆蓋**。
   * **安全跨磁碟搬移**：不同磁碟區採 Copy 至目標暫存檔 → 校驗大小 → 原子改名 → 刪除原檔。
   * 所有「刪除」強制呼叫 Win32 `SHFileOperation`（`FO_DELETE` + `FOF_ALLOWUNDO`）送進系統資源回收桶。
   * 單檔權限不足或被鎖定時記錄 `Skipped` 並繼續，絕不崩潰中斷整批任務。
4. **重複檔偵測與清理（Duplicate Cleaner）**
   * 掃描範圍可選桌面、Downloads、歸檔資料夾或自訂目錄。
   * **三段式高速比對**：① 按檔案大小分組排除唯一大小 → ② 同大小只讀前 4KB ＋ 後 4KB 做局部 SHA256 → ③ 局部一致者才做完整流式 SHA256 確認 100% 內容相同。
   * 結果依重複群組呈現，自動建議「保留最新或路徑最短的一份、勾選其餘副本」，顯示可釋放總空間，確認後送進系統資源回收桶。
5. **大檔雷達（Large File Radar）**
   * 非同步掃描桌面、Downloads 與歸檔目錄，即時呈現 Top 50 肥大檔案（揪出遺忘的 `.iso`/`.img`/`.zip`），附視覺大小佔用條、副檔名標籤與最後修改日，支援一鍵「開啟所在資料夾」「移至歸檔」「進資源回收桶」。

---

### 模組 F：拼音極速搜尋列 ＋ 自訂輕量通知 ＋ 托盤與首次引導

1. **全域極速搜尋列（預設 `Alt + Q`，可自訂）**
   * **同時搜尋三來源**：① 收納盒內所有軟體工具（含自訂別名）② 桌面現有檔案與資料夾 ③ **SQLite 歷史中所有「曾經被自動歸檔走」且目前存在的檔案**。
   * **支援中文拼音首字母 ＋ 子字串模糊匹配 ＋ Frecency（頻率×近期度）加權排序**。
   * 快捷操作：`Enter` 開啟、`Shift + Enter` 管理員身分開啟、`Ctrl + Enter` 檔案總管定位、`Ctrl + C` 複製路徑、`Tab` 展開內聯動作選單、`Esc` 關閉。
2. **Win10 LTSC 相容自訂右下角浮動通知（`FloatingToastWindow`）**
   * 獨立無邊框 WPF 視窗（`ShowActivated="False"` 不搶焦點），右下角滑出，5 秒自動淡出（滑鼠移入暫停倒數），內嵌可點擊動作按鈕（如 `[預覽整理]` / `[查看]` / `[一鍵撤銷]`）。
3. **系統列（System Tray）與開機自啟**
   * 托盤選單：開啟主控台、召喚極速搜尋 (`Alt+Q`)、召喚暫存架 (`Alt+W`)、立即預覽大掃除、顯示/隱藏全部盒子與便箋 (`Alt+H`)、切換原生桌面圖示、暫停自動歸檔（1 小時 / 今天）、退出（安全恢復原生圖示）。
   * 開機自啟寫入 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`。
4. **30 秒首次啟動引導精靈（Onboarding Wizard）**
   * Step 1：選擇歸檔根目錄（預設建議空間充足的磁碟）。
   * Step 2：自動掃描現有桌面，展示智慧分箱建議（可勾選調整分頁／盒子）＋ 建議建立一個「待辦與續費便箋盒」。
   * Step 3：選擇歸檔模式（推薦「半自動建議模式」或「全自動模式」），按下「開始使用」立刻生效！

---

## 3. 推薦專案架構

```text
DeskVault.sln
├── src/
│   ├── DeskVault.Core/                  # 純業務邏輯（零 WPF 相依，完整單元測試）
│   │   ├── Models/                      # ShelfBox, ShelfTab, ShelfItem, StickyNote, CountdownItem, TidyRule, HistoryBatch, LayoutSnapshot, AppSettings
│   │   ├── Rules/                       # RuleEvaluator, DefaultRulePresets, FilenameTemplateResolver, AutoCategorizer
│   │   ├── Engine/                      # TidyExecutor (DryRun/Execute/Undo), FileWatcherService, CooldownScheduler
│   │   ├── Cleaners/                    # DuplicateScanner (3-stage hash), LargeFileScanner
│   │   ├── Search/                      # UnifiedSearchService, PinyinHelper, FrecencyRanker
│   │   └── Storage/                     # SqliteRepository + SchemaMigrations
│   ├── DeskVault.Win32/                 # 所有 P/Invoke 與 Win32 互動隔離層
│   │   ├── DesktopLayerHelper.cs        # HWND_BOTTOM 貼底、WS_EX_TOOLWINDOW、PerMonitorV2 多螢幕邊界 Clamp
│   │   ├── NativeIconToggle.cs          # 安全隱藏／還原 Windows 原生桌面圖示
│   │   ├── ShellIconExtractor.cs        # 高畫質圖示提取與本地磁碟/記憶體快取
│   │   ├── RecycleBinHelper.cs          # SHFileOperation 送至資源回收桶
│   │   ├── GlobalHotkeyManager.cs       # RegisterHotKey (Alt+Q / Alt+W / Alt+H 自訂)
│   │   ├── FileLockChecker.cs           # 鎖定探測與安全跨磁碟搬移
│   │   ├── ProcessLauncher.cs           # 普通開啟 / runas 提權 / 自訂開啟程式 / 拖檔帶參數啟動
│   │   └── StartupManager.cs            # HKCU Run 開機自啟
│   └── DeskVault.App/                   # WPF 現代 Fluent UI 層 (MVVM + WPF-UI)
│       ├── app.manifest                 # PerMonitorV2 DPI Awareness
│       ├── Views/
│       │   ├── ShelfBoxWindow.xaml      # 分頁收納盒（折疊、磁吸、資料夾鑽入、拖放）
│       │   ├── StickyNoteWindow.xaml    # 半透明便箋與到期倒數提醒盒
│       │   ├── DropShelfWindow.xaml     # 螢幕邊緣暫存架 ＋ EdgeTriggerWindow (2px 邊緣感應條)
│       │   ├── DashboardWindow.xaml     # Start11 風格 Fluent 主控台（7 大導覽頁＋視覺預覽卡片）
│       │   ├── DryRunPreviewDialog.xaml # 大掃除預覽勾選確認視窗
│       │   ├── QuickSearchWindow.xaml   # Alt+Q 拼音＋Frecency 極速搜尋框
│       │   ├── FloatingToastWindow.xaml # 右下角自訂輕量通知（支援撤銷按鈕）
│       │   └── OnboardingWizard.xaml    # 30 秒首次引導精靈
│       ├── ViewModels/
│       └── Themes/                      # Fluent 淺色／深色雙主題 ＋ 霧白／磨砂半透明盒體樣式
└── tests/
    └── DeskVault.Core.Tests/            # xUnit 完整單元測試
```

---

## 4. 7 階段全自動交付路線圖（連續執行＋每階段自檢閘門）

> 請 Claude **自主從 Phase 1 一路連續執行至 Phase 7，中間不要停下來等使用者回覆**。
> 每完成一個 Phase 必須通過「自檢閘門」：執行 `dotnet build` 與 `dotnet test` 確認 **0 Error、所有測試通過**，並更新專案根目錄的 `PROGRESS.md`（記錄已完成 Phase、新增檔案、測試結果與已知事項），再自動進入下一個 Phase。若中途遇編譯或測試失敗，必須自行修復至全數通過才可前進。

### Phase 1：Core 核心引擎、SQLite、清理掃描器與單元測試
* 建立 Solution 與三層專案，實作 SQLite Schema（盒子／分頁／項目／便箋／到期提醒／規則／歷史批次／布局快照）、`RuleEvaluator`（含冷卻期、白名單、範本變數）、`TidyExecutor`（DryRun / Execute / Batch Undo / 衝突編號 / 跨磁碟搬移）、`RecycleBinHelper`、`FileLockChecker`、`DuplicateScanner`（三段雜湊）、`LargeFileScanner`、`PinyinHelper` + `FrecencyRanker`。
* **自檢閘門**：`dotnet build` 零錯誤，`dotnet test` 全數通過（覆蓋冷卻期、白名單保護、同名改名、跨目錄搬移＋Batch Undo、暫存檔忽略、重複檔三段比對、拼音首字母匹配）。

### Phase 2：分頁桌面收納盒與多螢幕 Win32 層（`ShelfBoxWindow`）
* 完成 `app.manifest` (`PerMonitorV2`)、Win32 貼底與多螢幕邊界修正、`ShellIconExtractor` 快取、`ProcessLauncher`（含 `runas` 管理員與自訂開啟器）、`NativeIconToggle`（含退出自動恢復）。
* 實作 `ShelfBoxWindow`：多分頁切換、折疊捲簾 Hover 展開、8px 磁吸縮放、鎖定排版、盒內資料夾鑽入展開、雙向原生拖放（拖檔進資料夾 / 拖檔餵給 `.exe` / 拖出到外部 / 跨分頁拖拉）、斷鏈灰顯、小盾牌標記、右鍵選單、布局快照儲存還原。
* **自檢閘門**：`dotnet build` ＋ `dotnet test` 通過；XAML 綁定與資源鍵全數檢查無遺漏。

### Phase 3：透明便箋與到期倒數提醒盒（`StickyNoteWindow`）
* 實作與收納盒視覺完全一致的 `StickyNoteWindow`（貼底、折疊、磁吸、隨 `Alt+H` 隱藏）。
* 實作純文字／CheckBox 待辦清單與到期日／週期倒數卡片（橘紅預警、已完成自動順延下期、SQLite 即時自動存檔）。
* **自檢閘門**：`dotnet build` ＋ `dotnet test` 通過（含便箋與到期週期順延單元測試）。

### Phase 4：螢幕邊緣檔案暫存架（`DropShelfWindow` + `EdgeTriggerWindow`）
* 實作左右螢幕邊緣 2px 透明 `Topmost` 原生 `AllowDrop` 感應條（拖檔碰邊停留 250ms 滑出）與 `Alt+W` 快捷鍵喚出。
* 實作多批檔案累積暫存、單檔／全部拖出（`FileDrop`）、一鍵複製檔案到剪貼簿、一鍵打包成暫存 `.zip` 拖出、釘選與清空。
* **自檢閘門**：`dotnet build` ＋ `dotnet test` 通過（含打包暫存 `.zip` 與檔案參照佇列測試）。

### Phase 5：Fluent 主控台、規則編輯器、Dry Run、歷史 Undo、重複檔與大檔雷達
* 嚴格依照第 1.1 節的 Start11 / Win11 設定風格（並參考附上之 Start11 控制台截圖），使用 `WPF-UI` (`FluentWindow` + `NavigationView` + `CardControl` + `ToggleSwitch` + 純 XAML 向量示意圖預覽選擇卡) 實作 `DashboardWindow` 全部 7 個側邊導覽頁：
  1. **桌面收納盒**（含主開關、視覺化布局樣式預覽卡片、外觀細節設定展開卡、多螢幕快照管理）
  2. **自動歸檔**（含主開關、建議／全自動／手動三種模式預覽卡、一鍵預覽大掃除串接 `DryRunPreviewDialog`、工程師預設規則包 ＋ 視覺化積木編輯器）
  3. **便箋與暫存架**（管理便箋盒、到期提醒列表、螢幕邊緣暫存架熱區開關與邊緣選擇）
  4. **重複檔清理**（三段雜湊掃描、分組預覽、智慧保留建議、送進回收桶）
  5. **大檔雷達**（Top 50 視覺佔用條、篩選與快速清理）
  6. **操作歷史與復原**（依批次瀏覽、整批／單檔一鍵 Undo）
  7. **設定與備份**（淺色／深色主題切換、歸檔根目錄、全域快捷鍵、白名單管理、開機自啟、設定匯出匯入與關於）
* **自檢閘門**：`dotnet build` ＋ `dotnet test` 通過；確認每個頁面按鈕與指令都已真實串接 ViewModel（禁止空按鈕或 `NotImplementedException`）。

### Phase 6：背景守護、拼音極速搜尋（`Alt+Q`）、系統托盤與自訂浮動通知
* 接入 `FileSystemWatcher` ＋ Debounce ＋ 10 分鐘冷卻期排程器（完整支援「半自動建議」「全自動」「手動」三模式）。
* 實作 `QuickSearchWindow`（`Alt+Q` 召喚、同步搜尋盒子／桌面／歷史已歸檔檔、拼音首字母＋Frecency 排序、`Tab` 內聯動作）。
* 實作 System Tray 托盤選單與 Win10 LTSC 100% 相容的右下角 `FloatingToastWindow`（含 `[預覽整理]` / `[查看]` / `[一鍵撤銷]` 按鈕，以及開機到期提醒推播）。
* **自檢閘門**：`dotnet build` ＋ `dotnet test` 通過（含 `UnifiedSearchService` 三來源搜尋與防抖測試）。

### Phase 7：首次啟動引導精靈、Win10 LTSC 審計、獨立打包與總驗收報告
* 實作 30 秒 `OnboardingWizard`（選歸檔位置 → 自動掃描桌面產生智慧分箱與便箋預覽 → 選運行模式）。
* 補齊全域未捕獲例外攔截與滾動日誌（`%LocalAppData%\DeskVault\logs\`），全面審計移除所有 `TODO`、`NotImplementedException`、空佔位實作與非 Win10 LTSC 相容 API。
* 撰寫 `publish.ps1` 與 `.github/workflows/build.yml`（`windows-latest`），實際執行 `dotnet publish -c Release -r win-x64 --self-contained true` 產出免安裝可執行檔，並撰寫 `README.md` 與 `DELIVERY_REPORT.md`（列出測試摘要、可執行檔位置、建議使用者起床後優先試玩的功能清單）。
* **自檢閘門**：全方案 `dotnet build -c Release` 零錯誤、`dotnet test -c Release` 全數通過、`dotnet publish` 成功產出 `DeskVault.exe`。

---

## 5. 可直接貼給 Claude 的「睡覺掛機一條龍」開場提示詞

```text
請先完整閱讀 SPEC.md（並參考附上的 Start11 控制台截圖作為主控台視覺標準）。我們要從頭完整打造 DeskVault（C# / .NET 8 / WPF，相容 Windows 10 IoT Enterprise LTSC 2021 與 Windows 11）。

我現在要去睡覺了，請你開啟「全自動一條龍模式」，遵守以下最高紀律一路完成全部作業：
1. 【全程不中斷】請自主依序從 Phase 1 一路做到 Phase 7，不要在階段之間停下來詢問我或等待確認。
2. 【每階段強制自檢】每個 Phase 完成後，必須實際執行 dotnet build 與 dotnet test，修到 0 Error 且全部測試通過後，更新 PROGRESS.md 記錄進度，再立刻進入下一個 Phase。
3. 【禁止偷工減料】全專案嚴禁留下 TODO、NotImplementedException、假資料或沒接邏輯的空按鈕；主控台必須嚴格對標附圖的 Start11 / Win11 Fluent 風格（使用 WPF-UI，預設清爽淺色主題並支援深色切換、左側藍色指示條、頂部主開關、純 XAML 向量預覽選擇卡片、底部展開設定卡）。
4. 【安全測試紅線（極重要）】執行任何自動化測試時，絕對禁止對我真實的 Windows 桌面（%USERPROFILE%\Desktop）或真實檔案執行搬移／刪除測試！所有測試檔案一律建立在獨立臨時沙盒目錄（如 %TEMP%\DeskVault_TestSandbox）並於測試結束後清理；絕對不要隱藏我目前的原生桌面圖示。
5. 【架構紅線】絕不劫持 Explorer/WorkerW、絕不依賴 Win11 專屬 Mica / WebView2 / WinRT Toast、絕不直接 File.Delete 使用者檔案（刪除一律進系統資源回收桶）、絕不擅自搬移免安裝 .exe 原檔。
6. 【最終交付】全部 7 個 Phase 完成後，實際執行 dotnet publish -c Release -r win-x64 --self-contained true 產出免安裝版 DeskVault.exe，並寫一份 DELIVERY_REPORT.md 給我起床後看（含測試通過數、輸出執行檔路徑與驗收清單）。

請先檢查環境（dotnet --info），然後直接開始 Phase 1，一路做到 Phase 7 完成為止！
```
