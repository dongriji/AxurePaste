using Microsoft.Win32;

namespace AxurePaste;

/// <summary>资源管理器右键菜单（HKCU，无需管理员）与开机自启动（HKCU Run）。</summary>
internal static class ShellIntegration
{
    private const string VerbKey = "AxurePasteImage";
    private const string AutoStartName = "AxurePaste";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private static readonly string[] VerbPaths =
    {
        @"Software\Classes\Directory\Background\shell\" + VerbKey, // 文件夹空白处
        @"Software\Classes\DesktopBackground\shell\" + VerbKey,     // 桌面空白处
        @"Software\Classes\Directory\shell\" + VerbKey,             // 右键某个文件夹
    };

    public static bool IsContextMenuRegistered()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(VerbPaths[0]);
            return k != null;
        }
        catch { return false; }
    }

    public static bool RegisterContextMenu(string exePath, out string error)
    {
        error = null;
        try
        {
            for (int i = 0; i < VerbPaths.Length; i++)
            {
                string target = i == 2 ? "%1" : "%V";
                using var key = Registry.CurrentUser.CreateSubKey(VerbPaths[i]);
                if (key == null) { error = "无法写入注册表: " + VerbPaths[i]; return false; }
                key.SetValue("", "粘贴 Axure 图片到此处");
                key.SetValue("MUIVerb", "粘贴 Axure 图片到此处");
                key.SetValue("Icon", "\"" + exePath + "\",0");
                using var cmd = key.CreateSubKey("command");
                cmd.SetValue("", "\"" + exePath + "\" --save-image \"" + target + "\"");
            }
            Log.Info("注册资源管理器右键菜单成功");
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            Log.Error("注册右键菜单失败: " + ex.Message);
            return false;
        }
    }

    public static void UnregisterContextMenu()
    {
        foreach (var p in VerbPaths)
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(p, false); }
            catch (Exception ex) { Log.Warn("移除右键菜单失败: " + ex.Message); }
        }
        Log.Info("已移除资源管理器右键菜单");
    }

    public static bool IsAutoStartEnabled()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k != null && k.GetValue(AutoStartName) != null;
        }
        catch { return false; }
    }

    public static void SetAutoStart(bool enable, string exePath)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (k == null) return;
            if (enable) k.SetValue(AutoStartName, "\"" + exePath + "\" --tray");
            else k.DeleteValue(AutoStartName, false);
            Log.Info("开机自启动 -> " + enable);
        }
        catch (Exception ex)
        {
            Log.Warn("设置开机自启动失败: " + ex.Message);
        }
    }
}
