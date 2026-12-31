using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using BetterIcon.Tray;

static class LoadingTests
{
    static readonly BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
    static object Field(LauncherForm form, string name) { return typeof(LauncherForm).GetField(name, instance).GetValue(form); }
    // Empties the form's thumbnail cache, so the next pack it shows is decoded and goes through loading.
    public static void ClearThumbnails(LauncherForm form)
    {
        object cache = Field(form, "thumbnails");
        cache.GetType().GetMethod("Clear").Invoke(cache, null);
    }
    public static void Wait(LauncherForm form)
    {
        Wait((Task)Field(form, "packLoadTask"));
    }
    public static void Wait(Task task)
    {
        Stopwatch timeout = Stopwatch.StartNew();
        while (!task.IsCompleted) {
            if (timeout.ElapsedMilliseconds > 30000) throw new Exception("Icon pack loading did not complete within 30 seconds.");
            Application.DoEvents(); Thread.Sleep(5);
        }
        task.GetAwaiter().GetResult();
    }
    public static void Run(LauncherForm form, string preferencesPath, Action<bool, string> check)
    {
        ComboBox themes = (ComboBox)Field(form, "themes");
        ThemeEntry previous = (ThemeEntry)themes.SelectedItem;
        ThemeEntry target = themes.Items.Cast<ThemeEntry>().First(theme => !theme.IsDefault && theme.IconCount >= 14 && theme.Id != previous.Id);
        TabControl pages = (TabControl)Field(form, "pages");
        ListView apps = (ListView)Field(form, "apps"), preview = (ListView)Field(form, "packPreview");
        Control indicator = (Control)Field(form, "loadingPanel");
        ProgressBar progress = (ProgressBar)Field(form, "loadingProgress");
        Label message = (Label)Field(form, "loadingMessage");
        JavaScriptSerializer json = new JavaScriptSerializer();
        Preferences before = json.Deserialize<Preferences>(File.ReadAllText(preferencesPath));
        int oldAppCount = apps.Items.Count, oldPreviewCount = preview.Items.Count, pulses = 0;
        bool observedBusy = false;
        bool threadChecks = Control.CheckForIllegalCrossThreadCalls;
        Control.CheckForIllegalCrossThreadCalls = true;
        using (System.Windows.Forms.Timer heartbeat = new System.Windows.Forms.Timer { Interval = 10 }) {
            heartbeat.Tick += delegate { pulses++; observedBusy |= (bool)Field(form, "busy") && indicator.Visible; };
            try {
                form.ShowManager(); pages.SelectedIndex = 1; heartbeat.Start();
                ClearThumbnails(form);
                Rectangle pagesBefore = pages.Bounds;
                themes.SelectedItem = target;
                check((bool)Field(form, "busy") && indicator.Visible && progress.Visible && progress.Style == ProgressBarStyle.Marquee && progress.MarqueeAnimationSpeed > 0 && message.Text == "Loading " + target.DisplayName + "...",
                    "Selecting a pack immediately shows its name and an animated loading indication");
                check(!themes.Enabled && apps.Enabled && preview.Enabled && !((IconGridView)apps).InputBlocked && ((IconGridView)preview).InputBlocked && !((Control)Field(form, "apply")).Enabled && !((Control)Field(form, "iconSizeSlider")).Enabled,
                    "Loading disables conflicting pack, apply and zoom actions, and leaves the Launcher to go on (SpeedTests)");
                check(apps.Items.Count == oldAppCount && preview.Items.Count == oldPreviewCount && json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).Theme == before.Theme,
                    "Existing artwork and the saved pack remain intact while new previews load");
                check(pages.Bounds == pagesBefore && form.ClientRectangle.Contains(indicator.Bounds) && pages.Bounds.IntersectsWith(indicator.Bounds)
                    && form.Controls.GetChildIndex(indicator) < form.Controls.GetChildIndex(pages),
                    "The loading indicator is drawn over the bottom of the window, so both tabs keep their size");
                Task pending = (Task)Field(form, "packLoadTask");
                themes.SelectedItem = previous;
                check(ReferenceEquals(themes.SelectedItem, target) && ReferenceEquals(pending, Field(form, "packLoadTask")),
                    "A second selection cannot replace the in-flight pack or start overlapping work");
                Wait(form); heartbeat.Stop();
                check(pulses > 0 && observedBusy, "The native window continues processing timer messages while pack images are decoded");
                check(!(bool)Field(form, "busy") && !indicator.Visible && progress.MarqueeAnimationSpeed == 0 && themes.Enabled && apps.Enabled && preview.Enabled && !((IconGridView)apps).InputBlocked && !((IconGridView)preview).InputBlocked,
                    "Loading stops and normal controls return after both preview grids are ready");
                check(preview.Items.Count == target.IconCount && ((Label)Field(form, "status")).Text == "" && json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).Theme == target.Id,
                    "The completed pack updates its artwork and the saved selection together, and the status line is empty again: there is nothing to know that one doesn't see (" + ((Label)Field(form, "status")).Text + ")");
                Preferences after = json.Deserialize<Preferences>(File.ReadAllText(preferencesPath));
                check(after.Scope == before.Scope && after.AppearanceMode == before.AppearanceMode && after.AppIconStyle == before.AppIconStyle && after.AppIconVariant == before.AppIconVariant && json.Serialize(after.Hotkey) == json.Serialize(before.Hotkey) && after.DefaultShortcuts.SequenceEqual(before.DefaultShortcuts),
                    "Asynchronous pack changes preserve shortcut scope, app appearance, hotkey and individual defaults");

                // An invalid in-memory fixture exercises cleanup without changing any pack files.
                ThemeIcon[] originalIcons = previous.Icons;
                Exception dialogFailure = null; bool errorSeen = false;
                using (System.Windows.Forms.Timer dismiss = new System.Windows.Forms.Timer { Interval = 20 }) {
                    dismiss.Tick += delegate {
                        foreach (Form dialog in form.OwnedForms) if (dialog.Text == "BetterIcon") {
                            try { errorSeen = true; dialog.DialogResult = DialogResult.OK; dialog.Close(); }
                            catch (Exception error) { dialogFailure = error; }
                        }
                    };
                    try {
                        // previous is a personal fixture pack in the main integration sequence.
                        ThemeEntry broken = previous.IsDefault ? themes.Items.Cast<ThemeEntry>().First(theme => !theme.IsDefault && theme.Id != target.Id) : previous;
                        originalIcons = broken.Icons; broken.Icons = null; dismiss.Start();
                        try { themes.SelectedItem = broken; Wait(form); }
                        finally { broken.Icons = originalIcons; }
                    }
                    finally { dismiss.Stop(); }
                }
                if (dialogFailure != null) throw dialogFailure;
                string failed = ((Label)Field(form, "status")).Text;
                check(!errorSeen && failed.Length > 0 && !failed.StartsWith("Loading ", StringComparison.Ordinal) && !(bool)Field(form, "busy") && !indicator.Visible && themes.Enabled && !((IconGridView)apps).InputBlocked && !((IconGridView)preview).InputBlocked && ReferenceEquals(themes.SelectedItem, target) && json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).Theme == target.Id,
                    "A failed preview load clears loading, restores the last successful selection without saving the failed pack, and is told on the status line alone (" + errorSeen + ", " + failed + ")");

                // Returning to a pack shown before takes its artwork from the thumbnail cache.
                themes.SelectedItem = previous; Wait(form);
                themes.SelectedItem = target;
                check(((Task)Field(form, "packLoadTask")).IsCompleted && !(bool)Field(form, "busy") && !indicator.Visible && themes.Enabled && ReferenceEquals(themes.SelectedItem, target)
                    && preview.Items.Count == target.IconCount && json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).Theme == target.Id,
                    "Returning to a pack shows its artwork at once, without the loading state");

                // Outside the test fixtures the bar waits 150 ms, so a quick change finishes without it.
                FieldInfo wait = typeof(LauncherForm).GetField("loadingWait", instance);
                int fixtureWait = (int)wait.GetValue(form);
                wait.SetValue(form, 150);
                try {
                    ClearThumbnails(form);
                    Stopwatch since = Stopwatch.StartNew(); long seen = -1;
                    using (System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer { Interval = 5 }) {
                        watch.Tick += delegate { if (seen < 0 && indicator.Visible) seen = since.ElapsedMilliseconds; };
                        watch.Start();
                        themes.SelectedItem = previous;
                        check((bool)Field(form, "busy") && !indicator.Visible && ((Label)Field(form, "status")).Text == "Loading " + previous.DisplayName + "...",
                            "A pack that needs decoding names itself on the status line at once and holds the bar back");
                        Wait(form); watch.Stop();
                    }
                    check((seen < 0 || seen >= 140) && !indicator.Visible && !(bool)Field(form, "busy") && ReferenceEquals(themes.SelectedItem, previous),
                        "The loading bar appears only once an operation has lasted 150 ms (first seen at " + seen + " ms)");
                }
                finally { wait.SetValue(form, fixtureWait); }
            }
            finally {
                heartbeat.Stop(); Control.CheckForIllegalCrossThreadCalls = threadChecks;
                typeof(LauncherForm).GetMethod("ReloadLibrary", instance).Invoke(form, new object[] { previous.Id });
            }
        }
    }
}

// The Settings page as the checks use it. A row is read as a tray menu item was read before it moved here: Find gives
// null while the page does not offer the row.
static class SettingsPage
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    public sealed class Row
    {
        // Beside: the button before the switch, or null.
        public TableLayoutPanel Panel; public Label Title, Hint; public Control Control; public Button Beside;
        public bool Checked { get { return ((CheckBox)Control).Checked; } }
        public bool Enabled { get { return Control.Enabled; } }
        public string Text { get { return Title.Text; } }
        public string ToolTipText { get { return Hint.Text; } }
        // As a click on the row's switch or button, which does nothing while it is disabled.
        public void PerformClick() { Press(Control); }
        public static void Press(Control control) { if (control.Enabled) typeof(Control).GetMethod("OnClick", Instance).Invoke(control, new object[] { EventArgs.Empty }); }
    }
    public static bool Offered(LauncherForm form, string name) { return (bool)typeof(LauncherForm).GetMethod("AppSettingOffered", Instance).Invoke(form, new object[] { name }); }
    public static Row Any(LauncherForm form, string name)
    {
        // As it opens: a page that is closed is left alone.
        typeof(LauncherForm).GetMethod("AppSettingOffered", Instance).Invoke(form, new object[] { name });
        // As the form keeps it: the order of a panel's controls changes when one is shown for the first time.
        object row = ((System.Collections.IDictionary)typeof(LauncherForm).GetField("appSettingsRows", Instance).GetValue(form))[name];
        Func<string, Control> part = field => (Control)row.GetType().GetField(field).GetValue(row);
        TableLayoutPanel panel = (TableLayoutPanel)part("Panel"); Control control = part("Control");
        return new Row { Panel = panel, Title = (Label)part("Title"), Hint = (Label)part("Hint"), Control = control, Beside = panel.Controls.OfType<Button>().FirstOrDefault(button => button != control) };
    }
    public static Row Find(LauncherForm form, string name) { return Offered(form, name) ? Any(form, name) : null; }
    // Whether the first row sits right above the second in the same section.
    public static bool Above(Row first, Row second)
    {
        TableLayoutPanel section = first == null || second == null ? null : first.Panel.Parent as TableLayoutPanel;
        return section != null && second.Panel.Parent == section && section.GetRow(first.Panel) + 1 == section.GetRow(second.Panel);
    }
    public static bool IsOpen(LauncherForm form) { return typeof(LauncherForm).GetField("appSettingsReturn", Instance).GetValue(form) != null; }
    public static void Open(LauncherForm form) { typeof(LauncherForm).GetMethod("ShowAppSettings", Instance).Invoke(form, null); }
    public static void Close(LauncherForm form) { typeof(LauncherForm).GetMethod("CloseAppSettings", Instance).Invoke(form, new object[] { true }); }
}

