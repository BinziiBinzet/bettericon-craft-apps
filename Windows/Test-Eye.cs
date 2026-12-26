// Hidden apps in the Launcher and the eye that shows them: 24 apps of which four are hidden, as in the design. The apps'
// shortcuts open only a probe, which writes a receipt each time it is opened.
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

static class LauncherEyeTests
{
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(IntPtr window, int which, ref Guid type, [MarshalAs(UnmanagedType.IUnknown)] out object found);
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly string[] Names = { "ArtCraft Launcher", "AniCraft", "CADCraft", "Craft Anything", "DeckCraft", "DesignCraft", "EffectCraft", "FigCraft", "FilmCraft", "FontCraft", "GridCraft", "LightCraft",
        "LoopCraft", "MailCraft", "MaterialCraft", "NoteCraft", "PdfCraft", "PhotoCraft", "SolidCraft", "SoundCraft", "StencilCraft", "TextureCraft", "VectorCraft", "WordCraft" };
    static readonly string[] Four = { "CADCraft", "MailCraft", "NoteCraft", "TextureCraft" };

    static object Field(LauncherForm form, string name) { return AppUpdateTests.Field(form, name); }
    static object Call(LauncherForm form, string name, params object[] arguments) { return AppUpdateTests.Call(form, name, arguments); }
    static ListView Grid(LauncherForm form) { return (ListView)Field(form, "apps"); }
    static EyeToggle Eye(LauncherForm form) { return (EyeToggle)Field(form, "launcherEye"); }
    static string[] Shown(LauncherForm form) { return Grid(form).Items.Cast<ListViewItem>().Select(item => item.Text).ToArray(); }
    static string[] Faint(LauncherForm form) { return Grid(form).Items.Cast<LauncherTile>().Where(tile => tile.Hidden).Select(tile => tile.Text).ToArray(); }
    static LauncherTile Tile(LauncherForm form, string name) { return Grid(form).Items.Cast<LauncherTile>().FirstOrDefault(tile => tile.Text == name); }
    static ToolStripMenuItem[] LaunchItems(LauncherForm form)
    {
        return TrayTests.TrayMenu(form).Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Open an app").DropDownItems.OfType<ToolStripMenuItem>().ToArray();
    }
    static string[] LaunchList(LauncherForm form) { return LaunchItems(form).Select(item => item.Text).ToArray(); }
    static ToolStripMenuItem MenuItem(LauncherForm form) { return (ToolStripMenuItem)Field(form, "hideApp"); }
    static IEnumerable<Control> AllControls(Control parent) { foreach (Control child in parent.Controls) { yield return child; foreach (Control nested in AllControls(child)) yield return nested; } }
    static Point Middle(LauncherForm form, string name) { Rectangle icon = Tile(form, name).GetBounds(ItemBoundsPortion.Icon); return new Point(icon.Left + icon.Width / 2, icon.Top + icon.Height / 2); }
    static IntPtr At(Point point) { return new IntPtr((point.Y << 16) | (point.X & 0xFFFF)); }
    // A click as the mouse makes it: the native list waits in its own loop until the button is up, which is on its way by then.
    static async Task Click(Control control, Point point)
    {
        PostMessage(control.Handle, 0x0200, IntPtr.Zero, At(point)); PostMessage(control.Handle, 0x0201, new IntPtr(1), At(point)); PostMessage(control.Handle, 0x0202, IntPtr.Zero, At(point));
        await Task.Delay(150);
    }
    static Task ClickEye(LauncherForm form) { return Click(Eye(form), new Point(Eye(form).Width / 2, Eye(form).Height / 2)); }
    static async Task Key(Control control, Keys key)
    {
        PostMessage(control.Handle, 0x0100, new IntPtr((int)key), new IntPtr(1)); PostMessage(control.Handle, 0x0101, new IntPtr((int)key), new IntPtr(unchecked((int)0xC0000001)));
        await Task.Delay(120);
    }
    // Past the moment in which a second click is taken for a double-click's.
    static Task Settled() { return Task.Delay(SystemInformation.DoubleClickTime + 80); }
    [DllImport("user32.dll")] static extern IntPtr SetActiveWindow(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr window);
    static Bitmap Picture(Control control) { Bitmap image = new Bitmap(control.Width, control.Height); control.DrawToBitmap(image, new Rectangle(Point.Empty, control.Size)); return image; }
    // What became of the tiles that were used, as the fixture's trace has it: "Opened X" or "Switched to X", each with its time.
    static KeyValuePair<string, DateTime>[] Used(FixtureConfig fixture)
    {
        return File.ReadAllLines(Path.Combine(fixture.StateDirectory, "tray-events.jsonl")).Select(line => (Dictionary<string, object>)AppUpdateTests.Json.DeserializeObject(line))
            .Where(line => ((string)line["Event"]).StartsWith("Opened ", StringComparison.Ordinal) || ((string)line["Event"]).StartsWith("Switched to ", StringComparison.Ordinal))
            .Select(line => new KeyValuePair<string, DateTime>((string)line["Event"], DateTime.Parse((string)line["Utc"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind))).ToArray();
    }
    static string LastUsed(FixtureConfig fixture) { return Used(fixture).Select(one => one.Key).LastOrDefault() ?? "nothing"; }
    // The words in a part of a picture: the places with anything drawn, counted from their first row and column on. How strongly a
    // letter's edges are smoothed differs with what is drawn on, not where they are.
    static HashSet<Point> Ink(Bitmap picture, Rectangle part, Color back)
    {
        List<Point> found = new List<Point>(); part.Intersect(new Rectangle(Point.Empty, picture.Size));
        for (int y = part.Top; y < part.Bottom; y++) for (int x = part.Left; x < part.Right; x++) if (picture.GetPixel(x, y).ToArgb() != back.ToArgb()) found.Add(new Point(x, y));
        int left = found.Select(at => at.X).DefaultIfEmpty(0).Min(), top = found.Select(at => at.Y).DefaultIfEmpty(0).Min();
        return new HashSet<Point>(found.Select(at => new Point(at.X - left, at.Y - top)));
    }
    // The names under the icons that are not drawn whole: each has to look as it does where it has all the room it wants.
    static List<string> CutNames(LauncherForm form, float points)
    {
        ListView grid = Grid(form); Font usual = grid.Font; List<string> cut = new List<string>();
        using (Graphics canvas = grid.CreateGraphics()) grid.Font = new Font(usual.FontFamily, points * 96F / canvas.DpiX);
        try {
            Call(form, "ResizeAppIcons", false); Application.DoEvents(); Size cell = ((IconGridView)grid).GridCellSize;
            const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            foreach (LauncherTile tile in grid.Items) {
                tile.EnsureVisible(); Rectangle icon = tile.GetBounds(ItemBoundsPortion.Icon), room = new Rectangle(icon.Left + (icon.Width - cell.Width) / 2, tile.GetBounds(ItemBoundsPortion.Label).Top, cell.Width, 2 * grid.Font.Height);
                using (Bitmap picture = Picture(grid)) using (Bitmap alone = new Bitmap(room.Width, 3 * grid.Font.Height)) {
                    using (Graphics canvas = Graphics.FromImage(alone)) { canvas.Clear(grid.BackColor); TextRenderer.DrawText(canvas, tile.Text, grid.Font, new Rectangle(Point.Empty, alone.Size), grid.ForeColor, flags); }
                    HashSet<Point> whole = Ink(alone, new Rectangle(Point.Empty, alone.Size), grid.BackColor); int count = whole.Count;
                    whole.SymmetricExceptWith(Ink(picture, room, grid.BackColor));
                    if (count == 0 || whole.Count > count / 20) cut.Add(tile.Text + " at " + points + " (" + whole.Count + " of " + count + ")");
                }
            }
        }
        finally { grid.Font = usual; Call(form, "ResizeAppIcons", false); Application.DoEvents(); }
        return cut;
    }

    internal static FixtureConfig Fixture(string root, string name, string[] hidden)
    {
        FixtureConfig fixture = AppUpdateTests.Fixture(root, name, null);
        foreach (string app in Names) File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(fixture.ShortcutDirectory[0], app + ".lnk"));
        File.WriteAllText(Path.Combine(fixture.StateDirectory, "tray-preferences.json"), AppUpdateTests.Json.Serialize(new Preferences { Hotkey = new HotkeySettings { Enabled = false }, HiddenApps = hidden, IconSize = 64,
            LauncherWindowSize = new Size(1000, 640) }));
        return fixture;
    }

