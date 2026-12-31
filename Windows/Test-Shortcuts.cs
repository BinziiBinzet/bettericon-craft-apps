using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using BetterIcon.Tray;
using Microsoft.Win32;

static class ShortcutScopeTests
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr SetActiveWindow(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    static IEnumerable<Control> Children(Control parent)
    {
        foreach (Control child in parent.Controls) { yield return child; foreach (Control nested in Children(child)) yield return nested; }
    }
    static string LayoutProblem(Control parent) { return (string)typeof(TrayTests).GetMethod("SettingsLayoutProblem", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { parent }); }
    static T Part<T>(Form dialog, string name) where T : Control { return dialog.Controls.Find(name, true).OfType<T>().FirstOrDefault(part => part.Visible); }
    // What the window before an Apply or a Restore says, from top to bottom, without its buttons.
    public static string Words(Form dialog)
    {
        return String.Join(" | ", new[] { "ChangeHeading", "ChangeSentence", "ChangeUnread", "ChangeShared", "ChangeAsks", "ChangeShow" }.Select(name => Part<Control>(dialog, name)).Where(part => part != null).Select(part => part.Text));
    }
    // The rows of a list of apps, and their tooltips.
    static string[] Listed(Form dialog) { return Children(dialog).OfType<ListView>().Single().Items.Cast<ListViewItem>().Select(item => item.Text + ": " + item.SubItems[1].Text).ToArray(); }
    public static string Tip(Form dialog, string app) { return Children(dialog).OfType<ListView>().Single().Items.Cast<ListViewItem>().Where(item => item.Text == app).Select(item => item.ToolTipText).FirstOrDefault(); }
    static void Follow(LinkLabel link) { typeof(LinkLabel).GetMethod("OnLinkClicked", Instance).Invoke(link, new object[] { new LinkLabelLinkClickedEventArgs(link.Links[0]) }); Application.DoEvents(); }
    public static string[] Opened(Form dialog) { Follow(Part<LinkLabel>(dialog, "ChangeShow")); return Listed(dialog); }
    // Does something that may open one window of BetterIcon's, looks at it and answers it. Returns how many opened.
    public static int Answer(LauncherForm form, Func<Task> start, Action<Form> answer)
    {
        Exception failure = null; int windows = 0; Form answered = null;
        DateTime deadline = DateTime.UtcNow.AddSeconds(60);
        using (System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 25 }) {
            timer.Tick += delegate {
                Form dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(window => window != form && window.Owner == form && window.Visible);
                if (dialog == null || dialog == answered) return;
                answered = dialog; windows++;
                try { answer(dialog); }
                catch (Exception error) { failure = failure ?? error; dialog.DialogResult = DialogResult.Cancel; }
            };
            timer.Start();
            Task task = start();
            while (task != null && !task.IsCompleted && DateTime.UtcNow < deadline) { Application.DoEvents(); Thread.Sleep(10); }
            timer.Stop();
            if (failure != null) throw failure;
            if (task != null && !task.IsCompleted) throw new Exception("What was begun did not finish.");
            if (task != null) task.GetAwaiter().GetResult();
        }
        return windows;
    }
    // An Apply or a Restore. It asks in one window, or in none.
    static int Operation(LauncherForm form, string action, bool confirm, Action<IconChangeDialog> look = null, string application = null)
    {
        int asked = Answer(form, () => (Task)typeof(LauncherForm).GetMethod(action, Instance).Invoke(form, action == "RestoreIcons" ? new object[] { application } : null), window => {
            IconChangeDialog dialog = window as IconChangeDialog;
            if (dialog == null) throw new Exception("Unexpected window: " + window.Text + " " + String.Join(" ", Children(window).OfType<Label>().Select(label => label.Text)));
            if (look != null) look(dialog);
            Part<Button>(dialog, confirm ? "ChangeAccept" : "ChangeCancel").PerformClick();
        });
        if (asked > 1) throw new Exception("An operation opened " + asked + " windows.");
        return asked;
    }
    // The installed apps are read again.
    static void Reread(LauncherForm form) { LoadingTests.Wait((Task)ReapplyTests.Call(form, "RefreshInstalledApps")); LoadingTests.Wait(form); }
    static Label Status(LauncherForm form) { return (Label)ReapplyTests.Field(form, "status"); }
    // Show, after the words of the status line: the rows of the list it opens, or null where it isn't there.
    public static string[] Left(LauncherForm form)
    {
        LinkLabel show = (LinkLabel)ReapplyTests.Field(form, "showLeft"); string[] rows = null;
        form.ShowManager(); ((TabControl)ReapplyTests.Field(form, "pages")).SelectedIndex = 1; Application.DoEvents();
        if (!show.Visible) return null;
        Answer(form, () => { Follow(show); return null; }, dialog => {
            if (!(dialog is AppListDialog) || Part<Control>(dialog, "AppListNote").Text != Status(form).Text) throw new Exception("Show opened " + dialog.Text + ".");
            rows = Listed(dialog); ((Button)dialog.CancelButton).PerformClick();
        });
        return rows;
    }
    static string Join(string[] rows) { return rows == null ? "none" : String.Join(", ", rows); }
    // Everything a window is made of stands inside it, whole, and it is on the screen.
    public static string Trouble(Form dialog)
    {
        Rectangle screen = Screen.FromControl(dialog).WorkingArea;
        string problem = LayoutProblem(dialog);
        if (problem == null) foreach (Label label in Children(dialog).OfType<Label>().Where(label => label.Visible)) if (label.Height < label.GetPreferredSize(new Size(label.Width, 0)).Height || label.Width < label.GetPreferredSize(new Size(label.Width, 0)).Width) problem = label.Name + " is cut off";
        return problem ?? (screen.Contains(dialog.Bounds) ? null : dialog.Bounds + " is not on the screen " + screen);
    }
    // The windows by themselves, with 69 apps, at the sizes that Windows' scaling gives their text, and in every palette.
    static void Windows(Action<bool, string> check)
    {
        ShortcutChange[] many = Enumerable.Range(1, 69).Select(at => new ShortcutChange { App = "app" + at, Name = at == 7 ? "An app whose name is a good deal longer than any other" : "App " + at.ToString("00"), Path = @"C:\Start\App " + at + ".lnk", Shared = at % 3 == 0,
            Stays = at > 62 ? ChangeTexts.NoIcon : null, NoIcon = at > 62 }).ToArray();
        ShortcutChange[] one = { new ShortcutChange { App = "PhotoCraft", Name = "PhotoCraft", Path = @"C:\Start\PhotoCraft.lnk" }, new ShortcutChange { App = "PhotoCraft", Name = "PhotoCraft", Path = @"C:\Desktop\PhotoCraft.lnk" } };
        List<string> wrong = new List<string>(); List<string> sizes = new List<string>();
        foreach (float points in new[] { 10F, 12.5F, 15F, 20F })
            foreach (bool bottom in new[] { false, true })
                using (Font font = new Font("Segoe UI", points))
                using (IconChangeDialog dialog = new IconChangeDialog("Ink Expanded", null, many, ChangeTexts.UnreadShared, "why", true, font)) {
                    AppAppearance.Apply(dialog, AppAppearance.Resolve("Dark", false, false, "sage"));
                    dialog.Show(); Application.DoEvents();
                    Rectangle screen = Screen.FromControl(dialog).WorkingArea; string at = points + " points" + (bottom ? " at the bottom" : "") + ": ";
                    dialog.Location = new Point(screen.Left + 20, bottom ? screen.Bottom - dialog.Height : screen.Top + 20); Application.DoEvents();
                    string closed = Trouble(dialog); Rectangle before = dialog.Bounds; ListView list = Children(dialog).OfType<ListView>().Single(); bool hidden = !list.Visible;
                    int rows = Opened(dialog).Length; string open = Trouble(dialog);
                    int seen = list.ClientSize.Height / list.GetItemRect(0).Height;
                    ListViewItem cut = list.Items.Cast<ListViewItem>().FirstOrDefault(item => TextRenderer.MeasureText(item.SubItems[1].Text, list.Font).Width > list.Columns[1].Width);
                    if (cut != null) wrong.Add(at + "\"" + cut.SubItems[1].Text + "\" is cut off");
                    if (closed != null) wrong.Add(at + closed);
                    if (open != null) wrong.Add(at + "with the list " + open);
                    if (!hidden || rows != 69 || dialog.Width != before.Width || dialog.Height <= before.Height || (bottom ? dialog.Bottom > screen.Bottom : dialog.Top != before.Top) || seen < 2 || seen > 10 || (points < 11 && seen != 10) || list.Columns.Cast<ColumnHeader>().Sum(column => column.Width) > list.ClientSize.Width)
                        wrong.Add(at + rows + " rows, " + seen + " seen, " + before + " became " + dialog.Bounds);
                    if (!bottom) sizes.Add(before.Width + "x" + before.Height + " and " + dialog.Height);
                }
        check(wrong.Count == 0, "The window before an Apply is whole at every scaling, and with the list of 69 apps it grows by up to ten rows and stays on the screen (" + String.Join(", ", sizes) + String.Concat(wrong.Select(text => "; " + text)) + ")");
        // The same window before file icons change, with every reason why a file type stays.
        string[] reasons = { ChangeTexts.OtherApp, ChangeTexts.NoApp, ChangeTexts.Outside, ChangeTexts.SharesIcon, ChangeTexts.StrangeIcon, ChangeTexts.Unread, ChangeTexts.LostImage }; List<string> said = new List<string>(); wrong.Clear();
        foreach (float points in new[] { 10F, 12.5F, 15F, 20F })
            foreach (string pack in new[] { "Ink Expanded", null })
                foreach (int count in new[] { 40, 1 }) {
                    ShortcutChange[] types = Enumerable.Range(1, count).Select(at => new ShortcutChange { App = "Class" + at, Name = ".type" + at, Path = ".type" + at + " (PhotoCraft)" }).Concat(reasons.Select((reason, at) => new ShortcutChange { App = "Stays" + at, Name = ".stays" + at, Path = ".stays" + at, Stays = reason, NoIcon = at < 2 })).ToArray();
                    using (Font font = new Font("Segoe UI", points))
                    using (IconChangeDialog dialog = new IconChangeDialog(pack, null, types, null, null, true, font, true)) {
                        dialog.Show(); Application.DoEvents(); string words = dialog.Text + ": " + Words(dialog), closed = Trouble(dialog); int rows = Opened(dialog).Length; string open = Trouble(dialog); ListView list = Children(dialog).OfType<ListView>().Single();
                        wrong.AddRange(list.Items.Cast<ListViewItem>().Select(item => item.SubItems[1].Text).Where(text => TextRenderer.MeasureText(text, list.Font).Width > list.Columns[1].Width).Concat(new[] { closed, open, rows == count + reasons.Length ? null : rows + " rows" }).Where(text => text != null).Select(text => points + " points: " + text));
                        if (points < 11) said.Add(words);
                    }
                }
        check(wrong.Count == 0 && said.SequenceEqual(new[] { "Apply file icons: Apply Ink Expanded? | 40 file types get its icons. You can put the original ones back at any time. | Show the 40 file types",
            "Apply file icons: Apply Ink Expanded? | 1 file type gets its icon. You can put the original one back at any time. | Show the file types", "Restore file icons: Restore the original file icons? | 40 file types get their own icons back. | Show the 40 file types",
            "Restore file icons: Restore the original file icons? | 1 file type gets its own icon back. | Show the file types" }), "File icons change after the same window, which counts file types and is whole at every scaling (" + String.Join(" // ", said) + String.Concat(wrong.Select(text => "; " + text)) + ")");
        using (Font font = new Font("Segoe UI", 10F))
        using (IconChangeDialog dialog = new IconChangeDialog(null, "PhotoCraft", one, null, null, true, font)) {
            dialog.Show(); Application.DoEvents(); ToolTip tips = (ToolTip)typeof(IconChangeDialog).GetField("tips", Instance).GetValue(dialog);
            string paths = tips.GetToolTip(Part<Label>(dialog, "ChangeSentence"));
            check(Words(dialog) == "Restore PhotoCraft's icon? | PhotoCraft gets its own icon back." && paths == @"C:\Start\PhotoCraft.lnk" + Environment.NewLine + @"C:\Desktop\PhotoCraft.lnk" && Part<Button>(dialog, "ChangeAccept").Text == "Restore" && !dialog.WithShared,
                "Where one app changes altogether there is no list to show, and its shortcuts are in the sentence's tooltip (" + Words(dialog) + ")");
        }
        ShortcutChange[] partly = { one[0], new ShortcutChange { App = "PhotoCraft", Name = "PhotoCraft", Path = "p", Stays = "why" } };
        using (Font font = new Font("Segoe UI", 10F))
        using (IconChangeDialog dialog = new IconChangeDialog(null, "PhotoCraft", partly, null, null, true, font)) {
            dialog.Show(); Application.DoEvents(); string words = Words(dialog), row = String.Join(", ", Opened(dialog));
            check(words == "Restore PhotoCraft's icon? | PhotoCraft gets its own icon back. | Show details" && row == "PhotoCraft: Gets its own icon back, but 1 shortcut stays" && Tip(dialog, "PhotoCraft").EndsWith("p \u00B7 why", StringComparison.Ordinal),
                "Where a shortcut of that app stays as it is, the window can show that (" + words + "; " + row + ")");
        }
        foreach (bool asks in new[] { true, false })
            using (Font font = new Font("Segoe UI", 10F))
            using (IconChangeDialog dialog = new IconChangeDialog("Ink", null, new[] { new ShortcutChange { App = "PhotoCraft", Name = "PhotoCraft", Path = "p", Shared = true } }, null, null, asks, font)) {
                dialog.Show(); Application.DoEvents(); string words = Words(dialog);
                check(dialog.WithShared && words == "Apply Ink? | PhotoCraft gets its icon. You can put the original one back at any time. | " + (asks ? "Windows asks for permission, because all users share these shortcuts." : "All users share these shortcuts."),
                    "With only shared shortcuts to change the window says so, and that Windows asks where it does (" + words + ")");
            }
        // Every app has one row, whatever becomes of its shortcuts.
        ShortcutChange[] mixed = { new ShortcutChange { App = "a", Name = "Beta", Path = "a1" }, new ShortcutChange { App = "A", Name = "Beta", Path = "a2", Stays = "changed outside BetterIcon" }, new ShortcutChange { App = "b", Name = "Alpha", Path = "b1", Shared = true },
            new ShortcutChange { App = "c", Name = "Gamma", Path = "c1" }, new ShortcutChange { App = "c", Name = "Gamma", Path = "c2", Shared = true }, new ShortcutChange { App = "d", Name = "Delta", Path = "d1", Stays = "why" }, new ShortcutChange { App = "d", Name = "Delta", Path = "d2", Shared = true, Stays = "because" } };
        Func<bool, string> told = shared => String.Join(" / ", AppRow.Of(mixed, "Changes", shared).Select(row => row.Name + ": " + row.What + " [" + row.Tip.Replace(Environment.NewLine, ", ") + "]"));
        check(told(true) == "Alpha: Changes [b1] / Beta: Changes, but 1 shortcut stays [a1, a2 \u00B7 changed outside BetterIcon] / Gamma: Changes [c1, c2] / Delta: Stays: why [d1 \u00B7 why, d2 \u00B7 because]" &&
            told(false) == "Beta: Changes, but 1 shortcut stays [a1, a2 \u00B7 changed outside BetterIcon] / Gamma: Changes, but 1 shortcut stays [c1, c2 \u00B7 all users share it] / Alpha: Stays: all users share it [b1 \u00B7 all users share it] / Delta: Stays: why [d1 \u00B7 why, d2 \u00B7 because]",
            "The list has one row for each app: first those that change, then those that stay and why, with each shortcut and its reason in the tooltip (" + told(true) + " // " + told(false) + ")");
        ShortcutChange[] rest = { mixed[0], mixed[1], mixed[3], mixed[4], new ShortcutChange { App = "c", Name = "Gamma", Path = "c3", Stays = "why" }, new ShortcutChange { App = "c", Name = "Gamma", Path = "c4", Stays = "because" } };
        string after = String.Join(" / ", AppRow.Of(rest, null, true).Select(row => row.Name + ": " + row.What));
        check(after == "Beta: 1 shortcut stays: changed outside BetterIcon / Gamma: 2 shortcuts stay: why", "The list of what was left says of an app that has changed in part how many of its shortcuts stay, and why (" + after + ")");
        // With Tab, from the top: whatever takes the keyboard has a name, and a tooltip of its own or on its rows.
        using (Font font = new Font("Segoe UI", 10F))
        using (IconChangeDialog dialog = new IconChangeDialog("Ink", null, many, null, null, true, font)) using (AppListDialog left = new AppListDialog("Left", "note", null, null, font)) using (AppListDialog added = new AppListDialog("Added", "note", "Remove...", "tip", font)) {
            Func<Form, string> walk = window => {
                List<string> stops = new List<string>(); ToolTip tips = (ToolTip)window.GetType().GetField("tips", Instance).GetValue(window);
                for (Control part = window.GetNextControl(null, true); part != null; part = window.GetNextControl(part, true))
                    if (part.TabStop && part.CanSelect) stops.Add(part.Name + (String.IsNullOrEmpty(part.AccessibilityObject.Name) ? " without a name" : "") + (!(part is ListView) && String.IsNullOrEmpty(tips.GetToolTip(part)) ? " without a tooltip" : ""));
                return String.Join(", ", stops);
            };
            foreach (AppListDialog list in new[] { left, added }) list.Fill(AppRow.Of(many, null, true));
            foreach (Form window in new Form[] { dialog, left, added }) window.Show(); Application.DoEvents();
            string closed = walk(dialog); Opened(dialog); string open = walk(dialog), read = walk(left), acts = walk(added);
            check(closed == "ChangeShared, ChangeShow, ChangeAccept, ChangeCancel" && open == "ChangeShared, ChangeApps, ChangeAccept, ChangeCancel" && read == "AppListRows, AppListClose" && acts == "AppListRows, AppListAction, AppListClose",
                "Tab goes through the new windows from top to bottom, and everything on the way has a name and a tooltip (" + closed + " / " + open + " / " + read + " / " + acts + ")");
        }
        // The app's palettes, dark and light, and the colors of Windows' high contrast.
        List<string> pale = new List<string>(); string[] looks = AppBranding.Styles.SelectMany(style => new[] { style + " Dark", style + " Light" }).Concat(new[] { "Windows Contrast" }).ToArray();
        using (Font font = new Font("Segoe UI", 10F))
            foreach (string look in looks)
                using (IconChangeDialog dialog = new IconChangeDialog("Ink", null, many, ChangeTexts.UnreadOwn, null, true, font)) using (AppListDialog left = new AppListDialog("Left", "note", "Remove...", "tip", font)) {
                    AppearancePalette palette = AppAppearance.Resolve(look.Split(' ')[1], false, look == "Windows Contrast", look.Split(' ')[0]);
                    foreach (Form window in new Form[] { dialog, left }) {
                        AppAppearance.Apply(window, palette);
                        foreach (Control part in Children(window).Where(part => part is Label || part is Button || part is ListView || part is CheckBox || part is TextBox)) {
                            Color words = part is LinkLabel ? ((LinkLabel)part).LinkColor : part.ForeColor;
                            if (AppAppearance.Contrast(words, part.BackColor) < 4.5) pale.Add(look + " " + part.Name);
                        }
                    }
                }
        check(looks.Length >= 21 && pale.Count == 0, "Every word of the new windows is readable in every palette and in Windows' high contrast (" + looks.Length + (pale.Count == 0 ? "" : "; " + String.Join(", ", pale)) + ")");
    }
    public static void Run(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        Windows(check);
        string links = Path.Combine(root, "scope-choice-links"), state = Path.Combine(root, "scope-choice-state");
        Directory.CreateDirectory(links); Directory.CreateDirectory(state);
        string photo = Path.Combine(links, "PhotoCraft.lnk"), film = Path.Combine(links, "FilmCraft.lnk");
        File.Copy(Path.Combine(root, "PhotoCraft.lnk"), photo); File.Copy(Path.Combine(root, "PhotoCraft.lnk"), film);
        byte[] originalPhoto = File.ReadAllBytes(photo), originalFilm = File.ReadAllBytes(film);
        string preferencesPath = Path.Combine(state, "tray-preferences.json"), manifest = Path.Combine(state, "manifest.json");
        File.WriteAllText(preferencesPath, json.Serialize(new Preferences { Theme = "Craft-Icons-Zach/Satin", AppliedTheme = "", Scope = "AllUsers", IconSize = 48, Hotkey = new HotkeySettings { Enabled = false } }));
        Exception failure = null;
        using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (EventWaitHandle stop = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (LauncherForm form = new LauncherForm(source, new FixtureConfig { ShortcutDirectory = new[] { links }, StateDirectory = state, KeepOpenForAutomation = true }, true, show, stop))
        using (LauncherContext context = new LauncherContext(form))
        using (System.Windows.Forms.Timer ready = new System.Windows.Forms.Timer { Interval = 50 }) {
            Func<string, object> field = name => typeof(LauncherForm).GetField(name, Instance).GetValue(form);
            ready.Tick += delegate {
                if ((bool)field("busy") || field("catalog") == null) return;
                ready.Stop();
                try {
                    form.ShowManager(); Label status = Status(form); TabControl pages = (TabControl)field("pages");
                    foreach (Size size in new[] { new Size(790, 570), new Size(900, 690) }) {
                        form.Size = size; pages.SelectedIndex = 1;
                        form.PerformLayout(); Application.DoEvents();
                        string problem = LayoutProblem((Control)field("settingsContent"));
                        check(problem == null, "Simplified Settings remains contained at " + size.Width + "x" + size.Height + (problem == null ? "" : ": " + problem));
                    }
                    check(!Children(form).Any(control => control.AccessibleName == "Shortcut locations") && typeof(LauncherForm).GetField("scopes", Instance) == null,
                        "Settings no longer contains a shortcut-location dropdown");
                    byte[] before = File.ReadAllBytes(preferencesPath);
                    Func<bool> untouched = () => File.ReadAllBytes(preferencesPath).SequenceEqual(before) && !File.Exists(manifest) && File.ReadAllBytes(photo).SequenceEqual(originalPhoto) && File.ReadAllBytes(film).SequenceEqual(originalFilm);
                    // Where nothing is shared, the window has no word of it.
                    string words = null, trouble = null, texts = null; bool owns = false, keys = false;
                    ContextMenuStrip tray = TrayTests.TrayMenu(form);
                    Action<IconChangeDialog> look = dialog => {
                        words = Words(dialog); trouble = Trouble(dialog); Button accept = Part<Button>(dialog, "ChangeAccept"), cancel = Part<Button>(dialog, "ChangeCancel");
                        keys = dialog.AcceptButton == accept && dialog.CancelButton == cancel && dialog.ActiveControl == accept && accept.AccessibleDescription == Part<Label>(dialog, "ChangeSentence").Text && !String.IsNullOrEmpty(cancel.AccessibleDescription);
                        texts = dialog.Text + ", " + accept.Text + ", " + cancel.Text;
                        owns = !IsWindowEnabled(form.Handle) && !TrayTests.TrayMenu(form).Items.Cast<ToolStripItem>().Any(item => item.Enabled && (item.Text == "Manage Icons..." || item.Text == "Settings..." || item.Text == "Exit BetterIcon"));
                    };
                    status.Text = "Something was done."; int asked = Operation(form, "ApplyTheme", false, look);
                    check(asked == 1 && words == "Apply Cardboard? | 2 of your apps get its icons. You can put the original ones back at any time. | Show the 2 apps" && texts == "Apply icons, Apply, Cancel" && keys && trouble == null,
                        "Apply icons asks in one window that says how many apps get the pack's icons. Enter applies and Escape cancels (" + words + "; " + texts + "; " + trouble + ")");
                    check(owns, "The window owns input while its native parent and the tray's commands are unavailable");
                    check(untouched() && status.Text == "Something was done." && Left(form) == null, "Canceling it leaves preferences, shortcuts and backup state unchanged, and the status line as it was (" + status.Text + ")");
                    pages.SelectedIndex = 1; words = null;
                    Answer(form, () => { ((Button)field("apply")).PerformClick(); ReapplyTests.WaitFor(() => words != null, 60); return null; }, dialog => { words = Words(dialog); Part<Button>(dialog, "ChangeCancel").PerformClick(); });
                    ReapplyTests.WaitFor(() => !(bool)field("busy"), 30);
                    check(words != null && words.StartsWith("Apply Cardboard?", StringComparison.Ordinal) && !TrayTests.TrayMenu(form).Items.OfType<ToolStripMenuItem>().Any(item => item.Text.StartsWith("Restore")) && FileTypeTests.MenuItem(form, false, "Restore app defaults...") == null,
                        "The button opens the same window. The tray menu no longer has a Restore of its own, and with nothing changed yet the pack list's menu has none either");
                    // The list opens in the same window, also with Enter on its link, which applies nothing.
                    string[] rows = null; string tip = null; bool still = false, focused = false;
                    Operation(form, "ApplyTheme", false, dialog => {
                        LinkLabel link = Part<LinkLabel>(dialog, "ChangeShow"); link.Focus();
                        Message enter = Message.Create(link.Handle, 0x0100, new IntPtr((int)Keys.Enter), IntPtr.Zero);
                        if (!link.PreProcessMessage(ref enter)) SendMessage(enter.HWnd, enter.Msg, enter.WParam, enter.LParam);
                        Application.DoEvents();
                        still = dialog.Visible && dialog.DialogResult == DialogResult.None && !link.Visible; focused = Children(dialog).OfType<ListView>().Single().Focused;
                        rows = Listed(dialog); tip = Tip(dialog, "FilmCraft"); trouble = Trouble(dialog);
                    });
                    check(still && focused && rows.SequenceEqual(new[] { "FilmCraft: Gets the pack's icon", "PhotoCraft: Gets the pack's icon" }) && tip == film && trouble == null && untouched(),
                        "Enter on Show the 2 apps opens the list in the same window and applies nothing: one row for each app, with its shortcut in the tooltip (" + still + ", " + focused + ", " + Join(rows) + ", " + tip + ", " + trouble + ")");

                    List<string> working = new List<string>(); EventHandler heard = delegate { working.Add(status.Text); }; status.TextChanged += heard; asked = Operation(form, "ApplyTheme", true); status.TextChanged -= heard;
                    check(working.FirstOrDefault() == "Looking at your apps...", "Before the window opens the line says that BetterIcon looks at the apps (" + String.Join(" | ", working) + ")");
                    check(asked == 1 && !File.ReadAllBytes(photo).SequenceEqual(originalPhoto) && !File.ReadAllBytes(film).SequenceEqual(originalFilm) && json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).Scope == "AllUsers",
                        "Apply changes the user's own shortcuts, whatever an earlier version saved as the location");
                    check(status.Text == "2 apps have Cardboard's icons." && Left(form) == null && ReapplyTests.ExactEvents(state, "Elevation requested") == 0, "Afterwards no window opens: the status line says how many apps have the pack's icons (" + status.Text + ")");
                    Preferences afterApply = json.Deserialize<Preferences>(File.ReadAllText(preferencesPath));
                    check(afterApply.AppliedTheme == ((ThemeEntry)((ComboBox)field("themes")).SelectedItem).Id && afterApply.AppliedArtwork != null && File.Exists(afterApply.AppliedArtwork["PhotoCraft"]),
                        "A confirmed application becomes the pack the Launcher shows");
                    // Every app has the pack's icon already: nothing is asked and nothing is written, and the line says what is true anyway.
                    Func<string> kept = () => String.Join("|", new[] { photo, film, manifest, preferencesPath }.Select(path => Convert.ToBase64String(File.ReadAllBytes(path))));
                    string written = kept(); status.Text = ""; asked = Operation(form, "ApplyTheme", true);
                    check(asked == 0 && status.Text == "2 apps have Cardboard's icons." && Left(form) == null && kept() == written, "Where every app has the pack's icon already no window opens, nothing is written, and the line says so (" + asked + ", " + status.Text + ")");
                    // Another pack was the last one applied, as to an app that is gone since: this one is in use again without a window.
                    ((Preferences)field("preferences")).AppliedTheme = ThemeEntry.DefaultThemeId; ReapplyTests.Call(form, "SavePreferences"); byte[] shows = File.ReadAllBytes(photo); asked = Operation(form, "ApplyTheme", true); Preferences used = json.Deserialize<Preferences>(File.ReadAllText(preferencesPath));
                    check(asked == 0 && status.Text == "2 apps have Cardboard's icons." && used.AppliedTheme == afterApply.AppliedTheme && used.AppliedArtwork != null && File.ReadAllBytes(photo).SequenceEqual(shows), "A pack that every app shows already is in use again once it is applied, also without a window (" + asked + ", " + status.Text + ", " + used.AppliedTheme + ")");

                    // A pack with an icon for one of the two, and a shortcut someone gave another icon.
                    string solo = Path.Combine(root, "scope-solo.png");
                    using (Bitmap image = new Bitmap(64, 64)) { using (Graphics canvas = Graphics.FromImage(image)) canvas.Clear(Color.Teal); image.Save(solo, System.Drawing.Imaging.ImageFormat.Png); }
                    ThemeEntry cardboard = (ThemeEntry)((ComboBox)field("themes")).SelectedItem, mine = ((PackLibrary)field("library")).Save("Squares", new Dictionary<string, string> { { "PhotoCraft", solo } }, null);
                    ReapplyTests.Call(form, "ReloadLibrary", mine.Id); LoadingTests.Wait(form);
                    Operation(form, "ApplyTheme", true, dialog => { words = Words(dialog); rows = Opened(dialog); });
                    check(words == "Apply Squares? | PhotoCraft gets its icon. You can put the original one back at any time. | Show the apps" && rows.SequenceEqual(new[] { "PhotoCraft: Gets the pack's icon", "FilmCraft: Stays: the pack has no icon for it" }) &&
                        status.Text == "PhotoCraft has Squares' icon." && Left(form) == null, "An app the pack has no icon for stands at the end of the list with the reason, and is nothing to report afterwards (" + words + "; " + Join(rows) + "; " + status.Text + ")");
                    // The pack gets another image for it: the pack's icon is another one now. An edit gives a pack of one's own another ID, and an update of a
                    // published one changes only the image.
                    int same = Operation(form, "ApplyTheme", true); string worn = json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).AppliedArtwork["PhotoCraft"]; byte[] first = File.ReadAllBytes(photo);
                    using (Bitmap image = new Bitmap(64, 64)) { using (Graphics canvas = Graphics.FromImage(image)) canvas.Clear(Color.Orange); image.Save(solo, System.Drawing.Imaging.ImageFormat.Png); }
                    mine = ((PackLibrary)field("library")).Save("Squares", new Dictionary<string, string> { { "PhotoCraft", solo } }, mine.LibraryId);
                    ReapplyTests.Call(form, "ReloadLibrary", mine.Id); LoadingTests.Wait(form); asked = Operation(form, "ApplyTheme", true); int again = Operation(form, "ApplyTheme", true);
                    check(same == 0 && asked == 1 && again == 0 && !File.ReadAllBytes(photo).SequenceEqual(first) && json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).AppliedArtwork["PhotoCraft"] != worn && status.Text == "PhotoCraft has Squares' icon.",
                        "A pack that got another image for an app is asked about again and gives the app that image (" + same + ", " + asked + ", " + again + ", " + status.Text + ")");
                    first = File.ReadAllBytes(photo); string drawn = ((ThemeEntry)((ComboBox)field("themes")).SelectedItem).Icons.Single().Path;
                    using (Bitmap image = new Bitmap(64, 64)) { using (Graphics canvas = Graphics.FromImage(image)) canvas.Clear(Color.Purple); image.Save(drawn, System.Drawing.Imaging.ImageFormat.Png); }
                    asked = Operation(form, "ApplyTheme", true); again = Operation(form, "ApplyTheme", true);
                    check(asked == 1 && again == 0 && !File.ReadAllBytes(photo).SequenceEqual(first), "So is one whose image was updated in its place (" + asked + ", " + again + ", " + status.Text + ")");
                    // FilmCraft still has Cardboard's icon, PhotoCraft has not: the window counts all the apps the pack covers.
                    ReapplyTests.Call(form, "ReloadLibrary", cardboard.Id); LoadingTests.Wait(form); Operation(form, "ApplyTheme", false, dialog => words = Words(dialog));
                    check(words == "Apply Cardboard? | 2 of your apps get its icons. You can put the original ones back at any time. | Show the 2 apps", "The window counts every app the pack covers, also one that has the pack's icon already (" + words + ")");
                    BetterIcon.Windows.ShellLink.SetIcon(film, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "imageres.dll")); File.SetLastWriteTimeUtc(film, DateTime.UtcNow.AddMinutes(-1));
                    byte[] changed = File.ReadAllBytes(film);
                    ReapplyTests.Call(form, "ReloadLibrary", cardboard.Id); LoadingTests.Wait(form);
                    Operation(form, "ApplyTheme", true, dialog => { words = Words(dialog); rows = Opened(dialog); });
                    string line = status.Text; string[] left = Left(form); LinkLabel after = (LinkLabel)field("showLeft"); Size size0 = form.Size; form.Size = new Size(790, 570); Application.DoEvents();
                    int width = TextRenderer.MeasureText(status.Text, status.Font, Size.Empty, TextFormatFlags.NoPrefix).Width; bool beside = after.Visible && after.Text == "Show" && after.Left >= width - 8 && after.Left <= width + 8 && after.Top >= 0 && after.Bottom <= status.Height && after.TabStop && form.GetNextControl(status, true) == after && !String.IsNullOrEmpty(after.AccessibleDescription) && ((ToolTip)field("appearanceTips")).GetToolTip(after) == after.AccessibleDescription && LayoutProblem((Control)field("settingsContent")) == null;
                    form.Size = size0;
                    check(words.StartsWith("Apply Cardboard? | PhotoCraft gets its icon.", StringComparison.Ordinal) && rows.SequenceEqual(new[] { "PhotoCraft: Gets the pack's icon", "FilmCraft: Stays: changed outside BetterIcon" }) && File.ReadAllBytes(film).SequenceEqual(changed) &&
                        line == "PhotoCraft has Cardboard's icon. 1 app was left as it is." && left != null && left.SequenceEqual(new[] { "FilmCraft: Stays: changed outside BetterIcon" }),
                        "A shortcut that was changed outside BetterIcon stays, the line counts its app, and Show lists it with the reason (" + words + "; " + Join(rows) + "; " + line + "; " + Join(left) + ")");
                    check(beside, "Show stands right after the words of the status line, also in the smallest window (" + after.Bounds + " after " + width + ")");
                    status.Text = "Something else."; Application.DoEvents(); bool gone = !after.Visible; status.Text = line; Application.DoEvents();
                    check(gone && after.Visible, "Show goes with the words it belongs to and comes back with them");
                    // What one sees anyway is not said: it would take the last result away, and with it the only way to this list.
                    List<string> lost = new List<string>(); CheckBox names = (CheckBox)field("showAppNames"); TrackBar slider = (TrackBar)field("iconSizeSlider"); Button appearance = (Button)field("appearanceModeButton"); int pixels = slider.Value;
                    Action<string, Action> keeps = (what, act) => { act(); Application.DoEvents(); if (status.Text != line || !after.Visible) lost.Add(what + ": " + status.Text); status.Text = line; };
                    keeps("the names", () => { names.Checked = !names.Checked; names.Checked = !names.Checked; }); keeps("a new size", () => { slider.Value = pixels + 8; slider.Value = pixels; });
                    keeps("the same size once more", () => ReapplyTests.Call(form, "CommitIconSizeValue")); keeps("the appearance", () => { for (int i = 0; i < 3; i++) appearance.PerformClick(); });
                    keeps("an Apply with nothing to change", () => Operation(form, "ApplyTheme", true)); keeps("a Restore that was given up", () => Operation(form, "RestoreIcons", false));
                    ReapplyTests.Call(form, "ReloadLibrary", mine.Id); LoadingTests.Wait(form); status.Text = line; keeps("an Apply that was given up", () => { if (Operation(form, "ApplyTheme", false) != 1) lost.Add("no window"); });
                    ReapplyTests.Call(form, "ReloadLibrary", cardboard.Id); LoadingTests.Wait(form); status.Text = line;
                    check(lost.Count == 0, "The names, the size, the appearance and a window that was canceled leave a result and its Show where they are (" + String.Join("; ", lost) + ")");
                    // A size that is no number goes back without a word. What went wrong with one is said, until one is right.
                    TextBox number = (TextBox)field("iconSizeValue"); number.Text = "much"; ReapplyTests.Call(form, "CommitIconSizeValue"); string typed = number.Text, silent = status.Text; ReapplyTests.Call(form, "TellSizeTrouble", "It can't be saved."); string much = status.Text; ReapplyTests.Call(form, "CommitIconSizeValue");
                    check(typed == pixels.ToString() && silent == line && much == "It can't be saved." && status.Text == "", "A size that is no number goes back without a word, and what went wrong with a size is said until one is right (" + typed + " / " + silent + " / " + much + " / " + status.Text + ")"); status.Text = line;
                    // With text twice as large and the window as small as it gets, the page scrolls. The line is brought into view.
                    Panel page = (Panel)field("settingsScroll"); Font usual = form.Font; AutoScaleMode scaling = form.AutoScaleMode; form.AutoScaleMode = AutoScaleMode.None;
                    using (Graphics canvas = form.CreateGraphics()) form.Font = new Font(usual.FontFamily, usual.SizeInPoints * 192F / canvas.DpiX);
                    form.Size = new Size(790, 570); Application.DoEvents(); page.AutoScrollPosition = Point.Empty; Application.DoEvents();
                    Func<bool> inView = () => page.RectangleToScreen(page.ClientRectangle).Contains(status.RectangleToScreen(status.ClientRectangle));
                    bool below = !inView(), whole = page.DisplayRectangle.Height == page.Controls[0].Height && page.Controls[0].Height > page.ClientSize.Height; ReapplyTests.Call(form, "TellChange", line, new[] { new ShortcutChange { App = "a", Name = "A", Path = "a", Stays = "why" } }); Application.DoEvents(); bool brought = inView() && after.Visible;
                    form.Font = usual; form.Size = size0; form.AutoScaleMode = scaling; Application.DoEvents();
                    check(below && whole && brought, "Where the page scrolls, it does so down to its end, and moves to the line that says what became of the change (" + below + ", " + whole + ", " + brought + ")");
                    // Nothing that could change: no window, and the line says so.
                    File.Delete(photo); Reread(form);
                    asked = Operation(form, "ApplyTheme", true); line = status.Text; left = Left(form); string applied = json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).AppliedTheme;
                    ReapplyTests.Call(form, "ReloadLibrary", mine.Id); LoadingTests.Wait(form); int none = Operation(form, "ApplyTheme", true); string noneHere = status.Text; string[] noneLeft = Left(form);
                    check(asked == 0 && line == "No icons changed. 1 app was left as it is." && left != null && left.Length == 1 && none == 0 && noneHere == "No icons changed. This pack has no icon for your apps." && noneLeft == null && applied == cardboard.Id,
                        "When nothing would change no window opens, and the status line says why (" + asked + ", " + line + ", " + none + ", " + noneHere + ")");
                    ReapplyTests.Call(form, "ReloadLibrary", cardboard.Id); LoadingTests.Wait(form);
                    File.WriteAllBytes(photo, originalPhoto); File.WriteAllBytes(film, originalFilm); File.Delete(manifest); Reread(form);
                    Operation(form, "ApplyTheme", true);

                    byte[] themedPhoto = File.ReadAllBytes(photo), records = File.ReadAllBytes(manifest);
                    check(FileTypeTests.MenuItem(form, false, "Restore app defaults...") != null, "Once icons are applied, the pack list's menu offers to restore them");
                    line = status.Text; Operation(form, "RestoreIcons", false, dialog => { look(dialog); rows = Opened(dialog); });
                    check(words == "Restore the original icons? | 2 apps get their own icons back. | Show the 2 apps" && texts == "Restore icons, Restore, Cancel" && keys && owns && trouble == null && rows.SequenceEqual(new[] { "FilmCraft: Gets its own icon back", "PhotoCraft: Gets its own icon back" }) &&
                        File.ReadAllBytes(photo).SequenceEqual(themedPhoto) && File.ReadAllBytes(manifest).SequenceEqual(records) && status.Text == line && line == "2 apps have Cardboard's icons.",
                        "Restore asks in the same window, and canceling it preserves shortcuts, backups and what the line says (" + words + "; " + texts + "; " + Join(rows) + "; " + trouble + ")");
                    ((ComboBox)field("themes")).SelectedIndex = 0; LoadingTests.Wait(form); Button putBack = (Button)field("apply"); bool there = putBack.Visible;
                    asked = Operation(form, "ApplyTheme", false, dialog => words = Words(dialog));
                    check(asked == 1 && words.StartsWith("Restore the original icons?", StringComparison.Ordinal) && File.ReadAllBytes(photo).SequenceEqual(themedPhoto), "Applying the virtual ArtCraft default asks what Restore asks, and can be canceled without changes");
                    asked = Operation(form, "RestoreIcons", true);
                    check(asked == 1 && File.ReadAllBytes(photo).SequenceEqual(originalPhoto) && File.ReadAllBytes(film).SequenceEqual(originalFilm) && status.Text == "2 apps have their own icons back." && Left(form) == null, "Restore returns both disposable shortcuts byte-for-byte and says how many apps have their own icons (" + status.Text + ")");
                    Preferences afterRestore = json.Deserialize<Preferences>(File.ReadAllText(preferencesPath));
                    check(afterRestore.AppliedTheme == ThemeEntry.DefaultThemeId && afterRestore.AppliedArtwork == null, "Restoring every default returns the Launcher to the original icons");
                    check(!((bool)field("busy")) && tray.Enabled && IsWindowEnabled(form.Handle), "Completed and canceled operations restore normal launcher and tray input");
                    byte[] defaultBefore = File.ReadAllBytes(preferencesPath);
                    asked = Operation(form, "RestoreIcons", true); line = status.Text; asked += Operation(form, "ApplyTheme", true);
                    check(asked == 0 && line == "The original icons are in use." && status.Text == line && File.ReadAllBytes(preferencesPath).SequenceEqual(defaultBefore) && File.ReadAllBytes(photo).SequenceEqual(originalPhoto), "With nothing to restore no window opens, and the status line says so (" + line + ")");
                    check(there && !putBack.Visible, "With every icon back there is nothing left to restore, and the button is gone");
                    asked = Operation(form, "RestoreIcons", true, null, "WordCraft"); line = status.Text; asked += Operation(form, "RestoreIcons", true, null, "PhotoCraft");
                    check(asked == 0 && line == "WordCraft has its own icon already." && status.Text == "PhotoCraft has its own icon already." && File.ReadAllBytes(photo).SequenceEqual(originalPhoto), "Nor does one open for a single app that has nothing to restore (" + line + "; " + status.Text + ")");
                    stop.Set();
                }
                catch (Exception error) { failure = error; context.ExitThread(); }
            };
            ready.Start(); Application.Run(context); if (failure != null) throw failure;
        }
    }
    static string EncodingText(byte[] bytes) { return System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'); }
    // BetterIcon's records of changed shortcuts, cut short: what the window says before anything is confirmed.
    public static void DamagedRecords(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        string links = Path.Combine(root, "damaged-links"), shared = Path.Combine(root, "damaged-shared"), state = Path.Combine(root, "damaged-state"), sharedState = Path.Combine(root, "damaged-shared-state");
        foreach (string folder in new[] { links, shared, state, sharedState }) Directory.CreateDirectory(folder);
        string photo = Path.Combine(links, "PhotoCraft.lnk"), launcher = Path.Combine(links, "ArtCraft Launcher.lnk"), word = Path.Combine(shared, "WordCraft.lnk"), manifest = Path.Combine(state, "manifest.json"), sharedManifest = Path.Combine(sharedState, "manifest.json");
        foreach (string link in new[] { photo, launcher, word }) File.Copy(Path.Combine(root, "PhotoCraft.lnk"), link);
        byte[] original = File.ReadAllBytes(photo);
        ReapplyTests.Apply(source, new FixtureConfig { ShortcutDirectory = new[] { links }, StateDirectory = state });
        byte[] good = File.ReadAllBytes(manifest), cut = good.Take(good.Length / 2).ToArray(), themed = File.ReadAllBytes(photo);
        File.WriteAllBytes(sharedManifest, cut);
        File.WriteAllText(Path.Combine(state, "tray-preferences.json"), json.Serialize(new Preferences { Theme = "Craft-Icons-Zach/Satin", IconSize = 48, Hotkey = new HotkeySettings { Enabled = false } }));
        FixtureConfig fixture = new FixtureConfig { ShortcutDirectory = new[] { links }, StateDirectory = state, SharedShortcutDirectory = new[] { shared }, SharedStateDirectory = sharedState, KeepOpenForAutomation = true };
        const string unread = "Cannot read the backup manifest (manifest.json), BetterIcon's record of the shortcuts it changed. Nothing was changed. The original shortcuts are still in the backups folder beside it.";
        const string can = ": Stays: its record can't be read";
        ReapplyTests.WithForm(source, fixture, form => {
            string words = null, why = null; string[] rows = null; Label status = Status(form);
            Action<IconChangeDialog> look = dialog => {
                words = Words(dialog); Label trouble = Part<Label>(dialog, "ChangeUnread");
                why = trouble == null ? null : ((ToolTip)typeof(IconChangeDialog).GetField("tips", Instance).GetValue(dialog)).GetToolTip(trouble); rows = Part<LinkLabel>(dialog, "ChangeShow") == null ? new string[0] : Opened(dialog);
            };
            int asked = Operation(form, "RestoreIcons", false, look, "ArtCraftLauncher");
            check(asked == 1 && words.StartsWith("Restore ArtCraft Launcher's icon? | ArtCraft Launcher gets its own icon back.", StringComparison.Ordinal) && !rows.Any(row => row.StartsWith("PhotoCraft", StringComparison.Ordinal)), "Restoring one app names it as people do (" + words + ")");
            asked = Operation(form, "RestoreIcons", true, look); string line = status.Text; string[] left = Left(form);
            check(asked == 1 && words == "Restore the original icons? | 2 apps get their own icons back. | " + ChangeTexts.UnreadShared + " | Show the 2 apps" && why == unread && rows.Length == 3 && rows[2] == "The shared shortcuts" + can && File.ReadAllBytes(photo).SequenceEqual(original) &&
                line == "2 apps have their own icons back. " + ChangeTexts.UnreadShared && left != null && left.SequenceEqual(new[] { "The shared shortcuts" + can }) && File.ReadAllBytes(sharedManifest).SequenceEqual(cut) && ReapplyTests.ExactEvents(state, "Elevation requested") == 0,
                "Shared records that can't be read are named before the Restore is confirmed and left alone, the own shortcuts are restored, and Windows is asked for no permission (" + words + "; " + Join(rows) + "; " + line + "; " + Join(left) + ")");
            File.WriteAllBytes(manifest, cut); File.WriteAllBytes(photo, themed);
            asked = Operation(form, "RestoreIcons", true); line = status.Text; left = Left(form);
            check(asked == 0 && line == "No icons changed. " + ChangeTexts.UnreadBoth && left != null && left.SequenceEqual(new[] { "The shared shortcuts" + can, "Your own shortcuts" + can }), "With no records that can be read there is nothing to confirm: no window opens, and the line says why (" + line + "; " + Join(left) + ")");
            asked = Operation(form, "ApplyTheme", true); line = status.Text; left = Left(form);
            check(asked == 0 && line == "No icons changed. " + ChangeTexts.UnreadBoth && left != null && left.Length == 3 && left.All(row => row.EndsWith(can, StringComparison.Ordinal)) && File.ReadAllBytes(manifest).SequenceEqual(cut) && File.ReadAllBytes(photo).SequenceEqual(themed),
                "An Apply says that the records can't be read and changes nothing (" + line + "; " + Join(left) + ")");
            File.Delete(sharedManifest);
            asked = Operation(form, "ApplyTheme", false, look);
            check(asked == 1 && words == "Apply Cardboard? | WordCraft gets its icon. You can put the original one back at any time. | " + ChangeTexts.UnreadOwn + " | Windows asks for permission, because all users share these shortcuts. | Show the apps" && why == unread,
                "An Apply that can still change the shared shortcuts says before it is confirmed that the others can't be changed (" + words + ")");
        });
    }
    // The shortcuts all users share. Disposable folders stand in for the shared Desktop and Start menu, and the fixture's
    // elevation probe for Windows' answer: nothing here is elevated or reaches a real shared shortcut.
    public static void SharedShortcuts(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        string links = Path.Combine(root, "everywhere-links"), shared = Path.Combine(root, "everywhere-shared"), state = Path.Combine(root, "everywhere-state"), sharedState = Path.Combine(root, "everywhere-shared-state");
        foreach (string folder in new[] { links, shared, state, sharedState }) Directory.CreateDirectory(folder);
        string photo = Path.Combine(links, "PhotoCraft.lnk"), film = Path.Combine(links, "FilmCraft.lnk"), word = Path.Combine(shared, "WordCraft.lnk"), sharedPhoto = Path.Combine(shared, "PhotoCraft.lnk");
        foreach (string link in new[] { photo, film, word }) File.Copy(Path.Combine(root, "PhotoCraft.lnk"), link);
        byte[] originalPhoto = File.ReadAllBytes(photo), originalFilm = File.ReadAllBytes(film), originalWord = File.ReadAllBytes(word);
        File.WriteAllText(Path.Combine(state, "tray-preferences.json"), json.Serialize(new Preferences { Theme = "Craft-Icons-Zach/Satin", IconSize = 48, Hotkey = new HotkeySettings { Enabled = false } }));
        FixtureConfig fixture = new FixtureConfig { ShortcutDirectory = new[] { links }, StateDirectory = state, SharedShortcutDirectory = new[] { shared }, SharedStateDirectory = sharedState, KeepOpenForAutomation = true };
        const string gets = " | {0} of your apps get its icons. You can put the original ones back at any time. | Also change the shortcuts all users share | Windows asks for permission. | Show the {0} apps", refused = "Without permission, the shared shortcuts stay as they are.";
        ReapplyTests.WithForm(source, fixture, form => {
            Func<int> asked = () => ReapplyTests.ExactEvents(state, "Elevation requested");
            Func<bool> ownThemed = () => !File.ReadAllBytes(photo).SequenceEqual(originalPhoto) && !File.ReadAllBytes(film).SequenceEqual(originalFilm), ownBack = () => File.ReadAllBytes(photo).SequenceEqual(originalPhoto) && File.ReadAllBytes(film).SequenceEqual(originalFilm);
            Label status = Status(form); string words = null, without = null, again = null, line = null; string[] rows = null, less = null, left = null; bool on = false, asks = false; string trouble = null;
            Action<IconChangeDialog> box = dialog => {
                CheckBox shares = Part<CheckBox>(dialog, "ChangeShared"); words = Words(dialog); on = shares.Checked && dialog.WithShared; asks = shares.AccessibleDescription == "Windows asks for permission." && shares.TabIndex < Part<Button>(dialog, "ChangeAccept").Parent.TabIndex;
                shares.Checked = false; without = Words(dialog); less = dialog.WithShared ? null : Opened(dialog); trouble = Trouble(dialog); shares.Checked = true; again = Words(dialog); rows = Listed(dialog);
            };
            // Given up, it asks Windows nothing and changes nothing.
            status.Text = "Something was done."; Operation(form, "ApplyTheme", false, dialog => on = dialog.WithShared);
            check(on && asked() == 0 && ownBack() && File.ReadAllBytes(word).SequenceEqual(originalWord) && !File.Exists(Path.Combine(state, "manifest.json")) && status.Text == "Something was done.", "Canceling an Apply that would change shared shortcuts too asks Windows nothing and changes nothing (" + status.Text + ")");
            // The box for the shared shortcuts is checked, and takes theirs out of the sentence, the link and the list. Left out,
            // Windows is asked nothing, and nobody is told of them afterwards.
            Operation(form, "ApplyTheme", true, dialog => { box(dialog); Part<CheckBox>(dialog, "ChangeShared").Checked = false; }); line = status.Text;
            check(words == "Apply Cardboard?" + String.Format(gets, 3) && on && asks && without == "Apply Cardboard?" + String.Format(gets, 2) && again == words.Substring(0, words.LastIndexOf(" | ", StringComparison.Ordinal)) && trouble == null &&
                less.SequenceEqual(new[] { "FilmCraft: Gets the pack's icon", "PhotoCraft: Gets the pack's icon", "WordCraft: Stays: all users share it" }) && rows.SequenceEqual(new[] { "FilmCraft: Gets the pack's icon", "PhotoCraft: Gets the pack's icon", "WordCraft: Gets the pack's icon" }),
                "Where both the user's own and shared shortcuts would change there is a box for the shared ones, which is checked and takes them out of everything the window says (" + words + " // " + without + " // " + Join(less) + " // " + Join(rows) + "; " + trouble + ")");
            check(ownThemed() && File.ReadAllBytes(word).SequenceEqual(originalWord) && asked() == 0 && line == "2 apps have Cardboard's icons." && Left(form) == null, "Without the shared shortcuts only the user's own change, Windows is asked nothing, and the line has nothing to add (" + line + ")");
            // Windows is answered with a no: the user's own shortcuts change, the shared one keeps its icon, and the line says so.
            int windows = Operation(form, "ApplyTheme", true); line = status.Text; left = Left(form);
            check(windows == 1 && ownThemed() && File.ReadAllBytes(word).SequenceEqual(originalWord) && asked() == 1 && line == "2 apps have Cardboard's icons. " + refused && left != null && left.SequenceEqual(new[] { "WordCraft: Stays: Windows got no permission" }),
                "Windows is asked once, after the user's own shortcuts have changed. A no leaves the shared ones as they were, opens no window, and is told in the line, whose Show lists them (" + line + "; " + Join(left) + ")");
            // Windows allows it: every app is reported done. The stand-in writes nothing to the shared one.
            fixture.ElevationProbe = "Allow";
            Operation(form, "ApplyTheme", true);
            check(status.Text == "3 apps have Cardboard's icons." && Left(form) == null && asked() == 2, "With permission the line counts the apps of both places together (" + status.Text + ")");
            // Shared records for Restore: a user-scope Apply into the stand-in folders, marked as the shared scope's.
            ReapplyTests.Apply(source, new FixtureConfig { ShortcutDirectory = new[] { shared }, StateDirectory = sharedState });
            string manifest = Path.Combine(sharedState, "manifest.json");
            var record = json.Deserialize<Dictionary<string, object>>(EncodingText(File.ReadAllBytes(manifest)));
            record["Scope"] = "AllUsers"; File.WriteAllText(manifest, json.Serialize(record));
            byte[] themedWord = File.ReadAllBytes(word);
            fixture.ElevationProbe = "Cancel"; byte[] ownRecords = File.ReadAllBytes(Path.Combine(state, "manifest.json")), sharedRecords = File.ReadAllBytes(manifest);
            Operation(form, "RestoreIcons", false);
            check(asked() == 2 && ownThemed() && File.ReadAllBytes(word).SequenceEqual(themedWord) && File.ReadAllBytes(Path.Combine(state, "manifest.json")).SequenceEqual(ownRecords) && File.ReadAllBytes(manifest).SequenceEqual(sharedRecords), "Canceling a Restore asks Windows nothing and preserves the shortcuts and the records of both places");
            Operation(form, "RestoreIcons", true, box); line = status.Text; left = Left(form);
            check(words == "Restore the original icons? | 3 apps get their own icons back. | Also change the shortcuts all users share | Windows asks for permission. | Show the 3 apps" && on && without.Contains(" | 2 apps get their own icons back. | ") && less.Last() == "WordCraft: Stays: all users share it",
                "Restore has the same box for the backups of shared shortcuts (" + words + " // " + without + ")");
            check(ownBack() && File.ReadAllBytes(word).SequenceEqual(themedWord) && asked() == 3 && line == "2 apps have their own icons back. " + refused && left != null && left.SequenceEqual(new[] { "WordCraft: Stays: Windows got no permission" }),
                "A no to Windows restores the user's own shortcuts and leaves the shared ones themed (" + line + "; " + Join(left) + ")");
            // Where Windows gives permission without a question, the window speaks of none.
            fixture.SilentElevation = true; string silent = null; ReapplyTests.Apply(source, new FixtureConfig { ShortcutDirectory = new[] { links }, StateDirectory = state });
            Operation(form, "RestoreIcons", false, dialog => silent = Words(dialog)); fixture.SilentElevation = null;
            check(silent == "Restore the original icons? | 3 apps get their own icons back. | Also change the shortcuts all users share | Show the 3 apps", "Where Windows doesn't ask before it gives permission, the window doesn't say that it does (" + silent + ")");
            fixture.SilentElevation = false; Operation(form, "RestoreIcons", true, dialog => Part<CheckBox>(dialog, "ChangeShared").Checked = false); fixture.SilentElevation = null;
            // Only shared backups are left: no box, and a no changes nothing. It is an answer here too, and no error.
            Operation(form, "RestoreIcons", true, dialog => { words = Words(dialog); on = dialog.WithShared; }); line = status.Text; left = Left(form);
            check(words == "Restore the original icons? | WordCraft gets its own icon back. | Windows asks for permission, because all users share these shortcuts." && on && asked() == 4 && line == "No icons changed. " + refused && left != null && left.Length == 1 && File.ReadAllBytes(word).SequenceEqual(themedWord),
                "With only shared shortcuts to change there is no box, the window says that Windows asks and why, and a no is told in the line alone (" + words + "; " + line + "; " + Join(left) + ")");
            fixture.ElevationProbe = "Allow";
            Operation(form, "RestoreIcons", true);
            check(status.Text == "WordCraft has its own icon back." && asked() == 5, "With permission the shared shortcuts alone are restored (" + status.Text + ")");
            // One app in both places is one app, and what stays of it is counted by its shortcuts.
            Directory.Delete(sharedState, true); Directory.CreateDirectory(sharedState); File.Delete(word); File.Copy(film, sharedPhoto);
            fixture.ElevationProbe = "Cancel";
            Operation(form, "ApplyTheme", true, box); line = status.Text; left = Left(form);
            check(words == "Apply Cardboard?" + String.Format(gets, 2) && without == words && less.SequenceEqual(new[] { "FilmCraft: Gets the pack's icon", "PhotoCraft: Gets the pack's icon, but 1 shortcut stays" }) && line == "2 apps have Cardboard's icons. " + refused &&
                left.SequenceEqual(new[] { "PhotoCraft: 1 shortcut stays: Windows got no permission" }), "An app with a shortcut in both places is one app in the count and one row in the list (" + words + "; " + Join(less) + "; " + line + "; " + Join(left) + ")");
            // Nothing is shared at all, as where ArtCraft's apps are installed for this account only.
            File.Delete(sharedPhoto); int before = asked(); int inPlace = Operation(form, "ApplyTheme", true); line = status.Text;
            check(inPlace == 0 && line == "2 apps have Cardboard's icons." && Left(form) == null && ownThemed() && asked() == before, "Once the one shared shortcut without the icon is gone, every app has it already: no window opens (" + inPlace + ", " + line + ")");
            Operation(form, "RestoreIcons", true);
            Operation(form, "ApplyTheme", true, dialog => words = Words(dialog)); bool applied = words == "Apply Cardboard? | 2 of your apps get its icons. You can put the original ones back at any time. | Show the 2 apps" && status.Text == "2 apps have Cardboard's icons." && ownThemed();
            Operation(form, "RestoreIcons", true, dialog => words = Words(dialog));
            check(applied && words == "Restore the original icons? | 2 apps get their own icons back. | Show the 2 apps" && status.Text == "2 apps have their own icons back." && ownBack() && asked() == before,
                "Where nothing is shared there is no word of it, and Windows is asked nothing (" + words + "; " + status.Text + ")");

            // The user's own shortcuts got other icons by hand, so that a Restore can change only the shared one. With a no to
            // Windows nothing has changed, also not that the pack is in use and new apps get its icons.
            string own = Path.Combine(state, "manifest.json"), imageres = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "imageres.dll");
            Func<string> worn = () => (string)((Dictionary<string, object>)json.Deserialize<Dictionary<string, object>>(EncodingText(File.ReadAllBytes(own)))["LastApply"])["Theme"] + "/" + json.Deserialize<Preferences>(File.ReadAllText(Path.Combine(state, "tray-preferences.json"))).AppliedTheme;
            Action<string> dress = link => {
                File.WriteAllBytes(link, originalWord); ReapplyTests.Apply(source, new FixtureConfig { ShortcutDirectory = new[] { shared }, StateDirectory = sharedState });
                var records = json.Deserialize<Dictionary<string, object>>(EncodingText(File.ReadAllBytes(manifest))); records["Scope"] = "AllUsers"; File.WriteAllText(manifest, json.Serialize(records));
            };
            const string pack = "Craft-Icons-Zach/Cardboard"; fixture.ElevationProbe = "Cancel";
            Operation(form, "ApplyTheme", true); dress(word);
            foreach (string link in new[] { photo, film }) { BetterIcon.Windows.ShellLink.SetIcon(link, imageres); File.SetLastWriteTimeUtc(link, DateTime.UtcNow.AddMinutes(-1)); }
            string before2 = worn(); byte[] ownBefore = File.ReadAllBytes(own); Operation(form, "RestoreIcons", true, dialog => words = Words(dialog)); line = status.Text;
            check(words.StartsWith("Restore the original icons? | WordCraft gets its own icon back. | Windows asks for permission", StringComparison.Ordinal) && line == "No icons changed. " + refused && before2 == pack + "/" + pack && worn() == before2 && File.ReadAllBytes(own).SequenceEqual(ownBefore),
                "A Restore that only changes shared shortcuts and gets no permission changes nothing at all, and the pack stays in use (" + words + "; " + line + "; " + worn() + ")");
            fixture.ElevationProbe = "Allow"; Operation(form, "RestoreIcons", true); line = status.Text;
            check(line == "WordCraft has its own icon back. 2 apps were left as they are." && worn() == "/" + ThemeEntry.DefaultThemeId, "With permission the original icons are in use from then on, also for the user's own shortcuts (" + line + "; " + worn() + ")");
            // Another program holds the user's own shortcuts, so that none of them comes back: alone, and then beside the shared one, which does.
            File.WriteAllBytes(photo, originalPhoto); File.WriteAllBytes(film, originalFilm); File.Delete(own); Reread(form); Operation(form, "ApplyTheme", true);
            Func<bool, string> hold = shares => {
                FileStream[] held = new[] { photo, film }.Select(link => new FileStream(link, FileMode.Open, FileAccess.Read, FileShare.Read)).ToArray();
                try { Operation(form, "RestoreIcons", true, dialog => Part<CheckBox>(dialog, "ChangeShared").Checked = shares); return worn() + " " + status.Text; } finally { foreach (FileStream one in held) one.Dispose(); }
            };
            string alone = hold(false), beside = hold(true);
            check(alone == pack + "/" + pack + " No icons changed. 2 apps were left as they are." && beside == "/" + ThemeEntry.DefaultThemeId + " WordCraft has its own icon back. 2 apps were left as they are.", "A Restore that brings no icon back leaves the pack in use, in the records as in the settings, and one that brings some back puts the original icons in use in both (" + alone + " / " + beside + ")");
            // A shared shortcut that is gone while its app gets its own icon back, as during an update, keeps its own when it is there again.
            File.WriteAllBytes(photo, originalPhoto); File.WriteAllBytes(film, originalFilm); File.Delete(own); Directory.Delete(sharedState, true); Directory.CreateDirectory(sharedState); File.Delete(word); Reread(form);
            Operation(form, "ApplyTheme", true); dress(sharedPhoto); File.Delete(sharedPhoto); int askedBefore = asked();
            Operation(form, "RestoreIcons", true, dialog => words = Words(dialog), "PhotoCraft"); string[] kept = json.Deserialize<Preferences>(File.ReadAllText(Path.Combine(state, "tray-preferences.json"))).DefaultShortcuts;
            check(words == "Restore PhotoCraft's icon? | PhotoCraft gets its own icon back." && status.Text == "PhotoCraft has its own icon back." && asked() == askedBefore && kept.Contains(photo, StringComparer.OrdinalIgnoreCase) && kept.Contains(sharedPhoto, StringComparer.OrdinalIgnoreCase),
                "Restoring one app is remembered for its shared shortcut too when that one is not there just now (" + words + "; " + status.Text + "; " + String.Join(", ", kept.Select(Path.GetDirectoryName).Select(Path.GetFileName)) + ")");
            // Only shared shortcuts are left, and they have the pack's icon already. Another pack was applied since.
            File.Delete(photo); File.Delete(film); File.Delete(own); Directory.Delete(sharedState, true); Directory.CreateDirectory(sharedState); dress(word); Reread(form);
            ((Preferences)ReapplyTests.Field(form, "preferences")).AppliedTheme = ThemeEntry.DefaultThemeId; ReapplyTests.Call(form, "SavePreferences"); askedBefore = asked(); int none = Operation(form, "ApplyTheme", true);
            string used = json.Deserialize<Preferences>(File.ReadAllText(Path.Combine(state, "tray-preferences.json"))).AppliedTheme;
            check(none == 0 && status.Text == "WordCraft has Cardboard's icon." && asked() == askedBefore && used == pack && !File.Exists(own), "Where only shared shortcuts have the pack's icon already it is in use again without a window, and Windows is asked nothing (" + none + ", " + status.Text + ", " + used + ")");
        });
    }

    // The windows whose words a screen reader was told of (EVENT_OBJECT_LIVEREGIONCHANGED) while this listens.
    public sealed class Told : IDisposable
    {
        delegate void Heard(IntPtr hook, uint what, IntPtr window, int part, int child, uint thread, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, Heard heard, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        readonly Heard heard; readonly IntPtr hook; readonly List<IntPtr> windows = new List<IntPtr>();
        public Told()
        {
            heard = (from, what, window, part, child, thread, time) => windows.Add(window);
            using (Process own = Process.GetCurrentProcess()) hook = SetWinEventHook(0x8019, 0x8019, IntPtr.Zero, heard, (uint)own.Id, 0, 0);
        }
        // How often it was told of this line while something was done.
        public int Times(Control line, Action act) { ReapplyTests.Pump(0.1); windows.Clear(); act(); ReapplyTests.Pump(0.3); return windows.Count(window => window == line.Handle); }
        public void Dispose() { UnhookWinEvent(hook); }
        // What Windows' UI Automation, which Narrator uses, knows of the line: its name, and whether its words are live (LiveSetting, 1 for polite).
        [ComImport, Guid("FF48DBA4-60EF-4201-AA87-54103EEF594E")] class Automation { }
        [ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IAutomation { void a(); void b(); void c(); IElement ElementFromHandle(IntPtr window); }
        [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IElement { void a(); void b(); void c(); void d(); void e(); void f(); void g(); [return: MarshalAs(UnmanagedType.Struct)] object GetCurrentPropertyValue(int id); }
        public static string Knows(Control line)
        {
            IntPtr window = line.Handle; Task<string> asked = Task.Run(() => { IElement one = ((IAutomation)new Automation()).ElementFromHandle(window); return one.GetCurrentPropertyValue(30005) + " (" + one.GetCurrentPropertyValue(30135) + ")"; });
            LoadingTests.Wait(asked); return asked.Result;
        }
    }

    // The way back to the original icons while a pack is in use, however its icons went, and shortcuts that change on the way.
    public static void Originals(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        string links = Path.Combine(root, "originals-links"), state = Path.Combine(root, "originals-state"), programs = Path.Combine(root, "originals-apps"), imageres = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "imageres.dll");
        foreach (string folder in new[] { links, state, programs }) Directory.CreateDirectory(folder);
        string photo = Path.Combine(links, "PhotoCraft.lnk"), film = Path.Combine(links, "FilmCraft.lnk"), vector = Path.Combine(links, "VectorCraft.lnk"), program = Path.Combine(programs, "vectorcraft.exe"), manifest = Path.Combine(state, "manifest.json"), preferences = Path.Combine(state, "tray-preferences.json");
        const string pack = "Craft-Icons-Zach/Cardboard"; byte[] original = File.ReadAllBytes(Path.Combine(root, "PhotoCraft.lnk"));
        File.WriteAllBytes(photo, original); File.WriteAllBytes(film, original);
        File.WriteAllText(preferences, json.Serialize(new Preferences { Theme = "Craft-Icons-Zach/Satin", AppliedTheme = "", IconSize = 48, Hotkey = new HotkeySettings { Enabled = false } }));
        ReapplyTests.WithForm(source, new FixtureConfig { ShortcutDirectory = new[] { links }, StateDirectory = state, KeepOpenForAutomation = true }, form => {
            Label status = Status(form); ComboBox themes = (ComboBox)ReapplyTests.Field(form, "themes"); Button button = (Button)ReapplyTests.Field(form, "apply"); TabControl pages = (TabControl)ReapplyTests.Field(form, "pages"); string words = null; string[] rows = null;
            Action<string> choose = id => { ReapplyTests.Call(form, "ReloadLibrary", id); LoadingTests.Wait(form); };
            Action<string> custom = link => { BetterIcon.Windows.ShellLink.SetIcon(link, imageres); File.SetLastWriteTimeUtc(link, DateTime.UtcNow.AddMinutes(-1)); };
            // Whether the pack's menu offers the way back, and whether the first entry of the list has its button.
            Func<string> offers = () => {
                form.ShowManager(); pages.SelectedIndex = 1; choose(pack); bool menu = FileTypeTests.MenuItem(form, false, "Restore app defaults...") != null;
                choose(ThemeEntry.DefaultThemeId); Application.DoEvents(); return (menu ? "menu" : "no menu") + ", " + (button.Visible ? button.Text : "no button");
            };
            // The pack in use, as the settings have it and as the records do.
            Func<string> worn = () => {
                Dictionary<string, object> last = (Dictionary<string, object>)json.Deserialize<Dictionary<string, object>>(EncodingText(File.ReadAllBytes(manifest)))["LastApply"];
                return json.Deserialize<Preferences>(File.ReadAllText(preferences)).AppliedTheme + "/" + last["Theme"];
            };
            const string both = "menu, Restore ArtCraft defaults...", neither = "no menu, no button", none = ThemeEntry.DefaultThemeId + "/";
            Func<string> back = () => { int windows = Operation(form, "ApplyTheme", true); return windows + ": " + status.Text; };
            List<string> said = new List<string> { offers() }; choose(pack); Operation(form, "ApplyTheme", true); said.Add(offers());
            // One app after the other: nothing is left to put back, and still the pack is the one that new apps get their icons from.
            foreach (string app in new[] { "PhotoCraft", "FilmCraft" }) Operation(form, "RestoreIcons", true, null, app);
            bool restored = new[] { photo, film }.All(link => File.ReadAllBytes(link).SequenceEqual(original)); said.Add(offers()); said.Add(worn()); string end = back(); said.Add(offers());
            check(restored && said.SequenceEqual(new[] { neither, both, both, pack + "/" + pack, neither }) && end == "0: The original icons are in use." && json.Deserialize<Preferences>(File.ReadAllText(preferences)).AppliedTheme == ThemeEntry.DefaultThemeId,
                "The original icons can be chosen as long as a pack is in use, also after every app got its own icon back one at a time. It opens no window, and the line says that they are in use (" + String.Join("; ", said) + "; " + end + ")");
            // The apps are gone: their records are all there is.
            choose(pack); Operation(form, "ApplyTheme", true); File.Delete(photo); File.Delete(film); Reread(form); string gone = offers() + "; " + back() + "; " + worn() + "; " + offers();
            check(gone == both + "; 0: The original icons are in use.; " + none + "; " + neither, "So they can once all of the pack's apps are gone, and the records note it for apps that come back (" + gone + ")");
            // Icons that somebody changed since stay, and are no reason to offer it again.
            File.WriteAllBytes(photo, original); File.WriteAllBytes(film, original); File.Delete(manifest); Reread(form); choose(pack); Operation(form, "ApplyTheme", true); custom(film); Reread(form);
            string part = offers() + "; " + back() + "; " + Join(Left(form)) + "; " + offers(); choose(pack); Operation(form, "ApplyTheme", true); custom(photo); Reread(form); string all = offers() + "; " + back() + "; " + (Left(form) ?? new string[0]).Length + "; " + worn() + "; " + offers();
            check(part == both + "; 1: PhotoCraft has its own icon back. 1 app was left as it is.; FilmCraft: Stays: changed outside BetterIcon; " + neither && all == both + "; 0: The original icons are in use. 2 apps were left as they are.; 2; " + none + "; " + neither,
                "An icon that was changed outside BetterIcon stays and is told, and the button does not wait for it for ever (" + part + " // " + all + ")");

            // A shortcut that is left over from an app that is gone is none of the user's apps, with an icon of BetterIcon's or without.
            File.WriteAllBytes(photo, original); File.WriteAllBytes(film, original); File.Delete(manifest); File.Copy(Path.Combine(root, "LaunchProbe.exe"), program); ReapplyTests.WriteShortcut(vector, program, "", null, null); byte[] own = File.ReadAllBytes(vector);
            choose(pack); Reread(form); int three = 0; Operation(form, "ApplyTheme", true, dialog => three = Opened(dialog).Length); string first = status.Text; bool themed = !File.ReadAllBytes(vector).SequenceEqual(own);
            File.Delete(program); Reread(form); Operation(form, "RestoreIcons", true, dialog => { words = Words(dialog); rows = Opened(dialog); }); string line = status.Text;
            check(three == 3 && first == "3 apps have Cardboard's icons." && themed && words == "Restore the original icons? | 2 apps get their own icons back. | Show the 2 apps" && rows.Length == 2 && line == "2 apps have their own icons back." && File.ReadAllBytes(vector).SequenceEqual(own),
                "A Restore does not count a shortcut whose program is gone, and puts its icon back all the same (" + three + ", " + first + "; " + words + "; " + line + ")");
            Operation(form, "ApplyTheme", true, dialog => { words = Words(dialog); rows = Opened(dialog); }); line = status.Text;
            check(words == "Apply Cardboard? | 2 of your apps get its icons. You can put the original ones back at any time. | Show the 2 apps" && rows.Length == 2 && line == "2 apps have Cardboard's icons." && File.ReadAllBytes(vector).SequenceEqual(own) && SavedDataTests.Details(form) == "Icons for all 2 of your apps",
                "An Apply counts the apps that the line under the list and the Launcher count (" + words + "; " + line + "; " + SavedDataTests.Details(form) + ")");
            File.Delete(vector); Reread(form);

            // Another program holds a shortcut only while the window is being prepared.
            FileStream held = new FileStream(film, FileMode.Open, FileAccess.Read, FileShare.None);
            try { Operation(form, "RestoreIcons", true, dialog => { rows = Opened(dialog); held.Dispose(); }); } finally { held.Dispose(); }
            check(rows.SequenceEqual(new[] { "PhotoCraft: Gets its own icon back", "FilmCraft: Stays: being updated right now" }) && File.ReadAllBytes(film).SequenceEqual(original) && status.Text == "2 apps have their own icons back." && Left(form) == null,
                "The line afterwards goes by what became of each shortcut, also of one that was to stay (" + Join(rows) + "; " + status.Text + "; " + Join(Left(form)) + ")");

            // Something changes while the window is open: nothing is written, and the line alone says so and which button or menu item to choose.
            Func<string, Action, string, string> meanwhile = (action, change, app) => { int windows = Operation(form, action, true, dialog => change(), app); return windows + ": " + status.Text; };
            const string changed = "1: Your apps changed while this window was open. No icons changed. Choose ";
            string hand = meanwhile("ApplyTheme", () => custom(film), null); bool untouched = File.ReadAllBytes(photo).SequenceEqual(original); File.WriteAllBytes(film, original);
            string added = meanwhile("ApplyTheme", () => File.WriteAllBytes(Path.Combine(links, "FigCraft.lnk"), original), null); File.Delete(Path.Combine(links, "FigCraft.lnk")); untouched &= File.ReadAllBytes(photo).SequenceEqual(original) && File.ReadAllBytes(film).SequenceEqual(original);
            Operation(form, "ApplyTheme", true); byte[] applied = File.ReadAllBytes(photo); Action touch = () => File.AppendAllText(manifest, " "); string[] undone = { meanwhile("RestoreIcons", touch, null), meanwhile("RestoreIcons", touch, "PhotoCraft"), null };
            choose(ThemeEntry.DefaultThemeId); undone[2] = meanwhile("ApplyTheme", touch, null); choose(pack); untouched &= File.ReadAllBytes(photo).SequenceEqual(applied);
            check(untouched && hand == changed + "Apply icons again." && added == hand && undone.SequenceEqual(new[] { "Restore app defaults", "Restore ArtCraft default", "Restore ArtCraft defaults" }.Select(chosen => changed + chosen + " again.")), "When the shortcuts or the records change while the window is open, no icon changes, and the line alone says so and what to choose again (" + hand + " | " + added + " | " + String.Join(" | ", undone) + ")");

            // The pack's name stands in the line as it is, the line's words are its name for assistive technology, and a screen reader is told.
            string art = Path.Combine(root, "originals.png"); using (Bitmap image = new Bitmap(64, 64)) image.Save(art, System.Drawing.Imaging.ImageFormat.Png);
            choose(((PackLibrary)ReapplyTests.Field(form, "library")).Save("Black & White", new Dictionary<string, string> { { "PhotoCraft", art } }, null).Id);
            Label foot = (Label)ReapplyTests.Field(form, "launcherSaid"), repeated = (Label)ReapplyTests.Field(form, "appSettingsStatus"); Label[] lines = { status, (Label)ReapplyTests.Field(form, "packDetails"), (Label)ReapplyTests.Field(form, "filePackDetails") };
            using (Told told = new Told()) {
                int result = told.Times(status, () => Operation(form, "ApplyTheme", true)); string named = String.Join(" | ", lines.Select(Told.Knows));
                Func<Label, string> drawn = label => { using (Bitmap image = new Bitmap(label.Width, label.Height)) { label.DrawToBitmap(image, new Rectangle(Point.Empty, label.Size)); using (MemoryStream file = new MemoryStream()) { image.Save(file, System.Drawing.Imaging.ImageFormat.Png); return Convert.ToBase64String(file.ToArray()); } } };
                string shown = drawn(status); status.UseMnemonic = false; bool whole = shown == drawn(status);
                // The question before a pack is removed names it too.
                Answer(form, () => { AppAppearance.Choose(form, "Remove Black & White?", "Black & White is in use.", (AppearancePalette)ReapplyTests.Field(form, "appearancePalette"), new[] { "Remove from list" }, null); return null; }, window => { whole &= !Children(window).OfType<Label>().Single().UseMnemonic; window.DialogResult = DialogResult.Cancel; });
                // Windows leaves an & out of the name it gives a label.
                check(status.Text == "PhotoCraft has Black & White's icon." && whole && named == String.Join(" | ", lines.Select(label => label.Text.Replace("&", "") + (label == status ? " (1)" : " (0)"))) && lines.All(label => label.Text.Length > 0), "A pack's name is drawn whole in the line and in a question, & and all, and the words of the page's lines are what assistive technology reads (" + named + ")");
                const string done = "Something was done."; SettingsPage.Open(form); int there = told.Times(repeated, () => status.Text = done); string onPage = Told.Knows(repeated); SettingsPage.Close(form);
                pages.SelectedIndex = 0; int below = told.Times(foot, () => ReapplyTests.Call(form, "TellLauncher", done, null)); string atFoot = Told.Knows(foot); bool shows = foot.Visible; ReapplyTests.Call(form, "ForgetResult", true);
                check(result > 0 && there > 0 && below > 0 && onPage == done + " (1)" && atFoot == onPage && shows && !foot.Visible, "A screen reader is told of what is written to the status line, to the one of the Settings page and to the Launcher's foot, as words to say by themselves (" + String.Join(", ", result, there, below, onPage, atFoot) + ")");
            }
        });
    }

    // A worker in front of BetterIcon's own notes what each one is started for, and that it has ended. It refuses a change once when it is told to.
    static readonly string[] Noting = {
        "param([string]$RequestPath, [string]$ResponsePath, [switch]$Wait)",
        "$note = { param($line) for ($i = 0; $i -lt 100; $i++) { try { [IO.File]::AppendAllText((Join-Path $PSScriptRoot 'started.txt'), $line + \"`n\"); break } catch { Start-Sleep -Milliseconds 20 } } }",
        "$request = [IO.File]::ReadAllText($RequestPath) | ConvertFrom-Json; & $note ($request.Action + $(if ($Wait) { ' ahead' }))",
        "$refuse = Join-Path $PSScriptRoot 'refuse'",
        "if ($request.Action -eq 'Apply' -and [IO.File]::Exists($refuse)) { [IO.File]::Delete($refuse); [IO.File]::WriteAllText($ResponsePath, '{\"Success\":false,\"Error\":\"Your apps changed while this window was open. No icons changed. Choose Apply icons again.\"}'); & $note 'ended'; exit 1 }",
        "& '{0}' @PSBoundParameters; $code = $LASTEXITCODE",
        "& $note 'ended'; exit $code"
    };
    // Makes such a worker in a folder, which then stands for BetterIcon's own. The window reads the pack list there by itself.
    public static void Stand(string folder, string source)
    {
        Directory.CreateDirectory(folder); Lists(folder, source);
        File.WriteAllText(Path.Combine(folder, "BetterIcon.TrayWorker.ps1"), String.Join("\r\n", Noting).Replace("{0}", Path.Combine(source, "BetterIcon.TrayWorker.ps1").Replace("'", "''")));
    }
    public static void Lists(string folder, string source)
    {
        foreach (string file in new[] { BetterIcon.Windows.PackStore.InstalledList(source), Path.Combine(source, "PreviewArtworkRevision.txt") }) File.Copy(file, Path.Combine(folder, Path.GetFileName(file)), true);
    }
    // What workers were started for since the last look, once all of them have ended.
    public static string Started(string folder)
    {
        string notes = Path.Combine(folder, "started.txt");
        Func<string[]> all = () => { try { return File.Exists(notes) ? File.ReadAllLines(notes) : new string[0]; } catch (IOException) { return new[] { "?" }; } };
        bool ended = ReapplyTests.WaitFor(() => { string[] now = all(); return now.Count(line => line == "ended") * 2 == now.Length; }, 60);
        string said = String.Join(", ", all().Where(line => line != "ended")); File.Delete(notes);
        return ended ? said : said + " (still running)";
    }
    // What BetterIcon starts a worker for around an Apply and a Restore: never for the question, and for the change while the question is open.
    public static void Workers(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        const string worn = "Craft-Icons-RepairFixture/Worn";
        string built = Path.Combine(root, "repair-packs-state"), stand = Path.Combine(root, "workers-stand"), links = Path.Combine(root, "workers-links"), state = Path.Combine(root, "workers-state"), notes = Path.Combine(stand, "started.txt");
        if (!Directory.Exists(built)) { Console.WriteLine("SKIP What a worker is started for (Test-TrayUI.ps1 made no published pack fixtures)"); return; }
        Directory.CreateDirectory(links); SavedDataTests.CopyFolder(built, state); Stand(stand, source);
        string photo = Path.Combine(links, "PhotoCraft.lnk"), manifest = Path.Combine(state, "manifest.json"); File.Copy(Path.Combine(root, "PhotoCraft.lnk"), photo); byte[] original = File.ReadAllBytes(photo);
        File.WriteAllText(Path.Combine(state, "tray-preferences.json"), json.Serialize(new Preferences { Theme = worn, AppliedTheme = "", IconSize = 48, Hotkey = new HotkeySettings { Enabled = false } }));
        ReapplyTests.WithForm(stand, new FixtureConfig { ShortcutDirectory = new[] { links }, StateDirectory = state, KeepOpenForAutomation = true }, form => {
            Label status = Status(form); Func<string> started = () => Started(stand);
            started(); string open = null; List<string> did = new List<string>();
            // The worker is there while the window asks, and has done nothing.
            Action<IconChangeDialog> look = dialog => { ReapplyTests.WaitFor(() => File.Exists(notes), 20); open = (File.Exists(notes) ? File.ReadAllText(notes).Trim() : "nothing") + (File.ReadAllBytes(photo).SequenceEqual(original) && !File.Exists(manifest) ? "" : ", and changed something"); };
            int asked = Operation(form, "ApplyTheme", false, look); did.Add(open); did.Add(started()); bool untouched = File.ReadAllBytes(photo).SequenceEqual(original) && !File.Exists(manifest);
            check(asked == 1 && did.SequenceEqual(new[] { "Apply ahead", "Apply ahead" }) && untouched, "The question before an Apply needs no worker. The one for the change gets ready while it is open, and ends without a trace after a no (" + String.Join("; ", did) + ", " + untouched + ")");
            did.Clear(); Operation(form, "ApplyTheme", true); did.Add(started()); did.Add(status.Text); bool themed = !File.ReadAllBytes(photo).SequenceEqual(original);
            Operation(form, "RestoreIcons", true); did.Add(started()); did.Add(status.Text);
            check(themed && did.SequenceEqual(new[] { "Apply ahead", "PhotoCraft has Worn's icon.", "Restore ahead", "PhotoCraft has its own icon back." }) && File.ReadAllBytes(photo).SequenceEqual(original), "An Apply and a Restore start one worker each, and the apps are read again without another (" + String.Join("; ", did) + ")");
            // Both read by the same rules. If a worker refuses all the same, the next question goes by what the worker says, once.
            did.Clear(); File.WriteAllText(Path.Combine(stand, "refuse"), ""); string told = null;
            Answer(form, () => (Task)typeof(LauncherForm).GetMethod("ApplyTheme", Instance).Invoke(form, null), window => { if (window is IconChangeDialog) Part<Button>(window, "ChangeAccept").PerformClick(); else { told = String.Join(" ", Children(window).OfType<Label>().Select(label => label.Text)); window.DialogResult = DialogResult.OK; } });
            did.Add(started()); Operation(form, "ApplyTheme", true); did.Add(started()); did.Add(status.Text); Operation(form, "RestoreIcons", true); did.Add(started());
            check(told != null && told.StartsWith("Your apps changed", StringComparison.Ordinal) && did.SequenceEqual(new[] { "Apply ahead", "Preview, Apply ahead", "PhotoCraft has Worn's icon.", "Restore ahead" }), "After a worker refused a change, the next question is asked from a worker, once, and the change then goes through (" + told + "; " + String.Join("; ", did) + ")");
            // A pack that is no longer whole on this PC is refused before anything is asked.
            ThemeEntry pack = (ThemeEntry)typeof(LauncherForm).GetProperty("SelectedTheme", Instance).GetValue(form, null); string mark = Path.Combine(pack.Folder, ".complete"), art = pack.Icons[0].Path; did.Clear();
            foreach (string file in new[] { mark, art }) {
                File.Move(file, file + ".aside"); told = null;
                int windows = Answer(form, () => (Task)typeof(LauncherForm).GetMethod("ApplyTheme", Instance).Invoke(form, null), window => { told = window is IconChangeDialog ? "asked" : String.Join(" ", Children(window).OfType<Label>().Select(label => label.Text)); window.DialogResult = DialogResult.Cancel; });
                did.Add(windows + ": " + (told ?? status.Text)); did.Add(started()); File.Move(file + ".aside", file);
            }
            const string gone = "1: This pack has not been downloaded yet. Select it in BetterIcon first.";
            check(did.SequenceEqual(new[] { gone, "Preview", gone, "Preview" }), "With a file of the pack gone from this PC, or its mark of a whole download, the person hears that before the question (" + String.Join("; ", did) + ")");
            // An icon for one app: its worker gets ready while the picture is chosen, and gets the pack with the picture then.
            string picture = Path.Combine(root, "workers.png"); using (Bitmap image = new Bitmap(64, 64)) { using (Graphics canvas = Graphics.FromImage(image)) canvas.Clear(Color.Lime); image.Save(picture, System.Drawing.Imaging.ImageFormat.Png); }
            AppEntry entry = ((Catalog)ReapplyTests.Field(form, "catalog")).Apps.Single(); FieldInfo worker = typeof(LauncherForm).GetField("iconWorker", Instance); did.Clear();
            using (ReadyWorker ready = (ReadyWorker)ReapplyTests.Call(form, "ReadyFor", "PhotoCraft")) {
                worker.SetValue(form, ready); ReapplyTests.WaitFor(() => File.Exists(notes), 20); did.Add(File.ReadAllText(notes).Trim());
                Task change = (Task)ReapplyTests.Call(form, "ChangeAppIconAndApply", entry, picture, true); ReapplyTests.WaitFor(() => change.IsCompleted && !QueueTests.Waits(form), 60);
            }
            did.Add(started()); did.Add(status.Text); string icon = BetterIcon.Windows.ShellLink.Read(photo).IconPath; int green; using (Icon file = new Icon(icon, 32, 32)) using (Bitmap image = file.ToBitmap()) green = image.GetPixel(16, 16).ToArgb();
            check(did.SequenceEqual(new[] { "Apply ahead", "Apply ahead", "PhotoCraft now has the icon you chose." }) && green == Color.Lime.ToArgb(), "An icon chosen for one app is put on by the worker that got ready meanwhile, with the chosen picture (" + String.Join("; ", did) + ", " + green.ToString("x") + ")");
            // While an image is chosen for one app another one's change can take the worker, also its own icon that comes back.
            did.Clear(); worker.SetValue(form, ReapplyTests.Call(form, "ReadyFor", "PhotoCraft")); ReapplyTests.WaitFor(() => File.Exists(notes), 20);
            Task back = (Task)ReapplyTests.Call(form, "ChangeTile", entry, null); ReapplyTests.WaitFor(() => back.IsCompleted && !QueueTests.Waits(form), 60); did.Add(started()); did.Add(status.Text);
            check(did.SequenceEqual(new[] { "Apply ahead", "PhotoCraft has its own icon back." }) && worker.GetValue(form) == null && File.ReadAllBytes(photo).SequenceEqual(original), "The worker that got ready for an icon puts an app's own one back as well (" + String.Join("; ", did) + ")");
        });
    }
    // Another program that has files for itself: until somebody has tried to read one of them, or as long as this is there (stays).
    internal sealed class Holder : IDisposable
    {
        readonly FileStream[] held; readonly EventHandler<System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs> seen; int refused;
        // How often reading one was refused.
        public int Refused { get { return refused; } }
        public Holder(bool stays, params string[] files)
        {
            held = files.Select(file => new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)).ToArray();
            seen = (sender, e) => { if (e.Exception.HResult == unchecked((int)0x80070020) && Interlocked.Increment(ref refused) == 1 && !stays) LetGo(); };
            AppDomain.CurrentDomain.FirstChanceException += seen;
        }
        void LetGo() { foreach (FileStream one in held) one.Dispose(); }
        public void Dispose() { AppDomain.CurrentDomain.FirstChanceException -= seen; LetGo(); }
    }
    // A virus scanner or a backup can have a shortcut for itself for a moment. It is waited for, and many together no longer than one.
    public static void Held(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        string links = Path.Combine(root, "held-links"), state = Path.Combine(root, "held-state"); string[] apps = { "PhotoCraft", "VectorCraft", "FilmCraft", "SoundCraft", "GridCraft", "DeckCraft", "WordCraft", "MailCraft", "NoteCraft", "PdfCraft", "FigCraft", "LoopCraft" };
        foreach (string folder in new[] { links, state }) Directory.CreateDirectory(folder); string[] files = apps.Select(app => Path.Combine(links, app + ".lnk")).ToArray(); foreach (string file in files) File.Copy(Path.Combine(root, "PhotoCraft.lnk"), file);
        File.WriteAllText(Path.Combine(state, "tray-preferences.json"), json.Serialize(new Preferences { Theme = "Craft-Icons-Zach/Cardboard", IconSize = 48, Hotkey = new HotkeySettings { Enabled = false } }));
        FixtureConfig fixture = new FixtureConfig { ShortcutDirectory = new[] { links }, StateDirectory = state, KeepOpenForAutomation = true };
        ReapplyTests.WithForm(source, fixture, form => {
            string asked = null, held; int tries;
            using (Holder other = new Holder(false, files[1])) { Operation(form, "ApplyTheme", true, dialog => asked = Words(dialog)); held = other.Refused + " times"; }
            check(asked != null && asked.Contains("12 of your apps get its icons") && Status(form).Text == "12 apps have Cardboard's icons.", "A shortcut that another program holds as the window before an Apply is prepared is waited for: it is in the question, and gets its icon after a yes (" + asked + "; " + Status(form).Text + "; held " + held + ")");
            // Four are read at a time and tried some eleven times each. The others are tried once then, and not eleven times as well.
            using (Holder other = new Holder(true, files)) { AppEntry[] none = new WorkerClient(source, fixture).Apps().Result; tries = other.Refused; held = none.Length + " apps"; }
            check(tries > 12 && tries < 80, "Shortcuts that stay held are waited for together, not one after the other (" + tries + " tries for " + files.Length + " shortcuts, " + held + ")");
        });
    }
    // The window reads the shortcuts by itself, and the worker again before it changes them. Both have to say the same of every kind of shortcut.
    public static void OneReader(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        string at = Path.Combine(root, "one-reader"), state = Path.Combine(at, "state"), shared = Path.Combine(at, "shared state"), shell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "shell32.dll"), art = Path.Combine(root, "one-reader.png");
        string[] apps = { "PhotoCraft", "FilmCraft", "VectorCraft", "LightCraft", "WordCraft", "DeckCraft", "GridCraft", "MailCraft", "FigCraft", "SoundCraft", "PdfCraft" };
        string[] folders = { Path.Combine(at, "links"), Path.Combine(at, "shared links") }; Func<string, string> program = app => Path.Combine(at, "apps", app + ".exe");
        using (Bitmap image = new Bitmap(64, 64)) image.Save(art, System.Drawing.Imaging.ImageFormat.Png);
        foreach (string folder in folders.Concat(new[] { state, shared, Path.Combine(at, "apps") })) Directory.CreateDirectory(folder);
        foreach (string app in apps) { File.Copy(Path.Combine(root, "LaunchProbe.exe"), program(app)); foreach (string folder in folders) ReapplyTests.WriteShortcut(Path.Combine(folder, app + ".lnk"), program(app), "", null, null); }
        ThemeEntry pack = new PackLibrary(Path.Combine(state, "packs")).Save("Every kind", apps.Where(app => app != "FigCraft").ToDictionary(app => app, app => art), null);
        FixtureConfig fixture = new FixtureConfig { ShortcutDirectory = new[] { folders[0] }, StateDirectory = state, SharedShortcutDirectory = new[] { folders[1] }, SharedStateDirectory = shared, InstallerBusyFile = Path.Combine(at, "no installer") };
        WorkerClient client = new WorkerClient(source, fixture); FieldInfo refused = typeof(WorkerClient).GetField("refused", Instance);
        // The shared half stands for the one that is written as administrator: here it is written as a fixture's own.
        foreach (FixtureConfig half in new[] { fixture, new FixtureConfig { ShortcutDirectory = fixture.SharedShortcutDirectory, StateDirectory = shared } }) {
            WorkerClient one = new WorkerClient(source, half); if (half != fixture) SavedDataTests.CopyFolder(Path.Combine(state, "packs"), Path.Combine(shared, "packs"));
            PlanItem[] plan = one.Run(new WorkerRequest { Action = "Preview", Theme = pack.Id, Scope = "CurrentUser", PackFolder = pack.Folder }, false).Result.Plan;
            one.Run(new WorkerRequest { Action = "Apply", Theme = pack.Id, Scope = "CurrentUser", PackFolder = pack.Folder, ExpectedPlan = plan }, false).Wait();
        }
        string records = Path.Combine(shared, "manifest.json"); File.WriteAllText(records, File.ReadAllText(records).Replace("\"CurrentUser\"", "\"AllUsers\""));
        // Written anew by an update, with the program's own icon, with another icon, with another program, with options, empty, no shortcut,
        // read-only, gone, and with a program that is gone.
        foreach (string folder in folders) {
            Func<string, string> link = app => Path.Combine(folder, app + ".lnk");
            File.Delete(link("PhotoCraft")); ReapplyTests.WriteShortcut(link("PhotoCraft"), program("PhotoCraft"), "", "Updated", null); ReapplyTests.WriteShortcut(link("FilmCraft"), program("FilmCraft"), "", null, program("FilmCraft") + ",0");
            ReapplyTests.WriteShortcut(link("VectorCraft"), program("VectorCraft"), "", null, shell + ",3"); ReapplyTests.WriteShortcut(link("LightCraft"), program("PhotoCraft"), "", null, null); ReapplyTests.WriteShortcut(link("WordCraft"), program("WordCraft"), "--more", null, null);
            File.WriteAllBytes(link("DeckCraft"), new byte[0]); File.WriteAllText(link("GridCraft"), "no shortcut"); File.SetAttributes(link("MailCraft"), FileAttributes.ReadOnly); File.Delete(link("SoundCraft"));
            foreach (string file in Directory.GetFiles(folder, "*.lnk").Where(file => (File.GetAttributes(file) & FileAttributes.ReadOnly) == 0)) File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-1));
        }
        File.Delete(program("PdfCraft"));
        // The serializer names a class's properties in an order of its own each time.
        Func<object, string> row = item => String.Join(" | ", item.GetType().GetProperties().OrderBy(property => property.Name, StringComparer.Ordinal).Select(property => property.Name + "=" + property.GetValue(item, null)));
        List<string> wrong = new List<string>(); Dictionary<string, int> rows = new Dictionary<string, int>();
        foreach (WorkerRequest request in new[] { new WorkerRequest { Action = "Preview", Theme = pack.Id, Scope = "Both", PackFolder = pack.Folder }, new WorkerRequest { Action = "RestorePreview", Scope = "Both" }, new WorkerRequest { Action = "RestorePreview", Scope = "Both", Application = "PhotoCraft" } }) {
            refused.SetValue(client, false); WorkerReply own = client.Run(request, false).Result; refused.SetValue(client, true); WorkerReply worker = client.Run(request, false).Result;
            Func<WorkerReply, string[]> said = reply => (request.Action == "Preview" ? reply.Plan.Cast<object>() : reply.Results).Select(row).Concat(new[] { reply.StateHash + reply.SharedStateHash }).ToArray();
            string[] mine = said(own), theirs = said(worker); rows[request.Action + request.Application] = mine.Length - 1; if (!mine.SequenceEqual(theirs)) wrong.Add(request.Action + ": " + mine.Except(theirs).FirstOrDefault() + " / " + theirs.Except(mine).FirstOrDefault());
        }
        string[] listed = client.Apps().Result.Select(row).ToArray(), catalog = client.Run(new WorkerRequest { Action = "Catalog" }, false).Result.Catalog.Apps.Select(row).ToArray();
        if (!listed.SequenceEqual(catalog)) wrong.Add("Apps: " + listed.Except(catalog).FirstOrDefault() + " / " + catalog.Except(listed).FirstOrDefault());
        foreach (string folder in folders) File.SetAttributes(Path.Combine(folder, "MailCraft.lnk"), FileAttributes.Normal);
        // Nothing is planned for the empty one, the one that is gone and the one whose program is: none of them is an app's.
        check(wrong.Count == 0 && rows["Preview"] == 16 && rows["RestorePreview"] == 20 && rows["RestorePreviewPhotoCraft"] == 2 && listed.Length > 5, "The window and the worker say the same of every shortcut, whatever became of it since (" + String.Join(", ", rows.Select(each => each.Key + " " + each.Value)) + ", " + listed.Length + " apps" + String.Concat(wrong.Select(one => "; " + one)) + ")");
    }

    // Whoever goes on to another program while the icons change still finds the line about it, and a result at the Launcher's foot
    // ends with the next one, wherever that was begun.
    public static void Away(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        string links = Path.Combine(root, "away-links"), state = Path.Combine(root, "away-state");
        foreach (string folder in new[] { links, state }) Directory.CreateDirectory(folder); File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(links, "PhotoCraft.lnk"));
        File.WriteAllText(Path.Combine(state, "tray-preferences.json"), json.Serialize(new Preferences { Theme = "Craft-Icons-Zach/Cardboard", IconSize = 48, Hotkey = new HotkeySettings { Enabled = false } }));
        ReapplyTests.WithForm(source, new FixtureConfig { ShortcutDirectory = new[] { links }, StateDirectory = state, KeepOpenForAutomation = false }, form => {
            Label status = Status(form); LinkLabel foot = (LinkLabel)ReapplyTests.Field(form, "launcherShortcut"); TabControl pages = (TabControl)ReapplyTests.Field(form, "pages");
            using (Form other = new Form { Text = "Another program", StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(Screen.PrimaryScreen.WorkingArea.Location, new Size(300, 200)) }) {
                Action<Form> front = window => { window.Show(); window.Activate(); SetActiveWindow(window.Handle); };
                form.ShowManager(); front(form); pages.SelectedIndex = 0; ReapplyTests.Pump(0.3); string shortcut = foot.Text;
                ReapplyTests.Call(form, "TellLauncher", "PhotoCraft has its own icon back. 1 app was left as it is.", AppRow.Of(new[] { new ShortcutChange { App = "FilmCraft", Name = "FilmCraft", Path = "f", Stays = "why" } }, null, true)); string earlier = foot.Text;
                pages.SelectedIndex = 1; Operation(form, "ApplyTheme", true, dialog => form.BeginInvoke(new Action(() => front(other))));
                bool elsewhere = !form.ContainsFocus; ReapplyTests.Pump(1); bool stays = form.Visible; string line = status.Text;
                front(form); ReapplyTests.Pump(0.4); pages.SelectedIndex = 0; string later = foot.Text; bool seen = form.Visible && form.ContainsFocus; front(other); ReapplyTests.Pump(1); bool goes = !form.Visible;
                check(elsewhere && stays && line == "PhotoCraft has Cardboard's icon." && seen && goes, "A window that was left while it worked stays with the line until it was in front once more and is left again (" + elsewhere + ", " + stays + ", " + line + ", " + seen + ", " + goes + ")");
                check(earlier.StartsWith("PhotoCraft has its own icon back.", StringComparison.Ordinal) && earlier.EndsWith("Show", StringComparison.Ordinal) && later == shortcut, "The next Apply ends an earlier result at the Launcher's foot, also one that waits for its Show (" + earlier + " / " + later + ")");
            }
        });
    }
}

