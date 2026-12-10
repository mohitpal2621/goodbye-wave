using System;

namespace GoodbyeWave
{
    public struct CardPose
    {
        public double X;        // card centre on screen
        public double Y;
        public double Scale;    // 1 = the window's own size
        public double Angle;    // degrees, clockwise
        public double Skew;     // degrees, lean from speed
        public double Lift;     // 0 resting .. 1 high in the air (drives the shadow)
        public double Darken;   // 0..1 shade for cards deeper in the deck
        public double Radius;   // corner radius as seen on screen
        public double Speed;    // how fast it is moving, in px/s of a 2560-wide screen (drives the motion trail)
        public bool Visible;
    }

    // The hand's own timeline: rise, open, wave loops, close, drop. Shared by the preview and the overlay.
    public static class HandClock
    {
        public const double Rise = 0.42;
        public const double Drop = 0.38;
        public const double Fps = 45.0;
        public const int OpenFrames = 15;
        public const int LoopFrames = 30;
        public const int CloseFrames = 16;

        public static double OpenTime { get { return OpenFrames / Fps; } }
        public static double LoopTime { get { return LoopFrames / Fps; } }
        public static double CloseTime { get { return CloseFrames / Fps; } }
        public static double LoopStart { get { return Rise + OpenFrames / Fps; } }

        public static double CloseStart(int waves) { return LoopStart + waves * LoopTime; }
        public static double DropStart(int waves) { return CloseStart(waves) + CloseTime; }
        public static double End(int waves) { return DropStart(waves) + Drop; }

        private static double Clamp01(double v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }
        private static double BackOut(double x) { const double s = 1.7; x = Clamp01(x) - 1; return 1 + x * x * ((s + 1) * x + s); }
        private static double BackIn(double x) { const double s = 1.7; x = Clamp01(x); return x * x * ((s + 1) * x - s); }

        // Which frame to show at time t, and how far the arm is pushed below its docked spot
        // (0 = docked, 1 = fully below the screen edge, a little below 0 while overshooting on the way up).
        public static int Frame(double t, int waves, out double down)
        {
            double closeStart = CloseStart(waves);
            double dropStart = DropStart(waves);
            down = 0;
            if (t < Rise)
            {
                down = 1 - BackOut(t / Rise);
                return 0;
            }
            if (t < LoopStart) return Math.Min((int)Math.Floor((t - Rise) * Fps), OpenFrames - 1);
            if (t < closeStart) return OpenFrames + ((int)Math.Floor((t - LoopStart) * Fps)) % LoopFrames;
            if (t < dropStart) return OpenFrames + LoopFrames + Math.Min((int)Math.Floor((t - closeStart) * Fps), CloseFrames - 1);
            down = BackIn((t - dropStart) / Drop);
            return OpenFrames + LoopFrames + CloseFrames - 1;
        }

        // Fewest full waves that leave time for the last flick and a short follow-through.
        public static int WavesFor(double lastFlick, int minWaves)
        {
            int w = (int)Math.Ceiling((lastFlick + 0.18 - LoopStart) / LoopTime);
            return Math.Max(minWaves, w);
        }
    }

    // Plans and evaluates "the windows gather into a deck, then the hand brushes them off one by one".
    // Every value is a closed-form function of time, so it is frame-rate independent and repeatable:
    // the same numbers drive the preview and the real overlay.
    public sealed class Choreo
    {
        public readonly int Count;
        public readonly double GatherStart;
        public readonly double Settled;
        public readonly double LastFlick;
        public readonly double LastGone;

        public double Dim;     // 0..1 darkening of the desktop behind the cards
        public double Blur;    // 0..1 how far the desktop has blurred

