# Axure 贴图助手 v1.0.3 by 东日（AxurePaste）

解决 Axure RP 9 / 10 / 11 复制原型后，粘贴到钉钉 / 飞书 / 其他富文本框里变成 `(%AXURE-RP-DATA-PRESENTED%)` 而不是图片的问题；同时支持在资源管理器里右键把剪贴板里的 Axure 原型粘贴成 PNG 文件。

- 当前版本：1.0.3
- 支持版本：**Axure RP 9 / 10 / 11**（剪贴板识别按 `AxureClipboardDocument*` 前缀与 HTML 占位符 `AXURE-RP-DATA-PRESENTED`，不绑定版本号；下文实测数据采集自 Axure RP 11）
- 安装位置（本机编译安装后）：`%LOCALAPPDATA%\Programs\AxurePaste\AxurePaste.exe`（.NET Framework 4.8 版，exe 约 241 KB + 同名 `.exe.config`；Win10 1903+ / Win11 系统自带 4.8 运行时，无需另装）
- 直接可用的成品：`dist\AxurePaste.exe` + `dist\AxurePaste.exe.config`（拷到任意目录双击即可，开机自启/右键菜单在首次运行后自动注册）
- 源码：`AxurePaste\`（C# / .NET Framework 4.8 WinForms）

---

## 一、问题原因（来自本机剪贴板实测）

在 Axure RP 9 / 10 / 11 里复制原型后，剪贴板里同时被写入了这些格式（三者机制相同，下面为本机 Axure RP 11 的实测数据）：

| 格式 ID | 名称 | 大小 | 内容 |
|---|---|---|---|
| 49917 | `AxureClipboardDocument11.0.0.0` | 107,585 B | Axure 私有文档数据（供 Axure 自身粘贴） |
| 49918 | `AxureMastersTransferred` | 484 B | Axure 私有 |
| 49919 | `Csv` | 8 B | `標題 1` |
| 49836 | `System.Drawing.Bitmap` | 79,774 B | .NET 序列化位图 |
| 49414 | `HTML Format` | 153 B | `...<!--StartFragment-->(%AXURE-RP-DATA-PRESENTED%)<!--EndFragment-->...` |
| 8 | `CF_DIB` | 559,292 B | **已经渲染好的位图（451×310，32bpp）** |
| 17 | `CF_DIBV5` | 559,376 B | 同上 V5 头 |
| 2 | `CF_BITMAP` | — | 位图句柄 |
| 49171 | `Ole Private Data` | 456 B | OLE 私有数据 |
| 49161 | `DataObject` | 8 B | .NET 内部标记 |

关键结论：**Axure 其实已经把位图放进剪贴板了**（就是 `CF_DIB` / `CF_DIBV5`，把它导出来就是一张 451×310 的完整位图），但同时又放了一个内容只有占位符的 `HTML Format`。钉钉、飞书这类 Chromium 内核的富文本框在粘贴时优先取 `text/html`，于是拿到的只有那串占位符；企业微信这类优先取位图的软件则正常。

对照验证（用 Edge / Chromium 的 contenteditable 模拟富文本框）：

| 剪贴板状态 | 粘贴结果 |
|---|---|
| 原始 Axure 剪贴板 | `types=[text/html, Files] imgs=0`（只粘进了占位符文本） |
| 去掉 HTML、只留图片格式 | `types=[Files] imgs=1 img[src=data:image/png;base64,... natural=451x310]`（成功粘成图片） |

---

## 二、软件做了什么

后台托盘常驻，监听剪贴板变化（`AddClipboardFormatListener`）。检测到剪贴板里有 Axure 内容（存在 `AxureClipboardDocument*` 私有格式，或 HTML 中含 `AXURE-RP-DATA-PRESENTED`）时，立即把剪贴板重写为：

- `PNG`（注册格式，给 Chromium 系应用：钉钉、飞书、Electron、WebView2）
- `CF_DIB` / `CF_DIBV5`（给传统 Win32 / GDI 应用：Word、WPS、微信、画图等）
- 保留无害的 Axure 格式：`AxureMastersTransferred`、`Csv`、`System.Drawing.Bitmap`（字节逐一致；Excel 仍能按 `Csv` 粘贴表格）
- **双形态（1.0.3）**：实测发现 `AxureClipboardDocument11.0.0.0` 与 Axure 的 `Ole Private Data` 这两个格式只要出现在剪贴板里，资源管理器就把自带「粘贴」置灰（见下节实验）。因此剪贴板分两种形态，按前台窗口自动切换：
  - **lite**（默认，前台不是 Axure 时）：不含这两个格式 → 资源管理器「粘贴 / Ctrl+V」可用，钉钉/飞书照常粘成图片
  - **full**（前台切回 Axure 时自动恢复）：把这两个格式原样补回 → Axure 内部 Ctrl+V 仍能粘回原型
  - 切换由前台窗口事件驱动（`SetWinEventHook(EVENT_SYSTEM_FOREGROUND)` + 300ms 定时兜底），仅当剪贴板仍是本工具写入的内容（带标记 `full`/`lite`）时才重写；可在托盘菜单关闭「兼容 Axure 内部粘贴」
- 写入标记 `AxurePasteImageClipboard`，防止自己触发自己形成循环
- **删除** `HTML Format` 占位符（以及 .NET 的 `DataObject` 内部标记）
- 额外写入一整套 Shell 文件复制格式，指向刚生成的临时 PNG 文件 `%APPDATA%\AxurePaste\clipboard\Axure原型_yyyyMMdd_HHmmss.png`，让资源管理器自带「粘贴 / Ctrl+V」启用：
  - `CF_HDROP`（格式 15）：DROPFILES 头 + UTF-16LE 路径 + 双 `\0`
  - `Shell IDList Array`（CFSTR_SHELLIDLIST / CIDA）：`cidl` + 偏移表 + 父目录 PIDL + 项目 PIDL（`ILCreateFromPathW` → `ILFindLastID` 取父前缀 + 2 字节 0 终止符；`ILGetSize` 取子 PIDL）
  - `Preferred DropEffect`：DWORD `5`（复制，与资源管理器自身复制一致）
  - **只写 `CF_HDROP` 时资源管理器「粘贴」仍是灰的（1.0.1 实测），CIDA 才是资源管理器判定可粘贴的主依据**
  - 临时文件保留 24 小时后自动清理，当前文件始终保留。可在托盘菜单关闭本项（「资源管理器原生粘贴 / Ctrl+V 可用」）

不是 Axure 内容（普通文本、其他软件的图片等）时完全不碰剪贴板。

---

## 三、使用方式

### 1. 粘贴成图片（钉钉 / 飞书 / 文档 / 聊天框……）

1. 在 Axure 里选中原型，`Ctrl+C`
2. 直接到目标输入框 `Ctrl+V` —— 就是图片

默认开机自启、后台常驻，无需任何额外操作。首次成功转换会弹一次托盘气泡提示。

> 若 Axure 复制后立刻切到别的软件粘贴太快（毫秒级），可能偶尔遇到还没转换完的情况，再粘一次或按 `Ctrl+Alt+V` 即可。

### 2. 资源管理器粘贴成图片文件（原生粘贴，1.0.3 修复）

在 Axure `Ctrl+C` 复制后，到任意文件夹窗口（或桌面）里：

- 右键 → **粘贴**，或直接按 `Ctrl+V`；
- 当前目录会立刻出现图片文件 `Axure原型_yyyyMMdd_HHmmss.png`（内容就是刚才复制的原型）。

原理（1.0.3）：转换时写入 `CF_HDROP` + `Shell IDList Array`(CIDA) + `Preferred DropEffect=5` 指向临时 PNG；同时**不写** `AxureClipboardDocument*` 与 `Ole Private Data`（这两个格式会让资源管理器把「粘贴」置灰）。由于前台不是 Axure，剪贴板此时就是 lite 形态，直接粘贴即可。

其他方式（备用）：

- 自定义右键菜单项「**粘贴 Axure 图片到此处**」仍然保留（文件夹空白处 / 桌面空白处 / 文件夹图标上右键；Win11 在「显示更多选项」里），即使托盘没运行也能用；
- 托盘图标右键 → **「将剪贴板图片另存为 PNG…」**，弹另存为对话框；
- 托盘菜单可关闭「资源管理器原生粘贴 / Ctrl+V 可用（写入临时 PNG）」开关（关闭后剪贴板只含图片格式，适合极少数把文件列表当附件的软件）。

### 3. 托盘菜单（右键托盘图标）

| 菜单项 | 说明 |
|---|---|
| 自动转换（在 Axure 复制后自动变成图片） | 默认开。关掉后剪贴板保持 Axure 原样（仅手动转换/另存生效） |
| 立即将剪贴板转为图片  `Ctrl+Alt+V` | 手动触发一次转换（双击托盘图标同效） |
| 启用全局快捷键 Ctrl+Alt+V | 默认开 |
| 将剪贴板图片另存为 PNG… | 弹另存为对话框 |
| 资源管理器右键菜单：粘贴 Axure 图片 | 注册/移除右键菜单项 |
| 开机自动启动 | 写入/删除 `HKCU\...\Run\AxurePaste` |
| 打开数据文件夹（日志 / 设置） | `%APPDATA%\AxurePaste\` |
| 退出 | 退出托盘（右键菜单与开机启动仍保留注册状态） |

### 4. 命令行参数（供右键菜单调用，也可自己用）

```
AxurePaste.exe                       # 托盘常驻（单实例）
AxurePaste.exe --tray                # 同上
AxurePaste.exe --save-image "<目录>"  # 把剪贴板里的 Axure 原型存成 PNG 到目录
AxurePaste.exe --save-dialog         # 弹另存为对话框
AxurePaste.exe --convert-now         # 立即转换一次剪贴板（不常驻）
```

`--save-image` 直接读剪贴板：有 `PNG` 格式用 PNG，否则读 `CF_DIB`/`CF_DIBV5` 现场转 PNG，所以即使托盘没在运行、或关掉了自动转换，右键菜单依然可用。

---

## 四、已验证项（本机实测）

| 验证项 | 结果 |
|---|---|
| 原始剪贴板粘贴到 Chromium 富文本框 | `imgs=0`，只有占位符文本（复现问题） |
| 转换后粘贴到 Chromium 富文本框（Edge，同一套剪贴板读取逻辑） | `imgs=1 natural=451x310`，成功 |
| 转换后剪贴板格式 | 有 `PNG` / `CF_DIB` / `CF_DIBV5` / 5 个 Axure 私有格式 / 标记，无 `HTML Format`、无文本 |
| 保留的 Axure 私有格式字节 | 与原始剪贴板逐一比对 **IDENTICAL**（5/5） |
| 托盘自动转换（模拟复制 → `WM_CLIPBOARDUPDATE`） | 日志 `converted 451x310 png=79630B srcDib=559292B kept=5 drop=Axure原型_...png`，连续两次复制均正确，无循环 |
| 转换后剪贴板含 `CF_HDROP`（格式 15） | `DragQueryFileW` 解析出 1 个文件，路径存在、79,630 B，即刚生成的 PNG |
| 1.0.1 只写 `CF_HDROP` 后在资源管理器实测 | 右键「粘贴」灰、Ctrl+V 无效 |
| **1.0.2（含 CIDA）桌面原生右键菜单探测** | 仍 **GRAY**；真实复制文件（对照组）为 ENABLED → 说明不是缺 CIDA |
| **组合实验**（`tools\clip_combo_test.py` + `tools\desktop_probe.py`，逐组写剪贴板后读桌面原生菜单「粘贴(P)」状态） | `CF_HDROP` 单独即 ENABLED；`+PNG / +CF_DIB / +DIBV5 / +System.Drawing.Bitmap / +Csv / +AxureMastersTransferred / +标记` 均 ENABLED；**`+AxureClipboardDocument11.0.0.0` → GRAY；`+Ole Private Data`（Axure 版）→ GRAY**；剔除这两个后的完整组合 → ENABLED |
| **1.0.3 lite 形态桌面原生菜单** | `粘贴(P)` **ENABLED**（`NATIVE_SHELL_PASTE: YES`） |
| **1.0.3 前台切换** | 切到 Axure → 剪贴板自动变 full（含 `AxureClipboardDocument11.0.0.0`、`Ole Private Data`，标记 `full`）；Alt+Tab 切走后 → 自动回 lite |
| 1.0.2 `Shell IDList Array`（CIDA）内容 | 751 B，cidl=1，offsets=(12, 617)；用 `SHGetPathFromIDListW` 反解：父 PIDL → `...\AxurePaste\clipboard`，`ILCombine(父,子)` → 与 `CF_HDROP` 路径完全一致（`CIDA_VALID: YES`） |
| `Preferred DropEffect` | `5`（复制） |
| 写入 CIDA 后粘贴到 Chromium 富文本框 | 仍为 `imgs=1 natural=451x310`，没有被当成文件附件 |
| 关闭自动转换后复制 | 剪贴板保持原样，不被改写 |
| 热键 `Ctrl+Alt+V`（自动关闭状态） | 正常触发转换 |
| 复制普通文本 | 剪贴板不被触碰，无日志噪声 |
| `--save-image`（转换后的剪贴板 / 原始 Axure 剪贴板，托盘未运行） | 两种都生成 451×310、79,630 B 的 PNG，图像内容与原始位图一致 |
| 资源管理器界面级 Ctrl+V 自动测试 | 未自动完成：本机资源管理器被 Clover 接管，没有 `CabinetWClass` 窗口可脚本点击；改用 `tools\verify_cida.py` 用 Shell API 验证 CIDA/PIDL 正确，界面效果以人工实测为准 |
| 单实例 | 第二次启动 0.19 s 内退出，只保留一个进程 |
| 开机启动 / 注册表菜单项 | `HKCU\...\Run\AxurePaste` 与 3 个 `shell\AxurePasteImage` 项已写入并核对 |

## 五、局限与未验证项（如实说明）

1. **未在钉钉 / 飞书实机验证**：这台电脑没有安装钉钉、飞书，验证是用 Edge（Chromium 内核）的 contenteditable 做的。钉钉、飞书桌面端都是 Chromium/Electron/WebView2 系，读剪贴板走同一套 `PNG` / `CF_DIB` 逻辑，预期一致；如某个版本有差异，请把现象和 `%APPDATA%\AxurePaste\axurepaste.log` 发我。
2. **Axure 内部粘回原型未做 GUI 实机验证**：已把 `AxureClipboardDocument11.0.0.0` 等 5 个私有格式逐字节保留并写回剪贴板（见上表），按 Axure 的格式设计应可正常 Ctrl+V；若遇到问题，托盘菜单关掉「自动转换」后在 Axure 内粘贴即恢复原始行为（手动转换仍可用）。
3. **Win11 右键菜单位置**：位于「显示更多选项」，一级菜单无法注册。
4. **资源管理器原生粘贴（1.0.3 起可用）**：1.0.1 缺 CIDA，1.0.2 补了 CIDA 仍灰——用桌面原生右键菜单做探针 + 格式组合实验后定位到真正原因：`AxureClipboardDocument11.0.0.0` 与 Axure 的 `Ole Private Data` 会让 Explorer 把「粘贴」置灰。1.0.3 把剪贴板做成 lite/full 双形态并按前台窗口自动切换，已用原生桌面菜单验证 lite 下「粘贴(P)」为 ENABLED。本机资源管理器被 Clover 接管，未做窗口内 Ctrl+V 的自动化点击（桌面菜单已是同一套系统逻辑）。若个别软件把文件列表当附件而非图片，可在托盘菜单取消「资源管理器原生粘贴 / Ctrl+V 可用」。
5. 仅处理 Axure 位图类选区（`CF_DIB` 32bpp BI_RGB / BI_BITFIELDS、24bpp）；若 Axure 某版本只写非标准掩码或压缩 DIB，会保留原剪贴板并弹失败提示（日志有原因）。
6. 图像分辨率取自 Axure 写入剪贴板的位图（与选区等像素，无额外放大）。

---

## 六、卸载

1. 托盘右键 → 退出；
2. 托盘菜单里取消勾选「开机自动启动」「资源管理器右键菜单」（或手动删除 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\AxurePaste` 与 `HKCU\Software\Classes\Directory\Background\shell\AxurePasteImage`、`...\DesktopBackground\shell\AxurePasteImage`、`...\Directory\shell\AxurePasteImage`）；
3. 删除 `%LOCALAPPDATA%\Programs\AxurePaste\` 与 `%APPDATA%\AxurePaste\`。

## 七、重新编译 / 目录说明

```
AxurePaste\           源码（C# .NET Framework 4.8 WinForms）
  AxureConverter.cs   剪贴板识别与重写核心（单次转换快照 Common/AxureOnly，支持 full/lite 双形态）
  DibCodec.cs         DIB/DIBV5 → BGRA → PNG
  ImageClipboard.cs   取剪贴板图片（PNG / DIB）
  ListenerWindow.cs   WM_CLIPBOARDUPDATE / WM_HOTKEY 隐藏窗口
  TrayApp.cs          托盘、菜单、通知、前台监听（SetWinEventHook，full ↔ lite 自动切换）
  ShellIntegration.cs 右键菜单注册表与开机自启
  Cli.cs / Program.cs 命令行模式与入口
  IconFactory.cs      运行时图标（读取内嵌 app.ico）；app.ico 由「蓝色渐变 RP 图片导出图标」生成（16–256 多尺寸、四角透明），同时作为 exe 图标
  Settings.cs         设置读写（手写极简 JSON，兼容 net48）与日志
  Native.cs / ClipboardIo.cs / DibCodec.cs  Win32 P/Invoke 与剪贴板底层读写
  Directory.Build.props  无 4.8 Targeting Pack 时改用系统 4.8 运行时程序集作编译引用
