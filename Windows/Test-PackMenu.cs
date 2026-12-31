// The menu a pack list opens: its rows by creator, the user's own packs on their field of color, how it opens and closes, its keys, and
// where it, its submenus and the sample icons stand.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BetterIcon.Tray;

static class PackMenuTests
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const string Gap = "  \u00B7  ", Own = Gap + "your own pack", InUse = Gap + "In use", Download = Gap + "Download";
    static readonly Type Picker = typeof(LauncherForm).Assembly.GetType("BetterIcon.Tray.PackPicker", true);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool GetKeyboardState(byte[] keys);
    [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] keys);

    public static void Run(string root, string source, Action<bool, string> check)
    {
        Rows(check);
        Field(check);
        HighContrast(check);
        TooTall(check);
        OpenAndClosed(check);
        InTheWindow(root, source, check);
    }

    static ThemeEntry Pack(string author, string name, Action<ThemeEntry> set = null)
    {
        ThemeEntry pack = new ThemeEntry { Id = "Some/" + author + "/" + name, Name = name, Author = author, Icons = new ThemeIcon[0], NeedsDownload = true };
        if (set != null) set(pack);
        return pack;
    }
    static ThemeEntry Mine(string name, string author) { string library = name.GetHashCode().ToString("x8").PadLeft(32, 'a'); return new ThemeEntry { Id = "User/" + library + "/" + new string('b', 32), LibraryId = library, Name = name, Author = author, Managed = true, Icons = new ThemeIcon[0] }; }
    static readonly ThemeEntry Original = new ThemeEntry { Id = ThemeEntry.DefaultThemeId, Name = "ArtCraft default", IsDefault = true, Icons = new ThemeIcon[0] };

    // A pack list in a window of its own.
    sealed class Host : IDisposable
    {
        public readonly Form Window; public readonly ComboBox List; public int Chosen;
        public Host()
        {
            Window = new Form { Text = "[TEST] Pack list", Font = new Font("Segoe UI", 10F), FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, ClientSize = new Size(340, 80) };
            Rectangle work = Screen.PrimaryScreen.WorkingArea; Window.Location = new Point(work.Left + 40, work.Top + 40);
            List = (ComboBox)Activator.CreateInstance(Picker, true); List.DropDownStyle = ComboBoxStyle.DropDownList; List.AccessibleName = "App icon pack"; List.SetBounds(20, 20, 300, 32);
            Window.Controls.Add(List); Window.Show(); Look("Dark", "sage", false);
            Picker.GetEvent("PackChosen").AddEventHandler(List, new EventHandler(delegate { Chosen++; }));
        }
        public AppearancePalette Palette { get; private set; }
        public void Look(string mode, string style, bool contrast) { Palette = contrast ? AppAppearance.Resolve("Dark", false, true) : AppAppearance.Resolve(mode, null, false, style); AppAppearance.Apply(Window, Palette); Application.DoEvents(); }
        public ToolStripDropDown Fill(string inUse, string[] news, params object[] entries)
        {
            List.DroppedDown = false; List.Items.Clear(); List.Items.AddRange(entries); List.SelectedItem = entries[0];
            Picker.GetMethod("Describe", Any).Invoke(List, new object[] { inUse, news }); return OpenList.Open(List);
        }
        public void Dispose() { if (!List.IsDisposed) List.DroppedDown = false; Window.Dispose(); }
    }

    // What stands in the menu for a set of packs, given in the order the window gives them.
    static void Rows(Action<bool, string> check)
    {
        ThemeEntry apple = Mine("apple", null), zebra = Mine("Zebra", "Ann"), used = Pack("Ann", "One", pack => { pack.NeedsDownload = false; pack.Downloaded = true; }), come = Pack("Bo", "Alpha"), update = Pack("Bo", "Beta", pack => { pack.NeedsDownload = false; pack.UpdateAvailable = true; });
        object[] first = { Original, apple, zebra, used, Pack("Ann", "Two"), come, update, Pack("Bo", "Alpha Expanded", pack => pack.Expanded = true), Pack("Cy", "Gone", pack => { pack.NeedsDownload = false; pack.Withdrawn = pack.Downloaded = true; }), Pack("Cy", "Here", pack => { pack.NeedsDownload = false; pack.Downloaded = true; }) };
        ThemeEntry[] single = { Pack("Dee", "Walnut"), Pack("Eli", "Root"), Pack("Fay", "Birch"), Pack("Gus", "R&D") };
        using (Host host = new Host()) {
            string many = OpenList.Words(host.Fill(used.Id, new[] { come.Id, update.Id }, first.Concat(single).ToArray())), shown = String.Join(", ", OpenList.Rows(OpenList.Menu(host.List)).Skip(3).Select(OpenList.State));
            check(many == "ArtCraft default, |, apple" + Own + ", Zebra / Ann" + Own + ", |, Ann" + Gap + "2 packs" + InUse + " > [One" + InUse + ", Two" + Download + "], Bo" + Gap + "3 packs" + Gap + "New" + Gap + "Update available > [Alpha" + Gap + "New, Beta" + Gap + "Update available, |, Alpha Expanded" + Download +
                "], Cy" + Gap + "2 packs > [Gone" + Gap + "No longer offered, Here" + Gap + "Downloaded], More creators" + Gap + "4 packs > [Birch / Fay" + Download + ", Eli" + Download + ", R&D / Gus" + Download + ", Walnut / Dee" + Download + "]" && shown == "In use, New" + Gap + "Update available, 2 packs, 4 packs",
                "The menu has the original icons, the user's own packs, then the creators with their packs, expanded ones after a line, and those with a single pack together at the end. A creator's row shows how many there are, or what there is to know of them, and assistive technology hears both (" + many + "; " + shown + ")");
            string few = OpenList.Words(host.Fill(null, null, new object[] { "Original file icons" }.Concat(first.Skip(3).Take(2)).Concat(single.Skip(1)).ToArray()));
            check(few == "Original file icons, |, Ann" + Gap + "2 packs > [One" + Gap + "Downloaded, Two" + Download + "], Birch / Fay" + Download + ", Eli" + Download + ", R&D / Gus" + Download, "The packs of three such creators stand in the menu itself, after the others, and there is no line where nothing is (" + few + ")");
            string alone = OpenList.Words(host.Fill(ThemeEntry.DefaultThemeId, null, Original)), own = OpenList.Words(host.Fill(apple.Id, null, Original, apple));
            check(alone == "ArtCraft default" + InUse && own == "ArtCraft default, |, apple" + Own + InUse, "A list with nothing but the original icons, or with one pack of the user's own, has just that (" + alone + "; " + own + ")");
            // The creator that has the pack in use and an update of it says both, the use first.
            used.UpdateAvailable = true; string both = OpenList.State(OpenList.Rows(host.Fill(used.Id, null, first)).Single(row => row.Text == "Ann")); used.UpdateAvailable = false;
            check(both == "In use" + Gap + "Update available", "What is in use comes first at a creator's name (" + both + ")");
            // The window takes an opened list for seen, which says so while the menu is made.
            host.Fill(used.Id, new[] { come.Id }, first); host.List.DroppedDown = false; EventHandler seen = delegate { Picker.GetMethod("Describe").Invoke(host.List, new object[] { used.Id, new string[0] }); }; host.List.DropDown += seen;
            Func<string> says = () => OpenList.State(OpenList.RowOf(host.List, come)) + ", " + OpenList.State(OpenList.Rows(OpenList.Menu(host.List)).Single(row => row.Text == "Bo"));
            string[] news = new string[3]; for (int i = 0; i < 3; i++) { OpenList.Open(host.List); news[i] = says(); host.List.DroppedDown = i == 0; if (i == 0) { seen(null, null); news[i] += ", " + says(); host.List.DroppedDown = false; } } host.List.DropDown -= seen;
            check(news[0] == "New, New" + Gap + "Update available, New, New" + Gap + "Update available" && news[1] == "Download, Update available" && news[2] == news[1], "A pack that came is new as long as the list is open that shows it first, and no longer the next time (" + String.Join("; ", news) + ")");
            // Each entry is there once, and is the one that is taken.
            object[] all = first.Concat(single).ToArray(); ToolStripDropDown menu = host.Fill(null, null, all); ToolStripMenuItem[] entries = OpenList.Entries(menu);
            bool once = entries.Length == all.Length && entries.Select(OpenList.Entry).OrderBy(one => Array.IndexOf(all, one)).SequenceEqual(all); List<string> wrong = new List<string>();
            foreach (object entry in all.Skip(1)) { OpenList.Open(host.List); int before = host.Chosen; OpenList.Click(OpenList.RowOf(host.List, entry)); if (host.List.SelectedItem != entry || host.List.DroppedDown || host.Chosen != before + 1) wrong.Add(entry + " " + host.List.DroppedDown + " " + (host.Chosen - before)); }
            check(once && wrong.Count == 0, "Every entry of the list has one row, and a click on it takes that entry, says so once, and closes the menu (" + entries.Length + " of " + all.Length + "; " + String.Join(", ", wrong) + ")");
        }
    }

    static Bitmap Draw(Control control) { Bitmap image = new Bitmap(control.Width, control.Height, PixelFormat.Format32bppArgb); control.DrawToBitmap(image, new Rectangle(Point.Empty, control.Size)); return image; }
    static bool Near(Color one, Color other) { return Math.Abs(one.R - other.R) + Math.Abs(one.G - other.G) + Math.Abs(one.B - other.B) <= 6; }
    // How far this color goes without a break along a row, above its letters: the width of the field there.
    static int Wide(Bitmap image, Rectangle row, Color color)
    {
        int y = row.Top + row.Height / 4, run = 0, longest = 0;
        for (int x = row.Left; x < row.Right; x++) { run = Near(image.GetPixel(x, y), color) ? run + 1 : 0; longest = Math.Max(longest, run); }
        return longest;
    }
    // A name of the user's own stands on the theme's accent, in the menu and in the closed list, and no other does.
    static void Field(Action<bool, string> check)
    {
        List<string> wrong = new List<string>(); double weakest = 99; int looks = 0;
        ThemeEntry own = Mine("Own pack", "Ann"), other = Pack("Bo", "Another pack", pack => pack.NeedsDownload = false);
        using (Host host = new Host()) foreach (string style in AppBranding.Styles.Concat(new[] { "" })) foreach (string mode in new[] { "Dark", "Light" }) {
            bool contrast = style == ""; if (contrast && mode == "Light") continue;
            host.Look(mode, contrast ? "sage" : style, contrast); AppearancePalette p = host.Palette; looks++; string name = (contrast ? "High contrast of Windows" : style + " " + mode) + ": ";
            double reads = AppAppearance.Contrast(p.AccentText, p.Accent); weakest = Math.Min(weakest, reads); if (reads < 4.5) wrong.Add(name + "contrast " + reads.ToString("0.0"));
            ToolStripDropDown menu = host.Fill(null, null, Original, own, other); ToolStripMenuItem mine = OpenList.RowOf(host.List, own), theirs = OpenList.RowOf(host.List, other);
            int text = TextRenderer.MeasureText(own.FullTitle, host.List.Font).Width; Func<int, bool> fits = field => field > text * 0.8 && field < text * 1.3 + 8;
            foreach (bool selected in new[] { false, true }) {
                OpenList.Point(selected ? mine : theirs);
                using (Bitmap image = Draw(menu)) {
                    int field = Wide(image, mine.Bounds, p.Accent);
                    bool letters = Enumerable.Range(mine.Bounds.Left, mine.Width).Any(x => Enumerable.Range(mine.Bounds.Top, mine.Height).Any(y => AppAppearance.Contrast(image.GetPixel(x, y), p.Accent) >= Math.Min(4.5, reads) * 0.8 && Near(image.GetPixel(x, y), p.AccentText)));
                    // In Windows' high contrast a selected row has the field's own color, and the field an edge.
                    if (!letters || !(contrast && selected) && !fits(field)) wrong.Add(name + "menu " + field + " of " + text + (selected ? " selected" : "") + (letters ? "" : ", no words"));
                    if (!(contrast && !selected) && Wide(image, theirs.Bounds, p.Accent) > text / 4) wrong.Add(name + "another pack has it");
                }
            }
            host.List.DroppedDown = false; host.Window.ActiveControl = null;
            foreach (object chosen in new object[] { own, other }) foreach (bool enabled in new[] { true, false }) {
                host.List.SelectedItem = chosen; host.List.Enabled = enabled; Application.DoEvents();
                using (Bitmap image = Draw(host.List)) { int field = Wide(image, new Rectangle(3, 3, host.List.Width - 40, host.List.Height - 6), p.Accent); if (chosen == own ? !fits(field) : field > text / 4) wrong.Add(name + "closed " + chosen + (enabled ? " " : " disabled ") + field); }
            }
            host.List.Enabled = true;
        }
        check(looks == 2 * AppBranding.Styles.Length + 1 && wrong.Count == 0, "In every theme the user's own packs, and no others, stand on a field of the accent color, in the menu and in the closed list, with words that read on it (" + looks + " looks, weakest contrast " + weakest.ToString("0.0") + "; " + String.Join("; ", wrong.Take(6)) + ")");
        // Long names end in an ellipsis, and what is said of the pack stays whole. The menu is at least as wide as the list.
        using (Host host = new Host()) {
            ThemeEntry big = Mine(new string('W', 64), new string('M', 64)), plain = Pack("Bo", new string('W', 64)), update = Pack("Bo", "Short", pack => pack.UpdateAvailable = true); big.UpdateAvailable = plain.UpdateAvailable = true;
            ToolStripDropDown menu = host.Fill(null, null, Original, big, plain, update); Rectangle work = Screen.PrimaryScreen.WorkingArea; List<string> cut = new List<string>();
            foreach (object entry in new object[] { big, plain }) {
                ToolStripMenuItem row = OpenList.RowOf(host.List, entry); OpenList.Point(row); OpenList.Leave(row.Owner); ToolStripDropDown rows = (ToolStripDropDown)row.Owner;
                if (rows.Width > work.Width / 2 || rows.Width < 300 || row.ToolTipText != row.Text) cut.Add(rows.Width + " wide, " + row.ToolTipText);
            }
            ToolStripMenuItem small = OpenList.RowOf(host.List, update); if (small.ToolTipText != null) cut.Add("a tip for a short name");
            host.Fill(null, null, Original); if (OpenList.Menu(host.List).Width < host.List.Width) cut.Add("narrower than the list: " + OpenList.Menu(host.List).Width);
            check(cut.Count == 0, "A name that has no room is told whole where the pointer rests, and the menu is as wide as the list, or wider for its rows, but never half a screen (" + String.Join("; ", cut) + ")");
        }
    }

    // Windows' high contrast, as Windows Forms draws it then: it highlights the row under the pointer, and a creator's as long as its submenu
    // shows. The words on the highlight have its own color, also in the menu of BetterIcon's own icons, where the chosen one is highlighted.
    static void HighContrast(Action<bool, string> check)
    {
        Type display = typeof(Form).Assembly.GetType("System.Windows.Forms.DisplayInformation", true); Func<string, FieldInfo> field = name => display.GetField(name, BindingFlags.Static | BindingFlags.NonPublic);
        Action<bool> high = on => { field("highContrast").SetValue(null, on); field("highContrastSettingValid").SetValue(null, on); };
        ThemeEntry own = Mine("Own pack", null), one = Pack("Ann", "One"); List<string> seen = new List<string>();
        try {
            using (Host host = new Host()) {
                host.Look(null, null, true); ToolStripDropDown menu = host.Fill(null, null, Original, own, one, Pack("Ann", "Two"), Pack("Bo", "One"), Pack("Bo", "Two")); ToolStripMenuItem ann = OpenList.Rows(menu)[2], bo = OpenList.Rows(menu)[3];
                Action<ToolStripDropDown> look = shown => {
                    high(true); using (Bitmap image = Draw(shown)) foreach (ToolStripMenuItem row in OpenList.Rows(shown)) {
                        Color[] drawn = Enumerable.Range(row.Bounds.Left, row.Width).SelectMany(x => Enumerable.Range(row.Bounds.Top, row.Height).Select(y => image.GetPixel(x, y))).ToArray(); Func<Color, bool> has = color => drawn.Any(pixel => Near(pixel, color));
                        bool lit = Near(image.GetPixel(row.Bounds.Right - 6, row.Bounds.Top + 3), SystemColors.Highlight), onIt = lit || row.Text == own.Name;
                        seen.Add(row.Text + (lit ? " lit" : "") + (has(SystemColors.WindowText) == !onIt && (!onIt || has(SystemColors.HighlightText)) ? "" : " WRONG"));
                    }
                };
                OpenList.Point(OpenList.Rows(menu)[1]); look(menu); OpenList.Point(OpenList.RowOf(host.List, one)); look(menu); OpenList.Leave(ann.DropDown); OpenList.Point(bo); look(menu); host.List.DroppedDown = false;
                using (ContextMenuStrip icons = new ContextMenuStrip { ShowImageMargin = false, Renderer = (ToolStripRenderer)Activator.CreateInstance(typeof(LauncherForm).GetNestedType("AppIconMenuRenderer", BindingFlags.NonPublic), host.Palette) }) {
                    foreach (string name in new[] { "Sage", "Slate", "Stone" }) icons.Items.Add(name); ((ToolStripMenuItem)icons.Items[1]).Checked = true; icons.Show(host.Window, new Point(20, 60)); icons.Items[2].Select(); look(icons); icons.Close();
                }
            }
        }
        finally { high(false); }
        check(seen.SequenceEqual(new[] { "ArtCraft default", "Own pack lit", "Ann", "Bo", "ArtCraft default", "Own pack", "Ann lit", "Bo", "ArtCraft default", "Own pack", "Ann lit", "Bo lit", "Sage", "Slate lit", "Stone lit" }), "In Windows' high contrast the words of every row have the color that belongs to what is under them, also in a row whose submenu still shows when the pointer has gone on, and in the menu of BetterIcon's own icons (" + String.Join(", ", seen) + ")");
    }

    // More rows than the screen has room for, in the menu itself and in a submenu.
    static void TooTall(Action<bool, string> check)
    {
        Rectangle work = Screen.PrimaryScreen.WorkingArea; int count = work.Height / 20; List<string> wrong = new List<string>();
        ThemeEntry[] mine = Enumerable.Range(100, count).Select(at => Mine("Own " + at, null)).ToArray(), theirs = Enumerable.Range(100, count).Select(at => Pack("Ann", "Pack " + at, pack => pack.NeedsDownload = false)).ToArray();
        using (Host host = new Host()) foreach (ThemeEntry[] many in new[] { mine, theirs }) {
            ComboBox list = host.List; list.DroppedDown = false; list.Items.Clear(); list.Items.Add(Original); list.Items.AddRange(many); ThemeEntry chosen = many[count - 10]; list.SelectedItem = chosen;
            OpenList.Open(list); if (many == theirs) OpenList.Key(list, Keys.Right); ToolStripDropDown menu = OpenList.Active(list);
            Func<ToolStripItem, bool> inView = row => row != null && row.Bounds.Top >= menu.DisplayRectangle.Top && row.Bounds.Bottom <= menu.DisplayRectangle.Bottom;
            // What stands above the rows and below them: nothing, or an arrow in the color of the text.
            Func<string> arrows = () => {
                using (Bitmap image = Draw(menu)) {
                    Func<int, int, string> stands = (top, bottom) => { Color[] drawn = Enumerable.Range(menu.Width / 4, menu.Width / 2).SelectMany(x => Enumerable.Range(top, bottom - top).Select(y => image.GetPixel(x, y))).Where(color => !Near(color, host.Palette.Surface)).ToArray(); return drawn.Length == 0 ? "nothing" : drawn.All(color => Near(color, host.Palette.Text)) ? "arrow" : "something else"; };
                    return stands(1, menu.DisplayRectangle.Top) + ", " + stands(menu.DisplayRectangle.Bottom, menu.Height - 1);
                }
            };
            ToolStripMenuItem at = OpenList.Selected(menu); string opened = (at == null ? "nothing" : at.Text) + (inView(at) ? "" : " out of view") + ", " + arrows();
            OpenList.Point(at); ToolStripMenuItem under = OpenList.Wheel(list, at, -120); bool turned = under != null && under != at && OpenList.Selected(menu) == under;
            OpenList.Key(list, Keys.Home); string start = OpenList.Selected(menu).Text + ", " + arrows(); OpenList.Key(list, Keys.End); string end = OpenList.Selected(menu).Text + ", " + arrows();
            // A letter goes to a row wherever it is, here from the last one round to the first of the packs.
            Post(list, 0x0102, many[0].Name[0], 1); Application.DoEvents(); ToolStripMenuItem typed = OpenList.Selected(menu); bool letter = typed == OpenList.RowOf(list, many[0]) && inView(typed);
            // A click on an arrow scrolls. Windows asks first whether it makes the menu the active window, and 3 says no: the keys would leave the list, which closes then.
            Label down = menu.Controls.OfType<Label>().OrderBy(one => one.Top).Last(); bool still = menu.Controls.OfType<Label>().All(one => SendMessage(one.Handle, 0x0021, menu.Handle, new IntPtr((0x0201 << 16) | 1)).ToInt64() == 3);
            OpenList.Key(list, Keys.Home); int above = menu.Items[0].Bounds.Top; Post(down, 0x0201, 1, 5 << 16 | 20); Post(down, 0x0202, 0, 5 << 16 | 20); Application.DoEvents(); bool pressed = menu.Items[0].Bounds.Top < above && menu.Visible; OpenList.Key(list, Keys.End);
            if (!letter || !still || !pressed) wrong.Add("a letter goes to " + (typed == null ? "nothing" : typed.Text) + " " + letter + ", an arrow leaves the keys " + still + " and scrolls " + pressed);
            if (!work.Contains(menu.Bounds) || OpenList.Menu(list).Bounds.IntersectsWith(list.RectangleToScreen(list.ClientRectangle)) || opened != chosen.Name + ", arrow, arrow" || !turned || start != (many == mine ? "ArtCraft default" : many[0].Name) + ", nothing, arrow" || end != many[count - 1].Name + ", arrow, nothing" || !inView(OpenList.Selected(menu))) wrong.Add(menu.Bounds + " " + opened + "; " + turned + "; " + start + "; " + end);
            if (many != mine) continue;
            // With a creator after them, whose submenu is open: the wheel over the list closes it.
            list.DroppedDown = false; list.Items.AddRange(theirs.Take(2).ToArray()); menu = OpenList.Open(list); OpenList.Key(list, Keys.End); OpenList.Key(list, Keys.Right); bool beside = OpenList.Active(list) != menu;
            OpenList.Wheel(list, OpenList.Rows(menu).First(row => row.Bounds.Top > 100), 120); if (!beside || OpenList.Active(list) != menu) wrong.Add("a submenu stays, " + beside);
        }
        check(wrong.Count == 0, "A menu with more rows than the screen has room for opens where the chosen pack is and scrolls, by the wheel, the keys, a letter and a click on its arrows, and has an arrow only where there is more (" + count + " packs; " + String.Join(" | ", wrong) + ")");
    }

    static void Post(Control control, int message, int key, int more) { PostMessage(control.Handle, message, new IntPtr(key), new IntPtr(more)); }
    // Keys through the message loop, whose filter hands them to the menu while one is open.
    static void Press(ComboBox list, Keys key)
    {
        byte[] before = new byte[256], held = new byte[256]; GetKeyboardState(before); bool alt = (key & Keys.Alt) != 0; if (alt) held[0x12] = 0x80;
        SetKeyboardState(held); int code = (int)(key & Keys.KeyCode), system = alt ? 0x20000000 : 0;
        try {
            if (alt) { Post(list, 0x0104, 0x12, 0x20000001); Application.DoEvents(); }
            Post(list, alt ? 0x0104 : 0x0100, code, 1 | system); Application.DoEvents(); Post(list, alt ? 0x0105 : 0x0101, code, unchecked((int)0xC0000001) | system); Application.DoEvents();
            if (alt) { SetKeyboardState(new byte[256]); Post(list, 0x0105, 0x12, unchecked((int)0xC0000001)); Application.DoEvents(); }
        }
        finally { SetKeyboardState(before); }
    }
    // No click comes at the time of the one before, which is how the list knows the click that closed its menu.
    static void Click(Control control) { int at = (control.Height / 2 << 16) | 20; Thread.Sleep(40); Post(control, 0x0201, 1, at); Post(control, 0x0202, 0, at); Application.DoEvents(); }
    static string Where(ComboBox list) { ToolStripMenuItem row = !list.DroppedDown ? null : OpenList.Selected(OpenList.Active(list)); return !list.DroppedDown ? "closed" : (OpenList.Active(list) == OpenList.Menu(list) ? "" : OpenList.Active(list).AccessibleName + ": ") + (row == null ? "nothing" : row.Text); }

    // It opens where the chosen pack is, by the keys, the mouse and assistive technology, and closes the same ways.
    static void OpenAndClosed(Action<bool, string> check)
    {
        ThemeEntry own = Mine("Mine", null), one = Pack("Ann", "One", pack => pack.NeedsDownload = false), two = Pack("Ann", "Two", pack => pack.NeedsDownload = false), three = Pack("Ann", "Three", pack => pack.NeedsDownload = false), bo = Pack("Bo", "Bold", pack => pack.NeedsDownload = false), bi = Pack("Bo", "Big", pack => pack.NeedsDownload = false);
        using (Host host = new Host()) {
            ComboBox list = host.List; list.Items.AddRange(new object[] { Original, own, one, three, two, bi, bo }); list.SelectedItem = three; list.Focus(); Application.DoEvents(); host.Chosen = 0;
            Func<Keys[], string> press = keys => { foreach (Keys key in keys) Press(list, key); return Where(list); };
            List<string> ways = new List<string>();
            foreach (Keys key in new[] { Keys.F4, Keys.Alt | Keys.Down, Keys.Alt | Keys.Up }) { ways.Add(press(new[] { key })); ways.Add(press(new[] { key })); }
            foreach (Keys key in new[] { Keys.Down, Keys.Up, Keys.Home, Keys.End, Keys.PageDown, Keys.PageUp }) { ways.Add(press(new[] { key })); ways.Add(press(new[] { Keys.Escape })); }
            check(ways.Count == 18 && Enumerable.Range(0, 18).All(at => ways[at] == (at % 2 == 0 ? "Ann" : "closed")) && list.SelectedItem == three && host.Chosen == 0 && list.Focused, "F4 and Alt with an arrow open the list and close it, the other keys of a list open it, on the creator of the chosen pack, and Escape leaves everything as it was (" + String.Join(", ", ways) + ")");
            string[] walk = { press(new[] { Keys.F4, Keys.Right }), press(new[] { Keys.Down }), press(new[] { Keys.Home }), press(new[] { Keys.End }), press(new[] { Keys.Left }), press(new[] { Keys.Down }), press(new[] { Keys.Enter }), press(new[] { Keys.Escape }), press(new[] { Keys.Home }), press(new[] { Keys.Right, Keys.Left }), press(new[] { Keys.Down }), press(new[] { Keys.End }) };
            Func<char, string> type = letter => { Post(list, 0x0102, letter, 1); Application.DoEvents(); return Where(list); }; string[] letters = { type('a'), type('a'), type('b'), type('x'), press(new[] { Keys.Right }), type('B'), type('m'), press(new[] { Keys.Escape }), type('m') }; bool took = list.SelectedItem != three || host.Chosen != 0; letters = letters.Concat(new[] { press(new[] { Keys.Enter }) }).ToArray();
            check(walk.SequenceEqual(new[] { "Ann: Three", "Ann: Two", "Ann: One", "Ann: Two", "Ann", "Bo", "Bo: Big", "Bo", "ArtCraft default", "ArtCraft default", "Mine", "Bo" }) && letters.SequenceEqual(new[] { "ArtCraft default", "Ann", "Bo", "Bo", "Bo: Big", "Bo: Bold", "Bo: Bold", "Bo", "Mine", "closed" }) && !took && list.SelectedItem == own && host.Chosen == 1,
                "The keys work as in any menu, come into the submenu of the chosen pack at that pack, and do nothing where there is no submenu to open or to leave. A letter goes to the next name that begins with it, and takes nothing: that is for Enter (" + String.Join(", ", walk) + "; " + String.Join(", ", letters) + ", " + took + ", " + list.SelectedItem + ")");
            // The pointer rests on a row while the keys go on. Windows tells of it again then, and is heard once it moves, or comes back.
            ToolStripDropDown under = OpenList.Open(list); ToolStripMenuItem row = OpenList.Rows(under)[1]; Action<int, int> tell = (message, x) => SendMessage(under.Handle, message, IntPtr.Zero, new IntPtr((row.Bounds.Top + row.Height / 2) << 16 | x));
            OpenList.Point(row); tell(0x0200, 60); List<string> rests = new List<string>(); foreach (int x in new[] { 60, 61, 0, 61 }) { press(new[] { Keys.Down }); if (x == 0) tell(0x02A3, 0); else tell(0x0200, x); rests.Add(Where(list)); } list.DroppedDown = false;
            check(rests.SequenceEqual(new[] { "Ann", "Mine", "Ann", "Mine" }), "The selection stays with the keys while the pointer rests on a row, and goes to the pointer once it moves or comes back (" + String.Join(", ", rests) + ")");
            // Opened on a pack of the user's own the row itself is selected.
            string mine = press(new[] { Keys.F4 }); press(new[] { Keys.F4 });
            // CB_SHOWDROPDOWN and CB_GETDROPPEDSTATE, which a screen reader's expand and collapse are made of.
            Func<bool, string> show = open => { SendMessage(list.Handle, 0x014F, new IntPtr(open ? 1 : 0), IntPtr.Zero); Application.DoEvents(); return SendMessage(list.Handle, 0x0157, IntPtr.Zero, IntPtr.Zero).ToInt64() + " " + list.DroppedDown + " " + OpenList.Menu(list).Visible; };
            int opened = 0, closed = 0; list.DropDown += delegate { opened++; }; list.DropDownClosed += delegate { closed++; };
            string[] told = { show(true), show(true), show(false), show(false) };
            check(mine == "Mine" && told.SequenceEqual(new[] { "1 True True", "1 True True", "0 False False", "0 False False" }) && opened == 1 && closed == 1 && OpenList.Menu(list).AccessibleName == "App icon pack", "To Windows it stays a combo box that is open or closed, and it tells of each once (" + mine + "; " + String.Join(", ", told) + "; " + opened + ", " + closed + ")");
            // The mouse: a click opens it, and the next one, which closes the menu before the list hears of it, does not open it again.
            List<string> clicks = new List<string>(); for (int i = 0; i < 4; i++) { Click(list); clicks.Add(list.DroppedDown.ToString()); }
            Click(list); Click(host.Window); string away = list.DroppedDown + " "; Click(list); away += list.DroppedDown; list.DroppedDown = false;
            check(clicks.SequenceEqual(new[] { "True", "False", "True", "False" }) && away == "False True", "A click on the list opens its menu and the next one closes it. A click elsewhere closes it too (" + String.Join(", ", clicks) + "; " + away + ")");
            // Work that disables the list takes the menu with it, and so do the list or its window as they hide, and another window that is in front.
            Func<Action, Action, string> after = (act, back) => { OpenList.Open(list); act(); Application.DoEvents(); string left = OpenList.Menu(list).Visible + " " + list.DroppedDown; if (!list.Enabled || !list.Visible) { list.DroppedDown = true; left += " " + list.DroppedDown; } back(); Application.DoEvents(); return left; };
            Form other = new Form { Text = "[TEST] Another window", ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(host.Window.Left, host.Window.Bottom + 300, 200, 100) };
            string[] gone = { after(() => list.Enabled = false, () => list.Enabled = true), after(() => list.Visible = false, () => list.Visible = true), after(host.Window.Hide, host.Window.Show), after(() => { other.Show(); other.Activate(); }, () => { other.Dispose(); host.Window.Activate(); }) };
            // An opening that fails, as when Windows has no more windows to give, leaves the list closed, and it opens the next time.
            EventHandler fail = delegate { throw new InvalidOperationException(); }; list.DropDown += fail; string failed; try { Picker.GetMethod("OpenMenu", Any).Invoke(list, null); failed = "it opened, "; } catch (TargetInvocationException) { failed = ""; } list.DropDown -= fail;
            failed += list.DroppedDown + " "; list.DroppedDown = true; failed += OpenList.Menu(list).Visible; list.DroppedDown = false; check(failed == "False True", "A list whose menu could not be opened is closed, and opens the next time (" + failed + ")");
            ToolStripDropDown last = OpenList.Open(list); host.Window.Dispose();
            check(gone.SequenceEqual(new[] { "False False False", "False False False", "False False False", "False False" }) && !last.Visible, "The menu goes when its list is disabled, when the list or its window hides, when another window comes in front and with the window itself, and none opens where it can't be used (" + String.Join(", ", gone) + ", " + last.Visible + ")");
        }
    }

    // In the window itself: today's published packs, the order of the lists, and the places of the menus and of the sample icons.
    static void InTheWindow(string root, string source, Action<bool, string> check)
    {
        // As it is installed: with the list of the packs that are published, and none of them on this PC.
        string app = Path.Combine(root, "pack-menu-app"), windows = Path.Combine(app, "Windows"), published = Path.Combine(windows, "OnDemand.tsv");
        foreach (string folder in new[] { "Windows", "Shared", "PackPreviews" }) SavedDataTests.CopyFolder(Path.Combine(Path.GetDirectoryName(source), folder), Path.Combine(app, folder));
        if (!File.Exists(published)) File.Copy(Path.Combine(windows, "PackCatalog.tsv"), published);
        FixtureConfig fixture = AppUpdateTests.Fixture(root, "pack-menu", null);
        PackLibrary library = new PackLibrary(Path.Combine(fixture.StateDirectory, "packs")); string art = Path.Combine(root, "pack-menu.png"); using (Bitmap bitmap = new Bitmap(32, 32)) bitmap.Save(art, ImageFormat.Png);
        foreach (string[] own in new[] { new[] { "Zebra", null }, new[] { "apple", "OmegaDarling" } }) library.Save(own[0], new Dictionary<string, string> { { "PhotoCraft", art }, { ".pcraft", art } }, null, own[1]);
        File.WriteAllText(Path.Combine(fixture.StateDirectory, "tray-preferences.json"), AppUpdateTests.Json.Serialize(new Preferences { BeyondArtCraft = true, Hotkey = new HotkeySettings { Enabled = false } }));
        AppUpdateTests.Session(windows, fixture, false, async form => {
            form.ShowManager(); ((TabControl)AppUpdateTests.Field(form, "pages")).SelectedIndex = 1; await SavedDataTests.Idle(form); await Task.Delay(100);
            Rectangle work = Screen.FromControl(form).WorkingArea; Point before = form.Location;
            foreach (bool files in new[] { false, true }) {
                ComboBox list = SavedDataTests.List(form, files); string which = files ? "file type" : "app"; ThemeEntry[] packs = list.Items.OfType<ThemeEntry>().Where(pack => !pack.IsDefault).ToArray();
                ThemeEntry[] theirs = packs.SkipWhile(pack => pack.Managed).ToArray(); Func<ThemeEntry, ThemeEntry, int> order = (one, next) => { int by = StringComparer.CurrentCultureIgnoreCase.Compare(one.ListAuthor, next.ListAuthor); return by != 0 ? by : one.Expanded != next.Expanded ? one.Expanded.CompareTo(next.Expanded) : StringComparer.CurrentCultureIgnoreCase.Compare(one.Name, next.Name); };
                check(PackPickerOriginal(list.Items[0]) && packs.Take(2).Select(pack => pack.Name).SequenceEqual(new[] { "apple", "Zebra" }) && theirs.Length == packs.Length - 2 && theirs.All(pack => !pack.Managed) && Enumerable.Range(1, theirs.Length - 1).All(at => order(theirs[at - 1], theirs[at]) <= 0),
                    "The " + which + " list has the original icons, then the user's own packs, then the others by creator and name, with a creator's expanded ones after the rest (" + packs.Length + " packs)");
                ToolStripDropDown menu = OpenList.Open(list); ToolStripMenuItem[] rows = OpenList.Rows(menu); float dpi; using (Graphics canvas = list.CreateGraphics()) dpi = canvas.DpiY;
                double tall = menu.PreferredSize.Height * 96 / dpi; int inIt = OpenList.Entries(menu).Length;
                check(inIt == list.Items.Count && tall <= 1040 / 2 && rows.All(row => row.Bounds.Top >= 0 && row.Bounds.Bottom <= menu.Height), "With today's published packs the first level of the " + which + " menu needs no scrolling on a screen of 1080 pixels: it is " + tall.ToString("0") + " high, with " + rows.Length + " rows for " + inIt + " packs");
                list.DroppedDown = false;
            }
            // Wherever the window is, the menus and the sample icons are on the screen, and the icons cover no menu.
            List<string> places = new List<string>(), covered = new List<string>(); object hover = null;
            foreach (string at in new[] { "left top", "right top", "left bottom", "right bottom", "middle" }) foreach (bool files in new[] { false, true }) {
                form.Location = at == "middle" ? new Point(work.Left + (work.Width - form.Width) / 2, work.Top + (work.Height - form.Height) / 2) : new Point(at.StartsWith("left") ? work.Left : work.Right - form.Width, at.EndsWith("top") ? work.Top : work.Bottom - 200); Application.DoEvents();
                ComboBox list = SavedDataTests.List(form, files); hover = list.GetType().GetField("hover", Any).GetValue(list); Rectangle box = list.RectangleToScreen(list.ClientRectangle); ToolStripDropDown menu = OpenList.Open(list);
                // The last pack in a submenu whose samples are here and need no download.
                object store = hover.GetType().GetField("store", Any).GetValue(hover); Func<object, bool> here = pack => { using (Bitmap samples = (Bitmap)store.GetType().GetMethod("LoadLocal").Invoke(store, new[] { pack, files, CancellationToken.None })) return samples != null; };
                ToolStripMenuItem row = OpenList.Entries(menu).Last(one => one.Owner != menu && here(OpenList.Entry(one))); OpenList.Point(row); ToolStripDropDown inner = (ToolStripDropDown)row.Owner;
                Func<Form> popup = () => (Form)hover.GetType().GetField("popup", Any).GetValue(hover); Func<bool> shows = () => popup() != null && (bool)popup().GetType().GetProperty("IsShowing").GetValue(popup(), null);
                bool shown = await AppUpdateTests.Until(shows, 20); Rectangle[] all = { menu.Bounds, inner.Bounds, shown ? popup().Bounds : Rectangle.Empty };
                if (!shown || !all.All(work.Contains) || box.IntersectsWith(menu.Bounds) || all[2].IntersectsWith(all[0]) || all[2].IntersectsWith(all[1]) || all[0].IntersectsWith(Rectangle.Inflate(all[1], -2, 0)) || (menu.Top > box.Top) != (work.Bottom - box.Bottom >= menu.Height)) covered.Add(at + (files ? " files" : " apps") + ": list " + box + ", menus " + all[0] + all[1] + ", icons " + all[2] + " of " + OpenList.Entry(row));
                places.Add((menu.Top > box.Top ? "under" : "over") + " " + (inner.Left > menu.Left ? "right" : "left") + " " + (all[2].Left > Math.Max(all[0].Left, all[1].Left) ? "right" : "left")); list.DroppedDown = false; if (shows()) covered.Add(at + ": the icons stay");
            }
            form.Location = before;
            // A key that is held down goes on from row to row, and the sample icons with it.
            ComboBox held = SavedDataTests.List(form, false); object icons = held.GetType().GetField("hover", Any).GetValue(held); Func<object> about = () => icons.GetType().GetField("current", Any).GetValue(icons);
            ToolStripDropDown first = OpenList.Open(held); OpenList.Key(held, Keys.End); OpenList.Key(held, Keys.Right); List<string> stay = new List<string>();
            for (int i = 0; i < 4; i++) { OpenList.Key(held, Keys.Down, true); ToolStripMenuItem on = OpenList.Selected(OpenList.Active(held)); if (OpenList.Active(held) == first || about() == null || about() != OpenList.Entry(on)) stay.Add(on + ": " + about()); }
            // They come back to the row under the pointer when it moves there again.
            ToolStripMenuItem pointed = OpenList.Selected(OpenList.Active(held)); OpenList.Point(pointed); OpenList.Key(held, Keys.Down); bool left = about() != OpenList.Entry(pointed); OpenList.Point(pointed); bool again = about() == OpenList.Entry(pointed) && OpenList.Selected(pointed.Owner) == pointed;
            // The pointer goes on to one of the user's own packs, and the submenu it came from closes a moment later.
            ToolStripMenuItem creator = OpenList.Rows(first).First(row => row.HasDropDownItems && row.DropDown.Visible), mine = OpenList.Rows(first).First(row => OpenList.Entry(row) is ThemeEntry && ((ThemeEntry)OpenList.Entry(row)).Managed);
            OpenList.Point(mine); creator.HideDropDown(); Application.DoEvents(); bool beside = about() == OpenList.Entry(mine) && !creator.DropDown.Visible;
            held.DroppedDown = false; check(stay.Count == 0 && left && again && about() == null, "The sample icons go with the row, also while an arrow key is held down, back to the pointer when it moves, and with the menu they go (" + String.Join(", ", stay) + "; " + left + ", " + again + ")");
            check(beside, "The sample icons of a pack stay when the submenu closes that the pointer came from");
            check(covered.Count == 0 && places.Contains("over left left") && places.Contains("under right right"), "At every edge of the screen the menu stands under its list or above it, its submenu beside it, and the sample icons beside both (" + String.Join(", ", places.Distinct()) + (covered.Count == 0 ? "" : "; " + String.Join("; ", covered.Take(3))) + ")");
            return false;
        });
    }
    static bool PackPickerOriginal(object entry) { return (bool)Picker.GetMethod("IsOriginal").Invoke(null, new[] { entry }); }
}
