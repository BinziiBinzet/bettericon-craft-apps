// What BetterIcon does beside the window, which goes on meanwhile. Icons that are chosen on the Launcher show at once and go onto their
// shortcuts one after the other, and the apps and packs are looked through. A thin bar along the foot says that something goes on, and the
// lines there say what.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BetterIcon.Tray
{
    public static class WorkTexts
    {
        // An icon change under way (BeyondTexts.Applying) with more behind it.
        public const string ApplyingMore = "Changing the icon of {0}, then {1} more...";
        // What comes after them holds the window until they are done.
        public const string Finishing = "Finishing your icon changes...";
        // What came of several.
        public const string AppliedApps = "{0} apps now have the icons you chose.";
    }

    // An icon chosen for an app on its tile, or its own icon back, on its way to the app's shortcuts.
    sealed class IconChange
    {
        public string App, Name;
        // The chosen image, or null for the app's own icon.
        public string Picture;
        // The app's tiles show it. An image that can't be drawn changes none.
        public bool Shows;
        // It was tried with others before, and now comes by itself.
        public bool Alone;
        // The shortcuts of its app that all users share had their turn.
        public bool SharedDone;
        // It has its place among those that wait: its image was copied and drawn.
        public Task Ready;
        // The name of the pack that the image was saved in.
        public string Pack;
        // What became of the app's shortcuts, or what went wrong before that.
        public ShortcutChange[] Rows; public string Trouble;
        // What is to be said besides, of other programs that were this app until now (ChooseItsPrograms).
        public string Besides = "";
        // The user has read what came of it. The lists may still have to take it in.
        public bool Told;
        public bool Changed { get { return Rows != null && Rows.Any(one => one.Stays == null); } }
    }

    public sealed partial class LauncherForm
    {
        // ---- The thin bar, and the words of the work -----------------------------------------------------------------------------------
        readonly ProgressBar workBar = new ThemedProgressBar { Name = "WorkBar", Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 0, Visible = false };
        // It appears after the same wait as the loading bar (loadingWait).
        readonly System.Windows.Forms.Timer workDelay = new System.Windows.Forms.Timer();
        bool workShown;
        // The words the status line got last.
        string workSaid;
        // What goes on, or null. Whoever works beside the window has its words from here, so that nobody writes over the others: an icon
        // change is named before a look for apps and packs.
        string WorkText
        {
            get {
                IconChange[] changes = iconsNow.Concat(iconsWait).ToArray();
                if (changingIcons && changes.Length > 0) return changes.Length == 1 ? String.Format(BeyondTexts.Applying, changes[0].Name) : String.Format(WorkTexts.ApplyingMore, changes[0].Name, changes.Length - 1);
                return looks.LastOrDefault();
            }
        }
        void BuildWorkBar()
        {
            Controls.Add(workBar); workBar.BringToFront();
            workDelay.Tick += delegate { workDelay.Stop(); workShown = WorkText != null; PlaceWorkBar(); };
            pages.SelectedIndexChanged += delegate { PlaceWorkBar(); };
            appSettingsView.VisibleChanged += delegate { PlaceWorkBar(); };
            WorkAlong(launcherFooter); WorkAlong(manageSettings.Parent);
        }
        // The bar follows this foot. That of Settings is made with its page.
        void WorkAlong(Control foot) { foot.LocationChanged += delegate { PlaceWorkBar(); }; foot.SizeChanged += delegate { PlaceWorkBar(); }; }
        // Called whenever what goes on has changed: the status line and the Launcher's foot say it, and the bar comes or goes.
        void ShowWork()
        {
            string text = WorkText;
            // An operation that holds the window has the status line to itself, and each of the words is said once. What came of a change
            // while a look goes on stays there.
            if (text != null && !busy && (text != workSaid || status.Text.Length == 0) && (changingIcons || status.Text != outcome)) { workSaid = text; status.Text = text; }
            if (text == null) {
                // The words don't outlast the work. Where it came to something the line says that next.
                if (!busy && status.Text == workSaid) status.Text = "";
                workSaid = null; workShown = false; workDelay.Stop();
            }
            else {
                workBar.AccessibleName = text;
                if (loadingWait <= 0) workShown = true;
                else if (!workShown && !workDelay.Enabled) { workDelay.Interval = loadingWait; workDelay.Start(); }
            }
            // On the Launcher, where the status line isn't, a screen reader has the words from the foot (TellLauncher).
            if (launcherResult == null) { launcherSaid.Visible = text != null; if (text != null && launcherSaid.Text != text) launcherSaid.Text = text; }
            PlaceLauncherFooter(); PlaceWorkBar();
        }
        // Along the upper edge of the foot of the page that is open. It lies over the window, so nothing moves when it comes or goes, and it
        // is never higher than the room above the foot's buttons and words. An operation's own bar has the place while it shows.
        void PlaceWorkBar()
        {
            bool show = workShown && !loadingShown;
            Control foot = AppSettingsOpen ? appSettingsStatus.Parent : pages.SelectedTab == launcherPage ? launcherFooter : manageSettings.Parent;
            if (show && foot != null) {
                int room = foot.Controls.Cast<Control>().Where(one => one.Visible && one.Height > 1).Select(one => one.Top).DefaultIfEmpty(foot.Height).Min();
                // 4 pixels where a line of text has 18.
                Rectangle place = new Rectangle(PointToClient(foot.PointToScreen(Point.Empty)), new Size(foot.Width, Math.Max(1, Math.Min(Font.Height * 2 / 9, room))));
                if (workBar.Bounds != place) workBar.Bounds = place;
            }
            if (workBar.MarqueeAnimationSpeed > 0 == show) return;
            workBar.MarqueeAnimationSpeed = show ? 30 : 0; workBar.Visible = show;
            if (show) workBar.BringToFront();
        }

        // ---- The queue of icon changes -------------------------------------------------------------------------------------------------
        // Those that wait, in their order. Those that are being written. And those that are done, while the lists still have to take them in.
        readonly List<IconChange> iconsWait = new List<IconChange>(), iconsDone = new List<IconChange>();
        IconChange[] iconsNow = new IconChange[0];
        // From the first change until the last one is on its shortcuts. The shortcuts, the packs and the records are the queue's meanwhile.
        bool changingIcons;
        Task iconWork = Task.FromResult(0), iconsTaken = Task.FromResult(0);
        // A shortcut was written since the apps were read.
        bool iconsWritten;
        // The personal pack as the queue saved it last. The lists take it at the next quiet moment (TakeInIcons).
        ThemeEntry savedPack;
        // The pack in use was the chosen one in Manage Icons as the changes began, by its ID.
        string usedChoice;
        // What is still to come of the changes: they are not done, or not in the lists yet.
        bool IconsUnderWay { get { return changingIcons || !iconsTaken.IsCompleted; } }
        // An operation waits for them and holds the window (IconsDone).
        bool finishingIcons;
        // When the last change was chosen, and for how many seconds after it Windows doesn't ask for permission yet.
        DateTime chosenAt;
        double askAfter = 4;

        // An icon was chosen for a Launcher tile, or with path null the app's own one. The tile shows it at once, and the shortcuts follow in
        // their turn.
        async Task ChangeTile(AppEntry target, string path)
        {
            // Where several programs were one app until now, the user says first which of them get the icon.
            string besides = path == null ? "" : await ChooseItsPrograms(target.Application);
            if (besides == null) return;
            // An operation that began while the image was chosen ends first.
            while (Changing && !finishingIcons && !IsDisposed) await Task.Delay(50);
            if (IsDisposed || Disposing) return;
            ForgetResult(true);
            IconChange change = new IconChange { App = target.Application, Name = AppNames.Display(target.Application), Picture = path, Besides = besides, Shows = path == null };
            iconsWait.Add(change); chosenAt = DateTime.UtcNow;
            bool begins = !changingIcons;
            if (begins && iconsTaken.IsCompleted) usedChoice = SelectedTheme != null && themes.InUse(SelectedTheme) ? SelectedTheme.Id : null;
            if (begins) { changingIcons = true; catalogEpoch++; }
            change.Ready = TakePlace(change);
            if (begins) iconWork = ChangeIcons();
            // The picture comes before the words, unless it takes a while.
            await Task.WhenAny(change.Ready, Task.Delay(100));
            if (!IsDisposed && !Disposing) ShowWork();
            await change.Ready;
        }
        // Once its image is there and can be drawn, a change is on its tile, and takes the place of an older one for the same app that
        // hasn't begun, which is never written. An image that can't be drawn leaves both as they are, and its turn says what is wrong.
        async Task TakePlace(IconChange change)
        {
            int size = preferences.IconSize;
            if (change.Picture != null) {
                Task<bool> taken = Task.Run(() => TakePicture(change, size));
                // From the file dialog, which closes after this, the image is waited for: the window gets no turn until the dialog is gone.
                if (choosingIcon) taken.Wait(500);
                change.Shows = await taken;
            }
            if (!change.Shows || !iconsWait.Contains(change) || IsDisposed || Disposing) return;
            IconChange[] older = iconsWait.TakeWhile(one => one != change).Where(one => one.App == change.App).ToArray();
            if (older.Length > 0) {
                iconsWait.Remove(change); iconsWait.Insert(iconsWait.IndexOf(older[0]), change);
                iconsWait.RemoveAll(older.Contains);
            }
            ShowTile(change.App);
            if (choosingIcon) apps.Update();
            // It is painted before anything else goes on.
            await Task.Delay(1);
        }
        // The chosen file can change or go before its turn, so the change has a copy of it. Where there is none, its turn finds what is
        // wrong with the file itself. Returns whether it can be drawn.
        string ChosenIcons { get { return Path.Combine(stateDirectory, "chosen-icons"); } }
        bool TakePicture(IconChange change, int size)
        {
            try {
                PackLibrary.RegularPath(change.Picture);
                if (new FileInfo(change.Picture).Length > PackLibrary.MaxImageBytes) return false;
                string copy = Path.Combine(ChosenIcons, Guid.NewGuid().ToString("N") + Path.GetExtension(change.Picture).ToLowerInvariant());
                Directory.CreateDirectory(ChosenIcons); File.WriteAllBytes(copy, File.ReadAllBytes(change.Picture));
                change.Picture = copy;
                using (Bitmap drawn = Decode(thumbnails, new[] { DescribeCachedArtwork(thumbnails, copy, 0) }, size)[0]) return drawn != null;
            }
            catch (Exception error) { Trace.WriteLine("BetterIcon chosen icon: " + error.Message); return false; }
        }
        // What a tile shows before the shortcuts have it: the app's newest change. Where somebody changed the shortcut outside BetterIcon the
        // change leaves it as it is, so its tile stays as well. A developer build goes with its app.
        IconChange TileChange(AppEntry entry, IEnumerable<AppEntry> entries)
        {
            IconChange change = NewestChange(entry.Application);
            IEnumerable<AppEntry> shortcuts = !entry.DeveloperBuild ? new[] { entry } : entries.Where(app => !app.DeveloperBuild && app.Application == entry.Application);
            return change == null || shortcuts.All(one => ChangedOutside(one.Change)) ? null : change;
        }
        IconChange NewestChange(string app) { return iconsDone.Concat(iconsNow).Concat(iconsWait).LastOrDefault(one => one.Shows && one.App == app); }
        // An app's tiles get the picture they have now. The others are left alone, so this takes a moment only, and nothing that is open or
        // held is in its way.
        void ShowTile(string app)
        {
            if (catalog == null || IsDisposed || Disposing) return;
            ThemeEntry theme = AppliedTheme(); bool defaults = preferences.AppliedTheme == ThemeEntry.DefaultThemeId;
            AppEntry[] entries = appTiles.Select(tile => tile.Entry).ToArray();
            try {
                foreach (LauncherTile tile in appTiles.Where(one => one.Entry.Application == app).ToArray()) {
                    // A tile that was moved has the picture of its old place still (ReorderApps).
                    int at = tile.ImageIndex; KeyValuePair<string, int> art = TileArtwork(tile.Entry, entries, theme, defaults);
                    if (appSources[at].Path == art.Key && appSources[at].Index == art.Value) continue;
                    ArtworkSource source = DescribeCachedArtwork(thumbnails, art.Key, art.Value);
                    Bitmap image = Decode(thumbnails, new[] { source }, preferences.IconSize)[0];
                    source.StandIn = image == null;
                    appArtwork[at].Dispose(); appArtwork[at] = image ?? FallbackThumbnail(Icon, DecodedSize(preferences.IconSize, source)); appSources[at] = source;
                    apps.Redraw(at);
                }
            }
            // The change itself goes on, and its picture comes with the lists.
            catch (Exception error) { Trace.WriteLine("BetterIcon tile: " + error.Message); }
        }

        // ---- The queue at work ---------------------------------------------------------------------------------------------------------
        // One change after the other goes onto its shortcuts. What waits together goes in one step: the chosen icons into the pack, as one new
        // revision, and onto the shortcuts with one worker, and the apps' own icons back with another. The shortcuts that all users share come
        // last, so that Windows asks once.
        async Task ChangeIcons()
        {
            string trouble = null;
            var failed = new List<IconChange>();
            try {
                // A check after app updates that is under way ends first. The next one waits for the queue (CanReconcileNow).
                await ReconcileEnded();
                // A pack that is loaded in Manage Icons has the window, and the lines with it. What came of the changes is told after that.
                while ((iconsWait.Count > 0 || (busy && !finishingIcons && !leaving)) && !IsDisposed && !Disposing) {
                    if (iconsWait.Count == 0) { await Task.Delay(50); continue; }
                    IconChange first = iconsWait[0];
                    await first.Ready;
                    // A newer one has its place by now.
                    if (!iconsWait.Contains(first)) continue;
                    IconChange[] together = first.Alone || !first.Shows ? new[] { first } : iconsWait.Where(one => one.Shows && !one.Alone && (one.Picture == null) == (first.Picture == null)).ToArray();
                    iconsWait.RemoveAll(together.Contains);
                    IconChange[] wrong = await ChangeTogether(together);
                    // Of an app only the last word counts.
                    failed.RemoveAll(old => together.Any(one => one.App == old.App)); failed.AddRange(wrong);
                    if (iconsWait.Count == 0) trouble = await ChangeSharedIcons() ?? trouble;
                }
            }
            // Whatever it is, the changes that are left don't wait for ever.
            catch (Exception error) {
                foreach (IconChange one in iconsNow.Concat(iconsWait)) { one.Trouble = Named(one, error); failed.Add(one); }
                iconsWait.Clear();
            }
            if (IsDisposed || Disposing) return;
            changingIcons = false; iconsNow = new IconChange[0]; catalogEpoch++;
            // Shortcuts that changed meanwhile are looked at now, except those BetterIcon wrote itself.
            ownWritesUntil = DateTime.UtcNow + BackgroundTime(10); FlushShortcutEvents();
            LetIconWorkerGo(); ShowWork();
            string line = IconsLine(failed, trouble); IconChange[] done = iconsDone.Where(one => !one.Told).ToArray();
            foreach (IconChange one in done) one.Told = true;
            // Where nothing became of a change, the app's tile shows again what is true.
            iconsDone.RemoveAll(one => !one.Changed);
            foreach (string app in AppsOf(failed.Concat(done.Where(one => !one.Changed)))) ShowTile(app);
            if (iconsTaken.IsCompleted) iconsTaken = TakeInIcons();
            TellInPlace(line, done.SelectMany(one => one.Rows));
            // While the window is hidden nobody sees what went wrong, and an operation that waited has the line at once.
            if (failed.Count > 0 && !leaving && (finishingIcons || !Visible || WindowState == FormWindowState.Minimized)) AppAppearance.Message(this, "BetterIcon", line, appearancePalette);
            else TellLauncher(line, leftApps);
            // A look for apps and packs that ends next may have the status line, unless something went wrong or was left as it is and only
            // that line says so.
            if (launcherResult != null || (failed.Count == 0 && leftApps == null)) outcome = null;
        }
        // Changes of one kind in one step. Those that fail are tried once more, each by itself, so that an image that can't be used costs only
        // its own app. Returns those that failed then too.
        async Task<IconChange[]> ChangeTogether(IconChange[] changes)
        {
            iconsNow = changes; ShowWork();
            Exception wrong = null;
            try { if (changes[0].Picture == null) await RestoreOwnIcons(changes); else await ApplyChosenIcons(changes); }
            catch (Exception error) { wrong = error; }
            iconsNow = new IconChange[0];
            if (wrong == null) {
                iconsDone.RemoveAll(old => changes.Any(one => one.App == old.App)); iconsDone.AddRange(changes);
                return new IconChange[0];
            }
            Trace.WriteLine("BetterIcon icon changes: " + wrong.Message);
            IconChange[] again = changes.Where(one => one.Shows && !one.Alone).ToArray();
            foreach (IconChange one in again) one.Alone = true;
            // Not where a newer one waits.
            iconsWait.InsertRange(0, again.Where(one => !iconsWait.Any(newer => newer.Shows && newer.App == one.App)).ToArray());
            IconChange[] failed = changes.Except(again).ToArray();
            foreach (IconChange one in failed) one.Trouble = Named(one, wrong);
            if (failed.Length > 0) NoteWebPFailure(wrong);
            return failed;
        }
        static string Named(IconChange change, Exception error) { return error.Message.Contains(change.Name) ? error.Message : change.Name + ": " + error.Message; }
        static string[] AppsOf(IEnumerable<IconChange> changes) { return changes.Select(one => one.App).ToArray(); }
        static bool Goes(PlanItem item) { return item.Status == "Ready" && !ChangedOutside(item.Change); }

        async Task ApplyChosenIcons(IconChange[] changes)
        {
            ThemeEntry basis = AppliedPack();
            Dictionary<string, string> pictures = changes.ToDictionary(one => one.App, one => one.Picture); string[] keys = AppsOf(changes);
            ThemeEntry pack = savedPack = await SavePack(() => library.ReplaceAppIcons(basis, pictures));
            string folder = await Task.Run(() => PackFolder(pack));
            PlanItem[] plan = (await worker.Run(new WorkerRequest { Action = "Preview", Theme = pack.Id, Scope = "Both", Applications = keys, PackFolder = folder }, false)).Plan, own = plan.Where(item => item.Scope != "AllUsers").ToArray();
            foreach (IconChange one in changes) { one.Pack = pack.Name; one.Rows = ChangesOf(plan.Where(item => item.Application == one.App).ToArray()); }
            if (!own.Any(Goes)) return;
            IconsWritten("CurrentUser", await WriteIcons(new WorkerRequest { Action = "Apply", Theme = pack.Id, Scope = "CurrentUser", Applications = keys, PackFolder = folder, ExpectedPlan = own }), changes);
            RememberAppliedIcons(pack, AppsOf(changes.Where(one => one.Rows.Any(row => !row.Shared && row.Stays == null))));
        }
        async Task RestoreOwnIcons(IconChange[] changes)
        {
            WorkerReply preview = await worker.Run(new WorkerRequest { Action = "RestorePreview", Scope = "Both", Applications = AppsOf(changes) }, false);
            foreach (IconChange one in changes) {
                one.Rows = ChangesOf(preview.Results.Where(row => row.Status == "Unreadable" || row.Application == one.App).ToArray(), one.App);
                if (one.Rows.Length > 0) continue;
                // A pin can have its own backup even if the Start shortcut is already at the default.
                AppEntry[] here = catalog.Apps.Where(app => app.Application == one.App).ToArray();
                if (!here.Any(app => app.RestoreAvailable)) KeepsOwnIcon(here.Where(app => app.UsingDefaultIcon).Select(app => app.Shortcut));
            }
            // Where none of an app's own shortcuts comes back their records only take note, and not before the shared ones are through.
            string[] back = AppsOf(changes.Where(OwnGo));
            if (back.Length > 0) IconsWritten("CurrentUser", await WriteIcons(new WorkerRequest { Action = "Restore", Scope = "CurrentUser", Applications = back, ExpectedStateHash = preview.StateHash }), changes);
            // A shared shortcut that is gone now, as while an update replaces it, keeps its own icon when it is back.
            KeepsOwnIcon(preview.Results.Where(row => row.Scope == "AllUsers" && row.Status != "Unreadable" && !File.Exists(row.Shortcut)).Select(row => row.Shortcut));
        }
        static bool OwnGo(IconChange change) { return change.Rows.Any(row => !row.Shared && row.Stays == null); }
        void KeepsOwnIcon(IEnumerable<string> shortcuts)
        {
            ResultItem[] rows = shortcuts.Select(path => new ResultItem { Shortcut = path, Status = "Restored" }).ToArray();
            if (rows.Length > 0) RememberRestoredShortcuts(rows, true);
        }
        // The shared shortcuts of everything that was changed. What there is to do is looked up again, for the elevated worker compares it. A
        // no leaves them as they are. Returns what there is to say then, or null.
        async Task<string> ChangeSharedIcons()
        {
            IconChange[] changes = iconsDone.Where(one => !one.Told && !one.SharedDone && one.Rows.Any(row => row.Shared && row.Stays == null)).ToArray();
            if (changes.Length == 0) return null;
            iconsNow = changes; ShowWork();
            // Whoever chooses icons one after the other is asked once, after the last of them. Not in the moment after one was chosen, and not
            // while a menu or the dialog for the next one is open.
            while (iconsWait.Count == 0 && Visible && !finishingIcons && !leaving && !IsDisposed && !Disposing && (!NothingHeld || DateTime.UtcNow - chosenAt < BackgroundTime(askAfter))) await Task.Delay(50);
            if (iconsWait.Count > 0 || IsDisposed || Disposing) { iconsNow = new IconChange[0]; return null; }
            foreach (IconChange one in changes) one.SharedDone = true;
            try {
                IconChange[] icons = changes.Where(one => one.Picture != null).ToArray(), own = changes.Except(icons).ToArray();
                WorkerRequest request = new WorkerRequest { Action = "Restore", Scope = "AllUsers", Applications = AppsOf(own) };
                PlanItem[] plan = new PlanItem[0]; ResultItem[] back = new ResultItem[0]; WorkerReply preview = null;
                ThemeEntry pack = savedPack;
                if (own.Length > 0) {
                    preview = await worker.Run(new WorkerRequest { Action = "RestorePreview", Scope = "Both", Applications = AppsOf(own) }, false);
                    back = preview.Results.Where(row => row.Scope == "AllUsers" && row.Status != "Unreadable").ToArray();
                    request.ExpectedStateHash = preview.SharedStateHash;
                }
                if (icons.Length > 0) {
                    request.Action = "Apply"; request.Applications = AppsOf(icons); request.Theme = pack.Id; request.PackFolder = await Task.Run(() => PackFolder(pack));
                    if (own.Length > 0) request.RestoreApplications = AppsOf(own);
                    plan = (await worker.Run(new WorkerRequest { Action = "Preview", Theme = pack.Id, Scope = "Both", Applications = request.Applications, PackFolder = request.PackFolder }, false)).Plan.Where(item => item.Scope == "AllUsers").ToArray();
                    request.ExpectedPlan = plan;
                }
                WorkerReply reply = await RunShared(request, () => PlannedResults(plan).Concat(RestoredResults(back, own.SelectMany(one => one.Rows))).ToArray());
                IconsWritten("AllUsers", reply, changes); SharedScopeChanged();
                if (icons.Length > 0) RememberAppliedIcons(pack, AppsOf(icons.Where(one => one.Changed)));
                string[] note = AppsOf(own.Where(one => !OwnGo(one) && preview.Results.Any(row => row.Scope != "AllUsers" && row.Application == one.App)));
                // The shared ones are changed by now, whatever becomes of this.
                try { if (note.Length > 0) IconsWritten("CurrentUser", await worker.Run(new WorkerRequest { Action = "Restore", Scope = "CurrentUser", Applications = note, ExpectedStateHash = preview.StateHash }, false), own); }
                catch (Exception error) { Trace.WriteLine("BetterIcon icon changes: " + error.Message); }
                return null;
            }
            catch (Exception error) { return NoteShared(changes.SelectMany(one => one.Rows).ToArray(), error); }
            finally { iconsNow = new IconChange[0]; }
        }
        // What a fixture's shared half of a Restore answers (RunShared).
        static ResultItem[] RestoredResults(ResultItem[] rows, IEnumerable<ShortcutChange> changes)
        {
            return rows.Select(row => new ResultItem { Shortcut = row.Shortcut, Status = changes.Any(one => one.Stays == null && one.Path == row.Shortcut) ? "Restored" : "Failed", Message = row.Message, Scope = "AllUsers" }).ToArray();
        }
        // A half was written. What BetterIcon knows of these shortcuts follows, and each change learns what became of its own.
        void IconsWritten(string half, WorkerReply reply, IconChange[] changes)
        {
            ResultItem[] rows = reply.Results; iconsWritten = true;
            ForgetReapplyItems(half, rows, "Applied", "Unchanged", "Restored"); RememberOwnWrites(rows, false);
            foreach (bool restored in changes.Select(one => one.Picture == null).Distinct()) RememberRestoredShortcuts(rows, restored);
            NoteResults(changes.SelectMany(one => one.Rows), rows);
        }

        // The worker that puts the next icons on their shortcuts gets ready while an image is chosen: with the pack as it is, since the icon
        // is not in it yet. There is one at a time, and whichever change comes next takes it.
        ReadyWorker iconWorker;
        bool choosingIcon;
        ReadyWorker ReadyFor(string application)
        {
            ThemeEntry pack = AppliedPack();
            return new ReadyWorker(worker, new WorkerRequest { Action = "Apply", Scope = "CurrentUser", Application = application, Theme = pack == null ? null : pack.Id, PackFolder = pack == null ? null : PackFolder(pack) });
        }
        Task<WorkerReply> WriteIcons(WorkerRequest request)
        {
            ReadyWorker ready = iconWorker; iconWorker = null;
            return ready == null ? worker.Run(request, false) : ready.Go(request);
        }
        void LetIconWorkerGo()
        {
            if (iconWorker == null || choosingIcon || changingIcons) return;
            iconWorker.Dispose(); iconWorker = null;
        }

        // What came of the changes since the last time, in one line. For one app it has the words of an Apply or a Restore. Several are
        // counted, and each that went wrong is named.
        string IconsLine(List<IconChange> failed, string trouble)
        {
            IconChange[] done = iconsDone.Where(one => !one.Told).ToArray(), icons = done.Where(one => one.Picture != null).ToArray(), own = done.Except(icons).ToArray();
            IconChange[] applied = icons.Where(one => one.Changed).ToArray(), restored = own.Where(one => one.Changed).ToArray();
            var said = new List<string>();
            int shortcuts = applied.Length == 1 ? applied[0].Rows.Count(row => row.Stays == null) : 0;
            if (applied.Length > 0) said.Add(applied.Length > 1 ? String.Format(WorkTexts.AppliedApps, applied.Length) : String.Format(shortcuts == 1 ? BeyondTexts.AppliedOne : BeyondTexts.AppliedMany, applied[0].Name, shortcuts));
            said.AddRange(icons.Except(applied).Select(one => String.Format(BeyondTexts.NoShortcuts, one.Name, one.Pack)));
            if (restored.Length > 0) said.Add(restored.Length > 1 ? String.Format(ChangeTexts.RestoredMany, restored.Length) : String.Format(ChangeTexts.RestoredOne, restored[0].Rows.First(row => row.Stays == null).Name));
            said.AddRange(own.Where(one => one.Rows.Length == 0).Select(one => String.Format(ChangeTexts.OwnAlready, one.Name)));
            int stay = own.Count(one => !one.Changed && one.Rows.Any(row => row.Left));
            if (said.Count == 0 && failed.Count == 0) said.Add(ChangeTexts.Nothing);
            said.Add(trouble ?? UnreadText(done.SelectMany(one => one.Rows).ToArray()) ?? (stay == 1 ? ChangeTexts.LeftOne : stay > 1 ? String.Format(ChangeTexts.LeftMany, stay) : LeftShortcuts(applied.Concat(restored).SelectMany(one => one.Rows).Count(row => row.Left))));
            said.AddRange(failed.Select(one => one.Trouble));
            string line = String.Join(" ", said.Where(text => !String.IsNullOrEmpty(text)));
            return (line.Length == 0 ? ChangeTexts.Nothing : line) + String.Concat(done.Select(one => one.Besides));
        }

        // ---- What comes after the queue ------------------------------------------------------------------------------------------------
        // Nothing the user is in the middle of: no dialog, no open list or menu, no mouse button held.
        bool NothingHeld { get { return Enabled && (!IsHandleCreated || IsWindowEnabled(Handle)) && !OwnedForms.Any(form => form.Visible) && !PackListOpen && !AppearanceMenuOpen && !MenuOpen && Control.MouseButtons == MouseButtons.None; } }
        // The lists get the pack with the new icons, and the tiles their icons from there: at a moment when nothing is open or held. Only this
        // waits for that.
        async Task TakeInIcons()
        {
            // Changes that were made on the way are taken in after it.
            do await TakeInOnce(); while ((savedPack != null || iconsWritten) && !IsDisposed && !Disposing);
        }
        async Task TakeInOnce()
        {
            try {
                AppEntry[] fresh; ThemeEntry[] packs; int epoch;
                do {
                    epoch = catalogEpoch; fresh = iconsWritten ? await worker.Apps() : catalog.Apps;
                    // Null as well where they can't be read now: ListedPacks tries once more, and goes on without them.
                    packs = savedPack == null ? null : await Task.Run(() => { try { return library.VisibleThemes(ListableThemes()); } catch (Exception) { return null; } });
                    await Quiet(epoch);
                    if (IsDisposed || Disposing) return;
                } while (epoch != catalogEpoch);
                ThemeEntry pack = savedPack;
                iconsWritten = false; iconsDone.Clear();
                if (fresh != null) { catalog.Apps = fresh; catalogEpoch++; }
                // Manage Icons stays with the pack that it shows. Where that was the one in use, and a copy of it got the icons, the copy is
                // the one in use now.
                string chosen = pack != null && SelectedTheme != null && SelectedTheme.Id == usedChoice && preferences.AppliedTheme == pack.Id ? pack.Id : null;
                // As RenderSelection, one after the other: what the user does comes between.
                foreach (Action step in new Action[] { DescribeLists, () => { if (pack != null) FillPackLists(chosen, null, ListedPacks(packs)); if (savedPack == pack) savedPack = null; }, RenderApps, () => { if (!GridsWait) RenderPack(); }, () => { if (!GridsWait) RenderFilePack(); } }) {
                    step(); await Quiet(null);
                    if (IsDisposed || Disposing) return;
                }
                if (GridsWait) packWaits = filesWait = true;
                renderedThemeId = SelectedTheme == null ? null : SelectedTheme.Id; renderedFileThemeId = SelectedFileTheme == null ? null : SelectedFileTheme.Id;
                SavePreferences(); BuildTrayMenu(); UpdateWebPOffer();
                if (pack != null) { RemoveUnusedArtwork(); PackArtworkChanged(); }
                ShowTaskbarIcons(); KeepCatalogSoon(); DropPictures();
                TraceFixture("Icon changes taken in");
                // Without the apps as they are now they are read by the worker, once this is over.
                if (fresh == null) BeginInvoke(new Action(async delegate { await RefreshCatalog(); }));
            }
            // The next reading of the apps and packs shows them.
            catch (Exception error) { Trace.WriteLine("BetterIcon icon changes: " + error); savedPack = null; iconsWritten = false; iconsDone.Clear(); }
        }
        // A moment when nothing is open or held and no change is under way, or when an operation waits for this one. It always lets go of the
        // window for a moment first. epoch: until it moves.
        async Task Quiet(int? epoch)
        {
            do await Task.Delay(epoch.HasValue ? 50 : 1);
            while (!IsDisposed && !Disposing && (!epoch.HasValue || epoch == catalogEpoch) && (changingIcons || (!finishingIcons && (busy || !NothingHeld))));
        }
        // The copies of the chosen images go once no tile is drawn from one, and those of an exit that didn't wait for the end at the next
        // start (SweepPacks).
        void DropPictures()
        {
            try {
                if (!Directory.Exists(ChosenIcons)) return;
                foreach (string copy in Directory.GetFiles(ChosenIcons)) if (!appSources.Any(source => source.Path == copy)) File.Delete(copy);
                Directory.Delete(ChosenIcons, false);
            }
            // The next change looks again.
            catch (IOException error) { Trace.WriteLine("BetterIcon chosen icons: " + error.Message); }
            catch (UnauthorizedAccessException error) { Trace.WriteLine("BetterIcon chosen icons: " + error.Message); }
        }
        // Whatever else changes icons, packs or their settings comes after the icon changes that wait, and asks here before it reads any of
        // that. It holds the window then, and goes on once they are done and in the lists. False where it is not to go on.
        async Task<bool> IconsDone()
        {
            if (busy || IsDisposed || Disposing) return false;
            if (!IconsUnderWay) return true;
            KeyValuePair<string, int> said = status.Said;
            finishingIcons = true; SetBusy(true, WorkTexts.Finishing);
            await IconsOver();
            finishingIcons = false;
            if (IsDisposed || Disposing) return false;
            // What came of the changes is on the line by now, or was already where only the lists had to take them in.
            if (status.Text == WorkTexts.Finishing) status.Said = said;
            SetBusy(false, null);
            return true;
        }
        // Exit BetterIcon, while icon changes wait: the window goes at once, and BetterIcon ends after them. The lists that take them in have ten
        // seconds. Whoever opens it meanwhile keeps it.
        int leavingWait = 10000;
        bool leaving;
        async Task LeaveAfterIcons()
        {
            if (leaving) return;
            leaving = true; Hide(); tray.Visible = false;
            await Task.WhenAny(IconsOver(), Task.Delay(leavingWait));
            // A worker that has begun writes in any case, and BetterIcon has to note that.
            await Task.WhenAny(iconWork);
            if (!leaving || IsDisposed || Disposing) return;
            exiting = true; Close();
        }
        async Task IconsOver()
        {
            while (IconsUnderWay && !IsDisposed && !Disposing) {
                try { await Task.WhenAll(iconWork, iconsTaken); }
                // Whoever waits goes on all the same, or the window would be held for good.
                catch (Exception error) { Trace.WriteLine("BetterIcon icon changes: " + error); }
            }
        }
        void StayOpen() { if (leaving) { leaving = false; tray.Visible = true; } }
    }
}