        private readonly double W, H, ux, uy, baseY;
        private readonly double[] x0, y0, w0, h0;          // where each window was (centre, size)
        private readonly double[] tg;                      // when it starts gliding to the deck
        private readonly double[] ts, jx, ta;              // its size, nudge and tilt in the deck
        private readonly double[] tf;                      // when the hand brushes it off
        private readonly int[] dir;                        // +1 right, -1 left
        private readonly double[] vx, vy, wa;              // launch speed (px/s) and spin (deg/s)
        private readonly double[] gone;
        private readonly double[] r0;                      // each window's corner radius at rest
        private readonly double gravity;

        private const double Zeta = 0.74;                  // spring damping: a soft, small overshoot
        private const double Omega = 12.5;                 // spring speed (rad/s): settles in about half a second
        private const double LiftTime = 0.11;              // a card lifts off the screen before it travels
        private const double Anticipation = 0.09;          // the fingers catch the card's edge before the flick
        private const double Drag = 0.35;                  // air drag on flying cards
        private const double SpinDrag = 0.2;
        private const double LevelScale = 0.035;           // each card deeper in the deck is 3.5% smaller,
        private const double LevelRise = 30.0;             // sits 30 px higher (so it peeks out above),
        private const double LevelShade = 0.075;           // and is a little darker
        private const double MaxLevel = 5.0;               // cards deeper than this hide behind the fifth

        // rects: x, y, width, height of each window, back-most first, in the same units as the screen size.
        // deckBottom: where the bottom edge of the top card rests (just under the fingertips).
        // loopStart / tLoop: when the hand starts waving and how long one full wave takes,
        // so every flick lands mid-swing, in the direction the hand is moving.
        public Choreo(double screenW, double screenH, double[] rects, double[] cornerRadii, double deckBottom,
                      double loopStart, double tLoop, double gatherStart, int seed)
        {
            W = screenW;
            H = screenH;
            ux = W / 2560.0;
            uy = H / 1440.0;
            baseY = deckBottom;
            r0 = new double[rects.Length / 4];
            for (int i = 0; i < r0.Length; i++) r0[i] = cornerRadii != null && i < cornerRadii.Length ? cornerRadii[i] : 0.0;
            gravity = 3600.0 * uy;
            Count = rects.Length / 4;
            int n = Count;
            GatherStart = gatherStart;

            x0 = new double[n]; y0 = new double[n]; w0 = new double[n]; h0 = new double[n];
            tg = new double[n]; ts = new double[n]; jx = new double[n]; ta = new double[n];
            tf = new double[n]; dir = new int[n]; vx = new double[n]; vy = new double[n]; wa = new double[n];
            gone = new double[n];

            Random rnd = new Random(seed);
            double maxW = 0.36 * W, maxH = 0.38 * H;
            for (int i = 0; i < n; i++)
            {
                w0[i] = Math.Max(1.0, rects[4 * i + 2]);
                h0[i] = Math.Max(1.0, rects[4 * i + 3]);
                x0[i] = rects[4 * i] + w0[i] / 2.0;
                y0[i] = rects[4 * i + 1] + h0[i] / 2.0;
                ts[i] = Math.Min(1.0, Math.Min(maxW / w0[i], maxH / h0[i]));
                jx[i] = (rnd.NextDouble() - 0.5) * 0.02 * W;
                ta[i] = (rnd.NextDouble() - 0.5) * 5.0;
            }
            if (n > 0)
            {
                jx[n - 1] *= 0.3;      // the top card sits neatly
                ta[n - 1] *= 0.3;
            }

            // back windows set off first so the front ones land on top
            double stagger = n > 1 ? Math.Min(0.06, 0.6 / (n - 1)) : 0.0;
            for (int i = 0; i < n; i++) tg[i] = gatherStart + i * stagger;
            Settled = (n > 0 ? tg[n - 1] : gatherStart) + 0.62;

            // flicks land mid-swing, alternating right and left with the hand, top card first
            double half = tLoop / 2.0;
            double firstMid = loopStart + tLoop / 4.0;
            int kFirst = (int)Math.Ceiling((Settled + Anticipation - firstMid) / half);
            if (kFirst < 0) kFirst = 0;
            int perSwing = Math.Max(1, (int)Math.Ceiling(n / 8.0));
            double lastFlick = gatherStart, lastGone = gatherStart;
            for (int j = 0; j < n; j++)
            {
                int i = n - 1 - j;
                int k = kFirst + j / perSwing;
                tf[i] = firstMid + k * half + (j % perSwing) * 0.06;
                dir[i] = (k % 2 == 0) ? 1 : -1;
                vx[i] = dir[i] * (3000.0 + 500.0 * rnd.NextDouble()) * ux;
                vy[i] = -(300.0 + 300.0 * rnd.NextDouble()) * uy;
                wa[i] = -dir[i] * (90.0 + 60.0 * rnd.NextDouble());
                if (tf[i] > lastFlick) lastFlick = tf[i];
            }
            LastFlick = lastFlick;
            for (int i = 0; i < n; i++)
            {
                gone[i] = FindGone(i);
                if (gone[i] > lastGone) lastGone = gone[i];
            }
            LastGone = lastGone;
        }

