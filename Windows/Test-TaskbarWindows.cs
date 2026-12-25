using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
#if !FIXTURE_WINDOW
using BetterIcon.Tray;
using BetterIcon.Windows;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
#endif

static class FixtureProperties
{
    [StructLayout(LayoutKind.Sequential)]
    struct Key { public Guid Format; public uint Id; }
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct Value { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public IntPtr Text; }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out Key key);
        void GetValue(ref Key key, out Value value);
        void SetValue(ref Key key, ref Value value);
        void Commit();
    }
    [DllImport("shell32.dll", PreserveSig = false)]
    static extern void SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref Value value);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHGetPropertyStoreFromParsingName(string path, IntPtr context, int flags, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
    // As an installer does it for its shortcut.
    public static void SetShortcutId(string shortcut, string id)
    {
        Key key = new Key { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = AppId };
        Guid iid = typeof(IPropertyStore).GUID;
        IPropertyStore store;
        SHGetPropertyStoreFromParsingName(shortcut, IntPtr.Zero, 2, ref iid, out store); // GPS_READWRITE
        Value value = new Value { Type = 31, Text = Marshal.StringToCoTaskMemUni(id) };
        try { store.SetValue(ref key, ref value); store.Commit(); }
        finally { PropVariantClear(ref value); Marshal.ReleaseComObject(store); }
    }
    public const uint RelaunchIcon = 3, AppId = 5;
    public static string Access(IntPtr window, uint property, bool write, string text = null)
    {
        Key key = new Key { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = property };
        Guid iid = typeof(IPropertyStore).GUID;
        IPropertyStore store;
        SHGetPropertyStoreForWindow(window, ref iid, out store);
        Value value = new Value();
        try {
            if (write) {
                if (text != null) { value.Type = 31; value.Text = Marshal.StringToCoTaskMemUni(text); }
                store.SetValue(ref key, ref value);
                return text;
            }
            store.GetValue(ref key, out value);
            return value.Type == 31 ? Marshal.PtrToStringUni(value.Text) : null;
        }
        finally { PropVariantClear(ref value); Marshal.ReleaseComObject(store); }
    }
}

