using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using BetterIcon.Tray;

static class PackTests
{
    static bool Rejects(Action action) { try { action(); return false; } catch (Exception) { return true; } }
    public static void Run(string root, string source, Catalog catalog, Action<bool, string> check)
    {
        string state = Path.Combine(root, "pack-tests-state"); Directory.CreateDirectory(state);
        PackLibrary library = new PackLibrary(Path.Combine(state, "packs"));
        ThemeEntry[] omega = catalog.Themes.Where(t => t.Pack == "Craft-Icons-Zach").ToArray();
        check(omega.Length == 37 && omega.Count(t => t.Expanded) == 13 && omega.All(t => t.Author == "OmegaDarling" && t.ToString().Contains("OmegaDarling") && t.Id.StartsWith("Craft-Icons-Zach/")), "OmegaDarling credits are public while existing pack IDs stay stable");
        check(omega.Any(t => t.FullTitle == "Skewd / OmegaDarling" && t.Name == "Skewd_filetypes") && !omega.Any(t => t.ToString().Contains("_filetypes")) && new ThemeEntry { Name = "My_filetypes", Managed = true }.PackTitle == "My_filetypes",
            "A published file type pack goes by its name without the ending of its folder, and one of the user's own by the name they gave it");
        int icons = catalog.Themes.Where(t => !t.Expanded).Sum(t => t.IconCount), more = catalog.Themes.Where(t => t.Expanded).Sum(t => t.IconCount);
        check(catalog.Themes.Length == 135 && icons == 1403 && more == 312 && !catalog.Themes.Any(t => t.Name == "OilSlick"), "Thirteen OmegaDarling app packs are present in the 135-theme catalog with 1403 app icons, and their expanded packs with 24 each (" + catalog.Themes.Length + " themes, " + icons + " and " + more + " icons)");
        ThemeEntry[] komplett = catalog.Themes.Where(t => t.Pack == "Craft-Icons-Komplett").ToArray(), mike = catalog.Themes.Where(t => t.Pack == "Craft-Icons-Mike22").ToArray();
        check(komplett.Length == 5 && komplett.All(t => t.IconCount == 0 && t.Icons.Length == 0 && t.FileIconCount == 14 && t.AppFileIcons.Count == 14 && t.AppFileIcons.Values.All(File.Exists)),
            "Komplett's document artwork is file type artwork for the apps it draws");
        check(mike.Length == 3 && mike.All(t => t.IconCount == 15 && t.AppFileIcons.Count == 14 && t.AppFileIcons.ContainsKey("PhotoCraft") && t.AppFileIcons.Values.All(File.Exists))
            && catalog.Themes.Count(t => t.HasFileIcons) == 24 && catalog.Themes.Sum(t => t.FileIconCount) == 1387,
            "A pack can carry app icons and file type artwork together (" + catalog.Themes.Count(t => t.HasFileIcons) + " packs with file icons, " + catalog.Themes.Sum(t => t.FileIconCount) + " file icons)");
        FileArtwork documents = ProjectFormat.Artwork(komplett[0]);
        check(documents.Tiles().Count == 14 && documents.Expanded().ContainsKey(".pdf") && documents.Expanded().ContainsKey(".docx") && documents.Expanded().ContainsKey(".pcraft") && !documents.Formats.Any(),
            "Artwork drawn per app covers each file type that app opens");
        check(catalog.Themes.SelectMany(t => t.Icons).All(icon => !String.IsNullOrEmpty(icon.PreviewPath) && File.Exists(icon.PreviewPath)
                && new[] { ".png", ".svg", ".webp" }.Contains(Path.GetExtension(icon.PreviewPath), StringComparer.OrdinalIgnoreCase))
            && catalog.Themes.Where(theme => theme.Icons.Length > 0).All(theme => {
                string path = theme.Icons[0].PreviewPath;
                if (Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase)) {
                    using (Bitmap image = SvgArtwork.Render(File.ReadAllBytes(path), 128)) return image.Width == 128 && image.Height == 128;
                }
                // A WebP preview is the artwork itself; its header gives its size.
                if (Path.GetExtension(path).Equals(".webp", StringComparison.OrdinalIgnoreCase)) return WebpArtwork.Side(path) >= 120;
                using (Image image = Image.FromFile(path)) return Math.Max(image.Width, image.Height) >= 120;
            }),
            "The catalog retains source-sized PNG or renderable SVG previews alongside shortcut artwork");
        check(library.VisibleThemes(catalog.Themes).Length == catalog.Themes.Length, "An empty personal library preserves all bundled packs");
        string input = Path.Combine(state, "Imported sample"); Directory.CreateDirectory(input);
        string png = Path.Combine(input, "PhotoCraft.png");
        using (Bitmap bitmap = new Bitmap(32, 32)) { using (Graphics g = Graphics.FromImage(bitmap)) g.Clear(Color.CornflowerBlue); bitmap.Save(png, ImageFormat.Png); }
        byte[] originalPng = File.ReadAllBytes(png);
        ThemeEntry created = library.Save("My mix", new Dictionary<string, string> { { "PhotoCraft", png } }, null);
        string oldIcon = created.Icons[0].Path;
        check(created.Managed && created.IconCount == 1 && created.Id.StartsWith("User/") && oldIcon != png && File.ReadAllBytes(oldIcon).SequenceEqual(originalPng), "Creating a custom pack copies its chosen artwork into the personal library");
        check(new PackLibrary(library.Root).VisibleThemes(catalog.Themes).Any(t => t.Id == created.Id && t.Name == "My mix"), "Custom pack metadata survives reopening the library");
        WorkerClient worker = new WorkerClient(source, new FixtureConfig { ShortcutDirectory = new[] { root }, StateDirectory = state });
        byte[] originalShortcut = File.ReadAllBytes(Path.Combine(root, "PhotoCraft.lnk"));
        WorkerReply preview = worker.Run(new WorkerRequest { Action = "Preview", Scope = "CurrentUser", Theme = created.Id }, false).GetAwaiter().GetResult();
        WorkerReply legacyName = worker.Run(new WorkerRequest { Action = "Preview", Scope = "CurrentUser", Theme = "Craft-Icons-Zach/HyGel" }, false).GetAwaiter().GetResult();
        WorkerReply publicName = worker.Run(new WorkerRequest { Action = "Preview", Scope = "CurrentUser", Theme = "Craft-Icons-OmegaDarling/HyGel" }, false).GetAwaiter().GetResult();
        check(legacyName.Plan.Length == 1 && publicName.Plan.Length == 1 && legacyName.Plan[0].Icon == publicName.Plan[0].Icon && legacyName.Plan[0].Status == publicName.Plan[0].Status,
            "The public OmegaDarling folder name and saved legacy IDs resolve to the same artwork");
        check(preview.Plan.Length == 1 && preview.Plan[0].Status == "Ready" && preview.Plan[0].Icon == oldIcon, "The native worker previews a personal pack through the existing installer");
        using (Bitmap bitmap = new Bitmap(32, 32)) { using (Graphics g = Graphics.FromImage(bitmap)) g.Clear(Color.Coral); bitmap.Save(png, ImageFormat.Png); }
        ThemeEntry edited = library.Save("My edited mix", new Dictionary<string, string> { { "PhotoCraft", png } }, created.LibraryId);
        check(edited.LibraryId == created.LibraryId && edited.Id != created.Id && File.ReadAllBytes(oldIcon).SequenceEqual(originalPng), "Editing creates an immutable revision without changing previously reviewed artwork");
        WorkerReply applied = worker.Run(new WorkerRequest { Action = "Apply", Scope = "CurrentUser", Theme = created.Id, ExpectedPlan = preview.Plan }, false).GetAwaiter().GetResult();
        check(applied.Results.Length == 1 && applied.Results[0].Status == "Applied", "A reviewed personal pack still applies after its library entry is edited");
        string installedIcon = BetterIcon.Windows.ShellLink.Read(Path.Combine(root, "PhotoCraft.lnk")).IconPath;
        library.Remove(edited);
        check(!library.VisibleThemes(catalog.Themes).Any(t => t.Managed) && File.Exists(installedIcon) && File.Exists(oldIcon), "Removing a personal pack leaves applied icons and reviewed artwork intact");
        WorkerReply restore = worker.Run(new WorkerRequest { Action = "RestorePreview", Scope = "CurrentUser" }, false).GetAwaiter().GetResult();
        worker.Run(new WorkerRequest { Action = "Restore", Scope = "CurrentUser", ExpectedStateHash = restore.StateHash }, false).GetAwaiter().GetResult();
        check(File.ReadAllBytes(Path.Combine(root, "PhotoCraft.lnk")).SequenceEqual(originalShortcut), "Original shortcuts restore exactly after the custom pack is removed");
        ThemeEntry bundled = catalog.Themes[0]; byte[] bundleBytes = File.ReadAllBytes(bundled.Icons[0].Path);
        library.Remove(bundled);
        check(!library.VisibleThemes(catalog.Themes).Any(t => t.Id == bundled.Id) && File.ReadAllBytes(bundled.Icons[0].Path).SequenceEqual(bundleBytes), "Removing a bundled pack hides it without touching repository artwork");
        library.RestoreBundled(); check(library.VisibleThemes(catalog.Themes).Length == catalog.Themes.Length, "Restore built-in packs makes hidden bundled packs available again");
        ThemeEntry imported = library.Import(input);
        check(imported.IconCount == 1 && File.Exists(imported.Icons[0].Path), "Folder import recognizes app-named PNG artwork");
        string zipPath = Path.Combine(state, "ZIP sample.zip");
        using (ZipArchive zip = ZipFile.Open(zipPath, ZipArchiveMode.Create)) ZipFileExtensions.CreateEntryFromFile(zip, png, "One theme/PhotoCraft.png");
        ThemeEntry zipped = library.Import(zipPath);
        check(zipped.IconCount == 1 && zipped.Name == "ZIP sample", "ZIP import copies recognized artwork without extracting archive paths");
        string manifest = Path.Combine(library.Root, "library.json"); byte[] beforeInvalid = File.ReadAllBytes(manifest);
        check(Rejects(() => library.Import(zipPath)) && File.ReadAllBytes(manifest).SequenceEqual(beforeInvalid), "Duplicate personal names fail without changing the library");
        File.Copy(png, Path.Combine(input, "PhotoCraft alternate.png"));
        check(Rejects(() => library.Import(input)), "Ambiguous imports reject multiple variants for the same app");
        string unsafeZip = Path.Combine(state, "Unsafe.zip");
        using (ZipArchive zip = ZipFile.Open(unsafeZip, ZipArchiveMode.Create)) ZipFileExtensions.CreateEntryFromFile(zip, png, "../PhotoCraft.png");
        check(Rejects(() => library.Import(unsafeZip)) && File.ReadAllBytes(manifest).SequenceEqual(beforeInvalid), "Traversal entries in a ZIP are rejected without publishing a pack");
        string invalid = Path.Combine(state, "invalid.png"); File.WriteAllText(invalid, "This is not an image.");
        check(Rejects(() => library.Save("Invalid", new Dictionary<string, string> { { "PhotoCraft", invalid } }, null)) && File.ReadAllBytes(manifest).SequenceEqual(beforeInvalid), "Invalid images cannot leave a partially published pack");
        check(Rejects(() => library.Save("Empty", new Dictionary<string, string>(), null)), "Custom packs require at least one assigned icon");
        check(Rejects(() => library.Save("Invalid app", new Dictionary<string, string> { { "../escape", png } }, null)), "Custom mappings reject unsupported app identifiers");
        check(Rejects(() => library.Save("Removed", new Dictionary<string, string> { { "PhotoCraft", png } }, edited.LibraryId)), "An editor cannot overwrite a pack removed since it opened");
        byte[] oversized = (byte[])originalPng.Clone(); oversized[16] = 0; oversized[17] = 0; oversized[18] = 16; oversized[19] = 1; File.WriteAllBytes(invalid, oversized);
        check(Rejects(() => library.Save("Oversized", new Dictionary<string, string> { { "PhotoCraft", invalid } }, null)), "Oversized PNG dimensions are rejected before decoding");
        Sharing(state, png, catalog.Themes[0], check);
        // Keep this link outside root so the main launcher fixtures remain unchanged.
        string launcherLinks = Path.Combine(Path.GetDirectoryName(root), "bettericon-launcher-pack-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(launcherLinks);
        string launcherPath = Path.Combine(launcherLinks, "ArtCraft Launcher.lnk");
        File.Copy(Path.Combine(root, "PhotoCraft.lnk"), launcherPath);
        byte[] launcherOriginal = File.ReadAllBytes(launcherPath);
        ThemeEntry launcherPack = library.Save("Launcher custom", new Dictionary<string, string> { { "ArtCraftLauncher", png } }, null);
        check(launcherPack.Icons.Single().Application == "ArtCraftLauncher", "Personal packs accept ArtCraft Launcher artwork");
        WorkerClient launcherWorker = new WorkerClient(source, new FixtureConfig { ShortcutDirectory = new[] { launcherLinks }, StateDirectory = state });
        WorkerReply launcherCatalog = launcherWorker.Run(new WorkerRequest { Action = "Catalog" }, false).GetAwaiter().GetResult();
        AppEntry launcher = launcherCatalog.Catalog.Apps.Single();
        check(launcher.Application == "ArtCraftLauncher" && launcher.UsingDefaultIcon && launcher.CanRestoreDefault && !launcher.RestoreAvailable && !String.IsNullOrEmpty(launcher.IconPath), "The native worker resolves a launcher's implicit default without claiming a backup");
        WorkerReply launcherPlan = launcherWorker.Run(new WorkerRequest { Action = "Preview", Theme = launcherPack.Id, Scope = "CurrentUser" }, false).GetAwaiter().GetResult();
        WorkerReply launcherApply = launcherWorker.Run(new WorkerRequest { Action = "Apply", Theme = launcherPack.Id, Scope = "CurrentUser", ExpectedPlan = launcherPlan.Plan }, false).GetAwaiter().GetResult();
        check(launcherApply.Results.Length == 1 && launcherApply.Results[0].Status == "Applied", "A personal launcher icon applies through the native worker with a recoverable backup");
        WorkerReply launcherPreview = launcherWorker.Run(new WorkerRequest { Action = "RestorePreview", Application = "ArtCraftLauncher", Scope = "CurrentUser" }, false).GetAwaiter().GetResult();
        WorkerReply launcherRestore = launcherWorker.Run(new WorkerRequest { Action = "Restore", Application = "ArtCraftLauncher", Scope = "CurrentUser", ExpectedStateHash = launcherPreview.StateHash }, false).GetAwaiter().GetResult();
        check(launcherPreview.Results.Length == 1 && launcherRestore.Results.Single().Status == "Restored" && File.ReadAllBytes(launcherPath).SequenceEqual(launcherOriginal), "ArtCraft Launcher restores byte-for-byte through the reviewed native worker path");
        string launcherImport = Path.Combine(state, "Launcher import"); Directory.CreateDirectory(launcherImport); File.Copy(png, Path.Combine(launcherImport, "ArtCraft Launcher.png"));
        check(library.Import(launcherImport).Icons.Single().Application == "ArtCraftLauncher", "Launcher artwork imports with its spaced official app name");
        WebP(state, png, check);
        ArtCraftAppChecks(root, source, state, png, catalog, check);
        ZipLimits(state, check);
        DamagedLists(state, check);
        LostImages(state, check);
        DamagedImports(state, check);
        Together(state, check); UnusedArtwork(state, check);
        try { ArtworkNames(state, source, check); FilesOnly(state, check); CountLines(check); WholeExports(state, check); SameNames(state, check); }
        finally { ArtCraftApps.UseCustom(new string[0]); }
        LargePacks(state, catalog, check);
        SvgTests.Run(root, source, check);
    }
    static string Refusal(Action action) { try { action(); return null; } catch (Exception error) { return error.Message; } }
    static string Picture(string path, Color color)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using (Bitmap bitmap = new Bitmap(48, 48)) {
            // Noise, so that a file cut in half has lost half of its picture and not only its end.
            Random random = new Random(color.ToArgb());
            for (int y = 0; y < 48; y++) for (int x = 0; x < 48; x++) bitmap.SetPixel(x, y, Color.FromArgb(color.R, color.G, random.Next(256)));
            bitmap.Save(path, ImageFormat.Png);
        }
        return path;
    }
    static void CutShort(string path) { byte[] bytes = File.ReadAllBytes(path); File.WriteAllBytes(path, bytes.Take(bytes.Length / 2).ToArray()); }
    static string[] DamagedFiles(PackLibrary library) { return Directory.GetFiles(library.Root, "library.damaged-*.json"); }
    static string[] Images(string folder) { return Directory.GetFiles(folder, "*.png", SearchOption.AllDirectories); }
    // As if the images there had been stored some hours ago.
    static void Earlier(string folder, int hours) { foreach (string image in Images(folder)) File.SetLastWriteTimeUtc(image, File.GetLastWriteTimeUtc(image).AddHours(-hours)); }
    static void WithoutDescriptions(PackLibrary library) { foreach (string description in Directory.GetFiles(library.Root, "bettericon-pack.json", SearchOption.AllDirectories)) File.Delete(description); }
    // Changes to a library made with 1.36.2, which writes the list alone: an edit stores a further revision without a description
    // and leaves the earlier one with its own, and a removal marks the record.
    static void UnderAnEarlierVersion(PackLibrary library, string edited, string name, string image, string removed)
    {
        string file = Path.Combine(library.Root, "library.json"), revision = Guid.NewGuid().ToString("N"); JavaScriptSerializer json = new JavaScriptSerializer();
        var list = (Dictionary<string, object>)json.DeserializeObject(File.ReadAllText(file));
        Func<string, Dictionary<string, object>> record = pack => new[] { "Packs", "FileOnlyPacks", "MorePacks" }.SelectMany(key => (object[])list[key]).Cast<Dictionary<string, object>>().Single(item => (string)item["Name"] == pack);
        record(removed)["Removed"] = true;
        var changed = record(edited); changed["Revision"] = revision; changed["Name"] = name;
        string folder = Path.Combine(library.Root, (string)changed["Id"], revision); Directory.CreateDirectory(folder); File.WriteAllBytes(Path.Combine(folder, "PhotoCraft.png"), File.ReadAllBytes(image));
        File.WriteAllText(file, json.Serialize(list));
    }
    static string[] Names(PackLibrary library) { return library.VisibleThemes(new ThemeEntry[0]).Select(pack => pack.Name + "/" + pack.Author + "/" + pack.IconCount + "/" + (pack.FileIcons == null ? 0 : pack.FileIcons.Count)).OrderBy(name => name, StringComparer.Ordinal).ToArray(); }
    static PackLibrary ThreePacks(string root, string art)
    {
        PackLibrary library = new PackLibrary(root);
        library.Save("First", new Dictionary<string, string> { { "PhotoCraft", Picture(Path.Combine(art, "photo.png"), Color.Red) } }, null, "Ann");
        library.Save("Second", new Dictionary<string, string> { { "FilmCraft", Picture(Path.Combine(art, "film.png"), Color.Green) }, { ".pdf", Picture(Path.Combine(art, "pdf.png"), Color.Blue) } }, null, "Ben");
        library.Save("Third", new Dictionary<string, string> { { ".pcraft", Picture(Path.Combine(art, "pcraft.png"), Color.Gray) } }, null);
        return library;
    }
    // The list of personal packs, packs\library.json, as a crash, a full disk or another program can leave it.
    static void DamagedLists(string state, Action<bool, string> check)
    {
        string art = Path.Combine(state, "damaged art");
        string[] all = { "First/Ann/1/0", "Second/Ben/1/1", "Third//0/1" };
        // One record that can't be used, in each way its values can be wrong.
        List<string> wrong = new List<string>(), lost = new List<string>();
        int number = 0;
        foreach (string record in new[] { "null", "\"text\"", "{\"Name\":\"Second\"}", "{\"Id\":5,\"Revision\":[],\"Name\":\"Second\",\"Icons\":\"none\"}", "{\"Name\":\"Second\",\"Removed\":\"maybe\"}",
            "{\"Id\":\"@\",\"Revision\":\"00000000000000000000000000000000\",\"Name\":\"Second\",\"Icons\":{\"FilmCraft\":\"..\\\\FilmCraft.png\"}}" }) {
            PackLibrary library = ThreePacks(Path.Combine(state, "one record " + ++number), art);
            string file = Path.Combine(library.Root, "library.json");
            JavaScriptSerializer json = new JavaScriptSerializer();
            var list = (Dictionary<string, object>)json.DeserializeObject(File.ReadAllText(file));
            string kept = record.Replace("@", (string)((Dictionary<string, object>)((object[])list["Packs"])[1])["Id"]);
            list["Packs"] = new[] { ((object[])list["Packs"])[0], json.DeserializeObject(kept) };
            File.WriteAllText(file, json.Serialize(list));
            string[] seen = Names(library);
            // Every change of the list keeps the record as it is.
            library.Save("Fourth", new Dictionary<string, string> { { "PhotoCraft", Path.Combine(art, "photo.png") } }, null);
            library.Remove(library.VisibleThemes(new ThemeEntry[0]).Single(pack => pack.Name == "Third"));
            string after = json.Serialize(((Dictionary<string, object>)json.DeserializeObject(File.ReadAllText(file)))["Packs"]);
            string name = record.Contains("Second") ? "Second" : "";
            if (!seen.SequenceEqual(new[] { all[0], all[2] }) || !library.UnusablePacks.SequenceEqual(new[] { name }) || library.TakeNews() != null || DamagedFiles(library).Length != 0) wrong.Add(record + " gives " + String.Join(", ", seen) + " without \"" + String.Join(", ", library.UnusablePacks) + "\"");
            if (!after.Contains(json.Serialize(json.DeserializeObject(kept))) || !Names(library).SequenceEqual(new[] { all[0], "Fourth//1/0" })) lost.Add(record);
        }
        check(wrong.Count == 0, "A record of a personal pack that can't be used costs only that pack, and is named (" + String.Join("; ", wrong) + ")");
        check(lost.Count == 0, "Changes to other personal packs keep that record in the list as it is (" + String.Join("; ", lost) + ")");

        // A list that can't be read at all, also an empty object, which would otherwise pass for a new library.
        wrong.Clear(); number = 0;
        foreach (string text in new[] { "{}", "", "[]", "null", "{\"Schema\":1,\"Packs\":[{\"Id\":", "{\"Schema\":1}", "{\"Schema\":1,\"Packs\":{}}", "\0\0\0\0" }) {
            PackLibrary library = ThreePacks(Path.Combine(state, "no list " + ++number), art);
            string file = Path.Combine(library.Root, "library.json");
            File.WriteAllText(file, text, new UTF8Encoding(false));
            library = new PackLibrary(library.Root);
            string[] seen = Names(library); string news = library.TakeNews() ?? "";
            library.Save("Fourth", new Dictionary<string, string> { { "PhotoCraft", Path.Combine(art, "photo.png") } }, null);
            string[] damaged = DamagedFiles(library);
            if (!seen.SequenceEqual(all) || damaged.Length != 1 || File.ReadAllText(damaged[0]) != text || !news.Contains(Path.GetFileName(damaged[0])) || library.TakeNews() != null ||
                !Names(new PackLibrary(library.Root)).SequenceEqual(new[] { all[0], "Fourth//1/0", all[1], all[2] })) wrong.Add("\"" + text + "\": " + String.Join(", ", seen) + "; " + news);
        }
        check(wrong.Count == 0, "A list that can't be read is kept under another name, and the packs are made again from their folders with their names and authors (" + String.Join(" | ", wrong) + ")");

        // What still reads of a damaged list counts first: the packs that were removed and the built-in packs that are hidden.
        PackLibrary part = ThreePacks(Path.Combine(state, "half a list"), art);
        part.Remove(part.VisibleThemes(new ThemeEntry[0]).Single(pack => pack.Name == "First")); part.Remove(new ThemeEntry { Id = "Hidden/Pack" });
        string partFile = Path.Combine(part.Root, "library.json");
        File.WriteAllText(partFile, File.ReadAllText(partFile).Replace("\"MorePacks\":[]", "\"MorePacks\":5"));
        ThemeEntry[] rest = new PackLibrary(part.Root).VisibleThemes(new[] { new ThemeEntry { Id = "Hidden/Pack" }, new ThemeEntry { Id = "Shown/Pack" } });
        check(rest.Length == 3 && rest[0].Id == "Shown/Pack" && rest.Skip(1).Select(pack => pack.Name).OrderBy(name => name).SequenceEqual(new[] { "Second", "Third" }) && DamagedFiles(part).Length == 1,
            "What still reads of a damaged list is used: a removed pack stays removed and a hidden pack hidden");

        // 1.37.0, then some time on 1.36.2, then 1.37.0 again, and then the list is damaged. looked: the list was read in between.
        Func<string, bool, string[]> andBack = (name, looked) => {
            PackLibrary back = ThreePacks(Path.Combine(state, name), art); Earlier(back.Root, 1);
            UnderAnEarlierVersion(back, "First", "First again", Path.Combine(art, "film.png"), "Second");
            string[] listed = looked ? Names(new PackLibrary(back.Root)) : new[] { "not looked" };
            File.WriteAllText(Path.Combine(back.Root, "library.json"), "{");
            PackLibrary forth = new PackLibrary(back.Root); string[] made = Names(forth); string news = forth.TakeNews() ?? "";
            ThemeEntry mine = forth.VisibleThemes(new ThemeEntry[0]).Single(pack => pack.Name.StartsWith("First", StringComparison.Ordinal));
            bool last = File.ReadAllBytes(mine.Icons.Single().Path).SequenceEqual(File.ReadAllBytes(Path.Combine(art, "film.png")));
            return new[] { String.Join(", ", listed), String.Join(", ", made), last ? "last images" : "earlier images", news.Contains("Packs you removed earlier can be in it again.") ? "said" : "not said" };
        };
        string[] afterLook = andBack("there and back", true), withoutLook = andBack("there and lost", false);
        check(afterLook.Take(3).SequenceEqual(new[] { "First again/Ann/1/0, Third//0/1", "First again/Ann/1/0, Third//0/1", "last images" }),
            "What an earlier version changed in the list alone is told to the packs' folders at the next look, so a list that is made again has the last edit, its name and no removed pack (" + String.Join("; ", afterLook) + ")");
        check(withoutLook.Skip(1).SequenceEqual(new[] { "First/Ann/1/0, Second/Ben/1/1, Third//0/1", "last images", "said" }),
            "Without that look the images written last are the pack's, under the last name there is, and the message says that a removed pack can be back (" + String.Join("; ", withoutLook) + ")");
        // A save that was cut off: some of its images are there, and its description is empty.
        PackLibrary cutOff = ThreePacks(Path.Combine(state, "cut off"), art); ThemeEntry whole = cutOff.VisibleThemes(new ThemeEntry[0]).Single(pack => pack.Name == "Second"); Earlier(cutOff.Root, 1);
        string part2 = Path.Combine(cutOff.Root, whole.LibraryId, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(part2); File.WriteAllText(Path.Combine(part2, "bettericon-pack.json"), ""); File.Copy(Path.Combine(art, "photo.png"), Path.Combine(part2, "FilmCraft.png")); File.SetLastWriteTimeUtc(Path.Combine(part2, "FilmCraft.png"), DateTime.UtcNow);
        File.WriteAllText(Path.Combine(cutOff.Root, "library.json"), "{"); cutOff = new PackLibrary(cutOff.Root);
        check(cutOff.VisibleThemes(new ThemeEntry[0]).Single(pack => pack.Name == "Second").Id == whole.Id, "A list that is made again takes the pack as it was before a save that was cut off");
        // A pack removed here stays removed when the list is lost with its record, as long as something uses its images. A pack
        // whose images were written after that was in the list again.
        PackLibrary marked = ThreePacks(Path.Combine(state, "marked"), art); foreach (ThemeEntry pack in marked.VisibleThemes(new ThemeEntry[0]).Where(pack => pack.Name != "Third")) marked.Remove(pack);
        string again2 = Directory.GetFiles(marked.Root, "FilmCraft.png", SearchOption.AllDirectories).Single(); File.SetLastWriteTimeUtc(again2, DateTime.UtcNow.AddMinutes(1));
        File.WriteAllText(Path.Combine(marked.Root, "library.json"), "{"); marked = new PackLibrary(marked.Root);
        check(Names(marked).SequenceEqual(new[] { all[1], all[2] }), "A pack that was removed is not in a list that is made again, unless its images were written since (" + String.Join(", ", Names(marked)) + ")");

        // As 1.36.2 left it: no descriptions, the revisions of every edit, and then no list.
        PackLibrary old = ThreePacks(Path.Combine(state, "old packs"), art);
        ThemeEntry first = old.VisibleThemes(new ThemeEntry[0]).Single(pack => pack.Name == "First");
        ThemeEntry edited = old.Save("First", new Dictionary<string, string> { { "PhotoCraft", Path.Combine(art, "film.png") } }, first.LibraryId, "Ann");
        WithoutDescriptions(old);
        // The images' own times decide, as they survive a copy to another place. The folders' do not.
        File.SetLastWriteTimeUtc(first.Icons[0].Path, DateTime.UtcNow.AddDays(-3)); Directory.SetCreationTimeUtc(Path.GetDirectoryName(first.Icons[0].Path), DateTime.UtcNow.AddDays(1));
        File.Delete(Path.Combine(old.Root, "library.json"));
        old = new PackLibrary(old.Root);
        ThemeEntry[] found = old.VisibleThemes(new ThemeEntry[0]); string missing = old.TakeNews() ?? "";
        check(found.Length == 3 && found.Any(pack => pack.Id == edited.Id) && found.Select(pack => pack.Name).OrderBy(name => name).SequenceEqual(new[] { PackLibrary.LostName, PackLibrary.LostName + " (2)", PackLibrary.LostName + " (3)" }) &&
            missing.Contains("missing") && missing.Contains(PackLibrary.LostName) && DamagedFiles(old).Length == 0 && Names(new PackLibrary(old.Root)).Length == 3,
            "A list that is gone is made again too. A pack whose name is lost gets one, and its last revision is the one in use (" + missing + ")");
        PackLibrary none = new PackLibrary(Path.Combine(state, "no packs"));
        check(none.VisibleThemes(new ThemeEntry[0]).Length == 0 && none.TakeNews() == null && none.RemoveUnused(new string[0], new string[0]) == 0 && !Directory.Exists(none.Root), "A library that never was is new, not missing, and looking at it writes nothing");

        // A list another program has open is not damaged.
        PackLibrary held = ThreePacks(Path.Combine(state, "held list"), art);
        string heldFile = Path.Combine(held.Root, "library.json"); byte[] heldBytes = File.ReadAllBytes(heldFile);
        bool refused, kept2;
        using (new FileStream(heldFile, FileMode.Open, FileAccess.Read, FileShare.None)) { refused = Rejects(() => held.VisibleThemes(new ThemeEntry[0])) && Rejects(() => held.Remove(new ThemeEntry { Id = "Any/Pack" })); kept2 = held.TakeNews() == null; }
        System.Threading.Thread release = null; string[] afterwards;
        FileStream moment = new FileStream(heldFile, FileMode.Open, FileAccess.Read, FileShare.None);
        release = new System.Threading.Thread(() => { System.Threading.Thread.Sleep(400); moment.Dispose(); }); release.Start();
        try { afterwards = Names(held); } finally { release.Join(); }
        check(refused && kept2 && DamagedFiles(held).Length == 0 && File.ReadAllBytes(heldFile).SequenceEqual(heldBytes) && afterwards.SequenceEqual(all),
            "A list that another program has open is left alone, and read once it is free again");
    }
    // A personal pack with an image that is gone or damaged.
    static void LostImages(string state, Action<bool, string> check)
    {
        string art = Path.Combine(state, "lost art");
        PackLibrary library = new PackLibrary(Path.Combine(state, "lost images"));
        Func<string, string> picture = name => Picture(Path.Combine(art, name + ".png"), Color.FromArgb(name.GetHashCode() | unchecked((int)0xff000000)));
        var files = new[] { "PhotoCraft", "FilmCraft", "ArtCraftLauncher", "CraftAnything", "StencilCraft", ".pdf", ".docx" }.ToDictionary(key => key, key => picture(key.TrimStart('.')));
        files[PackLibrary.UnlistedKey("CraftAnything")] = picture("other");
        ThemeEntry pack = library.Save("Worn", files, null, "Ann"); ThemeEntry other = library.Save("Sound", new Dictionary<string, string> { { "PhotoCraft", files["PhotoCraft"] } }, null);
        Func<string, string> stored = app => pack.Icons.Single(icon => icon.Application == app).Path;
        File.Delete(stored("PhotoCraft")); CutShort(stored("ArtCraftLauncher")); File.WriteAllBytes(stored("CraftAnything"), new byte[0]); File.WriteAllText(stored("StencilCraft"), "no picture");
        CutShort(pack.FileIcons[".pdf"]); File.Delete(pack.UnlistedFileIcons["CraftAnything"]);
        ThemeEntry[] seen = library.VisibleThemes(new ThemeEntry[0]);
        ThemeEntry worn = seen.Single(theme => theme.Name == "Worn");
        string[] left = worn.LeftOut.Select(item => item.Item + "|" + item.Kind).OrderBy(item => item, StringComparer.Ordinal).ToArray();
        check(seen.Length == 2 && worn.IconCount == 1 && worn.Icons.Single().Application == "FilmCraft" && worn.FileIcons.Keys.SequenceEqual(new[] { ".docx" }) && worn.UnlistedFileIcons.Count == 0 && worn.OffersAppIcons && worn.OffersFileIcons &&
            left.SequenceEqual(new[] { ".pdf|File", "ArtCraft Launcher|App", "Craft Anything files|File", "Craft Anything|App", "PhotoCraft|App", "StencilCraft|App" }) && worn.LeftOut.All(item => item.Reason == PackLibrary.LostImage),
            "Images that are missing, empty, cut short or no pictures cost only their own items, which the pack names as lists name them (" + String.Join(", ", left) + ")");
        string zip = Path.Combine(state, "Worn.zip"), refusal = Refusal(() => library.Export(worn, zip));
        check(refusal == "Nothing was exported. Images of this pack are missing or can't be read. Edit the pack to choose them again: PhotoCraft, ArtCraft Launcher, Craft Anything, StencilCraft, .pdf, Craft Anything files." && !File.Exists(zip),
            "Export refuses a pack that lost images and names every one of them (" + refusal + ")");
        // A change to something else. What is lost stays in the pack, with what is left of its files, and goes on being named.
        Func<ThemeEntry, string[]> missing = theme => theme.LeftOut.Select(item => item.Item + "|" + item.Kind).OrderBy(item => item, StringComparer.Ordinal).ToArray();
        Func<string, ThemeEntry> listed = name => library.VisibleThemes(new ThemeEntry[0]).Single(theme => theme.Name == name);
        Func<ThemeEntry, Dictionary<string, string>> there = theme => theme.Icons.ToDictionary(icon => icon.Application, icon => icon.Path).Concat(theme.FileIcons).ToDictionary(item => item.Key, item => item.Value);
        Func<ThemeEntry, string> home = theme => Path.Combine(library.Root, theme.Id.Substring(5).Replace('/', '\\'));
        byte[] half = File.ReadAllBytes(pack.Icons.Single(icon => icon.Application == "ArtCraftLauncher").Path); Earlier(library.Root, 1);
        var changed = there(worn); changed["VectorCraft"] = files["PhotoCraft"];
        ThemeEntry renamed = library.Save("Worn again", changed, worn.LibraryId, "Ann", worn.Lost); library.RemoveUnused(new string[0], new string[0]);
        ThemeEntry after = listed("Worn again");
        check(after.Id == renamed.Id && missing(renamed).SequenceEqual(left) && missing(after).SequenceEqual(left) && after.Icons.Select(icon => icon.Application).OrderBy(app => app).SequenceEqual(new[] { "FilmCraft", "VectorCraft" }) && after.FileIcons.Keys.SequenceEqual(new[] { ".docx" }) &&
            File.ReadAllBytes(Path.Combine(home(after), "ArtCraftLauncher.png")).SequenceEqual(half) && File.Exists(Path.Combine(home(after), "FileTypes", "pdf.png")) && !File.Exists(Path.Combine(home(after), "PhotoCraft.png")) && Directory.Exists(home(worn)) &&
            Refusal(() => library.Export(after, zip)) != null, "Saving another change of a pack keeps the items whose images are lost and what is left of their files, and goes on naming them (" + String.Join(", ", missing(after)) + ")");
        // An image that went after the pack was listed costs its own item too, and not the change.
        File.Delete(after.Icons.Single(icon => icon.Application == "FilmCraft").Path);
        ThemeEntry late = library.Save("Worn again", there(after), after.LibraryId, "Ann", after.Lost);
        check(missing(late).SequenceEqual(left.Concat(new[] { "FilmCraft|App" }).OrderBy(item => item, StringComparer.Ordinal)) && late.Icons.Single().Application == "VectorCraft", "An image that is lost while its pack is being edited costs only its own item (" + String.Join(", ", missing(late)) + ")");
        // One of them gets an image as Choose icon... gives it, one is cleared, and the others stay.
        ThemeEntry photo = library.ReplaceAppIcon(late, "PhotoCraft", files["PhotoCraft"]);
        ThemeEntry fewer = library.Save("Worn again", there(photo), photo.LibraryId, "Ann", photo.Lost.Where(item => item != ".pdf"));
        check(!missing(photo).Contains("PhotoCraft|App") && missing(photo).Contains(".pdf|File") && photo.Icons.Any(icon => icon.Application == "PhotoCraft") && missing(photo).Except(missing(fewer)).SequenceEqual(new[] { ".pdf|File" }) && !File.Exists(Path.Combine(home(fewer), "FileTypes", "pdf.png")),
            "A lost item leaves the list once it has an image again or is cleared, and no other does (" + String.Join(", ", missing(fewer)) + ")");
        files.Remove(PackLibrary.UnlistedKey("CraftAnything"));
        ThemeEntry mended = library.Save("Worn", files, worn.LibraryId, "Ann", new string[0]);
        check(mended.LeftOut.Length == 0 && mended.IconCount == 5 && library.VisibleThemes(new ThemeEntry[0]).Single(theme => theme.Name == "Worn").Id == mended.Id, "Choosing the images again in the editor mends the pack");
        foreach (ThemeIcon icon in other.Icons) File.Delete(icon.Path);
        ThemeEntry bare = library.VisibleThemes(new ThemeEntry[0]).Single(theme => theme.Name == "Sound");
        check(bare.IconCount == 0 && bare.OffersAppIcons && !bare.OffersFileIcons && bare.LeftOut.Single().Item == "PhotoCraft", "A pack that lost every image stays listed, so it can be edited or removed");
        ThemeEntry called = library.Save("Sound again", new Dictionary<string, string>(), bare.LibraryId, "", bare.Lost); string nothing = Refusal(() => library.Save("Sound again", new Dictionary<string, string>(), bare.LibraryId, "", new string[0]));
        check(called.Name == "Sound again" && missing(called).SequenceEqual(new[] { "PhotoCraft|App" }) && nothing == "Choose artwork for at least one app or file type." && listed("Sound again").Id == called.Id, "It can be renamed as well, and is not saved once nothing is left in it (" + nothing + ")");

        // An image of the pack in use is cut short, and the revision before it has the same one whole.
        ThemeEntry before = library.Save("Twice", new Dictionary<string, string> { { "PhotoCraft", files["PhotoCraft"] }, { "FilmCraft", files["FilmCraft"] } }, null); Earlier(library.Root, 1);
        ThemeEntry now = library.Save("Twice", before.Icons.ToDictionary(icon => icon.Application, icon => icon.Path), before.LibraryId, "");
        CutShort(now.Icons.Single(icon => icon.Application == "PhotoCraft").Path); library.RemoveUnused(new string[0], new string[0]); string spare = before.Icons.Single(icon => icon.Application == "PhotoCraft").Path;
        bool held = File.Exists(spare) && File.ReadAllBytes(spare).SequenceEqual(File.ReadAllBytes(files["PhotoCraft"])); ThemeEntry lost = listed("Twice");
        ThemeEntry whole = library.Save("Twice", lost.Icons.ToDictionary(icon => icon.Application, icon => icon.Path).Concat(new[] { new KeyValuePair<string, string>("PhotoCraft", spare) }).ToDictionary(item => item.Key, item => item.Value), lost.LibraryId, "", lost.Lost);
        Earlier(library.Root, 1); File.SetLastWriteTimeUtc(whole.Icons[0].Path, DateTime.UtcNow); File.SetLastWriteTimeUtc(whole.Icons[1].Path, DateTime.UtcNow); library.RemoveUnused(new string[0], new string[0]);
        check(held && lost.LeftOut.Length == 1 && whole.LeftOut.Length == 0 && !File.Exists(spare) && whole.Icons.All(icon => File.Exists(icon.Path)), "The clean-up keeps an earlier copy of a pack while the pack has lost an image, and deletes it once nothing is lost");
        // Files that are whole but not what they are taken for, and one that a power cut left without its contents.
        string named = Path.Combine(art, "named.ico"), drawing = Path.Combine(art, "illustrator.svg"); File.Copy(files["PhotoCraft"], named, true);
        File.WriteAllText(drawing, "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<!DOCTYPE svg PUBLIC \"-//W3C//DTD SVG 1.1//EN\" \"http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd\" [\n<!ENTITY ns_extend \"http://ns.adobe.com/Extensibility/1.0/\">\n]>\n<svg xmlns:x=\"&ns_extend;\" xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 8 8\"><rect width=\"8\" height=\"8\"/></svg>");
        Func<string, string> said = file => Refusal(() => library.Save("Never", new Dictionary<string, string> { { "PhotoCraft", file } }, null)); int width, height;
        // A WebP header for 48 x 48 pixels, and nothing after it.
        string ended = Path.Combine(art, "ended.webp"); byte[] webp = new byte[400]; new byte[] { 82, 73, 70, 70, 0x88, 1, 0, 0, 87, 69, 66, 80, 86, 80, 56, 76, 0x7c, 1, 0, 0, 0x2f, 0x2f, 0xc0, 0x0b, 0 }.CopyTo(webp, 0); File.WriteAllBytes(ended, webp);
        string[] words = { said(named), said(drawing), WebpArtwork.HeaderProblem(new byte[64], 64, out width, out height), WebpArtwork.HeaderProblem(webp, webp.Length, out width, out height), WebpArtwork.Problem(ended, false) };
        check(words.SequenceEqual(new[] { "PhotoCraft: The file is named .ico but is not an icon file.", "PhotoCraft: This SVG has editing data BetterIcon can't read. Save it again as a plain SVG, without Illustrator's editing capabilities.", WebpArtwork.Damaged, null, WebpArtwork.Damaged }),
            "A PNG named .ico and an SVG with Illustrator's editing data are not called damaged, and a WebP full of zeros or with an end of zeros is (" + String.Join(" | ", words) + ")");
        // A whole WebP ends in some zeros when its last rows are empty: the published icons have up to 114 at this size.
        string quiet = Path.Combine(art, "quiet.webp"); Func<int, string> ending = zeros => {
            byte[] bytes = Enumerable.Repeat((byte)7, 4000).ToArray(); new byte[] { 82, 73, 70, 70, 0x98, 0x0f, 0, 0, 87, 69, 66, 80, 86, 80, 56, 76, 0x8c, 0x0f, 0, 0, 0x2f, 0xff, 0xc3, 0xff, 0 }.CopyTo(bytes, 0);
            Array.Clear(bytes, bytes.Length - zeros, zeros); File.WriteAllBytes(quiet, bytes); return WebpArtwork.Problem(quiet, false) ?? "whole";
        };
        string[] endings = new[] { 0, 64, 114, 576, 577, 2000 }.Select(ending).ToArray(); WebpArtwork.HeaderProblem(File.ReadAllBytes(quiet), 4000, out width, out height);
        check(width == 1024 && height == 1024 && endings.SequenceEqual(new[] { "whole", "whole", "whole", "whole", WebpArtwork.Damaged, WebpArtwork.Damaged }),
            "A WebP that ends in the zeros its empty last rows leave is not called damaged, and one with more of them than such rows can leave is (" + width + " x " + height + ": " + String.Join(" | ", endings) + ")");

        // A link where BetterIcon made a folder: what is behind it is somebody else's.
        ThemeEntry linked = library.Save("Linked", new Dictionary<string, string> { { "PhotoCraft", files["PhotoCraft"] }, { ".pdf", files[".pdf"] } }, null);
        string types = Path.GetDirectoryName(linked.FileIcons[".pdf"]), elsewhere = Path.Combine(state, "somebody else's"); Directory.Move(types, elsewhere);
        using (System.Diagnostics.Process link = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/d /c mklink /J \"" + types + "\" \"" + elsewhere + "\"") { UseShellExecute = false, CreateNoWindow = true })) link.WaitForExit();
        bool made = File.Exists(linked.FileIcons[".pdf"]);
        ThemeEntry through = library.VisibleThemes(new ThemeEntry[0]).Single(theme => theme.Name == "Linked");
        library.Remove(through); library.RemoveUnused(new string[0], new string[0]);
        check(made && through.IconCount == 1 && through.FileIcons.Count == 0 && through.LeftOut.Single().Item == ".pdf" && !File.Exists(through.Icons[0].Path) && File.Exists(Path.Combine(elsewhere, "pdf.png")),
            "An image behind a link is left out, and the clean-up deletes nothing there");
        Directory.Delete(types);
    }
    // Packs and ZIPs somebody else made.
    static void DamagedImports(string state, Action<bool, string> check)
    {
        PackLibrary library = new PackLibrary(Path.Combine(state, "import damage"));
        int number = 0;
        Func<Dictionary<string, byte[]>, string> zip = entries => {
            string path = Path.Combine(state, "Made elsewhere " + ++number + ".zip");
            using (ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create)) foreach (var entry in entries) using (Stream output = archive.CreateEntry(entry.Key).Open()) output.Write(entry.Value, 0, entry.Value.Length);
            return path;
        };
        byte[] good = File.ReadAllBytes(Picture(Path.Combine(state, "import art", "good.png"), Color.Teal)), cut = good.Take(good.Length / 2).ToArray();
        byte[] vector = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 8 8\"><rect width=\"8\" height=\"8\"/></svg>");
        // What tells a file that was cut short: every half of one, and no file that is merely made in another way.
        byte[] drawn; using (MemoryStream made = new MemoryStream()) { SystemIcons.Application.Save(made); drawn = made.ToArray(); }
        byte[] large = new byte[] { 0, 0, 1, 0, 1, 0, 0, 0, 0, 0, 1, 0, 32, 0, 0, 0, 0, 0, 22, 0, 0, 0 }.Concat(good).ToArray(), trailing = good.Concat(new byte[] { 1, 2, 3 }).ToArray();
        byte[] commented = vector.Concat(Encoding.UTF8.GetBytes("\n<!-- </g> made with a program -->\n<?end?>\n")).ToArray();
        Func<byte[], string, bool> isWhole = (bytes, type) => BetterIcon.Windows.ArtworkFile.Whole(new MemoryStream(bytes), type);
        check(isWhole(good, ".png") && isWhole(trailing, ".png") && isWhole(new byte[] { 255, 216, 255, 224, 0 }, ".png") && isWhole(drawn, ".ico") && isWhole(large, ".ico") && isWhole(vector, ".svg") && isWhole(commented, ".svg") &&
            isWhole(Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'/>"), ".svg") &&
            new[] { Tuple.Create(good, ".png"), Tuple.Create(drawn, ".ico"), Tuple.Create(large, ".ico"), Tuple.Create(vector, ".svg") }.All(file => new[] { 0, 4, file.Item1.Length / 2, file.Item1.Length - 130 }.Where(length => length >= 0).All(length => !isWhole(file.Item1.Take(length).ToArray(), file.Item2))) &&
            !isWhole(Encoding.UTF8.GetBytes("<svg><g><svg></svg><path d=''/>"), ".svg") && !isWhole(new byte[200], ".png") && !isWhole(new byte[200], ".svg") && !isWhole(new byte[200], ".ico"),
            "An image that was cut short is told from a whole one without drawing it, also an icon file with the wrong size in its directory, as .NET writes it");
        // A file that lacks only what comes after its picture, 20 bytes at most, is drawn in full, and is whole. One that Windows
        // itself draws otherwise is not.
        Func<Bitmap, string> colors = bitmap => { StringBuilder text = new StringBuilder(); for (int y = 0; y < bitmap.Height; y++) for (int x = 0; x < bitmap.Width; x++) text.Append(bitmap.GetPixel(x, y).ToArgb().ToString("X8")); return text.ToString(); };
        Func<byte[], string> asPng = bytes => { try { using (Image image = Image.FromStream(new MemoryStream(bytes), false, true)) using (Bitmap bitmap = new Bitmap(image)) return colors(bitmap); } catch (ArgumentException) { return null; } };
        System.Reflection.MethodInfo thumbnail = typeof(LauncherForm).GetMethod("TryThumbnail", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Func<byte[], string> asIcon = bytes => { string path = Path.Combine(state, "icon " + ++number + ".ico"); File.WriteAllBytes(path, bytes); using (Bitmap bitmap = (Bitmap)thumbnail.Invoke(null, new object[] { path, 48, 0 })) return bitmap == null ? null : colors(bitmap); };
        // named: how much shorter the picture is than the icon file's directory says.
        Func<int, bool, byte[]> icon48 = (off, named) => { byte[] picture = good.Take(good.Length - off).ToArray(); return new byte[] { 0, 0, 1, 0, 1, 0, 48, 48, 0, 0, 1, 0, 32, 0 }.Concat(BitConverter.GetBytes(named ? picture.Length : good.Length)).Concat(new byte[] { 22, 0, 0, 0 }).Concat(picture).ToArray(); };
        string inFull = asPng(good), iconInFull = asIcon(icon48(0, true)); List<string> otherwise = new List<string>(); int full = 0;
        Action<string, int, bool, bool> compare = (name, off, said2, drawnInFull) => { if (drawnInFull) full++; if (said2 ? !drawnInFull : drawnInFull && off <= 20) otherwise.Add(name + " without " + off + " bytes: " + said2); };
        foreach (int off in Enumerable.Range(0, 25).Concat(new[] { 40, 200, good.Length / 2 })) {
            byte[] shorter = good.Take(good.Length - off).ToArray(); compare("PNG", off, isWhole(shorter, ".png"), asPng(shorter) == inFull);
            foreach (bool named in new[] { true, false }) compare(named ? "PNG in an ICO" : "ICO", off, isWhole(icon48(off, named), ".ico"), asIcon(icon48(off, named)) == iconInFull);
        }
        check(inFull != null && iconInFull != null && full >= 43 && otherwise.Count == 0, "A PNG or ICO file without its last bytes is whole where Windows still draws all of its picture, and damaged where it does not (" + full + "; " + String.Join(", ", otherwise) + ")");
        List<string> refusedEnds = new List<string>();
        foreach (int off in new[] { 1, 4, 8, 12, 16 }) {
            byte[] shorter = good.Take(good.Length - off).ToArray(); PackLibrary ends = new PackLibrary(Path.Combine(state, "ends " + off));
            string failure = Refusal(() => { ThemeEntry stored = ends.Import(zip(new Dictionary<string, byte[]> { { "PhotoCraft.png", shorter } })); if (!File.ReadAllBytes(stored.Icons.Single().Path).SequenceEqual(shorter)) throw new Exception("not as it was"); });
            ThemeEntry kept3 = ends.VisibleThemes(new ThemeEntry[0]).SingleOrDefault();
            if (failure != null || kept3 == null || kept3.LeftOut.Length != 0 || kept3.IconCount != 1) refusedEnds.Add(off + ": " + (failure ?? "left out"));
        }
        check(refusedEnds.Count == 0, "A pack takes and shows a PNG whose last bytes are missing behind its picture (" + String.Join("; ", refusedEnds) + ")");
        // Whole ones are taken as they are, in the order of the formats.
        ThemeEntry taken = null;
        string refused = Refusal(() => taken = library.Import(zip(new Dictionary<string, byte[]> { { "PhotoCraft.png", good }, { "PhotoCraft.ico", drawn }, { "VectorCraft.ico", drawn }, { "VectorCraft.svg", vector }, { "FilmCraft.png", good }, { "FileTypes/pdf.ico", drawn } })));
        Func<string, byte[]> bytesOf = app => File.ReadAllBytes(taken.Icons.Single(icon => icon.Application == app).Path);
        check(refused == null && bytesOf("PhotoCraft").SequenceEqual(drawn) && bytesOf("VectorCraft").SequenceEqual(vector) && bytesOf("FilmCraft").SequenceEqual(good) && File.ReadAllBytes(taken.FileIcons[".pdf"]).SequenceEqual(drawn),
            "Whole SVG, ICO and PNG files are imported as they are, SVG before ICO before PNG (" + refused + ")");
        // The next format of the item takes the place of a file that can't be drawn, whatever its format.
        List<string> chosen = new List<string>();
        foreach (var pair in new[] { new { Better = ".svg", Bytes = vector.Take(60).ToArray() }, new { Better = ".svg", Bytes = new byte[0] }, new { Better = ".ico", Bytes = Encoding.ASCII.GetBytes("not an icon") }, new { Better = ".ico", Bytes = new byte[] { 0, 0, 1, 0, 1, 0, 16, 16, 0, 0, 1, 0, 32, 0, 0, 9, 0, 0, 22, 0, 0, 0 } } }) {
            ThemeEntry made = null; string failure = Refusal(() => made = library.Import(zip(new Dictionary<string, byte[]> { { "PhotoCraft" + pair.Better, pair.Bytes }, { "PhotoCraft.png", good } })));
            if (made == null || Path.GetExtension(made.Icons.Single().Path) != ".png" || !File.ReadAllBytes(made.Icons.Single().Path).SequenceEqual(good)) chosen.Add(pair.Better + ": " + failure);
        }
        check(chosen.Count == 0, "A file that can't be drawn gives way to the item's next format (" + String.Join("; ", chosen) + ")");
        var causes = new Dictionary<string, byte[]> { { "ArtCraft Launcher.png", cut }, { "ArtCraft Launcher.svg", vector.Take(60).ToArray() }, { "FileTypes/Craft Anything-files.ico", Encoding.ASCII.GetBytes("not an icon") }, { "FileTypes/pdf.png", Encoding.ASCII.GetBytes("no picture") } };
        string[] said = causes.Select(entry => Refusal(() => library.Import(zip(new Dictionary<string, byte[]> { { entry.Key, entry.Value }, { "FilmCraft.png", good } })))).ToArray();
        check(said.SequenceEqual(new[] { "ArtCraft Launcher: The PNG file is damaged or incomplete.", "ArtCraft Launcher: The SVG file is damaged or incomplete.", "Craft Anything files: The ICO file is damaged or incomplete.", ".pdf: The selected file is not a PNG image." }),
            "An import whose item has nothing that can be drawn names the item and the cause in plain words (" + String.Join(" | ", said) + ")");
        string broken = Path.Combine(state, "broken.png"); File.WriteAllBytes(broken, cut);
        string several = Refusal(() => library.Save("Several", new Dictionary<string, string> { { "FilmCraft", Path.Combine(state, "import art", "good.png") }, { "ArtCraftLauncher", broken } }, null));
        check(several == "ArtCraft Launcher: The PNG file is damaged or incomplete.", "A pack with several icons says which one can't be used (" + several + ")");

        // The description, each value of the wrong type. Nothing of such a pack is kept.
        byte[] before = File.ReadAllBytes(Path.Combine(library.Root, "library.json")); int folders = Directory.GetDirectories(library.Root).Length;
        string[] texts = new[] { "[]", "{", "5", "{\"Format\":\"BetterIcon.IconPack\",\"Version\":1,\"Name\":[\"a\"]}", "{\"Format\":\"BetterIcon.IconPack\",\"Version\":1,\"Name\":7,\"Author\":\"b\"}", "{\"Format\":\"BetterIcon.IconPack\",\"Version\":1,\"Name\":\"a\",\"Author\":{\"b\":1}}" };
        string[] refusals = texts.Select(text => Refusal(() => library.Import(zip(new Dictionary<string, byte[]> { { "FilmCraft.png", good }, { "bettericon-pack.json", Encoding.UTF8.GetBytes(text) } })))).ToArray();
        string unknown = Refusal(() => library.Import(zip(new Dictionary<string, byte[]> { { "FilmCraft.png", good }, { "bettericon-pack.json", Encoding.UTF8.GetBytes("{\"Format\":\"Other\",\"Version\":[1],\"Name\":\"a\"}") } })));
        string plain = Path.Combine(state, "Plain text.zip"), cutZip = Path.Combine(state, "Cut short.zip"), whole = zip(new Dictionary<string, byte[]> { { "FilmCraft.png", good } });
        File.WriteAllText(plain, "This is no ZIP."); File.WriteAllBytes(cutZip, File.ReadAllBytes(whole).Take(120).ToArray());
        // One entry: its record in the ZIP's list names the length of the name, then of an extra field, and where the entry is.
        Func<string, Action<byte[], int>, string> altered = (name, change) => {
            byte[] made = File.ReadAllBytes(zip(new Dictionary<string, byte[]> { { "FilmCraft_x.png", good } }));
            change(made, BitConverter.ToInt32(made, made.Length - 6)); string path = Path.Combine(state, name); File.WriteAllBytes(path, made); return path;
        };
        string[] zips = { Refusal(() => library.Import(plain)), Refusal(() => library.Import(cutZip)), Refusal(() => library.Import(altered("Long field.zip", (bytes, record) => bytes[record + 31] = 127))),
            Refusal(() => library.Import(altered("Beyond the end.zip", (bytes, record) => BitConverter.GetBytes(bytes.Length - 2).CopyTo(bytes, record + 42)))) };
        string[] odd = { Refusal(() => library.Import(altered("Quote.zip", (bytes, record) => bytes[record + 46 + 9] = (byte)'"'))), Refusal(() => library.Import(altered("Colon.zip", (bytes, record) => bytes[record + 46 + 9] = (byte)':'))) };
        check(refusals.All(text => text == "The pack's description, bettericon-pack.json, is damaged. Get a new copy of the pack.") && unknown == "Unrecognized icon pack description." &&
            zips.All(text => text == "The ZIP can't be read. It is damaged, has a password, is packed in a way BetterIcon can't read, or is not a ZIP file. Get a new copy, or make it again as a normal ZIP without a password.") && odd.All(text => text == "The ZIP contains an unsafe path or link.") && File.ReadAllBytes(Path.Combine(library.Root, "library.json")).SequenceEqual(before) && Directory.GetDirectories(library.Root).Length == folders,
            "A description with values of the wrong type, a file that is no ZIP and one with a name Windows can't have get a readable refusal, and nothing is kept (" + String.Join(" | ", refusals.Concat(new[] { unknown }).Concat(zips).Concat(odd).Distinct()) + ")");

        // File types cleared in a pack that has an app's artwork for all of its files.
        ThemeEntry shared = library.Import(zip(new Dictionary<string, byte[]> { { "FileTypes/PhotoCraft-files.png", good } }));
        string[] formats = ProjectFormat.All.Where(format => format.Application == "PhotoCraft" && format.Fallback == null).Select(format => format.Key).ToArray();
        var kept = shared.FileIcons.Where(icon => icon.Key != ".pcraft" && icon.Key != ".psd").ToDictionary(icon => icon.Key, icon => icon.Value); kept[PackLibrary.UnlistedKey("PhotoCraft")] = shared.UnlistedFileIcons["PhotoCraft"];
        ThemeEntry cleared = library.Save("Cleared", kept, shared.LibraryId, "Ann");
        string exported = Path.Combine(state, "Cleared.zip"), unpacked = Path.Combine(state, "Cleared folder"); library.Export(cleared, exported); ZipFile.ExtractToDirectory(exported, unpacked);
        var description = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(unpacked, "bettericon-pack.json")));
        ThemeEntry again = new PackLibrary(Path.Combine(state, "cleared zip")).Import(exported), folder = new PackLibrary(Path.Combine(state, "cleared folder packs")).Import(unpacked);
        string[] expected = formats.Where(key => key != ".pcraft" && key != ".psd").OrderBy(key => key).ToArray();
        check(formats.Length > 2 && shared.FileIcons.Count == formats.Length && ((object[])description["ClearedFileTypes"]).Cast<string>().OrderBy(key => key).SequenceEqual(new[] { ".pcraft", ".psd" }) && Object.Equals(description["Version"], 1) && description.Count == 5 &&
            new[] { again, folder }.All(pack => pack.FileIcons.Keys.OrderBy(key => key).SequenceEqual(expected) && pack.UnlistedFileIcons.ContainsKey("PhotoCraft")),
            "A pack's ZIP remembers the file types that were cleared, and neither it nor its folder brings their artwork back");
        Func<string, int> filled = text => {
            string path = zip(new Dictionary<string, byte[]> { { "FileTypes/PhotoCraft-files.png", good }, { "bettericon-pack.json", Encoding.UTF8.GetBytes("{\"Format\":\"BetterIcon.IconPack\",\"Version\":1,\"Name\":\"Filled " + number + "\",\"ClearedFileTypes\":" + text + "}") } });
            return library.Import(path).FileIcons.Count;
        };
        check(filled("\".pcraft\"") == formats.Length && filled("[\".pcraft\",5]") == formats.Length && filled("null") == formats.Length && filled("{}") == formats.Length && filled("[\".pcraft\",\".nothing\",\"pcraft\"]") == formats.Length - 1,
            "Cleared file types that are no list of texts are ignored as a whole, and entries that are no file types one by one");
    }
    // The clean-up after a removal, an edit and a start, which is also the first one after an upgrade.
    // Looking at a picture takes the longest part of an import, so some are looked at beside each other: never more than four, since a
    // large one takes 64 MB. Each app has an ICO that is damaged. Whoever finds that waits a moment for a fifth one.
    static void Together(string state, Action<bool, string> check)
    {
        string folder = Path.Combine(state, "Together"); Directory.CreateDirectory(folder); string[] apps = PackLibrary.Applications.Where(app => !ArtCraftApps.IsCustom(app)).Take(12).ToArray();
        foreach (string app in apps) { File.WriteAllText(Path.Combine(folder, app + ".ico"), "damaged"); using (Bitmap image = new Bitmap(16, 16)) image.Save(Path.Combine(folder, app + ".png"), ImageFormat.Png); }
        object gate = new object(); int inside = 0, most = 0, found = 0; bool fifth = false;
        EventHandler<System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs> seen = (sender, e) => {
            if (!(e.Exception is IOException) || e.Exception.Message != BetterIcon.Windows.ArtworkFile.Damaged(".ico")) return;
            lock (gate) {
                found++; most = Math.Max(most, ++inside); fifth |= inside > 4; System.Threading.Monitor.PulseAll(gate);
                for (DateTime until = DateTime.UtcNow.AddMilliseconds(400); !fifth && DateTime.UtcNow < until; ) System.Threading.Monitor.Wait(gate, 50);
                inside--;
            }
        };
        ThemeEntry pack; AppDomain.CurrentDomain.FirstChanceException += seen;
        try { pack = new PackLibrary(Path.Combine(state, "together")).Import(folder); } finally { AppDomain.CurrentDomain.FirstChanceException -= seen; }
        check(found == apps.Length && most == 4 && pack.Icons.Length == apps.Length && pack.Icons.All(icon => icon.Path.EndsWith(".png", StringComparison.Ordinal)), "An import looks at four pictures at a time (" + most + "), and takes each app's next format where the first is damaged (" + found + " of " + apps.Length + ", " + pack.Icons.Length + " icons)");
    }
    static void UnusedArtwork(string state, Action<bool, string> check)
    {
        string art = Path.Combine(state, "unused art");
        PackLibrary library = ThreePacks(Path.Combine(state, "unused packs"), art);
        Func<ThemeEntry[]> packs = () => library.VisibleThemes(new ThemeEntry[0]);
        Func<ThemeEntry, string> folder = pack => Path.Combine(library.Root, pack.Id.Substring(5).Replace('/', '\\'));
        string[] none = new string[0];
        ThemeEntry first = packs().Single(pack => pack.Name == "First"), second = packs().Single(pack => pack.Name == "Second"), third = packs().Single(pack => pack.Name == "Third");
        Earlier(library.Root, 1);
        ThemeEntry edited = library.Save("First", new Dictionary<string, string> { { "PhotoCraft", Path.Combine(art, "film.png") } }, first.LibraryId);
        library.Remove(second); library.Remove(third);
        // BetterIcon's own folders and images go by the exact form of their names. Anything else is somebody else's.
        string notes = Path.Combine(folder(second), "notes.txt"), stranger = Path.Combine(library.Root, "My folder", "PhotoCraft.png"), lookalike = Path.Combine(folder(second), "FileTypes", "PDF copy.png");
        Directory.CreateDirectory(Path.GetDirectoryName(stranger)); File.WriteAllText(notes, "mine"); File.WriteAllText(stranger, "mine"); File.WriteAllText(lookalike, "mine");
        string film = second.Icons.Single().Path, pdf = second.FileIcons[".pdf"];
        library.RemoveUnused(new[] { film.ToUpperInvariant() }, new[] { third.Id.Substring(5) });
        check(Directory.Exists(folder(edited)) && File.Exists(edited.Icons[0].Path) && !Directory.Exists(folder(first)) && File.Exists(film) && !File.Exists(pdf) && Directory.Exists(folder(third)) && File.Exists(third.FileIcons[".pcraft"]) &&
            File.Exists(notes) && File.Exists(stranger) && File.Exists(lookalike) && packs().Single().Id == edited.Id,
            "The artwork of an earlier revision and of a removed pack is deleted, except what something still refers to and whatever BetterIcon did not make");
        File.Delete(notes); File.Delete(lookalike);
        library.RemoveUnused(none, none);
        check(!Directory.Exists(Path.Combine(library.Root, second.LibraryId)) && !Directory.Exists(Path.Combine(library.Root, third.LibraryId)) && Directory.GetDirectories(Path.Combine(library.Root, edited.LibraryId)).Length == 1 && File.Exists(stranger),
            "What nothing refers to any more goes with the next clean-up, with the folders that are empty then");

        // What the list does not name can be all that is left of a pack. Such packs, with a description and without: the ones
        // lost with a list that was damaged under 1.36.2, after which one new pack was made, and beside an older list that was
        // put back, the packs made since and the later edits.
        List<string> gonePacks = new List<string>();
        foreach (bool described in new[] { true, false }) {
            PackLibrary lost = ThreePacks(Path.Combine(state, "lost with the list " + described), art), only = new PackLibrary(Path.Combine(state, "one new pack " + described));
            Earlier(lost.Root, 1); only.Save("New", new Dictionary<string, string> { { "PhotoCraft", Path.Combine(art, "photo.png") } }, null);
            foreach (string pack in Directory.GetDirectories(lost.Root)) Directory.Move(pack, Path.Combine(only.Root, Path.GetFileName(pack)));
            if (!described) WithoutDescriptions(only);
            only = new PackLibrary(only.Root); string[] before = Images(only.Root); int deleted = only.RemoveUnused(none, none);
            if (before.Length != 5 || deleted != 0 || !Images(only.Root).SequenceEqual(before) || !Names(only).SequenceEqual(new[] { "New//1/0" })) gonePacks.Add("lost" + (described ? "" : ", without descriptions") + ": " + Images(only.Root).Length + " of " + before.Length);

            PackLibrary put = ThreePacks(Path.Combine(state, "older list " + described), art); string older = File.ReadAllText(Path.Combine(put.Root, "library.json")); Earlier(put.Root, 1);
            ThemeEntry listed = put.VisibleThemes(new ThemeEntry[0]).Single(pack => pack.Name == "First"), later = put.Save("First", new Dictionary<string, string> { { "PhotoCraft", Path.Combine(art, "film.png") } }, listed.LibraryId);
            ThemeEntry since = put.Save("Since", new Dictionary<string, string> { { "PhotoCraft", Path.Combine(art, "photo.png") } }, null);
            if (!described) WithoutDescriptions(put);
            File.WriteAllText(Path.Combine(put.Root, "library.json"), older); put = new PackLibrary(put.Root); before = Images(put.Root); deleted = put.RemoveUnused(none, none);
            if (before.Length != 6 || deleted != 0 || !new[] { listed, later, since }.All(pack => File.Exists(pack.Icons[0].Path)) || !Names(put).SequenceEqual(new[] { "First/Ann/1/0", "Second/Ben/1/1", "Third//0/1" })) gonePacks.Add("older list" + (described ? "" : ", without descriptions") + ": " + Images(put.Root).Length + " of " + before.Length);
        }
        check(gonePacks.Count == 0, "The clean-up keeps the images of packs the list does not name, and those written after the ones in use, as beside an older list that was put back (" + String.Join("; ", gonePacks) + ")");
        // What an edit and a removal under 1.36.2 left behind goes, although the folders still say what they said before.
        PackLibrary earlier136 = ThreePacks(Path.Combine(state, "left by 1.36.2"), art); ThemeEntry before136 = earlier136.VisibleThemes(new ThemeEntry[0]).Single(pack => pack.Name == "First"); Earlier(earlier136.Root, 1);
        UnderAnEarlierVersion(earlier136, "First", "First again", Path.Combine(art, "film.png"), "Second"); earlier136 = new PackLibrary(earlier136.Root);
        int gone136 = earlier136.RemoveUnused(none, none);
        check(gone136 == 3 && Images(earlier136.Root).Length == 2 && !File.Exists(before136.Icons[0].Path) && Directory.GetDirectories(earlier136.Root).Length == 2 && Names(earlier136).SequenceEqual(new[] { "First again/Ann/1/0", "Third//0/1" }),
            "What an edit or a removal under an earlier version left behind goes with the first clean-up (" + gone136 + " images)");
        // With no image left in the revision in use, the one before it can be all there is.
        PackLibrary bare = ThreePacks(Path.Combine(state, "only the earlier one"), art); ThemeEntry one = bare.VisibleThemes(new ThemeEntry[0]).Single(pack => pack.Name == "First"); Earlier(bare.Root, 1);
        File.Delete(bare.Save("First", new Dictionary<string, string> { { "PhotoCraft", Path.Combine(art, "film.png") } }, one.LibraryId).Icons[0].Path);
        check(bare.RemoveUnused(none, none) == 0 && File.Exists(one.Icons[0].Path), "The images before the ones in use stay while those are all missing");

        // Whatever leaves a doubt about what is in use keeps everything.
        Func<string, Action<PackLibrary, ThemeEntry>, bool> keeps = (name, trouble) => {
            PackLibrary other = ThreePacks(Path.Combine(state, "unused " + name), art);
            ThemeEntry gone = other.VisibleThemes(new ThemeEntry[0]).Single(pack => pack.Name == "First"); other.Remove(gone);
            trouble(other, gone);
            try { other.RemoveUnused(none, none); } catch (IOException) { }
            return File.Exists(gone.Icons[0].Path);
        };
        Func<PackLibrary, string> list = other => Path.Combine(other.Root, "library.json");
        bool record = keeps("record", (other, gone) => File.WriteAllText(list(other), File.ReadAllText(list(other)).Replace("\"Name\":\"Second\"", "\"Name\":\"\"")));
        bool damaged = keeps("damaged", (other, gone) => File.WriteAllText(list(other), "{"));
        bool remade = keeps("remade", (other, gone) => { File.Delete(list(other)); other.VisibleThemes(new ThemeEntry[0]); });
        // A damaged list that BetterIcon kept, and any other file there, which can be a list somebody moved aside or copied.
        bool beside = new[] { "library.damaged-2026-01-01.json", "library.json.old", "library - Copy.json", "old packs.txt" }.All(name => keeps("beside " + name, (other, gone) => File.WriteAllText(Path.Combine(other.Root, name), "{")));
        // What is left of a save that was cut off names nothing the list does not.
        string[] leftovers = { "library.json." + Guid.NewGuid().ToString("N") + ".tmp", ".library-" + Guid.NewGuid().ToString("N") + ".tmp", "library.json~RF1a2b3c.TMP" };
        bool rest = !leftovers.Any(name => keeps("beside " + name, (other, gone) => File.WriteAllText(Path.Combine(other.Root, name), "{")));
        bool held = keeps("held", (other, gone) => { FileStream open = new FileStream(list(other), FileMode.Open, FileAccess.Read, FileShare.None); new System.Threading.Thread(() => { System.Threading.Thread.Sleep(3000); open.Dispose(); }).Start(); });
        check(record && damaged && remade && beside && held && rest && !keeps("nothing", (other, gone) => { }),
            "Nothing is deleted while the list has a record that can't be used, can't be read, was made again or has another file beside it, except the rest of a save (" + String.Join(", ", new[] { record, damaged, remade, beside, held, rest }) + ")");
        // The clean-up runs beside the user's work: a pack that is saved meanwhile waits for it.
        PackLibrary busy = ThreePacks(Path.Combine(state, "unused meanwhile"), art);
        FileStream held2 = new FileStream(Path.Combine(busy.Root, "library.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        System.Threading.Thread ends = new System.Threading.Thread(() => { System.Threading.Thread.Sleep(600); held2.Dispose(); }); ends.Start();
        string saving = Refusal(() => busy.Save("Meanwhile", new Dictionary<string, string> { { "PhotoCraft", Path.Combine(art, "photo.png") } }, null)); ends.Join();
        check(saving == null && Names(busy).Contains("Meanwhile//1/0"), "A pack saved while the clean-up holds the library waits for it (" + saving + ")");
        // A look at a damaged list waits as well. Whoever held the library may have put the list right by then.
        PackLibrary mended = ThreePacks(Path.Combine(state, "mended meanwhile"), art); string mendedList = Path.Combine(mended.Root, "library.json"), right = File.ReadAllText(mendedList); File.WriteAllText(mendedList, "{");
        FileStream held3 = new FileStream(Path.Combine(mended.Root, "library.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        System.Threading.Thread mends = new System.Threading.Thread(() => { System.Threading.Thread.Sleep(600); File.WriteAllText(mendedList, right); held3.Dispose(); }); mends.Start();
        string[] afterwards = Names(mended); mends.Join();
        check(afterwards.Length == 3 && File.ReadAllText(mendedList) == right && mended.TakeNews() == null && Directory.GetFiles(mended.Root, "library.damaged-*").Length == 0, "A look at a damaged list does not write over what a change under way made of it");
        // A pack 1.36.2 stored gets its description, so its name survives the list from then on.
        PackLibrary earlier = ThreePacks(Path.Combine(state, "undescribed"), art);
        WithoutDescriptions(earlier);
        earlier.RemoveUnused(none, none); File.WriteAllText(list(earlier), "");
        check(Names(new PackLibrary(earlier.Root)).SequenceEqual(new[] { "First/Ann/1/0", "Second/Ben/1/1", "Third//0/1" }), "The clean-up describes the packs an earlier version stored, so they keep their names when the list is lost");
    }
    // BetterIcon 1.31.0's library records. That version reads them strictly: an app it does not know in Icons or
    // UnlistedFileIcons, or a pack with neither app icons nor file icons, makes the whole library unreadable to it.
    sealed class OldPack
    {
        public string Id { get; set; }
        public string Revision { get; set; }
        public string Name { get; set; }
        public Dictionary<string, string> Icons { get; set; }
        public Dictionary<string, string> FileIcons { get; set; }
        public Dictionary<string, string> UnlistedFileIcons { get; set; }
    }
    sealed class OldLibrary
    {
        public int Schema { get; set; }
        public List<OldPack> Packs { get; set; }
        public List<OldPack> FileOnlyPacks { get; set; }
        public List<string> HiddenBundled { get; set; }
    }
    // StencilCraft and FontCraft are apps, and so is a further app that ArtCraft Launcher's catalog names. A personal pack
    // keeps the art of apps 1.31.0 does not know where that version does not look, so that version still reads the library.
    static void ArtCraftAppChecks(string root, string source, string state, string png, Catalog catalog, Action<bool, string> check)
    {
        try {
            check(PackLibrary.Applications.Length == 24 && PackLibrary.Applications.Contains("StencilCraft") && PackLibrary.Applications.Contains("FontCraft") && ArtCraftApps.Further.Length == 0
                && AppNames.Match("fontcraft Beta") == "FontCraft" && AppNames.Match("StencilCraft") == "StencilCraft" && AppNames.Match("ArtCraft_Launcher") == "ArtCraftLauncher"
                && PackLibrary.UnlistedFileArtName("StencilCraft-files", "StencilCraft") && !PackLibrary.UnlistedFileArtName("StencilCraft-files-v2", "StencilCraft")
                && ArtCraftApps.DefaultCatalog() == Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ArtCraft Launcher", "launcher-catalog.json"),
                "StencilCraft and FontCraft are apps without ArtCraft Launcher, whose catalog is looked for in the account's local app data");
            ThemeEntry[] stencil = catalog.Themes.Where(t => t.Pack == "Craft-Icons-Zach" && t.Icons.Any(icon => icon.Application == "StencilCraft")).ToArray();
            check(stencil.Count(t => !t.Expanded) == 13 && stencil.Count(t => t.Expanded) == 13 && catalog.Themes.Count(t => t.AppFileIcons != null && t.AppFileIcons.ContainsKey("StencilCraft")) == 2,
                "Thirteen OmegaDarling packs and their expanded packs give StencilCraft its icon, and two give it file type art");
            string toml = "[launcher]\nid = \"artcraft-launcher\"\nname = \"ArtCraft Launcher\"\n"
                + "[[apps]]\nid = \"photocraft\"\nname = \"PhotoCraft\"\n[apps.releases.stable]\nname = \"Not an app\"\n"
                + "[[apps]]\nid = \"paperinkcraft\"\nname = \"Paper Ink Craft\" # a further app\n[apps.details]\nname = \"Details\"\n"
                + "[[apps]]\nid = \"notes\"\nname = \"Notes\"\n[[apps]]\nid = \"escaped\"\nname = \"Odd\\\\Craft\"\n";
            string folder = Path.Combine(state, "ArtCraft Launcher"); Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "launcher-catalog.json");
            File.WriteAllText(file, new JavaScriptSerializer().Serialize(new Dictionary<string, object> { { "catalog", toml }, { "signature", "-" } }), new UTF8Encoding(false));
            List<string> names = ArtCraftApps.CatalogNames(file);
            bool changed = ArtCraftApps.Use(names), again = ArtCraftApps.Use(names);
            check(names.SequenceEqual(new[] { "PhotoCraft", "Paper Ink Craft", "Notes" }) && changed && !again && ArtCraftApps.Further.SequenceEqual(new[] { "Paper Ink Craft" })
                && PackLibrary.Applications.Last() == "PaperInkCraft" && AppNames.Display("PaperInkCraft") == "Paper Ink Craft" && AppNames.Match("paper_ink-craft Dark") == "PaperInkCraft"
                && PackLibrary.UnlistedFileArtName("Paper Ink Craft_files", "PaperInkCraft") && AppNames.Match("Uninstall Paper Ink Craft") == null
                && Environment.GetEnvironmentVariable(ArtCraftApps.Variable) == "Paper Ink Craft",
                "A further app in ArtCraft Launcher's catalog is an app, named as the catalog names it; names " + String.Join(", ", names));
            ArtCraftApps.Use(new[] { "ArtCraft", "Notes", "photocraft", "Stencil Craft", "Uninstall Craft", new string('A', 40) + "Craft", "Ink  Craft", "Ink Craft " });
            check(ArtCraftApps.Further.SequenceEqual(new[] { "ArtCraft" }) && AppNames.Match("ArtCraft Launcher") == "ArtCraftLauncher" && AppNames.Match("ArtCraft Beta") == "ArtCraft",
                "A name of the wrong form, without Craft or already an app is left out, and the longer of two matching names wins");
            ArtCraftApps.Use(Enumerable.Range(0, ArtCraftApps.MoreApps + 10).Select(n => "Craft" + n));
            check(ArtCraftApps.Further.Length == ArtCraftApps.MoreApps, "No more than " + ArtCraftApps.MoreApps + " further apps are taken");
            string large = Path.Combine(folder, "large.json");
            using (FileStream stream = File.Create(large)) stream.SetLength(8L * 1024 * 1024 + 1);
            string damaged = Path.Combine(folder, "damaged.json"); File.WriteAllText(damaged, "{\"catalog\": ");
            // A symbolic link needs Developer Mode or the right to make one. Without them that case is left out.
            string linked = Path.Combine(folder, "linked.json");
            using (System.Diagnostics.Process link = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/d /c mklink \"" + linked + "\" \"" + file + "\" >nul 2>nul") { UseShellExecute = false, CreateNoWindow = true }))
                link.WaitForExit();
            bool isLink = File.Exists(linked) && (File.GetAttributes(linked) & FileAttributes.ReparsePoint) != 0;
            if (!isLink) Console.WriteLine("  This account cannot make a symbolic link, so the catalog checks leave that case out.");
            check(ArtCraftApps.CatalogNames(large).Count == 0 && ArtCraftApps.CatalogNames(damaged).Count == 0 && ArtCraftApps.CatalogNames(Path.Combine(folder, "missing.json")).Count == 0
                && ArtCraftApps.CatalogNames(folder).Count == 0 && ArtCraftApps.CatalogNames(null).Count == 0 && (!isLink || ArtCraftApps.CatalogNames(linked).Count == 0),
                "A catalog that is too large, damaged, missing, a folder or a link gives no apps");
            ArtCraftApps.Use(names);
            string appState = Path.Combine(state, "artcraft-apps");
            PackLibrary library = new PackLibrary(Path.Combine(appState, "packs"));
            ThemeEntry both = library.Save("Stencil mix", new Dictionary<string, string> { { "PhotoCraft", png }, { "StencilCraft", png }, { PackLibrary.UnlistedKey("PhotoCraft"), png }, { PackLibrary.UnlistedKey("StencilCraft"), png } }, null);
            ThemeEntry paper = library.Save("Paper only", new Dictionary<string, string> { { "PaperInkCraft", png } }, null);
            string text = File.ReadAllText(Path.Combine(library.Root, "library.json"), Encoding.UTF8);
            OldLibrary old = new JavaScriptSerializer().Deserialize<OldLibrary>(text);
            bool oldReads = old.Schema == 1 && old.Packs != null && old.FileOnlyPacks != null && old.HiddenBundled != null
                && old.Packs.Concat(old.FileOnlyPacks).All(p => p.Icons != null && (p.Icons.Count > 0 || (p.FileIcons != null && p.FileIcons.Count > 0))
                    && p.Icons.Keys.All(key => ArtCraftApps.Legacy.Contains(key)) && (p.UnlistedFileIcons == null || p.UnlistedFileIcons.Keys.All(key => ArtCraftApps.Legacy.Contains(key))));
            check(oldReads && old.Packs.Count == 1 && old.Packs[0].Name == "Stencil mix" && old.Packs[0].Icons.Keys.SequenceEqual(new[] { "PhotoCraft" }) && old.FileOnlyPacks.Count == 0
                && both.Icons.Select(icon => icon.Application).OrderBy(a => a, StringComparer.Ordinal).SequenceEqual(new[] { "PhotoCraft", "StencilCraft" })
                && ProjectFormat.Artwork(both).Unlisted.Keys.OrderBy(a => a, StringComparer.Ordinal).SequenceEqual(new[] { "PhotoCraft", "StencilCraft" })
                && paper.Icons.Single().Application == "PaperInkCraft" && text.Contains("\"MorePacks\":[{"),
                "A personal pack keeps the art of apps BetterIcon 1.31.0 does not know where that version does not look, so it still reads the library");
            // The tray tells its worker the further apps, and the worker finds their shortcuts and gives them their icons.
            string links = Path.Combine(appState, "links"); Directory.CreateDirectory(links);
            File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(links, "Paper Ink Craft.lnk"));
            File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(links, "StencilCraft.lnk"));
            WorkerClient worker = new WorkerClient(source, new FixtureConfig { ShortcutDirectory = new[] { links }, StateDirectory = appState });
            WorkerReply found = worker.Run(new WorkerRequest { Action = "Catalog" }, false).GetAwaiter().GetResult();
            WorkerReply planned = worker.Run(new WorkerRequest { Action = "Preview", Scope = "CurrentUser", Theme = paper.Id }, false).GetAwaiter().GetResult();
            string[] apps = found.Catalog == null ? new string[0] : found.Catalog.Apps.Select(app => app.Application).OrderBy(a => a, StringComparer.Ordinal).ToArray();
            check(apps.SequenceEqual(new[] { "PaperInkCraft", "StencilCraft" }) && planned.Plan != null
                && planned.Plan.Count(item => item.Application == "PaperInkCraft" && item.Status == "Ready" && item.Icon == paper.Icons[0].Path) == 1,
                "The worker finds the shortcuts of StencilCraft and of a further app the tray tells it of, and plans a pack's icon for it; apps " + String.Join(", ", apps));
            ArtCraftApps.Use(new string[0]);
            WorkerReply unknown = worker.Run(new WorkerRequest { Action = "Catalog" }, false).GetAwaiter().GetResult();
            ThemeEntry[] reopened = new PackLibrary(library.Root).VisibleThemes(new ThemeEntry[0]);
            check(unknown.Catalog != null && unknown.Catalog.Apps.Select(app => app.Application).SequenceEqual(new[] { "StencilCraft" })
                && reopened.Length == 2 && reopened.Single(t => t.Name == "Stencil mix").Icons.Length == 2 && reopened.Single(t => t.Name == "Paper only").Icons.Length == 0
                && String.IsNullOrEmpty(Environment.GetEnvironmentVariable(ArtCraftApps.Variable)),
                "When the catalog no longer names an app, the worker leaves its shortcuts alone and the library keeps its art unused");
            // Nobody can see that art meanwhile, so an edit must not cost it.
            ThemeEntry unaware = library.Save("Paper and photo", new Dictionary<string, string> { { "PhotoCraft", png } }, paper.LibraryId, "Ann"); library.RemoveUnused(new string[0], new string[0]);
            ArtCraftApps.Use(names); ThemeEntry named = new PackLibrary(library.Root).VisibleThemes(new ThemeEntry[0]).Single(t => t.Name == "Paper and photo");
            check(unaware.Icons.Single().Application == "PhotoCraft" && unaware.LeftOut.Length == 0 && named.Id == unaware.Id && named.Icons.Select(icon => icon.Application).OrderBy(a => a, StringComparer.Ordinal).SequenceEqual(new[] { "PaperInkCraft", "PhotoCraft" }) &&
                named.Icons.All(icon => File.ReadAllBytes(icon.Path).SequenceEqual(File.ReadAllBytes(png))), "An edit of a pack keeps its art for an app that the catalog does not name at the time");
        }
        finally { ArtCraftApps.Use(new string[0]); }
    }
    // A ZIP import holds only the artwork it keeps, and counts the bytes its entries really inflate to, whatever sizes
    // they claim: .NET Framework does not hold an entry to its claimed size.
    static void ZipLimits(string state, Action<bool, string> check)
    {
        PackLibrary library = new PackLibrary(Path.Combine(state, "zip-limits"));
        string manifest = Path.Combine(library.Root, "library.json");
        // An SVG beside a PNG of the same icon whose compressed data is damaged: the SVG is kept, so the PNG is never read.
        string lazy = Path.Combine(state, "Lazy ZIP.zip");
        using (ZipArchive archive = ZipFile.Open(lazy, ZipArchiveMode.Create)) {
            byte[] svg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 32 32\"><rect width=\"32\" height=\"32\" fill=\"#22aa77\"/></svg>");
            using (Stream entry = archive.CreateEntry("Theme/PhotoCraft.svg").Open()) entry.Write(svg, 0, svg.Length);
            byte[] png = new byte[64 * 1024];
            using (Stream entry = archive.CreateEntry("Theme/PhotoCraft.png").Open()) entry.Write(png, 0, png.Length);
        }
        ZipPatch(lazy, "Theme/PhotoCraft.png", -1, true);
        ThemeEntry kept = null;
        try { kept = library.Import(lazy); } catch (Exception error) { Console.WriteLine("  The import failed: " + error.Message); }
        check(kept != null && kept.IconCount == 1 && Path.GetExtension(kept.Icons[0].Path) == ".svg",
            "A ZIP import reads only the artwork it keeps: a damaged PNG beside an SVG of the same icon is never read");

        // Nine PNG entries that each claim 7 bytes and inflate to 16 MiB less one: 144 MiB in all, more than a pack may hold.
        string lying = Path.Combine(state, "Lying ZIP.zip");
        string[] apps = { "PhotoCraft", "VectorCraft", "FilmCraft", "LightCraft", "PdfCraft", "EffectCraft", "AniCraft", "DesignCraft", "FigCraft" };
        byte[] filler = new byte[16 * 1024 * 1024 - 1];
        using (ZipArchive archive = ZipFile.Open(lying, ZipArchiveMode.Create))
            foreach (string app in apps) using (Stream entry = archive.CreateEntry("Theme/" + app + ".png", CompressionLevel.Fastest).Open()) entry.Write(filler, 0, filler.Length);
        filler = null;
        ZipPatch(lying, null, 7, false);
        byte[] before = File.Exists(manifest) ? File.ReadAllBytes(manifest) : null;
        string message = null;
        try { library.Import(lying); } catch (IOException error) { message = error.Message; }
        check(message == "This pack takes more than 128 MB. Import one pack at a time." && (before == null ? !File.Exists(manifest) : File.ReadAllBytes(manifest).SequenceEqual(before)),
            "A ZIP whose entries claim less than they hold stops once 128 MB has been read, and the library is unchanged");
        string many = Path.Combine(state, "Many ZIP.zip"), text = Path.Combine(state, "No pack.txt"); File.WriteAllText(text, "No pack.");
        using (ZipArchive archive = ZipFile.Open(many, ZipArchiveMode.Create)) for (int i = 0; i < 1025; i++) archive.CreateEntry("Pack/" + i + ".txt");
        string[] refused = { Refusal(() => library.Import(many)), Refusal(() => library.Import(text)) };
        check(refused.SequenceEqual(new[] { "This pack has more than 1024 files. Import one pack at a time.", "Choose a folder or a ZIP file with an icon pack." }), "An import says what is wrong with a file that is no pack, or more than one (" + String.Join(" | ", refused) + ")");
        GC.Collect();
    }
    // Rewrites a ZIP file in place: the uncompressed size each entry claims (claim >= 0), or the compressed data of one
    // entry, filled with bytes no deflate stream starts with (damage).
    static void ZipPatch(string path, string name, long claim, bool damage)
    {
        byte[] zip = File.ReadAllBytes(path);
        int end = zip.Length - 22;
        while (end >= 0 && BitConverter.ToUInt32(zip, end) != 0x06054b50) end--;
        if (end < 0) throw new InvalidDataException("No end of central directory.");
        int count = BitConverter.ToUInt16(zip, end + 10), at = (int)BitConverter.ToUInt32(zip, end + 16);
        for (int i = 0; i < count; i++) {
            if (BitConverter.ToUInt32(zip, at) != 0x02014b50) throw new InvalidDataException("No central directory header.");
            int nameLength = BitConverter.ToUInt16(zip, at + 28), extra = BitConverter.ToUInt16(zip, at + 30), comment = BitConverter.ToUInt16(zip, at + 32);
            string entry = Encoding.UTF8.GetString(zip, at + 46, nameLength);
            int local = (int)BitConverter.ToUInt32(zip, at + 42), compressed = (int)BitConverter.ToUInt32(zip, at + 20);
            if (claim >= 0) {
                BitConverter.GetBytes((uint)claim).CopyTo(zip, at + 24);
                BitConverter.GetBytes((uint)claim).CopyTo(zip, local + 22);
            }
            if (damage && entry == name) {
                int data = local + 30 + BitConverter.ToUInt16(zip, local + 26) + BitConverter.ToUInt16(zip, local + 28);
                for (int j = 0; j < compressed; j++) zip[data + j] = 0xFF;
            }
            at += 46 + nameLength + extra + comment;
        }
        File.WriteAllBytes(path, zip);
    }
    // A 32 pixel square: transparent edges around an opaque red center, stored lossy and lossless. Then two frames.
    const string LossyWebP = "UklGRoYAAABXRUJQVlA4WAoAAAAQAAAAHwAAHwAAQUxQSBQAAAABUNq2AZP/nw4sHCwiJoAZGv+td1ZQOCBMAAAA0AMAnQEqIAAgAADAEiWgAgAvwH4AfsB/gDK+UsIF+KQ22wf7OtcAAP7+ex//8gr//H8n//jjOf//azf//7eqPCwi1MICOKos6fgAAA==";
    internal const string LosslessWebP = "UklGRioAAABXRUJQVlA4TB0AAAAvH8AHEA8wPMM9KPMf8BDTEPqXdpsCEf2fAHq95QA=";
    const string AnimatedWebP = "UklGRogAAABXRUJQVlA4WAoAAAACAAAADwAADwAAQU5JTQYAAAAAAAAAAABBTk1GKgAAAAAAAAAAAA8AAA8AAGQAAAJWUDhMEQAAAC8PwAMAB1Cechel/4GI6H8AAEFOTUYqAAAAAAAAAAAADwAADwAAZAAAAFZQOEwRAAAALw/AAwAHUK2ilLv/gYjofwAA";
    static readonly string[] WebPTitles = {
        "WebP artwork is kept as PNG with its transparency, for apps and for file types", "A folder import prefers WebP over a PNG of the same icon",
        "Animated and mislabeled WebP files are refused without changing the library", "Lossy WebP with palette-coded alpha keeps its transparency",
        "A damaged WebP gives way to the PNG of the same icon in an import", "A damaged WebP alone stops the import and leaves the library unchanged",
        "A ZIP import prefers WebP", "FileTypes WebP wins over the PNG of the same format", "Oversized WebP is refused before decoding",
        "One-frame animated WebP is refused", "A WebP-imported pack exports PNG files only", LargeWebPTitle };
    const string LargeWebPTitle = "A WebP whose PNG would be larger than a pack can keep gives way to the icon's next format, and alone it is refused with the reason";
    // A picture of green noise, which takes much more room as a PNG: a lossless WebP whose codes are written out here, with any
    // bytes for its pixels.
    static byte[] NoiseWebP(int width, int height)
    {
        List<bool> bits = new List<bool>();
        Action<int, int> put = (value, count) => { for (int i = 0; i < count; i++) bits.Add((value >> i & 1) != 0); };
        put(0x2F, 8); put(width - 1, 14); put(height - 1, 14); put(0, 7);
        // Green: each of its 256 values has a code of eight bits.
        put(0, 1); put(8, 4); for (int i = 0; i < 12; i++) put(i == 2 || i == 11 ? 1 : 0, 3);
        put(0, 1); for (int i = 0; i < 280; i++) put(i < 256 ? 1 : 0, 1);
        // Red, blue, alpha and the distance of a copied pixel: one value each, whose code has no bits.
        put(1, 4); put(1, 4); put(1 | 4 | 255 << 3, 11); put(1, 4);
        byte[] data = new byte[(bits.Count / 8 + 2 + width * height) / 2 * 2]; new Random(7).NextBytes(data);
        for (int i = 0; i < bits.Count; i++) data[i / 8] = (byte)(data[i / 8] & ~(1 << i % 8) | (bits[i] ? 1 << i % 8 : 0));
        return Encoding.ASCII.GetBytes("RIFF").Concat(BitConverter.GetBytes(data.Length + 12)).Concat(Encoding.ASCII.GetBytes("WEBPVP8L")).Concat(BitConverter.GetBytes(data.Length)).Concat(data).ToArray();
    }
    static void WebP(string state, string png, Action<bool, string> check)
    {
        // These need Windows' own WebP decoder, which this PC may lack (LTSC, Server, a removed Store package).
        if (!WebpArtwork.SystemDecoderAvailable) { foreach (string title in WebPTitles) Console.WriteLine("SKIP " + title + " (no system WebP decoder)"); return; }
        PackLibrary library = new PackLibrary(Path.Combine(state, "webp-packs"));
        string folder = Path.Combine(state, "webp"); Directory.CreateDirectory(folder);
        Func<string, string, string> write = (name, data) => { string path = Path.Combine(folder, name); File.WriteAllBytes(path, Convert.FromBase64String(data)); return path; };
        string lossy = write("lossy.webp", LossyWebP), lossless = write("lossless.webp", LosslessWebP), animated = write("animated.webp", AnimatedWebP);
        ThemeEntry saved = library.Save("WebP mix", new Dictionary<string, string> { { "PhotoCraft", lossy }, { "FilmCraft", lossless }, { ".pcraft", lossy } }, null);
        Func<string, bool> square = path => {
            using (Bitmap art = new Bitmap(path)) {
                Color center = art.GetPixel(16, 16);
                return art.Width == 32 && art.Height == 32 && art.GetPixel(1, 1).A == 0 && center.A == 255 && center.R > 200 && center.G < 90 && center.B < 70;
            }
        };
        check(saved.IconCount == 2 && saved.Icons.All(icon => Path.GetExtension(icon.Path) == ".png" && square(icon.Path))
            && saved.FileIcons.Count == 1 && Path.GetExtension(saved.FileIcons[".pcraft"]) == ".png" && square(saved.FileIcons[".pcraft"]),
            "WebP artwork is kept as PNG with its transparency, for apps and for file types");
        string import = Path.Combine(state, "WebP import"); Directory.CreateDirectory(Path.Combine(import, "FileTypes"));
        File.Copy(lossy, Path.Combine(import, "PhotoCraft.webp")); File.Copy(png, Path.Combine(import, "FilmCraft.png")); File.Copy(lossless, Path.Combine(import, "FilmCraft.webp"));
        File.Copy(lossless, Path.Combine(import, "FileTypes", "pcraft.webp"));
        ThemeEntry imported = library.Import(import);
        // WebP goes directly ahead of PNG: FilmCraft is now the red square from FilmCraft.webp.
        check(imported.IconCount == 2 && square(imported.Icons.Single(icon => icon.Application == "PhotoCraft").Path)
            && square(imported.Icons.Single(icon => icon.Application == "FilmCraft").Path) && square(imported.FileIcons[".pcraft"]),
            "A folder import prefers WebP over a PNG of the same icon");
        string manifest = Path.Combine(library.Root, "library.json"); byte[] before = File.ReadAllBytes(manifest);
        string message = null;
        try { library.Save("Moving", new Dictionary<string, string> { { "PhotoCraft", animated } }, null); } catch (IOException error) { message = error.Message; }
        string disguised = Path.Combine(folder, "disguised.webp"); File.Copy(png, disguised);
        check(message != null && message.Contains("Animated WebP") && Rejects(() => library.Save("Disguised", new Dictionary<string, string> { { "PhotoCraft", disguised } }, null))
            && File.ReadAllBytes(manifest).SequenceEqual(before), "Animated and mislabeled WebP files are refused without changing the library");

        // A17: a lossy ring whose alpha is palette-coded, which the previous decoder drew with 902 visible pixels.
        ThemeEntry ring = library.Save("Ring", new Dictionary<string, string> { { "PhotoCraft", write("ring.webp", A17) } }, null);
        int visible = 0;
        using (Bitmap art = new Bitmap(ring.Icons[0].Path)) for (int y = 0; y < art.Height; y++) for (int x = 0; x < art.Width; x++) if (art.GetPixel(x, y).A > 0) visible++;
        bool ringKept = Path.GetExtension(ring.Icons[0].Path) == ".png" && Math.Abs(visible - 5753) <= 58;
        if (!ringKept) Console.WriteLine("  The ring kept " + visible + " of 9216 pixels visible; 5753 +/- 58 expected.");
        check(ringKept, "Lossy WebP with palette-coded alpha keeps its transparency");

        string damagedTwin = Path.Combine(state, "WebP damaged twin"); Directory.CreateDirectory(damagedTwin);
        File.WriteAllBytes(Path.Combine(damagedTwin, "PhotoCraft.webp"), Convert.FromBase64String(A12)); File.Copy(png, Path.Combine(damagedTwin, "PhotoCraft.png"));
        ThemeEntry twin = library.Import(damagedTwin);
        check(twin.IconCount == 1 && File.ReadAllBytes(twin.Icons[0].Path).SequenceEqual(File.ReadAllBytes(png)), "A damaged WebP gives way to the PNG of the same icon in an import");

        string damagedAlone = Path.Combine(state, "WebP damaged alone"); Directory.CreateDirectory(damagedAlone);
        File.WriteAllBytes(Path.Combine(damagedAlone, "PhotoCraft.webp"), Convert.FromBase64String(A8));
        before = File.ReadAllBytes(manifest); message = null;
        try { library.Import(damagedAlone); } catch (IOException error) { message = error.Message; }
        check(message != null && message.StartsWith("PhotoCraft: " + WebpArtwork.Damaged) && File.ReadAllBytes(manifest).SequenceEqual(before),
            "A damaged WebP alone stops the import and leaves the library unchanged");

        string zip = Path.Combine(state, "WebP ZIP.zip");
        using (ZipArchive archive = ZipFile.Open(zip, ZipArchiveMode.Create)) {
            ZipFileExtensions.CreateEntryFromFile(archive, png, "Theme/PhotoCraft.png");
            ZipFileExtensions.CreateEntryFromFile(archive, lossless, "Theme/PhotoCraft.webp");
        }
        ThemeEntry zipped = library.Import(zip);
        check(zipped.IconCount == 1 && square(zipped.Icons[0].Path), "A ZIP import prefers WebP");

        string formats = Path.Combine(state, "WebP file types"); Directory.CreateDirectory(Path.Combine(formats, "FileTypes"));
        File.Copy(png, Path.Combine(formats, "FileTypes", "pcraft.png")); File.Copy(lossless, Path.Combine(formats, "FileTypes", "pcraft.webp"));
        ThemeEntry documents = library.Import(formats);
        check(documents.FileIcons.Count == 1 && square(documents.FileIcons[".pcraft"]), "FileTypes WebP wins over the PNG of the same format");

        before = File.ReadAllBytes(manifest); message = null;
        try { library.Save("Wide", new Dictionary<string, string> { { "PhotoCraft", write("wide.webp", A11) } }, null); } catch (IOException error) { message = error.Message; }
        check(message == WebpArtwork.TooLarge && File.ReadAllBytes(manifest).SequenceEqual(before), "Oversized WebP is refused before decoding");
        message = null;
        try { library.Save("One frame", new Dictionary<string, string> { { "PhotoCraft", write("one-frame.webp", A7) } }, null); } catch (IOException error) { message = error.Message; }
        check(message != null && message.StartsWith(WebpArtwork.Animated), "One-frame animated WebP is refused");

        // A pack with a PNG past the limit could be neither edited nor exported.
        string noise = Path.Combine(folder, "noise.webp"), large = Path.Combine(state, "WebP large twin"), largeAlone = Path.Combine(state, "WebP large alone"); File.WriteAllBytes(noise, NoiseWebP(4096, 3000));
        Directory.CreateDirectory(large); Directory.CreateDirectory(largeAlone); File.Copy(noise, Path.Combine(large, "PhotoCraft.webp")); File.Copy(png, Path.Combine(large, "PhotoCraft.png")); File.Copy(noise, Path.Combine(largeAlone, "PhotoCraft.webp"));
        ThemeEntry smaller = library.Import(large); before = File.ReadAllBytes(manifest);
        string[] tooLarge = { Refusal(() => library.Import(largeAlone)), Refusal(() => library.Save("Large", new Dictionary<string, string> { { "PhotoCraft", noise } }, null)) };
        check(new FileInfo(noise).Length < 16 * 1024 * 1024 && File.ReadAllBytes(smaller.Icons.Single().Path).SequenceEqual(File.ReadAllBytes(png)) && tooLarge[0] == "PhotoCraft: " + tooLarge[1] && tooLarge[1].Contains("larger than 16 MB") && File.ReadAllBytes(manifest).SequenceEqual(before),
            LargeWebPTitle);
        if (tooLarge[0] != "PhotoCraft: " + tooLarge[1]) Console.WriteLine("  " + String.Join(" | ", tooLarge));
        File.Delete(noise); File.Delete(Path.Combine(large, "PhotoCraft.webp")); File.Delete(Path.Combine(largeAlone, "PhotoCraft.webp"));

        string exported = Path.Combine(state, "WebP export.zip");
        library.Export(imported, exported);
        using (ZipArchive archive = ZipFile.OpenRead(exported)) {
            string[] names = archive.Entries.Select(entry => entry.FullName).Where(name => name != "bettericon-pack.json").ToArray();
            check(names.Length == 3 && names.All(name => name.EndsWith(".png", StringComparison.Ordinal)), "A WebP-imported pack exports PNG files only");
        }

        before = File.ReadAllBytes(manifest); message = null;
        Environment.SetEnvironmentVariable(WebpArtwork.DecoderSeam, "none");
        try { library.Save("No decoder", new Dictionary<string, string> { { "PhotoCraft", lossless } }, null); } catch (IOException error) { message = error.Message; }
        finally { Environment.SetEnvironmentVariable(WebpArtwork.DecoderSeam, null); }
        check(message == WebpArtwork.NoDecoder && File.ReadAllBytes(manifest).SequenceEqual(before), "Without a system WebP decoder, WebP import is refused with the WebP Image Extensions message");
    }
    // Appendix A of the WebP spec: A7 a one-frame animation, A8 truncated, A11 5000x4 pixels, A12 with its image data zeroed,
    // A17 a lossy 96x96 ring with palette-coded alpha.
    const string A7 = "UklGRlIAAABXRUJQVlA4WAoAAAASAAAAAAAAAAAAQU5JTQYAAAD/////AABBTk1GJgAAAAAAAAAAAAAAAAAAAGQAAABWUDhMDQAAAC8AAAAQBxAREYiI/gcA";
    const string A8 = "UklGRiwAAABXRUJQVlA4TB8AAAAvD8ADECDStpl/00eF5w==";
    const string A11 = "UklGRhgAAABXRUJQVlA4TAwAAAAvh9MAAChAAfrf/wA=";
    const string A12 = "UklGRioAAABXRUJQVlA4TB0AAAAvH8AHEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";
    internal const string A17 = "UklGRtILAABXRUJQVlA4WAoAAAAQAAAAXwAAXwAAQUxQSNEGAAABH8agbSRH79x94c+5P4GIyMVfOQchp0QoUVPCMTEFNcKWYsIkiJwLQUOeJRg0kqRoBxYuWf+G78FCRP8nICJiXyO0AFDdHZIu2I7zNrNHEmB7ckmegyH5QGJJ8nKtdM3QgKRztm0DkKTtrvp1w7NtW8vbbNs25jpO2Q6Dw7mucG5m2oC7du8wV5kxF3Msh6/EbFnnsWbBjnRIurEWERPA/1M1if/VCISMjjCAwf8qhEAIxGuNMRgvnhBCQopACGPbiY2N8UJJSBFRug5C8bpMqLXPzBQLLIFKdEtSKXHi/PVypQA83335ZKNmTcbjukAShLQ0oOsu3H/zxtUzK7w+N9fWh+8/7HtXFlZIoYG77up37n7pDEAqjxABsP/xgwcfjF0wxpozCSkKWb77jW+dh7SEeL2xFXDwl38+ySxp5l+hUmp8/3vfgkSipe0Cq4OH1c55k6RB5Ys/HP3Glmhvo7On99dSFdBcxaBf/tHNX/6BYObW2b31LcDMqQSKiC9+aQDBPNrx7Me/sKQ5QVKJcvM6VcxrLfx8KQqaE1Dq4gkk5teON05L82CM0NljpJjvysoVxXwYdBGL+b9Q8CHPBGwZzAIKfPQsbKdevWBhd9edNrOp6R20MGyNVNOegVTqExbYDLc7SWokUNEne/LiAOsUiVaSuu1HYRbY2ktCoCZA5HnMQjsu7xYQjcX4rhYMXzmZRUIthDbOFTNbA5oR1zZFWzuoV80MbYcA26F2+ES3J4OmESRPj2sGzgKMRsRJIIlm0pUXGNMwvHXZauZg58Gnz9Z36G6tXv3yJXCzXBnthtE0cuXJvpLGhuHv/jTsqw0R3dkffJ1ohXTq46xIkwlnXT8ntQr+9vMX43SfiUoJDQZvbZCtfHa7ykyrjJ3tY262ufZylKO+pgGpdMulf+8ZrVOjIRVNJvr8+ADTeGMjY/egz/RRKqUjX75AbRQnPqypaZT9B6eCtj5d7TruM20OS4qSNQ9WURsff7Ino0lkaefhktVCPnVO2H21zdEiwrZOnMsmpB6vMa1g+DSSpnEjJDvTTCoZlbi3KrUgRu9W0CRCxBuohTm+ltW2mVJ29hoeKFuIGycVTC5x8lqbPB0jpW2mt00dXVcTn7oRgTSBiDh/xjR0ubWNbRpbGxeVDXC5HMVMKBO6vmK14OJeIFqr8xnchFVNBiIC0SYGor201EcLiIjJhHSVbBGsqkiNpIjwntxAXBeWJjhcaGl2B6WLUBsUMYgntC3ITCk3Qf1SV0LNVJbKLm5iiXkVsxbz6lbq0AxkSjSypyOayCffjCI1Ei71+DXUpGBPZOynRAOs1UNqgySvnnAL88hgTwDOXdyEG10USU2EQreXTNN9Yya2/fJALYIvn46uiJZCsm7TVGyl7QkMzvVtuYHywg+65RKh6YRU8vppqwX5JJPJnew+pgXwnZVBV0KaToe++5cmjr217G1PYGC83ibgb6NM21NIOPv+j2NM08cvnMnkWfMz1AKz8W6txkYTCEH1Jx8HTZOPxkp7ItPXd/fDLSCeb2KlAR0SQgLqELcRa7VPJjZUP/mMRsnzSumPkJCFpGJtYpo6dt7qe3si7PToH62A1ePFWEQIkFRKdKdpbd555D7tiXCO699H4UbizL1hpVNEwUVB7ztXmOGD3mkzVX70d1ohLu7lcykGS1CN7nztHmrleP7b/iDN5CZrHf9VtLdunD1/LHOAzqzevHHyn4jWyZ826NOeDCR4cXkGSgm2nuwR108HJM3FjX2DmNZA6X3GagWkQxyZSM1E170KQNMcqfXzzNgGhJihfG3DoqXAGm+fsWYyh3I3eiUjTXc4GR7IixU++RCb1iYfnmShlVdf7GPcLNl+eSy1QHBvSLVpX/XJ08jFEbeWSIPaYS3dJBZFXLlOkcQsHTq9zKLm0hlFiNkqOl88vygrV9RJ0kwEoKXFCAZCwGwAKWAbz5vZqUgSc2kPd5DnyvSPmGd7/JDw/FgMN9MGzYmdufl0G3s+nMHaw6wGM69OBvKFq5HSzOzC8KODrDZzbKc6ts5dOREpzcQZjP/6oFI9VwZLIbbKheNBSo1sgvGv/vJ5X2vazLeFKOx+3h87p3AiTWFbAU///Mt3xh5nGnu+OCRK7n60t3P8hALb6AgjAtj55/u/eXWQ4746zYI6S61rHz57vH/zLJNvP/p4+M6w7zk4qJk2iyiQcYp+tPb22RsXVsu1Atbj/e3nnzyvtXeO+76mzWKAAJyZUBWKEMI4nWlqHeeRmMUVgDPruJQIcdiys89Mp21jFt3YTh1Gh7BNGtuYf4nGIIQ4bDA2mH+pAhCYw+b/pgBWUDgg2gQAALAZAJ0BKmAAYAA+ZSyRRaQioZqqBahABkS0AGTg7T9367Sv3cPy059vXTwb0DBwvSP3+8w9Sf8v+wB+rP6q9ZjzAftJ1Bv8R/dPYA/yXUAegj5bHsmfuZYj3jGGOWQJx6uYZ95D/p/dVVkBUQz+qsBuQ7hpNBf+dHdVQdxIs75cZ0Mt9F92zluPEyFblDKhOG5yaiR5pfkPPIb4zI0c4p2t2vkumD0zHBzpkAinaVVkjiDsnuk1z12W4HkxpFIupt3QzJyT2JXDswHUUD4y0wE9C7KWCEAA/v1uSWkVogwBYB9vWqRrXNpjq3JH7Pu8YmowaST4ZTjRLscl7qWPUSQqIFW/YQ7yCqQsfpLlwEu6D2i6hGnlqrgauZTs/xqqqRxzjScade96Er/t/UaUgHvkGY4lqpgtFuxnZvZkdgtT6GBU28+ZZDuSZ/PTuVvLDe204ygkZn8s8rdBjY3Y1VGbZIr/2YjMtgT2nJRl3uAexWNgoTcy+7kVTWyth4z/t+6kCcfc/vof7X0OG7NuuR7K+8xPoBNmpp5/5m6YkpeSUXCMLJRgFvQXgpcKgZr6/bj0Jgy8CX3eBIGIM4CnDZrAXTMe2g4jRrxtiDhgQQUJtCcSvMp8hQZ5Ln1ctbKc+u2vlTj7UF3Atzz22H3ghxH6JF/39UOCuWAORJjlmZVx5Gru0VOaGrV+KHHr9ecbWnBBTtwDibhEt+Xe8ux1xJ/MO4xDsgd3eAuPeSsXDyl1inOYKT85VBBGK2QxCbigK6Pb9H+/LgSfrwRg2qTwri0bZIRNfmazPR1TL6luvN0WbK3uNMONMqkD1iI9FyI19Mxt9lLDkHiVsurdM0nn6BdwIXR1DG6L41vq64KGMIMa4/lUtuVPe/+Nf6W3y7EdpE4TfRLxZwoTCzQHVMVUtcfJm7QVqMMhO7WbWM+KIYmGWoDq4Dryk9Y09mCvaNMKXJ0uvw0nM7Lk93QVtftHmjI/gSpy3TIxaWn/dzGSMoqP+PWoFbbxWFIDcn9tFHoI5L/DoGvOTUZ17xvYLVLzXZ0HSTvyXvmVawOutKWvJpnHZa5IcAJbVmaL4rfuitsnJusP51VfBBRNt36pbIO1iqDivx+Fcxs0uJAF4Fac224OjOIDAXHsumWr+FSi19dyIksvD5uAjKgAI2BHaETyc+MucyzzdwMYewOwOG1QRVigqlUiWj21Pz/hRwhz7eHQM5+mu4q49XLm79C+oztap5IxE6DsqtfIXiLx6sqoMmTOrjB0mfiTdJ8W8XGePU4GYIGHV9MOCGbgPnz3vGk51kXd9I0HTsiVEaAie2H6zGferllBKJI7B94ekSBelcTr4lqM+vb0AIXuYATA9zbq8XJrY5nqdZde8Z3utPJ6ORo/Gw8qeXcKuGlR/v2gwWgvBqDZ9YT12nOE4COvRK4Y7hzvN0wt/1eYw6FTtqJX11T8dQbCkQiESChzQpTV2U2vNeL6a5qLGH5O6uSc5LPc3452IS8/CUAT/pYdv21XfEZR90FC/hiavVqK27Uhecv08pyjHX8le0dkMygTWMu1rhE+xaTSCEoIIE8H7785PRUugRMHmhA9SsyHc6zx9Mz9u1u5aOXdln7CsR0HXes7nkya6HdF7F8MEnMlWkr6WY5tmVF+iS2P2QAAAA==";
    static void Sharing(string state, string png, ThemeEntry bundled, Action<bool, string> check)
    {
        PackLibrary sender = new PackLibrary(Path.Combine(state, "sender")), recipient = new PackLibrary(Path.Combine(state, "recipient"));
        string ico = Path.Combine(state, "arbitrary artwork.ico");
        using (FileStream output = File.Create(ico)) SystemIcons.Application.Save(output);
        var files = new Dictionary<string, string> { { "PhotoCraft", png }, { "FilmCraft", ico } };
        ThemeEntry pack = sender.Save("Studio \u03a9", files, null, "OmegaDarling");
        string destination = Path.Combine(state, "renamed shared pack.zip");
        sender.Export(pack, destination);
        byte[] exported = File.ReadAllBytes(destination);
        using (ZipArchive zip = ZipFile.OpenRead(destination)) {
            string[] names = zip.Entries.Select(e => e.FullName).OrderBy(n => n).ToArray();
            string metadata; using (StreamReader reader = new StreamReader(zip.GetEntry("bettericon-pack.json").Open(), Encoding.UTF8)) metadata = reader.ReadToEnd();
            var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(metadata);
            check(names.SequenceEqual(new[] { "bettericon-pack.json", "FilmCraft.ico", "PhotoCraft.png" }.OrderBy(n => n)) && data.Count == 4 && !metadata.Contains(state) && !metadata.Contains(pack.LibraryId), "Export contains only portable name/author metadata and canonical PNG/ICO artwork");
        }
        ThemeEntry imported = recipient.Import(destination);
        check(imported.Name == pack.Name && imported.Author == "OmegaDarling" && imported.Id != pack.Id && imported.IconCount == 2 && imported.ToString().Contains("OmegaDarling"), "Import on another library preserves Unicode name and author even when the ZIP was renamed");
        check(imported.Icons.All(i => File.ReadAllBytes(i.Path).SequenceEqual(File.ReadAllBytes(files[i.Application]))), "PNG and ICO artwork survives export/import byte-for-byte");
        check(new PackLibrary(recipient.Root).VisibleThemes(new ThemeEntry[0])[0].Author == "OmegaDarling", "Imported author survives reopening the app library");
        check(Rejects(() => sender.Export(pack, destination)) && File.ReadAllBytes(destination).SequenceEqual(exported), "Export refuses an existing ZIP without explicit overwrite");
        check(Rejects(() => sender.Export(bundled, Path.Combine(state, "builtin.zip"))) && !File.Exists(Path.Combine(state, "builtin.zip")), "Built-in packs must be customized before export");
        string extracted = Path.Combine(state, "renamed extracted folder"); ZipFile.ExtractToDirectory(destination, extracted);
        ThemeEntry folder = new PackLibrary(Path.Combine(state, "folder-recipient")).Import(extracted);
        check(folder.Name == pack.Name && folder.Author == pack.Author, "An extracted export imports with the same portable metadata");
        ThemeEntry edited = sender.Save("Studio revised", files, pack.LibraryId, "OmegaDarling and friends");
        check(Rejects(() => sender.Export(pack, destination, true)) && File.ReadAllBytes(destination).SequenceEqual(exported), "A stale selection cannot export a different revision or overwrite an existing ZIP");
        sender.Export(edited, destination, true);
        ThemeEntry updated = new PackLibrary(Path.Combine(state, "updated-recipient")).Import(destination);
        check(updated.Name == edited.Name && updated.Author == edited.Author, "Confirmed overwrite publishes a complete ZIP with edited name and author");
        byte[] complete = File.ReadAllBytes(destination); File.WriteAllText(edited.Icons[0].Path, "invalid image");
        check(Rejects(() => sender.Export(edited, destination, true)) && File.ReadAllBytes(destination).SequenceEqual(complete), "Failed export preserves a previous valid ZIP");
        string bad = Path.Combine(state, "bad description.zip");
        using (ZipArchive zip = ZipFile.Open(bad, ZipArchiveMode.Create)) {
            ZipFileExtensions.CreateEntryFromFile(zip, png, "PhotoCraft.png");
            using (StreamWriter writer = new StreamWriter(zip.CreateEntry("bettericon-pack.json").Open())) writer.Write("{\"Format\":\"BetterIcon.IconPack\",\"Version\":99,\"Name\":\"Bad\"}");
        }
        byte[] before = File.ReadAllBytes(Path.Combine(recipient.Root, "library.json"));
        check(Rejects(() => recipient.Import(bad)) && File.ReadAllBytes(Path.Combine(recipient.Root, "library.json")).SequenceEqual(before), "Unrecognized share metadata is rejected without changing the recipient library");
        string manifest = Path.Combine(recipient.Root, "library.json");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("\"Author\":\"OmegaDarling\",", ""));
        check(new PackLibrary(recipient.Root).VisibleThemes(new ThemeEntry[0]).Length == 1, "Existing personal libraries without author fields remain readable");
    }

    // ---- Art for apps beyond ArtCraft's, which need not be added here -------------------------------------------------------
    sealed class NameTable { public string[] Added { get; set; } public NameRow[] Names { get; set; } public KeyRow[] Keys { get; set; } }
    sealed class NameRow { public string Path { get; set; } public string Owner { get; set; } public bool All { get; set; } }
    sealed class KeyRow { public string Name { get; set; } public string Key { get; set; } }
    static MethodInfo Inside(string name) { return typeof(PackLibrary).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic); }
    static string Zipped(string path, params object[] entries)
    {
        if (File.Exists(path)) File.Delete(path);
        using (ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create))
            for (int i = 0; i < entries.Length; i += 2) using (Stream output = archive.CreateEntry((string)entries[i]).Open()) { byte[] bytes = (byte[])entries[i + 1]; output.Write(bytes, 0, bytes.Length); }
        return path;
    }
    static string[] Entries(string zip) { using (ZipArchive archive = ZipFile.OpenRead(zip)) return archive.Entries.Select(entry => entry.FullName).OrderBy(name => name, StringComparer.Ordinal).ToArray(); }
    // Every item of a pack by its key, with its image's bytes, whether or not its app is added here.
    static Dictionary<string, byte[]> Held(ThemeEntry pack)
    {
        return pack.Icons.ToDictionary(icon => icon.Application, icon => icon.Path).Concat(pack.BeyondIcons).Concat(pack.FileIcons).Concat(pack.UnlistedFileIcons.Concat(pack.BeyondFileIcons).ToDictionary(art => PackLibrary.UnlistedKey(art.Key), art => art.Value))
            .ToDictionary(item => item.Key, item => File.ReadAllBytes(item.Value));
    }
    static bool Same(Dictionary<string, byte[]> held, Dictionary<string, string> files) { return held.Count == files.Count && held.All(item => files.ContainsKey(item.Key) && item.Value.SequenceEqual(File.ReadAllBytes(files[item.Key]))); }

    // Whose art an image is follows from its path in the pack and ArtCraft's own apps, whichever apps are added.
    static void ArtworkNames(string state, string source, Action<bool, string> check)
    {
        string tables = Path.Combine(source, "..", "Shared", "packstore", "testdata"), folder = Path.Combine(state, "Names pack"), chinese = "\u5FAE\u4FE1";
        string[] added = { "Blender", "Blender Files", "PhotoCraft Files", "PhotoCraft with Roodini" };
        if (File.Exists(Path.Combine(tables, "artwork-names.json"))) {
            Func<string, NameTable> read = name => new JavaScriptSerializer().Deserialize<NameTable>(File.ReadAllText(Path.Combine(tables, name), Encoding.UTF8));
            NameTable names = read("artwork-names.json"); KeyRow[] keys = read("app-keys.json").Keys; MethodInfo find = Inside("AppForFile");
            string[] wrongKeys = keys.Where(row => ArtCraftApps.CustomKey(row.Name) != row.Key).Select(row => row.Name + " is " + ArtCraftApps.CustomKey(row.Name)).ToArray();
            check(keys.Length >= 26 && wrongKeys.Length == 0 && ArtCraftApps.CustomKey("\u30AB\u3099") == "u30ac" && ArtCraftApps.CustomKey("\uD83C") == null,
                "An app's key is its name's letters and digits, or its other characters when it has none of those, composed first; half a character names nothing (" + String.Join("; ", wrongKeys) + ")");
            List<string> wrong = new List<string>();
            foreach (string[] apps in new[] { new string[0], names.Added }) {
                ArtCraftApps.UseCustom(apps);
                foreach (NameRow row in names.Names) {
                    object[] asked = { row.Path, false }; string owner = (string)find.Invoke(null, asked);
                    if (owner != row.Owner || (bool)asked[1] != row.All) wrong.Add(row.Path + " is " + (owner ?? "nobody's") + " (" + asked[1] + ") with " + apps.Length + " added");
                }
            }
            check(names.Names.Length >= 31 && names.Added.Length == 4 && ArtCraftApps.Custom.Length == 4 && wrong.Count == 0, "Whose art an image of a pack is follows from its path and ArtCraft's own apps, whichever apps are added (" + String.Join("; ", wrong) + ")");
            added = names.Added;
        }
        else Console.WriteLine("SKIP The tables of names and keys (they are in the source alone)");

        // A pack whose names come close to each other, imported with none of the apps added and with all of them.
        string[] types = ProjectFormat.All.Where(format => format.Application == "PhotoCraft" && format.Fallback == null).Select(format => format.Key).ToArray();
        var expected = new Dictionary<string, string> { { "PhotoCraft", "PhotoCraft.png" }, { "blender", "Beyond/Blender.png" }, { "photocraftwithroodini", "Beyond/PhotoCraft with Roodini.png" }, { "u5faeu4fe1", "Beyond/" + chinese + ".png" },
            { "*PhotoCraft", "FileTypes/PhotoCraft-files.png" }, { "*photocraftwithroodini", "FileTypes/PhotoCraft with Roodini-files.png" }, { "*photocraftfiles", "FileTypes/PhotoCraft Files-files.png" },
            { "*blender", "FileTypes/Blender-files.png" }, { "*blenderfiles", "FileTypes/Blender Files-files.png" }, { "*u5faeu4fe1", "FileTypes/" + chinese + "-files.png" } };
        string[] files = expected.Values.Concat(new[] { "Blender.png", "FileTypes/Krita.png", "Beyond/FilmCraft.png", "__MACOSX/._PhotoCraft.png" }).ToArray();
        for (int i = 0; i < files.Length; i++) Picture(Path.Combine(folder, files[i]), Color.FromArgb(20 + 15 * i, 90, 40));
        foreach (string type in types) expected[type] = "FileTypes/PhotoCraft-files.png";
        expected = expected.ToDictionary(item => item.Key, item => Path.Combine(folder, item.Value));
        List<string> results = new List<string>(), here = new List<string>();
        foreach (string[] apps in new[] { new string[0], added }) {
            ArtCraftApps.UseCustom(apps);
            PackLibrary names = new PackLibrary(Path.Combine(state, "names " + apps.Length)); ThemeEntry pack = names.Import(folder);
            string zip = Path.Combine(state, "names " + apps.Length + ".zip"); names.Export(pack, zip);
            results.Add((Same(Held(pack), expected) ? "right" : "wrong: " + String.Join(", ", Held(pack).Keys)) + "|" + String.Join("|", Entries(zip)) + "|" + PackLibrary.NotUsedText(pack.NotUsed));
            here.Add(String.Join(" ", pack.Icons.Select(icon => icon.Application).Concat(pack.UnlistedFileIcons.Keys.Select(app => "*" + app)).OrderBy(key => key, StringComparer.Ordinal)));
        }
        string entries = String.Join("|", new[] { "Beyond/blender.png", "Beyond/photocraftwithroodini.png", "Beyond/u5faeu4fe1.png", "FileTypes/PhotoCraft-files.png", "FileTypes/blender-files.png", "FileTypes/blenderfiles-files.png", "FileTypes/photocraftfiles-files.png",
            "FileTypes/photocraftwithroodini-files.png", "FileTypes/u5faeu4fe1-files.png", "PhotoCraft.png", "bettericon-pack.json" }.Concat(types.Select(type => "FileTypes/" + type.Substring(1) + ".png")).OrderBy(name => name, StringComparer.Ordinal));
        check(results[0] == "right|" + entries + "|Not used: Blender.png, FileTypes/Krita.png and 1 more. Icons for other apps go in a folder named Beyond." && results[1] == results[0] && here[0] == "*PhotoCraft PhotoCraft" &&
            here[1] == "*PhotoCraft *blender *blenderfiles *photocraftfiles *photocraftwithroodini PhotoCraft blender photocraftwithroodini",
            "A pack imports, names what it did not use and exports the same with an app added or not, and an added app has its art (" + String.Join(" || ", results) + "; " + String.Join(" || ", here) + ")");

        // What an import says of artwork it can't use, by the place of the first.
        Func<string, string> unused = list => PackLibrary.NotUsedText(list.Split('|'));
        string[] said = { unused("Blender.png"), unused("b/Krita.png|a/Blender.png"), unused("Pack/FileTypes/Blender.png"), unused("Beyond/FilmCraft.png|Beyond/!!!.png"), unused("Beyond/!!!.png"), unused("pdf.png"), unused("Blender-files.png"), unused(new string('x', 60) + ".png"),
            unused("Beyond/FilmCraft.png"), unused("Beyond/Krita.png"), unused("PhotoCraft Help.png"), unused("PhotoCraft with Roodini.png"), PackLibrary.NotUsedText(new string[0]) ?? "nothing", PackLibrary.NotUsedText(null) ?? "nothing" };
        check(said.SequenceEqual(new[] { "Not used: Blender.png. Icons for other apps go in a folder named Beyond.", "Not used: Blender.png and Krita.png. Icons for other apps go in a folder named Beyond.",
            "Not used: FileTypes/Blender.png. Artwork for the files of an app is named like Blender-files.png.", "Not used: Beyond/!!!.png and Beyond/FilmCraft.png.", "Not used: Beyond/!!!.png.",
            "Not used: pdf.png. File type artwork goes in a folder named FileTypes.", "Not used: Blender-files.png. File type artwork goes in a folder named FileTypes.", "Not used: " + new string('x', 47) + "\u2026.png. Icons for other apps go in a folder named Beyond.",
            "Not used: Beyond/FilmCraft.png. Icons for ArtCraft's apps go beside that folder, not in it.", "Not used: Beyond/Krita.png.", "Not used: PhotoCraft Help.png. Icons for ArtCraft's apps are named like PhotoCraft.png.", "Not used: PhotoCraft with Roodini.png. Icons for other apps go in a folder named Beyond.", "nothing", "nothing" }),
            "Artwork an import does not use is named, two at most, with where it belongs (" + String.Join(" | ", said) + ")");
        PackLibrary library = new PackLibrary(Path.Combine(state, "names refused")); byte[] png = File.ReadAllBytes(Path.Combine(folder, "PhotoCraft.png")); string refused = Path.Combine(state, "Refused names.zip");
        string[] refusals = { Refusal(() => library.Import(Zipped(refused, "PhotoCraft.png", png, "PhotoCraft with Roodini.png", png))), Refusal(() => library.Import(Zipped(refused, "FileTypes/PhotoCraft-PSD.png", png, "FileTypes/PhotoCraft-PNG.png", png))),
            Refusal(() => library.Import(Zipped(refused, "Blender.png", png, "readme.txt", png))), Refusal(() => library.Import(Zipped(refused, "readme.txt", png))) };
        check(refusals.SequenceEqual(new[] { "Several icons match PhotoCraft: PhotoCraft.png and PhotoCraft with Roodini.png. Import one pack at a time. Icons for other apps go in a folder named Beyond.",
            "Several icons match PhotoCraft: FileTypes/PhotoCraft-PSD.png and FileTypes/PhotoCraft-PNG.png. Import one pack at a time.",
            "No matching icons found. Use app names, or put file type artwork in FileTypes, such as FileTypes/pdf.png. Not used: Blender.png. Icons for other apps go in a folder named Beyond.",
            "No matching icons found. Use app names, or put file type artwork in FileTypes, such as FileTypes/pdf.png." }) && !File.Exists(Path.Combine(library.Root, "library.json")),
            "An import that stops names the files it stops at (" + String.Join(" | ", refusals) + ")");
        // One item's images in two formats. Under two names, the one that is called what the item is called is its own, and the other is named.
        PackLibrary pairs = new PackLibrary(Path.Combine(state, "names in pairs")); int number = 0; byte[] vector = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 8 8\"><rect width=\"8\" height=\"8\"/></svg>");
        Func<string, string, string> pair = (bitmap, drawing) => {
            ThemeEntry pack = pairs.Import(Zipped(Path.Combine(state, "Pair " + ++number + ".zip"), bitmap + ".png", png, drawing + ".svg", vector));
            return String.Join(", ", Held(pack).Select(item => item.Key + " has " + (item.Value.SequenceEqual(png) ? bitmap + ".png" : item.Value.SequenceEqual(vector) ? drawing + ".svg" : "another image"))) + ". " + (PackLibrary.NotUsedText(pack.NotUsed) ?? "All used.");
        };
        string[] used = { pair("PhotoCraft", "PhotoCraft with Roodini"), pair("PhotoCraft with Roodini", "PhotoCraft"), pair("Beyond/Notepad", "Beyond/Notepad++"), pair("PhotoCraft Dark", "PhotoCraft Light"), pair("ArtCraft Launcher", "ArtCraftLauncher"), pair("Beyond/7-Zip", "Beyond/7-zip"), pair("FileTypes/krita-files", "FileTypes/Krita_files") };
        check(used.SequenceEqual(new[] { "PhotoCraft has PhotoCraft.png. Not used: PhotoCraft with Roodini.svg. Icons for other apps go in a folder named Beyond.", "PhotoCraft has PhotoCraft.svg. Not used: PhotoCraft with Roodini.png. Icons for other apps go in a folder named Beyond.",
            "notepad has Beyond/Notepad.png. Not used: Beyond/Notepad++.svg.", "PhotoCraft has PhotoCraft Light.svg. Not used: PhotoCraft Dark.png. Icons for other apps go in a folder named Beyond.",
            "ArtCraftLauncher has ArtCraftLauncher.svg. All used.", "app7zip has Beyond/7-zip.svg. All used.", "*krita has FileTypes/Krita_files.svg. All used." }),
            "Of two images for one item the one with the item's own name is used, whatever their formats, and the import names the other. One name in two formats is one image (" + String.Join(" | ", used) + ")");
        // No other image stands in for an item's own that is damaged. Two of its own in one format leave the choice to the order of the formats.
        Func<object[], string> taken = images => {
            ThemeEntry pack = null; string stopped = Refusal(() => pack = pairs.Import(Zipped(Path.Combine(state, "Pair " + ++number + ".zip"), images)));
            return stopped ?? (Held(pack)["PhotoCraft"].SequenceEqual(vector) ? "the SVG" : "a PNG") + ". " + (PackLibrary.NotUsedText(pack.NotUsed) ?? "All used.");
        };
        string[] settled = { taken(new object[] { "PhotoCraft.png", png.Take(png.Length / 2).ToArray(), "PhotoCraft with Roodini.svg", vector }), taken(new object[] { "128/PhotoCraft.png", png, "256/PhotoCraft.png", png, "source/PhotoCraft-source.svg", vector }),
            taken(new object[] { "a/PhotoCraft.svg", vector, "b/PhotoCraft.svg", vector, "PhotoCraft.png", png }) };
        check(settled.SequenceEqual(new[] { "PhotoCraft: The PNG file is damaged or incomplete.", "the SVG. All used.", "Several icons match PhotoCraft: PhotoCraft.svg and PhotoCraft.svg. Import one pack at a time. Icons for other apps go in a folder named Beyond." }),
            "An item's own image that is damaged stops the import, with another app's beside it too. A pack with each icon in two sizes and a source in a preferred format is imported as ever (" + String.Join(" | ", settled) + ")");
        // Artwork for an app's files that draws nothing: LightCraft has no file type in the list, and CADCraft's one has an image of its own. Named <App>-files it is the
        // app's art for the types outside the list.
        Func<object[], string> idle = images => {
            ThemeEntry pack = null; string stopped = Refusal(() => pack = pairs.Import(Zipped(Path.Combine(state, "Pair " + ++number + ".zip"), images)));
            return stopped ?? String.Join(" ", Held(pack).Keys.OrderBy(key => key, StringComparer.Ordinal)) + ". " + (PackLibrary.NotUsedText(pack.NotUsed) ?? "All used.");
        };
        const string named = " Artwork for the files of an app is named like Blender-files.png.";
        string[] drawsNothing = { idle(new object[] { "PhotoCraft.png", png, "FileTypes/LightCraft.png", png }), idle(new object[] { "FileTypes/dxf.png", png, "FileTypes/CADCraft.png", png }), idle(new object[] { "FileTypes/CADCraft.png", png }), idle(new object[] { "PhotoCraft.png", png, "FileTypes/LightCraft-files.png", png }), idle(new object[] { "FileTypes/LightCraft.png", png, "FileTypes/LightCraft.svg", vector }) };
        check(drawsNothing.SequenceEqual(new[] { "PhotoCraft. Not used: FileTypes/LightCraft.png." + named, ".dxf. Not used: FileTypes/CADCraft.png." + named, ".dxf. All used.", "*LightCraft PhotoCraft. All used.",
            "No matching icons found. Use app names, or put file type artwork in FileTypes, such as FileTypes/pdf.png. Not used: FileTypes/LightCraft.png and FileTypes/LightCraft.svg." + named }),
            "An image in FileTypes that draws nothing is named as not used (" + String.Join(" | ", drawsNothing) + ")");
    }

    // What 1.32.0 to 1.36.2 asked of every record of the list. One that failed kept them from showing any pack, also the published ones.
    static bool ReadsIn136(string text)
    {
        var list = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(text);
        Func<Dictionary<string, object>, string, Dictionary<string, object>> icons = (record, name) => (record.ContainsKey(name) ? record[name] : null) as Dictionary<string, object> ?? new Dictionary<string, object>();
        Func<Dictionary<string, object>, Func<string, bool>, string, bool> named = (items, known, end) => items.All(item => known(item.Key) && new[] { ".png", ".ico", ".svg" }.Any(type => (string)item.Value == item.Key.TrimStart('.') + end + type));
        Func<string, bool> any = key => key.Length <= 40 && Regex.IsMatch(key, @"^[A-Za-z][A-Za-z0-9]*\z");
        return new[] { "Packs", "FileOnlyPacks", "MorePacks" }.SelectMany(name => (object[])list[name]).Cast<Dictionary<string, object>>().All(record =>
            record["Icons"] != null && icons(record, "Icons").Count + icons(record, "FileIcons").Count + icons(record, "MoreIcons").Count > 0 && named(icons(record, "Icons"), ArtCraftApps.Legacy.Contains, "") && named(icons(record, "FileIcons"), ProjectFormat.IsKey, "") &&
            named(icons(record, "MoreIcons"), any, "") && named(icons(record, "UnlistedFileIcons"), ArtCraftApps.Legacy.Contains, "-files") && named(icons(record, "MoreUnlistedFileIcons"), any, "-files"));
    }
    // A pack that has nothing but apps' art for all of their files.
    static void FilesOnly(string state, Action<bool, string> check)
    {
        ArtCraftApps.UseCustom(new string[0]);
        string art = Path.Combine(state, "files only art"), folder = Path.Combine(state, "Blend files"), red = Picture(Path.Combine(art, "red.png"), Color.Red), blend = Picture(Path.Combine(folder, "FileTypes", "Blender-files.png"), Color.Orange);
        PackLibrary library = new PackLibrary(Path.Combine(state, "files only")); string list = Path.Combine(library.Root, "library.json"); string[] none = new string[0];
        Func<ThemeEntry, string> lists = pack => (pack.OffersAppIcons ? "apps" : "") + (pack.DrawsAppIcons ? "+" : "") + " " + (pack.OffersFileIcons ? "files" : "") + (pack.DrawsFileIcons ? "+" : "");
        Func<string, ThemeEntry> listed = name => new PackLibrary(library.Root).VisibleThemes(new ThemeEntry[0]).SingleOrDefault(pack => pack.Name == name);
        ThemeEntry blender = library.Import(folder), other = library.Save("Other files", new Dictionary<string, string> { { PackLibrary.UnlistedKey("PhotoCraft"), red } }, null), solo = library.Save("Solo", new Dictionary<string, string> { { "blender", red } }, null);
        string text = File.ReadAllText(list); OldLibrary old = new JavaScriptSerializer().Deserialize<OldLibrary>(text); const string mark = "\"MoreIcons\":{\"filesOnly\":\"filesOnly.png\"}";
        check(lists(blender) == " files" && lists(other) == " files+" && lists(solo) == "apps " && listed("Blend files").BeyondFileIcons.Keys.SequenceEqual(new[] { "blender" }) && listed("Blend files").BeyondIcons.Count == 0 && listed("Blend files").LeftOut.Length == 0,
            "A pack is listed for files when it has art for any app's files, and for apps when it has an icon for any app, added here or not (" + String.Join(", ", new[] { blender, other, solo }.Select(lists)) + ")");
        check(ReadsIn136(text) && !ReadsIn136(text.Replace(mark, "\"MoreIcons\":{}")) && Regex.Matches(text, Regex.Escape(mark)).Count == 2 && old.Packs.Count == 0 && old.FileOnlyPacks.Count == 0,
            "Earlier versions still read a list with such packs: 1.31.0 does not see them, and later ones find an icon for no app in them");
        ArtCraftApps.UseCustom(new[] { "Blender" }); ThemeEntry own = listed("Blend files"), alone = library.Save("Only its files", new Dictionary<string, string> { { PackLibrary.UnlistedKey("blender"), red } }, null);
        check(lists(own) == " files+" && ProjectFormat.Artwork(own).Tiles().Select(tile => tile.Name).SequenceEqual(new[] { "Blender" }) && lists(alone) == " files+" && Refusal(() => library.Save("Nothing", new Dictionary<string, string>(), null)) == "Choose artwork for at least one app or file type.",
            "Once the app is added the pack draws its files, and one can be made with nothing else in it, but not with nothing at all (" + lists(own) + ", " + lists(alone) + ")");
        // An edit that touches none of its art keeps it, the clean-up takes the revision before, and clearing the last item leaves no pack.
        ArtCraftApps.UseCustom(none); Earlier(library.Root, 1);
        ThemeEntry renamed = library.Save("Blend again", new Dictionary<string, string>(), blender.LibraryId, "Ann", none); library.RemoveUnused(none, none);
        string emptied = Refusal(() => library.Save("Blend again", new Dictionary<string, string>(), blender.LibraryId, "Ann", none, new[] { PackLibrary.UnlistedKey("blender") }));
        check(renamed.LibraryId == blender.LibraryId && File.ReadAllBytes(renamed.BeyondFileIcons["blender"]).SequenceEqual(File.ReadAllBytes(blend)) && !File.Exists(blender.BeyondFileIcons["blender"]) && Directory.GetDirectories(Path.Combine(library.Root, blender.LibraryId)).Length == 1 &&
            emptied == "Choose artwork for at least one app or file type.", "Such a pack is edited and cleaned up like any other, and art for an app that is not added here can be cleared (" + emptied + ")");
        string zip = Path.Combine(state, "Blend again.zip"); library.Export(renamed, zip); ThemeEntry received = new PackLibrary(Path.Combine(state, "files only received")).Import(zip);
        File.Delete(list); ThemeEntry remade = listed("Blend again");
        check(Entries(zip).SequenceEqual(new[] { "FileTypes/blender-files.png", "bettericon-pack.json" }) && Same(Held(received), new Dictionary<string, string> { { "*blender", blend } }) && remade != null && remade.Id == renamed.Id && Same(Held(remade), new Dictionary<string, string> { { "*blender", blend } }) && ReadsIn136(File.ReadAllText(list)),
            "Its ZIP and a list that is made again have the pack as it was (" + String.Join(", ", Entries(zip)) + ")");
    }

    // What the line under the app list says of the pack itself when the pointer rests on it, and the line under the file type list.
    // How many of the user's apps a pack draws is checked in the window (ManageIconsTests).
    static void CountLines(Action<bool, string> check)
    {
        ArtCraftApps.UseCustom(new[] { "Blender" });
        Func<IEnumerable<string>, Dictionary<string, string>> art = keys => keys.ToDictionary(key => key, key => key + ".png");
        Func<bool, IEnumerable<string>, int, IEnumerable<string>, ThemeEntry> apps = (mine, own, others, added) => {
            ThemeIcon[] icons = own.Concat(added).Select(app => new ThemeIcon { Application = app, Path = app }).ToArray();
            return new ThemeEntry { Id = "Any/Pack", Managed = mine, Icons = icons, IconCount = icons.Length, BeyondIcons = art(Enumerable.Range(1, others).Select(number => "other" + number)) };
        };
        Func<string[], string[], string[], ThemeEntry> files = (types, all, others) => new ThemeEntry { Id = "Any/Pack", Managed = true, Icons = new ThemeIcon[0], FileIcons = art(types), UnlistedFileIcons = art(all), BeyondFileIcons = art(others) };
        Func<string, ThemeEntry, string> line = (name, pack) => (string)typeof(LauncherForm).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { pack });
        string[] none = new string[0], every = PackLibrary.Applications.Where(app => !ArtCraftApps.IsCustom(app)).Take(24).ToArray(), blender = { "blender" };
        string[] lines = new[] { apps(false, every, 90, none), apps(false, every, 89, blender), apps(false, every, 0, none), apps(true, every.Take(1), 0, none), apps(true, none, 1, none), apps(true, none, 2, blender), apps(true, none, 0, none), new ThemeEntry { IsDefault = true, Icons = new ThemeIcon[0] }, null }.Select(pack => line("PackDetails", pack))
            .Concat(new[] { files(new[] { ".pdf", ".psd" }, new[] { "PhotoCraft" }, none), files(none, new[] { "PhotoCraft", "ArtCraftLauncher" }, none), files(new[] { ".pdf" }, none, new[] { "krita", "gimp" }), files(none, none, new[] { "krita" }), files(none, blender, new[] { "krita" }), files(none, none, none), null }.Select(pack => line("FilePackDetails", pack))).ToArray();
        check(lines.SequenceEqual(new[] { "The pack has 24 icons for ArtCraft's apps and 90 for other apps.", "The pack has 24 icons for ArtCraft's apps and 90 for other apps.", "The pack has 24 icons for ArtCraft's apps.", "The pack has 1 icon for ArtCraft's apps.", "The pack has 1 icon for other apps.", "The pack has 3 icons for other apps.", null, null, null,
            "Icons for 2 file types", "Icons for other ArtCraft Launcher and PhotoCraft files", "An icon for 1 file type", "Icons for files of 1 other app", "Icons for files of 2 other apps", "Icons for 0 file types", "Original file icons from your installed apps." }),
            "A pack's tooltip counts its icons for ArtCraft's apps and for others, the added ones among those, and the line under the file type list the files it has art for (" + String.Join(" | ", lines.Select(said => said ?? "nothing")) + ")");
        ArtCraftApps.UseCustom(none);
    }

    // A ZIP has everything the pack has or is not written.
    static void WholeExports(string state, Action<bool, string> check)
    {
        ArtCraftApps.UseCustom(new string[0]);
        string art = Path.Combine(state, "whole art"), folder = Path.Combine(state, "whole zips"), zip = Path.Combine(folder, "Whole.zip"); Directory.CreateDirectory(folder);
        PackLibrary library = new PackLibrary(Path.Combine(state, "whole exports")); int color = 0;
        var files = new[] { "PhotoCraft", "blender", "krita", ".pdf", PackLibrary.UnlistedKey("krita") }.ToDictionary(key => key, key => Picture(Path.Combine(art, key.Replace("*", "files of ") + ".png"), Color.FromArgb(40 + 30 * color++, 20, 90)));
        Func<ThemeEntry> listed = () => library.VisibleThemes(new ThemeEntry[0]).Single();
        Func<ThemeEntry, Dictionary<string, string>> here = pack => pack.Icons.ToDictionary(icon => icon.Application, icon => icon.Path).Concat(pack.FileIcons).Concat(pack.BeyondIcons).Concat(pack.BeyondFileIcons.ToDictionary(item => PackLibrary.UnlistedKey(item.Key), item => item.Value)).ToDictionary(item => item.Key, item => item.Value);
        ThemeEntry whole = library.Save("Whole", files, null, "Ann"); library.Export(whole, zip); byte[] before = File.ReadAllBytes(zip);
        ThemeEntry received = new PackLibrary(Path.Combine(state, "whole received")).Import(zip);
        check(Same(Held(received), files) && Entries(zip).SequenceEqual(new[] { "Beyond/blender.png", "Beyond/krita.png", "FileTypes/krita-files.png", "FileTypes/pdf.png", "PhotoCraft.png", "bettericon-pack.json" }), "A ZIP has a pack's art for the apps that are not added here too (" + String.Join(", ", Entries(zip)) + ")");
        // Two images are lost of apps that are not added here, then one of ArtCraft's too, with one of the apps added.
        File.Delete(whole.BeyondIcons["blender"]); CutShort(whole.BeyondFileIcons["krita"]); ThemeEntry worn = listed();
        string[] left = worn.LeftOut.Select(item => item.Item + "|" + item.Kind + "|" + item.Key).ToArray(); const string several = "Nothing was exported. Images of this pack are missing or can't be read. Edit the pack to choose them again: ";
        string first = Refusal(() => library.Export(worn, zip, true)); File.Delete(whole.Icons.Single().Path); ArtCraftApps.UseCustom(new[] { "Blender" }); string second = Refusal(() => library.Export(listed(), zip, true)); ArtCraftApps.UseCustom(new string[0]);
        check(left.SequenceEqual(new[] { "blender|App|blender", "krita files|File|*krita" }) && worn.OffersAppIcons && first == several + "blender, krita files." && second == several + "PhotoCraft, Blender, krita files." && File.ReadAllBytes(zip).SequenceEqual(before) && Directory.GetFiles(folder).Length == 1,
            "A lost image of an app that is not added here is named with the others, stops the export before anything is written, and the earlier ZIP stays (" + String.Join(", ", left) + "; " + first + "; " + second + ")");
        // One is cleared, one stays lost, and then each gets an image again.
        worn = listed(); ThemeEntry fewer = library.Save("Whole", here(worn), worn.LibraryId, "Ann", worn.Lost.Where(item => item != "PhotoCraft").ToArray(), new[] { PackLibrary.UnlistedKey("krita"), "PhotoCraft" });
        string third = Refusal(() => library.Export(fewer, zip, true)); var again = here(fewer); again["blender"] = files["blender"]; ThemeEntry mended = library.Save("Whole", again, fewer.LibraryId, "Ann", fewer.Lost);
        library.Export(mended, zip, true);
        check(fewer.LeftOut.Select(item => item.Item).SequenceEqual(new[] { "blender" }) && third == "blender: " + PackLibrary.LostImage && mended.LeftOut.Length == 0 && Entries(zip).SequenceEqual(new[] { "Beyond/blender.png", "Beyond/krita.png", "FileTypes/pdf.png", "bettericon-pack.json" }),
            "Such an image can be cleared or chosen again, and then the pack is exported (" + third + "; " + String.Join(", ", Entries(zip)) + ")");
        // An image another program has open is not lost: the export says so, and there is nothing to choose again.
        byte[] earlier = File.ReadAllBytes(zip); string open; using (new FileStream(mended.BeyondIcons["krita"], FileMode.Open, FileAccess.Read, FileShare.None)) open = Refusal(() => library.Export(mended, zip, true));
        bool untouched = File.ReadAllBytes(zip).SequenceEqual(earlier); int marked = listed().LeftOut.Length; library.Export(mended, zip, true);
        check(open == "krita: Another program may have the image open. Close that program, then export again." && untouched && marked == 0 && listed().LeftOut.Length == 0, "An image that another program has open stops the export and is not taken for a lost one (" + open + ", " + marked + ")");
        // An image that is whole from outside and no picture all the same: only the export, which draws each, finds that out.
        byte[] odd = File.ReadAllBytes(mended.BeyondIcons["krita"]); odd[25] = 9; File.WriteAllBytes(mended.BeyondIcons["krita"], odd); int unnoticed = listed().LeftOut.Length; string fourth = Refusal(() => library.Export(mended, zip, true));
        check(unnoticed == 0 && fourth == "krita: " + PackLibrary.LostImage && listed().LeftOut.Select(item => item.Item).SequenceEqual(new[] { "krita" }) && !listed().BeyondIcons.ContainsKey("krita"), "What only the export finds to be no picture is left out from then on, so that it can be chosen again (" + fourth + ")");
        // What is read back from the disk must be what was meant to be there.
        byte[] one = File.ReadAllBytes(files["PhotoCraft"]), two = File.ReadAllBytes(files["blender"]), other = (byte[])two.Clone(); other[other.Length / 2] ^= 1; string made = Path.Combine(folder, "Made.zip");
        var meant = new Dictionary<string, byte[]> { { "PhotoCraft.png", one }, { "Beyond/blender.png", two } }; Func<string, bool> holds = path => (bool)Inside("Holds").Invoke(null, new object[] { path, meant });
        bool good = holds(Zipped(made, "PhotoCraft.png", one, "Beyond/blender.png", two)); byte[] cut = File.ReadAllBytes(made);
        bool[] bad = { holds(Zipped(made, "PhotoCraft.png", one)), holds(Zipped(made, "PhotoCraft.png", one, "Beyond/blender.png", two, "More.png", one)), holds(Zipped(made, "PhotoCraft.png", one, "Beyond/blender.png", other)), holds(Zipped(made, "PhotoCraft.png", one, "Beyond/blender.png", two.Take(200).ToArray())),
            holds(Zipped(made, "PhotoCraft.png", one, "PhotoCraft.png", one)), holds(Zipped(made, "PhotoCraft.png", one, "blender.png", two)) };
        File.WriteAllBytes(made, cut.Take(cut.Length - 40).ToArray()); bool shortened = holds(made);
        check(good && !bad.Any(held => held) && !shortened, "A ZIP that lacks a file, has another one or other bytes than the pack is not taken for the pack's (" + good + "; " + String.Join(", ", bad) + "; " + shortened + ")");
    }

    // Two added apps can have one name. Then the place of its program tells each apart, and what one has lost is not the other's.
    static void SameNames(string state, Action<bool, string> check)
    {
        Func<string, string, AddedApp> tool = (key, place) => new AddedApp { Key = key, Name = "Tool", Programs = new[] { new AddedProgram { Target = @"C:\Fixture\" + place + @"\tool.exe", Arguments = "" } } };
        ArtCraftApps.UseAdded(new[] { tool("tool", "One"), tool("toolalso2", "Two") });
        string art = Path.Combine(state, "same names art"), zip = Path.Combine(state, "Same names.zip"); int color = 0; PackLibrary library = new PackLibrary(Path.Combine(state, "same names"));
        ThemeEntry pack = library.Save("Tools", new[] { "PhotoCraft", "tool", "toolalso2", "*tool", "*toolalso2" }.ToDictionary(key => key, key => Picture(Path.Combine(art, key.Replace("*", "files of ") + ".png"), Color.FromArgb(40 + 30 * color++, 20, 90))), null, "Ann");
        Func<string, object[], System.Collections.IList> requests = (name, about) => (System.Collections.IList)typeof(LauncherForm).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, about);
        Func<object, string, string> part = (request, name) => (string)request.GetType().GetField(name).GetValue(request);
        Func<ThemeEntry, string[]> rows = shown => {
            using (PackEditor editor = new PackEditor(library, shown, true)) return ((DataGridView)typeof(PackEditor).GetField("grid", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(editor)).Rows.Cast<DataGridViewRow>()
                .Where(row => ((string)row.Tag).Contains("tool")).Select(row => row.Cells[0].Value + ": " + row.Cells[1].Value).ToArray();
        };
        string[] named = rows(pack), tiles = requests("PackRequests", new object[] { pack, null }).Cast<object>().Concat(requests("FileRequests", new object[] { pack }).Cast<object>()).Select(request => part(request, "Name")).ToArray();
        check(named.SequenceEqual(new[] { "Tool (One): tool.png", "Tool (Two): toolalso2.png", "Tool (One) files: tool-files.png", "Tool (Two) files: toolalso2-files.png" }) && tiles.SequenceEqual(new[] { "PhotoCraft", "Tool (One)", "Tool (Two)", "Tool (One)", "Tool (Two)" }) && ArtCraftApps.Custom.SequenceEqual(new[] { "Tool", "Tool" }),
            "The pack editor and the previews tell two added apps of one name apart by the place of their programs (" + String.Join(", ", named) + "; " + String.Join(", ", tiles) + ")");
        // The second one's icon can't be drawn, which only the preview finds out.
        System.Collections.IList drawn = requests("PackRequests", new object[] { pack, null }); for (int i = drawn.Count - 1; i >= 0; i--) if (!part(drawn[i], "Path").Contains("toolalso2")) drawn.RemoveAt(i);
        requests("LeaveOut", new object[] { pack, false, drawn }); string preview = String.Join(", ", pack.Lost) + "; " + String.Join(", ", pack.Icons.Select(icon => icon.Application));
        // Then that image is cut short, and the app's art for files is gone.
        CutShort(Path.Combine(library.Root, pack.LibraryId, Path.GetFileName(pack.Id), "toolalso2.png")); File.Delete(pack.UnlistedFileIcons["toolalso2"]); ThemeEntry worn = library.VisibleThemes(new ThemeEntry[0]).Single();
        Dictionary<string, string> files = ProjectFormat.Artwork(worn).Unlisted; string[] missing = rows(worn), left = worn.LeftOut.Select(item => item.Item).ToArray();
        ThemeEntry changed = library.ReplaceAppIcon(worn, "PhotoCraft", Path.Combine(art, "tool.png")); string refused = Refusal(() => library.Export(changed, zip));
        check(preview == "toolalso2; PhotoCraft, tool" && files.ContainsKey("tool") && files["tool"] == worn.UnlistedFileIcons["tool"] && missing.SequenceEqual(new[] { "Tool (One): tool.png", "Tool (Two): Missing or damaged", "Tool (One) files: tool-files.png", "Tool (Two) files: Missing or damaged" }) &&
            left.SequenceEqual(new[] { "Tool (Two)", "Tool (Two) files" }) && changed.Lost.SequenceEqual(new[] { "toolalso2", "*toolalso2" }) && refused == "Nothing was exported. Images of this pack are missing or can't be read. Edit the pack to choose them again: Tool (Two), Tool (Two) files." && !File.Exists(zip),
            "What one of them has lost is named as its own, stays in the pack when another icon is changed, and takes nothing from the other (" + preview + "; " + String.Join(", ", missing) + "; " + String.Join(", ", changed.Lost) + "; " + refused + ")");
    }

    // Whether two pictures look the same: their alpha, and their colors wherever anything shows.
    static bool Alike(byte[] one, byte[] other)
    {
        Func<byte[], int[]> pixels = bytes => {
            using (Bitmap bitmap = new Bitmap(new MemoryStream(bytes))) {
                BitmapData data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb); int[] all = new int[bitmap.Width * bitmap.Height + 1];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, all, 1, all.Length - 1); bitmap.UnlockBits(data); all[0] = bitmap.Width; return all;
            }
        };
        int[] a = pixels(one), b = pixels(other);
        return a.Length == b.Length && a[0] == b[0] && !Enumerable.Range(1, a.Length - 1).Any(i => a[i] != b[i] && ((a[i] ^ b[i]) >> 24 != 0 || a[i] >> 24 != 0));
    }
    static string Chunks(byte[] png)
    {
        List<string> names = new List<string>();
        for (int at = 8; at + 12 <= png.Length; at += 12 + (png[at] << 24 | png[at + 1] << 16 | png[at + 2] << 8 | png[at + 3])) names.Add(Encoding.ASCII.GetString(png, at + 4, 4));
        return String.Join(" ", names.Distinct());
    }
    // Windows writes the 114 WebP icons of the largest expanded pack as more PNG than a pack may hold.
    static void LargePacks(string state, Catalog catalog, Action<bool, string> check)
    {
        const string title = "The largest expanded pack fits in a personal pack, and looks as it did", rule = "Only a pack past the size limit has its images written again, and only the ones that keep their look";
        ThemeEntry published = catalog.Themes.FirstOrDefault(pack => pack.Id == "Craft-Icons-Zach/Cardboard Expanded"); ThemeIcon film = published == null ? null : published.Icons.FirstOrDefault(icon => icon.Application == "FilmCraft");
        string folder = film == null ? null : Path.GetDirectoryName(String.IsNullOrEmpty(film.PreviewPath) ? film.Path : film.PreviewPath);
        if (!WebpArtwork.SystemDecoderAvailable || folder == null || !File.Exists(Path.Combine(folder, "FilmCraft.webp"))) { Console.WriteLine("SKIP " + title + " (no system WebP decoder, or the pack is not here)"); Console.WriteLine("SKIP " + rule); return; }
        PackLibrary library = new PackLibrary(Path.Combine(state, "large packs")); const long limit = 128L * 1024 * 1024 - 16 * 1024;
        try {
            ThemeEntry pack = library.Import(folder); long size = Images(library.Root).Sum(file => new FileInfo(file).Length);
            Func<string, string, bool> kept = (stored, source) => { byte[] bytes = File.ReadAllBytes(stored); return Chunks(bytes) == "IHDR IDAT IEND" && Alike(bytes, WebpArtwork.ToPng(File.ReadAllBytes(source))); };
            bool alike = kept(pack.Icons.Single(icon => icon.Application == "FilmCraft").Path, Path.Combine(folder, "FilmCraft.webp")) && kept(pack.Icons.Single(icon => icon.Application == "ArtCraftLauncher").Path, Path.Combine(folder, "ArtCraft Launcher.webp"));
            ThemeEntry changed = library.ReplaceAppIcon(pack, "PhotoCraft", Picture(Path.Combine(state, "large art", "photo.png"), Color.Navy));
            check(pack.IconCount == 24 && pack.BeyondIcons.Count == 90 && pack.LeftOut.Length == 0 && pack.NotUsed.Length == 0 && size < limit && alike && changed.IconCount == 24 && changed.BeyondIcons.Count == 90,
                title + " (" + pack.IconCount + " + " + pack.BeyondIcons.Count + " icons, " + size + " of " + limit + " bytes, " + alike + ")");
        }
        finally { if (Directory.Exists(library.Root)) Directory.Delete(library.Root, true); }
        // The rule itself, on one picture that stands for many: a pack's file types can share theirs.
        Func<byte[], int, bool, Tuple<string, byte[]>> fit = (png, count, webp) => {
            var images = Enumerable.Range(0, count).ToDictionary(i => "Icon" + i, i => png); var types = images.Keys.ToDictionary(key => key, key => ".png"); string refusal = null;
            try { Inside("FitPack").Invoke(null, new object[] { images, types, new HashSet<byte[]>(webp ? new[] { png } : new byte[0][]) }); } catch (TargetInvocationException error) { refusal = error.InnerException.Message; }
            return Tuple.Create(refusal, images.Values.Distinct().Single());
        };
        byte[] drawn = WebpArtwork.ToPng(File.ReadAllBytes(Path.Combine(folder, "FilmCraft.webp"))), profile = drawn.Take(33).Concat(new byte[] { 0, 0, 0, 4, (byte)'i', (byte)'C', (byte)'C', (byte)'P', 1, 2, 3, 4, 0, 0, 0, 0 }).Concat(drawn.Skip(33)).ToArray(); int most = (int)(limit / drawn.Length);
        var under = fit(drawn, most, true); var over = fit(drawn, most + 1, true); var own = fit(drawn, most + 1, false); var colored = fit(profile, most + 1, false); var far = fit(drawn, most * 2, true);
        check(under.Item1 == null && ReferenceEquals(under.Item2, drawn) && over.Item1 == null && over.Item2.Length < drawn.Length && Chunks(over.Item2) == "IHDR IDAT IEND" && Alike(over.Item2, drawn) && own.Item1 == null && own.Item2.SequenceEqual(over.Item2) &&
            colored.Item1 != null && ReferenceEquals(colored.Item2, profile) && Regex.IsMatch(colored.Item1, @"^This pack takes 128\.\d MB, and a pack must be smaller than 128 MB to share as a ZIP\. Use fewer icons or smaller images\.\z") && Regex.IsMatch(far.Item1 ?? "", @"^This pack takes 2\d\d\.\d MB, "),
            rule + " (" + drawn.Length + " to " + over.Item2.Length + " bytes; " + colored.Item1 + " " + far.Item1 + ")");
    }
}

