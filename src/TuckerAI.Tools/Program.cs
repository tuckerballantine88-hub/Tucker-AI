using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace TuckerAI.Tools;

/// <summary>
/// Generates all original brand assets at build time:
///   app.ico / app.png  - red square, white "T" (Exo 2, same typeface as the app branding)
///   splash.bmp         - installer wizard image (24-bit BMP, as Inno Setup requires)
///   *.wav              - original synthesized interface sounds (no copyrighted audio)
/// </summary>
public static class IconGen
{
    // Sizes the shell, taskbar, desktop shortcut and installer can ask for.
    private static readonly int[] IconSizes = { 256, 48, 32, 16 };

    public static void Generate(string assetsDir)
    {
        Directory.CreateDirectory(assetsDir);

        var fontPath = Path.Combine(assetsDir, "Fonts", "Exo2.ttf");
        if (!File.Exists(fontPath)) throw new FileNotFoundException($"Brand font missing: {fontPath}");

        // A PrivateFontCollection is empty until the font file is actually added.
        using var fonts = new PrivateFontCollection();
        fonts.AddFontFile(fontPath);
        if (fonts.Families.Length == 0) throw new InvalidOperationException($"Could not load brand font: {fontPath}");
        var family = fonts.Families[0];

        // One .ico holding every size: 256 is PNG-compressed (Vista+), the smaller
        // entries are classic 32-bit DIBs so every Windows surface accepts the file.
        var entries = new List<(int Size, byte[] Bytes)>();
        foreach (var size in IconSizes)
        {
            using var bmp = Draw(size, family);
            bmp.Save(Path.Combine(assetsDir, size == 256 ? "app.png" : $"app-{size}.png"), ImageFormat.Png);
            if (size == 256)
            {
                using var ms = new MemoryStream();
                bmp.Save(ms, ImageFormat.Png);
                entries.Add((size, ms.ToArray()));
            }
            else
            {
                entries.Add((size, Dib(bmp)));
            }
        }
        WriteIco(entries, Path.Combine(assetsDir, "app.ico"));

        // Installer wizard image: Inno Setup wants a 24-bit bitmap.
        using (var splash = DrawSplash(family, 164, 314))
        using (var bmp24 = splash.Clone(new Rectangle(0, 0, splash.Width, splash.Height), PixelFormat.Format24bppRgb))
            bmp24.Save(Path.Combine(assetsDir, "splash.bmp"), ImageFormat.Bmp);

        AudioGen.Generate(assetsDir);
    }

    private static Bitmap Draw(int size, FontFamily family)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        // Deep red gradient square with rounded corners (r = 22% of size).
        float r = size * 0.22f;
        using var path = RoundedRect(1, 1, size - 3, size - 3, r);
        using var grad = new LinearGradientBrush(
            new Rectangle(0, 0, size, size),
            Color.FromArgb(255, 196, 30, 48),   // bright red top-left
            Color.FromArgb(255, 110, 11, 24),   // deep red bottom-right
            45f);
        g.FillPath(grad, path);
        // subtle glossy highlight
        using var gloss = new LinearGradientBrush(
            new Rectangle(0, 0, size, size / 2),
            Color.FromArgb(70, 255, 255, 255),
            Color.FromArgb(0, 255, 255, 255), 90f);
        g.FillPath(gloss, path);

        // The white "T" in Exo 2 - the same typographic identity used across the app.
        float emSize = size * 0.72f;
        using var font = new Font(family, emSize, FontStyle.Bold, GraphicsUnit.Pixel);
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString("T", font, Brushes.White, new RectangleF(0, -size * 0.02f, size, size), sf);
        return bmp;
    }

    private static Bitmap DrawSplash(FontFamily family, int w, int h)
    {
        var bmp = new Bitmap(w, h);
        using var g = Graphics.FromImage(bmp);
        using var grad = new LinearGradientBrush(
            new Rectangle(0, 0, w, h),
            Color.FromArgb(255, 20, 22, 26),
            Color.FromArgb(255, 8, 9, 12), 90f);
        g.FillRectangle(grad, 0, 0, w, h);
        int iconSize = Math.Max(16, Math.Min(w, h) / 2);
        using var icon = Draw(iconSize, family);
        g.DrawImage(icon, w / 2 - iconSize / 2, h / 4, iconSize, iconSize);
        using var font = new Font(family, 22, FontStyle.Bold, GraphicsUnit.Pixel);
        var sf = new StringFormat { Alignment = StringAlignment.Center };
        g.DrawString("TUCKER AI", font, Brushes.White, new RectangleF(0, h * 0.68f, w, 40), sf);
        return bmp;
    }

    private static GraphicsPath RoundedRect(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        p.AddArc(x, y, 2 * r, 2 * r, 180, 90);
        p.AddArc(x + w - 2 * r, y, 2 * r, 2 * r, 270, 90);
        p.AddArc(x + w - 2 * r, y + h - 2 * r, 2 * r, 2 * r, 0, 90);
        p.AddArc(x, y + h - 2 * r, 2 * r, 2 * r, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>Classic icon image: BITMAPINFOHEADER + bottom-up BGRA pixels + AND mask.</summary>
    private static byte[] Dib(Bitmap source)
    {
        int w = source.Width, h = source.Height;
        int xorSize = w * h * 4;
        int andStride = (w + 31) / 32 * 4;      // 1 bit per pixel, rows padded to 4 bytes
        int andSize = andStride * h;

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        bw.Write(40);                    // header size
        bw.Write(w);                     // width
        bw.Write(h * 2);                 // height: colour image + mask
        bw.Write((short)1);             // planes
        bw.Write((short)32);            // bits per pixel
        bw.Write(0);                     // BI_RGB
        bw.Write(xorSize + andSize);    // image size
        bw.Write(0);                     // x pixels per metre
        bw.Write(0);                     // y pixels per metre
        bw.Write(0);                     // colours used
        bw.Write(0);                     // important colours

        var pixels = new byte[xorSize];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var c = source.GetPixel(x, y);
                int i = ((h - 1 - y) * w + x) * 4;   // icons store rows bottom-up
                pixels[i] = c.B;
                pixels[i + 1] = c.G;
                pixels[i + 2] = c.R;
                pixels[i + 3] = c.A;
            }
        bw.Write(pixels);
        bw.Write(new byte[andSize]);     // mask all zero: nothing transparent
        bw.Flush();
        return ms.ToArray();
    }

    private static void WriteIco(List<(int Size, byte[] Bytes)> entries, string path)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        bw.Write((ushort)0);                       // reserved
        bw.Write((ushort)1);                       // type: icon
        bw.Write((ushort)entries.Count);          // image count

        int offset = 6 + 16 * entries.Count;
        foreach (var (size, bytes) in entries)
        {
            bw.Write((byte)(size >= 256 ? 0 : size));   // width (256 -> 0)
            bw.Write((byte)(size >= 256 ? 0 : size));   // height
            bw.Write((byte)0);                          // palette colours
            bw.Write((byte)0);                          // reserved
            bw.Write((ushort)1);                       // planes
            bw.Write((ushort)32);                       // bits per pixel
            bw.Write(bytes.Length);
            bw.Write(offset);
            offset += bytes.Length;
        }
        foreach (var (_, bytes) in entries) bw.Write(bytes);

        bw.Flush();
        File.WriteAllBytes(path, ms.ToArray());
    }
}

