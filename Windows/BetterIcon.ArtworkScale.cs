// Artwork made smaller. The window uses it for every tile, and the worker for the icons it writes, so both have it from here.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace BetterIcon.Windows
{
    // Artwork made smaller as GDI+ does it with InterpolationMode.HighQualityBicubic, to the digit or the one beside it, and without
    // GDI+: that draws one picture at a time for the whole program, on however many processors it is asked.
    // Its kernel is the cubic with a = -1, over two output pixels to each side. A source pixel counts by the kernel's mean over
    // its width, whose ends lie in the middle of 128ths of an output pixel. Beyond the picture's edge there is nothing.
    // The icons the worker writes are drawn a little otherwise, as GDI+ does it with PixelOffsetMode.HighQuality and
    // WrapMode.TileFlipXY: half a pixel further, and beyond the edge the picture goes on as in a mirror.
    static class ArtworkScale
    {
        const int One = 1 << 16;
        // Whether this picture can be made smaller here. One that grows, and one in rarer colors, is left to GDI+.
        public static bool Shrinks(Bitmap source, int size)
        {
            PixelFormat format = source.PixelFormat;
            return source.Width > size && source.Height > size && (format == PixelFormat.Format32bppArgb || format == PixelFormat.Format32bppPArgb || format == PixelFormat.Format24bppRgb || format == PixelFormat.Format32bppRgb);
        }
        // The kernel's integral from its middle to x.
        static double Sum(double x)
        {
            double at = Math.Min(2, Math.Abs(x)), sum = at <= 1 ? ((at / 4 - 2.0 / 3) * at * at + 1) * at : (((-at / 4 + 5.0 / 3) * at - 4) * at + 4) * at - 5.0 / 6;
            return x < 0 ? -sum : sum;
        }
        // For each output pixel the first source pixel that counts and how much each from there does, in 65536ths.
        static int[][] Weights(int side, int size, bool icon, out int[] first)
        {
            // GDI+ steps through the picture in 65536ths of a pixel.
            double ratio = (double)side / size, step = Math.Floor(ratio * 65536 + 0.5) / 65536;
            Func<int, double> end = pixel => (Math.Floor((icon ? pixel / step - 0.5 : (pixel - 0.5) / step) * 128) + 0.5) / 128;
            int[][] weights = new int[size][]; first = new int[size];
            for (int at = 0; at < size; at++) {
                double middle = icon ? (at + 0.5) * ratio - 0.5 : at * ratio;
                int from = (int)Math.Floor(middle - 2 * ratio - 0.5), to = (int)Math.Ceiling(middle + 2 * ratio + 0.5), left = Math.Max(0, from);
                double[] row = new double[Math.Min(side - 1, to) - left + 1];
                for (int i = from; i <= to; i++) {
                    int pixel = icon ? (i % (2 * side) + 2 * side) % (2 * side) : i;
                    if (icon && pixel >= side) pixel = 2 * side - 1 - pixel;
                    if (pixel >= 0 && pixel < side) row[pixel - left] += Sum(end(i + 1) - at) - Sum(end(i) - at);
                }
                first[at] = left; weights[at] = Array.ConvertAll(row, weight => (int)Math.Round(weight * One));
            }
            return weights;
        }
        // The whole picture in the middle of a square of this size.
        public static Bitmap Fit(Bitmap source, int size) { return Draw(source, size, false); }
        public static Bitmap FitIcon(Bitmap source, int size) { return Draw(source, size, true); }
        static Bitmap Draw(Bitmap source, int size, bool icon)
        {
            float ratio = Math.Min((float)size / source.Width, (float)size / source.Height);
            int across = source.Width, down = source.Height, width = Math.Max(1, (int)Math.Round(across * ratio)), height = Math.Max(1, (int)Math.Round(down * ratio));
            int[] left, top; int[][] rowWeights = Weights(across, width, icon, out left), columnWeights = Weights(down, height, icon, out top);
            // Two channels in one number, blue with red and green with alpha: their sums stay apart, for each fits into its half.
            // sums has a row for each output row, from the first source row that counts for it to the last.
            long[] blueRed = new long[across], greenAlpha = new long[across], middle = new long[width * 2]; long[][] sums = new long[height][];
            int[] line = new int[across];
            BitmapData data = source.LockBits(new Rectangle(0, 0, across, down), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try {
                for (int y = 0, begin = 0; y < down; y++) {
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), line, 0, across);
                    bool any = false;
                    for (int x = 0; x < across; x++) {
                        int pixel = line[x], alpha = pixel >> 24 & 255;
                        if (alpha == 0) { blueRed[x] = greenAlpha[x] = 0; continue; }
                        any = true;
                        int red = pixel >> 16 & 255, green = pixel >> 8 & 255, blue = pixel & 255;
                        if (alpha < 255) { red = Times(red, alpha); green = Times(green, alpha); blue = Times(blue, alpha); }
                        blueRed[x] = (long)red << 32 | (uint)blue; greenAlpha[x] = (long)alpha << 32 | (uint)green;
                    }
                    if (!any) continue;
                    for (int x = 0; x < width; x++) {
                        int[] weights = rowWeights[x]; int from = left[x]; long br = 0, ga = 0;
                        for (int i = 0; i < weights.Length; i++) { long weight = weights[i]; br += weight * blueRed[from + i]; ga += weight * greenAlpha[from + i]; }
                        middle[2 * x] = Bytes(br); middle[2 * x + 1] = Bytes(ga);
                    }
                    while (begin < height && top[begin] + columnWeights[begin].Length <= y) begin++;
                    for (int row = begin; row < height && top[row] <= y; row++) {
                        long weight = columnWeights[row][y - top[row]]; long[] sum = sums[row] ?? (sums[row] = new long[width * 2]);
                        for (int i = 0; i < sum.Length; i++) sum[i] += weight * middle[i];
                    }
                }
            }
            finally { source.UnlockBits(data); }
            // In premultiplied colors, as they were added up. GDI+ turns them into the straight ones of the result.
            Bitmap result = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            Func<int, int> margin = side => icon ? (int)Math.Round((size - side) / 2.0) : (size - side) / 2;
            data = result.LockBits(new Rectangle(margin(width), margin(height), width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try {
                int[] row = new int[width];
                for (int y = 0; y < height; y++) {
                    // A row that nothing of the picture reaches is written too: the memory it goes into is not empty.
                    long[] sum = sums[y] ?? new long[width * 2];
                    for (int x = 0; x < width; x++) {
                        long br = Bytes(sum[2 * x]), ga = Bytes(sum[2 * x + 1]); int alpha = (int)(ga >> 32);
                        row[x] = alpha << 24 | Math.Min(alpha, (int)(br >> 32)) << 16 | Math.Min(alpha, (int)ga) << 8 | Math.Min(alpha, (int)br);
                    }
                    Marshal.Copy(row, 0, IntPtr.Add(data.Scan0, y * data.Stride), width);
                }
            }
            finally { result.UnlockBits(data); }
            return result;
        }
        // A color times its alpha, rounded as GDI+ does.
        static int Times(int color, int alpha) { int all = color * alpha + 128; return all + (all >> 8) >> 8; }
        // The two sums of a pair, each rounded to a byte.
        static long Bytes(long pair) { int low = (int)pair, high = (int)(pair - low >> 32); return (long)Byte(high) << 32 | (uint)Byte(low); }
        static int Byte(int sum) { sum = sum + One / 2 >> 16; return sum < 0 ? 0 : sum > 255 ? 255 : sum; }
    }
}
