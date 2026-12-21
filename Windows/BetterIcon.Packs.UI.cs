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
        readonly Dictionary<string, string> files = new Dictionary<string, string>();
        readonly HashSet<string> lost = new HashSet<string>();
        public ThemeEntry Saved { get; private set; }
        // Why the last save failed, or null.
        public Exception LastError { get; private set; }
        public PackEditor(PackLibrary library, ThemeEntry basis, bool edit)
        {
            Text = edit ? "Edit icon pack" : "Create icon pack"; Font = new Font("Segoe UI", 10F);
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(730, 600); MinimumSize = new Size(660, 480); MinimizeBox = MaximizeBox = false;
            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1, RowCount = 6 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 43)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 45)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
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
            // Art for apps beyond ArtCraft's that are not added on this PC has no row. It goes into the saved pack as it is, so a
            // copy of a pack keeps it for whoever has those apps.
            if (basis != null && !basis.IsDefault) {
                foreach (var art in (basis.BeyondIcons ?? new Dictionary<string, string>()).Where(art => !String.IsNullOrEmpty(art.Value) && File.Exists(art.Value))) files[art.Key] = art.Value;
                foreach (var art in (basis.BeyondFileIcons ?? new Dictionary<string, string>()).Where(art => !String.IsNullOrEmpty(art.Value) && File.Exists(art.Value))) files[PackLibrary.UnlistedKey(art.Key)] = art.Value;
            }
            // A personal pack's image that is gone or damaged is to be chosen again. Its item stays in the pack until it is, or until
            // its row is cleared. Each row is tagged with its item's key.
            if (basis != null && basis.Managed) lost.UnionWith(basis.Lost);
            string[] damaged = basis == null || basis.Managed ? new string[0] : basis.Lost;
            Func<string, string> artwork = key => files.ContainsKey(key) ? Path.GetFileName(files[key]) : lost.Contains(key) ? "Missing. Choose it again." : damaged.Contains(key) ? "Can't be used in " + basis.PackTitle : "Not assigned";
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
            grid.CellContentClick += delegate(object sender, DataGridViewCellEventArgs e) {
                if (e.RowIndex < 0) return;
                string item = (string)grid.Rows[e.RowIndex].Tag;
                if (e.ColumnIndex == 2) using (OpenFileDialog picker = new OpenFileDialog { Title = "Icon for " + (item.StartsWith(".", StringComparison.Ordinal) ? item : ((string)grid.Rows[e.RowIndex].Cells[0].Value).Replace("Other ", "other ")), Filter = "Icon artwork (*.svg;*.png;*.ico;*.webp)|*.svg;*.png;*.ico;*.webp", CheckFileExists = true }) {
                    if (picker.ShowDialog(this) == DialogResult.OK) { files[item] = picker.FileName; grid.Rows[e.RowIndex].Cells[1].Value = Path.GetFileName(picker.FileName); }
                }
                if (e.ColumnIndex == 3) { files.Remove(item); lost.Remove(item); grid.Rows[e.RowIndex].Cells[1].Value = "Not assigned"; }
            };
            layout.Controls.Add(grid, 0, 3);
            Label error = new Label { Dock = DockStyle.Fill, ForeColor = Color.Firebrick, Tag = "ErrorText" }; layout.Controls.Add(error, 0, 4);
            // The note and a message get the height their lines take, which the display's scaling makes more.
            float noteHeight = layout.RowStyles[2].Height, errorHeight = layout.RowStyles[4].Height;
            Action fit = delegate {
                int width = layout.ClientSize.Width - layout.Padding.Horizontal - note.Margin.Horizontal;
                if (width <= 0) return;
                layout.RowStyles[2].Height = Math.Max(noteHeight, note.GetPreferredSize(new Size(width, 0)).Height + 6);
                layout.RowStyles[4].Height = Math.Max(errorHeight, error.GetPreferredSize(new Size(width, 0)).Height + 6);
            };
            layout.SizeChanged += delegate { fit(); }; error.TextChanged += delegate { fit(); }; Load += delegate { fit(); };
            FlowLayoutPanel buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            Button cancel = new Button { Text = "Cancel", Width = 100, Height = 32, DialogResult = DialogResult.Cancel };
            Button save = new Button { Text = "Save pack", Width = 120, Height = 32, Tag = "PrimaryAction" };
            save.Click += async delegate {
                // The keys go back to the field they were in when the pack can't be saved, and to the name after a click on Save.
                Control held = ActiveControl == null || ActiveControl == save ? packName : ActiveControl;
                save.Enabled = cancel.Enabled = grid.Enabled = packName.Enabled = packAuthor.Enabled = ControlBox = false;
                try {
                    string name = packName.Text, author = packAuthor.Text; Dictionary<string, string> chosen = new Dictionary<string, string>(files); string[] missing = lost.ToArray();
                    Saved = await Task.Run(() => library.Save(name, chosen, edit ? basis.LibraryId : null, author, missing)); DialogResult = DialogResult.OK; Close();
                }
                catch (Exception failure) { LastError = failure; error.Text = failure.Message; }
                finally {
                    save.Enabled = cancel.Enabled = grid.Enabled = packName.Enabled = packAuthor.Enabled = ControlBox = true;
                    if (DialogResult != DialogResult.OK && held.CanFocus) held.Focus();
                }
            };
            buttons.Controls.Add(cancel); buttons.Controls.Add(save); layout.Controls.Add(buttons, 0, 5);
            ToolTip tips = new ToolTip(); Disposed += delegate { tips.Dispose(); };
            tips.SetToolTip(packName, "The name your pack has in the lists.");
            tips.SetToolTip(packAuthor, "Who made the pack. It shows after the pack name.");
            tips.SetToolTip(grid, "Click Choose... to pick an SVG, PNG, ICO or WebP image for an app or file type, or Clear to leave it out so it keeps its original icon.");
            tips.SetToolTip(cancel, "Close without saving.");
            tips.SetToolTip(save, "Save the pack. It doesn't change any icons until you apply it.");
            Controls.Add(layout); AcceptButton = save; CancelButton = cancel;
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

    // Consume editing commands before the popup's Escape/navigation handling.
    public sealed class IconSizeTextBox : TextBox
    {
        public event Action CommitRequested, CancelRequested;
        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (keyData == Keys.Enter) { if (CommitRequested != null) CommitRequested(); return true; }
            if (keyData == Keys.Escape) { if (CancelRequested != null) CancelRequested(); return true; }
            return base.ProcessCmdKey(ref message, keyData);
        }
    }

    // Four buttons that share one row. They take equal shares while every label fits, then
    // shares in proportion to their labels, then less padding, and two rows of two before
    // any label is cut off.
    sealed class ButtonRow
    {
        const int Roomy = 10, Tight = 5;
        readonly TableLayoutPanel table;
        readonly Button[] row, grid;
        readonly int group;
        readonly HashSet<Button> hidden = new HashSet<Button>();
        string arrangement;

        // row lists the buttons left to right. grid lists them row by row for two rows of two.
        // group is 2 when each pair keeps half the width, or 4 when all four share it.
        public ButtonRow(TableLayoutPanel table, Button[] row, Button[] grid, int group)
        {
            this.table = table; this.row = row; this.grid = grid; this.group = group;
            foreach (Button button in row) table.Controls.Add(button);
            Arrange(1 << 20);
        }
        public void Show(Button button, bool visible)
        {
            if (visible) hidden.Remove(button); else hidden.Add(button);
            button.Visible = visible;
        }
        // Shares in proportion to each label within its group. False when a group does not fit.
        bool Proportional(int[] needed, int width, float[] share)
        {
            for (int start = 0; start < 4; start += group) {
                int total = 0;
                for (int i = start; i < start + group; i++) total += needed[i];
                if (total > width * group / 4) return false;
                for (int i = start; i < start + group; i++)
                    if (needed[i] > 0 && needed[i ^ 1] > 0) share[i] = 25F * group * needed[i] / total;
                    else if (needed[i] > 0) share[i] = share[i ^ 1] = 12.5F * group * needed[i] / total;
            }
            return true;
        }
        public void Arrange(int width)
        {
            // The width each button needs with its normal padding, margins included.
            int[] needed = row.Select(button => hidden.Contains(button) ? 0 : button.GetPreferredSize(Size.Empty).Width - button.Padding.Horizontal + 2 * Roomy + button.Margin.Horizontal).ToArray();
            float[] share = { 25, 25, 25, 25 };
            int padding = Roomy;
            bool equal = true, oneRow = true;
            for (int i = 0; i < 4; i++)
                // A button whose partner is hidden takes both of their places.
                if (needed[i] > (needed[i ^ 1] == 0 ? width / 2 : width / 4)) equal = false;
            if (!equal && !Proportional(needed, width, share)) {
                padding = Tight;
                if (!Proportional(needed.Select(value => value == 0 ? 0 : value - 2 * (Roomy - Tight)).ToArray(), width, share)) { oneRow = false; padding = Roomy; }
            }
            int columns = oneRow ? 4 : 2, rows = oneRow ? 1 : 2;
            if (!oneRow) share = new float[] { 50, 50 };
            string next = padding + " " + String.Join(" ", share.Select(value => value.ToString("0.##", CultureInfo.InvariantCulture))) + " " + String.Join("", needed.Select(value => value == 0 ? "0" : "1"));
            if (next == arrangement) return;
            arrangement = next;
            table.SuspendLayout();
            try {
                Button[] order = oneRow ? row : grid;
                foreach (Button button in order) table.SetColumnSpan(button, 1);
                table.ColumnCount = Math.Max(table.ColumnCount, columns); table.RowCount = Math.Max(table.RowCount, rows);
                for (int i = 0; i < order.Length; i++) {
                    table.SetCellPosition(order[i], new TableLayoutPanelCellPosition(i % columns, i / columns));
                    // A second row sits a little below the first.
                    order[i].Margin = new Padding(order[i].Margin.Left, i >= columns ? 6 : 0, order[i].Margin.Right, 0);
                    order[i].Padding = new Padding(padding, order[i].Padding.Top, padding, order[i].Padding.Bottom);
                }
                table.ColumnCount = columns; table.RowCount = rows;
                table.ColumnStyles.Clear(); table.RowStyles.Clear();
                foreach (float value in share) table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, value));
                for (int i = 0; i < rows; i++) table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                if (oneRow) for (int i = 0; i < 4; i++) if (needed[i] > 0 && needed[i ^ 1] == 0) table.SetColumnSpan(row[i], 2);
            }
            finally { table.ResumeLayout(); }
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
            public const string LauncherTab = "Your installed ArtCraft apps. Click one to open it, or type the start of its name and press Enter.";
            public const string ManageTab = "Choose icon packs for your apps and files, apply them, or put the original icons back.";
            public const string AppPack = "The icons your apps get from Apply icons. Click to choose another pack; hover a name to see sample icons. Right-click for more.";
            public const string FilePack = "The icons your files get from Apply file icons. Click to choose another pack; hover a name to see sample icons. Right-click for more.";
            public const string Refresh = "Check for new icon packs and for updates to the packs you have.";
            public const string Import = "Add an icon pack from a ZIP file or a folder of artwork.";
            public const string NewPack = "Make your own icon pack from your own artwork.";
            public const string RemoveApp = "Remove the chosen app pack. For a downloaded pack you choose: clear only its local copy, or also take it off the list. A pack you made is deleted. Icons you applied stay.";
            public const string RemoveFile = "Remove the chosen file type pack. For a downloaded pack you choose: clear only its local copy, or also take it off the list. A pack you made is deleted. Icons you applied stay.";
            public const string ClearLocal = "Delete the pack's downloaded files from this PC. It stays in the list and downloads again when you choose it.";
            public const string RemoveFromList = "Delete the pack's downloaded files and take it off the list. Restore built-in packs brings it back.";
            public const string Names = "Show each app's name under its icon in the Launcher.";
            public const string Size = "How large the app icons are in the Launcher. Ctrl and the mouse wheel over the icons change it too.";
            public const string SizeValue = "Type an exact icon size in pixels, then press Enter.";
            public const string Reset = "Set the Launcher icons back to their default size.";
            public const string Apply = "Give your apps the chosen pack's icons. You see the list before anything changes.";
            public const string ApplyDefaults = "Put every app's original icon back. You see the list before anything changes.";
            public const string Restore = "Put your apps' original icons back. You see the list before anything changes.";
            public const string ApplyFiles = "Give your files the chosen file type pack's icons. You see the list before anything changes.";
            public const string RestoreOriginalFiles = "Put your files' original icons back. You see the list before anything changes.";
            public const string AppTile = "Click to open. Right-click to choose its icon or restore its default.";
            public const string PreviewTile = "Right-click to choose this app's icon or restore its default.";
            public const string DevTile = "Click to open. A developer build shows the applied pack's icon for its app.";
            public static readonly Dictionary<string, string> Menu = new Dictionary<string, string>(StringComparer.Ordinal) {
                { "Open BetterIcon", "Open the BetterIcon window." },
                { "Launch an ArtCraft app", "Open one of your installed ArtCraft apps." },
                { "Manage Icons...", "Open the Manage Icons tab." },
                { SettingsTexts.MenuItem, "Open BetterIcon's settings: " + SettingsTexts.LinkTip },
                { "Exit BetterIcon", "Close BetterIcon. Applied icons stay, but they are not put back after app updates until BetterIcon runs again." },
                { "From ZIP...", "Add a pack from a ZIP file." },
                { "From folder...", "Add a pack from a folder of artwork." },
                { "Customize...", "Make your own copy of this pack, then change any of its icons." },
                { "Edit pack...", "Change the name, author or artwork of this pack you made." },
                { "Export ZIP...", "Save this pack you made as a ZIP file to share or keep." },
                { "Restore built-in packs", "Bring back the published packs you removed." },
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
            appearanceTips.SetToolTip(themes, Tips.AppPack); appearanceTips.SetToolTip(fileThemes, Tips.FilePack);
            appearanceTips.SetToolTip(refreshPacksButton, Tips.Refresh);
            appearanceTips.SetToolTip(removePackButton, Tips.RemoveApp); appearanceTips.SetToolTip(removeFilePackButton, Tips.RemoveFile);
            appearanceTips.SetToolTip(showAppNames, Tips.Names);
            appearanceTips.SetToolTip(iconSizeSlider, Tips.Size); appearanceTips.SetToolTip(iconSizeValue, Tips.SizeValue);
            appearanceTips.SetToolTip(resetIconSize, Tips.Reset);
            appearanceTips.SetToolTip(restore, Tips.Restore); appearanceTips.SetToolTip(restoreFiles, Tips.RestoreOriginalFiles);
            ExplainActionButtons();
            foreach (ContextMenuStrip menu in new[] { importPackMenu, managePackMenu, manageFilePackMenu }) ExplainMenu(menu);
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
        readonly ContextMenuStrip importPackMenu = new ContextMenuStrip(), managePackMenu = new ContextMenuStrip(), manageFilePackMenu = new ContextMenuStrip();
        readonly Label packDetails = new Label(), filePackDetails = new Label();
        readonly Button applyFiles = new Button(), restoreFiles = new Button();
        readonly TrackBar iconSizeSlider = new ThemedTrackBar();
        readonly TextBox iconSizeValue = new IconSizeTextBox();
        readonly Button resetIconSize = new Button();
        readonly CheckBox showAppNames = new CheckBox();
        readonly Button removePackButton = new Button(), removeFilePackButton = new Button();
        readonly Button refreshPacksButton = new Button();
        readonly LinkLabel appVersion = new LinkLabel();
        readonly string fullVersion = "Better Icon for ArtCraft version " + typeof(LauncherForm).Assembly.GetName().Version.ToString(3);
        bool arrangingManageIcons;
        ButtonRow packActionRow, applyActionRow;
        int buttonRowWidth = 1 << 20;
        readonly List<Button> packButtons = new List<Button>();
        int iconWheelDelta;
        PackLibrary library;
        ThemeEntry[] bundledThemes = new ThemeEntry[0];
        bool fillingThemes, fillingFileThemes;
        const string OriginalFileIcons = "Original file icons";
        bool sliderAlignmentQueued;
        [StructLayout(LayoutKind.Sequential)] struct TrackbarRect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll", EntryPoint = "SendMessageW")] static extern IntPtr SendTrackbarRect(IntPtr window, int message, IntPtr wParam, ref TrackbarRect rect);
        // The native channel sits above the middle of the trackbar and its pointed thumb hangs below it, at sizes that
        // follow the DPI. Once the row is laid out, the slider is placed from its own channel and thumb, so that their
        // shared middle is on the middle of the row's text at any DPI, not only at the one a fixed margin suits.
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
            TrackbarRect channel = new TrackbarRect(), thumb = new TrackbarRect();
            SendTrackbarRect(iconSizeSlider.Handle, 0x041A, IntPtr.Zero, ref channel); // TBM_GETCHANNELRECT
            SendTrackbarRect(iconSizeSlider.Handle, 0x0419, IntPtr.Zero, ref thumb);   // TBM_GETTHUMBRECT
            if (channel.Bottom <= channel.Top || thumb.Bottom <= thumb.Top) return;
            // The middles of the label, the number and its unit, and Reset, as the row lays them out.
            var middles = new List<double>();
            foreach (Control peer in row.Controls) {
                if (peer == iconSizeSlider || !peer.Visible) continue;
                if (peer is TableLayoutPanel) foreach (Control inner in peer.Controls) middles.Add(peer.Top + inner.Top + inner.Height / 2.0);
                else middles.Add(peer.Top + peer.Height / 2.0);
            }
            if (middles.Count == 0) return;
            double inside = (channel.Top + channel.Bottom + thumb.Top + thumb.Bottom) / 4.0;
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
        // Manage Icons' controls get their windows, and their places at the size the tab will have, shortly after
        // BetterIcon's window first shows on the Launcher, not at the first switch to the tab, which then takes as
        // long as every later one.
        System.Windows.Forms.Timer manageReady;
        void PrepareManageIcons()
        {
            if (manageReady != null || !IsHandleCreated) return;
            manageReady = new System.Windows.Forms.Timer { Interval = 400 };
            manageReady.Tick += delegate {
                if (IsDisposed || !IsHandleCreated) { manageReady.Stop(); return; }
                if (busy || !Visible) return;
                manageReady.Stop();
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
            manageReady.Start();
        }
        static void CreateWindows(Control control)
        {
            IntPtr created = control.Handle;
            foreach (Control child in control.Controls) CreateWindows(child);
        }

        Button PackButton(string text, int width, Action action)
        {
            Button button = Button(text, width); button.Click += delegate { action(); }; packButtons.Add(button); return button;
        }
        // True while the slider's thumb is held and the grids show the artwork they had, larger artwork still unread.
        bool iconSizeDragged;
        int iconSizeBeforeDrag;
        void ChangeIconSize()
        {
            int previous = preferences.IconSize;
            preferences.IconSize = iconSizeSlider.Value;
            SyncIconSizeValue();
            // While the thumb is dragged the grids follow at once with the artwork they have. Larger artwork is read, and
            // the size saved, when it is let go.
            bool dragging = iconSizeSlider.Capture && Control.MouseButtons != MouseButtons.None;
            if (dragging && !iconSizeDragged) iconSizeBeforeDrag = previous;
            if (!ResizeAllIcons(previous, dragging)) return;
            // Show the new size now. A turning wheel or a dragged thumb keeps sending messages, and a paint waits behind them.
            apps.Update(); packPreview.Update(); filePreview.Update();
            iconSizeDragged = dragging;
            if (!dragging) SaveIconSize();
        }
        void FinishIconSizeDrag()
        {
            if (!iconSizeDragged || IsDisposed || Disposing) return;
            iconSizeDragged = false;
            if (ResizeAllIcons(iconSizeBeforeDrag, false)) SaveIconSize();
        }
        bool ResizeAllIcons(int previous, bool keepArtwork)
        {
            try { ResizeAppIcons(keepArtwork); ResizePackIcons(keepArtwork); ResizeFileIcons(keepArtwork); return true; }
            catch (Exception error) {
                if (!(error is OutOfMemoryException) && !(error is System.Runtime.InteropServices.ExternalException)) throw;
                previous = Math.Min(previous, iconSizeSlider.Maximum);
                preferences.IconSize = previous; iconSizeSlider.Value = previous;
                status.Text = "Could not display that size. Try a smaller size."; return false;
            }
        }
        void SaveIconSize()
        {
            try { WritePreferences(); status.Text = "Launcher icon size saved."; }
            catch (IOException) { status.Text = "Launcher icon size changed for this session, but could not be saved."; }
            catch (UnauthorizedAccessException) { status.Text = "Launcher icon size changed for this session, but could not be saved."; }
        }
        void SyncIconSizeValue(bool redrawn = false)
        {
            // A size being typed is left alone when packs that arrive draw the page again.
            if (!redrawn || !iconSizeValue.Focused || !iconSizeValue.Modified) iconSizeValue.Text = iconSizeSlider.Value.ToString(CultureInfo.InvariantCulture);
            iconSizeValue.AccessibleDescription = "Enter a whole number from " + iconSizeSlider.Minimum + " to " + iconSizeSlider.Maximum + " pixels. Enter applies; Escape cancels. Updates both tabs.";
        }
        void CommitIconSizeValue()
        {
            if (busy || !iconSizeValue.Enabled) { SyncIconSizeValue(); return; }
            int requested;
            if (!Int32.TryParse(iconSizeValue.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out requested)) {
                SyncIconSizeValue();
                status.Text = "Enter a whole number from " + iconSizeSlider.Minimum + " to " + iconSizeSlider.Maximum + " px.";
            }
            else {
                int value = Math.Max(iconSizeSlider.Minimum, Math.Min(iconSizeSlider.Maximum, requested));
                if (iconSizeSlider.Value != value) iconSizeSlider.Value = value;
                else { SyncIconSizeValue(); status.Text = "Launcher icon size: " + value + " px."; }
            }
            if (iconSizeValue.Focused) iconSizeValue.SelectAll();
        }
        void CancelIconSizeValue() { SyncIconSizeValue(); iconSizeValue.SelectAll(); }
        void ChangeAppNames()
        {
            preferences.ShowAppNames = showAppNames.Checked;
            apps.ShowAppNames = packPreview.ShowAppNames = filePreview.ShowAppNames = preferences.ShowAppNames;
            LayoutManageIcons();
            try { WritePreferences(); status.Text = "App name visibility saved."; }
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
        // Return held down on Apply icons... would press the first button of each dialog that opens then, through to the end of
        // the review. It answers only what was there as it was pressed.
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
        static TableLayoutPanel SettingsTable(int columns)
        {
            return new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = columns, Margin = Padding.Empty };
        }
        static void SettingsRow(TableLayoutPanel table, Control control)
        {
            int row = table.RowCount++;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize)); table.Controls.Add(control, 0, row);
        }
        TableLayoutPanel SettingsSection(string name, string title)
        {
            TableLayoutPanel section = SettingsTable(1); section.Name = name; section.BackColor = Color.White;
            section.Padding = new Padding(14); section.Margin = new Padding(0, 0, 0, 12);
            SettingsRow(section, new Label { Text = title, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 0, 0, 10) });
            SettingsRow(settingsContent, section); return section;
        }
        static void SettingsButton(Button button)
        {
            button.AutoSize = true; button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            button.MinimumSize = new Size(0, 32); button.Padding = new Padding(10, 3, 10, 3);
            button.Dock = DockStyle.Fill; button.Margin = new Padding(4, 0, 4, 0);
        }
        void DrawRefreshPacksButton(object sender, PaintEventArgs e)
        {
            Button button = (Button)sender;
            Color disabled = appearancePalette == null || appearancePalette.HighContrast ? SystemColors.GrayText : appearancePalette.Muted;
            Color color = button.Enabled ? button.ForeColor : disabled;
            float scale = Math.Min(button.ClientSize.Width, button.ClientSize.Height) / 32f;
            Graphics canvas = e.Graphics;
            GraphicsState saved = canvas.Save();
            try {
                canvas.SmoothingMode = SmoothingMode.AntiAlias;
                if (packUpdateCheck != null && packUpdateCheck.Count > 0) {
                    float diameter = Math.Max(5f, 7f * scale);
                    float inset = Math.Max(2f, 2.5f * scale);
                    var badge = new RectangleF(button.ClientSize.Width - inset - diameter, inset, diameter, diameter);
                    Color accentColor = appearancePalette == null ? SystemColors.Highlight : appearancePalette.Accent;
                    using (var fill = new SolidBrush(accentColor)) canvas.FillEllipse(fill, badge);
                    using (var edge = new Pen(button.ForeColor)) canvas.DrawEllipse(edge, badge);
                }
                canvas.TranslateTransform(button.ClientSize.Width / 2f - 12f * scale, button.ClientSize.Height / 2f - 12f * scale);
                canvas.ScaleTransform(scale, scale);
                using (Pen pen = new Pen(color, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) {
                    canvas.DrawLines(pen, new[] { new PointF(4.3f, 10.1f), new PointF(4.3f, 8.8f), new PointF(5f, 7.1f), new PointF(6.8f, 6.4f), new PointF(19.7f, 6.4f) });
                    canvas.DrawLines(pen, new[] { new PointF(15.8f, 3.3f), new PointF(19.7f, 6.4f), new PointF(15.8f, 9.5f) });
                    canvas.DrawLines(pen, new[] { new PointF(19.7f, 13.9f), new PointF(19.7f, 15.2f), new PointF(19f, 16.9f), new PointF(17.2f, 17.6f), new PointF(4.3f, 17.6f) });
                    canvas.DrawLines(pen, new[] { new PointF(8.2f, 14.5f), new PointF(4.3f, 17.6f), new PointF(8.2f, 20.7f) });
                }
            }
            finally { canvas.Restore(saved); }
        }
        // Between the three buttons at the right of the Manage Icons foot.
        const int FooterGap = 8;
        void BuildSettingsPage(bool testing)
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

            TableLayoutPanel packs = SettingsTable(1); packs.Name = "IconPackSection";
            packs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            // App packs and file type packs share one row, with a single refresh for both lists.
            TableLayoutPanel pickerRow = SettingsTable(3);
            pickerRow.Name = "PackPickers"; pickerRow.Margin = new Padding(0, 0, 0, 10);
            pickerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            pickerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            pickerRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            pickerRow.RowCount = 3;
            for (int i = 0; i < 3; i++) pickerRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            pickerRow.Controls.Add(new Label { Text = "App icon pack", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 0, 0, 8) }, 0, 0);
            pickerRow.Controls.Add(new Label { Text = "File type icon pack", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(6, 0, 0, 8) }, 1, 0);
            themes.DropDownStyle = ComboBoxStyle.DropDownList; themes.Dock = DockStyle.Top; themes.Margin = new Padding(0, 0, 6, 5); themes.AccessibleName = "Icon pack";
            themes.AccessibleDescription = "Click a pack or press Enter to load it. Packs marked Download will be fetched. Right-click for pack actions.";
            themes.PackChosen += delegate { SelectPack(); };
            fileThemes.DropDownStyle = ComboBoxStyle.DropDownList; fileThemes.Dock = DockStyle.Top; fileThemes.Margin = new Padding(6, 0, 0, 5); fileThemes.AccessibleName = "File type icon pack";
            fileThemes.AccessibleDescription = "Click a pack or press Enter to load it. Packs marked Download will be fetched. Right-click for pack actions.";
            fileThemes.PackChosen += delegate { SelectFilePack(); };
            refreshPacksButton.Name = "RefreshPacksButton";
            refreshPacksButton.AccessibleName = "Refresh available icon packs";
            refreshPacksButton.Size = new Size(28, themes.Height);
            refreshPacksButton.MinimumSize = new Size(0, themes.Height);
            refreshPacksButton.Dock = DockStyle.Fill; refreshPacksButton.Margin = new Padding(6, 0, 0, 5);
            // The owner-drawn combo can grow when its native handle or font changes.
            themes.SizeChanged += delegate {
                if (refreshPacksButton.MinimumSize.Height != themes.Height)
                    refreshPacksButton.MinimumSize = new Size(0, themes.Height);
            };
            refreshPacksButton.Paint += DrawRefreshPacksButton;
            refreshPacksButton.Click += async delegate { await ReadCatalog(true); await RestoreChosenPacks(); };
            appearanceTips.SetToolTip(refreshPacksButton, Tips.Refresh);
            packButtons.Add(refreshPacksButton);
            pickerRow.Controls.Add(themes, 0, 1);
            pickerRow.Controls.Add(fileThemes, 1, 1);
            pickerRow.Controls.Add(refreshPacksButton, 2, 1);
            foreach (Label details in new[] { packDetails, filePackDetails }) {
                details.AutoSize = false; details.AutoEllipsis = true; details.Height = Font.Height + 4; details.Dock = DockStyle.Top;
            }
            packDetails.Margin = new Padding(0, 0, 6, 0); packDetails.AccessibleName = "App icon pack details";
            filePackDetails.Margin = new Padding(6, 0, 0, 0); filePackDetails.AccessibleName = "File type icon pack details";
            pickerRow.Controls.Add(packDetails, 0, 2);
            pickerRow.Controls.Add(filePackDetails, 1, 2);
            SettingsRow(packs, pickerRow);
            TableLayoutPanel actions = SettingsTable(4); actions.Name = "PackActions"; actions.Margin = new Padding(0, 0, 0, 10);
            Button import = PackButton("Import...", 120, delegate { });
            importPackMenu.Items.Add("From ZIP...", null, delegate { ImportPack(true); });
            importPackMenu.Items.Add("From folder...", null, delegate { ImportPack(false); });
            import.Click += delegate { importPackMenu.Show(import, new Point(0, import.Height)); };
            appearanceTips.SetToolTip(import, Tips.Import);
            Button create = PackButton("New pack...", 120, delegate { EditPack(false, false); });
            appearanceTips.SetToolTip(create, Tips.NewPack);
            managePackMenu.Items.Add("Customize...", null, delegate { EditPack(true, false); });
            managePackMenu.Items.Add("Edit pack...", null, delegate { EditPack(true, true); });
            managePackMenu.Items.Add("Export ZIP...", null, delegate { ExportPack(SelectedTheme); });
            managePackMenu.Items.Add(new ToolStripSeparator());
            managePackMenu.Items.Add("Restore built-in packs", null, delegate { try { library.RestoreBundled(); ReloadLibrary(null); } catch (Exception error) { Report(error); } });
            managePackMenu.Opening += delegate { UpdatePackButtons(); };
            themes.ContextMenuStrip = managePackMenu;
            manageFilePackMenu.Items.Add("Customize...", null, delegate { EditFilePack(false); });
            manageFilePackMenu.Items.Add("Edit pack...", null, delegate { EditFilePack(true); });
            manageFilePackMenu.Items.Add("Export ZIP...", null, delegate { ExportPack(SelectedFileTheme); });
            manageFilePackMenu.Opening += delegate { UpdatePackButtons(); };
            fileThemes.ContextMenuStrip = manageFilePackMenu;
            // Each list has its own remove button, so it is clear which chosen pack goes.
            removePackButton.Text = "Remove app pack"; removePackButton.AccessibleName = "Remove app icon pack";
            removePackButton.Click += async delegate { await RemovePack(SelectedTheme); };
            removeFilePackButton.Text = "Remove file pack"; removeFilePackButton.AccessibleName = "Remove file type icon pack";
            removeFilePackButton.Click += async delegate { await RemovePack(SelectedFileTheme); };
            Button[] packActions = { import, create, removePackButton, removeFilePackButton };
            foreach (Button button in packActions) SettingsButton(button);
            packActionRow = new ButtonRow(actions, packActions, packActions, 4);
            SettingsRow(packs, actions);
            settingsContent.Controls.Add(packs, 0, 0);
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
            packPreview.Margin = Padding.Empty; packPreview.AccessibleName = "Icon pack preview";
            filePreview.Margin = new Padding(12, 0, 0, 0); filePreview.AccessibleName = "File type icon pack preview"; filePreview.Visible = false;
            previews.Controls.Add(packPreview, 0, 0); previews.Controls.Add(filePreview, 1, 0); previews.SetColumnSpan(packPreview, 2);
            settingsContent.Controls.Add(previews, 0, 1);

            BuildAppearanceSettings();

            TableLayoutPanel launcher = SettingsTable(1); launcher.Name = "LauncherSection";
            showAppNames.Text = "Show app names"; showAppNames.AccessibleName = "Show app names";
            showAppNames.AutoSize = true; showAppNames.Dock = DockStyle.Top;
            showAppNames.Margin = new Padding(0, 0, 0, 14); showAppNames.Checked = preferences.ShowAppNames;
            showAppNames.CheckedChanged += delegate { ChangeAppNames(); };
            SettingsRow(launcher, showAppNames);
            TableLayoutPanel sizing = SettingsTable(4); sizing.Margin = new Padding(0, 0, 0, 10);
            sizing.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); sizing.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            sizing.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); sizing.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            // This sizes BetterIcon's own grids. Windows keeps its own icon sizes.
            sizing.Controls.Add(new Label { Text = "Launcher icon size", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 12, 0) }, 0, 0);
            iconSizeSlider.Minimum = Preferences.MinimumIconSize; iconSizeSlider.Maximum = Preferences.MaximumIconSize;
            iconSizeSlider.Value = preferences.IconSize; iconSizeSlider.SmallChange = 8; iconSizeSlider.LargeChange = 16; iconSizeSlider.TickStyle = TickStyle.None;
            // Native trackbars keep their channel near the top when stretched. A compact native control is placed
            // from its own channel and pointed thumb after each layout (AlignIconSizeSlider).
            iconSizeSlider.AutoSize = false; iconSizeSlider.Height = 28; iconSizeSlider.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            iconSizeSlider.Margin = new Padding(3, 7, 3, 0);
            iconSizeSlider.HandleCreated += delegate { QueueSliderAlignment(); };
            sizing.Layout += delegate { QueueSliderAlignment(); };
            iconSizeSlider.AccessibleName = "Launcher icon size"; iconSizeSlider.AccessibleDescription = "Size in pixels, based on available artwork. Updates both tabs.";
            TableLayoutPanel sizeValue = SettingsTable(2); sizeValue.Dock = DockStyle.None; sizeValue.Anchor = AnchorStyles.None; sizeValue.Margin = new Padding(6, 0, 8, 0);
            sizeValue.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); sizeValue.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            iconSizeValue.Width = 64; iconSizeValue.BorderStyle = BorderStyle.FixedSingle; iconSizeValue.TextAlign = HorizontalAlignment.Center;
            iconSizeValue.Anchor = AnchorStyles.None; iconSizeValue.Margin = new Padding(0, 0, 4, 0); iconSizeValue.AccessibleName = "Launcher icon size in pixels";
            SyncIconSizeValue();
            iconSizeValue.Enter += delegate { iconSizeValue.SelectAll(); }; iconSizeValue.Click += delegate { iconSizeValue.SelectAll(); };
            iconSizeValue.Leave += delegate { CommitIconSizeValue(); };
            ((IconSizeTextBox)iconSizeValue).CommitRequested += CommitIconSizeValue;
            ((IconSizeTextBox)iconSizeValue).CancelRequested += CancelIconSizeValue;
            sizeValue.Controls.Add(iconSizeValue, 0, 0);
            sizeValue.Controls.Add(new Label { Text = "px", AutoSize = true, Anchor = AnchorStyles.Left, Margin = Padding.Empty }, 1, 0);
            resetIconSize.Text = "Reset"; SettingsButton(resetIconSize); resetIconSize.AccessibleName = "Reset launcher icon size";
            resetIconSize.Click += delegate { iconSizeSlider.Value = Preferences.DefaultIconSize; };
            iconSizeSlider.ValueChanged += delegate { ChangeIconSize(); };
            iconSizeSlider.MouseCaptureChanged += delegate { if (!iconSizeSlider.Capture) FinishIconSizeDrag(); };
            iconSizeSlider.MouseUp += delegate { FinishIconSizeDrag(); };
            sizing.Controls.Add(iconSizeSlider, 1, 0); sizing.Controls.Add(sizeValue, 2, 0); sizing.Controls.Add(resetIconSize, 3, 0);
            SettingsRow(launcher, sizing);
            settingsContent.Controls.Add(launcher, 0, 2);

            TableLayoutPanel shortcuts = SettingsTable(1); shortcuts.Name = "ShortcutsSection";
            // Share the available width equally, whatever each button's own text needs.
            shortcuts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            // App shortcuts on the left and file types on the right, under their own pack.
            TableLayoutPanel applyRow = SettingsTable(4); applyRow.Name = "ApplyActions";
            apply.Text = "Apply icons..."; apply.Tag = "PrimaryAction"; SettingsButton(apply); apply.BackColor = accent; apply.ForeColor = Color.White; apply.FlatStyle = FlatStyle.Flat; apply.Click += async delegate { await ApplyTheme(); };
            restore.Text = "Restore app defaults..."; SettingsButton(restore); restore.Click += async delegate { await RestoreIcons(); };
            applyFiles.Text = "Apply file icons..."; applyFiles.Tag = "PrimaryAction"; SettingsButton(applyFiles); applyFiles.BackColor = accent; applyFiles.ForeColor = Color.White; applyFiles.FlatStyle = FlatStyle.Flat;
            applyFiles.Click += async delegate { await ChangeFileIcons(SelectedFileTheme == null); };
            restoreFiles.Text = "Restore file icons..."; SettingsButton(restoreFiles); restoreFiles.Click += async delegate { await ChangeFileIcons(true); };
            // In two rows, each pack keeps its own column: apply above restore.
            applyActionRow = new ButtonRow(applyRow, new[] { apply, restore, applyFiles, restoreFiles }, new[] { apply, applyFiles, restore, restoreFiles }, 2);
            SettingsRow(shortcuts, applyRow);
            status.Text = testing ? "Test library and shortcuts only." : ReviewedText;
            status.AutoSize = false; status.Height = Font.Height + 10; status.Dock = DockStyle.Top; status.AutoEllipsis = true;
            status.Margin = new Padding(4, 8, 4, 0); status.AccessibleName = "Status";
            status.TextChanged += delegate { StatusTextChanged(); FitStatus(); };
            status.SizeChanged += delegate { FitStatus(); };
            SettingsRow(shortcuts, status);
            // The row for shared shortcuts that wait for administrator access joins this section the first time it is needed.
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
            footer.ClientSizeChanged += delegate { FitVersions(); };
            settingsScroll.ClientSizeChanged += delegate { LayoutManageIcons(); };
            settingsContent.Layout += delegate { LayoutManageIcons(); };
            // The hover previews' decoder is prepared in the background as Manage Icons opens, well before a pack list does.
            settingsPage.VisibleChanged += delegate { if (settingsPage.Visible) { LayoutManageIcons(); previewStore.WarmUp(); } };
            VisibleChanged += delegate { if (Visible) PrepareManageIcons(); };
            FormClosed += delegate { if (manageReady != null) { manageReady.Stop(); manageReady.Dispose(); } };
        }
        // The status line takes a second line when its text needs one.
        void FitStatus()
        {
            if (status.Width <= 0) return;
            bool two = TextRenderer.MeasureText(status.Text, status.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width > status.Width;
            int height = (two ? 2 : 1) * status.Font.Height + 10;
            if (status.Height != height) status.Height = height;
        }
        void LayoutManageIcons()
        {
            if (arrangingManageIcons || settingsContent.Controls.Count < 4 || settingsScroll.ClientSize.Width <= 0) return;
            arrangingManageIcons = true;
            try {
                int rowHeight = packPreview.GridCellSize.Height + 12;
                if (previews.MinimumSize.Height != rowHeight) previews.MinimumSize = new Size(0, rowHeight);
                int width = Math.Max(1, settingsScroll.ClientSize.Width - settingsContent.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth);
                // Decide from the width that remains beside a scroll bar, so the rows do not flip when one appears.
                buttonRowWidth = Math.Max(1, settingsScroll.Width - SystemInformation.VerticalScrollBarWidth - settingsContent.Padding.Horizontal);
                ArrangeButtonRows();
                int minimum = settingsContent.Padding.Vertical + rowHeight + previews.Margin.Vertical;
                foreach (Control control in settingsContent.Controls) if (control != previews)
                    minimum += control.GetPreferredSize(new Size(width, 0)).Height + control.Margin.Vertical;
                int height = Math.Max(settingsScroll.ClientSize.Height, minimum);
                if (settingsContent.Height != height) settingsContent.Height = height;
                settingsScroll.AutoScrollMinSize = new Size(0, minimum);
            }
            finally { arrangingManageIcons = false; }
        }
        void ArrangeButtonRows()
        {
            if (packActionRow != null) packActionRow.Arrange(buttonRowWidth);
            if (applyActionRow != null) applyActionRow.Arrange(buttonRowWidth);
        }
        void ReloadLibrary(string selectId) { ReloadPacks(selectId, null); }
        // A pack with app artwork is an app icon pack; one with file artwork is a file
        // type icon pack. A pack with both appears in each list.
        void ReloadPacks(string selectId, string selectFileId)
        {
            if (catalog == null) return;
            string chosen = catalog.CurrentPackId(selectId ?? wantedThemeId ?? (SelectedTheme == null ? preferences.Theme : SelectedTheme.Id));
            preferences.FileTheme = catalog.CurrentPackId(selectFileId ?? preferences.FileTheme);
            ThemeEntry defaults = new ThemeEntry { Id = ThemeEntry.DefaultThemeId, Name = "ArtCraft default", IsDefault = true, Icons = new ThemeIcon[0], IconCount = catalog.Apps.Select(a => a.Application).Distinct().Count() };
            ThemeEntry[] visible = ListedPacks().Where(t => !t.IsDefault)
                .OrderBy(t => t.ListAuthor, StringComparer.CurrentCultureIgnoreCase).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(t => t.Id, StringComparer.Ordinal).ToArray();
            // A pack whose app icons are all left out stays listed, so its reason and the WebP offer can be seen.
            catalog.Themes = new[] { defaults }.Concat(visible.Where(t => t.OffersAppIcons)).ToArray();
            // A build that carried every pack kept them beside the app. A pack chosen there is no longer on the
            // computer after an upgrade. It stays the saved choice until it has been downloaded again.
            ThemeEntry wanted = catalog.Themes.FirstOrDefault(t => t.Id == chosen && t.NeedsDownload);
            wantedThemeId = wanted != null && wanted.Id != ThemeEntry.OpeningThemeId ? wanted.Id : null;
            // A personal pack stays the saved choice while the list of them can't be read.
            if (personalPacksUnread && chosen != null && chosen.StartsWith("User/", StringComparison.Ordinal)) wantedThemeId = chosen;
            // An expanded pack stays the saved choice while its setting is off, and is chosen again when it is back on.
            if (!preferences.BeyondArtCraft && bundledThemes.Any(t => t.Id == chosen && t.Expanded)) wantedThemeId = chosen;
            fillingThemes = true;
            try { themes.Items.Clear(); themes.Items.AddRange(catalog.Themes); themes.SelectedItem = catalog.Themes.FirstOrDefault(t => t.Id == chosen && !t.NeedsDownload) ?? catalog.Themes.FirstOrDefault(t => t.Name == "Cardboard" && !t.NeedsDownload) ?? defaults; }
            finally { fillingThemes = false; }
            fillingFileThemes = true;
            try {
                fileThemes.Items.Clear(); fileThemes.Items.Add(OriginalFileIcons);
                fileThemes.Items.AddRange(visible.Where(t => t.OffersFileIcons).ToArray());
                ThemeEntry file = fileThemes.Items.OfType<ThemeEntry>().FirstOrDefault(t => t.Id == preferences.FileTheme && !t.NeedsDownload);
                fileThemes.SelectedIndex = file == null ? 0 : fileThemes.Items.IndexOf(file);
            }
            finally { fillingFileThemes = false; }
            RenderSelection(); SavePreferences(); BuildTrayMenu();
            UpdateWebPOffer();
        }
        // The list of personal packs is there and can't be read just now.
        bool personalPacksUnread;
        // The published packs the lists can show. With icons beyond ArtCraft off, an expanded pack is as one the user took
        // off them. One that is applied stays applied (AppliedTheme looks in bundledThemes).
        ThemeEntry[] ListableThemes() { return preferences.BeyondArtCraft ? bundledThemes : bundledThemes.Where(theme => !theme.Expanded).ToArray(); }
        // The published packs that are not hidden, and the personal ones. Whatever is wrong with the list of those, the
        // published packs are there to use.
        ThemeEntry[] ListedPacks()
        {
            ThemeEntry[] packs;
            personalPacksUnread = false;
            try { packs = library.VisibleThemes(ListableThemes()); }
            catch (Exception error) { Trace.WriteLine("BetterIcon personal packs: " + error.Message); personalPacksUnread = true; packs = ListableThemes(); }
            string news = library.TakeNews();
            if (news != null) TellWhenUp("BetterIcon's list of your icon packs", news);
            return packs;
        }
        // Which personal packs are left out of the lists, and why, or null.
        string PersonalPacksText()
        {
            if (personalPacksUnread) return "BetterIcon can't open the list of your icon packs (library.json), so they are not shown. If another program uses it, close that program and refresh the installed apps in Settings.";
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
            List<string> records = new List<string> { Path.Combine(stateDirectory, "manifest.json") };
            string shared = fixtureSettings == null ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "BetterIcon-Craft Apps") : fixtureSettings.SharedStateDirectory;
            if (!String.IsNullOrEmpty(shared)) records.Add(Path.Combine(shared, "manifest.json"));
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
            try { previews.SetColumnSpan(packPreview, visible ? 1 : 2); filePreview.Visible = visible; }
            finally { previews.ResumeLayout(); }
        }
        void RenderFilePack()
        {
            ThemeEntry theme = SelectedFileTheme;
            filePreview.BeginUpdate();
            try {
                DrawPack(filePreview, fileArtwork, fileSources, theme, true, FileRequests(theme));
                filePackDetails.Text = FilePackDetails(theme);
                if (!renderingArtwork) { UpdateIconSizeLimit(); ResizeFileIcons(); }
            }
            finally { filePreview.EndUpdate(); }
            ShowFilePreview(theme != null);
            UpdatePackButtons();
        }
        void DisplayFilePack(ThemeEntry theme, PreparedArtwork prepared)
        {
            filePreview.BeginUpdate();
            try {
                Display(filePreview, fileArtwork, fileSources, prepared);
                filePackDetails.Text = FilePackDetails(theme);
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
            packPreview.BeginUpdate();
            try {
                DrawPack(packPreview, packArtwork, packSources, theme, false, theme == null ? new List<ArtworkRequest>() : PackRequests(theme, catalog.Apps));
                packDetails.Text = PackDetails(theme);
                if (!renderingArtwork) { UpdateIconSizeLimit(); ResizePackIcons(); }
            }
            finally { packPreview.EndUpdate(); }
            UpdatePackButtons();
        }
        // Draws a pack's grid at once, as after a start. Choosing a pack prepares it off the window thread (PrepareChosen).
        void DrawPack(IconGridView grid, List<Bitmap> images, List<ArtworkSource> sources, ThemeEntry theme, bool files, List<ArtworkRequest> tiles)
        {
            DecodeAhead(tiles.Select(tile => new KeyValuePair<string, int>(tile.Path, tile.Index)));
            using (PreparedArtwork prepared = Prepare(tiles, preferences.IconSize, Icon, thumbnails)) {
                LeaveOut(theme, files, prepared.Unreadable);
                Display(grid, images, sources, prepared);
            }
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
        void UpdatePackButtons()
        {
            foreach (Button button in packButtons) button.Enabled = !busy;
            foreach (ToolStripItem item in importPackMenu.Items) item.Enabled = !busy;
            foreach (ToolStripItem item in managePackMenu.Items) {
                bool needsPersonal = item.Text == "Edit pack..." || item.Text == "Export ZIP...";
                item.Enabled = !busy && (item.Text == "Restore built-in packs" || (SelectedTheme != null && !SelectedTheme.IsDefault && (!needsPersonal || SelectedTheme.Managed)));
            }
            bool defaults = SelectedTheme != null && SelectedTheme.IsDefault;
            removePackButton.Enabled = !busy && SelectedTheme != null && !defaults;
            apply.Text = defaults ? "Restore ArtCraft defaults..." : "Apply icons...";
            if (applyActionRow != null) applyActionRow.Show(restore, !defaults);
            apply.Enabled = !busy && SelectedTheme != null;
            ThemeEntry files = SelectedFileTheme;
            foreach (ToolStripItem item in manageFilePackMenu.Items) {
                bool needsPersonal = item.Text == "Edit pack..." || item.Text == "Export ZIP...";
                item.Enabled = !busy && files != null && (!needsPersonal || files.Managed);
            }
            removeFilePackButton.Enabled = !busy && files != null;
            // With the original file icons chosen, the one action is to put them back.
            applyFiles.Text = files == null ? "Restore original file icons..." : "Apply file icons...";
            ExplainActionButtons();
            // Only applying a pack is the accented action; putting icons back is a plain button.
            string role = files == null ? null : "PrimaryAction";
            if (!Object.Equals(applyFiles.Tag, role)) {
                applyFiles.Tag = role;
                if (appearancePalette != null) AppAppearance.Apply(applyFiles, appearancePalette);
            }
            if (applyActionRow != null) applyActionRow.Show(restoreFiles, files != null);
            applyFiles.Enabled = !busy && (files == null || filePreview.Items.Count > 0);
            restoreFiles.Enabled = !busy;
            // A changed label or a hidden button can change which arrangement fits.
            ArrangeButtonRows();
        }
        // applyNow: the icon was chosen on a Launcher tile, and goes onto that app's shortcuts at once. In the pack preview
        // of Manage Icons it is saved in the pack that is looked at, and Apply icons puts it to use.
        async Task ChooseAppIcon(AppEntry target, bool applyNow = false)
        {
            if (busy || !PackLibrary.Applications.Contains(target.Application)) return;
            using (OpenFileDialog picker = new OpenFileDialog { Title = "Choose icon for " + AppNames.Display(target.Application), Filter = "Icon artwork (*.svg;*.png;*.ico;*.webp)|*.svg;*.png;*.ico;*.webp", CheckFileExists = true, Multiselect = false, RestoreDirectory = true }) {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                await ChangeAppIconAndApply(target, picker.FileName, applyNow);
            }
        }
        internal async Task ChangeAppIconAndApply(AppEntry target, string path, bool applyNow)
        {
            ThemeEntry saved = null;
            try { saved = await SaveAppIcon(target, path, applyNow); }
            catch (Exception error) { NoteWebPFailure(error); Report(error); }
            if (saved != null && applyNow) await ApplyToApp(saved, target.Application);
        }
        // The icon in the pack Manage Icons has selected: Apply icons puts it to use.
        async Task ChangeAppIcon(AppEntry target, string path) { await SaveAppIcon(target, path, false); }
        // onApplied: the icon is saved in the pack the Launcher shows, which is the one that is applied, not in the one
        // Manage Icons has selected. With the original icons applied it starts a pack of the user's own.
        async Task<ThemeEntry> SaveAppIcon(AppEntry target, string path, bool onApplied)
        {
            if (busy) return null;
            ThemeEntry basis = onApplied ? AppliedPack() : SelectedTheme;
            SetBusy(true, "Saving icon for " + AppNames.Display(target.Application) + "...");
            try {
                ThemeEntry saved = await Task.Run(() => library.ReplaceAppIcon(basis, target.Application, path));
                // A freshly chosen image replaces this app's remembered default
                // preview, while unrelated apps and shortcut files stay intact.
                HashSet<string> shortcuts = new HashSet<string>(catalog.Apps.Where(app => app.Application == target.Application).Select(app => app.Shortcut), StringComparer.OrdinalIgnoreCase);
                preferences.DefaultShortcuts = (preferences.DefaultShortcuts ?? new string[0]).Where(shortcut => !shortcuts.Contains(shortcut)).ToArray();
                bool filesUsePack = SelectedFileTheme != null && SelectedFileTheme.Managed && SelectedFileTheme.LibraryId == saved.LibraryId;
                ReloadPacks(saved.Id, filesUsePack ? saved.Id : null);
                RemoveUnusedArtwork(); PackArtworkChanged();
                status.Text = "Saved " + AppNames.Display(target.Application) + " icon in " + saved.Name + "." + StillLeftOut(saved) + NotCopied(basis, saved) + " Choose Apply icons to change Windows shortcuts.";
                return saved;
            }
            finally { SetBusy(false, null); }
        }
        // A personal copy of a published pack has none of the items whose artwork could not be used there.
        static string NotCopied(ThemeEntry basis, ThemeEntry saved)
        {
            if (basis == null || basis.Managed || basis.LeftOut == null) return "";
            HashSet<string> has = new HashSet<string>(saved.Icons.Select(icon => AppNames.Display(icon.Application)).Concat((saved.FileIcons ?? new Dictionary<string, string>()).Keys)
                .Concat((saved.UnlistedFileIcons ?? new Dictionary<string, string>()).Keys.Select(app => AppNames.Display(app) + " files")));
            LeftOutItem[] items = basis.LeftOut.Where(item => !has.Contains(item.Item)).ToArray();
            return items.Length == 0 ? "" : " Not in it: " + Names(items) + ". " + items[0].Reason;
        }
        async void ImportPack(bool zip)
        {
            if (busy) return;
            string source = null;
            if (zip) using (OpenFileDialog picker = new OpenFileDialog { Title = "Import one icon theme", Filter = "Icon pack ZIP (*.zip)|*.zip" }) { if (picker.ShowDialog(this) == DialogResult.OK) source = picker.FileName; }
            else using (FolderBrowserDialog picker = new FolderBrowserDialog { Description = "Choose one theme folder containing app-named SVG, PNG, ICO or WebP files.", ShowNewFolderButton = false }) { if (picker.ShowDialog(this) == DialogResult.OK) source = picker.SelectedPath; }
            if (source == null) return;
            await ImportPackFrom(source);
        }
        async Task ImportPackFrom(string source)
        {
            SetBusy(true, "Importing icon pack...");
            try { ThemeEntry added = await Task.Run(() => library.Import(source)); ShowSavedPack(added); }
            // A pack whose WebP this PC can't read offers WebP support beside the status line once the message closes.
            catch (Exception error) { NoteWebPFailure(error); Report(error); }
            finally { SetBusy(false, null); }
        }
        async void ExportPack(ThemeEntry selected)
        {
            if (busy || selected == null || !selected.Managed) return;
            string destination;
            string filename = new string(selected.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).TrimEnd(' ', '.');
            using (SaveFileDialog picker = new SaveFileDialog { Title = "Export icon pack", Filter = "Icon pack ZIP (*.zip)|*.zip", DefaultExt = "zip", AddExtension = true, OverwritePrompt = true, FileName = filename + ".zip" }) {
                if (picker.ShowDialog(this) != DialogResult.OK) return; destination = picker.FileName;
            }
            SetBusy(true, "Exporting icon pack...");
            try { await Task.Run(() => library.Export(selected, destination, true)); status.Text = "Exported " + selected.Name + ". Share the ZIP; recipients can use Import ZIP."; }
            catch (Exception error) { Report(error); }
            finally { SetBusy(false, null); }
        }
        void EditPack(bool useSelected, bool edit)
        {
            if (busy || (useSelected && (SelectedTheme == null || SelectedTheme.IsDefault)) || (edit && !SelectedTheme.Managed)) return;
            string before = status.Text;
            SetBusy(true, "Editing icon pack...");
            try {
                using (PackEditor editor = new PackEditor(library, useSelected ? SelectedTheme : null, edit)) {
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
        // Remove app pack and Remove file pack. A published pack downloaded to this PC asks whether to clear only its local
        // copy, so it stays listed and downloads again when chosen, or also to take it off the list. The applied app pack's
        // copy stays: BetterIcon puts icons back after app updates, and gives new apps the pack, from its files. A personal
        // pack, and a published one with nothing downloaded, has one choice: off the list.
        async Task RemovePack(ThemeEntry selected)
        {
            if (busy || selected == null || selected.IsDefault) return;
            // One pack can hold both kinds of artwork; removing it takes it out of both lists.
            bool both = selected.IconCount > 0 && selected.OffersFileIcons;
            bool local = !selected.Managed && (selected.Downloaded || selected.UpdateAvailable);
            if (!local) {
                string note = "Remove " + selected + " from your library? Applied icons will stay as they are."
                    + (both ? " It leaves both the app and the file type list." : "")
                    + (selected.Managed ? " Its images are deleted from this PC once nothing uses them. Export the pack first if you want to keep it." : " You can restore built-in packs later.");
                if (AppAppearance.Message(this, "Remove icon pack", note, appearancePalette, true)) HidePack(selected, "Pack removed from your library.");
                return;
            }
            if (catalog != null && catalog.CurrentPackId(preferences.AppliedTheme) == selected.Id) {
                string note = selected + " is your applied app pack. BetterIcon keeps its files to put your icons back after app updates, so its local copy can't be cleared. "
                    + "Apply another pack or restore app defaults first. You can still take it off the list; its files stay."
                    + (both ? " It leaves both the app and the file type list." : "");
                if (AppAppearance.Choose(this, "Remove icon pack", note, appearancePalette, new[] { "Remove from list" },
                    new[] { "Take the pack off the list and keep its files. Restore built-in packs brings it back." }) == 0)
                    HidePack(selected, "Pack removed from the list. Its files stay while it is applied.");
                return;
            }
            if (selected.Withdrawn) {
                // The pack list no longer names it: clearing its copy takes it off the list, and it cannot come back.
                string note = selected.DisplayName + " is no longer in the pack list. Remove it and delete its downloaded files? It can't be downloaded again. Icons you applied stay as they are."
                    + (both ? " It leaves both the app and the file type list." : "");
                if (AppAppearance.Message(this, "Remove icon pack", note, appearancePalette, true)) await ClearDownloadedPack(selected);
                return;
            }
            string question = "What should go for " + selected + "?\r\n\r\n"
                + "Clear local copy deletes its downloaded files. The pack stays in the list and downloads again when you choose it. "
                + "Remove from list deletes them too and takes the pack off the list until you choose Restore built-in packs. Icons you applied stay as they are."
                + (both ? " The pack is in both the app and the file type list." : "");
            int choice = AppAppearance.Choose(this, "Remove icon pack", question, appearancePalette, new[] { "Clear local copy", "Remove from list" },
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
        // Deletes a published pack's downloaded files, which the worker removes with their receipt, so the pack is listed as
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
                await PackSweepEnded();
                WorkerReply reply = await worker.Run(new WorkerRequest { Action = "ClearPack", Theme = pack.Id }, false);
                left = reply.PackCopiesLeft;
            }
            catch (Exception error) { if (!IsDisposed && !Disposing) { SetBusy(false, null); Report(error); } return false; }
            if (IsDisposed || Disposing) return false;
            SetBusy(false, null);
            await ReadCatalog(false);
            string chosen = SelectedTheme == null || SelectedTheme.Id == pack.Id ? ThemeEntry.DefaultThemeId : SelectedTheme.Id;
            ReloadPacks(chosen, preferences.FileTheme);
            SavePreferences();
            // A pack the pack list no longer names is gone from the list with its copy.
            bool gone = catalog != null && catalog.Themes != null && !catalog.Themes.Any(theme => theme.Id == pack.Id);
            status.Text = left > 0
                ? "Some of " + name + "'s files are open in another program, so part of its local copy stays. Close them and clear the pack again."
                : gone ? "Removed " + name + " and deleted its local copy. It is no longer in the pack list."
                : "Cleared the local copy of " + name + ". It downloads again when you choose it.";
            return true;
        }
        void EditFilePack(bool edit)
        {
            ThemeEntry selected = SelectedFileTheme;
            if (busy || selected == null || (edit && !selected.Managed)) return;
            string before = status.Text;
            SetBusy(true, "Editing icon pack...");
            try {
                using (PackEditor editor = new PackEditor(library, selected, edit)) {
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
