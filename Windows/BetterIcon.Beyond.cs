// Icons beyond ArtCraft's apps. BetterIcon changes nothing of another program's unless the user turns this on in Settings
// and adds the app there: any shortcut of the Desktop or the Start menu, a program file, for which BetterIcon makes a
// Start menu shortcut when none starts it, or a Store app, for which it keeps a shortcut in its own folder
// (ShortcutPlaces.StoreApps). An added app is one more app everywhere else: it
// has a tile in the Launcher, a row in the pack editor and art in packs, under the key ArtCraftApps.CustomKey gives its
// name. A shortcut is the app's when it has the letters of its name and starts one of the programs the user added
// (AddedApp, ProgramIdentity): Notepad++ and Notepad have the same letters and are two apps.
// Removing it from BetterIcon gives its shortcuts their own icon back and uninstalls nothing.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BetterIcon.Windows;
using Microsoft.Win32;

namespace BetterIcon.Tray
{
    public static class BeyondTexts
    {
        public const string Setting = "Customize icons beyond ArtCraft?";
        public const string SettingHint = "Apps you add, and the expanded icon packs.";
        public const string SettingTip = "Let BetterIcon also change the icons of other apps that you add, and list the expanded icon packs, which have icons for many of them. An expanded pack downloads when you choose it: do that once while online to use it offline.";
        // Why no app can be added.
        public const string SettingOff = "BetterIcon changes only ArtCraft apps. Turn on Customize icons beyond ArtCraft? in Settings to add others.";
        public const string Section = "Beyond ArtCraft";
        public const string Apps = "Apps you added", AppsNone = "None yet.", AppsOne = "1 app.", AppsMany = "{0} apps.", Show = "Show", ShowTip = "Show the apps you added, to remove one.";
        public const string AddButton = "Add app...", AddTip = "Choose an app for BetterIcon to give an icon to. It gets a tile in the Launcher.";
        public const string RemoveNote = "BetterIcon leaves an app you remove alone again. Nothing is uninstalled.";
        public const string RemoveButton = "Remove...", RemoveTip = "Give the chosen app its own icon back and take it off BetterIcon's lists.";
        public const string RemoveItem = "Remove from BetterIcon...";
        public const string RemoveItemTip = "BetterIcon stops changing this app's icon. The app itself stays installed.";
        public const string RemoveTitle = "Remove from BetterIcon";
        public const string RemoveQuestion = "Remove {0} from BetterIcon?\r\n\r\nThis does not uninstall {0}. BetterIcon only stops changing its icons: its shortcuts and the files it opens get their own icons back, and it leaves BetterIcon's lists.";
        public const string Removing = "Giving {0} its own icon back...", RemoveRefused = "Without permission, {0} stays in BetterIcon.";
        public const string Removed = "Removed {0} from BetterIcon. The app itself is still installed.";
        public const string TurnedOn = "BetterIcon can now change the icons of other apps. Add one under Beyond ArtCraft.";
        public const string TurnedOnWith = "Your added apps are back in BetterIcon. Apply your pack again to give them its icons.";
        public const string TurnedOff = "BetterIcon changes only ArtCraft apps again.";
        public const string OffTitle = "Icons beyond ArtCraft";
        public const string OffQuestion = "Turn off icons beyond ArtCraft?\r\n\r\nBetterIcon gives {0}, and the files they open, their own icons back. Nothing is uninstalled, and BetterIcon remembers them for when you turn this on again.";
        public const string OffQuestionOne = "Turn off icons beyond ArtCraft?\r\n\r\nBetterIcon gives {0}, and the files it opens, their own icons back. Nothing is uninstalled, and BetterIcon remembers it for when you turn this on again.";
        // More than three apps have no names in it.
        public const string OffApps = "your {0} added apps";
        public const string TurningOff = "Giving your added apps their own icons back...", OffRefused = "Without permission, your added apps stay in BetterIcon.";
        public const string Added = "Added {0}. Right-click its tile in the Launcher to choose an icon for it.";
        public const string AddTitle = "Add an app";
        public const string Pick = "Choose the app to add. These are the apps on your Desktop and in the Start menu, Microsoft Store apps too, that BetterIcon does not change yet. For another program, choose Browse and pick its program file.";
        public const string Search = "Search", SearchTip = "Type part of the app's name.", List = "Apps to add", Browse = "Browse...", AddAccept = "Add";
        public const string Reading = "Looking for apps...";
        public const string NoMatch = "No app matches \u201C{0}\u201D. For another program, choose Browse and pick its program file.";
        public const string NothingToAdd = "There is no other app on your Desktop or in the Start menu. For another program, choose Browse and pick its program file.";
        // Why a shortcut in the list can't be added.
        public const string RowGone = "Its program is no longer there: {0}", RowNotInstalled = "Its program is not installed now", RowDocument = "Opens a document: {0}", RowFolder = "Opens a folder: {0}";
        public const string RowAway = "Can't be reached now: {0}", RowNoProgram = "Starts no program file", RowUnread = "Windows can't read this shortcut", RowName = "An app's name needs between 1 and 40 letters or digits";
        public const string RowAdded = "Already one of your apps", RowHidden = "Already one of your apps, hidden from the Launcher";
        public const string BrowseTip = "Choose a program file, or a shortcut on the Desktop or in the Start menu. A program that has no shortcut there gets one in the Start menu.";
        public const string AddedMade = "Added {0}, with a shortcut in the Start menu that BetterIcon made for it. Right-click its tile in the Launcher to choose an icon for it.";
        // A Store app: what stands for the place of its program, and what its icon can't change.
        public const string StorePlace = "Microsoft Store app";
        public const string AddedStore = "Added {0}. Right-click its tile in the Launcher to choose an icon for it. In Start and on the taskbar, Windows keeps the app's own icon.";
        public const string StoreGone = "This app is no longer installed, so BetterIcon can't add it.", StoreFile = "\u201C{0}\u201D is part of a Microsoft Store app. Choose that app in the list instead.";
        public const string NotAProgram = "BetterIcon can add a program file (.exe, .com, .bat, .cmd or .msc) or a shortcut. \u201C{0}\u201D is neither.";
        public const string NameTaken = "The Start menu already has another shortcut named \u201C{0}\u201D. Rename or delete it, then add this program again.";
        // The shortcut BetterIcon made for the app, by its path: what Remove does with it, and what became of it ({1}).
        public const string RemoveMade = "\r\n\r\nBetterIcon also deletes the shortcut it made:\r\n{0}", RemoveStays = "\r\n\r\nThe shortcut BetterIcon made stays:\r\n{0}";
        public const string RemovedMade = "Removed {0} from BetterIcon, and the Start menu shortcut BetterIcon made for it. The program itself is still installed.";
        public const string RemovedKept = "Removed {0} from BetterIcon. Its shortcut stays: {1}";
        public const string RemovedStays = "Removed {0} from BetterIcon. The shortcut BetterIcon made for it stays: {1}";
        public const string RemovedChanged = "Removed {0} from BetterIcon. The shortcut BetterIcon made for it has changed since, so it stays: {1}";
        public const string RemovedRefused = "Removed {0} from BetterIcon. Windows didn't let BetterIcon delete the shortcut it made: {1}";
        public const string NoName = "BetterIcon can't add \u201C{0}\u201D. An app's name needs between 1 and 40 letters or digits.";
        public const string AlreadyAdded = "{0} is already one of your apps.", AlreadyHidden = AlreadyAdded + " It is hidden from the Launcher. The eye beside Settings shows it.";
        public const string AlreadyArtCraft = "{0} is one of ArtCraft's apps, which BetterIcon already changes.";
        public const string TooMany = "BetterIcon keeps up to 500 added apps. Remove one first.";
        public const string Elsewhere = "BetterIcon changes shortcuts on the Desktop and in the Start menu. Put a shortcut to this app in one of them, then add it.";
        public const string NoProgram = "This shortcut doesn't start a program file, so BetterIcon can't give it an icon.";
        public const string ProgramGone = "The program this shortcut starts is no longer there, so BetterIcon can't add it.";
        public const string ProgramAway = "The drive or the PC this shortcut leads to doesn't answer, so BetterIcon can't add the app now. Try again in a moment.";
        public const string Applying = "Changing the icon of {0}...";
        public const string AppliedOne = "{0} now has the icon you chose.", AppliedMany = "{0} now has the icon you chose, on {1} shortcuts.";
        public const string NoShortcuts = "The icon is saved in {1}, but no shortcut of {0} could be changed.";
        public const string RestoreItem = "Restore original icon...";
        public const string OfferTitle = "Icons for more of your apps";
        public const string OfferOne = "{0} also has an icon for {1}, which is on this PC.\r\n\r\nAdd {1} to BetterIcon, so that it gets its icon too? It stays added if you cancel the icon changes. You can remove it again in Settings, under Beyond ArtCraft.";
        public const string OfferMany = "{0} also has icons for these apps on this PC.\r\n\r\nAdd them to BetterIcon, so that they get their icons too? They stay added if you cancel the icon changes. You can remove any of them again in Settings, under Beyond ArtCraft.";
        public const string OfferFilesOne = "{0} also has artwork for the files of {1}, which is on this PC.\r\n\r\nAdd {1} to BetterIcon, so that its files get their icons too? It stays added if you cancel the icon changes. You can remove it again in Settings, under Beyond ArtCraft.";
        public const string OfferFilesMany = "{0} also has artwork for the files of these apps on this PC.\r\n\r\nAdd them to BetterIcon, so that their files get their icons too? They stay added if you cancel the icon changes. You can remove any of them again in Settings, under Beyond ArtCraft.";
        // With few places left of the 500.
        public const string OfferRoom = "\r\n\r\nBetterIcon keeps up to 500 added apps, so there is room for {0} of these {1}.";
        public const string OfferYesOne = "Add it", OfferAddOne = "Add 1 app", OfferAddMany = "Add {0} apps", OfferNo = "Not now";
        public const string OfferAdded = "Added {0}.", OfferAddedMany = "Added {0} apps.";
        public const string RemoveYes = "Remove", RemoveKeep = "Remove, keep shortcut", OffYes = "Turn off", Cancel = "Cancel", Close = "OK";
        // Shortcuts of other programs that had an added app's icon, because their names have the same letters, or are the same
        // as that of a folder or a document.
        public const string StrayBack = "{0} has its own icon back. BetterIcon had taken it for {1}.", StraysBack = "{0} have their own icons back. BetterIcon had taken them for {1}.";
        public const string StrayTwin = "Another shortcut named {0} has its own icon back. It opens something else.", StrayTwins = "{1} other shortcuts named {0} have their own icons back. They open something else.";
        // One name, several programs.
        public const string WhichTitle = "Which {0} should BetterIcon change?";
        public const string WhichQuestion = "This PC has more than one program of that name. BetterIcon changes the ones you check. It leaves the others alone and gives them their own icons back.";
        // Where the app has shared shortcuts.
        public const string WhichNotShared = " Shared shortcuts keep BetterIcon's icon until you restore or remove {0}.";
        public const string WhichYes = "Choose icon...", WhichBack = " The one you left out has its own icon back.", WhichBackMany = " The ones you left out have their own icons back.", WhichShared = " Shared shortcuts to what you left out keep the icon until you restore or remove {0}.";
    }

    // The network shares and network drives that programs are on. When a PC doesn't answer, Windows can take more than ten minutes to say
    // so. So each place is asked for on a thread of its own, once at a time, and nobody waits for it longer than a moment.
    public static class NetworkPlaces
    {
        sealed class Question { public Task<bool> Answer; public readonly Stopwatch Since = Stopwatch.StartNew(); }
        static readonly Dictionary<string, Question> questions = new Dictionary<string, Question>(StringComparer.OrdinalIgnoreCase);
        // Counted from the question, so all those that are asked for together take no longer than one.
        public static TimeSpan Patience = TimeSpan.FromSeconds(3);
        // The place a file is on, or null for one on this PC, and whether that is there. The checks have their own.
        public static Func<string, string> Of = OnNetwork;
        public static Func<string, bool> IsThere = Directory.Exists;
        static string OnNetwork(string file)
        {
            string root = Path.GetPathRoot(file) ?? "";
            if (root.StartsWith(@"\\", StringComparison.Ordinal)) return root;
            try { return root.Length > 0 && new DriveInfo(root).DriveType == DriveType.Network ? root : null; }
            catch (ArgumentException) { return null; }
        }
        // Asks for the place a file is on, without waiting. A yes holds for half a minute, and a no for a moment only: the user may just
        // have connected it.
        public static void Ask(string file) { About(file); }
        static Question About(string file)
        {
            string place = Of(file);
            if (place == null) return null;
            lock (questions) {
                Question one;
                if (!questions.TryGetValue(place, out one) || one.Answer.IsCompleted && one.Since.Elapsed > TimeSpan.FromSeconds(one.Answer.Result ? 30 : 5))
                    questions[place] = one = new Question { Answer = Task.Factory.StartNew(() => IsThere(place), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default) };
                return one;
            }
        }
        // Whether the place a file is on can be reached: not when it hasn't answered by now.
        public static bool Answers(string file)
        {
            Question one = About(file);
            if (one == null) return true;
            TimeSpan left = Patience - one.Since.Elapsed;
            return (one.Answer.IsCompleted || left > TimeSpan.Zero && one.Answer.Wait(left)) && one.Answer.Result;
        }
    }