// A start from the apps and packs kept at the last one. The shortcuts are disposable, and the state is the test's own.
static class StartupTests
{
    const string Shown = "Kept apps and packs shown", Confirmed = "Kept apps and packs confirmed", Replaced = "Kept apps and packs replaced",
        Again = "Kept apps and packs read again", Kept = "Apps and packs kept for the next start";
    static object Field(LauncherForm form, string name) { return ReapplyTests.Field(form, name); }
    static bool Flag(LauncherForm form, string name) { return (bool)Field(form, name); }
    static string[] Tiles(LauncherForm form) { return ((ListView)Field(form, "apps")).Items.Cast<ListViewItem>().Select(item => item.Text).ToArray(); }
    static bool Confirming(LauncherForm form) { return !((Task)Field(form, "catalogConfirmation")).IsCompleted; }
    static bool Settled(LauncherForm form) { return !Flag(form, "busy") && Field(form, "catalog") != null && !Confirming(form); }
    static bool Reading(LauncherForm form) { return Flag(form, "busy") && Field(form, "catalog") == null && !Confirming(form); }
    // One start of the tray, hidden. first runs in the message loop's first turn after the start's own, which is before
    // any worker can have answered. The tray then closes as Exit closes it.
    static void Start(string source, FixtureConfig fixture, Action<LauncherForm> first)
    {
        Exception failure = null;
        using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (EventWaitHandle stop = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (LauncherForm form = new LauncherForm(source, fixture, true, show, stop))
        using (LauncherContext context = new LauncherContext(form))
        using (System.Windows.Forms.Timer turn = new System.Windows.Forms.Timer { Interval = 1 }) {
            turn.Tick += delegate {
                turn.Stop();
                try {
                    first(form);
                    if (!ReapplyTests.WaitFor(() => Settled(form), 180)) throw new Exception("The start did not settle.");
                    stop.Set();
                }
                catch (Exception error) { failure = error; context.ExitThread(); }
            };
            turn.Start(); Application.Run(context);
            if (failure != null) throw failure;
        }
    }
    // What a start needs a worker for: to read the packs, once they have changed.
    public static void Workers(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        string built = Path.Combine(root, "repair-packs-state"), stand = Path.Combine(root, "startup-stand"), links = Path.Combine(root, "startup-workers-links"), state = Path.Combine(root, "startup-workers-state"), downloads = Path.Combine(state, "downloads");
        if (!Directory.Exists(built)) { Console.WriteLine("SKIP What a start needs a worker for (Test-TrayUI.ps1 made no published pack fixtures)"); return; }
        Directory.CreateDirectory(links); SavedDataTests.CopyFolder(built, state); ShortcutScopeTests.Stand(stand, source);
        // The record of a download is named for the folder of its state.
        foreach (string id in new[] { "Craft-Icons-RepairFixture/Worn", "Craft-Icons-RepairFixture/Later" }) { Func<string, string> record = at => Path.Combine(state, "pack-catalog", "installed", BetterIcon.Windows.FileFacts.PathId(Path.Combine(at, id)) + ".tsv"); File.Move(record(built), record(state)); }
        File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(links, "PhotoCraft.lnk"));
        File.WriteAllText(Path.Combine(state, "tray-preferences.json"), json.Serialize(new Preferences { Theme = ThemeEntry.DefaultThemeId, AppliedTheme = "", IconSize = 48, Hotkey = new HotkeySettings { Enabled = false } }));
        FixtureConfig fixture = new FixtureConfig { ShortcutDirectory = new[] { links }, StateDirectory = state, KeepOpenForAutomation = true, SavedCatalog = true, PackSweepDelay = 1 }; List<string> did = new List<string>();
        Action start = () => {
            string tiles = null;
            Start(stand, fixture, form => { ReapplyTests.WaitFor(() => Settled(form) && (int)Field(form, "packSweeps") == 1, 90); tiles = String.Join("+", Tiles(form)); });
            did.Add(String.Join(" ", ShortcutScopeTests.Started(stand).Split(new[] { ", " }, StringSplitOptions.None).OrderBy(line => line, StringComparer.Ordinal)) + ": " + tiles);
        };
        start(); start(); File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(links, "FilmCraft.lnk")); start();
        // The second half of a picture is empty all at once. Its length and time are what they were.
        string picture = Directory.GetFiles(downloads, "PhotoCraft.png", SearchOption.AllDirectories)[0]; DateTime time = File.GetLastWriteTimeUtc(picture); byte[] bytes = File.ReadAllBytes(picture), whole = File.ReadAllBytes(picture);
        Array.Clear(bytes, bytes.Length / 2, bytes.Length - bytes.Length / 2); File.WriteAllBytes(picture, bytes); File.SetLastWriteTimeUtc(picture, time); start(); start();
        // A copy that an earlier update of a pack left behind, beside a whole one.
        File.WriteAllBytes(picture, whole); File.SetLastWriteTimeUtc(picture, time); string copy = Path.GetDirectoryName(picture), signature = copy.Substring(0, copy.IndexOf('\\', downloads.Length + 1)); SavedDataTests.CopyFolder(copy, Path.Combine(downloads, new string('a', 64)) + copy.Substring(signature.Length)); start(); bool gone = !Directory.Exists(Path.Combine(downloads, new string('a', 64))); start(); start();
        check(gone && did.SequenceEqual(new[] { "Catalog: PhotoCraft", ": PhotoCraft", ": FilmCraft+PhotoCraft", "Catalog: FilmCraft+PhotoCraft", ": FilmCraft+PhotoCraft", "Catalog: FilmCraft+PhotoCraft", "Catalog: FilmCraft+PhotoCraft", ": FilmCraft+PhotoCraft" }),
            "A start asks a worker only for packs that have changed since the last one. Without one it finds a new app, and removes a copy of a pack that nothing uses (" + String.Join("; ", did) + ", " + gone + ")");
    }
    // An app's shortcut that another program holds as BetterIcon starts and reads the apps again (ShortcutScopeTests.Holder).
    public static void Held(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        string links = Path.Combine(root, "startup-held-links"), state = Path.Combine(root, "startup-held-state"), vector = Path.Combine(links, "VectorCraft.lnk"); Directory.CreateDirectory(links); Directory.CreateDirectory(state);
        // There for an hour, so that a look after app updates that finds nothing to do is remembered.
        foreach (string file in new[] { Path.Combine(links, "PhotoCraft.lnk"), vector }) { File.Copy(Path.Combine(root, "PhotoCraft.lnk"), file); File.SetCreationTimeUtc(file, DateTime.UtcNow.AddHours(-1)); File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-1)); }
        File.WriteAllText(Path.Combine(state, "tray-preferences.json"), json.Serialize(new Preferences { Theme = ThemeEntry.DefaultThemeId, AppliedTheme = "", IconSize = 48, Hotkey = new HotkeySettings { Enabled = false } }));
        FixtureConfig fixture = new FixtureConfig { ShortcutDirectory = new[] { links }, StateDirectory = state, KeepOpenForAutomation = true, SavedCatalog = true, AutomaticReconcile = true, InstallerBusyFile = Path.Combine(state, "no installer"), BackgroundTimeScale = ReapplyTests.Scale };
        Func<int> looked = () => ReapplyTests.ExactEvents(state, "Reapply finished"), workers = () => ReapplyTests.Events(state, "Reapply started"); Func<LauncherForm, string> tiles = form => String.Join("+", Tiles(form)); List<string> did = new List<string>();
        Action<LauncherForm, int> look = (form, before) => { if (!ReapplyTests.WaitFor(() => looked() > before && !ReapplyTests.Running(form), 90)) throw new Exception("The look after app updates did not end."); };
        Start(source, fixture, form => look(form, 0));
        int started = workers(), seen = looked();
        using (ShortcutScopeTests.Holder other = new ShortcutScopeTests.Holder(false, vector)) Start(source, fixture, form => { ReapplyTests.WaitFor(() => Settled(form), 90); did.Add(tiles(form)); look(form, seen); });
        // Held for longer than BetterIcon waits, and free again as it next looks after app updates. That needs no worker.
        using (ShortcutScopeTests.Holder other = new ShortcutScopeTests.Holder(true, vector)) Start(source, fixture, form => {
            ReapplyTests.WaitFor(() => Settled(form), 90); did.Add(tiles(form)); other.Dispose(); look(form, looked()); did.Add(tiles(form));
        });
        did.Add(workers() - started + " workers");
        check(did.SequenceEqual(new[] { "PhotoCraft+VectorCraft", "PhotoCraft", "PhotoCraft+VectorCraft", "0 workers" }), "An app whose shortcut another program holds for a moment as BetterIcon starts stays in the Launcher, and one held for longer is back with the next look after app updates (" + String.Join("; ", did) + ")");
        // A folder that BetterIcon may not look into.
        string closed = Directory.CreateDirectory(Path.Combine(links, "closed")).FullName; System.Security.AccessControl.DirectorySecurity rights = Directory.GetAccessControl(closed); did.Clear();
        var never = new System.Security.AccessControl.FileSystemAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User, System.Security.AccessControl.FileSystemRights.ListDirectory, System.Security.AccessControl.AccessControlType.Deny); rights.AddAccessRule(never); Directory.SetAccessControl(closed, rights);
        try {
            Start(source, fixture, form => {
                did.Add(ShortcutScopeTests.Answer(form, () => (Task)Field(form, "catalogConfirmation"), window => window.DialogResult = DialogResult.OK) + " windows"); did.Add(tiles(form)); did.Add(((Label)Field(form, "status")).Text); did.Add((string)Field(form, "launcherResult"));
            });
        }
        finally { rights.RemoveAccessRule(never); Directory.SetAccessControl(closed, rights); }
        check(did[0] == "0 windows" && did[1] == "PhotoCraft+VectorCraft" && did[2].Contains(closed) && did[3] == did[2], "Apps that can't be read as BetterIcon starts with nobody there open no window: the kept ones stay, and both lines say what is wrong (" + String.Join("; ", did) + ")");
    }
    static void Signatures(Action<bool, string> check)
    {
        Func<string, string, int, AppEntry> app = (name, shortcut, index) => new AppEntry { Application = "PhotoCraft", Name = name, Shortcut = shortcut, IconIndex = index };
        Func<AppEntry, Dictionary<string, string>, bool, string> sign = (entry, table, download) => {
            Catalog catalog = new Catalog { Version = "1", Apps = new[] { entry }, PackAliases = new Dictionary<string, string> { { "Old/Pack", "New/Pack" } } };
            ThemeEntry pack = new ThemeEntry { Id = "Pack/One", Name = "One", NeedsDownload = download, FileIcons = table,
                Icons = new[] { new ThemeIcon { Application = "PhotoCraft", Path = @"C:\Packs\One\PhotoCraft.png" } } };
            return StartupCatalog.Signature(catalog, new[] { pack });
        };
        var forward = new Dictionary<string, string> { { ".pcraft", "a.png" }, { ".vcraft", "b.png" } };
        var backward = new Dictionary<string, string> { { ".vcraft", "b.png" }, { ".pcraft", "a.png" } };
        var other = new Dictionary<string, string> { { ".pcraft", "a.png" }, { ".vcraft", "c.png" } };
        string basis = sign(app("PhotoCraft", "one", 0), forward, false);
        check(basis == sign(app("PhotoCraft", "one", 0), backward, false), "The same apps and packs have the same signature, whatever order a table's entries come in");
        check(basis != sign(app("PhotoCraft", "one", 1), forward, false) && basis != sign(app("PhotoCraft", "one", 0), forward, true) && basis != sign(app("PhotoCraft", "one", 0), other, false)
            && basis != sign(app("PhotoCraft", "one", 0), null, false) && sign(app("ab", "c", 0), forward, false) != sign(app("a", "bc", 0), forward, false),
            "A different number, flag, table entry, missing table or split of two texts gives another signature");
    }
    public static void Run(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        Signatures(check);
        string links = Path.Combine(root, "startup-links"), state = Path.Combine(root, "startup-state"), kept = Path.Combine(state, StartupCatalog.FileName);
        Directory.CreateDirectory(links); Directory.CreateDirectory(state);
        File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(links, "PhotoCraft.lnk"));
        string vector = Path.Combine(links, "VectorCraft.lnk"), probe = Path.Combine(root, "LaunchProbe.exe");
        File.WriteAllText(Path.Combine(state, "tray-preferences.json"), json.Serialize(new Preferences { IconSize = 48, Hotkey = new HotkeySettings { Enabled = false } }));
        FixtureConfig fixture = new FixtureConfig { ShortcutDirectory = new[] { links }, StateDirectory = state, KeepOpenForAutomation = true, SavedCatalog = true };
        Func<string, int> events = name => ReapplyTests.ExactEvents(state, name);
        JavaScriptSerializer large = new JavaScriptSerializer { MaxJsonLength = 16777216 };
        string[] one = { "PhotoCraft" }, two = { "PhotoCraft", "VectorCraft" };
        string build = null;

        // Nothing is kept yet.
        Start(source, fixture, form => {
            bool reading = Reading(form);
            check(reading && ReapplyTests.WaitFor(() => Settled(form), 180) && events(Shown) == 0 && !Flag(form, "catalogUnconfirmed") && Tiles(form).SequenceEqual(one),
                "A start with no kept apps and packs reads them before the window can be used");
            Catalog catalog = (Catalog)Field(form, "catalog"); ThemeEntry[] themes = (ThemeEntry[])Field(form, "bundledThemes");
            build = (string)Field(form, "savedCatalogBuild");
            string copy = Path.Combine(root, "startup-copy.json");
            File.WriteAllText(copy, StartupCatalog.Text(build, catalog, themes));
            Catalog back = StartupCatalog.Read(copy, build);
            check(back != null && StartupCatalog.Signature(back, back.Themes) == StartupCatalog.Signature(catalog, themes) && back.Themes.Length == themes.Length && themes.Length > 1,
                "Kept apps and packs read back as the same apps and packs");
            check(StartupCatalog.Read(Path.Combine(root, "no such file.json"), build) == null, "A missing file gives no kept apps and packs");
        });
        check(File.Exists(kept) && events(Kept) == 1 && StartupCatalog.Read(kept, build) != null, "The apps and packs on screen are kept as the tray closes");

        // Nothing changed while the tray was closed.
        DateTime written = File.GetLastWriteTimeUtc(kept); byte[] bytes = File.ReadAllBytes(kept);
        Start(source, fixture, form => {
            check(!Flag(form, "appSettingsBuilt") && ((Control)Field(form, "appSettingsView")).Controls.Count == 0, "A start does not build the Settings page, which is built when it is first opened");
            Catalog shown = (Catalog)Field(form, "catalog"); ListView apps = (ListView)Field(form, "apps");
            ListViewItem tile = apps.Items.Count == 1 ? apps.Items[0] : null; int epoch = (int)Field(form, "catalogEpoch");
            check(shown != null && !Flag(form, "busy") && Flag(form, "catalogUnconfirmed") && Confirming(form) && events(Shown) == 1 && Tiles(form).SequenceEqual(one)
                && ((Control)Field(form, "apply")).Enabled && ((Control)Field(form, "themes")).Enabled && !((IconGridView)apps).InputBlocked && !((Control)Field(form, "loadingPanel")).Visible
                && form.Text.EndsWith(shown.Version),
                "The next start shows the kept apps and packs at once, with nothing disabled, before they have been read again");
            // Manage Icons has them as it opens (SpeedTests).
            ((TabControl)Field(form, "pages")).SelectedIndex = 1; int icons = ((ListView)Field(form, "packPreview")).Items.Count; ((TabControl)Field(form, "pages")).SelectedIndex = 0;
            check(icons > 0 && Flag(form, "catalogUnconfirmed"), "So does Manage Icons, whose tab can be opened as early (" + icons + " icons)");
            check(ReapplyTests.WaitFor(() => !Confirming(form), 180) && !Flag(form, "catalogUnconfirmed") && events(Confirmed) == 1 && events(Replaced) == 0 && events(Again) == 0
                && ReferenceEquals(Field(form, "catalog"), shown) && apps.Items.Count == 1 && ReferenceEquals(apps.Items[0], tile) && (int)Field(form, "catalogEpoch") == epoch,
                "A reading in the background that finds them unchanged draws nothing again and starts no operation");
        });
        check(File.GetLastWriteTimeUtc(kept) == written && File.ReadAllBytes(kept).SequenceEqual(bytes) && events(Kept) == 1, "Unchanged apps and packs are not written again");

        // An app was installed while the tray was closed.
        ReapplyTests.WriteShortcut(vector, probe, "", null, null);
        Start(source, fixture, form => {
            Catalog shown = (Catalog)Field(form, "catalog"); int epoch = (int)Field(form, "catalogEpoch");
            check(Flag(form, "catalogUnconfirmed") && !Flag(form, "busy") && Tiles(form).SequenceEqual(one), "An app installed while BetterIcon was closed is not among the kept apps");
            check(ReapplyTests.WaitFor(() => !Confirming(form), 180) && !Flag(form, "catalogUnconfirmed") && events(Replaced) == 1 && events(Confirmed) == 1 && Tiles(form).SequenceEqual(two)
                && !ReferenceEquals(Field(form, "catalog"), shown) && (int)Field(form, "catalogEpoch") == epoch + 1 && !Flag(form, "busy"),
                "The reading in the background shows it once it is done, without an operation (replaced " + events(Replaced) + ", confirmed " + events(Confirmed) +
                ", tiles " + String.Join("|", Tiles(form)) + ", epoch " + (int)Field(form, "catalogEpoch") + " from " + epoch + ", busy " + Flag(form, "busy") +
                ", shortcut " + File.Exists(vector) + ", target " + File.Exists(probe) + ", read apps " +
                String.Join("|", ((Catalog)Field(form, "catalog")).Apps.Select(app => app.Application + "=" + Path.GetFileName(app.Shortcut))) + ")");
            check(ReapplyTests.WaitFor(() => events(Kept) == 2, 20) && File.ReadAllText(kept).Contains("VectorCraft.lnk"), "What the reading found is kept a moment later, while the tray runs");
        });

        // An app was removed while the tray was closed, and an operation runs while the apps and packs are read again.
        File.Delete(vector);
        Start(source, fixture, form => {
            Catalog shown = (Catalog)Field(form, "catalog");
            ReapplyTests.Call(form, "SetBusy", true, "A test operation");
            bool ended = ReapplyTests.WaitFor(() => events(Again) > 0, 180);
            check(ended && ReferenceEquals(Field(form, "catalog"), shown) && Flag(form, "catalogUnconfirmed") && Tiles(form).SequenceEqual(two) && events(Replaced) == 1,
                "A reading that ends while an operation runs is not shown");
            ReapplyTests.Call(form, "SetBusy", false, null);
            check(ReapplyTests.WaitFor(() => !Confirming(form), 180) && !Flag(form, "catalogUnconfirmed") && events(Replaced) == 2 && Tiles(form).SequenceEqual(one),
                "The apps and packs are read again once the operation is over, and shown then");
        });

        // The user asks for the apps to be read while the reading in the background runs.
        ReapplyTests.WriteShortcut(vector, probe, "", null, null);
        Start(source, fixture, form => {
            Task asked = (Task)ReapplyTests.Call(form, "RefreshCatalog");
            bool free = !Flag(form, "busy") && !asked.IsCompleted && Tiles(form).SequenceEqual(one);
            check(free && ReapplyTests.WaitFor(() => asked.IsCompleted, 180) && !Flag(form, "catalogUnconfirmed") && Tiles(form).SequenceEqual(two)
                && ReapplyTests.WaitFor(() => !Confirming(form), 180) && events(Replaced) == 2 && events(Confirmed) == 1 && Tiles(form).SequenceEqual(two),
                "A reading the user asks for meanwhile confirms the apps and packs, and the one in the background shows nothing more");
        });

        // A file of the build before an update, whose folder is gone, and with it a pack that was chosen.
        int shownBefore = events(Shown), replacedBefore = events(Replaced); string preferencesPath = Path.Combine(state, "tray-preferences.json"), asSaved = File.ReadAllText(preferencesPath);
        StartupCatalog other = large.Deserialize<StartupCatalog>(File.ReadAllText(kept));
        ThemeEntry gone = other.Themes.First(theme => theme.Icons.Length > 2 && theme.Name == "Pop"); Func<string, string> moved = path => Path.Combine(root, "the version before", Path.GetFileName(path)); int many = gone.IconCount;
        foreach (ThemeIcon icon in gone.Icons) { icon.Path = moved(icon.Path); icon.PreviewPath = null; }
        other.Build = "another build"; other.Version = "1.0.0"; File.WriteAllText(kept, large.Serialize(other));
        Preferences chosen = json.Deserialize<Preferences>(asSaved); chosen.Theme = gone.Id; File.WriteAllText(preferencesPath, json.Serialize(chosen));
        Start(source, fixture, form => {
            Catalog shown = (Catalog)Field(form, "catalog"); ThemeEntry pack = ((ThemeEntry[])Field(form, "bundledThemes")).Single(theme => theme.Id == gone.Id);
            bool atOnce = shown != null && !Flag(form, "busy") && Flag(form, "catalogUnconfirmed") && events(Shown) == shownBefore + 1 && Tiles(form).SequenceEqual(two), left = pack.NeedsDownload && pack.Icons.Length == 0 && pack.IconCount == many;
            string title = form.Text; Func<string> saved = () => json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).Theme; string stays = saved();
            check(atOnce && left && stays == gone.Id && !title.Contains("1.0.0") && title.EndsWith(typeof(LauncherForm).Assembly.GetName().Version.ToString(3)),
                "After an update the apps and packs the build before kept are shown at once, with this version's number. A pack whose folder is gone isn't drawn, and stays the chosen one (" + String.Join(", ", atOnce, left, stays, title) + ")");
            check(ReapplyTests.WaitFor(() => !Confirming(form), 180) && !Flag(form, "catalogUnconfirmed") && events(Replaced) == replacedBefore + 1 && Tiles(form).SequenceEqual(two) && saved() == gone.Id && ((ThemeEntry)((ComboBox)Field(form, "themes")).SelectedItem).Id == gone.Id,
                "The reading beside the window then takes their place, and the chosen pack is there again");
        });
        check(large.Deserialize<StartupCatalog>(File.ReadAllText(kept)).Build == build, "This build's apps and packs then take the other build's place");
        File.WriteAllText(preferencesPath, asSaved);
        // One that this build reads otherwise than the one that wrote it, and one that cannot be read.
        shownBefore = events(Shown); other = large.Deserialize<StartupCatalog>(File.ReadAllText(kept)); other.Format--; File.WriteAllText(kept, large.Serialize(other));
        Start(source, fixture, form => {
            bool reading = Reading(form);
            check(reading && ReapplyTests.WaitFor(() => Settled(form), 180) && events(Shown) == shownBefore && Tiles(form).SequenceEqual(two),
                "Apps and packs kept in a way this build reads otherwise are not shown: it reads them first");
        });
        check(StartupCatalog.Read(kept, build) != null, "This build's then take their place");
        File.WriteAllText(kept, "{\"Build\":");
        Start(source, fixture, form => {
            bool reading = Reading(form);
            check(reading && ReapplyTests.WaitFor(() => Settled(form), 180) && events(Shown) == shownBefore && Tiles(form).SequenceEqual(two),
                "A kept file that cannot be read is passed over, and the apps and packs are read first");
        });
        check(StartupCatalog.Read(kept, build) != null && shownBefore == 5, "A file that could not be read is replaced, and five of these starts showed kept apps and packs");
    }
}