        public double FlickTime(int i) { return tf[i]; }
        public int FlickDirection(int i) { return dir[i]; }

        private static double Clamp01(double v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }
        private static double Clamp(double v, double lo, double hi) { return v < lo ? lo : (v > hi ? hi : v); }
        private static double Smooth(double v) { v = Clamp01(v); return v * v * (3.0 - 2.0 * v); }
        private static double Lerp(double a, double b, double t) { return a + (b - a) * t; }

        // damped spring, 0 -> 1, and its rate of change
        private static double Spring(double t)
        {
            if (t <= 0) return 0;
            double wd = Omega * Math.Sqrt(1 - Zeta * Zeta);
            double e = Math.Exp(-Zeta * Omega * t);
            return 1 - e * (Math.Cos(wd * t) + (Zeta * Omega / wd) * Math.Sin(wd * t));
        }

        private static double SpringRate(double t)
        {
            if (t <= 0) return 0;
            double r = Math.Sqrt(1 - Zeta * Zeta);
            return (Omega / r) * Math.Exp(-Zeta * Omega * t) * Math.Sin(Omega * r * t);
        }

        // How deep card i sits in the deck at time t: it rises one level each time a card above it is flicked.
        private double Level(int i, double t)
        {
            double level = Count - 1 - i;
            for (int j = i + 1; j < Count; j++) level -= Spring(t - tf[j]);
            return level;
        }

        private void DeckPose(int i, double level, ref CardPose p)
        {
            double l = Math.Max(0.0, level);
            double lc = Math.Min(l, MaxLevel);
            double q = 1.0 - LevelScale * lc;
            double hs = h0[i] * ts[i];
            p.Scale = ts[i] * q;
            p.X = W / 2.0 + jx[i];
            p.Y = baseY - hs / 2.0 - LevelRise * uy * lc;
            p.Angle = ta[i];
            p.Darken = LevelShade * lc;
            p.Lift = 0.22;
            p.Skew = 0;
        }

        private void GatherPose(int i, double t, ref CardPose p)
        {
            CardPose d = new CardPose();
            DeckPose(i, Level(i, t), ref d);
            double u = t - tg[i];
            double lift = Smooth(u / LiftTime);
            double s = Spring(u - LiftTime * 0.55);
            double hop = Math.Sin(Math.PI * Clamp01((u - LiftTime * 0.55) / 0.42));
            p.X = Lerp(x0[i], d.X, s);
            p.Y = Lerp(y0[i], d.Y, s) - 0.025 * H * hop;
            p.Scale = Lerp(1.0, d.Scale, s) * (1.0 + 0.03 * lift * (1.0 - Clamp01(s)) + 0.02 * hop);
            p.Angle = Lerp(0.0, d.Angle, s);
            p.Darken = Lerp(0.0, d.Darken, Clamp01(s));
            p.Lift = Math.Max(lift * (1.0 - Clamp01(s)) * 0.9, d.Lift * Clamp01(s)) + 0.45 * hop;
            p.Radius = Lerp(r0[i], 14.0 * ux, Clamp01(s));
            double rate = SpringRate(u - LiftTime * 0.55);
            double gx = (d.X - x0[i]) * rate, gy = (d.Y - y0[i]) * rate;
            p.Speed = Math.Sqrt(gx * gx + gy * gy) / ux;
            p.Skew = Clamp(gx * 0.0012 / ux, -4.0, 4.0);
        }

