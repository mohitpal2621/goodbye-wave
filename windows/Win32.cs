using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace GoodbyeWave
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
        public int Width { get { return Right - Left; } }
        public int Height { get { return Bottom - Top; } }
    }

    internal static class W32
    {
        public const int SW_SHOWMAXIMIZED = 3;
        public const int SW_SHOWNOACTIVATE = 4;
        public const int SW_SHOWMINNOACTIVE = 7;
        public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40,
                          SWP_NOOWNERZORDER = 0x200, SWP_ASYNCWINDOWPOS = 0x4000;
        public static readonly IntPtr HWND_TOP = IntPtr.Zero;
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsHungAppWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr h, int cmd);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] public static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] public static extern int SetWindowLong(IntPtr h, int index, int value);
        [DllImport("user32.dll")] public static extern bool SystemParametersInfo(uint action, uint param, ref int value, uint winIni);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr context);

        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);

        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT value, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

        [DllImport("ntdll.dll")] public static extern int RtlGetVersion(ref OSVERSIONINFOEX info);

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth, biHeight;
            public ushort biPlanes, biBitCount;
            public uint biCompression, biSizeImage;
            public int biXPelsPerMeter, biYPelsPerMeter;
            public uint biClrUsed, biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct OSVERSIONINFOEX
        {
            public int dwOSVersionInfoSize, dwMajorVersion, dwMinorVersion, dwBuildNumber, dwPlatformId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szCSDVersion;
            public ushort wServicePackMajor, wServicePackMinor, wSuiteMask;
            public byte wProductType, wReserved;
        }

        public static int WindowsBuild()
        {
            try
            {
                OSVERSIONINFOEX v = new OSVERSIONINFOEX();
                v.dwOSVersionInfoSize = Marshal.SizeOf(typeof(OSVERSIONINFOEX));
                if (RtlGetVersion(ref v) == 0) return v.dwBuildNumber;
            }
            catch (Exception) { }
            return 0;
        }

        // Physical pixels everywhere: without this a scaled laptop screen captures only part of the picture.
        public static string MakeDpiAware()
        {
            try
            {
                if (SetProcessDpiAwarenessContext(new IntPtr(-2))) return "system-aware (set)";   // DPI_AWARENESS_CONTEXT_SYSTEM_AWARE
            }
            catch (Exception) { }
            try
            {
                if (SetProcessDPIAware()) return "system-aware";
            }
            catch (Exception) { }
            return "unchanged";
        }
    }

    // Global hotkeys through a hidden message-only window. Its messages are pumped by the
    // WPF dispatcher loop, so no extra thread is needed.
    public static class Hotkeys
    {
        public static Action<int> OnHotkey;

        private delegate IntPtr WndProcFn(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        private static WndProcFn procKeeper;
        private static IntPtr hwnd = IntPtr.Zero;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WNDCLASSEX
        {
            public uint cbSize;
            public uint style;
            public IntPtr lpfnWndProc;
            public int cbClsExtra;
            public int cbWndExtra;
            public IntPtr hInstance;
            public IntPtr hIcon;
            public IntPtr hCursor;
            public IntPtr hbrBackground;
            public string lpszMenuName;
            public string lpszClassName;
            public IntPtr hIconSm;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(uint exStyle, string className, string windowName, uint style,
            int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string name);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private static IntPtr WndProc(IntPtr h, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == 0x0312) // WM_HOTKEY
            {
                Action<int> cb = OnHotkey;
                if (cb != null)
                {
                    try { cb(wParam.ToInt32()); }
                    catch (Exception) { }
                }
                return IntPtr.Zero;
            }
            return DefWindowProc(h, msg, wParam, lParam);
        }

        private static void Ensure()
        {
            if (hwnd != IntPtr.Zero) return;
            procKeeper = new WndProcFn(WndProc);
            WNDCLASSEX wc = new WNDCLASSEX();
            wc.cbSize = (uint)Marshal.SizeOf(typeof(WNDCLASSEX));
            wc.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(procKeeper);
            wc.hInstance = GetModuleHandle(null);
            wc.lpszClassName = "GoodbyeWaveHotkeyWindow";
            RegisterClassEx(ref wc);
            // HWND_MESSAGE (-3): a message-only window, never visible
            hwnd = CreateWindowEx(0, wc.lpszClassName, "GoodbyeWave", 0, 0, 0, 0, 0,
                new IntPtr(-3), IntPtr.Zero, wc.hInstance, IntPtr.Zero);
        }

        // Returns 0 on success, otherwise the Win32 error (1409 = key combination already taken).
        public static int Register(int id, uint modifiers, uint vk)
        {
            Ensure();
            if (hwnd == IntPtr.Zero) return Marshal.GetLastWin32Error();
            if (RegisterHotKey(hwnd, id, modifiers, vk)) return 0;
            return Marshal.GetLastWin32Error();
        }

        public static void Unregister(int id)
        {
            if (hwnd != IntPtr.Zero) UnregisterHotKey(hwnd, id);
        }
    }

    // Finds the windows you would see in Alt+Tab (all virtual desktops), and closes, minimizes or restores them.
    public static class Apps
    {
        private delegate bool EnumProc(IntPtr h, IntPtr l);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumProc cb, IntPtr l);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr h, uint cmd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextLength(IntPtr h);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr h, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder name, ref uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateProcess(IntPtr h, uint exitCode);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr h);

        // Windows itself: never closed or killed.
        private static readonly string[] Protected = new string[] {
            "explorer", "dwm", "csrss", "winlogon", "wininit", "services", "lsass", "smss", "svchost",
            "sihost", "ctfmon", "fontdrvhost", "taskhostw", "dllhost", "textinputhost",
            "shellexperiencehost", "startmenuexperiencehost", "searchhost", "searchapp", "searchui",
            "lockapp", "widgets", "widgetservice", "securityhealthsystray", "runtimebroker",
            "shellhost", "systemsettingsbroker", "lsaiso", "audiodg"
        };

        private static readonly string[] SkipClasses = new string[] {
            "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW",
            "Windows.UI.Core.CoreWindow", "ImmersiveLauncher", "NotifyIconOverflowWindow",
            "TopLevelWindowForOverflowXamlIsland", "XamlExplorerHostIslandWindow"
        };

        private static bool In(string[] list, string s)
        {
            for (int i = 0; i < list.Length; i++)
            {
                if (string.Equals(list[i], s, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public static string ProcessName(uint pid)
        {
            IntPtr hp = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
            if (hp == IntPtr.Zero) return null;
            try
            {
                StringBuilder sb = new StringBuilder(1024);
                uint size = (uint)sb.Capacity;
                if (!QueryFullProcessImageName(hp, 0, sb, ref size)) return null;
                string path = sb.ToString();
                int slash = path.LastIndexOf('\\');
                string file = slash >= 0 ? path.Substring(slash + 1) : path;
                if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) file = file.Substring(0, file.Length - 4);
                return file;
            }
            finally
            {
                CloseHandle(hp);
            }
        }

        public static string ClassOf(IntPtr h)
        {
            StringBuilder cls = new StringBuilder(256);
            W32.GetClassName(h, cls, 256);
            return cls.ToString();
        }

        // Top-level app windows in front-to-back order, excluding Windows itself and our own process.
        public static IntPtr[] List(int selfPid)
        {
            List<IntPtr> found = new List<IntPtr>();
            EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                try
                {
                    if (!W32.IsWindowVisible(h)) return true;
                    if (GetWindow(h, 4) != IntPtr.Zero) return true;                 // owned popups go with their owner
                    int ex = W32.GetWindowLong(h, -20);
                    if ((ex & 0x80) != 0 && (ex & 0x40000) == 0) return true;         // tool windows
                    if (GetWindowTextLength(h) == 0) return true;
                    string c = ClassOf(h);
                    if (In(SkipClasses, c)) return true;
                    uint pid;
                    GetWindowThreadProcessId(h, out pid);
                    if (pid == 0 || (int)pid == selfPid) return true;
                    string name = ProcessName(pid);
                    if (name == null) return true;
                    if (string.Equals(name, "explorer", StringComparison.OrdinalIgnoreCase))
                    {
                        if (c == "CabinetWClass") found.Add(h);                         // folder windows only
                        return true;
                    }
                    if (In(Protected, name)) return true;
                    found.Add(h);
                }
                catch (Exception) { }
                return true;
            }, IntPtr.Zero);
            return found.ToArray();
        }

        // On another virtual desktop, or a suspended store app.
        public static bool Cloaked(IntPtr h)
        {
            int v;
            return W32.DwmGetWindowAttribute(h, 14, out v, 4) == 0 && v != 0;      // DWMWA_CLOAKED
        }

        // What you actually see of the window, without the invisible resize borders.
        public static bool Bounds(IntPtr h, out RECT r)
        {
            if (W32.DwmGetWindowAttribute(h, 9, out r, Marshal.SizeOf(typeof(RECT))) == 0 && r.Width > 0 && r.Height > 0) return true;
            return W32.GetWindowRect(h, out r) && r.Width > 0 && r.Height > 0;
        }

        public static void Close(IntPtr h)
        {
            PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE
        }

        public static bool Alive(IntPtr h)
        {
            return W32.IsWindow(h) && W32.IsWindowVisible(h);
        }

        public static void Minimize(IntPtr h)
        {
            W32.ShowWindowAsync(h, W32.SW_SHOWMINNOACTIVE);
        }

        // Puts windows back the way they were (back-most first), then restores their stacking order and focus.
        public static void Restore(IList<IntPtr> backToFront, IList<bool> maximized, IntPtr foreground)
        {
            for (int i = 0; i < backToFront.Count; i++)
            {
                IntPtr h = backToFront[i];
                if (!W32.IsWindow(h) || !W32.IsIconic(h)) continue;
                W32.ShowWindowAsync(h, maximized[i] ? W32.SW_SHOWMAXIMIZED : W32.SW_SHOWNOACTIVATE);
            }
            for (int i = 0; i < backToFront.Count; i++)
            {
                IntPtr h = backToFront[i];
                if (!W32.IsWindow(h)) continue;
                W32.SetWindowPos(h, W32.HWND_TOP, 0, 0, 0, 0,
                    W32.SWP_NOMOVE | W32.SWP_NOSIZE | W32.SWP_NOACTIVATE | W32.SWP_NOOWNERZORDER | W32.SWP_ASYNCWINDOWPOS);
            }
            if (foreground != IntPtr.Zero && W32.IsWindow(foreground)) W32.SetForegroundWindow(foreground);
        }

        // For a window that ignored the polite close (save prompts etc.): end its process.
        public static void Kill(IntPtr h, int selfPid)
        {
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            if (pid == 0 || (int)pid == selfPid) return;
            string name = ProcessName(pid);
            if (name == null || In(Protected, name)) return;
            IntPtr hp = OpenProcess(0x0001, false, pid); // PROCESS_TERMINATE
            if (hp == IntPtr.Zero) return;
            try { TerminateProcess(hp, 1); }
            finally { CloseHandle(hp); }
        }
    }

    public static class Power
    {
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct TokPriv1Luid
        {
            public int Count;
            public long Luid;
            public int Attr;
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool LookupPrivilegeValue(string system, string name, out long luid);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TokPriv1Luid newState,
            int bufferLength, IntPtr previousState, IntPtr returnLength);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr h);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint InitiateShutdown(string machineName, string message, uint gracePeriod,
            uint flags, uint reason);

        // Full power-off, forcing every app and session closed, no grace period.
        // SHUTDOWN_INSTALL_UPDATES (0x40) is deliberately NOT set, so pending updates are not installed.
        // Returns 0 on success, otherwise the Win32 error.
        public static int ShutdownNow()
        {
            IntPtr token;
            if (OpenProcessToken(GetCurrentProcess(), 0x0028, out token)) // TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY
            {
                TokPriv1Luid tp;
                tp.Count = 1;
                tp.Attr = 2; // SE_PRIVILEGE_ENABLED
                long luid;
                if (LookupPrivilegeValue(null, "SeShutdownPrivilege", out luid))
                {
                    tp.Luid = luid;
                    AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
                }
                CloseHandle(token);
            }
            const uint SHUTDOWN_FORCE_OTHERS = 0x1;
            const uint SHUTDOWN_FORCE_SELF = 0x2;
            const uint SHUTDOWN_POWEROFF = 0x8;
            const uint SHUTDOWN_GRACE_OVERRIDE = 0x20;
            const uint REASON_PLANNED = 0x80000000;
            return (int)InitiateShutdown(null, null, 0,
                SHUTDOWN_POWEROFF | SHUTDOWN_FORCE_OTHERS | SHUTDOWN_FORCE_SELF | SHUTDOWN_GRACE_OVERRIDE,
                REASON_PLANNED);
        }
    }

    // Lets the installer press the TEST combination (Ctrl+Alt+Shift+Q) once to prove everything works.
    public static class TestKeys
    {
        [DllImport("user32.dll")]
        private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        public static void PressTestCombo()
        {
            const uint KEYUP = 0x2;
            keybd_event(0x11, 0, 0, UIntPtr.Zero);     // Ctrl
            keybd_event(0x12, 0, 0, UIntPtr.Zero);     // Alt
            keybd_event(0x10, 0, 0, UIntPtr.Zero);     // Shift
            keybd_event(0x51, 0, 0, UIntPtr.Zero);     // Q
            keybd_event(0x51, 0, KEYUP, UIntPtr.Zero);
            keybd_event(0x10, 0, KEYUP, UIntPtr.Zero);
            keybd_event(0x12, 0, KEYUP, UIntPtr.Zero);
            keybd_event(0x11, 0, KEYUP, UIntPtr.Zero);
        }
    }

    public static class Console2
    {
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetConsoleWindow();

        public static void Hide()
        {
            IntPtr h = GetConsoleWindow();
            if (h != IntPtr.Zero) W32.ShowWindow(h, 0);
        }
    }
}
