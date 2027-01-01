using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace BetterIcon.Tray
{
    public sealed class PackEditor : Form
    {
        readonly TextBox packName = new TextBox();
        readonly TextBox packAuthor = new TextBox();
        readonly DataGridView grid = new DataGridView();
        readonly TextBox find = new TextBox();
        readonly CheckBox assigned = new CheckBox();
        readonly Label none = new Label();
        readonly Dictionary<string, string> files = new Dictionary<string, string>();
        readonly HashSet<string> lost = new HashSet<string>(), cleared = new HashSet<string>();
        public ThemeEntry Saved { get; private set; }
        // Why the last save failed, or null.
        public Exception LastError { get; private set; }
        // otherApps: the names of apps on this PC that are not added, by the key a pack names each by.
        public PackEditor(PackLibrary library, ThemeEntry basis, bool edit, IDictionary<string, string> otherApps = null)
        {
            Text = edit ? "Edit icon pack" : "Create icon pack"; Font = new Font("Segoe UI", 10F);
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(730, 600); MinimumSize = new Size(660, 480); MinimizeBox = MaximizeBox = false;
            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1, RowCount = 7 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 43)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 45)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            FlowLayoutPanel nameRow = new FlowLayoutPanel { Dock = DockStyle.Fill };
            nameRow.Controls.Add(new Label { Text = "Pack name", AutoSize = true, Margin = new Padding(0, 6, 12, 0) });
            packName.Width = 450; packName.MaxLength = 64; packName.AccessibleName = "Pack name";
            packName.Text = edit ? basis.Name : PackLibrary.CopyName(basis); nameRow.Controls.Add(packName);
            layout.Controls.Add(nameRow, 0, 0);
            FlowLayoutPanel authorRow = new FlowLayoutPanel { Dock = DockStyle.Fill };
            authorRow.Controls.Add(new Label { Text = "Author", Width = 79, Margin = new Padding(0, 6, 12, 0) });
            packAuthor.Width = 450; packAuthor.MaxLength = 64; packAuthor.AccessibleName = "Pack author"; packAuthor.Text = basis == null ? "" : basis.Author;
            authorRow.Controls.Add(packAuthor); layout.Controls.Add(authorRow, 0, 1);
            Label note = new Label { Text = "Choose artwork for apps and for the file types they open. You can apply each separately in Manage Icons.", Dock = DockStyle.Fill };
            layout.Controls.Add(note, 0, 2);
            TableLayoutPanel findRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 1, Margin = new Padding(3, 0, 3, 6) };
            findRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); findRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); findRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            findRow.Controls.Add(new Label { Text = "Find an app or file type", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 12, 0) }, 0, 0);
            find.Name = "PackEditorFind"; find.AccessibleName = "Find an app or file type"; find.Anchor = AnchorStyles.Left | AnchorStyles.Right; find.Margin = Padding.Empty;
            assigned.Name = "PackEditorAssigned"; assigned.Text = "Assigned only"; assigned.AutoSize = true; assigned.Anchor = AnchorStyles.Left; assigned.Margin = new Padding(18, 0, 0, 0);
            findRow.Controls.Add(find, 1, 0); findRow.Controls.Add(assigned, 2, 0); layout.Controls.Add(findRow, 0, 3);
            grid.Dock = DockStyle.Fill; grid.AllowUserToAddRows = grid.AllowUserToDeleteRows = grid.AllowUserToResizeRows = false; grid.RowHeadersVisible = false; grid.AutoGenerateColumns = false; grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect; grid.MultiSelect = false;
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "App", HeaderText = "App or file type", Width = 250, ReadOnly = true });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Artwork", HeaderText = "Artwork", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, ReadOnly = true });
            grid.Columns.Add(new DataGridViewButtonColumn { Name = "Choose", HeaderText = "", Text = "Choose...", UseColumnTextForButtonValue = true, Width = 90 });
            grid.Columns.Add(new DataGridViewButtonColumn { Name = "Clear", HeaderText = "", Text = "Clear", UseColumnTextForButtonValue = true, Width = 65 });
            if (basis != null) foreach (ThemeIcon icon in basis.Icons) files[icon.Application] = String.IsNullOrEmpty(icon.PreviewPath) ? icon.Path : icon.PreviewPath;
            // A personal pack keeps one entry for each format, so every icon can be replaced on its own.
            if (basis != null) foreach (var icon in ProjectFormat.Artwork(basis).Expanded()) files[icon.Key] = icon.Value;
            // Art for the file types outside BetterIcon's list, where the pack has it.
            if (basis != null) foreach (var icon in ProjectFormat.Artwork(basis).Unlisted.Where(icon => icon.Value != null)) files[PackLibrary.UnlistedKey(icon.Key)] = icon.Value;
            // Art for apps beyond ArtCraft's that are not added on this PC has no row while it is there. It goes into the saved pack
            // as it is, so a copy of a pack keeps it for whoever has those apps.
            if (basis != null && !basis.IsDefault) {
                foreach (var art in (basis.BeyondIcons ?? new Dictionary<string, string>()).Where(art => !String.IsNullOrEmpty(art.Value) && File.Exists(art.Value))) files[art.Key] = art.Value;
                foreach (var art in (basis.BeyondFileIcons ?? new Dictionary<string, string>()).Where(art => !String.IsNullOrEmpty(art.Value) && File.Exists(art.Value))) files[PackLibrary.UnlistedKey(art.Key)] = art.Value;
            }
            // A personal pack's image that is gone or damaged is to be chosen again. Its item stays in the pack until it is, or until
            // its row is cleared. Each row is tagged with its item's key.
            if (basis != null && basis.Managed) lost.UnionWith(basis.Lost);
            string[] damaged = basis == null || basis.Managed ? new string[0] : basis.Lost;
            Func<string, string> artwork = key => files.ContainsKey(key) ? Path.GetFileName(files[key]) : lost.Contains(key) ? "Missing or damaged" : damaged.Contains(key) ? "Can't be used in " + basis.PackTitle : "Not assigned";
            foreach (string app in PackLibrary.Applications.OrderBy(AppNames.Display)) grid.Rows[grid.Rows.Add(AppNames.Display(app), artwork(app))].Tag = app;
            foreach (var type in ProjectFormat.All) {
                int row = grid.Rows.Add(type.Label + " (" + AppNames.Display(type.Application) + ")", artwork(type.Key));
                grid.Rows[row].Tag = type.Key;
                grid.Rows[row].Cells[0].ToolTipText = String.Join(", ", type.Extensions);
            }
            // An app the user added has no file types in BetterIcon's list: one row draws every file type it opens.
            foreach (string app in PackLibrary.Applications.Where(app => ArtCraftApps.IsCustom(app) || files.ContainsKey(PackLibrary.UnlistedKey(app)) || lost.Contains(PackLibrary.UnlistedKey(app))).OrderBy(AppNames.Display)) {
                bool added = ArtCraftApps.IsCustom(app);
                int row = grid.Rows.Add((added ? "" : "Other ") + AppNames.Display(app) + " files", artwork(PackLibrary.UnlistedKey(app)));
                grid.Rows[row].Tag = PackLibrary.UnlistedKey(app);
                grid.Rows[row].Cells[0].ToolTipText = added ? "The file types " + AppNames.Display(app) + " opens" : "File types outside BetterIcon's list that " + AppNames.Display(app) + " opens";
            }
            // Lost art for an app that is not added here: a pack is exported whole, so the image is chosen again or cleared.
            foreach (LeftOutItem item in (basis == null || !basis.Managed || basis.LeftOut == null ? new LeftOutItem[0] : basis.LeftOut).Where(item => item.OtherApp != null)) {
                string app = item.IsFile ? item.OtherApp.Substring(PackLibrary.UnlistedKey("").Length) : item.OtherApp, name;
                if (otherApps == null || !otherApps.TryGetValue(app, out name)) name = app;
                int row = grid.Rows.Add(name + (item.IsFile ? " files" : ""), artwork(item.OtherApp));
                grid.Rows[row].Tag = item.OtherApp;
                grid.Rows[row].Cells[0].ToolTipText = name + " isn't one of your apps in BetterIcon. The pack keeps its artwork for whoever has it.";
            }
            grid.CellContentClick += delegate(object sender, DataGridViewCellEventArgs e) {
                if (e.RowIndex < 0) return;
                string item = (string)grid.Rows[e.RowIndex].Tag;
                if (e.ColumnIndex == 2) using (OpenFileDialog picker = new OpenFileDialog { Title = "Icon for " + (item.StartsWith(".", StringComparison.Ordinal) ? item : ((string)grid.Rows[e.RowIndex].Cells[0].Value).Replace("Other ", "other ")), Filter = "Icon artwork (*.svg;*.png;*.ico;*.webp)|*.svg;*.png;*.ico;*.webp", CheckFileExists = true }) {
                    if (picker.ShowDialog(this) == DialogResult.OK) { files[item] = picker.FileName; grid.Rows[e.RowIndex].Cells[1].Value = Path.GetFileName(picker.FileName); }
                }
                if (e.ColumnIndex == 3) { files.Remove(item); lost.Remove(item); cleared.Add(item); grid.Rows[e.RowIndex].Cells[1].Value = "Not assigned"; }
            };
            none.Name = "PackEditorNone"; none.Dock = DockStyle.Fill; none.TextAlign = ContentAlignment.MiddleCenter; none.Tag = "SecondaryText"; none.Visible = false;
            Panel rows = new Panel { Dock = DockStyle.Fill }; rows.Controls.Add(grid); rows.Controls.Add(none); layout.Controls.Add(rows, 0, 4);
            find.TextChanged += delegate { Narrow(); }; assigned.CheckedChanged += delegate { Narrow(); };
            // Enter saves the pack from the fields above, and Escape leaves. In here Enter goes to the first row that fits, and
            // Escape first takes back what was typed.
            find.PreviewKeyDown += (sender, e) => { if (e.KeyCode == Keys.Enter || (e.KeyCode == Keys.Escape && find.TextLength > 0)) e.IsInputKey = true; };
            find.KeyDown += (sender, e) => {
                if (e.KeyCode == Keys.Escape && find.TextLength > 0) find.Text = "";
                else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Down) {
                    DataGridViewRow first = grid.Rows.Cast<DataGridViewRow>().FirstOrDefault(row => row.Visible);
                    if (first != null) { grid.CurrentCell = first.Cells[2]; grid.Focus(); }
                }
                else return;
                e.Handled = e.SuppressKeyPress = true;
            };
            Label error = new Label { Dock = DockStyle.Fill, ForeColor = Color.Firebrick, Tag = "ErrorText" }; layout.Controls.Add(error, 0, 5);
            // The note and a message get the height their lines take, which the display's scaling makes more.
            float noteHeight = layout.RowStyles[2].Height, errorHeight = layout.RowStyles[5].Height;
            Action fit = delegate {
                int width = layout.ClientSize.Width - layout.Padding.Horizontal - note.Margin.Horizontal;
                if (width <= 0) return;
                layout.RowStyles[2].Height = Math.Max(noteHeight, note.GetPreferredSize(new Size(width, 0)).Height + 6);
                layout.RowStyles[5].Height = Math.Max(errorHeight, error.GetPreferredSize(new Size(width, 0)).Height + 6);
            };
            layout.SizeChanged += delegate { fit(); }; error.TextChanged += delegate { fit(); }; Load += delegate { fit(); };
            FlowLayoutPanel buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            Button cancel = new Button { Text = "Cancel", Width = 100, Height = 32, DialogResult = DialogResult.Cancel };
            Button save = new Button { Text = "Save pack", Width = 120, Height = 32, Tag = "PrimaryAction" };
            save.Click += async delegate {
                // The keys go back to the field they were in when the pack can't be saved, and to the name after a click on Save.
                Control held = ActiveControl == null || ActiveControl == save ? packName : ActiveControl;
                save.Enabled = cancel.Enabled = grid.Enabled = find.Enabled = assigned.Enabled = packName.Enabled = packAuthor.Enabled = ControlBox = false;
                try {
                    string name = packName.Text, author = packAuthor.Text; Dictionary<string, string> chosen = new Dictionary<string, string>(files); string[] missing = lost.ToArray(), gone = cleared.ToArray();
                    Saved = await Task.Run(() => library.Save(name, chosen, edit ? basis.LibraryId : null, author, missing, gone)); DialogResult = DialogResult.OK; Close();
                }
                catch (Exception failure) { LastError = failure; error.Text = failure.Message; }
                finally {
                    save.Enabled = cancel.Enabled = grid.Enabled = find.Enabled = assigned.Enabled = packName.Enabled = packAuthor.Enabled = ControlBox = true;
                    if (DialogResult != DialogResult.OK && held.CanFocus) held.Focus();
                }
            };
            buttons.Controls.Add(cancel); buttons.Controls.Add(save); layout.Controls.Add(buttons, 0, 6);
            ToolTip tips = new ToolTip(); Disposed += delegate { tips.Dispose(); };
            tips.SetToolTip(packName, "The name your pack has in the lists.");
            tips.SetToolTip(packAuthor, "Who made the pack. The lists and the preview say it.");
            tips.SetToolTip(find, "Type part of an app's name or a file extension to see only those rows. The down arrow goes to the first one.");
            tips.SetToolTip(assigned, "Show only the apps and file types that have artwork in this pack.");
            tips.SetToolTip(grid, "Click Choose... to pick an SVG, PNG, ICO or WebP image for an app or file type, or Clear to leave it out so it keeps its original icon.");
            tips.SetToolTip(cancel, "Close without saving.");
            tips.SetToolTip(save, "Save the pack. It doesn't change any icons until you apply it.");
            Controls.Add(layout); AcceptButton = save; CancelButton = cancel;
        }
        // The rows that don't fit are only out of sight: what they hold stays in the pack.
        void Narrow()
        {
            string wanted = find.Text.Trim(); bool any = false;
            grid.CurrentCell = null;
            foreach (DataGridViewRow row in grid.Rows) {
                string key = (string)row.Tag;
                bool fits = ((string)row.Cells[0].Value).IndexOf(wanted, StringComparison.CurrentCultureIgnoreCase) >= 0 || String.Equals(key, wanted, StringComparison.OrdinalIgnoreCase);
                row.Visible = fits && (!assigned.Checked || files.ContainsKey(key) || lost.Contains(key)); any |= row.Visible;
            }
            none.Text = assigned.Checked && wanted.Length == 0 ? "Nothing has artwork yet." : "No app or file type fits.";
            grid.Visible = any; none.Visible = !any;
        }
    }

    // OwnerDrawFixed customizes only the headers; the native tab control still
    // paints a light page frame. Paint its chrome while retaining its native
    // pages, selection, keyboard navigation, hit testing and accessibility.
    public sealed class ThemedTabControl : TabControl
    {
        public ThemedTabControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (Brush brush = new SolidBrush(SelectedTab == null ? BackColor : SelectedTab.BackColor))
                e.Graphics.FillRectangle(brush, ClientRectangle);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            for (int index = 0; index < TabCount; index++) {
                Rectangle bounds = GetTabRect(index);
                if (!e.ClipRectangle.IntersectsWith(bounds)) continue;
                DrawItemState state = index == SelectedIndex ? DrawItemState.Selected : DrawItemState.None;
                if (Focused && ShowFocusCues && index == SelectedIndex) state |= DrawItemState.Focus;
                if (!Enabled) state |= DrawItemState.Disabled;
                OnDrawItem(new DrawItemEventArgs(e.Graphics, Font, bounds, index, state));
            }
        }
        protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    }

    // Consume editing commands before the popup's Escape/navigation handling. The number reads as text until the pointer or
    // the keyboard is on it, and is a field then. High contrast keeps Windows' own border.
    public sealed class IconSizeTextBox : TextBox
    {
        bool hot;
        public event Action CommitRequested;
        // Answers whether something was typed that it took back. Otherwise Escape is the window's.
        public event Func<bool> CancelRequested;
        internal bool ReadsAsText { get { return !hot && !Focused; } }
        internal void ShowField()
        {
            AppearancePalette palette = AppAppearance.PaletteOf(this);
            if (palette == null || Parent == null) return;
            BackColor = ReadsAsText ? Parent.BackColor : palette.Input;
            Invalidate();
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; ShowField(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; ShowField(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); ShowField(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); ShowField(); }
        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (keyData == Keys.Enter) { if (CommitRequested != null) CommitRequested(); return true; }
            if (keyData == Keys.Escape && CancelRequested != null && CancelRequested()) return true;
            return base.ProcessCmdKey(ref message, keyData);
        }
    }

    public sealed partial class LauncherForm
    {
        // The Settings page's switches for developer builds: whether the Launcher shows them, and the pill on their tiles.
        internal const string DevBuildsItem = "Show developer builds in the Launcher";
        internal const string DevTagItem = "Show dev tag on developer builds";
        // What each control and menu item does, shown when the pointer rests on it.
        internal static class Tips
        {
            public const string LauncherTab = "Your apps. Click one to open it, or type any part of its name and press Enter.";
            public const string ManageTab = "Choose icon packs for your apps and files, apply them, or put the original icons back.";
            // The second line of a list's tooltip. The first one is the pack it shows, whose name may not fit in the list.
            public const string AppPack = "The icons your apps get from Apply icons. Click to choose another pack; hover a name to see sample icons.";
            public const string FilePack = "The icons your files get from Apply file icons. Click to choose another pack; hover a name to see sample icons.";
            public const string ListHint = "Click a pack or press Enter to load it. Packs marked Download are downloaded then.", Fresh = "New or updated packs are in the list.";
            public const string PackMenu = "More for this pack: edit, copy, export or remove it, or put the original icons back. Also new packs and importing.";
            public const string ClearLocal = "Delete the pack's downloaded files from this PC. It stays in the list and downloads again when you choose it.";
            public const string RemoveFromList = "Delete the pack's downloaded files and take it off the list. Show again in Settings brings it back.";
            public const string Names = "Show the names under the icons, in the Launcher and here.";
            public const string Size = "How large the app icons are in the Launcher. Ctrl and the mouse wheel over the icons change it too.";
            public const string SizeValue = "Click to type an exact icon size in pixels.";
            public const string Reset = "Set the Launcher icons back to 48 pixels.";
            public const string Apply = "Give your apps the chosen pack's icons. BetterIcon says what changes and asks first.";
            public const string ApplyDefaults = "Put every app's original icon back. BetterIcon says what changes and asks first.";
            public const string ApplyFiles = "Give your files the chosen file type pack's icons. BetterIcon says what changes and asks first.";
            public const string RestoreOriginalFiles = "Put your files' original icons back. BetterIcon says what changes and asks first.";
            public const string AppTile = "Click to open. Right-click to change its icon, restore its own, rename it or hide it. Drag it to another place.";
            public const string PreviewTile = "Right-click to edit this app's icon in the pack or restore its own.";
            // An icon the user picks for one app. From a Launcher tile it goes onto the app at once, from the pack preview it waits
            // for Apply icons. Each says so, and in which pack it is kept.
            public const string ChangeIcon = "Change icon now...", EditIcon = "Edit icon in pack...";
            public const string ChangeIconTitle = "Change {0} icon now (saved in {1})", EditIconTitle = "Edit {0} icon in {1}";
            public const string ChangeIconTip = "Pick an image of your own for this app. Its icon changes at once.", EditIconTip = "Change this app's icon in the pack you are looking at. Your app keeps its icon until you apply the pack.";
            public const string DevTile = "Click to open. A developer build shows the applied pack's icon for its app. Right-click to rename or hide it, or drag it to another place.";
            public const string RemovePack = "Take the pack off the list. Icons you applied stay.";
            public static readonly Dictionary<string, string> Menu = new Dictionary<string, string>(StringComparer.Ordinal) {
                { "Open BetterIcon", "Open the BetterIcon window." },
                { "Open an app", "Open one of your apps." },
                { "Manage Icons...", "Open the Manage Icons tab." },
                { SettingsTexts.MenuItem, "Open BetterIcon's settings: " + SettingsTexts.LinkTip },
                { "Exit BetterIcon", "Close BetterIcon. Applied icons stay, but they are not put back after app updates until BetterIcon runs again." },
                { "From ZIP...", "Add a pack from a ZIP file." },
                { "From folder...", "Add a pack from a folder of artwork." },
                { "Customize...", "Make your own copy of this pack, then change any of its icons." },
                { "Edit pack...", "Change the name, author or artwork of this pack you made." },
                { "Export ZIP...", "Save this pack you made as a ZIP file to share or keep." },
                { "Restore app defaults...", "Put your apps' original icons back. You see what changes first." },
                { "Restore file icons...", RestoreOriginalFiles },
                { "Remove pack...", "For a downloaded pack you choose: clear only its local copy, or also take it off the list. A pack you made is deleted. Icons you applied stay." },
                { "New pack...", "Make your own icon pack from your own artwork." },
                { "Import...", "Add an icon pack from a ZIP file or a folder of artwork." },
                { "Match app theme", "Use the dark or light BetterIcon icon to match the window's appearance." },
            };
        }
        // Gives every item of a menu and its submenus the tooltip that says what it does, unless it has its own.
        static void ExplainMenu(ToolStrip strip)
        {
            if (strip == null) return;
            strip.ShowItemToolTips = true;
            foreach (ToolStripItem item in strip.Items) {
                string tip;
                if (String.IsNullOrEmpty(item.ToolTipText) && item.Text != null && Tips.Menu.TryGetValue(item.Text, out tip)) item.ToolTipText = tip;
                ToolStripMenuItem parent = item as ToolStripMenuItem;
                if (parent != null && parent.HasDropDownItems) ExplainMenu(parent.DropDown);
            }
        }
        void ExplainControls()
        {
            pages.ShowToolTips = true;
            launcherPage.ToolTipText = Tips.LauncherTab; settingsPage.ToolTipText = Tips.ManageTab;
            appearanceTips.SetToolTip(appMore, Tips.PackMenu); appearanceTips.SetToolTip(fileMore, Tips.PackMenu);
            appearanceTips.SetToolTip(showAppNames, Tips.Names);
            appearanceTips.SetToolTip(iconSizeSlider, Tips.Size); appearanceTips.SetToolTip(iconSizeValue, Tips.SizeValue);
            appearanceTips.SetToolTip(resetIconSize, Tips.Reset);
            DescribeLists(); ExplainActionButtons();
        }
        // Apply's tooltips follow their captions, which change with the chosen packs.
        void ExplainActionButtons()
        {
            appearanceTips.SetToolTip(apply, apply.Text.StartsWith("Restore", StringComparison.Ordinal) ? Tips.ApplyDefaults : Tips.Apply);
            appearanceTips.SetToolTip(applyFiles, applyFiles.Text.StartsWith("Restore", StringComparison.Ordinal) ? Tips.RestoreOriginalFiles : Tips.ApplyFiles);
        }
        readonly TabControl pages = new ThemedTabControl();
        readonly TabPage launcherPage = new TabPage("Launcher"), settingsPage = new TabPage("Manage Icons");
        readonly IconGridView packPreview = new IconGridView(), filePreview = new IconGridView();
        readonly List<Bitmap> packArtwork = new List<Bitmap>(), fileArtwork = new List<Bitmap>();
        readonly List<ArtworkSource> packSources = new List<ArtworkSource>(), fileSources = new List<ArtworkSource>();
        readonly Panel settingsScroll = new Panel();
        readonly TableLayoutPanel settingsContent = new TableLayoutPanel(), previews = new TableLayoutPanel();
        // The menu at the end of each pack list, which a right-click on the list opens as well.
        readonly ContextMenuStrip packMenu = new ContextMenuStrip();
        readonly Button appMore = new Button(), fileMore = new Button();
        // The button whose menu it is now, and the one a click closed it at: the same click does not open it again.
        Button packMenuButton, packMenuClosed;
        readonly Label packDetails = new Label(), filePackDetails = new Label();
        readonly Button applyFiles = new Button();
        readonly TrackBar iconSizeSlider = new ThemedTrackBar();
        readonly TextBox iconSizeValue = new IconSizeTextBox();
        readonly Button resetIconSize = new Button();
        readonly CheckBox showAppNames = new CheckBox();
        readonly TableLayoutPanel displayRow = SettingsTable(2), sizingRow = SettingsTable(5), applyRow = SettingsTable(3);
        readonly LinkLabel appVersion = new LinkLabel();
        static readonly string programVersion = typeof(LauncherForm).Assembly.GetName().Version.ToString(3);
        readonly string fullVersion = "Better Icon for ArtCraft version " + programVersion;
        bool arrangingManageIcons;
        int iconWheelDelta;
        PackLibrary library;
        ThemeEntry[] bundledThemes = new ThemeEntry[0];
        bool fillingThemes, fillingFileThemes;
        const string OriginalFileIcons = "Original file icons";
        bool sliderAlignmentQueued;
        [StructLayout(LayoutKind.Sequential)] struct TrackbarRect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll", EntryPoint = "SendMessageW")] static extern IntPtr SendTrackbarRect(IntPtr window, int message, IntPtr wParam, ref TrackbarRect rect);
        // The thumb isn't in the middle of the trackbar, and its size follows the DPI. Once the row is laid out, the slider is
        // placed from its own thumb, around whose middle the channel is drawn, so that both are on the middle of the row's text
        // at any DPI, not only at the one a fixed margin suits.
        void QueueSliderAlignment()
        {
            if (sliderAlignmentQueued || !IsHandleCreated || IsDisposed || Disposing) return;
            sliderAlignmentQueued = true;
            BeginInvoke(new Action(delegate { sliderAlignmentQueued = false; AlignIconSizeSlider(); }));
        }
        void AlignIconSizeSlider()
        {
            Control row = iconSizeSlider.Parent;
            if (row == null || !iconSizeSlider.IsHandleCreated || IsDisposed || Disposing) return;
            TrackbarRect thumb = new TrackbarRect();
            SendTrackbarRect(iconSizeSlider.Handle, 0x0419, IntPtr.Zero, ref thumb); // TBM_GETTHUMBRECT
            if (thumb.Bottom <= thumb.Top) return;
            // The middles of the label, the number and its unit, and Reset, as the row lays them out.
            double[] middles = row.Controls.Cast<Control>().Where(peer => peer != iconSizeSlider && peer.Visible).Select(peer => peer.Top + peer.Height / 2.0).ToArray();
            if (middles.Length == 0) return;
            double inside = (thumb.Top + thumb.Bottom) / 2.0;
            int top = Math.Max(0, (int)Math.Round(middles.Average() - inside, MidpointRounding.AwayFromZero));
            if (iconSizeSlider.Margin.Top != top || iconSizeSlider.Margin.Bottom != 0) iconSizeSlider.Margin = new Padding(iconSizeSlider.Margin.Left, top, iconSizeSlider.Margin.Right, 0);
        }

        void DrawPageTab(object sender, DrawItemEventArgs e)
        {
            bool selected = pages.SelectedIndex == e.Index;
            AppearancePalette palette = appearancePalette ?? AppAppearance.Resolve(preferences.AppearanceMode, style: preferences.AppIconStyle);
            Color background = selected ? palette.Surface : palette.InactiveTab, foreground = selected ? palette.Text : palette.Muted;
            if (SystemInformation.HighContrast) { background = selected ? SystemColors.Highlight : SystemColors.Control; foreground = selected ? SystemColors.HighlightText : SystemColors.ControlText; }
            // Round the two outer corners; keep the shared center divider straight.
            // Top-only rounding can exceed half the tab's height.
            Rectangle bounds = e.Bounds;
            float radius = Math.Min(32f, Math.Min(bounds.Height, bounds.Width / 2f));
            float leftRadius = e.Index == 0 ? radius : 0, rightRadius = e.Index == pages.TabCount - 1 ? radius : 0;
            using (GraphicsPath shape = new GraphicsPath()) using (Brush brush = new SolidBrush(background)) {
                shape.AddLine(bounds.Left, bounds.Bottom, bounds.Left, bounds.Top + leftRadius);
                if (leftRadius > 0) shape.AddArc(bounds.Left, bounds.Top, leftRadius * 2, leftRadius * 2, 180, 90);
                shape.AddLine(bounds.Left + leftRadius, bounds.Top, bounds.Right - rightRadius, bounds.Top);
                if (rightRadius > 0) shape.AddArc(bounds.Right - rightRadius * 2, bounds.Top, rightRadius * 2, rightRadius * 2, 270, 90);
                shape.AddLine(bounds.Right, bounds.Top + rightRadius, bounds.Right, bounds.Bottom);
                shape.CloseFigure();
                GraphicsState state = e.Graphics.Save();
                try { e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; e.Graphics.FillPath(brush, shape); }
                finally { e.Graphics.Restore(state); }
            }
            using (Font font = new Font(Font, selected ? FontStyle.Bold : FontStyle.Regular))
                TextRenderer.DrawText(e.Graphics, pages.TabPages[e.Index].Text, font, e.Bounds, foreground, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (selected && (e.State & DrawItemState.Focus) != 0) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(e.Bounds, -5, -5), foreground, background);
        }
        [DllImport("user32.dll", EntryPoint = "SendMessage")] static extern IntPtr SendTabMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr window, IntPtr rectangle, IntPtr region, uint flags);
        // The header size the tab control was last told, or empty when its window is new.
        Size tabHeaderSize;
        // True while ApplyPageBounds holds the tabs' painting.
        bool pagesHeld;
        // TabControl.ItemSize makes the control take a new header size by resizing the whole control twice, and the
        // tab is laid out again each time. The headers keep their height here, so the control only needs the width.
        void SizeTabs()
        {
            Size size = new Size(Math.Max(80, (pages.ClientSize.Width - 10) / 2), 38);
            if (!pages.IsHandleCreated) { if (pages.ItemSize != size) pages.ItemSize = size; return; }
            if (tabHeaderSize == size) return;
            tabHeaderSize = size;
            // The native control answers a new header size by painting itself and everything in it at once. With its
            // painting held it is painted once, with the rest, when the window next paints.
            bool hold = pages.Visible && !pagesHeld;
            if (hold) SendTabMessage(pages.Handle, 0x000B, IntPtr.Zero, IntPtr.Zero); // WM_SETREDRAW
            try { SendTabMessage(pages.Handle, 0x1329, IntPtr.Zero, new IntPtr((size.Height << 16) | size.Width)); } // TCM_SETITEMSIZE
            finally { if (hold) SendTabMessage(pages.Handle, 0x000B, new IntPtr(1), IntPtr.Zero); }
            pages.Invalidate(true);
        }
        // Shortly after BetterIcon's window first shows on the Launcher Manage Icons gets ready, a step at a time: its grids are drawn
        // if they waited, and its controls get their windows and their places at the size the tab will have. The first
        // switch to the tab then takes as long as every later one. The timer stops with the window, and goes on as it shows again.
        readonly System.Windows.Forms.Timer manageReady = new System.Windows.Forms.Timer { Interval = 150 };
        bool manageIsReady;
        void PrepareManageIcons()
        {
            Task decoded = null;
            manageReady.Tick += delegate {
                if (busy) return;
                if (decoded == null) decoded = DecodeWaiting();
                if (!decoded.IsCompleted) return;
                if (GridsWait) { DrawWaiting(true); return; }
                manageReady.Stop(); manageIsReady = true;
                if (settingsPage.Visible || pages.SelectedTab != launcherPage || WindowState != FormWindowState.Normal) return;
                CreateWindows(settingsPage);
                if (settingsPage.Controls.Count != 1) return;
                Point topCenter = new Point(Left + Width / 2, Top);
                Size window = PopupPlacement.AtTabDivider(PreferredPageSize(false), PreferredPageSize(true), topCenter, Screen.FromPoint(topCenter).WorkingArea).Size;
                // A tab keeps the tab control's own size, so its one child is given the size it will fill.
                Size tab = new Size(launcherPage.Width + window.Width - Width, launcherPage.Height + window.Height - Height);
                Rectangle inside = new Rectangle(settingsPage.Padding.Left, settingsPage.Padding.Top, tab.Width - settingsPage.Padding.Horizontal, tab.Height - settingsPage.Padding.Vertical);
                if (inside.Width < 1 || inside.Height < 1) return;
                settingsPage.SuspendLayout();
                try { settingsPage.Controls[0].Bounds = inside; }
                finally { settingsPage.ResumeLayout(false); }
                arrangedAt[settingsPage] = tab;
            };
            VisibleChanged += delegate { manageReady.Enabled = Visible && !manageIsReady; };
        }
        static void CreateWindows(Control control)
        {
            IntPtr created = control.Handle;
            foreach (Control child in control.Controls) CreateWindows(child);
        }

        // The slider's thumb is held with the mouse.
        bool SliderHeld { get { return iconSizeSlider.Capture && Control.MouseButtons != MouseButtons.None; } }
        // True while the slider's thumb is held and the grids show the artwork they had, larger artwork still unread.
        bool iconSizeDragged;
        int iconSizeBeforeDrag;
        // The size from before the change that is being made in the size row: Escape goes back to it. The change lasts until
        // something other than the row is used. 0 while there is none.
        int iconSizeBefore;
        void ChangeIconSize()
        {
            int previous = preferences.IconSize;
            preferences.IconSize = iconSizeSlider.Value;
            SyncIconSizeValue();
            // While the thumb is dragged the grids follow at once with the artwork they have. Larger artwork is read, and
            // the size saved, when it is let go.
            bool dragging = SliderHeld;
            if (dragging && !iconSizeDragged) iconSizeBeforeDrag = previous;
            if (iconSizeBefore == 0 && (dragging || iconSizeSlider.Parent.ContainsFocus)) iconSizeBefore = previous;
            if (!ResizeSeenIcons(previous, dragging)) return;
            // Show the new size now. A turning wheel or a dragged thumb keeps sending messages, and a paint waits behind them.
            apps.Update(); packPreview.Update(); filePreview.Update();
            iconSizeDragged = dragging;
            iconSizeKept.Stop(); if (!dragging) iconSizeKept.Start();
        }
        void FinishIconSizeDrag()
        {
            if (!iconSizeDragged || IsDisposed || Disposing) return;
            iconSizeDragged = false;
            if (ResizeSeenIcons(iconSizeBeforeDrag, false)) SaveIconSize();
            OfferReset();
        }
        // Reset is there only while the icons have another size than the default. It comes and goes once the slider is let go,
        // which would otherwise change its length under the pointer.
        void OfferReset()
        {
            if (SliderHeld) return;
            bool offer = iconSizeSlider.Value != Preferences.DefaultIconSize;
            // The keys stay in the size row, so that Escape still takes Reset back.
            if (!offer && KeysAt() == resetIconSize) iconSizeSlider.Focus();
            resetIconSize.Visible = offer;
        }
        // Escape while a size is being chosen goes back to the one from before. False when nothing has changed: Escape then
        // does what it does otherwise.
        bool GiveUpIconSize()
        {
            bool held = SliderHeld;
            if (!held && (iconSizeBefore == 0 || !CanChangeIconSize)) return false;
            // A drag goes back to where it began. What a change before it began with is left to the next Escape.
            int began = !held ? iconSizeBefore : iconSizeDragged ? iconSizeBeforeDrag : iconSizeSlider.Value, before = Math.Max(iconSizeSlider.Minimum, Math.Min(iconSizeSlider.Maximum, began));
            if (before != iconSizeSlider.Value) {
                // First, or the drag would save its size as it ends.
                iconSizeDragged = false; iconSizeSlider.Capture = false;
                iconSizeSlider.Value = before;
            }
            else if (held) { FinishIconSizeDrag(); iconSizeSlider.Capture = false; }
            else { iconSizeBefore = 0; return false; }
            // The way back is no change of its own. The button that is still held moves nothing any more.
            if (!held || began == iconSizeBefore) iconSizeBefore = 0;
            return true;
        }
        // The icons of the tab that is seen take a new size at once, and those of the other tab as it opens (ReadyPage).
        bool ResizeSeenIcons(int previous, bool keepArtwork) { return ResizeIcons(pages.SelectedTab, previous, keepArtwork); }
        bool ResizeIcons(TabPage page, int previous, bool keepArtwork)
        {
            try {
                if (page == launcherPage) ResizeAppIcons(keepArtwork); else { ResizePackIcons(keepArtwork); ResizeFileIcons(keepArtwork); }
                return true;
            }
            catch (Exception error) {
                if (!(error is OutOfMemoryException) && !(error is System.Runtime.InteropServices.ExternalException)) throw;
                previous = Math.Min(previous, iconSizeSlider.Maximum);
                preferences.IconSize = previous; iconSizeSlider.Value = previous;
                TellSizeTrouble("Could not display that size. Try a smaller size."); return false;
            }
        }
        // Before a tab opens: its grids are drawn if they waited, and have the icon size. Settings hides the tab beneath it, whose icons
        // wait until it closes.
        bool underSettings;
        void ReadyPage(TabPage page)
        {
            if (underSettings) return;
            if (page == settingsPage) DrawWaiting();
            int size = page == launcherPage ? apps.IconSize : packPreview.IconSize == preferences.IconSize ? filePreview.IconSize : packPreview.IconSize;
            if (size != preferences.IconSize) ResizeIcons(page, size, false);
        }
        // A new size is saved once it has stood for a moment, and not at each step of the wheel. Whatever saves the settings before that
        // saves it too. Hiding the window and work that begins don't wait for the moment.
        readonly System.Windows.Forms.Timer iconSizeKept = new System.Windows.Forms.Timer { Interval = 400 };
        void KeepIconSize() { if (iconSizeKept.Enabled) SaveIconSize(); if (footerSizeKept.Enabled) SaveFooterSize(); }
        void SaveIconSize()
        {
            iconSizeKept.Stop();
            try { WritePreferences(); SizeIsRight(); }
            catch (IOException) { TellSizeTrouble("Launcher icon size changed for this session, but could not be saved."); }
            catch (UnauthorizedAccessException) { TellSizeTrouble("Launcher icon size changed for this session, but could not be saved."); }
        }
        // A new size is seen. What went wrong with one is told, also on the Launcher, where Ctrl and the wheel change it too, and
        // until one is right.
        string sizeTrouble;
        void TellSizeTrouble(string trouble) { status.Text = sizeTrouble = trouble; TellLauncher(trouble); }
        void SizeIsRight() { if (status.Text == sizeTrouble) status.Text = ""; }
        void SyncIconSizeValue(bool redrawn = false)
        {
            // A size being typed is left alone when packs that arrive draw the page again.
            if (!redrawn || !iconSizeValue.Focused || !iconSizeValue.Modified) iconSizeValue.Text = iconSizeSlider.Value.ToString(CultureInfo.InvariantCulture);
            iconSizeValue.AccessibleDescription = "Enter a whole number from " + iconSizeSlider.Minimum + " to " + iconSizeSlider.Maximum + " pixels. Enter applies; Escape cancels. Updates both tabs.";
            OfferReset();
        }
        void CommitIconSizeValue()
        {
            if (busy || !iconSizeValue.Enabled) { SyncIconSizeValue(); return; }
            int requested;
            if (!Int32.TryParse(iconSizeValue.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out requested)) SyncIconSizeValue();
            else {
                int value = Math.Max(iconSizeSlider.Minimum, Math.Min(iconSizeSlider.Maximum, requested));
                if (iconSizeSlider.Value != value) iconSizeSlider.Value = value;
                else { SyncIconSizeValue(); SizeIsRight(); }
            }
            if (iconSizeValue.Focused) iconSizeValue.SelectAll();
        }
        bool CancelIconSizeValue()
        {
            if (iconSizeValue.Text == iconSizeSlider.Value.ToString(CultureInfo.InvariantCulture)) return false;
            SyncIconSizeValue(); iconSizeValue.SelectAll();
            return true;
        }
        void ChangeAppNames()
        {
            preferences.ShowAppNames = showAppNames.Checked;
            apps.ShowAppNames = packPreview.ShowAppNames = filePreview.ShowAppNames = preferences.ShowAppNames;
            // A row of icons is as high as its names make it, and the Launcher's foot leaves it room.
            LayoutManageIcons(); PlaceLauncherFooter();
            try { WritePreferences(); }
            catch (IOException) { status.Text = "App name visibility changed for this session, but could not be saved."; }
            catch (UnauthorizedAccessException) { status.Text = "App name visibility changed for this session, but could not be saved."; }
        }
        // Ctrl+wheel over the Launcher's grid, and anywhere in Manage Icons.
        void ChangeIconSizeFromWheel(int delta)
        {
            if (busy || !CanChangeIconSize) { iconWheelDelta = 0; return; }
            // Fine-resolution wheels may send partial notches; retain the remainder until 120 units accumulate.
            iconWheelDelta += delta;
            int steps = iconWheelDelta / 120; iconWheelDelta %= 120;
            if (steps != 0) iconSizeSlider.Value = Math.Max(iconSizeSlider.Minimum, Math.Min(iconSizeSlider.Maximum, iconSizeSlider.Value + steps * iconSizeSlider.SmallChange));
        }
        // Ctrl+wheel anywhere in Manage Icons changes the icon size, where the page would scroll instead. The two preview
        // lists also take it themselves (IconSizeWheel), as the Launcher's grid does.
        sealed class ManageWheelFilter : IMessageFilter
        {
            readonly LauncherForm form;
            public ManageWheelFilter(LauncherForm owner) { form = owner; }
            public bool PreFilterMessage(ref Message message)
            {
                // WM_MOUSEWHEEL with MK_CONTROL.
                return message.Msg == 0x020A && (message.WParam.ToInt64() & 0x0008) != 0 &&
                    form.ManageIconSizeWheel(message.HWnd, unchecked((short)(message.WParam.ToInt64() >> 16)));
            }
        }
        ManageWheelFilter manageWheel;
        // Return held down on Apply icons... would press the first button of the window that opens then, and the icons change with
        // nobody having read it. It answers only what was there as it was pressed.
        sealed class HeldReturnFilter : IMessageFilter
        {
            // WM_KEYDOWN of Return, with the bit that says the key was down already.
            public bool PreFilterMessage(ref Message message) { return message.Msg == 0x0100 && message.WParam.ToInt64() == 0x0D && (message.LParam.ToInt64() & 0x40000000) != 0; }
        }
        readonly HeldReturnFilter heldReturn = new HeldReturnFilter();
        [DllImport("user32.dll")] static extern bool IsChild(IntPtr parent, IntPtr window);
        // Answers whether the wheel message was this page's. A pack list's dropdown and a dialog are windows of their own
        // and keep theirs.
        bool ManageIconSizeWheel(IntPtr window, int delta)
        {
            if (IsDisposed || Disposing || !IsHandleCreated || !Visible || AppSettingsOpen || pages.SelectedTab != settingsPage || !IsChild(Handle, window)) return false;
            ChangeIconSizeFromWheel(delta);
            return true;
        }
        static TableLayoutPanel SettingsTable(int columns) { return SettingsTable(new TableLayoutPanel(), columns); }
        static T SettingsTable<T>(T table, int columns) where T : TableLayoutPanel
        {
            table.Dock = DockStyle.Top; table.AutoSize = true; table.AutoSizeMode = AutoSizeMode.GrowAndShrink; table.ColumnCount = columns; table.Margin = Padding.Empty;
            return table;
        }
        static void SettingsRow(TableLayoutPanel table, Control control)
        {
            int row = table.RowCount++;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize)); table.Controls.Add(control, 0, row);
        }
        static void SettingsButton(Button button)
        {
            button.AutoSize = true; button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            button.MinimumSize = new Size(0, 32); button.Padding = new Padding(10, 3, 10, 3);
            button.Dock = DockStyle.Fill; button.Margin = new Padding(4, 0, 4, 0);
        }
        // The three dots of a list's menu button, filled in the theme's text color as the gear is, at the size of the list.
        void DrawMoreButton(object sender, PaintEventArgs e)
        {
            Button button = (Button)sender;
            Color color = button.Enabled ? button.ForeColor : appearancePalette == null || appearancePalette.HighContrast ? SystemColors.GrayText : appearancePalette.Muted;
            float scale = button.ClientSize.Height / 32f, across = 3.2f * scale, step = 5.8f * scale;
            float left = (button.ClientSize.Width - across) / 2f - step, top = (button.ClientSize.Height - across) / 2f;
            GraphicsState saved = e.Graphics.Save();
            try {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (Brush brush = new SolidBrush(color)) for (int dot = 0; dot < 3; dot++) e.Graphics.FillEllipse(brush, left + dot * step, top, across, across);
            }
            finally { e.Graphics.Restore(saved); }
        }
        // Between the apps' half of the page and the file types'.
        const int HalfGap = 12;
        static void Halves(TableLayoutPanel table)
        {
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, HalfGap)); table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        }
        // One half's title, its list with the menu button at its end, and the line below.
        void BuildPackList(TableLayoutPanel pickers, int column, string title, PackPicker list, Button more, Label details)
        {
            bool files = list == fileThemes;
            list.DropDownStyle = ComboBoxStyle.DropDownList; list.Dock = DockStyle.Top; list.Margin = new Padding(0, 0, 0, 5); list.AccessibleName = title;
            list.DropDown += delegate { PacksSeen(list); };
            list.MenuRequested += at => ShowPackMenu(files, at, !at.HasValue);
            more.Name = files ? "FilePackMenuButton" : "AppPackMenuButton"; more.AccessibleName = title + " menu"; more.AccessibleRole = AccessibleRole.ButtonMenu;
            more.Dock = DockStyle.Fill; more.Margin = new Padding(6, 0, 0, 5);
            // The owner-drawn list can grow when its native handle or font changes. The button stays as high.
            Action fit = delegate { more.MinimumSize = new Size(0, list.Height); more.Size = new Size(Math.Max(28, list.Height - 4), list.Height); };
            fit(); list.SizeChanged += delegate { if (more.MinimumSize.Height != list.Height) fit(); };
            more.Paint += DrawMoreButton;
            more.Click += (sender, e) => {
                if (packMenuClosed == more) packMenuClosed = null;
                else ShowPackMenu(files, null, !(e is MouseEventArgs));
            };
            more.MouseUp += delegate { packMenuClosed = null; };
            details.AutoSize = false; details.AutoEllipsis = true; details.Dock = DockStyle.Top; details.Margin = Padding.Empty;
            details.TextChanged += delegate { FitLine(details, 4, 0); }; details.SizeChanged += delegate { FitLine(details, 4, 0); };
            details.Height = Font.Height + 4;
            Label name = new Label { Text = title, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 0, 0, 8) };
            pickers.Controls.Add(name, column, 0); pickers.SetColumnSpan(name, 2);
            pickers.Controls.Add(list, column, 1); pickers.Controls.Add(more, column + 1, 1);
            pickers.Controls.Add(details, column, 2); pickers.SetColumnSpan(details, 2);
        }
        // Between the three buttons at the right of the Manage Icons foot.
        const int FooterGap = 8;
        void BuildSettingsPage()
        {
            TableLayoutPanel root = SettingsTable(1); root.Dock = DockStyle.Fill; root.AutoSize = false;
            // The page is as wide as the tab, whatever one of its parts asks for.
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowCount = 2; root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            settingsPage.Controls.Add(root);
            settingsScroll.Dock = DockStyle.Fill; settingsScroll.AutoScroll = true; settingsScroll.Margin = Padding.Empty;
            settingsContent.Dock = DockStyle.Top; settingsContent.AutoSize = false;
            settingsContent.ColumnCount = 1; settingsContent.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            settingsContent.RowCount = 4;
            settingsContent.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            settingsContent.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            settingsContent.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            settingsContent.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            settingsContent.Padding = new Padding(32, 26, 32, 8); settingsContent.Margin = Padding.Empty;
            settingsScroll.Controls.Add(settingsContent); root.Controls.Add(settingsScroll, 0, 0);

            TableLayoutPanel pickers = SettingsTable(5); pickers.Name = "PackPickers"; pickers.Margin = new Padding(0, 0, 0, 10);
            Halves(pickers);
            // A list's menu button has a column of its own in its half.
            pickers.ColumnStyles.Insert(1, new ColumnStyle(SizeType.AutoSize)); pickers.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            pickers.RowCount = 3;
            for (int i = 0; i < 3; i++) pickers.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            BuildPackList(pickers, 0, "App icon pack", themes, appMore, packDetails);
            BuildPackList(pickers, 3, "File type icon pack", fileThemes, fileMore, filePackDetails);
            themes.PackChosen += delegate { SelectPack(); }; fileThemes.PackChosen += delegate { SelectFilePack(); };
            packMenu.Name = "PackMenu"; packMenu.ShowImageMargin = false;
            packMenu.Closing += (sender, e) => {
                if (e.CloseReason == ToolStripDropDownCloseReason.AppClicked && packMenuButton.RectangleToScreen(packMenuButton.ClientRectangle).Contains(Cursor.Position)) packMenuClosed = packMenuButton;
            };
            settingsContent.Controls.Add(pickers, 0, 0);
            // The file type preview shares the row once a file type pack is chosen.
            previews.Name = "PackPreviews"; previews.Dock = DockStyle.Fill; previews.Margin = new Padding(0, 0, 0, 16);
            previews.ColumnCount = 2; previews.RowCount = 1;
            previews.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); previews.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            previews.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            foreach (IconGridView preview in new[] { packPreview, filePreview }) {
                preview.Dock = DockStyle.Fill; preview.ShowAppNames = preferences.ShowAppNames; preview.SetIconSize(preferences.IconSize);
                preview.MultiSelect = false; preview.HideSelection = false; preview.ShowItemToolTips = true;
                preview.BorderStyle = BorderStyle.None; preview.BackColor = Color.White;
                preview.IconSizeWheel += ChangeIconSizeFromWheel;
            }
            packPreview.Margin = Padding.Empty; packPreview.AccessibleName = "App icon pack preview";
            filePreview.Margin = new Padding(HalfGap / 2, 0, 0, 0); filePreview.AccessibleName = "File type icon pack preview"; filePreview.Visible = false;
            previews.Controls.Add(packPreview, 0, 0); previews.Controls.Add(filePreview, 1, 0); previews.SetColumnSpan(packPreview, 2);
            settingsContent.Controls.Add(previews, 0, 1);

            BuildAppearanceSettings();

            // Names and size in one row (ArrangeDisplayRow).
            displayRow.Name = "DisplayRow"; displayRow.Margin = new Padding(0, 0, 0, 12);
            displayRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); displayRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            displayRow.RowCount = 2; displayRow.RowStyles.Add(new RowStyle(SizeType.AutoSize)); displayRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            showAppNames.Text = "Show names"; showAppNames.AccessibleName = "Show names";
            showAppNames.AutoSize = true; showAppNames.Anchor = AnchorStyles.Left;
            showAppNames.Margin = new Padding(0, 0, 24, 0); showAppNames.Checked = preferences.ShowAppNames;
            showAppNames.CheckedChanged += delegate { ChangeAppNames(); };
            displayRow.Controls.Add(showAppNames, 0, 0);
            for (int column = 0; column < 5; column++) sizingRow.ColumnStyles.Add(column == 1 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.AutoSize));
            // This sizes BetterIcon's own grids. Windows keeps its own icon sizes.
            sizingRow.Controls.Add(new Label { Text = "Launcher icon size", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 8, 0) }, 0, 0);
            iconSizeSlider.Minimum = Preferences.MinimumIconSize; iconSizeSlider.Maximum = Preferences.MaximumIconSize;
            iconSizeSlider.Value = preferences.IconSize; iconSizeSlider.SmallChange = 8; iconSizeSlider.LargeChange = 16; iconSizeSlider.TickStyle = TickStyle.None;
            // Native trackbars keep their channel near the top when stretched. A compact native control is placed
            // from its own thumb after each layout (AlignIconSizeSlider).
            iconSizeSlider.AutoSize = false; iconSizeSlider.Height = 28; iconSizeSlider.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            iconSizeSlider.Margin = new Padding(0, 7, 0, 0);
            iconSizeSlider.HandleCreated += delegate { QueueSliderAlignment(); };
            sizingRow.Layout += delegate { QueueSliderAlignment(); };
            iconSizeSlider.AccessibleName = "Launcher icon size"; iconSizeSlider.AccessibleDescription = "Size in pixels, based on available artwork. Updates both tabs.";
            iconSizeValue.BorderStyle = BorderStyle.FixedSingle; iconSizeValue.TextAlign = HorizontalAlignment.Right;
            iconSizeValue.Anchor = AnchorStyles.None; iconSizeValue.Margin = new Padding(8, 2, 0, 0); iconSizeValue.AccessibleName = "Launcher icon size in pixels";
            // Windows draws the unit without the room that a label leaves at its sides, so number and unit read as one.
            Label unit = new Label { Text = "px", FlatStyle = FlatStyle.System, AutoSize = false, Anchor = AnchorStyles.None, Margin = new Padding(2, 0, 0, 0) };
            // The number has room for the largest size. A text box that sizes itself is centered by the height it began with.
            iconSizeValue.AutoSize = false;
            Action fitNumber = delegate {
                iconSizeValue.Size = new Size(TextRenderer.MeasureText(Preferences.MaximumIconSize.ToString(CultureInfo.InvariantCulture), iconSizeValue.Font).Width + 8, iconSizeValue.PreferredHeight);
                // Without a canvas MeasureText adds that room whatever it is told.
                using (Graphics screen = Graphics.FromHwnd(IntPtr.Zero)) unit.Size = TextRenderer.MeasureText(screen, unit.Text, iconSizeValue.Font, Size.Empty, TextFormatFlags.NoPadding);
            };
            fitNumber(); iconSizeValue.FontChanged += delegate { fitNumber(); };
            resetIconSize.Text = "Reset"; SettingsButton(resetIconSize); resetIconSize.Margin = new Padding(12, 0, 0, 0); resetIconSize.AccessibleName = "Reset launcher icon size";
            resetIconSize.Click += delegate { iconSizeSlider.Value = Preferences.DefaultIconSize; };
            SyncIconSizeValue();
            iconSizeValue.Enter += delegate { iconSizeValue.SelectAll(); }; iconSizeValue.Click += delegate { iconSizeValue.SelectAll(); };
            iconSizeValue.Leave += delegate { CommitIconSizeValue(); };
            // Enter is the user's word for the size: Escape no longer goes back from it.
            ((IconSizeTextBox)iconSizeValue).CommitRequested += delegate { CommitIconSizeValue(); iconSizeBefore = 0; };
            ((IconSizeTextBox)iconSizeValue).CancelRequested += CancelIconSizeValue;
            iconSizeSlider.ValueChanged += delegate { ChangeIconSize(); }; iconSizeKept.Tick += delegate { SaveIconSize(); };
            iconSizeSlider.MouseCaptureChanged += delegate { if (!iconSizeSlider.Capture) FinishIconSizeDrag(); };
            iconSizeSlider.MouseUp += delegate { FinishIconSizeDrag(); };
            sizingRow.Leave += delegate { iconSizeBefore = 0; };
            sizingRow.Controls.Add(iconSizeSlider, 1, 0); sizingRow.Controls.Add(iconSizeValue, 2, 0);
            sizingRow.Controls.Add(unit, 3, 0); sizingRow.Controls.Add(resetIconSize, 4, 0);
            displayRow.Controls.Add(sizingRow, 1, 0);
            settingsContent.Controls.Add(displayRow, 0, 2);

            TableLayoutPanel shortcuts = SettingsTable(1); shortcuts.Name = "ShortcutsSection";
            shortcuts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            // One button under each list.
            applyRow.Name = "ApplyActions"; Halves(applyRow);
            apply.Text = "Apply icons..."; apply.Tag = "PrimaryAction"; SettingsButton(apply); apply.BackColor = accent; apply.ForeColor = Color.White; apply.FlatStyle = FlatStyle.Flat; apply.Click += async delegate { await ApplyTheme(); };
            applyFiles.Text = "Apply file icons..."; applyFiles.Tag = "PrimaryAction"; SettingsButton(applyFiles); applyFiles.BackColor = accent; applyFiles.ForeColor = Color.White; applyFiles.FlatStyle = FlatStyle.Flat;
            applyFiles.Click += async delegate { await ChangeFileIcons(SelectedFileTheme == null); };
            apply.Margin = applyFiles.Margin = Padding.Empty;
            applyRow.Controls.Add(apply, 0, 0); applyRow.Controls.Add(applyFiles, 2, 0);
            SettingsRow(shortcuts, applyRow);
            // Empty until something has happened.
            status.AutoSize = false; status.Height = Font.Height + 10; status.Dock = DockStyle.Top; status.AutoEllipsis = true;
            status.Margin = new Padding(4, 8, 4, 0);
            status.TextChanged += delegate { StatusTextChanged(); FitStatus(); };
            status.SizeChanged += delegate { FitStatus(); };
            SettingsRow(shortcuts, status);
            // The row for shared shortcuts that wait for permission joins this section the first time it is needed.
            shortcutsSection = shortcuts;
            settingsContent.Controls.Add(shortcuts, 0, 3);

            // The version on the left, and beside it the note that an update is available. On the right the appearance button,
            // BetterIcon's own icon, Help and the Settings gear, evenly spaced, as the user laid the foot out on December 9.
            TableLayoutPanel footer = SettingsTable(7); footer.Name = "ManageIconsFooter"; footer.Padding = new Padding(24, 6, 24, 12);
            // The empty column between the two sides takes the room that is left, so that the note stays on one line.
            for (int column = 0; column < 7; column++) footer.ColumnStyles.Add(column == 2 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.AutoSize));
            appearanceModeButton.Margin = Padding.Empty; appIconButton.Margin = new Padding(FooterGap, 0, 0, 0);
            manageHelp.Anchor = AnchorStyles.Right; manageHelp.Margin = new Padding(FooterGap, 0, 0, 0);
            manageSettings.Anchor = AnchorStyles.Right; manageSettings.Margin = new Padding(FooterGap, 0, 0, 0);
            appVersion.Text = fullVersion;
            ConfigureFooterLink(appVersion, "Open the BetterIcon project on GitHub.");
            appVersion.Anchor = AnchorStyles.Left; appVersion.Margin = new Padding(4, 0, 12, 0);
            appVersion.Links[0].LinkData = "https://github.com/BinziiBinzet/bettericon-craft-apps";
            appVersion.LinkClicked += delegate(object sender, LinkLabelLinkClickedEventArgs e) {
                try {
                    ProcessStartInfo projectPage = new ProcessStartInfo((string)e.Link.LinkData) { UseShellExecute = true };
                    Process browser = Process.Start(projectPage);
                    if (browser != null) browser.Dispose();
                }
                catch (System.ComponentModel.Win32Exception error) { Report(error); }
            };
            BuildUpdateNotes();
            updateNote.Anchor = AnchorStyles.Left; updateNote.Margin = new Padding(0, 0, 12, 0);
            footer.Controls.Add(appVersion, 0, 0); footer.Controls.Add(updateNote, 1, 0);
            footer.Controls.Add(appearanceModeButton, 3, 0); footer.Controls.Add(appIconButton, 4, 0); footer.Controls.Add(manageHelp, 5, 0); footer.Controls.Add(manageSettings, 6, 0);
            root.Controls.Add(footer, 0, 1);
            // Once the page has its new layout: while it is made, the foot could not get another height.
            root.SizeChanged += delegate { FitVersions(); };
            settingsScroll.ClientSizeChanged += delegate { LayoutManageIcons(); };
            settingsContent.Layout += delegate { LayoutManageIcons(); };
            // The hover previews' decoder is prepared in the background as Manage Icons opens, well before a pack list does.
            settingsPage.VisibleChanged += delegate { if (settingsPage.Visible) { LayoutManageIcons(); previewStore.WarmUp(); } else iconSizeBefore = 0; };
            PrepareManageIcons();
        }
        // The status line, and the line under a list, take a second line when their text needs one. after is the width of what
        // stands behind the words.
        static void FitLine(Label line, int around, int after)
        {
            if (line.Width <= 0) return;
            bool two = TextRenderer.MeasureText(line.Text, line.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + after > line.Width;
            int height = (two ? 2 : 1) * line.Font.Height + around;
            if (line.Height != height) line.Height = height;
        }
        // Show stands right behind the words of the status line.
        void FitStatus()
        {
            if (status.Width <= 0) return;
            // Its own width follows only once it is shown.
            FitLine(status, 10, ShowsLeft ? showLeft.GetPreferredSize(Size.Empty).Width : 0);
            PlaceShowLeft();
        }
        void LayoutManageIcons()
        {
            if (arrangingManageIcons || settingsContent.Controls.Count < 4 || settingsScroll.ClientSize.Width <= 0) return;
            arrangingManageIcons = true;
            try {
                int rowHeight = packPreview.GridCellSize.Height + 12;
                if (previews.MinimumSize.Height != rowHeight) previews.MinimumSize = new Size(0, rowHeight);
                // The width that remains beside a scroll bar, so that nothing changes its place when one appears.
                int width = Math.Max(1, settingsScroll.Width - SystemInformation.VerticalScrollBarWidth - settingsContent.Padding.Horizontal);
                ArrangeDisplayRow(width);
                // A button that has nothing to do is not there. Its place stays.
                KeepHeight(sizingRow, resetIconSize.GetPreferredSize(Size.Empty).Height);
                Size half = new Size(Math.Max(1, (width - HalfGap) / 2), 0);
                KeepHeight(applyRow, Math.Max(apply.GetPreferredSize(half).Height, applyFiles.GetPreferredSize(half).Height));
                int minimum = settingsContent.Padding.Vertical + rowHeight + previews.Margin.Vertical;
                foreach (Control control in settingsContent.Controls) if (control != previews)
                    minimum += control.GetPreferredSize(new Size(width, 0)).Height + control.Margin.Vertical;
                int height = Math.Max(settingsScroll.ClientSize.Height, minimum);
                if (settingsContent.Height != height) settingsContent.Height = height;
                settingsScroll.AutoScrollMinSize = new Size(0, minimum);
                // Asked for from within its own layout, the page would scroll over the old height, and not down to its end.
                if (settingsScroll.DisplayRectangle.Height < minimum && settingsScroll.IsHandleCreated) settingsScroll.BeginInvoke((MethodInvoker)settingsScroll.PerformLayout);
            }
            finally { arrangingManageIcons = false; }
        }
        static void KeepHeight(TableLayoutPanel row, int height) { if (row.MinimumSize.Height != height) row.MinimumSize = new Size(0, height); }
        // Names and size share a row, or take two where the window is too narrow for both. Reset counts also while it is not
        // there, so that its coming moves nothing.
        void ArrangeDisplayRow(int width)
        {
            int needed = showAppNames.GetPreferredSize(Size.Empty).Width + showAppNames.Margin.Horizontal + 120;
            foreach (Control part in sizingRow.Controls) if (part != iconSizeSlider) needed += (part.AutoSize && part != iconSizeValue ? part.GetPreferredSize(Size.Empty).Width : part.Width) + part.Margin.Horizontal;
            bool two = needed > width;
            if (displayRow.GetRow(sizingRow) == (two ? 1 : 0)) return;
            displayRow.SuspendLayout();
            try {
                displayRow.SetColumnSpan(sizingRow, 1);
                displayRow.SetCellPosition(sizingRow, two ? new TableLayoutPanelCellPosition(0, 1) : new TableLayoutPanelCellPosition(1, 0));
                if (two) displayRow.SetColumnSpan(sizingRow, 2);
            }
            finally { displayRow.ResumeLayout(); }
        }
        void ReloadLibrary(string selectId) { ReloadPacks(selectId, null); }
        // A pack with app artwork is an app icon pack; one with file artwork is a file
        // type icon pack. A pack with both appears in each list. The apps need not be added here.
        void ReloadPacks(string selectId, string selectFileId)
        {
            if (catalog == null) return;
            FillPackLists(selectId, selectFileId, ListedPacks());
            RenderSelection(); SavePreferences(); BuildTrayMenu();
            UpdateWebPOffer();
        }
        // listed: the packs there are, the published ones and the personal ones.
        void FillPackLists(string selectId, string selectFileId, ThemeEntry[] listed)
        {
            string chosen = catalog.CurrentPackId(selectId ?? wantedThemeId ?? (SelectedTheme == null ? preferences.Theme : SelectedTheme.Id));
            preferences.FileTheme = catalog.CurrentPackId(selectFileId ?? preferences.FileTheme);
            ThemeEntry defaults = new ThemeEntry { Id = ThemeEntry.DefaultThemeId, Name = "ArtCraft default", IsDefault = true, Icons = new ThemeIcon[0], IconCount = catalog.Apps.Select(a => a.Application).Distinct().Count() };
            // The user's own packs by name, then the others by creator and name, with a creator's expanded ones after the rest.
            ThemeEntry[] visible = listed.Where(t => !t.IsDefault)
                .OrderBy(t => !t.Managed).ThenBy(t => t.Managed ? "" : t.ListAuthor, StringComparer.CurrentCultureIgnoreCase).ThenBy(t => t.Expanded)
                .ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(t => t.Id, StringComparer.Ordinal).ToArray();
            // A pack whose app icons are all left out stays listed, so its reason and the WebP offer can be seen.
            catalog.Themes = new[] { defaults }.Concat(visible.Where(t => t.OffersAppIcons)).ToArray();
            chosen = Revised(visible, chosen); preferences.FileTheme = Revised(visible, preferences.FileTheme);
            // A build that carried every pack kept them beside the app. A pack chosen there is no longer on the
            // computer after an upgrade. It stays the saved choice until it has been downloaded again.
            ThemeEntry wanted = catalog.Themes.FirstOrDefault(t => t.Id == chosen && t.NeedsDownload);
            wantedThemeId = wanted != null && wanted.Id != ThemeEntry.OpeningThemeId ? wanted.Id : null;
            // A personal pack stays the saved choice while the list of them can't be read.
            if (personalPacksUnread && chosen != null && chosen.StartsWith("User/", StringComparison.Ordinal)) wantedThemeId = chosen;
            // An expanded pack stays the saved choice while its setting is off, and is chosen again when it is back on.
            if (!preferences.BeyondArtCraft && bundledThemes.Any(t => t.Id == chosen && t.Expanded)) wantedThemeId = chosen;
            DescribeLists();
            fillingThemes = true;
            try { Exchange(themes, catalog.Themes); themes.SelectedItem = catalog.Themes.FirstOrDefault(t => t.Id == chosen && !t.NeedsDownload) ?? catalog.Themes.FirstOrDefault(t => t.Name == "Cardboard" && !t.NeedsDownload) ?? defaults; }
            finally { fillingThemes = false; }
            fillingFileThemes = true;
            try {
                Exchange(fileThemes, new object[] { OriginalFileIcons }.Concat(visible.Where(t => t.OffersFileIcons)).ToArray());
                ThemeEntry file = fileThemes.Items.OfType<ThemeEntry>().FirstOrDefault(t => t.Id == preferences.FileTheme && !t.NeedsDownload);
                fileThemes.SelectedIndex = file == null ? 0 : fileThemes.Items.IndexOf(file);
            }
            finally { fillingFileThemes = false; }
        }
        // A list gets these packs. Where most of them are in it already, as after an icon was saved in a personal pack, only the others are
        // exchanged: Windows asks for the words of each row that is added.
        static void Exchange(ComboBox list, object[] packs)
        {
            object[] here = list.Items.Cast<object>().ToArray(), stay = here.Where(packs.Contains).ToArray();
            if (2 * stay.Length <= here.Length || !stay.SequenceEqual(packs.Where(here.Contains))) { list.Items.Clear(); list.Items.AddRange(packs); return; }
            for (int at = here.Length - 1; at >= 0; at--) if (!stay.Contains(here[at])) list.Items.RemoveAt(at);
            for (int at = 0; at < packs.Length; at++) if (!stay.Contains(packs[at])) list.Items.Insert(at, packs[at]);
        }
        // A personal pack that was changed since it was chosen has another revision now, and stays the chosen one.
        static string Revised(ThemeEntry[] packs, string id)
        {
            return id == null || packs.Any(pack => pack.Id == id) ? id : packs.Where(pack => pack.Managed && id.StartsWith("User/" + pack.LibraryId + "/", StringComparison.Ordinal)).Select(pack => pack.Id).FirstOrDefault() ?? id;
        }
        // The list of personal packs is there and can't be read just now.
        bool personalPacksUnread;
        // The published packs the lists can show. With icons beyond ArtCraft off, an expanded pack is as one the user took
        // off them. One that is applied stays applied (AppliedTheme looks in bundledThemes).
        ThemeEntry[] ListableThemes() { return preferences.BeyondArtCraft ? bundledThemes : bundledThemes.Where(theme => !theme.Expanded).ToArray(); }
        // The published packs that are not hidden, and the personal ones. Whatever is wrong with the list of those, the
        // published packs are there to use.
        // read: they were read already, away from the window.
        ThemeEntry[] ListedPacks(ThemeEntry[] read = null)
        {
            ThemeEntry[] packs;
            personalPacksUnread = false;
            try { packs = read ?? library.VisibleThemes(ListableThemes()); }
            catch (Exception error) { Trace.WriteLine("BetterIcon personal packs: " + error.Message); personalPacksUnread = true; packs = ListableThemes(); }
            string news = library.TakeNews();
            if (news != null) TellWhenUp("BetterIcon's list of your icon packs", news);
            removedPacks = ListableThemes().Length - packs.Count(pack => !pack.Managed);
            return packs;
        }
        // Which personal packs are left out of the lists, and why, or null.
        string PersonalPacksText()
        {
            if (personalPacksUnread) return "BetterIcon can't open the list of your icon packs (library.json), so they are not shown. If another program uses it, close that program and choose Look now in Settings.";
            string[] names = library.UnusablePacks.Select(name => name.Length == 0 ? "one without a name" : name).ToArray();
            if (names.Length == 0) return null;
            return names.Length == 1 ? "A personal icon pack can't be read, so it is left out: " + names[0] + ". Its record stays as it is in library.json."
                : names.Length + " personal icon packs can't be read, so they are left out: " + AppNames.Join(names) + ". Their records stay as they are in library.json.";
        }
        // Artwork that a removal or an edit left behind goes, in the background, once nothing refers to it: not the packs in
        // the list, the artwork recorded at the last Apply, a chosen pack, or the records of changed shortcuts, from which
        // new shortcuts and the administrator pass get their icons. While any of those can't be read, or an earlier one of
        // them lies beside it, all of it stays.
        Task unusedArtwork = Task.FromResult(0);
        void RemoveUnusedArtwork()
        {
            if (settingsTrouble != null || personalPacksUnread || !unusedArtwork.IsCompleted) return;
            string[] files = preferences.AppliedArtwork == null ? new string[0] : preferences.AppliedArtwork.Values.Where(path => path != null).ToArray();
            string chosen = String.Join("\n", new[] { preferences.Theme, preferences.AppliedTheme, preferences.FileTheme, wantedThemeId, SelectedTheme == null ? null : SelectedTheme.Id, SelectedFileTheme == null ? null : SelectedFileTheme.Id });
            string[] records = ShortcutRecords();
            unusedArtwork = Task.Run(() => {
                try {
                    if (records.Concat(new[] { preferencesPath }).Any(file => SavedFile.AnotherBeside(file))) return;
                    StringBuilder named = new StringBuilder(chosen);
                    foreach (string record in records) {
                        string text = SavedFile.Read(record);
                        if (text == null) continue;
                        var read = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }.DeserializeObject(text) as Dictionary<string, object>;
                        if (read == null || !read.ContainsKey("Entries")) throw new IOException("The records in " + record + " can't be read.");
                        named.Append('\n').Append(text);
                    }
                    HashSet<string> revisions = new HashSet<string>(Regex.Matches(named.ToString(), "[a-f0-9]{32}/[a-f0-9]{32}").Cast<Match>().Select(match => match.Value));
                    library.RemoveUnused(files, revisions);
                }
                // Nothing is lost by artwork that stays: the next clean-up looks again.
                catch (Exception error) { Trace.WriteLine("BetterIcon unused artwork: " + error.Message); }
            });
        }
        void ClearFileArtwork() { foreach (Bitmap image in fileArtwork) image.Dispose(); fileArtwork.Clear(); fileSources.Clear(); }
        void ShowFilePreview(bool visible)
        {
            if (filePreview.Visible == visible) return;
            previews.SuspendLayout();
            try { previews.SetColumnSpan(packPreview, visible ? 1 : 2); packPreview.Margin = new Padding(0, 0, visible ? HalfGap / 2 : 0, 0); filePreview.Visible = visible; }
            finally { previews.ResumeLayout(); }
        }
        void RenderFilePack()
        {
            ThemeEntry theme = SelectedFileTheme;
            filesWait = false;
            filePreview.BeginUpdate();
            try {
                DrawPack(filePreview, fileArtwork, fileSources, theme, true, FileRequests(theme));
                NotePreview(filePreview, theme, true);
                if (!renderingArtwork) ResizeForNewArtwork(false, true);
            }
            finally { filePreview.EndUpdate(); }
            ShowFilePreview(theme != null);
            UpdatePackButtons();
        }
        void DisplayFilePack(ThemeEntry theme, PreparedArtwork prepared)
        {
            filesWait = false;
            filePreview.BeginUpdate();
            try {
                Display(filePreview, fileArtwork, fileSources, prepared);
                NotePreview(filePreview, theme, true);
                // Browsing file type packs leaves the Launcher and the app pack preview as they are.
                ResizeForNewArtwork(false, true);
            }
            finally { filePreview.EndUpdate(); }
            ShowFilePreview(theme != null);
            UpdatePackButtons();
        }
        void ResizeFileIcons(bool keepArtwork = false)
        {
            filePreview.BeginUpdate();
            try {
                if (!keepArtwork) EnsureArtworkSize(fileArtwork, fileSources, preferences.IconSize);
                filePreview.SetArtwork(fileArtwork, preferences.IconSize);
            }
            finally { filePreview.EndUpdate(); }
        }
        void RenderPack()
        {
            ThemeEntry theme = SelectedTheme;
            packWaits = false;
            packPreview.BeginUpdate();
            try {
                DrawPack(packPreview, packArtwork, packSources, theme, false, theme == null ? new List<ArtworkRequest>() : PackRequests(theme, catalog.Apps));
                NotePreview(packPreview, theme, false);
                if (!renderingArtwork) ResizeForNewArtwork(true, false);
            }
            finally { packPreview.EndUpdate(); }
            UpdatePackButtons();
        }
        // Draws a pack's grid at once, as after a start. Choosing a pack prepares it off the window thread (PrepareChosen).
        void DrawPack(IconGridView grid, List<Bitmap> images, List<ArtworkSource> sources, ThemeEntry theme, bool files, List<ArtworkRequest> tiles)
        {
            // The same icons with the same names stay as they are, as after an Apply, which changes the Launcher's.
            if (HasArtwork(sources, tiles) && grid.Items.Cast<ListViewItem>().Zip(tiles, (item, tile) => item.Text == tile.Name && item.ToolTipText == tile.Tooltip && Equals(item.Tag, tile.Tag)).All(same => same)) return;
            // The same pack is drawn again when a new list comes in by itself, for one. The icon the keys were on keeps them.
            string chosen = grid.SelectedItems.Count == 1 && theme != null && theme.Id == (files ? renderedFileThemeId : renderedThemeId) ? grid.SelectedItems[0].Text : null;
            using (PreparedArtwork prepared = Prepare(tiles, preferences.IconSize, Icon, thumbnails)) {
                LeaveOut(theme, files, prepared.Unreadable);
                Display(grid, images, sources, prepared);
            }
            ListViewItem again = chosen == null ? null : grid.Items.Cast<ListViewItem>().FirstOrDefault(item => item.Text == chosen);
            if (again != null) again.Selected = again.Focused = true;
        }
        void ClearPackArtwork() { foreach (Bitmap image in packArtwork) image.Dispose(); packArtwork.Clear(); packSources.Clear(); }
        void ResizePackIcons(bool keepArtwork = false)
        {
            packPreview.BeginUpdate();
            try {
                if (!keepArtwork) EnsureArtworkSize(packArtwork, packSources, preferences.IconSize);
                packPreview.SetArtwork(packArtwork, preferences.IconSize);
                // Leave room for at least one complete row, including names, at the largest size.
                LayoutManageIcons();
                if (packPreview.SelectedItems.Count == 1) packPreview.SelectedItems[0].EnsureVisible();
            }
            finally { packPreview.EndUpdate(); }
        }
        // ---- Art for apps that are not added -----------------------------------------------------------------------
        // A pack that draws nothing here says why in its preview's place, where an empty grid would look like a damaged pack.
        void NotePreview(IconGridView grid, ThemeEntry theme, bool files)
        {
            string text = OtherAppsText(theme, files, "This pack has");
            Label note = grid.Controls.OfType<Label>().FirstOrDefault();
            if (note == null && text != null) {
                note = new Label { Name = "PreviewNote", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Padding = new Padding(24), UseMnemonic = false };
                grid.Controls.Add(note);
                if (appearancePalette != null) AppAppearance.Apply(note, appearancePalette);
            }
            if (note != null) { note.Text = text ?? ""; note.Visible = text != null; }
            grid.AccessibleDescription = text;
            DescribePack(files);
        }
        // The line under a list: how many of the user's apps, or how many file types, the chosen pack has icons for. Where the
        // preview says why there is none (NotePreview), the line says nothing.
        void DescribePack(bool files)
        {
            ThemeEntry theme = files ? SelectedFileTheme : SelectedTheme;
            Label line = files ? filePackDetails : packDetails;
            bool noted = (files ? filePreview : packPreview).AccessibleDescription != null;
            line.Text = noted ? "" : files ? FilePackDetails(theme) : AppsDrawn(theme);
            appearanceTips.SetToolTip(line, noted || files ? null : PackDetails(theme));
        }
        // The user's apps are those of the Launcher, the hidden ones too, without developer builds.
        string AppsDrawn(ThemeEntry theme)
        {
            if (theme == null) return "";
            if (theme.IsDefault) return "Original icons for your installed apps.";
            ThemeIcon[] icons = theme.Icons ?? new ThemeIcon[0];
            AppEntry[] mine = appTiles.Select(tile => tile.Entry).Where(entry => !entry.DeveloperBuild).ToArray();
            int all = mine.Length, count = mine.Count(entry => icons.Any(icon => icon.Application == entry.Application));
            if (all == 0) { int has = icons.Length + (theme.BeyondIcons == null ? 0 : theme.BeyondIcons.Count); return has + (has == 1 ? " icon" : " icons"); }
            if (count == 0) return all == 1 ? "No icon for your app" : "No icon for any of your " + all + " apps";
            if (count == all) return all == 1 ? "An icon for your app" : "Icons for all " + all + " of your apps";
            return (count == 1 ? "An icon" : "Icons") + " for " + count + " of your " + all + " apps";
        }
        // For a pack whose art is all for apps that are not added here: what it has, and what to do or why there is nothing to
        // do. Null for any other pack. files: whether its icons (false) or its art for files (true) count, as in the list it was
        // chosen in. Null for a pack that was just saved and is chosen in neither.
        string OtherAppsText(ThemeEntry theme, bool? files, string subject)
        {
            if (theme == null || theme.IsDefault) return null;
            bool icons = files != true && ThemeEntry.Some(theme.BeyondIcons), art = files != false && ThemeEntry.Some(theme.BeyondFileIcons);
            if ((!icons && !art) || (files != true && theme.DrawsAppIcons) || (files != false && theme.DrawsFileIcons)) return null;
            HashSet<string> keys = new HashSet<string>((icons ? theme.BeyondIcons : theme.BeyondFileIcons).Keys, StringComparer.OrdinalIgnoreCase);
            if (art) keys.UnionWith(theme.BeyondFileIcons.Keys);
            // The sentence is about the apps something can be done for: those on this PC, and of them those Apply still offers.
            // Only the shortcuts with these letters are read.
            AddScope scope = CurrentApps();
            List<ProgramShortcut> found = LinksOf(keys, scope.SignIn);
            ProgramShortcut[] here = found.GroupBy(link => link.Letters).Select(links => BestFirst(links.OrderBy(link => link.StartsProgram ? 0 : 1)).First()).OrderBy(link => link.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            bool on = preferences.BeyondArtCraft, full = (preferences.CustomApps ?? new string[0]).Length >= ArtCraftApps.MoreCustom;
            // Where several programs have an app's letters, Apply doesn't offer it: the user picks one in Add app...
            string[] can = on && !full ? here.Where(link => link.StartsProgram).Select(link => link.Name).ToArray() : new string[0];
            string[] offered = on && !full ? AppsWanted(scope, found).Select(links => links[0].Name).Where(name => !declinedBeyond.Contains(ArtCraftApps.CustomKey(name))).ToArray() : new string[0];
            // Apply icons offers the apps the pack has an icon for. The others wait for Apply file icons.
            string[] drawn = offered.Where(name => icons && theme.BeyondIcons.ContainsKey(ArtCraftApps.CustomKey(name))).ToArray();
            if (drawn.Length > 0) offered = drawn; else if (offered.Length > 0) icons = false;
            string[] names = offered.Length > 0 ? offered : can.Length > 0 ? can : here.Select(link => link.Name).ToArray();
            // Nothing but its key tells an app that is not here.
            if (names.Length == 0) names = keys.OrderBy(key => key, StringComparer.Ordinal).ToArray();
            bool one = names.Length == 1;
            string has = subject + (!icons ? " artwork for the files of " : art ? " artwork for " : one ? " an icon for " : " icons for ") + AppNames.Join(names), them = one ? "it" : "them";
            if (!on) return has + ". Turn on icons beyond ArtCraft in Settings to use " + them + ".";
            // Shortly after a start it isn't known yet which apps are here.
            if (shortcutFiles == null) return has + ".";
            if (here.Length == 0) return has + (one ? ", which isn't on this PC." : ". None of these apps is on this PC.");
            if (full) return has + ". " + BeyondTexts.TooMany;
            if (can.Length == 0) return has + ", which BetterIcon can't add.";
            if (offered.Length == 0) return has + (one ? ", which isn't one of your apps" : ", which aren't among your apps") + ". Add " + them + " in Settings, under " + BeyondTexts.Section + ".";
            return has + (one ? ", which isn't one of your apps yet" : ", which aren't among your apps yet") + ". Choose " + (files == null ? "the pack and " : "") + (icons ? "Apply icons" : "Apply file icons") + " to add " + them + ".";
        }
        // The names of the apps on this PC that are not added, by the key a pack names each by, for the editor's rows of lost art.
        Dictionary<string, string> OtherAppNames(ThemeEntry basis)
        {
            var names = new Dictionary<string, string>();
            HashSet<string> lost = new HashSet<string>(basis == null || basis.LeftOut == null ? new string[0] : basis.LeftOut.Where(item => item.OtherApp != null).Select(item => item.OtherApp), StringComparer.OrdinalIgnoreCase);
            if (lost.Count > 0)
                foreach (string name in (shortcutFiles ?? new string[0]).Select(Path.GetFileNameWithoutExtension)) { string key = ArtCraftApps.CustomKey(name); if (key != null && lost.Contains(key) && !names.ContainsKey(key)) names[key] = name; }
            return names;
        }
        // ---- What is in use, and what can be put back ---------------------------------------------------------------
        // BetterIcon's records of the shortcuts it changed: the user's own, and the shared ones.
        string[] ShortcutRecords()
        {
            string shared = fixtureSettings == null ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "BetterIcon-Craft Apps") : fixtureSettings.SharedStateDirectory;
            return new[] { stateDirectory, shared }.Where(folder => !String.IsNullOrEmpty(folder)).Select(folder => Path.Combine(folder, "manifest.json")).ToArray();
        }
        // A shortcut BetterIcon changed, and the digests of the file: as it was before, as BetterIcon left it, and as it was about to.
        sealed class RecordedShortcut { public string Path, Original, Applied, Pending; }
        // The shortcuts each of those files names, by its stamp: it is read again only once it has changed.
        readonly Dictionary<string, KeyValuePair<string, RecordedShortcut[]>> recordedShortcuts = new Dictionary<string, KeyValuePair<string, RecordedShortcut[]>>(StringComparer.OrdinalIgnoreCase);
        // Null when the file can't be read now.
        RecordedShortcut[] RecordedShortcuts(string file)
        {
            string stamp = ThumbnailCache.Stamp(file);
            if (stamp == null) return new RecordedShortcut[0];
            KeyValuePair<string, RecordedShortcut[]> known;
            if (recordedShortcuts.TryGetValue(file, out known) && known.Key == stamp) return known.Value;
            try {
                string text;
                using (StreamReader reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8)) text = reader.ReadToEnd();
                var records = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }.DeserializeObject(text);
                object[] entries = records["Entries"] as object[] ?? new[] { records["Entries"] };
                Func<Dictionary<string, object>, string, string> field = (entry, name) => { object value; return entry.TryGetValue(name, out value) ? value as string : null; };
                RecordedShortcut[] shortcuts = entries.OfType<Dictionary<string, object>>().Select(entry => new RecordedShortcut { Path = field(entry, "Path"), Original = field(entry, "OriginalHash"), Applied = field(entry, "AppliedHash"), Pending = field(entry, "PendingHash") }).ToArray();
                recordedShortcuts[file] = new KeyValuePair<string, RecordedShortcut[]>(stamp, shortcuts);
                return shortcuts;
            }
            catch (Exception error) { Trace.WriteLine("BetterIcon records: " + error.Message); return null; }
        }
        // Whether BetterIcon has changed icons on that side that it can put back, by its records and by what is there now: an icon
        // that somebody changed since stays as it is. What can't be read may be one.
        bool AnythingChanged(bool files)
        {
            try {
                if (files) return HasFileIcons();
                return ShortcutRecords().Select(RecordedShortcuts).Any(shortcuts => shortcuts == null || shortcuts.Any(StillChanged));
            }
            catch (IOException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
            catch (System.Security.SecurityException) { return true; }
        }
        // The digest of each of those shortcuts, by its stamp: a list, a button or a menu that asks reads none again that hasn't changed.
        readonly Dictionary<string, KeyValuePair<string, string>> recordedDigests = new Dictionary<string, KeyValuePair<string, string>>(StringComparer.OrdinalIgnoreCase);
        string RecordedDigest(string path)
        {
            string stamp = ThumbnailCache.Stamp(path);
            KeyValuePair<string, string> known;
            if (stamp != null && recordedDigests.TryGetValue(path, out known) && known.Key == stamp) return known.Value;
            string now = FileDigest(path);
            if (stamp != null && now != null) recordedDigests[path] = new KeyValuePair<string, string>(stamp, now);
            return now;
        }
        bool StillChanged(RecordedShortcut one)
        {
            if (!File.Exists(one.Path)) return false;
            string now = RecordedDigest(one.Path);
            return (now == null || (now != one.Original && (now == one.Applied || now == one.Pending))) && Stands(one.Path);
        }
        // The original icons can be chosen while there is something to put back, and as long as a pack is in use: its apps may be
        // gone, or have got their icons back one at a time, and a new app would still get its icon.
        bool CanRestore(bool files) { return AppliedEntry(files) != ThemeEntry.DefaultThemeId || AnythingChanged(files); }
        // The pack that was last applied on a side, by its ID, or the first entry's while the original icons are in use. Null
        // when it is not known: nothing says that a pack was applied, and the records say that something was changed.
        string AppliedEntry(bool files)
        {
            string id = files ? preferences.AppliedFileTheme : preferences.AppliedTheme;
            bool known = !String.IsNullOrEmpty(id);
            // Of file types the pack last applied counts only while one of them has its icon.
            if ((files || !known) && !AnythingChanged(files)) return ThemeEntry.DefaultThemeId;
            return !known ? null : catalog == null ? id : catalog.CurrentPackId(id);
        }
        // What the lists say of their packs: on screen, in their tooltips and to assistive technology.
        void DescribeLists()
        {
            foreach (PackPicker list in new[] { themes, fileThemes }) {
                // The next revision of a personal pack changes no row (PackPicker.InUse).
                string inUse = AppliedEntry(list == fileThemes);
                if (inUse != null && inUse.StartsWith("User/", StringComparison.Ordinal)) inUse = inUse.Substring(0, inUse.LastIndexOf('/') + 1);
                list.Describe(inUse, preferences.FreshPacks);
                string shown = list.ShownText, tip = (shown.Length == 0 ? "" : shown + "\r\n") + (list == fileThemes ? Tips.FilePack : Tips.AppPack);
                if (appearanceTips.GetToolTip(list) != tip) appearanceTips.SetToolTip(list, tip);
                list.AccessibleDescription = Tips.ListHint + (list.Marked ? " " + Tips.Fresh : "");
            }
        }
        // Each side has one button. With the first entry of its list chosen, the original icons, it goes back to them, and it is
        // there only while that can be done. It has the accent color while its list shows a pack that is not in use; the one in
        // use can be applied again, as for an app that is new.
        void UpdatePackButtons()
        {
            appMore.Enabled = fileMore.Enabled = !busy;
            DescribeLists();
            ThemeEntry app = SelectedTheme, files = SelectedFileTheme;
            apply.Text = app != null && app.IsDefault ? "Restore ArtCraft defaults..." : "Apply icons...";
            applyFiles.Text = files == null ? "Restore original file icons..." : "Apply file icons...";
            ExplainActionButtons();
            foreach (PackPicker list in new[] { themes, fileThemes }) {
                Button action = list == fileThemes ? applyFiles : apply;
                bool original = PackPicker.IsOriginal(list.Chosen);
                action.Visible = list.Chosen != null && (!original || CanRestore(list == fileThemes));
                string role = original || list.InUse(list.Chosen) ? null : "PrimaryAction";
                if (Object.Equals(action.Tag, role)) continue;
                action.Tag = role;
                if (appearancePalette != null) AppAppearance.Apply(action, appearancePalette);
            }
            apply.Enabled = !busy && app != null;
            // Art for the files of apps that are not added has no tile, and Apply offers to add them.
            applyFiles.Enabled = !busy && (files == null || filePreview.Items.Count > 0 || ThemeEntry.Some(files.BeyondFileIcons));
        }
        // ---- The menu of a pack list --------------------------------------------------------------------------------
        // What can be done with the pack the list shows, then what brings another one. What does not apply is left out.
        void BuildPackMenu(bool files)
        {
            ThemeEntry pack = files ? SelectedFileTheme : SelectedTheme;
            bool original = PackPicker.IsOriginal(pack), own = !original && pack.Managed;
            foreach (ToolStripItem item in packMenu.Items.Cast<ToolStripItem>().ToArray()) item.Dispose();
            packMenu.Items.Clear();
            Action<string, EventHandler> add = (text, chosen) => packMenu.Items.Add(text, null, chosen);
            if (own) add("Edit pack...", delegate { if (files) EditFilePack(true); else EditPack(true, true); });
            if (!original) add("Customize...", delegate { if (files) EditFilePack(false); else EditPack(true, false); });
            if (own) add("Export ZIP...", delegate { ExportPack(pack); });
            if (!original && CanRestore(files)) add(files ? "Restore file icons..." : "Restore app defaults...", async delegate { if (files) await ChangeFileIcons(true); else await RestoreIcons(); });
            if (!original) { add("Remove pack...", async delegate { await RemovePack(pack); }); packMenu.Items.Add(new ToolStripSeparator()); }
            add("New pack...", delegate { EditPack(false, false); });
            ToolStripMenuItem import = new ToolStripMenuItem("Import...");
            import.DropDownItems.Add("From ZIP...", null, delegate { ImportPack(true); });
            import.DropDownItems.Add("From folder...", null, delegate { ImportPack(false); });
            ((ToolStripDropDownMenu)import.DropDown).ShowImageMargin = false;
            packMenu.Items.Add(import);
            ExplainMenu(packMenu);
            if (appearancePalette != null) AppAppearance.ApplyMenu(packMenu, appearancePalette);
        }
        // at: where the list was clicked. Without it the menu opens under the button, with their right edges in line. Opened with
        // the keyboard its first item is chosen.
        void ShowPackMenu(bool files, Point? at, bool keyboard)
        {
            packMenu.Close();
            if (busy || !Enabled || catalog == null || PackListOpen) return;
            BuildPackMenu(files);
            Button more = packMenuButton = files ? fileMore : appMore;
            if (at.HasValue) packMenu.Show(files ? fileThemes : themes, at.Value);
            else packMenu.Show(more, new Point(more.Width - packMenu.GetPreferredSize(Size.Empty).Width, more.Height + 2));
            if (keyboard) packMenu.Items[0].Select();
        }
        // The pack an icon picked for one app is saved in: the applied one for a Launcher tile, else the one Manage Icons has
        // selected. A published pack stays as it is, and a new copy of it gets the icon.
        string IconPack(bool onApplied)
        {
            ThemeEntry basis = onApplied ? AppliedPack() : SelectedTheme;
            return basis == null || !basis.Managed ? PackLibrary.FreeName(PackLibrary.CopyName(basis), themes.Items.OfType<ThemeEntry>().Concat(fileThemes.Items.OfType<ThemeEntry>()).Where(theme => theme.Managed).Select(theme => theme.Name)) : basis.Name;
        }
        string IconPickerTitle(string application, bool onApplied)
        {
            return String.Format(onApplied ? Tips.ChangeIconTitle : Tips.EditIconTitle, ChangeTexts.Of(AppNames.Display(application)), IconPack(onApplied));
        }
        // applyNow: the icon was chosen on a Launcher tile, and goes onto that app's shortcuts at once. In the pack preview
        // of Manage Icons it is saved in the pack that is looked at, and Apply icons puts it to use.
        async Task ChooseAppIcon(AppEntry target, bool applyNow = false)
        {
            if (busy || !PackLibrary.Applications.Contains(target.Application) || (!applyNow && !await IconsDone())) return;
            using (OpenFileDialog picker = new OpenFileDialog { Title = IconPickerTitle(target.Application, applyNow), Filter = "Icon artwork (*.svg;*.png;*.ico;*.webp)|*.svg;*.png;*.ico;*.webp", CheckFileExists = true, Multiselect = false, RestoreDirectory = true }) {
                choosingIcon = applyNow; Task change = null;
                if (applyNow && iconWorker == null) iconWorker = ReadyFor(target.Application);
                // Windows holds the window for up to a second while its dialog goes. The tile has the image before that (TakePlace).
                if (applyNow) picker.FileOk += delegate { change = ChangeTile(target, picker.FileName); };
                try { if (picker.ShowDialog(this) == DialogResult.OK) await (change ?? ChangeAppIconAndApply(target, picker.FileName, applyNow)); }
                finally { choosingIcon = false; LetIconWorkerGo(); }
            }
        }
        // On the Launcher the icon is saved in the pack that it shows, which is the one that is applied, and not in the one Manage Icons has
        // selected. With the original icons applied it starts a pack of the user's own (ChangeTile).
        internal async Task ChangeAppIconAndApply(AppEntry target, string path, bool applyNow)
        {
            if (applyNow) { await ChangeTile(target, path); return; }
            try { await ChangeAppIcon(target, path); }
            catch (Exception error) { NoteWebPFailure(error); Report(error); }
        }
        // The icon in the pack Manage Icons has selected: Apply icons puts it to use.
        async Task ChangeAppIcon(AppEntry target, string path)
        {
            if (!await IconsDone() || busy) return;
            ThemeEntry basis = SelectedTheme;
            SetBusy(true, "Saving icon for " + AppNames.Display(target.Application) + "...");
            try {
                ThemeEntry saved = await SavePack(() => library.ReplaceAppIcon(basis, target.Application, path));
                // A freshly chosen image replaces this app's remembered default
                // preview, while unrelated apps and shortcut files stay intact.
                HashSet<string> shortcuts = new HashSet<string>(catalog.Apps.Where(app => app.Application == target.Application).Select(app => app.Shortcut), StringComparer.OrdinalIgnoreCase);
                preferences.DefaultShortcuts = (preferences.DefaultShortcuts ?? new string[0]).Where(shortcut => !shortcuts.Contains(shortcut)).ToArray();
                bool filesUsePack = SelectedFileTheme != null && SelectedFileTheme.Managed && SelectedFileTheme.LibraryId == saved.LibraryId;
                ReloadPacks(saved.Id, filesUsePack ? saved.Id : null);
                RemoveUnusedArtwork(); PackArtworkChanged();
                status.Text = "Saved " + AppNames.Display(target.Application) + " icon in " + saved.Name + "." + StillLeftOut(saved) + NotCopied(basis, saved) + " Choose Apply icons to change Windows shortcuts.";
            }
            finally { SetBusy(false, null); }
        }
        // A personal copy of a published pack has none of the items whose artwork could not be used there.
        static string NotCopied(ThemeEntry basis, ThemeEntry saved)
        {
            if (basis == null || basis.Managed || basis.LeftOut == null) return "";
            HashSet<string> has = new HashSet<string>(saved.Icons.Select(icon => icon.Application).Concat((saved.FileIcons ?? new Dictionary<string, string>()).Keys)
                .Concat((saved.UnlistedFileIcons ?? new Dictionary<string, string>()).Keys.Select(PackLibrary.UnlistedKey)));
            LeftOutItem[] items = basis.LeftOut.Where(item => !has.Contains(item.Key)).ToArray();
            return items.Length == 0 ? "" : " Not in it: " + Names(items) + ". " + items[0].Reason;
        }
        async void ImportPack(bool zip)
        {
            if (!await IconsDone() || busy) return;
            string source = null;
            if (zip) using (OpenFileDialog picker = new OpenFileDialog { Title = "Import icon pack", Filter = "Icon pack ZIP (*.zip)|*.zip" }) { if (picker.ShowDialog(this) == DialogResult.OK) source = picker.FileName; }
            else using (FolderBrowserDialog picker = new FolderBrowserDialog { Description = "Choose a folder with an icon pack.", ShowNewFolderButton = false }) { if (picker.ShowDialog(this) == DialogResult.OK) source = picker.SelectedPath; }
            if (source == null) return;
            await ImportPackFrom(source);
        }
        // Away from the window: a pack is saved, and its artwork, all of it in new files, decoded for the grids that show it next.
        Task<ThemeEntry> SavePack(Func<ThemeEntry> save)
        {
            int size = preferences.IconSize; ThumbnailCache cache = thumbnails;
            return Task.Run(() => { ThemeEntry pack = save(); DecodeAhead(() => PackRequests(pack, new AppEntry[0]).Concat(FileRequests(pack)), size, cache); return pack; });
        }
        async Task ImportPackFrom(string source)
        {
            SetBusy(true, "Importing icon pack...");
            try { ThemeEntry added = await SavePack(() => library.Import(source)); ShowSavedPack(added); }
            // A pack whose WebP this PC can't read offers WebP support beside the status line.
            catch (Exception error) { NoteWebPFailure(error); Report(error); }
            finally { SetBusy(false, null); }
        }
        async void ExportPack(ThemeEntry selected)
        {
            if (selected == null || !selected.Managed || !await IconsDone() || busy) return;
            selected = AsItIs(selected);
            string destination;
            string filename = new string(selected.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).TrimEnd(' ', '.');
            using (SaveFileDialog picker = new SaveFileDialog { Title = "Export icon pack", Filter = "Icon pack ZIP (*.zip)|*.zip", DefaultExt = "zip", AddExtension = true, OverwritePrompt = true, FileName = filename + ".zip" }) {
                if (picker.ShowDialog(this) != DialogResult.OK) return; destination = picker.FileName;
            }
            SetBusy(true, "Exporting icon pack...");
            try { await Task.Run(() => library.Export(selected, destination, true)); status.Text = "Exported " + selected.Name + "."; }
            // The export looks at every image in full. What it found lost is marked in the lists and in the editor from here on.
            catch (Exception error) { Report(error); if (!IsDisposed && !Disposing) ReloadPacks(null, null); }
            finally { SetBusy(false, null); }
        }
        // A personal pack that got an icon since a menu was made for it has another revision now.
        ThemeEntry AsItIs(ThemeEntry pack) { return !pack.Managed ? pack : themes.Items.OfType<ThemeEntry>().Concat(fileThemes.Items.OfType<ThemeEntry>()).FirstOrDefault(one => one.Managed && one.LibraryId == pack.LibraryId) ?? pack; }
        async void EditPack(bool useSelected, bool edit)
        {
            if (!await IconsDone() || busy || (useSelected && (SelectedTheme == null || SelectedTheme.IsDefault)) || (edit && !SelectedTheme.Managed)) return;
            string before = status.Text;
            SetBusy(true, "Editing icon pack...");
            try {
                using (PackEditor editor = new PackEditor(library, useSelected ? SelectedTheme : null, edit, OtherAppNames(useSelected ? SelectedTheme : null))) {
                    ApplyDialogAppearance(editor);
                    ThemeEntry basis = useSelected ? SelectedTheme : null;
                    if (editor.ShowDialog(this) == DialogResult.OK) { ShowSavedPack(editor.Saved); status.Text += NotCopied(basis, editor.Saved); }
                    // The editor named a WebP this PC can't read: WebP support is offered beside the status line.
                    else { status.Text = before; NoteWebPFailure(editor.LastError); }
                }
            }
            catch (Exception error) { Report(error); }
            finally { SetBusy(false, null); }
        }
        // Remove pack... in a list's menu. A published pack downloaded to this PC asks whether to clear only its local
        // copy, so it stays listed and downloads again when chosen, or also to take it off the list. The applied app pack's
        // copy stays: BetterIcon puts icons back after app updates, and gives new apps the pack, from its files. A personal
        // pack, and a published one with nothing downloaded, has one choice: off the list.
        async Task RemovePack(ThemeEntry selected)
        {
            if (selected == null || selected.IsDefault || !await IconsDone() || busy) return;
            selected = AsItIs(selected);
            string title = "Remove " + selected.PackTitle + "?";
            // One pack can hold both kinds of artwork; removing it takes it out of both lists.
            bool both = selected.OffersAppIcons && selected.OffersFileIcons;
            string leaves = both ? " It leaves both the app and the file type list." : "";
            bool local = !selected.Managed && (selected.Downloaded || selected.UpdateAvailable);
            if (!local) {
                string note = selected.Managed ? "Applied icons keep their artwork. Its images are deleted from this PC once nothing uses them. Export the pack first if you want to keep it."
                    : "Take this pack off the list. Show again in Settings brings it back.";
                if (AppAppearance.Choose(this, title, note + leaves, appearancePalette, new[] { "Remove pack" }, new[] { Tips.RemovePack }) == 0) HidePack(selected, "Pack removed.");
                return;
            }
            if (catalog != null && catalog.CurrentPackId(preferences.AppliedTheme) == selected.Id) {
                string note = selected.PackTitle + " is in use. BetterIcon keeps its files to put your icons back after app updates, so its local copy can't be cleared. "
                    + "Apply another pack or restore the original icons first. You can still take it off the list; its files stay.";
                if (AppAppearance.Choose(this, title, note + leaves, appearancePalette, new[] { "Remove from list" },
                    new[] { "Take the pack off the list and keep its files. Show again in Settings brings it back." }) == 0)
                    HidePack(selected, "Pack removed from the list. Its files stay while it is in use.");
                return;
            }
            if (selected.Withdrawn) {
                // The pack list no longer names it: clearing its copy takes it off the list, and it cannot come back.
                const string note = "It is no longer in the pack list, so it can't be downloaded again. Its downloaded files are deleted. Icons you applied stay as they are.";
                if (AppAppearance.Choose(this, title, note + leaves, appearancePalette, new[] { "Remove pack" }, new[] { Tips.RemovePack }) == 0) await ClearDownloadedPack(selected);
                return;
            }
            string question = "Clear local copy deletes its downloaded files. The pack stays in the list and downloads again when you choose it. "
                + "Remove from list deletes them too and takes the pack off the list until you choose Show again in Settings. Icons you applied stay as they are."
                + (both ? " The pack is in both the app and the file type list." : "");
            int choice = AppAppearance.Choose(this, title, question, appearancePalette, new[] { "Clear local copy", "Remove from list" },
                new[] { Tips.ClearLocal, Tips.RemoveFromList });
            if (choice < 0 || !await ClearDownloadedPack(selected)) return;
            if (choice == 1) HidePack(selected, "Pack removed from the list, and its local copy deleted.");
        }
        void HidePack(ThemeEntry selected, string done)
        {
            try {
                library.Remove(selected);
                if (preferences.FileTheme == selected.Id) preferences.FileTheme = null;
                ReloadLibrary(null); status.Text = done;
                if (selected.Managed) RemoveUnusedArtwork();
            }
            catch (Exception error) { Report(error); }
        }
        // Deletes a published pack's downloaded files with their record, so the pack is listed as
        // Download again. A list that shows the pack moves to the original icons first: its preview reads the files that go,
        // and a chosen pack that is not on this PC would download again at the next start. Answers whether it was cleared.
        async Task<bool> ClearDownloadedPack(ThemeEntry pack)
        {
            string name = pack.DisplayName;
            if (SelectedTheme != null && SelectedTheme.Id == pack.Id) preferences.Theme = ThemeEntry.DefaultThemeId;
            if (preferences.FileTheme == pack.Id) preferences.FileTheme = null;
            int left;
            SetBusy(true, "Clearing the local copy of " + name + "...");
            try {
                left = await Task.Run(() => worker.Packs().Clear(pack.Id));
            }
            catch (Exception error) { if (!IsDisposed && !Disposing) { SetBusy(false, null); Report(error); } return false; }
            if (IsDisposed || Disposing) return false;
            SetBusy(false, null);
            await ReadCatalog();
            string chosen = SelectedTheme == null || SelectedTheme.Id == pack.Id ? ThemeEntry.DefaultThemeId : SelectedTheme.Id;
            ReloadPacks(chosen, preferences.FileTheme);
            SavePreferences();
            // A pack the pack list no longer names is gone from the list with its copy.
            bool gone = catalog != null && catalog.Themes != null && !catalog.Themes.Any(theme => theme.Id == pack.Id);
            status.Text = left > 0
                ? "Some of " + ChangeTexts.Of(name) + " files are open in another program, so part of its local copy stays. Close them and clear the pack again."
                : gone ? "Removed " + name + " and deleted its local copy. It is no longer in the pack list."
                : "Cleared the local copy of " + name + ". It downloads again when you choose it.";
            return true;
        }
        async void EditFilePack(bool edit)
        {
            if (!await IconsDone()) return;
            ThemeEntry selected = SelectedFileTheme;
            if (busy || selected == null || (edit && !selected.Managed)) return;
            string before = status.Text;
            SetBusy(true, "Editing icon pack...");
            try {
                using (PackEditor editor = new PackEditor(library, selected, edit, OtherAppNames(selected))) {
                    ApplyDialogAppearance(editor);
                    if (editor.ShowDialog(this) == DialogResult.OK) { ShowSavedPack(editor.Saved, true); status.Text += NotCopied(selected, editor.Saved); }
                    else { status.Text = before; NoteWebPFailure(editor.LastError); }
                }
            }
            catch (Exception error) { Report(error); }
            finally { SetBusy(false, null); }
        }
    }
}
