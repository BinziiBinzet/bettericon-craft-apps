// The icon files Windows shows, made from the artwork of packs. The worker's module makes them with this. The program carries it, and
// in a source checkout the module compiles its own.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
#if BETTERICON_WORKER
using BetterIcon.Worker;
#else
using BetterIcon.Tray;
#endif

namespace BetterIcon.Windows
{
    public static class IconFile
    {
        static readonly int[] Sizes = { 16, 24, 32, 48, 64, 128, 256 };
#if BETTERICON_WORKER
        static Func<byte[], int, Bitmap> drawSvg;
#else
        static Func<byte[], int, Bitmap> drawSvg = SvgArtwork.Render;
#endif
        // What draws an SVG in a size (SvgArtwork.Render). The module names it once there is one to draw: a source checkout builds the
        // program only for that.
        public static void DrawSvgWith(MethodInfo render) { drawSvg = (Func<byte[], int, Bitmap>)Delegate.CreateDelegate(typeof(Func<byte[], int, Bitmap>), render); }

        // The bytes of the icon file for a piece of artwork. What is wrong with that is said in words for people.
        public static byte[] Of(string path)
        {
            string type = Path.GetExtension(path).ToLowerInvariant(), problem = ArtworkFile.ProblemOf(path);
            if (problem != null) throw new IOException(problem);
            if (!new[] { ".svg", ".ico", ".webp", ".png" }.Contains(type)) throw new IOException("Only SVG, ICO, WebP and PNG artwork is supported.");
            if ((type == ".svg" || type == ".webp") && new FileInfo(path).Length > 16 * 1024 * 1024) throw new IOException("Each " + (type == ".svg" ? "SVG" : "WebP") + " must be smaller than 16 MB.");
            byte[] bytes = File.ReadAllBytes(path);
            if (type == ".svg") return Write(size => drawSvg(bytes, size));
            using (MemoryStream stream = new MemoryStream(bytes, false)) {
                Bitmap picture;
                try {
                    if (type == ".ico") using (new Icon(stream)) return bytes;
                    picture = type == ".webp" ? WebpArtwork.Decode(bytes) : new Bitmap(stream);
                }
                catch (Exception error) { if (error is IOException) throw; throw new IOException(ArtworkFile.Damaged(path), error); }
                using (picture) return Write(size => ArtworkScale.Shrinks(picture, size) ? ArtworkScale.FitIcon(picture, size) : Enlarged(picture, size));
            }
        }
        // A picture that grows, or one in rarer colors, in the middle of a square of this size.
        static Bitmap Enlarged(Bitmap picture, int size)
        {
            Bitmap image = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics canvas = Graphics.FromImage(image)) using (ImageAttributes attributes = new ImageAttributes()) {
                canvas.CompositingMode = CompositingMode.SourceCopy; canvas.InterpolationMode = InterpolationMode.HighQualityBicubic; canvas.PixelOffsetMode = PixelOffsetMode.HighQuality;
                attributes.SetWrapMode(WrapMode.TileFlipXY);
                double scale = Math.Min((double)size / picture.Width, (double)size / picture.Height);
                int width = Math.Max(1, (int)Math.Round(picture.Width * scale)), height = Math.Max(1, (int)Math.Round(picture.Height * scale));
                canvas.DrawImage(picture, new Rectangle((int)Math.Round((size - width) / 2.0), (int)Math.Round((size - height) / 2.0), width, height), 0, 0, picture.Width, picture.Height, GraphicsUnit.Pixel, attributes);
            }
            return image;
        }
        // Seven sizes as uncompressed 32-bit pictures, which work with both Explorer and the .NET Framework tray UI, including very
        // small and flat-color artwork. After each picture comes the mask that such icons have had since before they had alpha.
        static byte[] Write(Func<int, Bitmap> draw)
        {
            Func<int, int> mask = size => (size + 31) / 32 * 4 * size;
            using (MemoryStream file = new MemoryStream()) using (BinaryWriter writer = new BinaryWriter(file)) {
                writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)Sizes.Length);
                int offset = 6 + 16 * Sizes.Length;
                foreach (int size in Sizes) {
                    int length = 40 + size * size * 4 + mask(size);
                    writer.Write((byte)size); writer.Write((byte)size); writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)32); writer.Write(length); writer.Write(offset);
                    offset += length;
                }
                foreach (int size in Sizes) {
                    writer.Write(40); writer.Write(size); writer.Write(size * 2); writer.Write((ushort)1); writer.Write((ushort)32); writer.Write(0); writer.Write(size * size * 4 + mask(size)); writer.Write(0L); writer.Write(0L);
                    using (Bitmap image = draw(size)) {
                        BitmapData bits = image.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                        try {
                            byte[] row = new byte[size * 4];
                            for (int y = size - 1; y >= 0; y--) { Marshal.Copy(IntPtr.Add(bits.Scan0, y * bits.Stride), row, 0, row.Length); writer.Write(row); }
                        }
                        finally { image.UnlockBits(bits); }
                    }
                    writer.Write(new byte[mask(size)]);
                }
                writer.Flush();
                return file.ToArray();
            }
        }

        // The name an icon has in BetterIcon's icon folder: the pack and the app, and the beginning of the digest of its bytes.
        public static string Name(string theme, string app, byte[] icon)
        {
            return Regex.Replace((theme + "-" + app).ToLowerInvariant(), "[^a-z0-9_-]", "-") + "-" + FileFacts.Digest(icon).Substring(0, 16) + ".ico";
        }
        // Whether a file there still is what its name says.
        public static bool Verified(string path)
        {
            Match named = Regex.Match(path, @"-([0-9a-f]{16})\.ico\z", RegexOptions.IgnoreCase);
            try { return named.Success && !FileFacts.IsLinked(path) && File.Exists(path) && FileFacts.Digest(path).StartsWith(named.Groups[1].Value, StringComparison.OrdinalIgnoreCase); }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
        // Writes an icon there and reads it back, since the name stands for exactly these bytes. A file that differs was changed or
        // planted: the pack's icon is written over it in one step, so every shortcut that names it shows that again.
        public static void Save(string path, byte[] icon)
        {
            string digest = FileFacts.Digest(icon);
            FileFacts.CheckRegular(path);
            if (!File.Exists(path)) File.WriteAllBytes(path, icon);
            else if (FileFacts.Digest(path) != digest) {
                string temporary = Path.Combine(Path.GetDirectoryName(path), ".icon-" + Guid.NewGuid().ToString("N") + ".tmp");
                try { File.WriteAllBytes(temporary, icon); FileFacts.Put(temporary, path); }
                finally { File.Delete(temporary); }
            }
            if (FileFacts.Digest(path) != digest) throw new IOException("Installed icon failed integrity verification.");
        }
    }

    // The icons of one change. They are made four at a time from now on, while the rest of it goes on, and each only once.
    public sealed class IconBatch
    {
        readonly Dictionary<string, Lazy<byte[]>> icons = new Dictionary<string, Lazy<byte[]>>(StringComparer.OrdinalIgnoreCase);
        static string Stamp(string path) { FileInfo file = new FileInfo(path); return file.Exists ? file.FullName + "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks : ""; }
        public IconBatch(string[] paths) { Add(paths); }
        public void Add(string[] paths)
        {
            List<Lazy<byte[]>> more = new List<Lazy<byte[]>>();
            foreach (string each in paths) {
                string path = each, stamp = Stamp(path);
                if (!icons.ContainsKey(stamp)) more.Add(icons[stamp] = new Lazy<byte[]>(() => IconFile.Of(path)));
            }
            Task.Run(() => Parallel.ForEach(more, new ParallelOptions { MaxDegreeOfParallelism = 4 }, icon => { try { GC.KeepAlive(icon.Value); } catch (Exception) { } }));
        }
        public byte[] Of(string path)
        {
            Lazy<byte[]> icon;
            // One that could not be made is tried again: what was in the way may be gone. So is one whose file changed since.
            if (icons.TryGetValue(Stamp(path), out icon)) try { return icon.Value; } catch (Exception) { }
            return IconFile.Of(path);
        }
    }
}
