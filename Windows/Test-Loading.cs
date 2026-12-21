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
                check(!themes.Enabled && apps.Enabled && preview.Enabled && ((IconGridView)apps).InputBlocked && ((IconGridView)preview).InputBlocked && !((Control)Field(form, "apply")).Enabled && !((Control)Field(form, "iconSizeSlider")).Enabled,
                    "Loading disables conflicting pack, launch, apply and zoom actions");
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
                check(preview.Items.Count == target.IconCount && ((Label)Field(form, "status")).Text.Contains("loaded") && json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).Theme == target.Id,
                    "The completed pack updates its artwork, ready status and saved selection together");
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
                check(errorSeen && !(bool)Field(form, "busy") && !indicator.Visible && themes.Enabled && !((IconGridView)apps).InputBlocked && !((IconGridView)preview).InputBlocked && ReferenceEquals(themes.SelectedItem, target) && json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).Theme == target.Id,
                    "A failed preview load clears loading and restores the last successful selection without saving the failed pack");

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
        public TableLayoutPanel Panel; public Label Title, Hint; public Control Control;
        public bool Checked { get { return ((CheckBox)Control).Checked; } }
        public bool Enabled { get { return Control.Enabled; } }
        public string Text { get { return Title.Text; } }
        public string ToolTipText { get { return Hint.Text; } }
        // As a click on the row's switch or button, which does nothing while it is disabled.
        public void PerformClick() { if (Control.Enabled) typeof(Control).GetMethod("OnClick", Instance).Invoke(Control, new object[] { EventArgs.Empty }); }
    }
    public static bool Offered(LauncherForm form, string name) { return (bool)typeof(LauncherForm).GetMethod("AppSettingOffered", Instance).Invoke(form, new object[] { name }); }
    public static Row Any(LauncherForm form, string name)
    {
        typeof(LauncherForm).GetMethod("EnsureAppSettings", Instance).Invoke(form, null);
        TableLayoutPanel panel = (TableLayoutPanel)form.Controls.Find(name, true).Single();
        return new Row { Panel = panel, Title = (Label)panel.GetControlFromPosition(0, 0), Hint = (Label)panel.GetControlFromPosition(0, 1), Control = panel.GetControlFromPosition(1, 0) };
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
            check(StartupCatalog.Read(copy, build + " ") == null && StartupCatalog.Read(Path.Combine(root, "no such file.json"), build) == null,
                "Another build's file and a missing file give no kept apps and packs");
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
                && ((ListView)Field(form, "packPreview")).Items.Count > 0 && form.Text.EndsWith(shown.Version),
                "The next start shows the kept apps and packs at once, with nothing disabled, before they have been read again");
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
            bool busy = Flag(form, "busy") && Tiles(form).SequenceEqual(one);
            check(busy && ReapplyTests.WaitFor(() => asked.IsCompleted, 180) && !Flag(form, "catalogUnconfirmed") && Tiles(form).SequenceEqual(two)
                && ReapplyTests.WaitFor(() => !Confirming(form), 180) && events(Replaced) == 2 && events(Confirmed) == 1 && Tiles(form).SequenceEqual(two),
                "A reading the user asks for meanwhile confirms the apps and packs, and the one in the background shows nothing more");
        });

        // A file of another build, and one that cannot be read.
        int shownBefore = events(Shown);
        StartupCatalog other = large.Deserialize<StartupCatalog>(File.ReadAllText(kept));
        other.Build = "another build";
        File.WriteAllText(kept, large.Serialize(other));
        Start(source, fixture, form => {
            bool reading = Reading(form);
            check(reading && ReapplyTests.WaitFor(() => Settled(form), 180) && events(Shown) == shownBefore && Tiles(form).SequenceEqual(two),
                "Apps and packs kept by another build of BetterIcon are not shown: this build reads them first");
        });
        check(StartupCatalog.Read(kept, build) != null, "This build's apps and packs then take the other build's place");
        File.WriteAllText(kept, "{\"Build\":");
        Start(source, fixture, form => {
            bool reading = Reading(form);
            check(reading && ReapplyTests.WaitFor(() => Settled(form), 180) && events(Shown) == shownBefore && Tiles(form).SequenceEqual(two),
                "A kept file that cannot be read is passed over, and the apps and packs are read first");
        });
        check(StartupCatalog.Read(kept, build) != null && shownBefore == 4, "A file that could not be read is replaced, and four of these starts showed kept apps and packs");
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
        return ((ContextMenuStrip)Field(form, "trayMenu")).Items.Cast<ToolStripItem>().Select(item => item is ToolStripSeparator ? "-" : item.Text).ToArray();
    }
    static ToolStripMenuItem MenuItem(LauncherForm form, string text) { return ((ContextMenuStrip)Field(form, "trayMenu")).Items.OfType<ToolStripMenuItem>().Single(item => item.Text == text); }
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
        byte[] preferences = File.ReadAllBytes(preferencesPath);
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
            string[] always = { "LauncherShortcutSetting", "CheckForUpdatesSetting", "CheckNowSetting", "AppOrderSetting", "InstalledAppsSetting", "AvailablePacksSetting", "BuiltInPacksSetting" };
            string[] sometimes = { "DeveloperBuildsSetting", "DevTagSetting", "SharedShortcutsSetting", "WebPSupportSetting", "SetupDownloadsSetting" };
            string[] every = always.Concat(sometimes).Concat(new[] { "OpenAtLoginSetting", "AutomaticSharedSetting", "NewVersionSetting" }).ToArray();
            Func<string, bool> shown = name => SettingsPage.Offered(form, name) && SettingsPage.Any(form, name).Panel.Visible;
            Func<string, bool> gone = name => !SettingsPage.Offered(form, name) && !SettingsPage.Any(form, name).Panel.Visible;
            Func<string, bool> section = name => view.Controls.Find(name, true).Single().Visible;
            string[] usual = { "Open BetterIcon", "Launch an ArtCraft app", "Manage Icons...", "Settings...", "-", "Exit BetterIcon" };
            string[] waiting = { "Open BetterIcon", "Launch an ArtCraft app", "Manage Icons...", "Settings...", "-", "Apply your icons to shared shortcuts...", "-", "Exit BetterIcon" };
            bool bare, full, plainMenu, sharedMenu, switchDrawn, named;
            try {
                Set(form, "pendingShared", new ResultItem[0]); Set(form, "developerBuilds", new AppEntry[0]); Set(form, "webpOffered", false); Set(form, "setupOffered", false);
                Call(form, "BuildTrayMenu");
                bool automatic = SettingsPage.Offered(form, "AutomaticSharedSetting");
                bare = always.All(shown) && sometimes.All(gone) && // The Launcher's section always has its order.
                    section("GeneralSettingsSection") && section("AppsAndPacksSettingsSection") && section("LauncherSettingsSection") &&
                    section("SharedShortcutsSettingsSection") == automatic && !section("DownloadsSettingsSection");
                plainMenu = Menu(form).SequenceEqual(usual);
                Set(form, "pendingShared", new[] { new ResultItem { Shortcut = Path.Combine(Path.GetTempPath(), "PhotoCraft.lnk"), Hash = "a" } });
                Set(form, "developerBuilds", new[] { new AppEntry { Application = "PhotoCraft", Name = "PhotoCraft Nightly", DeveloperBuild = true, Version = "0.1.0", Target = Application.ExecutablePath } });
                Set(form, "webpOffered", true); Set(form, "setupOffered", true);
                Call(form, "BuildTrayMenu");
                SettingsPage.Row builds = SettingsPage.Any(form, "DeveloperBuildsSetting"), tag = SettingsPage.Any(form, "DevTagSetting"), shared = SettingsPage.Any(form, "SharedShortcutsSetting");
                full = always.All(shown) && sometimes.All(shown) && new[] { "GeneralSettingsSection", "LauncherSettingsSection", "AppsAndPacksSettingsSection", "SharedShortcutsSettingsSection", "DownloadsSettingsSection" }.All(section) &&
                    builds.Checked == live.ShowDeveloperBuilds && tag.Checked == live.ShowDevTag && tag.Enabled == live.ShowDeveloperBuilds && SettingsPage.Above(builds, tag) &&
                    shared.Text == "1 shared shortcut waits for your icons" && shared.Enabled;
                sharedMenu = Menu(form).SequenceEqual(waiting);
                // Every row at once: its switch or button says what it is.
                named = every.All(name => {
                    SettingsPage.Row row = SettingsPage.Any(form, name);
                    return !String.IsNullOrEmpty(tips.GetToolTip(row.Control)) && row.Control.AccessibleName == row.Title.Text && row.Control.AccessibleDescription == row.Hint.Text &&
                        row.Title.Text.Length > 0 && row.Hint.Text.Length > 0;
                }) && !String.IsNullOrEmpty(tips.GetToolTip(back)) && back.AccessibleName == "Back";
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
                Set(form, "pendingShared", pendingBefore); Set(form, "developerBuilds", buildsBefore); Set(form, "webpOffered", webpBefore); Set(form, "setupOffered", setupBefore);
                Call(form, "BuildTrayMenu");
            }
            check(bare && full, "The page offers what applies now, and hides the rows and the whole sections that do not (" + bare + ", " + full + ")");
            check(plainMenu && sharedMenu, "The tray menu holds Open, Launch, Manage Icons, Settings and Exit, and the shared shortcuts' item only while some wait");
            check(named, "Every switch and button of the page has a tooltip, and its row's name and explanation for assistive technology");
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
            Catalog catalog = (Catalog)Field(form, "catalog"); ThemeEntry[] published = ((ThemeEntry[])Field(form, "bundledThemes")).Where(theme => !theme.Expanded).ToArray();
            int found = catalog.Apps.Select(app => app.Application).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            string shortcutHint = SettingsPage.Any(form, "LauncherShortcutSetting").Hint.Text;
            check(SettingsPage.Any(form, "InstalledAppsSetting").Hint.Text.StartsWith(found + (found == 1 ? " app found." : " apps found.")) &&
                SettingsPage.Any(form, "AvailablePacksSetting").Hint.Text.StartsWith(published.Length + (published.Length == 1 ? " pack in the list." : " packs in the list.")) &&
                (live.Hotkey.Enabled ? shortcutHint.StartsWith(live.Hotkey.ToString()) : shortcutHint == LauncherForm.SettingsTexts.HotkeyOff),
                "Its rows say how many apps and packs BetterIcon knows, and what the Launcher shortcut is");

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
            // Reset has work only while the apps are in the user's order, and Check now only where BetterIcon looks for updates.
            string[] idleToo = always.Except(new[] { "AppOrderSetting", "CheckNowSetting" }).ToArray();
            check(paused && leaves && held && idleToo.All(name => SettingsPage.Any(form, name).Enabled) && MenuItem(form, "Settings...").Enabled && fromLauncher.Enabled && fromManage.Enabled,
                "While an operation runs, the page's buttons, the two Settings gears and the tray's Settings item wait for it, and Escape still leaves the page");
            check(File.ReadAllBytes(preferencesPath).SequenceEqual(preferences), "Opening and leaving the Settings page, from both tabs and from the tray menu, changes no preference");
            Click(fromLauncher); Application.DoEvents();

            // Restore for the built-in packs: one is taken off the lists first.
            PackLibrary library = (PackLibrary)Field(form, "library");
            library.RestoreBundled(); Call(form, "ReloadLibrary", new object[] { null });
            int listed = library.VisibleThemes(published).Length;
            string[] inUse = { live.Theme, live.FileTheme, live.AppliedTheme };
            ThemeEntry spare = library.VisibleThemes(published).First(pack => !pack.Managed && !pack.IsDefault && !inUse.Contains(pack.Id, StringComparer.OrdinalIgnoreCase));
            library.Remove(spare); Call(form, "ReloadLibrary", new object[] { null });
            bool taken = library.VisibleThemes(published).Length == listed - 1;
            SettingsPage.Any(form, "BuiltInPacksSetting").PerformClick();
            bool restored = library.VisibleThemes(published).Length == listed && status.Text == LauncherForm.SettingsTexts.BuiltInOne && repeated.Text == status.Text;
            SettingsPage.Any(form, "BuiltInPacksSetting").PerformClick();
            check(taken && restored && status.Text == LauncherForm.SettingsTexts.BuiltInNone && library.VisibleThemes(published).Length == listed && SettingsPage.IsOpen(form),
                "Restore brings a built-in pack back to the lists and says so on the page's status line, and says so too when none was off them");
            Settle(form, 60);

            // Refresh for the installed apps.
            Catalog before = (Catalog)Field(form, "catalog");
            SettingsPage.Any(form, "InstalledAppsSetting").PerformClick();
            bool reading = (bool)Field(form, "busy") && !SettingsPage.Any(form, "InstalledAppsSetting").Enabled;
            bool read = ReapplyTests.WaitFor(() => !(bool)Field(form, "busy") && !ReferenceEquals(Field(form, "catalog"), before), 180);
            check(reading && read && SettingsPage.IsOpen(form) && view.Visible && SettingsPage.Any(form, "InstalledAppsSetting").Enabled,
                "Refresh for the installed apps reads them again and leaves the Settings page open");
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
        ToolStripMenuItem launch = ((ContextMenuStrip)Field(form, "trayMenu")).Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Launch an ArtCraft app");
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
        byte[] preferences = File.ReadAllBytes(preferencesPath);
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
                bool none = !hide.Available && ((ToolStripMenuItem)Field(form, "chooseAppIcon")).Enabled;
                iconMenu.Close(); pages.SelectedIndex = 0; Application.DoEvents();
                check(none, "The menu of an icon in a pack's preview does not offer to hide the app: hiding is the Launcher's");
            }

            // The Settings page has no list of the hidden apps: the eye shows them, and an app's right-click menu puts one back.
            Call(form, "ShowAppSettings"); Application.DoEvents();
            Button reset = (Button)Field(form, "resetOrderSetting");
            Func<string, string> hint = row => SettingsPage.Any(form, row).Hint.Text;
            bool noList = new[] { "HiddenAppsSetting", "HiddenAppsList", "ShowAllAppsButton", "ShowHiddenAppButton" }.All(item => form.Controls.Find(item, true).Length == 0);
            check(noList, "The Settings page has no row or list of hidden apps: the Launcher's eye shows them, and an app's right-click menu puts one back");
            Call(form, "ShowHiddenApps", key); Application.DoEvents();
            bool back = Tiles(apps).SequenceEqual(usual) && live.HiddenApps.Length == 0 && Saved(preferencesPath).HiddenApps.Length == 0 && LaunchList(form).Contains(name) &&
                status.Text == String.Format(LauncherForm.LauncherTexts.Shown, LauncherForm.EntryTitle(key)) && SettingsPage.IsOpen(form);
            check(back, "Showing the app puts it back at its usual place in the Launcher and the tray menu's launch list, and is saved, with the Settings page still open" +
                (back ? "" : ": tiles " + String.Join(", ", Tiles(apps)) + ", status \"" + status.Text + "\""));

            // Arranging. The Launcher's own order holds until an app is moved.
            bool usualOrder = !reset.Enabled && hint("AppOrderSetting") == LauncherForm.SettingsTexts.OrderUsual;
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
            bool yours = reset.Enabled && hint("AppOrderSetting") == LauncherForm.SettingsTexts.OrderYours;
            Click(reset); Application.DoEvents();
            check(usualOrder && yours && Tiles(apps).SequenceEqual(usual) && live.AppOrder.Length == 0 && Saved(preferencesPath).AppOrder.Length == 0 && !reset.Enabled &&
                hint("AppOrderSetting") == LauncherForm.SettingsTexts.OrderUsual && status.Text == LauncherForm.LauncherTexts.OrderReset,
                "Reset on the Settings page puts the apps back in their usual order, and is offered only while they are in the user's");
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
    [StructLayout(LayoutKind.Sequential)] struct Area { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct ComboInfo { public int Size; public Area Item, Button; public int ButtonState; public IntPtr Combo, Edit, List; }
    [DllImport("user32.dll")] static extern bool GetComboBoxInfo(IntPtr combo, ref ComboInfo info);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] static extern IntPtr RowArea(IntPtr window, int message, IntPtr row, ref Area area);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref Point point);

    public static void Run(string root, string source, Action<bool, string> check)
    {
        FixtureConfig fixture = AppUpdateTests.Fixture(root, "pack-list", null);
        // Personal packs, at the end of the list, with room above and below: taking one downloads nothing.
        PackLibrary library = new PackLibrary(Path.Combine(fixture.StateDirectory, "packs"));
        string art = Path.Combine(root, "pack-list.png"); using (Bitmap bitmap = new Bitmap(32, 32)) bitmap.Save(art, System.Drawing.Imaging.ImageFormat.Png);
        for (int number = 10; number < 70; number++) library.Save("Mine " + number, new Dictionary<string, string> { { "PhotoCraft", art } }, null, "zz");
        AppUpdateTests.Session(source, fixture, false, async form => {
            form.ShowManager(); ((TabControl)AppUpdateTests.Field(form, "pages")).SelectedIndex = 1; await Task.Delay(100);
            ComboBox picker = (ComboBox)AppUpdateTests.Field(form, "themes"); object hover = picker.GetType().GetField("hover", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(picker);
            Func<object> previewed = () => hover.GetType().GetField("current", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(hover);
            List<string> wrong = new List<string>(); bool goesOn = true;
            // The wheel reaches the list under the pointer, or, as Windows can be set, the box that has the focus.
            foreach (bool toList in new[] { true, false }) foreach (int notch in new[] { -120, 120 }) {
                picker.Focus(); picker.DroppedDown = true; Application.DoEvents();
                ComboInfo info = new ComboInfo { Size = Marshal.SizeOf(typeof(ComboInfo)) }; GetComboBoxInfo(picker.Handle, ref info); IntPtr list = info.List;
                Func<int> current = () => SendMessage(list, 0x0188, IntPtr.Zero, IntPtr.Zero).ToInt32(); // LB_GETCURSEL
                SendMessage(list, 0x0197, new IntPtr(picker.Items.Count - 45), IntPtr.Zero); // LB_SETTOPINDEX
                int row = SendMessage(list, 0x018E, IntPtr.Zero, IntPtr.Zero).ToInt32() + 3; Area area = new Area(); RowArea(list, 0x0198, new IntPtr(row), ref area);
                // Windows takes no notice of a pointer that is where it was when the list was last open.
                Point middle = new Point((area.Left + area.Right) / 2 + (toList ? 0 : 40) + notch / 12, (area.Top + area.Bottom) / 2), screen = middle; ClientToScreen(list, ref screen);
                IntPtr inside = new IntPtr((middle.Y << 16) | middle.X), onScreen = new IntPtr((screen.Y << 16) | (screen.X & 0xFFFF));
                SendMessage(list, 0x0200, IntPtr.Zero, inside); int before = current();
                SendMessage(toList ? list : picker.Handle, 0x020A, new IntPtr(notch << 16), onScreen);
                int under = SendMessage(list, 0x01A9, IntPtr.Zero, inside).ToInt32() & 0xFFFF; // LB_ITEMFROMPOINT
                object there = picker.Items[under]; bool shown = previewed() == there;
                SendMessage(picker.Handle, 0x0100, new IntPtr((int)Keys.Down), IntPtr.Zero); goesOn &= current() == under + 1;
                SendMessage(picker.Handle, 0x0100, new IntPtr((int)Keys.Up), IntPtr.Zero); goesOn &= current() == under;
                SendMessage(picker.Handle, 0x0100, new IntPtr((int)Keys.Enter), IntPtr.Zero);
                await AppUpdateTests.Until(() => !picker.DroppedDown && ((Task)AppUpdateTests.Field(form, "packLoadTask")).IsCompleted && !(bool)AppUpdateTests.Field(form, "busy"), 30);
                if (before != row || under == row || !shown || picker.SelectedItem != there) wrong.Add("pointer on " + row + ", current " + before + ", after the wheel on " + under + ", taken " + picker.SelectedIndex);
            }
            check(wrong.Count == 0, "After the wheel has moved an open pack list under a pointer that rests, Enter takes the row that is there now, whose preview shows (" + String.Join("; ", wrong) + ")");
            check(goesOn, "The arrow keys go on from that row");
            // A pack that Setup downloads arrives while the list is open and the pointer rests on a row.
            picker.Focus(); picker.DroppedDown = true; Application.DoEvents();
            ComboInfo open = new ComboInfo { Size = Marshal.SizeOf(typeof(ComboInfo)) }; GetComboBoxInfo(picker.Handle, ref open);
            SendMessage(open.List, 0x0197, new IntPtr(4), IntPtr.Zero);
            Func<int> top = () => SendMessage(open.List, 0x018E, IntPtr.Zero, IntPtr.Zero).ToInt32(); // LB_GETTOPINDEX
            int first = top(), listed = picker.Items.Count; object chosenNow = picker.SelectedItem;
            var refresh = picker.GetType().GetMethod("RefreshLabels"); refresh.Invoke(picker, null); Application.DoEvents();
            int afterArrival = top(); bool stillOpen = picker.DroppedDown;
            SendMessage(picker.Handle, 0x0100, new IntPtr((int)Keys.Escape), IntPtr.Zero); Application.DoEvents();
            bool filled = !picker.DroppedDown && !(bool)picker.GetType().GetField("labelsWait", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(picker) && picker.Items.Count == listed;
            check(first > 0 && afterArrival == first && stillOpen && filled && picker.SelectedItem == chosenNow, "An open pack list stays where it was scrolled to when a pack arrives, and has the new labels once it closes (" + first + ", " + afterArrival + ", " + stillOpen + ", " + filled + ")");
            // Work takes the keys from the control that has them, and gives them back.
            MethodInfo busy = typeof(LauncherForm).GetMethod("SetBusy", BindingFlags.Instance | BindingFlags.NonPublic);
            Control button = (Control)AppUpdateTests.Field(form, "apply"), link = (Control)AppUpdateTests.Field(form, "appVersion"); form.Activate(); button.Focus();
            bool had = button.Focused; busy.Invoke(form, new object[] { true, "Working..." }); bool nothing = form.ActiveControl == null && !link.Focused;
            busy.Invoke(form, new object[] { false, null }); bool back = button.Focused;
            busy.Invoke(form, new object[] { true, "Working..." }); picker.Focus(); form.ActiveControl = link; busy.Invoke(form, new object[] { false, null }); bool elsewhere = form.ActiveControl == link;
            check(had && nothing && back && elsewhere, "Work takes the keys from a button without giving them to the link beside it, and gives them back unless somebody has gone on (" + had + ", " + nothing + ", " + back + ", " + elsewhere + ")");
            picker.Focus(); picker.DroppedDown = true; Application.DoEvents();
            SendMessage(picker.Handle, 0x0100, new IntPtr((int)Keys.Up), IntPtr.Zero); SendMessage(picker.Handle, 0x0100, new IntPtr((int)Keys.Enter), IntPtr.Zero);
            await AppUpdateTests.Until(() => !picker.DroppedDown && ((Task)AppUpdateTests.Field(form, "packLoadTask")).IsCompleted && !(bool)AppUpdateTests.Field(form, "busy"), 30);
            check(picker.SelectedItem != chosenNow && picker.Focused, "After a pack was chosen with Enter the keys stay on the pack list");
            return false;
        });
    }
}