// BetterIcon's own files as a crash, a full disk or another program can leave them, and what the window makes of them: the
// settings, the list of personal packs, their images, and the files of downloaded packs.
static class SavedDataTests
{
    static object Field(LauncherForm form, string name) { return AppUpdateTests.Field(form, name); }
    static object Call(LauncherForm form, string name, params object[] arguments) { return AppUpdateTests.Call(form, name, arguments); }
    static string Status(LauncherForm form) { return ((Label)Field(form, "status")).Text; }
    internal static ComboBox List(LauncherForm form, bool files) { return (ComboBox)Field(form, files ? "fileThemes" : "themes"); }
    internal static ThemeEntry Listed(LauncherForm form, string id, bool files = false) { return List(form, files).Items.OfType<ThemeEntry>().FirstOrDefault(pack => pack.Id == id); }
    static string[] Tiles(LauncherForm form, bool files = false) { return ((ListView)Field(form, files ? "filePreview" : "packPreview")).Items.Cast<ListViewItem>().Select(item => item.Text).ToArray(); }
    static string Settings(FixtureConfig fixture) { return Path.Combine(fixture.StateDirectory, "tray-preferences.json"); }
    static string[] Damaged(FixtureConfig fixture) { return Directory.GetFiles(fixture.StateDirectory, "tray-preferences.damaged-*.json"); }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    internal static Task<bool> Idle(LauncherForm form) { return AppUpdateTests.Until(() => !(bool)Field(form, "busy") && ((Task)Field(form, "packLoadTask")).IsCompleted && ((Task)Field(form, "unusedArtwork")).IsCompleted, 60); }
    static Form Dialog(LauncherForm form) { return form.OwnedForms.FirstOrDefault(window => window.Visible && window.Modal); }
    static string Words(Control parent) { return String.Join(" ", parent.Controls.Cast<Control>().SelectMany(child => new[] { child is Label ? child.Text : null, Words(child) }).Where(text => !String.IsNullOrEmpty(text))); }
    // The message BetterIcon shows within that time, as title and text, or null. It is closed then, once its text was seen whole.
    internal static async Task<string> Told(LauncherForm form, double seconds)
    {
        if (!await AppUpdateTests.Until(() => Dialog(form) != null, seconds)) return null;
        Form dialog = Dialog(form); await Task.Delay(50);
        Label text = dialog.Controls[0].Controls.OfType<Label>().Single();
        bool whole = text.Height >= text.GetPreferredSize(new Size(text.Width, 0)).Height && Screen.FromControl(dialog).WorkingArea.Contains(dialog.Bounds);
        string told = (whole ? "" : "CUT OFF ") + dialog.Text + "|" + Words(dialog);
        dialog.DialogResult = DialogResult.OK; await AppUpdateTests.Until(() => !dialog.Visible, 10);
        return told;
    }
    // A window that was made and never opened. Closing it stops its timers, which would go on without it.
    static void Unopened(string source, FixtureConfig fixture, Action<LauncherForm> look)
    {
        using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset)) using (EventWaitHandle stop = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (LauncherForm form = new LauncherForm(source, fixture, true, show, stop)) {
            try { look(form); }
            finally { typeof(Form).GetMethod("OnFormClosed", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(form, new object[] { new FormClosedEventArgs(CloseReason.None) }); }
        }
    }
    internal static async Task<bool> Choose(LauncherForm form, string id, bool files = false)
    {
        ComboBox list = List(form, files); Task before = (Task)Field(form, "packLoadTask");
        list.GetType().GetMethod("ChooseItem").Invoke(list, new object[] { Listed(form, id, files) });
        await Task.Delay(30); await Idle(form);
        return Field(form, "packLoadTask") != before;
    }
    internal static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
        foreach (string folder in Directory.GetDirectories(from)) CopyFolder(folder, Path.Combine(to, Path.GetFileName(folder)));
    }
    static void CutShort(string path) { byte[] bytes = File.ReadAllBytes(path); File.WriteAllBytes(path, bytes.Take(bytes.Length / 2).ToArray()); }
    static string Picture(string path, Color color)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using (Bitmap bitmap = new Bitmap(48, 48)) { using (Graphics graphics = Graphics.FromImage(bitmap)) graphics.Clear(color); bitmap.Save(path, ImageFormat.Png); }
        return path;
    }
    // Whole from outside, and no picture all the same: its header names colors there are none of.
    static void Undrawable(string path)
    {
        byte[] bytes = File.ReadAllBytes(path); bytes[25] = 9; File.WriteAllBytes(path, bytes);
    }

    public static void Run(string root, string source, Action<bool, string> check)
    {
        DamagedSettings(root, source, check);
        PersonalPacks(root, source, check);
        Downloads(root, source, check);
        OtherApps(root, source, check);
    }

    // tray-preferences.json.
    static void DamagedSettings(string root, string source, Action<bool, string> check)
    {
        string key = @"Software\BetterIcon-Fixtures\saved-" + Guid.NewGuid().ToString("N"), run = key + @"\Run";
        Func<string> entry = () => { using (Microsoft.Win32.RegistryKey opened = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(run)) return opened == null ? null : opened.GetValue("BetterIcon") as string; };
        const string title = "BetterIcon started with new settings|";
        try {
            FixtureConfig fixture = AppUpdateTests.Fixture(root, "settings-damaged", null);
            fixture.LoginRunKey = run; fixture.LoginApprovedKey = key + @"\Approved"; fixture.SilentElevation = true;
            File.WriteAllText(Settings(fixture), AppUpdateTests.Json.Serialize(new Preferences { Theme = "Craft-Icons-Zach/Pop", AppliedTheme = "Craft-Icons-Zach/Pop", IconSize = 96, OpenAtLogin = false, AutoReapplyShared = false, CheckForUpdates = false, HiddenApps = new[] { "OldCraft" }, Hotkey = new HotkeySettings { Enabled = false } }));
            string whole = File.ReadAllText(Settings(fixture)), cut = whole.Substring(0, whole.Length / 2);
            File.WriteAllText(Settings(fixture), cut);
            // At login BetterIcon starts in the tray. It tells once its window is up, and once only.
            AppUpdateTests.Session(source, fixture, true, async form => {
                Preferences live = (Preferences)Field(form, "preferences");
                bool quiet = await Told(form, 0.5) == null && !form.Visible;
                string[] kept = Damaged(fixture); Preferences saved = AppUpdateTests.Saved(fixture);
                check(quiet && kept.Length == 1 && File.ReadAllText(kept[0]) == cut && saved.IconSize == 48 && saved.Theme != null, "Damaged settings are kept under another name before anything is written, and a start in the tray says nothing yet");
                check(entry() == null && saved.OpenAtLogin == false && saved.AutoReapplyShared == false && saved.CheckForUpdates == false && !live.CheckForUpdates && saved.AppliedTheme == "" && !(bool)Call(form, "AutomaticSharedReapply", false) && ReapplyTests.ExactEvents(fixture.StateDirectory, "Login entry written") == 0,
                    "With lost settings nothing that acts by itself is turned on: no login entry, no administrator pass, no check for a new version, and no pack for new shortcuts");
                form.ShowManager(); string told = await Told(form, 10) ?? "nothing";
                form.Hide(); await Task.Delay(50); form.ShowManager(); string again = await Told(form, 0.7);
                check(told.StartsWith(title, StringComparison.Ordinal) && told.Contains(Path.GetFileName(kept[0])) && told.Contains("Your own packs and the icons you applied stay as they are, and you can still restore the original icons.") && told.Contains("Open at login is as it was.") && again == null,
                    "The window then says once which file it was, that BetterIcon started with new settings and what is untouched (" + told + ")");
                check(live.Hotkey.Enabled && told.Contains("The shortcut that opens the Launcher is Ctrl+Alt+Shift+A again.") && told.Contains("BetterIcon no longer checks for its own updates or applies icons to shared shortcuts by itself. You can change all of this in Settings."),
                    "It also names the shortcut that is on again and what BetterIcon no longer does by itself");
                return false;
            });
            // Later starts have nothing to say. An entry that exists stays, and is taken for the user's choice.
            AppUpdateTests.Session(source, fixture, false, async form => {
                bool silent = await Told(form, 0.7) == null && Field(form, "settingsTrouble") == null && Damaged(fixture).Length == 1;
                Call(form, "ToggleOpenAtLogin"); string written = entry();
                check(silent && written != null && AppUpdateTests.Saved(fixture).OpenAtLogin == true, "The next start has nothing to say, and the choices made since are kept");
                return false;
            });
            string before = entry();
            List<string> wrong = new List<string>();
            foreach (string text in new[] { "", "{}", "[]", "null", "{\"HiddenApps\":\"x\",\"IconSize\":\"large\"}", "{\"Something\":1}" }) {
                int count = Damaged(fixture).Length;
                File.WriteAllText(Settings(fixture), text);
                Unopened(source, fixture, form => {
                    Call(form, "InitializeLoginItem");
                    Preferences live = (Preferences)Field(form, "preferences");
                    if ((string)Field(form, "settingsTrouble") != "Lost" || File.Exists(Settings(fixture)) || Damaged(fixture).Length != count + 1 || !Damaged(fixture).Any(file => File.ReadAllText(file) == text) || live.OpenAtLogin != true || entry() != before) wrong.Add("\"" + text + "\"");
                });
            }
            check(wrong.Count == 0, "An empty file, an empty object, anything else that holds no settings and a value of the wrong type count as damaged too, each kept under a name of its own, and Open at login follows the entry that exists (" + String.Join(", ", wrong) + ")");
            // The message waits for a click. Nothing waits for the message.
            foreach (string way in new[] { "ExitLauncher", "RequestExternalStop" }) {
                FixtureConfig leaving = AppUpdateTests.Fixture(root, "settings-" + way, null); File.WriteAllText(Settings(leaving), cut);
                AppUpdateTests.Session(source, leaving, false, async form => {
                    form.ShowManager(); bool open = await AppUpdateTests.Until(() => Dialog(form) != null, 15);
                    Call(form, way); bool closed = await AppUpdateTests.Until(() => form.IsDisposed, 10);
                    check(open && closed, (way == "ExitLauncher" ? "Exit closes BetterIcon" : "Setup can have BetterIcon closed") + " while that message is open");
                    return closed;
                });
            }

            // Settings another program has open are not damaged.
            FixtureConfig held = AppUpdateTests.Fixture(root, "settings-held", null); held.LoginRunKey = key + @"\Other"; held.LoginApprovedKey = key + @"\OtherApproved";
            File.WriteAllText(Settings(held), whole); byte[] bytes = File.ReadAllBytes(Settings(held));
            using (FileStream open = new FileStream(Settings(held), FileMode.Open, FileAccess.Read, FileShare.None)) AppUpdateTests.Session(source, held, false, async form => {
                string told = await Told(form, 10) ?? "nothing";
                open.Dispose();
                Call(form, "SavePreferences"); Call(form, "ToggleOpenAtLogin"); Call(form, "SaveLauncherChoice", "Changed."); string said = Status(form);
                check(told.StartsWith(title, StringComparison.Ordinal) && told.Contains("tray-preferences.json") && told.Contains("it saves no settings, doesn't check for its own updates, and Ctrl+Alt+Shift+A opens the Launcher.") && !((Preferences)Field(form, "preferences")).CheckForUpdates && said == "Changed. This could not be saved." && File.ReadAllBytes(Settings(held)).SequenceEqual(bytes) &&
                    Damaged(held).Length == 0 && Directory.GetFiles(held.StateDirectory, "*.tmp").Length == 0,
                    "Settings that another program has open are left alone: BetterIcon says so and saves none in that session, also once they are free (" + told + ")");
                return false;
            });
            FileStream moment = new FileStream(Settings(held), FileMode.Open, FileAccess.Read, FileShare.None);
            Thread release = new Thread(() => { Thread.Sleep(500); moment.Dispose(); }); release.Start();
            Unopened(source, held, form => {
                Preferences live = (Preferences)Field(form, "preferences");
                check(Field(form, "settingsTrouble") == null && live.IconSize == 96 && live.Theme == "Craft-Icons-Zach/Pop", "Settings that are in use for a moment only are read once they are free");
            });
            release.Join();
        }
        finally {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, false);
            const string fixtures = @"Software\BetterIcon-Fixtures"; bool empty;
            using (Microsoft.Win32.RegistryKey parent = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(fixtures)) empty = parent != null && parent.SubKeyCount == 0 && parent.ValueCount == 0;
            if (empty) Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(fixtures, false);
        }
    }

    // packs\library.json and the images beside it.
    static void PersonalPacks(string root, string source, Action<bool, string> check)
    {
        FixtureConfig fixture = AppUpdateTests.Fixture(root, "packs-damaged", null);
        foreach (string app in new[] { "PhotoCraft", "FilmCraft" }) File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(fixture.ShortcutDirectory[0], app + ".lnk"));
        string art = Path.Combine(root, "packs-damaged-art"), list = Path.Combine(fixture.StateDirectory, "packs", "library.json");
        PackLibrary library = new PackLibrary(Path.Combine(fixture.StateDirectory, "packs"));
        ThemeEntry mine = library.Save("Mine", new Dictionary<string, string> { { "PhotoCraft", Picture(Path.Combine(art, "photo.png"), Color.Red) }, { "FilmCraft", Picture(Path.Combine(art, "film.png"), Color.Lime) }, { "ArtCraftLauncher", Picture(Path.Combine(art, "launcher.png"), Color.Blue) },
            { ".pcraft", Picture(Path.Combine(art, "pcraft.png"), Color.Gray) }, { PackLibrary.UnlistedKey("PhotoCraft"), Path.Combine(art, "pcraft.png") } }, null, "Ann");
        ThemeEntry other = library.Save("Other", new Dictionary<string, string> { { "PhotoCraft", Path.Combine(art, "film.png") } }, null);
        Action<string> choose = id => File.WriteAllText(Settings(fixture), AppUpdateTests.Json.Serialize(new Preferences { Theme = id, AppliedTheme = "", FileTheme = id, IconSize = 48, Hotkey = new HotkeySettings { Enabled = false } }));
        Func<LauncherForm, string> folder = form => Path.Combine(library.Root, mine.LibraryId);
        string good = File.ReadAllText(list);

        // A damaged record, then a list that can't be read, each at a start.
        choose(mine.Id);
        var records = AppUpdateTests.Json.Deserialize<Dictionary<string, object>>(good);
        ((System.Collections.IEnumerable)records["Packs"]).Cast<Dictionary<string, object>>().Single(record => (string)record["Name"] == "Other")["Icons"] = 7;
        File.WriteAllText(list, AppUpdateTests.Json.Serialize(records));
        AppUpdateTests.Session(source, fixture, false, async form => {
            string told = await Told(form, 0.7);
            check(told == null && Listed(form, mine.Id) != null && List(form, false).SelectedItem == Listed(form, mine.Id) && List(form, false).Items.OfType<ThemeEntry>().Count(pack => pack.Managed) == 1 && List(form, false).Items.Count > 20 && ((Button)Field(form, "apply")).Enabled &&
                Status(form) == "A personal icon pack can't be read, so it is left out: Other. Its record stays as it is in library.json.", "One personal pack that can't be read leaves the window as it is without it, and the status line names it (" + Status(form) + ")");
            return false;
        });
        File.WriteAllText(list, good.Substring(0, good.Length / 2));
        AppUpdateTests.Session(source, fixture, false, async form => {
            string told = await Told(form, 10) ?? "nothing"; string[] kept = Directory.GetFiles(library.Root, "library.damaged-*.json");
            check(told.StartsWith("BetterIcon's list of your icon packs|", StringComparison.Ordinal) && kept.Length == 1 && told.Contains(Path.GetFileName(kept[0])) && Listed(form, mine.Id) != null && Listed(form, other.Id) != null && List(form, false).SelectedItem == Listed(form, mine.Id) &&
                List(form, true).SelectedItem == Listed(form, mine.Id, true) && AppUpdateTests.Saved(fixture).Theme == mine.Id, "A list that can't be read is made again at the start, with the chosen pack still chosen, and the window says so (" + told + ")");
            File.Delete(kept[0]);
            return false;
        });
        good = File.ReadAllText(list);
        // A list another program has open: the published packs are there meanwhile, and the choice stays.
        FileStream open = new FileStream(list, FileMode.Open, FileAccess.Read, FileShare.None);
        AppUpdateTests.Session(source, fixture, false, async form => {
            bool without = List(form, false).Items.Count > 20 && !List(form, false).Items.OfType<ThemeEntry>().Any(pack => pack.Managed); string said = Status(form); Preferences saved = AppUpdateTests.Saved(fixture);
            open.Dispose(); Call(form, "ReloadLibrary", new object[] { null }); await Task.Delay(20);
            check(without && said.Contains("library.json") && saved.Theme == mine.Id && saved.FileTheme == mine.Id && File.ReadAllText(list) == good && List(form, false).SelectedItem == Listed(form, mine.Id) && List(form, true).SelectedItem == Listed(form, mine.Id, true),
                "While another program has the list open the published packs are there, the chosen personal pack stays the saved choice, and it is back once the list is (" + said + ")");
            return false;
        });

        // An image that is gone, one that was cut short and one that only looks whole.
        File.Delete(mine.Icons.Single(icon => icon.Application == "PhotoCraft").Path); File.Delete(mine.UnlistedFileIcons["PhotoCraft"]); CutShort(mine.FileIcons[".pcraft"]); byte[] half = File.ReadAllBytes(mine.FileIcons[".pcraft"]); Undrawable(mine.Icons.Single(icon => icon.Application == "ArtCraftLauncher").Path);
        AppUpdateTests.Session(source, fixture, false, async form => {
            form.ShowManager(); ((TabControl)Field(form, "pages")).SelectedIndex = 1; Application.DoEvents();
            string said = Status(form); ThemeEntry worn = Listed(form, mine.Id);
            check(await Told(form, 0.5) == null && Tiles(form).SequenceEqual(new[] { "FilmCraft" }) && Details(form) == "An icon for 1 of your 2 apps" && Listed(form, other.Id) != null &&
                said == "Left out: PhotoCraft, ArtCraft Launcher. The image is missing or can't be read. Edit the pack to choose it again." && Tiles(form, true).Length == 0 && worn.OffersFileIcons,
                "A personal pack with images that are missing or can't be drawn shows its other icons and says which are left out and what to do (" + said + ")");
            object store = Field(form, "previewStore");
            using (Bitmap preview = (Bitmap)store.GetType().GetMethod("Load").Invoke(store, new object[] { worn, CancellationToken.None })) check(preview.Width == 64 && preview.GetPixel(32, 32).G > 200, "The preview beside the list shows the icons that are left");
            // The editor says which to choose again, names apps for people, and saves under their keys.
            PackEditor editor = null; DataGridView grid = null; Dictionary<string, string> chosen = null; const string still = "The image is missing or can't be read. Edit the pack to choose it again.";
            Func<Task> edit = async () => {
                form.BeginInvoke(new Action(() => Call(form, "EditPack", true, true)));
                await AppUpdateTests.Until(() => form.OwnedForms.OfType<PackEditor>().Any(), 20); editor = form.OwnedForms.OfType<PackEditor>().Single(); await Task.Delay(50); grid = Grid(editor);
                chosen = (Dictionary<string, string>)typeof(PackEditor).GetField("files", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(editor);
            };
            Func<Task<ThemeEntry>> save = async () => { PackEditor open2 = editor; ((Button)open2.AcceptButton).PerformClick(); await AppUpdateTests.Until(() => !open2.Visible, 20); await Idle(form); return (ThemeEntry)List(form, false).SelectedItem; };
            Func<string, DataGridViewRow> rowOf = tag => grid.Rows.Cast<DataGridViewRow>().Single(item => (string)item.Tag == tag);
            Func<string, string> row = tag => rowOf(tag).Cells[0].Value + "|" + rowOf(tag).Cells[1].Value;
            string everyOther = PackLibrary.UnlistedKey("PhotoCraft"); await edit();
            string[] rows = { row("PhotoCraft"), row("ArtCraftLauncher"), row("FilmCraft"), row("CraftAnything"), row(".pcraft"), row(everyOther) };
            check(rows.SequenceEqual(new[] { "PhotoCraft|Missing or damaged", "ArtCraft Launcher|Missing or damaged", "FilmCraft|FilmCraft.png", "Craft Anything|Not assigned", ".pcraft (PhotoCraft)|Missing or damaged", "Other PhotoCraft files|Missing or damaged" }) &&
                !grid.Rows.Cast<DataGridViewRow>().Any(item => (string)item.Tag == PackLibrary.UnlistedKey("FilmCraft")), "The editor names apps for people and says which images are to be chosen again, also an app's art for its other file types (" + String.Join(", ", rows) + ")");
            // What is typed, and the box, leave only the rows in sight that fit.
            TextBox find = (TextBox)editor.Controls.Find("PackEditorFind", true).Single(); CheckBox assigned = (CheckBox)editor.Controls.Find("PackEditorAssigned", true).Single(); Control nothing = editor.Controls.Find("PackEditorNone", true).Single(); int every = grid.Rows.Count;
            Func<string, bool, string> narrow = (text, only) => { find.Text = text; assigned.Checked = only; Application.DoEvents(); string[] fit = grid.Rows.Cast<DataGridViewRow>().Where(item => item.Visible).Select(item => (string)item.Tag).ToArray(); return nothing.Visible ? (grid.Visible ? "rows and " : "") + nothing.Text : !grid.Visible ? "nothing" : fit.Length == every ? "all" : String.Join(" ", fit); };
            string[] narrowed = { narrow("anything", false), narrow("craftanything", false), narrow(" .PCRAFT ", false), narrow("", true), narrow("launcher", true), narrow("anything", true), narrow("no such app", false), narrow("", false) };
            check(narrowed.SequenceEqual(new[] { "CraftAnything", "CraftAnything", ".pcraft", "ArtCraftLauncher FilmCraft PhotoCraft .pcraft " + everyOther, "ArtCraftLauncher", "No app or file type fits.", "No app or file type fits.", "all" }) && ShortcutScopeTests.Trouble(editor) == null,
                "Above the rows an app or a file type can be typed, and a box leaves only what has artwork, lost images too (" + String.Join(" | ", narrowed) + "; " + ShortcutScopeTests.Trouble(editor) + ")");
            Func<Keys, string> press = key => { Message down = Message.Create(editor.ActiveControl.Handle, 0x0100, new IntPtr((int)key), IntPtr.Zero); if (editor.ActiveControl.PreProcessControlMessage(ref down) != PreProcessControlState.MessageProcessed) SendMessage(down.HWnd, down.Msg, down.WParam, down.LParam); Application.DoEvents(); return (editor.Visible ? "" : "closed ") + (find.Focused ? "find" : grid.Focused ? (string)grid.CurrentRow.Tag + " " + grid.CurrentCell.ColumnIndex : "elsewhere") + " '" + find.Text + "'"; };
            editor.Activate(); find.Focus(); find.Text = "film"; string entered = press(Keys.Enter); find.Focus(); string down1 = press(Keys.Down); find.Focus(); string escaped = press(Keys.Escape);
            check(entered == "FilmCraft 2 'film'" && down1 == entered && escaped == "find ''", "Enter and the down arrow go from there to the first row that fits, Escape takes back what was typed, and the editor stays open (" + entered + " / " + down1 + " / " + escaped + ")");
            // Saved while only some of them are in sight, the pack has them all.
            narrow("film", true);
            chosen["PhotoCraft"] = Path.Combine(art, "photo.png"); chosen["ArtCraftLauncher"] = Path.Combine(art, "launcher.png");
            ThemeEntry mended = await save(); Func<ThemeEntry, string> home = pack => Path.Combine(library.Root, pack.Id.Substring(5).Replace('/', '\\'));
            check(mended.LibraryId == mine.LibraryId && mended.Id != mine.Id && Tiles(form).SequenceEqual(new[] { "ArtCraft Launcher", "FilmCraft", "PhotoCraft" }) && Status(form) == "Saved Mine. Left out: .pcraft, PhotoCraft files. " + still && Directory.Exists(home(mine)) &&
                Directory.GetDirectories(Path.Combine(library.Root, mine.LibraryId)).Length == 2 && File.ReadAllBytes(Path.Combine(home(mended), "FileTypes", "pcraft.png")).SequenceEqual(half) && List(form, true).SelectedItem == Listed(form, mended.Id, true),
                "Choosing some of them again mends those, the pack keeps and names the others, and while some are lost the artwork from before the edit stays (" + Status(form) + " " + String.Join(", ", Tiles(form)) + "; " + Directory.GetDirectories(Path.Combine(library.Root, mine.LibraryId)).Length + ")");
            // So does an app icon that is chosen in the window.
            await (Task)Call(form, "ChangeAppIcon", ((Catalog)Field(form, "catalog")).Apps.First(app => app.Application == "PhotoCraft"), Path.Combine(art, "film.png")); await Idle(form); ThemeEntry changed = (ThemeEntry)List(form, false).SelectedItem;
            check(changed.LibraryId == mine.LibraryId && changed.Id != mended.Id && changed.LeftOut.Select(item => item.Item).SequenceEqual(new[] { ".pcraft", "PhotoCraft files" }) && Status(form) == "Saved PhotoCraft icon in Mine. Left out: .pcraft, PhotoCraft files. " + still + " Choose Apply icons to change Windows shortcuts.",
                "Choose icon... keeps what the pack has lost as well, and the status line goes on naming it (" + Status(form) + ")");
            // The two that are left: one is cleared with its button, the other gets an image.
            await edit(); string[] second = { row("PhotoCraft"), row(".pcraft"), row(everyOther) };
            typeof(DataGridView).GetMethod("OnCellContentClick", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(grid, new object[] { new DataGridViewCellEventArgs(3, rowOf(".pcraft").Index) }); string after = row(".pcraft");
            chosen[everyOther] = Path.Combine(art, "pcraft.png"); mine = await save();
            int copies = Directory.GetDirectories(Path.Combine(library.Root, mine.LibraryId)).Length;
            check(second.SequenceEqual(new[] { "PhotoCraft|PhotoCraft.png", ".pcraft (PhotoCraft)|Missing or damaged", "Other PhotoCraft files|Missing or damaged" }) && after == ".pcraft (PhotoCraft)|Not assigned" && Status(form) == "Saved Mine." && mine.LeftOut.Length == 0 && mine.IconCount == 3 && copies == 1 &&
                !mine.FileIcons.ContainsKey(".pcraft") && mine.UnlistedFileIcons.Keys.SequenceEqual(new[] { "PhotoCraft" }) && !File.Exists(Path.Combine(home(mine), "FileTypes", "pcraft.png")), "A missing image can be cleared as well as chosen again, and then nothing is left out and the earlier artwork is gone (" + String.Join(", ", second) + "; " + after + "; " + Status(form) + ")");

            // The Launcher draws what the last Apply recorded. Damaged, it gives way to that pack's artwork as it is now, and
            // without the pack to the shortcut's own icon. BetterIcon's icon never stands there.
            Preferences live = (Preferences)Field(form, "preferences"); AppEntry photo = ((Catalog)Field(form, "catalog")).Apps.First(app => app.Application == "PhotoCraft");
            Func<string, string, string> drawn = (path, theme) => {
                live.AppliedTheme = theme; live.AppliedArtwork = new Dictionary<string, string> { { "PhotoCraft", path } }; Call(form, "RenderApps");
                object from = ((System.Collections.IList)Field(form, "appSources"))[((ListView)Field(form, "apps")).Items.Cast<LauncherTile>().Single(tile => tile.Entry.Application == "PhotoCraft").ImageIndex];
                return (string)from.GetType().GetField("Path").GetValue(from);
            };
            string png = Path.Combine(art, "applied.png"), webp = Path.Combine(art, "applied.webp"), nobody = "Craft-Icons-Nobody/Gone", now = mine.Icons.Single(icon => icon.Application == "PhotoCraft").Path;
            string own = Environment.ExpandEnvironmentVariables(String.IsNullOrWhiteSpace(photo.IconPath) ? photo.OriginalIconPath : photo.IconPath);
            File.Copy(Path.Combine(art, "photo.png"), png); File.WriteAllBytes(webp, Convert.FromBase64String(PackTests.LosslessWebP));
            bool asRecorded = drawn(png, nobody) == png && (!WebpArtwork.DecoderAvailable || drawn(webp, nobody) == webp); CutShort(png); CutShort(webp);
            string[] instead = { drawn(png, mine.Id), drawn(webp, mine.Id), drawn(png, nobody), drawn(webp, nobody) };
            check(asRecorded && instead.SequenceEqual(new[] { now, now, own, own }), "Damaged artwork of the last Apply gives way to the pack's artwork of now, and without the pack to the shortcut's own icon (" + String.Join(", ", instead.Select(Path.GetFileName)) + ")");

            // Artwork that something still refers to stays: the last Apply's own record, and the records of changed shortcuts.
            live.AppliedTheme = mine.Id; live.AppliedArtwork = mine.Icons.ToDictionary(icon => icon.Application, icon => icon.Path);
            Func<Task<ThemeEntry>> change = async () => { await (Task)Call(form, "ChangeAppIcon", photo, Path.Combine(art, "film.png")); await Idle(form); return (ThemeEntry)List(form, false).SelectedItem; };
            ThemeEntry next = await change(); bool applied = mine.Icons.All(icon => File.Exists(icon.Path)); string saved = Status(form);
            string manifest = Path.Combine(fixture.StateDirectory, "manifest.json");
            live.AppliedTheme = ""; live.AppliedArtwork = null; File.WriteAllText(manifest, "{\"Entries\":[{\"Theme\":\"" + next.Id.Substring(5) + "\"}]}");
            ThemeEntry third = await change(); bool recorded = next.Icons.All(icon => File.Exists(icon.Path)) && !mine.Icons.Any(icon => File.Exists(icon.Path));
            File.WriteAllText(manifest, "{\"Entries\":[");
            ThemeEntry fourth = await change(); bool unsure = next.Icons.Concat(third.Icons).All(icon => File.Exists(icon.Path));
            // So it does with a record that is whole and names no shortcuts at all.
            File.WriteAllText(manifest, "{}"); fourth = await change(); unsure &= next.Icons.Concat(third.Icons).All(icon => File.Exists(icon.Path));
            File.Delete(manifest);
            check(applied && recorded && unsure && saved == "Saved PhotoCraft icon in Mine. Choose Apply icons to change Windows shortcuts.", "Artwork the last Apply recorded or a record of changed shortcuts names stays, and all of it stays while a record can't be read (" + applied + ", " + recorded + ", " + unsure + ")");
            // A removed pack takes its artwork with it. What was kept for the records goes as well, now that nothing names it.
            Call(form, "HidePack", Listed(form, fourth.Id), "Pack removed."); await Idle(form);
            check(Status(form) == "Pack removed." && !Directory.Exists(Path.Combine(library.Root, mine.LibraryId)) && Listed(form, other.Id) != null && Directory.GetDirectories(library.Root).Length == 1 && File.Exists(other.Icons[0].Path), "Removing a personal pack deletes its artwork and no other pack's");
            return false;
        });
        // What an earlier version left behind goes some time after a start, but not while damaged settings lie beside the new ones,
        // or a record of changed shortcuts that somebody moved aside.
        ThemeEntry gone = library.Save("Gone", new Dictionary<string, string> { { "PhotoCraft", Path.Combine(art, "photo.png") } }, null); library.Remove(gone);
        fixture.PackSweepDelay = 50; bool held = true;
        foreach (string name in new[] { "tray-preferences.damaged-2026-01-01.json", "manifest.json.old" }) {
            string beside = Path.Combine(fixture.StateDirectory, name); File.WriteAllText(beside, "{");
            AppUpdateTests.Session(source, fixture, true, async form => { await AppUpdateTests.Until(() => (int)Field(form, "packSweeps") > 0, 20); await Idle(form); held &= File.Exists(gone.Icons[0].Path); return false; });
            File.Delete(beside);
        }
        AppUpdateTests.Session(source, fixture, true, async form => {
            await AppUpdateTests.Until(() => (int)Field(form, "packSweeps") > 0, 20); await Idle(form);
            check(held && !File.Exists(gone.Icons[0].Path) && File.Exists(other.Icons[0].Path), "The clean-up some time after a start deletes artwork that an earlier version left behind, and nothing while settings or records that lie beside the ones in use may name it");
            return false;
        });
    }
    static DataGridView Grid(Control parent) { return parent.Controls.OfType<DataGridView>().FirstOrDefault() ?? parent.Controls.Cast<Control>().Select(Grid).FirstOrDefault(found => found != null); }

    // Files of downloaded packs, with a folder in the place of GitHub. An empty one is being offline.
    static void Downloads(string root, string source, Action<bool, string> check)
    {
        const string pack = "Craft-Icons-RepairFixture/", worn = pack + "Worn", later = pack + "Later", fresh = pack + "New", soft = pack + "Soft", offline = "BetterIcon couldn't reach GitHub. Check your internet connection, then choose the pack again.";
        string prior = Environment.GetEnvironmentVariable("BETTERICON_PACK_SOURCE"), tree = Path.Combine(root, "repair-packs-source"), nowhere = Path.Combine(root, "repair-packs-nowhere");
        if (!Directory.Exists(tree)) { Console.WriteLine("SKIP Damaged downloads (Test-TrayUI.ps1 made no published pack fixtures)"); return; }
        FixtureConfig fixture = AppUpdateTests.Fixture(root, "downloads-damaged", null); string stand = Path.Combine(root, "downloads-stand"); ShortcutScopeTests.Stand(stand, source); source = stand;
        CopyFolder(Path.Combine(root, "repair-packs-state"), fixture.StateDirectory); Directory.CreateDirectory(nowhere);
        File.WriteAllText(Settings(fixture), AppUpdateTests.Json.Serialize(new Preferences { Theme = worn, FileTheme = worn, IconSize = 48, Hotkey = new HotkeySettings { Enabled = false } }));
        Func<string, string> stored = file => Directory.GetFiles(Path.Combine(fixture.StateDirectory, "downloads"), Path.GetFileName(file), SearchOption.AllDirectories).Single(path => path.Replace('\\', '/').EndsWith("/Craft-Icons-RepairFixture/" + file, StringComparison.Ordinal));
        Func<string, byte[]> published = file => File.ReadAllBytes(Path.Combine(tree, "Craft-Icons-RepairFixture", file.Replace('/', '\\')));
        CutShort(stored("Worn/PhotoCraft.png")); CutShort(stored("Worn/FileTypes/pcraft.png"));
        // Only the damaged files are to be had: a repair that asked for another one would fail.
        string offered = Path.Combine(root, "repair-packs-offered");
        foreach (string file in new[] { "Worn/PhotoCraft.png", "Worn/ArtCraftLauncher.png", "Worn/FileTypes/pcraft.png", "Later/PhotoCraft.png" }) { string path = Path.Combine(offered, "Craft-Icons-RepairFixture", file.Replace('/', '\\')); Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllBytes(path, published(file)); }
        const string repair = "Left out: PhotoCraft. The PNG file is damaged or incomplete. Choose the pack again while online to repair it.";
        try {
            Environment.SetEnvironmentVariable("BETTERICON_PACK_SOURCE", nowhere);
            AppUpdateTests.Session(source, fixture, false, async form => {
                form.ShowManager(); ((TabControl)Field(form, "pages")).SelectedIndex = 1; Application.DoEvents();
                List<string> said = new List<string>(); ((Label)Field(form, "status")).TextChanged += delegate { said.Add(Status(form)); };
                string start = Status(form); string[] left = Tiles(form), files = Tiles(form, true);
                check(start == repair && left.SequenceEqual(new[] { "ArtCraft Launcher", "FilmCraft" }) && files.SequenceEqual(new[] { ".psd" }) && Listed(form, worn).Downloaded, "A damaged file of a downloaded pack leaves out its item alone, and the status line says how to repair it (" + start + ")");
                bool asked = await Choose(form, worn);
                check(asked && said.Contains("Repairing Worn / RepairFixture...") && Status(form) == repair && await Told(form, 0.3) == null && Tiles(form).SequenceEqual(left) && Tiles(form, true).SequenceEqual(files),
                    "Choosing the pack again offline keeps its other icons and says the same, without a message box (" + String.Join(" | ", said) + ")");
                // Online it can fail too. Then the reason is said, and nothing about being online.
                Func<string, string> told = advice => "Left out: PhotoCraft. " + advice;
                string[] failed = new string[3]; Environment.SetEnvironmentVariable("BETTERICON_PACK_SOURCE", offered);
                using (new FileStream(stored("Worn/PhotoCraft.png"), FileMode.Open, FileAccess.Read, FileShare.Read)) { await Choose(form, worn); failed[0] = Status(form); }
                string changed = Path.Combine(root, "repair-packs-changed"); CopyFolder(offered, changed); File.WriteAllBytes(Path.Combine(changed, "Craft-Icons-RepairFixture", "Worn", "PhotoCraft.png"), published("Worn/ArtCraftLauncher.png"));
                Environment.SetEnvironmentVariable("BETTERICON_PACK_SOURCE", changed); await Choose(form, worn); failed[1] = Status(form);
                Environment.SetEnvironmentVariable("BETTERICON_PACK_SOURCE", nowhere); await Choose(form, worn); failed[2] = Status(form);
                check(failed.SequenceEqual(new[] { told("Couldn't repair it: another program may have one of its files open. Choose the pack again to retry."), told("Couldn't repair it: its artwork didn't match the published checksum. Choose the pack again to retry."), told("The PNG file is damaged or incomplete. Choose the pack again while online to repair it.") }) &&
                    Tiles(form).SequenceEqual(left) && await Told(form, 0.3) == null, "A repair that fails while online says why, and only a missing connection asks for one (" + String.Join(" | ", failed) + ")");
                Environment.SetEnvironmentVariable("BETTERICON_PACK_SOURCE", offered);
                asked = await Choose(form, worn);
                check(asked && File.ReadAllBytes(stored("Worn/PhotoCraft.png")).SequenceEqual(published("Worn/PhotoCraft.png")) && File.ReadAllBytes(stored("Worn/FileTypes/pcraft.png")).SequenceEqual(published("Worn/FileTypes/pcraft.png")) &&
                    Tiles(form).SequenceEqual(new[] { "ArtCraft Launcher", "FilmCraft", "PhotoCraft" }) && Tiles(form, true).SequenceEqual(new[] { ".pcraft", ".psd" }) && Status(form) == "" && !await Choose(form, worn),
                    "Choosing it again online fetches the damaged files and no others, both lists show the whole pack, and choosing it once more has nothing to do (" + Status(form) + ")");
                // What Remove asks of a downloaded pack: which of the two is meant, and of the one in use only whether it leaves the list.
                Preferences live = (Preferences)Field(form, "preferences"); string inUse = live.AppliedTheme;
                Func<Task<string>> asks = async () => {
                    string words = null; await Handled(form, () => (Task)Call(form, "RemovePack", Listed(form, worn)), dialog => { words = dialog.Text + " | " + Words(dialog) + " | " + String.Join(", ", dialog.Controls[0].Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>().Select(button => button.Text).Reverse()); });
                    return words;
                };
                live.AppliedTheme = worn; string using1 = await asks(); live.AppliedTheme = ThemeEntry.DefaultThemeId; string both = await asks(); live.AppliedTheme = inUse;
                check(using1 == "Remove Worn? | Worn is in use. BetterIcon keeps its files to put your icons back after app updates, so its local copy can't be cleared. Apply another pack or restore the original icons first. You can still take it off the list; its files stay. It leaves both the app and the file type list. | Remove from list, Cancel" &&
                    both == "Remove Worn? | Clear local copy deletes its downloaded files. The pack stays in the list and downloads again when you choose it. Remove from list deletes them too and takes the pack off the list until you choose Show again in Settings. Icons you applied stay as they are. The pack is in both the app and the file type list. | Clear local copy, Remove from list, Cancel",
                    "The window before a pack is removed is named for the pack, and of the one in use it says that, as the list does (" + using1 + " // " + both + ")");
                return false;
            });
            // A pack that is here with an update it can't get, one that is not here, and a file that only looks whole.
            CopyFolder(Path.Combine(root, "repair-packs-state"), fixture.StateDirectory); Undrawable(stored("Worn/ArtCraftLauncher.png"));
            File.WriteAllText(Settings(fixture), AppUpdateTests.Json.Serialize(new Preferences { Theme = ThemeEntry.DefaultThemeId, IconSize = 48, Hotkey = new HotkeySettings { Enabled = false } }));
            foreach (string copy in Directory.GetDirectories(Path.Combine(fixture.StateDirectory, "downloads"))) if (Directory.GetFiles(copy, "PhotoCraft.png", SearchOption.AllDirectories).Any(path => path.Contains("Later") && File.ReadAllBytes(path).SequenceEqual(published("Later/PhotoCraft.png")))) Directory.Delete(copy, true);
            Environment.SetEnvironmentVariable("BETTERICON_PACK_SOURCE", nowhere);
            AppUpdateTests.Session(source, fixture, false, async form => {
                form.ShowManager(); ((TabControl)Field(form, "pages")).SelectedIndex = 1; Application.DoEvents();
                ThemeEntry older = Listed(form, later); bool offers = older != null && older.UpdateAvailable && !older.NeedsDownload;
                await Choose(form, later);
                check(offers && await Told(form, 0.3) == null && List(form, false).SelectedItem == Listed(form, later) && AppUpdateTests.Saved(fixture).Theme == later && Tiles(form).SequenceEqual(new[] { "FilmCraft", "PhotoCraft" }) && Listed(form, later).UpdateAvailable &&
                    Status(form) == "Couldn't update Later / RepairFixture: " + offline + " The copy on this PC is shown.", "Offline, a pack with an update is chosen as it is on this PC, and the status line says that the update couldn't be downloaded (" + Status(form) + ")");
                // The same pack with an icon that was damaged as well: the line says both, and takes a second line for it.
                string cutFile = Listed(form, later).Icons.First(icon => icon.Application == "PhotoCraft").Path; byte[] good = File.ReadAllBytes(cutFile); CutShort(cutFile);
                Label line = (Label)Field(form, "status"); int oneLine = line.Font.Height + 10;
                await Choose(form, ThemeEntry.DefaultThemeId); int shortLine = line.Height; await Choose(form, later);
                string both = Status(form); bool fits = TextRenderer.MeasureText(both, line.Font, new Size(line.Width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height <= line.Height;
                check(both == "Couldn't update Later / RepairFixture: " + offline + " The copy on this PC is shown. Left out: PhotoCraft. The PNG file is damaged or incomplete." && shortLine == oneLine && line.Height > oneLine,
                    "With an icon that is damaged too the status line says both, on two lines (" + both + ", " + shortLine + ", " + line.Height + ", " + fits + ")");
                File.WriteAllBytes(cutFile, good); await Choose(form, ThemeEntry.DefaultThemeId); await Choose(form, later);
                Task chooses = null; form.BeginInvoke(new Action(() => { chooses = Choose(form, fresh); }));
                string window = await Told(form, 0.5); await AppUpdateTests.Until(() => chooses != null && chooses.IsCompleted, 60); await Idle(form); window = window ?? await Told(form, 0.3); string told = Status(form);
                check(window == null && told == "Couldn't download New / RepairFixture: " + offline && List(form, false).SelectedItem == Listed(form, later) && AppUpdateTests.Saved(fixture).Theme == later && Listed(form, fresh).NeedsDownload,
                    "Offline, a pack that is not on this PC says on the line alone what failed and what to do, and the earlier choice is back (" + (window ?? "no window") + "; " + told + ")");
                Environment.SetEnvironmentVariable("BETTERICON_PACK_SOURCE", offered);
                await Choose(form, later);
                check(!Listed(form, later).UpdateAvailable && File.ReadAllBytes(stored("Later/PhotoCraft.png")).SequenceEqual(published("Later/PhotoCraft.png")) && Status(form) == "", "Chosen again online, it gets its update, and there is nothing more to say of it (" + Status(form) + ")");
                List<string> said = new List<string>(); ((Label)Field(form, "status")).TextChanged += delegate { said.Add(Status(form)); };
                await Choose(form, worn);
                check(said.Contains("Repairing Worn / RepairFixture...") && File.ReadAllBytes(stored("Worn/ArtCraftLauncher.png")).SequenceEqual(published("Worn/ArtCraftLauncher.png")) && Tiles(form).Length == 3 && Status(form) == "",
                    "A damaged file that looks whole from outside is found when it is drawn, and repaired in the same go (" + String.Join(" | ", said) + ")");
                // The pack that was not on this PC, with an icon changed right after its download.
                Environment.SetEnvironmentVariable("BETTERICON_PACK_SOURCE", tree); await Choose(form, fresh); string has = Details(form), mine = Picture(Path.Combine(root, "own photo.png"), Color.Red);
                await (Task)Call(form, "ChangeAppIcon", new AppEntry { Application = "PhotoCraft" }, mine); await Idle(form); ThemeEntry copy = (ThemeEntry)List(form, false).SelectedItem;
                Func<Dictionary<string, string>, string, string, bool> kept = (icons, app, file) => icons.Count == 1 && icons.ContainsKey(app) && File.ReadAllBytes(icons[app]).SequenceEqual(published(file));
                check(has == "2 icons" && copy.Name == "New custom" && File.ReadAllBytes(copy.Icons.Single().Path).SequenceEqual(File.ReadAllBytes(mine)) && kept(copy.BeyondIcons, "blender", "New/Beyond/Blender.png") && kept(copy.BeyondFileIcons, "krita", "New/FileTypes/Krita-files.png"),
                    "A copy of a pack made right after its download has the pack's art for apps that are not added here (" + has + "; " + Details(form) + ")");
                // Files that can't be drawn any more, though their length and time are the same, tell whether any is read a second time.
                if (WebpArtwork.Decoder == null) { Console.WriteLine("SKIP The preview of a pack that was just downloaded (nothing here reads WebP)"); return false; }
                await (Task)Call(form, "DownloadTheme", Listed(form, soft), false); string[] files = Listed(form, soft).Icons.Select(icon => icon.Path).ToArray();
                foreach (string file in files) { DateTime time = File.GetLastWriteTimeUtc(file); File.WriteAllBytes(file, new byte[new FileInfo(file).Length]); File.SetLastWriteTimeUtc(file, time); }
                await Choose(form, soft); Func<Bitmap, string> middle = image => image.GetPixel(image.Width / 2, image.Height / 2).Name; string drawn = String.Join(" ", ((List<Bitmap>)Field(form, "packArtwork")).Select(middle)), whole;
                using (Bitmap picture = WebpArtwork.Decode(published("Soft/PhotoCraft.webp"))) whole = middle(picture);
                check(files.Length == 2 && Tiles(form).SequenceEqual(new[] { "FilmCraft", "PhotoCraft" }) && drawn == whole + " " + whole, "The preview of a pack that was just downloaded has the pictures which the checks of its files decoded, and reads none again (" + String.Join(", ", Tiles(form)) + ": " + drawn + ", " + whole + "; " + Status(form) + ")");
                return false;
            });
            // A personal copy of the pack made while its damaged files are not repaired yet.
            CopyFolder(Path.Combine(root, "repair-packs-state"), fixture.StateDirectory); CutShort(stored("Worn/PhotoCraft.png")); CutShort(stored("Worn/FileTypes/pcraft.png"));
            File.WriteAllText(Settings(fixture), AppUpdateTests.Json.Serialize(new Preferences { Theme = worn, FileTheme = worn, IconSize = 48, Hotkey = new HotkeySettings { Enabled = false } }));
            Environment.SetEnvironmentVariable("BETTERICON_PACK_SOURCE", nowhere);
            AppUpdateTests.Session(source, fixture, false, async form => {
                form.ShowManager(); ((TabControl)Field(form, "pages")).SelectedIndex = 1; Application.DoEvents();
                string own = Path.Combine(root, "own film.png"); using (Bitmap bitmap = new Bitmap(32, 32)) bitmap.Save(own, ImageFormat.Png);
                await (Task)Call(form, "ChangeAppIcon", new AppEntry { Application = "FilmCraft" }, own); await Idle(form);
                check(Status(form) == "Saved FilmCraft icon in Worn custom. Not in it: PhotoCraft, .pcraft. The PNG file is damaged or incomplete. Choose Apply icons to change Windows shortcuts.",
                    "A personal copy of a pack with damaged files says what it has no artwork for (" + Status(form) + ")");
                return false;
            });
        }
        finally { Environment.SetEnvironmentVariable("BETTERICON_PACK_SOURCE", prior); }
        string started = ShortcutScopeTests.Started(stand); check(started == "Catalog, Catalog, Catalog", "Of all this only the three starts needed a worker, to read the packs (" + started + ")");
    }

    // ---- Packs with art for apps that are not added here ------------------------------------------------------------------
    static ThemeEntry Mine(LauncherForm form, string name, bool files = false) { return List(form, files).Items.OfType<ThemeEntry>().FirstOrDefault(pack => pack.Managed && pack.Name == name); }
    // The sentence in the place of a pack's preview, or null while that shows icons.
    static Label Note(LauncherForm form, bool files = false)
    {
        Label note = ((Control)Field(form, files ? "filePreview" : "packPreview")).Controls.OfType<Label>().FirstOrDefault();
        return note == null || !note.Visible ? null : note;
    }
    static string Noted(LauncherForm form, bool files = false) { Label note = Note(form, files); return note == null ? "none" : note.Text; }
    internal static string Details(LauncherForm form, bool files = false) { return ((Label)Field(form, files ? "filePackDetails" : "packDetails")).Text; }
    static void Shortcut(string path, string target)
    {
        object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")), link = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
        link.GetType().InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { target }); link.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
        System.Runtime.InteropServices.Marshal.FinalReleaseComObject(link); System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
    }
    // Does a step that opens one window, looks at it and cancels it.
    static async Task Handled(LauncherForm form, Func<Task> action, Action<Form> look)
    {
        Task work = null; bool seen = false; form.BeginInvoke(new Action(() => { work = action(); }));
        for (DateTime end = DateTime.UtcNow.AddSeconds(60); (work == null || !work.IsCompleted) && DateTime.UtcNow < end; await Task.Delay(30)) { Form dialog = Dialog(form); if (dialog == null || seen) continue; seen = true; look(dialog); dialog.DialogResult = DialogResult.Cancel; }
        await work; await Idle(form);
    }
    // Does a step and answers what it asks on the way, all with yes or all with no. The words of each question by its title.
    static Task<Dictionary<string, string>> Answered(LauncherForm form, Func<Task> action, bool yes) { return Answered(form, action, title => yes); }
    static async Task<Dictionary<string, string>> Answered(LauncherForm form, Func<Task> action, Func<string, bool> yes)
    {
        var asked = new Dictionary<string, string>(); Task work = null; form.BeginInvoke(new Action(() => { work = action(); }));
        for (DateTime end = DateTime.UtcNow.AddSeconds(90); (work == null || !work.IsCompleted) && DateTime.UtcNow < end; await Task.Delay(30)) {
            Form dialog = Dialog(form); if (dialog == null) continue;
            asked[dialog.Text] = Words(dialog); dialog.DialogResult = yes(dialog.Text) ? DialogResult.OK : DialogResult.Cancel; await AppUpdateTests.Until(() => !dialog.Visible, 10);
        }
        if (work == null || !work.IsCompleted) throw new Exception("A step did not end (" + String.Join(", ", asked.Keys) + ").");
        // The apps may still be read after one was removed.
        await work; await AppUpdateTests.Until(() => !QueueTests.Looks(form), 60); await Idle(form); return asked;
    }
    static void OtherApps(string root, string source, Action<bool, string> check)
    {
        FixtureConfig fixture = AppUpdateTests.Fixture(root, "other-apps", null);
        string links = fixture.ShortcutDirectory[0], art = Path.Combine(root, "other-apps-art"), program = Path.Combine(art, "program", "blender.exe"), classes = null, picture = Picture(Path.Combine(art, "picture.png"), Color.Orange); const string pop = "Craft-Icons-Zach/Pop";
        File.Copy(Path.Combine(root, "PhotoCraft.lnk"), Path.Combine(links, "PhotoCraft.lnk"));
        // Blender is on this PC and is not added. Its shortcut starts a program of its own, which nothing here opens.
        Directory.CreateDirectory(Path.GetDirectoryName(program)); File.Copy(Path.Combine(root, "LaunchProbe.exe"), program); Shortcut(Path.Combine(links, "Blender.lnk"), program);
        string second = Path.Combine(art, "program", "inkscape.exe"); File.Copy(program, second); Shortcut(Path.Combine(links, "Inkscape.lnk"), second);
        foreach (string file in new[] { "Halves/Beyond/Blender.png", "Halves/FileTypes/Inkscape-files.png", "Rest/Beyond/Krita.png", "Rest/FileTypes/Blender-files.png", "Solo/Beyond/Blender.png", "Painter/Beyond/Krita.png", "Blend files/FileTypes/Blender-files.png", "Mixed/PhotoCraft.png", "Mixed/Blender.png", "Both/Beyond/Blender.png", "Both/Beyond/Krita.png", "Both/FileTypes/Krita-files.png", "Drawn/PhotoCraft.png", "Drawn/FileTypes/Blender-files.png" }) Picture(Path.Combine(art, file), Color.Orange);
        File.WriteAllText(Settings(fixture), AppUpdateTests.Json.Serialize(new Preferences { Theme = pop, AppliedTheme = "", IconSize = 48, Hotkey = new HotkeySettings { Enabled = false } }));
        try {
            AppUpdateTests.Session(source, fixture, false, async form => {
                form.ShowManager(); ((TabControl)Field(form, "pages")).SelectedIndex = 1; Application.DoEvents();
                Preferences live = (Preferences)Field(form, "preferences"); PackLibrary library = (PackLibrary)Field(form, "library"); Button applyFiles = (Button)Field(form, "applyFiles"); ListView grid = (ListView)Field(form, "packPreview");
                Func<string> chosen = () => ((ThemeEntry)List(form, false).SelectedItem).Name + ", " + (List(form, true).SelectedItem is ThemeEntry ? ((ThemeEntry)List(form, true).SelectedItem).Name : "none");
                Func<string, Task<string>> import = async name => { await (Task)Call(form, "ImportPackFrom", Path.Combine(art, name)); await Idle(form); return Status(form); };
                Func<string, string> lists = name => (Mine(form, name) == null ? "" : "apps ") + (Mine(form, name, true) == null ? "" : "files");

                // Icons beyond ArtCraft are off, as every copy starts.
                string off = await import("Solo"), kept = chosen(), listed = lists("Solo"); await Choose(form, Mine(form, "Solo").Id); string offLoaded = Status(form), offNote = Noted(form), offDetails = Details(form);
                var none = await Answered(form, () => (Task)Call(form, "ApplyTheme"), true); const string turnOn = " an icon for Blender. Turn on icons beyond ArtCraft in Settings to use it.";
                check(off == "Saved Solo. It has" + turnOn && kept == "Pop, none" && listed == "apps " && offLoaded == offNote && offNote == "This pack has" + turnOn && offDetails == "" && none.Count == 0 && Status(form) == offNote,
                    "A pack with an icon for another app alone is listed for apps, leaves the chosen packs as they are when it is imported, and says what it has and that the setting is off (" + String.Join(" | ", off, kept, listed, offLoaded, offNote, offDetails, Status(form)) + ")");

                // On: the sentence stands where the icons would, and is read out with the grid.
                await (Task)Call(form, "ToggleBeyond"); await Idle(form); Label note = Note(form); const string offer = " an icon for Blender, which isn't one of your apps yet. Choose ";
                Size room = note == null ? Size.Empty : new Size(note.Width - note.Padding.Horizontal, note.Height - note.Padding.Vertical);
                check(chosen() == "Solo, none" && Noted(form) == "This pack has" + offer + "Apply icons to add it." && Tiles(form).Length == 0 && note.Parent == grid && note.Size == grid.ClientSize && note.BackColor.ToArgb() == grid.BackColor.ToArgb() && AppAppearance.Contrast(note.ForeColor, note.BackColor) >= 4.5 &&
                    TextRenderer.MeasureText(note.Text, note.Font, new Size(room.Width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height <= room.Height && grid.AccessibleDescription == note.Text,
                    "Turned on, the chosen pack says in its preview's place which app it is for and that Apply icons adds it, in full and readable (" + Noted(form) + ", " + room + ")");
                object store = Field(form, "previewStore"); Func<ThemeEntry, bool, string> hovered = (pack, files) => {
                    using (Bitmap preview = (Bitmap)store.GetType().GetMethod(files ? "LoadFiles" : "Load").Invoke(store, new object[] { pack, CancellationToken.None })) return preview == null ? "nothing" : preview.Width + " " + (preview.GetPixel(preview.Width / 2, 32).R > 200);
                };
                await Choose(form, pop); string without = Noted(form) + (grid.AccessibleDescription ?? "");
                string again = await import("Blend files"), painter = await import("Painter"), both = await import("Both"), halves = await import("Halves"), rest = await import("Rest"); kept = chosen(); string kinds = String.Join(",", new[] { "Blend files", "Painter", "Both" }.Select(lists)); string mixed = await import("Mixed");
                check(without == "none" && again == "Saved Blend files. It has artwork for the files of Blender, which isn't one of your apps yet. Choose the pack and Apply file icons to add it." && painter == "Saved Painter. It has an icon for krita, which isn't on this PC." &&
                    both == "Saved Both. It has artwork for Blender, which isn't one of your apps yet. Choose the pack and Apply icons to add it." && kept == "Pop, none" && kinds == "files,apps ,apps files" &&
                    halves == "Saved Halves. It has artwork for Blender, which isn't one of your apps yet. Choose the pack and Apply icons to add it." && rest == "Saved Rest. It has artwork for the files of Blender, which isn't one of your apps yet. Choose the pack and Apply file icons to add it.",
                    "What an import says goes by what the pack has and by whether the app is on this PC, by the name it has here, and names the Apply that adds it (" + String.Join(" | ", without, again, painter, both, halves, rest, kept, kinds) + ")");
                string icons = hovered(Mine(form, "Solo"), false), forFiles = hovered(Mine(form, "Blend files", true), true);
                check(icons == "64 True" && forFiles == "64 True", "The preview beside the lists shows what such a pack has for those apps (" + icons + ", " + forFiles + ")");
                check(mixed == "Saved Mixed. Not used: Blender.png. Icons for other apps go in a folder named Beyond." && chosen() == "Mixed, none" && Details(form) == "An icon for your app" && Noted(form) == "none", "A pack for an app that is here is chosen as ever, and the status line names what the import did not use (" + mixed + ", " + chosen() + ")");

                // With nothing to offer, Apply asks nothing and says why.
                await Choose(form, Mine(form, "Painter").Id); none = await Answered(form, () => (Task)Call(form, "ApplyTheme"), true); string absent = Status(form); string[] apps = live.CustomApps;
                live.CustomApps = Enumerable.Range(1, ArtCraftApps.MoreCustom).Select(number => "App " + number).ToArray(); string full = (string)Call(form, "OtherAppsText", Mine(form, "Solo"), false, "It has"); live.CustomApps = apps;
                await Choose(form, Mine(form, "Solo").Id); var declined = await Answered(form, () => (Task)Call(form, "ApplyTheme"), false); const string inSettings = "This pack has an icon for Blender, which isn't one of your apps. Add it in Settings, under Beyond ArtCraft.";
                check(none.Count == 0 && absent == "This pack has an icon for krita, which isn't on this PC." && full == "It has an icon for Blender. BetterIcon keeps up to 500 added apps. Remove one first." && declined.Keys.SequenceEqual(new[] { BeyondTexts.OfferTitle }) && Status(form) == inSettings && Noted(form) == inSettings && live.CustomApps.Length == 0,
                    "Apply offers the app once, and otherwise says that it is not on this PC, that 500 apps are added, or where to add it (" + String.Join(" | ", absent, full, Status(form), Noted(form)) + ")");
                ((HashSet<string>)Field(form, "declinedBeyond")).Clear();
                // Krita is installed since the apps were read, and the watcher of the folder sees its shortcut. This copy does no background work, so the check starts that watcher.
                string[] read = (string[])Field(form, "shortcutFiles"); Call(form, "AddWatcher", links);
                string krita = Path.Combine(art, "program", "krita.exe"), kritaLink = Path.Combine(links, "Krita.lnk"); File.Copy(program, krita); Shortcut(kritaLink, krita); await AppUpdateTests.Until(() => ((string[])Field(form, "shortcutFiles")).Contains(kritaLink), 20);
                await Choose(form, Mine(form, "Painter").Id); string since = Noted(form), told = Status(form);
                // The window never waits for a look through all the folders: the sentence is about the shortcuts that are known. Apply takes such a look, and offers the app.
                AppUpdateTests.Set(form, "shortcutFiles", read); string unseen = (string)Call(form, "OtherAppsText", Mine(form, "Painter"), false, "This pack has");
                declined = await Answered(form, () => (Task)Call(form, "ApplyTheme"), false); string offered = Status(form); File.Delete(kritaLink); File.Delete(krita);
                await Choose(form, pop); await Choose(form, Mine(form, "Painter").Id); string deleted = Noted(form); object known = Field(form, "shortcutFiles"); AppUpdateTests.Set(form, "shortcutFiles", null); string early = (string)Call(form, "OtherAppsText", Mine(form, "Painter"), false, "It has"); AppUpdateTests.Set(form, "shortcutFiles", known);
                const string installed = " an icon for Krita, which isn't one of your apps yet. Choose Apply icons to add it.";
                check(since == "This pack has" + installed && told == since && deleted == absent && early == "It has an icon for krita.",
                    "A pack's sentence counts an app that was installed since the apps were read, and no longer one that was removed (" + String.Join(" | ", since, told, deleted, early) + ")");
                check(unseen == absent && declined.Keys.SequenceEqual(new[] { BeyondTexts.OfferTitle }) && offered == "This pack has an icon for Krita, which isn't one of your apps. Add it in Settings, under Beyond ArtCraft.",
                    "The sentence is about the shortcuts that are known, and the offer looks for others (" + String.Join(" | ", unseen, String.Join(", ", declined.Keys), offered) + ")");
                ((HashSet<string>)Field(form, "declinedBeyond")).Clear(); await Choose(form, Mine(form, "Solo").Id);
                string removal; (await Answered(form, () => (Task)Call(form, "RemovePack", Mine(form, "Both")), false)).TryGetValue("Remove Both?", out removal);
                check(removal == "Applied icons keep their artwork. Its images are deleted from this PC once nothing uses them. Export the pack first if you want to keep it. It leaves both the app and the file type list.", "Remove says what becomes of a pack of the user's own, and that such a pack leaves both lists (" + removal + ")");

                // Lost art of apps that are not added here has rows in the editor, under the name the app has here.
                ThemeEntry keeps = library.Save("Keeps", new[] { "PhotoCraft", "blender", PackLibrary.UnlistedKey("krita") }.ToDictionary(key => key, key => picture), null, "Ann"); File.Delete(keeps.BeyondIcons["blender"]); File.Delete(keeps.BeyondFileIcons["krita"]); Call(form, "ReloadLibrary", keeps.Id); await Idle(form);
                form.BeginInvoke(new Action(() => Call(form, "EditPack", true, true))); await AppUpdateTests.Until(() => form.OwnedForms.OfType<PackEditor>().Any(), 20); PackEditor editor = form.OwnedForms.OfType<PackEditor>().Single(); await Task.Delay(50); DataGridView table = Grid(editor);
                Func<string, DataGridViewRow> row = tag => table.Rows.Cast<DataGridViewRow>().Single(item => (string)item.Tag == tag); Func<string[]> rows = () => new[] { "blender", PackLibrary.UnlistedKey("krita") }.Select(row).Select(item => item.Cells[0].Value + ": " + item.Cells[1].Value).ToArray();
                string[] missing = rows(); typeof(DataGridView).GetMethod("OnCellContentClick", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(table, new object[] { new DataGridViewCellEventArgs(3, row(PackLibrary.UnlistedKey("krita")).Index) }); string[] cleared = rows();
                ((Dictionary<string, string>)typeof(PackEditor).GetField("files", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(editor))["blender"] = picture; ((Button)editor.AcceptButton).PerformClick(); await AppUpdateTests.Until(() => !editor.Visible, 20); await Idle(form); ThemeEntry mended = Mine(form, "Keeps");
                check(missing.SequenceEqual(new[] { "Blender: Missing or damaged", "krita files: Missing or damaged" }) && cleared[1] == "krita files: Not assigned" && Status(form) == "Saved Keeps." && mended.LeftOut.Length == 0 && mended.BeyondIcons.Keys.SequenceEqual(new[] { "blender" }) && mended.BeyondFileIcons.Count == 0 && mended.IconCount == 1,
                    "The editor lists lost art of an app that is not added here, to choose it again or clear it (" + String.Join(", ", missing.Concat(cleared)) + "; " + Status(form) + ")");

                // Apply file icons offers the app too, and then changes the file types it opens.
                classes = (string)typeof(LauncherForm).GetMethod("FileIconClassesKey", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new[] { Call(form, "FileIconDirectory"), false });
                Action<string, string> set = (path, value) => { using (Microsoft.Win32.RegistryKey opened = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(classes + "\\" + path)) opened.SetValue("", value); };
                Func<string> icon = () => { using (Microsoft.Win32.RegistryKey opened = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(classes + @"\blenderfile\DefaultIcon")) return opened == null ? null : opened.GetValue("") as string; };
                set(".blend", "blenderfile"); set(@"blenderfile\shell\open\command", "\"" + program + "\" \"%1\"");
                // Each Apply offers the apps the pack has art of its kind for, and says which kind it is.
                await import("Drawn"); string[] scopes = (await Answered(form, () => (Task)Call(form, "ApplyTheme"), false)).Keys.ToArray(); await Choose(form, Mine(form, "Blend files", true).Id, true);
                var halfway = await Answered(form, () => (Task)Call(form, "ChangeFileIcons", false), title => title == BeyondTexts.OfferTitle); string stopped = Status(form) + " " + String.Join(",", live.CustomApps) + " " + (icon() ?? "none"), words; halfway.TryGetValue(BeyondTexts.OfferTitle, out words);
                await Answered(form, () => (Task)Call(form, "RemoveAddedApp", "blender", true), true);
                check(scopes.SequenceEqual(new[] { "Apply icons" }) && halfway.Count == 2 && words != null && words.StartsWith("Blend files also has artwork for the files of Blender, which is on this PC.\r\n\r\nAdd Blender to BetterIcon, so that its files get their icons too?", StringComparison.Ordinal) && stopped == "Added Blender. No file icons changed. Blender none" && live.CustomApps.Length == 0,
                    "The offer of Apply file icons is about files, Apply icons leaves such an app to it, and when the changes are cancelled the line says that the app was added (" + String.Join(", ", scopes) + "; " + words + "; " + stopped + ")");
                await Choose(form, Mine(form, "Blend files", true).Id, true); string before = Noted(form, true) + " " + Details(form, true) + " " + applyFiles.Enabled;
                var steps = await Answered(form, () => (Task)Call(form, "ChangeFileIcons", false), true); string applied = Status(form), given = icon();
                string after = Noted(form, true) + " " + Details(form, true) + " " + String.Join(",", Tiles(form, true));
                check(before == "This pack has artwork for the files of Blender, which isn't one of your apps yet. Choose Apply file icons to add it.  True" && steps.Keys.SequenceEqual(new[] { BeyondTexts.OfferTitle, "Apply file icons" }) && live.CustomApps.SequenceEqual(new[] { "Blender" }) &&
                    applied == "1 file type has Blend files' icon." && given != null && after == "none Icons for files of 1 other app Blender" && Mine(form, "Solo").DrawsAppIcons,
                    "Apply file icons offers to add the app a pack has file art for, and then gives the files that app opens the pack's art (" + String.Join(" | ", before, String.Join(", ", steps.Keys), applied, given, after) + ")");
                await Answered(form, () => (Task)Call(form, "ChangeFileIcons", true), true); string back = icon(), backSaid = Status(form); Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(classes + @"\.blend", false);
                await (Task)Call(form, "ChangeFileIcons", false); await Idle(form);
                check(back == null && backSaid == "1 file type has its own icon back." && Status(form) == "No file type that BetterIcon can change opens with Blender on this PC.", "Restore takes that art off again and says so, and for an app that opens no file types Apply says that (" + (back ?? "restored") + ", " + backSaid + ", " + Status(form) + ")");

                // Turned off again, the packs of such apps stay in the lists and stay chosen.
                await Choose(form, Mine(form, "Solo").Id); string drawn = Details(form) + " " + String.Join(",", Tiles(form)); await Answered(form, () => (Task)Call(form, "ToggleBeyond"), true); Application.DoEvents();
                check(drawn == "An icon for 1 of your 2 apps Blender" && chosen() == "Solo, Blend files" && Noted(form) == offNote && Noted(form, true) == "This pack has artwork for the files of Blender. Turn on icons beyond ArtCraft in Settings to use it." && Tiles(form).Length == 0 && Tiles(form, true).Length == 0,
                    "With the setting off again the chosen packs stay chosen and say why they show nothing (" + drawn + "; " + chosen() + "; " + Noted(form) + "; " + Noted(form, true) + ")");
                return false;
            });
        }
        finally { ArtCraftApps.UseCustom(new string[0]); if (classes != null) Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(classes.Substring(0, classes.LastIndexOf('\\')), false); }
    }
}
