using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace AxurePaste;

/// <summary>解析后的 DIB 位图（BGRA 排列、自上而下）。</summary>
internal sealed class DibImage
{
    public int Width;
    public int Height;
    public byte[] Bgra;
}

/// <summary>把 Windows DIB / DIBV5 字节流解析为像素并编码为 PNG。</summary>
internal static class DibCodec
{
    private const int BI_RGB = 0;
    private const int BI_BITFIELDS = 3;
    private const int BI_ALPHABITFIELDS = 6;

    public static bool TryParse(byte[] dib, out DibImage img, out string error)
    {
        img = null;
        error = null;
        if (dib == null || dib.Length < 40) { error = "DIB 数据为空"; return false; }

        int headerSize = BitConverter.ToInt32(dib, 0);
        int width = BitConverter.ToInt32(dib, 4);
        int height = BitConverter.ToInt32(dib, 8);
        int bitCount = BitConverter.ToInt16(dib, 14);
        int compression = BitConverter.ToInt32(dib, 16);
        int clrUsed = BitConverter.ToInt32(dib, 32);

        if (headerSize < 40 || width <= 0 || height == 0) { error = $"DIB 头异常 (hdr={headerSize}, w={width}, h={height})"; return false; }
        if (bitCount != 32 && bitCount != 24) { error = $"不支持的位深 {bitCount}bpp"; return false; }

        // 颜色掩码位置：BI_BITFIELDS 时，无论 BITMAPINFOHEADER(40) 还是 V4/V5 头，
        // 掩码都从偏移 40 开始读；仅当是 40 字节头时，掩码位于头之后，像素数据从 52 开始。
        int masksOffset = -1;
        if (compression == BI_BITFIELDS || compression == BI_ALPHABITFIELDS)
        {
            masksOffset = 40;
        }
        else if (compression != BI_RGB)
        {
            error = $"不支持的压缩方式 {compression}";
            return false;
        }

        int offset = headerSize;
        if (compression == BI_BITFIELDS || compression == BI_ALPHABITFIELDS)
        {
            if (headerSize <= 52) offset = 40 + 12;
        }
        if (bitCount <= 8)
        {
            int entries = clrUsed > 0 ? clrUsed : (1 << bitCount);
            offset += entries * 4;
        }
        if (masksOffset >= 0)
        {
            if (dib.Length < masksOffset + 12) { error = "DIB 掩码缺失"; return false; }
            uint rm = BitConverter.ToUInt32(dib, masksOffset);
            uint gm = BitConverter.ToUInt32(dib, masksOffset + 4);
            uint bm = BitConverter.ToUInt32(dib, masksOffset + 8);
            if (rm != 0x00FF0000 || gm != 0x0000FF00 || bm != 0x000000FF)
            {
                error = $"非标准颜色掩码 R={rm:X8} G={gm:X8} B={bm:X8}";
                return false;
            }
        }

        bool topDown = height < 0;
        int h = Math.Abs(height);
        int stride = ((width * bitCount + 31) / 32) * 4;
        long need = (long)offset + (long)stride * h;
        if (need > dib.Length) { error = $"DIB 像素数据不完整 (需要 {need}，实际 {dib.Length})"; return false; }

        var px = new byte[width * h * 4];
        bool anyAlpha = false, allAlpha255 = true;
        for (int y = 0; y < h; y++)
        {
            int srcRow = offset + (topDown ? y : h - 1 - y) * stride;
            int dst = y * width * 4;
            if (bitCount == 32)
            {
                Buffer.BlockCopy(dib, srcRow, px, dst, width * 4);
                for (int x = 0; x < width; x++)
                {
                    byte a = px[dst + x * 4 + 3];
                    if (a != 0) anyAlpha = true;
                    if (a != 255) allAlpha255 = false;
                }
            }
            else // 24bpp
            {
                for (int x = 0; x < width; x++)
                {
                    px[dst + x * 4 + 0] = dib[srcRow + x * 3 + 0];
                    px[dst + x * 4 + 1] = dib[srcRow + x * 3 + 1];
                    px[dst + x * 4 + 2] = dib[srcRow + x * 3 + 2];
                    px[dst + x * 4 + 3] = 255;
                }
            }
        }

        // 32bpp 但 alpha 通道全 0：视为不透明（很多程序写 DIB 时第 4 字节为 0）
        if (bitCount == 32 && !anyAlpha)
        {
            for (int i = 3; i < px.Length; i += 4) px[i] = 255;
        }
        else if (bitCount == 32 && anyAlpha && !allAlpha255)
        {
            // 有意保留 alpha（Axure 选区内可能有半透明）
        }

        img = new DibImage { Width = width, Height = h, Bgra = px };
        return true;
    }

    /// <summary>把 DIB 转成 PNG 字节流；失败返回 null。</summary>
    public static byte[] DibToPng(byte[] dib, out int width, out int height, out string error)
    {
        width = 0; height = 0;
        if (!TryParse(dib, out var img, out error)) return null;
        width = img.Width; height = img.Height;
        try
        {
            using var bmp = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb);
            var rect = new Rectangle(0, 0, img.Width, img.Height);
            var data = bmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                int rowBytes = img.Width * 4;
                for (int y = 0; y < img.Height; y++)
                {
                    Marshal.Copy(img.Bgra, y * rowBytes, IntPtr.Add(data.Scan0, y * data.Stride), rowBytes);
                }
            }
            finally { bmp.UnlockBits(data); }

            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        }
        catch (Exception ex)
        {
            error = "PNG 编码失败: " + ex.Message;
            return null;
        }
    }
}
