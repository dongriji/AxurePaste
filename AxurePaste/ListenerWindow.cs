namespace AxurePaste;

/// <summary>隐藏的顶层窗口：接收 WM_CLIPBOARDUPDATE 与 WM_HOTKEY。</summary>
internal sealed class ListenerWindow : NativeWindow, IDisposable
{
    public event Action ClipboardUpdated;
    public event Action HotkeyPressed;

    public ListenerWindow()
    {
        var cp = new CreateParams
        {
            Caption = "AxurePasteListener",
            X = 0, Y = 0, Width = 0, Height = 0,
            Style = 0,
            ExStyle = 0x00000080, // WS_EX_TOOLWINDOW
            Parent = IntPtr.Zero,
        };
        CreateHandle(cp);
        Native.AddClipboardFormatListener(Handle);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_CLIPBOARDUPDATE)
        {
            try { ClipboardUpdated?.Invoke(); } catch (Exception ex) { Log.Error("ClipboardUpdated: " + ex); }
            return;
        }
        if (m.Msg == Native.WM_HOTKEY)
        {
            try { HotkeyPressed?.Invoke(); } catch (Exception ex) { Log.Error("HotkeyPressed: " + ex); }
            return;
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (Handle != IntPtr.Zero)
        {
            Native.RemoveClipboardFormatListener(Handle);
            DestroyHandle();
        }
    }
}
