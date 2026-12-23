using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using BetterIcon.Windows;
using SixLabors.ImageSharp.Formats.Png;

namespace BetterIcon.Tray
{
    public sealed class StoredPack
    {
        public string Id { get; set; }
        public string Revision { get; set; }
        public string Name { get; set; }
        public string Author { get; set; }
        public bool Removed { get; set; }
        public Dictionary<string, string> Icons { get; set; }
        public Dictionary<string, string> FileIcons { get; set; }
        // An app's art for file types outside BetterIcon's list, kept at import from FileTypes/<App>-files art, by app:
        // "<App>-files.<ext>" in the revision's FileTypes folder. Earlier versions ignore it, and a pack they stored has none.
        public Dictionary<string, string> UnlistedFileIcons { get; set; }
        // Icons and UnlistedFileIcons for the apps BetterIcon 1.31.0 and earlier do not know, such as StencilCraft and
        // the further apps of ArtCraft Launcher's catalog. Those versions refuse a library that names such an app in the
        // fields they read, so the art is kept here, where they do not look.
        public Dictionary<string, string> MoreIcons { get; set; }
        public Dictionary<string, string> MoreUnlistedFileIcons { get; set; }
    }
    public sealed class SharedPackMetadata
    {
        public string Name { get; set; }
        public string Author { get; set; }
        // The listed file types the pack has no artwork for although it carries their app's artwork for all of its files, so
        // an import leaves them without. Versions up to 1.36.2 ignore the key.
        public string[] ClearedFileTypes { get; set; }
    }
    public sealed class PackLibraryState
    {
        public const string AppPacks = "Packs", FilePacks = "FileOnlyPacks", FurtherPacks = "MorePacks";
        public List<StoredPack> Packs { get; private set; }
        // Older versions can still read the app packs when this library also contains file-only packs.
        public List<StoredPack> FileOnlyPacks { get; private set; }
        // Packs with art only for apps that BetterIcon 1.31.0 and earlier do not know. Those versions do not read this list.
        public List<StoredPack> MorePacks { get; private set; }
        public List<string> HiddenBundled { get; private set; }
        // Records that can't be used, as the file has them, by the list they are in. Each save writes them back.
        public Dictionary<string, List<object>> Unusable { get; private set; }
        public PackLibraryState() { Packs = new List<StoredPack>(); FileOnlyPacks = new List<StoredPack>(); MorePacks = new List<StoredPack>(); HiddenBundled = new List<string>(); Unusable = new Dictionary<string, List<object>>(); }
        public IEnumerable<StoredPack> AllPacks() { return Packs.Concat(FileOnlyPacks).Concat(MorePacks); }
        public List<StoredPack> List(string name) { return name == AppPacks ? Packs : name == FilePacks ? FileOnlyPacks : MorePacks; }
        public string Json()
        {
            var file = new Dictionary<string, object> { { "Schema", 1 } };
            foreach (string name in new[] { AppPacks, FilePacks, FurtherPacks })
                file[name] = List(name).Select(Marked).Concat(Unusable.ContainsKey(name) ? Unusable[name] : new List<object>()).ToArray();
            file["HiddenBundled"] = HiddenBundled;
            return new JavaScriptSerializer().Serialize(file);
        }
        // Versions up to 1.41.0 can't use the record of a pack that has only apps' art for all of their files: 1.32.0 to
        // 1.36.2 then read no pack at all. In the file, and only there, such a pack has an icon more, for no app and with no
        // image. Those versions keep the pack and show nothing of it.
        public const string FilesOnly = "filesOnly";
        static StoredPack Marked(StoredPack pack)
        {
            if (new[] { pack.Icons, pack.FileIcons, pack.MoreIcons }.Any(icons => icons != null && icons.Count > 0)) return pack;
            return new StoredPack { Id = pack.Id, Revision = pack.Revision, Name = pack.Name, Author = pack.Author, Removed = pack.Removed, Icons = pack.Icons, FileIcons = pack.FileIcons, UnlistedFileIcons = pack.UnlistedFileIcons,
                MoreIcons = new Dictionary<string, string> { { FilesOnly, FilesOnly + ".png" } }, MoreUnlistedFileIcons = pack.MoreUnlistedFileIcons };
        }
    }
    // The files BetterIcon keeps for itself: the settings, the list of personal packs, and the records of changed file icons.
    static class SavedFile
    {
        // The text of a file, or null where there is none. One that another program has open is tried again for two seconds.
        public static string Read(string path)
        {
            for (int attempt = 0; ; attempt++) {
                try { return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null; }
                catch (FileNotFoundException) { return null; }
                catch (DirectoryNotFoundException) { return null; }
                catch (IOException) { if (attempt == 40) throw; }
                catch (UnauthorizedAccessException) { if (attempt == 40) throw; }
                Thread.Sleep(50);
            }
        }
        // The new text is on the disk before it takes the old file's place, so after a power cut one of the two is there whole.
        // kept: where the old file goes when it is not to be lost.
        public static void Write(string path, string text, string kept = null)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                byte[] bytes = new UTF8Encoding(false).GetBytes(text);
                using (FileStream stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
                if (File.Exists(path)) File.Replace(temporary, path, kept); else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        // The name a file that can't be read is kept under beside its own, such as library.damaged-2026-12-16.json.
        public static string DamagedName(string path)
        {
            string stem = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path)) + ".damaged-" + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string name = stem + Path.GetExtension(path);
            for (int number = 2; File.Exists(name); number++) name = stem + "-" + number.ToString(CultureInfo.InvariantCulture) + Path.GetExtension(path);
            return name;
        }
        // Whether another one of it lies beside the file: a damaged one that was kept, or one that somebody moved aside or
        // copied, under whatever name has this file's in it. What it names may be named nowhere else. alone: the file has its
        // folder to itself but for its lock, so any other file there counts. The rest of a save that was cut off does not, also
        // under the name Windows gives a file while it puts another in its place (~RF).
        public static bool AnotherBeside(string path, bool alone = false)
        {
            string folder = Path.GetDirectoryName(path), file = Path.GetFileName(path), stem = Path.GetFileNameWithoutExtension(path);
            return Directory.Exists(folder) && Directory.GetFiles(folder).Select(Path.GetFileName).Any(name => (alone || name.IndexOf(stem, StringComparison.OrdinalIgnoreCase) >= 0) &&
                !name.Equals(file, StringComparison.OrdinalIgnoreCase) && !name.Equals(stem + ".lock", StringComparison.OrdinalIgnoreCase) && !Regex.IsMatch(name, @"([.-][a-f0-9]{32}|~RF[a-f0-9]+)\.tmp\z", RegexOptions.IgnoreCase));
        }
    }
    // The apps BetterIcon gives icons to: the apps of ArtCraft Launcher's catalog, ArtCraft Launcher itself, and FontCraft,
    // which is no ArtCraft app but which BetterIcon also knows. Use adds the further apps ArtCraft Launcher's own catalog
    // names. An app's key is its name without spaces, as packs, records and preferences name it. The tray tells its
    // workers the further apps (BETTERICON_APPS, one name per line), as the Mac and Linux apps tell the pack helper.
    // The lists of apps and file types main had at the last refresh or background check, which the worker keeps beside
    // the pack list (Update-PublishedLists): Windows/ArtCraftApps.json and Windows/ProjectFileTypes.json as published.
    // BetterIcon adds what its own lists lack, so an app or a file type ArtCraft brings out needs an entry on main and
    // no new BetterIcon. Nothing here changes an entry BetterIcon has: its own lists come first, and a published entry
    // is taken only in the form below. They are another process's files and are read as such.
    public sealed class PublishedLists
    {
        public readonly List<string> Names = new List<string>();
        public readonly List<ProjectFormat> Formats = new List<ProjectFormat>();
        public const int MoreFormats = 256;
        const long Largest = 1024 * 1024;
        // File types a system runs, installs or follows when one is opened, on Windows, macOS or Linux. A published list
        // never adds one: a pack's art on such a file would make it look like a document. Every app has the same list
        // (BlockedFileTypes in the module, blockedTypes in the pack helper, BLOCKED_TYPES on Linux, Lists.blocked on the Mac).
        public static readonly HashSet<string> Blocked = new HashSet<string>(new[] { ".exe", ".com", ".scr", ".pif", ".cpl", ".msi", ".msp", ".msc", ".bat",
            ".cmd", ".ps1", ".psm1", ".psd1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".reg", ".inf", ".lnk", ".url", ".appref-ms",
            ".application", ".gadget", ".jar", ".dll", ".sys", ".ocx", ".drv", ".efi", ".appx", ".appxbundle", ".msix", ".msixbundle", ".app", ".command",
            ".tool", ".pkg", ".mpkg", ".dmg", ".workflow", ".scpt", ".scptd", ".applescript", ".terminal", ".kext", ".plugin", ".prefpane", ".webloc",
            ".inetloc", ".fileloc", ".sh", ".bash", ".zsh", ".csh", ".ksh", ".fish", ".desktop", ".run", ".appimage", ".flatpakref", ".flatpakrepo", ".snap",
            ".deb", ".rpm", ".service", ".py", ".pyw", ".pl", ".rb" }, StringComparer.OrdinalIgnoreCase);
        static readonly Regex Extension = new Regex(@"^\.[a-z0-9][a-z0-9_+-]{0,23}\z", RegexOptions.CultureInvariant);
        // A file class a published entry may name: one of an ArtCraft app's own, which all carry "craft" in their name, as
        // Photocraft.Image does. No class of Windows or of another program's is ever one.
        static readonly Regex ClassName = new Regex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,79}\z", RegexOptions.CultureInvariant);
        public static string Folder(string state) { return String.IsNullOrEmpty(state) ? null : Path.Combine(state, "pack-catalog", "published"); }
        static bool Class(string name) { return name != null && ClassName.IsMatch(name) && name.IndexOf("craft", StringComparison.OrdinalIgnoreCase) >= 0; }
        static bool Type(string key) { return key != null && Extension.IsMatch(key) && !Blocked.Contains(key); }
        // The name of each entry of a list of apps, in its order. Text that is no such list has none.
        public static List<string> AppNames(string text)
        {
            var names = new List<string>();
            object[] entries;
            try { entries = new JavaScriptSerializer { MaxJsonLength = (int)Largest * 2 }.DeserializeObject(text ?? "") as object[]; }
            catch (ArgumentException) { return names; }
            catch (InvalidOperationException) { return names; }
            foreach (object entry in entries ?? new object[0]) {
                var fields = entry as Dictionary<string, object>;
                object name;
                if (fields != null && fields.TryGetValue("Name", out name) && name is string && names.Count < 4096) names.Add((string)name);
            }
            return names;
        }
        // The text of a file the worker wrote: a file of its own, no link, and no longer than a list can be.
        static string Text(string path)
        {
            try {
                FileInfo file = new FileInfo(path);
                if (!file.Exists || (file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0 || file.Length > Largest) return null;
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
                    if (stream.Length > Largest) return null;
                    using (StreamReader reader = new StreamReader(stream, Encoding.UTF8)) return reader.ReadToEnd();
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (System.Security.SecurityException) { return null; }
        }
        // What the folder holds, as it is published. ArtCraftApps.Use and ProjectFormat.Use decide what of it is taken.
        public static PublishedLists Read(string folder)
        {
            var lists = new PublishedLists();
            if (String.IsNullOrEmpty(folder)) return lists;
            string apps = Text(Path.Combine(folder, "ArtCraftApps.json"));
            if (apps != null) lists.Names.AddRange(AppNames(apps));
            string types = Text(Path.Combine(folder, "ProjectFileTypes.json"));
            if (types == null) return lists;
            try {
                ProjectFormat[] formats = new JavaScriptSerializer { MaxJsonLength = (int)Largest * 2 }.Deserialize<ProjectFormat[]>(types);
                if (formats != null && formats.Length <= 4096) lists.Formats.AddRange(formats.Where(format => format != null));
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return lists;
        }
        // A published format as BetterIcon takes it, or null: a file type of the right form that it does not list yet and
        // that Windows does not run, for an app it knows, with file classes that are an ArtCraft app's own and a fallback
        // it already lists. Its extensions join the ones seen.
        public static ProjectFormat Accept(ProjectFormat format, HashSet<string> seen)
        {
            if (format == null || !Type(format.Key) || seen.Contains(format.Key) || format.Application == null || !ArtCraftApps.Keys.Contains(format.Application)) return null;
            string[] classes = format.ProgIds ?? new string[0], aliases = format.Aliases ?? new string[0];
            Dictionary<string, string> shared = format.Shared ?? new Dictionary<string, string>();
            if (classes.Length > 16 || aliases.Length > 16 || shared.Count > 16 || !classes.All(Class) || !shared.Keys.All(Class) ||
                !shared.Values.All(app => app != null && ArtCraftApps.Keys.Contains(app))) return null;
            if (aliases.Any(alias => !Type(alias) || seen.Contains(alias)) || aliases.Distinct(StringComparer.OrdinalIgnoreCase).Count() != aliases.Length ||
                aliases.Contains(format.Key, StringComparer.OrdinalIgnoreCase)) return null;
            if (format.Fallback != null && !seen.Contains(format.Fallback)) return null;
            seen.Add(format.Key);
            foreach (string alias in aliases) seen.Add(alias);
            return new ProjectFormat { Key = format.Key, Application = format.Application, ProgIds = classes.ToArray(), Aliases = aliases.ToArray(),
                Fallback = format.Fallback, Native = format.Native, Shared = new Dictionary<string, string>(shared) };
        }
        // Everything of a format that BetterIcon uses, to tell whether the further formats changed.
        public static string Describe(ProjectFormat format)
        {
            return String.Join("|", new[] { format.Key, format.Application, format.Native ? "native" : "", format.Fallback ?? "", String.Join(",", format.ProgIds),
                String.Join(",", format.Aliases), String.Join(",", format.Shared.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "=" + pair.Value)) });
        }
    }
    public static class ArtCraftApps
    {
        // The apps BetterIcon 1.31.0 and earlier know.
        public static readonly string[] Legacy = { "PhotoCraft", "VectorCraft", "FilmCraft", "LightCraft", "PdfCraft", "EffectCraft", "AniCraft", "DesignCraft", "FigCraft", "TextureCraft", "MaterialCraft", "SoundCraft", "WordCraft", "DeckCraft", "CADCraft", "GridCraft", "CraftAnything", "SolidCraft", "MailCraft", "ArtCraftLauncher" };
        public const int MoreApps = 64;
        public const string Variable = "BETTERICON_APPS";
        // The form a further app's name must have: up to four words of ASCII letters and digits, the first starting with
        // a letter, with "Craft" in it, as ArtCraft names its apps. The pack helper checks the same.
        static readonly Regex Form = new Regex(@"^[A-Za-z][A-Za-z0-9]*(?: [A-Za-z0-9]+){0,3}\z", RegexOptions.CultureInvariant);
        static readonly Regex Excluded = new Regex(@"(^|[^0-9a-z])(uninstall|uninstaller|remove|setup|help|documentation)([^0-9a-z]|\z)", RegexOptions.CultureInvariant);
        // BetterIcon's own apps: the names in ArtCraftApps.json, which the build embeds, in its order. It is the one list
        // every platform's build carries, and the one a newer copy on main adds apps to (PublishedLists).
        static readonly string[] Builtin = LoadBuiltin();
        static string[] LoadBuiltin()
        {
            using (Stream stream = typeof(ArtCraftApps).Assembly.GetManifestResourceStream("BetterIcon.ArtCraftApps.json"))
            using (StreamReader reader = new StreamReader(stream)) {
                string[] names = PublishedLists.AppNames(reader.ReadToEnd()).Where(name => name.Length <= 40 && Form.IsMatch(name)).ToArray();
                if (names.Length == 0 || names.Length > 256) throw new InvalidDataException("The list of ArtCraft apps is missing or damaged.");
                return names;
            }
        }
        sealed class App
        {
            public string Key, Name;
            // A name, folded as AppNames.Fold folds, of the app or of its art: the name's words with any spaces, underscores
            // or hyphens between them, as in ArtCraft_Launcher, then nothing or a separator and more.
            public Regex Art;
            // The stem of FileTypes art that draws every file type the app opens, listed or not: the name, exactly one ASCII
            // space, underscore, dot or hyphen, then "files". It is the shared helper's rule (craftApp.files in
            // Shared/packstore/catalog.go). Never \s: in .NET it also takes Unicode spaces, which the helper refuses.
            public Regex Files;
            // An app the user added, beyond ArtCraft's: any program, told by its whole name. It has no patterns.
            public bool Custom;
            // For one of several added apps with one name: the name and the place of its program.
            public string Title;
        }
        static readonly object gate = new object();
        static App[] apps = Make(Builtin);
        static string[] keys = apps.Select(app => app.Key).ToArray(), further = new string[0];
        // The apps the user added, as they were given and as they are in use. Neither changes once it is here: a worker is told
        // of them on a thread of its own.
        static AddedApp[] custom = new AddedApp[0], used = new AddedApp[0];
        // Apps beyond ArtCraft's, which the user adds in Settings: any program, by the name its shortcut has. The key of
        // one is its name's ASCII letters and digits in lower case, which is also how a pack names its art. A pack's image is
        // the app's when its own letters and digits are the key, in any case: the whole name, so "PhotoCraft with Roodini" is
        // that app and never PhotoCraft, and "Blender 4" is not Blender. Lower case, so that Blender's shortcut and a pack's
        // blender.png name one app, and no two keys differ by case alone.
        // The key never says whose a shortcut is: Notepad and Notepad++ have the same letters. A shortcut is the app's when it
        // has the letters of its name and starts one of its programs (AddedApp.Programs, ProgramIdentity).
        public const int MoreCustom = 64;
        public const string CustomVariable = "BETTERICON_CUSTOM_APPS";
        static readonly Regex KeyForm = new Regex(@"^[A-Za-z][A-Za-z0-9]{0,39}\z", RegexOptions.CultureInvariant);
        public static string Letters(string name)
        {
            StringBuilder letters = new StringBuilder();
            foreach (char c in name ?? "") if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) letters.Append(c);
            return letters.ToString();
        }
        // What an added app's key is made of: the name's letters and digits, with "App" in front of a digit, since a key
        // starts with a letter (7-Zip is App7Zip). A name without any goes by its other characters.
        static string Spelled(string name)
        {
            string letters = Letters(name);
            if (letters.Length == 0) return Codes(name);
            return letters[0] >= '0' && letters[0] <= '9' ? "App" + letters : letters;
        }
        // The other characters of a name, composed and in lower case: u and four hex digits for each of the first eight UTF-16
        // units past ASCII, so that a name of U+5FAE and U+4FE1 is u5faeu4fe1. A dotted capital I becomes the two characters
        // Unicode's own lower case gives it.
        static string Codes(string name)
        {
            string text;
            try { text = (name ?? "").Normalize(NormalizationForm.FormC).Replace("\u0130", "i\u0307").ToLowerInvariant(); }
            // Half of a surrogate pair is no text to compose, and names no app.
            catch (ArgumentException) { return ""; }
            return String.Concat(text.Where(c => c >= '\u0080').Take(8).Select(c => "u" + ((int)c).ToString("x4", CultureInfo.InvariantCulture)));
        }
        // The key an added app of this name gets, or null for a name that can be no app's: one that is empty, longer than
        // 64 characters, with a space at either end or a control character, with more than 40 letters and digits, or with
        // none and no other character past ASCII either.
        public static string CustomKey(string name)
        {
            if (String.IsNullOrEmpty(name) || name.Length > 64 || name != name.Trim() || name.Any(Char.IsControl)) return null;
            string key = Spelled(name).ToLowerInvariant();
            return KeyForm.IsMatch(key) ? key : null;
        }
        // The added apps in use, by the names they were added under.
        public static string[] Custom { get { return Current().Where(app => app.Custom).Select(app => app.Name).ToArray(); } }
        public static bool IsCustom(string key) { return Current().Any(app => app.Custom && app.Key == key); }
        // The added apps in use, with their keys and the programs each one is.
        public static AddedApp[] Added { get { lock (gate) return used; } }
        // Whether a name has the letters of an added app's name. They are not always the app's key: a second app with the same
        // ones has a key of its own.
        public static bool IsNamed(string name, string key)
        {
            App app = Current().FirstOrDefault(a => a.Custom && a.Key == key);
            return app != null && CustomKey(name) == CustomKey(app.Name);
        }
        // The key of the first added app that a shortcut of this name can be, or null. Its program says whether it is that app.
        public static string MatchAdded(string name)
        {
            App[] added = Current().Where(app => app.Custom).ToArray();
            string letters = added.Length == 0 ? null : CustomKey(name);
            App found = letters == null ? null : added.FirstOrDefault(app => CustomKey(app.Name) == letters);
            return found == null ? null : found.Key;
        }
        // The form of an added app's key, as CustomKey and FreeKey make it.
        public static bool IsAddedKey(string key) { return key != null && KeyForm.IsMatch(key) && key == key.ToLowerInvariant(); }
        // The key of an app that is added now: the letters of its name, and for a second app with the same ones those and "also2",
        // "also3" and so on. No published pack has an icon by such a key. Null for a name that can be no app's.
        public static string FreeKey(string name, ICollection<string> taken)
        {
            string letters = CustomKey(name), key = letters;
            for (int number = 2; key != null && taken.Contains(key); number++) {
                string end = "also" + number.ToString(CultureInfo.InvariantCulture);
                key = letters.Substring(0, Math.Min(letters.Length, 40 - end.Length)) + end;
            }
            return key;
        }
        // Sets the apps the user added by their names alone, for which a shortcut of exactly the name is the app's.
        public static bool UseCustom(IEnumerable<string> names) { return UseAdded((names ?? new string[0]).Select(name => new AddedApp { Name = name })); }
        // Sets the apps the user added. One whose name can be no app's, one whose key an ArtCraft app or an earlier one has, and
        // any past the 64th is left out. Returns whether they changed. The workers are told as of the further apps.
        public static bool UseAdded(IEnumerable<AddedApp> added)
        {
            AddedApp[] chosen = (added ?? new AddedApp[0]).Where(app => app != null && app.Name != null).Select(app => new AddedApp { Key = app.Key, Name = app.Name,
                Programs = app.Programs == null ? null : app.Programs.Where(program => program != null).Select(program => new AddedProgram { Target = program.Target, Arguments = program.Arguments }).ToArray() }).ToArray();
            lock (gate) {
                if (chosen.Select(Describe).SequenceEqual(custom.Select(Describe))) return false;
                custom = chosen; Rebuild();
            }
            Environment.SetEnvironmentVariable(CustomVariable, String.Join("\n", Custom));
            return true;
        }
        static string Describe(AddedApp app)
        {
            return app.Key + "\0" + app.Name + "\0" + (app.Programs == null ? "?" : String.Join("\0", app.Programs.Select(program => program.Target + "\0" + program.Arguments)));
        }
        // With the gate held: ArtCraft's apps, then the added ones that none of them and no earlier one stands in for.
        static void Rebuild()
        {
            App[] own = Make(Builtin.Concat(further));
            HashSet<string> seen = new HashSet<string>(own.Select(app => app.Key), StringComparer.OrdinalIgnoreCase);
            List<App> added = new List<App>();
            List<AddedApp> records = new List<AddedApp>();
            foreach (AddedApp app in custom) {
                string key = CustomKey(app.Name);
                if (key != null && IsAddedKey(app.Key)) key = app.Key;
                if (added.Count >= MoreCustom || key == null || !seen.Add(key)) continue;
                added.Add(new App { Key = key, Name = app.Name, Custom = true });
                records.Add(new AddedApp { Key = key, Name = app.Name, Programs = app.Programs });
            }
            foreach (AddedApp[] same in records.GroupBy(app => app.Name, StringComparer.OrdinalIgnoreCase).Select(group => group.ToArray()).Where(group => group.Length > 1)) {
                // Two scripts of one Python differ in the options alone. An app whose programs are not known has only its key.
                AddedProgram[] first = same.Select(one => (one.Programs ?? new AddedProgram[0]).FirstOrDefault() ?? new AddedProgram { Target = "", Arguments = one.Key }).ToArray();
                string[] places = LaunchEntries.Places(first.Select(program => program.Target).ToArray(), first.Select(program => String.IsNullOrEmpty(program.Arguments) ? program.Target : program.Arguments).ToArray());
                for (int i = 0; i < same.Length; i++) added[records.IndexOf(same[i])].Title = same[i].Name + " (" + places[i] + ")";
            }
            apps = own.Concat(added).ToArray(); keys = apps.Select(app => app.Key).ToArray(); used = records.ToArray();
        }
        static string Key(string name) { return name.Replace(" ", ""); }
        static App[] Make(IEnumerable<string> list)
        {
            return list.Select(name => {
                string spelling = String.Join("[ _-]*", name.Split(' ').Select(word => Regex.Escape(word.ToLowerInvariant())));
                return new App { Key = Key(name), Name = name, Art = new Regex("^" + spelling + @"(?:[ _.-].*)?\z", RegexOptions.CultureInvariant),
                    Files = new Regex("^" + spelling + @"[ _.-]files\z", RegexOptions.CultureInvariant) };
            }).ToArray();
        }
        static App[] Current() { lock (gate) return apps; }
        public static string[] Keys { get { lock (gate) return keys; } }
        public static string[] Further { get { lock (gate) return further; } }
        // How lists name an app, such as ArtCraft Launcher and Craft Anything with their space.
        public static string Display(string key)
        {
            App app = Current().FirstOrDefault(a => a.Key == key);
            return app == null ? key : app.Name;
        }
        // The same for lists, which can have two added apps of one name: each then says where its program is.
        public static string Title(string key)
        {
            App app = Current().FirstOrDefault(a => a.Key == key);
            return app == null ? key : app.Title ?? app.Name;
        }
        // The key of the app a name names, folded as AppNames.Fold folds, or null. When two apps' names match, as a name of
        // one word would within a longer one, the longer name wins.
        public static string Match(string folded)
        {
            App best = null;
            foreach (App app in Current()) if (!app.Custom && (best == null || app.Key.Length > best.Key.Length) && app.Art.IsMatch(folded)) best = app;
            return best == null ? null : best.Key;
        }
        // Whether a key, in any case, is that of one of ArtCraft's apps.
        public static bool IsArtCraft(string key) { return Current().Any(app => !app.Custom && String.Equals(app.Key, key, StringComparison.OrdinalIgnoreCase)); }
        // The ArtCraft app that the stem of an image's name starts with, or null. A name with a word such as uninstall or help
        // in it is no app's, as in the catalog.
        public static string MatchArt(string stem)
        {
            string folded = AppNames.Fold(stem);
            return Excluded.IsMatch(folded) ? null : Match(folded);
        }
        // The app whose art for all of its files a FileTypes stem names, or null: the app's whole name, one ASCII space,
        // underscore, dot or hyphen, then "files", in any case. What stands before them says whose it is, so "PhotoCraft with
        // Roodini-files" is not PhotoCraft's. The app need not be added here. An ArtCraft app's own name comes first.
        public static string MatchFiles(string stem)
        {
            string folded = AppNames.Fold(stem);
            if (!Regex.IsMatch(folded, @"^.+[ _.-]files\z", RegexOptions.CultureInvariant | RegexOptions.Singleline)) return null;
            App own = Current().FirstOrDefault(app => !app.Custom && app.Files.IsMatch(folded));
            if (own != null) return own.Key;
            string key = CustomKey(stem.Substring(0, stem.Length - 6));
            return key == null || IsArtCraft(key) ? null : key;
        }
        // Sets the apps: the built-in ones, then each further name, as ArtCraft Launcher's catalog names them. A name of
        // the wrong form, one without "Craft", one with an excluded word and one that is already an app, ignoring case and
        // spaces, is left out, as is any name past the 64th. Returns whether the apps changed. Each worker the tray starts
        // from then on is told the further apps in its request (WorkerRequest.Apps), since an elevated one does not inherit
        // this process's environment; the environment tells any other process it starts.
        public static bool Use(IEnumerable<string> extra)
        {
            HashSet<string> seen = new HashSet<string>(Builtin.Select(Key), StringComparer.OrdinalIgnoreCase);
            List<string> chosen = new List<string>();
            foreach (string name in extra ?? new string[0]) {
                if (chosen.Count >= MoreApps || name == null || name.Length > 40 || !Form.IsMatch(name) || name.IndexOf("Craft", StringComparison.Ordinal) < 0 ||
                    Excluded.IsMatch(AppNames.Fold(name)) || !seen.Add(Key(name))) continue;
                chosen.Add(name);
            }
            lock (gate) {
                if (chosen.SequenceEqual(further)) return false;
                further = chosen.ToArray(); Rebuild();
            }
            Environment.SetEnvironmentVariable(Variable, String.Join("\n", chosen));
            // An ArtCraft app that is new may have taken an added app's place.
            Environment.SetEnvironmentVariable(CustomVariable, String.Join("\n", Custom));
            return true;
        }
        // Where ArtCraft Launcher keeps its signed catalog of ArtCraft's apps, as JSON that holds the catalog's TOML text.
        public static string DefaultCatalog()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return String.IsNullOrEmpty(local) ? null : Path.Combine(local, "ArtCraft Launcher", "launcher-catalog.json");
        }
        const long LargestCatalog = 8L * 1024 * 1024;
        // The name of each app in the catalog's TOML, in its order: the name key of each [[apps]] table, a plain string.
        // Keys of the app's own tables, such as [apps.releases.stable], are not the app's.
        public static List<string> CatalogAppNames(string text)
        {
            List<string> found = new List<string>();
            string current = null; bool inside = false; int count = 0;
            foreach (string raw in (text ?? "").Split('\n')) {
                if (++count > 200000) break;
                string line = raw.Trim();
                if (line.StartsWith("[", StringComparison.Ordinal)) {
                    if (current != null) found.Add(current);
                    current = null; inside = line == "[[apps]]";
                    continue;
                }
                if (!inside || current != null) continue;
                Match match = Regex.Match(line, @"^name\s*=\s*""([^""\\]*)""\s*(?:#.*)?\z", RegexOptions.CultureInvariant);
                if (match.Success) current = match.Groups[1].Value;
            }
            if (current != null) found.Add(current);
            return found;
        }
        // The names of the apps in ArtCraft Launcher's catalog, or none when there is none. It is another program's file:
        // a link or a file larger than a catalog can be gives no names, and whatever goes wrong with it gives none. Use
        // checks each name.
        public static List<string> CatalogNames(string path)
        {
            try {
                if (String.IsNullOrEmpty(path)) return new List<string>();
                FileInfo file = new FileInfo(path);
                if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0 || file.Length > LargestCatalog) return new List<string>();
                byte[] data;
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
                    if (stream.Length > LargestCatalog) return new List<string>();
                    data = new byte[stream.Length]; int read = 0;
                    while (read < data.Length) { int n = stream.Read(data, read, data.Length - read); if (n <= 0) break; read += n; }
                    if (read != data.Length) return new List<string>();
                }
                var document = new JavaScriptSerializer { MaxJsonLength = (int)LargestCatalog * 2 }.DeserializeObject(new UTF8Encoding(false, true).GetString(data)) as Dictionary<string, object>;
                object catalog;
                return document != null && document.TryGetValue("catalog", out catalog) && catalog is string ? CatalogAppNames((string)catalog) : new List<string>();
            }
            catch (Exception error) {
                System.Diagnostics.Trace.WriteLine("BetterIcon could not read ArtCraft Launcher's catalog: " + error.Message);
                return new List<string>();
            }
        }
    }
    // Personal artwork never enters the repository or a distributable build.
    // Revisions are immutable: a preview can still apply the exact files it showed.
    public sealed class PackLibrary
    {
        public static string[] Applications { get { return ArtCraftApps.Keys; } }
        const int MaxImageBytes = 16 * 1024 * 1024;
        const long MaxPackBytes = 128L * 1024 * 1024;
        const int MaxMetadataBytes = 16 * 1024;
        // The description a shared pack has. Each stored pack has one beside its images, so the list can be made again with the
        // packs' names. Versions up to 1.36.2 write none, so it can be missing, or say what a pack was called before.
        const string MetadataFile = "bettericon-pack.json";
        // An empty file in the folder of a pack the user removed, for as long as something still uses images of it: a list that
        // is made again does without that pack.
        const string RemovedFile = "removed";
        // Why an item of a personal pack is left out. It follows the item's name.
        public const string LostImage = "The image is missing or can't be read. Edit the pack to choose it again.";
        const string HeldImage = "Another program may have the image open. Close that program, then export again.";
        // The name of a pack whose own went with the list.
        public const string LostName = "Recovered icon pack";
        static readonly string[] ImageTypes = { ".png", ".ico", ".svg" };
        public string Root { get; private set; }
        string Manifest { get { return Path.Combine(Root, "library.json"); } }
        public PackLibrary(string root) { Root = Path.GetFullPath(root); UnusablePacks = new string[0]; }
        // The packs left out at the last look at the list because their record can't be used, by name, or "" without one.
        public string[] UnusablePacks { get; private set; }
        // What became of a list that could not be read or was gone, for the person to be told. Null when there is nothing new.
        string news;
        public string TakeNews() { string told = news; news = null; return told; }
        // The list was made again since BetterIcon started. Which of a pack's folders are still in use is then a guess.
        bool renewed;
        static bool GuidName(string value) { return value != null && Regex.IsMatch(value, @"^[a-f0-9]{32}\z"); }
        public static void RegularPath(string path)
        {
            string current = Path.GetFullPath(path);
            while (!String.IsNullOrEmpty(current)) {
                if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0 && BetterIcon.Windows.ShellLink.IsRedirectedPath(current))
                    throw new IOException("Linked files or folders are not supported: " + current);
                current = Path.GetDirectoryName(current);
            }
        }
        // The list's text, or null where there is none. BetterIcon writes no list longer than this.
        string ListText()
        {
            RegularPath(Manifest);
            return File.Exists(Manifest) && new FileInfo(Manifest).Length > 2 * 1024 * 1024 ? "" : SavedFile.Read(Manifest);
        }
        // The list of packs. One that can't be read as a list, or that is gone while packs' folders are there, is made again from
        // what is left of it and from the folders, and a damaged one is kept under another name. saving: the lock is held for a
        // change, which must not go ahead when that fails. For a look the packs found again do for now.
        PackLibraryState Read(bool saving)
        {
            string text = ListText();
            bool whole;
            PackLibraryState state = Parse(text, out whole);
            if (whole) { TellFolders(state, saving); return state; }
            bool made = FindPacks(state), found = state.AllPacks().Any(pack => !pack.Removed);
            if (text == null && !found) return state;
            if (!saving) {
                // Whatever held the lock may have made the list again itself, so it is read once more.
                try { using (Lock()) return Read(true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                news = "BetterIcon can't read the list of your icon packs (library.json) and can't replace it either. Nothing was changed.";
                return state;
            }
            string kept = text == null ? null : SavedFile.DamagedName(Manifest);
            SavedFile.Write(Manifest, state.Json(), kept);
            renewed = true;
            news = (text == null ? "The list of your icon packs was missing. " : "The list of your icon packs was damaged. ")
                + (found ? "BetterIcon made a new one from their artwork." : "BetterIcon found no artwork of theirs, so the new list is empty.")
                + (made ? " Packs you removed earlier can be in it again." : "")
                + (state.AllPacks().Any(pack => pack.Name.StartsWith(LostName, StringComparison.Ordinal)) ? " A pack whose name is lost is called " + LostName + "; Edit pack... gives it another." : "")
                + (kept == null ? "" : " The damaged file is kept as " + Path.GetFileName(kept) + ".");
            return state;
        }
        // The packs a text names. A record that can't be used costs only its own pack, which is left out and stays in the list as
        // it is. whole: the text is a list of packs. Of any other text, whatever can still be read is taken.
        static PackLibraryState Parse(string text, out bool whole)
        {
            PackLibraryState state = new PackLibraryState();
            JavaScriptSerializer json = new JavaScriptSerializer();
            Dictionary<string, object> file = null;
            whole = false;
            try { file = json.DeserializeObject(text ?? "") as Dictionary<string, object>; }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            if (file == null) return state;
            object schema, value;
            whole = file.TryGetValue("Schema", out schema) && schema is int && (int)schema == 1 && file.TryGetValue(PackLibraryState.AppPacks, out value) && value is object[];
            HashSet<string> ids = new HashSet<string>();
            foreach (string list in new[] { PackLibraryState.AppPacks, PackLibraryState.FilePacks, PackLibraryState.FurtherPacks }) {
                // The lists that came later can be missing from an earlier version's file.
                if (!file.TryGetValue(list, out value) || value == null) continue;
                if (!(value is object[])) { whole = false; continue; }
                foreach (object record in (object[])value) {
                    StoredPack pack = null;
                    try { pack = json.ConvertToType<StoredPack>(record); }
                    // The serializer throws whatever the conversion of a value of the wrong type throws.
                    catch (Exception error) { System.Diagnostics.Trace.WriteLine("BetterIcon personal pack record: " + error.Message); }
                    if (pack != null && Usable(pack) && ids.Add(pack.Id)) {
                        if (pack.MoreIcons != null) pack.MoreIcons.Remove(PackLibraryState.FilesOnly);
                        state.List(list).Add(pack); continue;
                    }
                    if (!state.Unusable.ContainsKey(list)) state.Unusable[list] = new List<object>();
                    state.Unusable[list].Add(record);
                }
            }
            if (file.TryGetValue("HiddenBundled", out value) && value is object[]) state.HiddenBundled.AddRange(((object[])value).OfType<string>());
            return state;
        }
        static bool Usable(StoredPack pack)
        {
            if (!GuidName(pack.Id) || !GuidName(pack.Revision) || String.IsNullOrWhiteSpace(pack.Name) || pack.Icons == null ||
                !new[] { pack.Icons, pack.FileIcons, pack.MoreIcons, pack.UnlistedFileIcons, pack.MoreUnlistedFileIcons }.Any(icons => icons != null && icons.Keys.Any(key => key != PackLibraryState.FilesOnly))) return false;
            Func<string, bool> known = app => Applications.Contains(app);
            // Art for an app that is no app any more, as when ArtCraft Launcher's catalog stopped naming it, is skipped.
            Func<string, bool> named = app => app.Length <= 40 && Regex.IsMatch(app, @"^[A-Za-z][A-Za-z0-9]*\z");
            return Named(pack.Icons, known, app => app) && Named(pack.FileIcons, ProjectFormat.IsKey, key => key.Substring(1)) && Named(pack.MoreIcons, named, app => app) &&
                Named(pack.UnlistedFileIcons, known, app => app + UnlistedStem) && Named(pack.MoreUnlistedFileIcons, named, app => app + UnlistedStem);
        }
        // Whether each item is one of its kind and names its image as SaveBytes does.
        static bool Named(Dictionary<string, string> icons, Func<string, bool> item, Func<string, string> stem)
        {
            return icons == null || icons.All(icon => icon.Key != null && item(icon.Key) && ImageTypes.Any(type => icon.Value == stem(icon.Key) + type));
        }
        static bool Linked(FileSystemInfo item) { return (item.Attributes & FileAttributes.ReparsePoint) != 0 && ShellLink.IsRedirectedPath(item.FullName); }
        // The folders BetterIcon made in this one, each named by an ID the way it writes one. A link is none.
        static string[] Folders(string parent)
        {
            return !Directory.Exists(parent) ? new string[0] : new DirectoryInfo(parent).GetDirectories().Where(folder => GuidName(folder.Name) && !Linked(folder))
                .Select(folder => folder.FullName).OrderBy(path => path, StringComparer.Ordinal).ToArray();
        }
        // The images in a revision's folder, by the exact form of the names SaveBytes gives them, each with its item. Any other
        // file is not BetterIcon's, and neither is one behind a link.
        static Dictionary<string, string> StoredImages(string revision)
        {
            var images = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string folder in new[] { revision, Path.Combine(revision, "FileTypes") }) {
                DirectoryInfo made = new DirectoryInfo(folder);
                if (!made.Exists || Linked(made)) continue;
                foreach (FileInfo file in made.GetFiles()) {
                    if (!ImageTypes.Contains(file.Extension) || Linked(file)) continue;
                    Match name = Regex.Match(Path.GetFileNameWithoutExtension(file.Name), folder == revision ? @"^(?<app>[A-Za-z][A-Za-z0-9]{0,39})\z" : @"^(?:(?<all>[A-Za-z][A-Za-z0-9]{0,39})-files|(?<type>[a-z0-9][a-z0-9_+-]{0,23}))\z", RegexOptions.CultureInvariant);
                    if (name.Success) images[file.FullName] = name.Groups["app"].Success ? name.Value : name.Groups["all"].Success ? SharedFileArt + name.Groups["all"].Value : "." + name.Value;
                }
            }
            return images;
        }
        // When the images of a revision were written: the time of each.
        static DateTime[] Written(string revision) { return StoredImages(revision).Keys.Select(File.GetLastWriteTimeUtc).ToArray(); }
        // Makes a pack again for each folder that no readable record names, and answers whether it made any. The revision in use
        // is the one whose images were written last, unless its description is empty: then its save was cut off. A version up to
        // 1.36.2 that stored it left it none. The pack then goes by the last name there is.
        bool FindPacks(PackLibraryState state)
        {
            bool made = false;
            state.Unusable.Clear();
            HashSet<string> ids = new HashSet<string>(state.AllPacks().Select(pack => pack.Id));
            foreach (string folder in Folders(Root)) {
                if (ids.Contains(Path.GetFileName(folder)) || IsRemoved(folder)) continue;
                var revisions = Folders(folder).Select(path => new { Path = path, Images = StoredImages(path), About = Description(path) }).Where(revision => revision.Images.Count > 0)
                    .OrderBy(revision => !IsCutOff(revision.Path)).ThenBy(revision => revision.Images.Keys.Max(image => File.GetLastWriteTimeUtc(image))).ToArray();
                if (revisions.Length == 0) continue;
                var used = revisions.Last();
                SharedPackMetadata about = revisions.Select(revision => revision.About).LastOrDefault(found => found != null) ?? new SharedPackMetadata { Name = LostName, Author = "" };
                StoredPack pack = new StoredPack { Id = Path.GetFileName(folder), Revision = Path.GetFileName(used.Path), Name = FreeName(about.Name, state), Author = about.Author, Icons = new Dictionary<string, string>(), FileIcons = new Dictionary<string, string>() };
                foreach (var image in used.Images) if (!image.Value.StartsWith(".", StringComparison.Ordinal) || ProjectFormat.IsKey(image.Value)) Assign(pack, image.Value, Path.GetFileName(image.Key));
                if (Usable(pack)) { Add(state, pack); made = true; }
            }
            return made;
        }
        static bool IsCutOff(string revision) { FileInfo description = new FileInfo(Path.Combine(revision, MetadataFile)); return description.Exists && description.Length == 0; }
        // Whether a pack's folder says that the user removed it. Images written since say that the pack was in the list again, as
        // when a version up to 1.36.2 ran with an older list.
        static bool IsRemoved(string folder)
        {
            string mark = Path.Combine(folder, RemovedFile);
            DateTime marked = File.GetLastWriteTimeUtc(mark);
            return File.Exists(mark) && Folders(folder).SelectMany(Written).All(written => written <= marked);
        }
        // A name no personal pack has yet, made from this one.
        static string FreeName(string stem, PackLibraryState state) { return FreeName(stem, state.AllPacks().Where(pack => !pack.Removed).Select(pack => pack.Name)); }
        public static string FreeName(string stem, IEnumerable<string> taken)
        {
            string name = stem.Substring(0, Math.Min(64, stem.Length));
            for (int number = 2; taken.Any(other => other.Equals(name, StringComparison.OrdinalIgnoreCase)); number++) {
                string suffix = " (" + number + ")";
                name = stem.Substring(0, Math.Min(64 - suffix.Length, stem.Length)) + suffix;
            }
            return name;
        }
        // Each list is one that the versions that read it can read: a pack with art only for apps 1.31.0 does not know stays out
        // of the two lists it reads.
        static void Add(PackLibraryState state, StoredPack pack)
        {
            (pack.Icons.Count > 0 ? state.Packs : pack.FileIcons.Count > 0 ? state.FileOnlyPacks : state.MorePacks).Add(pack);
        }
        // Notes an item's image. Art for an app that BetterIcon 1.31.0 does not know goes where that version does not look.
        static void Assign(StoredPack pack, string item, string file)
        {
            string unlisted = item.StartsWith(SharedFileArt, StringComparison.Ordinal) ? item.Substring(SharedFileArt.Length) : null;
            bool legacy = ArtCraftApps.Legacy.Contains(unlisted ?? item);
            if (unlisted != null && legacy) (pack.UnlistedFileIcons = pack.UnlistedFileIcons ?? new Dictionary<string, string>())[unlisted] = file;
            else if (unlisted != null) (pack.MoreUnlistedFileIcons = pack.MoreUnlistedFileIcons ?? new Dictionary<string, string>())[unlisted] = file;
            else if (item.StartsWith(".", StringComparison.Ordinal)) pack.FileIcons[item] = file;
            else if (legacy) pack.Icons[item] = file;
            else (pack.MoreIcons = pack.MoreIcons ?? new Dictionary<string, string>())[item] = file;
        }
        string Folder(StoredPack pack) { return Path.Combine(Root, pack.Id, pack.Revision); }
        static SharedPackMetadata Description(string revision)
        {
            try { using (Stream input = File.OpenRead(Path.Combine(revision, MetadataFile))) return ReadMetadata(ReadLimited(input, MaxMetadataBytes)); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
        }
        // Has the packs' folders say what a whole list says, for the day it can't be read: what each pack is called, and which
        // ones the user removed. A version up to 1.36.2 changes the list alone. locked: the library is held for a change.
        void TellFolders(PackLibraryState state, bool locked)
        {
            Func<StoredPack, string> home = pack => Path.Combine(Root, pack.Id), mark = pack => Path.Combine(home(pack), RemovedFile);
            try {
                StoredPack[] outdated = state.AllPacks().Where(pack => pack.Removed ? Directory.Exists(home(pack)) && !IsRemoved(home(pack))
                    : File.Exists(mark(pack)) || (Directory.Exists(Folder(pack)) && !IsDescribed(pack))).ToArray();
                if (outdated.Length == 0) return;
                if (!locked) {
                    // A look waits for nothing. The next one tells them as well.
                    bool whole;
                    using (Lock(0)) { state = Parse(ListText(), out whole); if (whole) TellFolders(state, true); }
                    return;
                }
                foreach (StoredPack pack in outdated) {
                    if (!pack.Removed) { File.Delete(mark(pack)); if (Directory.Exists(Folder(pack))) Describe(pack); continue; }
                    File.WriteAllBytes(mark(pack), new byte[0]);
                    File.SetLastWriteTimeUtc(mark(pack), Folders(home(pack)).SelectMany(Written).Concat(new[] { DateTime.UtcNow }).Max());
                }
            }
            // The list itself is fine, whatever is wrong with the folders.
            catch (Exception error) { System.Diagnostics.Trace.WriteLine("BetterIcon pack folders: " + error.Message); }
        }
        bool IsDescribed(StoredPack pack)
        {
            try { return File.ReadAllText(Path.Combine(Folder(pack), MetadataFile), Encoding.UTF8) == DescriptionText(pack.Name, pack.Author, null); }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
        // Without its description a pack works as well. Only its name would be lost with the list.
        void Describe(StoredPack pack)
        {
            try { SavedFile.Write(Path.Combine(Folder(pack), MetadataFile), DescriptionText(pack.Name, pack.Author, null)); }
            catch (IOException error) { System.Diagnostics.Trace.WriteLine("BetterIcon pack description: " + error.Message); }
            catch (UnauthorizedAccessException error) { System.Diagnostics.Trace.WriteLine("BetterIcon pack description: " + error.Message); }
        }
        // Deletes the artwork that a removal or an edit left behind, also under an earlier version, as far as the list tells: every
        // revision of a pack the user removed, and of a pack in the list those stored before the one in use, once that one has
        // all of its images. Any other can be
        // all that is left of a pack that was lost with its list, or of a later edit where an older list was put back, so it
        // stays. files and revisions: the images, and the revisions as <id>/<revision>, that something else still refers to.
        // Nothing is deleted where the list leaves a doubt, or while another file beside it may name more. Answers how many
        // images went.
        public int RemoveUnused(ICollection<string> files, ICollection<string> revisions)
        {
            if (!Directory.Exists(Root)) return 0;
            int count = 0;
            using (Lock()) {
                bool whole;
                PackLibraryState state = Parse(ListText(), out whole);
                if (!whole || state.Unusable.Count > 0 || renewed || SavedFile.AnotherBeside(Manifest, true)) return 0;
                TellFolders(state, true);
                Dictionary<string, StoredPack> packs = state.AllPacks().ToDictionary(pack => pack.Id);
                foreach (string home in Folders(Root)) {
                    string id = Path.GetFileName(home);
                    StoredPack pack;
                    bool removed = packs.TryGetValue(id, out pack) ? pack.Removed : IsRemoved(home);
                    if (pack == null && !removed) continue;
                    // An earlier revision can hold the only good copy of an image that this pack has lost.
                    if (!removed && Items(pack).Values.Any(image => !ImageIsWhole(Path.Combine(Folder(pack), image)))) continue;
                    // With no image left in the revision in use, nothing tells which ones are earlier.
                    DateTime since = removed ? DateTime.MaxValue : Written(Folder(pack)).DefaultIfEmpty(DateTime.MinValue).Min();
                    foreach (string revision in Folders(home)) {
                        if (revisions.Contains(id + "/" + Path.GetFileName(revision)) || Written(revision).DefaultIfEmpty(DateTime.MinValue).Max() >= since) continue;
                        foreach (string image in StoredImages(revision).Keys.Where(image => !files.Contains(image, StringComparer.OrdinalIgnoreCase)).ToArray())
                            try { File.Delete(image); count++; }
                            // In use: the next clean-up tries again.
                            catch (IOException) { }
                            catch (UnauthorizedAccessException) { }
                        if (StoredImages(revision).Count == 0) RemoveOwn(Path.Combine(revision, MetadataFile));
                        RemoveEmpty(Path.Combine(revision, "FileTypes")); RemoveEmpty(revision);
                    }
                    if (Folders(home).Length == 0) RemoveOwn(Path.Combine(home, RemovedFile));
                    RemoveEmpty(home);
                }
            }
            return count;
        }
        static void RemoveOwn(string file)
        {
            try { File.Delete(file); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        static void RemoveEmpty(string folder)
        {
            try { if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        const string UnlistedStem = "-files";
        // In the files given to Save: an app's art for file types outside BetterIcon's list, beside its app icon and formats.
        public static string UnlistedKey(string application) { return SharedFileArt + application; }
        static string UnlistedApp(string key) { return key != null && key.StartsWith(SharedFileArt, StringComparison.Ordinal) && Applications.Contains(key.Substring(SharedFileArt.Length)) ? key.Substring(SharedFileArt.Length) : null; }
        // Whether a pack can have art under this key: an app's, a listed file type's, or an app's art for its other file types.
        static bool IsItem(string key) { return Applications.Contains(key) || ProjectFormat.IsKey(key) || UnlistedApp(key) != null; }
        // The folder of a ZIP or a pack folder that holds art for apps beyond ArtCraft's, each image named by its app's key
        // (ArtCraftApps.CustomKey): Beyond/Blender.png. Versions before 1.39 leave the folder alone.
        public const string BeyondFolder = "Beyond";
        static readonly Regex BeyondKey = new Regex(@"^[A-Za-z][A-Za-z0-9]{0,39}\z", RegexOptions.CultureInvariant);
        // Whether a key that is no item's here can be an app's art all the same: the app is not added on this PC.
        static bool IsBeyond(string key) { return key != null && BeyondKey.IsMatch(key) && !Applications.Contains(key); }
        // The same for such an app's art for its files, FileTypes/<key>-files.
        static bool IsBeyondFiles(string key) { return key != null && key.StartsWith(SharedFileArt, StringComparison.Ordinal) && IsBeyond(key.Substring(SharedFileArt.Length)); }
        // An app's own icon, as against art for a file type.
        static bool IsAppKey(string key) { return !key.StartsWith(".", StringComparison.Ordinal) && !key.StartsWith(SharedFileArt, StringComparison.Ordinal); }
        // The name of an item's image in its folder, without its extension.
        static string Stem(string key) { return key.StartsWith(SharedFileArt, StringComparison.Ordinal) ? key.Substring(SharedFileArt.Length) + UnlistedStem : key.TrimStart('.'); }
        // Every item of a stored pack by its key, with its image's path below the revision's folder.
        static Dictionary<string, string> Items(StoredPack pack)
        {
            var items = new Dictionary<string, string>();
            foreach (var icons in new[] { pack.Icons, pack.MoreIcons }) foreach (var icon in icons ?? new Dictionary<string, string>()) items[icon.Key] = icon.Value;
            foreach (var icon in pack.FileIcons ?? new Dictionary<string, string>()) items[icon.Key] = Path.Combine("FileTypes", icon.Value);
            foreach (var icons in new[] { pack.UnlistedFileIcons, pack.MoreUnlistedFileIcons }) foreach (var icon in icons ?? new Dictionary<string, string>()) items[UnlistedKey(icon.Key)] = Path.Combine("FileTypes", icon.Value);
            return items;
        }
        // Whether FileTypes art for an app opts in to file types outside BetterIcon's list: the stem of its file name is the
        // app's name, then exactly one ASCII space, underscore, dot or hyphen, then "files". Letters match in any case, as the
        // shared helper's craftApp.files and the catalog's Test-UnlistedFileArtName match them (Go's case folding, which also
        // takes the Kelvin sign for k and the long s for s). A name of several words, such as ArtCraft Launcher, may be split
        // by spaces, underscores or hyphens. A Unicode space, a format label (PhotoCraft-PSD) or more text
        // (PhotoCraft-files-v2) never counts.
        public static bool UnlistedFileArtName(string stem, string application)
        {
            string app = String.IsNullOrEmpty(stem) ? null : ArtCraftApps.MatchFiles(stem);
            return app != null && app == application;
        }
        // Held for each change of the list, and while unused artwork goes, which happens beside the user's work. So one waits for
        // the other, for ten seconds at most.
        FileStream Lock(int attempts = 200)
        {
            RegularPath(Root); Directory.CreateDirectory(Root);
            string path = Path.Combine(Root, "library.lock"); RegularPath(path);
            for (int attempt = 0; ; attempt++) {
                try { return File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException) { if (attempt >= attempts) throw; }
                Thread.Sleep(50);
            }
        }
        // Whether each stored image is whole, by its stamp, as first looked at: every look at the list asks.
        static readonly ConcurrentDictionary<string, bool> wholeImages = new ConcurrentDictionary<string, bool>();
        static bool ImageIsWhole(string path)
        {
            // BetterIcon stored no link.
            try { RegularPath(path); }
            catch (IOException) { return false; }
            catch (System.ComponentModel.Win32Exception) { return false; }
            try {
                string stamp = ThumbnailCache.Stamp(path);
                return stamp != null && wholeImages.GetOrAdd(stamp, key => ArtworkFile.Problem(path) == null);
            }
            // Another program has it open: nothing is known to be wrong with it.
            catch (IOException) { return File.Exists(path); }
            catch (UnauthorizedAccessException) { return File.Exists(path); }
        }
        // An image that is missing or damaged costs only its own item, which the pack then names as left out.
        ThemeEntry Theme(StoredPack pack)
        {
            List<LeftOutItem> leftOut = new List<LeftOutItem>();
            Func<Dictionary<string, string>, string, string, Func<string, string>, Dictionary<string, string>> stored = (items, folder, kind, key) => {
                var found = new Dictionary<string, string>();
                foreach (var item in (items ?? found).Where(p => p.Key.StartsWith(".", StringComparison.Ordinal) || Applications.Contains(p.Key))) {
                    string path = Path.Combine(Folder(pack), folder, item.Value);
                    if (ImageIsWhole(path)) found[item.Key] = path;
                    else leftOut.Add(new LeftOutItem { Item = ItemName(key(item.Key)), Key = key(item.Key), Reason = LostImage, Kind = kind });
                }
                return found;
            };
            ThemeIcon[] icons = stored(pack.Icons, "", "App", app => app).Concat(stored(pack.MoreIcons, "", "App", app => app))
                .Select(p => new ThemeIcon { Application = p.Key, Path = p.Value }).ToArray();
            var documents = stored(pack.FileIcons, "FileTypes", "File", type => type);
            var unlisted = stored(pack.UnlistedFileIcons, "FileTypes", "File", UnlistedKey).Concat(stored(pack.MoreUnlistedFileIcons, "FileTypes", "File", UnlistedKey)).ToDictionary(p => p.Key, p => p.Value);
            // Art for apps that are no app here: kept, and theirs once they are added. What of it is lost is named too, by the
            // app's key, which is all that tells the app.
            Func<Dictionary<string, string>, bool, Dictionary<string, string>> others = (items, art) => {
                var found = new Dictionary<string, string>();
                foreach (var item in (items ?? found).Where(p => IsBeyond(p.Key))) {
                    string path = Path.Combine(Folder(pack), art ? "FileTypes" : "", item.Value);
                    if (ImageIsWhole(path)) found[item.Key] = path;
                    else leftOut.Add(new LeftOutItem { Item = item.Key + (art ? " files" : ""), Reason = LostImage, Kind = art ? "File" : "App", OtherApp = art ? UnlistedKey(item.Key) : item.Key });
                }
                return found;
            };
            var beyond = others(pack.MoreIcons, false); var beyondFiles = others(pack.MoreUnlistedFileIcons, true);
            return new ThemeEntry { Id = "User/" + pack.Id + "/" + pack.Revision, LibraryId = pack.Id, Managed = true, Name = pack.Name, Author = pack.Author, Pack = "Personal", IconCount = icons.Length, Icons = icons, FileIcons = documents,
                UnlistedFileIcons = unlisted, BeyondIcons = beyond, BeyondFileIcons = beyondFiles, LeftOut = leftOut.ToArray() };
        }
        public ThemeEntry[] VisibleThemes(IEnumerable<ThemeEntry> bundled)
        {
            PackLibraryState state = Read(false);
            UnusablePacks = state.Unusable.Values.SelectMany(records => records).Select(record => record as Dictionary<string, object> ?? new Dictionary<string, object>())
                .Where(record => !record.ContainsKey("Removed") || !Object.Equals(record["Removed"], true))
                .Select(record => record.ContainsKey("Name") && record["Name"] is string ? ((string)record["Name"]).Trim() : "").Select(name => name.Length > 64 ? name.Substring(0, 64) : name).ToArray();
            return bundled.Where(t => !state.HiddenBundled.Contains(t.Id)).Concat(state.AllPacks().Where(p => !p.Removed).Select(Theme)).ToArray();
        }
        // lost: the items of the edited pack whose image is missing or damaged and that the user did not take out of it. They stay
        // in the pack until they get another image. Null for all that the library itself finds. cleared: the items the user took
        // out of it. An app that is not added here can only lose its art so: the pack keeps the rest of such art unasked.
        public ThemeEntry Save(string name, IDictionary<string, string> files, string editId, string author = null, IEnumerable<string> lost = null, IEnumerable<string> cleared = null)
        {
            Dictionary<string, byte[]> images = new Dictionary<string, byte[]>();
            Dictionary<string, string> extensions = new Dictionary<string, string>();
            HashSet<string> looked = new HashSet<string>(), worn = new HashSet<string>(lost ?? new string[0]);
            foreach (var entry in files) {
                if (!IsItem(entry.Key) && !IsBeyond(entry.Key) && !IsBeyondFiles(entry.Key)) throw new ArgumentException("Unsupported icon target: " + entry.Key);
                string extension = Path.GetExtension(entry.Value).ToLowerInvariant();
                // An image of the pack's own that was lost since the pack was listed costs only its own item, as the others do.
                bool own = editId != null && entry.Value.StartsWith(Path.Combine(Root, editId) + "\\", StringComparison.OrdinalIgnoreCase) && Path.GetFileNameWithoutExtension(entry.Value) == Stem(entry.Key);
                if (own && !ImageIsWhole(entry.Value)) { worn.Add(entry.Key); continue; }
                RegularPath(entry.Value);
                if (new FileInfo(entry.Value).Length > MaxImageBytes) throw new IOException("Each icon must be smaller than 16 MB.");
                byte[] bytes = File.ReadAllBytes(entry.Value);
                if (own && ImageProblem(bytes, extension) != null) { worn.Add(entry.Key); continue; }
                images.Add(entry.Key, bytes); extensions.Add(entry.Key, extension);
                if (own) looked.Add(entry.Key);
            }
            return SaveBytes(name, images, extensions, editId, author, looked, (item, image) => worn.Contains(item) || (lost == null && !ImageIsWhole(image)), new HashSet<string>(cleared ?? new string[0]), new HashSet<byte[]>());
        }
        static string Label(string value, string field, bool required)
        {
            value = (value ?? "").Trim();
            if ((required && value.Length == 0) || value.Length > 64 || value.Any(Char.IsControl)) throw new ArgumentException(field + " must be " + (required ? "between 1 and 64" : "at most 64") + " characters without control characters.");
            return value;
        }
        public ThemeEntry ReplaceAppIcon(ThemeEntry basis, string application, string path)
        {
            if (!Applications.Contains(application)) throw new ArgumentException("Unsupported app: " + application);
            Dictionary<string, string> files = basis == null || basis.IsDefault ? new Dictionary<string, string>() : basis.Icons.ToDictionary(icon => icon.Application, icon => String.IsNullOrEmpty(icon.PreviewPath) ? icon.Path : icon.PreviewPath);
            if (basis != null) foreach (var file in ProjectFormat.Artwork(basis).Expanded()) files.Add(file.Key, file.Value);
            // The art for file types outside BetterIcon's list stays: a personal pack's item, or a pack's opted-in art.
            if (basis != null) foreach (var file in ProjectFormat.Artwork(basis).Unlisted.Where(file => file.Value != null)) files[UnlistedKey(file.Key)] = file.Value;
            // So does the art for apps that are not added on this PC.
            if (basis != null && !basis.IsDefault && basis.BeyondIcons != null) foreach (var art in basis.BeyondIcons.Where(art => IsBeyond(art.Key) && !String.IsNullOrEmpty(art.Value) && File.Exists(art.Value))) files[art.Key] = art.Value;
            if (basis != null && !basis.IsDefault && basis.BeyondFileIcons != null) foreach (var art in basis.BeyondFileIcons.Where(art => IsBeyond(art.Key) && !String.IsNullOrEmpty(art.Value) && File.Exists(art.Value))) files[UnlistedKey(art.Key)] = art.Value;
            files[application] = path;
            if (basis != null && basis.Managed) return Save(basis.Name, files, basis.LibraryId, basis.Author, basis.Lost);
            return Save(FreeName(CopyName(basis), Read(false)), files, null, basis == null ? null : basis.Author);
        }
        // The name on offer for a personal copy of a pack.
        public static string CopyName(ThemeEntry basis)
        {
            string name = basis == null || basis.IsDefault ? "My icon pack" : basis.PackTitle + " custom";
            return name.Substring(0, Math.Min(64, name.Length));
        }
        // looked: the items whose image was found to be one BetterIcon can draw. isLost: whether the edited pack has lost an item
        // that gets no image here, by its key and the path of its image. converted: the images that were WebP and are PNG now.
        ThemeEntry SaveBytes(string name, Dictionary<string, byte[]> images, Dictionary<string, string> extensions, string editId, string author, ICollection<string> looked, Func<string, string, bool> isLost, ICollection<string> cleared, HashSet<byte[]> converted)
        {
            name = Label(name, "Pack name", true);
            author = Label(author, "Author", false);
            // WebP artwork is kept as PNG, which every part of the app, earlier versions and the other platforms read.
            // Windows' own decoder converts it, or BetterIcon's libwebp where Windows has none.
            foreach (string key in extensions.Where(e => e.Value == ".webp").Select(e => e.Key).ToArray()) {
                if (images[key].Length == 0 || images[key].Length > MaxImageBytes) throw new IOException("Each icon must be between 1 byte and 16 MB.");
                // With several icons the message says which one it means.
                try { images[key] = ConvertWebP(images[key]); }
                catch (IOException error) { if (images.Count == 1) throw; throw new IOException(ItemName(key) + ": " + error.Message, error); }
                extensions[key] = ".png"; converted.Add(images[key]);
            }
            FitPack(images, extensions, converted);
            foreach (var image in images) if (!looked.Contains(image.Key)) CheckImage(image.Key, image.Value, extensions[image.Key]);
            using (Lock()) {
                PackLibraryState state = Read(true);
                StoredPack old = editId == null ? null : state.AllPacks().SingleOrDefault(p => p.Id == editId && !p.Removed);
                if (editId != null && old == null) throw new IOException("This pack was removed. Create a new pack instead.");
                if (state.AllPacks().Any(p => !p.Removed && p.Id != editId && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("A personal pack already has that name.");
                // What the pack has lost stays in it, with what is left of the file. So does art for an app that no list names now, as
                // while ArtCraft Launcher's catalog is away, or that is not added here: the editor shows none of it but what is lost.
                Dictionary<string, string> kept = old == null ? new Dictionary<string, string>() : Items(old)
                    .Where(item => !images.ContainsKey(item.Key) && !cleared.Contains(item.Key) && (!IsItem(item.Key) || isLost(item.Key, Path.Combine(Folder(old), item.Value)))).ToDictionary(item => item.Key, item => item.Value);
                if (images.Count + kept.Count == 0) throw new ArgumentException("Choose artwork for at least one app or file type.");
                StoredPack pack = new StoredPack { Id = old == null ? Guid.NewGuid().ToString("N") : old.Id, Revision = Guid.NewGuid().ToString("N"), Name = name, Author = author, Icons = new Dictionary<string, string>() };
                string folder = Folder(pack); RegularPath(folder);
                pack.FileIcons = new Dictionary<string, string>();
                bool saved = false;
                try {
                    Directory.CreateDirectory(folder);
                    // Empty until every image is there: when this save is cut off, a list that is made again takes an earlier revision.
                    File.WriteAllText(Path.Combine(folder, MetadataFile), "");
                    foreach (var image in images) {
                        string directory = IsAppKey(image.Key) ? folder : Path.Combine(folder, "FileTypes"), file = Stem(image.Key) + extensions[image.Key];
                        Directory.CreateDirectory(directory);
                        WriteImage(Path.Combine(directory, file), image.Value);
                        Assign(pack, image.Key, file);
                    }
                    foreach (var item in kept) {
                        string left = Path.Combine(Folder(old), item.Value), copy = Path.Combine(folder, item.Value);
                        try {
                            RegularPath(left);
                            // Written anew, not copied: the times of a revision's images tell which one came last.
                            if (File.Exists(left)) { byte[] bytes = File.ReadAllBytes(left); Directory.CreateDirectory(Path.GetDirectoryName(copy)); WriteImage(copy, bytes); }
                        }
                        catch (IOException error) {
                            // An image that is whole must not get lost here. What is left of another one can.
                            if (!IsItem(item.Key) && ImageIsWhole(left)) throw;
                            System.Diagnostics.Trace.WriteLine("BetterIcon pack image: " + error.Message);
                        }
                        Assign(pack, item.Key, Path.GetFileName(item.Value));
                    }
                    Describe(pack);
                    if (old != null) { state.Packs.Remove(old); state.FileOnlyPacks.Remove(old); state.MorePacks.Remove(old); }
                    Add(state, pack);
                    SavedFile.Write(Manifest, state.Json()); saved = true;
                }
                // No pack has this folder, which was made a moment ago.
                finally {
                    if (!saved) try { if (Directory.Exists(folder)) Directory.Delete(folder, true); RemoveEmpty(Path.GetDirectoryName(folder)); }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                }
                return Theme(pack);
            }
        }
        // On the disk before the list names it: the clean-up after the save deletes the images that this one replaces.
        static void WriteImage(string path, byte[] bytes)
        {
            using (FileStream file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None)) { file.Write(bytes, 0, bytes.Length); file.Flush(true); }
        }
        // An image BetterIcon can draw, or an error that says what is wrong with it in plain words.
        static void CheckImage(string key, byte[] bytes, string extension)
        {
            string cause = ImageProblem(bytes, extension);
            if (cause != null) throw new IOException(ItemName(key) + ": " + cause);
        }
        static string ImageProblem(byte[] bytes, string extension)
        {
            try { ValidateImage(bytes, extension); return null; }
            catch (IOException error) { return error.Message; }
            // Windows' own words for an image it can't decode name no cause a person could use.
            catch (Exception error) { System.Diagnostics.Trace.WriteLine("BetterIcon artwork: " + error.Message); return ArtworkFile.Damaged(extension); }
        }
        static void ValidateImage(byte[] bytes, string extension)
        {
            if (bytes.Length == 0 || bytes.Length > MaxImageBytes) throw new IOException("Each icon must be between 1 byte and 16 MB.");
            using (MemoryStream stream = new MemoryStream(bytes, false)) {
                // Windows draws the upper part of an image that was cut short.
                if (extension != ".png" && ImageTypes.Contains(extension) && !ArtworkFile.Whole(stream, extension)) throw new IOException(ArtworkFile.Fault(stream, extension));
                stream.Position = 0;
                if (extension == ".svg") { using (Bitmap bitmap = SvgArtwork.Render(bytes, 256)) { } }
                else if (extension == ".ico") { using (Icon icon = new Icon(stream)) using (Bitmap bitmap = icon.ToBitmap()) { if (bitmap.Width > 4096 || bitmap.Height > 4096) throw new IOException("Icon dimensions exceed 4096 pixels."); } }
                else if (extension == ".png") {
                    byte[] signature = { 137, 80, 78, 71, 13, 10, 26, 10 };
                    if (bytes.Length < 24 || !bytes.Take(8).SequenceEqual(signature)) throw new IOException("The selected file is not a PNG image.");
                    long width = 0, height = 0;
                    for (int i = 0; i < 4; i++) { width = width * 256 + bytes[16 + i]; height = height * 256 + bytes[20 + i]; }
                    if (width < 1 || height < 1 || width > 4096 || height > 4096) throw new IOException("PNG dimensions must be between 1 and 4096 pixels.");
                    if (!ArtworkFile.Whole(stream, extension)) throw new IOException(ArtworkFile.Damaged(extension));
                    stream.Position = 0;
                    using (Image image = Image.FromStream(stream, false, true)) using (Bitmap bitmap = new Bitmap(image)) { }
                }
                else throw new IOException("Choose SVG, PNG, ICO or WebP artwork.");
            }
        }
        // Whose art an image of a pack is, by its path in the pack: an app's key, a listed file type, or SharedFileArt and an app
        // for art of the files that app opens. Null when it is nobody's. The path and ArtCraft's own apps decide, never the apps
        // the user added, so a pack says the same on every computer. The pack helper (identify) and the worker
        // (Get-FileArtOwner) read published names so too. all: the art also draws file types outside BetterIcon's list.
        static string AppForFile(string file, out bool all)
        {
            all = false;
            string name = Path.GetFileNameWithoutExtension(file), folder = ArtFolder(file);
            // The pack's own folder is for ArtCraft's apps alone. "PhotoCraft with Roodini" is a PhotoCraft icon there.
            if (folder == null) return ArtCraftApps.MatchArt(name);
            if (folder == BeyondFolder) {
                string key = ArtCraftApps.CustomKey(name);
                return key == null || ArtCraftApps.IsArtCraft(key) ? null : key;
            }
            // An extension names one format.
            string type = "." + name.TrimStart('.').ToLowerInvariant();
            if (ProjectFormat.IsKey(type)) return type;
            string app = ArtCraftApps.MatchFiles(name);
            all = app != null;
            // Any other name that starts with an ArtCraft app, such as PhotoCraft-PSD, is that app's icon for every listed file
            // type it opens.
            if (app == null) app = ArtCraftApps.MatchArt(name);
            return app == null ? null : SharedFileArt + app;
        }
        // The folder that says what an image is for, FileTypes or Beyond: the closest one above it. Null in the pack's own.
        static string ArtFolder(string file)
        {
            string closest = (Path.GetDirectoryName(file) ?? "").Split('\\', '/').LastOrDefault(part => part.Equals(BeyondFolder, StringComparison.OrdinalIgnoreCase) || part.Equals("FileTypes", StringComparison.OrdinalIgnoreCase));
            return closest == null ? null : closest.Equals(BeyondFolder, StringComparison.OrdinalIgnoreCase) ? BeyondFolder : "FileTypes";
        }
        // What an import did not use, as the person is told: up to two names, and what to do about the first of them. Null when
        // it used everything.
        public static string NotUsedText(IEnumerable<string> files)
        {
            string[] unused = (files ?? new string[0]).OrderBy(file => ArtFolder(file) == null ? 0 : ArtFolder(file) == BeyondFolder ? 2 : 1).ThenBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase).ToArray();
            if (unused.Length == 0) return null;
            string[] names = unused.Take(2).Select(FileName).ToArray();
            string said = "Not used: " + (unused.Length == 1 ? names[0] : unused.Length == 2 ? names[0] + " and " + names[1] : names[0] + ", " + names[1] + " and " + (unused.Length - 2).ToString(CultureInfo.InvariantCulture) + " more") + ".";
            string folder = ArtFolder(unused[0]), stem = Path.GetFileNameWithoutExtension(unused[0]);
            if (folder == BeyondFolder) return said + (ArtCraftApps.IsArtCraft(ArtCraftApps.CustomKey(stem)) ? " Icons for ArtCraft's apps go beside that folder, not in it." : "");
            if (folder != null) return said + " Artwork for the files of an app is named like Blender-files.png.";
            if (ProjectFormat.IsKey("." + stem.TrimStart('.').ToLowerInvariant()) || ArtCraftApps.MatchFiles(stem) != null) return said + " File type artwork goes in a folder named FileTypes.";
            // "PhotoCraft Help" would be PhotoCraft's without that word.
            bool own = ArtCraftApps.MatchArt(stem) == null && ArtCraftApps.Match(AppNames.Fold(stem)) != null;
            return said + (own ? " Icons for ArtCraft's apps are named like PhotoCraft.png." : " Icons for other apps go in a folder named Beyond.");
        }
        // An image as messages name it, with its folder when that is not the pack's own.
        static string FileName(string file)
        {
            string folder = ArtFolder(file), stem = new string(Path.GetFileNameWithoutExtension(file).Where(c => !Char.IsControl(c)).ToArray());
            return (folder == null ? "" : folder + "/") + (stem.Length > 48 ? stem.Substring(0, 47) + "\u2026" : stem) + Path.GetExtension(file);
        }
        const string SharedFileArt = "*";
        // A personal pack stores one image per format, so each can later be replaced on its own. The formats the pack's
        // maker cleared stay without one. Returns the items that drew no format: their app has none in the list, or each has an
        // image of its own.
        static string[] ExpandSharedFileArt(Dictionary<string, byte[]> images, Dictionary<string, string> extensions, string[] cleared)
        {
            string[] all = images.Keys.Where(key => key.StartsWith(SharedFileArt)).ToArray(); HashSet<string> drawn = new HashSet<string>();
            foreach (string shared in all) {
                foreach (ProjectFormat format in ProjectFormat.All.Where(f => f.Fallback == null && f.Application == shared.Substring(SharedFileArt.Length) && !cleared.Contains(f.Key)))
                    if (!images.ContainsKey(format.Key)) { images[format.Key] = images[shared]; extensions[format.Key] = extensions[shared]; drawn.Add(shared); }
                images.Remove(shared); extensions.Remove(shared);
            }
            return all.Where(shared => !drawn.Contains(shared)).ToArray();
        }
        // SVG, then ICO, WebP and PNG, as in pack folders and the catalog.
        static int FormatPriority(string extension) { return extension == ".svg" ? 5 : extension == ".ico" ? 4 : extension == ".webp" ? 3 : extension == ".png" ? 2 : 0; }
        // The artwork an import finds.
        sealed class ImportFiles
        {
            // Every candidate of each item, one per extension, as a way to read it: nothing is read until ChooseImages tries
            // that candidate, so an import holds only the artwork it keeps.
            public readonly Dictionary<string, Dictionary<string, Func<byte[]>>> Candidates = new Dictionary<string, Dictionary<string, Func<byte[]>>>();
            // The files of each item and extension. A second one makes the item ambiguous only when that extension is the one
            // the item ends up using.
            public readonly Dictionary<string, List<string>> Files = new Dictionary<string, List<string>>();
            // For each app's FileTypes art, whether every candidate file is named <App>-files, duplicates included.
            public readonly Dictionary<string, bool> Named = new Dictionary<string, bool>();
            // The artwork that is no app's and no file type's, what gave way to an image of its item under another name, and what
            // draws nothing.
            public readonly List<string> Unused = new List<string>();
        }
        static void AddImage(ImportFiles found, string file, Func<byte[]> read)
        {
            string extension = Path.GetExtension(file).ToLowerInvariant();
            // A Mac puts a file of its own beside each one in a ZIP, under the same name with ._ before it.
            if (FormatPriority(extension) == 0 || Path.GetFileName(file).StartsWith("._", StringComparison.Ordinal)) return;
            bool all, before;
            string app = AppForFile(file, out all);
            if (app == null) { found.Unused.Add(file); return; }
            if (app.StartsWith(SharedFileArt, StringComparison.Ordinal)) found.Named[app] = all && (!found.Named.TryGetValue(app, out before) || before);
            List<string> files;
            if (!found.Files.TryGetValue(app + "|" + extension, out files)) found.Files[app + "|" + extension] = files = new List<string>();
            files.Add(file);
            if (files.Count > 1) return;
            Dictionary<string, Func<byte[]>> formats;
            if (!found.Candidates.TryGetValue(app, out formats)) found.Candidates[app] = formats = new Dictionary<string, Func<byte[]>>();
            formats[extension] = read;
        }
        // The bytes one import may read in all. A ZIP entry can claim a smaller size than it inflates to, so what counts
        // is what was actually read.
        sealed class ImportBudget { public long Remaining = MaxPackBytes; }
        // An item as lists and messages name it: PhotoCraft, .pcraft or PhotoCraft files.
        internal static string ItemName(string key) { return key.StartsWith(SharedFileArt) ? AppNames.Display(key.Substring(SharedFileArt.Length)) + " files" : AppNames.Display(key); }
        // A single chosen WebP: the cause alone, with a hint for animation.
        static byte[] ConvertWebP(byte[] bytes)
        {
            try { return PngOf(bytes); }
            catch (IOException error) { throw new IOException(error.Message + (error.Message == WebpArtwork.Animated ? WebpArtwork.StillImage : ""), error); }
        }
        // The PNG a WebP is kept as, which takes more room than the WebP did. One past the limit could be neither edited nor exported.
        static byte[] PngOf(byte[] webp)
        {
            byte[] png = WebpArtwork.ToPng(webp);
            if (png.Length > MaxImageBytes) throw new IOException("BetterIcon keeps WebP artwork as PNG, and this image is then larger than 16 MB. Use a smaller one.");
            return png;
        }
        // Brings a pack that is past the limit under it, if that can be done without a visible change: Windows writes a PNG
        // quickly, not small, so the images that were WebP (converted) are written again. When that is not enough, the plain
        // pictures among the others are too. Whatever would not get smaller stays as it is.
        static void FitPack(Dictionary<string, byte[]> images, Dictionary<string, string> extensions, HashSet<byte[]> converted)
        {
            const long limit = MaxPackBytes - MaxMetadataBytes;
            Func<long> size = () => images.Values.Sum(bytes => (long)bytes.Length);
            foreach (bool others in new[] { false, true }) {
                if (size() <= limit) return;
                // Several file types can share an image.
                byte[][] left = images.Where(image => extensions[image.Key] == ".png" && converted.Contains(image.Value) != others && (!others || IsPlainPng(image.Value))).Select(image => image.Value).Distinct().ToArray();
                byte[][] smaller = new byte[left.Length][];
                SvgArtwork.RegisterEmbeddedAssemblies();
                Parallel.For(0, left.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Math.Min(8, Environment.ProcessorCount - 1)) }, i => { smaller[i] = Smaller(left[i]); });
                var written = new Dictionary<byte[], byte[]>();
                for (int i = 0; i < left.Length; i++) written[left[i]] = smaller[i];
                foreach (string key in images.Keys.ToArray()) { byte[] bytes; if (written.TryGetValue(images[key], out bytes)) images[key] = bytes; }
                converted.UnionWith(smaller);
            }
            if (size() > limit) throw new IOException("This pack takes " + Megabytes(size()) + ", and a pack must be smaller than 128 MB to share as a ZIP. Use fewer icons or smaller images.");
        }
        // Rounded up: a pack that is just past the limit is not said to be at it.
        static string Megabytes(long bytes) { return (Math.Ceiling(bytes / 104857.6) / 10).ToString("0.0", CultureInfo.InvariantCulture) + " MB"; }
        // The same picture as a smaller PNG, or the one given when that can't be had. ImageSharp's assembly is embedded: the JIT
        // enters this method only once it can be found.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static byte[] Smaller(byte[] png)
        {
            try {
                using (var input = new MemoryStream(png, false))
                using (var image = new PngDecoder().Decode(SixLabors.ImageSharp.Configuration.Default, input, CancellationToken.None))
                using (var output = new MemoryStream()) {
                    // Icons are flat, which PNG packs best without a filter for each row. Of the file's extras none is kept: Windows'
                    // own only say that the colors are sRGB, as they are taken for without them.
                    image.Save(output, new PngEncoder { CompressionLevel = PngCompressionLevel.Level9, FilterMethod = PngFilterMethod.None, InterlaceMethod = PngInterlaceMode.None,
                        TransparentColorMode = PngTransparentColorMode.Clear, ChunkFilter = PngChunkFilter.ExcludeAll });
                    return output.Length < png.Length ? output.ToArray() : png;
                }
            }
            catch (Exception error) { System.Diagnostics.Trace.WriteLine("BetterIcon pack size: " + error.Message); return png; }
        }
        // Whether a PNG is the plain kind that looks the same once it is written again without its extras: 8 bits a channel in RGB,
        // no animation, no color profile, and no gamma but sRGB's.
        static bool IsPlainPng(byte[] png)
        {
            Func<int, long> number = at => ((long)png[at] << 24) | ((long)png[at + 1] << 16) | ((long)png[at + 2] << 8) | png[at + 3];
            string[] plain = { "IHDR", "IDAT", "IEND", "sRGB", "gAMA", "pHYs", "tEXt", "zTXt", "iTXt", "tIME" };
            if (png.Length < 33 || png[24] != 8 || (png[25] != 2 && png[25] != 6)) return false;
            for (long at = 8; at + 12 <= png.Length; at += 12 + number((int)at)) {
                string chunk = Encoding.ASCII.GetString(png, (int)at + 4, 4);
                if (chunk == "IEND") return true;
                if (!plain.Contains(chunk) || (chunk == "gAMA" && (at + 16 > png.Length || number((int)at + 8) != 45455))) return false;
            }
            return false;
        }
        // A file's name without what can stand between its words, to tell one image in several formats from two images.
        static string Words(string file) { return Regex.Replace(Path.GetFileNameWithoutExtension(file).ToLowerInvariant(), "[ _.-]", ""); }
        // For each item, its formats in precedence order: SVG, ICO, WebP, PNG. The first one that can be drawn is used, WebP
        // stored as PNG, and two files of a format that is reached leave the item ambiguous. Where a format has one file with
        // the item's own name, only the formats with that name count: beside PhotoCraft.png, "PhotoCraft with Roodini.svg" was
        // not meant for PhotoCraft, also when PhotoCraft.png is damaged. Files with neither the item's name nor that of the
        // one used are among those the import names. When an item is ambiguous, or nothing is left of it, the import stops
        // with the first such item by name and the library is unchanged.
        // converted: gets the images that were WebP.
        static void ChooseImages(ImportFiles found, Dictionary<string, byte[]> images, Dictionary<string, string> extensions, HashSet<byte[]> converted)
        {
            Dictionary<string, List<string>> ambiguous = new Dictionary<string, List<string>>();
            SortedDictionary<string, string> unusable = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in found.Candidates) {
                string cause = null, own = Words(Stem(item.Key));
                bool chosen = false;
                Func<string, int> named = type => found.Files[item.Key + "|" + type].Count(file => Words(file) == own);
                bool settled = item.Value.Keys.Any(type => named(type) == 1);
                foreach (var candidate in item.Value.Where(c => !settled || named(c.Key) > 0).OrderByDescending(c => FormatPriority(c.Key))) {
                    List<string> files = found.Files[item.Key + "|" + candidate.Key];
                    if (files.Count > 1) { ambiguous[item.Key] = files; chosen = true; break; }
                    // A file that can't be read, or that goes past a size limit, stops the import whatever its format.
                    byte[] bytes = candidate.Value();
                    string problem = null;
                    if (candidate.Key == ".webp") {
                        try { images[item.Key] = PngOf(bytes); converted.Add(images[item.Key]); }
                        catch (IOException error) { problem = error.Message; }
                    }
                    else if ((problem = ImageProblem(bytes, candidate.Key)) == null) images[item.Key] = bytes;
                    if (problem == null) {
                        extensions[item.Key] = candidate.Key == ".webp" ? ".png" : candidate.Key; chosen = true;
                        found.Unused.AddRange(item.Value.Keys.SelectMany(type => found.Files[item.Key + "|" + type]).Where(file => Words(file) != own && Words(file) != Words(files[0])));
                        break;
                    }
                    if (cause == null) cause = problem;
                }
                if (!chosen) unusable[ItemName(item.Key)] = cause + (cause == WebpArtwork.Animated ? WebpArtwork.StillImage : "");
            }
            if (ambiguous.Count != 0) {
                var first = ambiguous.OrderBy(item => ArtCraftApps.Display(item.Key.TrimStart('*'))).First();
                // "PhotoCraft with Roodini.png" beside "PhotoCraft.png" is a second PhotoCraft icon, whatever it was meant for.
                throw new IOException("Several icons match " + ArtCraftApps.Display(first.Key.TrimStart('*')) + ": " + AppNames.Join(first.Value.Select(FileName).ToArray()) + ". Import one pack at a time." +
                    (ArtFolder(first.Value[0]) == null ? " Icons for other apps go in a folder named Beyond." : ""));
            }
            if (unusable.Count != 0) throw new IOException(unusable.First().Key + ": " + unusable.First().Value);
        }
        const string DamagedZip = "The ZIP can't be read. It is damaged, has a password, is packed in a way BetterIcon can't read, or is not a ZIP file. Get a new copy, or make it again as a normal ZIP without a password.", UnsafeZip = "The ZIP contains an unsafe path or link.";
        const string TooLarge = "This pack takes more than 128 MB. Import one pack at a time.", TooMany = "This pack has more than 1024 files. Import one pack at a time.";
        public ThemeEntry Import(string source)
        {
            RegularPath(source);
            Dictionary<string, byte[]> images = new Dictionary<string, byte[]>();
            Dictionary<string, string> extensions = new Dictionary<string, string>();
            ImportFiles found = new ImportFiles();
            HashSet<byte[]> converted = new HashSet<byte[]>();
            string name; SharedPackMetadata metadata = null;
            if (Directory.Exists(source)) {
                source = Path.GetFullPath(source);
                name = new DirectoryInfo(source).Name;
                ImportBudget budget = new ImportBudget();
                Stack<string> pending = new Stack<string>(); pending.Push(source); int count = 0;
                while (pending.Count > 0) foreach (string path in Directory.EnumerateFileSystemEntries(pending.Pop())) {
                    if (++count > 1024) throw new IOException(TooMany);
                    RegularPath(path);
                    if (Directory.Exists(path)) pending.Push(path);
                    else if (Path.GetFileName(path).Equals(MetadataFile, StringComparison.OrdinalIgnoreCase)) {
                        if (metadata != null) throw new IOException("Several pack descriptions found. Import one pack at a time.");
                        using (Stream input = File.OpenRead(path)) metadata = ReadMetadata(ReadLimited(input, MaxMetadataBytes));
                    }
                    else AddImage(found, path.Substring(Path.GetFullPath(source).TrimEnd('\\', '/').Length + 1), delegate {
                        // Read when chosen, so the path is checked again then.
                        RegularPath(path);
                        if (new FileInfo(path).Length > MaxImageBytes) throw new IOException("An icon exceeds 16 MB.");
                        using (Stream input = File.OpenRead(path)) return ReadLimited(input, MaxImageBytes, budget);
                    });
                }
                ChooseImages(found, images, extensions, converted);
            }
            else {
                if (!Path.GetExtension(source).Equals(".zip", StringComparison.OrdinalIgnoreCase)) throw new IOException("Choose a folder or a ZIP file with an icon pack.");
                name = Path.GetFileNameWithoutExtension(source);
                ImportBudget budget = new ImportBudget();
                try {
                    using (ZipArchive zip = ZipFile.OpenRead(source)) {
                        // A name that Windows can't have already ends the reading of the list.
                        try { if (zip.Entries.Count > 1024) throw new IOException(TooMany); }
                        catch (ArgumentException error) { throw new IOException(UnsafeZip, error); }
                        // The sizes the entries claim, then, as each is read, the bytes it actually inflates to.
                        if (zip.Entries.Sum(e => e.Length) > MaxPackBytes) throw new IOException(TooLarge);
                        foreach (ZipArchiveEntry entry in zip.Entries) {
                            string path = entry.FullName.Replace('\\', '/');
                            if (path.Length == 0 || path.StartsWith("/") || path.Contains(":") || path.Split('/').Any(p => p == ".." || p == ".") || ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000) throw new IOException(UnsafeZip);
                            if (Path.GetFileName(path).Equals(MetadataFile, StringComparison.OrdinalIgnoreCase)) {
                                if (metadata != null) throw new IOException("Several pack descriptions found. Import one pack at a time.");
                                using (Stream input = entry.Open()) metadata = ReadMetadata(ReadLimited(input, MaxMetadataBytes));
                                continue;
                            }
                            ZipArchiveEntry captured = entry;
                            AddImage(found, path, delegate {
                                if (captured.Length > MaxImageBytes) throw new IOException("An icon exceeds 16 MB.");
                                using (Stream input = captured.Open()) return ReadLimited(input, MaxImageBytes, budget);
                            });
                        }
                        // The archive stays open while the chosen candidates are read.
                        ChooseImages(found, images, extensions, converted);
                    }
                }
                catch (InvalidDataException error) { throw new IOException(DamagedZip, error); }
                catch (IOException error) {
                    // .NET's reader has other names for some damage, and words of its own.
                    if (!(error is EndOfStreamException) && (error.TargetSite == null || error.TargetSite.Module != typeof(ZipArchive).Module)) throw;
                    throw new IOException(DamagedZip, error);
                }
            }
            // App art in FileTypes named <App>-files in every candidate is also kept as an item of its own: that app's art for
            // file types outside BetterIcon's list. Each listed format still gets its copy, as before.
            var items = images.Where(image => { bool all; return image.Key.StartsWith(SharedFileArt, StringComparison.Ordinal) && found.Named.TryGetValue(image.Key, out all) && all; })
                .ToDictionary(image => image.Key, image => image.Value);
            var itemExtensions = items.Keys.ToDictionary(key => key, key => extensions[key]);
            foreach (string idle in ExpandSharedFileArt(images, extensions, metadata == null ? new string[0] : metadata.ClearedFileTypes).Where(key => !items.ContainsKey(key)))
                found.Unused.AddRange(found.Files.Where(files => files.Key.StartsWith(idle + "|", StringComparison.Ordinal)).SelectMany(files => files.Value).Except(found.Unused).ToArray());
            if (images.Count == 0 && items.Count == 0) throw new IOException("No matching icons found. Use app names, or put file type artwork in FileTypes, such as FileTypes/pdf.png." + (found.Unused.Count == 0 ? "" : " " + NotUsedText(found.Unused)));
            foreach (var item in items) { images[item.Key] = item.Value; extensions[item.Key] = itemExtensions[item.Key]; }
            ThemeEntry saved = SaveBytes(metadata == null ? name : metadata.Name, images, extensions, null, metadata == null ? "" : metadata.Author, images.Keys, null, new string[0], converted);
            saved.NotUsed = found.Unused.ToArray();
            return saved;
        }
        static byte[] ReadLimited(Stream input, int limit) { return ReadLimited(input, limit, null); }
        // At most limit bytes from one file, and no more in all than the import's budget allows.
        static byte[] ReadLimited(Stream input, int limit, ImportBudget budget)
        {
            using (MemoryStream output = new MemoryStream()) {
                byte[] buffer = new byte[8192]; int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) != 0) {
                    if (output.Length + read > limit) throw new IOException("A pack file exceeds its size limit.");
                    if (budget != null) {
                        budget.Remaining -= read;
                        if (budget.Remaining < 0) throw new IOException(TooLarge);
                    }
                    output.Write(buffer, 0, read);
                }
                return output.ToArray();
            }
        }
        // Somebody else may have written it: each value is used only when it has the type it must have.
        static SharedPackMetadata ReadMetadata(byte[] bytes)
        {
            Dictionary<string, object> file = null;
            try {
                var read = new JavaScriptSerializer().DeserializeObject(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF')) as Dictionary<string, object>;
                if (read != null) file = new Dictionary<string, object>(read, StringComparer.OrdinalIgnoreCase);
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            object format = null, version = null, name = null, author = null, cleared = null;
            if (file != null) { file.TryGetValue("Format", out format); file.TryGetValue("Version", out version); file.TryGetValue("Name", out name); file.TryGetValue("Author", out author); file.TryGetValue("ClearedFileTypes", out cleared); }
            if (file == null || !(name is string) || (author != null && !(author is string))) throw new IOException("The pack's description, " + MetadataFile + ", is damaged. Get a new copy of the pack.");
            if (!Object.Equals(format, "BetterIcon.IconPack") || !Object.Equals(version, 1)) throw new IOException("Unrecognized icon pack description.");
            object[] types = cleared as object[];
            return new SharedPackMetadata { Name = Label((string)name, "Pack name", true), Author = Label((string)author, "Author", false),
                ClearedFileTypes = types == null || !types.All(type => type is string) ? new string[0] : types.Cast<string>().Where(ProjectFormat.IsKey).ToArray() };
        }
        // Only portable display metadata, never local paths, IDs or preferences. cleared: null or the file types to name.
        static string DescriptionText(string name, string author, string[] cleared)
        {
            var file = new Dictionary<string, object> { { "Format", "BetterIcon.IconPack" }, { "Version", 1 }, { "Name", name }, { "Author", author ?? "" } };
            if (cleared != null && cleared.Length > 0) file["ClearedFileTypes"] = cleared;
            return new JavaScriptSerializer().Serialize(file);
        }
        public void Export(ThemeEntry selected, string destination, bool overwrite = false)
        {
            if (selected == null || !selected.Managed) throw new ArgumentException("Select a personal pack to export. Use Customize to copy a built-in pack first.");
            destination = Path.GetFullPath(destination); RegularPath(destination);
            if (!Path.GetExtension(destination).Equals(".zip", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Save the pack as a ZIP file.");
            if (File.Exists(destination) && !overwrite) throw new IOException("The ZIP already exists. Choose a new filename.");
            StoredPack pack;
            Dictionary<string, string> items;
            Dictionary<string, byte[]> images = new Dictionary<string, byte[]>();
            using (Lock()) {
                pack = Read(true).AllPacks().SingleOrDefault(p => p.Id == selected.LibraryId && !p.Removed);
                if (pack == null || selected.Id != "User/" + pack.Id + "/" + pack.Revision) throw new IOException("This pack changed. Select it again before exporting.");
                // Everything the pack has, also for apps that are not added here, for whoever has them. It is read before the library
                // is let go: an edit or a clean-up could take an image away.
                items = Items(pack);
                foreach (var item in items) {
                    string path = Path.Combine(Folder(pack), item.Value);
                    images[item.Key] = StoredImage(path);
                    // Not lost: it is there, and only can't be opened now.
                    if (images[item.Key] == null && ImageIsWhole(path)) throw new IOException(ItemName(item.Key) + ": " + HeldImage);
                }
            }
            // A ZIP without one of the pack's icons would look like the whole pack.
            string[] lost = items.Where(item => images[item.Key] == null || ImageProblem(images[item.Key], Path.GetExtension(item.Value)) != null).Select(item => item.Key).ToArray();
            // One that looks whole and can't be drawn counts as lost in the list too from now on, so the editor offers to choose it.
            foreach (string key in lost) { string stamp = ThumbnailCache.Stamp(Path.Combine(Folder(pack), items[key])); if (stamp != null) wholeImages[stamp] = false; }
            if (lost.Length == 1) throw new IOException(ItemName(lost[0]) + ": " + LostImage);
            if (lost.Length > 1) throw new IOException("Nothing was exported. Images of this pack are missing or can't be read. Edit the pack to choose them again: " + String.Join(", ", lost.Select(ItemName)) + ".");
            Dictionary<string, byte[]> files = items.ToDictionary(item => EntryFolder(item.Key) + Path.GetFileName(item.Value), item => images[item.Key]);
            // An import gives the listed file types of an app the app's art for all of its files, so it is told which have none here.
            string[] cleared = ProjectFormat.All.Where(format => format.Fallback == null && items.ContainsKey(UnlistedKey(format.Application)) && !items.ContainsKey(format.Key)).Select(format => format.Key).ToArray();
            files.Add(MetadataFile, Encoding.UTF8.GetBytes(DescriptionText(Label(pack.Name, "Pack name", true), Label(pack.Author, "Author", false), cleared)));
            if (files.Values.Sum(b => (long)b.Length) > MaxPackBytes) throw new IOException("A shared pack must be smaller than 128 MB.");
            string temporary = Path.Combine(Path.GetDirectoryName(destination), ".bettericon-export-" + Guid.NewGuid().ToString("N") + ".tmp");
            try {
                using (ZipArchive zip = ZipFile.Open(temporary, ZipArchiveMode.Create)) foreach (var file in files.OrderBy(f => f.Key)) {
                    using (Stream output = zip.CreateEntry(file.Key, CompressionLevel.Optimal).Open()) output.Write(file.Value, 0, file.Value.Length);
                }
                // What is on the disk now is what the other person gets, and it takes an earlier ZIP's place.
                if (!Holds(temporary, files)) throw new IOException("The ZIP came out different from the pack, so it was not kept. Try again, or save it on another drive.");
                RegularPath(destination);
                if (overwrite && File.Exists(destination)) File.Replace(temporary, destination, null); else File.Move(temporary, destination);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        // A stored image's bytes, or null when it is gone or can't be read.
        static byte[] StoredImage(string path)
        {
            try { RegularPath(path); using (Stream input = File.OpenRead(path)) return ReadLimited(input, MaxImageBytes); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (System.ComponentModel.Win32Exception) { return null; }
        }
        // Where a ZIP has an item's image, by the item's key alone, so that it says the same whichever apps are added here. An
        // app's art for all of its files travels as FileTypes/<App>-files.<ext>. Only the key of an ArtCraft app has capitals.
        static string EntryFolder(string key) { return !IsAppKey(key) ? "FileTypes/" : key.Any(c => c >= 'A' && c <= 'Z') ? "" : BeyondFolder + "/"; }
        // Whether a ZIP has exactly these files. .NET does not look at the checksums in it.
        static bool Holds(string zipFile, Dictionary<string, byte[]> files)
        {
            try {
                using (ZipArchive zip = ZipFile.OpenRead(zipFile))
                    return zip.Entries.Count == files.Count && zip.Entries.Select(entry => entry.FullName).Distinct().Count() == files.Count && zip.Entries.All(entry => {
                        byte[] meant;
                        if (!files.TryGetValue(entry.FullName, out meant) || entry.Length != meant.Length) return false;
                        byte[] buffer = new byte[81920]; int at = 0, read;
                        using (Stream input = entry.Open()) while ((read = input.Read(buffer, 0, buffer.Length)) != 0) {
                            if (read > meant.Length - at) return false;
                            for (int i = 0; i < read; i++) if (buffer[i] != meant[at + i]) return false;
                            at += read;
                        }
                        return at == meant.Length;
                    });
            }
            catch (InvalidDataException) { return false; }
        }
        public void Remove(ThemeEntry theme)
        {
            using (Lock()) {
                PackLibraryState state = Read(true);
                StoredPack pack = null;
                if (theme.Managed) { pack = state.AllPacks().SingleOrDefault(p => p.Id == theme.LibraryId); if (pack == null) throw new IOException("Pack not found."); pack.Removed = true; }
                else if (!state.HiddenBundled.Contains(theme.Id)) state.HiddenBundled.Add(theme.Id);
                // The artwork stays while a preview or the last Apply may still need it (RemoveUnused).
                SavedFile.Write(Manifest, state.Json());
                TellFolders(state, true);
            }
        }
        public void RestoreBundled() { using (Lock()) { PackLibraryState state = Read(true); state.HiddenBundled.Clear(); SavedFile.Write(Manifest, state.Json()); } }
    }
}
