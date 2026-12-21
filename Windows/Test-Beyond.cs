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
        await AppUpdateTests.Until(() => !(bool)Field(form, "busy"), 60);
    }
    static void Link(string path, string target, string arguments = null)
    {
        Type type = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(type);
        object link = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
        link.GetType().InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { target });
        if (arguments != null) link.GetType().InvokeMember("Arguments", BindingFlags.SetProperty, null, link, new object[] { arguments });
        link.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
        System.Runtime.InteropServices.Marshal.FinalReleaseComObject(link); System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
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

    public static void Run(string root, string source, Action<bool, string> check)
    {
        check(ArtCraftApps.CustomKey(Roodini) == RoodiniKey && ArtCraftApps.CustomKey("7-Zip File Manager") == "app7zipfilemanager" && ArtCraftApps.CustomKey("Notepad++") == "notepad" &&
            ArtCraftApps.CustomKey("BLENDER") == ArtCraftApps.CustomKey("blender") && ArtCraftApps.CustomKey("") == null && ArtCraftApps.CustomKey(" Blender") == null && ArtCraftApps.CustomKey("\u5FAE\u4FE1") == null &&
            ArtCraftApps.CustomKey(new string('a', 41)) == null && ArtCraftApps.CustomKey("Tab\tbed") == null && ArtCraftApps.CustomKey(new string('A', 40)) == new string('a', 40),
            "An added app's key is its name's letters and digits in lower case, with app before a digit; a name without any, or with more than 40, is no app's");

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
                Offered(form, "BeyondArtCraftSetting") && !Offered(form, "AddedAppsSetting") && !Offered(form, "RemoveAppSetting") && ((Control)Field(form, "beyondSwitch")).Enabled &&
                !((ToggleSwitch)Field(form, "beyondSwitch")).Checked && asked == BeyondTexts.SettingOff && live.CustomApps.Length == 0,
                "Until it is turned on, BetterIcon knows ArtCraft's apps alone: Settings has the switch and no section, another program has no tile, and no app can be added (" + AppOf(form, Roodini) + ", " + asked + ")");

            // On: the section, and what can be added.
            await Step(form, () => (Task)Call(form, "ToggleBeyond"));
            string[] offered = ((List<KeyValuePair<string, string>>)Call(form, "AppCandidates")).Select(pair => pair.Key).ToArray();
            check(live.BeyondArtCraft && File.ReadAllText(saved).Contains("\"BeyondArtCraft\":true") && Offered(form, "AddedAppsSetting") && !Offered(form, "RemoveAppSetting") &&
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
            string label = String.Join("|", Words((Control)Field(form, "beyondSwitch").GetType().GetProperty("Parent").GetValue(Field(form, "beyondSwitch"), null)));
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
                File.ReadAllText(saved).Contains(Roodini) && Offered(form, "RemoveAppSetting") && again == String.Format(BeyondTexts.AlreadyAdded, Roodini) && own == String.Format(BeyondTexts.AlreadyArtCraft, "PhotoCraft") &&
                away == BeyondTexts.Elsewhere && PackLibrary.Applications.Contains(RoodiniKey),
                "An added app is an app of its own from then on, by its whole name: PhotoCraft with Roodini is no longer PhotoCraft. An app that is added, an ArtCraft app and a shortcut kept elsewhere are refused (" + added + " | " + again + " | " + own + " | " + away + ")");

            // Its tile's menu.
            LauncherTile tile = Tile(form, Roodini);
            Rectangle spot = tile.GetBounds(ItemBoundsPortion.Icon);
            Call(form, "ShowIconMenu", grid, (Point?)new Point(spot.Left + spot.Width / 2, spot.Top + spot.Height / 2));
            bool mine = remove.Visible && remove.Enabled && restore.Text == BeyondTexts.RestoreItem && ((ToolStripMenuItem)Field(form, "chooseAppIcon")).Enabled;
            iconMenu.Close();
            spot = Tile(form, "FilmCraft").GetBounds(ItemBoundsPortion.Icon);
            Call(form, "ShowIconMenu", grid, (Point?)new Point(spot.Left + spot.Width / 2, spot.Top + spot.Height / 2));
            bool theirs = !remove.Visible && restore.Text == "Restore ArtCraft default...";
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

            // An edit of the applied pack in Manage Icons is not applied. A tile's Choose icon still saves in that pack, which
            // keeps the edit, and only its own app's shortcut and tile change.
            await Step(form, () => (Task)Call(form, "ChangeAppIcon", Tile(form, "PhotoCraft").Entry, green));
            ThemeEntry changed = (ThemeEntry)typeof(LauncherForm).GetProperty("SelectedTheme", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form, null);
            bool lost = (ThemeEntry)Call(form, "AppliedTheme") == null;
            await Step(form, () => (Task)Call(form, "ChangeAppIconAndApply", Tile(form, Roodini).Entry, green, true));
            ThemeEntry third = (ThemeEntry)Call(form, "AppliedTheme");
            string photoTile = ((KeyValuePair<string, int>)Call(form, "TileArtwork", Tile(form, "PhotoCraft").Entry, ((AppEntry[])Call(form, "OrderedLauncherEntries")), third, false)).Key;
            check(changed != null && changed.LibraryId == applied.LibraryId && lost && third != null && third.LibraryId == applied.LibraryId &&
                third.Icons.Select(icon => icon.Application).OrderBy(app => app, StringComparer.Ordinal).SequenceEqual(new[] { "FilmCraft", "PhotoCraft", RoodiniKey }) &&
                IconOf(roodini) != after && IconOf(photo) == photoBefore && live.AppliedArtwork["PhotoCraft"] == "" &&
                !photoTile.StartsWith(fixture.StateDirectory, StringComparison.OrdinalIgnoreCase),
                "After the applied pack is edited, a tile's Choose icon saves in that same pack and keeps the edit; the edited app's shortcut and tile keep the icon they have (" + lost + ", " + photoTile + ")");
            after = IconOf(roodini);

            // Removing asks, says that nothing is uninstalled, and gives the shortcut its own icon back.
            await Step(form, () => (Task)Call(form, "RemoveAddedApp", RoodiniKey, true), BeyondTexts.RemoveTitle, false);
            bool kept = live.CustomApps.Length == 1 && IconOf(roodini) == after;
            await Step(form, () => (Task)Call(form, "RemoveAddedApp", RoodiniKey, true), BeyondTexts.RemoveTitle, true);
            await AppUpdateTests.Until(() => AppOf(form, Roodini) == "PhotoCraft", 60);
            check(kept && BeyondTexts.RemoveQuestion.Contains("does not uninstall") && live.CustomApps.Length == 0 && ArtCraftApps.Custom.Length == 0 && IconOf(roodini) == before && File.Exists(roodini) &&
                AppOf(form, Roodini) == "PhotoCraft" && status.Text == String.Format(BeyondTexts.Removed, Roodini) && !Offered(form, "RemoveAppSetting") &&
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
            await Step(form, () => (Task)Call(form, "ToggleBeyond"), BeyondTexts.OffTitle, false);
            bool stays = live.BeyondArtCraft && IconOf(blender) == dressed;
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
            // PhotoCraft with Roodini is not, and its art stays with the pack.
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
            check(pack.Icons.Select(icon => icon.Application).OrderBy(app => app, StringComparer.Ordinal).SequenceEqual(new[] { "PhotoCraft", "blender" }) && pack.BeyondIcons.Keys.SequenceEqual(new[] { RoodiniKey }) &&
                record.Contains("\"MoreIcons\":{") && record.Contains("\"blender\":\"blender.png\"") && record.Contains("\"" + RoodiniKey + "\":\"" + RoodiniKey + ".png\"") && details == "2 icons + 2 beyond ArtCraft / Personal pack" &&
                pack.UnlistedFileIcons.Keys.SequenceEqual(new[] { "blender" }) && pack.BeyondFileIcons.Keys.SequenceEqual(new[] { RoodiniKey }) && record.Contains("\"MoreUnlistedFileIcons\":{") && record.Contains("\"blender\":\"blender-files.png\"") &&
                entries.SequenceEqual(new[] { "Beyond/blender.png", "Beyond/" + RoodiniKey + ".png", "FileTypes/blender-files.png", "FileTypes/" + RoodiniKey + "-files.png", "PhotoCraft.png", "bettericon-pack.json" }),
                "A pack keeps art for other apps in its Beyond folder, and for their files in FileTypes, where earlier versions do not look: an added app's is its own, another's stays with the pack, and the pack says how many it has (" + details + "; " + String.Join(", ", entries) + ")");

            // An edit of the pack keeps what it has for apps that are not added here.
            ThemeEntry edited = library.ReplaceAppIcon(pack, "PhotoCraft", red);
            check(edited.LibraryId == pack.LibraryId && edited.Id != pack.Id && edited.BeyondIcons.Keys.SequenceEqual(new[] { RoodiniKey }) && edited.BeyondFileIcons.Keys.SequenceEqual(new[] { RoodiniKey }) &&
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
            check(declined && quiet && offer.Result && live.CustomApps.SequenceEqual(new[] { "Blender", Roodini }) && AppOf(form, Roodini) == RoodiniKey && now.BeyondIcons.Count == 0 && now.BeyondFileIcons.Count == 0 &&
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
            string[] madeNow = live.MadeShortcuts.ToArray(), named = Directory.GetFiles(links, "*.lnk").Select(Path.GetFileNameWithoutExtension).Where(file => file.StartsWith(mapName, StringComparison.OrdinalIgnoreCase)).ToArray();
            check(noLink && mapKey != null && byProgram == null && AppOf(form, mapName) == mapKey && madeLink != null && String.Equals(madeLink.Target, charmap, StringComparison.OrdinalIgnoreCase) && madeLink.Arguments == "" &&
                madeNow.SequenceEqual(new[] { mapLink }) && live.CustomApps.Contains(mapName) && File.ReadAllText(saved).Contains("MadeShortcuts") && madeStatus == String.Format(BeyondTexts.AddedMade, mapName) &&
                twice == String.Format(BeyondTexts.AlreadyAdded, mapName) && named.Length == 1 && started == String.Format(BeyondTexts.AlreadyAdded, "Blender") &&
                picture == String.Format(BeyondTexts.NotAProgram, Path.GetFileName(red)),
                "A program file with no shortcut is added by a shortcut BetterIcon makes for it in the Start menu, named for the program; a program a shortcut already starts is that shortcut's app, and a picture is refused (" +
                mapName + " | " + byProgram + " | " + madeStatus + " | " + twice + " | " + started + " | " + picture + " | " + String.Join(", ", named) + ")");

            // Removing it deletes the shortcut BetterIcon made, and says so first.
            List<string> question = new List<string>();
            await Step(form, () => (Task)Call(form, "RemoveAddedApp", mapKey, true), BeyondTexts.RemoveTitle, true, question);
            await AppUpdateTests.Until(() => Tile(form, mapName) == null, 60);
            string removeMade = String.Format(BeyondTexts.RemoveMade, mapName).Trim();
            check(!File.Exists(mapLink) && live.MadeShortcuts.Length == 0 && !live.CustomApps.Contains(mapName) && Tile(form, mapName) == null && status.Text == String.Format(BeyondTexts.RemovedMade, mapName) &&
                question.Any(words => words.Contains(removeMade)) && File.Exists(blender) && File.Exists(roodini),
                "Removing an app added by its program file deletes the shortcut BetterIcon made for it, and the question says so; other shortcuts stay (" + status.Text + ")");
            return false;
        });
    }
}
