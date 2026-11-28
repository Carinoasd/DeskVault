# DeskVault — Windows 全能桌面收納、便箋與智能歸檔管家

DeskVault 把散落的捷徑、免安裝工具、截圖、文件與續費提醒，收進半透明的分頁收納盒與便箋，並以「冷卻期＋建議模式＋Dry Run＋一鍵撤銷」安全地自動歸檔桌面雜檔。

- **框架**：C# / .NET 8 / WPF ＋ WPF-UI（Fluent）＋ CommunityToolkit.Mvvm ＋ SQLite
- **相容**：Windows 10 IoT Enterprise LTSC 2021、Windows 10、Windows 11（不使用 Mica、WebView2、WinRT Toast）
- **語言**：繁體中文／简体中文／English，首次啟動依系統語言自動選擇，可在「設定與備份」即時切換

![主控台](docs/screenshots/01-dashboard-shelves.png)

## 下載與執行

`publish\win-x64\DeskVault.exe` 是免安裝的單一執行檔（內含 .NET 8 執行階段），雙擊即可使用。
資料儲存在 `%LocalAppData%\DeskVault\`（SQLite 資料庫、圖示快取、日誌）。

## 功能總覽

| 模組 | 重點 |
|---|---|
| 分頁收納盒 | 虛擬分組（只存參照，不搬 .exe）與資料夾映射；多分頁；資料夾鑽入＋麵包屑；斷鏈灰階；總是以管理員執行（小盾牌）；自訂開啟程式；捲簾折疊、8px 網格＋磁吸、鎖定；多螢幕版面快照；新盒子的高度依項目行數自動貼合（最低 140px、最高螢幕可用高度 65%），選單另有「貼合內容高度」 |
| 收納盒拖曳 | 同分頁內拖曳排序（插入線指示，順序存入 SQLite）；拖到其他分頁標籤或其他收納盒（Ctrl 為複製參照），停在分頁上 0.4 秒自動切換、停在折疊的盒子上自動展開；拖曳時圖示跟著游標、清單靠邊自動捲動；外部檔案拖到資料夾圖示中央為搬入（Ctrl 複製）、拖到工具圖示中央為帶參數開啟、拖到圖示之間為加入參照；拖出到檔案總管或聊天軟體為標準檔案（參照與免安裝工具只允許複製／連結） |
| 便箋與到期提醒 | 備忘、勾選待辦（整理已完成）、到期卡片（剩餘天數、≤7 天橘、≤3 天紅、已續費自動順延下期）、開機提醒 |
| 檔案暫存架 | 螢幕最外側 2px 感應條（拖放停留 250ms 滑出，無全域 Hook）、`Alt+W`；累積多批檔案、全部／單檔拖出、複製到剪貼簿、打包 ZIP |
| 自動歸檔 | 建議／全自動／手動三模式、冷卻期、鎖定檔延後、暫存檔忽略、全域白名單＋釘選豁免、工程師預設規則包、積木式規則編輯器、Dry Run 強制預覽、整批／單檔 Undo |
| 清理雙寶 | 重複檔三段雜湊（大小 → 前後 4KB → 完整 SHA256）、大檔雷達 Top 50；刪除一律進資源回收桶 |
| 極速搜尋 | `Alt+Q`；收納盒工具＋桌面＋已歸檔檔案；拼音首字母（`yc` → 远程桌面连接）、模糊比對、Frecency 排序 |
| 系統列 | 主控台、搜尋、暫存架、立即預覽大掃除、顯示／隱藏盒子（`Alt+H`）、「隱藏 Windows 原生桌面圖示」開關、暫停歸檔、退出（自動恢復原生圖示） |
| 主控台 | Start11 風格 7 頁；淺色／深色即時切換，WPF-UI 表面一律改用不透明高對比色，所有 Fluent 視窗（含精靈與對話框）與 DWM 標題列同步換色；主按鈕在兩種主題都是亮藍底白字（對比度 ≥ 4.5:1）；設定頁的選中卡片永遠跟著實際設定 |

## 安全設計

- 絕不劫持或注入 Explorer／WorkerW：盒子是獨立的 `WS_EX_TOOLWINDOW` 視窗，以 `WM_WINDOWPOSCHANGING` 固定在 `HWND_BOTTOM`。
- 原生桌面圖示只用 `ShowWindow` 切換，退出時自動恢復；Explorer 重啟後依開關重新套用。開關在引導精靈最後一步、主控台「桌面收納盒」頁最上方、收納盒「…」選單與系統列選單，皆附「收納盒僅為參照，請勿手動刪除原桌面檔案」提醒；沙盒執行（`DESKVAULT_DESKTOP`）只記錄開關，絕不動到真實桌面。
- 系統列〔退出〕有保底：WPF 自己的關閉流程若丟出例外（例如執行中的 exe 被改名或覆蓋，關閉時要載入的元件讀不到），DeskVault 仍會恢復原生圖示、儲存並結束；10 秒內沒關完則由看門狗恢復原生圖示並結束。更新版本前請先退出，不要在執行中改名或覆蓋 exe。
- 任何刪除都走 `SHFileOperation(FO_DELETE + FOF_ALLOWUNDO)` 送進資源回收桶。
- 搬移永不覆蓋（`檔名 (2).ext`），跨磁碟採「複製 → 校驗大小 → 原子改名 → 移除來源」；復原遇到同名改為 `檔名 (復原).ext`。
- 公用桌面永不自動修改；`.lnk/.url/.exe/.rdp/.ini/hosts/desktop.ini` 與釘選項目永不自動移動。
- 收納盒中的工具參照拖出時只允許「複製／連結」，避免檔案總管誤搬免安裝工具原檔。
- 把檔案拖給 `.bat/.cmd/.lnk` 時，所有參數加引號並拒絕 `% ! ^ "` 等 cmd 特殊字元。