// The Settings page and the tray menu that sends people to it, on the main fixture's window.
static class SettingsTests
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    static object Field(LauncherForm form, string name) { return typeof(LauncherForm).GetField(name, Instance).GetValue(form); }
    static void Set(LauncherForm form, string name, object value) { typeof(LauncherForm).GetField(name, Instance).SetValue(form, value); }
    static object Call(LauncherForm form, string name, params object[] arguments) { return typeof(LauncherForm).GetMethod(name, Instance).Invoke(form, arguments); }
    static void Click(Control control) { typeof(Control).GetMethod("OnClick", Instance).Invoke(control, new object[] { EventArgs.Empty }); }
    static string[] Menu(LauncherForm form)
    {
        return TrayTests.TrayMenu(form).Items.Cast<ToolStripItem>().Select(item => item is ToolStripSeparator ? "-" : item.Text).ToArray();
    }
    static ToolStripMenuItem MenuItem(LauncherForm form, string text) { return TrayTests.TrayMenu(form).Items.OfType<ToolStripMenuItem>().Single(item => item.Text == text); }
    // The colors at the two places a switch's thumb can sit: left while it is off, right while it is on.
    static Color[] ThumbPlaces(ToggleSwitch box)
    {
        RectangleF track = (RectangleF)typeof(ToggleSwitch).GetProperty("Track", Instance).GetValue(box, null);
        float size = track.Height - 7f;
        using (Bitmap image = new Bitmap(box.Width, box.Height)) {
            box.DrawToBitmap(image, new Rectangle(Point.Empty, box.Size));
            int y = (int)(track.Top + track.Height / 2f);
            return new[] { image.GetPixel((int)(track.Left + 3.5f + size / 2f), y), image.GetPixel((int)(track.Right - 3.5f - size / 2f), y) };
        }
    }
    // The columns of a button that its picture covers: the first and the last.
    static int[] Ink(Control control)
    {
        int left = control.Width, right = -1;
        using (Bitmap image = new Bitmap(control.Width, control.Height)) {
            control.DrawToBitmap(image, new Rectangle(Point.Empty, control.Size));
            Color paper = control.BackColor;
            for (int x = 0; x < control.Width; x++) for (int y = 0; y < control.Height; y++) {
                Color pixel = image.GetPixel(x, y);
                if (Math.Abs(pixel.R - paper.R) + Math.Abs(pixel.G - paper.G) + Math.Abs(pixel.B - paper.B) <= 40) continue;
                left = Math.Min(left, x); right = Math.Max(right, x);
            }
        }
        return new[] { left, right };
    }
    static bool Same(Color one, Color other) { return one.R == other.R && one.G == other.G && one.B == other.B; }
    // Nothing runs and no pack is being drawn.
    static bool Settle(LauncherForm form, double seconds)
    {
        return ReapplyTests.WaitFor(() => {
            Task load = (Task)Field(form, "packLoadTask");
            return !ReapplyTests.Running(form) && (load == null || load.IsCompleted);
        }, seconds);
    }
    public static void Run(LauncherForm form, string preferencesPath, Action<bool, string> check)
    {
        TabControl pages = (TabControl)Field(form, "pages");
        Control view = (Control)Field(form, "appSettingsView");
        Label status = (Label)Field(form, "status"), repeated = (Label)Field(form, "appSettingsStatus");
        Button fromLauncher = (Button)Field(form, "launcherSettings"), fromManage = (Button)Field(form, "manageSettings");
        Button modeButton = (Button)Field(form, "appearanceModeButton"), iconButton = (Button)Field(form, "appIconButton");
        LinkLabel shortcutLink = (LinkLabel)Field(form, "launcherShortcut"), versionLink = (LinkLabel)Field(form, "appVersion");
        Button back = (Button)Field(form, "appSettingsBack");
        ToolTip tips = (ToolTip)Field(form, "appearanceTips");
        Preferences live = (Preferences)Field(form, "preferences");
        AppearancePalette palette = (AppearancePalette)Field(form, "appearancePalette");
        int previousPage = pages.SelectedIndex;
        bool wasVisible = form.Visible;
        Settle(form, 60);
        TrayTests.SavedSize(form, preferencesPath); byte[] preferences = File.ReadAllBytes(preferencesPath);
        string statusBefore = status.Text;
        ResultItem[] pendingBefore = (ResultItem[])Field(form, "pendingShared");
        AppEntry[] buildsBefore = (AppEntry[])Field(form, "developerBuilds");
        bool webpBefore = (bool)Field(form, "webpOffered"), setupBefore = (bool)Field(form, "setupOffered");
        try {
            // The gears that lead to the page, at the lower right of both tabs.
            form.ShowManager(); pages.SelectedIndex = 1; Size manage = form.Size;
            Control foot = fromManage.Parent;
            // How far a gear is from the window's right and lower edges.
            Func<Button, Size> corner = button => {
                Rectangle place = form.RectangleToClient(button.RectangleToScreen(button.ClientRectangle));
                return new Size(form.ClientSize.Width - place.Right, form.ClientSize.Height - place.Bottom);
            };
            Size manageCorner = corner(fromManage);
            bool manageGear = fromManage.Visible && fromManage.Image != null && fromManage.Text == "" && fromManage.AccessibleName == "Settings" && foot == versionLink.Parent &&
                versionLink.Left <= foot.Padding.Left + 8 && versionLink.Right <= modeButton.Left && modeButton.Right <= iconButton.Left && iconButton.Right <= fromManage.Left &&
                fromManage.Right == foot.ClientSize.Width - foot.Padding.Right && !String.IsNullOrEmpty(tips.GetToolTip(fromManage));
            Button manageHelpButton = (Button)Field(form, "manageHelp");
            int[] moon = Ink(modeButton), brand = Ink(iconButton), helpInk = Ink(manageHelpButton), gear = Ink(fromManage);
            // The same boxes at the same distance, each with its picture in the middle.
            bool even = modeButton.Size == iconButton.Size && iconButton.Size == manageHelpButton.Size && manageHelpButton.Size == fromManage.Size &&
                iconButton.Left - modeButton.Left == manageHelpButton.Left - iconButton.Left && manageHelpButton.Left - iconButton.Left == fromManage.Left - manageHelpButton.Left &&
                iconButton.Left > modeButton.Right && new[] { moon, brand, helpInk, gear }.All(ink => ink[1] > ink[0] && Math.Abs(ink[0] + ink[1] - fromManage.Width) <= 6);
            pages.SelectedIndex = 0; Size launcher = form.Size;
            // After the shortcut on one line, or at the right of a line of its wrapped text (the compact Launcher's check).
            check(manageGear && fromLauncher.Visible && fromLauncher.Image != null && fromLauncher.AccessibleName == "Settings" && fromLauncher.Parent == shortcutLink.Parent && shortcutLink.Left == 0 &&
                (fromLauncher.Left >= shortcutLink.Right || shortcutLink.Height > fromLauncher.Height) && fromLauncher.Right == fromLauncher.Parent.ClientSize.Width - 6 &&
                fromLauncher.Parent.ClientRectangle.Contains(fromLauncher.Bounds) && !String.IsNullOrEmpty(tips.GetToolTip(fromLauncher)),
                "Both tabs have a Settings gear at the lower right: after the written-out shortcut in the Launcher, and after the version, the appearance button and BetterIcon's icon in Manage Icons");
            check(even, "In Manage Icons the appearance button, BetterIcon's icon, Help and the gear are the same size and evenly spaced, each with its picture in the middle (" +
                modeButton.Left + ", " + iconButton.Left + ", " + manageHelpButton.Left + ", " + fromManage.Left + ")");
            int[] launcherGear = Ink(fromLauncher);
            bool oneGear = fromLauncher.Size == fromManage.Size && fromLauncher.Image.Size == fromManage.Image.Size && corner(fromLauncher) == manageCorner &&
                launcherGear[1] - launcherGear[0] == gear[1] - gear[0];
            check(oneGear, "The Launcher's Settings gear is as large as the one in Manage Icons and as far from the window's corner" + (oneGear ? "" :
                ": " + fromLauncher.Size + " and " + fromManage.Size + ", pictures " + fromLauncher.Image.Size + " and " + fromManage.Image.Size +
                ", from the corner " + corner(fromLauncher) + " and " + manageCorner));

            // From the Launcher: the page takes the tabs' place, at the size of Manage Icons.
            Click(fromLauncher); Application.DoEvents();
            Label title = (Label)view.Controls.Find("AppSettingsTitle", true).Single();
            check(SettingsPage.IsOpen(form) && view.Visible && !pages.Visible && view.Bounds == pages.Bounds && form.Size == manage && title.Visible && title.Text == "Settings" && back.Visible,
                "The Settings page takes the place of the two tabs in the same window, at the size of Manage Icons");
            status.Text = "A word on the status line.";
            bool carried = repeated.Visible && repeated.Text == "A word on the status line.";
            status.Text = statusBefore;
            check(carried && repeated.Text == statusBefore, "The page repeats the status line of Manage Icons, which it covers");
            int size = live.IconSize;
            check(!(bool)Call(form, "ManageIconSizeWheel", back.Handle, 120) && live.IconSize == size, "Ctrl and the mouse wheel change no icon size on the Settings page");

            // What the page offers follows what applies. These states are set by hand, and nothing runs while they are.
            string[] always = { "LauncherShortcutSetting", "CheckForUpdatesSetting", "FooterSizeSetting", "SwitchToOpenSetting", "LookAgainSetting" };
            string[] sometimes = { "DeveloperBuildsSetting", "DevTagSetting", "AppOrderSetting", "RemovedPacksSetting", "SharedShortcutsSetting", "WebPSupportSetting", "SetupDownloadsSetting" };
            string[] every = always.Concat(sometimes).Concat(new[] { "OpenAtLoginSetting", "BeyondArtCraftSetting", "AddedAppsSetting", "AutomaticSharedSetting" }).ToArray();
            // What assistive technology says of each button: what it does. A switch has the name of its row.
            Dictionary<string, string> spoken = new Dictionary<string, string> { { "LauncherShortcutSetting", "Change the Launcher shortcut" }, { "FooterSizeSetting", "Footer size" }, { "AppOrderSetting", "Reset the app order" }, { "LookAgainSetting", "Look for new apps and packs" }, { "RemovedPacksSetting", "Show the removed packs again" },
                { "AddedAppsSetting", "Add app..." }, { "SharedShortcutsSetting", "Apply your icons to shared shortcuts" }, { "WebPSupportSetting", "Install WebP support" }, { "SetupDownloadsSetting", "Download what you chose in Setup" } };
            // The rows as the page has them, from top to bottom, and no other.
            Func<Control, IEnumerable<Control>> inOrder = table => table.Controls.Cast<Control>().OrderBy(part => ((TableLayoutPanel)table).GetRow(part));
            string[] rows = inOrder(view.Controls.Find("AppSettingsContent", true).Single()).SelectMany(inOrder).Select(part => part.Name).Where(name => name.EndsWith("Setting", StringComparison.Ordinal)).ToArray();
            check(rows.SequenceEqual(new[] { "OpenAtLoginSetting", "LauncherShortcutSetting", "CheckForUpdatesSetting", "FooterSizeSetting", "SwitchToOpenSetting", "DeveloperBuildsSetting", "DevTagSetting", "AppOrderSetting", "LookAgainSetting", "RemovedPacksSetting",
                "BeyondArtCraftSetting", "AddedAppsSetting", "AutomaticSharedSetting", "SharedShortcutsSetting", "WebPSupportSetting", "SetupDownloadsSetting" }), "The page has one row for each thing to set: updates, looking for apps and packs, and the added apps are one row each (" + String.Join(", ", rows) + ")");
            Func<string, bool> shown = name => SettingsPage.Offered(form, name) && SettingsPage.Any(form, name).Panel.Visible;
            Func<string, bool> gone = name => !SettingsPage.Offered(form, name) && !SettingsPage.Any(form, name).Panel.Visible;
            Func<string, bool> section = name => view.Controls.Find(name, true).Single().Visible;
            string[] usual = { "Open BetterIcon", "Open an app", "Manage Icons...", "Settings...", "-", "Exit BetterIcon" };
            string[] waiting = { "Open BetterIcon", "Open an app", "Manage Icons...", "Settings...", "-", "Apply your icons to shared shortcuts...", "-", "Exit BetterIcon" };
            // Every other group in view stands on a band with round corners, in the theme's color, and its rows and buttons with it. The
            // others stand on the page. Which ones is counted among those that are there.
            Control groups = view.Controls.Find("AppSettingsContent", true).Single(); List<string> unshaded = new List<string>(); List<int> inView = new List<int>();
            Action<string> bands = when => {
                bool shade = false; int many = 0;
                using (Bitmap page = new Bitmap(groups.Width, groups.Height)) {
                    groups.DrawToBitmap(page, new Rectangle(Point.Empty, groups.Size));
                    foreach (SettingsGroup group in inOrder(groups).Where(part => part.Visible)) {
                        shade = !shade; many++; AppearancePalette now = (AppearancePalette)Field(form, "appearancePalette"); Color wanted = shade ? now.Band : now.Surface;
                        Color[] corners = new[] { new Point(group.Left, group.Top), new Point(group.Right - 1, group.Top), new Point(group.Left, group.Bottom - 1), new Point(group.Right - 1, group.Bottom - 1) }.Select(at => page.GetPixel(at.X, at.Y)).ToArray();
                        Color[] edges = new[] { new Point(group.Left, group.Top + group.Height / 2), new Point(group.Right - 1, group.Top + group.Height / 2), new Point(group.Left + group.Width / 2, group.Top), new Point(group.Left + group.Width / 2, group.Bottom - 1) }.Select(at => page.GetPixel(at.X, at.Y)).ToArray();
                        Control[] inside = every.Select(name => SettingsPage.Any(form, name).Panel).Where(panel => panel.Parent == group && panel.Visible).SelectMany(panel => new Control[] { panel }.Concat(panel.Controls.Cast<Control>())).ToArray();
                        if (group.Shaded != shade || !corners.All(color => Same(color, now.Surface)) || !edges.All(color => Same(color, wanted)) || inside.Length < 3 || !inside.All(part => Same(part.BackColor, wanted)))
                            unshaded.Add(when + ", " + group.Name + ": shaded " + group.Shaded + ", corners " + String.Join(" ", corners) + ", edges " + String.Join(" ", edges) + ", wanted " + wanted);
                    }
                }
                inView.Add(many);
            };
            bool bare, full, plainMenu, sharedMenu, switchDrawn, named; List<string> trouble = new List<string>(); string[] orderBefore = live.AppOrder; int removedBefore = (int)Field(form, "removedPacks");
            try {
                Set(form, "pendingShared", new ResultItem[0]); Set(form, "developerBuilds", new AppEntry[0]); Set(form, "webpOffered", false); Set(form, "setupOffered", false); Set(form, "removedPacks", 0); live.AppOrder = new string[0];
                Call(form, "BuildTrayMenu");
                bool automatic = SettingsPage.Offered(form, "AutomaticSharedSetting");
                bare = always.All(shown) && sometimes.All(gone) && // The Launcher's section always has the switch for open apps.
                    section("GeneralSettingsSection") && section("AppsAndPacksSettingsSection") && section("LauncherSettingsSection") &&
                    section("SharedShortcutsSettingsSection") == automatic && !section("DownloadsSettingsSection");
                plainMenu = Menu(form).SequenceEqual(usual); bands("what applies always");
                Set(form, "pendingShared", new[] { new ResultItem { Shortcut = Path.Combine(Path.GetTempPath(), "PhotoCraft.lnk"), Hash = "a" } });
                Set(form, "developerBuilds", new[] { new AppEntry { Application = "PhotoCraft", Name = "PhotoCraft Nightly", DeveloperBuild = true, Version = "0.1.0", Target = Application.ExecutablePath } });
                Set(form, "webpOffered", true); Set(form, "setupOffered", true); Set(form, "removedPacks", 2); live.AppOrder = new[] { "PhotoCraft" };
                Call(form, "BuildTrayMenu");
                SettingsPage.Row builds = SettingsPage.Any(form, "DeveloperBuildsSetting"), tag = SettingsPage.Any(form, "DevTagSetting"), shared = SettingsPage.Any(form, "SharedShortcutsSetting");
                full = always.All(shown) && sometimes.All(shown) && new[] { "GeneralSettingsSection", "LauncherSettingsSection", "AppsAndPacksSettingsSection", "SharedShortcutsSettingsSection", "DownloadsSettingsSection" }.All(section) &&
                    builds.Checked == live.ShowDeveloperBuilds && tag.Checked == live.ShowDevTag && tag.Enabled == live.ShowDeveloperBuilds && SettingsPage.Above(builds, tag) &&
                    shared.Text == "1 shared shortcut waits for your icons" && shared.Hint.Text == "Windows asks for permission." && shared.Enabled && SettingsPage.Any(form, "RemovedPacksSetting").Hint.Text == "2 packs you took off the lists." && SettingsPage.Any(form, "AppOrderSetting").Hint.Text == "You arranged the apps yourself.";
                sharedMenu = Menu(form).SequenceEqual(waiting); bands("everything");
                // Another theme, with the page open, and back.
                string modeWas = live.AppearanceMode, styleWas = live.AppIconStyle;
                try { foreach (string look in new[] { "Light mauve", "Dark contrast" }) { live.AppearanceMode = look.Split(' ')[0]; live.AppIconStyle = look.Split(' ')[1]; Call(form, "ApplyAppearance"); bands(look); } }
                finally { live.AppearanceMode = modeWas; live.AppIconStyle = styleWas; Call(form, "ApplyAppearance"); }
                // Every row at once: its switch says what it is and its button what it does, with the line under it or, where there is
                // none, with what its tooltip says.
                named = every.All(name => {
                    SettingsPage.Row row = SettingsPage.Any(form, name); string tip = tips.GetToolTip(row.Control);
                    return !String.IsNullOrEmpty(tip) && tips.GetToolTip(row.Panel) == tip && tips.GetToolTip(row.Title) == tip && row.Control.AccessibilityObject.Name == (row.Control is ToggleSwitch ? row.Title.Text : spoken[name]) && row.Title.Text.Length > 0 && row.Control.TabStop &&
                        row.Control.AccessibleDescription == (row.Hint.Text.Length > 0 ? row.Hint.Text : tip) && (row.Beside == null || (row.Beside.Text.Length > 0 && !String.IsNullOrEmpty(tips.GetToolTip(row.Beside)) && row.Beside.AccessibleDescription == tips.GetToolTip(row.Beside)));
                }) && !String.IsNullOrEmpty(tips.GetToolTip(back)) && back.AccessibleName == "Back";
                // Each line is one line, also in the smallest window, and a row without one has its title in the middle.
                Size asOpened = form.Size;
                foreach (Size window in new[] { form.MinimumSize, asOpened }) {
                    form.Size = window; form.PerformLayout(); Application.DoEvents();
                    string problem = (string)typeof(TrayTests).GetMethod("SettingsLayoutProblem", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { view }); if (problem != null) trouble.Add(window + " " + problem);
                    foreach (string name in every.Where(shown)) {
                        SettingsPage.Row row = SettingsPage.Any(form, name); int middle = row.Control.Top + row.Control.Height / 2;
                        if (row.Hint.Text.Length > 0 && (row.Hint.Height > row.Hint.Font.Height + 4 || row.Hint.GetPreferredSize(Size.Empty).Width > row.Hint.Width || !row.Hint.Visible)) trouble.Add(window + " " + name + " needs more than a line: " + row.Hint.Text);
                        if (row.Hint.Text.Length == 0 && (row.Hint.Visible || Math.Abs(row.Title.Top + row.Title.Height / 2 - middle) > 2)) trouble.Add(window + " " + name + " is not in the middle");
                        if (row.Beside != null && (Math.Abs(row.Beside.Top + row.Beside.Height / 2 - middle) > 1 || row.Beside.Right > row.Control.Left || row.Beside.TabIndex > row.Control.TabIndex)) trouble.Add(window + " " + name + "'s button is not beside its switch");
                    }
                }
                form.Size = asOpened;
                // The switch itself, in both of its states.
                ToggleSwitch box = (ToggleSwitch)builds.Control;
                bool was = box.Checked;
                box.Checked = true; Color[] on = ThumbPlaces(box);
                bool told = (box.AccessibilityObject.State & AccessibleStates.Checked) != 0;
                box.Checked = false; Color[] off = ThumbPlaces(box);
                told = told && (box.AccessibilityObject.State & AccessibleStates.Checked) == 0 && box.AccessibilityObject.Role == AccessibleRole.CheckButton;
                box.Checked = was;
                switchDrawn = told && Same(on[0], palette.Accent) && Same(on[1], palette.AccentText) && Same(off[0], palette.Muted) && Same(off[1], palette.Input);
            }
            finally {
                Set(form, "pendingShared", pendingBefore); Set(form, "developerBuilds", buildsBefore); Set(form, "webpOffered", webpBefore); Set(form, "setupOffered", setupBefore); Set(form, "removedPacks", removedBefore); live.AppOrder = orderBefore;
                Call(form, "BuildTrayMenu");
            }
            check(unshaded.Count == 0 && inView.Count == 4 && inView[1] > inView[0] && inView[1] >= 5, "Every other group in view stands on a band in the theme's color with round corners, the first one too, whichever groups are there (" + String.Join(", ", inView) + " groups" + (unshaded.Count == 0 ? "" : "; " + String.Join("; ", unshaded)) + ")");
            check(bare && full, "The page offers what applies now, and hides the rows and the whole sections that do not (" + bare + ", " + full + ")");
            check(trouble.Count == 0, "Every row says what it says in one line, also in the smallest window, and stands straight (" + String.Join("; ", trouble) + ")");
            check(plainMenu && sharedMenu, "The tray menu holds Open, Launch, Manage Icons, Settings and Exit, and the shared shortcuts' item only while some wait");
            check(named, "Every switch and button of the page has a tooltip, and for assistive technology its row's line and a name: of what it switches, or of what it does");
            check(switchDrawn, "A switch is a check box to Windows, with its thumb at the left while off and at the right of a filled track while on");
            // Help beside each gear and at the right of the page's foot: as large as the gears, drawn as they are, and it opens the guide.
            Button launcherHelp = (Button)Field(form, "launcherHelp"), manageHelp = (Button)Field(form, "manageHelp"), settingsHelp = (Button)Field(form, "settingsHelp");
            Button launcherCog = (Button)Field(form, "launcherSettings"), manageCog = (Button)Field(form, "manageSettings"); Control launcherEye = (Control)Field(form, "launcherEye");
            Call(form, "PlaceLauncherFooter");
            TableLayoutPanel manageFoot = (TableLayoutPanel)manageCog.Parent, settingsFoot = (TableLayoutPanel)settingsHelp.Parent;
            bool helpDrawn = new[] { launcherHelp, manageHelp, settingsHelp }.All(help => help.Size == manageCog.Size && help.Image != null && help.Image.Size == manageCog.Image.Size &&
                help.AccessibleName == LauncherForm.SettingsTexts.Help && !String.IsNullOrEmpty(tips.GetToolTip(help)));
            bool helpPlaced = launcherHelp.Parent == launcherCog.Parent && launcherHelp.Top == launcherCog.Top && launcherHelp.Right < launcherCog.Left &&
                launcherCog.Left - launcherHelp.Right == launcherHelp.Left - launcherEye.Right && manageFoot.GetColumn(manageHelp) + 1 == manageFoot.GetColumn(manageCog) &&
                settingsFoot.Name == "AppSettingsFooter" && settingsFoot.GetColumn(settingsHelp) == settingsFoot.ColumnCount - 1;
            typeof(Control).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(settingsHelp, new object[] { EventArgs.Empty });
            bool helpOpens = (string)Field(form, "pageOpened") == LauncherForm.SettingsTexts.HelpPage;
            check(helpDrawn && helpPlaced && helpOpens, "Help stands beside the gear in the Launcher and in Manage Icons and at the right of the Settings page's foot, as large as the gears, and opens the guide (" +
                helpDrawn + ", " + helpPlaced + ", " + helpOpens + ", " + launcherEye.Bounds + " " + launcherHelp.Bounds + " " + launcherCog.Bounds + ")");
            ThemeEntry[] published = ((ThemeEntry[])Field(form, "bundledThemes")).Where(theme => !theme.Expanded).ToArray();
            int found = ((ListView)Field(form, "apps")).Items.Count;
            Func<int> inLists = () => new[] { "themes", "fileThemes" }.SelectMany(list => ((ComboBox)Field(form, list)).Items.OfType<ThemeEntry>()).Where(pack => !pack.IsDefault).Select(pack => pack.Id).Distinct().Count();
            string shortcutHint = SettingsPage.Any(form, "LauncherShortcutSetting").Hint.Text, known = SettingsPage.Any(form, "LookAgainSetting").Hint.Text;
            check(known == found + (found == 1 ? " app and " : " apps and ") + inLists() + " packs. BetterIcon also looks by itself." && (live.Hotkey.Enabled ? shortcutHint.StartsWith(live.Hotkey.ToString()) : shortcutHint == "Off"),
                "Its rows say how many apps the Launcher and how many packs the lists have, and what the Launcher shortcut is (" + known + "; " + shortcutHint + ")");

            // Escape and Back return to the tab the page was opened from.
            bool escaped = (bool)Call(form, "HandlePopupKey", Keys.Escape);
            check(escaped && !SettingsPage.IsOpen(form) && !view.Visible && pages.Visible && pages.SelectedIndex == 0 && form.Size == launcher && form.Visible,
                "Escape returns to the Launcher it was opened from, at the Launcher's size");
            pages.SelectedIndex = 1; Click(fromManage); Application.DoEvents();
            bool opened = SettingsPage.IsOpen(form) && form.Size == manage;
            Click(back); Application.DoEvents();
            check(opened && !SettingsPage.IsOpen(form) && pages.Visible && pages.SelectedIndex == 1 && form.Size == manage, "From Manage Icons, Back returns to Manage Icons");

            // From the tray menu, with the window hidden: it opens on the page at once, and Back shows the Launcher.
            form.Hide();
            MenuItem(form, "Settings...").PerformClick(); Application.DoEvents();
            bool fromTray = form.Visible && SettingsPage.IsOpen(form) && view.Visible && !pages.Visible && form.Size == manage;
            Click(back); Application.DoEvents();
            check(fromTray && !SettingsPage.IsOpen(form) && pages.Visible && pages.SelectedIndex == 0 && form.Size == launcher,
                "Settings... in the tray menu opens the hidden window on the page, and Back then shows the Launcher");

            // The window hides, or another command chooses a tab: the page is left.
            Click(fromLauncher); form.Hide();
            bool left = !SettingsPage.IsOpen(form);
            form.ShowManager();
            bool tabs = pages.Visible && pages.SelectedIndex == 0 && !view.Visible && form.Size == launcher;
            Click(fromLauncher);
            MenuItem(form, "Manage Icons...").PerformClick(); Application.DoEvents();
            check(left && tabs && !SettingsPage.IsOpen(form) && pages.Visible && !view.Visible && pages.SelectedIndex == 1,
                "A window that hides opens on its tabs again, and Manage Icons... in the tray menu leaves the page for Manage Icons");

            // An operation pauses the page as it pauses the tray menu. The page can still be left, and not opened.
            pages.SelectedIndex = 0; Click(fromLauncher);
            Call(form, "SetBusy", true, null);
            bool paused = always.All(name => !SettingsPage.Any(form, name).Enabled) && !MenuItem(form, "Settings...").Enabled && !fromLauncher.Enabled && !fromManage.Enabled && back.Enabled && SettingsPage.IsOpen(form);
            bool leaves = (bool)Call(form, "HandlePopupKey", Keys.Escape) && !SettingsPage.IsOpen(form) && pages.Visible && pages.SelectedIndex == 0;
            Click(fromLauncher);
            bool held = !SettingsPage.IsOpen(form);
            Call(form, "SetBusy", false, null);
            check(paused && leaves && held && always.All(name => SettingsPage.Any(form, name).Enabled) && MenuItem(form, "Settings...").Enabled && fromLauncher.Enabled && fromManage.Enabled,
                "While an operation runs, the page's buttons, the two Settings gears and the tray's Settings item wait for it, and Escape still leaves the page");
            check(File.ReadAllBytes(preferencesPath).SequenceEqual(preferences), "Opening and leaving the Settings page, from both tabs and from the tray menu, changes no preference");
            Click(fromLauncher); Application.DoEvents();

            // The published packs that were taken off the lists have a row while there are any.
            PackLibrary library = (PackLibrary)Field(form, "library");
            library.RestoreBundled(); Call(form, "ReloadLibrary", new object[] { null });
            int listed = library.VisibleThemes(published).Length; bool none = gone("RemovedPacksSetting");
            string[] inUse = { live.Theme, live.FileTheme, live.AppliedTheme };
            ThemeEntry[] spare = library.VisibleThemes(published).Where(pack => !pack.Managed && !pack.IsDefault && !inUse.Contains(pack.Id, StringComparer.OrdinalIgnoreCase)).Take(2).ToArray();
            List<string> lines = new List<string>(), counts = new List<string>(), stands = new List<string>(); int all = inLists();
            Action<string> counted = what => { string hint = SettingsPage.Any(form, "LookAgainSetting").Hint.Text; counts.Add(what + " " + (inLists() - all) + (hint.Contains(" and " + inLists() + " packs. ") ? "" : " (" + hint + ")")); };
            // Which row the keys are in, or which control of the page has them.
            Func<string> keysIn = () => { Control at = (Control)Call(form, "KeysAt"); return at == null ? "nothing" : every.FirstOrDefault(name => SettingsPage.Any(form, name).Panel.Contains(at)) ?? at.Name; };
            form.Activate();
            foreach (int off in new[] { 1, 2 }) {
                foreach (ThemeEntry pack in spare.Take(off)) library.Remove(pack);
                Call(form, "ReloadLibrary", new object[] { null }); counted("off");
                SettingsPage.Row removed = SettingsPage.Any(form, "RemovedPacksSetting"); bool taken = shown("RemovedPacksSetting") && library.VisibleThemes(published).Length == listed - off; string line = removed.Hint.Text; removed.Control.Focus(); removed.PerformClick();
                lines.Add(line + " " + status.Text + (taken && gone("RemovedPacksSetting") && library.VisibleThemes(published).Length == listed && repeated.Text == status.Text ? "" : " (not so)")); counted("back");
                Settle(form, 60); stands.Add(keysIn()); string told = status.Text; removed.PerformClick(); if (status.Text != told) stands.Add("pressed again: " + status.Text);
            }
            check(none && lines.SequenceEqual(new[] { "1 pack you took off the lists. 1 pack is back on the lists.", "2 packs you took off the lists. 2 packs are back on the lists." }) && SettingsPage.IsOpen(form),
                "Removed packs is there only while a published pack is off the lists. Show again brings them back and says so on the page's status line (" + none + "; " + String.Join(" | ", lines) + ")");
            string art = Path.Combine(Path.GetDirectoryName(preferencesPath), "own.png"); using (Bitmap bitmap = new Bitmap(32, 32)) bitmap.Save(art, System.Drawing.Imaging.ImageFormat.Png);
            ThemeEntry mine = library.Save("Counted", new Dictionary<string, string> { { "PhotoCraft", art } }, null); Call(form, "ReloadLibrary", new object[] { null }); Settle(form, 60); counted("own"); library.Remove(mine); Call(form, "ReloadLibrary", new object[] { null }); Settle(form, 60); counted("removed");
            check(counts.SequenceEqual(new[] { "off -1", "back 0", "off -2", "back 0", "own 1", "removed 0" }), "The page counts the packs that are in the lists: not those that were taken off, and the user's own too (" + String.Join(", ", counts) + ")");
            // A button that goes with its row hands the keys on to the next row that is there, and is not pressed any more.
            live.AppOrder = new[] { "PhotoCraft" }; Call(form, "BuildTrayMenu"); bool ordered = shown("AppOrderSetting"); SettingsPage.Any(form, "AppOrderSetting").Control.Focus(); SettingsPage.Any(form, "AppOrderSetting").PerformClick(); Settle(form, 60); stands.Add(keysIn()); live.AppOrder = orderBefore; Call(form, "BuildTrayMenu");
            check(ordered && stands.SequenceEqual(new[] { "BeyondArtCraftSetting", "BeyondArtCraftSetting", "LookAgainSetting" }), "When a row leaves with its button, as Show again and Reset do, the keys go on to the next row, and the button nobody sees does nothing (" + ordered + ", " + String.Join(", ", stands) + ")");

            // Look now: the packs, whose answer has the installed apps too. This copy asks at an address where nobody answers, never
            // GitHub, and reads the apps by themselves then.
            string[] proxies = { "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY" }, proxiesBefore = proxies.Select(Environment.GetEnvironmentVariable).ToArray();
            Catalog earlier = (Catalog)Field(form, "catalog"); List<string> steps = new List<string>(); EventHandler note = delegate { if (steps.LastOrDefault() != status.Text) steps.Add(status.Text); };
            try {
                Environment.SetEnvironmentVariable("HTTPS_PROXY", "http://127.0.0.1:9"); Environment.SetEnvironmentVariable("ALL_PROXY", "http://127.0.0.1:9"); Environment.SetEnvironmentVariable("NO_PROXY", null);
                status.TextChanged += note; SettingsPage.Any(form, "LookAgainSetting").PerformClick();
                bool reading = !(bool)Field(form, "busy") && !SettingsPage.Any(form, "LookAgainSetting").Enabled && SettingsPage.Any(form, "LauncherShortcutSetting").Enabled;
                bool read = ReapplyTests.WaitFor(() => !(bool)Field(form, "busy") && status.Text.Contains("Couldn't look for icon packs"), 180);
                int apps = steps.FindIndex(text => text == "Looking for your apps..."), packs = steps.FindIndex(text => text == "Looking for icon packs..."); string why = steps.LastOrDefault() ?? "";
                check(reading && read && packs >= 0 && apps > packs && why.EndsWith("Couldn't look for icon packs: BetterIcon couldn't reach GitHub. Check your internet connection, then choose Look now again.", StringComparison.Ordinal) && !ReferenceEquals(Field(form, "catalog"), earlier) && SettingsPage.IsOpen(form) && view.Visible && SettingsPage.Any(form, "LookAgainSetting").Enabled,
                    "Look now asks for the packs and still reads the installed apps when it gets no answer. It says so, and leaves the Settings page open (" + String.Join(" | ", steps) + ")");
            }
            finally { status.TextChanged -= note; for (int index = 0; index < proxies.Length; index++) Environment.SetEnvironmentVariable(proxies[index], proxiesBefore[index]); }
            ReapplyTests.Pump(1); Settle(form, 90);
            Click(back); Application.DoEvents();
            check(!SettingsPage.IsOpen(form) && pages.Visible && pages.SelectedIndex == 0, "After both, Back still returns to the Launcher");
        }
        finally {
            if (SettingsPage.IsOpen(form)) SettingsPage.Close(form);
            pages.SelectedIndex = previousPage;
            if (!wasVisible) form.Hide();
        }
    }
}

