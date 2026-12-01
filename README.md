<div align="center">

<img src="src/DeskVault.App/Assets/DeskVault.png" alt="DeskVault" width="96">

# DeskVault

**Windows 全能桌面收納、便箋與智能歸檔管家**

**繁體中文** · [简体中文](README.zh-CN.md) · [English](README.en.md)

[![Build](https://github.com/Carinoasd/DeskVault/actions/workflows/build.yml/badge.svg)](https://github.com/Carinoasd/DeskVault/actions/workflows/build.yml)
[![Release](https://github.com/Carinoasd/DeskVault/actions/workflows/release.yml/badge.svg)](https://github.com/Carinoasd/DeskVault/actions/workflows/release.yml)
[![License: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-blue.svg)](LICENSE)

<img src="docs/screenshots/00-hero-demo.gif" alt="DeskVault 1.2：深色 Dock 波浪放大、弧線扇形堆疊與全螢幕啟動台" width="960">

</div>

DeskVault 把散落的捷徑、免安裝工具、截圖、文件與續費提醒，收進半透明的分頁收納盒與便箋，並以「冷卻期＋建議模式＋Dry Run＋一鍵復原」安全地自動歸檔桌面雜檔。1.2 起另有可選的懸浮玻璃 Dock、即時視窗預覽、扇形堆疊、神燈下收、頂部狀態列、Dock 天氣與全螢幕啟動台；1.3 加入一鍵美學主題、全色環強調色與桌布取色，介面支援 10 種語言。免安裝單一執行檔，不連網（檢查更新與預設關閉的天氣除外）、不注入 Explorer。

- **相容**：Windows 10 IoT Enterprise LTSC 2021、Windows 10、Windows 11（x64）
- **語言**：繁體中文、简体中文、English、日本語、한국어、Deutsch、Русский、Español、Português (Brasil)、Français，首次啟動依系統語言自動選擇，可即時切換
- **技術**：C# / .NET 8 / WPF ＋ WPF-UI（Fluent）＋ CommunityToolkit.Mvvm ＋ SQLite

## 截圖

<table>
  <tr>
    <td width="50%" align="center"><img src="docs/screenshots/69-presets-and-accent.png" alt="一鍵美學主題與強調色"><br><sub>一鍵美學主題、強調色與桌布取色（1.3）</sub></td>
    <td width="50%" align="center"><img src="docs/screenshots/70-preset-midnight-glow.png" alt="深夜流光"><br><sub>「深夜流光」：深色主控台、深邃暗黑 Dock 與海藍強調色（1.3）</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/71-i18n-japanese.png" alt="日本語"><br><sub>日本語介面（1.3）</sub></td>
    <td align="center"><img src="docs/screenshots/72-i18n-german.png" alt="Deutsch"><br><sub>Deutsch 介面（1.3）</sub></td>
  </tr>
  <tr>
    <td width="50%" align="center"><img src="docs/screenshots/67-topbar-and-dock.png" alt="頂部狀態列與浮動 Dock"><br><sub>頂部狀態列與浮動 Dock（天氣圖示、最小化視窗）</sub></td>
    <td width="50%" align="center"><img src="docs/screenshots/65-dock-fan-stack.png" alt="扇形堆疊"><br><sub>扇形展開堆疊</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/66-dock-minimized-weather.png" alt="深邃暗黑 Dock"><br><sub>深邃暗黑 Dock：天氣與最小化視窗縮圖</sub></td>
    <td align="center"><img src="docs/screenshots/68-dashboard-dock-v12.png" alt="浮動 Dock 設定"><br><sub>主控台「浮動 Dock」頁：堆疊、神燈、天氣、頂部狀態列</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/57-dock-light-wave.png" alt="浮動 Dock"><br><sub>經典懸浮玻璃與波浪放大</sub></td>
    <td align="center"><img src="docs/screenshots/58-dock-deep-dark.png" alt="深邃暗黑玻璃"><br><sub>深邃暗黑玻璃</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/59-dock-stack.png" alt="資料夾堆疊"><br><sub>格狀資料夾堆疊</sub></td>
    <td align="center"><img src="docs/screenshots/60-launchpad.png" alt="全螢幕啟動台"><br><sub>全螢幕啟動台（<code>Alt+L</code>）</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/63-dock-left-flat-dark.png" alt="左側停靠"><br><sub>左側停靠、極簡平貼膠囊</sub></td>
    <td align="center"><img src="docs/screenshots/64-recycle-confirm.png" alt="清空資源回收筒"><br><sub>清空資源回收筒確認：白字紅底</sub></td>
  </tr>
  <tr>
    <td width="50%" align="center"><img src="docs/screenshots/01-dashboard-shelves.png" alt="主控台"><br><sub>主控台：桌面收納盒</sub></td>
    <td width="50%" align="center"><img src="docs/screenshots/11-shelf-box.png" alt="分頁收納盒"><br><sub>分頁收納盒</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/23-multiselect.png" alt="多選"><br><sub>多選與整批拖曳</sub></td>
    <td align="center"><img src="docs/screenshots/45-color-tags.png" alt="色標"><br><sub>色標與篩選</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/27-quick-preview-text.png" alt="快速預覽"><br><sub>空白鍵快速預覽</sub></td>
    <td align="center"><img src="docs/screenshots/30-clipboard-history.png" alt="剪貼簿歷史"><br><sub>暫存架與剪貼簿歷史</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/49-alt-q-calculator.png" alt="Alt+Q 計算機"><br><sub><code>Alt+Q</code> 計算機</sub></td>
    <td align="center"><img src="docs/screenshots/51-alt-q-commands.png" alt="Alt+Q 系統指令"><br><sub><code>Alt+Q</code> 系統指令</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/08-dry-run.png" alt="Dry Run"><br><sub>歸檔前 Dry Run 預覽</sub></td>
    <td align="center"><img src="docs/screenshots/52-rule-test.png" alt="規則試算"><br><sub>規則試算</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/15-sticky-note.png" alt="便箋"><br><sub>便箋與到期提醒</sub></td>
    <td align="center"><img src="docs/screenshots/53-history-stats.png" alt="操作歷史"><br><sub>操作歷史與清理統計</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/34-workspaces.png" alt="工作場景"><br><sub>工作場景</sub></td>
    <td align="center"><img src="docs/screenshots/20-dark-live-shelves.png" alt="深色主題"><br><sub>深色主題</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/55-open-backup-confirm.png" alt="開啟備份檔"><br><sub>雙擊 <code>.deskvault</code> 開啟還原確認</sub></td>
    <td align="center"><img src="docs/screenshots/56-backup-association.png" alt="備份設定"><br><sub>備份與檔案關聯</sub></td>
  </tr>
</table>

## 功能

| 模組 | 重點 |
|---|---|
| 分頁收納盒 | 虛擬分組（只存參照，不搬原檔）與資料夾映射；多分頁、滾輪切換；資料夾鑽入＋麵包屑；斷鏈灰階；以管理員執行；捲簾折疊、磁吸、鎖定；多螢幕版面快照；格狀圖示或緊湊列表；字級與圓角可調 |
| 收納盒操作 | 拖曳排序（插入線）、跨分頁／跨盒移動（`Ctrl` 複製）；`Ctrl`／`Shift`／`Ctrl+A`／框選多選、整批拖曳與右鍵選單；方向鍵、`F2` 改名、`Enter` 開啟、`Delete` 移除；6 色色標；盒內即時篩選（拼音首字母）；資料夾盒可新建資料夾與 `.txt`／`.md` |
| 桌面行為 | 桌面新檔自動入盒（未讀徽章）；`Win + D` 時盒子保持可見；雙擊桌布隱藏／顯示全部盒子；資源回收筒與「此電腦」系統項目；可隱藏 Windows 原生桌面圖示（退出時恢復） |
| 便箋與到期提醒 | 備忘、可拖曳排序的待辦、到期卡片（自訂橘／紅提醒天數、續費後自動順延）、5 色色條、匯出 Markdown |
| 暫存架 | 螢幕邊緣 2px 感應條或 `Alt+W`；累積多批檔案再一次拖出、打包 ZIP；剪貼簿歷史分頁（搜尋、釘選、純文字寫回，私密內容一律不記錄） |
| 快速預覽 | 收納盒、暫存架與 `Alt+Q` 皆可按 `Space`：圖片、文字與程式碼、檔案資訊與 SHA-256 |
| 自動歸檔 | 建議／全自動／手動三模式、冷卻期、鎖定檔延後、白名單與釘選豁免、積木式規則編輯器、規則試算、Dry Run 預覽、整批／單檔復原、累計清理統計 |
| `Alt+Q` 極速搜尋 | 收納盒＋桌面＋已歸檔檔案；拼音首字母、模糊比對、Frecency；`=` 計算機、進位制與容量換算、`>` 系統指令 |
| 工作場景 | 一鍵開啟多個程式、資料夾與網址，可擷取目前視窗位置並自動歸位 |
| 清理雙寶 | 重複檔三段雜湊比對、大檔雷達 Top 50；刪除一律進資源回收筒 |
| 備份與更新 | 單檔 `.deskvault` 完整備份與驗證還原；只從 GitHub 官方 Release 檢查更新，雜湊驗證失敗自動回滾 |
| 免打擾 | 全螢幕遊戲、影片與簡報時自動暫停感應條、雙擊桌布與通知；也可手動開啟 1 小時或直到關閉 |
| 浮動 Dock（1.2） | 底／左／右懸浮玻璃膠囊（經典玻璃、深邃暗黑、極簡平貼）；餘弦曲線波浪放大（1.0×–1.7×）與名稱氣泡；釘選程式＋執行中程式（同程式多視窗合併、圓點指示）；此電腦、啟動台、動態日曆、主控台徽章、極速搜尋；拖入即釘選、拖曳排序、拖出移除、拖檔給程式開啟、拖進資源回收筒；智慧自動隱藏與全螢幕免打擾聯動；多螢幕（僅主螢幕／跟隨滑鼠） |
| 即時視窗預覽 | 懸停執行中程式即以 DWM 活體縮圖並排顯示每個視窗，點擊聚焦、`×` 以 `WM_CLOSE` 關閉 |
| 資料夾堆疊 | 下載、桌面歸檔、收納盒分頁等：8 個以內沿懸浮弧線扇形展開（傾斜圖示＋檔名膠囊＋頂端「在檔案總管開啟」），更多則彈出最新 24 個項目的格狀卡片；方向鍵、`Enter`、`Space` 快速預覽、`Esc` |
| 神燈下收（1.2） | 點擊目前前景程式的 Dock 圖示，視窗沿漏斗曲面「倒進」Dock（也可選縮放或關閉）；畫面只存在記憶體、不寫入磁碟；Dock 右段列出最小化視窗（縮圖＋程式徽章），點擊以反向神燈還原，右鍵還原或關閉 |
| 頂部狀態列（1.2，預設關閉） | 浮動玻璃頂部列（28 DIP）：前景程式名稱、網速、CPU／記憶體、搜尋／啟動台／免打擾／音量、日期時間；永遠顯示（像停駐工具列一樣保留空間）／自動隱藏／視窗最大化時隱藏；全螢幕時自動隱藏 |
| Dock 天氣（1.2，預設關閉） | 動態天氣圖示＋紅色溫度徽章＋詳情卡；資料來自 Open-Meteo（HTTPS、免 Key、只傳城市名稱），每 30 分鐘更新；關閉時零網路請求 |
| 全螢幕啟動台 | `Alt+L` 或 Dock 火箭圖示；收納盒全部項目＋釘選程式的大圖示網格、分頁膠囊、拼音搜尋、方向鍵導覽 |
| 一鍵美學主題（1.3） | 5 套整體風格（極簡白霜、深夜流光、通透光影、極暗專注、商務平貼）一鍵同步主控台主題、收納盒與便箋的材質／透明度／圓角、Dock 樣式與透明度及強調色；不動 Dock 位置、圖示大小、頂部狀態列開關與收納盒座標，任何微調都會自動取消選取 |
| 強調色與桌布取色（1.3） | 8 顆精選色票，或從目前桌布取色（可在更換桌布時自動更新）；主控台、彈出視窗、收納盒與便箋、Dock、啟動台、扇形堆疊與頂部狀態列同步換色；全色環派色保證按鈕白字與強調字在淺色、深色主題都達 WCAG AA |
| 10 種介面語言（1.3） | 繁中、簡中、英、日、韓、德、俄、西、巴西葡、法，首次啟動依 Windows 語言自動選擇；字型、頂部狀態列日期、Dock 日曆月份與天氣地名都依語言顯示 |

完整的版本變化見 [CHANGELOG.md](CHANGELOG.md)。

## 快速開始

1. 到 [Releases](https://github.com/Carinoasd/DeskVault/releases/latest) 下載 `DeskVault.exe`（免安裝單一執行檔，已內含 .NET 8 執行階段）。
2. 想確認檔案完整可比對 Release 附的 `SHA256SUMS.txt`：

   ```powershell
   Get-FileHash .\DeskVault.exe -Algorithm SHA256
   ```

3. 雙擊執行。首次執行若出現 Windows SmartScreen「Windows 已保護您的電腦」，這是新版本尚未累積下載信譽時的常見提示：確認上一步的雜湊值與 `SHA256SUMS.txt` 相同後，點「其他資訊」→「仍要執行」即可。
4. 依引導精靈選擇語言、讓「智慧分類」把桌面捷徑收進盒子，並決定是否隱藏原生桌面圖示。

| 快捷鍵 | 作用 |
|---|---|
| `Alt+Q` | 極速搜尋；`=` 開頭為計算機，`>` 開頭為系統指令 |
| `Alt+W` | 檔案暫存架 |
| `Alt+H` | 顯示／隱藏全部盒子與便箋 |
| `Alt+L` | 全螢幕啟動台（浮動 Dock 開啟時） |
| `Space` | 快速預覽選取的項目 |
| `Ctrl+F` 或直接打字 | 收納盒內即時篩選 |

資料儲存在 `%LocalAppData%\DeskVault\`（SQLite 資料庫、圖示快取、日誌、升級前備份）。
移除時先在「設定與備份」關閉開機自啟動與 `.deskvault` 檔案關聯，從系統列〔退出〕（原生桌面圖示會自動恢復），再刪除 `DeskVault.exe` 與上述資料夾即可。

## 安全設計

- **不劫持 Explorer**：盒子是獨立的 `WS_EX_TOOLWINDOW` 視窗，以 `WM_WINDOWPOSCHANGING` 固定在底層；原生桌面圖示只用 `ShowWindow` 切換，退出（含保底退出）一定恢復。
- **Hook 最小化**：只有程序外的 `SetWinEventHook`、獨立執行緒的 `WH_MOUSE_LL` 與 `AddClipboardFormatListener`，全部登記在退出保底機制中解除。
- **不動 Windows 工作列**：浮動 Dock 是 DeskVault 自己的置頂工具視窗，絕不隱藏、修改或注入 `Shell_TrayWnd`／Explorer，建議搭配 Windows 內建的「自動隱藏工作列」。視窗清單只用 `EnumWindows` 等唯讀查詢，關閉視窗只送 `WM_CLOSE`；即時預覽的 DWM 縮圖與 Dock 的程序外 Hook 全部登記在退出保底機制中釋放。頂部狀態列的「永遠顯示」只對自己的視窗使用 Windows 標準停駐工具列 API（`ABM_NEW`／`ABM_QUERYPOS`／`ABM_SETPOS`／`ABM_REMOVE`），任何結束方式都會歸還空間。
- **神燈與天氣隱私**：神燈動畫只以 `PrintWindow` 把「正從 Dock 最小化的那個視窗」畫進記憶體，不擷取螢幕、不寫入任何檔案，動畫結束即釋放；最小化縮圖只留在記憶體，視窗還原或關閉即清除。天氣預設關閉（關閉時不建立任何網路連線），開啟後只以 HTTPS 連 Open-Meteo，只傳城市名稱或其座標。頂部狀態列的監控只用 `GetSystemTimes`、`GlobalMemoryStatusEx` 與 `NetworkInterface`，不用 WMI 或效能計數器。
- **桌布取色**：只以唯讀、共用（`FileShare.ReadWrite | FileShare.Delete`）方式讀取桌布圖片檔，讀進記憶體後立刻關檔，解碼成最長邊 96 px 的縮圖即釋放；從不截取螢幕、不寫入磁碟、日誌不記路徑。「更換桌布時自動取色」預設關閉，只在開啟時監聽系統設定變更，退出時一律解除。
- **檔案安全**：刪除一律送資源回收筒；搬移永不覆蓋、跨磁碟先校驗再移除來源；公用桌面、捷徑與釘選項目永不自動移動；清空資源回收筒前一定確認。
- **剪貼簿隱私**：密碼管理器等標記為私密（`ExcludeClipboardContentFromMonitorProcessing`、`CanIncludeInClipboardHistory = 0` 等）的內容一律不讀取。
- **備份還原**：`.deskvault` 防 Zip-Slip、驗證 SHA-256 清單、限制總量並檢查磁碟空間；資料庫只匯入已知資料表與欄位，還原前自動另存緊急備份。
- **更新**：只接受本專案的 GitHub Release 下載網址，SHA-256 與 64 位元執行檔驗證通過才換檔，失敗自動回滾。

弱點回報方式見 [SECURITY.md](SECURITY.md)。

## 從原始碼建置

需要 Windows 與 .NET 8 SDK：

```powershell
dotnet build DeskVault.sln
```

```powershell
dotnet test DeskVault.sln
```

```powershell
powershell -ExecutionPolicy Bypass -File .\publish.ps1
```

沙盒走查（以 `%TEMP%` 下的暫存資料夾當桌面並自動截圖，不碰真實桌面、設定與剪貼簿）：

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\smoke.ps1 -Fresh -ExtraArgs --demo
```

推送 `v*` 標籤時，[release 工作流程](.github/workflows/release.yml) 會建置、測試並發布 `DeskVault.exe` 與 `SHA256SUMS.txt`。

```
DeskVault.sln
├─ src/DeskVault.Core          純業務邏輯（無 WPF 相依）：規則、歸檔引擎、搜尋、SQLite、備份、更新、預覽
├─ src/DeskVault.Win32         P/Invoke 隔離層：貼底、多螢幕、Shell 圖示、回收筒、快捷鍵、系統列
├─ src/DeskVault.App           WPF ＋ WPF-UI 介面（MVVM）與三語字串
├─ tests/DeskVault.Core.Tests  xUnit（在 %TEMP% 沙盒執行並自動清除）
├─ tools/smoke.ps1             沙盒啟動與自動截圖
└─ publish.ps1                 建置 → 測試 → 產出單一執行檔與 SHA256SUMS.txt
```

### 命令列參數

| 參數 | 說明 |
|---|---|
| `<檔案>.deskvault` | 開啟還原確認（檔案關聯或拖到 exe 上）；已在執行時交給執行中的 DeskVault |
| `--startup` | 由開機自啟動呼叫 |
| `--lang zh-TW \| zh-CN \| en \| ja \| ko \| de \| ru \| es \| pt-BR \| fr` | 指定介面語言 |
| `--theme Light \| Dark \| System` | 指定主題 |
| `--capture <資料夾>` | 診斷：把所有視窗渲染成 PNG 後結束 |
| `--demo` | 僅限沙盒（設定 `DESKVAULT_DESKTOP`）：搭配 `--capture` 自動走過各畫面 |
| `--cmd <指令>` | 遙控執行中的 DeskVault（下表）；結束碼 `0` 成功、`1` 指令無效、`2` DeskVault 未執行 |

| `--cmd` 指令 | 動作 |
|---|---|
| `toggle-desktop` | 顯示／隱藏全部盒子與便箋 |
| `toggle-dock` | 開關浮動 Dock |
| `toggle-topbar` | 開關頂部狀態列 |
| `toggle-quiet` | 開關免打擾 |
| `toggle-theme` | 切換深色／淺色 |
| `search` | 極速搜尋 |
| `launchpad` | 啟動台 |
| `dropshelf` | 檔案暫存架 |
| `dashboard [頁面]` | 主控台：`shelves` `tidy` `notes` `workspaces` `duplicates` `radar` `history` `settings` `dock` |
| `tidy-preview` | 立即預覽大掃除 |
| `workspace <名稱>` | 啟動工作場景（照常安全檢查；備份還原的需先確認） |

環境變數 `DESKVAULT_HOME`、`DESKVAULT_DESKTOP`、`DESKVAULT_PUBLIC_DESKTOP`、`DESKVAULT_DOWNLOADS` 可把所有路徑導向沙盒。

想參與開發請先看 [CONTRIBUTING.md](CONTRIBUTING.md)。

## 授權條款

DeskVault 以 [GNU General Public License v3.0](LICENSE) 開源，Copyright (c) 2026 Carinoasd。

- 可以自由使用、研究、修改與再散布；散布原版或修改版時，必須同樣以 GPL-3.0 公開完整原始碼並保留著作權與授權聲明。
- 未經授權，不得將本專案或其修改版改為閉源後重製、販售；需要閉源或商業授權請透過 GitHub 聯繫 [Carinoasd](https://github.com/Carinoasd)。
- 第三方元件與授權列於 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)，程式內「設定與備份 → 關於」也可檢視。

## 支持與贊助

如果 DeskVault 對你有幫助，歡迎掃描支付寶 QR Code 支持開發，謝謝！

<img src="docs/sponsor-qr.jpg" alt="支付寶贊助 QR Code" width="220">
