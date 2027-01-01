// Native Windows tray UI. Build locally with the .NET Framework compiler.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using BetterIcon.Windows;

namespace BetterIcon.Tray
{
    public sealed class ThemeIcon { public string Application { get; set; } public string Path { get; set; } public string PreviewPath { get; set; } }
    // An item of a pack on this computer that is not shown or applied, because its only artwork is WebP that cannot be
    // used here or an image that can't be drawn. Item is a display name (PhotoCraft, .pcraft, PhotoCraft files); Kind is
    // App or File.
    public sealed class LeftOutItem
    {
        public string Item { get; set; }
        public string Reason { get; set; }
        public string Kind { get; set; }
        public bool IsFile { get { return Kind == "File"; } }
        // The item as PackLibrary.Save names it, for art of an app that is not added here. Nothing else tells which app that is.
        [ScriptIgnore] public string OtherApp { get; set; }
        string given;
        // The item as PackLibrary.Save names it: an app, a file type, or PackLibrary.UnlistedKey for an app's art for all of its
        // files. Null for an app that is none. Whoever leaves an item out here says its key, since two added apps can have one
        // name. The worker says the name alone, of an item of a published pack, and that tells the app.
        [ScriptIgnore] public string Key
        {
            get {
                if (OtherApp != null || given != null) return OtherApp ?? given;
                const string files = " files";
                if (Item == null || (IsFile && Item.StartsWith(".", StringComparison.Ordinal))) return Item;
                string app = PackLibrary.Applications.FirstOrDefault(key => Item == ArtCraftApps.Display(key) + (IsFile ? files : ""));
                return app != null && IsFile ? PackLibrary.UnlistedKey(app) : app;
            }
            set { given = value; }
        }
    }
    static class AppOrder
    {
        // The app whose icon leads every grid of app icons.
        public const string Lead = "ArtCraftLauncher";
        public static bool Leads(string application) { return String.Equals(application, Lead, StringComparison.OrdinalIgnoreCase); }
    }

