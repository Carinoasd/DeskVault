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
| 主控台 | Start11 風格 8 頁；淺色／深色即時切換，WPF-UI 表面一律改用不透明高對比色，所有 Fluent 視窗（含精靈與對話框）與 DWM 標題列同步換色；主按鈕與開關在兩種主題都是亮藍底白字／白色圓點（對比度 ≥ 4.5:1）；設定頁的選中卡片永遠跟著實際設定 |

### 1.1 新功能

| 功能 | 重點 |
|---|---|
| 桌面新檔自動入盒 | 監看個人與公用桌面，新檔案／捷徑依智慧分類或統一進「暫存收件匣」；分頁標籤顯示未讀數字，點開即歸零；桌面上改名會保留原位；個人本機桌面的檔案刪除後一併移除參照（外接、網路與其他路徑維持斷鏈灰顯） |
| `Win + D` 保持可見 | 顯示桌面時，盒子與便箋回到桌面正上方（不搶焦點、不蓋過之後開啟的程式） |
| 系統項目 | 「資源回收筒」（依空／滿切換圖示、拖檔丟入、清空前一定先確認）與「此電腦」 |
| 多選與緊湊列表 | `Ctrl`／`Shift`／`Ctrl+A`／`Esc` 多選、整批拖曳（拖曳殘影顯示數量）、批次右鍵選單；每個盒子可切換格狀圖示／緊湊列表 |
| 盒內即時篩選 | 盒子有焦點時直接打字、`Ctrl+F` 或標題列放大鏡，支援拼音首字母 |
| 雙擊桌布 | 雙擊桌面空白處隱藏／顯示全部盒子與便箋（點在桌面圖示上不會觸發） |
| 空白鍵快速預覽 | 收納盒、暫存架、`Alt+Q` 皆可按 `Space`；圖片限縮解碼、文字與程式碼前 256 KB、其他檔案顯示資訊與 SHA-256 |
| 剪貼簿歷史 | 暫存架新增「剪貼簿歷史」分頁：搜尋、釘選常用片段、純文字寫回、暫停記錄；密碼管理器等私密內容一律不記錄；從 1.0.x 升級時預設關閉，需自行開啟 |
| 工作場景 | 一鍵開啟多個程式、資料夾與網址，可「擷取目前視窗」記錄位置並自動歸位；主控台、系統列、`Alt+Q`、收納盒選單皆可啟動 |
| 完整備份 | 單檔 `.deskvault`（SQLite 線上備份＋釘選剪貼簿＋SHA-256 清單，未釘選的剪貼簿不會帶出），還原前完整驗證並自動另存緊急備份 |
| 檢查更新 | 只連 GitHub 官方 Release，SHA-256 與執行檔驗證通過才會自動更新，失敗自動保留舊版 |

## 安全設計

