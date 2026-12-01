<div align="center">

<img src="src/DeskVault.App/Assets/DeskVault.png" alt="DeskVault" width="96">

# DeskVault

**Desktop shelves, sticky notes and safe auto-archiving for Windows**

[繁體中文](README.md) · [简体中文](README.zh-CN.md) · **English**

[![Build](https://github.com/Carinoasd/DeskVault/actions/workflows/build.yml/badge.svg)](https://github.com/Carinoasd/DeskVault/actions/workflows/build.yml)
[![Release](https://github.com/Carinoasd/DeskVault/actions/workflows/release.yml/badge.svg)](https://github.com/Carinoasd/DeskVault/actions/workflows/release.yml)
[![License: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-blue.svg)](LICENSE)

<img src="docs/screenshots/00-hero-demo.gif" alt="DeskVault 1.2: deep-dark dock wave magnification, fan stack and full-screen app launcher" width="960">

</div>

DeskVault gathers scattered shortcuts, portable tools, screenshots, documents and renewal reminders into translucent tabbed shelf boxes and sticky notes, and tidies desktop clutter safely with cool-down periods, a suggestion mode, dry runs and one-click undo. Since 1.2 there is also an optional floating glass dock with live window previews, fan stacks, the genie effect, a top bar, dock weather and a full-screen launchpad; 1.3 adds one-click style presets, accent colours from the whole colour wheel or your wallpaper, and ten interface languages. One portable executable, no network access except the update check and the weather (off by default), no injection into Explorer.

- **Runs on** Windows 10 IoT Enterprise LTSC 2021, Windows 10 and Windows 11 (x64)
- **Languages** 繁體中文, 简体中文, English, 日本語, 한국어, Deutsch, Русский, Español, Português (Brasil), Français — picked from the system language on first start and switchable at any time
- **Built with** C# / .NET 8 / WPF, WPF-UI (Fluent), CommunityToolkit.Mvvm and SQLite

## Screenshots

Some screenshots show the Traditional Chinese interface; every text follows the language you pick.

<table>
  <tr>
    <td width="50%" align="center"><img src="docs/screenshots/69-presets-and-accent.png" alt="Style presets and accent colour"><br><sub>Style presets, accent colour and the wallpaper's colour (1.3)</sub></td>
    <td width="50%" align="center"><img src="docs/screenshots/70-preset-midnight-glow.png" alt="Midnight Glow"><br><sub>"Midnight Glow": dark dashboard, deep dark dock and an ocean-blue accent (1.3)</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/71-i18n-japanese.png" alt="日本語"><br><sub>Japanese interface (1.3)</sub></td>
    <td align="center"><img src="docs/screenshots/72-i18n-german.png" alt="Deutsch"><br><sub>German interface (1.3)</sub></td>
  </tr>
  <tr>
    <td width="50%" align="center"><img src="docs/screenshots/67-topbar-and-dock.png" alt="Top bar and floating dock"><br><sub>Top bar and floating dock (weather, minimised windows)</sub></td>
    <td width="50%" align="center"><img src="docs/screenshots/65-dock-fan-stack.png" alt="Fan stack"><br><sub>Fan stack</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/66-dock-minimized-weather.png" alt="Deep dark dock"><br><sub>Deep dark dock: weather and minimised-window thumbnails</sub></td>
    <td align="center"><img src="docs/screenshots/68-dashboard-dock-v12.png" alt="Floating dock settings"><br><sub>Dashboard: stacks, genie, weather and top bar settings</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/57-dock-light-wave.png" alt="Floating dock"><br><sub>Classic glass and wave magnification</sub></td>
    <td align="center"><img src="docs/screenshots/58-dock-deep-dark.png" alt="Deep dark glass"><br><sub>Deep dark glass</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/59-dock-stack.png" alt="Folder stack"><br><sub>Folder stack as a grid</sub></td>
    <td align="center"><img src="docs/screenshots/60-launchpad.png" alt="Full-screen launchpad"><br><sub>Full-screen launchpad (<code>Alt+L</code>)</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/63-dock-left-flat-dark.png" alt="Left edge"><br><sub>Left edge, minimal flat capsule</sub></td>
    <td align="center"><img src="docs/screenshots/64-recycle-confirm.png" alt="Empty the Recycle Bin"><br><sub>Emptying the Recycle Bin: white on red</sub></td>
  </tr>
  <tr>
    <td width="50%" align="center"><img src="docs/screenshots/dashboard-shelves-en-dark.png" alt="Dashboard"><br><sub>Dashboard: desktop shelves</sub></td>
    <td width="50%" align="center"><img src="docs/screenshots/44-en-dark-box-list.png" alt="Compact list"><br><sub>Shelf box as a compact list</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/23-multiselect.png" alt="Multi-select"><br><sub>Multi-select and batch drag</sub></td>
    <td align="center"><img src="docs/screenshots/45-color-tags.png" alt="Colour tags"><br><sub>Colour tags and filter</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/42-en-dark-quick-preview.png" alt="Quick preview"><br><sub>Space bar quick preview</sub></td>
    <td align="center"><img src="docs/screenshots/43-en-dark-clipboard.png" alt="Clipboard history"><br><sub>Drop shelf and clipboard history</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/54-en-dark-calculator.png" alt="Alt+Q calculator"><br><sub><code>Alt+Q</code> calculator</sub></td>
    <td align="center"><img src="docs/screenshots/51-alt-q-commands.png" alt="Alt+Q commands"><br><sub><code>Alt+Q</code> system commands</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/08-dry-run.png" alt="Dry run"><br><sub>Dry run before archiving</sub></td>
    <td align="center"><img src="docs/screenshots/52-rule-test.png" alt="Rule test"><br><sub>Rule test</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/15-sticky-note.png" alt="Sticky note"><br><sub>Sticky notes and countdowns</sub></td>
    <td align="center"><img src="docs/screenshots/53-history-stats.png" alt="History"><br><sub>History and clean-up totals</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/34-workspaces.png" alt="Workspaces"><br><sub>Workspaces</sub></td>
    <td align="center"><img src="docs/screenshots/01-dashboard-shelves.png" alt="Light theme"><br><sub>Light theme</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/55-open-backup-confirm.png" alt="Opening a backup"><br><sub>Double-click a <code>.deskvault</code> backup</sub></td>
    <td align="center"><img src="docs/screenshots/56-backup-association.png" alt="Backup settings"><br><sub>Backup and file association</sub></td>
  </tr>
</table>

## Features

| Area | Highlights |
|---|---|
| Tabbed shelf boxes | Virtual groups (references only, original files stay put) and folder mirrors; tabs with mouse-wheel switching; folder drill-down with breadcrumbs; greyed broken links; run as administrator; roll-up, snapping and locking; per-monitor layout snapshots; icon grid or compact list; adjustable font size and corner radius |
| Working in a box | Drag to reorder (insertion line), move across tabs and boxes (`Ctrl` copies); `Ctrl` / `Shift` / `Ctrl+A` / marquee selection with batch drag and context menu; arrow keys, `F2` rename, `Enter` open, `Delete` remove; six colour tags; live filter with pinyin initials; new folders and `.txt` / `.md` files in folder boxes |
| Desktop | New desktop files land in a box automatically (unread badges); boxes stay visible on `Win + D`; double-click the wallpaper to hide or show every box; Recycle Bin and This PC items; optionally hide the Windows desktop icons (restored on exit) |
| Sticky notes | Memos, drag-to-reorder checklists, countdown cards with custom orange / red warning days that roll over after renewal, five colour strips, Markdown export |
| Drop shelf | A 2 px screen-edge strip or `Alt+W`; collect files in batches and drag them out at once or zip them; a clipboard history tab with search, pins and plain-text paste (private content is never recorded) |
| Quick preview | Press `Space` in boxes, the drop shelf and `Alt+Q`: images, text and code, file details with SHA-256 |
| Auto archive | Suggest / automatic / manual modes, cool-down periods, locked files postponed, whitelist and pins exempt, block-style rule editor, rule test, dry run, undo per batch or file, clean-up totals |
| `Alt+Q` quick search | Boxes, the desktop and archived files with pinyin initials, fuzzy matching and frecency; `=` calculator, base and size conversions, `>` system commands |
| Workspaces | Open several programs, folders and URLs at once, with captured window positions restored |
| Clean-up | Duplicate finder with three-stage hashing and a Top 50 large file radar; deletions always go to the Recycle Bin |
| Backup and updates | One-file `.deskvault` backups with verified restore; update checks against official GitHub releases only, with hash verification and automatic rollback |
| Quiet mode | Full-screen games, videos and presentations pause the edge strip, wallpaper double-click and notifications; turn it on by hand for an hour or until turned off |
| Floating dock (1.2) | A glass capsule on the bottom, left or right edge (classic glass, deep dark, minimal flat); cosine wave magnification (1.0×–1.7×) with name bubbles; pinned and running programs (one icon per program, running dots); This PC, launchpad, live calendar, dashboard badge, quick search; drop to pin, drag to reorder, drag out to unpin, drop files on a program to open them, drop on the Recycle Bin; smart auto-hide tied to full-screen quiet mode; main monitor only or follow the mouse |
| Live window previews | Rest on a running program for live DWM thumbnails of each of its windows; click to focus, `×` closes it with `WM_CLOSE` |
| Folder stacks | Downloads, the desktop archive, shelf tabs and more: up to 8 entries fan out along a floating arc (tilted icons, name capsules, "Open in File Explorer" on top), more open as a grid of the newest 24; arrow keys, `Enter`, `Space` for quick preview, `Esc` |
| Genie effect (1.2) | Clicking the foreground program's dock icon pours its window into the dock along a funnel (or scales it, or no effect); the picture lives in memory only, never on disk. Minimised windows line up on the right of the dock (thumbnail and program badge): click to restore with the reverse genie, right-click to restore or close |
| Top bar (1.2, off by default) | A 28 DIP floating glass top bar: foreground program, network speed, CPU and memory, search / launchpad / do not disturb / volume, date and time; always show (reserves its room like a docked toolbar), auto-hide, or hide when a window is maximised; hidden for full-screen programs |
| Dock weather (1.2, off by default) | A live weather tile with a red temperature badge and a detail card, from Open-Meteo (HTTPS, no key, only the city name is sent), every 30 minutes; no network request at all while off |
| Full-screen launchpad | `Alt+L` or the dock's rocket: every shelf item and pinned program as large icons, tab pills, pinyin search, arrow-key navigation |
| Style presets (1.3) | Five complete looks (Frost Minimal, Midnight Glow, Crystal Clear, Obsidian Focus, Business Clean) set the dashboard theme, the glass, opacity and corner radius of boxes and notes, the dock style and opacity and the accent in one click; the dock's position and icon size, the top bar switch and the boxes' places stay as they are, and any later tweak unselects the preset |
| Accent colour and wallpaper colour (1.3) | Eight hand-picked swatches, or the colour of the current wallpaper (optionally whenever the wallpaper changes); the dashboard, pop-ups, boxes and notes, dock, launchpad, fan stacks and top bar change together; the colour-wheel algorithm keeps white button text and accent text at WCAG AA in the light and the dark theme |
| Ten languages (1.3) | Traditional and Simplified Chinese, English, Japanese, Korean, German, Russian, Spanish, Brazilian Portuguese and French, picked from Windows on first start; fonts, the top bar date, the dock calendar's month and weather place names follow the language |

See [CHANGELOG.md](CHANGELOG.md) (Traditional Chinese) for every release.

## Quick start

1. Download `DeskVault.exe` from [Releases](https://github.com/Carinoasd/DeskVault/releases/latest) (a portable single file with the .NET 8 runtime included).
2. Optionally compare it with the release's `SHA256SUMS.txt`:

   ```powershell
   Get-FileHash .\DeskVault.exe -Algorithm SHA256
   ```

3. Run it. If Windows SmartScreen shows "Windows protected your PC" on the first run (common for a new release that has not built up download reputation yet), check that the hash from step 2 matches `SHA256SUMS.txt`, then choose **More info → Run anyway**.
4. Follow the welcome wizard: pick a language, let Smart categorize put your desktop shortcuts into boxes, and decide whether to hide the Windows desktop icons.

| Shortcut | Action |
|---|---|
| `Alt+Q` | Quick search; start with `=` for the calculator or `>` for system commands |
| `Alt+W` | Drop shelf |
| `Alt+H` | Show / hide every box and note |
| `Alt+L` | Full-screen launchpad (while the floating dock is on) |
| `Space` | Quick preview of the selected item |
| `Ctrl+F` or just type | Live filter inside a box |

Data lives in `%LocalAppData%\DeskVault\` (SQLite database, icon cache, logs, pre-upgrade backups).
To uninstall, turn off start-up and the `.deskvault` file association under Settings & backup, choose Exit in the tray menu (the desktop icons come back), then delete `DeskVault.exe` and that folder.

## Security by design

- **No Explorer hijacking**: boxes are separate `WS_EX_TOOLWINDOW` windows kept at the bottom with `WM_WINDOWPOSCHANGING`; the desktop icons are only toggled with `ShowWindow` and always restored on exit, including the guarded exit.
- **Minimal hooks**: an out-of-context `SetWinEventHook`, a `WH_MOUSE_LL` hook on its own thread and `AddClipboardFormatListener`, all released by the exit guard.
- **The Windows taskbar is left alone**: the floating dock is DeskVault's own topmost tool window; it never hides, changes or injects into `Shell_TrayWnd` or Explorer — pair it with Windows' own "Automatically hide the taskbar". Windows are listed with read-only queries such as `EnumWindows` and closed only with `WM_CLOSE`; live-preview DWM thumbnails and the dock's out-of-context hooks are all released by the exit guard. The top bar's "always show" uses Windows' standard docked-toolbar API on its own window only (`ABM_NEW` / `ABM_QUERYPOS` / `ABM_SETPOS` / `ABM_REMOVE`) and gives the room back however DeskVault ends.
- **Genie and weather privacy**: the genie draws only the window being minimised from the dock into memory with `PrintWindow` — never the screen, never a file — and lets it go when the animation ends; minimised-window thumbnails stay in memory and go when the window is restored or closed. The weather is off by default (no network connection exists then); when on it talks only to Open-Meteo over HTTPS and sends only the city name or its coordinates. The top bar reads `GetSystemTimes`, `GlobalMemoryStatusEx` and `NetworkInterface` — no WMI, no performance counters.
- **Wallpaper colour**: only the wallpaper's picture file is read, shared and read-only (`FileShare.ReadWrite | FileShare.Delete`), closed as soon as it is in memory and decoded straight to a thumbnail of at most 96 px that is released at once — never the screen, never a file written, never the path in the log. "Follow the wallpaper when it changes" is off by default; only while it is on does DeskVault listen for system setting changes, and the listener is always removed on exit.
- **File safety**: deletions go to the Recycle Bin; moves never overwrite and cross-volume moves verify before removing the source; the public desktop, shortcuts and pinned items are never moved automatically; emptying the Recycle Bin always asks first.
- **Clipboard privacy**: content marked private by password managers (`ExcludeClipboardContentFromMonitorProcessing`, `CanIncludeInClipboardHistory = 0`, …) is never read.
- **Backup and restore**: `.deskvault` files are checked against Zip-Slip, a SHA-256 manifest, size limits and free space; only known tables and columns are imported, and an emergency backup is saved before restoring.
- **Updates**: only this project's GitHub release downloads are accepted, and the swap happens only after the SHA-256 and 64-bit executable checks pass, with automatic rollback.

See [SECURITY.md](SECURITY.md) to report a vulnerability.

## Building from source

Requires Windows and the .NET 8 SDK:

```powershell
dotnet build DeskVault.sln
```

```powershell
dotnet test DeskVault.sln
```

```powershell
powershell -ExecutionPolicy Bypass -File .\publish.ps1
```

Sandboxed walkthrough with screenshots (a temporary desktop under `%TEMP%`; your real desktop, settings and clipboard are never touched):

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\smoke.ps1 -Fresh -ExtraArgs --demo
```

Pushing a `v*` tag runs the [release workflow](.github/workflows/release.yml), which builds, tests and publishes `DeskVault.exe` with `SHA256SUMS.txt`.

### Command line

| Argument | Meaning |
|---|---|
| `<file>.deskvault` | Opens the restore confirmation (file association or a file dropped on the exe); handed to the running DeskVault if there is one |
| `--startup` | Used by start-up with Windows |
| `--lang zh-TW \| zh-CN \| en \| ja \| ko \| de \| ru \| es \| pt-BR \| fr` | Interface language |
| `--theme Light \| Dark \| System` | Theme |
| `--capture <folder>` | Diagnostics: renders every window to PNG and exits |
| `--demo` | Sandbox only (`DESKVAULT_DESKTOP` set): walks through the screens together with `--capture` |
| `--cmd <command>` | Remote-controls the running DeskVault (below); exit code `0` done, `1` not a valid command, `2` DeskVault is not running |

| `--cmd` command | Action |
|---|---|
| `toggle-desktop` | Show / hide all shelves and notes |
| `toggle-dock` | Floating dock on / off |
| `toggle-topbar` | Top bar on / off |
| `toggle-quiet` | Quiet mode on / off |
| `toggle-theme` | Dark / light |
| `search` | Quick search |
| `launchpad` | Launchpad |
| `dropshelf` | Drop shelf |
| `dashboard [page]` | Dashboard: `shelves` `tidy` `notes` `workspaces` `duplicates` `radar` `history` `settings` `dock` |
| `tidy-preview` | Preview a clean-up now |
| `workspace <name>` | Starts a workspace (same safety checks; one restored from a backup is confirmed first) |

Read [CONTRIBUTING.md](CONTRIBUTING.md) before opening a pull request.

## License

DeskVault is open source under the [GNU General Public License v3.0](LICENSE), Copyright (c) 2026 Carinoasd.

- You may use, study, modify and redistribute it; redistributed original or modified versions must publish their complete source under GPL-3.0 and keep the copyright and license notices.
- Closed-source copies or sales of this project or its modifications are not permitted without permission; contact [Carinoasd](https://github.com/Carinoasd) on GitHub for closed-source or commercial licensing.
- Third-party components and their licenses are listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) and under Settings & backup → About.

## Support

If DeskVault helps you, you can support its development through Alipay. Thank you!

<img src="docs/sponsor-qr.jpg" alt="Alipay sponsor QR code" width="220">
