using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ClipCompare;

internal static class Native
{
    [DllImport("user32.dll", SetLastError = true)] public static extern bool OpenClipboard(IntPtr h);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] public static extern uint EnumClipboardFormats(uint f);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern int GetClipboardFormatNameW(uint f, [Out] char[] buf, int n);
    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr GetClipboardData(uint f);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr GlobalSize(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool GlobalUnlock(IntPtr h);
}

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "dump";
        if (cmd == "copy" && args.Length > 1)
        {
            string full = Path.GetFullPath(args[1]);
            string dir = Path.GetDirectoryName(full);
            string name = Path.GetFileName(full);
            Type t = Type.GetTypeFromProgID("Shell.Application");
            dynamic sh = Activator.CreateInstance(t);
            dynamic ns = sh.NameSpace(dir);
            dynamic item = ns.ParseName(name);
            if (item == null) { Console.WriteLine("item not found: " + full); return 2; }
            item.InvokeVerb("copy");
            Thread.Sleep(1200);
            Console.WriteLine("shell copy invoked: " + full);
        }
        Dump();
        return 0;
    }

    private static void Dump()
    {
        if (!Native.OpenClipboard(IntPtr.Zero)) { Console.WriteLine("OpenClipboard failed"); return; }
        try
        {
            uint f = 0;
            while (true)
            {
                f = Native.EnumClipboardFormats(f);
                if (f == 0) break;
                var buf = new char[256];
                int n = Native.GetClipboardFormatNameW(f, buf, buf.Length);
                string name = n > 0 ? new string(buf, 0, n) : "std" + f;
                IntPtr h = Native.GetClipboardData(f);
                long size = h != IntPtr.Zero ? (long)Native.GlobalSize(h) : -1;
                string extra = "";
                bool isGdi = f == 2 || f == 3 || f == 9 || f == 14;
                if (h != IntPtr.Zero && !isGdi && size > 0 && size <= 64)
                {
                    IntPtr p = Native.GlobalLock(h);
                    if (p != IntPtr.Zero)
                    {
                        var b = new byte[size];
                        Marshal.Copy(p, b, 0, (int)size);
                        Native.GlobalUnlock(h);
                        extra = "  hex=" + BitConverter.ToString(b).Replace("-", "");
                    }
                }
                Console.WriteLine($"{f,6}  {size,10}  {name}{extra}");
            }
        }
        finally { Native.CloseClipboard(); }
    }
}