    public static void Run(string root, string source, Action<bool, string> check)
    {
        check(LauncherForm.PlaceShown(new[] { "A", "B", "C", "D" }, new[] { "D", "A", "C" }).SequenceEqual(new[] { "D", "B", "A", "C" }) &&
            LauncherForm.PlaceShown(new[] { "gone", "A", "b", "B", "C" }, new[] { "C", "A", "B" }).SequenceEqual(new[] { "gone", "C", "A", "B" }) && LauncherForm.PlaceShown(new string[0], new string[0]).Length == 0,
            "Apps that change places leave those that are hidden, or not installed, where they are");
        foreach (int size in new[] { 16, 32, 64 }) foreach (bool open in new[] { false, true }) using (Bitmap glyph = EyeToggle.Glyph(open, Color.Black, size)) {
            int drawn = 0, edge = 0;
            for (int x = 0; x < size; x++) for (int y = 0; y < size; y++) if (glyph.GetPixel(x, y).A > 40) { drawn++; if (x == 0 || y == 0 || x == size - 1 || y == size - 1) edge++; }
            if (drawn < size * size / 12 || edge > 0) { check(false, "The eye is drawn whole at " + size + " pixels"); return; }
        }
        FixtureConfig fixture = Fixture(root, "eye", Four);
        string saved = Path.Combine(fixture.StateDirectory, "tray-preferences.json");
        Func<int> opened = () => Directory.GetFiles(root, "launches.txt.*.launched").Length;
        string[] twenty = Names.Except(Four).ToArray();

        AppUpdateTests.Session(source, fixture, false, async form => {
            ListView grid = Grid(form); EyeToggle eye = Eye(form); ToolTip tips = (ToolTip)Field(form, "appearanceTips"); Label status = (Label)Field(form, "status");
            Preferences live = (Preferences)Field(form, "preferences"); ContextMenuStrip iconMenu = (ContextMenuStrip)Field(form, "iconMenu"); TabControl pages = (TabControl)Field(form, "pages");
            // Clicks ask the desktop which window is at their point. Notifications show at the lower right, so the window opens away from there.
            AppUpdateTests.Set(form, "trayAnchor", (Point?)Screen.PrimaryScreen.WorkingArea.Location);
            form.ShowManager(); form.TopMost = true; pages.SelectedIndex = 0; await Task.Delay(200);
            check(Shown(form).SequenceEqual(twenty) && LaunchList(form).SequenceEqual(twenty) && eye.Visible && eye.Enabled && !eye.Checked && tips.GetToolTip(eye) == "Show hidden apps" && ((Control)Field(form, "launcherShortcut")).Text == "Launcher shortcut \u00b7 Off",
                "With four of 24 apps hidden the Launcher and the tray menu show twenty, and the eye is closed beside the written-out shortcut (" + Shown(form).Length + ", " + LaunchList(form).Length + ", " + ((Control)Field(form, "launcherShortcut")).Text + ")");

            // The view only.
            byte[] file = File.ReadAllBytes(saved); ToolStripMenuItem[] menuBefore = LaunchItems(form); Bitmap[] artwork = ((IList<Bitmap>)Field(form, "appArtwork")).ToArray();
            int epoch = (int)Field(form, "catalogEpoch"); ListViewItem[] tiles = ((System.Collections.IEnumerable)Field(form, "appTiles")).Cast<ListViewItem>().ToArray();
            await ClickEye(form);
            bool opens = Shown(form).SequenceEqual(Names) && Faint(form).SequenceEqual(Four) && eye.Checked && tips.GetToolTip(eye) == "Hide hidden apps again" && grid.Focused && grid.SelectedItems.Count == 0;
            await ClickEye(form);
            bool closes = Shown(form).SequenceEqual(twenty) && !eye.Checked;
            for (int turn = 0; turn < 8; turn++) Call(form, "ToggleHiddenApps");
            check(opens && closes && Shown(form).SequenceEqual(twenty), "A click on the eye shows all 24, the hidden ones faintly at their places, and another tucks them away (" + opens + ", " + closes + ")");
            check(File.ReadAllBytes(saved).SequenceEqual(file) && live.HiddenApps.SequenceEqual(Four) && live.AppOrder.Length == 0 && live.IconSize == 64 && LaunchItems(form).SequenceEqual(menuBefore) && (int)Field(form, "catalogEpoch") == epoch &&
                ((IList<Bitmap>)Field(form, "appArtwork")).SequenceEqual(artwork) && ((System.Collections.IEnumerable)Field(form, "appTiles")).Cast<ListViewItem>().SequenceEqual(tiles),
                "The eye changes only what is shown: no choice is saved, the tray menu is not built again, and no app or artwork is read again");

            // What a hidden tile says, and that it opens like any other.
            await ClickEye(form);
            LauncherTile note = Tile(form, "NoteCraft");
            string native = null; object window; Guid accessible = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");
            if (AccessibleObjectFromWindow(grid.Handle, -4, ref accessible, out window) == 0) native = (string)window.GetType().InvokeMember("accName", BindingFlags.GetProperty, null, window, new object[] { note.Index + 1 });
            check(note.ToolTipText.EndsWith("Shift+click opens another window. Hidden from the Launcher: right-click and choose Show in Launcher.", StringComparison.Ordinal) && note.ToolTipText.Contains("Click to open") && Tile(form, "PdfCraft").ToolTipText.Contains("Click to open") && Tile(form, "PdfCraft").ToolTipText.EndsWith(" Right-click to change its icon, restore its own, rename it or hide it. Drag it to another place.", StringComparison.Ordinal) && native == "NoteCraft, hidden" && note.Text == "NoteCraft",
                "An app's tooltip says what can be done with it. That of a hidden one says that a click opens it and how to show it, and assistive technology hears that it is hidden (" + native + "; " + Tile(form, "PdfCraft").ToolTipText + ")");
            await Settled();
            int receipts = opened();
            await Click(grid, Middle(form, "NoteCraft"));
            bool chosen = grid.SelectedItems.Count == 1 && grid.SelectedItems[0].Text == "NoteCraft";
            bool clicked = await AppUpdateTests.Until(() => opened() == receipts + 1, 20);
            await Settled(); await Key(grid, Keys.Enter);
            bool entered = await AppUpdateTests.Until(() => opened() == receipts + 2, 20);
            check(chosen && clicked && entered && LastUsed(fixture) == "Opened NoteCraft", "A hidden app opens like any other while the eye shows it: by a click, and with Enter (" + chosen + ", " + clicked + ", " + entered + ")");
            await Settled(); receipts = opened();
            await Click(grid, Middle(form, "PdfCraft"));
            check(await AppUpdateTests.Until(() => opened() == receipts + 1, 20), "The other apps open as ever while the eye is open");
            // The second click of a double-click, where the first made the apps change places.
            await Task.Delay(2 * SystemInformation.DoubleClickTime); Call(form, "HideApp", Tile(form, "AniCraft").Entry); await Click(grid, Middle(form, "PdfCraft")); await Task.Delay(3 * SystemInformation.DoubleClickTime); bool spared = opened() == receipts + 1;
            Call(form, "ShowHiddenApps", "AniCraft"); await Settled(); await Click(grid, Middle(form, "PdfCraft")); bool later = await AppUpdateTests.Until(() => opened() == receipts + 2, 20); await Task.Delay(2 * SystemInformation.DoubleClickTime);
            // Windows' clock is negative from its 25th day on, for 25 days.
            FieldInfo dropped = grid.GetType().GetField("droppedAt", Instance); dropped.SetValue(grid, unchecked(Environment.TickCount + 100000000));
            await Click(grid, Middle(form, "PdfCraft")); bool old = await AppUpdateTests.Until(() => opened() == receipts + 3, 20);
            check(spared && later && old, "A click right after the apps changed places opens nothing, and a later one does, also when Windows has been running for weeks (" + spared + ", " + later + ", " + old + ")");

            // Its picture.
            form.ShowManager(); if (!eye.Checked) await ClickEye(form);
            SendMessage(grid.Handle, 0x02A3, IntPtr.Zero, IntPtr.Zero); foreach (ListViewItem item in grid.SelectedItems.Cast<ListViewItem>().ToArray()) item.Selected = false;
            check(Contrasts(form, root), "Hidden, both the light and the dark parts of an icon move to the background, and the artwork itself stays as it is");
            await Settled();
            using (Bitmap rest = Picture(grid)) {
                SendMessage(grid.Handle, 0x0200, IntPtr.Zero, At(Middle(form, "NoteCraft")));
                using (Bitmap hover = Picture(grid)) {
                    Rectangle icon = Tile(form, "NoteCraft").GetBounds(ItemBoundsPortion.Icon); Point middle = Middle(form, "NoteCraft"); int size = 64 / 2 - 2, inside = 0, outside = 0;
                    for (int x = icon.Left; x < icon.Right; x++) for (int y = icon.Top; y < icon.Bottom; y++)
                        if (rest.GetPixel(x, y) != hover.GetPixel(x, y)) { if (Math.Abs(x - middle.X) < size && Math.Abs(y - middle.Y) < size) inside++; else outside++; }
                    check(inside == 0 && outside > 60, "Under the pointer a hidden app stays as faint, and a frame marks it (" + inside + " pixels of the icon, " + outside + " around it)");
                }
                SendMessage(grid.Handle, 0x02A3, IntPtr.Zero, IntPtr.Zero);
            }

            // Show in Launcher, by right-click: 21 are left once the eye is closed.
            Call(form, "ShowIconMenu", grid, (Point?)Middle(form, "NoteCraft"));
            bool offers = iconMenu.Visible && MenuItem(form).Available && MenuItem(form).Text == "Show in Launcher" && MenuItem(form).Image != null && !String.IsNullOrEmpty(MenuItem(form).ToolTipText);
            MenuItem(form).PerformClick(); iconMenu.Close(); await Task.Delay(100);
            bool restored = eye.Checked && Shown(form).SequenceEqual(Names) && Faint(form).SequenceEqual(Four.Where(name => name != "NoteCraft")) && LaunchList(form).Length == 21 && LaunchList(form).Contains("NoteCraft") &&
                AppUpdateTests.Saved(fixture).HiddenApps.SequenceEqual(Four.Where(name => name != "NoteCraft")) && status.Text == "NoteCraft is back in the Launcher.";
            Call(form, "ToggleHiddenApps");
            check(offers && restored && Shown(form).Length == 21 && Shown(form).Contains("NoteCraft"), "Show in Launcher on a hidden app brings only that one back, at its place and in the tray menu: 21 are shown once the eye is closed (" + offers + ", " + restored + ")");

            // Hide and show with the keyboard, the eye open. The verb follows the app at each opening.
            Call(form, "ToggleHiddenApps"); grid.Focus();
            Func<string, Task<string>> menuByKey = async name => {
                foreach (ListViewItem item in grid.Items) item.Selected = item.Focused = item.Text == name;
                SendMessage(grid.Handle, 0x007B, grid.Handle, new IntPtr(-1)); await Task.Delay(80);
                return MenuItem(form).Text;
            };
            string first = await menuByKey("CADCraft"); iconMenu.Close(); string second = await menuByKey("DeckCraft");
            MenuItem(form).PerformClick(); iconMenu.Close(); await Task.Delay(80);
            bool faded = eye.Checked && Shown(form).SequenceEqual(Names) && Tile(form, "DeckCraft").Hidden && !LaunchList(form).Contains("DeckCraft") && grid.SelectedItems.Count == 1 && grid.SelectedItems[0].Text == "DeckCraft";
            string third = await menuByKey("DeckCraft");
            // Meanwhile the app is shown again from elsewhere: what the open menu says no longer holds.
            Call(form, "ShowHiddenApps", "DeckCraft"); byte[] before = File.ReadAllBytes(saved); MenuItem(form).PerformClick(); iconMenu.Close(); await Task.Delay(80);
            check(first == "Show in Launcher" && second == "Hide from Launcher" && faded && third == "Show in Launcher" && File.ReadAllBytes(saved).SequenceEqual(before) && !Tile(form, "DeckCraft").Hidden,
                "With the keyboard's menu key too, the menu offers to show a hidden app and to hide another, which fades where it is. A menu left open does nothing once its app has changed (" + first + ", " + second + ", " + faded + ", " + third + ")");

            // Space and Enter on the eye, and what is typed.
            Func<bool> open = () => eye.Checked; List<bool> states = new List<bool>();
            eye.Focus(); await Key(eye, Keys.Space); states.Add(open()); await Key(eye, Keys.Enter); states.Add(open()); await Key(eye, Keys.Enter); states.Add(open());
            Call(form, "SetFilter", "m"); eye.Focus(); await Key(eye, Keys.Space); states.Add(open()); string typed = (string)Field(form, "filterText"); bool kept = eye.Focused; string[] one = Shown(form);
            await Key(eye, Keys.Space); string[] two = Shown(form); string ready = grid.SelectedItems.Count == 1 ? grid.SelectedItems[0].Text : null;
            // Enter held down.
            eye.Focus(); bool held = eye.Checked; for (int repeat = 0; repeat < 3; repeat++) PostMessage(eye.Handle, 0x0100, new IntPtr((int)Keys.Enter), new IntPtr(0x40000001)); await Task.Delay(120); held = held == eye.Checked;
            check(states.SequenceEqual(new[] { false, true, false, true }) && typed == "m" && kept && held, "Space and Enter each turn the eye once while it has the focus, however long they are held, and what was typed stays (" + String.Join(", ", states) + ", \"" + typed + "\")");
            check(one.SequenceEqual(new[] { "MailCraft", "MaterialCraft", "FilmCraft" }) && two.SequenceEqual(new[] { "MaterialCraft", "FilmCraft" }) && ready == "MaterialCraft", "Typed letters look among the hidden apps only while the eye is open, and ready the first app that opens (" + String.Join(", ", one) + " / " + String.Join(", ", two) + " / " + ready + ")");
            Call(form, "ToggleHiddenApps"); Call(form, "SetFilter", "ca"); grid.Focus(); receipts = opened();
            string only = Shown(form).Single() + (grid.SelectedItems.Count == 1 ? " selected" : ""); await Key(grid, Keys.Enter); bool ran = await AppUpdateTests.Until(() => opened() == receipts + 1, 20); string verb = await menuByKey("CADCraft"); iconMenu.Close();
            bool none = !((bool)grid.GetType().GetProperty("CanReorder").GetValue(grid, null));
            check(only == "CADCraft selected" && ran && verb == "Show in Launcher", "When only a hidden app matches, it can be reached for its menu, and Enter opens it");
            bool cleared = (bool)Call(form, "HandlePopupKey", Keys.Escape) && Shown(form).Length == 24 && eye.Checked && form.Visible;
            bool still = !((bool)grid.GetType().GetProperty("CanReorder").GetValue(grid, null));
            string[] order = Shown(form); Call(form, "ReorderApps", grid.Items[5], 0);
            check(cleared && none && still && Shown(form).SequenceEqual(order) && live.AppOrder.Length == 0, "Escape first clears what was typed and leaves the eye open. The apps are not arranged while it is");

            // The place the grid is scrolled to, and the app in focus.
            form.Size = new Size(420, 320); Application.DoEvents(); grid.Focus();
            Tile(form, "SoundCraft").EnsureVisible(); Tile(form, "SoundCraft").Selected = Tile(form, "SoundCraft").Focused = true;
            PropertyInfo scroll = grid.GetType().GetProperty("ScrollTop"); int top = (int)scroll.GetValue(grid, null);
            Call(form, "HideApp", Tile(form, "SoundCraft").Entry);
            bool same = top > 0 && (int)scroll.GetValue(grid, null) == top && grid.SelectedItems.Count == 1 && grid.SelectedItems[0].Text == "SoundCraft";
            Call(form, "ToggleHiddenApps"); bool gone = grid.SelectedItems.Count == 0;
            Call(form, "ShowHiddenApps", "SoundCraft");
            // To the end of the list, which is shorter once the eye is closed.
            Call(form, "ToggleHiddenApps"); grid.Items[grid.Items.Count - 1].EnsureVisible(); int end = (int)scroll.GetValue(grid, null); Call(form, "ToggleHiddenApps");
            Rectangle lastApp = grid.Items[grid.Items.Count - 1].Bounds; bool full = (int)scroll.GetValue(grid, null) <= end && lastApp.Top >= 0 && lastApp.Bottom >= grid.ClientSize.Height / 2;
            check(full, "Closing the eye at the end of the list leaves the end of the shorter list in view (" + end + " to " + scroll.GetValue(grid, null) + ", last app " + lastApp + " in " + grid.ClientSize + ")");
            check(same && gone, "Hiding an app keeps the place the grid is scrolled to and the app in focus. One that leaves is not selected any more (" + top + ", " + same + ", " + gone + ")");

            // While something runs, and when the apps are read again.
            form.Size = new Size(1000, 640); Call(form, "ToggleHiddenApps");
            Call(form, "SetBusy", true, null); bool resting = !eye.Enabled && eye.Checked && Shown(form).Length == 24; Call(form, "ToggleHiddenApps"); bool refused = eye.Checked; Call(form, "SetBusy", false, null);
            form.Size = new Size(420, 320); Application.DoEvents(); Tile(form, "TextureCraft").EnsureVisible(); Tile(form, "TextureCraft").Selected = true; int place = (int)scroll.GetValue(grid, null);
            await (Task)Call(form, "RefreshCatalog");
            bool found = grid.SelectedItems.Count == 1 && grid.SelectedItems[0].Text == "TextureCraft" && place > 0 && (int)scroll.GetValue(grid, null) == place; form.Size = new Size(1000, 640);
            check(resting && refused && found && eye.Enabled && eye.Checked && Shown(form).SequenceEqual(Names) && Faint(form).Length == 3, "The eye rests while BetterIcon is busy. When the apps are read again it stays open, with the same app in focus at the same place (" + found + ")");
            pages.SelectedIndex = 1; Application.DoEvents(); pages.SelectedIndex = 0; Application.DoEvents(); bool over = eye.Checked && Shown(form).Length == 24;
            form.Hide(); form.ShowManager(); await Task.Delay(100);
            check(over && !eye.Checked && Shown(form).Length == 21 && grid.SelectedItems.Count == 0, "The eye stays open while the tabs are switched, and is closed each time the window opens");
            return false;
        });

        // The next start.
        AppUpdateTests.Session(source, fixture, false, async form => {
            ListView grid = Grid(form); EyeToggle eye = Eye(form); ToolTip tips = (ToolTip)Field(form, "appearanceTips"); Label hint = (Label)Field(form, "filterHint"), status = (Label)Field(form, "status");
            Preferences live = (Preferences)Field(form, "preferences");
            AppUpdateTests.Set(form, "trayAnchor", (Point?)Screen.PrimaryScreen.WorkingArea.Location);
            form.ShowManager(); form.TopMost = true; ((TabControl)Field(form, "pages")).SelectedIndex = 0; await Task.Delay(150);
            string[] three = Four.Where(name => name != "NoteCraft").ToArray();
            check(!eye.Checked && eye.Enabled && Shown(form).SequenceEqual(Names.Except(three)) && LaunchList(form).Length == 21, "After a restart the three other apps are still hidden, and the eye is closed");

            // Arranging with hidden apps among the others: A B C D, of which B is hidden, with D moved in front of A.
            Call(form, "ReorderApps", Tile(form, "Craft Anything"), 0);
            string[] full = new[] { "Craft Anything", "ArtCraft Launcher", "CADCraft", "AniCraft" }.Concat(Names.Skip(4)).ToArray();
            bool moved = live.AppOrder.SequenceEqual(full) && Shown(form).Take(3).SequenceEqual(new[] { "Craft Anything", "ArtCraft Launcher", "AniCraft" });
            Call(form, "ToggleHiddenApps"); bool revealed = Shown(form).SequenceEqual(full);
            Call(form, "ShowHiddenApps", "CADCraft"); bool stays = Shown(form).SequenceEqual(full) && LaunchList(form).Take(4).SequenceEqual(full.Take(4));
            check(moved && revealed && stays, "An app moved while others are hidden leaves them at their places, where the eye shows them and where they come back (" + String.Join(", ", live.AppOrder.Take(5)) + ")");

            // An order as 1.36 saved it: only of the apps that were shown then.
            live.HiddenApps = Four; live.AppOrder = Names.Except(Four).Reverse().ToArray(); Call(form, "RenderApps"); string[] asBefore = Shown(form); bool before36 = eye.Checked; if (!eye.Checked) Call(form, "ToggleHiddenApps");
            string[] opened36 = Shown(form); Func<string, string> after = name => opened36[Array.IndexOf(opened36, name) - 1];
            bool near = opened36.Where(name => !Four.Contains(name)).SequenceEqual(asBefore.Where(name => !Four.Contains(name))) && after("CADCraft") == "AniCraft" && after("MailCraft") == "LoopCraft" && after("NoteCraft") == "MaterialCraft" && after("TextureCraft") == "StencilCraft";
            Call(form, "ShowHiddenApps", "MailCraft"); bool put = Shown(form).SequenceEqual(opened36) && AppUpdateTests.Saved(fixture).AppOrder.Length == 24;
            check(near && put, "With an order saved by an earlier version, which leaves out the apps that were hidden, each is shown after the app that usually comes before it, and stays there (" + String.Join(", ", opened36.Take(8)) + ")");
            // An app installed since stands at the end. Hidden, it stays there.
            live.HiddenApps = new string[0]; live.AppOrder = Names.Except(new[] { "AniCraft" }).ToArray(); Call(form, "RenderApps"); bool atEnd = Shown(form).Last() == "AniCraft";
            Call(form, "HideApp", Tile(form, "AniCraft").Entry); Call(form, "RenderApps"); if (!eye.Checked) Call(form, "ToggleHiddenApps");
            check(atEnd && Shown(form).Last() == "AniCraft" && Faint(form).SequenceEqual(new[] { "AniCraft" }), "An app installed after the order was saved keeps its place at the end when it is hidden (" + atEnd + ", " + Shown(form).Last() + ")");
            // Two apps with one name go together.
            AppEntry pdf = Tile(form, "PdfCraft").Entry; Catalog catalog = (Catalog)Field(form, "catalog"); AppEntry[] installed = catalog.Apps;
            live.HiddenApps = new string[0]; live.AppOrder = new string[0]; catalog.Apps = installed.Concat(new[] { new AppEntry { Name = pdf.Name, Application = pdf.Application, Shortcut = pdf.Shortcut, Target = Path.Combine(root, "ArgumentProbe.exe"), Scope = "AllUsers" } }).ToArray();
            Call(form, "RenderApps"); int two = Shown(form).Count(name => name == "PdfCraft"); Call(form, "ReorderApps", Tile(form, "PdfCraft"), grid.Items.Count);
            check(two == 2 && Shown(form).Skip(23).SequenceEqual(new[] { "PdfCraft", "PdfCraft" }), "Two apps with the same name go together to where one of them is let go (" + two + ", " + String.Join(", ", Shown(form).Skip(21)) + ")");

            // Two programs with one name, each with a shortcut of its own: what is chosen for one is its own.
            string here = pdf.Shortcut, there = Path.Combine(root, "Second place", "PdfCraft.lnk"), hereKey = "PdfCraft|" + here, thereKey = "PdfCraft|" + there;
            AppEntry[] twins = installed.Concat(new[] { new AppEntry { Name = "PdfCraft", Application = "PdfCraft", Shortcut = there, Target = Path.Combine(root, "Second place", "ArgumentProbe.exe"), Scope = "AllUsers" } }).ToArray();
            Func<string, LauncherTile> of = shortcut => grid.Items.Cast<LauncherTile>().FirstOrDefault(tile => tile.Entry.Shortcut == shortcut);
            Action<string[], string[], AppEntry[]> set = (hiddenApps, order, apps) => { live.HiddenApps = hiddenApps; live.AppOrder = order; catalog.Apps = apps; Call(form, "RenderApps"); Call(form, "BuildTrayMenu"); if (eye.Checked) Call(form, "ToggleHiddenApps"); };
            set(new string[0], new string[0], twins);
            string[] tileKeys = { (string)Call(form, "TileKey", of(here).Entry), (string)Call(form, "TileKey", of(there).Entry), (string)Call(form, "TileKey", Tile(form, "PhotoCraft").Entry) };
            string[] pdfs = LaunchList(form).Where(text => text.StartsWith("PdfCraft", StringComparison.Ordinal)).ToArray(); string places = null; object reader; Guid readerType = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");
            if (AccessibleObjectFromWindow(grid.Handle, -4, ref readerType, out reader) == 0) places = (string)reader.GetType().InvokeMember("accName", BindingFlags.GetProperty, null, reader, new object[] { of(there).Index + 1 });
            check(tileKeys.SequenceEqual(new[] { hereKey, thereKey, "PhotoCraft" }) && pdfs.Length == 2 && pdfs.Contains("PdfCraft (Second place, shared)") && places == "PdfCraft, Second place" && of(there).Text == "PdfCraft",
                "Two apps of one name are told apart by where they are, in the tray menu and by assistive technology, and each has a key of its own (" + String.Join(" ", tileKeys) + "; " + String.Join(", ", pdfs) + "; " + places + ")");
            Call(form, "HideApp", of(there).Entry); string hiddenOne = status.Text;
            bool alone = live.HiddenApps.SequenceEqual(new[] { thereKey }) && of(there) == null && of(here) != null && LaunchList(form).Count(text => text.StartsWith("PdfCraft", StringComparison.Ordinal)) == 1 && AppUpdateTests.Saved(fixture).HiddenApps.SequenceEqual(new[] { thereKey });
            Call(form, "RenderApps"); Call(form, "ToggleHiddenApps"); bool faintOne = Faint(form).SequenceEqual(new[] { "PdfCraft" }) && of(there).Hidden && !of(here).Hidden;
            // Its menu offers what fits it, and does that to it alone. The one in focus is in focus again when the tiles are made anew.
            Func<string, string> offered = shortcut => { foreach (LauncherTile tile in grid.Items) tile.Selected = tile.Focused = tile == of(shortcut); Call(form, "ShowIconMenu", grid, null); string text = MenuItem(form).Text; ((ContextMenuStrip)Field(form, "iconMenu")).Close(); return text; };
            string menus = offered(here) + "|" + offered(there) + "|" + offered(here) + "|" + offered(there); Call(form, "HideOrShowTarget"); bool againBoth = live.HiddenApps.Length == 0 && of(there) != null && !of(there).Hidden;
            Call(form, "RenderApps"); bool focused = grid.SelectedItems.Count == 1 && ((LauncherTile)grid.SelectedItems[0]).Entry.Shortcut == there;
            check(menus == "Hide from Launcher|Show in Launcher|Hide from Launcher|Show in Launcher" && focused, "The menu of one of two apps with the same name is about that one, and the one in focus stays in focus (" + menus + ", " + focused + ")");
            check(alone && faintOne && againBoth && hiddenOne == "PdfCraft is hidden from the Launcher. The eye beside Settings still shows it." && status.Text == "PdfCraft is back in the Launcher.", "One of two apps with the same name is hidden and shown alone, and the status line says its name (" + alone + ", " + faintOne + ", " + againBoth + ", " + hiddenOne + ")");
            // Hidden by the name alone, as an earlier version saved it, both are. One comes back, and the other stays hidden, by its own key.
            set(new[] { "MailCraft", "PdfCraft" }, new string[0], twins); bool byName = of(here) == null && of(there) == null;
            Call(form, "ToggleHiddenApps"); Call(form, "ShowHiddenApps", hereKey); bool oneBack = live.HiddenApps.SequenceEqual(new[] { "MailCraft", thereKey }) && !of(here).Hidden && of(there).Hidden;
            // The other is no longer installed: the name is one app's again, and what was saved for it by its key still holds.
            set(new[] { hereKey }, new[] { "WordCraft", hereKey }, installed); bool stillHidden = of(here) == null; Call(form, "ToggleHiddenApps"); bool stillFirst = Shown(form).Take(2).SequenceEqual(new[] { "WordCraft", "PdfCraft" });
            Call(form, "ShowHiddenApps", (string)Call(form, "TileKey", of(here).Entry));
            check(byName && oneBack && stillHidden && stillFirst && live.HiddenApps.Length == 0, "A name hidden by an earlier version hides both, and one of them can be shown alone; what is saved for one holds when it is the only one again (" + byName + ", " + oneBack + ", " + stillHidden + ", " + stillFirst + ")");
            // An order saved by names: one moves, and the other keeps the place both had.
            set(new string[0], Names, twins); int place = of(here).Index; bool beside = of(there).Index == place + 1;
            Call(form, "ReorderApps", of(there), 0);
            check(beside && of(there).Index == 0 && of(here).Index == place + 1 && live.AppOrder.Length == 25 && live.AppOrder[0] == thereKey && live.AppOrder.Contains(hereKey) && !live.AppOrder.Contains("PdfCraft"), "One of two apps with the same name is moved alone (" + beside + ", " + String.Join(", ", live.AppOrder.Take(3)) + ")");

            // One program with two shortcuts whose names differ in a space is one tile. 1.41 had a tile for each, and one of them hidden as the other's double.
            AppEntry[] doubled = installed.Concat(new[] { new AppEntry { Name = "Pdf Craft", Application = "PdfCraft", Shortcut = Path.Combine(root, "Second place", "Pdf Craft.lnk"), Target = pdf.Target, Arguments = pdf.Arguments, Scope = "CurrentUser" } }).ToArray();
            set(new[] { "Pdf Craft" }, new string[0], doubled);
            check(Shown(form).SequenceEqual(Names) && LaunchList(form).Length == 24 && !eye.Enabled, "An app whose double was hidden in an earlier version stays in the Launcher now that both are one tile (" + Shown(form).Length + ", " + LaunchList(form).Length + ")");
            Call(form, "HideApp", of(here).Entry); string[] hidesBoth = live.HiddenApps; bool nowHidden = of(here) == null && LaunchList(form).Length == 23; Call(form, "ToggleHiddenApps"); Call(form, "ShowHiddenApps", (string)Call(form, "TileKey", of(here).Entry));
            check(nowHidden && hidesBoth.SequenceEqual(new[] { "Pdf Craft", "PdfCraft" }) && live.HiddenApps.Length == 0 && Shown(form).SequenceEqual(Names), "Such an app is hidden, and comes back, by both names (" + nowHidden + ", " + String.Join(", ", hidesBoth) + ")");
            catalog.Apps = installed; live.HiddenApps = new[] { "MailCraft", "TextureCraft" }; live.AppOrder = full; Call(form, "RenderApps"); if (!eye.Checked) Call(form, "ToggleHiddenApps");

            // Showing an app and Reset are apart from each other.
            Call(form, "ResetAppOrder"); bool onlyOrder = live.AppOrder.Length == 0 && live.HiddenApps.Length == 2;
            Call(form, "ReorderApps", grid.Items[0], 2); // Refused: the eye is open.
            Call(form, "ToggleHiddenApps"); Call(form, "ReorderApps", Tile(form, "AniCraft"), 0); string[] arranged = live.AppOrder;
            Call(form, "ShowHiddenApps", "MailCraft"); Call(form, "ShowHiddenApps", "TextureCraft");
            check(onlyOrder && arranged.Length == 24 && live.AppOrder.SequenceEqual(arranged) && live.HiddenApps.Length == 0 && Shown(form).Length == 24, "Showing the hidden apps leaves the order alone, and Reset leaves the hidden apps hidden");
            Panel foot = (Panel)Field(form, "launcherFooter");
            typeof(Control).GetMethod("OnMouseMove", Instance).Invoke(foot, new object[] { new MouseEventArgs(MouseButtons.None, 0, eye.Left + 5, eye.Top + 5, 0) }); string over = tips.GetToolTip(foot);
            typeof(Control).GetMethod("OnMouseMove", Instance).Invoke(foot, new object[] { new MouseEventArgs(MouseButtons.None, 0, 1, 1, 0) });
            check(!eye.Enabled && !eye.Checked && eye.Visible && over == "No hidden apps" && tips.GetToolTip(foot) == "", "With no hidden app the eye stays in its place, closed and at rest, and says so");

            // The last hidden app comes back while the eye is open.
            Call(form, "HideApp", Tile(form, "PdfCraft").Entry); Call(form, "ToggleHiddenApps"); bool last = eye.Checked; Call(form, "ShowHiddenApps", "PdfCraft");
            check(last && !eye.Checked && !eye.Enabled && Shown(form).Length == 24, "When the last hidden app comes back the eye closes by itself");

            // One that is not installed, and a developer build beside its stable app.
            live.HiddenApps = new[] { "OldCraft" }; Call(form, "RenderApps");
            bool unknown = !eye.Enabled && Shown(form).Length == 24; Call(form, "HideApp", Tile(form, "PdfCraft").Entry); bool remembered = live.HiddenApps.SequenceEqual(new[] { "OldCraft", "PdfCraft" });
            Call(form, "ShowHiddenApps", "PdfCraft");
            AppUpdateTests.Set(form, "developerBuilds", new[] { new AppEntry { Name = "PhotoCraft", Application = "PhotoCraft", DeveloperBuild = true, Version = "9.9", Target = Path.Combine(root, "ArgumentProbe.exe") } });
            live.ShowDeveloperBuilds = true; live.HiddenApps = new[] { "OldCraft", "dev:PhotoCraft" }; Call(form, "RenderApps"); Call(form, "ToggleHiddenApps");
            LauncherTile[] both = grid.Items.Cast<LauncherTile>().Where(tile => tile.Text == "PhotoCraft").ToArray();
            bool apart = both.Length == 2 && both.Single(tile => tile.Entry.DeveloperBuild).Hidden && !both.Single(tile => !tile.Entry.DeveloperBuild).Hidden;
            live.ShowDeveloperBuilds = false; Call(form, "RenderApps");
            check(unknown && remembered && apart && !eye.Enabled && Shown(form).Length == 24 && live.HiddenApps.Length == 2, "A hidden app that is not installed is remembered and not counted. A developer build is hidden apart from its stable app, and stays away while developer builds are off (" +
                unknown + ", " + remembered + ", " + apart + ")");

            // Every app hidden.
            live.HiddenApps = Names; Call(form, "RenderApps"); Call(form, "BuildTrayMenu");
            bool empty = hint.Visible && hint.Text == "All apps are hidden. Click the eye beside Settings to see them." && eye.Enabled && Shown(form).Length == 0 && LaunchList(form).SequenceEqual(new[] { "All apps are hidden" });
            form.Size = new Size(300, 260); Application.DoEvents(); bool whole = hint.Height >= hint.GetPreferredSize(new Size(hint.Width, 0)).Height && hint.Height > TextRenderer.MeasureText("A", hint.Font).Height; string hintSize = hint.Size.ToString(); form.Size = new Size(1000, 640); Application.DoEvents(); bool one = hint.Height == 42;
            Call(form, "ToggleHiddenApps");
            check(empty && whole && one && !hint.Visible && Faint(form).Length == 24, "With every app hidden the Launcher says where to see them, in as many lines as that takes, and the eye shows them all (" + empty + ", " + hintSize + ")");
            // One hidden app far down, out of sight: the eye goes to it.
            live.HiddenApps = new[] { "WordCraft" }; live.AppOrder = new string[0]; Call(form, "RenderApps"); if (eye.Checked) Call(form, "ToggleHiddenApps"); form.Size = new Size(420, 320); Application.DoEvents(); grid.Items[0].EnsureVisible(); Call(form, "ToggleHiddenApps");
            Rectangle faint = Tile(form, "WordCraft").GetBounds(ItemBoundsPortion.Icon); bool seen = grid.ClientRectangle.Contains(faint); Call(form, "ToggleHiddenApps");
            check(seen, "When no hidden app would be in view, the eye shows the first of them (" + faint + " in " + grid.ClientSize + ")");

            // The smallest window, the usual one and a wide one, with the Launcher's usual first app, whose name takes two lines.
            live.HiddenApps = Four; live.AppOrder = new string[0]; Call(form, "RenderApps"); live.IconSize = 48; Call(form, "ResizeAppIcons", false);
            Control gear = (Control)Field(form, "launcherSettings"), link = (Control)Field(form, "launcherShortcut");
            Func<string> layout = () => {
                Application.DoEvents();
                Rectangle inside = foot.ClientRectangle, cell = grid.Items[0].Bounds;
                // Help stands between the eye and the gear where there is room for it; in the narrowest Launcher it steps aside.
                Control help = (Control)Field(form, "launcherHelp"); Control right = help.Visible ? help : gear;
                bool helped = !help.Visible || (inside.Contains(help.Bounds) && help.Size == gear.Size && help.Top == gear.Top && gear.Left - help.Right >= 4 && gear.Left - help.Right <= 16);
                bool fits = helped && (help.Visible || form.Width < 400) && inside.Contains(eye.Bounds) && inside.Contains(gear.Bounds) && inside.Contains(link.Bounds) && !eye.Bounds.IntersectsWith(gear.Bounds) && !link.Bounds.IntersectsWith(eye.Bounds) && eye.Size == gear.Size && eye.Top == gear.Top &&
                    right.Left - eye.Right >= 4 && right.Left - eye.Right <= 16 && link.GetPreferredSize(link.MaximumSize).Height <= link.Height && cell.Top >= 0 && cell.Bottom <= grid.ClientSize.Height && grid.Items[0].Text == "ArtCraft Launcher" &&
                    link.Text.Split('\n').All(line => TextRenderer.MeasureText(line.Split(' ').OrderBy(word => word.Length).Last(), link.Font, Size.Empty, TextFormatFlags.NoPrefix).Width <= link.MaximumSize.Width) && link.Height <= 2 * link.Font.Height + 4;
                return (fits ? "" : "NOT ") + form.Size + ": \"" + link.Text + "\" " + link.Bounds + ", eye " + eye.Bounds + (help.Visible ? ", help " + help.Bounds : ", no help") + ", gear " + gear.Bounds + " in " + inside.Size + ", first app " + cell + " in " + grid.ClientSize;
            };
            form.Size = new Size(1000, 640); string usual = layout(); form.Size = new Size(300, 260); string small = layout(); form.Size = new Size(1800, 700); string wide = layout();
            // The usual shortcut, which takes more room than others, and the same where another program has it.
            Func<bool, string> keys = available => {
                AppUpdateTests.Set(form, "shortcutForms", typeof(LauncherForm).GetMethod("ShortcutTexts", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { "Ctrl+Alt+Shift+A", available }));
                Call(form, "PlaceLauncherFooter"); return layout();
            };
            form.Size = new Size(300, 260); string free = keys(true), taken = keys(false); bool said = taken.Contains("unavailable") && free.Contains("Shift+A");
            check(said && new[] { usual, small, wide, free, taken }.All(text => !text.StartsWith("NOT ", StringComparison.Ordinal)) && usual.Contains("Launcher shortcut") && link.AccessibleName.StartsWith("Launcher shortcut", StringComparison.Ordinal),
                "The shortcut, the eye and the gear share the Launcher's foot in every width, with a whole row of icons above it, also with the usual shortcut and where it is not available (" + free.Replace("\n", "|") + " / " + taken + " / " + usual + " / " + small + " / " + wide + ")");
            return false;
        });
    }

