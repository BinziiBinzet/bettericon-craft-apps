import AppKit
import UniformTypeIdentifiers
import WebKit

struct Installation {
    let resources: URL
    let state: URL
    let catalog: AppCatalog
    let fixture: Bool
    /// Where ArtCraft Launcher keeps its developer builds. A fixture has only its own "Developer Builds" folder.
    let developerBuilds: URL?
    /// Where ArtCraft Launcher keeps its catalog of apps. A fixture has only its own, in its "ArtCraft Launcher" folder.
    let artcraftCatalog: URL?
    /// The icons BetterIcon gives ArtCraft Launcher. A fixture's go to the "Profile" folder in its "ArtCraft Launcher" folder.
    let launcherIcons: LauncherIcons
    var notificationName: Notification.Name {
        .init("com.omegadarling.bettericon." + digest(Data(state.standardizedFileURL.path.utf8)))
    }
    init(resources: URL, fixture: URL? = nil) throws {
        self.resources = resources
        if let fixture {
            let user = fixture.appendingPathComponent("Applications")
            let all = fixture.appendingPathComponent("Shared")
            for folder in [user, all] {
                var dir: ObjCBool = false
                guard fm.fileExists(atPath: folder.path, isDirectory: &dir), dir.boolValue else {
                    throw Problem("A fixture requires both Applications and Shared directories.")
                }
            }
            state = fixture.appendingPathComponent("State")
            let builds = fixture.appendingPathComponent("Developer Builds")
            developerBuilds = builds
            artcraftCatalog = fixture.appendingPathComponent("ArtCraft Launcher/launcher-catalog.json")
            launcherIcons = LauncherIcons(
                folder: fixture.appendingPathComponent("ArtCraft Launcher/Profile"), record: state.appendingPathComponent("launcher-icons.json"))
            catalog = AppCatalog(locations: [(user, .personal), (all, .shared)], developerBuilds: builds)
        } else {
            let support = try fm.url(for: .applicationSupportDirectory, in: .userDomainMask, appropriateFor: nil, create: true)
            state = support.appendingPathComponent("BetterIcon")
            launcherIcons = LauncherIcons(
                folder: support.appendingPathComponent("ai.storyteller.artcraft-launcher"), record: state.appendingPathComponent("launcher-icons.json"))
            let builds = DeveloperBuilds.defaultRoot()
            developerBuilds = builds
            artcraftCatalog = ArtCraftCatalog.defaultURL()
            catalog = AppCatalog(developerBuilds: builds)
        }
        self.fixture = fixture != nil
    }
}

