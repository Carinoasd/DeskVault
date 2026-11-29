# 安全政策 / Security Policy

[繁體中文](#繁體中文) · [English](#english)

## 繁體中文

### 支援的版本

| 版本 | 安全修正 |
|---|---|
| 1.2.x | ✅ |
| 1.1.x | ✅ |
| 1.0.x | ❌ 請升級到最新版 |

### 回報弱點

請**不要**在公開的 issue、討論或 PR 中描述弱點細節。

1. 到本專案的 [Security 分頁](https://github.com/Carinoasd/DeskVault/security) 按 **Report a vulnerability** 私下回報。
2. 若該按鈕無法使用，請開一則標題為「Security contact」、內容不含任何細節的 issue，作者會提供私下聯絡方式。

回報時請盡量附上：受影響的版本、Windows 版本、重現步驟、影響範圍（例如可讓檔案被搬到哪裡、可讀到什麼資料），以及你建議的修正方向。
作者會在 7 天內回覆收到，修正發布前會與你協調公開時間；你願意的話，修正說明會註明感謝。

### 範圍

特別歡迎以下方向的回報：

- 自動歸檔、復原、拖放與資料夾盒的檔案操作（路徑穿越、覆寫、搬錯位置、繞過白名單或釘選）。
- `.deskvault` 備份還原（Zip-Slip、資料庫內容注入、資源耗盡）。
- 檢查更新與自動換檔（下載來源、雜湊驗證、換檔腳本）。
- 剪貼簿歷史記錄到不該記錄的私密內容。
- 工作場景、批次檔參數或 `.deskvault` 檔案關聯導致的指令注入。
- Hook、剪貼簿監聽或原生桌面圖示在退出後沒有恢復。
- 浮動 Dock：從 Dock 啟動程式或拖檔帶參數造成的指令注入、DWM 縮圖控制代碼或視窗監聽在退出後沒有釋放、任何碰觸 Windows 工作列或其他程序的行為。

不在範圍內：需要系統管理員權限或已能控制使用者帳戶才能利用的情境、社交工程、第三方元件已公開且尚未修正的弱點（仍歡迎告知）。

### 驗證下載檔

每個 Release 都附 `SHA256SUMS.txt`，Release 說明也列出相同的 SHA-256：

```powershell
Get-FileHash .\DeskVault.exe -Algorithm SHA256
```

## English

### Supported versions

| Version | Security fixes |
|---|---|
| 1.2.x | ✅ |
| 1.1.x | ✅ |
| 1.0.x | ❌ please update to the latest release |

### Reporting a vulnerability

Please **do not** describe vulnerabilities in public issues, discussions or pull requests.

1. Use **Report a vulnerability** on the repository's [Security tab](https://github.com/Carinoasd/DeskVault/security).
2. If that button is not available, open an issue titled "Security contact" without any details and the author will reply with a private contact.

Include the affected version, Windows version, steps to reproduce, the impact (for example where files can be moved or what data can be read) and any suggested fix.
You will get an acknowledgement within 7 days; the disclosure date is coordinated with you before the fix is released, and you are credited if you wish.

### Scope

Especially welcome: file operations of auto-tidy, undo, drag and drop and folder boxes (path traversal, overwrites, bypassing the whitelist or pins); `.deskvault` restore (Zip-Slip, database content injection, resource exhaustion); the updater (download origin, hash checks, the swap script); private content recorded by the clipboard history; command injection through workspaces, batch-file arguments or the `.deskvault` file association; hooks, clipboard listeners or native desktop icons not restored after exit; the floating dock (command injection when it starts programs or passes dropped files, DWM thumbnails or window watchers not released after exit, anything touching the Windows taskbar or another process).

Out of scope: scenarios that already require administrator rights or control of the user account, social engineering, and publicly known unfixed issues in third-party components (still worth a note).

### Verifying a download

Every release ships `SHA256SUMS.txt`, and the release notes repeat the same SHA-256:

```powershell
Get-FileHash .\DeskVault.exe -Algorithm SHA256
```
