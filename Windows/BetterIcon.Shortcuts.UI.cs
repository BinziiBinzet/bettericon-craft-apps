using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BetterIcon.Tray
{
    // What the window before an Apply or a Restore says, the status line after it, and the list behind that line's Show.
    public static class ChangeTexts
    {
        public const string ApplyTitle = "Apply icons", RestoreTitle = "Restore icons", ApplyFilesTitle = "Apply file icons", RestoreFilesTitle = "Restore file icons";
        public const string ApplyHeading = "Apply {0}?", RestoreHeading = "Restore the original icons?", RestoreOneHeading = "Restore {0} icon?", RestoreFilesHeading = "Restore the original file icons?";
        public const string GetOne = "{0} gets its icon. You can put the original one back at any time.", GetMany = "{0} of your apps get its icons. You can put the original ones back at any time.";
        public const string BackOne = "{0} gets its own icon back.", BackMany = "{0} apps get their own icons back.";
        // File types are counted here, and only the list names them.
        public const string OneFile = "1 file type", GetFiles = "{0} file types get its icons. You can put the original ones back at any time.", BackFiles = "{0} file types get their own icons back.";
        public const string Shared = "Also change the shortcuts all users share", SharedAsks = "Windows asks for permission.", SharedOnly = "Windows asks for permission, because all users share these shortcuts.";
        // Where Windows gives permission without a question, nothing asks.
        public const string SharedSilent = "All users share these shortcuts.";
        public const string SharedTip = "The shortcuts on the Desktop and in the Start menu of everyone who uses this PC.";
        public const string Show = "Show the {0} apps", ShowSome = "Show the apps", ShowOne = "Show details", ShowTip = "List the apps and what happens to each.", ListName = "The apps, and what happens to each";
        public const string ShowFiles = "Show the {0} file types", ShowSomeFiles = "Show the file types", ShowFilesTip = "List the file types and what happens to each.", FilesName = "The file types, and what happens to each";
        public const string Apply = "Apply", ApplyTip = "Change these icons now. BetterIcon keeps the original ones.", Restore = "Restore", RestoreTip = "Put the original icons back now.";
        public const string Cancel = "Cancel", CancelTip = "Close without changing any icons.", Close = "Close", CloseTip = "Close this list.";
        // A row of the list before a change, and of the one afterwards, which has only what was left.
        public const string GetsIcon = "Gets the pack's icon", GetsOwn = "Gets its own icon back", OneStays = "{0}, but 1 shortcut stays", SomeStay = "{0}, but {1} shortcuts stay";
        public const string Stays = "Stays: {0}", OneLeft = "1 shortcut stays: {0}", SomeLeft = "{1} shortcuts stay: {0}";
        // Why something stays as it is.
        public const string NoIcon = "the pack has no icon for it", SeveralIcons = "the pack has several images for it", Outside = "changed outside BetterIcon", Updating = "being updated right now";
        public const string Unread = "its record can't be read", NotChosen = "all users share it", NoPermission = "Windows got no permission";
        public const string OriginalLost = "its saved original is missing or damaged", OriginalOther = "its saved original starts another program";
        public const string OtherApp = "another app opens it", NoApp = "no app opens it", SharesIcon = "it shares its icon with other file types", StrangeIcon = "its icon can't be read", LostImage = "its image in the pack is missing or damaged";
        // What the tooltip of a file type says besides.
        public const string AllFiles = "It gets the icon the pack has for all of {0} files.", OpenWithToo = "{0} icon in Open with menus may change too.";
        public const string OwnShortcuts = "Your own shortcuts", SharedShortcuts = "The shared shortcuts";
        public const string UnreadOwn = "BetterIcon can't read its record of your own shortcuts (manifest.json), so they stay as they are.";
        public const string UnreadShared = "BetterIcon can't read its record of the shared shortcuts (manifest.json), so they stay as they are.";
        public const string UnreadBoth = "BetterIcon can't read its records of your shortcuts (manifest.json), so they stay as they are.";
        // The status line afterwards.
        public const string AppliedOne = "{0} has {1} icon.", AppliedMany = "{0} apps have {1} icons.", RestoredOne = "{0} has its own icon back.", RestoredMany = "{0} apps have their own icons back.";
        public const string AppliedFiles = "{0} file types have {1} icons.", RestoredFiles = "{0} file types have their own icons back.";
        public const string Originals = "The original icons are in use.", OriginalFiles = "The original file icons are in use.", OwnAlready = "{0} has its own icon already.";
        public const string Nothing = "No icons changed.", NoShortcuts = "BetterIcon found no shortcuts of your apps.", NoneHere = "This pack has no icon for your apps.";
        public const string NoFiles = "No file icons changed.", NoneOpens = "Your apps open none of this pack's file types by default.";
        public const string LeftOne = "1 app was left as it is.", LeftMany = "{0} apps were left as they are.", LeftShortcut = "1 shortcut was left as it is.", LeftShortcuts = "{0} shortcuts were left as they are.";
        public const string LeftFile = "1 file type was left as it is.", LeftFiles = "{0} file types were left as they are.";
        public const string Refused = "Without permission, the shared shortcuts stay as they are.", SharedFailed = "The shared shortcuts were not changed: {0}";
        public const string Left = "Show", LeftTip = "Show lists what was left as it is, and why.", LeftTitle = "Left as they are";
        // What an Apply or a Restore was to change is no longer as the window showed it, or a Restore couldn't write its records in the
        // end. After the sentence that says so comes what to do. again: the button or the menu item that was chosen.
        public static Exception Changed(Exception error, string again)
        {
            bool more = new[] { " changed while this window was open. No icons changed.", " Your icons changed." }.Any(end => error.Message.EndsWith(end, StringComparison.Ordinal));
            return more ? new IOException(error.Message + " Choose " + again.TrimEnd('.') + " again.", error) : error;
        }
        // "PhotoCraft's", and "Squares'".
        public static string Of(string name) { return name + (name.EndsWith("s", StringComparison.OrdinalIgnoreCase) ? "'" : "'s"); }
    }

    // One shortcut in an Apply or a Restore, and what becomes of it. Or one file type, which is an app of its own here, with what
    // the tooltip says of it in the place of a path.
    public sealed class ShortcutChange
    {
        // App tells its app from the others, and Name is what the lists call that app.
        public string App, Name, Path;
        // One that everyone on this PC shares.
        public bool Shared;
        // Why it stays as it is. Null for one that changes.
        public string Stays;
        // The pack has no icon for its app, or no app of BetterIcon's opens the file type: nobody waits for it to change.
        public bool NoIcon;
        public bool Left { get { return Stays != null && !NoIcon; } }
        public static string[] Apps(IEnumerable<ShortcutChange> shortcuts) { return shortcuts.Select(one => one.App).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(); }
    }

    // An app in a list, and what is said of it.
    public sealed class AppRow
    {
        public string Key, Name, What, Tip;
        // These shortcuts by their apps: first the apps that change, then those that stay as they are, each part by name. what
        // is said of those that change, or null for a list of what was left. shared: whether the shortcuts all users share
        // change too.
        public static AppRow[] Of(IEnumerable<ShortcutChange> shortcuts, string what, bool shared)
        {
            Func<ShortcutChange, string> reason = one => one.Stays ?? (one.Shared && !shared ? ChangeTexts.NotChosen : null);
            return shortcuts.GroupBy(one => one.App, StringComparer.OrdinalIgnoreCase).Select(app => {
                string[] stay = app.OrderBy(one => one.Stays == null).Select(reason).Where(text => text != null).ToArray();
                bool all = stay.Length == app.Count();
                return new { All = all, Row = new AppRow { Key = app.Key, Name = app.First().Name,
                    What = stay.Length == 0 ? what : all ? String.Format(ChangeTexts.Stays, stay[0]) : what == null ? String.Format(stay.Length == 1 ? ChangeTexts.OneLeft : ChangeTexts.SomeLeft, stay[0], stay.Length)
                        : String.Format(stay.Length == 1 ? ChangeTexts.OneStays : ChangeTexts.SomeStay, what, stay.Length),
                    Tip = String.Join(Environment.NewLine, app.Select(one => String.Join(" \u00B7 ", new[] { one.Path, reason(one) }.Where(text => !String.IsNullOrEmpty(text))))) } };
            }).OrderBy(app => app.All).ThenBy(app => app.Row.Name, StringComparer.CurrentCultureIgnoreCase).Select(app => app.Row).ToArray();
        }
    }

    // Apps, one to a row, each with what is said of it. The tooltip of a row has the paths behind it.
    public sealed class AppRowList : ListView
    {
        readonly ToolTip tips = new ToolTip();
        // What it holds. Its items can't be asked while Windows makes the list, which changes its size on the way.
        AppRow[] rows = new AppRow[0];
        public AppRowList()
        {
            View = View.Details; HeaderStyle = ColumnHeaderStyle.None; FullRowSelect = true; MultiSelect = false; HideSelection = false; BorderStyle = BorderStyle.FixedSingle;
            Columns.Add("App"); Columns.Add("What happens");
        }
        public AppRow Chosen { get { return SelectedItems.Count == 0 ? null : (AppRow)SelectedItems[0].Tag; } }
        public void Fill(IEnumerable<AppRow> wanted)
        {
            rows = wanted.ToArray();
            BeginUpdate();
            Items.Clear();
            Items.AddRange(rows.Select(row => new ListViewItem(new[] { row.Name, row.What ?? "" }) { Tag = row, ToolTipText = row.Tip ?? "" }).ToArray());
            EndUpdate();
            FitColumns();
        }
        // The names take the room they need, up to half of it where something is said of them.
        void FitColumns()
        {
            int room = ClientSize.Width, name = rows.Select(row => TextRenderer.MeasureText(row.Name, Font).Width).DefaultIfEmpty(0).Max() + 16;
            name = rows.All(row => row.What == null) ? room : Math.Min(name, room / 2);
            if (Columns[0].Width != name) Columns[0].Width = name;
            if (Columns[1].Width != room - name) Columns[1].Width = room - name;
        }
        // The height for so many of its rows.
        public int HeightOf(int rows) { return Math.Max(1, rows) * (Items.Count == 0 ? Font.Height + 4 : GetItemRect(0).Height) + Height - ClientSize.Height; }
        protected override void OnClientSizeChanged(EventArgs e) { base.OnClientSizeChanged(e); FitColumns(); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            ListViewItem under = HitTest(e.Location).Item;
            string tip = under == null ? "" : under.ToolTipText;
            if (tips.GetToolTip(this) != tip) tips.SetToolTip(this, tip);
        }
        protected override void Dispose(bool disposing) { if (disposing) tips.Dispose(); base.Dispose(disposing); }
    }

    // A link in a dialog. Enter follows it, where it would press the dialog's button.
    public sealed class DialogLink : LinkLabel { protected override bool IsInputKey(Keys keyData) { return keyData == Keys.Enter || base.IsInputKey(keyData); } }

    // The one window before an Apply or a Restore, of app icons or of file icons: what changes, whether the shortcuts all users
    // share change too, and the list of the apps or the file types for whoever wants to see it.
    public sealed class IconChangeDialog : Form
    {
        readonly ShortcutChange[] shortcuts;
        readonly bool restoring, files, both, onlyShared;
        readonly TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(20) };
        readonly Label sentence = new Label();
        readonly CheckBox shared = new CheckBox();
        readonly LinkLabel show = new DialogLink();
        readonly AppRowList list = new AppRowList();
        readonly Button accept = new Button();
        readonly ToolTip tips = new ToolTip();
        bool listed;
        // Whether the shortcuts all users share are to change.
        public bool WithShared { get { return onlyShared || (both && shared.Checked); } }

        // pack: the name of the pack to apply, or null for a Restore. app: the one app a Restore is for, or null. unread: that
        // a record can't be read, or null, and why. asks: whether Windows asks before the shared shortcuts change. files: these are
        // file types.
        public IconChangeDialog(string pack, string app, ShortcutChange[] shortcuts, string unread, string why, bool asks, Font font, bool files = false)
        {
            this.shortcuts = shortcuts; this.files = files; restoring = pack == null;
            onlyShared = shortcuts.Any(one => one.Stays == null && one.Shared); both = onlyShared && shortcuts.Any(one => one.Stays == null && !one.Shared);
            onlyShared = onlyShared && !both;
            Name = "IconChangeDialog"; Text = files ? restoring ? ChangeTexts.RestoreFilesTitle : ChangeTexts.ApplyFilesTitle : restoring ? ChangeTexts.RestoreTitle : ChangeTexts.ApplyTitle; Font = font;
            StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog; MinimizeBox = MaximizeBox = false; ShowInTaskbar = false;
            // Text grows with the display's scaling, and the window with the text. A label's words begin a little inside it: what
            // has a border stands flush with them.
            int width = 28 * font.Height, inside = font.Height / 6;
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Label heading = new Label { Text = !restoring ? String.Format(ChangeTexts.ApplyHeading, pack) : files ? ChangeTexts.RestoreFilesHeading : app == null ? ChangeTexts.RestoreHeading : String.Format(ChangeTexts.RestoreOneHeading, ChangeTexts.Of(app)),
                Font = new Font(font.FontFamily, font.Size + 3F, FontStyle.Bold) };
            Line(heading, "ChangeHeading", width, 8); Line(sentence, "ChangeSentence", width, 14);
            if (unread != null) {
                Label trouble = new Label { Text = unread, Tag = "ErrorText" };
                Line(trouble, "ChangeUnread", width, 14); tips.SetToolTip(trouble, why);
            }
            if (both) {
                shared.Name = "ChangeShared"; shared.Text = ChangeTexts.Shared; shared.Checked = true; shared.AutoSize = true; shared.UseMnemonic = false; shared.Margin = new Padding(inside, 0, 0, asks ? 2 : 14);
                shared.AccessibleDescription = asks ? ChangeTexts.SharedAsks : ChangeTexts.SharedTip; tips.SetToolTip(shared, ChangeTexts.SharedTip);
                shared.CheckedChanged += delegate { Describe(); };
                layout.Controls.Add(shared);
            }
            if (onlyShared || (both && asks)) {
                Label about = new Label { Text = both ? ChangeTexts.SharedAsks : asks ? ChangeTexts.SharedOnly : ChangeTexts.SharedSilent, Tag = "SecondaryText" };
                Line(about, "ChangeAsks", width, 14);
                // Under the words of the box, and a click on it is one on the box.
                if (both) {
                    using (Graphics screen = Graphics.FromHwnd(IntPtr.Zero)) about.Margin = new Padding(inside + CheckBoxRenderer.GetGlyphSize(screen, System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedNormal).Width + 3, 0, 0, 14);
                    about.Click += delegate { shared.Checked = !shared.Checked; shared.Focus(); };
                }
            }
            list.Name = "ChangeApps"; list.AccessibleName = files ? ChangeTexts.FilesName : ChangeTexts.ListName; list.Dock = DockStyle.Fill; list.Margin = new Padding(inside, 0, 0, 14); list.Visible = false;
            layout.Controls.Add(list);

            TableLayoutPanel foot = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 1, Margin = new Padding(0, 4, 0, 0) };
            foot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); foot.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); foot.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            show.Name = "ChangeShow"; show.AutoSize = true; show.UseMnemonic = false; show.LinkBehavior = LinkBehavior.AlwaysUnderline; show.Anchor = AnchorStyles.Left; show.Margin = Padding.Empty;
            show.AccessibleDescription = files ? ChangeTexts.ShowFilesTip : ChangeTexts.ShowTip; tips.SetToolTip(show, show.AccessibleDescription);
            show.LinkClicked += delegate { ShowApps(); };
            Choice(accept, "ChangeAccept", restoring ? ChangeTexts.Restore : ChangeTexts.Apply, restoring ? ChangeTexts.RestoreTip : ChangeTexts.ApplyTip, DialogResult.OK, tips); accept.Tag = "PrimaryAction";
            Button cancel = new Button(); Choice(cancel, "ChangeCancel", ChangeTexts.Cancel, ChangeTexts.CancelTip, DialogResult.Cancel, tips);
            foot.Controls.Add(show, 0, 0); foot.Controls.Add(accept, 1, 0); foot.Controls.Add(cancel, 2, 0);
            layout.Controls.Add(foot); Controls.Add(layout);
            AcceptButton = accept; CancelButton = cancel;
            ClientSize = new Size(width + layout.Padding.Horizontal, 200);
            Describe();
            ActiveControl = accept;
        }
        void Line(Label line, string name, int width, int gap)
        {
            line.Name = name; line.AutoSize = true; line.UseMnemonic = false; line.MaximumSize = new Size(width, 0); line.Margin = new Padding(0, 0, 0, gap);
            layout.Controls.Add(line);
        }
        internal static void Choice(Button button, string name, string text, string tip, DialogResult result, ToolTip tips)
        {
            button.Name = name; button.Text = text; button.UseMnemonic = false; button.AutoSize = true; button.AutoSizeMode = AutoSizeMode.GrowAndShrink; button.DialogResult = result;
            button.MinimumSize = new Size(100, 34); button.Padding = new Padding(10, 3, 10, 3); button.Margin = new Padding(8, 0, 0, 0); button.Anchor = AnchorStyles.Right;
            button.AccessibleDescription = tip; tips.SetToolTip(button, tip);
        }
        // What changes now, in the sentence, on the link and in the list.
        void Describe()
        {
            ShortcutChange[] going = shortcuts.Where(one => one.Stays == null && (WithShared || !one.Shared)).ToArray();
            int apps = ShortcutChange.Apps(going).Length;
            AppRow[] rows = AppRow.Of(shortcuts, restoring ? ChangeTexts.GetsOwn : ChangeTexts.GetsIcon, WithShared);
            sentence.Text = apps == 1 ? String.Format(restoring ? ChangeTexts.BackOne : ChangeTexts.GetOne, files ? ChangeTexts.OneFile : going[0].Name)
                : String.Format(files ? restoring ? ChangeTexts.BackFiles : ChangeTexts.GetFiles : restoring ? ChangeTexts.BackMany : ChangeTexts.GetMany, apps);
            show.Text = rows.Length == 1 ? ChangeTexts.ShowOne : apps == 1 ? files ? ChangeTexts.ShowSomeFiles : ChangeTexts.ShowSome : String.Format(files ? ChangeTexts.ShowFiles : ChangeTexts.Show, apps);
            // One app that changes altogether is all there is to say. The one file type has its name in the list alone.
            bool more = files || rows.Length > 1 || going.Length < shortcuts.Length;
            show.Visible = more && !listed; tips.SetToolTip(sentence, more ? "" : rows[0].Tip);
            // What is heard as the window opens, where the button has the focus.
            accept.AccessibleDescription = sentence.Text;
            list.Fill(rows);
            Fit();
        }
        void ShowApps()
        {
            listed = list.Visible = true; show.Visible = false;
            Fit();
            list.Focus();
        }
        // As high as what it says, and with the list as high as ten of its rows, or as many as the screen has room for.
        void Fit()
        {
            Func<int> needed = () => layout.GetPreferredSize(new Size(ClientSize.Width, 0)).Height;
            if (!listed) { ClientSize = new Size(ClientSize.Width, needed()); return; }
            Rectangle room = Screen.FromControl(this).WorkingArea;
            int frame = Height - ClientSize.Height;
            list.Height = list.HeightOf(Math.Min(10, list.Items.Count));
            int over = needed() + frame - room.Height;
            if (over > 0) list.Height = Math.Max(list.HeightOf(2), list.Height - over);
            ClientSize = new Size(ClientSize.Width, needed());
            Top = Math.Max(room.Top, Math.Min(Top, room.Bottom - Height));
        }
        protected override void Dispose(bool disposing) { if (disposing) tips.Dispose(); base.Dispose(disposing); }
    }

    // A list of apps in a window of its own: what a change left as it is, and why. An action is for the row that is chosen.
    public sealed class AppListDialog : Form
    {
        readonly AppRowList list = new AppRowList();
        readonly Button act;
        readonly ToolTip tips = new ToolTip();
        // The app the action was chosen for, and its row. The window can open again without that app, at the same place.
        public string Chosen { get; private set; }
        int place;
        public AppListDialog(string title, string note, string action, string actionTip, Font font)
        {
            Name = "AppListDialog"; Text = title; Font = font;
            StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog; MinimizeBox = MaximizeBox = false; ShowInTaskbar = false;
            int width = 28 * font.Height, inside = font.Height / 6;
            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(20) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.Controls.Add(new Label { Name = "AppListNote", Text = note, AutoSize = true, UseMnemonic = false, MaximumSize = new Size(width, 0), Margin = new Padding(0, 0, 0, 12) });
            list.Name = "AppListRows"; list.AccessibleName = title; list.Dock = DockStyle.Fill; list.Margin = new Padding(inside, 0, 0, 14); layout.Controls.Add(list);
            FlowLayoutPanel buttons = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, WrapContents = false, Margin = Padding.Empty };
            Button close = new Button();
            IconChangeDialog.Choice(close, "AppListClose", ChangeTexts.Close, ChangeTexts.CloseTip, DialogResult.Cancel, tips);
            CancelButton = close;
            if (action != null) {
                act = new Button();
                IconChangeDialog.Choice(act, "AppListAction", action, actionTip, DialogResult.None, tips);
                act.Click += delegate { Act(); };
                list.SelectedIndexChanged += delegate { act.Enabled = list.Chosen != null; };
                list.DoubleClick += delegate { Act(); };
                buttons.Controls.Add(act);
            }
            AcceptButton = act ?? close;
            buttons.Controls.Add(close); layout.Controls.Add(buttons); Controls.Add(layout);
            foreach (Control part in layout.Controls) layout.RowStyles.Add(part == list ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            ClientSize = new Size(width + layout.Padding.Horizontal, 200);
        }
        public void Fill(AppRow[] rows) { list.Fill(rows); }
        void Act()
        {
            if (list.Chosen == null) return;
            Chosen = list.Chosen.Key; place = list.SelectedIndices[0]; DialogResult = DialogResult.OK;
        }
        // As high as its rows, up to fourteen of them or as many as the screen has room for.
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            TableLayoutPanel layout = (TableLayoutPanel)Controls[0];
            Rectangle room = Screen.FromControl(Owner ?? (Control)this).WorkingArea;
            int around = layout.Padding.Vertical + layout.Controls.Cast<Control>().Sum(part => part.Margin.Vertical + (part == list ? 0 : part.GetPreferredSize(new Size(ClientSize.Width - layout.Padding.Horizontal, 0)).Height));
            int height = around + list.HeightOf(Math.Max(act == null ? 1 : 4, Math.Min(14, list.Items.Count)));
            ClientSize = new Size(ClientSize.Width, Math.Min(height, room.Height - (Height - ClientSize.Height)));
            CenterToParent();
            ActiveControl = list;
            // A row can be chosen from now on.
            if (act == null || list.Items.Count == 0) return;
            ListViewItem row = list.Items[Math.Min(place, list.Items.Count - 1)];
            row.Selected = row.Focused = true; row.EnsureVisible();
        }
        protected override void Dispose(bool disposing) { if (disposing) tips.Dispose(); base.Dispose(disposing); }
    }

    // Names of apps in the window's texts, and the app that a shortcut the tray watches can be by its name. An app the user added is
    // told by its whole name, whatever words it has. Which of two with the same letters a shortcut is, only its program says.
    public static class AppNames
    {
        public static string Match(string name) { return ArtCraftApps.MatchAdded(name) ?? ArtCraftApps.Known.Named(name, true); }
        public static string Display(string application) { return ArtCraftApps.Title(application); }
        // "A", "A and B", "A, B and C", or for four or more "A, B and N more".
        public static string Join(IList<string> names)
        {
            if (names.Count == 0) return "";
            if (names.Count == 1) return names[0];
            if (names.Count == 2) return names[0] + " and " + names[1];
            if (names.Count == 3) return names[0] + ", " + names[1] + " and " + names[2];
            return names[0] + ", " + names[1] + " and " + (names.Count - 2) + " more";
        }
    }

    // Open at login: one per-user Run value. Windows' Startup apps page keeps its own on and off beside it.
    public sealed class LoginItem
    {
        public const string ValueName = "BetterIcon";
        readonly string runKey, approvedKey, program;
        public bool Available { get; private set; }
        // The program is this executable's file name, which a test harness hosting the tray changes.
        public LoginItem(FixtureConfig fixture, string programName)
        {
            program = String.IsNullOrEmpty(programName) ? "BetterIcon-Tray.exe" : programName;
            if (fixture == null) {
                runKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
                approvedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
                Available = true;
            }
            else if (!String.IsNullOrWhiteSpace(fixture.LoginRunKey)) {
                runKey = fixture.LoginRunKey; approvedKey = fixture.LoginApprovedKey; Available = true;
            }
        }
        public string Command()
        {
            if (!Available) return null;
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(runKey)) return key == null ? null : key.GetValue(ValueName) as string;
        }
        bool NamesTray(string command)
        {
            return command != null && (command.IndexOf("BetterIcon-Tray.exe", StringComparison.OrdinalIgnoreCase) >= 0 || command.IndexOf(program, StringComparison.OrdinalIgnoreCase) >= 0);
        }
        // The program an entry starts: its quoted first word, or everything up to ".exe".
        public static string Program(string command)
        {
            if (String.IsNullOrWhiteSpace(command)) return null;
            string text = command.Trim(), exe;
            if (text.StartsWith("\"", StringComparison.Ordinal)) {
                int end = text.IndexOf('"', 1);
                if (end < 0) return null;
                exe = text.Substring(1, end - 1);
            }
            else {
                int at = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                if (at < 0) return null;
                exe = text.Substring(0, at + 4);
            }
            try { return Path.GetFullPath(Environment.ExpandEnvironmentVariables(exe)); }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (PathTooLongException) { return null; }
            catch (System.Security.SecurityException) { return null; }
        }
        // An entry that names a copy of BetterIcon that no longer exists starts nothing at login.
        bool StartsTray(string command)
        {
            string exe = Program(command);
            return NamesTray(command) && exe != null && File.Exists(exe);
        }
        // Windows writes 03 and the time it was turned off. An odd first byte means off.
        public bool DisabledInWindows()
        {
            if (!Available || String.IsNullOrWhiteSpace(approvedKey)) return false;
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(approvedKey)) {
                byte[] state = key == null ? null : key.GetValue(ValueName) as byte[];
                return state != null && state.Length > 0 && (state[0] & 1) == 1;
            }
        }
        // Shown off when the entry starts a copy that is gone, so one click points it at this copy.
        public bool IsEnabled() { return Available && StartsTray(Command()) && !DisabledInWindows(); }
        public void Write(string command)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(runKey)) key.SetValue(ValueName, command, RegistryValueKind.String);
        }
        // Turning it on here also clears an earlier "off" in Windows' Startup apps.
        public void Enable(string command)
        {
            Write(command);
            if (String.IsNullOrWhiteSpace(approvedKey)) return;
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(approvedKey, true)) if (key != null) key.DeleteValue(ValueName, false);
        }
        public void Disable()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(runKey, true)) if (key != null) key.DeleteValue(ValueName, false);
        }
        // After an upgrade the entry may still start an earlier version of this installation. It never
        // creates the entry and never takes over one that starts another copy of BetterIcon. An entry for a copy
        // that no longer exists, such as a ZIP folder deleted after Setup installed BetterIcon, starts nothing:
        // when the user wants BetterIcon at login, this copy takes it over.
        public bool Refresh(string command, string root, bool wanted)
        {
            string current = Command();
            if (current == null || String.Equals(current, command, StringComparison.OrdinalIgnoreCase)) return false;
            if (wanted && NamesTray(current) && !StartsTray(current)) { Write(command); return true; }
            if (String.IsNullOrEmpty(root)) return false;
            string lower = current.ToLowerInvariant();
            if (lower.IndexOf(root.TrimEnd('\\').ToLowerInvariant() + "\\versions\\", StringComparison.Ordinal) < 0 || lower.IndexOf("\\bettericon-tray.exe", StringComparison.Ordinal) < 0) return false;
            Write(command);
            return true;
        }
    }

    // Per-user bookkeeping of the checks after app updates, kept apart from the preferences.
    public sealed class ReapplyItem
    {
        public List<string> Attempts { get; set; }
        public string RefusedHash { get; set; }
        public bool HandsOff { get; set; }
        public List<string> Notified { get; set; }
        public string DismissedHash { get; set; }
    }
    public sealed class ReapplyStateData
    {
        public int Schema { get; set; }
        public Dictionary<string, ReapplyItem> Items { get; set; }
        public string SharedBalloon { get; set; }
        // When a check last found nothing to do, and what it went by (LauncherForm.QuietStamp).
        public DateTime Quiet { get; set; }
        public string QuietStamp { get; set; }
    }
    sealed class ReapplyStore
    {
        readonly string path;
        string saved;
        public readonly ReapplyStateData Data;
        public ReapplyStore(string file)
        {
            path = file;
            ReapplyStateData data = null;
            // A damaged or unreadable file is an empty state, never a failure.
            try { if (File.Exists(path)) data = new JavaScriptSerializer().Deserialize<ReapplyStateData>(File.ReadAllText(path, Encoding.UTF8)); }
            catch (Exception) { data = null; }
            if (data == null || data.Schema != 1) data = new ReapplyStateData { Schema = 1 };
            data.Items = new Dictionary<string, ReapplyItem>(data.Items ?? new Dictionary<string, ReapplyItem>(), StringComparer.Ordinal);
            Data = data;
            saved = Serialize();
        }
        string Serialize()
        {
            foreach (string key in Data.Items.Keys.ToArray()) {
                ReapplyItem item = Data.Items[key];
                if (item == null || ((item.Attempts == null || item.Attempts.Count == 0) && String.IsNullOrEmpty(item.RefusedHash) && !item.HandsOff &&
                    (item.Notified == null || item.Notified.Count == 0) && String.IsNullOrEmpty(item.DismissedHash))) Data.Items.Remove(key);
            }
            return new JavaScriptSerializer().Serialize(Data);
        }
        // Written only when the content changes, so a check that finds nothing writes nothing.
        public void Save()
        {
            string text = Serialize();
            if (text == saved) return;
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(temporary, text, new UTF8Encoding(false));
                BetterIcon.Windows.FileFacts.Put(temporary, path);
                saved = text;
            }
            catch (IOException error) { Trace.WriteLine("BetterIcon re-apply state: " + error.Message); }
            catch (UnauthorizedAccessException error) { Trace.WriteLine("BetterIcon re-apply state: " + error.Message); }
            finally { try { if (File.Exists(temporary)) File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
        public static string Key(string scope, string shortcut) { return (scope == "AllUsers" ? "AllUsers" : "CurrentUser") + "|" + (shortcut ?? "").ToLowerInvariant(); }
        public ReapplyItem Item(string scope, string shortcut, bool create)
        {
            ReapplyItem item;
            string key = Key(scope, shortcut);
            if (!Data.Items.TryGetValue(key, out item) && create) Data.Items[key] = item = new ReapplyItem();
            if (item != null) { if (item.Attempts == null) item.Attempts = new List<string>(); if (item.Notified == null) item.Notified = new List<string>(); }
            return item;
        }
        public void Forget(string scope, string shortcut) { Data.Items.Remove(Key(scope, shortcut)); }
    }

    // Section 12 of the design. Where a text speaks of one app or several, the verb follows the number of
    // apps and "shortcut" the number of shortcuts. Texts about shortcuts that appear after the last Apply,
    // and the shared action that also covers them, were added when new shortcuts became themed too.
    static class ReapplyTexts
    {
        public const string Updated = "{0} was updated. BetterIcon put its icon back.";
        public const string UpdatedMany = "{0} were updated. BetterIcon put their icons back.";
        public const string Renamed = "{0}'s shortcut was renamed by an update. BetterIcon moved its icon to the new name.";
        public const string NewShortcut = "{0} has a new shortcut. BetterIcon gave it your pack's icon.";
        public const string NewShortcutsOneApp = "{0} has new shortcuts. BetterIcon gave them your pack's icon.";
        public const string NewShortcuts = "{0} have new shortcuts. BetterIcon gave them your pack's icons.";
        public const string SharedUpdated = "{0} was updated. Its shared shortcut needs permission to show your icon again.";
        public const string SharedUpdatedOneApp = "{0} was updated. Its shared shortcuts need permission to show your icon again.";
        public const string SharedUpdatedMany = "{0} were updated. Their shared shortcuts need permission to show your icons again.";
        public const string SharedNew = "{0} has a new shared shortcut. It needs permission to show your icon.";
        public const string SharedNewOneApp = "{0} has new shared shortcuts. They need permission to show your icon.";
        public const string SharedNewMany = "{0} have new shared shortcuts. They need permission to show your icons.";
        public const string SharedMixedOneApp = "{0}'s shared shortcuts need permission to show your icon.";
        public const string SharedMixed = "Shared shortcuts of {0} need permission to show your icons.";
        public const string SharedDone = "Icon put back on 1 shared shortcut.";
        public const string SharedDoneMany = "Icons put back on {0} shared shortcuts.";
        public const string SharedDoneNew = "Your icon is now on 1 shared shortcut.";
        public const string SharedDoneNewMany = "Your icons are now on {0} shared shortcuts.";
        // The end of a pass a person started, when it wrote nothing: still being updated, or nothing to do.
        public const string SharedStillUpdating = "The shared shortcuts are still being updated. BetterIcon will offer them again in a minute.";
        public const string SharedNothing = "The shared shortcuts need no change.";
        public const string SharedFailed = "Couldn't put the shared icons back. {0}";
        public const string SharedFailedNew = "Couldn't apply your icons to the shared shortcuts. {0}";
        public const string Refused = "Windows refused to let BetterIcon change {0}'s shortcut, so it keeps the app's icon. BetterIcon won't try again until that shortcut changes.";
        public const string DamagedNew = "{0} has a new shortcut, but your pack's icon for it is damaged. Once the pack is repaired, BetterIcon gives it the icon.";
        public const string RateLimited = "{0}'s shortcut keeps changing back. BetterIcon stopped putting its icon back; choose Apply icons to try again.";
        public const string Reverted = "{0}'s shortcut shows its own icon again. BetterIcon now treats it as restored.";
        public const string ChangedOutside = "{0}'s shortcut was changed outside BetterIcon. BetterIcon left it as it is.";
        public const string MovedShared = "{0}'s shortcut moved to the shared shortcuts after an update. Choose Apply icons to give it your pack's icon.";
        public const string MovedPersonal = "{0}'s shortcut moved to your own shortcuts after an update. Choose Apply icons to give it your pack's icon.";
        public const string Stale = "{0}'s shortcut points to a program that is not installed now.";
        public const string StalePin = "Your taskbar pin for {0} points to an earlier install. Unpin it and pin {0} again from Start.";
        public const string IconMissing = "BetterIcon's saved icon for {0} is missing. Choose Apply icons to pick it again.";
        public const string Unreadable = "BetterIcon couldn't read its record of changed shortcuts (manifest.json). Nothing was changed.";
        public const string AutomaticFailed = "Windows didn't let BetterIcon put the shared icons back by itself. Choose Apply your icons to shared shortcuts... to try again.";
        public const string AutomaticFailedNew = "Windows didn't let BetterIcon update the shared shortcuts by itself. Choose Apply your icons to shared shortcuts... to try again.";
        public const string FilesBack = "{0} files got their icons back after an update.";
        public const string FilesBackMany = "File icons came back for {0} after their updates.";
        public const string FilesChanged = "The icon for {0} files was changed outside BetterIcon. BetterIcon left it as it is.";
        public const string FilesUnreadable = "BetterIcon can't read its record of the original icon for {0} files, so it leaves that icon as it is.";
        public const string Waiting = "Finishing a check for app updates...";
        public const string SharedBusy = "Putting your icons back on shared shortcuts...";
        public const string SharedBusyNew = "Applying your icons to shared shortcuts...";
        // One action for shared shortcuts an update replaced and for new ones, so it no longer says "Re-apply".
        // Three dots, as every other menu item and button of the app writes them.
        public const string SharedAction = "Apply your icons to shared shortcuts...";
        public const string SharedActionTip = "Windows asks for permission once for all of them.";
        public const string SharedActionSilentTip = "Changes them at once. On this PC Windows gives permission without asking.";
        public const string NotNow = "Not now";
        public const string NotNowTip = "Hide this until those shortcuts change.";
        public const string Automatic = "Apply icons to shared shortcuts automatically";
        public const string AutomaticPaused = "Off until BetterIcon starts again, after Windows refused. Click to turn it back on.";
        public const string BalloonOne = "An app update replaced a shared shortcut. Open BetterIcon to put your icon back.";
        public const string BalloonMany = "App updates replaced {0} shared shortcuts. Open BetterIcon to put your icons back.";
        public const string BalloonOneNew = "An app install or update changed a shared shortcut. Open BetterIcon to give it your icon.";
        public const string BalloonManyNew = "App installs or updates changed {0} shared shortcuts. Open BetterIcon to give them your icons.";
        public const string LoginOn = "BetterIcon opens at login.";
        public const string LoginOff = "BetterIcon no longer opens at login.";
        public const string LoginFailed = "Couldn't change Open at login. {0}";
    }

    public sealed partial class LauncherForm
    {
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetTokenInformation(IntPtr token, int informationClass, out int information, int length, out int returned);
        sealed class Notice { public int Rank; public string Text; public bool TooltipOnly; }
        readonly FixtureConfig fixtureSettings;
        readonly string sourceDirectory;
        readonly List<FileSystemWatcher> shortcutWatchers = new List<FileSystemWatcher>();
        System.Windows.Forms.Timer reapplyTimer;
        // Due times run on a clock that setting the system time does not move.
        static readonly Stopwatch reapplyClock = Stopwatch.StartNew();
        TimeSpan? reconcileDue, installerWaitStarted;
        TimeSpan nextSweep;
        // Until then, shortcut events may still come from BetterIcon's own last writes. Events are never dropped
        // for it: they are told apart by the contents BetterIcon wrote (ownWrites).
        DateTime ownWritesUntil;
        // Shortcuts that changed while BetterIcon itself was busy or checking, looked at once it is done.
        readonly HashSet<string> eventPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // The contents BetterIcon itself last wrote to each shortcut, so its own writes are not taken for updates.
        readonly Dictionary<string, string> ownWrites = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Answers "still being updated" in a row for each shortcut and contents: the retry waits longer each time.
        readonly Dictionary<string, KeyValuePair<string, int>> inFlux = new Dictionary<string, KeyValuePair<string, int>>(StringComparer.OrdinalIgnoreCase);
        static readonly int[] InFluxRetrySeconds = { 60, 120, 300, 900 };
        // The text ShowNotice put on the status line, which keeps its tooltip.
        string noticeText;
        Task reapplyTask;
        bool reconciling, sharedRunning, autoSharedOff;
        bool? silentElevation;
        ReapplyStore reapplyStore;
        ResultItem[] pendingShared = new ResultItem[0];
        LoginItem loginItem;
        TableLayoutPanel shortcutsSection;
        FlowLayoutPanel sharedActions;
        static Bitmap shieldImage;

        // ---- One window for an Apply and a Restore ---------------------------------------------
        // The app a shortcut is, as its tile in the Launcher tells it, and what the lists call it. A taskbar pin and a shortcut
        // that starts the app at sign-in have no tile of their own: they are their app's.
        KeyValuePair<string, string> AppWith(string shortcut, string application)
        {
            string title = Path.GetFileNameWithoutExtension(shortcut);
            AppEntry entry = catalog == null ? null : catalog.Apps.FirstOrDefault(app => String.Equals(app.Shortcut, shortcut, StringComparison.OrdinalIgnoreCase));
            string key = entry != null ? entry.Application : application ?? AppNames.Match(title);
            TileSource[] tiles = appTiles.Where(one => !one.Entry.DeveloperBuild && one.Entry.Application == key).Select(one => one.Source).ToArray();
            TileSource tile = (entry == null ? null : tiles.FirstOrDefault(one => one.Opens(entry))) ?? tiles.FirstOrDefault(one => one.Names.Contains(title, StringComparer.OrdinalIgnoreCase)) ?? tiles.FirstOrDefault();
            if (tile == null) return new KeyValuePair<string, string>(key ?? title, key == null ? title : AppNames.Display(key));
            return new KeyValuePair<string, string>(tile.Key, tile.Shortcuts[0].Name + (tile.Place == null ? "" : " (" + tile.Place + ")"));
        }
        ShortcutChange ChangeOf(string shortcut, string application, string scope, string stays)
        {
            KeyValuePair<string, string> app = AppWith(shortcut, application);
            return new ShortcutChange { App = app.Key, Name = app.Value, Path = shortcut, Shared = scope == "AllUsers", Stays = stays };
        }
        // The worker's plan for an Apply, in the words of the lists. A shared shortcut in the user's own half is in the other
        // half as well.
        ShortcutChange[] ChangesOf(PlanItem[] plan)
        {
            return plan.Where(row => row.Status != "Skipped").Select(row => {
                ShortcutChange one = ChangeOf(row.Shortcut, row.Application, row.Scope, null);
                one.NoIcon = row.Status == "Missing icon" && (row.Reason ?? "").StartsWith("No SVG, ICO, WebP or PNG found", StringComparison.Ordinal);
                one.Stays = row.Status == "Ready" ? row.Change == "InFlux" ? ChangeTexts.Updating : ChangedOutside(row.Change) ? ChangeTexts.Outside : null
                    : one.NoIcon ? ChangeTexts.NoIcon : row.Status == "Ambiguous icon" ? ChangeTexts.SeveralIcons : UnreadRecord(row.Reason) ? ChangeTexts.Unread : String.IsNullOrEmpty(row.Reason) ? row.Status : row.Reason;
                return one;
            }).ToArray();
        }
        // Whether a shortcut is there and starts a program. One that is left over from an app that is gone is none of the user's apps,
        // as in the Launcher.
        bool Stands(string shortcut)
        {
            return File.Exists(shortcut) && ((catalog != null && catalog.Apps.Any(app => String.Equals(app.Shortcut, shortcut, StringComparison.OrdinalIgnoreCase))) || ProgramShortcut.Read(shortcut).Works);
        }
        // Why a shortcut stays as it is, where the module says it in words of its own. Null for one that changes.
        static string WhyStays(string message)
        {
            message = message ?? "";
            return message.IndexOf("being updated", StringComparison.OrdinalIgnoreCase) >= 0 ? ChangeTexts.Updating
                : message.StartsWith("Changed outside", StringComparison.Ordinal) || message.StartsWith("Shortcut changed", StringComparison.Ordinal) ? ChangeTexts.Outside
                : message.StartsWith("Original backup", StringComparison.Ordinal) ? ChangeTexts.OriginalLost : message.StartsWith("The saved original", StringComparison.Ordinal) ? ChangeTexts.OriginalOther : null;
        }
        // The same for a Restore. A place whose record can't be read is one row without a shortcut.
        ShortcutChange[] ChangesOf(ResultItem[] preview, string application)
        {
            return preview.Where(row => row.Status == "Unreadable" || Stands(row.Shortcut)).Select(row => {
                if (row.Status == "Unreadable") {
                    string place = row.Scope == "AllUsers" ? ChangeTexts.SharedShortcuts : ChangeTexts.OwnShortcuts;
                    return new ShortcutChange { App = place, Name = place, Path = "", Shared = row.Scope == "AllUsers", Stays = ChangeTexts.Unread };
                }
                return ChangeOf(row.Shortcut, application, row.Scope, WhyStays(row.Message));
            }).ToArray();
        }
        static bool UnreadRecord(string reason) { return reason != null && reason.StartsWith("Cannot read the backup manifest", StringComparison.Ordinal); }
        // That a record can't be read, which keeps all the shortcuts of its place from being changed. Null when both can.
        static string UnreadText(ShortcutChange[] changes)
        {
            bool own = changes.Any(one => one.Stays == ChangeTexts.Unread && !one.Shared), shared = changes.Any(one => one.Stays == ChangeTexts.Unread && one.Shared);
            return own && shared ? ChangeTexts.UnreadBoth : own ? ChangeTexts.UnreadOwn : shared ? ChangeTexts.UnreadShared : null;
        }
        // Asks once before an Apply or a Restore. Null: the user would rather not. Otherwise whether the shortcuts all users
        // share change too. pack: the pack to apply, or null for a Restore. files: these are file types.
        bool? AskForChange(ThemeEntry pack, string app, ShortcutChange[] changes, IEnumerable<string> reasons, bool files = false)
        {
            using (IconChangeDialog dialog = new IconChangeDialog(pack == null ? null : pack.PackTitle, app, changes, files ? null : UnreadText(changes), reasons.FirstOrDefault(UnreadRecord), !WindowsElevatesWithoutAsking(false), Font, files)) {
                ApplyDialogAppearance(dialog);
                return dialog.ShowDialog(this) == DialogResult.OK ? dialog.WithShared : (bool?)null;
            }
        }
        // What became of the shortcuts is what the worker answers. One that was to change may have stayed, and one that was to stay
        // may have changed, as when another program held it only while the window was being prepared.
        static void NoteResults(IEnumerable<ShortcutChange> changes, ResultItem[] results)
        {
            foreach (ResultItem row in results) foreach (ShortcutChange one in changes) {
                if (!String.Equals(one.Path, row.Shortcut, StringComparison.OrdinalIgnoreCase)) continue;
                if (row.Status == "Applied" || row.Status == "Unchanged" || row.Status == "Restored") one.Stays = null;
                else if (row.Status == "Failed" && one.Stays == null) one.Stays = WhyStays(row.Message) ?? row.Message;
            }
        }
        // The shared shortcuts did not change. Returns the sentence that says why: a no to Windows' question is an answer.
        static string NoteShared(IEnumerable<ShortcutChange> changes, Exception error)
        {
            foreach (ShortcutChange one in changes) if (one.Shared && one.Stays == null) one.Stays = Declined(error) ? ChangeTexts.NoPermission : error.Message;
            return Declined(error) ? ChangeTexts.Refused : String.Format(ChangeTexts.SharedFailed, error.Message);
        }
        // What the last change left as it is, and the line that says so. Show, at the end of that line, lists it.
        AppRow[] leftApps;
        string leftLine;
        readonly LinkLabel showLeft = new LinkLabel();
        // What became of a change to the icons. A result at the Launcher's foot is an earlier one from now on. A window that was left
        // while the work ran stays open with the line until it was in front once more: nothing else tells.
        void TellOutcome(string line) { OutcomeFollows(); status.Text = outcome = line; }
        // The last of them, which a look for apps and packs that ends after it leaves on the line (LookAgain).
        string outcome;
        void OutcomeFollows() { ForgetResult(true); dismissTimer.Stop(); }
        void TellChange(string line, IEnumerable<ShortcutChange> changes)
        {
            TellInPlace(line, changes);
            // Nothing else tells it, and where the text is large the line can be below what the window shows. How far the page
            // scrolls is worked out first: the line may just have taken a second row.
            settingsScroll.PerformLayout(); settingsScroll.ScrollControlIntoView(status);
        }
        // The same without scrolling, for changes that went on beside the window.
        void TellInPlace(string line, IEnumerable<ShortcutChange> changes)
        {
            ShortcutChange[] all = changes.ToArray();
            string[] left = ShortcutChange.Apps(all.Where(one => one.Left));
            leftApps = left.Length == 0 ? null : AppRow.Of(all.Where(one => left.Contains(one.App, StringComparer.OrdinalIgnoreCase)), null, true);
            leftLine = line; TellOutcome(line);
            FitStatus();
        }
        // The line after an Apply or a Restore: how many apps changed, and how many did not that were to. trouble: what became
        // of the shared shortcuts, or of a record, where that says it already. none: what it says when no app changed. files: these
        // are file types.
        static string ChangeLine(ThemeEntry pack, ShortcutChange[] changes, string trouble, string none = ChangeTexts.Nothing, bool files = false)
        {
            ShortcutChange[] done = changes.Where(one => one.Stays == null).ToArray(), left = changes.Where(one => one.Left).ToArray();
            string[] apps = ShortcutChange.Apps(done), stay = ShortcutChange.Apps(left).Except(apps, StringComparer.OrdinalIgnoreCase).ToArray();
            string of = pack == null ? null : ChangeTexts.Of(pack.PackTitle), line = apps.Length == 0 ? none
                : apps.Length == 1 ? String.Format(pack == null ? ChangeTexts.RestoredOne : ChangeTexts.AppliedOne, files ? ChangeTexts.OneFile : done[0].Name, of)
                : String.Format(files ? pack == null ? ChangeTexts.RestoredFiles : ChangeTexts.AppliedFiles : pack == null ? ChangeTexts.RestoredMany : ChangeTexts.AppliedMany, apps.Length, of);
            // An app of which only some shortcuts changed is among those that did: then the shortcuts are counted.
            string rest = trouble ?? (files ? null : UnreadText(changes)) ?? (stay.Length == 1 ? files ? ChangeTexts.LeftFile : ChangeTexts.LeftOne
                : stay.Length > 1 ? String.Format(files ? ChangeTexts.LeftFiles : ChangeTexts.LeftMany, stay.Length) : LeftShortcuts(left.Length));
            return rest == null ? line : line + " " + rest;
        }
        static string LeftShortcuts(int count) { return count == 0 ? null : count == 1 ? ChangeTexts.LeftShortcut : String.Format(ChangeTexts.LeftShortcuts, count); }
        // The status line says what the last change left, and has Show after its words.
        bool ShowsLeft { get { return leftApps != null && status.Text == leftLine; } }
        void BuildShowLeft()
        {
            showLeft.Name = "ShowLeft"; showLeft.Text = ChangeTexts.Left; showLeft.AutoSize = true; showLeft.LinkBehavior = LinkBehavior.AlwaysUnderline; showLeft.Visible = false;
            showLeft.AccessibleDescription = ChangeTexts.LeftTip; appearanceTips.SetToolTip(showLeft, ChangeTexts.LeftTip);
            showLeft.LinkClicked += delegate { if (!busy && ShowsLeft) ShowLeft(leftLine, leftApps); };
            status.Controls.Add(showLeft);
        }
        // Right after the words, on the line they end on. Where they fill the status line it stands over their end.
        void PlaceShowLeft()
        {
            showLeft.Visible = ShowsLeft;
            if (!ShowsLeft || status.Width <= 0) return;
            List<string> lines = WrappedLines(status.Text, status.Font, status.Width);
            int line = Math.Min(lines.Count, 2) - 1, at = LineWidth(lines[line], status.Font);
            if (at + showLeft.Width > status.Width) { at = line == 0 ? 0 : status.Width - showLeft.Width; line = 1; }
            showLeft.Location = new Point(at, line * status.Font.Height);
        }
        void ShowLeft(string line, AppRow[] rows)
        {
            using (AppListDialog dialog = new AppListDialog(ChangeTexts.LeftTitle, line, null, null, Font)) {
                dialog.Fill(rows); ApplyDialogAppearance(dialog);
                dialog.ShowDialog(this);
            }
        }

        // ---- Open at login -----------------------------------------------------------------
        // <root>\versions\<version>\Windows, the layout Setup installs.
        string InstallRoot()
        {
            try {
                DirectoryInfo windows = new DirectoryInfo(sourceDirectory);
                if (windows.Parent == null || windows.Parent.Parent == null || windows.Parent.Parent.Parent == null) return null;
                if (!windows.Name.Equals("Windows", StringComparison.OrdinalIgnoreCase) || !windows.Parent.Parent.Name.Equals("versions", StringComparison.OrdinalIgnoreCase)) return null;
                return windows.Parent.Parent.Parent.FullName.TrimEnd('\\');
            }
            catch (ArgumentException) { return null; }
            catch (IOException) { return null; }
            catch (System.Security.SecurityException) { return null; }
        }
        bool InstalledBySetup()
        {
            if (fixtureSettings != null && fixtureSettings.InstalledCopy.HasValue) return fixtureSettings.InstalledCopy.Value;
            string root = InstallRoot();
            return root != null && File.Exists(Path.Combine(root, "unins000.exe")) && Application.ExecutablePath.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
        }
        string LoginCommand()
        {
            string command = WorkerClient.Quote(Application.ExecutablePath) + " --tray --source-folder " + WorkerClient.Quote(sourceDirectory);
            if (fixtureSettings != null && !String.IsNullOrEmpty(fixtureSettings.ConfigPath)) command += " --config " + WorkerClient.Quote(fixtureSettings.ConfigPath);
            return command;
        }
        void InitializeLoginItem()
        {
            loginItem = new LoginItem(fixtureSettings, Path.GetFileName(Application.ExecutablePath));
            if (!loginItem.Available) return;
            try {
                // A ZIP or source copy adds nothing by itself. Setup's copy turns this on once, and later
                // starts only point an existing entry at this version. An earlier "off" in Windows' Startup
                // apps stays as it is.
                // When the settings were lost, the entry that exists, or its absence, is what the user chose.
                if (settingsTrouble != null && preferences.OpenAtLogin == null) preferences.OpenAtLogin = loginItem.Command() != null;
                if (InstalledBySetup()) {
                    if (preferences.OpenAtLogin == null) {
                        loginItem.Write(LoginCommand());
                        preferences.OpenAtLogin = true;
                        WritePreferences();
                        TraceFixture("Login entry written");
                    }
                    else loginItem.Refresh(LoginCommand(), InstallRoot(), preferences.OpenAtLogin == true);
                }
            }
            catch (Exception error) { Trace.WriteLine("BetterIcon open at login: " + error.Message); }
            BuildTrayMenu();
        }
        void ToggleOpenAtLogin()
        {
            try {
                bool on = loginItem.IsEnabled();
                if (on) loginItem.Disable(); else loginItem.Enable(LoginCommand());
                preferences.OpenAtLogin = !on;
                WritePreferences();
                ShowNotice(on ? ReapplyTexts.LoginOff : ReapplyTexts.LoginOn);
            }
            catch (Exception error) { ShowNotice(String.Format(ReapplyTexts.LoginFailed, error.Message)); }
            BuildTrayMenu();
        }

        // ---- Checks after app updates --------------------------------------------------------
        // Before the apps are first read: an added app that moved while BetterIcon was closed is found then, and its shortcuts
        // are no longer left alone (SettleAddedApps). Fixture suites see no background work unless they ask for it.
        void OpenReapplyStore() { if (fixtureSettings == null || fixtureSettings.AutomaticReconcile) reapplyStore = new ReapplyStore(Path.Combine(stateDirectory, "reapply-state.json")); }
        void StartUpdateWatch()
        {
            if (reapplyTimer != null || reapplyStore == null || IsDisposed || Disposing) return;
            foreach (string root in WatchRoots()) AddWatcher(root);
            reapplyTimer = new System.Windows.Forms.Timer();
            reapplyTimer.Tick += delegate { ReapplyTick(); PaceReapply(); };
            nextSweep = reapplyClock.Elapsed + TimeSpan.FromMinutes(30);
            reconcileDue = reapplyClock.Elapsed;
            PaceReapply(); reapplyTimer.Start();
        }
        // The clock is looked at every second while a check is due, and once a minute for the half-hourly one.
        void PaceReapply()
        {
            int pace = Math.Max(100, (int)BackgroundTime(reconcileDue.HasValue ? 1 : 60).TotalMilliseconds);
            if (reapplyTimer != null && reapplyTimer.Interval != pace) reapplyTimer.Interval = pace;
        }
        void StopUpdateWatch()
        {
            if (reapplyTimer != null) { reapplyTimer.Stop(); reapplyTimer.Dispose(); reapplyTimer = null; }
            foreach (FileSystemWatcher watcher in shortcutWatchers) { watcher.EnableRaisingEvents = false; watcher.Dispose(); }
            shortcutWatchers.Clear();
        }
        IEnumerable<string> WatchRoots()
        {
            if (fixtureSettings != null) return fixtureSettings.ShortcutDirectory ?? new string[0];
            return new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.CommonPrograms }
                .Select(folder => Environment.GetFolderPath(folder)).Where(folder => !String.IsNullOrEmpty(folder)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        void AddWatcher(string root)
        {
            if (!Directory.Exists(root)) return;
            FileSystemWatcher watcher = null;
            try {
                watcher = new FileSystemWatcher(root, "*.lnk") { IncludeSubdirectories = true, InternalBufferSize = 65536,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size, SynchronizingObject = this };
                watcher.Created += OnShortcutEvent; watcher.Changed += OnShortcutEvent; watcher.Deleted += OnShortcutEvent;
                watcher.Renamed += OnShortcutRenamed; watcher.Error += OnWatcherError;
                watcher.EnableRaisingEvents = true;
                shortcutWatchers.Add(watcher); watcher = null;
            }
            catch (Exception error) { Trace.WriteLine("BetterIcon shortcut watcher for " + root + ": " + error.Message); }
            finally { if (watcher != null) watcher.Dispose(); }
        }
        void OnShortcutEvent(object sender, FileSystemEventArgs e) { ShortcutChanged(e.FullPath); }
        void OnShortcutRenamed(object sender, RenamedEventArgs e) { if (!ShortcutChanged(e.FullPath)) ShortcutChanged(e.OldFullPath); }
        bool ShortcutChanged(string path)
        {
            // The watcher's "*.lnk" also lets through names such as "PhotoCraft.lnk~RF1a2b3c.TMP", which Windows makes for a moment
            // while a program replaces a file.
            if (String.IsNullOrEmpty(path) || !String.Equals(Path.GetExtension(path), ".lnk", StringComparison.OrdinalIgnoreCase)) return false;
            // What a pack says of apps that are not added counts a new shortcut of any name (OtherAppsText).
            if (shortcutFiles != null && !shortcutFiles.Contains(path, StringComparer.OrdinalIgnoreCase)) shortcutFiles = shortcutFiles.Concat(new[] { path }).ToArray();
            // For the checks only shortcuts named for ArtCraft apps matter.
            if (AppNames.Match(Path.GetFileNameWithoutExtension(path)) == null) return false;
            // An app update can land while BetterIcon is busy or checking. It is kept, never dropped, and looked
            // at once BetterIcon is done (FlushShortcutEvents).
            if (busy || changingIcons || reconciling || sharedRunning) { eventPaths.Add(path); return true; }
            // BetterIcon's own writes are not app updates: the shortcut holds exactly what BetterIcon wrote.
            if (OwnWrite(path)) return true;
            // Each event restarts a quiet period of five seconds.
            ScheduleReconcile(BackgroundTime(5), true);
            return true;
        }
        // After BetterIcon's own work: a check follows for every shortcut that changed meanwhile and does not hold
        // exactly what BetterIcon wrote there.
        void FlushShortcutEvents()
        {
            if (eventPaths.Count == 0 || changingIcons) return;
            bool changed = eventPaths.Any(path => !OwnWrite(path));
            eventPaths.Clear();
            if (changed) ScheduleReconcile(BackgroundTime(5), true);
        }
        bool OwnWrite(string path)
        {
            string written;
            if (!ownWrites.TryGetValue(path, out written)) return false;
            string now = FileDigest(path);
            return now != null && String.Equals(now, written, StringComparison.OrdinalIgnoreCase);
        }
        static string FileDigest(string path)
        {
            try {
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (SHA256 sha = SHA256.Create())
                    return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
        }
        // What BetterIcon just wrote: from a pass, the contents it reports; from Apply or Restore, the file as it is now.
        void RememberOwnWrites(IEnumerable<ResultItem> rows, bool fromPass)
        {
            if (rows == null) return;
            foreach (ResultItem row in rows) {
                if (String.IsNullOrEmpty(row.Shortcut)) continue;
                bool wrote = fromPass ? row.Status == "Reapplied" || row.Status == "Applied" : row.Status == "Applied" || row.Status == "Unchanged" || row.Status == "Restored";
                if (!wrote) continue;
                string hash = fromPass ? row.Hash : FileDigest(row.Shortcut);
                if (String.IsNullOrEmpty(hash)) ownWrites.Remove(row.Shortcut); else ownWrites[row.Shortcut] = hash;
            }
        }
        void OnWatcherError(object sender, ErrorEventArgs e)
        {
            // An overflowing buffer or a lost folder: start that watcher again and check everything soon.
            TraceFixture("Shortcut watcher error");
            FileSystemWatcher failed = sender as FileSystemWatcher;
            if (failed != null && shortcutWatchers.Remove(failed)) {
                string root = failed.Path;
                failed.EnableRaisingEvents = false; failed.Dispose();
                AddWatcher(root);
            }
            ScheduleReconcile(BackgroundTime(5), false);
        }
        // A wait of the background checks, shortened in a fixture that asks for it (FixtureConfig.BackgroundTimeScale).
        TimeSpan BackgroundTime(double seconds)
        {
            double scale = fixtureSettings != null && fixtureSettings.BackgroundTimeScale.HasValue ? fixtureSettings.BackgroundTimeScale.Value : 1;
            return TimeSpan.FromSeconds(seconds * Math.Max(0.05, Math.Min(1, scale)));
        }
        void ScheduleReconcile(TimeSpan delay, bool restart)
        {
            if (reapplyTimer == null) return;
            TimeSpan due = reapplyClock.Elapsed + delay;
            if (restart || !reconcileDue.HasValue || due < reconcileDue.Value) reconcileDue = due;
            PaceReapply();
        }
        void ReapplyTick()
        {
            if (IsDisposed || Disposing || reapplyTimer == null) return;
            TimeSpan now = reapplyClock.Elapsed;
            if (now >= nextSweep) { nextSweep = now + TimeSpan.FromMinutes(30); ScheduleReconcile(TimeSpan.Zero, false); }
            if (!reconcileDue.HasValue || now < reconcileDue.Value || !CanReconcileNow()) return;
            if (InstallerRunning()) {
                // Wait for Windows Installer, looking again every ten seconds, and check anyway after five minutes.
                if (!installerWaitStarted.HasValue) installerWaitStarted = now;
                if (now - installerWaitStarted.Value < TimeSpan.FromMinutes(5)) { reconcileDue = now + BackgroundTime(10); return; }
            }
            installerWaitStarted = null;
            reconcileDue = null;
            reapplyTask = ReconcileUpdates();
        }
        // The test Setup's stop request uses, so a check neither waits behind nor interrupts the user.
        bool CanReconcileNow()
        {
            return !busy && !changingIcons && !reconciling && !sharedRunning && (reapplyTask == null || reapplyTask.IsCompleted) && catalog != null && Enabled &&
                (!IsHandleCreated || IsWindowEnabled(Handle)) && !OwnedForms.Any(form => form.Visible && form.Modal);
        }
        bool InstallerRunning()
        {
            if (fixtureSettings != null) return !String.IsNullOrEmpty(fixtureSettings.InstallerBusyFile) && File.Exists(fixtureSettings.InstallerBusyFile);
            return BetterIcon.Windows.ShortcutReader.Installing();
        }
        async Task ReconcileUpdates()
        {
            reconciling = true;
            // Everything one check has to say, from its shortcuts, the automatic shared pass and the file icons,
            // goes on the status line together, so no notice replaces another.
            var notices = new List<Notice>();
            try {
                // An added app that an update moved is known where it is now before its shortcuts are looked at.
                await SettleAddedApps(true);
                if (IsDisposed || Disposing) return;
                AddedApp[] asked = AppsWithStrays();
                WorkerRequest request = new WorkerRequest { Action = "Reapply", Scope = "CurrentUser", Skip = SkipList(), SkipApps = KeptApps(), ThemeNew = ThemesNewShortcuts(), ReturnStrays = asked.Length > 0 };
                string stamp = asked.Length > 0 || reapplyStore == null ? null : await QuietStamp(request);
                if (IsDisposed || Disposing) return;
                // Mostly nothing has changed since a check that found nothing to do, and no worker is needed to find that again. Once a
                // day one looks all the same. The apps are read each time: one whose shortcut couldn't be read is back then.
                WorkerReply reply = null;
                if (stamp == null || stamp != reapplyStore.Data.QuietStamp || Math.Abs((DateTime.UtcNow - reapplyStore.Data.Quiet).TotalHours) > 24) {
                    TraceFixture("Reapply started (skip " + request.Skip.Length + ")");
                    reply = await worker.Run(request, false);
                }
                AppEntry[] fresh = await worker.Apps();
                if (IsDisposed || Disposing) return;
                UpdateApps(fresh);
                if (reply != null) {
                    string returned = StraysText(TakeStrays(asked, reply));
                    if (returned != null) notices.Add(Note(0, returned));
                    // Shortcuts that somebody changed are told of once and stay as they are, as do those on the skip list.
                    bool quiet = stamp != null && (reply.Results ?? new ResultItem[0]).All(row => new[] { "Changed", "Reverted", "Skipped", "Stale", "Moved" }.Contains(row.Status));
                    if (reapplyStore != null) { reapplyStore.Data.QuietStamp = quiet ? stamp : null; if (quiet) reapplyStore.Data.Quiet = DateTime.UtcNow; }
                    notices.AddRange(HandleReapplyReply(reply));
                }
                TraceFixture("Reapply finished");
            }
            catch (Exception error) { Trace.WriteLine("BetterIcon check for app updates: " + error.Message); TraceFixture("Reapply failed"); }
            finally {
                reconciling = false; ownWritesUntil = DateTime.UtcNow + BackgroundTime(10);
                if (!IsDisposed && !Disposing) FlushShortcutEvents();
            }
            if (IsDisposed || Disposing) return;
            if (pendingShared.Length > 0 && AutomaticSharedReapply(true)) notices.AddRange(await ReapplySharedIcons(true));
            if (IsDisposed || Disposing) return;
            notices.AddRange(await ReconcileFileIcons());
            if (IsDisposed || Disposing) return;
            // The pass may have changed what there is to put back.
            UpdatePackButtons();
            ShowNotices(notices);
        }
        // Everything a check goes by, as one digest: what it is asked, this build, the shortcuts and pins, which of their programs are
        // there, the records of both places and the packs on this PC. While it stays the same, a check finds what the last one found.
        // Null where something can't be read, and for ten minutes after a shortcut was written: its installer can say later what it did.
        async Task<string> QuietStamp(WorkerRequest request)
        {
            string[] working = await worker.Working();
            if (working == null) return null;
            string asked = new JavaScriptSerializer().Serialize(new { request.Skip, request.SkipApps, request.ThemeNew, ArtCraftApps.Further, ArtCraftApps.Added });
            string[] links = WatchRoots().Concat(fixtureSettings == null ? new[] { BetterIcon.Windows.ShortcutPlaces.Taskbar } : new string[0]).Where(Directory.Exists).ToArray();
            string[] states = new[] { stateDirectory, fixtureSettings == null ? BetterIcon.Windows.ShortcutPlaces.Records("AllUsers") : stateDirectory };
            return await Task.Run(delegate {
                try {
                    FileInfo[] shortcuts = links.SelectMany(root => BetterIcon.Windows.FileFacts.Find(root, new[] { ".lnk" }, false)).ToArray();
                    DateTime recent = DateTime.UtcNow.AddMinutes(-10);
                    if (shortcuts.Any(file => file.LastWriteTimeUtc > recent || file.CreationTimeUtc > recent)) return null;
                    IEnumerable<string> packs = new[] { @"pack-catalog\installed", "packs" }.Select(name => Path.Combine(stateDirectory, name)).Where(Directory.Exists).SelectMany(folder => Directory.GetFiles(folder, "*", SearchOption.AllDirectories));
                    return MessageDigest(String.Join("\n", new[] { asked, StartupCatalog.BuildOf(sourceDirectory) }.Concat(working).Concat(shortcuts.Select(file => file.CreationTimeUtc.Ticks + ThumbnailCache.Stamp(file.FullName)))
                        .Concat(states.Select(folder => ThumbnailCache.Stamp(Path.Combine(folder, "manifest.json")))).Concat(packs.Select(ThumbnailCache.Stamp))));
                }
                catch (Exception error) { Trace.WriteLine("BetterIcon check for app updates: " + error.Message); return null; }
            });
        }
        // A user operation lets a running check finish instead of failing on the state lock.
        async Task WaitForReconcile()
        {
            if (reapplyTask == null || reapplyTask.IsCompleted) return;
            status.Text = ReapplyTexts.Waiting;
            await ReconcileEnded();
        }
        async Task ReconcileEnded()
        {
            try { if (reapplyTask != null) await reapplyTask; }
            catch (Exception error) { Trace.WriteLine("BetterIcon check for app updates: " + error.Message); }
        }
        SkipItem[] SkipList()
        {
            var skip = new List<SkipItem>();
            if (reapplyStore == null) return skip.ToArray();
            DateTime now = DateTime.UtcNow;
            foreach (KeyValuePair<string, ReapplyItem> pair in reapplyStore.Data.Items) {
                int bar = pair.Key.IndexOf('|');
                if (bar < 0 || bar == pair.Key.Length - 1) continue;
                string scope = pair.Key.Substring(0, bar), path = pair.Key.Substring(bar + 1);
                if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || !Path.IsPathRooted(path)) continue;
                ReapplyItem item = pair.Value;
                if (item.HandsOff || RecentAttempts(item, now) >= 3) skip.Add(new SkipItem { Path = path, Hash = "" });
                else if (!String.IsNullOrEmpty(item.RefusedHash)) skip.Add(new SkipItem { Path = path, Hash = item.RefusedHash });
                if (scope == "AllUsers" && !String.IsNullOrEmpty(item.DismissedHash)) skip.Add(new SkipItem { Path = path, Hash = item.DismissedHash });
            }
            return skip.ToArray();
        }
        static int RecentAttempts(ReapplyItem item, DateTime now)
        {
            if (item.Attempts == null) return 0;
            int count = 0;
            foreach (string text in item.Attempts) {
                DateTime when;
                if (DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out when) && when.ToUniversalTime() > now.AddHours(-24)) count++;
            }
            return count;
        }
        // Apps the user set back to their own icon one at a time in the tray keep it on new shortcuts too.
        string[] KeptApps()
        {
            return (preferences.DefaultShortcuts ?? new string[0]).Select(path => AppNames.Match(Path.GetFileNameWithoutExtension(path ?? ""))).Where(app => app != null).Distinct().OrderBy(app => app, StringComparer.Ordinal).ToArray();
        }
        // New shortcuts get the applied pack only while a pack is applied, not the original icons.
        bool ThemesNewShortcuts() { return !String.IsNullOrEmpty(preferences.AppliedTheme) && preferences.AppliedTheme != ThemeEntry.DefaultThemeId; }
        static bool ChangedOutside(string change) { return change == "Edited" || change == "Custom" || change == "Replaced" || change == "Stale" || change == "InFlux" || change == "Damaged"; }
        ReapplyItem Item(ResultItem row, bool create) { return reapplyStore == null ? null : reapplyStore.Item(row.Scope, String.IsNullOrEmpty(row.Shortcut) ? "<record>" : row.Shortcut, create); }
        // Each kind of notice appears once for a shortcut's contents.
        bool Once(ResultItem row, string kind)
        {
            ReapplyItem item = Item(row, true);
            if (item == null) return true;
            string key = kind + ":" + (row.Hash ?? "");
            if (item.Notified.Contains(key)) return false;
            item.Notified.Add(key);
            return true;
        }
        void RecordAttempt(ResultItem row, DateTime now)
        {
            ReapplyItem item = Item(row, true);
            if (item == null) return;
            item.Attempts = item.Attempts.Where(text => { DateTime when; return DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out when) && when.ToUniversalTime() > now.AddHours(-24); }).ToList();
            item.Attempts.Add(now.ToString("o"));
            item.RefusedHash = null;
        }
        void ForgetReapplyItems(string scope, IEnumerable<ResultItem> results, params string[] statuses)
        {
            if (reapplyStore == null || results == null) return;
            foreach (ResultItem result in results) if (!String.IsNullOrEmpty(result.Shortcut) && statuses.Contains(result.Status)) reapplyStore.Forget(scope, result.Shortcut);
            reapplyStore.Save();
        }
        static string AppOf(ResultItem row)
        {
            string application = String.IsNullOrEmpty(row.Application) ? AppNames.Match(Path.GetFileNameWithoutExtension(row.Shortcut ?? "")) : row.Application;
            return AppNames.Display(application ?? "");
        }
        static List<string> AppList(IEnumerable<ResultItem> rows) { return rows.Select(AppOf).Where(name => name.Length > 0).Distinct().ToList(); }
        // The name in the text can end in an s: then only an apostrophe follows.
        static Notice Note(int rank, string text, bool tooltipOnly = false) { return new Notice { Rank = rank, Text = Regex.Replace(text, "(?<=s)'s(?= )", "'", RegexOptions.IgnoreCase), TooltipOnly = tooltipOnly }; }
        bool IsDefaultShortcut(string shortcut) { return (preferences.DefaultShortcuts ?? new string[0]).Contains(shortcut ?? "", StringComparer.OrdinalIgnoreCase); }
        // Shortcuts that now show the app's own icon count as restored in the Launcher. Only shortcuts it does not
        // know yet are written down, so a shared one that waits for an administrator costs nothing at each check.
        void RememberRestoredRows(IEnumerable<ResultItem> rows)
        {
            ResultItem[] fresh = rows.Where(r => (r.Status == "Restored" || r.Status == "Reverted") && !String.IsNullOrEmpty(r.Shortcut) && !IsDefaultShortcut(r.Shortcut)).ToArray();
            if (fresh.Length == 0) return;
            RememberRestoredShortcuts(fresh.Select(r => new ResultItem { Shortcut = r.Shortcut, Status = "Restored" }).ToArray(), true);
            RenderApps();
        }
        static string MessageDigest(string message)
        {
            using (SHA256 sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(message ?? ""))).Replace("-", "").ToLowerInvariant();
        }
        // "Still being updated" answers: the next check comes after 1, 2, 5 and 15 minutes for the same shortcut
        // and contents, then only with the next change or the half-hourly check. Counts are kept for the scopes
        // this reply covers and dropped for shortcuts that settled.
        void ScheduleInFluxRetry(IEnumerable<ResultItem> rows, params string[] scopes)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int retry = int.MaxValue;
            foreach (ResultItem row in rows.Where(r => r.Status == "InFlux")) {
                string key = ReapplyStore.Key(row.Scope, String.IsNullOrEmpty(row.Shortcut) ? "<record>" : row.Shortcut), hash = row.Hash ?? "";
                KeyValuePair<string, int> before;
                int count = inFlux.TryGetValue(key, out before) && before.Key == hash ? before.Value + 1 : 1;
                inFlux[key] = new KeyValuePair<string, int>(hash, count);
                seen.Add(key);
                if (count <= InFluxRetrySeconds.Length) retry = Math.Min(retry, InFluxRetrySeconds[count - 1]);
            }
            foreach (string key in inFlux.Keys.ToArray())
                if (!seen.Contains(key) && scopes.Any(scope => key.StartsWith(scope + "|", StringComparison.Ordinal))) inFlux.Remove(key);
            if (retry != int.MaxValue) ScheduleReconcile(TimeSpan.FromSeconds(retry), false);
        }
        // A new shortcut waits for a good image in the pack. A repaired or an edited pack may have it.
        bool waitsForArtwork;
        void PackArtworkChanged() { if (waitsForArtwork) { waitsForArtwork = false; ScheduleReconcile(TimeSpan.FromSeconds(1), false); } }
        List<Notice> HandleReapplyReply(WorkerReply reply)
        {
            ResultItem[] rows = reply.Results ?? new ResultItem[0];
            var notices = new List<Notice>();
            DateTime now = DateTime.UtcNow;
            RememberOwnWrites(rows, true);
            // Shortcuts set back to the app's own icon count as restored, here and in the Launcher.
            RememberRestoredRows(rows);
            string pins = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
            foreach (ResultItem row in rows) {
                string app = AppOf(row);
                ReapplyItem item;
                switch (row.Status) {
                    case "Reapplied": case "Applied": RecordAttempt(row, now); break;
                    case "Restored": case "Reverted":
                        if (row.Scope == "AllUsers") { item = Item(row, true); if (item != null) item.HandsOff = true; }
                        // A record let go because the user had already chosen the app's own icon needs no notice.
                        if (row.Detail != "Released" && Once(row, "Reverted")) notices.Add(Note(6, String.Format(ReapplyTexts.Reverted, app)));
                        break;
                    case "Refused":
                        item = Item(row, true); if (item != null) item.RefusedHash = row.Hash;
                        if (Once(row, "Refused")) notices.Add(Note(2, String.Format(ReapplyTexts.Refused, app)));
                        break;
                    case "Damaged":
                        // Looked at again with every check, so the icon follows once the pack has a good one.
                        waitsForArtwork = true;
                        if (Once(row, "Damaged")) notices.Add(Note(2, String.Format(ReapplyTexts.DamagedNew, app)));
                        break;
                    case "Skipped":
                        item = Item(row, false);
                        if (item != null && RecentAttempts(item, now) >= 3) {
                            // Stopped, as the notice says, until Apply icons picks the icon again: later checks leave it alone.
                            item.HandsOff = true;
                            if (Once(row, "RateLimited")) notices.Add(Note(3, String.Format(ReapplyTexts.RateLimited, app)));
                        }
                        break;
                    case "Changed":
                        // Another icon or another program: hands off from now on.
                        if (row.Detail == "Custom" || row.Detail == "Replaced") { item = Item(row, true); if (item != null) item.HandsOff = true; }
                        if (Once(row, "Changed")) notices.Add(Note(7, String.Format(ReapplyTexts.ChangedOutside, app)));
                        break;
                    case "Moved":
                        if (Once(row, "Moved")) notices.Add(Note(8, String.Format(row.Scope == "AllUsers" ? ReapplyTexts.MovedPersonal : ReapplyTexts.MovedShared, app)));
                        break;
                    case "Stale":
                        if (Once(row, "Stale")) notices.Add(Note(9, String.Format(String.Equals(Path.GetDirectoryName(row.Shortcut ?? ""), pins, StringComparison.OrdinalIgnoreCase) ? ReapplyTexts.StalePin : ReapplyTexts.Stale, app)));
                        break;
                    case "IconMissing":
                        // Like a refusal: not tried again until that shortcut changes or Apply picks an icon again,
                        // so a shared shortcut does not start an administrator pass at every check.
                        item = Item(row, true); if (item != null) item.RefusedHash = row.Hash;
                        if (Once(row, "IconMissing")) notices.Add(Note(10, String.Format(ReapplyTexts.IconMissing, app)));
                        break;
                    case "Unreadable":
                        // Once for each reason, so damage found after another kind of read error is still reported.
                        if (Once(new ResultItem { Scope = row.Scope, Shortcut = "", Hash = MessageDigest(row.Message) }, "Unreadable")) notices.Add(Note(11, ReapplyTexts.Unreadable));
                        break;
                }
            }
            // A scope that read cleanly this time is reported again if its records ever become unreadable.
            if (reapplyStore != null)
                foreach (string scope in new[] { "CurrentUser", "AllUsers" })
                    if (!rows.Any(r => r.Status == "Unreadable" && (r.Scope ?? "CurrentUser") == scope)) reapplyStore.Forget(scope, "<record>");
            ScheduleInFluxRetry(rows, "CurrentUser", "AllUsers");
            ResultItem[] reapplied = rows.Where(r => r.Status == "Reapplied" && r.Scope != "AllUsers").ToArray();
            if (reapplied.Length > 0) {
                List<string> names = AppList(reapplied);
                notices.Add(Note(4, String.Format(names.Count == 1 ? ReapplyTexts.Updated : ReapplyTexts.UpdatedMany, AppNames.Join(names))));
                foreach (ResultItem row in reapplied.Where(r => (r.Detail ?? "").StartsWith("Renamed from", StringComparison.Ordinal)))
                    notices.Add(Note(50, String.Format(ReapplyTexts.Renamed, AppOf(row)), true));
            }
            ResultItem[] added = rows.Where(r => r.Status == "Applied" && r.Change == "New" && r.Scope != "AllUsers").ToArray();
            if (added.Length > 0) notices.Add(Note(5, NewShortcutText(added)));
            // Shared shortcuts wait for an administrator, unless the user chose Not now for them, or their own icon: the records of
            // those that were gone when it was chosen still name the pack.
            pendingShared = preferences.AppliedTheme == ThemeEntry.DefaultThemeId ? new ResultItem[0]
                : rows.Where(r => r.Scope == "AllUsers" && (r.Status == "NeedsAdministrator" || r.Status == "Ready") && !IsDefaultShortcut(r.Shortcut)).ToArray();
            if (pendingShared.Length > 0 && !AutomaticSharedReapply(false)) notices.Add(Note(1, SharedWaitingText(pendingShared)));
            UpdateSharedActions();
            if (reapplyStore != null) reapplyStore.Save();
            return notices;
        }
        static bool AnyNew(IEnumerable<ResultItem> rows) { return rows.Any(r => r.Change == "New"); }
        // Personal shortcuts that appeared after the last Apply and now carry the pack's icon.
        static string NewShortcutText(ResultItem[] added)
        {
            List<string> names = AppList(added);
            string joined = AppNames.Join(names);
            if (names.Count > 1) return String.Format(ReapplyTexts.NewShortcuts, joined);
            return String.Format(added.Length == 1 ? ReapplyTexts.NewShortcut : ReapplyTexts.NewShortcutsOneApp, joined);
        }
        // Shared shortcuts that wait for an administrator: replaced by updates (N2), new, or both.
        static string SharedWaitingText(ResultItem[] rows)
        {
            List<string> names = AppList(rows);
            bool updated = rows.Any(r => r.Change != "New"), added = AnyNew(rows);
            string joined = AppNames.Join(names);
            bool oneApp = names.Count <= 1, oneShortcut = rows.Length == 1;
            if (updated && added) return String.Format(oneApp ? ReapplyTexts.SharedMixedOneApp : ReapplyTexts.SharedMixed, joined);
            if (added) return String.Format(!oneApp ? ReapplyTexts.SharedNewMany : oneShortcut ? ReapplyTexts.SharedNew : ReapplyTexts.SharedNewOneApp, joined);
            return String.Format(!oneApp ? ReapplyTexts.SharedUpdatedMany : oneShortcut ? ReapplyTexts.SharedUpdated : ReapplyTexts.SharedUpdatedOneApp, joined);
        }
        // N3. "Put back" is said only when every shortcut was one an update had replaced.
        static string SharedDoneText(int done, bool anyNew)
        {
            if (anyNew) return done == 1 ? ReapplyTexts.SharedDoneNew : String.Format(ReapplyTexts.SharedDoneNewMany, done);
            return done == 1 ? ReapplyTexts.SharedDone : String.Format(ReapplyTexts.SharedDoneMany, done);
        }
        void ShowNotices(List<Notice> notices)
        {
            Notice first = notices.Where(n => !n.TooltipOnly).OrderBy(n => n.Rank).FirstOrDefault();
            if (first == null) return;
            ShowNotice(first.Text, String.Join(Environment.NewLine, notices.OrderBy(n => n.Rank).Select(n => n.Text).Distinct()));
        }
        // The status line stays one line; its tooltip lists every notice of the check.
        void ShowNotice(string text, string details = null)
        {
            noticeText = text;
            status.Text = text;
            appearanceTips.SetToolTip(status, details ?? text);
        }
        // Any other text on the status line takes the tooltip of a notice away with it.
        void StatusTextChanged()
        {
            if (status.Text == noticeText) return;
            noticeText = null;
            appearanceTips.SetToolTip(status, null);
            // There is nothing more to say of the last thing, as after a pack was chosen: what goes on beside the window has the line again.
            if (status.Text.Length == 0 && WorkText != null) ShowWork();
        }
        void UpdateApps(AppEntry[] fresh)
        {
            if (fresh == null || catalog == null) return;
            string before = AppsSignature(catalog.Apps);
            catalog.Apps = fresh; catalogEpoch++; KeepCatalogSoon();
            ShowTaskbarIcons();
            if (AppsSignature(catalog.Apps) != before) RenderApps();
            BuildTrayMenu();
        }
        string AppsSignature(IEnumerable<AppEntry> entries)
        {
            return String.Join("\n", (entries ?? new AppEntry[0]).Select(a => String.Join("|", a.Application, a.Shortcut, a.Target, a.Arguments, a.IconPath, a.IconIndex, a.AppliedIconPath, a.Change))) +
                "\n" + String.Join("|", preferences.DefaultShortcuts ?? new string[0]);
        }
        async Task RefreshInstalledApps() { await RefreshCatalog(); LookAtShortcuts(); }
        void LookAtShortcuts()
        {
            // Not now lasts until the shortcuts change, or until the user asks to look again.
            if (reapplyStore != null) {
                foreach (ReapplyItem item in reapplyStore.Data.Items.Values) item.DismissedHash = null;
                reapplyStore.Save();
            }
            ScheduleReconcile(TimeSpan.Zero, false);
        }

        // ---- Shared shortcuts -----------------------------------------------------------------
        // Windows elevates without asking: this process is elevated, or UAC is on and set to elevate administrators without a prompt.
        bool WindowsElevatesWithoutAsking(bool fresh)
        {
            if (fixtureSettings != null) return fixtureSettings.SilentElevation ?? false;
            if (silentElevation.HasValue && !fresh) return silentElevation.Value;
            bool silent = false;
            try {
                if (IsAdministrator()) silent = true;
                else {
                    int type, size;
                    using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                        if (!GetTokenInformation(identity.Token, 18, out type, 4, out size)) type = 0;
                    if (type == 2) silent = true;
                    else if (type == 3)
                        using (RegistryKey policy = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System")) {
                            object lua = policy == null ? null : policy.GetValue("EnableLUA"), consent = policy == null ? null : policy.GetValue("ConsentPromptBehaviorAdmin");
                            silent = lua is int && (int)lua == 1 && consent is int && (int)consent == 0;
                        }
                }
            }
            catch (Exception error) { Trace.WriteLine("BetterIcon elevation check: " + error.Message); silent = false; }
            silentElevation = silent;
            return silent;
        }
        // On by default where Windows elevates without asking. Never anywhere else, so the background never prompts.
        bool AutomaticSharedReapply(bool fresh) { return !autoSharedOff && (preferences.AutoReapplyShared ?? true) && WindowsElevatesWithoutAsking(fresh); }
        string SharedTip { get { return WindowsElevatesWithoutAsking(false) ? ReapplyTexts.SharedActionSilentTip : ReapplyTexts.SharedActionTip; } }
        Control BuildSharedActions()
        {
            sharedActions = new FlowLayoutPanel { Name = "SharedReapplyActions", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true,
                Dock = DockStyle.Top, Visible = false, Margin = new Padding(4, 4, 4, 0), Padding = Padding.Empty };
            LinkLabel action = new LinkLabel { Name = "SharedReapplyLink", Text = ReapplyTexts.SharedAction, AutoSize = true, UseMnemonic = false, LinkBehavior = LinkBehavior.HoverUnderline,
                Margin = new Padding(0, 0, 18, 0), AccessibleName = "Apply your icons to shared shortcuts", AccessibleDescription = SharedTip };
            appearanceTips.SetToolTip(action, SharedTip);
            action.LinkClicked += async delegate { await ReapplySharedIcons(false); };
            LinkLabel notNow = new LinkLabel { Name = "SharedReapplyNotNow", Text = ReapplyTexts.NotNow, AutoSize = true, UseMnemonic = false, LinkBehavior = LinkBehavior.HoverUnderline,
                Margin = Padding.Empty, AccessibleName = ReapplyTexts.NotNow, AccessibleDescription = ReapplyTexts.NotNowTip };
            appearanceTips.SetToolTip(notNow, ReapplyTexts.NotNowTip);
            notNow.LinkClicked += delegate { DismissShared(); };
            sharedActions.Controls.Add(action); sharedActions.Controls.Add(notNow);
            return sharedActions;
        }
        // The tray menu's item for shared shortcuts that wait. True when it was added.
        bool AddSharedReapplyItem()
        {
            if (pendingShared.Length == 0 || AutomaticSharedReapply(false)) return false;
            if (shieldImage == null) shieldImage = SystemIcons.Shield.ToBitmap();
            ToolStripMenuItem item = new ToolStripMenuItem(ReapplyTexts.SharedAction) { Name = "SharedReapplyItem", Enabled = !busy && !sharedRunning, Image = shieldImage, ToolTipText = SharedTip };
            item.Click += async delegate { await ReapplySharedIcons(false); };
            trayMenu.Items.Add(item);
            return true;
        }
        void ToggleAutomaticShared()
        {
            // A click turns over what the menu shows, and is a fresh choice either way.
            bool on = !AutomaticSharedReapply(false);
            preferences.AutoReapplyShared = on;
            autoSharedOff = false;
            try { WritePreferences(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            UpdateSharedActions();
            if (on && pendingShared.Length > 0) ScheduleReconcile(TimeSpan.Zero, false);
        }
        // Added under the status line the first time shared shortcuts wait, with the window's colors.
        void EnsureSharedActions()
        {
            if (sharedActions != null || shortcutsSection == null) return;
            Control row = BuildSharedActions();
            shortcutsSection.SuspendLayout();
            try { SettingsRow(shortcutsSection, row); }
            finally { shortcutsSection.ResumeLayout(true); }
            if (appearancePalette != null) AppAppearance.Apply(row, appearancePalette);
        }
        void UpdateSharedActions()
        {
            bool offer = pendingShared.Length > 0 && !AutomaticSharedReapply(false);
            if (offer) EnsureSharedActions();
            // Set every time: Visible reads false while the window is hidden, and a row that ended then must not come back.
            if (sharedActions != null) sharedActions.Visible = offer;
            BuildTrayMenu();
            if (!offer || reapplyStore == null) return;
            // One balloon for each new set, and only while the window is hidden.
            string digest;
            using (SHA256 sha = SHA256.Create())
                digest = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(String.Join("\n", pendingShared.Select(r => (r.Shortcut ?? "").ToLowerInvariant() + "|" + r.Hash).OrderBy(s => s, StringComparer.Ordinal))))).Replace("-", "");
            if (digest == reapplyStore.Data.SharedBalloon) return;
            reapplyStore.Data.SharedBalloon = digest;
            if (Visible) return;
            bool anyNew = AnyNew(pendingShared);
            string text = pendingShared.Length == 1 ? (anyNew ? ReapplyTexts.BalloonOneNew : ReapplyTexts.BalloonOne) : String.Format(anyNew ? ReapplyTexts.BalloonManyNew : ReapplyTexts.BalloonMany, pendingShared.Length);
            if (fixtureLog == null) tray.ShowBalloonTip(6000, "BetterIcon", text, ToolTipIcon.Info);
            else TraceFixture("Shared balloon");
        }
        void DismissShared()
        {
            foreach (ResultItem row in pendingShared) { ReapplyItem item = Item(row, true); if (item != null) item.DismissedHash = row.Hash; }
            pendingShared = new ResultItem[0];
            if (reapplyStore != null) reapplyStore.Save();
            UpdateSharedActions();
        }
        // An Apply or a Restore just changed the shared shortcuts: what waits for an administrator is looked at again, instead
        // of offering a pass that would find nothing to do.
        void SharedScopeChanged()
        {
            pendingShared = new ResultItem[0];
            UpdateSharedActions();
            ScheduleReconcile(TimeSpan.Zero, false);
        }
        // Another BetterIcon operation held the shared records longer than the pass waits: try again later.
        static bool LockedOut(Exception error) { return error != null && (error.Message ?? "").StartsWith("Cannot lock state directory", StringComparison.Ordinal); }
        // One elevated pass for every shared shortcut that waits: re-applied, new and set back by hand. A pass a
        // person started ends with a word on the status line; an automatic one returns its notices to its check.
        async Task<List<Notice>> ReapplySharedIcons(bool automatic)
        {
            var notices = new List<Notice>();
            if ((!automatic && !await IconsDone()) || sharedRunning || (!automatic && busy) || IsDisposed || Disposing) return notices;
            sharedRunning = true;
            // What the pass covers decides its wording: put back after updates, or applied to new shortcuts too.
            bool anyNew = AnyNew(pendingShared);
            if (!automatic) SetBusy(true, anyNew ? ReapplyTexts.SharedBusyNew : ReapplyTexts.SharedBusy);
            try {
                if (!automatic) await WaitForReconcile();
                ResultItem[] rows;
                if (fixtureSettings != null) rows = FixtureElevation(automatic);
                else {
                    // An automatic pass follows a check, which has just done it.
                    if (!automatic) await SettleAddedApps(true);
                    if (IsDisposed || Disposing) return notices;
                    WorkerRequest request = new WorkerRequest { Action = "ReapplyShared", Scope = "AllUsers", Skip = SkipList(), SkipApps = KeptApps(), ThemeNew = ThemesNewShortcuts() };
                    WorkerReply reply = await worker.Run(request, !IsAdministrator());
                    AppEntry[] fresh = await worker.Apps();
                    if (IsDisposed || Disposing) return notices;
                    UpdateApps(fresh);
                    rows = reply.Results ?? new ResultItem[0];
                }
                notices = HandleSharedRows(rows, !automatic);
            }
            catch (Exception error) {
                if (IsDisposed || Disposing) return notices;
                if (automatic && LockedOut(error)) {
                    // Not a refusal: the option stays on and the pass comes again with the next check.
                    ScheduleReconcile(TimeSpan.FromSeconds(InFluxRetrySeconds[0]), false);
                }
                else if (automatic) {
                    // Off for this session. The click stays offered, and the background never asks.
                    autoSharedOff = true;
                    notices.Add(Note(1, anyNew ? ReapplyTexts.AutomaticFailedNew : ReapplyTexts.AutomaticFailed));
                }
                else notices.Add(Note(1, Declined(error) ? ChangeTexts.Refused : String.Format(anyNew ? ReapplyTexts.SharedFailedNew : ReapplyTexts.SharedFailed, error.Message)));
                UpdateSharedActions();
            }
            finally {
                sharedRunning = false; ownWritesUntil = DateTime.UtcNow + BackgroundTime(10);
                if (!IsDisposed && !Disposing) {
                    if (!automatic) { OutcomeFollows(); ShowNotices(notices); notices = new List<Notice>(); SetBusy(false, null); }
                    else FlushShortcutEvents();
                }
            }
            return notices;
        }
        // Fixture mode never starts an elevated helper. The probe stands in for Windows' answer: "Cancel" (the
        // default), "Allow", "InFlux" (still being updated), "None" (nothing to write) or "Locked".
        ResultItem[] FixtureElevation(bool automatic)
        {
            TraceFixture(automatic ? "Elevation requested (automatic)" : "Elevation requested");
            switch (fixtureSettings.ElevationProbe) {
                case "Allow":
                    return pendingShared.Select(r => new ResultItem { Shortcut = r.Shortcut, Status = r.Change == "New" ? "Applied" : "Reapplied", Message = "", Application = r.Application, Scope = "AllUsers", Change = r.Change, Hash = r.Hash, Detail = r.Detail }).ToArray();
                case "InFlux":
                    return pendingShared.Select(r => new ResultItem { Shortcut = r.Shortcut, Status = "InFlux", Message = "Being updated. BetterIcon tries again later.", Application = r.Application, Scope = "AllUsers", Change = r.Change, Hash = r.Hash, Detail = r.Detail }).ToArray();
                case "None": return new ResultItem[0];
                case "Locked": throw new InvalidOperationException("Cannot lock state directory 'fixture'. Another operation may be running, or the directory is not writable.");
                default: throw new Win32Exception(1223);
            }
        }
        List<Notice> HandleSharedRows(ResultItem[] rows, bool manual)
        {
            var notices = new List<Notice>();
            DateTime now = DateTime.UtcNow;
            int done = 0;
            foreach (ResultItem row in rows) {
                if (String.IsNullOrEmpty(row.Scope)) row.Scope = "AllUsers";
                string app = AppOf(row);
                ReapplyItem item;
                if (row.Status == "Reapplied" || row.Status == "Applied") { done++; RecordAttempt(row, now); }
                else if (row.Status == "Refused") {
                    item = Item(row, true); if (item != null) item.RefusedHash = row.Hash;
                    if (Once(row, "Refused")) notices.Add(Note(2, String.Format(ReapplyTexts.Refused, app)));
                }
                else if (row.Status == "Restored") { item = Item(row, true); if (item != null) item.HandsOff = true; }
                else if (row.Status == "IconMissing") {
                    item = Item(row, true); if (item != null) item.RefusedHash = row.Hash;
                    if (Once(row, "IconMissing")) notices.Add(Note(10, String.Format(ReapplyTexts.IconMissing, app)));
                }
                else if (row.Status == "Changed" && Once(row, "Changed")) notices.Add(Note(7, String.Format(ReapplyTexts.ChangedOutside, app)));
            }
            RememberOwnWrites(rows, true);
            RememberRestoredRows(rows.Where(r => r.Status == "Restored"));
            if (done > 0) notices.Add(Note(4, SharedDoneText(done, rows.Any(r => (r.Status == "Reapplied" || r.Status == "Applied") && r.Change == "New"))));
            // Shortcuts still being written are offered again after a short wait, which grows if they stay that way.
            bool waiting = rows.Any(r => r.Status == "InFlux");
            ScheduleInFluxRetry(rows, "AllUsers");
            if (manual && waiting) notices.Add(Note(9, ReapplyTexts.SharedStillUpdating));
            // A pass a person started always ends with a word, never with its busy text.
            if (manual && !notices.Any(n => !n.TooltipOnly)) notices.Add(Note(12, ReapplyTexts.SharedNothing));
            pendingShared = new ResultItem[0];
            UpdateSharedActions();
            if (reapplyStore != null) reapplyStore.Save();
            return notices;
        }
        List<Notice> FileIconNotices(List<ProjectReconcileRow> rows)
        {
            var notices = new List<Notice>();
            List<string> back = rows.Where(r => r.Status == "Reapplied" || r.Status == "Rebased").Select(r => AppNames.Display(r.Application ?? r.Target)).Distinct().ToList();
            if (back.Count > 0) notices.Add(Note(4, String.Format(back.Count == 1 ? ReapplyTexts.FilesBack : ReapplyTexts.FilesBackMany, AppNames.Join(back))));
            foreach (ProjectReconcileRow row in rows.Where(r => r.Status == "Changed")) {
                ResultItem key = new ResultItem { Scope = "CurrentUser", Shortcut = "files\\" + row.Target, Hash = row.Value ?? "" };
                if (reapplyStore == null || Once(key, "FilesChanged")) notices.Add(Note(7, String.Format(ReapplyTexts.FilesChanged, AppNames.Display(row.Application ?? row.Target))));
            }
            foreach (ProjectReconcileRow row in rows.Where(r => r.Status == "Unreadable")) {
                ResultItem key = new ResultItem { Scope = "CurrentUser", Shortcut = "files\\" + row.Target, Hash = "" };
                if (reapplyStore == null || Once(key, "FilesUnreadable")) notices.Add(Note(10, String.Format(ReapplyTexts.FilesUnreadable, row.Application == null ? "some" : AppNames.Display(row.Application))));
            }
            if (reapplyStore != null) reapplyStore.Save();
            return notices;
        }
    }
}
