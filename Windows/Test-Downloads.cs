// The downloads of packs (BetterIcon.PackDownloads.cs), with a program of the checks in the place of curl: none of them asks GitHub.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BetterIcon.Tray;
using BetterIcon.Windows;

// This test program again, started as BetterIcon starts curl. It does what a folder says, which a check names (Use), and notes there what
// it was asked. Without one there is no GitHub.
static class CurlStandIn
{
    const string Variable = "BETTERICON_TEST_CURL";
    public static string Program { get { return typeof(CurlStandIn).Assembly.Location; } }
    public static void Use(string folder) { Environment.SetEnvironmentVariable(Variable, folder); }
    // The runs since the last look, each as it was asked.
    public static string[] Runs(string folder)
    {
        string notes = Path.Combine(folder, "runs.txt"); string[] runs = File.Exists(notes) ? File.ReadAllLines(notes) : new string[0];
        File.Delete(notes); return runs;
    }
    // Git's listing of the branches, which the checks publish: main and the sample pictures.
    public static void Branches(string folder, string main, string pictures)
    {
        File.WriteAllText(Path.Combine(folder, "branches.txt"), "001e# service=git-upload-pack\n00000159" + main + " HEAD\0multi_ack symref=HEAD:refs/heads/main\n0052" + pictures + " refs/heads/" + GitHub.Pictures + "\n003f" + main + " refs/heads/main\n0000");
    }
    static int Fail(int code, string words) { Console.Error.WriteLine("curl: (" + code + ") " + words); return code; }
    // files: what is published, by its path in the project. branches.txt: the listing. The orders are files as well. old: as the curl that
    // Windows 10 first came with. status: every answer is this HTTP status, and 429 also says to come back in an hour. broken: names of
    // files that break off, each once for every time it is there. hold: after a file has come, the next one waits until this is gone. next:
    // a line for each of the coming runs that fetch files, with "away" for no connection, a status, or nothing.
    public static int Answer(string[] args)
    {
        string folder = Environment.GetEnvironmentVariable(Variable);
        if (String.IsNullOrEmpty(folder)) return Fail(6, "Could not resolve host: github.com");
        Func<string, string> at = name => Path.Combine(folder, name); bool old = File.Exists(at("old"));
        File.AppendAllText(at("runs.txt"), Process.GetCurrentProcess().Id + " " + String.Join(" ", args) + "\n");
        if (old && (args.Contains("--parallel") || args.Contains("--compressed"))) { Console.Error.WriteLine("curl: option --parallel: is unknown"); return 2; }
        string status = File.Exists(at("status")) ? File.ReadAllText(at("status")) : null; int config = Array.IndexOf(args, "--config");
        if (config < 0) {
            if (status != null || !File.Exists(at("branches.txt")) || args.Last() != GitHub.Listing) return Fail(22, "The requested URL returned error: " + (status ?? "404"));
            Console.Out.Write(File.ReadAllText(at("branches.txt"))); return 0;
        }
        string[] list = File.ReadAllLines(args[config + 1]), next = File.Exists(at("next")) ? File.ReadAllLines(at("next")) : new string[0]; File.WriteAllLines(at("asked.txt"), list);
        if (next.Length > 0) { File.WriteAllLines(at("next"), next.Skip(1)); if (next[0] == "away") return Fail(6, "Could not resolve host: raw.githubusercontent.com"); if (next[0].Length > 0) status = next[0]; }
        // As the curl of 2026 does (8.23): no error, and an end as if all had come.
        if (status == "429" && args.Contains("--retry")) { Console.Error.WriteLine("curl: The Retry-After: time would make this command line exceed the maximum allowed time for retries."); return 0; }
        for (int i = 0; i + 1 < list.Length; i += 2) {
            string name = list[i + 1].Split('"')[1], file = at("files/" + Uri.UnescapeDataString(list[i].Split('"')[1].Substring(GitHub.Raw.Length + 41)));
            bool here = status == null && File.Exists(file); List<string> broken = File.Exists(at("broken")) ? File.ReadAllLines(at("broken")).ToList() : new List<string>(); bool breaks = here && broken.Remove(name);
            if (breaks) File.WriteAllLines(at("broken"), broken);
            byte[] bytes = here ? File.ReadAllBytes(file) : null; if (here) File.WriteAllBytes(name, breaks ? bytes.Take(bytes.Length / 2).ToArray() : bytes);
            int code = breaks ? Fail(18, "end of response with 1 bytes missing") : here ? 0 : Fail(22, "The requested URL returned error: " + (status ?? "404"));
            (old ? Console.Out : Console.Error).WriteLine(name);
            if (code != 0) return code;
            for (int waited = 0; File.Exists(at("hold")); waited += 10) { if (waited > 20000) return Fail(28, "Operation too slow"); Thread.Sleep(10); }
        }
        return 0;
    }
}

