<div align="center">

<img src="src/DeskVault.App/Assets/DeskVault.png" alt="DeskVault" width="96">

# DeskVault

**Windows 全能桌面收纳、便笺与智能归档管家**

[繁體中文](README.md) · **简体中文** · [English](README.en.md)

[![Build](https://github.com/Carinoasd/DeskVault/actions/workflows/build.yml/badge.svg)](https://github.com/Carinoasd/DeskVault/actions/workflows/build.yml)
[![Release](https://github.com/Carinoasd/DeskVault/actions/workflows/release.yml/badge.svg)](https://github.com/Carinoasd/DeskVault/actions/workflows/release.yml)
[![License: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-blue.svg)](LICENSE)

<img src="docs/screenshots/00-hero-demo.gif" alt="DeskVault 1.2：深色 Dock 波浪放大、弧线扇形堆叠与全屏启动台" width="960">

</div>

DeskVault 把散落的快捷方式、免安装工具、截图、文档与续费提醒，收进半透明的分页收纳盒与便笺，并以“冷却期＋建议模式＋Dry Run＋一键撤销”安全地自动归档桌面杂乱文件。1.2 起另有可选的悬浮玻璃 Dock、实时窗口预览、扇形堆叠、神灯下收、顶部状态栏、Dock 天气与全屏启动台；1.3 加入一键美学主题、全色环强调色与壁纸取色，界面支持 10 种语言。免安装单文件，不联网（检查更新与默认关闭的天气除外），不注入 Explorer。

- **兼容**：Windows 10 IoT Enterprise LTSC 2021、Windows 10、Windows 11（x64）
- **语言**：繁體中文、简体中文、English、日本語、한국어、Deutsch、Русский、Español、Português (Brasil)、Français，首次启动按系统语言自动选择，可随时切换
- **技术**：C# / .NET 8 / WPF ＋ WPF-UI（Fluent）＋ CommunityToolkit.Mvvm ＋ SQLite

## 截图

截图多为繁体中文界面；切换到简体中文后所有文字都会跟着改变。

<table>
  <tr>
    <td width="50%" align="center"><img src="docs/screenshots/69-presets-and-accent.png" alt="一键美学主题与强调色"><br><sub>一键美学主题、强调色与壁纸取色（1.3）</sub></td>
    <td width="50%" align="center"><img src="docs/screenshots/70-preset-midnight-glow.png" alt="深夜流光"><br><sub>“深夜流光”：深色主控台、深邃暗黑 Dock 与海蓝强调色（1.3）</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/71-i18n-japanese.png" alt="日本語"><br><sub>日语界面（1.3）</sub></td>
    <td align="center"><img src="docs/screenshots/72-i18n-german.png" alt="Deutsch"><br><sub>德语界面（1.3）</sub></td>
  </tr>
  <tr>
    <td width="50%" align="center"><img src="docs/screenshots/67-topbar-and-dock.png" alt="顶部状态栏与浮动 Dock"><br><sub>顶部状态栏与浮动 Dock（天气图标、最小化窗口）</sub></td>
    <td width="50%" align="center"><img src="docs/screenshots/65-dock-fan-stack.png" alt="扇形堆叠"><br><sub>扇形展开堆叠</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/66-dock-minimized-weather.png" alt="深邃暗黑 Dock"><br><sub>深邃暗黑 Dock：天气与最小化窗口缩略图</sub></td>
    <td align="center"><img src="docs/screenshots/68-dashboard-dock-v12.png" alt="浮动 Dock 设置"><br><sub>控制台“浮动 Dock”页：堆叠、神灯、天气、顶部状态栏</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/57-dock-light-wave.png" alt="浮动 Dock"><br><sub>经典悬浮玻璃与波浪放大</sub></td>
    <td align="center"><img src="docs/screenshots/58-dock-deep-dark.png" alt="深邃暗黑玻璃"><br><sub>深邃暗黑玻璃</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/59-dock-stack.png" alt="文件夹堆叠"><br><sub>网格文件夹堆叠</sub></td>
    <td align="center"><img src="docs/screenshots/60-launchpad.png" alt="全屏启动台"><br><sub>全屏启动台（<code>Alt+L</code>）</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/63-dock-left-flat-dark.png" alt="左侧停靠"><br><sub>左侧停靠、极简平贴胶囊</sub></td>
    <td align="center"><img src="docs/screenshots/64-recycle-confirm.png" alt="清空回收站"><br><sub>清空回收站确认：白字红底</sub></td>
  </tr>
  <tr>
    <td width="50%" align="center"><img src="docs/screenshots/01-dashboard-shelves.png" alt="控制台"><br><sub>控制台：桌面收纳盒</sub></td>
    <td width="50%" align="center"><img src="docs/screenshots/11-shelf-box.png" alt="分页收纳盒"><br><sub>分页收纳盒</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/23-multiselect.png" alt="多选"><br><sub>多选与整批拖拽</sub></td>
    <td align="center"><img src="docs/screenshots/45-color-tags.png" alt="色标"><br><sub>色标与筛选</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/27-quick-preview-text.png" alt="快速预览"><br><sub>空格键快速预览</sub></td>
    <td align="center"><img src="docs/screenshots/30-clipboard-history.png" alt="剪贴板历史"><br><sub>暂存架与剪贴板历史</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/49-alt-q-calculator.png" alt="Alt+Q 计算器"><br><sub><code>Alt+Q</code> 计算器</sub></td>
    <td align="center"><img src="docs/screenshots/51-alt-q-commands.png" alt="Alt+Q 系统指令"><br><sub><code>Alt+Q</code> 系统指令</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/08-dry-run.png" alt="Dry Run"><br><sub>归档前 Dry Run 预览</sub></td>
    <td align="center"><img src="docs/screenshots/52-rule-test.png" alt="规则试算"><br><sub>规则试算</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/15-sticky-note.png" alt="便笺"><br><sub>便笺与到期提醒</sub></td>
    <td align="center"><img src="docs/screenshots/53-history-stats.png" alt="操作历史"><br><sub>操作历史与清理统计</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/34-workspaces.png" alt="工作场景"><br><sub>工作场景</sub></td>
    <td align="center"><img src="docs/screenshots/20-dark-live-shelves.png" alt="深色主题"><br><sub>深色主题</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/55-open-backup-confirm.png" alt="打开备份文件"><br><sub>双击 <code>.deskvault</code> 打开还原确认</sub></td>
    <td align="center"><img src="docs/screenshots/56-backup-association.png" alt="备份设置"><br><sub>备份与文件关联</sub></td>
  </tr>
</table>

## 功能

| 模块 | 要点 |
|---|---|
| 分页收纳盒 | 虚拟分组（只存引用，不搬原文件）与文件夹映射；多分页、滚轮切换；文件夹钻入＋面包屑；失效链接灰显；以管理员身份运行；卷帘折叠、磁吸、锁定；多显示器布局快照；网格图标或紧凑列表；字号与圆角可调 |
| 收纳盒操作 | 拖拽排序（插入线）、跨分页／跨盒移动（`Ctrl` 复制）；`Ctrl`／`Shift`／`Ctrl+A`／框选多选、整批拖拽与右键菜单；方向键、`F2` 重命名、`Enter` 打开、`Delete` 移除；6 色色标；盒内即时筛选（拼音首字母）；文件夹盒可新建文件夹与 `.txt`／`.md` |
| 桌面行为 | 桌面新文件自动入盒（未读角标）；`Win + D` 时盒子保持可见；双击壁纸隐藏／显示全部盒子；回收站与“此电脑”系统项目；可隐藏 Windows 原生桌面图标（退出时恢复） |
| 便笺与到期提醒 | 备忘、可拖拽排序的待办、到期卡片（自定义橙／红提醒天数、续费后自动顺延）、5 色色条、导出 Markdown |
| 暂存架 | 屏幕边缘 2px 感应条或 `Alt+W`；累积多批文件再一次拖出、打包 ZIP；剪贴板历史分页（搜索、置顶、纯文本写回，隐私内容一律不记录） |
| 快速预览 | 收纳盒、暂存架与 `Alt+Q` 均可按 `Space`：图片、文本与代码、文件信息与 SHA-256 |
| 自动归档 | 建议／全自动／手动三种模式、冷却期、锁定文件延后、白名单与置顶豁免、积木式规则编辑器、规则试算、Dry Run 预览、整批／单文件撤销、累计清理统计 |
| `Alt+Q` 极速搜索 | 收纳盒＋桌面＋已归档文件；拼音首字母、模糊匹配、Frecency；`=` 计算器、进制与容量换算、`>` 系统指令 |
| 工作场景 | 一键打开多个程序、文件夹与网址，可捕获当前窗口位置并自动归位 |
| 清理双宝 | 重复文件三段哈希比对、大文件雷达 Top 50；删除一律进回收站 |
| 备份与更新 | 单文件 `.deskvault` 完整备份与校验还原；只从 GitHub 官方 Release 检查更新，哈希校验失败自动回滚 |
| 免打扰 | 全屏游戏、视频与演示时自动暂停感应条、双击壁纸与通知；也可手动开启 1 小时或直到关闭 |
| 浮动 Dock（1.2） | 底／左／右悬浮玻璃胶囊（经典玻璃、深邃暗黑、极简平贴）；余弦曲线波浪放大（1.0×–1.7×）与名称气泡；固定程序＋运行中程序（同程序多窗口合并、圆点指示）；此电脑、启动台、动态日历、控制台角标、极速搜索；拖入即固定、拖拽排序、拖出移除、拖文件给程序打开、拖进回收站；智能自动隐藏与全屏免打扰联动；多显示器（仅主显示器／跟随鼠标） |
| 实时窗口预览 | 悬停运行中程序即以 DWM 实时缩略图并排显示每个窗口，点击聚焦、`×` 以 `WM_CLOSE` 关闭 |
| 文件夹堆叠 | 下载、桌面归档、收纳盒分页等：8 个以内沿悬浮弧线扇形展开（倾斜图标＋文件名胶囊＋顶端“在文件资源管理器中打开”），更多则弹出最新 24 个项目的网格卡片；方向键、`Enter`、`Space` 快速预览、`Esc` |
| 神灯下收（1.2） | 点击当前前台程序的 Dock 图标，窗口沿漏斗曲面“倒进”Dock（也可选缩放或关闭）；画面只存在内存、不写入磁盘；Dock 右段列出最小化窗口（缩略图＋程序徽章），点击以反向神灯还原，右键还原或关闭 |
| 顶部状态栏（1.2，默认关闭） | 浮动玻璃顶部栏（28 DIP）：前台程序名称、网速、CPU／内存、搜索／启动台／免打扰／音量、日期时间；始终显示（像停靠工具栏一样保留空间）／自动隐藏／窗口最大化时隐藏；全屏时自动隐藏 |
| Dock 天气（1.2，默认关闭） | 动态天气图标＋红色温度徽章＋详情卡；数据来自 Open-Meteo（HTTPS、免 Key、只传城市名称），每 30 分钟更新；关闭时零网络请求 |
| 全屏启动台 | `Alt+L` 或 Dock 火箭图标；收纳盒全部项目＋固定程序的大图标网格、分页胶囊、拼音搜索、方向键导航 |
| 一键美学主题（1.3） | 5 套整体风格（极简白霜、深夜流光、通透光影、极暗专注、商务平贴）一键同步主控台主题、收纳盒与便笺的材质／透明度／圆角、Dock 样式与透明度及强调色；不动 Dock 位置、图标大小、顶部状态栏开关与收纳盒坐标，任何微调都会自动取消选中 |
| 强调色与壁纸取色（1.3） | 8 个精选色块，或从当前壁纸取色（可在更换壁纸时自动更新）；主控台、弹出窗口、收纳盒与便笺、Dock、启动台、扇形堆叠与顶部状态栏同步换色；全色环派色保证按钮白字与强调字在浅色、深色主题都达到 WCAG AA |
| 10 种界面语言（1.3） | 繁中、简中、英、日、韩、德、俄、西、巴西葡、法，首次启动按 Windows 语言自动选择；字体、顶部状态栏日期、Dock 日历月份与天气地名都按语言显示 |

完整版本变化见 [CHANGELOG.md](CHANGELOG.md)（繁体中文）。

## 快速开始

1. 到 [Releases](https://github.com/Carinoasd/DeskVault/releases/latest) 下载 `DeskVault.exe`（免安装单文件，已内置 .NET 8 运行时）。
2. 如需确认文件完整，可比对 Release 附带的 `SHA256SUMS.txt`：

   ```powershell
   Get-FileHash .\DeskVault.exe -Algorithm SHA256
   ```

3. 双击运行。首次运行若出现 Windows SmartScreen“Windows 已保护你的电脑”，这是新版本尚未积累下载信誉时的常见提示：确认上一步的哈希值与 `SHA256SUMS.txt` 一致后，点击“更多信息”→“仍要运行”即可。
4. 按引导向导选择语言、让“智能分类”把桌面快捷方式收进盒子，并决定是否隐藏原生桌面图标。

| 快捷键 | 作用 |
|---|---|
| `Alt+Q` | 极速搜索；`=` 开头为计算器，`>` 开头为系统指令 |
| `Alt+W` | 文件暂存架 |
| `Alt+H` | 显示／隐藏全部盒子与便笺 |
| `Alt+L` | 全屏启动台（浮动 Dock 开启时） |
| `Space` | 快速预览选中的项目 |
| `Ctrl+F` 或直接输入 | 收纳盒内即时筛选 |

数据保存在 `%LocalAppData%\DeskVault\`（SQLite 数据库、图标缓存、日志、升级前备份）。
卸载时先在“设置与备份”关闭开机自启动与 `.deskvault` 文件关联，从托盘菜单“退出”（原生桌面图标会自动恢复），再删除 `DeskVault.exe` 与上述文件夹即可。

## 安全设计

- **不劫持 Explorer**：盒子是独立的 `WS_EX_TOOLWINDOW` 窗口，通过 `WM_WINDOWPOSCHANGING` 固定在底层；原生桌面图标只用 `ShowWindow` 切换，退出（含保底退出）时一定恢复。
- **Hook 最小化**：只有进程外的 `SetWinEventHook`、独立线程的 `WH_MOUSE_LL` 与 `AddClipboardFormatListener`，全部登记在退出保底机制中解除。
- **不动 Windows 任务栏**：浮动 Dock 是 DeskVault 自己的置顶工具窗口，绝不隐藏、修改或注入 `Shell_TrayWnd`／Explorer，建议搭配 Windows 内置的“自动隐藏任务栏”。窗口列表只用 `EnumWindows` 等只读查询，关闭窗口只发送 `WM_CLOSE`；实时预览的 DWM 缩略图与 Dock 的进程外 Hook 全部登记在退出保底机制中释放。顶部状态栏的“始终显示”只对自己的窗口使用 Windows 标准停靠工具栏 API（`ABM_NEW`／`ABM_QUERYPOS`／`ABM_SETPOS`／`ABM_REMOVE`），任何退出方式都会归还空间。
- **神灯与天气隐私**：神灯动画只以 `PrintWindow` 把“正从 Dock 最小化的那个窗口”画进内存，不截取屏幕、不写入任何文件，动画结束即释放；最小化缩略图只留在内存，窗口还原或关闭即清除。天气默认关闭（关闭时不建立任何网络连接），开启后只以 HTTPS 连接 Open-Meteo，只传城市名称或其坐标。顶部状态栏的监控只用 `GetSystemTimes`、`GlobalMemoryStatusEx` 与 `NetworkInterface`，不用 WMI 或性能计数器。
- **壁纸取色**：只以只读、共享（`FileShare.ReadWrite | FileShare.Delete`）方式读取壁纸图片文件，读进内存后立即关闭文件，解码成最长边 96 px 的缩略图即释放；从不截取屏幕、不写入磁盘、日志不记录路径。“更换壁纸时自动取色”默认关闭，只在开启时监听系统设置变化，退出时一律解除。
- **文件安全**：删除一律送回收站；移动永不覆盖、跨磁盘先校验再删除源文件；公共桌面、快捷方式与置顶项目永不自动移动；清空回收站前一定确认。
- **剪贴板隐私**：密码管理器等标记为隐私（`ExcludeClipboardContentFromMonitorProcessing`、`CanIncludeInClipboardHistory = 0` 等）的内容一律不读取。
- **备份还原**：`.deskvault` 防 Zip-Slip、校验 SHA-256 清单、限制总量并检查磁盘空间；数据库只导入已知的表与列，还原前自动另存紧急备份。
- **更新**：只接受本项目的 GitHub Release 下载地址，SHA-256 与 64 位可执行文件校验通过才替换，失败自动回滚。

漏洞报告方式见 [SECURITY.md](SECURITY.md)。

## 从源码构建

需要 Windows 与 .NET 8 SDK：

```powershell
dotnet build DeskVault.sln
```

```powershell
dotnet test DeskVault.sln
```

```powershell
powershell -ExecutionPolicy Bypass -File .\publish.ps1
```

沙盒走查（以 `%TEMP%` 下的临时文件夹作为桌面并自动截图，不碰真实桌面、设置与剪贴板）：

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\smoke.ps1 -Fresh -ExtraArgs --demo
```

推送 `v*` 标签时，[release 工作流](.github/workflows/release.yml) 会构建、测试并发布 `DeskVault.exe` 与 `SHA256SUMS.txt`。

### 命令行参数

| 参数 | 说明 |
|---|---|
| `<文件>.deskvault` | 打开还原确认（文件关联或拖到 exe 上）；已在运行时交给正在运行的 DeskVault |
| `--startup` | 由开机自启动调用 |
| `--lang zh-TW \| zh-CN \| en \| ja \| ko \| de \| ru \| es \| pt-BR \| fr` | 指定界面语言 |
| `--theme Light \| Dark \| System` | 指定主题 |
| `--capture <文件夹>` | 诊断：把所有窗口渲染成 PNG 后退出 |
| `--demo` | 仅限沙盒（设置 `DESKVAULT_DESKTOP`）：配合 `--capture` 自动走过各画面 |
| `--cmd <指令>` | 遥控正在运行的 DeskVault（下表）；退出码 `0` 成功、`1` 指令无效、`2` DeskVault 未运行 |

| `--cmd` 指令 | 动作 |
|---|---|
| `toggle-desktop` | 显示／隐藏全部盒子与便笺 |
| `toggle-dock` | 开关浮动 Dock |
| `toggle-topbar` | 开关顶部状态栏 |
| `toggle-quiet` | 开关免打扰 |
| `toggle-theme` | 切换深色／浅色 |
| `search` | 极速搜索 |
| `launchpad` | 启动台 |
| `dropshelf` | 文件暂存架 |
| `dashboard [页面]` | 控制台：`shelves` `tidy` `notes` `workspaces` `duplicates` `radar` `history` `settings` `dock` |
| `tidy-preview` | 立即预览大扫除 |
| `workspace <名称>` | 启动工作场景（照常安全检查；备份还原的需先确认） |

参与开发请先阅读 [CONTRIBUTING.md](CONTRIBUTING.md)。

## 许可协议

DeskVault 以 [GNU General Public License v3.0](LICENSE) 开源，Copyright (c) 2026 Carinoasd。

- 可以自由使用、研究、修改与再分发；分发原版或修改版时，必须同样以 GPL-3.0 公开完整源码并保留版权与许可声明。
- 未经授权，不得将本项目或其修改版改为闭源后复制、销售；需要闭源或商业授权请通过 GitHub 联系 [Carinoasd](https://github.com/Carinoasd)。
- 第三方组件与许可列于 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)，程序内“设置与备份 → 关于”也可查看。

## 支持与赞助

如果 DeskVault 对你有帮助，欢迎扫描支付宝二维码支持开发，谢谢！

<img src="docs/sponsor-qr.jpg" alt="支付宝赞助二维码" width="220">
