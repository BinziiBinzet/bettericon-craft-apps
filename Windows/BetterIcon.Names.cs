// The names the user gives the Launcher's tiles. A tile has its shortcut's name until the user gives it another one, in its
// right-click menu. That name is for the Launcher and the tray's launch menu alone: the shortcut keeps its own, which the packs'
// artwork and the lists of icon changes go by.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace BetterIcon.Tray
{
    public static class NameTexts
    {
        public const string Item = "Rename...", ItemTip = "Give this app another name in the Launcher. The app and its shortcut keep theirs.";
        public const string Title = "Rename {0}", Field = "Name in the Launcher", FieldTip = "The name you want to see for this app.";
        public const string Hint = "Only BetterIcon shows this name. Leave it empty to go back to {0}.";
        public const string Save = "Save", SaveTip = "Use this name.", Cancel = "Cancel", CancelTip = "Close without changing the name.";
        public const string Named = "{0} is now called {1} in the Launcher.", Back = "{0} is called {1} again.";
    }

    // One field, with the name the tile has now.
    public sealed class RenameDialog : Form
    {
        readonly TextBox field = new TextBox();
        public string Typed { get { return field.Text; } }
        public RenameDialog(string own, string now)
        {
            Text = String.Format(NameTexts.Title, own); Name = "RenameDialog"; Font = new Font("Segoe UI", 10F);
            StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = false; ShowInTaskbar = false;
            // As large as what is in it, whatever the size of the text.
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            int width = Font.Height * 22;
            TableLayoutPanel layout = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = 4, Padding = new Padding(20) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
            for (int row = 0; row < layout.RowCount; row++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Label caption = new Label { Text = NameTexts.Field, AutoSize = true, UseMnemonic = false, Margin = new Padding(0, 0, 0, 4) };
            field.Name = "RenameField"; field.AccessibleName = NameTexts.Field; field.Dock = DockStyle.Top; field.Margin = new Padding(0, 0, 0, 8);
            field.MaxLength = LauncherForm.LongestName; field.Text = now;
            Label hint = new Label { Text = String.Format(NameTexts.Hint, own), Name = "RenameHint", AutoSize = true, MaximumSize = new Size(width, 0), UseMnemonic = false, Margin = new Padding(0, 0, 0, 16), Tag = "SecondaryText" };
            FlowLayoutPanel buttons = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = Padding.Empty };
            Button cancel = new Button { Text = NameTexts.Cancel, Name = "RenameCancel", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(100, 34), Margin = Padding.Empty };
            Button save = new Button { Text = NameTexts.Save, Name = "RenameSave", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(100, 34), Margin = new Padding(0, 0, 10, 0), Tag = "PrimaryAction" };
            buttons.Controls.Add(cancel); buttons.Controls.Add(save);
            layout.Controls.Add(caption, 0, 0); layout.Controls.Add(field, 0, 1); layout.Controls.Add(hint, 0, 2); layout.Controls.Add(buttons, 0, 3);
            Controls.Add(layout); AcceptButton = save; CancelButton = cancel;
            ToolTip tips = new ToolTip(); Disposed += delegate { tips.Dispose(); };
            tips.SetToolTip(field, NameTexts.FieldTip); tips.SetToolTip(save, NameTexts.SaveTip); tips.SetToolTip(cancel, NameTexts.CancelTip);
            Shown += delegate { field.Focus(); field.SelectAll(); };
        }
    }

    public sealed partial class LauncherForm
    {
        // More than the two lines under an icon hold.
        public const int LongestName = 60;
        readonly ToolStripMenuItem renameApp = new ToolStripMenuItem(NameTexts.Item) { ToolTipText = NameTexts.ItemTip };

        // What was typed as a name of one line, or null for none.
        public static string NameTyped(string typed)
        {
            string name = Regex.Replace(typed ?? "", @"[\s\p{Cc}]+", " ").Trim();
            // An emoji can be two characters, which stay together.
            if (name.Length > LongestName) name = name.Substring(0, Char.IsHighSurrogate(name[LongestName - 1]) ? LongestName - 1 : LongestName).TrimEnd();
            return name.Length == 0 ? null : name;
        }
        // The names the user gave, by the keys their tiles had then.
        Dictionary<string, string> GivenNames()
        {
            Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, string> one in preferences.LauncherNames ?? new Dictionary<string, string>()) { string name = NameTyped(one.Value); if (name != null) names[one.Key] = name; }
            return names;
        }
        // The app the icon menu was opened on. The menu may have been open for a while.
        void RenameTarget()
        {
            AppEntry target = iconMenuTarget;
            if (busy || target == null) return;
            if (!Enabled || OwnedForms.Any(dialog => dialog.Visible)) { ActivateDialog(); return; }
            string key = TileKey(target), own = (target.Name ?? "").Trim(), typed = null;
            bool trayEnabled = trayMenu.Enabled;
            trayMenu.Enabled = false;
            try {
                using (RenameDialog dialog = new RenameDialog(own, TileOf(target).Given ?? own)) {
                    ApplyDialogAppearance(dialog);
                    if (dialog.ShowDialog(this) == DialogResult.OK) typed = dialog.Typed;
                }
            }
            finally { trayMenu.Enabled = trayEnabled; }
            if (typed != null) NameApp(key, typed);
        }
        // Nothing, and the app's own name, take back the one the user gave.
        void NameApp(string key, string typed)
        {
            LauncherTile tile = appTiles.FirstOrDefault(one => String.Equals(one.Key, key, StringComparison.OrdinalIgnoreCase));
            if (busy || tile == null) return;
            string name = NameTyped(typed), before = TitleOf(tile.Source);
            if (name == NameTyped(tile.Entry.Name)) name = null;
            if (name == tile.Source.Given) return;
            // Each tile's name goes under the key the tile has now. One saved for a name can be that of two apps by now, and only one
            // of them is renamed here.
            Dictionary<string, string> names = GivenNames();
            foreach (string old in appTiles.SelectMany(one => one.Source.Keys)) names.Remove(old);
            foreach (LauncherTile one in appTiles) if (one.Source.Given != null) names[one.Key] = one.Source.Given;
            if (name == null) names.Remove(tile.Key); else names[tile.Key] = name;
            preferences.LauncherNames = names;
            RenderApps();
            // Among the others by name, it can have another place now.
            LauncherTile renamed = apps.Items.Cast<LauncherTile>().FirstOrDefault(one => String.Equals(one.Key, key, StringComparison.OrdinalIgnoreCase));
            if (renamed != null && apps.IsHandleCreated) renamed.EnsureVisible();
            SaveLauncherChoice(name == null ? String.Format(NameTexts.Back, before, EntryTitle(key)) : String.Format(NameTexts.Named, before, name));
        }
        // What the status line calls a tile.
        static string TitleOf(TileSource tile) { return tile.Given ?? EntryTitle(tile.Key); }
        // The usual order, by the names the tiles show.
        AppEntry[] ByName(AppEntry[] entries)
        {
            if (!entries.Any(entry => TileOf(entry).Given != null)) return entries;
            return entries.OrderBy(entry => !AppOrder.Leads(entry.Application)).ThenBy(entry => TileOf(entry).Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }
        // Where what was typed is in a tile's name. An app that has it only in the name the user replaced comes after all the others.
        int PlaceFound(LauncherTile tile)
        {
            int place = MatchPlace(tile.Text, filterText);
            return place < 0 && tile.Source.Given != null && MatchPlace(tile.Entry.Name, filterText) >= 0 ? 4 : place;
        }
    }
}
