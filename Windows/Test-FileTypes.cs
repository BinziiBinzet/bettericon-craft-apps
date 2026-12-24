using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using BetterIcon.Tray;
using Microsoft.Win32;

// The file type picker, its preview and the reviewed apply and restore, against a disposable registry key.
static class FileTypeTests
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    static string Text(RegistryKey hive, string path)
    {
        using (RegistryKey key = hive.OpenSubKey(path)) return key == null ? null : key.GetValue("") as string;
    }
    static void Set(RegistryKey hive, string path, string value) { using (RegistryKey key = hive.CreateSubKey(path)) key.SetValue("", value); }
    static int[] Pixels(Bitmap image)
    {
        List<int> result = new List<int> { image.Width, image.Height };
        for (int y = 8; y < image.Height; y += 16) for (int x = 8; x < image.Width; x += 16) result.Add(image.GetPixel(x, y).ToArgb());
        return result.ToArray();
    }
    // Applies or restores file icons. It asks in one window, or in none: returns how many opened.
    static int Operation(LauncherForm form, bool restoring, bool confirm, Action<IconChangeDialog> look = null)
    {
        // An operation starts only when nothing else is running, as a click would find it; a check after the last one may still be.
        ReapplyTests.WaitFor(() => !(bool)ReapplyTests.Field(form, "busy"), 60);
        int asked = ShortcutScopeTests.Answer(form, () => (Task)ReapplyTests.Call(form, "ChangeFileIcons", restoring), window => {
            IconChangeDialog dialog = window as IconChangeDialog;
            if (dialog == null || dialog.Text != (restoring ? "Restore file icons" : "Apply file icons")) throw new Exception("Unexpected window: " + window.Text);
            if (look != null) look(dialog);
            dialog.DialogResult = confirm ? DialogResult.OK : DialogResult.Cancel;
        });
        if (asked > 1 || (look != null && asked != 1)) throw new Exception("A file icon operation opened " + asked + " windows.");
        return asked;
    }
    // An item of the menu at the end of a pack list, made as opening it makes it, or null when the menu leaves it out.
    internal static ToolStripItem MenuItem(LauncherForm form, bool files, string text)
    {
        typeof(LauncherForm).GetMethod("BuildPackMenu", Instance).Invoke(form, new object[] { files });
        return ((ContextMenuStrip)typeof(LauncherForm).GetField("packMenu", Instance).GetValue(form)).Items.Cast<ToolStripItem>().SingleOrDefault(item => item.Text == text);
    }
    // The lists of apps and file types: BetterIcon's own, and what it takes of the ones main publishes.
    public static void RunLists(string root, Action<bool, string> check)
    {
        string folder = Path.Combine(root, "published lists");
        Directory.CreateDirectory(folder);
        string appsFile = Path.Combine(folder, "ArtCraftApps.json"), typesFile = Path.Combine(folder, "ProjectFileTypes.json");
        string[] kept = ArtCraftApps.Further;
        int own = ProjectFormat.All.Length - ProjectFormat.Further.Length;
        try {
            ArtCraftApps.Use(null); ProjectFormat.Use(null);
            string[] keys = ArtCraftApps.Keys;
            check(keys.Take(3).SequenceEqual(new[] { "PhotoCraft", "VectorCraft", "FilmCraft" }) && keys.Contains("ArtCraftLauncher") && keys.Contains("CraftAnything") && keys.Contains("NoteCraft") &&
                keys.Length >= 24 && ProjectFormat.All.Length == own && own >= 104 && ProjectFormat.Further.Length == 0,
                "BetterIcon's own apps are the ones its list of apps names, in its order, and its file types those of its list of file types");
            File.WriteAllText(appsFile, "[{\"Name\":\"PhotoCraft\",\"Id\":\"photocraft\"},{\"Name\":\"WidgetCraft\",\"Id\":\"widgetcraft\",\"MacBundleId\":\"com.example.widgetcraft\"},{\"Name\":\"Setup Craft\"}," +
                "{\"Name\":\"Plain\"},{\"Name\":5},{\"Id\":\"nameless\"},\"text\",{\"Name\":\"Gadget Craft\"}]");
            File.WriteAllText(typesFile, "[{\"Key\":\".pcraft\",\"Application\":\"WidgetCraft\",\"ProgIds\":[\"Widgetcraft.Stolen\"]}," +
                "{\"Key\":\".widget\",\"Application\":\"WidgetCraft\",\"Native\":true,\"ProgIds\":[\"Widgetcraft.Document\"]}," +
                "{\"Key\":\".widgetx\",\"Application\":\"WidgetCraft\",\"Fallback\":\".widget\",\"Aliases\":[\".wdx\"]}," +
                "{\"Key\":\".exe\",\"Application\":\"WidgetCraft\"},{\"Key\":\".js\",\"Application\":\"WidgetCraft\"},{\"Key\":\".WIDE\",\"Application\":\"WidgetCraft\"},{\"Key\":\"widget\",\"Application\":\"WidgetCraft\"}," +
                "{\"Key\":\".class\",\"Application\":\"WidgetCraft\",\"ProgIds\":[\"txtfile\"]},{\"Key\":\".class2\",\"Application\":\"WidgetCraft\",\"Shared\":{\"exefile\":\"PhotoCraft\"}}," +
                "{\"Key\":\".stranger\",\"Application\":\"OtherCraft\"},{\"Key\":\".nofall\",\"Application\":\"WidgetCraft\",\"Fallback\":\".nowhere\"}," +
                "{\"Key\":\".alias\",\"Application\":\"WidgetCraft\",\"Aliases\":[\".psd\"]},{\"Key\":\".alias2\",\"Application\":\"WidgetCraft\",\"Aliases\":[\".lnk\"]}," +
                "{\"Key\":\".widget\",\"Application\":\"PhotoCraft\"},null," +
                "{\"Key\":\".gadget2\",\"Application\":\"GadgetCraft\",\"Shared\":{\"Photocraft.Image\":\"PhotoCraft\"}}]");
            PublishedLists lists = PublishedLists.Read(folder);
            bool apps = ArtCraftApps.Use(lists.Names), types = ProjectFormat.Use(lists.Formats);
            ProjectFormat photo = ProjectFormat.All.First(f => f.Key == ".pcraft"), widget = ProjectFormat.All.FirstOrDefault(f => f.Key == ".widget");
            if (!ProjectFormat.Further.SequenceEqual(new[] { ".widget", ".widgetx", ".gadget2" }))
                Console.WriteLine("  Further apps: " + String.Join(", ", ArtCraftApps.Further) + "; further file types: " + String.Join(", ", ProjectFormat.Further));
            check(apps && ArtCraftApps.Further.SequenceEqual(new[] { "WidgetCraft", "Gadget Craft" }) && ArtCraftApps.Keys.Contains("GadgetCraft") && ArtCraftApps.Keys.Length == keys.Length + 2,
                "A published app BetterIcon does not have is added; one it has, one with a word of an installer, one without Craft and an entry that names none are not");
            check(types && ProjectFormat.Further.SequenceEqual(new[] { ".widget", ".widgetx", ".gadget2" }) && ProjectFormat.All.Length == own + 3 && widget != null && widget.Native &&
                widget.Application == "WidgetCraft" && ProjectFormat.IsListed(".widget") && ProjectFormat.IsListed(".wdx") && ProjectFormat.Classes.ContainsKey("Widgetcraft.Document") &&
                ProjectFormat.Classes["Widgetcraft.Document"] == "WidgetCraft" && ProjectFormat.ClassNames.Contains("Widgetcraft.Document"),
                "A published file type BetterIcon does not list is added for an app it knows, with its file classes, aliases and fallback");
            check(photo.Application == "PhotoCraft" && !photo.ProgIds.Contains("Widgetcraft.Stolen") && !ProjectFormat.Classes.ContainsKey("Widgetcraft.Stolen") &&
                ProjectFormat.All.Count(f => f.Key == ".widget") == 1, "A published entry never changes a file type BetterIcon lists, and the first of two for one file type is the one taken");
            check(new[] { ".exe", ".js", ".wide", "widget", ".class", ".class2", ".stranger", ".nofall", ".alias", ".alias2", ".lnk" }.All(key => !ProjectFormat.IsListed(key)) &&
                !ProjectFormat.Classes.ContainsKey("txtfile") && !ProjectFormat.Classes.ContainsKey("exefile"),
                "A published file type is refused when Windows runs it, when its name has the wrong form, when its file class is not an ArtCraft app's own, when its app is unknown and when its fallback or alias is not free");
            check(!ArtCraftApps.Use(lists.Names) && !ProjectFormat.Use(lists.Formats), "The same published lists again change nothing");
            // An app that is no longer known takes its file types with it.
            bool fewer = ArtCraftApps.Use(new[] { "Gadget Craft" }), gone = ProjectFormat.Use(lists.Formats);
            // The list's later entry for .widget, PhotoCraft's, is then the first that can be taken.
            check(fewer && gone && ProjectFormat.Further.SequenceEqual(new[] { ".widget", ".gadget2" }) && ProjectFormat.All.First(f => f.Key == ".widget").Application == "PhotoCraft" &&
                !ProjectFormat.IsListed(".widgetx") && !ProjectFormat.IsListed(".wdx") && !ProjectFormat.Classes.ContainsKey("Widgetcraft.Document"),
                "File types follow their app: once it is no longer known, its published file types are no longer listed");
            // Files that are not lists give nothing, and never an error.
            File.WriteAllText(appsFile, "{\"Name\":\"WidgetCraft\"}"); File.WriteAllText(typesFile, "[{\"Key\":");
            PublishedLists damaged = PublishedLists.Read(folder);
            File.Delete(typesFile); Directory.CreateDirectory(typesFile); File.WriteAllText(appsFile, new string(' ', 2 * 1024 * 1024));
            PublishedLists unreadable = PublishedLists.Read(folder), missing = PublishedLists.Read(Path.Combine(folder, "none")), unnamed = PublishedLists.Read(null);
            check(damaged.Names.Count == 0 && damaged.Formats.Count == 0 && unreadable.Names.Count == 0 && unreadable.Formats.Count == 0 && missing.Names.Count == 0 && missing.Formats.Count == 0 &&
                unnamed.Names.Count == 0 && PublishedLists.Folder(null) == null && PublishedLists.Folder(root) == Path.Combine(root, "pack-catalog", "published"),
                "Published lists that are damaged, too long, a folder or missing give no apps and no file types");
        }
        finally { ArtCraftApps.Use(kept); ProjectFormat.Use(null); }
    }
    // Every icon that a key's classes name.
    static IEnumerable<string> Icons(RegistryKey key)
    {
        foreach (string name in key.GetSubKeyNames()) using (RegistryKey child = key.OpenSubKey(name)) {
            string icon = name == "DefaultIcon" ? child.GetValue("") as string : null;
            if (icon != null && icon.StartsWith("\"", StringComparison.Ordinal)) yield return icon;
            foreach (string deeper in Icons(child)) yield return deeper;
        }
    }
    public static void Run(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        string links = Path.Combine(root, "file-type-links"), state = Path.Combine(root, "file-type-state");
        Directory.CreateDirectory(links); Directory.CreateDirectory(state);
        File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(links, "PhotoCraft.lnk"));
        string preferencesPath = Path.Combine(state, "tray-preferences.json");
        File.WriteAllText(preferencesPath, json.Serialize(new Preferences { Theme = "Craft-Icons-Zach/HyGel", IconSize = 48, Hotkey = new HotkeySettings { Enabled = false } }));
        string registryPath;
        using (SHA256 sha = SHA256.Create())
            registryPath = @"Software\BetterIcon-Fixtures\" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Path.Combine(state, "project-file-icons")))).Replace("-", "");
        Exception failure = null;
        try {
            using (RegistryKey classes = Registry.CurrentUser.CreateSubKey(registryPath + @"\Classes"))
            using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset))
            using (EventWaitHandle stop = new EventWaitHandle(false, EventResetMode.AutoReset))
            using (LauncherForm form = new LauncherForm(source, new FixtureConfig { ShortcutDirectory = new[] { links }, StateDirectory = state, KeepOpenForAutomation = true }, true, show, stop))
            using (LauncherContext context = new LauncherContext(form))
            using (System.Windows.Forms.Timer ready = new System.Windows.Forms.Timer { Interval = 50 }) {
                Func<string, object> field = name => typeof(LauncherForm).GetField(name, Instance).GetValue(form);
                Func<Preferences> saved = () => json.Deserialize<Preferences>(File.ReadAllText(preferencesPath));
                // PhotoCraft, PdfCraft and WordCraft open their own files here. PNG opens elsewhere.
                Set(classes, ".pcraft", "Photocraft.Document"); Set(classes, ".pdf", "PdfCraft.Document");
                Set(classes, ".docx", "WordCraft.Document"); Set(classes, ".png", "Other.Image");
                // SVG was given to VectorCraft through Open with.
                Set(classes, ".svg", @"Applications\vectorcraft.exe");
                Set(classes, @"Photocraft.Document\DefaultIcon", "original.ico,0");
                ready.Tick += delegate {
                    if ((bool)field("busy") || field("catalog") == null) return;
                    ready.Stop();
                    try {
                        form.ShowManager(); ((TabControl)field("pages")).SelectedIndex = 1; Application.DoEvents();
                        ComboBox themes = (ComboBox)field("themes"), fileThemes = (ComboBox)field("fileThemes");
                        ListView apps = (ListView)field("apps"), preview = (ListView)field("packPreview"), filePreview = (ListView)field("filePreview");
                        Button applyFiles = (Button)field("applyFiles"), appMore = (Button)field("appMore"), fileMore = (Button)field("fileMore");
                        // An item of a list's menu, or null when the menu leaves it out, and what the closed file type list says.
                        Func<bool, string, ToolStripItem> menuItem = (files, text) => MenuItem(form, files, text);
                        Func<string> shown = () => (string)fileThemes.GetType().GetProperty("ShownText").GetValue(fileThemes, null);
                        Func<bool> accented = () => applyFiles.BackColor.ToArgb() == ((AppearancePalette)field("appearancePalette")).Accent.ToArgb();
                        Label fileDetails = (Label)field("filePackDetails"), status = (Label)field("status");
                        List<Bitmap> appArtwork = (List<Bitmap>)field("appArtwork");
                        ThemeEntry[] appPacks = themes.Items.OfType<ThemeEntry>().ToArray(), filePacks = fileThemes.Items.OfType<ThemeEntry>().ToArray();
                        check(fileThemes.Items[0] is string && (string)fileThemes.Items[0] == "Original file icons" && fileThemes.SelectedIndex == 0 && filePacks.Length == 19 && filePacks.All(pack => pack.HasFileIcons),
                            "The file type list starts with the original icons and holds only packs with file artwork");
                        check(!appPacks.Any(pack => pack.Pack == "Craft-Icons-Komplett") && filePacks.Count(pack => pack.Pack == "Craft-Icons-Komplett") == 5 && appPacks.All(pack => pack.IsDefault || pack.IconCount > 0),
                            "Komplett's document packs moved from the app list to the file type list");
                        check(filePacks.Count(pack => pack.Pack == "Craft-Icons-Mike22") == 3 && filePacks.Where(pack => pack.Pack == "Craft-Icons-Mike22").All(pack => appPacks.Contains(pack)),
                            "A pack with both kinds of artwork is offered in each list");
                        check(themes.Parent == fileThemes.Parent && themes.Top == fileThemes.Top && themes.Right <= appMore.Left && appMore.Right < fileThemes.Left && fileThemes.Right <= fileMore.Left
                            && Math.Abs(themes.Width - fileThemes.Width) <= 2 && themes.Parent.Controls.OfType<Button>().Count() == 2,
                            "The two pack pickers sit side by side, each with its menu button at its end and no other button");
                        check(!filePreview.Visible && applyFiles.Text == "Restore original file icons..." && !applyFiles.Visible && fileDetails.Text == "Original file icons from your installed apps." && shown() == "Original file icons  \u00B7  In use" && saved().AppliedFileTheme == null,
                            "With the original file icons chosen, and none changed yet, the preview stays hidden, the list says that they are in use and there is no button to restore them (" + shown() + ")");
                        check(menuItem(false, "Remove pack...") != null && menuItem(true, "Remove pack...") == null && menuItem(true, "Customize...") == null, "The original file icons cannot be removed, while the chosen app pack can");

                        // Browsing packs leaves the Launcher alone.
                        ThemeEntry started = (ThemeEntry)themes.SelectedItem;
                        check(started.Id == "Craft-Icons-Zach/HyGel" && saved().AppliedTheme == started.Id, "An upgraded installation keeps showing the pack it had chosen");
                        int[] before = Pixels(appArtwork[0]); {
                            themes.SelectedItem = appPacks.First(pack => pack.Id == "Craft-Icons-Zach/Pop"); LoadingTests.Wait(form);
                            check(saved().Theme == "Craft-Icons-Zach/Pop" && saved().AppliedTheme == started.Id && Pixels(appArtwork[0]).SequenceEqual(before) && preview.Items.Count == 24,
                                "Choosing an app pack previews it and leaves the Launcher on the applied pack");
                            ThemeEntry documents = filePacks.First(pack => pack.Id == "Craft-Icons-Komplett/Standard");
                            fileThemes.SelectedItem = documents;
                            check((bool)field("busy") && ((Control)field("loadingPanel")).Visible, "Choosing a file type pack shows the loading indication");
                            LoadingTests.Wait(form);
                            check(filePreview.Visible && filePreview.Items.Count == 14 && filePreview.Items.Cast<ListViewItem>().Any(item => item.Text == "PdfCraft") && fileDetails.Text == "Icons for " + ProjectFormat.Artwork(documents).Expanded().Count + " file types"
                                && saved().FileTheme == documents.Id && saved().Theme == "Craft-Icons-Zach/Pop" && Pixels(appArtwork[0]).SequenceEqual(before),
                                "Choosing a file type pack previews its artwork and saves that choice on its own");
                            check(applyFiles.Text == "Apply file icons..." && applyFiles.Visible && applyFiles.Enabled && accented() && Math.Abs(preview.Width - filePreview.Width) <= 2 && preview.Right <= filePreview.Left,
                                "The file type preview shares the row with the app preview, and its button is there in the accent color");
                            check(menuItem(true, "Remove pack...") != null && menuItem(false, "Remove pack...") != null && menuItem(true, "Restore file icons...") == null, "Each list's menu can remove the pack chosen in it, and nothing can be restored yet");
                            string problem = (string)typeof(TrayTests).GetMethod("SettingsLayoutProblem", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { (Control)field("settingsContent") });
                            foreach (Size size in new[] { new Size(790, 570), new Size(900, 818) }) {
                                form.Size = size; form.PerformLayout(); Application.DoEvents();
                                problem = problem ?? (string)typeof(TrayTests).GetMethod("SettingsLayoutProblem", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { (Control)field("settingsContent") });
                            }
                            check(problem == null, "Both previews and both buttons fit Manage Icons" + (problem == null ? "" : ": " + problem));

                            // Apply through the window that asks, to the disposable registry key only.
                            string[] rows = null, tips = null; string words = null, title = null;
                            check(status.Text == "", "Choosing packs and icons that one sees leaves the status line empty (" + status.Text + ")");
                            status.Text = "Something was done."; Operation(form, false, false, dialog => { });
                            check(Text(classes, @"Photocraft.Document\DefaultIcon") == "original.ico,0" && Text(classes, @"PdfCraft.Document\DefaultIcon") == null && status.Text == "Something was done." && saved().AppliedFileTheme == null && accented(),
                                "Canceling the window before file icons changes nothing, nor what the status line says (" + status.Text + ")");
                            // The window is whole with text one and a half times and twice as large, as Windows' scaling makes it.
                            List<string> cut = new List<string>(); Font usual = form.Font; Size asBefore = form.Size; AutoScaleMode scaling = form.AutoScaleMode; form.AutoScaleMode = AutoScaleMode.None; float dpi; using (Graphics canvas = form.CreateGraphics()) dpi = canvas.DpiX;
                            foreach (float scale in new[] { 1F, 1.5F, 2F }) {
                                form.Font = new Font(usual.FontFamily, usual.SizeInPoints * scale * 96F / dpi);
                                Operation(form, false, false, dialog => {
                                    string closed = ShortcutScopeTests.Trouble(dialog); ShortcutScopeTests.Opened(dialog); string open = ShortcutScopeTests.Trouble(dialog); ListView list = (ListView)dialog.Controls.Find("ChangeApps", true).Single();
                                    cut.AddRange(list.Items.Cast<ListViewItem>().SelectMany(item => new[] { 0, 1 }.Where(column => TextRenderer.MeasureText(item.SubItems[column].Text, list.Font).Width > list.Columns[column].Width).Select(column => item.SubItems[column].Text)).Concat(new[] { closed, open }).Where(text => text != null).Select(text => scale + ": " + text));
                                });
                            }
                            form.Font = usual; form.Size = asBefore; form.AutoScaleMode = scaling; form.PerformLayout(); Application.DoEvents();
                            check(cut.Count == 0, "The window before file icons change is whole at every scaling, and so is every row of its list (" + String.Join("; ", cut) + ")");
                            // A file type gets another icon while the window is open.
                            int asked = Operation(form, false, true, dialog => Set(classes, @"Photocraft.Document\DefaultIcon", "another.ico,0"));
                            check(asked == 1 && status.Text == "Your file types changed while this window was open. No icons changed. Choose Apply file icons again." && Text(classes, @"PdfCraft.Document\DefaultIcon") == null && Text(classes, @"Photocraft.Document\DefaultIcon") == "another.ico,0", "When a file type changes while the window is open no icon changes, and the line alone says so and what to do (" + asked + ", " + status.Text + ")");
                            Set(classes, @"Photocraft.Document\DefaultIcon", "original.ico,0");
                            Operation(form, false, true, dialog => {
                                words = ShortcutScopeTests.Words(dialog); title = dialog.Text + ", " + ((Button)dialog.AcceptButton).Text + ", " + ((Button)dialog.CancelButton).Text; rows = ShortcutScopeTests.Opened(dialog);
                                tips = new[] { ".pdf", ".svg", ".png" }.Select(name => ShortcutScopeTests.Tip(dialog, name)).ToArray();
                            });
                            // Three classes follow their app, then the Open with entry. Eight ArtCraft formats that nothing opens yet take their icon directly.
                            const string gets = ": Gets the pack's icon"; string[] changing = rows.Where(row => row.EndsWith(gets, StringComparison.Ordinal)).Select(row => row.Substring(0, row.Length - gets.Length)).ToArray();
                            check(words == "Apply " + documents.PackTitle + "? | 12 file types get its icons. You can put the original ones back at any time. | Show the 12 file types" && title == "Apply file icons, Apply, Cancel" && changing.Length == 12 && rows.Take(12).All(row => row.EndsWith(gets, StringComparison.Ordinal))
                                && new[] { ".pdf", ".pcraft", ".docx", ".svg", ".fcproj" }.All(changing.Contains) && rows.Contains(".png: Stays: another app opens it") && rows.Contains(".xlsx: Stays: no app opens it"),
                                "File icons change after the window that app icons have. It counts the file types, and its list names them, those that stay at its end and why (" + words + "; " + title + "; " + String.Join(", ", rows) + ")");
                            check(tips[0] == ".pdf (PdfCraft)" && tips[1] == ".svg (VectorCraft)" + Environment.NewLine + "VectorCraft's icon in Open with menus may change too." && tips[2] == ".png (PhotoCraft) \u00B7 another app opens it",
                                "The tooltip of a file type names its app, and what else changes with one that was given to its app through Open with (" + String.Join(" | ", tips) + ")");
                            string photo = Text(classes, @"Photocraft.Document\DefaultIcon"), pdf = Text(classes, @"PdfCraft.Document\DefaultIcon"), word = Text(classes, @"WordCraft.Document\DefaultIcon");
                            Func<string, string> file = value => value == null ? null : value.Substring(1, value.LastIndexOf('"') - 1);
                            check(new[] { photo, pdf, word }.All(value => value != null && value.EndsWith("\",0") && File.Exists(file(value)) && file(value).StartsWith(Path.Combine(state, "project-file-icons"), StringComparison.OrdinalIgnoreCase))
                                && new[] { photo, pdf, word }.Distinct().Count() == 3 && Text(classes, @"Other.Image\DefaultIcon") == null && Text(classes, ".png") == "Other.Image" && Text(classes, ".pdf") == "PdfCraft.Document",
                                "Applying writes a converted icon for each ready file class and keeps every opener");
                            // The pack has artwork for the files of 14 apps. An icon is made only of what a file type here needs.
                            string[] made = Directory.GetFiles(Path.Combine(state, "project-file-icons", "images")).OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray(), used = Icons(classes).Select(file).Where(path => path.StartsWith(state, StringComparison.OrdinalIgnoreCase)).Distinct().OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();
                            check(used.Length > 3 && used.Length < documents.AppFileIcons.Count && made.SequenceEqual(used, StringComparer.OrdinalIgnoreCase), "No icon is made of artwork that no file type here gets (" + made.Length + " made, " + used.Length + " used, artwork for the files of " + documents.AppFileIcons.Count + " apps)");
                            string vector = Text(classes, @"Applications\vectorcraft.exe\DefaultIcon");
                            check(vector != null && File.Exists(file(vector)) && vector != photo && Text(classes, ".svg") == @"Applications\vectorcraft.exe",
                                "Applying writes the Open with entry's icon and keeps the Open with choice");
                            check(status.Text == "12 file types have " + ChangeTexts.Of(documents.PackTitle) + " icons." && !(bool)field("busy") && Pixels(appArtwork[0]).SequenceEqual(before), "Applying file icons says how many file types have the pack's icons and leaves the Launcher alone (" + status.Text + ")");
                            Preferences live = (Preferences)field("preferences"); string appPack = live.AppliedTheme; live.AppliedTheme = ThemeEntry.DefaultThemeId; bool apart = menuItem(false, "Restore app defaults...") == null; live.AppliedTheme = appPack;
                            check(saved().AppliedFileTheme == documents.Id && shown() == documents.DisplayName + "  \u00B7  In use" && applyFiles.Visible && applyFiles.Enabled && !accented() && menuItem(true, "Restore file icons...") != null && apart,
                                "The pack whose file icons were applied is saved and in use, its button no longer has the accent color, and its menu can restore (" + shown() + ")");
                            // With every file type at the pack's icon nothing is asked and nothing is written, and the line says what is true anyway. A version before
                            // that saved no pack: this one is known again.
                            ((Preferences)field("preferences")).AppliedFileTheme = null; typeof(LauncherForm).GetMethod("UpdatePackButtons", Instance).Invoke(form, null); bool unknown = shown() == documents.DisplayName && accented();
                            Func<string> records = () => String.Join("|", Directory.GetFiles(Path.Combine(state, "project-file-icons")).OrderBy(path => path, StringComparer.Ordinal).Select(path => path + " " + File.GetLastWriteTimeUtc(path).Ticks)); string kept = records(), line = status.Text;
                            status.Text = ""; asked = Operation(form, false, true);
                            check(asked == 0 && status.Text == line && line == "12 file types have " + ChangeTexts.Of(documents.PackTitle) + " icons." && records() == kept && Text(classes, @"PdfCraft.Document\DefaultIcon") == pdf, "Where every file type has the pack's icon already no window opens, nothing is written, and the line says what is true anyway (" + asked + ", " + status.Text + ")");
                            check(unknown && saved().AppliedFileTheme == documents.Id && shown().EndsWith("In use", StringComparison.Ordinal) && !accented(), "File icons an earlier version applied belong to no pack until Apply finds that they are the pack's (" + shown() + ")");
                            fileThemes.SelectedIndex = 0; LoadingTests.Wait(form);
                            check(shown() == "Original file icons" && applyFiles.Visible && applyFiles.Enabled && !accented() && applyFiles.Text == "Restore original file icons..." && menuItem(true, "Restore file icons...") == null && status.Text == "",
                                "While file icons are changed, choosing the original ones offers to restore them (" + shown() + ", " + status.Text + ")");
                            fileThemes.SelectedItem = documents; LoadingTests.Wait(form);
                            using (Icon written = new Icon(file(pdf), 32, 32)) check(written.Width == 32, "The written file icon is a readable Windows icon");

                            List<string> working = new List<string>(); EventHandler heard = delegate { working.Add(status.Text); }; status.TextChanged += heard;
                            Operation(form, true, true, dialog => { words = ShortcutScopeTests.Words(dialog); title = dialog.Text + ", " + ((Button)dialog.AcceptButton).Text; rows = ShortcutScopeTests.Opened(dialog); }); status.TextChanged -= heard;
                            check(working.FirstOrDefault() == "Looking at your file types..." && working.Contains("Restoring the original file icons..."), "While it works the line says that it looks at the file types, and then what it does (" + String.Join(" | ", working) + ")");
                            check(words == "Restore the original file icons? | 12 file types get their own icons back. | Show the 12 file types" && title == "Restore file icons, Restore" && rows.Length == 12 && rows.All(row => row.EndsWith(": Gets its own icon back", StringComparison.Ordinal)), "A Restore asks in the same window (" + words + "; " + title + "; " + String.Join(", ", rows) + ")");
                            check(Text(classes, @"Photocraft.Document\DefaultIcon") == "original.ico,0" && classes.OpenSubKey("PdfCraft.Document") == null && classes.OpenSubKey("WordCraft.Document") == null && classes.OpenSubKey(".fcproj") == null
                                && classes.OpenSubKey("Applications") == null
                                && status.Text == "12 file types have their own icons back.",
                                "Restoring returns each file class to its earlier icon, removes the keys BetterIcon added and says how many file types have their own icons back (" + status.Text + ")");
                            check(saved().AppliedFileTheme == ThemeEntry.DefaultThemeId && shown() == documents.DisplayName && accented() && menuItem(true, "Restore file icons...") == null, "Once the original file icons are back they are in use, and nothing can be restored any more (" + shown() + ")");
                            live.AppliedFileTheme = documents.Id; ReapplyTests.Call(form, "SavePreferences"); asked = Operation(form, true, true);
                            check(asked == 0 && status.Text == "The original file icons are in use." && saved().AppliedFileTheme == ThemeEntry.DefaultThemeId, "With nothing to restore no window opens, the line says that the original icons are in use, and so do the lists (" + asked + ", " + status.Text + ")");

                            ThemeEntry mixed = filePacks.First(pack => pack.Id == "Craft-Icons-Mike22/CraftApps AIO November - Dark");
                            fileThemes.SelectedItem = mixed; LoadingTests.Wait(form);
                            check(filePreview.Items.Count == 14 && saved().FileTheme == mixed.Id && filePreview.Items.Cast<ListViewItem>().All(item => !String.IsNullOrEmpty(item.ToolTipText)),
                                "A pack with app and file artwork previews its file icons when chosen as the file type pack");
                            fileThemes.SelectedIndex = 0; LoadingTests.Wait(form);
                            check(!filePreview.Visible && saved().FileTheme == null && applyFiles.Text == "Restore original file icons..." && !applyFiles.Visible && preview.Width > filePreview.Width && shown() == "Original file icons  \u00B7  In use" && status.Text == "",
                                "Choosing the original file icons clears the saved pack and returns the row to the app preview");

                            // Each list's menu takes away the pack chosen in that list.
                            Func<bool, bool, string> remove = (files, confirm) => {
                                string message = null;
                                using (System.Windows.Forms.Timer answer = new System.Windows.Forms.Timer { Interval = 25 }) {
                                    answer.Tick += delegate {
                                        Form dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(window => window != form && window.Visible);
                                        if (dialog == null) return;
                                        answer.Stop();
                                        message = dialog.Text + " | " + String.Join(" ", dialog.Controls[0].Controls.OfType<Label>().Select(label => label.Text)) + " | " + ((Button)dialog.AcceptButton).Text;
                                        dialog.DialogResult = confirm ? DialogResult.OK : DialogResult.Cancel;
                                    };
                                    answer.Start(); menuItem(files, "Remove pack...").PerformClick(); answer.Stop();
                                }
                                LoadingTests.Wait(form);
                                return message;
                            };
                            Func<ComboBox, string, ThemeEntry> listed = (picker, id) => picker.Items.OfType<ThemeEntry>().FirstOrDefault(pack => pack.Id == id);
                            const string pop = "Craft-Icons-Zach/Pop";
                            fileThemes.SelectedItem = listed(fileThemes, documents.Id); LoadingTests.Wait(form);
                            string question = remove(true, false); const string off = "Take this pack off the list. Show again in Settings brings it back.", yes = " | Remove pack";
                            check(question == "Remove " + documents.PackTitle + "? | " + off + yes && listed(fileThemes, documents.Id) != null && saved().FileTheme == documents.Id,
                                "Remove pack in the file type list's menu names the chosen file type pack, and canceling keeps it (" + question + ")");
                            int appCount = themes.Items.Count;
                            remove(true, true);
                            check(listed(fileThemes, documents.Id) == null && fileThemes.SelectedIndex == 0 && saved().FileTheme == null && menuItem(true, "Remove pack...") == null
                                && themes.Items.Count == appCount && ((ThemeEntry)themes.SelectedItem).Id == pop && status.Text == "Pack removed.",
                                "It removes the file type pack and leaves the app list and its chosen pack alone");
                            fileThemes.SelectedItem = listed(fileThemes, mixed.Id); LoadingTests.Wait(form);
                            question = remove(true, true);
                            check(question == "Remove " + mixed.PackTitle + "? | " + off + " It leaves both the app and the file type list." + yes && listed(fileThemes, mixed.Id) == null && listed(themes, mixed.Id) == null
                                && themes.Items.Count == appCount - 1 && ((ThemeEntry)themes.SelectedItem).Id == pop,
                                "Removing a pack that holds both kinds of artwork says so and takes it out of both lists (" + question + ")");
                            ThemeEntry other = fileThemes.Items.OfType<ThemeEntry>().First();
                            fileThemes.SelectedItem = other; LoadingTests.Wait(form);
                            int fileCount = fileThemes.Items.Count;
                            question = remove(false, true);
                            check(question == "Remove Pop? | " + off + yes && listed(themes, pop) == null && fileThemes.Items.Count == fileCount
                                && fileThemes.SelectedItem is ThemeEntry && ((ThemeEntry)fileThemes.SelectedItem).Id == other.Id && saved().FileTheme == other.Id,
                                "Remove pack in the app list's menu removes the chosen app pack and leaves the file type list and its chosen pack alone (" + question + ")");

                            // Types outside the index whose class runs PhotoCraft take a personal pack's PhotoCraft-files art, and
                            // the window lists them too.
                            string programs = Path.Combine(root, "file-type-programs", "PhotoCraft"); Directory.CreateDirectory(programs);
                            string photoExe = Path.Combine(programs, "photocraft.exe"); File.Copy(Path.Combine(root, "LaunchProbe.exe"), photoExe, true);
                            Set(classes, @"Photocraft.Document\shell\open\command", "\"" + photoExe + "\" \"%1\"");
                            Set(classes, @"BIFixture.Catch\shell\open\command", "\"" + photoExe + "\" \"%1\"");
                            Set(classes, ".bicatch", "BIFixture.Catch"); Set(classes, ".bicatch2", "BIFixture.Catch");
                            // One class for two listed types, each with art of its own in the pack.
                            Set(classes, ".psd", "Photocraft.PhotoshopDocument"); Set(classes, ".psb", "Photocraft.PhotoshopDocument");
                            // A type outside the index given to PhotoCraft through Open with, whose entry runs PhotoCraft's program.
                            Set(classes, @"Applications\photocraft.exe\shell\open\command", "\"" + photoExe + "\" \"%1\""); Set(classes, ".bicatch3", @"Applications\photocraft.exe");
                            string artFolder = Path.Combine(root, "catch-all-pack"); Directory.CreateDirectory(Path.Combine(artFolder, "FileTypes"));
                            foreach (var art in new[] { Tuple.Create("PhotoCraft-files.png", Color.Purple), Tuple.Create("pcraft.png", Color.Red), Tuple.Create("psd.png", Color.Red), Tuple.Create("psb.png", Color.Purple) })
                                using (Bitmap image = new Bitmap(32, 32)) { using (Graphics g = Graphics.FromImage(image)) g.Clear(art.Item2); image.Save(Path.Combine(artFolder, "FileTypes", art.Item1), System.Drawing.Imaging.ImageFormat.Png); }
                            ThemeEntry mine = ((PackLibrary)field("library")).Import(artFolder);
                            typeof(LauncherForm).GetMethod("ShowSavedPack", Instance, null, new[] { typeof(ThemeEntry), typeof(bool) }, null).Invoke(form, new object[] { mine, true });
                            LoadingTests.Wait(form);
                            bool tipped = filePreview.Items.Cast<ListViewItem>().Any(item => (item.ToolTipText ?? "").Contains("Also other file types PhotoCraft opens"));
                            const string everyFile = "It gets the icon the pack has for all of PhotoCraft's files.", openWith = "PhotoCraft's icon in Open with menus may change too.";
                            Operation(form, false, true, dialog => { rows = ShortcutScopeTests.Opened(dialog); tips = new[] { ".bicatch, .bicatch2", ".bicatch3", ".pcraft" }.Select(name => ShortcutScopeTests.Tip(dialog, name)).ToArray(); });
                            string catchIcon = Text(classes, @"BIFixture.Catch\DefaultIcon");
                            check(((ThemeEntry)fileThemes.SelectedItem).Id == mine.Id && rows.Contains(".bicatch, .bicatch2" + gets) && tips[0] == ".bicatch, .bicatch2 (PhotoCraft)" + Environment.NewLine + everyFile && tips[2] == ".pcraft (PhotoCraft)" && catchIcon != null && File.Exists(file(catchIcon))
                                && file(catchIcon).StartsWith(Path.Combine(state, "project-file-icons"), StringComparison.OrdinalIgnoreCase) && Text(classes, ".bicatch") == "BIFixture.Catch" && classes.OpenSubKey(@".bicatch\DefaultIcon") == null,
                                "The window lists the types outside BetterIcon's list that a class of PhotoCraft opens, their tooltip says which icon they get, and Apply gives the class the pack's PhotoCraft-files art (" + String.Join(", ", rows) + "; " + String.Join(" | ", tips) + ")");
                            string openColor = IconColor(Text(classes, @"Applications\photocraft.exe\DefaultIcon"));
                            check(rows.Contains(".bicatch3" + gets) && tips[1] == ".bicatch3 (PhotoCraft)" + Environment.NewLine + everyFile + Environment.NewLine + openWith && openColor == "purple",
                                "The tooltip of a type outside the list that was given to PhotoCraft through Open with says that Open with menus may change too, and the entry takes the PhotoCraft-files art (" + tips[1] + "; " + openColor + ")");
                            check(IconColor(catchIcon) == "purple" && IconColor(Text(classes, @"Photocraft.Document\DefaultIcon")) == "red",
                                "Apply gives the class itself the pack's PhotoCraft-files art, which draws purple, while PhotoCraft's own class draws the red pcraft art");
                            check(tipped, "The file type preview's tile for PhotoCraft's art says it also covers the other file types PhotoCraft opens");
                            line = status.Text; status.Text = ""; asked = Operation(form, false, true);
                            check(asked == 0 && line == rows.Count(row => row.EndsWith(gets, StringComparison.Ordinal)) + " file types have " + ChangeTexts.Of(mine.PackTitle) + " icons." && status.Text == line, "Applying the same pack again asks nothing, and the line counts the types outside the list as before (" + asked + ", " + line + ", " + status.Text + ")");
                            // Images the pack loses: one that breaks after the pack was shown, then two that are gone before another
                            // change of the pack is saved. What they drew keeps its icon, although the pack has other art for it.
                            const string lost = ": Stays: its image in the pack is missing or damaged"; string[] left = null;
                            Func<string[]> drawn = () => new[] { @"Photocraft.Document", @"Photocraft.PhotoshopDocument", @"BIFixture.Catch", @"Applications\photocraft.exe" }.Select(target => IconColor(Text(classes, target + @"\DefaultIcon"))).ToArray();
                            string[] asApplied = drawn(); File.WriteAllText(mine.FileIcons[".psd"], "no picture"); asked = Operation(form, false, true); left = ShortcutScopeTests.Left(form);
                            check(asApplied.SequenceEqual(new[] { "red", "red", "purple", "purple" }) && drawn().SequenceEqual(asApplied) && asked == 0 && left != null && left.SequenceEqual(new[] { ".psb, .psd" + lost }) && status.Text.Contains(" icons. Left out: .psd. "),
                                "A file type whose own art can't be read keeps its icon, and no other art of the pack takes its place. The line names it, and Show lists it (" + String.Join(", ", drawn()) + "; " + status.Text + "; " + String.Join(", ", left ?? new[] { "no list" }) + ")");
                            File.Delete(mine.FileIcons[".psd"]); File.Delete(mine.UnlistedFileIcons["PhotoCraft"]);
                            var rest = mine.FileIcons.Where(icon => icon.Key != ".psd").ToDictionary(icon => icon.Key, icon => icon.Value); rest[".pcraft"] = Path.Combine(artFolder, "FileTypes", "PhotoCraft-files.png");
                            ThemeEntry worn = ((PackLibrary)field("library")).Save(mine.Name, rest, mine.LibraryId);
                            typeof(LauncherForm).GetMethod("ShowSavedPack", Instance, null, new[] { typeof(ThemeEntry), typeof(bool) }, null).Invoke(form, new object[] { worn, true });
                            LoadingTests.Wait(form); Operation(form, false, true, dialog => { words = ShortcutScopeTests.Words(dialog); rows = ShortcutScopeTests.Opened(dialog).Where(row => !row.EndsWith(" app opens it", StringComparison.Ordinal)).ToArray(); }); line = status.Text; left = ShortcutScopeTests.Left(form);
                            string[] stay = { ".bicatch, .bicatch2" + lost, ".bicatch3" + lost, ".psb, .psd" + lost };
                            check(((ThemeEntry)fileThemes.SelectedItem).Id == worn.Id && drawn().SequenceEqual(new[] { "purple", "red", "purple", "purple" }) && words.Contains(" | 1 file type gets its icon. You can put the original one back at any time. | Show the file types") && rows.SequenceEqual(new[] { ".pcraft" + gets }.Concat(stay)) &&
                                    line == "1 file type has " + ChangeTexts.Of(worn.PackTitle) + " icon. 3 file types were left as they are." && left != null && left.SequenceEqual(stay),
                                "Applying a pack that lost images changes the file types it still has art for, and lists those of the lost images with the reason, before and after (" + String.Join(", ", drawn()) + "; " + words + "; " + String.Join(", ", rows) + "; " + line + "; " + String.Join(", ", left ?? new[] { "no list" }) + ")");
                            Operation(form, true, true);
                            check(catchIcon != null && classes.OpenSubKey(@"BIFixture.Catch\DefaultIcon") == null && Text(classes, @"BIFixture.Catch\shell\open\command") != null && status.Text.EndsWith(" file types have their own icons back.", StringComparison.Ordinal),
                                "Restoring the file icons takes that art off the class again");
                            // An icon that somebody changed since stays, and the original ones are in use all the same.
                            Operation(form, false, true); Set(classes, @"Photocraft.Document\DefaultIcon", "by hand.ico,0"); asked = Operation(form, true, true); line = status.Text; left = ShortcutScopeTests.Left(form);
                            check(asked == 0 && line == "The original file icons are in use. 1 file type was left as it is." && left != null && left.SequenceEqual(new[] { ".pcraft: Stays: changed outside BetterIcon" }) && Text(classes, @"Photocraft.Document\DefaultIcon") == "by hand.ico,0" && saved().AppliedFileTheme == ThemeEntry.DefaultThemeId && !shown().EndsWith("In use", StringComparison.Ordinal),
                                "A file icon that was changed outside BetterIcon stays and is told, and the original ones are in use without a window (" + asked + ", " + line + ", " + String.Join(", ", left ?? new[] { "no list" }) + ", " + shown() + ")");
                        }
                        stop.Set();
                    }
                    catch (Exception error) { failure = error; context.ExitThread(); }
                };
                ready.Start(); Application.Run(context);
            }
        }
        finally {
            Registry.CurrentUser.DeleteSubKeyTree(registryPath, false);
            // Leave no empty parent key behind when this was the only fixture.
            const string fixtures = @"Software\BetterIcon-Fixtures";
            bool empty;
            using (RegistryKey parent = Registry.CurrentUser.OpenSubKey(fixtures)) empty = parent != null && parent.SubKeyCount == 0 && parent.ValueCount == 0;
            if (empty) Registry.CurrentUser.DeleteSubKey(fixtures, false);
        }
        if (failure != null) throw failure;
        RunPublished(root, source, json, check);
        RunWithdrawn(root, source, json, check);
    }

    // The colour at the centre of the icon a DefaultIcon value names: purple, red, other, or why there is none.
    static string IconColor(string value)
    {
        if (value == null || !value.StartsWith("\"") || value.LastIndexOf('"') < 1) return "none";
        string path = value.Substring(1, value.LastIndexOf('"') - 1);
        if (!File.Exists(path)) return "missing";
        using (Icon icon = new Icon(path, 32, 32))
        using (Bitmap image = icon.ToBitmap()) {
            Color c = image.GetPixel(image.Width / 2, image.Height / 2);
            return c.A < 200 ? "clear" : c.R > 90 && c.B > 90 && c.G < 60 ? "purple" : c.R > 180 && c.G < 60 && c.B < 60 ? "red" : "other";
        }
    }
    public static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (string folder in Directory.GetDirectories(from)) CopyFolder(folder, Path.Combine(to, Path.GetFileName(folder)));
    }
    const string OptinPack = "Craft-Icons-OptinFixture/Files";
    const string PublishedTitle = "A published pack whose list names PhotoCraft's art FileTypes/PhotoCraft-files, chosen and applied as the tray does, gives that art to a class outside the index that runs PhotoCraft, and its format art to PhotoCraft's own class";
    // A published pack the way the tray takes it: Test-TrayUI.ps1 leaves a downloaded pack in a state of its own, named by a
    // refreshed pack list, whose PhotoCraft art is FileTypes/PhotoCraft-files.png (purple) beside its pcraft art (red).
    public static void RunPublished(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        string built = Path.Combine(root, "optin-packs-state");
        if (!Directory.Exists(built)) { Console.WriteLine("SKIP " + PublishedTitle + " (Test-TrayUI.ps1 made no published pack fixture)"); return; }
        string state = Path.Combine(root, "optin-packs-run"), links = Path.Combine(root, "optin-packs-links");
        CopyFolder(built, state); Directory.CreateDirectory(links);
        File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(links, "PhotoCraft.lnk"));
        File.WriteAllText(Path.Combine(state, "tray-preferences.json"), json.Serialize(new Preferences { Theme = "Craft-Icons-Zach/HyGel", FileTheme = OptinPack, IconSize = 48, Hotkey = new HotkeySettings { Enabled = false } }));
        string programs = Path.Combine(root, "optin-programs", "PhotoCraft"); Directory.CreateDirectory(programs);
        string photoExe = Path.Combine(programs, "photocraft.exe"); File.Copy(Path.Combine(root, "LaunchProbe.exe"), photoExe, true);
        string registryPath;
        using (SHA256 sha = SHA256.Create())
            registryPath = @"Software\BetterIcon-Fixtures\" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Path.Combine(state, "project-file-icons")))).Replace("-", "");
        Exception failure = null;
        try {
            using (RegistryKey classes = Registry.CurrentUser.CreateSubKey(registryPath + @"\Classes"))
            using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset))
            using (EventWaitHandle stop = new EventWaitHandle(false, EventResetMode.AutoReset))
            using (LauncherForm form = new LauncherForm(source, new FixtureConfig { ShortcutDirectory = new[] { links }, StateDirectory = state, KeepOpenForAutomation = true }, true, show, stop))
            using (LauncherContext context = new LauncherContext(form))
            using (System.Windows.Forms.Timer ready = new System.Windows.Forms.Timer { Interval = 50 }) {
                Func<string, object> field = name => typeof(LauncherForm).GetField(name, Instance).GetValue(form);
                // PhotoCraft's class and a class outside the index, both run by PhotoCraft's program in PhotoCraft's folder.
                Set(classes, ".pcraft", "Photocraft.Document"); Set(classes, @"Photocraft.Document\shell\open\command", "\"" + photoExe + "\" \"%1\"");
                Set(classes, @"BIFixture.Catch\shell\open\command", "\"" + photoExe + "\" \"%1\""); Set(classes, ".bicatch", "BIFixture.Catch");
                ready.Tick += delegate {
                    if ((bool)field("busy") || field("catalog") == null) return;
                    ready.Stop();
                    try {
                        form.ShowManager(); ((TabControl)field("pages")).SelectedIndex = 1; Application.DoEvents();
                        ThemeEntry files = ((ComboBox)field("fileThemes")).SelectedItem as ThemeEntry;
                        Label status = (Label)field("status");
                        string tip = null;
                        Operation(form, false, true, dialog => { ShortcutScopeTests.Opened(dialog); tip = ShortcutScopeTests.Tip(dialog, ".bicatch"); });
                        string catchIcon = Text(classes, @"BIFixture.Catch\DefaultIcon"), photoIcon = Text(classes, @"Photocraft.Document\DefaultIcon");
                        // Read by name, so this check also runs against builds from before the field existed.
                        PropertyInfo optedField = typeof(ThemeEntry).GetProperty("UnlistedFileIconApps");
                        string[] opted = files == null || optedField == null ? null : optedField.GetValue(files, null) as string[];
                        check(files != null && files.Id == OptinPack && !files.Managed && opted != null && opted.SequenceEqual(new[] { "PhotoCraft" })
                            && tip == ".bicatch (PhotoCraft)" + Environment.NewLine + "It gets the icon the pack has for all of PhotoCraft's files." && IconColor(catchIcon) == "purple" && IconColor(photoIcon) == "red" && status.Text == "2 file types have " + ChangeTexts.Of(files.PackTitle) + " icons.", PublishedTitle);
                        Operation(form, true, true);
                        stop.Set();
                    }
                    catch (Exception error) { failure = error; context.ExitThread(); }
                };
                ready.Start(); Application.Run(context);
            }
        }
        finally {
            Registry.CurrentUser.DeleteSubKeyTree(registryPath, false);
            const string fixtures = @"Software\BetterIcon-Fixtures";
            bool empty;
            using (RegistryKey parent = Registry.CurrentUser.OpenSubKey(fixtures)) empty = parent != null && parent.SubKeyCount == 0 && parent.ValueCount == 0;
            if (empty) Registry.CurrentUser.DeleteSubKey(fixtures, false);
        }
        if (failure != null) throw failure;
    }
    const string WithdrawnTitle = "Remove pack deletes the local copy of a downloaded pack the pack list no longer names, and the pack leaves the list";
    // A downloaded pack that the pack list no longer names: the published-pack fixture's state with the pack list of the
    // WebP fixture in its place, which names other packs.
    public static void RunWithdrawn(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        string built = Path.Combine(root, "optin-packs-state"), otherList = Path.Combine(root, "webp-packs-state", "pack-catalog", "latest.tsv");
        if (!Directory.Exists(built) || !File.Exists(otherList)) { Console.WriteLine("SKIP " + WithdrawnTitle + " (Test-TrayUI.ps1 made no published pack fixtures)"); return; }
        string state = Path.Combine(root, "withdrawn-packs-run"), links = Path.Combine(root, "withdrawn-packs-links");
        CopyFolder(built, state); Directory.CreateDirectory(links);
        File.Copy(otherList, Path.Combine(state, "pack-catalog", "latest.tsv"), true);
        File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(links, "PhotoCraft.lnk"));
        string preferencesPath = Path.Combine(state, "tray-preferences.json");
        File.WriteAllText(preferencesPath, json.Serialize(new Preferences { Theme = "Craft-Icons-Zach/HyGel", FileTheme = OptinPack, IconSize = 48, Hotkey = new HotkeySettings { Enabled = false } }));
        // The receipt keeps the name the fixture's first folder gave it, so its removal is checked in Test-PackCatalog.ps1.
        Func<int> copies = () => Directory.Exists(Path.Combine(state, "downloads")) ? Directory.GetDirectories(Path.Combine(state, "downloads"), "Files", SearchOption.AllDirectories).Length : 0;
        string registryPath;
        using (SHA256 sha = SHA256.Create())
            registryPath = @"Software\BetterIcon-Fixtures\" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Path.Combine(state, "project-file-icons")))).Replace("-", "");
        Exception failure = null;
        try {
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
                        form.ShowManager(); ((TabControl)field("pages")).SelectedIndex = 1; Application.DoEvents();
                        ComboBox fileThemes = (ComboBox)field("fileThemes"), themes = (ComboBox)field("themes");
                        Label status = (Label)field("status");
                        Func<ThemeEntry> listed = () => fileThemes.Items.OfType<ThemeEntry>().FirstOrDefault(pack => pack.Id == OptinPack);
                        ThemeEntry withdrawn = listed();
                        check(withdrawn != null && withdrawn.Withdrawn && withdrawn.Downloaded && ((string)fileThemes.GetType().GetProperty("ShownText").GetValue(fileThemes, null)).EndsWith("  \u00B7  No longer offered", StringComparison.Ordinal) && fileThemes.SelectedItem == withdrawn &&
                            copies() == 1 && themes.Items.OfType<ThemeEntry>().All(pack => !pack.Withdrawn),
                            "A downloaded pack the pack list no longer names stays listed, and its label says it is no longer offered");
                        Func<bool, string> remove = confirm => {
                            string message = null;
                            using (System.Windows.Forms.Timer answer = new System.Windows.Forms.Timer { Interval = 25 }) {
                                answer.Tick += delegate {
                                    Form dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(window => window != form && window.Visible);
                                    if (dialog == null) return;
                                    answer.Stop();
                                    message = dialog.Text + " | " + String.Join(" ", dialog.Controls[0].Controls.OfType<Label>().Select(label => label.Text)) + " | " + ((Button)dialog.AcceptButton).Text;
                                    dialog.DialogResult = confirm ? DialogResult.OK : DialogResult.Cancel;
                                };
                                answer.Start(); MenuItem(form, true, "Remove pack...").PerformClick(); answer.Stop();
                            }
                            return message;
                        };
                        string asked = remove(false);
                        check(asked == "Remove " + withdrawn.PackTitle + "? | It is no longer in the pack list, so it can't be downloaded again. Its downloaded files are deleted. Icons you applied stay as they are. | Remove pack" && listed() != null && copies() == 1,
                            "Remove says that a withdrawn pack can't be downloaded again, and canceling keeps it (" + asked + ")");
                        remove(true);
                        bool done = ReapplyTests.WaitFor(() => !(bool)field("busy") && listed() == null, 60);
                        check(done && copies() == 0 && status.Text.Contains("It is no longer in the pack list.") && json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).FileTheme == null, WithdrawnTitle);
                        stop.Set();
                    }
                    catch (Exception error) { failure = error; context.ExitThread(); }
                };
                ready.Start(); Application.Run(context);
            }
        }
        finally {
            Registry.CurrentUser.DeleteSubKeyTree(registryPath, false);
            const string fixtures = @"Software\BetterIcon-Fixtures";
            bool empty;
            using (RegistryKey parent = Registry.CurrentUser.OpenSubKey(fixtures)) empty = parent != null && parent.SubKeyCount == 0 && parent.ValueCount == 0;
            if (empty) Registry.CurrentUser.DeleteSubKey(fixtures, false);
        }
        if (failure != null) throw failure;
    }
}
