// BetterIcon's own updates: which release is the newest, what is new in it, and its Setup. Everything comes from the
// project's release pages on GitHub. GitHub's API is not used: it allows 60 requests an hour for each network address.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;

namespace BetterIcon.Tray
{
    // A version as a release's tag, a file name or this program writes it: v1.37.0, 1.37.0, or with a fourth part.
    public static class ReleaseVersion
    {
        // Null when the text is not one. A missing fourth part counts as 0, so 1.37.0 and 1.37.0.0 are the same.
        public static Version Parse(string text)
        {
            Match parts = Regex.Match(text ?? "", @"\Av?(\d{1,5})\.(\d{1,5})\.(\d{1,5})(?:\.(\d{1,5}))?\z", RegexOptions.CultureInvariant);
            if (!parts.Success) return null;
            Func<int, int> part = index => parts.Groups[index].Success ? Int32.Parse(parts.Groups[index].Value, CultureInfo.InvariantCulture) : 0;
            return new Version(part(1), part(2), part(3), part(4));
        }
        public static string Text(Version version) { return version == null ? "" : version.ToString(version.Revision > 0 ? 4 : 3); }
        public static Version Running { get { return typeof(ReleaseVersion).Assembly.GetName().Version; } }
    }

    // A piece of a release's notes: a paragraph, a point of a list or a heading, in runs of one style each.
    public sealed class NoteRun
    {
        public string Text { get; set; }
        public bool Bold { get; set; }
        public bool Italic { get; set; }
        public bool Code { get; set; }
    }
    public sealed class NoteBlock
    {
        // 1 to 6 for a heading, as in HTML. 0 for text.
        public int Heading { get; set; }
        // How deep in lists a point is, from 1. 0 for a paragraph.
        public int Level { get; set; }
        public NoteRun[] Runs { get; set; }
        public string Text { get { return String.Concat((Runs ?? new NoteRun[0]).Select(run => run.Text)); } }
    }
    public sealed class ReleaseNote
    {
        public Version Version { get; set; }
        public NoteBlock[] Blocks { get; set; }
    }

    // Reads the notes GitHub shows for a release, which are HTML, and writes them for a text box.
    public static class ReleaseNotes
    {
        static readonly Regex Token = new Regex(@"<!--.*?-->|<(?<end>/?)(?<tag>[A-Za-z][A-Za-z0-9-]*)(?:""[^""]*""|'[^']*'|[^'"">])*>|(?<text>[^<]+|<)",
            RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, TimeSpan.FromSeconds(5));

        // The blocks of a page of HTML. Tags that say nothing about text are dropped and what they hold is kept, so a link
        // is its words. Pictures, scripts and styles leave nothing.
        public static NoteBlock[] Read(string html)
        {
            List<NoteBlock> blocks = new List<NoteBlock>();
            List<NoteRun> runs = new List<NoteRun>();
            StringBuilder words = new StringBuilder();
            int bold = 0, italic = 0, code = 0, lists = 0, silent = 0, heading = 0, level = 0;
            bool space = false;
            // The words read so far become a run before the style changes and before the block ends. A space between two styles
            // belongs to the first.
            Action close = delegate {
                if (words.Length == 0) return;
                runs.Add(new NoteRun { Text = words.ToString(), Bold = bold > 0, Italic = italic > 0, Code = code > 0 });
                words.Clear();
            };
            Action finish = delegate {
                close();
                if (runs.Count > 0) blocks.Add(new NoteBlock { Heading = heading, Level = heading > 0 ? 0 : level, Runs = runs.ToArray() });
                runs.Clear(); space = false; level = 0;
            };
            Action restyle = delegate { if (space) { words.Append(' '); space = false; } close(); };
            foreach (Match match in Token.Matches(html ?? "")) {
                if (match.Groups["text"].Success) {
                    if (silent > 0) continue;
                    // Line breaks and spaces in HTML count as one space, and as none at a block's edges.
                    foreach (char letter in WebUtility.HtmlDecode(match.Groups["text"].Value)) {
                        if (Char.IsWhiteSpace(letter)) { space = words.Length > 0 || runs.Count > 0; continue; }
                        if (Char.IsControl(letter)) continue;
                        if (space) { words.Append(' '); space = false; }
                        words.Append(letter);
                    }
                    continue;
                }
                if (!match.Groups["tag"].Success) continue;
                bool end = match.Groups["end"].Length > 0;
                int step = end ? -1 : 1;
                string tag = match.Groups["tag"].Value.ToLowerInvariant();
                switch (tag) {
                    case "strong": case "b": restyle(); bold = Math.Max(0, bold + step); break;
                    case "em": case "i": restyle(); italic = Math.Max(0, italic + step); break;
                    case "code": case "kbd": case "tt": case "samp": restyle(); code = Math.Max(0, code + step); break;
                    case "script": case "style": case "svg": case "template": silent = Math.Max(0, silent + step); break;
                    case "ul": case "ol": finish(); lists = Math.Max(0, lists + step); break;
                    case "li": finish(); if (!end) level = Math.Max(1, lists); break;
                    case "h1": case "h2": case "h3": case "h4": case "h5": case "h6":
                        finish(); heading = end ? 0 : tag[1] - '0'; break;
                    // A point's own paragraph is still the point.
                    case "p": { int point = level; bool started = words.Length > 0 || runs.Count > 0; finish(); if (!end && !started) level = point; break; }
                    case "br": case "hr": case "div": case "pre": case "blockquote": case "table": case "tr": case "details": case "summary": finish(); break;
                    case "td": case "th": if (end) space = words.Length > 0 || runs.Count > 0; break;
                }
            }
            finish();
            return blocks.ToArray();
        }

