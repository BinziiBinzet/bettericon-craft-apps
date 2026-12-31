// Icons beyond ArtCraft's apps: off until the user turns it on in Settings, and then for the apps they add there. The
// shortcuts are copies of the fixture's own, which open only a probe.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BetterIcon.Tray;
using BetterIcon.Windows;
using Microsoft.Win32;

static class BeyondTests
{
    const string Roodini = "PhotoCraft with Roodini", RoodiniKey = "photocraftwithroodini";
    static object Field(LauncherForm form, string name) { return AppUpdateTests.Field(form, name); }
    static object Call(LauncherForm form, string name, params object[] arguments) { return AppUpdateTests.Call(form, name, arguments); }
    static LauncherTile Tile(LauncherForm form, string name) { return ((ListView)Field(form, "apps")).Items.Cast<LauncherTile>().FirstOrDefault(tile => tile.Text == name); }
    static string AppOf(LauncherForm form, string name) { LauncherTile tile = Tile(form, name); return tile == null ? null : tile.Entry.Application; }
    static bool Offered(LauncherForm form, string row) { return (bool)Call(form, "AppSettingOffered", row); }
    static string IconOf(string shortcut) { return ShellLink.Read(shortcut).IconPath ?? ""; }
    static IEnumerable<string> Words(Control control) { return new[] { control.Text ?? "" }.Concat(control.Controls.Cast<Control>().SelectMany(Words)); }
    // The line under Apps you added on the Settings page, with the part of it that is a link in brackets.
    static string AddedLine(LauncherForm form)
    {
        LinkLabel line = (LinkLabel)SettingsPage.Any(form, "AddedAppsSetting").Hint; LinkArea area = line.LinkArea;
        return area.Length == 0 ? line.Text : line.Text.Substring(0, area.Start) + "[" + line.Text.Substring(area.Start, area.Length) + "]" + line.Text.Substring(area.Start + area.Length);
    }
    // What a step does once the window is free again, with the question it asks on the way answered.
    // The words the question showed go into seen.
    static async Task Step(LauncherForm form, Func<Task> action, string question = null, bool yes = true, List<string> seen = null)
    {
        Task work = null;
        form.BeginInvoke(new Action(() => { work = action(); }));
        for (DateTime end = DateTime.UtcNow.AddSeconds(120); (work == null || !work.IsCompleted) && DateTime.UtcNow < end; await Task.Delay(40)) {
            Form asked = question == null ? null : Application.OpenForms.Cast<Form>().FirstOrDefault(open => open.Text == question && open.Visible);
            if (asked != null && seen != null) seen.AddRange(Words(asked));
            if (asked != null) asked.DialogResult = yes ? DialogResult.OK : DialogResult.Cancel;
        }
        if (work == null || !work.IsCompleted) throw new Exception("A step did not end: " + (question ?? "no question"));
        await work;
        // An icon chosen on the Launcher is on its way then, and so may be a reading of the apps.
        await AppUpdateTests.Until(() => !(bool)Field(form, "busy") && !QueueTests.Waits(form) && !QueueTests.Looks(form), 60);
    }
    // A click, and the dialog it opens handled by the check.
    static async Task Handle(LauncherForm form, Action click, string question, Action<Form> answer)
    {
        bool answered = false, clicked = false; Exception failure = null;
        form.BeginInvoke(new Action(() => { try { click(); } catch (Exception error) { failure = error; } clicked = true; }));
        for (DateTime end = DateTime.UtcNow.AddSeconds(60); !(answered && clicked && !(bool)Field(form, "busy")) && failure == null; await Task.Delay(40)) {
            if (DateTime.UtcNow > end) throw new Exception("No answer to " + question);
            // The window that adds an app reads them once it is open.
            Form asked = answered ? null : Application.OpenForms.Cast<Form>().FirstOrDefault(open => open.Text == question && open.Visible && !open.Controls.Find("AddAppEmpty", true).Any(line => line.Text == BeyondTexts.Reading));
            if (asked != null) { answered = true; answer(asked); }
        }
        if (failure != null) throw failure;
        await Task.Delay(100);
    }
    static void Link(string path, string target, string arguments = null, string icon = null)
    {
        Type type = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(type);
        object link = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
        link.GetType().InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { target });
        if (arguments != null) link.GetType().InvokeMember("Arguments", BindingFlags.SetProperty, null, link, new object[] { arguments });
        if (icon != null) link.GetType().InvokeMember("IconLocation", BindingFlags.SetProperty, null, link, new object[] { icon });
        link.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
        System.Runtime.InteropServices.Marshal.FinalReleaseComObject(link); System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
    }
    // Another icon on a shortcut that is there.
    internal static void Dress(string path, string icon) { LinkInfo link = ShellLink.Read(path); Link(path, link.Target, link.Arguments, icon); }
    internal static string Digest(string path)
    {
        using (FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
    }
    static string Picture(string folder, string name, Color color)
    {
        string path = Path.Combine(folder, name);
        using (Bitmap image = new Bitmap(256, 256)) {
            using (Graphics graphics = Graphics.FromImage(image)) graphics.Clear(color);
            image.Save(path, ImageFormat.Png);
        }
        return path;
    }

    // What is begun on the Launcher ends there: its foot tells how it went, in the shortcut's place, and Show lists what was
    // left as it is.
    public static void Foot(string root, string source, Action<bool, string> check)
    {
        FixtureConfig fixture = AppUpdateTests.Fixture(root, "beyond-foot", null);
        string links = fixture.ShortcutDirectory[0], program = Path.Combine(Environment.SystemDirectory, "notepad.exe"), blender = Path.Combine(links, "Blender.lnk"), signIn = Path.Combine(links, "Startup", "Blender.lnk");
        foreach (string app in new[] { "PhotoCraft", "FilmCraft", Roodini }) File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(links, app + ".lnk"));
        Directory.CreateDirectory(Path.GetDirectoryName(signIn)); Link(blender, program); Link(signIn, program, "--background");
        string red = Picture(root, "foot-red.png", Color.Firebrick), green = Picture(root, "foot-green.png", Color.SeaGreen);
        File.WriteAllText(Path.Combine(fixture.StateDirectory, "tray-preferences.json"), AppUpdateTests.Json.Serialize(new Preferences { Hotkey = new HotkeySettings { Enabled = false }, BeyondArtCraft = true, CustomApps = new[] { "Blender" },
            IconSize = 48, LauncherWindowSize = new Size(1000, 640) }));
        AppUpdateTests.Session(source, fixture, false, async form => {
            LinkLabel link = (LinkLabel)Field(form, "launcherShortcut"); Label status = (Label)Field(form, "status"); ListView grid = (ListView)Field(form, "apps"); TabControl pages = (TabControl)Field(form, "pages");
            ContextMenuStrip iconMenu = (ContextMenuStrip)Field(form, "iconMenu"); ToolTip tips = (ToolTip)Field(form, "appearanceTips"); System.Windows.Forms.Timer timer = (System.Windows.Forms.Timer)Field(form, "launcherResultTimer");
            AppUpdateTests.Set(form, "trayAnchor", (Point?)Screen.PrimaryScreen.WorkingArea.Location);
            form.ShowManager(); form.TopMost = true; pages.SelectedIndex = 0; await AppUpdateTests.Until(() => AppOf(form, "Blender") == "blender", 60);
            string shortcut = link.Text;
            // The foot's text, with the part of it that is a link in brackets.
            Func<string> foot = () => link.LinkArea.Length == 0 ? link.Text : link.Text.Substring(0, link.LinkArea.Start) + "[" + link.Text.Substring(link.LinkArea.Start, link.LinkArea.Length) + "]" + link.Text.Substring(link.LinkArea.Start + link.LinkArea.Length);
            Action<string, string> menu = (name, item) => {
                Rectangle spot = Tile(form, name).GetBounds(ItemBoundsPortion.Icon);
                Call(form, "ShowIconMenu", grid, (Point?)new Point(spot.Left + spot.Width / 2, spot.Top + spot.Height / 2));
                iconMenu.Close(); ((ToolStripMenuItem)Field(form, item)).PerformClick();
            };

            // The pack an icon will be saved in, as the file dialog's title says it, and the one it is saved in then.
            Func<bool, string> title = applies => (string)Call(form, "IconPickerTitle", "blender", applies);
            Func<ThemeEntry> selected = () => (ThemeEntry)typeof(LauncherForm).GetProperty("SelectedTheme", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form, null);
            List<string> packs = new List<string>(); string titleNow = title(true);
            ThemeEntry published = ((ComboBox)Field(form, "themes")).Items.OfType<ThemeEntry>().First(pack => !pack.Managed && !pack.IsDefault && !pack.NeedsDownload); string copy = published.PackTitle + " custom";
            Func<Task> edit = async () => {
                Call(form, "ReloadPacks", published.Id, null); if (!await AppUpdateTests.Until(() => !(bool)Field(form, "busy") && selected().Id == published.Id, 60)) packs.Add(selected().Id + " is chosen");
                string said = title(false); await Step(form, () => (Task)Call(form, "ChangeAppIcon", Tile(form, "Blender").Entry, red)); packs.Add(said + " > " + selected().Name);
            };
            await edit(); await edit(); string own = title(false), plural = (string)Call(form, "IconPickerTitle", "thumbs", false);
            // An icon chosen on a tile: how many shortcuts have it, and not that Apply icons is still to be pressed.
            List<string> lines = new List<string>(); status.TextChanged += delegate { lines.Add(status.Text); };
            await Step(form, () => (Task)Call(form, "ChangeAppIconAndApply", Tile(form, "Blender").Entry, red, true));
            string both = String.Format(BeyondTexts.AppliedMany, "Blender", 2);
            check(foot() == both && status.Text == both && tips.GetToolTip(link) == both && pages.SelectedIndex == 0 && timer.Enabled && lines.Contains("Changing the icon of Blender...") && !lines.Any(line => line.Contains("Choose Apply icons")),
                "An icon chosen on a tile ends with a line at the Launcher's foot that says how many shortcuts have it (" + foot() + "; " + String.Join(" | ", lines) + ")");
            string applied = ((ThemeEntry)Call(form, "AppliedTheme")).Name;
            check(titleNow == "Change Blender's icon now (saved in " + applied + ")" && title(true) == titleNow && plural.EndsWith("s' icon in " + copy + " (2)", StringComparison.Ordinal) &&
                packs.SequenceEqual(new[] { "Edit Blender's icon in " + copy + " > " + copy, "Edit Blender's icon in " + copy + " (2) > " + copy + " (2)" }) && own == "Edit Blender's icon in " + copy + " (2)",
                "The file dialog's title names the app and the pack in which the icon is saved then (" + titleNow + "; " + String.Join("; ", packs) + "; " + own + "; " + plural + ")");

            // One of its shortcuts got another icon from someone else meanwhile: it is left as it is, and Show says which and why.
            Link(signIn, program, "--background", Path.Combine(Environment.SystemDirectory, "shell32.dll") + ",3"); Call(form, "SetFilter", "ble");
            await Step(form, () => (Task)Call(form, "ChangeAppIconAndApply", Tile(form, "Blender").Entry, green, true));
            string some = String.Format(BeyondTexts.AppliedOne, "Blender") + " 1 shortcut was left as it is.", wanted = some + " \u00b7 [Show]"; string told = foot(); bool waits = !timer.Enabled;
            object left = Field(form, "launcherLeft"); Call(form, "SetFilter", "blen"); string typed = foot(); Call(form, "SetFilter", ""); string after = foot(); form.Hide(); form.ShowManager(); await Task.Delay(100); string reopened = foot();
            check(told == wanted && status.Text == some && waits && typed.StartsWith("Apps matching", StringComparison.Ordinal) && after == wanted && reopened == wanted && link.TabStop && tips.GetToolTip(link).StartsWith(some, StringComparison.Ordinal) && tips.GetToolTip(link).Length > some.Length,
                "Where a shortcut was left as it is, the line offers Show, also while letters are typed. It stands back behind the next letter and stays until it is used (" + told + " / " + typed + " / " + after + " / " + reopened + ")");
            string[] rows = null; string note = null, behind = null;
            Func<Task> show = () => Handle(form, () => typeof(LinkLabel).GetMethod("OnLinkClicked", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(link, new object[] { new LinkLabelLinkClickedEventArgs(link.Links[0]) }), ChangeTexts.LeftTitle, dialog => {
                ListView list = Part<ListView>(dialog, "AppListRows"); rows = list.Items.Cast<ListViewItem>().Select(item => item.Text + ": " + item.SubItems[1].Text).ToArray(); behind = list.Items[0].ToolTipText;
                note = Part<Label>(dialog, "AppListNote").Text; ((Button)dialog.CancelButton).PerformClick();
            });
            await show();
            check(rows != null && rows.SequenceEqual(new[] { "Blender: 1 shortcut stays: changed outside BetterIcon" }) && behind.Contains(signIn + " \u00B7 changed outside BetterIcon") && behind.Contains(blender) && note == some && foot() == "[" + shortcut + "]" && grid.Focused,
                "Show lists the app with the reason, and its shortcuts in the tooltip, and the Launcher's shortcut is back after it (" + (rows == null ? "no rows" : String.Join(" / ", rows)) + "; " + behind + "; " + foot() + ")");
            string[] first = rows; rows = null; Call(form, "SetFilter", "ble"); Call(form, "TellLauncher", some, left); await show(); string letters = foot(); Call(form, "SetFilter", "");
            check(rows != null && rows.SequenceEqual(first) && letters.StartsWith("Apps matching", StringComparison.Ordinal) && foot() == "[" + shortcut + "]", "Show opens the list while letters are typed as well, and they show again after it (" + letters + "; " + foot() + ")");

            // Restore from the pack preview of Manage Icons, given up: that is no result of the Launcher's.
            pages.SelectedIndex = 1; Application.DoEvents(); status.Text = "";
            ListView preview = (ListView)Field(form, "packPreview"); preview.Items.Cast<ListViewItem>().First(item => item.Tag as string == "blender" || (item.Tag is AppEntry && ((AppEntry)item.Tag).Application == "blender")).Selected = true;
            Call(form, "ShowIconMenu", preview, (Point?)null); iconMenu.Close(); ToolStripMenuItem restore = (ToolStripMenuItem)Field(form, "restoreIconDefault"); bool offered = restore.Enabled;
            await Handle(form, () => restore.PerformClick(), ChangeTexts.RestoreTitle, dialog => dialog.DialogResult = DialogResult.Cancel); string there = status.Text;
            pages.SelectedIndex = 0; Application.DoEvents();
            check(offered && there == "" && foot() == "[" + shortcut + "]", "A Restore that was given up in Manage Icons is nothing to tell, there or at the Launcher's foot (" + there + ", " + foot() + ")");
            // From a tile it asks nothing, and its result stands at the foot, with Show for the shortcut that somebody changed.
            bool asked = false; System.Windows.Forms.Timer look = new System.Windows.Forms.Timer { Interval = 20 }; look.Tick += delegate { asked |= Application.OpenForms.Count > 1; }; look.Start();
            menu("Blender", "restoreIconDefault"); await AppUpdateTests.Until(() => !QueueTests.Waits(form), 60); look.Stop(); string restored = foot(); Call(form, "ForgetResult", true);
            check(!asked && restored == "Blender has its own icon back. 1 shortcut was left as it is. \u00b7 [Show]" && !IconOf(blender).StartsWith(fixture.StateDirectory, StringComparison.OrdinalIgnoreCase) && foot() == "[" + shortcut + "]", "Restore from a tile asks nothing, and its result stands at the Launcher's foot (" + asked + ", " + restored + ")");

            // Add app... from the Launcher's own menu, while letters are typed: the new tile shows and has the keys.
            Call(form, "SetFilter", "zz"); Call(form, "ShowIconMenu", grid, (Point?)new Point(grid.ClientSize.Width - 6, grid.ClientSize.Height - 6)); ((ContextMenuStrip)Field(form, "launcherMenu")).Close();
            await Handle(form, () => ((ToolStripMenuItem)Field(form, "launcherAddApp")).PerformClick(), BeyondTexts.AddTitle, dialog => {
                dialog.Controls.Find("AddAppSearch", true).Single().Text = Roodini; ((Button)dialog.Controls.Find("AddAppAccept", true).Single()).PerformClick();
            });
            await AppUpdateTests.Until(() => AppOf(form, Roodini) == RoodiniKey && foot() != "[" + shortcut + "]", 60);
            check(foot() == String.Format(BeyondTexts.Added, Roodini) && grid.Focused && grid.SelectedItems.Count == 1 && grid.SelectedItems[0].Text == Roodini && grid.ClientRectangle.Contains(grid.SelectedItems[0].GetBounds(ItemBoundsPortion.Icon)) && grid.Items.Count == 4,
                "An app added from the Launcher is told at its foot, and its tile is in view with the keys on it (" + foot() + "; " + (grid.SelectedItems.Count == 1 ? grid.SelectedItems[0].Text : "nothing") + " of " + grid.Items.Count + ")");
            await Handle(form, () => menu(Roodini, "removeFromBetterIcon"), BeyondTexts.RemoveTitle, dialog => dialog.DialogResult = DialogResult.OK);
            await AppUpdateTests.Until(() => AppOf(form, Roodini) == "PhotoCraft", 60);
            check(foot() == String.Format(BeyondTexts.Removed, Roodini) && pages.SelectedIndex == 0, "So is one that was removed there (" + foot() + ")");
            return false;
        });
    }

    public static void Run(string root, string source, Action<bool, string> check)
    {
        check(ArtCraftApps.CustomKey(Roodini) == RoodiniKey && ArtCraftApps.CustomKey("7-Zip File Manager") == "app7zipfilemanager" && ArtCraftApps.CustomKey("Notepad++") == "notepad" &&
            ArtCraftApps.CustomKey("BLENDER") == ArtCraftApps.CustomKey("blender") && ArtCraftApps.CustomKey("") == null && ArtCraftApps.CustomKey(" Blender") == null && ArtCraftApps.CustomKey("\u5FAE\u4FE1") == "u5faeu4fe1" && ArtCraftApps.CustomKey("!!!") == null &&
            ArtCraftApps.CustomKey(new string('a', 41)) == null && ArtCraftApps.CustomKey("Tab\tbed") == null && ArtCraftApps.CustomKey(new string('A', 40)) == new string('a', 40),
            "An added app's key is its name's letters and digits in lower case, with app before a digit; a name without any goes by its other characters, and one with more than 40, or with neither, is no app's");

        FixtureConfig fixture = AppUpdateTests.Fixture(root, "beyond", null);
        string links = fixture.ShortcutDirectory[0], saved = Path.Combine(fixture.StateDirectory, "tray-preferences.json");
        foreach (string app in new[] { "PhotoCraft", "FilmCraft", Roodini, "Uninstall Blender" }) File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(links, app + ".lnk"));
        string roodini = Path.Combine(links, Roodini + ".lnk"), photo = Path.Combine(links, "PhotoCraft.lnk"), blender = Path.Combine(links, "Blender.lnk");
        // Blender's shortcut starts a program of its own with no arguments. Nothing here opens it.
        string program = Path.Combine(Environment.SystemDirectory, "notepad.exe");
        Link(blender, program);
        // Blender also starts at sign-in, from a Startup shortcut with an argument of its own, as Arke does.
        string signIn = Path.Combine(links, "Startup", "Blender.lnk");
        Directory.CreateDirectory(Path.GetDirectoryName(signIn));
        Link(signIn, program, "--background");
        string red = Picture(root, "beyond-red.png", Color.Firebrick), green = Picture(root, "beyond-green.png", Color.SeaGreen);
        // A shortcut that is neither on the Desktop nor in the Start menu.
        string elsewhere = Path.Combine(root, "Beyond Elsewhere.lnk");
        File.Copy(Path.Combine(root, "PhotoCraft.lnk"), elsewhere, true);

        AppUpdateTests.Session(source, fixture, false, async form => {
            Preferences live = (Preferences)Field(form, "preferences"); Label status = (Label)Field(form, "status");
            ContextMenuStrip iconMenu = (ContextMenuStrip)Field(form, "iconMenu"); ListView grid = (ListView)Field(form, "apps");
            ToolStripMenuItem remove = (ToolStripMenuItem)Field(form, "removeFromBetterIcon"), restore = (ToolStripMenuItem)Field(form, "restoreIconDefault");
            AppUpdateTests.Set(form, "trayAnchor", (Point?)Screen.PrimaryScreen.WorkingArea.Location);
            form.ShowManager(); form.TopMost = true; ((TabControl)Field(form, "pages")).SelectedIndex = 0; await Task.Delay(200);

            // The Launcher's empty space: a point no tile covers.
            ContextMenuStrip launcherMenu = (ContextMenuStrip)Field(form, "launcherMenu");
            Point empty = new Point(grid.ClientSize.Width - 6, grid.ClientSize.Height - 6);
            Func<string> rightClickEmpty = () => {
                Call(form, "ShowIconMenu", grid, (Point?)empty);
                string seen = (launcherMenu.Visible ? "menu " + String.Join("|", launcherMenu.Items.Cast<ToolStripItem>().Select(entry => entry.Text + (entry.Enabled ? "" : " (off)"))) : "no menu") + (iconMenu.Visible ? ", tile menu" : "");
                launcherMenu.Close(); iconMenu.Close();
                return seen;
            };
            string offEmpty = rightClickEmpty();

            // Off, as every copy starts.
            string asked = (string)await (Task<string>)Call(form, "AddApp", roodini);
            check(!live.BeyondArtCraft && live.CustomApps.Length == 0 && AppOf(form, Roodini) == "PhotoCraft" && Tile(form, "Blender") == null && ArtCraftApps.Custom.Length == 0 &&
                Offered(form, "BeyondArtCraftSetting") && !Offered(form, "AddedAppsSetting") && ((Control)Field(form, "beyondSwitch")).Enabled &&
                !((ToggleSwitch)Field(form, "beyondSwitch")).Checked && asked == BeyondTexts.SettingOff && live.CustomApps.Length == 0,
                "Until it is turned on, BetterIcon knows ArtCraft's apps alone: Settings has the switch and no section, another program has no tile, and no app can be added (" + AppOf(form, Roodini) + ", " + asked + ")");

            // On: the section, and what can be added.
            await Step(form, () => (Task)Call(form, "ToggleBeyond"));
            string[] offered = ((List<KeyValuePair<string, string>>)Call(form, "AppCandidates")).Select(pair => pair.Key).ToArray();
            check(live.BeyondArtCraft && File.ReadAllText(saved).Contains("\"BeyondArtCraft\":true") && Offered(form, "AddedAppsSetting") && AddedLine(form) == "None yet." &&
                ((ToggleSwitch)Field(form, "beyondSwitch")).Checked && status.Text == BeyondTexts.TurnedOn && offered.SequenceEqual(new[] { "Blender", Roodini }),
                "Turned on, Settings shows the section, and the apps to add are the shortcuts that are no app of BetterIcon's yet, without uninstallers (" + String.Join(", ", offered) + "; " + status.Text + ")");
            // Expanded packs are in the lists only while the setting is on. One is on this PC, and is the chosen one when the
            // setting goes off. The packs are put beside the fixture's own, as the worker gives them, the published expanded ones
            // among them.
            ThemeEntry[] bundled = (ThemeEntry[])Field(form, "bundledThemes"); int published = bundled.Count(theme => theme.Expanded);
            ComboBox themes = (ComboBox)Field(form, "themes");
            string chosenBefore = ((ThemeEntry)themes.SelectedItem).Id, ink = "Craft-Icons-Checks/Ink Expanded";
            Func<string, bool, ThemeEntry> expandedPack = (style, download) => new ThemeEntry { Id = "Craft-Icons-Checks/" + style + " Expanded", Name = style + " Expanded", Pack = "Craft-Icons-Checks", Author = "Checks", Expanded = true,
                NeedsDownload = download, Downloaded = !download, IconCount = 1, Icons = download ? new ThemeIcon[0] : new[] { new ThemeIcon { Application = "PhotoCraft", Path = red, PreviewPath = red } },
                FileIcons = new Dictionary<string, string>(), AppFileIcons = new Dictionary<string, string>(), UnlistedFileIconApps = new string[0], LeftOut = new LeftOutItem[0],
                BeyondIcons = new Dictionary<string, string> { { "krita", download ? "" : red } }, BeyondFileIcons = new Dictionary<string, string>() };
            AppUpdateTests.Set(form, "bundledThemes", bundled.Concat(new[] { expandedPack("Ink", false), expandedPack("Pop", true) }).ToArray());
            // What the lists hold, the chosen pack, the saved choice, the number Settings gives and Setup's offer to download all.
            Func<string> lists = () => themes.Items.OfType<ThemeEntry>().Count(theme => theme.Expanded) + " " + ((ThemeEntry)themes.SelectedItem).Id + " " + live.Theme + " " +
                (((ThemeEntry[])Call(form, "ListableThemes")).Length - bundled.Length) + " " + ((List<string>)Call(form, "SetupPackIds", new SetupDownloadRequest { AppPacks = true, FilePacks = true })).Count(id => id.EndsWith(" Expanded", StringComparison.Ordinal));
            Call(form, "ReloadPacks", ink, null); await AppUpdateTests.Until(() => !(bool)Field(form, "busy"), 60);
            string listedOn = lists();
            await Step(form, () => (Task)Call(form, "ToggleBeyond"));
            string listedOff = lists(), savedChoice = File.ReadAllText(saved).Contains("\"Theme\":\"" + ink + "\"") ? "saved" : "lost", another = ((ThemeEntry)themes.SelectedItem).Id;
            await Step(form, () => (Task)Call(form, "ToggleBeyond"));
            string listedAgain = lists();
            AppUpdateTests.Set(form, "bundledThemes", bundled); Call(form, "ReloadPacks", chosenBefore, null); await AppUpdateTests.Until(() => !(bool)Field(form, "busy"), 60);
            string label = String.Join("|", Words((Control)Field(form, "beyondSwitch").GetType().GetProperty("Parent").GetValue(Field(form, "beyondSwitch"), null))), more = ((ToolTip)Field(form, "appearanceTips")).GetToolTip((Control)Field(form, "beyondSwitch"));
            check(label.Contains("Apps you add, and the expanded icon packs.") && more.Contains("An expanded pack downloads when you choose it: do that once while online to use it offline."), "The setting's line says what it is for, and its tooltip that an expanded pack is downloaded when it is first chosen (" + label + "; " + more + ")");
            check(listedOn == published + 2 + " " + ink + " " + ink + " 2 0" && listedAgain == listedOn && listedOff == "0 " + another + " " + ink + " " + -published + " 0" && another != ink && savedChoice == "saved" && BeyondTexts.Setting == "Customize icons beyond ArtCraft?" && label.Contains(BeyondTexts.Setting),
                "Expanded packs are in the lists only while the setting is on, and a chosen one is chosen again when it is back on (" + listedOn + " | " + listedOff + " | " + savedChoice + " | " + listedAgain + " | " + label + ")");
            string onEmpty = rightClickEmpty();
            ToolStripMenuItem launcherAdd = (ToolStripMenuItem)Field(form, "launcherAddApp");
            check(grid.GetItemAt(empty.X, empty.Y) == null && offEmpty == "no menu" && onEmpty == "menu " + BeyondTexts.AddButton && launcherAdd.ToolTipText == BeyondTexts.AddTip,
                "A right-click on the Launcher's empty space offers Add app... while apps beyond ArtCraft are on, and nothing while they are off (" + offEmpty + " | " + onEmpty + ")");

            // Adding.
            string added = (string)await (Task<string>)Call(form, "AddApp", roodini);
            await AppUpdateTests.Until(() => AppOf(form, Roodini) == RoodiniKey, 60);
            string again = (string)await (Task<string>)Call(form, "AddApp", roodini), own = (string)await (Task<string>)Call(form, "AddApp", photo);
            string away = (string)await (Task<string>)Call(form, "AddApp", elsewhere);
            check(added == null && AppOf(form, Roodini) == RoodiniKey && AppOf(form, "PhotoCraft") == "PhotoCraft" && live.CustomApps.SequenceEqual(new[] { Roodini }) && ArtCraftApps.Custom.SequenceEqual(new[] { Roodini }) &&
                File.ReadAllText(saved).Contains(Roodini) && AddedLine(form) == "1 app. [Show]" && again == String.Format(BeyondTexts.AlreadyAdded, Roodini) && own == String.Format(BeyondTexts.AlreadyArtCraft, "PhotoCraft") &&
                away == BeyondTexts.Elsewhere && PackLibrary.Applications.Contains(RoodiniKey),
                "An added app is an app of its own from then on, by its whole name: PhotoCraft with Roodini is no longer PhotoCraft. An app that is added, an ArtCraft app and a shortcut kept elsewhere are refused (" + added + " | " + again + " | " + own + " | " + away + ")");

            // Its tile's menu.
            LauncherTile tile = Tile(form, Roodini);
            Rectangle spot = tile.GetBounds(ItemBoundsPortion.Icon);
            Call(form, "ShowIconMenu", grid, (Point?)new Point(spot.Left + spot.Width / 2, spot.Top + spot.Height / 2));
            bool mine = remove.Visible && remove.Enabled && restore.Text == "Restore original icon" && ((ToolStripMenuItem)Field(form, "chooseAppIcon")).Enabled;
            iconMenu.Close();
            spot = Tile(form, "FilmCraft").GetBounds(ItemBoundsPortion.Icon);
            Call(form, "ShowIconMenu", grid, (Point?)new Point(spot.Left + spot.Width / 2, spot.Top + spot.Height / 2));
            bool theirs = !remove.Visible && restore.Text == "Restore ArtCraft default";
            iconMenu.Close();
            check(mine && theirs, "An added app's tile offers Remove from BetterIcon and its original icon; an ArtCraft app's does not (" + mine + ", " + theirs + ")");

            // An icon chosen on the tile goes onto that app's shortcut at once, and onto no other.
            string before = IconOf(roodini), photoBefore = IconOf(photo);
            await Step(form, () => (Task)Call(form, "ChangeAppIconAndApply", Tile(form, Roodini).Entry, red, true));
            string after = IconOf(roodini);
            ThemeEntry applied = (ThemeEntry)Call(form, "AppliedTheme");
            check(after != before && after.StartsWith(fixture.StateDirectory, StringComparison.OrdinalIgnoreCase) && after.IndexOf("photocraftwithroodini", StringComparison.OrdinalIgnoreCase) >= 0 && IconOf(photo) == photoBefore &&
                status.Text == String.Format(BeyondTexts.AppliedOne, Roodini) && applied != null && applied.Managed && applied.Icons.Any(icon => icon.Application == RoodiniKey) &&
                live.AppliedArtwork != null && live.AppliedArtwork.ContainsKey(RoodiniKey),
                "An icon chosen on a Launcher tile is on that app's shortcut at once, in a pack of the user's own that the Launcher then shows, and no other shortcut changes (" + status.Text + ")");

            // A second choice goes into the same pack.
            await Step(form, () => (Task)Call(form, "ChangeAppIconAndApply", Tile(form, "FilmCraft").Entry, green, true));
            ThemeEntry second = (ThemeEntry)Call(form, "AppliedTheme");
            check(second != null && second.LibraryId == applied.LibraryId && second.Icons.Select(icon => icon.Application).OrderBy(app => app, StringComparer.Ordinal).SequenceEqual(new[] { "FilmCraft", RoodiniKey }) &&
                IconOf(Path.Combine(links, "FilmCraft.lnk")).StartsWith(fixture.StateDirectory, StringComparison.OrdinalIgnoreCase) && IconOf(roodini) == after && IconOf(photo) == photoBefore,
                "The next icon chosen on a tile joins the first in the same pack, and each is on its own app's shortcut (" + status.Text + ")");

            // An edit of the applied pack in Manage Icons is not applied. A tile's Change icon now still saves in that pack, which
            // keeps the edit, and only its own app's shortcut and tile change.
            Call(form, "ReloadPacks", second.Id, null); await Step(form, () => (Task)Call(form, "ChangeAppIcon", Tile(form, "PhotoCraft").Entry, green));
            ThemeEntry changed = (ThemeEntry)typeof(LauncherForm).GetProperty("SelectedTheme", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form, null);
            bool lost = (ThemeEntry)Call(form, "AppliedTheme") == null;
            await Step(form, () => (Task)Call(form, "ChangeAppIconAndApply", Tile(form, Roodini).Entry, green, true));
            ThemeEntry third = (ThemeEntry)Call(form, "AppliedTheme");
            string photoTile = ((KeyValuePair<string, int>)Call(form, "TileArtwork", Tile(form, "PhotoCraft").Entry, ((AppEntry[])Call(form, "OrderedLauncherEntries")), third, false)).Key;
            check(changed != null && changed.LibraryId == applied.LibraryId && lost && third != null && third.LibraryId == applied.LibraryId &&
                third.Icons.Select(icon => icon.Application).OrderBy(app => app, StringComparer.Ordinal).SequenceEqual(new[] { "FilmCraft", "PhotoCraft", RoodiniKey }) &&
                IconOf(roodini) != after && IconOf(photo) == photoBefore && live.AppliedArtwork["PhotoCraft"] == "" &&
                !photoTile.StartsWith(fixture.StateDirectory, StringComparison.OrdinalIgnoreCase),
                "After the applied pack is edited, a tile's Change icon now saves in that same pack and keeps the edit; the edited app's shortcut and tile keep the icon they have (" + lost + ", " + photoTile + ")");
            after = IconOf(roodini);

            // Removing asks, says that nothing is uninstalled, and gives the shortcut its own icon back.
            await Step(form, () => (Task)Call(form, "RemoveAddedApp", RoodiniKey, true), BeyondTexts.RemoveTitle, false);
            bool kept = live.CustomApps.Length == 1 && IconOf(roodini) == after;
            await Step(form, () => (Task)Call(form, "RemoveAddedApp", RoodiniKey, true), BeyondTexts.RemoveTitle, true);
            await AppUpdateTests.Until(() => AppOf(form, Roodini) == "PhotoCraft", 60);
            check(kept && BeyondTexts.RemoveQuestion.Contains("does not uninstall") && live.CustomApps.Length == 0 && ArtCraftApps.Custom.Length == 0 && IconOf(roodini) == before && File.Exists(roodini) &&
                AppOf(form, Roodini) == "PhotoCraft" && status.Text == String.Format(BeyondTexts.Removed, Roodini) && AddedLine(form) == "None yet." &&
                IconOf(Path.Combine(links, "FilmCraft.lnk")).StartsWith(fixture.StateDirectory, StringComparison.OrdinalIgnoreCase),
                "Remove from BetterIcon asks first, uninstalls nothing, and gives the app's shortcut the icon it came with; the other apps keep theirs (" + kept + ", " + status.Text + ")");

            // Turning it off gives every added app its own icon back, and remembers the apps.
            string addedBlender = (string)await (Task<string>)Call(form, "AddApp", blender);
            await AppUpdateTests.Until(() => AppOf(form, "Blender") == "blender", 60);
            LauncherTile[] blenders = grid.Items.Cast<LauncherTile>().Where(shown => shown.Entry.Application == "blender").ToArray();
            int shortcuts = ((Catalog)Field(form, "catalog")).Apps.Count(entry => entry.Application == "blender");
            check(shortcuts == 2 && blenders.Length == 1 && String.Equals(blenders[0].Entry.Shortcut, blender, StringComparison.OrdinalIgnoreCase),
                "An added app that also starts at sign-in has one tile, which opens it by its other shortcut (" + shortcuts + " shortcuts, tiles: " + String.Join(", ", blenders.Select(shown => shown.Entry.Shortcut)) + ")");
            string plain = IconOf(blender), plainSignIn = IconOf(signIn);
            await Step(form, () => (Task)Call(form, "ChangeAppIconAndApply", Tile(form, "Blender").Entry, red, true));
            string dressed = IconOf(blender);
            bool dressedBoth = dressed != plain && IconOf(signIn) == dressed;
            List<string> before2 = new List<string>(); await Step(form, () => (Task)Call(form, "ToggleBeyond"), BeyondTexts.OffTitle, false, before2);
            bool stays = live.BeyondArtCraft && IconOf(blender) == dressed && before2.Contains("Turn off icons beyond ArtCraft?\r\n\r\nBetterIcon gives Blender, and the files it opens, their own icons back. Nothing is uninstalled, and BetterIcon remembers it for when you turn this on again.");
            await Step(form, () => (Task)Call(form, "ToggleBeyond"), BeyondTexts.OffTitle, true);
            await AppUpdateTests.Until(() => Tile(form, "Blender") == null, 60);
            check(addedBlender == null && dressedBoth && IconOf(signIn) == plainSignIn && stays && !live.BeyondArtCraft && live.CustomApps.SequenceEqual(new[] { "Blender" }) && ArtCraftApps.Custom.Length == 0 && IconOf(blender) == plain &&
                Tile(form, "Blender") == null && !Offered(form, "AddedAppsSetting") && status.Text == BeyondTexts.TurnedOff,
                "Turned off again, each added app has its own icon back, on the shortcut that starts it at sign-in too, and leaves the Launcher, and BetterIcon remembers it for the next time (" + dressedBoth + ", " + stays + ", " + status.Text + ")");
            await Step(form, () => (Task)Call(form, "ToggleBeyond"));
            await AppUpdateTests.Until(() => AppOf(form, "Blender") == "blender", 60);
            check(live.BeyondArtCraft && AppOf(form, "Blender") == "blender" && status.Text == BeyondTexts.TurnedOnWith && IconOf(blender) == plain,
                "Turned on once more, the remembered app is back with its own icon until a pack is applied (" + status.Text + ")");

            // A pack's art for apps beyond ArtCraft's is in its Beyond folder, under each app's key. Blender is added here;
            // PhotoCraft with Roodini and an app with a Chinese name are not, and their art stays with the pack.
            const string Chinese = "u5faeu4fe1"; string[] others = { RoodiniKey, Chinese }; Func<IEnumerable<string>, string[]> sorted = keys => keys.OrderBy(key => key, StringComparer.Ordinal).ToArray();
            PackLibrary library = (PackLibrary)Field(form, "library");
            string folder = Path.Combine(root, "Beyond pack"), zip = Path.Combine(root, "beyond-pack.zip");
            Directory.CreateDirectory(Path.Combine(folder, "Beyond"));
            File.Copy(green, Path.Combine(folder, "PhotoCraft.png"), true); File.Copy(red, Path.Combine(folder, "Beyond", "Blender.png"), true);
            File.Copy(red, Path.Combine(folder, "Beyond", "PhotoCraft with Roodini.png"), true); File.Copy(red, Path.Combine(folder, "Beyond", "\u5FAE\u4FE1.png"), true);
            // Art for all the files an app opens is in FileTypes, under the app's key and "files".
            Directory.CreateDirectory(Path.Combine(folder, "FileTypes"));
            File.Copy(green, Path.Combine(folder, "FileTypes", "Blender-files.png"), true); File.Copy(green, Path.Combine(folder, "FileTypes", RoodiniKey + "_files.png"), true);
            ThemeEntry pack = library.Import(folder);
            string record = File.ReadAllText(Path.Combine(fixture.StateDirectory, "packs", "library.json"));
            string details = (string)typeof(LauncherForm).GetMethod("PackDetails", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { pack });
            if (File.Exists(zip)) File.Delete(zip);
            library.Export(pack, zip);
            string[] entries;
            using (ZipArchive archive = ZipFile.OpenRead(zip)) entries = archive.Entries.Select(entry => entry.FullName).OrderBy(name => name, StringComparer.Ordinal).ToArray();
            check(pack.Icons.Select(icon => icon.Application).OrderBy(app => app, StringComparer.Ordinal).SequenceEqual(new[] { "PhotoCraft", "blender" }) && sorted(pack.BeyondIcons.Keys).SequenceEqual(others) &&
                record.Contains("\"MoreIcons\":{") && record.Contains("\"blender\":\"blender.png\"") && record.Contains("\"" + RoodiniKey + "\":\"" + RoodiniKey + ".png\"") && details == "The pack has 1 icon for ArtCraft's apps and 3 for other apps." &&
                pack.UnlistedFileIcons.Keys.SequenceEqual(new[] { "blender" }) && pack.BeyondFileIcons.Keys.SequenceEqual(new[] { RoodiniKey }) && record.Contains("\"MoreUnlistedFileIcons\":{") && record.Contains("\"blender\":\"blender-files.png\"") &&
                entries.SequenceEqual(new[] { "Beyond/blender.png", "Beyond/" + RoodiniKey + ".png", "Beyond/" + Chinese + ".png", "FileTypes/blender-files.png", "FileTypes/" + RoodiniKey + "-files.png", "PhotoCraft.png", "bettericon-pack.json" }),
                "A pack keeps art for other apps in its Beyond folder, and for their files in FileTypes, where earlier versions do not look: an added app's is its own, another's stays with the pack, and the pack says how many it has (" + details + "; " + String.Join(", ", entries) + ")");

            // An edit of the pack keeps what it has for apps that are not added here.
            ThemeEntry edited = library.ReplaceAppIcon(pack, "PhotoCraft", red);
            check(edited.LibraryId == pack.LibraryId && edited.Id != pack.Id && sorted(edited.BeyondIcons.Keys).SequenceEqual(others) && edited.BeyondFileIcons.Keys.SequenceEqual(new[] { RoodiniKey }) &&
                edited.Icons.Length == 2 && edited.UnlistedFileIcons.ContainsKey("blender"),
                "Changing one icon of a pack keeps its art for the apps that are not added on this PC");
            pack = edited;

            // An added app's file types are the ones its own program opens, also when its Startup shortcut starts that with an
            // argument. Its art for them reaches those and no type that Windows runs, and goes when the app leaves BetterIcon.
            Dictionary<string, string> programs = (Dictionary<string, string>)Call(form, "AddedPrograms");
            string classes = @"Software\BetterIcon-Fixtures\beyond-" + Guid.NewGuid().ToString("N"), records = Path.Combine(root, "beyond-file-icons");
            string planned = "", written = null, gone = "unset"; int back = -1;
            try {
                using (RegistryKey hive = Registry.CurrentUser.CreateSubKey(classes)) {
                    foreach (string[] type in new[] { new[] { ".blend", "blenderfile" }, new[] { ".blend1", "blenderfile" }, new[] { ".cmd", "blenderscript" }, new[] { ".roo", "roodinifile" } }) using (RegistryKey extension = hive.CreateSubKey(type[0])) extension.SetValue("", type[1]);
                    foreach (string id in new[] { "blenderfile", "blenderscript" }) using (RegistryKey command = hive.CreateSubKey(id + @"\shell\open\command")) command.SetValue("", "\"" + program + "\" \"%1\"");
                    using (RegistryKey command = hive.CreateSubKey(@"roodinifile\shell\open\command")) command.SetValue("", "\"" + Path.Combine(Environment.SystemDirectory, "write.exe") + "\" \"%1\"");
                    ProjectIconStore store = new ProjectIconStore(records, hive, hive, null, false, programs);
                    Dictionary<string, string> none = new Dictionary<string, string>(), art = new Dictionary<string, string> { { "blender", green } };
                    List<ProjectIconChange> plan = store.Review(none, none, art, false);
                    planned = String.Join("|", plan.Select(row => row.Target + " " + row.Extensions + " " + row.Application + " " + row.Unlisted + " " + row.CanChange));
                    store.Commit(none, none, art, false, plan);
                    using (RegistryKey icon = hive.OpenSubKey(@"blenderfile\DefaultIcon")) written = icon == null ? null : icon.GetValue("") as string;
                    back = store.RestoreUnlisted("blender");
                    using (RegistryKey icon = hive.OpenSubKey(@"blenderfile\DefaultIcon")) gone = icon == null ? null : icon.GetValue("") as string;
                }
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(classes, false); }
            check(programs.Count == 1 && programs.Values.Single() == "blender" && String.Equals(programs.Keys.Single(), program, StringComparison.OrdinalIgnoreCase) && planned == "blenderfile .blend, .blend1 blender True True" &&
                written == green && back == 1 && gone == null,
                "An added app's art for its files goes to the file types its own program opens, not to one Windows runs nor to another program's, and Remove gives them back (" + programs.Count + "; " + planned + "; " + written + "; " + back + ")");

            // Applying such a pack offers the apps it has art for that are on this PC. Not now is remembered.
            Task<bool> offer = null;
            await Step(form, () => offer = (Task<bool>)Call(form, "OfferBeyondApps", pack), BeyondTexts.OfferTitle, false);
            bool declined = !offer.Result && live.CustomApps.SequenceEqual(new[] { "Blender" });
            await Step(form, () => offer = (Task<bool>)Call(form, "OfferBeyondApps", pack), BeyondTexts.OfferTitle, true);
            bool quiet = !offer.Result && live.CustomApps.SequenceEqual(new[] { "Blender" });
            ((HashSet<string>)Field(form, "declinedBeyond")).Clear();
            await Step(form, () => offer = (Task<bool>)Call(form, "OfferBeyondApps", pack), BeyondTexts.OfferTitle, true);
            await AppUpdateTests.Until(() => AppOf(form, Roodini) == RoodiniKey, 60);
            ThemeEntry now = library.VisibleThemes(new ThemeEntry[0]).Single(theme => theme.LibraryId == pack.LibraryId);
            // PhotoCraft with Roodini starts a program with arguments, which is no program of its own: it has no file types.
            Dictionary<string, string> both = (Dictionary<string, string>)Call(form, "AddedPrograms");
            check(declined && quiet && offer.Result && live.CustomApps.SequenceEqual(new[] { "Blender", Roodini }) && AppOf(form, Roodini) == RoodiniKey && now.BeyondIcons.Keys.SequenceEqual(new[] { Chinese }) && now.BeyondFileIcons.Count == 0 &&
                now.Icons.Any(icon => icon.Application == RoodiniKey) && now.UnlistedFileIcons.ContainsKey(RoodiniKey) && BeyondTexts.OfferOne.Contains("Add {1} to BetterIcon") && both.Values.SequenceEqual(new[] { "blender" }),
                "A pack with an icon for an app on this PC offers to add the app, changes nothing on Not now and does not ask again, and on yes the app is added and the art is its own (" + declined + ", " + quiet + ", " + offer.Result + ")");

            // A program file that no shortcut starts gets a shortcut in the Start menu, named for the program, and is added by
            // it. A program a shortcut already starts is that shortcut's app, and a file that is no program is refused.
            string charmap = Path.Combine(Environment.SystemDirectory, "charmap.exe");
            string mapName = (string)typeof(LauncherForm).GetMethod("ProgramName", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { charmap });
            string mapLink = Path.Combine(links, mapName + ".lnk"), mapKey = ArtCraftApps.CustomKey(mapName);
            bool noLink = !File.Exists(mapLink);
            string byProgram = (string)await (Task<string>)Call(form, "AddApp", charmap);
            await AppUpdateTests.Until(() => AppOf(form, mapName) == mapKey, 60);
            string madeStatus = status.Text;
            LinkInfo madeLink = File.Exists(mapLink) ? ShellLink.Read(mapLink) : null;
            string twice = (string)await (Task<string>)Call(form, "AddApp", charmap);
            string started = (string)await (Task<string>)Call(form, "AddApp", program);
            string picture = (string)await (Task<string>)Call(form, "AddApp", red);
            AddedApp mapApp = live.AddedApps.Single(app => app.Name == mapName);
            string[] named = Directory.GetFiles(links, "*.lnk").Select(Path.GetFileNameWithoutExtension).Where(file => file.StartsWith(mapName, StringComparison.OrdinalIgnoreCase)).ToArray();
            // The file as BetterIcon wrote it, known by its digest. Nothing goes into the list of paths that 1.41 deletes by.
            bool madeNow = mapApp.Made != null && mapApp.Made.Path == mapLink && mapApp.Made.Digest == Digest(mapLink) && live.MadeShortcuts.Length == 0 && Directory.GetFiles(links, "*.tmp").Length == 0;
            check(noLink && mapKey != null && byProgram == null && AppOf(form, mapName) == mapKey && madeLink != null && String.Equals(madeLink.Target, charmap, StringComparison.OrdinalIgnoreCase) && madeLink.Arguments == "" &&
                madeNow && live.CustomApps.Contains(mapName) && File.ReadAllText(saved).Contains(mapApp.Made.Digest) && madeStatus == String.Format(BeyondTexts.AddedMade, mapName) &&
                twice == String.Format(BeyondTexts.AlreadyAdded, mapName) && named.Length == 1 && started == String.Format(BeyondTexts.AlreadyAdded, "Blender") &&
                picture == String.Format(BeyondTexts.NotAProgram, Path.GetFileName(red)),
                "A program file with no shortcut is added by a shortcut BetterIcon makes for it in the Start menu, named for the program; a program a shortcut already starts is that shortcut's app, and a picture is refused (" +
                mapName + " | " + byProgram + " | " + madeStatus + " | " + twice + " | " + started + " | " + picture + " | " + String.Join(", ", named) + ")");

            // Removing it deletes the shortcut BetterIcon made, and says so first.
            List<string> question = new List<string>();
            await Step(form, () => (Task)Call(form, "RemoveAddedApp", mapKey, true), BeyondTexts.RemoveTitle, true, question);
            await AppUpdateTests.Until(() => Tile(form, mapName) == null, 60);
            string removeMade = String.Format(BeyondTexts.RemoveMade, mapLink).Trim();
            check(!File.Exists(mapLink) && live.MadeShortcuts.Length == 0 && !live.AddedApps.Any(app => app.Name == mapName) && !live.CustomApps.Contains(mapName) && Tile(form, mapName) == null && status.Text == String.Format(BeyondTexts.RemovedMade, mapName) &&
                question.Any(words => words.Contains(removeMade)) && removeMade.Contains(mapLink) && question.Contains(BeyondTexts.RemoveYes) && question.Contains(BeyondTexts.RemoveKeep) && question.Contains(BeyondTexts.Cancel) && File.Exists(blender) && File.Exists(roodini),
                "Removing an app added by its program file deletes the shortcut BetterIcon made for it, and the question says so, with its path; other shortcuts stay (" + status.Text + ")");
            return false;
        });
    }

    // ---- Whose shortcut it is ------------------------------------------------------------------------------------------
    static T Part<T>(Control form, string name) where T : Control { return (T)form.Controls.Find(name, true).FirstOrDefault(); }
    static object Shared(string name, params object[] arguments) { return typeof(LauncherForm).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, arguments); }
    // A step with whatever it asks on the way: answer gets each window it opens, again and again until that closes.
    static async Task Talk(LauncherForm form, Func<Task> action, Action<Form> answer)
    {
        Task work = null;
        form.BeginInvoke(new Action(() => { work = action(); }));
        for (DateTime end = DateTime.UtcNow.AddSeconds(120); (work == null || !work.IsCompleted) && DateTime.UtcNow < end; await Task.Delay(40))
            foreach (Form asked in Application.OpenForms.Cast<Form>().Where(open => open != form && open.Visible && open.DialogResult == DialogResult.None).ToArray()) answer(asked);
        if (work == null || !work.IsCompleted) throw new Exception("A step did not end: " + String.Join(", ", Application.OpenForms.Cast<Form>().Select(open => open.Text)));
        await work;
        await AppUpdateTests.Until(() => !(bool)Field(form, "busy") && !QueueTests.Waits(form) && !QueueTests.Looks(form), 60);
    }
    static async Task<string> Add(LauncherForm form, string path)
    {
        string problem = await (Task<string>)Call(form, "AddApp", path);
        await AppUpdateTests.Until(() => !(bool)Field(form, "busy"), 60);
        return problem;
    }
    static Task Choose(LauncherForm form, LauncherTile tile, string picture) { return Step(form, () => (Task)Call(form, "ChangeAppIconAndApply", tile.Entry, picture, true)); }
    static Task Refresh(LauncherForm form) { return Step(form, () => (Task)Call(form, "RefreshInstalledApps")); }
    static string Tiles(LauncherForm form) { return String.Join("|", ((ListView)Field(form, "apps")).Items.Cast<LauncherTile>().Select(tile => tile.Text + " " + tile.Entry.Application).OrderBy(name => name, StringComparer.Ordinal)); }
    static LauncherTile TileAt(LauncherForm form, string shortcut) { return ((ListView)Field(form, "apps")).Items.Cast<LauncherTile>().FirstOrDefault(tile => String.Equals(tile.Entry.Shortcut, shortcut, StringComparison.OrdinalIgnoreCase)); }
    static AddedApp Record(LauncherForm form, string key) { return ((Preferences)Field(form, "preferences")).AddedApps.FirstOrDefault(app => app.Key == key); }
    static string ProgramsOf(AddedApp app) { return app == null ? "no record" : app.Programs == null ? "not known" : String.Join("|", app.Programs.Select(program => Path.GetFileName(Path.GetDirectoryName(program.Target)) + "\\" + Path.GetFileName(program.Target) + (program.Arguments == "" ? "" : " " + program.Arguments))); }
    // The records are from before the update that a check now looks at.
    static async Task<ResultItem[]> Reapply(LauncherForm form, FixtureConfig fixture) { File.SetLastWriteTimeUtc(Path.Combine(fixture.StateDirectory, "manifest.json"), DateTime.UtcNow.AddMinutes(-10)); return (await ((WorkerClient)Field(form, "worker")).Run(new WorkerRequest { Action = "Reapply", Scope = "CurrentUser", ThemeNew = true }, false)).Results; }
    static async Task<string> Planned(LauncherForm form)
    {
        WorkerReply reply = await ((WorkerClient)Field(form, "worker")).Run(new WorkerRequest { Action = "Preview", Scope = "CurrentUser", Theme = ((ThemeEntry)Call(form, "AppliedTheme")).Id }, false);
        return String.Join("|", reply.Plan.Select(item => Path.GetFileNameWithoutExtension(item.Shortcut) + " " + item.Application + " " + item.Status).OrderBy(name => name, StringComparer.Ordinal));
    }
    static bool Dressed(FixtureConfig fixture, string shortcut) { return IconOf(shortcut).StartsWith(fixture.StateDirectory, StringComparison.OrdinalIgnoreCase); }
    // A look at shortcuts that a worker may be writing at that moment.
    static Task<bool> Until(Func<bool> look, int seconds)
    {
        return AppUpdateTests.Until(() => {
            try { return look(); }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (System.Runtime.InteropServices.ExternalException) { return false; }
        }, seconds);
    }
    // A program that nothing here starts: the probe under another name.
    static string Program(string root, params string[] path)
    {
        string file = Path.Combine(new[] { root, "beyond programs" }.Concat(path).ToArray());
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        if (!File.Exists(file)) File.Copy(Path.Combine(root, "LaunchProbe.exe"), file);
        return file;
    }
    static string Shortcut(FixtureConfig fixture, string name, string target, string arguments = null)
    {
        string path = Path.Combine(fixture.ShortcutDirectory[0], name + ".lnk");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        // Windows Script Host can't write a name with letters of another script.
        if (arguments == null) ShellLink.Create(path, target, null); else Link(path, target, arguments);
        return path;
    }
    static FixtureConfig Settings(string root, string name, Dictionary<string, object> settings)
    {
        FixtureConfig fixture = AppUpdateTests.Fixture(root, name, null);
        settings["IconSize"] = 48; settings["Hotkey"] = new { Enabled = false }; settings["BeyondArtCraft"] = true;
        File.WriteAllText(Path.Combine(fixture.StateDirectory, "tray-preferences.json"), AppUpdateTests.Json.Serialize(settings));
        return fixture;
    }

    // Notepad++ and Notepad have the same letters and are two programs.
    public static void Twins(string root, string source, Action<bool, string> check)
    {
        FixtureConfig fixture = Settings(root, "twins", new Dictionary<string, object>());
        string plus = Shortcut(fixture, "Notepad++", Program(root, "Notepad++", "notepad++.exe")), plain = Shortcut(fixture, "Notepad", Program(root, "Windows", "notepad.exe"));
        string plainOwn = Digest(plain), red = Picture(root, "twins-red.png", Color.Firebrick), green = Picture(root, "twins-green.png", Color.SeaGreen);
        AppUpdateTests.Session(source, fixture, true, async form => {
            Preferences live = (Preferences)Field(form, "preferences"); Label status = (Label)Field(form, "status");
            string offered = String.Join("|", ((List<KeyValuePair<string, string>>)Call(form, "AppCandidates")).Select(pair => pair.Key));
            string added = await Add(form, plus), one = Tiles(form), left = String.Join("|", ((List<KeyValuePair<string, string>>)Call(form, "AppCandidates")).Select(pair => pair.Key));
            await Choose(form, Tile(form, "Notepad++"), red);
            bool chosen = Dressed(fixture, plus) && Digest(plain) == plainOwn;
            string plan = await Planned(form);
            ReapplyTests.FakeMsiUpdate(plus); ReapplyTests.FakeMsiUpdate(plain); string rewritten = Digest(plain);
            string again = String.Join("|", (await Reapply(form, fixture)).Select(row => Path.GetFileNameWithoutExtension(row.Shortcut) + " " + row.Status));
            check(offered == "Notepad|Notepad++" && added == null && one == "Notepad++ notepad" && left == "Notepad" && chosen && plan == "Notepad++ notepad Ready" && again == "Notepad++ Reapplied" && Dressed(fixture, plus) && Digest(plain) == rewritten &&
                ProgramsOf(Record(form, "notepad")) == "Notepad++\\notepad++.exe" && Record(form, "notepad").Others.Length == 1,
                "Only the program the user added is the app: with Notepad++ added, Notepad has no tile, can still be added, and no icon chosen, applied or put back after an update reaches it (" + offered + "; " + one + "; " + left + "; " + chosen + "; " + plan + "; " + again + ")");
            plainOwn = rewritten;

            // The file types: those that Notepad++ opens are its own, and those of a program in a folder named Notepad are not.
            string classes = @"Software\BetterIcon-Fixtures\twins-" + Guid.NewGuid().ToString("N"), files; Dictionary<string, string> none = new Dictionary<string, string>();
            try {
                using (RegistryKey hive = Registry.CurrentUser.CreateSubKey(classes)) {
                    foreach (string[] type in new[] { new[] { ".plainnote", "plainfile", Program(root, "Notepad", "notepad.exe") }, new[] { ".plusnote", "plusfile", Program(root, "Notepad++", "notepad++.exe") } }) {
                        using (RegistryKey extension = hive.CreateSubKey(type[0])) extension.SetValue("", type[1]);
                        foreach (string opener in new[] { type[1], "Applications\\" + Path.GetFileName(type[2]) }) using (RegistryKey command = hive.CreateSubKey(opener + @"\shell\open\command")) command.SetValue("", "\"" + type[2] + "\" \"%1\"");
                    }
                    files = String.Join("|", new ProjectIconStore(Path.Combine(root, "twins-file-icons"), hive, hive, null, false, (Dictionary<string, string>)Call(form, "AddedPrograms")).Review(none, none, new Dictionary<string, string> { { "notepad", green } }, false).Select(row => row.Target + " " + row.Extensions + " " + row.Application));
                }
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(classes, false); }
            check(files == "plusfile .plusnote notepad", "An added app's art for its files goes to the types its own program opens, not to those of another program with its name in a folder of that name (" + files + ")");

            // The other one as an app of its own, with its own icon.
            string second = await Add(form, plain), two = Tiles(form); AddedApp other = Record(form, "notepadalso2");
            await Choose(form, Tile(form, "Notepad"), green);
            ThemeEntry pack = (ThemeEntry)Call(form, "AppliedTheme"); string icons = String.Join("|", pack.Icons.Select(icon => icon.Application).OrderBy(key => key, StringComparer.Ordinal));
            bool own = Dressed(fixture, plain) && Dressed(fixture, plus) && IconOf(plain) != IconOf(plus) && IconOf(plain).Contains("notepadalso2");
            string refused = await Add(form, plain);
            check(second == null && two == "Notepad notepadalso2|Notepad++ notepad" && other != null && other.Name == "Notepad" && ProgramsOf(other) == "Windows\\notepad.exe" && icons == "notepad|notepadalso2" && own &&
                live.CustomApps.SequenceEqual(new[] { "Notepad++", "Notepad" }) && refused == String.Format(BeyondTexts.AlreadyAdded, "Notepad") && await Planned(form) == "Notepad notepadalso2 Ready|Notepad++ notepad Ready",
                "The other program can be added too, as an app of its own under its own name, and each has its own icon (" + second + "; " + two + "; " + icons + "; " + own + "; " + refused + ")");
            // The icons that their open windows are to have, by the program.
            string windows;
            using (RunningTaskbarIcons running = new RunningTaskbarIcons()) {
                running.Update(((Catalog)Field(form, "catalog")).Apps);
                Dictionary<string, string> desired = (Dictionary<string, string>)typeof(RunningTaskbarIcons).GetField("desired", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(running);
                windows = String.Join("|", desired.Select(pair => Path.GetFileName(pair.Key) + " " + (String.Equals(pair.Value, IconOf(Path.GetFileName(pair.Key) == "notepad.exe" ? plain : plus), StringComparison.OrdinalIgnoreCase) ? "its own" : pair.Value)).OrderBy(name => name, StringComparer.Ordinal));
            }
            check(windows == "notepad++.exe its own|notepad.exe its own", "The open windows of both programs get the icon of their own app (" + windows + ")");
            return false;
        });
        // After a restart both are what they were. Removing one leaves the other alone.
        AppUpdateTests.Session(source, fixture, true, async form => {
            Preferences live = (Preferences)Field(form, "preferences"); Label status = (Label)Field(form, "status");
            string both = Tiles(form), plainIcon = IconOf(plain); bool kept = Dressed(fixture, plain) && Dressed(fixture, plus);
            List<string> asked = new List<string>();
            await Step(form, () => (Task)Call(form, "RemoveAddedApp", "notepad", true), BeyondTexts.RemoveTitle, true, asked);
            check(both == "Notepad notepadalso2|Notepad++ notepad" && kept && asked.Any(words => words.StartsWith("Remove Notepad++ from", StringComparison.Ordinal)) && Tiles(form) == "Notepad notepadalso2" && status.Text == String.Format(BeyondTexts.Removed, "Notepad++") &&
                IconOf(plus) == "" && IconOf(plain) == plainIcon && plainIcon.Contains("notepadalso2") && live.AddedApps.Length == 1 && live.CustomApps.SequenceEqual(new[] { "Notepad" }),
                "After a restart each is still its own program's app, and removing one gives only its own shortcut its icon back (" + both + "; " + kept + "; " + Tiles(form) + "; " + status.Text + ")");

            // Names that differ only in a sign, in a letter of another script or in nothing, and two web apps and scripts. With one
            // of each pair added, the other has no tile and can be added.
            string browser = Program(root, "Browser", "chrome_proxy.exe"), python = Program(root, "Python", "pythonw.exe"), studio = Program(root, "Studio", "studio.exe");
            string[][] pairs = { new[] { Shortcut(fixture, "Studio Preview", Program(root, "Preview 1", "studio.exe")), Shortcut(fixture, "Studio-Preview", Program(root, "Preview 2", "studio.exe")) },
                new[] { Shortcut(fixture, "Studio", studio), Shortcut(fixture, "Studio \u03A9", Program(root, "Omega", "studio.exe")) }, new[] { Shortcut(fixture, "One\\Tool", Program(root, "Tool 1", "tool.exe")), Shortcut(fixture, "Two\\Tool", Program(root, "Tool 2", "tool.exe")) },
                new[] { Shortcut(fixture, "One\\Mail", browser, "--app-id=abc"), Shortcut(fixture, "Two\\Mail", browser, "--app-id=xyz") }, new[] { Shortcut(fixture, "One\\Script", python, "C:\\a.py"), Shortcut(fixture, "Two\\Script", python, "C:\\b.py") } };
            Dictionary<string, string> plainIcons = pairs.SelectMany(pair => pair).ToDictionary(shortcut => shortcut, Digest);
            Action<IEnumerable<string>> add = shortcuts => {
                live.AddedApps = new AddedApp[0]; live.CustomApps = new string[0];
                foreach (ProgramShortcut link in shortcuts.Select(ProgramShortcut.Read)) Call(form, "KeepAddedApp", null, new AddedApp { Name = link.Name, Programs = AddedRecords.Programs(new[] { link }) });
            };
            Func<string, string> owner = shortcut => { LauncherTile tile = TileAt(form, shortcut); return tile == null ? "none" : tile.Entry.Application; };
            add(pairs.Select(pair => pair[0])); await Refresh(form);
            HashSet<string> rows = new HashSet<string>(((List<KeyValuePair<string, string>>)Call(form, "AppCandidates")).Select(row => row.Value), StringComparer.OrdinalIgnoreCase);
            string wrong = String.Join(", ", pairs.Where(pair => owner(pair[0]) == "none" || owner(pair[1]) != "none" || rows.Contains(pair[0]) || !rows.Contains(pair[1])).Select(pair => pair[1]));
            add(pairs.SelectMany(pair => pair)); await Refresh(form);
            string apps = String.Join(" ", pairs.SelectMany(pair => pair).Select(owner));
            // The two web apps start the same program.
            string mail = pairs[3][1]; await Choose(form, TileAt(form, mail), red);
            string changed = String.Join(", ", plainIcons.Keys.Where(one => Digest(one) != plainIcons[one])); await Step(form, () => (Task)Call(form, "RemoveAddedApp", "mailalso2", false));
            check(wrong == "" && apps == "studiopreview studiopreviewalso2 studio studioalso2 tool toolalso2 mail mailalso2 script scriptalso2" && changed == mail && plainIcons.Keys.All(one => Digest(one) == plainIcons[one]) &&
                owner(mail) == "none" && owner(pairs[3][0]) == "mail" && live.AddedApps.Length == 9,
                "Two programs that share a name or its letters are two apps, be they names, folders, web apps or scripts, and one gets an icon and is removed without the other (" + wrong + "; " + apps + "; " + changed + "; " + live.AddedApps.Length + ")");
            return false;
        });
    }
    // What 1.39 to 1.41 left behind: settings that hold the names alone, and each app's icon on every shortcut with its letters,
    // whatever program that starts (programs). Returns how many shortcuts got one.
    static int AsEarlier(string root, string source, FixtureConfig fixture, string[] names, string[][] programs, Dictionary<string, object> settings)
    {
        string red = Picture(root, "earlier-red.png", Color.Firebrick), folder = Path.Combine(root, "earlier pack " + Path.GetFileName(Path.GetDirectoryName(fixture.StateDirectory)));
        Directory.CreateDirectory(Path.Combine(folder, "Beyond"));
        foreach (string name in names) File.Copy(red, Path.Combine(folder, "Beyond", name + ".png"), true);
        ArtCraftApps.UseAdded(names.Zip(programs, (name, files) => new AddedApp { Key = ArtCraftApps.CustomKey(name), Name = name, Programs = files.Select(file => new AddedProgram { Target = file, Arguments = "" }).ToArray() }));
        ThemeEntry pack = new PackLibrary(Path.Combine(fixture.StateDirectory, "packs")).Import(folder);
        WorkerClient client = new WorkerClient(source, fixture);
        PlanItem[] plan = client.Run(new WorkerRequest { Action = "Preview", Theme = pack.Id, Scope = "CurrentUser" }, false).Result.Plan;
        int applied = client.Run(new WorkerRequest { Action = "Apply", Theme = pack.Id, Scope = "CurrentUser", ExpectedPlan = plan }, false).Result.Results.Count(row => row.Status == "Applied");
        ArtCraftApps.UseAdded(null);
        settings["IconSize"] = 48; settings["Hotkey"] = new { Enabled = false }; settings["BeyondArtCraft"] = true; settings["Theme"] = settings["AppliedTheme"] = pack.Id;
        File.WriteAllText(Path.Combine(fixture.StateDirectory, "tray-preferences.json"), AppUpdateTests.Json.Serialize(settings));
        return applied;
    }
    public static void Earlier(string root, string source, Action<bool, string> check)
    {
        FixtureConfig fixture = AppUpdateTests.Fixture(root, "earlier", null);
        string plusExe = Program(root, "Notepad++", "notepad++.exe"), plainExe = Program(root, "Windows", "notepad.exe"), firstExe = Program(root, "Studio 1", "studio.exe"), secondExe = Program(root, "Studio 2", "studio.exe");
        string plus = Shortcut(fixture, "Notepad++", plusExe), plain = Shortcut(fixture, "Notepad", plainExe), first = Shortcut(fixture, "One\\Studio", firstExe), second = Shortcut(fixture, "Two\\Studio", secondExe);
        string plainOwn = Digest(plain), secondOwn = Digest(second), green = Picture(root, "earlier-green.png", Color.SeaGreen);
        int applied = AsEarlier(root, source, fixture, new[] { "Notepad++", "Studio" }, new[] { new[] { plusExe, plainExe }, new[] { firstExe, secondExe } },
            new Dictionary<string, object> { { "CustomApps", new[] { "Notepad++", "Studio", "Ghost" } }, { "HiddenApps", new[] { "Studio" } } });
        bool all = applied == 4 && new[] { plus, plain, first, second }.All(shortcut => Dressed(fixture, shortcut));

        AppUpdateTests.Session(source, fixture, true, async form => {
            Preferences live = (Preferences)Field(form, "preferences"); Label status = (Label)Field(form, "status");
            string told = (string)Field(form, "noticeText"), start = Tiles(form); Preferences saved = AppUpdateTests.Saved(fixture);
            check(all && ProgramsOf(Record(form, "notepad")) == "Notepad++\\notepad++.exe" && !Record(form, "notepad").Ask && Digest(plain) == plainOwn && Dressed(fixture, plus) && start == "Notepad++ notepad" && told == String.Format(BeyondTexts.StrayBack, "Notepad", "Notepad++") &&
                saved.AddedApps.Length == 3 && saved.AddedApps.All(app => !app.Strays || app.Programs == null) && ProgramsOf(Record(form, "ghost")) == "not known" && saved.CustomApps.SequenceEqual(new[] { "Notepad++", "Studio", "Ghost" }),
                "After an update an app known by its name is the program of the shortcut with that name, without a question, and another program's shortcut that had its icon gets its own back once and is told of (" + applied + "; " + start + "; " + told + "; " + ProgramsOf(Record(form, "notepad")) + ")");
            // Both of the name were one app and stay it, hidden by that name as they were, until the user says which it is.
            Call(form, "ToggleHiddenApps"); string shown = Tiles(form); Call(form, "ToggleHiddenApps"); Call(form, "ShowHiddenApps", "Studio");
            bool asks = Record(form, "studio").Ask && ProgramsOf(Record(form, "studio")).Split('|').OrderBy(program => program, StringComparer.Ordinal).SequenceEqual(new[] { "Studio 1\\studio.exe", "Studio 2\\studio.exe" }) && Dressed(fixture, first) && Dressed(fixture, second);
            string firstIcon = IconOf(first); List<string> seen = new List<string>();
            // A pack is being loaded as the image is chosen: the question waits for it.
            Call(form, "SetLooking", "Loading a pack..."); Task early = (Task)Call(form, "ChangeAppIconAndApply", TileAt(form, first).Entry, green, true); await Task.Delay(300); bool later = !early.IsCompleted && !QueueTests.Waits(form); int askedThen = 0;
            await Talk(form, () => { Call(form, "SetBusy", false, null); return early; }, asked => { if (asked.Text == "Which Studio should BetterIcon change?") { askedThen++; asked.DialogResult = DialogResult.Cancel; } });
            check(later && askedThen == 1 && Record(form, "studio").Ask && IconOf(first) == firstIcon, "Which of several programs is meant is asked also where a pack was loaded as the image was chosen (" + later + ", " + askedThen + ")");
            status.Text = "Something was done."; await Talk(form, () => (Task)Call(form, "ChangeAppIconAndApply", TileAt(form, first).Entry, green, true), asked => { if (asked.Text == "Which Studio should BetterIcon change?") asked.DialogResult = DialogResult.Cancel; });
            bool cancelled = status.Text == "Something was done." && Record(form, "studio").Ask && IconOf(first) == firstIcon && Dressed(fixture, second);
            await Talk(form, () => (Task)Call(form, "ChangeAppIconAndApply", TileAt(form, first).Entry, green, true), asked => {
                if (asked.Text != "Which Studio should BetterIcon change?") return;
                seen.AddRange(Words(asked));
                CheckBox[] boxes = Part<Panel>(asked, "AppChoiceList").Controls[0].Controls.OfType<CheckBox>().ToArray(); Button yes = Part<Button>(asked, "AppChoiceAccept");
                bool on = boxes.Length == 2 && boxes.All(box => box.Checked) && yes.Enabled;
                foreach (CheckBox box in boxes) box.Checked = false; bool off = !yes.Enabled;
                boxes[0].Checked = true; seen.Add(on && off && yes.Enabled ? "follows" : "does not follow");
                yes.PerformClick();
            });
            string which = Tiles(form);
            check(shown == "Notepad++ notepad|Studio studio|Studio studio" && asks && cancelled && seen.Contains("follows") && seen.Contains(firstExe) && seen.Contains(secondExe) && seen.Contains("Choose icon...") && seen.Contains("This PC has more than one program of that name. BetterIcon changes the ones you check. It leaves the others alone and gives them their own icons back.") &&
                which == "Notepad++ notepad|Studio studio" && ProgramsOf(Record(form, "studio")) == "Studio 1\\studio.exe" && !Record(form, "studio").Ask && Dressed(fixture, first) && IconOf(first) != firstIcon && Digest(second) == secondOwn &&
                status.Text == String.Format(BeyondTexts.AppliedOne, "Studio") + BeyondTexts.WhichBack,
                "Several programs of one name stay one app until its next icon is chosen: then the user says which of them get it, and the others leave with their own icon. Cancel changes nothing (" + shown + "; " + asks + "; " + cancelled + "; " + String.Join("/", seen) + "; " + which + "; " + status.Text + ")");
            Task<string> next = null; int questions = 0;
            await Talk(form, () => next = (Task<string>)Call(form, "ChooseItsPrograms", "studio"), asked => { questions++; asked.DialogResult = DialogResult.Cancel; });
            bool quiet = questions == 0 && next.Result == "" && Digest(second) == secondOwn;
            // An app that was not there: its shortcut came back.
            string ghost = Shortcut(fixture, "Ghost", Program(root, "Ghost", "ghost.exe")); await Refresh(form);
            check(quiet && ProgramsOf(Record(form, "ghost")) == "Ghost\\ghost.exe" && !Record(form, "ghost").Ask && Tiles(form) == "Ghost ghost|Notepad++ notepad|Studio studio",
                "The question comes once, and an added app without a shortcut is known as soon as it has one again (" + quiet + "; " + ProgramsOf(Record(form, "ghost")) + "; " + Tiles(form) + ")");
            return false;
        });
        // 1.41 reads these settings, keeps what it knows and writes them again without the rest.
        string file = Path.Combine(fixture.StateDirectory, "tray-preferences.json");
        Dictionary<string, object> settings = AppUpdateTests.Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(file));
        bool written = settings.ContainsKey("AddedApps") && ((System.Collections.ArrayList)settings["CustomApps"]).Cast<object>().All(name => name is string) && ((System.Collections.ArrayList)settings["MadeShortcuts"]).Count == 0;
        settings.Remove("AddedApps"); File.WriteAllText(file, AppUpdateTests.Json.Serialize(settings));
        AppUpdateTests.Session(source, fixture, true, form => {
            check(written && ProgramsOf(Record(form, "notepad")) == "Notepad++\\notepad++.exe" && Tiles(form).StartsWith("Ghost ghost|Notepad++ notepad|Studio studio", StringComparison.Ordinal) && Digest(plain) == plainOwn && Dressed(fixture, plus),
                "Settings that went through an earlier version keep the added apps by their names, and the programs are known again at the next start (" + written + "; " + Tiles(form) + ")");
            return Task.FromResult(false);
        });
    }

    // An update that moves a program, while BetterIcon runs in the tray and after a start that shows the apps of the last one
    // at once, by its own checks.
    public static void Moved(string root, string source, Action<bool, string> check)
    {
        FixtureConfig fixture = Settings(root, "moved", new Dictionary<string, object>());
        fixture.AutomaticReconcile = true; fixture.BackgroundTimeScale = 0.4; fixture.SavedCatalog = true;
        string before = Program(root, "Mover 1.0", "mover.exe"), after = Program(root, "Mover 2.0", "mover.exe"), link = Shortcut(fixture, "Mover", before), red = Picture(root, "moved-red.png", Color.Firebrick);
        string portable = Shortcut(fixture, "Portable\\Mover", Program(root, "Mover Portable", "mover.exe"));
        AppUpdateTests.Session(source, fixture, true, async form => {
            Preferences live = (Preferences)Field(form, "preferences");
            string added = await Add(form, link); await Choose(form, Tile(form, "Mover"), red);
            File.SetLastWriteTimeUtc(Path.Combine(fixture.StateDirectory, "manifest.json"), DateTime.UtcNow.AddMinutes(-10));
            // The update uses a new folder, and writes the shortcut anew with the path of its icon, as BetterIcon's own Setup does. Another copy of the
            // program was there when the user chose.
            File.Delete(before); File.Delete(link); ShellLink.Create(link, after, null); ShellLink.SetIcon(link, after); File.SetLastWriteTimeUtc(link, DateTime.UtcNow.AddMinutes(-1));
            bool again = await Until(() => Dressed(fixture, link), 120); await AppUpdateTests.Until(() => !(bool)Field(form, "reconciling"), 60);
            string state = Path.Combine(fixture.StateDirectory, "reapply-state.json"), told = (string)Field(form, "noticeText"), followed = ProgramsOf(Record(form, "mover")), tiles = Tiles(form);
            check(added == null && again && String.Equals(ShellLink.Read(link).Target, after, StringComparison.OrdinalIgnoreCase) && followed == "Mover 2.0\\mover.exe" && (!File.Exists(state) || !File.ReadAllText(state).Contains("\"HandsOff\":true")) &&
                told == "Mover was updated. BetterIcon put its icon back." && tiles == "Mover mover" && IconOf(portable) == "",
                "An added app whose update uses a new folder stays the app, with its tile, and gets its icon back by itself while BetterIcon runs (" + again + "; " + followed + "; " + told + "; " + tiles + ")");
            // Gone, it is not looked for in the other copy. When the user adds that one, it is the same app again.
            File.Delete(after); File.Delete(link); await Refresh(form);
            string gone = Tiles(form) + "/" + ProgramsOf(Record(form, "mover")), problem = await Add(form, portable), now = ProgramsOf(Record(form, "mover"));
            check(gone == "/Mover 2.0\\mover.exe" && problem == null && live.AddedApps.Length == 1 && now == "Mover Portable\\mover.exe" && Tiles(form) == "Mover mover" && live.CustomApps.SequenceEqual(new[] { "Mover" }),
                "An added app that is gone is not taken for another copy by itself. Added again from there it is the same app, and no second one (" + gone + "; " + problem + "; " + live.AddedApps.Length + "; " + now + ")");
            return false;
        });
        // An earlier version ran meanwhile. It also gave the icon to a folder of the app's name, and to a shortcut whose program is gone.
        string plusExe = Program(root, "Notepad++", "notepad++.exe"), plainExe = Program(root, "Windows", "notepad.exe"), plus = Shortcut(fixture, "Notepad++", plusExe), plain = Shortcut(fixture, "Notepad", plainExe), plainOwn = Digest(plain);
        // Today an Apply leaves both out, so a program is in each place while the icons are given.
        string notes = Program(root, "Notes"), goneExe = Program(root, "Notepad++ 7", "notepad++.exe");
        string opens = Shortcut(fixture, "Notes\\Notepad++", notes), lost = Shortcut(fixture, "Old\\Notepad++", goneExe), opensOwn = Digest(opens);
        int applied = AsEarlier(root, source, fixture, new[] { "Notepad++" }, new[] { new[] { plusExe, plainExe, notes, goneExe } }, new Dictionary<string, object> { { "CustomApps", new[] { "Mover", "Notepad++" } } });
        File.Delete(goneExe); File.Delete(notes); Directory.CreateDirectory(notes);
        AppUpdateTests.Session(source, fixture, true, async form => {
            bool kept = (bool)Field(form, "catalogUnconfirmed"), back = await Until(() => Digest(plain) == plainOwn && Digest(opens) == opensOwn, 120);
            await AppUpdateTests.Until(() => !(bool)Field(form, "reconciling") && (string)Field(form, "noticeText") != null, 60);
            string told = (string)Field(form, "noticeText");
            check(applied == 4 && kept && back && Dressed(fixture, plus) && Dressed(fixture, lost) && told == String.Format(BeyondTexts.StrayBack, "Notepad", "Notepad++") + " " + String.Format(BeyondTexts.StrayTwin, "Notepad++") &&
                Tiles(form) == "Mover mover|Notepad++ notepad" && !Record(form, "notepad").Strays,
                "After a start that shows the last apps at once, the check that follows gives the shortcuts of another program and of a folder their icons back and says so (" + applied + "; " + kept + "; " + back + "; " + told + "; " + Tiles(form) + ")");
            return false;
        });
    }
    // A drive that isn't there now, programs that are gone, and what the user left out.
    public static void Places(string root, string source, Action<bool, string> check)
    {
        string absent = Enumerable.Range('D', 23).Select(letter => (char)letter + @":\").First(drive => !Directory.Exists(drive)), folder = Path.Combine(root, "beyond places");
        Func<string, string, string> link = (name, target) => { string path = Path.Combine(folder, name + ".lnk"); Directory.CreateDirectory(Path.GetDirectoryName(path)); File.Delete(path); ShellLink.Create(path, target, null); return path; };
        Func<string, AddedProgram[]> just = target => new[] { new AddedProgram { Target = target, Arguments = "" } };
        Func<AddedApp, AddedApp> settle = app => { AddedRecords.Settled now = AddedRecords.Settle(new[] { app }, new[] { folder }, new string[0]); return now == null ? app : now.Apps[0]; };
        Func<AddedApp, string> seen = app => ProgramsOf(app) + (app.Ask ? ", asks" : "") + (app.Others == null || app.Others.Length == 0 ? "" : ", not " + ProgramsOf(new AddedApp { Programs = app.Others }));
        // Another program of its name and file name is there. The app is on the drive, or was in a folder that is gone.
        string portable = absent + @"Portable\tool.exe", installed = Program(root, "Installed Tool", "tool.exe"), old = Path.Combine(root, "beyond programs", "Old Tool", "tool.exe");
        string away = link(@"Portable\Tool", portable); link(@"Installed\Tool", installed);
        string stays = seen(settle(new AddedApp { Name = "Tool", Programs = just(portable) })), byName = seen(settle(new AddedApp { Name = "Tool" }));
        link(@"Portable\Tool", old); string moves = seen(settle(new AddedApp { Name = "Tool", Programs = just(old) }));
        check(stays == "Portable\\tool.exe" && byName.Split(',')[0].Split('|').OrderBy(program => program, StringComparer.Ordinal).SequenceEqual(new[] { "Installed Tool\\tool.exe", "Portable\\tool.exe" }) && byName.EndsWith(", asks", StringComparison.Ordinal) && moves == "Installed Tool\\tool.exe",
            "While the drive of an added app isn't there, the app stays what it is, and one that is known by its name alone is both programs of that name. Gone from a drive that is there, it is looked for elsewhere (" + absent + " " + stays + " / " + byName + " / " + moves + ")");
        // Known by its name alone, with a shortcut that is spelled otherwise by now. It is the app while it is the one program with these
        // letters that no other app has.
        string logi = Program(root, "Logi", "logi.exe"), twin = Program(root, "Logi Two", "logi.exe"); link(@"Logi\Logi Options", logi);
        Func<string, string> spelled = name => seen(settle(new AddedApp { Name = name }));
        string respelt = spelled("Logi Options+"), exact = spelled("Logi Options"), stranger = spelled("Logi Option"); link(@"Logi too\Logi-Options", twin); string several = spelled("Logi Options+"), still = spelled("Logi Options");
        AddedRecords.Settled both = AddedRecords.Settle(new[] { new AddedApp { Name = "Logi Options+" }, new AddedApp { Name = "Logi-Options", Programs = just(twin) } }, new[] { folder }, new string[0]);
        string beside = both == null ? "" : ProgramsOf(both.Apps[0]) + " and " + ProgramsOf(both.Apps[1]); File.Delete(Path.Combine(folder, @"Logi too\Logi-Options.lnk"));
        check(respelt == "Logi\\logi.exe" && exact == respelt && stranger == "not known" && several == stranger && still == "Logi\\logi.exe, not Logi Two\\logi.exe" && beside == "Logi\\logi.exe and Logi Two\\logi.exe",
            "An app that 1.41 saved by its name is the one program with its letters when its shortcut is spelled otherwise by now, and stays open while several have them (" + String.Join(" / ", respelt, exact, stranger, several, still, beside) + ")");
        // The user chose Studio 4.3 and left 4.4 out. What becomes of both, step by step: an update makes a shortcut start the new
        // version, "beside" is one with a shortcut of its own, and a shortcut without a version goes. An app that is gone keeps 4.3.
        Action<string> change = part => { string[] words = part.Split(' '); string path = Path.Combine(folder, words[0], "Studio.lnk"); if (File.Exists(path)) File.Delete(path); if (words.Length > 1) link(words[0] + "\\Studio", Program(root, "Studio " + words[1], "studio.exe")); };
        Func<string, AddedProgram[]> behind = place => AddedRecords.Programs(ProgramShortcut.Find(new[] { Path.Combine(folder, place) }, new string[0], name => true));
        var lives = new Dictionary<string, string> {
            { "left 4.5, app", "4.3" }, { "app, left 4.5", "4.3" }, { "app + left 4.5", "4.3" }, { "left 4.5, app 4.6", "4.6" }, { "left 4.5 + app 4.6", "4.6" }, { "left, app 4.6", "4.6" }, { "left + app 4.6", "4.6" },
            { "left, beside 4.6, app", "4.6" }, { "beside 4.6, left, app", "4.6" }, { "beside 4.6, app, left", "4.6" }, { "left, left 4.5, app 4.6", "4.6" }, { "left, left 4.5, app", "4.3" }, { "app, app 4.6", "4.6" } };
        List<string> astray = new List<string>();
        foreach (KeyValuePair<string, string> life in lives) {
            foreach (string part in new[] { "app 4.3", "left 4.4", "beside" }) change(part);
            AddedApp studio = new AddedApp { Name = "Studio", Programs = behind("app"), Others = behind("left") };
            foreach (string step in life.Key.Split(new[] { ", " }, StringSplitOptions.None)) { foreach (string part in step.Split(new[] { " + " }, StringSplitOptions.None)) change(part); studio = settle(studio); }
            if (ProgramsOf(studio) != "Studio " + life.Value + "\\studio.exe") astray.Add(life.Key + ": " + ProgramsOf(studio));
        }
        check(lives.Count == 13 && astray.Count == 0, "Whatever comes first, an app is followed to its new version, and a program that was left out stays left out after an update into a new folder and keeps no version from the app (" + lives.Count + " orders" + String.Concat(astray.Select(wrong => "; " + wrong)) + ")");

        // In the window. Tool is on the drive that isn't there. The other two are known by their names, as 1.41 saved them.
        FixtureConfig fixture = Settings(root, "places", new Dictionary<string, object> { { "CustomApps", new[] { "Tool", "Trio", "Duo" } }, { "AddedApps", new[] { new AddedApp { Key = "tool", Name = "Tool", Programs = just(portable), Others = new AddedProgram[0] } } } });
        away = Shortcut(fixture, @"Portable\Tool", portable); string other = Shortcut(fixture, @"Installed\Tool", installed);
        Func<string, string> exe = name => Program(root, name, name.Split(' ')[0] + ".exe"); string[] trio = { "Trio 1", "Trio 2", "Trio 3" }, duo = { "Duo 1", "Duo 2" };
        Dictionary<string, string> links = trio.Concat(duo).ToDictionary(name => name, name => Shortcut(fixture, name + "\\" + name.Split(' ')[0], exe(name)));
        AppUpdateTests.Session(source, fixture, true, async form => {
            Preferences live = (Preferences)Field(form, "preferences");
            string start = Tiles(form), added = await Add(form, other);
            check(start == "Duo duo|Duo duo|Trio trio|Trio trio|Trio trio" && added == null && live.CustomApps.SequenceEqual(new[] { "Tool", "Trio", "Duo", "Tool" }) && ProgramsOf(Record(form, "tool")) == "Portable\\tool.exe" && ProgramsOf(Record(form, "toolalso2")) == "Installed Tool\\tool.exe" &&
                ProgramsOf(new AddedApp { Programs = Record(form, "toolalso2").Others }) == "Portable\\tool.exe" && Record(form, "toolalso2").Others[0].Shortcuts.SequenceEqual(new[] { away }) && TileAt(form, other).Entry.Application == "toolalso2" && File.Exists(away),
                "Another program of that name, added while the drive isn't there, is an app of its own and takes nothing from the first (" + start + "; " + added + "; " + String.Join(", ", live.AddedApps.Select(app => app.Key + " " + ProgramsOf(app))) + ")");

            // One of each is uninstalled before the user says which it is. Trio's second is for all users, and has BetterIcon's icon.
            foreach (string name in new[] { "Trio 3", "Duo 2" }) { File.Delete(exe(name)); File.Delete(links[name]); }
            bool asked = Record(form, "trio").Ask && Record(form, "duo").Ask; await Refresh(form);
            AppEntry shared = ((Catalog)Field(form, "catalog")).Apps.Single(entry => String.Equals(entry.Shortcut, links["Trio 2"], StringComparison.OrdinalIgnoreCase)); shared.Scope = "AllUsers"; shared.RestoreAvailable = true;
            List<string> words = new List<string>(); int boxes = 0, questions = 0; Task<string> left = null, quiet = null;
            await Talk(form, () => left = (Task<string>)Call(form, "ChooseItsPrograms", "trio"), dialog => {
                CheckBox[] all = Part<Panel>(dialog, "AppChoiceList").Controls[0].Controls.OfType<CheckBox>().ToArray(); boxes = all.Length; words.AddRange(Words(dialog));
                all[1].Checked = false; Part<Button>(dialog, "AppChoiceAccept").PerformClick();
            });
            await Talk(form, () => quiet = (Task<string>)Call(form, "ChooseItsPrograms", "duo"), dialog => { questions++; dialog.DialogResult = DialogResult.Cancel; });
            check(asked && boxes == 2 && words.Contains("Which Trio should BetterIcon change?") && !words.Any(text => text.Contains("Trio 3")) && questions == 0 && quiet.Result == "" && !Record(form, "duo").Ask && !Record(form, "trio").Ask,
                "A program that is no longer on this PC is not asked about, and with one left there is no question (" + asked + "; " + boxes + "; " + String.Join(" / ", words) + "; " + questions + ")");
            check(words.Any(text => text.Contains("Shared shortcuts keep BetterIcon's icon until you restore or remove Trio.")) && left.Result == " Shared shortcuts to what you left out keep the icon until you restore or remove Trio." && ProgramsOf(Record(form, "trio")).Contains("Trio 1\\Trio.exe") && !ProgramsOf(Record(form, "trio")).Contains("Trio 2") && TileAt(form, links["Trio 2"]) == null,
                "The question says that a shared shortcut of a program that is left out keeps the icon for now, and so does the result where there is one (" + left.Result + ")");
            // The one that was left out is updated into a new folder. The app has room for one more since Trio 3 is gone, and doesn't take it.
            File.Delete(links["Trio 2"]); ShellLink.Create(links["Trio 2"], exe("Trio 2b"), null); await Refresh(form); string kept = ProgramsOf(Record(form, "trio"));
            check(kept.Contains("Trio 1\\Trio.exe") && !kept.Contains("Trio 2") && TileAt(form, links["Trio 2"]) == null && TileAt(form, links["Trio 1"]) != null, "What the user unchecked stays out after its update, also where another of the app's programs is gone (" + kept + ")");
            return false;
        });
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern bool DefineDosDevice(uint flags, string name, string folder);
    // Two steps that an update or another program puts between BetterIcon and a shortcut.
    public static void Later(string root, string source, Action<bool, string> check)
    {
        // The first step of an update made BetterIcon leave a shortcut alone. The second came while it was closed. A third shortcut has the app's own
        // icon by its user's choice.
        FixtureConfig fixture = Settings(root, "later", new Dictionary<string, object>());
        string before = Program(root, "Stepper 1.0", "stepper.exe"), after = Program(root, "Stepper 2.0", "stepper.exe"), menu = Shortcut(fixture, "Stepper", before), desk = Shortcut(fixture, "Desk\\Stepper", before), chosen = Shortcut(fixture, "Chosen\\Stepper", before), red = Picture(root, "later-red.png", Color.Firebrick);
        bool dressed = false;
        AppUpdateTests.Session(source, fixture, true, async form => { dressed = await Add(form, menu) == null; await Choose(form, Tile(form, "Stepper"), red); dressed &= Dressed(fixture, menu) && Dressed(fixture, desk) && Dressed(fixture, chosen); ((Preferences)Field(form, "preferences")).DefaultShortcuts = new[] { chosen }; Call(form, "WritePreferences"); return false; });
        string state = Path.Combine(fixture.StateDirectory, "reapply-state.json"); File.Delete(before);
        foreach (string link in new[] { menu, desk, chosen }) { File.Delete(link); ShellLink.Create(link, after, null); File.SetLastWriteTimeUtc(link, DateTime.UtcNow.AddMinutes(-1)); }
        File.WriteAllText(state, AppUpdateTests.Json.Serialize(new ReapplyStateData { Schema = 1, Items = new[] { menu, chosen }.ToDictionary(link => "CurrentUser|" + link.ToLowerInvariant(), link => new ReapplyItem { HandsOff = true }) }));
        File.SetLastWriteTimeUtc(Path.Combine(fixture.StateDirectory, "manifest.json"), DateTime.UtcNow.AddMinutes(-10));
        fixture.AutomaticReconcile = true; fixture.BackgroundTimeScale = 0.4;
        AppUpdateTests.Session(source, fixture, true, async form => {
            bool both = await Until(() => Dressed(fixture, menu) && Dressed(fixture, desk), 90); await AppUpdateTests.Until(() => !(bool)Field(form, "reconciling"), 60);
            string left = String.Join(", ", AppUpdateTests.Json.Deserialize<ReapplyStateData>(File.ReadAllText(state)).Items.Where(item => item.Value.HandsOff).Select(item => Path.GetFileName(Path.GetDirectoryName(item.Key.Split('|')[1]))));
            check(dressed && both && ProgramsOf(Record(form, "stepper")) == "Stepper 2.0\\stepper.exe" && left == "chosen" && !Dressed(fixture, chosen),
                "An added app that is found in its new folder at a start gets its icon back on a shortcut too that was left alone before, but not on one with its own icon by the user's choice (" + dressed + "; " + both + "; " + ProgramsOf(Record(form, "stepper")) + "; " + left + ")");
            return false;
        });

        // As 1.41 left it. Another program holds the shortcut open at the first start, and a second one is of a drive that isn't there
        // any more: a folder stands in for it while the icons are given.
        string absent = Enumerable.Range('D', 23).Select(letter => (char)letter + @":\").First(drive => !Directory.Exists(drive)) + @"Windows\notepad.exe", plusExe = Program(root, "Notepad++", "notepad++.exe"), plainExe = Program(root, "Windows", "notepad.exe");
        fixture = AppUpdateTests.Fixture(root, "held", null); string plus = Shortcut(fixture, "Notepad++", plusExe), plain = Shortcut(fixture, "Notepad", plainExe), away, plainOwn = Digest(plain), stands = Path.GetDirectoryName(Path.GetDirectoryName(Program(root, "Drive", "Windows", "notepad.exe")));
        int applied; if (!DefineDosDevice(0, absent.Substring(0, 2), stands)) throw new Exception("No drive could be made.");
        try {
            away = Shortcut(fixture, "Drive\\Notepad", absent);
            applied = AsEarlier(root, source, fixture, new[] { "Notepad++" }, new[] { new[] { plusExe, plainExe, absent } }, new Dictionary<string, object> { { "CustomApps", new[] { "Notepad++" } } });
        }
        finally { DefineDosDevice(2, absent.Substring(0, 2), null); } // DDD_REMOVE_DEFINITION
        using (FileStream hold = new FileStream(plain, FileMode.Open, FileAccess.Read, FileShare.None)) AppUpdateTests.Session(source, fixture, true, async form => {
            bool asks = Record(form, "notepad").Strays; string told = (string)Field(form, "noticeText") ?? "nothing"; hold.Dispose(); bool kept = Dressed(fixture, plain);
            await Refresh(form); string then = (string)Field(form, "noticeText"); bool back = Digest(plain) == plainOwn, still = Record(form, "notepad").Strays;
            File.Delete(away); await Refresh(form);
            check(applied == 3 && asks && told == "nothing" && kept && back && then == String.Format(BeyondTexts.StrayBack, "Notepad", "Notepad++") && still && !Record(form, "notepad").Strays && Dressed(fixture, plus),
                "Another program's shortcut that couldn't be looked at or written at the first start gets its own icon back at a later one, and that is told then (" + String.Join("; ", applied, asks, told, kept, back, then, still, Record(form, "notepad").Strays) + ")");
            return false;
        });
    }
    // Shortcuts to a PC that doesn't answer. A folder here stands for what is on it, so whoever looks there without asking for the PC first
    // finds its files.
    public static void Network(string root, string source, Action<bool, string> check)
    {
        string far = Path.Combine(root, "beyond programs", "Far PC"), farTool = Program(root, "Far PC", "fartool.exe"), nearTool = Program(root, "Near PC", "neartool.exe");
        FixtureConfig fixture = Settings(root, "network", new Dictionary<string, object>());
        string output = Shortcut(fixture, "Far Output", far), tool = Shortcut(fixture, "Far Tool", farTool); Shortcut(fixture, "Near Tool", nearTool);
        Func<string, string> of = NetworkPlaces.Of; Func<string, bool> isThere = NetworkPlaces.IsThere; TimeSpan patience = NetworkPlaces.Patience;
        int questions = 0;
        using (ManualResetEvent on = new ManualResetEvent(false)) {
            NetworkPlaces.Of = file => file.StartsWith(far, StringComparison.OrdinalIgnoreCase) ? far : of(file);
            NetworkPlaces.IsThere = place => { if (place != far) return isThere(place); Interlocked.Increment(ref questions); return on.WaitOne(TimeSpan.FromMinutes(5)); };
            NetworkPlaces.Patience = TimeSpan.FromSeconds(1);
            try {
                AppUpdateTests.Session(source, fixture, true, async form => {
                    Known(form, new[] { SettingsApp, "WhatsApp" });
                    string rows = ""; System.Diagnostics.Stopwatch time = new System.Diagnostics.Stopwatch();
                    Func<Task> list = () => { time.Restart(); return Talk(form, () => (Task)Call(form, "AddAppFromDialog"), asked => {
                        ListBox box = asked is AddAppDialog ? Part<ListBox>(asked, "AddAppList") : null; if (box == null || box.Items.Count == 0) return;
                        time.Stop(); rows = String.Join(" | ", box.Items.Cast<object>().Select(row => row.ToString())); asked.DialogResult = DialogResult.Cancel;
                    }); };
                    Func<string, string> away = file => ", " + String.Format(BeyondTexts.RowAway, file);
                    await list(); string first = rows; long took = time.ElapsedMilliseconds; await list(); long again = time.ElapsedMilliseconds; int once = questions;
                    check(first == "Near Tool | WhatsApp | Far Output, " + BeyondTexts.RowNoProgram + " | Far Tool" + away(farTool) && rows == first && took < 20000 && again < 1000 && once == 1,
                        "Add app lists the apps of this PC while shortcuts lead to another that doesn't answer. An app on that one is gray and says so, a folder is none, and the other PC is asked for once (" + first + "; " + took + " and " + again + " ms; " + once + ")");
                    string refused = await Add(form, tool), folder = await Add(form, output), added = await Add(form, nearTool); once = questions;
                    on.Set(); await AppUpdateTests.Until(() => NetworkPlaces.Answers(far), 10); await list(); string later = await Add(form, tool);
                    check(refused == BeyondTexts.ProgramAway && folder == BeyondTexts.NoProgram && added == null && once == 1 && rows == "Far Tool | WhatsApp | Far Output, " + BeyondTexts.RowNoProgram && later == null && Tiles(form) == "Far Tool fartool|Near Tool neartool",
                        "An app on the other PC can't be added meanwhile, with the reason, and one on this PC can. As soon as the other answers, its app can be added too (" + String.Join("; ", refused, folder, added, once, rows, later, Tiles(form)) + ")");
                    return false;
                });
            }
            finally { on.Set(); NetworkPlaces.Of = of; NetworkPlaces.IsThere = isThere; NetworkPlaces.Patience = patience; }
        }
    }
    // Remove deletes the shortcut BetterIcon made, and nothing else.
    public static void Made(string root, string source, Action<bool, string> check)
    {
        FixtureConfig fixture = Settings(root, "made", new Dictionary<string, object>());
        string links = fixture.ShortcutDirectory[0], red = Picture(root, "made-red.png", Color.Firebrick), other = Program(root, "Other", "other.exe");
        Func<string, string> made = name => Path.Combine(links, name + ".lnk");
        AppUpdateTests.Session(source, fixture, true, async form => {
            Preferences live = (Preferences)Field(form, "preferences"); Label status = (Label)Field(form, "status");
            List<string> asked = new List<string>();
            Func<string, string, string> said = (name, words) => {
                foreach (string[] text in new[] { new[] { "deleted", BeyondTexts.RemovedMade }, new[] { "changed", BeyondTexts.RemovedChanged }, new[] { "kept", BeyondTexts.RemovedKept }, new[] { "stays", BeyondTexts.RemovedStays }, new[] { "refused", BeyondTexts.RemovedRefused }, new[] { "removed", BeyondTexts.Removed } })
                    if (words == text[1] || words == String.Format(text[1], name, made(name))) words = text[0];
                return words + (File.Exists(made(name)) ? ", there" : ", gone") + (live.AddedApps.Any(app => app.Name == name) ? ", still added" : "");
            };
            // Removes an app whose shortcut BetterIcon made: what stays of the file, and what the status line says. during: what
            // happens to it while the question is open.
            Func<string, Action<string>, string, Task<string>> remove = async (name, during, answer) => {
                asked.Clear();
                await Talk(form, () => (Task)Call(form, "RemoveAddedApp", ArtCraftApps.CustomKey(name), true), question => {
                    if (question.Text != BeyondTexts.RemoveTitle) return;
                    asked.AddRange(Words(question)); if (during != null) during(made(name));
                    Part<Button>(question, answer).PerformClick();
                });
                return said(name, status.Text);
            };
            Func<string, bool> says = text => asked.Any(words => words.Contains(text));
            // One as the user adds it, with an icon on its shortcut.
            string first = await Add(form, Program(root, "Makers", "Maker One.exe")); await Choose(form, Tile(form, "Maker One"), red);
            bool dressed = first == null && Dressed(fixture, made("Maker One")); string untouched = await remove("Maker One", null, "BeyondYes");
            bool names = says(String.Format(BeyondTexts.RemoveMade, made("Maker One")).Trim());
            // The others at once.
            Func<string, MadeShortcut> make = name => (MadeShortcut)Shared("MakeShortcut", made(name), Program(root, "Makers", name + ".exe"), name);
            foreach (string name in new[] { "Maker Three", "Maker Four", "Maker Five", "Maker Six", "Maker Seven" })
                Call(form, "KeepAddedApp", null, new AddedApp { Name = name, Programs = new[] { new AddedProgram { Target = Program(root, "Makers", name + ".exe"), Arguments = "" } }, Made = make(name) });
            await Refresh(form); bool all = live.AddedApps.Length == 5 && live.AddedApps.All(app => Tile(form, app.Name) != null);
            // It starts another program now.
            Link(made("Maker Three"), other); string taken = await remove("Maker Three", null, "BeyondYes"); bool honest = says(String.Format(BeyondTexts.RemoveStays, made("Maker Three")).Trim()) && !says(BeyondTexts.RemoveKeep);
            // Another takes its place while the question is open.
            string meanwhile = await remove("Maker Four", path => { File.Delete(path); Link(path, other); }, "BeyondYes"); bool starts = String.Equals(ShellLink.Read(made("Maker Four")).Target, other, StringComparison.OrdinalIgnoreCase);
            // The user has put it elsewhere.
            Directory.CreateDirectory(Path.Combine(links, "Mine")); File.Move(made("Maker Five"), Path.Combine(links, "Mine", "Maker Five.lnk"));
            string moved = await remove("Maker Five", null, "BeyondYes"); bool silent = !says("shortcut it made") && !says("shortcut BetterIcon made") && File.Exists(Path.Combine(links, "Mine", "Maker Five.lnk"));
            string kept = await remove("Maker Six", null, "BeyondOther"), cancelled = await remove("Maker Seven", null, "BeyondNo");
            // What becomes of the file alone: with options of the user's own, held by another program, and gone.
            Func<string, Action<MadeShortcut>, string> delete = (name, change) => { MadeShortcut mine = make(name); if (change != null) change(mine); return said(name, (string)Shared("DeleteMade", mine)); };
            string options = delete("Maker Two", mine => Link(mine.Path, ShellLink.Read(mine.Path).Target, "--fast")), denied; FileStream hold = null;
            try { denied = delete("Maker Eight", mine => hold = new FileStream(mine.Path, FileMode.Open, FileAccess.Read, FileShare.Read)); }
            finally { if (hold != null) hold.Dispose(); }
            string whole = delete("Maker Ten", null), missing = delete("Maker Eleven", mine => File.Delete(mine.Path));
            check(dressed && untouched == "deleted, gone" && names && all && taken == "changed, there" && honest && meanwhile == "changed, there" && starts && moved == "removed, gone" && silent && kept == "kept, there" && cancelled.EndsWith("there, still added", StringComparison.Ordinal) &&
                options == "changed, there" && denied == "refused, there" && whole == "deleted, gone" && missing == "removed, gone",
                "Remove deletes the shortcut BetterIcon made only while it is the very file it wrote, its own icon back on it. One with other options, another program or another place, one that Windows holds and one the user wants to keep stay, and the status line says where (" +
                String.Join("; ", dressed, untouched, names, all, taken, honest, meanwhile, moved, silent, kept, cancelled, options, denied, whole, missing) + ")");

            // A portable program has a folder for each version. Added again from the new one it is the same app, and its shortcut starts
            // it there.
            Func<string, string, string, string> newFolder = (program, from, to) => { Directory.Move(Path.Combine(root, "beyond programs", from), Path.Combine(root, "beyond programs", to)); return Path.Combine(root, "beyond programs", to, program + ".exe"); };
            Func<string, string> starts2 = name => Path.GetFileName(Path.GetDirectoryName(ShellLink.Read(made(name)).Target)); int apps = live.AddedApps.Length;
            string one = await Add(form, Program(root, "Portable 1.0", "Portable.exe")); await Choose(form, Tile(form, "Portable"), red); bool had = one == null && Dressed(fixture, made("Portable"));
            // Nothing has told BetterIcon of the move: its tile is still there.
            string second = newFolder("Portable", "Portable 1.0", "Portable 2.0"); bool stands = Tile(form, "Portable") != null;
            string again = await Add(form, second); string line = status.Text; AddedApp portable = Record(form, "portable");
            check(had && stands && again == null && line == String.Format(BeyondTexts.AddedMade, "Portable") && live.AddedApps.Length == apps + 1 && ProgramsOf(portable) == "Portable 2.0\\Portable.exe" && starts2("Portable") == "Portable 2.0" && portable.Made.Digest == Digest(made("Portable")) && AppOf(form, "Portable") == "portable",
                "A program that was added by its file and has moved can be added again from its new place: it is the same app, and the shortcut BetterIcon made for it is made anew (" + String.Join("; ", had, stands, again, line, live.AddedApps.Length - apps, ProgramsOf(portable), starts2("Portable")) + ")");
            // It moves once more, and the user makes a shortcut to it. BetterIcon's own starts nothing now, and goes with the app.
            string usersOwn = Shortcut(fixture, "Mine\\Portable", newFolder("Portable", "Portable 2.0", "Portable 3.0")); await Refresh(form); string followed = ProgramsOf(Record(form, "portable"));
            string dead = await remove("Portable", null, "BeyondYes"); bool offers = says(String.Format(BeyondTexts.RemoveMade, made("Portable")).Trim());
            check(followed == "Portable 3.0\\Portable.exe" && dead == "deleted, gone" && offers && File.Exists(usersOwn), "Remove deletes the shortcut BetterIcon made also when its program is no longer there, and leaves the user's own alone (" + followed + "; " + dead + "; " + offers + ")");
            // One that the user has changed is no longer BetterIcon's, and one of somebody else's never was.
            string turned = await Add(form, Program(root, "Turned 1.0", "Turned.exe")); Link(made("Turned"), ShellLink.Read(made("Turned")).Target, "--fast"); string elsewhere = newFolder("Turned", "Turned 1.0", "Turned 2.0"); await Refresh(form);
            string blocked = await Add(form, elsewhere); Link(made("Blocked"), Path.Combine(root, "no such folder", "blocked.exe")); string foreign = await Add(form, Program(root, "Makers", "Blocked.exe"));
            Func<string, string> inTheWay = name => "The Start menu already has another shortcut named \u201C" + name + "\u201D. Rename or delete it, then add this program again.";
            check(turned == null && blocked == inTheWay("Turned") && ShellLink.Read(made("Turned")).Arguments == "--fast" && starts2("Turned") == "Turned 1.0" && foreign == inTheWay("Blocked") && File.Exists(made("Blocked")) && !live.AddedApps.Any(app => app.Name == "Blocked"),
                "Any other shortcut in that place stays, and the message says what to do about it (" + turned + " | " + blocked + " | " + foreign + ")");
            await Step(form, () => (Task)Call(form, "RemoveAddedApp", "turned", false));
            return false;
        });
        // Made before a restart it is known by its digest. One that 1.41 made is known by its path alone, and stays.
        string file = Path.Combine(fixture.StateDirectory, "tray-preferences.json"), old = made("Maker Nine");
        Link(old, Program(root, "Makers", "Maker Nine.exe"));
        Dictionary<string, object> settings = AppUpdateTests.Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(file));
        settings["CustomApps"] = ((System.Collections.ArrayList)settings["CustomApps"]).Cast<object>().Concat(new object[] { "Maker Nine" }).ToArray(); settings["MadeShortcuts"] = new[] { old };
        File.WriteAllText(file, AppUpdateTests.Json.Serialize(settings));
        AppUpdateTests.Session(source, fixture, true, async form => {
            Preferences live = (Preferences)Field(form, "preferences"); Label status = (Label)Field(form, "status");
            AddedApp nine = Record(form, "makernine"); bool taken = nine != null && nine.Made != null && nine.Made.Path == old && nine.Made.Digest == null && live.MadeShortcuts.Length == 0 && AppUpdateTests.Saved(fixture).MadeShortcuts.Length == 0;
            await Step(form, () => (Task)Call(form, "RemoveAddedApp", "makerseven", true), BeyondTexts.RemoveTitle, true); string seven = status.Text;
            List<string> asked = new List<string>(); await Step(form, () => (Task)Call(form, "RemoveAddedApp", "makernine", true), BeyondTexts.RemoveTitle, true, asked);
            check(taken && seven == String.Format(BeyondTexts.RemovedMade, "Maker Seven") && !File.Exists(made("Maker Seven")) && File.Exists(old) && status.Text == String.Format(BeyondTexts.RemovedStays, "Maker Nine", old) &&
                asked.Any(words => words.Contains(String.Format(BeyondTexts.RemoveStays, old).Trim())) && !asked.Contains(BeyondTexts.RemoveKeep) && live.AddedApps.Length == 0,
                "A shortcut BetterIcon made is known after a restart too. One that an earlier version made, by its path alone, is never deleted, and the question and the status line say that it stays (" + taken + "; " + seven + "; " + status.Text + ")");
            return false;
        });
    }

    // ---- Store apps ---------------------------------------------------------------------------------------------------------
    // Every Windows has Settings, which comes as a package. Here it goes by the names that the checks give it.
    const string SettingsApp = "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";
    static void Known(LauncherForm form, params string[][] apps) { AppUpdateTests.Set(form, "storeApps", new Func<string, KeyValuePair<string, string>[]>(only => apps.Where(app => only == null || app[0].Equals(only, StringComparison.OrdinalIgnoreCase)).Select(app => new KeyValuePair<string, string>(app[0], app[1])).ToArray())); }
    static string[] OwnLinks(FixtureConfig fixture) { string folder = ShortcutPlaces.StoreApps(fixture.StateDirectory); return Directory.Exists(folder) ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories) : new string[0]; }
    static string Rows(LauncherForm form) { return String.Join("|", ((List<KeyValuePair<string, string>>)Call(form, "AppCandidates")).Select(row => row.Key)); }
    static int Swap(string shortcut, string from, string to)
    {
        byte[] bytes = File.ReadAllBytes(shortcut), old = System.Text.Encoding.Unicode.GetBytes(from), next = System.Text.Encoding.Unicode.GetBytes(to); int swapped = 0;
        for (int at = 0; at + old.Length <= bytes.Length; at++) if (old.Select((value, i) => bytes[at + i] == value).All(same => same)) { Buffer.BlockCopy(next, 0, bytes, at, next.Length); swapped++; }
        File.WriteAllBytes(shortcut, bytes);
        return swapped;
    }
    public static void Store(string root, string source, Action<bool, string> check)
    {
        const string claude = "Claude_pzs8sxrjxfjjc!Claude"; string target = StoreApp.Target(SettingsApp), gone = StoreApp.Target("BetterIcon.NoSuchApp_8wekyb3d8bbwe!App");
        string[] others = { null, "", @"C:\Program Files\WindowsApps\Claude_20.1.0.0_x64__pzs8sxrjxfjjc\app\Claude.exe", @"shell:AppsFolder\{6D809377-6AF0-444B-8957-A3773F02200E}\Tool\tool.exe", @"shell:AppsFolder\Chrome", @"shell:AppsFolder\c8g?3`g_g@6xT%'L3!}$>M,MwdR0i~8-^]*!2-5@R", claude };
        string same = ProgramIdentity.Of(@"SHELL:appsfolder\CLAUDE_pzs8sxrjxfjjc!claude", ""), explorer = Environment.ExpandEnvironmentVariables(@"%windir%\explorer.exe");
        check(StoreApp.Of(StoreApp.Target(claude)) == claude && others.All(text => StoreApp.Of(text) == null) && ProgramIdentity.Of(StoreApp.Target(claude), "") == same && ProgramIdentity.Of(explorer, StoreApp.Target(claude)) == same &&
            ProgramIdentity.Of(explorer, @"C:\Temp") != same && StoreApp.IsThere(target) && !StoreApp.IsThere(gone) && StoreApp.Package(SettingsApp).StartsWith("windows.immersivecontrolpanel_", StringComparison.OrdinalIgnoreCase) && StoreApp.IsThere(explorer),
            "A Store app is told by its ID, which an update leaves as it is, in any case and also where File Explorer is to open it, and Windows says whether it is installed (" + same + "; " + StoreApp.Package(SettingsApp) + ")");

        FixtureConfig fixture = Settings(root, "store", new Dictionary<string, object>());
        string links = fixture.ShortcutDirectory[0], red = Picture(root, "store-red.png", Color.Firebrick), green = Picture(root, "store-green.png", Color.SeaGreen), own = null;
        AppUpdateTests.Session(source, fixture, true, async form => {
            Preferences live = (Preferences)Field(form, "preferences"); Label status = (Label)Field(form, "status");
            string none = Rows(form);
            Known(form, new[] { SettingsApp, "Claude" }, new[] { "BetterIcon.NoSuchApp_8wekyb3d8bbwe!App", "Chat: Classic" }, new[] { SettingsApp, "Setup and Help" }, new[] { SettingsApp, "PhotoCraft" }, new[] { SettingsApp, new string('x', 41) });
            string plain = Rows(form), classic = Shortcut(fixture, "Claude", Program(root, "Claude Classic", "claude.exe")); string[] rows = null;
            await Talk(form, () => (Task)Call(form, "AddAppFromDialog"), asked => {
                ListBox list = asked is AddAppDialog ? Part<ListBox>(asked, "AddAppList") : null; if (list == null || list.Items.Count == 0) return;
                rows = list.Items.Cast<object>().Select(row => row.ToString()).ToArray(); list.SelectedIndex = Array.IndexOf(rows, "Claude, " + BeyondTexts.StorePlace); Part<Button>(asked, "AddAppAccept").PerformClick();
            });
            string[] expected = { "Chat Classic", "Claude, " + Path.Combine(root, "beyond programs", "Claude Classic", "claude.exe"), "Claude, " + BeyondTexts.StorePlace, new string('x', 41) + ", " + BeyondTexts.RowName };
            check(none == "" && plain == "Chat Classic|Claude" && rows != null && rows.SequenceEqual(expected), "Add app lists the Store apps by their names beside the shortcuts, with their place where another has the same name (" + none + "; " + plain + "; " + String.Join(" | ", rows ?? new string[0]) + ")");

            // The list has the window's colors to its edge, also where it scrolls.
            string dress = "not shown";
            Known(form, Enumerable.Range(1, 60).Select(number => new[] { SettingsApp, "Tool " + (char)('A' + number / 26) + (char)('A' + number % 26) }).ToArray());
            await Talk(form, () => (Task)Call(form, "AddAppFromDialog"), asked => {
                ListBox list = asked is AddAppDialog ? Part<ListBox>(asked, "AddAppList") : null; if (list == null || list.Items.Count < 60) return;
                Application.DoEvents(); AppearancePalette palette = (AppearancePalette)Field(form, "appearancePalette"); MethodInfo look = typeof(AppearanceTests).GetMethod("SkinProblems", BindingFlags.Static | BindingFlags.NonPublic);
                dress = (string)look.Invoke(null, new object[] { list, list.Handle, -5, 0, palette });
                using (Bitmap image = new Bitmap(list.Width, list.Height)) { list.DrawToBitmap(image, new Rectangle(Point.Empty, list.Size)); if (dress == null && image.GetPixel(0, 0).ToArgb() != palette.Border.ToArgb()) dress = "the edge was " + image.GetPixel(0, 0); }
                asked.DialogResult = DialogResult.Cancel;
            });
            check(dress == null, "The list of Add app has the theme's scroll bar and border (" + dress + ")");
            Known(form, new[] { SettingsApp, "Claude" }, new[] { "BetterIcon.NoSuchApp_8wekyb3d8bbwe!App", "Chat: Classic" });

            string[] made = OwnLinks(fixture); own = made.FirstOrDefault(); LinkInfo info = own == null ? new LinkInfo() : ShellLink.Read(own); LauncherTile tile = Tile(form, "Claude"); AddedApp record = Record(form, "claude");
            check(made.Length == 1 && Path.GetFileName(own) == "Claude.lnk" && info.StoreApp == SettingsApp && info.Target == "" && Directory.GetFiles(links).SequenceEqual(new[] { classic }) && status.Text == String.Format(BeyondTexts.AddedStore, "Claude") && tile != null && tile.Entry.Application == "claude" &&
                tile.Entry.Shortcut == own && tile.Entry.Target == target && record != null && record.Programs.Length == 1 && record.Programs[0].Target == target && record.Others.Length == 1 && Tiles(form) == "Claude claude" && Rows(form) == "Chat Classic|Claude",
                "A Store app that was chosen there has a tile, by a shortcut in BetterIcon's own folder. Nothing is put on the Desktop or in the Start menu, and the other program of its name is left alone (" + String.Join(", ", made) + "; " + info.StoreApp + "; " + status.Text + "; " + Tiles(form) + "; " + Rows(form) + ")");
            // Its own picture until it has another.
            Func<Bitmap> shown = () => ((List<Bitmap>)Field(form, "appArtwork"))[Tile(form, "Claude").ImageIndex];
            Func<Bitmap, Bitmap, double> apart = (one, two) => Enumerable.Range(0, 256).Average(i => { int x = i % 16, y = i / 16; Color a = one.GetPixel((2 * x + 1) * one.Width / 32, (2 * y + 1) * one.Height / 32), b = two.GetPixel((2 * x + 1) * two.Width / 32, (2 * y + 1) * two.Height / 32); return Math.Abs(a.A - b.A) + Math.Abs(a.R - b.R) * a.A / 255.0 + Math.Abs(a.G - b.G) * a.A / 255.0; });
            double first; using (Bitmap picture = StoreApps.Picture(SettingsApp, 128)) first = apart(picture, shown());
            string before = Digest(own); await Choose(form, tile, red); LinkInfo dressed = ShellLink.Read(own); Color center = shown().GetPixel(shown().Width / 2, shown().Height / 2);
            check(first < 12 && Dressed(fixture, own) && dressed.StoreApp == SettingsApp && dressed.LaunchFingerprint == info.LaunchFingerprint && center.ToArgb() == Color.Firebrick.ToArgb() && await Planned(form) == "Claude claude Ready",
                "The tile shows the app's own picture, then the icon that is chosen for it, and its shortcut opens the same app as before (" + first.ToString("0.0") + "; " + IconOf(own) + "; " + center + ")");
            string twice = await Add(form, target), missing = await Add(form, gone), unknown = await Add(form, StoreApp.Target(claude));
            check(twice == String.Format(BeyondTexts.AlreadyAdded, "Claude") && missing == BeyondTexts.StoreGone && unknown == BeyondTexts.StoreGone && live.AddedApps.Length == 1, "A Store app is added once, and one that isn't installed is refused with the reason (" + twice + " | " + missing + " | " + unknown + ")");

            // The window that is open of it is known by the same ID, whatever file runs it.
            List<OpenWindow> open = new List<OpenWindow> { new OpenWindow { Handle = new IntPtr(1), Id = "Other_8wekyb3d8bbwe!App", Program = @"C:\Windows\System32\ApplicationFrameHost.exe", Options = "" }, new OpenWindow { Handle = new IntPtr(2), Id = SettingsApp.ToUpperInvariant(), Program = @"C:\Any\version\app.exe", Options = "--of-its-own" } };
            AppUpdateTests.Set(form, "openWindows", new Func<IList<OpenWindow>>(() => open.ToArray()));
            OpenWindow window = await (Task<OpenWindow>)Call(form, "FindWindow", Tile(form, "Claude").Entry); open.RemoveAt(1); OpenWindow closed = await (Task<OpenWindow>)Call(form, "FindWindow", Tile(form, "Claude").Entry);
            check(window != null && window.Handle == new IntPtr(2) && closed == null, "A click on its tile finds the app's open window by the app's ID, and no other app's (" + (window == null ? "none" : window.Id) + ", " + (closed == null ? "none" : closed.Id) + ")");
            check(((Dictionary<string, string>)Call(form, "AddedPrograms")).Count == 0 && before != Digest(own), "A Store app names no program whose file types BetterIcon could change");
            return false;
        });

        // An update of the app, as its shortcut sees it: the version it was made for is no longer there. Then a restart.
        string version = StoreApp.Package(SettingsApp).Split('_')[1], older = version.Substring(0, version.Length - 1) + (version.EndsWith("1", StringComparison.Ordinal) ? "2" : "1"); int swapped = Swap(own, version, older);
        AppUpdateTests.Session(source, fixture, true, async form => {
            Preferences live = (Preferences)Field(form, "preferences"); Label status = (Label)Field(form, "status"); List<string> asked = new List<string>();
            Known(form, new[] { SettingsApp, "Claude" });
            bool stays = Tiles(form) == "Claude claude" && ShellLink.Read(own).StoreApp == SettingsApp && Dressed(fixture, own);
            await Step(form, () => (Task)Call(form, "RemoveAddedApp", "claude", true), BeyondTexts.RemoveTitle, true, asked);
            check(stays && asked.Any(words => words == String.Format(BeyondTexts.RemoveQuestion, "Claude")) && !asked.Contains(BeyondTexts.RemoveKeep) && status.Text == String.Format(BeyondTexts.Removed, "Claude") && OwnLinks(fixture).Length == 0 && live.AddedApps.Length == 0 && Tiles(form) == "",
                "After an update of the app and a restart it is still there with its icon. Remove says nothing of BetterIcon's own shortcut and takes it along (" + swapped + " places; " + stays + "; " + String.Join(" / ", asked.Distinct()) + "; " + status.Text + "; " + OwnLinks(fixture).Length + ")");

            // The user has a shortcut to it on the Desktop, as Windows makes one, and another by File Explorer.
            string desktop = Path.Combine(links, "Claude.lnk"), mine = Path.Combine(links, "My Assistant.lnk"); File.Delete(desktop); ShellLink.Create(desktop, target, null); Link(mine, explorer, target); string untouched = Digest(desktop);
            string rows = Rows(form), byShortcut = await Add(form, desktop), one = Tiles(form); int two = Record(form, "claude") == null ? 0 : ((Catalog)Field(form, "catalog")).Apps.Count(app => app.Application == "claude"); await Choose(form, Tile(form, "Claude"), green);
            bool both = Dressed(fixture, desktop) && OwnLinks(fixture).Length == 1 && Dressed(fixture, OwnLinks(fixture)[0]) && !Dressed(fixture, mine);
            File.Delete(desktop); await Refresh(form); string without = Tiles(form);
            check(rows == "Claude|My Assistant" && byShortcut == null && one == "Claude claude" && two == 2 && both && without == "Claude claude", "A shortcut the user has to the app belongs to it, with one row and one tile for both. Deleted, it doesn't take the tile along (" + rows + "; " + byShortcut + "; " + one + "; " + two + "; " + both + "; " + without + ")");
            string another = await Add(form, mine); check(another == null && Tiles(form) == "Claude claude|My Assistant myassistant" && OwnLinks(fixture).Length == 1 && Rows(form) == "", "One under another name is an app of its own, as with any program (" + another + "; " + Tiles(form) + "; " + Rows(form) + ")");
            await Step(form, () => (Task)Call(form, "RemoveAddedApp", "myassistant", false)); File.Delete(mine);

            // Another program's name says nothing: a Store app is no app of ArtCraft's.
            ShellLink.Create(Path.Combine(links, "PhotoCraft.lnk"), target, null); await Refresh(form); string craft = Tiles(form); File.Delete(Path.Combine(links, "PhotoCraft.lnk"));
            // It is uninstalled. The app stays in the list, to be removed or to come back.
            string link = OwnLinks(fixture).Single(); Swap(link, "windows.immersivecontrolpanel", "windows.immersivecontrolpanex"); live.AddedApps = live.AddedApps.Select(app => { AddedApp away = app.Copy(); away.Programs = new[] { new AddedProgram { Target = target.Replace("panel_", "panex_"), Arguments = "" } }; return away; }).ToArray();
            await Refresh(form); string left = Tiles(form); int kept = live.AddedApps.Length; await Step(form, () => (Task)Call(form, "RemoveAddedApp", "claude", false));
            check(craft == "Claude claude" && left == "" && kept == 1 && OwnLinks(fixture).Length == 0 && live.AddedApps.Length == 0, "A shortcut to a Store app is never ArtCraft's. An uninstalled one has no tile, and can still be removed (" + craft + "; " + left + "; " + kept + "; " + OwnLinks(fixture).Length + ")");

            // The program file of a package. The folder has the version in its name, and an update moves it.
            string package = Path.Combine(root, "WindowsApps", "windows.immersivecontrolpanel_1.0.0.0_x64__cw5n1h2txyewy"), program = Path.Combine(package, "app", "Claude.exe"), helper = Path.Combine(package, "app", "helper.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(program)); foreach (string file in new[] { program, helper }) File.Copy(Path.Combine(root, "LaunchProbe.exe"), file);
            Action<string> manifest = more => File.WriteAllText(Path.Combine(package, "AppxManifest.xml"), "<?xml version=\"1.0\"?><Package xmlns=\"urn:x\"><Applications><Application Id=\"microsoft.windows.immersivecontrolpanel\" Executable=\"app/claude.exe\"/>" + more + "</Applications></Package>");
            manifest(""); string byFile = await Add(form, program), found = Tiles(form) + " " + Directory.GetFiles(links).Length; await Step(form, () => (Task)Call(form, "RemoveAddedApp", "claude", false));
            string soonDead = Shortcut(fixture, "Claude", program), byLink = await Add(form, soonDead); found += " " + OwnLinks(fixture).Length + " " + Record(form, "claude").Programs.Single().Target.Equals(target); await Step(form, () => (Task)Call(form, "RemoveAddedApp", "claude", false)); File.Delete(soonDead);
            string byHelper = await Add(form, helper); int alone = live.AddedApps.Length; await Step(form, () => (Task)Call(form, "RemoveAddedApp", "claude", false));
            manifest("<Application Id=\"Second\" Executable=\"app/second.exe\"/>"); string unclear = await Add(form, helper); File.Delete(Path.Combine(package, "AppxManifest.xml")); string silent = await Add(form, program), says = String.Format(BeyondTexts.StoreFile, "helper.exe");
            check(byFile == null && byLink == null && found == "Claude claude 0 1 True" && byHelper == null && alone == 1 && unclear == says && silent == says.Replace("helper", "Claude") && live.AddedApps.Length == 0,
                "Browse takes the program file of a Store app, or a shortcut to that, for the app itself, and where it can't tell which one that is, it says to choose it in the list (" + byFile + "; " + found + "; " + byHelper + "; " + unclear + "; " + silent + ")");

            // 1.42 added such a file as any program, with a shortcut in the Start menu. The next update made it a dead one.
            string start = Path.Combine(links, "Claude.lnk"); MadeShortcut old = (MadeShortcut)Shared("MakeShortcut", start, program, "Claude"); Directory.Delete(Path.Combine(root, "WindowsApps"), true);
            Call(form, "KeepAddedApp", null, new AddedApp { Name = "Claude", Programs = new[] { new AddedProgram { Target = program, Arguments = "" } }, Made = old }); await Refresh(form); string dead = Tiles(form);
            string anew = await Add(form, target); AddedApp now = Record(form, "claude");
            check(dead == "" && anew == null && Tiles(form) == "Claude claude" && !File.Exists(start) && live.AddedApps.Length == 1 && live.CustomApps.SequenceEqual(new[] { "Claude" }) && now.Programs.Single().Target == target && OwnLinks(fixture).Contains(now.Made.Path),
                "A Store app that was added by its file, and lost at the next update, can be added again as the same app. BetterIcon's dead shortcut goes (" + dead + "; " + anew + "; " + Tiles(form) + "; " + File.Exists(start) + "; " + live.AddedApps.Length + ")");
            await Step(form, () => (Task)Call(form, "RemoveAddedApp", "claude", false));

            // A pack with an icon for it offers it like any other app on this PC.
            string folder = Path.Combine(root, "store pack"); Directory.CreateDirectory(Path.Combine(folder, "Beyond")); File.Copy(red, Path.Combine(folder, "PhotoCraft.png"), true); foreach (string name in new[] { "Claude", "Not Here" }) File.Copy(red, Path.Combine(folder, "Beyond", name + ".png"), true);
            ThemeEntry pack = ((PackLibrary)Field(form, "library")).Import(folder); Call(form, "ReloadPacks", pack.Id, null); await AppUpdateTests.Until(() => !(bool)Field(form, "busy"), 60); List<string> offer = new List<string>(); string changes = "none";
            await Talk(form, () => (Task)Call(form, "ApplyTheme"), window => {
                if (window is IconChangeDialog) { changes = String.Join("|", Words(window).Where(words => words.Contains("Claude")).Take(1)) + "shown"; window.DialogResult = DialogResult.OK; return; }
                if (window.Text == BeyondTexts.OfferTitle) { offer.AddRange(Words(window)); window.DialogResult = DialogResult.OK; }
            });
            check(offer.Contains(String.Format(BeyondTexts.OfferOne, pack.PackTitle, "Claude")) && Tiles(form) == "Claude claude" && OwnLinks(fixture).Length == 1 && Dressed(fixture, OwnLinks(fixture)[0]),
                "A pack that has an icon for a Store app on this PC offers to add it, and then gives it its icon (" + String.Join(" / ", offer) + "; " + changes + "; " + Tiles(form) + "; " + status.Text + ")");
            // Off, the setting gives it its own icon back, and keeps it for later.
            await Step(form, () => (Task)Call(form, "ToggleBeyond"), BeyondTexts.OffTitle, true); bool off = Tiles(form) == "" && OwnLinks(fixture).Length == 1 && !Dressed(fixture, OwnLinks(fixture)[0]);
            await Step(form, () => (Task)Call(form, "ToggleBeyond")); check(off && Tiles(form) == "Claude claude", "The setting for icons beyond ArtCraft turns it off and on again like any added app (" + off + "; " + Tiles(form) + ")");
            return false;
        });
    }

    // A shortcut as Windows Installer makes one: it opens a picture and names its product beside that, which is not installed here.
    static string InstallerShortcut(FixtureConfig fixture, string name, string picture, Guid product, Guid component)
    {
        const string digits = "!$%&'()*+,-.0123456789=?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[]^_`abcdefghijklmnopqrstuvwxyz{}~";
        Func<Guid, string> packed = id => String.Concat(Enumerable.Range(0, 20).Select(at => { uint part = BitConverter.ToUInt32(id.ToByteArray(), at / 5 * 4); for (int n = at % 5; n > 0; n--) part /= 85; return digits[(int)(part % 85)]; }));
        string path = Shortcut(fixture, name, picture), text = packed(product) + "Main>" + packed(component);
        // Behind the header's flags the file has blocks of data, each with its size and its kind, and a size of 0 at the end.
        List<byte> bytes = File.ReadAllBytes(path).ToList(); bytes[0x15] |= 0x10; bytes.RemoveRange(bytes.Count - 4, 4);
        bytes.AddRange(BitConverter.GetBytes(0x314)); bytes.AddRange(BitConverter.GetBytes(0xA0000006));
        bytes.AddRange(System.Text.Encoding.ASCII.GetBytes(text.PadRight(260, '\0'))); bytes.AddRange(System.Text.Encoding.Unicode.GetBytes(text.PadRight(260, '\0'))); bytes.AddRange(new byte[4]);
        File.WriteAllBytes(path, bytes.ToArray());
        return path;
    }
    // What Add app... lists, and the offer of a pack's apps.
    public static void Lists(string root, string source, Action<bool, string> check)
    {
        FixtureConfig fixture = Settings(root, "lists", new Dictionary<string, object>());
        string links = fixture.ShortcutDirectory[0], text = Path.Combine(root, "Schedule.txt"), batch = Path.Combine(root, "run me.cmd"), missing = Path.Combine(root, "Old Tool", "tool.exe"), red = Picture(root, "lists-red.png", Color.Firebrick);
        File.WriteAllText(text, "Nothing."); File.WriteAllText(batch, "@exit");
        // The broken one of two comes first.
        Shortcut(fixture, "A\\Good Tool", missing); string good = Shortcut(fixture, "B\\Good Tool", Program(root, "Good", "good.exe"));
        Shortcut(fixture, "Broken Tool", missing); Shortcut(fixture, "Reading List", text); Shortcut(fixture, "Projects", root); Shortcut(fixture, "Batch Job", batch); Shortcut(fixture, new string('x', 41), Program(root, "Long", "long.exe"));
        string east = Program(root, "East", "compass.exe"), west = Program(root, "West", "compass.exe"), eastLink = Shortcut(fixture, "East\\Compass", east), westLink = Shortcut(fixture, "West\\Compass", west);
        Shortcut(fixture, "West\\Compass Copy", west, "--new-window");
        Guid product = new Guid("0B7D3E1A-52C4-4F86-9A1D-6E0F2C8B7A35"), component = new Guid("D4C1A9F2-7B36-4E58-8C0A-13F5E7B2946D"); string installed = InstallerShortcut(fixture, "Installer Tool", red, product, component);
        AppUpdateTests.Session(source, fixture, true, async form => {
            Preferences live = (Preferences)Field(form, "preferences"); Label status = (Label)Field(form, "status");
            // The window reads a shortcut on its own thread, the list of Add app... and most others beside it, where Windows Installer once gave no answer.
            LinkInfo near = ShellLink.Read(installed), beside = await Task.Run(() => ShellLink.Read(installed)); string names = product.ToString("B").ToUpperInvariant() + "|Main|" + component.ToString("B").ToUpperInvariant();
            check(near.Advertised && near.InstallerIdentity == names && beside.InstallerIdentity == names && beside.LaunchFingerprint == near.LaunchFingerprint, "A shortcut of Windows Installer's is read alike on every thread: it names its product, and the picture it opens is not its program (" + near.InstallerIdentity + "; " + beside.InstallerIdentity + "; " + beside.LaunchTarget + ")");
            string[] rows = null; string reading = null, none = null, gray = null, one = null; int step = 0;
            await Talk(form, () => (Task)Call(form, "AddAppFromDialog"), asked => {
                if (!(asked is AddAppDialog)) { asked.DialogResult = DialogResult.Cancel; return; }
                ListBox list = Part<ListBox>(asked, "AddAppList"); TextBox search = Part<TextBox>(asked, "AddAppSearch"); Label empty = Part<Label>(asked, "AddAppEmpty"); Button add = Part<Button>(asked, "AddAppAccept");
                if (step == 0) { if (list.Items.Count == 0) { reading = empty.Visible ? empty.Text : "hidden"; return; } rows = list.Items.Cast<object>().Select(row => row.ToString()).ToArray(); step++; }
                else if (step == 1) { search.Text = "nothing like this"; none = (list.Visible ? "list " : "") + empty.Text + " " + add.Enabled; search.Text = "broken"; gray = list.Items.Count + " " + add.Enabled; search.Text = "compass"; one = list.Items.Count + " " + add.Enabled + " " + list.SelectedIndex; step++; }
                else if (step == 2) { list.SelectedIndex = 1; step++; add.PerformClick(); }
            });
            string[] expected = { "Batch Job", "Compass, " + east, "Compass, " + west, "Compass Copy", "Good Tool", "Broken Tool, " + String.Format(BeyondTexts.RowGone, missing), "Installer Tool, " + BeyondTexts.RowNotInstalled, "Projects, " + String.Format(BeyondTexts.RowFolder, root), "Reading List, " + String.Format(BeyondTexts.RowDocument, text), new string('x', 41) + ", " + BeyondTexts.RowName };
            string added = Tiles(form), programs = ProgramsOf(Record(form, "compass"));
            check(rows != null && rows.SequenceEqual(expected) && (reading == null || reading == BeyondTexts.Reading) && none == String.Format(BeyondTexts.NoMatch, "nothing like this") + " False" && gray == "1 False" && one == "3 True 0" && added == "Compass compass" && programs == "West\\compass.exe",
                "Add app lists one row for each name and program, with the place where two share a name, then in gray what can't be added and why; a search with no result says so, and the row that is picked is the program that is added (" + String.Join(" | ", rows ?? new string[0]) + "; " + reading + "; " + none + "; " + gray + "; " + one + "; " + added + " " + programs + ")");
            string broken = await Add(form, Path.Combine(links, "Broken Tool.lnk")), document = await Add(form, Path.Combine(links, "Reading List.lnk")), byFile = await Add(form, west), byOther = await Add(form, east);
            check(broken == BeyondTexts.ProgramGone && document == BeyondTexts.NoProgram && byFile == String.Format(BeyondTexts.AlreadyAdded, "Compass") && byOther == null && Tiles(form) == "Compass compass|Compass compassalso2" && !Directory.GetFiles(links, "*.lnk").Any(path => path.Contains("compass")),
                "A shortcut whose program is gone and one to a document are refused, each with its reason; a program file is the app of the shortcut that starts it (" + broken + " | " + document + " | " + byFile + " | " + byOther + " | " + Tiles(form) + ")");
            // The list leaves the added apps out until one is looked for, and then says that it is there. Hidden, removed and added again Good Tool shows, and
            // a Compass that is hidden stays so. Lone Tool's shortcut is gone, so nothing starts it: Browse brings it back. Setup Tool is among those that are left
            // out for their names, until the user adds it. Far Tool is on a drive that isn't there now.
            string known = "", lone = Shortcut(fixture, "Lone Tool", Program(root, "Lone", "lone.exe")); await Add(form, good); await Add(form, lone); File.Delete(lone);
            await Add(form, Shortcut(fixture, "Setup Tool", Program(root, "Setup", "setup tool.exe"))); Shortcut(fixture, "Setup Other", Program(root, "Setup", "setup other.exe"));
            string far = Enumerable.Range('D', 23).Select(letter => (char)letter + @":\").First(drive => !Directory.Exists(drive)) + @"Far\far.exe"; Shortcut(fixture, "Far Tool", far);
            live.CustomApps = live.CustomApps.Concat(new[] { "Far Tool" }).ToArray(); live.AddedApps = live.AddedApps.Concat(new[] { new AddedApp { Name = "Far Tool", Key = "fartool", Programs = new[] { new AddedProgram { Target = far, Arguments = "" } } } }).ToArray(); await Refresh(form);
            Func<Task> searches = () => Talk(form, () => (Task)Call(form, "AddAppFromDialog"), asked => {
                if (!(asked is AddAppDialog)) { asked.DialogResult = DialogResult.Cancel; return; }
                ListBox list = Part<ListBox>(asked, "AddAppList"); if (list.Items.Count == 0) return;
                known += list.Items.Cast<AddAppRow>().Count(row => row.Added) + " unasked; ";
                foreach (string typed in new[] { "compass", "good", "lone", "setup", "far" }) { Part<TextBox>(asked, "AddAppSearch").Text = typed; Label empty = Part<Label>(asked, "AddAppEmpty"); known += String.Join(" | ", list.Items.Cast<object>()) + (empty.Visible ? empty.Text : "") + " " + Part<Button>(asked, "AddAppAccept").Enabled + "; "; }
                asked.DialogResult = DialogResult.Cancel;
            });
            await searches(); Call(form, "HideApp", Tile(form, "Good Tool").Entry); Call(form, "HideApp", Tile(form, "Compass").Entry); await searches(); string twice = await Add(form, good);
            await Step(form, () => (Task)Call(form, "RemoveAddedApp", "goodtool", false)); string still = String.Join("|", live.HiddenApps); string back = await Add(form, good); LauncherTile seen = Tile(form, "Good Tool");
            check(twice == String.Format(BeyondTexts.AlreadyHidden, "Good Tool") && known == "0 unasked; Compass Copy | Compass, " + BeyondTexts.RowAdded + " | Compass, " + BeyondTexts.RowAdded + " True; Good Tool, " + BeyondTexts.RowAdded + " False; " + String.Format(BeyondTexts.NoMatch, "lone") + " False; Setup Tool, " + BeyondTexts.RowAdded + " False; Far Tool, " + BeyondTexts.RowAdded + " False; " +
                "0 unasked; Compass Copy | Compass, " + BeyondTexts.RowAdded + " | Compass, " + BeyondTexts.RowHidden + " True; Good Tool, " + BeyondTexts.RowHidden + " False; " + String.Format(BeyondTexts.NoMatch, "lone") + " False; Setup Tool, " + BeyondTexts.RowAdded + " False; Far Tool, " + BeyondTexts.RowAdded + " False; " && still.Contains("Good Tool") && back == null && seen != null && !seen.Hidden &&
                live.HiddenApps.Length == 1 && live.HiddenApps[0].StartsWith("Compass|", StringComparison.Ordinal) && status.Text == String.Format(BeyondTexts.Added, "Good Tool") && AppUpdateTests.Saved(fixture).HiddenApps.SequenceEqual(live.HiddenApps),
                "A search in Add app shows the apps that are added too, whatever their names, in gray, and says so and which are hidden from the Launcher, but not one that nothing starts any more; one that was hidden shows when it is added anew, and the others stay hidden (" + twice + "; " + known + still + "; " + back + "; " + (seen == null ? "no tile" : seen.Hidden + "") + "; " + String.Join(",", live.HiddenApps) + "; " + status.Text + ")");
            Call(form, "ShowHiddenApps", live.HiddenApps[0]); foreach (string key in new[] { "goodtool", "lonetool", "setuptool", "fartool" }) await Step(form, () => (Task)Call(form, "RemoveAddedApp", key, false));
            string soonExe = Program(root, "Soon Gone", "soon.exe"), soon = Shortcut(fixture, "Soon Gone", soonExe); string told = "";
            await Talk(form, () => (Task)Call(form, "AddAppFromDialog"), asked => {
                if (!(asked is AddAppDialog)) { told += String.Join("|", Words(asked).Where(line => line.Length > 0)) + (asked.AcceptButton == asked.CancelButton ? "" : ", two answers") + ";"; asked.DialogResult = DialogResult.Cancel; return; }
                ListBox list = Part<ListBox>(asked, "AddAppList"); int row = list.Items.Cast<object>().ToList().FindIndex(entry => entry.ToString() == "Soon Gone"); if (row < 0) return;
                list.SelectedIndex = row; File.Delete(soonExe); Part<Button>(asked, "AddAppAccept").PerformClick();
            });
            check(told == BeyondTexts.AddTitle + "|" + BeyondTexts.ProgramGone + "|" + BeyondTexts.Close + ";" && status.Text == BeyondTexts.ProgramGone && Record(form, "soongone") == null, "When an app that was chosen in the window can't be added, a window says why, once and with nothing to answer, and so does the line (" + told + " " + status.Text + ")"); File.Delete(soon);
            live.AddedApps = new AddedApp[0]; live.CustomApps = new string[0]; await Refresh(form);

            // A pack with art for many: a box for each app here, all checked. A key that several programs have is left out.
            foreach (string name in new[] { "Alpha App", "Beta App", "Gamma App" }) Shortcut(fixture, name, Program(root, name, "app.exe"));
            string folder = Path.Combine(root, "offer pack"); Directory.CreateDirectory(Path.Combine(folder, "Beyond")); File.Copy(red, Path.Combine(folder, "PhotoCraft.png"), true);
            foreach (string name in new[] { "Alpha App", "Beta App", "Gamma App", "Compass", "Broken Tool", "Not Here" }) File.Copy(red, Path.Combine(folder, "Beyond", name + ".png"), true);
            ThemeEntry pack = ((PackLibrary)Field(form, "library")).Import(folder);
            Call(form, "ReloadPacks", pack.Id, null); await AppUpdateTests.Until(() => !(bool)Field(form, "busy"), 60);
            List<string> words = new List<string>(); string buttons = ""; bool scope = false; live.HiddenApps = new[] { "Alpha App", "Beta App" };
            await Talk(form, () => (Task)Call(form, "ApplyTheme"), asked => {
                if (asked is IconChangeDialog) { scope = true; asked.DialogResult = DialogResult.Cancel; return; }
                if (asked.Text != BeyondTexts.OfferTitle) return;
                words.AddRange(Words(asked)); Button yes = Part<Button>(asked, "AppChoiceAccept");
                CheckBox[] boxes = Part<Panel>(asked, "AppChoiceList").Controls[0].Controls.OfType<CheckBox>().ToArray();
                buttons = String.Join(",", boxes.Select(box => box.Text + (box.Checked ? "+" : "-"))) + " " + yes.Text; boxes[1].Checked = false; buttons += " " + yes.Text; boxes[0].Checked = false; buttons += " " + yes.Text; boxes[0].Checked = true;
                yes.PerformClick();
            });
            string offered = Tiles(form), said = status.Text, off = String.Join(",", live.HiddenApps); live.HiddenApps = new string[0];
            // The one left out is not offered again.
            string asks = "nothing"; Task<bool> offer = null; ThemeEntry now = ((PackLibrary)Field(form, "library")).VisibleThemes(new ThemeEntry[0]).Single(theme => theme.LibraryId == pack.LibraryId);
            await Talk(form, () => offer = (Task<bool>)Call(form, "OfferBeyondApps", now), asked => { asks = asked.Text; asked.DialogResult = DialogResult.Cancel; });
            check(buttons == "Alpha App+,Beta App+,Gamma App+ Add 3 apps Add 2 apps Add 1 app" && scope && offered == "Alpha App alphaapp|Gamma App gammaapp" && said == "Added 2 apps. No icons changed." && words.Any(line => line.Contains("They stay added if you cancel the icon changes.")) && asks == "nothing" && !offer.Result && off == "Beta App",
                "A pack with icons for several apps on this PC offers each with a check box. The button follows them, the apps stay when the icon changes are cancelled, also one that was hidden before shows, and one that was left out is not offered again (" + buttons + "; " + offered + "; " + said + "; " + asks + "; " + off + ")");

            // 1.39 to 1.44 could remember an app by the picture its Windows Installer shortcut shows: one of the program's own, for everyone or for this
            // user, or the icon it had from BetterIcon. The shortcut of its name says which program it is, also where that one passed for another's.
            const string shown = @"\Installer\{0B7D3E1A-52C4-4F86-9A1D-6E0F2C8B7A35}\ARPPRODUCTICON.exe";
            Func<string, string, AddedApp> pictured = (name, picture) => new AddedApp { Name = name, Programs = new[] { new AddedProgram { Target = picture, Arguments = "" } } };
            string everyone = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + shown; AddedApp gamma = pictured("Gamma App", Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) + @"\Microsoft" + shown);
            gamma.Others = new[] { new AddedProgram { Target = Program(root, "Gamma App", "app.exe"), Arguments = "", Shortcuts = new[] { Path.Combine(root, "gone", "Gamma App.lnk") } } };
            live.AddedApps = new[] { pictured("Alpha App", everyone), pictured("Beta App", Path.Combine(fixture.StateDirectory, "icons", "tool", "betaapp-1.ico")), gamma, pictured("Good-Tool", everyone), pictured("Reading List", everyone) };
            live.CustomApps = live.AddedApps.Select(app => app.Name).ToArray(); await Refresh(form); string found = String.Join(" ", live.AddedApps.Select(ProgramsOf));
            check(found == "Alpha App\\app.exe Beta App\\app.exe Gamma App\\app.exe " + ProgramsOf(pictured("Good-Tool", everyone)) + " " + ProgramsOf(pictured("Reading List", everyone)) && Tiles(form) == "Alpha App alphaapp|Beta App betaapp|Gamma App gammaapp", "An app that was remembered by the picture of its Windows Installer shortcut is the program its shortcut starts, whichever picture that was, and one without a shortcut of its name, or with one to a document, stays as it is (" + found + "; " + Tiles(form) + ")");

            // BetterIcon once had room for 64. The next one is an app like the others, for the worker too, which changes its icon.
            live.AddedApps = new AddedApp[0]; live.CustomApps = Enumerable.Range(1, 64).Select(number => "Filler " + number).ToArray(); await Refresh(form);
            string next = await Add(form, good); LauncherTile last = Tile(form, "Good Tool"); if (last != null) await Choose(form, last, red);
            check(next == null && live.AddedApps.Length == 65 && last != null && Dressed(fixture, good), "An app that is added after 64 others has a tile, and gets the icon that is chosen for it (" + next + "; " + live.AddedApps.Length + "; " + Tiles(form) + "; " + status.Text + ")");

            // With two places left of the 500 all three are listed and two are checked. The third waits until one of those is not.
            ((HashSet<string>)Field(form, "declinedBeyond")).Clear();
            live.AddedApps = new AddedApp[0]; live.CustomApps = Enumerable.Range(1, ArtCraftApps.MoreCustom - 2).Select(number => "Filler " + number).ToArray(); await Refresh(form);
            words.Clear(); string room = "", left = "BetterIcon keeps up to 500 added apps, so there is room for 2 of these 3.";
            await Talk(form, () => offer = (Task<bool>)Call(form, "OfferBeyondApps", pack), asked => {
                CheckBox[] boxes = Part<Panel>(asked, "AppChoiceList").Controls[0].Controls.OfType<CheckBox>().ToArray(); Button yes = Part<Button>(asked, "AppChoiceAccept"); words.AddRange(Words(asked));
                Func<string> look = () => String.Join(",", boxes.Select(box => box.Text.Replace(" App", "") + (box.Checked ? "+" : box.Enabled ? "-" : " waits"))) + " " + yes.Text;
                room = look(); boxes[0].Checked = false; room += " / " + look(); boxes[2].Checked = true; room += " / " + look(); asked.DialogResult = DialogResult.Cancel;
            });
            // Art for the files of the same apps, and no icons for them.
            ((HashSet<string>)Field(form, "declinedBeyond")).Clear(); pack.BeyondFileIcons = pack.BeyondIcons; pack.BeyondIcons = null; string about = null;
            await Talk(form, () => (Task)Call(form, "OfferBeyondApps", pack), asked => { about = Words(asked).FirstOrDefault(line => line.Contains(" also has ")); asked.DialogResult = DialogResult.Cancel; });
            string full = null; live.CustomApps = live.CustomApps.Concat(new[] { "Filler 499", "Filler 500" }).ToArray(); await Refresh(form); full = await Add(form, good);
            check(room == "Alpha+,Beta+,Gamma waits Add 2 apps / Alpha-,Beta+,Gamma- Add 1 app / Alpha waits,Beta+,Gamma+ Add 2 apps" && words.Any(line => line.EndsWith("\r\n\r\n" + left, StringComparison.Ordinal)) && !offer.Result && full == BeyondTexts.TooMany && live.AddedApps.Length == 500 &&
                about != null && about.StartsWith("offer pack also has artwork for the files of these apps on this PC.\r\n\r\nAdd them to BetterIcon, so that their files get their icons too?", StringComparison.Ordinal) && about.EndsWith("\r\n\r\n" + left, StringComparison.Ordinal),
                "With little room left of the 500, the offer lists every app and says how many of them have room, and for file art that it is about their files (" + room + "; " + full + "; " + about + ")");
            return false;
        });
        Added(root, source, check);
    }
    // Added apps with shortcuts that all users share: Windows is asked once for all of them, the question says so before, and after
    // a no nothing has changed. Disposable folders stand in for the shared ones, and the fixture's probe for Windows' answer.
    public static void Permission(string root, string source, Action<bool, string> check)
    {
        FixtureConfig fixture = Settings(root, "permission", new Dictionary<string, object>()); string state = fixture.StateDirectory, folder = Path.Combine(root, "permission-shared"), shared = Path.Combine(folder, "links"), records = Path.Combine(folder, "state"), art = Path.Combine(root, "Common pack");
        foreach (string path in new[] { shared, Path.Combine(records, "packs"), Path.Combine(art, "Beyond") }) Directory.CreateDirectory(path);
        fixture.SharedShortcutDirectory = new[] { shared }; fixture.SharedStateDirectory = records;
        string[] names = { "Common One", "Common Two", "Own Three", "Own Four" }, own = names.Select(name => Shortcut(fixture, name, Program(root, name, "app.exe"))).ToArray(), common = own.Take(2).Select(path => Path.Combine(shared, Path.GetFileName(path))).ToArray();
        foreach (string path in common) File.Copy(Path.Combine(fixture.ShortcutDirectory[0], Path.GetFileName(path)), path);
        string red = Picture(root, "permission-red.png", Color.Firebrick); foreach (string name in names) File.Copy(red, Path.Combine(art, "Beyond", name + ".png"), true);
        AppUpdateTests.Session(source, fixture, true, async form => {
            Preferences live = (Preferences)Field(form, "preferences"); Label status = (Label)Field(form, "status"); List<string> seen = new List<string>();
            foreach (string path in own) await Add(form, path);
            ThemeEntry pack = ((PackLibrary)Field(form, "library")).Import(art);
            // Both places as an Apply with permission leaves them. The shared one's records are written as somebody's own and marked then.
            FileTypeTests.CopyFolder(Path.Combine(state, "packs"), Path.Combine(records, "packs"));
            foreach (WorkerClient client in new[] { (WorkerClient)Field(form, "worker"), new WorkerClient(source, new FixtureConfig { ShortcutDirectory = new[] { shared }, StateDirectory = records }) }) {
                WorkerReply preview = await client.Run(new WorkerRequest { Action = "Preview", Theme = pack.Id, Scope = "CurrentUser" }, false);
                await client.Run(new WorkerRequest { Action = "Apply", Theme = pack.Id, Scope = "CurrentUser", ExpectedPlan = preview.Plan }, false);
            }
            string manifest = Path.Combine(records, "manifest.json"); var record = AppUpdateTests.Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(manifest)); record["Scope"] = "AllUsers"; File.WriteAllText(manifest, AppUpdateTests.Json.Serialize(record));
            await Refresh(form);
            bool ready = own.All(path => Dressed(fixture, path)) && common.All(path => IconOf(path).StartsWith(records, StringComparison.OrdinalIgnoreCase));
            Func<string> all = () => String.Join("|", own.Concat(common).Concat(new[] { manifest, Path.Combine(state, "manifest.json"), Path.Combine(state, "tray-preferences.json") }).Select(Digest)); string dressed = all();
            Func<int> asked = () => ReapplyTests.ExactEvents(state, "Elevation requested");
            const string asks = "\r\n\r\nWindows asks for permission, because all users share these shortcuts.", off = "Turn off icons beyond ArtCraft?\r\n\r\nBetterIcon gives {0}, and the files they open, their own icons back. Nothing is uninstalled, and BetterIcon remembers them for when you turn this on again.";
            status.Text = "Something was done."; await Step(form, () => (Task)Call(form, "ToggleBeyond"), BeyondTexts.OffTitle, false, seen);
            check(ready && seen.Contains(String.Format(off, "your 4 added apps") + asks) && asked() == 0 && all() == dressed && status.Text == "Something was done.", "Before the switch is turned off the question counts the apps and says that Windows asks for permission, and why. Canceled, nothing happens (" + ready + "; " + String.Join(" / ", seen.Distinct()) + "; " + asked() + "; " + status.Text + ")");
            await Step(form, () => (Task)Call(form, "ToggleBeyond"), BeyondTexts.OffTitle, true);
            check(asked() == 1 && all() == dressed && live.BeyondArtCraft && live.CustomApps.SequenceEqual(names) && status.Text == "Without permission, your added apps stay in BetterIcon.", "Windows is asked once for all the apps together. After a no nothing has changed, and the line says that they stay (" + asked() + "; " + (all() == dressed) + "; " + status.Text + ")");
            seen.Clear(); await Step(form, () => (Task)Call(form, "RemoveAddedApp", "commonone", true), BeyondTexts.RemoveTitle, true, seen);
            check(seen.Contains(String.Format(BeyondTexts.RemoveQuestion, "Common One") + asks) && asked() == 2 && all() == dressed && live.AddedApps.Length == 4 && status.Text == "Without permission, Common One stays in BetterIcon.", "Removing one app says it before too, and after a no the app stays with its icons on both shortcuts (" + String.Join(" / ", seen.Distinct()) + "; " + asked() + "; " + status.Text + ")");
            seen.Clear(); await Step(form, () => (Task)Call(form, "RemoveAddedApp", "ownthree", true), BeyondTexts.RemoveTitle, true, seen);
            check(seen.Contains(String.Format(BeyondTexts.RemoveQuestion, "Own Three")) && asked() == 2 && !Dressed(fixture, own[2]) && live.AddedApps.Length == 3 && status.Text == String.Format(BeyondTexts.Removed, "Own Three"), "An app without a shared shortcut is removed with no word of permission, and Windows is asked nothing (" + String.Join(" / ", seen.Distinct()) + "; " + status.Text + ")");
            // Where Windows gives permission without a question, nothing is said of one.
            fixture.SilentElevation = true; seen.Clear(); await Step(form, () => (Task)Call(form, "ToggleBeyond"), BeyondTexts.OffTitle, false, seen); fixture.SilentElevation = null;
            bool silent = seen.Contains(String.Format(off, "Common One, Common Two and Own Four")); fixture.ElevationProbe = "Allow";
            await Step(form, () => (Task)Call(form, "ToggleBeyond"), BeyondTexts.OffTitle, true);
            check(silent && asked() == 3 && !live.BeyondArtCraft && own.All(path => !Dressed(fixture, path)) && status.Text == BeyondTexts.TurnedOff, "With permission all the apps leave together after one question, and up to three are named in it (" + String.Join(" / ", seen.Distinct()) + "; " + asked() + "; " + status.Text + ")");
            return false;
        });
        SharedTile(root, source, check);
    }
    static void SharedTile(string root, string source, Action<bool, string> check)
    {
        FixtureConfig fixture = Settings(root, "shared-tile", new Dictionary<string, object>());
        string link = Shortcut(fixture, "Studio", Program(root, "Shared Studio", "studio.exe")), original = Digest(link);
        string red = Picture(root, "shared-red.png", Color.Firebrick), green = Picture(root, "shared-green.png", Color.SeaGreen);
        string[] links = fixture.ShortcutDirectory, empty = { Directory.CreateDirectory(Path.Combine(root, "empty-user-links")).FullName };
        fixture.SharedStateDirectory = Directory.CreateDirectory(Path.Combine(root, "shared-tile-records")).FullName;
        AppUpdateTests.Session(source, fixture, true, async form => {
            await Add(form, link);
            // Fixture catalogs read ShortcutDirectory alone. Give the same folder to the shared half alone during Apply.
            Func<string, string, Task> choose = async (picture, answer) => {
                fixture.ElevationProbe = answer;
                fixture.ShortcutDirectory = empty; fixture.SharedShortcutDirectory = links;
                try { await Choose(form, TileAt(form, link), picture); }
                finally { fixture.ShortcutDirectory = links; fixture.SharedShortcutDirectory = null; }
                await Refresh(form);
            };
            Func<bool> showsRed = () => {
                Bitmap image = ((List<Bitmap>)Field(form, "appArtwork"))[TileAt(form, link).ImageIndex];
                return image.GetPixel(image.Width / 2, image.Height / 2).ToArgb() == Color.Firebrick.ToArgb();
            };
            Func<int> asked = () => ReapplyTests.ExactEvents(fixture.StateDirectory, "Elevation requested");
            Func<Preferences, string> saved = preferences => {
                string path;
                return preferences.AppliedArtwork != null && preferences.AppliedArtwork.TryGetValue("studio", out path) ? path : null;
            };
            await choose(red, "Allow");
            Preferences applied = AppUpdateTests.Saved(fixture);
            check(asked() == 1 && File.Exists(saved(applied)) && Digest(saved(applied)) == Digest(red) && showsRed() && Digest(link) == original,
                "After simulated approval for the only shared shortcut, the Launcher saves and displays the chosen icon (" + asked() + ", " + saved(applied) + ")");
            await choose(green, "Cancel");
            Preferences declined = AppUpdateTests.Saved(fixture);
            check(asked() == 2 && declined.AppliedTheme == applied.AppliedTheme && saved(declined) == saved(applied) &&
                showsRed() && Digest(link) == original,
                "When the user declines the shared change, the tile keeps its last applied icon after a refresh (" + asked() + ", " + saved(declined) + ")");
            return false;
        });
    }
    // The list of the added apps, behind Show on the Settings page: one row for each, with Remove... for the one that is chosen.
    static void Added(string root, string source, Action<bool, string> check)
    {
        FixtureConfig fixture = AppUpdateTests.Fixture(root, "beyond-added", null);
        File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(fixture.ShortcutDirectory[0], "PhotoCraft.lnk"));
        string east = Program(root, "Added East", "compass.exe"), west = Program(root, "Added West", "compass.exe"), tool = Program(root, "Added Tool", "tool.exe");
        string[] paths = { Shortcut(fixture, "Zeta Tool", tool), Shortcut(fixture, "East\\Compass", east), Shortcut(fixture, "West\\Compass", west) };
        File.WriteAllText(Path.Combine(fixture.StateDirectory, "tray-preferences.json"), AppUpdateTests.Json.Serialize(new Preferences { Hotkey = new HotkeySettings { Enabled = false }, BeyondArtCraft = true, IconSize = 48 }));
        AppUpdateTests.Session(source, fixture, false, async form => {
            Preferences live = (Preferences)Field(form, "preferences"); Label status = (Label)Field(form, "status");
            form.ShowManager(); SettingsPage.Open(form); Application.DoEvents();
            LinkLabel line = (LinkLabel)SettingsPage.Any(form, "AddedAppsSetting").Hint; string none = AddedLine(form); bool stops = line.TabStop; ToolTip tips = (ToolTip)Field(form, "appearanceTips"); Func<string> tip = () => tips.GetToolTip(line) + "/" + line.AccessibleDescription; string without = tip();
            foreach (string path in paths) await Add(form, path);
            string three = AddedLine(form); Button add = (Button)SettingsPage.Any(form, "AddedAppsSetting").Control;
            check(none == "None yet." && !stops && three == "3 apps. [Show]" && line.TabStop && without == "/" && tip() == BeyondTexts.ShowTip + "/" + BeyondTexts.ShowTip && add.Text == "Add app..." && add.AccessibleDescription == "3 apps.",
                "Settings says how many apps the user added, and offers to show them, with a tooltip, only while there are any (" + none + ", " + three + "; " + without + " then " + tip() + ")");
            Func<Form, string> rows = dialog => String.Join(", ", Part<ListView>(dialog, "AppListRows").Items.Cast<ListViewItem>().Select(item => item.Text + (item.Selected ? "*" : "")));
            List<string> seen = new List<string>(), questions = new List<string>(); string behind = null, trouble = null, goes = null; bool keys = false, again = false;
            await Talk(form, () => (Task)Call(form, "ShowAddedApps"), asked => {
                if (asked.Text == BeyondTexts.RemoveTitle) { questions.Add(String.Join(" ", Words(asked))); asked.DialogResult = questions.Count == 1 ? DialogResult.Cancel : DialogResult.OK; return; }
                if (!(asked is AppListDialog)) { seen.Add("a window named " + asked.Text); asked.DialogResult = DialogResult.Cancel; return; }
                Button remove = Part<Button>(asked, "AppListAction"); ListView list = Part<ListView>(asked, "AppListRows"); ListViewItem last = list.Items[list.Items.Count - 1];
                seen.Add(rows(asked)); bool ready = asked.ActiveControl == list && list.FocusedItem == list.SelectedItems[0] && remove.Enabled;
                if (seen.Count == 1) {
                    behind = list.Items[0].ToolTipText; trouble = (string)typeof(TrayTests).GetMethod("SettingsLayoutProblem", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { asked }) ?? (Screen.FromControl(asked).WorkingArea.Contains(asked.Bounds) ? null : "off the screen");
                    keys = ready && asked.AcceptButton == remove && asked.CancelButton == Part<Button>(asked, "AppListClose") && !asked.Controls[0].Controls.OfType<TextBox>().Any() && new Control[] { remove, (Control)asked.CancelButton }.All(part => !String.IsNullOrEmpty(((ToolTip)typeof(AppListDialog).GetField("tips", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(asked)).GetToolTip(part)));
                    last.Selected = last.Focused = true; remove.PerformClick();
                }
                else if (seen.Count == 2) remove.PerformClick();
                else { again = ready; goes = Tiles(form) + (QueueTests.Looks(form) ? ", still reading" : "") + ", " + status.Text; ((Button)asked.CancelButton).PerformClick(); }
            });
            const string all = "Compass (Added East)*, Compass (Added West), Zeta Tool";
            check(seen.Count > 0 && seen[0] == all && behind == east && trouble == null && keys,
                "Show lists the added apps in one window, each with the place of its program where two have one name, and the program in the tooltip. The keys are on the list, with nothing to fill in above it (" + String.Join(" / ", seen) + "; " + behind + "; " + keys + "; " + trouble + ")");
            check(questions.Count == 2 && questions[0].Contains("Remove Zeta Tool from BetterIcon?") && questions[0].Contains("does not uninstall") && seen.Count == 3 && seen[1] == "Compass (Added East), Compass (Added West), Zeta Tool*" && seen[2] == "Compass (Added East), Compass (Added West)*" &&
                live.CustomApps.SequenceEqual(new[] { "Compass", "Compass" }) && AddedLine(form) == "2 apps. [Show]" && status.Text == String.Format(BeyondTexts.Removed, "Zeta Tool") && again && SettingsPage.IsOpen(form),
                "Remove... asks as ever, and after either answer the list is there again at the same place, until it is closed (" + questions.Count + "; " + again + "; " + String.Join(" / ", seen) + "; " + AddedLine(form) + "; " + status.Text + ")");
            check(goes != null && !goes.Contains("Zeta Tool zetatool") && goes.Contains("PhotoCraft") && goes.EndsWith(", still reading, " + String.Format(BeyondTexts.Removed, "Zeta Tool"), StringComparison.Ordinal) && !QueueTests.Looks(form), "A removed app's tile is gone at once, and the list and the words don't wait until the others were read (" + goes + ")");
            // Two are added while a window lies over this one, so that no reading of the apps can end.
            using (Form over = new Form { ShowInTaskbar = false }) {
                over.Show(form); Task<string> adds = (Task<string>)Call(form, "AddApp", paths[0]); await AppUpdateTests.Until(() => (bool)Field(form, "listsWait"), 60);
                string next = Shortcut(fixture, "Yearly Tool", Program(root, "Added Yearly", "yearly.exe")); Task<string> more = (Task<string>)Call(form, "AddApp", next); await AppUpdateTests.Until(() => live.AddedApps.Length == 4, 60); await Task.Delay(300); int readings = ((List<string>)Field(form, "looks")).Count; over.Close(); await adds; await more;
                check(readings == 1 && AddedLine(form) == "4 apps. [Show]" && Tiles(form).Contains("Zeta Tool zetatool") && Tiles(form).Contains("Yearly Tool yearlytool") && status.Text == String.Format(BeyondTexts.Added, "Yearly Tool"),
                    "Apps that are added one after the other are read together, and the line names the last one (" + readings + "; " + AddedLine(form) + "; " + Tiles(form) + "; " + status.Text + ")");
            }
            SettingsPage.Close(form);
            return false;
        });
    }
}
