using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using BetterIcon.Tray;

// A web server on this computer that answers as GitHub's release pages do. Nothing in these checks asks GitHub: the feed a
// fixture names asks only this computer. Windows' own HTTP service does the listening, so a program that guards the network
// has no new program to ask about.
sealed class ReleaseServer : IDisposable
{
    public sealed class Reply
    {
        public int Status = 200;
        public string Location;
        public byte[] Body = new byte[0];
        // The length the headers promise, when it is not the body's. The connection then breaks off after the body.
        public long? Promised;
        // Half of the body is sent, and the rest once this is set.
        public ManualResetEvent Hold;
    }
    public sealed class Release { public string Version, Notes, Checksums; public byte[] Setup; }
    readonly HttpListener listener;
    readonly List<string> asked = new List<string>();
    readonly int port;
    // Newest first. The feed shows two of them on a page.
    public readonly List<Release> Releases = new List<Release>();
    public string LatestTag;
    // Asked before the server's own answers. Null: the server answers.
    public Func<string, Reply> Instead;
    public const string Project = "/owner/project";
    public string Root { get { return "http://localhost:" + port.ToString(CultureInfo.InvariantCulture); } }
    public string Address { get { return Root + Project; } }
    public string[] Asked { get { lock (asked) return asked.ToArray(); } }
    public void Forget() { lock (asked) asked.Clear(); }