        static string Plain(string heading) { return new string((heading ?? "").Where(Char.IsLetterOrDigit).ToArray()).ToLowerInvariant(); }
        // What is new in a release: the section under that heading. Notes without one are taken up to where they go on to
        // downloading and installing.
        public static NoteBlock[] WhatsNew(NoteBlock[] blocks)
        {
            int start = Array.FindIndex(blocks, block => block.Heading > 0 && Plain(block.Text).StartsWith("whatsnew", StringComparison.Ordinal));
            if (start >= 0) {
                int depth = blocks[start].Heading;
                return blocks.Skip(start + 1).TakeWhile(block => block.Heading == 0 || block.Heading > depth).ToArray();
            }
            string[] rest = { "download", "install", "checksum", "sha256", "upgrad" };
            return blocks.TakeWhile(block => block.Heading == 0 || !rest.Any(word => Plain(block.Text).StartsWith(word, StringComparison.Ordinal))).ToArray();
        }

        // The notes cover three systems. What stands under a heading for another one only, such as "macOS" or "Linux", is left
        // out. Points that are only about another one come after the rest of their list.
        public static NoteBlock[] HereFirst(NoteBlock[] blocks)
        {
            List<NoteBlock> ordered = new List<NoteBlock>(), later = new List<NoteBlock>();
            bool elsewhere = false; int skipped = 0;
            foreach (NoteBlock block in blocks) {
                if (block.Heading > 0 && (skipped == 0 || block.Heading <= skipped)) skipped = OtherSystem(block.Text) ? block.Heading : 0;
                if (skipped > 0) continue;
                // A list ends: what was put off follows its other points.
                if (block.Level == 0) { ordered.AddRange(later); later.Clear(); elsewhere = false; }
                // A point takes the points beneath it along.
                else if (block.Level == 1) elsewhere = Elsewhere(block);
                (elsewhere ? later : ordered).Add(block);
            }
            return ordered.Concat(later).ToArray();
        }
        // By the words in bold a point starts with, or its first sentence.
        static bool Elsewhere(NoteBlock point)
        {
            string lead = String.Concat(point.Runs.TakeWhile(run => run.Bold).Select(run => run.Text));
            if (lead.Length == 0) lead = point.Text.Split(new[] { ". " }, StringSplitOptions.None)[0];
            return OtherSystem(lead);
        }
        static bool OtherSystem(string text) { return Regex.IsMatch(text, @"\b(Mac|Macs|macOS|Linux)\b", RegexOptions.CultureInvariant) && !Regex.IsMatch(text, @"\bWindows\b", RegexOptions.CultureInvariant); }

