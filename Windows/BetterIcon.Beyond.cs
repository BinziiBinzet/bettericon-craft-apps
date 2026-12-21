// Icons beyond ArtCraft's apps. BetterIcon changes nothing of another program's unless the user turns this on in Settings
// and adds the app there: any shortcut of the Desktop or the Start menu, or a program file, for which BetterIcon makes a
// Start menu shortcut when none starts it. An added app is one more app everywhere else: it
// has a tile in the Launcher, a row in the pack editor and art in packs, under the key ArtCraftApps.CustomKey gives its
// name. Removing it from BetterIcon gives its shortcuts their own icon back and uninstalls nothing.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using BetterIcon.Windows;
using Microsoft.Win32;

namespace BetterIcon.Tray
{
    public static class BeyondTexts
    {
        public const string Setting = "Customize icons beyond ArtCraft?";
        public const string SettingOff = "BetterIcon changes only ArtCraft apps. Turn this on to add other apps and to list the expanded icon packs, which have icons for many of them.";
        public const string SettingOn = "BetterIcon also changes the icons of the apps you add under Beyond ArtCraft, and lists the expanded icon packs.";
        public const string Section = "Beyond ArtCraft";
        public const string Apps = "Your apps";
        public const string AppsNone = "Add any app from your Desktop or Start menu, or any program file. It gets a tile in the Launcher, and packs can have an icon for it and one for the files it opens.";
        public const string AppsOne = "1 app: {0}.", AppsMany = "{0} apps: {1}.";
        public const string AddButton = "Add app...", AddTip = "Choose an app for BetterIcon to give an icon to.";
        public const string Remove = "Remove an app";
        public const string RemoveHint = "BetterIcon stops changing its icon and its files' icon, and gives both back as they were. The app stays installed.";
        public const string RemoveButton = "Remove...", RemoveTip = "Choose which of your apps BetterIcon leaves alone again. Nothing is uninstalled.";
        public const string RemoveItem = "Remove from BetterIcon...";
        public const string RemoveItemTip = "BetterIcon stops changing this app's icon. The app itself stays installed.";
        public const string RemoveTitle = "Remove from BetterIcon";
        public const string RemoveQuestion = "Remove {0} from BetterIcon?\r\n\r\nThis does not uninstall {0}. BetterIcon only stops changing its icons: its shortcuts and the files it opens get their own icons back, and it leaves BetterIcon's lists.";
        public const string Removing = "Giving {0} its own icon back...";
        public const string Removed = "Removed {0} from BetterIcon. The app itself is still installed.";
        public const string TurnedOn = "BetterIcon can now change the icons of other apps. Add one under Beyond ArtCraft.";
        public const string TurnedOnWith = "Your added apps are back in BetterIcon. Apply your pack again to give them its icons.";
        public const string TurnedOff = "BetterIcon changes only ArtCraft apps again.";
        public const string OffTitle = "Icons beyond ArtCraft";
        public const string OffQuestion = "Turn off icons beyond ArtCraft?\r\n\r\nBetterIcon gives {0}, and the files they open, the icons they came with and leaves them alone. Nothing is uninstalled, and BetterIcon remembers these apps for when you turn this on again.";
        public const string TurningOff = "Giving your added apps their own icons back...";
        public const string Added = "Added {0}. Right-click its tile in the Launcher to choose an icon for it.";
        public const string AddTitle = "Add an app";
        public const string Pick = "Choose the app to add. These are the shortcuts on your Desktop and in the Start menu that BetterIcon does not change yet. For another program, choose Browse and pick its program file.";
        public const string Search = "Search", Browse = "Browse...", AddAccept = "Add";
        public const string BrowseTip = "Choose a program file, or a shortcut on the Desktop or in the Start menu. A program that has no shortcut there gets one in the Start menu.";
        public const string AddedMade = "Added {0}, with a shortcut in the Start menu that BetterIcon made for it. Right-click its tile in the Launcher to choose an icon for it.";
        public const string NotAProgram = "BetterIcon can add a program file (.exe) or a shortcut. \u201C{0}\u201D is neither.";
        public const string NameTaken = "The Start menu already has a shortcut named \u201C{0}\u201D that starts another program. Rename it or add that one instead.";
        public const string RemoveMade = "\r\n\r\nBetterIcon also deletes the Start menu shortcut it made for {0}.";
        public const string RemovedMade = "Removed {0} from BetterIcon, and the Start menu shortcut BetterIcon made for it. The program itself is still installed.";
        public const string NoName = "BetterIcon can't add \u201C{0}\u201D. It tells added apps apart by the letters A to Z and the digits in their names, and needs between 1 and 40 of them.";
        public const string AlreadyAdded = "{0} is already one of your apps.";
        public const string AlreadyArtCraft = "{0} is one of ArtCraft's apps, which BetterIcon already changes.";
        public const string TooMany = "BetterIcon keeps up to 64 added apps. Remove one first.";
        public const string Elsewhere = "BetterIcon changes shortcuts on the Desktop and in the Start menu. Put a shortcut to this app in one of them, then add it.";
        public const string NoProgram = "This shortcut doesn't start a program file, so BetterIcon can't give it an icon.";
        public const string Applying = "Changing the icon of {0}...";
        public const string AppliedOne = "{0} now has the icon you chose.", AppliedMany = "{0} now has the icon you chose, on {1} shortcuts.";
        public const string LeftOne = " 1 shortcut was left as it is.", LeftMany = " {0} shortcuts were left as they are.";
        public const string NoShortcuts = "The icon is saved in {1}, but no shortcut of {0} could be changed.";
        public const string RestoreItem = "Restore original icon...";
        public const string PackMark = " + {0} beyond ArtCraft";
        public const string OfferTitle = "Icons for more of your apps";
        public const string OfferOne = "{0} also has an icon for {1}, which is on this PC.\r\n\r\nAdd {1} to BetterIcon, so that it gets its icon too? You can remove it again in Settings, under Beyond ArtCraft.";
        public const string OfferMany = "{0} also has icons for other apps on this PC: {1}.\r\n\r\nAdd them to BetterIcon, so that they get their icons too? You can remove any of them again in Settings, under Beyond ArtCraft.";
        public const string OfferYesOne = "Add it", OfferYesMany = "Add them", OfferNo = "Not now";
        public const string RemoveYes = "Remove", OffYes = "Turn off", Cancel = "Cancel";
        public const string ChooseTip = "Choose an SVG, PNG or ICO for {0}. It goes onto the app's shortcuts at once, and is kept in your own pack.";
    }

