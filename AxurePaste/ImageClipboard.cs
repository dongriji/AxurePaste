namespace AxurePaste;

/// <summary>从剪贴板取出图片（PNG 字节）。兼容本工具转换后的 PNG 格式与原始 Axure CF_DIB。</summary>
internal static class ImageClipboard
{
    public static bool TryReadPng(out byte[] png, out int width, out int height, out string error)
    {
        png = null; width = 0; height = 0; error = null;
        if (!ClipboardIo.TryOpen())
        {
            error = "剪贴板正被其他程序占用，无法读取";
            return false;
        }
        try
        {
            uint pngFmt = Native.RegisterClipboardFormatW("PNG");
            byte[] p = ClipboardIo.GetData(pngFmt);
            if (IsPng(p) && TryReadPngSize(p, out int w, out int h))
            {
                png = p; width = w; height = h;
                return true;
            }

            byte[] dib = ClipboardIo.GetData(Native.CF_DIB);
            byte[] dib5 = null;
            if (dib == null)
            {
                dib5 = ClipboardIo.GetData(Native.CF_DIBV5);
                dib = dib5;
            }
            if (dib != null)
            {
                png = DibCodec.DibToPng(dib, out int w2, out int h2, out string err);
                if (png != null) { width = w2; height = h2; return true; }
                error = err ?? "位图解析失败";
                return false;
            }

            error = "剪贴板里没有 Axure 原型或图片。请先在 Axure 中选中内容并 Ctrl+C。";
            return false;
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

    private static bool IsPng(byte[] b)
    {
        return b != null && b.Length > 24 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47;
    }

    private static bool TryReadPngSize(byte[] b, out int w, out int h)
    {
        w = 0; h = 0;
        try
        {
            w = (b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19];
            h = (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23];
            return w > 0 && h > 0;
        }
        catch { return false; }
    }
}