// Checks after app updates in the running tray: disposable shortcuts, a fake installer, and no real elevation.
static class ReapplyTests
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    internal const string Pack = "Craft-Icons-Zach/Cardboard", Started = "Reapply started", Finished = "Reapply finished";
    public sealed class Bench { public string Links, State, Photo, Busy, Sessions; public FixtureConfig Fixture; }
    public static object Field(LauncherForm form, string name) { return typeof(LauncherForm).GetField(name, Instance).GetValue(form); }
    public static object Call(LauncherForm form, string name, params object[] arguments) { return typeof(LauncherForm).GetMethod(name, Instance).Invoke(form, arguments); }
    public static bool WaitFor(Func<bool> condition, double seconds)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition()) {
            if (DateTime.UtcNow > deadline) return false;
            Application.DoEvents(); Thread.Sleep(25);
        }
        return true;
    }
    public static void Pump(double seconds) { WaitFor(() => false, seconds); }
    // The share of their real length that the background checks' waits take in these fixtures (BackgroundTimeScale).
    public const double Scale = 0.4;
    // Trace events whose name starts with the given text.
    public static int Events(string state, string name)
    {
        string log = Path.Combine(state, "tray-events.jsonl"), marker = "\"Event\":\"" + name;
        for (int attempt = 0; ; attempt++) {
            try { return File.Exists(log) ? File.ReadAllLines(log).Count(line => line.Contains(marker)) : 0; }
            catch (IOException) { if (attempt > 40) throw; Thread.Sleep(25); }
        }
    }
    public static int ExactEvents(string state, string name) { return Events(state, name + "\""); }
    static object Com(object target, string member, BindingFlags kind, params object[] arguments) { return target.GetType().InvokeMember(member, kind, null, target, arguments); }
    public static void WriteShortcut(string path, string target, string arguments, string description, string icon)
    {
        object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        try {
            object link = Com(shell, "CreateShortcut", BindingFlags.InvokeMethod, path);
            try {
                Com(link, "TargetPath", BindingFlags.SetProperty, target);
                Com(link, "Arguments", BindingFlags.SetProperty, arguments ?? "");
                if (description != null) Com(link, "Description", BindingFlags.SetProperty, description);
                if (icon != null) Com(link, "IconLocation", BindingFlags.SetProperty, icon);
                Com(link, "Save", BindingFlags.InvokeMethod);
            }
            finally { Marshal.FinalReleaseComObject(link); }
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }
    static string[] ReadShortcut(string path)
    {
        object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        try {
            object link = Com(shell, "CreateShortcut", BindingFlags.InvokeMethod, path);
            try { return new[] { (string)Com(link, "TargetPath", BindingFlags.GetProperty), (string)Com(link, "Arguments", BindingFlags.GetProperty) }; }
            finally { Marshal.FinalReleaseComObject(link); }
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }
    // As an MSI update does it: the shortcut is deleted and written again with the app's own icon.
    public static void FakeMsiUpdate(string path)
    {
        string[] launch = ReadShortcut(path);
        File.SetAttributes(path, FileAttributes.Normal);
        File.Delete(path);
        WriteShortcut(path, launch[0], launch[1], "Updated by a fake installer", null);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-1));
    }
    // Every half hour, at each start and after each change of a shortcut BetterIcon looks for app updates. Where nothing has changed
    // since it found nothing to do, no worker is started for it.
    public static void Quiet(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        Bench q = Prepare(root, source, "reapply-quiet", json, false); string film = Path.Combine(q.Links, "FilmCraft.lnk"), program = Path.Combine(root, "reapply-apps", "Quiet", "filmcraft.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(program)); File.Copy(Path.Combine(root, "LaunchProbe.exe"), program); WriteShortcut(film, program, "", null, null); Apply(source, q.Fixture);
        // As if it had all been there for an hour.
        Action age = () => { foreach (string link in Directory.GetFiles(q.Links)) { File.SetCreationTimeUtc(link, DateTime.UtcNow.AddHours(-1)); File.SetLastWriteTimeUtc(link, DateTime.UtcNow.AddHours(-1)); } };
        age(); List<string> did = new List<string>();
        WithForm(source, q.Fixture, form => {
            ListView tiles = (ListView)Field(form, "apps"); WaitFor(() => ExactEvents(q.State, Finished) >= 1 && !Running(form), 90); WaitQuiet(form);
            Action<string> round = what => {
                int finished = ExactEvents(q.State, Finished), started = Events(q.State, Started); Call(form, "ScheduleReconcile", TimeSpan.Zero, true);
                bool done = WaitFor(() => ExactEvents(q.State, Finished) > finished && !Running(form), 60); did.Add(what + " " + (done ? Events(q.State, Started) - started : -1) + " " + tiles.Items.Count);
            };
            round("again"); File.Move(program, program + ".aside"); round("a program goes"); round("again"); File.Move(program + ".aside", program); round("it is back"); round("again");
            FakeMsiUpdate(q.Photo); WaitFor(() => Themed(q, q.Photo) && !Running(form), 60); did.Add("updated " + Themed(q, q.Photo)); age(); WaitQuiet(form); Pump(3); WaitFor(() => !Running(form), 60); round("again");
            ReapplyStateData data = (ReapplyStateData)Field(form, "reapplyStore").GetType().GetField("Data").GetValue(Field(form, "reapplyStore")); data.Quiet = DateTime.UtcNow.AddHours(-25); round("a day later");
            // One that BetterIcon leaves alone, and that an update wrote since.
            int seen = ExactEvents(q.State, Finished); data.Items["CurrentUser|" + q.Photo.ToLowerInvariant()] = new ReapplyItem { HandsOff = true }; FakeMsiUpdate(q.Photo); WaitFor(() => ExactEvents(q.State, Finished) > seen && !Running(form), 60);
            did.Add("left alone " + !Themed(q, q.Photo)); age(); WaitQuiet(form); Pump(3); WaitFor(() => !Running(form), 60); round("again");
        });
        // The next start goes by what this one found.
        int before = Events(q.State, Started), ended = ExactEvents(q.State, Finished); WithForm(source, q.Fixture, form => { WaitFor(() => ExactEvents(q.State, Finished) > ended && !Running(form), 90); did.Add("a start " + (Events(q.State, Started) - before)); });
        check(did.SequenceEqual(new[] { "again 0 2", "a program goes 1 1", "again 0 1", "it is back 1 2", "again 0 2", "updated True", "again 0 2", "a day later 1 2", "left alone True", "again 0 2", "a start 0" }),
            "A check after app updates starts a worker only when a shortcut, a program or the records have changed since one found nothing to do, and once a day (" + String.Join(", ", did) + ")");
    }
    public static string IconOf(string path)
    {
        try { return BetterIcon.Windows.ShellLink.Read(path).IconPath ?? ""; }
        catch (Exception) { return ""; }
    }
    public static bool Themed(Bench bench, string path) { return IconOf(path).StartsWith(Path.Combine(bench.State, "icons"), StringComparison.OrdinalIgnoreCase); }
    public static void Apply(string source, FixtureConfig fixture)
    {
        WorkerClient client = new WorkerClient(source, fixture);
        WorkerReply preview = client.Run(new WorkerRequest { Action = "Preview", Theme = Pack, Scope = "CurrentUser" }, false).Result;
        WorkerReply result = client.Run(new WorkerRequest { Action = "Apply", Theme = Pack, Scope = "CurrentUser", ExpectedPlan = preview.Plan }, false).Result;
        if (!result.Results.Any(row => row.Status == "Applied")) throw new Exception("The re-apply fixture did not apply " + Pack + ".");
    }
    // Disposable shortcuts with Cardboard applied, and a tray that checks for app updates by itself.
    public static Bench Prepare(string root, string source, string name, JavaScriptSerializer json, bool shared)
    {
        Bench bench = new Bench { Links = Path.Combine(root, name + "-links"), State = Path.Combine(root, name + "-state") };
        Directory.CreateDirectory(bench.Links); Directory.CreateDirectory(bench.State);
        bench.Photo = Path.Combine(bench.Links, "PhotoCraft.lnk");
        File.Copy(Path.Combine(root, "PhotoCraft.lnk"), bench.Photo);
        bench.Busy = Path.Combine(root, name + "-installer-busy");
        bench.Sessions = Path.Combine(root, name + "-installer-sessions.json");
        bench.Fixture = new FixtureConfig { ShortcutDirectory = new[] { bench.Links }, StateDirectory = bench.State, KeepOpenForAutomation = true,
            AutomaticReconcile = true, InstallerBusyFile = bench.Busy, InstallerLogFile = bench.Sessions, BackgroundTimeScale = Scale };
        Apply(source, bench.Fixture);
        File.WriteAllText(Path.Combine(bench.State, "tray-preferences.json"), json.Serialize(new Preferences { Theme = Pack, AppliedTheme = Pack, IconSize = 48, Hotkey = new HotkeySettings { Enabled = false } }));
        if (shared) {
            // The shared scope's records, kept in the fixture's own folder, as the scope tests do.
            string manifest = Path.Combine(bench.State, "manifest.json");
            var record = json.Deserialize<Dictionary<string, object>>(System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(manifest)).TrimStart('\uFEFF'));
            record["Scope"] = "AllUsers";
            File.WriteAllText(manifest, json.Serialize(record));
        }
        return bench;
    }
    // A shortcut MailCraft's own install adds while it runs, as the installer's log records it.
    public static string NewMailCraftShortcut(string root, Bench bench, JavaScriptSerializer json)
    {
        string exe = Path.Combine(root, "reapply-apps", "MailCraft", "mailcraft.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(exe));
        if (!File.Exists(exe)) File.Copy(Path.Combine(root, "LaunchProbe.exe"), exe);
        DateTime now = DateTime.UtcNow;
        File.WriteAllText(bench.Sessions, json.Serialize(new[] { new { Start = now.AddMinutes(-2).ToString("o"), End = now.AddMinutes(3).ToString("o"), Names = new[] { @"C:\Fixture\mailcraft-0.42.0-windows-x64.msi" } } }));
        string path = Path.Combine(bench.Links, "MailCraft.lnk");
        WriteShortcut(path, exe, "", null, null);
        File.SetCreationTimeUtc(path, now.AddSeconds(-10)); File.SetLastWriteTimeUtc(path, now.AddSeconds(-10));
        return path;
    }
    public static bool Running(LauncherForm form)
    {
        Task task = (Task)Field(form, "reapplyTask");
        return (bool)Field(form, "busy") || (bool)Field(form, "sharedRunning") || (task != null && !task.IsCompleted);
    }
    // Shortcut events from BetterIcon's own writes are ignored for ten seconds after a check.
    public static void WaitQuiet(LauncherForm form) { WaitFor(() => !Running(form) && DateTime.UtcNow > (DateTime)Field(form, "ownWritesUntil"), 40); }
    public static void Overflow(LauncherForm form) { Call(form, "OnWatcherError", null, new ErrorEventArgs(new InternalBufferOverflowException())); }
    public static void WithForm(string source, FixtureConfig fixture, Action<LauncherForm> body)
    {
        Exception failure = null;
        using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (EventWaitHandle stop = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (LauncherForm form = new LauncherForm(source, fixture, true, show, stop))
        using (LauncherContext context = new LauncherContext(form))
        using (System.Windows.Forms.Timer ready = new System.Windows.Forms.Timer { Interval = 50 }) {
            ready.Tick += delegate {
                if ((bool)Field(form, "busy") || Field(form, "catalog") == null) return;
                ready.Stop();
                try {
                    body(form);
                    // Let a running check finish, so no helper writes after the window closes.
                    WaitFor(() => !Running(form), 60);
                    stop.Set();
                }
                catch (Exception error) { failure = error; context.ExitThread(); }
            };
            ready.Start(); Application.Run(context);
            if (failure != null) throw failure;
        }
    }
    static ToolStripMenuItem MenuItem(LauncherForm form, string name)
    {
        return TrayTests.TrayMenu(form).Items.OfType<ToolStripMenuItem>().FirstOrDefault(item => item.Name == name || item.Text == name);
    }
    static void ClickLink(LinkLabel link) { typeof(LinkLabel).GetMethod("OnLinkClicked", Instance).Invoke(link, new object[] { new LinkLabelLinkClickedEventArgs(link.Links[0]) }); }
    // Apply icons, answering the window it asks in, while noting whether Apply waited for a check.
    static bool ApplyDuringCheck(LauncherForm form)
    {
        Exception failure = null; bool waited = false;
        Label status = (Label)Field(form, "status");
        DateTime deadline = DateTime.UtcNow.AddSeconds(90);
        using (System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 25 }) {
            timer.Tick += delegate {
                if (status.Text == "Finishing a check for app updates...") waited = true;
                Form dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(window => window != form && window.Owner == form && window.Visible);
                try {
                    if (DateTime.UtcNow > deadline) throw new Exception("Timed out applying during a background check.");
                    if (dialog == null) return;
                    if (dialog is IconChangeDialog) dialog.DialogResult = DialogResult.OK;
                    else throw new Exception("Unexpected dialog: " + dialog.Text);
                }
                catch (Exception error) { failure = error; if (dialog != null) dialog.DialogResult = DialogResult.Cancel; }
            };
            timer.Start();
            Task task = (Task)Call(form, "ApplyTheme");
            while (!task.IsCompleted && DateTime.UtcNow < deadline.AddSeconds(2)) { if (status.Text == "Finishing a check for app updates...") waited = true; Application.DoEvents(); Thread.Sleep(10); }
            timer.Stop();
            if (failure != null) throw failure;
            if (!task.IsCompleted) throw new Exception("Apply did not finish.");
            task.GetAwaiter().GetResult();
        }
        return waited;
    }
    // The sessions of ShortcutScopeTests have no fixture switch for background checks: their trace shows none. Run with them.
    public static void WithoutSwitch(string root, Action<bool, string> check)
    {
        string scopeTrace = Path.Combine(root, "scope-choice-state");
        check(Events(scopeTrace, "Shown") + Events(scopeTrace, "Activated") > 0 && Events(scopeTrace, Started) == 0, "Without the fixture switch no background check runs");
    }
    public static void Run(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {

        // The status line's wording: the verb follows the number of apps, "shortcut" the number of shortcuts,
        // and "put back" is said only of shortcuts an update replaced, never of new ones.
        Func<string, object[], string> text = (name, arguments) => (string)typeof(LauncherForm).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, arguments);
        Func<string, string, string, ResultItem> pending = (app, change, path) => new ResultItem { Shortcut = path, Application = app, Change = change, Scope = "AllUsers", Status = "NeedsAdministrator" };
        ResultItem[] twoNew = { pending("MailCraft", "New", @"C:\Fixture\Start\MailCraft.lnk"), pending("MailCraft", "New", @"C:\Fixture\Desktop\MailCraft.lnk") };
        ResultItem[] twoUpdated = { pending("PhotoCraft", "Updated", @"C:\Fixture\Start\PhotoCraft.lnk"), pending("PhotoCraft", "Updated", @"C:\Fixture\Desktop\PhotoCraft.lnk") };
        ResultItem[] both = { pending("PhotoCraft", "Updated", @"C:\Fixture\Start\PhotoCraft.lnk"), pending("MailCraft", "New", @"C:\Fixture\Start\MailCraft.lnk") };
        check(text("NewShortcutText", new object[] { twoNew }) == "MailCraft has new shortcuts. BetterIcon gave them your pack's icon." &&
            text("NewShortcutText", new object[] { new[] { twoNew[0] } }) == "MailCraft has a new shortcut. BetterIcon gave it your pack's icon." &&
            text("SharedWaitingText", new object[] { twoNew }) == "MailCraft has new shared shortcuts. They need permission to show your icon." &&
            text("SharedWaitingText", new object[] { twoUpdated }) == "PhotoCraft was updated. Its shared shortcuts need permission to show your icon again." &&
            text("SharedWaitingText", new object[] { both }) == "Shared shortcuts of PhotoCraft and MailCraft need permission to show your icons." &&
            text("SharedDoneText", new object[] { 2, false }) == "Icons put back on 2 shared shortcuts." && text("SharedDoneText", new object[] { 2, true }) == "Your icons are now on 2 shared shortcuts.",
            "Notices count apps and shortcuts apart, and say put back only of shortcuts an update replaced");
        string[] why = { "Original backup is missing or has changed: C:\\Fixture\\a.lnk", "The saved original no longer starts the same program as this shortcut. Left untouched; backup retained.", "Shortcut changed after installation. Left untouched; original backup retained." }; why = why.Select(message => text("WhyStays", new object[] { message })).ToArray();
        check(why.SequenceEqual(new[] { "its saved original is missing or damaged", "its saved original starts another program", "changed outside BetterIcon" }), "Why a Restore left a shortcut as it is has words of its own in the list (" + String.Join(" | ", why) + ")");
        Func<string, string> noted = line => { object notice = typeof(LauncherForm).GetMethod("Note", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { 1, line, false }); return (string)notice.GetType().GetField("Text").GetValue(notice); };
        check(noted("Files's shortcut keeps changing back. BetterIcon stopped putting its icon back.") == "Files' shortcut keeps changing back. BetterIcon stopped putting its icon back." && noted("PhotoCraft's shortcut points to BetterIcon's icon.") == "PhotoCraft's shortcut points to BetterIcon's icon.",
            "After the name of an app that ends in an s a notice has only an apostrophe (" + noted("Files's shortcut") + ")");

        Bench a = Prepare(root, source, "reapply-a", json, false);
        FakeMsiUpdate(a.Photo);
        WithForm(source, a.Fixture, form => {
            Label status = (Label)Field(form, "status");
            bool done = WaitFor(() => Events(a.State, Finished) >= 1 && !Running(form), 90);
            check(done && Themed(a, a.Photo) && !form.Visible && form.OwnedForms.Length == 0 && status.Text == "PhotoCraft was updated. BetterIcon put its icon back." && Events(a.State, "Elevation requested") == 0,
                "At start an updated shortcut gets its icon back with no window, dialog or prompt");
            WaitQuiet(form);
            int finished = Events(a.State, Finished);
            FakeMsiUpdate(a.Photo);
            check(WaitFor(() => Events(a.State, Finished) > finished && !Running(form) && Themed(a, a.Photo), 30), "A shortcut replaced while BetterIcon runs gets its icon back after the quiet period");
            WaitQuiet(form);
            int starts = Events(a.State, Started); finished = Events(a.State, Finished);
            for (int i = 0; i < 5; i++) { FakeMsiUpdate(a.Photo); Pump(0.35); }
            bool settled = WaitFor(() => Events(a.State, Finished) > finished && !Running(form), 40);
            Pump(7 * Scale + 1);
            check(settled && Events(a.State, Started) - starts == 1 && Themed(a, a.Photo), "A burst of shortcut changes leads to one check");
            WaitQuiet(form);
            starts = Events(a.State, Started);
            Overflow(form);
            check(WaitFor(() => Events(a.State, Started) > starts, 15) && Events(a.State, "Shortcut watcher error") >= 1, "A watcher overflow schedules a full check");
            WaitFor(() => !Running(form), 60); WaitQuiet(form);
            File.WriteAllText(a.Busy, "Windows Installer is running");
            starts = Events(a.State, Started);
            FakeMsiUpdate(a.Photo);
            Pump(15 * Scale + 1);
            bool waited = Events(a.State, Started) == starts;
            File.Delete(a.Busy);
            bool resumed = WaitFor(() => Events(a.State, Started) > starts, 20);
            WaitFor(() => !Running(form), 60);
            check(waited && resumed, "No check runs while an installer is busy, and one runs when it finishes");
            // Three re-applies in a day are already behind this shortcut: the fourth is not made.
            check(!Themed(a, a.Photo) && status.Text == "PhotoCraft's shortcut keeps changing back. BetterIcon stopped putting its icon back; choose Apply icons to try again.",
                "After three re-applies in a day a shortcut that keeps changing back is left alone, and the status says so");
            WaitQuiet(form);
            // A day later those three tries are no longer recent. The notice said BetterIcon stopped, so it still does.
            bool stillAlone = false;
            try {
                object store = Field(form, "reapplyStore");
                ReapplyStateData data = (ReapplyStateData)store.GetType().GetField("Data").GetValue(store);
                ReapplyItem tried = data.Items["CurrentUser|" + a.Photo.ToLowerInvariant()];
                tried.Attempts = tried.Attempts.Select(attempt => DateTime.Parse(attempt, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind).ToUniversalTime().AddHours(-25).ToString("o")).ToList();
                int seen = Events(a.State, Finished);
                FakeMsiUpdate(a.Photo);
                stillAlone = WaitFor(() => Events(a.State, Finished) > seen && !Running(form), 40) && !Themed(a, a.Photo);
            }
            catch (Exception error) { Console.WriteLine("The next day's check failed: " + error.GetBaseException().Message); }
            check(stillAlone, "A shortcut that kept changing back stays alone the next day too, until Apply icons");
            WaitQuiet(form);
            finished = Events(a.State, Finished);
            string mail = NewMailCraftShortcut(root, a, json);
            check(WaitFor(() => Events(a.State, Finished) > finished && !Running(form) && Themed(a, mail), 40) && !form.Visible && form.OwnedForms.Length == 0 &&
                status.Text == "MailCraft has a new shortcut. BetterIcon gave it your pack's icon.", "A new ArtCraft shortcut that its app's own install adds gets the applied pack's icon with no window or prompt");
        });

        Bench b = Prepare(root, source, "reapply-b", json, false);
        string preferences = Path.Combine(b.State, "tray-preferences.json");
        WithForm(source, b.Fixture, form => {
            WaitFor(() => Events(b.State, Started) >= 1, 60);
            byte[] before = File.ReadAllBytes(preferences);
            bool done = WaitFor(() => Events(b.State, Finished) >= 1 && !Running(form), 60);
            check(done && File.ReadAllBytes(preferences).SequenceEqual(before) && !File.Exists(Path.Combine(b.State, "reapply-state.json")), "A background check that finds nothing writes no preferences");
            check(((Label)Field(form, "status")).Text == "", "The status line is empty while nothing has happened (" + ((Label)Field(form, "status")).Text + ")");
            WaitQuiet(form);
            string imageres = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "imageres.dll");
            int finished = Events(b.State, Finished);
            BetterIcon.Windows.ShellLink.SetIcon(b.Photo, imageres);
            File.SetLastWriteTimeUtc(b.Photo, DateTime.UtcNow.AddMinutes(-1));
            bool seen = WaitFor(() => Events(b.State, Finished) > finished && !Running(form), 40);
            AppEntry[] entries = ((Catalog)Field(form, "catalog")).Apps;
            int index = Array.FindIndex(entries, entry => String.Equals(entry.Shortcut, b.Photo, StringComparison.OrdinalIgnoreCase));
            IList sources = (IList)Field(form, "appSources");
            string shown = index < 0 || index >= sources.Count ? "" : (string)sources[index].GetType().GetField("Path").GetValue(sources[index]);
            check(seen && index >= 0 && entries[index].Change == "Custom" && String.Equals(shown, imageres, StringComparison.OrdinalIgnoreCase), "Changed and custom shortcuts show their own icon in the Launcher");
            check(((Label)Field(form, "status")).Text == "PhotoCraft's shortcut was changed outside BetterIcon. BetterIcon left it as it is.", "A shortcut given another icon is reported on the status line");
        });

        Bench c = Prepare(root, source, "reapply-c", json, false);
        FakeMsiUpdate(c.Photo);
        bool stoppedDuringCheck = false; double stopSeconds = -1;
        using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (EventWaitHandle stop = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (EventWaitHandle installStop = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (LauncherForm form = new LauncherForm(source, c.Fixture, true, show, stop, installStop))
        using (LauncherContext context = new LauncherContext(form))
        using (System.Windows.Forms.Timer ready = new System.Windows.Forms.Timer { Interval = 25 }) {
            Stopwatch clock = null;
            DateTime giveUp = DateTime.UtcNow.AddSeconds(120);
            ready.Tick += delegate {
                Task task = (Task)Field(form, "reapplyTask");
                if (DateTime.UtcNow > giveUp) { ready.Stop(); context.ExitThread(); return; }
                if (task == null || task.IsCompleted || Events(c.State, Started) < 1) return;
                ready.Stop();
                stoppedDuringCheck = true;
                clock = Stopwatch.StartNew();
                installStop.Set();
            };
            ready.Start(); Application.Run(context);
            if (clock != null) stopSeconds = clock.Elapsed.TotalSeconds;
        }
        check(stoppedDuringCheck && stopSeconds >= 0 && stopSeconds < 5, "Setup can stop BetterIcon during a background check");

        Bench g = Prepare(root, source, "reapply-g", json, false);
        FakeMsiUpdate(g.Photo);
        File.SetAttributes(g.Photo, FileAttributes.ReadOnly);
        bool refusedOnce = false;
        WithForm(source, g.Fixture, form => {
            Label status = (Label)Field(form, "status");
            bool done = WaitFor(() => Events(g.State, Finished) >= 1 && !Running(form), 90);
            bool told = status.Text == "Windows refused to let BetterIcon change PhotoCraft's shortcut, so it keeps the app's icon. BetterIcon won't try again until that shortcut changes.";
            status.Text = "Marker";
            WaitQuiet(form);
            int finished = Events(g.State, Finished);
            Overflow(form);
            refusedOnce = done && told && WaitFor(() => Events(g.State, Finished) > finished && !Running(form), 30) && status.Text == "Marker" && !Themed(g, g.Photo);
        });
        WithForm(source, g.Fixture, form => {
            bool skipped = WaitFor(() => Events(g.State, Finished) >= 3 && !Running(form), 90) && Events(g.State, "Reapply started (skip 1)") >= 2 && !Themed(g, g.Photo);
            WaitQuiet(form);
            int finished = Events(g.State, Finished);
            File.SetAttributes(g.Photo, FileAttributes.Normal);
            FakeMsiUpdate(g.Photo);
            check(refusedOnce && skipped && WaitFor(() => Events(g.State, Finished) > finished && !Running(form) && Themed(g, g.Photo), 40), "A refused shortcut is reported once and not retried until it changes");
            WaitQuiet(form);
            int starts = Events(g.State, Started);
            FakeMsiUpdate(g.Photo);
            bool checking = WaitFor(() => Events(g.State, Started) > starts && Running(form), 30);
            bool waited = ApplyDuringCheck(form);
            Label status = (Label)Field(form, "status");
            check(checking && waited && status.Text == "PhotoCraft has Cardboard's icon." && Themed(g, g.Photo), "Apply waits for a running background check instead of failing on the state lock");
        });

        // BetterIcon's saved icon is gone: the record follows the update, the user is told once, and later checks
        // skip that shortcut until it changes, so a shared one would not start an administrator pass every time.
        Bench h = Prepare(root, source, "reapply-h", json, false);
        foreach (string icon in Directory.GetFiles(Path.Combine(h.State, "icons"))) File.Delete(icon);
        FakeMsiUpdate(h.Photo);
        WithForm(source, h.Fixture, form => {
            Label status = (Label)Field(form, "status");
            bool done = WaitFor(() => Events(h.State, Finished) >= 1 && !Running(form), 90);
            bool told = status.Text == "BetterIcon's saved icon for PhotoCraft is missing. Choose Apply icons to pick it again.";
            status.Text = "Marker";
            WaitQuiet(form);
            int finished = Events(h.State, Finished);
            Overflow(form);
            bool skipped = WaitFor(() => Events(h.State, Finished) > finished && !Running(form), 30) && Events(h.State, "Reapply started (skip 1)") >= 1;
            check(done && told && skipped && status.Text == "Marker" && !Themed(h, h.Photo), "A missing saved icon is reported once and not tried again until that shortcut changes");
        });

        // Every app got its own icon back, one at a time: then the original icons are chosen. A new app keeps its own from then on,
        // and so does one whose record is all that is left when it is installed again.
        Bench o = Prepare(root, source, "reapply-o", json, false);
        WithForm(source, o.Fixture, form => {
            Label status = (Label)Field(form, "status"); WaitFor(() => Events(o.State, Finished) >= 1 && !Running(form), 90); List<string> said = new List<string>();
            Action<string> restore = app => { int windows = ShortcutScopeTests.Answer(form, () => (Task)Call(form, "RestoreIcons", app), dialog => dialog.DialogResult = DialogResult.OK); said.Add(windows + ": " + status.Text); };
            Func<Func<string>, bool> comes = install => { WaitQuiet(form); int finished = Events(o.State, Finished); string link = install(); return WaitFor(() => Events(o.State, Finished) > finished && !Running(form), 40) && File.Exists(link) && !Themed(o, link); };
            restore("PhotoCraft"); restore(null); string mail = null; bool fresh = comes(() => mail = NewMailCraftShortcut(root, o, json));
            check(fresh && said.SequenceEqual(new[] { "1: PhotoCraft has its own icon back.", "0: The original icons are in use." }), "After the last app got its own icon back and the original icons were chosen, a new app keeps its own (" + fresh + "; " + String.Join(", ", said) + ")");
            File.Delete(mail); LoadingTests.Wait((Task)Call(form, "RefreshInstalledApps")); LoadingTests.Wait(form); said.Clear();
            ShortcutScopeTests.Answer(form, () => (Task)Call(form, "ApplyTheme"), dialog => dialog.DialogResult = DialogResult.OK); bool themed = Themed(o, o.Photo); string[] launch = ReadShortcut(o.Photo);
            WaitQuiet(form); File.SetAttributes(o.Photo, FileAttributes.Normal); File.Delete(o.Photo); LoadingTests.Wait((Task)Call(form, "RefreshInstalledApps")); LoadingTests.Wait(form); restore(null);
            bool again = comes(() => { WriteShortcut(o.Photo, launch[0], launch[1], null, null); File.SetLastWriteTimeUtc(o.Photo, DateTime.UtcNow.AddMinutes(-1)); return o.Photo; });
            check(themed && again && said.SequenceEqual(new[] { "0: The original icons are in use." }), "So does an app that was gone when they were chosen and is installed again (" + themed + ", " + again + "; " + String.Join(", ", said) + "; " + status.Text + ")");
        });

        Bench d = Prepare(root, source, "reapply-d", json, true);
        FakeMsiUpdate(d.Photo);
        WithForm(source, d.Fixture, form => {
            Label status = (Label)Field(form, "status");
            bool found = WaitFor(() => Events(d.State, Finished) >= 1 && !Running(form), 90);
            form.ShowManager(); ((TabControl)Field(form, "pages")).SelectedIndex = 1; Pump(0.5);
            Control row = (Control)Field(form, "sharedActions");
            check(found && row.Visible && MenuItem(form, "SharedReapplyItem") != null && Events(d.State, "Elevation requested") == 0 &&
                status.Text == "PhotoCraft was updated. Its shared shortcut needs permission to show your icon again.",
                "Shared shortcuts that need permission show one action and nothing asks for elevation by itself");
            bool offeredNot = SettingsPage.Find(form, "AutomaticSharedSetting") == null && MenuItem(form, "AutomaticSharedItem") == null;
            d.Fixture.SilentElevation = true; Call(form, "BuildTrayMenu");
            SettingsPage.Row automatic = SettingsPage.Find(form, "AutomaticSharedSetting");
            bool offered = automatic != null && automatic.Checked && automatic.Text == "Apply icons to shared shortcuts automatically";
            d.Fixture.SilentElevation = false; Call(form, "UpdateSharedActions"); Pump(0.3);
            check(offeredNot && offered && SettingsPage.Find(form, "AutomaticSharedSetting") == null && row.Visible, "The automatic shared option is offered, on the Settings page, only where Windows elevates without asking");
            int asks = ExactEvents(d.State, "Elevation requested");
            MenuItem(form, "SharedReapplyItem").PerformClick();
            bool asked = WaitFor(() => ExactEvents(d.State, "Elevation requested") > asks && !Running(form), 20);
            check(asked && ExactEvents(d.State, "Elevation requested") == asks + 1 && status.Text == "Without permission, the shared shortcuts stay as they are." &&
                row.Visible && form.OwnedForms.Length == 0, "The shared action asks for elevation once, and a no is told on the status line in the words that it has everywhere");
            LinkLabel notNow = row.Controls.OfType<LinkLabel>().First(link => link.Name == "SharedReapplyNotNow");
            ClickLink(notNow);
            bool hidden = !row.Visible && MenuItem(form, "SharedReapplyItem") == null;
            WaitQuiet(form);
            int finished = Events(d.State, Finished);
            Overflow(form);
            bool stillHidden = WaitFor(() => Events(d.State, Finished) > finished && !Running(form), 30) && !row.Visible;
            WaitQuiet(form);
            finished = Events(d.State, Finished);
            FakeMsiUpdate(d.Photo);
            bool back = WaitFor(() => Events(d.State, Finished) > finished && !Running(form), 30) && row.Visible && MenuItem(form, "SharedReapplyItem") != null;
            check(hidden && stillHidden && back, "Not now hides the shared action until those shortcuts change");
            ClickLink(notNow);
            WaitQuiet(form);
            finished = Events(d.State, Finished);
            NewMailCraftShortcut(root, d, json);
            check(WaitFor(() => Events(d.State, Finished) > finished && !Running(form) && row.Visible, 40) && MenuItem(form, "SharedReapplyItem") != null &&
                status.Text == "MailCraft has a new shared shortcut. It needs permission to show your icon.", "A new shared shortcut is offered by the same action, and the notice says it is new");
        });

        Bench e = Prepare(root, source, "reapply-e", json, true);
        e.Fixture.SilentElevation = true; e.Fixture.ElevationProbe = "Allow";
        FakeMsiUpdate(e.Photo);
        WithForm(source, e.Fixture, form => {
            Label status = (Label)Field(form, "status");
            bool handled = WaitFor(() => ExactEvents(e.State, "Elevation requested (automatic)") >= 1 && !Running(form), 90);
            Pump(2);
            check(handled && ExactEvents(e.State, "Elevation requested (automatic)") == 1 && ExactEvents(e.State, "Elevation requested") == 0 && status.Text == "Icon put back on 1 shared shortcut." &&
                form.OwnedForms.Length == 0 && !form.Visible && MenuItem(form, "SharedReapplyItem") == null, "With the automatic shared option on, shared updates are handled without a click or a dialog");
        });
    }
}

// Open at login, with HKCU keys of the fixture's own in place of the Run and StartupApproved\Run keys.
static class LoginItemTests
{
    const string RealRun = @"Software\Microsoft\Windows\CurrentVersion\Run", RealApproved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    static object Value(string key, string name)
    {
        using (RegistryKey opened = Registry.CurrentUser.OpenSubKey(key)) return opened == null ? null : opened.GetValue(name);
    }
    // Read only: the user's own login entry for BetterIcon and Windows' Startup apps state for it.
    static string Real()
    {
        return String.Join("|", new[] { RealRun, RealApproved }.Select(key => {
            object value = Value(key, "BetterIcon");
            byte[] bytes = value as byte[];
            return value == null ? "missing" : bytes != null ? BitConverter.ToString(bytes) : value.ToString();
        }));
    }
    // Open at login on the Settings page, or null where it is not offered.
    static SettingsPage.Row LoginMenu(LauncherForm form) { return SettingsPage.Find(form, "OpenAtLoginSetting"); }
    static FixtureConfig Fixture(string root, string source, string name, JavaScriptSerializer json, string run, string approved, bool? installed)
    {
        string links = Path.Combine(root, name + "-links"), state = Path.Combine(root, name + "-state");
        Directory.CreateDirectory(links); Directory.CreateDirectory(state);
        if (!File.Exists(Path.Combine(links, "PhotoCraft.lnk"))) File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(links, "PhotoCraft.lnk"));
        string preferences = Path.Combine(state, "tray-preferences.json");
        if (!File.Exists(preferences)) File.WriteAllText(preferences, json.Serialize(new Preferences { Theme = "Craft-Icons-Zach/Cardboard", IconSize = 48, Hotkey = new HotkeySettings { Enabled = false } }));
        return new FixtureConfig { ShortcutDirectory = new[] { links }, StateDirectory = state, KeepOpenForAutomation = true, InstalledCopy = installed,
            LoginRunKey = run, LoginApprovedKey = approved, ConfigPath = Path.Combine(root, name + "-fixture.json") };
    }
    static Preferences Saved(FixtureConfig fixture, JavaScriptSerializer json) { return json.Deserialize<Preferences>(File.ReadAllText(Path.Combine(fixture.StateDirectory, "tray-preferences.json"))); }
    public static void Run(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        string real = Real();
        string key = @"Software\BetterIcon-Fixtures\login-" + Guid.NewGuid().ToString("N");
        string run = key + @"\Run", approved = key + @"\StartupApproved\Run";
        byte[] disabled = { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 };
        try {
            FixtureConfig installed = Fixture(root, source, "login-installed", json, run, approved, true);
            string expected = "\"" + Application.ExecutablePath + "\" --tray --source-folder \"" + source + "\" --config \"" + installed.ConfigPath + "\"";
            bool turnedOff = false;
            ReapplyTests.WithForm(source, installed, form => {
                check(expected.Equals(Value(run, "BetterIcon") as string, StringComparison.OrdinalIgnoreCase) && Saved(installed, json).OpenAtLogin == true &&
                    ReapplyTests.ExactEvents(installed.StateDirectory, "Login entry written") == 1 && LoginMenu(form) != null && LoginMenu(form).Checked && !form.Visible,
                    "A Setup install with no saved choice opens at login, hidden in the tray");
                using (RegistryKey state = Registry.CurrentUser.CreateSubKey(approved)) state.SetValue("BetterIcon", disabled, RegistryValueKind.Binary);
                ReapplyTests.Call(form, "BuildTrayMenu");
                bool off = !LoginMenu(form).Checked;
                using (RegistryKey state = Registry.CurrentUser.OpenSubKey(approved, true)) state.DeleteValue("BetterIcon", false);
                ReapplyTests.Call(form, "BuildTrayMenu");
                check(off && LoginMenu(form).Checked, "Open at login on the Settings page shows a choice made in Windows Startup apps");
                LoginMenu(form).PerformClick();
                Label status = (Label)ReapplyTests.Field(form, "status");
                turnedOff = Value(run, "BetterIcon") == null && Saved(installed, json).OpenAtLogin == false && status.Text == "BetterIcon no longer opens at login." && !LoginMenu(form).Checked;
            });
            ReapplyTests.WithForm(source, installed, form => {
                check(turnedOff && Value(run, "BetterIcon") == null && !LoginMenu(form).Checked && ReapplyTests.ExactEvents(installed.StateDirectory, "Login entry written") == 1,
                    "Turning Open at login off removes the entry, and the next start does not add it back");
                using (RegistryKey state = Registry.CurrentUser.CreateSubKey(approved)) state.SetValue("BetterIcon", disabled, RegistryValueKind.Binary);
                LoginMenu(form).PerformClick();
                Label status = (Label)ReapplyTests.Field(form, "status");
                check(expected.Equals(Value(run, "BetterIcon") as string, StringComparison.OrdinalIgnoreCase) && Value(approved, "BetterIcon") == null && LoginMenu(form).Checked &&
                    Saved(installed, json).OpenAtLogin == true && status.Text == "BetterIcon opens at login.", "Turning Open at login on clears a Windows-disabled state");
            });
            FixtureConfig copied = Fixture(root, source, "login-copy", json, key + @"\CopyRun", key + @"\CopyApproved", false);
            ReapplyTests.WithForm(source, copied, form => {
                check(Value(key + @"\CopyRun", "BetterIcon") == null && Saved(copied, json).OpenAtLogin == null && LoginMenu(form) != null && !LoginMenu(form).Checked,
                    "A copy that Setup did not install does not add a login entry by itself");
            });
            FixtureConfig plain = Fixture(root, source, "login-none", json, null, null, true);
            ReapplyTests.WithForm(source, plain, form => {
                check(LoginMenu(form) == null && Saved(plain, json).OpenAtLogin == null && Real() == real, "Fixture mode without a login key leaves the real login entries untouched");
            });
            // An entry left by a copy of BetterIcon that is gone, such as a ZIP folder deleted after Setup installed BetterIcon.
            string goneFolder = Path.Combine(root, "gone-copy");
            string gone = "\"" + Path.Combine(goneFolder, "BetterIcon-Tray.exe") + "\" --tray --source-folder \"" + goneFolder + "\"";
            FixtureConfig zip = Fixture(root, source, "login-gone", json, key + @"\GoneRun", key + @"\GoneApproved", false);
            string zipExpected = "\"" + Application.ExecutablePath + "\" --tray --source-folder \"" + source + "\" --config \"" + zip.ConfigPath + "\"";
            using (RegistryKey entry = Registry.CurrentUser.CreateSubKey(key + @"\GoneRun")) entry.SetValue("BetterIcon", gone, RegistryValueKind.String);
            ReapplyTests.WithForm(source, zip, form => {
                bool shownOff = LoginMenu(form) != null && !LoginMenu(form).Checked;
                if (LoginMenu(form) != null) LoginMenu(form).PerformClick();
                check(shownOff && zipExpected.Equals(Value(key + @"\GoneRun", "BetterIcon") as string, StringComparison.OrdinalIgnoreCase) && LoginMenu(form) != null && LoginMenu(form).Checked,
                    "Open at login shows off when its entry starts a copy of BetterIcon that is gone, and one click points it at this copy");
            });
            FixtureConfig takeover = Fixture(root, source, "login-takeover", json, key + @"\TakeoverRun", key + @"\TakeoverApproved", true);
            // This account chose Open at login in that copy, which keeps its preferences where this one does.
            Preferences chosen = Saved(takeover, json); chosen.OpenAtLogin = true;
            File.WriteAllText(Path.Combine(takeover.StateDirectory, "tray-preferences.json"), json.Serialize(chosen));
            using (RegistryKey entry = Registry.CurrentUser.CreateSubKey(key + @"\TakeoverRun")) entry.SetValue("BetterIcon", gone, RegistryValueKind.String);
            string takeoverExpected = "\"" + Application.ExecutablePath + "\" --tray --source-folder \"" + source + "\" --config \"" + takeover.ConfigPath + "\"";
            ReapplyTests.WithForm(source, takeover, form => {
                check(takeoverExpected.Equals(Value(key + @"\TakeoverRun", "BetterIcon") as string, StringComparison.OrdinalIgnoreCase) && LoginMenu(form) != null && LoginMenu(form).Checked &&
                    ReapplyTests.ExactEvents(takeover.StateDirectory, "Login entry written") == 0, "Setup's copy points a login entry that starts a copy of BetterIcon that is gone at itself");
            });
            check(Real() == real, "The login checks leave the real login entries untouched");
        }
        finally {
            Registry.CurrentUser.DeleteSubKeyTree(key, false);
            // Leave no empty parent key behind when this was the only fixture.
            const string fixtures = @"Software\BetterIcon-Fixtures";
            bool empty;
            using (RegistryKey parent = Registry.CurrentUser.OpenSubKey(fixtures)) empty = parent != null && parent.SubKeyCount == 0 && parent.ValueCount == 0;
            if (empty) Registry.CurrentUser.DeleteSubKey(fixtures, false);
        }
    }
}