// The driver reads actual HICONs across processes. Only private copies of the
// fixture executable are included in the monitor's test catalog.
#if FIXTURE_WINDOW
sealed class TaskbarFixtureForm : Form
{
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, uint message, IntPtr kind, IntPtr icon);
    readonly string channel;
    readonly Icon originalSmall, originalLarge, replacement;
    readonly System.Windows.Forms.Timer pulse = new System.Windows.Forms.Timer { Interval = 80 };
    readonly Stopwatch lifetime = Stopwatch.StartNew();
    // What kind of window it is comes with the environment: on the line of the program an option would count.
    static readonly string mode = Environment.GetEnvironmentVariable("BETTERICON_TEST_WINDOW") ?? "";
    protected override bool ShowWithoutActivation { get { return true; } }
    // WS_EX_TRANSPARENT: clicks go through it.
    protected override CreateParams CreateParams { get { CreateParams made = base.CreateParams; if (mode == "through") made.ExStyle |= 0x20; return made; } }

    TaskbarFixtureForm(string channelDirectory, string artwork)
    {
        channel = channelDirectory;
        Text = "BetterIcon disposable taskbar test";
        StartPosition = FormStartPosition.Manual;
        Location = new Point(-31000, -31000);
        Size = new Size(160, 100);
        if (mode == "preview") {
            Text = "BetterIcon taskbar preview";
            Size = new Size(420, 150); StartPosition = FormStartPosition.CenterScreen;
            Controls.Add(new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Text = "The taskbar icon for this test window changes with the pack." });
        }
        originalSmall = new Icon(Path.Combine(artwork, "original-small.ico"));
        originalLarge = new Icon(Path.Combine(artwork, "original-large.ico"));
        replacement = new Icon(Path.Combine(artwork, "app-changed.ico"));
        if (mode == "tool") FormBorderStyle = FormBorderStyle.FixedToolWindow;
        if (mode == "tiny") { FormBorderStyle = FormBorderStyle.None; Size = new Size(40, 30); }
        if (mode == "clear") Opacity = 0;
        if (mode == "untitled") Text = "";
        if (mode == "group" || mode == "group-empty") {
            if (mode == "group") FixtureProperties.Access(Handle, FixtureProperties.RelaunchIcon, true, Path.Combine(artwork, "original-large.ico") + ",0");
            FixtureProperties.Access(Handle, FixtureProperties.AppId, true, "BetterIcon.Test." + Guid.NewGuid().ToString("N"));
            FormClosing += delegate {
                FixtureProperties.Access(Handle, FixtureProperties.AppId, true);
                FixtureProperties.Access(Handle, FixtureProperties.RelaunchIcon, true);
            };
        }
        Shown += delegate {
            if (mode == "empty") SetIcons(null, null);
            else SetIcons(originalSmall, originalLarge);
            File.WriteAllText(Path.Combine(channel, "ready"), Handle.ToInt64().ToString(CultureInfo.InvariantCulture));
            pulse.Start();
        };
        pulse.Tick += delegate {
            if (File.Exists(Path.Combine(channel, "close")) || lifetime.Elapsed.TotalMinutes > 3) Close();
            else if (File.Exists(Path.Combine(channel, "change")) && !File.Exists(Path.Combine(channel, "changed"))) {
                SetIcons(replacement, originalLarge);
                if (mode == "group") FixtureProperties.Access(Handle, FixtureProperties.RelaunchIcon, true, Path.Combine(artwork, "app-changed.ico") + ",0");
                File.WriteAllText(Path.Combine(channel, "changed"), "");
            }
        };
    }
    void SetIcons(Icon small, Icon large)
    {
        SendMessage(Handle, 0x80 /* WM_SETICON */, IntPtr.Zero, small == null ? IntPtr.Zero : small.Handle);
        SendMessage(Handle, 0x80, new IntPtr(1), large == null ? IntPtr.Zero : large.Handle);
    }
    [STAThread] static void Main(string[] args)
    {
        using (TaskbarFixtureForm form = new TaskbarFixtureForm(args[0], args[1])) {
            Application.Run(form);
            form.pulse.Dispose();
            form.originalSmall.Dispose(); form.originalLarge.Dispose(); form.replacement.Dispose();
        }
    }
}
#else
static class TaskbarWindowTests
{
    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr kind, IntPtr data, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    static readonly Color Small = Color.FromArgb(30, 210, 65), Large = Color.FromArgb(25, 140, 155),
                          PackA = Color.FromArgb(255, 92, 51), PackB = Color.FromArgb(58, 105, 235),
                          Changed = Color.FromArgb(241, 194, 59);
    static readonly List<object> checks = new List<object>();
    static string root;

