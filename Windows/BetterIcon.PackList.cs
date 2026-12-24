// The published pack list as the worker's module reads it. The program carries this file, and in a source checkout the module compiles
// its own.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace BetterIcon.Windows
{
    // What a published artwork path is, and with Source, Blob and Hash a row of the list. Nothing changes one.
    public sealed class PackAsset
    {
        public string Group, Author, Name, File, Canonical, App, Source, Blob, Hash;
        public bool Expanded, Document, AppFiles, Beyond;
        internal PackAsset Row(string source, string blob, string hash) { PackAsset row = (PackAsset)MemberwiseClone(); row.Source = source; row.Blob = blob; row.Hash = hash; return row; }
    }
    // A pack of the list. A copy shares the tables, which nothing changes.
    public sealed class IconPack : ICloneable
    {
        public string Id, Name, Author, Pack, Folder, Revision, Signature, Path, Status = "Download";
        // Withdrawn: it was downloaded here, and the list no longer names it.
        public bool Expanded, Downloaded, UpdateAvailable, Withdrawn;
        public int IconCount, FileIconCount, PublishedFileIconCount;
        public OrderedDictionary Assets = new OrderedDictionary(StringComparer.OrdinalIgnoreCase);
        // Every file of an item is a candidate (Choices). The others name the first of them.
        public Hashtable FileIcons, AppFileIcons, FileIconChoices, AppFileIconChoices;
        // Of a pack that was found in a folder of artwork, whose files are chosen already: what was left out, with the cause of each.
        public IDictionary FileProblems;
        public string[] UnlistedFileIconApps, BeyondApps;
        public List<string> Rows = new List<string>();
        public object Clone() { return MemberwiseClone(); }
        // The name a published pack goes by. One that is its artist's whole folder has none of its own. The folder of a file type pack says
        // so, as Skewd_filetypes does. Its list does too.
        public static string Title(string name, string author) { return name == "Root" ? author : (name ?? "").EndsWith("_filetypes", StringComparison.Ordinal) ? name.Substring(0, name.Length - 10) : name; }
    }
    // The rules are those of the pack helper of the Mac and Linux apps (identify). The installed list, the refreshed one and the record
    // of each download name the same few thousand paths, so an answer is kept as long as the apps and file types stay the same.
    public sealed class PackList
    {
        static readonly Regex Refused = new Regex(@"[<>:""/\\|?*\x00-\x1f]|[. ]\z|^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|\z)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // In the order in which one of an icon's files is chosen.
        internal static readonly string[] Types = { ".svg", ".ico", ".webp", ".png" };
        readonly KnownApps apps;
        internal KnownApps Apps { get { return apps; } }
        readonly HashSet<string> formats;
        readonly Dictionary<string, PackAsset> assets = new Dictionary<string, PackAsset>(StringComparer.Ordinal);
        // extensions: the file types a pack can have an icon for.
        public PackList(KnownApps known, string[] extensions)
        {
            apps = known; formats = new HashSet<string>(extensions, StringComparer.OrdinalIgnoreCase);
            Known = FileFacts.Digest(Encoding.UTF8.GetBytes(known.OwnKeys + "\t" + String.Join("\n", extensions)));
        }
        // The apps and file types this reads with, as one value. A list holds the artwork of those that were known when it was made.
        public readonly string Known;

        static bool Allowed(string part) { return part.Length > 0 && part.Length <= 120 && !Refused.IsMatch(part); }
        // What a published path is, or null for one that is no artwork.
        public PackAsset Asset(string path)
        {
            PackAsset asset;
            return assets.TryGetValue(path, out asset) ? asset : assets[path] = Look(path);
        }
        PackAsset Look(string path)
        {
            string[] parts = path.Split('/');
            if (parts.Length < 2 || parts.Length > 4 || !parts.All(Allowed)) return null;
            // A folder at the top of the repository holds one author's packs. Those in an Expanded-Icons- folder are for people who
            // customize icons beyond ArtCraft's, and BetterIcon lists them only then. A folder of their own keeps them from versions
            // before 1.41, which take only a Craft-Icons- one.
            bool expanded = parts[0].StartsWith("Expanded-Icons-", StringComparison.Ordinal);
            string author = expanded ? parts[0].Substring(15) : parts[0].StartsWith("Craft-Icons-", StringComparison.Ordinal) ? parts[0].Substring(12) : "";
            string file = parts[parts.Length - 1], inside = parts[parts.Length - 2], type = Path.GetExtension(file).ToLowerInvariant(), stem = Path.GetFileNameWithoutExtension(file), app;
            if (author.Length == 0 || !Types.Contains(type)) return null;
            // A pack's Beyond folder holds its art for apps beyond ArtCraft's, each image named for its app: Beyond/Blender.png.
            // Versions before 1.39 take such a path for no artwork.
            bool document = inside == "FileTypes", beyond = inside == "Beyond", all = false;
            int depth = document || beyond ? parts.Length - 1 : parts.Length;
            // An expanded pack has a name of its own: art right in its author's folder would be the author's Root pack.
            if (depth < 2 || depth > 3 || (expanded && depth != 3)) return null;
            // The key of the app's name, whether or not the app is added on this PC, so that the answer never depends on which apps
            // are. Whose art it then is, Read decides.
            if (beyond) app = KnownApps.Key(stem);
            else if (!document) app = apps.Named(stem, true);
            else {
                // In FileTypes, an extension names one format. Any other name is that of an app's art for its files.
                app = stem.TrimStart('.').ToLowerInvariant();
                if (!formats.Contains("." + app)) { app = apps.OwnerOfFiles(stem, out beyond); all = true; }
            }
            if (app == null) return null;
            string name = app + (all ? "-files" : "") + type;
            return new PackAsset { Group = parts[0], Author = author, Expanded = expanded, Name = depth == 2 ? "Root" : parts[1], File = (document ? "FileTypes/" : beyond ? "Beyond/" : "") + name,
                Canonical = path.Substring(0, path.LastIndexOf('/') + 1) + name, App = app, Document = document, AppFiles = all, Beyond = beyond };
        }
        static bool Hex(string text, int length) { return text.Length == length && text.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')); }
        // The rows of a list for the files of a published tree, as GitHub names them: those that are a pack's artwork.
        public string[] Rows(IDictionary[] files)
        {
            SortedDictionary<string, string> rows = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (IDictionary file in files) {
                string mode = (string)file["mode"], path = (string)file["path"], blob = (string)file["sha"];
                PackAsset asset = (string)file["type"] != "blob" || (mode != "100644" && mode != "100755") ? null : Asset(path);
                if (asset == null) continue;
                long size = Convert.ToInt64(file["size"], CultureInfo.InvariantCulture);
                if (!Hex(blob, 40) || size <= 0 || size > 16 * 1024 * 1024) throw new InvalidDataException("Unsupported artwork in the published catalog.");
                if (rows.ContainsKey(asset.Canonical)) throw new InvalidDataException("Duplicate icon in the published catalog: " + asset.Canonical);
                rows.Add(asset.Canonical, String.Join("\t", blob, asset.Canonical, path, "-"));
            }
            if (rows.Count == 0) throw new InvalidDataException("The published pack list is empty.");
            return rows.Values.ToArray();
        }
        // The packs of a list, by their IDs. Its first line is its revision, and the refreshed list's also the installed list's. Then
        // comes a row for each file: the blob, the path as BetterIcon reads it, the published path and the checksum, or a dash.
        public OrderedDictionary Read(string[] lines, string state)
        {
            string[] first = lines.Length < 2 || lines.Length > 20000 ? new string[0] : lines[0].Split('\t');
            if (first.Length < 1 || first.Length > 2 || !first.All(part => Hex(part, 40))) throw new InvalidDataException("Invalid pack catalog.");
            OrderedDictionary packs = new OrderedDictionary(StringComparer.OrdinalIgnoreCase);
            foreach (string line in lines.Skip(1)) {
                string[] row = line.Split('\t');
                if (row.Length != 4 || !Hex(row[0], 40) || (row[3] != "-" && !Hex(row[3], 64))) throw new InvalidDataException("Invalid pack checksum.");
                PackAsset asset = Asset(row[2]);
                if (asset == null || asset.Canonical != row[1]) throw new InvalidDataException("Invalid artwork path in the pack catalog.");
                // An expanded pack's ID has the form of any pack's: the preview index takes no other.
                string group = "Craft-Icons-" + (asset.Author.Equals("OmegaDarling", StringComparison.OrdinalIgnoreCase) ? "Zach" : asset.Author), id = group + "/" + asset.Name;
                IconPack pack = (IconPack)packs[id];
                if (pack != null && pack.Expanded != asset.Expanded) {
                    // Two folders never make one pack. The name is the pack's that every version lists.
                    if (asset.Expanded) continue;
                    packs.Remove(id); pack = null;
                }
                if (pack == null) packs[id] = pack = new IconPack { Id = id, Name = asset.Name, Author = asset.Author, Pack = group, Expanded = asset.Expanded, Folder = asset.Group, Revision = first[0] };
                if (pack.Assets.Contains(asset.File)) throw new InvalidDataException("Duplicate artwork in the pack catalog.");
                pack.Assets[asset.File] = asset.Row(row[2], row[0], row[3]);
                pack.Rows.Add(line);
            }
            foreach (IconPack pack in packs.Values) Complete(pack, state);
            return packs;
        }
        void Complete(IconPack pack, string state)
        {
            PackAsset[] all = pack.Assets.Values.Cast<PackAsset>().ToArray();
            pack.Signature = FileFacts.Digest(Encoding.UTF8.GetBytes(String.Join("\n", all.OrderBy(asset => asset.File, StringComparer.Ordinal).Select(asset => asset.File + "\t" + asset.Blob))));
            pack.Path = Path.Combine(state, "downloads", pack.Signature, pack.Folder, pack.Name);
            // Art in the Beyond folder is an app's icon once the user has added the app. Until then the pack only names the app
            // (BeyondApps), so that the tray can offer to add it. For an ArtCraft app the Beyond folder is no place.
            pack.IconCount = all.Where(asset => !asset.Document && (!asset.Beyond || apps.IsCustom(asset.App))).Select(asset => asset.App).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            pack.BeyondApps = all.Where(asset => asset.Beyond && !apps.IsCustom(asset.App) && !apps.IsOwn(asset.App)).Select(asset => asset.App).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(app => app, StringComparer.CurrentCultureIgnoreCase).ToArray();
            // The apps whose art for all their files may also draw file types outside BetterIcon's list, sorted: every file of that art,
            // whatever its format, is published as <App>-files (KnownApps.OptsIn). A Komplett pack's app icon is that app's art for its
            // files too, and is never named so. The published names decide, so a download answers from its own record.
            pack.UnlistedFileIconApps = all.Where(asset => asset.AppFiles || (!asset.Document && pack.Pack == "Craft-Icons-Komplett")).GroupBy(asset => asset.App, StringComparer.OrdinalIgnoreCase)
                .Where(art => art.All(asset => asset.AppFiles && apps.OptsIn(Path.GetFileNameWithoutExtension(asset.Source), asset.App))).Select(art => art.Key).OrderBy(app => app, StringComparer.Ordinal).ToArray();
            SetFileIcons(pack);
            // Known before a download, so a pack can be listed as file artwork right away.
            pack.FileIconCount = pack.FileIcons.Count + pack.AppFileIcons.Count;
        }
        // The files of each file type and of each app's art for its files, where the pack is now (Path): in the order SVG, ICO, WebP, PNG,
        // so that answers before a download do not depend on the order of the rows. PackStore.Listed picks the usable one
        // afterwards.
        public void SetFileIcons(IconPack pack)
        {
            // Art for the files of an app beyond ArtCraft's counts once the user has added the app.
            PackAsset[] all = pack.Assets.Values.Cast<PackAsset>().Where(asset => asset.Document && (!asset.Beyond || apps.IsCustom(asset.App))).ToArray();
            Func<bool, Hashtable> choices = forApps => {
                Hashtable table = new Hashtable(StringComparer.OrdinalIgnoreCase);
                foreach (var item in all.Where(asset => asset.AppFiles == forApps).GroupBy(asset => forApps ? asset.App : "." + asset.App, StringComparer.OrdinalIgnoreCase))
                    table[item.Key] = item.Select(asset => Path.Combine(pack.Path, asset.File.Replace('/', '\\'))).OrderBy(file => Array.IndexOf(Types, Path.GetExtension(file).ToLowerInvariant())).ThenBy(file => file, StringComparer.CurrentCultureIgnoreCase).ToArray();
                return table;
            };
            Func<Hashtable, Hashtable> first = table => { Hashtable names = new Hashtable(StringComparer.OrdinalIgnoreCase); foreach (DictionaryEntry item in table) names[item.Key] = ((string[])item.Value)[0]; return names; };
            pack.FileIconChoices = choices(false); pack.AppFileIconChoices = choices(true);
            pack.FileIcons = first(pack.FileIconChoices); pack.AppFileIcons = first(pack.AppFileIconChoices);
        }
    }
}
