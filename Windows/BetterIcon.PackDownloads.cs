// The published packs and what of them is on this computer: which copies are here and whole, what a download brings and how it is
// checked, which copies go after it, and a pack as the lists show it. The window downloads by itself and the command line with the
// module, both by these rules: the program carries them, and in a source checkout the module compiles its own.
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
#if BETTERICON_WORKER
using BetterIcon.Worker;
#else
using BetterIcon.Tray;
#endif

namespace BetterIcon.Windows
{
    // The project on GitHub. Windows' own curl asks, since programs that guard the network know it, and .NET where Windows has none.
    public static class GitHub
    {
        const string Project = "BinziiBinzet/bettericon-craft-apps", TooLarge = "the file is larger than it should be";
        public const int Largest = 16 * 1024 * 1024;
        // Why nothing came: no connection, no answer in time, or a proxy or certificate in the way.
        public const string Unreachable = "BetterIcon couldn't reach GitHub";
        // Git's own listing of the branches, as "git ls-remote" asks for it, and the interface that knows single branches and all files.
        public const string Listing = "https://github.com/" + Project + ".git/info/refs?service=git-upload-pack", Api = "https://api.github.com/repos/" + Project + "/git";
        // The branch that the sample pictures of the packs are on.
        public const string Pictures = "artwork/pack-hover-previews-v1";
        // The checks put a program and an address of their own in the place of these.
        public static string Curl = Path.Combine(Environment.SystemDirectory, "curl.exe"), Raw = "https://raw.githubusercontent.com/" + Project + "/";

        // One run of curl: null, or the first error it told of. heard gets each line it says, on four threads. more: words that the curl
        // Windows 10 first came with doesn't know. It ends with 2 then, and is asked without them.
        static string Run(string words, string more, string folder, Action<string> heard, CancellationToken token, out string answer)
        {
            ProcessStartInfo start = new ProcessStartInfo(Curl, "--disable --fail --silent --show-error --proto =https " + more + words) {
                WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
            string trouble = null; int code; object gate = new object();
            using (Process curl = Process.Start(start))
            using (token.Register(() => { try { curl.Kill(); } catch (InvalidOperationException) { } catch (Win32Exception) { } })) {
                Task<string> output = curl.StandardOutput.ReadToEndAsync();
                Func<string> next = () => { lock (gate) { string line = curl.StandardError.ReadLine(); if (trouble == null && line != null && line.StartsWith("curl: (", StringComparison.Ordinal)) trouble = line; return line; } };
                Task.WaitAll(Enumerable.Range(0, 4).Select(one => Task.Factory.StartNew(() => { for (string line; (line = next()) != null; ) heard(line); }, TaskCreationOptions.LongRunning)).ToArray());
                answer = output.Result; curl.WaitForExit(); code = curl.ExitCode;
            }
            token.ThrowIfCancellationRequested();
            return code == 2 && more.Length > 0 ? Run(words, "", folder, heard, token, out answer) : code == 0 ? null : trouble ?? "curl: (" + code + ")";
        }
        static string Cause(string trouble)
        {
            Match status = Regex.Match(trouble, @"returned error: (\d{3})");
            return status.Success ? "GitHub answered with HTTP " + status.Groups[1].Value : trouble.StartsWith("curl: (23)", StringComparison.Ordinal) ? "the file couldn't be saved on this PC" : trouble.StartsWith("curl: (63)", StringComparison.Ordinal) ? TooLarge : Unreachable;
        }
        static byte[] Net(string address, int most)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(address); request.UserAgent = "BetterIcon"; request.Timeout = request.ReadWriteTimeout = 25000;
            MemoryStream bytes = new MemoryStream(); byte[] buffer = new byte[16384];
            try {
                using (WebResponse response = request.GetResponse()) using (Stream input = response.GetResponseStream())
                    for (int read; bytes.Length <= most && (read = input.Read(buffer, 0, buffer.Length)) > 0; ) bytes.Write(buffer, 0, read);
            }
            catch (WebException error) { HttpWebResponse said = error.Response as HttpWebResponse; throw new IOException(said == null ? Unreachable : "GitHub answered with HTTP " + (int)said.StatusCode); }
            catch (IOException) { throw new IOException(Unreachable); }
            if (bytes.Length > most) throw new IOException(TooLarge);
            return bytes.ToArray();
        }
        // The text at an address, compressed where this curl can: the list of every published file is 2.7 MB as it is and 0.3 MB so. Why
        // there is none is an IOException.
        public static string Text(string address)
        {
            if (!File.Exists(Curl)) return Encoding.UTF8.GetString(Net(address, Largest / 2));
            string answer, trouble = Run("--user-agent BetterIcon --connect-timeout 6 --max-time 25 --max-filesize " + Largest / 2 + " \"" + address + "\"", "--compressed ", "", line => { }, CancellationToken.None, out answer);
            if (trouble != null) throw new IOException(Cause(trouble));
            return answer;
        }
        // What GitHub's interface says in a text. A page in its place, as of a proxy that wants somebody to sign in, or nothing at all is no
        // answer of GitHub's.
        public static IDictionary Said(string text)
        {
            IDictionary said = null;
            try { said = JsonText.Parse(text) as IDictionary; } catch (XmlException) { } catch (InvalidOperationException) { }
            if (said == null) throw new IOException(Unreachable);
            return said;
        }
        // Brings files into a folder, by the names they get there, eight at once over connections that are kept. whole says of each as soon
        // as it has come whether it is as published, while the others are on their way. Answers why some are missing, with an empty text
        // where all came and some are not as published, or null. A file that breaks off ends a run of curl. The rest is asked for again
        // together, as long as that brings some, but never what GitHub refuses. curl is not told to ask again by itself (--retry): where
        // an answer says when to come back, as one that refuses for a while does, it then ends as if every file had come.
        public static string Files(string folder, Dictionary<string, string> addresses, Func<string, bool> whole, CancellationToken token)
        {
            ConcurrentDictionary<string, bool> here = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
            Action<string> look = name => { if (addresses.ContainsKey(name) && !here.ContainsKey(name) && whole(name)) here[name] = true; };
            if (!File.Exists(Curl)) {
                foreach (var file in addresses) {
                    token.ThrowIfCancellationRequested();
                    try { File.WriteAllBytes(Path.Combine(folder, file.Key), Net(file.Value, Largest)); } catch (IOException error) { return error.Message; }
                    look(file.Key);
                }
                return here.Count == addresses.Count ? null : "";
            }
            // Beside the folder, whose files are all a pack's.
            string list = folder + ".list", answer;
            for (bool again = false; ; again = true) {
                int before = here.Count;
                File.WriteAllLines(list, addresses.Where(file => !here.ContainsKey(file.Key)).SelectMany(file => new[] { "url = \"" + file.Value + "\"", "output = \"" + file.Key + "\"" }), Encoding.ASCII);
                // It names each file once that has come, among its errors: what it writes elsewhere stays back until it ends. A file that
                // can't be read yet, as while a virus scanner has it, is looked at again in the end, and so is every one where curl is of
                // the first ones and names none there.
                string trouble = Run("--fail-early --location --proto-redir =https --connect-timeout 10 --speed-limit 1 --speed-time 30 --max-filesize " + Largest + " --write-out %{stderr}%{filename_effective}\\n --config ../" + Path.GetFileName(list),
                    "--parallel --parallel-max 8 ", folder, name => { try { look(name); } catch (IOException) { } catch (UnauthorizedAccessException) { } }, token, out answer);
                foreach (string name in addresses.Keys) look(name);
                if (here.Count == addresses.Count) return null;
                bool refused = trouble != null && trouble.Contains("returned error: 4"), broke = trouble != null && Regex.IsMatch(trouble, @"\Acurl: \((?:16|18|52|55|56|92)\)|returned error: 5");
                if (refused || (here.Count == before && (again || !broke))) return trouble == null ? "" : Cause(trouble);
            }
        }
        // "Couldn't download Ink / Zach: BetterIcon couldn't reach GitHub. Check your internet connection, then choose the pack again.": what
        // failed, why in a few words and what to do about it, as the Mac and Linux apps say it.
        public static string Failure(string what, string cause, string again)
        {
            if (cause == Unreachable) return what + ": " + cause + ". Check your internet connection, then " + again + " again.";
            cause = cause.Trim().TrimEnd('.');
            // The sentence goes on after the colon: "The service" becomes "the service", "HTTP" stays.
            if (Regex.IsMatch(cause, "^[A-Z][a-z]") && !cause.StartsWith("GitHub", StringComparison.Ordinal)) cause = Char.ToLowerInvariant(cause[0]) + cause.Substring(1);
            return what + ": " + cause + ". " + Char.ToUpperInvariant(again[0]) + again.Substring(1) + " again to retry.";
        }
        public static string NotLooked(string cause) { return Failure("Couldn't look for icon packs", cause, "choose Look now"); }
    }
    // Where the project's branches are now. One listing names them all, and it takes none of the 60 questions that GitHub's interface
    // answers one address in an hour. That is asked where the listing can't be had or doesn't name the branch.
    public sealed class Branches
    {
        readonly Func<string, string> text; string listing;
        // ask: the text at an address (GitHub.Text).
        public Branches(Func<string, string> ask) { text = ask; }
        // The commit a branch is at. A line of the listing has four digits of its length, the commit, a space and the branch's full name. The
        // first one after its header starts with a flush, 0000.
        public string At(string branch)
        {
            if (listing == null) try { listing = text(GitHub.Listing); } catch (Exception error) { listing = ""; Trace.WriteLine("BetterIcon branches: " + error.Message); }
            Match line = Regex.Match(listing, "^(?:0000)?[0-9a-f]{4}([0-9a-f]{40}) refs/heads/" + Regex.Escape(branch) + "\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant);
            if (line.Success) return line.Groups[1].Value;
            IDictionary commit = GitHub.Said(text(GitHub.Api + "/ref/heads/" + branch))["object"] as IDictionary;
            if (commit == null || commit["type"] as string != "commit" || !Regex.IsMatch(commit["sha"] as string ?? "", @"\A[0-9a-f]{40}\z")) throw new InvalidDataException("Invalid published artwork revision.");
            return (string)commit["sha"];
        }
    }