    // A single opaque 32px DIB frame makes the expected center pixel independent
    // of DPI, interpolation, desktop theme and the shell's icon cache.
    static void WriteIcon(string name, Color color)
    {
        using (BinaryWriter w = new BinaryWriter(File.Create(Path.Combine(root, name + ".ico")))) {
            w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)1);
            w.Write(new byte[] { 32, 32, 0, 0 }); w.Write((ushort)1); w.Write((ushort)32);
            const int pixels = 32 * 32 * 4, mask = 32 * 4;
            w.Write(40 + pixels + mask); w.Write(22);
            w.Write(40); w.Write(32); w.Write(64); w.Write((ushort)1); w.Write((ushort)32);
            w.Write(0); w.Write(pixels); w.Write(new byte[16]);
            for (int i = 0; i < 1024; i++) w.Write(color.ToArgb());
            w.Write(new byte[mask]);
        }
    }
    static void WaitFor(Func<bool> test, string name)
    {
        Stopwatch watch = Stopwatch.StartNew();
        while (!test()) {
            if (watch.Elapsed.TotalSeconds > 15) throw new TimeoutException(name);
            Application.DoEvents(); Thread.Sleep(50);
        }
    }
    static void Check(bool passed, string name)
    {
        checks.Add(new { Test = name, Passed = passed });
        if (!passed) throw new Exception(name);
        Console.WriteLine("PASS: " + name);
    }
    sealed class Fixture : IDisposable
    {
        public readonly string Channel;
        readonly Process child;
        readonly IntPtr window;
        public bool HasExited { get { return child.HasExited; } }
        public IntPtr Window { get { return window; } }
        public uint Id { get { return (uint)child.Id; } }
        public string Resource { get { return FixtureProperties.Access(window, FixtureProperties.RelaunchIcon, false); } }
        public string AppId { get { return FixtureProperties.Access(window, FixtureProperties.AppId, false); } }
        // Beyond every screen, where it stays, or on the first one, at the top of the others there.
        public void Place(bool seen)
        {
            Point place = seen ? Screen.PrimaryScreen.WorkingArea.Location + new Size(40, 40) : new Point(-31000, -31000);
            SetWindowPos(window, IntPtr.Zero, place.X, place.Y, 0, 0, 0x11); // SWP_NOSIZE, SWP_NOACTIVATE
        }
        public Fixture(string executable, string mode = "plain", string options = "")
        {
            Channel = Directory.CreateDirectory(Path.Combine(root, Guid.NewGuid().ToString("N"))).FullName;
            ProcessStartInfo start = new ProcessStartInfo(executable, "\"" + Channel + "\" \"" + root + "\" " + options) {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = mode == "preview" ? ProcessWindowStyle.Normal : ProcessWindowStyle.Hidden
            };
            start.EnvironmentVariables["BETTERICON_TEST_WINDOW"] = mode;
            child = Process.Start(start);
            try {
                string ready = Path.Combine(Channel, "ready"); long value = 0;
                WaitFor(delegate {
                    if (child.HasExited) throw new Exception("The disposable window exited before it was ready.");
                    try { return File.Exists(ready) && Int64.TryParse(File.ReadAllText(ready), out value) && value != 0; }
                    catch (IOException) { return false; }
                }, "Fixture did not publish its HWND");
                window = new IntPtr(value);
                uint pid; GetWindowThreadProcessId(window, out pid);
                if (pid != child.Id) throw new Exception("The HWND does not belong to the newly launched fixture.");
            }
            catch { Dispose(); throw; }
        }
        int ReadColor(int slot)
        {
            IntPtr handle;
            if (SendMessageTimeout(window, 0x7f /* WM_GETICON */, new IntPtr(slot), IntPtr.Zero, 2, 2000, out handle) == IntPtr.Zero)
                throw new InvalidOperationException("The fixture window did not answer WM_GETICON.");
            if (handle == IntPtr.Zero) return 0;
            // Ownership stays with the fixture or monitor. FromHandle does not
            // own the source HICON, and ToBitmap supplies a local snapshot.
            using (Icon icon = Icon.FromHandle(handle))
            using (Bitmap image = icon.ToBitmap()) return image.GetPixel(image.Width / 2, image.Height / 2).ToArgb();
        }
        public bool Shows(Color small, Color large) { return ReadColor(0) == small.ToArgb() && ReadColor(1) == large.ToArgb(); }
        public void Expect(Color small, Color large, string name)
        {
            WaitFor(delegate { return Shows(small, large); }, name);
            Check(true, name);
        }
        public void Dispose()
        {
            File.WriteAllText(Path.Combine(Channel, "close"), "");
            if (!child.WaitForExit(3000)) { child.Kill(); child.WaitForExit(); }
            child.Dispose();
        }
    }
    static string MakeExecutable(string folder, string name)
    {
        string path = Path.Combine(Directory.CreateDirectory(Path.Combine(root, folder)).FullName, name);
        File.Copy(Path.Combine(root, "FixtureWindow.exe"), path);
        return path;
    }
    static AppEntry Entry(string name, string target, string artwork)
    {
        return new AppEntry { Application = name, Name = name, Target = target, AppliedIconPath = artwork };
    }
    // What a Launcher tile finds before it switches to its app: the windows of other processes with their programs and app IDs,
    // and the app ID of a shortcut. It is looked up away from the window's thread, as BetterIcon does.
    static OpenWindow Listed(Fixture fixture)
    {
        foreach (OpenWindow window in Task.Run(() => RunningApp.Windows()).Result) if (window.Handle == fixture.Window) return window;
        return null;
    }
    static IntPtr Found(string shortcut, string program, string arguments = "")
    {
        OpenWindow window = Task.Run(() => RunningApp.Match(RunningApp.AppIdOf(shortcut), program, arguments, false, RunningApp.Windows())).Result;
        return window == null ? IntPtr.Zero : window.Handle;
    }
    static void CheckSwitching(Fixture first, Fixture unrelated, Fixture python, string photo, string otherPhoto, string generic, string appId)
    {
        Check(Listed(first) == null && Listed(unrelated) == null, "A window that lies beyond every screen, as that of a tray program can, is none to switch to");
        foreach (Fixture each in new[] { first, unrelated, python }) each.Place(true);
        OpenWindow own = Listed(first), plain = Listed(unrelated);
        Check(own != null && own.Id == appId && String.Equals(own.Program, photo, StringComparison.OrdinalIgnoreCase) && !own.Minimized && !own.OtherDesktop && own.Options == "" &&
            plain != null && plain.Id == null && String.Equals(plain.Program, otherPhoto, StringComparison.OrdinalIgnoreCase) && plain.Options == "",
            "The windows of running apps are listed with their program, and with their app ID where they have one");
        // Nobody sees these, so their app is not open.
        List<string> listed = new List<string>();
        foreach (string kind in new[] { "tool", "tiny", "clear", "through", "untitled", "plain" })
            using (Fixture one = new Fixture(otherPhoto, kind)) { one.Place(true); if (Listed(one) != null) listed.Add(kind); }
        Check(String.Join(" ", listed) == "plain", "A tool window, and one that is tiny, transparent, without a title or lets clicks through, is none to switch to (" + String.Join(" ", listed) + ")");
        string link = Path.Combine(root, "With an ID.lnk"), bare = Path.Combine(root, "Without one.lnk");
        ShellLink.Create(link, photo, "PhotoCraft"); ShellLink.Create(bare, photo, "PhotoCraft");
        FixtureProperties.SetShortcutId(link, appId);
        Check(RunningApp.AppIdOf(link) == appId && RunningApp.AppIdOf(bare) == null && RunningApp.AppIdOf(Path.Combine(root, "None.lnk")) == null && RunningApp.AppIdOf(null) == null,
            "A shortcut's app ID is read, and a shortcut without one, or one that is gone, has none");
        // The other program of that name has no ID: without the first window it would be found by neither rule.
        Check(Found(link, photo) == first.Window && Found(bare, photo) == first.Window && Found(bare, otherPhoto) == unrelated.Window && Found(bare, generic) == IntPtr.Zero && Found(link, otherPhoto) == first.Window,
            "The window is found by the shortcut's app ID and else by its program, one of the same name elsewhere is told apart, and Python's is no app's");
        // The same program started with an option can be another app. It is at the top, and still each shortcut finds its own.
        using (Fixture option = new Fixture(otherPhoto, "plain", "--safe-mode")) {
            option.Place(true); OpenWindow with = Listed(option);
            Check(with != null && with.Options == "--safe-mode" && Found(bare, otherPhoto) == unrelated.Window && Found(bare, otherPhoto, "--safe-mode") == option.Window && Found(bare, otherPhoto, "--another") == IntPtr.Zero,
                "A window's program is known with the options it was started with, and is found by a shortcut with the same ones and by no other (" + (with == null ? "not listed" : with.Options) + ")");
        }
        // A plain shortcut and a service-started process, both without an app ID. Use a different
        // executable and channel name from the reported app to exercise the generic rule.
        string tool = MakeExecutable("service", "RemoteTool.exe"), toolLink = Path.Combine(root, "Remote tool.lnk");
        ShellLink.Create(toolLink, tool, "Remote tool");
        using (Fixture silent = new Fixture(tool, "plain", "\":app_silent=1\" \"SERVICE_LAUNCHED_V4\" \"LOADER_V7\" \"TOOL_IPC_0123abcd\""))
        using (Fixture profile = new Fixture(tool, "plain", "--tray --profile=work")) {
            profile.Place(true);
            Check(Found(toolLink, tool) == IntPtr.Zero, "An open tray app with a specific profile is left alone");
            silent.Place(true);
            ShowWindowAsync(silent.Window, 7);
            WaitFor(delegate { return IsIconic(silent.Window); }, "The service-started window was not minimized");
            IntPtr chosen = Found(toolLink, tool);
            Check(chosen == silent.Window, "The plain shortcut finds the service-started app beside a different profile");
            RunningApp.BringForward(chosen);
            WaitFor(delegate { OpenWindow now = Listed(silent); return now != null && !now.Minimized; }, "The service-started window stayed minimized");
            Check(true, "The service-started window comes back from the taskbar");
        }
        ShowWindowAsync(first.Window, 7); // SW_SHOWMINNOACTIVE
        WaitFor(delegate { return IsIconic(first.Window); }, "The window was not minimized");
        Check(Listed(first).Minimized && Found(link, photo) == first.Window, "A minimized window is found as well");
        RunningApp.BringForward(first.Window);
        // For a moment it is neither minimized nor in its place yet, and then no window to switch to.
        WaitFor(delegate { OpenWindow now = Listed(first); return now != null && !now.Minimized; }, "The window stayed minimized");
        Check(true, "Bringing it forward opens it from the taskbar again");
        // Programs of other users, an administrator's among them, are left alone.
        System.Reflection.MethodInfo owner = typeof(RunningApp).GetMethod("OwnerOf", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Func<SecurityIdentifier, bool> runsFor = user => owner.Invoke(null, new object[] { first.Id, user }) != null;
        Check(runsFor(WindowsIdentity.GetCurrent().User) && !runsFor(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null)), "A program that runs for another user has no window to switch to");
        foreach (Fixture each in new[] { first, unrelated, python }) each.Place(false);
    }
    // A look goes through every window that is open. So there are few, and a window of another program is asked for its program once.
    static void CheckLooks(RunningTaskbarIcons monitor, Fixture unrelated, string photo, string otherPhoto, string pack)
    {
        Func<string, System.Reflection.FieldInfo> field = name => typeof(RunningTaskbarIcons).GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        // As Windows calls it when somebody changes to another window. The monitor looks at once, and for ten seconds every two.
        Action change = delegate { ((Delegate)field("changed").GetValue(monitor)).DynamicInvoke(IntPtr.Zero, 3u, IntPtr.Zero, 0, 0, 0u, 0u); };
        object gate = field("gate").GetValue(monitor); var targets = (Dictionary<string, string>)field("desired").GetValue(monitor);
        // Its program counts from now on, and the monitor isn't told.
        lock (gate) targets.Add(otherPhoto, pack);
        change(); Pause(700); bool once = unrelated.Shows(Small, Large);
        lock (gate) { targets.Remove(otherPhoto); field("lookUntil").SetValue(monitor, 0L); }
        using (Fixture quiet = new Fixture(photo)) {
            Pause(4500);
            // Somebody may have changed to another window on this PC meanwhile.
            bool rests = quiet.Shows(Small, Large) || (long)field("lookUntil").GetValue(monitor) != 0;
            Check(once && rests, "A window of another program is asked for its program once, and without a change to another window none is looked for every two seconds (" + once + ", " + rests + ")");
            change(); quiet.Expect(PackA, PackA, "After such a change a new window receives the selected artwork");
        }
    }
    static void Pause(int milliseconds) { for (Stopwatch watch = Stopwatch.StartNew(); watch.ElapsedMilliseconds < milliseconds; Thread.Sleep(20)) Application.DoEvents(); }
    static void Run()
    {
        WriteIcon("original-small", Small); WriteIcon("original-large", Large); WriteIcon("app-changed", Changed);
        WriteIcon("pack-a", PackA); WriteIcon("pack-b", PackB);
        string photo = MakeExecutable("installed", "PhotoCraft.exe");
        string otherPhoto = MakeExecutable("unrelated", "PhotoCraft.exe"), generic = MakeExecutable("generic", "pythonw.exe");
        string a = Path.Combine(root, "pack-a.ico"), b = Path.Combine(root, "pack-b.ico");
        using (Fixture first = new Fixture(photo, "group"))
        using (Fixture unrelated = new Fixture(otherPhoto))
        using (Fixture python = new Fixture(generic)) {
            first.Expect(Small, Large, "Each window icon slot has distinct original artwork in a separate process");
            string appId = first.AppId, originalResource = first.Resource;
            Check(appId.StartsWith("BetterIcon.Test.") && originalResource == Path.Combine(root, "original-large.ico") + ",0",
                "The fixture supplies an explicit group identity and a separate taskbar group icon");
            CheckSwitching(first, unrelated, python, photo, otherPhoto, generic, appId);
            using (RunningTaskbarIcons monitor = new RunningTaskbarIcons()) {
                monitor.Update(new[] { Entry("PhotoCraft", photo, a), Entry("PhotoCraft", generic, a) });
                first.Expect(PackA, PackA, "Applying a pack updates both icon slots on an already-running app");
                WaitFor(delegate { return first.Resource == a + ",0"; }, "The explicit taskbar group did not adopt pack A");
                Check(first.AppId == appId, "A group with an explicit icon adopts the pack and keeps its identity");
                Check(unrelated.Shows(Small, Large), "A same-name executable in another directory retains its own icons");
                Check(python.Shows(Small, Large), "A generic host in a shortcut retains its own icons");
                using (Fixture second = new Fixture(photo, "group-empty")) {
                    second.Expect(PackA, PackA, "A newly launched instance receives the selected artwork");
                    monitor.Update(new[] { Entry("PhotoCraft", photo, b) });
                    first.Expect(PackB, PackB, "Changing packs updates the first running instance");
                    second.Expect(PackB, PackB, "Changing packs updates the second running instance");
                    WaitFor(delegate { return first.Resource == b + ",0"; }, "The explicit taskbar group did not adopt pack B");
                    Check(second.Resource == null, "An explicit identity without a relaunch icon keeps its shortcut association");
                    File.WriteAllText(Path.Combine(first.Channel, "change"), "");
                    WaitFor(delegate { return File.Exists(Path.Combine(first.Channel, "changed")); }, "The app did not reset its own icon");
                    first.Expect(PackB, PackB, "The selected pack survives an app replacing its own running icon");
                    WaitFor(delegate { return first.Resource == b + ",0"; }, "The group icon did not recover from an app-side change");
                    monitor.Update(new[] { Entry("PhotoCraft", photo, null) });
                    first.Expect(Changed, Large, "Restore recovers the app's most recent native icons");
                    second.Expect(Small, Large, "Each running window recovers its own original icons");
                    originalResource = Path.Combine(root, "app-changed.ico") + ",0";
                    WaitFor(delegate { return first.Resource == originalResource; }, "Restore did not recover the group's new app-owned resource");
                    Check(first.AppId == appId, "Restore recovers the app's latest group icon and preserves its identity");
                }
                monitor.Update(new[] { Entry("PhotoCraft", photo, a) });
                first.Expect(PackA, PackA, "A fresh apply works after a restore and process exit");
                AppEntry personalPin = Entry("PhotoCraft", photo, a), personalShortcut = Entry("PhotoCraft", photo, b);
                personalPin.Scope = "AllUsers"; personalPin.AppliedIconScope = "CurrentUser";
                personalShortcut.Scope = "CurrentUser"; personalShortcut.AppliedIconScope = "CurrentUser";
                monitor.Update(new[] { personalPin, personalShortcut });
                first.Expect(Changed, Large, "Conflicting current-user shortcut and pin choices for one executable leave its native icon in control");
                monitor.Update(new[] { personalPin });
                first.Expect(PackA, PackA, "Removing the conflicting shortcut choice restores the unambiguous personal pin artwork");
                CheckLooks(monitor, unrelated, photo, otherPhoto, a);
            }
            first.Expect(Changed, Large, "Closing the monitor restores the running application");
            Check(first.Resource == originalResource, "Closing the monitor restores the taskbar group's own resource");
        }
        using (RunningTaskbarIcons monitor = new RunningTaskbarIcons()) {
            monitor.Update(new[] { Entry("PhotoCraft", photo, a) });
            using (Fixture original = new Fixture(photo, "empty"))
                original.Expect(PackA, PackA, "A running app with no explicit window icons receives the selected pack");
            using (Fixture relaunched = new Fixture(photo, "empty")) {
                relaunched.Expect(PackA, PackA, "Quitting every instance and relaunching still picks up the selected pack");
                monitor.Update(new AppEntry[0]);
                relaunched.Expect(Color.Empty, Color.Empty, "Removing the applied icon restores Windows' class-icon fallback");
            }
        }
    }
    static void Preview()
    {
        // Optional human-visible inspection after the automatic fixture run.
        string photo = MakeExecutable("preview-" + Guid.NewGuid().ToString("N"), "PhotoCraft.exe");
        using (Fixture window = new Fixture(photo, "preview"))
        using (RunningTaskbarIcons monitor = new RunningTaskbarIcons()) {
            string pack = null;
            string selector = Path.Combine(window.Channel, "pack");
            File.WriteAllText(selector, "a");
            File.WriteAllText(Path.Combine(root, "preview-channel.txt"), window.Channel);
            while (!window.HasExited) {
                string requested;
                try { requested = File.ReadAllText(selector).Trim(); }
                catch (IOException) { Thread.Sleep(100); continue; }
                if (requested != pack) {
                    string icon = requested == "a" || requested == "b" ? Path.Combine(root, "pack-" + requested + ".ico") : null;
                    monitor.Update(new[] { Entry("PhotoCraft", photo, icon) }); pack = requested;
                }
                Application.DoEvents(); Thread.Sleep(100);
            }
        }
    }
    [STAThread] static int Main(string[] args)
    {
        root = args[0];
        if (args.Length > 1 && args[1] == "--preview") { Preview(); return 0; }
        string error = null;
        try { Run(); }
        catch (Exception e) { error = e.ToString(); Console.Error.WriteLine(error); }
        File.WriteAllText(Path.Combine(root, "results.json"), new JavaScriptSerializer().Serialize(new { Checks = checks, Error = error }));
        return error == null ? 0 : 1;
    }
}
#endif
