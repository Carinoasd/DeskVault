# 貢獻指南 / Contributing

[繁體中文](#繁體中文) · [English](#english)

## 繁體中文

感謝你願意改進 DeskVault！回報問題請用 [Issue 範本](https://github.com/Carinoasd/DeskVault/issues/new/choose)，安全問題請依 [SECURITY.md](SECURITY.md) 私下回報。

### 開發環境

- Windows 10／11 x64、.NET 8 SDK（`global.json` 允許更新的主版本）。
- 本機只有較新的 Windows Desktop 執行階段時，直接執行 Debug 版前請設定 `DOTNET_ROLL_FORWARD=LatestMajor`。

```powershell
dotnet build DeskVault.sln
```

```powershell
dotnet test DeskVault.sln
```

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\smoke.ps1 -Fresh -ExtraArgs --demo
```

`smoke.ps1` 以 `%TEMP%` 下的沙盒當作桌面啟動並逐一截圖，不會碰到真實桌面、設定或剪貼簿。
改動視窗、事件訂閱或原生資源時，另外跑沙盒資源檢查（反覆開關主控台各頁、快速預覽、對話框並切換主題，記錄 GDI／USER 物件與已關閉視窗是否仍存活）：

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\leakcheck.ps1 -Rounds 30
```

### 分支與 PR

1. 從 `master` 開新分支（例如 `feat/…`、`fix/…`），不要直接推送到 `master`。
2. 每個 PR 都要 `dotnet build` 0 警告 0 錯誤、`dotnet test` 全數通過；GitHub Actions 的 build 會再檢查一次。
3. 介面有變動時附上沙盒截圖；公開用的截圖請用不含使用者名稱的路徑（例如 `-Sandbox C:\DVSandbox`）。
4. Commit 訊息使用 `feat:`、`fix:`、`perf:`、`docs:`、`chore:` 等前綴，一個 commit 做一件事。

### 必須遵守的規則

`SourceAuditTests` 會自動檢查其中大部分：

- **圖示**：Segoe MDL2 圖示一律寫成 ASCII 跳脫（C# 用反斜線 u 加四位十六進位，XAML 用 `&#xE70E;`），不得貼上原始私用區字元或留空。
- **十語同步**：新增或修改字串時，`src/DeskVault.App/Strings/` 的 10 份字典（`zh-TW`、`zh-CN`、`en`、`ja`、`ko`、`de`、`ru`、`es`、`pt-BR`、`fr`）都要有同一個鍵，佔位符 `{0}` 一致，各語言不得留英文原文；Core 層字串在 `CoreText` 的同一列補齊 10 語。德、俄、西、葡、法文的按鈕、側欄與卡片標題請盡量精簡，避免截字。
- **對比度**：文字與背景在淺色、深色兩種主題都要達到 WCAG AA 4.5:1。
- **不注入 Explorer／WorkerW**：盒子是獨立視窗；新增的 Hook、剪貼簿監聽、計時器與原生資源都要在退出保底（`ExitGuard`）中釋放。
- **檔案安全**：刪除一律送資源回收筒；搬移永不覆蓋；公用桌面永不自動修改。
- **資料庫升級**：Schema 變更要在 `SchemaMigrations` 加新版本、升級前自動備份，並附 1.0.x 資料無損遷移的測試。
- **網路**：除了檢查更新（只連 GitHub 官方 Release）與預設關閉的 Dock 天氣（只連 Open-Meteo）以外不連網，不加入遙測；桌布取色只讀桌布圖片檔，從不截取螢幕。
- **檔案格式**：UTF-8（無 BOM）、LF 換行。


### 新增或改進語言（歡迎社群貢獻）

DeskVault 目前支援 10 種介面語言，歡迎協助改進現有翻譯或加入新語言：

- **改進翻譯**：直接修改對應的 `src/DeskVault.App/Strings/Strings.<語言碼>.xaml`（以及 `CoreText` 中該語言的欄位），保留鍵、順序、`{0}` 佔位符與 `{ArchiveRoot}` 這類範本變數。
- **加入新語言**：
  1. 複製 `Strings.en.xaml` 為 `Strings.<語言碼>.xaml` 並逐條翻譯，使用該語言 Windows 的正式用語。
  2. 在 `CoreText` 加上語言碼（`SupportedLanguages`、每一列翻譯、`DetectFromCulture`），在 `DateWords` 補上月份與星期縮寫，在 `Loc.Languages` 加上母語自稱、`Loc.FontStack` 指定字型。
  3. 把語言碼加進 `SourceAuditTests` 的 `Languages` 與 `DeskVault.App.csproj` 的 `SatelliteResourceLanguages`。
  4. 以 `tools\smoke.ps1 -Lang <語言碼> -Fresh -ExtraArgs --demo` 在沙盒逐頁確認沒有缺字方塊、截字或版面重疊，PR 附上截圖。

### 授權

DeskVault 以 [GPL-3.0](LICENSE) 授權。提交 PR 即表示你同意你的貢獻以相同授權釋出。新增第三方套件時，請一併更新 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)，並確認授權與 GPL-3.0 相容。

## English

Thanks for improving DeskVault! Please use the [issue templates](https://github.com/Carinoasd/DeskVault/issues/new/choose) for bugs and ideas, and report security problems privately as described in [SECURITY.md](SECURITY.md).

### Development

- Windows 10/11 x64 and the .NET 8 SDK (`global.json` rolls forward to newer major versions).
- With only a newer Windows Desktop runtime installed, set `DOTNET_ROLL_FORWARD=LatestMajor` before running the Debug build.
- `dotnet build DeskVault.sln`, `dotnet test DeskVault.sln`, and `tools\smoke.ps1 -Fresh -ExtraArgs --demo` for a sandboxed walkthrough with screenshots (a temporary desktop under `%TEMP%`; your real desktop, settings and clipboard are never touched).
- `tools\leakcheck.ps1 -Rounds 30` when you change windows, event subscriptions or native resources: it opens and closes every dashboard page, the quick preview and dialogs and switches the theme in a sandbox, logging GDI / USER objects and whether closed windows are still alive.

### Branches and pull requests

1. Branch off `master` (`feat/…`, `fix/…`); never push to `master` directly.
2. Every pull request builds with 0 warnings and 0 errors and passes all tests; the GitHub Actions build checks it again.
3. Include sandbox screenshots for UI changes, taken from a path without your user name (for example `-Sandbox C:\DVSandbox`).
4. Use `feat:`, `fix:`, `perf:`, `docs:` or `chore:` commit prefixes, one change per commit.

### Rules

Most of these are enforced by `SourceAuditTests`:

- Segoe MDL2 icons are ASCII escapes (a backslash-u escape in C#, `&#xE70E;` in XAML), never raw private-use characters or empty strings.
- Every string exists in all ten dictionaries in `src/DeskVault.App/Strings/` (`zh-TW`, `zh-CN`, `en`, `ja`, `ko`, `de`, `ru`, `es`, `pt-BR`, `fr`) with the same `{0}` placeholders and no English left untranslated; Core strings get all ten columns of their `CoreText` row. Keep German, Russian, Spanish, Portuguese and French buttons, navigation items and card titles short so nothing is cut off.
- Text reaches WCAG AA 4.5:1 contrast in both the light and the dark theme.
- No injection into Explorer or WorkerW; every new hook, clipboard listener, timer and native resource is released by the exit guard (`ExitGuard`).
- Deletions go to the Recycle Bin, moves never overwrite, and the public desktop is never modified automatically.
- Schema changes add a new version in `SchemaMigrations`, back up the database before upgrading and come with a lossless 1.0.x migration test.
- No network access other than the update check (GitHub releases only) and the dock weather, which is off by default (Open-Meteo only); no telemetry. The wallpaper colour is read from the wallpaper picture file, never from the screen.
- UTF-8 without BOM and LF line endings.


### Translations (contributions welcome)

DeskVault speaks ten interface languages. Help with better wording or a new language is very welcome:

- **Improve a translation**: edit `src/DeskVault.App/Strings/Strings.<code>.xaml` (and the language's column in `CoreText`), keeping the keys, their order, the `{0}` placeholders and template variables such as `{ArchiveRoot}`.
- **Add a language**:
  1. Copy `Strings.en.xaml` to `Strings.<code>.xaml` and translate every entry, using the official Windows terminology of that language.
  2. Add the code to `CoreText` (`SupportedLanguages`, every translation row, `DetectFromCulture`), month and weekday abbreviations to `DateWords`, the language's own name to `Loc.Languages` and its font to `Loc.FontStack`.
  3. Add the code to `Languages` in `SourceAuditTests` and to `SatelliteResourceLanguages` in `DeskVault.App.csproj`.
  4. Check every page in a sandbox with `tools\smoke.ps1 -Lang <code> -Fresh -ExtraArgs --demo` (no missing-glyph boxes, nothing cut off, nothing overlapping) and attach the screenshots to the pull request.

### License

DeskVault is licensed under [GPL-3.0](LICENSE); by opening a pull request you agree to release your contribution under the same license. New third-party packages must be listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) and be compatible with GPL-3.0.
