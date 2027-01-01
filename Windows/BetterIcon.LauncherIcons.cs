// ArtCraft Launcher shows a picture of the user's choice for an app where there is one (its Settings, Appearance, App icons).
// BetterIcon puts the icons there that ArtCraft's apps have here. The Launcher reads them as it starts.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using BetterIcon.Windows;

namespace BetterIcon.Tray
{
    public sealed class LauncherIcons
    {
        // What a PNG of BetterIcon's has after its header, a text that names the program. A picture without it is the user's own.
        static readonly byte[] Mark = Convert.FromBase64String("AAAAE3RFWHRTb2Z0d2FyZQBCZXR0ZXJJY29uuAljsA==");
        const int Header = 33, Side = 256;
        readonly object gate = new object();
        // record: the file that each picture was made from (ThumbnailCache.Stamp), by the app's ID.
        readonly string settings, pictures, record;
        readonly ShortcutPlaces places;
        // folder: the Launcher's own. places: the user's own shortcuts, and BetterIcon's records of them.
        public LauncherIcons(string folder, ShortcutPlaces own)
        {
            settings = Path.Combine(folder, "app.ron"); pictures = Path.Combine(folder, "app-icon-overrides");
            places = own; record = Path.Combine(own.State, "launcher-icons.json");
        }
        public static string Folder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"ai.storyteller.artcraft-launcher\data"); } }
        // The Launcher's ID of an app: craft-anything for Craft Anything.
        public static string Id(string name) { return name.Replace(' ', '-').ToLowerInvariant(); }
        string Picture(string id) { return Path.Combine(pictures, id + ".png"); }
        static bool IsOurs(string picture)
        {
            byte[] start = new byte[Header + Mark.Length];
            using (FileStream file = File.OpenRead(picture)) return file.Read(start, 0, start.Length) == start.Length && start.Skip(Header).SequenceEqual(Mark);
        }
        // What can't be read or written now holds up nothing else, and is tried again with the next change.
        static void Try(Action step)
        {
            try { step(); }
            catch (Exception error) {
                if (!(error is IOException || error is UnauthorizedAccessException || error is InvalidDataException)) throw;
                Trace.WriteLine("BetterIcon icons for ArtCraft Launcher: " + error.Message);
            }
        }

        // icons: the icon file of each app that has one of BetterIcon's now, by its ID. A picture that the user chose in the Launcher stays,
        // and one that they took away there comes back only when the app gets another icon.
        public void Give(IDictionary<string, string> icons)
        {
            lock (gate) {
                // The Launcher has never run here.
                if (!File.Exists(settings)) return;
                Dictionary<string, string> given = null;
                try { if (Directory.Exists(pictures) && File.Exists(record)) given = new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(File.ReadAllText(record)); }
                catch (Exception error) { Trace.WriteLine("BetterIcon icons for ArtCraft Launcher: " + error.Message); }
                given = given ?? new Dictionary<string, string>();
                bool changed = false;
                foreach (string id in given.Keys.Union(icons.Keys).ToArray()) {
                    string picture = Picture(id), icon, before;
                    icons.TryGetValue(id, out icon); given.TryGetValue(id, out before);
                    string stamp = ThumbnailCache.Stamp(icon);
                    if (stamp == before) continue;
                    Try(() => {
                        bool there = File.Exists(picture), own = there && !IsOurs(picture);
                        if (stamp == null) { if (there && !own) { Return(id); File.Delete(picture); } given.Remove(id); }
                        else if (own) return;
                        else { Draw(icon, picture); given[id] = stamp; }
                        changed = true;
                    });
                }
                if (changed) Try(() => Write(record, System.Text.Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(given))));
            }
        }
        static void Draw(string icon, string picture)
        {
            using (Bitmap image = LauncherForm.TryThumbnail(icon, Side, 0)) using (MemoryStream file = new MemoryStream()) {
                if (image == null) throw new IOException("Cannot draw " + icon);
                image.Save(file, ImageFormat.Png);
                byte[] png = file.ToArray();
                Write(picture, png.Take(Header).Concat(Mark).Concat(png.Skip(Header)).ToArray());
            }
        }
        // In one step, so that nobody reads half a file.
        static void Write(string path, byte[] bytes)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { File.WriteAllBytes(temporary, bytes); FileFacts.Put(temporary, path); }
            finally { File.Delete(temporary); }
        }

        // With "Update app shortcuts" the Launcher also puts a copy of its picture on the user's own shortcuts, as it starts. It keeps the
        // shortcut as it was, and the digest of what it made of it. One that was BetterIcon's is made that again before anybody judges
        // it: it has the same icon then, in all sizes. leaving: an app whose picture goes, all of whose shortcuts get back what they had.
        public void Return(string leaving = null)
        {
            lock (gate) Try(() => {
                string backups = Path.Combine(pictures, "shortcut-backups");
                if (!Directory.Exists(backups)) return;
                List<ShortcutRecord> records = ShortcutRecord.Read(places) ?? new List<ShortcutRecord>();
                ILookup<string, string> shortcuts = places.Roots.SelectMany(root => FileFacts.Find(root, new[] { ".lnk" }, false)).ToLookup(file => Id(Path.GetFileNameWithoutExtension(file.Name)), file => file.FullName);
                foreach (string written in Directory.GetFiles(backups, "*.written", SearchOption.AllDirectories)) {
                    string id = Path.GetFileName(Path.GetDirectoryName(written)), kept = written.Substring(0, written.Length - ".written".Length), picture = Picture(id);
                    foreach (string shortcut in shortcuts[id]) Try(() => {
                        if (!File.Exists(kept) || !File.Exists(picture) || !IsOurs(picture)) return;
                        string now = FileFacts.Digest(shortcut), before = FileFacts.Digest(kept);
                        if (!File.ReadAllLines(written).Contains(now) || (id != leaving && !records.Any(one => one.AppliedHash == before && one.Path.Equals(shortcut, StringComparison.OrdinalIgnoreCase)))) return;
                        NextShortcut.Restore(shortcut, kept, before, now); ShellLink.Notify(shortcut);
                    });
                }
            });
        }
    }

    public sealed partial class LauncherForm
    {
        // Null in a fixture that names no folder for it.
        readonly LauncherIcons launcherIcons;
        Task givingIcons = Task.FromResult(0);
        // An app that isn't on this PC has the applied pack's icon there, as it gets it here once it is installed.
        void GiveLauncherIcons()
        {
            if (launcherIcons == null || catalog == null || busy || IconsUnderWay || IsDisposed || Disposing) return;
            ThemeEntry theme = AppliedTheme(); string[] kept = KeptApps();
            var icons = new Dictionary<string, string>();
            foreach (string app in ArtCraftApps.Keys.Where(key => !ArtCraftApps.IsCustom(key))) {
                AppEntry[] here = catalog.Apps.Where(entry => entry.Application == app).ToArray();
                string icon = here.Length == 0 ? kept.Contains(app) ? null : AppliedArtwork(theme, new AppEntry { Application = app })
                    : here.Where(entry => !ShowsOwnIcon(entry) && !String.IsNullOrEmpty(entry.AppliedIconPath)).OrderBy(entry => entry.AppliedIconScope == "CurrentUser" ? 0 : 1).Select(entry => entry.AppliedIconPath).FirstOrDefault();
                if (icon != null) icons[LauncherIcons.Id(ArtCraftApps.Display(app))] = icon;
            }
            givingIcons = givingIcons.ContinueWith(earlier => launcherIcons.Give(icons), TaskScheduler.Default);
        }
    }
}