// Background behavior the review of the checks after app updates found wrong or untested: shortcut events while
// BetterIcon is busy, retries that wait longer, the shared action's last word, the automatic option's menu item,
// notices of one check, the status tooltip and file icon notices. Each check catches its own failure, so a run
// against an earlier build reports every one of them.
static class ReapplyFixTests
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    const string Finished = "Reapply finished", SharedBusy = "Putting your icons back on shared shortcuts...";
    const string Refused = "Windows refused to let BetterIcon change PhotoCraft's shortcut, so it keeps the app's icon. BetterIcon won't try again until that shortcut changes.";
    const string FilesChanged = "The icon for PhotoCraft files was changed outside BetterIcon. BetterIcon left it as it is.";
    static object Field(LauncherForm form, string name) { return ReapplyTests.Field(form, name); }
    static object Call(LauncherForm form, string name, params object[] arguments) { return ReapplyTests.Call(form, name, arguments); }
    static void SetField(LauncherForm form, string name, object value) { typeof(LauncherForm).GetField(name, Instance).SetValue(form, value); }
    static ToolStripMenuItem MenuItem(LauncherForm form, string name)
    {
        return TrayTests.TrayMenu(form).Items.OfType<ToolStripMenuItem>().FirstOrDefault(item => item.Name == name || item.Text == name);
    }
    static void ClickLink(LinkLabel link) { typeof(LinkLabel).GetMethod("OnLinkClicked", Instance).Invoke(link, new object[] { new LinkLabelLinkClickedEventArgs(link.Links[0]) }); }
    // Seconds until the next check is due, on the wall clock an earlier build used or on the steady clock; null when none is.
    static double? DueIn(LauncherForm form)
    {
        object due = Field(form, "reconcileDue");
        if (due == null) return null;
        if (due is DateTime) return ((DateTime)due - DateTime.UtcNow).TotalSeconds;
        Stopwatch clock = (Stopwatch)typeof(LauncherForm).GetField("reapplyClock", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        return ((TimeSpan)due - clock.Elapsed).TotalSeconds;
    }
    static bool Near(double? value, double seconds) { return value.HasValue && value.Value > seconds - 10 && value.Value <= seconds + 1; }
    // A reply handled the way a check handles it: the notices it returns go on the status line.
    static void Reply(LauncherForm form, params ResultItem[] rows)
    {
        object notices = Call(form, "HandleReapplyReply", new WorkerReply { Success = true, Results = rows });
        if (notices != null) Call(form, "ShowNotices", notices);
    }
    static ResultItem Row(string shortcut, string status, string scope, string hash, string message)
    {
        return new ResultItem { Shortcut = shortcut, Status = status, Scope = scope, Application = "PhotoCraft", Change = "", Hash = hash, Message = message, Detail = "" };
    }
    static void Try(Action<bool, string> check, string name, Func<bool> body)
    {
        bool ok;
        try { ok = body(); }
        catch (Exception error) { Console.WriteLine("Error in '" + name + "': " + error.GetBaseException().Message); ok = false; }
        check(ok, name);
    }
    // Every text the status line showed while the action ran.
    static List<string> Watch(Label status, Action action)
    {
        var texts = new List<string>();
        EventHandler record = delegate { texts.Add(status.Text); };
        status.TextChanged += record;
        try { action(); }
        finally { status.TextChanged -= record; }
        return texts;
    }
    // A fresh check, after which the shared action is offered again. The tray item shows the offer whether or not
    // the window is open; the row under the status line counts as visible only in an open window.
    static bool Offer(LauncherForm form, ReapplyTests.Bench bench, Control row)
    {
        int finished = ReapplyTests.Events(bench.State, Finished);
        ReapplyTests.Overflow(form);
        return ReapplyTests.WaitFor(() => ReapplyTests.Events(bench.State, Finished) > finished && !ReapplyTests.Running(form) && MenuItem(form, "SharedReapplyItem") != null &&
            (!form.Visible || row.Visible), 40);
    }
    static void ClickShared(LauncherForm form)
    {
        MenuItem(form, "SharedReapplyItem").PerformClick();
        ReapplyTests.WaitFor(() => !ReapplyTests.Running(form), 20);
    }
    // The fixture's own file icon store: the tray keeps it beside its state and uses a disposable hive for it.
    static string FileIconHive(string state)
    {
        string directory = Path.Combine(state, "project-file-icons");
        using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            return @"Software\BetterIcon-Fixtures\" + BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(directory))).Replace("-", "");
    }
    static void SetHive(string hive, string path, string value)
    {
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(hive + @"\Classes\" + path)) key.SetValue("", value, RegistryValueKind.String);
    }
    static string GetHive(string hive, string path)
    {
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(hive + @"\Classes\" + path)) return key == null ? null : key.GetValue("") as string;
    }
    static void RemoveHive(string hive)
    {
        Registry.CurrentUser.DeleteSubKeyTree(hive, false);
        const string fixtures = @"Software\BetterIcon-Fixtures";
        bool empty;
        using (RegistryKey parent = Registry.CurrentUser.OpenSubKey(fixtures)) empty = parent != null && parent.SubKeyCount == 0 && parent.ValueCount == 0;
        if (empty) Registry.CurrentUser.DeleteSubKey(fixtures, false);
    }
    static void WriteFileIconBackup(string state, string target, string applied, ProjectIconValue original, JavaScriptSerializer json)
    {
        string directory = Path.Combine(state, "project-file-icons");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, target.Replace('\\', '+') + ".json"), json.Serialize(new ProjectIconBackup { Target = target, Original = original, Applied = applied }));
    }

    public static void Run(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        Events(root, source, json, check);
        Shared(root, source, json, check);
        Automatic(root, source, json, check);
        Notices(root, source, json, check);
        FileIcons(root, source, json, check);
    }

    static void Events(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        ReapplyTests.Bench a = ReapplyTests.Prepare(root, source, "fix-events", json, false);
        ReapplyTests.WithForm(source, a.Fixture, form => {
            Label status = (Label)Field(form, "status");
            ReapplyTests.WaitFor(() => ReapplyTests.Events(a.State, Finished) >= 1 && !ReapplyTests.Running(form), 90);
            // An earlier build ignored shortcut events for ten seconds after every check.
            Try(check, "An app update that lands just after a check is still checked", () => {
                ReapplyTests.FakeMsiUpdate(a.Photo);
                return ReapplyTests.WaitFor(() => ReapplyTests.Themed(a, a.Photo) && !ReapplyTests.Running(form), 30);
            });
            ReapplyTests.WaitQuiet(form);
            Try(check, "An app update that lands while BetterIcon is busy is checked once it is done", () => {
                Call(form, "SetBusy", true, "Fixture operation...");
                try { ReapplyTests.FakeMsiUpdate(a.Photo); ReapplyTests.Pump(1.5); }
                finally { Call(form, "SetBusy", false, null); }
                return ReapplyTests.WaitFor(() => ReapplyTests.Themed(a, a.Photo) && !ReapplyTests.Running(form), 30);
            });
            ReapplyTests.WaitQuiet(form);
            Try(check, "A shortcut that stays in flux is checked less and less often, then left to its next change", () => {
                ResultItem stuck = Row(a.Photo, "InFlux", "CurrentUser", "0123", "Being updated. BetterIcon tries again later.");
                var due = new List<double?>();
                for (int i = 0; i < 5; i++) { SetField(form, "reconcileDue", null); Reply(form, stuck); due.Add(DueIn(form)); }
                SetField(form, "reconcileDue", null);
                Console.WriteLine("Retries after answers of in flux, in seconds: " + String.Join(", ", due.Select(value => value.HasValue ? value.Value.ToString("0") : "none")));
                return Near(due[0], 60) && Near(due[1], 120) && Near(due[2], 300) && Near(due[3], 900) && !due[4].HasValue;
            });
            Try(check, "A damaged record is reported even after another kind of read error was", () => {
                Reply(form, Row("", "Unreadable", "CurrentUser", "", "Cannot lock state directory 'fixture'. Another operation may be running, or the directory is not writable."));
                status.Text = "Marker";
                Reply(form, Row("", "Unreadable", "CurrentUser", "", "Cannot read the backup manifest. Nothing was changed. Invalid file digest."));
                return status.Text == "BetterIcon couldn't read its record of changed shortcuts (manifest.json). Nothing was changed.";
            });
            Try(check, "Open windows get no icon from a shared shortcut that somebody set back by hand and an update wrote since, but still that of a pin", () => {
                string shared = Path.Combine(a.Links, "Shared", "FilmCraft.lnk"); object catalog = Field(form, "catalog"); var apps = catalog.GetType().GetProperty("Apps"); object all = apps.GetValue(catalog, null);
                Reply(form, Row(shared, "Reverted", "AllUsers", "abcd", "Shows the app's own icon again. BetterIcon releases its record at the next administrator pass."));
                Func<string, string, string, AppEntry> entry = (shortcut, change, scope) => new AppEntry { Shortcut = shortcut, Change = change, AppliedIconScope = scope, Name = change + " " + scope };
                apps.SetValue(catalog, new[] { entry(shared, "Updated", "AllUsers"), entry(shared, "Updated", "CurrentUser"), entry(a.Photo, "Updated", "AllUsers"), entry(shared, "", "AllUsers") }, null);
                try { return String.Join(", ", ((IEnumerable<AppEntry>)typeof(LauncherForm).GetMethod("AppsWithWindowIcons", Instance).Invoke(form, null)).Select(app => app.Name)) == "Updated CurrentUser, Updated AllUsers,  AllUsers"; }
                finally { apps.SetValue(catalog, all, null); }
            });
            Try(check, "A shared shortcut set back by hand is written down once, not at every check", () => {
                string preferences = Path.Combine(a.State, "tray-preferences.json");
                string shared = Path.Combine(a.Links, "Shared", "PhotoCraft.lnk");
                ResultItem reverted = Row(shared, "Reverted", "AllUsers", "abcd", "Shows the app's own icon again. BetterIcon releases its record at the next administrator pass.");
                Reply(form, reverted);
                Preferences saved = json.Deserialize<Preferences>(File.ReadAllText(preferences));
                bool remembered = (saved.DefaultShortcuts ?? new string[0]).Contains(shared, StringComparer.OrdinalIgnoreCase);
                File.Delete(preferences);
                Reply(form, reverted);
                return remembered && !File.Exists(preferences);
            });
        });
    }

    static void Shared(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        ReapplyTests.Bench d = ReapplyTests.Prepare(root, source, "fix-shared", json, true);
        ReapplyTests.FakeMsiUpdate(d.Photo);
        ReapplyTests.WithForm(source, d.Fixture, form => {
            Label status = (Label)Field(form, "status");
            bool found = ReapplyTests.WaitFor(() => ReapplyTests.Events(d.State, Finished) >= 1 && !ReapplyTests.Running(form), 90);
            Control row = (Control)Field(form, "sharedActions");
            Try(check, "A hidden BetterIcon shows one balloon for each new set of shared shortcuts", () => {
                int first = ReapplyTests.Events(d.State, "Shared balloon");
                ReapplyTests.WaitQuiet(form);
                bool again = Offer(form, d, row);
                return found && first == 1 && again && ReapplyTests.Events(d.State, "Shared balloon") == 1;
            });
            Try(check, "Clicking a BetterIcon balloon opens Manage Icons", () => {
                typeof(NotifyIcon).GetMethod("OnBalloonTipClicked", Instance).Invoke(Field(form, "tray"), null);
                ReapplyTests.Pump(0.5);
                return form.Visible && ((TabControl)Field(form, "pages")).SelectedIndex == 1;
            });
            Try(check, "A shared pass that finds the shortcuts still being written says so and offers them again soon", () => {
                d.Fixture.ElevationProbe = "InFlux";
                if (!row.Visible && !Offer(form, d, row)) return false;
                List<string> texts = Watch(status, () => ClickShared(form));
                double? due = DueIn(form);
                return texts.Contains(SharedBusy) && status.Text == "The shared shortcuts are still being updated. BetterIcon will offer them again in a minute." && !row.Visible &&
                    due.HasValue && due.Value > 30 && due.Value <= 61;
            });
            Try(check, "A shared pass with nothing to write ends with a word on the status line", () => {
                d.Fixture.ElevationProbe = "None";
                if (!Offer(form, d, row)) return false;
                ClickShared(form);
                return status.Text == "The shared shortcuts need no change." && !row.Visible;
            });
            Try(check, "The shared action shows its busy text while it runs, then how many shortcuts got their icon, and ends what the Launcher's foot said of them", () => {
                d.Fixture.ElevationProbe = "Allow";
                if (!Offer(form, d, row)) return false;
                // The Launcher's foot still says that they stayed as they were.
                TabControl pages = (TabControl)Field(form, "pages"); pages.SelectedIndex = 0; Call(form, "TellLauncher", ChangeTexts.Refused, new[] { new AppRow { Key = "a", Name = "A", What = "why", Tip = "" } }); bool stands = Field(form, "launcherResult") != null; pages.SelectedIndex = 1;
                List<string> texts = Watch(status, () => ClickShared(form));
                return texts.Contains(SharedBusy) && status.Text == "Icon put back on 1 shared shortcut." && !row.Visible && MenuItem(form, "SharedReapplyItem") == null && stands && Field(form, "launcherResult") == null;
            });
            Try(check, "Looking for the installed apps again brings back the shared action that Not now hid", () => {
                if (!Offer(form, d, row)) return false;
                ClickLink(row.Controls.OfType<LinkLabel>().First(link => link.Name == "SharedReapplyNotNow"));
                bool hidden = !row.Visible;
                int finished = ReapplyTests.Events(d.State, Finished);
                Task refresh = (Task)Call(form, "RefreshInstalledApps");
                bool back = ReapplyTests.WaitFor(() => refresh.IsCompleted && ReapplyTests.Events(d.State, Finished) > finished && !ReapplyTests.Running(form) && row.Visible, 60);
                return hidden && back && MenuItem(form, "SharedReapplyItem") != null;
            });
            Try(check, "Nothing is offered for shared shortcuts while the original icons are in use, nor for one whose own icon was chosen", () => {
                ResultItem waits = Row(d.Photo, "NeedsAdministrator", "AllUsers", "abcd", ""); waits.Change = "Updated"; Preferences live = (Preferences)Field(form, "preferences"); string worn = live.AppliedTheme; string[] own = live.DefaultShortcuts;
                Func<bool> offered = () => { Reply(form, waits); return MenuItem(form, "SharedReapplyItem") != null; };
                try {
                    bool usual = offered(); live.DefaultShortcuts = new[] { d.Photo }; bool chosen = offered(); live.DefaultShortcuts = own; live.AppliedTheme = ThemeEntry.DefaultThemeId; bool none = offered();
                    return usual && !chosen && !none;
                }
                finally { live.DefaultShortcuts = own; live.AppliedTheme = worn; }
            });
            Try(check, "An Apply or a Restore that changed shared shortcuts takes the shared offer away until a check looks again", () => {
                if (!row.Visible && !Offer(form, d, row)) return false;
                SetField(form, "reconcileDue", null);
                Call(form, "SharedScopeChanged");
                double? due = DueIn(form);
                return !row.Visible && MenuItem(form, "SharedReapplyItem") == null && due.HasValue && due.Value <= 1;
            });
        });
    }

    static void Automatic(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        ReapplyTests.Bench e = ReapplyTests.Prepare(root, source, "fix-automatic", json, true);
        // Windows elevates without asking, and this time it refuses: the probe is left at its default.
        e.Fixture.SilentElevation = true;
        ReapplyTests.FakeMsiUpdate(e.Photo);
        string preferences = Path.Combine(e.State, "tray-preferences.json");
        ReapplyTests.WithForm(source, e.Fixture, form => {
            Label status = (Label)Field(form, "status");
            bool refused = ReapplyTests.WaitFor(() => ReapplyTests.ExactEvents(e.State, "Elevation requested (automatic)") >= 1 && !ReapplyTests.Running(form), 90);
            Try(check, "After Windows refuses the automatic shared pass, its switch on the Settings page shows it off for this session", () => {
                SettingsPage.Row automatic = SettingsPage.Find(form, "AutomaticSharedSetting");
                bool told = status.Text == "Windows didn't let BetterIcon put the shared icons back by itself. Choose Apply your icons to shared shortcuts... to try again.";
                bool shownOff = automatic != null && !automatic.Checked;
                int asks = ReapplyTests.ExactEvents(e.State, "Elevation requested (automatic)");
                ReapplyTests.WaitQuiet(form);
                int finished = ReapplyTests.Events(e.State, Finished);
                ReapplyTests.Overflow(form);
                bool again = ReapplyTests.WaitFor(() => ReapplyTests.Events(e.State, Finished) > finished && !ReapplyTests.Running(form), 30);
                return refused && told && shownOff && MenuItem(form, "SharedReapplyItem") != null && again && ReapplyTests.ExactEvents(e.State, "Elevation requested (automatic)") == asks;
            });
            Try(check, "Where Windows doesn't ask before it gives permission, no tooltip of the shared action says that it does", () => {
                ToolTip tips = (ToolTip)Field(form, "appearanceTips"); SettingsPage.Row row = SettingsPage.Find(form, "SharedShortcutsSetting"); LinkLabel link = ((Control)Field(form, "sharedActions")).Controls.OfType<LinkLabel>().First(part => part.Name == "SharedReapplyLink");
                string[] told = { MenuItem(form, "SharedReapplyItem").ToolTipText, tips.GetToolTip(link), link.AccessibleDescription, tips.GetToolTip(row.Control), row.Control.AccessibleDescription };
                Console.WriteLine("The shared action's tooltips: " + String.Join(" | ", told));
                return told.All(text => text == "Changes them at once. On this PC Windows gives permission without asking.");
            });
            ReapplyTests.WaitQuiet(form);
            // From here on another BetterIcon operation holds the shared records whenever the pass runs.
            e.Fixture.ElevationProbe = "Locked";
            int automaticAsks = ReapplyTests.ExactEvents(e.State, "Elevation requested (automatic)");
            Try(check, "One click on the automatic shared option turns it back on", () => {
                SettingsPage.Row automatic = SettingsPage.Find(form, "AutomaticSharedSetting");
                if (automatic == null) return false;
                automatic.PerformClick();
                Preferences saved = json.Deserialize<Preferences>(File.ReadAllText(preferences));
                SettingsPage.Row after = SettingsPage.Find(form, "AutomaticSharedSetting");
                return saved.AutoReapplyShared == true && !(bool)Field(form, "autoSharedOff") && after != null && after.Checked;
            });
            Try(check, "Another BetterIcon operation holding the shared records does not turn the automatic option off", () => {
                status.Text = "Marker";
                bool tried = ReapplyTests.WaitFor(() => ReapplyTests.ExactEvents(e.State, "Elevation requested (automatic)") > automaticAsks && !ReapplyTests.Running(form), 40);
                double? due = DueIn(form);
                return tried && !(bool)Field(form, "autoSharedOff") && status.Text == "Marker" && due.HasValue && due.Value > 30 && due.Value <= 61;
            });
        });
    }

    static void Notices(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        ReapplyTests.Bench n = ReapplyTests.Prepare(root, source, "fix-notices", json, false);
        string hive = FileIconHive(n.State);
        try {
            // A file icon someone else changed, and a read-only shortcut an update replaced, found by one check.
            WriteFileIconBackup(n.State, "Photocraft.Document", "\"C:\\fixture\\pack.ico\",0", new ProjectIconValue(), json);
            SetHive(hive, @"Photocraft.Document\DefaultIcon", @"C:\elsewhere\x.ico,0");
            ReapplyTests.FakeMsiUpdate(n.Photo);
            File.SetAttributes(n.Photo, FileAttributes.ReadOnly);
            ReapplyTests.WithForm(source, n.Fixture, form => {
                Label status = (Label)Field(form, "status");
                Try(check, "Notices of one check are shown together, so a refusal is not lost behind a file icon notice", () => {
                    bool done = ReapplyTests.WaitFor(() => ReapplyTests.Events(n.State, Finished) >= 1 && !ReapplyTests.Running(form), 90);
                    string tip = ((ToolTip)Field(form, "appearanceTips")).GetToolTip(status) ?? "";
                    return done && status.Text == Refused && tip.Contains(Refused) && tip.Contains(FilesChanged);
                });
            });
        }
        finally {
            if (File.Exists(n.Photo)) File.SetAttributes(n.Photo, FileAttributes.Normal);
            RemoveHive(hive);
        }
    }

    static void FileIcons(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        ReapplyTests.Bench f = ReapplyTests.Prepare(root, source, "fix-files", json, false);
        string hive = FileIconHive(f.State);
        const string applied = "\"C:\\fixture\\pack.ico\",0", own = @"C:\fixture\PhotoCraft\photocraft.exe,1";
        try {
            // An app installed for this account only registers its class in the user's own classes. Its update wrote
            // the app's own icon back, the value BetterIcon saved as the original.
            SetHive(hive, @"Photocraft.Document\shell\open\command", "\"C:\\fixture\\PhotoCraft\\photocraft.exe\" \"%1\"");
            SetHive(hive, @"Photocraft.Document\DefaultIcon", own);
            WriteFileIconBackup(f.State, "Photocraft.Document", applied, new ProjectIconValue { Text = own, Kind = RegistryValueKind.String, KeyExisted = true, ParentExisted = true }, json);
            ReapplyTests.WithForm(source, f.Fixture, form => {
                Label status = (Label)Field(form, "status");
                Try(check, "File icons that an update of an app installed for this account set back get the pack's icon again, and the status line says so", () => {
                    bool done = ReapplyTests.WaitFor(() => ReapplyTests.Events(f.State, Finished) >= 1 && !ReapplyTests.Running(form), 90);
                    return done && status.Text == "PhotoCraft files got their icons back after an update." && GetHive(hive, @"Photocraft.Document\DefaultIcon") == applied;
                });
                Try(check, "The status line's tooltip goes away with the notice it belongs to", () => {
                    ToolTip tips = (ToolTip)Field(form, "appearanceTips");
                    string details = "Fixture notice" + Environment.NewLine + "Second line";
                    Call(form, "ShowNotice", "Fixture notice", details);
                    bool shown = tips.GetToolTip(status) == details;
                    Call(form, "SetBusy", true, "Fixture operation...");
                    string during = tips.GetToolTip(status);
                    Call(form, "SetBusy", false, null);
                    return shown && String.IsNullOrEmpty(during);
                });
                ReapplyTests.WaitQuiet(form);
                Try(check, "A shortcut set back to the app's own icon by hand is reported on the status line", () => {
                    int seen = ReapplyTests.Events(f.State, Finished);
                    BetterIcon.Windows.ShellLink.SetIcon(f.Photo, Path.Combine(root, "LaunchProbe.exe"));
                    File.SetLastWriteTimeUtc(f.Photo, DateTime.UtcNow.AddMinutes(-1));
                    bool done = ReapplyTests.WaitFor(() => ReapplyTests.Events(f.State, Finished) > seen && !ReapplyTests.Running(form), 40);
                    return done && status.Text == "PhotoCraft's shortcut shows its own icon again. BetterIcon now treats it as restored.";
                });
            });
        }
        finally { RemoveHive(hive); }

        // A record that was cut short costs only its own file type.
        ReapplyTests.Bench d = ReapplyTests.Prepare(root, source, "fix-files-damaged", json, false);
        string second = FileIconHive(d.State), record = Path.Combine(d.State, "project-file-icons", "SoundCraft.Session.json");
        const string sound = @"C:\fixture\SoundCraft\soundcraft.exe,1", back = "PhotoCraft files got their icons back after an update.", unread = "BetterIcon can't read its record of the original icon for SoundCraft files, so it leaves that icon as it is.";
        try {
            SetHive(second, @"Photocraft.Document\shell\open\command", "\"C:\\fixture\\PhotoCraft\\photocraft.exe\" \"%1\"");
            SetHive(second, @"Photocraft.Document\DefaultIcon", own);
            SetHive(second, @"SoundCraft.Session\shell\open\command", "\"C:\\fixture\\SoundCraft\\soundcraft.exe\" \"%1\"");
            SetHive(second, @"SoundCraft.Session\DefaultIcon", sound);
            foreach (string target in new[] { "Photocraft.Document", "SoundCraft.Session" })
                WriteFileIconBackup(d.State, target, applied, new ProjectIconValue { Text = target == "SoundCraft.Session" ? sound : own, Kind = RegistryValueKind.String, KeyExisted = true, ParentExisted = true }, json);
            byte[] cut = File.ReadAllBytes(record).Take(40).ToArray(); File.WriteAllBytes(record, cut);
            ReapplyTests.WithForm(source, d.Fixture, form => {
                Label status = (Label)Field(form, "status");
                Func<string> tip = () => ((ToolTip)Field(form, "appearanceTips")).GetToolTip(status) ?? "";
                Try(check, "A damaged record of a file icon leaves that icon alone and is named, and the other file icons come back after an update", () => {
                    bool done = ReapplyTests.WaitFor(() => ReapplyTests.Events(d.State, Finished) >= 1 && !ReapplyTests.Running(form), 90);
                    return done && status.Text == back && tip().Contains(back) && tip().Contains(unread) && GetHive(second, @"Photocraft.Document\DefaultIcon") == applied &&
                        GetHive(second, @"SoundCraft.Session\DefaultIcon") == sound && File.ReadAllBytes(record).SequenceEqual(cut);
                });
                ReapplyTests.WaitQuiet(form);
                Try(check, "It is named once, not at every check", () => {
                    int seen = ReapplyTests.Events(d.State, Finished); SetHive(second, @"Photocraft.Document\DefaultIcon", own);
                    ReapplyTests.Overflow(form);
                    return ReapplyTests.WaitFor(() => ReapplyTests.Events(d.State, Finished) > seen && !ReapplyTests.Running(form), 40) && GetHive(second, @"Photocraft.Document\DefaultIcon") == applied && !tip().Contains(unread);
                });
            });
        }
        finally { RemoveHive(second); }
    }
}
