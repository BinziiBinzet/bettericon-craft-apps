// The shortcuts of the apps: whose each one is, what became of it since BetterIcon changed it, what an Apply or a Restore would do
// with it, and what the lists show. The window asks before it shows anything. The worker that writes asks again right before it
// does, and compares. So there is one reader: the program carries it, and in a source checkout the module compiles its own.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using BetterIcon.Tray;
#if BETTERICON_WORKER
using BetterIcon.Worker;
#endif

namespace BetterIcon.Tray
{
    public sealed class AppEntry
    {
        public string Application { get; set; }
        public string Name { get; set; }
        public string Shortcut { get; set; }
        public string Target { get; set; }
        public string Arguments { get; set; }
        public string AppliedIconPath { get; set; }
        public string AppliedIconScope { get; set; }
        public string Scope { get; set; }
        public string IconPath { get; set; }
        public int IconIndex { get; set; }
        public string OriginalIconPath { get; set; }
        public int OriginalIconIndex { get; set; }
        public bool RestoreAvailable { get; set; }
        public bool UsingDefaultIcon { get; set; }
        // How the shortcut changed since BetterIcon themed it: empty, Updated, Reverted, Edited, Custom, Replaced, Stale,
        // InFlux, or Damaged (empty or unreadable while Windows Installer is idle).
        public string Change { get; set; }
        public bool CanRestoreDefault { get { return RestoreAvailable || UsingDefaultIcon; } }
        // A developer build that ArtCraft Launcher installed (DeveloperBuilds): it has no shortcut, and Target and Arguments
        // start it. Version is its nightly version.
        public bool DeveloperBuild { get; set; }
        public string Version { get; set; }
    }
    public sealed class PlanItem
    {
        public string Application { get; set; }
        public string Shortcut { get; set; }
        public string Icon { get; set; }
        public string Theme { get; set; }
        public string Status { get; set; }
        public string Reason { get; set; }
        public string OriginalHash { get; set; }
        public string Change { get; set; }
        // The icon it shows, where that is the one BetterIcon gave it from this very pack (ShortcutReader.InPlace).
        public string Worn { get; set; }
        // In a preview of both scopes: CurrentUser or AllUsers. Otherwise empty, and the request's scope is meant.
        public string Scope { get; set; }
    }
    public sealed class ResultItem
    {
        public string Shortcut { get; set; }
        public string Status { get; set; }
        public string Message { get; set; }
        // Filled in by re-apply passes after app updates.
        public string Application { get; set; }
        public string Scope { get; set; }
        public string Change { get; set; }
        public string Hash { get; set; }
        public string Detail { get; set; }
    }
}

namespace BetterIcon.Windows
{
    // The apps that a shortcut, a program and an image of a pack are told by: ArtCraft's by their names, the ones the user added by
    // their whole name and by their programs. The pack helper of the Mac and Linux apps has the same rules for names (craftName,
    // customKey): words are separated by a literal ASCII space, underscore, dot or hyphen, never by \s, which in .NET also takes
    // Unicode spaces, and letters match as Go folds them (Fold).
    public sealed class KnownApps
    {
        // Only an ASCII letter or digit is part of a word next to these.
        public static readonly Regex Excluded = new Regex(@"(^|[^0-9a-z])(uninstall|uninstaller|remove|setup|help|documentation)([^0-9a-z]|\z)", RegexOptions.CultureInvariant);
        static readonly Regex KeyForm = new Regex(@"^[a-z][a-z0-9]{0,39}\z", RegexOptions.CultureInvariant), OfFiles = new Regex(@"^.+[ _.-]files\z", RegexOptions.CultureInvariant);
        // The most apps a user can add, for the program and its worker alike. Their names, of 64 characters at most, still fit into
        // what Windows takes for one environment variable (ArtCraftApps.CustomVariable).
        public const int MostCustom = 500;
        // Letters: what the name of an added app comes to (Key).
        sealed class App { public string Key, Name, Letters; public Regex Art, Files; public HashSet<string> Programs; }
        readonly List<App> own = new List<App>(), added = new List<App>();
        // The answers for names asked before: a pack list names a few hundred of them some thousands of times.
        readonly ConcurrentDictionary<string, string> names = new ConcurrentDictionary<string, string>(StringComparer.Ordinal), ownNames = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        // Whether more is known of the added apps than their names.
        public bool Told { get; private set; }

        // One of ArtCraft's apps, by the name lists show. Its key is the name without spaces. Artists and shortcuts write its words
        // with any spaces, underscores or hyphens between them, as in ArtCraft_Launcher.
        public void AddOwn(string name)
        {
            string spelling = String.Join("[ _-]*", name.Split(' ').Select(word => Regex.Escape(word.ToLowerInvariant())));
            own.Add(new App { Key = name.Replace(" ", ""), Name = name, Art = new Regex("^" + spelling + @"(?:[ _.-].*)?\z", RegexOptions.CultureInvariant), Files = new Regex("^" + spelling + @"[ _.-]files\z", RegexOptions.CultureInvariant) });
        }
        // An app the user added. known: what is known of it, not its name alone. programs: their identities, null while they are not
        // known. A second app whose name has the same letters has a key of its own.
        public void AddCustom(string key, string name, bool known, IEnumerable<string> programs)
        {
            added.Add(new App { Key = key, Name = name, Letters = Key(name), Programs = programs == null ? null : new HashSet<string>(programs.Where(id => !String.IsNullOrEmpty(id)), StringComparer.Ordinal) });
            Told |= known;
        }
        static App Find(List<App> apps, string key) { return apps.Find(app => app.Key.Equals(key, StringComparison.OrdinalIgnoreCase)); }
        // A word boundary avoids names such as PhotoCraftBackup. When two apps' names match, as a name of one word would within a longer
        // one, the longer name wins.
        App Own(string folded)
        {
            App app = null;
            foreach (App each in own) if ((app == null || each.Key.Length > app.Key.Length) && each.Art.IsMatch(folded)) app = each;
            return app;
        }
        public bool IsOwn(string key) { return Find(own, key) != null; }
        internal string OwnKeys { get { return String.Join("\n", own.Select(app => app.Key)); } }
        public bool IsCustom(string key) { return Find(added, key) != null; }
        // How lists name an app, such as ArtCraft Launcher and Craft Anything with their space.
        public string Title(string key) { App app = Find(own, key) ?? Find(added, key); return app == null ? key : app.Name; }