// Hiding apps from the Launcher, arranging them by dragging, and the Settings rows for both.
static class LauncherChoiceTests
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    static object Field(LauncherForm form, string name) { return typeof(LauncherForm).GetField(name, Instance).GetValue(form); }
    static object Call(LauncherForm form, string name, params object[] arguments) { return typeof(LauncherForm).GetMethod(name, Instance).Invoke(form, arguments); }
    static void Click(Control control) { typeof(Control).GetMethod("OnClick", Instance).Invoke(control, new object[] { EventArgs.Empty }); }
    static string[] Tiles(ListView apps) { return apps.Items.Cast<ListViewItem>().Select(item => item.Text).ToArray(); }
    static string[] Keys(ListView apps) { return apps.Items.Cast<ListViewItem>().Select(item => LauncherForm.EntryKey((AppEntry)item.Tag)).ToArray(); }
    static string[] LaunchList(LauncherForm form)
    {
        ToolStripMenuItem launch = TrayTests.TrayMenu(form).Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Open an app");
        return launch.DropDownItems.Cast<ToolStripItem>().Select(item => item.Text).ToArray();
    }
    static Preferences Saved(string path) { return new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(path)); }
    static Point Middle(ListView grid, ListViewItem item) { Rectangle icon = item.GetBounds(ItemBoundsPortion.Icon); return new Point(icon.Left + icon.Width / 2, icon.Top + icon.Height / 2); }
    public static void Run(LauncherForm form, string preferencesPath, Action<bool, string> check)
    {
        TabControl pages = (TabControl)Field(form, "pages");
        ListView apps = (ListView)Field(form, "apps"), packPreview = (ListView)Field(form, "packPreview");
        Label status = (Label)Field(form, "status");
        Preferences live = (Preferences)Field(form, "preferences");
        ContextMenuStrip iconMenu = (ContextMenuStrip)Field(form, "iconMenu");
        ToolStripMenuItem hide = (ToolStripMenuItem)Field(form, "hideApp");
        ToolTip tips = (ToolTip)Field(form, "appearanceTips");
        IList<Bitmap> artwork = (IList<Bitmap>)Field(form, "appArtwork");
        int previousPage = pages.SelectedIndex;
        bool wasVisible = form.Visible;
        ReapplyTests.WaitFor(() => !ReapplyTests.Running(form), 60);
        TrayTests.SavedSize(form, preferencesPath); byte[] preferences = File.ReadAllBytes(preferencesPath);
        string[] hiddenBefore = live.HiddenApps, orderBefore = live.AppOrder;
        string statusBefore = status.Text;
        try {
            live.HiddenApps = new string[0]; live.AppOrder = new string[0];
            form.ShowManager(); pages.SelectedIndex = 0; Call(form, "SetFilter", ""); Call(form, "RenderApps"); Application.DoEvents();
            string[] usual = Tiles(apps), usualKeys = Keys(apps);
            if (usual.Length < 2) { check(false, "The Launcher's checks of hiding and arranging need two apps, and it shows " + usual.Length); return; }

            // Hide from Launcher, in an app's menu.
            Bitmap[] drawn = artwork.ToArray();
            ListViewItem last = apps.Items[apps.Items.Count - 1];
            string name = last.Text, key = LauncherForm.EntryKey((AppEntry)last.Tag);
            ReapplyTests.WaitFor(() => !(bool)Field(form, "busy"), 60);
            last.EnsureVisible(); Application.DoEvents();
            Point at = Middle(apps, last);
            string state = "busy " + Field(form, "busy") + ", enabled " + form.Enabled + ", item at " + at + " " + (apps.GetItemAt(at.X, at.Y) == null ? "none" : apps.GetItemAt(at.X, at.Y).Text);
            Call(form, "ShowIconMenu", apps, (Point?)at);
            bool offered = hide.Available && hide.Enabled && hide.Text == LauncherForm.LauncherTexts.Hide && !String.IsNullOrEmpty(hide.ToolTipText);
            state += ", menu " + iconMenu.Visible + ", hide " + hide.Available + "/" + hide.Enabled;
            hide.PerformClick(); iconMenu.Close(); Application.DoEvents();
            bool hidden = !Tiles(apps).Contains(name) && Tiles(apps).SequenceEqual(usual.Take(usual.Length - 1)) && live.HiddenApps.SequenceEqual(new[] { key }) &&
                Saved(preferencesPath).HiddenApps.SequenceEqual(new[] { key }) && !LaunchList(form).Contains(name) &&
                status.Text == String.Format(LauncherForm.LauncherTexts.Hidden, LauncherForm.EntryTitle(key));
            check(offered && hidden, "Hide from Launcher in an app's right-click menu takes the app off the Launcher and the tray menu's launch list, and is saved" +
                (offered && hidden ? "" : ": offered " + offered + " (" + state + "), tiles " + String.Join(", ", Tiles(apps)) + ", status \"" + status.Text + "\""));
            check(artwork.Count == drawn.Length && artwork.Zip(drawn, (now, then) => ReferenceEquals(now, then)).All(same => same),
                "Hiding an app keeps the artwork the other apps are drawn with: nothing is read again");
            if (packPreview.Items.Count > 0) {
                pages.SelectedIndex = 1; Application.DoEvents();
                Call(form, "ShowIconMenu", packPreview, (Point?)Middle(packPreview, packPreview.Items[0]));
                bool none = !hide.Available && !((ToolStripMenuItem)Field(form, "renameApp")).Available && ((ToolStripMenuItem)Field(form, "chooseAppIcon")).Enabled;
                iconMenu.Close(); pages.SelectedIndex = 0; Application.DoEvents();
                check(none, "The menu of an icon in a pack's preview does not offer to rename or hide the app: both are the Launcher's");
            }

            // The Settings page has no list of the hidden apps: the eye shows them, and an app's right-click menu puts one back.
            Call(form, "ShowAppSettings"); Application.DoEvents();
            Button reset = (Button)Field(form, "resetOrderSetting");
            Func<string, string> hint = row => SettingsPage.Any(form, row).Hint.Text;
            bool noList = new[] { "HiddenAppsSetting", "HiddenAppsList", "ShowAllAppsButton", "ShowHiddenAppButton" }.All(item => form.Controls.Find(item, true).Length == 0);
            check(noList && hint("LookAgainSetting").StartsWith(usual.Length + " apps and ", StringComparison.Ordinal), "The Settings page has no row or list of hidden apps: the Launcher's eye shows them, and an app's right-click menu puts one back. It still counts them (" + hint("LookAgainSetting") + ")");
            Call(form, "ShowHiddenApps", key); Application.DoEvents();
            bool back = Tiles(apps).SequenceEqual(usual) && live.HiddenApps.Length == 0 && Saved(preferencesPath).HiddenApps.Length == 0 && LaunchList(form).Contains(name) &&
                status.Text == String.Format(LauncherForm.LauncherTexts.Shown, LauncherForm.EntryTitle(key)) && SettingsPage.IsOpen(form);
            check(back, "Showing the app puts it back at its usual place in the Launcher and the tray menu's launch list, and is saved, with the Settings page still open" +
                (back ? "" : ": tiles " + String.Join(", ", Tiles(apps)) + ", status \"" + status.Text + "\""));

            // Arranging. The Launcher's own order holds until an app is moved, and Settings has no row for it until then.
            bool usualOrder = !SettingsPage.Offered(form, "AppOrderSetting") && !reset.Visible;
            SettingsPage.Close(form); pages.SelectedIndex = 0; Application.DoEvents();
            drawn = artwork.ToArray();
            string[] moved = new[] { usual[usual.Length - 1] }.Concat(usual.Take(usual.Length - 1)).ToArray();
            string[] movedKeys = new[] { usualKeys[usualKeys.Length - 1] }.Concat(usualKeys.Take(usualKeys.Length - 1)).ToArray();
            Call(form, "ReorderApps", apps.Items[apps.Items.Count - 1], 0); Application.DoEvents();
            bool reordered = Tiles(apps).SequenceEqual(moved) && live.AppOrder.SequenceEqual(movedKeys) && Saved(preferencesPath).AppOrder.SequenceEqual(movedKeys) &&
                LaunchList(form).SequenceEqual(moved) && status.Text == LauncherForm.LauncherTexts.Ordered &&
                artwork.Count == drawn.Length && artwork.Zip(drawn, (now, then) => ReferenceEquals(now, then)).All(same => same);
            Call(form, "RenderApps"); Application.DoEvents();
            check(reordered && Tiles(apps).SequenceEqual(moved), "An app moved in front of the first is first in the Launcher and in the tray menu's launch list, with the artwork it had, and stays there when the apps are read again" +
                (reordered ? "" : ": tiles " + String.Join(", ", Tiles(apps)) + ", launch list " + String.Join(", ", LaunchList(form)) + ", status \"" + status.Text + "\""));
            live.AppOrder = new[] { usualKeys[1] }; Call(form, "RenderApps"); Application.DoEvents();
            check(Tiles(apps).SequenceEqual(new[] { usual[1] }.Concat(usual.Where((text, index) => index != 1))),
                "An app the saved order does not name, such as one installed since, follows those it names");
            live.AppOrder = movedKeys; Call(form, "RenderApps");
            Call(form, "ShowAppSettings"); Application.DoEvents();
            bool yours = reset.Enabled && reset.Visible && SettingsPage.Offered(form, "AppOrderSetting") && hint("AppOrderSetting") == LauncherForm.SettingsTexts.OrderHint;
            Click(reset); Application.DoEvents();
            check(usualOrder && yours && Tiles(apps).SequenceEqual(usual) && live.AppOrder.Length == 0 && Saved(preferencesPath).AppOrder.Length == 0 && !reset.Visible &&
                !SettingsPage.Offered(form, "AppOrderSetting") && status.Text == LauncherForm.LauncherTexts.OrderReset,
                "Reset on the Settings page puts the apps back in their usual order, and its row is there only while they are in the user's");
            SettingsPage.Close(form); pages.SelectedIndex = 0; Application.DoEvents();

            // Where a dragged app goes, and the mark that shows it.
            Type grid = apps.GetType();
            Func<Point, int> dropIndex = point => (int)grid.GetMethod("DropIndex").Invoke(apps, new object[] { point });
            Func<int, Rectangle> dropMark = index => (Rectangle)grid.GetMethod("DropMark").Invoke(apps, new object[] { index });
            Rectangle first = apps.Items[0].GetBounds(ItemBoundsPortion.Icon), second = apps.Items[1].GetBounds(ItemBoundsPortion.Icon);
            Rectangle lastIcon = apps.Items[apps.Items.Count - 1].GetBounds(ItemBoundsPortion.Icon);
            int middle = first.Top + first.Height / 2;
            bool places = dropIndex(new Point(first.Left + first.Width / 4, middle)) == 0 && dropIndex(new Point(first.Left + first.Width * 3 / 4, middle)) == 1 &&
                dropIndex(new Point(lastIcon.Right + 2, lastIcon.Top + lastIcon.Height / 2)) == apps.Items.Count &&
                dropIndex(new Point(apps.ClientSize.Width - 1, apps.ClientSize.Height + 500)) == apps.Items.Count;
            Rectangle before = dropMark(0), between = dropMark(1), end = dropMark(apps.Items.Count);
            // Icons can be as wide as the grid, one to a row: the mark then stands at the row's edge, inside the grid.
            Func<Rectangle, bool> inside = mark => !mark.IsEmpty && mark.Left >= 0 && mark.Right <= apps.ClientSize.Width && Math.Abs(mark.Height - first.Height) <= 8;
            bool marks = inside(before) && inside(between) && inside(end) && before != between && between != end && before.Left <= first.Left + first.Width / 2 &&
                (second.Top != first.Top || (between.Left >= first.Left + first.Width / 2 && between.Right <= second.Left + second.Width / 2)) && end.Left >= lastIcon.Left + lastIcon.Width / 2;
            check(places && marks, "An app let go left of another's middle goes in front of it, and past the last one to the end; the mark stands between the apps, as tall as an icon" +
                (places && marks ? "" : ": places " + places + ", marks " + before + ", " + between + ", " + end + " for " + first + ", " + second));

            // A drag, as the list reports it: the app goes where it is let go.
            Func<bool> can = () => (bool)grid.GetProperty("CanReorder").GetValue(apps, null), dragging = () => (bool)grid.GetProperty("Reordering").GetValue(apps, null);
            ListViewItem carried = apps.Items[apps.Items.Count - 1];
            Point target = new Point(first.Left + first.Width / 4, middle);
            typeof(ListView).GetMethod("OnItemDrag", Instance).Invoke(apps, new object[] { new ItemDragEventArgs(MouseButtons.Left, carried) });
            bool began = dragging();
            typeof(Control).GetMethod("OnMouseMove", Instance).Invoke(apps, new object[] { new MouseEventArgs(MouseButtons.Left, 0, target.X, target.Y, 0) });
            typeof(Control).GetMethod("OnMouseUp", Instance).Invoke(apps, new object[] { new MouseEventArgs(MouseButtons.Left, 1, target.X, target.Y, 0) });
            Application.DoEvents();
            bool dropped = began && !dragging() && Tiles(apps).SequenceEqual(moved) && live.AppOrder.SequenceEqual(movedKeys);
            check(can() && dropped, "Dragging the last app and letting it go in front of the first puts it first" +
                (dropped ? "" : ": began " + began + ", tiles " + String.Join(", ", Tiles(apps))));

            // Filtered, the Launcher shows only some of the apps: they are not arranged then.
            Call(form, "SetFilter", usual[0].Substring(0, 1));
            bool filtered = !can();
            string[] shownFiltered = Tiles(apps);
            if (apps.Items.Count > 0) Call(form, "ReorderApps", apps.Items[apps.Items.Count - 1], 0);
            bool untouched = Tiles(apps).SequenceEqual(shownFiltered) && live.AppOrder.SequenceEqual(movedKeys);
            Call(form, "SetFilter", "");
            check(filtered && untouched && can() && Tiles(apps).SequenceEqual(moved), "While a typed filter narrows the Launcher its apps cannot be arranged, and can again once it is cleared");
        }
        finally {
            if (SettingsPage.IsOpen(form)) SettingsPage.Close(form);
            live.HiddenApps = hiddenBefore; live.AppOrder = orderBefore;
            File.WriteAllBytes(preferencesPath, preferences);
            Call(form, "SetFilter", ""); Call(form, "RenderApps"); Call(form, "BuildTrayMenu");
            status.Text = statusBefore;
            pages.SelectedIndex = previousPage;
            if (!wasVisible) form.Hide();
        }
    }
}

