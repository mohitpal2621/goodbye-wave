using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Threading;

namespace GoodbyeWave
{
    // Runs in the background from sign-in: owns the hotkeys, the log and the overlay.
    public static class Listener
    {
        private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000, VK_Q = 0x51;

        private static readonly object logLock = new object();
        private static string logFile, statusFile, pubLog, pubStatus;
        private static Stage stage;
        private static bool okReal, okTest;
        private static int errReal, errTest;
        private static DispatcherTimer retry;
        private static Mutex mutex;

        public static void Log(string message)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + message + Environment.NewLine;
            lock (logLock)
            {
                try { if (logFile != null) File.AppendAllText(logFile, line, Encoding.UTF8); } catch (Exception) { }
                try { if (pubLog != null) File.AppendAllText(pubLog, line, Encoding.UTF8); } catch (Exception) { }
            }
        }

        private static void Status(string text)
        {
            string line = text + "  at " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            try { if (statusFile != null) File.WriteAllText(statusFile, line, Encoding.UTF8); } catch (Exception) { }
            try { if (pubStatus != null) File.WriteAllText(pubStatus, line, Encoding.UTF8); } catch (Exception) { }
        }

        private static void Trim(string path)
        {
            try
            {
                if (path != null && File.Exists(path) && new FileInfo(path).Length > 512 * 1024)
                {
                    string[] lines = File.ReadAllLines(path);
                    int keep = Math.Min(lines.Length, 2000);
                    string[] tail = new string[keep];
                    Array.Copy(lines, lines.Length - keep, tail, 0, keep);
                    File.WriteAllLines(path, tail, Encoding.UTF8);
                }
            }
            catch (Exception) { }
        }

        private static int Num(string json, string key, int fallback)
        {
            Match m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*(\\d+)");
            return m.Success ? int.Parse(m.Groups[1].Value) : fallback;
        }

        // Returns only when the process is ending.
        public static int Run(string dir)
        {
            logFile = Path.Combine(dir, "wave.log");
            statusFile = Path.Combine(dir, "status.txt");
            string pub = Environment.GetEnvironmentVariable("PUBLIC");
            if (!string.IsNullOrEmpty(pub) && Directory.Exists(Path.Combine(pub, "ShutdownTaDa")))
            {
                pubLog = Path.Combine(pub, "ShutdownTaDa", "wave_log.txt");
                pubStatus = Path.Combine(pub, "ShutdownTaDa", "wave_status.txt");
            }
            Trim(logFile);
            Trim(pubLog);

            bool created;
            mutex = new Mutex(true, "Local\\GoodbyeWaveListener", out created);
            if (!created)
            {
                Log("another listener is already running, this one exits");
                return 2;
            }

            string dpi = W32.MakeDpiAware();
            Log("listener starting, pid " + Process.GetCurrentProcess().Id + ", Windows build " + W32.WindowsBuild() + ", DPI " + dpi);
            try
            {
                string meta = File.ReadAllText(Path.Combine(dir, "wave_meta.json"));
                int n = Num(meta, "n_open", 15) + Num(meta, "n_loop", 30) + Num(meta, "n_close", 16);
                stage = new Stage(Path.Combine(dir, "wave_sheet.png"), n, Num(meta, "fw", 482), Num(meta, "fh", 407), Num(meta, "cols", 8),
                                  new Action<string>(Log));
            }
            catch (Exception ex)
            {
                // without the overlay the keys still work: Ctrl+Alt+Q then shuts down straight away
                Log("overlay could not start, keys will work without the animation: " + ex);
                stage = null;
            }

            Hotkeys.OnHotkey = OnKey;
            RegisterKeys();
            Log("listening. Ctrl+Alt+Q: " + okReal + ", Ctrl+Alt+Shift+Q: " + okTest);
            retry = new DispatcherTimer();
            retry.Interval = TimeSpan.FromSeconds(3);
            retry.Tick += delegate
            {
                RegisterKeys();
                if (okReal && okTest)
                {
                    retry.Stop();
                    Log("all keys registered");
                }
            };
            if (!(okReal && okTest)) retry.Start();

            Dispatcher.CurrentDispatcher.UnhandledException += delegate (object s, DispatcherUnhandledExceptionEventArgs e)
            {
                Log("unhandled: " + e.Exception);
                e.Handled = true;
            };
            Dispatcher.Run();
            return 0;
        }

        private static void RegisterKeys()
        {
            if (!okReal)
            {
                errReal = Hotkeys.Register(1, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_Q);
                okReal = errReal == 0;
            }
            if (!okTest)
            {
                errTest = Hotkeys.Register(2, MOD_CONTROL | MOD_ALT | MOD_SHIFT | MOD_NOREPEAT, VK_Q);
                okTest = errTest == 0;
            }
            Status("ready real=" + okReal + " test=" + okTest + " err=" + errReal + "/" + errTest + " pid=" + Process.GetCurrentProcess().Id);
        }

        private static void OnKey(int id)
        {
            Log("key combination " + id + " received");
            try
            {
                if (stage == null)
                {
                    if (id == 1) throw new InvalidOperationException("no overlay");
                    return;
                }
                if (id == 1) stage.Start(true);
                else if (id == 2) stage.Start(false);
                else if (id == 3) stage.Escape();
            }
            catch (Exception ex)
            {
                Log("could not run the wave: " + ex);
                if (id == 1)
                {
                    // the animation is a bonus; the shutdown is the job
                    int rc = -1;
                    try { rc = Power.ShutdownNow(); } catch (Exception) { }
                    if (rc != 0)
                    {
                        try
                        {
                            ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "shutdown.exe"), "/s /f /t 0");
                            psi.CreateNoWindow = true;
                            psi.UseShellExecute = false;
                            Process.Start(psi);
                        }
                        catch (Exception) { }
                    }
                }
            }
        }
    }
}
