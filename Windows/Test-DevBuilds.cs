using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using BetterIcon.Tray;

// Developer builds in the Launcher. Every program here is a probe in the test folder, and the folder that stands in for
// ArtCraft Launcher's developer builds is made here: the real one is never read or started.
static class DevBuildTests
{
    static readonly BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const string Photo = "0.23.1-nightly.20261129.46221376645.1.ge0b1d8ff5fe9", Film = "0.21.0-nightly.20261130.1.1.g431d5df1b1d0";
    static object Field(object target, string name) { return target.GetType().GetField(name, instance).GetValue(target); }
    static object Call(object target, string name, params object[] arguments) { return target.GetType().GetMethod(name, instance).Invoke(target, arguments); }
    static string Record(string id, string version, string kind, string path)
    {
        JavaScriptSerializer json = new JavaScriptSerializer();
        return json.Serialize(id) + ":{\"version\":" + json.Serialize(version) + ",\"kind\":" + json.Serialize(kind) + ",\"path\":" + json.Serialize(path) +
            ",\"installed_at\":1796046094,\"files\":[" + json.Serialize(path) + "],\"needs_root\":false}";
    }
    static void WriteList(string root, params string[] records)
    {
        File.WriteAllText(Path.Combine(root, "installed.json"), "{\"apps\":{" + String.Join(",", records) + "}}", new UTF8Encoding(false));
    }
    static string Program(string root, string id) { return Path.Combine(root, "apps", id, id + ".exe"); }
    static string Install(string root, string id, string probe)
    {
        string program = Program(root, id);
        Directory.CreateDirectory(Path.GetDirectoryName(program));
        File.Copy(probe, program, true);
        return program;
    }
    // ArtCraft Launcher's folder with a developer build of PhotoCraft in it, for other checks.
    internal static string WithPhoto(string root, string name)
    {
        string builds = Path.Combine(root, name, "v1"), program = Install(builds, "photocraft", Path.Combine(root, "ArgumentProbe.exe"));
        WriteList(builds, Record("photocraft", Photo, "PortableZip", program));
        return builds;
    }
    static string[] Names(ListView grid) { return grid.Items.Cast<ListViewItem>().Select(item => item.Text).ToArray(); }
    static string Source(LauncherForm form, ListViewItem tile)
    {
        object source = ((IList)Field(form, "appSources"))[tile.ImageIndex];
        return (string)source.GetType().GetField("Path").GetValue(source);
    }
    static string[] LaunchMenu(LauncherForm form)
    {
        ContextMenuStrip menu = TrayTests.TrayMenu(form);
        return menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Open an app").DropDownItems.OfType<ToolStripMenuItem>().Select(item => item.Text).ToArray();
    }
    // The two switches of the Settings page, or null while it does not offer them.
    static SettingsPage.Row BuildsItem(LauncherForm form) { return SettingsPage.Find(form, "DeveloperBuildsSetting"); }
    static SettingsPage.Row TagItem(LauncherForm form) { return SettingsPage.Find(form, "DevTagSetting"); }
    static Bitmap Paint(ListView grid)
    {
        Bitmap frame = new Bitmap(grid.Width, grid.Height);
        grid.Refresh();
        grid.DrawToBitmap(frame, grid.ClientRectangle);
        return frame;
    }
    static int Count(Bitmap frame, Rectangle area, Func<Color, bool> match)
    {
        int count = 0;
        area.Intersect(new Rectangle(Point.Empty, frame.Size));
        for (int y = area.Top; y < area.Bottom; y++) for (int x = area.Left; x < area.Right; x++) if (match(frame.GetPixel(x, y))) count++;
        return count;
    }
    static bool Same(Bitmap first, Bitmap second, Rectangle area)
    {
        area.Intersect(new Rectangle(Point.Empty, first.Size));
        for (int y = area.Top; y < area.Bottom; y++) for (int x = area.Left; x < area.Right; x++) if (first.GetPixel(x, y) != second.GetPixel(x, y)) return false;
        return true;
    }

