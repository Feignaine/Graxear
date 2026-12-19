using System; using System.Drawing; using System.Drawing.Drawing2D; using System.Drawing.Imaging; using System.IO;

// Repaints the Graxify "S" from logo-source.jpg in the violet look: near-black card, purple → pink on top,
// violet → blue → cyan underneath, thin violet-blue edge. Writes logo-violet.png (same 2000 px layout).
static class Recolor
{
    const int CardX = 336, CardY = 336, CardSize = 1332, Radius = 304;
    const double L0 = 254, L1 = 1074; // where the letter sits inside the card

    static double[] Hex(string h) { Color c = ColorTranslator.FromHtml(h); return new double[] { c.R, c.G, c.B }; }
    static double[] Mix(double[] a, double[] b, double t) { return new double[] { a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t }; }
    static double Clamp(double v) { return Math.Max(0, Math.Min(1, v)); }
    static double Smooth(double a, double b, double x) { double t = Clamp((x - a) / (b - a)); return t * t * (3 - 2 * t); }

    static double[] Stops(double u, string[] colours, double[] at)
    {
        if (u <= at[0]) return Hex(colours[0]);
        for (int i = 1; i < at.Length; i++)
            if (u <= at[i]) return Mix(Hex(colours[i - 1]), Hex(colours[i]), Smooth(at[i - 1], at[i], u));
        return Hex(colours[colours.Length - 1]);
    }

    static double[] Letter(double u, double v)
    {
        double[] top = Stops(u, new[] { "#A65AF8", "#9B50E4", "#F0B6FA" }, new[] { 0.0, 0.55, 1.0 });
        double[] bottom = Stops(u, new[] { "#A672FC", "#6F7FFD", "#A8F2F8" }, new[] { 0.05, 0.5, 1.0 });
        return Mix(top, bottom, Smooth(0.3, 0.75, v));
    }

    static double Sdf(double x, double y, double c, double h, double r)
    {
        double qx = Math.Abs(x - c) - (h - r), qy = Math.Abs(y - c) - (h - r);
        double ox = Math.Max(qx, 0), oy = Math.Max(qy, 0);
        return Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0) - r;
    }

    static byte[] Pixels(Bitmap b) { BitmapData d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb); byte[] p = new byte[d.Stride * b.Height]; System.Runtime.InteropServices.Marshal.Copy(d.Scan0, p, 0, p.Length); b.UnlockBits(d); return p; }

    static void Main(string[] args)
    {
        Bitmap src = new Bitmap(args[0]);
        int W = src.Width;
        byte[] s = Pixels(src);
        // Letter mask (the old letter is bright, the card and its glow are dark).
        float[] mask = new float[CardSize * CardSize];
        for (int y = 0; y < CardSize; y++)
            for (int x = 0; x < CardSize; x++)
            {
                int i = ((CardY + y) * W + CardX + x) * 4;
                double m = Math.Max(s[i], Math.Max(s[i + 1], s[i + 2])) / 255.0;
                mask[y * CardSize + x] = (float)Smooth(0.42, 0.62, m);
            }
        // Soft glow: the mask, shrunk and blown up again.
        Bitmap small = new Bitmap(CardSize / 12, CardSize / 12, PixelFormat.Format32bppArgb);
        for (int y = 0; y < small.Height; y++)
            for (int x = 0; x < small.Width; x++)
            {
                double sum = 0; for (int yy = 0; yy < 12; yy++) for (int xx = 0; xx < 12; xx++) sum += mask[(y * 12 + yy) * CardSize + x * 12 + xx];
                int a = (int)(255 * sum / 144); small.SetPixel(x, y, Color.FromArgb(a, a, a));
            }
        Bitmap glow = new Bitmap(CardSize, CardSize, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(glow)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(small, new Rectangle(-30, -30, CardSize + 60, CardSize + 60)); }
        byte[] gl = Pixels(glow);

        Bitmap result = new Bitmap(W, src.Height, PixelFormat.Format32bppArgb);
        BitmapData rd = result.LockBits(new Rectangle(0, 0, W, src.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        byte[] r = new byte[rd.Stride * src.Height];
        double[] page = Hex("#0D0A1A"), cardTop = Hex("#14111F"), cardBottom = Hex("#0E0C17");
        double c = CardSize / 2.0, h = CardSize / 2.0 - 1;
        for (int y = 0; y < src.Height; y++)
            for (int x = 0; x < W; x++)
            {
                double[] col = page;
                int cx = x - CardX, cy = y - CardY;
                if (cx >= 0 && cy >= 0 && cx < CardSize && cy < CardSize)
                {
                    double v = (double)cy / CardSize;
                    col = Mix(cardTop, cardBottom, v);
                    double lu = (cx - L0) / (L1 - L0), lv = (cy - L0) / (L1 - L0);
                    double[] letter = Letter(Clamp(lu), Clamp(lv));
                    double halo = gl[(cy * CardSize + cx) * 4 + 1] / 255.0 * 0.22;
                    col = Mix(col, Mix(letter, Hex("#7A50D8"), 0.35), halo);
                    // The thin edge, violet at the top left turning blue at the bottom right.
                    double d = Sdf(cx + 0.5, cy + 0.5, c, h, Radius);
                    double edge = Clamp(1 - Math.Abs(d + 6) / 5.0);
                    double[] edgeColour = Mix(Hex("#7457C4"), Hex("#5C74C8"), Clamp((cx + cy) / (2.0 * CardSize)));
                    col = Mix(col, edgeColour, edge * 0.75);
                    col = Mix(col, letter, mask[cy * CardSize + cx]);
                    if (d > 0) col = page;
                }
                int i = (y * W + x) * 4;
                r[i] = (byte)Math.Round(col[2]); r[i + 1] = (byte)Math.Round(col[1]); r[i + 2] = (byte)Math.Round(col[0]); r[i + 3] = 255;
            }
        System.Runtime.InteropServices.Marshal.Copy(r, 0, rd.Scan0, r.Length);
        result.UnlockBits(rd);
        result.Save(args[1], ImageFormat.Png);
    }
}
