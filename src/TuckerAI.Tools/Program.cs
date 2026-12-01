using System.Runtime.InteropServices;

namespace TuckerAI.Tools;

/// <summary>
/// Generates all original brand assets at build time:
///   app.ico / app.png  - red square, white "T" (Exo 2, same typeface as the app branding)
///   splash.bmp         - installer wizard image
///   *.wav              - original synthesized interface sounds (no copyrighted audio)
/// </summary>
public static class IconGen
{
    public static void Generate(string assetsDir)
    {
        Directory.CreateDirectory(assetsDir);

        var fontPath = Path.Combine(assetsDir, "Fonts", "Exo2.ttf");
        if (!File.Exists(fontPath)) throw new FileNotFoundException($"Brand font missing: {fontPath}");
        var family = new System.Drawing.Text.PrivateFontCollection().Families[0];

        // Icon: deep red rounded square + white T, drawn at 256 then scaled down.
        foreach (var size in new[] { 256, 64, 48, 32, 16 })
        {
            using var bmp = Draw(size, family);
            if (size == 256)
            {
                bmp.Save(Path.Combine(assetsDir, "app.png"), System.Drawing.Imaging.ImageFormat.Png);
                WriteIco(bmp, Path.Combine(assetsDir, "app.ico"));
            }
            else
            {
                // Additional PNG sizes for shell shortcuts / window icons.
                bmp.Save(Path.Combine(assetsDir, $"app-{size}.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        // Installer splash (164x314 as Inno expects) and wizard image.
        using (var splash = DrawSplash(family, 164, 314))
            splash.Save(Path.Combine(assetsDir, "splash.bmp"), System.Drawing.Imaging.ImageFormat.Bmp);

        AudioGen.Generate(assetsDir);
    }

    private static System.Drawing.Bitmap Draw(int size, System.Drawing.FontFamily family)
    {
        var bmp = new System.Drawing.Bitmap(size, size);
        using var g = System.Drawing.Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        // Deep red gradient square with rounded corners (r = 22% of size).
        float r = size * 0.22f;
        using var path = RoundedRect(1, 1, size - 3, size - 3, r);
        using var grad = new System.Drawing.Drawing2D.LinearGradientBrush(
            new System.Drawing.Rectangle(0, 0, size, size),
            System.Drawing.Color.FromArgb(255, 196, 30, 48),   // bright red top-left
            System.Drawing.Color.FromArgb(255, 110, 11, 24),   // deep red bottom-right
            45f);
        g.FillPath(grad, path);
        // subtle glossy highlight
        using var gloss = new System.Drawing.Drawing2D.LinearGradientBrush(
            new System.Drawing.Rectangle(0, 0, size, size / 2),
            System.Drawing.Color.FromArgb(70, 255, 255, 255),
            System.Drawing.Color.FromArgb(0, 255, 255, 255), 90f);
        g.FillPath(gloss, path);

        // The white "T" in Exo 2 - the same typographic identity used across the app.
        float emSize = size * 0.72f;
        using var font = new System.Drawing.Font(family, emSize, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Pixel);
        var sf = new System.Drawing.StringFormat { Alignment = System.Drawing.StringAlignment.Center, LineAlignment = System.Drawing.StringAlignment.Center };
        g.DrawString("T", font, System.Drawing.Brushes.White, new System.Drawing.RectangleF(0, -size * 0.02f, size, size), sf);
        return bmp;
    }

    private static System.Drawing.Bitmap DrawSplash(System.Drawing.FontFamily family, int w, int h)
    {
        var bmp = new System.Drawing.Bitmap(w, h);
        using var g = System.Drawing.Graphics.FromImage(bmp);
        using var grad = new System.Drawing.Drawing2D.LinearGradientBrush(
            new System.Drawing.Rectangle(0, 0, w, h),
            System.Drawing.Color.FromArgb(255, 20, 22, 26),
            System.Drawing.Color.FromArgb(255, 8, 9, 12), 90f);
        g.FillRectangle(grad, 0, 0, w, h);
        using var icon = Draw(Math.Min(w, h) / 2, family);
        g.DrawImage(icon, w / 2 - Math.Min(w, h) / 4, h / 4, Math.Min(w, h) / 2, Math.Min(w, h) / 2);
        using var font = new System.Drawing.Font(family, 22, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Pixel);
        var sf = new System.Drawing.StringFormat { Alignment = System.Drawing.StringAlignment.Center };
        g.DrawString("TUCKER AI", font, System.Drawing.Brushes.White, new System.Drawing.RectangleF(0, h * 0.68f, w, 40), sf);
        return bmp;
    }

    private static System.Drawing.Drawing2D.GraphicsPath RoundedRect(float x, float y, float w, float h, float r)
    {
        var p = new System.Drawing.Drawing2D.GraphicsPath();
        p.AddArc(x, y, 2 * r, 2 * r, 180, 90);
        p.AddArc(x + w - 2 * r, y, 2 * r, 2 * r, 270, 90);
        p.AddArc(x + w - 2 * r, y + h - 2 * r, 2 * r, 2 * r, 0, 90);
        p.AddArc(x, y + h - 2 * r, 2 * r, 2 * r, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>Writes a valid .ico containing PNG-encoded images (supported since Windows Vista).</summary>
    private static void WriteIco(System.Drawing.Bitmap bmp, string path)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        var png = ms.ToArray();

        using var outMs = new MemoryStream();
        using (var bw = new BinaryWriter(outMs))
        {
            bw.Write((ushort)0);      // reserved
            bw.Write((ushort)1);      // type: icon
            bw.Write((ushort)1);      // count
            bw.Write((byte)0);        // width (256 -> 0)
            bw.Write((byte)0);        // height (256 -> 0)
            bw.Write((byte)0);        // palette
            bw.Write((byte)0);        // reserved
            bw.Write((ushort)1);      // planes
            bw.Write((ushort)32);     // bit count
            bw.Write((int)png.Length);
            bw.Write((int)22);        // offset (6 + 16 entry)
            bw.Write(png);
        }
        File.WriteAllBytes(path, outMs.ToArray());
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
        Write(Path.Combine(dir, "ui_confirm.wav"), Chord(new[] { (660, 0.0), (880, 0.09) }, 0.14, 0.32));
        Write(Path.Combine(dir, "ui_nav.wav"), Tone(520, 0.09, 0.30));
        Write(Path.Combine(dir, "sim_done.wav"), Chord(new[] { (523, 0.0), (659, 0.12), (784, 0.24) }, 0.30, 0.34));
        Write(Path.Combine(dir, "alert_injury.wav"), Chord(new[] { (233, 0.0), (220, 0.22) }, 0.34, 0.40));
        Write(Path.Combine(dir, "alert_opportunity.wav"), Chord(new[] { (988, 0.0), (1175, 0.13) }, 0.26, 0.36));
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
