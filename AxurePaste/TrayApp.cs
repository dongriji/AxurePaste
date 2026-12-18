using System.Diagnostics;
using System.Windows.Forms;

namespace AxurePaste;

/// <summary>托盘主程序：剪贴板监听 + 自动转换 + 菜单。</summary>
internal sealed class TrayApp : ApplicationContext
{
    private const int HotkeyId = 0xA701;

    private readonly Settings _settings;
    private readonly string _exePath;
    private readonly Icon _icon;
    private readonly NotifyIcon _tray;
    private readonly ListenerWindow _listener;
    private readonly ContextMenuStrip _menu;

    private readonly ToolStripMenuItem _miAuto;
    private readonly ToolStripMenuItem _miHotkey;
    private readonly ToolStripMenuItem _miShell;
    private readonly ToolStripMenuItem _miNativePaste;
    private readonly ToolStripMenuItem _miAxureCompat;
    private readonly ToolStripMenuItem _miStartup;

    private bool _converting;
    private bool _sessionTipShown;
    private bool _failTipShown;
    private bool _hotkeyOk;

    // 最近一次转换的快照与当前剪贴板形态（full = 含 Axure 私有格式；lite = 资源管理器可粘贴）
    private ConvertedSnapshot _snap;
    private bool _variantFull;
    private Native.WinEventDelegate _fgProc;   // 必须持有引用，防止回调被 GC
    private IntPtr _fgHook = IntPtr.Zero;
    private System.Windows.Forms.Timer _fgTimer;

