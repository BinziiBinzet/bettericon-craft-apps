// What goes on beside the window: icons chosen on the Launcher show at once and get onto their shortcuts in their turn, and Look now
// looks while everything else goes on. Where a check has to look at what waits, the queue is held at its first step: nobody can save a
// pack while the lock of the pack library is taken. The shortcuts open only a probe.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using BetterIcon.Tray;
using BetterIcon.Windows;

static class QueueTests
{
    const string One = "Changing the icon of {0}...", More = "Changing the icon of {0}, then {1} more...", Many = "{0} apps now have the icons you chose.";
    static object Field(LauncherForm form, string name) { return AppUpdateTests.Field(form, name); }
    static object Call(LauncherForm form, string name, params object[] arguments) { return AppUpdateTests.Call(form, name, arguments); }
    static bool Is(LauncherForm form, string name) { return (bool)Field(form, name); }
    static string Status(LauncherForm form) { return ((Label)Field(form, "status")).Text; }
    static string Foot(LauncherForm form) { return ((LinkLabel)Field(form, "launcherShortcut")).Text; }
    static LauncherTile Tile(LauncherForm form, string name) { return ((ListView)Field(form, "apps")).Items.Cast<LauncherTile>().FirstOrDefault(tile => tile.Text == name); }
    static ComboBox Packs(LauncherForm form) { return (ComboBox)Field(form, "themes"); }
    static ThemeEntry Chosen(LauncherForm form) { return (ThemeEntry)Packs(form).SelectedItem; }
    // The apps, or the packs, are still being read for something the user did.
    internal static bool Looks(LauncherForm form) { return ((List<string>)Field(form, "looks")).Count > 0; }
    // Icon changes are not done yet, or not taken in.
    internal static bool Waits(LauncherForm form) { return (bool)typeof(LauncherForm).GetProperty("IconsUnderWay", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form, null); }
    // The last change is on its shortcuts. The lists and the tiles may still have to take it in (Over).
    static async Task Done(LauncherForm form) { if (!await AppUpdateTests.Until(() => !Is(form, "changingIcons"), 120)) throw new Exception("The icon changes did not end: " + Status(form)); }
    static async Task Over(LauncherForm form) { if (!await AppUpdateTests.Until(() => !Waits(form), 120)) throw new Exception("The icon changes were not taken in: " + Status(form)); }
    static FileStream Hold(FixtureConfig fixture)
    {
        string held = Path.Combine(Directory.CreateDirectory(Path.Combine(fixture.StateDirectory, "packs")).FullName, "library.lock");
        // Images that nothing uses any more may just be deleted.
        for (int attempt = 0; ; attempt++) {
            try { return new FileStream(held, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { if (attempt > 200) throw; System.Threading.Thread.Sleep(20); }
        }
    }
    static string[] Events(FixtureConfig fixture) { return File.ReadAllLines(Path.Combine(fixture.StateDirectory, "tray-events.jsonl")).Select(line => (string)AppUpdateTests.Json.Deserialize<Dictionary<string, object>>(line)["Event"]).ToArray(); }
    static Form Asks(LauncherForm form) { return Application.OpenForms.Cast<Form>().FirstOrDefault(open => open != form && open.Visible && open.Owner == form); }
    [DllImport("user32.dll")] static extern IntPtr SetActiveWindow(IntPtr window);
    static void Front(Form window) { window.Show(); window.Activate(); SetActiveWindow(window.Handle); }
    // Windows' own file dialog, from another thread: a file's name is typed in it, and Open pressed.
    delegate bool Each(IntPtr window, IntPtr data);
    [DllImport("kernel32.dll")] static extern int GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(int thread, Each each, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr window, Each each, IntPtr data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr window, StringBuilder name, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageW(IntPtr window, int message, IntPtr wide, string text);
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr window, int message, IntPtr wide, IntPtr more);
    static IntPtr Seen(Action<Each> among, string kind, int id)
    {
        IntPtr found = IntPtr.Zero;
        among((window, data) => { StringBuilder name = new StringBuilder(64); GetClassNameW(window, name, 64); if (name.ToString() == kind && IsWindowVisible(window) && (id == 0 || GetDlgCtrlID(window) == id)) found = window; return found == IntPtr.Zero; });
        return found;
    }
    // Returns what look says at the moment the dialog is gone, or null where none came or it stays.
    static Task<string> InFileDialog(string file, Func<string> look)
    {
        int thread = GetCurrentThreadId(); Func<IntPtr> dialog = () => Seen(each => EnumThreadWindows(thread, each, IntPtr.Zero), "#32770", 0);
        return Task.Run(async () => {
            if (!await AppUpdateTests.Until(() => dialog() != IntPtr.Zero, 60)) return null;
            for (int times = 0; times < 60; times++) {
                IntPtr open = dialog(), name = Seen(each => EnumChildWindows(open, each, IntPtr.Zero), "Edit", 1148);
                if (name != IntPtr.Zero) { SendMessageW(name, 0x000C, IntPtr.Zero, file); PostMessageW(open, 0x0111, new IntPtr(1), IntPtr.Zero); } // WM_SETTEXT, and WM_COMMAND with IDOK
                for (int waited = 0; waited < 200; waited++) { if (dialog() == IntPtr.Zero) return look(); System.Threading.Thread.Sleep(5); }
            }
            return null;
        });
    }

    // Images of one color each, and what of them is on an app's tile and on its shortcut.
    static readonly Dictionary<string, Color> Inks = new Dictionary<string, Color> { { "red", Color.FromArgb(200, 20, 20) }, { "green", Color.FromArgb(20, 160, 20) }, { "blue", Color.FromArgb(20, 20, 200) }, { "gold", Color.FromArgb(210, 170, 0) }, { "violet", Color.FromArgb(150, 0, 170) } };
    static Dictionary<string, string> Images(string root)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "queue-images")).FullName;
        return Inks.ToDictionary(ink => ink.Key, ink => {
            string path = Path.Combine(folder, ink.Key + ".png");
            using (Bitmap image = new Bitmap(256, 256)) { using (Graphics canvas = Graphics.FromImage(image)) canvas.Clear(ink.Value); image.Save(path, ImageFormat.Png); }
            return path;
        });
    }
    static string Ink(Bitmap image)
    {
        Color seen = image.GetPixel(image.Width / 2, image.Height / 2);
        return Inks.Where(ink => Math.Abs(ink.Value.R - seen.R) + Math.Abs(ink.Value.G - seen.G) + Math.Abs(ink.Value.B - seen.B) < 12).Select(ink => ink.Key).FirstOrDefault() ?? "own";
    }
    static string Shows(LauncherForm form, string app) { return Ink(((List<Bitmap>)Field(form, "appArtwork"))[Tile(form, app).ImageIndex]); }
    static string Has(string shortcut)
    {
        string icon = ShellLink.Read(shortcut).IconPath ?? "";
        return !File.Exists(icon) || !icon.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) ? "own" : InkOf(icon);
    }
    static string InkOf(string icon)
    {
        using (Icon file = new Icon(icon, 64, 64)) using (Bitmap image = file.ToBitmap()) return Ink(image);
    }
    static readonly string[] Apps = { "FilmCraft", "FontCraft", "PhotoCraft", "SoundCraft", "VectorCraft" };
    static FixtureConfig Fixture(string root, string name, Preferences saved = null)
    {
        FixtureConfig fixture = AppUpdateTests.Fixture(root, name, null);
        foreach (string app in Apps) File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(fixture.ShortcutDirectory[0], app + ".lnk"));
        saved = saved ?? new Preferences();
        saved.Hotkey = new HotkeySettings { Enabled = false }; saved.IconSize = 64; saved.LauncherWindowSize = new Size(1000, 640);
        File.WriteAllText(Path.Combine(fixture.StateDirectory, "tray-preferences.json"), AppUpdateTests.Json.Serialize(saved));
        return fixture;
    }
    static async Task Open(LauncherForm form)
    {
        AppUpdateTests.Set(form, "trayAnchor", (Point?)Screen.PrimaryScreen.WorkingArea.Location);
        form.ShowManager(); form.TopMost = true; ((TabControl)Field(form, "pages")).SelectedIndex = 0;
        if (!await AppUpdateTests.Until(() => Apps.All(app => Tile(form, app) != null), 60)) throw new Exception("The apps are not in the Launcher.");
    }

    public static void Run(string root, string source, Action<bool, string> check)
    {
        Dictionary<string, string> images = Images(root);
        Turns(root, source, images, check);
        Browsing(root, source, images, check);
        Update(root, source, images, check);
        Updates(root, source, images, check);
        Shared(root, source, images, check);
        Leaving(root, source, images, check);
        Bar(root, source, images, check);
        LookNow(root, source, images, check);
    }

    // One change after the other, with the window free all the while.
    static void Turns(string root, string source, Dictionary<string, string> images, Action<bool, string> check)
    {
        FixtureConfig fixture = Fixture(root, "queue"); fixture.DeveloperBuildsDirectory = DevBuildTests.WithPhoto(root, "queue builds"); const string nightly = "PhotoCraft Nightly"; string packs = Path.Combine(fixture.StateDirectory, "packs"), icons = Path.Combine(fixture.StateDirectory, "icons");
        Func<string, string> link = app => Path.Combine(fixture.ShortcutDirectory[0], app + ".lnk"); string own = BeyondTests.Digest(link("PhotoCraft"));
        Func<string> links = () => String.Join(" ", Apps.Select(app => Has(link(app))));
        Func<int> revisions = () => !Directory.Exists(packs) ? 0 : Directory.GetDirectories(packs).Sum(pack => Directory.GetDirectories(pack).Length);
        // The icons that were ever put on a shortcut: each is kept, also after another one has its place.
        Func<string> made = () => String.Join(" ", Directory.GetFiles(icons, "*.ico").Select(InkOf).OrderBy(ink => ink, StringComparer.Ordinal));
        AppUpdateTests.Session(source, fixture, false, async form => {
            await Open(form); ListView grid = (ListView)Field(form, "apps"); TabControl pages = (TabControl)Field(form, "pages"); ContextMenuStrip menu = (ContextMenuStrip)Field(form, "iconMenu"); ToolStripMenuItem choose = (ToolStripMenuItem)Field(form, "chooseAppIcon"), restore = (ToolStripMenuItem)Field(form, "restoreIconDefault");
            Func<string> tiles = () => String.Join(" ", Apps.Select(app => Shows(form, app)));
            Func<string, string, Task> pick = (app, image) => (Task)Call(form, "ChangeAppIconAndApply", Tile(form, app).Entry, images.ContainsKey(image) ? images[image] : image, true);
            Action<string> open = app => { Rectangle spot = Tile(form, app).GetBounds(ItemBoundsPortion.Icon); Call(form, "ShowIconMenu", grid, (Point?)new Point(spot.Left + spot.Width / 2, spot.Top + spot.Height / 2)); };
            // As the menu's item does it.
            Action<string> back = app => { open(app); menu.Close(); restore.PerformClick(); };
            // Whether anything held the window, looked at all the while.
            bool held = false; System.Windows.Forms.Timer look = new System.Windows.Forms.Timer { Interval = 15 }; look.Tick += delegate { held |= Is(form, "busy") || !Packs(form).Enabled; };
            // Manage Icons shows what is in use, the original icons.
            Packs(form).SelectedIndex = 0; await SavedDataTests.Idle(form); look.Start();
            string before = tiles(), first, second, latest, words, foot, build = Shows(form, nightly); bool untouched, free, opens; LauncherTile other = Tile(form, "FontCraft");
            using (Hold(fixture)) {
                await pick("PhotoCraft", "red"); first = tiles(); build += " " + Shows(form, nightly);
                untouched = BeyondTests.Digest(link("PhotoCraft")) == own; open("FilmCraft"); opens = menu.Visible && choose.Enabled; free = !Is(form, "busy") && ((Control)Field(form, "launcherSettings")).Enabled;
                check(before == "own own own own own" && first == "own own red own own" && build == "own red" && untouched && opens && free && Status(form) == String.Format(One, "PhotoCraft") && Foot(form) == Status(form),
                    "A chosen icon is on the tiles of its app and of its developer build while the shortcut is still untouched, nothing holds the window, another tile's menu opens, and the line says what goes on (" + first + "; " + build + "; " + String.Join(", ", untouched, opens, free) + "; " + Status(form) + " / " + Foot(form) + ")");
                await pick("FilmCraft", "green"); await pick("SoundCraft", "blue"); await pick("VectorCraft", "gold"); second = tiles(); words = Status(form); foot = Foot(form);
                // Another one for an app whose turn hasn't come.
                await pick("FilmCraft", "violet"); latest = tiles();
                check(second == "green own red blue gold" && words == String.Format(More, "PhotoCraft", 3) && foot == words, "Further ones are on their tiles at once as well, and the line counts them (" + second + "; " + words + ")");
                check(latest == "violet own red blue gold" && Status(form) == words && links() == "own own own own own", "A newer icon for the same app takes the place of the one that waits (" + latest + "; " + Status(form) + ")");
            }
            // The menu is open all the while, and the lists wait for it.
            await Done(form); int saved = revisions(); words = Status(form); foot = Foot(form); await Task.Delay(1000); int lists = Packs(form).Items.OfType<ThemeEntry>().Count(one => one.Managed); bool stays = menu.Visible && Waits(form);
            check(links() == "violet own red blue gold" && made() == "blue gold red violet" && saved == 2, "All of them are on their shortcuts then. What waited together was saved in one step, and the icon that was replaced was never written (" + links() + "; " + made() + "; " + saved + " revisions)");
            check(words == String.Format(Many, 4) && foot == words && !held, "One sentence says what came of them, and nothing held the window from the first to the last (" + words + "; " + held + ")");
            menu.Close(); await Over(form); ThemeEntry pack = Chosen(form); lists = Packs(form).Items.OfType<ThemeEntry>().Count(one => one.Managed) - lists;
            int drawn = ((System.Collections.IEnumerable)Field(form, "appSources")).Cast<object>().Count(one => ((string)one.GetType().GetField("Path").GetValue(one)).StartsWith(packs, StringComparison.OrdinalIgnoreCase)); bool copies = Directory.Exists(Path.Combine(fixture.StateDirectory, "chosen-icons"));
            check(stays && lists == 1 && pack.Managed && tiles() == "violet own red blue gold" && Shows(form, nightly) == "red" && drawn == 5 && !copies && Tile(form, "FontCraft") == other,
                "A menu that is open stays open. Once it is closed the lists have the pack, which Manage Icons shows as the one in use, and the tiles have their icons from it, without the grid being filled anew (" + String.Join(", ", stays, lists, pack.Name) + "; " + tiles() + "; " + drawn + " from the pack, " + copies + ", " + (Tile(form, "FontCraft") == other) + ")");

            // An image that is none, and one that can be drawn and not be used.
            string broken = Path.Combine(root, "queue-images", "broken.png"), large = Path.Combine(root, "queue-images", "large.png"); File.WriteAllText(broken, "This is no picture.");
            using (Bitmap image = new Bitmap(4100, 4100, PixelFormat.Format24bppRgb)) { using (Graphics canvas = Graphics.FromImage(image)) canvas.Clear(Inks["green"]); image.Save(large, ImageFormat.Png); }
            using (Hold(fixture)) { await pick("PhotoCraft", "blue"); await pick("FontCraft", broken); await pick("SoundCraft", large); await pick("VectorCraft", "red"); first = tiles(); }
            await Done(form); string told = Status(form); await Over(form);
            check(first == "violet own blue green red" && tiles() == "violet own blue blue red" && links() == tiles(), "An image that can't be drawn changes no tile. One that can't be used leaves its tile again, and the others are done (" + first + "; " + tiles() + "; " + links() + ")");
            check(told.StartsWith(String.Format(Many, 2) + " ", StringComparison.Ordinal) && told.Contains("FontCraft: ") && told.Contains("SoundCraft: PNG dimensions must be between 1 and 4096 pixels.") && Foot(form).StartsWith(String.Format(Many, 2), StringComparison.Ordinal), "The words name both, with the reason (" + told + ")");
            check(Chosen(form).LibraryId == pack.LibraryId && Chosen(form).Id != pack.Id && Chosen(form).Icons.Length == 4, "The pack Manage Icons shows is the one that got the icons, as it is now (" + Chosen(form).Icons.Length + " icons)");

            // While the window is hidden, a message says what went wrong.
            using (Hold(fixture)) { await pick("FontCraft", broken); form.Hide(); }
            told = await SavedDataTests.Told(form, 60); await Over(form); form.ShowManager(); pages.SelectedIndex = 0; Application.DoEvents();
            check(told != null && told.StartsWith("BetterIcon|FontCraft: ", StringComparison.Ordinal) && tiles() == links(), "While the window is hidden a message says what went wrong (" + told + ")");

            // Icons and apps' own ones in one row. The last word on an app counts, whichever it is, and nothing is asked.
            string offer, tip; bool asked = false; look.Tick += delegate { asked |= Asks(form) != null; };
            using (Hold(fixture)) {
                await pick("PhotoCraft", "red"); open("FilmCraft"); offer = restore.Text; tip = restore.ToolTipText; menu.Close();
                back("FilmCraft"); await pick("SoundCraft", "gold"); await pick("VectorCraft", "blue"); back("VectorCraft"); back("SoundCraft"); await pick("SoundCraft", "green");
                // The one under way as well: it is done, and then taken back.
                back("PhotoCraft"); first = tiles(); open("PhotoCraft"); opens = restore.Enabled; menu.Close();
            }
            await Done(form); told = Status(form); await Over(form);
            check(offer == "Restore ArtCraft default" && tip == "Put this app's original icon back. It changes at once." && !opens && first == "own own own green own" && !asked, "The own icon of an app is back on its tile at once, without a question, also where another one was on its way (" + offer + "; " + tip + " " + opens + "; " + first + "; " + asked + ")");
            check(links() == "own own own green own" && tiles() == links() && new[] { "FilmCraft", "PhotoCraft", "VectorCraft" }.All(app => BeyondTests.Digest(link(app)) == own) && told == String.Format(BeyondTexts.AppliedOne, "SoundCraft") + " " + String.Format(ChangeTexts.RestoredMany, 3),
                "Each app ends with what was chosen last, and the shortcuts whose icon was put back are the files they were (" + links() + "; " + told + ")");

            // A shortcut that somebody gave another icon stays as it is, and so does its tile.
            await pick("PhotoCraft", "red"); await Done(form); await Over(form); string foreign = Path.Combine(Environment.SystemDirectory, "shell32.dll"); BeyondTests.Dress(link("PhotoCraft"), foreign + ",3");
            await (Task)Call(form, "RefreshCatalog"); before = Shows(form, "PhotoCraft"); using (Hold(fixture)) { await pick("PhotoCraft", "blue"); latest = Shows(form, "PhotoCraft"); } await Done(form); told = Status(form); await Over(form);
            check(before == "own" && latest == "own" && ShellLink.Read(link("PhotoCraft")).IconPath == foreign && told.StartsWith("The icon is saved in ", StringComparison.Ordinal) && told.Contains("no shortcut of PhotoCraft could be changed"), "The tile of a shortcut that somebody changed outside BetterIcon keeps what it shows, since the change leaves the shortcut as it is (" + before + ", " + latest + "; " + told + ")");

            // Apply icons... chosen while a change waits: its question comes after the change, and what it changes is as it is then.
            ThemeEntry published = Packs(form).Items.OfType<ThemeEntry>().First(one => !one.Managed && !one.IsDefault && !one.NeedsDownload && one.Icons.Count(icon => Apps.Contains(icon.Application)) == Apps.Length);
            Packs(form).SelectedItem = published; await SavedDataTests.Idle(form); File.Copy(Path.Combine(root, "PhotoCraft.lnk"), link("PhotoCraft"), true); await (Task)Call(form, "RefreshCatalog"); await Over(form);
            look.Stop(); Task apply = null; string waiting; bool early; using (Hold(fixture)) {
                await pick("FontCraft", "blue"); await pick("PhotoCraft", "gold"); form.BeginInvoke(new Action(() => apply = (Task)Call(form, "ApplyTheme")));
                await AppUpdateTests.Until(() => Is(form, "busy"), 20); await Task.Delay(400); waiting = Status(form); early = Asks(form) != null || !Is(form, "busy");
            }
            bool came = await AppUpdateTests.Until(() => Asks(form) is IconChangeDialog, 120); string then = links(); bool rest = Waits(form) || Is(form, "changingIcons"); if (came) Asks(form).DialogResult = DialogResult.OK;
            await AppUpdateTests.Until(() => apply != null && apply.IsCompleted && !Is(form, "busy"), 120); string[] worn = Apps.Select(app => Has(link(app))).ToArray(); string all = Status(form);
            check(waiting == "Finishing your icon changes..." && !early && came && !rest && then == "own blue gold green own" && worn.All(one => one == "own") && Apps.All(app => ShellLink.Read(link(app)).IconPath.StartsWith(icons, StringComparison.OrdinalIgnoreCase)) && all == "5 apps have " + ChangeTexts.Of(published.PackTitle) + " icons.",
                "Apply icons waits for the changes that were chosen before it, and says so. Its question comes once they are done, and all apps get the pack's icons (" + waiting + "; " + String.Join(", ", early, came, rest) + "; " + then + "; " + all + ")");
            // The pack that is looked at stays while an icon goes into another one.
            Packs(form).SelectedItem = Packs(form).Items.OfType<ThemeEntry>().First(one => !one.Managed && !one.IsDefault && !one.NeedsDownload && one.Id != published.Id); await SavedDataTests.Idle(form); string seen = Chosen(form).Id; await pick("FilmCraft", "red"); await Done(form); await Over(form);
            check(Chosen(form).Id == seen && Has(link("FilmCraft")) == "red" && Packs(form).Items.OfType<ThemeEntry>().Count(one => one.Managed) == 2, "Another pack that is looked at in Manage Icons stays chosen (" + Chosen(form).Name + ")");
            // The changes are done, and a menu keeps the lists from taking them in as Apply icons is chosen. It is given up then.
            open("SoundCraft"); await pick("FilmCraft", "gold"); await Done(form); told = Status(form); rest = Waits(form); apply = null; form.BeginInvoke(new Action(() => apply = (Task)Call(form, "ApplyTheme")));
            came = await AppUpdateTests.Until(() => Asks(form) is IconChangeDialog, 60); if (came) Asks(form).DialogResult = DialogResult.Cancel; await AppUpdateTests.Until(() => apply != null && apply.IsCompleted && !Is(form, "busy"), 60);
            check(rest && came && !menu.Visible && !Waits(form) && told == String.Format(BeyondTexts.AppliedOne, "FilmCraft") && Status(form) == told, "An operation that was given up leaves what came of the icon change on the line (" + String.Join(", ", rest, came) + "; " + told + "; " + Status(form) + ")");
            // An app that was moved in the Launcher takes its picture along. Each tile keeps the one of its app, whatever is chosen and read after that.
            Func<string, string> named = app => { object from = ((System.Collections.IList)Field(form, "appSources"))[Tile(form, app).ImageIndex]; return Path.GetFileNameWithoutExtension((string)from.GetType().GetField("Path").GetValue(from)); };
            List<string> mixed = new List<string>(); Action<string> see = when => { foreach (string app in Apps) if (named(app) != app && !(when == "chosen" && app == "VectorCraft")) mixed.Add(when + ": " + named(app) + " on " + app); };
            see("before"); Call(form, "ReorderApps", Tile(form, "VectorCraft"), 0); see("moved"); bool leads = grid.Items[0] == Tile(form, "VectorCraft");
            using (Hold(fixture)) { await pick("VectorCraft", "violet"); see("chosen"); first = Shows(form, "VectorCraft"); } await Done(form); await Over(form); see("done"); first += " " + Shows(form, "VectorCraft") + " " + Has(link("VectorCraft"));
            Call(form, "ReorderApps", Tile(form, "SoundCraft"), 0); await (Task)Call(form, "RefreshCatalog"); see("read");
            check(leads && mixed.Count == 0 && first == "violet violet violet", "Each tile keeps its app's picture after apps were moved, also as an icon is chosen and the apps are read (" + leads + "; " + first + "; " + String.Join(", ", mixed) + ")");
            return false;
        });
    }

    // Packs that are looked at in Manage Icons while icons change, and what ends at the same moment.
    static void Browsing(string root, string source, Dictionary<string, string> images, Action<bool, string> check)
    {
        FixtureConfig fixture = Fixture(root, "queue-browsing"); string broken = Path.Combine(root, "queue-images", "no picture.png"); File.WriteAllText(broken, "This is no picture.");
        AppUpdateTests.Session(source, fixture, false, async form => {
            await Open(form); Label status = (Label)Field(form, "status");
            // Through Windows' file dialog, as a user does it. Windows holds the window for a while after that is gone.
            var sources = (System.Collections.IList)Field(form, "appSources"); int at = Tile(form, "VectorCraft").ImageIndex; object own = sources[at]; Task chosen = null;
            Task<string> dialog = InFileDialog(images["gold"], () => sources[at] == own ? "own" : "new"); form.BeginInvoke(new Action(() => chosen = (Task)Call(form, "ChooseAppIcon", Tile(form, "VectorCraft").Entry, true)));
            string gone = await dialog; if (gone != null) await AppUpdateTests.Until(() => chosen != null && chosen.IsCompleted, 60); string then = Shows(form, "VectorCraft"); await Over(form);
            check(gone == "new" && then == "gold" && Has(Path.Combine(fixture.ShortcutDirectory[0], "VectorCraft.lnk")) == "gold", "An image that is opened in Windows' file dialog is on the tile by the time that is gone (" + (gone ?? "no dialog") + ", " + then + ", " + Has(Path.Combine(fixture.ShortcutDirectory[0], "VectorCraft.lnk")) + ")");
            ((TabControl)Field(form, "pages")).SelectedIndex = 1; Func<string, string, Task> pick = (app, image) => (Task)Call(form, "ChangeAppIconAndApply", Tile(form, app).Entry, image, true);
            Func<string, int> count = list => ((System.Collections.ICollection)Field(form, list)).Count;
            // A pack that was seen before is there at once.
            ThemeEntry[] seen = Packs(form).Items.OfType<ThemeEntry>().Where(one => !one.Managed && !one.IsDefault && !one.NeedsDownload).Take(2).ToArray(); foreach (ThemeEntry pack in seen) { Packs(form).SelectedItem = pack; await SavedDataTests.Idle(form); }
            string line, during; using (Hold(fixture)) {
                await pick("PhotoCraft", images["red"]); Packs(form).SelectedItem = seen[0]; Application.DoEvents(); line = Status(form);
                // Another one takes a while, and has the window as the changes end.
                await pick("FontCraft", broken); Call(form, "SetLooking", "Loading a pack...");
            }
            await AppUpdateTests.Until(() => count("iconsNow") + count("iconsWait") == 0, 60); await Task.Delay(300); during = Status(form); status.Text = ""; Call(form, "SetBusy", false, null); await Done(form); string told = Status(form); await Over(form);
            check(line == String.Format(One, "PhotoCraft"), "A pack that is chosen while an icon changes leaves the line to what goes on (" + line + ")");
            check(during == "Loading a pack..." && told.StartsWith(String.Format(BeyondTexts.AppliedOne, "PhotoCraft") + " FontCraft: ", StringComparison.Ordinal), "What came of the changes is told after a pack that is loaded as they end, whose last word it would be lost with (" + during + "; " + told + ")");
            // Look now ends after a change, in Settings. Only the status line says there what came of either.
            Call(form, "ShowAppSettings"); Func<string, string, Task<string>> look = async (app, image) => { Task looks; using (Hold(fixture)) { await pick(app, image); looks = (Task)Call(form, "LookAgain"); } await looks; return Status(form); };
            string bad = await look("FontCraft", broken), good = await look("FilmCraft", images["blue"]);
            check(bad.StartsWith("FontCraft: ", StringComparison.Ordinal) && good.StartsWith("Couldn't look for icon packs", StringComparison.Ordinal), "Look now leaves the words about a change that went wrong meanwhile, and has the last word after one that went well (" + bad + "; " + good + ")");
            // Whatever goes wrong in the queue itself.
            TaskCompletionSource<int> wrong = new TaskCompletionSource<int>(), taken = new TaskCompletionSource<int>(); wrong.SetException(new IOException("Made up for this check.")); AppUpdateTests.Set(form, "iconWork", wrong.Task); AppUpdateTests.Set(form, "iconsTaken", taken.Task);
            Task<bool> waits = (Task<bool>)Call(form, "IconsDone"); bool held = Is(form, "busy"); taken.SetResult(0); await AppUpdateTests.Until(() => waits.IsCompleted, 10);
            check(held && waits.Status == TaskStatus.RanToCompletion && waits.Result && !Is(form, "busy"), "An error in the queue doesn't hold the window for good (" + held + ", " + waits.Status + ", " + Is(form, "busy") + ")");
            return false;
        });
    }

    // BetterIcon's own update. While its dialog is open nothing is taken into the lists, and the update would wait for that.
    static void Update(string root, string source, Dictionary<string, string> images, Action<bool, string> check)
    {
        using (ReleaseServer server = new ReleaseServer()) {
            server.Publish("9.3.0", "<p>News</p>", new byte[] { 1 }); FixtureConfig fixture = Fixture(root, "queue-update"); fixture.UpdateFeed = server.Address;
            AppUpdateTests.Session(source, fixture, false, async form => {
                await Open(form); bool early; string waiting; using (Hold(fixture)) {
                    await (Task)Call(form, "ChangeAppIconAndApply", Tile(form, "PhotoCraft").Entry, images["red"], true); form.BeginInvoke(new Action(() => Call(form, "OpenUpdate")));
                    await AppUpdateTests.Until(() => Is(form, "busy") || Asks(form) != null, 20); await Task.Delay(300); early = Asks(form) != null; waiting = Status(form);
                }
                bool opens = await AppUpdateTests.Until(() => Asks(form) != null, 60), rest = Waits(form); Task quiet = (Task)Call(form, "QuietForUpdate", System.Threading.CancellationToken.None); bool goes = await AppUpdateTests.Until(() => quiet.IsCompleted, 10); if (Asks(form) != null) Asks(form).Close();
                check(!early && waiting == "Finishing your icon changes..." && opens && !rest && goes, "The dialog of BetterIcon's own update opens once the icon changes are done, so that they don't hold the update up (" + String.Join(", ", early, opens, rest, goes) + "; " + waiting + ")");
                return false;
            });
        }
    }

    // Beside the checks after app updates, which put an app's icon back.
    static void Updates(string root, string source, Dictionary<string, string> images, Action<bool, string> check)
    {
        FixtureConfig fixture = Fixture(root, "queue-updates", new Preferences { Theme = ReapplyTests.Pack, AppliedTheme = ReapplyTests.Pack }); string icons = Path.Combine(fixture.StateDirectory, "icons");
        ReapplyTests.Apply(source, fixture); fixture.AutomaticReconcile = true; fixture.BackgroundTimeScale = ReapplyTests.Scale;
        Func<string, string> link = app => Path.Combine(fixture.ShortcutDirectory[0], app + ".lnk"); Func<string, bool> themed = app => ReapplyTests.IconOf(link(app)).StartsWith(icons, StringComparison.OrdinalIgnoreCase);
        Func<int> looks = () => ReapplyTests.ExactEvents(fixture.StateDirectory, ReapplyTests.Finished);
        AppUpdateTests.Session(source, fixture, false, async form => {
            await Open(form); Func<string, string, Task> pick = (app, image) => (Task)Call(form, "ChangeAppIconAndApply", Tile(form, app).Entry, images[image], true);
            Func<Task> quiet = async () => { if (!await AppUpdateTests.Until(() => !ReapplyTests.Running(form) && DateTime.UtcNow > (DateTime)Field(form, "ownWritesUntil"), 60)) throw new Exception("The checks after app updates did not end."); };
            await AppUpdateTests.Until(() => looks() > 0, 60); await quiet(); int before = looks();
            await pick("PhotoCraft", "red"); await Over(form); await quiet(); await Task.Delay(3000); int own = looks() - before; bool stands, held;
            using (Hold(fixture)) { await pick("PhotoCraft", "blue"); ReapplyTests.FakeMsiUpdate(link("FilmCraft")); held = !themed("FilmCraft"); Call(form, "ScheduleReconcile", TimeSpan.Zero, true); await Task.Delay(4000); stands = !themed("FilmCraft") && looks() == before + own; }
            await Over(form); bool back = await AppUpdateTests.Until(() => themed("FilmCraft"), 60); await quiet();
            check(own == 0, "BetterIcon doesn't take the icons it changed itself for an app's update (" + own + ")");
            check(held && stands && back && Has(link("PhotoCraft")) == "blue" && Shows(form, "PhotoCraft") == "blue", "An app that is updated while icon changes wait gets its icon back after them, and no check runs beside them (" + String.Join(", ", held, stands, back) + "; " + Has(link("PhotoCraft")) + ")");
            return false;
        });
    }

    // Shortcuts that all users share: Windows is asked once, after everything else.
    static void Shared(string root, string source, Dictionary<string, string> images, Action<bool, string> check)
    {
        FixtureConfig fixture = Fixture(root, "queue-shared"); string shared = Directory.CreateDirectory(Path.Combine(root, "queue-shared-links")).FullName, records = Directory.CreateDirectory(Path.Combine(root, "queue-shared-records")).FullName, manifest = Path.Combine(records, "manifest.json");
        foreach (string app in new[] { "PhotoCraft", "FilmCraft", "SoundCraft", "VectorCraft" }) File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(shared, app + ".lnk"));
        // They have an icon of BetterIcon's already, and records of what they were.
        ReapplyTests.Apply(source, new FixtureConfig { ShortcutDirectory = new[] { shared }, StateDirectory = records });
        var record = AppUpdateTests.Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(manifest)); record["Scope"] = "AllUsers"; File.WriteAllText(manifest, AppUpdateTests.Json.Serialize(record));
        fixture.SharedShortcutDirectory = new[] { shared }; fixture.SharedStateDirectory = records;
        Func<string, string> link = app => Path.Combine(fixture.ShortcutDirectory[0], app + ".lnk"); Func<int> requests = () => Events(fixture).Count(line => line == "Elevation requested");
        AppUpdateTests.Session(source, fixture, false, async form => {
            await Open(form); Func<string, string, Task> pick = (app, image) => (Task)Call(form, "ChangeTile", Tile(form, app).Entry, image == null ? null : images[image]); object usual = Field(form, "askAfter"); AppUpdateTests.Set(form, "askAfter", 0.0);
            Func<string[], Task<string>> change = async apps => { using (Hold(fixture)) foreach (string one in apps) { string[] parts = one.Split(' '); await pick(parts[0], parts.Length == 1 ? null : parts[1]); } await Done(form); string line = Status(form); await Over(form); return line; };
            string no = await change(new[] { "PhotoCraft red", "FilmCraft blue", "VectorCraft" }); int once = requests(); object left = Field(form, "leftApps");
            check(once == 1 && no == String.Format(Many, 2) + " " + ChangeTexts.Refused && Has(link("PhotoCraft")) == "red" && Has(link("FilmCraft")) == "blue" && ((AppRow[])left).Select(row => row.Name).SequenceEqual(new[] { "FilmCraft", "PhotoCraft", "VectorCraft" }),
                "For several changes Windows is asked for permission once, after the user's own shortcuts. A no leaves the shared ones as they are, and Show lists them (" + once + "; " + no + "; " + (left == null ? "none" : String.Join(", ", ((AppRow[])left).Select(row => row.Name + ": " + row.What))) + ")");
            fixture.ElevationProbe = "Allow"; System.Diagnostics.Stopwatch lap = System.Diagnostics.Stopwatch.StartNew(); string yes = await change(new[] { "PhotoCraft gold", "SoundCraft", "VectorCraft" }); double takes = lap.Elapsed.TotalSeconds;
            check(requests() == 2 && yes == String.Format(BeyondTexts.AppliedMany, "PhotoCraft", 2) + " " + String.Format(ChangeTexts.RestoredMany, 2) && Field(form, "leftApps") == null, "With permission they are changed in that one go as well, chosen icons and original ones together (" + requests() + "; " + yes + ")");

            // Icons for one app after the other, with a moment between them in which each is on the user's own shortcut. Then the dialog for one more is open.
            // How long a change takes here is part of that moment: with the usual seconds a busy PC would be asked in between, and rightly so.
            AppUpdateTests.Set(form, "askAfter", 3 + takes); foreach (string one in new[] { "PhotoCraft", "SoundCraft" }) { await pick(one, "blue"); await AppUpdateTests.Until(() => Has(link(one)) == "blue", 60); await Task.Delay(500); }
            int early = requests(); string waits = Status(form); using (Form over = new Form { ShowInTaskbar = false }) { over.Show(form); await Task.Delay(TimeSpan.FromSeconds(3.5 + takes)); early += requests(); over.Close(); } await Done(form); yes = Status(form); await Over(form); AppUpdateTests.Set(form, "askAfter", 0.0);
            check(4.0.Equals(usual) && early == 4 && requests() == 3 && waits == String.Format(More, "PhotoCraft", 1) && yes == String.Format(Many, 2), "Whoever chooses icons for one app after the other is asked for permission once, a few seconds after the last choice, and not while another image is being chosen (" + usual + "; " + takes.ToString("0.0") + " s; " + early + ", " + requests() + "; " + waits + "; " + yes + ")");

            // Only the shared shortcut of an app comes back, for somebody changed the user's own. The records can't take note of that.
            yes = await change(new[] { "VectorCraft green" }); BeyondTests.Dress(link("VectorCraft"), Path.Combine(Environment.SystemDirectory, "shell32.dll") + ",3"); await (Task)Call(form, "RefreshCatalog");
            Func<int, Task> asks = async times => { if (!await AppUpdateTests.Until(() => requests() == times, 60)) throw new Exception("Windows was not asked for permission."); };
            fixture.ElevationProbe = "Wait"; await pick("VectorCraft", null); await asks(5); File.AppendAllText(Path.Combine(fixture.StateDirectory, "manifest.json"), " "); fixture.ElevationProbe = "Allow"; await Done(form); no = Status(form); await Over(form);
            check(no == String.Format(ChangeTexts.RestoredOne, "VectorCraft") + " " + ChangeTexts.LeftShortcut, "A shared shortcut that is changed counts as changed, whatever becomes of the note about it in the user's own records (" + no + ")");

            // Windows' question has the focus. The window that made it ask stays, where one that is left while icons change goes.
            using (Form other = new Form { Text = "Another program", StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(Screen.PrimaryScreen.WorkingArea.Location, new Size(300, 200)) }) {
                fixture.KeepOpenForAutomation = false; fixture.ElevationProbe = "Wait"; Front(form); await pick("FilmCraft", "violet"); await asks(6); Front(other); bool away = !form.ContainsFocus; await Task.Delay(700); bool stays = form.Visible;
                fixture.ElevationProbe = "Allow"; await Done(form); await Over(form); stays &= form.Visible; Front(form); await Task.Delay(300); Front(other); await Task.Delay(700); bool goes = !form.Visible; form.ShowManager(); Front(form); await Task.Delay(300);
                using (Hold(fixture)) { await pick("SoundCraft", "green"); Front(other); await Task.Delay(700); goes &= !form.Visible; } await Over(form); fixture.KeepOpenForAutomation = true;
                check(away && stays && goes, "The window stays while Windows asks for permission, and goes when it is left while icons change (" + String.Join(", ", away, stays, goes) + ")");
            }
            // Another program has the list of the personal packs for itself as a change is taken in. What the tile showed until then is forgotten all the same.
            fixture.ElevationProbe = "Wait"; await pick("FilmCraft", "blue"); await asks(8); using (new FileStream(Path.Combine(fixture.StateDirectory, "packs", "library.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { fixture.ElevationProbe = "Allow"; await Done(form); await Over(form); }
            Task back = null; form.BeginInvoke(new Action(() => back = (Task)Call(form, "RestoreIcons", "FilmCraft"))); if (await AppUpdateTests.Until(() => Asks(form) is IconChangeDialog, 60)) Asks(form).DialogResult = DialogResult.OK; await AppUpdateTests.Until(() => back != null && back.IsCompleted && !Is(form, "busy"), 60);
            check(Has(link("FilmCraft")) == "own" && Shows(form, "FilmCraft") == "own", "A tile shows what is true also after the lists couldn't take in an icon change (" + Has(link("FilmCraft")) + ", " + Shows(form, "FilmCraft") + ")");
            return false;
        });
    }

    // Exit BetterIcon, and Setup's request to close, while changes wait.
    static void Leaving(string root, string source, Dictionary<string, string> images, Action<bool, string> check)
    {
        FixtureConfig fixture = Fixture(root, "queue-exit"); Func<string, string> link = app => Path.Combine(fixture.ShortcutDirectory[0], app + ".lnk");
        string said = null; bool asked = false, hides = false, runs = false, comes = false, refused = false;
        AppUpdateTests.Session(source, fixture, false, async form => {
            await Open(form); AppUpdateTests.Set(form, "leavingWait", 120000); NotifyIcon tray = (NotifyIcon)Field(form, "tray"); Func<string, string, Task> pick = (app, image) => (Task)Call(form, "ChangeAppIconAndApply", Tile(form, app).Entry, images[image], true);
            using (Hold(fixture)) {
                await pick("PhotoCraft", "red"); await pick("FilmCraft", "blue");
                Call(form, "RequestExternalStop"); await Task.Delay(300); refused = !form.IsDisposed && form.Visible && Is(form, "changingIcons") && !Is(form, "leaving");
                // Exit, and then BetterIcon is opened again after all.
                Call(form, "ExitLauncher"); await Task.Delay(100); hides = !form.Visible && !tray.Visible; form.ShowManager(); await Task.Delay(100); comes = form.Visible && tray.Visible;
            }
            await Done(form); await Over(form); await Task.Delay(300); comes &= !form.IsDisposed && form.Visible && Has(link("PhotoCraft")) == "red" && Has(link("FilmCraft")) == "blue";
            using (Hold(fixture)) {
                await pick("PhotoCraft", "gold"); await pick("SoundCraft", "violet"); Call(form, "ExitLauncher"); await Task.Delay(300);
                runs = !form.IsDisposed && !form.Visible && Is(form, "changingIcons"); asked = Asks(form) != null; said = Status(form);
            }
            // It closes by itself now.
            return true;
        });
        Preferences saved = AppUpdateTests.Saved(fixture);
        check(refused, "Setup's request to close is refused while icon changes wait");
        check(hides && comes, "Whoever opens BetterIcon again after Exit, while it still finishes the changes, keeps it (" + hides + ", " + comes + ")");
        check(runs && !asked && Has(link("PhotoCraft")) == "gold" && Has(link("SoundCraft")) == "violet" && saved.AppliedTheme.StartsWith("User/", StringComparison.Ordinal) && saved.AppliedArtwork.ContainsKey("SoundCraft") && File.Exists(saved.AppliedArtwork["SoundCraft"]),
            "Exit hides the window at once and ends BetterIcon after the changes, which are complete and saved then (" + runs + ", " + asked + "; " + Has(link("PhotoCraft")) + " " + Has(link("SoundCraft")) + "; " + said + ")");
        // However long they take, BetterIcon notes them before it ends: ten seconds, here one, are only for the lists that take them in.
        bool stays = false; object usual = null; string again = null; Func<LauncherForm, Task> begin = async form => {
            await Open(form); usual = Field(form, "leavingWait"); AppUpdateTests.Set(form, "leavingWait", 1000); await (Task)Call(form, "ChangeAppIconAndApply", Tile(form, "PhotoCraft").Entry, images["green"], true);
            await AppUpdateTests.Until(() => ((Array)Field(form, "iconsNow")).Length == 1, 20); await (Task)Call(form, "ChangeAppIconAndApply", Tile(form, "SoundCraft").Entry, images["red"], true); Call(form, "ExitLauncher"); await Task.Delay(2500);
            stays = !form.IsDisposed && !form.Visible && Is(form, "changingIcons");
        };
        AppUpdateTests.Session(source, fixture, false, async form => { using (Hold(fixture)) await begin(form); return true; }); Preferences late = AppUpdateTests.Saved(fixture);
        check(stays && 10000.Equals(usual) && Has(link("PhotoCraft")) == "green" && Has(link("SoundCraft")) == "red" && late.AppliedTheme != saved.AppliedTheme && new[] { "PhotoCraft", "SoundCraft" }.All(app => late.AppliedArtwork.ContainsKey(app) && File.Exists(late.AppliedArtwork[app])),
            "Changes that take longer than ten seconds are done and noted as well before BetterIcon ends (" + stays + ", " + usual + "; " + Has(link("PhotoCraft")) + " " + Has(link("SoundCraft")) + "; " + (late.AppliedTheme != saved.AppliedTheme) + ")");
        // The copies of the chosen images stayed.
        string copies = Path.Combine(fixture.StateDirectory, "chosen-icons"); bool left = Directory.Exists(copies); fixture.PackSweepDelay = 1;
        AppUpdateTests.Session(source, fixture, false, async form => { await AppUpdateTests.Until(() => !Directory.Exists(copies), 30); again = Shows(form, "PhotoCraft") + " " + Shows(form, "SoundCraft"); return false; });
        check(left && !Directory.Exists(copies) && again == "green red", "The next start removes what such a change left behind, and its tiles are as the shortcuts are (" + left + ", " + Directory.Exists(copies) + ", " + again + ")");
    }

    // The thin bar along the foot of each page.
    static void Bar(string root, string source, Dictionary<string, string> images, Action<bool, string> check)
    {
        FixtureConfig fixture = Fixture(root, "queue-bar");
        AppUpdateTests.Session(source, fixture, false, async form => {
            await Open(form); TabControl pages = (TabControl)Field(form, "pages"); Control bar = (Control)Field(form, "workBar"), big = (Control)Field(form, "loadingPanel");
            Func<Control, Rectangle> on = control => form.RectangleToClient(control.RectangleToScreen(control.ClientRectangle));
            Dictionary<string, Action> show = new Dictionary<string, Action> { { "LauncherFooter", () => { Call(form, "CloseAppSettings", false); pages.SelectedIndex = 0; } }, { "ManageIconsFooter", () => pages.SelectedIndex = 1 }, { "AppSettingsFooter", () => Call(form, "ShowAppSettings") } };
            // The places of everything in the foot, but for the words that change.
            Func<string, string> places = foot => String.Join(" ", form.Controls.Find(foot, true).Single().Controls.Cast<Control>().Where(part => part.Visible && !(part is Label)).Select(part => on(part).ToString()));
            Dictionary<string, string> during = new Dictionary<string, string>(); List<string> wrong = new List<string>(); bool gives, back;
            using (Hold(fixture)) {
                await (Task)Call(form, "ChangeAppIconAndApply", Tile(form, "PhotoCraft").Entry, images["red"], true);
                foreach (var page in show) {
                    page.Value(); Application.DoEvents(); Control foot = form.Controls.Find(page.Key, true).Single(); Rectangle there = on(bar), place = on(foot);
                    if (!bar.Visible || there.Location != place.Location || there.Width != place.Width || there.Height < 3 || there.Height > 5 || form.Controls.GetChildIndex(bar) != 0) wrong.Add(page.Key + ": " + there + " in " + place + " " + bar.Visible);
                    if (foot.Controls.Cast<Control>().Any(part => part.Visible && part.Height > 1 && on(part).IntersectsWith(there))) wrong.Add(page.Key + ": it covers something");
                    during[page.Key] = places(page.Key);
                }
                // An operation that holds the window has its own bar there.
                Call(form, "SetBusy", true, "Working on something..."); gives = big.Visible && !bar.Visible; Call(form, "SetBusy", false, null); back = !big.Visible && bar.Visible;
            }
            string spoken = bar.AccessibleName; await Done(form);
            foreach (var page in show) { page.Value(); Application.DoEvents(); if (bar.Visible || places(page.Key) != during[page.Key]) wrong.Add(page.Key + ": something moved as it went"); }
            show["LauncherFooter"]();
            check(wrong.Count == 0 && spoken == String.Format(One, "PhotoCraft") && !bar.Visible, "While icons change a thin bar runs along the foot of the Launcher, Manage Icons and Settings. It covers no button and no words, nothing moves for it, and it goes at the end (" + String.Join("; ", wrong) + "; " + spoken + ")");
            check(gives && back, "The bar of an operation that holds the window takes its place (" + gives + ", " + back + ")");
            // As on a real PC, where it waits as the loading bar does.
            AppUpdateTests.Set(form, "loadingWait", 100000); using (Hold(fixture)) { await (Task)Call(form, "ChangeAppIconAndApply", Tile(form, "PhotoCraft").Entry, images["blue"], true); await Task.Delay(200); gives = bar.Visible; } await Done(form);
            check(!gives && !((System.Windows.Forms.Timer)Field(form, "workDelay")).Enabled, "Work that is over in a moment shows no bar (" + gives + ")");
            return false;
        });
    }

    // Look now in Settings, held on its way.
    static void LookNow(string root, string source, Dictionary<string, string> images, Action<bool, string> check)
    {
        const string worn = "Craft-Icons-RepairFixture/Worn", come = "Craft-Icons-RepairFixture/New";
        string built = Path.Combine(root, "repair-packs-state"), stand = Directory.CreateDirectory(Path.Combine(root, "queue-worker")).FullName, published = Path.Combine(Directory.CreateDirectory(Path.Combine(stand, "main")).FullName, "published.tsv"), hold = Path.Combine(stand, "hold");
        if (!Directory.Exists(built)) { Console.WriteLine("SKIP Look now beside the window (Test-TrayUI.ps1 made no published pack fixtures)"); return; }
        FixtureConfig fixture = Fixture(root, "queue-look", new Preferences { Theme = worn, AppliedTheme = "" }); SavedDataTests.CopyFolder(built, fixture.StateDirectory); ShortcutScopeTests.Lists(stand, source);
        // The worker is held once it has read the apps and packs: its answer is an old one by the time it comes.
        string wait = ManageIconsTests.StandIn.Single(line => line.Contains("(Has 'hold')")), answer = "-ResponsePath $ResponsePath; $code = $LASTEXITCODE", late = "-ResponsePath \"$ResponsePath.read\"; $code = $LASTEXITCODE\r\n" +
            "if ($action -eq 'RefreshPackCatalog') { [IO.File]::WriteAllText((Join-Path $PSScriptRoot 'read'), ''); " + wait.Trim().Replace("1200", "6000") + " }\r\n[IO.File]::Move(\"$ResponsePath.read\", $ResponsePath)";
        File.WriteAllText(Path.Combine(stand, "BetterIcon.TrayWorker.ps1"), String.Join("\r\n", ManageIconsTests.StandIn.Where(line => line != wait)).Replace(answer, late).Replace("{0}", Path.Combine(source, "BetterIcon.TrayWorker.ps1").Replace("'", "''")));
        // Known until now: the list without New.
        string kept = Path.Combine(fixture.StateDirectory, "pack-catalog", "latest.tsv"), curl = Directory.CreateDirectory(Path.Combine(root, "queue-curl")).FullName, main = new string('7', 40); string[] rows = File.ReadAllLines(kept);
        File.WriteAllLines(published, new[] { main + rows[0].Substring(40) }.Concat(rows.Skip(1))); File.WriteAllLines(kept, rows.Where(row => !row.Contains("/New/")));
        CurlStandIn.Branches(curl, main, File.ReadAllText(Path.Combine(source, "PreviewArtworkRevision.txt")).Trim()); CurlStandIn.Use(curl);
        string read = Path.Combine(stand, "read"), notes = Path.Combine(stand, "asked.txt"); Func<string, string> link = app => Path.Combine(fixture.ShortcutDirectory[0], app + ".lnk");
        AppUpdateTests.Session(stand, fixture, false, async form => {
            await Open(form); Button look = (Button)Field(form, "lookAgainSetting"); Control bar = (Control)Field(form, "workBar"); ComboBox list = Packs(form);
            Call(form, "ShowAppSettings"); Application.DoEvents(); string usual = look.Text; look.Focus(); int packs = list.Items.Count;
            File.Delete(notes); File.WriteAllText(hold, ""); look.PerformClick(); bool begun = await AppUpdateTests.Until(() => File.Exists(read), 60);
            Control[] rest = new[] { "removedPacksSetting", "hotkeySetting", "openAppsSwitch", "launcherSettings", "manageSettings", "apply", "themes", "fileThemes" }.Select(name => (Control)Field(form, name)).ToArray(); bool free = !Is(form, "busy") && rest.All(part => part.Enabled) && !((Control)Field(form, "loadingPanel")).Visible;
            check(begun && free && !look.Enabled && look.Text == "Looking..." && bar.Visible && Status(form) == "Looking for icon packs..." && ((Control)Field(form, "appSettingsStatus")).Text == Status(form), "Look now looks beside the window: only its own button is off, the thin bar runs, and the line says it (" + String.Join(", ", begun, free, look.Enabled, look.Text, bar.Visible) + "; " + Status(form) + ")");
            // A second press, an Apply, an icon change and an open list meanwhile.
            Task second = (Task)Call(form, "LookAgain"), apply = null; bool once = second.IsCompleted; Call(form, "CloseAppSettings", true);
            form.BeginInvoke(new Action(() => apply = (Task)Call(form, "ApplyTheme"))); if (await AppUpdateTests.Until(() => Asks(form) is IconChangeDialog, 60)) Asks(form).DialogResult = DialogResult.OK;
            await AppUpdateTests.Until(() => apply != null && apply.IsCompleted && !Is(form, "busy"), 60); string icon = ShellLink.Read(link("PhotoCraft")).IconPath, by = AppUpdateTests.Saved(fixture).AppliedTheme; string themed = Status(form);
            using (Hold(fixture)) { await (Task)Call(form, "ChangeAppIconAndApply", Tile(form, "FilmCraft").Entry, images["red"], true); free = Status(form) == String.Format(One, "FilmCraft") && Foot(form) == Status(form); }
            await Done(form); await Over(form); string line = Status(form); string applied = AppUpdateTests.Saved(fixture).AppliedTheme; ((TabControl)Field(form, "pages")).SelectedIndex = 1; list.Focus(); list.DroppedDown = true; Application.DoEvents();
            File.Delete(hold); bool stays = await AppUpdateTests.Until(() => Is(form, "listsWait"), 60); await Task.Delay(1000); stays &= Is(form, "listsWait") && list.DroppedDown && list.Items.OfType<ThemeEntry>().All(pack => pack.Id != come) && Is(form, "lookingAgain");
            list.DroppedDown = false; Application.DoEvents(); bool ended = await AppUpdateTests.Until(() => !Is(form, "lookingAgain"), 60); string found = Status(form); Call(form, "ShowAppSettings"); Application.DoEvents(); ended &= look.Enabled && look.Text == usual; Call(form, "CloseAppSettings", true); string[] workers = File.ReadAllLines(notes).Where(line2 => line2 == "RefreshPackCatalog").ToArray();
            check(once && workers.Length == 1, "Pressed twice it looks once (" + String.Join(", ", File.ReadAllLines(notes)) + ")");
            check(free && line == String.Format(BeyondTexts.AppliedOne, "FilmCraft"), "An icon change that begins meanwhile is what the lines name (" + free + "; " + line + ")");
            check(stays && ended && list.Items.OfType<ThemeEntry>().Any(pack => pack.Id == come) && found == "Found 1 new pack.", "A list that is open stays as it is, and has the new packs once it is closed (" + stays + ", " + ended + ", " + list.Items.Count + " from " + packs + "; " + found + ")");
            // What was read before them doesn't take them back.
            check(by == worn && themed == "2 apps have Worn's icons." && icon.StartsWith(Path.Combine(fixture.StateDirectory, "icons"), StringComparison.OrdinalIgnoreCase) && ShellLink.Read(link("PhotoCraft")).IconPath == icon && Tile(form, "PhotoCraft").Entry.RestoreAvailable &&
                Shows(form, "FilmCraft") == "red" && Has(link("FilmCraft")) == "red" && ((Preferences)Field(form, "preferences")).AppliedTheme == applied && list.Items.OfType<ThemeEntry>().Any(pack => pack.Id == applied),
                "What was read before an Apply and an icon change doesn't undo them (" + themed + "; " + Tile(form, "PhotoCraft").Entry.RestoreAvailable + ", " + Shows(form, "FilmCraft") + ", " + Has(link("FilmCraft")) + ")");
            // An app that is added or taken away is read the same way.
            bool held = false; System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer { Interval = 10 }; watch.Tick += delegate { held |= Is(form, "busy"); }; watch.Start(); File.Copy(Path.Combine(root, "PhotoCraft.lnk"), link("GridCraft")); List<string> said = new List<string>(); ((Label)Field(form, "status")).TextChanged += delegate { said.Add(Status(form)); }; await (Task)Call(form, "RefreshInstalledApps"); watch.Stop(); ((TabControl)Field(form, "pages")).SelectedIndex = 0;
            check(!held && Tile(form, "GridCraft") != null && said.Contains("Looking for your apps...") && Status(form) == "", "The apps are read again without holding the window, and the line says so until they are here (" + held + ", " + (Tile(form, "GridCraft") != null) + "; " + String.Join(" | ", said) + ")");
            // The chosen pack isn't on this PC, and comes with the look.
            SavedDataTests.CopyFolder(Path.Combine(root, "repair-packs-source"), Path.Combine(curl, "files")); AppUpdateTests.Set(form, "wantedThemeId", come); await (Task)Call(form, "LookAgain"); string whole = Status(form);
            check(Chosen(form).Id == come && !Chosen(form).NeedsDownload && whole == "No new apps or packs." && Foot(form) == whole, "A look that fetches the chosen pack ends with the same sentence, also on the Launcher (" + Chosen(form).Id + ", " + Chosen(form).NeedsDownload + "; " + whole + "; " + Foot(form) + ")");
            // Another request for the list has ended and hasn't had its turn to say so.
            bool heard = false, stuck = false; AppUpdateTests.Set(form, "packRefresh", Task.FromResult(0));
            using (System.Windows.Forms.Timer turn = new System.Windows.Forms.Timer { Interval = 2500 }) using (new System.Threading.Timer(delegate { if (heard) return; stuck = true; AppUpdateTests.Set(form, "packRefresh", null); }, null, 10000, System.Threading.Timeout.Infinite)) {
                turn.Tick += delegate { AppUpdateTests.Set(form, "packRefresh", null); heard = true; turn.Stop(); }; turn.Start(); await (Task)Call(form, "ReadPacks", true, new AddedApp[0]);
            }
            check(heard && !stuck, "A reading that waits for another request leaves the window its turn (" + heard + ", " + stuck + ")");
            // As after a start that couldn't read them.
            object had = Field(form, "catalog"); AppUpdateTests.Set(form, "catalog", null); second = (Task)Call(form, "LookAgain"); ended = await AppUpdateTests.Until(() => second.IsCompleted, 60); found = Status(form); bool read2 = Field(form, "catalog") != null; if (!read2) AppUpdateTests.Set(form, "catalog", had);
            check(ended && read2 && found == "No new apps or packs.", "Look now reads the apps and packs also where there are none yet (" + ended + ", " + read2 + "; " + found + ")");
            // Something else that is done meanwhile, as the setting for other apps that is turned over, has its own words, and they stay.
            bool went; string turned; using (Form over = new Form { ShowInTaskbar = false }) {
                over.Show(form); second = (Task)Call(form, "LookAgain"); went = await AppUpdateTests.Until(() => Is(form, "listsWait"), 60); await (Task)Call(form, "ToggleBeyond"); turned = Status(form); went &= !second.IsCompleted; over.Close();
            }
            await second; string stayed = Status(form); await (Task)Call(form, "ToggleBeyond");
            check(went && turned == BeyondTexts.TurnedOn && stayed == turned, "A look that ends after something else was done leaves the words about that (" + went + "; " + turned + "; " + stayed + ")");
            return false;
        });
        CurlStandIn.Use(null);
    }
}
