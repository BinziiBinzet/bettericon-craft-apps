// Hidden apps in the Launcher. The eye beside the Settings gear shows them faintly at their places among the others, and tucks
// them away again. It changes only the view: hiding an app, and showing it again for good, is chosen in the app's right-click
// menu or in Settings.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace BetterIcon.Tray
{
    // One app in the Launcher's grid.
    public sealed class LauncherTile : ListViewItem
    {
        public readonly AppEntry Entry;
        // What the app is hidden and ordered by.
        public readonly string Key;
        // Hidden from the Launcher: in the grid only while the eye is open, and drawn faintly there.
        public bool Hidden;
        public LauncherTile(AppEntry entry, int artwork) : base(entry.Name, artwork) { Entry = entry; Tag = entry; Key = LauncherForm.EntryKey(entry); }
    }

    // The button: a closed lid at rest, and an open eye on a tile in the theme's accent color while hidden apps are shown. To the
    // keyboard and to assistive technology it is a button that stays pressed.
    public sealed class EyeToggle : CheckBox
    {
        bool hot, pressed;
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
                // As large as the gear's: 32 in a button of 44.
                using (Bitmap eye = Glyph(on, glyph, 32)) canvas.DrawImageUnscaled(eye, (Width - eye.Width) / 2, (Height - eye.Height) / 2);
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
            public const string ShownAll = "Every app is back in the Launcher.", Ordered = "The Launcher keeps your order. Settings resets it.", OrderReset = "The Launcher's apps are back in their usual order.";
            public const string NotSaved = " This could not be saved.";
            public const string ShortcutTip = "Change the keyboard shortcut that opens the launcher.";
            // The eye, and the tiles it shows.
            public const string Eye = "Show hidden apps", EyeOpen = "Hide hidden apps again", EyeNone = "No hidden apps";
            public const string HiddenTile = "Hidden. Right-click and choose Show in Launcher.", HiddenName = ", hidden", AllHidden = "All apps are hidden. Click the eye beside Settings to see them.", TrayHidden = "All apps are hidden";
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
            revealHidden = !revealHidden;
            UpdateEye(); FilterApps(true);
            // The grid stays where it is, unless not one of the hidden apps would be seen there.
            LauncherTile[] faint = revealHidden ? apps.Items.Cast<LauncherTile>().Where(tile => tile.Hidden).ToArray() : new LauncherTile[0];
            if (faint.Length > 0 && !faint.Any(tile => apps.ClientRectangle.Contains(tile.GetBounds(ItemBoundsPortion.Icon)))) faint[0].EnsureVisible();
        }

        HashSet<string> HiddenKeys() { return new HashSet<string>((preferences.HiddenApps ?? new string[0]).Where(key => key != null), StringComparer.OrdinalIgnoreCase); }
        bool IsHiddenApp(AppEntry entry) { return HiddenKeys().Contains(EntryKey(entry)); }
        // Each tile's state and what it says about itself.
        void MarkHiddenTiles()
        {
            HashSet<string> hidden = HiddenKeys();
            foreach (LauncherTile tile in appTiles) {
                AppEntry entry = tile.Entry;
                tile.Hidden = hidden.Contains(tile.Key);
                tile.ToolTipText = entry.Name + Environment.NewLine + (entry.DeveloperBuild ? "Developer build " + entry.Version : entry.Shortcut) + Environment.NewLine +
                    (tile.Hidden ? LauncherTexts.HiddenTile : entry.DeveloperBuild ? Tips.DevTile : Tips.AppTile);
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
            string key = EntryKey(entry);
            // Where there is an order of the user's own, it names every hidden app: this one keeps the place it has now.
            if ((preferences.AppOrder ?? new string[0]).Length > 0) preferences.AppOrder = PlaceShown(preferences.AppOrder.Concat(appTiles.Select(tile => tile.Key)), new string[0]);
            preferences.HiddenApps = (preferences.HiddenApps ?? new string[0]).Concat(new[] { key }).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            HiddenAppsChanged(String.Format(LauncherTexts.Hidden, EntryTitle(key)));
        }
        // For good. key null shows every hidden app, which is Settings' Show all: the eye never comes here.
        void ShowHiddenApps(string key)
        {
            if (busy) return;
            string[] hidden = preferences.HiddenApps ?? new string[0];
            preferences.HiddenApps = key == null ? new string[0] : hidden.Where(name => !String.Equals(name, key, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (preferences.HiddenApps.Length == hidden.Length) return;
            HiddenAppsChanged(key == null ? LauncherTexts.ShownAll : String.Format(LauncherTexts.Shown, EntryTitle(key)));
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
            string key = EntryKey(target);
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
            // Apps with one name share one place, and go together to where this one was let go.
            preferences.AppOrder = PlaceShown((preferences.AppOrder ?? new string[0]).Concat(appTiles.Select(item => item.Key)),
                shown.Where(item => item == tile || !String.Equals(item.Key, tile.Key, StringComparison.OrdinalIgnoreCase)).Select(item => item.Key));
            List<LauncherTile> ordered = InOrder(appTiles, item => item.Key);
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
            foreach (string key in usual.Select(entry => EntryKey(entry))) {
                if (hidden.Contains(key) && named.Add(key)) order.Insert(order.FindIndex(name => String.Equals(name, before, StringComparison.OrdinalIgnoreCase)) + 1, key);
                if (named.Contains(key)) before = key;
            }
            if (order.Count != count) preferences.AppOrder = order.ToArray();
        }
        // In the user's order. An app it does not name, such as one installed since, follows those it names, in its usual place
        // among such.
        List<T> InOrder<T>(IEnumerable<T> all, Func<T, string> key)
        {
            Dictionary<string, int> place = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in preferences.AppOrder ?? new string[0]) if (name != null && !place.ContainsKey(name)) place[name] = place.Count;
            int known;
            return all.Select((item, index) => new { Item = item, Index = index }).OrderBy(one => place.TryGetValue(key(one.Item), out known) ? known : Int32.MaxValue)
                .ThenBy(one => one.Index).Select(one => one.Item).ToList();
        }
    }
}
