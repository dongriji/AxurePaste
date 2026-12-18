using System.Windows.Forms;

namespace AxurePaste;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string mode = args.Length > 0 ? (args[0] ?? "").Trim().ToLowerInvariant() : "";

        switch (mode)
        {
            case "--save-image":
                Application.EnableVisualStyles();
                return Cli.SaveImageTo(args.Length > 1 ? args[1] : "");

            case "--save-dialog":
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                return Cli.SaveDialog();

            case "--convert-now":
                Application.EnableVisualStyles();
                return Cli.ConvertNowCli();
        }

        // 默认为托盘常驻模式
        using var mutex = new Mutex(true, "Local\\AxurePaste.SingleInstance", out bool createdNew);
        if (!createdNew) return 0; // 已有实例在运行

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        string exePath = Application.ExecutablePath;
        Application.Run(new TrayApp(exePath));
        GC.KeepAlive(mutex);
        return 0;
    }
}