        static void Escape(StringBuilder rtf, string text)
        {
            foreach (char letter in text) {
                if (letter == '\\' || letter == '{' || letter == '}') rtf.Append('\\').Append(letter);
                else if (letter < 128) rtf.Append(letter);
                // RTF takes a UTF-16 unit as a signed number, followed by what an older reader shows instead.
                else rtf.Append("\\u").Append(((short)letter).ToString(CultureInfo.InvariantCulture)).Append('?');
            }
        }
        // How far the words keep from the box's edges, in twentieths of a point.
        const int Edge = 100;
        // The notes as a rich text box takes them. Several releases each get their version as a heading, newest first.
        public static string Rtf(IList<ReleaseNote> notes, string font, float points, System.Drawing.Color text, System.Drawing.Color heading)
        {
            int size = (int)Math.Round(points * 2);
            StringBuilder rtf = new StringBuilder("{\\rtf1\\ansi\\deff0\\uc1{\\fonttbl{\\f0\\fnil ");
            Escape(rtf, font);
            rtf.Append(";}{\\f1\\fmodern Consolas;}}{\\colortbl ;");
            foreach (System.Drawing.Color color in new[] { text, heading })
                rtf.AppendFormat(CultureInfo.InvariantCulture, "\\red{0}\\green{1}\\blue{2};", color.R, color.G, color.B);
            rtf.Append("}\r\n");
            bool first = true;
            foreach (ReleaseNote note in notes) {
                if (notes.Count > 1) {
                    rtf.AppendFormat(CultureInfo.InvariantCulture, "\\pard\\li{0}\\ri{0}\\sb{1}\\sa100\\keepn\\f0\\cf2\\b\\fs{2} ", Edge, first ? Edge : 280, size + 4);
                    Escape(rtf, ReleaseVersion.Text(note.Version)); rtf.Append("\\b0\\par\r\n");
                }
                foreach (NoteBlock block in note.Blocks) {
                    rtf.AppendFormat(CultureInfo.InvariantCulture, "\\pard\\li{0}\\ri{1}\\sb{2}\\sa100", Edge + block.Level * 260, Edge, first && notes.Count == 1 ? Edge : block.Heading > 0 ? 120 : 0);
                    if (block.Heading > 0) rtf.Append("\\keepn");
                    if (block.Level > 0) rtf.AppendFormat(CultureInfo.InvariantCulture, "\\fi-260\\tx{0}", Edge + block.Level * 260);
                    rtf.AppendFormat(CultureInfo.InvariantCulture, "\\f0\\cf1\\fs{0} ", size);
                    first = false;
                    if (block.Level > 0) rtf.Append("\\u8226?\\tab ");
                    foreach (NoteRun run in block.Runs) {
                        bool strong = run.Bold || block.Heading > 0;
                        rtf.Append(run.Code ? "{\\f1" : "{\\f0"); if (strong) rtf.Append("\\b"); if (run.Italic) rtf.Append("\\i"); rtf.Append(' ');
                        Escape(rtf, run.Text); rtf.Append('}');
                    }
                    rtf.Append("\\par\r\n");
                }
                first = false;
            }
            return rtf.Append('}').ToString();
        }
    }

    // GitHub gave no answer, or none that can be used. Trying again later may help.
    public sealed class UnreachableException : IOException
    {
        public UnreachableException(string message, Exception cause = null) : base(message, cause) { }
    }

    // A release newer than the running copy, with its Setup for Windows and the checksum published beside it.
    public sealed class AppUpdate
    {
        public Version Version { get; set; }
        public string FileName { get; set; }
        // Null while the release has no Setup for Windows with a checksum, as while its files are still being uploaded. It
        // is not offered until then.
        public string Sha256 { get; set; }
        public bool Ready { get { return Sha256 != null; } }
        // What is new since the running version, newest release first. Null until it could be read.
        public ReleaseNote[] Notes { get; set; }
        public string VersionText { get { return ReleaseVersion.Text(Version); } }
    }

    // The project's release pages. Each method asks once, on the calling thread, and throws when the answer cannot be used.
    public sealed class ReleaseFeed
    {
        public const string ProjectPage = "https://github.com/BinziiBinzet/bettericon-craft-apps";
        const int PageLimit = 4 * 1024 * 1024, MostPages = 5;
        const long SetupLimit = 256L * 1024 * 1024;
        static readonly Encoding Utf8 = new UTF8Encoding(false);
        readonly string page;
        // A fixture's own server on this computer. Such a feed never asks anything else, and the real one only HTTPS.
        readonly bool local;

        public ReleaseFeed(string address)
        {
            Uri uri;
            page = (address ?? ProjectPage).TrimEnd('/');
            local = address != null;
            if (!Uri.TryCreate(page, UriKind.Absolute, out uri) || !Allowed(uri)) throw new ArgumentException("A fixture's update feed must be on this computer (http://localhost).");
            // A program built with the plain .NET Framework compiler offers only older TLS versions by itself, which GitHub refuses.
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        }
        public string Page { get { return page; } }
        public string ReleasesPage { get { return page + "/releases"; } }
        public static string SetupName(Version version) { return "BetterIcon-" + ReleaseVersion.Text(version) + "-Windows.exe"; }
        bool Allowed(Uri uri) { return local ? uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback : uri.Scheme == Uri.UriSchemeHttps; }

