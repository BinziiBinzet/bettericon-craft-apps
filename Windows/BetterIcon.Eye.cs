// Hidden apps in the Launcher. The eye beside the Settings gear shows them faintly at their places among the others, and tucks
// them away again. It changes only the view: hiding an app, and showing it again for good, is chosen in the app's right-click
// menu.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace BetterIcon.Tray
{
    // What a tile stands for: the shortcuts of one app, name and program, the one it opens first, or a developer build.
    public sealed class TileSource
    {
        public readonly AppEntry[] Shortcuts;
        // The names of its shortcuts (LauncherForm.EntryKey), its own first.
        public readonly string[] Names;
        // What the app is hidden and ordered by: its name, or where another tile has that too the name and its shortcut's path.
        public string Key { get; private set; }
        // Everything the settings may know it by, its key first: another tile may have had its name when they were saved, or
        // it may have opened another of its shortcuts.
        public string[] Keys { get; private set; }
        // Where its program is, when another tile has its name.
        public string Place;
        // The name the user gave it in the Launcher, or null, and the one it shows.
        public string Given;
        public string Title { get { return Given ?? Shortcuts[0].Name; } }
        // Where it is, as far as its name doesn't say it: one the user gave tells it from the others by itself.
        public string Where { get { return Given == null ? Place : null; } }
        public TileSource(AppEntry[] shortcuts) { Shortcuts = shortcuts; Names = shortcuts.Select(LauncherForm.EntryKey).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(); TellApart(false); }
        // No file name has the character between the two.
        static string Exact(AppEntry entry) { return LauncherForm.EntryKey(entry) + "|" + (entry.Shortcut ?? entry.Target); }
        public void TellApart(bool shared)
        {
            Key = shared ? Exact(Shortcuts[0]) : Names[0];
            Keys = new[] { Key }.Concat(Shortcuts.Select(Exact)).Concat(Names).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        public bool Opens(AppEntry entry) { return Shortcuts.Any(one => String.Equals(Exact(one), Exact(entry), StringComparison.OrdinalIgnoreCase)); }
        // Whether what is saved hides it: the path of one of its shortcuts, or its name. Where its shortcuts have several names
        // all of them count: 1.41 had a tile for each, and the user may have hidden one as the other's double.
        public bool HiddenBy(HashSet<string> hidden) { return Shortcuts.Select(Exact).Any(hidden.Contains) || Names.All(hidden.Contains); }
    }

    // One app in the Launcher's grid.
    public sealed class LauncherTile : ListViewItem
    {
        public AppEntry Entry { get; private set; }
        public TileSource Source { get; private set; }
        // What the app is hidden and ordered by.
        public string Key { get { return Source.Key; } }
        // Hidden from the Launcher: in the grid only while the eye is open, and drawn faintly there.
        public bool Hidden;
        public LauncherTile(AppEntry entry, int artwork, TileSource source) : base(source.Title, artwork) { Take(entry, source); }
        // The same app as it was read again.
        public void Take(AppEntry entry, TileSource source) { Entry = entry; Tag = entry; Source = source; }
    }

    // The button: a closed lid at rest, and an open eye on a tile in the theme's accent color while hidden apps are shown. To the
    // keyboard and to assistive technology it is a button that stays pressed.
    public sealed class EyeToggle : CheckBox
    {
        bool hot, pressed; int picture = 32;
        // How large the eye is drawn, as the picture of the gear beside it.
        public int PictureSize { get { return picture; } set { if (picture == value) return; picture = value; Invalidate(); } }
        public EyeToggle()
        {
            Appearance = Appearance.Button; AutoCheck = false; AutoSize = false; Text = ""; UseMnemonic = false;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = pressed = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pressed = false; Invalidate(); }
        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); if (!Enabled) hot = pressed = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            AppearancePalette p = AppAppearance.PaletteOf(this);
            bool plain = p == null || p.HighContrast, on = Checked;
            Graphics canvas = e.Graphics;
            using (Brush back = new SolidBrush(BackColor)) canvas.FillRectangle(back, ClientRectangle);
            // At rest like the gear: no tile, and the gear's own under the pointer.
            Color tile = plain ? (on ? SystemColors.Highlight : hot ? SystemColors.Control : BackColor)
                : on ? (pressed ? p.AccentPressed : hot ? p.AccentHover : p.Accent) : pressed ? p.Pressed : hot ? p.Selection : BackColor;
            Color glyph = plain ? (!Enabled ? SystemColors.GrayText : on ? SystemColors.HighlightText : hot ? SystemColors.ControlText : ForeColor)
                : on ? p.AccentText : Enabled ? p.Text : AppAppearance.Mix(p.Muted, BackColor, 0.5);
            if (!Enabled && on && !plain) { tile = AppAppearance.Mix(p.Accent, BackColor, 0.55); glyph = AppAppearance.Mix(p.AccentText, tile, 0.5); }
            GraphicsState saved = canvas.Save();
            try {
                canvas.SmoothingMode = SmoothingMode.AntiAlias;
                float round = Math.Min(Width, Height) * 0.18F;
                if (tile.ToArgb() != BackColor.ToArgb()) {
                    if (on) using (GraphicsPath shape = ScrollSkin.Rounded(new RectangleF(0.5F, 0.5F, Width - 1.5F, Height - 1.5F), round)) using (Brush brush = new SolidBrush(tile)) canvas.FillPath(brush, shape);
                    else { canvas.SmoothingMode = SmoothingMode.None; using (Brush brush = new SolidBrush(tile)) canvas.FillRectangle(brush, ClientRectangle); canvas.SmoothingMode = SmoothingMode.AntiAlias; }
                }
                using (Bitmap eye = Glyph(on, glyph, picture)) canvas.DrawImageUnscaled(eye, (Width - eye.Width) / 2, (Height - eye.Height) / 2);
                if (Focused && ShowFocusCues)
                    using (GraphicsPath ring = ScrollSkin.Rounded(new RectangleF(2.5F, 2.5F, Width - 5.5F, Height - 5.5F), round)) using (Pen pen = new Pen(glyph)) canvas.DrawPath(pen, ring);
            }
            finally { canvas.Restore(saved); }
        }
        // Drawn as the gear is: one color, on a grid of 32 by 32, at any size. The closed lid hangs a little low, with three lashes.
        public static Bitmap Glyph(bool open, Color color, int size)
        {
            Bitmap image = new Bitmap(size, size);
            using (Graphics canvas = Graphics.FromImage(image)) using (Pen pen = new Pen(color, 2.5F) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) {
                canvas.Clear(Color.Transparent); canvas.SmoothingMode = SmoothingMode.AntiAlias; canvas.PixelOffsetMode = PixelOffsetMode.HighQuality;
                canvas.ScaleTransform(size / 32F, size / 32F);
                if (open) {
                    using (GraphicsPath lids = new GraphicsPath()) {
                        lids.AddBezier(3.2F, 16F, 8.2F, 8.2F, 12.2F, 7.2F, 16F, 7.2F); lids.AddBezier(16F, 7.2F, 19.8F, 7.2F, 23.8F, 8.2F, 28.8F, 16F);
                        lids.AddBezier(28.8F, 16F, 23.8F, 23.8F, 19.8F, 24.8F, 16F, 24.8F); lids.AddBezier(16F, 24.8F, 12.2F, 24.8F, 8.2F, 23.8F, 3.2F, 16F);
                        lids.CloseFigure(); canvas.DrawPath(pen, lids);
                    }
                    // The pupil, with the light in it.
                    using (GraphicsPath pupil = new GraphicsPath(FillMode.Alternate)) using (Brush brush = new SolidBrush(color)) {
                        pupil.AddEllipse(11.2F, 11.2F, 9.6F, 9.6F); pupil.AddEllipse(16.6F, 12.9F, 2.6F, 2.6F);
                        canvas.FillPath(brush, pupil);
                    }
                }
                else {
                    PointF[] lid = { new PointF(3F, 12.2F), new PointF(9.4F, 21.2F), new PointF(22.6F, 21.2F), new PointF(29F, 12.2F) };
                    canvas.DrawBezier(pen, lid[0], lid[1], lid[2], lid[3]);
                    foreach (float at in new[] { 0.21F, 0.5F, 0.79F }) {
                        // A point of the lid, and the way down from it, square to the lid.
                        float back = 1 - at;
                        float x = back * back * back * lid[0].X + 3 * back * back * at * lid[1].X + 3 * back * at * at * lid[2].X + at * at * at * lid[3].X;
                        float y = back * back * back * lid[0].Y + 3 * back * back * at * lid[1].Y + 3 * back * at * at * lid[2].Y + at * at * at * lid[3].Y;
                        float dx = 3 * back * back * (lid[1].X - lid[0].X) + 6 * back * at * (lid[2].X - lid[1].X) + 3 * at * at * (lid[3].X - lid[2].X);
                        float dy = 3 * back * back * (lid[1].Y - lid[0].Y) + 6 * back * at * (lid[2].Y - lid[1].Y) + 3 * at * at * (lid[3].Y - lid[2].Y);
                        float length = (float)Math.Sqrt(dx * dx + dy * dy), reach = 5.6F;
                        canvas.DrawLine(pen, x, y, x - dy / length * reach, y + dx / length * reach);
                    }
                }
            }
            return image;
        }
    }

    public sealed partial class LauncherForm
    {
        public static class LauncherTexts
        {
            public const string Hide = "Hide from Launcher", HideTip = "Take this app off the Launcher and the tray menu's launch list. The eye beside Settings still shows it.";
            public const string Show = "Show in Launcher", ShowTip = "Put this app back in the Launcher and the tray menu's launch list.";
            public const string Hidden = "{0} is hidden from the Launcher. The eye beside Settings still shows it.", Shown = "{0} is back in the Launcher.";
            public const string Ordered = "The Launcher keeps your order. Settings resets it.", OrderReset = "The Launcher's apps are back in their usual order.";
            public const string NotSaved = " This could not be saved.";
            public const string ShortcutTip = "Change the keyboard shortcut that opens the Launcher.";
            // The eye, and the tiles it shows.
            public const string Eye = "Show hidden apps", EyeOpen = "Hide hidden apps again", EyeNone = "No hidden apps";
            public const string HiddenTile = "Click to open. Hidden from the Launcher: right-click and choose Show in Launcher.", HiddenName = ", hidden", AllHidden = "All apps are hidden. Click the eye beside Settings to see them.", TrayHidden = "All apps are hidden";
        }
        readonly EyeToggle launcherEye = new EyeToggle();
        // The eye is open. It opens only for as long as the window is, and is not saved.
        bool revealHidden;
        // What the icon menu's Hide or Show would do, as it was when the menu opened.
        bool menuShows;

        void BuildEye()
        {
            launcherEye.Name = "LauncherEyeButton"; launcherEye.AccessibleName = LauncherTexts.Eye;
            launcherEye.Click += delegate(object sender, EventArgs e) {
                ToggleHiddenApps();
                // After a click the keys are the grid's, as before it. The keyboard stays where it is.
                if (e is MouseEventArgs) apps.Focus();
            };
            // A disabled button gets no pointer, and so no tooltip of its own: the foot shows it in its place.
            launcherFooter.MouseMove += delegate(object sender, MouseEventArgs e) {
                string tip = !launcherEye.Enabled && !busy && launcherEye.Bounds.Contains(e.Location) ? LauncherTexts.EyeNone : null;
                if (appearanceTips.GetToolTip(launcherFooter) != (tip ?? "")) appearanceTips.SetToolTip(launcherFooter, tip);
            };
            UpdateEye();
        }
        // The eye follows the hidden apps that are installed. Without one it is closed, and there is nothing to open it for.
        void UpdateEye()
        {
            bool any = appTiles.Any(tile => tile.Hidden);
            if (!any) revealHidden = false;
            launcherEye.Checked = revealHidden; launcherEye.Enabled = any && !busy;
            string tip = !any ? LauncherTexts.EyeNone : revealHidden ? LauncherTexts.EyeOpen : LauncherTexts.Eye;
            launcherEye.AccessibleDescription = tip; appearanceTips.SetToolTip(launcherEye, tip);
        }
        // The view only: nothing is saved, and the tray menu and the artwork stay as they are.
        void ToggleHiddenApps()
        {
            if (busy || !launcherEye.Enabled) return;
            ForgetResult(false);
            revealHidden = !revealHidden;
            UpdateEye(); FilterApps(true);
            // The grid stays where it is, unless not one of the hidden apps would be seen there.
            LauncherTile[] faint = revealHidden ? apps.Items.Cast<LauncherTile>().Where(tile => tile.Hidden).ToArray() : new LauncherTile[0];
            if (faint.Length > 0 && !faint.Any(tile => apps.ClientRectangle.Contains(tile.GetBounds(ItemBoundsPortion.Icon)))) faint[0].EnsureVisible();
        }

        // The tiles as they were last put together, by every shortcut they stand for.
        readonly Dictionary<AppEntry, TileSource> tileSources = new Dictionary<AppEntry, TileSource>();
        // Every entry's tile, in the entries' order. Those whose name another has are told apart by their paths.
        void KnowTiles(AppEntry[] entries, AppEntry[][] shortcuts)
        {
            Dictionary<AppEntry, AppEntry[]> groups = new Dictionary<AppEntry, AppEntry[]>();
            foreach (AppEntry[] group in shortcuts) groups[group[0]] = group;
            TileSource[] all = entries.Select(entry => new TileSource(groups.ContainsKey(entry) ? groups[entry] : new[] { entry })).ToArray();
            HashSet<string> once = new HashSet<string>(StringComparer.OrdinalIgnoreCase), twice = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in all.SelectMany(tile => tile.Names)) if (!once.Add(name)) twice.Add(name);
            tileSources.Clear();
            foreach (TileSource tile in all) {
                if (tile.Names.Any(twice.Contains)) tile.TellApart(true);
                foreach (AppEntry shortcut in tile.Shortcuts) tileSources[shortcut] = tile;
            }
            foreach (TileSource[] same in all.GroupBy(tile => tile.Names[0], StringComparer.OrdinalIgnoreCase).Select(group => group.ToArray()).Where(group => group.Length > 1)) {
                string[] places = LaunchEntries.Places(same.Select(tile => tile.Shortcuts[0].Target).ToArray(), same.Select(tile => tile.Shortcuts[0].Shortcut ?? tile.Shortcuts[0].Target).ToArray());
                for (int i = 0; i < same.Length; i++) same[i].Place = places[i];
            }
            Dictionary<string, string> given = GivenNames();
            foreach (TileSource tile in all) { string key = tile.Keys.FirstOrDefault(given.ContainsKey); if (key != null) tile.Given = given[key]; }
        }
        TileSource TileOf(AppEntry entry)
        {
            TileSource tile;
            if (tileSources.TryGetValue(entry, out tile)) return tile;
            // One of an earlier reading.
            return tileSources.Values.FirstOrDefault(known => known.Opens(entry)) ?? new TileSource(new[] { entry });
        }
        // What a choice for one tile is saved under, as hiding it: its name, or its name and path while another tile has the name.
        internal string TileKey(AppEntry entry) { return TileOf(entry).Key; }
        HashSet<string> HiddenKeys() { return new HashSet<string>((preferences.HiddenApps ?? new string[0]).Where(key => key != null), StringComparer.OrdinalIgnoreCase); }
        bool IsHiddenApp(AppEntry entry) { return TileOf(entry).HiddenBy(HiddenKeys()); }
        // Each tile's state and what it says about itself.
        void MarkHiddenTiles()
        {
            HashSet<string> hidden = HiddenKeys();
            string open = preferences.SwitchToOpen ? SwitchTexts.TileTip : "Click to open.";
            foreach (LauncherTile tile in appTiles) {
                AppEntry entry = tile.Entry;
                tile.Hidden = tile.Source.HiddenBy(hidden);
                tile.ToolTipText = tile.Text + (tile.Source.Given == null ? "" : " (" + entry.Name + ")") + Environment.NewLine + (entry.DeveloperBuild ? "Developer build " + entry.Version : entry.Shortcut) + Environment.NewLine +
                    (tile.Hidden ? LauncherTexts.HiddenTile : entry.DeveloperBuild ? Tips.DevTile : Tips.AppTile).Replace("Click to open.", open);
            }
        }
        // After the hidden apps changed: their tiles fade, leave or come back where they are. No artwork is read again.
        void HiddenAppsChanged(string result)
        {
            MarkHiddenTiles(); UpdateEye(); FilterApps(true);
            SaveLauncherChoice(result);
        }
        void HideApp(AppEntry entry)
        {
            if (busy || entry == null || catalog == null) return;
            TileSource source = TileOf(entry);
            // Where there is an order of the user's own, it names every hidden app: this one keeps the place it has now.
            if ((preferences.AppOrder ?? new string[0]).Length > 0) preferences.AppOrder = PlaceShown(OrderOfTiles().Concat(appTiles.Select(tile => tile.Key)), new string[0]);
            // By its name, that is by all the names its shortcuts have, or by its own key.
            preferences.HiddenApps = (preferences.HiddenApps ?? new string[0]).Concat(source.Key == source.Names[0] ? source.Names : new[] { source.Key }).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            HiddenAppsChanged(String.Format(LauncherTexts.Hidden, TitleOf(source)));
        }
        // For good, from the app's right-click menu: the eye never comes here.
        void ShowHiddenApps(string key)
        {
            if (busy || key == null) return;
            string[] hidden = preferences.HiddenApps ?? new string[0];
            LauncherTile[] shown = appTiles.Where(tile => String.Equals(tile.Key, key, StringComparison.OrdinalIgnoreCase)).ToArray();
            Func<string, bool> goes = name => String.Equals(name, key, StringComparison.OrdinalIgnoreCase) || shown.Any(tile => tile.Source.Keys.Contains(name, StringComparer.OrdinalIgnoreCase));
            string[] gone = hidden.Where(goes).ToArray();
            if (gone.Length == 0) return;
            // Another app of that name was hidden by it as well, and stays hidden, by its own key.
            string[] others = shown.Length == 0 ? new string[0] : appTiles.Except(shown).Where(tile => tile.Hidden && tile.Source.Keys.Any(name => gone.Contains(name, StringComparer.OrdinalIgnoreCase))).Select(tile => tile.Key).ToArray();
            preferences.HiddenApps = hidden.Where(name => !goes(name)).Concat(others).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            HiddenAppsChanged(String.Format(LauncherTexts.Shown, shown.Length == 0 ? EntryTitle(key) : TitleOf(shown[0].Source)));
        }
        // The icon menu's last item, for the app it was opened on.
        void DescribeHiding(AppEntry target, bool offered)
        {
            menuShows = offered && target != null && IsHiddenApp(target);
            hideApp.Text = menuShows ? LauncherTexts.Show : LauncherTexts.Hide;
            hideApp.ToolTipText = menuShows ? LauncherTexts.ShowTip : LauncherTexts.HideTip;
            Image old = hideApp.Image;
            hideApp.Image = menuShows && appearancePalette != null ? EyeToggle.Glyph(true, appearancePalette.Text, 16) : null;
            if (old != null) old.Dispose();
        }
        // The menu may have been open for a while. What it says is done only where it still holds: the app is there, and is still
        // hidden, or still shown.
        void HideOrShowTarget()
        {
            AppEntry target = iconMenuTarget;
            if (busy || target == null) return;
            string key = TileKey(target);
            LauncherTile tile = appTiles.FirstOrDefault(item => String.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase));
            if (tile == null || tile.Hidden != menuShows) return;
            if (menuShows) ShowHiddenApps(key); else HideApp(tile.Entry);
        }

        // moved goes in front of the tile that is at index before among those shown, or to the end.
        void ReorderApps(ListViewItem moved, int before)
        {
            LauncherTile tile = moved as LauncherTile;
            if (busy || filterText.Length > 0 || revealHidden || tile == null || !appTiles.Contains(tile)) return;
            ListViewItem anchor = before >= 0 && before < apps.Items.Count ? apps.Items[before] : null;
            if (anchor == moved) return;
            List<LauncherTile> shown = appTiles.Where(item => !item.Hidden).ToList();
            int from = shown.IndexOf(tile);
            shown.RemoveAt(from);
            int to = anchor == null ? shown.Count : shown.IndexOf((LauncherTile)anchor);
            shown.Insert(to, tile);
            if (to == from) return;
            // Tiles with one key share one place, and go together to where this one was let go.
            preferences.AppOrder = PlaceShown(OrderOfTiles().Concat(appTiles.Select(item => item.Key)),
                shown.Where(item => item == tile || !String.Equals(item.Key, tile.Key, StringComparison.OrdinalIgnoreCase)).Select(item => item.Key));
            List<LauncherTile> ordered = InOrder(appTiles, item => item.Source);
            appTiles.Clear(); appTiles.AddRange(ordered);
            // The tiles change places with the artwork they have.
            FilterApps(true);
            SaveLauncherChoice(LauncherTexts.Ordered);
        }
        // The whole order, after the apps that are shown changed places among themselves. An app that is hidden, or not installed at
        // the moment, keeps its own place: with B hidden in A B C D, moving D in front of A gives D B A C.
        public static string[] PlaceShown(IEnumerable<string> whole, IEnumerable<string> shown)
        {
            Queue<string> next = new Queue<string>(shown.Distinct(StringComparer.OrdinalIgnoreCase));
            HashSet<string> places = new HashSet<string>(next, StringComparer.OrdinalIgnoreCase);
            return whole.Where(key => key != null).Distinct(StringComparer.OrdinalIgnoreCase).Select(key => places.Contains(key) ? next.Dequeue() : key).ToArray();
        }
        // An order saved by 1.36 or earlier leaves out the apps that were hidden at the time. Each gets its place here, after the
        // app that usually comes before it, or the eye would show them all at the end. It is saved along with the next choice.
        void PlaceHiddenInOrder(AppEntry[] usual)
        {
            List<string> order = (preferences.AppOrder ?? new string[0]).Where(key => key != null).ToList();
            if (order.Count == 0) return;
            HashSet<string> named = new HashSet<string>(order, StringComparer.OrdinalIgnoreCase), hidden = HiddenKeys();
            string before = null; int count = order.Count;
            foreach (TileSource tile in usual.Select(TileOf)) {
                string key = tile.Keys.FirstOrDefault(named.Contains);
                if (key == null && tile.HiddenBy(hidden)) { named.Add(key = tile.Key); order.Insert(order.FindIndex(name => String.Equals(name, before, StringComparison.OrdinalIgnoreCase)) + 1, key); }
                before = key ?? before;
            }
            if (order.Count != count) preferences.AppOrder = order.ToArray();
        }
        // The user's order with each tile there under its key of now. Saved while no other app had its name, or while one did,
        // it names the tile otherwise.
        string[] OrderOfTiles()
        {
            string[] order = (preferences.AppOrder ?? new string[0]).Where(key => key != null).ToArray();
            HashSet<string> saved = new HashSet<string>(order, StringComparer.OrdinalIgnoreCase), known = new HashSet<string>(appTiles.SelectMany(tile => tile.Source.Keys), StringComparer.OrdinalIgnoreCase);
            ILookup<string, string> now = appTiles.ToLookup(tile => tile.Source.Keys.FirstOrDefault(saved.Contains) ?? "", tile => tile.Key, StringComparer.OrdinalIgnoreCase);
            return order.SelectMany(key => known.Contains(key) ? now[key] : new[] { key }).ToArray();
        }
        // In the user's order. An app it does not name, such as one installed since, follows those it names, in its usual place
        // among such.
        List<T> InOrder<T>(IEnumerable<T> all, Func<T, TileSource> tile)
        {
            Dictionary<string, int> place = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in preferences.AppOrder ?? new string[0]) if (name != null && !place.ContainsKey(name)) place[name] = place.Count;
            Func<T, int> at = item => { string key = tile(item).Keys.FirstOrDefault(place.ContainsKey); return key == null ? Int32.MaxValue : place[key]; };
            return all.Select((item, index) => new { Item = item, Index = index }).OrderBy(one => at(one.Item)).ThenBy(one => one.Index).Select(one => one.Item).ToList();
        }
    }
}