    // The shortcuts an app can be added from, to choose one of: a list to search, or a file of the user's own choosing.
    public sealed class AddAppDialog : Form
    {
        sealed class Candidate
        {
            public string Name, Shortcut;
            public override string ToString() { return Name; }
        }
        public string SelectedShortcut { get; private set; }
        readonly TextBox search = new TextBox();
        readonly ListBox list = new ListBox();
        readonly Button add = new Button();
        readonly Candidate[] all;
        public AddAppDialog(IEnumerable<KeyValuePair<string, string>> candidates)
        {
            all = candidates.Select(pair => new Candidate { Name = pair.Key, Shortcut = pair.Value }).ToArray();
            Text = BeyondTexts.AddTitle; Name = "AddAppDialog"; Font = new Font("Segoe UI", 10F);
            StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = false; ShowInTaskbar = false; ClientSize = new Size(520, 540);
            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(20) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Label intro = new Label { Text = BeyondTexts.Pick, AutoSize = true, MaximumSize = new Size(480, 0), UseMnemonic = false, Margin = new Padding(0, 0, 0, 12) };
            search.Name = "AddAppSearch"; search.Dock = DockStyle.Top; search.Margin = new Padding(0, 0, 0, 8); search.AccessibleName = BeyondTexts.Search;
            list.Name = "AddAppList"; list.Dock = DockStyle.Fill; list.IntegralHeight = false; list.Margin = new Padding(0, 0, 0, 14); list.AccessibleName = BeyondTexts.Apps;
            TableLayoutPanel buttons = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Button browse = new Button { Text = BeyondTexts.Browse, Name = "AddAppBrowse", AutoSize = true, MinimumSize = new Size(110, 34), Margin = Padding.Empty, UseMnemonic = false };
            FlowLayoutPanel right = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Margin = Padding.Empty, WrapContents = false };
            Button cancel = new Button { Text = "Cancel", Name = "AddAppCancel", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(100, 34), Margin = Padding.Empty };
            add.Text = BeyondTexts.AddAccept; add.Name = "AddAppAccept"; add.AutoSize = true; add.MinimumSize = new Size(100, 34); add.Margin = new Padding(0, 0, 10, 0); add.Tag = "PrimaryAction";
            right.Controls.Add(cancel); right.Controls.Add(add);
            buttons.Controls.Add(browse, 0, 0); buttons.Controls.Add(right, 2, 0);
            layout.Controls.Add(intro, 0, 0); layout.Controls.Add(search, 0, 1); layout.Controls.Add(list, 0, 2); layout.Controls.Add(buttons, 0, 3);
            Controls.Add(layout);
            ToolTip tips = new ToolTip(); Disposed += delegate { tips.Dispose(); };
            tips.SetToolTip(browse, BeyondTexts.BrowseTip); tips.SetToolTip(search, "Type part of the app's name.");
            AcceptButton = add; CancelButton = cancel;
            search.TextChanged += delegate { Fill(); };
            // The arrow keys move through the list while the search box has the keyboard.
            search.KeyDown += (sender, e) => {
                if (e.KeyCode != Keys.Down && e.KeyCode != Keys.Up || list.Items.Count == 0) return;
                int next = Math.Max(0, Math.Min(list.Items.Count - 1, list.SelectedIndex + (e.KeyCode == Keys.Down ? 1 : -1)));
                list.SelectedIndex = next; e.Handled = true;
            };
            list.SelectedIndexChanged += delegate { add.Enabled = list.SelectedItem != null; };
            list.DoubleClick += delegate { Accept(); };
            add.Click += delegate { Accept(); };
            browse.Click += delegate {
                using (OpenFileDialog picker = new OpenFileDialog { Title = BeyondTexts.AddTitle, CheckFileExists = true, DereferenceLinks = false, RestoreDirectory = true,
                    Filter = "Programs and shortcuts (*.exe;*.lnk)|*.exe;*.lnk|Programs (*.exe)|*.exe|Shortcuts (*.lnk)|*.lnk",
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Programs) }) {
                    if (picker.ShowDialog(this) != DialogResult.OK) return;
                    SelectedShortcut = picker.FileName; DialogResult = DialogResult.OK;
                }
            };
            Fill();
            Shown += delegate { search.Focus(); };
        }
        void Fill()
        {
            string wanted = search.Text.Trim();
            list.BeginUpdate();
            list.Items.Clear();
            foreach (Candidate candidate in all) if (wanted.Length == 0 || candidate.Name.IndexOf(wanted, StringComparison.CurrentCultureIgnoreCase) >= 0) list.Items.Add(candidate);
            list.EndUpdate();
            if (list.Items.Count > 0 && wanted.Length > 0) list.SelectedIndex = 0;
            add.Enabled = list.SelectedItem != null;
        }
        void Accept()
        {
            Candidate chosen = list.SelectedItem as Candidate;
            if (chosen == null) return;
            SelectedShortcut = chosen.Shortcut; DialogResult = DialogResult.OK;
        }
    }

    public sealed partial class LauncherForm
    {
        readonly ToggleSwitch beyondSwitch = new ToggleSwitch();
        readonly Button addAppSetting = new Button(), removeAppSetting = new Button();
        readonly ContextMenuStrip removeAppMenu = new ContextMenuStrip(), launcherMenu = new ContextMenuStrip();
        readonly ToolStripMenuItem launcherAddApp = new ToolStripMenuItem(BeyondTexts.AddButton) { Name = "LauncherAddApp" };
        readonly ToolStripMenuItem removeFromBetterIcon = new ToolStripMenuItem(BeyondTexts.RemoveItem);
        readonly ToolStripSeparator removeFromBetterIconLine = new ToolStripSeparator();
        // Whether the icon menu was opened on a Launcher tile: an icon chosen there goes onto the shortcuts at once.
        bool iconMenuOnLauncher;
        static readonly Regex NotAnApp = new Regex(@"(^|[^0-9a-z])(uninstall|uninstaller|remove|setup|help|documentation)([^0-9a-z]|\z)", RegexOptions.CultureInvariant);

        // ---- Settings -------------------------------------------------------------------------------------------
        // The switch is the last row of Apps and icon packs. Its own section follows, and is there only while it is on.
        void BuildBeyondSettings(TableLayoutPanel packs)
        {
            beyondSwitch.Name = "BeyondArtCraftSwitch";
            AddSetting(packs, "BeyondArtCraftSetting", BeyondTexts.Setting, BeyondTexts.SettingOff, beyondSwitch);
            beyondSwitch.Click += async delegate { await ToggleBeyond(); };
            TableLayoutPanel beyond = AppSettingsSection("BeyondArtCraftSettingsSection", BeyondTexts.Section);
            AddSetting(beyond, "AddedAppsSetting", BeyondTexts.Apps, BeyondTexts.AppsNone, SettingButton(addAppSetting, "AddAppButton", BeyondTexts.AddButton));
            AddSetting(beyond, "RemoveAppSetting", BeyondTexts.Remove, BeyondTexts.RemoveHint, SettingButton(removeAppSetting, "RemoveAppButton", BeyondTexts.RemoveButton));
            appearanceTips.SetToolTip(addAppSetting, BeyondTexts.AddTip); appearanceTips.SetToolTip(removeAppSetting, BeyondTexts.RemoveTip);
            addAppSetting.Click += async delegate { await AddAppFromDialog(); };
            removeAppSetting.Click += delegate { ShowRemoveAppMenu(); };
        }
        void UpdateBeyondSettings(bool idle)
        {
            bool on = preferences.BeyondArtCraft;
            string[] added = ArtCraftApps.Custom;
            beyondSwitch.Checked = on; beyondSwitch.Enabled = idle;
            DescribeSetting("BeyondArtCraftSetting", null, on ? BeyondTexts.SettingOn : BeyondTexts.SettingOff);
            OfferSetting("AddedAppsSetting", on); OfferSetting("RemoveAppSetting", on && added.Length > 0);
            DescribeSetting("AddedAppsSetting", null, added.Length == 0 ? BeyondTexts.AppsNone
                : added.Length == 1 ? String.Format(BeyondTexts.AppsOne, added[0]) : String.Format(BeyondTexts.AppsMany, added.Length, AppNames.Join(added)));
            addAppSetting.Enabled = idle; removeAppSetting.Enabled = idle;
        }
        void ShowRemoveAppMenu()
        {
            if (busy) return;
            removeAppMenu.Items.Clear();
            foreach (string key in PackLibrary.Applications.Where(ArtCraftApps.IsCustom)) {
                string app = key;
                ToolStripMenuItem item = new ToolStripMenuItem(AppNames.Display(app).Replace("&", "&&")) { ToolTipText = BeyondTexts.RemoveItemTip };
                item.Click += async delegate { await RemoveAddedApp(app, true); };
                removeAppMenu.Items.Add(item);
            }
            if (removeAppMenu.Items.Count == 0) return;
            removeAppMenu.ShowItemToolTips = true;
            if (appearancePalette != null) AppAppearance.ApplyMenu(removeAppMenu, appearancePalette);
            removeAppMenu.Show(removeAppSetting, new Point(0, removeAppSetting.Height));
        }
        // ---- The Launcher's empty space -------------------------------------------------------------------------
        // A right-click between the tiles, or Shift+F10 with none selected, offers Add app... as Settings does. With apps
        // beyond ArtCraft off there is nothing to offer, and no menu.
        void ShowLauncherMenu(Point? point)
        {
            if (busy || !preferences.BeyondArtCraft) return;
            if (launcherMenu.Items.Count == 0) {
                launcherMenu.ShowItemToolTips = true;
                launcherAddApp.ToolTipText = BeyondTexts.AddTip;
                launcherAddApp.Click += async delegate { await AddAppFromDialog(); };
                launcherMenu.Items.Add(launcherAddApp);
            }
            if (appearancePalette != null) AppAppearance.ApplyMenu(launcherMenu, appearancePalette);
            launcherMenu.Show(apps, point ?? new Point(12, 12));
        }
        async Task ToggleBeyond()
        {
            if (busy) { UpdateAppSettings(); return; }
            bool on = !preferences.BeyondArtCraft;
            string[] keys = PackLibrary.Applications.Where(ArtCraftApps.IsCustom).ToArray();
            if (!on && keys.Length > 0) {
                if (!AskBeyond(BeyondTexts.OffTitle, String.Format(BeyondTexts.OffQuestion, AppNames.Join(keys.Select(AppNames.Display).ToArray())), BeyondTexts.OffYes, BeyondTexts.Cancel)) { UpdateAppSettings(); return; }
                if (!await LeaveAddedApps(keys, BeyondTexts.TurningOff)) { UpdateAppSettings(); return; }
            }
            preferences.BeyondArtCraft = on;
            bool some = (preferences.CustomApps ?? new string[0]).Length > 0;
            string result = on ? some ? BeyondTexts.TurnedOnWith : BeyondTexts.TurnedOn : BeyondTexts.TurnedOff;
            try { WritePreferences(); }
            catch (IOException) { result += " This could not be saved."; }
            catch (UnauthorizedAccessException) { result += " This could not be saved."; }
            // The apps, the packs' art for them and the expanded packs come and go with the setting.
            if (some) await RefreshInstalledApps(); else { UseAddedApps(); ReloadPacks(null, null); }
            status.Text = result;
            // So do the new ones among those packs. A check that is under way counts for the setting as it was; the next one
            // is due at once then.
            packCheckGeneration++; SetPackUpdateCheck(null); nextPackCheck = DateTime.MinValue;
            if (automaticPackChecks) { Task check = CheckForPackUpdates(); }
        }

        // A question with its two answers in words: the first is the one Enter takes.
        bool AskBeyond(string title, string message, string yes, string no)
        {
            using (Form dialog = new Form { Text = title, Name = "BeyondQuestion", Font = Font, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(520, 210), MinimizeBox = false, MaximizeBox = false,
                ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.FixedDialog }) {
                TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 1, RowCount = 2 };
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                Label note = new Label { Text = message, Dock = DockStyle.Fill, UseMnemonic = false };
                FlowLayoutPanel buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Margin = Padding.Empty };
                Button accept = new Button { Text = yes, Name = "BeyondYes", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(110, 32), Tag = "PrimaryAction", UseMnemonic = false };
                Button decline = new Button { Text = no, Name = "BeyondNo", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(110, 32), UseMnemonic = false };
                buttons.Controls.Add(decline); buttons.Controls.Add(accept);
                layout.Controls.Add(note, 0, 0); layout.Controls.Add(buttons, 0, 1); dialog.Controls.Add(layout);
                dialog.AcceptButton = accept; dialog.CancelButton = decline;
                // A longer text gets the height its lines take.
                int width = dialog.ClientSize.Width - layout.Padding.Horizontal - note.Margin.Horizontal;
                int needed = TextRenderer.MeasureText(message, Font, new Size(width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + layout.Padding.Vertical + 70;
                if (needed > dialog.ClientSize.Height) dialog.ClientSize = new Size(dialog.ClientSize.Width, Math.Min(needed, 640));
                ApplyDialogAppearance(dialog);
                return dialog.ShowDialog(this) == DialogResult.OK;
            }
        }
        // The apps a pack has art for that are on this PC and not added yet, which the user did not say "Not now" to since
        // BetterIcon started. True when they were added: the apps and the packs were read again.
        readonly HashSet<string> declinedBeyond = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        async Task<bool> OfferBeyondApps(ThemeEntry selected)
        {
            if (busy || !preferences.BeyondArtCraft || selected == null) return false;
            // The apps the pack has an icon for, or art for their files.
            HashSet<string> wanted = new HashSet<string>((selected.BeyondIcons ?? new Dictionary<string, string>()).Keys.Concat((selected.BeyondFileIcons ?? new Dictionary<string, string>()).Keys), StringComparer.OrdinalIgnoreCase);
            if (wanted.Count == 0) return false;
            KeyValuePair<string, string>[] found = AppCandidates().Where(app => { string key = ArtCraftApps.CustomKey(app.Key); return wanted.Contains(key) && !declinedBeyond.Contains(key) && AddAppProblem(app.Value) == null; }).ToArray();
            int room = ArtCraftApps.MoreCustom - (preferences.CustomApps ?? new string[0]).Length;
            found = found.Take(Math.Max(0, room)).ToArray();
            if (found.Length == 0) return false;
            string names = AppNames.Join(found.Select(app => app.Key).ToArray());
            if (!AskBeyond(BeyondTexts.OfferTitle, String.Format(found.Length == 1 ? BeyondTexts.OfferOne : BeyondTexts.OfferMany, selected.PackTitle, names), found.Length == 1 ? BeyondTexts.OfferYesOne : BeyondTexts.OfferYesMany, BeyondTexts.OfferNo)) {
                foreach (KeyValuePair<string, string> app in found) declinedBeyond.Add(ArtCraftApps.CustomKey(app.Key));
                return false;
            }
            preferences.CustomApps = (preferences.CustomApps ?? new string[0]).Concat(found.Select(app => app.Key)).ToArray();
            try { WritePreferences(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            await RefreshInstalledApps();
            return true;
        }

        // ---- Adding and removing --------------------------------------------------------------------------------
        // Where BetterIcon looks for shortcuts: the Desktop and the Start menu, the user's own and the shared ones.
        string[] AddedAppRoots()
        {
            if (fixtureSettings != null) return (fixtureSettings.ShortcutDirectory ?? new string[0]).Concat(fixtureSettings.SharedShortcutDirectory ?? new string[0]).Where(root => !String.IsNullOrEmpty(root)).ToArray();
            return new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.CommonPrograms }
                .Select(folder => Environment.GetFolderPath(folder)).Where(root => !String.IsNullOrEmpty(root)).ToArray();
        }
        // Every shortcut below a folder. A folder that can't be read, and one that is a link, has none.
        static IEnumerable<string> ShortcutsBelow(string root)
        {
            Stack<string> folders = new Stack<string>();
            folders.Push(root);
            while (folders.Count > 0) {
                string folder = folders.Pop();
                string[] files, inner;
                try { files = Directory.GetFiles(folder, "*.lnk"); inner = Directory.GetDirectories(folder); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                foreach (string file in files) if (file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) yield return file;
                foreach (string next in inner) {
                    bool link;
                    try { link = (File.GetAttributes(next) & FileAttributes.ReparsePoint) != 0; }
                    catch (IOException) { continue; }
                    catch (UnauthorizedAccessException) { continue; }
                    if (!link) folders.Push(next);
                }
            }
        }
        // The shortcuts an app can be added from, by name: one for each name that could be an app's and is no app of
        // BetterIcon's yet. Uninstallers, Setup and Help are left out, as among ArtCraft's own.
        internal List<KeyValuePair<string, string>> AppCandidates()
        {
            HashSet<string> taken = new HashSet<string>(PackLibrary.Applications, StringComparer.OrdinalIgnoreCase);
            List<KeyValuePair<string, string>> found = new List<KeyValuePair<string, string>>();
            foreach (string root in AddedAppRoots()) {
                foreach (string file in ShortcutsBelow(root)) {
                    string name = Path.GetFileNameWithoutExtension(file), key = ArtCraftApps.CustomKey(name);
                    if (key == null || NotAnApp.IsMatch(AppNames.Fold(name)) || !taken.Add(key)) continue;
                    found.Add(new KeyValuePair<string, string>(name, file));
                }
            }
            return found.OrderBy(pair => pair.Key, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        // Why an app by this name can't be added, or null when it can.
        string AddNameProblem(string name)
        {
            string key = ArtCraftApps.CustomKey(name);
            if (key == null) return String.Format(BeyondTexts.NoName, name);
            string known = PackLibrary.Applications.FirstOrDefault(app => String.Equals(app, key, StringComparison.OrdinalIgnoreCase));
            if (known != null) return String.Format(ArtCraftApps.IsCustom(known) ? BeyondTexts.AlreadyAdded : BeyondTexts.AlreadyArtCraft, AppNames.Display(known));
            string[] names = preferences.CustomApps ?? new string[0];
            if (names.Any(added => String.Equals(ArtCraftApps.CustomKey(added), key, StringComparison.OrdinalIgnoreCase))) return String.Format(BeyondTexts.AlreadyAdded, name);
            if (names.Length >= ArtCraftApps.MoreCustom) return BeyondTexts.TooMany;
            return null;
        }
        // Why a shortcut's app can't be added, or null when it can.
        internal string AddAppProblem(string shortcut)
        {
            string problem = AddNameProblem(Path.GetFileNameWithoutExtension(shortcut ?? ""));
            if (problem != null) return problem;
            string full;
            try { full = Path.GetFullPath(shortcut); }
            catch (Exception error) { if (!(error is ArgumentException) && !(error is IOException) && !(error is NotSupportedException)) throw; return BeyondTexts.Elsewhere; }
            if (!AddedAppRoots().Any(root => full.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))) return BeyondTexts.Elsewhere;
            // What the worker lists: a shortcut that starts a program file.
            string arguments;
            return ProgramOf(full, out arguments) == null ? BeyondTexts.NoProgram : null;
        }
        // The program file a shortcut starts, and its arguments, or null when it starts none.
        static string ProgramOf(string shortcut, out string arguments)
        {
            arguments = "";
            try {
                LinkInfo link = ShellLink.Read(shortcut);
                string target = Environment.ExpandEnvironmentVariables(link.LaunchTarget ?? "");
                if (!String.IsNullOrEmpty(link.InstallerIdentity) && target.StartsWith("3:", StringComparison.Ordinal)) target = target.Substring(2);
                arguments = link.Arguments ?? "";
                return target.Length > 0 && File.Exists(target) ? Path.GetFullPath(target) : null;
            }
            catch (Exception error) {
                if (!(error is IOException) && !(error is UnauthorizedAccessException) && !(error is System.Runtime.InteropServices.COMException) && !(error is ArgumentException) && !(error is NotSupportedException)) throw;
                return null;
            }
        }
        // Where BetterIcon makes a shortcut for a program the user added by its file: the user's own Start menu.
        string MadeShortcutFolder()
        {
            if (fixtureSettings != null) return (fixtureSettings.ShortcutDirectory ?? new string[0]).FirstOrDefault(root => !String.IsNullOrEmpty(root));
            return Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        }
        // A program's name for its shortcut: the description in its file, else its product's name, else its file's name.
        internal static string ProgramName(string program)
        {
            string fallback = Path.GetFileNameWithoutExtension(program);
            try {
                FileVersionInfo info = FileVersionInfo.GetVersionInfo(program);
                foreach (string named in new[] { info.FileDescription, info.ProductName }) {
                    string clean = ShortcutName(named);
                    if (clean != null && ArtCraftApps.CustomKey(clean) != null) return clean;
                }
            }
            catch (FileNotFoundException) { }
            return ShortcutName(fallback) ?? fallback;
        }
        static string ShortcutName(string name)
        {
            if (String.IsNullOrWhiteSpace(name)) return null;
            char[] invalid = Path.GetInvalidFileNameChars();
            string clean = Regex.Replace(new string(name.Where(letter => !invalid.Contains(letter) && !Char.IsControl(letter)).ToArray()), @"\s+", " ").Trim().TrimEnd('.').Trim();
            return clean.Length == 0 || clean.Length > 64 ? null : clean;
        }
        // A program file the user chose. The shortcut on the Desktop or in the Start menu that starts it with no arguments
        // names its app; with none, BetterIcon makes one in the Start menu (make), named for the program. Returns why the
        // program can't be added, or null. Reads shortcuts only: nothing is made here.
        string ShortcutForProgram(string program, out string shortcut, out bool make)
        {
            shortcut = null; make = false;
            string full;
            try { full = Path.GetFullPath(program ?? ""); }
            catch (Exception error) { if (!(error is ArgumentException) && !(error is IOException) && !(error is NotSupportedException)) throw; full = ""; }
            if (!full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(full)) return String.Format(BeyondTexts.NotAProgram, Path.GetFileName(program ?? ""));
            List<string> starting = new List<string>();
            foreach (string root in AddedAppRoots())
                foreach (string file in ShortcutsBelow(root)) {
                    string arguments;
                    if (String.Equals(ProgramOf(file, out arguments), full, StringComparison.OrdinalIgnoreCase) && arguments.Trim().Length == 0) starting.Add(file);
                }
            if (starting.Count > 0) {
                shortcut = starting.FirstOrDefault(file => AddAppProblem(file) == null) ?? starting[0];
                return null;
            }
            string name = ProgramName(full), problem = AddNameProblem(name), folder = MadeShortcutFolder();
            if (problem != null) return problem;
            if (String.IsNullOrEmpty(folder)) return BeyondTexts.Elsewhere;
            shortcut = Path.Combine(folder, name + ".lnk");
            if (File.Exists(shortcut)) { string taken = shortcut; shortcut = null; return String.Format(BeyondTexts.NameTaken, Path.GetFileNameWithoutExtension(taken)); }
            make = true;
            return null;
        }
        async Task AddAppFromDialog()
        {
            if (busy || !preferences.BeyondArtCraft) return;
            string shortcut;
            using (AddAppDialog dialog = new AddAppDialog(AppCandidates())) {
                ApplyDialogAppearance(dialog);
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                shortcut = dialog.SelectedShortcut;
            }
            string problem = await AddApp(shortcut);
            if (problem != null) AppAppearance.Message(this, BeyondTexts.AddTitle, problem, appearancePalette, false);
        }
        // Adds the app a shortcut names, or the program a program file is. Returns why it could not, or null when it is added.
        internal async Task<string> AddApp(string chosen)
        {
            const string Busy = "BetterIcon is busy. Try again in a moment.";
            if (busy) return Busy;
            if (!preferences.BeyondArtCraft) return BeyondTexts.SettingOff;
            string shortcut = chosen, program = null;
            bool make = false;
            if (!String.Equals(Path.GetExtension(chosen ?? ""), ".lnk", StringComparison.OrdinalIgnoreCase)) {
                program = chosen;
                string found = null, why = null;
                bool fresh = false;
                // Every shortcut is read to find the one that starts it; that is done away from the window.
                why = await Task.Run(() => ShortcutForProgram(program, out found, out fresh));
                if (busy) return Busy;
                if (why != null) { status.Text = why; return why; }
                shortcut = found; make = fresh; program = Path.GetFullPath(program);
            }
            string problem = make ? null : AddAppProblem(shortcut);
            if (problem != null) { status.Text = problem; return problem; }
            string name = Path.GetFileNameWithoutExtension(shortcut);
            if (make) {
                try { ShellLink.Create(shortcut, program, name); }
                catch (Exception error) {
                    if (!(error is IOException) && !(error is UnauthorizedAccessException) && !(error is System.Runtime.InteropServices.COMException)) throw;
                    status.Text = error.Message; return error.Message;
                }
                preferences.MadeShortcuts = (preferences.MadeShortcuts ?? new string[0]).Concat(new[] { shortcut }).ToArray();
            }
            preferences.CustomApps = (preferences.CustomApps ?? new string[0]).Concat(new[] { name }).ToArray();
            try { WritePreferences(); }
            catch (Exception error) {
                if (!(error is IOException) && !(error is UnauthorizedAccessException)) throw;
                preferences.CustomApps = preferences.CustomApps.Take(preferences.CustomApps.Length - 1).ToArray();
                if (make) {
                    preferences.MadeShortcuts = preferences.MadeShortcuts.Take(preferences.MadeShortcuts.Length - 1).ToArray();
                    try { File.Delete(shortcut); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
                status.Text = error.Message; return error.Message;
            }
            await RefreshInstalledApps();
            status.Text = String.Format(make ? BeyondTexts.AddedMade : BeyondTexts.Added, name);
            return null;
        }
        // Programs Windows itself starts files with, or that only host another program's code. A shortcut to one names
        // no program of the added app's own, so the app has no file types.
        static readonly HashSet<string> HostPrograms = new HashSet<string>(new[] { "explorer", "cmd", "powershell", "pwsh", "wscript", "cscript", "mshta", "rundll32", "conhost", "wt", "msiexec",
            "python", "pythonw", "py", "pyw", "java", "javaw", "node", "dotnet", "update" }, StringComparer.OrdinalIgnoreCase);
        // The program of each added app, by its full path: the one its shortcuts start, when they start it without
        // arguments and name one program between them. Its file types are the ones that program opens. A shortcut that
        // starts a program with arguments, as PhotoCraft with Roodini starts Python with its script, names none; neither
        // does one that starts a host, an ArtCraft program, or a program another added app also starts. A shortcut that starts
        // the app at sign-in is not looked at beside its other one: Arke's, with --background, had cost the app its file types.
        internal Dictionary<string, string> AddedPrograms()
        {
            var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (catalog == null || catalog.Apps == null) return found;
            var shared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (IGrouping<string, AppEntry> group in LaunchEntries.Opening(catalog.Apps, StartupRoots()).Where(entry => !entry.DeveloperBuild && entry.Application != null && ArtCraftApps.IsCustom(entry.Application)).GroupBy(entry => entry.Application)) {
                if (group.Any(entry => !String.IsNullOrWhiteSpace(entry.Arguments))) continue;
                string[] targets = group.Select(entry => ProgramPath(entry.Target)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (targets.Length != 1 || targets[0] == null) continue;
                string program = targets[0], other;
                if (HostPrograms.Contains(Path.GetFileNameWithoutExtension(program))) continue;
                string named = ProjectIconStore.ProgramApplication(program);
                if (named != null && !ArtCraftApps.IsCustom(named)) continue;
                if (found.TryGetValue(program, out other) && other != group.Key) { shared.Add(program); continue; }
                found[program] = group.Key;
            }
            foreach (string program in shared) found.Remove(program);
            return found;
        }
        static string ProgramPath(string target)
        {
            if (String.IsNullOrWhiteSpace(target)) return null;
            try {
                string full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(target.Trim().Trim('"')));
                return full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(full) ? full : null;
            }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (PathTooLongException) { return null; }
            catch (System.Security.SecurityException) { return null; }
        }
        // The file types that have an added app's art for its files get their own icons back, as the app's shortcuts do.
        Task<int> RestoreAddedAppFiles(string application)
        {
            string directory = FileIconDirectory();
            bool live = fixtureLog == null;
            string key = FileIconClassesKey(directory, live);
            return Task.Run(() => {
                if (!Directory.Exists(directory)) return 0;
                using (RegistryKey overlay = live ? Registry.CurrentUser.OpenSubKey(key, true) : Registry.CurrentUser.CreateSubKey(key))
                using (RegistryKey choices = live ? Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts") : null) {
                    if (overlay == null) return 0;
                    return new ProjectIconStore(directory, live ? Registry.ClassesRoot : overlay, overlay, choices, live).RestoreUnlisted(application);
                }
            });
        }
        // Gives each of these added apps its own icons back. False, with the reason told, when one could not be.
        async Task<bool> LeaveAddedApps(string[] keys, string message)
        {
            SetBusy(true, message);
            try {
                await WaitForReconcile();
                foreach (string key in keys) await RestoreAddedApp(key);
                return true;
            }
            catch (Exception error) { Report(error); return false; }
            finally { SetBusy(false, null); }
        }
        internal async Task RemoveAddedApp(string key, bool ask)
        {
            if (busy || !ArtCraftApps.IsCustom(key)) return;
            string name = AppNames.Display(key);
            // The shortcut BetterIcon made for a program added by its file goes with the app.
            Func<string, bool> mine = path => String.Equals(ArtCraftApps.CustomKey(Path.GetFileNameWithoutExtension(path)), key, StringComparison.OrdinalIgnoreCase);
            string[] made = (preferences.MadeShortcuts ?? new string[0]).Where(mine).Where(File.Exists).ToArray();
            string question = String.Format(BeyondTexts.RemoveQuestion, name) + (made.Length > 0 ? String.Format(BeyondTexts.RemoveMade, name) : "");
            if (ask && !AskBeyond(BeyondTexts.RemoveTitle, question, BeyondTexts.RemoveYes, BeyondTexts.Cancel)) return;
            if (!await LeaveAddedApps(new[] { key }, String.Format(BeyondTexts.Removing, name))) return;
            preferences.CustomApps = (preferences.CustomApps ?? new string[0]).Where(added => !String.Equals(ArtCraftApps.CustomKey(added), key, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (preferences.AppliedArtwork != null) preferences.AppliedArtwork.Remove(key);
            string result = String.Format(made.Length > 0 ? BeyondTexts.RemovedMade : BeyondTexts.Removed, name);
            List<string> kept = new List<string>();
            foreach (string path in made) {
                try { File.Delete(path); }
                catch (Exception error) {
                    if (!(error is IOException) && !(error is UnauthorizedAccessException)) throw;
                    kept.Add(path); result = String.Format(BeyondTexts.Removed, name) + " " + error.Message;
                }
            }
            preferences.MadeShortcuts = (preferences.MadeShortcuts ?? new string[0]).Where(path => !mine(path) || kept.Contains(path)).ToArray();
            try { WritePreferences(); }
            catch (IOException) { result += " This could not be saved."; }
            catch (UnauthorizedAccessException) { result += " This could not be saved."; }
            await RefreshInstalledApps();
            status.Text = result;
        }
        // The app's own icons, everywhere, without the review a Restore shows: the user has just said so. Called with the
        // window busy. A shared shortcut asks Windows for an administrator, and a refusal there is thrown.
        async Task RestoreAddedApp(string application)
        {
            await RestoreAddedAppFiles(application);
            WorkerReply preview = await worker.Run(new WorkerRequest { Action = "RestorePreview", Scope = "Both", Application = application }, false);
            ResultItem unread = preview.Results.FirstOrDefault(row => row.Status == "Unreadable");
            if (unread != null) throw new IOException(unread.Message);
            ResultItem[] own = preview.Results.Where(row => row.Scope != "AllUsers").ToArray(), shared = preview.Results.Where(row => row.Scope == "AllUsers").ToArray();
            // These shortcuts are not kept at their own icon as a restored ArtCraft app's are: the app is no app of
            // BetterIcon's from now on.
            Action<string, ResultItem[]> written = (half, rows) => {
                ForgetReapplyItems(half, rows, "Restored"); RememberOwnWrites(rows, false);
                HashSet<string> gone = new HashSet<string>(rows.Select(row => row.Shortcut ?? ""), StringComparer.OrdinalIgnoreCase);
                preferences.DefaultShortcuts = (preferences.DefaultShortcuts ?? new string[0]).Where(path => !gone.Contains(path)).ToArray();
            };
            if (own.Length > 0) {
                WorkerReply result = await worker.Run(new WorkerRequest { Action = "Restore", Scope = "CurrentUser", Application = application, ExpectedStateHash = preview.StateHash }, false);
                written("CurrentUser", result.Results);
            }
            if (shared.Length > 0) {
                WorkerReply result = await RunShared(new WorkerRequest { Action = "Restore", Scope = "AllUsers", Application = application, ExpectedStateHash = preview.SharedStateHash },
                    () => shared.Select(row => new ResultItem { Shortcut = row.Shortcut, Status = "Restored", Message = "", Scope = "AllUsers" }).ToArray());
                written("AllUsers", result.Results); SharedScopeChanged();
            }
        }

        // ---- An icon chosen on a Launcher tile ------------------------------------------------------------------
        // The pack the icon was saved in goes onto that one app's shortcuts, everywhere, with no review: choosing the
        // icon was the decision. The other apps' shortcuts, and the pack later shortcuts get, stay as they are.
        internal async Task ApplyToApp(ThemeEntry selected, string application)
        {
            if (busy || selected == null) return;
            string name = AppNames.Display(application);
            bool refresh = false;
            AppEntry[] fresh = null;
            SetBusy(true, String.Format(BeyondTexts.Applying, name));
            try {
                await WaitForReconcile();
                WorkerReply preview = await worker.Run(new WorkerRequest { Action = "Preview", Theme = selected.Id, Scope = "Both", Application = application }, false);
                Func<PlanItem, bool> ready = item => item.Status == "Ready" && !ChangedOutside(item.Change);
                PlanItem[] own = preview.Plan.Where(item => item.Scope != "AllUsers").ToArray(), shared = preview.Plan.Where(item => item.Scope == "AllUsers").ToArray();
                int done = 0, left = preview.Plan.Count(item => !ready(item));
                string trouble = null;
                Action<string, ResultItem[]> written = (half, rows) => {
                    int changed = rows.Count(row => row.Status == "Applied" || row.Status == "Unchanged");
                    done += changed; left += rows.Count(row => row.Status == "Failed");
                    ForgetReapplyItems(half, rows, "Applied", "Unchanged"); RememberOwnWrites(rows, false); RememberRestoredShortcuts(rows, false);
                    refresh = true;
                };
                if (own.Any(ready)) {
                    WorkerReply result = await worker.Run(new WorkerRequest { Action = "Apply", Theme = selected.Id, Scope = "CurrentUser", Application = application, ExpectedPlan = own }, false);
                    written("CurrentUser", result.Results); fresh = result.Apps;
                }
                if (shared.Any(ready)) {
                    bool elevated = fixtureSettings == null && !IsAdministrator();
                    try {
                        WorkerReply result = await RunShared(new WorkerRequest { Action = "Apply", Theme = selected.Id, Scope = "AllUsers", Application = application, ExpectedPlan = shared },
                            () => shared.Select(item => new ResultItem { Shortcut = item.Shortcut, Status = ready(item) ? "Applied" : item.Status, Message = ready(item) ? "" : item.Reason, Scope = "AllUsers" }).ToArray());
                        written("AllUsers", result.Results); SharedScopeChanged();
                        // An elevated worker may run under another account: the catalog is read again.
                        fresh = elevated ? null : result.Apps ?? fresh;
                    }
                    catch (Exception error) {
                        // With the user's own shortcuts already changed, a declined or failed request is told on the status line.
                        if (done == 0) throw;
                        trouble = SharedFailure(error, "Only your own shortcuts changed.");
                    }
                }
                if (done > 0) RememberAppliedIcons(selected, application);
                status.Text = trouble ?? (done == 0 ? String.Format(BeyondTexts.NoShortcuts, name, selected.Name)
                    : (done == 1 ? String.Format(BeyondTexts.AppliedOne, name) : String.Format(BeyondTexts.AppliedMany, name, done))
                        + (left == 0 ? "" : left == 1 ? BeyondTexts.LeftOne : String.Format(BeyondTexts.LeftMany, left)));
            }
            catch (Exception error) { Report(error); }
            finally { SetBusy(false, null); }
            if (refresh) {
                string told = status.Text;
                await RefreshAfterChange(fresh);
                status.Text = told;
            }
        }
        // The Launcher shows this pack from now on: it is the applied one with the chosen icon in it. What the tiles
        // of apps it has no art for showed until now, they keep showing.
        // Only the one app's shortcuts changed. The pack becomes the one the Launcher shows, and every other app of it keeps
        // the artwork its tile showed: what is recorded for it, else the art of the pack that was applied until now, else
        // its shortcut's own icon (an empty record). So art in the pack that was never applied is not shown as if it were.
        void RememberAppliedIcons(ThemeEntry selected, string application)
        {
            Dictionary<string, string> art = new Dictionary<string, string>(preferences.AppliedArtwork ?? new Dictionary<string, string>());
            ThemeEntry before = AppliedTheme();
            foreach (ThemeIcon icon in selected.Icons) {
                if (icon.Application == application) { art[icon.Application] = PreviewPath(icon); continue; }
                if (art.ContainsKey(icon.Application)) continue;
                ThemeIcon shown = before == null || before.IsDefault ? null : before.Icons.FirstOrDefault(old => old.Application == icon.Application);
                art[icon.Application] = shown == null ? "" : PreviewPath(shown);
            }
            preferences.AppliedTheme = selected.Id; preferences.AppliedArtwork = art;
            SavePreferences();
        }
        // The pack a Launcher tile's Choose icon saves in: the applied pack. A personal pack edited since it was applied has
        // a newer revision, which AppliedTheme does not find; the pack as it is now is that same pack, so the icon joins it
        // and no new pack is started.
        ThemeEntry AppliedPack()
        {
            ThemeEntry applied = AppliedTheme();
            string id = preferences.AppliedTheme;
            if (applied != null || catalog == null || String.IsNullOrEmpty(id) || !id.StartsWith("User/", StringComparison.Ordinal)) return applied;
            string[] parts = id.Split('/');
            return parts.Length != 3 ? null : catalog.Themes.FirstOrDefault(theme => theme.Managed && theme.LibraryId == parts[1] && !theme.NeedsDownload);
        }
    }
}
