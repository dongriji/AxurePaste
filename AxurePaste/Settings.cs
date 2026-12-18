using System.Text;

namespace AxurePaste;

/// <summary>设置（%APPDATA%\AxurePaste\settings.json）。手写极简 JSON 读写，兼容 .NET Framework 4.8。</summary>
internal sealed class Settings
{
    public bool AutoConvert { get; set; } = true;
    public bool HotkeyEnabled { get; set; } = true;
    public bool NativeExplorerPaste { get; set; } = true;
    public bool AxureCompat { get; set; } = true;
    public bool ContextMenu { get; set; } = true;
    public bool AutoStart { get; set; } = true;
    public bool HintShown { get; set; } = false;
    public string LastSaveDir { get; set; } = "";

    public static string DataDir
    {
        get
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AxurePaste");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private static string FilePath => Path.Combine(DataDir, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = new Settings();
                foreach (var raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string line = raw.Trim().TrimEnd(',');
                    if (line.Length == 0 || line[0] != '"') continue;
                    int k = line.IndexOf('"', 1);
                    if (k < 0) continue;
                    int colon = line.IndexOf(':', k + 1);
                    if (colon < 0) continue;
                    string key = line.Substring(1, k - 1);
                    string val = line.Substring(colon + 1).Trim();
                    bool bv = string.Equals(val, "true", StringComparison.OrdinalIgnoreCase);
                    string sv = null;
                    if (val.StartsWith("\""))
                    {
                        int e = val.LastIndexOf('"');
                        if (e > 0) sv = Unescape(val.Substring(1, e - 1));
                    }
                    switch (key)
                    {
                        case "AutoConvert": s.AutoConvert = bv; break;
                        case "HotkeyEnabled": s.HotkeyEnabled = bv; break;
                        case "NativeExplorerPaste": s.NativeExplorerPaste = bv; break;
                        case "AxureCompat": s.AxureCompat = bv; break;
                        case "ContextMenu": s.ContextMenu = bv; break;
                        case "AutoStart": s.AutoStart = bv; break;
                        case "HintShown": s.HintShown = bv; break;
                        case "LastSaveDir": if (sv != null) s.LastSaveDir = sv; break;
                    }
                }
                return s;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("读取设置失败，使用默认值: " + ex.Message);
        }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"AutoConvert\": " + (AutoConvert ? "true" : "false") + ",");
            sb.AppendLine("  \"HotkeyEnabled\": " + (HotkeyEnabled ? "true" : "false") + ",");
            sb.AppendLine("  \"NativeExplorerPaste\": " + (NativeExplorerPaste ? "true" : "false") + ",");
            sb.AppendLine("  \"AxureCompat\": " + (AxureCompat ? "true" : "false") + ",");
            sb.AppendLine("  \"ContextMenu\": " + (ContextMenu ? "true" : "false") + ",");
            sb.AppendLine("  \"AutoStart\": " + (AutoStart ? "true" : "false") + ",");
            sb.AppendLine("  \"HintShown\": " + (HintShown ? "true" : "false") + ",");
            sb.AppendLine("  \"LastSaveDir\": \"" + Escape(LastSaveDir ?? "") + "\"");
            sb.AppendLine("}");
            File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            Log.Warn("保存设置失败: " + ex.Message);
        }
    }

    private static string Escape(string s)
    {
        return (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
    }

    private static string Unescape(string s)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\\' && i + 1 < s.Length)
            {
                char n = s[++i];
                sb.Append(n == 'n' ? '\n' : (n == 't' ? '\t' : n));
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }
}

/// <summary>简单文件日志（%APPDATA%\AxurePaste\axurepaste.log），超过 512KB 自动轮转。</summary>
internal static class Log
{
    private static readonly object Gate = new object();
    private static string LogPath => Path.Combine(Settings.DataDir, "axurepaste.log");

    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);
    public static void Error(string msg) => Write("ERROR", msg);

    private static void Write(string level, string msg)
    {
        try
        {
            lock (Gate)
            {
                string p = LogPath;
                if (File.Exists(p) && new FileInfo(p).Length > 512 * 1024)
                {
                    string old = p + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(p, old);
                }
                File.AppendAllText(p, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + level + "] " + msg + Environment.NewLine);
            }
        }
        catch { /* 日志失败不影响主流程 */ }
    }
}
