using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace AxurePaste;

internal enum ConvertResult
{
    /// <summary>剪贴板里不是 Axure 内容（或已是普通内容），未做任何修改。</summary>
    NotAxure,
    /// <summary>剪贴板已经是本工具转换后的内容。</summary>
    AlreadyImage,
    /// <summary>转换成功：剪贴板已重写为「图片 + 文件列表 (+ 可选 Axure 私有格式)」。</summary>
    Converted,
    /// <summary>识别到 Axure 内容但转换失败，剪贴板保持原样。</summary>
    Failed,
}

internal sealed class ConvertInfo
{
    public int Width;
    public int Height;
    public int PngBytes;
    public int DibBytes;
    public int PreservedFormats;
    public string DropFilePath;
    public bool VariantFull;
    public string Error;
}

/// <summary>一次转换的完整快照，可在「完整版(full)」与「轻量版(lite)」两种剪贴板形态之间切换。</summary>
internal sealed class ConvertedSnapshot
{
    /// <summary>两种形态共有的格式：PNG / CF_DIB / CF_DIBV5 / CF_HDROP / DropEffect / CIDA / 无害的 Axure 格式。</summary>
    public List<ClipboardItem> Common = new();

    /// <summary>只有 Axure 在前台时才写回：AxureClipboardDocument* 与 Axure 的 Ole Private Data。
    /// 实测这两个格式会让 Windows 资源管理器把自带「粘贴」置灰。</summary>
    public List<ClipboardItem> AxureOnly = new();

    public int Width, Height, PngBytes, DibBytes;
    public string DropFilePath;
}

/// <summary>
/// 核心转换器。把 Axure 写入剪贴板的「位图 + 含占位符的 HTML + 私有格式」重写为：
///   PNG + CF_DIB + CF_DIBV5 + CF_HDROP + Shell IDList Array(CIDA) + Preferred DropEffect
///   + AxureMastersTransferred / Csv / System.Drawing.Bitmap（无害）
///   [+ AxureClipboardDocument* / Ole Private Data —— 仅在 Axure 为前台窗口时加回]
/// 并去掉 HTML 占位符。
/// </summary>
internal static class AxureConverter
{
    public const string MarkerFormatName = "AxurePasteImageClipboard";
    public const string PlaceholderText = "AXURE-RP-DATA-PRESENTED";
    private const string MarkerFull = "full";
    private const string MarkerLite = "lite";

    // ---- 格式分类 ----
    // 会让资源管理器「粘贴」变灰的两个私有格式（1.0.3 对照实验结论），只在 Axure 前台时写回
    private static bool IsAxureOnlyFormat(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (name.StartsWith("AxureClipboardDocument", StringComparison.OrdinalIgnoreCase)) return true;
        return string.Equals(name, "Ole Private Data", StringComparison.OrdinalIgnoreCase);
    }

    // 无害、两种形态都保留的格式
    private static bool IsCommonPreservedFormat(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        switch (name)
        {
            case "AxureMastersTransferred":
            case "Csv":
            case "System.Drawing.Bitmap":
            case "Axure.Platform.AxBitmap":
                return true;
        }
        return false;
    }