static class DownloadTests
{
    static readonly string Installed = new string('1', 40), Moved = new string('2', 40);
    static string Hex(byte[] hash) { return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant(); }
    static PackList List() { return new PackList(ArtCraftApps.Known, ProjectFormat.All.Select(format => format.Key).ToArray()); }

    // An installed copy of its own with its state, and a GitHub of its own.
    sealed class Place
    {
        public readonly string Windows, State, Downloads, Curl;
        public Place(string root, string name, string state = null)
        {
            string folder = Path.Combine(root, "downloads", name); Windows = Path.Combine(folder, "Windows"); State = state ?? Path.Combine(folder, "state"); Downloads = Path.Combine(State, "downloads"); Curl = Path.Combine(folder, "curl");
            foreach (string one in new[] { Windows, State, Curl }) Directory.CreateDirectory(one);
            CurlStandIn.Use(Curl);
        }
        public string Order(string name, string text = "") { string file = Path.Combine(Curl, name); if (text == null) File.Delete(file); else File.WriteAllText(file, text); return file; }
        string At(string path) { return Path.Combine(Curl, "files", path.Replace('/', '\\')); }
        public void Publish(string path, string text) { Directory.CreateDirectory(Path.GetDirectoryName(At(path))); if (text == null) File.Delete(At(path)); else File.WriteAllText(At(path), text); }
        // The rows of a list for what is published now. The installed list has the SHA-256 of each file, a refreshed one hasn't.
        string[] Rows(string[] paths, bool digests)
        {
            PackList list = List();
            return paths.OrderBy(path => list.Asset(path).Canonical, StringComparer.OrdinalIgnoreCase).Select(path => {
                byte[] bytes = File.ReadAllBytes(At(path));
                using (SHA1 sha = SHA1.Create()) return Hex(sha.ComputeHash(Encoding.ASCII.GetBytes("blob " + bytes.Length + "\0").Concat(bytes).ToArray())) + "\t" + list.Asset(path).Canonical + "\t" + path + "\t" + (digests ? FileFacts.Digest(bytes) : "-");
            }).ToArray();
        }
        public void Install(params string[] paths) { File.WriteAllLines(Path.Combine(Windows, "OnDemand.tsv"), new[] { Installed }.Concat(Rows(paths, true))); }
        public void Refresh(params string[] paths) { PackStore.Write(Path.Combine(State, "pack-catalog", "latest.tsv"), new[] { Moved + "\t" + Installed }.Concat(Rows(paths, false)).ToArray()); }
        public PackStore Packs() { return new PackStore(Windows, State, List()); }
        // The sentence of a download that failed, or "here".
        public string Get(string id) { try { Packs().Download(id, null, CancellationToken.None); return "here"; } catch (IOException error) { return error.Message; } }
        // The pack's files as they are here, by name and text.
        public string Here(string id)
        {
            IconPack pack = (IconPack)Packs().Available[id];
            return pack.Status == "Download" ? "not here" : String.Join(" ", Directory.GetFiles(pack.Path, "*", SearchOption.AllDirectories).Select(file => file.Substring(pack.Path.Length + 1).Replace('\\', '/') + (file.EndsWith(".complete", StringComparison.Ordinal) ? "" : "=" + File.ReadAllText(file))).OrderBy(file => file, StringComparer.Ordinal));
        }
        // Whatever lies in the downloads besides the packs' own folders.
        public string Left() { return !Directory.Exists(Downloads) ? "" : String.Join(" ", Directory.GetFileSystemEntries(Downloads, "*", SearchOption.AllDirectories).Where(path => Path.GetFileName(path)[0] == '.' && !path.EndsWith("\\.complete", StringComparison.Ordinal) || path.EndsWith(".lock", StringComparison.Ordinal)).Select(Path.GetFileName)); }
    }

    public static void Run(string root, string source, Action<bool, string> check)
    {
        string curl = GitHub.Curl, raw = GitHub.Raw, prior = Environment.GetEnvironmentVariable("BETTERICON_PACK_SOURCE");
        try { Environment.SetEnvironmentVariable("BETTERICON_PACK_SOURCE", null); Curl(root, check); WithoutCurl(root, check); States(root, check); Ended(root, check); Repairs(root, check); Scanned(root, check); Offered(root, source, check); }
        finally { GitHub.Curl = curl; GitHub.Raw = raw; CurlStandIn.Use(null); Environment.SetEnvironmentVariable("BETTERICON_PACK_SOURCE", prior); }
    }
    const string Ink = "Craft-Icons-Test/Ink", Photo = Ink + "/PhotoCraft.png", Film = Ink + "/FilmCraft.png", Word = Ink + "/WordCraft.png", Document = Ink + "/FileTypes/pcraft.png";
    const string Whole = ".complete FileTypes/pcraft.png=document FilmCraft.png=film PhotoCraft.png=photo WordCraft.png=word", Failed = "Couldn't download Ink / Test: ";
    static Place WithInk(string root, string name, string state = null)
    {
        Place place = new Place(root, name, state); place.Publish(Photo, "photo"); place.Publish(Film, "film"); place.Publish(Word, "word"); place.Publish(Document, "document"); place.Install(Photo, Film, Word, Document);
        return place;
    }

