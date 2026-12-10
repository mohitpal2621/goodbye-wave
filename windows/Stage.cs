using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace GoodbyeWave
{
    internal sealed class Card
    {
        public IntPtr Hwnd;
        public RECT Px;                    // what the card shows, in screen pixels
        public bool Maximized;
        public string Source;
        public BitmapSource Picture, ShadowPic;
        public int ShadowPad;
        public double X, Y, W, H;          // the same, in WPF units
        public double Radius;
        public double ShadowFx, ShadowFy;
        public Rectangle Face, Veil, Trail1, Trail2;
        public Image ShadowImg;
        public MatrixTransform FaceT, VeilT, Trail1T, Trail2T, ShadowT;
    }

    // The full-screen overlay. On a key press it freezes the screen, turns every window into a card,
    // gathers them into a deck above the waving hand, brushes them off one by one, fades to black and
    // shuts down (or, in test mode, puts everything back).
    public sealed class Stage
    {
        private const int MaxCards = 16;
        private const double FadeLen = 0.6;
        private const double CardsDeadline = 4.0;

        private readonly Action<string> log;
        private readonly Dispatcher ui;
        private readonly Window win;
        private IntPtr hwnd;
        private readonly Canvas root, layer;
        private readonly Image desk, deskBlur, frozen, hand;
        private readonly Rectangle dim, black;
        private readonly TranslateTransform handShift;
        private readonly ImageSource[] frames;
        private readonly int framePxW, framePxH;
        private readonly int selfPid;
        private readonly bool win11;

        private int pxW, pxH, parkX;
        private double dipW, dipH, scale, handW, handH;

        private bool busy, real, onScreen, committed, cancelling, finishing, revealed, hiding, noCards, shutdownCalled;
        private long run;
        private int waitFrames, lastFrame;
        private TimeSpan lastRt, t0;
        private bool haveT0;
        private double t, gatherAt, fadeAt, cancelAt, cancelFrom, endAt;
        private int waves;
        private Choreo choreo;
        private CardPose[] poses, tr1, tr2;
        private List<Card> cards = new List<Card>();
        private readonly Queue<Card> pendingVisuals = new Queue<Card>();
        private IntPtr[] everyone = new IntPtr[0];
        private readonly List<IntPtr> minimized = new List<IntPtr>();
        private readonly List<bool> minimizedMax = new List<bool>();
        private IntPtr foreground;
        private byte[] fPx;
        private BitmapSource fBmp;
        private Timer watchdog;
        private DispatcherTimer poll;
        private readonly Stopwatch clock = new Stopwatch();

        [DllImport("user32.dll")] private static extern IntPtr SetCursor(IntPtr cursor);

        public Stage(string sheetPath, int frameCount, int fw, int fh, int cols, Action<string> logger)
        {
            log = logger;
            ui = Dispatcher.CurrentDispatcher;
            selfPid = Process.GetCurrentProcess().Id;
            win11 = W32.WindowsBuild() >= 22000;

            BitmapImage sheet = new BitmapImage();
            sheet.BeginInit();
            sheet.CacheOption = BitmapCacheOption.OnLoad;
            sheet.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            sheet.UriSource = new Uri(sheetPath);
            sheet.EndInit();
            sheet.Freeze();
            frames = new ImageSource[frameCount];
            for (int i = 0; i < frameCount; i++)
            {
                WriteableBitmap wb = new WriteableBitmap(new CroppedBitmap(sheet, new Int32Rect((i % cols) * fw, (i / cols) * fh, fw, fh)));
                wb.Freeze();
                frames[i] = wb;
            }
            framePxW = fw;
            framePxH = fh;

            root = new Canvas();
            root.Background = Brushes.Black;
            root.ClipToBounds = true;
            desk = NewImage(BitmapScalingMode.NearestNeighbor);
            deskBlur = NewImage(BitmapScalingMode.Linear);
            dim = new Rectangle();
            dim.Fill = Brushes.Black;
            layer = new Canvas();
            frozen = NewImage(BitmapScalingMode.NearestNeighbor);
            hand = NewImage(BitmapScalingMode.HighQuality);
            handShift = new TranslateTransform();
            hand.RenderTransform = handShift;
            black = new Rectangle();
            black.Fill = Brushes.Black;
            root.Children.Add(desk);
            root.Children.Add(deskBlur);
            root.Children.Add(dim);
            root.Children.Add(layer);
            root.Children.Add(frozen);
            root.Children.Add(hand);
            root.Children.Add(black);

            win = new Window();
            win.Title = "Goodbye Wave";
            win.WindowStyle = WindowStyle.None;
            win.ResizeMode = ResizeMode.NoResize;
            win.AllowsTransparency = false;
            win.Background = Brushes.Black;
            win.ShowInTaskbar = false;
            win.ShowActivated = false;
            win.Topmost = true;
            win.WindowStartupLocation = WindowStartupLocation.Manual;
            win.Cursor = Cursors.None;
            win.Content = root;
            win.SourceInitialized += OnSourceInitialized;
            win.MouseLeftButtonDown += delegate { if (busy && !real) Cancel("click"); };

            Measure();
            Layout();
            win.Left = -100000;
            win.Top = 0;
            win.Width = dipW;
            win.Height = dipH;
            win.Show();
            Park(null);
            log("overlay ready: screen " + pxW + "x" + pxH + " px, " + Math.Round(scale * 100) + "% scaling, " +
                (win11 ? "Windows 11" : "Windows 10") + ", graphics tier " + (RenderCapability.Tier >> 16));
        }

        private static Image NewImage(BitmapScalingMode mode)
        {
            Image im = new Image();
            im.Stretch = Stretch.Fill;
            im.IsHitTestVisible = false;
            RenderOptions.SetBitmapScalingMode(im, mode);
            return im;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            hwnd = new WindowInteropHelper(win).Handle;
            int ex = W32.GetWindowLong(hwnd, -20);
            ex = (ex | 0x80 | 0x08000000) & ~0x40000;            // tool window, never activated, not in Alt+Tab
            W32.SetWindowLong(hwnd, -20, ex);
            int one = 1;
            W32.DwmSetWindowAttribute(hwnd, 3, ref one, 4);       // no fade when it appears
            W32.DwmSetWindowAttribute(hwnd, 12, ref one, 4);      // left out of Aero Peek
            W32.DwmSetWindowAttribute(hwnd, 33, ref one, 4);      // square corners
        }

        private void Measure()
        {
            pxW = W32.GetSystemMetrics(0);
            pxH = W32.GetSystemMetrics(1);
            dipW = SystemParameters.PrimaryScreenWidth;
            dipH = SystemParameters.PrimaryScreenHeight;
            if (pxW <= 0 || dipW <= 0) { pxW = (int)dipW; pxH = (int)dipH; }
            scale = pxW / dipW;
            parkX = W32.GetSystemMetrics(76) - pxW - 400;           // left of every monitor
            handW = framePxW / scale;
            handH = framePxH / scale;
        }

        private void Layout()
        {
            root.Width = dipW; root.Height = dipH;
            foreach (FrameworkElement el in new FrameworkElement[] { desk, deskBlur, dim, frozen, black })
            {
                el.Width = dipW; el.Height = dipH;
                Canvas.SetLeft(el, 0); Canvas.SetTop(el, 0);
            }
            hand.Width = handW;
            hand.Height = handH;
            Canvas.SetLeft(hand, (dipW - handW) / 2);
            Canvas.SetTop(hand, dipH - handH);
        }

        // ------------------------------------------------------------------ start

        public void Start(bool realMode)
        {
            if (busy) { log("still busy, key ignored"); return; }
            busy = true;
            real = realMode;
            run++;
            onScreen = committed = cancelling = finishing = revealed = hiding = noCards = shutdownCalled = false;
            haveT0 = false;
            t = 0;
            gatherAt = fadeAt = cancelAt = endAt = -1;
            waves = 1000;
            choreo = null;
            cards = new List<Card>();
            pendingVisuals.Clear();
            everyone = new IntPtr[0];
            minimized.Clear();
            minimizedMax.Clear();
            log(real ? "Ctrl+Alt+Q pressed" : "test key pressed");

            Measure();
            Layout();
            foreground = W32.GetForegroundWindow();
            clock.Restart();
            fPx = Snap.Screen(0, 0, pxW, pxH);
            fBmp = fPx != null ? Snap.Bitmap(fPx, pxW, pxH) : null;
            frozen.Source = fBmp;
            frozen.Visibility = Visibility.Visible;
            log("screen frozen in " + clock.ElapsedMilliseconds + " ms" + (fPx == null ? " (capture failed, plain wave only)" : ""));

            layer.Children.Clear();
            layer.Visibility = Visibility.Visible;
            desk.Source = null;
            deskBlur.Source = null;
            deskBlur.Opacity = 0;
            dim.Opacity = 0;
            black.Opacity = 0;
            lastFrame = 0;
            hand.Source = frames[0];
            handShift.Y = handH;

            waitFrames = 2;
            lastRt = TimeSpan.Zero;
            Hotkeys.Register(3, 0x4000, 0x1B);                     // Esc, only while the overlay is up
            CompositionTarget.Rendering += OnRendering;
            if (real) watchdog = new Timer(Watchdog, run, 25000, Timeout.Infinite);

            long myRun = run;
            byte[] f = fPx;
            int w = pxW, h = pxH;
            double s = scale;
            Thread th = new Thread(delegate () { CaptureWindows(myRun, f, w, h, s); });
            th.IsBackground = true;
            th.Start();
        }

        // ------------------------------------------------------------------ window pictures (background thread)

        private static bool Overlap(RECT a, RECT b)
        {
            return a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;
        }

        private void CaptureWindows(long myRun, byte[] f, int w, int h, double s)
        {
            List<Card> found = new List<Card>();
            IntPtr[] all = new IntPtr[0];
            string note = null;
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                all = Apps.List(selfPid);
                List<Card> list = new List<Card>();
                foreach (IntPtr hw in all)
                {
                    if (list.Count >= MaxCards) break;
                    if (W32.IsIconic(hw) || Apps.Cloaked(hw)) continue;
                    RECT b;
                    if (!Apps.Bounds(hw, out b)) continue;
                    int ix0 = Math.Max(0, b.Left), iy0 = Math.Max(0, b.Top), ix1 = Math.Min(w, b.Right), iy1 = Math.Min(h, b.Bottom);
                    if (ix1 - ix0 < 80 || iy1 - iy0 < 60) continue;
                    if ((double)(ix1 - ix0) * (iy1 - iy0) < 0.5 * b.Width * (double)b.Height) continue;   // mostly on another screen
                    Card c = new Card();
                    c.Hwnd = hw;
                    c.Px = b;
                    c.Maximized = W32.IsZoomed(hw);
                    list.Add(c);
                }
                if (f != null)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        Card c = list[i];
                        bool covered = false;
                        for (int j = 0; j < i; j++)
                        {
                            if (Overlap(list[j].Px, c.Px)) { covered = true; break; }
                        }
                        bool cut = c.Px.Left < 0 || c.Px.Top < 0 || c.Px.Right > w || c.Px.Bottom > h;
                        byte[] px = null;
                        if ((covered || cut) && !W32.IsHungAppWindow(c.Hwnd))
                        {
                            RECT wr;
                            if (W32.GetWindowRect(c.Hwnd, out wr) && wr.Width > 0 && wr.Height > 0 && wr.Width <= 16384 && wr.Height <= 16384)
                            {
                                byte[] whole = Snap.Window(c.Hwnd, wr.Width, wr.Height);
                                if (whole != null)
                                {
                                    byte[] part = Snap.Crop(whole, wr.Width, wr.Height, c.Px.Left - wr.Left, c.Px.Top - wr.Top, c.Px.Width, c.Px.Height);
                                    bool store = Apps.ClassOf(c.Hwnd) == "ApplicationFrameWindow";
                                    if (!Snap.LooksBlank(part, c.Px.Width, c.Px.Height, store)) { px = part; c.Source = "window"; }
                                }
                            }
                        }
                        if (px == null)
                        {
                            RECT v = c.Px;
                            v.Left = Math.Max(0, v.Left); v.Top = Math.Max(0, v.Top);
                            v.Right = Math.Min(w, v.Right); v.Bottom = Math.Min(h, v.Bottom);
                            c.Px = v;
                            px = Snap.Crop(f, w, h, v.Left, v.Top, v.Width, v.Height);
                            c.Source = covered ? "screen, partly covered" : "screen";
                        }
                        c.Picture = Snap.Bitmap(px, c.Px.Width, c.Px.Height);
                        c.X = c.Px.Left / s; c.Y = c.Px.Top / s; c.W = c.Px.Width / s; c.H = c.Px.Height / s;
                        int pad;
                        c.ShadowPic = Snap.Shadow(c.W, c.H, out pad);
                        c.ShadowPad = pad;
                        found.Add(c);
                    }
                }
            }
            catch (Exception ex)
            {
                note = ex.GetType().Name + ": " + ex.Message;
            }
            found.Reverse();                                         // back-most first
            long ms = sw.ElapsedMilliseconds;
            ui.BeginInvoke(new Action(delegate { OnWindowsCaptured(myRun, found, all, note, ms); }));
        }

        private void OnWindowsCaptured(long myRun, List<Card> found, IntPtr[] all, string note, long ms)
        {
            if (myRun != run || !busy) return;
            everyone = all;
            string detail = "";
            foreach (Card c in found) detail += (detail.Length > 0 ? ", " : "") + c.Px.Width + "x" + c.Px.Height + " " + c.Source;
            log("captured " + found.Count + " of " + all.Length + " windows in " + ms + " ms" + (note != null ? " (" + note + ")" : "") +
                (detail.Length > 0 ? ": " + detail : ""));
            if (cancelling || noCards || finishing) return;
            if (found.Count == 0 || fPx == null) { GoWithoutCards("nothing to turn into cards"); return; }

            cards = found;
            foreach (Card c in found) pendingVisuals.Enqueue(c);    // added one per frame, under the frozen picture

            // tuck the windows away behind the frozen picture (back-most first, so they can be put back in order)
            for (int i = all.Length - 1; i >= 0; i--)
            {
                IntPtr hw = all[i];
                if (W32.IsIconic(hw) || Apps.Cloaked(hw)) continue;
                RECT b;
                if (!Apps.Bounds(hw, out b)) continue;
                int ix0 = Math.Max(0, b.Left), iy0 = Math.Max(0, b.Top), ix1 = Math.Min(pxW, b.Right), iy1 = Math.Min(pxH, b.Bottom);
                if (ix1 <= ix0 || iy1 <= iy0) continue;                // not on this screen
                minimized.Add(hw);
                minimizedMax.Add(W32.IsZoomed(hw));
                Apps.Minimize(hw);
            }

            long myRun2 = run;
            double started = clock.Elapsed.TotalSeconds, iconicSince = -1;
            poll = new DispatcherTimer(DispatcherPriority.Normal, ui);
            poll.Interval = TimeSpan.FromMilliseconds(25);
            poll.Tick += delegate
            {
                double now = clock.Elapsed.TotalSeconds;
                if (myRun2 != run || cancelling || !busy) { poll.Stop(); return; }
                bool allDown = true;
                foreach (IntPtr hw in minimized)
                {
                    if (W32.IsWindow(hw) && !W32.IsIconic(hw)) { allDown = false; break; }
                }
                if (allDown && iconicSince < 0) iconicSince = now;
                // give the minimize animation time to finish before photographing the empty desktop
                if ((iconicSince >= 0 && now - iconicSince >= 0.3) || now - started > 1.0)
                {
                    poll.Stop();
                    CaptureDesk(myRun2);
                }
            };
            poll.Start();
        }

        // ------------------------------------------------------------------ the empty desktop

        private void SetExcluded(bool on)
        {
            if (hwnd == IntPtr.Zero) return;
            if (!W32.SetWindowDisplayAffinity(hwnd, on ? 0x11u : 0u) && on)
                log("could not hide the overlay from screen capture (error " + Marshal.GetLastWin32Error() + ")");
        }

        private void CaptureDesk(long myRun)
        {
            SetExcluded(true);
            int w = pxW, h = pxH;
            Thread th = new Thread(delegate ()
            {
                Thread.Sleep(40);
                byte[] d = null;
                BitmapSource dBmp = null, dBlur = null;
                string err = null;
                try
                {
                    d = Snap.Screen(0, 0, w, h);
                    if (d != null)
                    {
                        dBmp = Snap.Bitmap(d, w, h);
                        dBlur = Snap.BlurredQuarter(d, w, h);
                    }
                }
                catch (Exception ex) { err = ex.Message; }
                ui.BeginInvoke(new Action(delegate { OnDeskCaptured(myRun, d, dBmp, dBlur, err); }));
            });
            th.IsBackground = true;
            th.Start();
        }

        private void OnDeskCaptured(long myRun, byte[] d, BitmapSource dBmp, BitmapSource dBlur, string err)
        {
            SetExcluded(false);
            if (myRun != run || !busy || cancelling || noCards) return;
            if (d == null || dBmp == null) { GoWithoutCards("desktop capture failed" + (err != null ? ": " + err : "")); return; }
            while (pendingVisuals.Count > 0) AddVisuals(pendingVisuals.Dequeue());

            List<Card> keep = new List<Card>();
            foreach (Card c in cards)
            {
                double diff = Snap.DifferenceIn(fPx, d, pxW, pxH, c.Px);
                if (W32.IsWindow(c.Hwnd) && !W32.IsIconic(c.Hwnd)) log("a window did not minimize, it stays in the background (" + c.Px.Width + "x" + c.Px.Height + ")");
                else if (diff < 2.0) log("a window still shows on the desktop picture, skipped (difference " + diff.ToString("0.0") + ")");
                else { keep.Add(c); continue; }
                RemoveVisuals(c);
            }
            if (keep.Count == 0) { GoWithoutCards("no window left the desktop picture"); return; }
            cards = keep;
            desk.Source = dBmp;
            deskBlur.Source = dBlur;
            fPx = null;

            int n = cards.Count;
            double[] rects = new double[n * 4];
            double[] radii = new double[n];
            for (int i = 0; i < n; i++)
            {
                Card c = cards[i];
                rects[4 * i] = c.X; rects[4 * i + 1] = c.Y; rects[4 * i + 2] = c.W; rects[4 * i + 3] = c.H;
                radii[i] = c.Radius;
            }
            gatherAt = t + 0.12;                                     // one or two frames for the textures to settle
            choreo = new Choreo(dipW, dipH, rects, radii, dipH - 0.82 * handH,
                HandClock.LoopStart, HandClock.LoopTime, gatherAt, Environment.TickCount);
            poses = new CardPose[n];
            tr1 = new CardPose[n];
            tr2 = new CardPose[n];
            int minWaves = (int)Math.Ceiling((gatherAt + 0.2 - HandClock.LoopStart) / HandClock.LoopTime);
            waves = Math.Max(HandClock.WavesFor(choreo.LastFlick, 2), minWaves);
            log("deck ready: " + n + " cards, gathering at " + gatherAt.ToString("0.00") + " s, last flick at " +
                choreo.LastFlick.ToString("0.00") + " s, " + waves + " waves");
        }

        private void GoWithoutCards(string reason)
        {
            if (noCards) return;
            noCards = true;
            log("plain wave: " + reason);
            pendingVisuals.Clear();
            foreach (Card c in cards) RemoveVisuals(c);
            cards = new List<Card>();
            choreo = null;
            frozen.Visibility = Visibility.Visible;
            Commit();
            int need = (int)Math.Ceiling((t + 0.25 - HandClock.LoopStart) / HandClock.LoopTime);
            waves = Math.Max(2, need);
        }

        // ------------------------------------------------------------------ card visuals

        private void AddVisuals(Card c)
        {
            if (c.Face != null) return;
            c.Radius = (win11 && !c.Maximized) ? 8.0 : 0.0;
            ImageBrush brush = new ImageBrush(c.Picture);
            brush.Stretch = Stretch.Fill;
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
            brush.Freeze();

            Matrix start = Matrix.Identity;
            start.Translate(c.X, c.Y);

            c.ShadowImg = new Image();
            c.ShadowImg.Source = c.ShadowPic;
            c.ShadowImg.Stretch = Stretch.Fill;
            c.ShadowFx = c.W / Math.Max(1, c.ShadowPic.PixelWidth - 2 * c.ShadowPad);
            c.ShadowFy = c.H / Math.Max(1, c.ShadowPic.PixelHeight - 2 * c.ShadowPad);
            c.ShadowImg.Width = c.ShadowPic.PixelWidth * c.ShadowFx;
            c.ShadowImg.Height = c.ShadowPic.PixelHeight * c.ShadowFy;
            c.ShadowImg.IsHitTestVisible = false;
            RenderOptions.SetBitmapScalingMode(c.ShadowImg, BitmapScalingMode.Linear);
            c.ShadowT = new MatrixTransform(start);
            c.ShadowImg.RenderTransform = c.ShadowT;
            c.ShadowImg.Opacity = 0.3;

            c.Trail2 = NewFace(c, brush, out c.Trail2T, start);
            c.Trail1 = NewFace(c, brush, out c.Trail1T, start);
            c.Face = NewFace(c, brush, out c.FaceT, start);
            c.Veil = NewFace(c, Brushes.Black, out c.VeilT, start);
            c.Trail2.Visibility = Visibility.Collapsed;
            c.Trail1.Visibility = Visibility.Collapsed;
            c.Veil.Visibility = Visibility.Collapsed;
            c.Face.Visibility = Visibility.Visible;

            layer.Children.Add(c.ShadowImg);
            layer.Children.Add(c.Trail2);
            layer.Children.Add(c.Trail1);
            layer.Children.Add(c.Face);
            layer.Children.Add(c.Veil);
        }

        private static Rectangle NewFace(Card c, Brush fill, out MatrixTransform mt, Matrix start)
        {
            Rectangle r = new Rectangle();
            r.Width = c.W;
            r.Height = c.H;
            r.Fill = fill;
            r.RadiusX = c.Radius;
            r.RadiusY = c.Radius;
            r.IsHitTestVisible = false;
            mt = new MatrixTransform(start);
            r.RenderTransform = mt;
            return r;
        }

        private void RemoveVisuals(Card c)
        {
            if (c.Face == null) return;
            layer.Children.Remove(c.ShadowImg);
            layer.Children.Remove(c.Trail2);
            layer.Children.Remove(c.Trail1);
            layer.Children.Remove(c.Face);
            layer.Children.Remove(c.Veil);
            c.Face = null;
        }

        private static Matrix CardMatrix(CardPose p, double w, double h)
        {
            Matrix m = Matrix.Identity;
            m.Translate(-w / 2, -h / 2);
            m.Scale(p.Scale, p.Scale);
            m.Skew(p.Skew, 0);
            m.Rotate(p.Angle);
            m.Translate(p.X, p.Y);
            return m;
        }

        private static void Show(UIElement e, bool on)
        {
            Visibility v = on ? Visibility.Visible : Visibility.Collapsed;
            if (e.Visibility != v) e.Visibility = v;
        }

        private static void SetRadius(Rectangle r, double radius)
        {
            if (Math.Abs(r.RadiusX - radius) > 0.01) { r.RadiusX = radius; r.RadiusY = radius; }
        }

        private void Apply(Card c, CardPose p, CardPose q1, CardPose q2)
        {
            if (c.Face == null) return;
            if (!p.Visible)
            {
                Show(c.Face, false); Show(c.Veil, false); Show(c.Trail1, false); Show(c.Trail2, false); Show(c.ShadowImg, false);
                return;
            }
            Matrix m = CardMatrix(p, c.W, c.H);
            double r = p.Radius / Math.Max(0.02, p.Scale);
            Show(c.Face, true);
            c.FaceT.Matrix = m;
            SetRadius(c.Face, r);

            bool veil = p.Darken > 0.004;
            Show(c.Veil, veil);
            if (veil)
            {
                c.Veil.Opacity = p.Darken;
                c.VeilT.Matrix = m;
                SetRadius(c.Veil, r);
            }

            Matrix ms = new Matrix(1, 0, 0, 1, -c.ShadowPad * c.ShadowFx, -c.ShadowPad * c.ShadowFy);
            ms.Append(m);
            ms.Translate(0, (10 + 46 * p.Lift) * p.Scale);
            Show(c.ShadowImg, true);
            c.ShadowT.Matrix = ms;
            c.ShadowImg.Opacity = 0.30 + 0.30 * p.Lift;

            double k = Math.Max(0, Math.Min(1, (p.Speed - 1200) / 1800));
            Trail(c, c.Trail1, c.Trail1T, q1, 0.42 * k, r);
            Trail(c, c.Trail2, c.Trail2T, q2, 0.20 * k, r);
        }

        private static void Trail(Card c, Rectangle rect, MatrixTransform mt, CardPose q, double opacity, double radius)
        {
            bool on = opacity > 0.01 && q.Visible;
            Show(rect, on);
            if (!on) return;
            rect.Opacity = opacity;
            mt.Matrix = CardMatrix(q, c.W, c.H);
            SetRadius(rect, radius);
        }

        // ------------------------------------------------------------------ every frame

        private static double Smooth(double v)
        {
            v = v < 0 ? 0 : (v > 1 ? 1 : v);
            return v * v * (3 - 2 * v);
        }

        private void OnRendering(object sender, EventArgs e)
        {
            if (!busy) return;
            RenderingEventArgs re = e as RenderingEventArgs;
            TimeSpan rt = re != null ? re.RenderingTime : clock.Elapsed;
            if (rt == lastRt) return;                                // called twice for one frame
            lastRt = rt;
            try
            {
                if (!onScreen)
                {
                    // the frozen picture has been drawn off screen; now swap it in front of the real one
                    if (--waitFrames > 0) return;
                    W32.SetWindowPos(hwnd, W32.HWND_TOPMOST, 0, 0, pxW, pxH, W32.SWP_NOACTIVATE | W32.SWP_SHOWWINDOW);
                    SetCursor(IntPtr.Zero);
                    onScreen = true;
                    log("overlay on screen after " + clock.ElapsedMilliseconds + " ms");
                }
                if (!haveT0) { t0 = rt; haveT0 = true; }
                t = (rt - t0).TotalSeconds;
                Frame();
            }
            catch (Exception ex)
            {
                log("animation error: " + ex);
                if (real) { Finish(); }
                else { Park("animation error"); }
            }
        }

        private void ShowHand(int fi, double down)
        {
            if (fi != lastFrame) { hand.Source = frames[fi]; lastFrame = fi; }
            handShift.Y = down * handH;
        }

        private void Frame()
        {
            if (pendingVisuals.Count > 0) AddVisuals(pendingVisuals.Dequeue());

            if (cancelling)
            {
                double u = (t - cancelAt) / 0.32;
                u = u < 0 ? 0 : (u > 1 ? 1 : u);
                ShowHand(lastFrame, cancelFrom + (1 - cancelFrom) * u * u * (2.7 * u - 1.7));
                if (t - cancelAt > 0.55) Park("cancelled");
                return;
            }

            if (finishing)
            {
                double u = t - endAt;
                if (real)
                {
                    // stays black until Windows takes over; if it never does, give the screen back
                    if (u > 12) Park("shutdown did not start");
                    return;
                }
                if (u >= 0.3 && !hiding)
                {
                    hiding = true;
                    SetExcluded(true);                               // so the next capture sees through the overlay
                }
                if (u >= 0.45 && !revealed)
                {
                    revealed = true;
                    byte[] f2 = Snap.Screen(0, 0, pxW, pxH);
                    SetExcluded(false);
                    bool good = f2 != null && !Snap.LooksBlank(f2, pxW, pxH, true);
                    if (!good) log("could not photograph the restored desktop, using the first picture");
                    frozen.Source = good ? Snap.Bitmap(f2, pxW, pxH) : fBmp;
                    frozen.Visibility = Visibility.Visible;
                    layer.Visibility = Visibility.Collapsed;
                    hand.Visibility = Visibility.Hidden;
                }
                if (revealed) black.Opacity = 1 - Smooth((u - 0.5) / 0.35);
                if (u >= 0.9) Park("test finished, everything is back");
                return;
            }

            double down;
            int fi = HandClock.Frame(t, waves, out down);
            ShowHand(fi, down);

            if (choreo != null && t >= gatherAt)
            {
                if (frozen.Visibility == Visibility.Visible)
                {
                    frozen.Visibility = Visibility.Hidden;
                    Commit();
                }
                choreo.Evaluate(t, poses);
                choreo.Evaluate(t - 0.004, tr1);
                choreo.Evaluate(t - 0.008, tr2);
                dim.Opacity = choreo.Dim;
                deskBlur.Opacity = choreo.Blur;
                for (int i = 0; i < cards.Count; i++) Apply(cards[i], poses[i], tr1[i], tr2[i]);
            }
            else if (choreo == null && !noCards && t > CardsDeadline)
            {
                GoWithoutCards("window pictures took too long");
            }

            if (waves < 1000)
            {
                fadeAt = HandClock.DropStart(waves) - 0.08;
                black.Opacity = Smooth((t - fadeAt) / FadeLen);
                if (t >= Math.Max(HandClock.End(waves), fadeAt + FadeLen) + 0.04) Finish();
            }
        }

        // ------------------------------------------------------------------ closing, finishing, cancelling

        // The point of no return in a real run: ask every app to close.
        private void Commit()
        {
            if (!real || committed) return;
            committed = true;
            foreach (IntPtr h in everyone) Apps.Close(h);
            if (everyone.Length == 0)
            {
                // the window pictures are still coming: close whatever is open now
                everyone = Apps.List(selfPid);
                foreach (IntPtr h in everyone) Apps.Close(h);
            }
            log("closing " + everyone.Length + " windows");
        }

        private void Finish()
        {
            if (finishing) return;
            finishing = true;
            endAt = t;
            black.Opacity = 1;
            if (real)
            {
                Commit();
                foreach (IntPtr h in everyone)
                {
                    if (Apps.Alive(h)) Apps.Kill(h, selfPid);
                }
                ShutDown("animation finished");
                return;
            }
            RestoreWindows();
        }

        private void ShutDown(string why)
        {
            if (shutdownCalled) return;
            shutdownCalled = true;
            log("shutting down (" + why + ")");
            int rc = -1;
            try { rc = Power.ShutdownNow(); }
            catch (Exception ex) { log("InitiateShutdown failed: " + ex.Message); }
            if (rc == 0) return;
            log("InitiateShutdown returned " + rc + ", using shutdown.exe");
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "shutdown.exe"), "/s /f /t 0");
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                log("shutdown.exe failed too: " + ex.Message);
            }
        }

        private void Watchdog(object state)
        {
            try
            {
                if ((long)state != run || !busy || !real || shutdownCalled) return;
                log("watchdog: the animation took too long, shutting down now");
                ShutDown("watchdog");
            }
            catch (Exception) { }
        }

        public void Escape()
        {
            if (busy) Cancel("Esc");
        }

        private void Cancel(string why)
        {
            if (!busy || cancelling || finishing) return;
            if (real && committed) { log(why + " ignored: apps are already closing"); return; }
            cancelling = true;
            cancelAt = t;
            cancelFrom = handH > 0 ? handShift.Y / handH : 0;
            if (watchdog != null) { watchdog.Dispose(); watchdog = null; }
            if (poll != null) poll.Stop();
            frozen.Source = fBmp;
            frozen.Visibility = Visibility.Visible;
            layer.Visibility = Visibility.Collapsed;
            black.Opacity = 0;
            RestoreWindows();
            log("cancelled with " + why);
        }

        private void RestoreWindows()
        {
            if (minimized.Count == 0) return;
            try
            {
                Apps.Restore(minimized, minimizedMax, foreground);
                log("put back " + minimized.Count + " windows");
            }
            catch (Exception ex) { log("could not put windows back: " + ex.Message); }
            minimized.Clear();
            minimizedMax.Clear();
        }

        private void Park(string why)
        {
            CompositionTarget.Rendering -= OnRendering;
            if (minimized.Count > 0 && !(real && committed)) RestoreWindows();   // never leave windows tucked away
            if (hwnd != IntPtr.Zero)
                W32.SetWindowPos(hwnd, W32.HWND_TOPMOST, parkX, 0, Math.Max(1, pxW), Math.Max(1, pxH), W32.SWP_NOACTIVATE);
            Hotkeys.Unregister(3);
            if (watchdog != null) { watchdog.Dispose(); watchdog = null; }
            if (poll != null) poll.Stop();
            layer.Children.Clear();
            layer.Visibility = Visibility.Visible;
            hand.Visibility = Visibility.Visible;
            cards = new List<Card>();
            pendingVisuals.Clear();
            choreo = null;
            desk.Source = null;
            deskBlur.Source = null;
            frozen.Source = null;
            fBmp = null;
            fPx = null;
            black.Opacity = 0;
            dim.Opacity = 0;
            deskBlur.Opacity = 0;
            busy = false;
            onScreen = false;
            GC.Collect();
            if (why != null) log("done: " + why);
        }
    }
}
