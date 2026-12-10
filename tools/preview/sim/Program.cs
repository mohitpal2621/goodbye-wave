using System;
using System.Globalization;
using System.IO;
using System.Text;
using GoodbyeWave;

// Runs the choreography for a scenario and writes everything the renderer needs, per frame, as CSV.
// args: W H fps deckBottom gatherStart seed outfile x,y,w,h;x,y,w,h;...
class Program
{
    static void Main(string[] args)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        double W = double.Parse(args[0], ci), H = double.Parse(args[1], ci), fps = double.Parse(args[2], ci);
        double deckBottom = double.Parse(args[3], ci), gatherStart = double.Parse(args[4], ci);
        int seed = int.Parse(args[5], ci);
        string outFile = args[6];
        string[] parts = args[7].Split(';');
        double[] rects = new double[parts.Length * 4];
        for (int i = 0; i < parts.Length; i++)
        {
            string[] v = parts[i].Split(',');
            for (int k = 0; k < 4; k++) rects[4 * i + k] = double.Parse(v[k], ci);
        }
        double[] radii = new double[rects.Length / 4];
        for (int i = 0; i < radii.Length; i++) radii[i] = 8.0;
        Choreo c = new Choreo(W, H, rects, radii, deckBottom, HandClock.LoopStart, HandClock.LoopTime, gatherStart, seed);
        int waves = HandClock.WavesFor(c.LastFlick, 2);
        double fadeStart = HandClock.DropStart(waves) - 0.08, fadeLen = 0.6;
        double end = Math.Max(HandClock.End(waves), fadeStart + fadeLen) + 0.25;
        CardPose[] poses = new CardPose[c.Count];
        CardPose[] trail1 = new CardPose[c.Count];
        CardPose[] trail2 = new CardPose[c.Count];
        StringBuilder sb = new StringBuilder();
        sb.AppendLine(string.Format(ci, "#meta,{0},{1:F3},{2:F3},{3:F3},{4},{5:F3},{6:F3}", c.Count, c.Settled, c.LastFlick, c.LastGone, waves, fadeStart, end));
        int frames = (int)Math.Ceiling(end * fps);
        for (int f = 0; f <= frames; f++)
        {
            double t = f / fps;
            double down;
            int hf = HandClock.Frame(t, waves, out down);
            c.Evaluate(t - 0.008, trail2);
            c.Evaluate(t - 0.004, trail1);
            c.Evaluate(t, poses);
            double fade = Math.Max(0, Math.Min(1, (t - fadeStart) / fadeLen));
            fade = fade * fade * (3 - 2 * fade);
            sb.AppendLine(string.Format(ci, "F,{0},{1:F4},{2},{3:F4},{4:F4},{5:F4},{6:F4}", f, t, hf, down, c.Dim, c.Blur, fade));
            for (int i = 0; i < c.Count; i++)
            {
                CardPose q1 = trail1[i], q2 = trail2[i];
                sb.AppendLine(string.Format(ci, "T,{0},{1:F3},{2:F3},{3:F5},{4:F3},{5:F3},{6},{7:F3},{8:F3},{9:F5},{10:F3},{11:F3},{12}",
                    i, q1.X, q1.Y, q1.Scale, q1.Angle, q1.Skew, q1.Visible ? 1 : 0, q2.X, q2.Y, q2.Scale, q2.Angle, q2.Skew, q2.Visible ? 1 : 0));
                CardPose p = poses[i];
                sb.AppendLine(string.Format(ci, "C,{0},{1:F3},{2:F3},{3:F5},{4:F3},{5:F3},{6:F4},{7:F4},{8:F3},{9},{10:F1}",
                    i, p.X, p.Y, p.Scale, p.Angle, p.Skew, p.Lift, p.Darken, p.Radius, p.Visible ? 1 : 0, p.Speed));
            }
        }
        File.WriteAllText(outFile, sb.ToString());
        Console.WriteLine(string.Format(ci, "cards {0}, settled {1:F2}s, last flick {2:F2}s, last gone {3:F2}s, waves {4}, end {5:F2}s, frames {6}",
            c.Count, c.Settled, c.LastFlick, c.LastGone, waves, end, frames));
        for (int i = 0; i < c.Count; i++) Console.WriteLine(string.Format(ci, "  card {0}: flick {1:F2}s dir {2}", i, c.FlickTime(i), c.FlickDirection(i)));
    }
}