final class Application: NSObject, NSApplicationDelegate, NSWindowDelegate, WKScriptMessageHandler,
    WKNavigationDelegate
{
    let install: Installation
    let library: PackLibrary, icons: AppIcons
    let published: PublishedPacks
    /// The published packs. A download, an update or a new list can give a watched folder's pack other art, or bring the
    /// pack of a folder kept up to date to this Mac: its files follow at once.
    var builtins: [Pack] {
        didSet {
            listChanges += 1
            noteUpdates()
            if watchedFolders != nil { keepFoldersUpToDate(rescan: .changed) }
        }
    }
    /// How often the list above has changed: one that was read before the last change is not the newest.
    private var listChanges = 0
    /// The first list, read beside the start, and `builtins` once the window is made.
    private let firstList: Later<Result<[Pack], Error>>
    /// Whether BetterIcon looks for new packs by itself: a fixture does when a check says so.
    private let looksForPacks: Bool
    /// Reads the list as it is on GitHub now. The checks replace it, so no test needs the network.
    private let refreshPackList: () throws -> [Pack]
    private var packUpdateTimer: Timer?
    /// How many looks on GitHub for icon packs are under way: the regular one, and Look now beside it.
    private var packLooks = 0
    private var triedChosenPacks = false

    // ---- BetterIcon's own updates ----
    /// What the window says about them. The Settings page, the dialog, and how an update goes.
    enum UpdateTexts {
        static let tip = "BetterIcon %@ is available. Click to see what's new and to update."
        static let latest = "You have the latest version.", offered = "Version %@ is out.", skipped = "You skipped version %@."
        static let notReady = "Version %@ is out, but can't be installed yet.", unreached = "Couldn't reach GitHub."
        static let on = "BetterIcon checks for its own updates.", off = "BetterIcon no longer checks for its own updates."
        static let checking = "Looking for a newer version of BetterIcon…", noAnswer = "GitHub didn't answer. Check your connection and try again."
        static let heading = "BetterIcon %@ is available", since = "You have %@. What's new since your version:"
        static let gone = "BetterIcon %@ is no longer offered", newer = "BetterIcon %@ has come out meanwhile, so this now offers that one."
        static let notesLoading = "Loading what's new…", notesFailed = "Couldn't load what's new. Read it on GitHub, or update anyway."
        static let notesEmpty = "This release has no list of what's new."
        static let now = "Update now", nowTip = "Downloads BetterIcon %@, puts it in place of this copy and opens it. Your settings, packs and icons stay as they are. macOS may ask again for the access it gave BetterIcon."
        static let download = "Open download page", downloadTip = "Opens the page with BetterIcon %@ in your browser."
        static let notReplaceable = "This copy can't replace itself where it is. Keep BetterIcon in a folder you can change, such as Applications, to update it from here."
        static let later = "Later", laterTip = "Closes this. Update available stays beside the version.", laterSkippedTip = "Closes this. BetterIcon %@ stays skipped."
        static let skip = "Skip this update", skipTip = "Hides Update available until a version after %@ comes out. Settings still offers this one."
        static let unskip = "Stop skipping", unskipTip = "Closes this and shows Update available beside the version again."
        static let skipDone = "Skipped BetterIcon %@. Settings still offers it.", skipUndone = "BetterIcon %@ is offered again."
        static let close = "Close", closeTip = "Closes this."
        static let connecting = "Downloading BetterIcon %@…", downloading = "Downloading BetterIcon %@: %@ of %@", downloadingSome = "Downloading BetterIcon %@: %@"
        static let waiting = "Waiting for BetterIcon to finish with your icons…", installing = "Installing BetterIcon %@. It closes and opens again by itself."
        static let downloadFailed = "Couldn't download BetterIcon %@. %@", tryAgain = "Check your connection and try again."
        static let stillBusy = "BetterIcon is still busy with your icons. Try again in a moment."
        static let installFailed = "Couldn't install BetterIcon %@: %@ You still have %@."
        static let updated = "BetterIcon is now version %@.", notUpdated = "Couldn't install BetterIcon %@. You still have %@."
    }
    /// Where the releases are read, or nil where nobody is asked: a fixture that names no feed, and
    /// BETTERICON_UPDATE_FEED=none.
    private let releases: ReleaseSource?
    /// What puts a downloaded release in place of this copy. The checks give their own.
    private let updateInPlace: ((URL, AppUpdate) async throws -> Void)?
    /// Whether this copy can put the new version in its place. Otherwise Update now opens the release's page.
    private let replacesItself: Bool
    private var updateTimer: Timer?, nextUpdateCheck = Date.distantPast
    private var updateCheck: Task<Void, Never>?, updateAsking = 0
    /// Check now was pressed: the check that ends next says on the status line what it found.
    private var checkingNow = false
    /// Whether the last check got an answer. Nil before the first one ended.
    private var updateReached: Bool?
    /// The release newer than this copy that the last answer named, if any.
    private var appUpdate: AppUpdate?
    /// The dialog is open, an update runs in it, its step, and what it says above its buttons.
    private var updateOpen = false, updateWork: Task<Void, Never>?, updateStep: (text: String, done: Int, stoppable: Bool)?
    private var updateMessage: (text: String, failure: Bool)?, updateFocus = 0, updateGone: String?, notesFailed = false
    /// The release the open dialog is about. It stays there when GitHub no longer offers it.
    private var shownUpdate: AppUpdate?
    /// BetterIcon quits for the new version, which opens once it has.
    private var closingForUpdate = false
    /// Why the last update failed, shown where it is offered again.
    private var updateProblem: String?
    /// What the version before this one left as it put this one in its place.
    private let handover: UpdateHandover?
    private(set) lazy var folderIcons = FolderIcons(formats: published.formats)
    private lazy var folderWatcher = FolderWatcher { [weak self] files in self?.keepUpToDate(files) }
    private let folderQueue = DispatchQueue(label: "com.omegadarling.bettericon.folder-scan", qos: .utility)
    private var lookedAtDownloads = false
    /// Guards folderArt, heldFolders and folderTokens, which the watcher's queue and the folder passes read.
    private let folderLock = NSLock()
    /// A watched folder, by its real path as FSEvents reports the files in it, with the artwork it keeps: the art for the
    /// listed formats, and the art by app for the files of other types that those apps open by default. Its token changes
    /// whenever its job does, and a pass started for an earlier job stops at its next file.
    private struct FolderJob {
        let prefix: String
        let art: [String: URL]
        let unlisted: [String: URL]
        /// The file types whose artwork the pack has lost (PublishedPacks.lostFileArt). Their files stay as they are.
        let lost: Set<String>
        let token: Int
    }
    /// The watched folders, innermost first: a file belongs to the innermost one that holds it.
    private var folderArt = [FolderJob]()
    private var folderTokens = 0
    /// Folders, by real path, that the user's own Restore works on now. No other pass and no watcher event touches a file
    /// in them meanwhile, so nothing puts back an icon the Restore has just taken off.
    private var heldFolders = Set<String>()
    /// Folders the user's own Apply works on now, with the pack it applies: they keep that pack's art from the start.
    private var applyingFolders = [String: String]()
    /// The folders the watcher watches, nil before BetterIcon starts keeping folders up to date.
    private var watchedFolders: [String]?
    /// Puts app icons back after updates. The apps folder watcher feeds it from its own queue.
    private let keeper: IconKeeper
    private lazy var appsWatcher: AppsWatcher = {
        let keeper = self.keeper
        // A new event on an app starts its retries afresh. When the system dropped events, the apps are looked for again.
        return AppsWatcher(
            changed: { keeper.request($0, fresh: true) },
            rescan: { [weak self] in DispatchQueue.main.async { self?.sweep() } })
    }()
    private var keepTimer: Timer?
    /// How often every app is looked at again, and the apps folders watched anew. The checks shorten it.
    static var sweepInterval: TimeInterval = 30 * 60
    /// From the start of an Apply or Restore review until it is applied or cancelled. The automatic
    /// re-apply is paused meanwhile, so the reviewed plan stays current.
    private var reviewing = false
    private var reportedKeepErrors = Set<String>()
    /// The icons chosen on the Launcher and the own icons asked back there, on their way to the apps, and what writes them.
    private var changes = IconQueue()
    private let writer: IconWriter
    /// What those under way have to know of each other. It lasts from the first of them until what came of the last one is told. The apps,
    /// the packs and the records are theirs meanwhile: whatever else changes these waits (afterChanges).
    private struct Changing {
        /// The pack the icons go into: the one in use as they began, then the one they were saved in. Its name, or that of the copy it gets.
        var pack: Pack
        let name: String
        /// That pack's ID where it was the one chosen in Manage Icons as they began.
        let chosen: String?
        /// The largest icon of the pack they were saved in.
        var largest: Int?
        /// The places that did not answer.
        var left = [AppCatalog.Place]()
    }
    private var changing: Changing?
    /// What goes on once they are done: an operation that holds the window meanwhile, or the end of BetterIcon.
    private var afterwards: (() -> Void)?, quitting: (() -> Void)?
    /// What the status line said of them last, where something went wrong: a look for apps and packs that ends next adds to it.
    private var changeProblem: String?
    /// How long a quit waits for them at most. The checks shorten it.
    static var quitAfter: TimeInterval = 10
    /// Copies that should carry BetterIcon's icon and do not: path to the reason, empty when macOS refused the change.
    /// They stay on the status line until they get their icon or are restored, or BetterIcon restarts.
    private var outstanding = [String: String]()
    /// Apps that got their icons back in the last two minutes. The Launcher updates apps one after another,
    /// and the status line names them together.
    private var recentlyKept = [(path: String, name: String, at: Date)]()
    /// New apps that got the applied pack in the last two minutes, named together in the same way.
    private var recentlyAdopted = [(path: String, name: String, at: Date)]()
    /// Native alerts shown so far. The checks confirm with it that putting icons back never interrupts.
    private(set) var alertsShown = 0
    /// Finds the installed apps beside everything else: a folder that does not answer keeps nobody from the window or from
    /// quitting.
    let search: AppSearch
    /// A refresh has begun: what it finds first is drawn anew, also when the apps are the same.
    private var drawAnew = false
    /// Look now or another apps folder, until what it found is told, and as long as a place has not answered.
    private struct Look {
        /// The apps there were before, by the names of their tiles. Nil while the first search went on: nobody knows of an app then
        /// whether it is new.
        let apps: [String]?
        /// The packs there were before. Nil where only apps are looked for, in this folder.
        let packs: [Pack]?, folder: String?
        /// The packs are being read again, and have been. Why they could not be.
        var reading = false, read = false, problem: String?
        /// What was told while a place had not answered yet. Its apps are counted once it does, while that still stands.
        var told: String?
    }
    private var look: Look?
    /// The names of the tiles as every place had last answered. What a place shows again that did not answer is not new.
    private var knownApps = [String]()
    /// Answers a quit that waited for BetterIcon to finish putting an icon back. The checks replace it.
    var terminateReply: (Bool) -> Void = { NSApp.reply(toApplicationShouldTerminate: $0) }
    /// Quits when the user does not want to start with new files in the place of damaged ones. The checks replace it.
    var quit: () -> Void = { NSApp.terminate(nil) }
    /// The saved preferences cannot be read. `prefs` are new ones then, not saved before `renewDamagedFiles`.
    private var damagedPreferences = false
    /// Opens BetterIcon at login, or nil where there is no such option: macOS 12 and fixture installations.
    let loginItem: LoginItem?
    /// What macOS last said about the login item.
    private var loginState: LoginItemState?
    /// What the user chose about opening at login, kept in choices.json, or nil before the first start of a version with
    /// the option.
    private var openAtLogin: Bool?
    /// Icons beyond ArtCraft, kept in choices.json: whether BetterIcon also changes the icons of apps the user added, and
    /// the names those apps were added under, which stay while it is off, and where the ones outside the folders BetterIcon
    /// looks in are.
    private(set) var beyondOn = false, beyondNames = [String](), beyondPlaces = [String]()
    /// What identifies those apps, as far as BetterIcon has seen them.
    private(set) var beyondApps = [AddedApp]()
    /// The added apps that the last look into every place did not find, by key. Settings says so.
    private var unfound = Set<String>()
    /// What an earlier version mixed up is being undone, or an app that left its place is being looked for: one such job at a
    /// time.
    private var settling = false
    /// The apps a pack has art for that the user answered "Not now" for or left unchecked, until BetterIcon quits: each by the
    /// letters of its name and its bundle ID.
    private var declinedBeyond = Set<String>()
    /// What the page shows in the place of the preview of a pack that has icons only for apps that are not added here.
    private var previewNote: String?
    /// The Apple event AppKit is handling, which says whether macOS opened BetterIcon at login.
    private let currentEvent: () -> NSAppleEventDescriptor?
    /// Whether macOS opened BetterIcon at login. It then starts in the menu bar without showing its window.
    private(set) var launchedAtLogin = false
    /// Downloads one pack and returns the pack list. The checks replace it, so no test needs the network.
    private let acquirePack: (String) throws -> [Pack]
    /// Removes the earlier downloads of a pack, once the list its update returned is in use, or with nil those of every
    /// pack, once after the start. The checks replace it.
    private let prunePack: (String?) throws -> Void
    /// How long after its start BetterIcon removes the downloads that earlier updates left behind, and how long it waits
    /// before it asks again while something else is under way. The checks shorten it.
    static var leftoverDelay: TimeInterval = 30
    /// Whether this start has asked for that removal.
    private var leftoversAsked = false
    /// The packs being downloaded now, each with the number of its downloads under way.
    private var downloadingIDs = [String: Int]()
    private let pruneQueue = DispatchQueue(label: "com.omegadarling.bettericon.prune-packs", qos: .utility)
    /// No saved preferences: a new installation, which offers once to download every pack.
    private let newInstallation: Bool
    private var downloadingPacks = false
    /// The progress of the downloads chosen in the offer, shown beside the latest news while they run.
    private var downloadProgress: String?
    /// How those downloads ended, shown until the user closes it.
    private var downloadSummary: String?
    /// The download size of each published pack, from the installer's catalog.
    private lazy var packSizes = PackSizes.load(install.resources)
    /// SHA-256 of artwork files the Launcher compares, remembered while each file stays the same.
    private var artDigests = [String: (stamp: String, digest: String)]()
    /// Several lookups at once, so a strip that has to come from GitHub never holds up one that is on the Mac. The page
    /// shows only the answer for the row the pointer is on.
    private let previewQueue: OperationQueue = {
        let queue = OperationQueue()
        queue.maxConcurrentOperationCount = 4
        queue.qualityOfService = .utility
        return queue
    }()
    private var fileSelection: Pack {
        packs.first { $0.id == prefs.fileSelected && $0.status != "Download" && $0.canFiles } ?? .defaults
    }
    let themes: Themes
    var prefs: Preferences
    /// What the lists show. With icons beyond ArtCraft off, an expanded pack is as one the user took off them: it is not
    /// offered or chosen, and one that is applied stays applied (builtins has it).
    private var packs: [Pack] { library.visible(builtins, expanded: beyondOn) }
    private var fallback: Pack { packs.first { $0.id == "Craft-Icons-Zach/Cardboard" && $0.status != "Download" } ?? .defaults }
    private var selected: Pack { packs.first { $0.id == prefs.selected && $0.status != "Download" && $0.canApps } ?? fallback }
    private var apps = [AppEntry]() { didSet { launched = AppCatalog.launchEntries(apps) } }
    /// Each of them once, as the Launcher has them.
    private var launched = [AppEntry]()
    /// The developer builds ArtCraft Launcher has installed, and its list's stamp when they were read.
    private(set) var devBuilds = [DevBuild]()
    private var devStamp: String?
    private var devIconsTaken = false
    /// Opens a developer build. The checks replace it, so that no check has macOS open an app.
    var openDevBuild: (DevBuild, @escaping (Error?) -> Void) -> Void = DeveloperBuilds.start
    /// Opens an app from the Launcher, or brings it forward when it runs. With `exact` another version of it that runs is not
    /// brought forward in its place (AppCatalog.opening). The checks replace it.
    var openApp: (URL, Bool, @escaping (Error?) -> Void) -> Void = { app, exact, done in
        let configuration = NSWorkspace.OpenConfiguration()
        configuration.allowsRunningApplicationSubstitution = !exact
        NSWorkspace.shared.openApplication(at: app, configuration: configuration) { _, error in done(error) }
    }
    private var maxSize = 1024
    /// The largest size was worked out while apps were missing. It is again once they are all found.
    private var rangeWaits = false
    /// The size of each app's original icon, by the app's path, measured once: NSWorkspace draws the icon to tell.
    private var originalSizes = [String: Int]()
    /// Until the first search for installed apps has finished, the empty Launcher says it is looking. The apps found so far
    /// show before that.
    private var appsSearched = false
    /// Whether one of the files chosen one by one has an icon of BetterIcon's to put back, nil where that can't be told, and when
    /// the records of them had last changed as that was looked up.
    private var filesLeft: (at: Date?, any: Bool?)?
    /// The apps whose own icon a tile's menu can put back, for these apps and as their records were then.
    private var restorable: (at: Date?, apps: [AppEntry], crafts: [String])?
    private var brandURLs = [String: String]()
    let scheme = ArtScheme()
    private(set) var web: WKWebView!
    private(set) var window: PopupWindow!
    private var item: NSStatusItem!, globalKey: GlobalKey?
    /// The menu bar icon. The checks take the icons of the apps they start out of the menu bar once they are done.
    var menuBarItem: NSStatusItem? { item }
    private var ready = false, working = false, modal = false, nativePanel = false
    /// The work under way only downloads or looks for something: meanwhile the Launcher can be reached, opens apps and closes, and
    /// a size that was on its way is taken.
    private var light = false
    /// Whether the window goes on, and is drawn anew as something changes. Work that changes icons holds it, and ends with a state of
    /// its own. Light work can take minutes, as a download does.
    private var goesOn: Bool { !working || light }
    private var trackingStatusMenu = false
    private var activeTab = PopupTab.launcher
    /// The tab the Settings page goes back to, while the menu's Settings item waits for the page to load.
    private var settingsOrigin: PopupTab?
    /// What a list of packs that was made again does not know any more.
    private static let relisted = " Packs you took off the list earlier can be in it again."
    /// What each menu bar menu item does, shown when the pointer rests on it.
    static let menuTips: [String: String] = [
        "Open BetterIcon": "Open the BetterIcon window.",
        "Open an app": "Open one of your apps.",
        "Manage Icons…": "Open the Manage Icons tab.",
        "Settings…": "Open at login, the Launcher shortcut, updates, looking for new apps and packs, and more.",
        "Exit BetterIcon": "Quit BetterIcon. Applied icons stay, but they are not put back after app updates until BetterIcon runs again.",
    ]
    private var status = "" { didSet { statusCount += 1 } }
    /// How often the status line was written, also with the same words. The page tells by it that something begun on the Launcher
    /// has a result.
    private var statusCount = 0, keyStatus = ""
    /// The pack open in the editor, the names of its items, their images, and the items the user cleared there.
    private var editing: Pack?, editingGroup = "apps", labels = [String: String](), files = [String: URL](), cleared = Set<String>()
    private var appearanceObserver: NSKeyValueObservation?
    private var voiceOverObserver: NSKeyValueObservation?
    private var displayedSize = NSSize.zero
    private let startHidden: Bool
    private static let projectURL = URL(string: "https://github.com/BinziiBinzet/bettericon-craft-apps")!
    /// The guide that Help opens, beside each gear and at the right of the Settings page's foot.
    static let helpURL = URL(string: "https://github.com/BinziiBinzet/bettericon-craft-apps/blob/main/docs/HELP.md")!
    private let openProjectURL: (URL) -> Bool
    private let presentWindow: (NSWindow) -> Void
    private var menuBlocks = [() -> Void]()
    let version: String
    /// `loginItem` nil picks the login item for the installation: the system's on macOS 13 and later, and none on macOS
    /// 12 or for a fixture. `.some(nil)` stands for a Mac without the option. `startedBefore` says whether an earlier
    /// start left its lock file, which main.swift creates before this runs; nil looks for that file now.
    init(_ install: Installation, hidden: Bool = false, presentWindow: @escaping (NSWindow) -> Void = {
        NSApp.activate(ignoringOtherApps: true)
        $0.makeKeyAndOrderFront(nil)
    }, openProjectURL: @escaping (URL) -> Bool = { NSWorkspace.shared.open($0) },
        loginItem: LoginItem?? = nil, acquirePack: ((String) throws -> [Pack])? = nil,
        currentEvent: @escaping () -> NSAppleEventDescriptor? = { NSAppleEventManager.shared().currentAppleEvent },
        startedBefore: Bool? = nil, prunePack: ((String?) throws -> Void)? = nil, refreshPackList: (() throws -> [Pack])? = nil,
        looksForPacks: Bool? = nil, releases: ReleaseSource?? = nil, updateInPlace: ((URL, AppUpdate) async throws -> Void)? = nil
    ) throws {
        self.install = install
        self.presentWindow = presentWindow
        self.openProjectURL = openProjectURL
        self.currentEvent = currentEvent
        startHidden = hidden
        if let loginItem {
            self.loginItem = loginItem
        } else if !install.fixture, #available(macOS 13, *) {
            self.loginItem = SystemLoginItem()
        } else {
            self.loginItem = nil
        }
        let info = try Data(
            contentsOf: install.resources.deletingLastPathComponent().appendingPathComponent("Info.plist"))
        let metadata = try PropertyListSerialization.propertyList(from: info, format: nil) as? [String: Any]
        guard let release = metadata?["CFBundleShortVersionString"] as? String else {
            throw Problem("Missing BetterIcon release version.")
        }
        version = release
        let preferencesFile = install.state.appendingPathComponent("preferences.json")
        // Saved preferences, or the lock file an earlier start left, mark an installation that an earlier version set up.
        // Versions before 1.28.0 saved preferences only once something was changed.
        let upgraded = fm.fileExists(atPath: preferencesFile.path)
            || (startedBefore ?? fm.fileExists(atPath: install.state.appendingPathComponent("launcher.lock").path))
        // Damaged files of BetterIcon's own do not end the start. Nothing is written before the user has answered.
        do { prefs = try saved(Preferences.self, at: preferencesFile, fallback: Preferences()) } catch {
            NSLog("BetterIcon could not read its preferences: %@", String(describing: error))
            prefs = .afterDamage
            damagedPreferences = true
        }
        let choices = Choices.load(install.state)
        openAtLogin = choices?.openAtLogin
        beyondOn = choices?.beyondArtCraft == true
        beyondNames = choices?.customApps ?? []
        beyondPlaces = choices?.customAppPlaces ?? []
        beyondApps = choices?.addedApps ?? []
        // Before anything reads the apps: the further apps of ArtCraft Launcher's catalog and of main's list, which the
        // helper is told too.
        Craft.useKnown(state: install.state, catalog: install.artcraftCatalog)
        library = try PackLibrary(install.state.appendingPathComponent("Packs"), recovering: true)
        icons = AppIcons(install.state.appendingPathComponent("App Icons"))
        keeper = IconKeeper(icons: icons, catalog: install.catalog)
        let catalog = install.catalog
        search = AppSearch { catalog.read($0, going: $1) }
        let published = try PublishedPacks(resources: install.resources, state: install.state)
        self.published = published
        writer = IconWriter(library: library, published: published, icons: icons, keeper: keeper, search: search)
        themes = try Themes(resources: install.resources)
        builtins = []
        let list = Later { Result { try published.list() } }, used = [prefs.selected, prefs.fileSelected, prefs.appliedPack]
        firstList = list
        DispatchQueue.global(qos: .userInitiated).async {
            // The window draws the packs in use first of all: their files are looked at here.
            for pack in (try? list.value.get()) ?? [] where used.contains(pack.id) { _ = pack.art.value }
        }
        self.looksForPacks = looksForPacks ?? !install.fixture
        self.refreshPackList = refreshPackList ?? { try published.list("refresh") }
        self.acquirePack = acquirePack ?? { [published] id in try published.list("acquire", id: id) }
        self.prunePack = prunePack ?? { [published] id in try published.prune(id) }
        library.formats = published.formats
        // A fixture asks only the feed its folder names in update-feed.txt, and without one nobody. The checks can say
        // the same with BETTERICON_UPDATE_FEED, which "none" turns off.
        let feed = ProcessInfo.processInfo.environment["BETTERICON_UPDATE_FEED"]
        if let releases { self.releases = releases }
        else if feed == "none" { self.releases = nil }
        else if install.fixture {
            let named = feed ?? (try? String(contentsOf: install.state.deletingLastPathComponent().appendingPathComponent("update-feed.txt"), encoding: .utf8))
            self.releases = named.flatMap { URL(string: $0.trimmingCharacters(in: .whitespacesAndNewlines)) }.flatMap { try? ReleaseFeed($0) }
        } else { self.releases = try? ReleaseFeed() }
        self.updateInPlace = updateInPlace
        replacesItself = updateInPlace != nil || UpdateInPlace.replaceable(Bundle.main.bundleURL)
        handover = UpdateHandover.take(install.state)
        // Earlier versions showed the chosen pack in the Launcher. Keep that look after an upgrade.
        // A new installation has applied nothing, so its Launcher starts from the original icons.
        if prefs.appliedPack == nil { prefs.appliedPack = upgraded ? prefs.selected : Pack.defaults.id }
        // Versions up to 1.41 did not note the pack files got last. It is the one of every folder they keep up to date, unless
        // files that were chosen by themselves may have another.
        if prefs.appliedFiles == nil, let packs = prefs.fileFolders.map({ Set($0.values) }), packs.count == 1,
            !AppIcons(install.state.appendingPathComponent("Project File Icons")).hasRecords
        {
            prefs.appliedFiles = packs.first
        }
        // A new installation offers once to download every pack. An upgraded one never does.
        newInstallation = !upgraded
        if newInstallation { prefs.offerPacks = true }
        super.init()
        search.found = { [weak self] first in self?.showApps(first: first) }
        search.told = { [weak self] _ in
            guard let self else { return }
            self.call("search", ["state": self.searchState()])
        }
    }
    /// Take the first list of packs into use. It is there by the time the window is made; before that, this waits for it.
    func takeFirstList() throws {
        builtins = try firstList.value.get()
        migratePackSelections()
    }

    deinit {
        packUpdateTimer?.invalidate()
        keepTimer?.invalidate()
    }

    private func migratePackSelections() {
        let renamed = builtins.filter { !$0.previousIDs.isEmpty }
        func current(_ id: String?) -> String? {
            id.flatMap { old in renamed.first { $0.previousIDs.contains(old) }?.id } ?? id
        }
        let before = [prefs.selected, prefs.appliedPack, prefs.fileSelected, prefs.appliedFiles]
        prefs.selected = current(prefs.selected) ?? prefs.selected
        prefs.appliedPack = current(prefs.appliedPack)
        prefs.fileSelected = current(prefs.fileSelected)
        prefs.appliedFiles = current(prefs.appliedFiles)
        // An app icon pack saved as the file choice by an earlier version gives way to the original file icons.
        if let id = prefs.fileSelected, packs.contains(where: { $0.id == id && !$0.canFiles }) {
            prefs.fileSelected = nil
        }
        if before != [prefs.selected, prefs.appliedPack, prefs.fileSelected, prefs.appliedFiles] {
            savePrefs(applied: { $0.appliedPack = current($0.appliedPack) })
        }
    }
    private(set) var keyFilter: Any?
    static func heldReturn(_ event: NSEvent) -> Bool { event.isARepeat && [36, 76].contains(event.keyCode) }
    func applicationDidFinishLaunching(_ notification: Notification) {
        // AppKit calls this while it handles the Apple event that opened BetterIcon.
        launchedAtLogin = LoginLaunch.detected(currentEvent())
        NSApp.setActivationPolicy(.accessory)
        // Return held down on Apply icons… would press the first button of each alert that opens then. It answers only what was
        // there as it was pressed.
        keyFilter = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { Self.heldReturn($0) ? nil : $0 }
        guard renewDamagedFiles() else {
            quit()
            return
        }
        // Of icon changes that BetterIcon was ended in.
        try? fm.removeItem(at: chosenIcons)
        let configuration = WKWebViewConfiguration()
        configuration.websiteDataStore = .nonPersistent()
        configuration.setURLSchemeHandler(scheme, forURLScheme: "bettericon-art")
        configuration.userContentController.add(self, name: "betterIcon")
        web = WKWebView(frame: .zero, configuration: configuration)
        web.navigationDelegate = self
        web.underPageBackgroundColor = .clear
        let preferred = prefs.windowSize(for: .launcher)
        let available = NSScreen.main?.visibleFrame.size ?? preferred
        let size = NSSize(width: min(preferred.width, available.width), height: min(preferred.height, available.height))
        window = PopupWindow(
            contentRect: NSRect(origin: .zero, size: size), styleMask: [.borderless, .resizable],
            backing: .buffered, defer: false)
        window.title = "BetterIcon for ArtCraft"
        window.identifier = .init("BetterIcon")
        window.isReleasedWhenClosed = false
        window.isOpaque = false
        window.backgroundColor = .clear
        window.hasShadow = true
        window.level = .floating
        window.collectionBehavior = [.moveToActiveSpace, .fullScreenAuxiliary]
        window.delegate = self
        let surface = PopupSurface(frame: NSRect(origin: .zero, size: size))
        surface.wantsLayer = true
        surface.layer?.cornerRadius = 32
        surface.layer?.masksToBounds = true
        surface.resized = { [weak self] in self?.rememberSize() }
        web.frame = surface.bounds
        web.autoresizingMask = [.width, .height]
        surface.addSubview(web)
        window.contentView = surface
        displayedSize = window.frame.size
        item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        if let button = item.button {
            button.target = self
            button.action = #selector(statusClick)
            button.sendAction(on: [.leftMouseUp, .rightMouseUp])
            button.toolTip = "BetterIcon for ArtCraft"
            button.setAccessibilityLabel("BetterIcon for ArtCraft")
        }
        if !install.fixture {
            globalKey = GlobalKey { [weak self] in self?.show(atCursor: true) }
            voiceOverObserver = NSWorkspace.shared.observe(\.isVoiceOverEnabled, options: [.new]) { [weak self] _, _ in
                DispatchQueue.main.async { self?.registerKey() }
            }
            registerKey()
        }
        style()
        DistributedNotificationCenter.default().addObserver(
            self, selector: #selector(otherInstance(_:)), name: install.notificationName, object: nil)
        appearanceObserver = NSApp.observe(\.effectiveAppearance, options: [.new]) { [weak self] _, _ in
            DispatchQueue.main.async {
                self?.style()
                if self?.goesOn == true { self?.render() }
            }
        }
        let html = install.resources.appendingPathComponent("Web/index.html")
        web.loadFileURL(html, allowingReadAccessTo: html.deletingLastPathComponent())
        do { try takeFirstList() } catch { endStart(error) }
        tellLeftOut(personal: true)
        // The first list there is has nothing new. What comes after it does, also with a new version of BetterIcon.
        if prefs.seenPacks == nil {
            let seen = Dictionary(builtins.map { ($0.id, $0.status == "Update available") }) { first, _ in first }
            prefs.seenPacks = seen
            _ = try? updatePreferences(install.state) { $0.seenPacks = seen }
        }
        noteUpdates()
        // The offer of a new installation waits in the window until it is answered.
        if newInstallation { savePrefs() }
        startOpenAtLogin()
        // Opened at login, BetterIcon waits in the menu bar. Opened by an update, it says how that went in Manage Icons.
        if !startHidden && !launchedAtLogin { handover == nil ? show() : show(tab: .manage) }
        lookAtDownloadsInUse()
        startKeepingIcons()
        if looksForPacks {
            let timer = Timer(timeInterval: 30 * 60, repeats: true) { [weak self] _ in self?.checkForPackUpdates() }
            packUpdateTimer = timer
            RunLoop.main.add(timer, forMode: .common)
            checkForPackUpdates()
        }
        startUpdateChecks()
        if handover == nil {
            let state = install.state, bundle = install.fixture ? nil : Bundle.main.bundleURL
            Task.detached(priority: .utility) { UpdateInPlace.clearLeftovers(state, beside: bundle) }
        }
        // Later, in the background: downloads that an update under an earlier version left behind are removed.
        DispatchQueue.main.asyncAfter(deadline: .now() + Self.leftoverDelay) { [weak self] in self?.removeLeftoverDownloads() }
    }
    /// A chosen pack that has lost artwork says so from the start, while the status line has nothing else to tell.
    private func tellLeftOut(personal: Bool) {
        for (pack, forFiles) in [(selected, false), (fileSelection, true)] where pack.personal == personal && status.isEmpty {
            guard let note = pack.leftOutNote(files: forFiles, formats: published.formats) else { continue }
            status = pack.title + ". " + note + (personal ? "" : " Choose the pack again while online to repair it.")
        }
    }
    /// Once at a start, off the main thread: whether the downloaded packs in use are still as they were published, the chosen
    /// ones, the applied one and those of the folders kept up to date. A file that is not counts as lost until it is repaired,
    /// so the icons made from it stay as they are. Only then do the folders get their first pass.
    private func lookAtDownloadsInUse() {
        let ids = Set([prefs.selected, prefs.fileSelected, prefs.appliedPack].compactMap { $0 } + (prefs.fileFolders ?? [:]).values)
        let used = packs.filter { ids.contains($0.id) && !$0.personal && !$0.isDefault && $0.status != "Download" }
        let begin = { [weak self] in
            self?.lookedAtDownloads = true
            self?.followPlaces()
            self?.keepFoldersUpToDate(rescan: .all)
        }
        guard !used.isEmpty else { return begin() }
        let published = self.published
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let damaged = used.flatMap(published.damaged)
            Artwork.noteDamage(damaged)
            DispatchQueue.main.async {
                if let self, !damaged.isEmpty, let rows = try? published.list() {
                    self.reread(damaged)
                    self.builtins = rows
                    self.tellLeftOut(personal: false)
                    if !self.working { self.render() }
                }
                begin()
            }
        }
    }
    /// Files of BetterIcon's own data that cannot be read: ask, also when BetterIcon starts hidden, as at login, whether to
    /// start with new ones, which keeps the damaged ones beside them under other names, or to quit and leave everything as
    /// it is. Whether BetterIcon starts.
    private func renewDamagedFiles() -> Bool {
        let packsDamaged = library.trouble == .damaged
        if damagedPreferences || packsDamaged {
            var names = [String](), lost = [String](), new = [String]()
            if damagedPreferences {
                names.append("preferences.json")
                lost.append("its settings")
                new.append("new settings")
            }
            if packsDamaged {
                names.append("library.json")
                lost.append("the list of your personal packs")
                new.append("a new list of your personal packs")
            }
            let one = names.count == 1
            var info = "The \(one ? "file" : "files") \(names.joined(separator: " and ")) in BetterIcon’s folder in Application Support "
                + "\(one ? "is" : "are") damaged. BetterIcon can start with \(new.joined(separator: " and ")), and keeps the damaged "
                + "\(one ? "file under another name" : "files under other names")."
            if packsDamaged {
                let packs = library.visible([]).filter(\.personal)
                info += packs.isEmpty ? "\n\nIt found no artwork of personal packs, so the list starts without any."
                    : "\n\nIt found the artwork of \(packs.count) personal \(packs.count == 1 ? "pack and puts it" : "packs and puts them") in the list."
                if packs.isEmpty {
                    if library.builtinsRelisted { info += " Packs you took off the list are listed again." }
                } else if library.mayRelist {
                    info += Self.relisted
                }
                if packs.contains(where: { $0.name.hasPrefix(PackLibrary.lostName) }) {
                    info += " A pack whose name is lost is called \(PackLibrary.lostName). Edit pack… gives it another."
                }
            }
            info += "\n\nThe icons on your apps and files stay as they are"
                + (damagedPreferences
                    ? ", and you can still restore the original ones. Until you apply a pack again, BetterIcon does not put icons back after app updates or keep folders up to date."
                    : ".")
            NSApp.activate(ignoringOtherApps: true)
            guard alert(
                "BetterIcon can’t read \(lost.joined(separator: " and "))", info,
                buttons: [damagedPreferences ? "Start with new settings" : "Start with a new list", "Quit"],
                tips: ["Keep what is damaged under another name and go on.", "Quit BetterIcon and leave every file as it is."]) == 0
            else { return false }
            do {
                var kept = [String]()
                if damagedPreferences {
                    kept.append(try withStateLock(install.state.appendingPathComponent("preferences.lock")) {
                        try replaceDamaged(install.state.appendingPathComponent("preferences.json"), with: prefs)
                    })
                    damagedPreferences = false
                }
                if packsDamaged, let name = try library.renew() { kept.append(name) }
                status = "BetterIcon started with \(new.joined(separator: " and ")). The damaged "
                    + (one ? "file is kept as \(kept[0])." : "files are kept as \(kept.joined(separator: " and ")).")
            } catch {
                alert("BetterIcon can’t start", "The new files couldn’t be saved. " + error.localizedDescription, buttons: ["Quit"])
                return false
            }
        }
        // Nothing to ask where nothing is lost. The status line tells.
        var news = [String]()
        if library.trouble == .missing {
            do {
                _ = try library.renew()
                news.append("The list of your personal packs was missing. BetterIcon made a new one from their artwork." + Self.relisted)
            } catch { NSLog("BetterIcon could not save a new list of personal packs: %@", error.localizedDescription) }
        }
        if Choices.unreadable(install.state), let kept = try? Choices.renew(install.state) {
            news.append("BetterIcon couldn’t read choices.json and made a new one. The damaged file is kept as \(kept).")
        }
        if !news.isEmpty { status = ((status.isEmpty ? [] : [status]) + news).joined(separator: " ") }
        return true
    }
    @objc private func otherInstance(_ note: Notification) {
        if note.object as? String == "show" {
            show()
            return
        }
        refresh()
    }
    func webView(
        _ webView: WKWebView, decidePolicyFor navigationAction: WKNavigationAction,
        decisionHandler: @escaping (WKNavigationActionPolicy) -> Void
    ) {
        if navigationAction.navigationType == .linkActivated,
            navigationAction.sourceFrame.isMainFrame, navigationAction.targetFrame?.isMainFrame == true,
            navigationAction.request.url == Self.projectURL
        {
            decisionHandler(.cancel)
            if !working && !modal && !nativePanel && !openProjectURL(Self.projectURL) {
                report("Could not open the BetterIcon project in your browser.")
            }
            return
        }
        let page = install.resources.appendingPathComponent("Web/index.html").standardizedFileURL
        decisionHandler(
            navigationAction.request.url?.standardizedFileURL == page
                && navigationAction.targetFrame?.isMainFrame == true ? .allow : .cancel)
    }
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        // macOS opening the login item while BetterIcon already runs is no request to show the window.
        if !LoginLaunch.detected(currentEvent()) { show() }
        return false
    }
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        // Before the window is there, only renewDamagedFiles can be asking, and nothing has begun.
        guard window != nil else { return .terminateNow }
        if (working || modal || nativePanel) && !closingForUpdate {
            show()
            return .terminateCancel
        }
        // While BetterIcon puts an icon back, it finishes the app it is working on first, so no app is left with a
        // half-written icon. The other apps wait for the next start. A few seconds at most.
        guard keeper.beginQuitting() || changing != nil else { return .terminateNow }
        var answered = false
        let reply = terminateReply
        let answer = {
            guard !answered else { return }
            answered = true
            reply(true)
        }
        // By the run loop: the main queue can stand still until macOS has its answer.
        func after(_ seconds: TimeInterval, _ then: @escaping () -> Void) {
            RunLoop.main.add(Timer(timeInterval: seconds, repeats: false) { _ in then() }, forMode: .common)
        }
        guard changing != nil else {
            keeper.whenIdle(answer)
            after(5, answer)
            return .terminateLater
        }
        // The icons that were chosen on the Launcher go onto their apps first, while the window is gone already. Where that takes long, no
        // further app begins, and the one that is being written has the rest of the time.
        window.orderOut(nil)
        NSStatusBar.system.removeStatusItem(item)
        quitting = answer
        after(Self.quitAfter * 0.8) {
            self.changes.drop()
            self.writer.end()
        }
        after(Self.quitAfter, answer)
        return .terminateLater
    }
    func windowShouldClose(_ sender: NSWindow) -> Bool {
        if !modal && goesOn { sender.orderOut(nil) }
        return false
    }
    func applicationDidResignActive(_ notification: Notification) {
        // While something is under way the window stays, and says what came of it until it was in front once more.
        guard !working else { return }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.18) { [weak self] in
            guard let self, !NSApp.isActive, !self.modal, !self.nativePanel, !self.trackingStatusMenu, !self.working,
                // macOS asks whether BetterIcon can open a folder in a window of its own, which takes the keyboard. The
                // window stays for that. It can still be closed.
                self.appsSearched,
                self.item.button?.window?.frame.contains(NSEvent.mouseLocation) != true
            else { return }
            self.window.orderOut(nil)
        }
    }
    func windowDidEndLiveResize(_ notification: Notification) { rememberSize() }
    private func rememberSize() {
        let size = window.frame.size
        guard window.isVisible, size != displayedSize else { return }
        prefs.setWindowSize(size, for: activeTab)
        fitAtDivider(activeTab)
        do { try updatePreferences(install.state) { $0.setWindowSize(size, for: activeTab) } }
        catch {
            status = "Could not save window size: " + error.localizedDescription
            call("showError", ["id": "status", "message": status])
        }
    }
    private var shortcutText: String { prefs.hotkey.displayText(registered: globalKey?.isRegistered ?? true) }
    private func registerKey() {
        guard let globalKey else { return }
        do {
            keyStatus = try globalKey.use(prefs.hotkey)
        } catch { keyStatus = error.localizedDescription }
        call("keyStatus", ["message": keyStatus, "shortcut": shortcutText])
    }
    private func savePrefs(
        adding: [String] = [], removing: [String] = [], applied: ((inout Preferences) -> Void)? = nil
    ) {
        do {
            let ui = prefs
            prefs = try updatePreferences(install.state) { stored in
                let defaults = stored.defaultPaths.union(adding).subtracting(removing)
                // The command line also applies icons. The stored record of the applied pack is the current one.
                var record = stored
                if record.appliedPack == nil { record.appliedPack = ui.appliedPack }
                applied?(&record)
                stored = ui
                stored.defaultPaths = defaults
                stored.appliedPack = record.appliedPack
                stored.appliedArt = record.appliedArt
                stored.appliedScopes = record.appliedScopes
                stored.appliedFolders = record.appliedFolders
                stored.appliedWithout = record.appliedWithout
                stored.restoring = record.restoring
                stored.restoredApps = record.restoredApps
            }
        } catch {
            status = "Could not save preferences: " + error.localizedDescription
            call("showError", ["id": "status", "message": status])
        }
    }
    private var dark: Bool {
        prefs.theme == "Dark"
            || (prefs.theme == "System"
                && NSApp.effectiveAppearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua)
    }
    /// The file of BetterIcon's own icon as it is chosen now.
    private var brandName: String { "betterIcon_icon_\(prefs.color)_\(prefs.variant == "auto" ? dark ? "dark" : "light" : prefs.variant).png" }
    private func style() {
        window.appearance = prefs.theme == "System" ? nil : NSAppearance(named: dark ? .darkAqua : .aqua)
        let folder = install.resources.appendingPathComponent("Brand"), name = brandName
        if let image = NSImage(contentsOf: folder.appendingPathComponent("32px/" + name)) {
            image.size = NSSize(width: 19, height: 19)
            image.isTemplate = false
            item.button?.image = image
        }
        // At its own size, a point for each of 1254 pixels, macOS would draw it for a tenth of a second and keep 48 MB of it.
        let icon = NSImage(contentsOf: folder.appendingPathComponent(name))
        icon?.size = NSSize(width: 128, height: 128)
        NSApp.applicationIconImage = icon
        // The app takes its colors from the chosen app icon.
        let surface = Themes.color(themes.colors(prefs.color, dark: dark)["surface"]) ?? .windowBackgroundColor
        window.contentView?.layer?.backgroundColor = surface.cgColor
    }
    private func apply(_ frame: NSRect, for tab: PopupTab) {
        activeTab = tab
        window.minSize = NSSize(width: min(tab.minimum.width, frame.width), height: min(tab.minimum.height, frame.height))
        window.setFrame(frame, display: true)
        displayedSize = window.frame.size
    }
    private func fitAtDivider(_ tab: PopupTab) {
        let divider = PopupWindow.divider(of: window.frame)
        let inside = NSPoint(x: divider.x, y: divider.y - 0.5)
        guard let screen = NSScreen.screens.first(where: { $0.frame.contains(inside) }) ?? window.screen ?? NSScreen.main else { return }
        apply(PopupWindow.anchored(size: prefs.windowSize(for: tab), reserving: prefs.windowSize(for: tab.other),
            at: divider, in: screen.visibleFrame), for: tab)
    }
    /// What the Launcher and the menu's launch list show: an app, or a developer build.
    private enum LaunchTile {
        case app(AppEntry)
        case build(DevBuild)
    }
    /// One of them, with what it is hidden and ordered by.
    private struct Tile {
        let what: LaunchTile
        /// Its name in the Launcher. A developer build is apart from its stable app.
        let name: String
        /// A key that no other tile has: where the app is.
        let own: String
        /// Where the app is, in a word or two, while another one has its name. Two such are different programs, since copies of
        /// one share a tile.
        let place: String?
        /// The name the user gave it in the Launcher, or nil.
        let given: String?
        /// What the page knows it by: its name, or its own key while another tile has that name.
        var key: String { place == nil ? name : own }
        /// What the status line calls it.
        var title: String {
            given ?? (name.hasPrefix("dev:") ? String(name.dropFirst(4)) + " (developer build)" : name + (place.map { " (\($0))" } ?? ""))
        }
        /// The app's own name, and the one the tile shows.
        var label: String {
            switch what {
            case .app(let app): return app.name
            case .build(let build): return build.name
            }
        }
        var shown: String { given ?? label }
        /// Where the app is, as far as its name doesn't say it: one the user gave tells it from the others by itself.
        var whereabouts: String? { given == nil ? place : nil }
        var leads: Bool {
            switch what {
            case .app(let app): return app.craft == Pack.lead
            case .build(let build): return build.craft == Pack.lead
            }
        }
        /// Whether one of these saved keys means it. A name means every tile that has it: one saved before another app came
        /// with the same name, or by an earlier version.
        func isNamed(in keys: Set<String>) -> Bool { keys.contains(name.lowercased()) || keys.contains(own.lowercased()) }
    }
    /// The apps in their order, each once, with each developer build where its name falls among them. A build of ArtCraft
    /// Launcher stays with it at the head. The others fall among the apps after it. Hidden apps leave: this is the menu's
    /// launch list, and the Launcher while its eye is closed.
    private func launchTiles() -> [Tile] {
        let gone = hiddenKeys()
        return orderedLaunchTiles().filter { !$0.isNamed(in: gone) }
    }
    private func hiddenKeys() -> Set<String> { Set((prefs.hiddenApps ?? []).map { $0.lowercased() }) }
    /// The tiles of an added app when it is hidden from the Launcher, or none.
    private func hiddenTiles(of key: String) -> [Tile] {
        let gone = hiddenKeys()
        guard !gone.isEmpty else { return [] }
        let mine = tiles(allLaunchTiles()).filter { if case .app(let app) = $0.what { return app.craft == key } else { return false } }
        return mine.allSatisfy { $0.isNamed(in: gone) } ? mine : []
    }
    /// Every tile in the user's order, the hidden ones too. An app the order does not name, such as one installed since,
    /// follows those it names, in its usual place among such.
    private func orderedLaunchTiles() -> [Tile] {
        let all = Self.byName(tiles(allLaunchTiles())), order = savedOrder(all)
        guard !order.isEmpty else { return all }
        var place: [String: Int] = [:]
        for (index, key) in order.enumerated() where place[key.lowercased()] == nil { place[key.lowercased()] = index }
        return all.enumerated()
            .sorted { a, b in
                let first = place[a.element.key.lowercased()] ?? Int.max
                let second = place[b.element.key.lowercased()] ?? Int.max
                return first != second ? first < second : a.offset < b.offset
            }
            .map(\.element)
    }
    /// The usual order, by the names the tiles show. ArtCraft Launcher leads.
    private static func byName(_ tiles: [Tile]) -> [Tile] {
        guard tiles.contains(where: { $0.given != nil }) else { return tiles }
        return tiles.enumerated()
            .sorted { a, b in
                if a.element.leads != b.element.leads { return a.element.leads }
                let order = a.element.shown.localizedCaseInsensitiveCompare(b.element.shown)
                return order == .orderedSame ? a.offset < b.offset : order == .orderedAscending
            }
            .map(\.element)
    }
    /// The saved order, each app in it by the key its tile has now: another app can have come with its name since, or left.
    /// One that 1.36 or earlier saved leaves out the apps that were hidden at the time: each takes its place after the app
    /// that usually comes before it, or the eye would show them all at the end. It is saved along with the next choice.
    private func savedOrder(_ usual: [Tile]) -> [String] {
        let saved = (prefs.appOrder ?? []).filter { !$0.isEmpty }, keys = Set(saved.map { $0.lowercased() })
        var order = [String](), named = Set<String>()
        for key in saved {
            let lower = key.lowercased()
            // A name stands for every tile that has it, but for those the order names by their own keys.
            let meant = usual.filter { $0.own.lowercased() == lower || ($0.name.lowercased() == lower && !keys.contains($0.own.lowercased())) }
            let known = !meant.isEmpty || usual.contains { $0.name.lowercased() == lower }
            for key in known ? meant.map(\.key) : [key] where named.insert(key.lowercased()).inserted { order.append(key) }
        }
        guard !order.isEmpty else { return order }
        let hidden = hiddenKeys()
        var before: String?
        for tile in usual {
            let lower = tile.key.lowercased()
            if tile.isNamed(in: hidden), named.insert(lower).inserted {
                order.insert(tile.key, at: before.flatMap { name in order.firstIndex { $0.lowercased() == name } }.map { $0 + 1 } ?? 0)
            }
            if named.contains(lower) { before = lower }
        }
        return order
    }
    /// The whole order, after the apps that are shown changed places among themselves. An app that is hidden, or not
    /// installed at the moment, keeps its own place: with B hidden in A B C D, moving D in front of A gives D B A C.
    static func placeShown(_ whole: [String], _ shown: [String]) -> [String] {
        var seen = Set<String>(), next = shown.filter { seen.insert($0.lowercased()).inserted }[...]
        let places = Set(next.map { $0.lowercased() })
        var done = Set<String>()
        return whole.filter { !$0.isEmpty && done.insert($0.lowercased()).inserted }.map { key in
            guard places.contains(key.lowercased()), let first = next.first else { return key }
            next = next.dropFirst()
            return first
        }
    }
    /// The tiles with what each is known by. Where two apps have one name, each goes by where it is.
    private func tiles(_ all: [LaunchTile]) -> [Tile] {
        func name(_ app: AppEntry) -> String { app.name.trimmingCharacters(in: .whitespaces) }
        var named = [String: [URL]]()
        for case .app(let app) in all { named[name(app).lowercased(), default: []].append(app.url) }
        let names = givenNames()
        func tile(_ what: LaunchTile, _ name: String, _ own: String, _ place: String?) -> Tile {
            Tile(what: what, name: name, own: own, place: place, given: names[own.lowercased()]?.name ?? names[name.lowercased()]?.name)
        }
        return all.map { what in
            switch what {
            case .app(let app):
                let twins = named[name(app).lowercased()] ?? []
                return tile(what, name(app), "at:" + app.url.path, twins.count > 1 ? Self.folder(of: app.url, beside: twins) : nil)
            case .build(let build):
                let key = "dev:" + build.name.trimmingCharacters(in: .whitespaces)
                return tile(what, key, key, nil)
            }
        }
    }
    /// The names the user gave, by the keys their tiles had then, in small letters.
    private func givenNames() -> [String: (key: String, name: String)] {
        var names = [String: (key: String, name: String)]()
        for (key, typed) in prefs.launcherNames ?? [:] { if let name = Self.nameTyped(typed) { names[key.lowercased()] = (key, name) } }
        return names
    }
    /// What was typed as a name of one line, or nil for none.
    static func nameTyped(_ text: String) -> String? {
        let plain = String(String.UnicodeScalarView(text.unicodeScalars.map { $0.properties.generalCategory == .control ? " " : $0 }))
        let name = plain.split(whereSeparator: \.isWhitespace).joined(separator: " ").prefix(60).trimmingCharacters(in: .whitespaces)
        return name.isEmpty ? nil : name
    }
    /// The page's dialog for the name of one tile.
    private func openRename(_ key: String) {
        guard let tile = orderedLaunchTiles().first(where: { $0.key.lowercased() == key.lowercased() }) else { return }
        modal = true
        call("rename", ["info": ["key": tile.key, "own": tile.label, "name": tile.shown]])
    }
    /// Nothing, and the app's own name, take back the one the user gave.
    private func nameApp(_ key: String, _ typed: String) {
        defer { call("doneDialog", ["id": "rename"]) }
        let tiles = orderedLaunchTiles()
        guard let tile = tiles.first(where: { $0.key.lowercased() == key.lowercased() }) else { return }
        var name = Self.nameTyped(typed)
        if name == Self.nameTyped(tile.label) { name = nil }
        guard name != tile.given else { return }
        // Each tile's name goes under the key the tile has now. One saved for a name can be that of two apps by now, and only one of
        // them is renamed here.
        var names = givenNames()
        for other in tiles { for old in [other.name, other.own] { names[old.lowercased()] = nil } }
        for other in tiles where other.given != nil { names[other.key.lowercased()] = (other.key, other.shown) }
        names[tile.key.lowercased()] = name.map { (tile.key, $0) }
        prefs.launcherNames = Dictionary(uniqueKeysWithValues: names.values.map { ($0.key, $0.name) })
        status = name.map { "\(tile.title) is now called \($0) in the Launcher." }
            ?? "\(tile.title) is called \(Self.title(of: key, among: self.tiles(allLaunchTiles()))) again."
        savePrefs()
        render()
    }
    /// Where an app is, in a word or two: the name of its folder, or the folder's path where another of these is in one of that
    /// name.
    static func folder(of app: URL, beside others: [URL]) -> String {
        let folder = app.deletingLastPathComponent()
        let namesake = others.map { $0.deletingLastPathComponent() }.contains { $0.path != folder.path && $0.lastPathComponent == folder.lastPathComponent }
        return namesake ? (folder.path as NSString).abbreviatingWithTildeInPath : folder.lastPathComponent
    }
    /// What the status line calls the tile with this key, also one that has left since.
    private static func title(of key: String, among tiles: [Tile]) -> String {
        if let tile = tiles.first(where: { $0.key.lowercased() == key.lowercased() }) { return tile.title }
        if key.hasPrefix("at:") { return URL(fileURLWithPath: String(key.dropFirst(3)), isDirectory: true).deletingPathExtension().lastPathComponent }
        return key.hasPrefix("dev:") ? String(key.dropFirst(4)) + " (developer build)" : key
    }
    private func hideApp(_ key: String) {
        guard !key.isEmpty else { return }
        // Where there is an order of the user's own, it names every app: this one keeps the place it has now.
        let tiles = orderedLaunchTiles()
        if !(prefs.appOrder ?? []).isEmpty { prefs.appOrder = Self.placeShown(savedOrder(tiles) + tiles.map(\.key), []) }
        var hidden = prefs.hiddenApps ?? []
        if !hidden.contains(where: { $0.lowercased() == key.lowercased() }) { hidden.append(key) }
        prefs.hiddenApps = hidden
        status = Self.title(of: key, among: tiles) + " is hidden from the Launcher. The eye beside Settings still shows it."
        savePrefs()
        render()
    }
    /// One hidden app back in the Launcher.
    private func showApp(_ key: String) {
        guard !key.isEmpty else { return }
        let hidden = prefs.hiddenApps ?? [], tiles = orderedLaunchTiles()
        let tile = tiles.first { $0.key.lowercased() == key.lowercased() }
        let mine = Set([key, tile?.name ?? key, tile?.own ?? key].map { $0.lowercased() })
        var kept = hidden.filter { !mine.contains($0.lowercased()) }
        guard kept.count != hidden.count else { return }
        // Hidden by a name that others have too: those stay hidden, each by its own key.
        if let tile, hidden.contains(where: { $0.lowercased() == tile.name.lowercased() }) {
            for other in tiles where other.own != tile.own && other.name.lowercased() == tile.name.lowercased() && !kept.contains(other.own) {
                kept.append(other.own)
            }
        }
        // An order that 1.36 or earlier saved leaves the hidden apps out. They come back at the places the eye shows.
        if !(prefs.appOrder ?? []).isEmpty { prefs.appOrder = Self.placeShown(savedOrder(tiles) + tiles.map(\.key), []) }
        prefs.hiddenApps = kept
        status = Self.title(of: key, among: tiles) + " is back in the Launcher."
        savePrefs()
        render()
    }
    /// The page sends the apps it shows, in their new order. The hidden ones keep their places among them.
    private func orderApps(_ keys: [String]) {
        let tiles = orderedLaunchTiles()
        let keys = Self.placeShown(savedOrder(tiles) + tiles.map(\.key), keys.filter { !$0.isEmpty })
        guard !keys.isEmpty, keys != (prefs.appOrder ?? []) else { return }
        prefs.appOrder = keys
        status = "The Launcher keeps your order. Settings resets it."
        savePrefs()
        render()
    }
    private func resetOrder() {
        guard !(prefs.appOrder ?? []).isEmpty else { return }
        prefs.appOrder = []
        status = "The Launcher's apps are back in their usual order."
        savePrefs()
        render()
    }
    /// Every tile in the usual order, the hidden ones too.
    private func allLaunchTiles() -> [LaunchTile] {
        var tiles = launched.map { LaunchTile.app($0) }
        func follows(_ name: String, _ other: String) -> Bool {
            name.localizedCaseInsensitiveCompare(other) == .orderedDescending
        }
        func label(_ tile: LaunchTile) -> (craft: String, name: String) {
            switch tile {
            case .app(let app): return (app.craft, app.name)
            case .build(let build): return (build.craft, build.name)
            }
        }
        for build in (devBuildsShown ? devBuilds : []).sorted(by: { follows($1.name, $0.name) }) {
            let leads = build.craft == Pack.lead
            let later = tiles.firstIndex { tile in
                let other = label(tile)
                let after = follows(other.name, build.name)
                return other.craft == Pack.lead ? leads && after : leads || after
            }
            tiles.insert(.build(build), at: later ?? tiles.count)
        }
        return tiles
    }
    private func readDevBuilds() {
        devStamp = DeveloperBuilds.stamp(install.developerBuilds)
        devBuilds = DeveloperBuilds.find(install.developerBuilds)
    }
    /// ArtCraft Launcher installs, updates and removes developer builds at any time. Before the window or the menu
    /// opens, its list is looked at again, and the Launcher follows what it holds now.
    private func showCurrentDevBuilds() {
        guard DeveloperBuilds.stamp(install.developerBuilds) != devStamp else { return }
        readDevBuilds()
        // A build the launcher replaced may carry another icon under the same name.
        scheme.reset()
        render()
    }
    /// Versions before this one took a developer build that was open or in the Dock for an app, and gave it the applied
    /// pack's icon. A file added to the app breaks the signature ArtCraft Launcher checks, so the launcher no longer
    /// opens that build. Where BetterIcon still holds its record of such an icon, the build gets its own icon back.
    private func takeIconsOffDevBuilds() {
        let store = icons
        let held = devBuilds.flatMap { [$0.bundle, $0.opened] }.filter { store.hasRecord($0.standardizedFileURL.path) }
        // Tried once while BetterIcon runs: where macOS refuses the change, asking again each time would only repeat it.
        guard !held.isEmpty, !devIconsTaken else { return }
        devIconsTaken = true
        DispatchQueue.global(qos: .utility).async {
            // A catalog that does not know the launcher's folder still takes such an app for an entry, as before.
            let entries = Set(held.map(\.standardizedFileURL)).compactMap { AppCatalog(locations: []).app(at: $0) }
            let plan = store.review(apps: entries, pack: .defaults, scope: nil, restore: true)
            _ = try? store.perform(plan, apps: entries, pack: .defaults, wait: 30)
        }
    }
    /// The pill on developer builds is on until it is turned off.
    private var devTagShown: Bool { prefs.devTag != false }
    /// Developer builds are in the Launcher until they are hidden.
    private var devBuildsShown: Bool { prefs.devBuilds != false }
    private func toggleDevBuilds() {
        prefs.devBuilds = !devBuildsShown
        status = devBuildsShown ? "Developer builds are shown in the Launcher." : "Developer builds are hidden from the Launcher."
        savePrefs()
        render()
    }
    private func toggleDevTag() {
        prefs.devTag = !devTagShown
        status = devTagShown ? "Developer builds show the dev tag." : "Developer builds show no dev tag."
        savePrefs()
        render()
    }
    /// From the menu bar menu: the Settings page, which the page shows in place of the tabs at the size of Manage Icons.
    /// Back returns to the tab the window showed, or to the Launcher when the window was closed.
    private func showSettings() {
        let origin = window.isVisible ? activeTab : .launcher
        if window.isVisible && activeTab == .manage && !modal && !nativePanel {
            // Already at the size of Manage Icons: the window stays where it is, and a Settings page that is open keeps
            // the tab it goes back to.
            followLoginItem()
            showCurrentDevBuilds()
            presentWindow(window)
        } else {
            show(tab: .manage)
        }
        // Before the page has loaded, the request waits for it.
        if ready { call("settings", ["from": origin.rawValue]) } else { settingsOrigin = origin }
    }
    func show(atCursor: Bool = false, tab: PopupTab = .launcher) {
        guard window != nil, quitting == nil else { return }
        // The login item can be changed in System Settings while BetterIcon runs.
        followLoginItem()
        showCurrentDevBuilds()
        if modal || nativePanel {
            presentWindow(window)
            return
        }
        let mouse = NSEvent.mouseLocation
        let buttonFrame = item.button?.window?.frame
        let screen =
            (atCursor ? NSScreen.screens.first { $0.frame.contains(mouse) } : item.button?.window?.screen)
            ?? NSScreen.main
        guard let bounds = screen?.visibleFrame else { return }
        let point =
            atCursor
            ? mouse
            : NSPoint(x: buttonFrame?.midX ?? bounds.midX, y: min(buttonFrame?.minY ?? bounds.maxY, bounds.maxY))
        if window.isVisible && !atCursor && tab != activeTab {
            fitAtDivider(tab)
        } else {
            apply(PopupWindow.placed(size: prefs.windowSize(for: tab), reserving: prefs.windowSize(for: tab.other),
                around: point, in: bounds, belowMenu: !atCursor), for: tab)
        }
        presentWindow(window)
        window.makeFirstResponder(web)
        call("reset", ["pageName": tab.rawValue])
    }
    @objc private func statusClick() {
        if NSApp.currentEvent?.type == .rightMouseUp
            || NSApp.currentEvent?.modifierFlags.contains(.control) == true
        {
            statusMenu()
            return
        }
        if window.isVisible && goesOn && !modal && !nativePanel { window.orderOut(nil) }
        else { show(tab: prefs.largerTab) }
    }
    private func call(_ fn: String, _ args: [String: Any] = [:]) {
        guard ready else { return }
        let order: [String: [String]] = [
            "update": ["next"], "reset": ["pageName"], "tab": ["name"], "busy": ["message", "light"], "editor": ["info"],
            "assignment": ["craft", "name"], "hotkey": ["info"], "keyStatus": ["message", "shortcut"], "doneDialog": ["id"],
            "showError": ["id", "message"], "packPreview": ["id", "token", "url"], "settings": ["from"], "updateDialog": ["state"],
            "search": ["state"], "rename": ["info"],
        ]
        // As text with sorted keys: a dictionary gives its keys in another order each time, and the page would take a state for new.
        guard let keys = order[fn], let text = try? JSONSerialization.data(withJSONObject: keys.map { args[$0] ?? NSNull() }, options: [.sortedKeys])
        else { return }
        web.callAsyncJavaScript(
            "window.betterIcon." + fn + "(...JSON.parse(text))", arguments: ["text": String(decoding: text, as: UTF8.self)], in: nil,
            in: .page
        ) { result in
            if case .failure(let e) = result { NSLog("BetterIcon interface: %@", e.localizedDescription) }
        }
    }
    /// known: the largest of the chosen pack's icons, when the work that checked them measured it already.
    private func rangeForSelection(largest known: Int? = nil) {
        let largest = known ?? selected.icons.values.map(Artwork.dimension).max() ?? 0
        let originals = apps.map { app -> Int in
            if let known = originalSizes[app.url.path] { return known }
            let size = icons.defaultPreview(app).map(Artwork.dimension)
                ?? NSWorkspace.shared.icon(forFile: app.url.path).representations.map(\.pixelsWide).max() ?? 0
            originalSizes[app.url.path] = size
            return size
        }.max() ?? 0
        let range = max(48, largest, originals)
        // An app that has not been found yet can have a larger icon: until then no size gets smaller, or the next change
        // would save it so.
        rangeWaits = !search.result.missing.isEmpty
        maxSize = min(4096, rangeWaits ? max(range, maxSize, prefs.size) : range)
        prefs.size = min(maxSize, max(24, prefs.size))
    }
    private func render() {
        guard ready else { return }
        let packs = self.packs, pack = selected
        func original(_ app: AppEntry) -> String {
            if let saved = icons.defaultPreview(app) { return scheme.link(saved) }
            return scheme.link(app.url, system: true)
        }
        // The Launcher shows the pack that was last applied, never the one being browsed.
        // The artwork recorded at Apply stays in use after the pack is edited, updated or removed.
        let appliedDefault = prefs.appliedPack == Pack.defaults.id
        let applied = (packs + builtins).first { $0.id == prefs.appliedPack && $0.status != "Download" }
        func appliedFile(_ craft: String) -> URL? {
            if let file = prefs.appliedArt?[craft].map({ URL(fileURLWithPath: $0) }), Artwork.usable(file) { return file }
            return applied?.icons[craft]
        }
        /// The artwork that ArtCraft's apps show, by their keys. ArtCraft Launcher gets it as well.
        var shown = [String: URL]()
        func link(_ art: URL, _ app: AppEntry) -> String {
            shown[app.craft] = shown[app.craft] ?? art
            return scheme.link(art)
        }
        // The apps' records are read side by side: with many apps that is most of the work here.
        let given = Dictionary(zip(apps, together(apps, icons.launcherArt))) { first, _ in first }
        func current(_ app: AppEntry) -> String {
            // With no pack applied, as after the preferences were lost, an app can still carry the artwork it was given.
            if (appliedDefault && !icons.keepsIcon(app)) || prefs.defaultPaths.contains(app.url.path) { return original(app) }
            switch given[app] ?? nil {
            case .own?:
                // A copy still waiting for its icon, because an update dropped it or macOS refused the change, shows the
                // icon it has, and so does a copy that carries an icon of the user's own.
                return scheme.link(app.url, system: true)
            case .kept(let id, let file)?:
                // Each copy shows the artwork BetterIcon put on it. The artwork applied last keeps the pack's own file,
                // as Manage Icons shows it.
                if let art = appliedFile(app.craft), artDigest(art) == id { return link(art, app) }
                return file.map { link($0, app) } ?? scheme.link(app.url, system: true)
            case nil:
                // A custom icon BetterIcon holds no record of, such as one a new app arrived with, is the user's.
                if icons.carriesOwnIcon(app) { return scheme.link(app.url, system: true) }
            }
            return appliedFile(app.craft).map { link($0, app) } ?? original(app)
        }
        /// What a tile shows while an icon change of its app is on the way: that icon already.
        func coming(_ craft: String, _ copy: String?, own: () -> String) -> String? {
            guard let change = changes.shown(craft), copy.map({ change.copies?.contains($0) == true }) != false else { return nil }
            return change.image.map { scheme.link($0) } ?? own()
        }
        // A developer build looks like its app: the applied pack's artwork for it, or its own icon with the original
        // icons, while every copy of the stable app keeps its original icon, or when the pack has no art for the app.
        func developerArt(_ build: DevBuild) -> String {
            let stable = apps.filter { $0.craft == build.craft }
            let kept = !stable.isEmpty && stable.allSatisfy { prefs.defaultPaths.contains($0.url.path) }
            let own = { self.scheme.link(build.bundle, system: true) }
            if let coming = coming(build.craft, nil, own: own) { return coming }
            if !appliedDefault, !build.craft.isEmpty, !kept, let art = appliedFile(build.craft) { return scheme.link(art) }
            return own()
        }
        // Every tile, in the user's order. The page shows the hidden ones, faintly, while the Launcher's eye is open.
        let gone = hiddenKeys()
        let tiles: [[String: Any]] = orderedLaunchTiles().map { tile in
            let hidden = tile.isNamed(in: gone)
            // The app's own name stands beside the one the user gave it.
            let both = tile.given.map { $0 + " (" + tile.label + ")" } ?? tile.label
            switch tile.what {
            case .app(let app):
                var item: [String: Any] = [
                    "id": app.url.path, "name": tile.shown, "craft": app.craft, "hint": both + "\n" + app.url.path,
                    "image": coming(app.craft, app.url.path) { original(app) } ?? current(app), "key": tile.key, "hidden": hidden,
                ]
                if tile.given != nil { item["own"] = tile.label }
                // An app the user added: its menu puts its own icon back, and takes it out of BetterIcon.
                if Craft.isCustom(app.craft) { item["added"] = true }
                // Another app has its name: where this one is tells them apart.
                if let place = tile.whereabouts { item["where"] = place }
                return item
            case .build(let build):
                var item: [String: Any] = [
                    "id": build.tileID, "name": tile.shown, "craft": build.craft, "dev": true, "key": tile.key,
                    "hint": both + "\nDeveloper build " + build.version, "image": developerArt(build), "hidden": hidden,
                ]
                if tile.given != nil { item["own"] = tile.label }
                return item
            }
        }
        // ArtCraft Launcher gets the icons once the apps have them.
        if changing == nil { giveLauncherIcons(shown, applied: appliedDefault ? { _ in nil } : appliedFile) }
        var preview: [[String: String]] = []
        if pack.isDefault {
            var seen = Set<String>()
            for app in apps where seen.insert(app.craft).inserted {
                preview.append(["id": app.craft, "name": Craft.displayName(app.craft), "craft": app.craft, "image": original(app)])
            }
        } else {
            preview = pack.icons.map {
                ["id": $0.key, "name": Craft.customTitle($0.key) ?? Craft.displayName($0.key), "craft": $0.key, "image": scheme.link($0.value)]
            }
        }
        for color in Themes.styles {
            for v in ["dark", "light"] {
                let key = color + "_" + v
                brandURLs[key] = scheme.link(
                    install.resources.appendingPathComponent("Brand/32px/betterIcon_icon_" + key + ".png"))
            }
        }
        var settings = (try? JSONSerialization.jsonObject(with: JSONEncoder().encode(prefs))) as? [String: Any] ?? [:]
        settings["footerSize"] = prefs.footerSize.map(Preferences.footer)
        let filePack = fileSelection
        let filePreview = published.fileTiles(filePack).map {
            ["name": $0.name, "hint": $0.hint, "image": scheme.link($0.art)]
        }
        // ArtCraft Launcher leads the pack's icons when the pack draws it.
        let previewed: [[String: Any]] = preview.sorted {
            let first = $0["craft"] == Pack.lead, second = $1["craft"] == Pack.lead
            return first != second ? first : ($0["name"] ?? "") < ($1["name"] ?? "")
        }.map { tile in
            var item: [String: Any] = tile
            if Craft.isCustom(tile["craft"] ?? "") { item["added"] = true }
            return item
        }
        let used = inUse()
        var state: [String: Any] = [
            "apps": tiles, "preview": previewed,
            "packs": packs.map { isFresh($0) ? $0.model.merging(["fresh": true]) { _, new in new } : $0.model }, "filePack": filePack.model,
            "applied": ["apps": used.apps.pack as Any? ?? NSNull(), "files": used.files.pack as Any? ?? NSNull()],
            "canRestore": ["apps": used.apps.left, "files": used.files.left, "crafts": restorableCrafts()] as [String: Any],
            "fileCount": published.fileArt(filePack).count, "filePreview": filePreview,
            "fileFolders": (prefs.fileFolders ?? [:]).keys.sorted(),
            "pack": pack.model, "theme": themes.colors(prefs.color, dark: dark),
            "prefs": settings, "maxSize": maxSize, "dark": dark, "brands": brandURLs, "version": version,
            "iconSteps": ArtScheme.steps(upTo: min(4096, Int((Double(maxSize) * window.backingScaleFactor).rounded(.up)))),
            "status": shownStatus, "statusLine": status, "statusCount": statusCount, "work": work, "looking": lookingNow,
            "brand": scheme.link(install.resources.appendingPathComponent("Brand/" + brandName)),
            "shortcut": shortcutText, "projectURL": Self.projectURL.absoluteString,
        ]
        // What the Settings page shows: how many apps and packs there are, the published packs the user took off the lists, the
        // two developer build switches while a developer build is installed, and the row for another apps folder, which a
        // fixture installation leaves out.
        var page: [String: Any] = [
            "apps": launched.count, "packs": packs.filter { !$0.isDefault }.count,
            "removedPacks": library.removed(builtins, expanded: beyondOn),
        ]
        if !devBuilds.isEmpty { page["devBuilds"] = ["shown": devBuildsShown, "tag": devTagShown] }
        page["ordered"] = !(prefs.appOrder ?? []).isEmpty
        if !install.fixture {
            page["folder"] = ["name": "Another apps folder", "hint": "Also look for apps in a folder you choose."]
        }
        // Icons beyond ArtCraft: the switch, and while it is on the apps the user added, each with Remove….
        page["beyond"] = [
            "on": beyondOn, "apps": Craft.custom.map { app in
                ["key": app.key, "name": (Craft.customTitle(app.key) ?? app.name) + (unfound.contains(app.key) ? " (not found)" : "")]
            }, "none": "None yet.",
        ] as [String: Any]
        // The Settings row of BetterIcon's own updates, and Update available beside the version.
        page["updates"] = updateSettings()
        state["settings"] = page
        state["appUpdate"] = ["offered": updateReady && !updateSkipped,
            "tip": String(format: UpdateTexts.tip, appUpdate?.version.description ?? "")]
        // With every app hidden the page says how the eye shows them.
        if !appsSearched { state["emptyMessage"] = Self.finding }
        state["search"] = searchState()
        // The Open at login switch shows what macOS says, and is left out where there is no such option. While macOS waits
        // for the user to allow it, a note under the tabs, which both tabs show, says where.
        if loginItem != nil {
            state["loginItem"] = [
                "on": loginState == .enabled, "waiting": loginState == .requiresApproval, "pane": LoginItems.pane,
            ]
        }
        // The count line when the file type pack also draws file types outside the list. The page shows it when present.
        if let summary = published.fileSummary(filePack) { state["fileSummary"] = summary }
        // A pack that draws nothing here says what it has, and whether Apply icons can offer to add an app for it.
        let others = previewed.isEmpty ? otherApps(pack) : nil
        previewNote = others.map { "It " + $0.text }
        if let previewNote { state["previewNote"] = previewNote }
        state["applyOffers"] = others?.canAdd == true
        if let offer = downloadOffer() { state["downloadOffer"] = offer }
        // The downloads chosen in the offer: their progress, then how they ended, until the user closes it.
        if let line = downloadProgress ?? downloadSummary {
            state["downloads"] = ["line": line, "done": downloadProgress == nil]
        }
        call("update", ["next": state])
    }
    private var givingIcons: DispatchWorkItem?
    private static let launcherQueue = DispatchQueue(label: "com.omegadarling.bettericon.launcher-icons", qos: .utility)
    /// ArtCraft Launcher gets the icons of its apps a moment after the last change here (LauncherIcons). An app that isn't on this Mac has
    /// the applied pack's there, as it gets it here once it is installed.
    private func giveLauncherIcons(_ shown: [String: URL], applied: @escaping (String) -> URL?) {
        givingIcons?.cancel()
        let work = DispatchWorkItem { [weak self] in
            guard let self else { return }
            self.givingIcons = nil
            guard self.appsSearched else { return }
            let kept = self.prefs.defaultPaths.map { URL(fileURLWithPath: $0).deletingPathExtension().lastPathComponent }
            var icons = [String: (art: URL, digest: String)]()
            for craft in Craft.names {
                let name = Craft.displayName(craft), absent = !kept.contains(name) && !self.apps.contains { $0.craft == craft }
                if let art = shown[craft] ?? (absent ? applied(craft) : nil), let digest = self.artDigest(art) { icons[LauncherIcons.id(name)] = (art, digest) }
            }
            let launcher = self.install.launcherIcons
            Self.launcherQueue.async { launcher.give(icons) }
        }
        givingIcons = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 2, execute: work)
    }
    /// The pack last applied on each side, by the ID its row has now: the default pack's while the original icons are in use, and
    /// nil where that is not known. `left`: BetterIcon has changed icons there that it can put back, or a pack counts as in use.
    private func inUse() -> (apps: (pack: String?, left: Bool), files: (pack: String?, left: Bool)) {
        let apps: (String?, Bool), files: (String?, Bool)
        // An Apply also records the artwork. A pack without it is the chosen one, which the Launcher shows after an upgrade.
        if let pack = prefs.appliedPack, pack != Pack.defaults.id, prefs.appliedArt != nil { apps = (pack, true) } else {
            let left = appIconsLeft()
            apps = (left.any ? nil : Pack.defaults.id, left.now)
        }
        if let pack = prefs.appliedFiles, pack != Pack.defaults.id { files = (pack, true) } else {
            files = fileIconsLeft() == false ? (Pack.defaults.id, prefs.filePlaces != nil) : (nil, true)
        }
        return (apps, files)
    }
    /// The apps whose own icon a tile's menu can put back. The window asks this with each of its states, so the records are read once
    /// for each change of them or of the apps. The icon changes that are on the way count as done.
    private func restorableCrafts() -> [String] {
        let at = icons.recordsChanged
        if restorable?.at != at || restorable?.apps != apps { restorable = (at, apps, Set(apps.filter(icons.canRestore).map(\.craft)).sorted()) }
        let crafts = restorable?.crafts ?? [], coming = changes.restores
        return coming.isEmpty ? crafts : Set(crafts).union(coming.keys).filter { coming[$0] != true }.sorted()
    }
    /// Whether an app has an icon of BetterIcon's, and whether it can be put back now. An app that is none of BetterIcon's can have
    /// one all the same.
    private func appIconsLeft() -> (any: Bool, now: Bool) {
        guard icons.hasRecords else { return (false, false) }
        let known = Set(apps.map(\.url.path))
        let others = search.result.bundles.filter { !known.contains($0.path) && icons.hasRecord($0.path) }.compactMap { AppCatalog.entry(of: $0) }
        return icons.left(on: apps + others)
    }
    /// The same for files: those in the places BetterIcon has noted, and the ones that were chosen by themselves. Nil where it can't
    /// tell, as after settings that were damaged: they may have named other places.
    private func fileIconsLeft(anew: Bool = false) -> Bool? {
        guard (prefs.fileFolders ?? [:]).isEmpty, (prefs.filePlaces ?? []).isEmpty else { return true }
        if prefs.appliedFiles == nil, setAside(in: install.state, own: []).contains(where: { $0.lastPathComponent.hasPrefix("preferences.damaged") }) {
            return nil
        }
        return chosenFilesLeft(anew: anew)
    }
    /// The files chosen by themselves can be many, and on a disk that does not answer: for the window they are looked at once for
    /// each change of their records.
    private func chosenFilesLeft(anew: Bool) -> Bool? {
        let store = AppIcons(install.state.appendingPathComponent("Project File Icons")), at = store.recordsChanged
        if !anew, let filesLeft, filesLeft.at == at { return filesLeft.any }
        let any: Bool? = store.hasRecords ? within(1) { store.filesLeft() } ?? true : false
        filesLeft = (at, any)
        return any
    }
    /// The offer a new installation makes once in the window: every app icon pack and every file type icon pack that is
    /// not on this Mac yet, each with its download size. Nil when there is nothing to offer.
    private func downloadOffer() -> [String: Any]? {
        guard prefs.offerPacks == true, !downloadingPacks, downloadSummary == nil else { return nil }
        let missing = offeredPacks(apps: true, files: true)
        guard !missing.isEmpty else {
            // Nothing to download: the offer is spent.
            prefs.offerPacks = nil
            savePrefs()
            return nil
        }
        func group(_ list: [Pack]) -> [String: Any] {
            let sizes = list.compactMap { packSizes[$0.id] }
            return ["count": list.count, "bytes": sizes.reduce(0, +), "known": sizes.count == list.count]
        }
        return [
            "apps": group(missing.filter(\.canApps)), "files": group(missing.filter(\.canFiles)), "both": group(missing),
        ]
    }
    /// The published packs that are not on this Mac yet: those with app icons, those with file type artwork, or both. An
    /// expanded pack is downloaded when it is chosen: it repeats its style's own pack, at several times the size.
    private func offeredPacks(apps: Bool, files: Bool) -> [Pack] {
        packs.filter { pack in
            !pack.personal && !pack.isDefault && !pack.expanded && ["Download", "Update available"].contains(pack.status)
                && ((apps && pack.canApps) || (files && pack.canFiles))
        }
    }
    /// SHA-256 of an artwork file, computed once while the file stays the same.
    private func artDigest(_ file: URL) -> String? {
        guard let values = try? file.resourceValues(forKeys: [.fileSizeKey, .contentModificationDateKey]) else { return nil }
        let stamp = "\(values.fileSize ?? -1)/\(values.contentModificationDate?.timeIntervalSince1970 ?? 0)"
        if let known = artDigests[file.path], known.stamp == stamp { return known.digest }
        guard let data = try? Artwork.load(file) else { return nil }
        let value = digest(data)
        artDigests[file.path] = (stamp, value)
        return value
    }
    /// Run work off the main thread while the interface shows it as busy. Returns false, and runs nothing, while
    /// other work is under way. `light`: it changes no icons, packs or settings before it is done.
    @discardableResult private func background<T>(
        _ message: String, light: Bool = false, work: @escaping () throws -> T, done: @escaping (T) -> Void,
        onError: ((Error) -> Void)? = nil
    ) -> Bool {
        guard !working else { return false }
        working = true
        self.light = light
        call("busy", ["message": message, "light": light])
        DispatchQueue.global(qos: .userInitiated).async {
            let result = Result { try work() }
            DispatchQueue.main.async {
                self.working = false
                switch result {
                case .success(let value): done(value)
                case .failure(let error):
                    if let onError { onError(error) } else { self.report(error.localizedDescription) }
                }
                if !self.working {
                    self.call("busy", ["message": "", "light": false])
                    self.render()
                    // What came of icon changes meanwhile is told now.
                    self.writeChanges()
                }
            }
        }
        return true
    }
    private static let finding = "Looking for your apps…"
    /// What goes on beside the window, in words, or nothing. An icon change is named before a look for apps and packs.
    private var work: String {
        let icons = changes.words
        guard icons.isEmpty, let look, look.told == nil else { return icons }
        return look.reading ? "Looking for icon packs…" : Self.finding
    }
    /// Look now is under way.
    private var lookingNow: Bool { look.map { $0.told == nil && $0.folder == nil } == true }
    /// Where the apps are looked for now.
    private var places: [AppCatalog.Place] { install.catalog.places(extraFolders: prefs.folders) }
    /// Look for the installed apps again. The window goes on with those it has, and showApps takes over what is found.
    /// `asked`: the user did, so the places they skipped count again.
    private func refresh(asked: Bool = false) {
        // ArtCraft may have added an app. The pack list reads it as soon as its art is in a pack.
        if Craft.useKnown(state: install.state, catalog: install.artcraftCatalog), let rows = try? published.list() { builtins = rows }
        // The command line may have applied a pack or restored icons.
        if let stored = try? saved(
            Preferences.self, at: install.state.appendingPathComponent("preferences.json"), fallback: prefs)
        {
            prefs.defaultPaths = stored.defaultPaths
            prefs.restoredApps = stored.restoredApps
            if stored.appliedPack != nil {
                prefs.appliedPack = stored.appliedPack
                prefs.appliedArt = stored.appliedArt
                prefs.appliedScopes = stored.appliedScopes
                prefs.appliedFolders = stored.appliedFolders
                prefs.appliedWithout = stored.appliedWithout
            }
        }
        drawAnew = true
        search.start(places, again: true, asked: asked)
    }
    /// Look now in Settings: the installed apps, then the icon packs, and in one sentence what came of both. With `folder`, an
    /// apps folder the user has just added, only the apps. The window goes on meanwhile.
    private func lookAgain(folder: String? = nil) {
        // One look at a time. What there is in a folder that was added meanwhile is told with the rest.
        if lookingNow {
            if folder != nil { refresh(asked: true) }
            return
        }
        changeProblem = nil
        let shown = launched.map(\.name)
        look = Look(
            apps: appsSearched ? shown + Self.newNames(knownApps, beside: shown) : nil, packs: folder == nil ? builtins : nil, folder: folder)
        refresh(asked: true)
        render()
    }
    /// The second half of Look now. The packs the lists show stay chosen, and those that are not on this Mac are downloaded again.
    private func lookForPacks() {
        look?.reading = true
        readPackList(.userInitiated) { rows, known, problem, changes in
            self.look?.problem = problem.map {
                DownloadFailure($0).told("Couldn’t look for icon packs", online: "choose Look now again", retry: "Choose Look now again to retry.")
            }
            self.takeIn(rows ?? self.builtins, changes) {
                self.look?.read = true
                // An app that main's list has just named is found by another search, which then tells.
                if known { self.refresh() } else { self.tellLook() }
                guard problem == nil else { return }
                self.triedChosenPacks = false
                self.restoreChosenPacks()
            }
        }
    }
    /// The names that are not among these others. Two apps can have one name, and count twice then.
    private static func newNames(_ names: [String], beside others: [String]) -> [String] {
        var left = others
        return names.filter { name in
            guard let at = left.firstIndex(of: name) else { return true }
            left.remove(at: at)
            return false
        }
    }
    private func tellLook() {
        guard var told = look else { return }
        let now = search.result, came = told.apps.map { Self.newNames(launched.map(\.name), beside: $0).count } ?? 0
        var found = came == 0 ? [] : [came == 1 ? "1 new app" : "\(came) new apps"]
        if let had = told.packs {
            let (new, updated) = news(since: had)
            if !new.isEmpty { found.append(new.count == 1 ? "1 new pack" : "\(new.count) new packs") }
            if !updated.isEmpty { found.append(updated.count == 1 ? "an update for 1 pack" : "updates for \(updated.count) packs") }
        }
        // Of a folder that did not answer nothing is known, nor of one that was added during the first search.
        let silent = told.problem != nil || told.folder != nil && told.apps == nil || now.missing.contains { $0.name == told.folder }
        let result = !found.isEmpty ? "Found \(Self.listing(found))." : silent ? "" : told.folder.map { "No new apps in \($0)." } ?? "No new apps or packs."
        let before = changeProblem == status ? status : ""
        status = ([before, result, told.problem ?? ""].filter { !$0.isEmpty }.joined(separator: " ") + Self.leftOut(now.missing)).trimmingCharacters(in: .whitespaces)
        told.told = status
        look = now.over ? nil : told
    }
    /// The published packs in the lists that these earlier ones lack, and those that have got an update since.
    private func news(since before: [Pack]) -> (new: [Pack], updated: [Pack]) {
        let had = Dictionary(before.flatMap { pack in ([pack.id] + pack.previousIDs).map { ($0, pack.status == "Update available") } }) { first, _ in first }
        var new = [Pack](), updated = [Pack]()
        for pack in packs where !pack.personal && !pack.isDefault && pack.status != "No longer offered" {
            guard let known = ([pack.id] + pack.previousIDs).compactMap({ had[$0] }).first else {
                new.append(pack)
                continue
            }
            if pack.status == "Update available", !known { updated.append(pack) }
        }
        return (new, updated)
    }
    /// Whether the user has seen this pack in a list, and an update of it. Nil when not even the pack.
    private func seen(_ pack: Pack) -> Bool? { ([pack.id] + pack.previousIDs).compactMap { prefs.seenPacks?[$0] }.first }
    /// Whether a published pack, or an update of it, has come since the user last opened a list it is in. The lists mark it then.
    private func isFresh(_ pack: Pack) -> Bool {
        guard prefs.seenPacks != nil, !pack.personal, !pack.isDefault, pack.status != "No longer offered" else { return false }
        return seen(pack).map { pack.status == "Update available" && !$0 } ?? true
    }
    /// The user has opened one of the two lists.
    private func packsSeen(files: Bool) {
        let fresh = packs.filter { isFresh($0) && (files ? $0.canFiles : $0.canApps) }
        guard !fresh.isEmpty else { return }
        for pack in fresh { prefs.seenPacks?[pack.id] = pack.status == "Update available" }
        savePrefs()
        render()
    }
    /// A pack has the update the user has seen: the next one is new again.
    private func noteUpdates() {
        for pack in builtins where seen(pack) == true && pack.status != "Update available" { prefs.seenPacks?[pack.id] = false }
    }
    /// The search has something to show: every app, or those there are while a place does not answer. `first`: for the first
    /// time since it began.
    private func showApps(first: Bool) {
        let now = search.result, anew = drawAnew
        let changed = now.apps != apps || (rangeWaits && now.missing.isEmpty)
        drawAnew = false
        if anew || changed {
            apps = now.apps
            if anew || first { scheme.reset() }
            if changed { rangeForSelection() }
        }
        if anew {
            readDevBuilds()
            takeIconsOffDevBuilds()
        }
        let ended = now.over && !appsSearched
        var other = false
        if now.over {
            appsSearched = true
            if now.missing.isEmpty {
                knownApps = launched.map(\.name)
                resolveLocations()
                other = noteAddedApps()
            }
        }
        // Asked for on the Settings page. The packs come after the apps. Of a place that answers after all, the apps are counted
        // then, unless the status line has other news.
        var tells = false
        if let look, now.settled {
            if let told = look.told {
                if told == status { tells = true } else if now.over { self.look = nil }
            } else { tells = look.packs == nil || look.read }
        }
        if tells { tellLook() }
        // Apps updated while BetterIcon was closed, or since the last look, get their icons back.
        watchAppFolders()
        keeper.request(nil)
        let draws = goesOn
        // A chosen pack that is downloaded again shows as work over the apps.
        if anew { restoreChosenPacks() }
        if let look, look.told == nil, look.packs != nil, !look.reading, now.settled { lookForPacks() }
        // What the page says of a pack with icons for other apps goes by the apps that are found.
        let noted = previewNote != nil && otherApps(selected).map { "It " + $0.text } != previewNote
        if draws, anew || changed || tells || ended || other || noted { render() }
        if anew { resumeDownloads() }
    }
    /// How the search goes, for the page: it names a place that does not answer, which can then be skipped or read again.
    private func searchState() -> [String: Any] {
        func rows(_ places: [AppCatalog.Place]) -> [[String: String]] {
            zip(places, AppCatalog.names(places)).map { ["id": $0.id, "name": $1] }
        }
        let now = search.progress
        // The first search begins once the page is there, and one is over for the page when it has what was found.
        return ["on": now.on || !appsSearched || drawAnew, "slow": rows(now.slow), "skipped": rows(now.skipped)]
    }
    /// The places an answer is missing from, as a sentence that follows another, or nothing.
    private static func leftOut(_ places: [AppCatalog.Place]) -> String {
        places.isEmpty ? "" : " Left out: \(listing(AppCatalog.names(places))), which did not answer."
    }
    /// Go on with something once the apps are found, and for a place that does not answer wait no longer than an Apply does. With `holding`
    /// the window waits too, as for the Apply that follows an added app.
    private func whenFound(holding: Bool, _ then: @escaping () -> Void) {
        let search = self.search, places = self.places, find = { _ = search.answer(places) }
        let go = {
            search.look()
            then()
        }
        guard holding else {
            return DispatchQueue.global(qos: .userInitiated).async {
                find()
                DispatchQueue.main.async(execute: go)
            }
        }
        if !background(Self.finding, light: true, work: find, done: { go() }) {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) { self.whenFound(holding: true, then) }
        }
    }
    /// Look for apps again without a word, and check them all: every 30 minutes, after icons were changed, and when the
    /// folder watcher missed events. An app that arrived in a folder no one watched yet, such as a first personal
    /// Applications folder that ArtCraft Launcher created to install into, is found this way.
    private func sweep() { search.start(places, quiet: true) }
    /// An Apply made before BetterIcon recorded the locations it covered: the locations where BetterIcon keeps icons now
    /// count as covered for new apps, with the folders included now. They are worked out once and saved. From then on
    /// preferences without locations mean none, as after an earlier version dropped them from preferences.json.
    private func resolveLocations() {
        let known = Choices.load(install.state)?.locationsKnown == true
        if prefs.appliedScopes != nil {
            if !known { _ = try? Choices.update(install.state) { $0.locationsKnown = true } }
            return
        }
        guard !known, let pack = prefs.appliedPack, pack != Pack.defaults.id, prefs.appliedArt != nil, !apps.isEmpty
        else { return }
        let scopes = Set(apps.filter { icons.keepsIcon($0) }.map(\.scope)).map(\.rawValue).sorted()
        let folders = prefs.folders.map(\.path)
        savePrefs(applied: { record in
            guard record.appliedScopes == nil else { return }
            record.appliedScopes = scopes
            record.appliedFolders = folders
        })
        _ = try? Choices.update(install.state) { $0.locationsKnown = true }
    }
    /// An app update installs a fresh copy, which drops the custom icon. BetterIcon puts its icons back after
    /// the first discovery and each later refresh, when an app is replaced in a watched folder, and every 30 minutes.
    private func startKeepingIcons() {
        keeper.context = { [weak self] in self?.keepContext() }
        keeper.finished = { [weak self] result in self?.keptIcons(result) }
        let timer = Timer(timeInterval: Self.sweepInterval, repeats: true) { [weak self] _ in self?.sweep() }
        keepTimer = timer
        RunLoop.main.add(timer, forMode: .common)
    }
    /// Watch the folders apps are found in, once they have answered: one that does not would hold up the main thread here.
    /// Watching the same folders again changes nothing.
    private func watchAppFolders() {
        guard keeper.context != nil else { return }
        let missing = Set(search.result.missing.map(\.id))
        appsWatcher.watch(
            install.catalog.roots(extraFolders: prefs.folders).filter { !missing.contains($0.url.standardizedFileURL.path) })
    }
    /// What the next pass works with, or nil to hold it off while a native panel or alert is open. An Apply or
    /// Restore review pauses the keeper itself. The apps of a place that is just being read wait for the pass that follows.
    private func keepContext() -> IconKeeper.Context? {
        guard !nativePanel else { return nil }
        // The command line changes the same preferences.
        let stored = try? saved(
            Preferences.self, at: install.state.appendingPathComponent("preferences.json"), fallback: prefs)
        let appliedPack = stored?.appliedPack ?? prefs.appliedPack
        let applied = (packs + builtins).first { $0.id == appliedPack && $0.status != "Download" }
        let appliedArt = Self.appliedArtwork(stored?.appliedArt ?? prefs.appliedArt, own: applied?.icons ?? [:])
        return IconKeeper.Context(
            apps: search.reachable, appliedPack: appliedPack, defaultPaths: stored?.defaultPaths ?? prefs.defaultPaths,
            appliedArt: appliedArt, adoption: adoption(appliedPack, appliedArt, stored ?? prefs))
    }
    /// The applied pack's artwork by app, as paths: what Apply recorded, while that file is on this Mac and whole. An update of a
    /// published pack removes the download the recorded files were in. The pack's own artwork (`own`) then stands in, as in
    /// the Launcher, so new apps still get the applied pack. Nil when no Apply recorded any artwork.
    static func appliedArtwork(_ recorded: [String: String]?, own: [String: URL]) -> [String: String]? {
        guard var art = recorded else { return nil }
        for (craft, path) in art where !Artwork.usable(URL(fileURLWithPath: path)) {
            if let file = own[craft] { art[craft] = file.path }
        }
        return art
    }
    private func downloadsBegan(_ ids: [String]) {
        for id in ids { downloadingIDs[id, default: 0] += 1 }
    }
    /// A download of each of these packs ended. With `inUse`, the list it returned is the one the window shows now, so
    /// nothing shows a file of an earlier download of those packs any more, and the earlier downloads can go.
    private func downloadsEnded(_ ids: [String], inUse: Bool) {
        for id in ids {
            let left = (downloadingIDs[id] ?? 1) - 1
            downloadingIDs[id] = left > 0 ? left : nil
        }
        if inUse { removeSuperseded(ids) }
    }
    /// Have the helper remove the earlier downloads of these packs, off the main thread. A pack that is still being
    /// downloaded is left alone, because that download may be taking files from the earlier one: its end brings the next
    /// call. While an Apply or other work is under way, which may have started with the earlier list, the removal waits.
    /// An Apply is under way from its review on: its alert and the panel that chooses files are open with no work
    /// running, and what the user then confirms still names the files of the earlier download.
    private func removeSuperseded(_ ids: [String]) {
        let free = ids.filter { downloadingIDs[$0] == nil }
        guard !free.isEmpty else { return }
        guard !working, !reviewing, !nativePanel else {
            DispatchQueue.main.asyncAfter(deadline: .now() + 2) { [weak self] in self?.removeSuperseded(free) }
            return
        }
        let prune = prunePack
        pruneQueue.async {
            for id in free {
                do { try prune(id) } catch {
                    NSLog("BetterIcon could not remove an earlier download of %@: %@", id, error.localizedDescription)
                }
            }
        }
    }
    /// Delete the artwork a removed or an edited personal pack left behind, off the main thread. It waits while an Apply, the
    /// pack editor or other work is under way that may have started with it. What still refers to artwork keeps it: every
    /// pack's own, and the artwork recorded at the last Apply, which the command line may have made. The icons on apps go by
    /// BetterIcon's own copies, and those on files carry their artwork with them, also in folders kept up to date. While the
    /// preferences or a record of an icon cannot be read, nothing is deleted. Preferences that were set aside as damaged may
    /// name artwork of an Apply too.
    private func removeUnusedArtwork() {
        guard !working, !reviewing, !nativePanel, !modal else {
            DispatchQueue.main.asyncAfter(deadline: .now() + 2) { [weak self] in self?.removeUnusedArtwork() }
            return
        }
        let used = Set((prefs.appliedArt ?? [:]).values)
        let state = install.state, preferences = state.appendingPathComponent("preferences.json"), library = self.library
        let stores = [icons, AppIcons(install.state.appendingPathComponent("Project File Icons"))]
        pruneQueue.async {
            guard let stored = try? saved(Preferences.self, at: preferences, fallback: Preferences()),
                stores.allSatisfy({ $0.recordsReadable() })
            else {
                NSLog("BetterIcon keeps all artwork of personal packs, because a record of what uses it cannot be read.")
                return
            }
            let asides = setAside(in: state, own: ["preferences.json", "preferences.lock", "launcher.lock", "choices.json"])
                .filter { !$0.lastPathComponent.hasPrefix("choices.") }
            library.removeUnused(keeping: used.union((stored.appliedArt ?? [:]).values), asides: asides)
        }
    }
    /// Once per start, some time after it: have the helper remove the downloads that updates left behind before BetterIcon
    /// removed them itself, off the main thread. Nothing is asked while a pack downloads, a review is open or other work is
    /// under way: it is tried again later. A failure is logged and changes nothing for the user. The Launcher may show
    /// artwork recorded at an Apply that was in such a download; it is then drawn again with the applied pack's own.
    func removeLeftoverDownloads() {
        guard !leftoversAsked else { return }
        guard !working, !downloadingPacks, downloadingIDs.isEmpty, !reviewing, !nativePanel else {
            DispatchQueue.main.asyncAfter(deadline: .now() + Self.leftoverDelay) { [weak self] in self?.removeLeftoverDownloads() }
            return
        }
        leftoversAsked = true
        removeUnusedArtwork()
        let recorded = (prefs.appliedArt ?? [:]).values.filter { fm.isReadableFile(atPath: $0) }
        let prune = prunePack
        pruneQueue.async { [weak self] in
            do { try prune(nil) } catch {
                NSLog("BetterIcon could not remove the downloads earlier updates left behind: %@", error.localizedDescription)
            }
            DispatchQueue.main.async { [weak self] in
                guard let self, !self.working, recorded.contains(where: { !fm.isReadableFile(atPath: $0) }) else { return }
                self.render()
            }
        }
    }
    /// New ArtCraft apps get the applied pack's artwork, in the locations the last Apply covered: the standard apps
    /// folders of those locations, and the folders included at that Apply. The apps in a folder included since are not
    /// new, and neither are those in one that did not answer then; they wait for the next Apply. Nothing is given while
    /// the original icons are applied, while the locations are not known (an Apply made before BetterIcon recorded them,
    /// until it works them out after its first look for apps), or when the applied artwork is no longer on this Mac.
    private func adoption(_ pack: String?, _ art: [String: String]?, _ recorded: Preferences) -> Adoption? {
        guard let pack, pack != Pack.defaults.id, let art, let scopes = recorded.coveredScopes, !scopes.isEmpty else {
            return nil
        }
        let files = art.mapValues { URL(fileURLWithPath: $0) }.filter { Artwork.usable($0.value) }
        guard !files.isEmpty else { return nil }
        let covered = Set(recorded.appliedFolders ?? []), without = Set(recorded.appliedWithout ?? [])
        let folders = recorded.folders.filter { covered.contains($0.path) }
        return Adoption(
            pack: pack, art: files, scopes: scopes,
            roots: install.catalog.roots(extraFolders: folders).filter { !without.contains($0.url.standardizedFileURL.path) },
            kept: recorded.restoredApps ?? [])
    }
    /// The name the status line uses for an app.
    private func appName(_ path: String) -> String {
        apps.first { $0.url.path == path }?.name ?? URL(fileURLWithPath: path).deletingPathExtension().lastPathComponent
    }
    /// App names for the status line, in order, and of many the first three. Copies of one app in both locations are named once.
    private func named(_ names: [String]) -> String {
        var counts = [String: Int]()
        for name in names { counts[name, default: 0] += 1 }
        return PackLibrary.listing(
            counts.keys.sorted { $0.localizedCaseInsensitiveCompare($1) == .orderedAscending }.map { name in
                counts[name, default: 0] > 1 ? "\(name) (\(counts[name, default: 0]) copies)" : name
            }, most: 3)
    }
    /// The status line as shown: the latest news, the progress or the outcome of the downloads chosen in the offer, then
    /// a standing note while copies still lack their icon. News of other work never hides the downloads, nor they it.
    private var shownStatus: String {
        [status, downloadProgress ?? downloadSummary ?? "", standingNote()].filter { !$0.isEmpty }.joined(separator: " ")
    }
    /// Copies that should carry BetterIcon's icon and do not, with what to do about it. It stays until they get it.
    private func standingNote() -> String {
        let present = outstanding.filter { fm.fileExists(atPath: $0.key) }
        var parts = [String]()
        // An app has one tile, with its copies and aliases, and is named by it.
        let refused = Set(present.filter { $0.value.isEmpty }.keys), tiles = refused.isEmpty ? [] : AppCatalog.named(apps)
        let known = Set(tiles.flatMap(\.family).map(\.url.path))
        let names = (tiles.filter { $0.family.contains { refused.contains($0.url.path) } }.map(\.name) + refused.subtracting(known).map(appName))
            .sorted { $0.localizedCaseInsensitiveCompare($1) == .orderedAscending }
        if !names.isEmpty {
            parts.append(
                PackLibrary.listing(names, most: 3)
                    + (names.count == 1 ? " still has its original icon, because macOS didn’t let BetterIcon change it. "
                        : " still have their original icons, because macOS didn’t let BetterIcon change them. ") + IconChanges.allow)
        }
        let failed = present.filter { !$0.value.isEmpty }.sorted {
            appName($0.key).localizedCaseInsensitiveCompare(appName($1.key)) == .orderedAscending
        }
        if failed.count == 1, let only = failed.first {
            parts.append("Couldn’t give \(appName(only.key)) its icon: \(only.value)")
        } else if !failed.isEmpty {
            parts.append(
                "Couldn’t give \(failed.count) apps their icons. "
                    + failed.map { "\(appName($0.key)) — \($0.value)" }.joined(separator: " "))
        }
        return parts.joined(separator: " ")
    }
    /// Records of icons followed their apps to other places (AppIcons.follow): what is known here by path does too.
    private func followed(_ moved: [String: String]) {
        guard !moved.isEmpty else { return }
        var next = prefs
        next.follow(moved)
        savePrefs(
            adding: Array(next.defaultPaths.subtracting(prefs.defaultPaths)), removing: Array(prefs.defaultPaths.subtracting(next.defaultPaths)),
            applied: { $0.follow(moved) })
        for (from, to) in moved { if let why = outstanding.removeValue(forKey: from) { outstanding[to] = why } }
    }
    /// Report what a pass did on the status line. Putting icons back never opens an alert.
    private func keptIcons(_ result: Reconciled) {
        followed(result.moved)
        // Copies that keep their original icon from now on, also as a renamed, moved or duplicated copy. New apps that
        // keep an icon of their own join them quietly.
        let original = result.optedOut + result.leftAlone
        if !original.isEmpty {
            savePrefs(adding: original, applied: { $0.remember(result.forgotten) })
        }
        func list(_ paths: [String]) -> (text: String, one: Bool) {
            (named(paths.map(appName)), paths.count == 1)
        }
        // Copies that got their icon, or keep another icon from now on, leave the standing note. Copies that macOS
        // refused, or that could not get their icon, join it.
        for path in result.restored.map(\.url.path) + result.finished.map(\.url.path) + result.adopted.map(\.url.path)
            + result.resized.map(\.url.path) + result.narrowed.map(\.url.path) + original + result.yielded
        {
            outstanding[path] = nil
        }
        for path in result.declined.keys { outstanding[path] = "" }
        for (path, message) in result.failed { outstanding[path] = message }
        var lines = [String]()
        let now = Date()
        // Apps put back, and new apps given the pack, in the last two minutes are named together, unless they have lost
        // that icon since. The Launcher installs and updates apps one after another.
        let lost = Set(result.optedOut + result.yielded)
        func recent(_ list: inout [(path: String, name: String, at: Date)], _ apps: [AppEntry]) {
            list.removeAll { now.timeIntervalSince($0.at) > 120 || outstanding[$0.path] != nil || lost.contains($0.path) }
            for app in apps {
                list.removeAll { $0.path == app.url.path }
                list.append((app.url.path, app.name, now))
            }
        }
        recent(&recentlyKept, result.restored)
        recent(&recentlyAdopted, result.adopted)
        let news = !result.restored.isEmpty || !result.adopted.isEmpty
        if news && !recentlyKept.isEmpty {
            lines.append(
                named(recentlyKept.map(\.name))
                    + (recentlyKept.count == 1 ? " was updated. BetterIcon put its icon back." : " were updated. BetterIcon put their icons back."))
        }
        if !result.finished.isEmpty {
            let done = list(result.finished.map(\.url.path))
            lines.append("Finished applying your \(done.one ? "icon" : "icons") to \(done.text).")
        }
        if !result.narrowed.isEmpty {
            let done = list(result.narrowed.map(\.url.path))
            lines.append(
                done.one ? "\(done.text) was updated, and this account can’t change it any more. Its icon shows in the Launcher only."
                    : "\(done.text) were updated, and this account can’t change them any more. Their icons show in the Launcher only.")
        }
        if !result.resized.isEmpty {
            let done = list(result.resized.map(\.url.path))
            lines.append("Made your \(done.one ? "icon" : "icons") for \(done.text) the same size as the other app icons on this Mac.")
        }
        if news && !recentlyAdopted.isEmpty {
            // New apps in a location the last Apply covered get the applied pack.
            lines.append(
                named(recentlyAdopted.map(\.name))
                    + (recentlyAdopted.count == 1 ? " is new. BetterIcon gave it your pack’s icon." : " are new. BetterIcon gave them your pack’s icons."))
        }
        if !result.yielded.isEmpty {
            let kept = list(result.yielded)
            lines.append(
                kept.one
                    ? "\(kept.text) keeps the icon you gave it. BetterIcon leaves it alone after updates."
                    : "\(kept.text) keep the icons you gave them. BetterIcon leaves them alone after updates.")
        }
        let why = Dictionary(grouping: result.optedOut, by: { result.reasons[$0] ?? .removed })
        if let paths = why[.removed] {
            let kept = list(paths)
            lines.append(
                kept.one
                    ? "\(kept.text) keeps its original icon, because its custom icon was removed outside BetterIcon."
                    : "\(kept.text) keep their original icons, because their custom icons were removed outside BetterIcon.")
        }
        if let paths = why[.ownIcon] {
            let kept = list(paths)
            lines.append(
                kept.one
                    ? "\(kept.text) keeps its original icon after its update, because you had given it an icon of your own."
                    : "\(kept.text) keep their original icons after their updates, because you had given them icons of your own.")
        }
        if let paths = why[.restore] {
            let kept = list(paths)
            lines.append(
                kept.one
                    ? "\(kept.text) keeps its original icon, as you asked when you restored it."
                    : "\(kept.text) keep their original icons, as you asked when you restored them.")
        }
        // An error that names no app is shown once.
        if result.failed.isEmpty {
            let fresh = result.errors.filter { reportedKeepErrors.insert($0).inserted }
            if !fresh.isEmpty { lines.append("Couldn’t put an icon back. " + fresh.joined(separator: " ")) }
        }
        if !lines.isEmpty { status = lines.joined(separator: " ") }
        // New addresses make WebKit draw the apps' icons as they are now. A new version can have a larger icon of its own.
        scheme.reset()
        for app in result.restored + result.adopted + result.narrowed { originalSizes[app.url.path] = nil }
        if goesOn { render() } else { call("showError", ["id": "status", "message": shownStatus]) }
        // An app that arrived after the last discovery joins the Launcher.
        let arrived = (result.restored + result.adopted).map(\.url.path) + result.leftAlone + result.moved.values
        if arrived.contains(where: { path in !apps.contains { $0.url.path == path } }) { refresh() }
    }
    /// A build that carried every pack kept them inside the app. After an upgrade the chosen packs are still
    /// saved but are no longer on the computer, so they are downloaded once and the app opens as it was left.
    /// A failure is not reported in an alert: the choices stay saved, and the next start or Look now tries again.
    private func restoreChosenPacks() {
        guard !triedChosenPacks else { return }
        // It takes the window, so it waits for whatever else is under way there.
        guard !working, !reviewing, !nativePanel else {
            DispatchQueue.main.asyncAfter(deadline: .now() + 1) { [weak self] in self?.restoreChosenPacks() }
            return
        }
        triedChosenPacks = true
        let wanted = packs.filter { pack in
            pack.status == "Download"
                && ((pack.id == prefs.selected && pack.canApps && pack.id != Preferences.openingPack)
                    || (pack.id == prefs.fileSelected && pack.canFiles))
        }
        guard let first = wanted.first else { return }
        let ids = wanted.map(\.id)
        let started = background(
            "Downloading " + first.title + "…", light: true,
            work: { () -> ([Pack]?, Bool) in
                var rows: [Pack]?
                var failed = false
                for id in ids {
                    do { rows = try self.published.list("acquire", id: id) } catch { failed = true }
                }
                return (rows, failed)
            },
            done: { result in
                if let rows = result.0 {
                    self.builtins = rows
                    self.rangeForSelection()
                }
                self.downloadsEnded(ids, inUse: result.0 != nil)
                if result.1 {
                    self.status += (self.status.isEmpty ? "" : " ") + "Couldn’t download your chosen icon pack. BetterIcon will try again the next time it starts."
                }
            })
        if started { downloadsBegan(ids) }
    }
    /// Download the packs the user chose in the offer of a new installation, one after another, without blocking the
    /// window. The chosen packs are saved until each has downloaded, so a quit midway leaves the rest for the next start.
    private func downloadPacks(apps: Bool, files: Bool) {
        guard prefs.offerPacks == true, !downloadingPacks else { return }
        let wanted = offeredPacks(apps: apps, files: files).map(\.id)
        prefs.offerPacks = nil
        prefs.pendingPacks = wanted.isEmpty ? nil : wanted
        savePrefs()
        guard !wanted.isEmpty else {
            render()
            return
        }
        runDownloads(wanted)
    }
    /// Downloads chosen in the offer that a quit interrupted go on at the next start.
    private func resumeDownloads() {
        guard !downloadingPacks, let pending = prefs.pendingPacks else { return }
        guard !working else {
            // One helper at a time: chosen packs an upgrade downloads again come first.
            DispatchQueue.main.asyncAfter(deadline: .now() + 1) { [weak self] in self?.resumeDownloads() }
            return
        }
        let still = pending.filter { id in packs.contains { $0.id == id && ["Download", "Update available"].contains($0.status) } }
        guard !still.isEmpty else {
            prefs.pendingPacks = nil
            savePrefs()
            return
        }
        runDownloads(still)
    }
    /// Show the downloads' progress, which the status line shows beside the latest news, and the banner under the tabs. During
    /// other work they wait for the state that follows it: the page takes a line that comes by itself for the work's result.
    private func showDownloads() {
        if !working { render() }
    }
    /// Download these packs one after another through the helper's acquire. A pack that fails is skipped and downloads
    /// when it is chosen later. When GitHub cannot be reached at all, the downloads end at once with one plain sentence.
    private func runDownloads(_ ids: [String]) {
        downloadingPacks = true
        downloadSummary = nil
        let titles = Dictionary(packs.map { ($0.id, $0.title) }, uniquingKeysWith: { first, _ in first })
        let acquire = acquirePack, total = ids.count
        downloadProgress = "Downloading \(total) icon \(total == 1 ? "pack" : "packs")…"
        showDownloads()
        downloadsBegan(ids)
        func finished(_ id: String) {
            prefs.pendingPacks?.removeAll { $0 == id }
            if prefs.pendingPacks?.isEmpty == true { prefs.pendingPacks = nil }
            savePrefs()
        }
        DispatchQueue.global(qos: .utility).async {
            var done = 0
            var failed = [(title: String, cause: String)]()
            var unreachable = false
            // How many of the packs had their turn. The others are not downloaded when GitHub cannot be reached.
            var reached = 0
            for (index, id) in ids.enumerated() {
                let title = titles[id] ?? id
                DispatchQueue.main.async {
                    self.downloadProgress = "Downloading icon pack \(index + 1) of \(total): \(title)…"
                    self.showDownloads()
                }
                do {
                    let rows = try acquire(id)
                    done += 1
                    DispatchQueue.main.async {
                        self.builtins = rows
                        self.downloadsEnded([id], inUse: true)
                        finished(id)
                        if !self.working { self.render() }
                    }
                } catch {
                    let failure = DownloadFailure(error)
                    if failure.unreachable {
                        unreachable = true
                        break
                    }
                    failed.append((title, failure.cause))
                    DispatchQueue.main.async {
                        self.downloadsEnded([id], inUse: false)
                        finished(id)
                    }
                }
                reached += 1
            }
            let skipped = Array(ids.dropFirst(reached))
            DispatchQueue.main.async {
                self.downloadsEnded(skipped, inUse: false)
                self.downloadingPacks = false
                self.downloadProgress = nil
                // Also after GitHub could not be reached: each pack still downloads when it is chosen.
                self.prefs.pendingPacks = nil
                self.savePrefs()
                self.downloadSummary = DownloadFailure.summary(
                    downloaded: done, of: total, failed: failed, unreachable: unreachable)
                self.rangeForSelection()
                self.showDownloads()
            }
        }
    }
    private static var loginApproval: String { "To open BetterIcon at login, allow it in \(LoginItems.pane)." }
    /// BetterIcon opens at login by default: the first start of a version with the option registers it once, and saves
    /// the choice. From then on BetterIcon follows the user's choice, made here or in System Settings, and never
    /// registers again by itself. The choice is kept in choices.json: an earlier version that saves preferences.json
    /// drops the keys it does not know, and a choice lost that way must not lead to a registration.
    private func startOpenAtLogin() {
        guard let item = loginItem else { return }
        defer { followLoginItem() }
        guard openAtLogin == nil else { return }
        if item.state == .off {
            // A copy on the disk image, or one macOS runs from a temporary folder, tries again from Applications.
            guard item.unavailable == nil else { return }
            do { try item.register() } catch {
                NSLog("BetterIcon could not add its login item: %@", error.localizedDescription)
                return
            }
            guard item.state != .off else { return }
            if item.state == .requiresApproval { status = Self.loginApproval }
        }
        chooseOpenAtLogin(true)
    }
    /// Save the choice about opening at login.
    private func chooseOpenAtLogin(_ on: Bool) {
        openAtLogin = on
        do { try Choices.update(install.state) { $0.openAtLogin = on } } catch {
            status = "Could not save preferences: " + error.localizedDescription
        }
    }
    /// Read what macOS says about the login item, and show it on the Settings page when it changed. When the user turned it
    /// off in System Settings, the saved choice becomes off, so BetterIcon never registers it again; when they turned it
    /// on there, it becomes on.
    private func followLoginItem() {
        guard let item = loginItem else { return }
        let state = item.state
        if openAtLogin == true && state == .off {
            chooseOpenAtLogin(false)
        } else if openAtLogin == false && state == .enabled {
            chooseOpenAtLogin(true)
        }
        guard state != loginState else { return }
        loginState = state
        render()
    }
    /// Turn opening at login on or off, from the switch on the Settings page, which repeats the status line of Manage
    /// Icons. News that asks something of the user shows the window when it is not there.
    private func setOpenAtLogin(_ on: Bool) {
        guard let item = loginItem else { return }
        followLoginItem()
        var reveal = true
        if on, let why = item.unavailable {
            status = why
        } else if on && item.state == .requiresApproval {
            // Already registered, and waiting for the user: System Settings opens where they allow it.
            chooseOpenAtLogin(true)
            item.openSettings()
            status = Self.loginApproval
        } else if on {
            do {
                try item.register()
                if item.state == .off {
                    status = "Couldn’t open BetterIcon at login."
                } else {
                    chooseOpenAtLogin(true)
                    reveal = item.state == .requiresApproval
                    status = reveal ? Self.loginApproval : "BetterIcon opens at login."
                }
            } catch { status = "Couldn’t open BetterIcon at login: " + error.localizedDescription }
        } else {
            var problem: Error?
            do { try item.unregister() } catch { problem = error }
            // macOS reports an error when nothing was registered. Only a login item that stays on is a failure.
            if item.state == .off {
                chooseOpenAtLogin(false)
                reveal = false
                status = "BetterIcon no longer opens at login."
            } else {
                status = "Couldn’t stop BetterIcon opening at login" + (problem.map { ": " + $0.localizedDescription } ?? ".")
            }
        }
        followLoginItem()
        if reveal && !(window.isVisible && activeTab == .manage) { show(tab: .manage) }
        render()
    }
    /// What went wrong is told once: on the status line, and at the Launcher's foot when it was begun there, where the page repeats
    /// that line. A window tells it only while nobody sees either: BetterIcon's own is closed, or it shows the Launcher and the
    /// menu bar began it (`fromMenu`).
    private func report(_ message: String, fromMenu: Bool = false) {
        status = message
        guard window?.isVisible == true, !fromMenu || activeTab == .manage else {
            alert("BetterIcon", message, buttons: ["OK"])
            return
        }
        if goesOn { render() }
    }
    /// Remove pack… in a list's menu. A published pack downloaded to this Mac asks whether to clear only its local
    /// copy, so it stays listed and downloads again when chosen, or also to take it off the list. The copy of a pack that
    /// is in use stays: BetterIcon puts icons back after app updates, gives new apps the pack and keeps folders' file
    /// icons up to date from its files. A personal pack, and a published one with nothing downloaded, has one choice.
    private func removePack(_ p: Pack) {
        guard !p.isDefault, !working else { return }
        let both = p.canApps && p.canFiles, name = p.shortTitle, title = "Remove \(name)?", keep = "Keep the pack as it is."
        let local = !p.personal && ["Downloaded", "Update available"].contains(p.status)
        let ids = Set([p.id] + p.previousIDs)
        let used = ids.contains(prefs.appliedPack ?? "") || (prefs.fileFolders ?? [:]).values.contains { ids.contains($0) }
        let inBoth = both ? " It leaves both the app and the file type list." : ""
        if !local {
            let info = (p.personal
                ? "Applied icons keep their artwork. Its images are deleted from this Mac once nothing uses them. Export the pack first if you want to keep it."
                : "Take this pack off the list. Show again in Settings brings it back.") + inBoth
            if alert(title, info, buttons: ["Remove pack", "Cancel"], tips: ["Take the pack off the list. Icons you applied stay.", keep]) == 0 {
                hidePack(p, "Pack removed.")
            }
            return
        }
        if used {
            let info = name + " is in use. BetterIcon keeps its files to put your icons back after app updates and to keep "
                + "file icons up to date, so its local copy can't be cleared. Apply another pack or restore the original icons "
                + "first. You can still take it off the list; its files stay." + inBoth
            if alert(title, info, buttons: ["Remove from list", "Cancel"],
                tips: ["Take the pack off the list and keep its files. Show again in Settings brings it back.", keep]) == 0
            {
                hidePack(p, "Pack removed from the list. Its files stay while it is in use.")
            }
            return
        }
        let info = "Clear local copy deletes its downloaded files. The pack stays in the list and downloads again when you "
            + "choose it. Remove from list deletes them too and takes the pack off the list until you choose Show again in "
            + "Settings. Icons you applied stay as they are." + (both ? " The pack is in both the app and the file type list." : "")
        let choice = alert(
            title, info, buttons: ["Clear local copy", "Remove from list", "Cancel"],
            tips: [
                "Delete the pack's downloaded files from this Mac. It stays in the list and downloads again when you choose it.",
                "Delete the pack's downloaded files and take it off the list. Show again in Settings brings it back.", keep,
            ])
        guard choice == 0 || choice == 1 else { return }
        // A list that shows the pack moves away first: its preview reads the files that go.
        if ids.contains(prefs.selected) { prefs.selected = Pack.defaults.id }
        if ids.contains(prefs.fileSelected ?? "") { prefs.fileSelected = nil }
        background(
            "Clearing the local copy of " + name + "…", work: { try self.published.list("forget", id: p.id) },
            done: { rows in
                self.builtins = rows
                if choice == 1 {
                    self.hidePack(p, "Pack removed from the list, and its local copy deleted.")
                } else {
                    self.status = "Cleared the local copy of " + name + ". It downloads again when you choose it."
                    self.rangeForSelection()
                    self.savePrefs()
                    self.render()
                }
            },
            onError: { error in
                self.savePrefs()
                self.report(error.localizedDescription)
            })
    }
    private func hidePack(_ p: Pack, _ done: String) {
        do {
            try library.remove(p)
            if p.id == prefs.fileSelected { prefs.fileSelected = nil }
            if p.id == prefs.selected { prefs.selected = fallback.id }
            status = done
            rangeForSelection()
            savePrefs()
            // The folders it kept are no longer watched, as when their pack is not on this Mac.
            keepFoldersUpToDate(rescan: .changed)
            render()
            if p.personal { removeUnusedArtwork() }
        } catch { report(error.localizedDescription) }
    }
    /// `list`: the apps the question is about. The first button goes with the checks, and is named by `following` how many there
    /// are. `changes`: what an Apply or a Restore does to each app or file, and `info` goes on after what it says of them.
    @discardableResult private func alert(
        _ title: String, _ info: String, buttons: [String], tips: [String] = [],
        list: AppChecklist? = nil, following: ((Int) -> String)? = nil, changes: ChangeList? = nil
    ) -> Int {
        nativePanel = true
        defer { nativePanel = false }
        alertsShown += 1
        let a = NSAlert()
        a.messageText = title
        a.informativeText = info
        a.icon = NSApp.applicationIconImage
        for label in buttons { a.addButton(withTitle: label) }
        if buttons.last == "Cancel" { a.buttons.last?.toolTip = "Close without changing anything." }
        for (button, tip) in zip(a.buttons, tips) { button.toolTip = tip }
        if buttons.count > 1, ["Cancel", "Quit", "Not now", "Keep for later"].contains(buttons.last) { a.buttons.last?.keyEquivalent = "\u{1b}" }
        a.accessoryView = changes ?? list?.view
        if let changes {
            changes.changed = { [unowned a, unowned changes] in
                a.informativeText = changes.changes.sentence(shared: changes.shared) + info
                a.layout()
            }
            changes.changed()
        }
        if let list, let button = a.buttons.first {
            list.changed = { [unowned a, unowned list] in
                let count = list.checked.count
                button.isEnabled = count > 0
                guard let title = following?(count), title != button.title else { return }
                button.title = title
                a.layout()
            }
            list.changed()
        }
        a.window.appearance = window?.appearance
        // A question at the start, which may wait unanswered after a login, holds up no logout.
        a.window.preventsApplicationTerminationWhenModal = window != nil
        // macOS closes a message that has one button with Return, and leaves Escape without use there.
        let escape = buttons.count > 1 ? nil : NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [unowned a] event in
            guard event.keyCode == 53, event.window === a.window else { return event }
            a.buttons.first?.performClick(nil)
            return nil
        }
        defer { if let escape { NSEvent.removeMonitor(escape) } }
        return a.runModal().rawValue - NSApplication.ModalResponse.alertFirstButtonReturn.rawValue
    }
    private func chooseFile(_ message: String, folder: Bool = false, zip: Bool = false) -> URL? {
        let panel = NSOpenPanel()
        // macOS shows no title there.
        panel.message = message
        panel.canChooseDirectories = folder
        panel.canChooseFiles = !folder
        panel.allowsMultipleSelection = false
        if !folder {
            panel.allowedContentTypes = (zip ? ["zip"] : Artwork.formats).compactMap {
                UTType(filenameExtension: $0)
            }
        }
        nativePanel = true
        defer { nativePanel = false }
        return panel.runModal() == .OK ? panel.url : nil
    }
    /// Choose a pack, which downloads it first when it is not here. Artwork of a download that was damaged since is fetched
    /// again first too, unless that was tried already; `failure` says why it did not work.
    private func changeSelection(_ id: String, group: String = "apps", repairTried: Bool = false, failure: DownloadFailure? = nil) {
        library.recheck(id)
        guard let pack = packs.first(where: { $0.id == id }),
              group == "files" ? (pack.canFiles || pack.isDefault) : pack.canApps else { return }
        let needsDownload = ["Download", "Update available"].contains(pack.status)
        if needsDownload {
            let started = background(
                "Downloading " + pack.title + "…", light: true, work: { try self.published.list("acquire", id: id) },
                done: { rows in
                    self.builtins = rows
                    self.downloadsEnded([id], inUse: true)
                    self.changeSelection(id, group: group)
                },
                onError: { error in
                    self.downloadsEnded([id], inUse: false)
                    self.reportDownload("Couldn’t download " + pack.title, error, online: "choose the pack again", retry: "Choose the pack again to retry.")
                })
            if started { downloadsBegan([id]) }
            return
        }
        background("Loading " + pack.title + "…", light: true, work: { () -> (largest: Int, damaged: [URL]) in
            let damaged = pack.personal || pack.isDefault || repairTried ? [] : self.published.damaged(pack)
            // The files are measured here, and the largest size is passed on, so the window thread measures none again.
            let artwork = group == "files" ? self.published.fileArt(pack) : pack.icons
            return (together(Array(artwork.values), Artwork.dimension).max() ?? 0, damaged)
        }, done: { found in
            guard found.damaged.isEmpty else {
                self.repair(pack, found.damaged, group: group)
                return
            }
            if group == "files" { self.prefs.fileSelected = id }
            else { self.prefs.selected = id; self.rangeForSelection(largest: found.largest) }
            // The list shows the choice. Its items whose files cannot be used, such as an animated WebP, are named with the reason.
            var said = pack.leftOutNote(files: group == "files", formats: self.published.formats) ?? ""
            if let failure, !said.isEmpty {
                said += " " + (failure.unreachable ? "Choose the pack again while online to repair it."
                    : failure.told("Couldn’t repair it", online: "choose the pack again", retry: "Choose the pack again to retry."))
            }
            self.status = said
            self.savePrefs()
        })
    }
    /// Fetch the damaged files of a downloaded pack again, and only those, then choose it. When that fails, as without a
    /// connection, the pack is chosen without the items they draw.
    private func repair(_ pack: Pack, _ damaged: [URL], group: String) {
        let id = pack.id
        let started = background("Repairing " + pack.title + "…", light: true, work: { () -> (rows: [Pack], failure: DownloadFailure?) in
            // Until another file takes the place of a damaged one, the list does without it.
            Artwork.noteDamage(damaged)
            do { return (try self.published.list("acquire", id: id), nil) } catch {
                NSLog("BetterIcon could not download damaged artwork of %@ again: %@", id, error.localizedDescription)
                return (try self.published.list(), DownloadFailure(error))
            }
        }, done: { result in
            self.reread(damaged)
            self.builtins = result.rows
            self.downloadsEnded([id], inUse: result.failure == nil)
            self.changeSelection(id, group: group, repairTried: true, failure: result.failure)
        }, onError: { error in
            self.downloadsEnded([id], inUse: false)
            self.report(error.localizedDescription)
        })
        if started { downloadsBegan([id]) }
    }
    /// Let go of what was read from these artwork files: others take their places, or the pack does without them. The folders
    /// kept up to date with one of them follow with the next list.
    private func reread(_ art: [URL]) {
        scheme.replace(art)
        folderIcons.reread(art)
        let paths = Set(art.map(\.path))
        folderLock.lock()
        folderArt.removeAll { job in
            job.art.values.contains { paths.contains($0.path) } || job.unlisted.values.contains { paths.contains($0.path) }
        }
        folderLock.unlock()
    }
    /// Tell in plain words that a download the user asked for failed, with what to do. The technical text goes to the log.
    private func reportDownload(_ what: String, _ error: Error, online: String, retry: String) {
        NSLog("BetterIcon: %@: %@", what, error.localizedDescription)
        report(DownloadFailure(error).told(what, online: online, retry: retry))
    }
    /// The regular look for new icon packs and updates, at the start and every 30 minutes. What the lists lack is read beside
    /// everything else, and the window takes it in by itself.
    func checkForPackUpdates() {
        guard packLooks == 0 else { return }
        readPackList(.utility) { rows, known, _, changes in
            if let rows { self.takeIn(rows, changes) }
            // A new app is then found without a word from the user.
            if known { self.refresh() }
        }
    }
    /// Read the list of packs as it is on GitHub now, beside everything else. `known`: BetterIcon knows other apps with it. `changes`: how
    /// often the list had changed as this one was asked for.
    private func readPackList(
        _ priority: DispatchQoS.QoSClass, _ done: @escaping (_ rows: [Pack]?, _ known: Bool, _ problem: Error?, _ changes: Int) -> Void
    ) {
        packLooks += 1
        // Whatever changes the list from here on, as a download does, may be missing in the one that is read now.
        let changes = listChanges
        let install = self.install, published = self.published, refresh = refreshPackList
        DispatchQueue.global(qos: priority).async { [weak self] in
            var rows: [Pack]?, problem: Error?
            do { rows = try refresh() } catch {
                NSLog("BetterIcon could not read the new list of icon packs: %@", error.localizedDescription)
                problem = error
            }
            // The new list comes with main's lists of apps and file types. Told of them, the helper lists their art.
            let known = Craft.useKnown(state: install.state, catalog: install.artcraftCatalog)
            if known { rows = (try? published.list()) ?? rows }
            DispatchQueue.main.async { [weak self, rows, problem] in
                guard let self else { return }
                self.packLooks -= 1
                done(rows, known, problem, changes)
            }
        }
    }
    /// Show a list of packs that was read beside the window, at a moment when nothing is under way and nothing is open there. The
    /// chosen packs stay chosen, and the status line keeps what it says. `changes`: how often the list had changed as this one was asked
    /// for. When it has since, as with a download, it is read again first. `then` runs once the list is in use, at once where it has
    /// nothing new.
    private func takeIn(_ rows: [Pack], _ changes: Int, then: (() -> Void)? = nil) {
        func same(_ rows: [Pack]) -> Bool { rows.elementsEqual(builtins) { $0.id == $1.id && $0.status == $1.status && $0.said == $1.said } }
        func end() {
            guard let then else { return }
            then()
            if goesOn { render() }
        }
        if same(rows) { return end() }
        // Look now doesn't wait for the downloads of the offer, which can take long.
        whenFree(downloading: then != nil) { [weak self] in
            guard let self else { return }
            if changes == self.listChanges {
                self.builtins = rows
                self.migratePackSelections()
                then?()
                self.render()
                return
            }
            let now = self.listChanges, published = self.published
            DispatchQueue.global(qos: .utility).async { [weak self] in
                let rows = try? published.list()
                DispatchQueue.main.async { if let rows { self?.takeIn(rows, now, then: then) } else { end() } }
            }
        }
    }
    /// Whether nothing the app knows of is under way: no work or download, no alert, panel or dialog, no menu of the menu bar
    /// icon, and no button of the mouse held.
    /// With `downloading`, downloads count for nothing.
    private func free(downloading: Bool) -> Bool {
        !working && !modal && !nativePanel && !reviewing && !trackingStatusMenu && (downloading || downloadingIDs.isEmpty)
            && NSEvent.pressedMouseButtons == 0
    }
    /// Go on once that is so and the page, while its window is there, has none of its own menus or lists open.
    private func whenFree(downloading: Bool, _ then: @escaping () -> Void) {
        func again() { DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) { [weak self] in self?.whenFree(downloading: downloading, then) } }
        guard free(downloading: downloading) else { return again() }
        guard ready, window.isVisible else { return then() }
        web.evaluateJavaScript("document.querySelector('#menu:not([hidden]), #packOptions:not([hidden])') === null") { [weak self] none, _ in
            guard let self else { return }
            if none as? Bool != false && self.free(downloading: downloading) { then() } else { again() }
        }
    }
    private func preview(_ id: String, token: Int, files: Bool) {
        guard let pack = packs.first(where: { $0.id == id && (files ? $0.canFilePreview : $0.canPreview) }) else { return }
        previewQueue.cancelAllOperations()
        previewQueue.addOperation {
            guard let url = try? self.published.preview(pack, files: files) else { return }
            DispatchQueue.main.async {
                self.call("packPreview", ["id": id, "token": token, "url": self.scheme.link(url)])
            }
        }
    }
    /// `offered`: the pack whose artwork for other apps' files was offered already, and `added` what the status line says of the
    /// apps that were added then, while no icons changed after all.
    private func reviewFiles(restore: Bool, offered: String? = nil, added: String = "") {
        let pack = offered.flatMap { id in packs.first { $0.id == id } } ?? fileSelection
        // The panel comes up once the offer and the search after it are over, as it does without them.
        if !restore, offered == nil,
            offerOthers(pack, files: true, then: { added in RunLoop.main.perform { self.reviewFiles(restore: false, offered: pack.id, added: added) } })
        { return }
        guard !working, !nativePanel else {
            status = "BetterIcon is busy. Try again in a moment."
            call("showError", ["id": "status", "message": shownStatus])
            return
        }
        if restore {
            followPlaces(forgetting: true)
            // Places that are gone without a trace count as deleted once nothing else is left.
            let places = prefs.filePlaces ?? []
            let gone = !places.isEmpty && chosenFilesLeft(anew: true) == false && within(1) { places.allSatisfy(\.isLost) } == true
            if gone {
                prefs.fileFolders = nil
                keepFoldersUpToDate(rescan: .none)
            }
            // With nothing left to put back there is nothing to choose: the pack is just no longer in use. With none in use, the user
            // may still know of a file that left its folder with the icon on it.
            if gone || fileIconsLeft(anew: true) == false && (prefs.filePlaces == nil || prefs.appliedFiles != Pack.defaults.id) {
                noteFiles(nil, places: gone ? [] : nil)
                status = "The original file icons are in use."
                render()
                return
            }
        }
        let artwork = published.fileArt(pack, includeFallbacks: true)
        let formats = published.formats.filter { restore || artwork[$0.Key] != nil }
        guard !formats.isEmpty || !pack.unlisted.isEmpty else { return }
        // macOS keeps a custom icon on each file, so the user chooses files, or folders to cover completely.
        let panel = NSOpenPanel()
        panel.message =
            restore
            ? "Choose the files that get their own icons back, or a folder for every file in it."
            : "macOS keeps a custom icon on each file. Choose files, or a folder to cover every file in it, now and as new ones appear."
        panel.prompt = "Choose"
        panel.allowsMultipleSelection = true
        panel.canChooseDirectories = true
        // A file of any type may take its opener's art, or have such an icon taken off or restored. Apps and other
        // packages are never offered.
        let store = AppIcons(install.state.appendingPathComponent("Project File Icons"))
        panel.allowedContentTypes = filePanelTypes(
            restore: restore, formats: formats,
            catchAll: !pack.unlisted.isEmpty || store.holdsRecords(outside: Set(published.formats.map(\.Key))))
        nativePanel = true
        let response = panel.runModal()
        nativePanel = false
        guard response == .OK else { return tellAdded(added) }
        changeFiles(panel.urls, pack: restore ? nil : pack, store, added)
    }
    /// Nothing changed after all. That apps were added on the way there is still to be told.
    private func tellAdded(_ added: String) {
        guard !added.isEmpty else { return }
        status = added + "No icons changed."
        render()
    }
    /// An Apply of this pack, or with nil a Restore, for files and folders the user chose. One window says what becomes of them and
    /// asks, as for apps, and the status line says what came of it. With nothing to change there is no window. The folders are kept up
    /// to date from an Apply on, until a Restore.
    private func changeFiles(_ urls: [URL], pack: Pack?, _ store: AppIcons, _ added: String) {
        let restore = pack == nil, engine = folderIcons, formats = published.formats
        let artwork = pack.map { published.fileArt($0, includeFallbacks: true) } ?? [:], lost = pack.map(published.lostFileArt) ?? []
        // The pack's art for the files of types outside the list, by the app that opens them by default.
        let others = pack?.unlisted ?? [:]
        // A package or an app is one item to Finder: BetterIcon never walks into it or keeps it up to date.
        let packages = urls.filter { (try? $0.resourceValues(forKeys: [.isPackageKey]).isPackage) == true }
        let chosen = urls.filter { !packages.contains($0) }
        let folders = chosen.filter { (try? $0.resourceValues(forKeys: [.isDirectoryKey]).isDirectory) == true }
        // The folders kept up to date, and each item, as FSEvents names the files in them, so the passes and the watcher agree.
        let real = Dictionary(urls.map { ($0, URL(fileURLWithPath: realFolderPath($0.path))) }) { first, _ in first }
        let kept = Dictionary((prefs.fileFolders ?? [:]).map { (realFolderPath($0.key), $0.value) }) { first, _ in first }
        // A file goes by a record of its own, from then on. One that is chosen beside a folder goes by the mark on it, as those in the
        // folder do, and so does one that has left its folder with the icon on it. One in a folder that is kept up to date is that folder's.
        let ways = Dictionary(grouping: chosen) { file -> Bool in
            guard folders.isEmpty else { return true }
            guard FolderIcons.isMarked(file), !(restore && store.hasRecord(file.path)), let path = real[file]?.path else { return false }
            return !kept.keys.contains { isIn(path, $0) }
        }
        let marked = ways[true] ?? []
        // Watched folders inside a chosen one keep their own pack, and an Apply leaves them to it. A Restore covers them too.
        let inner = { (place: URL, watched: [String]) in Set(restore ? [] : watched.filter { $0.hasPrefix(place.path + "/") }) }
        // `own`: the files that go by their records.
        let pass = { (item: URL, watched: [String], own: Set<String>, openers: FileOpeners, dry: Bool) -> FolderIconResult in
            guard let place = real[item] else { return FolderIconResult() }
            return restore ? engine.restore(place, dry: dry) : engine.apply(
                place, art: artwork, unlisted: others, lost: lost, openers: openers, skipping: inner(place, watched), dry: dry,
                gate: { own.contains($0.path) ? .skip : .go })
        }
        let watched = watchedPrefixes()
        // This reads and hashes the artwork for each chosen file, and asks Launch Services which app opens each file of another type:
        // off the main thread, so a large selection leaves the window responsive.
        background(
            folders.isEmpty ? "Looking at the chosen files…" : "Looking through \(PackLibrary.listing(folders.map(\.lastPathComponent), most: 3))…",
            work: { () -> (changes: FileChanges, plans: [FilePlan], own: Set<String>, left: FolderIconResult) in
                let openers = FileOpeners()
                let byRecord = { (files: [URL]) in
                    store.filePlans(
                        files, pack: pack ?? .defaults, artwork: artwork, lost: lost, formats: formats, restore: restore, unlisted: engine.unlisted,
                        openers: openers)
                }
                let single = byRecord(ways[false] ?? [])
                var plans = single.plans, own = Set<String>(), left = single.skipped + packages.map { .staying($0, .noDocument) }
                var changes = FileChanges(pack: pack?.shortTitle, items: plans.flatMap(\.files) + left)
                for item in marked {
                    guard let place = real[item] else { continue }
                    // Files in a folder, or beside one, that were chosen by themselves before still go by their records.
                    var there = (plans: [FilePlan](), skipped: [FileChanges.Item]())
                    if !folders.isEmpty, restore {
                        there.plans = [store.restorePlan(in: place)]
                    } else if !folders.isEmpty {
                        let inside = inner(place, watched)
                        there = byRecord(store.chosenFiles(in: place.path).files.map(\.url).filter { file in
                            let path = realFolderPath(file.path)
                            return !FolderIcons.isMarked(file) && !own.contains(path) && !inside.contains { isIn(path, $0) }
                        })
                        own.formUnion(there.plans.flatMap(\.apps).map { realFolderPath($0.url.path) })
                    }
                    let result = there.plans.flatMap(\.files).reduce(pass(item, watched, own, openers, true)) { $0 + $1.result }
                    if !restore, !folders.contains(item), there.skipped.isEmpty, result.have + result.restored == 0, result.left.isEmpty {
                        there.skipped = [.staying(item, engine.isLost(place, lost, openers) ? .lost : .noIcon)]
                    }
                    plans += there.plans
                    left += there.skipped
                    changes.items.append(.init(url: item, folder: folders.contains(item), result: there.skipped.reduce(result) { $0 + $1.result }))
                }
                return (changes, plans, own, left.reduce(FolderIconResult()) { $0 + $1.result })
            }
        ) { found in
            let all = found.changes.total, starts = pack.map { pack in folders.contains { kept[real[$0]?.path ?? ""] != pack.id } } == true
            if all.changed + all.restored > 0 || starts {
                guard self.agreed(ChangeList(found.changes), restore: restore) else { return self.tellAdded(added) }
            } else if let pack {
                // They have the pack's icon already, or can't have it.
                if all.have > 0 || !folders.isEmpty { self.noteFiles(pack, places: marked.isEmpty ? nil : Self.places(marked, restored: nil, engine)) }
                self.status = added + found.changes.outcome(all)
                return
            }
            // Before the pass touches a file, the watcher and the other passes stop working on these items: Restore holds
            // them still, and Apply gives the chosen folders this pack's art at once.
            let held = restore ? marked.compactMap { real[$0]?.path } : []
            self.hold(held, true)
            if let pack, !folders.isEmpty {
                for folder in folders { self.applyingFolders[folder.standardizedFileURL.path] = pack.id }
                self.keepFoldersUpToDate(rescan: .none)
            }
            let watchedNow = self.watchedPrefixes()
            /// The folders kept up to date once this is done.
            func keeping() -> [String: String] {
                var keeping = self.prefs.fileFolders ?? [:]
                for folder in folders {
                    // An earlier version, or a link, may have named the same folder another way.
                    let path = real[folder]?.path ?? folder.path
                    keeping = keeping.filter { restore ? !isIn(realFolderPath($0.key), path) : realFolderPath($0.key) != path }
                    if let pack { keeping[folder.standardizedFileURL.path] = pack.id }
                }
                return keeping
            }
            func end() {
                self.applyingFolders = [:]
                if !folders.isEmpty { self.keepFoldersUpToDate(rescan: .none) }
                // A restored folder is no longer watched now, so letting go of it puts nothing back.
                self.hold(held, false)
            }
            let staying = keeping(), before = restore ? (self.prefs.filePlaces ?? []).filter { staying[$0.path] == nil } : nil
            // A folder is let go before the first icon goes back. Otherwise the next start would undo a Restore that was cut off.
            let kept = self.prefs.fileFolders
            if restore, staying != kept ?? [:] {
                self.prefs.fileFolders = staying.isEmpty ? nil : staying
                self.savePrefs()
            }
            let started = self.background(
                "Updating file icons…",
                work: { () -> (FolderIconResult, [FilePlace]?) in
                    // A file another pass is changing now is done before this pass starts.
                    engine.exclusively {}
                    let openers = FileOpeners()
                    let result = marked.reduce(Self.change(found.plans, in: store)) { $0 + pass($1, watchedNow, found.own, openers, false) } + found.left
                    engine.letGo()
                    return (result, marked.isEmpty ? nil : Self.places(marked, restored: before, engine))
                }
            ) { result, places in
                let now = keeping()
                self.prefs.fileFolders = now.isEmpty ? nil : now
                if restore || !folders.isEmpty || result.have > 0 { self.noteFiles(pack, places: places) }
                end()
                self.status = found.changes.outcome(result)
            }
            if !started {
                if restore, self.prefs.fileFolders != kept {
                    self.prefs.fileFolders = kept
                    self.savePrefs()
                }
                end()
            }
        }
    }
    /// File icons were changed: this pack is in use from now on. After a Restore, with nil, none is once BetterIcon knows of no file
    /// left with such an icon, and where it can't tell, that is not known any more either. `places`: the folders, and the files that
    /// go by the mark on them, that have got such icons, or that have some left after a Restore.
    private func noteFiles(_ pack: Pack?, places: [FilePlace]? = nil) {
        if let places {
            // After a Restore these are all there are, but for the folders that are kept up to date.
            let others = (prefs.filePlaces ?? []).filter { place in
                (pack != nil || prefs.fileFolders?[place.path] != nil) && !places.contains { $0.path == place.path }
            }
            prefs.filePlaces = others + places
        }
        followPlaces(forgetting: pack == nil)
        if let pack { prefs.appliedFiles = pack.id } else {
            let left = fileIconsLeft(anew: true)
            if left != true { prefs.appliedFiles = left == nil ? nil : Pack.defaults.id }
        }
        savePrefs()
    }
    /// The places with such icons are followed to where they were renamed or moved, and a folder that is kept up to date stays so
    /// there. `forgetting`: with a Restore, those that were deleted are forgotten, and the files that have lost the mark, as one that
    /// was saved anew may have. Otherwise one may just be away for a moment.
    private func followPlaces(forgetting: Bool = false) {
        var folders = prefs.fileFolders ?? [:], now = [FilePlace]()
        let places = prefs.filePlaces ?? []
        // Versions up to 1.41 noted only the folders they keep up to date.
        let more = folders.keys.filter { path in !places.contains { $0.path == path } }.sorted()
        guard !places.isEmpty || !more.isEmpty, let found = within(1, { () -> [(place: FilePlace, now: FilePlace?)] in
            places.map { place in
                let now = place.now, over = forgetting && now.map { FolderIcons.isPlain(URL(fileURLWithPath: $0.path)) } == true
                return (place, over ? nil : now)
            } + more.map(FilePlace.init).map { ($0, $0) }
        }) else { return }
        for (place, there) in found {
            guard let there = there ?? (forgetting ? nil : place) else {
                folders[place.path] = nil
                continue
            }
            if there.path != place.path, let pack = folders.removeValue(forKey: place.path), folders[there.path] == nil { folders[there.path] = pack }
            if !now.contains(where: { $0.path == there.path }) { now.append(there) }
        }
        let other = folders != prefs.fileFolders ?? [:]
        guard other || now != prefs.filePlaces else { return }
        prefs.filePlaces = now
        prefs.fileFolders = folders.isEmpty ? nil : folders
        savePrefs()
        if other, watchedFolders != nil { keepFoldersUpToDate(rescan: .changed) }
    }
    /// The places of these files and folders, whose icons were just changed, as noteFiles takes them. `restored`: after a Restore,
    /// with the noted ones that are not kept up to date. It is each file then that still has such an icon, as a locked one does, and
    /// what is away.
    private static func places(_ items: [URL], restored: [FilePlace]?, _ engine: FolderIcons) -> [FilePlace] {
        let now = items.map { FilePlace($0.standardizedFileURL.path) }
        guard let restored else { return now }
        return (now + restored.filter { place in !now.contains { $0.path == place.path } }).flatMap { place -> [FilePlace] in
            guard fm.fileExists(atPath: place.path) else { return [place] }
            let left = engine.marked(in: URL(fileURLWithPath: place.path))
            // A folder stands for very many files, as on a disk that can't be changed any more.
            return left.count > 100 ? [place] : left.map { FilePlace($0.standardizedFileURL.path) }
        }
    }
    /// Change the files of these plans. What a Restore, or an opener without art, took off counts as restored.
    private static func change(_ plans: [FilePlan], in store: AppIcons) -> FolderIconResult {
        var sum = FolderIconResult()
        for plan in plans where !plan.apps.isEmpty {
            let going = plan.review.rows.filter(\.change)
            sum.left += plan.files.flatMap(\.result.left)
            do {
                let done = try store.perform(plan.review, apps: plan.apps, pack: plan.pack)
                if plan.review.restore { sum.restored += done.changed.count } else { sum.changed += done.changed.count }
                sum.left += going.compactMap { row in done.failed[row.app.url.path].map { (row.app.name, $0) } }
            } catch { sum.left += going.map { ($0.app.name, error is AppsChanged ? .because("changed in the meantime") : .of(error)) } }
        }
        return sum
    }
    /// The watched folders now, by real path.
    private func watchedPrefixes() -> [String] {
        folderLock.lock()
        defer { folderLock.unlock() }
        return folderArt.map(\.prefix)
    }
    /// Hold items still while the user's own Restore works on them, or let go of them.
    private func hold(_ paths: [String], _ on: Bool) {
        folderLock.lock()
        if on { heldFolders.formUnion(paths) } else { heldFolders.subtract(paths) }
        folderLock.unlock()
    }
    private enum FolderScan { case none, changed, all }
    /// Watch the folders kept up to date: those in the preferences, and those the user's own Apply works on now, each with
    /// its pack's art while the pack is on this Mac. A package is never kept. `.all` also brings the files of every folder
    /// up to date now, as at start; `.changed` those of the folders whose pack has other art now or came to this Mac, as
    /// after an edit, a download, an update or a refresh.
    private func keepFoldersUpToDate(rescan: FolderScan) {
        // The first pass after a start covers what changes before it.
        guard lookedAtDownloads || rescan == .none else { return }
        let engine = folderIcons
        var wanted = [String: (art: [String: URL], unlisted: [String: URL], lost: Set<String>)]()
        func want(_ path: String, _ id: String) {
            guard fm.fileExists(atPath: path), (try? URL(fileURLWithPath: path).resourceValues(forKeys: [.isPackageKey]).isPackage) != true,
                let pack = packs.first(where: { $0.id == id && $0.status != "Download" })
            else { return }
            // A pack without art for the listed formats still gets passes: they take BetterIcon's icons off files of
            // other types whose opener no longer gets art.
            wanted[realFolderPath(path)] = (published.fileArt(pack, includeFallbacks: true), pack.unlisted, published.lostFileArt(pack))
        }
        for (path, id) in prefs.fileFolders ?? [:] { want(path, id) }
        for (path, id) in applyingFolders { want(path, id) }
        folderLock.lock()
        var jobs = [FolderJob](), fresh = [FolderJob]()
        for (prefix, keeps) in wanted {
            if let same = folderArt.first(where: {
                $0.prefix == prefix && $0.art == keeps.art && $0.unlisted == keeps.unlisted && $0.lost == keeps.lost
            }) {
                jobs.append(same)
            } else {
                folderTokens += 1
                let job = FolderJob(prefix: prefix, art: keeps.art, unlisted: keeps.unlisted, lost: keeps.lost, token: folderTokens)
                jobs.append(job)
                fresh.append(job)
            }
        }
        // A file belongs to the innermost watched folder that holds it.
        jobs.sort { $0.prefix.count > $1.prefix.count || ($0.prefix.count == $1.prefix.count && $0.prefix < $1.prefix) }
        folderArt = jobs
        folderLock.unlock()
        let prefixes = jobs.map(\.prefix)
        if watchedFolders != prefixes {
            watchedFolders = prefixes
            folderWatcher.watch(prefixes.map { URL(fileURLWithPath: $0) })
        }
        let scan = rescan == .all ? jobs : rescan == .changed ? fresh : []
        guard !scan.isEmpty else { return }
        folderQueue.async { [weak self] in
            for job in scan {
                // Watched folders inside this one keep their own pack. The gate leaves each file to the folder that holds
                // it and to the user's own Restore, and stops this pass once its job is over.
                let inner = Set(prefixes.filter { $0.hasPrefix(job.prefix + "/") })
                _ = engine.apply(
                    URL(fileURLWithPath: job.prefix), art: job.art, unlisted: job.unlisted, lost: job.lost, openers: FileOpeners(),
                    skipping: inner
                ) { file in self?.folderGate(file, token: job.token) ?? .stop }
            }
            engine.letGo()
        }
    }
    /// Whether a pass started for the watched folder with this token may change a file now. It stops once the folder's job
    /// is over, because the folder was restored or its pack changed, and leaves a file to the user's own Restore that works
    /// on it and to a watched folder inside its own that holds it.
    private func folderGate(_ file: URL, token: Int) -> FolderIcons.Gate {
        folderLock.lock()
        defer { folderLock.unlock() }
        guard folderArt.contains(where: { $0.token == token }) else { return .stop }
        let path = file.path
        if heldFolders.contains(where: { path == $0 || path.hasPrefix($0 + "/") }) { return .skip }
        return folderArt.first(where: { path.hasPrefix($0.prefix + "/") })?.token == token ? .go : .skip
    }
    /// Called as files appear or change in a watched folder, on the watcher's own queue. Each file is handled as a folder
    /// pass handles it, with the art of the innermost watched folder that holds it. Files a pass does not reach (hidden, or
    /// in a hidden folder or a package), files the user's own Restore works on, and files no art of the folder concerns
    /// are left alone.
    private func keepUpToDate(_ files: [URL]) {
        // One batch asks Launch Services once per extension.
        let openers = FileOpeners()
        let engine = folderIcons
        var made = false
        for file in files where !file.lastPathComponent.hasPrefix(".") {
            engine.exclusively {
                folderLock.lock()
                let path = file.path
                let held = heldFolders.contains { path == $0 || path.hasPrefix($0 + "/") }
                let job = held ? nil : folderArt.first { path.hasPrefix($0.prefix + "/") }
                folderLock.unlock()
                guard let job else { return }
                let design = engine.artwork(for: file, in: job.art)
                // Without art for other types, a file of such a type, or of a listed format without a design here, matters
                // only while it carries BetterIcon's icon for one.
                guard design != nil || (!job.unlisted.isEmpty && engine.isUnlistedType(file)) || engine.carriesUnlisted(file),
                    !FolderIcons.tucked(file, below: job.prefix)
                else { return }
                if design != nil, (try? file.resourceValues(forKeys: [.isRegularFileKey]).isRegularFile) != true { return }
                if (try? engine.pass(file, art: job.art, unlisted: job.unlisted, lost: job.lost, openers: openers)) == .changed { made = true }
            }
        }
        // Most of these files are those an Apply under way has just changed: it goes on with its icons.
        if made { engine.letGo() }
    }
    /// Open a developer build with the launcher's own settings for it. `fromMenu`: from the menu bar's list.
    private func launch(_ build: DevBuild, fromMenu: Bool = false) {
        guard fm.isExecutableFile(atPath: build.program.path) else {
            report("This developer build is no longer installed. Choose Look now in Settings to look for your apps again.", fromMenu: fromMenu)
            return
        }
        openDevBuild(build) { error in
            if let error { self.report(error.localizedDescription, fromMenu: fromMenu) } else { self.window.orderOut(nil) }
        }
    }
    private func launch(_ app: AppEntry, fromMenu: Bool = false) {
        guard fm.fileExists(atPath: app.launchURL.path) else {
            report("This app was moved or removed. Choose Look now in Settings to look for your apps again.", fromMenu: fromMenu)
            return
        }
        let opening = AppCatalog.opening(app, among: apps, running: NSWorkspace.shared.runningApplications.compactMap(\.bundleURL))
        openApp(opening.url, opening.exact) { error in
            DispatchQueue.main.async {
                if let error { self.report(error.localizedDescription, fromMenu: fromMenu) } else { self.window.orderOut(nil) }
            }
        }
    }
    /// The one window before an Apply or a Restore, of apps or of files. `note`: what goes on after what it says of them.
    private func agreed(_ list: ChangeList, restore: Bool, _ note: String = "") -> Bool {
        alert(
            list.changes.heading, note, buttons: [restore ? "Restore" : "Apply", "Cancel"],
            tips: [restore ? "Put the original icons back now." : "Change these icons now. BetterIcon keeps the original ones.", "Close without changing any icons."],
            changes: list) == 0
    }
    /// Apply icons and every Restore, of all apps or with `only` of one. One window says what changes and asks, and the status line
    /// says what came of it. With nothing to change there is no window. `offered`: the pack whose icons for other apps were offered
    /// already, and `added` what the status line says of the apps that were added then, while no icons changed after all.
    private func review(restore: Bool, only: String?, offered: String? = nil, added: String = "") {
        guard !working else { return }
        let pack = offered.flatMap { id in packs.first { $0.id == id } } ?? selected
        // With icons beyond ArtCraft on, the pack's art for other apps on this Mac is offered first. Once they are added,
        // the pack has their art and the review lists them.
        if !restore, only == nil, offered == nil,
            offerOthers(pack, files: false, then: { self.review(restore: false, only: nil, offered: pack.id, added: $0) }) { return }
        // Putting icons back after updates pauses until this review is applied or cancelled. The pause first waits
        // for a pass under way, so the review shows the apps as that pass left them and nothing changes them before
        // the reviewed plan is applied.
        reviewing = true
        let places = self.places, search = self.search, keeper = self.keeper, icons = self.icons, state = install.state
        let finish = {
            self.reviewing = false
            keeper.resume()
        }
        // What the user chose, as the window names it now.
        let again = !restore ? "Apply icons" : only.map { Craft.isCustom($0) ? "Restore original icon" : "Restore ArtCraft default" }
            ?? (pack.isDefault ? "Restore ArtCraft defaults" : "Restore app defaults")
        let failed: (Error) -> Void = { error in
            finish()
            self.status = (error is AppsChanged ? "Your apps changed while this window was open. No icons changed." : "No icons changed. " + Self.sentence(error.localizedDescription))
                + " Choose \(again) again."
        }
        // An app that is none of BetterIcon's can have its icon all the same. A Restore covers it.
        let covered = { (found: AppSearch.Answer) -> [AppEntry] in
            found.apps + (restore ? icons.strays(in: found.places, beside: found.apps, bundles: found.bundles) : [])
        }
        let started = background(
            "Looking at your apps…",
            work: { () -> (plan: Review, places: [AppCatalog.Place], moved: [String: String]) in
                keeper.pause()
                let found = search.answer(places), moved = try icons.follow(covered(found), wait: 10)
                return (icons.review(
                    apps: covered(found), pack: pack, scope: nil, restore: restore, only: only.map { [$0] }, left: found.left), found.places, moved)
            }, done: { reviewed in
            self.followed(reviewed.moved)
            let title = only.map { Craft.customTitle($0) ?? Craft.displayName($0) }, missing = Self.leftOut(reviewed.plan.left)
            var rows = reviewed.plan.rows, changes = IconChanges(rows, pack: restore ? nil : pack, only: title)
            // Every app has the pack's icon already. The pack is in use from now on, with nothing to ask or to change.
            let settled = !restore && rows.allSatisfy { !$0.change || $0.current }
            if !restore, !changes.any {
                finish()
                self.status = added + changes.outcome + missing
                return
            }
            let pictures = restore ? [:] : icons.pictures(rows)
            if changes.any, !settled {
                // Once the question is on screen.
                DispatchQueue.global(qos: .userInitiated).asyncAfter(deadline: .now() + 0.3) { _ = together(Array(pictures.values)) { $0.value } }
                // An app that macOS did not let BetterIcon change is likely to stay as it is again.
                let refused = changes.apps.filter { $0.items.contains { $0.stays == nil && self.outstanding[$0.path] == "" } }.map(\.name)
                let list = ChangeList(changes)
                guard self.agreed(
                    list, restore: restore,
                    (refused.isEmpty ? "" : " macOS didn’t let BetterIcon change \(PackLibrary.listing(refused, most: 3)) before. \(IconChanges.allow)") + missing)
                else {
                    finish()
                    self.tellAdded(added)
                    return
                }
                if !list.shared {
                    rows.removeAll { $0.app.scope == .shared }
                    changes.leaveOutShared()
                }
            }
            // With every app in one location, the pack is for that one: a new app elsewhere does not get it by itself.
            let scopes = Set(rows.map(\.app.scope)), plan = Review(
                rows: rows, scope: scopes.count == 1 ? scopes.first : nil, restore: restore, only: only.map { [$0] }, left: reviewed.plan.left, pictures: pictures)
            let applying = self.background(
                restore ? "Restoring the original icons…" : "Applying the icons…",
                // In the places the review is about, whichever others have answered since.
                work: { () -> IconResult in
                    if settled { return IconResult(changed: rows.filter(\.change).map(\.app.url.path)) }
                    let found = search.answer(reviewed.places)
                    guard found.left.isEmpty else {
                        let names = Self.listing(AppCatalog.names(found.left))
                        throw Problem("\(names) \(found.left.count == 1 ? "does" : "do") not answer any more.")
                    }
                    let apps = covered(found)
                    guard restore, only == nil else { return try icons.perform(plan, apps: apps, pack: pack) }
                    // Noted before the first icon goes back, for a start after BetterIcon was ended midway.
                    try updatePreferences(state) { $0.restoring = scopes.map(\.rawValue).sorted() }
                    do { return try icons.perform(plan, apps: apps, pack: pack) } catch {
                        // Nothing was changed.
                        _ = try? updatePreferences(state) { $0.restoring = nil }
                        throw error
                    }
                },
                done: { result in
                finish()
                self.scheme.reset()
                // With nothing left to put back, the original icons are in use, also when no app was there to restore.
                let originals = restore && only == nil && !result.othersKept && !rows.contains(where: \.isOurs)
                // Only now does the Launcher adopt the pack.
                self.savePrefs(
                    adding: restore ? result.defaults : [], removing: restore ? [] : result.changed,
                    applied: {
                        $0.noteApplied(plan, result, pack: pack)
                        if originals { $0.useOriginals() }
                    })
                if restore {
                    for path in result.changed + result.defaults { self.outstanding[path] = nil }
                    if originals { self.outstanding.removeAll() }
                } else {
                    // A manual Apply tries again the apps on which macOS refused to put an icon back, now.
                    self.outstanding.removeAll()
                    self.reportedKeepErrors.removeAll()
                    self.keeper.forgetRefusals()
                    // Those it refuses now, and that have no icon of BetterIcon's yet, are named beside this result until they get it.
                    for row in rows where result.declined.contains(row.app.url.path) && icons.awaitsIcon(row.app) { self.outstanding[row.app.url.path] = "" }
                    self.keeper.request(nil)
                }
                changes.note(result.failed, told: Set(self.outstanding.keys))
                // One app can have had its original icon already.
                let same = title.flatMap { result.changed.isEmpty && !result.defaults.isEmpty && changes.left.isEmpty ? "\($0) has its own icon already." : nil }
                self.status = (settled ? added : "") + (originals ? "The original icons are in use." + changes.left : same ?? changes.outcome) + missing
                // Apps that came meanwhile show, and apps folders that appeared are watched from now on.
                self.sweep()
            }, onError: failed)
            if !applying {
                finish()
                self.status = "BetterIcon is busy. Try again in a moment."
            }
        }, onError: failed)
        if !started {
            finish()
            status = "BetterIcon is busy. Try again in a moment."
            call("showError", ["id": "status", "message": shownStatus])
        }
    }
    private func editor(_ mode: String, group: String = "apps") {
        // Its images are looked at again, so one that was lost since is shown as lost.
        if mode != "new" { library.recheck((group == "files" ? fileSelection : selected).id) }
        let pack = group == "files" ? fileSelection : selected
        guard mode == "new" || (!pack.isDefault && (mode != "edit" || pack.personal)) else { return }
        editing = mode == "edit" ? pack : nil
        editingGroup = group
        // A personal pack stores one image per format, so each can be replaced on its own.
        files = mode == "new" ? [:] : storedFiles(pack)
        cleared = []
        modal = true
        let name = mode == "edit" ? pack.name : library.copyName(mode == "new" ? .defaults : pack)
        var hints = [String: String]()
        labels = [:]
        for app in Craft.names { labels[app] = Craft.displayName(app) }
        // An app the user added has a row for its icon and one for the files it opens, which have no list of their own.
        let added = Craft.custom
        for app in added {
            let title = Craft.customTitle(app.key) ?? app.name
            labels[app.key] = title
            labels[sharedFileArt + app.key] = title + " files"
            hints[sharedFileArt + app.key] = "The file types \(title) opens by default"
        }
        for format in published.formats {
            labels[format.Key] = "\(format.label) (\(Craft.displayName(format.Application)))"
            hints[format.Key] = format.extensions.joined(separator: ", ")
        }
        // An app's art for the file types outside the list has a row of its own while the pack has such art, also when it has
        // lost it.
        // Art for an app that is not added here has no row: it stays in the pack as it is.
        let lost = mode == "new" ? [] : pack.lost.items
        let others = lost.union(files.keys).filter { $0.hasPrefix(sharedFileArt) && Craft.names.contains(String($0.dropFirst())) }.sorted()
        for key in others {
            let app = Craft.displayName(String(key.dropFirst()))
            labels[key] = "Other \(app) files"
            hints[key] = "File types outside BetterIcon’s list that \(app) opens by default"
        }
        var names = files.mapValues(\.lastPathComponent)
        // What the edited pack has lost stays in it until the user chooses another image or clears the row.
        if editing != nil { for item in lost { names[item] = "Missing or damaged" } }
        call(
            "editor",
            [
                "info": [
                    "apps": Craft.names + added.map(\.key) + published.formats.map(\.Key) + others + added.map { sharedFileArt + $0.key },
                    "edit": editing != nil, "files": names,
                    "labels": labels, "hints": hints, "name": name, "author": mode == "new" ? "" : pack.author,
                ] as [String: Any]
            ])
    }
    private func importPack(zip: Bool) {
        guard let source = chooseFile("Choose a \(zip ? "ZIP file" : "folder") with an icon pack.", folder: !zip, zip: zip) else { return }
        background("Importing icon pack…", work: { () -> (id: String, unused: [String]) in
            var unused = [String]()
            let id = try self.library.importPack(source) { unused = $0 }
            return (id, unused)
        }) { done in
            self.selectSaved(done.id, "Icon pack imported.", unused: done.unused)
        }
    }
    // A saved pack becomes the choice in the list it was made from, when it has artwork for that list. An import goes by what the
    // pack has for the apps BetterIcon changes here: with nothing for them it leaves both choices as they are, and says what it
    // has. `unused`: the images an import had no use for.
    private func selectSaved(_ id: String, _ message: String, group: String = "apps", unused: [String]? = nil) {
        let pack = packs.first { $0.id == id }, icons = pack?.hasIcons != false, files = pack?.hasFileArt == true
        let forFiles = unused != nil ? files && !icons : group == "files" ? pack?.canFiles == true : pack?.canApps == false
        if forFiles { prefs.fileSelected = id } else if unused == nil || icons { prefs.selected = id }
        rangeForSelection()
        var told = [message]
        if let pack, let unused {
            if !icons, let others = otherApps(pack, chosen: false) ?? (files ? nil : otherApps(pack, files: true, chosen: false)) {
                if !files { told = ["Saved \(pack.name)."] }
                told.append((files ? "It also " : "It ") + others.text)
            }
            if let note = PackLibrary.unusedNote(unused) { told.append(note) }
        }
        // A change to something else leaves what the pack has lost in it.
        if let note = pack?.leftOutNote(files: forFiles, formats: published.formats) { told.append(note) }
        status = told.joined(separator: " ")
        savePrefs()
        // An edited pack's folders follow its new art at once.
        keepFoldersUpToDate(rescan: .changed)
        removeUnusedArtwork()
    }
    private func exportPack(_ chosen: Pack) {
        guard chosen.personal else { return }
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.zip]
        panel.nameFieldStringValue = chosen.name + ".zip"
        nativePanel = true
        let ok = panel.runModal() == .OK
        nativePanel = false
        guard ok, let url = panel.url else { return }
        // Its images are looked at again, so one that was lost since is named.
        library.recheck(chosen.id)
        guard let pack = packs.first(where: { $0.id == chosen.id }) else { return }
        background("Exporting " + pack.name + "…", work: { try self.library.export(pack, to: url) }) { _ in
            // An item that has lost its image is not in the ZIP either.
            self.status = (["Exported " + url.lastPathComponent + "."]
                + [false, true].compactMap { pack.leftOutNote(files: $0, formats: self.published.formats) }
                + [self.lostOthers(pack)].compactMap { $0 }).joined(separator: " ")
        }
    }
    /// The images a personal pack has lost for apps that are not added here, as a sentence, or nil. The editor has no rows to
    /// choose them again in.
    private func lostOthers(_ pack: Pack) -> String? {
        let here = search.result.bundles.map { $0.deletingPathExtension().lastPathComponent }
        let lost = pack.lost.beyond.map { item -> (app: String, item: String) in
            let forFiles = item.hasPrefix(sharedFileArt), key = forFiles ? String(item.dropFirst()) : item
            let app = here.first { Craft.beyondKey($0) == key } ?? key
            return (app, app + (forFiles ? " files" : ""))
        }
        guard !lost.isEmpty else { return nil }
        let names = lost.map(\.item).sorted { $0.localizedCaseInsensitiveCompare($1) == .orderedAscending }
        return "Left out, for \(Set(lost.map(\.app)).count == 1 ? "an app that isn’t" : "apps that aren’t") added here: \(PackLibrary.listing(names, most: 3)). "
            + "The \(names.count == 1 ? "image is" : "images are") missing or can’t be read."
    }
    private func storedFiles(_ pack: Pack) -> [String: URL] { published.storedFiles(pack) }
    /// The pack the Launcher shows: the one that was applied last, while it is on this Mac, or the original icons.
    private var appliedBasis: Pack {
        (packs + builtins).first { $0.id == prefs.appliedPack && $0.status != "Download" && !$0.isDefault } ?? .defaults
    }
    /// `now`: the icon was chosen on a Launcher tile. It is saved in the pack the Launcher shows, which is the applied one
    /// and not the one Manage Icons has selected, and goes onto that app at once. A published pack gets a personal copy,
    /// and with the original icons applied the icon starts a pack of the user's own. In a pack's preview the icon is saved
    /// in the selected pack, and Apply icons puts it to use.
    private func chooseIcon(_ craft: String, now: Bool = false) {
        // Several apps count as this one since an earlier version. Which ones the user means has to be known first, also while
        // a folder that does not answer keeps the app from getting its identity (noteAddedApps).
        if now, var app = Craft.addedApps.first(where: { $0.key == craft }) {
            if app.copies.isEmpty {
                app = app.seen(apps) { _ in true }.app
                app.ask = Set(app.copies.map { $0.bundleID.lowercased() }).count > 1
            }
            if app.ask == true { return afterChanges { self.askWhich(app) { self.chooseIcon(craft, now: true) } } }
        }
        let app = Craft.displayName(craft)
        guard Craft.names.contains(craft) || Craft.isCustom(craft),
            let url = chooseFile(now ? "Change \(IconChanges.of(app)) icon now (saved in \(changing?.name ?? savedName(appliedBasis)))"
                : "Edit \(IconChanges.of(app)) icon in \(savedName(selected))")
        else { return }
        if now { return change(craft, to: url) }
        library.recheck(selected.id)
        let pack = selected, name = savedName(pack)
        var assignments = storedFiles(pack)
        assignments[craft] = url
        let newFiles = assignments
        background(
            "Saving " + app + " artwork…",
            work: {
                try self.library.store(
                    name: name, author: pack.author, files: newFiles, editing: pack.personal ? pack : nil)
            }
        ) { self.selectSaved($0, app + " artwork saved. Apply icons to change the installed app.") }
    }
    /// The name of the pack that an icon chosen in this one is saved in.
    private func savedName(_ pack: Pack) -> String { pack.personal ? pack.name : library.copyName(pack) }

    // ---- The icon changes of the Launcher (IconQueue) ----
    private var chosenIcons: URL { install.state.appendingPathComponent("chosen-icons") }
    private let changeQueue = DispatchQueue(label: "com.omegadarling.bettericon.icon-changes", qos: .userInitiated)
    /// An icon was chosen for an app on its tile, or with nil its own one asked back there, which was the decision: there is no review. The
    /// tile shows it at once, and it goes onto the app in its turn, beside whatever the user does meanwhile. The other apps stay as they are.
    /// The Launcher shows the pack the icon is saved in from then on: it is the applied one with the chosen icon in it.
    private func change(_ craft: String, to image: URL?) {
        if changing == nil {
            // Putting icons back after updates waits until all are done, as during a review.
            reviewing = true
            let pack = appliedBasis
            changing = Changing(pack: pack, name: savedName(pack), chosen: selected.id == pack.id ? pack.id : nil)
        }
        let change = IconChange(craft: craft, name: Craft.displayName(craft), image: image)
        // The copies of an app whose icon is being written can't be looked at. The change is for the same ones.
        let copies = changes.shown(craft)?.copies, apps = self.apps, writer = self.writer, folder = chosenIcons
        changes.add(change)
        DispatchQueue.global(qos: .userInteractive).async {
            let seen = writer.look(at: change, among: apps, copies: copies, folder)
            onMain {
                self.changes.looked(at: seen)
                if self.goesOn { self.render() }
                self.writeChanges()
            }
        }
        // The picture comes before the words, unless it takes a while.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.1) { if self.changes.isNew(change), self.goesOn { self.render() } }
    }
    /// The next of the changes go onto their apps, away from the window's thread. After the last one it is told what came of them.
    private func writeChanges() {
        guard let now = changing, changes.writing.isEmpty else { return }
        let step = changes.next()
        guard let first = step.first else { return changes.isEmpty ? changesDone() : () }
        if let problem = first.problem {
            changes.failed { $0.name + ": " + Self.sentence(problem) }
            return writeChanges()
        }
        let writer = self.writer, places = self.places
        changeQueue.async {
            let done = writer.write(step, into: now.pack, named: now.name, places: places)
            onMain { self.wrote(step, done) }
        }
    }
    /// These are on their apps, or something kept them from it.
    private func wrote(_ step: [IconChange], _ done: IconWriter.Written) {
        followed(done.moved)
        if let pack = done.pack {
            changing?.pack = pack
            changing?.largest = done.largest
        }
        changing?.left += done.left.filter { place in changing?.left.contains(place) == false }
        if let plan = done.plan, let result = done.result {
            if plan.restore, !result.defaults.isEmpty {
                savePrefs(adding: result.defaults, applied: { $0.noteApplied(plan, result, pack: .defaults) })
            } else if let pack = done.pack, !result.changed.isEmpty {
                savePrefs(removing: result.changed, applied: { $0.noteChosen(plan, result, pack: pack) })
            }
            for path in result.changed + result.defaults { outstanding[path] = nil }
            for row in plan.rows where !plan.restore && result.declined.contains(row.app.url.path) && icons.awaitsIcon(row.app) {
                outstanding[row.app.url.path] = ""
            }
            // New addresses make WebKit draw these apps' icons as they are now.
            scheme.replace(result.changed.map { URL(fileURLWithPath: $0) })
            changes.done(step.map { IconQueue.Outcome($0, plan, result, pack: done.pack?.name) })
        } else if let problem = done.problem {
            let why = Self.sentence(problem.localizedDescription)
            changes.failed { change in
                done.pack.map { "The icon is saved in \($0.name), but \(change.name) was left as it is. \(why)" } ?? "\(change.name): \(why)"
            }
        }
        // The pack has the image by now. A copy that has never had an icon of BetterIcon's, and did not get this one, goes on showing its own.
        if done.pack != nil {
            let changed = Set(done.result?.changed ?? [])
            let without = step.flatMap { $0.copies ?? [] }.filter { !changed.contains($0) && !icons.hasRecord($0) && fm.fileExists(atPath: $0) }
            if !without.isEmpty { savePrefs(adding: without) }
        }
        if !changes.isEmpty, goesOn { render() }
        writeChanges()
    }
    /// All of them are done: what came of them is told, and whatever waited for them goes on.
    private func changesDone() {
        // A pack that is being loaded in Manage Icons has the status line. It is told after that (background).
        guard let all = changing, !working || afterwards != nil else { return }
        changing = nil
        reviewing = false
        keeper.resume()
        if let largest = all.largest {
            // Manage Icons stays with the pack it shows. Where that was the one in use, it is now the one that has the icons.
            if selected.id == all.chosen, prefs.appliedPack == all.pack.id { prefs.selected = all.pack.id }
            if selected.id == all.pack.id { rangeForSelection(largest: largest) }
            savePrefs()
            // An edited pack's folders follow its new art at once.
            keepFoldersUpToDate(rescan: .changed)
        }
        let wrong = changes.outcomes.contains(where: \.isWrong), line = changes.line(told: Set(outstanding.keys)) + Self.leftOut(all.left)
        changes = IconQueue()
        status = line
        changeProblem = wrong ? line : nil
        if let quitting { return quitting() }
        let then = afterwards
        afterwards = nil
        if then != nil {
            working = false
            call("busy", ["message": "", "light": false])
        }
        render()
        try? fm.removeItem(at: chosenIcons)
        keeper.request(nil)
        // Apps that came meanwhile show, and apps folders that appeared are watched from now on.
        sweep()
        removeUnusedArtwork()
        // While the window is hidden nobody sees what went wrong, and what waited has the status line at once.
        if wrong, then != nil || window?.isVisible != true { alert("BetterIcon", line, buttons: ["OK"]) }
        then?()
    }
    /// Whatever else changes icons, packs or the added apps comes after the icon changes that are on the way, before it has read anything of
    /// these. It holds the window until they are done.
    private func afterChanges(_ then: @escaping () -> Void) {
        guard changing != nil else { return then() }
        guard !working else { return }
        working = true
        light = false
        afterwards = then
        call("busy", ["message": IconQueue.finishing, "light": false])
    }

    // MARK: Icons beyond ArtCraft
    // BetterIcon changes nothing of another app's unless the user turns this on in Settings and adds the app there. An
    // added app is one more app everywhere else: it has a tile in the Launcher, rows in the pack editor and art in packs,
    // under the key its name gives it. Which of this Mac's apps it is goes by the bundle ID and the file (AddedApp).
    // Removing it gives the app and its files their own icons back and uninstalls nothing.
    /// Names in a sentence: A, A and B, or A, B and C.
    static func listing(_ names: [String]) -> String {
        names.count < 3 ? names.joined(separator: " and ") : names.dropLast().joined(separator: ", ") + " and " + (names.last ?? "")
    }
    /// Save the setting, the added apps' names, what identifies them and the places of those outside the folders BetterIcon
    /// looks in. What belongs to none of the names goes, so an app that leaves is forgotten where it was.
    private func saveBeyond(on: Bool, names: [String], apps: [AddedApp], places: [String]) throws {
        // Two apps can have one name, which is there twice then.
        var left = names
        let known = apps.filter { app in left.firstIndex(of: app.name).map { left.remove(at: $0) } != nil }
        let all = known + left.map { AddedApp(key: "", name: $0) }
        var kept = [String]()
        for place in places where !kept.contains(place) && all.contains(where: { $0.isAt(place) }) { kept.append(place) }
        try Choices.update(install.state) {
            $0.beyondArtCraft = on
            $0.customApps = names.isEmpty ? nil : names
            $0.customAppPlaces = kept.isEmpty ? nil : kept
            $0.addedApps = known.isEmpty ? nil : known
        }
        beyondOn = on
        beyondNames = names
        beyondApps = known
        beyondPlaces = kept
    }
    /// Save the setting and the added apps, and take them into use: the apps and the packs' art for them come and go with
    /// them. What identifies the apps is `apps`, and the places of those outside the folders BetterIcon looks in are `places`,
    /// or what was kept so far. The installed apps are then found again, and `then` runs once they are, also when a place does
    /// not answer. `adding`: the user has just chosen an app to add, and hears in a window when the choice can't be saved.
    private func useBeyond(
        on: Bool, names: [String], apps: [AddedApp]? = nil, places: [String]? = nil, told: String?, adding: Bool = false,
        then: (() -> Void)? = nil
    ) {
        do { try saveBeyond(on: on, names: names, apps: apps ?? beyondApps, places: places ?? beyondPlaces) } catch {
            let problem = "Could not save this choice: " + error.localizedDescription
            if adding { return notAdded(problem) }
            report(problem)
            render()
            return
        }
        unfound = []
        // An app that was chosen again where it was before may only just be back there.
        guard Craft.useKnown(state: install.state, catalog: install.artcraftCatalog) || adding else {
            if let told { status = told }
            render()
            then?()
            return
        }
        // The choice shows with the packs' art for these apps, and the apps follow it. Whoever added the app goes on meanwhile. The Apply that
        // follows the apps it offered holds the window.
        listAgain(holding: then != nil && !adding) {
            if let told { self.status = told }
            // Folders kept up to date follow at once: an app that left no longer gives its files its art.
            self.keepFoldersUpToDate(rescan: .changed)
            self.refresh()
            self.render()
            if let then { self.whenFound(holding: !adding, then) }
        }
    }
    /// Read the packs again that are on this Mac, now that BetterIcon knows other apps, and go on. With `holding` the window waits.
    private func listAgain(holding: Bool, _ then: @escaping () -> Void) {
        let changes = listChanges, published = self.published, read = { try? published.list() }
        let use = { (rows: [Pack]?) in
            // A download that ended meanwhile may be missing in these.
            guard changes == self.listChanges else { return self.listAgain(holding: holding, then) }
            if let rows { self.builtins = rows }
            then()
        }
        if holding, background(Self.finding, light: true, work: read, done: use) { return }
        DispatchQueue.global(qos: .userInitiated).async {
            let rows = read()
            DispatchQueue.main.async { use(rows) }
        }
    }
    /// A search has seen every place. Where each added app is now and which file it is there is noted, by which BetterIcon knows
    /// the app again once it is renamed or moved. The names that an earlier version saved get their identity here, once each:
    /// every program with exactly that name, or what the record of its icon says of an app that was renamed before. Apps that
    /// have left their places are looked for. Returns whether the page has something new to show.
    private func noteAddedApps() -> Bool {
        let before = Craft.addedApps
        // The checks run several of these in one process.
        guard beyondOn, before.allSatisfy({ beyondNames.contains($0.name) }) else { return false }
        // One that still runs from the Trash was thrown away.
        let apps = self.apps.filter { !AppCatalog.thrownAway($0.launchURL) }
        let missing = Set(before.map(\.key).filter { key in !apps.contains { $0.craft == key } }), news = missing != unfound
        unfound = missing
        guard !settling else { return news }
        let catalog = install.catalog, folders = prefs.folders, here = Set(apps.map { $0.launchURL.standardizedFileURL.path })
        let records = before.contains(where: \.copies.isEmpty) ? icons.recorded().filter(\.isApp) : []
        var after = [AddedApp](), moved = [String: String](), fresh = Set<String>()
        for app in before {
            var start = app
            if app.copies.isEmpty {
                // Where the user chose it says most about which app it is. While that folder is away, or the app there can't be read,
                // only a record can tell. One that is gone from there was moved, which the earlier version did not note.
                let away = beyondPlaces.filter { app.isAt($0) && !here.contains($0) }, seen = !missing.contains(app.key)
                let known = records.filter { away.isEmpty ? !seen && app.isAt($0.path) : away.contains($0.path) }
                guard !known.isEmpty || seen && away.allSatisfy({ isGone($0) }) else {
                    after.append(app)
                    continue
                }
                start.copies = known.map { AddedApp.Copy(bundleID: $0.bundleID, path: $0.path, file: $0.file) }
            }
            var (now, went) = start.seen(apps) { copy in
                // One that only ran from where it was, or sat in the Dock, leaves nothing behind. Another one was deleted when
                // it is gone from its folder. The folder has just answered.
                guard let path = copy.path, beyondPlaces.contains(path) || catalog.holds(URL(fileURLWithPath: path), extraFolders: folders)
                else { return true }
                return isGone(path, copy.file)
            }
            if app.copies.isEmpty { fresh.insert(app.key) }
            // An earlier version took several programs with this name for the app.
            let several = Set(now.copies.map { $0.bundleID.lowercased() }).count > 1
            now.ask = several && (app.copies.isEmpty || app.ask == true) ? true : nil
            after.append(now)
            moved.merge(went) { _, last in last }
        }
        let gone = after.contains { app in app.copies.contains { !here.contains($0.path ?? "") } }
        guard gone || !fresh.isEmpty else {
            take(after, moved)
            return news
        }
        // The rest looks at apps that can be on any disk, and asks Launch Services. A copy that was only found while it ran, or
        // in the Dock, is in none of the places a search looks into. It is looked for where it was from now on.
        settling = true
        let apart = Set(after.flatMap(\.copies).compactMap(\.path).filter { path in
            !here.contains(path) && !beyondPlaces.contains(path) && !catalog.holds(URL(fileURLWithPath: path, isDirectory: true), extraFolders: folders)
        })
        let icons = self.icons, designs = Set(published.formats.map(\.Key))
        let files = AppIcons(install.state.appendingPathComponent("Project File Icons"))
        DispatchQueue.global(qos: .utility).async { [after, moved, fresh, here] in
            // Nil while another operation is under way: the names then wait for the next search.
            let undone = Self.undoMixUps(after.filter { fresh.contains($0.key) }, among: after, icons, files, designs: designs)
            var found = undone == nil ? after.filter { !fresh.contains($0.key) } : after, went = moved
            for (index, app) in found.enumerated() {
                for (number, copy) in app.copies.enumerated() where !here.contains(copy.path ?? "") {
                    guard let path = copy.path else { continue }
                    if apart.contains(path), within(5, { AppCatalog.appID(URL(fileURLWithPath: path, isDirectory: true)).map { sameID($0, copy.bundleID) } }) == true {
                        went[path] = path
                    } else if let there = Self.trace(path, copy.bundleID, copy.file, icons) {
                        found[index].copies[number].path = there.path
                        found[index].copies[number].file = fileID(there.path)
                        went[path] = there.path
                    }
                }
            }
            DispatchQueue.main.async { [weak self, found, went] in
                guard let self else { return }
                self.settling = false
                // What the user has said of an app meanwhile stands.
                let same = Craft.addedApps.filter(before.contains).map(\.key)
                let noted = self.take(found.filter { same.contains($0.key) }, went)
                if let note = undone?.note {
                    self.status = note
                    self.scheme.reset()
                    if !self.working { self.render() }
                }
                // A bundle with the same letters can belong to an app whose bundle ID is known now, and a traced one is found
                // where it went.
                if noted, undone != nil && !fresh.isEmpty || went.count > moved.count { self.sweep() }
            }
        }
        return news
    }
    /// Take over what was found out about added apps, as far as they are still added. `moved`: where a copy went from a path. An
    /// app that left the folders BetterIcon looks in is found where it is from now on. Returns whether it is saved.
    @discardableResult private func take(_ found: [AddedApp], _ moved: [String: String]) -> Bool {
        let added = Set(Craft.addedApps.map(\.key))
        guard beyondOn else { return false }
        var all = beyondApps
        for app in found where added.contains(app.key) {
            if let at = all.firstIndex(where: { $0.key == app.key }) { all[at] = app } else { all.append(app) }
        }
        let outside = moved.values.sorted().filter { !install.catalog.holds(URL(fileURLWithPath: $0, isDirectory: true), extraFolders: prefs.folders) }
        let places = beyondPlaces + outside
        guard all != beyondApps || places != beyondPlaces else { return true }
        do { try saveBeyond(on: beyondOn, names: beyondNames, apps: all, places: places) } catch {
            NSLog("BetterIcon could not note where the added apps are: %@", error.localizedDescription)
            return false
        }
        Craft.useCustom(beyondNames, places: beyondPlaces, known: beyondApps)
        return true
    }
    /// Where an app went that is no longer at this path: Launch Services knows one with its bundle ID that is the same file, or,
    /// moved to another disk, has the very icon on it that BetterIcon put on this one. Nil also while the disk of such an app
    /// does not answer.
    private static func trace(_ path: String, _ bundleID: String, _ file: UInt64?, _ icons: AppIcons) -> URL? {
        within(5) {
            // Another copy can be in its place, such as a new version that got its name.
            let others = AppCatalog.others(bundleID).filter { $0.path != path }, there = fileID(path)
            guard !others.isEmpty, there == nil || there != file
                && (file != nil || AppCatalog.appID(URL(fileURLWithPath: path, isDirectory: true)).map({ sameID($0, bundleID) }) != true)
            else { return nil }
            return others.first { url in
                // Nothing inside an app is read until it seems to be the one: macOS can ask the user first.
                let same = file != nil && fileID(url.path) == file || !icons.hasRecord(url.path) && icons.wears(url, path)
                return same && AppCatalog.appID(url).map { sameID($0, bundleID) } == true
            }
        } ?? nil
    }
    /// What earlier versions had mixed up: the apps that have their own icons again, and those whose files alone do. Each with
    /// the added app it was taken for. And what went wrong.
    private struct Undone {
        var apps = [(name: String, taken: String)](), files = [(name: String, taken: String)](), errors = [String]()
        /// What the status line says of it, or nil when nothing changed.
        var note: String? {
            let because = "whose name has the same letters."
            if apps.count == 1 {
                return "\(apps[0].name) has its own icon again. An earlier version of BetterIcon gave it the one of \(apps[0].taken), " + because
            }
            if !apps.isEmpty {
                return "\(Application.listing(apps.map(\.name))) have their own icons again. An earlier version of BetterIcon gave them the ones of apps whose names have the same letters."
            }
            return files.first.map {
                "The files that open in \($0.name) have their own icons again. An earlier version of BetterIcon gave them those of \($0.taken), " + because
            }
        }
    }
    /// Versions up to 1.41 told the added apps apart by the letters of their names alone, so the icon of Notepad++ went onto
    /// Notepad too, and its file art onto the files that Notepad opens. When an app gets its identity, such others get their own
    /// icons back, once. Nil when another operation kept BetterIcon from it. An app that could not be changed keeps its record,
    /// by which Restore and Remove still find it. Quitting in between loses nothing: the app has no identity yet then, and the
    /// next start goes on here.
    private static func undoMixUps(
        _ fresh: [AddedApp], among all: [AddedApp], _ icons: AppIcons, _ files: AppIcons, designs: Set<String>
    ) -> Undone? {
        /// The app being settled whose letters this name has.
        func like(_ name: String) -> AddedApp? {
            Craft.customKey(name).flatMap { letters in fresh.first { Craft.customKey($0.name) == letters } }
        }
        var undone = Undone()
        guard !fresh.isEmpty else { return undone }
        let mixed = icons.recorded().filter(\.isApp).compactMap { record -> (app: AppEntry, taken: String)? in
            guard let app = like(record.name) else { return nil }
            let entry = within(5) { () -> AppEntry? in
                guard record.isThere, AddedApp.owner(among: all, record.path, record.bundleID, file: { fileID(record.path) }) == nil
                else { return nil }
                return AppCatalog.entry(of: URL(fileURLWithPath: record.path, isDirectory: true))
            } ?? nil
            return entry.map { ($0, app.title) }
        }
        // Their aliases took the icon too, whatever they are called. They come first below: only its app's record leads to one.
        let aliases = mixed.flatMap { app, _ in
            icons.recorded().filter { alias in !alias.isApp && sameID(alias.bundleID, app.bundleID) && within(5) { alias.isThere } == true }.map {
                AppEntry(name: $0.name, craft: "", url: URL(fileURLWithPath: $0.path), launchURL: app.url, bundleID: app.bundleID, scope: .personal)
            }
        }
        let openers = FileOpeners()
        let taken = files.documents(outside: designs).compactMap { file -> (file: AppEntry, by: (name: String, taken: String))? in
            let opener = openers.opener(for: file)
            guard opener.craft == nil, let name = opener.app?.deletingPathExtension().lastPathComponent, let app = like(name) else { return nil }
            return (Self.document(file), (name, app.title))
        }
        do {
            let done = try giveBack(aliases + mixed.map(\.app), icons, wait: 30), back = try giveBack(taken.map(\.file), files, wait: 10)
            undone.apps = mixed.filter { done.changed.contains($0.app.url.path) }.map { ($0.app.name, $0.taken) }
            undone.files = taken.filter { back.changed.contains($0.file.url.path) }.map(\.by)
            undone.errors = done.errors + back.errors
        } catch is LockBusy { return nil } catch { undone.errors = [error.localizedDescription] }
        return undone
    }
    /// These apps, or chosen files, have their own icons back, with no review.
    private static func giveBack(_ items: [AppEntry], _ store: AppIcons, wait: TimeInterval) throws -> IconResult {
        guard !items.isEmpty else { return IconResult() }
        return try store.perform(store.review(apps: items, pack: .defaults, scope: nil, restore: true), apps: items, pack: .defaults, wait: wait)
    }
    /// A file chosen by itself, as the store of such files knows one of a type outside BetterIcon's list.
    private static func document(_ file: URL) -> AppEntry {
        AppEntry(
            name: file.lastPathComponent, craft: "." + file.pathExtension.lowercased(), url: file, launchURL: file, bundleID: "",
            scope: .personal, isDocument: true)
    }
    private func setBeyond(_ on: Bool) {
        guard on != beyondOn else {
            render()
            return
        }
        let added = Craft.custom
        guard !on, !added.isEmpty else {
            useBeyond(
                on: on, names: beyondNames,
                told: !on ? "BetterIcon changes only ArtCraft apps again."
                    : beyondNames.isEmpty ? "BetterIcon can now change the icons of other apps. Add one under Beyond ArtCraft."
                    : "Your added apps are back in BetterIcon. Apply your pack again to give them its icons.")
            return
        }
        let one = added.count == 1
        let who = added.count > 3 ? "your \(added.count) added apps" : Self.listing(added.map { Craft.customTitle($0.key) ?? $0.name })
        let question = "BetterIcon gives \(who), and the files \(one ? "it opens" : "they open"), their own icons back. Nothing is uninstalled, and "
            + "BetterIcon remembers \(one ? "it" : "them") for when you turn this on again."
        guard alert(
            "Turn off icons beyond ArtCraft?", question, buttons: ["Turn off", "Cancel"],
            tips: ["Give your added apps their own icons back and leave them alone."]) == 0
        else {
            render()
            return
        }
        leaveApps(added.map(\.key), "Giving your added apps their own icons back…", off: true) { left in
            self.useBeyond(on: false, names: self.beyondNames, told: "BetterIcon changes only ArtCraft apps again." + left.note)
        }
    }
    /// The added app that an app bundle is, if it is one.
    private static func added(_ bundle: URL) -> AddedApp? {
        AppCatalog.appID(bundle).flatMap { id in AddedApp.owner(among: Craft.addedApps, bundle.path, id, file: { fileID(bundle.path) }) }
    }
    /// The same for one the user has just chosen. A new version can come with another bundle ID, which BetterIcon can't tell
    /// from another program: chosen again in the place of an app that is not found, and with its name, it is that app.
    private func known(_ bundle: URL) -> AddedApp? {
        let name = bundle.deletingPathExtension().lastPathComponent.lowercased()
        return Self.added(bundle) ?? Craft.addedApps.first { unfound.contains($0.key) && $0.name.lowercased() == name && $0.isAt(bundle.path) }
    }
    /// Why the app at this place can't be added, or nil when it can. One that BetterIcon has lost sight of can be added again,
    /// which says where it is now.
    func addProblem(_ url: URL) -> String? {
        let bundle = url.standardizedFileURL, name = bundle.deletingPathExtension().lastPathComponent
        guard let letters = Craft.customKey(name) else {
            return "BetterIcon can’t add “\(name)”. Its name is too long, or has no letter or digit."
        }
        let known = self.known(bundle)
        // A copy in a folder that BetterIcon does not look in has to be shown to it, as a new version of an app that was moved.
        if let known, !unfound.contains(known.key),
            known.copies.contains(where: { $0.path == bundle.path }) || install.catalog.holds(bundle, extraFolders: prefs.folders)
        {
            return "\(known.title) is already one of your apps."
                + (hiddenTiles(of: known.key).isEmpty ? "" : " It is hidden from the Launcher. The eye beside Settings shows it.")
        }
        if known == nil, let own = AppCatalog.identify(bundle)?.craft, own.lowercased() == letters {
            return "\(Craft.displayName(own)) is one of ArtCraft’s apps, which BetterIcon already changes."
        }
        if known == nil, beyondNames.count >= Craft.moreCustom {
            return "BetterIcon keeps up to \(Craft.moreCustom) added apps. Remove one first."
        }
        // An app can be in any folder. A link to one is not the app: BetterIcon changes the app itself.
        let link = (try? bundle.resourceValues(forKeys: [.isSymbolicLinkKey]).isSymbolicLink) == true
        guard !link else { return "This is a link to an app. Choose the app itself, then add it." }
        guard AppCatalog.startable(bundle), !DeveloperBuilds.holds(bundle, root: install.developerBuilds) else {
            return "This isn’t an app macOS can start, so BetterIcon can’t give it an icon."
        }
        return nil
    }
    /// The panel to choose an app in, from any folder.
    private func chooseApp(_ title: String, _ message: String, prompt: String) -> URL? {
        let panel = NSOpenPanel()
        panel.title = title
        panel.message = message
        panel.prompt = prompt
        panel.canChooseFiles = true
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false
        panel.allowedContentTypes = [.applicationBundle]
        panel.directoryURL = install.catalog.locations.last?.0
        nativePanel = true
        defer { nativePanel = false }
        return panel.runModal() == .OK ? panel.url : nil
    }
    /// Why an app was not added, on the status line and in a window: the line alone is easily missed, and then it looks as if
    /// nothing had happened.
    private func notAdded(_ problem: String) {
        status = problem
        alert("Add an app", problem, buttons: ["OK"])
        if goesOn { render() }
    }
    /// Whoever adds an app wants to see it, also when one of its name was hidden before. The status line keeps what it says, unless
    /// that can't be saved.
    private func showAdded(_ key: String) {
        let told = status
        for tile in hiddenTiles(of: key) { showApp(tile.key) }
        guard status.hasSuffix(" is back in the Launcher.") else { return }
        status = told
        render()
    }
    private func addApp() {
        guard beyondOn,
            let chosen = chooseApp(
                "Add an app", "Choose the app to add, from any folder. BetterIcon gives it a tile in the Launcher and can change its icon.",
                prompt: "Add").map(AppCatalog.behind)
        else { return }
        if let problem = addProblem(chosen) { return notAdded(problem) }
        let bundle = chosen.standardizedFileURL, name = bundle.deletingPathExtension().lastPathComponent
        guard let id = AppCatalog.appID(bundle) else { return }
        let copy = AddedApp.Copy(bundleID: id, path: bundle.path, file: fileID(bundle.path))
        // An app outside the folders BetterIcon looks in is found where it was chosen.
        let elsewhere = !install.catalog.holds(bundle, extraFolders: prefs.folders)
        let places = elsewhere ? beyondPlaces + [bundle.path] : nil, told = "Added \(name). Right-click its tile in the Launcher to choose an icon for it."
            + (AppCatalog.entry(of: bundle).map(AppIcons.isClosed) == true ? " In Finder and the Dock, macOS keeps the app’s own icon." : "")
        // Only one that can be hidden is waited for: by its name, or by a place, which can be its own.
        let waits = hiddenKeys().contains { $0 == name.lowercased() || $0.hasPrefix("at:") }
        if var known = known(bundle) {
            let lost = unfound.contains(known.key)
            known.copies = known.copies.filter { $0.path != copy.path } + [copy]
            var all = beyondApps
            if let at = all.firstIndex(where: { $0.key == known.key }) { all[at] = known } else { all.append(known) }
            useBeyond(
                on: true, names: beyondNames, apps: all, places: places, told: lost ? "BetterIcon knows again where \(known.title) is." : told,
                adding: true, then: waits || hiddenKeys().contains(known.name.lowercased()) ? { self.showAdded(known.key) } : nil)
            return
        }
        guard let key = Craft.newKey(name) else { return }
        useBeyond(
            on: true, names: beyondNames + [name], apps: beyondApps + [AddedApp(key: key, name: name, copies: [copy])], places: places, told: told,
            adding: true, then: waits ? { self.showAdded(key) } : nil)
    }
    /// An app on this Mac that a pack has art for and that is not added: a name and a program, however many copies there are.
    private struct Offered {
        let name: String, bundleID: String
        var copies: [AddedApp.Copy]
        /// What it is remembered by when the user does not want it.
        var id: String { (Craft.customKey(name) ?? "") + "\n" + bundleID.lowercased() }
    }
    /// Those among these app bundles that `wanted`, the keys of a pack's art, names. Uninstallers, Setup and Help are left out, as
    /// among ArtCraft's own.
    private static func offered(_ bundles: [URL], wanted: Set<String>) -> [Offered] {
        var found = [Offered]()
        for bundle in bundles.sorted(by: { $0.path < $1.path }) {
            let name = bundle.deletingPathExtension().lastPathComponent
            guard !Craft.excludes(name), Craft.beyondKey(name).map(wanted.contains) == true, let id = AppCatalog.appID(bundle), added(bundle) == nil
            else { continue }
            let copy = AddedApp.Copy(bundleID: id, path: bundle.path, file: fileID(bundle.path))
            if let at = found.firstIndex(where: { $0.name.lowercased() == name.lowercased() && sameID($0.bundleID, id) }) {
                found[at].copies.append(copy)
            } else {
                found.append(Offered(name: name, bundleID: id, copies: [copy]))
            }
        }
        return found.sorted { a, b in
            let order = a.name.localizedCaseInsensitiveCompare(b.name)
            return order == .orderedSame ? (a.copies.first?.path ?? "") < (b.copies.first?.path ?? "") : order == .orderedAscending
        }
    }
    /// The folder or folders these copies are in, for a list.
    private static func folders(of copies: [AddedApp.Copy]) -> String {
        listing(copies.compactMap(\.path).map { (($0 as NSString).deletingLastPathComponent as NSString).abbreviatingWithTildeInPath })
    }
    /// What a pack's icons for apps that are not added come to on this Mac, or with `files` its art for the files they open: a
    /// sentence that goes on after the pack's name or "It", and whether Apply can offer to add some of the apps. Nil when it has
    /// none. `chosen`: the pack is the one Apply is about.
    private func otherApps(_ pack: Pack, files: Bool = false, chosen: Bool = true) -> (text: String, canAdd: Bool)? {
        let all = files ? pack.beyondFileApps : pack.beyondIconApps, art = files ? pack.beyondFiles : pack.beyondIcons
        guard !all.isEmpty else { return nil }
        let now = search.result
        // Those on this Mac go by their names. Of the others the pack knows only the keys.
        let here = Self.offered(now.bundles, wanted: art.isEmpty ? all : Set(art.keys)), open = here.filter { !declinedBeyond.contains($0.id) }
        var names = [String]()
        for app in open.isEmpty ? here : open where !names.contains(app.name) { names.append(app.name) }
        if names.isEmpty { names = (art.isEmpty ? all : Set(art.keys)).sorted() }
        let one = names.count == 1, listed = PackLibrary.listing(names, most: 3), them = one ? "it" : "them"
        let has = "has " + (files ? "artwork for the files of " : one ? "an icon for " : "icons for ") + listed
        func says(_ rest: String) -> (text: String, canAdd: Bool) { (has + rest, false) }
        guard !art.isEmpty else { return says(", but the \(one ? "image is" : "images are") missing or can’t be read.") }
        guard beyondOn else { return says(". To use \(files ? "it" : them), turn on “Customize icons beyond ArtCraft?” in Settings.") }
        guard beyondNames.count < Craft.moreCustom else {
            return says(". BetterIcon keeps up to \(Craft.moreCustom) added apps. Remove one in Settings to make room.")
        }
        if !open.isEmpty {
            let apply = (chosen ? "" : "Choose the pack and ") + (files ? "Apply file icons to add " : "Apply icons to add ") + them + "."
            return (has + (one ? ", which isn’t one of your apps yet. " : ", which aren’t among your apps yet. ") + apply, true)
        }
        guard here.isEmpty else { return says(", which you chose not to add. You can still add \(them) in Settings, under Beyond ArtCraft.") }
        guard appsSearched, now.over else { return says(". BetterIcon is still looking for the apps on this Mac.") }
        return says(", which BetterIcon didn’t find on this Mac. \(one ? "If it is" : "If one is") in another folder, add it in Settings, under Beyond ArtCraft.")
    }
    /// The first step of Apply: a pack's art for other apps on this Mac is offered, their icons or with `files` the art for the
    /// files they open. `then` goes on with the pack, once the apps the user wants are added, and hears what to say of these. A pack
    /// with nothing else ends here when none is, and says why. Returns whether there was anything to ask or to say: Apply goes on by
    /// itself otherwise.
    private func offerOthers(_ pack: Pack, files: Bool, then: @escaping (_ added: String) -> Void) -> Bool {
        let wanted = Set((files ? pack.beyondFiles : pack.beyondIcons).keys)
        // Art for files that is lost counts as none, since nothing would follow it. Lost icons are named in the review.
        let alone = files ? published.fileArt(pack, includeFallbacks: true).isEmpty && pack.unlisted.isEmpty : !pack.hasIcons
        let room = Craft.moreCustom - beyondNames.count
        let end = { (left: [AppCatalog.Place]) in
            if let others = self.otherApps(pack, files: files) { self.report(pack.shortTitle + " " + others.text + Self.leftOut(left)) }
        }
        guard beyondOn, room > 0, !wanted.isEmpty else {
            guard alone, !(files ? pack.beyondFileApps : pack.beyondIconApps).isEmpty else { return false }
            end([])
            return true
        }
        let places = self.places, search = self.search, declined = declinedBeyond
        let started = background(
            "Looking for the pack’s other apps…",
            work: { () -> (apps: [Offered], left: [AppCatalog.Place]) in
                let look = search.answer(places)
                return (Self.offered(look.bundles, wanted: wanted).filter { !declined.contains($0.id) }, look.left)
            }
        ) { found in
            guard !found.apps.isEmpty else { return alone ? end(found.left) : then("") }
            self.offerApps(found.apps, room: room, pack: pack, files: files, alone: alone) { if !$0.isEmpty || !alone { then($0) } }
        }
        if !started {
            status = "BetterIcon is busy. Try again in a moment."
            call("showError", ["id": "status", "message": shownStatus])
        }
        return true
    }
    /// The apps a pack has art for that are on this Mac and not added yet: asked once, and added on a yes, or with several those
    /// that are checked. The others are not asked about again until BetterIcon quits. `then` runs either way, once the added
    /// apps are found, and hears what to say of them, or nothing when there are none. `room`: how many more apps BetterIcon takes.
    /// `files`: the art is for the files the apps open. `alone`: the pack has nothing else.
    private func offerApps(_ found: [Offered], room: Int, pack: Pack, files: Bool, alone: Bool, then: @escaping (_ added: String) -> Void) {
        let title = "Icons for more of your \(files ? "files" : "apps")", has = pack.shortTitle + (alone ? " has " : " also has "), too = alone ? "" : " too"
        let later = "Go on without adding any. BetterIcon asks again after its next start."
        var chosen = [Int]()
        if let app = found.first, found.count == 1 {
            let question = has + (files ? "artwork for the files of" : "an icon for") + " \(app.name), which is on this Mac.\n\nAdd \(app.name) to BetterIcon, so that "
                + (files ? "its files get their icons" : "it gets its icon") + too + "? It stays added if you cancel the icon changes. You can remove it again in "
                + "Settings, under Beyond ArtCraft."
            if alert(
                title, question, buttons: ["Add it", "Not now"],
                tips: ["BetterIcon gives this app a tile in the Launcher and can change its icon.", later]) == 0 { chosen = [0] }
        } else if found.count > 1 {
            // Rows with one name say where their apps are.
            let list = AppChecklist(found.map { app in
                let twin = found.filter { $0.name.lowercased() == app.name.lowercased() }.count > 1
                return AppChecklist.Row(name: app.name, place: twin ? Self.folders(of: app.copies) : nil)
            }, most: room)
            let letters = found.map { Craft.customKey($0.name) }
            let question = has + (files ? "artwork for the files of" : "icons for") + " these apps on this Mac.\n\nAdd them to BetterIcon, so that "
                + "\(files ? "their files" : "they") get their icons\(too)? They stay added if you cancel the icon changes. You can remove any of them again in "
                + "Settings, under Beyond ArtCraft."
                + (Set(letters).count < letters.count
                    ? "\n\nWhere names have the same letters, the pack has one icon for \(files ? "their files" : "them"): the first app you check gets it." : "")
                + (found.count > room ? "\n\nBetterIcon keeps up to \(Craft.moreCustom) added apps, so there is room for \(room) of these \(found.count)." : "")
            let answer = alert(
                title, question, buttons: ["Add apps", "Not now"], tips: ["Add the checked apps to BetterIcon.", later], list: list,
                following: { "Add \($0) \($0 == 1 ? "app" : "apps")" })
            if answer == 0 { chosen = list.checked }
        }
        declinedBeyond.formUnion(found.indices.filter { !chosen.contains($0) }.map { found[$0].id })
        guard !chosen.isEmpty else { return then("") }
        var new = [AddedApp]()
        for app in chosen.map({ found[$0] }) {
            if let key = Craft.newKey(app.name, beside: new) { new.append(AddedApp(key: key, name: app.name, copies: app.copies)) }
        }
        useBeyond(on: true, names: beyondNames + new.map(\.name), apps: beyondApps + new, told: nil) {
            for app in new { self.showAdded(app.key) }
            then("Added \(new.count == 1 ? new[0].name : "\(new.count) apps"). ")
        }
    }
    /// Several programs had the name of an app that an earlier version added, and it took them for one. The user checks the ones
    /// this app is to be from now on. The others get their own icons back and leave BetterIcon. Then `then` runs.
    private func askWhich(_ app: AddedApp, then: @escaping () -> Void) {
        var programs = [[AddedApp.Copy]]()
        for copy in app.copies {
            if let at = programs.firstIndex(where: { sameID($0[0].bundleID, copy.bundleID) }) { programs[at].append(copy) } else { programs.append([copy]) }
        }
        let list = AppChecklist(programs.map { copies in
            AppChecklist.Row(name: app.name, place: Self.listing(copies.compactMap(\.path).map { ($0 as NSString).abbreviatingWithTildeInPath }))
        })
        guard alert(
            "Which \(app.name) should BetterIcon change?",
            "This Mac has more than one program of that name. BetterIcon changes the ones you check. It leaves the others alone and gives them their "
                + "own icons back.",
            buttons: ["Choose icon…", "Cancel"], tips: ["Pick an image for the ones you checked. Their icon changes at once."], list: list) == 0
        else { return }
        let left = programs.indices.filter { !list.checked.contains($0) }.flatMap { programs[$0] }
        let settled = beyondApps.contains { $0.key == app.key && !$0.copies.isEmpty }
        var known = app
        known.copies = app.copies.filter { !left.contains($0) }
        known.ask = nil
        guard take([known], [:]) else { return report("Could not save this choice. Try again in a moment.") }
        // A look that is under way still takes the others for this app.
        search.start(places, again: true, quiet: true)
        guard !left.isEmpty || !settled else { return then() }
        let all = Craft.addedApps, icons = self.icons, keeper = self.keeper, designs = Set(published.formats.map(\.Key))
        let store = AppIcons(install.state.appendingPathComponent("Project File Icons"))
        reviewing = true
        let finish = {
            self.reviewing = false
            keeper.resume()
            self.sweep()
            // The files those apps open lose the art for this one's in folders kept up to date, too.
            self.keepFoldersUpToDate(rescan: .all)
        }
        // Those left out are now as an app that an earlier version took for this one.
        let started = background("Giving the other apps their own icons back…", work: { () -> [String] in
            keeper.pause()
            guard let undone = Self.undoMixUps([known], among: all, icons, store, designs: designs) else { throw LockBusy() }
            return undone.errors
        }, done: { errors in
            finish()
            if !errors.isEmpty { self.report(errors.joined(separator: "\n")) }
            then()
        }, onError: { error in
            finish()
            self.report(error.localizedDescription)
        })
        if !started { finish() }
    }
    private func removeApp(_ key: String) {
        guard beyondOn, let app = Craft.addedApps.first(where: { $0.key == key }) else { return }
        let title = Craft.customTitle(key) ?? app.name
        let question = "This does not uninstall \(title). BetterIcon only stops changing its icons: the app and the files it "
            + "opens get their own icons back, and it leaves BetterIcon’s lists."
        guard alert(
            "Remove \(title) from BetterIcon?", question, buttons: ["Remove", "Cancel"],
            tips: ["Give \(title) its own icon back and take it off BetterIcon’s lists."]) == 0
        else { return }
        leaveApps([key], "Giving \(title) its own icon back…", off: false) { left in
            // Another app can have the same name, which is there twice then.
            var names = self.beyondNames
            if let at = names.firstIndex(of: app.name) { names.remove(at: at) }
            self.useBeyond(
                on: true, names: names, apps: self.beyondApps.filter { $0.key != key },
                told: "Removed \(title) from BetterIcon." + (left.paths.isEmpty ? "" : " The app itself is still installed.") + left.note)
        }
    }
    /// How far added apps got that leave BetterIcon.
    private struct Leaving {
        /// The copies that were found, and what went wrong with them.
        var paths = [String](), errors = [String]()
        /// The copies that have BetterIcon's icon and are nowhere to be found. Nothing has been changed then.
        var lost = [RecordedApp]()
        /// Those the user went on without.
        var given = [String]()
        /// The records that followed renamed and moved apps.
        var moved = [String: String]()
        /// What a copy that was not found means for the user, as a sentence that follows another.
        var note: String {
            given.isEmpty ? "" : " Not found, so still with BetterIcon’s icon: "
                + Application.listing(given.map { ($0 as NSString).abbreviatingWithTildeInPath }) + "."
        }
    }
    /// Give each of these added apps its own icon back, and the files that took its art theirs, with no review: the user
    /// has just said so. The chosen files come first, while BetterIcon still knows which app opens them; the files in
    /// folders kept up to date follow once the app has left. `then` runs when all of it worked. A copy that could not
    /// be restored is told, and the apps stay. So they do while a copy with BetterIcon's icon can't be found: the user is asked
    /// for it before anything changes. `off`: they leave because the setting is turned off. `told` is where the user
    /// found such copies, and `given` those they went on without, both by the paths they had.
    private func leaveApps(
        _ keys: [String], _ message: String, off: Bool, told: [String: URL] = [:], given: Set<String> = [], then: @escaping (Leaving) -> Void
    ) {
        let leaving = Set(keys), places = self.places, search = self.search, keeper = self.keeper, icons = self.icons
        let all = Craft.addedApps
        /// The leaving app that a record is about. The others have a say: one can be where a leaving one was, or have its name.
        let owner = { (record: RecordedApp) in Self.owner(of: record, among: all).flatMap { leaving.contains($0.key) ? $0 : nil } }
        let store = AppIcons(install.state.appendingPathComponent("Project File Icons"))
        let designs = Set(published.formats.map(\.Key))
        reviewing = true
        let finish = {
            self.reviewing = false
            keeper.resume()
        }
        let started = background(
            message,
            work: { () -> Leaving in
                keeper.pause()
                var left = Leaving()
                let look = search.answer(places)
                // Those the user found count as this app whatever else is known of them.
                let shown = told.compactMap { path, bundle -> (from: String, app: AppEntry)? in
                    icons.recorded().first { $0.path == path }.flatMap(owner).flatMap { AppCatalog.entry(of: bundle, as: $0.key) }.map { (path, $0) }
                }
                var found = (look.apps + icons.strays(in: look.places, beside: look.apps, bundles: look.bundles)).filter { leaving.contains($0.craft) }
                left.moved = try icons.follow(
                    found + shown.map(\.app), told: Dictionary(uniqueKeysWithValues: shown.map { ($0.from, $0.app.url.path) }), wait: 10)
                for (_, app) in shown where !found.contains(where: { $0.url == app.url }) { found.append(app) }
                // The copies that carry BetterIcon's icon and were not found: in a place that does not answer, or gone from
                // where they were.
                var unreached = [String: String]()
                for record in icons.recorded() where record.keeps && !found.contains(where: { $0.url.path == record.path }) {
                    guard let app = owner(record) else { continue }
                    if look.left.contains(where: { $0.holds(record.path) }) {
                        unreached[app.key] = app.title
                        continue
                    }
                    // Nobody is asked where an alias is.
                    guard record.isApp else { continue }
                    if given.contains(record.path) {
                        left.given.append(record.path)
                        continue
                    }
                    let known = Set(look.bundles.map(\.path) + (look.apps + found).map { $0.launchURL.standardizedFileURL.path })
                    switch Self.whereabouts(of: record, known: known, left: look.left, icons) {
                    case .there(let bundle):
                        guard let entry = AppCatalog.entry(of: bundle, as: app.key) else { continue }
                        try left.moved.merge(icons.follow([entry], told: [record.path: bundle.path], wait: 10)) { _, last in last }
                        found.append(entry)
                    case .unreached: unreached[app.key] = app.title
                    case .deleted: break
                    case .lost: left.lost.append(record)
                    }
                }
                guard left.lost.isEmpty else { return left }
                if !left.given.isEmpty { try icons.giveUp(Set(left.given), wait: 10) }
                let openers = FileOpeners()
                // Those of an app that stays for now keep theirs too.
                let files = store.documents(outside: designs)
                    .filter { openers.craft(for: $0).map { leaving.contains($0) && unreached[$0] == nil } == true }.map(Self.document)
                var errors = [String]()
                if !files.isEmpty {
                    let plan = store.review(apps: files, pack: .defaults, scope: .personal, restore: true)
                    errors += try store.perform(plan, apps: files, pack: .defaults, wait: 10).errors
                }
                for key in keys {
                    if let name = unreached[key] {
                        errors.append("\(name) keeps its icon and stays in BetterIcon for now.\(Self.leftOut(look.left))")
                        continue
                    }
                    let plan = icons.review(apps: found, pack: .defaults, scope: nil, restore: true, only: [key])
                    // A copy that still carries BetterIcon's icon and can't have its own back now, such as one this account
                    // may not change, keeps the app in BetterIcon: the reason is told, and nothing of the app changes.
                    let stuck = plan.rows.filter { !$0.change && !$0.alreadyDefault && !$0.record.isEmpty && !$0.preserved }
                    guard stuck.isEmpty else {
                        errors += stuck.map { $0.app.name + " — " + $0.message }
                        continue
                    }
                    errors += try icons.perform(plan, apps: found, pack: .defaults, wait: 10).errors
                }
                left.paths = found.map(\.url.path)
                left.errors = errors
                return left
            },
            done: { outcome in
                finish()
                self.followed(outcome.moved)
                guard outcome.lost.isEmpty else {
                    self.findLost(outcome.lost, off: off) { found, gone in
                        self.leaveApps(
                            keys, message, off: off, told: told.merging(found) { _, last in last }, given: given.union(gone), then: then)
                    }
                    return
                }
                guard outcome.errors.isEmpty else {
                    self.report(outcome.errors.joined(separator: "\n"))
                    return
                }
                // These copies are not kept at their own icon as a restored ArtCraft app's are: the app is no app of
                // BetterIcon's from now on, and nothing gives it the pack again by itself.
                let gone = Set(outcome.paths)
                self.savePrefs(removing: outcome.paths, applied: { stored in
                    stored.appliedArt = stored.appliedArt.map { art in art.filter { !leaving.contains($0.key) } }
                    let kept = (stored.restoredApps ?? []).filter { !gone.contains($0.path) }
                    stored.restoredApps = kept.isEmpty ? nil : kept
                })
                for path in outcome.paths { self.outstanding[path] = nil }
                then(outcome)
            },
            onError: { error in
                finish()
                self.report(error.localizedDescription)
            })
        if !started {
            finish()
            status = "BetterIcon is busy. Try again in a moment."
            render()
        }
    }
    /// The app among these that a record of an icon is about.
    private static func owner(of record: RecordedApp, among apps: [AddedApp]) -> AddedApp? {
        // An alias can have any name. It is of the one app with its bundle ID.
        let same = record.isApp ? [] : apps.filter { $0.copies.contains { sameID($0.bundleID, record.bundleID) } }
        return same.count == 1 ? same[0] : AddedApp.owner(among: apps, record.path, record.bundleID, file: { record.file })
    }
    /// Where a copy is that has BetterIcon's icon and that no search found: at this place after all, in a place that does not
    /// answer, most likely deleted, since it is gone from its folder and macOS knows no such app beside the found ones (`known`),
    /// or lost.
    private enum Whereabouts { case there(URL), unreached, deleted, lost }
    private static func whereabouts(of record: RecordedApp, known: Set<String>, left: [AppCatalog.Place], _ icons: AppIcons) -> Whereabouts {
        let place = URL(fileURLWithPath: record.path, isDirectory: true)
        if within(5, { record.isThere }) == true { return .there(place) }
        if let there = trace(record.path, record.bundleID, record.file, icons) { return .there(there) }
        let others = AppCatalog.others(record.bundleID).filter { $0.path != record.path && !known.contains($0.path) }
        if others.contains(where: { url in left.contains { $0.holds(url.path) } }) { return .unreached }
        return others.isEmpty && within(5, { isGone(record.path, record.file) }) == true ? .deleted : .lost
    }
    /// Added apps that leave have BetterIcon's icon, and it can't find them. The user finds one, goes on without them, or
    /// keeps them in BetterIcon. `go` goes on, with where a copy is by the path it had, or with the paths of those that are given up.
    private func findLost(_ lost: [RecordedApp], off: Bool, _ go: @escaping ([String: URL], Set<String>) -> Void) {
        var names = [String]()
        for record in lost where !names.contains(record.name) { names.append(record.name) }
        let one = names.count == 1, listed = Self.listing(names)
        let places = Self.listing(lost.map { ($0.path as NSString).abbreviatingWithTildeInPath })
        let answer = alert(
            "BetterIcon can’t find \(listed)",
            one ? "BetterIcon gave it an icon at \(places). Find the app to put its own icon back, or keep it in BetterIcon until it turns up."
                : "BetterIcon gave them icons at \(places). Find the apps to put their own icons back, or keep them in BetterIcon until they turn up.",
            buttons: ["Locate…", off ? "Turn off anyway" : "Remove anyway", "Keep for later"],
            tips: [
                "Choose the app where it is now.", "Go on without \(one ? "it. It keeps the icon" : "them. They keep the icons") BetterIcon gave \(one ? "it" : "them").",
                "Change nothing for now.",
            ])
        if answer == 1 { return go([:], Set(lost.map(\.path))) }
        var said = off ? "Icons beyond ArtCraft are still on." : "\(listed) \(one ? "stays" : "stay") in BetterIcon."
        if answer == 0, let chosen = chooseApp("Find \(listed)", "Choose the app that has the icon from BetterIcon.", prompt: "Choose")?.standardizedFileURL {
            let id = AppCatalog.appID(chosen), same = lost.filter { record in id.map { sameID($0, record.bundleID) } == true }
            // One that never left its place could only not be read. On another disk a copy is another file, and shows by its icon
            // which one it was.
            let found = same.first { $0.path == chosen.path }
                ?? (icons.hasRecord(chosen.path) ? nil : same.first { $0.file == fileID(chosen.path) } ?? same.first { icons.wears(chosen, $0.path) } ?? same.first)
            if let found { return go([found.path: chosen], []) }
            said = "“\(chosen.deletingPathExtension().lastPathComponent)” is not the app BetterIcon gave this icon, so nothing was changed."
        }
        status = said
        render()
    }
    /// Another folder to look for ArtCraft apps in, asked for on the Settings page.
    private func addFolder() {
        guard !install.fixture, let url = chooseFile("Choose a folder to look for apps in.", folder: true), !prefs.folders.contains(url) else { return }
        prefs.folders.append(url)
        savePrefs()
        lookAgain(folder: url.lastPathComponent)
    }
    private func unhide() {
        let count = library.removed(builtins, expanded: beyondOn)
        do {
            try library.restoreBuiltins()
            status = count == 1 ? "1 pack is back on the lists." : "\(count) packs are back on the lists."
            keepFoldersUpToDate(rescan: .changed)
            render()
        } catch { report(error.localizedDescription) }
    }
    private func openHotkey() {
        guard !working && !modal && !nativePanel else { return }
        modal = true
        call(
            "hotkey",
            [
                "info": [
                    "status": keyStatus,
                    "keys": KeyChoice.keys.keys.sorted { $0.localizedStandardCompare($1) == .orderedAscending },
                ] as [String: Any]
            ])
    }
    func userContentController(
        _ userContentController: WKUserContentController, didReceive message: WKScriptMessage
    ) {
        guard message.frameInfo.isMainFrame, let data = message.body as? [String: Any],
            let action = data["action"] as? String
        else { return }
        if action == "ready" {
            ready = true
            render()
            call("reset", ["pageName": activeTab.rawValue])
            // The menu's Settings item, chosen before the page had loaded.
            if let origin = settingsOrigin {
                settingsOrigin = nil
                call("settings", ["from": origin.rawValue])
            }
            refresh()
            tellUpdateResult()
            return
        }
        if action == "dialogClosed" {
            modal = false
            editing = nil
            files.removeAll()
            cleared.removeAll()
            if data["id"] as? String == "update" { updateClosed() }
            return
        }
        // The update's own dialog and its switch, which an update under way leaves working.
        switch action {
        case "openUpdate": openUpdate(); return
        case "updateNow": updateNow(); return
        case "updateSkip": skipUpdate(); return
        case "updateCancel": updateWork?.cancel(); return
        case "updatePage": if let releases { _ = openProjectURL(releases.releasesPage) }; return
        case "checkUpdates": if !working && !modal { toggleUpdateChecks(data["value"] as? Bool ?? true) }; return
        case "checkNow": if !working && !modal { checkNow() }; return
        case "openHelp": _ = openProjectURL(Self.helpURL); return
        // A place that does not answer can also hold up an Apply, which goes on once it is skipped.
        case "skipFolder": search.skip(data["id"] as? String ?? ""); return
        case "retryFolder": search.retry(data["id"] as? String ?? ""); return
        default: break
        }
        guard !working || light && ["launch", "hide", "tab", "size", "footerSize"].contains(action), !nativePanel else { return }
        let craft = data["craft"] as? String ?? ""
        switch action {
        case "tab":
            guard !modal, let name = data["name"] as? String, let tab = PopupTab(rawValue: name) else { return }
            if tab != activeTab { fitAtDivider(tab) }
            call("tab", ["name": activeTab.rawValue])
        case "hide": if !modal { window.orderOut(nil) }
        case "changeHotkey": openHotkey()
        case "launch":
            // An app hidden from the Launcher opens too: the eye shows it, faint, and a click or Return on it is one.
            let id = data["id"] as? String
            if let build = devBuilds.first(where: { $0.tileID == id }) {
                launch(build)
            } else if let app = apps.first(where: { $0.url.path == id }) {
                launch(app)
            }
        case "select": changeSelection(data["id"] as? String ?? "", group: data["group"] as? String ?? "apps")
        case "packsSeen": packsSeen(files: data["group"] as? String == "files")
        case "previewPack":
            preview(data["id"] as? String ?? "", token: data["token"] as? Int ?? 0, files: data["group"] as? String == "files")
        case "reviewFiles": afterChanges { self.reviewFiles(restore: data["restore"] as? Bool ?? false) }
        case "names":
            prefs.names = data["value"] as? Bool ?? true
            savePrefs()
            render()
        case "size":
            prefs.size = min(maxSize, max(24, data["value"] as? Int ?? 48))
            savePrefs()
            render()
        case "footerSize":
            let size = Preferences.footer(data["value"] as? Int ?? 100)
            prefs.footerSize = size == 100 ? nil : size
            savePrefs()
            render()
        case "appearance":
            let order = ["Dark", "Light", "System"]
            prefs.theme = order[((order.firstIndex(of: prefs.theme) ?? 2) + 1) % 3]
            style()
            savePrefs()
            render()
        case "brand":
            guard let c = data["color"] as? String, Themes.styles.contains(c), let v = data["variant"] as? String,
                ["auto", "dark", "light"].contains(v)
            else { return }
            prefs.color = c
            prefs.variant = v
            // A named Dark or Light icon brings its own color scheme. Match app theme follows the theme button.
            if v != "auto" { prefs.theme = v == "dark" ? "Dark" : "Light" }
            style()
            savePrefs()
            render()
        case "editor": afterChanges { self.editor(data["mode"] as? String ?? "new", group: data["group"] as? String ?? "apps") }
        case "pickAssignment":
            let known = { (app: String) in Craft.names.contains(app) || Craft.isCustom(app) }
            let other = craft.hasPrefix(sharedFileArt) && known(String(craft.dropFirst()))
            if modal, known(craft) || library.projectKeys.contains(craft) || other, let file = chooseFile("Choose artwork for \(labels[craft] ?? craft)") {
                files[craft] = file
                call("assignment", ["craft": craft, "name": file.lastPathComponent])
            }
        case "clearAssignment":
            if modal {
                files.removeValue(forKey: craft)
                cleared.insert(craft)
            }
        case "savePack":
            guard modal, let name = data["name"] as? String, let author = data["author"] as? String else { return }
            let files = self.files, cleared = self.cleared
            let edit = editing, group = editingGroup
            background(
                "Saving icon pack…",
                work: { try self.library.store(name: name, author: author, files: files, editing: edit, cleared: cleared) },
                done: { id in
                    self.call("doneDialog", ["id": "editor"])
                    self.selectSaved(id, "Icon pack saved.", group: group)
                },
                onError: { self.call("showError", ["id": "editorError", "message": $0.localizedDescription]) })
        case "saveKey":
            guard modal else { return }
            do {
                let choice = try JSONDecoder().decode(
                    KeyChoice.self, from: JSONSerialization.data(withJSONObject: data))
                guard KeyChoice.keys[choice.key] != nil else { throw Problem("Select a supported key.") }
                let registrationStatus = try globalKey?.use(choice)
                do {
                    _ = try updatePreferences(install.state) { $0.hotkey = choice }
                } catch {
                    if let globalKey, choice != prefs.hotkey {
                        _ = try? globalKey.use(KeyChoice(enabled: false))
                        registerKey()
                    }
                    throw error
                }
                prefs.hotkey = choice
                if let registrationStatus { keyStatus = registrationStatus }
                render()
                call("doneDialog", ["id": "hotkey"])
            } catch { call("showError", ["id": "keyError", "message": error.localizedDescription]) }
        case "import": afterChanges { self.importPack(zip: data["zip"] as? Bool ?? true) }
        // These are about the pack that was chosen then. Another one can be when the icon changes are done.
        case "export", "remove":
            let pack = data["group"] as? String == "files" ? fileSelection : selected
            afterChanges {
                let pack = self.packs.first { $0.id == pack.id } ?? pack
                if action == "export" { self.exportPack(pack) } else { self.removePack(pack) }
            }
        case "unhide": afterChanges { self.unhide() }
        // The rows of the Settings page that the menu bar menu held before it.
        case "lookAgain": if !modal { lookAgain() }
        case "addFolder": if !modal { addFolder() }
        case "hideApp": if !modal { hideApp(data["key"] as? String ?? "") }
        case "showApp": if !modal { showApp(data["key"] as? String ?? "") }
        case "renameApp": if !modal { openRename(data["key"] as? String ?? "") }
        case "nameApp": if modal { nameApp(data["key"] as? String ?? "", data["name"] as? String ?? "") }
        case "orderApps": if !modal { orderApps(data["keys"] as? [String] ?? []) }
        case "resetOrder": if !modal { resetOrder() }
        case "devBuilds": if (data["value"] as? Bool ?? devBuildsShown) != devBuildsShown { toggleDevBuilds() }
        case "devTag": if (data["value"] as? Bool ?? devTagShown) != devTagShown { toggleDevTag() }
        case "openAtLogin": setOpenAtLogin(data["value"] as? Bool ?? false)
        case "openLoginSettings": loginItem?.openSettings()
        case "downloadPacks": downloadPacks(apps: data["apps"] as? Bool ?? false, files: data["files"] as? Bool ?? false)
        case "closeDownloads":
            guard downloadSummary != nil else { return }
            downloadSummary = nil
            render()
        case "skipPacks":
            guard prefs.offerPacks == true else { return }
            prefs.offerPacks = nil
            status = "Each icon pack downloads when you choose it in Manage Icons."
            savePrefs()
            render()
        case "chooseIcon": if data["now"] as? Bool == true { chooseIcon(craft, now: true) } else { afterChanges { self.chooseIcon(craft) } }
        case "restoreIcon": if !modal, Craft.names.contains(craft) || Craft.isCustom(craft) { change(craft, to: nil) }
        // Icons beyond ArtCraft, on the Settings page and in an added app's menu.
        case "beyond": if !modal { afterChanges { self.setBeyond(data["value"] as? Bool ?? false) } }
        case "addApp": if !modal { afterChanges { self.addApp() } }
        case "removeApp": if !modal { afterChanges { self.removeApp(data["key"] as? String ?? "") } }
        case "review": afterChanges { self.review(restore: data["restore"] as? Bool ?? false, only: data["only"] as? String) }
        default: break
        }
    }
    @objc private func menuAction(_ sender: NSMenuItem) {
        if menuBlocks.indices.contains(sender.tag) { menuBlocks[sender.tag]() }
    }
    func statusMenu(present: (NSMenu, NSStatusBarButton) -> Void = { menu, button in
        menu.popUp(positioning: nil, at: NSPoint(x: 0, y: button.bounds.minY - 3), in: button)
    }) {
        guard !trackingStatusMenu, let button = item?.button else { return }
        guard !modal && !nativePanel else {
            show()
            return
        }
        if working {
            show(tab: activeTab)
            return
        }
        showCurrentDevBuilds()
        menuBlocks.removeAll()
        let menu = NSMenu()
        menu.autoenablesItems = false
        func add(_ title: String, to parent: NSMenu, enabled: Bool = true, action: @escaping () -> Void)
            -> NSMenuItem
        {
            let entry = NSMenuItem(title: title, action: #selector(menuAction), keyEquivalent: "")
            entry.toolTip = Self.menuTips[title]
            entry.target = self
            entry.tag = menuBlocks.count
            menuBlocks.append(action)
            entry.isEnabled = enabled
            parent.addItem(entry)
            return entry
        }
        func sub(_ name: String) -> NSMenu {
            let entry = NSMenuItem(title: name, action: nil, keyEquivalent: "")
            entry.toolTip = Self.menuTips[name]
            let child = NSMenu()
            child.autoenablesItems = false
            entry.submenu = child
            menu.addItem(entry)
            return child
        }
        _ = add("Open BetterIcon", to: menu) { self.show() }
        let launchMenu = sub("Open an app")
        let launchable = launchTiles()
        for tile in launchable {
            switch tile.what {
            case .app(let app):
                // Where it is, as on its tile, when another app has its name.
                _ = add(tile.shown + (tile.whereabouts.map { " (\($0))" } ?? (app.scope == .shared ? " (shared)" : "")), to: launchMenu) { self.launch(app, fromMenu: true) }
            case .build(let build):
                add(tile.shown, to: launchMenu) { self.launch(build, fromMenu: true) }.toolTip =
                    "Open this developer build, version \(build.version)."
            }
        }
        if launchable.isEmpty { _ = add(allLaunchTiles().isEmpty ? "No ArtCraft apps found" : "All apps are hidden", to: launchMenu, enabled: false) {} }
        _ = add("Manage Icons…", to: menu, enabled: !working) { self.show(tab: .manage) }
        // What the menu held beyond these is on the Settings page, which the window shows.
        _ = add("Settings…", to: menu, enabled: !working) { self.showSettings() }
        menu.addItem(.separator())
        _ = add("Exit BetterIcon", to: menu, enabled: !working) { NSApp.terminate(nil) }
        // AppKit can send a selected item's action before menu tracking returns.
        trackingStatusMenu = true
        defer { trackingStatusMenu = false }
        present(menu, button)
    }


    // ---- BetterIcon's own updates ----
    private var running: ReleaseVersion { ReleaseVersion(version) ?? ReleaseVersion("0.0.0")! }
    private var updateReady: Bool { appUpdate?.ready == true && prefs.checkForUpdates != false }
    private var updateSkipped: Bool {
        guard let appUpdate, let skipped = ReleaseVersion(prefs.skippedUpdate) else { return false }
        return appUpdate.version <= skipped
    }
    /// What the last check found, in one short sentence. Empty while the checks are off or none has ended. A version that is on offer
    /// stays named when a later check gets no answer.
    private func updateFound() -> String {
        let v = appUpdate?.version.description ?? "", unreached = updateReached == false && !updateReady
        return prefs.checkForUpdates == false || updateReached == nil ? "" : unreached ? UpdateTexts.unreached : appUpdate == nil ? UpdateTexts.latest
            : String(format: appUpdate?.ready != true ? UpdateTexts.notReady : updateSkipped ? UpdateTexts.skipped : UpdateTexts.offered, v)
    }
    /// What the Settings page says about updates. Check now works while the checks are on, and while a question is under
    /// way it says so.
    private func updateSettings() -> [String: Any] {
        let on = prefs.checkForUpdates != false, v = appUpdate?.version.description ?? ""
        var row: [String: Any] = ["on": on, "line": updateFound(), "checking": updateCheck != nil, "checkable": releases != nil]
        if updateReady { row["version"] = "BetterIcon " + v }
        return row
    }
    private func startUpdateChecks() {
        guard releases != nil, updateTimer == nil else { return }
        let timer = Timer(timeInterval: 60, repeats: true) { [weak self] _ in
            guard let self, Date() >= self.nextUpdateCheck else { return }
            self.checkForAppUpdate()
        }
        updateTimer = timer
        RunLoop.main.add(timer, forMode: .common)
        checkForAppUpdate()
    }
    /// Asks GitHub at the start and every four hours, and a quarter of an hour after an answer that could not be used.
    private func checkForAppUpdate() {
        guard releases != nil, prefs.checkForUpdates != false, !updateOpen, updateCheck == nil else { return }
        nextUpdateCheck = Date().addingTimeInterval(4 * 3600)
        updateCheck = Task { @MainActor [weak self] in
            guard let self else { return }
            let reached = await self.findAppUpdate()
            self.updateCheck = nil
            // What Check now asked for is told once, by the check that ends next.
            let told = self.checkingNow
            self.checkingNow = false
            guard let reached else {
                if told, !self.working { self.render() }
                return
            }
            if !reached || self.appUpdate?.ready == false { self.nextUpdateCheck = Date().addingTimeInterval(15 * 60) }
            if told { self.status = reached ? self.updateFound() : UpdateTexts.noAnswer }
            if !self.working { self.render() }
            // An update that just failed is offered again at once, with the reason.
            if self.updateProblem != nil, self.updateReady, self.window?.isVisible == true { self.openUpdate() }
        }
    }
    /// Puts the latest release in appUpdate when it is newer than this copy, and nil when it is not. False without an
    /// answer: what the last one said then still stands. Nil when it was stopped or asked again meanwhile.
    @MainActor private func findAppUpdate() async -> Bool? {
        guard let releases else { return nil }
        updateAsking += 1
        let asking = updateAsking, known = appUpdate, now = running
        do {
            let found = try await Self.latestUpdate(releases, running: now, known: known)
            guard asking == updateAsking, !Task.isCancelled else { return nil }
            appUpdate = found
            notesFailed = found?.ready == true && found?.notes == nil
            updateReached = true
            return true
        } catch {
            guard asking == updateAsking, !Task.isCancelled, !(error is CancellationError) else { return nil }
            NSLog("BetterIcon update check: %@", error.localizedDescription)
            updateReached = false
            return false
        }
    }
    static func latestUpdate(_ releases: ReleaseSource, running: ReleaseVersion, known: AppUpdate?) async throws -> AppUpdate? {
        let latest = try await releases.latest()
        guard latest > running else { return nil }
        let file = ReleaseFeed.diskImage(latest)
        var update = AppUpdate(version: latest, fileName: file, sha256: try await releases.checksum(latest, of: file))
        if let known, known.version == latest { update.notes = known.notes }
        guard update.notes == nil, update.ready else { return update }
        // Without its notes the update is offered all the same. The dialog asks for them again.
        update.notes = try? await releases.notes(after: running, upTo: latest)
        return update
    }
    /// Check now, on the Settings page: GitHub is asked at once, and the status line says what it found. While a check is
    /// under way that one answers.
    private func checkNow() {
        guard releases != nil, prefs.checkForUpdates != false, !updateOpen else { return }
        checkingNow = true
        status = UpdateTexts.checking
        checkForAppUpdate()
        render()
    }
    private func toggleUpdateChecks(_ on: Bool) {
        guard on != (prefs.checkForUpdates != false) else { return }
        prefs.checkForUpdates = on
        updateCheck?.cancel()
        updateCheck = nil
        updateAsking += 1
        updateReached = nil
        appUpdate = nil
        status = on ? UpdateTexts.on : UpdateTexts.off
        savePrefs()
        render()
        if on { checkForAppUpdate() }
    }

    // ---- What is new, and updating ----
    private func openUpdate() {
        guard !working, !modal, !nativePanel, updateReady, !updateOpen else { return }
        updateOpen = true
        modal = true
        updateStep = nil
        updateGone = nil
        updateMessage = updateProblem.map { ($0, true) } ?? (replacesItself ? nil : (UpdateTexts.notReplaceable, false))
        updateProblem = nil
        shownUpdate = appUpdate
        if window?.isVisible != true { show(tab: .manage) }
        showUpdate()
        // The offer may rest on an answer that is hours old, so GitHub is asked again as the dialog opens.
        Task { @MainActor [weak self] in _ = await self?.refreshOffer() }
    }
    /// The dialog as it stands now.
    private func showUpdate() {
        guard updateOpen, let update = shownUpdate else { return }
        let v = update.version.description, skipped = updateSkipped
        var state: [String: Any] = [
            "heading": String(format: updateGone == nil ? UpdateTexts.heading : UpdateTexts.gone, updateGone ?? v),
            "since": String(format: UpdateTexts.since, version),
            "notes": (update.notes ?? []).map { ["version": $0.version.description, "blocks": $0.blocks.map(\.model)] },
            "notesState": update.notes == nil ? (notesFailed ? UpdateTexts.notesFailed : UpdateTexts.notesLoading) : UpdateTexts.notesEmpty,
            "later": updateGone != nil || skipped ? UpdateTexts.close : UpdateTexts.later,
            "laterTip": updateGone != nil ? UpdateTexts.closeTip : String(format: skipped ? UpdateTexts.laterSkippedTip : UpdateTexts.laterTip, v),
            "focus": updateFocus,
        ]
        if updateGone == nil {
            state["now"] = replacesItself ? UpdateTexts.now : UpdateTexts.download
            state["nowTip"] = String(format: replacesItself ? UpdateTexts.nowTip : UpdateTexts.downloadTip, v)
            state["skip"] = skipped ? UpdateTexts.unskip : UpdateTexts.skip
            state["skipTip"] = String(format: skipped ? UpdateTexts.unskipTip : UpdateTexts.skipTip, v)
        }
        if let updateMessage { state["message"] = ["text": updateMessage.text, "failure": updateMessage.failure] }
        if let updateStep { state["step"] = ["text": updateStep.text, "done": updateStep.done, "stoppable": updateStep.stoppable] }
        call("updateDialog", ["state": state])
    }
    private func closeUpdate() {
        // Closed from here on: an answer of GitHub's that comes before the page says so would open it again.
        updateOpen = false
        call("updateDialog", ["state": NSNull()])
    }
    /// The page closed the dialog: Later, Close or Escape. An update under way can't be closed so; it stops all the same.
    private func updateClosed() {
        // Said back to the page, as an answer that crossed with this has opened it there again.
        closeUpdate()
        updateWork?.cancel()
        updateStep = nil
        updateMessage = nil
        shownUpdate = nil
        render()
    }
    /// False when the dialog now offers another release, or none.
    @MainActor private func refreshOffer() async -> Bool {
        let before = appUpdate
        guard let reached = await findAppUpdate(), updateOpen else { return false }
        if reached && !updateReady {
            updateGone = before?.version.description ?? shownUpdate?.version.description
            updateFocus += 1
            showUpdate()
            if !working { render() }
            return false
        }
        if let offered = appUpdate, let before, offered.version != before.version {
            updateMessage = (String(format: UpdateTexts.newer, offered.version.description), false)
            updateFocus += 1
        }
        shownUpdate = appUpdate
        showUpdate()
        if !working { render() }
        return appUpdate?.version == before?.version
    }
    private func skipUpdate() {
        guard updateOpen, updateWork == nil, let update = appUpdate, updateGone == nil else { return }
        let undo = updateSkipped, v = update.version.description
        prefs.skippedUpdate = undo ? nil : v
        status = String(format: undo ? UpdateTexts.skipUndone : UpdateTexts.skipDone, v)
        savePrefs()
        closeUpdate()
    }
    private func updateNow() {
        guard updateOpen, updateWork == nil, let update = appUpdate, updateGone == nil else { return }
        guard replacesItself else {
            if let releases { _ = openProjectURL(releases.releasesPage.appendingPathComponent("tag/v\(update.version)")) }
            closeUpdate()
            return
        }
        updateWork = Task { @MainActor [weak self] in await self?.updateInPlaceNow() }
    }
    private func step(_ text: String, _ done: Int, _ stoppable: Bool) {
        updateStep = (text, done, stoppable)
        showUpdate()
    }
    private static func megabytes(_ bytes: Int64) -> String { String(format: "%.1f MB", Double(bytes) / 1_000_000) }
    @MainActor private func updateInPlaceNow() async {
        guard let releases, let first = appUpdate else { return }
        let folder = install.state.appendingPathComponent("updates/" + UUID().uuidString)
        var failure: String?
        do {
            step(String(format: UpdateTexts.connecting, first.version.description), -1, true)
            guard await refreshOffer() else { updateWork = nil; updateStep = nil; showUpdate(); return }
            try Task.checkCancellation()
            guard let update = appUpdate else { throw CancellationError() }
            let v = update.version.description
            try fm.createDirectory(at: folder, withIntermediateDirectories: true)
            let image = folder.appendingPathComponent(update.fileName)
            try await releases.download(update, to: image) { done, all in
                DispatchQueue.main.async { [weak self] in
                    guard let self, self.updateStep?.stoppable == true else { return }
                    self.step(all > 0 ? String(format: UpdateTexts.downloading, v, Self.megabytes(done), Self.megabytes(all))
                        : String(format: UpdateTexts.downloadingSome, v, Self.megabytes(done)), all > 0 ? Int(done * 1000 / all) : -1, true)
                }
            }
            try Task.checkCancellation()
            step(UpdateTexts.waiting, -1, true)
            try await quietForUpdate()
            step(String(format: UpdateTexts.installing, v), -1, false)
            do { try await installUpdate(image, update) } catch {
                failure = String(format: UpdateTexts.installFailed, v, Self.sentence(error.localizedDescription), version)
            }
        } catch let error where error is CancellationError || (error as? URLError)?.code == .cancelled || Task.isCancelled {
        } catch let error as Problem where error.errorDescription == UpdateTexts.stillBusy {
            failure = UpdateTexts.stillBusy
        } catch let error as Unreachable {
            NSLog("BetterIcon update: %@", error.message)
            failure = String(format: UpdateTexts.downloadFailed, first.version.description, UpdateTexts.tryAgain)
        } catch {
            failure = String(format: UpdateTexts.downloadFailed, first.version.description, Self.sentence(error.localizedDescription))
        }
        if closingForUpdate { return }
        try? fm.removeItem(at: folder)
        updateWork = nil
        updateStep = nil
        guard updateOpen else { return }
        updateMessage = failure.map { ($0, true) }
        updateFocus += 1
        showUpdate()
    }
    private static func sentence(_ text: String) -> String {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        return trimmed.isEmpty || ".!?".contains(trimmed.last!) ? trimmed : trimmed + "."
    }
    /// BetterIcon quits for the update. What it still does with icons and packs ends first: two minutes at most.
    @MainActor private func quietForUpdate() async throws {
        let until = Date().addingTimeInterval(120)
        while working || changing != nil || packLooks > 0 || downloadProgress != nil {
            guard Date() < until else { throw Problem(UpdateTexts.stillBusy) }
            try await Task.sleep(nanoseconds: 100_000_000)
        }
    }
    /// The new version in this copy's place, opened once this one has quit. Nothing has changed when this throws.
    @MainActor private func installUpdate(_ image: URL, _ update: AppUpdate) async throws {
        if let updateInPlace {
            try await updateInPlace(image, update)
            return
        }
        let bundle = Bundle.main.bundleURL, identifier = Bundle.main.bundleIdentifier ?? "com.omegadarling.bettericon"
        guard try ReleaseFeed.checksum(image) == update.sha256 else { throw Problem(ReleaseFeed.mismatch) }
        let staged = try await Task.detached {
            try UpdateInPlace.stage(image, version: update.version, beside: bundle, in: image.deletingLastPathComponent(), identifier: identifier)
        }.value
        let old: URL
        do { old = try UpdateInPlace.exchange(bundle, with: staged) } catch {
            try? fm.removeItem(at: staged)
            throw error
        }
        do {
            try UpdateHandover(from: version, to: update.version.description, old: old.path).leave(install.state)
            // Launch Services can add the old copy's annotation; the new one is opened as this one was, but in its window.
            let arguments = CommandLine.arguments.dropFirst().filter { !$0.hasPrefix("-psn_") && $0 != "--menu-bar-only" }
            try UpdateInPlace.reopen(bundle, after: ProcessInfo.processInfo.processIdentifier, arguments: Array(arguments))
        } catch {
            try? fm.removeItem(at: UpdateHandover.path(install.state))
            UpdateInPlace.putBack(bundle, old)
            throw error
        }
        closingForUpdate = true
        quit()
    }
    /// At the start after an update: whether this is the new version. Told once the page is there.
    private func tellUpdateResult() {
        guard let left = handover else { return }
        try? fm.removeItem(at: install.state.appendingPathComponent("updates"))
        UpdateInPlace.removeOld(left.old, beside: Bundle.main.bundleURL)
        let updated = ReleaseVersion(left.to).map { running >= $0 } ?? false
        let result = updated ? String(format: UpdateTexts.updated, version) : String(format: UpdateTexts.notUpdated, left.to, version)
        status = result
        if !updated { updateProblem = result }
        render()
        if updateProblem != nil, updateReady, window?.isVisible == true { openUpdate() }
    }
}