    public static void Run(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        string launchProbe = Path.Combine(root, "LaunchProbe.exe"), argumentProbe = Path.Combine(root, "ArgumentProbe.exe");
        // A space in the path, as "ArtCraft Launcher" has.
        string builds = Path.Combine(root, "dev builds", "v1");
        string photo = Install(builds, "photocraft", argumentProbe), film = Install(builds, "filmcraft", launchProbe);
        string anything = Install(builds, "craft-anything", launchProbe), spindle = Install(builds, "spindlecraft", launchProbe);
        Install(builds, "wordcraft", launchProbe); Install(builds, "gridcraft", launchProbe); Install(builds, "pdfcraft", launchProbe);
        foreach (string id in new[] { "anicraft", "figcraft", "mailcraft", "deckcraft", "effectcraft" }) Install(builds, id, launchProbe);
        // Another program with the same name, in a folder laid out like the launcher's.
        string elsewhere = Install(Path.Combine(root, "dev elsewhere"), "deckcraft", launchProbe);
        const string Nightly = "0.3.0-nightly.20261129.1.1.ge75761a5bb24";
        string[] good = {
            Record("photocraft", Photo, "PortableZip", @"\\?\" + photo), Record("filmcraft", Film, "PortableZip", film),
            Record("craft-anything", "0.6.1-nightly.20261130.2.1.gb68c6e4253ba", "PortableZip", anything), Record("spindlecraft", "0.1.0-nightly", "PortableZip", @"\\?\" + spindle) };
        string[] refused = {
            Record("wordcraft", "0.19.1", "PortableZip", Program(builds, "wordcraft")),
            Record("gridcraft", "0.19.1-nightly.20261129.1.1.g01c94182f5dd", "Msi", Program(builds, "gridcraft")),
            Record("pdfcraft", "0.22.0-nightly.20261129.1.1.g4ef8250943f1", "PortableZip", launchProbe),
            Record("soundcraft", "0.21.0-nightly.20261130.1.1.gbb486228cd02", "PortableZip", Program(builds, "soundcraft")),
            Record("../photocraft", Photo, "PortableZip", photo), Record("PhotoCraft", Photo, "PortableZip", photo), Record("photocraft\n", Photo, "PortableZip", photo),
            Record("anicraft", "0.3.0-nightly\n", "PortableZip", Program(builds, "anicraft")),
            Record("figcraft", Nightly, "PortableZip", @"\\host\share\v1\apps\figcraft\figcraft.exe"),
            Record("mailcraft", Nightly, "PortableZip", Path.Combine(builds, "apps") + @"\..\apps\mailcraft\mailcraft.exe"),
            Record("deckcraft", Nightly, "PortableZip", elsewhere),
            Record("effectcraft", Nightly, "PortableZip", Program(builds, "effectcraft")).Replace("\"needs_root\":false", "\"needs_root\":true"),
            "\"lightcraft\":\"0.22.0-nightly\"" };
        check(DeveloperBuilds.Find(builds).Length == 0 && DeveloperBuilds.Stamp(builds) == "" && DeveloperBuilds.Find(Path.Combine(root, "no such folder")).Length == 0 &&
            DeveloperBuilds.Find(null).Length == 0 && DeveloperBuilds.Stamp(null) == "",
            "Without ArtCraft Launcher's list of developer builds there are none");
        WriteList(builds, good.Concat(refused).ToArray());
        AppEntry[] found = DeveloperBuilds.Find(builds);
        check(found.Select(build => Path.GetFileName(build.Target)).SequenceEqual(new[] { "craft-anything.exe", "filmcraft.exe", "photocraft.exe", "spindlecraft.exe" }) &&
            found.All(build => build.DeveloperBuild && String.IsNullOrEmpty(build.Shortcut) && build.OriginalIconPath == build.Target),
            "The developer builds are the nightly versions ArtCraft Launcher unpacked, each the program in its own folder");
        check(found.Length == 4 && !found.Any(build => build.Target.IndexOf("wordcraft", StringComparison.OrdinalIgnoreCase) >= 0 || build.Target == launchProbe),
            "A stable version, another kind of package, a program outside its own folder, a missing program and an unsafe id are not developer builds");
        check(found.Length == 4 && !found.Any(build => new[] { "anicraft", "figcraft", "mailcraft", "deckcraft", "effectcraft" }.Contains(Path.GetFileNameWithoutExtension(build.Target))),
            "Neither is an id or a version that ends in a line break, a program recorded on a network share, by a roundabout path, or as another file of the same name, or a copy the launcher marked as installed for the whole computer");
        AppEntry photoBuild = found[2], filmBuild = found[1], anythingBuild = found[0], spindleBuild = found[3];
        check(photoBuild.Name == "PhotoCraft Nightly" && photoBuild.Application == "PhotoCraft" && photoBuild.Version == Photo,
            "A developer build takes the name its program gives itself, and its app and version from the launcher's list");
        check(filmBuild.Name == "FilmCraft Nightly" && filmBuild.Application == "FilmCraft" && anythingBuild.Name == "Craft Anything Nightly" && anythingBuild.Application == "CraftAnything" &&
            spindleBuild.Name == "spindlecraft Nightly" && spindleBuild.Application == "",
            "A program with no name of its own is named after its app, and an app BetterIcon has no artwork for after its id");
        check(photoBuild.Arguments == "--launch-profile nightly-v1 --profile-root \"\\\\?\\" + Path.Combine(builds, "profiles", "photocraft") + "\" --" &&
            filmBuild.Arguments == "--launch-profile nightly-v1 --profile-root \"" + Path.Combine(builds, "profiles", "filmcraft") + "\" --",
            "A developer build is started with the launcher's own profile for it, named the way the launcher names the program");
        string stamp = DeveloperBuilds.Stamp(builds);
        File.WriteAllText(Path.Combine(builds, "installed.json"), "{\"apps\":{\"photocraft\":");
        check(DeveloperBuilds.Find(builds).Length == 0 && DeveloperBuilds.Stamp(builds) != stamp && stamp != "", "A damaged list means no developer builds, and a changed list has another stamp");
        File.WriteAllText(Path.Combine(builds, "installed.json"), "[1,2,3]");
        check(DeveloperBuilds.Find(builds).Length == 0, "A list that is not the launcher's means no developer builds");
        // Single backslashes, as from an edit by hand: \u with no number after it is not JSON.
        File.WriteAllText(Path.Combine(builds, "installed.json"), "{\"apps\":{\"photocraft\":{\"version\":\"" + Photo + "\",\"kind\":\"PortableZip\",\"path\":\"C:\\users\\me\\photocraft.exe\"}}}");
        check(DeveloperBuilds.Find(builds).Length == 0, "A list with a broken escape means no developer builds, not an error");
        // This account's folders reached through a link: the launcher records where the program really is.
        string alias = Path.Combine(root, "dev alias");
        using (System.Diagnostics.Process link = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + alias + "\" \"" + Path.Combine(root, "dev builds") + "\"") { UseShellExecute = false, CreateNoWindow = true })) {
            link.WaitForExit();
            check(link.ExitCode == 0 && Directory.Exists(Path.Combine(alias, "v1", "apps")), "The check's own link to the developer builds folder is made");
        }
        try {
            WriteList(builds, good.Concat(refused).ToArray());
            AppEntry[] linked = DeveloperBuilds.Find(Path.Combine(alias, "v1"));
            check(linked.Length == 4 && linked.All(build => build.Target.StartsWith(alias + @"\", StringComparison.OrdinalIgnoreCase)) &&
                linked[2].Arguments == "--launch-profile nightly-v1 --profile-root \"\\\\?\\" + Path.Combine(builds, "profiles", "photocraft") + "\" --",
                "Through a link to the launcher's folder the same developer builds are found, each started with the profile where the launcher recorded it");
        }
        finally { Directory.Delete(alias); }

        Func<string, string, string, AppEntry> shortcut = (app, name, target) => new AppEntry { Application = app, Name = name, Shortcut = @"C:\Fixture\" + name + ".lnk", Target = target, Scope = "CurrentUser" };
        AppEntry launcher = shortcut("ArtCraftLauncher", "ArtCraft Launcher", @"C:\Fixture\artcraft-launcher.exe"), filmApp = shortcut("FilmCraft", "FilmCraft", @"C:\Fixture\filmcraft.exe");
        AppEntry photoApp = shortcut("PhotoCraft", "PhotoCraft", @"C:\Fixture\photocraft.exe"), photoFill = shortcut("PhotoCraft", "PhotoCraft with OpenFill", @"C:\Fixture\pythonw.exe");
        AppEntry word = shortcut("WordCraft", "WordCraft", @"C:\Fixture\wordcraft.exe"), own = shortcut("PhotoCraft", "PhotoCraft nightly, my own", "\"" + photo.ToUpperInvariant() + "\"");
        AppEntry[] merged = DeveloperBuilds.Merge(new[] { launcher, filmApp, photoApp, photoFill, word }, new[] { spindleBuild, photoBuild, filmBuild, anythingBuild });
        check(merged.SequenceEqual(new[] { launcher, anythingBuild, filmApp, filmBuild, photoApp, photoBuild, photoFill, spindleBuild, word }),
            "Developer builds join the Launcher's entries by name, after ArtCraft Launcher, and the shortcuts keep their order");
        AppEntry launcherBuild = new AppEntry { Application = "ArtCraftLauncher", Name = "ArtCraft Launcher Nightly", Target = @"C:\Fixture\artcraft-launcher-nightly.exe", Scope = "CurrentUser", DeveloperBuild = true };
        check(DeveloperBuilds.Merge(new[] { launcher, filmApp, word }, new[] { filmBuild, launcherBuild }).SequenceEqual(new[] { launcher, launcherBuild, filmApp, filmBuild, word }),
            "A developer build of ArtCraft Launcher stays with ArtCraft Launcher at the head of the entries");
        merged = DeveloperBuilds.Merge(new[] { photoApp, own }, new[] { photoBuild });
        check(merged.SequenceEqual(new[] { photoApp, photoBuild }) && DeveloperBuilds.Merge(new[] { photoApp, own }, null).SequenceEqual(new[] { photoApp, own }) && DeveloperBuilds.Merge(null, null).Length == 0,
            "A shortcut made to a developer build's program gives way to the developer build's own entry");

        using (Bitmap surface = new Bitmap(8, 8))
        using (Graphics graphics = Graphics.FromImage(surface)) {
            bool fits = true; int previous = 0;
            foreach (int size in new[] { 24, 32, 48, 64, 96, 128, 256, 512, 1024, 4096 }) {
                Rectangle icon = new Rectangle(100, 200, size, size), pill = DevTag.Bounds(graphics, icon, size);
                fits &= icon.Contains(pill) && pill.Height == DevTag.Height(size) && pill.Height >= previous && pill.Height * 2 <= size && pill.Width >= pill.Height * 2 && pill.Width < size &&
                    pill.Top >= icon.Top + size / 2 && pill.Left >= icon.Left && icon.Right - pill.Right <= Math.Max(1, size / 20) && icon.Bottom - pill.Bottom <= Math.Max(1, size / 20);
                previous = pill.Height;
            }
            check(fits && DevTag.Height(48) == 13 && DevTag.Height(24) == 11 && DevTag.Height(256) == 30, "The dev pill sits inside the icon's lower right corner at every icon size, and grows more slowly than the icon");
        }

        WriteList(builds, good.Concat(refused).ToArray());
        string links = Path.Combine(root, "dev-links"), state = Path.Combine(root, "dev-state"), preferencesPath = Path.Combine(state, "tray-preferences.json");
        Directory.CreateDirectory(links); Directory.CreateDirectory(state);
        File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(links, "PhotoCraft.lnk"));
        // An earlier version's preferences: nothing about the pill, and HyGel as the Launcher's pack.
        File.WriteAllText(preferencesPath, "{\"Theme\":\"Craft-Icons-Zach/HyGel\",\"Scope\":\"CurrentUser\",\"IconSize\":64,\"Hotkey\":{\"Enabled\":false}}");
        FixtureConfig fixture = new FixtureConfig { ShortcutDirectory = new[] { links }, StateDirectory = state, DeveloperBuildsDirectory = builds, KeepOpenForAutomation = true };
        string[] before = Directory.GetFileSystemEntries(builds, "*", SearchOption.AllDirectories);
        using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (EventWaitHandle stop = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (LauncherForm form = new LauncherForm(source, fixture, true, show, stop))
        using (LauncherContext context = new LauncherContext(form))
        using (System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 50 }) {
            Exception failure = null; int ticks = 0, phase = 0;
            Func<string[]> receipts = () => Directory.GetFiles(Path.GetDirectoryName(photo), "*.started");
            timer.Tick += delegate {
                try {
                    if (++ticks > 600) throw new Exception("The developer build checks did not finish within 30 seconds.");
                    if ((bool)Field(form, "busy") || Field(form, "catalog") == null) return;
                    ListView grid = (ListView)Field(form, "apps");
                    Label status = (Label)Field(form, "status");
                    if (phase == 0) {
                        phase = 1; form.ShowManager();
                        check(Names(grid).SequenceEqual(new[] { "Craft Anything Nightly", "FilmCraft Nightly", "PhotoCraft", "PhotoCraft Nightly", "spindlecraft Nightly" }),
                            "The Launcher shows the developer builds among the installed apps, each by its name");
                        ListViewItem stable = grid.Items[2], dev = grid.Items[3], unknown = grid.Items[4];
                        check(((AppEntry)dev.Tag).DeveloperBuild && !((AppEntry)stable.Tag).DeveloperBuild && dev.ToolTipText.Contains("Developer build " + Photo) && dev.ToolTipText.StartsWith("PhotoCraft Nightly", StringComparison.Ordinal),
                            "A developer build's tile names its nightly version");
                        check(Source(form, dev) == Source(form, stable) && Source(form, stable) != launchProbe && Source(form, dev) != photo && Source(form, unknown) == spindle,
                            "A developer build shows the applied pack's artwork for its app, and its own icon when the pack has none for it");
                        Preferences read = (Preferences)Field(form, "preferences");
                        check(read.ShowDevTag && new Preferences().ShowDevTag && (bool)grid.GetType().GetProperty("ShowDevTag").GetValue(grid, null), "The dev tag is on until it is turned off, also for preferences saved before it existed");
                        Rectangle pill = (Rectangle)Call(grid, "DevTagBounds", dev), none = (Rectangle)Call(grid, "DevTagBounds", stable);
                        Rectangle icon = dev.GetBounds(ItemBoundsPortion.Icon);
                        check(!pill.IsEmpty && none.IsEmpty && icon.Contains(pill) && pill.Bottom > icon.Top + icon.Height / 2 && pill.Right > icon.Left + icon.Width / 2 && pill.Height == DevTag.Height(64),
                            "Only a developer build's tile has the pill, in its icon's lower right corner");
                        Color fill = ((AppearancePalette)Field(form, "appearancePalette")).Accent;
                        using (Bitmap on = Paint(grid)) {
                            int filled = Count(on, pill, color => color.ToArgb() == fill.ToArgb());
                            check(filled * 3 > pill.Width * pill.Height && filled < pill.Width * pill.Height, "The pill is drawn in the app's accent color with its label over it");
                            SettingsPage.Row item = TagItem(form);
                            check(item != null && item.Checked && item.Text == "Show dev tag on developer builds" && !String.IsNullOrEmpty(item.ToolTipText),
                                "With a developer build installed, the Settings page offers the dev tag, turned on");
                            check(LaunchMenu(form).SequenceEqual(Names(grid)), "The tray's launch menu lists the developer builds as the Launcher does");
                            item.PerformClick();
                            using (Bitmap off = Paint(grid)) {
                                Rectangle stableIcon = stable.GetBounds(ItemBoundsPortion.Icon);
                                check(((Rectangle)Call(grid, "DevTagBounds", dev)).IsEmpty && Count(off, pill, color => color.ToArgb() == fill.ToArgb()) * 20 < pill.Width * pill.Height &&
                                    !Same(on, off, pill) && Same(on, off, stableIcon), "Turning the dev tag off removes the pill and leaves the other tiles as they were");
                            }
                        }
                        Preferences saved = json.Deserialize<Preferences>(File.ReadAllText(preferencesPath));
                        check(!saved.ShowDevTag && saved.Theme == "Craft-Icons-Zach/HyGel" && saved.IconSize == 64 && !TagItem(form).Checked && status.Text == "Developer builds show no dev tag.",
                            "The choice is saved with the other preferences, and the switch shows it");
                        TagItem(form).PerformClick();
                        saved = json.Deserialize<Preferences>(File.ReadAllText(preferencesPath));
                        check(saved.ShowDevTag && TagItem(form).Checked && !((Rectangle)Call(grid, "DevTagBounds", dev)).IsEmpty && status.Text == "Developer builds show the dev tag.", "Turning it on again brings the pill back");
                        // Developer builds can leave the Launcher and the launch menu altogether.
                        string[] withBuilds = Names(grid);
                        SettingsPage.Row buildsItem = BuildsItem(form);
                        check(buildsItem != null && buildsItem.Checked && buildsItem.Text == "Show developer builds in the Launcher" && !String.IsNullOrEmpty(buildsItem.ToolTipText) &&
                            new Preferences().ShowDeveloperBuilds && read.ShowDeveloperBuilds && SettingsPage.Above(buildsItem, TagItem(form)),
                            "The Settings page also offers to show developer builds in the Launcher, turned on, right above the dev tag, also for preferences saved before it existed");
                        buildsItem.PerformClick();
                        saved = json.Deserialize<Preferences>(File.ReadAllText(preferencesPath));
                        check(Names(grid).SequenceEqual(new[] { "PhotoCraft" }) && LaunchMenu(form).SequenceEqual(new[] { "PhotoCraft" }) && !saved.ShowDeveloperBuilds && saved.ShowDevTag &&
                            !BuildsItem(form).Checked && !TagItem(form).Enabled && status.Text == "Developer builds are hidden from the Launcher." && ((AppEntry[])Field(form, "developerBuilds")).Length == 4,
                            "Turning it off takes the developer builds out of the Launcher and the launch menu, is saved, and leaves the dev tag unavailable");
                        BuildsItem(form).PerformClick();
                        saved = json.Deserialize<Preferences>(File.ReadAllText(preferencesPath));
                        check(Names(grid).SequenceEqual(withBuilds) && LaunchMenu(form).SequenceEqual(withBuilds) && saved.ShowDeveloperBuilds && BuildsItem(form).Checked && TagItem(form).Enabled &&
                            status.Text == "Developer builds are shown in the Launcher.",
                            "Turning it on again brings the developer builds back where they were");
                        stable = grid.Items[2]; dev = grid.Items[3]; unknown = grid.Items[4];
                        foreach (ListViewItem selected in grid.SelectedItems.Cast<ListViewItem>().ToArray()) selected.Selected = false;
                        dev.Selected = true;
                        Call(form, "ShowIconMenu", grid, null);
                        // Its menu renames and hides it: it has no shortcut to give an icon to or to restore.
                        string offers = String.Join("|", ((ContextMenuStrip)Field(form, "iconMenu")).Items.OfType<ToolStripMenuItem>().Where(item => item.Available && item.Enabled).Select(item => item.Text));
                        bool target = ReferenceEquals(Field(form, "iconMenuTarget"), dev.Tag);
                        ((ContextMenuStrip)Field(form, "iconMenu")).Close();
                        check(target && offers == "Rename...|Hide from Launcher", "A developer build's menu offers to rename and to hide it, and nothing else: it has no shortcut to change (" + offers + ")");
                        Call(form, "LaunchSelected");
                    }
                    else if (phase == 1 && receipts().Length == 1) {
                        phase = 2;
                        string[] lines = File.ReadAllLines(receipts()[0]);
                        check(lines.SequenceEqual(new[] { Path.GetDirectoryName(photo), "--launch-profile", "nightly-v1", "--profile-root", @"\\?\" + Path.Combine(builds, "profiles", "photocraft"), "--" }) &&
                            ReapplyTests.ExactEvents(state, "Opened PhotoCraft Nightly") == 1 && status.Text == "Developer builds are shown in the Launcher.",
                            "Opening a developer build starts its program in its own folder with the launcher's profile for it");
                        ContextMenuStrip menu = TrayTests.TrayMenu(form);
                        menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Open an app").DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Text == "PhotoCraft Nightly").PerformClick();
                    }
                    else if (phase == 2 && receipts().Length == 2) {
                        phase = 3;
                        check(receipts().All(receipt => File.ReadAllLines(receipt).Length == 6), "The tray's launch menu starts a developer build the same way");
                        foreach (string receipt in receipts()) File.Delete(receipt);
                        check(Directory.GetFileSystemEntries(builds, "*", SearchOption.AllDirectories).SequenceEqual(before), "BetterIcon writes nothing in the launcher's folder: the app makes its own profile");
                        // The pack is taken off: every tile shows its own icon, the developer build its own program's.
                        ((Preferences)Field(form, "preferences")).AppliedTheme = ThemeEntry.DefaultThemeId;
                        Call(form, "RenderApps");
                        ListViewItem dev = grid.Items.Cast<ListViewItem>().Single(item => item.Text == "PhotoCraft Nightly");
                        check(Source(form, dev) == photo, "With the original icons in the Launcher, a developer build shows its own program's icon");
                        // ArtCraft Launcher removes a developer build while BetterIcon runs.
                        WriteList(builds, good[0], good[2]);
                        form.Hide(); form.ShowManager();
                        check(Names(grid).SequenceEqual(new[] { "Craft Anything Nightly", "PhotoCraft", "PhotoCraft Nightly" }) && LaunchMenu(form).SequenceEqual(Names(grid)) && TagItem(form) != null,
                            "Opening the window shows the developer builds the launcher has now");
                        WriteList(builds);
                        ContextMenuStrip menu = TrayTests.TrayMenu(form);
                        Call(menu, "OnOpening", new System.ComponentModel.CancelEventArgs());
                        check(Names(grid).SequenceEqual(new[] { "PhotoCraft" }) && LaunchMenu(form).SequenceEqual(new[] { "PhotoCraft" }) && TagItem(form) == null && BuildsItem(form) == null,
                            "Opening the tray menu does too, and with no developer build left the Settings page no longer offers the two developer build switches");
                        Preferences saved = json.Deserialize<Preferences>(File.ReadAllText(preferencesPath));
                        check(saved.ShowDevTag, "The saved choice stays for the next developer build");
                        timer.Stop(); stop.Set();
                    }
                }
                catch (Exception error) { failure = error; timer.Stop(); context.ExitThread(); }
            };
            timer.Start(); Application.Run(context);
            if (failure != null) throw failure;
        }
        // A fixture that names no folder has no developer builds, whatever this account has installed.
        string plainState = Path.Combine(root, "dev-state-plain");
        Directory.CreateDirectory(plainState);
        File.WriteAllText(Path.Combine(plainState, "tray-preferences.json"), "{\"Hotkey\":{\"Enabled\":false}}");
        using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (EventWaitHandle stop = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (LauncherForm form = new LauncherForm(source, new FixtureConfig { ShortcutDirectory = new[] { links }, StateDirectory = plainState, KeepOpenForAutomation = true }, true, show, stop)) {
            try {
                // Shown, so the window exists and closing it ends its timers before the events above are released.
                form.ShowManager();
                check(Call(form, "DeveloperRoot") == null && ((AppEntry[])Field(form, "developerBuilds")).Length == 0, "A fixture with no developer builds folder never looks in this account's");
            }
            finally { Call(form, "RequestExternalStop"); }
        }
    }
}