        // The newest release's version, from the page its "latest" address leads to.
        public Version Latest(CancellationToken token)
        {
            Uri uri = new Uri(page + "/releases/latest");
            for (int hop = 0; hop < 5; hop++) {
                using (Answer answer = Ask(uri, token)) {
                    Uri next = answer.Redirect;
                    if (next == null) break;
                    Match tag = Regex.Match(next.AbsolutePath, @"/releases/tag/([^/]+)/?\z", RegexOptions.CultureInvariant);
                    // Another host's redirect, such as a sign-in page of the network, says nothing about the release.
                    if (next.Host != uri.Host || !Allowed(next)) break;
                    Version version = tag.Success ? ReleaseVersion.Parse(Uri.UnescapeDataString(tag.Groups[1].Value)) : null;
                    if (version != null) return version;
                    if (tag.Success) break; // A tag that is no version, such as one for a single system.
                    uri = next; // The project moved or was renamed.
                }
            }
            throw new UnreachableException("GitHub did not say which release is the latest.");
        }
        // The checksum published with a release for its Setup. Null while the release has none.
        public string SetupChecksum(Version version, CancellationToken token)
        {
            string text;
            using (Answer answer = Follow(new Uri(DownloadAddress(version, "SHA256SUMS.txt")), token)) {
                if (answer.Status == 404) return null;
                text = Utf8.GetString(answer.Body(PageLimit, token));
            }
            foreach (string line in text.Split('\n')) {
                Match row = Regex.Match(line.Trim(), @"\A([0-9a-fA-F]{64})\s+\*?(\S.*)\z", RegexOptions.CultureInvariant);
                if (row.Success && row.Groups[2].Value == SetupName(version)) return row.Groups[1].Value.ToLowerInvariant();
            }
            return null;
        }
        string DownloadAddress(Version version, string file) { return page + "/releases/download/v" + ReleaseVersion.Text(version) + "/" + file; }

        // What is new in each release after one version and up to another, newest first. The feed has ten releases a page.
        public ReleaseNote[] Notes(Version after, Version upTo, CancellationToken token)
        {
            List<ReleaseNote> notes = new List<ReleaseNote>();
            string place = page + "/releases.atom";
            for (int count = 0; count < MostPages; count++) {
                string oldest = null; bool reached = false;
                byte[] body;
                using (Answer answer = Follow(new Uri(place), token)) body = answer.Body(PageLimit, token);
                foreach (KeyValuePair<string, string> entry in Entries(body)) {
                    oldest = entry.Key;
                    Version version = ReleaseVersion.Parse(entry.Key);
                    if (version == null) continue;
                    if (version <= after) { reached = true; continue; }
                    if (version > upTo || notes.Any(note => note.Version == version)) continue;
                    notes.Add(new ReleaseNote { Version = version, Blocks = ReleaseNotes.HereFirst(ReleaseNotes.WhatsNew(ReleaseNotes.Read(entry.Value))) });
                }
                if (reached || oldest == null) break;
                place = page + "/releases.atom?after=" + Uri.EscapeDataString(oldest);
            }
            return notes.OrderByDescending(note => note.Version).ToArray();
        }
        // Each entry's tag and its notes. A feed needs no document type, and one that has it is not read.
        static IEnumerable<KeyValuePair<string, string>> Entries(byte[] feed)
        {
            const string atom = "http://www.w3.org/2005/Atom";
            XmlDocument document = new XmlDocument { XmlResolver = null };
            using (XmlReader reader = XmlReader.Create(new MemoryStream(feed, false), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = PageLimit }))
                document.Load(reader);
            if (document.DocumentElement == null || document.DocumentElement.LocalName != "feed" || document.DocumentElement.NamespaceURI != atom) throw new UnreachableException("GitHub's release notes could not be read.");
            foreach (XmlNode entry in document.DocumentElement.ChildNodes) {
                if (entry.LocalName != "entry" || entry.NamespaceURI != atom) continue;
                XmlElement id = entry["id", atom], content = entry["content", atom];
                if (id == null) continue;
                // tag:github.com,2008:Repository/1458994419/v1.36.2
                yield return new KeyValuePair<string, string>(id.InnerText.Substring(id.InnerText.LastIndexOf('/') + 1), content == null ? "" : content.InnerText);
            }
        }

