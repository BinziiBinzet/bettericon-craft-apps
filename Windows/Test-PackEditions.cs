using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using BetterIcon.Tray;

static partial class PackEditionTests
{
    const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
    static T Field<T>(object obj, string name) { return (T)obj.GetType().GetField(name, Fields).GetValue(obj); }
    static void Check(bool ok, string label) { if (!ok) throw new Exception(label); Console.WriteLine("PASS " + label); }
    static void Wait(Func<bool> ready)
    {
        var elapsed = Stopwatch.StartNew();
        do {
            Application.DoEvents();
            if (ready()) return;
            if (elapsed.Elapsed.TotalMinutes > 3) throw new TimeoutException("Window did not finish loading the pack.");
            Thread.Sleep(8);
        } while (true);
    }
    static void Offline()
    {
        // Only this test process and its own workers inherit these settings.
        Environment.SetEnvironmentVariable("HTTPS_PROXY", "http://127.0.0.1:9");
        Environment.SetEnvironmentVariable("ALL_PROXY", "http://127.0.0.1:9");
        Environment.SetEnvironmentVariable("NO_PROXY", null);
    }
    static ThemeEntry Find(ComboBox combo, string id) { return combo.Items.OfType<ThemeEntry>().Single(t => t.Id == id); }
    // What a list says of a pack while it is open, or closed.
    static string State(ComboBox combo, ThemeEntry pack, bool open = true) { return (string)combo.GetType().GetMethod("ItemState", Fields).Invoke(combo, new object[] { pack, open }); }
    static int Cached(string cache) { return Directory.Exists(cache) ? Directory.GetFiles(cache, ".complete", SearchOption.AllDirectories).Length : 0; }
    // The start reads the catalog and then downloads a chosen pack that is not on the computer.
    static void WaitStarted(LauncherForm form)
    {
        Wait(() => !Field<bool>(form, "busy") && Field<Catalog>(form, "catalog") != null);
        Application.DoEvents();
        Wait(() => !Field<bool>(form, "busy"));
    }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct Info { public int Size; public Rect Item, Button; public int State; public IntPtr Combo, Edit, List; }
    [DllImport("user32.dll")] static extern bool GetComboBoxInfo(IntPtr hwnd, ref Info info);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] static extern IntPtr GetRect(IntPtr hwnd, int msg, IntPtr w, ref Rect r);
    static IntPtr OpenRows(ComboBox combo)
    {
        combo.Focus(); combo.DroppedDown = true;
        var info = new Info { Size = Marshal.SizeOf(typeof(Info)) };
        if (!GetComboBoxInfo(combo.Handle, ref info) || info.List == IntPtr.Zero) throw new Exception("No native list");
        return info.List;
    }
    static IntPtr RowPoint(IntPtr list, int index)
    {
        SendMessage(list, 0x0197, (IntPtr)index, IntPtr.Zero); // LB_SETTOPINDEX
        var rect = new Rect();
        if (GetRect(list, 0x0198, (IntPtr)index, ref rect).ToInt64() == -1) throw new Exception("No native row");
        return (IntPtr)(((rect.Top + rect.Bottom) / 2 << 16) | (rect.Left + 8));
    }
    static void Browse(ComboBox combo, ThemeEntry target, string cache)
    {
        var active = combo.SelectedItem;
        int before = Cached(cache);
        var list = OpenRows(combo);
        foreach (var pack in combo.Items.OfType<ThemeEntry>().Where(t => t.NeedsDownload)) {
            var point = RowPoint(list, combo.Items.IndexOf(pack));
            SendMessage(list, 0x0200, IntPtr.Zero, point); // hover
            SendMessage(combo.Handle, 0x0100, (IntPtr)Keys.Down, IntPtr.Zero);
        }
        combo.DroppedDown = false; combo.SelectedItem = target; Application.DoEvents();
        Check(Object.Equals(active, combo.SelectedItem) && target.NeedsDownload && Cached(cache) == before,
            "Opening, hovering, arrowing across the list, canceling and programmatic selection never download a pack");
    }
    // A row of the Settings page: its line of explanation, and its button.
    static TableLayoutPanel SettingRow(LauncherForm form, string row)
    {
        // The page is built when it is first opened, or here.
        typeof(LauncherForm).GetMethod("EnsureAppSettings", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(form, null);
        return (TableLayoutPanel)form.Controls.Find(row, true).Single();
    }
    static string SettingHint(LauncherForm form, string row) { return SettingRow(form, row).GetControlFromPosition(0, 1).Text; }
    static Button SettingButton(LauncherForm form, string row) { return (Button)SettingRow(form, row).GetControlFromPosition(1, 0); }
    static void Click(Control control) { typeof(Control).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(control, new object[] { EventArgs.Empty }); }
    // seen: the pack was shown before in this window, so its artwork comes from the thumbnail cache at once.
    static void SelectPack(Form form, string id, bool file, bool download, bool fails, bool seen = false)
    {
        var combo = Field<ComboBox>(form, file ? "fileThemes" : "themes");
        var label = Field<Label>(form, "loadingMessage");
        var bar = Field<ProgressBar>(form, "loadingProgress");
        var target = Find(combo, id);
        var changes = new List<string>();
        EventHandler changed = delegate { changes.Add(label.Text); };
        label.TextChanged += changed;
        try {
            IntPtr listWindow = OpenRows(combo);
            int index = combo.Items.IndexOf(target);
            IntPtr point = RowPoint(listWindow, index);
            if (file && target.Name == "Standard") {
                SendMessage(listWindow, 0x0186, (IntPtr)index, IntPtr.Zero); // LB_SETCURSEL
                SendMessage(combo.Handle, 0x0100, (IntPtr)Keys.Enter, IntPtr.Zero);
            } else {
                SendMessage(listWindow, 0x0201, (IntPtr)1, point);
                SendMessage(listWindow, 0x0202, IntPtr.Zero, point);
            }
            string name = target.DisplayName + "...";
            string first = (download ? "Downloading " : "Loading ") + name;
            bool reported = false;
            if (seen) {
                Check(Field<System.Threading.Tasks.Task>(form, "packLoadTask").IsCompleted && changes.Count == 0 && !bar.Visible && combo.SelectedItem == target,
                    (file ? "File" : "App") + " picker shows " + target.DisplayName + ", seen before, at once and without loading");
                var shown = Field<ListView>(form, file ? "filePreview" : "packPreview");
                Check(shown.Items.Count > 0 && !target.NeedsDownload, "The selected artwork is ready");
                return;
            }
            Check(changes.FirstOrDefault() == first && bar.Visible && bar.MarqueeAnimationSpeed > 0 && bar.AccessibleName == first,
                (file ? "File" : "App") + " picker immediately shows " + first);
            // A failed download is told on the status line. A window would keep the load from finishing, so one is closed.
            using (var dismiss = new System.Windows.Forms.Timer { Interval = 20 }) {
                dismiss.Tick += delegate {
                    foreach (Form dialog in form.OwnedForms) if (dialog.Visible && dialog.Text == "BetterIcon") { reported = true; dialog.DialogResult = DialogResult.OK; dialog.Close(); }
                };
                dismiss.Start();
                var work = Field<System.Threading.Tasks.Task>(form, "packLoadTask");
                Wait(() => work.IsCompleted);
                work.GetAwaiter().GetResult();
            }
            var expected = download && !fails ? new[] { first, "Loading " + name } : new[] { first };
            Check(changes.SequenceEqual(expected) && !bar.Visible && bar.MarqueeAnimationSpeed == 0,
                "Bottom bar shows the actual phases in order and stops: " + String.Join(" then ", changes) +
                " (visible=" + bar.Visible + ", speed=" + bar.MarqueeAnimationSpeed + ")");
            if (fails) {
                Check(!reported && combo.SelectedItem != target && Field<Label>(form, "status").Text.Length > 0 && State(combo, target) == "Download", "Failed fetch returns to the previous pack and is told on the status line alone, and the list still says Download");
            } else {
                var list = Field<ListView>(form, file ? "filePreview" : "packPreview");
                Check(!reported && list.Items.Count > 0 && !target.NeedsDownload, "The selected artwork is ready");
            }
        } finally { label.TextChanged -= changed; }
    }
    [STAThread]
    static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Control.CheckForIllegalCrossThreadCalls = true;
        int result = 0;
        using (var context = new ApplicationContext()) {
            EventHandler run = null;
            run = delegate {
                Application.Idle -= run;
                try { Run(args); } catch (Exception error) { Console.Error.WriteLine(error); result = 1; }
                finally { context.ExitThread(); }
            };
            Application.Idle += run; Application.Run(context);
        }
        return result;
    }
    static void Run(string[] args)
    {
        var state = Path.Combine(args[1], "state");
        Directory.CreateDirectory(state);
        var prefs = Path.Combine(state, "tray-preferences.json");
        var json = new JavaScriptSerializer();
        const string flat = "Craft-Icons-VimiummuimiV/Modern Flat";
        File.WriteAllText(prefs, json.Serialize(new Preferences { Theme = flat + " - Bolt - Knob", FileTheme = flat + " - Spark - Sliders", Hotkey = new HotkeySettings { Enabled = false } }));
        var fixture = new FixtureConfig { StateDirectory = state, ShortcutDirectory = new[] { args[1] }, KeepOpenForAutomation = true };
        bool lean = File.Exists(Path.Combine(args[0], "OnDemand.tsv"));
        if (args.Length > 2 && args[2] == "refresh") {
            // These checks are about pack metadata. Without a chosen app pack nothing is downloaded at the start.
            File.WriteAllText(prefs, json.Serialize(new Preferences { FileTheme = flat + " - Spark - Sliders", Hotkey = new HotkeySettings { Enabled = false } }));
            CheckRefresh(args[0], state, fixture); return;
        }
        CheckCurrentPackUpdate();
        if (lean) { CheckChosenPacksKept(args[0], args[1]); CheckChosenPackNotApplied(args[0], args[1]); CheckGainedFileArtwork(args[0], args[1]); CheckLeftoverCopies(args[0], args[1]); }
        if (!lean) Offline();
        // second draws documents only. mixed carries app icons and file type artwork.
        const string first = "Craft-Icons-circleb/Root", second = "Craft-Icons-Komplett/Standard", third = "Craft-Icons-Zach/Ink", mixed = "Craft-Icons-Mike22/CraftApps AIO November - Dark";
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (var stop = new EventWaitHandle(false, EventResetMode.AutoReset)) {
            for (int pass = 0; pass < 2; pass++) using (var form = new LauncherForm(args[0], fixture, true, show, stop)) {
                form.Start();
                form.ShowManager();
                WaitStarted(form);
                Field<TabControl>(form, "pages").SelectedIndex = 1;
                var combo = Field<ComboBox>(form, "themes");
                var fileCombo = Field<ComboBox>(form, "fileThemes");
                if (pass == 1) {
                    HoverPack(combo, Find(combo, third), state, args[0], lean);
                    Check(((ThemeEntry)combo.SelectedItem).Id == first && fileCombo.SelectedItem == Find(fileCombo, second) && !Find(combo, mixed).NeedsDownload, "Restart offline remembers the app pack and the downloaded file pack");
                    SelectPack(form, mixed, false, false, false);
                    Check(json.Deserialize<Preferences>(File.ReadAllText(prefs)).FileTheme == second, "App pack switches preserve the file pack preference");
                    typeof(LauncherForm).GetMethod("ExitLauncher", Fields).Invoke(form, null);
                    continue;
                }
                var packs = combo.Items.OfType<ThemeEntry>().Where(t => !t.IsDefault).ToArray();
                // The saved choice is an earlier name of Modern Flat. The download edition fetches that one pack again.
                Check(packs.Length == 101 && packs.Sum(t => t.IconCount) == 1403 && packs.All(t => t.NeedsDownload == (lean && t.Id != flat)), "First launch lists all 101 app packs and 1403 icons with the correct availability (" + packs.Length + " packs, " + packs.Sum(t => t.IconCount) + " icons)");
                ThemeEntry[] incomplete = packs.Where(t => !t.NeedsDownload && t.Icons.Length != t.IconCount).ToArray();
                Check(incomplete.Length == 0, "Every pack already on this computer holds an icon for each app it lists" + (incomplete.Length == 0 ? "" : ": " + String.Join(", ", incomplete.Select(t => t.Id + " " + t.Icons.Length + "/" + t.IconCount))));
                var filePacks = fileCombo.Items.OfType<ThemeEntry>().ToArray();
                // Komplett's five and Mike22's three packs (14 file icons each), OmegaDarling's nine packs with 104 each, and 22
                // each for Skewd and DomiSkew.
                Check(fileCombo.SelectedIndex == 0 && filePacks.Length == 19 && filePacks.Sum(t => t.FileIconCount) == 1092 && filePacks.All(t => t.HasFileIcons && t.NeedsDownload == lean) && !packs.Any(t => t.Pack == "Craft-Icons-Komplett")
                    && filePacks.All(t => State(fileCombo, t) == (lean ? "Download" : "")),
                    "First launch lists the nineteen file type packs separately, starting from the original file icons" +
                    (filePacks.Length == 19 ? "" : ": " + filePacks.Length + " packs, " + filePacks.Sum(t => t.FileIconCount) + " file icons"));
                Check(packs.Single(t => t.Author == "VimiummuimiV").Id == flat && Find(combo, flat).IconCount == 13, "Modern Flat has one entry with all 13 app icons");
                var restored = json.Deserialize<Preferences>(File.ReadAllText(prefs));
                Check(((ThemeEntry)combo.SelectedItem).Id == flat && restored.Theme == flat && restored.FileTheme == flat && Field<string>(form, "wantedThemeId") == null,
                    "Saved variant selections resolve to Modern Flat, and the chosen app pack is shown again");
                var cache = Path.Combine(state, "downloads");
                int chosen = lean ? 1 : 0;
                Check(Cached(cache) == chosen, "Listing the catalog downloads nothing but the pack that was chosen before");
                Check(packs.All(t => State(combo, t) == (t.Id == flat ? "In use" : lean ? "Download" : "")), "The list says of each pack whether it is still to be downloaded, and which one is in use");
                if (lean) Browse(combo, Find(combo, third), cache);
                Check(!Directory.Exists(Path.Combine(state, "pack-previews")), "Opening and quickly browsing the catalog fetched no previews");
                HoverPack(combo, Find(combo, third), state, args[0], lean, true);
                HoverPack(combo, Find(combo, flat), state, args[0], lean);
                HoverRaces(form, Find(combo, third), Find(fileCombo, second), state, args[0], lean);
                PersonalHover(form, state);
                HoverCredits(form);
                Check(Cached(cache) == chosen, "Hover previews download no pack");
                SelectPack(form, first, false, lean, false);
                Check(State(combo, Find(combo, first)) == (lean ? "Downloaded" : ""), "The clicked pack shows its local status in the list");
                string fileStrip = HoverPack(fileCombo, Find(fileCombo, mixed), state, args[0], lean, false, mixed + "/FileTypes");
                Check(fileStrip != null && fileStrip != HoverPack(combo, Find(combo, mixed), state, args[0], lean),
                    "The file type list previews a pack's file artwork, not its app icons");
                SelectPack(form, mixed, true, lean, false);
                Check(State(combo, Find(combo, mixed)) == (lean ? "Downloaded" : "") && !Find(combo, mixed).NeedsDownload, "Choosing a file pack updates its availability in the app pack list too");
                SelectPack(form, second, true, lean, false);
                Check(State(fileCombo, Find(fileCombo, second)) == (lean ? "Downloaded" : ""), "A document pack shows its own availability once chosen");
                Offline();
                SelectPack(form, mixed, true, false, false, true);
                if (lean) SelectPack(form, "Craft-Icons-Komplett/Dunkel", true, true, true);
                SelectPack(form, second, true, false, false, true);
                Check(Field<ListView>(form, "filePreview").Items.Cast<ListViewItem>().Any(row => row.Text == "PhotoCraft") && Field<ListView>(form, "filePreview").Visible, "File picker previews PhotoCraft document artwork");
                var saved = json.Deserialize<Preferences>(File.ReadAllText(prefs));
                Check(saved.Theme == first && saved.FileTheme == second, "Successful app and file choices are persisted independently");
                if (lean) {
                    Check(Cached(cache) == 4 &&
                          Directory.GetDirectories(cache, ".loading-*", SearchOption.AllDirectories).Length == 0,
                          "Only chosen packs were cached and a failed download published no partial files");
                } else Check(!Directory.Exists(cache), "The bundled edition loads both pack types entirely offline");
                typeof(LauncherForm).GetMethod("ExitLauncher", Fields).Invoke(form, null);
            }
        }
    }
    // A build that carried every pack kept them beside the app. After an upgrade a chosen pack is saved but not on the computer.
    static void CheckChosenPacksKept(string windows, string root)
    {
        const string app = "Craft-Icons-Zach/Ink", file = "Craft-Icons-Komplett/Dunkel";
        string state = Path.Combine(root, "chosen-state"), prefs = Path.Combine(state, "tray-preferences.json"), cache = Path.Combine(state, "downloads");
        Directory.CreateDirectory(state);
        var json = new JavaScriptSerializer();
        File.WriteAllText(prefs, json.Serialize(new Preferences { Theme = app, FileTheme = file, Hotkey = new HotkeySettings { Enabled = false } }));
        var fixture = new FixtureConfig { StateDirectory = state, ShortcutDirectory = new[] { root }, KeepOpenForAutomation = true };
        string[] proxyNames = { "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY" };
        var proxies = proxyNames.ToDictionary(name => name, Environment.GetEnvironmentVariable);
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (var stop = new EventWaitHandle(false, EventResetMode.AutoReset)) {
            try {
                Offline();
                using (var form = new LauncherForm(windows, fixture, true, show, stop)) {
                    form.Start();
                    WaitStarted(form);
                    var saved = json.Deserialize<Preferences>(File.ReadAllText(prefs));
                    Check(((ThemeEntry)Field<ComboBox>(form, "themes").SelectedItem).IsDefault && Field<ComboBox>(form, "fileThemes").SelectedIndex == 0 &&
                          saved.Theme == app && saved.FileTheme == file && Cached(cache) == 0,
                          "A chosen pack that cannot be downloaded stays the saved choice");
                    Check(!form.Visible && !form.OwnedForms.Any(dialog => dialog.Visible) && Field<Label>(form, "status").Text.Contains("try again"),
                          "The failed download is noted in the status line without opening the window or a dialog");
                    typeof(LauncherForm).GetMethod("ExitLauncher", Fields).Invoke(form, null);
                }
            } finally {
                foreach (var proxy in proxies) Environment.SetEnvironmentVariable(proxy.Key, proxy.Value);
            }
            using (var form = new LauncherForm(windows, fixture, true, show, stop)) {
                form.Start();
                WaitStarted(form);
                var combo = Field<ComboBox>(form, "themes");
                var fileCombo = Field<ComboBox>(form, "fileThemes");
                var saved = json.Deserialize<Preferences>(File.ReadAllText(prefs));
                Check(((ThemeEntry)combo.SelectedItem).Id == app && fileCombo.SelectedItem == Find(fileCombo, file) && saved.Theme == app && saved.FileTheme == file,
                      "The next start downloads the chosen packs again and shows them in both lists");
                Check(Cached(cache) == 2 && !Find(combo, app).NeedsDownload && !Find(fileCombo, file).NeedsDownload && !form.Visible &&
                      Field<ListView>(form, "packPreview").Items.Count > 0 && Field<ListView>(form, "filePreview").Items.Count > 0,
                      "Only the two chosen packs were downloaded, and their artwork is ready");
                typeof(LauncherForm).GetMethod("ExitLauncher", Fields).Invoke(form, null);
            }
        }
    }
    // A new installation has applied nothing. A pack that is only chosen never becomes the Launcher's pack at the next start.
    static void CheckChosenPackNotApplied(string windows, string root)
    {
        const string pack = "Craft-Icons-Zach/Ink";
        string state = Path.Combine(root, "browsed-state"), prefs = Path.Combine(state, "tray-preferences.json");
        Directory.CreateDirectory(state);
        var json = new JavaScriptSerializer();
        File.WriteAllText(prefs, json.Serialize(new Preferences { Hotkey = new HotkeySettings { Enabled = false } }));
        var fixture = new FixtureConfig { StateDirectory = state, ShortcutDirectory = new[] { root }, KeepOpenForAutomation = true };
        var applied = typeof(LauncherForm).GetMethod("AppliedTheme", Fields);
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (var stop = new EventWaitHandle(false, EventResetMode.AutoReset))
        for (int pass = 0; pass < 2; pass++) using (var form = new LauncherForm(windows, fixture, true, show, stop)) {
            form.Start();
            form.ShowManager();
            WaitStarted(form);
            Field<TabControl>(form, "pages").SelectedIndex = 1;
            if (pass == 0) SelectPack(form, pack, false, true, false);
            var saved = json.Deserialize<Preferences>(File.ReadAllText(prefs));
            Check(saved.Theme == pack && saved.AppliedTheme == "" && applied.Invoke(form, null) == null &&
                  ((ThemeEntry)Field<ComboBox>(form, "themes").SelectedItem).Id == pack,
                  pass == 0 ? "Choosing a pack on a new installation applies nothing"
                            : "After a restart the Launcher still shows no pack that was only chosen");
            typeof(LauncherForm).GetMethod("ExitLauncher", Fields).Invoke(form, null);
        }
    }
    // A pack that was downloaded before it gained file artwork is still offered as a file type pack.
    static void CheckGainedFileArtwork(string windows, string root)
    {
        const string pack = "Craft-Icons-Mike22/CraftApps AIO November - Dark";
        string older = Path.Combine(root, "older", "Windows"), state = Path.Combine(root, "gained-state");
        Directory.CreateDirectory(state);
        Directory.CreateDirectory(older);
        foreach (string folder in Directory.GetDirectories(windows, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(older, folder.Substring(windows.Length + 1)));
        foreach (string source in Directory.GetFiles(windows, "*", SearchOption.AllDirectories)) File.Copy(source, Path.Combine(older, source.Substring(windows.Length + 1)));
        // The earlier pack list has this pack's app icons and none of its file artwork.
        string seed = Path.Combine(older, "OnDemand.tsv");
        string[] rows = File.ReadAllLines(seed);
        string[] kept = rows.Where(row => !row.Contains("\t" + pack + "/FileTypes/")).ToArray();
        Check(rows.Length - kept.Length == 14, "The earlier pack list leaves out the pack's 14 file type icons");
        File.WriteAllLines(seed, kept);
        var json = new JavaScriptSerializer();
        File.WriteAllText(Path.Combine(state, "tray-preferences.json"), json.Serialize(new Preferences { Hotkey = new HotkeySettings { Enabled = false } }));
        var fixture = new FixtureConfig { StateDirectory = state, ShortcutDirectory = new[] { root }, KeepOpenForAutomation = true };
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (var stop = new EventWaitHandle(false, EventResetMode.AutoReset)) {
            using (var form = new LauncherForm(older, fixture, true, show, stop)) {
                form.Start(); form.ShowManager();
                WaitStarted(form);
                Field<TabControl>(form, "pages").SelectedIndex = 1;
                Check(!Field<ComboBox>(form, "fileThemes").Items.OfType<ThemeEntry>().Any(t => t.Id == pack), "With the earlier pack list the pack is an app icon pack only");
                SelectPack(form, pack, false, true, false);
                typeof(LauncherForm).GetMethod("ExitLauncher", Fields).Invoke(form, null);
            }
            using (var form = new LauncherForm(windows, fixture, true, show, stop)) {
                form.Start(); form.ShowManager();
                WaitStarted(form);
                Field<TabControl>(form, "pages").SelectedIndex = 1;
                var combo = Field<ComboBox>(form, "themes");
                var fileCombo = Field<ComboBox>(form, "fileThemes");
                ThemeEntry local = Find(combo, pack);
                Check(((ThemeEntry)combo.SelectedItem).Id == pack && local.UpdateAvailable && !local.HasFileIcons && local.PublishedFileIconCount == 14,
                      "The copy on the computer has no file artwork, and its update brings 14 file type icons");
                Check(fileCombo.Items.OfType<ThemeEntry>().Count(t => t.Id == pack) == 1 && State(fileCombo, Find(fileCombo, pack)) == "Update available" && fileCombo.SelectedIndex == 0,
                      "The file type list offers the pack before its update is downloaded");
                SelectPack(form, pack, true, true, false);
                var saved = json.Deserialize<Preferences>(File.ReadAllText(Path.Combine(state, "tray-preferences.json")));
                Check(local.HasFileIcons && !local.UpdateAvailable && saved.FileTheme == pack && fileCombo.SelectedItem == Find(fileCombo, pack) &&
                      State(combo, Find(combo, pack)) == "Downloaded",
                      "Choosing it there downloads the update and selects its file artwork");
                // The update removes the copy it replaces. The app pack grid was drawn from that copy before the update,
                // which came through the file type list: it must draw from the new copy now, as a larger icon size reads
                // the files again.
                string[] copies = Directory.GetDirectories(Path.Combine(state, "downloads"));
                string[] drawn = ((System.Collections.IEnumerable)typeof(LauncherForm).GetField("packSources", Fields).GetValue(form)).Cast<object>()
                    .Select(source => (string)source.GetType().GetField("Path").GetValue(source)).ToArray();
                Check(copies.Length == 1 && Cached(Path.Combine(state, "downloads")) == 1 && drawn.Length > 0 && drawn.All(File.Exists) &&
                      drawn.All(file => file.StartsWith(copies[0] + "\\", StringComparison.OrdinalIgnoreCase)),
                      "The update leaves one copy of the pack on disk, and the app pack grid draws from it");
                typeof(LauncherForm).GetMethod("ExitLauncher", Fields).Invoke(form, null);
            }
        }
    }
    // After start, in the background, BetterIcon removes the copy of a downloaded pack that an update left on disk before
    // updates removed it themselves. It runs on the state CheckGainedFileArtwork left: one pack, downloaded and up to date.
    static void CheckLeftoverCopies(string windows, string root)
    {
        const string pack = "Craft-Icons-Mike22/CraftApps AIO November - Dark";
        string state = Path.Combine(root, "gained-state"), downloads = Path.Combine(state, "downloads");
        string current = Directory.GetDirectories(downloads).Single();
        // As the earlier update left it: the same pack under another signature, with its lock file.
        string leftover = Path.Combine(downloads, new string('a', 64)), copy = Path.Combine(leftover, pack.Replace('/', '\\'));
        foreach (string source in Directory.GetFiles(Path.Combine(current, pack.Replace('/', '\\')), "*", SearchOption.AllDirectories)) {
            string target = Path.Combine(leftover, source.Substring(current.Length + 1));
            Directory.CreateDirectory(Path.GetDirectoryName(target)); File.Copy(source, target);
        }
        File.WriteAllText(copy + ".lock", "");
        // The timer is far off, so this check decides when BetterIcon asks.
        var fixture = new FixtureConfig { StateDirectory = state, ShortcutDirectory = new[] { root }, KeepOpenForAutomation = true, PackSweepDelay = 3600000 };
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (var stop = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (var form = new LauncherForm(windows, fixture, true, show, stop)) {
            form.Start(); form.ShowManager();
            WaitStarted(form);
            var timer = Field<System.Windows.Forms.Timer>(form, "packSweepTimer");
            Func<System.Threading.Tasks.Task> ask = () => (System.Threading.Tasks.Task)typeof(LauncherForm).GetMethod("SweepPacks", Fields).Invoke(form, null);
            FieldInfo busy = typeof(LauncherForm).GetField("busy", Fields);
            // While BetterIcon is busy, as during an Apply or a download, nothing is asked: the timer comes back to it.
            busy.SetValue(form, true);
            System.Threading.Tasks.Task held = ask();
            Wait(() => held.IsCompleted);
            busy.SetValue(form, false);
            Check(timer != null && timer.Enabled && timer.Interval == 3600000 && Field<int>(form, "packSweeps") == 0 && Directory.Exists(copy) &&
                  Field<System.Windows.Forms.Timer>(form, "packSweepTimer") == timer,
                  "After start a timer waits to remove leftover copies of downloaded packs, and while BetterIcon is busy it asks for nothing");
            System.Threading.Tasks.Task asked = ask();
            // The worker runs in its own process: the window answers while it does.
            bool background = !asked.IsCompleted;
            Wait(() => asked.IsCompleted);
            System.Threading.Tasks.Task again = ask();
            Wait(() => again.IsCompleted);
            ThemeEntry local = Find(Field<ComboBox>(form, "themes"), pack);
            Check(background && !Directory.Exists(leftover) && Directory.GetDirectories(downloads).Single() == current && Cached(downloads) == 1 &&
                  local.Downloaded && !local.NeedsDownload && !local.UpdateAvailable && local.Icons.Length > 0 && local.Icons.All(icon => File.Exists(icon.Path)) &&
                  Field<int>(form, "packSweeps") == 1 && Field<System.Windows.Forms.Timer>(form, "packSweepTimer") == null,
                  "Asked once, in the background, the worker removes the leftover copy, and the pack and its artwork stay as they are");
            // A download waits for that worker. Here its request stays unanswered for longer than a download takes.
            FieldInfo sweep = typeof(LauncherForm).GetField("packSweep", Fields);
            bool waited = false, went = false;
            if (sweep != null) {
                var pending = new System.Threading.Tasks.TaskCompletionSource<WorkerReply>();
                sweep.SetValue(form, pending.Task);
                var download = (System.Threading.Tasks.Task)typeof(LauncherForm).GetMethod("DownloadTheme", Fields).Invoke(form, new object[] { local, null });
                var unanswered = Stopwatch.StartNew();
                while (unanswered.Elapsed.TotalSeconds < 15 && !download.IsCompleted) { Application.DoEvents(); Thread.Sleep(8); }
                waited = !download.IsCompleted;
                sweep.SetValue(form, null); pending.SetResult(new WorkerReply());
                Wait(() => download.IsCompleted);
                went = download.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && local.Downloaded && local.Icons.Length > 0 && local.Icons.All(icon => File.Exists(icon.Path));
            }
            Check(waited && went, "A download asks its worker only once the worker that removes leftover copies has ended");
            typeof(LauncherForm).GetMethod("ExitLauncher", Fields).Invoke(form, null);
        }
    }
    static void CheckCurrentPackUpdate()
    {
        var type = typeof(LauncherForm).Assembly.GetType("BetterIcon.Tray.PackPicker", true);
        using (var host = new Form())
        using (var picker = (ComboBox)Activator.CreateInstance(type, true)) {
            picker.DropDownStyle = ComboBoxStyle.DropDownList; host.Controls.Add(picker);
            var current = new ThemeEntry { Name = "First" };
            var update = new ThemeEntry { Name = "Second", UpdateAvailable = true };
            picker.Items.AddRange(new[] { current, update }); host.Show(); picker.SelectedItem = current;
            int choices = 0;
            type.GetEvent("PackChosen").AddEventHandler(picker, new EventHandler(delegate { choices++; }));
            picker.SelectedItem = update;
            Check(choices == 0 && picker.SelectedItem == update, "Restoring the current pack leaves its available update pending");
            var list = OpenRows(picker);
            IntPtr point = RowPoint(list, 1);
            SendMessage(list, 0x0201, (IntPtr)1, point); SendMessage(list, 0x0202, IntPtr.Zero, point);
            Check(choices == 1, "Clicking an already-selected row can download its update");
            list = OpenRows(picker); SendMessage(list, 0x0186, (IntPtr)1, IntPtr.Zero);
            SendMessage(picker.Handle, 0x0100, (IntPtr)Keys.Enter, IntPtr.Zero);
            Check(choices == 2, "Enter also accepts an update to the current pack");
            type.GetMethod("ChooseItem").Invoke(picker, new object[] { update });
            Check(choices == 3, "The tray selection can update the currently selected pack");
        }
    }
    static void CheckRefresh(string windows, string state, FixtureConfig fixture)
    {
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (var stop = new EventWaitHandle(false, EventResetMode.AutoReset))
        for (int pass = 0; pass < 2; pass++) using (var form = new LauncherForm(windows, fixture, true, show, stop)) {
            form.Start(); form.ShowManager();
            Wait(() => !Field<bool>(form, "busy") && Field<Catalog>(form, "catalog") != null);
            Field<TabControl>(form, "pages").SelectedIndex = 1;
            var tray = Field<NotifyIcon>(form, "tray").ContextMenuStrip;
            var combo = Field<ComboBox>(form, "themes");
            const string refreshLabel = "Refresh available icon packs";
            // Look now on the Settings page, which asks for the packs once it has read the installed apps.
            Func<Button> command = () => SettingButton(form, "LookAgainSetting");
            const string id = "Craft-Icons-Cryogenn/ArtCraft iconPackage - Dark";
            string snapshot = Path.Combine(state, "pack-catalog", "latest.tsv");
            int before = combo.Items.OfType<ThemeEntry>().Count(t => !t.IsDefault);
            // The settings, without the packs that count as new: a refresh may bring some.
            Func<string> settings = () => {
                var fields = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(state, "tray-preferences.json")));
                fields.Remove("FreshPacks"); fields.Remove("KnownPacks"); return new JavaScriptSerializer().Serialize(fields);
            };
            string prefs = settings();
            if (pass == 1) {
                // The app list holds the app packs. The packs with file type artwork only are in the other list.
                Check(before >= 39 && Find(combo, id) != null, "The refreshed list survives an offline restart");
                byte[] saved = File.ReadAllBytes(snapshot);
                Click(command());
                Wait(() => !Field<bool>(form, "busy") && Field<Label>(form, "status").Text.Contains("Couldn't look for icon packs"));
                Check(command().Enabled && saved.SequenceEqual(File.ReadAllBytes(snapshot)) &&
                    combo.Items.OfType<ThemeEntry>().Count(t => !t.IsDefault) == before, "An offline retry reports failure and retains the complete last-known list");
            } else {
                Check(!File.Exists(snapshot), "Launching and opening the tray menu use the installer catalog offline");
                Check(command().Enabled && command().Text == "Look now" && !tray.Items.OfType<ToolStripMenuItem>().Any(i => i.Text == refreshLabel),
                    "The Settings page offers to look for new apps and packs, and the tray menu no longer does");
                Click(command());
                Check(Field<bool>(form, "busy") && !combo.Enabled && !command().Enabled, "Look now and the pack list are disabled while the status bar is checking");
                Wait(() => !Field<bool>(form, "busy"));
                int after = combo.Items.OfType<ThemeEntry>().Count(t => !t.IsDefault);
                Check(command().Enabled && combo.Enabled && File.Exists(snapshot) && after >= 27 && after >= before && Find(combo, id) != null,
                    "The button reads the public catalog, refreshes the app dropdown (" + before + " to " + after + ") and is ready to use again. " + Field<Label>(form, "status").Text);
                ThemeEntry[] published = Field<ThemeEntry[]>(form, "bundledThemes");
                Check(published.Count(t => t.Expanded) >= 13 && !combo.Items.OfType<ThemeEntry>().Any(t => t.Expanded) && SettingHint(form, "LookAgainSetting").Contains(" and " + published.Count(t => !t.Expanded) + " packs. "),
                    "The Settings page counts the refreshed list, without the expanded packs that are not in it: " + SettingHint(form, "LookAgainSetting"));
                var fileCombo = Field<ComboBox>(form, "fileThemes");
                Check(fileCombo.Items.OfType<ThemeEntry>().Count(t => t.Pack == "Craft-Icons-Komplett") == 5 && fileCombo.Items.OfType<ThemeEntry>().All(t => t.HasFileIcons), "The file type dropdown lists the refreshed file type packs");
                Check(!Directory.Exists(Path.Combine(state, "downloads")) && !Directory.Exists(Path.Combine(state, "pack-previews")), "Refreshing requests metadata without downloading packs or WebP artwork");
                Check(prefs == settings(), "Refreshing preserves the app and file pack preferences");
                string newPackLabel = State(combo, Find(combo, id), false);
                string updatedPackLabel = State(fileCombo, Find(fileCombo, "Craft-Icons-Komplett/Standard"), false);
                typeof(LauncherForm).GetMethod("ExitLauncher", Fields).Invoke(form, null);
                CheckNewsTaken(windows, state, fixture, snapshot, newPackLabel, updatedPackLabel);
                Offline();
                continue;
            }
            typeof(LauncherForm).GetMethod("ExitLauncher", Fields).Invoke(form, null);
        }
    }

    static bool Marked(ComboBox list) { return (bool)list.GetType().GetProperty("Marked", Fields).GetValue(list, null); }

    static void RunBackgroundPackCheck(LauncherForm form)
    {
        var check = (System.Threading.Tasks.Task)typeof(LauncherForm).GetMethod("CheckForPackUpdates", Fields).Invoke(form, null);
        Check(!Field<bool>(form, "busy"), "The background pack check leaves the rest of BetterIcon available");
        Wait(() => check.IsCompleted);
        check.GetAwaiter().GetResult();
    }

    // The list kept here is an older one: it lacks a pack, and another pack has earlier artwork in it. The check at the start
    // takes in the published list by itself.
    static void CheckNewsTaken(string windows, string state, FixtureConfig fixture, string snapshot, string omittedLabel, string changedLabel)
    {
        const string omitted = "Craft-Icons-Cryogenn/ArtCraft iconPackage - Dark";
        const string changed = "Craft-Icons-Komplett/Standard";
        var lines = File.ReadAllLines(snapshot);
        var header = lines[0].Split('\t');
        header[0] = new string('0', 40);
        var assets = lines.Skip(1).Select(line => line.Split('\t')).ToArray();
        var oldAsset = assets.First(row => row[2].StartsWith(changed + "/", StringComparison.Ordinal));
        oldAsset[0] = new string('0', 40);
        File.WriteAllLines(snapshot, new[] { String.Join("\t", header) }.Concat(assets
            .Where(row => !row[2].StartsWith(omitted + "/", StringComparison.Ordinal))
            .Select(row => String.Join("\t", row))));

        byte[] staleSnapshot = File.ReadAllBytes(snapshot);
        string preferences = Path.Combine(state, "tray-preferences.json");
        Func<Preferences> savedNow = () => new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(preferences));
        // The user hasn't seen that pack yet, and saw the other one without an update.
        Preferences savedBefore = savedNow(); savedBefore.KnownPacks.Remove(omitted); savedBefore.KnownPacks[changed] = false;
        File.WriteAllText(preferences, new JavaScriptSerializer().Serialize(savedBefore));
        var automatic = new FixtureConfig {
            StateDirectory = state, ShortcutDirectory = fixture.ShortcutDirectory,
            KeepOpenForAutomation = true, AutomaticPackChecks = true
        };
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (var stop = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (var form = new LauncherForm(windows, automatic, true, show, stop)) {
            form.Start();
            Wait(() => !Field<bool>(form, "busy") && Field<Catalog>(form, "catalog") != null);
            var combo = Field<ComboBox>(form, "themes");
            var fileCombo = Field<ComboBox>(form, "fileThemes");
            string selected = ((ThemeEntry)combo.SelectedItem).Id, selectedFile = Convert.ToString(fileCombo.SelectedItem);
            var status = Field<Label>(form, "status");
            string initialStatus = status.Text;
            bool lacking = !combo.Items.OfType<ThemeEntry>().Any(t => t.Id == omitted);
            Wait(() => Field<bool>(form, "busy") || combo.Items.OfType<ThemeEntry>().Any(t => t.Id == omitted));
            Check(lacking && !form.Visible && !Field<bool>(form, "busy") && status.Text == initialStatus &&
                  ((ThemeEntry)combo.SelectedItem).Id == selected && Convert.ToString(fileCombo.SelectedItem) == selectedFile,
                  "The hidden launcher quietly takes in the published list at startup, and the chosen packs stay chosen");
            Preferences savedAfter = savedNow();
            Check(!staleSnapshot.SequenceEqual(File.ReadAllBytes(snapshot)) && savedAfter.Theme == savedBefore.Theme && savedAfter.FileTheme == savedBefore.FileTheme &&
                  !Directory.Exists(Path.Combine(state, "downloads")) && !Directory.Exists(Path.Combine(state, "pack-previews")),
                  "Taking it in only reads metadata, and leaves the saved choices and the artwork caches as they are");
            // A pack that is not on this PC has no update to tell of: it comes with its latest artwork.
            Check(savedAfter.FreshPacks.SequenceEqual(new[] { omitted }) && Marked(combo) && !Marked(fileCombo),
                  "The new pack is remembered as new, and the list it is in has the dot (" + String.Join(", ", savedAfter.FreshPacks) + ")");

            string[] proxyNames = { "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY" };
            var proxies = proxyNames.ToDictionary(name => name, Environment.GetEnvironmentVariable);
            try {
                Offline();
                RunBackgroundPackCheck(form);
                Check(Marked(combo) && Find(combo, omitted) != null && status.Text == initialStatus && !form.Visible,
                      "An offline background check keeps the lists and the dot, and leaves the launcher hidden");
            } finally {
                foreach (var proxy in proxies) Environment.SetEnvironmentVariable(proxy.Key, proxy.Value);
            }

            form.ShowManager();
            Field<TabControl>(form, "pages").SelectedIndex = 1;
            combo.Focus();
            Application.DoEvents();
            Check((combo.AccessibleDescription ?? "").Contains("New or updated packs are in the list."), "The list says to screen readers that it has something new");
            OpenRows(combo); Application.DoEvents();
            Check(!Marked(combo) && savedNow().FreshPacks.Length == 0 && !(combo.AccessibleDescription ?? "").Contains("New or updated"), "Opening the list takes the dot away");
            combo.DroppedDown = false; Application.DoEvents();
            Check(State(combo, Find(combo, omitted), false) == omittedLabel && State(fileCombo, Find(fileCombo, changed), false) == changedLabel &&
                  !Directory.Exists(Path.Combine(state, "downloads")) && !Directory.Exists(Path.Combine(state, "pack-previews")),
                  "The packs are as a refresh by hand lists them, and artwork downloads are left to the user");
            typeof(LauncherForm).GetMethod("ExitLauncher", Fields).Invoke(form, null);
        }
    }
}