    // A pack as the lists show it, by the names that ThemeEntry has for it.
    public sealed class ListedIcon { public string Application, Path, PreviewPath; }
    public sealed class ListedLoss { public string Item, Reason, Kind; }
    public sealed class ListedPack
    {
        public string Id, Folder, Name, Pack, Author;
        public int IconCount, FileIconCount, PublishedFileIconCount;
        public bool NeedsDownload, Downloaded, UpdateAvailable, Withdrawn, Expanded;
        public ListedIcon[] Icons = new ListedIcon[0];
        public Dictionary<string, string> FileIcons = new Dictionary<string, string>(), AppFileIcons = new Dictionary<string, string>(), BeyondIcons = new Dictionary<string, string>(), BeyondFileIcons = new Dictionary<string, string>();
        public string[] UnlistedFileIconApps;
        public ListedLoss[] LeftOut;
    }
    // What Setup's optional downloads page offers of one list: the packs by their IDs, their size, and how many have none that is known.
    public sealed class PackOffer { public string[] Packs; public long Bytes; public int Unknown; }

    // Each one reads what it is asked about once. Whoever has to know how things are now makes a new one.
    public sealed class PackStore
    {
        readonly string windows, state, downloads; readonly PackList list;
        readonly Lazy<string[]> seed; readonly Lazy<OrderedDictionary> offered, available;
        // Whether every part of BetterIcon on this PC reads WebP pack artwork. Shared shortcuts change in an elevated pass, which may read
        // WebP only through Windows' own decoder or a WebP support only administrators can change, so BetterIcon's per-user one doesn't count.
        readonly Lazy<bool> readable = new Lazy<bool>(() => WebpArtwork.SharedDecoder != null);
        // windowsFolder: where the installed list is. stateFolder: where the refreshed one, the downloads and their records are.
        public PackStore(string windowsFolder, string stateFolder, PackList packs)
        {
            windows = FileFacts.Full(windowsFolder); state = FileFacts.Full(stateFolder); downloads = Path.Combine(state, "downloads"); list = packs;
            seed = new Lazy<string[]>(() => File.ReadAllLines(InstalledList(windows))); offered = new Lazy<OrderedDictionary>(ReadOffered); available = new Lazy<OrderedDictionary>(ReadAvailable);
        }