dist\AxurePaste.exe   已编译成品（.NET Framework 4.8，约 241 KB；需与 AxurePaste.exe.config 放一起）
tools\                诊断 / 验证脚本（各脚本头部有用法说明）：
  desktop_probe.py    给桌面发 WM_CONTEXTMENU，读原生右键菜单「粘贴」是 ENABLED 还是 GRAY（关键探针）
  verify_cida.py      用 SHGetPathFromIDListW / ILCombine 校验 Shell IDList Array(CIDA) 内容
  shell_item_probe.py OleGetClipboard → SHCreateShellItemArrayFromDataObject，看 Shell 能否把剪贴板解析成文件项
  edge_paste_test.py + test_paste.html   在 Edge(Chromium) 的 contenteditable 里模拟 Ctrl+V 验证贴图
  fg_switch_test.py   验证前台切到 Axure → full、切走 → lite
  clip_state.py       查看当前剪贴板格式与 HDROP 内容
  capture_clipref.py + clip_combo_test.py   抓取真实 Shell 复制格式并做「格式组合 → 粘贴是否可用」实验
  ClipCompare\        小工具：用 Shell.Application 触发真实文件复制并 dump 剪贴板格式（dotnet build 后用）
  gen_ico_from_png.py 由一张 PNG 生成多尺寸透明 ICO