// An open pack list: which row Enter takes.
static class PackListTests
{
    public static void Run(string root, string source, Action<bool, string> check)
    {
        FixtureConfig fixture = AppUpdateTests.Fixture(root, "pack-list", null);
        // Personal packs, which stand in the list itself, more than there is room for: it scrolls. Taking one downloads nothing.
        PackLibrary library = new PackLibrary(Path.Combine(fixture.StateDirectory, "packs"));
        string art = Path.Combine(root, "pack-list.png"); using (Bitmap bitmap = new Bitmap(32, 32)) bitmap.Save(art, System.Drawing.Imaging.ImageFormat.Png);
        for (int number = 10; number < 70; number++) library.Save("Mine " + number, new Dictionary<string, string> { { "PhotoCraft", art } }, null, "zz");
        AppUpdateTests.Session(source, fixture, false, async form => {
            form.ShowManager(); ((TabControl)AppUpdateTests.Field(form, "pages")).SelectedIndex = 1; await Task.Delay(100);
            ComboBox picker = (ComboBox)AppUpdateTests.Field(form, "themes"); object hover = picker.GetType().GetField("hover", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(picker);
            Func<object> previewed = () => hover.GetType().GetField("current", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(hover);
            List<string> wrong = new List<string>(); bool goesOn = true;
            // From the row the list opens at some way down, where there are rows out of view on both sides.
            Func<ToolStripDropDown, ToolStripMenuItem> halfway = menu => { ToolStripMenuItem at = OpenList.Rows(menu)[4]; OpenList.Key(picker, Keys.Home); OpenList.Point(at); for (int i = 0; i < 5; i++) at = OpenList.Wheel(picker, at, -120); return at; };
            // The wheel reaches the menu under the pointer, or, as Windows can be set, the list that has the keys.
            foreach (bool toMenu in new[] { true, false }) foreach (int notch in new[] { -120, 120 }) {
                ToolStripDropDown menu = OpenList.Open(picker); List<ToolStripMenuItem> rows = OpenList.Rows(menu).ToList(); Func<int> current = () => rows.IndexOf(OpenList.Selected(menu));
                ToolStripMenuItem at = halfway(menu); int row = rows.IndexOf(at); OpenList.Point(at); int before = current();
                int under = rows.IndexOf(OpenList.Wheel(picker, at, notch, toMenu)); object there = OpenList.Entry(rows[under]); bool shown = previewed() == there && current() == under;
                OpenList.Key(picker, Keys.Down); goesOn &= current() == under + 1;
                OpenList.Key(picker, Keys.Up); goesOn &= current() == under;
                OpenList.Key(picker, Keys.Enter);
                await AppUpdateTests.Until(() => !picker.DroppedDown && ((Task)AppUpdateTests.Field(form, "packLoadTask")).IsCompleted && !(bool)AppUpdateTests.Field(form, "busy"), 30);
                if (row < 10 || before != row || under == row || !shown || picker.SelectedItem != there) wrong.Add("pointer on " + row + ", current " + before + ", after the wheel on " + under + ", taken " + picker.SelectedIndex);
            }
            check(wrong.Count == 0, "After the wheel has moved an open pack list under a pointer that rests, Enter takes the row that is there now, whose preview shows (" + String.Join("; ", wrong) + ")");
            check(goesOn, "The arrow keys go on from that row");
            // A pack that Setup downloads arrives while the list is open and the pointer rests on a row.
            ToolStripDropDown open = OpenList.Open(picker); ToolStripMenuItem rests = halfway(open); ThemeEntry comes = (ThemeEntry)OpenList.Entry(rests);
            Func<int> top = () => -OpenList.Rows(open)[0].Bounds.Top; Func<string> label = () => picker.GetItemText(comes);
            int first = top(), listed = picker.Items.Count; object chosenNow = picker.SelectedItem; string words = OpenList.Words(open), old = label();
            var refresh = picker.GetType().GetMethod("RefreshLabels"); comes.UpdateAvailable = true; refresh.Invoke(picker, null); Application.DoEvents();
            int afterArrival = top(); bool stillOpen = picker.DroppedDown && OpenList.Menu(picker) == open && OpenList.Words(open) == words && OpenList.Selected(open) == rests;
            OpenList.Key(picker, Keys.Escape); Application.DoEvents();
            bool filled = !picker.DroppedDown && picker.Items.Count == listed && !old.EndsWith("Update available", StringComparison.Ordinal) && label().EndsWith("Update available", StringComparison.Ordinal);
            OpenList.Open(picker); filled &= OpenList.State(OpenList.RowOf(picker, comes)) == "Update available"; picker.DroppedDown = false; comes.UpdateAvailable = false; refresh.Invoke(picker, null);
            check(first > 0 && afterArrival == first && stillOpen && filled && picker.SelectedItem == chosenNow, "An open pack list stays where it was scrolled to when a pack arrives, and has the new labels once it closes (" + first + ", " + afterArrival + ", " + stillOpen + ", " + filled + ")");
            // Work takes the keys from the control that has them, and gives them back.
            MethodInfo busy = typeof(LauncherForm).GetMethod("SetBusy", BindingFlags.Instance | BindingFlags.NonPublic);
            Control button = (Control)AppUpdateTests.Field(form, "apply"), link = (Control)AppUpdateTests.Field(form, "appVersion"); form.Activate(); button.Focus();
            bool had = button.Focused; busy.Invoke(form, new object[] { true, "Working..." }); bool nothing = form.ActiveControl == null && !link.Focused;
            busy.Invoke(form, new object[] { false, null }); bool back = button.Focused;
            busy.Invoke(form, new object[] { true, "Working..." }); picker.Focus(); form.ActiveControl = link; busy.Invoke(form, new object[] { false, null }); bool elsewhere = form.ActiveControl == link;
            check(had && nothing && back && elsewhere, "Work takes the keys from a button without giving them to the link beside it, and gives them back unless somebody has gone on (" + had + ", " + nothing + ", " + back + ", " + elsewhere + ")");
            OpenList.Open(picker); OpenList.Key(picker, Keys.Up); OpenList.Key(picker, Keys.Enter);
            await AppUpdateTests.Until(() => !picker.DroppedDown && ((Task)AppUpdateTests.Field(form, "packLoadTask")).IsCompleted && !(bool)AppUpdateTests.Field(form, "busy"), 30);
            check(picker.SelectedItem != chosenNow && picker.Focused, "After a pack was chosen with Enter the keys stay on the pack list");
            return false;
        });
    }

    // What a list says of its packs, apart from any window.
    public static void Words(Action<bool, string> check)
    {
        const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        Type type = typeof(LauncherForm).Assembly.GetType("BetterIcon.Tray.PackPicker", true);
        using (Form host = new Form { Font = new Font("Segoe UI", 10F) }) using (ComboBox list = (ComboBox)Activator.CreateInstance(type, true)) {
            list.DropDownStyle = ComboBoxStyle.DropDownList; list.Width = 300; host.Controls.Add(list);
            Func<string, ThemeEntry> pack = name => new ThemeEntry { Id = "Some/" + name, Name = name, Author = "Ann", Icons = new ThemeIcon[0] };
            const string original = "Original file icons"; string mine = "User/" + new string('a', 32) + "/";
            ThemeEntry first = new ThemeEntry { Id = ThemeEntry.DefaultThemeId, Name = "ArtCraft default", IsDefault = true }, here = pack("Here"), missing = pack("Missing"), update = pack("Update"), old = pack("Old"), own = pack("Own");
            here.Downloaded = update.Downloaded = old.Downloaded = missing.NeedsDownload = update.UpdateAvailable = old.Withdrawn = own.Managed = true; own.LibraryId = new string('a', 32); own.Id = mine + new string('b', 32);
            list.Items.AddRange(new object[] { first, own, here, missing, update, old });
            Action<string, string[]> describe = (applied, news) => type.GetMethod("Describe", any).Invoke(list, new object[] { applied, news });
            Func<object, bool, string> state = (item, open) => (string)type.GetMethod("ItemState", any).Invoke(list, new[] { item, (object)open });
            Func<string, string[], string> all = (applied, news) => { describe(applied, news); return String.Join(", ", new object[] { first, original, here, missing, update, old, own }.Select(item => state(item, false) + "/" + state(item, true))); };
            string[] none = new string[0]; const string rest = "Update available/Update available, No longer offered/No longer offered";
            string[] said = { all(null, null), all(here.Id, new[] { missing.Id, update.Id }), all(update.Id, none), all(missing.Id, none), all(ThemeEntry.DefaultThemeId, none), all(mine + new string('c', 32), none) };
            check(said.SequenceEqual(new[] {
                    "/, /, /Downloaded, Download/Download, " + rest + ", /", "/, /, In use/In use, Download/New, " + rest + ", /", "/, /, /Downloaded, Download/Download, " + rest + ", /", "/, /, /Downloaded, Download/Download, " + rest + ", /",
                    "In use/In use, In use/In use, /Downloaded, Download/Download, " + rest + ", /", "/, /, /Downloaded, Download/Download, " + rest + ", In use/In use" }),
                "A list says In use of the pack last applied, closed and open, also of the original icons and of a personal pack that was edited since. An update and a pack no longer offered come first. Only the open list says Downloaded, and New of what has come (" + String.Join(" | ", said) + ")");
            describe(here.Id, new[] { missing.Id }); list.SelectedItem = here; string shown = (string)type.GetProperty("ShownText", any).GetValue(list, null), row = list.GetItemText(missing);
            Func<string[], bool> marked = news => { describe(here.Id, news); return (bool)type.GetProperty("Marked", any).GetValue(list, null); };
            list.SelectedItem = own; string mineShown = (string)type.GetProperty("ShownText", any).GetValue(list, null), mineRow = list.GetItemText(own); list.SelectedItem = here;
            check(shown == "Here / Ann  \u00B7  In use" && row == "Missing / Ann  \u00B7  New" && marked(new[] { missing.Id }) && !marked(new[] { "Some/Elsewhere" }) && !marked(none),
                "The words are in the texts that assistive technology reads, and the list has its dot only for news of its own (" + shown + ", " + row + ")");
            check(mineShown == "Own / Ann  \u00B7  your own pack" && mineRow == mineShown, "They say of a pack of the user's own that it is one, which the others see by its color (" + mineShown + ", " + mineRow + ")");
            // The word stays whole at the right, whatever the length of the name: from the right, up to a gap wider than between words.
            AppearancePalette palette = AppAppearance.Resolve("Dark", style: "sage"); IntPtr made = host.Handle; made = list.Handle; AppAppearance.Apply(host, palette);
            here.Name = "A pack with a name that is much longer than there is room for in the list"; describe(here.Id, none);
            // The open list's rows as its menu draws them, and it is too narrow for that name.
            host.StartPosition = FormStartPosition.Manual; host.Location = Screen.PrimaryScreen.WorkingArea.Location; host.Show(); here.Name += new string('y', 90);
            Func<object, Bitmap> openRow = item => {
                OpenList.Open(list); ToolStripMenuItem drawn = OpenList.RowOf(list, item); OpenList.Point(drawn); OpenList.Leave(drawn.Owner); OpenList.Point(OpenList.Rows(drawn.Owner).First(other => other != drawn));
                using (Bitmap menu = new Bitmap(drawn.Owner.Width, drawn.Owner.Height)) { drawn.Owner.DrawToBitmap(menu, new Rectangle(Point.Empty, menu.Size)); list.DroppedDown = false; return menu.Clone(new Rectangle(drawn.Bounds.Left + 3, drawn.Bounds.Top, drawn.Bounds.Width - 6, drawn.Bounds.Height), menu.PixelFormat); }
            };
            Func<object, Bitmap> closedRow = item => {
                Bitmap image = new Bitmap(260, list.ItemHeight); using (Graphics canvas = Graphics.FromImage(image)) typeof(ComboBox).GetMethod("OnDrawItem", any).Invoke(list, new object[] { new DrawItemEventArgs(canvas, list.Font, new Rectangle(Point.Empty, image.Size), list.Items.IndexOf(item), DrawItemState.ComboBoxEdit) }); return image;
            };
            Func<object, bool, int> cut = (item, open) => {
                using (Bitmap image = open ? openRow(item) : closedRow(item)) using (Graphics canvas = Graphics.FromImage(image)) {
                    Func<string, int> wide = text => TextRenderer.MeasureText(canvas, text, list.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width; int space = wide("a a") - wide("aa");
                    int back = (open ? palette.Surface : palette.Input).ToArgb(); Func<int, bool> ink = x => Enumerable.Range(0, image.Height).Any(y => image.GetPixel(x, y).ToArgb() != back);
                    int right = image.Width - 1; while (right > 0 && !ink(right)) right--;
                    int left = right, empty = 0; for (int x = right; x > 0 && empty <= space * 3 / 2; x--) if (ink(x)) { left = x; empty = 0; } else empty++;
                    return wide(state(item, open)) - (right - left + 1);
                }
            };
            int[] lost = { cut(here, true), cut(missing, true), cut(update, true), cut(here, false) };
            check(lost.All(pixels => Math.Abs(pixels) <= 4), "What a list says of a pack is drawn whole beside a long name, in the open list and in the closed one (" + String.Join(", ", lost) + " pixels short)");
            // Where there is hardly room for the word alone, as with text twice as large, the closed list still names the pack: a third of
            // it looks as it does without a word.
            List<string> unnamed = new List<string>(); ThemeEntry same = pack("Update"); list.Items.Add(same); update.Withdrawn = false;
            foreach (float points in new[] { 10F, 20F }) foreach (int width in points < 15 ? new[] { 280, 200, 140 } : new[] { 340, 280, 220 }) {
                using (Graphics canvas = list.CreateGraphics()) list.Font = new Font("Segoe UI", points * 96F / canvas.DpiX);
                Func<object, Bitmap> closed = item => { Bitmap image = new Bitmap(width, 40); using (Graphics canvas = Graphics.FromImage(image)) typeof(ComboBox).GetMethod("OnDrawItem", any).Invoke(list, new object[] { new DrawItemEventArgs(canvas, list.Font, new Rectangle(Point.Empty, image.Size), list.Items.IndexOf(item), DrawItemState.ComboBoxEdit) }); return image; };
                using (Bitmap with = closed(update)) using (Bitmap without = closed(same)) {
                    bool alike = true, ink = false;
                    for (int x = 0; x < width / 4; x++) for (int y = 0; y < 40; y++) { alike &= with.GetPixel(x, y) == without.GetPixel(x, y); ink |= with.GetPixel(x, y).ToArgb() != palette.Input.ToArgb(); }
                    if (!alike || !ink) unnamed.Add(width + " at " + points);
                }
            }
            check(state(same, false) == "" && state(update, false) == "Update available" && unnamed.Count == 0, "A closed list with little room still names its pack beside what it says of it (" + String.Join(", ", unnamed) + ")");
        }
    }
}

// Manage Icons: its two halves, the lines under the lists, their menus, what is in use, the number of the icon size, and lists that
// keep themselves up to date.
static class ManageIconsTests
{
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const string Pop = "Craft-Icons-Zach/Pop", Documents = "Craft-Icons-Komplett/Standard", InUse = "  \u00B7  In use";
    static object Field(LauncherForm form, string name) { return AppUpdateTests.Field(form, name); }
    static object Call(LauncherForm form, string name, params object[] arguments) { return AppUpdateTests.Call(form, name, arguments); }
    static object Of(Control control, string property) { return control.GetType().GetProperty(property, Any).GetValue(control, null); }
    static string Shown(LauncherForm form, bool files = false) { return (string)Of(SavedDataTests.List(form, files), "ShownText"); }
    static bool Marked(LauncherForm form, bool files = false) { return (bool)Of(SavedDataTests.List(form, files), "Marked"); }
    static string State(LauncherForm form, string id, bool open) { ComboBox list = SavedDataTests.List(form, false); return (string)list.GetType().GetMethod("ItemState", Any).Invoke(list, new object[] { SavedDataTests.Listed(form, id), open }); }
    static bool Accented(LauncherForm form, string button) { return ((Control)Field(form, button)).BackColor.ToArgb() == ((AppearancePalette)Field(form, "appearancePalette")).Accent.ToArgb(); }
    static FixtureConfig Fixture(string root, string name, Preferences settings, params string[] apps)
    {
        FixtureConfig fixture = AppUpdateTests.Fixture(root, name, null); settings.IconSize = Preferences.DefaultIconSize; settings.Hotkey = new HotkeySettings { Enabled = false };
        File.WriteAllText(Path.Combine(fixture.StateDirectory, "tray-preferences.json"), AppUpdateTests.Json.Serialize(settings));
        foreach (string app in apps) File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(fixture.ShortcutDirectory[0], app + ".lnk"));
        return fixture;
    }
    static async Task Page(LauncherForm form) { form.ShowManager(); ((TabControl)Field(form, "pages")).SelectedIndex = 1; form.Activate(); await SavedDataTests.Idle(form); await Task.Delay(50); }
    // The first entry of a list: the original icons.
    static async Task First(LauncherForm form, bool files)
    {
        ComboBox list = SavedDataTests.List(form, files); list.GetType().GetMethod("ChooseItem").Invoke(list, new[] { list.Items[0] });
        await Task.Delay(30); await SavedDataTests.Idle(form);
    }
    static async Task Key(Control control, Keys key)
    {
        PostMessage(control.Handle, 0x0100, new IntPtr((int)key), new IntPtr(1)); PostMessage(control.Handle, 0x0101, new IntPtr((int)key), new IntPtr(unchecked((int)0xC0000001)));
        await Task.Delay(150);
    }
    static async Task Click(Control control)
    {
        IntPtr middle = new IntPtr((control.Height / 2 << 16) | control.Width / 2);
        PostMessage(control.Handle, 0x0201, new IntPtr(1), middle); PostMessage(control.Handle, 0x0202, IntPtr.Zero, middle);
        await Task.Delay(150);
    }

    public static void Run(string root, string source, Action<bool, string> check)
    {
        FirstDay(root, source, check);
        Menus(root, source, check);
        UpToDate(root, source, check);
        Handed(root, source, check);
    }

    // Four packs that Setup handed over. The connection goes after the first one for a moment, GitHub refuses after it, and there is no
    // connection at all.
    static void Handed(string root, string source, Action<bool, string> check)
    {
        string built = Path.Combine(root, "repair-packs-state"), curl = Path.Combine(root, "manage-setup-curl"); List<string> told = new List<string>();
        if (!Directory.Exists(built)) { Console.WriteLine("SKIP Setup's packs while the connection goes (Test-TrayUI.ps1 made no published pack fixtures)"); return; }
        SavedDataTests.CopyFolder(Path.Combine(root, "repair-packs-source"), Path.Combine(curl, "files")); CurlStandIn.Use(curl);
        Func<string, FixtureConfig> begin = name => {
            FixtureConfig fixture = Fixture(root, "manage-setup-" + name, new Preferences(), "PhotoCraft"); fixture.BackgroundTimeScale = 0.05; SavedDataTests.CopyFolder(Path.Combine(built, "pack-catalog"), Path.Combine(fixture.StateDirectory, "pack-catalog")); return fixture;
        };
        foreach (string way in new[] { ",away,away", ",429", "away" }) {
            FixtureConfig fixture = begin("lost" + told.Count);
            AppUpdateTests.Session(source, fixture, false, async form => {
                await Page(form); CurlStandIn.Runs(curl); File.WriteAllLines(Path.Combine(curl, "next"), way.Split(',')); SetupDownloadRequest.Merge(fixture.StateDirectory, "app-packs"); await (Task)Call(form, "ProcessSetupDownloads", false);
                told.Add(CurlStandIn.Runs(curl).Length + " runs, " + SavedDataTests.List(form, false).Items.OfType<ThemeEntry>().Count(pack => pack.Id.Contains("RepairFixture") && !pack.NeedsDownload) + " here, " + (SetupDownloadRequest.Read(fixture.StateDirectory) == null ? "done" : "kept") + ": " + ((Label)Field(form, "status")).Text);
                return false;
            });
        }
        CurlStandIn.Use(null);
        check(told.SequenceEqual(new[] { "6 runs, 4 here, done: Downloaded the 4 icon packs you chose in Setup.", "2 runs, 1 here, kept: 3 of the icon packs you chose in Setup weren't downloaded. Couldn't download New / RepairFixture: GitHub answered with HTTP 429. Choose the pack again to retry.",
            "1 runs, 0 here, kept: 4 of the icon packs you chose in Setup weren't downloaded. Couldn't download Later / RepairFixture: BetterIcon couldn't reach GitHub. Check your internet connection, then choose the pack again." }),
            "The packs that Setup handed over wait for a connection that goes for a moment. Without one, and while GitHub refuses, the others aren't asked for (" + String.Join(" | ", told) + ")");
        // A reading of the apps that the user waits for goes before them, or it would begin again with each pack that comes.
        FixtureConfig behind = begin("behind"); int early = 0, late = 0;
        CurlStandIn.Use(curl);
        AppUpdateTests.Session(source, behind, false, async form => {
            await Page(form); CurlStandIn.Runs(curl); List<string> looks = (List<string>)Field(form, "looks"); looks.Add("Looking for your apps..."); SetupDownloadRequest.Merge(behind.StateDirectory, "app-packs"); Task come = (Task)Call(form, "ProcessSetupDownloads", false);
            await Task.Delay(1500); early = CurlStandIn.Runs(curl).Length; looks.Clear(); await come; late = CurlStandIn.Runs(curl).Length; return false;
        });
        CurlStandIn.Use(null);
        check(early == 0 && late == 4, "The packs that Setup handed over wait while the user waits for a reading of the apps (" + early + ", then " + late + " downloads)");
        // As it is left when BetterIcon ends, or the PC, while they come.
        FixtureConfig cut = begin("ended"); new SetupDownloadRequest { AppPacks = true, Attempts = 1 }.Write(cut.StateDirectory); string offers = null;
        AppUpdateTests.Session(source, cut, false, async form => { await Page(form); offers = ((Label)Field(form, "status")).Text + " " + String.Join(", ", ((Control)Field(form, "setupActions")).Controls.OfType<LinkLabel>().Where(link => link.Visible).Select(link => link.Text)); return false; });
        check(offers == "Stopped downloading the icon packs you chose in Setup. 4 still to download. Download them, Not now", "When BetterIcon ended while they came, the next start says so beside its offer to download the rest (" + offers + ")");
    }

    // The original icons in both lists and nothing changed yet, then a pack in each.
    static void FirstDay(string root, string source, Action<bool, string> check)
    {
        FixtureConfig fixture = Fixture(root, "manage-first", new Preferences(), "PhotoCraft", "FilmCraft", "FigCraft");
        AppUpdateTests.Session(source, fixture, false, async form => {
            await Page(form);
            Label status = (Label)Field(form, "status"); Control content = (Control)Field(form, "settingsContent"); string start = status.Text;
            await First(form, false); await First(form, true);
            string[] parts = { "themes", "appMore", "fileThemes", "fileMore", "packPreview", "filePreview", "showAppNames", "iconSizeSlider", "iconSizeValue", "resetIconSize", "apply", "applyFiles" };
            Func<string> stops = () => {
                List<string> found = new List<string>();
                for (Control at = content.GetNextControl(content, true); at != null; at = content.GetNextControl(at, true)) if (at.TabStop && at.CanSelect) found.Add(parts.FirstOrDefault(name => Field(form, name) == at) ?? at.GetType().Name + " " + at.Name + " " + at.Text);
                return String.Join(", ", found);
            };
            string first = stops();
            check(first == "themes, appMore, fileThemes, fileMore, packPreview, showAppNames, iconSizeSlider, iconSizeValue", "On the first day Tab goes through the lists and their menus, the preview, the names and the size, and there is nothing else on the page (" + first + ")");
            string named = String.Join(", ", new[] { "themes", "appMore", "fileThemes", "fileMore", "showAppNames", "iconSizeValue", "resetIconSize", "packPreview", "filePreview", "apps", "appIconButton", "appearanceModeButton" }.Select(name => ((Control)Field(form, name)).AccessibleName));
            check(named == "App icon pack, App icon pack menu, File type icon pack, File type icon pack menu, Show names, Launcher icon size in pixels, Reset launcher icon size, App icon pack preview, File type icon pack preview, Your apps, BetterIcon app icon, Appearance: System", "Assistive technology has a name for each of them and for what else is in the window (" + named + ")");
            check(start == "" && Shown(form) == "ArtCraft default" + InUse && Shown(form, true) == "Original file icons" + InUse && SavedDataTests.Details(form) == "Original icons for your installed apps." && SavedDataTests.Details(form, true) == "Original file icons from your installed apps." &&
                !Marked(form) && !Marked(form, true) && ((Preferences)Field(form, "preferences")).FreshPacks.Length == 0,
                "The status line is empty until something has happened, both lists say that the original icons are in use, and nothing in the first lists counts as new (" + start + ", " + Shown(form) + ", " + Shown(form, true) + ")");

            Func<string, Rectangle> place = name => { Control part = (Control)Field(form, name); return content.RectangleToClient(part.Parent.RectangleToScreen(part.Bounds)); };
            List<string> crooked = new List<string>(), moved = new List<string>(); Size before = form.Size; TrackBar slider = (TrackBar)Field(form, "iconSizeSlider");
            foreach (Size size in new[] { new Size(790, 570), new Size(900, 700), new Size(1200, 900) }) {
                Func<string> between = () => { status.Text = ""; form.PerformLayout(); Application.DoEvents(); return place("packPreview").Top + "-" + place("packPreview").Bottom + ", " + place("showAppNames").Top; };
                form.Size = size; slider.Value = Preferences.DefaultIconSize; await First(form, false); await First(form, true); string bare = between();
                await SavedDataTests.Choose(form, Pop); await SavedDataTests.Choose(form, Documents, true); slider.Value = Preferences.DefaultIconSize + 1; string full = between();
                if (bare != full) moved.Add(size.Width + ": " + bare + " to " + full);
                foreach (string[] half in new[] { new[] { "themes", "appMore", "packPreview", "apply" }, new[] { "fileThemes", "fileMore", "filePreview", "applyFiles" } }) {
                    Rectangle list = place(half[0]), more = place(half[1]), icons = place(half[2]), button = place(half[3]);
                    if (list.Left != icons.Left || list.Left != button.Left || more.Right != icons.Right || more.Right != button.Right || list.Top != more.Top || list.Height != more.Height) crooked.Add(size.Width + ": " + String.Join(" ", new[] { list, more, icons, button }));
                }
                if (Math.Abs(place("apply").Width - place("applyFiles").Width) > 1 || place("fileThemes").Left - place("appMore").Right != 12) crooked.Add(size.Width + ": halves " + place("apply") + place("applyFiles"));
            }
            form.Size = before; slider.Value = Preferences.DefaultIconSize;
            check(crooked.Count == 0, "In every window each half has its list with the menu button, its preview and its button in line, and the halves are equal (" + String.Join("; ", crooked) + ")");
            check(moved.Count == 0, "Nothing on the page moves when the buttons and Reset come or go (" + String.Join("; ", moved) + ")");

            // The accent color is for a pack that is not in use.
            string name2 = SavedDataTests.Listed(form, Pop).DisplayName; bool offered = Accented(form, "apply") && Accented(form, "applyFiles") && Shown(form) == name2;
            Call(form, "RememberAppliedTheme", SavedDataTests.Listed(form, Pop)); Call(form, "UpdatePackButtons"); Control apply = (Control)Field(form, "apply");
            check(offered && Shown(form) == name2 + InUse && !Accented(form, "apply") && apply.Visible && apply.Enabled && Accented(form, "applyFiles"), "A button has the accent color while its list shows a pack that is not in use, and is still there for the one that is (" + Shown(form) + ")");
            string art = Path.Combine(root, "manage-first.png"); using (Bitmap bitmap = new Bitmap(32, 32)) bitmap.Save(art, System.Drawing.Imaging.ImageFormat.Png);
            PackLibrary library = (PackLibrary)Field(form, "library"); ThemeEntry own = library.Save("Own", new Dictionary<string, string> { { "PhotoCraft", art } }, null);
            Call(form, "RememberAppliedTheme", own); ThemeEntry edited = library.Save("Own", new Dictionary<string, string> { { "FilmCraft", art } }, own.LibraryId); Call(form, "ReloadLibrary", edited.Id); await SavedDataTests.Idle(form);
            check(edited.Id != own.Id && Shown(form) == edited.FullTitle + "  \u00B7  your own pack" + InUse && !Accented(form, "apply"), "A personal pack that was edited since it was applied is still the one in use (" + Shown(form) + ")");

            // The number reads as text until the pointer or the keyboard is on it.
            TextBox number = (TextBox)Field(form, "iconSizeValue"); Control names = (Control)Field(form, "showAppNames"); Color input = ((AppearancePalette)Field(form, "appearancePalette")).Input;
            Func<string> look = () => number.BackColor.ToArgb() == number.Parent.BackColor.ToArgb() && (bool)Of(number, "ReadsAsText") ? "text" : number.BackColor.ToArgb() == input.ToArgb() && !(bool)Of(number, "ReadsAsText") ? "field" : "neither";
            Action<string> raise = method => typeof(IconSizeTextBox).GetMethod(method, Any).Invoke(number, new object[] { EventArgs.Empty });
            List<string> looks = new List<string>(); names.Focus(); looks.Add(look()); raise("OnMouseEnter"); looks.Add(look()); raise("OnMouseLeave"); looks.Add(look()); number.Focus(); looks.Add(look()); names.Focus(); looks.Add(look());
            check(looks.SequenceEqual(new[] { "text", "field", "text", "field", "text" }), "The icon size reads as text, and is a field while the pointer or the keyboard is on it (" + String.Join(", ", looks) + ")");
            return false;
        });
    }

    // The lines under the lists, what the menus offer and how they open, and what counts as changed.
    static void Menus(string root, string source, Action<bool, string> check)
    {
        FixtureConfig fixture = Fixture(root, "manage-menus", new Preferences { Theme = Pop, AppliedTheme = "", HiddenApps = new[] { "FilmCraft" } }, "PhotoCraft", "FilmCraft", "FigCraft");
        string photo = Path.Combine(fixture.ShortcutDirectory[0], "PhotoCraft.lnk"), manifest = Path.Combine(fixture.StateDirectory, "manifest.json"), shared = Path.Combine(root, "manage-menus-shared"), art = Path.Combine(root, "manage-menus.png");
        fixture.SharedShortcutDirectory = new[] { Path.Combine(shared, "links") }; fixture.SharedStateDirectory = Path.Combine(shared, "state"); string sharedManifest = Path.Combine(fixture.SharedStateDirectory, "manifest.json"), sharedPhoto = Path.Combine(fixture.SharedShortcutDirectory[0], "PhotoCraft.lnk");
        foreach (string folder in new[] { fixture.SharedShortcutDirectory[0], fixture.SharedStateDirectory }) Directory.CreateDirectory(folder); File.Copy(photo, sharedPhoto); using (Bitmap bitmap = new Bitmap(32, 32)) bitmap.Save(art, System.Drawing.Imaging.ImageFormat.Png);
        AppUpdateTests.Session(source, fixture, false, async form => {
            await Page(form);
            PackLibrary library = (PackLibrary)Field(form, "library"); Label line = (Label)Field(form, "packDetails"); ToolTip tips = (ToolTip)Field(form, "appearanceTips");
            ThemeEntry[] mine = new[] { "PhotoCraft FilmCraft FigCraft", "PhotoCraft FilmCraft", "PhotoCraft", "LightCraft" }.Select((apps, number) => library.Save("Mine " + number, apps.Split(' ').ToDictionary(app => app, app => art), null)).ToArray();
            Call(form, "ReloadLibrary", Pop); await SavedDataTests.Idle(form); List<string> said = new List<string>();
            foreach (ThemeEntry pack in mine) { await SavedDataTests.Choose(form, pack.Id); said.Add(line.Text + " (" + tips.GetToolTip(line) + ")"); }
            // A developer build is an app that is counted already.
            IList<LauncherTile> tiles = (IList<LauncherTile>)Field(form, "appTiles"); LauncherTile[] all = tiles.ToArray(); AppEntry fig = all.Single(tile => tile.Entry.Application == "FigCraft").Entry;
            fig.DeveloperBuild = true; await SavedDataTests.Choose(form, mine[1].Id); said.Add(line.Text); fig.DeveloperBuild = false;
            Func<ThemeEntry, string> drawn = pack => (string)Call(form, "AppsDrawn", pack);
            tiles.Clear(); said.Add(drawn(mine[1])); tiles.Add(all.Single(tile => tile.Entry.Application == "PhotoCraft")); said.Add(drawn(mine[1])); said.Add(drawn(mine[3])); tiles.Clear(); foreach (LauncherTile tile in all) tiles.Add(tile);
            check(all.Length == 3 && said.SequenceEqual(new[] { "Icons for all 3 of your apps (The pack has 3 icons for ArtCraft's apps.)", "Icons for 2 of your 3 apps (The pack has 2 icons for ArtCraft's apps.)", "An icon for 1 of your 3 apps (The pack has 1 icon for ArtCraft's apps.)", "No icon for any of your 3 apps (The pack has 1 icon for ArtCraft's apps.)",
                    "Icons for all 2 of your apps", "2 icons", "An icon for your app", "No icon for your app" }),
                "The line under the app list counts the user's apps the pack draws, the hidden ones too and developer builds not, and its tooltip the pack's icons (" + String.Join("; ", said) + ")");

            // What counts as changed goes by BetterIcon's records.
            Action<string, string[]> record = (file, paths) => File.WriteAllText(file, AppUpdateTests.Json.Serialize(new { Entries = paths.Select(path => new { Path = path, OriginalHash = new string('0', 64), AppliedHash = File.Exists(path) ? BeyondTests.Digest(path) : new string('1', 64), PendingHash = "" }).ToArray() })); Func<bool, bool> changed = files => (bool)Call(form, "AnythingChanged", files);
            List<bool> found = new List<bool> { changed(false) }; record(manifest, new[] { photo + ".gone.lnk" }); found.Add(changed(false)); record(manifest, new[] { photo + ".gone.lnk", photo }); found.Add(changed(false)); File.WriteAllText(manifest, "{\"Entries\":[{\"Path\":"); found.Add(changed(false));
            record(manifest, new string[0]); found.Add(changed(false)); record(sharedManifest, new[] { sharedPhoto }); found.Add(changed(false)); File.Delete(sharedManifest); File.Delete(manifest); found.Add(changed(false));
            string records = (string)Call(form, "FileIconDirectory"); found.Add(changed(true)); Directory.CreateDirectory(records); found.Add(changed(true)); File.WriteAllText(Path.Combine(records, "one.json"), "{}"); found.Add(changed(true)); File.Delete(Path.Combine(records, "one.json"));
            check(found.SequenceEqual(new[] { false, false, true, true, false, true, false, false, false, false }), "Something is changed while the records name a shortcut that is still there, the user's own or a shared one, and while they can't be read (" + String.Join(", ", found) + ")");
            // One that got another icon since, or is left over from an app that is gone, is nothing to put back. The same goes for file types.
            found.Clear(); byte[] shortcut = File.ReadAllBytes(photo); record(manifest, new[] { photo }); found.Add(changed(false)); BetterIcon.Windows.ShellLink.SetIcon(photo, Path.Combine(Environment.SystemDirectory, "imageres.dll")); found.Add(changed(false)); File.WriteAllBytes(photo, shortcut); found.Add(changed(false));
            string left = Path.Combine(fixture.ShortcutDirectory[0], "Left over.lnk"); BetterIcon.Windows.ShellLink.Create(left, Path.Combine(root, "no such program.exe"), null); record(manifest, new[] { left }); found.Add(changed(false)); File.Delete(left); File.Delete(manifest);
            string classes = (string)typeof(LauncherForm).GetMethod("FileIconClassesKey", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { records, false }), type = Path.Combine(records, "Photocraft.Document.json");
            Action<string> given = value => { using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(classes + @"\Photocraft.Document\DefaultIcon")) key.SetValue("", value); };
            File.WriteAllText(type, AppUpdateTests.Json.Serialize(new ProjectIconBackup { Target = "Photocraft.Document", Original = new ProjectIconValue(), Applied = "\"C:\\pack.ico\",0" }));
            try { found.Add(changed(true)); given("\"C:\\pack.ico\",0"); found.Add(changed(true)); given(@"C:\another.ico,0"); found.Add(changed(true)); }
            finally { File.Delete(type); Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(classes.Substring(0, classes.LastIndexOf('\\')), false); }
            check(found.SequenceEqual(new[] { true, false, true, false, false, true, false }), "What somebody gave another icon since is nothing to put back, nor a shortcut whose program is gone (" + String.Join(", ", found) + ")");

            ContextMenuStrip menu = (ContextMenuStrip)Field(form, "packMenu"); Button more = (Button)Field(form, "appMore"); Control apply = (Control)Field(form, "apply"); ComboBox list = SavedDataTests.List(form, false); TabControl pages = (TabControl)Field(form, "pages");
            Func<bool, string> items = files => { Call(form, "BuildPackMenu", files); return String.Join(" ", menu.Items.Cast<ToolStripItem>().Select(item => item is ToolStripSeparator ? "|" : item.Text.Replace(" ", "_"))); };
            await First(form, false); string[] first = { items(false), items(true), apply.Visible.ToString() }; await SavedDataTests.Choose(form, Pop); string published = items(false); record(manifest, new[] { photo }); string restorable = items(false);
            await SavedDataTests.Choose(form, mine[0].Id); string personal = items(false); string[] untold = menu.Items.OfType<ToolStripMenuItem>().SelectMany(item => new[] { item }.Concat(item.DropDownItems.OfType<ToolStripMenuItem>())).Where(item => String.IsNullOrEmpty(item.ToolTipText)).Select(item => item.Text).ToArray();
            await First(form, false); string back = apply.Visible + " " + apply.Text + " " + Accented(form, "apply") + " " + Shown(form) + " " + items(false);
            check(first.SequenceEqual(new[] { "New_pack... Import...", "New_pack... Import...", "False" }) && published == "Customize... Remove_pack... | New_pack... Import..." && restorable == "Customize... Restore_app_defaults... Remove_pack... | New_pack... Import..." &&
                personal == "Edit_pack... Customize... Export_ZIP... Restore_app_defaults... Remove_pack... | New_pack... Import..." && untold.Length == 0,
                "A pack's menu has only what applies to it, each with a tooltip: " + String.Join("; ", first.Concat(new[] { published, restorable, personal })) + "; no tooltip: " + String.Join(", ", untold));
            check(back == "True Restore ArtCraft defaults... False ArtCraft default New_pack... Import...", "Once something was changed the first entry offers to restore it, in a plain button, and nothing says what is in use that nobody remembers (" + back + ")");

            // From the keyboard the menu opens on its first item, under the button and in line with it. Escape gives the keys back and stays.
            await SavedDataTests.Choose(form, Pop); more.Focus(); Func<string> open = () => menu.Visible + " " + menu.Items.Cast<ToolStripItem>().ToList().FindIndex(item => item.Selected); Rectangle under = more.RectangleToScreen(more.ClientRectangle); List<string> keys = new List<string>();
            await Key(more, Keys.Space); keys.Add(open()); string at = (menu.Bounds.Right - under.Right) + "," + (menu.Bounds.Top - under.Bottom); await Key(more, Keys.Down); keys.Add(open()); await Key(more, Keys.Escape); keys.Add(menu.Visible + " " + more.Focused + " " + pages.SelectedIndex);
            await Key(more, Keys.Enter); keys.Add(open()); await Key(more, Keys.Escape); keys.Add(menu.Visible + " " + more.Focused + " " + pages.SelectedIndex);
            check(keys.SequenceEqual(new[] { "True 0", "True 1", "False True 1", "True 0", "False True 1" }) && at == "0,2", "Space and Enter open the menu under its button on the first item, the arrows move in it, and Escape gives the keys back to the button (" + String.Join(", ", keys) + "; " + at + ")");
            // The menu key on the list opens the same menu, a right-click where the pointer is, and a click on the button without choosing an item.
            List<string> ways = new List<string>(); Point spot = list.PointToScreen(new Point(30, 8)); SendMessage(list.Handle, 0x007B, list.Handle, new IntPtr(-1)); ways.Add(open() + " " + (menu.Bounds.Right - under.Right)); menu.Close();
            SendMessage(list.Handle, 0x007B, list.Handle, new IntPtr((spot.Y << 16) | (spot.X & 0xFFFF))); ways.Add(open() + " " + (menu.Bounds.Location == spot)); menu.Close(); await Click(more); ways.Add(open()); menu.Close();
            // The click that closes the menu at its button is not one that opens it.
            typeof(LauncherForm).GetField("packMenuClosed", Any).SetValue(form, more); await Click(more); ways.Add(open()); await Click(more); ways.Add(open());
            Call(form, "SetBusy", true, null); ways.Add(menu.Visible + " " + more.Enabled); Call(form, "SetBusy", false, null); ways.Add(menu.Visible + " " + more.Enabled);
            check(ways.SequenceEqual(new[] { "True 0 0", "True -1 True", "True -1", "False -1", "True -1", "False False", "False True" }), "The menu key, a right-click and a click open it too, a second click closes it, and work does (" + String.Join(", ", ways) + ")");
            // The click that closes the menu of one list opens that of the other when it is on its button. The window comes to the pointer, not the pointer to it.
            Button other = (Button)Field(form, "fileMore"); Point place = form.Location; List<string> clicks = new List<string>();
            foreach (Button next in new[] { other, more }) {
                form.Location = Point.Empty; Point from = next.PointToScreen(new Point(next.Width / 2, next.Height / 2)), pointer = Cursor.Position; form.Location = new Point(pointer.X - from.X, pointer.Y - from.Y);
                Call(form, "ShowPackMenu", false, null, false); bool opened = menu.Visible; menu.Close(ToolStripDropDownCloseReason.AppClicked); await Click(next);
                clicks.Add(opened + " " + menu.Visible + " " + (menu.Visible ? items(true) == String.Join(" ", menu.Items.Cast<ToolStripItem>().Select(item => item is ToolStripSeparator ? "|" : item.Text.Replace(" ", "_"))) : false)); menu.Close(); AppUpdateTests.Set(form, "packMenuClosed", null);
            }
            form.Location = place;
            check(clicks.SequenceEqual(new[] { "True True True", "True False False" }), "With one list's menu open a click on the other list's button opens that one's at once, and a click on its own button closes it (" + String.Join(", ", clicks) + ")");
            // While a list is open the page stays about the pack that was chosen, whichever row the pointer or the arrow keys are on.
            await SavedDataTests.Choose(form, Pop); string about = line.Text + " " + apply.Text + " " + Shown(form); ToolStripDropDown rows = OpenList.Open(list); ToolStripMenuItem at0 = OpenList.Selected(rows); OpenList.Key(list, Keys.End); bool on = at0 != null && OpenList.Selected(rows) != at0;
            Call(form, "RenderSelection"); Call(form, "UpdatePackButtons"); string open2 = line.Text + " " + apply.Text + " " + Shown(form) + " " + ((ThemeEntry)Call(form, "get_SelectedTheme")).Id; OpenList.Key(list, Keys.Escape); Application.DoEvents();
            check(on && open2 == about + " " + Pop && line.Text + " " + apply.Text + " " + Shown(form) == about && about.StartsWith("Icons for all 3 of your apps", StringComparison.Ordinal), "An app that is found while a list is open changes the line for the pack that was chosen, not for the row under the pointer (" + on + ", " + about + " / " + open2 + ")");
            // Whoever put everything back finds the keys on the list: the button they pressed is gone.
            await First(form, false); record(manifest, new[] { photo }); Call(form, "UpdatePackButtons"); form.Activate(); apply.Focus(); bool pressed = apply.Focused; Call(form, "SetBusy", true, null); File.Delete(manifest); Call(form, "SetBusy", false, null);
            check(pressed && !apply.Visible && list.Focused, "When the button that was pressed is gone afterwards, the keys are on its list (" + pressed + ", " + apply.Visible + ", " + list.Focused + ")");
            return false;
        });
    }

    // Whether the closed list has the dot at its corner, as it is drawn.
    static bool Dot(LauncherForm form)
    {
        ComboBox list = SavedDataTests.List(form, false); int accent = ((AppearancePalette)Field(form, "appearancePalette")).Accent.ToArgb();
        using (Bitmap image = new Bitmap(list.Width, list.Height)) {
            list.DrawToBitmap(image, new Rectangle(Point.Empty, list.Size));
            for (int x = image.Width - 14; x < image.Width; x++) for (int y = 0; y < 14; y++) if (image.GetPixel(x, y).ToArgb() == accent) return true;
        }
        return false;
    }
    // A worker in front of BetterIcon's own stands in for GitHub: what is published is the list beside it.
    internal static readonly string[] StandIn = {
        "param([string]$RequestPath, [string]$ResponsePath)",
        "$request = [IO.File]::ReadAllText($RequestPath) | ConvertFrom-Json; $action = [string]$request.Action",
        "$list = Join-Path $request.StateDirectory 'pack-catalog\\latest.tsv'; $published = Join-Path $PSScriptRoot 'main\\published.tsv'",
        "function Has([string]$Name) { [IO.File]::Exists((Join-Path $PSScriptRoot $Name)) }",
        // As a refresh does, it leaves a file alone that is as it should be.
        "function Keep([string]$Path, [string[]]$Lines) { if (![IO.File]::Exists($Path) -or ([IO.File]::ReadAllLines($Path) -join '|') -cne ($Lines -join '|')) { [IO.File]::WriteAllLines($Path, $Lines) } }",
        "[IO.File]::WriteAllText((Join-Path $PSScriptRoot ('asked ' + $action)), ''); [IO.File]::AppendAllText((Join-Path $PSScriptRoot 'asked.txt'), $action + \"`n\")",
        "if ($action -eq 'RefreshPackCatalog') {",
        "    for ($waited = 0; $waited -lt 1200 -and (Has 'hold'); $waited++) { Start-Sleep -Milliseconds 50 }",
        "    if (Has 'offline') { [IO.File]::WriteAllText($ResponsePath, '{\"Success\":false,\"Error\":\"Couldn''t look for icon packs: offline.\"}'); exit 1 }",
        // It keeps main's list of apps, and leaves out the art of an app that BetterIcon doesn't know yet.
        "    $kept = Join-Path $request.StateDirectory 'pack-catalog\\published'; [void][IO.Directory]::CreateDirectory($kept); $rows = [IO.File]::ReadAllLines($published)",
        "    if (Has 'apps.json') { Keep (Join-Path $kept 'ArtCraftApps.json') ([IO.File]::ReadAllLines((Join-Path $PSScriptRoot 'apps.json'))) }",
        "    if ('WidgetCraft' -notin $request.Apps) { $rows = @($rows -notmatch 'WidgetCraft') }",
        "    Keep $list $rows; Keep (Join-Path $kept 'revision.txt') $rows[0].Split([char]9)[0]",
        "    $request.Action = 'Catalog'; [IO.File]::WriteAllText($RequestPath, ($request | ConvertTo-Json -Depth 8))",
        "}",
        "& '{0}' -RequestPath $RequestPath -ResponsePath $ResponsePath; $code = $LASTEXITCODE",
        "if ($action -eq 'RefreshPackCatalog') { Keep (Join-Path $request.StateDirectory 'pack-catalog\\latest-lists.txt') (& (Get-Module 'BetterIcon.Windows') { (Get-PackList).Known }) }",
        "exit $code"
    };
    // The regular check that finds something new, a start after it, and Look now in Settings.
    static void UpToDate(string root, string source, Action<bool, string> check)
    {
        const string worn = "Craft-Icons-RepairFixture/Worn", come = "Craft-Icons-RepairFixture/New", extra = "Craft-Icons-RepairFixture/Extra";
        string built = Path.Combine(root, "repair-packs-state"), stand = Path.Combine(root, "manage-news-worker"), published = Path.Combine(stand, "main", "published.tsv"), hold = Path.Combine(stand, "hold");
        if (!Directory.Exists(built)) { Console.WriteLine("SKIP Lists that keep themselves up to date (Test-TrayUI.ps1 made no published pack fixtures)"); return; }
        FixtureConfig fixture = Fixture(root, "manage-news", new Preferences { Theme = worn, AppliedTheme = "" }, "PhotoCraft"); SavedDataTests.CopyFolder(built, fixture.StateDirectory); Directory.CreateDirectory(Path.GetDirectoryName(published)); ShortcutScopeTests.Lists(stand, source);
        File.WriteAllText(Path.Combine(stand, "BetterIcon.TrayWorker.ps1"), String.Join("\r\n", StandIn).Replace("{0}", Path.Combine(source, "BetterIcon.TrayWorker.ps1").Replace("'", "''")));
        // Known until now: the list without New. Published since: New, and other artwork for Worn.
        string kept = Path.Combine(fixture.StateDirectory, "pack-catalog", "latest.tsv"); string[] rows = File.ReadAllLines(kept).Select(row => row.Contains("/Worn/PhotoCraft.png") ? new string('0', 40) + row.Substring(40) : row).ToArray();
        File.WriteAllLines(kept, File.ReadAllLines(kept).Where(row => !row.Contains("/New/")));
        // Each list that is published is main's next commit, which the listing of the branches names.
        string curl = Path.Combine(root, "manage-news-curl"), header = rows[0].Substring(40), asks = Path.Combine(stand, "asked.txt"); Directory.CreateDirectory(curl); CurlStandIn.Use(curl); int commits = 0;
        Action<IEnumerable<string>> publish = list => { string main = (++commits).ToString("x40"); File.WriteAllLines(published, new[] { main + header }.Concat(list.Skip(1))); CurlStandIn.Branches(curl, main, File.ReadAllText(Path.Combine(source, "PreviewArtworkRevision.txt")).Trim()); };
        Func<string> workers = () => { string all = File.Exists(asks) ? String.Join("+", File.ReadAllLines(asks)) : ""; File.Delete(asks); return all; };
        publish(rows);
        Func<string[]> downloads = () => Directory.GetFiles(Path.Combine(fixture.StateDirectory, "downloads"), "*", SearchOption.AllDirectories).OrderBy(file => file, StringComparer.Ordinal).ToArray();
        AppUpdateTests.Session(stand, fixture, false, async form => {
            await Page(form); Label status = (Label)Field(form, "status"); ContextMenuStrip menu = (ContextMenuStrip)Field(form, "packMenu"); ComboBox list = SavedDataTests.List(form, false);
            bool before = SavedDataTests.Listed(form, come) == null && !Marked(form) && !Marked(form, true) && !Dot(form) && status.Text == ""; string[] here = downloads(); status.Text = "Something was done.";
            ListView icons = (ListView)Field(form, "packPreview"); ListViewItem last = icons.Items[icons.Items.Count - 1]; last.Selected = last.Focused = true; string on = last.Text;
            File.WriteAllText(hold, ""); Task checking = (Task)Call(form, "CheckForPackUpdates"); bool asked = await AppUpdateTests.Until(() => File.Exists(Path.Combine(stand, "asked RefreshPackCatalog")), 60);
            bool free = !(bool)Field(form, "busy") && list.Enabled && ((Control)Field(form, "apply")).Enabled && !((Control)Field(form, "loadingPanel")).Visible;
            check(before && asked && free, "When the regular check finds something new, the new list is read in the background: nothing is disabled and no busy bar shows (" + before + ", " + asked + ", " + free + ")");
            // It waits while a menu is open, or a list, whose rows stay as they are, and leaves what the user has chosen and what the status line says.
            Call(form, "ShowPackMenu", false, null, false); File.Delete(hold); await AppUpdateTests.Until(() => Field(form, "packRefresh") == null, 60); await Task.Delay(1500);
            Task quiet = (Task)Call(form, "QuietForUpdate", CancellationToken.None); bool goes = await AppUpdateTests.Until(() => quiet.IsCompleted, 10);
            bool waits = menu.Visible && SavedDataTests.Listed(form, come) == null && !checking.IsCompleted; menu.Close(); ToolStripDropDown listed = OpenList.Open(list); string words = OpenList.Words(listed); await Task.Delay(700);
            waits &= listed.Visible && OpenList.Menu(list) == listed && OpenList.Words(listed) == words && SavedDataTests.Listed(form, come) == null && !checking.IsCompleted; list.DroppedDown = false; await AppUpdateTests.Until(() => checking.IsCompleted, 30);
            ThemeEntry arrived = SavedDataTests.Listed(form, come), changed = SavedDataTests.Listed(form, worn); string[] saved = AppUpdateTests.Saved(fixture).FreshPacks;
            check(waits && arrived != null && arrived.NeedsDownload && changed.UpdateAvailable && list.SelectedItem == changed && status.Text == "Something was done." && downloads().SequenceEqual(here),
                "It is taken in once the menu is closed, and the list that was open. The chosen pack stays chosen, the status line keeps what it says, and nothing is downloaded (" + waits + ", " + (arrived != null) + ", " + status.Text + ")");
            check(waits && goes, "An update of BetterIcon isn't held up by a new list that waits, which it would do as long as the update's own dialog is open (" + waits + ", " + goes + ")");
            Func<bool> keys = () => icons.Items.Count > 1 && icons.SelectedItems.Count == 1 && icons.SelectedItems[0].Text == on && icons.FocusedItem == icons.SelectedItems[0]; bool stays = icons.Items.Contains(last) && keys();
            // One of its images is another file now: the preview is drawn again.
            string image = changed.Icons.First(icon => AppNames.Display(icon.Application) != on).Path; DateTime written = File.GetLastWriteTimeUtc(image); File.SetLastWriteTimeUtc(image, written.AddSeconds(-9)); Call(form, "ReloadPacks", null, null); bool again = !icons.Items.Contains(last) && keys(); File.SetLastWriteTimeUtc(image, written);
            check(stays && again, "The preview stays as it is while its icons are the same. Drawn again, the icon that the keys were on still has them (" + stays + ", " + again + "; " + on + " of " + icons.Items.Count + ", " + (icons.SelectedItems.Count == 0 ? "none" : icons.SelectedItems[0].Text) + ")");
            // Main where it was, GitHub out of reach, and a commit that changes no pack.
            Func<Task<string>> regular = async () => { workers(); CurlStandIn.Runs(curl); await (Task)Call(form, "CheckForPackUpdates"); return CurlStandIn.Runs(curl).Length + " " + workers(); };
            string none = await regular(); CurlStandIn.Use(null); string away = await regular(); CurlStandIn.Use(curl); publish(rows); string moved = await regular(), then = await regular();
            check(none == "1 " && away == "0 " && moved == "1 RefreshPackCatalog" && then == "1 ", "The regular check asks GitHub one small question. A worker starts only when main has moved, and not while GitHub is out of reach (" + String.Join(", ", none, away, moved, then) + ")");
            // Meanwhile the packs that Setup handed over come, one after the other: here one that has come, and the last one.
            Action<string, object> set = (name, value) => typeof(LauncherForm).GetField(name, Any).SetValue(form, value); string fetch = Path.Combine(stand, "asked RefreshPackCatalog"); publish(rows); workers(); File.Delete(fetch); File.WriteAllText(hold, "");
            set("setupDownloading", true); checking = (Task)Call(form, "CheckForPackUpdates"); asked = await AppUpdateTests.Until(() => File.Exists(fetch), 60); set("catalogEpoch", (int)Field(form, "catalogEpoch") + 1); File.Delete(hold);
            await AppUpdateTests.Until(() => Field(form, "packRefresh") == null, 60); await Task.Delay(1500); string during = workers(); bool open = !checking.IsCompleted; set("setupDownloading", false); await AppUpdateTests.Until(() => checking.IsCompleted, 60); string ended = workers();
            check(asked && during == "RefreshPackCatalog" && open && ended == "Catalog", "While the packs that Setup handed over come, a new list is fetched once and read once, not again after each pack (" + asked + ", " + during + ", " + open + ", " + ended + ")");
            check(Marked(form) && Marked(form, true) && Dot(form) && saved.OrderBy(id => id, StringComparer.Ordinal).SequenceEqual(new[] { come, worn }) && State(form, come, true) == "New" && State(form, come, false) == "Download" && State(form, worn, true) == "Update available" &&
                list.AccessibleDescription.EndsWith(" New or updated packs are in the list.", StringComparison.Ordinal),
                "Both lists that have something new get the dot, a new pack says so in the open list, and what has come is saved (" + String.Join(", ", saved) + ")");
            return false;
        });
        AppUpdateTests.Session(stand, fixture, false, async form => {
            await Page(form); Label status = (Label)Field(form, "status"); ComboBox list = SavedDataTests.List(form, false);
            bool stays = Marked(form) && Marked(form, true) && Dot(form); list.Focus(); list.DroppedDown = true; Application.DoEvents();
            string open = OpenList.State(OpenList.RowOf(list, SavedDataTests.Listed(form, come))) + " " + Marked(form) + " " + Marked(form, true) + " " + AppUpdateTests.Saved(fixture).FreshPacks.Length; list.DroppedDown = false; Application.DoEvents(); string closed = State(form, come, true) + " " + Dot(form);
            check(stays && open == "New False False 0" && closed == "Download False" && !list.AccessibleDescription.Contains("New or updated"), "A restart keeps the dot. Opening the list takes it away, from the other list too, and a new pack says New until the list is closed (" + stays + ", " + open + ", " + closed + ")");
            // Look now: apps and packs together, and one sentence. The pack that comes has no artwork for files.
            publish(rows.Concat(rows.Where(row => row.Contains("/New/") && !row.Contains("/FileTypes/")).Select(row => row.Replace("/New/", "/Extra/")))); File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(fixture.ShortcutDirectory[0], "FigCraft.lnk"));
            Func<Task<string>> look = async () => { await (Task)Call(form, "LookAgain"); await SavedDataTests.Idle(form); return status.Text; };
            workers(); List<string> by = new List<string>(); string found = await look(); by.Add(workers()); bool news = Marked(form) && !Marked(form, true) && State(form, extra, true) == "New"; string nothing = await look(); by.Add(workers());
            // Then without the branch that the sample pictures are on, and without GitHub.
            string names = Path.Combine(curl, "branches.txt"); File.WriteAllLines(names, File.ReadAllLines(names).Where(line => !line.EndsWith(BetterIcon.Windows.GitHub.Pictures, StringComparison.Ordinal))); nothing += await look(); by.Add(workers());
            CurlStandIn.Use(null); string alone = await look(); by.Add(workers()); CurlStandIn.Use(curl);
            File.WriteAllText(Path.Combine(stand, "offline"), ""); publish(File.ReadAllLines(published)); string failed = await look(); by.Add(workers());
            check(found == "Found 1 new app and 1 new pack." && news && nothing == "No new apps or packs.No new apps or packs." && failed == "Couldn't look for icon packs: offline." && alone == "Couldn't look for icon packs: BetterIcon couldn't reach GitHub. Check your internet connection, then choose Look now again." && ((ThemeEntry)list.SelectedItem).Id == worn, "Look now looks for apps and packs and says in one sentence what it found, or why it couldn't look (" + String.Join(" | ", found, nothing, alone, failed) + ")");
            check(by.SequenceEqual(new[] { "RefreshPackCatalog", "Catalog", "", "", "RefreshPackCatalog" }), "Look now asks one worker for the packs and the apps, and none once the packs are known to be as they were read, or while GitHub is out of reach (" + String.Join(", ", by) + ")");
            // A second app with the name of one that is here changes what the first one's tile goes by, and is still one new app.
            File.Delete(Path.Combine(stand, "offline")); string[] places = new[] { "One", "Two" }.Select(folder => Path.Combine(fixture.ShortcutDirectory[0], folder, "FilmCraft.lnk")).ToArray(); List<string> looks = new List<string>();
            foreach (string place in places) { string program = Path.Combine(root, "manage-news-apps", Path.GetFileName(Path.GetDirectoryName(place)), "filmcraft.exe"); foreach (string made in new[] { program, place }) Directory.CreateDirectory(Path.GetDirectoryName(made)); File.Copy(Path.Combine(root, "LaunchProbe.exe"), program); BetterIcon.Windows.ShellLink.Create(place, program, null); looks.Add(await look()); }
            int tiles = ((ListView)Field(form, "apps")).Items.Cast<ListViewItem>().Count(item => item.Text == "FilmCraft"); File.Delete(places[1]); looks.Add(await look());
            check(tiles == 2 && looks.SequenceEqual(new[] { "Found 1 new app.", "Found 1 new app.", "No new apps or packs." }), "An app that shares its name with another counts once when it comes, and nothing is new when it goes (" + tiles + "; " + String.Join(" | ", looks) + ")");
            return false;
        });
        // As after an update of BetterIcon, whose own list lacks New, which the user has seen, and has a pack that is new to them. While
        // the published list is on its way the setting for apps beyond ArtCraft is switched.
        const string later = "Craft-Icons-RepairFixture/Shipped";
        string fetches = Path.Combine(stand, "asked RefreshPackCatalog"); rows = File.ReadAllLines(published); File.WriteAllLines(kept, new[] { new string('0', 40) + header }.Concat(rows.Skip(1).Where(row => !row.Contains("/New/"))).Concat(rows.Where(row => row.Contains("/Extra/")).Select(row => row.Replace("/Extra/", "/Shipped/")))); File.Delete(Path.Combine(fixture.StateDirectory, StartupCatalog.FileName));
        AppUpdateTests.Session(stand, fixture, false, async form => {
            await Page(form); bool lacks = SavedDataTests.Listed(form, come) == null; File.Delete(fetches); File.WriteAllText(hold, "");
            string own = State(form, later, true); ComboBox list = SavedDataTests.List(form, false); list.Focus(); list.DroppedDown = true; Application.DoEvents(); list.DroppedDown = false; Application.DoEvents(); bool seen = !Marked(form);
            Task checking = (Task)Call(form, "CheckForPackUpdates"); bool asked = await AppUpdateTests.Until(() => File.Exists(fetches), 60); await (Task)Call(form, "ToggleBeyond"); bool switched = AppUpdateTests.Saved(fixture).BeyondArtCraft;
            File.Delete(hold); bool ended = await AppUpdateTests.Until(() => checking.IsCompleted, 60); await SavedDataTests.Idle(form); ThemeEntry arrived = SavedDataTests.Listed(form, come);
            check(lacks && asked && switched && ended && arrived != null, "New packs come into the lists also when apps beyond ArtCraft are turned on while the list is on its way (" + lacks + ", " + asked + ", " + switched + ", " + ended + ", " + (arrived != null) + ")");
            check(own == "New" && seen && State(form, come, true) == "Download" && !Marked(form) && AppUpdateTests.Saved(fixture).KnownPacks.ContainsKey(later),
                "After an update of BetterIcon a pack that came with its list is new, and one the user has seen is not when it comes back (" + own + ", " + seen + ", " + State(form, come, true) + ", " + Marked(form) + ": " + String.Join(", ", AppUpdateTests.Saved(fixture).FreshPacks) + ")");
            return false;
        });
        // ArtCraft brings out an app, with an icon for it in a pack. The check has no new pack or update to count.
        File.WriteAllLines(kept, rows); publish(rows.Concat(rows.Where(row => row.Contains("/New/PhotoCraft.png")).Select(row => row.Replace("/New/PhotoCraft.png", "/New/WidgetCraft.png")))); File.WriteAllText(Path.Combine(stand, "apps.json"), "[{\"Name\":\"WidgetCraft\"}]");
        AppUpdateTests.Session(stand, fixture, false, async form => {
            await Page(form); int had = SavedDataTests.Listed(form, come).IconCount; File.Delete(fetches); await (Task)Call(form, "CheckForPackUpdates"); await SavedDataTests.Idle(form); bool fetched = File.Exists(fetches); int has = SavedDataTests.Listed(form, come).IconCount; File.Delete(fetches); await (Task)Call(form, "CheckForPackUpdates");
            check(fetched && has == had + 1 && ArtCraftApps.Keys.Contains("WidgetCraft") && !File.Exists(fetches), "An app that ArtCraft brings out while BetterIcon runs has its icons in the packs at once, and the list is fetched for it once (" + fetched + ", " + had + " to " + has + ", " + File.Exists(fetches) + ")");
            return false;
        });
        ArtCraftApps.Use(null); CurlStandIn.Use(null);
    }
}