        // ---- The lists -------------------------------------------------------------------------------------------------------------------
        // The list BetterIcon was installed with. Beside any other than OnDemand.tsv, as in a source checkout, is the artwork itself.
        public static string InstalledList(string windows)
        {
            string found = new[] { "OnDemand.tsv", "Included.tsv", "PackCatalog.tsv" }.Select(name => Path.Combine(windows, name)).FirstOrDefault(File.Exists);
            if (found == null) throw new FileNotFoundException("The installed pack list is missing.");
            return found;
        }
        // Packs that came together in another one, by their IDs.
        public static OrderedDictionary Aliases()
        {
            const string flat = "Craft-Icons-VimiummuimiV/Modern Flat"; OrderedDictionary aliases = new OrderedDictionary(StringComparer.OrdinalIgnoreCase);
            foreach (string effect in new[] { "Wand", "Bolt", "Spark", "Sliders" }) foreach (string sound in new[] { "Knob", "Sliders" }) aliases[flat + " - " + effect + " - " + sound] = flat;
            return aliases;
        }
        string Kept(string name) { return Path.Combine(state, "pack-catalog", name); }
        // The refreshed list, or null while there is none that was made for the installed one, or one that can't be read.
        OrderedDictionary Refreshed()
        {
            string[] lines = new string[0]; string file = Kept("latest.tsv");
            Patiently(() => lines = File.Exists(file) ? File.ReadAllLines(file) : lines);
            if (lines.Length == 0 || !lines[0].EndsWith("\t" + seed.Value[0], StringComparison.Ordinal)) return null;
            try { return list.Read(lines, state); } catch (InvalidDataException error) { Trace.WriteLine("BetterIcon pack list: " + error.Message); return null; }
        }
        // What can be downloaded: the packs of the refreshed list, or of the installed one.
        public OrderedDictionary Offered { get { return offered.Value; } }
        OrderedDictionary ReadOffered()
        {
            OrderedDictionary own = list.Read(seed.Value, state), packs = Refreshed() ?? own;
            if (packs != own) {
                // A refreshed list has Git's own checksums alone. What the installed list has as well is checked by its SHA-256.
                Dictionary<string, string> digests = new Dictionary<string, string>(StringComparer.Ordinal); string digest;
                foreach (PackAsset asset in own.Values.Cast<IconPack>().SelectMany(Assets)) digests[asset.Blob] = asset.Hash;
                foreach (PackAsset asset in packs.Values.Cast<IconPack>().SelectMany(Assets)) if (asset.Hash == "-" && digests.TryGetValue(asset.Blob, out digest)) asset.Hash = digest;
            }
            foreach (DictionaryEntry alias in Aliases()) {
                if (!packs.Contains(alias.Value) && own.Contains(alias.Value)) packs[alias.Value] = own[alias.Value];
                if (packs.Contains(alias.Value)) packs.Remove(alias.Key);
            }
            return packs;
        }
        // Every pack of the lists, by the copy that is in use: one on this computer, or the published one while there is none (Status).
        public OrderedDictionary Available { get { return available.Value; } }
        OrderedDictionary ReadAvailable()
        {
            OrderedDictionary here = new OrderedDictionary(StringComparer.OrdinalIgnoreCase), downloaded = new OrderedDictionary(StringComparer.OrdinalIgnoreCase);
            string beside = Path.GetFileName(InstalledList(windows)) == "OnDemand.tsv" ? null : Path.GetDirectoryName(windows);
            foreach (string record in Records()) Try(() => { foreach (IconPack pack in Recorded(record)) if (Complete(pack, false)) { pack.Downloaded = true; downloaded[pack.Id] = pack; } });
            foreach (IconPack pack in list.Read(seed.Value, state).Values) {
                string folder = beside == null ? Legacy(pack) : Path.Combine(beside, pack.Folder, pack.Name == "Root" ? "" : pack.Name);
                if (folder == null) continue;
                pack.Path = folder; pack.Downloaded = beside == null; list.SetFileIcons(pack); here[pack.Id] = pack;
            }
            foreach (IconPack pack in downloaded.Values) {
                IconPack current = (IconPack)here[pack.Id], target = (IconPack)Offered[pack.Id];
                if (current == null || target == null || current.Signature != target.Signature) here[pack.Id] = pack;
            }
            foreach (DictionaryEntry alias in Aliases()) {
                IconPack target = (IconPack)Offered[alias.Value], previous = (IconPack)here[alias.Key];
                if (target == null || previous == null) continue;
                here.Remove(alias.Key); IconPack current = (IconPack)here[target.Id];
                // An exact local copy can serve the merged pack offline. Older artwork stays usable under the same menu entry until the user
                // accepts the update.
                if (current == null || (current.Signature != target.Signature && previous.Signature == target.Signature)) { previous.Id = target.Id; previous.Name = target.Name; here[target.Id] = previous; }
            }
            // A pack downloaded here that the list no longer names stays listed, marked, until Remove pack clears its copy.
            foreach (IconPack pack in here.Values) { pack.Status = "Available"; pack.Withdrawn = pack.Downloaded && !Offered.Contains(pack.Id); }
            foreach (IconPack target in Offered.Values) {
                IconPack local = (IconPack)here[target.Id];
                if (local == null) { here[target.Id] = target; continue; }
                local.UpdateAvailable = local.Signature != target.Signature;
                // An update can bring file artwork that the copy on the computer lacks. The pack is then listed for files too.
                local.PublishedFileIconCount = local.UpdateAvailable ? target.FileIconCount : 0;
                // The opt-in for file types outside the index is a file's published name, which the signature leaves out. A copy that is up
                // to date answers as the list does, an older one as its own record.
                if (!local.UpdateAvailable) local.UnlistedFileIconApps = target.UnlistedFileIconApps;
            }
            return here;
        }
        // Whether the refreshed list is main's at this commit. It holds the artwork of the apps and file types that were known as it was made.
        public bool HasList(string main) { return First(Kept("latest-lists.txt")) == list.Known && First(Kept("latest.tsv")) == main + "\t" + seed.Value[0] && Refreshed() != null; }
        // The same of all lists, with those of apps and file types.
        public bool IsCurrent(string main) { return First(Kept(@"published\revision.txt")) == main && HasList(main); }
        // The same of the index of the sample pictures, which has a branch of its own.
        public bool HasPictures(string commit) { return First(Path.Combine(windows, "PreviewArtworkRevision.txt")) == commit || (First(Kept("previews.tsv")) == commit && First(Kept("large-app-previews.tsv")) == commit); }
        static string First(string file) { return File.Exists(file) ? File.ReadLines(file).FirstOrDefault() : null; }