    public ReleaseServer()
    {
        Random random = new Random();
        for (int attempt = 0; ; attempt++) {
            port = random.Next(20000, 60000);
            listener = new HttpListener { IgnoreWriteExceptions = true };
            listener.Prefixes.Add(Root + "/");
            try { listener.Start(); break; }
            catch (HttpListenerException) { listener.Close(); if (attempt > 50) throw; }
        }
        new Thread(Serve) { IsBackground = true, Name = "Release server" }.Start();
    }
    public static string Sha256(byte[] bytes)
    {
        using (SHA256 sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
    }
    public Release Publish(string version, string notes, byte[] setup)
    {
        Release release = new Release { Version = version, Notes = notes, Setup = setup,
            Checksums = Sha256(setup) + "  BetterIcon-" + version + "-Windows.exe\n" + new string('b', 64) + "  BetterIcon-" + version + "-macOS.dmg\n" };
        lock (Releases) Releases.Insert(0, release);
        LatestTag = "v" + version;
        return release;
    }
    void Serve()
    {
        while (true) {
            HttpListenerContext context;
            try { context = listener.GetContext(); }
            catch (HttpListenerException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (InvalidOperationException) { return; }
            ThreadPool.QueueUserWorkItem(delegate { try { Answer(context); } catch (HttpListenerException) { } catch (InvalidOperationException) { } });
        }
    }
    void Answer(HttpListenerContext context)
    {
        string path = context.Request.RawUrl;
        lock (asked) asked.Add(path);
        Reply reply = (Instead == null ? null : Instead(path)) ?? Own(path);
        HttpListenerResponse response = context.Response;
        response.StatusCode = reply.Status; response.KeepAlive = false; response.ContentLength64 = reply.Promised ?? reply.Body.Length;
        if (reply.Location != null) response.Headers["Location"] = reply.Location;
        int half = reply.Hold == null ? reply.Body.Length : reply.Body.Length / 2;
        response.OutputStream.Write(reply.Body, 0, half); response.OutputStream.Flush();
        if (reply.Hold != null) { reply.Hold.WaitOne(60000); response.OutputStream.Write(reply.Body, half, reply.Body.Length - half); }
        if (reply.Promised.HasValue) response.Abort(); else response.Close();
    }
    static Reply Text(string text) { return new Reply { Body = Encoding.UTF8.GetBytes(text) }; }
    Reply Own(string path)
    {
        string download = Project + "/releases/download/";
        if (path == Project + "/releases/latest") return new Reply { Status = 302, Location = Address + "/releases/tag/" + LatestTag };
        if (path.StartsWith(download, StringComparison.Ordinal)) return new Reply { Status = 302, Location = Root + "/files/" + path.Substring(download.Length) };
        Release[] releases; lock (Releases) releases = Releases.ToArray();
        if (path.StartsWith("/files/v", StringComparison.Ordinal)) {
            string[] parts = path.Substring(8).Split('/');
            Release release = releases.FirstOrDefault(item => item.Version == parts[0]);
            if (release != null && parts[1] == "SHA256SUMS.txt" && release.Checksums != null) return Text(release.Checksums);
            if (release != null && parts[1] == "BetterIcon-" + release.Version + "-Windows.exe") return new Reply { Body = release.Setup };
        }
        if (path.StartsWith(Project + "/releases.atom", StringComparison.Ordinal)) {
            int after = path.IndexOf("?after=v", StringComparison.Ordinal);
            int first = after < 0 ? 0 : Array.FindIndex(releases, item => item.Version == path.Substring(after + 8)) + 1;
            return Text(Feed(releases.Skip(first).Take(2)));
        }
        return new Reply { Status = 404 };
    }
    public static string Feed(IEnumerable<Release> releases)
    {
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<feed xmlns=\"http://www.w3.org/2005/Atom\" xml:lang=\"en-US\"><id>tag:github.com,2008:releases</id>" +
            String.Concat(releases.Select(item => "<entry><id>tag:github.com,2008:Repository/1458994419/v" + item.Version + "</id><title>BetterIcon " + item.Version +
                "</title><content type=\"html\">" + WebUtility.HtmlEncode(item.Notes) + "</content><author><name>Someone</name></author></entry>")) + "</feed>";
    }
    public void Dispose() { listener.Close(); }
}

// BetterIcon's own updates.
static class AppUpdateTests
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    static string Failure(Action action) { try { action(); return null; } catch (Exception error) { return error.GetType().Name + ": " + error.Message; } }
    static Version V(string text) { return ReleaseVersion.Parse(text); }
    static string Say(NoteBlock block)
    {
        return (block.Heading > 0 ? "h" + block.Heading + " " : "") + new string('*', block.Level) + String.Concat(block.Runs.Select(run =>
            (run.Bold ? "<b>" : "") + (run.Italic ? "<i>" : "") + (run.Code ? "<c>" : "") + run.Text + (run.Code ? "</c>" : "") + (run.Italic ? "</i>" : "") + (run.Bold ? "</b>" : "")));
    }
    // Each way of asking by itself: Windows' curl, and .NET where curl is missing or gets no answer.
    static ReleaseFeed Feed(string address, bool curl)
    {
        ReleaseFeed feed = new ReleaseFeed(address);
        typeof(ReleaseFeed).GetField("UseCurl", Instance).SetValue(feed, curl);
        typeof(ReleaseFeed).GetField("UseNet", Instance).SetValue(feed, !curl);
        return feed;
    }

    // ---- Versions, notes and the release pages ----------------------------------------------------------------------------
    public static void Reading(string root, Action<bool, string> check)
    {
        check(V("v1.37.0") == V("1.37.0.0") && V("1.37.0") > V("1.36.2") && V("1.36.10") > V("1.36.9") && V("1.36.2.1") > V("1.36.2") && V("2.0.0") > V("1.99.99") &&
            ReleaseVersion.Text(V("v1.37.0")) == "1.37.0" && ReleaseVersion.Text(V("1.36.2.1")) == "1.36.2.1" &&
            new[] { null, "", "1.37", "windows-v1.23.1", "v1.37.0-beta", "1.37.0 ", "v1.37.0\n", "1.2.3.4.5", "v123456.0.0" }.All(text => V(text) == null) &&
            ReleaseVersion.Running.Revision == 0 && ReleaseVersion.Text(ReleaseVersion.Running) == typeof(LauncherForm).Assembly.GetName().Version.ToString(3),
            "Versions are read from release tags, compared by number, and anything else is no version");

        // As GitHub shows a release, with the parts a list of news does not need.
        const string page = "<p>BetterIcon 9.1.0 does &amp; undoes.</p>\n<h2>What&#39;s new</h2>\n<ul>\n<li><strong>First.</strong> Uses <code>.pcraft</code> files\n  and a <a href=\"https://example.com/a?b=1&amp;c=2\" title=\"a > b\">link</a>.</li>\n" +
            "<li><p><strong>Second</strong>, <em>also</em> new.</p><ul><li>Deeper &lt;point&gt;</li></ul></li>\n</ul>\n<h3>On the Mac</h3><p>One line.<br>Another \u201Cline\u201D \u2026</p><script>alert('no')</script><!-- <p>hidden</p> -->\n" +
            "<h2>Downloads</h2><table><tr><td>Windows</td><td><a href=\"x\">BetterIcon-9.1.0-Windows.exe</a></td></tr></table><h2>Installation</h2><p>Run it.</p>";
        NoteBlock[] news = ReleaseNotes.WhatsNew(ReleaseNotes.Read(page));
        string[] said = news.Select(Say).ToArray();
        check(said.SequenceEqual(new[] { "*<b>First.</b> Uses <c>.pcraft</c> files and a link.", "*<b>Second</b>, <i>also</i> new.", "**Deeper <point>", "h3 On the Mac", "One line.", "Another \u201Cline\u201D \u2026" }),
            "What is new is the part of a release's notes under that heading, with its points and styles, and without downloads and installing (" + String.Join(" | ", said) + ")");
        check(ReleaseNotes.WhatsNew(ReleaseNotes.Read("<p>Only this.</p><h2>Installation</h2><p>Run it.</p>")).Select(Say).SequenceEqual(new[] { "Only this." }) &&
            ReleaseNotes.WhatsNew(ReleaseNotes.Read("<h2>What\u2019s New?</h2><p>A</p><h2>Thanks</h2><p>B</p>")).Select(Say).SequenceEqual(new[] { "A" }) &&
            ReleaseNotes.Read(null).Length == 0 && ReleaseNotes.Read("<p> \n </p><ul><li></li></ul>").Length == 0 && ReleaseNotes.Read("a < b <c title=\"never closed").Length == 1,
            "Notes without that heading are taken up to the part about installing, and empty or broken notes give nothing or plain words");
        // Windows reads about Windows first. Each point takes its own points along, and a list stays in its place.
        string[] order = ReleaseNotes.HereFirst(ReleaseNotes.Read("<p>0</p><ul><li><strong>Icons on the Mac.</strong> 1<ul><li>1a on Windows</li></ul></li><li><strong>The Windows window</strong>, as on the Mac. 2</li><li>On Linux too. Windows 3</li>" +
            "<li><strong>Everywhere.</strong> 4 on the Mac</li></ul><p>The Linux app</p><ul><li>5 macOS</li><li>6 macOS and Windows</li></ul><h3>macOS</h3><p>7</p><h4>More</h4><p>8</p><h3>Windows and macOS</h3><p>9</p>")).Select(block => block.Text).ToArray();
        check(order.SequenceEqual(new[] { "0", "The Windows window, as on the Mac. 2", "Everywhere. 4 on the Mac", "Icons on the Mac. 1", "1a on Windows", "On Linux too. Windows 3", "The Linux app", "6 macOS and Windows", "5 macOS", "Windows and macOS", "9" }),
            "Points that are only about the Mac or Linux come after the others of their list, and sections for those systems are left out (" + String.Join(" | ", order) + ")");
        ReleaseNote[] two = { new ReleaseNote { Version = V("9.1.0"), Blocks = news }, new ReleaseNote { Version = V("9.0.0"), Blocks = ReleaseNotes.Read("<ul><li>Older {news} \\ here, \U0001F600 \u2603</li></ul>") } };
        using (RichTextBox box = new RichTextBox()) {
            box.CreateControl();
            box.Rtf = ReleaseNotes.Rtf(two, "Segoe UI", 10F, Color.FromArgb(1, 2, 3), Color.FromArgb(4, 5, 6));
            string[] lines = box.Lines;
            bool texts = lines.SequenceEqual(new[] { "9.1.0", "\u2022\tFirst. Uses .pcraft files and a link.", "\u2022\tSecond, also new.", "\u2022\tDeeper <point>", "On the Mac", "One line.", "Another \u201Cline\u201D \u2026", "9.0.0",
                "\u2022\tOlder {news} \\ here, \U0001F600 \u2603" });
            Func<string, Font> font = words => { box.Select(box.Text.IndexOf(words, StringComparison.Ordinal), words.Length); return box.SelectionFont; };
            Func<string, Color> color = words => { box.Select(box.Text.IndexOf(words, StringComparison.Ordinal), words.Length); return box.SelectionColor; };
            check(texts, "The notes of several releases are written with each version above its news, newest first (" + String.Join(" | ", lines) + ")");
            check(font("First.").Bold && !font("Uses").Bold && font(".pcraft").Name == "Consolas" && font("also").Italic && font("9.0.0").Bold && font("9.0.0").Size > font("Uses").Size && Math.Abs(font("Uses").Size - 10F) < 0.3F &&
                color("Uses") == Color.FromArgb(1, 2, 3) && color("9.1.0") == Color.FromArgb(4, 5, 6),
                "Bold, italic and code words, the headings' size and the colors arrive in the text box");
            box.Rtf = ReleaseNotes.Rtf(two.Take(1).ToArray(), "Segoe UI", 10F, Color.Black, Color.Black);
            check(box.Lines[0].StartsWith("\u2022\tFirst.", StringComparison.Ordinal), "The notes of a single release need no version above them");
        }
        Pages(root, true, check);
        // Asked directly, this test is a new program on the network each time it is built, which a program that guards the
        // network asks the user about. So that way is checked only on request.
        if (!String.IsNullOrEmpty(Environment.GetEnvironmentVariable("BETTERICON_TEST_DIRECT"))) { Pages(root, false, check); Proxy(check); }
        check(Failure(() => new ReleaseFeed("https://github.com/BinziiBinzet/bettericon-craft-apps")) != null && Failure(() => new ReleaseFeed("http://example.com/x")) != null &&
            Failure(() => new ReleaseFeed("file:///c:/x")) != null && Failure(() => new ReleaseFeed("nowhere")) != null && new ReleaseFeed(null).Page == ReleaseFeed.ProjectPage && ReleaseFeed.ProjectPage.StartsWith("https://github.com/", StringComparison.Ordinal),
            "A fixture's feed must be on this computer, and without a fixture it is the project on GitHub, over HTTPS");
    }

    // A proxy that will not connect answers in its own name, before GitHub has shown any certificate. Not one word of that may be
    // taken for GitHub's: it could name a release, its checksum and its files. Nothing here reaches GitHub.
    static void Proxy(Action<bool, string> check)
    {
        List<string> taken = new List<string>(), asked = new List<string>();
        IWebProxy before = WebRequest.DefaultWebProxy;
        foreach (int status in new[] { 302, 304, 305, 308, 403, 404, 407, 502 }) {
            System.Net.Sockets.TcpListener proxy = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            proxy.Start();
            new Thread(delegate() {
                while (true) {
                    try {
                        using (System.Net.Sockets.TcpClient client = proxy.AcceptTcpClient()) using (Stream stream = client.GetStream()) {
                            StreamReader reader = new StreamReader(stream, Encoding.ASCII); string first = reader.ReadLine();
                            for (string line = first; !String.IsNullOrEmpty(line); line = reader.ReadLine()) { }
                            lock (asked) asked.Add(first);
                            byte[] answer = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + " No\r\nLocation: https://github.com/BinziiBinzet/bettericon-craft-apps/releases/tag/v99.0.0\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                            stream.Write(answer, 0, answer.Length);
                        }
                    }
                    catch (System.Net.Sockets.SocketException) { return; }
                    catch (InvalidOperationException) { return; }
                    catch (IOException) { }
                }
            }) { IsBackground = true }.Start();
            try {
                WebRequest.DefaultWebProxy = new WebProxy("http://127.0.0.1:" + ((IPEndPoint)proxy.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture));
                foreach (Func<ReleaseFeed, object> question in new Func<ReleaseFeed, object>[] { feed => feed.Latest(CancellationToken.None), feed => feed.SetupChecksum(V("9.3.0"), CancellationToken.None) ?? "none" })
                    try { taken.Add(status + ": " + question(Feed(null, false))); } catch (UnreachableException) { }
            }
            finally { WebRequest.DefaultWebProxy = before; proxy.Stop(); }
        }
        check(taken.Count == 0 && asked.Count >= 16 && asked.All(line => line.StartsWith("CONNECT github.com:443 ", StringComparison.Ordinal)),
            "What a proxy says when it does not connect is never taken for GitHub's answer (" + String.Join(", ", taken) + "; asked " + asked.Count + " times)");
    }

    static void Pages(string root, bool curl, Action<bool, string> check)
    {
        string way = curl ? " (curl)" : " (.NET)";
        CancellationToken none = CancellationToken.None;
        byte[] setup = Enumerable.Range(0, 300000).Select(index => (byte)(index * 7 + index / 251)).ToArray();
        using (ReleaseServer server = new ReleaseServer()) {
            foreach (string version in new[] { "9.0.0", "9.0.1", "9.1.0", "9.2.0", "9.3.0" }) server.Publish(version, "<h2>What's new</h2><ul><li>News of " + version + "</li></ul>", setup);
            ReleaseFeed feed = Feed(server.Address, curl);
            check(feed.Latest(none) == V("9.3.0") && server.Asked.SequenceEqual(new[] { ReleaseServer.Project + "/releases/latest" }), "The newest release is found with one request, without reading its page" + way);
            server.LatestTag = "windows-v9.9.9"; bool named = (Failure(() => feed.Latest(none)) ?? "").StartsWith("UnreachableException", StringComparison.Ordinal);
            server.LatestTag = "v9.2.0"; bool back = feed.Latest(none) == V("9.2.0");
            server.LatestTag = "v9.3.0";
            check(named && back, "A tag that is no version is no usable answer, and the release GitHub calls the latest counts, not the highest number" + way);
            string moved = null;
            server.Instead = path => path == ReleaseServer.Project + "/releases/latest" ? new ReleaseServer.Reply { Status = 301, Location = "/new/name/releases/latest" }
                : path == "/new/name/releases/latest" ? new ReleaseServer.Reply { Status = 302, Location = "/new/name/releases/tag/v9.3.0" } : null;
            moved = ReleaseVersion.Text(feed.Latest(none));
            server.Instead = path => new ReleaseServer.Reply { Status = 302, Location = "http://sign-in.example/releases/tag/v99.0.0" };
            string portal = Failure(() => feed.Latest(none));
            server.Instead = path => new ReleaseServer.Reply { Body = Encoding.ASCII.GetBytes("<html>Please sign in</html>") };
            string page = Failure(() => feed.Latest(none));
            server.Instead = path => new ReleaseServer.Reply { Status = 503 };
            string down = Failure(() => feed.Latest(none));
            server.Instead = null;
            check(moved == "9.3.0" && portal != null && page != null && down != null, "A project that moved is still found, and a network's sign-in page or an error is not taken for a release" + way);

            check(feed.SetupChecksum(V("9.3.0"), none) == ReleaseServer.Sha256(setup), "The published checksum of a release's Windows Setup is found, behind the redirect GitHub makes" + way);
            server.Releases[0].Checksums = new string('a', 64) + "  BetterIcon-9.3.0-macOS.dmg\n"; bool noSetup = feed.SetupChecksum(V("9.3.0"), none) == null;
            server.Releases[0].Checksums = null; bool noFile = feed.SetupChecksum(V("9.3.0"), none) == null;
            server.Releases[0].Checksums = ReleaseServer.Sha256(setup).ToUpperInvariant() + " *BetterIcon-9.3.0-Windows.exe\r\n";
            check(noSetup && noFile && feed.SetupChecksum(V("9.3.0"), none) == ReleaseServer.Sha256(setup), "A release without a Windows Setup or without checksums yet has none to offer" + way);

            server.Forget();
            ReleaseNote[] notes = feed.Notes(V("9.0.1"), V("9.3.0"), none);
            check(notes.Select(note => ReleaseVersion.Text(note.Version)).SequenceEqual(new[] { "9.3.0", "9.2.0", "9.1.0" }) && notes.All(note => note.Blocks.Length == 1 && note.Blocks[0].Text == "News of " + ReleaseVersion.Text(note.Version)) &&
                server.Asked.SequenceEqual(new[] { ReleaseServer.Project + "/releases.atom", ReleaseServer.Project + "/releases.atom?after=v9.2.0" }),
                "What is new since the running version covers every release in between, over as many pages as that takes" + way);
            check(feed.Notes(V("9.0.1"), V("9.2.0"), none).Select(note => ReleaseVersion.Text(note.Version)).SequenceEqual(new[] { "9.2.0", "9.1.0" }) && feed.Notes(V("1.0.0"), V("9.3.0"), none).Length == 5,
                "A release newer than the one GitHub calls the latest is left out, and a very old version ends with the first release" + way);
            List<string> refused = new List<string>();
            foreach (string bad in new[] { "<html>Not a feed</html>", "", "<!DOCTYPE feed [<!ENTITY x \"y\">]><feed xmlns=\"http://www.w3.org/2005/Atom\">&x;</feed>" }) {
                server.Instead = path => new ReleaseServer.Reply { Body = Encoding.UTF8.GetBytes(bad) };
                refused.Add(Failure(() => feed.Notes(V("9.0.0"), V("9.3.0"), none)));
            }
            server.Instead = null;
            check(refused.All(text => text != null), "A page that is no feed, an empty one and one with a document type are not read as notes" + way);

            string folder = Path.Combine(root, "update-download-" + (curl ? "curl" : "net"));
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "Setup.exe");
            AppUpdate update = new AppUpdate { Version = V("9.2.0"), FileName = ReleaseFeed.SetupName(V("9.2.0")), Sha256 = ReleaseServer.Sha256(setup) };
            List<long> steps = new List<long>(); long all = 0;
            feed.Download(update, file, (done, total) => { steps.Add(done); all = total; }, none);
            check(File.ReadAllBytes(file).SequenceEqual(setup) && all == setup.Length && steps.Last() == setup.Length && steps.SequenceEqual(steps.OrderBy(step => step)) && Directory.GetFiles(folder).Length == 1,
                "Setup is downloaded whole, with its progress, and leaves no other file" + way);
            File.Delete(file);
            // What is wrong with each, and that no file is left of it.
            Func<Func<string, ReleaseServer.Reply>, string> attempt = answer => {
                server.Instead = path => path.StartsWith("/files/", StringComparison.Ordinal) ? answer(path) : null;
                string failure = Failure(() => feed.Download(update, file, null, none));
                server.Instead = null;
                return Directory.GetFiles(folder).Length == 0 ? failure : null;
            };
            string changed = attempt(path => new ReleaseServer.Reply { Body = setup.Reverse().ToArray() }), cut = attempt(path => new ReleaseServer.Reply { Body = setup.Take(1000).ToArray(), Promised = setup.Length }),
                missing = attempt(path => new ReleaseServer.Reply { Status = 404 }), away = attempt(path => new ReleaseServer.Reply { Status = 302, Location = "http://elsewhere.example/Setup.exe" }),
                round = attempt(path => new ReleaseServer.Reply { Status = 302, Location = path }), huge = attempt(path => new ReleaseServer.Reply { Body = setup, Promised = 400L * 1024 * 1024 });
            check(changed != null && changed.Contains("checksum") && new[] { cut, missing, away, round }.All(text => text != null && text.StartsWith("UnreachableException", StringComparison.Ordinal)) && huge != null && huge.StartsWith("InvalidDataException", StringComparison.Ordinal),
                "A Setup that differs from its checksum, is cut short, missing, elsewhere or too large is refused and leaves no file" + way);
            using (ManualResetEvent hold = new ManualResetEvent(false)) using (CancellationTokenSource cancel = new CancellationTokenSource()) {
                server.Instead = path => path.StartsWith("/files/", StringComparison.Ordinal) ? new ReleaseServer.Reply { Body = setup, Hold = hold } : null;
                DateTime began = DateTime.UtcNow;
                string cancelled = Failure(() => feed.Download(update, file, (done, total) => { if (!cancel.IsCancellationRequested) cancel.CancelAfter(50); }, cancel.Token));
                server.Instead = null; hold.Set();
                check(cancelled != null && cancelled.StartsWith("OperationCanceledException", StringComparison.Ordinal) && DateTime.UtcNow - began < TimeSpan.FromSeconds(20) && Directory.GetFiles(folder).Length == 0,
                    "A download that is cancelled in the middle stops at once and leaves no file" + way);
            }
        }
        // The server is gone: nobody answers.
        ReleaseServer gone = new ReleaseServer(); string address = gone.Address; gone.Dispose();
        check((Failure(() => Feed(address, curl).Latest(none)) ?? "").StartsWith("UnreachableException", StringComparison.Ordinal), "Without a connection the check fails and says so" + way);
    }

