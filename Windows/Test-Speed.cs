// What makes the window quick, counted instead of timed: how often a file is read, a picture decoded or a grid filled, and when.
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
using System.Windows.Forms;
using BetterIcon.Tray;

static class SpeedTests
{
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    static object Field(LauncherForm form, string name) { return AppUpdateTests.Field(form, name); }
    static object Call(LauncherForm form, string name, params object[] arguments) { return AppUpdateTests.Call(form, name, arguments); }
    static IconGridView Grid(LauncherForm form, string name) { return (IconGridView)Field(form, name); }
    static string Status(LauncherForm form) { return ((Label)Field(form, "status")).Text; }
    static bool Ticks(LauncherForm form, string timer) { return ((System.Windows.Forms.Timer)Field(form, timer)).Enabled; }
    static IEnumerable<Control> Inside(Control control) { return control.Controls.Cast<Control>().SelectMany(child => new[] { child }.Concat(Inside(child))); }
    static void Change(FixtureConfig fixture, Action<Preferences> change) { Preferences saved = AppUpdateTests.Saved(fixture); change(saved); File.WriteAllText(Path.Combine(fixture.StateDirectory, "tray-preferences.json"), AppUpdateTests.Json.Serialize(saved)); }
    static string Picture(string path, Color ink, int side)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using (Bitmap art = new Bitmap(side, side)) using (Graphics canvas = Graphics.FromImage(art)) { canvas.Clear(ink); art.Save(path); }
        return path;
    }
    const string Pop = "Craft-Icons-Zach/Pop", Documents = "Craft-Icons-Komplett/Standard";
    static readonly Point Middle = new Point(Screen.PrimaryScreen.WorkingArea.Width / 2, Screen.PrimaryScreen.WorkingArea.Height / 2);

    public static void Run(string root, string source, Action<bool, string> check)
    {
        List<string> loaded = new List<string>(); AppDomain.CurrentDomain.AssemblyLoad += (sender, e) => { lock (loaded) loaded.Add(e.LoadedAssembly.GetName().Name); };
        FixtureConfig fixture = LauncherEyeTests.Fixture(root, "speed", new string[0]);
        fixture.SavedCatalog = true; File.WriteAllText(fixture.ConfigPath, AppUpdateTests.Json.Serialize(fixture));
        Change(fixture, saved => { saved.Theme = Pop; saved.FileTheme = Documents; saved.AppliedTheme = ThemeEntry.DefaultThemeId; });
        AppUpdateTests.Session(source, fixture, true, async form => {
            Decoding(form, Path.Combine(root, "speed-artwork"), check);
            // A pack of the user's own for the starts below, with an icon that can't be drawn although its file looks whole.
            ThemeEntry own = ((PackLibrary)Field(form, "library")).Save("Half lost", new Dictionary<string, string> { { "PhotoCraft", Picture(Path.Combine(root, "speed-own", "one.png"), Color.Red, 300) }, { "FilmCraft", Picture(Path.Combine(root, "speed-own", "two.png"), Color.Blue, 300) } }, null);
            string lost = own.Icons.Single(icon => icon.Application == "FilmCraft").Path; byte[] bytes = File.ReadAllBytes(lost); bytes[25] = 9; File.WriteAllBytes(lost, bytes);
            ownPack = own.Id;
            await Task.Yield();
            return false;
        });
        Packs(Path.Combine(root, "speed-packs"), check);
        Starts(source, fixture, check);
        AppUpdateTests.Session(source, fixture, false, async form => {
            await Clicks(form, check);
            await Sizes(form, fixture, check);
            await MenusAndSettings(form, check);
            await Looking(form, fixture, check);
            Records(form, fixture, check);
            await Changed(form, check);
            return false;
        });
        // With the look after app updates, which goes by a clock.
        fixture.AutomaticReconcile = true;
        AppUpdateTests.Session(source, fixture, false, async form => {
            await Hidden(form, check);
            return false;
        });
        fixture.AutomaticReconcile = false;
        // A sample picture was read (Hidden), and one was as Manage Icons opened.
        bool carried; lock (loaded) carried = loaded.Contains("SixLabors.ImageSharp");
        check(!carried || !WebpArtwork.SystemDecoderAvailable, "The sample pictures of the pack lists are decoded by Windows where it can, without the library BetterIcon carries for the others");
        RealProgram(source, fixture, check);
    }
    static string ownPack;

    // A pack's images are read, converted, drawn to see that they can be and written several at a time, and each is drawn once.
    static void Packs(string folder, Action<bool, string> check)
    {
        string[] apps = { "PhotoCraft", "FilmCraft", "SoundCraft", "VectorCraft", "FontCraft", "GridCraft" }; PackLibrary library = new PackLibrary(Path.Combine(folder, "packs"));
        Dictionary<string, string> art = apps.Select((app, at) => new { app, path = Picture(Path.Combine(folder, app + ".png"), Color.FromArgb(40 * at, 90, 200), 300) }).ToDictionary(one => one.app, one => one.path);
        // Whole from outside, and no picture all the same, with the length and the time it had.
        Action<string> spoil = path => { DateTime time = File.GetLastWriteTimeUtc(path); byte[] bytes = File.ReadAllBytes(path); bytes[25] = 9; File.WriteAllBytes(path, bytes); File.SetLastWriteTimeUtc(path, time); };
        Func<ThemeEntry, string, string> file = (from, app) => from.Icons.Single(icon => icon.Application == app).Path; Func<ThemeEntry, Dictionary<string, string>> own = from => from.Icons.ToDictionary(icon => icon.Application, icon => icon.Path);
        // An image that can't be drawn raises an error each time it is looked at.
        int tries = 0, now = 0, most = 0, wanted = Math.Max(1, Math.Min(3, Environment.ProcessorCount - 1)); object gate = new object();
        EventHandler<System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs> refused = (sender, e) => {
            if (!(e.Exception is ArgumentException) || new StackTrace().GetFrames().Count(frame => frame.GetMethod().Name == "ValidateImage") != 1) return;
            lock (gate) { tries++; most = Math.Max(most, ++now); }
            SpinWait.SpinUntil(() => { lock (gate) return most >= wanted; }, 2000); Thread.Sleep(50);
            lock (gate) now--;
        };
        Func<Action, int> looked = act => { tries = most = 0; AppDomain.CurrentDomain.FirstChanceException += refused; try { act(); } finally { AppDomain.CurrentDomain.FirstChanceException -= refused; } return tries; };
        ThemeEntry whole = library.Save("Whole", art, null), pack = library.Save("Quick", art, null);
        spoil(file(pack, "FilmCraft")); int same0 = looked(() => pack = library.Save("Quick", own(pack), pack.LibraryId));
        File.SetLastWriteTimeUtc(file(pack, "FilmCraft"), DateTime.UtcNow.AddMinutes(-9)); int changed = looked(() => pack = library.Save("Quick", own(pack), pack.LibraryId));
        check(same0 == 0 && changed == 1, "An image of the pack's own that was drawn once isn't drawn again at each save, and is once its file has changed (" + same0 + ", " + changed + ")");
        string said = null; foreach (string path in art.Values) spoil(path);
        looked(() => { try { library.Save("Spoiled", art, null); } catch (IOException error) { said = error.Message; } });
        check(most == wanted && said != null && said.StartsWith("PhotoCraft: ", StringComparison.Ordinal), "New images are looked at " + wanted + " at a time, and the first that can't be drawn is named, as one after the other (" + tries + " tries, " + most + " at once; " + said + ")");
        // A PNG is packed as it is, and what comes out is what went in.
        string zip = Path.Combine(folder, "Whole.zip"); library.Export(whole, zip); bool same = true, stored = true;
        using (System.IO.Compression.ZipArchive packed = System.IO.Compression.ZipFile.OpenRead(zip)) foreach (var entry in packed.Entries.Where(one => one.Name.EndsWith(".png", StringComparison.Ordinal))) {
            using (MemoryStream bytes = new MemoryStream()) using (Stream input = entry.Open()) { input.CopyTo(bytes); same &= bytes.ToArray().SequenceEqual(File.ReadAllBytes(file(whole, Path.GetFileNameWithoutExtension(entry.Name)))); }
            stored &= entry.CompressedLength >= entry.Length;
        }
        check(same && stored, "An exported pack holds its PNG images as they are, without packing them again (" + same + ", " + stored + ")");
        MethodInfo each = typeof(LauncherForm).Assembly.GetType("BetterIcon.Tray.SideBySide").GetMethod("Each"); List<int> done = new List<int>(); Exception thrown = null, late = new IOException("the second"), early = new IOException("the seventh");
        try { each.Invoke(null, new object[] { 9, 4, (Action<int>)(at => { if (at == 2) { Thread.Sleep(150); throw late; } if (at == 7) throw early; lock (gate) done.Add(at); }) }); } catch (TargetInvocationException error) { thrown = error.InnerException; }
        check(thrown == late && done.Contains(0) && done.Contains(1), "Of several errors in work side by side the first in the order is told, itself (" + (thrown == null ? "none" : thrown.Message) + ")");
    }

    // A start in the tray from the kept apps and packs: only the Launcher is made, whose keys open it. Manage Icons follows once the
    // window was shown, and at the latest as its tab opens.
    static void Starts(string source, FixtureConfig fixture, Action<bool, string> check)
    {
        Change(fixture, saved => saved.IconSize = 512);
        AppUpdateTests.Session(source, fixture, true, async form => {
            IconGridView apps = Grid(form, "apps"), pack = Grid(form, "packPreview"), files = Grid(form, "filePreview"); TabPage launcher = (TabPage)Field(form, "launcherPage"), manage = (TabPage)Field(form, "settingsPage");
            int tiles = apps.Items.Count; bool waits = pack.Items.Count == 0 && files.Items.Count == 0 && !form.Visible;
            bool sized = ((Preferences)Field(form, "preferences")).IconSize == 512 && AppUpdateTests.Saved(fixture).IconSize == 512;
            Size ready = apps.Size; bool windows = Inside(launcher).All(control => control.IsHandleCreated);
            form.ShowAtCursor(Middle); Size shown = apps.Size;
            check(tiles == 24 && waits && windows && ready == shown, "A start in the tray draws the Launcher's apps alone, whose controls have their windows and places before it is shown (" + tiles + " apps; " + pack.Items.Count + " and " + files.Items.Count + " icons in Manage Icons; " + ready + ", shown " + shown + ")");
            bool ticks = Ticks(form, "manageReady"); form.Hide(); bool still = !Ticks(form, "manageReady"); await Task.Delay(500); bool later = pack.Items.Count == 0;
            form.ShowAtCursor(Middle); bool came = await AppUpdateTests.Until(() => (bool)Field(form, "manageIsReady"), 30);
            check(ticks && still && later && came && !manage.Visible && pack.Items.Count == 24 && files.Items.Count == 14 && Inside(manage).Where(control => !(control is TextBox)).All(control => control.IsHandleCreated) && !Ticks(form, "manageReady"),
                "Once the Launcher is shown Manage Icons gets ready behind it, and not while the window is hidden (" + String.Join(", ", ticks, still, later, came) + "; " + pack.Items.Count + " and " + files.Items.Count + " icons)");
            sized &= ((Preferences)Field(form, "preferences")).IconSize == 512;
            check(sized, "The saved icon size stays while the larger artwork of Manage Icons isn't known yet");
            return false;
        });
        // The tray icon opens Manage Icons where that is the larger page. A pack whose artwork is damaged is told of as it is drawn.
        Change(fixture, saved => { saved.IconSize = 48; saved.Theme = ownPack; saved.ManageWindowSize = new Size(1100, 800); });
        AppUpdateTests.Session(source, fixture, true, form => {
            IconGridView pack = Grid(form, "packPreview"), files = Grid(form, "filePreview"); string before = Status(form); int waiting = pack.Items.Count + files.Items.Count;
            form.ToggleAboveTray(Middle);
            check(form.Visible && ((TabControl)Field(form, "pages")).SelectedTab == Field(form, "settingsPage") && waiting == 0 && pack.Items.Count == 1 && files.Items.Count == 14 && before == "" && Status(form).Contains("FilmCraft"),
                "Opened from the tray icon at once, Manage Icons is complete and says what its pack leaves out (" + pack.Items.Count + " and " + files.Items.Count + " icons; " + before + " -> " + Status(form) + ")");
            return Task.FromResult(false);
        });
        AppUpdateTests.Session(source, fixture, true, async form => {
            IconGridView pack = Grid(form, "packPreview"), files = Grid(form, "filePreview"); int waiting = pack.Items.Count + files.Items.Count;
            bool came = await AppUpdateTests.Until(() => pack.Items.Count > 0 && files.Items.Count > 0, 30);
            check(waiting == 0 && came && !form.Visible, "Where the tray icon opens Manage Icons, its icons are there some seconds after a start in the tray without the window having been shown");
            return false;
        });
        Change(fixture, saved => { saved.Theme = Pop; saved.ManageWindowSize = Size.Empty; });
        // Settings lies over Manage Icons, and takes its size alone. Whichever way leads there next finds the icons.
        AppUpdateTests.Session(source, fixture, true, form => {
            IconGridView pack = Grid(form, "packPreview"), files = Grid(form, "filePreview"); TabControl pages = (TabControl)Field(form, "pages"); Control settings = (Control)Field(form, "appSettingsView");
            Func<int> drawn = () => pack.Items.Count + files.Items.Count; List<int> counts = new List<int>();
            Call(form, "ShowAppSettings"); bool open = form.Visible && settings.Visible; counts.Add(drawn());
            Call(form, "CloseAppSettings", true); bool back = !settings.Visible && pages.SelectedTab == Field(form, "launcherPage"); counts.Add(drawn());
            Call(form, "ShowAppSettings"); open &= settings.Visible; counts.Add(drawn());
            Call(form, "ShowSettings"); bool manage = !settings.Visible && pages.SelectedTab == Field(form, "settingsPage"); counts.Add(drawn());
            check(open && back && manage && counts.SequenceEqual(new[] { 0, 0, 0, 38 }), "Settings opened at once after a start draws none of the icons beneath it, and they are there as Manage Icons opens (" + String.Join(", ", counts) + "; " + String.Join(", ", open, back, manage) + ")");
            return Task.FromResult(false);
        });
    }

    // A click on an app. The native list, which says so half a second later, is not waited for and opens nothing more.
    static async Task Clicks(LauncherForm form, Action<bool, string> check)
    {
        IconGridView grid = Grid(form, "apps"); int opened = 0; List<string> which = new List<string>();
        form.ShowAtCursor(Middle); await Task.Delay(100);
        EventHandler count = delegate { opened++; which.Add(grid.SelectedItems.Count == 1 ? grid.SelectedItems[0].Text : "none"); };
        grid.ItemActivate += count;
        Func<Point, IntPtr> pack = point => new IntPtr((point.Y << 16) | (point.X & 0xFFFF));
        Func<int, IntPtr> on = index => { Rectangle icon = grid.GetItemRect(index, ItemBoundsPortion.Icon); return pack(new Point(icon.Left + icon.Width / 2, icon.Top + icon.Height / 2)); };
        // The native list waits in its own loop until the button comes up, which is on its way by then.
        Action<int, IntPtr> press = (message, place) => { PostMessage(grid.Handle, 0x0202, IntPtr.Zero, place); SendMessage(grid.Handle, message, new IntPtr(1), place); };
        Func<Task> over = () => Task.Delay(SystemInformation.DoubleClickTime + 300);
        press(0x0201, on(3)); int atOnce = opened; await over(); int later = opened;
        opened = 0; press(0x0201, on(4)); press(0x0203, on(4)); await over(); int twice = opened;
        opened = 0; which.Clear(); press(0x0201, on(5)); press(0x0201, on(6)); await over(); string two = String.Join(", ", which); string wanted = grid.Items[5].Text + ", " + grid.Items[6].Text;
        check(atOnce == 1 && later == 1 && twice == 1 && two == wanted, "An app answers a click as the button comes up, once, and a double-click opens it once (" + String.Join(", ", atOnce, later, twice) + "; " + two + ")");
        // A press that is drawn away from the app, with the apps in their order and with some filtered out, when none can be moved.
        opened = 0; Action<IntPtr, IntPtr> drag = (from, to) => { PostMessage(grid.Handle, 0x0200, new IntPtr(1), to); PostMessage(grid.Handle, 0x0202, IntPtr.Zero, to); SendMessage(grid.Handle, 0x0201, new IntPtr(1), from); };
        Call(form, "SetFilter", "craft"); drag(on(2), on(6)); await over(); int filtered = opened; Call(form, "SetFilter", "");
        grid.InputBlocked = true; press(0x0201, on(3)); await over(); grid.InputBlocked = false;
        check(filtered == 0 && opened == 0, "A press that is dragged away opens nothing, and neither does one while the Launcher takes none (" + filtered + ", " + opened + ")");
        grid.ItemActivate -= count;
    }

    // A new icon size: the icons are made once for it, the tab that isn't seen waits until it opens, and the size is saved once it stands.
    static async Task Sizes(LauncherForm form, FixtureConfig fixture, Action<bool, string> check)
    {
        IconGridView apps = Grid(form, "apps"), pack = Grid(form, "packPreview"), files = Grid(form, "filePreview"); TabControl pages = (TabControl)Field(form, "pages"); Label status = (Label)Field(form, "status");
        string settings = Path.Combine(fixture.StateDirectory, "tray-preferences.json");
        if (!form.Visible) form.ShowAtCursor(Middle); await AppUpdateTests.Until(() => (bool)Field(form, "manageIsReady"), 30); pages.SelectedIndex = 0; await Task.Delay(500);
        Func<int> saved = () => AppUpdateTests.Saved(fixture).IconSize; Action<int> wheel = steps => SendMessage(apps.Handle, 0x020A, new IntPtr((steps * 120 << 16) | 8), IntPtr.Zero);
        Func<Bitmap[]> icons = () => (Bitmap[])apps.GetType().GetField("scaled", Any).GetValue(apps);
        int from = saved(), other = pack.IconSize; status.Text = "Something else was said.";
        wheel(1); int first = saved(); await Task.Delay(100); wheel(1); int second = saved(); int size = apps.IconSize; Bitmap[] made = icons();
        bool waits = pack.IconSize == other && files.IconSize == other; string said = status.Text; await Task.Delay(700); int stood = saved();
        check(size == from + 16 && first == from && second == from && stood == size && said == "Something else was said." && status.Text == said, "The icon size is saved once it has stood for a moment, not at each step of the wheel, and nothing is said of it (" + String.Join(", ", from, first, second, stood) + "; " + status.Text + ")");
        // What is painted is each app's artwork at this size, made once.
        int apart = 0, drawn = 0; bool ready; Color back = apps.BackColor; apps.Refresh(); apps.Refresh(); List<Bitmap> artwork = (List<Bitmap>)Field(form, "appArtwork"); MethodInfo fit = typeof(LauncherForm).Assembly.GetType("BetterIcon.Windows.ArtworkScale", true).GetMethod("Fit");
        using (Bitmap painted = new Bitmap(apps.Width, apps.Height)) {
            apps.DrawToBitmap(painted, apps.ClientRectangle);
            foreach (int index in new[] { 0, 1, 2 }) using (Bitmap expected = (Bitmap)fit.Invoke(null, new object[] { artwork[apps.Items[index].ImageIndex], size })) {
                Rectangle icon = apps.GetItemRect(index, ItemBoundsPortion.Icon); int left = icon.Left + (icon.Width - size) / 2, top = icon.Top + (icon.Height - size) / 2;
                for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) {
                    Color ink = expected.GetPixel(x, y), seen = painted.GetPixel(left + x, top + y); Func<int, int, int> over = (one, under) => (one * ink.A + under * (255 - ink.A) + 127) / 255; if (ink.A > 0) drawn++;
                    apart = Math.Max(apart, Math.Max(Math.Abs(seen.R - over(ink.R, back.R)), Math.Max(Math.Abs(seen.G - over(ink.G, back.G)), Math.Abs(seen.B - over(ink.B, back.B)))));
                }
            }
            // A mark in the picture that was made shows: nothing is scaled as it is painted.
            Rectangle marked = apps.GetItemRect(0, ItemBoundsPortion.Icon); using (Graphics mark = Graphics.FromImage(made[apps.Items[0].ImageIndex])) mark.Clear(Color.Magenta);
            apps.DrawToBitmap(painted, apps.ClientRectangle); ready = painted.GetPixel(marked.Left + marked.Width / 2, marked.Top + marked.Height / 2).ToArgb() == Color.Magenta.ToArgb();
        }
        check(apart <= 2 && drawn > size * size && ready && icons() == made && made.Length == 24 && made.All(icon => icon.Width == size), "The Launcher paints its icons as they were made for this size, once (a color is off by " + apart + " at most, " + drawn + " pixels; " + ready + ")");
        pages.SelectedIndex = 1; bool sized = pack.IconSize == size && files.IconSize == size && apps.IconSize == size; pages.SelectedIndex = 0;
        check(waits && sized, "The icons of the other tab take a new size as it opens, and not before");
        // Hiding the window and work that begins don't leave a size unsaved. Only a size that can't be saved is told of.
        wheel(1); form.Hide(); int hidden = saved(); form.ShowAtCursor(Middle); int shown = apps.IconSize;
        wheel(-1); Call(form, "SetBusy", true, "Working on something..."); int working = saved(); await Task.Delay(600); string busy = status.Text; Call(form, "SetBusy", false, null); int went = apps.IconSize;
        status.Text = ""; string trouble; using (FileStream held = File.Open(settings, FileMode.Open, FileAccess.Read, FileShare.None)) { wheel(1); await Task.Delay(700); trouble = status.Text; }
        wheel(-1); await Task.Delay(700); check(hidden == shown && working == went && busy == "Working on something..." && trouble.Contains("could not be saved") && status.Text == "" && saved() == went,
            "A size is saved as the window hides and before work begins, whose words stay, and one that can't be saved is told of (" + String.Join(", ", hidden, shown, working, went) + "; " + busy + "; " + trouble + ")");
        while (apps.IconSize > from) wheel(-1);
    }

    // After an Apply, a Restore or a reading only the grid whose icons changed is made again.
    static async Task Changed(LauncherForm form, Action<bool, string> check)
    {
        IconGridView apps = Grid(form, "apps"), pack = Grid(form, "packPreview"), files = Grid(form, "filePreview"); Catalog catalog = (Catalog)Field(form, "catalog"); ComboBox list = (ComboBox)Field(form, "themes");
        if (!form.Visible) form.ShowAtCursor(Middle); ((TabControl)Field(form, "pages")).SelectedIndex = 1; list.SelectedItem = list.Items.OfType<ThemeEntry>().First(one => one.Id == Pop); LoadingTests.Wait(form); Call(form, "RenderSelection");
        // What a grid was made of: its items, Windows' list of its icons, and the icons the Launcher draws itself.
        Func<IconGridView, object[]> made = grid => new object[] { grid.Items[0], SendMessage(grid.Handle, 0x1002, IntPtr.Zero, IntPtr.Zero) }; Func<object> drawn = () => apps.GetType().GetField("scaled", Any).GetValue(apps); Func<object[], object[], bool> same = (one, other) => one.SequenceEqual(other);
        // The apps as the worker gives them after a change.
        Func<Task> refresh = () => (Task)Call(form, "RefreshAfterChange", new object[] { AppUpdateTests.Json.Deserialize<AppEntry[]>(AppUpdateTests.Json.Serialize(catalog.Apps)) });
        object[] packBefore = made(pack), filesBefore = made(files); object icons = drawn(); Call(form, "RememberAppliedTheme", list.SelectedItem); await refresh(); bool applied = drawn() != icons, kept = same(made(pack), packBefore) && same(made(files), filesBefore);
        icons = drawn(); await refresh(); bool unchanged = drawn() == icons && catalog.Apps.Contains(((LauncherTile)apps.Items[0]).Entry);
        list.SelectedItem = list.Items.OfType<ThemeEntry>().First(one => one.Name == "Ink"); LoadingTests.Wait(form); bool chosen = !same(made(pack), packBefore) && same(made(files), filesBefore) && drawn() == icons; Call(form, "RememberAppliedTheme", new object[] { null }); Call(form, "RenderApps");
        check(applied && kept && unchanged && chosen, "Only the grid whose icons changed is made again: the Launcher's after an Apply, the pack's as another pack is chosen (" + String.Join(", ", applied, kept, unchanged, chosen) + ")");
        // These apps have no icon of their own now, so BetterIcon's stands in for it, also once another one is chosen.
        Preferences live = (Preferences)Field(form, "preferences"); string style = live.AppIconStyle; MethodInfo standIn = typeof(LauncherForm).GetMethod("FallbackThumbnail", Any);
        Func<bool> stands = () => { Bitmap shown = ((List<Bitmap>)Field(form, "appArtwork"))[0]; using (Bitmap wanted = (Bitmap)standIn.Invoke(null, new object[] { form.Icon, shown.Width })) return Enumerable.Range(0, shown.Width).All(at => shown.GetPixel(at, at) == wanted.GetPixel(at, at)); };
        bool first = stands(); live.AppIconStyle = AppBranding.Styles.First(one => one != style); Call(form, "ApplyAppearance"); bool another = stands(); live.AppIconStyle = style; Call(form, "ApplyAppearance");
        check(first && another && stands(), "BetterIcon's icon in the place of one that an app doesn't have is the one that is chosen, at once (" + first + ", " + another + ", " + stands() + ")");
        // The shortcut is started beside the window, which goes on: what is noted afterwards isn't there yet as the click is over.
        string log = (string)Field(form, "fixtureLog"); Func<int> opened = () => File.ReadAllLines(log).Count(line => line.Contains("\"Opened ")); int before = opened(); Call(form, "Launch", ((LauncherTile)apps.Items[0]).Entry); int atOnce = opened(); bool later = await AppUpdateTests.Until(() => opened() == before + 1, 20);
        check(atOnce == before && later, "The window doesn't wait while Windows starts a shortcut (" + (atOnce - before) + ", " + later + ")");
    }

    // What can be put back is known from the records and the shortcuts they name. Those are read once, and again once they have changed.
    static void Records(LauncherForm form, FixtureConfig fixture, Action<bool, string> check)
    {
        Preferences live = (Preferences)Field(form, "preferences"); string applied = live.AppliedTheme, records = Path.Combine(fixture.StateDirectory, "manifest.json"); string[] links = Directory.GetFiles(fixture.ShortcutDirectory[0], "*.lnk"); Func<string, string> digest = path => (string)typeof(LauncherForm).GetMethod("FileDigest", Any).Invoke(null, new object[] { path });
        ComboBox list = (ComboBox)Field(form, "themes"); object chosen = list.SelectedItem; Control apply = (Control)Field(form, "apply"); byte[] first = File.ReadAllBytes(links[0]); List<FileStream> held = new List<FileStream>();
        try {
            // Every shortcut is as it was before BetterIcon changed it.
            File.WriteAllText(records, AppUpdateTests.Json.Serialize(new { Schema = 2, Entries = links.Select(path => new { Path = path, OriginalHash = digest(path), AppliedHash = "applied" }).ToArray() })); live.AppliedTheme = ThemeEntry.DefaultThemeId;
            if (!form.Visible) form.ShowAtCursor(Middle); ((TabControl)Field(form, "pages")).SelectedIndex = 1; Call(form, "UpdatePackButtons"); bool before = (bool)Call(form, "AnythingChanged", false);
            // One that can't be read counts as changed, so none is read again as long as the answer stays.
            foreach (string path in links) held.Add(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None));
            Call(form, "ReloadPacks", null, null); Call(form, "UpdatePackButtons"); Call(form, "BuildPackMenu", false); Call(form, "SetBusy", true, null); Call(form, "SetBusy", false, null); bool still = (bool)Call(form, "AnythingChanged", false), menu = ((ContextMenuStrip)Field(form, "packMenu")).Items.Cast<ToolStripItem>().Any(item => item.Text.StartsWith("Restore", StringComparison.Ordinal));
            foreach (FileStream one in held) one.Dispose(); held.Clear();
            File.WriteAllBytes(links[0], first.Concat(new byte[] { 0 }).ToArray()); File.WriteAllText(records, File.ReadAllText(records).Replace("\"applied\"", "\"" + digest(links[0]) + "\"")); bool now = (bool)Call(form, "AnythingChanged", false);
            check(!before && !still && !menu && now, "A chosen pack, a menu and an operation that ends read no recorded shortcut again that hasn't changed, and one that has is seen (" + String.Join(", ", before, still, menu, now) + "; " + links.Length + " shortcuts)");
        }
        finally { foreach (FileStream one in held) one.Dispose(); File.WriteAllBytes(links[0], first); File.Delete(records); live.AppliedTheme = applied; Call(form, "UpdatePackButtons"); }
    }

    // While BetterIcon only fetches a pack or looks for apps and packs, the Launcher opens and finds apps and the window can be left. What
    // changes something waits, and while icons are written all of it does.
    static async Task Looking(LauncherForm form, FixtureConfig fixture, Action<bool, string> check)
    {
        IconGridView grid = Grid(form, "apps"); Preferences live = (Preferences)Field(form, "preferences"); TabControl pages = (TabControl)Field(form, "pages"); Control bar = (Control)Field(form, "loadingPanel"); string log = Path.Combine(fixture.StateDirectory, "tray-events.jsonl");
        Func<int> opened = () => File.ReadAllLines(log).Count(line => line.Contains("\"Opened ")); Func<int, IntPtr> on = index => { Rectangle icon = grid.GetItemRect(index, ItemBoundsPortion.Icon); return new IntPtr(((icon.Top + icon.Height / 2) << 16) | (icon.Left + icon.Width / 2)); };
        Func<string, Task<string>> use = async begin => {
            if (!form.Visible) form.ShowAtCursor(Middle); pages.SelectedIndex = 0; Call(form, "SetFilter", ""); await Task.Delay(SystemInformation.DoubleClickTime + 300);
            if (begin == "SetLooking") Call(form, begin, "Downloading a pack..."); else Call(form, begin, true, "Applying the icons...");
            int before = opened(), size = live.IconSize; string[] order = live.AppOrder; bool shown = bar.Visible;
            PostMessage(grid.Handle, 0x0202, IntPtr.Zero, on(2)); SendMessage(grid.Handle, 0x0201, new IntPtr(1), on(2)); bool opens = await AppUpdateTests.Until(() => opened() > before, begin == "SetLooking" ? 20 : 1);
            foreach (char letter in "photo") PostMessage(grid.Handle, 0x0102, new IntPtr(letter), IntPtr.Zero); await Task.Delay(200); bool finds = grid.Items.Count == 1 && grid.Items[0].Text == "PhotoCraft", gone = shown && !bar.Visible;
            SendMessage(grid.Handle, 0x020A, new IntPtr((120 << 16) | 8), IntPtr.Zero); Call(form, "ShowIconMenu", grid, (Point?)new Point(20, 20)); bool menu = ((ContextMenuStrip)Field(form, "iconMenu")).Visible;
            Call(form, "SetFilter", ""); bool back = bar.Visible; Call(form, "ReorderApps", grid.Items[5], 0); bool still = live.IconSize == size && live.AppOrder == order && !menu && !(bool)grid.GetType().GetProperty("CanReorder").GetValue(grid, null) && !((Control)Field(form, "themes")).Enabled && !((Control)Field(form, "launcherSettings")).Enabled;
            bool left = (bool)Call(form, "HandlePopupKey", Keys.Escape) && !form.Visible, waits = form.UseWaitCursor; Call(form, "SetBusy", false, null);
            return String.Join(", ", new[] { opens ? "opens" : null, finds ? "finds" : null, left ? "leaves" : null, gone && back ? "shows what is typed" : null, waits ? "waits" : null, still ? "changes nothing" : "CHANGES" }.Where(word => word != null));
        };
        string looking = await use("SetLooking"), writing = await use("SetBusy");
        check(looking == "opens, finds, leaves, shows what is typed, changes nothing" && writing == "waits, changes nothing", "While BetterIcon only looks or fetches, the Launcher opens and finds apps and can be left, and nothing is changed; while icons are written all of it waits (" + looking + "; " + writing + ")");
        Func<bool> exits = () => TrayTests.TrayMenu(form).Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Exit BetterIcon").Enabled; Call(form, "SetLooking", "Downloading a pack..."); bool meanwhile = exits(); Call(form, "SetBusy", true, "Applying the icons..."); bool held = !exits(); Call(form, "SetBusy", false, null);
        check(meanwhile && held && exits(), "BetterIcon can be ended while it only fetches a pack, however long that takes, and not while icons are written (" + meanwhile + ", " + held + ")");
        // A reading of the apps holds nothing at all. The work that does hold what changes something: a pack that is chosen. One that fails after the window was left, from either tab, is told at the Launcher's foot and on the status line as it is opened again.
        Task read = (Task)Call(form, "RefreshCatalog"); bool reads = !(bool)Field(form, "busy") && !grid.InputBlocked && ((Control)Field(form, "themes")).Enabled && !read.IsCompleted; await AppUpdateTests.Until(() => read.IsCompleted && !(bool)Field(form, "busy"), 120);
        ComboBox list = (ComboBox)Field(form, "themes"); ThemeEntry kept = (ThemeEntry)list.SelectedItem, other = list.Items.OfType<ThemeEntry>().First(pack => pack.Name == "Ink" && pack.Id != kept.Id); ThemeIcon[] icons = other.Icons; Func<Form> told = () => form.OwnedForms.FirstOrDefault(window => window.Visible && window.Text == "BetterIcon");
        foreach (int tab in new[] { 0, 1 }) {
            LoadingTests.ClearThumbnails(form); other.Icons = null; pages.SelectedIndex = tab; if (tab == 0) form.Hide();
            bool fetches; try { list.SelectedItem = other; fetches = (bool)Field(form, "busy") && !grid.InputBlocked; form.Hide(); await AppUpdateTests.Until(() => !(bool)Field(form, "busy"), 60); } finally { other.Icons = icons; }
            await Task.Delay(200); bool quiet = !form.Visible; string failed = ((Control)Field(form, "status")).Text; form.ShowAtCursor(Middle); await Task.Delay(300);
            bool alone = told() == null, tells = failed.Length > 0 && ((Control)Field(form, "status")).Text == failed && (string)Field(form, "launcherResult") == failed.Replace("\r\n", " "); if (told() != null) told().DialogResult = DialogResult.OK;
            check(reads && fetches && quiet && alone && tells && list.SelectedItem == kept, "A pack that can't be fetched after the window was left" + (tab == 0 ? "" : " from Manage Icons") + " doesn't open it, and both lines say so as it is opened again, without a message (" + String.Join(", ", reads, fetches, quiet, alone, tells) + "; " + failed + " | " + ((Control)Field(form, "status")).Text + " | " + Field(form, "launcherResult") + ")");
        }
        // An app that doesn't open meanwhile is told of at the Launcher's foot, which the bar leaves free, and with a message once the window is hidden, which the foot then doesn't repeat.
        AppEntry lost = new AppEntry { Application = "PhotoCraft", Name = "PhotoCraft", Shortcut = Path.Combine(fixture.StateDirectory, "gone.lnk") }; Func<string> foot = () => (string)Field(form, "launcherResult"); Call(form, "ForgetResult", true);
        Call(form, "SetLooking", "Downloading a pack..."); bool barThere = bar.Visible; Call(form, "OpenApp", lost, true); bool said = await AppUpdateTests.Until(() => foot() != null, 20) && foot().StartsWith("This shortcut is no longer", StringComparison.Ordinal), free = !bar.Visible; Call(form, "ForgetResult", true); bool again = bar.Visible;
        form.Hide(); Call(form, "OpenApp", lost, true); bool message = await AppUpdateTests.Until(() => told() != null, 20); if (message) told().DialogResult = DialogResult.OK; await AppUpdateTests.Until(() => told() == null, 20); Call(form, "SetBusy", false, null); form.ShowAtCursor(Middle); bool once = foot() == null;
        check(barThere && said && free && again && message && once, "An app that doesn't open while BetterIcon fetches a pack is told of where it is seen, once: at the Launcher's foot, or with a message while the window is hidden (" + String.Join(", ", barThere, said, free, again, message, once) + ")");
    }

    // The tray menu, the menu of BetterIcon's icon and the Settings page are made or brought up to date as they open, not with each change.
    static async Task MenusAndSettings(LauncherForm form, Action<bool, string> check)
    {
        ContextMenuStrip menu = TrayTests.TrayMenu(form), looks = (ContextMenuStrip)Field(form, "appIconMenu"); ToolStripItem first = menu.Items[0]; Preferences live = (Preferences)Field(form, "preferences");
        Call(form, "ReloadPacks", null, null); Call(form, "SetBusy", true, null); Call(form, "SetBusy", false, null); bool untouched = menu.Items[0] == first;
        live.HiddenApps = new[] { "PhotoCraft" }; Call(form, "RenderApps"); Call(form, "BuildTrayMenu"); menu.Show(Middle);
        ToolStripMenuItem launch = menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Open an app"); int offered = launch.DropDownItems.Count; bool made = menu.Items[0] != first; menu.Close();
        live.HiddenApps = new string[0]; Call(form, "RenderApps"); Call(form, "BuildTrayMenu"); int still = launch.DropDownItems.Count; menu.Show(Middle); int again = menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Open an app").DropDownItems.Count; menu.Close();
        check(untouched && made && offered == 23 && still == 23 && again == 24, "The tray menu is made as it opens, with what is so then, and not at each change (" + String.Join(", ", untouched, made, offered, still, again) + ")");
        if (!form.Visible) form.ShowAtCursor(Middle); ((TabControl)Field(form, "pages")).SelectedIndex = 1; int pictures = looks.Items.Cast<ToolStripItem>().Count(item => item.Image != null);
        Call(form, "ShowAppIconMenu"); int seen = looks.Items.Cast<ToolStripItem>().Count(item => item.Image != null); bool open = looks.Visible; looks.Close(); ((TabControl)Field(form, "pages")).SelectedIndex = 0;
        check(pictures <= 1 && seen == looks.Items.Count && open, "The pictures of BetterIcon's icons are drawn as their menu first opens (" + pictures + ", then " + seen + " of " + looks.Items.Count + ")");
        Call(form, "EnsureAppSettings"); System.Collections.IDictionary rows = (System.Collections.IDictionary)Field(form, "appSettingsRows"); int late = 0; foreach (object row in rows.Values) ((Label)Of(row, "Hint")).TextChanged += delegate { late++; };
        Call(form, "ShowAppSettings"); int once = late; await Task.Delay(100); Call(form, "CloseAppSettings", true); await Task.Delay(100);
        check(once == 0, "The first time too the Settings page comes on screen with its rows as they are, and isn't laid out there again (" + once + " changed)");
        // Closed, the page is left alone. Open, it follows, and what it covers was not painted on the way. An app of the user's own puts a link into the line of the row with Add app....
        ArtCraftApps.UseCustom(new[] { "An app" });
        CheckBox names = (CheckBox)Of(rows["SwitchToOpenSetting"], "Control");
        bool was = names.Checked, beyond = live.BeyondArtCraft; live.BeyondArtCraft = true; live.SwitchToOpen = !was; Call(form, "BuildTrayMenu"); bool closed = names.Checked == was; PaintSpy spy = new PaintSpy(); spy.AssignHandle(Grid(form, "packPreview").Handle);
        Call(form, "ShowAppSettings"); int painted = spy.Paints; spy.ReleaseHandle(); bool opened = names.Checked == !was; live.SwitchToOpen = was; Call(form, "BuildTrayMenu"); bool follows = names.Checked == was;
        // Each row with a button and a line is as high as the next one, also once another app is added while the page is open.
        Func<int[]> high = () => rows.Values.Cast<object>().Where(row => (bool)Of(row, "Offered") && Of(row, "Control") is Button && ((Label)Of(row, "Hint")).Text.Length > 0).Select(row => ((Control)Of(row, "Panel")).Height).ToArray(); int[] heights = high();
        ArtCraftApps.UseCustom(new[] { "An app", "Another app" }); Call(form, "BuildTrayMenu"); heights = heights.Concat(high()).ToArray(); bool added = (bool)Of(rows["AddedAppsSetting"], "Offered"); Call(form, "CloseAppSettings", true); live.BeyondArtCraft = beyond; ArtCraftApps.UseCustom(null);
        check(closed && opened && follows && painted == 0, "The Settings page is brought up to date as it opens and while it is open, not while it is closed, and the tab it covers isn't painted on the way (" + String.Join(", ", closed, opened, follows, painted) + ")");
        check(added && heights.Length >= 6 && heights.Distinct().Count() == 1, "Its rows with a button are all as high, that of Add app... too (" + String.Join(", ", heights) + ")");
    }
    static object Of(object row, string field) { return row.GetType().GetField(field).GetValue(row); }
    sealed class PaintSpy : NativeWindow { public int Paints; protected override void WndProc(ref Message m) { if (m.Msg == 0x000F) Paints++; base.WndProc(ref m); } }

    // Out of sight: no clock wakes BetterIcon every few seconds, another start is heard all the same, and what was decoded is let go.
    static async Task Hidden(LauncherForm form, Action<bool, string> check)
    {
        IconGridView apps = Grid(form, "apps"); form.ShowAtCursor(Middle); bool shown = !Ticks(form, "letGoTimer"); form.Hide(); await Task.Delay(1500);
        // The first look after app updates is over, what was told at the Launcher's foot is gone, and the apps and packs are kept.
        await AppUpdateTests.Until(() => Field(form, "reapplyTimer") != null && Field(form, "reconcileDue") == null && !(bool)Field(form, "reconciling") && !Ticks(form, "launcherResultTimer") && !Ticks(form, "catalogSaveTimer"), 120); await Task.Delay(300);
        FieldInfo[] clocks = typeof(LauncherForm).GetFields(Any).Where(field => field.FieldType == typeof(System.Windows.Forms.Timer)).ToArray();
        string[] quick = clocks.Where(field => { var clock = (System.Windows.Forms.Timer)field.GetValue(form); return clock != null && clock.Enabled && clock.Interval < 30000; }).Select(field => field.Name).ToArray();
        ((EventWaitHandle)Field(form, "showEvent")).Set(); bool heard = await AppUpdateTests.Until(() => form.Visible, 20); form.Hide();
        check(clocks.Length > 5 && Field(form, "reapplyTimer") != null && quick.Length == 0 && heard, "Hidden, BetterIcon has no clock that ticks every few seconds, and another start still opens its window (" + String.Join(", ", quick) + "; " + heard + ")");
        object cache = Field(form, "thumbnails"), strips = Field(Field(form, "previewStore"), "kept"); Func<long> held = () => Convert.ToInt64(cache.GetType().GetField("bytes", Any).GetValue(cache));
        object pack = ((ComboBox)Field(form, "themes")).Items.OfType<ThemeEntry>().First(one => one.Id == Pop); object store = Field(form, "previewStore"); using (Bitmap sample = (Bitmap)store.GetType().GetMethod("Load").Invoke(store, new object[] { pack, CancellationToken.None })) store.GetType().GetMethod("Remember", Any, null, new[] { typeof(string), typeof(Bitmap) }, null).Invoke(store, new object[] { "a sample", sample });
        long before = held(); int kept = ((System.Collections.ICollection)strips).Count; Bitmap[] icons = (Bitmap[])apps.GetType().GetField("scaled", Any).GetValue(apps); System.Windows.Forms.Timer timer = (System.Windows.Forms.Timer)Field(form, "letGoTimer"); bool waits = timer.Enabled && timer.Interval == 300000;
        Call(form, "LetGo"); long after = held(); int left = ((System.Collections.ICollection)strips).Count; bool over = !timer.Enabled; form.ShowAtCursor(Middle);
        check(shown && waits && over && before > 0 && kept > 0 && after == 0 && left == 0 && apps.Items.Count == 24 && apps.GetType().GetField("scaled", Any).GetValue(apps) == icons && held() == 0,
            "Hidden for five minutes, BetterIcon lets go of the artwork and samples it decoded, and opens with the icons it has, without decoding any again (" + before / 1024 + " KB and " + kept + " samples; " + after + " and " + left + "; " + held() / 1024 + " KB)");
    }
    static object Field(object target, string name) { return target.GetType().GetField(name, Any).GetValue(target); }

    // The program itself: the list of what a start compiles, which the next one compiles beside it, is that of the copy that stays.
    static void RealProgram(string source, FixtureConfig fixture, Action<bool, string> check)
    {
        string program = typeof(LauncherForm).Assembly.Location, list = Path.Combine(fixture.StateDirectory, "tray-start.prof"), options = "--source-folder \"" + source + "\" --config \"" + fixture.ConfigPath + "\"";
        Func<string, Process> start = extra => Process.Start(new ProcessStartInfo(program, extra + options) { UseShellExecute = false }); Func<Process, int, bool> ended = (one, seconds) => { using (one) { if (one.WaitForExit(seconds * 1000)) return true; one.Kill(); return false; } };
        Func<long> size = () => File.Exists(list) ? new FileInfo(list).Length : 0; long before = size(); Process tray = start("--tray ");
        // It is there for another copy once it hears of one.
        EventWaitHandle show; Stopwatch clock = Stopwatch.StartNew(); while (!EventWaitHandle.TryOpenExisting(AppUpdateTests.InstanceName(fixture.ConfigPath) + ".Show", out show) && clock.ElapsedMilliseconds < 30000) Thread.Sleep(50);
        if (show != null) show.Dispose();
        bool second = ended(start(""), 30); long between = size(); bool stopped = ended(start("--stop "), 30), over = ended(tray, 60); long after = size();
        check(second && stopped && over && before == 0 && between == 0 && after > 1000, "The program leaves the next start a list of what it compiled, and another copy that ends at once leaves none (" + String.Join(", ", second, stopped, over) + "; " + before + ", " + between + ", " + after + " bytes)");
    }

    // A grid's artwork: each file is decoded once, several at a time, and handed on, also where the thumbnail cache has no room for
    // it. A PNG that was cut short is refused with one error each time it is tried, so these errors are counted.
    static void Decoding(LauncherForm form, string folder, Action<bool, string> check)
    {
        Directory.CreateDirectory(folder);
        Color[] inks = { Color.Red, Color.Lime, Color.Blue, Color.Yellow, Color.Cyan, Color.Magenta };
        List<string> paths = new List<string>();
        for (int i = 0; i < inks.Length; i++) {
            string whole = Path.Combine(folder, "piece " + i + ".png"), cut = Path.Combine(folder, "cut " + i + ".png");
            using (Bitmap art = new Bitmap(300, 300)) using (Graphics canvas = Graphics.FromImage(art)) { canvas.Clear(inks[i]); art.Save(whole); }
            byte[] bytes = File.ReadAllBytes(whole); File.WriteAllBytes(cut, bytes.Take(bytes.Length / 2).ToArray());
            paths.Add(whole); paths.Add(cut);
        }
        // Two tiles that share a picture, one that can be drawn and one that can't.
        paths.Add(paths[0]); paths.Add(paths[1]);
        Type request = typeof(LauncherForm).GetNestedType("ArtworkRequest", Any);
        System.Collections.IList requests = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(request));
        foreach (string path in paths) { object one = Activator.CreateInstance(request); request.GetField("Path").SetValue(one, path); requests.Add(one); }
        object cache = Activator.CreateInstance(typeof(LauncherForm).Assembly.GetType("BetterIcon.Tray.ThumbnailCache"), new object[] { 1L });
        int tries = 0, now = 0, most = 0; object gate = new object();
        EventHandler<System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs> refused = (sender, e) => {
            if (!(e.Exception is IOException) || !new StackTrace().GetFrames().Any(frame => frame.GetMethod().Name == "TryThumbnail")) return;
            lock (gate) { tries++; most = Math.Max(most, ++now); }
            // Until another one is being decoded as well, or doesn't come.
            SpinWait.SpinUntil(() => { lock (gate) return most > 1; }, 2000);
            lock (gate) now--;
        };
        int[] expected = inks.Concat(inks.Take(1)).Select(ink => ink.ToArgb()).ToArray();
        AppDomain.CurrentDomain.FirstChanceException += refused;
        try {
            using (IDisposable prepared = (IDisposable)typeof(LauncherForm).GetMethod("Prepare", Any).Invoke(null, new object[] { requests, 48, SystemIcons.Application, cache })) {
                List<Bitmap> images = (List<Bitmap>)prepared.GetType().GetField("Images").GetValue(prepared); object sources = prepared.GetType().GetField("Sources").GetValue(prepared);
                Func<bool> right = () => images.Count == paths.Count && images.Where((image, at) => at % 2 == 0).Select(image => image.GetPixel(image.Width / 2, image.Height / 2).ToArgb()).SequenceEqual(expected) && images.Distinct().Count() == images.Count &&
                    tries == inks.Length && (most > 1 || Environment.ProcessorCount == 1);
                bool first = right(); string said = tries + " tries, " + most + " at once";
                tries = most = 0; Call(form, "EnsureArtworkSize", images, sources, 200);
                check(first && right() && images.All(image => image.Width == 256), "A grid's artwork is decoded once for each file, several at a time, and handed on in order where the cache has no room, also for larger icons (" + said + "; then " + tries + " tries, " + most + " at once)");
            }
        }
        finally { AppDomain.CurrentDomain.FirstChanceException -= refused; }
    }
}