        // ---- The copies on this computer ---------------------------------------------------------------------------------------------------
        static IEnumerable<PackAsset> Assets(IconPack pack) { return pack.Assets.Values.Cast<PackAsset>(); }
        static bool Webp(PackAsset asset) { return asset.File.EndsWith(".webp", StringComparison.OrdinalIgnoreCase); }
        // The icon a pack file draws: files whose names differ only in their extension are one icon in several formats.
        static string Item(PackAsset asset) { return asset.File.Substring(0, asset.File.Length - Path.GetExtension(asset.File).Length); }
        static string At(string folder, PackAsset asset) { return Path.Combine(folder, asset.File.Replace('/', '\\')); }
        // The icons of a pack that are published as WebP and in another format too.
        static HashSet<string> Twins(IconPack pack) { return new HashSet<string>(Assets(pack).GroupBy(Item, StringComparer.OrdinalIgnoreCase).Where(same => same.Any(Webp) && !same.All(Webp)).Select(same => same.Key), StringComparer.OrdinalIgnoreCase); }
        // The files a download fetches: one twin for each icon. Where this PC reads WebP, a PNG gives way to its WebP twin. Where it can't, a
        // WebP gives way to the other files of its icon. Every other file is fetched as it is.
        public static PackAsset[] Wanted(IconPack pack, bool webp)
        {
            HashSet<string> twins = Twins(pack);
            return Assets(pack).Where(asset => !twins.Contains(Item(asset)) || (webp ? !asset.File.EndsWith(".png", StringComparison.OrdinalIgnoreCase) : !Webp(asset))).ToArray();
        }
        // Whether a file is the published one: by its SHA-256, or where the list has none by Git's own checksum of its length and contents.
        public static bool Whole(string path, PackAsset asset)
        {
            if (!File.Exists(path)) return false;
            if (asset.Hash != "-") return FileFacts.Digest(path).Equals(asset.Hash, StringComparison.OrdinalIgnoreCase);
            using (FileStream stream = File.OpenRead(path)) using (SHA1 sha = SHA1.Create()) {
                byte[] head = Encoding.ASCII.GetBytes("blob " + stream.Length + "\0"), buffer = new byte[65536];
                sha.TransformBlock(head, 0, head.Length, head, 0);
                for (int read; (read = stream.Read(buffer, 0, buffer.Length)) > 0; ) sha.TransformBlock(buffer, 0, read, buffer, 0);
                sha.TransformFinalBlock(buffer, 0, 0);
                return BitConverter.ToString(sha.Hash).Replace("-", "").Equals(asset.Blob, StringComparison.OrdinalIgnoreCase);
            }
        }
        // Complete when the download wrote .complete and every icon has its files. Of twins a download fetches one, so such an icon needs one of
        // its other files, or its WebP where this PC reads WebP and the download recorded no problem with it. verify: every file that is
        // there must match its checksum too.
        public bool Complete(IconPack pack, bool verify)
        {
            if (!File.Exists(Path.Combine(pack.Path, ".complete"))) return false;
            string noted = Path.Combine(pack.Path, ".webp-problems");
            HashSet<string> problems = new HashSet<string>(File.Exists(noted) ? File.ReadAllLines(noted).Select(line => line.Split('\t')[0]) : new string[0], StringComparer.OrdinalIgnoreCase);
            foreach (var same in Assets(pack).GroupBy(Item, StringComparer.OrdinalIgnoreCase)) {
                PackAsset[] here = same.Where(asset => File.Exists(At(pack.Path, asset))).ToArray();
                if (verify && !here.All(asset => Whole(At(pack.Path, asset), asset))) return false;
                if (same.All(Webp) || !same.Any(Webp)) { if (here.Length < same.Count()) return false; }
                else if (here.All(asset => Webp(asset) && (problems.Contains(asset.File) || !readable.Value))) return false;
            }
            return true;
        }
        // 1.24 and 1.25 stored the original catalog under this commit, with spaced app filenames. They read no WebP. One published since is a
        // twin such a copy can do without, as long as it has a twin.
        string Legacy(IconPack pack)
        {
            string folder = Path.Combine(downloads, "4a2527ea0c2384904a1a3e878860f974c8f726c4", pack.Folder, pack.Name);
            if (!File.Exists(Path.Combine(folder, ".complete"))) return null;
            FileInfo[] files = FileFacts.Find(folder, new[] { ".png", ".ico", ".svg" }, false);
            HashSet<string> twins = Twins(pack); PackAsset[] webp = Assets(pack).Where(Webp).ToArray();
            return webp.All(asset => twins.Contains(Item(asset))) && files.Length == pack.Assets.Count - webp.Length && files.All(file => {
                PackAsset named = list.Asset(pack.Folder + "/" + pack.Name + "/" + file.FullName.Substring(folder.Length + 1).Replace('\\', '/')), asset = named == null ? null : (PackAsset)pack.Assets[named.File];
                return asset != null && Whole(file.FullName, asset);
            }) ? folder : null;
        }
        // The record of a download has every row of the list it was chosen from, so that the pack's folder and the look for updates stay those
        // of the whole entry.
        string Record(string id) { return Path.Combine(Kept("installed"), FileFacts.PathId(Path.Combine(state, id)) + ".tsv"); }
        string[] Records() { return Directory.Exists(Kept("installed")) ? Directory.GetFiles(Kept("installed"), "*.tsv") : new string[0]; }
        IconPack[] Recorded(string record) { return File.Exists(record) ? list.Read(File.ReadAllLines(record), state).Values.Cast<IconPack>().ToArray() : new IconPack[0]; }
        // The packs that a pack took the place of, by their IDs.
        static string[] Replaced(IconPack pack) { return Aliases().Cast<DictionaryEntry>().Where(alias => (string)alias.Value == pack.Id).Select(alias => (string)alias.Key).ToArray(); }
        static bool Same(string one, string other) { return FileFacts.Full(one).Equals(FileFacts.Full(other), StringComparison.OrdinalIgnoreCase); }
        string[] Signatures() { return Directory.Exists(downloads) ? Directory.GetDirectories(downloads).Where(folder => Regex.IsMatch(Path.GetFileName(folder), @"\A([a-f0-9]{64}|[a-f0-9]{40})\z")).ToArray() : new string[0]; }
        // The other downloads of a pack: every folder for it except its own. A download lives in downloads/<signature>/<artist folder>/<pack
        // name>, so an update, which changes the signature, makes a new folder. The pack's folder under another signature is an earlier copy
        // of it (also the 1.24 layout's, named by a revision). So is the folder of a pack this one took the place of, whose files have the
        // same names, and one that versions before this moved aside (.replaced-) or could not remove (.removing-).
        string[] Copies(IconPack pack)
        {
            string[] names = new[] { pack.Name }.Concat(Replaced(pack).Where(id => id.StartsWith(pack.Pack + "/", StringComparison.Ordinal)).Select(id => id.Substring(pack.Pack.Length + 1))).ToArray();
            return Signatures().Select(signature => Path.Combine(signature, pack.Folder)).Where(Directory.Exists).SelectMany(Directory.GetDirectories)
                .Where(copy => names.Contains(Regex.Replace(Path.GetFileName(copy), @"(\.(replaced|removing)-[a-f0-9]{32})+\z", ""), StringComparer.OrdinalIgnoreCase) && !Same(copy, pack.Path)).ToArray();
        }

