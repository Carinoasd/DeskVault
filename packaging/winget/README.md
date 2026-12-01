# winget 套件清單

`templates/` 是 [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs) 使用的多檔清單（schema 1.28.0，winget-pkgs 目前建議的版本）：

| 檔案 | 內容 |
|---|---|
| `Carinoasd.DeskVault.yaml` | 版本清單，預設語系 en-US |
| `Carinoasd.DeskVault.installer.yaml` | `portable` 單一執行檔、x64、Windows 10 2004（19041）以上、下載網址與 SHA-256、命令 `deskvault` |
| `Carinoasd.DeskVault.locale.en-US.yaml` | 預設語系：發行者與網址、GPL-3.0 授權與著作權、`deskvault` 別名、說明、標籤、更新紀錄連結 |
| `Carinoasd.DeskVault.locale.zh-TW.yaml`、`…zh-CN.yaml` | 繁中與簡中說明（其餘欄位沿用預設語系） |

`{{VERSION}}`、`{{SHA256}}`、`{{RELEASE_DATE}}` 由 `New-WingetManifest.ps1` 填入（`-FromRelease` 時發行日期取自 GitHub Release）。SHA-256 一定要是 **GitHub Release 上那個 `DeskVault.exe`** 的值（release 工作流程產生的 `SHA256SUMS.txt`）；本機 `publish.ps1` 的輸出雜湊不同，不能拿來送審。

## 送審步驟

1. 推送 `v1.2.0` 標籤，等 [release 工作流程](../../.github/workflows/release.yml) 建立 Release（附 `DeskVault.exe` 與 `SHA256SUMS.txt`）。
2. 產生清單：

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\packaging\winget\New-WingetManifest.ps1 -Version 1.2.0 -FromRelease
   ```

3. 本機驗證並試裝（需要 Windows 套件管理員 1.6 以上；試裝前可能要先執行 `winget settings --enable LocalManifestFiles`）：

   ```powershell
   winget validate --manifest .\packaging\winget\out\manifests\c\Carinoasd\DeskVault\1.2.0
   ```

   ```powershell
   winget install --manifest .\packaging\winget\out\manifests\c\Carinoasd\DeskVault\1.2.0
   ```

4. Fork `microsoft/winget-pkgs`，把 `out\manifests\c\Carinoasd\DeskVault\1.2.0\` 整個資料夾放到 fork 的相同路徑，開 PR（標題例如 `New package: Carinoasd.DeskVault version 1.2.0`），並勾選 PR 範本的檢查項目。
   也可以改用 [wingetcreate](https://github.com/microsoft/winget-create)：`wingetcreate submit <資料夾>`。
5. 之後的版本：同樣推送標籤、重跑步驟 2 換版本號，再送一次 PR（只需新增新版本的資料夾）。

## 注意

- 這是免安裝程式：winget 會把 `DeskVault.exe` 放進自己的 Packages 資料夾並建立 `deskvault` 命令；使用者資料仍在 `%LocalAppData%\DeskVault\`，移除套件不會刪除資料。
- DeskVault 內建的「檢查更新」會在原位置換檔；透過 winget 安裝的使用者也可以用 `winget upgrade Carinoasd.DeskVault` 更新。
- 審核機器人會實際下載並掃描執行檔；單一執行檔未簽章時，SmartScreen 與部分防毒可能需要較長的審核時間。