## 專案結構

```
DeskVault.sln
├─ src/DeskVault.Core     純業務邏輯（net8.0，無 WPF 相依）：模型、規則、歸檔引擎、清理、搜尋、SQLite
├─ src/DeskVault.Win32    P/Invoke 隔離層：貼底、多螢幕、原生圖示、Shell 圖示、回收桶、快捷鍵、托盤…
├─ src/DeskVault.App      WPF + WPF-UI 介面（MVVM）、三語 ResourceDictionary
├─ tests/DeskVault.Core.Tests   xUnit（全部在 %TEMP%\DeskVault_TestSandbox 執行並自動清除）
├─ tools/smoke.ps1        沙盒啟動＋自動截圖（不碰真實桌面）
└─ publish.ps1            建置 → 測試 → 產出免安裝 DeskVault.exe
```

## 開發

```powershell
dotnet build DeskVault.sln
```

```powershell
dotnet test DeskVault.sln
```

```powershell
powershell -ExecutionPolicy Bypass -File .\publish.ps1
```

沙盒實機測試（使用暫存資料夾作為桌面，並逐一截圖所有視窗）：

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\smoke.ps1 -Fresh -ExtraArgs --demo
```

要拍公開用的截圖時，可用 `-Sandbox C:\DVSandbox` 之類不含使用者名稱的路徑。走查會依序截下引導精靈、智慧分類後的盒子、拖曳插入線與排序結果、盒子選單、主控台 7 頁，最後在主控台開著時即時切到深色再截設定頁與收納盒頁。

> 本機若只有較新的 Windows Desktop 執行階段，直接執行 Debug 版前請設定 `DOTNET_ROLL_FORWARD=LatestMajor`；發布版為 self-contained，不受影響。

Segoe MDL2 圖示請一律寫成 ASCII 跳脫字元（C# 用反斜線 u 加四位十六進位，XAML 用 `&#xE70E;`），不要貼上原始字元；`SourceAuditTests` 會擋下未跳脫或空白的圖示。

## 命令列參數

| 參數 | 說明 |
|---|---|
| `--startup` | 由開機自啟動呼叫 |
| `--lang zh-TW \| zh-CN \| en` | 指定介面語言（同時寫入設定） |
| `--theme Light \| Dark \| System` | 指定主控台主題 |
| `--capture <資料夾>` | 診斷：把所有視窗渲染成 PNG 後結束 |
| `--demo` | 只在沙盒（設定 `DESKVAULT_DESKTOP`）時有效，搭配 `--capture` 自動走過各畫面 |

環境變數 `DESKVAULT_HOME`、`DESKVAULT_DESKTOP`、`DESKVAULT_PUBLIC_DESKTOP`、`DESKVAULT_DOWNLOADS` 可把所有路徑導向沙盒。