- 絕不劫持或注入 Explorer／WorkerW：盒子是獨立的 `WS_EX_TOOLWINDOW` 視窗，以 `WM_WINDOWPOSCHANGING` 固定在 `HWND_BOTTOM`。
- 原生桌面圖示只用 `ShowWindow` 切換，退出時自動恢復；Explorer 重啟後依開關重新套用。開關在引導精靈最後一步、主控台「桌面收納盒」頁最上方、收納盒「…」選單與系統列選單，皆附「收納盒僅為參照，請勿手動刪除原桌面檔案」提醒；沙盒執行（`DESKVAULT_DESKTOP`）只記錄開關，絕不動到真實桌面。
- 系統列〔退出〕有保底：WPF 自己的關閉流程若丟出例外（例如執行中的 exe 被改名或覆蓋，關閉時要載入的元件讀不到），DeskVault 仍會恢復原生圖示、儲存並結束；10 秒內沒關完則由看門狗恢復原生圖示並結束。更新版本前請先退出，不要在執行中改名或覆蓋 exe。
- 任何刪除都走 `SHFileOperation(FO_DELETE + FOF_ALLOWUNDO)` 送進資源回收桶。
- 搬移永不覆蓋（`檔名 (2).ext`），跨磁碟採「複製 → 校驗大小 → 原子改名 → 移除來源」；復原遇到同名改為 `檔名 (復原).ext`。
- 公用桌面永不自動修改；`.lnk/.url/.exe/.rdp/.ini/hosts/desktop.ini` 與釘選項目永不自動移動。
- 收納盒中的工具參照拖出時只允許「複製／連結」，避免檔案總管誤搬免安裝工具原檔。
- 把檔案拖給 `.bat/.cmd/.lnk` 時，所有參數加引號並拒絕 `% ! ^ "` 等 cmd 特殊字元。
- 1.1 的系統 Hook 只有兩種且都不載入任何 DLL 到其他程式：`SetWinEventHook`（程序外、略過自身）與 `WH_MOUSE_LL`（獨立執行緒）；剪貼簿用 `AddClipboardFormatListener`。三者都登記在退出保底機制中，正常退出與保底退出都會解除。
- 剪貼簿歷史在讀取內容前先檢查格式：`ExcludeClipboardContentFromMonitorProcessing`、`Clipboard Viewer Ignore`，以及 `CanIncludeInClipboardHistory`／`CanUploadToCloudClipboard` 為 0 的內容一律跳過。
- `.deskvault` 還原只接受清單內的固定檔名，拒絕路徑穿越（Zip-Slip）、未宣告或雜湊不符的項目、超過總量上限或磁碟空間不足的備份與較新的格式。資料庫先建立全新 Schema，再只匯入已知資料表與欄位的資料列（`trusted_schema=OFF`），備份裡的 trigger、view 與多餘欄位都不會帶入；還原來的工作場景第一次啟動前一律要確認。
- 帶出用的備份不含未釘選的剪貼簿，並以 `VACUUM` 清掉已刪除資料的殘留；資料庫開啟 `secure_delete`。
- 工作場景網址只接受 `http(s)`，程式路徑必須是完整路徑，批次檔參數拒絕 cmd 特殊字元；網址、路徑與參數一律拒絕方向控制與不可見字元，網址主機名稱不符字面時另外顯示 punycode。
- 更新下載的起點只接受 `github.com/Carinoasd/DeskVault/releases/download/`，GitHub 官方下載網域只能是它的重新導向目標（每次都檢查）；必須與 Release 公布的 SHA-256 一致且為 64 位元 Windows 執行檔。換檔腳本以系統目錄的完整路徑呼叫 `cmd`、`certutil`、`fc` 等工具，回滾後再逐位元比對，比對失敗就不啟動並提示備份位置。

## 專案結構

```
DeskVault.sln
├─ src/DeskVault.Core     純業務邏輯（net8.0，無 WPF 相依）：模型、規則、歸檔引擎、清理、搜尋、SQLite、備份、更新、預覽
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

要拍公開用的截圖時，可用 `-Sandbox C:\DVSandbox` 之類不含使用者名稱的路徑。走查會依序截下引導精靈、智慧分類後的盒子、拖曳插入線與排序結果、盒子選單、1.1 的自動入盒徽章／系統項目／多選／緊湊列表／篩選／快速預覽／剪貼簿歷史／工作場景／關於頁，主控台 8 頁，最後在主控台開著時即時切到深色再截設定頁、收納盒頁與工作場景頁。沙盒執行絕不讀取真實剪貼簿，也不會自動更新。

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

## 授權條款

DeskVault 以 [GNU General Public License v3.0](LICENSE) 開源，Copyright (c) 2026 Carinoasd。

- 你可以自由使用、研究、修改與再散布本程式；散布原版或修改版時，必須同樣以 GPL-3.0 公開完整原始碼並保留著作權與授權聲明。
- 未經授權，不得將本專案或其修改版改為閉源後重製、販售。
- 若需要閉源整合或閉源商業授權，請透過 GitHub 聯繫作者 [Carinoasd](https://github.com/Carinoasd)。
- 內含的第三方元件與其授權列於 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)，程式內也可在「設定與備份 → 關於 → 開源授權與第三方聲明」檢視。

## 支持與贊助

如果 DeskVault 對你有幫助，歡迎掃描下方支付寶 QR Code 支持開發，謝謝！

<img src="docs/sponsor-qr.jpg" alt="支付寶贊助 QR Code" width="220">