        // A name with its letters as Go's case folding pairs them with the ASCII letters of the app names: A-Z with a-z, the Kelvin
        // sign with k and the long s with s. Every other character stays as it is.
        public static string Fold(string name)
        {
            StringBuilder folded = new StringBuilder(name.Length);
            foreach (char c in name) folded.Append(c >= 'A' && c <= 'Z' ? (char)(c + 32) : c == '\u212A' ? 'k' : c == '\u017F' ? 's' : c);
            return folded.ToString();
        }
        // What the key of an app the user adds is made of: its name's ASCII letters and digits, in lower case, so that Blender's shortcut
        // and a pack's blender.png name one app, with "app" in front of a digit, since a key starts with a letter. A name without any
        // goes by its other characters, composed and in lower case: u and four hex digits for each of the first eight UTF-16 units past
        // ASCII, so that a name of U+5FAE and U+4FE1 is u5faeu4fe1. A dotted capital I becomes the two characters Unicode's own lower
        // case gives it.
        static string Letters(string name)
        {
            string letters = String.Concat(name.Where(c => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))).ToLowerInvariant();
            if (letters.Length > 0) return letters[0] <= '9' ? "app" + letters : letters;
            try { return String.Concat(name.Normalize(NormalizationForm.FormC).Replace("\u0130", "i\u0307").ToLowerInvariant().Where(c => c >= '\u0080').Take(8).Select(c => "u" + ((int)c).ToString("x4", CultureInfo.InvariantCulture))); }
            // Half of a surrogate pair is no text to compose, and names no app.
            catch (ArgumentException) { return ""; }
        }
        public static bool IsKey(string key) { return key != null && KeyForm.IsMatch(key); }
        // The key, or null for a name that can be no app's: an empty one, one longer than 64 characters, with a space at either end or a
        // control character, or whose characters are no key.
        public static string Key(string name)
        {
            if (String.IsNullOrEmpty(name) || name.Length > 64 || name != name.Trim() || name.Any(Char.IsControl)) return null;
            string key = Letters(name);
            return IsKey(key) ? key : null;
        }

        // The app a name is, or null. alone: of ArtCraft's alone, never one the user added: what a published path is must not change
        // with the apps that are added on this PC.
        public string Named(string name, bool alone)
        {
            if (String.IsNullOrEmpty(name)) return null;
            return (alone ? ownNames : names).GetOrAdd(name, one => {
                // An app the user added is told by its whole name, whatever words it has.
                App app = alone || added.Count == 0 ? null : Find(added, Letters(one));
                if (app != null) return app.Key;
                string folded = Fold(one);
                app = Excluded.IsMatch(folded) ? null : Own(folded);
                return app == null ? null : app.Key;
            });
        }
        // Whether a name would be an ArtCraft app's without a word such as help in it.
        public bool IsExcluded(string name) { string folded = Fold(name); return Excluded.IsMatch(folded) && Own(folded) != null; }
        // What is known of the added apps whose names have the letters of this one.
        IEnumerable<App> Alike(string name) { string key = Told ? Key(name) : null; return key == null ? Enumerable.Empty<App>() : added.Where(app => app.Letters == key); }
        // Whether a shortcut or a program of this name can be an app's.
        public bool MayBe(string name) { return Named(name, false) != null || Alike(name).Any(); }
        // The app a shortcut of this name is, or null. info: what the shortcut says. An app the user added is told by the program it
        // starts as well, because Notepad and Notepad++ have the same letters. While its programs are not known, or the shortcut
        // can't be read (null), the exact name decides. Any other shortcut is ArtCraft's by its name, or nobody's. One to a Store app
        // is never ArtCraft's. Added apps known by their names alone go by the letters.
        public string Of(string name, LinkInfo info)
        {
            bool store = info != null && info.StoreApp != null;
            if (!Told) { string named = Named(name, false); return store && named != null && IsOwn(named) ? null : named; }
            App[] alike = Alike(name).ToArray();
            string program = alike.Length == 0 || info == null ? null : ProgramIdentity.Of(info);
            App app = (program == null ? null : alike.FirstOrDefault(one => one.Programs != null && one.Programs.Contains(program))) ??
                alike.FirstOrDefault(one => (one.Programs == null || info == null) && one.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            return app != null ? app.Key : store ? null : Named(name, true);
        }
        // The app a record is about. A shortcut of an app the user added is that app's, whatever its record said before the app was
        // added: "PhotoCraft with Roodini" was PhotoCraft's until then. read: gives what the shortcut says, and is asked only for one
        // that can be an added app's.
        public string OfRecord(string path, string recorded, Func<string, LinkInfo> read)
        {
            string name = Path.GetFileNameWithoutExtension(path), app = added.Count == 0 ? null : Of(name, Alike(name).Any() ? read(path) : null);
            return app != null && IsCustom(app) ? app : recorded ?? Named(name, false);
        }
        // Whether a name, of a shortcut or of a program's file, is an app's.
        public bool IsNamed(string name, string app)
        {
            App one = Told ? Find(added, app) : null;
            return one != null ? one.Letters == Key(name) : app != null && app.Equals(Named(name, false), StringComparison.OrdinalIgnoreCase);
        }
        // Whether a program is an app's: one the user added it by, or one with the app's name.
        public bool Starts(string app, string program, string arguments)
        {
            App one = Told ? Find(added, app) : null;
            return one != null && one.Programs != null ? one.Programs.Contains(ProgramIdentity.Of(program, arguments) ?? "") : IsNamed(Path.GetFileNameWithoutExtension(program ?? ""), app);
        }
        // Whether a shortcut whose record names an added app opens something else: 1.39 to 1.41 went by the letters of the names alone.
        // A pin can have any name, so its own says nothing. A program that is gone may have been the app's, before an update that
        // moved it.
        public bool IsStray(string app, LinkFacts link)
        {
            App one = Told && link != null ? Find(added, app) : null;
            if (one == null || one.Programs == null || (link.Advertised && !link.Resolved) || (link.Exe.Length > 0 && !StoreApp.IsThere(link.Exe) && !Directory.Exists(link.Exe))) return false;
            return !Starts(app, link.Exe, link.Arguments);
        }
        // The app whose art for all of its files the stem of an image in a FileTypes folder names, or null: the app's whole name, one
        // separator, then "files". What stands before them says whose it is, so "PhotoCraft with Roodini-files" is not PhotoCraft's. An
        // app beyond ArtCraft's need not be added here.
        public string ArtForFiles(string stem)
        {
            string folded = Fold(stem);
            if (!OfFiles.IsMatch(folded)) return null;
            App app = own.Find(one => one.Files.IsMatch(folded));
            string key = app != null ? app.Key : Key(stem.Substring(0, stem.Length - 6));
            return app == null && IsOwn(key) ? null : key;
        }
        // Whose art an image in a FileTypes folder that names no format is, or null. beyond: an app's that is none of ArtCraft's. Any
        // other name that starts with an ArtCraft app, such as PhotoCraft-PSD, is that app's icon for every listed file type it opens.
        public string OwnerOfFiles(string stem, out bool beyond)
        {
            string app = ArtForFiles(stem);
            beyond = app != null && !IsOwn(app);
            return app ?? Named(stem, true);
        }
        // Whether the art of an app for all its files also draws file types outside BetterIcon's list: its published name is exactly
        // the app's name, one separator and "files".
        public bool OptsIn(string stem, string app) { return ArtForFiles(stem) == app && (IsOwn(app) || IsCustom(app)); }
    }

