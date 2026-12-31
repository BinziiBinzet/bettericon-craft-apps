using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BetterIcon.Tray
{
    sealed class PackPreviewStore
    {
        const int Cell = 64, Gap = 6, MaxBytes = 64 * 1024, LargeMaxBytes = 256 * 1024;
        const string LargeAppFolder = "LargeApps", LargeAppSuffix = "/LargeApps";
        static readonly Size LargeAppSize = new Size(240, 240);
        sealed class Entry
        {
            public string File, Hash, Revision, CompactHash;
            public int Length;
            public Size Size;
            public bool Online;
            public string RelativePath { get { return CompactHash == null ? File : LargeAppFolder + "/" + File; } }
        }
        readonly string source, directory, cache, refreshedIndex, refreshedLargeIndex;
        volatile Lazy<Dictionary<string, Entry>> catalog;
        readonly Action<Uri, string, int, CancellationToken> fetch;

        public PackPreviewStore(string windows, string state, Action<Uri, string, int, CancellationToken> download = null)
        {
            source = windows;
            directory = Path.GetFullPath(Path.Combine(windows, "..", "PackPreviews"));
            cache = Path.Combine(state, "pack-previews");
            refreshedIndex = Path.Combine(state, "pack-catalog", "previews.tsv");
            refreshedLargeIndex = Path.Combine(state, "pack-catalog", "large-app-previews.tsv");
            Refresh();
            fetch = download ?? Download;
        }
        public void Refresh() { catalog = new Lazy<Dictionary<string, Entry>>(ReadCatalog); }
        Dictionary<string, Entry> ReadCatalog()
        {
            var result = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            var seed = File.ReadAllText(Path.Combine(source, "PreviewArtworkRevision.txt")).Trim();
            AddEntries(result, File.ReadAllLines(Path.Combine(directory, "catalog.tsv")), seed, false, false);
            result = IncludeIndex(result, Path.Combine(directory, LargeAppFolder, "catalog.tsv"), seed, true);
            result = IncludeIndex(result, refreshedIndex, null, false);
            return IncludeIndex(result, refreshedLargeIndex, null, true);
        }
        static Dictionary<string, Entry> IncludeIndex(Dictionary<string, Entry> current, string path, string seed, bool large)
        {
            if (!File.Exists(path)) return current;
            try {
                string[] lines = File.ReadAllLines(path);
                bool online = seed == null;
                if (online && lines.Length < 2) return current;
                var merged = new Dictionary<string, Entry>(current, StringComparer.OrdinalIgnoreCase);
                AddEntries(merged, online ? lines.Skip(1) : lines, online ? lines[0] : seed, online, large);
                return merged;
            } catch (IOException) { return current; }
              catch (InvalidDataException) { return current; }
        }
        static void AddEntries(Dictionary<string, Entry> result, IEnumerable<string> lines, string revision, bool online, bool large)
        {
            if (!Regex.IsMatch(revision, @"\A[0-9a-f]{40}\z")) throw new InvalidDataException("Invalid preview revision.");
            foreach (string line in lines) {
                string[] f = line.Split('\t');
                int length;
                if (f.Length != 5 || !Regex.IsMatch(f[1], @"\A[A-Za-z0-9-]+\.webp\z") ||
                    !Regex.IsMatch(f[2], @"\A[0-9a-f]{64}\z") || !Int32.TryParse(f[3], out length) || length <= 0 ||
                    length > (large ? LargeMaxBytes : MaxBytes))
                    throw new InvalidDataException("Invalid hover preview catalog.");
                var entry = new Entry { File = f[1], Hash = f[2], Length = length, Revision = revision, Online = online };
                if (large) {
                    if (!Regex.IsMatch(f[4], @"\A[0-9a-f]{64}\z")) throw new InvalidDataException("Invalid compact preview checksum.");
                    entry.CompactHash = f[4];
                    entry.Size = LargeAppSize;
                    result[f[0] + LargeAppSuffix] = entry;
                } else {
                    int count = f[4].Split(',').Length;
                    if (count > 3 || f[4].Length == 0) throw new InvalidDataException("Invalid preview icon count.");
                    entry.Size = new Size(count * (Cell + Gap) - Gap, Cell);
                    result[f[0]] = entry;
                }
            }
        }
        static byte[] Verified(string path, Entry entry)
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length != entry.Length) return null;
            byte[] bytes = File.ReadAllBytes(path);
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").Equals(entry.Hash, StringComparison.OrdinalIgnoreCase) ? bytes : null;
        }
        public Bitmap Load(ThemeEntry theme, CancellationToken token) { return Read(theme, token, false, true); }
        // The file type list shows a pack's file artwork, not its app icons.
        public Bitmap LoadFiles(ThemeEntry theme, CancellationToken token)
        {
            try { return Read(theme, token, true, true); }
            catch (OperationCanceledException) { throw; }
            catch (Exception) {
                // A strip that cannot be fetched gives way to the pack's own artwork when it is here.
                if (theme.NeedsDownload || theme.Managed) throw;
                return LocalPreview(theme, token, true);
            }
        }
        // The preview when it needs no download: a strip on this computer, or the pack's own artwork. Null otherwise, and
        // when anything goes wrong: Load and LoadFiles then try again and handle it.
        public Bitmap LoadLocal(ThemeEntry theme, bool fileList, CancellationToken token)
        {
            try { return Read(theme, token, fileList, false); }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { return null; }
        }
        // A strip decoded before, to show at once. Null when it has to be read first.
        public Bitmap Decoded(ThemeEntry theme, bool fileList)
        {
            if (theme == null || theme.IsDefault || theme.Managed) return null;
            try {
                Entry compact, large;
                return Listed(theme, fileList, out compact, out large) ? Remembered((large ?? compact).Hash) : null;
            }
            catch (Exception) { return null; }
        }
        // The artwork in a pack's FileTypes folder has a strip of its own. A pack of file artwork alone has one strip.
        bool Listed(ThemeEntry theme, bool fileList, out Entry compact, out Entry large)
        {
            var entries = catalog.Value;
            compact = large = null;
            if (fileList)
                return entries.TryGetValue(theme.Id + "/FileTypes", out compact) || (theme.IconCount == 0 && entries.TryGetValue(theme.Id, out compact));
            if (!entries.TryGetValue(theme.Id, out compact)) return false;
            Entry candidate;
            // A compact checksum ties both sizes to the same artwork even across refresh revisions.
            if (entries.TryGetValue(theme.Id + LargeAppSuffix, out candidate) && candidate.CompactHash == compact.Hash)
                large = candidate;
            return true;
        }
        // A strip that was shown, kept by its SHA-256: browsing back over its row needs no file read or decode. Strips read
        // for rows the pointer only passed over are not kept.
        public void Keep(ThemeEntry theme, bool fileList, Bitmap shown)
        {
            if (theme == null || theme.IsDefault || theme.Managed || shown == null) return;
            try {
                Entry compact, large;
                if (!Listed(theme, fileList, out compact, out large)) return;
                Entry entry = large != null && large.Size == shown.Size ? large : compact;
                if (entry.Size == shown.Size) Remember(entry.Hash, shown);
            }
            catch (Exception error) { Trace.WriteLine("BetterIcon hover preview: " + error.Message); }
        }
        const int KeptStrips = 48;
        readonly object keptGate = new object();
        readonly Dictionary<string, Bitmap> kept = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        Bitmap Remembered(string hash)
        {
            lock (keptGate) { Bitmap strip; return kept.TryGetValue(hash, out strip) ? ThumbnailCache.Copy(strip) : null; }
        }
        void Remember(string hash, Bitmap strip)
        {
            Bitmap copy = ThumbnailCache.Copy(strip);
            lock (keptGate) {
                if (kept.ContainsKey(hash)) { copy.Dispose(); return; }
                if (kept.Count >= KeptStrips) { foreach (Bitmap old in kept.Values) old.Dispose(); kept.Clear(); }
                kept[hash] = copy;
            }
        }
        public void LetGo() { lock (keptGate) { foreach (Bitmap strip in kept.Values) strip.Dispose(); kept.Clear(); } }
        int warmed;
        // The first decode in a process takes a fraction of a second while .NET prepares the decoder. Doing it once when a
        // pack list or the tray menu opens keeps that out of the first hover. Its strip is not kept.
        public void WarmUp()
        {
            if (Interlocked.Exchange(ref warmed, 1) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate {
                try {
                    Entry entry = catalog.Value.Values.FirstOrDefault(item => !item.Online);
                    byte[] bytes = entry == null ? null : Verified(Path.Combine(directory, entry.RelativePath), entry);
                    if (bytes == null) return;
                    using (DecodeStrip(bytes, entry.Size)) { }
                }
                catch (Exception error) { Trace.WriteLine("BetterIcon preview warm-up: " + error.Message); }
            });
        }
        Bitmap Read(ThemeEntry theme, CancellationToken token, bool fileList, bool fetchAllowed)
        {
            token.ThrowIfCancellationRequested();
            if (theme == null || theme.IsDefault) return null;
            if (theme.Managed) return LocalPreview(theme, token, fileList);
            Entry compact, large;
            if (!Listed(theme, fileList, out compact, out large)) return theme.NeedsDownload ? null : LocalPreview(theme, token, fileList);
            if (large != null) {
                try {
                    Bitmap image = ReadEntry(large, token, fetchAllowed);
                    if (image != null || !fetchAllowed) return image;
                } catch (OperationCanceledException) { throw; }
                  catch (Exception error) {
                    Trace.WriteLine("BetterIcon large app preview: " + error.Message);
                    if (!fetchAllowed) return null;
                }
            }
            return ReadEntry(compact, token, fetchAllowed);
        }
        Bitmap ReadEntry(Entry entry, CancellationToken token, bool fetchAllowed)
        {
            Bitmap strip = Remembered(entry.Hash);
            if (strip != null) return strip;
            string bundled = Path.Combine(directory, entry.RelativePath), cached = Path.Combine(cache, entry.Hash + ".webp");
            byte[] bytes = Verified(bundled, entry) ?? Verified(cached, entry);
            if (bytes == null) {
                if (!fetchAllowed) return null;
                if (!entry.Online && !File.Exists(Path.Combine(source, "OnDemand.tsv"))) return null;
                const string raw = "https://raw.githubusercontent.com/BinziiBinzet/bettericon-craft-apps/";
                string relative = "/PackPreviews/" + entry.RelativePath;
                var uri = new Uri(raw + entry.Revision + relative);
                PackLibrary.RegularPath(cache); Directory.CreateDirectory(cache);
                string part = Path.Combine(cache, Guid.NewGuid().ToString("N") + ".part");
                try {
                    try { fetch(uri, part, entry.Length, token); }
                    catch (FileNotFoundException) {
                        if (entry.Online) throw;
                        // Artwork can be published between the local build and its release.
                        token.ThrowIfCancellationRequested();
                        fetch(new Uri(raw + "refs/heads/artwork/pack-hover-previews-v1" + relative), part, entry.Length, token);
                    }
                    token.ThrowIfCancellationRequested();
                    bytes = Verified(part, entry);
                    if (bytes == null) throw new InvalidDataException("Incomplete hover preview.");
                    try { BetterIcon.Windows.FileFacts.Put(part, cached); }
                    catch (IOException) { if (Verified(cached, entry) == null) throw; }
                } finally { if (File.Exists(part)) File.Delete(part); }
            }
            token.ThrowIfCancellationRequested();
            return DecodeStrip(bytes, entry.Size);
        }
        // By Windows where it can: ImageSharp takes 14 MB from its first use on.
        static Bitmap DecodeStrip(byte[] bytes, Size size)
        {
            if (!WebpArtwork.SystemDecoderAvailable) { SvgArtwork.RegisterEmbeddedAssemblies(); return DecodeWebP(bytes, size); }
            Bitmap strip = WebpArtwork.Decode(bytes);
            if (strip.Size == size) return strip;
            strip.Dispose(); throw new InvalidDataException("Unexpected preview dimensions.");
        }
        static void Download(Uri uri, string destination, int length, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string curl = Path.Combine(Environment.SystemDirectory, "curl.exe");
            if (File.Exists(curl)) {
                var start = new ProcessStartInfo(curl, "--disable --fail --silent --proto =https --connect-timeout 5 --max-time 12 --max-filesize " +
                    length.ToString(CultureInfo.InvariantCulture) + " --write-out %{http_code} --output \"" + destination + "\" \"" + uri.AbsoluteUri + "\"") {
                    CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true
                };
                using (var process = Process.Start(start))
                using (token.Register(delegate { try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) {} catch (System.ComponentModel.Win32Exception) {} })) {
                    string status = process.StandardOutput.ReadToEnd();
                    process.WaitForExit();
                    token.ThrowIfCancellationRequested();
                    if (status == "404") throw new FileNotFoundException("This preview has not been published at this revision.");
                    if (process.ExitCode != 0) throw new IOException("Preview download unavailable.");
                }
            } else {
                var request = (HttpWebRequest)WebRequest.Create(uri);
                request.Timeout = request.ReadWriteTimeout = 12000; request.AllowAutoRedirect = false;
                using (token.Register(request.Abort))
                using (var response = OpenPreview(request))
                using (var input = response.GetResponseStream())
                using (var output = File.Create(destination)) {
                    var buffer = new byte[4096]; int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) != 0) {
                        token.ThrowIfCancellationRequested();
                        if (output.Length + read > length) throw new InvalidDataException("Oversized preview.");
                        output.Write(buffer, 0, read);
                    }
                }
            }
        }
        static HttpWebResponse OpenPreview(HttpWebRequest request)
        {
            try { return (HttpWebResponse)request.GetResponse(); }
            catch (WebException e) {
                var response = e.Response as HttpWebResponse;
                if (response != null) using (response) {
                    if (response.StatusCode == HttpStatusCode.NotFound) throw new FileNotFoundException("Preview not found.", e);
                }
                throw;
            }
        }
        // The embedded assembly resolver is registered before the JIT enters this method.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static Bitmap DecodeWebP(byte[] bytes, Size size)
        {
            using (var input = new MemoryStream(bytes, false))
            using (var decoded = new SixLabors.ImageSharp.Formats.Webp.WebpDecoder().Decode(SixLabors.ImageSharp.Configuration.Default, input, CancellationToken.None))
            using (var png = new MemoryStream()) {
                if (decoded.Width != size.Width || decoded.Height != size.Height || decoded.Frames.Count != 1) throw new InvalidDataException("Unexpected preview dimensions.");
                decoded.Save(png, new SixLabors.ImageSharp.Formats.Png.PngEncoder());
                png.Position = 0;
                using (var image = new Bitmap(png)) return new Bitmap(image);
            }
        }
        static Bitmap LocalPreview(ThemeEntry theme, CancellationToken token, bool fileList)
        {
            var paths = fileList ? new string[0] : (theme.Icons ?? new ThemeIcon[0])
                .OrderBy(icon => !AppOrder.Leads(icon.Application))
                .ThenBy(icon => icon.Application, StringComparer.OrdinalIgnoreCase)
                .Select(icon => String.IsNullOrEmpty(icon.PreviewPath) ? icon.Path : icon.PreviewPath).ToArray();
            // A pack for apps that are not added here shows what it has for them.
            Func<Dictionary<string, string>, string[]> others = art => (art ?? new Dictionary<string, string>()).OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => item.Value).Where(path => !String.IsNullOrEmpty(path)).ToArray();
            if (paths.Length == 0 && !fileList) paths = others(theme.BeyondIcons);
            if (paths.Length == 0) paths = ProjectFormat.Artwork(theme).Tiles().Select(tile => tile.Path).ToArray();
            if (paths.Length == 0) paths = others(theme.BeyondFileIcons);
            // The first three that can be drawn.
            var icons = new List<Bitmap>();
            try {
                foreach (string path in paths) {
                    if (icons.Count == 3) break;
                    token.ThrowIfCancellationRequested();
                    Bitmap icon = LauncherForm.TryThumbnail(path, Cell, 0);
                    if (icon != null) icons.Add(icon);
                }
                if (icons.Count == 0) return null;
                var result = new Bitmap(icons.Count * (Cell + Gap) - Gap, Cell);
                using (Graphics g = Graphics.FromImage(result)) for (int i = 0; i < icons.Count; i++) g.DrawImageUnscaled(icons[i], i * (Cell + Gap), 0);
                return result;
            } finally { foreach (Bitmap icon in icons) icon.Dispose(); }
        }
    }

    // Pack artwork in WebP is decoded by WebpArtwork (BetterIcon.WebP.cs), never by ImageSharp. The hover strips above
    // keep ImageSharp: they are BetterIcon's own files, checked by their SHA-256. It also writes the PNG files of a pack
    // that is past its size limit (PackLibrary.Smaller), once Windows has read them.

    sealed class PackHoverPreview : IDisposable
    {
        // A preview waits this long on its row, so a pointer passing over the list starts nothing. Once one is showing,
        // the next row's comes sooner.
        const int FirstDwell = 175, NextDwell = 60;
        readonly PackPreviewStore store;
        readonly Control owner;
        CancellationTokenSource request;
        ThemeEntry current;
        Rectangle row;
        Rectangle[] menus;
        PreviewWindow popup;
        readonly bool fileList;
        // A preview has been shown since the pointer entered the list or menu.
        bool browsing;
        public PackHoverPreview(PackPreviewStore source, Control control) : this(source, control, false) {}
        public PackHoverPreview(PackPreviewStore source, Control control, bool files) { store = source; owner = control; fileList = files; }
        public void WarmUp() { store.WarmUp(); }
        // bounds: the pack's row. beside: what the preview is not to cover, the most first (PreviewWindow.Place).
        public void Hover(ThemeEntry theme, Rectangle bounds, params Rectangle[] beside)
        {
            if (theme == null || theme.IsDefault || bounds.IsEmpty) { Clear(); return; }
            bool moved = bounds != row;
            row = bounds; menus = beside;
            if (Object.ReferenceEquals(current, theme)) {
                if (moved && popup != null && popup.IsShowing) popup.Place(row, menus);
                return;
            }
            CancelRequest(); current = theme;
            // A strip decoded before takes the last one's place at once, in the same window, without a blink.
            Bitmap ready = browsing && popup != null && popup.IsShowing ? store.Decoded(theme, fileList) : null;
            if (ready != null) { popup.Display(ready, row, menus, owner, theme); return; }
            // The last row's artwork never stands beside this one.
            if (popup != null) popup.ClearImage();
            request = new CancellationTokenSource();
            DisplayAfterHover(theme, request, browsing ? NextDwell : FirstDwell);
        }
        async void DisplayAfterHover(ThemeEntry theme, CancellationTokenSource pending, int dwell)
        {
            Bitmap image = null;
            var token = pending.Token;
            try {
                // A strip on this computer is prepared while the pointer rests on the row. One that has to be downloaded
                // waits until it has rested there.
                Stopwatch rested = Stopwatch.StartNew();
                image = await Task.Run(() => store.LoadLocal(theme, fileList, token), token);
                int left = dwell - (int)rested.ElapsedMilliseconds;
                if (left > 0) await Task.Delay(left, token);
                if (image == null) image = await Task.Run(() => fileList ? store.LoadFiles(theme, token) : store.Load(theme, token), token);
                if (image == null || token.IsCancellationRequested || request != pending || owner.IsDisposed || owner.Disposing) return;
                if (popup == null) popup = new PreviewWindow();
                store.Keep(theme, fileList, image);
                popup.Display(image, row, menus, owner, theme); image = null; browsing = true;
            } catch (OperationCanceledException) {
            } catch (Exception error) {
                // Hover failure leaves the menu usable. A later rollover can retry.
                System.Diagnostics.Trace.WriteLine("BetterIcon hover preview: " + error.Message);
            } finally {
                if (image != null) image.Dispose();
                if (request == pending) request = null;
                pending.Dispose();
            }
        }
        void CancelRequest()
        {
            var old = request; request = null;
            if (old != null) old.Cancel();
        }
        public void Clear()
        {
            CancelRequest(); current = null; browsing = false;
            if (popup != null) popup.ClearImage();
        }
        public void Dispose() { Clear(); if (popup != null) { popup.Dispose(); popup = null; } }

        sealed class PreviewWindow : Form
        {
            [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
            [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
            [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
            public bool IsShowing { get { return IsHandleCreated && IsWindowVisible(Handle); } }
            // Who made the pack stands under its artwork. A long name goes on in the next line.
            const TextFormatFlags CreditLines = TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix;
            Bitmap art;
            string credit = "";
            Rectangle content, named;
            public PreviewWindow()
            {
                FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None; DoubleBuffered = true;
                AccessibleRole = AccessibleRole.ToolTip;
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams {
                get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x0080 | 0x0020; return p; } // WS_EX_NOACTIVATE | TOOLWINDOW | TRANSPARENT
            }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x0084) { m.Result = (IntPtr)(-1); return; } // HTTRANSPARENT
                base.WndProc(ref m);
            }
            // A window already showing takes the new artwork where it is, without hiding first.
            public void Display(Bitmap image, Rectangle anchor, Rectangle[] beside, Control owner, ThemeEntry theme)
            {
                Bitmap old = art; art = image; AccessibleName = theme.DisplayName + " preview";
                if (old != null) old.Dispose();
                credit = String.IsNullOrWhiteSpace(theme.ListAuthor) ? "" : "Created by " + theme.ListAuthor; AccessibleDescription = credit;
                BackColor = SystemInformation.HighContrast ? SystemColors.Window : owner.BackColor;
                AppearancePalette palette = AppAppearance.PaletteOf(owner);
                ForeColor = SystemInformation.HighContrast ? SystemColors.WindowText : palette == null ? owner.ForeColor : palette.Muted; Font = owner.Font;
                float scale;
                using (var g = owner.CreateGraphics()) scale = g.DpiX / 96f;
                int pad = Math.Max(4, (int)Math.Round(6 * scale));
                Rectangle work = Screen.FromRectangle(anchor).WorkingArea;
                // A strip of one or two icons is narrower than most names: the window is as wide as for three then.
                int width = Math.Min(work.Width - 2 * pad, (int)Math.Round(Math.Max(art.Width, credit.Length > 0 ? 204 : 0) * scale)), gap = credit.Length > 0 ? pad / 2 : 0,
                    lines = credit.Length > 0 ? TextRenderer.MeasureText(credit, Font, new Size(width, Int32.MaxValue), CreditLines).Height : 0;
                scale = Math.Min(scale, Math.Min((float)width / art.Width, (work.Height - 2f * pad - gap - lines) / art.Height));
                Size size = new Size((int)Math.Round(art.Width * scale), (int)Math.Round(art.Height * scale));
                content = new Rectangle(new Point(pad + (width - size.Width) / 2, pad), size);
                named = new Rectangle(pad, content.Bottom + gap, width, lines);
                ClientSize = new Size(width + 2 * pad, named.Bottom + pad);
                // Form.Show enters WinForms activation handling and dismisses an open
                // menu. Show this input-transparent HWND without activating it.
                Place(anchor, beside); Invalidate(); Update();
            }
            // At the height of the row, beside the first of these areas that leaves room on its right or else on its left. Where none
            // does, below the row or above it.
            public void Place(Rectangle anchor, Rectangle[] beside)
            {
                Rectangle work = Screen.FromRectangle(anchor).WorkingArea;
                int x = anchor.Left + (anchor.Width - Width) / 2;
                int y = anchor.Bottom + 6;
                if (y + Height > work.Bottom) y = anchor.Top - Height - 6;
                foreach (Rectangle area in beside.Concat(new[] { anchor })) {
                    bool right = area.Right + 6 + Width <= work.Right;
                    if (!right && area.Left - 6 - Width < work.Left) continue;
                    x = right ? area.Right + 6 : area.Left - 6 - Width;
                    y = anchor.Top + (anchor.Height - Height) / 2;
                    break;
                }
                SetWindowPos(Handle, (IntPtr)(-1), Math.Max(work.Left, Math.Min(x, work.Right - Width)),
                    Math.Max(work.Top, Math.Min(y, work.Bottom - Height)), Width, Height, 0x0010 | 0x0040); // NOACTIVATE | SHOWWINDOW
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                if (art == null) return;
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                e.Graphics.DrawImage(art, content);
                if (credit.Length > 0) TextRenderer.DrawText(e.Graphics, credit, Font, named, ForeColor, CreditLines);
                ControlPaint.DrawBorder(e.Graphics, ClientRectangle, SystemInformation.HighContrast ? SystemColors.WindowText : SystemColors.ControlDark, ButtonBorderStyle.Solid);
            }
            public void ClearImage() { if (IsShowing) ShowWindow(Handle, 0); if (art != null) { art.Dispose(); art = null; } }
        }
    }
}