    // ---- The window -------------------------------------------------------------------------------------------------------
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    internal static object Field(LauncherForm form, string name) { return typeof(LauncherForm).GetField(name, Instance).GetValue(form); }
    internal static void Set(LauncherForm form, string name, object value) { typeof(LauncherForm).GetField(name, Instance).SetValue(form, value); }
    internal static object Call(LauncherForm form, string name, params object[] arguments) { return typeof(LauncherForm).GetMethod(name, Instance).Invoke(form, arguments); }
    static UpdateDialog Dialog(LauncherForm form) { return (UpdateDialog)Field(form, "updateDialog"); }
    // A part of the dialog that is in it now: the choices, or what shows while it updates.
    static T Part<T>(LauncherForm form, string name) where T : Control { return Dialog(form) == null ? null : (T)Dialog(form).Controls.Find(name, true).FirstOrDefault(); }
    static string Words(LauncherForm form, string name) { Control part = Part<Control>(form, name); return part == null || !part.Visible ? null : part.Text; }
    static void Press(LauncherForm form, string name) { Part<Button>(form, name).PerformClick(); }
    internal static async Task<bool> Until(Func<bool> condition, double seconds)
    {
        for (DateTime end = DateTime.UtcNow.AddSeconds(seconds); !condition(); await Task.Delay(20)) if (DateTime.UtcNow > end) return false;
        return true;
    }
    // The name BetterIcon gives the one copy that runs with a configuration, as Program.Main makes it.
    internal static string InstanceName(string config)
    {
        string identity = System.Security.Principal.WindowsIdentity.GetCurrent().User.Value + "|" + Path.GetFullPath(config);
        using (SHA256 sha = SHA256.Create()) return "Local\\BetterIcon.Tray." + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(identity))).Replace("-", "");
    }
    // Whatever the person at this computer does meanwhile, BetterIcon's window is the one in front.
    static LauncherContext InFront(LauncherForm form) { Set(form, "foregroundWindow", new Func<IntPtr>(() => form.Handle)); return new LauncherContext(form); }
    // One run of the tray, with the mutex and the event by which Setup finds it. The script runs once the apps are read and, with a
    // feed, GitHub's stand-in has been asked. It ends with true when BetterIcon is to close by itself. A script that does not end is
    // ended with everything it opened.
    internal static void Session(string source, FixtureConfig fixture, bool hidden, Func<LauncherForm, Task<bool>> script)
    {
        Exception failure = null;
        string name = InstanceName(fixture.ConfigPath); bool first;
        using (Mutex own = new Mutex(true, name, out first)) {
            if (!first) throw new Exception("Another test copy with this configuration runs.");
            try {
                using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset))
                using (EventWaitHandle stop = new EventWaitHandle(false, EventResetMode.AutoReset))
                using (EventWaitHandle installStop = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".InstallStop"))
                using (LauncherForm form = new LauncherForm(source, fixture, hidden, show, stop, installStop))
                using (LauncherContext context = InFront(form))
                using (System.Windows.Forms.Timer turn = new System.Windows.Forms.Timer { Interval = 20 }) {
                    DateTime end = DateTime.UtcNow.AddSeconds(300); bool started = false;
                    // An error in an event handler would open .NET's own box, which waits for ever. WinForms forgets the handler
                    // with each run of the message loop.
                    Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e) { if (failure == null) failure = new Exception("An event handler failed.", e.Exception); end = DateTime.MinValue; };
                    Func<Task> drive = async delegate {
                        bool closes = false;
                        try { closes = await script(form); }
                        catch (Exception error) { failure = error; }
                        if (closes && failure == null) { end = DateTime.UtcNow.AddSeconds(60); return; }
                        while (Dialog(form) != null) { Dialog(form).DialogResult = DialogResult.Cancel; await Task.Delay(50); }
                        stop.Set();
                    };
                    turn.Tick += delegate {
                        if (DateTime.UtcNow > end) {
                            turn.Stop(); if (failure == null) failure = new Exception("A check did not end in time.");
                            context.ExitThread(); return;
                        }
                        if (started || (bool)Field(form, "busy") || Field(form, "catalog") == null || (fixture.UpdateFeed != null && (Field(form, "updateTimer") == null || !((Task)Field(form, "updateCheck")).IsCompleted))) return;
                        // Set first: a script that handles events before its first pause would be started again.
                        started = true;
                        var ignored = drive();
                    };
                    turn.Start(); Application.Run(context);
                }
            }
            finally { own.ReleaseMutex(); }
        }
        if (failure != null) throw failure;
    }
    internal static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    static string[] Events(FixtureConfig fixture)
    {
        string log = Path.Combine(fixture.StateDirectory, "tray-events.jsonl");
        for (int attempt = 0; ; attempt++) {
            try { return !File.Exists(log) ? new string[0] : File.ReadAllLines(log).Select(line => (string)Json.Deserialize<Dictionary<string, object>>(line)["Event"]).ToArray(); }
            catch (IOException) { if (attempt > 40) throw; Thread.Sleep(25); }
        }
    }
    static async Task Ask(LauncherForm form)
    {
        Call(form, "CheckForAppUpdate");
        if (!await Until(() => ((Task)Field(form, "updateCheck")).IsCompleted, 60)) throw new Exception("The update check did not end.");
    }
    // As a click on the note. It returns at once: the dialog it opens runs until it is closed.
    static async Task Open(LauncherForm form, string note = "updateNote")
    {
        LinkLabel link = (LinkLabel)Field(form, note); Exception failure = null;
        form.BeginInvoke(new Action(delegate {
            try { typeof(LinkLabel).GetMethod("OnLinkClicked", Instance).Invoke(link, new object[] { new LinkLabelLinkClickedEventArgs(link.Links[0]) }); }
            catch (TargetInvocationException error) { failure = error.InnerException; }
        }));
        if (!await Until(() => failure != null || (Dialog(form) != null && Dialog(form).Visible && Field(form, "updateAsking") == null), 30) || failure != null)
            throw new Exception("The update dialog did not open (busy " + Field(form, "busy") + ", update " + (Field(form, "appUpdate") != null) + ", dialog " + (Dialog(form) != null) + ", asking " + (Field(form, "updateAsking") != null) + ", ready " + typeof(LauncherForm).GetProperty("UpdateReady", Instance).GetValue(form, null) + ", covered " + typeof(LauncherForm).GetProperty("DialogOpen", Instance).GetValue(form, null) +
                ", enabled " + form.Enabled + ", visible " + form.Visible + ", " + String.Join(",", form.OwnedForms.Select(item => item.GetType().Name + " " + item.Text + " " + item.Visible)) + ").", failure);
    }
    static async Task Closed(LauncherForm form) { if (!await Until(() => Dialog(form) == null, 20)) throw new Exception("The update dialog did not close."); await Task.Delay(50); }
    internal static Preferences Saved(FixtureConfig fixture) { return Json.Deserialize<Preferences>(File.ReadAllText(Path.Combine(fixture.StateDirectory, "tray-preferences.json"))); }
    internal static FixtureConfig Fixture(string root, string name, string feed)
    {
        string folder = Path.Combine(root, "update-" + name), links = Path.Combine(folder, "links"), state = Path.Combine(folder, "state"), config = Path.Combine(folder, "fixture.json");
        Directory.CreateDirectory(links); Directory.CreateDirectory(state);
        // As a version before this one wrote it: nothing about updates.
        File.WriteAllText(Path.Combine(state, "tray-preferences.json"), "{\"IconSize\":48,\"Hotkey\":{\"Enabled\":false}}");
        FixtureConfig fixture = new FixtureConfig { ShortcutDirectory = new[] { links }, StateDirectory = state, KeepOpenForAutomation = true, UpdateFeed = feed, InstalledCopy = true };
        File.WriteAllText(config, Json.Serialize(fixture));
        fixture.ConfigPath = config;
        return fixture;
    }
    static string Failed(string version, string reason) { return String.Format(UpdateTexts.DownloadFailed, version, reason); }
    static bool IsSetup(string path) { return path.StartsWith("/files/", StringComparison.Ordinal) && path.EndsWith(".exe", StringComparison.Ordinal); }

    public static void Run(string root, string source, Action<bool, string> check)
    {
        Reading(root, check);
        byte[] setup = File.ReadAllBytes(Path.Combine(root, "SetupStandIn.exe"));
        using (ReleaseServer server = new ReleaseServer()) {
            foreach (string version in new[] { "0.0.9", "9.1.0", "9.2.0", "9.3.0" })
                server.Publish(version, "<h2>What's new</h2><ul><li><strong>News</strong> of " + version + "</li></ul><h2>Downloads</h2><p>None</p>", setup);
            Offering(root, source, server, check);
            Choosing(root, source, server, check);
            Updating(root, source, server, check);
            Afterwards(root, source, server, check);
        }
    }

    // The note beside the version, and the Settings page.
    static void Offering(string root, string source, ReleaseServer server, Action<bool, string> check)
    {
        string running = ReleaseVersion.Text(ReleaseVersion.Running), latest = ReleaseServer.Project + "/releases/latest", sums = ReleaseServer.Project + "/releases/download/v9.3.0/SHA256SUMS.txt";
        FixtureConfig fixture = Fixture(root, "offer", server.Address);
        server.Forget();
        Session(source, fixture, false, async form => {
            UpdateTag note = (UpdateTag)Field(form, "updateNote"), other = (UpdateTag)Field(form, "settingsUpdateNote");
            LinkLabel versionLink = (LinkLabel)Field(form, "appVersion"); ToolTip tips = (ToolTip)Field(form, "appearanceTips");
            TabControl pages = (TabControl)Field(form, "pages"); Label status = (Label)Field(form, "status");
            Preferences live = (Preferences)Field(form, "preferences");
            Func<string, SettingsPage.Row> row = name => SettingsPage.Any(form, name);
            check(live.CheckForUpdates && server.Asked.Take(2).SequenceEqual(new[] { latest, sums }) && server.Asked.Count(path => path.Contains("releases.atom")) == 2 && !server.Asked.Any(IsSetup),
                "A start looks for a newer BetterIcon by itself, also with settings from before there was a choice, and downloads nothing (" + String.Join(" ", server.Asked) + ")");

            form.ShowManager(); pages.SelectedIndex = 1; Application.DoEvents();
            Control foot = note.Parent;
            Func<bool> placed = () => note.Visible && note.Text == "Update available" && foot == versionLink.Parent && note.Left >= versionLink.Right && note.Left - versionLink.Right <= 30 &&
                note.Right <= ((Control)Field(form, "appearanceModeButton")).Left && note.Top >= 0 && note.Bottom <= foot.ClientSize.Height && Math.Abs(note.Top + note.Height / 2 - versionLink.Top - versionLink.Height / 2) <= 3;
            bool wide = placed(); Size before = form.Size;
            form.Size = new Size(790, 570); Application.DoEvents(); bool narrow = form.Width == 790 && placed();
            form.Size = before; Application.DoEvents();
            check(wide && narrow, "The note stands right after the version at the foot of Manage Icons, also in the smallest window (" + note.Bounds + " after " + versionLink.Bounds + ")");
            AppearancePalette palette = (AppearancePalette)Field(form, "appearancePalette");
            using (Bitmap image = new Bitmap(note.Width, note.Height)) {
                note.DrawToBitmap(image, new Rectangle(Point.Empty, note.Size));
                Color side = image.GetPixel(note.Width / 2, 2), corner = image.GetPixel(0, 0); AccessibleObject link = note.AccessibilityObject.GetChild(0);
                check(side.ToArgb() == palette.Accent.ToArgb() && corner.ToArgb() == foot.BackColor.ToArgb() && note.LinkColor == palette.AccentText && AppAppearance.Contrast(note.LinkColor, palette.Accent) >= 4.5 &&
                    link != null && link.Role == AccessibleRole.Link && link.Name == "Update available" && tips.GetToolTip(note).Contains("9.3.0") && note.AccessibleDescription == tips.GetToolTip(note) && note.TabStop,
                    "It is a filled tag in the theme's accent color with readable words, a link to assistive technology, and its tooltip names the new version (" + side + " on " + corner + ", words " + note.LinkColor + ", " + (link == null ? "no link" : link.Role + " " + link.Name) + ")");
            }
            SettingsPage.Open(form); Application.DoEvents();
            Control settingsVersion = (Control)Field(form, "appSettingsVersion");
            check(other.Visible && other.Text == note.Text && other.Parent == settingsVersion.Parent && other.Left >= settingsVersion.Right && other.Right <= other.Parent.ClientSize.Width && tips.GetToolTip(other) == tips.GetToolTip(note),
                "The Settings page has the note beside its version too");
            // The button before the switch, and what the row says of the last answer.
            Func<Button> step = () => row("CheckForUpdatesSetting").Beside; Func<string> said = () => row("CheckForUpdatesSetting").Hint.Text;
            check(row("CheckForUpdatesSetting").Checked && row("CheckForUpdatesSetting").Text == "Check for updates" && said() == "Version 9.3.0 is out." && step().Text == "What's new..." && step().Enabled && tips.GetToolTip(step()) == UpdateTexts.VersionTip && step().AccessibleDescription == UpdateTexts.VersionTip,
                "Settings has one row for updates: the switch, which is on, what was found, and the button for what's new before the switch (" + said() + ", " + step().Text + ")");

            // The switch.
            server.Forget();
            row("CheckForUpdatesSetting").PerformClick(); Application.DoEvents();
            Set(form, "nextUpdateCheck", DateTime.MinValue); await Ask(form); await Task.Delay(300);
            bool off = !row("CheckForUpdatesSetting").Checked && !live.CheckForUpdates && !Saved(fixture).CheckForUpdates && !other.Visible && step().Text == "Check now" && !step().Enabled &&
                said() == "" && status.Text == UpdateTexts.Off && server.Asked.Length == 0;
            SettingsPage.Close(form); pages.SelectedIndex = 1; Application.DoEvents();
            off = off && !note.Visible;
            row("CheckForUpdatesSetting").PerformClick();
            bool on = await Until(() => note.Visible, 60) && live.CheckForUpdates && Saved(fixture).CheckForUpdates && server.Asked.Length >= 2 && status.Text == UpdateTexts.On;
            check(off, "Turned off, BetterIcon asks nobody, offers nothing, and remembers it");
            check(on, "Turned on again, it looks at once");

            // What GitHub may say.
            Func<double> next = () => ((DateTime)Field(form, "nextUpdateCheck") - DateTime.UtcNow).TotalMinutes;
            double usual = next();
            server.Instead = path => new ReleaseServer.Reply { Status = 503 }; await Ask(form);
            bool quiet = said() == "Version 9.3.0 is out." && step().Text == "What's new..." && note.Visible && next() < 16 && next() > 14 && usual > 230 && usual <= 240;
            server.Instead = null;
            string published = server.Releases[0].Checksums;
            server.Releases[0].Checksums = null; await Ask(form);
            bool early = said() == "Version 9.3.0 is out, but can't be installed yet." && !note.Visible && step().Text == "Check now" && next() < 16;
            server.Releases[0].Checksums = published;
            server.LatestTag = "v0.0.9"; await Ask(form);
            bool current = said() == "You have the latest version." && !note.Visible && step().Text == "Check now" && step().Enabled && next() > 230;
            server.LatestTag = "v9.3.0"; await Ask(form);
            check(quiet && early && current && note.Visible, "Without an answer the last one stands, a release whose files are not all there is not offered, both are asked about again sooner, and an older release is no update (" +
                quiet + ", " + early + ", " + current + ")");
            // On a display scaled to 200% the words are twice as wide, and the window as narrow as it gets.
            SettingsPage.Close(form); pages.SelectedIndex = 1;
            Font usualFont = form.Font; Size usualSize = form.Size; string whole = versionLink.Text; AutoScaleMode scaling = form.AutoScaleMode;
            // Only the words grow: a form that is open would scale itself along with them.
            form.AutoScaleMode = AutoScaleMode.None;
            using (Graphics canvas = form.CreateGraphics()) form.Font = new Font(usualFont.FontFamily, usualFont.SizeInPoints * 192F / canvas.DpiX);
            form.Size = new Size(790, 570); Application.DoEvents();
            Control gear = (Control)Field(form, "manageSettings"); Rectangle gearPlace = pages.SelectedTab.RectangleToClient(gear.RectangleToScreen(gear.ClientRectangle));
            bool large = placed() && versionLink.Text == "BetterIcon " + running && pages.SelectedTab.ClientRectangle.Contains(gearPlace) && note.Width == note.GetPreferredSize(Size.Empty).Width;
            string sizes = "note " + note.Bounds + ", gear " + gearPlace + " in " + pages.SelectedTab.ClientRectangle + ", \"" + versionLink.Text + "\"";
            form.Font = usualFont; form.Size = usualSize; form.AutoScaleMode = scaling; Application.DoEvents();
            check(whole == "Better Icon for ArtCraft version " + running && large && versionLink.Text == whole && placed(), "Where the words are twice as large, the version takes its short form beside the note, and the buttons stay in the window (" + sizes + ")");
            // Both turns of the switch while GitHub still owes an answer.
            using (ManualResetEvent hold = new ManualResetEvent(false)) {
                server.Instead = path => { if (path == latest) hold.WaitOne(60000); return null; };
                Call(form, "CheckForAppUpdate"); await Task.Delay(400);
                bool asking = Field(form, "updateAsking") != null;
                row("CheckForUpdatesSetting").PerformClick(); server.Forget();
                bool dropped = await Until(() => ((Task)Field(form, "updateCheck")).IsCompleted, 10) && Field(form, "appUpdate") == null && !note.Visible;
                hold.Set(); server.Instead = null; await Task.Delay(300);
                check(asking && dropped && server.Asked.Length == 0 && !note.Visible, "Turning the switch off ends a question that is under way, and nothing more is asked");
                row("CheckForUpdatesSetting").PerformClick(); await Until(() => note.Visible, 60);
            }
            // Check now, before the switch while there is nothing new: GitHub is asked at once, and the status line says what it
            // found.
            SettingsPage.Open(form); server.LatestTag = "v0.0.9"; await Ask(form); Application.DoEvents();
            bool nowOffered = step().Enabled && step().Text == "Check now" && tips.GetToolTip(step()) == UpdateTexts.CheckNowTip && step().AccessibleDescription == UpdateTexts.CheckNowTip;
            Func<Task<string>> pressNow = async () => {
                SettingsPage.Row.Press(step()); Application.DoEvents();
                await Until(() => ((Task)Field(form, "updateCheck")).IsCompleted && Field(form, "updateAsking") == null, 30);
                return status.Text;
            };
            server.Forget();
            string latestSaid = await pressNow(); bool askedNow = server.Asked.Contains(latest);
            server.Instead = path => new ReleaseServer.Reply { Status = 503 };
            string silentSaid = await pressNow(), silentLine = said(); server.Instead = null;
            server.LatestTag = "v9.3.0";
            string foundSaid = await pressNow(), foundStep = step().Text;
            check(nowOffered && askedNow && latestSaid == "You have the latest version." && silentSaid == UpdateTexts.NoAnswer && silentLine == "Couldn't reach GitHub." && foundSaid == "Version 9.3.0 is out." && foundStep == "What's new..." && other.Visible && next() > 230,
                "Check now asks GitHub at once and says on the status line what it found. With a new version it makes way for What's new... (" + latestSaid + " / " + silentSaid + " / " + silentLine + " / " + foundSaid + " / " + foundStep + ")");
            // While it asks it says so, and another press asks nothing more. With the checks off it can't be pressed.
            server.LatestTag = "v0.0.9"; await Ask(form);
            using (ManualResetEvent held = new ManualResetEvent(false)) {
                server.Instead = path => { if (path == latest) held.WaitOne(60000); return null; };
                server.Forget(); SettingsPage.Row.Press(step()); await Task.Delay(400); Application.DoEvents();
                bool nowWaits = step().Text == UpdateTexts.CheckNowBusy && status.Text == UpdateTexts.Checking && step().Enabled;
                SettingsPage.Row.Press(step()); await Task.Delay(300);
                int questions = server.Asked.Count(path => path == latest);
                held.Set(); server.Instead = null;
                bool nowDone = await Until(() => step().Text == UpdateTexts.CheckNowButton && status.Text == "You have the latest version.", 30);
                row("CheckForUpdatesSetting").PerformClick(); Application.DoEvents();
                bool offNow = !step().Enabled && step().Text == "Check now" && said() == ""; server.LatestTag = "v9.3.0";
                row("CheckForUpdatesSetting").PerformClick(); await Until(() => other.Visible, 60);
                check(nowWaits && questions == 1 && nowDone && offNow, "While Check now asks it says Checking... and the status line says so, a second press asks nothing more, and with the checks off it can't be pressed (" +
                    nowWaits + ", " + questions + ", " + nowDone + ", " + offNow + ")");
            }
            SettingsPage.Close(form);
            return false;
        });
        // Without a feed a fixture asks nobody.
        fixture = Fixture(root, "none", null);
        using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset)) using (EventWaitHandle stop = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (LauncherForm form = new LauncherForm(source, fixture, true, show, stop)) {
            Call(form, "StartUpdateChecks"); Call(form, "CheckForAppUpdate");
            check(Field(form, "updateTimer") == null && Field(form, "updateFeed") == null, "A test copy without a feed of its own never looks for updates");
            // Closing ends its timers, which a window without a handle would keep.
            if (form.Handle != IntPtr.Zero) Call(form, "ExitLauncher");
        }
    }

    // What is new, and the choices.
    static void Choosing(string root, string source, ReleaseServer server, Action<bool, string> check)
    {
        string running = ReleaseVersion.Text(ReleaseVersion.Running);
        server.Forget();
        // With the window's own rule that it hides when the focus leaves it.
        FixtureConfig fixture = Fixture(root, "choose", server.Address); fixture.KeepOpenForAutomation = false;
        Session(source, fixture, false, async form => {
            UpdateTag note = (UpdateTag)Field(form, "updateNote"); TabControl pages = (TabControl)Field(form, "pages"); Label status = (Label)Field(form, "status");
            Preferences live = (Preferences)Field(form, "preferences");
            Call(form, "ShowSettings"); form.Activate(); Application.DoEvents();
            await Open(form);
            await Task.Delay(600);
            RichTextBox notes = Part<RichTextBox>(form, "UpdateNotes");
            check(Dialog(form).Text == "BetterIcon update" && Words(form, "UpdateHeading") == "BetterIcon 9.3.0 is available" && Words(form, "UpdateSince") == "You have " + running + ". What's new since your version:" &&
                notes.Visible && notes.ReadOnly && notes.Lines.SequenceEqual(new[] { "9.3.0", "•\tNews of 9.3.0", "9.2.0", "•\tNews of 9.2.0", "9.1.0", "•\tNews of 9.1.0" }) && notes.ForeColor == ((AppearancePalette)Field(form, "appearancePalette")).Text,
                "Clicking the note shows what is new in every version since the running one, newest first (" + String.Join(" | ", notes.Lines) + ")");
            Button now = Part<Button>(form, "UpdateNow"), later = Part<Button>(form, "UpdateLater"), skip = Part<Button>(form, "UpdateSkip");
            check(now.Text == "Update now" && later.Text == "Later" && skip.Text == "Skip this update" && new[] { now, later, skip }.All(button => button.Visible && button.Enabled && !String.IsNullOrEmpty(button.AccessibleDescription)) &&
                Dialog(form).AcceptButton == now && Dialog(form).CancelButton == later && Dialog(form).ActiveControl == now && Part<Control>(form, "UpdateCancel") == null && skip.Right < now.Left && now.Right < later.Left,
                "It offers to update now, later or to skip this update");
            bool stayed = form.Visible;
            Press(form, "UpdateLater"); await Closed(form);
            check(stayed && form.Visible && pages.SelectedIndex == 1 && note.Visible && Saved(fixture).SkippedUpdate == null, "The window stays behind the dialog, and Later leaves the note where it is (" + stayed + ", " + form.Visible + ", " + pages.SelectedIndex + ", " + note.Visible + ")");
            await Open(form); Dialog(form).Close(); await Closed(form);
            await Open(form); typeof(Form).GetMethod("ProcessDialogKey", Instance).Invoke(Dialog(form), new object[] { Keys.Escape }); await Closed(form);
            bool closed = note.Visible && Saved(fixture).SkippedUpdate == null;
            await Open(form); Press(form, "UpdateSkip"); await Closed(form);
            SettingsPage.Row row = SettingsPage.Any(form, "CheckForUpdatesSetting");
            check(closed && !note.Visible && live.SkippedUpdate == "9.3.0" && Saved(fixture).SkippedUpdate == "9.3.0" && status.Text == "Skipped BetterIcon 9.3.0. Settings still offers it." &&
                row.Beside.Text == "What's new..." && row.Beside.Enabled && row.Hint.Text == "You skipped version 9.3.0.",
                "Closing the dialog decides nothing. Skip this update takes the note away and remembers the version, and Settings still offers it");
            return false;
        });
        fixture.KeepOpenForAutomation = true;
        check(Events(fixture).Contains("Update offered: 9.3.0") && !server.Asked.Any(IsSetup), "Looking at an update downloads nothing");

        // The next start.
        Session(source, fixture, true, async form => {
            UpdateTag note = (UpdateTag)Field(form, "updateNote"); Label status = (Label)Field(form, "status"); Preferences live = (Preferences)Field(form, "preferences");
            Call(form, "ShowSettings"); Application.DoEvents();
            Func<SettingsPage.Row> row = () => SettingsPage.Any(form, "CheckForUpdatesSetting");
            bool skipped = !note.Visible && row().Beside.Text == "What's new..." && row().Hint.Text == "You skipped version 9.3.0.";
            server.Publish("9.4.0", "<h2>What's new</h2><p>News of 9.4.0</p>", new byte[] { 1 }); await Ask(form);
            bool newer = note.Visible && row().Hint.Text == "Version 9.4.0 is out.";
            await Open(form);
            bool both = Part<RichTextBox>(form, "UpdateNotes").Lines.Take(3).SequenceEqual(new[] { "9.4.0", "News of 9.4.0", "9.3.0" });
            Dialog(form).Close(); await Closed(form);
            server.Releases.RemoveAt(0); server.LatestTag = "v9.3.0"; await Ask(form);
            check(skipped && newer && both && !note.Visible, "A skipped version stays skipped after a restart, and a newer one is offered with what is new in both (" + skipped + ", " + newer + ", " + both + ")");
            // A skip is undone where Settings offers the version.
            form.BeginInvoke(new Action(delegate { SettingsPage.Row.Press(row().Beside); }));
            await Until(() => Dialog(form) != null && Dialog(form).Visible && Field(form, "updateAsking") == null, 30);
            bool named = Words(form, "UpdateSkip") == "Stop skipping" && Words(form, "UpdateLater") == "Close" && Part<Button>(form, "UpdateLater").AccessibleDescription == "Closes this. BetterIcon 9.3.0 stays skipped.";
            typeof(Form).GetMethod("ProcessDialogKey", Instance).Invoke(Dialog(form), new object[] { Keys.Escape }); await Closed(form);
            bool still = !note.Visible && live.SkippedUpdate == "9.3.0";
            form.BeginInvoke(new Action(delegate { SettingsPage.Row.Press(row().Beside); }));
            await Until(() => Dialog(form) != null && Dialog(form).Visible && Field(form, "updateAsking") == null, 30);
            Press(form, "UpdateSkip"); await Closed(form);
            check(named && still && note.Visible && live.SkippedUpdate == null && Saved(fixture).SkippedUpdate == null && status.Text == "BetterIcon 9.3.0 is offered again.",
                "What's new... in Settings opens a skipped version. Escape leaves it skipped, and Stop skipping offers it beside the version again (" + named + ", " + still + ")");

            // The offer changes while the dialog is open: it is asked for again as the dialog opens and before a download.
            server.Publish("9.4.0", "<h2>What's new</h2><p>News of 9.4.0</p>", new byte[] { 1 });
            await Open(form);
            bool replaced = await Until(() => Words(form, "UpdateHeading") == "BetterIcon 9.4.0 is available", 10) && Words(form, "UpdateMessage") == "BetterIcon 9.4.0 has come out meanwhile, so this now offers that one." && Part<RichTextBox>(form, "UpdateNotes").Lines[0] == "9.4.0";
            server.Releases.RemoveAt(0); server.LatestTag = "v0.0.9";
            Press(form, "UpdateNow");
            bool gone = await Until(() => Words(form, "UpdateHeading") == "BetterIcon 9.4.0 is no longer offered", 30) && !Part<Button>(form, "UpdateNow").Visible && !Part<Button>(form, "UpdateSkip").Visible && Words(form, "UpdateLater") == "Close";
            Press(form, "UpdateLater"); await Closed(form);
            check(replaced && gone && !note.Visible && !server.Asked.Any(IsSetup), "A release that comes out meanwhile takes the offer's place, and one that was withdrawn is not downloaded (" + replaced + ", " + gone + ")");
            server.LatestTag = "v9.3.0";
            // The notes may be missing while the rest is there.
            server.Instead = path => path.Contains("releases.atom") ? new ReleaseServer.Reply { Status = 500 } : null; await Ask(form);
            await Open(form);
            bool unread = note.Visible && await Until(() => Words(form, "UpdateNotesState") == UpdateTexts.NotesFailed, 10) && Words(form, "UpdateNotes") == null && Part<Button>(form, "UpdateNow").Visible;
            server.Instead = null; Dialog(form).Close(); await Closed(form);
            await Open(form); bool read = await Until(() => Words(form, "UpdateNotesState") == null, 10) && Part<RichTextBox>(form, "UpdateNotes").Lines[0] == "9.3.0"; Dialog(form).Close(); await Closed(form);
            check(unread && read, "An update whose notes cannot be read is offered all the same, and they are asked for again (" + unread + ", " + read + ")");
            return false;
        });

        // A copy that Setup did not install.
        fixture = Fixture(root, "zip", server.Address); fixture.InstalledCopy = false; server.Forget();
        Session(source, fixture, false, async form => {
            await Open(form);
            bool told = Words(form, "UpdateMessage") == UpdateTexts.NotBySetup && Part<Button>(form, "UpdateNow").Text == "Open download page";
            Press(form, "UpdateNow"); await Closed(form);
            check(told && Events(fixture).Contains("Page opened: " + server.Address + "/releases/tag/v9.3.0") && !server.Asked.Any(IsSetup), "A copy that Setup did not install says so and opens the release's page instead");
            return false;
        });
    }

    // Update now, with a stand-in for Setup that does what it is told (SetupStandIn in Test-TrayUI.ps1).
    static void Updating(string root, string source, ReleaseServer server, Action<bool, string> check)
    {
        string receipt = Path.Combine(root, "setup-receipt.txt");
        FixtureConfig fixture = Fixture(root, "update", server.Address);
        string state = fixture.StateDirectory, updates = Path.Combine(state, "updates"), handover = UpdateHandover.PathIn(state);
        Environment.SetEnvironmentVariable("BETTERICON_TEST_SETUP_RECEIPT", receipt); Environment.SetEnvironmentVariable("BETTERICON_TEST_SETUP_CONFIG", fixture.ConfigPath);
        Environment.SetEnvironmentVariable("BETTERICON_TEST_SETUP_HELPER", Path.Combine(root, "BetterIcon-Tray.exe"));
        Action<string> mode = name => Environment.SetEnvironmentVariable("BETTERICON_TEST_SETUP_MODE", name);
        Func<string[]> received = () => File.Exists(receipt) ? File.ReadAllLines(receipt) : new string[0];
        Func<bool> clean = () => !File.Exists(handover) && (!Directory.Exists(updates) || Directory.GetDirectories(updates).Length == 0);
        byte[] setup = server.Releases[0].Setup, stranger = File.ReadAllBytes(Path.Combine(root, "LaunchProbe.exe"));
        string running = ReleaseVersion.Text(ReleaseVersion.Running);
        Session(source, fixture, false, async form => {
            Label status = (Label)Field(form, "status");
            Func<bool> choosing = () => Dialog(form) != null && Part<Button>(form, "UpdateNow") != null && Part<Button>(form, "UpdateNow").Visible && !Dialog(form).Working;
            // Update now, and what the dialog says once it offers the choices again.
            Func<Task<string>> attempt = async delegate { Press(form, "UpdateNow"); if (!await Until(choosing, 60)) throw new Exception("The choices did not come back."); return Words(form, "UpdateMessage"); };
            Call(form, "ShowSettings"); Application.DoEvents();
            await Open(form);
            using (ManualResetEvent hold = new ManualResetEvent(false)) {
                // Three ways to stop a download half way. Each brings the choices back.
                foreach (string way in new[] { "its button", "Escape", "the dialog's X" }) {
                    server.Instead = path => IsSetup(path) ? new ReleaseServer.Reply { Body = setup, Hold = hold } : null;
                    Press(form, "UpdateNow");
                    bool loading = await Until(() => { ProgressBar bar = Part<ProgressBar>(form, "UpdateProgress"); return bar != null && bar.Style == ProgressBarStyle.Blocks && bar.Value >= 490 && bar.Value <= 510; }, 30);
                    string step = Words(form, "UpdateStep") ?? "";
                    bool asked = Part<Button>(form, "UpdateNow") == null && Words(form, "UpdateCancel") == "Cancel" && step.StartsWith("Downloading BetterIcon 9.3.0: ", StringComparison.Ordinal) && step.EndsWith(" of " + (setup.Length + 512) / 1024 + " KB", StringComparison.Ordinal);
                    if (way == "its button") Press(form, "UpdateCancel");
                    else if (way == "Escape") typeof(Form).GetMethod("ProcessDialogKey", Instance).Invoke(Dialog(form), new object[] { Keys.Escape });
                    else Dialog(form).Close();
                    bool back = await Until(choosing, 20) && Dialog(form).Visible && Words(form, "UpdateMessage") == null && await Until(clean, 15) && !(bool)Field(form, "busy");
                    check(loading && asked && back, "A download shows how far it is, and " + way + " stops it and brings the choices back (" + step + ", " + loading + ", " + asked + ", " + back + ")");
                    server.Instead = null;
                }
                hold.Set();
            }
            // Windows asks every window whether it may shut down, which closes a dialog, and then another program keeps it from that.
            using (ManualResetEvent hold = new ManualResetEvent(false)) {
                server.Instead = path => IsSetup(path) ? new ReleaseServer.Reply { Body = setup, Hold = hold } : null;
                Press(form, "UpdateNow");
                bool loading = await Until(() => (Words(form, "UpdateStep") ?? "").Contains(" of "), 30);
                SendMessage(Dialog(form).Handle, 0x0011, IntPtr.Zero, IntPtr.Zero); SendMessage(Dialog(form).Handle, 0x0016, IntPtr.Zero, IntPtr.Zero);
                bool closed = await Until(() => Dialog(form) == null, 15);
                hold.Set(); server.Instead = null;
                bool over = await Until(() => clean() && Events(fixture).Last() == "Update ended: cancelled", 15);
                check(loading && closed && over && received().Length == 0 && !(bool)Field(form, "busy") && ((ContextMenuStrip)Field(form, "trayMenu")).Enabled, "A download ends with its dialog, also when Windows closes that (" + loading + ", " + closed + ", " + over + ")");
                await Open(form);
            }
            server.Instead = path => IsSetup(path) ? new ReleaseServer.Reply { Body = setup.Reverse().ToArray() } : null;
            string changed = await attempt(), heard = Part<Button>(form, "UpdateNow").AccessibleDescription;
            server.Instead = path => IsSetup(path) ? new ReleaseServer.Reply { Status = 502 } : null;
            string cut = await attempt();
            server.Instead = null;
            check(changed == Failed("9.3.0", "The file doesn't match the checksum published with it.") && heard.StartsWith(changed, StringComparison.Ordinal) && cut == Failed("9.3.0", UpdateTexts.TryAgain) && received().Length == 0 && await Until(clean, 15),
                "A download that differs from its checksum or fails says so in plain words, starts nothing and leaves nothing (" + changed + " / " + cut + ")");
            // A program with the right checksum that is no BetterIcon Setup of that version.
            ReleaseServer.Release release = server.Releases[0]; string published = release.Checksums;
            release.Setup = stranger; release.Checksums = ReleaseServer.Sha256(stranger) + "  BetterIcon-9.3.0-Windows.exe";
            int started = Directory.GetFiles(root, "*.launched").Length;
            string wrong = await attempt();
            check(wrong == String.Format(UpdateTexts.SetupBlocked, "9.3.0", String.Format(UpdateTexts.WrongSetup, "9.3.0")) && received().Length == 0 && Directory.GetFiles(root, "*.launched").Length == started && await Until(clean, 15) && !(bool)Field(form, "busy"),
                "A published file that is not the Setup of that version is not started (" + wrong + ")");
            release.Setup = setup; release.Checksums = published;

            // Setup ends without closing BetterIcon.
            mode("refuses");
            string refused = await attempt();
            check(refused == String.Format(UpdateTexts.SetupBlocked, "9.3.0", "An unrelated shortcut already exists at C:\\Links\\BetterIcon.lnk. Rename or move it.") && received()[0] == "refuses" && await Until(clean, 15) &&
                !(bool)Field(form, "busy") && !(bool)Field(form, "setupMayClose") && status.Text == refused, "When Setup refuses to install, BetterIcon goes on running and gives Setup's own reason (" + refused + ")");
            File.Delete(receipt); mode("silent");
            string unsaid = await attempt();
            check(unsaid == String.Format(UpdateTexts.SetupFailed, "9.3.0", 1, running), "A Setup that ends before it opens its log is not given the reason of an earlier one (" + unsaid + ")");
            File.Delete(receipt); mode("fails");
            string ended7 = await attempt();
            check(ended7 == String.Format(UpdateTexts.SetupFailed, "9.3.0", 1, running) + String.Format(UpdateTexts.SetupLog, Path.Combine(updates, "setup.log")) && File.Exists(Path.Combine(updates, "setup.log")) && await Until(clean, 15),
                "When Setup ends without a reason, BetterIcon gives its exit code and where its log is (" + ended7 + ")");
            File.Delete(receipt);
            // Setup hangs before it closes BetterIcon, with a program of its own.
            mode("hangs"); Set(form, "setupPatience", TimeSpan.FromSeconds(2)); Press(form, "UpdateNow");
            bool installing = await Until(() => Words(form, "UpdateStep") == String.Format(UpdateTexts.Installing, "9.3.0"), 30) && !Dialog(form).Cancellable && Words(form, "UpdateCancel") == null;
            Dialog(form).Close(); await Task.Delay(100); installing = installing && Dialog(form) != null && Dialog(form).Visible;
            Func<int[]> programs = () => received().Where(line => line.StartsWith("process ", StringComparison.Ordinal)).Select(line => Int32.Parse(line.Substring(8), CultureInfo.InvariantCulture)).ToArray();
            bool slow = await Until(() => Words(form, "UpdateStep") == UpdateTexts.SetupSlow && Words(form, "UpdateCancel") == "Cancel" && programs().Length == 2, 30);
            int[] ids = programs();
            // BetterIcon is opened again while this copy still runs: that start has nothing to wait for.
            using (Process again = Process.Start(new ProcessStartInfo(Path.Combine(root, "BetterIcon-Tray.exe"), "--source-folder \"" + source + "\" --config \"" + fixture.ConfigPath + "\"") { UseShellExecute = false })) {
                bool passed = await Until(() => again.HasExited, 20);
                if (!passed) again.Kill();
                check(passed && again.ExitCode == 0 && !ids.All(id => { try { using (Process process = Process.GetProcessById(id)) return process.HasExited; } catch (ArgumentException) { return true; } }),
                    "Opening BetterIcon again while Setup has not closed it yet only turns to the copy that runs");
            }
            Press(form, "UpdateCancel"); await Until(choosing, 30);
            Func<int, bool> ended = id => { try { using (Process process = Process.GetProcessById(id)) return process.HasExited; } catch (ArgumentException) { return true; } };
            bool stuck = Words(form, "UpdateMessage") == String.Format(UpdateTexts.SetupStuck, running) && await Until(() => ids.All(ended), 15) && await Until(clean, 15) && !(bool)Field(form, "busy");
            check(installing && slow && stuck, "While Setup works nothing can be pressed. One that hangs can be given up, with the programs it started, and BetterIcon goes on (" + installing + ", " + slow + ", " + stuck + ")");
            File.Delete(receipt); Set(form, "setupPatience", TimeSpan.FromSeconds(30));

            // Setup asks BetterIcon to close. Before that, a request from outside is refused as ever.
            using (ManualResetEvent hold = new ManualResetEvent(false)) {
                server.Instead = path => IsSetup(path) ? new ReleaseServer.Reply { Body = setup, Hold = hold } : null;
                mode("installs"); Press(form, "UpdateNow");
                await Until(() => (Words(form, "UpdateStep") ?? "").Contains(" of "), 30);
                using (EventWaitHandle outside = EventWaitHandle.OpenExisting(InstanceName(fixture.ConfigPath) + ".InstallStop")) outside.Set();
                await Task.Delay(700);
                check(!form.IsDisposed && Dialog(form) != null && Dialog(form).Working, "While BetterIcon downloads an update, another Setup's request to close it is refused");
                hold.Set(); server.Instead = null;
                await Task.Delay(300);
            }
            return true;
        });
        // The stand-in writes its last line once BetterIcon has closed, which is now.
        for (int wait = 0; wait < 100 && !received().Any(line => line.StartsWith("stop ", StringComparison.Ordinal)); wait++) Thread.Sleep(100);
        string[] lines = received();
        string command = lines.FirstOrDefault(line => line.Contains("/RELAUNCH=")) ?? "";
        check(lines.Length >= 4 && lines[0] == "installs" && lines.Contains("stop 0") && Events(fixture).Contains("Closing for Setup"),
            "Setup's request to close is granted although the dialog is open, and BetterIcon closes without a question (" + String.Join(" | ", lines) + ")");
        // What a version that is out sends, every later Setup has to understand: see "Updates in place" in WINDOWS.md.
        check(command.EndsWith(" /SILENT /SUPPRESSMSGBOXES /NORESTART /NOCANCEL /SP- /RELAUNCH=\"" + Application.ExecutablePath + "\" /LOG=\"" + Path.Combine(updates, "setup.log") + "\"", StringComparison.Ordinal) &&
            lines[1].StartsWith(updates + "\\", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(lines[1], "BetterIcon-9.3.0-Windows.exe")),
            "Setup is started silently in its own folder, with the program to open again and a log (" + command + ")");
        UpdateHandover left = Json.Deserialize<UpdateHandover>(File.ReadAllText(handover));
        check(left.From == running && left.To == "9.3.0" && left.Setup != 0 && left.SetupStarted != 0, "BetterIcon leaves word of the update for the next start");

        // Only the dialog that offers an update is open: there is nothing to lose in it.
        UpdateHandover.Forget(state);
        Session(source, fixture, false, async form => {
            await Open(form);
            using (EventWaitHandle outside = EventWaitHandle.OpenExisting(InstanceName(fixture.ConfigPath) + ".InstallStop")) outside.Set();
            return true;
        });
        check(Events(fixture).Last(text => text.StartsWith("Closing", StringComparison.Ordinal) || text.StartsWith("Update offered", StringComparison.Ordinal)) == "Closing for Setup", "A Setup started by hand can close BetterIcon while an update is only being offered");
    }

    // The start after an update.
    static void Afterwards(string root, string source, ReleaseServer server, Action<bool, string> check)
    {
        FixtureConfig fixture = Fixture(root, "after", server.Address);
        string state = fixture.StateDirectory, updates = Path.Combine(state, "updates"), download = Path.Combine(updates, "a"), running = ReleaseVersion.Text(ReleaseVersion.Running);
        Action<string> leave = to => {
            Directory.CreateDirectory(download); File.WriteAllText(Path.Combine(download, "Setup.exe"), "x"); File.WriteAllText(Path.Combine(updates, "setup.log"), "log");
            new UpdateHandover { From = "0.0.1", To = to }.Leave(state);
        };
        leave(running);
        Session(source, fixture, false, async form => {
            TabControl pages = (TabControl)Field(form, "pages"); Label status = (Label)Field(form, "status");
            bool told = status.Text == "BetterIcon is now version " + running + "." && form.Visible && pages.SelectedIndex == 1 && !Events(fixture).Contains("Update balloon");
            check(told && !File.Exists(UpdateHandover.PathIn(state)) && await Until(() => !Directory.Exists(updates), 15), "After an update BetterIcon opens where its version is, says which it is now, and clears up (" + status.Text + ")");
            // Another window is in front by the time the new version opens.
            foreach (IntPtr front in new[] { form.Handle, new IntPtr(1) }) {
                Set(form, "foregroundWindow", new Func<IntPtr>(() => front)); Set(form, "updateHandover", new UpdateHandover { From = "0.0.1", To = running });
                Call(form, "TellUpdateResult");
            }
            check(form.Visible && Events(fixture).Count(text => text == "Update balloon") == 1, "When another window is in front, a balloon tells the result as well");
            return false;
        });
        leave("9.3.0");
        Session(source, fixture, false, async form => {
            string reason = "Couldn't install BetterIcon 9.3.0. You still have " + running + ".";
            bool offered = await Until(() => Dialog(form) != null && Dialog(form).Visible && Field(form, "updateAsking") == null, 30);
            check(await Until(() => Directory.GetDirectories(updates).Length == 0, 15) && offered && Words(form, "UpdateMessage") == reason + String.Format(UpdateTexts.SetupLog, Path.Combine(updates, "setup.log")) && Part<Button>(form, "UpdateNow").Visible && ((Label)Field(form, "status")).Text == reason && File.Exists(Path.Combine(updates, "setup.log")),
                "After an update that failed, BetterIcon says so where it offers the update again, the download goes, and Setup's log is kept");
            Dialog(form).Close(); await Closed(form);
            await Open(form); bool once = Words(form, "UpdateMessage") == null; Dialog(form).Close(); await Closed(form);
            check(once, "The reason is shown once");
            return false;
        });
        leave("9.3.0");
        Session(source, fixture, true, async form => {
            await Task.Delay(500);
            bool hidden = !form.Visible && Dialog(form) == null && Events(fixture).Contains("Update balloon");
            Call(form, "ShowSettings"); await Open(form);
            check(hidden && Words(form, "UpdateMessage") != null, "Started in the tray, it tells the result in a balloon and keeps the dialog until the note is clicked");
            Dialog(form).Close(); await Closed(form);
            return false;
        });

        // A copy of the old version that someone opens while Setup works waits for Setup's end. No other start waits.
        string installed = Path.Combine(root, "update-installed"), oldFolder = Path.Combine(installed, "versions", "0.0.1", "Windows"), newFolder = Path.Combine(installed, "versions", "9.3.0", "Windows"),
            helper = Path.Combine(oldFolder, "BetterIcon.TrayWorker.ps1"), program = Path.Combine(newFolder, "BetterIcon-Tray.exe");
        Directory.CreateDirectory(oldFolder); Directory.CreateDirectory(newFolder); File.WriteAllText(helper, "# Stand-in"); File.Copy(Path.Combine(root, "SetupStandIn.exe"), program);
        string opens = null;
        Func<UpdateHandover, long> waits = left => {
            if (left == null) UpdateHandover.Forget(state); else left.Leave(state);
            Stopwatch time = Stopwatch.StartNew(); opens = UpdateHandover.Replacement(state, oldFolder); return time.ElapsedMilliseconds;
        };
        Func<Process> work = () => Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"), "-n 5 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true });
        using (Process other = work()) {
            long begun = other.StartTime.ToUniversalTime().Ticks;
            long none = waits(null), old = waits(new UpdateHandover { To = running, Setup = other.Id, SetupStarted = begun }), another = waits(new UpdateHandover { To = "9.3.0", Setup = other.Id, SetupStarted = begun + 1 }), unnamed = waits(new UpdateHandover { To = "9.3.0" });
            bool alive = !other.HasExited;
            long real = waits(new UpdateHandover { To = "9.3.0", Setup = other.Id, SetupStarted = begun });
            bool ended = other.HasExited, kept = opens == null; long after = waits(new UpdateHandover { To = "9.3.0", Setup = other.Id, SetupStarted = begun });
            check(new[] { none, old, another, unnamed, after }.All(time => time < 1000) && alive && real > 500 && ended && kept, "An old version opened while Setup installs a new one waits until Setup has ended, and no other start waits. With its files still there it opens itself (" +
                String.Join(", ", new[] { none, old, another, unnamed, real, after }) + " ms)");
        }
        File.Delete(helper); waits(new UpdateHandover { To = "9.3.0" }); string replaced = opens;
        File.Move(program, program + ".away"); waits(new UpdateHandover { To = "9.3.0" }); bool neither = opens == null; File.Move(program + ".away", program);
        check(replaced == program && neither, "With its files gone it opens the new version in its place, if that is there");
        // The same with BetterIcon itself. The stand-in for the new version writes down how it was opened.
        string receipt = Path.Combine(root, "setup-receipt.txt"); File.Delete(receipt);
        Environment.SetEnvironmentVariable("BETTERICON_TEST_SETUP_CONFIG", fixture.ConfigPath); Environment.SetEnvironmentVariable("BETTERICON_TEST_SETUP_RECEIPT", receipt); Environment.SetEnvironmentVariable("BETTERICON_TEST_SETUP_MODE", "opened");
        using (Process other = work()) {
            new UpdateHandover { To = "9.3.0", Setup = other.Id, SetupStarted = other.StartTime.ToUniversalTime().Ticks }.Leave(state);
            using (Process late = Process.Start(new ProcessStartInfo(Path.Combine(root, "BetterIcon-Tray.exe"), "--tray --source-folder \"" + oldFolder + "\" --config \"" + fixture.ConfigPath + "\"") { UseShellExecute = false })) {
                bool ended = late.WaitForExit(60000), waited = other.HasExited;
                if (!ended) late.Kill();
                for (int wait = 0; wait < 100 && !File.Exists(receipt); wait++) Thread.Sleep(50);
                Thread.Sleep(100);
                string[] lines = File.Exists(receipt) ? File.ReadAllLines(receipt) : new string[0];
                check(ended && waited && late.ExitCode == 0 && lines.Length == 3 && lines[0] == "opened" && lines[1] == newFolder && lines[2].EndsWith(" --tray --source-folder \"" + newFolder + "\" --config \"" + fixture.ConfigPath + "\"", StringComparison.Ordinal),
                    "Opened too late, the old version hands over to the new one without a message (" + String.Join(" | ", lines) + ")");
            }
        }
        File.WriteAllText(UpdateHandover.PathIn(state), "{\"To\":");
        check(UpdateHandover.Take(state) == null && !File.Exists(UpdateHandover.PathIn(state)), "A handover that cannot be read is passed over and removed");
    }
}
