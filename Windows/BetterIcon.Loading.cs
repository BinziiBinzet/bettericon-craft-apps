using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using BetterIcon.Windows;

namespace BetterIcon.Tray
{
    // Pack artwork decoded at the sizes the grids use, kept across pack changes: returning to a pack shows it without
    // decoding its files again. An entry names the file with its size and modification time, so a changed or updated
    // file is decoded again. Callers get their own copy of each image. Once the kept images pass the limit, the least
    // recently used go first. Safe to use from the window thread and the thread pool at once.
    sealed class ThumbnailCache
    {
        sealed class Entry { public string Key; public Bitmap Image; public long Bytes; }
        readonly object gate = new object();
        readonly Dictionary<string, LinkedListNode<Entry>> images = new Dictionary<string, LinkedListNode<Entry>>(StringComparer.OrdinalIgnoreCase);
        readonly LinkedList<Entry> recent = new LinkedList<Entry>();
        // The largest size each file's artwork offers, as LauncherForm.DescribeArtwork found it.
        readonly Dictionary<string, int> sides = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        readonly long limit;
        long bytes;
        public ThumbnailCache(long limitBytes) { limit = limitBytes; }
        // The file's full path, length and last write time, or null when it isn't there or can't be read.
        public static string Stamp(string path)
        {
            if (String.IsNullOrEmpty(path)) return null;
            try {
                FileInfo file = new FileInfo(path);
                if (!file.Exists) return null;
                return file.FullName + "|" + file.Length.ToString(CultureInfo.InvariantCulture) + "|" + file.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (System.Security.SecurityException) { return null; }
        }
        public static string Key(string stamp, int index, int size)
        {
            return stamp == null ? null : stamp + "|" + index.ToString(CultureInfo.InvariantCulture) + "|" + size.ToString(CultureInfo.InvariantCulture);
        }
        public Bitmap Find(string key)
        {
            if (key == null) return null;
            lock (gate) {
                LinkedListNode<Entry> node;
                if (!images.TryGetValue(key, out node)) return null;
                recent.Remove(node); recent.AddFirst(node);
                return Copy(node.Value.Image);
            }
        }
        public bool Holds(string key)
        {
            if (key == null) return false;
            lock (gate) return images.ContainsKey(key);
        }
        public void Keep(string key, Bitmap image)
        {
            long size = (long)image.Width * image.Height * 4;
            if (key == null || size > limit) return;
            Bitmap copy = Copy(image);
            lock (gate) {
                LinkedListNode<Entry> old;
                if (images.TryGetValue(key, out old)) Remove(old);
                images[key] = recent.AddFirst(new Entry { Key = key, Image = copy, Bytes = size });
                bytes += size;
                while (bytes > limit && recent.Last != null) Remove(recent.Last);
            }
        }
        public bool TryGetSide(string key, out int side)
        {
            side = 0;
            if (key == null) return false;
            lock (gate) return sides.TryGetValue(key, out side);
        }
        public void KeepSide(string key, int side)
        {
            if (key == null) return;
            lock (gate) { if (sides.Count >= 8192) sides.Clear(); sides[key] = side; }
        }
        public void Clear()
        {
            lock (gate) {
                foreach (Entry entry in recent) entry.Image.Dispose();
                recent.Clear(); images.Clear(); sides.Clear(); bytes = 0;
            }
        }
        void Remove(LinkedListNode<Entry> node)
        {
            recent.Remove(node); images.Remove(node.Value.Key); bytes -= node.Value.Bytes; node.Value.Image.Dispose();
        }
        // A copy of the pixels themselves: a GDI+ clone may share them with the original.
        internal static Bitmap Copy(Bitmap source)
        {
            Bitmap copy = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
            Rectangle bounds = new Rectangle(0, 0, source.Width, source.Height);
            try {
                BitmapData from = source.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try {
                    BitmapData to = copy.LockBits(bounds, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                    try {
                        int length = checked(source.Width * 4); byte[] row = new byte[length];
                        for (int y = 0; y < source.Height; y++) {
                            Marshal.Copy(IntPtr.Add(from.Scan0, y * from.Stride), row, 0, length);
                            Marshal.Copy(row, 0, IntPtr.Add(to.Scan0, y * to.Stride), length);
                        }
                    }
                    finally { copy.UnlockBits(to); }
                }
                finally { source.UnlockBits(from); }
                return copy;
            }
            catch { copy.Dispose(); throw; }
        }
    }

    // A native combo changes its selected index while browsing, including on arrow keys.
    // Only activating a list row or confirming it with Enter may initiate a download.
    sealed class PackPicker : AppearanceComboBox
    {
        // ---- What the list says of a pack ----
        // The ID of the pack in use, or null, and the IDs of the packs that have come since a list with them was last open.
        string applied;
        string[] fresh = new string[0];
        // Those that the open list had when it was opened: they stay new in it while it is open.
        readonly HashSet<string> arrived = new HashSet<string>(StringComparer.Ordinal);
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
        internal override string ItemName(object item) { ThemeEntry pack = item as ThemeEntry; return pack == null ? item.ToString() : pack.DisplayName; }
        // In use is the pack that was last applied. The closed list says only what matters for the pack it shows. The open one
        // also says which packs are on this PC and which are not, and which have come since it was last open.
        internal override string ItemState(object item, bool open)
        {
            ThemeEntry pack = item as ThemeEntry;
            if (pack != null && pack.UpdateAvailable) return "Update available";
            if (pack != null && pack.Withdrawn) return "No longer offered";
            bool missing = pack != null && pack.NeedsDownload;
            if (!missing && InUse(item)) return "In use";
            if (open && missing && (arrived.Contains(pack.Id) || fresh.Contains(pack.Id))) return "New";
            return missing ? "Download" : open && pack != null && pack.Downloaded ? "Downloaded" : "";
        }
        internal override bool Marked { get { return fresh.Length > 0 && Items.OfType<ThemeEntry>().Any(pack => fresh.Contains(pack.Id)); } }
        string Words(object item, bool open) { string said = ItemState(item, open); return ItemName(item) + (said.Length == 0 ? "" : StateGap + said); }
        // The entry that was chosen. While the list is open its selected row is the one under the pointer, or the arrow keys'.
        public object Chosen { get { return browsing ? accepted : SelectedItem; } }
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
        // A right-click on the list, at this place, or the menu key, without one.
        public event Action<Point?> MenuRequested;

        [StructLayout(LayoutKind.Sequential)]
        struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct ComboInfo { public int Size; public Rect Item, Button; public int ButtonState; public IntPtr Combo, Edit, List; }
        [StructLayout(LayoutKind.Sequential)]
        struct MouseTracking { public int Size, Flags; public IntPtr Window; public int HoverTime; }
        [DllImport("user32.dll")] static extern bool GetComboBoxInfo(IntPtr combo, ref ComboInfo info);
        [DllImport("user32.dll")] static extern bool TrackMouseEvent(ref MouseTracking tracking);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref Point point);
        [DllImport("user32.dll")] static extern bool InvalidateRect(IntPtr window, IntPtr area, bool erase);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", EntryPoint = "SendMessageW")] static extern IntPtr GetItemRect(IntPtr hwnd, int msg, IntPtr index, ref Rect rect);
        readonly Rows rows;
        PackHoverPreview hover;
        bool browsing, updating, labelsWait;
        object accepted;
        public event EventHandler PackChosen;
        public PackPicker() { rows = new Rows(this); FormattingEnabled = true; }
        public void EnablePreviews(PackPreviewStore store, bool fileList = false) { hover = new PackHoverPreview(store, this, fileList); }
        sealed class Rows : NativeWindow
        {
            readonly PackPicker picker;
            IntPtr? pointer, procedure;
            public Rows(PackPicker owner) { picker = owner; }
            public void Attach(IntPtr list) { AssignHandle(list); procedure = WindowHooks.Procedure(list); }
            public void LetGo() { if (procedure.HasValue) WindowHooks.LetGo(this, procedure.Value); }
            object Hit(IntPtr point, out Rectangle screen)
            {
                screen = Rectangle.Empty;
                int xy = unchecked((int)point.ToInt64()), x = (short)xy, y = (short)(xy >> 16);
                int hit = SendMessage(Handle, 0x01A9, IntPtr.Zero, point).ToInt32(); // LB_ITEMFROMPOINT
                int index = hit & 0xffff;
                var rect = new Rect();
                if ((hit >> 16) != 0 || index >= picker.Items.Count || GetItemRect(Handle, 0x0198, (IntPtr)index, ref rect).ToInt64() == -1 ||
                    x < rect.Left || x >= rect.Right || y < rect.Top || y >= rect.Bottom) return null;
                var top = new Point(rect.Left, rect.Top);
                if (!ClientToScreen(Handle, ref top)) return null;
                screen = new Rectangle(top.X, top.Y, rect.Right - rect.Left, rect.Bottom - rect.Top);
                return picker.Items[index];
            }
            public void ResetHover()
            {
                pointer = null;
                if (picker.hover != null) picker.hover.Clear();
            }
            public void RefreshHover()
            {
                if (!pointer.HasValue || !picker.browsing || picker.hover == null) return;
                Rectangle bounds;
                var theme = Hit(pointer.Value, out bounds) as ThemeEntry;
                picker.hover.Hover(theme, bounds);
            }
            // The wheel moves the rows under a pointer that rests. The row that is there now is the one previewed, and the one
            // Enter takes: Windows leaves the list's current row where it was, which may be out of sight.
            public void FollowWheel()
            {
                RefreshHover();
                Rectangle bounds;
                object row = pointer.HasValue && picker.browsing ? Hit(pointer.Value, out bounds) : null;
                if (row != null) SendMessage(Handle, 0x0186, (IntPtr)picker.Items.IndexOf(row), IntPtr.Zero); // LB_SETCURSEL
            }
            protected override void WndProc(ref Message m)
            {
                object clicked = null;
                Rectangle bounds;
                if (m.Msg == 0x0202 && picker.browsing) clicked = Hit(m.LParam, out bounds);
                base.WndProc(ref m);
                if (clicked != null && !picker.IsDisposed) picker.ChooseItem(clicked);
                if (!picker.browsing || picker.hover == null) return;
                switch (m.Msg) {
                    case 0x0200: // WM_MOUSEMOVE
                        if (!pointer.HasValue) {
                            var track = new MouseTracking { Size = Marshal.SizeOf(typeof(MouseTracking)), Flags = 2, Window = Handle };
                            TrackMouseEvent(ref track);
                        }
                        pointer = m.LParam; RefreshHover(); break;
                    case 0x02A3: case 0x00A0: // WM_MOUSELEAVE, WM_NCMOUSEMOVE (scrollbar)
                        ResetHover(); break;
                    case 0x020A: FollowWheel(); break; // WM_MOUSEWHEEL
                    case 0x0115: case 0x0197: // WM_VSCROLL, LB_SETTOPINDEX
                        RefreshHover(); break;
                }
            }
        }
        protected override void OnDropDown(EventArgs e)
        {
            browsing = true;
            if (hover != null) hover.WarmUp();
            arrived.UnionWith(Items.OfType<ThemeEntry>().Select(pack => pack.Id).Where(fresh.Contains));
            // Two pickers share the row, so let the list grow to show each full pack name.
            int widest = Width;
            foreach (object item in Items) widest = Math.Max(widest, TextRenderer.MeasureText(Words(item, true), Font).Width + SystemInformation.VerticalScrollBarWidth + 12);
            if (DropDownWidth != widest) DropDownWidth = widest;
            var info = new ComboInfo { Size = Marshal.SizeOf(typeof(ComboInfo)) };
            if (GetComboBoxInfo(Handle, ref info) && info.List != rows.Handle) {
                // A list held from before went with the picker's earlier window.
                if (rows.Handle != IntPtr.Zero) rows.ReleaseHandle();
                if (info.List != IntPtr.Zero) rows.Attach(info.List);
            }
            base.OnDropDown(e);
        }
        protected override void OnDropDownClosed(EventArgs e)
        {
            browsing = false; arrived.Clear();
            rows.ResetHover();
            if (!updating) SetSilently(accepted);
            base.OnDropDownClosed(e);
            if (labelsWait) RefreshLabels();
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
            if (DroppedDown) DroppedDown = false;
            SetSilently(item);
            if (changed || (pack != null && (pack.UpdateAvailable || pack.CanRepair))) NotifyChoice();
        }
        protected override void OnSelectedIndexChanged(EventArgs e)
        {
            base.OnSelectedIndexChanged(e);
            if (browsing || updating) return;
            var pack = SelectedItem as ThemeEntry;
            if (pack != null && pack.NeedsDownload) { SetSilently(accepted); return; }
            if (Object.Equals(accepted, SelectedItem)) return;
            accepted = SelectedItem;
            // Restoring an installed pack can reveal an update. Only an explicit
            // row click, Enter or tray selection should start that update.
            if (pack == null || !pack.UpdateAvailable) NotifyChoice();
        }
        void NotifyChoice() { var chosen = PackChosen; if (chosen != null) chosen(this, EventArgs.Empty); }
        void ConfirmRow()
        {
            int index = rows.Handle == IntPtr.Zero ? -1 : SendMessage(rows.Handle, 0x0188, IntPtr.Zero, IntPtr.Zero).ToInt32(); // LB_GETCURSEL
            if (index >= 0 && index < Items.Count) ChooseItem(Items[index]);
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (browsing && key == Keys.Enter) { ConfirmRow(); return true; }
            if (!DroppedDown && (key == Keys.Up || key == Keys.Down || key == Keys.Home || key == Keys.End || key == Keys.PageUp || key == Keys.PageDown)) DroppedDown = true;
            return base.ProcessCmdKey(ref msg, key);
        }
        protected override void WndProc(ref Message m)
        {
            // WM_CONTEXTMENU covers right-click, Shift+F10 and the menu key.
            if (m.Msg == 0x007B && MenuRequested != null) {
                long position = m.LParam.ToInt64();
                MenuRequested(unchecked((int)position) == -1 ? (Point?)null : PointToClient(new Point(unchecked((short)position), unchecked((short)(position >> 16)))));
                m.Result = IntPtr.Zero; return;
            }
            if (browsing && m.Msg == 0x0100 && m.WParam.ToInt32() == (int)Keys.Enter) { ConfirmRow(); return; }
            base.WndProc(ref m);
            if (browsing && m.Msg == 0x020A) rows.FollowWheel();
            if (browsing && (m.Msg == 0x0100 || m.Msg == 0x0115)) rows.RefreshHover();
        }
        public void RefreshLabels()
        {
            // Filling the list again takes it to the pack in use, and the rows under a pointer that is about to click are others
            // then. An open list draws its rows from the packs themselves, so it only has to be painted.
            labelsWait = browsing && rows.Handle != IntPtr.Zero;
            if (labelsWait) { InvalidateRect(rows.Handle, IntPtr.Zero, false); return; }
            object selected = SelectedItem;
            updating = true;
            try { RefreshItems(); SelectedItem = selected; } finally { updating = false; }
            Invalidate();
        }
        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (rows != null) { rows.ResetHover(); rows.LetGo(); }
            base.OnHandleDestroyed(e);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && hover != null) { hover.Dispose(); hover = null; }
            base.Dispose(disposing);
        }
    }

    // The apps and packs as BetterIcon last showed them, kept in the state folder. Reading them takes the worker several
    // seconds, and almost every start finds them as the last one left them. So a start shows the kept ones at once and
    // reads them again in the background: the window is in use meanwhile, and they are drawn again only if the reading
    // differs. The file belongs to one build of BetterIcon, because an update moves the program and may change what a
    // reading holds. The first start after an update has no file it can use, and reads before the window can be used.
    public sealed class StartupCatalog
    {
        public const string FileName = "tray-catalog.json";
        public string Build { get; set; }
        public string Version { get; set; }
        public AppEntry[] Apps { get; set; }
        public ThemeEntry[] Themes { get; set; }
        public Dictionary<string, string> PackAliases { get; set; }

        static System.Web.Script.Serialization.JavaScriptSerializer Json()
        {
            return new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = 16777216 };
        }
        // The build a file belongs to: the program, its worker and the worker's scripts, each by path, length and time.
        public static string BuildOf(string source)
        {
            string[] files = new[] { Application.ExecutablePath }.Concat(new[] { "BetterIcon.TrayWorker.ps1", "BetterIcon.Windows.psm1", "BetterIcon.Catalog.ps1", "BetterIcon.OnDemand.ps1" }
                .Select(name => Path.Combine(source, name))).ToArray();
            return String.Join("\n", files.Select(file => ThumbnailCache.Stamp(file) ?? file));
        }
        // Apps and packs as the file holds them.
        // themes are the packs as the worker listed them, which the window's own list (Catalog.Themes) no longer is.
        public static string Text(string build, Catalog catalog, ThemeEntry[] themes)
        {
            return Json().Serialize(new StartupCatalog { Build = build, Version = catalog.Version, Apps = catalog.Apps, Themes = themes, PackAliases = catalog.PackAliases });
        }
        // The same apps and packs give the same signature. The serializer's text does not: it names a class's properties
        // in an order that depends on what the process has asked of that class before. A signature counts what a reading
        // holds, which are the properties that can be set, by name, and the entries of a table by key.
        public static string Signature(Catalog catalog, ThemeEntry[] themes)
        {
            StringBuilder text = new StringBuilder(262144);
            Sign(text, catalog.Version); Sign(text, catalog.Apps); Sign(text, themes); Sign(text, catalog.PackAliases);
            return text.ToString();
        }
        static readonly Dictionary<Type, System.Reflection.PropertyInfo[]> signed = new Dictionary<Type, System.Reflection.PropertyInfo[]>();
        static System.Reflection.PropertyInfo[] Signed(Type type)
        {
            lock (signed) {
                System.Reflection.PropertyInfo[] properties;
                if (!signed.TryGetValue(type, out properties)) {
                    properties = type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                        .Where(property => property.CanRead && property.CanWrite && property.GetIndexParameters().Length == 0)
                        .OrderBy(property => property.Name, StringComparer.Ordinal).ToArray();
                    signed[type] = properties;
                }
                return properties;
            }
        }
        static void Sign(StringBuilder text, object value)
        {
            if (value == null) { text.Append("n;"); return; }
            string word = value as string;
            if (word != null) { text.Append('s').Append(word.Length).Append(':').Append(word).Append(';'); return; }
            if (value is bool) { text.Append((bool)value ? "t;" : "f;"); return; }
            if (value.GetType().IsValueType) { text.Append('v').Append(Convert.ToString(value, CultureInfo.InvariantCulture)).Append(';'); return; }
            IDictionary<string, string> table = value as IDictionary<string, string>;
            if (table != null) {
                text.Append('{').Append(table.Count).Append(':');
                foreach (string key in table.Keys.OrderBy(key => key, StringComparer.Ordinal)) { Sign(text, key); Sign(text, table[key]); }
                text.Append('}'); return;
            }
            Array list = value as Array;
            if (list != null) {
                text.Append('[').Append(list.Length).Append(':');
                foreach (object item in list) Sign(text, item);
                text.Append(']'); return;
            }
            text.Append('(');
            foreach (System.Reflection.PropertyInfo property in Signed(value.GetType())) { text.Append(property.Name).Append('='); Sign(text, property.GetValue(value, null)); }
            text.Append(')');
        }
        // The kept apps and packs, or null: no file, another build's file, or one that cannot be read.
        public static Catalog Read(string path, string build)
        {
            try {
                if (!File.Exists(path)) return null;
                string kept = File.ReadAllText(path, System.Text.Encoding.UTF8);
                StartupCatalog saved = Json().Deserialize<StartupCatalog>(kept);
                if (saved == null || saved.Build != build || saved.Apps == null || saved.Themes == null ||
                    saved.Apps.Any(app => app == null) || saved.Themes.Any(theme => theme == null || theme.Id == null || theme.Icons == null)) return null;
                return new Catalog { Version = saved.Version, Apps = saved.Apps, Themes = saved.Themes, PackAliases = saved.PackAliases };
            }
            catch (Exception error) { System.Diagnostics.Trace.WriteLine("BetterIcon kept apps and packs: " + error.Message); return null; }
        }
        // Replaces the file as a whole, so that a start never finds half of one. False when it could not be written.
        public static bool Write(string path, string text)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllText(temporary, text, new System.Text.UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
                return true;
            }
            catch (Exception error) { System.Diagnostics.Trace.WriteLine("BetterIcon kept apps and packs: " + error.Message); return false; }
            finally {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    public sealed partial class LauncherForm
    {
        // ---- The apps and packs of the last start --------------------------------------------------------------------
        // Where they are kept, and the build they belong to. Null in a fixture that does not ask for them.
        readonly string savedCatalogPath, savedCatalogBuild;
        // The signature of what the file holds, as far as this process knows.
        string savedCatalogSignature;
        // The window shows apps and packs kept from the last start that no reading has confirmed yet.
        bool catalogUnconfirmed;
        // Counts whatever may change the apps and packs on screen: an operation's start, a reading that is shown, a reply
        // that changes them. A reading in the background that began before the count moved is not shown.
        int catalogEpoch;
        Task catalogConfirmation = Task.FromResult(0);
        readonly System.Windows.Forms.Timer catalogSaveTimer = new System.Windows.Forms.Timer { Interval = 2000 };

        // At start: the kept apps and packs go on screen. False without a file this build can use.
        bool ShowSavedCatalog()
        {
            if (savedCatalogPath == null || catalog != null) return false;
            Catalog saved = StartupCatalog.Read(savedCatalogPath, savedCatalogBuild);
            if (saved == null) return false;
            try {
                string signature = StartupCatalog.Signature(saved, saved.Themes);
                ShowCatalog(saved, false);
                savedCatalogSignature = signature;
                TraceFixture("Kept apps and packs shown");
                return true;
            }
            catch (Exception error) {
                // Whatever is wrong with the file, this start reads the apps and packs as it would without one.
                System.Diagnostics.Trace.WriteLine("BetterIcon kept apps and packs: " + error.Message);
                catalog = null; catalogUnconfirmed = false; bundledThemes = new ThemeEntry[0];
                return false;
            }
        }
        // The reading that follows a start from the kept apps and packs. Nothing waits for it and nothing is disabled
        // meanwhile. It is shown only if it differs from what is on screen, and only while nothing else is going on. An
        // operation that began meanwhile may have changed the apps or packs itself, so the reading starts again once that
        // is over. A reading the user asks for, or one that ends an operation, confirms them as well, and this one then
        // has nothing left to do.
        async Task ConfirmCatalog()
        {
            while (catalogUnconfirmed && !IsDisposed && !Disposing) {
                if (busy) { await Task.Delay(200); continue; }
                int epoch = catalogEpoch;
                try {
                    // ArtCraft may have added an app. The worker this reading starts is told of it.
                    UseKnownApps();
                    Task listed = ListShortcuts();
                    await SettleAddedApps(false);
                    if (IsDisposed || Disposing || !catalogUnconfirmed) return;
                    WorkerReply reply = await worker.Run(new WorkerRequest { Action = "Catalog" }, false);
                    await listed;
                    Catalog read = reply.Catalog;
                    string signature = await Task.Run(() => StartupCatalog.Signature(read, read.Themes));
                    if (IsDisposed || Disposing || !catalogUnconfirmed) return;
                    if (busy || epoch != catalogEpoch) { TraceFixture("Kept apps and packs read again"); continue; }
                    if (signature == StartupCatalog.Signature(catalog, bundledThemes)) {
                        // As the last start left them: nothing is drawn again. Only what a pack says of apps that are not added
                        // here was written before the shortcuts were known.
                        catalogUnconfirmed = false;
                        ShowTaskbarIcons();
                        NotePreview(packPreview, SelectedTheme, false); NotePreview(filePreview, SelectedFileTheme, true);
                        TraceFixture("Kept apps and packs confirmed");
                        return;
                    }
                    // They differ. The window takes the reading at a moment when nothing is open or held.
                    while (!CatalogCanChange() && epoch == catalogEpoch) {
                        await Task.Delay(200);
                        if (IsDisposed || Disposing || !catalogUnconfirmed) return;
                    }
                    if (busy || epoch != catalogEpoch) { TraceFixture("Kept apps and packs read again"); continue; }
                    ShowCatalog(read, true);
                    TraceFixture("Kept apps and packs replaced");
                    return;
                }
                catch (Exception error) {
                    // The kept apps and packs stay on screen. The failure is reported as a start without them reports it.
                    if (IsDisposed || Disposing || !catalogUnconfirmed) return;
                    TraceFixture("Kept apps and packs not confirmed");
                    Report(error);
                    return;
                }
            }
        }
        // Nothing the user is in the middle of: no operation or dialog, no open list or menu, no mouse button held.
        bool CatalogCanChange()
        {
            return !busy && Enabled && (!IsHandleCreated || IsWindowEnabled(Handle)) && !OwnedForms.Any(form => form.Visible) && !PackListOpen && !AppearanceMenuOpen && !MenuOpen && Control.MouseButtons == MouseButtons.None;
        }
        // ---- Lists that keep themselves up to date ------------------------------------------------------------------
        // The background's request for a new pack list, while its worker runs. Another one would find that list locked.
        Task packRefresh;
        async Task PackRefreshEnded()
        {
            Task running = packRefresh;
            if (running == null) return;
            try { await running; } catch (Exception error) { System.Diagnostics.Trace.WriteLine("BetterIcon pack refresh: " + error.Message); }
        }
        // The regular check found packs or updates the lists don't have, or apps and file types nobody knew. The lists are fetched
        // and read in the background as a start reads its kept ones again (ConfirmCatalog): nothing is disabled, and they are shown
        // at a moment when nothing is open or held. The chosen packs stay chosen, and no pack is downloaded. A list the user asks
        // for meanwhile has the new ones too, and this one then has nothing left to do.
        async Task TakeNewLists()
        {
            int generation = packCheckGeneration;
            bool refresh = true;
            while (generation == packCheckGeneration && !IsDisposed && !Disposing) {
                if (busy || catalog == null) { await Task.Delay(200); continue; }
                int epoch = catalogEpoch;
                refresh |= UseKnownApps();
                await SettleAddedApps(false);
                if (IsDisposed || Disposing) return;
                Task<WorkerReply> asked = worker.Run(new WorkerRequest { Action = refresh ? "RefreshPackCatalog" : "Catalog" }, false);
                if (refresh) packRefresh = asked;
                WorkerReply reply;
                try { reply = await asked; } finally { packRefresh = null; }
                // The new list can come with newer lists of apps and file types. The worker made it without them: once more then.
                refresh = UseKnownApps();
                if (IsDisposed || Disposing || refresh || busy || epoch != catalogEpoch) continue;
                Catalog read = reply.Catalog;
                string signature = await Task.Run(() => StartupCatalog.Signature(read, read.Themes));
                while (!IsDisposed && !Disposing && epoch == catalogEpoch && generation == packCheckGeneration && !CatalogCanChange()) await Task.Delay(200);
                if (IsDisposed || Disposing || epoch != catalogEpoch || generation != packCheckGeneration) continue;
                // The status line keeps what it says of the last thing the user did.
                if (catalogUnconfirmed || signature != StartupCatalog.Signature(catalog, bundledThemes)) ShowCatalog(read, true, status.Text.Length == 0 || catalog.Apps.Length == 0);
                packCheckGeneration++; packUpdateCheck = null; previewStore.Refresh();
                TraceFixture("New lists taken in");
                return;
            }
        }
        // The packs that have come, or got an update, since the user last opened a list with them. Packs the user took off the lists,
        // and expanded ones while their setting is off, are in no list and don't count. Neither does the first list there is. After
        // an update BetterIcon begins with the list it came with. A pack that this one lacks stays known, unless it was new still.
        void NoteFreshPacks()
        {
            Dictionary<string, bool> now = bundledThemes.Where(pack => !pack.IsDefault && !pack.Withdrawn).GroupBy(pack => pack.Id)
                .ToDictionary(same => same.Key, same => same.Any(pack => pack.UpdateAvailable), StringComparer.Ordinal), known = preferences.KnownPacks;
            if (now.Count == 0) return;
            string[] fresh = preferences.FreshPacks ?? new string[0], left = fresh.Where(now.ContainsKey).ToArray();
            if (known != null) {
                bool updated;
                left = left.Union(themes.Items.OfType<ThemeEntry>().Concat(fileThemes.Items.OfType<ThemeEntry>())
                    .Where(pack => !pack.IsDefault && !pack.Managed && !pack.Withdrawn && (!known.TryGetValue(pack.Id, out updated) || (pack.UpdateAvailable && !updated))).Select(pack => pack.Id)).ToArray();
                foreach (var pack in known.Where(pack => !now.ContainsKey(pack.Key) && !fresh.Contains(pack.Key))) now[pack.Key] = pack.Value;
                if (left.SequenceEqual(fresh) && now.Count == known.Count && now.All(pack => known.TryGetValue(pack.Key, out updated) && updated == pack.Value)) return;
            }
            preferences.FreshPacks = left; preferences.KnownPacks = now;
            SavePreferences(); DescribeLists();
        }
        // A list was opened: the user has seen its packs.
        void PacksSeen(PackPicker list)
        {
            string[] fresh = preferences.FreshPacks ?? new string[0], left = fresh.Except(list.Items.OfType<ThemeEntry>().Select(pack => pack.Id)).ToArray();
            if (left.Length == fresh.Length) return;
            preferences.FreshPacks = left;
            SavePreferences(); DescribeLists();
        }
        // Look now in Settings: the installed apps, then the packs, and in one sentence what came of both.
        async Task LookAgain()
        {
            if (busy) return;
            // An app is told by its shortcuts, and a developer build by its program: what its tile goes by changes once another app
            // has its name.
            Func<LauncherTile, IEnumerable<string>> places = tile => tile.Source.Shortcuts.Select(app => app.Shortcut ?? app.Target);
            HashSet<string> apps = new HashSet<string>(appTiles.SelectMany(places), StringComparer.OrdinalIgnoreCase);
            Dictionary<string, bool> packs = ListableThemes().GroupBy(pack => pack.Id).ToDictionary(same => same.Key, same => same.Any(pack => pack.UpdateAvailable), StringComparer.Ordinal);
            await RefreshInstalledApps();
            if (IsDisposed || Disposing) return;
            string strays = returnedStrays.Length > 0 ? StraysText(returnedStrays) : null;
            bool read = await ReadCatalog(true);
            if (read) await RestoreChosenPacks();
            if (IsDisposed || Disposing || busy) return;
            ThemeEntry[] listed = ListableThemes();
            bool had;
            int newApps = appTiles.Count(tile => !places(tile).Any(apps.Contains)), newPacks = listed.Count(pack => !packs.ContainsKey(pack.Id)),
                updates = listed.Count(pack => pack.UpdateAvailable && packs.TryGetValue(pack.Id, out had) && !had);
            string[] found = new[] { newApps == 0 ? null : newApps + (newApps == 1 ? " new app" : " new apps"), newPacks == 0 ? null : newPacks + (newPacks == 1 ? " new pack" : " new packs"),
                updates == 0 ? null : updates == 1 ? "an update for 1 pack" : "updates for " + updates + " packs" }.Where(part => part != null).ToArray();
            string result = found.Length > 0 ? "Found " + AppNames.Join(found) + "." : read ? "No new apps or packs." : null;
            // What went wrong, or what the chosen packs leave out, is on the status line already.
            status.Text = String.Join(" ", new[] { result, strays, status.Text }.Where(part => !String.IsNullOrEmpty(part)));
        }
        // What is on screen is kept for the next start: a moment after it last changed, and as BetterIcon closes.
        void KeepCatalogSoon()
        {
            if (savedCatalogPath == null || IsDisposed || Disposing) return;
            catalogSaveTimer.Stop(); catalogSaveTimer.Start();
        }
        void KeepCatalog()
        {
            catalogSaveTimer.Stop();
            // While an operation runs, nothing is kept: its end asks again.
            if (savedCatalogPath == null || catalog == null || busy) return;
            try {
                string signature = StartupCatalog.Signature(catalog, bundledThemes);
                if (signature == savedCatalogSignature) return;
                if (!StartupCatalog.Write(savedCatalogPath, StartupCatalog.Text(savedCatalogBuild, catalog, bundledThemes))) return;
                savedCatalogSignature = signature;
                TraceFixture("Apps and packs kept for the next start");
            }
            catch (Exception error) { System.Diagnostics.Trace.WriteLine("BetterIcon kept apps and packs: " + error.Message); }
        }

        readonly TableLayoutPanel loadingPanel = new TableLayoutPanel();
        readonly Label loadingMessage = new Label();
        readonly ProgressBar loadingProgress = new ThemedProgressBar();
        // The bar appears only once an operation has lasted this long, so a quick pack change finishes without it.
        readonly System.Windows.Forms.Timer loadingDelay = new System.Windows.Forms.Timer();
        int loadingWait;
        bool loadingWanted;
        Task packLoadTask = Task.FromResult(0);
        ThemeEntry loadingTheme;
        object loadingFileTheme;
        string renderedThemeId, renderedFileThemeId;
        // The chosen app pack while it is not on the computer. The list shows another pack until it is downloaded again.
        string wantedThemeId;

        void BuildLoadingIndicator()
        {
            ConfigureIndicator(loadingPanel, loadingMessage, loadingProgress);
            // Drawn over the bottom of the window, inside its margin, so showing or hiding it never resizes the pages.
            loadingPanel.Dock = DockStyle.None;
            loadingPanel.Bounds = new Rectangle(Padding.Left, ClientSize.Height - Padding.Bottom - loadingPanel.Height, Math.Max(1, ClientSize.Width - Padding.Horizontal), loadingPanel.Height);
            loadingPanel.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            Controls.Add(loadingPanel); loadingPanel.BringToFront();
            loadingWait = fixtureSettings == null ? 150 : Math.Max(0, fixtureSettings.LoadingIndicatorDelay ?? 0);
            loadingDelay.Tick += delegate { loadingDelay.Stop(); if (loadingWanted && !IsDisposed) RevealLoading(); };
        }
        static void ConfigureIndicator(TableLayoutPanel panel, Label label, ProgressBar bar)
        {
            panel.Name = "LoadingIndicator"; panel.Dock = DockStyle.Bottom;
            panel.Height = 52; panel.Padding = new Padding(16, 6, 16, 8);
            panel.ColumnCount = 1; panel.RowCount = 2;
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            label.Dock = DockStyle.Fill; label.Margin = Padding.Empty;
            label.AutoEllipsis = true; label.TextAlign = ContentAlignment.MiddleLeft;
            bar.Dock = DockStyle.Fill; bar.Margin = Padding.Empty;
            bar.Style = ProgressBarStyle.Marquee; bar.MarqueeAnimationSpeed = 0;
            panel.Controls.Add(label, 0, 0); panel.Controls.Add(bar, 0, 1);
            panel.Visible = false;
        }
        static void UpdateIndicator(TableLayoutPanel panel, Label label, ProgressBar bar, bool visible, string message)
        {
            if (!String.IsNullOrEmpty(message)) label.Text = label.AccessibleName = bar.AccessibleName = message;
            bar.MarqueeAnimationSpeed = visible ? 30 : 0;
            panel.Visible = visible;
            if (visible) panel.Update();
        }
        void ShowLoading(bool value, string message)
        {
            loadingWanted = value;
            if (!value || loadingWait <= 0 || loadingPanel.Visible) {
                loadingDelay.Stop();
                UpdateIndicator(loadingPanel, loadingMessage, loadingProgress, value, message);
                if (value) loadingPanel.BringToFront();
                return;
            }
            // Not on screen yet: the message waits in the bar for the moment it appears.
            if (!String.IsNullOrEmpty(message)) loadingMessage.Text = loadingMessage.AccessibleName = loadingProgress.AccessibleName = message;
            if (!loadingDelay.Enabled) { loadingDelay.Interval = loadingWait; loadingDelay.Start(); }
        }
        void RevealLoading()
        {
            UpdateIndicator(loadingPanel, loadingMessage, loadingProgress, true, null);
            loadingPanel.BringToFront();
        }
        static string PackActivity(ThemeEntry theme, bool fetched = false)
        {
            if (theme == null) return "Loading original file icons...";
            return (fetched ? "Loading " : theme.HasDownload ? "Downloading " : theme.CanRepair ? "Repairing " : "Loading ") + theme.DisplayName + "...";
        }
        void SelectPack()
        {
            if (fillingThemes) return;
            if (busy) {
                fillingThemes = true;
                try { themes.SelectedItem = loadingTheme ?? (catalog == null ? null : catalog.Themes.FirstOrDefault(theme => theme.Id == renderedThemeId)); }
                finally { fillingThemes = false; }
                return;
            }
            packLoadTask = LoadSelectedPack();
        }

        sealed class ArtworkRequest
        {
            // Item is the pack's item, by its key (LeftOutItem.Key). An app's own icon has none: it is never left out.
            public string Path, Name, Tooltip, Item;
            public int Index;
            public object Tag;
        }
        sealed class PreparedArtwork : IDisposable
        {
            public readonly List<ArtworkRequest> Items = new List<ArtworkRequest>();
            public readonly List<Bitmap> Images = new List<Bitmap>();
            public readonly List<ArtworkSource> Sources = new List<ArtworkSource>();
            // Items of a pack whose image can't be drawn.
            public readonly List<ArtworkRequest> Unreadable = new List<ArtworkRequest>();
            public void Add(ArtworkRequest request, ArtworkSource source, Bitmap image) { Items.Add(request); Sources.Add(source); Images.Add(image); }
            public void Dispose() { foreach (Bitmap image in Images) image.Dispose(); }
        }
        // Decode off the window thread so painting and the progress animation continue.
        static PreparedArtwork Prepare(List<ArtworkRequest> requests, int size, Icon fallback, ThumbnailCache cache)
        {
            PreparedArtwork result = new PreparedArtwork();
            try {
                foreach (ArtworkRequest request in requests) {
                    ArtworkSource source = DescribeCachedArtwork(cache, request.Path, request.Index);
                    int decoded = DecodedSize(size, source);
                    Bitmap image = CachedThumbnail(cache, source, decoded);
                    if (image == null && request.Item != null && CanOpen(request.Path)) result.Unreadable.Add(request);
                    else result.Add(request, source, image ?? FallbackThumbnail(fallback, decoded));
                }
                return result;
            }
            catch { result.Dispose(); throw; }
        }
        // False for a file that another program has open: nothing is known to be wrong with it. One that is gone counts as open.
        static bool CanOpen(string path)
        {
            try { using (File.OpenRead(path)) return true; }
            catch (IOException) { return !File.Exists(path); }
            catch (UnauthorizedAccessException) { return false; }
            catch (ArgumentException) { return true; }
            catch (NotSupportedException) { return true; }
        }
        // Items whose image can't be drawn leave the pack, which names them with the reason, as it does WebP artwork that this
        // PC can't read.
        static void LeaveOut(ThemeEntry theme, bool files, List<ArtworkRequest> unreadable)
        {
            if (theme == null || unreadable.Count == 0) return;
            HashSet<string> paths = new HashSet<string>(unreadable.Select(item => item.Path ?? ""), StringComparer.OrdinalIgnoreCase);
            Func<Dictionary<string, string>, Dictionary<string, string>> rest = icons => icons == null ? null : icons.Where(icon => !paths.Contains(icon.Value)).ToDictionary(icon => icon.Key, icon => icon.Value);
            if (files) { theme.FileIcons = rest(theme.FileIcons); theme.AppFileIcons = rest(theme.AppFileIcons); theme.UnlistedFileIcons = rest(theme.UnlistedFileIcons); }
            else { theme.Icons = theme.Icons.Where(icon => !paths.Contains(PreviewPath(icon))).ToArray(); theme.IconCount = theme.Icons.Length; }
            theme.LeftOut = (theme.LeftOut ?? new LeftOutItem[0]).Concat(unreadable.Select(item => new LeftOutItem { Item = PackLibrary.ItemName(item.Item), Key = item.Item, Kind = files ? "File" : "App", Reason = LeftOutReason(theme, item.Path) })).ToArray();
        }
        static string LeftOutReason(ThemeEntry theme, string path)
        {
            if (theme.Managed) return PackLibrary.LostImage;
            return (path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ? WebpArtwork.Problem(path, true) : null) ?? ArtworkFile.Damaged(path);
        }
        // A chosen pack's artwork, ready to show. Its files are fetched first when they are not on this PC, when there is an
        // update, and when some are damaged, which a file that is whole from outside shows only when it is drawn. A pack that
        // is here stays usable when that fails: failure then gets the sentence that says so. Null once the window is gone.
        async Task<PreparedArtwork> PrepareChosen(ThemeEntry pack, bool files, Func<List<ArtworkRequest>> requests, int size, Action<string> failure)
        {
            bool fetched = false;
            while (true) {
                if (!fetched && pack != null && (pack.HasDownload || pack.CanRepair)) {
                    fetched = true;
                    bool repair = !pack.HasDownload;
                    status.Text = PackActivity(pack); ShowLoading(true, status.Text);
                    try { await DownloadTheme(pack, files); }
                    catch (Exception error) {
                        if (IsDisposed || Disposing) return null;
                        if (pack.NeedsDownload || !(files ? pack.HasFileIcons : pack.IconCount > 0)) throw;
                        System.Diagnostics.Trace.WriteLine("BetterIcon pack download: " + error.Message);
                        // The list of left-out items says why a damaged pack was not repaired.
                        if (repair) pack.RepairFailure = DownloadTexts.RepairFailed(pack, error.Message);
                        else failure(DownloadTexts.UpdateFailed(pack, error.Message));
                    }
                    if (IsDisposed || Disposing) return null;
                    status.Text = PackActivity(pack, true); ShowLoading(true, status.Text);
                }
                ThumbnailCache cache = thumbnails;
                PreparedArtwork prepared;
                using (Icon fallback = (Icon)Icon.Clone()) prepared = await Task.Run(() => Prepare(requests(), size, fallback, cache));
                if (IsDisposed || Disposing) { prepared.Dispose(); return null; }
                LeaveOut(pack, files, prepared.Unreadable);
                if (fetched || pack == null || !pack.CanRepair) return prepared;
                prepared.Dispose();
            }
        }
        // A pack whose artwork is all in the thumbnail cache, ready at once on the window thread. Null when an image would
        // have to be decoded or the pack can't be read: the loading path then does that work, and reports what goes wrong.
        PreparedArtwork PrepareFromCache(Func<List<ArtworkRequest>> requests, int size)
        {
            PreparedArtwork result = new PreparedArtwork();
            try {
                foreach (ArtworkRequest request in requests()) {
                    ArtworkSource source = DescribeCachedArtwork(thumbnails, request.Path, request.Index);
                    Bitmap image = thumbnails.Find(ThumbnailCache.Key(source.Stamp, source.Index, DecodedSize(size, source)));
                    if (image == null) { result.Dispose(); return null; }
                    result.Add(request, source, image);
                }
                return result;
            }
            catch (Exception) { result.Dispose(); return null; }
        }
        // After one grid gets new artwork, that grid is drawn at the icon size. The others stay as they are unless the new
        // artwork changed the largest size on offer, and with it the shared icon size.
        void ResizeForNewArtwork(bool packGrid, bool fileGrid)
        {
            int before = preferences.IconSize;
            UpdateIconSizeLimit();
            bool all = preferences.IconSize != before;
            if (all) ResizeAppIcons();
            if (all || packGrid) ResizePackIcons();
            if (all || fileGrid) ResizeFileIcons();
        }
        static List<ArtworkRequest> PackRequests(ThemeEntry theme, AppEntry[] installed)
        {
            List<ArtworkRequest> result = new List<ArtworkRequest>();
            string hint = Environment.NewLine + Tips.PreviewTile;
            if (theme.IsDefault) foreach (AppEntry app in installed.GroupBy(app => app.Application).Select(group => group.First()).OrderBy(app => !AppOrder.Leads(app.Application)).ThenBy(app => app.Application)) {
                string name = AppNames.Display(app.Application);
                result.Add(new ArtworkRequest { Path = app.OriginalIconPath, Index = app.OriginalIconIndex, Name = name, Tooltip = name + " - ArtCraft default" + hint, Tag = app.Application });
            }
            else foreach (ThemeIcon art in theme.Icons.OrderBy(icon => !AppOrder.Leads(icon.Application)).ThenBy(icon => icon.Application)) {
                string name = AppNames.Display(art.Application);
                result.Add(new ArtworkRequest { Path = PreviewPath(art), Name = name, Tooltip = name + hint, Tag = art.Application, Item = art.Application });
            }
            return result;
        }
        static List<ArtworkRequest> FileRequests(ThemeEntry theme)
        {
            return ProjectFormat.Artwork(theme).Tiles().Select(tile => new ArtworkRequest { Path = tile.Path, Name = tile.Name, Tooltip = tile.Tooltip, Item = tile.Item }).ToList();
        }
        static void Display(IconGridView grid, List<Bitmap> artwork, List<ArtworkSource> sources, PreparedArtwork prepared)
        {
            foreach (Bitmap image in artwork) image.Dispose();
            artwork.Clear(); sources.Clear(); grid.Items.Clear();
            artwork.AddRange(prepared.Images); sources.AddRange(prepared.Sources); prepared.Images.Clear();
            for (int i = 0; i < prepared.Items.Count; i++) {
                ArtworkRequest request = prepared.Items[i];
                grid.Items.Add(new ListViewItem(request.Name, i) { Tag = request.Tag, ToolTipText = request.Tooltip });
            }
        }
        // What an app pack has in all: the tooltip of the line that counts the user's apps (DescribePack).
        static string PackDetails(ThemeEntry theme)
        {
            if (theme == null || theme.IsDefault) return null;
            int added = (theme.Icons ?? new ThemeIcon[0]).Count(icon => ArtCraftApps.IsCustom(icon.Application)), own = theme.IconCount - added, others = added + (theme.BeyondIcons == null ? 0 : theme.BeyondIcons.Count);
            if (own == 0 && others == 0) return null;
            Func<int, string> icons = count => count + (count == 1 ? " icon" : " icons");
            return "The pack has " + (own == 0 ? "" : icons(own) + " for ArtCraft's apps") + (own == 0 || others == 0 ? "" : " and ") + (others == 0 ? "" : (own == 0 ? icons(others) : others.ToString(CultureInfo.InvariantCulture)) + " for other apps") + ".";
        }
        // The line under the file type list.
        static string FilePackDetails(ThemeEntry theme)
        {
            if (theme == null) return "Original file icons from your installed apps.";
            FileArtwork artwork = ProjectFormat.Artwork(theme);
            int count = artwork.Expanded().Count;
            // What a pack has for other types than BetterIcon's list has is said when it has nothing for those.
            string[] unlisted = artwork.Unlisted.Where(art => art.Value != null).Select(art => art.Key).ToArray();
            string[] own = unlisted.Where(app => !ArtCraftApps.IsCustom(app)).Select(AppNames.Display).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
            int others = unlisted.Length - own.Length + (theme.BeyondFileIcons == null ? 0 : theme.BeyondFileIcons.Count);
            if (count == 0 && own.Length > 0) return "Icons for other " + AppNames.Join(own) + " files";
            if (count == 0 && others > 0) return "Icons for files of " + others + (others == 1 ? " other app" : " other apps");
            return count == 1 ? "An icon for 1 file type" : "Icons for " + count + " file types";
        }
        // loadingFiles says which grid the caller draws next from the download: the file type grid (true) or the app pack
        // grid (false). Left out, the caller draws everything again.
        async Task DownloadTheme(ThemeEntry theme, bool? loadingFiles = null)
        {
            await PackSweepEnded();
            bool repair = theme.CanRepair, update = theme.UpdateAvailable || repair;
            var reply = await worker.Run(new WorkerRequest { Action = "DownloadPack", Theme = theme.Id }, false);
            if (reply.DownloadedIcons == null || reply.DownloadedFileIcons == null) throw new IOException("Incomplete downloaded icon pack.");
            theme.Icons = reply.DownloadedIcons;
            theme.IconCount = theme.Icons.Length; theme.FileIcons = reply.DownloadedFileIcons;
            theme.AppFileIcons = reply.DownloadedAppFileIcons ?? new Dictionary<string, string>();
            // The download, an update or not, now answers as the catalog does.
            theme.UnlistedFileIconApps = reply.DownloadedUnlistedFileIconApps ?? new string[0];
            // Art for apps that are not added here has its files now too: a copy of the pack takes them along.
            theme.BeyondIcons = reply.DownloadedBeyondIcons ?? new Dictionary<string, string>();
            theme.BeyondFileIcons = reply.DownloadedBeyondFileIcons ?? new Dictionary<string, string>();
            theme.LeftOut = reply.DownloadedLeftOut ?? new LeftOutItem[0];
            theme.NeedsDownload = false; theme.UpdateAvailable = false; theme.Downloaded = true;
            // Every file now has its published checksum. An item that still can't be drawn was published that way.
            theme.Repaired = true; PackArtworkChanged();
            themes.RefreshLabels(); fileThemes.RefreshLabels(); BuildTrayMenu();
            // An update or a repair replaces the copy the pack was drawn from. What else shows this pack is drawn again from the new
            // copy, before a larger icon size reads a file that is gone: the Launcher when this is the applied pack, and
            // the other list's grid when the pack is chosen there too.
            if (!update || loadingFiles == null || IsDisposed || Disposing) return;
            ThemeEntry applied = AppliedTheme();
            if (applied != null && applied.Id == theme.Id) RenderApps();
            if (loadingFiles.Value) { if (SelectedTheme == theme && renderedThemeId == theme.Id) RenderPack(); }
            else if (SelectedFileTheme == theme && renderedFileThemeId == theme.Id) RenderFilePack();
        }
        // Choosing a pack previews it in Manage Icons. The Launcher changes when it is applied.
        async Task LoadSelectedPack()
        {
            ThemeEntry selected = SelectedTheme;
            if (selected == null || catalog == null) return;
            string previous = renderedThemeId ?? preferences.Theme;
            AppEntry[] installed = catalog.Apps.ToArray();
            int size = preferences.IconSize;
            PreparedArtwork prepared = null;
            bool loading = false;
            string failure = null;
            try {
                // A pack seen before is still in the thumbnail cache. It appears at once, without the loading state.
                if (!selected.HasDownload && !selected.CanRepair) prepared = PrepareFromCache(() => PackRequests(selected, installed), size);
                if (prepared == null) {
                    loading = true; loadingTheme = selected; SetBusy(true, PackActivity(selected));
                    // Show feedback immediately, then keep file I/O and decoding off the
                    // window thread so painting and the progress animation can continue.
                    await Task.Yield();
                    prepared = await PrepareChosen(selected, false, () => PackRequests(selected, installed), size, text => failure = text);
                    if (prepared == null) return;
                }
                packPreview.BeginUpdate();
                try {
                    Display(packPreview, packArtwork, packSources, prepared);
                    NotePreview(packPreview, selected, false);
                    // Browsing app packs leaves the Launcher and the file type preview as they are.
                    ResizeForNewArtwork(true, false); UpdatePackButtons();
                    renderedThemeId = selected.Id;
                }
                finally { packPreview.EndUpdate(); }
                // Choosing a pack replaces an earlier choice that was still waiting to be downloaded.
                wantedThemeId = null;
                SavePreferences(); BuildTrayMenu();
                // What the list and the preview don't show: an update that could not be fetched, items left out of the pack with
                // their cause, and the offer of WebP support when that would fix it.
                status.Text = NotUpdatedText(failure, selected, false) ?? NothingHereText(selected, false) ?? "";
                KeepWebPDismissals(); UpdateWebPOffer();
            }
            catch (Exception error) {
                if (!IsDisposed && !Disposing) {
                    fillingThemes = true;
                    try { themes.SelectedItem = catalog.Themes.FirstOrDefault(theme => theme.Id == previous); }
                    finally { fillingThemes = false; }
                    ShowLoading(false, null); Report(error);
                }
            }
            finally {
                if (prepared != null) prepared.Dispose();
                if (loading) {
                    loadingTheme = null;
                    if (!IsDisposed && !Disposing) SetBusy(false, null);
                }
            }
        }
        // After an upgrade from a build that carried every pack, the chosen packs are still saved but are no
        // longer on the computer. Download them once, so the app opens as it was left. A failure is not
        // reported in a dialog: the choices stay saved, and the next start or pack refresh tries again.
        async Task RestoreChosenPacks()
        {
            // Only from apps and packs that have been read: kept ones may name a pack that has since been downloaded.
            if (busy || catalog == null || catalogUnconfirmed || IsDisposed || Disposing) return;
            var wanted = new List<ThemeEntry>();
            ThemeEntry app = wantedThemeId == null ? null : catalog.Themes.FirstOrDefault(theme => theme.Id == wantedThemeId && theme.NeedsDownload);
            if (app != null) wanted.Add(app);
            string fileId = preferences.FileTheme;
            ThemeEntry file = fileId == null ? null : fileThemes.Items.OfType<ThemeEntry>().FirstOrDefault(theme => theme.Id == fileId && theme.NeedsDownload);
            if (file != null && !wanted.Contains(file)) wanted.Add(file);
            if (wanted.Count == 0) return;
            bool failed = false;
            SetBusy(true, PackActivity(wanted[0]));
            try {
                foreach (ThemeEntry pack in wanted) {
                    status.Text = PackActivity(pack); ShowLoading(true, status.Text);
                    try { await DownloadTheme(pack); }
                    catch (Exception) { failed = true; }
                    if (IsDisposed || Disposing) return;
                }
                ReloadPacks(wantedThemeId, fileId);
                status.Text = failed ? "Couldn't download your chosen icon pack. BetterIcon will try again the next time it starts."
                    : LeftOutStatus() ?? "";
            }
            finally {
                if (!IsDisposed && !Disposing) SetBusy(false, null);
            }
        }
        // Once per start, some time after the packs are read: the worker removes the copies of downloaded packs that an
        // update left on disk before BetterIcon removed them itself. That runs in the worker's own process. It is not asked
        // for while a pack loads or downloads, an Apply runs or the packs are read: the timer then asks again.
        System.Windows.Forms.Timer packSweepTimer;
        int packSweeps;
        void StartPackSweep()
        {
            if (packSweepTimer != null || packSweeps > 0 || IsDisposed || Disposing) return;
            // Fixture suites see no background work unless they ask for it.
            if (fixtureSettings != null && !fixtureSettings.PackSweepDelay.HasValue) return;
            packSweepTimer = new System.Windows.Forms.Timer { Interval = Math.Max(1, fixtureSettings == null ? 30000 : fixtureSettings.PackSweepDelay.Value) };
            packSweepTimer.Tick += async delegate { await SweepPacks(); };
            packSweepTimer.Start();
        }
        async Task SweepPacks()
        {
            if (packSweepTimer == null || busy || setupDownloading || IsDisposed || Disposing) return;
            // Once: the timer ends before the worker is asked, whatever its answer.
            packSweepTimer.Stop(); packSweepTimer.Dispose(); packSweepTimer = null;
            packSweeps++;
            // Artwork of personal packs that were removed or edited, also by an earlier version.
            RemoveUnusedArtwork();
            try {
                Task<WorkerReply> asked = worker.Run(new WorkerRequest { Action = "RemoveSupersededPacks" }, false);
                packSweep = asked;
                WorkerReply reply;
                try { reply = await asked; } finally { packSweep = null; }
                if (IsDisposed || Disposing || reply.RemovedPackCopies == 0 || stateDirectory == null) return;
                // The Launcher may show artwork recorded at an Apply that was in a copy now removed. It is drawn again from
                // the pack as it is now, before a larger icon size reads a file that is gone.
                string downloads = Path.Combine(stateDirectory, "downloads") + Path.DirectorySeparatorChar;
                if (appSources.Any(source => !String.IsNullOrEmpty(source.Path) && source.Path.StartsWith(downloads, StringComparison.OrdinalIgnoreCase) && !File.Exists(source.Path))) RenderApps();
            }
            // A failure changes nothing for the user: every pack stays as it was, and the next start asks again.
            catch (Exception error) { System.Diagnostics.Trace.WriteLine("BetterIcon pack sweep: " + error.Message); }
        }
        // The removal's request to the worker, while that worker runs.
        Task packSweep;
        // A download asks its worker only once the removal's worker has ended. That worker goes by the copies it finds
        // when it starts: a download beside it would make its new copy look like one more earlier copy. The worker also
        // never removes the copy a pack's receipt names, which covers another BetterIcon process.
        async Task PackSweepEnded()
        {
            Task running = packSweep;
            if (running == null) return;
            try { await running; } catch (Exception error) { System.Diagnostics.Trace.WriteLine("BetterIcon pack sweep: " + error.Message); }
        }
        object FilePackRow(string id)
        {
            object row = id == null ? null : fileThemes.Items.OfType<ThemeEntry>().FirstOrDefault(theme => theme.Id == id);
            return row ?? (fileThemes.Items.Count == 0 ? null : fileThemes.Items[0]);
        }
        void SelectFilePack()
        {
            if (fillingFileThemes) return;
            if (busy) {
                fillingFileThemes = true;
                try { fileThemes.SelectedItem = loadingFileTheme ?? FilePackRow(renderedFileThemeId); }
                finally { fillingFileThemes = false; }
                return;
            }
            packLoadTask = LoadSelectedFilePack();
        }
        async Task LoadSelectedFilePack()
        {
            if (catalog == null) return;
            ThemeEntry selected = SelectedFileTheme;
            string previous = renderedFileThemeId;
            int size = preferences.IconSize;
            PreparedArtwork prepared = null;
            bool loading = false;
            string failure = null;
            try {
                // A pack seen before is still in the thumbnail cache. It appears at once, without the loading state.
                if (selected == null || (!selected.HasDownload && !selected.CanRepair)) prepared = PrepareFromCache(() => FileRequests(selected), size);
                if (prepared == null) {
                    loading = true; loadingFileTheme = fileThemes.SelectedItem; SetBusy(true, PackActivity(selected));
                    await Task.Yield();
                    prepared = await PrepareChosen(selected, true, () => FileRequests(selected), size, text => failure = text);
                    if (prepared == null) return;
                }
                DisplayFilePack(selected, prepared);
                renderedFileThemeId = selected == null ? null : selected.Id;
                preferences.FileTheme = renderedFileThemeId;
                SavePreferences();
                status.Text = NotUpdatedText(failure, selected, true) ?? NothingHereText(selected, true) ?? "";
                KeepWebPDismissals(); UpdateWebPOffer();
            }
            catch (Exception error) {
                if (!IsDisposed && !Disposing) {
                    fillingFileThemes = true;
                    try { fileThemes.SelectedItem = FilePackRow(previous); }
                    finally { fillingFileThemes = false; }
                    ShowLoading(false, null); Report(error);
                }
            }
            finally {
                if (prepared != null) prepared.Dispose();
                if (loading) {
                    loadingFileTheme = null;
                    if (!IsDisposed && !Disposing) SetBusy(false, null);
                }
            }
        }
    }
}
