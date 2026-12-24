using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using BetterIcon.Tray;

static partial class PackEditionTests
{
    // The probe sends native row messages directly. Ignore queued physical mouse
    // messages for this disposable list so it can run without moving the user's mouse.
    sealed class FixturePointer : IMessageFilter
    {
        public IntPtr List;
        public bool PreFilterMessage(ref Message m)
        {
            return m.HWnd == List && (m.Msg == 0x0200 || m.Msg == 0x02A3 || m.Msg == 0x00A0);
        }
    }
    static bool VisiblePreview(object hover)
    {
        var popup = Field<Form>(hover, "popup");
        return popup != null && (bool)popup.GetType().GetProperty("IsShowing").GetValue(popup, null);
    }
    static void AwaitPreview(Func<bool> condition, string description)
    {
        var watch = Stopwatch.StartNew();
        while (!condition()) {
            Application.DoEvents(); Thread.Sleep(8);
            if (watch.Elapsed.TotalSeconds > 22) throw new Exception("Timed out: " + description);
        }
    }
    // The line under the artwork, when it is drawn there and stands whole within the window, or what is wrong with it.
    static string Credited(Form popup, Bitmap shot)
    {
        string credit = Field<string>(popup, "credit"); Rectangle art = Field<Rectangle>(popup, "content"), named = Field<Rectangle>(popup, "named");
        if (credit.Length == 0) return named.Height == 0 ? "" : "an empty line";
        if (named.Top < art.Bottom || !popup.ClientRectangle.Contains(named) || !popup.ClientRectangle.Contains(art)) return "outside: " + art + ", " + named + " in " + popup.ClientRectangle;
        int left = named.Right, right = 0, ink = 0;
        for (int y = named.Top; y < named.Bottom; y++) for (int x = 1; x < shot.Width - 1; x++) if (shot.GetPixel(x, y).ToArgb() != popup.BackColor.ToArgb()) { ink++; left = Math.Min(left, x); right = Math.Max(right, x); }
        return ink > 40 && left >= named.Left && right <= named.Right ? credit : "not drawn: " + ink + " points from " + left + " to " + right;
    }
    // Rolls over one row and returns a description of the strip it showed. key names the strip's row in the preview index.
    static string HoverPack(ComboBox combo, ThemeEntry target, string state, string source, bool lean, bool scroll = false, string key = null)
    {
        string shown = null;
        var before = File.ReadAllBytes(Path.Combine(state, "tray-preferences.json"));
        var previous = combo.SelectedItem;
        bool needed = target.NeedsDownload;
        int oldHeight = combo.DropDownHeight;
        bool integral = combo.IntegralHeight;
        if (scroll) combo.DropDownHeight = combo.ItemHeight * 4 + 2;
        var pointer = new FixturePointer { List = OpenRows(combo) };
        Application.AddMessageFilter(pointer);
        try {
            var hover = Field<object>(combo, "hover");
            IntPtr point = RowPoint(pointer.List, combo.Items.IndexOf(target));
            SendMessage(pointer.List, 0x0200, IntPtr.Zero, point);
            Check(Object.ReferenceEquals(Field<ThemeEntry>(hover, "current"), target) && !VisiblePreview(hover), "Native rollover waits before displaying the hovered row");
            AwaitPreview(() => VisiblePreview(hover), "decoded " + target.Name + " preview");
            var popup = Field<Form>(hover, "popup");
            var art = Field<Bitmap>(popup, "art");
            Check(art != null, "The preview retains its decoded artwork while the native dropdown is open");
            string previews = Path.Combine(source, "..", "PackPreviews");
            var entry = File.ReadLines(Path.Combine(previews, "catalog.tsv")).Select(l => l.Split('\t')).Single(f => f[0] == (key ?? target.Id));
            string largeIndex = Path.Combine(previews, "LargeApps", "catalog.tsv");
            var large = key == null && target.OffersAppIcons && File.Exists(largeIndex)
                ? File.ReadLines(largeIndex).Select(l => l.Split('\t')).SingleOrDefault(f => f[0] == target.Id && f[4] == entry[2])
                : null;
            Size expected = large != null ? new Size(240, 240) : new Size(entry[4].Split(',').Length * 70 - 6, 64);
            shown = String.Join(",", Enumerable.Range(0, (art.Width + 3) / 4).Select(i => art.GetPixel(i * 4, art.Height / 2).ToArgb().ToString("x8")));
            Check(art.Size == expected && popup.AccessibleName == target.DisplayName + " preview" &&
                  combo.DroppedDown && !popup.ContainsFocus, "The correct preview appears beside the open dropdown without taking focus");
            Check(Screen.FromRectangle(popup.Bounds).WorkingArea.Contains(popup.Bounds), "The hover preview fits within the display's working area");
            using (var shot = new Bitmap(popup.Width, popup.Height)) {
                popup.DrawToBitmap(shot, new Rectangle(Point.Empty, shot.Size));
                shot.Save(Path.Combine(state, "hover-window.png"));
                Check(target.ListAuthor.Length > 0 && Credited(popup, shot) == "Created by " + target.ListAuthor, "The preview names who made the pack under its artwork");
            }
            if (large != null) { entry = large; previews = Path.Combine(previews, "LargeApps"); }
            var cache = Path.Combine(state, "pack-previews", entry[2] + ".webp");
            Check(File.Exists(Path.Combine(previews, entry[1])) && !File.Exists(cache), "A rollover reads the image that ships with the app and downloads nothing");
            if (scroll) {
                int top = SendMessage(pointer.List, 0x018E, IntPtr.Zero, IntPtr.Zero).ToInt32();
                SendMessage(pointer.List, 0x0197, (IntPtr)(top > 1 ? top - 1 : top + 1), IntPtr.Zero);
                int hit = SendMessage(pointer.List, 0x01A9, IntPtr.Zero, point).ToInt32() & 0xffff;
                var next = (ThemeEntry)combo.Items[hit];
                Check(next != target && !next.IsDefault && Object.ReferenceEquals(Field<ThemeEntry>(hover, "current"), next) && !VisiblePreview(hover),
                    "Scrolling beneath a stationary pointer immediately hides the previous row's artwork");
                AwaitPreview(() => VisiblePreview(hover), "new row under the stationary pointer");
                Check(popup.AccessibleName == next.DisplayName + " preview", "The row scrolled under the pointer gets its own completed preview");
            }
            SendMessage(pointer.List, 0x02A3, IntPtr.Zero, IntPtr.Zero);
            Check(!VisiblePreview(hover) && Field<ThemeEntry>(hover, "current") == null, "Leaving the list immediately clears the preview");
            combo.DroppedDown = false;
            Check(Object.Equals(combo.SelectedItem, previous) && target.NeedsDownload == needed &&
                  File.ReadAllBytes(Path.Combine(state, "tray-preferences.json")).SequenceEqual(before), "Browsing preserves both selections and the full-pack download status");
        } finally {
            Application.RemoveMessageFilter(pointer); combo.DroppedDown = false;
            if (scroll) { combo.DropDownHeight = oldHeight; combo.IntegralHeight = integral; }
        }
        return shown;
    }
    static void PersonalHover(LauncherForm form, string state)
    {
        object store = Field<object>(form, "previewStore");
        Func<string, Color, ThemeIcon> icon = (name, color) => {
            string path = Path.Combine(state, name + ".png");
            using (var bmp = new Bitmap(32, 32)) using (var g = Graphics.FromImage(bmp)) {
                g.Clear(color); bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
            return new ThemeIcon { Application = name, Path = path };
        };
        var film = icon("FilmCraft", Color.Blue);
        var pack = new ThemeEntry { Managed = true, Icons = new[] { film, icon("CADCraft", Color.Red), icon("ArtCraftLauncher", Color.Lime), icon("AniCraft", Color.Yellow) } };
        Func<Bitmap> load = () => (Bitmap)store.GetType().GetMethod("Load").Invoke(store, new object[] { pack, CancellationToken.None });
        using (var preview = load()) {
            Check(preview.Width == 204 && preview.GetPixel(32, 32).ToArgb() == Color.Lime.ToArgb() &&
                preview.GetPixel(102, 32).ToArgb() == Color.Yellow.ToArgb() && preview.GetPixel(172, 32).ToArgb() == Color.Red.ToArgb(),
                "Personal previews select exactly three apps with ArtCraft Launcher first and the remaining apps alphabetically");
        }
        pack.Icons = new ThemeIcon[0]; pack.FileIcons = new Dictionary<string, string> { { ".fcproj", film.Path } };
        using (var preview = load()) Check(preview.Width == 64 && preview.GetPixel(32, 32).ToArgb() == Color.Blue.ToArgb(), "A file-only personal pack previews its own local artwork");
        // The file type list previews a pack's file artwork, never its app icons.
        pack.Icons = new[] { icon("CADCraft", Color.Red) };
        Func<Bitmap> loadFiles = () => (Bitmap)store.GetType().GetMethod("LoadFiles").Invoke(store, new object[] { pack, CancellationToken.None });
        using (var apps = load()) using (var files = loadFiles())
            Check(apps.Width == 64 && apps.GetPixel(32, 32).ToArgb() == Color.Red.ToArgb() && files.Width == 64 && files.GetPixel(32, 32).ToArgb() == Color.Blue.ToArgb(),
                "A personal pack previews its app icons in the app list and its file artwork in the file type list");
        // A pack the preview index does not list draws its own artwork, WebP included (fixture A1: an opaque red centre).
        if (!WebpArtwork.SystemDecoderAvailable) { Console.WriteLine("SKIP A local preview draws WebP artwork (no system WebP decoder)"); return; }
        string webp = Path.Combine(state, "PhotoCraft.webp");
        File.WriteAllBytes(webp, Convert.FromBase64String("UklGRoYAAABXRUJQVlA4WAoAAAAQAAAAHwAAHwAAQUxQSBQAAAABUNq2AZP/nw4sHCwiJoAZGv+td1ZQOCBMAAAA0AMAnQEqIAAgAADAEiWgAgAvwH4AfsB/gDK+UsIF+KQ22wf7OtcAAP7+ex//8gr//H8n//jjOf//azf//7eqPCwi1MICOKos6fgAAA=="));
        var unlisted = new ThemeEntry { Id = "Craft-Icons-Fixture/Unlisted WebP", Name = "Unlisted WebP", Pack = "Craft-Icons-Fixture", Icons = new[] { new ThemeIcon { Application = "PhotoCraft", Path = webp, PreviewPath = webp } } };
        using (var preview = (Bitmap)store.GetType().GetMethod("Load").Invoke(store, new object[] { unlisted, CancellationToken.None })) {
            Color centre = preview.GetPixel(32, 32);
            Check(preview.Width == 64 && centre.A == 255 && centre.R > 200 && centre.G < 90 && centre.B < 70, "A local preview draws WebP artwork");
        }
    }
    // The window by itself: a pack that names nobody has the artwork alone, and a name of 64 letters goes on in the next lines, also under a single icon.
    static void HoverCredits(LauncherForm form)
    {
        Type type = typeof(LauncherForm).Assembly.GetType("BetterIcon.Tray.PackHoverPreview+PreviewWindow");
        using (var popup = (Form)Activator.CreateInstance(type, true)) {
            Func<string, int, string> show = (author, width) => {
                var image = new Bitmap(width, 64); using (var g = Graphics.FromImage(image)) g.Clear(Color.Lime);
                type.GetMethod("Display").Invoke(popup, new object[] { image, new Rectangle(form.Left + 20, form.Top + 20, 80, 20), form, new ThemeEntry { Managed = true, Name = "Own", Author = author } });
                using (var shot = new Bitmap(popup.Width, popup.Height)) { popup.DrawToBitmap(shot, new Rectangle(Point.Empty, shot.Size)); return Credited(popup, shot); }
            };
            string plain = show(null, 204); Size alone = popup.ClientSize;
            string few = show("Zoe", 64); Size named = popup.ClientSize;
            string longest = new string('W', 64), many = show(longest, 64); Size tall = popup.ClientSize;
            Check(plain == "" && few == "Created by Zoe" && named.Width == alone.Width && named.Height > alone.Height, "A pack that names nobody shows its artwork alone, and a single icon leaves room for a name");
            Check(many == "Created by " + longest && tall.Width == named.Width && tall.Height > named.Height, "A long name goes on in the next lines");
        }
    }
    static void HoverRaces(LauncherForm form, ThemeEntry target, ThemeEntry other, string state, string source, bool lean)
    {
        var tmp = Path.Combine(state, "delayed-preview");
        var win = Directory.CreateDirectory(Path.Combine(tmp, "Windows")).FullName;
        File.WriteAllText(Path.Combine(win, "OnDemand.tsv"), "");
        File.Copy(Path.Combine(source, "PreviewArtworkRevision.txt"), Path.Combine(win, "PreviewArtworkRevision.txt"));
        string catalog = Path.GetFullPath(Path.Combine(source, "..", "PackPreviews", "catalog.tsv"));
        Directory.CreateDirectory(Path.Combine(tmp, "PackPreviews"));
        File.Copy(catalog, Path.Combine(tmp, "PackPreviews", "catalog.tsv"));
        string[] entry = File.ReadLines(catalog).Select(l => l.Split('\t')).Single(f => f[0] == target.Id);
        // The strip that ships with the app stands in for the server's answer.
        string good = Path.Combine(Path.GetDirectoryName(catalog), entry[1]);
        string isolated = Path.Combine(tmp, "state"), cache = Path.Combine(isolated, "pack-previews");
        var asm = typeof(LauncherForm).Assembly;
        using (var began = new ManualResetEventSlim()) using (var release = new ManualResetEventSlim()) {
            Action<Uri,string,int,CancellationToken> fetch = (uri, part, length, cancel) => {
                if (uri.AbsolutePath.EndsWith(entry[1])) {
                    began.Set(); if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
                    File.Copy(good, part); // Simulate a late response from a transfer that has already been canceled.
                } else File.WriteAllBytes(part, new byte[length]); // Correct size, wrong digest.
            };
            var store = Activator.CreateInstance(asm.GetType("BetterIcon.Tray.PackPreviewStore"), new object[] { win, isolated, fetch });
            using (var hover = (IDisposable)Activator.CreateInstance(asm.GetType("BetterIcon.Tray.PackHoverPreview"), new object[] { store, form })) {
                Action<ThemeEntry> over = t => hover.GetType().GetMethod("Hover").Invoke(hover, new object[] { t, new Rectangle(30, 30, 100, 20) });
                try {
                    over(target); AwaitPreview(() => began.IsSet, "delayed response");
                    Check(!VisiblePreview(hover), "No popup appears while a WebP is still downloading");
                    over(other); release.Set();
                    AwaitPreview(() => Field<CancellationTokenSource>(hover, "request") == null, "failed second response");
                    Check(!VisiblePreview(hover) && Directory.GetFiles(cache).Length == 0, "Late and corrupt responses leave no visible preview or partial cache");
                    over(target); AwaitPreview(() => VisiblePreview(hover), "retry after returning to the pack");
                    Check(Directory.GetFiles(cache, "*.webp").Length == 1, "Returning to a row retries and caches the completed preview");
                } finally { release.Set(); }
            }
        }
    }
}