    public TrayApp(string exePath)
    {
        _exePath = exePath;
        _settings = Settings.Load();
        _icon = IconFactory.CreateAppIcon();

        _miAuto = new ToolStripMenuItem("自动转换（在 Axure 复制后自动变成图片）") { Checked = _settings.AutoConvert };
        var miConvert = new ToolStripMenuItem("立即将剪贴板转为图片\tCtrl+Alt+V");
        _miHotkey = new ToolStripMenuItem("启用全局快捷键 Ctrl+Alt+V") { Checked = _settings.HotkeyEnabled };
        var miSaveAs = new ToolStripMenuItem("将剪贴板图片另存为 PNG…");
        _miShell = new ToolStripMenuItem("资源管理器右键菜单：粘贴 Axure 图片") { Checked = ShellIntegration.IsContextMenuRegistered() };
        _miNativePaste = new ToolStripMenuItem("资源管理器原生粘贴 / Ctrl+V 可用（写入临时 PNG）") { Checked = _settings.NativeExplorerPaste };
        _miAxureCompat = new ToolStripMenuItem("兼容 Axure 内部粘贴（切回 Axure 时恢复私有格式）") { Checked = _settings.AxureCompat };
        _miStartup = new ToolStripMenuItem("开机自动启动") { Checked = ShellIntegration.IsAutoStartEnabled() };
        var miOpenDir = new ToolStripMenuItem("打开数据文件夹（日志 / 设置）");
        var miExit = new ToolStripMenuItem("退出");

        _miAuto.Click += (s, e) =>
        {
            _settings.AutoConvert = _miAuto.Checked;
            _settings.Save();
            Log.Info("自动转换 -> " + _settings.AutoConvert);
            if (_settings.AutoConvert) ConvertNow(manual: true);
        };
        miConvert.Click += (s, e) => ConvertNow(manual: true);
        _miHotkey.Click += (s, e) =>
        {
            _settings.HotkeyEnabled = _miHotkey.Checked;
            _settings.Save();
            ApplyHotkey(showError: true);
        };
        _miNativePaste.Click += (s, e) =>
        {
            _settings.NativeExplorerPaste = _miNativePaste.Checked;
            _settings.Save();
            Log.Info("原生资源管理器粘贴 -> " + _settings.NativeExplorerPaste);
        };
        _miAxureCompat.Click += (s, e) =>
        {
            _settings.AxureCompat = _miAxureCompat.Checked;
            _settings.Save();
            Log.Info("兼容 Axure 内部粘贴 -> " + _settings.AxureCompat);
            CheckForegroundVariant(); // 关闭时若当前是 full，立即切回 lite
        };
        miSaveAs.Click += (s, e) => SaveImageInteractive();
        _miShell.Click += (s, e) =>
        {
            if (_miShell.Checked)
            {
                if (!ShellIntegration.RegisterContextMenu(_exePath, out string err))
                {
                    _miShell.Checked = false;
                    Balloon("注册右键菜单失败", err, ToolTipIcon.Error);
                }
            }
            else
            {
                ShellIntegration.UnregisterContextMenu();
            }
            _settings.ContextMenu = _miShell.Checked;
            _settings.Save();
        };
        _miStartup.Click += (s, e) =>
        {
            ShellIntegration.SetAutoStart(_miStartup.Checked, _exePath);
            _settings.AutoStart = _miStartup.Checked;
            _settings.Save();
        };
        miOpenDir.Click += (s, e) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Settings.DataDir + "\"") { UseShellExecute = true }); }
            catch (Exception ex) { Log.Warn("打开数据文件夹失败: " + ex.Message); }
        };
        miExit.Click += (s, e) => ExitApplication();

        _menu = new ContextMenuStrip();
        _menu.Items.AddRange(new ToolStripItem[]
        {
            new ToolStripMenuItem("Axure 贴图助手 v1.0.3 by 东日") { Enabled = false },
            new ToolStripSeparator(),
            _miAuto,
            miConvert,
            _miHotkey,
            new ToolStripSeparator(),
            miSaveAs,
            new ToolStripSeparator(),
            _miNativePaste,
            _miAxureCompat,
            _miShell,
            _miStartup,
            new ToolStripSeparator(),
            miOpenDir,
            miExit,
        });
        _menu.Opening += (s, e) =>
        {
            _miAuto.Checked = _settings.AutoConvert;
            _miHotkey.Checked = _settings.HotkeyEnabled;
            _miNativePaste.Checked = _settings.NativeExplorerPaste;
            _miAxureCompat.Checked = _settings.AxureCompat;
            _miShell.Checked = ShellIntegration.IsContextMenuRegistered();
            _miStartup.Checked = ShellIntegration.IsAutoStartEnabled();
        };

        _tray = new NotifyIcon
        {
            Icon = _icon,
            Text = "Axure 贴图助手（Axure 复制 → 任意处粘贴为图片）",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _tray.DoubleClick += (s, e) => ConvertNow(manual: true);

        _listener = new ListenerWindow();
        _listener.ClipboardUpdated += OnClipboardUpdated;
        _listener.HotkeyPressed += OnHotkey;

        // 前台窗口监听：切到/离开 Axure 时自动切换剪贴板形态（full ↔ lite）
        _fgProc = new Native.WinEventDelegate(OnForegroundChanged);
        _fgHook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, _fgProc, 0, 0, Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);
        _fgTimer = new System.Windows.Forms.Timer { Interval = 300 };
        _fgTimer.Tick += (s, e) => CheckForegroundVariant();
        _fgTimer.Start();
        Log.Info("foreground hook=" + (_fgHook != IntPtr.Zero));

        // 首次运行：确保右键菜单与开机启动已按默认设置生效
        if (_settings.ContextMenu && !ShellIntegration.IsContextMenuRegistered())
            ShellIntegration.RegisterContextMenu(_exePath, out _);
        if (_settings.AutoStart && !ShellIntegration.IsAutoStartEnabled())
            ShellIntegration.SetAutoStart(true, _exePath);

        ApplyHotkey(showError: false);

        if (!_settings.HintShown)
        {
            _settings.HintShown = true;
            _settings.Save();
            Balloon("Axure 贴图助手已启动", "在 Axure 里 Ctrl+C 复制原型后，直接到钉钉 / 飞书 / 文档里 Ctrl+V 就是图片；在资源管理器空白处右键可选择「粘贴 Axure 图片到此处」。");
        }
        Log.Info("托盘程序已启动, exe=" + _exePath + ", icon=" + IconFactory.LastSource);
    }

    private void OnClipboardUpdated()
    {
        if (_converting || !_settings.AutoConvert) return;
        ConvertNow(manual: false);
    }

    private void OnHotkey()
    {
        if (!_settings.HotkeyEnabled || !_hotkeyOk) return;
        ConvertNow(manual: true);
    }

    private void ConvertNow(bool manual)
    {
        if (_converting) return;
        _converting = true;
        try
        {
            var r = AxureConverter.TryConvert(out var info, _settings.NativeExplorerPaste, _settings.AxureCompat, out ConvertedSnapshot snap);
            switch (r)
            {
                case ConvertResult.Converted:
                    _snap = snap;
                    _variantFull = info.VariantFull;
                    Log.Info($"converted {info.Width}x{info.Height} png={info.PngBytes}B srcDib={info.DibBytes}B kept={info.PreservedFormats} drop={(info.DropFilePath == null ? "none" : Path.GetFileName(info.DropFilePath))} variant={(info.VariantFull ? "full" : "lite")}");
                    if (manual || !_sessionTipShown)
                    {
                        _sessionTipShown = true;
                        Balloon("Axure 原型已转为图片", $"{info.Width}×{info.Height}，现在可直接粘贴到钉钉 / 飞书 / 文档 / 聊天框（Ctrl+V）。");
                    }
                    break;
                case ConvertResult.AlreadyImage:
                    if (manual) Balloon("剪贴板已经是图片", "直接粘贴即可（Ctrl+V）。");
                    break;
                case ConvertResult.NotAxure:
                    _snap = null; // 剪贴板已被其他程序改写，丢弃快照
                    if (manual) Balloon("剪贴板里没有 Axure 原型", "请先在 Axure 中选中内容并按 Ctrl+C，再按 Ctrl+Alt+V 或双击托盘图标。");
                    break;
                case ConvertResult.Failed:
                    _snap = null;
                    Log.Warn("convert failed: " + info.Error);
                    if (manual || !_failTipShown)
                    {
                        _failTipShown = true;
                        Balloon("转换失败", info.Error ?? "未知错误", ToolTipIcon.Warning);
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error("ConvertNow 异常: " + ex);
        }
        finally
        {
            _converting = false;
        }
    }

    private void OnForegroundChanged(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        CheckForegroundVariant();
    }

    /// <summary>
    /// 根据前台窗口在两种剪贴板形态间切换：
    ///   前台是 Axure → full（带 Axure 私有格式，Axure 内部 Ctrl+V 可用）
    ///   其他（资源管理器/Clover/钉钉/飞书…）→ lite（去掉会让资源管理器「粘贴」置灰的两个私有格式）
    /// 仅当剪贴板仍是本工具写入的内容（带标记）时才重写。
    /// </summary>
    private void CheckForegroundVariant()
    {
        if (_converting || _snap == null) return;
        bool wantFull = _settings.AxureCompat && AxureConverter.IsAxureForeground();
        if (wantFull == _variantFull) return;
        _converting = true;
        try
        {
            if (AxureConverter.RewriteVariant(_snap, wantFull, out string err))
            {
                _variantFull = wantFull;
                Log.Info("variant -> " + (wantFull ? "full (Axure 前台，含私有格式)" : "lite (资源管理器/其他应用可粘贴)"));
            }
            else
            {
                if (err != null && err.Contains("不是本工具")) _snap = null;
            }
        }
        catch (Exception ex)
        {
            Log.Error("CheckForegroundVariant: " + ex);
        }
        finally
        {
            _converting = false;
        }
    }

    private void ApplyHotkey(bool showError)
    {
        Native.UnregisterHotKey(_listener.Handle, HotkeyId);
        _hotkeyOk = false;
        if (_settings.HotkeyEnabled)
        {
            _hotkeyOk = Native.RegisterHotKey(_listener.Handle, HotkeyId,
                Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, Native.VK_V);
            if (!_hotkeyOk)
            {
                Log.Warn("RegisterHotKey(Ctrl+Alt+V) 失败, err=" + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
                if (showError) Balloon("快捷键注册失败", "Ctrl+Alt+V 可能被其他程序占用，可改用托盘图标双击或右键菜单。", ToolTipIcon.Warning);
            }
        }
        Log.Info("hotkey enabled=" + _settings.HotkeyEnabled + " ok=" + _hotkeyOk);
    }

    private void SaveImageInteractive()
    {
        if (!ImageClipboard.TryReadPng(out byte[] png, out int w, out int h, out string err))
        {
            Balloon("没有可保存的图片", err ?? "请先在 Axure 中复制原型。", ToolTipIcon.Warning);
            return;
        }
        using var dlg = new SaveFileDialog
        {
            Title = "保存 Axure 原型图片",
            Filter = "PNG 图片 (*.png)|*.png",
            DefaultExt = "png",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = Cli.DefaultFileName(),
            InitialDirectory = Directory.Exists(_settings.LastSaveDir)
                ? _settings.LastSaveDir
                : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (dlg.ShowDialog() == DialogResult.OK)
        {
            try
            {
                File.WriteAllBytes(dlg.FileName, png);
                _settings.LastSaveDir = Path.GetDirectoryName(dlg.FileName) ?? "";
                _settings.Save();
                Log.Info($"saved via dialog: {dlg.FileName} ({w}x{h})");
                Balloon("图片已保存", Path.GetFileName(dlg.FileName), ToolTipIcon.Info);
            }
            catch (Exception ex)
            {
                Balloon("保存失败", ex.Message, ToolTipIcon.Error);
            }
        }
    }

    public void Balloon(string title, string text, ToolTipIcon icon = ToolTipIcon.Info)
    {
        try { _tray.ShowBalloonTip(4000, title, text, icon); }
        catch { }
    }

    private void ExitApplication()
    {
        try
        {
            if (_fgTimer != null) { _fgTimer.Stop(); _fgTimer.Dispose(); }
            if (_fgHook != IntPtr.Zero) { Native.UnhookWinEvent(_fgHook); _fgHook = IntPtr.Zero; }
            Native.UnregisterHotKey(_listener.Handle, HotkeyId);
            _listener.Dispose();
            _tray.Visible = false;
            _tray.Dispose();
            _menu.Dispose();
            _icon.Dispose();
        }
        catch { }
        Log.Info("托盘程序退出");
        ExitThread();
    }
}
