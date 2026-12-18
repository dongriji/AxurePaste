using System.Runtime.InteropServices;

namespace AxurePaste;

/// <summary>剪贴板中的一项格式数据（纯字节副本）。</summary>
internal sealed class ClipboardItem
{
    public uint Format;
    public string Name;
    public byte[] Data;
}

/// <summary>剪贴板底层读写：打开重试、枚举、读取字节、整批写入。</summary>
internal static class ClipboardIo
{
    public static bool TryOpen(int retries = 30, int delayMs = 15)
    {
        for (int i = 0; i < retries; i++)
        {
            if (Native.OpenClipboard(IntPtr.Zero)) return true;
            Thread.Sleep(delayMs);
        }
        return false;
    }

    public static void Close()
    {
        Native.CloseClipboard();
    }

    /// <summary>枚举当前剪贴板格式（需已打开剪贴板）。</summary>
    public static List<uint> EnumFormats()
    {
        var list = new List<uint>();
        uint f = 0;
        while (true)
        {
            f = Native.EnumClipboardFormats(f);
            if (f == 0) break;
            list.Add(f);
            if (list.Count > 200) break;
        }
        return list;
    }

    /// <summary>读取指定格式的完整字节；不可用时返回 null。需已打开剪贴板。</summary>
    public static byte[] GetData(uint format)
    {
        IntPtr h = Native.GetClipboardData(format);
        if (h == IntPtr.Zero) return null;
        ulong size = (ulong)Native.GlobalSize(h);
        if (size == 0 || size > 256UL * 1024 * 1024) return null;
        IntPtr p = Native.GlobalLock(h);
        if (p == IntPtr.Zero) return null;
        try
        {
            var buf = new byte[(int)size];
            Marshal.Copy(p, buf, 0, (int)size);
            return buf;
        }
        finally
        {
            Native.GlobalUnlock(h);
        }
    }

    /// <summary>清空剪贴板并写入一批格式。会关闭当前打开状态。</summary>
    public static bool ReplaceAll(List<ClipboardItem> items, out string error)
    {
        error = null;
        if (!Native.EmptyClipboard()) { error = "EmptyClipboard 失败"; return false; }
        foreach (var it in items)
        {
            if (it.Data == null || it.Data.Length == 0) continue;
            IntPtr h = Native.GlobalAlloc(Native.GMEM_MOVEABLE, (UIntPtr)it.Data.Length);
            if (h == IntPtr.Zero) { error = $"GlobalAlloc 失败 ({it.Name})"; continue; }
            IntPtr p = Native.GlobalLock(h);
            if (p == IntPtr.Zero) { Native.GlobalFree(h); error = $"GlobalLock 失败 ({it.Name})"; continue; }
            Marshal.Copy(it.Data, 0, p, it.Data.Length);
            Native.GlobalUnlock(h);
            if (Native.SetClipboardData(it.Format, h) == IntPtr.Zero)
            {
                error = $"SetClipboardData 失败 ({it.Name}, err={Marshal.GetLastWin32Error()})";
                Native.GlobalFree(h);
            }
        }
        return error == null;
    }
}