    /// <summary>当前前台窗口是否属于 Axure 进程。</summary>
    public static bool IsAxureForeground()
    {
        try
        {
            IntPtr h = Native.GetForegroundWindow();
            if (h == IntPtr.Zero) return false;
            Native.GetWindowThreadProcessId(h, out uint pid);
            if (pid == 0) return false;
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName.IndexOf("Axure", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>兼容旧调用：转换并直接写入当前应写的形态（供命令行使用）。</summary>
    public static ConvertResult TryConvert(out ConvertInfo info, bool includeFileDrop = true)
    {
        var r = TryConvert(out info, includeFileDrop, axureCompat: true, out _);
        return r;
    }

    /// <summary>
    /// 识别并转换剪贴板里的 Axure 内容。成功时返回快照，并按当前前台窗口写入 full / lite 形态。
    /// </summary>
    public static ConvertResult TryConvert(out ConvertInfo info, bool includeFileDrop, bool axureCompat, out ConvertedSnapshot snapshot)
    {
        info = new ConvertInfo();
        snapshot = null;
        if (!ClipboardIo.TryOpen())
        {
            info.Error = "剪贴板正被其他程序占用，无法打开";
            return ConvertResult.Failed;
        }
        try
        {
            var formats = ClipboardIo.EnumFormats();
            bool hasMarker = false;
            bool hasAxureDoc = false;
            bool hasPlaceholderHtml = false;
            uint htmlFormat = 0;
            uint pngFormat = 0;

            foreach (uint f in formats)
            {
                string n = Native.GetFormatName(f);
                if (n == null) continue;
                if (string.Equals(n, MarkerFormatName, StringComparison.OrdinalIgnoreCase)) hasMarker = true;
                else if (string.Equals(n, "HTML Format", StringComparison.OrdinalIgnoreCase)) htmlFormat = f;
                else if (string.Equals(n, "PNG", StringComparison.OrdinalIgnoreCase)) pngFormat = f;
                if (n.StartsWith("AxureClipboardDocument", StringComparison.OrdinalIgnoreCase)) hasAxureDoc = true;
            }

            if (hasMarker) return ConvertResult.AlreadyImage; // 已是本工具产物，避免循环

            if (htmlFormat != 0)
            {
                byte[] html = ClipboardIo.GetData(htmlFormat);
                if (html != null && HtmlContains(html, PlaceholderText)) hasPlaceholderHtml = true;
            }

            if (!hasAxureDoc && !hasPlaceholderHtml) return ConvertResult.NotAxure;

            // 读取位图（Axure 可能异步渲染，做几次短重试）
            byte[] dib = null, dib5 = null;
            for (int attempt = 0; attempt < 25; attempt++)
            {
                dib ??= ClipboardIo.GetData(Native.CF_DIB);
                dib5 ??= ClipboardIo.GetData(Native.CF_DIBV5);
                if (dib != null || dib5 != null) break;
                Thread.Sleep(60);
            }
            if (dib == null && dib5 == null)
            {
                info.Error = "剪贴板中没有找到 Axure 渲染的位图（CF_DIB / CF_DIBV5）";
                return ConvertResult.Failed;
            }

            byte[] sourceDib = dib ?? dib5;
            byte[] png = DibCodec.DibToPng(sourceDib, out int w, out int h, out string codecErr);
            if (png == null)
            {
                info.Error = codecErr ?? "位图转 PNG 失败";
                return ConvertResult.Failed;
            }

            var snap = new ConvertedSnapshot
            {
                Width = w,
                Height = h,
                PngBytes = png.Length,
                DibBytes = sourceDib.Length,
            };

            // 快照 Axure 私有格式，按「仅 Axure 前台才写」与「始终保留」分类
            int preserved = 0;
            foreach (uint f in formats)
            {
                string n = Native.GetFormatName(f);
                bool axureOnly = IsAxureOnlyFormat(n);
                bool common = IsCommonPreservedFormat(n);
                if (!axureOnly && !common) continue;
                byte[] data = ClipboardIo.GetData(f);
                if (data == null || data.Length == 0) continue;
                var item = new ClipboardItem { Format = f, Name = n, Data = data };
                if (axureOnly) snap.AxureOnly.Add(item); else snap.Common.Add(item);
                preserved++;
            }

            // 图片格式：注册 "PNG" 给 Chromium 系应用（钉钉 / 飞书 / Electron / WebView2）
            if (pngFormat == 0) pngFormat = Native.RegisterClipboardFormatW("PNG");

            // 临时 PNG 文件 + Shell 文件复制格式：让资源管理器自带「粘贴 / Ctrl+V」可用
            if (includeFileDrop) try
            {
                string clipDir = Path.Combine(Settings.DataDir, "clipboard");
                Directory.CreateDirectory(clipDir);
                string stem = "Axure原型_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string dropPath = Path.Combine(clipDir, stem + ".png");
                for (int i = 2; File.Exists(dropPath); i++)
                    dropPath = Path.Combine(clipDir, stem + "_" + i + ".png");
                File.WriteAllBytes(dropPath, png);
                snap.DropFilePath = dropPath;
                CleanupOldDropFiles(clipDir, dropPath);
            }
            catch (Exception ex)
            {
                Log.Warn("写入临时 PNG 文件失败，资源管理器自带粘贴将不可用: " + ex.Message);
                snap.DropFilePath = null;
            }

            if (snap.DropFilePath != null)
            {
                uint cidaFormat = Native.RegisterClipboardFormatW("Shell IDList Array");
                uint effectFormat = Native.RegisterClipboardFormatW("Preferred DropEffect");
                byte[] cida = BuildShellIdList(snap.DropFilePath, out string cidaErr);
                if (cida == null) Log.Warn("构造 Shell IDList Array 失败（资源管理器粘贴可能仍为灰色）: " + cidaErr);

                snap.Common.Add(new ClipboardItem { Format = Native.CF_HDROP, Name = "CF_HDROP", Data = BuildDropFiles(snap.DropFilePath) });
                snap.Common.Add(new ClipboardItem { Format = effectFormat, Name = "Preferred DropEffect", Data = new byte[] { 5, 0, 0, 0 } });
                if (cida != null)
                    snap.Common.Add(new ClipboardItem { Format = cidaFormat, Name = "Shell IDList Array", Data = cida });
            }
            snap.Common.Add(new ClipboardItem { Format = Native.CF_DIB, Name = "CF_DIB", Data = sourceDib });
            if (dib != null && dib5 != null)
                snap.Common.Add(new ClipboardItem { Format = Native.CF_DIBV5, Name = "CF_DIBV5", Data = dib5 });
            snap.Common.Add(new ClipboardItem { Format = pngFormat, Name = "PNG", Data = png });

            bool full = axureCompat && IsAxureForeground();
            if (!WriteSnapshotInner(snap, full, out string werr))
            {
                info.Error = werr;
                return ConvertResult.Failed;
            }

            snapshot = snap;
            info.Width = w; info.Height = h; info.PngBytes = png.Length; info.DibBytes = sourceDib.Length;
            info.PreservedFormats = preserved;
            info.DropFilePath = snap.DropFilePath;
            info.VariantFull = full;
            return ConvertResult.Converted;
        }
        catch (Exception ex)
        {
            info.Error = ex.Message;
            return ConvertResult.Failed;
        }
        finally
        {
            ClipboardIo.Close();
        }
    }

    /// <summary>
    /// 前台窗口变化后切换剪贴板形态：full = 加回 Axure 私有格式（Axure 内 Ctrl+V 可用）；
    /// lite = 去掉会让资源管理器置灰的两个格式（Explorer 自带粘贴可用）。
    /// 只有剪贴板仍是本工具写入的内容（带标记）时才重写。
    /// </summary>
    public static bool RewriteVariant(ConvertedSnapshot snap, bool full, out string error)
    {
        error = null;
        if (snap == null) { error = "无快照"; return false; }
        if (!ClipboardIo.TryOpen())
        {
            error = "剪贴板被占用";
            return false;
        }
        try
        {
            if (!HasOurMarker()) { error = "剪贴板已不是本工具写入的内容"; return false; }
            return WriteSnapshotInner(snap, full, out error);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            ClipboardIo.Close();
        }
    }

    /// <summary>需已打开剪贴板。</summary>
    private static bool HasOurMarker()
    {
        foreach (uint f in ClipboardIo.EnumFormats())
        {
            string n = Native.GetFormatName(f);
            if (n != null && string.Equals(n, MarkerFormatName, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>需已打开剪贴板。写入后剪贴板仍处于打开状态，由调用方关闭。</summary>
    private static bool WriteSnapshotInner(ConvertedSnapshot snap, bool full, out string error)
    {
        uint markerFormat = Native.RegisterClipboardFormatW(MarkerFormatName);
        var items = new List<ClipboardItem>(snap.Common.Count + snap.AxureOnly.Count + 1);
        if (full) items.AddRange(snap.AxureOnly);
        items.AddRange(snap.Common);
        items.Add(new ClipboardItem
        {
            Format = markerFormat,
            Name = MarkerFormatName,
            Data = Encoding.ASCII.GetBytes(full ? MarkerFull : MarkerLite),
        });
        return ClipboardIo.ReplaceAll(items, out error);
    }

    private static bool HtmlContains(byte[] html, string needle)
    {
        try
        {
            string s = Encoding.UTF8.GetString(html);
            if (s.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            s = Encoding.Default.GetString(html);
            return s.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }
        catch { return false; }
    }

    /// <summary>
    /// 构造 "Shell IDList Array"（CFSTR_SHELLIDLIST / CIDA）：
    ///   DWORD cidl; DWORD aoffset[cidl+1]; PIDL parent; PIDL item[0..cidl-1];
    /// </summary>
    private static byte[] BuildShellIdList(string fullPath, out string error)
    {
        error = null;
        IntPtr full = Native.ILCreateFromPathW(fullPath);
        if (full == IntPtr.Zero)
        {
            error = "ILCreateFromPath 失败: " + fullPath;
            return null;
        }
        try
        {
            IntPtr childPtr = Native.ILFindLastID(full);
            long parentRawLen = childPtr.ToInt64() - full.ToInt64();
            uint childSize = Native.ILGetSize(childPtr);
            if (childSize < 2)
            {
                error = "ILGetSize(child) 异常: " + childSize;
                return null;
            }

            // 父目录 PIDL = 绝对 PIDL 去掉最后一个 ITEMID 后的前缀 + 2 字节 0 终止符
            byte[] parentBytes = new byte[parentRawLen + 2];
            if (parentRawLen > 0) Marshal.Copy(full, parentBytes, 0, (int)parentRawLen);

            byte[] childBytes = new byte[childSize];
            Marshal.Copy(childPtr, childBytes, 0, (int)childSize);

            int header = 4 + 4 * 2;              // cidl + aoffset[0..1]，共 12 字节
            int parentOffset = header;
            int childOffset = header + parentBytes.Length;
            byte[] cida = new byte[childOffset + childBytes.Length];

            Buffer.BlockCopy(BitConverter.GetBytes((uint)1), 0, cida, 0, 4);                  // cidl = 1
            Buffer.BlockCopy(BitConverter.GetBytes((uint)parentOffset), 0, cida, 4, 4);       // aoffset[0]
            Buffer.BlockCopy(BitConverter.GetBytes((uint)childOffset), 0, cida, 8, 4);        // aoffset[1]
            Buffer.BlockCopy(parentBytes, 0, cida, parentOffset, parentBytes.Length);
            Buffer.BlockCopy(childBytes, 0, cida, childOffset, childBytes.Length);
            return cida;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
        finally
        {
            Native.ILFree(full);
        }
    }

    /// <summary>构造 CF_HDROP 数据：DROPFILES 头(20 字节) + UTF-16LE 路径 + 双 '\0'。</summary>
    private static byte[] BuildDropFiles(string fullPath)
    {
        byte[] path = Encoding.Unicode.GetBytes(fullPath);
        using var ms = new MemoryStream(20 + path.Length + 4);
        using var bw = new BinaryWriter(ms);
        bw.Write((uint)20); // pFiles：DROPFILES 结构大小
        bw.Write(0);        // pt.x
        bw.Write(0);        // pt.y
        bw.Write(0);        // fNC
        bw.Write(1);        // fWide = TRUE
        bw.Write(path);
        bw.Write((ushort)0); // 路径结尾 '\0'
        bw.Write((ushort)0); // 列表结尾额外 '\0'
        bw.Flush();
        return ms.ToArray();
    }

    /// <summary>清理过期的临时 PNG（保留当前文件与最近 24 小时内的）。</summary>
    private static void CleanupOldDropFiles(string dir, string keepPath)
    {
        try
        {
            var cutoff = DateTime.Now.AddHours(-24);
            foreach (var f in Directory.GetFiles(dir, "Axure原型_*.png"))
            {
                if (string.Equals(f, keepPath, StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    if (File.GetLastWriteTime(f) < cutoff) File.Delete(f);
                }
                catch { }
            }
        }
        catch { }
    }
}