    // A shortcut on the Desktop or in the Start menu, and the program it starts. Or a Store app, which has none (Link null).
    public sealed class ProgramShortcut
    {
        public string Link, Name, Target = "", Arguments = "";
        // The letters of its name (ArtCraftApps.CustomKey). Null for a name that can be no app's.
        public string Letters;
        // The program file or the Store app, and which program it is (ProgramIdentity). Null for a shortcut that starts neither.
        public string Exe, Program;
        // Whether that file is there, or may be on a drive that isn't there now, and whether the shortcut starts it at sign-in.
        public bool Works, Away, AtSignIn;
        // Whether Windows can't read the shortcut, and whether it is one of Windows Installer's or to a Store app that isn't installed.
        public bool Unread, Gone;
        static readonly string[] Types = { ".exe", ".com", ".bat", ".cmd", ".msc" };
        // Whether a file is a program, and no document that one opens.
        public static bool IsProgram(string file) { return Types.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase); }
        public bool IsStore { get { return StoreApp.Of(Exe) != null; } }
        public bool StartsProgram { get { return Works && (IsStore || IsProgram(Exe)); } }
        // Whether the drive or the share a file is on can't be reached: nothing says that the file is gone.
        public static bool IsAway(string file) { return StoreApp.Of(file) == null && !(NetworkPlaces.Answers(file) && Directory.Exists(Path.GetPathRoot(file))); }
        public static ProgramShortcut OfStore(string id, string name)
        {
            string target = StoreApp.Target(id);
            return new ProgramShortcut { Name = name, Letters = ArtCraftApps.CustomKey(name), Target = target, Exe = target, Program = ProgramIdentity.Of(target, ""), Works = true };
        }
        public static ProgramShortcut Read(string link) { ProgramShortcut found = Load(link); found.Look(); return found; }
        // Whether its program is there.
        void Look()
        {
            if (Exe == null || IsStore) return;
            bool there = NetworkPlaces.Answers(Exe); Works = there && File.Exists(Exe); Away = !there || !Works && IsAway(Exe);
        }
        // What it says, without a look for its program.
        static ProgramShortcut Load(string link)
        {
            ProgramShortcut found = new ProgramShortcut { Link = link, Name = Path.GetFileNameWithoutExtension(link) };
            found.Letters = ArtCraftApps.CustomKey(found.Name);
            try {
                LinkInfo info = ShellLink.Read(link);
                found.Target = ProgramIdentity.Target(info); found.Arguments = info.Arguments ?? ""; found.Program = ProgramIdentity.Of(info);
                if (found.Program == null) { found.Gone = info.Advertised; return found; }
                string store = StoreApp.Of(found.Target, found.Arguments);
                if (store != null) { found.Exe = StoreApp.Target(store); found.Works = StoreApp.IsThere(found.Exe); found.Gone = !found.Works; return found; }
                found.Exe = Path.GetFullPath(Environment.ExpandEnvironmentVariables(found.Target.Trim().Trim('"')));
                // A folder or a document on another PC is no app, there or not: that PC is not asked.
                if (!IsProgram(found.Exe) && NetworkPlaces.Of(found.Exe) != null) { found.Exe = found.Program = null; return found; }
                NetworkPlaces.Ask(found.Exe);
            }
            catch (Exception error) {
                // Any program may have written it, and it may be damaged.
                if (!(error is IOException) && !(error is UnauthorizedAccessException) && !(error is System.Runtime.InteropServices.ExternalException) && !(error is ArgumentException) &&
                    !(error is NotSupportedException) && !(error is InvalidOperationException) && !(error is ArithmeticException)) throw;
                found.Unread = true;
            }
            return found;
        }
        // The shortcuts below these folders whose names are wanted. Each takes some milliseconds to read, so this is done away
        // from the window.
        public static List<ProgramShortcut> Find(string[] roots, string[] signIn, Func<string, bool> wanted) { return Among(Files(roots), signIn, wanted); }
        public static string[] Files(string[] roots) { return roots.SelectMany(LauncherForm.ShortcutsBelow).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(); }
        public static List<ProgramShortcut> Among(string[] files, string[] signIn, Func<string, bool> wanted)
        {
            string[] startup = signIn.Select(folder => folder.TrimEnd('\\') + "\\").ToArray();
            List<ProgramShortcut> found = new List<ProgramShortcut>();
            foreach (string file in files) {
                if (!wanted(Path.GetFileNameWithoutExtension(file))) continue;
                ProgramShortcut link = Load(file);
                link.AtSignIn = startup.Any(folder => file.StartsWith(folder, StringComparison.OrdinalIgnoreCase));
                found.Add(link);
            }
            // Every network place has been asked for by now, so those that don't answer cost one moment together.
            foreach (ProgramShortcut link in found) link.Look();
            return found;
        }
    }

    // What is known of the added apps beside their names (Preferences.AddedApps). A record stays as it is: what changes is a
    // copy that takes its place, so one can be read away from the window.
    public static class AddedRecords
    {
        public static string[] Identities(AddedProgram[] programs)
        {
            return (programs ?? new AddedProgram[0]).Where(program => program != null).Select(program => ProgramIdentity.Of(program.Target, program.Arguments)).Where(program => program != null).Distinct().ToArray();
        }
        // The programs these shortcuts start, in each spelling once: a worker with another account's rights may read a spelling
        // otherwise. Options are kept only where they say what runs.
        public static AddedProgram[] Programs(IEnumerable<ProgramShortcut> links)
        {
            Func<ProgramShortcut, string> options = link => ProgramIdentity.Of(link.Target, "") == link.Program ? "" : link.Arguments;
            return links.Where(link => link.Program != null).GroupBy(link => link.Target.ToUpperInvariant() + "\0" + options(link))
                .Select(same => new AddedProgram { Target = same.First().Target, Arguments = options(same.First()), Shortcuts = same.Select(link => link.Link).Where(link => link != null).ToArray() }).ToArray();
        }
        // Whether a shortcut of this name that starts this program is the app's.
        public static bool Owns(AddedApp app, string name, string program)
        {
            string letters = ArtCraftApps.CustomKey(name);
            if (letters == null || letters != ArtCraftApps.CustomKey(app.Name)) return false;
            return app.Programs == null ? String.Equals(name, app.Name, StringComparison.OrdinalIgnoreCase) : program != null && Identities(app.Programs).Contains(program);
        }
        // One record for each name, in the order of the names, each with a key of its own.
        public static void Fit(Preferences preferences)
        {
            string[] names = (preferences.CustomApps ?? new string[0]).Where(name => name != null).ToArray(), made = preferences.MadeShortcuts ?? new string[0];
            List<AddedApp> left = (preferences.AddedApps ?? new AddedApp[0]).Where(app => app != null).ToList();
            HashSet<string> taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddedApp[] records = names.Select(name => {
                AddedApp mine = left.FirstOrDefault(app => app.Name == name);
                if (mine == null) return new AddedApp { Name = name };
                left.Remove(mine);
                if (ArtCraftApps.CustomKey(name) == null ? mine.Key == null : KnownApps.IsKey(mine.Key) && taken.Add(mine.Key)) return mine;
                mine = mine.Copy(); mine.Key = null;
                return mine;
            }).ToArray();
            foreach (AddedApp app in records) if (app.Key == null && (app.Key = ArtCraftApps.FreeKey(app.Name, taken)) != null) taken.Add(app.Key);
            // 1.40 and 1.41 kept the shortcuts they made by their paths. Each has exactly its app's name.
            foreach (string path in made.Where(path => path != null)) {
                int at = Array.FindIndex(records, app => app.Made == null && path.EndsWith("\\" + app.Name + ".lnk", StringComparison.OrdinalIgnoreCase));
                if (at < 0) continue;
                records[at] = records[at].Copy(); records[at].Made = new MadeShortcut { Path = path };
            }
            if (made.Length > 0) preferences.MadeShortcuts = new string[0];
            if (preferences.AddedApps == null || !records.SequenceEqual(preferences.AddedApps)) preferences.AddedApps = records;
        }

        public sealed class Settled
        {
            public AddedApp[] Apps;
            // The shortcuts that start a program an app has moved to.
            public string[] Moved;
        }
        // The records as this PC's shortcuts bear them out, or null when they are right as they are. An app known by its name
        // alone is the programs of the shortcuts with exactly that name, or else the one with its letters. One whose program no shortcut starts any more has
        // moved when one shortcut starts another file of the same name, as after an update that uses a new folder. A shortcut
        // to a drive that isn't there now still starts its program.
        public static Settled Settle(AddedApp[] records, string[] roots, string[] signIn)
        {
            string[] keys = records.Select(app => ArtCraftApps.CustomKey(app.Name)).ToArray();
            HashSet<string> letters = new HashSet<string>(keys.Where(key => key != null));
            if (letters.Count == 0) return null;
            ILookup<string, ProgramShortcut> found = ProgramShortcut.Find(roots, signIn, name => letters.Contains(ArtCraftApps.CustomKey(name) ?? "")).Where(link => link.Works || link.Away).ToLookup(link => link.Letters);
            AddedApp[] next = records.ToArray();
            List<string> moved = new List<string>();
            for (int i = 0; i < next.Length; i++) {
                AddedApp app = next[i];
                string key = keys[i];
                if (key == null) continue;
                ProgramShortcut[] links = found[key].ToArray();
                // One that starts its app at sign-in says nothing beside another.
                if (links.Any(link => !link.AtSignIn)) links = links.Where(link => !link.AtSignIn).ToArray();
                // Another app of these letters is what its own record says.
                string[] taken = next.Where((other, at) => at != i && keys[at] == key).SelectMany(other => Identities(other.Programs)).ToArray();
                links = links.Where(link => !taken.Contains(link.Program)).ToArray();
                if (links.Length > 0) next[i] = (app.Programs == null ? Learn(app, links) : Follow(app, links, moved)) ?? app;
            }
            return next.SequenceEqual(records) ? null : new Settled { Apps = next, Moved = moved.ToArray() };
        }
        static AddedApp Learn(AddedApp app, ProgramShortcut[] links)
        {
            ProgramShortcut[] named = links.Where(link => String.Equals(link.Name, app.Name, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (named.Length == 0) {
                // Its shortcut can spell the name otherwise since, as Logi Options for Logi Options+. 1.39 to 1.41 went by the letters:
                // the app is what has them, if that is one program.
                if (links.Any(link => link.Program == null) || links.Select(link => link.Program).Distinct().Count() > 1) return null;
                named = links;
            }
            AddedApp now = app.Copy();
            now.Programs = Programs(named);
            now.Others = Programs(links.Where(link => !named.Any(mine => mine.Program == link.Program)));
            now.Ask = Identities(now.Programs).Length > 1; now.Strays = true;
            return now;
        }
        static AddedApp Follow(AddedApp app, ProgramShortcut[] links, List<string> moved)
        {
            string[] known = Identities(app.Programs), others = Identities(app.Others);
            // What the user left out goes by its shortcuts as well, whatever file an update makes them start.
            string[] left = (app.Others ?? new AddedProgram[0]).Where(program => program != null).SelectMany(program => program.Shortcuts ?? new string[0]).ToArray();
            List<AddedProgram> programs = app.Programs.Where(program => program != null).ToList();
            bool changed = false;
            foreach (string gone in Identities(app.Programs).Where(program => !links.Any(link => link.Program == program))) {
                string file = ProgramIdentity.FileOf(gone);
                // Up to 1.44 the picture on a shortcut of Windows Installer's passed for its program (ShellLink.InstallerTarget): one in the
                // folders where Windows Installer keeps them, or the icon it had from BetterIcon. The program itself passed for another's then.
                bool picture = StoreApp.Of(file) == null && (!ProgramShortcut.IsProgram(file) || new LinkFacts { IconPath = file }.ShowsInstallerIcon);
                // Where the options say what runs, the file is the same for many apps. The name has to be too.
                bool named = picture || ProgramIdentity.IsHost(file) || gone.Length > file.Length + 1;
                ProgramShortcut[] now = links.Where(link => link.Works && !known.Contains(link.Program) && (picture || !others.Contains(link.Program)) && !left.Contains(link.Link, StringComparer.OrdinalIgnoreCase) &&
                    (picture && link.StartsProgram || Path.GetFileName(ProgramIdentity.FileOf(link.Program)) == Path.GetFileName(file)) && (!named || String.Equals(link.Name, app.Name, StringComparison.OrdinalIgnoreCase))).ToArray();
                if (now.Select(link => link.Program).Distinct().Count() != 1) continue;
                programs.RemoveAll(program => ProgramIdentity.Of(program.Target, program.Arguments) == gone);
                programs.AddRange(Programs(now)); known = known.Concat(new[] { now[0].Program }).ToArray();
                moved.AddRange(now.Select(link => link.Link)); changed = true;
            }
            if (!changed) return null;
            AddedApp next = app.Copy(); next.Programs = programs.ToArray();
            return next;
        }
    }

    // A row of the shortcuts an app can be added from. Detail: where its program is, when another app has its name, or why it
    // can't be added. Added: it is one of the user's apps already, which only a search shows.
    public sealed class AddAppRow
    {
        public string Name, Shortcut, Detail;
        public bool Addable, Added;
        public override string ToString() { return Detail == null ? Name : Name + ", " + Detail; }
    }

    // The shortcuts an app can be added from, to choose one of: a list to search, or a file of the user's own choosing. The
    // list comes a moment later, once the shortcuts have been read.
    public sealed class AddAppDialog : Form
    {
        public string SelectedShortcut { get; private set; }
        readonly TextBox search = new TextBox();
        readonly ListBox list = new ListBox();
        readonly Label empty = new Label();
        readonly Button add = new Button();
        AddAppRow[] all;
        public AddAppDialog(Task<AddAppRow[]> reading)
        {
            Text = BeyondTexts.AddTitle; Name = "AddAppDialog"; Font = new Font("Segoe UI", 10F);
            StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = false; ShowInTaskbar = false; ClientSize = new Size(520, 540);
            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(20) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Label intro = new Label { Text = BeyondTexts.Pick, AutoSize = true, MaximumSize = new Size(480, 0), UseMnemonic = false, Margin = new Padding(0, 0, 0, 12) };
            search.Name = "AddAppSearch"; search.Dock = DockStyle.Top; search.Margin = new Padding(0, 0, 0, 8); search.AccessibleName = BeyondTexts.Search;
            list.Name = "AddAppList"; list.Dock = DockStyle.Fill; list.IntegralHeight = false; list.AccessibleName = BeyondTexts.List;
            list.DrawMode = DrawMode.OwnerDrawVariable; list.MeasureItem += MeasureRow; list.DrawItem += DrawRow;
            empty.Name = "AddAppEmpty"; empty.AutoSize = true; empty.MaximumSize = new Size(480, 0); empty.UseMnemonic = false; empty.Tag = "SecondaryText";
            Panel rows = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 14) };
            rows.Controls.Add(list); rows.Controls.Add(empty);
            TableLayoutPanel buttons = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Button browse = new Button { Text = BeyondTexts.Browse, Name = "AddAppBrowse", AutoSize = true, MinimumSize = new Size(110, 34), Margin = Padding.Empty, UseMnemonic = false };
            FlowLayoutPanel right = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Margin = Padding.Empty, WrapContents = false };
            Button cancel = new Button { Text = "Cancel", Name = "AddAppCancel", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(100, 34), Margin = Padding.Empty };
            add.Text = BeyondTexts.AddAccept; add.Name = "AddAppAccept"; add.AutoSize = true; add.MinimumSize = new Size(100, 34); add.Margin = new Padding(0, 0, 10, 0); add.Tag = "PrimaryAction";
            right.Controls.Add(cancel); right.Controls.Add(add);
            buttons.Controls.Add(browse, 0, 0); buttons.Controls.Add(right, 2, 0);
            layout.Controls.Add(intro, 0, 0); layout.Controls.Add(search, 0, 1); layout.Controls.Add(rows, 0, 2); layout.Controls.Add(buttons, 0, 3);
            Controls.Add(layout);
            ToolTip tips = new ToolTip(); Disposed += delegate { tips.Dispose(); };
            tips.SetToolTip(browse, BeyondTexts.BrowseTip); tips.SetToolTip(search, BeyondTexts.SearchTip);
            // A path or a reason that is cut off is whole in the tooltip.
            list.MouseMove += delegate(object sender, MouseEventArgs e) {
                int at = list.IndexFromPoint(e.Location);
                string detail = at < 0 || at >= list.Items.Count ? "" : ((AddAppRow)list.Items[at]).Detail ?? "";
                if (tips.GetToolTip(list) != detail) tips.SetToolTip(list, detail);
            };
            AcceptButton = add; CancelButton = cancel;
            search.TextChanged += delegate { Fill(); };
            // The arrow keys move through the list while the search box has the keyboard.
            search.KeyDown += (sender, e) => {
                if (e.KeyCode != Keys.Down && e.KeyCode != Keys.Up || list.Items.Count == 0) return;
                int next = Math.Max(0, Math.Min(list.Items.Count - 1, list.SelectedIndex + (e.KeyCode == Keys.Down ? 1 : -1)));
                list.SelectedIndex = next; e.Handled = true;
            };
            list.SelectedIndexChanged += delegate { add.Enabled = Chosen != null; };
            list.DoubleClick += delegate { Accept(); };
            add.Click += delegate { Accept(); };
            browse.Click += delegate {
                using (OpenFileDialog picker = new OpenFileDialog { Title = BeyondTexts.AddTitle, CheckFileExists = true, DereferenceLinks = false, RestoreDirectory = true,
                    Filter = "Programs and shortcuts|*.exe;*.com;*.bat;*.cmd;*.msc;*.lnk|Programs|*.exe;*.com;*.bat;*.cmd;*.msc|Shortcuts (*.lnk)|*.lnk",
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Programs) }) {
                    if (picker.ShowDialog(this) != DialogResult.OK) return;
                    SelectedShortcut = picker.FileName; DialogResult = DialogResult.OK;
                }
            };
            Fill();
            Shown += async delegate {
                search.Focus();
                string trouble = null;
                try { all = await reading; }
                catch (Exception error) { trouble = error.Message; all = new AddAppRow[0]; }
                if (IsDisposed) return;
                Fill();
                if (trouble != null) empty.Text = trouble;
            };
        }
        // The row that Add adds: none while one is selected that can't be added.
        AddAppRow Chosen { get { AddAppRow row = list.SelectedItem as AddAppRow; return row != null && row.Addable ? row : null; } }
        void Fill()
        {
            string wanted = search.Text.Trim();
            AddAppRow[] rows = (all ?? new AddAppRow[0]).Where(row => wanted.Length == 0 ? !row.Added : row.Name.IndexOf(wanted, StringComparison.CurrentCultureIgnoreCase) >= 0).ToArray();
            list.BeginUpdate();
            list.Items.Clear(); list.Items.AddRange(rows);
            list.EndUpdate();
            empty.Text = all == null ? BeyondTexts.Reading : wanted.Length > 0 ? String.Format(BeyondTexts.NoMatch, wanted) : BeyondTexts.NothingToAdd;
            list.Visible = rows.Length > 0; empty.Visible = rows.Length == 0;
            if (rows.Length > 0 && wanted.Length > 0) list.SelectedIndex = 0;
            add.Enabled = Chosen != null;
        }
        int RowLine { get { return TextRenderer.MeasureText("Ag", list.Font).Height; } }
        void MeasureRow(object sender, MeasureItemEventArgs e)
        {
            if (e.Index >= 0 && e.Index < list.Items.Count) e.ItemHeight = Math.Min(255, RowLine * (((AddAppRow)list.Items[e.Index]).Detail == null ? 1 : 2) + 6);
        }
        // A row that can't be added is gray, and so is the second line of one whose name another has.
        void DrawRow(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= list.Items.Count) return;
            AddAppRow row = (AddAppRow)list.Items[e.Index];
            AppearancePalette p = AppAppearance.PaletteOf(list);
            bool own = p == null || p.HighContrast, selected = (e.State & DrawItemState.Selected) != 0;
            Color back = selected ? (own ? SystemColors.Highlight : p.Selection) : list.BackColor, name = selected ? (own ? SystemColors.HighlightText : p.SelectionText) : list.ForeColor;
            Color gray = selected ? name : own ? SystemColors.GrayText : p.Muted;
            using (Brush brush = new SolidBrush(back)) e.Graphics.FillRectangle(brush, e.Bounds);
            const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            Rectangle line = new Rectangle(e.Bounds.Left + 4, e.Bounds.Top + 3, Math.Max(1, e.Bounds.Width - 8), RowLine);
            TextRenderer.DrawText(e.Graphics, row.Name, list.Font, line, row.Addable ? name : gray, flags | TextFormatFlags.EndEllipsis);
            if (row.Detail != null) TextRenderer.DrawText(e.Graphics, row.Detail, list.Font, new Rectangle(line.Left, line.Bottom, line.Width, line.Height), gray, flags | TextFormatFlags.PathEllipsis);
            if ((e.State & DrawItemState.Focus) != 0 && (e.State & DrawItemState.NoFocusRect) == 0) ControlPaint.DrawFocusRectangle(e.Graphics, e.Bounds, name, back);
        }
        void Accept()
        {
            AddAppRow chosen = Chosen;
            if (chosen == null) return;
            SelectedShortcut = chosen.Shortcut; DialogResult = DialogResult.OK;
        }
    }

    // Programs to choose among, each with a check box and where it is. The button that accepts them follows the checks.
    public sealed class AppChoiceDialog : Form
    {
        // A path that is too long for its line keeps its file's name.
        sealed class PathLabel : Label
        {
            protected override void OnPaint(PaintEventArgs e) { TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PathEllipsis); }
        }
        readonly List<CheckBox> boxes = new List<CheckBox>();
        // Which of them are checked, in the order they were given.
        public bool[] Chosen { get { return boxes.Select(box => box.Checked).ToArray(); } }
        // apps: the name and the place of each. accept: what the button says for so many of them. most: how many can be checked at
        // once. The others wait until one of those is unchecked.
        public AppChoiceDialog(string title, string message, string[][] apps, Func<int, string> accept, string decline, int most = Int32.MaxValue)
        {
            Text = title; Name = "AppChoiceDialog"; Font = new Font("Segoe UI", 10F);
            StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = false; ShowInTaskbar = false;
            const int width = 480;
            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(20) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Label note = new Label { Text = message, Name = "AppChoiceNote", AutoSize = true, MaximumSize = new Size(width, 0), UseMnemonic = false, Margin = new Padding(0, 0, 0, 12) };
            Panel scroll = new Panel { Name = "AppChoiceList", Dock = DockStyle.Fill, AutoScroll = true, Margin = new Padding(0, 0, 0, 14) };
            TableLayoutPanel rows = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = apps.Length * 2, Margin = Padding.Empty };
            rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Button yes = new Button { Name = "AppChoiceAccept", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(110, 34), Margin = new Padding(0, 0, 10, 0), Tag = "PrimaryAction", UseMnemonic = false };
            Button no = new Button { Text = decline, Name = "AppChoiceDecline", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(110, 34), Margin = Padding.Empty, UseMnemonic = false };
            Action count = delegate {
                int chosen = boxes.Count(box => box.Checked); yes.Text = accept(chosen); yes.Enabled = chosen > 0;
                foreach (CheckBox box in boxes) box.Enabled = box.Checked || chosen < most;
            };
            int line = TextRenderer.MeasureText("Ag", Font).Height;
            ToolTip tips = new ToolTip(); Disposed += delegate { tips.Dispose(); };
            foreach (string[] app in apps) {
                CheckBox box = new CheckBox { Text = app[0], Checked = boxes.Count < most, AutoSize = false, Dock = DockStyle.Top, Height = line + 6, UseMnemonic = false, Margin = Padding.Empty, AccessibleDescription = app[1] };
                box.CheckedChanged += delegate { count(); };
                Label place = new PathLabel { Text = app[1], AutoSize = false, Dock = DockStyle.Top, Height = line, Margin = new Padding(20, 0, 0, 8), Tag = "SecondaryText" };
                // The path belongs to the box: a click on it is one on the box.
                place.Click += delegate { if (!box.Enabled) return; box.Checked = !box.Checked; box.Focus(); };
                tips.SetToolTip(place, app[1]); tips.SetToolTip(box, app[1]);
                rows.Controls.Add(box, 0, boxes.Count * 2); rows.Controls.Add(place, 0, boxes.Count * 2 + 1);
                boxes.Add(box);
            }
            scroll.Controls.Add(rows);
            FlowLayoutPanel buttons = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Margin = Padding.Empty };
            buttons.Controls.Add(no); buttons.Controls.Add(yes);
            layout.Controls.Add(note, 0, 0); layout.Controls.Add(scroll, 0, 1); layout.Controls.Add(buttons, 0, 2);
            Controls.Add(layout);
            AcceptButton = yes; CancelButton = no;
            count();
            // As high as its rows, up to a height every screen has.
            int text = TextRenderer.MeasureText(message, Font, new Size(width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            ClientSize = new Size(width + 40, Math.Min(620, text + 12 + apps.Length * (2 * line + 14) + 14 + Math.Max(34, line + 12) + 48));
            Shown += delegate { boxes[0].Focus(); };
        }
    }

    public sealed partial class LauncherForm
    {
        readonly ToggleSwitch beyondSwitch = new ToggleSwitch();
        readonly Button addAppSetting = new Button();
        // How many apps the user added, and Show, which lists them.
        readonly LinkLabel addedAppsLine = new LinkLabel();
        readonly ContextMenuStrip launcherMenu = new ContextMenuStrip();
        readonly ToolStripMenuItem launcherAddApp = new ToolStripMenuItem(BeyondTexts.AddButton) { Name = "LauncherAddApp" };
        readonly ToolStripMenuItem removeFromBetterIcon = new ToolStripMenuItem(BeyondTexts.RemoveItem);
        readonly ToolStripSeparator removeFromBetterIconLine = new ToolStripSeparator();
        // Whether the icon menu was opened on a Launcher tile: an icon chosen there goes onto the shortcuts at once.
        bool iconMenuOnLauncher;
        static readonly Regex NotAnApp = new Regex(@"(^|[^0-9a-z])(uninstall|uninstaller|remove|setup|help|documentation)([^0-9a-z]|\z)", RegexOptions.CultureInvariant);

        // ---- Settings -------------------------------------------------------------------------------------------
        // The switch is the last row of Apps and icon packs. Its own section follows, and is there only while it is on.
        void BuildBeyondSettings(SettingsGroup packs)
        {
            beyondSwitch.Name = "BeyondArtCraftSwitch";
            AddSetting(packs, "BeyondArtCraftSetting", BeyondTexts.Setting, BeyondTexts.SettingHint, BeyondTexts.SettingTip, beyondSwitch);
            beyondSwitch.Click += async delegate { await ToggleBeyond(); };
            SettingsGroup beyond = AppSettingsSection("BeyondArtCraftSettingsSection", BeyondTexts.Section);
            addedAppsLine.Name = "AddedAppsLine"; addedAppsLine.LinkBehavior = LinkBehavior.AlwaysUnderline;
            AddSetting(beyond, "AddedAppsSetting", BeyondTexts.Apps, BeyondTexts.AppsNone, BeyondTexts.AddTip, SettingButton(addAppSetting, "AddAppButton", BeyondTexts.AddButton), null, addedAppsLine);
            // A link's words begin a little further left than a label's. A line with one asks for more height than it draws in: its row is
            // as high as the others with a button.
            addedAppsLine.Margin = new Padding(Font.Height / 9, 0, 0, 0); addedAppsLine.MaximumSize = new Size(0, TextRenderer.MeasureText("X", Font).Height);
            addAppSetting.Click += async delegate { await AddAppFromDialog(); };
            addedAppsLine.LinkClicked += async delegate { await ShowAddedApps(); };
        }
        void UpdateBeyondSettings(bool idle)
        {
            bool on = preferences.BeyondArtCraft;
            string[] added = ArtCraftApps.Custom;
            beyondSwitch.Checked = on; beyondSwitch.Enabled = idle;
            OfferSetting("AddedAppsSetting", on);
            string count = added.Length == 0 ? BeyondTexts.AppsNone : added.Length == 1 ? BeyondTexts.AppsOne : String.Format(BeyondTexts.AppsMany, added.Length);
            DescribeSetting("AddedAppsSetting", null, added.Length == 0 ? count : count + " " + BeyondTexts.Show);
            addedAppsLine.LinkArea = added.Length == 0 ? new LinkArea(0, 0) : new LinkArea(count.Length + 1, BeyondTexts.Show.Length);
            string tip = added.Length == 0 ? "" : BeyondTexts.ShowTip;
            if (addedAppsLine.AccessibleDescription != tip) { addedAppsLine.AccessibleDescription = tip; appearanceTips.SetToolTip(addedAppsLine, tip); }
            addAppSetting.AccessibleDescription = count; addAppSetting.Enabled = idle;
        }
        // The apps the user added, to look through and to remove. The list is there again after each removal, until it is closed
        // or empty.
        async Task ShowAddedApps()
        {
            using (AppListDialog dialog = new AppListDialog(BeyondTexts.Apps, BeyondTexts.RemoveNote, BeyondTexts.RemoveButton, BeyondTexts.RemoveTip, Font)) {
                ApplyDialogAppearance(dialog);
                while (!busy && AppSettingsOpen && !DialogOpen) {
                    AppRow[] rows = (preferences.AddedApps ?? new AddedApp[0]).Where(app => ArtCraftApps.IsCustom(app.Key)).Select(app => new AppRow { Key = app.Key, Name = NameOfAdded(app),
                        Tip = String.Join(Environment.NewLine, (app.Programs ?? new AddedProgram[0]).Where(program => program != null).Select(program => StoreApp.Of(program.Target, program.Arguments) != null ? BeyondTexts.StorePlace : Environment.ExpandEnvironmentVariables(program.Target ?? "")).Distinct(StringComparer.OrdinalIgnoreCase)) })
                        .OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
                    if (rows.Length == 0) return;
                    dialog.Fill(rows);
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    await RemoveAddedApp(dialog.Chosen, true);
                }
            }
        }
        // ---- The Launcher's empty space -------------------------------------------------------------------------
        // A right-click between the tiles, or Shift+F10 with none selected, offers Add app... as Settings does. With apps
        // beyond ArtCraft off there is nothing to offer, and no menu.
        void ShowLauncherMenu(Point? point)
        {
            if (busy || !preferences.BeyondArtCraft) return;
            if (launcherMenu.Items.Count == 0) {
                launcherMenu.ShowItemToolTips = true;
                launcherAddApp.ToolTipText = BeyondTexts.AddTip;
                launcherAddApp.Click += async delegate { await FromLauncher(AddAppFromLauncher); };
                launcherMenu.Items.Add(launcherAddApp);
            }
            if (appearancePalette != null) AppAppearance.ApplyMenu(launcherMenu, appearancePalette);
            launcherMenu.Show(apps, point ?? new Point(12, 12));
        }
        // The new app's tile is in view and has the keys: the next step is its right-click menu.
        async Task AddAppFromLauncher()
        {
            int before = (preferences.CustomApps ?? new string[0]).Length;
            await AddAppFromDialog();
            AddedApp[] records = preferences.AddedApps ?? new AddedApp[0];
            if ((preferences.CustomApps ?? new string[0]).Length <= before || records.Length == 0 || pages.SelectedTab != launcherPage) return;
            if (filterText.Length > 0) SetFilter("");
            // It can have had a tile before, as PhotoCraft with Roodini has among PhotoCraft's. Another app can have its name.
            LauncherTile added = appTiles.FirstOrDefault(tile => !tile.Hidden && String.Equals(tile.Entry.Application, records.Last().Key, StringComparison.OrdinalIgnoreCase));
            if (added == null) return;
            apps.Focus(); added.Selected = added.Focused = true; added.EnsureVisible();
        }
        async Task ToggleBeyond()
        {
            if (!await IconsDone() || busy) { UpdateAppSettings(); return; }
            bool on = !preferences.BeyondArtCraft;
            string[] keys = PackLibrary.Applications.Where(ArtCraftApps.IsCustom).ToArray();
            if (!on && keys.Length > 0) {
                string question = String.Format(keys.Length == 1 ? BeyondTexts.OffQuestionOne : BeyondTexts.OffQuestion, keys.Length > 3 ? String.Format(BeyondTexts.OffApps, keys.Length) : AppNames.Join(keys.Select(AppNames.Display).ToArray()));
                if (!await LeaveAddedApps(keys, BeyondTexts.TurningOff, permission => AskBeyond(BeyondTexts.OffTitle, question + permission, BeyondTexts.OffYes, BeyondTexts.Cancel), BeyondTexts.OffRefused)) { UpdateAppSettings(); return; }
            }
            preferences.BeyondArtCraft = on;
            bool some = (preferences.CustomApps ?? new string[0]).Length > 0;
            string result = on ? some ? BeyondTexts.TurnedOnWith : BeyondTexts.TurnedOn : BeyondTexts.TurnedOff;
            try { WritePreferences(); }
            catch (IOException) { result += " This could not be saved."; }
            catch (UnauthorizedAccessException) { result += " This could not be saved."; }
            // The apps, the packs' art for them and the expanded packs come and go with the setting.
            if (some) await RefreshInstalledApps(); else { UseAddedApps(); ReloadPacks(null, null); }
            // It may have been turned over again while the apps were read.
            if (preferences.BeyondArtCraft == on) status.Text = outcome = result;
            // A list that is on its way is read once more with the setting as it is (TakeNewLists).
            catalogEpoch++;
        }

        // A question with its two answers in words: the first is the one Enter takes.
        bool AskBeyond(string title, string message, string yes, string no) { return AnswerBeyond(title, message, yes, null, no) == DialogResult.OK; }
        // The same with a third answer between them, or none (other null), which is Ignore. yes null: there is nothing to answer,
        // only something to read.
        DialogResult AnswerBeyond(string title, string message, string yes, string other, string no)
        {
            using (Form dialog = new Form { Text = title, Name = "BeyondQuestion", Font = Font, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(520, 210), MinimizeBox = false, MaximizeBox = false,
                ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.FixedDialog }) {
                TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 1, RowCount = 2 };
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                Label note = new Label { Text = message, Dock = DockStyle.Fill, UseMnemonic = false };
                FlowLayoutPanel buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Margin = Padding.Empty };
                Button decline = new Button { Text = no, Name = "BeyondNo", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(110, 32), UseMnemonic = false };
                Button accept = yes == null ? decline : new Button { Text = yes, Name = "BeyondYes", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(110, 32), UseMnemonic = false };
                accept.Tag = "PrimaryAction";
                buttons.Controls.Add(decline);
                if (other != null) buttons.Controls.Add(new Button { Text = other, Name = "BeyondOther", DialogResult = DialogResult.Ignore, AutoSize = true, MinimumSize = new Size(110, 32), UseMnemonic = false });
                if (yes != null) buttons.Controls.Add(accept);
                layout.Controls.Add(note, 0, 0); layout.Controls.Add(buttons, 0, 1); dialog.Controls.Add(layout);
                dialog.AcceptButton = accept; dialog.CancelButton = decline;
                // A longer text gets the height its lines take.
                int width = dialog.ClientSize.Width - layout.Padding.Horizontal - note.Margin.Horizontal;
                int needed = TextRenderer.MeasureText(message, Font, new Size(width, 0), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height + layout.Padding.Vertical + 70;
                if (needed > dialog.ClientSize.Height) dialog.ClientSize = new Size(dialog.ClientSize.Width, Math.Min(needed, 640));
                ApplyDialogAppearance(dialog);
                return dialog.ShowDialog(this);
            }
        }
        // The apps a pack has art for that are on this PC and not added yet, which the user did not leave out since BetterIcon
        // started. True when some were added: the apps and the packs were read again.
        readonly HashSet<string> declinedBeyond = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // What was added then, in a sentence.
        string offerAdded;
        async Task<bool> OfferBeyondApps(ThemeEntry selected)
        {
            if (busy || !preferences.BeyondArtCraft || selected == null) return false;
            // The apps the pack has an icon for or, for Apply file icons (WithoutOtherIcons), art for their files.
            bool files = selected.BeyondIcons == null;
            HashSet<string> wanted = new HashSet<string>(((files ? selected.BeyondFileIcons : selected.BeyondIcons) ?? new Dictionary<string, string>()).Keys, StringComparer.OrdinalIgnoreCase);
            wanted.ExceptWith(declinedBeyond); wanted.ExceptWith(PackLibrary.Applications);
            if (wanted.Count == 0) return false;
            AddScope here = CurrentApps();
            ProgramShortcut[][] found;
            string told = status.Text;
            // Their shortcuts are read away from the window, which waits for it.
            SetBusy(true, BeyondTexts.Reading);
            try {
                Task<ProgramShortcut[]> store = Task.Run(() => here.Store(null));
                await ListShortcuts();
                found = await Task.Run(() => AppsWanted(here, LinksOf(wanted, here.SignIn).Concat(store.Result.Where(app => wanted.Contains(app.Letters ?? "")))));
            }
            finally { SetBusy(false, null); status.Text = told; }
            int room = ArtCraftApps.MoreCustom - here.Added.Length;
            if (found.Length == 0 || room <= 0 || IsDisposed) return false;
            bool[] chosen = new bool[found.Length];
            if (found.Length == 1) chosen[0] = AskBeyond(BeyondTexts.OfferTitle, String.Format(files ? BeyondTexts.OfferFilesOne : BeyondTexts.OfferOne, selected.PackTitle, found[0][0].Name), BeyondTexts.OfferYesOne, BeyondTexts.OfferNo);
            else {
                string message = String.Format(files ? BeyondTexts.OfferFilesMany : BeyondTexts.OfferMany, selected.PackTitle) + (found.Length <= room ? "" : String.Format(BeyondTexts.OfferRoom, room, found.Length));
                using (AppChoiceDialog dialog = new AppChoiceDialog(BeyondTexts.OfferTitle, message, found.Select(links => new[] { links[0].Name, PlaceOf(links[0].Exe, null, "") }).ToArray(),
                    count => count == 1 ? BeyondTexts.OfferAddOne : String.Format(BeyondTexts.OfferAddMany, count), BeyondTexts.OfferNo, room)) {
                    ApplyDialogAppearance(dialog);
                    if (dialog.ShowDialog(this) == DialogResult.OK) chosen = dialog.Chosen;
                }
            }
            declinedBeyond.UnionWith(found.Where((links, at) => !chosen[at]).Select(links => links[0].Letters));
            if (!chosen.Contains(true)) return false;
            ProgramShortcut[][] yes = found.Where((links, at) => chosen[at]).ToArray();
            List<AddedApp> added = new List<AddedApp>();
            foreach (ProgramShortcut[] links in yes) {
                AddedApp app = new AddedApp { Name = links[0].Name, Programs = AddedRecords.Programs(links) };
                // Without a shortcut of BetterIcon's own a Store app has no tile, unless the user has one to it.
                try { if (links[0].IsStore) app.Made = MakeStoreShortcut(links[0].Exe, app.Name); }
                catch (Exception error) { if (!CantMake(error)) throw; Trace.WriteLine("BetterIcon Store app: " + error.Message); }
                KeepAddedApp(null, app); added.Add(app);
            }
            try { WritePreferences(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            offerAdded = yes.Length == 1 ? String.Format(BeyondTexts.OfferAdded, yes[0][0].Name) : String.Format(BeyondTexts.OfferAddedMany, yes.Length);
            // The icon changes go on with them right away.
            await ReadCatalog(); LookAtShortcuts();
            ShowAdded(added.ToArray());
            return true;
        }
        // The shortcuts of the one program on this PC that has the letters of each key, the one that names it first. Where
        // several have them, the pack doesn't say which it means, and none is offered. Add app... lists them all.
        static ProgramShortcut[][] AppsWanted(AddScope here, IEnumerable<ProgramShortcut> found)
        {
            return found.Where(link => link.StartsProgram && !here.Added.Any(app => AddedRecords.Owns(app, link.Name, link.Program))).GroupBy(link => link.Letters)
                .Where(links => links.Select(link => link.Program).Distinct().Count() == 1).Select(links => BestFirst(links).ToArray()).OrderBy(links => links[0].Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }
        // The shortcut files on this PC when the apps were last read, and those that came since (ShortcutChanged). Null before
        // the first reading. Finding them takes long where the Desktop holds many folders, so it is done away from the window's
        // thread.
        string[] shortcutFiles;
        async Task ListShortcuts()
        {
            string[] roots = AddedAppRoots();
            try { shortcutFiles = await Task.Run(() => ProgramShortcut.Files(roots)); }
            catch (Exception error) { Trace.WriteLine("BetterIcon shortcuts: " + error.Message); }
        }
        // Those with the letters of these keys. One that was deleted since can't be read, and is none.
        List<ProgramShortcut> LinksOf(HashSet<string> keys, string[] signIn)
        {
            return ProgramShortcut.Among(shortcutFiles ?? new string[0], signIn, name => keys.Contains(ArtCraftApps.CustomKey(name) ?? "") && !NotAnApp.IsMatch(KnownApps.Fold(name)))
                .Where(link => !link.Unread || File.Exists(link.Link)).ToList();
        }
        // Of an app's shortcuts, one that passes no options and that nobody starts at sign-in names it best.
        static IEnumerable<ProgramShortcut> BestFirst(IEnumerable<ProgramShortcut> links)
        {
            return links.OrderBy(link => link.AtSignIn ? 1 : 0).ThenBy(link => ProgramIdentity.Options(link.Arguments).Length == 0 ? 0 : 1);
        }

        // ---- Adding and removing --------------------------------------------------------------------------------
        // Where BetterIcon looks for shortcuts: the Desktop and the Start menu, the user's own and the shared ones, and its own folder
        // with those of the Store apps.
        string[] AddedAppRoots()
        {
            IEnumerable<string> roots = fixtureSettings != null ? (fixtureSettings.ShortcutDirectory ?? new string[0]).Concat(fixtureSettings.SharedShortcutDirectory ?? new string[0])
                : new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.CommonPrograms }.Select(folder => Environment.GetFolderPath(folder));
            return roots.Concat(new[] { ShortcutPlaces.StoreApps(stateDirectory) }.Where(Directory.Exists)).Where(root => !String.IsNullOrEmpty(root)).ToArray();
        }
        // The Store apps on this PC, by their IDs and names, or the one with this ID. A test copy finds none unless a check gives it some.
        Func<string, KeyValuePair<string, string>[]> storeApps;
        // The same under names a shortcut can have. Whatever is wrong with Windows' list, the shortcuts are still there to choose from.
        ProgramShortcut[] StoreAppsHere(string only)
        {
            try { return storeApps(only).Select(app => ProgramShortcut.OfStore(app.Key, ShortcutName(app.Value) ?? app.Value)).ToArray(); }
            catch (Exception error) { Trace.WriteLine("BetterIcon Store apps: " + error.Message); return new ProgramShortcut[0]; }
        }
        // Every shortcut below a folder. A folder that can't be read, and one that is a link, has none. One that Dropbox or
        // OneDrive keeps is no link, although Windows marks it alike.
        internal static IEnumerable<string> ShortcutsBelow(string root)
        {
            Stack<string> folders = new Stack<string>();
            folders.Push(root);
            while (folders.Count > 0) {
                string folder = folders.Pop();
                string[] files, inner;
                try { files = Directory.GetFiles(folder, "*.lnk"); inner = Directory.GetDirectories(folder); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                foreach (string file in files) if (file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) yield return file;
                foreach (string next in inner) {
                    bool link;
                    try { link = (File.GetAttributes(next) & FileAttributes.ReparsePoint) != 0 && ShellLink.IsRedirectedPath(next); }
                    catch (IOException) { continue; }
                    catch (UnauthorizedAccessException) { continue; }
                    catch (System.ComponentModel.Win32Exception) { continue; }
                    if (!link) folders.Push(next);
                }
            }
        }
        // What adding an app looks at of the window, as it is at that moment: the rest is done away from it.
        sealed class AddScope
        {
            public string[] Roots, SignIn;
            // Where a shortcut is made (MadeShortcutFolder).
            public string Folder;
            public AddedApp[] Added;
            // The keys of those that are hidden from the Launcher.
            public HashSet<string> Hidden;
            // Reads the Store apps, which takes a moment, or the one with this ID.
            public Func<string, ProgramShortcut[]> Store;
        }
        AddScope CurrentApps()
        {
            if (preferences.AddedApps == null) preferences.AddedApps = new AddedApp[0];
            return new AddScope { Roots = AddedAppRoots(), SignIn = StartupRoots(), Folder = MadeShortcutFolder(), Added = preferences.AddedApps, Store = StoreAppsHere,
                Hidden = new HashSet<string>(appTiles.GroupBy(tile => tile.Entry.Application ?? "").Where(tiles => tiles.All(tile => tile.Hidden)).Select(tiles => tiles.Key), StringComparer.OrdinalIgnoreCase) };
        }
        // The shortcuts and Store apps that can be added, by name: one for each name and program that is no app of BetterIcon's yet.
        // Uninstallers, Setup and Help are left out, as among ArtCraft's own. It reads every shortcut, which takes a second or
        // more on a full PC, so it is not for the window's thread.
        internal List<KeyValuePair<string, string>> AppCandidates()
        {
            return RowsToAdd(CurrentApps()).Where(row => row.Addable).Select(row => new KeyValuePair<string, string>(row.Name, row.Shortcut)).ToList();
        }
        // The same, and after them the apps that are added, and with the reason the shortcuts that can't be. One of those is left out
        // beside another of its name that can be, or that is added.
        static AddAppRow[] RowsToAdd(AddScope here)
        {
            HashSet<string> artcraft = new HashSet<string>(PackLibrary.Applications.Where(app => !ArtCraftApps.IsCustom(app)), StringComparer.OrdinalIgnoreCase);
            ILookup<string, AddedApp> added = here.Added.ToLookup(app => ArtCraftApps.CustomKey(app.Name));
            // An uninstaller and its like is no app to add, but the user can have added one by its file.
            Func<string, bool> usual = name => !NotAnApp.IsMatch(KnownApps.Fold(name)), wanted = name => (usual(name) || added.Contains(ArtCraftApps.CustomKey(name))) && !artcraft.Contains(ArtCraftApps.CustomKey(name) ?? "");
            // Each takes about a second on a full PC.
            Task<ProgramShortcut[]> store = Task.Run(() => here.Store(null));
            ProgramShortcut[] links = ProgramShortcut.Find(here.Roots, here.SignIn, wanted).ToArray(), apps = store.Result.Where(app => wanted(app.Name)).ToArray();
            // A Store app has one row, where a shortcut to it has its name as well.
            Func<ProgramShortcut, AddedApp> owner = link => added[link.Letters].FirstOrDefault(app => AddedRecords.Owns(app, link.Name, link.Program));
            Func<ProgramShortcut, bool> mine = link => owner(link) != null;
            links = links.Where(link => !apps.Any(app => app.Program == link.Program && app.Letters == link.Letters)).Concat(apps).Where(link => usual(link.Name) || mine(link)).ToArray();
            ProgramShortcut[] free = links.Where(link => link.Letters != null && link.StartsProgram && !mine(link)).GroupBy(link => link.Letters + "\n" + link.Program).Select(same => BestFirst(same).First()).ToArray();
            HashSet<string> named = new HashSet<string>(free.Concat(links.Where(link => link.Letters != null && mine(link))).Select(link => link.Letters));
            // Two of one name, or one beside an app that is added: where each is tells them apart.
            Func<ProgramShortcut, string> place = link => added[link.Letters].Any() || free.Count(other => other.Letters == link.Letters) > 1 ? PlaceOf(link.Exe, link.Program, link.Arguments) : null;
            return free.Select(link => new AddAppRow { Name = link.Name, Shortcut = link.Link ?? link.Target, Detail = place(link), Addable = true })
                .OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(row => row.Detail, StringComparer.CurrentCultureIgnoreCase)
                .Concat(links.Where(link => (link.Works || link.Away) && link.Letters != null && mine(link)).GroupBy(owner).Select(same => new AddAppRow { Name = same.Key.Name, Added = true, Detail = here.Hidden.Contains(same.Key.Key ?? "") ? BeyondTexts.RowHidden : BeyondTexts.RowAdded })
                    .OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(row => row.Detail, StringComparer.CurrentCultureIgnoreCase))
                .Concat(links.Where(link => link.Letters == null || !link.StartsProgram && !named.Contains(link.Letters)).GroupBy(link => link.Letters ?? "\n" + link.Name)
                    .Select(same => new AddAppRow { Name = same.First().Name, Shortcut = same.First().Link ?? same.First().Target, Detail = WhyNot(same.First()) }).OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase)).ToArray();
        }
        // The program's file, with the options where they say what runs.
        static string PlaceOf(string exe, string program, string arguments)
        {
            return StoreApp.Of(exe, arguments) != null ? BeyondTexts.StorePlace : program == null || program.Length == ProgramIdentity.FileOf(program).Length + 1 ? exe : exe + " " + arguments;
        }
        static string WhyNot(ProgramShortcut link)
        {
            if (link.Unread) return BeyondTexts.RowUnread;
            if (link.Program == null || link.IsStore && link.Gone) return link.Gone ? BeyondTexts.RowNotInstalled : BeyondTexts.RowNoProgram;
            if (!link.Works) return String.Format(link.Away ? BeyondTexts.RowAway : Directory.Exists(link.Exe) ? BeyondTexts.RowFolder : BeyondTexts.RowGone, link.Exe);
            return link.StartsProgram ? BeyondTexts.RowName : String.Format(BeyondTexts.RowDocument, link.Exe);
        }
        // Why an app of this name that is this program can't be added, or null when it can. links: the shortcuts as they are
        // now. again: the added app of exactly this name that none of them starts any more. It is this program from now on, and
        // no second app of its name. One whose drive isn't there now is still started.
        static string AddProblem(AddScope here, ProgramShortcut[] links, string name, string program, out AddedApp again)
        {
            again = null;
            string key = ArtCraftApps.CustomKey(name);
            if (key == null) return String.Format(BeyondTexts.NoName, name);
            string known = PackLibrary.Applications.FirstOrDefault(app => !ArtCraftApps.IsCustom(app) && String.Equals(app, key, StringComparison.OrdinalIgnoreCase));
            if (known != null) return String.Format(BeyondTexts.AlreadyArtCraft, AppNames.Display(known));
            again = here.Added.FirstOrDefault(app => String.Equals(app.Name, name, StringComparison.OrdinalIgnoreCase) && !links.Any(link => (link.Works || link.Away) && AddedRecords.Owns(app, link.Name, link.Program)));
            AddedApp mine = here.Added.FirstOrDefault(app => AddedRecords.Owns(app, name, program));
            if (mine != null && mine != again) return Already(here, mine);
            return again == null && here.Added.Length >= ArtCraftApps.MoreCustom ? BeyondTexts.TooMany : null;
        }
        static string Already(AddScope here, AddedApp mine) { return String.Format(here.Hidden.Contains(mine.Key ?? "") ? BeyondTexts.AlreadyHidden : BeyondTexts.AlreadyAdded, mine.Name); }
        // Where BetterIcon makes a shortcut for a program the user added by its file: the user's own Start menu.
        string MadeShortcutFolder()
        {
            if (fixtureSettings != null) return (fixtureSettings.ShortcutDirectory ?? new string[0]).FirstOrDefault(root => !String.IsNullOrEmpty(root));
            return Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        }
        // A program's name for its shortcut: the description in its file, else its product's name, else its file's name.
        internal static string ProgramName(string program)
        {
            string fallback = Path.GetFileNameWithoutExtension(program);
            try {
                FileVersionInfo info = FileVersionInfo.GetVersionInfo(program);
                foreach (string named in new[] { info.FileDescription, info.ProductName }) {
                    string clean = ShortcutName(named);
                    if (clean != null && ArtCraftApps.CustomKey(clean) != null) return clean;
                }
            }
            catch (FileNotFoundException) { }
            return ShortcutName(fallback) ?? fallback;
        }
        static string ShortcutName(string name)
        {
            if (String.IsNullOrWhiteSpace(name)) return null;
            char[] invalid = Path.GetInvalidFileNameChars();
            string clean = Regex.Replace(new string(name.Where(letter => !invalid.Contains(letter) && !Char.IsControl(letter)).ToArray()), @"\s+", " ").Trim().TrimEnd('.').Trim();
            return clean.Length == 0 || clean.Length > 64 ? null : clean;
        }
        // What an app that is to be added is, or why it can't be. Program: its file or the Store app, where BetterIcon has to make the
        // shortcut.
        sealed class Addition
        {
            public string Problem, Name, Shortcut, Program;
            public AddedApp Again;
            public AddedProgram[] Programs, Others;
            // The shortcut BetterIcon made for that same app, where its program no longer is. It makes room for the new one.
            public MadeShortcut Old;
        }
        // A shortcut names its app. So does the one on the Desktop or in the Start menu that starts a program file the user
        // chose, best one without options; with none, BetterIcon makes one in the Start menu, named for the program. Reads
        // shortcuts only: nothing is made here.
        static Addition PlanAddition(AddScope here, string chosen)
        {
            Addition plan = new Addition();
            string full = "", extension = "", id = StoreApp.Of(chosen);
            Func<string, ProgramShortcut> store = one => one == null ? null : here.Store(one).FirstOrDefault();
            if (id != null) return PlanStoreApp(here, store(id));
            try { extension = Path.GetExtension(chosen ?? ""); full = Path.GetFullPath(chosen ?? ""); }
            catch (Exception error) { if (!(error is ArgumentException) && !(error is IOException) && !(error is NotSupportedException)) throw; }
            ProgramShortcut[] all;
            string program;
            if (extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase)) {
                ProgramShortcut link = ProgramShortcut.Read(full.Length == 0 ? chosen : full);
                id = StoreApp.Of(link.Exe);
                // One to the program file of a Store app opens nothing after the next update.
                if (id == null && link.Works && ProgramIdentity.Options(link.Arguments).Length == 0) StoreApps.IsPackaged(link.Exe, out id);
                ProgramShortcut app = store(id);
                // With the app's own name it is that app, with or without this shortcut.
                if (app != null && app.Letters == link.Letters) return PlanStoreApp(here, app);
                plan.Name = link.Name; plan.Shortcut = full; program = link.Program;
                all = ProgramShortcut.Find(here.Roots, here.SignIn, name => ArtCraftApps.CustomKey(name) == link.Letters).Concat(new[] { link }).ToArray();
                plan.Problem = AddProblem(here, all, link.Name, program, out plan.Again) ??
                    (here.Roots.Any(root => full.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) ? null : BeyondTexts.Elsewhere) ??
                    (link.StartsProgram ? null : link.Away ? BeyondTexts.ProgramAway : link.Program != null && !link.Works && !Directory.Exists(link.Exe) || link.Gone ? BeyondTexts.ProgramGone : BeyondTexts.NoProgram);
                if (plan.Problem != null) return plan;
            }
            else {
                if (full.Length == 0 || !ProgramShortcut.IsProgram(full) || !File.Exists(full)) { plan.Problem = String.Format(BeyondTexts.NotAProgram, full.Length == 0 ? chosen : Path.GetFileName(full)); return plan; }
                // The next update moves such a file. The app it is of stays.
                if (StoreApps.IsPackaged(full, out id)) {
                    ProgramShortcut app = store(id);
                    if (app != null) return PlanStoreApp(here, app);
                    plan.Problem = String.Format(BeyondTexts.StoreFile, Path.GetFileName(full)); return plan;
                }
                program = ProgramIdentity.Of(full, "");
                all = ProgramShortcut.Find(here.Roots, here.SignIn, name => true).ToArray();
                // An uninstaller often is the program itself with an option.
                ProgramShortcut[] starting = BestFirst(all.Where(link => link.Works && link.Program == program && (ProgramIdentity.Options(link.Arguments).Length == 0 || !NotAnApp.IsMatch(KnownApps.Fold(link.Name))))).ToArray();
                AddedApp mine = here.Added.FirstOrDefault(app => starting.Any(link => AddedRecords.Owns(app, link.Name, program)));
                if (mine != null) { plan.Problem = Already(here, mine); return plan; }
                // The first of them that can be, else why the best one can't.
                foreach (ProgramShortcut link in starting) {
                    AddedApp again;
                    string problem = AddProblem(here, all, link.Name, program, out again);
                    if (problem == null) { plan.Problem = null; plan.Name = link.Name; plan.Shortcut = link.Link; plan.Again = again; break; }
                    plan.Problem = plan.Problem ?? problem;
                }
                if (plan.Problem != null) return plan;
                if (starting.Length == 0) {
                    plan.Name = ProgramName(full);
                    plan.Problem = AddProblem(here, all, plan.Name, program, out plan.Again) ?? (String.IsNullOrEmpty(here.Folder) ? BeyondTexts.Elsewhere : null);
                    if (plan.Problem != null) return plan;
                    plan.Shortcut = Path.Combine(here.Folder, plan.Name + ".lnk"); plan.Program = full;
                    if (File.Exists(plan.Shortcut)) {
                        MadeShortcut made = plan.Again == null ? null : plan.Again.Made;
                        if (made == null || made.Digest == null || !String.Equals(made.Path, plan.Shortcut, StringComparison.OrdinalIgnoreCase)) { plan.Problem = String.Format(BeyondTexts.NameTaken, plan.Name); return plan; }
                        plan.Old = made;
                    }
                }
            }
            string letters = ArtCraftApps.CustomKey(plan.Name);
            ProgramShortcut[] named = all.Where(link => (link.Works || link.Away) && link.Letters == letters).ToArray();
            plan.Programs = plan.Program != null ? new[] { new AddedProgram { Target = full, Arguments = "" } } : AddedRecords.Programs(named.Where(link => link.Program == program));
            plan.Others = AddedRecords.Programs(named.Where(link => link.Program != program));
            return plan;
        }
        // A Store app always gets a shortcut of BetterIcon's own. One that the user has to it as well is the app's too. app: null when
        // it isn't on this PC.
        static Addition PlanStoreApp(AddScope here, ProgramShortcut app)
        {
            if (app == null || !StoreApp.IsThere(app.Target)) return new Addition { Problem = BeyondTexts.StoreGone };
            Addition plan = new Addition { Name = app.Name, Program = app.Target };
            ProgramShortcut[] named = ProgramShortcut.Find(here.Roots, here.SignIn, name => ArtCraftApps.CustomKey(name) == app.Letters).Where(link => link.Works || link.Away).ToArray();
            plan.Problem = AddProblem(here, named, app.Name, app.Program, out plan.Again);
            if (plan.Problem != null) return plan;
            // It was added by a file that an update has moved since. The shortcut BetterIcon made to that opens nothing.
            MadeShortcut made = plan.Again == null ? null : plan.Again.Made;
            if (made != null && made.Digest != null && File.Exists(made.Path)) plan.Old = made;
            plan.Programs = new[] { new AddedProgram { Target = app.Target, Arguments = "" } };
            plan.Others = AddedRecords.Programs(named.Where(link => link.Program != app.Program));
            return plan;
        }
        async Task AddAppFromDialog()
        {
            if (!preferences.BeyondArtCraft || !await IconsDone() || busy) return;
            string shortcut;
            AddScope here = CurrentApps();
            using (AddAppDialog dialog = new AddAppDialog(Task.Run(() => RowsToAdd(here)))) {
                ApplyDialogAppearance(dialog);
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                shortcut = dialog.SelectedShortcut;
            }
            string problem = await AddApp(shortcut);
            if (problem == null || IsDisposed) return;
            // The line at the window's foot is easily missed, and then it looks as if nothing had happened.
            status.Text = problem;
            AnswerBeyond(BeyondTexts.AddTitle, problem, null, null, BeyondTexts.Close);
        }
        // Adds the app a shortcut names, or the program a program file is. Returns why it could not, or null when it is added or
        // the user knows already.
        internal async Task<string> AddApp(string chosen)
        {
            if (!await IconsDone() || busy) return "BetterIcon is busy. Try again in a moment.";
            if (!preferences.BeyondArtCraft) return BeyondTexts.SettingOff;
            AddScope here;
            Addition plan;
            // Shortcuts are read to find out which program it is. That is done away from the window, which waits for it. A check
            // in the background may learn more of the added apps meanwhile.
            SetBusy(true, BeyondTexts.Reading);
            try {
                do {
                    here = CurrentApps();
                    plan = await Task.Run(() => PlanAddition(here, chosen));
                } while (here.Added != preferences.AddedApps);
            }
            finally { SetBusy(false, null); }
            if (plan.Problem != null) { status.Text = plan.Problem; return plan.Problem; }
            if (plan.Old != null) {
                // It goes as Remove deletes one, by the same proof, and then this is planned anew.
                if (!await LeaveAddedApps(new[] { plan.Again.Key }, String.Format(BeyondTexts.Removing, plan.Again.Name), null, String.Format(BeyondTexts.RemoveRefused, plan.Again.Name))) return null;
                if (DeleteMade(plan.Old) == BeyondTexts.RemovedMade) return await AddApp(chosen);
                // It is in the way of a program's new shortcut, but not of a Store app's.
                if (StoreApp.Of(plan.Program) == null) { status.Text = String.Format(BeyondTexts.NameTaken, plan.Name); return status.Text; }
            }
            AddedApp app = plan.Again == null ? new AddedApp { Name = plan.Name } : plan.Again.Copy();
            app.Programs = plan.Programs; app.Others = plan.Others; app.Ask = false;
            if (plan.Program != null) {
                try { app.Made = StoreApp.Of(plan.Program) != null ? MakeStoreShortcut(plan.Program, plan.Name) : MakeShortcut(plan.Shortcut, plan.Program, plan.Name); }
                catch (Exception error) {
                    if (!CantMake(error)) throw;
                    status.Text = error.Message; return error.Message;
                }
            }
            string[] names = preferences.CustomApps;
            KeepAddedApp(plan.Again, app);
            try { WritePreferences(); }
            catch (Exception error) {
                if (!(error is IOException) && !(error is UnauthorizedAccessException)) throw;
                preferences.CustomApps = names; preferences.AddedApps = here.Added;
                if (plan.Program != null) DeleteMade(app.Made);
                status.Text = error.Message; return error.Message;
            }
            await RefreshInstalledApps();
            ShowAdded(app);
            // A look for apps and packs that ends later leaves this on the line.
            status.Text = outcome = String.Format(plan.Program == null ? BeyondTexts.Added : StoreApp.Of(plan.Program) != null ? BeyondTexts.AddedStore : BeyondTexts.AddedMade, app.Name);
            return null;
        }
        // Whoever adds an app wants to see it, also when one of its name was hidden before.
        void ShowAdded(params AddedApp[] added)
        {
            foreach (LauncherTile tile in appTiles.Where(tile => tile.Hidden && added.Any(app => String.Equals(tile.Entry.Application, app.Key, StringComparison.OrdinalIgnoreCase))).ToArray()) ShowHiddenApps(tile.Key);
        }
        // One more added app, with a key of its own (old null), or what is known of one now.
        void KeepAddedApp(AddedApp old, AddedApp now)
        {
            AddedApp[] records = preferences.AddedApps ?? new AddedApp[0];
            if (old != null) { preferences.AddedApps = records.Select(app => app == old ? now : app).ToArray(); return; }
            now.Key = ArtCraftApps.FreeKey(now.Name, new HashSet<string>(records.Select(app => app.Key ?? ""), StringComparer.OrdinalIgnoreCase));
            preferences.CustomApps = (preferences.CustomApps ?? new string[0]).Where(name => name != null).Concat(new[] { now.Name }).ToArray();
            preferences.AddedApps = records.Concat(new[] { now }).ToArray();
        }
        static bool CantMake(Exception error) { return error is IOException || error is UnauthorizedAccessException || error is System.Runtime.InteropServices.COMException; }
        // The shortcut to a Store app, in BetterIcon's own folder. Each app has a folder there, since two can have one name. What is in it
        // from before goes: the app was removed, or the settings were lost.
        MadeShortcut MakeStoreShortcut(string target, string name)
        {
            string folder = Path.Combine(ShortcutPlaces.StoreApps(stateDirectory), FileFacts.Digest(System.Text.Encoding.UTF8.GetBytes(target.ToUpperInvariant())).Substring(0, 16));
            Directory.CreateDirectory(folder);
            foreach (string old in Directory.GetFiles(folder, "*.lnk")) File.Delete(old);
            return MakeShortcut(Path.Combine(folder, name + ".lnk"), target, name);
        }
        bool IsStoreShortcut(MadeShortcut made) { return FileFacts.Under(made.Path, new[] { ShortcutPlaces.StoreApps(stateDirectory) }); }
        static void DeleteStoreShortcut(MadeShortcut made)
        {
            try { File.Delete(made.Path); Directory.Delete(Path.GetDirectoryName(made.Path), false); }
            catch (IOException error) { Trace.WriteLine("BetterIcon Store app: " + error.Message); }
            catch (UnauthorizedAccessException error) { Trace.WriteLine("BetterIcon Store app: " + error.Message); }
        }
        // A shortcut of BetterIcon's own in the Start menu. It is written under another name and moved into place, so that it
        // never goes over one that appeared there meanwhile. The digest of the file tells later whether it is still the same.
        static MadeShortcut MakeShortcut(string path, string program, string name)
        {
            string temporary = Path.Combine(Path.GetDirectoryName(path), ".bettericon-" + Guid.NewGuid().ToString("N") + ".tmp");
            try {
                ShellLink.Create(temporary, program, name);
                MadeShortcut made = new MadeShortcut { Path = path, Digest = FileDigest(temporary) };
                if (File.Exists(path)) throw new IOException(String.Format(BeyondTexts.NameTaken, name));
                File.Move(temporary, path);
                return made;
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, int kind, ref byte information, int size);
        // Deletes a shortcut BetterIcon made if it still is, byte for byte, the file it wrote, and says what became of it. The
        // file is held from the look at it to its end, so no other can take its place between the two.
        static string DeleteMade(MadeShortcut made)
        {
            try {
                using (FileStream file = new FileStream(made.Path, FileMode.Open, System.Security.AccessControl.FileSystemRights.ReadData | System.Security.AccessControl.FileSystemRights.Delete, FileShare.Read, 4096, FileOptions.None))
                using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create()) {
                    string digest = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
                    if (digest != made.Digest) return BeyondTexts.RemovedChanged;
                    byte delete = 1;
                    // FileDispositionInfo: the file goes as it is closed.
                    if (SetFileInformationByHandle(file.SafeFileHandle, 4, ref delete, 1)) return BeyondTexts.RemovedMade;
                }
            }
            catch (FileNotFoundException) { return BeyondTexts.Removed; }
            catch (DirectoryNotFoundException) { return BeyondTexts.Removed; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return BeyondTexts.RemovedRefused;
        }
        // Programs Windows itself starts files with, or that only host another program's code. A shortcut to one names
        // no program of the added app's own, so the app has no file types.
        internal static readonly HashSet<string> HostPrograms = new HashSet<string>(new[] { "explorer", "cmd", "powershell", "pwsh", "wscript", "cscript", "mshta", "rundll32", "conhost", "wt", "msiexec",
            "python", "pythonw", "py", "pyw", "java", "javaw", "node", "dotnet", "update" }, StringComparer.OrdinalIgnoreCase);
        // The program of each added app, by its full path: the one its shortcuts start, when they start it without
        // arguments and name one program between them. Its file types are the ones that program opens. A shortcut that
        // starts a program with arguments, as PhotoCraft with Roodini starts Python with its script, names none; neither
        // does one that starts a host, an ArtCraft program, or a program another added app also starts. A shortcut that starts
        // the app at sign-in is not looked at beside its other one: Arke's, with --background, had cost the app its file types.
        internal Dictionary<string, string> AddedPrograms()
        {
            var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (catalog == null || catalog.Apps == null) return found;
            var shared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (IGrouping<string, AppEntry> group in LaunchEntries.Opening(catalog.Apps, StartupRoots()).Where(entry => !entry.DeveloperBuild && entry.Application != null && ArtCraftApps.IsCustom(entry.Application)).GroupBy(entry => entry.Application)) {
                if (group.Any(entry => !String.IsNullOrWhiteSpace(entry.Arguments))) continue;
                string[] targets = group.Select(entry => ProgramPath(entry.Target)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (targets.Length != 1 || targets[0] == null) continue;
                string program = targets[0], other;
                if (HostPrograms.Contains(Path.GetFileNameWithoutExtension(program))) continue;
                string named = ProjectIconStore.ProgramApplication(program);
                if (named != null && !ArtCraftApps.IsCustom(named)) continue;
                if (found.TryGetValue(program, out other) && other != group.Key) { shared.Add(program); continue; }
                found[program] = group.Key;
            }
            foreach (string program in shared) found.Remove(program);
            return found;
        }
        static string ProgramPath(string target)
        {
            if (String.IsNullOrWhiteSpace(target)) return null;
            try {
                string full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(target.Trim().Trim('"')));
                return full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(full) ? full : null;
            }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (PathTooLongException) { return null; }
            catch (System.Security.SecurityException) { return null; }
        }
        // The file types that have an added app's art for its files get their own icons back, as the app's shortcuts do.
        Task<int> RestoreAddedAppFiles(string application)
        {
            string directory = FileIconDirectory();
            bool live = fixtureLog == null;
            string key = FileIconClassesKey(directory, live);
            return Task.Run(() => {
                if (!Directory.Exists(directory)) return 0;
                using (RegistryKey overlay = live ? Registry.CurrentUser.OpenSubKey(key, true) : Registry.CurrentUser.CreateSubKey(key))
                using (RegistryKey choices = live ? Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts") : null) {
                    if (overlay == null) return 0;
                    return new ProjectIconStore(directory, live ? Registry.ClassesRoot : overlay, overlay, choices, live).RestoreUnlisted(application);
                }
            });
        }
        // Gives these added apps, on all their shortcuts, and the files they open their own icons back. sure: asks the user first,
        // with what there is to say of Windows' permission. Null: nobody is asked. refused: the line after a no to Windows. False when
        // the apps stay as they are.
        async Task<bool> LeaveAddedApps(string[] keys, string message, Func<string, bool> sure, string refused)
        {
            KeyValuePair<string, int> before = status.Said;
            SetBusy(true, "Looking at your apps...");
            try {
                await WaitForReconcile();
                WorkerReply preview = await worker.Run(new WorkerRequest { Action = "RestorePreview", Scope = "Both", Applications = keys }, false);
                ShortcutChange[] changes = ChangesOf(preview.Results, null);
                string unread = UnreadText(changes);
                if (unread != null) throw new IOException(unread);
                // For a shared shortcut that is gone, or that stays as somebody changed it, Windows need not be asked.
                bool shares = changes.Any(one => one.Shared && one.Stays == null);
                if (sure != null && !sure(shares && !WindowsElevatesWithoutAsking(false) ? "\r\n\r\n" + ChangeTexts.SharedOnly : "")) { status.Said = before; return false; }
                SetBusy(true, message);
                // These shortcuts are not kept at their own icon as a restored ArtCraft app's are: the app is no app of
                // BetterIcon's from now on.
                Action<string, ResultItem[]> written = (half, rows) => {
                    ForgetReapplyItems(half, rows, "Restored"); RememberOwnWrites(rows, false);
                    HashSet<string> gone = new HashSet<string>(rows.Select(row => row.Shortcut ?? ""), StringComparer.OrdinalIgnoreCase);
                    preferences.DefaultShortcuts = (preferences.DefaultShortcuts ?? new string[0]).Where(path => !gone.Contains(path)).ToArray();
                };
                // The shared ones first, and all at once: Windows asks once, and after a no nothing has changed.
                if (shares) {
                    WorkerReply result = await RunShared(new WorkerRequest { Action = "Restore", Scope = "AllUsers", Applications = keys, ExpectedStateHash = preview.SharedStateHash },
                        () => preview.Results.Where(row => row.Scope == "AllUsers").Select(row => new ResultItem { Shortcut = row.Shortcut, Status = "Restored", Message = "", Scope = "AllUsers" }).ToArray());
                    written("AllUsers", result.Results); SharedScopeChanged();
                }
                foreach (string key in keys) await RestoreAddedAppFiles(key);
                if (preview.Results.Any(row => row.Scope != "AllUsers")) {
                    WorkerReply result = await worker.Run(new WorkerRequest { Action = "Restore", Scope = "CurrentUser", Applications = keys, ExpectedStateHash = preview.StateHash }, false);
                    written("CurrentUser", result.Results);
                }
                return true;
            }
            catch (Exception error) { if (Declined(error)) TellOutcome(refused); else Report(error); return false; }
            finally { SetBusy(false, null); }
        }
        internal async Task RemoveAddedApp(string key, bool ask)
        {
            if (!ArtCraftApps.IsCustom(key) || !await IconsDone() || busy) return;
            AddedApp app = (preferences.AddedApps ?? new AddedApp[0]).FirstOrDefault(one => one.Key == key);
            if (app == null) return;
            string name = NameOfAdded(app);
            // The shortcut BetterIcon made for a program added by its file goes with the app, while it still starts it or, since
            // the program moved, nothing. One that 1.40 or 1.41 made is known by its path alone, which another file may have by
            // now: it stays.
            MadeShortcut made = app.Made != null && File.Exists(app.Made.Path) ? app.Made : null, inside = null;
            // One in BetterIcon's own folder is nobody else's business.
            if (made != null && IsStoreShortcut(made)) { inside = made; made = null; }
            ProgramShortcut start = made == null || made.Digest == null ? null : ProgramShortcut.Read(made.Path);
            bool goes = start != null && (!start.Works || AddedRecords.Identities(app.Programs).Contains(start.Program)), keep = false;
            Func<string, bool> sure = permission => {
                string question = String.Format(BeyondTexts.RemoveQuestion, name) + permission + (made == null ? "" : String.Format(goes ? BeyondTexts.RemoveMade : BeyondTexts.RemoveStays, made.Path));
                DialogResult answer = AnswerBeyond(BeyondTexts.RemoveTitle, question, BeyondTexts.RemoveYes, goes ? BeyondTexts.RemoveKeep : null, BeyondTexts.Cancel);
                keep = answer == DialogResult.Ignore;
                return keep || answer == DialogResult.OK;
            };
            if (!await LeaveAddedApps(new[] { key }, String.Format(BeyondTexts.Removing, name), ask ? sure : null, String.Format(BeyondTexts.RemoveRefused, name))) return;
            // Its own icon is back, so an untouched shortcut is the file it was when it was made.
            string result = made == null ? BeyondTexts.Removed : keep ? BeyondTexts.RemovedKept : made.Digest == null ? BeyondTexts.RemovedStays : goes ? DeleteMade(made) : BeyondTexts.RemovedChanged;
            result = String.Format(result, name, made == null ? "" : made.Path);
            if (inside != null) DeleteStoreShortcut(inside);
            AddedApp[] records = preferences.AddedApps ?? new AddedApp[0];
            int at = Array.FindIndex(records, one => one.Key == key);
            if (at >= 0) {
                preferences.CustomApps = (preferences.CustomApps ?? new string[0]).Where(one => one != null).Where((one, index) => index != at).ToArray();
                preferences.AddedApps = records.Where((one, index) => index != at).ToArray();
            }
            if (preferences.AppliedArtwork != null) preferences.AppliedArtwork.Remove(key);
            try { WritePreferences(); }
            catch (IOException) { result += " This could not be saved."; }
            catch (UnauthorizedAccessException) { result += " This could not be saved."; }
            // Its tile goes at once. Nobody has to wait until the others are read, unless the window does (RefreshCatalog).
            if (catalog != null) UpdateApps(catalog.Apps.Where(entry => entry.Application != key).ToArray());
            Task reading = RefreshInstalledApps();
            if (busy) await reading;
            TellOutcome(result);
        }
        // An added app's name, with the place of its program where another added app has the same name.
        string NameOfAdded(AddedApp app) { return AppNames.Display(app.Key); }
        // ---- Which programs the added apps are ------------------------------------------------------------------
        // Before the worker is told of them: the programs of the apps that 1.39 to 1.41 knew by name alone, and those of an app
        // that an update moved. Shortcuts are read for it, away from the window. whileBusy: the operation under way asked for
        // this itself or waits for it. Any other may have shown a list by now that is written next, and is not disturbed.
        async Task SettleAddedApps(bool whileBusy)
        {
            AddedApp[] known = preferences.AddedApps;
            if (!preferences.BeyondArtCraft || known == null || known.Length == 0) return;
            string[] roots = AddedAppRoots(), signIn = StartupRoots();
            AddedRecords.Settled now;
            try { now = await Task.Run(() => AddedRecords.Settle(known, roots, signIn)); }
            catch (Exception error) { Trace.WriteLine("BetterIcon added apps: " + error.Message); return; }
            if (now == null || IsDisposed || Disposing || preferences.AddedApps != known || ((busy || changingIcons) && !whileBusy)) return;
            preferences.AddedApps = now.Apps;
            UseAddedApps();
            // A shortcut of a program nobody knew was left alone from then on. Now it is known. One that somebody gave the app's own icon stays so.
            foreach (string path in now.Moved) foreach (string scope in new[] { "CurrentUser", "AllUsers" }) {
                ReapplyItem item = reapplyStore == null ? null : reapplyStore.Item(scope, path, false);
                if (item != null && !IsDefaultShortcut(path)) item.HandsOff = false;
            }
            if (reapplyStore != null) reapplyStore.Save();
            try { WritePreferences(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        // The added apps whose icon may still be on another program's shortcut: 1.39 to 1.41 put it on every shortcut with the
        // letters of the name. The next worker gives those their own back (WorkerRequest.ReturnStrays), once.
        AddedApp[] AppsWithStrays()
        {
            return preferences.BeyondArtCraft ? (preferences.AddedApps ?? new AddedApp[0]).Where(app => app.Strays && app.Programs != null).ToArray() : new AddedApp[0];
        }
        // The shortcuts the worker gave their own icon back, for the apps it was asked about (AppsWithStrays). Where it could
        // not read its records, or one of an app's shortcuts, it is asked again the next time.
        ResultItem[] TakeStrays(AddedApp[] asked, WorkerReply reply)
        {
            if (asked.Length == 0 || reply.Strays == null) return new ResultItem[0];
            HashSet<string> again = new HashSet<string>(reply.Strays.Where(row => row.Status == "Failed").Select(row => row.Application ?? ""), StringComparer.OrdinalIgnoreCase);
            preferences.AddedApps = (preferences.AddedApps ?? new AddedApp[0]).Select(app => {
                if (!asked.Contains(app) || again.Contains(app.Key)) return app;
                AddedApp done = app.Copy(); done.Strays = false;
                return done;
            }).ToArray();
            try { WritePreferences(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            ResultItem[] back = reply.Strays.Where(row => row.Status == "Restored").ToArray();
            ForgetReapplyItems("CurrentUser", back, "Restored"); RememberOwnWrites(back, false);
            return back;
        }
        static string StraysText(ResultItem[] back)
        {
            List<string> told = new List<string>();
            foreach (IGrouping<string, ResultItem> app in back.GroupBy(AppOf)) {
                ILookup<bool, string> names = app.Select(row => Path.GetFileNameWithoutExtension(row.Shortcut)).ToLookup(name => String.Equals(name, app.Key, StringComparison.OrdinalIgnoreCase));
                string[] others = names[false].Distinct(StringComparer.OrdinalIgnoreCase).ToArray(); int same = names[true].Count();
                if (others.Length > 0) told.Add(String.Format(others.Length == 1 ? BeyondTexts.StrayBack : BeyondTexts.StraysBack, AppNames.Join(others), app.Key));
                if (same > 0) told.Add(String.Format(same == 1 ? BeyondTexts.StrayTwin : BeyondTexts.StrayTwins, app.Key, same));
            }
            return told.Count == 0 ? null : String.Join(" ", told);
        }
        // An app that 1.39 to 1.41 knew by a name several programs have, all of which they changed: before its next icon the
        // user says which of them it is. The others leave BetterIcon, with their own icon. Returns a sentence about those for
        // the end of the status line, or null when the user cancelled: nothing changed then, and the question comes again.
        async Task<string> ChooseItsPrograms(string key)
        {
            AddedApp app = (preferences.AddedApps ?? new AddedApp[0]).FirstOrDefault(one => one.Key == key);
            if (app == null || !app.Ask) return "";
            // What held the window as the image was chosen ends first, and so do the icon changes that wait.
            while (busy && !IsDisposed && !Disposing) await Task.Delay(50);
            if (!await IconsDone()) return null;
            // By their paths: the names say nothing. One that is gone from this PC is no longer to be chosen.
            string[] programs = await Task.Run(() => AddedRecords.Identities(app.Programs).Where(program => ProgramShortcut.IsAway(ProgramIdentity.FileOf(program)) || StoreApp.IsThere(ProgramIdentity.FileOf(program))).OrderBy(program => program, StringComparer.Ordinal).ToArray());
            string[] places = programs.Select(program => app.Programs.First(one => one != null && ProgramIdentity.Of(one.Target, one.Arguments) == program)).Select((one, at) => PlaceOf(Environment.ExpandEnvironmentVariables(one.Target), programs[at], one.Arguments)).ToArray();
            bool[] chosen = programs.Select(program => true).ToArray();
            // Those need permission, and wait for the app's next Restore or Remove.
            Func<AppEntry, bool> shares = entry => entry.Application == key && entry.Scope == "AllUsers" && entry.RestoreAvailable;
            if (programs.Length > 1) using (AppChoiceDialog dialog = new AppChoiceDialog(String.Format(BeyondTexts.WhichTitle, app.Name), BeyondTexts.WhichQuestion + (catalog.Apps.Any(shares) ? String.Format(BeyondTexts.WhichNotShared, app.Name) : ""),
                places.Select(place => new[] { app.Name, place }).ToArray(), count => BeyondTexts.WhichYes, BeyondTexts.Cancel)) {
                ApplyDialogAppearance(dialog);
                if (dialog.ShowDialog(this) != DialogResult.OK) return null;
                chosen = dialog.Chosen;
            }
            // What is known of the app may have changed while the question was open.
            app = (preferences.AddedApps ?? new AddedApp[0]).FirstOrDefault(one => one.Key == key);
            if (app == null) return "";
            Func<AddedProgram, bool> left = program => { int at = program == null ? -1 : Array.IndexOf(programs, ProgramIdentity.Of(program.Target, program.Arguments)); return at >= 0 && !chosen[at]; };
            AddedApp now = app.Copy();
            now.Programs = app.Programs.Where(program => !left(program)).ToArray(); now.Others = (app.Others ?? new AddedProgram[0]).Concat(app.Programs.Where(left)).ToArray();
            now.Ask = false; now.Strays = app.Strays || chosen.Contains(false);
            KeepAddedApp(app, now);
            UseAddedApps();
            try { WritePreferences(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (!chosen.Contains(false)) return "";
            bool shared = catalog.Apps.Any(entry => shares(entry) && left(new AddedProgram { Target = entry.Target, Arguments = entry.Arguments }));
            // The tiles of the others go, and their icons come back.
            returnedStrays = new ResultItem[0];
            await ReadCatalog();
            return (returnedStrays.Length == 0 ? "" : chosen.Count(one => !one) == 1 ? BeyondTexts.WhichBack : BeyondTexts.WhichBackMany) + (shared ? String.Format(BeyondTexts.WhichShared, app.Name) : "");
        }
        // The shortcuts the last reading of the apps gave their own icon back.
        ResultItem[] returnedStrays = new ResultItem[0];

        // ---- An icon chosen on a Launcher tile (ChangeTile) -----------------------------------------------------
        // The Launcher shows this pack from now on: it is the applied one with the chosen icon in it. What the tiles
        // of apps it has no art for showed until now, they keep showing.
        // Only the shortcuts of these apps changed. The pack becomes the one the Launcher shows, and every other app of it keeps
        // the artwork its tile showed: what is recorded for it, else the art of the pack that was applied until now, else
        // its shortcut's own icon (an empty record). So art in the pack that was never applied is not shown as if it were.
        void RememberAppliedIcons(ThemeEntry selected, string[] applications)
        {
            if (applications.Length == 0) return;
            Dictionary<string, string> art = new Dictionary<string, string>(preferences.AppliedArtwork ?? new Dictionary<string, string>());
            ThemeEntry before = AppliedTheme();
            foreach (ThemeIcon icon in selected.Icons) {
                if (applications.Contains(icon.Application)) { art[icon.Application] = PreviewPath(icon); continue; }
                if (art.ContainsKey(icon.Application)) continue;
                ThemeIcon shown = before == null || before.IsDefault ? null : before.Icons.FirstOrDefault(old => old.Application == icon.Application);
                art[icon.Application] = shown == null ? "" : PreviewPath(shown);
            }
            preferences.AppliedTheme = selected.Id; preferences.AppliedArtwork = art;
            SavePreferences();
        }
        // The pack a Launcher tile's Change icon now saves in: the applied pack. A personal pack edited since it was applied has
        // a newer revision, which AppliedTheme does not find; the pack as it is now is that same pack, so the icon joins it
        // and no new pack is started.
        ThemeEntry AppliedPack()
        {
            if (savedPack != null) return savedPack;
            ThemeEntry applied = AppliedTheme();
            string id = preferences.AppliedTheme;
            if (applied != null || catalog == null || String.IsNullOrEmpty(id) || !id.StartsWith("User/", StringComparison.Ordinal)) return applied;
            string[] parts = id.Split('/');
            return parts.Length != 3 ? null : catalog.Themes.FirstOrDefault(theme => theme.Managed && theme.LibraryId == parts[1] && !theme.NeedsDownload);
        }
    }
}