        // ---- Folders that come and go --------------------------------------------------------------------------------------------------------
        // Another program, such as a virus scanner, can have a file open for a moment. What that prevents is tried again for half a second.
        static void Patiently(Action act)
        {
            for (Stopwatch waited = Stopwatch.StartNew(); ; Thread.Sleep(25))
                try { act(); return; }
                catch (Exception error) { if (waited.ElapsedMilliseconds >= 500 || !(error is IOException || error is UnauthorizedAccessException)) throw; }
        }
        // Does what files can prevent, which is then noted in the trace.
        static void Try(Action act)
        {
            try { act(); }
            catch (Exception error) {
                if (!(error is IOException || error is UnauthorizedAccessException || error is InvalidDataException)) throw;
                Trace.WriteLine("BetterIcon downloads: " + error.Message);
            }
        }
        // Whoever fills or removes a folder holds its lock meanwhile, a file beside it that goes with whoever holds it, also when that program
        // is ended. Null: somebody else holds it.
        static FileStream Hold(string folder)
        {
            try { return new FileStream(folder + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 8, FileOptions.DeleteOnClose); }
            catch (IOException error) { if (FileFacts.Held(error)) return null; throw; }
        }
        // Deletes a folder. Links are never followed: one inside is removed as a link.
        static void Erase(string folder)
        {
            foreach (FileSystemInfo item in new DirectoryInfo(folder).GetFileSystemInfos()) {
                if ((item.Attributes & FileAttributes.ReadOnly) != 0) item.Attributes &= ~FileAttributes.ReadOnly;
                if (item is DirectoryInfo && (item.Attributes & FileAttributes.ReparsePoint) == 0) Erase(item.FullName); else Patiently(item.Delete);
            }
            Patiently(() => Directory.Delete(folder));
        }
        // The artist folder and the signature folder go with their last pack. A folder that still holds something stays.
        static void Tidy(string copy) { string artist = Path.GetDirectoryName(copy); Try(() => { FileFacts.CheckRegular(artist); Directory.Delete(artist); Directory.Delete(Path.GetDirectoryName(artist)); }); }
        // Removes one copy of a pack, or leaves it whole: when a download or check of it holds its lock, and when another program has one of its
        // files open. Windows then refuses to move the folder, which is tried first. What can't be removed completely goes at the next start.
        // The copy that the pack's record (record, or null) names is the one in use and stays. That is read with the copy's own lock held: a
        // download writes its record while it holds the lock of the copy it made, so whoever gets that lock afterwards finds it named. Without
        // this, a removal that read the record before an update of the pack finished would take the new copy for an earlier one.
        bool Remove(string copy, string record)
        {
            string doomed = Path.Combine(downloads, ".removing-" + Guid.NewGuid().ToString("N"));
            Try(() => {
                FileFacts.CheckRegular(copy);
                using (FileStream held = Hold(copy)) {
                    if (held == null || (record != null && Recorded(record).Any(pack => Same(pack.Path, copy)))) return;
                    Patiently(() => Directory.Move(copy, doomed));
                }
                Tidy(copy); Erase(doomed);
            });
            return !Directory.Exists(copy);
        }
        // The records of packs whose downloads are gone name nothing any more.
        void Forget(IEnumerable<string> ids) { foreach (string record in ids.Select(Record)) Try(() => { if (!Recorded(record).Any(pack => Directory.Exists(pack.Path))) File.Delete(record); }); }
        // With the lock of the copy in use held, after a download and once per start: the pack's other copies go, and with them the records of
        // the packs it took the place of. Other packs that share a signature folder, personal packs and the pack list stay. A failed or
        // interrupted download never gets here, so the copy it would have replaced stays usable. Answers how many copies went.
        public int RemoveSuperseded(IconPack pack)
        {
            if (!Complete(pack, false)) return 0;
            int count = Copies(pack).Count(copy => Remove(copy, Record(pack.Id)));
            Forget(Replaced(pack));
            return count;
        }
        // Once per start, in the background and never in the elevated pass: what stopped halfway, and copies that an earlier version left. A pack
        // is passed over when the list uses another copy than the one its record names, such as the 1.24 layout's, and when its lock is held.
        public int Sweep()
        {
            foreach (string left in Directory.Exists(downloads) ? Directory.GetDirectories(downloads).Where(folder => Path.GetFileName(folder)[0] == '.') : new string[0]) Remove(left, null);
            string[] artists = Signatures().SelectMany(Directory.GetDirectories).ToArray();
            // Versions before this one downloaded beside the pack, whose lock they held.
            foreach (string artist in artists) foreach (string left in Directory.GetDirectories(artist, ".loading-*"))
                Try(() => { if (Directory.GetFiles(artist, "*.lock").All(file => { using (FileStream held = Hold(file.Substring(0, file.Length - 5))) return held != null; })) Remove(left, null); });
            List<IconPack> packs = new List<IconPack>(); int count = 0;
            foreach (string record in Records()) Try(() => packs.AddRange(Recorded(record).Where(pack => Record(pack.Id).Equals(record, StringComparison.OrdinalIgnoreCase))));
            // Mostly every folder is the copy that a record names.
            if (artists.Where(Directory.Exists).SelectMany(Directory.GetDirectories).All(copy => packs.Any(pack => Same(pack.Path, copy)))) return 0;
            foreach (IconPack pack in packs) {
                IconPack used = (IconPack)Available[pack.Id];
                if (used == null || !Same(used.Path, pack.Path)) continue;
                Try(() => { using (FileStream held = Hold(pack.Path)) if (held != null && Recorded(Record(pack.Id)).Any(named => Same(named.Path, pack.Path))) count += RemoveSuperseded(pack); });
            }
            return count;
        }
        // Remove pack's "Clear local copy": every download of the pack goes, and then the records that name nothing any more. Answers how many
        // copies stayed because one of their files is open. The window never asks for the pack in use.
        public int Clear(string id)
        {
            IconPack pack = Find(id), local = (IconPack)Available[id];
            // A pack downloaded here that the list no longer names (Withdrawn) is cleared like any other. Artwork beside the app is no download.
            if (pack == null && local != null && local.Downloaded && FileFacts.Under(local.Path, new[] { downloads })) pack = local;
            if (pack == null) throw new InvalidOperationException(NotOffered);
            int left = new[] { pack.Path }.Where(Directory.Exists).Concat(Copies(pack)).ToArray().Count(copy => !Remove(copy, null));
            Forget(new[] { pack.Id }.Concat(Replaced(pack)));
            return left;
        }