    // The Launcher and the tray's launch menu show one entry per app, name and program (ProgramIdentity). Shortcuts with the
    // same name that open the same program, such as an app's Start menu shortcut and the copy its installer puts on the
    // desktop, or Discord's two that differ in an option, share one entry. A differently named shortcut, such as
    // "PhotoCraft with OpenFill", keeps its own. The entry opens the Start menu's shortcut rather than a desktop one, of
    // those one without options, then a personal one rather than a shared one.
    // A shortcut in a Startup folder starts its app at sign-in and is no way to open it: beside the app's other shortcut by
    // that name it has no entry. Apply and Restore still work on every shortcut.
    public static class LaunchEntries
    {
        public static string[] StartMenuRoots()
        {
            return new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms }
                .Select(folder => Environment.GetFolderPath(folder)).Where(folder => !String.IsNullOrEmpty(folder)).ToArray();
        }
        // The two Startup folders, which are inside the Start menu's.
        public static string[] StartupRoots()
        {
            return new[] { Environment.SpecialFolder.Startup, Environment.SpecialFolder.CommonStartup }
                .Select(folder => Environment.GetFolderPath(folder)).Where(folder => !String.IsNullOrEmpty(folder)).ToArray();
        }
        static string[] Folders(IEnumerable<string> roots) { return (roots ?? new string[0]).Where(root => !String.IsNullOrEmpty(root)).Select(root => root.TrimEnd('\\') + "\\").ToArray(); }
        static bool Below(AppEntry app, string[] folders) { return app.Shortcut != null && folders.Any(folder => app.Shortcut.StartsWith(folder, StringComparison.OrdinalIgnoreCase)); }
        // The shortcuts that open their apps, in the order given. One in a Startup folder, often with arguments of its own
        // as Arke's with --background, is among them only when its app has no other shortcut by that name. Names are the
        // same when their letters and digits are, as for an added app.
        public static AppEntry[] Opening(IEnumerable<AppEntry> apps, IEnumerable<string> startupRoots)
        {
            AppEntry[] all = (apps ?? new AppEntry[0]).ToArray();
            string[] startup = Folders(startupRoots);
            HashSet<string> opened = new HashSet<string>(all.Where(app => !Below(app, startup)).Select(Named), StringComparer.OrdinalIgnoreCase);
            return all.Where(app => !Below(app, startup) || !opened.Contains(Named(app))).ToArray();
        }
        public static AppEntry[] Pick(IEnumerable<AppEntry> apps, IEnumerable<string> startMenuRoots, IEnumerable<string> startupRoots = null)
        {
            return Groups(apps, startMenuRoots, startupRoots).Select(group => group[0]).ToArray();
        }
        // The same entries with all the shortcuts of each, the one it opens first.
        public static AppEntry[][] Groups(IEnumerable<AppEntry> apps, IEnumerable<string> startMenuRoots, IEnumerable<string> startupRoots = null)
        {
            string[] roots = Folders(startMenuRoots);
            return Opening(apps, startupRoots).Select((app, index) => new { App = app, Index = index })
                .GroupBy(item => Key(item.App) ?? "\u0001" + item.Index, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.OrderBy(item => Below(item.App, roots) ? 0 : 1).ThenBy(item => ProgramIdentity.Options(item.App.Arguments).Length == 0 ? 0 : 1)
                    .ThenBy(item => item.App.Scope == "AllUsers" ? 1 : 0).ThenBy(item => item.Index).ToArray())
                .OrderBy(group => group[0].Index).Select(group => group.Select(item => item.App).ToArray()).ToArray();
        }
        static string Named(AppEntry app) { return (app.Application ?? "") + "\n" + (ArtCraftApps.CustomKey(app.Name) ?? (app.Name ?? "").Trim()); }
        static string Key(AppEntry app)
        {
            // A shortcut with no known program keeps its own entry.
            string program = ProgramIdentity.Of(app.Target, app.Arguments);
            return program == null ? null : Named(app) + "\n" + program;
        }
        // What tells programs of one name apart, as short as it can be: the folder each is in, that folder's whole path, the
        // folder of its shortcut, or the shortcut.
        public static string[] Places(string[] programs, string[] shortcuts)
        {
            Func<string, string> folder = path => { if (StoreApp.Of(path) != null) return StoreApps.Place; try { return System.IO.Path.GetDirectoryName(Environment.ExpandEnvironmentVariables((path ?? "").Trim('"'))) ?? ""; } catch (ArgumentException) { return ""; } catch (PathTooLongException) { return ""; } };
            foreach (string[] places in new[] { programs.Select(path => System.IO.Path.GetFileName(folder(path))).ToArray(), programs.Select(folder).ToArray(), shortcuts.Select(folder).ToArray() })
                if (!places.Contains("") && places.Distinct(StringComparer.OrdinalIgnoreCase).Count() == places.Length) return places;
            return shortcuts;
        }
    }

    public sealed class ThemeEntry
    {
        public const string DefaultThemeId = "ArtCraft/Default";
        // The pack a build that carried every pack opened with. A saved choice of it may never have been made by the user.
        public const string OpeningThemeId = "Craft-Icons-Zach/Cardboard";
        public bool IsDefault { get; set; }
        public string Id { get; set; }
        public string Name { get; set; }
        public string Pack { get; set; }
        public string Author { get; set; }
        public int IconCount { get; set; }
        public bool Managed { get; set; }
        public bool NeedsDownload { get; set; }
        public bool Downloaded { get; set; }
        public bool UpdateAvailable { get; set; }
        // Downloaded to this PC, and no longer in the pack list: it stays listed until Remove pack clears its copy, and it
        // cannot be downloaded again.
        public bool Withdrawn { get; set; }
        // An expanded pack: a style's icons for ArtCraft's apps and for many others. The lists show it only while the
        // setting for icons beyond ArtCraft is on (ListableThemes).
        public bool Expanded { get; set; }
        public bool HasDownload { get { return NeedsDownload || UpdateAvailable; } }
        public string LibraryId { get; set; }
        // Where the files of a pack on this computer are.
        public string Folder { get; set; }
        public ThemeIcon[] Icons { get; set; }
        // Art for apps that are no app of BetterIcon's on this PC, by the key of each app's name: apps beyond ArtCraft's
        // that the user has not added. It is kept with the pack, and is the app's art once the app is added.
        public Dictionary<string, string> BeyondIcons { get; set; }
        // The same for such apps' art for their files.
        public Dictionary<string, string> BeyondFileIcons { get; set; }
        // FileIcons draws one file format. AppFileIcons draws every file type an app opens.
        public Dictionary<string, string> FileIcons { get; set; }
        public Dictionary<string, string> AppFileIcons { get; set; }
        // File types outside the index take only art an author named <App>-files. A published pack lists the apps whose
        // AppFileIcons art is so named, as its catalog's source names say. A personal pack keeps such art as items of its own,
        // one per app, beside the copies it stores for each listed format.
        public string[] UnlistedFileIconApps { get; set; }
        public Dictionary<string, string> UnlistedFileIcons { get; set; }
        public int FileIconCount { get; set; }
        internal static bool Some(Dictionary<string, string> art) { return art != null && art.Count > 0; }
        public bool HasFileIcons { get { return FileIconCount > 0 || Some(FileIcons) || Some(AppFileIcons) || Some(UnlistedFileIcons); } }
        // A pack downloaded before it gained file artwork is still a file type pack: choosing it downloads the update.
        public int PublishedFileIconCount { get; set; }
        // Items left out because their only artwork is WebP that cannot be used here, or an image that can't be drawn.
        public LeftOutItem[] LeftOut { get; set; }
        // The same items by their keys. The pack has them, so what they drew stays as it is until their artwork can be used again.
        [ScriptIgnore] public string[] Lost { get { return (LeftOut ?? new LeftOutItem[0]).Select(item => item.Key).Where(key => key != null).Distinct().ToArray(); } }
        // A download ends with every file as it was published. Until then, choosing a downloaded pack with damaged files
        // fetches those again. RepairFailure says why that did not work the last time, when it was not for want of a connection.
        internal bool Repaired;
        internal string RepairFailure;
        [ScriptIgnore] public bool CanRepair { get { return Downloaded && !Managed && !Withdrawn && !Repaired && !HasDownload && LeftOut != null && LeftOut.Any(item => ArtworkFile.IsDamage(item.Reason)); } }
        // Whether the pack has art for the apps here: ArtCraft's, and those the user added. A pack counts as having it while
        // every item is left out, so its reason and the WebP offer can be seen.
        [ScriptIgnore] public bool DrawsFileIcons { get { return HasFileIcons || (UpdateAvailable && PublishedFileIconCount > 0) || (LeftOut != null && LeftOut.Any(item => item.IsFile && item.OtherApp == null)); } }
        [ScriptIgnore] public bool DrawsAppIcons { get { return IconCount > 0 || (LeftOut != null && LeftOut.Any(item => !item.IsFile && item.OtherApp == null)); } }
        // Whether the pack is in the list of its kind. It is also when its art is for apps that are not added here: Apply
        // offers to add them, and a personal pack can be edited, exported and removed only from a list.
        public bool OffersFileIcons { get { return DrawsFileIcons || Some(BeyondFileIcons) || (LeftOut != null && LeftOut.Any(item => item.IsFile)); } }
        public bool OffersAppIcons { get { return DrawsAppIcons || Some(BeyondIcons) || (LeftOut != null && LeftOut.Any(item => !item.IsFile)); } }
        // The artwork an import did not use, by its path in the pack (PackLibrary.Import).
        [ScriptIgnore] public string[] NotUsed { get; set; }
        // The pack with its art for the files of apps that are not added here and without their icons, as Apply file icons
        // offers to add those apps.
        internal ThemeEntry WithoutOtherIcons() { ThemeEntry files = (ThemeEntry)MemberwiseClone(); files.BeyondIcons = null; return files; }
        // After a download the entry that the lists hold answers as a reading of the packs would.
        internal void Take(ThemeEntry fresh)
        {
            Folder = fresh.Folder; Icons = fresh.Icons; IconCount = fresh.IconCount; FileIcons = fresh.FileIcons; AppFileIcons = fresh.AppFileIcons; FileIconCount = fresh.FileIconCount; PublishedFileIconCount = 0;
            UnlistedFileIconApps = fresh.UnlistedFileIconApps; BeyondIcons = fresh.BeyondIcons; BeyondFileIcons = fresh.BeyondFileIcons; LeftOut = fresh.LeftOut;
            NeedsDownload = UpdateAvailable = false; Downloaded = true;
        }
        // Lists show each author's packs together, by name.
        public string ListAuthor { get { return Author ?? (Managed ? "" : (Pack ?? "").Replace("Craft-Icons-", "")); } }
        public string PackTitle { get { return Managed ? Name : IconPack.Title(Name, ListAuthor); } }
        // The name with its author, as messages name a pack.
        public string FullTitle
        {
            get {
                if (IsDefault) return "ArtCraft default";
                return PackTitle + ((Name == "Root" && !Managed) || String.IsNullOrWhiteSpace(ListAuthor) ? "" : " / " + ListAuthor);
            }
        }
        public string DisplayName { get { return FullTitle + (Managed ? " (personal)" : ""); } }
        public override string ToString() { return DisplayName; }
    }
    public sealed class Catalog
    {
        public string Version { get; set; }
        AppEntry[] apps;
        // ArtCraft Launcher leads the grid. The other apps keep the order they arrive in, by name.
        public AppEntry[] Apps
        {
            get { return apps; }
            set { apps = value == null ? null : value.OrderBy(app => !AppOrder.Leads(app.Application)).ToArray(); }
        }
        public ThemeEntry[] Themes { get; set; }
        public Dictionary<string, string> PackAliases { get; set; }
        // What the packs were read from (LauncherForm.PacksStamp), when that is known.
        [ScriptIgnore] public string ReadFrom { get; set; }

        public string CurrentPackId(string id)
        {
            string replacement;
            return id != null && PackAliases != null && PackAliases.TryGetValue(id, out replacement) &&
                Themes.Any(t => t.Id == replacement) ? replacement : id;
        }
    }
    // A shortcut a re-apply pass leaves alone. An empty hash means whatever its contents.
    public sealed class SkipItem { public string Path { get; set; } public string Hash { get; set; } }
    public sealed class WorkerRequest
    {
        // The artwork files that PrepareProjectIcons makes icons of.
        public string[] Artwork { get; set; }
        public string Action { get; set; }
        public string Application { get; set; }
        // Of a preview, an Apply or a Restore: several apps at once.
        public string[] Applications { get; set; }
        // Of an Apply: apps that get their own icon back in the same run, against ExpectedStateHash as with a Restore. Windows then asks for
        // permission once for both.
        public string[] RestoreApplications { get; set; }
        // Of a Restore of every app: the original icons are in use, whatever becomes of these shortcuts. The records say so then too.
        public bool Originals { get; set; }
        public string Theme { get; set; }
        public string Scope { get; set; }
        public string[] ShortcutDirectory { get; set; }
        public string StateDirectory { get; set; }
        public PlanItem[] ExpectedPlan { get; set; }
        // With a preview or an Apply: where all the files of the pack are (LauncherForm.PackFolder).
        public string PackFolder { get; set; }
        // The further apps of ArtCraft Launcher's catalog (ArtCraftApps.Further), set for every request. The worker gives
        // icons to them too.
        public string[] Apps { get; set; }
        // The apps the user added beyond ArtCraft's (ArtCraftApps.Custom), set for every request in the same way, and the
        // programs each one is (ArtCraftApps.Added).
        public string[] CustomApps { get; set; }
        public AddedApp[] AddedApps { get; set; }
        // The further file types of the published list (ProjectFormat.Further), set for every request in the same way.
        public string[] FileTypes { get; set; }
        public string ExpectedStateHash { get; set; }
        public string PackDirectory { get; set; }
        // Re-apply passes: shortcuts and apps to leave alone, and whether shortcuts installed later get the applied pack.
        public SkipItem[] Skip { get; set; }
        public string[] SkipApps { get; set; }
        public bool ThemeNew { get; set; }
        // With a reading of the apps or a re-apply pass: the user's own shortcuts that have the icon of an added app and are
        // another program get their own icon back first.
        public bool ReturnStrays { get; set; }
        // Fixture mode only: files that stand for a running installer and for the installer's log.
        public string InstallerBusyFile { get; set; }
        public string InstallerLogFile { get; set; }
        // Fixture mode only: the folders that stand for the shared Desktop and Start menu and for the shared records, in a
        // preview of both scopes.
        public string[] SharedShortcutDirectory { get; set; }
        public string SharedStateDirectory { get; set; }
    }
    public sealed class WorkerReply
    {
        // After PrepareProjectIcons, by artwork file: the icon, as Windows takes it for a file type, or why none could be made.
        public Dictionary<string, string> FileIcons { get; set; }
        public Dictionary<string, string> FileIconProblems { get; set; }
        public bool Success { get; set; }
        public string Error { get; set; }
        public Catalog Catalog { get; set; }
        public PlanItem[] Plan { get; set; }
        // After a preview of both scopes: every shortcut that is to change has the pack's icon already.
        public bool InPlace { get; set; }
        public ResultItem[] Results { get; set; }
        public string StateHash { get; set; }
        // After a restore preview of both scopes: the shared records' hash, as StateHash is the user's own.
        public string SharedStateHash { get; set; }
        // What became of those shortcuts (ReturnStrays). Null when nobody asked, or when their records could not be read.
        public ResultItem[] Strays { get; set; }
    }
    // Optional developer fixture configuration. Both fields are required so a
    // disposable test cannot accidentally fall back to the user's real folders.
    public sealed class FixtureConfig
    {
        public string[] ShortcutDirectory { get; set; }
        // Which of the fixture's shortcut folders stand in for the Start menu. Without it, none does.
        public string[] StartMenuDirectory { get; set; }
        // The folder that stands in for ArtCraft Launcher's developer builds. Without it, a fixture has none.
        public string DeveloperBuildsDirectory { get; set; }
        // ArtCraft Launcher's catalog of apps for a fixture, or none: a fixture never reads this account's.
        public string ArtCraftCatalog { get; set; }
        // The folder that stands in for ArtCraft Launcher's own, with the pictures of its apps (LauncherIcons). Without it, a fixture has none.
        public string LauncherDirectory { get; set; }
        public string StateDirectory { get; set; }
        // The folders that stand in for the shared Desktop and Start menu, and the folder for their records. Without both,
        // a fixture has no shared shortcuts.
        public string[] SharedShortcutDirectory { get; set; }
        public string SharedStateDirectory { get; set; }
        public bool KeepOpenForAutomation { get; set; }
        public bool AutomaticPackChecks { get; set; }
        // Background checks after app updates run in fixture mode only when this is set.
        public bool AutomaticReconcile { get; set; }
        // In fixture mode the background checks' waits are this share of their real length: the quiet period after a
        // shortcut changes (5 s), the time BetterIcon's own writes count as its own (10 s) and the look again while an
        // installer runs (10 s). Without it they are as outside the fixtures.
        public double? BackgroundTimeScale { get; set; }
        // In fixture mode the apps and packs of the last start are kept, and a start shows them before it has read them
        // again, only when this is set. Without it every start reads them first, as it did before they were kept.
        public bool SavedCatalog { get; set; }
        // In fixture mode, copies of downloaded packs that an earlier update left on disk are removed after start only when
        // this is set: the milliseconds after start, and between tries while BetterIcon is busy.
        public int? PackSweepDelay { get; set; }
        // Outside the fixtures the loading bar waits 150 ms before it appears. In fixture mode it appears at once unless
        // this sets the wait in milliseconds.
        public int? LoadingIndicatorDelay { get; set; }
        public string InstallerBusyFile { get; set; }
        public string InstallerLogFile { get; set; }
        // A web address on this computer that answers as the project's release pages on GitHub do. Without it a fixture
        // never looks for a new BetterIcon.
        public string UpdateFeed { get; set; }
        // Fixture mode never starts an elevated helper: "Cancel" (the default) or "Allow" stands in for Windows' answer, and "Wait" for none yet.
        public string ElevationProbe { get; set; }
        public bool? SilentElevation { get; set; }
        public bool? InstalledCopy { get; set; }
        // HKCU subkeys that stand in for the Run and StartupApproved\Run keys. Without them Open at login is off.
        public string LoginRunKey { get; set; }
        public string LoginApprovedKey { get; set; }
        // Set by the program from --config, so the login entry starts the same fixture.
        public string ConfigPath { get; set; }
    }
    // A program that is an added app: its file as a shortcut spells it, or a Store app (StoreApp), and the options where they
    // say what runs (ProgramIdentity). Shortcuts: the ones that started it when it was recorded.
    public sealed class AddedProgram { public string Target { get; set; } public string Arguments { get; set; } public string[] Shortcuts { get; set; } }
    // A shortcut BetterIcon made, in the Start menu or for a Store app in its own folder (ShortcutPlaces.StoreApps), and the SHA-256 of
    // the file as it wrote it. Null for one that 1.40 or 1.41 made, which kept the path alone.
    public sealed class MadeShortcut { public string Path { get; set; } public string Digest { get; set; } }
    // An app the user added. A shortcut is its own when it has the letters of its name and starts one of its programs. The
    // key names its artwork only: the letters of its name, or for a second app with the same ones those and "also2".
    public sealed class AddedApp
    {
        public string Key { get; set; }
        // As in Preferences.CustomApps.
        public string Name { get; set; }
        // Null while they are not known, as after an update from 1.39 to 1.41: a shortcut of exactly this name is the app's.
        public AddedProgram[] Programs { get; set; }
        // Programs whose names have the same letters and that the user did not choose. An app that moved is not looked for there,
        // nor where their shortcuts were: an update may have made one of those start a file in another folder.
        public AddedProgram[] Others { get; set; }
        public MadeShortcut Made { get; set; }
        // Several programs had its name when 1.39 to 1.41 took them for one app. The user is asked which it is before its
        // next icon.
        public bool Ask { get; set; }
        // Its icon may be on shortcuts of programs that are not it. They get their own back once (WorkerRequest.ReturnStrays).
        public bool Strays { get; set; }
        public AddedApp Copy() { return (AddedApp)MemberwiseClone(); }
    }
    public sealed class Preferences
    {
        public const int DefaultIconSize = 48, MinimumIconSize = 24, MaximumIconSize = 4096;
        int iconSize = DefaultIconSize;
        public string Theme { get; set; }
        // The Launcher keeps the pack that was last applied. Choosing a pack only previews it.
        public string AppliedTheme { get; set; }
        public Dictionary<string, string> AppliedArtwork { get; set; }
        public string Scope { get; set; }
        public HotkeySettings Hotkey { get; set; }
        public string FileTheme { get; set; }
        // The file pack that Apply file icons used last, or ThemeEntry.DefaultThemeId once the original file icons are back. Null
        // before either, as in the settings of 1.41 and earlier.
        public string AppliedFileTheme { get; set; }
        // The packs that have come, or got an update, since the user last opened a list with them, by ID.
        public string[] FreshPacks { get; set; }
        // The published packs there were in any list until now, each with whether it had an update. Null until the first one.
        public Dictionary<string, bool> KnownPacks { get; set; }
        public string[] DefaultShortcuts { get; set; }
        public bool ShowAppNames { get; set; }
        // The "dev" pill on developer builds in the Launcher.
        public bool ShowDevTag { get; set; }
        // Developer builds in the Launcher and the tray's launch menu.
        public bool ShowDeveloperBuilds { get; set; }
        // The apps hidden from the Launcher, and the order the user gave the others, by LauncherForm.EntryKey. Empty:
        // none is hidden, and the apps are in their usual order.
        public string[] HiddenApps { get; set; }
        public string[] AppOrder { get; set; }
        // The names the user gave apps in the Launcher, by the same keys. Null while there are none.
        public Dictionary<string, string> LauncherNames { get; set; }
        // Whether a Launcher tile brings its app's window forward while the app is open. On in settings that don't say.
        public bool SwitchToOpen { get; set; }
        public Size LauncherWindowSize { get; set; }
        public Size ManageWindowSize { get; set; }
        // Null until Setup's copy first starts; then the user's choice, which BetterIcon never overrides.
        public bool? OpenAtLogin { get; set; }
        // Null means on where Windows elevates without asking.
        public bool? AutoReapplyShared { get; set; }
        // Whether BetterIcon looks for new versions of itself, and the one the user skipped: it is not offered beside the
        // version again, and neither is an earlier one.
        public bool CheckForUpdates { get; set; }
        public string SkippedUpdate { get; set; }
        // Icons beyond ArtCraft's apps: off unless the user turns it on in Settings, and then for the apps they added
        // there, by the names their shortcuts have. With it off BetterIcon changes nothing of another program's, and the
        // names stay for when it is turned on again.
        public bool BeyondArtCraft { get; set; }
        public string[] CustomApps { get; set; }
        // What is known of each of those apps, in the same order (AddedRecords). 1.39 to 1.41 read the names alone, and drop
        // this when they save.
        public AddedApp[] AddedApps { get; set; }
        // The paths of the shortcuts 1.40 and 1.41 made in the Start menu. They are kept with their apps now (AddedApp.Made),
        // and nothing is added here, so that a version that deletes by the path alone deletes nothing.
        public string[] MadeShortcuts { get; set; }
        string appearanceMode = "System", appIconStyle = "sage", appIconVariant = "Auto";
        public string AppearanceMode { get { return appearanceMode; } set { appearanceMode = value == "Dark" || value == "Light" ? value : "System"; } }
        public string AppIconStyle { get { return appIconStyle; } set { appIconStyle = AppBranding.Styles.Contains(value) ? value : "sage"; } }
        public string AppIconVariant { get { return appIconVariant; } set { appIconVariant = value == "Dark" || value == "Light" ? value : "Auto"; } }
        public int IconSize { get { return iconSize; } set { iconSize = Math.Max(MinimumIconSize, Math.Min(MaximumIconSize, value)); } }
        // The size of the text and the buttons at the bottom of the window, in percent.
        public const int MinimumFooterSize = 70, MaximumFooterSize = 160, FooterSizeStep = 10;
        int footerSize = 100;
        public int FooterSize { get { return footerSize; } set { footerSize = (int)Math.Round(Math.Max(MinimumFooterSize, Math.Min(MaximumFooterSize, value)) / (double)FooterSizeStep) * FooterSizeStep; } }
        public Preferences()
        {
            Hotkey = new HotkeySettings(); DefaultShortcuts = new string[0]; ShowAppNames = true; ShowDevTag = true; ShowDeveloperBuilds = true; SwitchToOpen = true; CheckForUpdates = true;
            HiddenApps = new string[0]; AppOrder = new string[0]; CustomApps = new string[0]; AddedApps = new AddedApp[0]; MadeShortcuts = new string[0]; FreshPacks = new string[0];
        }
    }

    public sealed class WorkerClient
    {
        readonly string sourceFolder;
        readonly FixtureConfig fixture;
        // A worker refused a change that this program had planned, although both read by the same rules. The next question is asked
        // from the worker then, so that nobody is refused over and over.
        bool refused;
        public WorkerClient(string source, FixtureConfig config) { sourceFolder = source; fixture = config; }
        // What ArtCraft Launcher did to BetterIcon's shortcuts is put right before anybody looks at them.
        public LauncherIcons Launcher;
        void PutRight() { if (Launcher != null) Launcher.Return(); }
        public static string Quote(string value)
        {
            if (value.IndexOf('"') >= 0) throw new ArgumentException("Invalid quote in a file path.");
            int slashCount = value.Length - value.TrimEnd('\\').Length;
            return "\"" + value + new string('\\', slashCount) + "\"";
        }
        // What every request says besides: the folders, and the apps and file types beyond BetterIcon's own lists.
        void Complete(WorkerRequest request)
        {
            if (fixture != null) {
                request.ShortcutDirectory = fixture.ShortcutDirectory; request.StateDirectory = fixture.StateDirectory;
                request.SharedShortcutDirectory = fixture.SharedShortcutDirectory; request.SharedStateDirectory = fixture.SharedStateDirectory;
                request.InstallerBusyFile = fixture.InstallerBusyFile; request.InstallerLogFile = fixture.InstallerLogFile;
            }
            request.PackDirectory = Path.Combine(fixture == null ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BetterIcon-Craft Apps") : fixture.StateDirectory, "packs");
            request.Apps = ArtCraftApps.Further; request.AddedApps = ArtCraftApps.Added; request.CustomApps = request.AddedApps.Select(app => app.Name).ToArray(); request.FileTypes = ProjectFormat.Further;
        }
        // The shortcuts of the apps as they are now, and those whose program is there. Null when this program can't tell.
        public Task<AppEntry[]> Apps() { return Read(OwnReading.Apps); }
        public Task<string[]> Working() { return Read(OwnReading.Working); }
        Task<T[]> Read<T>(Func<WorkerRequest, T[]> reading)
        {
            return Task.Run(delegate {
                WorkerRequest request = new WorkerRequest(); Complete(request); PutRight();
                try { return reading(request); }
                catch (Exception error) { Trace.WriteLine("BetterIcon apps: " + error.Message); return null; }
            });
        }
        // ---- The packs, by the rules that the worker's module has too -------------------------------------------------------------------
        public PackStore Packs() { return new PackStore(sourceFolder, SetupProbe.StateFolder(fixture), new PackList(ArtCraftApps.Known, ProjectFormat.All.Select(format => format.Key).ToArray())); }
        // Whether main has anything that the lists on this PC lack, and with pictures also whether there are newer sample pictures: one small
        // question to GitHub. An IOException says why there is no answer.
        public Task<bool> News(bool pictures)
        {
            return Task.Run(delegate {
                try {
                    Branches branches = new Branches(GitHub.Text); PackStore packs = Packs();
                    if (!packs.IsCurrent(branches.At("main"))) return true;
                    // Pictures that can't be had are no news.
                    try { return pictures && !packs.HasPictures(branches.At(GitHub.Pictures)); } catch (Exception error) { Trace.WriteLine("BetterIcon sample pictures: " + error.Message); return false; }
                }
                catch (Exception error) { throw new IOException(GitHub.NotLooked(PackStore.Cause(error)), error); }
            });
        }
        readonly CancellationTokenSource closing = new CancellationTokenSource();
        Task downloads = Task.FromResult(0);
        // Brings a pack here, or what an update or a repair of it needs, and answers with its entry. seen: see PackStore.Download.
        public Task<ThemeEntry> Download(string id, Action<string, string, Bitmap> seen)
        {
            Task<ThemeEntry> download = Task.Run(delegate {
                PackStore packs = Packs(); JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 16777216 };
                ThemeEntry pack = json.Deserialize<ThemeEntry>(json.Serialize(packs.Listed(packs.Download(id, seen, closing.Token))));
                // Every app is shown, or left out because its only artwork is WebP that can't be used here.
                if (pack.Icons.Length != pack.IconCount) throw new IOException("Incomplete downloaded icon pack.");
                return pack;
            });
            downloads = Task.WhenAll(downloads, download);
            return download;
        }
        // As BetterIcon ends: a download that is under way stops, and what it has fetched goes.
        public void Close() { closing.Cancel(); try { downloads.Wait(3000); } catch (AggregateException) { } }
        // answer: with it the worker gets ready, and does nothing before that says for what: this request, another in its place, or
        // none (null), which gives no reply.
        public Task<WorkerReply> Run(WorkerRequest request, bool elevate, Task<WorkerRequest> answer = null)
        {
            return Task.Run(delegate {
                Complete(request); PutRight();
                bool question = request.Action == "Preview" || request.Action == "RestorePreview";
                // Whatever is in the way of this program, the worker is asked, and says why it can't either.
                if (question && !refused) {
                    try { WorkerReply own = OwnReading.Answer(request); if (own != null) return own; }
                    catch (Exception error) { Trace.WriteLine("BetterIcon shortcuts: " + error.Message); }
                }
                string folder = Path.Combine(Path.GetTempPath(), "BetterIcon-Tray-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                string input = Path.Combine(folder, "request.json"), output = Path.Combine(folder, "response.json");
                try {
                    JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 16777216 };
                    File.WriteAllText(input, json.Serialize(request), new UTF8Encoding(false));
                    ProcessStartInfo start = new ProcessStartInfo {
                        FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"),
                        Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File " + Quote(Path.Combine(sourceFolder, "BetterIcon.TrayWorker.ps1")) + " -RequestPath " + Quote(input) + " -ResponsePath " + Quote(output) + (answer == null ? "" : " -Wait"),
                        UseShellExecute = elevate, CreateNoWindow = !elevate, WindowStyle = ProcessWindowStyle.Hidden
                    };
                    if (elevate) start.Verb = "runas";
                    else { start.RedirectStandardOutput = true; start.RedirectStandardError = true; start.RedirectStandardInput = answer != null; }
                    using (Process process = Process.Start(start)) {
                        Task<string> stdout = elevate ? null : process.StandardOutput.ReadToEndAsync();
                        Task<string> stderr = elevate ? null : process.StandardError.ReadToEndAsync();
                        if (answer != null) {
                            WorkerRequest wanted = answer.Result;
                            if (wanted != null && wanted != request) { Complete(wanted); File.WriteAllText(input, json.Serialize(wanted), new UTF8Encoding(false)); }
                            // One that ended before it was asked says why in its reply.
                            try { using (process.StandardInput) if (wanted != null) process.StandardInput.WriteLine(wanted == request ? "go" : "again"); }
                            catch (IOException) { }
                            if (wanted == null) { process.WaitForExit(); return null; }
                        }
                        process.WaitForExit();
                        if (stdout != null) stdout.Wait();
                        if (stderr != null) stderr.Wait();
                        if (!File.Exists(output)) throw new InvalidOperationException("The Windows helper did not return a result. " + (stderr == null ? "" : stderr.Result));
                    }
                    WorkerReply reply = json.Deserialize<WorkerReply>(File.ReadAllText(output, Encoding.UTF8));
                    bool done = reply != null && reply.Success;
                    if (question || request.Action == "Apply" || request.Action == "Restore") refused = !question && !done;
                    if (!done) throw new InvalidOperationException(reply == null ? "Invalid helper response." : reply.Error);
                    return reply;
                }
                finally {
                    // Delete only this request's known files, never sweep a folder.
                    try { if (File.Exists(input)) File.Delete(input); if (File.Exists(output)) File.Delete(output); Directory.Delete(folder, false); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            });
        }
    }

    // A worker that gets ready while a question is open. Without an answer it ends, and has changed nothing.
    public sealed class ReadyWorker : IDisposable
    {
        readonly TaskCompletionSource<WorkerRequest> answer = new TaskCompletionSource<WorkerRequest>();
        readonly Task<WorkerReply> reply;
        public ReadyWorker(WorkerClient worker, WorkerRequest request) { reply = worker.Run(request, false, answer.Task); }
        public Task<WorkerReply> Go(WorkerRequest request) { answer.TrySetResult(request); return reply; }
        public void Dispose() { answer.TrySetResult(null); }
    }

    public static class PopupPlacement
    {
        public static Rectangle AboveTray(Size size, Point anchor, Rectangle work)
        {
            return Place(size, size, anchor, work, false);
        }
        public static Rectangle CenteredOnCursor(Size size, Point cursor, Rectangle work)
        {
            return Place(size, size, cursor, work, true);
        }
        static Rectangle UsableArea(Rectangle work)
        {
            if (work.Width < 1 || work.Height < 1) throw new ArgumentException("Invalid screen working area.");
            int gap = Math.Min(8, (Math.Min(work.Width, work.Height) - 1) / 2);
            return Rectangle.Inflate(work, -gap, -gap);
        }
        internal static Rectangle Place(Size page, Size otherPage, Point anchor, Rectangle work, bool centered)
        {
            Rectangle area = UsableArea(work);
            int height = Math.Max(1, Math.Min(page.Height, area.Height));
            int top = centered ? anchor.Y - height / 2 : anchor.Y - (area.Top - work.Top) - height;
            return FitTabs(page, otherPage, new Point(anchor.X, top), area);
        }
        public static Rectangle AtTabDivider(Size page, Size otherPage, Point topCenter, Rectangle work)
        {
            return FitTabs(page, otherPage, topCenter, UsableArea(work));
        }
        static Rectangle FitTabs(Size page, Size otherPage, Point topCenter, Rectangle area)
        {
            int width = Math.Max(1, Math.Min(page.Width, area.Width));
            int height = Math.Max(1, Math.Min(page.Height, area.Height));
            int widest = Math.Max(width, Math.Min(otherPage.Width, area.Width));
            int tallest = Math.Max(height, Math.Min(otherPage.Height, area.Height));
            // Equal-width tab headers keep their join at a fixed offset from the top center.
            // Leave room for both pages now, so neither edge forces the join to move on a switch.
            int center = Math.Max(area.Left + widest / 2, Math.Min(topCenter.X, area.Right - (widest - widest / 2)));
            int top = Math.Max(area.Top, Math.Min(topCenter.Y, area.Bottom - tallest));
            return new Rectangle(center - width / 2, top, width, height);
        }
    }

    // Keep native list selection, accessibility and keyboard navigation, with labels below the artwork.
    public class IconGridView : ListView
    {
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
        [DllImport("comctl32.dll")] static extern bool ImageList_Destroy(IntPtr list);
        IntPtr largeArtwork;
        int iconSize = Preferences.DefaultIconSize;
        public int IconSize { get { return iconSize; } }
        bool showAppNames = true, inputBlocked, savedTabStop;
        public event Action<int> IconSizeWheel;
        public event Action<Point?> IconMenuRequested;
        public bool ShowAppNames { get { return showAppNames; } set { if (showAppNames == value) return; showAppNames = value; UpdateSpacing(); Invalidate(); } }
        public bool InputBlocked
        {
            get { return inputBlocked; }
            set {
                if (inputBlocked == value) return;
                inputBlocked = value;
                if (value) {
                    savedTabStop = TabStop; TabStop = false;
                    // Cancel an in-progress mouse/scroll interaction without
                    // entering the native disabled state, which loses our colors.
                    if (IsHandleCreated) SendMessage(Handle, 0x001F, IntPtr.Zero, IntPtr.Zero);
                }
                else TabStop = savedTabStop;
            }
        }
        // With names a cell is wide enough for the longest of ArtCraft's, whatever the size of the text: 112 pixels at a line of 18.
        public Size GridCellSize { get { return new Size(showAppNames ? Math.Max(Font.Height * 56 / 9, iconSize + 24) : iconSize + 24, iconSize + (showAppNames ? Font.Height * 2 : 0) + 16); } }
        public IconGridView() { View = View.LargeIcon; AutoArrange = true; Alignment = ListViewAlignment.Top; LabelWrap = true; DoubleBuffered = true; }
        public void SetIconSize(int size) { iconSize = size; UpdateSpacing(); }
        protected override CreateParams CreateParams { get { CreateParams value = base.CreateParams; value.Style |= 0x0040; return value; } }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); if (largeArtwork != IntPtr.Zero) SendMessage(Handle, 0x1003, IntPtr.Zero, largeArtwork); UpdateSpacing(); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); UpdateSpacing(); }
        protected override void Dispose(bool disposing)
        {
            if (disposing && largeArtwork != IntPtr.Zero) {
                if (IsHandleCreated) SendMessage(Handle, 0x1003, IntPtr.Zero, IntPtr.Zero);
                ImageList_Destroy(largeArtwork); largeArtwork = IntPtr.Zero;
            }
            base.Dispose(disposing);
        }
        protected virtual IntPtr Upload(IList<Bitmap> artwork, int size) { return NativeArtwork.Create(artwork, size); }
        // What the icons were made of.
        protected Bitmap[] uploaded = new Bitmap[0];
        public void SetArtwork(IList<Bitmap> artwork, int size)
        {
            // They are there already, as after an Apply that changed other icons.
            if (size == iconSize && largeArtwork != IntPtr.Zero && uploaded.SequenceEqual(artwork)) return;
            // Upload straight BGRA directly at every size. Managed ImageList and
            // GetHicon conversion alter translucent edge colors in different ways.
            IntPtr replacement = IntPtr.Zero;
            try {
                replacement = Upload(artwork, size);
                IntPtr previous = largeArtwork; largeArtwork = replacement; replacement = IntPtr.Zero;
                if (IsHandleCreated) SendMessage(Handle, 0x1003, IntPtr.Zero, largeArtwork);
                if (previous != IntPtr.Zero) ImageList_Destroy(previous);
                uploaded = artwork.ToArray(); SetIconSize(size);
            }
            finally { if (replacement != IntPtr.Zero) ImageList_Destroy(replacement); }
        }
        protected override void WndProc(ref Message message)
        {
            if (inputBlocked && (message.Msg == 0x007B || message.Msg == 0x0114 || message.Msg == 0x0115 ||
                (message.Msg >= 0x0100 && message.Msg <= 0x0109) ||
                (message.Msg >= 0x0200 && message.Msg <= 0x020E) ||
                (message.Msg >= 0x00A0 && message.Msg <= 0x00AD))) {
                message.Result = IntPtr.Zero; return;
            }
            // WM_CONTEXTMENU covers right-click, Shift+F10 and the menu key.
            if (message.Msg == 0x007B && IconMenuRequested != null) {
                long position = message.LParam.ToInt64();
                IconMenuRequested(unchecked((int)position) == -1 ? (Point?)null : PointToClient(new Point(unchecked((short)position), unchecked((short)(position >> 16)))));
                message.Result = IntPtr.Zero; return;
            }
            // Consume Ctrl+wheel before the native list scrolls; ordinary wheel input still scrolls normally.
            if (message.Msg == 0x020A && (message.WParam.ToInt64() & 0x0008) != 0 && IconSizeWheel != null) {
                IconSizeWheel(unchecked((short)(message.WParam.ToInt64() >> 16)));
                message.Result = IntPtr.Zero; return;
            }
            base.WndProc(ref message);
        }
        void UpdateSpacing()
        {
            if (!IsHandleCreated) return;
            // Preserve native item text for filtering, tooltips and accessibility.
            // LVS_EX_HIDELABELS hides only its visual label in icon view.
            SendMessage(Handle, 0x1036, new IntPtr(0x00020000), new IntPtr(showAppNames ? 0 : 0x00020000));
            Size cell = GridCellSize;
            // LVM_SETICONSPACING includes the image itself plus room for two lines of text.
            SendMessage(Handle, 0x1035, IntPtr.Zero, new IntPtr((cell.Height << 16) | cell.Width));
            ArrangeIcons(ListViewAlignment.Top);
        }
    }

    sealed class LauncherGridView : IconGridView
    {
        readonly IList<Bitmap> artwork;
        // Each icon at the size it is drawn at. This grid draws them itself, so Windows' own list tells the size and holds none.
        Bitmap[] scaled = new Bitmap[0];
        protected override IntPtr Upload(IList<Bitmap> artwork, int size)
        {
            // Of a picture that was here at this size already the icon is there.
            Dictionary<Bitmap, Bitmap> had = new Dictionary<Bitmap, Bitmap>();
            if (size == IconSize) for (int i = 0; i < scaled.Length && i < uploaded.Length; i++) had[uploaded[i]] = scaled[i];
            Bitmap[] fresh = artwork.Where(picture => !had.ContainsKey(picture)).ToArray(), made = NativeArtwork.Scale(fresh, size); IntPtr list = NativeArtwork.Empty(size);
            for (int i = 0; i < fresh.Length; i++) had[fresh[i]] = made[i];
            made = artwork.Select(picture => had[picture]).ToArray();
            NativeArtwork.Free(had.Values.Except(made).ToArray()); scaled = made;
            return list;
        }
        // One app got another picture. Only its icon is made anew.
        public void Redraw(int index)
        {
            if (index >= scaled.Length) return;
            Bitmap made = NativeArtwork.Scale(new[] { artwork[index] }, IconSize)[0];
            if (scaled[index] != null) scaled[index].Dispose();
            scaled[index] = made; uploaded[index] = artwork[index];
            foreach (ListViewItem item in Items) if (item.ImageIndex == index) Invalidate(item.Bounds);
        }
        readonly ImageAttributes lighter = new ImageAttributes(), darker = new ImageAttributes(), faded = new ImageAttributes();
        ListViewItem hovered, pressed;
        bool showDevTag = true;
        // ---- Arranging: an app dragged with the left button goes where the mark shows when it is let go. ----
        ListViewItem dragged;
        int dropAt = -1, droppedAt;
        // Off while the apps are filtered: the order is of all of them.
        public bool CanReorder { get; set; }
        public bool Reordering { get { return dragged != null; } }
        // The app that moved, and the index among the items it goes in front of: the number of items for the end.
        public event Action<ListViewItem, int> Reordered;
        // Where an app let go at a point would go: in front of the first app whose middle is right of it on its row, or
        // of the first app of a later row.
        public int DropIndex(Point point)
        {
            for (int index = 0; index < Items.Count; index++) {
                Rectangle icon = IconArea(index, 0);
                Rectangle cell = Rectangle.Union(GetItemRect(index, ItemBoundsPortion.Entire), icon);
                if (point.Y < cell.Top || (point.Y < cell.Bottom && point.X < icon.Left + icon.Width / 2)) return index;
            }
            return Items.Count;
        }
        // The mark: a bar between two apps, as tall as an icon.
        public Rectangle DropMark(int index)
        {
            if (index < 0 || Items.Count == 0) return Rectangle.Empty;
            bool end = index >= Items.Count;
            Rectangle icon = IconArea(end ? Items.Count - 1 : index, 0);
            int between = Math.Max(4, (GridCellSize.Width - IconSize) / 2);
            int x = end ? icon.Right + between - 2 : icon.Left - between - 1;
            return new Rectangle(Math.Max(0, Math.Min(ClientSize.Width - 3, x)), icon.Top, 3, icon.Height);
        }
        void SetDrop(int index)
        {
            if (dropAt == index) return;
            Rectangle old = DropMark(dropAt);
            dropAt = index;
            if (!old.IsEmpty) Invalidate(old);
            Rectangle mark = DropMark(dropAt);
            if (!mark.IsEmpty) Invalidate(mark);
        }
        void EndDrag()
        {
            ListViewItem item = dragged;
            dragged = null; SetDrop(-1);
            if (Capture) Capture = false;
            if (item != null && item.ListView == this) Invalidate(item.Bounds);
        }
        // The carried app goes back to its place. The button is still down, and letting go of it then opens nothing.
        bool dragCancelled;
        public void CancelDrag() { if (dragged == null) return; dragCancelled = true; EndDrag(); SetPressed(null); }
        protected override void OnItemDrag(ItemDragEventArgs e)
        {
            base.OnItemDrag(e); becameDrag = true;
            ListViewItem item = e.Item as ListViewItem;
            if (e.Button != MouseButtons.Left || !CanReorder || InputBlocked || item == null || Items.Count < 2) return;
            dragged = item; Capture = true;
            Invalidate(item.Bounds);
            SetDrop(DropIndex(PointToClient(Cursor.Position)));
        }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (dragged != null && !Capture) EndDrag(); }
        // The native list tells of a click only once the time for a second one has passed, half a second. An app answers as the button
        // comes up over it, as a taskbar button does (WndProc). What the list then still has to say of that click opens nothing more.
        bool clickToTell, becameDrag;
        protected override void OnItemActivate(EventArgs e)
        {
            if (clickToTell) clickToTell = false; else OpenClicked(e);
        }
        // Letting go of a dragged app is not a click on the app under the pointer.
        void OpenClicked(EventArgs e)
        {
            bool meant = !strayPress && !dragCancelled; strayPress = false;
            if (dragged == null && Since(droppedAt) > 250 && meant) base.OnItemActivate(e);
            PressedWithShift = false;
        }
        // Whether Shift was held as the app that is opened now was pressed. The key can be up again as the button comes up.
        public bool PressedWithShift { get; private set; }
        // Milliseconds since then. The clock they are read from is negative for 25 days at a time, so the difference is taken
        // without a sign.
        static uint Since(int then) { return unchecked((uint)(Environment.TickCount - then)); }
        // The apps may have moved under the pointer. The second click of a double-click on what moved them is not meant for the
        // app that is there now. That is decided as the button goes down.
        int settledAt; Point settledOn = new Point(Int32.MinValue, Int32.MinValue); bool strayPress;
        public void Settle() { settledAt = Environment.TickCount; settledOn = Cursor.Position; }
        bool JustSettled
        {
            get {
                Size near = SystemInformation.DoubleClickSize; Point now = Cursor.Position;
                // The press may have waited until the apps had moved. Its own time counts.
                int since = unchecked(GetMessageTime() - settledAt);
                return since > -5000 && since < SystemInformation.DoubleClickTime && Math.Abs((long)now.X - settledOn.X) <= near.Width && Math.Abs((long)now.Y - settledOn.Y) <= near.Height;
            }
        }
        [DllImport("user32.dll")] static extern int GetMessageTime();
        // How far the grid is scrolled down, in pixels. It goes no further than its last row.
        public int ScrollTop
        {
            get { return IsHandleCreated ? GetScrollPos(Handle, 1) : 0; }
            set {
                if (!IsHandleCreated) return;
                ScrollRange range = new ScrollRange { Size = Marshal.SizeOf(typeof(ScrollRange)), Mask = 3 }; // SIF_RANGE | SIF_PAGE
                int last = GetScrollInfo(Handle, 1, ref range) ? Math.Max(0, range.Max - (int)range.Page + 1) : 0, by = Math.Max(0, Math.Min(value, last)) - GetScrollPos(Handle, 1);
                if (by != 0) SendMessage(Handle, 0x1014, IntPtr.Zero, new IntPtr(by)); // LVM_SCROLL
            }
        }
        [StructLayout(LayoutKind.Sequential)] struct ScrollRange { public int Size, Mask, Min, Max; public uint Page; public int Position, Track; }
        [DllImport("user32.dll")] static extern bool GetScrollInfo(IntPtr window, int bar, ref ScrollRange range);
        [DllImport("user32.dll")] static extern int GetScrollPos(IntPtr window, int bar);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, ref ItemText item);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct ItemText { public int Mask, Item, SubItem, State, StateMask; public string Text; public int Length, Image; public IntPtr Data; public int Indent, Group, Columns; public IntPtr ColumnList, Formats; public int GroupIndex; }
        // Assistive technology reads an app's name from Windows' own list, while the grid draws it from the tile. There a hidden
        // app says that it is hidden, and one of two with the same name where it is.
        public void NameHiddenTiles()
        {
            if (!IsHandleCreated) return;
            for (int index = 0; index < Items.Count; index++) {
                LauncherTile tile = Items[index] as LauncherTile;
                if (tile == null || !tile.Hidden && tile.Source.Where == null) continue;
                ItemText name = new ItemText { Text = tile.Text + (tile.Source.Where == null ? "" : ", " + tile.Source.Where) + (tile.Hidden ? LauncherForm.LauncherTexts.HiddenName : "") };
                SendMessage(Handle, 0x1074, new IntPtr(index), ref name); // LVM_SETITEMTEXTW
            }
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); NameHiddenTiles(); }
        // A hidden app's name: fainter than the others, and still readable.
        public Color FadedText
        {
            get {
                if (SystemInformation.HighContrast) return SystemColors.GrayText;
                for (double part = 0.50; part < 1; part += 0.05) {
                    Color color = AppAppearance.Mix(BackColor, ForeColor, part);
                    if (AppAppearance.Contrast(color, BackColor) >= 4.5) return color;
                }
                return ForeColor;
            }
        }
        Color devTagFill = Color.FromArgb(41, 100, 208), devTagText = Color.White;
        // Whether developer builds carry the "dev" pill, and the pill's colors. Its ring takes the list's background.
        public bool ShowDevTag { get { return showDevTag; } set { if (showDevTag == value) return; showDevTag = value; Invalidate(); } }
        public void SetDevTagColors(Color fill, Color text) { devTagFill = fill; devTagText = text; Invalidate(); }
        // Where the pill is drawn on a tile at rest, or an empty area when the tile has none.
        public Rectangle DevTagBounds(ListViewItem item)
        {
            AppEntry entry = item == null ? null : item.Tag as AppEntry;
            if (!showDevTag || entry == null || !entry.DeveloperBuild || item.ListView != this) return Rectangle.Empty;
            using (Graphics graphics = CreateGraphics()) return DevTag.Bounds(graphics, IconArea(item.Index, 0), IconSize);
        }
        Rectangle IconArea(int index, int inset)
        {
            Rectangle icon = GetItemRect(index, ItemBoundsPortion.Icon);
            int size = IconSize - inset * 2;
            return new Rectangle(icon.Left + (icon.Width - IconSize) / 2 + inset, icon.Top + (icon.Height - IconSize) / 2 + inset, size, size);
        }

        public LauncherGridView(IList<Bitmap> artwork)
        {
            this.artwork = artwork;
            Activation = ItemActivation.OneClick;
            OwnerDraw = true;
            // Blend each color toward white, keeping the original alpha (including SVG cutouts).
            const float lift = 0.30F;
            lighter.SetColorMatrix(new ColorMatrix {
                Matrix00 = 1 - lift, Matrix11 = 1 - lift, Matrix22 = 1 - lift,
                Matrix40 = lift, Matrix41 = lift, Matrix42 = lift
            });
            // A pressed icon keeps its alpha and loses some brightness.
            const float dim = 0.82F;
            darker.SetColorMatrix(new ColorMatrix { Matrix00 = dim, Matrix11 = dim, Matrix22 = dim });
            // A hidden app's icon: in gray, and mostly the background's color. Gray alone would leave a black and white icon as
            // it is. Its light and its dark parts both move toward the background.
            const float red = 0.299F, green = 0.587F, blue = 0.114F, kept = 0.32F;
            faded.SetColorMatrix(new ColorMatrix {
                Matrix00 = red, Matrix01 = red, Matrix02 = red, Matrix10 = green, Matrix11 = green, Matrix12 = green,
                Matrix20 = blue, Matrix21 = blue, Matrix22 = blue, Matrix33 = kept
            });
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { lighter.Dispose(); darker.Dispose(); faded.Dispose(); NativeArtwork.Free(scaled); }
            base.Dispose(disposing);
        }
        // While the left button is down on an app, its artwork is a little smaller and darker.
        void SetPressed(ListViewItem item)
        {
            if (pressed == item) return;
            ListViewItem old = pressed;
            pressed = item;
            if (old != null && old.ListView == this) Invalidate(old.Bounds);
            if (item != null) Invalidate(item.Bounds);
            // The native list waits in its own loop until the button comes up. Paint the change now.
            if (IsHandleCreated) Update();
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && !InputBlocked) SetPressed(GetItemAt(e.X, e.Y));
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            SetPressed(null);
            if (dragged != null) {
                ListViewItem item = dragged;
                int at = dropAt;
                droppedAt = Environment.TickCount;
                EndDrag();
                if (e.Button == MouseButtons.Left && at >= 0 && item.ListView == this && Reordered != null) Reordered(item, at);
            }
            base.OnMouseUp(e);
        }
        // True while the list paints or prints itself.
        bool painting;
        protected override void WndProc(ref Message message)
        {
            // While an app is carried, the moves and the button coming up are the drag's. WinForms' ListView lets go of
            // the mouse at every WM_MOUSEMOVE it handles, which ended the drag at the first move.
            if (dragged != null && (message.Msg == 0x0200 || message.Msg == 0x0202)) {
                long position = message.LParam.ToInt64();
                Point point = new Point(unchecked((short)(position & 0xFFFF)), unchecked((short)((position >> 16) & 0xFFFF)));
                if (message.Msg == 0x0200) {
                    SetHovered(null);
                    SetDrop(DropIndex(point));
                    message.Result = IntPtr.Zero;
                    return;
                }
                SetDrop(DropIndex(point));
                ListViewItem item = dragged;
                int at = dropAt;
                droppedAt = Environment.TickCount;
                EndDrag();
                SetPressed(null);
                if (at >= 0 && item.ListView == this && Reordered != null) Reordered(item, at);
                base.WndProc(ref message);
                return;
            }
            if (dragCancelled && message.Msg == 0x0202) { dragCancelled = false; droppedAt = Environment.TickCount; }
            // The native list handles a left press in its own loop. It returns once the button
            // is up or the press became a drag, so the press is over either way.
            if (message.Msg == 0x0201 || message.Msg == 0x0203) {
                bool first = message.Msg == 0x0201; long place = message.LParam.ToInt64();
                strayPress = JustSettled; dragCancelled = becameDrag = false;
                PressedWithShift = (message.WParam.ToInt64() & 0x0004) != 0; // MK_SHIFT
                try { base.WndProc(ref message); }
                finally { SetPressed(null); }
                // The second press of a double-click is no other click.
                if (!first) return;
                ListViewItem clicked = GetItemAt(unchecked((short)place), unchecked((short)(place >> 16)));
                clickToTell = clicked != null && !becameDrag;
                // A press that ended otherwise than with the button coming up, as when a dialog takes the mouse, is none either.
                if (clicked != null && clicked.Selected && !becameDrag && !InputBlocked && Control.MouseButtons == MouseButtons.None) OpenClicked(EventArgs.Empty);
                return;
            }
            // WM_PAINT, WM_PRINT and WM_PRINTCLIENT.
            if (message.Msg == 0x000F || message.Msg == 0x0317 || message.Msg == 0x0318) {
                bool outer = painting;
                painting = true;
                try { base.WndProc(ref message); }
                finally { painting = outer; }
                // The mark lies between the apps, where no item is drawn.
                if (message.Msg == 0x000F && dragged != null && !DropMark(dropAt).IsEmpty)
                    using (Graphics graphics = CreateGraphics()) using (Brush brush = new SolidBrush(devTagFill)) graphics.FillRectangle(brush, DropMark(dropAt));
                return;
            }
            base.WndProc(ref message);
        }
        void SetHovered(ListViewItem item)
        {
            if (hovered == item) return;
            ListViewItem old = hovered;
            hovered = item;
            if (old != null && old.ListView == this) Invalidate(old.Bounds);
            if (item != null) Invalidate(item.Bounds);
            if (SelectedItems.Count == 1) Invalidate(SelectedItems[0].Bounds);
        }
        public void ClearHover() { SetHovered(null); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragged != null) { SetHovered(null); SetDrop(DropIndex(e.Location)); return; }
            SetHovered(GetItemAt(e.X, e.Y));
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); ClearHover(); }
        protected override void OnKeyDown(KeyEventArgs e) { ClearHover(); base.OnKeyDown(e); }
        protected override void OnDrawItem(DrawListViewItemEventArgs e)
        {
            // The native list also asks for its items when its images or its spacing change: straight to the window, with
            // nothing erased, even while its redraw is off. Artwork drawn then lands on top of what the window shows, so a
            // changing icon size showed every icon twice until the next paint. Items are drawn in a paint only, and one
            // asked for outside a paint waits for the paint that follows.
            if (!painting) { Invalidate(e.Bounds); return; }
            LauncherTile tile = e.Item as LauncherTile;
            bool hidden = tile != null && tile.Hidden;
            bool down = !InputBlocked && (pressed == e.Item || dragged == e.Item);
            bool active = !down && !InputBlocked && (hovered == null ? e.Item.Selected : hovered == e.Item);
            // Return opens the selected app also while the pointer lights up another one: a frame tells it from the rest.
            bool framed = hidden ? active : !down && !active && !InputBlocked && e.Item.Selected && ContainsFocus;
            int index = e.Item.ImageIndex;
            if (index >= 0 && index < artwork.Count) {
                // At rest an icon is drawn as it was made for this size, and a lighter, darker or fainter one from its artwork.
                Bitmap image = (hidden || down || active || index >= scaled.Length ? null : scaled[index]) ?? artwork[index];
                // Shrink by the same whole number of pixels on every side so the artwork stays centered.
                int inset = down ? Math.Max(1, (int)Math.Round(IconSize * 0.04)) : 0;
                Rectangle destination = IconArea(e.ItemIndex, inset);
                e.Graphics.InterpolationMode = image.Size == destination.Size ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                e.Graphics.DrawImage(image, destination, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, hidden ? faded : down ? darker : active ? lighter : null);
                // A developer build's pill stays on its icon's corner, also while the icon is pressed.
                AppEntry entry = e.Item.Tag as AppEntry;
                if (showDevTag && entry != null && entry.DeveloperBuild)
                    DevTag.Draw(e.Graphics, destination, IconSize, hidden ? AppAppearance.Mix(BackColor, devTagFill, 0.4) : devTagFill, hidden ? FadedText : devTagText, BackColor);
                // Hidden, an app stays as faint under the pointer and in focus. A frame marks it there.
                if (framed) {
                    Rectangle frame = Rectangle.Intersect(Rectangle.Inflate(destination, 5, 5), e.Bounds);
                    SmoothingMode before = e.Graphics.SmoothingMode;
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    using (GraphicsPath shape = ScrollSkin.Rounded(new RectangleF(frame.Left + 0.5F, frame.Top + 0.5F, frame.Width - 1.5F, frame.Height - 1.5F), 6F)) using (Pen pen = new Pen(FadedText)) e.Graphics.DrawPath(pen, shape);
                    e.Graphics.SmoothingMode = before;
                }
            }
            if (ShowAppNames) {
                // Under the icon, in all of the cell. The list measures a name a little narrower than it is drawn here, which would cut it.
                Rectangle icon = IconArea(e.ItemIndex, 0);
                Rectangle label = new Rectangle(icon.Left + (icon.Width - GridCellSize.Width) / 2, GetItemRect(e.ItemIndex, ItemBoundsPortion.Label).Top, GridCellSize.Width, 2 * Font.Height);
                TextRenderer.DrawText(e.Graphics, e.Item.Text, Font, label, hidden ? FadedText : ForeColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis |
                    TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping);
            }
        }
    }

    // The status line. It counts what is written to it: the same words once more are a result as well. A screen reader says them
    // while the keys are elsewhere, as it does role=status on the page of the Mac and Linux.
    sealed class StatusLabel : Label
    {
        [ComImport, Guid("B5F8350B-0548-48B1-A6EE-88BD00B4A5E7")] class AccPropServices { }
        [ComImport, Guid("6E26E776-04F0-495D-80E4-3330352E3169"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAccPropServices { void SetPropValue(); void SetPropServer(); void ClearProps(); [PreserveSig] int SetHwndProp(IntPtr window, uint part, uint child, Guid property, object value); }
        [DllImport("user32.dll")] static extern void NotifyWinEvent(uint what, IntPtr window, int part, int child);
        const int Client = -4; // OBJID_CLIENT
        public StatusLabel() { UseMnemonic = false; }
        public int Written { get; private set; }
        public override string Text
        {
            get { return base.Text; }
            set {
                Written++; base.Text = value;
                // What comes in an empty text's place (StatusTextChanged) has been said by now.
                if (IsHandleCreated && Visible && !String.IsNullOrEmpty(value)) NotifyWinEvent(0x8019, Handle, Client, 0); // EVENT_OBJECT_LIVEREGIONCHANGED
            }
        }
        // What it says, to put it back after something that was given up: nothing has happened then.
        public KeyValuePair<string, int> Said { get { return new KeyValuePair<string, int>(Text, Written); } set { base.Text = value.Key; Written = value.Value; } }
        // Narrator says only words that are marked as live (LiveSetting, 1 for polite).
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { ((IAccPropServices)new AccPropServices()).SetHwndProp(Handle, unchecked((uint)Client), 0, new Guid("C12BCD8E-2A8E-4950-8AE7-3625111D58EB"), 1); }
            catch (COMException error) { Trace.WriteLine("BetterIcon status line: " + error.Message); }
        }
        // Windows itself answers what the label is, by its words. The answer of Windows Forms has no room for that mark.
        protected override void WndProc(ref Message m) { if (m.Msg == 0x003D) DefWndProc(ref m); else base.WndProc(ref m); } // WM_GETOBJECT
    }

    public sealed partial class LauncherForm : Form
    {
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr window);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr window);
        readonly WorkerClient worker;
        readonly NotifyIcon tray;
        readonly ContextMenuStrip trayMenu = new ContextMenuStrip();
        readonly ContextMenuStrip iconMenu = new ContextMenuStrip();
        readonly ToolStripMenuItem chooseAppIcon = new ToolStripMenuItem(Tips.ChangeIcon);
        readonly ToolStripMenuItem restoreIconDefault = new ToolStripMenuItem(RestoreItem(null));
        readonly ToolStripMenuItem hideApp = new ToolStripMenuItem(LauncherTexts.Hide);
        readonly ToolStripSeparator hideAppLine = new ToolStripSeparator();
        AppEntry iconMenuTarget;
        readonly PackPicker themes = new PackPicker(), fileThemes = new PackPicker();
        readonly PackPreviewStore previewStore;
        readonly LauncherGridView apps;
        // Every app the Launcher can show, in its order, the hidden ones too.
        readonly List<LauncherTile> appTiles = new List<LauncherTile>();
        readonly List<Bitmap> appArtwork = new List<Bitmap>();
        // Stamp names the file with its size and modification time (ThumbnailCache.Stamp), or is null when it can't be read.
        // StandIn: the picture couldn't be read, and another one stands in for it.
        sealed class ArtworkSource { public string Path, Stamp; public int Index, MaximumSize; public bool StandIn; }
        readonly List<ArtworkSource> appSources = new List<ArtworkSource>();
        // Decoded artwork kept across pack changes and redraws of the grids, 64 MB at most.
        readonly ThumbnailCache thumbnails = new ThumbnailCache(64L * 1024 * 1024);
        bool renderingArtwork;
        readonly Label filterHint = new Label();
        readonly LinkLabel launcherShortcut = new LinkLabel();
        readonly StatusLabel status = new StatusLabel();
        readonly Button apply = new Button();
        readonly EventWaitHandle showEvent, stopEvent, installStopEvent;
        readonly System.Windows.Forms.Timer dismissTimer = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer packCheckTimer = new System.Windows.Forms.Timer { Interval = 60000 };
        readonly string preferencesPath;
        readonly string fixtureLog;
        RunningTaskbarIcons runningTaskbarIcons;
        readonly bool startInTray;
        readonly bool automaticPackChecks;
        Catalog catalog;
        // The developer builds ArtCraft Launcher has installed, and its list's stamp when they were read.
        AppEntry[] developerBuilds = new AppEntry[0];
        string developerStamp;
        Preferences preferences = new Preferences();
        GlobalHotkey hotkey;
        bool busy, exiting, notified;
        bool checkingPackUpdates;
        int packCheckGeneration;
        DateTime nextPackCheck;
        static readonly Size DefaultWindowSize = new Size(900, 818);
        // The Launcher at its smallest: the shortcut takes two lines beside the eye and the gear, and a row of small icons shows whole.
        static readonly Size LauncherMinimum = new Size(300, 260), ManageMinimum = new Size(790, 570);
        Size displayedPageSize;
        bool openingPopup;
        Point? trayAnchor;
        string filterText = "";
        readonly Color ink = Color.FromArgb(26, 39, 58), accent = Color.FromArgb(41, 100, 208);

        public LauncherForm(string source, FixtureConfig fixture, bool hidden, EventWaitHandle show, EventWaitHandle stop)
            : this(source, fixture, hidden, show, stop, null) { }

        public LauncherForm(string source, FixtureConfig fixture, bool hidden, EventWaitHandle show, EventWaitHandle stop, EventWaitHandle installStop)
        {
            apps = new LauncherGridView(appArtwork);
            worker = new WorkerClient(source, fixture); startInTray = hidden; showEvent = show; stopEvent = stop; installStopEvent = installStop;
            fixtureSettings = fixture; sourceDirectory = source;
            // A test copy never looks at the real desktop: it finds no windows unless a check gives it some.
            openWindows = fixture == null ? (Func<IList<OpenWindow>>)RunningApp.Windows : () => new OpenWindow[0];
            storeApps = fixture == null ? (Func<string, KeyValuePair<string, string>[]>)StoreApps.Installed : only => new KeyValuePair<string, string>[0];
            automaticPackChecks = fixture == null || fixture.AutomaticPackChecks;
            string state = fixture == null ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BetterIcon-Craft Apps") : fixture.StateDirectory;
            // Before anything lists the apps: the further apps of ArtCraft Launcher's catalog and of the published list.
            stateDirectory = state;
            UseKnownApps();
            // WebP support, where Windows has no WebP decoder, is installed under the state folder, which updates keep.
            LibWebP.Configure(Path.Combine(source, "LibWebP.ini"), state);
            stateDirectory = state;
            // The apps and packs as the last start left them (StartupCatalog): this start shows them at once.
            if (fixture == null || fixture.SavedCatalog) { savedCatalogPath = Path.Combine(state, StartupCatalog.FileName); savedCatalogBuild = StartupCatalog.BuildOf(source); }
            if (fixture == null || fixture.LauncherDirectory != null)
                worker.Launcher = launcherIcons = new LauncherIcons(fixture == null ? LauncherIcons.Folder : fixture.LauncherDirectory, ShortcutPlaces.Of("CurrentUser", fixture == null ? null : fixture.ShortcutDirectory, fixture == null ? null : state));
            catalogSaveTimer.Tick += delegate { KeepCatalog(); GiveLauncherIcons(); };
            preferencesPath = Path.Combine(state, "tray-preferences.json");
            previewStore = new PackPreviewStore(source, state);
            themes.EnablePreviews(previewStore); fileThemes.EnablePreviews(previewStore, true);
            trayMenu.Opening += delegate {
                ShowCurrentDeveloperBuilds(); FillTrayMenu();
                // The menu leads to Manage Icons, whose artwork is decoded while an item is picked.
                Task decoding = DecodeWaiting();
            };
            library = new PackLibrary(Path.Combine(state, "packs"));
            if (fixture != null) fixtureLog = Path.Combine(state, "tray-events.jsonl");
            preferences = ReadPreferences() ?? preferences;
            UseAddedApps();
            // What would act by itself stays off with new settings in the place of the user's own (see also InitializeLoginItem).
            if (settingsTrouble != null) { preferences.AutoReapplyShared = false; preferences.CheckForUpdates = false; }
            if (preferences.Hotkey == null) preferences.Hotkey = new HotkeySettings();
            // Earlier versions showed the chosen pack in the Launcher. Keep that look after an upgrade.
            // With no chosen pack nothing was applied. The empty name records that, so a pack that is
            // only chosen later does not become the Launcher's pack at the next start.
            if (preferences.AppliedTheme == null) preferences.AppliedTheme = preferences.Theme ?? "";
            Text = "BetterIcon for ArtCraft"; Name = "BetterIconLauncher";
            Font = new Font("Segoe UI", 10F); ForeColor = ink; BackColor = Color.FromArgb(244, 247, 251);
            AutoScaleMode = AutoScaleMode.Font; FormBorderStyle = FormBorderStyle.None;
            ClientSize = DefaultWindowSize; MinimumSize = LauncherMinimum;
            // Keep a small exposed client margin so child controls cannot consume
            // the native edge hit tests. Font autoscaling scales this margin too.
            Padding = new Padding(8);
            StartPosition = FormStartPosition.Manual; ControlBox = false; MaximizeBox = false; MinimizeBox = false;
            KeyPreview = true; Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            BuildWindow();
            tray = new NotifyIcon { Icon = Icon, Text = "BetterIcon for ArtCraft", Visible = true, ContextMenuStrip = trayMenu };
            // MouseUp sees both releases of a double-click, just like two clicks.
            tray.MouseUp += delegate(object sender, MouseEventArgs e) {
                trayAnchor = Cursor.Position;
                if (e.Button == MouseButtons.Left) ToggleAboveTray(trayAnchor.Value);
            };
            // The right button opens the tray menu when it comes up. The developer builds are looked at when it goes down,
            // so a menu that gains or loses items is already at its final size when Windows places it.
            tray.MouseDown += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Right) { ShowCurrentDeveloperBuilds(); FillTrayMenu(); } };
            // Focus changes on mouse-down. Wait for mouse-up so a second tray
            // click can hide the still-visible popup instead of reopening it.
            dismissTimer.Interval = 100;
            dismissTimer.Tick += delegate {
                if (ContainsFocus) { dismissTimer.Stop(); return; }
                if (fixture != null && fixture.KeepOpenForAutomation) { dismissTimer.Stop(); return; }
                if (Control.MouseButtons != MouseButtons.None || MenuOpen || Changing || permissionAsked || DialogOpen || PackListOpen || AppearanceMenuOpen) return;
                dismissTimer.Stop(); Hide();
            };
            // Any balloon of BetterIcon's opens Manage Icons, where its message is on the status line.
            tray.BalloonTipClicked += delegate { ShowSettings(); };
            Deactivate += delegate { TraceFixture("Deactivated"); if (Visible) dismissTimer.Start(); };
            Activated += delegate { dismissTimer.Stop(); TraceFixture("Activated"); TellWaiting(); };
            // A window that hides leaves the Settings page: it opens on its tabs again.
            letGoTimer.Tick += delegate { LetGo(); };
            VisibleChanged += delegate { letGoTimer.Enabled = !Visible; if (!Visible) { dismissTimer.Stop(); CloseAppSettings(false); KeepIconSize(); } TraceFixture(Visible ? "Shown" : "Hidden"); TellWaiting(); };
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (!exiting && e.CloseReason == CloseReason.UserClosing) {
                    e.Cancel = true; Hide();
                    if (!notified) { tray.ShowBalloonTip(2500, "BetterIcon", "BetterIcon goes on in the tray. Click its icon to open it.", ToolTipIcon.Info); notified = true; }
                }
            };
            // What is on screen as BetterIcon closes is what the next start shows first.
            FormClosed += delegate { KeepIconSize(); KeepCatalog(); };
            FormClosed += delegate { if (hotkey != null) hotkey.Dispose(); dismissTimer.Stop(); dismissTimer.Dispose(); tray.Visible = false; tray.Dispose(); trayMenu.Dispose(); iconMenu.Dispose(); packMenu.Dispose(); };
            BuildTrayMenu(); FillTrayMenu(); InitializeAppearance(); InitializeRoundedWindow();
        }

        // Out of sight for five minutes, BetterIcon lets go of the artwork it decoded. What stays are the icons its two tabs show.
        readonly System.Windows.Forms.Timer letGoTimer = new System.Windows.Forms.Timer { Interval = 5 * 60 * 1000 };
        void LetGo()
        {
            if (Visible || busy) return;
            letGoTimer.Stop(); thumbnails.Clear(); previewStore.LetGo();
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce; GC.Collect();
        }
        // Another start, --stop and Setup each set an event. Windows calls then, and nothing asks for them meanwhile.
        readonly List<RegisteredWaitHandle> heard = new List<RegisteredWaitHandle>();
        void Hear(EventWaitHandle signal, Action act)
        {
            if (signal == null) return;
            heard.Add(ThreadPool.RegisterWaitForSingleObject(signal, delegate {
                try { BeginInvoke(new Action(delegate { if (!IsDisposed && !Disposing) act(); })); }
                // The window has closed meanwhile.
                catch (InvalidOperationException) { }
            }, null, Timeout.Infinite, false));
        }
        public void Start()
        {
            // ApplicationContext keeps the message loop alive while the popup is
            // hidden; creating its handle also enables asynchronous UI callbacks.
            CreateHandle();
            Hear(showEvent, delegate {
                TraceFixture("Show signal"); ShowManager();
                // A later Setup may have handed over new downloads.
                if (!setupDownloading) setupDownloadsTask = StartSetupDownloads();
            });
            Hear(stopEvent, ExitLauncher); Hear(installStopEvent, RequestExternalStop);
            hotkey = new GlobalHotkey(delegate { ShowAtCursor(Cursor.Position); });
            string error;
            hotkey.TrySet(preferences.Hotkey, out error);
            UpdateHotkeyHint();
            InitializeLoginItem();
            OpenReapplyStore();
            // Fixtures leave this PC's taskbar alone.
            if (fixtureSettings == null) Task.Run(() => BetterIcon.Windows.TaskbarPins.Return());
            BeginInvoke(new Action(async delegate {
                // The apps and packs of the last start are drawn before the window opens, so that it opens complete. They are
                // read again in the background while the window is in use. Without them, as after an update, the window
                // opens first and they are read before it can be used. Either way, what follows starts once they have
                // been read.
                bool kept = ShowSavedCatalog();
                // After an update the window opens where the version is.
                updateHandover = UpdateHandover.Take(stateDirectory);
                if (!startInTray) { ShowManager(); if (updateHandover != null) pages.SelectedTab = settingsPage; }
                else { letGoTimer.Start(); if (kept) { PrepareLauncher(); GridsAhead(); } }
                if (kept) { catalogConfirmation = ConfirmCatalog(); await catalogConfirmation; }
                else await RefreshCatalog();
                await RestoreChosenPacks();
                // What was chosen on Setup's optional downloads page downloads now, in the background.
                setupDownloadsTask = StartSetupDownloads();
                // Checks for app updates run whether or not pack checks do.
                StartUpdateWatch();
                // Later, in the background: copies of downloaded packs that an earlier update left on disk are removed.
                StartPackSweep();
                TellUpdateResult();
                StartUpdateChecks();
                if (!automaticPackChecks || IsDisposed || Disposing) return;
                packCheckTimer.Tick += async delegate {
                    if (DateTime.UtcNow >= nextPackCheck) await CheckForPackUpdates();
                };
                packCheckTimer.Start();
                await CheckForPackUpdates();
            }));
        }

        // A start in the tray gets the Launcher ready: its controls have their windows, and their places at the size it opens with, and
        // it has been drawn once, onto a picture nobody sees. The first press of its keys then takes as long as every later one.
        void PrepareLauncher()
        {
            CreateWindows(pages);
            ApplyPageBounds(new Rectangle(Location, PreferredPageSize(true)));
            using (Bitmap unseen = new Bitmap(Math.Max(1, launcherPage.Width), Math.Max(1, launcherPage.Height))) launcherPage.DrawToBitmap(unseen, new Rectangle(Point.Empty, unseen.Size));
        }
        // Where the tray icon opens Manage Icons, its grids are made some seconds after a start in the tray, behind whatever else
        // starts with Windows: they are there as the icon is first clicked.
        async void GridsAhead()
        {
            if (!ManageIsLarger) return;
            await Task.Delay(5000);
            await DecodeWaiting(true);
            while (GridsWait && !IsDisposed && !Disposing && !busy && !Visible) { DrawWaiting(true); await Task.Delay(30); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) worker.Close();
            if (disposing && runningTaskbarIcons != null) runningTaskbarIcons.Dispose();
            if (disposing && manageWheel != null) { Application.RemoveMessageFilter(manageWheel); Application.RemoveMessageFilter(heldReturn); manageWheel = null; }
            if (disposing) { foreach (RegisteredWaitHandle wait in heard) wait.Unregister(null); letGoTimer.Dispose(); launcherResultTimer.Dispose(); packCheckTimer.Dispose(); manageReady.Dispose(); iconSizeKept.Dispose(); workDelay.Dispose(); if (iconWorker != null) iconWorker.Dispose(); StopUpdateChecks(); catalogSaveTimer.Dispose(); if (packSweepTimer != null) packSweepTimer.Dispose(); loadingDelay.Dispose(); StopUpdateWatch(); DisposeRoundedWindow(); if (hotkey != null) hotkey.Dispose(); DisposeAppearance(); ClearAppArtwork(); ClearPackArtwork(); ClearFileArtwork(); thumbnails.Clear(); }
            base.Dispose(disposing);
        }

        void TraceFixture(string action, Point? anchor = null)
        {
            if (fixtureLog == null) return;
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(fixtureLog));
                File.AppendAllText(fixtureLog, new JavaScriptSerializer().Serialize(new { Event = action, Utc = DateTime.UtcNow.ToString("o"), Visible, ContainsFocus, Bounds = new { Left, Top, Width, Height }, Anchor = anchor, WorkingArea = anchor.HasValue ? (Rectangle?)Screen.FromPoint(anchor.Value).WorkingArea : null }) + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        void ConfigureFooterLink(LinkLabel link, string description)
        {
            link.AutoSize = true; link.TabStop = true; link.UseMnemonic = false;
            link.LinkBehavior = LinkBehavior.HoverUnderline; link.Tag = "SecondaryText";
            link.AccessibleDescription = description; appearanceTips.SetToolTip(link, description);
        }
        void BuildWindow()
        {
            pages.Dock = DockStyle.Fill; pages.SizeMode = TabSizeMode.Fixed; pages.ItemSize = new Size(420, 38);
            pages.DrawMode = TabDrawMode.OwnerDrawFixed; pages.DrawItem += DrawPageTab;
            pages.HandleCreated += delegate { tabHeaderSize = Size.Empty; };
            // Updating ItemSize from TabControl.SizeChanged re-enters native layout.
            // Resize only once layout settles, after showing or a user resize.
            ResizeEnd += delegate { FinishWindowResize(); TraceFixture("Resized"); };
            launcherPage.BackColor = Color.White; launcherPage.Padding = new Padding(18, 18, 18, 12);
            settingsPage.BackColor = BackColor;
            pages.TabPages.AddRange(new[] { launcherPage, settingsPage }); Controls.Add(pages);
            apps.Dock = DockStyle.Fill; apps.ShowAppNames = preferences.ShowAppNames; apps.ShowDevTag = preferences.ShowDevTag; apps.SetIconSize(preferences.IconSize);
            apps.MultiSelect = false; apps.HideSelection = false;
            apps.BorderStyle = BorderStyle.None; apps.BackColor = Color.White; apps.ShowItemToolTips = true; apps.AccessibleName = "Your apps";
            apps.ItemActivate += delegate { OpenSelected(apps.PressedWithShift); };
            apps.IconSizeWheel += ChangeIconSizeFromWheel;
            manageWheel = new ManageWheelFilter(this); Application.AddMessageFilter(manageWheel); Application.AddMessageFilter(heldReturn);
            filterHint.Dock = DockStyle.Top; filterHint.Height = 42; filterHint.Text = LookingForApps;
            filterHint.TextAlign = ContentAlignment.MiddleLeft;
            filterHint.SizeChanged += delegate { FitFilterHint(); };
            ConfigureFooterLink(launcherShortcut, LauncherTexts.ShortcutTip);
            launcherShortcut.Margin = Padding.Empty;
            launcherShortcut.LinkClicked += delegate { if (launcherLeft != null) ShowLauncherLeft(); else ChangeHotkey(); };
            inFront = () => ActiveForm == this;
            launcherResultTimer.Tick += delegate { launcherResultTimer.Stop(); if (inFront()) ForgetResult(false); };
            // Its shortcut on the left, and the eye, Help and the Settings gear on the right, placed by PlaceLauncherFooter.
            launcherFooter.Name = "LauncherFooter"; launcherFooter.Dock = DockStyle.Bottom; launcherFooter.Margin = Padding.Empty; launcherFooter.Height = 29;
            launcherFooter.Controls.Add(launcherShortcut); launcherFooter.Controls.Add(launcherEye); launcherFooter.Controls.Add(launcherHelp); launcherFooter.Controls.Add(launcherSettings);
            launcherShortcut.TabIndex = 0; launcherEye.TabIndex = 1; launcherHelp.TabIndex = 2; launcherSettings.TabIndex = 3;
            launcherEye.BringToFront(); launcherHelp.BringToFront(); launcherSettings.BringToFront();
            launcherFooter.Controls.Add(launcherSaid); launcherSaid.SendToBack();
            launcherFooter.Layout += delegate { PlaceLauncherFooter(); };
            launcherPage.Controls.Add(apps); launcherPage.Controls.Add(filterHint); launcherPage.Controls.Add(launcherFooter);
            BuildSettingsPage();
            BuildSettingsLinks();
            BuildEye();
            BuildShowLeft();
            ExplainControls();
            BuildLoadingIndicator(); BuildWorkBar();
            BuildFeet();
            iconMenu.ShowItemToolTips = true; iconMenu.Items.Add(chooseAppIcon); iconMenu.Items.Add(restoreIconDefault);
            iconMenu.Items.Add(hideAppLine); iconMenu.Items.Add(renameApp); iconMenu.Items.Add(hideApp);
            // An app the user added, beyond ArtCraft's, can leave BetterIcon again. Nothing is uninstalled.
            iconMenu.Items.Add(removeFromBetterIconLine); iconMenu.Items.Add(removeFromBetterIcon);
            removeFromBetterIcon.ToolTipText = BeyondTexts.RemoveItemTip;
            removeFromBetterIcon.Click += async delegate { AppEntry target = iconMenuTarget; if (!busy && target != null) await FromLauncher(() => RemoveAddedApp(target.Application, true)); };
            renameApp.Click += async delegate { await FromLauncher(() => { RenameTarget(); return Task.FromResult(0); }); };
            hideApp.ToolTipText = LauncherTexts.HideTip;
            hideApp.Click += async delegate { await FromLauncher(() => { HideOrShowTarget(); return Task.FromResult(0); }); };
            apps.Reordered += async (moved, before) => await FromLauncher(() => { ReorderApps(moved, before); return Task.FromResult(0); });
            chooseAppIcon.Click += async delegate { AppEntry target = iconMenuTarget; if (!busy && target != null) await ChooseAppIcon(target, iconMenuOnLauncher); };
            restoreIconDefault.Click += async delegate {
                AppEntry target = iconMenuTarget;
                if (busy || target == null) return;
                if (iconMenuOnLauncher) await ChangeTile(target, null); else await RestoreIcons(target.Application);
            };
            apps.IconMenuRequested += point => ShowIconMenu(apps, point);
            packPreview.IconMenuRequested += point => ShowIconMenu(packPreview, point);
            // The window takes a tab's size before the tab shows. The tab is then laid out and drawn once, at that size,
            // instead of at the size of the tab it replaces and again at its own.
            pages.Selecting += (sender, e) => {
                ReadyPage(e.TabPage);
                if (Visible && !openingPopup && WindowState == FormWindowState.Normal) RestorePageAtDivider(e.TabPage);
            };
            pages.SelectedIndexChanged += delegate {
                pages.Invalidate(); ForgetResult(false);
                if (busy) ShowLoading(true, null);
                if (pages.SelectedTab == launcherPage) apps.Focus();
            };
        }
        ThemeEntry SelectedTheme { get { return themes.Chosen as ThemeEntry; } }
        // Null is the first row, the original file icons.
        ThemeEntry SelectedFileTheme { get { return fileThemes.Chosen as ThemeEntry; } }
        bool PackListOpen { get { return themes.DroppedDown || fileThemes.DroppedDown; } }
        // A menu that has the keys and the wheel. The one of BetterIcon's own icon is apart (AppearanceMenuOpen).
        bool MenuOpen { get { return trayMenu.Visible || iconMenu.Visible || packMenu.Visible || launcherMenu.Visible; } }
        // A dialog lies over the window. It is disabled in Windows then, while WinForms' own Enabled still says true.
        bool DialogOpen { get { return !Enabled || (IsHandleCreated && !IsWindowEnabled(Handle)); } }
        static bool IsAdministrator() { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
        // What had the keys as work began. Work disables that control, and Windows then hands the keys to the next one that can
        // take them, such as the link that opens the project's page. So nothing has them meanwhile, and they are given back.
        Control keysBefore;
        [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
        Control KeysAt()
        {
            Control at = ActiveControl;
            for (var inner = at as ContainerControl; inner != null && inner.ActiveControl != null; inner = at as ContainerControl) at = inner.ActiveControl;
            return at;
        }
        void GiveKeysBack()
        {
            Control held = keysBefore;
            if (held == null || busy || !IsHandleCreated || GetActiveWindow() != Handle) return;
            keysBefore = null;
            // Whoever went on to something else meanwhile stays there.
            if (KeysAt() != null) return;
            // The button that had them can be gone, as Restore is once the original icons are back.
            if (!held.CanFocus) held = AppSettingsOpen ? (Control)appSettingsBack : pages.SelectedTab == launcherPage ? (Control)apps : themes;
            if (held.CanFocus) held.Focus();
        }
        // When the window comes back and nothing had the keys, as after a dialog of that work, Windows Forms gives them to the first
        // control there is.
        bool leftWithoutKeys;
        protected override void OnDeactivate(EventArgs e) { leftWithoutKeys = ActiveControl == null; base.OnDeactivate(e); }
        protected override void OnActivated(EventArgs e)
        {
            if (leftWithoutKeys && keysBefore != null) { ActiveControl = null; Focus(); }
            base.OnActivated(e); GiveKeysBack(); launcherResultUnseen = false;
            if (launcherResult != null && launcherLeft == null && !launcherResultTimer.Enabled) launcherResultTimer.Start();
        }
        void SetBusy(bool value, string message) { onlyLooking = false; ShowBusy(value, message); }
        // As SetBusy(true), for work that only fetches or looks: a pack, or the apps and packs there are. Nothing of the user's changes
        // meanwhile, so the Launcher goes on finding and opening apps, and the window can be left. What changes icons, packs or
        // settings waits for the end as ever.
        void SetLooking(string message) { onlyLooking = true; ShowBusy(true, message); }
        bool onlyLooking;
        // Work that holds the Launcher too.
        bool Changing { get { return busy && !onlyLooking; } }
        void ShowBusy(bool value, string message)
        {
            if (value) { KeepIconSize(); apps.CancelDrag(); }
            Control held = value && !busy ? KeysAt() : null;
            busy = value; apply.Enabled = themes.Enabled = fileThemes.Enabled = !value;
            // An operation may change the apps and packs. A reading in the background starts again once it is over
            // (ConfirmCatalog), and what it leaves on screen is kept for the next start.
            if (value) catalogEpoch++; else KeepCatalogSoon();
            if (value) { iconMenu.Close(); packMenu.Close(); iconMenuTarget = null; chooseAppIcon.Enabled = restoreIconDefault.Enabled = renameApp.Enabled = hideApp.Enabled = false; }
            iconSizeSlider.Enabled = iconSizeValue.Enabled = resetIconSize.Enabled = !value;
            showAppNames.Enabled = !value;
            launcherShortcut.Enabled = !value && hotkey != null;
            launcherSettings.Enabled = manageSettings.Enabled = updateNote.Enabled = settingsUpdateNote.Enabled = !value;
            UpdateEye();
            // Shortcuts that changed during this operation are looked at now, except those BetterIcon wrote itself.
            if (!value) { ownWritesUntil = DateTime.UtcNow + BackgroundTime(10); FlushShortcutEvents(); }
            SetAppearanceBusy(value);
            UpdatePackButtons();
            // The offer's link follows the window: an operation that showed the offer while it ran leaves it usable.
            if (webpInstall != null) webpInstall.Enabled = !value && !webpInstalling;
            if (!String.IsNullOrEmpty(message)) status.Text = message;
            UseWaitCursor = Changing; BuildTrayMenu();
            // WS_DISABLED paints native list views in system colors. Pause input
            // instead so artwork, labels and theme updates keep their normal paint.
            apps.InputBlocked = Changing; packPreview.InputBlocked = filePreview.InputBlocked = value;
            apps.CanReorder = CanReorderApps;
            if (held != null && !held.CanFocus && held.Visible) {
                bool here = ContainsFocus;
                keysBefore = held; ActiveControl = null;
                if (here) Focus();
            }
            else if (!value) GiveKeysBack();
            ShowLoading(value, message);
            // WebP support that arrived during this operation: the packs are read again now that it is over.
            if (!value && reloadPending && IsHandleCreated && !IsDisposed) BeginInvoke(new Action(async delegate { await ReloadWhenIdle(); }));
            if (!value) { ShowWork(); TellWaiting(); }
        }
        // What became of BetterIcon's own files that could not be read, by title and text. The user is told of each once, when
        // the window is up and nothing else is open or under way, so a start at login waits with it.
        readonly Queue<KeyValuePair<string, string>> toTell = new Queue<KeyValuePair<string, string>>();
        bool telling;
        void TellWhenUp(string title, string text) { toTell.Enqueue(new KeyValuePair<string, string>(title, text)); TellWaiting(); }
        void TellWaiting()
        {
            if (toTell.Count == 0 || !IsHandleCreated || IsDisposed || Disposing) return;
            BeginInvoke(new Action(delegate {
                while (toTell.Count > 0 && Visible && !busy && !DialogOpen && !IsDisposed && !Disposing) {
                    KeyValuePair<string, string> told = toTell.Dequeue();
                    telling = true;
                    try { AppAppearance.Message(this, told.Key, told.Value, appearancePalette); }
                    finally { telling = false; }
                }
            }));
        }
        public void ToggleAboveTray(Point anchor)
        {
            TraceFixture("Tray click");
            dismissTimer.Stop(); trayAnchor = anchor;
            if (DialogOpen) { ActivateDialog(); return; }
            if (Visible && WindowState != FormWindowState.Minimized) { Hide(); return; }
            ShowPopup(anchor, false, preferLargerPage: true);
        }
        public void ShowManager()
        {
            Rectangle work = Screen.FromPoint(trayAnchor ?? Cursor.Position).WorkingArea;
            Point anchor = trayAnchor ?? new Point(work.Right, work.Bottom);
            ShowPopup(anchor, false);
        }
        public void ShowAtCursor(Point cursor) { ShowPopup(cursor, true); }
        Size PreferredPageSize(bool launcher)
        {
            Size size = launcher ? preferences.LauncherWindowSize : preferences.ManageWindowSize;
            if (size.Width <= 0 || size.Height <= 0) size = DefaultWindowSize;
            Size minimum = launcher ? LauncherMinimum : ManageMinimum;
            return new Size(Math.Max(size.Width, minimum.Width), Math.Max(size.Height, minimum.Height));
        }
        // page: the tab the bounds are for, when it is not the selected one yet.
        void ApplyPageBounds(Rectangle bounds, TabPage page = null)
        {
            page = page ?? pages.SelectedTab;
            Size minimum = page == launcherPage ? LauncherMinimum : ManageMinimum;
            // One layout, at the end: a new minimum size, the new bounds and the tab headers' new width would each lay
            // the tab out again, at sizes it never shows at.
            // A tab that shows also lays its containers out once for each control in them that becomes visible.
            List<Control> held = new List<Control>();
            // The tabs are not painted until they have their place: nothing shows half way. They cover the window but
            // for its edge, and they are a child window: holding the painting of the window itself would let what is
            // behind it show through.
            bool paintHeld = Visible && IsHandleCreated && pages.IsHandleCreated && pages.Visible && !pagesHeld;
            if (paintHeld) { pagesHeld = true; SendTabMessage(pages.Handle, 0x000B, IntPtr.Zero, IntPtr.Zero); } // WM_SETREDRAW
            SuspendLayout(); pages.SuspendLayout();
            if (page != null) HoldLayout(page, held);
            try {
                // A larger minimum set first would resize the window by itself, before it gets its bounds.
                MinimumSize = Size.Empty;
                Bounds = bounds;
                MinimumSize = new Size(Math.Min(minimum.Width, bounds.Width), Math.Min(minimum.Height, bounds.Height));
                ResumeLayout(true);
                SizeTabs();
            }
            finally {
                pages.ResumeLayout(true);
                Size arranged;
                if (page != null && arrangedAt.TryGetValue(page, out arranged) && arranged == page.Size) {
                    // From the inside out: a container that lays itself out while those around it still wait does not
                    // make them lay out again, and each already has the size it was last arranged at.
                    for (int index = held.Count - 1; index >= 0; index--) held[index].ResumeLayout(true);
                }
                // The tab has a new size. From the outside in: each container has its size before it places what it holds.
                else foreach (Control container in held) container.ResumeLayout(true);
                if (page != null) arrangedAt[page] = page.Size;
                if (paintHeld) {
                    pagesHeld = false; SendTabMessage(pages.Handle, 0x000B, new IntPtr(1), IntPtr.Zero);
                    // Everything at once, now: invalidate, erase, all children, update now.
                    RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, 0x0001 | 0x0004 | 0x0080 | 0x0100);
                }
            }
            displayedPageSize = Size;
        }
        // The size each tab's contents were last arranged at.
        readonly Dictionary<TabPage, Size> arrangedAt = new Dictionary<TabPage, Size>();
        static void HoldLayout(Control container, List<Control> held)
        {
            container.SuspendLayout(); held.Add(container);
            foreach (Control child in container.Controls) if (child.Controls.Count > 0) HoldLayout(child, held);
        }
        void RestorePageAtDivider(TabPage page = null)
        {
            bool launcher = (page ?? pages.SelectedTab) == launcherPage;
            Point topCenter = new Point(Left + Width / 2, Top);
            ApplyPageBounds(PopupPlacement.AtTabDivider(PreferredPageSize(launcher), PreferredPageSize(!launcher),
                topCenter, Screen.FromPoint(topCenter).WorkingArea), page);
        }
        void FinishWindowResize()
        {
            if (!Visible || WindowState != FormWindowState.Normal) return;
            if (Size != displayedPageSize) {
                if (pages.SelectedTab == launcherPage) preferences.LauncherWindowSize = Size;
                else preferences.ManageWindowSize = Size;
                try { WritePreferences(); }
                catch (IOException) { status.Text = "Window size changed for this session, but could not be saved."; }
                catch (UnauthorizedAccessException) { status.Text = "Window size changed for this session, but could not be saved."; }
            }
            RestorePageAtDivider();
        }
        void ActivateDialog()
        {
            foreach (Form dialog in OwnedForms) if (dialog.Visible) { dialog.Activate(); return; }
            // Windows' own dialogs, such as the one that picks a file, are not among them.
            if (IsHandleCreated) SetForegroundWindow(GetLastActivePopup(Handle));
        }
        bool ManageIsLarger { get { Size launcher = PreferredPageSize(true), manage = PreferredPageSize(false); return (long)manage.Width * manage.Height > (long)launcher.Width * launcher.Height; } }
        // page: the tab to open on. Without one the Launcher opens, or with preferLargerPage whichever tab is larger.
        void ShowPopup(Point anchor, bool centered, bool preferLargerPage = false, TabPage page = null)
        {
            StayOpen();
            if (DialogOpen) { ActivateDialog(); return; }
            CloseAppSettings(false);
            // Each time it opens, the Launcher shows the apps that are not hidden, whatever was looked at last.
            if (!Visible) { ShowCurrentDeveloperBuilds(); revealHidden = false; UpdateEye(); SetFilter(""); }
            dismissTimer.Stop();
            Rectangle work = Screen.FromPoint(anchor).WorkingArea;
            Size launcher = PreferredPageSize(true), manage = PreferredPageSize(false);
            bool openManage = page == settingsPage || (page == null && preferLargerPage && ManageIsLarger);
            ReadyPage(openManage ? settingsPage : launcherPage);
            Rectangle bounds = PopupPlacement.Place(openManage ? manage : launcher, openManage ? launcher : manage, anchor, work, centered);
            openingPopup = true;
            try {
                pages.SelectedTab = openManage ? settingsPage : launcherPage;
                WindowState = FormWindowState.Normal;
                ApplyPageBounds(bounds); Show();
                // Also works when launched with STARTUPINFO's initial hidden state.
                ShowWindow(Handle, 1);
                ApplyPageBounds(bounds);
            }
            finally { openingPopup = false; }
            Activate();
            if (openManage) themes.Focus(); else apps.Focus();
            TraceFixture(centered ? "Hotkey positioned" : "Positioned", anchor);
        }
        // What only fetches or looks can end at any moment: the next start goes on from what is whole. Icon changes that wait are done first.
        async void ExitLauncher()
        {
            if (Changing) { ShowManager(); AppAppearance.Message(this, Text, "Please wait for the current operation to finish.", appearancePalette); return; }
            if (IconsUnderWay) { await LeaveAfterIcons(); return; }
            exiting = true; Close();
        }
        void RequestExternalStop()
        {
            // Setup must not interrupt an icon operation or discard an editor.
            // Common file dialogs disable their owner without joining OwnedForms.
            // Refuse this request silently; the caller has its own bounded wait. A Setup that BetterIcon itself started for an
            // update is waited for: everything else has ended by then. A message about a file that could not be read (TellWaiting)
            // is nothing to wait for either.
            if (CloseForUpdate()) return;
            if (Changing || IconsUnderWay || (!telling && (!Enabled || (IsHandleCreated && !IsWindowEnabled(Handle)) || OwnedForms.Any(form => form.Visible && form.Modal)))) return;
            ExitLauncher();
        }
        void UpdateHotkeyHint()
        {
            bool registered = hotkey != null && hotkey.IsRegistered;
            string shortcut = preferences.Hotkey.Enabled ? preferences.Hotkey.ToString() : SettingsTexts.HotkeyOff;
            shortcutForms = ShortcutTexts(shortcut, !preferences.Hotkey.Enabled || registered);
            if (filterText.Length == 0 && launcherResult == null) launcherShortcut.Text = shortcutForms[0];
            PlaceLauncherFooter();
            BuildTrayMenu();
        }
        void ShowSettings()
        {
            if (busy || hotkey == null) return;
            if (DialogOpen) { ActivateDialog(); return; }
            if (!Visible) ShowManager();
            CloseAppSettings(false);
            ReadyPage(settingsPage); pages.SelectedTab = settingsPage;
        }
        void ChangeHotkey()
        {
            if (busy || hotkey == null) return;
            if (!Enabled || OwnedForms.Any(dialog => dialog.Visible)) { ActivateDialog(); return; }
            if (!Visible) ShowManager();
            bool trayEnabled = trayMenu.Enabled;
            trayMenu.Enabled = false;
            try {
                using (HotkeySettingsDialog dialog = new HotkeySettingsDialog(preferences.Hotkey, hotkey.IsRegistered, SaveHotkey)) {
                    ApplyDialogAppearance(dialog); dialog.ShowDialog(this);
                }
            }
            finally { trayMenu.Enabled = trayEnabled; }
        }
        string SaveHotkey(HotkeySettings requested)
        {
            HotkeySettings previous = preferences.Hotkey;
            HotkeySettings binding = hotkey.Current == null ? new HotkeySettings { Enabled = false } : hotkey.Current.Copy();
            string error;
            if (!hotkey.TrySet(requested, out error)) return error;
            preferences.Hotkey = requested.Copy();
            try { WritePreferences(); }
            catch (Exception failure) {
                if (!(failure is IOException) && !(failure is UnauthorizedAccessException)) throw;
                preferences.Hotkey = previous;
                bool restored = hotkey.TrySet(binding, out error);
                UpdateHotkeyHint();
                return "Could not save settings: " + failure.Message + (restored ? " Your shortcut is as it was." : " Your shortcut no longer works. Choose another combination.");
            }
            UpdateHotkeyHint();
            return null;
        }
        // Set when this session runs on new settings although there is a file with the user's own: "Lost" when that file was
        // damaged and is kept under another name, "Unread" when it is still there and must not be written over.
        string settingsTrouble;
        // The saved settings, or null when there are none or they can't be read.
        Preferences ReadPreferences()
        {
            string name = Path.GetFileName(preferencesPath), text;
            const string stays = "Your own packs and the icons you applied stay as they are, and you can still restore the original icons.";
            // The shortcut is on again: it does nothing until it is pressed, and then it opens the window that says so.
            string shortcut = new HotkeySettings().ToString(), unsaved = "\r\n\r\nUntil BetterIcon is opened again, it saves no settings, doesn't check for its own updates, and " + shortcut + " opens the Launcher.";
            try { text = SavedFile.Read(preferencesPath); }
            catch (Exception error) {
                if (!(error is IOException) && !(error is UnauthorizedAccessException)) throw;
                // Locked is not damaged: the file is left alone.
                Trace.WriteLine("BetterIcon settings: " + error.Message);
                settingsTrouble = "Unread";
                toTell.Enqueue(new KeyValuePair<string, string>("BetterIcon started with new settings", "BetterIcon couldn't open its settings file, " + name +
                    ", perhaps because another program is using it. Your settings are still in it. Close that program, then exit BetterIcon and open it again." + unsaved + " " + stays));
                return null;
            }
            if (text == null) return null;
            try {
                JavaScriptSerializer json = new JavaScriptSerializer();
                var fields = json.DeserializeObject(text) as Dictionary<string, object>;
                // BetterIcon never saves an object without a single setting.
                if (fields != null && typeof(Preferences).GetProperties().Any(setting => fields.Keys.Contains(setting.Name, StringComparer.OrdinalIgnoreCase))) return json.Deserialize<Preferences>(text);
            }
            // The serializer throws whatever the conversion of a value of the wrong type throws.
            catch (Exception error) { Trace.WriteLine("BetterIcon settings: " + error.Message); }
            string kept = SavedFile.DamagedName(preferencesPath), told;
            try { File.Move(preferencesPath, kept); settingsTrouble = "Lost"; told = " The damaged file is kept as " + Path.GetFileName(kept) + "."; }
            catch (Exception error) {
                if (!(error is IOException) && !(error is UnauthorizedAccessException)) throw;
                settingsTrouble = "Unread"; told = " The damaged file, " + name + ", can't be renamed, so it is left as it is." + unsaved;
            }
            toTell.Enqueue(new KeyValuePair<string, string>("BetterIcon started with new settings", "BetterIcon couldn't read its settings file." + told + "\r\n\r\n" + stays + " Open at login is as it was."
                + (settingsTrouble == "Unread" ? "" : " The shortcut that opens the Launcher is " + shortcut + " again. BetterIcon no longer checks for its own updates"
                    + (WindowsElevatesWithoutAsking(false) ? " or applies icons to shared shortcuts by itself" : "") + ". You can change all of this in Settings.")));
            return null;
        }
        void WritePreferences()
        {
            if (settingsTrouble == "Unread") throw new IOException("BetterIcon couldn't read its settings file when it started. Exit BetterIcon and open it again.");
            Directory.CreateDirectory(Path.GetDirectoryName(preferencesPath));
            SavedFile.Write(preferencesPath, new JavaScriptSerializer().Serialize(preferences));
            iconSizeKept.Stop();
        }
        void SavePreferences()
        {
            // A chosen pack that is waiting to be downloaded again stays the saved choice.
            if (SelectedTheme != null) preferences.Theme = wantedThemeId ?? SelectedTheme.Id;
            try { WritePreferences(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        // Something new was found and is not in the lists yet, as when the connection broke on the way to it.
        bool newsWaits;
        async Task CheckForPackUpdates()
        {
            if (busy || checkingPackUpdates || IsDisposed || Disposing) return;
            checkingPackUpdates = true;
            nextPackCheck = DateTime.UtcNow.AddMinutes(30);
            int generation = packCheckGeneration;
            try {
                // ArtCraft may have added an app. The packs' icons for it are only in a list that is fetched with the app known.
                UseKnownApps();
                bool news = await worker.News(false);
                // A list the user asked for may have brought the same changes meanwhile.
                if (IsDisposed || Disposing || generation != packCheckGeneration) return;
                newsWaits |= news;
                if (newsWaits) { await TakeNewLists(); newsWaits = false; }
            }
            // While GitHub is out of reach there is nothing to do.
            catch (Exception error) { Trace.WriteLine("BetterIcon pack update check: " + error.Message); }
            finally { checkingPackUpdates = false; }
        }
        // Where ArtCraft Launcher keeps its catalog of apps. A fixture has only the one it names.
        string ArtCraftCatalogPath()
        {
            return fixtureSettings != null ? fixtureSettings.ArtCraftCatalog : ArtCraftApps.DefaultCatalog();
        }
        // The apps and file types beyond BetterIcon's own lists: the apps of ArtCraft Launcher's catalog on this
        // computer, then what main's lists had at the last refresh or background check (PublishedLists), which is how a
        // new ArtCraft app or file type arrives without a new BetterIcon. True when either changed. Every worker started
        // from then on is told of them.
        bool UseKnownApps()
        {
            PublishedLists published = PublishedLists.Read(PublishedLists.Folder(stateDirectory));
            bool apps = ArtCraftApps.Use(ArtCraftApps.CatalogNames(ArtCraftCatalogPath()).Concat(published.Names));
            bool added = UseAddedApps();
            return ProjectFormat.Use(published.Formats) || apps || added;
        }
        // The apps the user added beyond ArtCraft's, which count only while that setting is on. True when they changed.
        bool UseAddedApps()
        {
            AddedRecords.Fit(preferences);
            return ArtCraftApps.UseAdded(preferences.BeyondArtCraft ? preferences.AddedApps : null);
        }
        const string LookingForApps = "Looking for your apps...";
        // The apps and packs are read while the window waits for them: as BetterIcon has none to show yet, where shortcuts get their own icons
        // back on the way (AppsWithStrays), and where an operation goes on with what is found. True when they were read.
        async Task<bool> ReadCatalog()
        {
            if (!await IconsDone() || busy) return false;
            // ArtCraft may have added an app. The workers this read starts are told of it.
            UseKnownApps();
            // A WebP decoder Windows lacked until now, such as the Store's WebP Image Extensions, is looked for again.
            WebpArtwork.ForgetMissingWindowsDecoder();
            SetLooking(LookingForApps);
            try {
                await SettleAddedApps(true);
                AddedApp[] asked = AppsWithStrays();
                // The worker writes to shortcuts then.
                if (asked.Length > 0) SetBusy(true, null);
                WorkerReply reply = await ReadPacks(false, asked);
                if (IsDisposed || Disposing) return false;
                returnedStrays = TakeStrays(asked, reply);
                await ButtonUp(); if (IsDisposed || Disposing) return false;
                ShowCatalog(reply.Catalog, true);
                if (returnedStrays.Length > 0) ShowNotice(StraysText(returnedStrays));
                return true;
            }
            catch (Exception error) {
                if (!IsDisposed && !Disposing) Report(error);
                return false;
            }
            finally {
                if (!IsDisposed && !Disposing) SetBusy(false, null);
            }
        }
        Catalog SamePacks(AppEntry[] apps) { return new Catalog { Version = catalog.Version, Apps = apps, Themes = bundledThemes, PackAliases = catalog.PackAliases }; }
        // The window takes the apps and packs of a reading, or the ones kept from the last start, which no reading has
        // confirmed yet (confirmed false). tell: whether the status line says what the chosen packs leave out.
        void ShowCatalog(Catalog read, bool confirmed, bool tell = true)
        {
            catalog = read;
            catalogEpoch++; catalogUnconfirmed = !confirmed;
            ReadDeveloperBuilds();
            // Running windows take their icons from a reading only: kept apps may name icons that are no longer there.
            if (confirmed) ShowTaskbarIcons();
            bundledThemes = catalog.Themes;
            ReloadLibrary(null);
            NoteFreshPacks();
            if (tell) status.Text = CatalogText();
            Text = "BetterIcon for ArtCraft  " + programVersion;
            ReadyShell();
            if (confirmed) KeepCatalogSoon();
        }
        // What there is to say of the apps and packs that were read. A personal pack that can't be read comes first, then what the
        // chosen packs leave out, and why: the WebP offer beside it may be the way to fix it.
        string CatalogText() { return PersonalPacksText() ?? LeftOutStatus() ?? (catalog.Apps.Length == 0 ? "No ArtCraft apps found. Install one, then choose Look now in Settings." : ""); }
        void ShowTaskbarIcons()
        {
            if (fixtureLog != null || catalog == null || IsDisposed) return;
            if (runningTaskbarIcons == null) runningTaskbarIcons = new RunningTaskbarIcons();
            runningTaskbarIcons.Update(AppsWithWindowIcons());
        }
        // Not an app whose shared shortcut somebody gave its own icon. Its record waits for an administrator, also after the app's next update.
        IEnumerable<AppEntry> AppsWithWindowIcons() { return catalog.Apps.Where(app => app.Change != "Updated" || app.AppliedIconScope != "AllUsers" || !IsDefaultShortcut(app.Shortcut)); }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int SHDefExtractIconW(string file, int index, uint flags, out IntPtr large, IntPtr small, uint size);
        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr icon);
        internal static Bitmap Thumbnail(string path, Icon fallback, int size = 48, int iconIndex = 0)
        {
            return TryThumbnail(path, size, iconIndex) ?? FallbackThumbnail(fallback, size);
        }
        static Bitmap FallbackThumbnail(Icon fallback, int size)
        {
            Bitmap image = new Bitmap(size, size);
            using (Graphics canvas = Graphics.FromImage(image)) canvas.DrawIcon(fallback, new Rectangle(0, 0, size, size));
            return image;
        }
        // Null when the file can't be read as artwork.
        internal static Bitmap TryThumbnail(string path, int size, int iconIndex)
        {
            try {
                string store = StoreApp.Of(path);
                if (store != null) using (Bitmap picture = StoreApps.Picture(store, size)) return Fitted(picture, size);
                if (String.IsNullOrEmpty(path) || !File.Exists(path)) throw new IOException();
                // Windows draws the upper part of a PNG that was cut short.
                if ((path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) && ArtworkFile.Problem(path) != null) throw new IOException();
                Image loaded;
                // The Shell decodes compressed ICO frames as well as indexed EXE/DLL resources.
                if (new[] { ".ico", ".exe", ".dll", ".icl" }.Contains(Path.GetExtension(path).ToLowerInvariant())) {
                    IntPtr handle = IntPtr.Zero;
                    try {
                        if (SHDefExtractIconW(path, iconIndex, 0, out handle, IntPtr.Zero, (uint)size) != 0 || handle == IntPtr.Zero) throw new IOException("No native icon available.");
                        using (Icon icon = Icon.FromHandle(handle)) loaded = icon.ToBitmap();
                    }
                    finally { if (handle != IntPtr.Zero) DestroyIcon(handle); }
                }
                else if (Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase)) loaded = SvgArtwork.Render(File.ReadAllBytes(path), size);
                else if (Path.GetExtension(path).Equals(".webp", StringComparison.OrdinalIgnoreCase)) {
                    if (new FileInfo(path).Length > WebpArtwork.MaxBytes) throw new IOException(WebpArtwork.Damaged);
                    loaded = WebpArtwork.Decode(File.ReadAllBytes(path));
                }
                else loaded = Image.FromFile(path);
                using (loaded) return Fitted(loaded, size);
            }
            catch (Exception) { return null; }
        }
        // A picture at this size, in the middle of a square.
        static Bitmap Fitted(Image source, int size)
        {
            // On every processor at once, which GDI+ can't. A picture that isn't square is left to it: its edges can lie between pixels.
            Bitmap picture = source as Bitmap, image;
            if (picture != null && picture.Width == picture.Height && ArtworkScale.Shrinks(picture, size)) return ArtworkScale.Fit(picture, size);
            using (Graphics canvas = Graphics.FromImage(image = new Bitmap(size, size))) {
                canvas.Clear(Color.Transparent); canvas.InterpolationMode = InterpolationMode.HighQualityBicubic;
                float ratio = Math.Min((float)size / source.Width, (float)size / source.Height);
                float width = source.Width * ratio, height = source.Height * ratio;
                canvas.DrawImage(source, (size-width)/2, (size-height)/2, width, height);
            }
            return image;
        }
        // The checks of a download decode its pictures. The preview gets them from there: each is kept as the picture of the file that it is
        // about to be, whose length and time it has already. What goes wrong here says nothing of the file: the preview reads it then.
        static void KeepDecoded(ThumbnailCache cache, int iconSize, string file, string becomes, Bitmap picture)
        {
            try {
                int size = DecodedSize(iconSize, DescribeArtwork(file, 0));
                using (Bitmap image = Fitted(picture, size)) cache.Keep(ThumbnailCache.Key(becomes + ThumbnailCache.Stamp(file).Substring(file.Length), 0, size), image);
            }
            catch (Exception error) { Trace.WriteLine("BetterIcon preview: " + error.Message); }
        }
        // A grid's artwork as it needs it for icons of this size, in the order asked for, and null for what can't be read. What the
        // thumbnail cache doesn't have is decoded on every processor at once, each file once, and handed on from here: a cache that
        // is too small for all of it has let some go again by then.
        static Bitmap[] Decode(ThumbnailCache cache, IList<ArtworkSource> sources, int iconSize)
        {
            string[] keys = sources.Select(source => ThumbnailCache.Key(source.Stamp, source.Index, DecodedSize(iconSize, source))).ToArray();
            Bitmap[] images = keys.Select(cache.Find).ToArray();
            // The places in the grid of each file that is missing. One without a key isn't there.
            int[][] missing = Enumerable.Range(0, keys.Length).Where(at => images[at] == null && keys[at] != null).GroupBy(at => keys[at], StringComparer.OrdinalIgnoreCase).Select(same => same.ToArray()).ToArray();
            try {
                SideBySide.Each(missing.Length, -1, file => {
                    int first = missing[file][0]; ArtworkSource source = sources[first];
                    Bitmap image = images[first] = TryThumbnail(source.Path, DecodedSize(iconSize, source), source.Index);
                    if (image == null) return;
                    cache.Keep(keys[first], image);
                    foreach (int other in missing[file].Skip(1)) images[other] = ThumbnailCache.Copy(image);
                });
                return images;
            }
            catch { foreach (Bitmap image in images) if (image != null) image.Dispose(); throw; }
        }
        // Artwork is decoded at 128, 256, 512 or more pixels, the first of these at or above the icon size, and never above
        // the artwork's own size.
        static int DecodedSize(int iconSize, ArtworkSource source)
        {
            int size = 128; while (size < iconSize) size *= 2;
            return Math.Min(size, source.MaximumSize);
        }
        static string PreviewPath(ThemeIcon artwork) { return String.IsNullOrEmpty(artwork.PreviewPath) ? artwork.Path : artwork.PreviewPath; }
        // A file's description is kept with its stamp, so describing a pack again opens no file that hasn't changed.
        static ArtworkSource DescribeCachedArtwork(ThumbnailCache cache, string path, int index)
        {
            path = path ?? "";
            string stamp = ThumbnailCache.Stamp(path);
            int side;
            if (cache.TryGetSide(ThumbnailCache.Key(stamp, index, 0), out side)) return new ArtworkSource { Path = path, Stamp = stamp, Index = index, MaximumSize = side };
            ArtworkSource source = DescribeArtwork(path, index);
            source.Stamp = stamp;
            cache.KeepSide(ThumbnailCache.Key(stamp, index, 0), source.MaximumSize);
            return source;
        }
        // The PNG header (signature, then the IHDR chunk) gives the artwork's size without decoding it.
        static int PngSide(string path)
        {
            byte[] header = new byte[24];
            using (FileStream stream = File.OpenRead(path)) if (stream.Read(header, 0, header.Length) != header.Length) throw new IOException("Truncated PNG.");
            byte[] signature = { 137, 80, 78, 71, 13, 10, 26, 10 };
            for (int i = 0; i < signature.Length; i++) if (header[i] != signature[i]) throw new IOException("Not a PNG file.");
            if (header[12] != 'I' || header[13] != 'H' || header[14] != 'D' || header[15] != 'R') throw new IOException("Invalid PNG header.");
            int width = (header[16] << 24) | (header[17] << 16) | (header[18] << 8) | header[19];
            int height = (header[20] << 24) | (header[21] << 16) | (header[22] << 8) | header[23];
            if (width <= 0 || height <= 0) throw new IOException("Invalid PNG size.");
            return Math.Max(width, height);
        }
        static ArtworkSource DescribeArtwork(string path, int index)
        {
            path = path ?? "";
            int maximum = 128;
            try {
                string extension = Path.GetExtension(path).ToLowerInvariant();
                if (extension == ".svg") maximum = Preferences.MaximumIconSize;
                else if (extension == ".png") maximum = PngSide(path);
                else if (extension == ".webp") { int side = WebpArtwork.Side(path); maximum = side > 0 ? side : 128; }
                else if (extension == ".ico") using (BinaryReader reader = new BinaryReader(File.OpenRead(path))) {
                    if (reader.ReadUInt16() == 0 && reader.ReadUInt16() == 1) {
                        int count = reader.ReadUInt16();
                        if (count > 1024) throw new IOException("Invalid icon directory.");
                        for (int i = 0; i < count; i++) {
                            int width = reader.ReadByte(), height = reader.ReadByte(); reader.ReadBytes(14);
                            maximum = Math.Max(maximum, Math.Max(width == 0 ? 256 : width, height == 0 ? 256 : height));
                        }
                    }
                }
                else if (extension == ".exe" || extension == ".dll" || extension == ".icl" || StoreApp.Of(path) != null) maximum = 256;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (OutOfMemoryException) { }
            catch (ExternalException) { }
            return new ArtworkSource { Path = path, Index = index, MaximumSize = Math.Max(128, Math.Min(Preferences.MaximumIconSize, maximum)) };
        }
        void EnsureArtworkSize(List<Bitmap> images, List<ArtworkSource> sources, int size)
        {
            int[] small = Enumerable.Range(0, images.Count).Where(at => images[at].Width < DecodedSize(size, sources[at])).ToArray();
            Bitmap[] larger = Decode(thumbnails, small.Select(at => sources[at]).ToArray(), size);
            for (int i = 0; i < small.Length; i++) {
                Bitmap replacement = larger[i] ?? FallbackThumbnail(Icon, DecodedSize(size, sources[small[i]]));
                images[small[i]].Dispose(); images[small[i]] = replacement;
            }
        }
        // After a start from the kept apps and packs the Launcher alone is drawn: its keys open it. Manage Icons' two grids wait until
        // the window has been shown (PrepareManageIcons), or until their tab opens.
        bool packWaits, filesWait;
        bool GridsWait { get { return packWaits || filesWait; } }
        // one: the next of the two only, so that what was typed meanwhile comes between them.
        void DrawWaiting(bool one = false)
        {
            if (!GridsWait || catalog == null) return;
            if (packWaits) { RenderPack(); if (one) return; }
            if (filesWait) RenderFilePack();
            // What a pack leaves out because it can't be drawn is known only now.
            if (status.Text == "") status.Text = LeftOutStatus() ?? "";
        }
        // Their artwork is decoded beside the window first. quietly: one file after the other, behind what other programs do.
        async Task DecodeWaiting(bool quietly = false)
        {
            if (!GridsWait || catalog == null) return;
            ThemeEntry pack = SelectedTheme, files = SelectedFileTheme; AppEntry[] installed = catalog.Apps; int size = preferences.IconSize; ThumbnailCache cache = thumbnails;
            await Task.Run(() => {
                if (quietly) Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                try { DecodeAhead(() => (pack == null ? new List<ArtworkRequest>() : PackRequests(pack, installed)).Concat(FileRequests(files)), size, cache, quietly ? 1 : -1); }
                finally { if (quietly) Thread.CurrentThread.Priority = ThreadPriority.Normal; }
            });
        }
        // Decodes artwork that is drawn next into the thumbnail cache, away from the window, whose drawing then takes a moment only.
        static void DecodeAhead(Func<IEnumerable<ArtworkRequest>> artwork, int size, ThumbnailCache cache, int atOnce = -1)
        {
            try {
                ArtworkRequest[] tiles = artwork().ToArray();
                SideBySide.Each(tiles.Length, atOnce, at => { using (Decode(cache, new[] { DescribeCachedArtwork(cache, tiles[at].Path, tiles[at].Index) }, size)[0]) { } });
            }
            // Drawing meets it again, and says so.
            catch (Exception error) { Trace.WriteLine("BetterIcon artwork ahead: " + error.Message); }
        }
        void RenderSelection()
        {
            if (GridsWait) { packWaits = filesWait = true; RenderApps(); }
            else {
                renderingArtwork = true;
                try { RenderApps(); RenderPack(); RenderFilePack(); }
                finally { renderingArtwork = false; }
                UpdateIconSizeLimit(); ResizeAppIcons(); ReturnToPlace(); ResizePackIcons(); ResizeFileIcons();
            }
            renderedThemeId = SelectedTheme == null ? null : SelectedTheme.Id;
            renderedFileThemeId = SelectedFileTheme == null ? null : SelectedFileTheme.Id;
        }
        void UpdateIconSizeLimit()
        {
            int maximum = appSources.Concat(packSources).Concat(fileSources).Select(source => source.MaximumSize).DefaultIfEmpty(128).Max();
            int previous = preferences.IconSize;
            // What a grid that waits can show isn't known yet: the saved size stays.
            if (GridsWait) maximum = Math.Max(maximum, previous);
            int requested = Math.Min(preferences.IconSize, maximum);
            iconSizeSlider.Maximum = maximum; iconSizeSlider.Value = requested;
            // TrackBar.Maximum can clamp Value without raising ValueChanged.
            preferences.IconSize = iconSizeSlider.Value; SyncIconSizeValue(true);
            if (previous != preferences.IconSize) SavePreferences();
            iconSizeSlider.AccessibleDescription = "Size in pixels, from 24 to " + maximum + ", based on available artwork. Updates both tabs.";
        }
        void ClearAppArtwork() { foreach (Bitmap image in appArtwork) image.Dispose(); appArtwork.Clear(); appSources.Clear(); }
        // The Launcher shows the pack that was last applied, never the one being browsed.
        ThemeEntry AppliedTheme()
        {
            if (catalog == null || String.IsNullOrEmpty(preferences.AppliedTheme)) return null;
            // The lists don't have it yet.
            if (savedPack != null && savedPack.Id == preferences.AppliedTheme) return savedPack;
            string id = catalog.CurrentPackId(preferences.AppliedTheme);
            return catalog.Themes.Concat(bundledThemes).FirstOrDefault(theme => theme.Id == id && !theme.NeedsDownload);
        }
        // The artwork recorded when the pack was applied stays in use while its file is there and whole, as after a personal
        // pack is edited. An update of a published pack removes the copy it replaces: the pack's artwork as it is now then
        // stands in. Without either, show the shortcut's own icon.
        string AppliedArtwork(ThemeEntry applied, AppEntry entry)
        {
            string path;
            if (preferences.AppliedArtwork != null && preferences.AppliedArtwork.TryGetValue(entry.Application, out path)) {
                // An empty record: an icon chosen on another tile made this the applied pack, and this app was not applied.
                if (path == "") return null;
                if (Usable(path)) return path;
            }
            ThemeIcon artwork = applied == null ? null : applied.Icons.FirstOrDefault(icon => icon.Application == entry.Application);
            return artwork == null || !Usable(PreviewPath(artwork)) ? null : PreviewPath(artwork);
        }
        static bool Usable(string path)
        {
            try { return File.Exists(path) && (path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ? WebpArtwork.Problem(path, false) : ArtworkFile.Problem(path)) == null; }
            // Another program has it open: nothing is known to be wrong with it.
            catch (IOException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
        }
        void RememberAppliedTheme(ThemeEntry theme)
        {
            preferences.AppliedTheme = theme == null ? ThemeEntry.DefaultThemeId : theme.Id;
            preferences.AppliedArtwork = theme == null || theme.IsDefault ? null : theme.Icons.ToDictionary(icon => icon.Application, icon => PreviewPath(icon));
        }
        string[] LaunchRoots()
        {
            return fixtureSettings != null ? fixtureSettings.StartMenuDirectory ?? new string[0] : LaunchEntries.StartMenuRoots();
        }
        // In a fixture, a Startup folder in one of its shortcut folders stands in for Windows' two.
        string[] StartupRoots()
        {
            if (fixtureSettings == null) return LaunchEntries.StartupRoots();
            return (fixtureSettings.ShortcutDirectory ?? new string[0]).Concat(fixtureSettings.SharedShortcutDirectory ?? new string[0])
                .Where(root => !String.IsNullOrEmpty(root)).Select(root => Path.Combine(root, "Startup")).ToArray();
        }
        // Where ArtCraft Launcher keeps its developer builds. A fixture has only the folder it names.
        string DeveloperRoot()
        {
            return fixtureSettings != null ? fixtureSettings.DeveloperBuildsDirectory : DeveloperBuilds.DefaultRoot();
        }
        void ReadDeveloperBuilds()
        {
            string root = DeveloperRoot();
            // These are another program's files. Whatever is wrong with them, BetterIcon's own apps and packs still load.
            try { developerStamp = DeveloperBuilds.Stamp(root); developerBuilds = DeveloperBuilds.Find(root); }
            catch (Exception error) { Trace.WriteLine("BetterIcon developer builds: " + error.Message); developerBuilds = new AppEntry[0]; }
        }
        // ArtCraft Launcher installs, updates and removes developer builds at any time. Before the window or the tray
        // menu opens, its list is looked at again, and the Launcher and the menu follow what it holds now.
        void ShowCurrentDeveloperBuilds()
        {
            if (busy || catalog == null || IsDisposed || Disposing) return;
            string stamp;
            try { stamp = DeveloperBuilds.Stamp(DeveloperRoot()); }
            catch (Exception error) { Trace.WriteLine("BetterIcon developer builds: " + error.Message); return; }
            if (stamp == developerStamp) return;
            ReadDeveloperBuilds();
            RenderApps(); BuildTrayMenu();
        }
        // What the tray's launch menu shows, and the Launcher unless its eye is open: one entry per shortcut the Launcher picks,
        // and the developer builds, without the apps the user hid.
        AppEntry[] LauncherEntries()
        {
            HashSet<string> hidden = HiddenKeys();
            return OrderedLauncherEntries().Where(entry => !TileOf(entry).HiddenBy(hidden)).ToArray();
        }
        // Every entry in the user's order, the hidden ones too.
        AppEntry[] OrderedLauncherEntries()
        {
            AppEntry[] usual = AllLauncherEntries();
            PlaceHiddenInOrder(usual);
            return InOrder(usual, TileOf).ToArray();
        }
        // Every entry, in the usual order, the hidden ones too.
        AppEntry[] AllLauncherEntries()
        {
            AppEntry[][] shortcuts = LaunchEntries.Groups(catalog.Apps, LaunchRoots(), StartupRoots());
            AppEntry[] entries = shortcuts.Select(group => group[0]).ToArray();
            // Hidden in the tray menu, the developer builds stay out, and the shortcuts are all the Launcher shows.
            if (preferences.ShowDeveloperBuilds) entries = DeveloperBuilds.Merge(entries, developerBuilds);
            KnowTiles(entries, shortcuts);
            return ByName(entries);
        }
        // An app's name in the Launcher, which it is hidden and ordered by while no other tile has it (TileKey). A developer
        // build is apart from its stable app.
        public static string EntryKey(AppEntry entry) { return (entry.DeveloperBuild ? "dev:" : "") + (entry.Name ?? "").Trim(); }
        // The name alone, without the path a key has for a name that several tiles have.
        public static string EntryTitle(string key)
        {
            key = key.Split('|')[0];
            return key.StartsWith("dev:", StringComparison.Ordinal) ? key.Substring(4) + " (developer build)" : key;
        }
        void SaveLauncherChoice(string result)
        {
            try { WritePreferences(); status.Text = result; }
            catch (IOException) { status.Text = result + LauncherTexts.NotSaved; }
            catch (UnauthorizedAccessException) { status.Text = result + LauncherTexts.NotSaved; }
            BuildTrayMenu();
        }
        void ResetAppOrder()
        {
            if (busy || (preferences.AppOrder ?? new string[0]).Length == 0) return;
            preferences.AppOrder = new string[0];
            RenderApps();
            SaveLauncherChoice(LauncherTexts.OrderReset);
        }
        bool ShowsOwnIcon(AppEntry entry)
        {
            // A shortcut someone changed outside BetterIcon shows the icon it has now.
            return (preferences.DefaultShortcuts ?? new string[0]).Contains(entry.Shortcut, StringComparer.OrdinalIgnoreCase) ||
                entry.Change == "Custom" || entry.Change == "Replaced" || entry.Change == "Reverted";
        }
        void ToggleDeveloperBuilds()
        {
            preferences.ShowDeveloperBuilds = !preferences.ShowDeveloperBuilds;
            string result = preferences.ShowDeveloperBuilds ? "Developer builds are shown in the Launcher." : "Developer builds are hidden from the Launcher.";
            RenderApps();
            try { WritePreferences(); status.Text = result; }
            catch (IOException) { status.Text = result + " This could not be saved."; }
            catch (UnauthorizedAccessException) { status.Text = result + " This could not be saved."; }
            BuildTrayMenu();
        }
        void ToggleDevTag()
        {
            preferences.ShowDevTag = !preferences.ShowDevTag;
            apps.ShowDevTag = preferences.ShowDevTag;
            string result = preferences.ShowDevTag ? "Developer builds show the dev tag." : "Developer builds show no dev tag.";
            try { WritePreferences(); status.Text = result; }
            catch (IOException) { status.Text = result + " This could not be saved."; }
            catch (UnauthorizedAccessException) { status.Text = result + " This could not be saved."; }
            BuildTrayMenu();
        }
        // The artwork of a Launcher tile, as a file and the index of an icon in it.
        KeyValuePair<string, int> TileArtwork(AppEntry entry, AppEntry[] entries, ThemeEntry theme, bool defaults)
        {
            // An icon that was just chosen shows before its shortcuts have it, and the app's own one where that is to come back.
            IconChange change = TileChange(entry, entries);
            if (change != null && change.Picture != null) return new KeyValuePair<string, int>(change.Picture, 0);
            defaults |= change != null;
            if (entry.DeveloperBuild) {
                // A developer build looks like its stable app: the applied pack's artwork, or its own icon while
                // every shortcut of the stable app shows its own.
                AppEntry[] stable = entries.Where(app => !app.DeveloperBuild && app.Application == entry.Application).ToArray();
                bool own = defaults || String.IsNullOrEmpty(entry.Application) || (stable.Length > 0 && stable.All(ShowsOwnIcon));
                return new KeyValuePair<string, int>((own ? null : AppliedArtwork(theme, entry)) ?? entry.Target, 0);
            }
            bool original = defaults || (preferences.DefaultShortcuts ?? new string[0]).Contains(entry.Shortcut, StringComparer.OrdinalIgnoreCase);
            // A shortcut someone changed outside BetterIcon shows the icon it has now.
            bool ownIcon = entry.Change == "Custom" || entry.Change == "Replaced" || entry.Change == "Reverted";
            string artwork = original || ownIcon ? null : AppliedArtwork(theme, entry);
            bool originalSource = original || String.IsNullOrWhiteSpace(entry.IconPath);
            return new KeyValuePair<string, int>(artwork ?? Environment.ExpandEnvironmentVariables((originalSource ? entry.OriginalIconPath : entry.IconPath) ?? ""),
                artwork != null ? 0 : originalSource ? entry.OriginalIconIndex : entry.IconIndex);
        }
        void RenderApps()
        {
            if (catalog == null) return;
            HoldPlace();
            apps.BeginUpdate();
            try {
                ThemeEntry theme = AppliedTheme();
                bool defaults = preferences.AppliedTheme == ThemeEntry.DefaultThemeId;
                AppEntry[] entries = OrderedLauncherEntries();
                List<ArtworkRequest> artwork = entries.Select(entry => TileArtwork(entry, entries, theme, defaults)).Select(art => new ArtworkRequest { Path = art.Key, Index = art.Value }).ToList();
                TakeAppArtwork(artwork);
                // The same apps as before keep their tiles, so that the grid isn't filled anew. One that was moved had the picture of its old place.
                if (entries.Length == appTiles.Count && entries.Zip(appTiles, (entry, tile) => TileOf(entry).Key == tile.Key && TileOf(entry).Title == tile.Text && entry.DeveloperBuild == tile.Entry.DeveloperBuild).All(same => same))
                    for (int i = 0; i < entries.Length; i++) { appTiles[i].Take(entries[i], TileOf(entries[i])); if (appTiles[i].ImageIndex != i) appTiles[i].ImageIndex = i; }
                else {
                    apps.Items.Clear(); appTiles.Clear(); tilesShown = null;
                    for (int i = 0; i < entries.Length; i++) appTiles.Add(new LauncherTile(entries[i], i, TileOf(entries[i])));
                }
                MarkHiddenTiles(); UpdateEye(); DescribePack(false);
                if (!renderingArtwork) { UpdateIconSizeLimit(); ResizeAppIcons(); }
            }
            finally { apps.EndUpdate(); }
            if (!renderingArtwork) ReturnToPlace();
        }
        // The Launcher's pictures. Those it has already stay, as far as their files are the same, and only the others are decoded.
        void TakeAppArtwork(List<ArtworkRequest> artwork)
        {
            if (HasArtwork(appSources, artwork)) return;
            Dictionary<string, Queue<int>> had = Enumerable.Range(0, appSources.Count).Where(at => !appSources[at].StandIn || appSources[at].Stamp == null)
                .GroupBy(at => appSources[at].Index + "|" + appSources[at].Path + "|" + appSources[at].Stamp).ToDictionary(same => same.Key, same => new Queue<int>(same));
            // Where each one comes from. A picture belongs to one tile.
            int[] from = artwork.Select(wanted => { Queue<int> same; return had.TryGetValue(wanted.Index + "|" + wanted.Path + "|" + ThumbnailCache.Stamp(wanted.Path), out same) && same.Count > 0 ? same.Dequeue() : -1; }).ToArray();
            using (PreparedArtwork fresh = Prepare(artwork.Where((wanted, at) => from[at] < 0).ToList(), preferences.IconSize, Icon, thumbnails)) {
                Bitmap[] images = appArtwork.ToArray(); ArtworkSource[] sources = appSources.ToArray(); int next = 0;
                appArtwork.Clear(); appSources.Clear();
                foreach (int at in from) { appArtwork.Add(at < 0 ? fresh.Images[next] : images[at]); appSources.Add(at < 0 ? fresh.Sources[next] : sources[at]); if (at < 0) next++; }
                fresh.Images.Clear();
                foreach (int gone in Enumerable.Range(0, images.Length).Except(from)) images[gone].Dispose();
            }
        }
        // While the tiles are made again: the app that is in focus, and how far the grid is scrolled. Both are there again
        // afterwards, as far as the apps still are. Without an app in focus none gets it.
        string heldApp; int heldTop; bool placeHeld;
        void HoldPlace()
        {
            if (placeHeld) return;
            LauncherTile tile = apps.SelectedItems.Count == 1 ? apps.SelectedItems[0] as LauncherTile : null;
            placeHeld = true; heldApp = tile == null ? null : tile.Key; heldTop = apps.ScrollTop;
        }
        void ReturnToPlace()
        {
            if (!placeHeld) return;
            placeHeld = false;
            LauncherTile tile = heldApp == null ? null : apps.Items.Cast<LauncherTile>().FirstOrDefault(item => String.Equals(item.Key, heldApp, StringComparison.OrdinalIgnoreCase)) ??
                apps.Items.Cast<LauncherTile>().FirstOrDefault(item => item.Source.Keys.Contains(heldApp, StringComparer.OrdinalIgnoreCase));
            if (tile != null) {
                foreach (ListViewItem other in apps.SelectedItems.Cast<ListViewItem>().ToArray()) other.Selected = false;
                tile.Selected = tile.Focused = true;
            }
            apps.ScrollTop = heldTop;
        }
        // keepArtwork shows the artwork at hand at the new size, while the icon size slider is dragged; larger artwork is
        // read once it is let go.
        void ResizeAppIcons(bool keepArtwork = false)
        {
            ListViewItem selected = apps.SelectedItems.Count == 1 ? apps.SelectedItems[0] : null;
            int size = preferences.IconSize;
            apps.BeginUpdate();
            try {
                if (!keepArtwork) EnsureArtworkSize(appArtwork, appSources, size);
                apps.SetArtwork(appArtwork, size);
                FilterApps();
                if (selected != null && apps.Items.Contains(selected)) {
                    foreach (ListViewItem item in appTiles) item.Selected = item.Focused = false;
                    selected.Selected = selected.Focused = true; selected.EnsureVisible();
                }
            }
            finally { apps.EndUpdate(); }
        }
        // Where an app's name has what was typed: 0 at its start, 1 at the start of a later word (also of the Craft in PhotoCraft),
        // 2 inside a word, 3 for several words that are each somewhere in it, as "adobe cloud" is in Adobe Creative Cloud. -1:
        // nowhere. The Mac and Linux app has the same rule (matchPlace in macOS/Web/popup.js).
        public static int MatchPlace(string name, string typed)
        {
            // A sigma is one letter, also in the form it has at the end of a word, and a dotted capital I is an I.
            Func<string, string> plain = text => text.Replace('\u03C2', '\u03C3').Replace('\u0130', 'I');
            name = plain(name);
            string all = name.ToLowerInvariant(), wanted = plain(typed).ToLowerInvariant().Trim();
            int at = all.IndexOf(wanted, StringComparison.Ordinal);
            if (at == 0) return 0;
            if (at > 0) {
                for (; at > 0; at = all.IndexOf(wanted, at + 1, StringComparison.Ordinal)) {
                    // A capital after a small letter begins a word, as a letter after anything but a letter or a number does.
                    bool hump = name[at] != all[at] && name[at - 1] == all[at - 1];
                    if (hump || !(Char.IsLetter(all[at - 1]) || Char.IsNumber(all[at - 1]))) return 1;
                }
                return 2;
            }
            string[] words = wanted.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            return words.Length > 1 && words.All(word => all.IndexOf(word, StringComparison.Ordinal) >= 0) ? 3 : -1;
        }
        // The tiles the grid was filled with, and which of them were hidden apps' then. Null: it is to be filled anew.
        LauncherTile[] tilesShown; bool[] tilesFaint;
        // Filter existing tiles, so each keystroke does not reload artwork from disk. keepPlace: not the words changed but the apps
        // there are to show, so the app in focus and the place the grid is scrolled to stay, as far as they are still there.
        // Apps whose name begins with what was typed come first, then those with a word that does, each in the Launcher's order.
        void FilterApps(bool keepPlace = false)
        {
            apps.ClearHover();
            ListViewItem inFocus = keepPlace && apps.SelectedItems.Count == 1 ? apps.SelectedItems[0] : null;
            int scrolled = apps.ScrollTop;
            if (keepPlace) apps.Settle();
            LauncherTile[] wanted = appTiles.Where(tile => revealHidden || !tile.Hidden).Select(tile => new { Tile = tile, Place = PlaceFound(tile) })
                .Where(one => one.Place >= 0).OrderBy(one => one.Place).Select(one => one.Tile).ToArray();
            bool[] faint = wanted.Select(tile => tile.Hidden).ToArray();
            // With the same apps there the grid is left alone: Windows takes a while to fill it, and draws it again after that.
            bool refill = tilesShown == null || !tilesShown.SequenceEqual(wanted) || !tilesFaint.SequenceEqual(faint);
            if (refill) apps.BeginUpdate();
            try {
                if (refill) {
                    apps.Items.Clear(); tilesShown = null;
                    foreach (LauncherTile tile in appTiles) tile.Selected = tile.Focused = false;
                    apps.Items.AddRange(wanted);
                    tilesShown = wanted; tilesFaint = faint;
                    apps.NameHiddenTiles();
                }
                // A fresh popup stays unselected; typing still readies its first match for Enter. A hidden app does not open, so
                // it is the one only when nothing else matches: its menu can then be opened with the keyboard.
                ListViewItem ready = inFocus != null && wanted.Contains(inFocus) ? inFocus : filterText.Length == 0 ? null : wanted.FirstOrDefault(tile => !tile.Hidden) ?? wanted.FirstOrDefault();
                if (!refill) {
                    foreach (ListViewItem other in apps.SelectedItems.Cast<ListViewItem>().Where(item => item != ready).ToArray()) other.Selected = false;
                    if (apps.FocusedItem != null && apps.FocusedItem != ready) apps.FocusedItem.Focused = false;
                    if (!keepPlace) apps.ScrollTop = 0;
                }
                if (ready != null) {
                    if (!ready.Selected || !ready.Focused) ready.Selected = ready.Focused = true;
                    if (ready != inFocus && apps.IsHandleCreated) ready.EnsureVisible();
                }
                filterHint.Text = catalog == null ? LookingForApps : filterText.Length > 0 ? "No apps match '" + filterText + "'. Backspace edits; Esc clears."
                    : appTiles.Count > 0 ? LauncherTexts.AllHidden : "No ArtCraft apps found. Open Settings to look again.";
                FitFilterHint();
                filterHint.Visible = apps.Items.Count == 0;
                apps.CanReorder = CanReorderApps;
                apps.AccessibleDescription = (filterText.Length == 0 ? "Type any part of an app's name to filter. Click or press Enter to open. Escape closes." : "Filter: " + filterText + ". " + apps.Items.Count + " matches. Escape clears.") + " Ctrl+mouse wheel changes icon size.";
            }
            finally { if (refill) apps.EndUpdate(); }
            // What was typed shows in the shortcut's place at the foot.
            PlaceLauncherFooter();
            if (keepPlace) apps.ScrollTop = scrolled;
        }
        // Not while the words or the eye change which apps are there: the order is of those that are shown otherwise.
        bool CanReorderApps { get { return !busy && filterText.Length == 0 && !revealHidden; } }
        void SetFilter(string value) { ForgetResult(false); launcherResultAside = true; filterText = value; FilterApps(); if (busy) ShowLoading(true, null); }
        // In a narrow window the hint takes as many lines as it needs. A line that does not fit whole would be left out.
        void FitFilterHint()
        {
            int height = Math.Max(42, filterHint.GetPreferredSize(new Size(Math.Max(1, filterHint.Width), 0)).Height);
            if (filterHint.Height != height) filterHint.Height = height;
        }
        // Nothing is open that keys or the wheel belong to instead: a pack list, the appearance menu or another menu.
        bool NothingOpen { get { return Enabled && !PackListOpen && !AppearanceMenuOpen && !MenuOpen; } }
        bool CanChangeIconSize { get { return NothingOpen && !busy; } }
        bool CanFilter { get { return NothingOpen && !Changing && pages.SelectedTab == launcherPage; } }
        bool HandlePopupKey(Keys key)
        {
            // While an app is carried, Escape puts it back and does nothing else.
            if (key == Keys.Escape && apps.Reordering) { apps.CancelDrag(); return true; }
            // Escape takes back the size that is being chosen, and leaves everything else to the next press.
            if (key == Keys.Escape && (GiveUpIconSize() || GiveUpFooterSize())) return true;
            // On the Settings page Escape goes back, as its Back button does also while an operation runs, and every other
            // key is the page's own.
            if (AppSettingsOpen) {
                if (key != Keys.Escape || !Enabled) return false;
                CloseAppSettings();
                return true;
            }
            if (key == Keys.Escape && pages.SelectedTab == settingsPage && NothingOpen && !Changing) { pages.SelectedTab = launcherPage; apps.Focus(); return true; }
            if (!CanFilter) return false;
            if (key == Keys.Escape) {
                if (filterText.Length > 0) { SetFilter(""); apps.Focus(); }
                else Hide();
                return true;
            }
            if (key == Keys.Back || key == (Keys.Control | Keys.Back)) {
                if (filterText.Length > 0) {
                    int[] elements = System.Globalization.StringInfo.ParseCombiningCharacters(filterText);
                    SetFilter(key == Keys.Back ? filterText.Substring(0, elements[elements.Length - 1]) : "");
                }
                apps.Focus(); return true;
            }
            if (key == Keys.Enter && apps.ContainsFocus) { apps.ClearHover(); LaunchSelected(); return true; }
            if (key == (Keys.Shift | Keys.Enter) && apps.ContainsFocus) { apps.ClearHover(); OpenSelected(true); return true; }
            // Space reaches the eye as it does every button. A button that stays pressed does not take Enter by itself.
            if (key == Keys.Enter && launcherEye.Focused) { ToggleHiddenApps(); return true; }
            return false;
        }
        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            // A key that is held down repeats. The eye turns once.
            if (keyData == Keys.Enter && launcherEye.Focused && (message.LParam.ToInt64() & 0x40000000) != 0) return true;
            return HandlePopupKey(keyData) || base.ProcessCmdKey(ref message, keyData);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (HandlePopupKey(e.KeyData)) { e.Handled = e.SuppressKeyPress = true; return; }
            base.OnKeyDown(e);
        }
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            // Space is for a button or link that has the focus, not for the filter.
            bool pressing = e.KeyChar == ' ' && (launcherEye.Focused || launcherHelp.Focused || launcherSettings.Focused || launcherShortcut.Focused);
            if (CanFilter && !pressing && (ModifierKeys & (Keys.Control | Keys.Alt)) == Keys.None && !Char.IsControl(e.KeyChar)) {
                if (filterText.Length < 120 && (filterText.Length > 0 || !Char.IsWhiteSpace(e.KeyChar))) SetFilter(filterText + e.KeyChar);
                apps.Focus(); e.Handled = true; return;
            }
            base.OnKeyPress(e);
        }
        void LaunchSelected() { OpenSelected(false); }
        // again: with Shift, another window of an app that is open.
        void OpenSelected(bool again)
        {
            // A hidden app opens like any other while the eye shows it, as the user asked on December 20: hiding keeps an app
            // out of the way, and its faint tile still opens it.
            LauncherTile tile = apps.SelectedItems.Count == 1 ? apps.SelectedItems[0] as LauncherTile : null;
            if (tile == null) return;
            ForgetResult(true);
            OpenApp(tile.Entry, again);
        }
        // An app the user added has no ArtCraft default: its own icon is the one it came with. On the Launcher nothing is asked first.
        static string RestoreItem(string application, bool onLauncher = false)
        {
            string item = application != null && ArtCraftApps.IsCustom(application) ? BeyondTexts.RestoreItem : "Restore ArtCraft default...";
            return onLauncher ? item.TrimEnd('.') : item;
        }
        void ShowIconMenu(IconGridView grid, Point? point)
        {
            iconMenu.Close(); launcherMenu.Close(); iconMenuTarget = null;
            chooseAppIcon.Enabled = restoreIconDefault.Enabled = renameApp.Enabled = hideApp.Enabled = false;
            if (busy || !Enabled || catalog == null) return;
            ListViewItem item = point.HasValue ? grid.GetItemAt(point.Value.X, point.Value.Y) : grid.SelectedItems.Cast<ListViewItem>().FirstOrDefault();
            // The Launcher's empty space has a menu of its own: Add app..., while apps beyond ArtCraft are on.
            if (item == null) { if (grid == apps) ShowLauncherMenu(point); return; }
            AppEntry target = item.Tag as AppEntry;
            // A developer build has no shortcut to give an icon to. Its tile follows its stable app's: it can only be renamed and hidden.
            bool developer = target != null && target.DeveloperBuild;
            if (developer && grid != apps) return;
            if (target == null) {
                string application = item.Tag as string;
                if (String.IsNullOrEmpty(application)) return;
                AppEntry[] matches = catalog.Apps.Where(app => app.Application == application).ToArray();
                target = new AppEntry { Application = application,
                    RestoreAvailable = matches.Any(app => app.RestoreAvailable), UsingDefaultIcon = matches.Any(app => app.UsingDefaultIcon) };
            }
            foreach (ListViewItem selected in grid.SelectedItems.Cast<ListViewItem>().ToArray()) selected.Selected = false;
            item.Selected = item.Focused = true; grid.Focus();
            if (!point.HasValue) item.EnsureVisible();
            iconMenuTarget = target;
            // A name and hiding are the Launcher's: the pack preview shows a pack's artwork, not the apps to launch.
            renameApp.Visible = hideApp.Visible = hideAppLine.Visible = grid == apps;
            renameApp.Enabled = hideApp.Enabled = grid == apps;
            DescribeHiding(target, grid == apps);
            chooseAppIcon.Enabled = !developer && PackLibrary.Applications.Contains(target.Application);
            iconMenuOnLauncher = grid == apps;
            chooseAppIcon.Text = iconMenuOnLauncher ? Tips.ChangeIcon : Tips.EditIcon;
            bool added = !developer && ArtCraftApps.IsCustom(target.Application);
            restoreIconDefault.Text = RestoreItem(target.Application, iconMenuOnLauncher);
            removeFromBetterIcon.Visible = removeFromBetterIconLine.Visible = added && grid == apps;
            removeFromBetterIcon.Enabled = added;
            chooseAppIcon.ToolTipText = developer ? "A developer build shows the icon of its app." : iconMenuOnLauncher ? Tips.ChangeIconTip : Tips.EditIconTip;
            // An icon that is on its way to the app can be taken back as well.
            IconChange change = NewestChange(target.Application);
            restoreIconDefault.Enabled = !developer && (change != null ? change.Picture != null : catalog.Apps.Any(app => app.Application == target.Application && app.CanRestoreDefault));
            restoreIconDefault.ToolTipText = !restoreIconDefault.Enabled ? "There is nothing to restore for this app."
                : "Put this app's " + (added ? "own" : "original") + " icon back. " + (iconMenuOnLauncher ? "It changes at once." : "You see the change before it happens.");
            Point anchor = point ?? new Point(item.Bounds.Left + item.Bounds.Width / 2, item.Bounds.Bottom);
            iconMenu.Show(grid, anchor);
        }
        async void Launch(AppEntry entry)
        {
            if (Changing) return;
            try {
                // Windows takes a fifth of a second and more to start a shortcut. The window goes on meanwhile.
                await Task.Run(() => {
                    if (entry.DeveloperBuild) {
                        if (!File.Exists(entry.Target)) throw new FileNotFoundException("This developer build is no longer installed. Choose Look now in Settings to look for your apps again.");
                        using (Process.Start(DeveloperBuilds.StartInfo(entry))) { }
                    }
                    else {
                        if (!File.Exists(entry.Shortcut)) throw new FileNotFoundException("This shortcut is no longer available. Choose Look now in Settings to look for your apps again.");
                        if (StoreApp.Of(entry.Target) != null && !StoreApp.IsThere(entry.Target)) throw new FileNotFoundException("This app is no longer installed. Choose Look now in Settings to look for your apps again.");
                        using (Process.Start(new ProcessStartInfo(entry.Shortcut) { UseShellExecute = true })) { }
                    }
                });
                TraceFixture("Opened " + entry.Name);
            }
            catch (Exception error) { if (!IsDisposed && !Disposing) TellTrouble(error.Message, false); }
        }
        // What the tray menu says has changed. It is made as it opens, for hardly any change is ever looked at there, and one that is
        // open stays as it is until it opens again. The Settings page shows the same things at once.
        bool trayMenuOld;
        void BuildTrayMenu() { trayMenuOld = true; UpdateAppSettings(); }
        void FillTrayMenu()
        {
            if (!trayMenuOld) return;
            trayMenuOld = false;
            foreach (ToolStripItem item in trayMenu.Items.Cast<ToolStripItem>().ToArray()) item.Dispose();
            trayMenu.Items.Clear();
            ToolStripMenuItem manager = new ToolStripMenuItem("Open BetterIcon"); manager.Click += delegate { ShowManager(); }; trayMenu.Items.Add(manager);
            ToolStripMenuItem launchMenu = new ToolStripMenuItem("Open an app");
            if (catalog != null) foreach (AppEntry entry in LauncherEntries()) {
                AppEntry captured = entry;
                // Two apps of one name are told apart by where they are.
                string place = TileOf(entry).Where;
                ToolStripMenuItem item = new ToolStripMenuItem((TileOf(entry).Title + (place == null ? entry.Scope == "AllUsers" ? " (shared)" : "" : " (" + place + (entry.Scope == "AllUsers" ? ", shared)" : ")"))).Replace("&", "&&"));
                if (entry.DeveloperBuild) item.ToolTipText = "Open this developer build, version " + entry.Version + ".";
                item.Click += delegate { OpenApp(captured, (ModifierKeys & Keys.Shift) != 0); }; launchMenu.DropDownItems.Add(item);
            }
            if (launchMenu.DropDownItems.Count == 0) launchMenu.DropDownItems.Add(new ToolStripMenuItem(catalog != null && AllLauncherEntries().Length > 0 ? LauncherTexts.TrayHidden : "No app shortcuts found") { Enabled = false });
            trayMenu.Items.Add(launchMenu);
            ToolStripMenuItem settingsItem = new ToolStripMenuItem("Manage Icons...") { Enabled = !busy }; settingsItem.Click += delegate { ShowSettings(); }; trayMenu.Items.Add(settingsItem);
            // What else the menu held is on the Settings page (BuildAppSettings).
            ToolStripMenuItem appSettingsItem = new ToolStripMenuItem(SettingsTexts.MenuItem) { Name = "AppSettingsItem", Enabled = !busy && hotkey != null };
            appSettingsItem.Click += delegate { ShowAppSettings(); }; trayMenu.Items.Add(appSettingsItem);
            trayMenu.Items.Add(new ToolStripSeparator());
            // The one thing that waits for the user, and only while it waits: shared shortcuts that need permission.
            if (AddSharedReapplyItem()) trayMenu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem quit = new ToolStripMenuItem("Exit BetterIcon") { Enabled = !Changing }; quit.Click += delegate { ExitLauncher(); }; trayMenu.Items.Add(quit);
            ExplainMenu(trayMenu);
            if (appearancePalette != null) AppAppearance.ApplyMenu(trayMenu, appearancePalette);
        }
        // The apps that were added on the way to the icon changes under way, in a sentence. They stay when those are cancelled.
        string addedOnTheWay;
        async Task ApplyTheme()
        {
            if (!await IconsDone() || busy || SelectedTheme == null) return;
            if (SelectedTheme.IsDefault) { await RestoreIcons(); return; }
            ThemeEntry selected = SelectedTheme;
            // With icons beyond ArtCraft on, the pack's art for other apps on this PC is offered first. Once they are
            // added, the lists are read again and the pack has their art.
            if (await OfferBeyondApps(selected)) {
                addedOnTheWay = offerAdded;
                try { await ApplyTheme(); }
                finally { addedOnTheWay = null; }
                return;
            }
            // Every image of the pack is lost, or its icons are for other apps: the line says which, and what to do.
            if (!selected.NeedsDownload && selected.IconCount == 0) { status.Text = NothingHereText(selected, false) ?? "This pack has no app icons."; NotePreview(packPreview, selected, false); return; }
            string theme = selected.Id, folder = PackFolder(selected);
            bool refresh = false;
            AppEntry[] fresh = null;
            ReadyWorker ready = null;
            KeyValuePair<string, int> before = status.Said;
            SetBusy(true, "Looking at your apps...");
            try {
                await WaitForReconcile();
                WorkerReply preview = await worker.Run(new WorkerRequest { Action = "Preview", Theme = theme, Scope = "Both", PackFolder = folder }, false);
                // The user's own shortcuts and the shared ones come in one list, each row with its scope. Each scope is then
                // written on its own.
                PlanItem[] own = preview.Plan.Where(p => p.Scope != "AllUsers").ToArray(), shared = preview.Plan.Where(p => p.Scope == "AllUsers").ToArray();
                ShortcutChange[] changes = ChangesOf(preview.Plan);
                Action<string, ResultItem[]> written = (half, rows) => {
                    // The Launcher adopts a pack once Windows has accepted it for at least one shortcut.
                    if (rows.Any(r => r.Status == "Applied" || r.Status == "Unchanged")) RememberAppliedTheme(selected);
                    ForgetReapplyItems(half, rows, "Applied", "Unchanged");
                    RememberOwnWrites(rows, false);
                    RememberRestoredShortcuts(rows, false);
                    NoteResults(changes, rows); refresh = true;
                };
                WorkerRequest change = new WorkerRequest { Action = "Apply", Theme = theme, Scope = "CurrentUser", PackFolder = folder, ExpectedPlan = own };
                Func<Task> applyOwn = async () => written("CurrentUser", (await (ready == null ? worker.Run(change, false) : ready.Go(change))).Results);
                bool any = changes.Any(one => one.Stays == null), mine = changes.Any(one => !one.Shared && one.Stays == null);
                if (!any || preview.InPlace) {
                    // There is nothing to ask. Where every app has the pack's icon already and another pack was applied since, this one
                    // is in use again, for apps that are new too.
                    if (any && preferences.AppliedTheme != theme) {
                        if (mine) await applyOwn();
                        RememberAppliedTheme(selected); SavePreferences(); RenderSelection();
                    }
                    string why = changes.Length == 0 ? ChangeTexts.NoShortcuts : changes.All(one => one.NoIcon) ? ChangeTexts.NoneHere : null;
                    TellChange((addedOnTheWay == null ? "" : addedOnTheWay + " ") + ChangeLine(selected, changes, why), changes);
                    return;
                }
                // The worker for the user's own shortcuts gets ready while the window asks.
                if (mine) ready = new ReadyWorker(worker, change);
                bool? withShared = AskForChange(selected, null, changes, preview.Plan.Select(p => p.Reason));
                if (withShared == null) {
                    // Nothing has happened, but for the apps that were added on the way.
                    if (addedOnTheWay == null) status.Said = before; else status.Text = addedOnTheWay + " " + ChangeTexts.Nothing;
                    return;
                }
                // What the user kept out of it is nothing to tell them of afterwards.
                if (withShared == false && changes.Any(one => one.Shared && one.Stays == null)) changes = changes.Where(one => !one.Shared).ToArray();
                status.Text = "Applying the icons...";
                string trouble = null;
                // The user's own shortcuts first: they need no permission, and stay changed if Windows' request is declined.
                // A scope with nothing to change is not written.
                if (mine) await applyOwn();
                if (withShared.Value) {
                    try {
                        WorkerReply result = await RunShared(new WorkerRequest { Action = "Apply", Theme = theme, Scope = "AllUsers", PackFolder = folder, ExpectedPlan = shared }, () => PlannedResults(shared));
                        written("AllUsers", result.Results); SharedScopeChanged();
                    }
                    catch (Exception error) {
                        // Windows' question answered with a no, or the shared half failed once the other one was through.
                        if (!refresh && !Declined(error)) throw;
                        trouble = NoteShared(changes, error);
                    }
                }
                TellChange(ChangeLine(selected, changes, trouble), changes);
                fresh = await worker.Apps();
            }
            catch (Exception error) { Report(error); }
            finally { if (ready != null) ready.Dispose(); SetBusy(false, null); }
            if (refresh) await RefreshAfterChange(fresh);
        }
        // Where the files of a pack are, when all that it names are there. Otherwise null: the worker looks the pack up then, and says
        // what is wrong with it before anything is asked.
        static string PackFolder(ThemeEntry pack)
        {
            if (String.IsNullOrEmpty(pack.Folder) || (pack.Downloaded && !File.Exists(Path.Combine(pack.Folder, ".complete")))) return null;
            IEnumerable<string> files = pack.Icons.Select(icon => icon.Path).Concat(new[] { pack.FileIcons, pack.AppFileIcons, pack.BeyondIcons, pack.BeyondFileIcons }.Where(art => art != null).SelectMany(art => art.Values));
            return files.All(File.Exists) ? pack.Folder : null;
        }
        // The shared half of an Apply or a Restore: elevated unless BetterIcon itself runs as an administrator. Fixture mode
        // never starts an elevated helper and never writes shared shortcuts: the probe stands in for Windows' answer, "Allow"
        // reporting the rows as done and anything else ("Cancel" is the default) as a declined request.
        async Task<WorkerReply> RunShared(WorkerRequest request, Func<ResultItem[]> allowed)
        {
            permissionAsked = true;
            try {
                if (fixtureSettings != null) {
                    TraceFixture("Elevation requested");
                    while (fixtureSettings.ElevationProbe == "Wait" && !IsDisposed) await Task.Delay(20);
                    if (fixtureSettings.ElevationProbe != "Allow") throw new System.ComponentModel.Win32Exception(1223);
                    return new WorkerReply { Success = true, Results = allowed() };
                }
                return await worker.Run(request, !IsAdministrator());
            }
            finally { permissionAsked = false; }
        }
        // Windows' question for permission takes the focus. The window that made it ask stays where it is meanwhile.
        bool permissionAsked;
        // What a fixture's shared half of an Apply answers: a shortcut someone changed outside BetterIcon stays as it is.
        static ResultItem[] PlannedResults(PlanItem[] plan)
        {
            return plan.Select(p => { bool ready = p.Status == "Ready" && !ChangedOutside(p.Change); return new ResultItem { Shortcut = p.Shortcut, Status = ready ? "Applied" : p.Status, Message = ready ? "" : p.Reason, Scope = "AllUsers" }; }).ToArray();
        }
        static bool Declined(Exception error)
        {
            System.ComponentModel.Win32Exception native = error as System.ComponentModel.Win32Exception;
            return native != null && native.NativeErrorCode == 1223;
        }
        // Keep successful per-shortcut defaults visible in the launcher across restarts.
        // A later successful pack application replaces only the affected overrides.
        void RememberRestoredShortcuts(ResultItem[] results, bool restored)
        {
            HashSet<string> defaults = new HashSet<string>(preferences.DefaultShortcuts ?? new string[0], StringComparer.OrdinalIgnoreCase);
            foreach (ResultItem result in results) {
                if (String.IsNullOrEmpty(result.Shortcut)) continue;
                if (restored && result.Status == "Restored") defaults.Add(result.Shortcut);
                else if (!restored && (result.Status == "Applied" || result.Status == "Unchanged")) defaults.Remove(result.Shortcut);
            }
            preferences.DefaultShortcuts = defaults.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray(); SavePreferences();
        }
        // apps: the shortcuts as they are after the change. Without them the catalog is read again.
        async Task RefreshAfterChange(AppEntry[] apps)
        {
            KeyValuePair<string, int> told = status.Said;
            if (apps != null && catalog != null && !IsDisposed && !Disposing) {
                catalog.Apps = apps; catalogEpoch++; KeepCatalogSoon();
                ShowTaskbarIcons();
                // The pack now applied. A grid whose icons are the same stays as it is.
                RenderSelection(); BuildTrayMenu();
                return;
            }
            await RefreshCatalog();
            status.Said = told;
        }
        async Task RestoreIcons(string application = null)
        {
            if (!await IconsDone() || busy) return;
            bool refresh = false;
            AppEntry[] fresh = null;
            ReadyWorker ready = null;
            string name = application == null ? null : AppNames.Display(application);
            // The button or the menu item that was chosen.
            string chosen = application != null ? RestoreItem(application) : SelectedTheme != null && SelectedTheme.IsDefault ? apply.Text : "Restore app defaults...";
            KeyValuePair<string, int> before = status.Said;
            SetBusy(true, "Looking at your apps...");
            try {
                await WaitForReconcile();
                WorkerReply preview = await worker.Run(new WorkerRequest { Action = "RestorePreview", Scope = "Both", Application = application }, false);
                // The user's own shortcuts and the shared ones come in one list, each row with its scope. Each scope is then
                // restored on its own. One whose records can't be read is a single row that says so, and stays as it is.
                ResultItem[] readable = preview.Results.Where(r => r.Status != "Unreadable").ToArray();
                ResultItem[] own = readable.Where(r => r.Scope != "AllUsers").ToArray(), shared = readable.Where(r => r.Scope == "AllUsers").ToArray();
                ShortcutChange[] changes = ChangesOf(preview.Results, application);
                // The halves in which a Restore of every app brought an icon back: from then on the original icons are in use.
                string back = null;
                Action<string, ResultItem[]> written = (half, rows) => {
                    if (application == null && rows.Any(r => r.Status == "Restored")) { RememberAppliedTheme(null); back += half; }
                    ForgetReapplyItems(half, rows, "Restored");
                    RememberOwnWrites(rows, false);
                    RememberRestoredShortcuts(rows, true);
                    NoteResults(changes, rows); refresh = true;
                };
                Func<bool, WorkerRequest> restore = originals => new WorkerRequest { Action = "Restore", Scope = "CurrentUser", Application = application, ExpectedStateHash = preview.StateHash, Originals = originals };
                WorkerRequest confirmed = restore(false);
                Func<WorkerRequest, Task> restoreOwn = async request => { ReadyWorker one = ready; ready = null; written("CurrentUser", (await (one == null ? worker.Run(request, false) : one.Go(request))).Results); };
                // No app has an icon of BetterIcon's any more, at most one that somebody changed since. The original icons are in use
                // from now on all the same, and new apps keep theirs. The records of apps that are gone take note of it: one that
                // comes back keeps its own icon.
                if (application == null && changes.All(one => one.Stays == ChangeTexts.Outside)) {
                    if (own.Length > 0) await restoreOwn(restore(true));
                    RememberAppliedTheme(null); SavePreferences();
                    if (!refresh) RenderSelection();
                    TellChange(ChangeLine(null, changes, null, ChangeTexts.Originals), changes);
                    return;
                }
                if (changes.Length == 0) {
                    // A pin can have its own backup even if the Start shortcut is already at the default.
                    AppEntry[] matches = catalog == null ? new AppEntry[0] : catalog.Apps.Where(app => app.Application == application).ToArray();
                    if (!matches.Any(app => app.RestoreAvailable) && matches.Any(app => app.UsingDefaultIcon)) {
                        RememberRestoredShortcuts(matches.Where(app => app.UsingDefaultIcon).Select(app => new ResultItem { Shortcut = app.Shortcut, Status = "Restored" }).ToArray(), true);
                        RenderSelection();
                    }
                    status.Text = String.Format(ChangeTexts.OwnAlready, name);
                    return;
                }
                if (!changes.Any(one => one.Stays == null)) { TellChange(ChangeLine(null, changes, null), changes); return; }
                // The worker for the user's own shortcuts gets ready while the window asks.
                if (own.Length > 0) ready = new ReadyWorker(worker, confirmed);
                bool? withShared = AskForChange(null, name, changes, preview.Results.Select(r => r.Message));
                if (withShared == null) { status.Said = before; return; }
                // What the user kept out of it is nothing to tell them of afterwards.
                if (withShared == false && changes.Any(one => one.Shared && one.Stays == null)) changes = changes.Where(one => !one.Shared).ToArray();
                status.Text = "Restoring the original icons...";
                string trouble = null;
                // The user's own shortcuts first: they need no permission, and stay restored if Windows' request is declined.
                // Where none of them comes back, their records only take note, and not before the shared ones are through.
                bool mine = changes.Any(one => !one.Shared && one.Stays == null);
                if (mine) await restoreOwn(confirmed);
                if (withShared.Value) {
                    try {
                        WorkerReply result = await RunShared(new WorkerRequest { Action = "Restore", Scope = "AllUsers", Application = application, ExpectedStateHash = preview.SharedStateHash, Originals = back != null },
                            () => shared.Select(r => new ResultItem { Shortcut = r.Shortcut, Status = changes.Any(one => one.Stays == null && one.Path == r.Shortcut) ? "Restored" : "Failed", Message = r.Message, Scope = "AllUsers" }).ToArray());
                        written("AllUsers", result.Results); SharedScopeChanged();
                    }
                    catch (Exception error) {
                        // Windows' question answered with a no, or the shared half failed once the other one was through.
                        if (!refresh && !Declined(error)) throw;
                        trouble = NoteShared(changes, error);
                    }
                }
                if (own.Length > 0 && (application == null ? back == "AllUsers" : !mine && trouble == null)) await restoreOwn(application == null ? restore(true) : confirmed);
                // A shared shortcut of the app that is gone now, as while an update replaces it, keeps its own icon when it is back.
                if (application != null) RememberRestoredShortcuts(shared.Where(r => !File.Exists(r.Shortcut)).Select(r => new ResultItem { Shortcut = r.Shortcut, Status = "Restored" }).ToArray(), true);
                TellChange(ChangeLine(null, changes, trouble), changes);
                fresh = await worker.Apps();
            }
            catch (Exception error) { Report(ChangeTexts.Changed(error, chosen)); }
            finally { if (ready != null) ready.Dispose(); SetBusy(false, null); }
            if (refresh) await RefreshAfterChange(fresh);
        }
        // What went wrong is told once: on the status line and, while the Launcher is in front, where it was begun then, at its foot.
        // One that was left while a pack was fetched, or apps were looked for, doesn't come back for that: both lines stand there as it
        // is opened again.
        void Report(Exception error) { TellTrouble(error.Message, busy && onlyLooking); }
        void TellTrouble(string trouble, bool quiet)
        {
            TellOutcome(trouble);
            // While the window is hidden nobody sees either, as when an app from the tray menu doesn't open.
            if (!quiet && (!Visible || WindowState == FormWindowState.Minimized)) AppAppearance.Message(this, "BetterIcon", trouble, appearancePalette);
            else TellLauncher(trouble);
        }
    }

    public sealed class LauncherContext : ApplicationContext
    {
        public LauncherContext(LauncherForm popup)
        {
            // Do not set MainForm: Application.Run would force it visible and
            // consume the first toggle after a --tray/hidden process launch.
            popup.FormClosed += delegate { ExitThread(); };
            popup.Start();
        }
    }

    static class Program
    {
        static bool Runs(string name)
        {
            Mutex running;
            if (!Mutex.TryOpenExisting(name, out running)) return false;
            running.Dispose(); return true;
        }
        static int StopAndWait(string name)
        {
            Mutex running;
            try { running = Mutex.OpenExisting(name); }
            catch (WaitHandleCannotBeOpenedException) { return 0; }
            using (running) {
                Stopwatch timeout = Stopwatch.StartNew();
                bool signaled = false;
                while (true) {
                    bool acquired = false;
                    try {
                        try { acquired = running.WaitOne(0); }
                        catch (AbandonedMutexException) { acquired = true; }
                        if (acquired) return 0;
                    }
                    finally { if (acquired) running.ReleaseMutex(); }
                    if (timeout.ElapsedMilliseconds >= 10000) return 2;
                    if (!signaled) {
                        try { using (EventWaitHandle signal = EventWaitHandle.OpenExisting(name + ".InstallStop")) signaled = signal.Set(); }
                        catch (WaitHandleCannotBeOpenedException) { }
                    }
                    // Retry the startup race before the installer event exists.
                    // Older releases expose only .Stop, whose handler can close
                    // unsaved dialogs. Never fall back to that unsafe protocol.
                    Thread.Sleep(50);
                }
            }
        }

        // The methods a start uses are compiled beside it, from the list the last start left in the state folder. This one's is written
        // half a minute later, or as the program ends. Only the copy that stays comes here: another would leave a list of next to
        // nothing.
        static void CompileAhead(string state)
        {
            try {
                Directory.CreateDirectory(state);
                ProfileOptimization.SetProfileRoot(state); ProfileOptimization.StartProfile("tray-start.prof");
                Task.Delay(30000).ContinueWith(done => ProfileOptimization.StartProfile(null));
            }
            catch (Exception error) { Trace.WriteLine("BetterIcon start profile: " + error.Message); }
        }
        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            // Setup's own switches never show a message box: Setup reads their exit codes and files.
            bool stopAndWait = false, quietErrors = args.Contains("--stop-and-wait") || args.Contains("--probe-webp") || args.Contains("--setup-status");
            try {
                string source = AppDomain.CurrentDomain.BaseDirectory, configPath = null, statusPath = null, setupDownloads = null;
                bool hidden = false, stop = false, probeWebP = false;
                for (int i=0; i<args.Length; i++) {
                    if (args[i] == "--tray") hidden = true;
                    else if (args[i] == "--stop") stop = true;
                    else if (args[i] == "--stop-and-wait") stopAndWait = true;
                    else if (args[i] == "--source-folder" && i+1<args.Length) source = Path.GetFullPath(args[++i]);
                    else if (args[i] == "--config" && i+1<args.Length) configPath = Path.GetFullPath(args[++i]);
                    // Hidden switches for Setup: whether Windows decodes WebP (exit code), what the optional downloads
                    // page offers (an INI file), and the downloads chosen there, which this program then fetches.
                    else if (args[i] == "--probe-webp") probeWebP = true;
                    else if (args[i] == "--setup-status" && i+1<args.Length) statusPath = Path.GetFullPath(args[++i]);
                    else if (args[i] == "--setup-downloads" && i+1<args.Length) setupDownloads = args[++i];
                    else throw new ArgumentException("Unknown launcher option.");
                }
                string identity = WindowsIdentity.GetCurrent().User.Value + "|" + (configPath ?? "main");
                string hash; using (SHA256 sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(identity))).Replace("-", "");
                string name = "Local\\BetterIcon.Tray." + hash;
                // Setup extracts this EXE alone. Stopping does not need helper
                // scripts, artwork, or even an extant fixture configuration file.
                if (stopAndWait) return StopAndWait(name);
                FixtureConfig fixture = null;
                if (configPath != null) {
                    fixture = new JavaScriptSerializer().Deserialize<FixtureConfig>(File.ReadAllText(configPath));
                    if (fixture == null || fixture.ShortcutDirectory == null || fixture.ShortcutDirectory.Length == 0 || String.IsNullOrWhiteSpace(fixture.StateDirectory)) throw new ArgumentException("Fixture configuration requires both shortcut and state directories.");
                    if (!Path.IsPathRooted(fixture.StateDirectory) || fixture.ShortcutDirectory.Any(p => !Path.IsPathRooted(p) || !Directory.Exists(p))) throw new ArgumentException("Fixture paths must be absolute; shortcut directories must exist.");
                    fixture.ConfigPath = configPath;
                }
                if (probeWebP) {
                    try { return SetupProbe.WebP(source, fixture); }
                    catch (Exception error) { Console.Error.WriteLine(error.Message); return 10; }
                }
                if (statusPath != null) return SetupProbe.Status(source, fixture, statusPath);
                // Setup's choices wait in the state folder until the running copy has fetched them or the user declines.
                if (setupDownloads != null) SetupDownloadRequest.Merge(SetupProbe.StateFolder(fixture), setupDownloads);
                if (stop) { try { using (EventWaitHandle signal = EventWaitHandle.OpenExisting(name + ".Stop")) signal.Set(); } catch (WaitHandleCannotBeOpenedException) { } return 0; }
                // An update may be replacing this version right now.
                string replacement = Runs(name) ? null : UpdateHandover.Replacement(SetupProbe.StateFolder(fixture), source);
                if (replacement != null) {
                    string folder = Path.GetDirectoryName(replacement), options = (hidden ? "--tray " : "") + "--source-folder " + WorkerClient.Quote(folder) + (configPath == null ? "" : " --config " + WorkerClient.Quote(configPath));
                    using (Process.Start(new ProcessStartInfo(replacement, options) { UseShellExecute = false, WorkingDirectory = folder })) { }
                    return 0;
                }
                bool first;
                using (Mutex singleton = new Mutex(true, name, out first)) {
                    if (!first) {
                        try { using (EventWaitHandle signal = EventWaitHandle.OpenExisting(name + ".Show")) signal.Set(); } catch (WaitHandleCannotBeOpenedException) { }
                        return 0;
                    }
                    try {
                        CompileAhead(SetupProbe.StateFolder(fixture));
                        if (!File.Exists(Path.Combine(source, "BetterIcon.TrayWorker.ps1"))) throw new FileNotFoundException("Keep the tray application beside its Windows helper files, or launch it using Start-Tray.cmd.");
                        using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Show"))
                        using (EventWaitHandle quit = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Stop"))
                        using (EventWaitHandle installQuit = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".InstallStop"))
                        using (LauncherForm form = new LauncherForm(source, fixture, hidden, show, quit, installQuit))
                        using (LauncherContext context = new LauncherContext(form)) Application.Run(context);
                    }
                    finally { singleton.ReleaseMutex(); }
                }
                return 0;
            }
            catch (Exception error) {
                if (quietErrors) Console.Error.WriteLine(error.Message);
                else MessageBox.Show(error.Message, "BetterIcon could not start", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
    }
}