        // Copies a release's Setup to a file and checks it against the published checksum. The file is there only when it
        // is the published one. Progress: the bytes so far, and all of them, or 0 while that is not known.
        public void Download(AppUpdate update, string destination, Action<long, long> progress, CancellationToken token)
        {
            string part = destination + ".part";
            try {
                using (Answer answer = Follow(new Uri(DownloadAddress(update.Version, update.FileName)), token)) {
                    if (answer.Status != 200) throw new UnreachableException("GitHub answered " + answer.Status + " for " + update.FileName + ".");
                    long total = answer.Length, done = 0;
                    if (total > SetupLimit) throw new InvalidDataException(TooLarge);
                    using (FileStream output = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                        byte[] buffer = new byte[81920]; int read;
                        while ((read = answer.Read(buffer, token)) > 0) {
                            done += read;
                            if (done > SetupLimit) throw new InvalidDataException(TooLarge);
                            output.Write(buffer, 0, read);
                            if (progress != null) progress(done, Math.Max(0, total));
                        }
                        output.Flush(true);
                    }
                    if (total > 0 && done != total) throw new UnreachableException("The download ended early.");
                }
                using (FileStream check = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.Read))
                    if (Checksum(check) != update.Sha256) throw new InvalidDataException(Mismatch);
                File.Move(part, destination);
            }
            finally { if (File.Exists(part)) File.Delete(part); }
        }
        const string Mismatch = "The file doesn't match the checksum published with it.", TooLarge = "The file is larger than BetterIcon's Setup can be.";
        public static string Checksum(Stream file)
        {
            using (SHA256 sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
        }

        // ---- Requests -------------------------------------------------------------------------------------------------
        // An answer follows at most five redirects, each to an address this feed may ask.
        Answer Follow(Uri uri, CancellationToken token)
        {
            for (int hop = 0; hop < 6; hop++) {
                Answer answer = Ask(uri, token);
                if (answer.Redirect == null) {
                    if (answer.Status == 200 || answer.Status == 404) return answer;
                    int status = answer.Status;
                    answer.Dispose();
                    throw new UnreachableException("GitHub answered " + status + ".");
                }
                uri = answer.Redirect;
                answer.Dispose();
                if (!Allowed(uri)) throw new UnreachableException("GitHub led to an address BetterIcon does not use.");
            }
            throw new UnreachableException("GitHub led from one address to another without end.");
        }
        // Windows' own curl asks, as it does for icon packs: programs that guard the network know it, while each new version
        // of BetterIcon is a stranger to them. Where it is missing or gets no answer, .NET asks, which also knows the proxy
        // set in Windows.
        Answer Ask(Uri uri, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (UseCurl && File.Exists(Curl)) {
                try { return new CurlAnswer(uri, local, token); }
                catch (IOException) { token.ThrowIfCancellationRequested(); if (!UseNet) throw; }
                catch (System.ComponentModel.Win32Exception) { token.ThrowIfCancellationRequested(); if (!UseNet) throw; }
            }
            return new NetAnswer(uri, token);
        }
        static readonly string Curl = Path.Combine(Environment.SystemDirectory, "curl.exe");
        // For the checks, which look at each way by itself.
        internal bool UseCurl = true, UseNet = true;

        abstract class Answer : IDisposable
        {
            public int Status { get; protected set; }
            public Uri Redirect { get; protected set; }
            // The body's length, or -1 while it is not known.
            public long Length { get; protected set; }
            protected void Read(Uri asked, int status, string location)
            {
                Uri next;
                Status = status;
                if (status >= 300 && status < 400 && status != 304 && !String.IsNullOrEmpty(location) && Uri.TryCreate(asked, location, out next)) Redirect = next;
            }
            // Reads some of the body. 0 only at its end: a body that breaks off is an error.
            public abstract int Read(byte[] buffer, CancellationToken token);
            public abstract void Dispose();
            public byte[] Body(int limit, CancellationToken token)
            {
                using (MemoryStream body = new MemoryStream()) {
                    byte[] buffer = new byte[16384]; int read;
                    while ((read = Read(buffer, token)) > 0) {
                        if (body.Length + read > limit) throw new UnreachableException("GitHub's answer is too large.");
                        body.Write(buffer, 0, read);
                    }
                    return body.ToArray();
                }
            }
        }
        // curl writes the answer's headers and then its body to a pipe.
        sealed class CurlAnswer : Answer
        {
            readonly Process process; readonly Stream output; readonly CancellationTokenRegistration stop;
            public CurlAnswer(Uri uri, bool local, CancellationToken token)
            {
                // Given up after ten seconds without a connection, or forty with next to nothing coming in.
                process = Process.Start(new ProcessStartInfo(Curl, "--disable --silent --include --suppress-connect-headers --no-buffer --proto =" + (local ? "http" : "https") +
                    " --connect-timeout 10 --speed-limit 1 --speed-time 40 --user-agent BetterIcon --url \"" + uri.AbsoluteUri + "\"") {
                    CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true
                });
                output = process.StandardOutput.BaseStream;
                stop = token.Register(End);
                try {
                    string[] head;
                    // An interim answer (100, 103) comes before the one that counts.
                    do { head = Head(); Status = head.Length > 0 && Regex.IsMatch(head[0], @"\AHTTP/\S+ \d{3}") ? Int32.Parse(head[0].Split(' ')[1].Substring(0, 3), CultureInfo.InvariantCulture) : 0; } while (Status >= 100 && Status < 200);
                    if (Status == 0) throw new UnreachableException("GitHub could not be reached.");
                    long length;
                    Length = Int64.TryParse(Field(head, "Content-Length"), NumberStyles.None, CultureInfo.InvariantCulture, out length) ? length : -1;
                    Read(uri, Status, Field(head, "Location"));
                }
                catch (Exception) { Dispose(); token.ThrowIfCancellationRequested(); throw; }
            }
            void End()
            {
                try { if (!process.HasExited) process.Kill(); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
            string[] Head()
            {
                // Up to the empty line, a byte at a time: what follows is the body.
                StringBuilder text = new StringBuilder();
                for (int letter; (letter = output.ReadByte()) >= 0; ) {
                    text.Append((char)letter);
                    if (letter == '\n' && (text.Length == 1 || text[text.Length - 2] == '\n' || (text.Length > 2 && text[text.Length - 2] == '\r' && text[text.Length - 3] == '\n'))) break;
                    if (text.Length > 65536) throw new UnreachableException("GitHub's answer could not be read.");
                }
                return text.ToString().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            }
            static string Field(string[] head, string name)
            {
                string line = head.LastOrDefault(item => item.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase));
                return line == null ? null : line.Substring(name.Length + 1).Trim();
            }
            public override int Read(byte[] buffer, CancellationToken token)
            {
                int read = output.Read(buffer, 0, buffer.Length);
                if (read == 0) process.WaitForExit();
                token.ThrowIfCancellationRequested();
                if (read == 0 && process.ExitCode != 0) throw new UnreachableException("The connection to GitHub broke off.");
                return read;
            }
            public override void Dispose() { stop.Dispose(); End(); process.Dispose(); }
        }
        sealed class NetAnswer : Answer
        {
            readonly HttpWebResponse response; readonly CancellationTokenRegistration stop; readonly Stream stream;
            public NetAnswer(Uri uri, CancellationToken token)
            {
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(uri);
                request.AllowAutoRedirect = false; request.Timeout = 20000; request.ReadWriteTimeout = 40000;
                request.UserAgent = "BetterIcon"; request.KeepAlive = false;
                stop = token.Register(request.Abort);
                try {
                    try { response = (HttpWebResponse)request.GetResponse(); }
                    catch (WebException error) {
                        response = error.Response as HttpWebResponse;
                        // A proxy that does not connect answers in its own name, before any certificate was shown. .NET passes that
                        // on like an answer of the site.
                        if (response == null || response.Method == "CONNECT") throw;
                    }
                    Length = response.ContentLength;
                    Read(uri, (int)response.StatusCode, response.Headers["Location"]);
                    stream = response.GetResponseStream();
                }
                catch (Exception error) {
                    Dispose();
                    token.ThrowIfCancellationRequested();
                    if (error is WebException) throw new UnreachableException("GitHub could not be reached: " + error.Message, error);
                    throw;
                }
            }
            public override int Read(byte[] buffer, CancellationToken token)
            {
                try {
                    int read = stream.Read(buffer, 0, buffer.Length);
                    token.ThrowIfCancellationRequested();
                    return read;
                }
                catch (Exception error) {
                    // A request that is given up ends its reading with one of several errors.
                    token.ThrowIfCancellationRequested();
                    if (error is WebException || error is IOException || error is ObjectDisposedException) throw new UnreachableException("The connection to GitHub broke off: " + error.Message, error);
                    throw;
                }
            }
            public override void Dispose() { stop.Dispose(); if (response != null) response.Close(); }
        }
    }
}