        // ---- A download ------------------------------------------------------------------------------------------------------------------------
        const string NotOffered = "This pack is not in the installed catalog.";
        IconPack Find(string id) { return (IconPack)(Offered[id] ?? Offered[Aliases()[id] ?? ""]); }
        // Brings a published pack here, or what an update or a repair of it needs, and answers with it. The pack is there whole or not at all:
        // everything comes into a folder of its own, which becomes the pack's in one step once every file has passed its checks. Of a pack that
        // is here the files that are not whole are replaced (Mend). That folder is the shortest there is, so a file on its way never has a
        // longer path than it gets. seen: told of each picture that the checks have decoded, with the path its file has now and the one it
        // gets, on the thread of the check.
        public IconPack Download(string id, Action<string, string, Bitmap> seen, CancellationToken token)
        {
            IconPack pack = Find(id);
            if (pack == null) throw new InvalidOperationException(NotOffered);
            string work = Path.Combine(downloads, ".loading-" + Guid.NewGuid().ToString("N"));
            try { using (Claim(pack.Path, token)) using (Hold(work)) try { Fill(pack, work, seen, token); } finally { if (Directory.Exists(work)) Try(() => Erase(work)); } }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) {
                // A pack's name and author, as lists show them (ThemeEntry.FullTitle).
                string title = IconPack.Title(pack.Name, pack.Author) + (pack.Name == "Root" ? "" : " / " + pack.Author);
                throw new IOException(GitHub.Failure("Couldn't download " + title, Cause(error), "choose the pack"), error);
            }
            finally { Tidy(pack.Path); }
            pack = (IconPack)pack.Clone(); pack.Status = "Available"; pack.Downloaded = true;
            return pack;
        }
        // The lock of a pack's folder, for the download that fills it: this waits while somebody else has it.
        FileStream Claim(string folder, CancellationToken token)
        {
            FileStream held = null;
            for (Stopwatch waited = Stopwatch.StartNew(); ; token.WaitHandle.WaitOne(100)) {
                token.ThrowIfCancellationRequested();
                // The folder it lies in can go while this waits: with the last other pack in it.
                try { Patiently(() => { FileFacts.CheckRegular(folder); Directory.CreateDirectory(Path.GetDirectoryName(folder)); held = Hold(folder); }); }
                catch (UnauthorizedAccessException) { throw new IOException("nothing can be saved in " + downloads); }
                if (held != null) return held;
                if (waited.Elapsed.TotalMinutes >= 3) throw new IOException("it is being downloaded already");
            }
        }
        // Why files on this PC could not be changed. Windows' own words name a path and no cause a person could use.
        public static string Cause(Exception error)
        {
            while (error.InnerException != null) error = error.InnerException;
            uint code = (uint)error.HResult;
            // Nothing takes the place of a file that is open, and a folder with one can't be renamed. Windows calls that access denied.
            return code == 0x80070027 || code == 0x80070070 ? "the disk is full" : code == 0x80070005 || code == 0x80070020 || code == 0x80070021 ? "another program may have one of its files open" : error.Message;
        }
        void Fill(IconPack pack, string work, Action<string, string, Bitmap> seen, CancellationToken token)
        {
            // Of a pack that is here and whole, pictures that were taken for damaged once get another look: something may have been in the way.
            if (!Complete(pack, true) || File.Exists(Path.Combine(pack.Path, ".webp-problems"))) {
                string stage = Path.Combine(work, "new");
                foreach (string folder in Assets(pack).Select(asset => Path.GetDirectoryName(At(stage, asset))).Distinct()) Directory.CreateDirectory(folder);
                // The files that have come and are as published, each with why it can't be used, or an empty text.
                ConcurrentDictionary<string, string> here = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                Bring(pack, stage, Wanted(pack, Twins(pack).Count > 0 && readable.Value), here, seen, token);
                // Each WebP has had one full decode. One that failed is recorded with its cause, and the other files of its icon, left out for it,
                // come now, so that they are used and the reason can be shown. Without a decoder a WebP can't be checked yet: it is named in
                // .webp-unchecked and gets its full decode once there is one, before anything chooses it (ShortcutReader.WebpProblems).
                PackAsset[] unusable = Assets(pack).Where(asset => here.ContainsKey(asset.File) && here[asset.File].Length > 0).ToArray(), damaged = unusable.Where(asset => WebpArtwork.FileCause(here[asset.File])).ToArray(), unread = unusable.Except(damaged).ToArray();
                HashSet<string> lost = new HashSet<string>(damaged.Select(Item), StringComparer.OrdinalIgnoreCase);
                Bring(pack, stage, Assets(pack).Where(asset => lost.Contains(Item(asset)) && !here.ContainsKey(asset.File)).ToArray(), here, seen, token);
                if (damaged.Length > 0) File.WriteAllLines(Path.Combine(stage, ".webp-problems"), damaged.Select(asset => asset.File + "\t" + here[asset.File]));
                if (unread.Length > 0) File.WriteAllLines(Path.Combine(stage, ".webp-unchecked"), unread.Select(asset => asset.File));
                File.WriteAllText(Path.Combine(stage, ".complete"), pack.Revision);
                token.ThrowIfCancellationRequested();
                if (Directory.Exists(pack.Path)) Mend(pack, stage, here); else Patiently(() => Directory.Move(stage, pack.Path));
            }
            Write(Record(pack.Id), new[] { pack.Revision }.Concat(pack.Rows).ToArray());
            // Only now, with the new copy in place and on record, do the copies it supersedes go.
            RemoveSuperseded(pack);
        }
        // Repairs the copy that is here. Each file takes its place in one step and what is whole stays, so there is no moment without the pack,
        // however BetterIcon ends, and the next repair goes on from there. The notes about the files follow them, then .complete, and in the end
        // goes what the pack has no use for any more.
        static void Mend(IconPack pack, string stage, IDictionary<string, string> here)
        {
            string[] all = Assets(pack).Select(asset => asset.File).ToArray();
            foreach (string name in all.Where(here.ContainsKey).Concat(new[] { ".webp-problems", ".webp-unchecked", ".complete" }).Concat(all.Where(file => !here.ContainsKey(file)))) {
                string file = Path.Combine(stage, name.Replace('/', '\\')), place = Path.Combine(pack.Path, name.Replace('/', '\\')); bool comes = File.Exists(file);
                if (!comes && (here.ContainsKey(name) || !File.Exists(place))) continue;
                FileFacts.CheckRegular(place); Directory.CreateDirectory(Path.GetDirectoryName(place));
                Patiently(() => { if (File.Exists(place)) File.SetAttributes(place, FileAttributes.Normal); if (comes) FileFacts.Put(file, place); else File.Delete(place); });
            }
        }
        // What is whole in the pack's own folder stays there. The rest comes from its other copies on this computer, and then from GitHub. A
        // file from here passes the check of one that was fetched, so an update fetches only what has changed. At most four are checked at a time.
        void Bring(IconPack pack, string stage, PackAsset[] wanted, ConcurrentDictionary<string, string> here, Action<string, string, Bitmap> seen, CancellationToken token)
        {
            Func<string, PackAsset, bool> came = (folder, asset) => {
                string path = At(folder, asset), cause = null; bool whole = false;
                Patiently(() => { whole = Whole(path, asset); if (whole && Webp(asset)) cause = WebpArtwork.Problem(path, true, false, picture => { if (seen != null) seen(path, At(pack.Path, asset), picture); }); });
                if (whole) here[asset.File] = cause ?? "";
                return whole;
            };
            // Tests use a local folder laid out like the published artwork, never GitHub. Elevated passes download nothing.
            string local = Environment.GetEnvironmentVariable("BETTERICON_PACK_SOURCE"); string[] copies = Copies(pack);
            Func<PackAsset, string> published = asset => Path.Combine(local, asset.Source.Replace('/', '\\'));
            Parallel.ForEach(wanted, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = token }, asset => {
                bool done = false; Try(() => done = came(pack.Path, asset));
                foreach (string held in copies.Select(copy => At(copy, asset)).Concat(String.IsNullOrEmpty(local) ? new string[0] : new[] { published(asset) }).Where(File.Exists))
                    // A copy keeps the attributes of its source. A read-only file could not be replaced or removed here.
                    if (!done) Try(() => { if (new FileInfo(held).Length <= GitHub.Largest) { File.Copy(held, At(stage, asset), true); File.SetAttributes(At(stage, asset), FileAttributes.Normal); done = came(stage, asset); } });
            });
            PackAsset[] left = wanted.Where(asset => !here.ContainsKey(asset.File)).ToArray();
            if (left.Length == 0) return;
            string trouble = !String.IsNullOrEmpty(local) ? left.All(asset => File.Exists(published(asset))) ? "" : GitHub.Unreachable :
                GitHub.Files(stage, left.ToDictionary(asset => asset.File, asset => GitHub.Raw + pack.Revision + "/" + String.Join("/", asset.Source.Split('/').Select(Uri.EscapeDataString))), name => came(stage, (PackAsset)pack.Assets[name]), token);
            if (trouble != null) throw new IOException(trouble.Length > 0 ? trouble : "its artwork didn't match the published checksum");
        }
        // Writes a list or a record. The new one is on the disk before it takes the old one's place in one step, so that one of the two is there
        // whole at any moment, also after a power cut.
        public static void Write(string path, string[] lines)
        {
            FileFacts.CheckRegular(path); Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + ".tmp"); byte[] bytes = new UTF8Encoding(false).GetBytes(String.Join("\r\n", lines) + "\r\n");
            try {
                using (FileStream file = new FileStream(temporary, FileMode.CreateNew)) { file.Write(bytes, 0, bytes.Length); file.Flush(true); }
                Patiently(() => FileFacts.Put(temporary, path));
            }
            finally { File.Delete(temporary); }
        }

        // ---- What the lists and Setup show ---------------------------------------------------------------------------------------------------------
        // The first file that can be used, in the order given: SVG, ICO and PNG as they are, a WebP when the download recorded no problem for it
        // and the byte rule and a decoder allow it. A file that isn't on this computer is passed over, as the twin a download left out. Null
        // when none can be: cause is then that of the first WebP that can't.
        public static string Pick(string[] files, IDictionary<string, string> unusable, out string cause)
        {
            cause = null; string problem;
            foreach (string file in files.Where(File.Exists)) {
                if (!file.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)) return file;
                if (!unusable.TryGetValue(Path.GetFullPath(file), out problem)) problem = WebpArtwork.Problem(file, false);
                if (problem == null) return file;
                cause = cause ?? problem;
            }
            return null;
        }
        // The icon of each app that a folder has one for, and in lost the apps whose only artwork is WebP that can't be used, with the cause.
        // shared: as an elevated pass reads WebP. An SVG or a WebP is its own preview. The others get the app's PNG when there is one.
        public static ListedIcon[] Icons(string folder, KnownApps apps, bool shared, IDictionary<string, string> lost)
        {
            Lazy<ILookup<string, string>> pngs = new Lazy<ILookup<string, string>>(() => FileFacts.Find(folder, new[] { ".png" }, true).ToLookup(file => apps.Named(Path.GetFileNameWithoutExtension(file.Name), false) ?? "", file => file.FullName, StringComparer.OrdinalIgnoreCase));
            return new ShortcutReader(apps, null).Icons(folder, shared, lost).Where(icon => icon.Value.Length == 1).OrderBy(icon => icon.Key, StringComparer.CurrentCultureIgnoreCase).Select(icon => {
                string path = icon.Value[0], type = Path.GetExtension(path).ToLowerInvariant();
                return new ListedIcon { Application = icon.Key, Path = path, PreviewPath = type != ".svg" && type != ".webp" && pngs.Value[icon.Key].Count() == 1 ? pngs.Value[icon.Key].Single() : path };
            }).ToArray();
        }
        // Items whose only artwork is WebP that can't be used are left out, each with its cause.
        public ListedPack Listed(IconPack pack)
        {
            bool here = pack.Status != "Download"; StringComparer words = StringComparer.CurrentCultureIgnoreCase; KnownApps apps = list.Apps;
            Dictionary<string, string> lost = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), lostFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            ListedPack listed = new ListedPack { Id = pack.Id, Folder = here ? pack.Path : "", Name = pack.Name, Pack = pack.Pack, Author = pack.Author, NeedsDownload = !here, Downloaded = pack.Downloaded, UpdateAvailable = pack.UpdateAvailable,
                Withdrawn = pack.Withdrawn, Expanded = pack.Expanded, PublishedFileIconCount = pack.PublishedFileIconCount, UnlistedFileIconApps = pack.UnlistedFileIconApps };
            if (here) listed.Icons = Icons(pack.Path, apps, false, lost);
            // Of a pack that was found in a folder of artwork, the files are chosen already.
            Dictionary<string, string> unusable = here && pack.FileProblems == null ? ShortcutReader.WebpProblems(pack.Path) : null;
            foreach (var kind in new[] { new { Files = pack.FileIcons, Choices = pack.FileIconChoices, To = listed.FileIcons, Of = "" }, new { Files = pack.AppFileIcons, Choices = pack.AppFileIconChoices, To = listed.AppFileIcons, Of = " files" } })
                foreach (string key in kind.Files.Keys.Cast<string>().OrderBy(one => one, words)) {
                    string cause = null, file = unusable == null ? (string)kind.Files[key] : Pick((string[])kind.Choices[key], unusable, out cause);
                    if (file != null) kind.To[key] = file; else if (cause != null) lostFiles[kind.Of.Length == 0 ? key : apps.Title(key) + kind.Of] = cause;
                }
            if (pack.FileProblems != null) foreach (DictionaryEntry problem in pack.FileProblems) lostFiles[(string)problem.Key] = (string)problem.Value;
            listed.IconCount = pack.IconCount - lost.Count;
            listed.FileIconCount = pack.FileProblems == null ? pack.FileIconCount - lostFiles.Count : listed.FileIcons.Count + listed.AppFileIcons.Count;
            // Komplett draws each app as a document: its packs theme the files those apps open, with the full-size artwork.
            if (pack.Pack == "Craft-Icons-Komplett") {
                listed.AppFileIcons = listed.Icons.ToDictionary(icon => icon.Application, icon => icon.PreviewPath); listed.Icons = new ListedIcon[0];
                foreach (var app in lost) lostFiles[apps.Title(app.Key) + " files"] = app.Value;
                listed.FileIconCount += listed.IconCount; listed.IconCount = 0; lost.Clear();
            }
            // ArtCraft Launcher first, then the other apps by name.
            listed.LeftOut = lost.OrderBy(app => app.Key != "ArtCraftLauncher").ThenBy(app => apps.Title(app.Key), words).Select(app => new ListedLoss { Item = apps.Title(app.Key), Reason = app.Value, Kind = "App" })
                .Concat(lostFiles.OrderBy(file => file.Key, words).Select(file => new ListedLoss { Item = file.Key, Reason = file.Value, Kind = "File" })).ToArray();
            // Art for apps beyond ArtCraft's that are not added on this PC, by each app's key: its file once the pack is here. The first of an
            // app's files that is here stands for it, in the usual order of their formats.
            foreach (var app in Assets(pack).Where(asset => asset.Beyond && pack.BeyondApps.Contains(asset.App)).GroupBy(asset => new { asset.App, asset.Document })) {
                string[] files = app.OrderBy(asset => Array.IndexOf(PackList.Types, Path.GetExtension(asset.File).ToLowerInvariant())).ThenBy(asset => asset.File, words).Select(asset => At(pack.Path, asset)).ToArray();
                (app.Key.Document ? listed.BeyondFileIcons : listed.BeyondIcons)[app.Key.App] = here ? files.FirstOrDefault(File.Exists) ?? files[0] : "";
            }
            return listed;
        }
        // The packs of the app list, or of the file type list, that are not on this computer yet. A pack with both kinds of artwork is in both lists
        // and downloads once. An expanded pack is in none: it repeats its style's own pack, at several times the size, and comes when it is
        // chosen. Build-WindowsPackage.ps1 writes the packs' sizes beside the list it packages: in the second column where the PC reads WebP,
        // and in the fourth where it can't. A table for another list is ignored.
        public PackOffer Offer(bool files)
        {
            Dictionary<string, long> sizes = new Dictionary<string, long>(StringComparer.Ordinal); long size;
            string table = Path.Combine(windows, "PackSizes.tsv"); string[] rows = File.Exists(table) ? File.ReadAllLines(table) : new string[0];
            if (rows.Contains("#catalog\t" + FileFacts.Digest(InstalledList(windows))))
                foreach (string[] row in rows.Select(line => line.Split('\t')).Where(row => row.Length == 3 || row.Length == 4))
                    if (Int64.TryParse(row[row.Length == 4 && row[3] != row[1] && !readable.Value ? 3 : 1], NumberStyles.None, CultureInfo.InvariantCulture, out size)) sizes[row[0]] = size;
            string[] packs = Available.Values.Cast<IconPack>().Where(pack => pack.Status == "Download" && !pack.Expanded).Select(Listed).Where(pack => (files ? pack.FileIconCount : pack.IconCount) > 0).Select(pack => pack.Id).ToArray();
            return new PackOffer { Packs = packs, Bytes = packs.Where(sizes.ContainsKey).Sum(id => sizes[id]), Unknown = packs.Count(id => !sizes.ContainsKey(id)) };
        }
    }
}
