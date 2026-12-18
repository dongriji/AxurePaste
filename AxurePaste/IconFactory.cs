using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace AxurePaste;

/// <summary>运行时图标：优先使用内嵌的 app.ico（由用户提供的「蓝色渐变 RP 图片导出图标」生成）；失败时回退为代码绘制的图标。</summary>
internal static class IconFactory
{
    /// <summary>最近一次创建图标的来源：embedded = 内嵌 app.ico；drawn = 代码绘制回退。</summary>
    public static string LastSource = "none";

    public static Icon CreateAppIcon(int size = 32)
    {
        try
        {
            using var s = typeof(IconFactory).Assembly.GetManifestResourceStream("app.ico");
            if (s != null)
            {
                // 复制到独立 MemoryStream（不释放：Icon 可能延迟读取流）
                var ms = new MemoryStream();
                s.CopyTo(ms);
                ms.Position = 0;
                var ic = new Icon(ms, size, size);
                LastSource = "embedded";
                return ic;
            }
        }
        catch { /* 回退到绘制图标 */ }
        LastSource = "drawn";
        return CreateDrawnIcon(size);
    }

    private static Icon CreateDrawnIcon(int size)
    {
        using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);

            float r = size * 0.24f;
            using var path = RoundedRect(new RectangleF(0.5f, 0.5f, size - 1f, size - 1f), r);
            using var brush = new LinearGradientBrush(
                new PointF(0, 0), new PointF(size, size),
                Color.FromArgb(255, 37, 99, 235), Color.FromArgb(255, 124, 58, 237));
            g.FillPath(brush, path);

            // 白色字母 A
            using var font = new Font("Segoe UI", size * 0.56f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            // 微调垂直居中
            var rect = new RectangleF(0, size * 0.02f, size, size);
            g.DrawString("A", font, Brushes.White, rect, sf);

            // 右下角小图片徽标（白色小方块 + 山形）
            float bs = size * 0.30f;
            var badge = new RectangleF(size - bs - size * 0.06f, size - bs - size * 0.06f, bs, bs);
            using var badgeBrush = new SolidBrush(Color.FromArgb(240, 255, 255, 255));
            using var bp = RoundedRect(badge, bs * 0.28f);
            g.FillPath(badgeBrush, bp);
            using var hill = new SolidBrush(Color.FromArgb(255, 79, 70, 229));
            var pts = new[]
            {
                new PointF(badge.Left + bs * 0.12f, badge.Bottom - bs * 0.18f),
                new PointF(badge.Left + bs * 0.42f, badge.Top + bs * 0.38f),
                new PointF(badge.Left + bs * 0.62f, badge.Bottom - bs * 0.38f),
                new PointF(badge.Left + bs * 0.74f, badge.Top + bs * 0.50f),
                new PointF(badge.Right - bs * 0.10f, badge.Bottom - bs * 0.18f),
            };
            g.FillPolygon(hill, pts);
        }
        IntPtr h = bmp.GetHicon();
        try
        {
            // 克隆一个由 GDI+ 托管的 Icon，然后销毁原始句柄，避免句柄泄漏
            using var tmp = Icon.FromHandle(h);
            return (Icon)tmp.Clone();
        }
        finally
        {
            Native.DestroyIcon(h);
        }
    }

    private static GraphicsPath RoundedRect(RectangleF rc, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2f;
        path.AddArc(rc.X, rc.Y, d, d, 180, 90);
        path.AddArc(rc.Right - d, rc.Y, d, d, 270, 90);
        path.AddArc(rc.Right - d, rc.Bottom - d, d, d, 0, 90);
        path.AddArc(rc.X, rc.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
