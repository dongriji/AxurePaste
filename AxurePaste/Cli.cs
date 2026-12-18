using System.Diagnostics;
using System.Windows.Forms;

namespace AxurePaste;

/// <summary>命令行模式：供资源管理器右键菜单与托盘「另存为」调用。</summary>
internal static class Cli
{
    public static string DefaultFileName()
    {
        return "Axure原型_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png";
    }

    private static string UniquePath(string dir, string fileName)
    {
        string path = Path.Combine(dir, fileName);
        if (!File.Exists(path)) return path;
        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        for (int i = 2; i < 1000; i++)
        {
            path = Path.Combine(dir, $"{stem}_{i}{ext}");
            if (!File.Exists(path)) return path;
        }
        return Path.Combine(dir, $"{stem}_{DateTime.Now:fff}{ext}");
    }

    /// <summary>--save-image &lt;目录&gt;：把剪贴板里的 Axure 原型保存为 PNG 文件到指定目录。</summary>
    public static int SaveImageTo(string dir)
    {
        dir = (dir ?? "").Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(dir))
            dir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (!Directory.Exists(dir))
        {
            MessageBox.Show("目标文件夹不存在：\n" + dir, "Axure 贴图助手", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 2;
        }
        if (!ImageClipboard.TryReadPng(out byte[] png, out int w, out int h, out string err))
        {
            MessageBox.Show(err ?? "剪贴板里没有 Axure 原型或图片。", "Axure 贴图助手", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
        string path = UniquePath(dir, DefaultFileName());
        try
        {
            File.WriteAllBytes(path, png);
        }
        catch (Exception ex)
        {
            Log.Error("保存图片失败: " + ex);
            MessageBox.Show("保存失败：\n" + ex.Message, "Axure 贴图助手", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 3;
        }
        try { Native.SHChangeNotify(Native.SHCNE_CREATE, Native.SHCNF_PATHW | Native.SHCNF_FLUSH, path, null); }
        catch { }
        Log.Info($"saved via explorer verb: {path} ({w}x{h}, {png.Length}B)");
        ShowBalloon("已粘贴 Axure 图片", Path.GetFileName(path), ToolTipIcon.Info);
        return 0;
    }

    /// <summary>--save-dialog：弹「另存为」对话框保存剪贴板图片。</summary>
    public static int SaveDialog()
    {
        if (!ImageClipboard.TryReadPng(out byte[] png, out int w, out int h, out string err))
        {
            MessageBox.Show(err ?? "剪贴板里没有 Axure 原型或图片。", "Axure 贴图助手", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
        string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        using var dlg = new SaveFileDialog
        {
            Title = "保存 Axure 原型图片",
            Filter = "PNG 图片 (*.png)|*.png",
            DefaultExt = "png",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = DefaultFileName(),
            InitialDirectory = Directory.Exists(pictures) ? pictures : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        };
        if (dlg.ShowDialog() != DialogResult.OK) return 0;
        try
        {
            File.WriteAllBytes(dlg.FileName, png);
            string dir = Path.GetDirectoryName(dlg.FileName) ?? "";
            if (dir.Length > 0)
            {
                try { Native.SHChangeNotify(Native.SHCNE_CREATE, Native.SHCNF_PATHW | Native.SHCNF_FLUSH, dlg.FileName, null); } catch { }
            }
            Log.Info($"saved via dialog: {dlg.FileName} ({w}x{h})");
            ShowBalloon("图片已保存", Path.GetFileName(dlg.FileName), ToolTipIcon.Info);
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show("保存失败：\n" + ex.Message, "Axure 贴图助手", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 3;
        }
    }

    /// <summary>--convert-now：立刻把剪贴板里的 Axure 原型转成图片（不依赖托盘常驻）。</summary>
    public static int ConvertNowCli()
    {
        var r = AxureConverter.TryConvert(out var info);
        string msg;
        switch (r)
        {
            case ConvertResult.Converted:
                msg = $"转换成功：{info.Width}×{info.Height} 的图片已写入剪贴板，现在可以到任意输入框 Ctrl+V 粘贴。";
                break;
            case ConvertResult.AlreadyImage:
                msg = "剪贴板已经是图片，直接粘贴即可。";
                break;
            case ConvertResult.NotAxure:
                msg = "剪贴板里没有 Axure 原型。请先在 Axure 中选中内容并 Ctrl+C。";
                break;
            default:
                msg = "转换失败：" + (info.Error ?? "未知错误");
                break;
        }
        if (r == ConvertResult.Converted || r == ConvertResult.AlreadyImage)
            ShowBalloon("Axure 贴图助手", msg, ToolTipIcon.Info);
        else
            MessageBox.Show(msg, "Axure 贴图助手", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return r == ConvertResult.Converted ? 0 : (r == ConvertResult.AlreadyImage ? 0 : 1);
    }

    private static void ShowBalloon(string title, string text, ToolTipIcon icon)
    {
        using var ic = IconFactory.CreateAppIcon();
        using var ni = new NotifyIcon { Icon = ic, Visible = true, Text = "Axure 贴图助手" };
        ni.ShowBalloonTip(3000, title, text, icon);
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 2600)
        {
            Application.DoEvents();
            Thread.Sleep(30);
        }
        ni.Visible = false;
    }
}