/// <summary>
/// Original interface sounds, synthesized from sine waves with envelopes.
/// Cohesive, PS-inspired-feeling but entirely original - nothing is copied.
/// </summary>
public static class AudioGen
{
    private const int SampleRate = 44100;

    public static void Generate(string dir)
    {
        Write(Path.Combine(dir, "ui_select.wav"), Tone(880, 0.07, 0.35));
        Write(Path.Combine(dir, "ui_confirm.wav"), Chord(new[] { (660.0, 0.0), (880.0, 0.09) }, 0.14, 0.32));
        Write(Path.Combine(dir, "ui_nav.wav"), Tone(520, 0.09, 0.30));
        Write(Path.Combine(dir, "sim_done.wav"), Chord(new[] { (523.0, 0.0), (659.0, 0.12), (784.0, 0.24) }, 0.30, 0.34));
        Write(Path.Combine(dir, "alert_injury.wav"), Chord(new[] { (233.0, 0.0), (220.0, 0.22) }, 0.34, 0.40));
        Write(Path.Combine(dir, "alert_opportunity.wav"), Chord(new[] { (988.0, 0.0), (1175.0, 0.13) }, 0.26, 0.36));
        Write(Path.Combine(dir, "alert_generic.wav"), Tone(700, 0.16, 0.33));
    }

    private static short[] Tone(double freq, double seconds, double volume)
        => Synth(t => Math.Sin(2 * Math.PI * freq * t), seconds, volume);

    private static short[] Chord((double freq, double start)[] notes, double seconds, double volume)
    {
        var len = (int)(SampleRate * seconds);
        var data = new double[len];
        foreach (var (freq, start) in notes)
        {
            var noteLen = Math.Min(len - (int)(start * SampleRate), (int)(SampleRate * 0.35));
            if (noteLen <= 0) continue;
            var note = Synth(t => Math.Sin(2 * Math.PI * freq * t), noteLen / (double)SampleRate, 1.0);
            for (int i = 0; i < note.Length; i++)
            {
                var idx = (int)(start * SampleRate) + i;
                if (idx < len) data[idx] += note[i];
            }
        }
        var result = new short[len];
        for (int i = 0; i < len; i++) result[i] = (short)Math.Clamp(data[i] * volume * short.MaxValue, short.MinValue, short.MaxValue);
        return result;
    }

    private static short[] Synth(Func<double, double> wave, double seconds, double volume)
    {
        int len = (int)(SampleRate * seconds);
        var data = new short[len];
        for (int i = 0; i < len; i++)
        {
            double t = i / (double)SampleRate;
            double env = Math.Min(1.0, t / 0.004) * Math.Exp(-t * 9.0);   // fast attack, exponential decay
            data[i] = (short)Math.Clamp(wave(t) * env * volume * short.MaxValue, short.MinValue, short.MaxValue);
        }
        return data;
    }

    private static void Write(string path, short[] samples)
    {
        using var fs = new FileStream(path, FileMode.Create);
        using var bw = new BinaryWriter(fs);
        int dataLen = samples.Length * 2;
        bw.Write("RIFF"u8);
        bw.Write(36 + dataLen);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1);          // PCM
        bw.Write((short)1);          // mono
        bw.Write(SampleRate);
        bw.Write(SampleRate * 2);
        bw.Write((short)2);          // block align
        bw.Write((short)16);         // bits
        bw.Write("data"u8);
        bw.Write(dataLen);
        foreach (var s in samples) bw.Write(s);
    }
}

public static class Program
{
    public static void Main(string[] args)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            throw new PlatformNotSupportedException("Asset generation requires Windows (GDI+).");

        string? outDir = null;
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "--out") outDir = args[i + 1];
        if (outDir is null)
        {
            Console.WriteLine("Usage: dotnet run --project src/TuckerAI.Tools -- gen --out <assets dir>");
            Environment.Exit(1);
        }
        IconGen.Generate(outDir);
        Console.WriteLine($"Brand assets generated into {outDir}");
    }
}
