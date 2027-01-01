// The two pack lists of Manage Icons. Closed, a list is Windows' own drop-down list (PackPicker). Opened, it shows a menu in place of
// one long list (PackMenu): the original icons, the user's own packs, and the creators, each with a submenu of their packs.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BetterIcon.Tray
{
    // To Windows and to assistive technology it stays a combo box, but Windows' own list never opens. While it is closed Windows changes
    // what is selected, when a letter is typed or the wheel turns. Only a row that is clicked or taken with Enter may start a download.
    sealed class PackPicker : AppearanceComboBox
    {
        // ---- What the list says of a pack ----
        // The ID of the pack in use, or null, and the IDs of the packs that have come since a list with them was last open.
        string applied;
        string[] fresh = new string[0];
        // The first entry of a list: the icons the apps, or the files, came with.
        public static bool IsOriginal(object item) { ThemeEntry pack = item as ThemeEntry; return pack == null || pack.IsDefault; }
        // A personal pack that was edited since it was applied has another ID, for its library's next revision.
        public bool InUse(object item)
        {
            if (item == null || applied == null) return false;
            if (IsOriginal(item)) return applied == ThemeEntry.DefaultThemeId;
            ThemeEntry pack = (ThemeEntry)item;
            return pack.Id == applied || (pack.Managed && applied.StartsWith("User/" + pack.LibraryId + "/", StringComparison.Ordinal));
        }
        internal override string ItemName(object item) { ThemeEntry pack = item as ThemeEntry; return pack == null ? item.ToString() : pack.FullTitle; }
        internal override bool ItemOwn(object item) { ThemeEntry pack = item as ThemeEntry; return pack != null && pack.Managed; }
        // In use is the pack that was last applied. The closed list says only what matters for the pack it shows. The open one
        // also says which packs are on this PC and which are not, and which have come since it was last open.
        internal override string ItemState(object item, bool open)
        {
            ThemeEntry pack = item as ThemeEntry;
            if (pack != null && pack.UpdateAvailable) return "Update available";
            if (pack != null && pack.Withdrawn) return "No longer offered";
            bool missing = pack != null && pack.NeedsDownload;
            if (!missing && InUse(item)) return "In use";
            if (open && missing && fresh.Contains(pack.Id)) return "New";
            return missing ? "Download" : open && pack != null && pack.Downloaded ? "Downloaded" : "";
        }
        // What there is to know of a creator's packs before one sees them, or nothing.
        internal string News(ThemeEntry[] packs)
        {
            return String.Join(StateGap, new[] { packs.Any(pack => !pack.NeedsDownload && InUse(pack)) ? "In use" : null, packs.Any(pack => ItemState(pack, true) == "New") ? "New" : null,
                packs.Any(pack => pack.UpdateAvailable) ? "Update available" : null }.Where(word => word != null));
        }
        internal override bool Marked { get { return fresh.Length > 0 && Items.OfType<ThemeEntry>().Any(pack => fresh.Contains(pack.Id)); } }
        // An entry in words, for its tooltip and for assistive technology, which hears what the others see by the color.
        internal static string Words(string name, bool own, string state) { return String.Join(StateGap, new[] { name, own ? "your own pack" : "", state }.Where(part => part.Length > 0)); }
        string Words(object item, bool open) { return Words(ItemName(item), ItemOwn(item), ItemState(item, open)); }
        // The entry that was chosen. The open list has a selected row of its own, which is the one under the pointer or the arrow keys'.
        public object Chosen { get { return SelectedItem; } }
        // The closed list in words.
        public string ShownText { get { return Chosen == null ? "" : Words(Chosen, false); } }
        // Windows keeps a text for every row, which assistive technology reads.
        protected override void OnFormat(ListControlConvertEventArgs e) { if (e.ListItem != null) e.Value = Words(e.ListItem, true); base.OnFormat(e); }
        public void Describe(string inUse, string[] news)
        {
            news = news ?? new string[0];
            if (applied == inUse && fresh.SequenceEqual(news)) return;
            applied = inUse; fresh = news;
            RefreshLabels();
        }

        // ---- Open and closed ----
        [DllImport("user32.dll")] static extern int GetMessageTime();
        PackHoverPreview hover;
        PackMenu menu;
        // Whether the menu shows, and nothing else: one that could not be opened leaves the list closed.
        bool Browsing { get { return menu != null && menu.Visible; } }
        bool updating;
        // The time of the click that closed the menu.
        int closedAt;
        object accepted;
        public event EventHandler PackChosen;
        // A right-click on the list, at this place, or the menu key, without one.
        public event Action<Point?> MenuRequested;
        public PackPicker() { FormattingEnabled = true; }
        public void EnablePreviews(PackPreviewStore store, bool fileList = false) { hover = new PackHoverPreview(store, this, fileList); }
        void OpenMenu()
        {
            if (Browsing || !Enabled || !Visible || Items.Count == 0) return;
            if (hover != null) hover.WarmUp();
            if (menu != null) menu.Dispose();
            // It keeps the rows it has now, whatever is refreshed while it is open: others under a pointer that is about to click would
            // be the wrong ones. So a pack also stays new in it, though the window takes every pack for seen as the list opens.
            menu = PackMenu.Of(this, hover);
            OnDropDown(EventArgs.Empty);
            // The menu goes with the list. When a page or a window hides, Windows Forms tells only that one, and not what is on it.
            List<Control> places = new List<Control>(); for (Control place = this; place != null; place = place.Parent) places.Add(place);
            EventHandler hidden = delegate { if (!Visible) CloseMenu(); };
            places.ForEach(place => place.VisibleChanged += hidden);
            menu.Closed += (sender, e) => {
                places.ForEach(place => place.VisibleChanged -= hidden);
                if (e.CloseReason == ToolStripDropDownCloseReason.AppClicked) closedAt = GetMessageTime();
                OnDropDownClosed(EventArgs.Empty);
            };
            menu.Open();
        }
        void CloseMenu() { if (Browsing) menu.Close(); }
        // As with any combo box, the list closes when the keys go elsewhere: to another program, or because work disables it.
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); CloseMenu(); }
        protected override void OnHandleDestroyed(EventArgs e) { CloseMenu(); base.OnHandleDestroyed(e); }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { if (menu != null) menu.Dispose(); if (hover != null) hover.Dispose(); menu = null; hover = null; }
            base.Dispose(disposing);
        }
        void SetSilently(object item)
        {
            updating = true;
            try { SelectedItem = item; } finally { updating = false; }
        }
        public void ChooseItem(object item)
        {
            if (!Enabled || item == null || !Items.Contains(item)) return;
            bool changed = !Object.Equals(accepted, item);
            var pack = item as ThemeEntry;
            accepted = item;
            CloseMenu();
            SetSilently(item);
            if (changed || (pack != null && (pack.UpdateAvailable || pack.CanRepair))) NotifyChoice();
        }
        protected override void OnSelectedIndexChanged(EventArgs e)
        {
            base.OnSelectedIndexChanged(e);
            if (updating) return;
            var pack = SelectedItem as ThemeEntry;
            if (pack != null && pack.NeedsDownload) { SetSilently(accepted); return; }
            if (Object.Equals(accepted, SelectedItem)) return;
            accepted = SelectedItem;
            // Restoring an installed pack can reveal an update. Only an explicit
            // row click, Enter or tray selection should start that update.
            if (pack == null || !pack.UpdateAvailable) NotifyChoice();
        }
        void NotifyChoice() { var chosen = PackChosen; if (chosen != null) chosen(this, EventArgs.Empty); }
        protected override void WndProc(ref Message m)
        {
            switch (m.Msg) {
                // CB_SHOWDROPDOWN and CB_GETDROPPEDSTATE: DroppedDown, and how assistive technology opens the list. It hears of the menu then.
                case 0x014F: if (m.WParam == IntPtr.Zero) CloseMenu(); else OpenMenu(); m.Result = (IntPtr)1; return;
                case 0x0157: m.Result = (IntPtr)(Browsing ? 1 : 0); return;
                case 0x0201: case 0x0203: // WM_LBUTTONDOWN, WM_LBUTTONDBLCLK
                    Focus();
                    // A click outside a menu closes it before the click gets where it goes. The one that closes this menu doesn't open it again.
                    if (closedAt != GetMessageTime()) OpenMenu();
                    return;
                case 0x0100: case 0x0104: // WM_KEYDOWN, WM_SYSKEYDOWN
                    switch ((Keys)m.WParam.ToInt32() | ModifierKeys) {
                        case Keys.F4: case Keys.Alt | Keys.Down: case Keys.Alt | Keys.Up:
                        case Keys.Up: case Keys.Down: case Keys.Home: case Keys.End: case Keys.PageUp: case Keys.PageDown: OpenMenu(); return;
                    }
                    break;
                // Windows can be set to give the wheel to what has the keys, and that is the list, not its menu.
                case 0x020A: if (Browsing) { menu.Turn(unchecked((short)(m.WParam.ToInt64() >> 16)), Place(m.LParam)); return; } break; // WM_MOUSEWHEEL
                // WM_CONTEXTMENU covers right-click, Shift+F10 and the menu key.
                case 0x007B:
                    if (MenuRequested == null) break;
                    MenuRequested(unchecked((int)m.LParam.ToInt64()) == -1 ? (Point?)null : PointToClient(Place(m.LParam)));
                    m.Result = IntPtr.Zero; return;
            }
            base.WndProc(ref m);
        }
        static Point Place(IntPtr position) { long at = position.ToInt64(); return new Point(unchecked((short)at), unchecked((short)(at >> 16))); }
        public void RefreshLabels()
        {
            object selected = SelectedItem;
            updating = true;
            try { RefreshItems(); SelectedItem = selected; } finally { updating = false; }
            Invalidate();
        }
    }

    // The open list, and each creator's submenu in it. It does what Windows Forms' menus don't do by themselves: it begins where the
    // chosen pack is, scrolls with the wheel, and has something to say at the right of its rows.
    sealed class PackMenu : ToolStripDropDownMenu
    {
        // Creators with a single pack share the last submenu. The packs of so few stand in the list itself.
        const int Few = 3;
        const string MoreCreators = "More creators";
        const TextFormatFlags Whole = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding, Line = Whole | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
        readonly PackPicker picker;
        readonly PackHoverPreview hover;
        readonly PackRow[] rows;
        readonly AppearancePalette palette;
        // All measures go by the height of the text, which follows the display's scaling: the edges of a row, what is between a name and
        // what is said of it, and the place for the arrow of a submenu.
        int edge, gap, arrow, turned;
        readonly int least;
        Size size;

        public static PackMenu Of(PackPicker picker, PackHoverPreview hover)
        {
            object[] all = picker.Items.Cast<object>().ToArray();
            ThemeEntry[] packs = all.OfType<ThemeEntry>().Where(pack => !pack.IsDefault).ToArray();
            Func<IEnumerable<object>, PackRow[]> entries = items => items.Select(item => new PackRow(picker, item, picker.ItemName(item))).ToArray();
            ThemeEntry[][] creators = packs.Where(pack => !pack.Managed).GroupBy(pack => pack.ListAuthor, StringComparer.CurrentCultureIgnoreCase).Select(theirs => theirs.ToArray()).ToArray();
            Func<string, ThemeEntry[], IEnumerable<PackRow[]>, PackRow> creator = (name, theirs, sections) => new PackRow(name, theirs.Length + " packs", picker.News(theirs), new PackMenu(picker, hover, name, 0, sections));
            // Under a creator's name a pack needs only its own. The expanded ones follow the others, after a line.
            List<PackRow> others = creators.Where(theirs => theirs.Length > 1).Select(theirs => creator(theirs[0].ListAuthor, theirs,
                theirs.OrderBy(pack => pack.Expanded).GroupBy(pack => pack.Expanded).Select(part => part.Select(pack => new PackRow(picker, pack, pack.PackTitle)).ToArray()))).ToList();
            ThemeEntry[] single = creators.Where(theirs => theirs.Length == 1).Select(theirs => theirs[0]).OrderBy(pack => pack.FullTitle, StringComparer.CurrentCultureIgnoreCase).ToArray();
            if (single.Length > Few) others.Add(creator(MoreCreators, single, new[] { entries(single) }));
            else others.AddRange(entries(single));
            return new PackMenu(picker, hover, picker.AccessibleName, picker.Width - 1, new[] { entries(all.Where(PackPicker.IsOriginal)), entries(packs.Where(pack => pack.Managed)), others.ToArray() });
        }
        // Between two sections is a line. width: how wide the menu is at least.
        PackMenu(PackPicker list, PackHoverPreview previews, string name, int width, IEnumerable<PackRow[]> sections)
        {
            picker = list; hover = previews; least = width; palette = AppAppearance.PaletteOf(list) ?? AppAppearance.Resolve(null);
            AccessibleName = name; Font = list.Font; ShowImageMargin = false;
            PackRow[][] parts = sections.Where(part => part.Length > 0).ToArray(); rows = parts.SelectMany(part => part).ToArray();
            // Laid out once it opens (Open). A submenu is not before it opens itself: most never do.
            SuspendLayout();
            foreach (PackRow[] part in parts) {
                if (Items.Count > 0) Items.Add(new ToolStripSeparator());
                Items.AddRange(part);
            }
            MouseLeave += delegate { Preview(null); };
            // A submenu that closes leaves the sample icons to the list, where the pointer may be on a pack by now.
            Closed += delegate { PackMenu menu = OwnerItem == null ? this : (PackMenu)OwnerItem.Owner; menu.Preview(menu.Current); };
        }
        protected override void Dispose(bool disposing)
        {
            // Windows Forms disposes of a submenu only where it made it itself.
            if (disposing) foreach (PackRow row in rows) if (row.Packs != null) row.Packs.Dispose();
            base.Dispose(disposing);
        }

        // ---- How it looks ----
        // How large each row is.
        protected override Size MaxItemSize { get { if (size.IsEmpty && rows != null) Fit(); return size; } }
        int Wide(Graphics canvas, string text) { return text.Length == 0 ? 0 : TextRenderer.MeasureText(canvas, text, Font, Size.Empty, Whole).Width; }
        // As wide as its widest row, up to a width that leaves room for a submenu and a preview beside it.
        void Fit()
        {
            int high = Font.Height, side = AppAppearance.FieldSide(Font); int[] needed;
            edge = side + 4; gap = high * 4 / 3; arrow = rows.Any(row => row.Packs != null) ? high * 2 / 3 : 0;
            using (Graphics canvas = picker.CreateGraphics())
                needed = rows.Select(row => 2 * edge + arrow + (row.Own ? side : 0) + Wide(canvas, row.Title) + (row.State.Length == 0 ? 0 : gap + Wide(canvas, row.State))).ToArray();
            size = new Size(Math.Max(least, Math.Min(high * 24, needed.Max())), high * 7 / 5);
            // A name that ends in an ellipsis is told whole where the pointer rests.
            for (int at = 0; at < rows.Length; at++) rows[at].ToolTipText = needed[at] > size.Width ? rows[at].Title : null;
        }
        public void Draw(PackRow row, Graphics canvas)
        {
            // Windows' high contrast highlights a creator's row as long as its submenu shows, also when the pointer has gone on to the next.
            bool lit = row.Selected || palette.HighContrast && row.Pressed; Color words = lit ? palette.SelectionText : palette.Text;
            Renderer.DrawMenuItemBackground(new ToolStripItemRenderEventArgs(canvas, row));
            Rectangle room = Rectangle.FromLTRB(edge, 0, row.Width - edge - arrow, row.Height); int side = AppAppearance.FieldSide(Font);
            if (row.Packs != null) Renderer.DrawArrow(new ToolStripArrowRenderEventArgs(canvas, row, new Rectangle(room.Right, 0, edge + arrow, row.Height), words, ArrowDirection.Right));
            int said = Wide(canvas, row.State);
            if (said > 0) {
                TextRenderer.DrawText(canvas, row.State, Font, new Rectangle(room.Right - said, 0, said, row.Height), lit ? words : palette.Muted, Line);
                room.Width -= said + gap;
            }
            if (row.Own) AppAppearance.DrawOnField(canvas, row.Title, Font, new Rectangle(room.Left - side, 0, room.Width + side, row.Height), palette, lit);
            else TextRenderer.DrawText(canvas, row.Title, Font, room, words, Line);
        }
        // Windows Forms has black pictures for the arrows that scroll a menu, which a dark one would hide. Here they have the color of the
        // text, and none shows at an end where there is nothing more.
        protected override void OnControlAdded(ControlEventArgs e)
        {
            base.OnControlAdded(e);
            Label button = e.Control as Label;
            if (button == null || button.Image == null) return;
            Bitmap image = new Bitmap(button.Image);
            for (int x = 0; x < image.Width; x++) for (int y = 0; y < image.Height; y++) if (image.GetPixel(x, y).A > 0) image.SetPixel(x, y, palette.Text);
            button.Image = image; Disposed += delegate { image.Dispose(); };
            button.Paint += (sender, paint) => { if (!button.Enabled) paint.Graphics.Clear(palette.Surface); };
        }

        // ---- Where it opens, and what is selected in it ----
        // Between the list and its menu, as between a button and its own.
        const int Apart = 2;
        // Under the list, or above it where there is more room, and not wider than it only where a row needs more.
        public void Open()
        {
            AppAppearance.ApplyMenu(this, palette);
            foreach (PackMenu menu in rows.Where(row => row.Packs != null).Select(row => row.Packs).Concat(new[] { this })) menu.ResumeLayout(false);
            Rectangle list = picker.RectangleToScreen(picker.ClientRectangle), work = Screen.FromRectangle(list).WorkingArea;
            int under = work.Bottom - list.Bottom - Apart, over = list.Top - work.Top - Apart;
            bool below = GetPreferredSize(Size.Empty).Height <= under || under >= over;
            // Where not all rows have room there, it gets arrows to scroll.
            MaximumSize = new Size(0, below ? under : over);
            Show(picker, new Point(0, below ? picker.Height + Apart : -Apart), below ? ToolStripDropDownDirection.BelowRight : ToolStripDropDownDirection.AboveRight);
            if (Chosen != null) GoTo(Chosen);
        }
        PackRow Current { get { return rows.FirstOrDefault(row => row.Selected); } }
        // The row with the pack that the closed list shows, or its creator's.
        PackRow Chosen { get { return rows.FirstOrDefault(row => row.Packs != null ? row.Packs.Chosen != null : Object.Equals(row.Item, picker.Chosen)); } }
        bool InView(PackRow row) { Rectangle seen = DisplayRectangle; return row.Bounds.Top >= seen.Top && row.Bounds.Bottom <= seen.Bottom; }
        // Selects a row, and scrolls to it. Windows Forms scrolls a menu only to a row that the keys come to, so they come from the one before.
        void GoTo(PackRow row)
        {
            row.Select();
            if (InView(row)) return;
            int at = Array.IndexOf(rows, row);
            if (at > 0) rows[at - 1].Select();
            base.ProcessDialogKey(at > 0 ? Keys.Down : Keys.Home);
        }
        // As many rows for each notch of the wheel as Windows is set to, three as a rule, or all that show. at: where the pointer is on
        // the screen. The row that is under it then is the one previewed, and the one Enter takes.
        public void Turn(int delta, Point at)
        {
            PackMenu inner = rows.Where(row => row.Packs != null && row.Packs.Visible && row.Packs.Bounds.Contains(at)).Select(row => row.Packs).FirstOrDefault();
            if (inner != null) { inner.Turn(delta, at); return; }
            int lines = SystemInformation.MouseWheelScrollLines; turned += delta * (lines < 0 ? rows.Count(InView) : lines);
            int by = turned / 120; turned %= 120;
            if (by == 0 || rows.All(InView)) return;
            // A submenu would be left beside another row.
            foreach (PackRow row in rows) if (row.Packs != null) row.HideDropDown();
            int first = Array.FindIndex(rows, InView), last = Array.FindLastIndex(rows, InView);
            GoTo(rows[by > 0 ? Math.Max(0, first - by) : Math.Min(rows.Length - 1, last - by)]);
            PackRow under = GetItemAt(PointToClient(at)) as PackRow;
            if (under != null && InView(under)) under.Select();
            Preview(Current);
        }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Turn(e.Delta, PointToScreen(e.Location)); }
        // Where the pointer was when Windows last told of it.
        IntPtr? rests;
        protected override void WndProc(ref Message m)
        {
            // Windows tells of a pointer that rests too, each time a window comes or goes, as the sample icons do with every key. The row under
            // it would take the selection back from the keys.
            if (m.Msg == 0x0200) { if (m.LParam == rests) return; rests = m.LParam; } // WM_MOUSEMOVE
            if (m.Msg == 0x02A3) rests = null; // WM_MOUSELEAVE
            base.WndProc(ref m);
            // The arrows that scroll are windows of their own, and a click on one would make the menu the active window. The keys would leave
            // the list then, which closes the menu, and BetterIcon's window would hide as it does for another program.
            if (m.Msg == 0x0021) m.Result = (IntPtr)3; // WM_MOUSEACTIVATE, MA_NOACTIVATE
        }
        protected override bool ProcessCmdKey(ref Message m, Keys key)
        {
            // What closes the list of a combo box.
            if (key == Keys.F4 || key == (Keys.Alt | Keys.Down) || key == (Keys.Alt | Keys.Up)) { picker.DroppedDown = false; return true; }
            return base.ProcessCmdKey(ref m, key);
        }
        protected override bool ProcessDialogKey(Keys key)
        {
            // Alt closes a menu as it goes down. Here an arrow may follow, which closes the list, and would open it again.
            if ((key & Keys.KeyCode) == Keys.Menu) return true;
            PackRow at = Current;
            // Where there is no submenu to open or to leave, these two would close the list. Left would do so in a submenu too where Windows
            // has menus open to the left, as it does on many PCs with a touch screen.
            if (key == Keys.Right && (at == null || at.Packs == null)) return true;
            if (key == Keys.Left) { if (OwnerItem != null) Visible = false; return true; }
            // The keys come into a menu at its first row, or at its last one. Into the one with the chosen pack they come there.
            if (at == null && Chosen != null && (key == Keys.Down || key == Keys.Up)) { GoTo(Chosen); return true; }
            bool done = base.ProcessDialogKey(key);
            if (at != null && at.Packs != null && at.Packs.Visible && at.Packs.Chosen != null) at.Packs.GoTo(at.Packs.Chosen);
            // A key that is held goes on from row to row. The sample icons of the first one don't stay beside it meanwhile.
            if (Current != at) Preview(Current);
            return done;
        }
        // A letter goes to the next name that begins with it, wherever that is, as it does in a list. Windows Forms would take the only
        // one, which can start a download, and would leave one selected that is out of view.
        protected override bool ProcessDialogChar(char letter)
        {
            int at = Array.IndexOf(rows, Current);
            PackRow next = rows.Skip(at + 1).Concat(rows.Take(at + 1)).FirstOrDefault(row => row.Title.StartsWith(letter.ToString(), StringComparison.OrdinalIgnoreCase));
            if (next != null) { GoTo(next); Preview(next); }
            return true;
        }
        protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); Preview(Current); }
        // With each move, and not only onto another row: the keys may have gone on from the one the pointer is on.
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Preview(Current); }
        // A pack's sample icons come beside its row, where they cover neither this menu nor the one it belongs to. Without a menu there are none.
        void Preview(PackRow row)
        {
            if (hover == null) return;
            ThemeEntry pack = row == null || !Visible ? null : row.Item as ThemeEntry;
            if (pack == null) { hover.Clear(); return; }
            hover.Hover(pack, RectangleToScreen(row.Bounds), OwnerItem == null ? Bounds : Rectangle.Union(OwnerItem.Owner.Bounds, Bounds), Bounds);
        }
    }

    // A row of the open list: one of its entries, or a creator, whose packs are its submenu.
    sealed class PackRow : ToolStripMenuItem
    {
        public readonly object Item;
        public readonly PackMenu Packs;
        public readonly string Title, State;
        public readonly bool Own;
        PackRow(string title, string state, bool own)
        {
            Text = Title = title; State = state; Own = own; AccessibleName = PackPicker.Words(title, own, state);
        }
        public PackRow(PackPicker picker, object item, string title) : this(title, picker.ItemState(item, true), picker.ItemOwn(item)) { Item = item; Click += delegate { picker.ChooseItem(item); }; }
        // A creator. What there is to know of the packs stands in place of their number. Assistive technology hears both: Windows Forms
        // doesn't tell it that a row has a submenu.
        public PackRow(string title, string count, string news, PackMenu packs) : this(title, news.Length > 0 ? news : count, false)
        {
            DropDown = Packs = packs;
            if (news.Length > 0) AccessibleName = PackPicker.Words(title, false, count + AppearanceComboBox.StateGap + news);
        }
        protected override void OnPaint(PaintEventArgs e) { ((PackMenu)Owner).Draw(this, e.Graphics); }
    }
}
