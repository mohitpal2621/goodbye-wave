using System;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GoodbyeWave
{
    // Pixel grabbing and the small amount of image work the overlay needs (all BGRA, 4 bytes per pixel).
    public static class Snap
    {
        private const uint SRCCOPY = 0x00CC0020, CAPTUREBLT = 0x40000000;

        private static IntPtr NewDib(IntPtr dc, int w, int h, out IntPtr bits)
        {
            W32.BITMAPINFOHEADER bi = new W32.BITMAPINFOHEADER();
            bi.biSize = (uint)Marshal.SizeOf(typeof(W32.BITMAPINFOHEADER));
            bi.biWidth = w;
            bi.biHeight = -h;                 // top-down rows
            bi.biPlanes = 1;
            bi.biBitCount = 32;
            return W32.CreateDIBSection(dc, ref bi, 0, out bits, IntPtr.Zero, 0);
        }

        // The screen exactly as it is shown (windows that ask to be left out of captures are left out).
        public static byte[] Screen(int x, int y, int w, int h)
        {
            IntPtr screen = W32.GetDC(IntPtr.Zero);
            IntPtr mem = W32.CreateCompatibleDC(screen);
            IntPtr bits;
            IntPtr dib = NewDib(screen, w, h, out bits);
            byte[] buf = null;
            if (dib != IntPtr.Zero)
            {
                IntPtr old = W32.SelectObject(mem, dib);
                if (W32.BitBlt(mem, 0, 0, w, h, screen, x, y, SRCCOPY | CAPTUREBLT))
                {
                    buf = new byte[w * h * 4];
                    Marshal.Copy(bits, buf, 0, buf.Length);
                }
                W32.SelectObject(mem, old);
                W32.DeleteObject(dib);
            }
            W32.DeleteDC(mem);
            W32.ReleaseDC(IntPtr.Zero, screen);
            return buf;
        }

        // A window's own picture, even the parts other windows cover (PW_RENDERFULLCONTENT).
        public static byte[] Window(IntPtr hwnd, int w, int h)
        {
            IntPtr screen = W32.GetDC(IntPtr.Zero);
            IntPtr mem = W32.CreateCompatibleDC(screen);
            IntPtr bits;
            IntPtr dib = NewDib(screen, w, h, out bits);
            byte[] buf = null;
            if (dib != IntPtr.Zero)
            {
                IntPtr old = W32.SelectObject(mem, dib);
                if (W32.PrintWindow(hwnd, mem, 2))
                {
                    buf = new byte[w * h * 4];
                    Marshal.Copy(bits, buf, 0, buf.Length);
                }
                W32.SelectObject(mem, old);
                W32.DeleteObject(dib);
            }
            W32.DeleteDC(mem);
            W32.ReleaseDC(IntPtr.Zero, screen);
            return buf;
        }

        public static byte[] Crop(byte[] src, int sw, int sh, int x, int y, int w, int h)
        {
            byte[] dst = new byte[w * h * 4];
            for (int row = 0; row < h; row++)
            {
                int sy = y + row;
                if (sy < 0 || sy >= sh) continue;
                int sx0 = Math.Max(0, x), sx1 = Math.Min(sw, x + w);
                if (sx1 <= sx0) continue;
                Buffer.BlockCopy(src, (sy * sw + sx0) * 4, dst, (row * w + (sx0 - x)) * 4, (sx1 - sx0) * 4);
            }
            return dst;
        }

        // True when a capture came back empty: one flat colour, or (for store apps) almost all black.
        public static bool LooksBlank(byte[] px, int w, int h, bool strictBlack)
        {
            int min = 255 * 3, max = 0, black = 0, n = 0;
            for (int gy = 1; gy <= 12; gy++)
            {
                int y = (int)((long)gy * h / 13);
                for (int gx = 1; gx <= 12; gx++)
                {
                    int x = (int)((long)gx * w / 13);
                    int i = (y * w + x) * 4;
                    int s = px[i] + px[i + 1] + px[i + 2];
                    if (s < min) min = s;
                    if (s > max) max = s;
                    if (s < 24) black++;
                    n++;
                }
            }
            if (max - min < 6) return true;
            return strictBlack && black > n * 0.9;
        }

        public static BitmapSource Bitmap(byte[] px, int w, int h)
        {
            BitmapSource b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
            b.Freeze();
            return b;
        }

        // Three box blurs in a row look like a gaussian blur.
        private static void BoxBlur(float[] a, int w, int h, int ch, int r, int passes)
        {
            float[] tmp = new float[a.Length];
            float norm = 1f / (2 * r + 1);
            for (int p = 0; p < passes; p++)
            {
                for (int y = 0; y < h; y++)
                {
                    for (int c = 0; c < ch; c++)
                    {
                        float sum = 0;
                        for (int k = -r; k <= r; k++) sum += a[(y * w + Math.Min(w - 1, Math.Max(0, k))) * ch + c];
                        for (int x = 0; x < w; x++)
                        {
                            tmp[(y * w + x) * ch + c] = sum * norm;
                            int xo = Math.Max(0, x - r), xi = Math.Min(w - 1, x + r + 1);
                            sum += a[(y * w + xi) * ch + c] - a[(y * w + xo) * ch + c];
                        }
                    }
                }
                for (int x = 0; x < w; x++)
                {
                    for (int c = 0; c < ch; c++)
                    {
                        float sum = 0;
                        for (int k = -r; k <= r; k++) sum += tmp[(Math.Min(h - 1, Math.Max(0, k)) * w + x) * ch + c];
                        for (int y = 0; y < h; y++)
                        {
                            a[(y * w + x) * ch + c] = sum * norm;
                            int yo = Math.Max(0, y - r), yi = Math.Min(h - 1, y + r + 1);
                            sum += tmp[(yi * w + x) * ch + c] - tmp[(yo * w + x) * ch + c];
                        }
                    }
                }
            }
        }

        // A quarter-size, softly blurred copy of the desktop for the frosted background.
        public static BitmapSource BlurredQuarter(byte[] px, int w, int h)
        {
            int f = 4, sw = Math.Max(1, w / f), sh = Math.Max(1, h / f);
            float[] a = new float[sw * sh * 3];
            for (int y = 0; y < sh; y++)
            {
                for (int x = 0; x < sw; x++)
                {
                    float b = 0, g = 0, r = 0;
                    for (int dy = 0; dy < f; dy++)
                    {
                        int i = ((y * f + dy) * w + x * f) * 4;
                        for (int dx = 0; dx < f; dx++, i += 4) { b += px[i]; g += px[i + 1]; r += px[i + 2]; }
                    }
                    int o = (y * sw + x) * 3;
                    a[o] = b / (f * f); a[o + 1] = g / (f * f); a[o + 2] = r / (f * f);
                }
            }
            BoxBlur(a, sw, sh, 3, 4, 3);
            byte[] outPx = new byte[sw * sh * 4];
            for (int i = 0, o = 0; i < a.Length; i += 3, o += 4)
            {
                outPx[o] = (byte)Math.Min(255f, a[i] + 0.5f);
                outPx[o + 1] = (byte)Math.Min(255f, a[i + 1] + 0.5f);
                outPx[o + 2] = (byte)Math.Min(255f, a[i + 2] + 0.5f);
                outPx[o + 3] = 255;
            }
            return Bitmap(outPx, sw, sh);
        }

        // A soft drop shadow for a card: a blurred rectangle at a quarter of the card's size, with padding.
        // pad comes back in quarter-size pixels.
        public static BitmapSource Shadow(double wDip, double hDip, out int pad)
        {
            const int f = 4;
            const double sigma = 30.0;
            int ws = Math.Max(1, (int)Math.Round(wDip / f)), hs = Math.Max(1, (int)Math.Round(hDip / f));
            pad = (int)Math.Ceiling(3 * sigma / f) + 2;
            int w = ws + 2 * pad, h = hs + 2 * pad;
            float[] a = new float[w * h];
            for (int y = pad; y < pad + hs; y++)
                for (int x = pad; x < pad + ws; x++) a[y * w + x] = 1f;
            BoxBlur(a, w, h, 1, 7, 3);
            byte[] px = new byte[w * h * 4];
            for (int i = 0; i < a.Length; i++) px[i * 4 + 3] = (byte)Math.Min(255f, a[i] * 255f + 0.5f);
            BitmapSource b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);
            b.Freeze();
            return b;
        }

        // How different two full-screen captures are inside one rectangle (0 = identical). Used to check that a
        // window really left the desktop picture, and that the overlay itself was not captured.
        public static double DifferenceIn(byte[] a, byte[] b, int w, int h, RECT r)
        {
            int x0 = Math.Max(0, r.Left), y0 = Math.Max(0, r.Top), x1 = Math.Min(w, r.Right), y1 = Math.Min(h, r.Bottom);
            if (x1 - x0 < 4 || y1 - y0 < 4) return 0;
            long sum = 0; int n = 0;
            for (int gy = 1; gy < 24; gy++)
            {
                int y = y0 + (int)((long)gy * (y1 - y0) / 24);
                for (int gx = 1; gx < 24; gx++)
                {
                    int x = x0 + (int)((long)gx * (x1 - x0) / 24);
                    int i = (y * w + x) * 4;
                    sum += Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]);
                    n++;
                }
            }
            return n == 0 ? 0 : sum / (3.0 * n);
        }
    }
}