    // JSON: objects as dictionaries, lists as arrays, true and false, and everything else as its text. PowerShell takes
    // longer for it, and the window's JavaScriptSerializer is not there in PowerShell 7, which can run the command-line scripts.
    public static class JsonText
    {
        public static object Read(string file) { return Parse(File.ReadAllText(file)); }
        public static object Parse(string text)
        {
            using (XmlDictionaryReader reader = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(text), XmlDictionaryReaderQuotas.Max)) return Of(XElement.Load(reader));
        }
        static object Of(XElement item)
        {
            switch ((string)item.Attribute("type")) {
                case "object": return item.Elements().ToDictionary(one => (string)one.Attribute("item") ?? one.Name.LocalName, Of);
                case "array": return item.Elements().Select(Of).ToArray();
                case "boolean": return (bool)item;
                case "null": return null;
                default: return item.Value;
            }
        }
    }

    // What a shortcut starts and shows, with the variables in its paths filled in. Exe is a Store app's target where it starts one.
    public sealed class LinkFacts
    {
        public string Exe = "", Arguments = "", IconPath = "", Identity = "", Stamp = "";
        public int IconIndex, ComponentState;
        public bool Advertised;
        public LinkFacts() { }
        public LinkFacts(LinkInfo info)
        {
            Exe = Environment.ExpandEnvironmentVariables(ProgramIdentity.Target(info)); Arguments = info.Arguments ?? "";
            IconPath = String.IsNullOrWhiteSpace(info.IconPath) ? "" : Environment.ExpandEnvironmentVariables(info.IconPath).Trim().Trim('"'); IconIndex = info.IconIndex;
            Identity = info.InstallerIdentity ?? ""; Advertised = info.Advertised; ComponentState = info.ComponentState; Stamp = info.Stamp;
        }
        // Whether the program is there. A shortcut left over from an app that is gone is none of the user's apps.
        public bool Starts { get { return Exe.Length > 0 && StoreApp.IsThere(Exe); } }
        // The icon's place in the folder of its program, or null where it is somewhere else: an update can take both to a new folder.
        public string IconBeside { get { int end = Exe.LastIndexOf('\\'); return end > 0 && IconPath.StartsWith(Exe.Substring(0, end + 1), StringComparison.OrdinalIgnoreCase) ? IconPath.Substring(end) : null; } }
        public bool Resolved { get { return Starts && (StoreApp.Of(Exe) != null || Path.IsPathRooted(Exe)) && (!Advertised || (Identity.Length > 0 && ComponentState == 3)); } }
        // An app rewrites its shortcut with no icon of its own, or with one in Windows Installer's hidden cache of a product's icons.
        public bool ShowsInstallerIcon
        {
            get {
                return new[] { Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\Installer", Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) + @"\Microsoft\Installer" }
                    .Any(cache => Regex.IsMatch(IconPath, "^" + Regex.Escape(cache) + @"\\\{[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\}\\[^\\]+\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
            }
        }
        // A pin is an app's when it starts the same program with the same options as a shortcut of the app. A renamed pin can identify
        // an app. Generic hosts, documents and shell IDs cannot. Arguments are case-sensitive, the path is not.
        public string PinKey(KnownApps apps)
        {
            if (!Starts || !Regex.IsMatch(Exe, @"^[a-z]:[\\/]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) || !Path.GetExtension(Exe).Equals(".exe", StringComparison.OrdinalIgnoreCase) || !apps.MayBe(Path.GetFileNameWithoutExtension(Exe))) return null;
            return Path.GetFullPath(Exe).ToUpperInvariant() + "\0" + Arguments;
        }
    }

    // The folders of one scope.
    public sealed class ShortcutPlaces
    {
        // State: BetterIcon's folder with the records. Shared: where the shortcuts for everyone are, whatever the scope. PinRoots: the
        // folders whose shortcuts say whose a taskbar pin is, or null where pins are left alone.
        public readonly string Scope, State, Pins;
        public readonly string[] Roots, Shared, PinRoots, IconRoots;
        // links, records: folders that a fixture's request or the command line names, or null for this PC's. The others are this PC's:
        // the user's own and the shared shortcuts and records, and the taskbar pins.
        public ShortcutPlaces(string scope, string[] links, string records, string[] own, string[] shared, string ownRecords, string sharedRecords, string pins)
        {
            bool all = scope.Equals("AllUsers", StringComparison.OrdinalIgnoreCase);
            Scope = all ? "AllUsers" : "CurrentUser"; Pins = pins; Shared = shared.Select(FileFacts.Full).ToArray();
            State = FileFacts.Full(String.IsNullOrEmpty(records) ? all ? sharedRecords : ownRecords : records);
            Roots = (links ?? (all ? shared : own)).Concat(all || !Directory.Exists(StoreApps(State)) ? new string[0] : new[] { StoreApps(State) }).Select(FileFacts.Full).ToArray();
            if (links == null && !all) PinRoots = Roots.Concat(Shared).ToArray();
            IconRoots = new[] { ownRecords, sharedRecords, State }.Select(folder => Path.Combine(folder, "icons")).ToArray();
        }
        // The folders of this PC, unless a fixture names its own.
        public static ShortcutPlaces Of(string scope, string[] links, string records)
        {
            return new ShortcutPlaces(scope, links, records, Folders("CurrentUser"), Folders("AllUsers"), Records("CurrentUser"), Records("AllUsers"), Taskbar);
        }
        static string At(Environment.SpecialFolder folder, string name) { return Path.Combine(Environment.GetFolderPath(folder), name); }
        public static string Taskbar { get { return At(Environment.SpecialFolder.ApplicationData, @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"); } }
        public static string Records(string scope) { return At(scope == "AllUsers" ? Environment.SpecialFolder.CommonApplicationData : Environment.SpecialFolder.LocalApplicationData, "BetterIcon-Craft Apps"); }
        // BetterIcon's own folder, beside the user's records, with a shortcut to each Store app the user added. They must not be in the
        // Start menu, which lists these apps anyway. While a shortcut to one is there, however it is made, Windows shows an empty square
        // for the open app on the taskbar, and takes the shortcut for the app where a program asks for that by its ID.
        public static string StoreApps(string records) { return Path.Combine(records, "store-apps"); }
        // The Desktop and the Start menu.
        public static string[] Folders(string scope)
        {
            return (scope == "AllUsers" ? new[] { Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.CommonPrograms } : new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.Programs })
                .Select(Environment.GetFolderPath).Where(Directory.Exists).ToArray();
        }
        public bool IsPin(string path) { return Path.GetDirectoryName(path).Equals(Pins, StringComparison.OrdinalIgnoreCase); }
        // By this a Restore knows that the records are still the ones it was asked about.
        public string RecordsHash { get { string file = Path.Combine(State, "manifest.json"); return File.Exists(file) ? FileFacts.Digest(file).ToUpperInvariant() : "missing"; } }
    }

    // What BetterIcon has written down of a shortcut it changed (manifest.json).
    public sealed class ShortcutRecord
    {
        public const string Unreadable = "Cannot read the backup manifest (manifest.json), BetterIcon's record of the shortcuts it changed. Nothing was changed. The original shortcuts are still in the backups folder beside it.";
        static readonly Regex Digest = new Regex(@"^[a-f0-9]{64}\z", RegexOptions.CultureInvariant), Backup = new Regex(@"^[0-9a-f]{64}-[0-9a-f]{64}\.lnk\z", RegexOptions.CultureInvariant), IconName = new Regex(@"^[a-zA-Z0-9_.-]+\.ico\z", RegexOptions.CultureInvariant);
        public string Id, Path, Application, Theme, OriginalHash, BackupFile, AppliedHash, PendingHash, IconFile;
        // The shortcut's update is written down, and its icon is still to be put back.
        public bool Pending;
        // Whether a shortcut with these contents is as BetterIcon left it, was about to leave it, or found it.
        public bool Owns(string hash) { return hash == AppliedHash || (!String.IsNullOrEmpty(PendingHash) && hash == PendingHash) || hash == OriginalHash; }

        // The records of a scope, checked before anything goes by them. Null: there are none, or they are the other scope's, as in a
        // fixture with one folder for both.
        public static List<ShortcutRecord> Read(ShortcutPlaces places)
        {
            string file = System.IO.Path.Combine(places.State, "manifest.json");
            if (!File.Exists(file)) return null;
            try {
                FileFacts.CheckRegular(file);
                var state = (Dictionary<string, object>)JsonText.Read(file);
                string scope = (string)state["Scope"];
                if (scope != places.Scope && (scope == "CurrentUser" || scope == "AllUsers")) return null;
                if ((string)state["Product"] != "BetterIcon-Craft Apps Windows" || (string)state["SchemaVersion"] != "1" || scope != places.Scope) throw new InvalidDataException("Unknown product, schema or scope.");
                var records = List(state["Entries"]).Select(entry => Read((Dictionary<string, object>)entry, places)).ToList();
                if (records.Select(record => record.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() < records.Count) throw new InvalidDataException("Duplicated shortcut identity.");
                object last;
                if (state.TryGetValue("LastApply", out last)) CheckLastApply((Dictionary<string, object>)last);
                return records;
            }
            catch (Exception error) { System.Diagnostics.Trace.WriteLine("BetterIcon records: " + file + ": " + error.Message); throw new InvalidDataException(Unreadable); }
        }
        static ShortcutRecord Read(Dictionary<string, object> entry, ShortcutPlaces places)
        {
            object value = entry["Theme"];
            var record = new ShortcutRecord { Theme = value as string, Id = (string)entry["Id"], Path = (string)entry["Path"], OriginalHash = (string)entry["OriginalHash"], BackupFile = (string)entry["BackupFile"], AppliedHash = (string)entry["AppliedHash"],
                PendingHash = (string)entry["PendingHash"], IconFile = (string)entry["IconFile"], Application = entry.TryGetValue("Application", out value) ? (string)value : null, Pending = entry.TryGetValue("ReapplyPending", out value) && (bool)value };
            if (!System.IO.Path.IsPathRooted(record.Path) || !System.IO.Path.GetExtension(record.Path).Equals(".lnk", StringComparison.OrdinalIgnoreCase) || record.Id != FileFacts.PathId(record.Path)) throw new InvalidDataException("Invalid shortcut path or identity.");
            if (!Digest.IsMatch(record.OriginalHash) || !Digest.IsMatch(record.AppliedHash) || (!String.IsNullOrEmpty(record.PendingHash) && !Digest.IsMatch(record.PendingHash))) throw new InvalidDataException("Invalid file digest.");
            if (record.BackupFile != record.Id + "-" + record.OriginalHash + ".lnk" || (!String.IsNullOrEmpty(record.IconFile) && !IconName.IsMatch(record.IconFile))) throw new InvalidDataException("Invalid backup or icon filename.");
            if (places.Scope == "AllUsers" ? places.IsPin(record.Path) : FileFacts.Under(record.Path, places.Shared)) throw new InvalidDataException("A shortcut of the other scope.");
            // Fields added in 1.28.0 for app updates. Older builds keep them when they rewrite the manifest.
            if (entry.TryGetValue("Superseded", out value)) foreach (Dictionary<string, object> old in List(value))
                if (!Digest.IsMatch((string)old["OriginalHash"]) || !Backup.IsMatch((string)old["BackupFile"]) || ((string)old["Reason"]).Length > 400) throw new InvalidDataException("Invalid superseded backup record.");
            return record;
        }
        static void CheckLastApply(Dictionary<string, object> last)
        {
            object derived; DateTime when;
            if (((string)last["Theme"]).Length > 400 || !DateTime.TryParse((string)last["Utc"], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out when) || (last.TryGetValue("Derived", out derived) && !(derived is bool)))
                throw new InvalidDataException("Invalid record of the last Apply.");
        }
        // PowerShell writes a list of one as the one alone where it is told to.
        static object[] List(object value) { return value as object[] ?? new[] { value }; }
    }

    // How a shortcut BetterIcon changed is now, and what that makes of it (Change).
    public sealed class ShortcutFacts
    {
        public string Path, Application, OriginalHash, Hash = "";
        // Since: when BetterIcon gave it its icon.
        public DateTime Written, Since;
        // Owned: its contents are ones BetterIcon knows. Returned: they are the original ones again, and somebody else wrote them: BetterIcon's own
        // Restore removes the record. Together: since BetterIcon gave it its icon, the program or the icon's file was replaced, within
        // an hour of when the shortcut was written. Linked: its path runs through a link now. Damaged: the file opens but holds no shortcut.
        // Busy: Windows Installer is at work.
        public bool Exists, Readable, Owned, Returned, Together, Pending, Linked, Damaged, Busy;
        // Backup: the shortcut as it was before BetterIcon changed it, or null where its copy is not the one that was made then.
        public LinkFacts Link, Backup;
        public string[] IconRoots;

        // First match wins. background: a check that nobody asked for also waits for Windows Installer and for a write to settle.
        public string Change(KnownApps apps, bool background)
        {
            // A record whose path now runs through a link is left exactly as it is.
            if (Linked) return "Owned";
            bool ours = Owned && !Pending && !Returned;
            if (background && Busy && !ours) return "InFlux";
            if (!Exists) return "Missing";
            // A background check waits for a file that is still being written. A person's Apply or Restore sees an empty or unparsable
            // file as changed while Windows Installer is idle, instead of "being updated" forever.
            if (!Readable || Link == null) return !background && Damaged && !Busy ? "Damaged" : "InFlux";
            if (ours) return "Owned";
            // Written in the last few seconds: let it settle.
            if (background && Fresh(Written)) return "InFlux";
            if (Owned && !Returned) return Hash == OriginalHash ? "Updated" : "Owned";
            if (!Link.Resolved) return "Stale";
            if (!apps.Starts(Application, Link.Exe, Link.Arguments) && !(Backup != null && Backup.Exe.Equals(Link.Exe, StringComparison.OrdinalIgnoreCase) && Backup.Arguments == Link.Arguments)) return "Replaced";
            if (FileFacts.Under(Link.IconPath, IconRoots)) return "Edited";
            if (Link.IconPath.Length == 0 || Link.ShowsInstallerIcon) return "Updated";
            // Whoever picks the app's own icon by hand leaves the rest of the shortcut. An update writes it anew, or opens it and sets the same once more.
            // Written anew, it can name an icon file that came into the program's folder with the update.
            bool written = Backup != null && Link.Stamp != Backup.Stamp, anew = written || (Backup != null && Together);
            bool native = Link.IconPath.Equals(Link.Exe, StringComparison.OrdinalIgnoreCase);
            bool before = Backup != null && Link.IconIndex == Backup.IconIndex && (Link.IconPath.Equals(Backup.IconPath, StringComparison.OrdinalIgnoreCase) || (Link.IconBeside != null && Link.IconBeside.Equals(Backup.IconBeside, StringComparison.OrdinalIgnoreCase)));
            if (!native && !before && !(written && Together && Link.IconBeside != null)) return "Custom";
            return anew ? "Updated" : "Reverted";
        }
        // Written in the last five seconds, so an installer may still be at it. A time ahead of the clock, after that was set back,
        // never settles, so it counts as settled.
        public static bool Fresh(DateTime written) { DateTime now = DateTime.UtcNow; return written > now.AddSeconds(-5) && written <= now.AddSeconds(2); }
    }

    // Reads each shortcut once, however many ask for it: the plan of both scopes, the pins' and the records'. Whoever has to know how
    // the shortcuts are now makes a new one.
    public sealed class ShortcutReader
    {
        sealed class Found { public string Digest, Error; public LinkInfo Info; public LinkFacts Facts { get { return Info == null ? null : new LinkFacts(Info); } } }
        readonly KnownApps apps;
        readonly Func<bool> busy;
        readonly ConcurrentDictionary<string, Lazy<Found>> read = new ConcurrentDictionary<string, Lazy<Found>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, FileInfo[]> folders = new Dictionary<string, FileInfo[]>(StringComparer.OrdinalIgnoreCase);
        // installing: whether Windows Installer is at work. Fixtures say it in another way than Windows (Installing).
        public ShortcutReader(KnownApps known, Func<bool> installing) { apps = known; busy = installing; }

        // The digest first, then what the shortcut says: whoever writes later compares the digest again right before. Another program
        // can have a shortcut for itself for a moment, above all a new one: a virus scanner or a backup, for one. It is tried again, as
        // where one is written (NextShortcut.Again), for half a second from the first that was held, however many are.
        readonly System.Diagnostics.Stopwatch held = new System.Diagnostics.Stopwatch();
        Found Read(string path)
        {
            return read.GetOrAdd(path, one => new Lazy<Found>(delegate {
                while (true) {
                    Found found = new Found();
                    try { found.Digest = FileFacts.Digest(one); found.Info = ShellLink.Read(one); return found; }
                    catch (Exception error) {
                        found.Error = error.Message;
                        if (!FileFacts.Held(error) || held.ElapsedMilliseconds >= 500) return found;
                    }
                    held.Start(); Thread.Sleep(50);
                }
            })).Value;
        }
        // Several at a time, on threads of their own: shell links want an apartment, which the pool's threads don't have.
        void ReadAhead(IEnumerable<string> paths)
        {
            string[] waiting = paths.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            int next = -1;
            Thread[] threads = Enumerable.Range(0, Math.Min(Math.Min(4, Environment.ProcessorCount), (waiting.Length + 3) / 4)).Select(i => new Thread(() => { int at; while ((at = Interlocked.Increment(ref next)) < waiting.Length) Read(waiting[at]); }) { IsBackground = true }).ToArray();
            foreach (Thread thread in threads) { thread.SetApartmentState(ApartmentState.STA); thread.Start(); }
            foreach (Thread thread in threads) thread.Join();
        }
        // The shortcuts of a folder and its subfolders that can be an app's.
        FileInfo[] Links(string root)
        {
            FileInfo[] files;
            if (folders.TryGetValue(root, out files)) return files;
            files = FileFacts.Find(root, new[] { ".lnk" }, false).Where(file => apps.MayBe(Name(file))).OrderBy(file => file.FullName, StringComparer.CurrentCultureIgnoreCase).ToArray();
            return folders[root] = files;
        }
        static string Name(FileInfo file) { return Path.GetFileNameWithoutExtension(file.Name); }
        string OfRecord(ShortcutRecord record) { return apps.OfRecord(record.Path, record.Application, path => Read(path).Info); }

        // How a shortcut that BetterIcon changed is now.
        public ShortcutFacts Facts(ShortcutRecord record, ShortcutPlaces places, bool background)
        {
            ShortcutFacts facts = new ShortcutFacts { Path = record.Path, Application = OfRecord(record), OriginalHash = record.OriginalHash, Pending = record.Pending, IconRoots = places.IconRoots, Busy = background && busy() };
            // A path that now runs through a link is never followed. Apply and Restore refuse it with their own message.
            facts.Linked = FileFacts.IsLinked(record.Path);
            FileInfo file = new FileInfo(record.Path);
            if (facts.Linked || !(facts.Exists = file.Exists)) return facts;
            Found now = Read(record.Path);
            facts.Written = file.LastWriteTimeUtc; facts.Hash = now.Digest ?? ""; facts.Owned = record.Owns(facts.Hash);
            facts.Readable = now.Info != null && file.Length > 0; facts.Link = now.Facts; facts.Damaged = now.Digest != null && !facts.Readable;
            // Contents that are copied back, as a Restore does it whose records can't be saved, come with their old time.
            facts.Returned = facts.Readable && facts.Hash == record.OriginalHash && facts.Hash != record.AppliedHash && String.IsNullOrEmpty(record.PendingHash) && Math.Abs((facts.Written - File.GetLastWriteTimeUtc(Kept(record, places))).TotalSeconds) > 3;
            // An installer writing the file right now explains it. Otherwise a person's Apply or Restore sees a damaged file.
            if (facts.Damaged && !background) facts.Busy = busy();
            if (facts.Returned) facts.Backup = facts.Link;
            else if (!facts.Owned) { LinkInfo original = Original(record, places); if (original != null) facts.Backup = new LinkFacts(original); }
            // The kept copy was made, or its time renewed, as the shortcut got its icon.
            facts.Since = File.GetCreationTimeUtc(Kept(record, places));
            facts.Together = facts.Readable && facts.Backup != null && new[] { facts.Link.Exe, facts.Link.IconPath }.Select(FileFacts.PutThere).Any(put => put > facts.Since && Math.Abs((facts.Written - put).TotalHours) <= 1);
            return facts;
        }
        string Change(ShortcutRecord record, ShortcutPlaces places) { return Facts(record, places, false).Change(apps, false); }
        static string Kept(ShortcutRecord record, ShortcutPlaces places) { return Path.Combine(places.State, "backups", record.BackupFile); }
        // The shortcut as it was before BetterIcon changed it, or null when its copy is not the one that was made then.
        LinkInfo Original(ShortcutRecord record, ShortcutPlaces places)
        {
            string kept = Kept(record, places);
            if (FileFacts.IsLinked(kept) || !File.Exists(kept)) return null;
            Found copy = Read(kept);
            return copy.Digest == record.OriginalHash ? copy.Info : null;
        }
        // Whether Windows Installer is changing something. The module looks further than this (Test-InstallerBusy).
        public static bool Installing()
        {
            Mutex running;
            try { if (!Mutex.TryOpenExisting(@"Global\_MSIExecute", out running)) return false; running.Dispose(); return true; }
            catch (UnauthorizedAccessException) { return true; }
            catch (IOException) { return false; }
        }

        // ---- The icons of a pack on this computer --------------------------------------------------------------------------------
        // SVG, ICO, WebP, then PNG.
        static readonly string[] Types = { ".svg", ".ico", ".webp", ".png" };
        // The artwork files of each app, by app: two of one format are ambiguous. The pack folder's own files are its published icons.
        // Copies kept in subfolders, such as editable sources in svg, serve only an app the folder itself has no icon for. A WebP that
        // cannot be used gives way to the next format; with none left, the app is left out with that WebP's cause (problems). shared:
        // for shortcuts that an elevated worker changes, which may read WebP in fewer ways.
        public Dictionary<string, string[]> Icons(string pack, bool shared, IDictionary<string, string> problems)
        {
            string root = FileFacts.Full(pack);
            Dictionary<string, string> unusable = null;
            var icons = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var app in FileFacts.Find(root, Types, true).GroupBy(file => apps.Named(Name(file), false), StringComparer.OrdinalIgnoreCase).Where(group => group.Key != null)) {
                FileInfo[] own = app.Where(file => file.DirectoryName.TrimEnd('\\').Equals(root, StringComparison.OrdinalIgnoreCase)).ToArray();
                string cause = null; string[] chosen = null;
                foreach (string type in Types) {
                    string[] same = (own.Length > 0 ? own : app.ToArray()).Where(file => file.Extension.Equals(type, StringComparison.OrdinalIgnoreCase)).Select(file => file.FullName).OrderBy(path => path, StringComparer.CurrentCultureIgnoreCase).ToArray();
                    if (same.Length == 0) continue;
                    string problem = null;
                    if (same.Length == 1 && type == ".webp" && !(unusable ?? (unusable = WebpProblems(root))).TryGetValue(same[0], out problem)) problem = WebpArtwork.Problem(same[0], false, shared);
                    if (problem == null) { chosen = same; break; }
                    cause = cause ?? problem;
                }
                if (chosen != null) icons[app.Key] = chosen; else problems[app.Key] = cause;
            }
            return icons;
        }
        // WebP files a download found unusable, by full path: '<relative path><TAB><cause>' lines in .webp-problems. A download made
        // while this PC had no WebP decoder names its WebP files in .webp-unchecked instead. Once a decoder exists, they get the full
        // decode the download could not give them, before anything chooses them: a file that fails joins .webp-problems, so its PNG twin
        // stays in use, as if the decoder had been there all along.
        public static Dictionary<string, string> WebpProblems(string pack)
        {
            var problems = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string list = Path.Combine(pack, ".webp-problems"), left = Path.Combine(pack, ".webp-unchecked");
            // The full path of a file the pack's own record names, or null for a name that leaves the pack folder.
            Func<string, string> inside = name => { name = name.Replace('/', '\\'); return name.Length == 0 || Path.IsPathRooted(name) || Regex.IsMatch(name, @"(^|\\)\.\.(\\|$)|:") ? null : Path.GetFullPath(Path.Combine(pack, name)); };
            try {
                if (File.Exists(list)) foreach (string[] parts in File.ReadAllLines(list).Select(line => line.Split('\t'))) {
                    string file = parts.Length == 2 && parts[1].Length > 0 ? inside(parts[0]) : null;
                    if (file != null) problems[file] = parts[1];
                }
                if (!File.Exists(left) || !WebpArtwork.DecoderAvailable) return problems;
                List<string> found = new List<string>(), waiting = new List<string>();
                foreach (string name in File.ReadAllLines(left)) {
                    string file = inside(name);
                    if (file == null || problems.ContainsKey(file) || !File.Exists(file)) continue;
                    string cause = WebpArtwork.Problem(file, true, false);
                    if (WebpArtwork.FileCause(cause)) { problems[file] = cause; found.Add(name + "\t" + cause); } else if (cause != null) waiting.Add(name);
                }
                // Recorded once, by a BetterIcon that is not elevated: the pack folder belongs to this account.
                if (LibWebP.Elevated) return problems;
                if (found.Count > 0) File.AppendAllLines(list, found);
                if (waiting.Count > 0) File.WriteAllLines(left, waiting); else File.Delete(left);
            }
            catch (IOException error) { System.Diagnostics.Trace.WriteLine("BetterIcon WebP problems: " + error.Message); }
            catch (UnauthorizedAccessException error) { System.Diagnostics.Trace.WriteLine("BetterIcon WebP problems: " + error.Message); }
            return problems;
        }

        // The apps' shortcuts, and any others with a record, that start a program which is there.
        public string[] Working(ShortcutPlaces user, ShortcutPlaces shared)
        {
            string[] paths = Roots(user, shared).SelectMany(Links).Select(file => file.FullName).Concat(new[] { user, shared }.SelectMany(Records).Select(record => record.Path)).Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists).ToArray();
            ReadAhead(paths);
            return paths.Where(path => { LinkFacts link = Read(path).Facts; return link != null && link.Starts; }).ToArray();
        }

        // ---- What an Apply would do --------------------------------------------------------------------------------------------------
        sealed class Candidate { public FileInfo File; public string Application; public bool Pin; }
        // theme, folder: the ID and the folder of a pack on this computer. only: these apps' shortcuts alone, or null.
        public List<PlanItem> Plan(string theme, string folder, ShortcutPlaces places, string[] only)
        {
            // Apps whose only artwork is WebP that cannot be used are missing, with the cause. For shared shortcuts that is judged as the
            // elevated Apply will judge it.
            Dictionary<string, string> problems = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), damage = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string[]> icons = Icons(folder, places.Scope == "AllUsers", problems);
            // Records name shortcuts that an app update or a person changed. Where they can't be read nothing is changed, so the plan says
            // that of each shortcut that would be.
            string unreadable = null; List<ShortcutRecord> records = null;
            try { records = ShortcutRecord.Read(places); } catch (InvalidDataException error) { unreadable = error.Message; }
            var plan = new List<PlanItem>();
            foreach (Candidate one in Candidates(places)) {
                if (only != null && !only.Contains(one.Application, StringComparer.OrdinalIgnoreCase)) continue;
                string app = one.Application, path = one.File.FullName, cause;
                Found now = Read(path);
                // The plan is about the same apps as the lists (Apps).
                if (now.Info != null && !now.Facts.Starts) continue;
                PlanItem row = new PlanItem { Application = app, Shortcut = path, Icon = "", Theme = theme, Status = "Ready", Reason = "", OriginalHash = "", Change = "", Worn = "" };
                plan.Add(row);
                string[] art;
                if (places.Scope == "CurrentUser" && FileFacts.Under(path, places.Shared)) { row.Status = "Skipped"; row.Reason = "Use -Scope AllUsers for shared shortcuts."; continue; }
                if (!icons.TryGetValue(app, out art)) { row.Status = "Missing icon"; row.Reason = problems.TryGetValue(app, out cause) ? cause : "No SVG, ICO, WebP or PNG found for " + apps.Title(app) + "."; continue; }
                if (art.Length != 1) { row.Status = "Ambiguous icon"; row.Reason = "Multiple artwork files match " + apps.Title(app) + "."; continue; }
                row.Icon = art[0];
                if (one.Pin) row.Reason = "Existing taskbar pin";
                try {
                    FileFacts.CheckRegular(path);
                    if ((one.File.Attributes & FileAttributes.ReadOnly) != 0) throw new IOException("The shortcut is read-only.");
                    row.OriginalHash = now.Digest ?? "";
                    if (now.Error != null) throw new IOException(now.Error);
                    ShortcutRecord record = records == null ? null : records.Find(each => each.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
                    if (record != null && !record.Owns(now.Digest)) {
                        string change = Change(record, places);
                        row.Change = change == "Owned" || change == "Missing" ? "" : change;
                        if (row.Reason.Length == 0 && row.Change.Length > 0) row.Reason = change == "Updated" ? "Updated by the app. BetterIcon saves the new shortcut first." : change == "Reverted" ? "Set back to the app's own icon outside BetterIcon."
                            : change == "InFlux" ? "Being updated. Try again in a moment." : "Changed outside BetterIcon. Apply leaves it as it is.";
                    }
                    else if (record != null && record.Theme == theme && now.Info.IconIndex == 0 && !String.IsNullOrEmpty(record.IconFile) &&
                        Path.Combine(places.State, "icons", record.IconFile).Equals(now.Info.IconPath, StringComparison.OrdinalIgnoreCase)) row.Worn = now.Info.IconPath;
                }
                catch (Exception error) { row.Status = "Unreadable"; row.Reason = error.Message; continue; }
                if (unreadable != null) { row.Status = "Unreadable"; row.Reason = unreadable; continue; }
                // Said before anything is confirmed, as of an app the pack has no artwork for.
                if (!damage.TryGetValue(app, out cause)) damage[app] = cause = ArtworkFile.ProblemOf(art[0]);
                if (cause != null) { row.Status = "Missing icon"; row.Reason = cause; }
            }
            return plan;
        }
        // Whether an Apply of this plan would change nothing: each shortcut that is to have the pack's icon shows one it got from that pack,
        // and the pack's artwork still makes that icon, which an update of the pack or of BetterIcon may have changed. The icons are made
        // to tell, so only once all of them show the pack.
        public static bool InPlace(IEnumerable<PlanItem> plan)
        {
            PlanItem[] rows = plan.Where(row => row.Status == "Ready" && new[] { "", "Updated", "Reverted" }.Contains(row.Change ?? "")).ToArray();
            if (rows.Length == 0 || rows.Any(row => String.IsNullOrEmpty(row.Worn))) return false;
            PlanItem[] each = rows.GroupBy(row => row.Worn + "|" + row.Icon, StringComparer.OrdinalIgnoreCase).Select(same => same.First()).ToArray();
            IconBatch icons = new IconBatch(each.Select(row => row.Icon).ToArray());
            try { return each.All(row => FileFacts.Digest(row.Worn) == FileFacts.Digest(icons.Of(row.Icon))); }
            catch (Exception error) { System.Diagnostics.Trace.WriteLine("BetterIcon icons in place: " + error.Message); return false; }
        }
        // The shortcuts of the apps in the folders of a scope, then the taskbar pins of the same apps.
        IEnumerable<Candidate> Candidates(ShortcutPlaces places)
        {
            foreach (string root in places.Roots) if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Shortcut directory does not exist: " + root);
            FileInfo[] files = places.Roots.SelectMany(Links).Where(file => !places.IsPin(file.FullName)).ToArray(), pins = new FileInfo[0], all = pins;
            try { if (places.PinRoots != null) pins = FileFacts.Find(places.Pins, new[] { ".lnk" }, false).Where(file => places.IsPin(file.FullName)).OrderBy(file => file.FullName, StringComparer.CurrentCultureIgnoreCase).ToArray(); }
            catch (Exception error) { System.Diagnostics.Trace.WriteLine("BetterIcon pins: " + error.Message); }
            if (pins.Length > 0) all = places.PinRoots.SelectMany(Links).ToArray();
            ReadAhead(files.Concat(all).Concat(pins).Select(file => file.FullName));
            List<Candidate> found = files.GroupBy(file => file.FullName, StringComparer.OrdinalIgnoreCase).Select(same => same.First()).Select(file => new Candidate { File = file, Application = apps.Of(Name(file), Read(file.FullName).Info) }).ToList();
            // Whose program each one starts. Two apps' shortcuts to one program say nothing about a pin of it.
            var started = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (FileInfo file in all) {
                LinkFacts link = Read(file.FullName).Facts; string app = link == null ? null : apps.Of(Name(file), Read(file.FullName).Info), key = app == null ? null : link.PinKey(apps), before;
                if (key == null) continue;
                started[key] = !apps.IsNamed(Path.GetFileNameWithoutExtension(link.Exe), app) || (started.TryGetValue(key, out before) && !before.Equals(app, StringComparison.OrdinalIgnoreCase)) ? "" : app;
            }
            foreach (FileInfo pin in pins) {
                LinkFacts link = Read(pin.FullName).Facts; string key = link == null ? null : link.PinKey(apps), app;
                if (key != null && started.TryGetValue(key, out app)) found.Add(new Candidate { File = pin, Application = app, Pin = true });
            }
            return found.Where(one => !String.IsNullOrEmpty(one.Application));
        }

        // ---- What a Restore would do -------------------------------------------------------------------------------------------------
        // Every shortcut BetterIcon changed, or those of some apps (only), with what would become of it. Records that can't be read are
        // an InvalidDataException that says so.
        public List<ResultItem> Restore(ShortcutPlaces places, string[] only)
        {
            List<ShortcutRecord> records = ShortcutRecord.Read(places) ?? new List<ShortcutRecord>();
            ReadAhead(records.Select(record => record.Path));
            return records.Where(record => only == null || only.Contains(OfRecord(record), StringComparer.OrdinalIgnoreCase)).Select(record => {
                string change = Change(record, places);
                return new ResultItem { Shortcut = record.Path, Application = OfRecord(record), Status = "Preview", Message = change == "Updated" ? "Already shows the app's own icon after an update. BetterIcon clears its record; backups are kept."
                    : change == "Reverted" ? "Already shows the app's own icon. BetterIcon clears its record; backups are kept." : change == "InFlux" ? "Being updated. Try again in a moment."
                    : change == "Owned" || change == "Missing" ? "Restore original backup if the shortcut is unchanged." : "Changed outside BetterIcon. Left as it is." };
            }).ToList();
        }

        // ---- The apps as the lists show them -------------------------------------------------------------------------------------------
        // Where the user's own folders are a fixture's, there are no shared ones.
        static IEnumerable<string> Roots(ShortcutPlaces user, ShortcutPlaces shared) { return user.PinRoots == null ? user.Roots : user.Roots.Concat(shared.Roots); }
        // Records that can't be read count as none.
        static List<ShortcutRecord> Records(ShortcutPlaces places)
        {
            try { return ShortcutRecord.Read(places) ?? new List<ShortcutRecord>(); } catch (InvalidDataException) { return new List<ShortcutRecord>(); }
        }
        // Every shortcut of the apps with what it shows now, what it showed before BetterIcon, and whether that can be put back.
        public List<AppEntry> Apps(ShortcutPlaces user, ShortcutPlaces shared)
        {
            ShortcutPlaces[] places = { user, shared };
            var records = places.Select(place => Records(place).ToDictionary(record => record.Path, StringComparer.OrdinalIgnoreCase)).ToArray();
            FileInfo[] files = Roots(user, shared).SelectMany(Links).GroupBy(file => file.FullName, StringComparer.OrdinalIgnoreCase).Select(same => same.First()).ToArray();
            ReadAhead(files.Select(file => file.FullName).Concat(records.SelectMany((of, i) => of.Values.SelectMany(record => new[] { record.Path, Path.Combine(places[i].State, "backups", record.BackupFile) }))));
            // A pin that Windows rewrote in place still carries BetterIcon's icon and keeps supplying it to the windows of its app.
            var pins = new Dictionary<string, string>(StringComparer.Ordinal);
            if (user.PinRoots != null) foreach (ShortcutRecord record in records[0].Values.Where(record => user.IsPin(record.Path) && !FileFacts.IsLinked(record.Path) && File.Exists(record.Path))) {
                LinkInfo info = Read(record.Path).Info;
                if (info == null || Original(record, user) == null) continue;
                string key = new LinkFacts(info).PinKey(apps), change = Change(record, user), icon = change == "Owned" || change == "Edited" ? Managed(record, info, change, user) : null, before;
                if (key != null && icon != null) pins[key] = pins.TryGetValue(key, out before) && !before.Equals(icon, StringComparison.OrdinalIgnoreCase) ? "" : icon;
            }
            var entries = new List<AppEntry>();
            foreach (FileInfo file in files) {
                LinkInfo info = Read(file.FullName).Info;
                string app = info == null ? null : apps.Of(Name(file), info);
                LinkFacts link = app == null ? null : new LinkFacts(info);
                if (link == null || !link.Starts) continue;
                try {
                    int at = FileFacts.Under(file.FullName, shared.Shared) ? 1 : 0;
                    ShortcutRecord record; records[at].TryGetValue(file.FullName, out record);
                    LinkInfo original = record == null ? null : Original(record, places[at]);
                    string scope = places[at].Scope, change = record == null ? "" : Change(record, places[at]);
                    if (change == "Owned" || change == "Missing") change = "";
                    // What the shortcut showed before. Without a verified backup only the icon of an EXE or DLL can be an app's default: a
                    // themed ICO is none.
                    string shown = link.Exe, first = Environment.ExpandEnvironmentVariables((original ?? info).IconPath ?? ""); int index = 0;
                    if (original != null && new LinkFacts(original).Starts) shown = new LinkFacts(original).Exe;
                    if (Path.IsPathRooted(first)) {
                        first = FileFacts.Full(first);
                        bool native = new[] { ".exe", ".dll", ".icl" }.Contains(Path.GetExtension(first).ToLowerInvariant()) && !FileFacts.Under(first, places[at].IconRoots.Select(Path.GetDirectoryName).ToArray());
                        if ((original != null || native) && File.Exists(first)) { shown = first; index = (original ?? info).IconIndex; }
                    }
                    bool none = String.IsNullOrWhiteSpace(info.IconPath);
                    // The icon BetterIcon gives to the app's windows.
                    string key = link.PinKey(apps), applied = null;
                    bool pinned = key != null && pins.TryGetValue(key, out applied);
                    if (!pinned && original != null && (change == "" || change == "Updated" || change == "Edited")) applied = Managed(record, info, change, places[at]);
                    entries.Add(new AppEntry { Application = app, Name = Name(file), Shortcut = file.FullName, Change = change, Target = link.Exe, Arguments = link.Arguments, AppliedIconPath = applied ?? "",
                        AppliedIconScope = String.IsNullOrEmpty(applied) ? "" : pinned ? "CurrentUser" : scope, Scope = scope, IconPath = none ? link.Exe : info.IconPath, IconIndex = none ? 0 : info.IconIndex, OriginalIconPath = shown, OriginalIconIndex = index,
                        RestoreAvailable = original != null || pinned, UsingDefaultIcon = record == null && !pinned && (none || (first.Equals(link.Exe, StringComparison.OrdinalIgnoreCase) && info.IconIndex == 0)) });
                }
                catch (Exception error) { System.Diagnostics.Trace.WriteLine("BetterIcon apps: " + file.FullName + ": " + error.Message); }
            }
            StringComparer words = StringComparer.CurrentCultureIgnoreCase;
            return entries.OrderBy(entry => entry.Name, words).ThenBy(entry => entry.Scope, words).ThenBy(entry => entry.Shortcut, words).ToList();
        }
        // The icon a record names, when the shortcut shows it, or shows its own after an update (Updated), and its file still is what its
        // name says.
        static string Managed(ShortcutRecord record, LinkInfo info, string change, ShortcutPlaces places)
        {
            string icon = String.IsNullOrEmpty(record.IconFile) ? null : Path.Combine(places.State, "icons", record.IconFile);
            if (icon == null || (change != "Updated" && (info.IconIndex != 0 || !icon.Equals(info.IconPath, StringComparison.OrdinalIgnoreCase)))) return null;
            return IconFile.Verified(icon) ? icon : null;
        }
    }
}