```

重新编译（需要 .NET SDK；`AxurePaste\Directory.Build.props` 会在本机没有 4.8 Targeting Pack 时自动改用系统自带的 4.8 运行时程序集作编译引用）：

```
cd AxurePaste
dotnet build -c Release
rem 产物：bin\Release\net48\AxurePaste.exe + AxurePaste.exe.config
```

> 体积说明：早期版本是 .NET 8 自包含单文件（把整个运行时 + WinForms/WPF 都打进 exe，约 66 MB）。1.0.3 起改为 .NET Framework 4.8 编译，exe 仅约 241 KB（其中约 200 KB 是内嵌的图标资源），Win10 1903+ / Win11 自带 4.8 无需安装任何运行库；内存占用也从约 110 MB 降到约 29 MB。

## 八、故障排查

- 日志：`%APPDATA%\AxurePaste\axurepaste.log`（记录启动、每次转换的尺寸/字节数、失败原因）
- 设置：`%APPDATA%\AxurePaste\settings.json`
- 粘贴出来仍是占位符：确认托盘图标在运行、菜单里「自动转换」为勾选；或按 `Ctrl+Alt+V` 后再粘贴。
- 资源管理器右键「粘贴」是灰的 / Ctrl+V 无效：确认版本是 1.0.3（托盘菜单第一行显示 `v1.0.3`）、「资源管理器原生粘贴 / Ctrl+V 可用」与「兼容 Axure 内部粘贴」均为勾选，然后回 Axure 重新 `Ctrl+C` 一次；再看 `%APPDATA%\AxurePaste\axurepaste.log` 最后几行：应出现 `variant=lite`（前台为资源管理器/Clover/其他应用时）。若日志显示 `variant=full` 说明当时前台仍被判定为 Axure。
- 资源管理器里找不到自定义菜单项：Win11 请点右键 →「显示更多选项」。
- 临时 PNG 目录：`%APPDATA%\AxurePaste\clipboard\`（24 小时自动清理，可手动删）。