    // The keyboard in the Launcher: what was typed shows at its foot, the app Return opens is marked, and Escape puts back an
    // app that is being carried.
    public static void Keyboard(string root, string source, Action<bool, string> check)
    {
        FixtureConfig fixture = Fixture(root, "keys", new string[0]);
        Func<int> opened = () => Directory.GetFiles(root, "launches.txt.*.launched").Length;
        AppUpdateTests.Session(source, fixture, false, async form => {
            ListView grid = Grid(form); LinkLabel link = (LinkLabel)Field(form, "launcherShortcut"); Control foot = link.Parent, gear = (Control)Field(form, "launcherSettings"); EyeToggle eye = Eye(form);
            ToolTip tips = (ToolTip)Field(form, "appearanceTips"); TabControl pages = (TabControl)Field(form, "pages"); Label status = (Label)Field(form, "status");
            AppUpdateTests.Set(form, "trayAnchor", (Point?)Screen.PrimaryScreen.WorkingArea.Location);
            form.ShowManager(); form.TopMost = true; pages.SelectedIndex = 0; await Task.Delay(200);
            Func<string, Task> type = async text => { foreach (char letter in text) PostMessage(grid.Handle, 0x0102, new IntPtr(letter), IntPtr.Zero); await Task.Delay(150); };
            Func<bool> fits = () => {
                Application.DoEvents();
                return foot.ClientRectangle.Contains(link.Bounds) && link.Right <= eye.Left && link.GetPreferredSize(link.MaximumSize).Height <= link.Height && link.Height <= 2 * link.Font.Height + 4 && eye.Bounds.Right <= gear.Left &&
                    link.Text.Split(' ').All(word => TextRenderer.MeasureText(word, link.Font, Size.Empty, TextFormatFlags.NoPrefix).Width <= link.MaximumSize.Width);
            };
            Func<bool> dialogOpen = () => form.OwnedForms.Any(other => other.Visible);
            List<string> cutNames = new[] { 10F, 15F, 20F }.SelectMany(points => CutNames(form, points)).ToList(); grid.Items[0].EnsureVisible();
            check(grid.Items.Count == 24 && cutNames.Count == 0, "Every app's name stands whole under its icon, at each size that Windows' scaling gives the text (" + String.Join(", ", cutNames) + ")");

            // The filter stands in the shortcut's place while there is one.
            string shortcut = link.Text, tip = tips.GetToolTip(link); bool asLink = link.LinkArea.Length == link.Text.Length && link.TabStop && tip.Length > 0;
            await type("ph");
            string typed = link.Text; int height = foot.Height;
            bool asWords = link.LinkArea.Length == 0 && link.Links.Count == 0 && !link.TabStop && tips.GetToolTip(link) == "" && link.AccessibleName == typed && fits();
            double contrast = AppAppearance.Contrast(link.ForeColor, foot.BackColor);
            await Click(link, new Point(link.Width / 2, link.Height / 2)); bool opens = dialogOpen();
            check(asLink && Shown(form).SequenceEqual(new[] { "PhotoCraft" }) && typed == "Apps matching \u2018ph\u2019 \u00b7 Escape shows all" && asWords && contrast >= 4.5 && !opens && height == foot.Height,
                "What was typed stands at the Launcher's foot in the shortcut's place, as words and not as a link (" + typed + ", contrast " + contrast.ToString("0.0") + ")");
            form.Size = new Size(300, 260); string narrow = link.Text; bool narrowFits = fits() && grid.Items[0].Bounds.Bottom <= grid.ClientSize.Height;
            await type("otocraft from a very long name"); string unmatched = link.Text; bool longFits = fits() && grid.Items.Count == 0;
            form.Size = new Size(1000, 640); Application.DoEvents(); string cut = link.Text; bool cutFits = fits();
            check(narrowFits && narrow.Length < typed.Length && narrow.Contains("\u2018ph\u2019") && longFits && cutFits && unmatched.StartsWith("\u2018photocraft", StringComparison.Ordinal) && cut.Contains("\u2026\u2019"),
                "In the smallest window the typed text is said more shortly, a long one is cut, and neither reaches the eye (" + narrow + " / " + unmatched + " / " + cut + ")");
            await Key(grid, Keys.Escape);
            check(form.Visible && Shown(form).Length == 24 && link.Text == shortcut && link.LinkArea.Length == shortcut.Length && link.TabStop && tips.GetToolTip(link) == tip && link.AccessibleName == shortcut, "Escape shows all apps and the shortcut again, and leaves the window open");
            check(pages.TabPages[0].ToolTipText.Contains("type any part of its name") && grid.AccessibleDescription.StartsWith("Type any part of an app's name to filter.", StringComparison.Ordinal), "The tab's tooltip and the grid's description say what typing does: " + pages.TabPages[0].ToolTipText);
            link.Focus(); SendMessage(link.Handle, 0x0102, new IntPtr(' '), IntPtr.Zero); Application.DoEvents();
            check(link.Focused && Shown(form).Length == 24, "Space leaves the focus on the shortcut's link");

            // The app Return opens, while the pointer lights up another one.
            grid.Focus(); foreach (ListViewItem item in grid.Items) item.Selected = item.Focused = false;
            SendMessage(grid.Handle, 0x02A3, IntPtr.Zero, IntPtr.Zero); Application.DoEvents();
            LauncherTile chosen = Tile(form, "DesignCraft"), under = Tile(form, "FigCraft");
            Func<LauncherTile, Bitmap, Bitmap, int> around = (tile, one, other) => {
                Rectangle icon = tile.GetBounds(ItemBoundsPortion.Icon); int side = ((Preferences)Field(form, "preferences")).IconSize;
                Rectangle art = new Rectangle(icon.Left + (icon.Width - side) / 2, icon.Top + (icon.Height - side) / 2, side, side), ring = Rectangle.Inflate(art, 6, 6); int count = 0;
                for (int y = ring.Top; y < ring.Bottom; y++) for (int x = ring.Left; x < ring.Right; x++) if (!art.Contains(x, y) && x >= 0 && y >= 0 && one.GetPixel(x, y) != other.GetPixel(x, y)) count++;
                return count;
            };
            // Without another round of messages: the real pointer is elsewhere, so Windows takes the highlight away again.
            int none, framed, lit, hoveredOnly, unfocused;
            using (Bitmap plain = Picture(grid)) {
                chosen.Selected = chosen.Focused = true; using (Bitmap picture = Picture(grid)) none = around(chosen, plain, picture);
                SendMessage(grid.Handle, 0x0200, IntPtr.Zero, At(Middle(form, "FigCraft")));
                using (Bitmap picture = Picture(grid)) { framed = around(chosen, plain, picture); lit = around(under, plain, picture); }
                gear.Focus(); SendMessage(grid.Handle, 0x0200, IntPtr.Zero, At(Middle(form, "FigCraft"))); using (Bitmap picture = Picture(grid)) unfocused = around(chosen, plain, picture);
                grid.Focus(); chosen.Selected = false; SendMessage(grid.Handle, 0x0200, IntPtr.Zero, At(Middle(form, "FigCraft"))); using (Bitmap picture = Picture(grid)) hoveredOnly = around(chosen, plain, picture);
            }
            check(framed > 100 && none == 0 && lit == 0 && unfocused == 0 && hoveredOnly == 0, "The app Return opens keeps a frame while the pointer lights up another one, and only then (" + String.Join(", ", new[] { framed, none, lit, unfocused, hoveredOnly }) + " pixels)");
            chosen.Selected = chosen.Focused = true; SendMessage(grid.Handle, 0x0200, IntPtr.Zero, At(Middle(form, "FigCraft"))); int receipts = opened();
            await Key(grid, Keys.Enter);
            check(await AppUpdateTests.Until(() => opened() == receipts + 1, 20) && LastUsed(fixture) == "Opened DesignCraft", "Return opens the app with the frame, not the one under the pointer (" + LastUsed(fixture) + ")");

            // Escape while an app is carried.
            if (!form.Visible) { form.ShowManager(); pages.SelectedIndex = 0; } await Settled(); Application.DoEvents();
            string[] order = Shown(form); receipts = opened(); bool moved = false; IntPtr away = At(Middle(form, "AniCraft")), from = At(Middle(form, "FilmCraft")), window = grid.Handle;
            Func<bool> carrying = () => (bool)grid.GetType().GetProperty("Reordering").GetValue(grid, null);
            using (System.Windows.Forms.Timer whileDown = new System.Windows.Forms.Timer { Interval = 40 }) {
                whileDown.Tick += delegate { whileDown.Stop(); moved = true; PostMessage(window, 0x0200, new IntPtr(1), away); };
                ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(3000); if (!moved) PostMessage(window, 0x0202, IntPtr.Zero, from); });
                whileDown.Start(); SendMessage(window, 0x0201, new IntPtr(1), from);
            }
            bool began = carrying(); await Key(grid, Keys.Escape); bool ended = !carrying() && !grid.Capture && form.Visible;
            SendMessage(window, 0x0200, new IntPtr(1), away); SendMessage(window, 0x0202, IntPtr.Zero, away); await Task.Delay(2 * SystemInformation.DoubleClickTime);
            check(began && ended && !carrying() && form.Visible && Shown(form).SequenceEqual(order) && AppUpdateTests.Saved(fixture).AppOrder.Length == 0 && opened() == receipts,
                "Escape while an app is carried puts it back and does nothing else: the window stays, the order too, and letting go opens nothing (" + began + ", " + ended + ")");
            await Click(grid, Middle(form, "PdfCraft")); bool again = await AppUpdateTests.Until(() => opened() == receipts + 1, 20);
            if (!form.Visible) { form.ShowManager(); pages.SelectedIndex = 0; } await Key(grid, Keys.Escape);
            check(again && !form.Visible, "The next click opens an app as ever, and the next Escape closes the Launcher");
            return false;
        });
    }

    // Sees what empties or fills a list, and what holds its painting to draw it all anew afterwards.
    sealed class FillSpy : NativeWindow
    {
        public int Filled, Held;
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x1009 || m.Msg == 0x104D) Filled++; // LVM_DELETEALLITEMS, LVM_INSERTITEMW
            if (m.Msg == 0x000B) Held++;                      // WM_SETREDRAW
            base.WndProc(ref m);
        }
        public string Seen() { string seen = Filled + " fills, " + Held + " holds"; Filled = Held = 0; return seen; }
    }
    // What is typed may be anywhere in an app's name. The names that begin with it come first, so Enter opens the likeliest.
    public static void Typing(string root, string source, Action<bool, string> check)
    {
        // One list of names for this rule and the Mac and Linux app's.
        Dictionary<string, object> table = (Dictionary<string, object>)AppUpdateTests.Json.DeserializeObject(File.ReadAllText(Path.Combine(source, @"..\Shared\packstore\testdata\launcher-names.json")));
        Dictionary<string, object>[] names = ((object[])table["names"]).Cast<Dictionary<string, object>>().ToArray();
        string[] wrong = names.Where(row => LauncherForm.MatchPlace((string)row["name"], (string)row["typed"]) != (int)row["place"]).Select(row => row["name"] + " for \"" + row["typed"] + "\" gave " + LauncherForm.MatchPlace((string)row["name"], (string)row["typed"])).ToArray();
        check(names.Length > 40 && wrong.Length == 0, "What is typed is found in a name as the Mac and Linux app finds it (" + names.Length + " names" + String.Concat(wrong.Select(one => "; " + one)) + ")");

        string[] away = { "NoteCraft", "TextureCraft" };
        FixtureConfig fixture = Fixture(root, "typing", away);
        Func<int> opened = () => Directory.GetFiles(root, "launches.txt.*.launched").Length;
        AppUpdateTests.Session(source, fixture, false, async form => {
            ListView grid = Grid(form); EyeToggle eye = Eye(form); LinkLabel link = (LinkLabel)Field(form, "launcherShortcut"); Label status = (Label)Field(form, "status");
            TabControl pages = (TabControl)Field(form, "pages"); Preferences live = (Preferences)Field(form, "preferences"); PropertyInfo scroll = grid.GetType().GetProperty("ScrollTop");
            string[] all = Names.Except(away).ToArray();
            AppUpdateTests.Set(form, "trayAnchor", (Point?)Screen.PrimaryScreen.WorkingArea.Location);
            form.ShowManager(); form.TopMost = true; pages.SelectedIndex = 0; await Task.Delay(200);
            Func<string, Task> type = async text => { foreach (char letter in text) PostMessage(grid.Handle, 0x0102, new IntPtr(letter), IntPtr.Zero); await Task.Delay(150); };
            Func<string, Task<string>> found = async text => { await type(text); string shown = String.Join(", ", Shown(form)); string first = grid.SelectedItems.Count == 1 ? grid.SelectedItems[0].Text : "nothing"; if (shown.Length > 0 && grid.Items[0].Text != first) shown += " (ready: " + first + ")"; await Key(grid, Keys.Escape); return shown; };
            string inside = await found("oto"), later = await found("LAU"), apart = await found("launcher art"), before = await found("m"), missing = await found("ote");
            check(inside == "PhotoCraft" && later == "ArtCraft Launcher" && apart == "ArtCraft Launcher" && before == "MailCraft, MaterialCraft, FilmCraft" && missing == "",
                "Typing finds a part of a name, a later word and words in any order, and puts the names that begin with it first. A hidden app stays out (" + String.Join(" / ", inside, later, apart, before, missing) + ")");
            await type("craft"); string[] order = Shown(form);
            await Settled(); int receipts = opened(); await Key(grid, Keys.Enter); bool ran = await AppUpdateTests.Until(() => opened() == receipts + 1, 20);
            // The capital of CADCraft follows another one, so nothing says that a word begins there.
            check(order.SequenceEqual(new[] { "Craft Anything" }.Concat(all.Where(name => name != "Craft Anything" && name != "CADCraft")).Concat(new[] { "CADCraft" })) && ran && LastUsed(fixture) == "Opened Craft Anything",
                "First comes the app whose name begins with what was typed, then those with a word that does, then the rest, each in the Launcher's order, and Enter opens the first (" + String.Join(", ", order) + "; " + LastUsed(fixture) + ")");

            // The grid is filled only when other apps are to be shown.
            if (!form.Visible) { form.ShowManager(); pages.SelectedIndex = 0; } Call(form, "SetFilter", ""); await Task.Delay(100);
            FillSpy spy = new FillSpy(); spy.AssignHandle(grid.Handle);
            try {
                await type("ph"); bool filled = spy.Filled > 0; spy.Seen();
                LauncherTile tile = Tile(form, "PhotoCraft"); await type("oto"); string narrower = spy.Seen(); bool still = Shown(form).Single() == "PhotoCraft" && Tile(form, "PhotoCraft") == tile && tile.Selected && link.Text.Contains("\u2018photo\u2019") && grid.AccessibleDescription.Contains("Filter: photo.");
                Call(form, "SetFilter", ""); spy.Seen();
                check(filled && still && narrower == "0 fills, 0 holds", "Another letter that leaves the same apps leaves the grid alone, and the foot says the letter (" + narrower + ")");
                // Opened again, scrolled down and with an app in focus.
                form.Size = new Size(420, 320); Application.DoEvents(); Tile(form, "WordCraft").Selected = Tile(form, "WordCraft").Focused = true; Tile(form, "WordCraft").EnsureVisible(); int down = (int)scroll.GetValue(grid, null);
                form.Hide(); spy.Seen(); form.ShowManager(); Application.DoEvents(); string opening = spy.Filled + " fills"; int top = (int)scroll.GetValue(grid, null);
                check(down > 0 && top == 0 && opening == "0 fills" && grid.SelectedItems.Count == 0 && (grid.FocusedItem == null || !grid.FocusedItem.Selected) && Shown(form).SequenceEqual(all), "The Launcher opens at its top with no app in focus, without being filled again (" + down + " to " + top + ", " + opening + ")");
                // Another icon size: the apps stay and take their new places at once.
                form.Size = new Size(1000, 640); Application.DoEvents(); Call(form, "ResizeAppIcons", true); spy.Seen(); live.IconSize = 96; Call(form, "ResizeAppIcons", true);
                Size cell = ((IconGridView)grid).GridCellSize; string resized = spy.Filled + " fills"; Rectangle zero = grid.GetItemRect(0, ItemBoundsPortion.Icon), one = grid.GetItemRect(1, ItemBoundsPortion.Icon);
                check(resized == "0 fills" && one.Left - zero.Left == cell.Width && one.Top == zero.Top && cell.Width >= 120, "A new icon size moves the apps apart without filling the grid again (" + resized + ", " + (one.Left - zero.Left) + " of " + cell.Width + ")");
                live.IconSize = 64; Call(form, "ResizeAppIcons", false);
                // With the eye open an app that is hidden or shown again stays where it is, and says which it is.
                Func<string, string> spoken = name => {
                    object window; Guid accessible = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");
                    return AccessibleObjectFromWindow(grid.Handle, -4, ref accessible, out window) == 0 ? (string)window.GetType().InvokeMember("accName", BindingFlags.GetProperty, null, window, new object[] { Tile(form, name).Index + 1 }) : null;
                };
                Call(form, "ToggleHiddenApps"); string hidden = spoken("NoteCraft"); Call(form, "ShowHiddenApps", "NoteCraft"); string back = spoken("NoteCraft"); Call(form, "HideApp", Tile(form, "NoteCraft").Entry); string again = spoken("NoteCraft");
                check(hidden == "NoteCraft, hidden" && back == "NoteCraft" && again == hidden && Shown(form).SequenceEqual(Names), "While the eye is open, assistive technology hears of an app that is hidden or shown again (" + String.Join(" / ", hidden, back, again) + ")");
            }
            finally { spy.ReleaseHandle(); }
            return false;
        });
    }

    // What was done on the Launcher shows at its foot, in the shortcut's place, until something else is done or some seconds
    // have passed.
    public static void Results(string root, string source, Action<bool, string> check)
    {
        FixtureConfig fixture = Fixture(root, "results", new[] { "NoteCraft" });
        AppUpdateTests.Session(source, fixture, false, async form => {
            ListView grid = Grid(form); LinkLabel link = (LinkLabel)Field(form, "launcherShortcut"); Control foot = link.Parent, gear = (Control)Field(form, "launcherSettings"); EyeToggle eye = Eye(form); Label status = (Label)Field(form, "status");
            ToolTip tips = (ToolTip)Field(form, "appearanceTips"); TabControl pages = (TabControl)Field(form, "pages"); ContextMenuStrip iconMenu = (ContextMenuStrip)Field(form, "iconMenu");
            System.Windows.Forms.Timer timer = (System.Windows.Forms.Timer)Field(form, "launcherResultTimer"); int seconds = timer.Interval;
            AppUpdateTests.Set(form, "trayAnchor", (Point?)Screen.PrimaryScreen.WorkingArea.Location);
            form.ShowManager(); form.TopMost = true; pages.SelectedIndex = 0; await Task.Delay(200);
            string shortcut = link.Text; int height = foot.Height; Color quiet = link.ForeColor;
            // Hide or Show from an app's menu, as a click chooses it.
            Action<string> choose = name => { Call(form, "ShowIconMenu", grid, (Point?)Middle(form, name)); MenuItem(form).PerformClick(); iconMenu.Close(); Application.DoEvents(); };
            Func<bool> back = () => link.Text == shortcut && link.LinkArea.Length == shortcut.Length && link.TabStop && tips.GetToolTip(link) == LauncherForm.LauncherTexts.ShortcutTip && link.AccessibleName == shortcut && link.ForeColor == quiet;

            choose("DeckCraft"); string hidden = "DeckCraft is hidden from the Launcher. The eye beside Settings still shows it.";
            bool words = link.LinkArea.Length == 0 && !link.TabStop && tips.GetToolTip(link) == hidden && link.AccessibleName == hidden && link.AccessibleDescription == "" && link.ForeColor != quiet && foot.Height == height;
            check(link.Text == hidden && status.Text == hidden && words && timer.Enabled && seconds == 9000 && pages.SelectedIndex == 0, "What was chosen in an app's menu is told at the Launcher's foot, as words in the shortcut's place, for nine seconds (" + link.Text + ")");
            // Another program is in front meanwhile, and then this window again.
            object really = Field(form, "inFront"); bool front = false; AppUpdateTests.Set(form, "inFront", new Func<bool>(() => front));
            timer.Interval = 200; await Task.Delay(500); bool waits = link.Text == hidden && !timer.Enabled;
            front = true; Call(form, "OnActivated", EventArgs.Empty); bool again = link.Text == hidden && timer.Enabled; await Task.Delay(500); bool gone = back(); timer.Interval = seconds; AppUpdateTests.Set(form, "inFront", really);
            check(waits && again, "While another program is in front it stays, and for as long again once the window is back (" + waits + ", " + again + ")");
            check(gone && !timer.Enabled, "Then the shortcut is back (" + link.Text + ")");

            // Whatever is done next takes it away.
            List<string> stays = new List<string>();
            Func<string, Func<Task>, Task> ends = async (what, next) => { choose("FigCraft"); if (!link.Text.StartsWith("FigCraft is", StringComparison.Ordinal)) stays.Add(what + " (not told: " + link.Text + ")"); await next(); if (!back()) stays.Add(what + " (" + link.Text + ")"); Call(form, "ShowHiddenApps", "FigCraft"); };
            await ends("the eye", async () => await ClickEye(form)); if (eye.Checked) await ClickEye(form);
            await ends("typing", async () => { PostMessage(grid.Handle, 0x0102, new IntPtr('p'), IntPtr.Zero); await Task.Delay(120); if (!link.Text.StartsWith("Apps matching", StringComparison.Ordinal)) stays.Add("the filter (" + link.Text + ")"); await Key(grid, Keys.Escape); });
            await ends("the other tab", async () => { pages.SelectedIndex = 1; await Task.Delay(60); pages.SelectedIndex = 0; await Task.Delay(60); });
            await ends("closing the window", async () => { form.Hide(); form.ShowManager(); await Task.Delay(100); });
            check(stays.Count == 0, "Another tab, a letter, the eye or opening the window again brings the shortcut back at once" + String.Concat(stays.Select(one => "; after " + one)));

            // The app was found by typing: what comes of it is told in the letters' place, until the next letter.
            Call(form, "SetFilter", "fig"); choose("FigCraft"); string instead = link.Text; bool plainWords = link.LinkArea.Length == 0 && tips.GetToolTip(link) == instead && timer.Enabled;
            PostMessage(grid.Handle, 0x0102, new IntPtr('c'), IntPtr.Zero); await Task.Delay(120); string letters = link.Text; await Key(grid, Keys.Escape); bool cleared = back();
            Call(form, "SetFilter", "fil"); choose("FilmCraft"); await Key(grid, Keys.Escape); bool clearedAtOnce = back(); Call(form, "ShowHiddenApps", "FigCraft"); Call(form, "ShowHiddenApps", "FilmCraft"); Call(form, "ForgetResult", true);
            check(instead == "FigCraft is hidden from the Launcher. The eye beside Settings still shows it." && plainWords && letters.StartsWith("Apps matching \u2018figc\u2019", StringComparison.Ordinal) && cleared && clearedAtOnce,
                "What was done with an app that was found by typing is told at the foot too, and the next letter or Escape takes it away (" + String.Join(" / ", instead, letters, cleared, clearedAtOnce) + ")");

            // A new order, let go by the mouse, and the same result a second time.
            FieldInfo dropped = grid.GetType().GetField("Reordered", Instance); Action<ListViewItem, int> drop = (Action<ListViewItem, int>)dropped.GetValue(grid);
            drop(Tile(form, "WordCraft"), 0); string first = link.Text; Call(form, "ForgetResult", true); drop(Tile(form, "WordCraft"), 3); string second = link.Text;
            check(first == "The Launcher keeps your order. Settings resets it." && second == first, "An app that is let go in another place is told of each time (" + first + " / " + second + ")");

            // Ctrl+wheel: the size itself is seen, and what went wrong with it is told once it was to be saved.
            Func<Task> kept = () => AppUpdateTests.Until(() => !((System.Windows.Forms.Timer)Field(form, "iconSizeKept")).Enabled, 10);
            object trouble = Field(form, "settingsTrouble"); AppUpdateTests.Set(form, "settingsTrouble", "Unread"); Call(form, "ChangeIconSizeFromWheel", 120); await kept(); string unsaved = link.Text;
            AppUpdateTests.Set(form, "settingsTrouble", trouble); Call(form, "ForgetResult", true); Call(form, "ChangeIconSizeFromWheel", -120); await kept();
            check(unsaved == "Launcher icon size changed for this session, but could not be saved." && status.Text == "" && back(), "A size chosen with Ctrl and the wheel that could not be saved is told at the foot. One that was saved is seen, and takes that word away (" + unsaved + " / " + link.Text + " / " + status.Text + ")");

            // In a narrow window as many whole sentences as fit, and never over the eye.
            Func<bool> fits = () => { Application.DoEvents(); return foot.ClientRectangle.Contains(link.Bounds) && link.Right <= eye.Left && link.GetPreferredSize(link.MaximumSize).Height <= link.Height && link.Height <= 2 * link.Font.Height + 4 && eye.Right <= gear.Left; };
            List<string> seen = new List<string>(); bool whole = true; string sentence = "GridCraft is hidden from the Launcher.";
            choose("GridCraft");
            foreach (int width in new[] { 1000, 560, 430, 360, 300 }) { form.Size = new Size(width, 520); bool good = fits(); seen.Add(width + ": " + link.Text + (good ? "" : " (does not fit, " + link.Bounds + ")")); whole &= good && (link.Text == sentence || link.Text.StartsWith(sentence + " ", StringComparison.Ordinal) || (link.Text.EndsWith("\u2026", StringComparison.Ordinal) && width < 400)) && tips.GetToolTip(link).StartsWith(sentence + " The eye", StringComparison.Ordinal); }
            form.Size = new Size(1000, 640); Application.DoEvents();
            check(whole && seen[0].EndsWith("still shows it.", StringComparison.Ordinal) && link.Text.EndsWith("still shows it.", StringComparison.Ordinal), "In a narrow Launcher a result is told in as many of its sentences as fit, and its tooltip has them all (" + String.Join(" / ", seen) + ")");
            Call(form, "ShowHiddenApps", "GridCraft");

            // An error is told once: on the status line, and while the Launcher is in front at its foot. Only where neither can be seen
            // a window tells it.
            Func<int, string, Task<string>> fails = async (page, message) => {
                pages.SelectedIndex = page; form.BeginInvoke(new Action(() => Call(form, "Report", new IOException(message))));
                bool asked = await AppUpdateTests.Until(() => form.OwnedForms.Any(open => open.Visible), 0.7); Form dialog = form.OwnedForms.FirstOrDefault(open => open.Visible); string window = !asked ? "no window" : dialog.Text + " " + String.Join(" ", AllControls(dialog).OfType<Label>().Select(label => label.Text));
                if (dialog != null) dialog.DialogResult = DialogResult.OK; await Task.Delay(150);
                return window + ", " + page + ">" + pages.SelectedIndex + " " + form.Visible + ", foot: " + (link.Text == message) + ", line: " + (status.Text == message);
            };
            string onLauncher = await fails(0, "The first thing failed."), onManage = await fails(1, "The second thing failed."); form.Hide(); string away = await fails(0, "The third thing failed.");
            check(onLauncher == "no window, 0>0 True, foot: True, line: True" && onManage == "no window, 1>1 True, foot: False, line: True" && away.StartsWith("BetterIcon The third thing failed., 0>0 False", StringComparison.Ordinal) && away.EndsWith("line: True", StringComparison.Ordinal),
                "An error opens no window where its line or the Launcher's foot can be seen. With the window hidden one tells it (" + String.Join(" / ", onLauncher, onManage, away) + ")");
            return false;
        });
    }

    [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid Format; public uint Id; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] struct PropertyValue { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public IntPtr Text; }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore { void GetCount(out uint count); void GetAt(uint index, out PropertyKey key); void GetValue(ref PropertyKey key, out PropertyValue value); void SetValue(ref PropertyKey key, ref PropertyValue value); void Commit(); }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void SHGetPropertyStoreFromParsingName(string path, IntPtr context, int flags, ref Guid type, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
    // Gives a shortcut an app ID, as the installers of Brave, Discord and Notion do.
    static void SetAppId(string shortcut, string id)
    {
        PropertyKey key = new PropertyKey { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 }; Guid type = typeof(IPropertyStore).GUID; IPropertyStore store;
        SHGetPropertyStoreFromParsingName(shortcut, IntPtr.Zero, 2, ref type, out store); // GPS_READWRITE
        PropertyValue value = new PropertyValue { Type = 31, Text = Marshal.StringToCoTaskMemUni(id) };
        try { store.SetValue(ref key, ref value); store.Commit(); }
        finally { Marshal.FreeCoTaskMem(value.Text); Marshal.ReleaseComObject(store); }
    }
    // The rules by which an open window is a tile's app, with the windows and shortcuts of apps as they are installed.
    static void CheckWindowRules(Action<bool, string> check)
    {
        const string Brave = @"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe", Proxy = @"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave_proxy.exe", Chrome = @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            Messages = "Brave._crx_hpfldicfbfomlpcikngkocigghgafkph", Gemini = "._crx_gdfaincndogidkdcdkhapmbffkckdkhn", Blender = @"C:\Program Files\Blender Foundation\Blender 5.3\", Older = @"C:\Program Files\Blender Foundation\Blender 5.2\",
            Discord = @"C:\Users\Test\AppData\Local\Discord\", Notion = @"C:\Users\Test\AppData\Local\Programs\Notion\Notion.exe", Python = @"C:\Python312\pythonw.exe", Shell = @"C:\Windows\System32\cmd.exe", Build = @"C:\Users\Test\AppData\Local\ArtCraft Launcher\apps\photocraft\photocraft.exe";
        // state: minimized, on another desktop, and what stands behind a dash was the option its program was started with.
        Func<int, string, string, string, OpenWindow> window = (handle, id, program, state) => new OpenWindow { Handle = new IntPtr(handle), Id = id, Program = program, Minimized = state.Contains("minimized"), OtherDesktop = state.Contains("elsewhere"), OnTop = state.Contains("on top"), Options = state.StartsWith("-", StringComparison.Ordinal) ? state : "" };
        Func<string, string, string, string> web = (browser, app, profile) => "--profile-directory=" + profile + " --app-id=" + app;
        OpenWindow browser1 = window(1, "Brave", Brave, ""), messages = window(2, Messages, Brave, ""), blender = window(3, null, Blender + "blender.exe", ""), discord = window(4, "com.squirrel.Discord.Discord", Discord + @"app-1.0.9275\Discord.exe", ""),
            notion = window(5, "notion.id", Notion, ""), braveGemini = window(6, "Brave" + Gemini, Brave, ""), chromeGemini = window(7, "Chrome" + Gemini, Chrome, "");
        OpenWindow[] all = { messages, braveGemini, blender, browser1, chromeGemini, discord, notion, window(8, null, Shell, ""), window(9, null, Python, "") };
        List<string> wrong = new List<string>(), never = new List<string>(); int cases = 0;
        Action<string, string, string, string, bool, OpenWindow[], int, string[]> among = (what, id, target, arguments, build, open, handle, others) => {
            OpenWindow found = RunningApp.Match(id, target, arguments, build, open, others); int got = found == null ? 0 : found.Handle.ToInt32(); cases++;
            if (got != handle) wrong.Add(what + " (" + got + ", not " + handle + ")");
        };
        Action<string, string, string, string, bool, OpenWindow[], int> expect = (what, id, target, arguments, build, open, handle) => among(what, id, target, arguments, build, open, handle, null);
        // What has nothing to know its window by, or a window that says nothing: none is taken, not even one of the very same
        // program and ID.
        Action<string, string, string, string> nothing = (what, id, target, arguments) => {
            expect(what, id, target, arguments, false, all, 0);
            if (RunningApp.Match(id, target, arguments, false, new[] { window(1, id, target, "") }) == null && RunningApp.Match(id, target, arguments, false, new[] { window(1, null, target, "") }) == null) never.Add(what); else wrong.Add(what + " went to a window of its program");
        };
        // Brave and the apps it installed from the web: one program, told apart by the ID.
        expect("Brave", "Brave", Brave, "", false, all, 1);
        expect("Brave, spelled otherwise", "brave", Brave.ToUpperInvariant(), null, false, all, 1);
        expect("Messages", Messages, Proxy, web("Brave", "hpfldicfbfomlpcikngkocigghgafkph", "Default"), false, all, 2);
        expect("Brave with only Messages open", "Brave", Brave, "", false, new[] { messages }, 0);
        expect("Messages with only Brave open", Messages, Proxy, web("Brave", "hpfldicfbfomlpcikngkocigghgafkph", "Default"), false, new[] { browser1 }, 0);
        expect("a Brave shortcut without an ID", null, Brave, "", false, all, 1);
        expect("a Brave shortcut that says where it is", null, Brave, "--source-shortcut-location=start-menu", false, all, 1);
        expect("a Brave shortcut without an ID, only Messages open", null, Brave, "", false, new[] { messages, braveGemini }, 0);
        expect("the Gemini of Brave", "Brave" + Gemini, Proxy, "--app-id=x", false, all, 6);
        expect("the Gemini of Chrome", "Chrome" + Gemini, Chrome, "--app-id=x", false, all, 7);
        // Blender's shortcut starts a launcher, which starts the program beside it.
        expect("Blender through its launcher", null, Blender + "blender-launcher.exe", "", false, all, 3);
        expect("Blender itself", null, Blender + "blender.exe", " ", false, all, 3);
        expect("another Blender", null, Older + "blender-launcher.exe", "", false, all, 0);
        nothing("Blender with a file to open", null, Blender + "blender-launcher.exe", "\"C:\\scene.blend\"");
        // A service, a login task or a tray launcher can start the app with extra arguments. Use the
        // process command line as Windows supplies it, including individually quoted arguments.
        const string stream = @"C:\Program Files\Parsec\parsecd.exe", otherTool = @"C:\Programs\Tool\tool.exe";
        Func<int, string, string, string, OpenWindow> started = (handle, program, id, args) => {
            OpenWindow item = window(handle, id, program, "");
            item.Options = RunningApp.OptionsOf("\"" + program + "\" " + args);
            return item;
        };
        const string service = "\":app_silent=1\" \"SERVICE_LAUNCHED_V13\" \"LOADER_V18\" \"PARSEC_IPC_0123456789abcdef\"";
        OpenWindow silent = started(11, stream, null, service), tray = started(12, otherTool, null, "--tray");
        int startupCases = cases;
        expect("Parsec started by the service", null, stream, "", false, new[] { silent }, 11);
        expect("another service with a different loader", null, otherTool, "", false,
            new[] { started(12, otherTool, null, "--silent SERVICE_LAUNCHED_V3 LOADER_V2 TOOL_IPC_123abc") }, 12);
        expect("tray window for a show shortcut", null, otherTool, "--show", false, new[] { tray }, 12);
        expect("login launch without a window ID", "Tool", otherTool, "", false, new[] { started(12, otherTool, null, "--autostart --background") }, 12);
        expect("started minimized", null, otherTool, "", false, new[] { started(12, otherTool, "Tool", "/minimized") }, 12);
        expect("exact launch beats login launch", null, otherTool, "", false, new[] { tray, window(13, null, otherTool, "") }, 13);
        expect("unrelated executable", null, otherTool, "", false, new[] { silent }, 0);
        expect("service with explicit profile", null, stream, "", false, new[] { started(11, stream, null, service + " --profile=studio") }, 0);
        expect("service with a file shortcut", null, stream, "\"D:\\scene.blend\"", false, new[] { silent }, 0);
        expect("shortcut with a specific mode", null, otherTool, "--safe-mode", false, new[] { tray }, 0);
        expect("tray with another mode", null, otherTool, "", false, new[] { started(12, otherTool, null, "--tray --safe-mode") }, 0);
        expect("show does not override a profile", null, otherTool, "--show", false, new[] { started(12, otherTool, null, "--tray --profile=work") }, 0);
        expect("unknown launch arguments", null, otherTool, "", false, new[] { started(12, otherTool, null, "--tray --unknown") }, 0);
        expect("loader alone", null, otherTool, "", false, new[] { started(12, otherTool, null, "LOADER_V18") }, 0);
        expect("different window ID", "Other", otherTool, "", false, new[] { started(12, otherTool, "Tool", "--background") }, 0);
        expect("conflicting window IDs", null, otherTool, "", false, new[] { started(12, otherTool, "Tool", "--background"), started(13, otherTool, "Other", "--tray") }, 0);
        expect("a named window beside an unidentified one", null, otherTool, "", false, new[] { tray, started(13, otherTool, "Tool", "--background") }, 0);
        expect("a web app with a silent launch", null, Brave, "", false, new[] { started(12, Brave, Messages, "--silent") }, 0);
        expect("a host with a silent launch", null, Python, "", false, new[] { started(12, Python, null, "--silent") }, 0);
        among("two tiles use this program", null, otherTool, "", false, new[] { tray }, 0, new string[] { null });
        check(cases - startupCases == 20 && wrong.Count == 0, "Startup options allow switching only when the app is unambiguous" + String.Concat(wrong.Select(one => "; " + one)));
        // Discord runs from a folder of its version.
        expect("Discord", "com.squirrel.Discord.Discord", Discord + "Discord.exe", "--processStart Discord.exe", false, all, 4);
        expect("Discord without an ID", null, Discord + "Discord.exe", "", false, all, 4);
        // Its shortcut starts the updater beside it, or names the program as that does. Either way Discord runs without a word of it.
        OpenWindow bare = window(4, null, Discord + @"app-1.0.9275\Discord.exe", ""), notDiscord = window(3, null, Discord + @"app-1.0.9275\Update.exe", "");
        expect("Discord through its updater", null, Discord + "Update.exe", "--processStart Discord.exe", false, all, 4);
        expect("Discord through its updater, its windows without an ID", null, Discord + "Update.exe", "--processStart \"Discord.exe\"", false, new[] { notDiscord, bare }, 4);
        expect("Discord with an ID its windows don't have", "Test.App", Discord + "Discord.exe", "--processStart Discord.exe", false, new[] { bare }, 4);
        expect("an updater without a program", null, Discord + "Update.exe", "", false, new[] { bare }, 0);
        expect("another folder beside Discord", null, Discord + "Discord.exe", "", false, new[] { window(4, null, Discord + @"modules\Discord.exe", "") }, 0);
        expect("another program in Discord's folder", null, Discord + "Discord.exe", "", false, new[] { window(4, null, Discord + @"app-1.0.9275\Update.exe", "") }, 0);
        expect("Notion", "notion.id", Notion, "", false, all, 5);
        expect("a Notion shortcut without an ID", null, Notion, "", false, all, 5);
        // An app that gives its windows no ID, and one whose windows have another.
        expect("an ID its windows don't have", "Test.App", Notion, "", false, new[] { window(5, null, Notion, "") }, 5);
        expect("a window with another ID", "Test.App", Notion, "", false, new[] { notion }, 0);
        expect("one program with two IDs", null, Notion, "", false, new[] { notion, window(6, "notion.calendar", Notion, "") }, 0);
        // Programs that run others, and files that are no program.
        nothing("a command prompt", null, Shell, "");
        nothing("a Python script", null, Python, "\"C:\\tool.pyw\"");
        nothing("Python itself", null, Python, "");
        nothing("the desktop's program", null, @"C:\Windows\explorer.exe", "");
        nothing("a document", null, @"C:\Docs\list.txt", "");
        nothing("no program", null, null, null);
        // One window of these is a folder, a tool or an installer, and nobody can tell which: also where they have an ID.
        nothing("File Explorer", "Microsoft.Windows.Explorer", @"C:\Windows\explorer.exe", "");
        nothing("PowerShell", "{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\\WindowsPowerShell\\v1.0\\powershell.exe", @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", "");
        nothing("Windows Terminal", "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", @"C:\Program Files\WindowsApps\Microsoft.WindowsTerminal\WindowsTerminal.exe", "");
        nothing("an installer", "Test.Setup", @"C:\Windows\System32\msiexec.exe", "/i C:\\test.msi");
        expect("a shell tool in a terminal's window", "Test.Tool", @"C:\Tools\tool.exe", "", false, new[] { window(1, "Test.Tool", @"C:\Program Files\WindowsApps\Microsoft.WindowsTerminal\WindowsTerminal.exe", "") }, 0);
        // Several apps of one program. Hiero is Nuke with an option, and neither has an ID; SeaMonkey's safe mode has SeaMonkey's.
        const string Nuke = @"C:\Program Files\Nuke17.0v2\Nuke17.0.exe", Monkey = @"C:\Program Files\SeaMonkey\seamonkey.exe";
        OpenWindow nuke = window(1, null, Nuke, ""), hiero = window(2, null, Nuke, "--hiero"), monkey = window(3, "SeaMonkey", Monkey, ""), safe = window(4, "SeaMonkey", Monkey, "-safe-mode"), unknown = window(5, null, Nuke, "-?");
        expect("Nuke beside Hiero", null, Nuke, "", false, new[] { hiero, nuke }, 1);
        expect("Nuke with only Hiero open", null, Nuke, "", false, new[] { hiero }, 0);
        expect("Nuke, started nobody knows how", null, Nuke, "", false, new[] { unknown }, 0);
        // What a shortcut starts its program with is what its window's program was started with, but for a file to open.
        expect("Hiero", null, Nuke, "--hiero", false, new[] { nuke, hiero }, 2);
        expect("Hiero, spelled with more room", null, Nuke, "  --hiero ", false, new[] { nuke, hiero }, 2);
        expect("Hiero with only Nuke open", null, Nuke, "--hiero", false, new[] { nuke, unknown }, 0);
        expect("Hiero with a script of its own", null, Nuke, "--hiero \"C:\\shot.nk\"", false, new[] { nuke, hiero }, 0);
        expect("Hiero with an ID its windows don't have", "Test.App", Nuke, "--hiero", false, new[] { nuke, hiero }, 2);
        among("SeaMonkey beside its safe mode", "SeaMonkey", Monkey, "", false, new[] { safe, monkey }, 3, new[] { "SeaMonkey" });
        among("SeaMonkey with only its safe mode open", "SeaMonkey", Monkey, "", false, new[] { safe }, 0, new[] { "SeaMonkey" });
        among("SeaMonkey's safe mode", "SeaMonkey", Monkey, "-safe-mode", false, new[] { monkey, safe }, 4, new[] { "SeaMonkey" });
        among("SeaMonkey's safe mode with only SeaMonkey open", "SeaMonkey", Monkey, "-safe-mode", false, new[] { monkey }, 0, new[] { "SeaMonkey" });
        among("a safe mode beside a shortcut without an ID", "SeaMonkey", Monkey, "-safe-mode", false, new[] { monkey, safe }, 4, new string[] { null });
        among("SeaMonkey alone, with an option", "SeaMonkey", Monkey, "", false, new[] { safe }, 4, new string[0]);
        among("Messages beside Brave's other web apps", Messages, Proxy, web("Brave", "hpfldicfbfomlpcikngkocigghgafkph", "Default"), false, all, 2, new[] { "Brave" + Gemini, "Brave" });
        // Which of several: on this desktop, then not minimized, then the topmost. One that is out of sight is better than none.
        OpenWindow far = window(1, "notion.id", Notion, "elsewhere"), small = window(2, "notion.id", Notion, "minimized"), top = window(3, "notion.id", Notion, ""), under = window(4, "notion.id", Notion, ""), both = window(5, "notion.id", Notion, "elsewhere minimized");
        expect("several windows", "notion.id", Notion, "", false, new[] { far, small, top, under, both }, 3);
        expect("a minimized window here and one elsewhere", "notion.id", Notion, "", false, new[] { far, small, both }, 2);
        expect("windows on another desktop", null, Notion, "", false, new[] { both, far }, 1);
        expect("a minimized window", "notion.id", Notion, "", false, new[] { small }, 2);
        // A small window that stays on top, as a video or a call has, is in view already. It is taken when there is no other.
        OpenWindow call = window(6, "notion.id", Notion, "on top");
        expect("a window that stays on top and the usual one", "notion.id", Notion, "", false, new[] { call, top }, 3);
        expect("a window that stays on top and a minimized one", "notion.id", Notion, "", false, new[] { call, small }, 2);
        expect("a window that stays on top and one elsewhere", null, Notion, "", false, new[] { call, far }, 1);
        expect("a window that stays on top", "notion.id", Notion, "", false, new[] { call }, 6);
        expect("nothing open", "notion.id", Notion, "", false, new OpenWindow[0], 0);
        // A developer build goes by its own file, whatever its arguments are.
        OpenWindow nightly = window(1, "ArtCraft.PhotoCraft", Build, ""), stable = window(2, "ArtCraft.PhotoCraft", @"C:\Program Files\PhotoCraft\photocraft.exe", "");
        expect("a developer build", null, Build, "--launch-profile nightly-v1", true, new[] { stable, nightly }, 1);
        expect("a developer build with only its stable app open", null, Build, "--launch-profile nightly-v1", true, new[] { stable }, 0);
        check(cases >= 64 && wrong.Count == 0, "A tile's app is known by its app ID, else by its program where that is enough, and by nothing where it is not (" + cases + " cases" + String.Concat(wrong.Select(one => "; " + one)) + ")");
        check(never.SequenceEqual(new[] { "Blender with a file to open", "a command prompt", "a Python script", "Python itself", "the desktop's program", "a document", "no program", "File Explorer", "PowerShell", "Windows Terminal", "an installer" }), "Where nothing can tell an app's window, none is taken for it, and the app opens as before (" + String.Join(", ", never) + ")");
        // What a program was started with, without the files and addresses it was to open.
        string[][] lines = { new[] { "\"C:\\Program Files\\Nuke\\Nuke.exe\" --hiero", "--hiero" }, new[] { "C:\\Tools\\tool.exe", "" }, new[] { "\"C:\\Tools\\tool.exe\"", "" }, new[] { "", "" }, new[] { null, "?" },
            new[] { "\"C:\\Tools\\tool.exe\" \"D:\\two words.blend\" E:\\one.png", "" }, new[] { "tool.exe https://example.com/page \\\\server\\share\\x.psd", "" }, new[] { "tool.exe -safe-mode \"D:\\two words.blend\" /y", "-safe-mode /y" }, new[] { "\"C:\\Tools\\tool.exe\" notes", "notes" } };
        string[] misread = lines.Where(line => RunningApp.OptionsOf(line[0]) != line[1]).Select(line => line[0] + " > " + RunningApp.OptionsOf(line[0])).ToArray();
        check(misread.Length == 0, "What a program was started with is told apart from the files and addresses it was to open, and where Windows doesn't say it, that counts as an option (" + lines.Length + String.Concat(misread.Select(one => "; " + one)) + ")");
    }
    static T Part<T>(Form dialog, string name) where T : Control { return (T)dialog.Controls.Find(name, true).Single(); }
    static LauncherTile TileOf(LauncherForm form, string shortcut) { return Grid(form).Items.Cast<LauncherTile>().FirstOrDefault(tile => tile.Entry.Shortcut == shortcut); }
    static string Items(LauncherForm form)
    {
        return String.Join(" | ", ((ContextMenuStrip)Field(form, "iconMenu")).Items.Cast<ToolStripItem>().Where(item => item.Available).Select(item => item is ToolStripSeparator ? "-" : item.Text + (item.Enabled ? "" : " (off)")));
    }
    // Rename... in a tile's menu, with the window it opens answered.
    static async Task Rename(LauncherForm form, LauncherTile tile, Func<RenameDialog, Task> answer)
    {
        Exception failure = null; bool done = false; RenameDialog asked = null;
        foreach (LauncherTile other in Grid(form).Items) other.Selected = other.Focused = other == tile;
        Call(form, "ShowIconMenu", Grid(form), null);
        form.BeginInvoke(new Action(() => { try { ((ToolStripMenuItem)Field(form, "renameApp")).PerformClick(); } catch (Exception error) { failure = error; } done = true; }));
        await AppUpdateTests.Until(() => (asked = Application.OpenForms.OfType<RenameDialog>().FirstOrDefault(open => open.Visible)) != null || done, 15);
        if (asked == null) throw new Exception("No window for the name came.", failure);
        await answer(asked);
        if (!await AppUpdateTests.Until(() => done, 15) || failure != null) throw new Exception("The window for the name did not end.", failure);
        ((ContextMenuStrip)Field(form, "iconMenu")).Close(); await Task.Delay(50);
    }
    static Task Name(LauncherForm form, LauncherTile tile, string typed)
    {
        return Rename(form, tile, asked => { Part<TextBox>(asked, "RenameField").Text = typed; Part<Button>(asked, "RenameSave").PerformClick(); return Task.FromResult(0); });
    }
    // The name a tile shows is the user's to choose, in its right-click menu. Its shortcut keeps its own.
    public static void Renaming(string root, string source, Action<bool, string> check)
    {
        string x58 = new string('x', 58); string[] lines = { "  Adjust \r\n\t photos\u3000", " \u00A0\r\n", null, x58 + "x\U0001F3A8 more", x58 + "\U0001F3A8 more", x58 + "  more" }, read = lines.Select(LauncherForm.NameTyped).ToArray();
        check(read.SequenceEqual(new[] { "Adjust photos", null, null, x58 + "x", x58 + "\U0001F3A8", x58 + " m" }), "What is typed becomes a name of one line and at most 60 characters, and nothing becomes none (" + String.Join("|", read) + ")");
        FixtureConfig fixture = Fixture(root, "names", new string[0]); string saved = Path.Combine(fixture.StateDirectory, "tray-preferences.json"), word = Path.Combine(fixture.ShortcutDirectory[0], "WordCraft.lnk");
        byte[] wordBefore = File.ReadAllBytes(word); string there = Path.Combine(root, "Second place", "PdfCraft.lnk");
        // Among the others by name, Letters is between GridCraft and LightCraft.
        string[] lettered = Names.Take(11).Concat(new[] { "Letters" }).Concat(Names.Skip(11).Take(12)).ToArray();
        Func<LauncherForm, string> kept = form => String.Join(", ", (AppUpdateTests.Saved(fixture).LauncherNames ?? new Dictionary<string, string>()).OrderBy(one => one.Key, StringComparer.Ordinal).Select(one => one.Key + "=" + one.Value));

        AppUpdateTests.Session(source, fixture, false, async form => {
            ListView grid = Grid(form); Label status = (Label)Field(form, "status"); Preferences live = (Preferences)Field(form, "preferences"); ContextMenuStrip iconMenu = (ContextMenuStrip)Field(form, "iconMenu");
            AppUpdateTests.Set(form, "trayAnchor", (Point?)Screen.PrimaryScreen.WorkingArea.Location);
            form.ShowManager(); form.TopMost = true; ((TabControl)Field(form, "pages")).SelectedIndex = 0; await Task.Delay(200);
            Tile(form, "WordCraft").Selected = true; Call(form, "ShowIconMenu", grid, null); string offers = Items(form); iconMenu.Close();
            byte[] before = File.ReadAllBytes(saved); string window = "", outside = "", line = status.Text;
            await Rename(form, Tile(form, "WordCraft"), async asked => {
                await Task.Delay(100); TextBox field = Part<TextBox>(asked, "RenameField");
                window = String.Join("|", asked.Text, field.Text, field.SelectedText, asked.ActiveControl == field, field.MaxLength, Part<Label>(asked, "RenameHint").Text);
                outside = String.Join(", ", AllControls(asked).Where(control => control.Width < 1 || control.Height < 1 || !asked.ClientRectangle.Contains(asked.RectangleToClient(control.RectangleToScreen(control.ClientRectangle)))).Select(control => control.Name));
                field.Text = "Something else"; await Key(field, Keys.Escape);
            });
            check(offers == "Change icon now... | Restore ArtCraft default... | - | Rename... | Hide from Launcher" && window == "Rename WordCraft|WordCraft|WordCraft|True|60|Only BetterIcon shows this name. Leave it empty to go back to WordCraft." && outside == "",
                "Rename... in an app's menu opens a window with the name its tile has, ready to be typed over (" + offers + "; " + window + "; cut off: " + outside + ")");
            check(File.ReadAllBytes(saved).SequenceEqual(before) && Shown(form).SequenceEqual(Names) && status.Text == line, "Escape there changes nothing");

            await Rename(form, Tile(form, "WordCraft"), async asked => { TextBox field = Part<TextBox>(asked, "RenameField"); field.Text = " Letters "; await Key(field, Keys.Enter); });
            string result = status.Text, tip = Tile(form, "Letters") == null ? "" : Tile(form, "Letters").ToolTipText;
            check(Shown(form).SequenceEqual(lettered) && LaunchList(form).SequenceEqual(lettered) && kept(form) == "WordCraft=Letters" && grid.SelectedItems.Count == 1 && grid.SelectedItems[0].Text == "Letters",
                "With Enter the tile and the tray's launch menu have the new name, at its place among the others, and it is saved (" + String.Join(", ", Shown(form).Skip(10).Take(3)) + "; " + kept(form) + ")");
            check(result == "WordCraft is now called Letters in the Launcher." && (string)Field(form, "launcherResult") == result && tip.StartsWith("Letters (WordCraft)" + Environment.NewLine, StringComparison.Ordinal) && Tile(form, "PhotoCraft").ToolTipText.StartsWith("PhotoCraft" + Environment.NewLine, StringComparison.Ordinal),
                "The Launcher's foot says so, and the tile's tooltip has the app's own name beside it (" + result + "; " + tip.Replace(Environment.NewLine, " / ") + ")");
            check(File.ReadAllBytes(word).SequenceEqual(wordBefore) && Tile(form, "Letters").Entry.Name == "WordCraft", "The shortcut keeps its name and is not written");
            Func<string, string> finds = text => { Call(form, "SetFilter", text); string found = String.Join(", ", Shown(form)); Call(form, "SetFilter", ""); return found; };
            string byNew = finds("let"), byOwn = finds("wordc"), everything = finds("craft");
            check(byNew == "Letters" && byOwn == "Letters" && everything.EndsWith(", Letters", StringComparison.Ordinal) && everything.Split(',').Length == 24, "Typing finds the app by its new name, and by its own after all the others (" + byNew + "; " + byOwn + "; " + everything + ")");
            await Settled(); await Click(grid, Middle(form, "Letters"));
            check(await AppUpdateTests.Until(() => LastUsed(fixture) == "Opened WordCraft", 20), "A click on it opens the app as before (" + LastUsed(fixture) + ")");
            if (!form.Visible) form.ShowManager(); await Task.Delay(100);

            // In the user's own order it keeps its place, and it is hidden and shown by the name it has.
            Call(form, "ReorderApps", Tile(form, "Letters"), 0); await Name(form, Tile(form, "Letters"), "Zebra"); string again = status.Text; bool first = Shown(form)[0] == "Zebra" && live.AppOrder[0] == "WordCraft";
            Call(form, "HideApp", Tile(form, "Zebra").Entry); string hidden = status.Text; bool gone = Tile(form, "Zebra") == null && live.HiddenApps.SequenceEqual(new[] { "WordCraft" }); Call(form, "ShowHiddenApps", "WordCraft");
            check(first && gone && again == "Letters is now called Zebra in the Launcher." && hidden == "Zebra is hidden from the Launcher. The eye beside Settings still shows it." && status.Text == "Zebra is back in the Launcher." && Shown(form)[0] == "Zebra",
                "In the user's own order a renamed app keeps its place, and hiding it says the name it has (" + again + " / " + hidden + " / " + status.Text + ")");
            // Nothing typed, or the app's own name.
            await Name(form, Tile(form, "Zebra"), "  "); string back = status.Text; bool own = Shown(form)[0] == "WordCraft" && kept(form) == "";
            await Name(form, Tile(form, "WordCraft"), "R&D"); string inTray = LaunchItems(form)[0].Text; await Name(form, Tile(form, "R&D"), "WordCraft"); bool typedBack = Shown(form)[0] == "WordCraft" && kept(form) == "";
            check(own && back == "Zebra is called WordCraft again." && inTray == "R&&D" && typedBack, "An empty name brings the app's own back, and so does typing that (" + back + ", " + own + ", " + inTray + ", " + typedBack + ")");
            Call(form, "ResetAppOrder");

            // Of two apps with one name the one whose menu it was gets the new one. A name saved while there was one app is that of both
            // once the other comes, until one of them is renamed.
            Catalog catalog = (Catalog)Field(form, "catalog"); AppEntry[] installed = catalog.Apps; AppEntry pdf = Tile(form, "PdfCraft").Entry; string here = pdf.Shortcut; object reader; Guid readerType = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");
            AppEntry[] twins = installed.Concat(new[] { new AppEntry { Name = "PdfCraft", Application = "PdfCraft", Shortcut = there, Target = Path.Combine(root, "Second place", "ArgumentProbe.exe"), Scope = "AllUsers" } }).ToArray();
            Action<AppEntry[]> use = apps => { catalog.Apps = apps; Call(form, "RenderApps"); Call(form, "BuildTrayMenu"); };
            Func<string> pair = () => TileOf(form, here).Text + ", " + (TileOf(form, there) == null ? "none" : TileOf(form, there).Text); Func<string, string> spoken = shortcut => AccessibleObjectFromWindow(grid.Handle, -4, ref readerType, out reader) != 0 ? null : (string)reader.GetType().InvokeMember("accName", BindingFlags.GetProperty, null, reader, new object[] { TileOf(form, shortcut).Index + 1 });
            use(twins); await Name(form, TileOf(form, there), "Papers"); string one = pair(), oneKept = kept(form), said = spoken(there) + "; " + spoken(here); string[] listed = LaunchList(form).Where(text => text.Contains("PdfCraft") || text.Contains("Papers")).OrderBy(text => text, StringComparer.Ordinal).ToArray();
            check(one == "PdfCraft, Papers" && oneKept == "PdfCraft|" + there + "=Papers" && said.StartsWith("Papers; PdfCraft, ", StringComparison.Ordinal) && listed.Length == 2 && listed[0] == "Papers (shared)" && listed[1].StartsWith("PdfCraft (", StringComparison.Ordinal),
                "One of two apps with the same name is renamed alone, and its new name needs no place beside it (" + one + "; " + oneKept + "; " + said + "; " + String.Join(", ", listed) + ")");
            use(installed); await Name(form, TileOf(form, here), "Documents"); string alone = pair(), aloneKept = kept(form); use(twins); string joined = pair();
            await Name(form, TileOf(form, there), ""); string apart = pair(), apartKept = kept(form); live.LauncherNames = new Dictionary<string, string> { { "pdfcraft", "Documents" } }; use(twins); string both = pair();
            check(alone == "Documents, none" && aloneKept == "PdfCraft=Documents, PdfCraft|" + there + "=Papers" && joined == "Documents, Papers" && apart == "Documents, PdfCraft" && apartKept == "PdfCraft|" + here + "=Documents" && both == "Documents, Documents",
                "A name is remembered while its app is away, and stays with the right one of two when the other gets its own back (" + String.Join(" / ", alone, aloneKept, joined, apart, apartKept, both) + ")");

            // A developer build beside its stable app.
            live.LauncherNames = null; AppUpdateTests.Set(form, "developerBuilds", new[] { new AppEntry { Name = "PhotoCraft Nightly", Application = "PhotoCraft", DeveloperBuild = true, Version = "9.9", Target = Path.Combine(root, "ArgumentProbe.exe") } }); live.ShowDeveloperBuilds = true; use(installed);
            await Name(form, Tile(form, "PhotoCraft Nightly"), "Fresh photos"); LauncherTile build = Tile(form, "Fresh photos");
            check(build != null && build.Entry.DeveloperBuild && build.ToolTipText.StartsWith("Fresh photos (PhotoCraft Nightly)" + Environment.NewLine + "Developer build 9.9", StringComparison.Ordinal) && Tile(form, "PhotoCraft") != null && kept(form) == "dev:PhotoCraft Nightly=Fresh photos" && status.Text == "PhotoCraft Nightly (developer build) is now called Fresh photos in the Launcher.",
                "A developer build can be renamed apart from its stable app (" + kept(form) + "; " + status.Text + ")");
            // While something runs nothing is renamed.
            Call(form, "SetBusy", true, "Working..."); Call(form, "NameApp", "PhotoCraft", "Meanwhile"); Call(form, "ShowIconMenu", grid, null); bool rests = !((ToolStripMenuItem)Field(form, "renameApp")).Enabled && !iconMenu.Visible && Tile(form, "Meanwhile") == null; Call(form, "SetBusy", false, null);
            check(rests, "Rename... rests while BetterIcon is busy");
            await Name(form, Tile(form, "GridCraft"), "Tables");
            return false;
        });

        // The next start, with names nobody can have typed among them.
        Dictionary<string, object> settings = (Dictionary<string, object>)AppUpdateTests.Json.DeserializeObject(File.ReadAllText(saved)); Dictionary<string, object> names = (Dictionary<string, object>)settings["LauncherNames"];
        names["FilmCraft"] = "  "; names["PhotoCraft"] = null; names["Gone app"] = "Elsewhere"; File.WriteAllText(saved, AppUpdateTests.Json.Serialize(settings));
        AppUpdateTests.Session(source, fixture, false, async form => {
            form.ShowManager(); await Task.Delay(100); string[] shown = Shown(form);
            check(shown.SequenceEqual(Names.Where(name => name != "GridCraft").Concat(new[] { "Tables" }).OrderBy(name => name != "ArtCraft Launcher").ThenBy(name => name, StringComparer.CurrentCultureIgnoreCase)) && LaunchList(form).SequenceEqual(shown), "After a restart the names are there, and one that is empty is none (" + String.Join(", ", shown) + ")");
            await Name(form, Tile(form, "Tables"), "Sheets"); string file = kept(form);
            check(file == "Gone app=Elsewhere, GridCraft=Sheets, dev:PhotoCraft Nightly=Fresh photos", "The names of apps that are not there stay for when they are (" + file + ")");
            return false;
        });
    }

    // Every tile switches to its app while that is open, by a click, by Enter and in the tray menu, until Settings says
    // otherwise. The windows are made up, and bringing one forward is noted.
    public static void Switching(string root, string source, Action<bool, string> check)
    {
        CheckWindowRules(check);
        const string Id = "BetterIcon.Test.FilmCraft"; const int Shift = 4;
        FixtureConfig fixture = Fixture(root, "switch", new string[0]);
        // FilmCraft has a program of its own. The others are one program with one option, so WordCraft's ID alone doesn't tell it.
        string film = Path.Combine(root, "Film program", "film.exe"), filmLink = Path.Combine(fixture.ShortcutDirectory[0], "FilmCraft.lnk"), wordId = "BetterIcon.Test.WordCraft";
        Directory.CreateDirectory(Path.GetDirectoryName(film)); File.Copy(Path.Combine(root, "LaunchProbe.exe"), film, true); File.Delete(filmLink);
        ReapplyTests.WriteShortcut(filmLink, film, "\"" + Path.Combine(root, "launches.txt") + "\" \"FilmCraft\"", null, null); SetAppId(filmLink, Id); SetAppId(Path.Combine(fixture.ShortcutDirectory[0], "WordCraft.lnk"), wordId);
        Func<int> opened = () => Directory.GetFiles(root, "launches.txt.*.launched").Length;
        Func<LauncherForm, string> items = form => String.Join(" | ", ((ContextMenuStrip)Field(form, "iconMenu")).Items.Cast<ToolStripItem>().Where(item => item.Available).Select(item => item is ToolStripSeparator ? "-" : item.Text + (((ToolStripMenuItem)item).Checked ? " (on)" : "") + (item.Enabled ? "" : " (off)")));
        AppUpdateTests.Session(source, fixture, false, async form => {
            ListView grid = Grid(form); Label status = (Label)Field(form, "status"); TabControl pages = (TabControl)Field(form, "pages"); ContextMenuStrip iconMenu = (ContextMenuStrip)Field(form, "iconMenu"); Preferences live = (Preferences)Field(form, "preferences");
            AppUpdateTests.Set(form, "trayAnchor", (Point?)Screen.PrimaryScreen.WorkingArea.Location);
            form.ShowManager(); form.TopMost = true; pages.SelectedIndex = 0; await Task.Delay(200);
            Func<string, bool> read = text => AppUpdateTests.Json.Deserialize<Preferences>(text).SwitchToOpen;
            check(((Func<IList<OpenWindow>>)Field(form, "openWindows"))().Count == 0 && new Preferences().SwitchToOpen && live.SwitchToOpen && read("{\"IconSize\":64}") && read("{\"SwitchApps\":[]}") && read("{\"SwitchApps\":[\"FilmCraft\"]}") && !read("{\"SwitchToOpen\":false}"),
                "A test copy knows no windows of the real desktop, and switching to open apps is on from the start, also after an earlier version");
            List<OpenWindow> windows = new List<OpenWindow>(); List<int> brought = new List<int>(); int looks = 0, wait = 0; bool allowed = true;
            AppUpdateTests.Set(form, "openWindows", new Func<IList<OpenWindow>>(() => { Interlocked.Increment(ref looks); if (wait > 0) Thread.Sleep(wait); return windows.ToArray(); }));
            AppUpdateTests.Set(form, "bringForward", new Func<IntPtr, bool>(handle => { brought.Add(handle.ToInt32()); return allowed; }));
            // One use of the tile, and what came of it: what was brought forward, how often the app was opened, the status line.
            Func<Action, Task<string>> comes = async use => {
                await Settled(); if (!form.Visible) { form.ShowManager(); pages.SelectedIndex = 0; await Task.Delay(100); }
                int receipts = opened(), before = Used(fixture).Length; brought.Clear(); status.Text = "Something was done."; use();
                await AppUpdateTests.Until(() => Used(fixture).Length > before, 5); await Task.Delay(400);
                // That an app opened, or came forward, is seen: the status line keeps what it says.
                return (brought.Count == 0 ? "none" : String.Join("+", brought)) + ", " + (opened() - receipts) + ", " + String.Join("+", Used(fixture).Skip(before).Select(one => one.Key)) + (status.Text == "Something was done." ? "" : " (" + status.Text + ")");
            };
            Action<string, int> click = (name, keys) => { IntPtr at = At(Middle(form, name)); PostMessage(grid.Handle, 0x0200, new IntPtr(keys), at); PostMessage(grid.Handle, 0x0201, new IntPtr(1 | keys), at); PostMessage(grid.Handle, 0x0202, new IntPtr(keys), at); };
            Action<string> menu = name => Call(form, "ShowIconMenu", grid, (Point?)Middle(form, name));
            const string Opened = "none, 1, Opened FilmCraft", Switched = "77, 0, Switched to FilmCraft";
            windows.Add(new OpenWindow { Handle = new IntPtr(76), Id = "BetterIcon.Test.Other", Program = @"C:\Other\other.exe" }); windows.Add(new OpenWindow { Handle = new IntPtr(77), Id = Id, Program = @"C:\Film\film.exe", Minimized = true });

            string byClick = await comes(() => click("FilmCraft", 0)), byKey = await comes(() => { Tile(form, "FilmCraft").Selected = Tile(form, "FilmCraft").Focused = true; grid.Focus(); PostMessage(grid.Handle, 0x0100, new IntPtr((int)Keys.Enter), new IntPtr(1)); });
            ToolStripMenuItem launch = LaunchItems(form).Single(item => item.Text == "FilmCraft"); string byTray = await comes(() => launch.PerformClick());
            check(byClick == Switched && byKey == Switched && byTray == Switched, "With nothing chosen first, a click, Enter and the tray's launch menu bring the window of an app that is open forward and open nothing (" + String.Join(" / ", byClick, byKey, byTray) + ")");
            string shiftClick = await comes(() => click("FilmCraft", Shift)), shiftKey = await comes(() => { Tile(form, "FilmCraft").Selected = true; grid.Focus(); Call(form, "HandlePopupKey", Keys.Shift | Keys.Enter); });
            check(shiftClick == Opened && shiftKey == Opened, "Shift with the click or with Enter opens another window of the app (" + String.Join(" / ", shiftClick, shiftKey) + ")");
            // Without an app ID, the options its shortcut starts it with leave nothing to know its window by, also where its own
            // program has one open.
            windows.Insert(0, new OpenWindow { Handle = new IntPtr(75), Id = wordId, Program = Tile(form, "WordCraft").Entry.Target }); windows.Insert(0, new OpenWindow { Handle = new IntPtr(74), Program = Tile(form, "NoteCraft").Entry.Target }); looks = 0;
            string plainAfter = await comes(() => click("FilmCraft", 0)), untold = await comes(() => click("NoteCraft", 0)), alike = await comes(() => click("WordCraft", 0)); windows.RemoveRange(0, 2);
            check(plainAfter == Switched && untold == "none, 1, Opened NoteCraft" && alike == "none, 1, Opened WordCraft" && looks == 3, "The next click without Shift switches again. An app whose window can't be told opens as before, also one with an ID where other tiles start the same program (" + plainAfter + " / " + untold + " / " + alike + ", " + looks + ")");
            // The tile's menu has nothing of it, and its tooltip says what a click does.
            menu("FilmCraft"); string offers = items(form); iconMenu.Close(); string tip = Tile(form, "FilmCraft").ToolTipText;
            check(offers.EndsWith(" | - | Rename... | Hide from Launcher", StringComparison.Ordinal) && !offers.Contains("Switch") && !offers.Contains("another window") && tip.Contains("Click to open it, or to switch to it when it's open. Shift+click opens another window. Right-click to change its icon, restore its own, rename it or hide it."), "A tile's menu has no item for switching: its tooltip says what a click and Shift do (" + offers + "; " + tip.Replace(Environment.NewLine, " / ") + ")");

            // Where no window can be brought forward, the app opens as it did.
            allowed = false; string refused = await comes(() => click("FilmCraft", 0)); allowed = true;
            wait = 1500; DateTime since = DateTime.UtcNow; looks = 0;
            string late = await comes(() => { since = DateTime.UtcNow; Tile(form, "FilmCraft").Selected = true; Call(form, "LaunchSelected"); Call(form, "LaunchSelected"); }); int asked = looks; wait = 0;
            long took = (long)(Used(fixture).Select(one => one.Value.ToUniversalTime()).DefaultIfEmpty(since).Last() - since).TotalMilliseconds;
            AppEntry[] builds = (AppEntry[])Field(form, "developerBuilds"); AppUpdateTests.Set(form, "developerBuilds", new[] { new AppEntry { DeveloperBuild = true, Name = "FilmCraft Nightly", Application = "FilmCraft", Target = @"C:\FILM\film.exe" } });
            string nightly = await comes(() => click("FilmCraft", 0)); AppUpdateTests.Set(form, "developerBuilds", builds);
            windows.RemoveAt(1); string closed = await comes(() => click("FilmCraft", 0));
            check(refused == "77, 1, Opened FilmCraft" && late == Opened && asked == 1 && took >= 350 && took < 1300 && nightly == Opened && closed == Opened,
                "The app opens as ever when Windows refuses, when there is no answer in time, when the window is a developer build's and when there is none. A second click meanwhile does nothing (" + String.Join(" / ", refused, late + " after " + took + " ms, asked " + asked, nightly, closed) + ")");

            // A folder on the way to the program is a link to the one of its version, as Scoop makes them. Windows says of the open program where it really is.
            string versions = Path.Combine(root, "linked"), tool = Path.Combine(versions, "1.2.3", "tool.exe"), current = Path.Combine(versions, "current"); Directory.CreateDirectory(Path.GetDirectoryName(tool)); File.Copy(Path.Combine(root, "LaunchProbe.exe"), tool);
            using (Process link2 = Process.Start(new ProcessStartInfo("cmd.exe", "/d /c mklink /J \"" + current + "\" \"" + Path.GetDirectoryName(tool) + "\" >nul") { UseShellExecute = false, CreateNoWindow = true })) link2.WaitForExit();
            Func<AppEntry, Task<string>> finds = async entry => { OpenWindow one = await (Task<OpenWindow>)Call(form, "FindWindow", entry); return one == null ? "none" : one.Handle.ToString(); };
            AppEntry linked = new AppEntry { Name = "Tool", Application = "tool", Target = Path.Combine(current, "tool.exe"), Arguments = "" }, nightlyTool = new AppEntry { DeveloperBuild = true, Name = "Tool Nightly", Target = linked.Target, Arguments = "--launch-profile nightly-v1" };
            windows.Add(new OpenWindow { Handle = new IntPtr(78), Id = Id, Program = tool }); string throughLink = await finds(linked), noBuild = await finds(Tile(form, "FilmCraft").Entry);
            AppUpdateTests.Set(form, "developerBuilds", new[] { nightlyTool }); string itsBuild = await finds(nightlyTool), stableOnly = await finds(Tile(form, "FilmCraft").Entry); AppUpdateTests.Set(form, "developerBuilds", builds); windows.RemoveAt(1);
            check(File.Exists(linked.Target) && throughLink == "78" && noBuild == "78" && itsBuild == "78" && stableOnly == "none",
                "An app that is reached through a link to its folder is found while it is open, and a developer build there is kept apart from its stable app (" + String.Join(", ", throughLink, noBuild, itsBuild, stableOnly) + ")");

            // The first question for a shortcut's app ID takes long. It was asked before the first click.
            FieldInfo shell = typeof(LauncherForm).GetField("shellReady", Instance); Task ready = shell == null ? null : (Task)shell.GetValue(form);
            check(ready != null && ready.IsCompleted, "Windows' shell is ready for a tile's first click once the apps are known");
            // A popup that hid itself when it was left, as a menu does, doesn't get the keys in the place of its app's window, although
            // Windows still names it. One that shows does, and the one of a minimized app, which is hidden with it.
            using (Form app = new Form { Text = "App", StartPosition = FormStartPosition.Manual, Location = Screen.PrimaryScreen.WorkingArea.Location, Size = new Size(300, 200) }) using (Form popup = new Form { Text = "Popup", StartPosition = FormStartPosition.Manual, Location = Screen.PrimaryScreen.WorkingArea.Location, Size = new Size(200, 120) }) {
                app.Show(); popup.Owner = app; Action leave = () => { popup.Show(); SetActiveWindow(popup.Handle); Application.DoEvents(); SetActiveWindow(form.Handle); Application.DoEvents(); };
                Func<string> front = () => (GetLastActivePopup(app.Handle) == popup.Handle ? "named " : "") + (RunningApp.Front(app.Handle) == popup.Handle ? "popup" : RunningApp.Front(app.Handle) == app.Handle ? "app" : "another");
                leave(); string shown = front(); popup.Hide(); Application.DoEvents(); string hidden = front(); leave(); app.WindowState = FormWindowState.Minimized; Application.DoEvents(); string away = front();
                check(shown == "named popup" && away == "named popup" && hidden == "named app", "An app's window gets the keys itself when its last popup is hidden. A popup that shows gets them, also over a minimized app (" + shown + ", " + away + ", " + hidden + ")");
            }

            // The one switch, on the Settings page. It rests while something runs.
            windows.Add(new OpenWindow { Handle = new IntPtr(77), Id = Id, Program = @"C:\Film\film.exe" }); SettingsPage.Open(form); SettingsPage.Row row = SettingsPage.Any(form, "SwitchToOpenSetting"); bool on = row.Checked && row.Enabled && SettingsPage.Offered(form, "SwitchToOpenSetting");
            Call(form, "SetBusy", true, null); bool rests = !row.Enabled; Call(form, "SetBusy", false, null);
            row.PerformClick(); string told = status.Text, plain = Tile(form, "FilmCraft").ToolTipText; bool off = !row.Checked && !live.SwitchToOpen && !AppUpdateTests.Saved(fixture).SwitchToOpen; SettingsPage.Close(form); pages.SelectedIndex = 0; looks = 0;
            string each = await comes(() => click("FilmCraft", 0));
            check(on && rests && off && row.Text == "Switch to apps that are already open" && row.Hint.Text == "Shift+click opens another window." && told == "The Launcher opens an app each time, also while it is open." && each == Opened && looks == 0 && plain.Contains("Click to open. Right-click") && !plain.Contains("Shift"),
                "Settings has one switch for it, on from the start. Off, a tile opens its app each time, says so, and no window is looked for (" + on + ", " + rests + ", " + off + ", " + row.Text + ", " + told + ", " + each + ", " + looks + ", " + plain.Replace(Environment.NewLine, " / ") + ")");
            return false;
        });
        // The next start, and on again.
        AppUpdateTests.Session(source, fixture, false, async form => {
            form.ShowManager(); ((TabControl)Field(form, "pages")).SelectedIndex = 0; await Task.Delay(200);
            SettingsPage.Open(form); SettingsPage.Row row = SettingsPage.Any(form, "SwitchToOpenSetting"); bool kept = !row.Checked && !((Preferences)Field(form, "preferences")).SwitchToOpen; string before = Tile(form, "FilmCraft").ToolTipText;
            row.PerformClick(); string told = ((Label)Field(form, "status")).Text, after = Tile(form, "FilmCraft").ToolTipText; SettingsPage.Close(form);
            check(kept && row.Checked && AppUpdateTests.Saved(fixture).SwitchToOpen && told == "The Launcher switches to apps that are already open." && !before.Contains("switch to it") && after.Contains("switch to it"), "The choice is there at the next start, and can be taken back (" + kept + ", " + told + ")");
            return false;
        });
    }

    // Two flat pictures for hidden apps, one white and one black: drawn faintly, each is much closer to the background than it was.
    static bool Contrasts(LauncherForm form, string root)
    {
        ListView grid = Grid(form); IList<Bitmap> artwork = (IList<Bitmap>)Field(form, "appArtwork"); Color back = grid.BackColor;
        foreach (Color color in new[] { Color.White, Color.Black, Color.Red }) {
            LauncherTile tile = Tile(form, "NoteCraft"); Bitmap image = artwork[tile.ImageIndex], old = (Bitmap)image.Clone();
            try {
                using (Graphics canvas = Graphics.FromImage(image)) canvas.Clear(color);
                using (Bitmap copy = (Bitmap)image.Clone()) using (Bitmap picture = Picture(grid)) {
                    Color seen = picture.GetPixel(Middle(form, "NoteCraft").X, Middle(form, "NoteCraft").Y);
                    int gray = (int)Math.Round(color.R * 0.299 + color.G * 0.587 + color.B * 0.114);
                    Func<int, int, bool> near = (value, under) => Math.Abs(value - (under + (gray - under) * 0.32)) <= 4;
                    if (!near(seen.R, back.R) || !near(seen.G, back.G) || !near(seen.B, back.B) || image.GetPixel(3, 3).ToArgb() != copy.GetPixel(3, 3).ToArgb()) return false;
                }
            }
            finally { using (Graphics canvas = Graphics.FromImage(image)) { canvas.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy; canvas.DrawImageUnscaled(old, 0, 0); } old.Dispose(); }
        }
        return true;
    }
}
