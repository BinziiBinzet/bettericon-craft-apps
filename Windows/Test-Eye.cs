// Hidden apps in the Launcher and the eye that shows them: 24 apps of which four are hidden, as in the design. The apps'
// shortcuts open only a probe, which writes a receipt each time it is opened.
using System;
using System.Collections.Generic;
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
        return ((ContextMenuStrip)Field(form, "trayMenu")).Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Launch an ArtCraft app").DropDownItems.OfType<ToolStripMenuItem>().ToArray();
    }
    static string[] LaunchList(LauncherForm form) { return LaunchItems(form).Select(item => item.Text).ToArray(); }
    static ToolStripMenuItem MenuItem(LauncherForm form) { return (ToolStripMenuItem)Field(form, "hideApp"); }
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
    static Bitmap Picture(Control control) { Bitmap image = new Bitmap(control.Width, control.Height); control.DrawToBitmap(image, new Rectangle(Point.Empty, control.Size)); return image; }

    static FixtureConfig Fixture(string root, string name, string[] hidden)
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
            check(Shown(form).SequenceEqual(twenty) && LaunchList(form).SequenceEqual(twenty) && eye.Visible && eye.Enabled && !eye.Checked && tips.GetToolTip(eye) == "Show hidden apps" && ((Control)Field(form, "launcherShortcut")).Text == "Launcher shortcut \u00b7 Disabled",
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

            // What a hidden tile says, and that it does not open.
            await ClickEye(form);
            LauncherTile note = Tile(form, "NoteCraft");
            string native = null; object window; Guid accessible = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");
            if (AccessibleObjectFromWindow(grid.Handle, -4, ref accessible, out window) == 0) native = (string)window.GetType().InvokeMember("accName", BindingFlags.GetProperty, null, window, new object[] { note.Index + 1 });
            check(note.ToolTipText.EndsWith("Hidden. Right-click and choose Show in Launcher.", StringComparison.Ordinal) && !note.ToolTipText.Contains("Click to open") && Tile(form, "PdfCraft").ToolTipText.Contains("Click to open") && native == "NoteCraft, hidden" && note.Text == "NoteCraft",
                "A hidden app's tooltip says how to show it, and assistive technology hears that it is hidden (" + native + ")");
            await Settled();
            int receipts = opened();
            await Click(grid, Middle(form, "NoteCraft"));
            bool chosen = grid.SelectedItems.Count == 1 && grid.SelectedItems[0].Text == "NoteCraft";
            PostMessage(grid.Handle, 0x0203, new IntPtr(1), At(Middle(form, "NoteCraft"))); PostMessage(grid.Handle, 0x0202, IntPtr.Zero, At(Middle(form, "NoteCraft"))); await Task.Delay(150); // WM_LBUTTONDBLCLK
            await Click(grid, Middle(form, "NoteCraft")); await Key(grid, Keys.Enter); Call(form, "LaunchSelected"); Call(form, "Launch", note.Entry);
            await Task.Delay(3 * SystemInformation.DoubleClickTime);
            check(chosen && opened() == receipts, "A hidden app is selected by a click and does not open: not by one, not by a double-click, and not with Enter");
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
            check(one.SequenceEqual(new[] { "MailCraft", "MaterialCraft" }) && two.SequenceEqual(new[] { "MaterialCraft" }) && ready == "MaterialCraft", "Typed letters look among the hidden apps only while the eye is open, and ready the first app that opens (" + String.Join(", ", one) + " / " + String.Join(", ", two) + " / " + ready + ")");
            Call(form, "ToggleHiddenApps"); Call(form, "SetFilter", "ca"); grid.Focus(); receipts = opened();
            string only = Shown(form).Single() + (grid.SelectedItems.Count == 1 ? " selected" : ""); await Key(grid, Keys.Enter); await Task.Delay(500); string verb = await menuByKey("CADCraft"); iconMenu.Close();
            bool none = !((bool)grid.GetType().GetProperty("CanReorder").GetValue(grid, null));
            check(only == "CADCraft selected" && opened() == receipts && verb == "Show in Launcher", "When only a hidden app matches, it can be reached for its menu, and Enter does not open it");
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

            // The filter stands in the shortcut's place while there is one.
            string shortcut = link.Text, tip = tips.GetToolTip(link); bool asLink = link.LinkArea.Length == link.Text.Length && link.TabStop && tip.Length > 0;
            await type("ph");
            string typed = link.Text; int height = foot.Height;
            bool asWords = link.LinkArea.Length == 0 && link.Links.Count == 0 && !link.TabStop && tips.GetToolTip(link) == "" && link.AccessibleName == typed && fits();
            double contrast = AppAppearance.Contrast(link.ForeColor, foot.BackColor);
            await Click(link, new Point(link.Width / 2, link.Height / 2)); bool opens = dialogOpen();
            check(asLink && Shown(form).SequenceEqual(new[] { "PhotoCraft" }) && typed == "Apps starting with \u2018ph\u2019 \u00b7 Escape shows all" && asWords && contrast >= 4.5 && !opens && height == foot.Height,
                "What was typed stands at the Launcher's foot in the shortcut's place, as words and not as a link (" + typed + ", contrast " + contrast.ToString("0.0") + ")");
            form.Size = new Size(300, 260); string narrow = link.Text; bool narrowFits = fits() && grid.Items[0].Bounds.Bottom <= grid.ClientSize.Height;
            await type("otocraft from a very long name"); string unmatched = link.Text; bool longFits = fits() && grid.Items.Count == 0;
            form.Size = new Size(1000, 640); Application.DoEvents(); string cut = link.Text; bool cutFits = fits();
            check(narrowFits && narrow.Length < typed.Length && narrow.Contains("\u2018ph\u2019") && longFits && cutFits && unmatched.StartsWith("\u2018photocraft", StringComparison.Ordinal) && cut.Contains("\u2026\u2019"),
                "In the smallest window the typed text is said more shortly, a long one is cut, and neither reaches the eye (" + narrow + " / " + unmatched + " / " + cut + ")");
            await Key(grid, Keys.Escape);
            check(form.Visible && Shown(form).Length == 24 && link.Text == shortcut && link.LinkArea.Length == shortcut.Length && link.TabStop && tips.GetToolTip(link) == tip && link.AccessibleName == shortcut, "Escape shows all apps and the shortcut again, and leaves the window open");
            check(pages.TabPages[0].ToolTipText.Contains("type the start of its name") && !pages.TabPages[0].ToolTipText.Contains("part of"), "The tab's tooltip says what typing does: " + pages.TabPages[0].ToolTipText);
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
            check(await AppUpdateTests.Until(() => opened() == receipts + 1, 20) && status.Text == "Opened DesignCraft.", "Return opens the app with the frame, not the one under the pointer (" + status.Text + ")");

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