    static void Curl(string root, Action<bool, string> check)
    {
        // The files' own check ends the wait that keeps all but the first of them back.
        Place place = WithInk(root, "runs"); string hold = place.Order("hold"), folder = Path.Combine(place.State, "work", "new"); Directory.CreateDirectory(folder);
        string[] many = Enumerable.Range(0, 24).Select(number => "file" + number + ".png").ToArray(); foreach (string name in many) place.Publish("Many/" + name, name);
        int now = 0, most = 0; bool first = false; object gate = new object();
        string said = GitHub.Files(folder, many.ToDictionary(name => name, name => GitHub.Raw + Installed + "/Many/" + name), name => {
            lock (gate) { most = Math.Max(most, ++now); if (File.Exists(hold)) { first = name == many[0]; File.Delete(hold); } }
            Thread.Sleep(30); lock (gate) now--; return File.ReadAllText(Path.Combine(folder, name)) == name;
        }, CancellationToken.None);
        int runs = CurlStandIn.Runs(place.Curl).Length;
        check(said == null && first && runs == 1 && most > 1 && most <= 4, "One run of curl brings all files of a pack. Each is checked as soon as it has come, while others are on their way, and at most four at a time (" + said + ", " + first + ", " + runs + " runs, " + most + " at a time)");

        // The names and addresses that curl reads from its list.
        const string odd = "Craft-Icons-Test/Pack #1 [50%] {a}, b & c's caf\u00e9"; place.Publish(odd + "/PhotoCraft.png", "odd"); place.Publish(odd + "/FileTypes/PhotoCraft files.png", "files"); place.Install(odd + "/PhotoCraft.png", odd + "/FileTypes/PhotoCraft files.png");
        string got = place.Get(odd), here = place.Here(odd); string[] asked = File.ReadAllLines(Path.Combine(place.Curl, "asked.txt")); CurlStandIn.Runs(place.Curl);
        check(got == "here" && here == ".complete FileTypes/PhotoCraft-files.png=files PhotoCraft.png=odd" && asked.Length == 4 && asked.All(line => line.All(c => c > ' ' - 1 && c < '\u007f') && line.Count(c => c == '"') == 2 && line.IndexOfAny(new[] { '\\', '[', ']', '{', '}' }) < 0) && asked[0].StartsWith("url = \"" + GitHub.Raw + Installed + "/Craft-Icons-Test/", StringComparison.Ordinal),
            "A pack whose name has characters that mean something to curl comes as any other, and curl's list has none of them (" + got + ", " + here + "; " + String.Join(" ", asked) + ")");

        // Files that break off, one of them and all, what GitHub refuses, and a file that is another one than the list says.
        place = WithInk(root, "broken"); place.Order("broken", "FilmCraft.png\r\n"); got = place.Get(Ink); runs = CurlStandIn.Runs(place.Curl).Length; string second = File.ReadAllText(Path.Combine(place.Curl, "asked.txt"));
        check(got == "here" && place.Here(Ink) == Whole && runs == 2 && second.Contains("output = \"FilmCraft.png\"") && !second.Contains("FileTypes/pcraft.png"), "When a file breaks off, one more run brings it and the ones that were still to come, and no other (" + got + ", " + runs + " runs, " + second.Replace("\r\n", " ") + ")");
        List<string> told = new List<string>();
        foreach (string[] order in new[] { new[] { "broken", String.Concat(Enumerable.Repeat("FileTypes/pcraft.png\r\n", 9)) }, new[] { "status", "404" }, new[] { "status", "503" }, new[] { "status", "429" } }) {
            place = WithInk(root, "failed " + told.Count); place.Order(order[0], order[1]); got = place.Get(Ink); told.Add(got.Replace(Failed, "") + " " + CurlStandIn.Runs(place.Curl).Length + place.Left() + (Directory.Exists(place.Downloads) && Directory.GetFileSystemEntries(place.Downloads).Length > 0 ? " something is left" : ""));
        }
        foreach (string text in new[] { "another", null }) { place = WithInk(root, "changed " + told.Count); place.Publish(Word, text); got = place.Get(Ink); told.Add(got.Replace(Failed, "") + " " + CurlStandIn.Runs(place.Curl).Length + place.Left() + " " + place.Here(Ink)); }
        check(told.SequenceEqual(new[] { "BetterIcon couldn't reach GitHub. Check your internet connection, then choose the pack again. 2", "GitHub answered with HTTP 404. Choose the pack again to retry. 1", "GitHub answered with HTTP 503. Choose the pack again to retry. 2", "GitHub answered with HTTP 429. Choose the pack again to retry. 1", "its artwork didn't match the published checksum. Choose the pack again to retry. 2 not here", "GitHub answered with HTTP 404. Choose the pack again to retry. 1 not here" }),
            "A download that fails says why and leaves nothing behind. What GitHub refuses is asked for once, also where it says for how long (" + String.Join(" | ", told) + ")");

        // A message names a pack as the lists do. The window looks for that name where it says more of an update or a repair that failed.
        place = new Place(root, "names"); string[] names = { Photo, "Craft-Icons-Test/Ink_filetypes/FileTypes/pcraft.png", "Craft-Icons-Test/PhotoCraft.png" }; foreach (string path in names) place.Publish(path, path); place.Install(names); place.Order("status", "404");
        string[] titles = place.Packs().Offered.Values.Cast<IconPack>().Select(pack => new ThemeEntry { Name = pack.Name, Author = pack.Author }.FullTitle + (place.Get(pack.Id).StartsWith("Couldn't download " + new ThemeEntry { Name = pack.Name, Author = pack.Author }.FullTitle + ": ", StringComparison.Ordinal) ? "" : " (" + place.Get(pack.Id) + ")")).ToArray();
        check(titles.OrderBy(title => title, StringComparer.Ordinal).SequenceEqual(new[] { "Ink / Test", "Ink / Test", "Test" }), "A download that fails names each kind of pack as the lists do (" + String.Join(", ", titles) + ")");

        // A proxy that wants somebody to sign in answers everything with its page, or sends them to it with an empty answer.
        Func<string, string> asks = text => { try { return new Branches(address => text).At("main"); } catch (Exception error) { return GitHub.NotLooked(PackStore.Cause(error)); } };
        string[] pages = new[] { "<!DOCTYPE html><html><body>Sign in</body></html>", "Sign in", "", "[]" }.Select(asks).Distinct().ToArray(); string known = asks("{\"object\":{\"type\":\"commit\",\"sha\":\"" + Moved + "\"}}");
        check(pages.SequenceEqual(new[] { "Couldn't look for icon packs: BetterIcon couldn't reach GitHub. Check your internet connection, then choose Look now again." }) && known == Moved, "A page in the place of GitHub's answer counts as no answer (" + String.Join(" | ", pages) + "; " + known + ")");

        // Windows 10 first came with a curl that takes one file at a time, and doesn't say when one has come.
        place = WithInk(root, "old"); place.Order("old"); got = place.Get(Ink); string[] words = CurlStandIn.Runs(place.Curl);
        CurlStandIn.Branches(place.Curl, Moved, Installed); string listing = new Branches(GitHub.Text).At("main"); words = words.Concat(CurlStandIn.Runs(place.Curl)).ToArray();
        check(got == "here" && place.Here(Ink) == Whole && listing == Moved && words.Length == 4 && words[0].Contains(" --parallel ") && !words[1].Contains(" --parallel ") && words[2].Contains(" --compressed ") && !words[3].Contains(" --compressed "),
            "An old curl that refuses to fetch several files at once, or compressed ones, is asked without that (" + got + ", " + words.Length + " runs)");
    }
    static void WithoutCurl(string root, Action<bool, string> check)
    {
        Place place = WithInk(root, "no curl");
        using (ReleaseServer server = new ReleaseServer()) {
            GitHub.Curl = Path.Combine(root, "no curl.exe"); GitHub.Raw = server.Root + "/raw/"; ReleaseServer.Reply instead = new ReleaseServer.Reply { Status = 404 };
            server.Instead = path => { string name = Uri.UnescapeDataString(path).Substring(46); return name == Word && instead != null ? instead : new ReleaseServer.Reply { Body = File.ReadAllBytes(Path.Combine(place.Curl, "files", name.Replace('/', '\\'))) }; };
            List<string> told = new List<string> { place.Get(Ink) }; instead = new ReleaseServer.Reply { Body = new byte[1], Promised = 9 }; told.Add(place.Get(Ink)); instead = new ReleaseServer.Reply { Body = Encoding.ASCII.GetBytes("another") }; told.Add(place.Get(Ink));
            instead = null; string got = place.Get(Ink), here = place.Here(Ink); int asked = server.Asked.Length; server.Dispose(); place.Packs().Clear(Ink); told.Add(place.Get(Ink)); const string nobody = "BetterIcon couldn't reach GitHub. Check your internet connection, then choose the pack again.";
            check(got == "here" && here == Whole && told.SequenceEqual(new[] { "GitHub answered with HTTP 404. Choose the pack again to retry.", nobody, "its artwork didn't match the published checksum. Choose the pack again to retry.", nobody }.Select(words => Failed + words)) && place.Left() == "",
                "Without a curl .NET brings the files, with the same checks and the same words (" + got + ", " + asked + " requests; " + String.Join("; ", told) + ")");
        }
        GitHub.Curl = CurlStandIn.Program; GitHub.Raw = "https://raw.githubusercontent.com/BinziiBinzet/bettericon-craft-apps/";
    }
    // Lists and copies in states that a download has to manage with.
    static void States(string root, Action<bool, string> check)
    {
        const string flat = "Craft-Icons-VimiummuimiV/Modern Flat";
        Place place = WithInk(root, "states"); place.Publish(flat + "/PhotoCraft.png", "flat"); place.Install(Photo, Film, Word, Document, flat + "/PhotoCraft.png");
        place.Publish(Ink + "/DeckCraft.png", "deck"); place.Refresh(Photo, Film, Word, Document, Ink + "/DeckCraft.png");
        Func<string, string> digests = id => { PackAsset[] all = ((IconPack)place.Packs().Offered[id]).Assets.Values.Cast<PackAsset>().ToArray(); return all.Count(asset => asset.Hash.Length == 64) + " of " + all.Length; };
        string known = digests(Ink); check(known == "4 of 5", "After a refresh of the pack list, files that the installed list has too are still checked by their SHA-256 (" + known + ")");
        string merged = place.Get(flat) + " " + place.Here(flat), byOldName = place.Get(flat + " - Wand - Knob"), latest = Path.Combine(place.State, "pack-catalog", "latest.tsv"); byte[] kept = File.ReadAllBytes(latest); File.WriteAllText(latest, "");
        string empty = place.Get(Ink) + " " + place.Here(Ink); File.WriteAllBytes(latest, kept);
        check(merged == "here .complete PhotoCraft.png=flat" && byOldName == "here" && empty == "here " + Whole, "A pack comes also when the refreshed list lacks it, by the name of one it took the place of, and when that list is empty as after a power cut (" + merged + ", " + byOldName + ", " + empty + ")");
        // An update takes from the copy it replaces what has not changed. Here a program keeps one of those files to itself.
        IconPack older = (IconPack)place.Packs().Available[Ink]; string updated, left; CurlStandIn.Runs(place.Curl);
        using (new FileStream(Path.Combine(older.Path, "FilmCraft.png"), FileMode.Open, FileAccess.Read, FileShare.None)) { updated = place.Get(Ink); left = Directory.Exists(older.Path) ? "stays" : "gone"; }
        string[] asked = File.ReadAllLines(Path.Combine(place.Curl, "asked.txt")).Where(line => line.StartsWith("output", StringComparison.Ordinal)).ToArray(); int removed = place.Packs().Sweep();
        check(older.UpdateAvailable && updated == "here" && place.Here(Ink) == Whole.Replace(" FileTypes", " DeckCraft.png=deck FileTypes") && String.Join(" ", asked) == "output = \"DeckCraft.png\" output = \"FilmCraft.png\"" && left == "stays" && removed == 1 && !Directory.Exists(older.Path) && place.Left() == "",
            "An update fetches a file that can't be read in the copy it replaces, and that copy goes at the next start (" + updated + ", " + String.Join(" ", asked) + ", " + left + ", " + removed + ")");
        // Where nothing can be saved, a first download and a repair say so, and where that is. Nobody holds a lock then that they could wait for.
        place = WithInk(root, "rights"); Directory.CreateDirectory(place.Downloads);
        Func<string, string> closed = folder => {
            DirectorySecurity rights = Directory.GetAccessControl(folder); FileSystemAccessRule none = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User, FileSystemRights.CreateFiles | FileSystemRights.CreateDirectories, InheritanceFlags.ContainerInherit, PropagationFlags.None, AccessControlType.Deny);
            rights.AddAccessRule(none); Directory.SetAccessControl(folder, rights); try { return place.Get(Ink); } finally { rights.RemoveAccessRule(none); Directory.SetAccessControl(folder, rights); }
        };
        string first = closed(place.Downloads), then = place.Get(Ink), whole = ((IconPack)place.Packs().Available[Ink]).Path; File.WriteAllText(Path.Combine(whole, "WordCraft.png"), "damaged"); string mended = closed(Path.GetDirectoryName(whole)), why = Failed + "nothing can be saved in " + place.Downloads + ". Choose the pack again to retry.";
        check(first == why && then == "here" && mended == why && place.Get(Ink) == "here" && place.Here(Ink) == Whole && place.Left() == "", "Where BetterIcon may not write, a download and a repair say at once that nothing can be saved, and where (" + first + "; " + then + "; " + mended + ")");
        // A link in the place of a pack's folder, which would lead its files somewhere else.
        place = WithInk(root, "linked"); string elsewhere = Path.Combine(root, "downloads", "elsewhere"), linked = Path.GetDirectoryName(((IconPack)place.Packs().Offered[Ink]).Path); foreach (string folder in new[] { elsewhere, Path.GetDirectoryName(linked) }) Directory.CreateDirectory(folder);
        using (Process link = Process.Start(new ProcessStartInfo("cmd.exe", "/d /c mklink /J \"" + linked + "\" \"" + elsewhere + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })) link.WaitForExit();
        string refused = place.Get(Ink); bool stands = FileFacts.IsLinked(linked); Directory.Delete(linked);
        check(refused == Failed + "linked paths are not supported: " + linked + ". Choose the pack again to retry." && stands && Directory.GetFileSystemEntries(elsewhere).Length == 0 && place.Get(Ink) == "here", "A link in the place of a pack's folder is refused. It stays, and nothing gets where it leads (" + refused + ", " + stands + ")");
        // The longest path that a pack's files can have. What is on its way must not need a longer one.
        string deep = Path.Combine(root, "downloads", "deep"); const string inside = "\\downloads\\0123456789012345678901234567890123456789012345678901234567890123\\Craft-Icons-Test\\Ink\\FileTypes\\pcraft.png";
        while (deep.Length + inside.Length < 258) deep += deep.Length + inside.Length == 257 ? "d" : "\\" + new string('d', Math.Min(40, 258 - deep.Length - inside.Length - 1));
        place = WithInk(root, "long", deep); string far = place.Get(Ink), there = place.Here(Ink); int length = ((IconPack)place.Packs().Offered[Ink]).Path.Length + "\\FileTypes\\pcraft.png".Length;
        check(length == 258 && far == "here" && there == Whole && place.Left() == "", "A pack comes also where its files get the longest paths there can be (" + length + ", " + far + ")");
    }
    // BetterIcon ends while a pack is on its way: by itself, or by force the last time.
    static void Ended(string root, Action<bool, string> check)
    {
        Place place = WithInk(root, "ended"); place.Order("hold"); string result; int id = 0;
        using (CancellationTokenSource closing = new CancellationTokenSource()) {
            Task download = Task.Run(() => place.Packs().Download(Ink, null, closing.Token)); string notes = Path.Combine(place.Curl, "runs.txt");
            bool began = ReapplyTests.WaitFor(() => File.Exists(notes) && place.Left().Contains(".loading-") && Directory.GetFiles(place.Downloads, "pcraft.png", SearchOption.AllDirectories).Length == 1, 30);
            if (began) id = Int32.Parse(File.ReadAllText(notes).Split(' ')[0]);
            closing.Cancel(); try { download.Wait(10000); result = "not stopped"; } catch (AggregateException error) { result = error.InnerException.GetType().Name; }
        }
        bool runs = Process.GetProcesses().Any(process => process.Id == id && process.ProcessName == Process.GetCurrentProcess().ProcessName); string rest = Directory.Exists(place.Downloads) ? String.Join(" ", Directory.GetFileSystemEntries(place.Downloads, "*", SearchOption.AllDirectories)) : "";
        check(id != 0 && (result == "TaskCanceledException" || result == "OperationCanceledException") && !runs && rest == "", "When BetterIcon ends during a download, curl ends with it and nothing of the download stays (" + result + ", " + (runs ? "curl runs" : "curl ended") + ", " + rest + ")");

        // An update while the look for old copies runs.
        place = WithInk(root, "beside"); string first = place.Get(Ink); place.Publish(Photo, "another"); place.Refresh(Photo, Film, Word, Document); place.Order("hold"); CurlStandIn.Runs(place.Curl); Task<string> update = Task.Run(() => place.Get(Ink));
        bool under = ReapplyTests.WaitFor(() => File.Exists(Path.Combine(place.Curl, "runs.txt")), 30); int went = place.Packs().Sweep(); string during = place.Here(Ink); place.Order("hold", null); string updated = update.Result;
        check(first == "here" && under && went == 0 && during == Whole && updated == "here" && place.Here(Ink) == Whole.Replace("=photo", "=another") && place.Left() == "" && Directory.GetDirectories(place.Downloads).Length == 1, "The look for old copies takes nothing of a pack that is being updated, and the update goes on (" + under + ", " + went + ", " + updated + ", " + place.Here(Ink) + ")");

        place = WithInk(root, "ended by force"); string got = place.Get(Ink); Func<string, string> loading = digit => ".loading-" + new string(digit[0], 32);
        Func<string, string> leave = folder => { string file = Path.Combine(folder, "new", "PhotoCraft.png"); Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllText(file, "half"); File.SetAttributes(file, FileAttributes.ReadOnly); return folder; };
        string ended = leave(Path.Combine(place.Downloads, loading("a"))), other = leave(Path.Combine(place.Downloads, loading("b"))), earlier = leave(Path.Combine(place.Downloads, new string('c', 64), "Craft-Icons-Test", loading("c")));
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(earlier), "Ink.lock"), "");
        using (new FileStream(other + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) place.Packs().Sweep();
        string swept = Directory.Exists(ended) + " " + Directory.Exists(other) + " " + Directory.Exists(earlier); File.Delete(other + ".lock"); place.Packs().Sweep(); bool last = Directory.Exists(other);
        check(got == "here" && swept == "False True False" && !last && place.Here(Ink) == Whole && place.Left() == "", "What a download left behind that was ended by force goes at the next start, also one of an earlier version's, and one that is under way stays (" + swept + ", " + last + ")");
    }
    // Setup's question about optional packs (--setup-status), asked where there is no worker to ask. The packs that are here, and expanded
    // ones, are not offered.
    static void Offered(string root, string source, Action<bool, string> check)
    {
        Place place = WithInk(root, "offered"); string[] others = { "Craft-Icons-Test/Pop/PhotoCraft.png", "Craft-Icons-Test/Pop/FileTypes/pcraft.png", "Craft-Icons-Test/Both/PhotoCraft.png", "Expanded-Icons-Test/Large/PhotoCraft.png" };
        foreach (string path in others) place.Publish(path, path); place.Install(new[] { Photo, Film, Word, Document }.Concat(others).ToArray()); string got = place.Get(Ink), output = Path.Combine(place.State, "status.ini");
        File.WriteAllLines(Path.Combine(place.Windows, "PackSizes.tsv"), new[] { "#catalog\t" + FileFacts.Digest(Path.Combine(place.Windows, "OnDemand.tsv")), "Craft-Icons-Test/Pop\t1048576\t2\t2097152", "Craft-Icons-Test/Ink\t5\t4\t5" }); File.Copy(Path.Combine(source, "LibWebP.ini"), Path.Combine(place.Windows, "LibWebP.ini"));
        object code = typeof(LauncherForm).Assembly.GetType("BetterIcon.Tray.SetupProbe").GetMethod("Status").Invoke(null, new object[] { place.Windows, new FixtureConfig { ShortcutDirectory = new[] { place.State }, StateDirectory = place.State }, output });
        LibWebP.Configure(Path.Combine(source, "LibWebP.ini"), Path.Combine(root, "state"));
        string said = String.Join(" ", File.ReadAllLines(output).SkipWhile(line => line != "[AppPacks]")), size = WebpArtwork.SharedDecoder == null ? "2097152" : "1048576", shown = size == "1048576" ? "1.0" : "2.0";
        check(got == "here" && (int)code == 0 && said == "[AppPacks] Count=2 Bytes=" + size + " Unknown=1 Text=Standard app icon packs (2 packs, at least " + shown + " MB) [FilePacks] Count=1 Bytes=" + size + " Unknown=0 Text=All file type icon packs (1 pack, " + shown + " MB)",
            "Setup's question about optional packs is answered without a worker: the packs that are not here, without the expanded ones, and their sizes (" + code + ", " + said + ")");
    }
    // A virus scanner can have a picture to itself for a moment, above all one that has just come.
    static void Scanned(string root, Action<bool, string> check)
    {
        if (WebpArtwork.Decoder == null) { Console.WriteLine("SKIP A picture that another program has open (nothing here reads WebP)"); return; }
        Place place = new Place(root, "scanned"); const string path = "Craft-Icons-Test/Ink/PhotoCraft.webp"; place.Publish(path, ""); File.WriteAllBytes(Path.Combine(place.Curl, "files", path.Replace('/', '\\')), Convert.FromBase64String("UklGRioAAABXRUJQVlA4TB0AAAAvH8AHEA8wPMM9KPMf8BDTEPqXdpsCEf2fAHq95QA="));
        place.Install(path); string got = place.Get(Ink), folder = ((IconPack)place.Packs().Available[Ink]).Path, picture = Path.Combine(folder, "PhotoCraft.webp"), quick, during; File.WriteAllText(Path.Combine(folder, ".webp-unchecked"), "PhotoCraft.webp"); File.Delete(Path.Combine(folder, ".complete"));
        Func<string> look = () => ShortcutReader.WebpProblems(folder).Count + " " + String.Join(" ", Directory.GetFiles(folder, ".*").Select(Path.GetFileName));
        using (new FileStream(picture, FileMode.Open, FileAccess.Read, FileShare.None)) { quick = (WebpArtwork.Problem(picture, false) ?? "good") + ", " + WebpArtwork.FileCause(WebpArtwork.Problem(picture, true)); during = look(); }
        string after = look(); check(got == "here" && quick == "good, False" && during == "0 .webp-unchecked" && after == "0 ", "A picture that another program has open as it is looked at doesn't count as damaged. It is looked at again later (" + quick + "; " + during + "; " + after + ")");
        // As versions before this one could note it. Nothing has to be fetched for that.
        File.WriteAllText(Path.Combine(folder, ".complete"), Installed); File.WriteAllText(Path.Combine(folder, ".webp-problems"), "PhotoCraft.webp\t" + WebpArtwork.Damaged); CurlStandIn.Runs(place.Curl); string noted = look(); got = place.Get(Ink); after = look(); int runs = CurlStandIn.Runs(place.Curl).Length;
        check(noted == "1 .complete .webp-problems" && got == "here" && after == "0 .complete" && runs == 0, "One that was taken for damaged all the same is back once its pack is chosen again (" + noted + "; " + got + "; " + after + "; " + runs + " runs of curl)");
    }
    // Repairs of a pack that is here, also while another program, such as a virus scanner, has some of its files open.
    static void Repairs(string root, Action<bool, string> check)
    {
        Place place = WithInk(root, "repairs"); string got = place.Get(Ink), folder = ((IconPack)place.Packs().Available[Ink]).Path, record = Directory.GetFiles(Path.Combine(place.State, "pack-catalog", "installed")).Single(), there; bool ready; Task<string> repair;
        Func<string, FileStream> open = name => new FileStream(Path.Combine(folder, name), FileMode.Open, FileAccess.Read, FileShare.Read); Action<string[]> damage = names => { foreach (string name in names) File.WriteAllText(Path.Combine(folder, name), "damaged"); };
        damage(new[] { "PhotoCraft.png" });
        using (open("FilmCraft.png")) {
            using (open("PhotoCraft.png")) {
                repair = Task.Run(() => place.Get(Ink));
                ready = ReapplyTests.WaitFor(() => Directory.GetDirectories(place.Downloads, ".loading-*").Any(work => File.Exists(Path.Combine(work, "new", ".complete"))), 30); Thread.Sleep(150);
            }
            there = repair.Result;
        }
        check(got == "here" && ready && there == "here" && place.Here(Ink) == Whole && place.Left() == "", "A repair waits for a moment while another program has the file open that it replaces, and a file that is whole can stay open (" + ready + ", " + there + ", " + place.Left() + ")");

        // Windows tells of a file that another one replaces in one step that it went and came. A folder that goes, and a file that is moved
        // aside, are missing for a moment, in which BetterIcon can be ended.
        damage(new[] { "FilmCraft.png", "PhotoCraft.png" }); string[] before = Directory.GetFileSystemEntries(place.State, "*", SearchOption.AllDirectories), folders = before.Where(Directory.Exists).ToArray(); List<string> put = new List<string>(), missing = new List<string>();
        using (FileSystemWatcher watch = new FileSystemWatcher(place.State) { IncludeSubdirectories = true, InternalBufferSize = 65536 }) {
            Action<string, List<string>, string[]> note = (path, notes, of) => { if (of.Contains(path)) lock (put) notes.Add(path == record ? "record" : Path.GetFileName(path)); };
            watch.Created += (sender, e) => note(e.FullPath, put, before); watch.Deleted += (sender, e) => note(e.FullPath, missing, folders); watch.Renamed += (sender, e) => { note(e.OldFullPath, missing, before); note(e.FullPath, put, before); };
            watch.EnableRaisingEvents = true; there = place.Get(Ink); ReapplyTests.WaitFor(() => { lock (put) return put.Contains("record"); }, 3); Thread.Sleep(200);
        }
        check(there == "here" && place.Here(Ink) == Whole && String.Join(" ", put) == "FilmCraft.png PhotoCraft.png .complete record" && missing.Count == 0, "A repair replaces the damaged files, each in one step. At no moment is the pack's folder missing, one of its files or its record, however BetterIcon ends (" + there + ", " + String.Join(" ", put) + "; missing: " + String.Join(" ", missing) + ")");

        damage(new[] { "FilmCraft.png", "PhotoCraft.png" }); string stopped; using (open("PhotoCraft.png")) stopped = place.Get(Ink);
        string half = place.Here(Ink); there = place.Get(Ink); string asked = String.Join(" ", File.ReadAllLines(Path.Combine(place.Curl, "asked.txt")).Where(line => line.StartsWith("output", StringComparison.Ordinal)));
        check(stopped == Failed + "another program may have one of its files open. Choose the pack again to retry." && half == Whole.Replace("=photo", "=damaged") && there == "here" && place.Here(Ink) == Whole && asked == "output = \"PhotoCraft.png\"" && place.Left() == "", "After a repair that was stopped on the way the pack is here with what was put right, and the next one asks for the rest alone (" + stopped + ", " + half + "; " + there + ", " + asked + ")");
    }
}
