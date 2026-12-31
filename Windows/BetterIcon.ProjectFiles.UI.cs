using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BetterIcon.Tray
{
    public sealed partial class LauncherForm
    {
        void ShowSavedPack(ThemeEntry pack) { ShowSavedPack(pack, false); }
        // Select a saved pack where its artwork applies. An edited pack keeps its place in both lists. A list keeps its choice
        // when the pack has nothing for the apps here, and the line says what the pack has.
        void ShowSavedPack(ThemeEntry pack, bool fromFiles)
        {
            bool appUsesPack = SelectedTheme != null && SelectedTheme.Managed && SelectedTheme.LibraryId == pack.LibraryId;
            bool filesUsePack = SelectedFileTheme != null && SelectedFileTheme.Managed && SelectedFileTheme.LibraryId == pack.LibraryId;
            string app = pack.OffersAppIcons && (appUsesPack || (!fromFiles && pack.DrawsAppIcons)) ? pack.Id : null;
            string files = pack.OffersFileIcons && (filesUsePack || (pack.DrawsFileIcons && (fromFiles || !pack.DrawsAppIcons))) ? pack.Id : null;
            if (files == null && filesUsePack) preferences.FileTheme = null;
            ReloadPacks(app, files);
            // An edit leaves the pack's earlier artwork behind.
            RemoveUnusedArtwork(); PackArtworkChanged();
            string other = OtherAppsText(pack, appUsesPack ? false : filesUsePack ? true : (bool?)null, "It has"), unused = PackLibrary.NotUsedText(pack.NotUsed);
            status.Text = "Saved " + pack.Name + "." + StillLeftOut(pack) + (other == null ? "" : " " + other) + (unused == null ? "" : " " + unused);
        }
        // What a pack that was just saved still leaves out, after the sentence that says so: a change to something else leaves
        // what the pack has lost in it.
        string StillLeftOut(ThemeEntry saved)
        {
            string leftOut = LeftOutText((CurrentPack(saved.Id) ?? saved).LeftOut);
            return leftOut == null ? "" : " " + leftOut;
        }
        // File types keep their opener. Only the current user's icon for each file class changes,
        // and the earlier value is kept so it can be restored exactly.
        async Task ChangeFileIcons(bool restoring)
        {
            if (!await IconsDone()) return;
            ThemeEntry pack = SelectedFileTheme;
            if (busy || (!restoring && pack == null)) return;
            // As Apply icons does, the pack's art for the files of other apps on this PC is offered first. Once they are added, the
            // lists are read again and the pack has their art.
            if (!restoring && ThemeEntry.Some(pack.BeyondFileIcons)) {
                if (await OfferBeyondApps(pack.WithoutOtherIcons())) {
                    addedOnTheWay = offerAdded;
                    try { await ChangeFileIcons(false); }
                    finally { addedOnTheWay = null; }
                    return;
                }
                NotePreview(filePreview, pack, true);
                string other = OtherAppsText(pack, true, "This pack has");
                if (other != null) { status.Text = other; return; }
            }
            string added = addedOnTheWay == null ? "" : addedOnTheWay + " ";
            KeyValuePair<string, int> before = status.Said;
            FileArtwork artwork = restoring ? new FileArtwork() : ProjectFormat.Artwork(pack);
            Dictionary<string, string> formats = artwork.Formats, applications = artwork.Applications, unlisted = artwork.Unlisted;
            SetBusy(true, "Looking at your file types...");
            try {
                await WaitForReconcile();
                string directory = FileIconDirectory();
                bool live = fixtureLog == null;
                string key = FileIconClassesKey(directory, live);
                using (RegistryKey overlay = live ? Registry.CurrentUser.OpenSubKey(key, true) : Registry.CurrentUser.CreateSubKey(key))
                using (RegistryKey choices = live ? Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts") : null) {
                    ProjectIconStore store = new ProjectIconStore(directory, live ? Registry.ClassesRoot : overlay, overlay, choices, live, AddedPrograms());
                    // Artwork that no icon can be made of leaves only its own item out. The line afterwards names it.
                    List<LeftOutItem> failures = new List<LeftOutItem>();
                    List<ProjectIconChange> plan;
                    while (true) {
                        plan = await Task.Run(() => store.Review(formats, applications, unlisted, restoring));
                        // A pack has artwork for a hundred file types, and a PC opens some of them with these apps. So the first review has the
                        // artwork files in the place of the icons, which begin with a quote, and those of what can change here are then made
                        // into icons. A type that can change only by the next review gets its own icon in one more round.
                        string[] files = restoring ? new string[0] : plan.Where(row => row.CanChange && row.Icon[0] != '"').Select(row => row.Icon).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                        if (files.Length == 0) break;
                        WorkerReply reply = await worker.Run(new WorkerRequest { Action = "PrepareProjectIcons", Artwork = files }, false);
                        foreach (string file in files) {
                            string icon, reason = null, item = null, name = null;
                            if (!reply.FileIcons.TryGetValue(file, out icon) && !reply.FileIconProblems.TryGetValue(file, out reason)) throw new IOException("An icon is missing in the helper's response.");
                            // What can't be used keeps its place with null (FileArtwork).
                            foreach (Dictionary<string, string> art in new[] { formats, applications, unlisted })
                                foreach (string entry in art.Where(one => file.Equals(one.Value, StringComparison.OrdinalIgnoreCase)).Select(one => one.Key).ToArray()) {
                                    art[entry] = icon;
                                    if (item == null) { item = art == formats ? entry : PackLibrary.UnlistedKey(entry); name = PackLibrary.ItemName(item) + (art == unlisted ? " (other file types)" : ""); }
                                }
                            if (icon == null) failures.Add(new LeftOutItem { Item = name, Key = item, Reason = reason, Kind = "File" });
                        }
                    }
                    if (plan.Count == 0) {
                        if (restoring) RememberAppliedFiles(null);
                        // An added app opens none that BetterIcon knows of, as one whose shortcut starts it with options.
                        string[] idle = formats.Count + applications.Count > 0 ? new string[0] : unlisted.Keys.Where(ArtCraftApps.IsCustom).Select(AppNames.Display).ToArray();
                        status.Text = added + (restoring ? ChangeTexts.OriginalFiles : failures.Count > 0 ? ChangeTexts.NoFiles + " " + LeftOutText(failures.ToArray()) :
                            idle.Length > 0 ? "No file type that BetterIcon can change opens with " + AppNames.Join(idle) + " on this PC." : "This pack has no artwork for file types on this PC.");
                        return;
                    }
                    ShortcutChange[] changes = plan.Select(row => FileChange(row, restoring)).ToArray();
                    // Somebody changed every one since: the original icons are in use from now on all the same.
                    bool originals = restoring && changes.All(one => one.Stays == ChangeTexts.Outside);
                    string none = originals ? ChangeTexts.OriginalFiles : ChangeTexts.NoFiles + (changes.All(one => one.NoIcon) ? " " + ChangeTexts.NoneOpens : "");
                    // Where every file type has the pack's icon already, or none can have it, there is nothing to ask.
                    if (plan.Any(row => row.CanChange)) {
                        if (AskForChange(restoring ? null : pack, null, changes, new string[0], true) == null) {
                            // Nothing has happened, but for the apps that were added on the way.
                            if (added.Length == 0) status.Said = before; else status.Text = added + ChangeTexts.NoFiles;
                            return;
                        }
                        added = "";
                        status.Text = restoring ? "Restoring the original file icons..." : "Applying the file icons...";
                        await Task.Run(() => store.Commit(formats, applications, unlisted, restoring, plan));
                    }
                    if (originals || changes.Any(one => one.Stays == null)) RememberAppliedFiles(restoring ? null : pack);
                    TellChange(added + ChangeLine(restoring ? null : pack, changes, failures.Count == 0 ? null : LeftOutText(failures.ToArray()), none, true), changes);
                }
            }
            catch (Exception error) { Report(ChangeTexts.Changed(error, restoring && pack != null ? "Restore file icons..." : applyFiles.Text)); }
            finally { SetBusy(false, null); }
        }
        // Why a file type stays as it is, in the words of the lists.
        static readonly Dictionary<string, string> FileStays = new Dictionary<string, string> {
            { ProjectIconStore.OtherDefault, ChangeTexts.OtherApp }, { ProjectIconStore.NoDefault, ChangeTexts.NoApp }, { ProjectIconStore.ChangedOutside, ChangeTexts.Outside }, { ProjectIconStore.StrangeValue, ChangeTexts.StrangeIcon },
            { ProjectIconStore.SharedIcon, ChangeTexts.SharesIcon }, { ProjectIconStore.UnreadableRecord, ChangeTexts.Unread }, { ProjectIconStore.LostArtwork, ChangeTexts.LostImage } };
        // A file type in the window and in the lists: its extensions, with the app they are of in the tooltip.
        static ShortcutChange FileChange(ProjectIconChange row, bool restoring)
        {
            string app = AppNames.Display(row.Application ?? ProjectIconStore.TargetApplication(row.Target) ?? ""), about = row.Extensions + (app.Length == 0 ? "" : " (" + app + ")"), stays = null;
            if (!row.CanChange && row.Reason != ProjectIconStore.Applied && !FileStays.TryGetValue(row.Reason, out stays)) stays = row.Reason;
            if (stays == null && !restoring) {
                if (row.Unlisted) about += Environment.NewLine + String.Format(ChangeTexts.AllFiles, ChangeTexts.Of(app));
                if (ProjectIconStore.OpenWithApplication(row.Target) != null) about += Environment.NewLine + String.Format(ChangeTexts.OpenWithToo, ChangeTexts.Of(app));
            }
            return new ShortcutChange { App = row.Target, Name = row.Extensions, Path = about, Stays = stays, NoIcon = stays == ChangeTexts.OtherApp || stays == ChangeTexts.NoApp };
        }
        // The pack whose file icons are in use now. Null: the original ones are back.
        void RememberAppliedFiles(ThemeEntry pack) { preferences.AppliedFileTheme = pack == null ? ThemeEntry.DefaultThemeId : pack.Id; SavePreferences(); }
        string FileIconDirectory() { return Path.Combine(Path.GetDirectoryName(preferencesPath), "project-file-icons"); }
        // Whether a file type has an icon of BetterIcon's now.
        bool HasFileIcons()
        {
            string directory = FileIconDirectory();
            if (!Directory.Exists(directory) || !Directory.EnumerateFiles(directory, "*.json").Any()) return false;
            using (RegistryKey overlay = Registry.CurrentUser.OpenSubKey(FileIconClassesKey(directory, fixtureLog == null)))
                return overlay != null && new ProjectIconStore(directory, overlay, overlay, null, false).HasIcons();
        }
        // The user's Classes overlay, or a disposable hive of its own for each fixture.
        static string FileIconClassesKey(string directory, bool live)
        {
            if (live) return @"Software\Classes";
            using (SHA256 sha = SHA256.Create())
                return @"Software\BetterIcon-Fixtures\" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(directory))).Replace("-", "") + @"\Classes";
        }
        // File icons after app updates, in the background, with the same store and hive as ChangeFileIcons.
        // It runs only when file icons were applied, and returns its notices for the status line.
        async Task<List<Notice>> ReconcileFileIcons()
        {
            string directory = FileIconDirectory();
            try {
                if (!Directory.Exists(directory) || !Directory.EnumerateFiles(directory, "*.json").Any()) return new List<Notice>();
                bool live = fixtureLog == null;
                string key = FileIconClassesKey(directory, live);
                Dictionary<string, string> added = AddedPrograms();
                List<ProjectReconcileRow> rows = await Task.Run(() => {
                    using (RegistryKey overlay = live ? Registry.CurrentUser.OpenSubKey(key, true) : Registry.CurrentUser.CreateSubKey(key))
                    using (RegistryKey choices = live ? Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts") : null) {
                        if (overlay == null) return new List<ProjectReconcileRow>();
                        return new ProjectIconStore(directory, live ? Registry.ClassesRoot : overlay, overlay, choices, live, added).Reconcile();
                    }
                });
                if (IsDisposed || Disposing) return new List<Notice>();
                return FileIconNotices(rows);
            }
            catch (Exception error) { System.Diagnostics.Trace.WriteLine("BetterIcon file icons after app updates: " + error.Message); return new List<Notice>(); }
        }
    }
}
