using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using BetterIcon.Tray;

static class IconRenderingTests
{
    [StructLayout(LayoutKind.Sequential)] struct Header { public uint Size; public int Width, Height; public ushort Planes, Bits; public uint Compression, ImageSize; public int Xppm, Yppm; public uint Colors, Important; }
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref Header info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr bitmap);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr bitmap);
    [DllImport("comctl32.dll")] static extern bool ImageList_Draw(IntPtr list, int index, IntPtr dc, int x, int y, uint flags);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process, int flag);
    static Bitmap Scale(Bitmap source, int size)
    {
        // Smaller as the grid makes it (Scaler), and larger as Windows does.
        if (size < source.Width) return (Bitmap)Fit.Invoke(null, new object[] { source, size });
        Bitmap scaled = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics graphics = Graphics.FromImage(scaled)) {
            graphics.Clear(Color.Transparent); graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(source, new Rectangle(0, 0, size, size));
        }
        return scaled;
    }
    static readonly MethodInfo Fit = typeof(LauncherForm).Assembly.GetType("BetterIcon.Windows.ArtworkScale", true).GetMethod("Fit");
    static byte[] Pixels(Bitmap image)
    {
        BitmapData data = image.LockBits(new Rectangle(0, 0, image.Width, image.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try {
            int row = image.Width * 4; byte[] pixels = new byte[row * image.Height];
            for (int y = 0; y < image.Height; y++) Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), pixels, y * row, row);
            return pixels;
        }
        finally { image.UnlockBits(data); }
    }
    static byte[] Draw(IntPtr list, int size, Color background)
    {
        Header header = new Header { Size = 40, Width = size, Height = -size, Planes = 1, Bits = 32, ImageSize = (uint)(size * size * 4) };
        IntPtr bits, bitmap = CreateDIBSection(IntPtr.Zero, ref header, 0, out bits, IntPtr.Zero, 0);
        IntPtr dc = IntPtr.Zero, previous = IntPtr.Zero;
        if (bitmap == IntPtr.Zero) throw new Exception("Test destination allocation failed.");
        try {
            dc = CreateCompatibleDC(IntPtr.Zero); if (dc == IntPtr.Zero) throw new Exception("Test DC allocation failed.");
            previous = SelectObject(dc, bitmap);
            byte[] pixels = new byte[size * size * 4];
            for (int i = 0; i < pixels.Length; i += 4) { pixels[i] = background.B; pixels[i + 1] = background.G; pixels[i + 2] = background.R; pixels[i + 3] = 255; }
            Marshal.Copy(pixels, 0, bits, pixels.Length);
            // A real initialized native DIB/DC avoids GDI+'s GetHdc sentinel
            // surface, which can fabricate alpha errors in an offscreen test.
            if (!ImageList_Draw(list, 0, dc, 0, 0, 1)) throw new Exception("Test native drawing failed.");
            Marshal.Copy(bits, pixels, 0, pixels.Length); return pixels;
        }
        finally { if (previous != IntPtr.Zero) SelectObject(dc, previous); if (dc != IntPtr.Zero) DeleteDC(dc); DeleteObject(bitmap); }
    }
    static int BlendError(byte[] source, byte[] actual, Color background)
    {
        int worst = 0; int[] back = { background.B, background.G, background.R };
        for (int pixel = 0; pixel < source.Length; pixel += 4) for (int channel = 0; channel < 3; channel++) {
            int alpha = source[pixel + 3];
            int expected = (source[pixel + channel] * alpha + back[channel] * (255 - alpha) + 127) / 255;
            worst = Math.Max(worst, Math.Abs(actual[pixel + channel] - expected));
        }
        return worst;
    }
    public static void Run(Action<bool, string> check)
    {
        using (Bitmap original = new Bitmap(64, 64, PixelFormat.Format32bppArgb)) {
            int[] alphas = { 0, 1, 17, 64, 128, 200, 254, 255 };
            Color[] inks = { Color.Black, Color.White, Color.FromArgb(91, 184, 229) };
            for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++) original.SetPixel(x, y, Color.FromArgb(alphas[x / 8], inks[(y / 8) % inks.Length]));
            foreach (bool premultiplied in new[] { false, true }) using (Bitmap source = new Bitmap(64, 64, premultiplied ? PixelFormat.Format32bppPArgb : PixelFormat.Format32bppArgb)) {
                using (Graphics graphics = Graphics.FromImage(source)) { graphics.CompositingMode = CompositingMode.SourceCopy; graphics.DrawImageUnscaled(original, 0, 0); }
                foreach (int size in new[] { 24, 136, 512 }) using (Bitmap expected = Scale(source, size)) using (IconGridView grid = new IconGridView()) {
                    grid.SetArtwork(new[] { source }, size);
                    IntPtr list = SendMessage(grid.Handle, 0x1002, IntPtr.Zero, IntPtr.Zero);
                    byte[] pixels = Pixels(expected); int worst = 0;
                    foreach (Color background in new[] { Color.Black, Color.White, Color.FromArgb(31, 39, 48), Color.FromArgb(48, 76, 117) })
                        worst = Math.Max(worst, BlendError(pixels, Draw(list, size, background), background));
                    check(worst <= 1, "The actual icon grid preserves " + (premultiplied ? "PArgb" : "RGBA") + " edge colors at " + size + "px on four backgrounds (maximum channel error " + worst + ")");
                }
            }
            using (IconGridView warmup = new IconGridView()) warmup.SetArtwork(new[] { original }, 136);
            int before = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
            for (int i = 0; i < 30; i++) using (IconGridView grid = new IconGridView()) { grid.SetArtwork(new[] { original }, 136); grid.SetArtwork(new[] { original }, 48); grid.SetArtwork(new Bitmap[0], 48); }
            int after = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
            check(after <= before + 1, "Repeated icon-grid replacement, clearing and disposal release native GDI resources (" + before + " to " + after + ")");
        }
    }
    // BetterIcon makes artwork smaller by itself, so that it can on every processor at once. Here is what Windows makes of the same
    // pictures: the whole one in the middle of a square, at every size a grid or an icon of Windows has.
    static Bitmap ByWindows(Bitmap source, int size)
    {
        float ratio = Math.Min((float)size / source.Width, (float)size / source.Height);
        int width = (int)Math.Round(source.Width * ratio), height = (int)Math.Round(source.Height * ratio);
        Bitmap scaled = new Bitmap(size, size);
        using (Graphics graphics = Graphics.FromImage(scaled)) {
            graphics.Clear(Color.Transparent); graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(source, new Rectangle((size - width) / 2, (size - height) / 2, width, height));
        }
        return scaled;
    }
    // How far two pictures are apart: the largest difference of a channel, and how many of a million channels differ by more than 2.
    // In premultiplied colors, since the color of a pixel that can hardly be seen says nothing.
    static int[] Apart(Bitmap one, Bitmap other)
    {
        byte[][] pixels = new[] { one, other }.Select(image => {
            BitmapData data = image.LockBits(new Rectangle(0, 0, image.Width, image.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try { byte[] all = new byte[data.Stride * image.Height]; Marshal.Copy(data.Scan0, all, 0, all.Length); return all; } finally { image.UnlockBits(data); }
        }).ToArray();
        int most = 0, over = 0;
        for (int i = 0; i < pixels[0].Length; i++) { int apart = Math.Abs(pixels[0][i] - pixels[1][i]); most = Math.Max(most, apart); if (apart > 2) over++; }
        return new[] { most, (int)(1000000L * over / pixels[0].Length) };
    }
    public static void Scaler(string source, string state, Action<bool, string> check)
    {
        Func<Bitmap, int, int[]> compare = (picture, size) => {
            using (Bitmap expected = ByWindows(picture, size)) using (Bitmap actual = (Bitmap)Fit.Invoke(null, new object[] { picture, size })) return Apart(expected, actual);
        };
        int[] sizes = Enumerable.Range(16, 241).ToArray();
        // One published picture of each pack that is here, and they take turns: every size has one.
        string[] files = Directory.GetDirectories(Path.GetFullPath(Path.Combine(source, "..")), "*-Icons-*").SelectMany(Directory.GetDirectories).OrderBy(folder => folder, StringComparer.Ordinal)
            .Select(folder => Directory.GetFiles(folder).Where(file => file.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || (WebpArtwork.SystemDecoderAvailable && file.EndsWith(".webp", StringComparison.OrdinalIgnoreCase))).OrderBy(file => file, StringComparer.Ordinal).FirstOrDefault())
            .Where(file => file != null).ToArray();
        Bitmap[] published = files.Where((file, at) => at % Math.Max(1, files.Length / 12) == 0).Select(file => file.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ? WebpArtwork.Decode(File.ReadAllBytes(file)) : new Bitmap(file)).Where(picture => picture.Width > 256 && picture.Height > 256).ToArray();
        try {
            int[][] apart = sizes.Select(size => compare(published[size % published.Length], size)).ToArray();
            check(published.Length >= 8 && apart.Max(one => one[0]) <= 8 && apart.Average(one => one[1]) <= 100,
                "Published artwork is made smaller as Windows does it, at every size from 16 to 256 (" + published.Length + " pictures; a channel is off by " + apart.Max(one => one[0]) + " of 255 at most, and " + Math.Round(apart.Average(one => one[1])) + " in a million by more than 2)");
        }
        finally { foreach (Bitmap picture in published) picture.Dispose(); }
        // Noise with every transparency, dots of one pixel, lines beside nothing, a shape with empty rows above and below it, one that
        // isn't square, and the other two ways Windows keeps colors.
        Random random = new Random(7);
        Func<int, int, PixelFormat, Func<int, int, Color>, Bitmap> make = (width, height, format, color) => { Bitmap picture = new Bitmap(width, height, format); for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) picture.SetPixel(x, y, color(x, y)); return picture; };
        Func<int, int, Color> noise = (x, y) => Color.FromArgb(random.Next(256), random.Next(256), random.Next(256), random.Next(256));
        Bitmap[] hard = { make(300, 300, PixelFormat.Format32bppArgb, noise), make(300, 300, PixelFormat.Format32bppArgb, (x, y) => (x + y) % 2 == 0 ? Color.White : Color.Black), make(300, 300, PixelFormat.Format32bppArgb, (x, y) => x % 9 == 0 ? Color.Red : Color.Transparent),
            make(300, 300, PixelFormat.Format32bppArgb, (x, y) => y > 120 && y < 180 && x > 40 ? Color.Blue : Color.Transparent), make(300, 270, PixelFormat.Format32bppArgb, noise), make(300, 300, PixelFormat.Format32bppPArgb, noise), make(300, 300, PixelFormat.Format24bppRgb, noise) };
        try {
            int[] worst = hard.Select(picture => sizes.Max(size => compare(picture, size)[0])).ToArray();
            check(worst.Max() <= 24, "So are pictures that are hard to make smaller, also beside nothing at all (a channel is off by " + String.Join(", ", worst) + " at most)");
        }
        finally { foreach (Bitmap picture in hard) picture.Dispose(); }
        // A PNG whose middle was written over: Windows draws what it can read of it, and so does BetterIcon.
        string damaged = Path.Combine(state, "damaged inside.png");
        using (Bitmap picture = make(300, 300, PixelFormat.Format32bppArgb, noise)) picture.Save(damaged, ImageFormat.Png);
        byte[] bytes = File.ReadAllBytes(damaged); for (int i = 0; i < 40; i++) bytes[bytes.Length / 2 + i] ^= 0x5A; File.WriteAllBytes(damaged, bytes);
        using (Bitmap whole = new Bitmap(damaged)) using (Bitmap expected = ByWindows(whole, 128))
        using (Bitmap actual = (Bitmap)typeof(LauncherForm).GetMethod("TryThumbnail", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { damaged, 128, 0 })) {
            int[] apart = actual == null ? null : Apart(expected, actual);
            check(apart != null && apart[0] <= 24, "A damaged picture is drawn as far as Windows draws it (" + (apart == null ? "not at all" : "a channel is off by " + apart[0]) + ")");
        }
    }
}