        // the moment of the flick: the fingers have dragged the card's lower edge along with the swing
        private void LaunchPose(int i, out CardPose p)
        {
            p = new CardPose();
            DeckPose(i, 0, ref p);
            p.X += dir[i] * 10.0 * ux;
            p.Angle -= dir[i] * 2.5;
        }

        private void FlightPose(int i, double tau, ref CardPose p)
        {
            CardPose s;
            LaunchPose(i, out s);
            double e = Math.Exp(-Drag * tau);
            double f = (1 - e) / Drag;
            p.X = s.X + vx[i] * f;
            p.Y = s.Y + (vy[i] - gravity / Drag) * f + (gravity / Drag) * tau;   // gravity pulls down the screen
            p.Angle = s.Angle + wa[i] * (1 - Math.Exp(-SpinDrag * tau)) / SpinDrag;
            p.Scale = s.Scale * (1.0 + 0.04 * (1 - Math.Exp(-tau / 0.07)));
            p.Lift = 0.55 + 0.45 * Clamp01(tau / 0.15);
            p.Darken = 0;
            p.Radius = 14.0 * ux;
            double sx = vx[i] * e, sy = gravity / Drag + (vy[i] - gravity / Drag) * e;
            p.Speed = Math.Sqrt(sx * sx + sy * sy) / ux;
            p.Skew = Clamp(sx * 0.0011 / ux, -5.0, 5.0);
        }

        private double Reach(int i)
        {
            return 0.5 * Math.Sqrt(w0[i] * w0[i] + h0[i] * h0[i]) * ts[i] * 1.1;
        }

        private double FindGone(int i)
        {
            double r = Reach(i);
            CardPose p = new CardPose();
            for (double tau = 0; tau < 8.0; tau += 1.0 / 240.0)
            {
                FlightPose(i, tau, ref p);
                if (p.X - r > W || p.X + r < 0 || p.Y - r > H) return tf[i] + tau;
            }
            return tf[i] + 8.0;
        }

        // Fills poses (one per card, back-most first) for time t.
        public void Evaluate(double t, CardPose[] poses)
        {
            double fade = Smooth((t - GatherStart) / 0.75);
            Dim = 0.34 * fade;
            Blur = fade;

            for (int i = 0; i < Count; i++)
            {
                CardPose p = new CardPose();
                p.Visible = true;
                if (t < tg[i])
                {
                    p.X = x0[i]; p.Y = y0[i]; p.Scale = 1.0; p.Radius = r0[i];
                }
                else if (t < tf[i] - Anticipation)
                {
                    GatherPose(i, t, ref p);
                }
                else if (t < tf[i])
                {
                    GatherPose(i, t, ref p);
                    double a = Smooth((t - (tf[i] - Anticipation)) / Anticipation);
                    p.X += dir[i] * 10.0 * ux * a;
                    p.Angle -= dir[i] * 2.5 * a;
                    p.Lift += 0.25 * a;
                    p.Radius = 14.0 * ux;
                }
                else if (t < gone[i])
                {
                    FlightPose(i, t - tf[i], ref p);
                }
                else
                {
                    p.Visible = false;
                }
                poses[i] = p;
            }
        }
    }
}
