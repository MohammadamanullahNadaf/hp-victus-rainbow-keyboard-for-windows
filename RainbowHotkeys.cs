// RainbowHotkeys.cs
// Background hotkey daemon for the keyboard rainbow.
//
// Fn+Arrow cannot be used: on this keyboard Fn+Up/Down send exactly the same
// key codes to Windows as plain Up/Down (verified with KeyProbe), and the Fn
// key itself never reaches Windows. So mode switching uses Ctrl+Alt+Up/Down,
// which Windows does see globally.
//
// Ctrl+Alt+Up   next mode
// Ctrl+Alt+Down previous mode
//
// The daemon is a windowless WinForms app (off-screen, transparent). It must
// run elevated (embedded requireAdministrator manifest / Highest task) so it
// can stop and restart the elevated rainbow.exe without a UAC prompt.
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class RainbowHotkeys
{
    private static readonly string[] Modes =
        { "rainbow", "party", "fire", "ocean", "sunset", "pastel", "aurora", "breathe" };

    private const string ExePath = @"C:\Keyboard\rainbow.exe";
    private const string ModeFile = @"C:\Keyboard\rainbow-mode.txt";
    private static readonly string LogPath = @"C:\Keyboard\rainbow-hotkeys.log";

    private static int currentIndex = 1; // party (matches the logon task)

    private static void Log(string message)
    {
        try
        {
            File.AppendAllText(LogPath,
                string.Format("{0:yyyy-MM-dd HH:mm:ss} {1}{2}",
                    DateTime.Now, message, Environment.NewLine));
        }
        catch { }
    }

    private static double SpeedFor(string mode)
    {
        switch (mode)
        {
            case "rainbow": return 0.35;
            case "party": return 0.8;
            case "fire": return 0.5;
            case "ocean": return 0.3;
            case "sunset": return 0.3;
            case "pastel": return 0.25;
            case "aurora": return 0.3;
            case "breathe": return 0.25;
            default: return 0.35;
        }
    }

    private static void LoadMode()
    {
        try
        {
            if (File.Exists(ModeFile))
            {
                string saved = File.ReadAllText(ModeFile).Trim().ToLowerInvariant();
                int i = Array.IndexOf(Modes, saved);
                if (i >= 0) currentIndex = i;
            }
        }
        catch { }

        try { File.WriteAllText(ModeFile, Modes[currentIndex]); } catch { }
    }

    private static void ResetDynamicLighting()
    {
        // The instance we are about to stop never restored this; put it back
        // to enabled so the next instance records the correct original state.
        try
        {
            using (var devices = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Lighting\Devices", true))
            {
                if (devices == null) return;
                foreach (string name in devices.GetSubKeyNames())
                {
                    if (name.IndexOf("HID_DEVICE_SYSTEM_VHF", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        using (var key = devices.OpenSubKey(name, true))
                        {
                            if (key != null)
                                key.SetValue("AmbientLightingEnabled", 1, RegistryValueKind.DWord);
                        }
                        return;
                    }
                }
            }
        }
        catch { }
    }

    private static void RestartRainbow()
    {
        string mode = Modes[currentIndex];

        try
        {
            foreach (Process p in Process.GetProcessesByName("rainbow"))
            {
                try { p.Kill(); } catch { }
            }
            for (int i = 0; i < 20; i++)
            {
                if (Process.GetProcessesByName("rainbow").Length == 0) break;
                System.Threading.Thread.Sleep(100);
            }
        }
        catch { }

        ResetDynamicLighting();

        try
        {
            var psi = new ProcessStartInfo();
            psi.FileName = ExePath;
            psi.Arguments = "-Mode " + mode + " -Speed " +
                SpeedFor(mode).ToString(CultureInfo.InvariantCulture);
            psi.WorkingDirectory = @"C:\Keyboard";
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            psi.CreateNoWindow = true;
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            Log("launch failed: " + ex.Message);
        }

        try { File.WriteAllText(ModeFile, mode); } catch { }
        Log("mode -> " + mode);
    }

    private static void Step(int delta)
    {
        currentIndex = ((currentIndex + delta) % Modes.Length + Modes.Length) % Modes.Length;
        RestartRainbow();
    }

    private sealed class HiddenForm : Form
    {
        private const int WM_HOTKEY = 0x0312;
        private const int MOD_ALT = 0x0001;
        private const int MOD_CONTROL = 0x0002;
        private const int MOD_NOREPEAT = 0x4000;
        private const int VK_UP = 0x26;
        private const int VK_DOWN = 0x28;
        private const int ID_NEXT = 1001;
        private const int ID_PREV = 1002;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        public HiddenForm()
        {
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            ClientSize = new System.Drawing.Size(1, 1);
            Location = new System.Drawing.Point(-320, -320);
            Opacity = 0.0;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            bool up = RegisterHotKey(Handle, ID_NEXT, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_UP);
            bool down = RegisterHotKey(Handle, ID_PREV, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_DOWN);
            Log("hotkeys registered: Ctrl+Alt+Up=" + up + " Ctrl+Alt+Down=" + down +
                " mode=" + Modes[currentIndex]);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            try { UnregisterHotKey(Handle, ID_NEXT); } catch { }
            try { UnregisterHotKey(Handle, ID_PREV); } catch { }
            base.OnFormClosed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == ID_NEXT) Step(1);
                else if (id == ID_PREV) Step(-1);
                return;
            }
            base.WndProc(ref m);
        }
    }

    [STAThread]
    private static int Main()
    {
        bool createdNew;
        using (var mutex = new System.Threading.Mutex(true, "RainbowHotkeysMutex", out createdNew))
        {
            if (!createdNew)
            {
                Log("already running, exiting");
                return 0;
            }

            LoadMode();
            Log("started, mode=" + Modes[currentIndex]);
            Application.Run(new HiddenForm());
            return 0;
        }
    }
}
