using System; using System.Drawing; using System.Drawing.Drawing2D; using System.Drawing.Imaging; using System.Drawing.Text; using System.IO;

// Makes Graxify's logo files from brand/logo-violet.png (made by recolor.cs from logo-source.jpg; the 2000 px picture with the rounded card in the middle).
static class Assets
{
    const int CardX = 336, CardY = 336, CardSize = 1332, Radius = 304;
    static Bitmap source;

    static Bitmap Resize(Bitmap image, int size)
    {
        Bitmap result = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(result))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (ImageAttributes wrap = new ImageAttributes()) { wrap.SetWrapMode(WrapMode.TileFlipXY); g.DrawImage(image, new Rectangle(0, 0, size, size), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, wrap); }
        }
        return result;
    }

    // Signed distance from a point to a rounded square centred at c (half size h, corner radius r): negative inside.
    static double Sdf(double x, double y, double c, double h, double r)
    {
        double qx = Math.Abs(x - c) - (h - r), qy = Math.Abs(y - c) - (h - r);
        double ox = Math.Max(qx, 0), oy = Math.Max(qy, 0);
        return Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0) - r;
    }

    // The card, cut out with transparent rounded corners (anti-aliased).
    static Bitmap Card()
    {
        Bitmap card = new Bitmap(CardSize, CardSize, PixelFormat.Format32bppArgb);
        double c = CardSize / 2.0, h = CardSize / 2.0 - 1;
        for (int y = 0; y < CardSize; y++)
            for (int x = 0; x < CardSize; x++)
            {
                double d = Sdf(x + 0.5, y + 0.5, c, h, Radius);
                int alpha = (int)Math.Round(255 * Math.Max(0, Math.Min(1, 0.5 - d)));
                Color p = source.GetPixel(CardX + x, CardY + y);
                card.SetPixel(x, y, Color.FromArgb(alpha, p));
            }
        return card;
    }

    // For Android's adaptive icon: the inside of the card (no border), fading out at the edges, smaller so the
    // launcher's mask (circle, squircle…) never cuts the letter.
    static Bitmap Foreground(int size)
    {
        const int inset = 46;
        int inner = CardSize - 2 * inset;
        Bitmap inside = new Bitmap(inner, inner, PixelFormat.Format32bppArgb);
        double c = inner / 2.0, h = inner / 2.0, feather = 70;
        for (int y = 0; y < inner; y++)
            for (int x = 0; x < inner; x++)
            {
                double d = Sdf(x + 0.5, y + 0.5, c, h - feather, Radius - inset);
                double a = Math.Max(0, Math.Min(1, -d / feather + 1));
                Color p = source.GetPixel(CardX + inset + x, CardY + inset + y);
                inside.SetPixel(x, y, Color.FromArgb((int)Math.Round(255 * a * a * (3 - 2 * a)), p));
            }
        Bitmap result = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(result))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            int drawn = (int)Math.Round(size * 0.66);
            g.DrawImage(inside, new Rectangle((size - drawn) / 2, (size - drawn) / 2, drawn, drawn));
        }
        inside.Dispose();
        return result;
    }

    // The picture shown when a link to graxify.my.id is shared (1200 x 630).
    static void Social(Bitmap card, string path)
    {
        using (Bitmap image = new Bitmap(1200, 630, PixelFormat.Format32bppArgb))
        using (Graphics g = Graphics.FromImage(image))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(ColorTranslator.FromHtml("#0D0A1A"));
            using (GraphicsPath glow = new GraphicsPath())
            {
                glow.AddEllipse(-120, -260, 900, 900);
                using (PathGradientBrush brush = new PathGradientBrush(glow) { CenterColor = Color.FromArgb(80, 120, 70, 220), SurroundColors = new[] { Color.FromArgb(0, 13, 10, 26) } })
                    g.FillPath(brush, glow);
            }
            g.DrawImage(card, new Rectangle(110, 145, 340, 340));
            using (Font title = new Font("Segoe UI Semibold", 92, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font line = new Font("Segoe UI", 36, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font small = new Font("Segoe UI Semibold", 22, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                g.DrawString("Graxify", title, new SolidBrush(ColorTranslator.FromHtml("#F8F7FC")), 505, 175);
                g.DrawString("Tune in, zone out.", line, new SolidBrush(ColorTranslator.FromHtml("#DCCBFB")), 512, 300);
                g.DrawString("FREE MUSIC PLAYER  ·  WINDOWS  ·  ANDROID  ·  LINUX", small, new SolidBrush(ColorTranslator.FromHtml("#A39CC0")), 514, 380);
            }
            image.Save(path, ImageFormat.Png);
        }
    }

    static void Save(Bitmap image, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        image.Save(path, ImageFormat.Png);
        Console.WriteLine(path + " " + image.Width);
    }

    static void Main(string[] args)
    {
        string root = args[0];
        source = new Bitmap(Path.Combine(root, @"brand\logo-violet.png"));
        Bitmap card = Card();
        using (Bitmap master = Resize(card, 1024)) Save(master, Path.Combine(root, @"brand\logo.png"));
        using (Bitmap site = Resize(card, 512)) Save(site, Path.Combine(root, @"docs\icon.png"));
        using (Bitmap touch = Resize(card, 180)) Save(touch, Path.Combine(root, @"docs\apple-touch-icon.png"));
        Social(card, Path.Combine(root, @"docs\og.png"));
        foreach (int size in new[] { 16, 24, 32, 48, 64, 128, 256, 512 })
            using (Bitmap icon = Resize(card, size))
                Save(icon, Path.Combine(root, String.Format(@"linux\data\icons\hicolor\{0}x{0}\apps\io.github.feignaine.Graxify.png", size)));
        string[] names = { "mdpi", "hdpi", "xhdpi", "xxhdpi", "xxxhdpi" };
        int[] sizes = { 108, 162, 216, 324, 432 };
        for (int i = 0; i < names.Length; i++)
            using (Bitmap fg = Foreground(sizes[i]))
                Save(fg, Path.Combine(root, @"android\app\src\main\res\mipmap-" + names[i] + @"\ic_launcher_foreground.png"));
        Console.WriteLine("card centre colour " + ColorTranslator.ToHtml(source.GetPixel(CardX + 120, CardY + CardSize / 2)) + " / " + ColorTranslator.ToHtml(source.GetPixel(CardX + CardSize / 2, CardY + CardSize - 120)));
    }
}
