// KeyProbe.cs - temporary diagnostic: logs incoming key-down events so we can
// see what Windows receives for Fn+Arrow combinations on this keyboard.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

internal static class KeyProbe
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private static readonly string LogPath = @"C:\Keyboard\keyprobe.log";

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);
    private static HookProc proc;
    private static IntPtr hook = IntPtr.Zero;

    [StructLayout(LayoutKind.Sequential)]
    private struct Kbd
    {
        public int vkCode;
        public int scanCode;
        public int flags;
        public int time;
        public IntPtr extra;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern int GetKeyNameText(int lParam, StringBuilder lpString, int nSize);

    private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN))
        {
            try
            {
                Kbd k = (Kbd)Marshal.PtrToStructure(lParam, typeof(Kbd));
                var sb = new StringBuilder(256);
                GetKeyNameText(k.scanCode << 16, sb, 256);
                string line = string.Format(
                    "{0:HH:mm:ss.fff} vk={1} (0x{1:X2}) name={2} scan={3} flags={4}",
                    DateTime.Now, k.vkCode, sb.ToString(), k.scanCode, k.flags);
                File.AppendAllText(LogPath, line + Environment.NewLine);
                Console.WriteLine(line);
            }
            catch { }
        }
        return CallNextHookEx(hook, nCode, wParam, lParam);
    }

    [STAThread]
    private static int Main()
    {
        File.AppendAllText(LogPath,
            string.Format("{0:HH:mm:ss} === probe started ==={1}", DateTime.Now, Environment.NewLine));
        Console.WriteLine("Listening for keys for 90 seconds...");
        Console.WriteLine("Press Fn+Up, Fn+Down (and plain Up/Down for comparison).");
        Console.WriteLine("Log: " + LogPath);

        proc = HookCallback;
        IntPtr module = System.Diagnostics.Process.GetCurrentProcess().MainModule.BaseAddress;
        hook = SetWindowsHookEx(WH_KEYBOARD_LL, proc, module, 0);
        if (hook == IntPtr.Zero)
        {
            Console.WriteLine("Hook failed, error " + Marshal.GetLastWin32Error());
            return 1;
        }

        var timer = new Timer();
        timer.Interval = 90000;
        timer.Tick += delegate { Application.Exit(); };
        timer.Start();

        Application.Run();

        UnhookWindowsHookEx(hook);
        File.AppendAllText(LogPath,
            string.Format("{0:HH:mm:ss} === probe stopped ==={1}", DateTime.Now, Environment.NewLine));
        return 0;
    }
}
