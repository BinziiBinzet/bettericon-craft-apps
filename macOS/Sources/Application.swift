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
            catalog = AppCatalog(locations: [(user, .personal), (all, .shared)], developerBuilds: builds)
        } else {
            state = try fm.url(
                for: .applicationSupportDirectory, in: .userDomainMask, appropriateFor: nil, create: true
            ).appendingPathComponent("BetterIcon")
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
    /// The published packs. A download, an update or a refresh can give a watched folder's pack other art, or bring the
    /// pack of a folder kept up to date to this Mac: its files follow at once.
    var builtins: [Pack] {
        didSet { if watchedFolders != nil { keepFoldersUpToDate(rescan: .changed) } }
    }
    private let checkPackUpdates: ((PackUpdateCheck?) throws -> PackUpdateCheck)?
    private var packUpdateTimer: Timer?
    private var checkingPackUpdates = false
    private var checkPacksAgain = false
    private var triedChosenPacks = false
    private var packRefreshGeneration = 0
    private var packUpdates: PackUpdateCheck?

    // ---- BetterIcon's own updates ----
    /// What the window says about them. The Settings page, the dialog, and how an update goes.
    enum UpdateTexts {
        static let tip = "BetterIcon %@ is available. Click to see what's new and to update."
        static let hint = "Look for a newer version when BetterIcon starts and every few hours. Nothing is installed until you choose it."
        static let latest = " You have the latest version.", offered = " BetterIcon %@ is available.", skipped = " You skipped BetterIcon %@."
        static let notReady = " BetterIcon %@ is out, but can't be installed yet.", unreached = " The last check got no answer."
        static let on = "BetterIcon checks for its own updates.", off = "BetterIcon no longer checks for its own updates."
        static let checkNowHint = "Ask GitHub now instead of waiting for the next check.", checkNowOff = "Turn on Check for BetterIcon updates to use this."
        static let checking = "Looking for a newer version of BetterIcon…", noAnswer = "GitHub didn't answer. Check your connection and try again."
        static let versionHint = "You have %@. See what's new, and update when you like."
        static let versionSkipped = "You skipped this one. See what's new, and update when you like."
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
    private lazy var folderIcons = FolderIcons(formats: published.formats)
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
    /// Copies that should carry BetterIcon's icon and do not: path to the reason, empty when macOS refused the change.
    /// They stay on the status line until they get their icon or are restored, or BetterIcon restarts.
    private var outstanding = [String: String]()
    /// A refresh asked for while a review, alert or panel was open. It runs once they are closed.
    private var refreshQueued = false
    /// Apps that got their icons back in the last two minutes. The Launcher updates apps one after another,
    /// and the status line names them together.
    private var recentlyKept = [(path: String, name: String, at: Date)]()
    /// New apps that got the applied pack in the last two minutes, named together in the same way.
    private var recentlyAdopted = [(path: String, name: String, at: Date)]()
    /// A look for apps without the busy overlay is under way: the sweep, or after the watcher missed events.
    private var sweeping = false
    /// Native alerts shown so far. The checks confirm with it that putting icons back never interrupts.
    private(set) var alertsShown = 0
    /// Finds the installed apps. The checks slow it down to widen a race.
    var discoverApps: ([URL]) -> [AppEntry]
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
    /// The apps a pack has art for that the user answered "Not now" for, by key, until BetterIcon quits.
    private var declinedBeyond = Set<String>()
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
    private var packs: [Pack] { library.visible(beyondOn ? builtins : builtins.filter { !$0.expanded }) }
    private var fallback: Pack { packs.first { $0.id == "Craft-Icons-Zach/Cardboard" && $0.status != "Download" } ?? .defaults }
    private var selected: Pack { packs.first { $0.id == prefs.selected && $0.status != "Download" && $0.canApps } ?? fallback }
    private var apps = [AppEntry]() { didSet { originalsLargest = nil } }
    /// The developer builds ArtCraft Launcher has installed, and its list's stamp when they were read.
    private(set) var devBuilds = [DevBuild]()
    private var devStamp: String?
    private var devIconsTaken = false
    /// Opens a developer build. The checks replace it, so that no check has macOS open an app.
    var openDevBuild: (DevBuild, @escaping (Error?) -> Void) -> Void = DeveloperBuilds.start
    /// Opens an app from the Launcher. The checks replace it.
    var openApp: (URL, @escaping (Error?) -> Void) -> Void = { app, done in
        NSWorkspace.shared.openApplication(at: app, configuration: NSWorkspace.OpenConfiguration()) { _, error in done(error) }
    }
    private var maxSize = 1024
    /// The largest original app icon, measured once per list of apps rather than on every app pack choice: NSWorkspace
    /// draws each app's icon to tell.
    private var originalsLargest: Int?
    /// Until the first search for installed apps has finished, the empty Launcher says it is looking.
    private var appsSearched = false
    private var brandURLs = [String: String]()
    let scheme = ArtScheme()
    private(set) var web: WKWebView!
    private(set) var window: PopupWindow!
    private var item: NSStatusItem!, globalKey: GlobalKey?
    /// The menu bar icon. The checks take the icons of the apps they start out of the menu bar once they are done.
    var menuBarItem: NSStatusItem? { item }
    private var ready = false, working = false, modal = false, nativePanel = false
    private var trackingStatusMenu = false
    private var activeTab = PopupTab.launcher
    /// The tab the Settings page goes back to, while the menu's Settings item waits for the page to load.
    private var settingsOrigin: PopupTab?
    /// The status line before there is any news.
    private static let idleStatus = "Changes are reviewed before they are applied."
    /// What a list of packs that was made again does not know any more.
    private static let relisted = " Packs you took off the list earlier can be in it again."
    /// What each menu bar menu item does, shown when the pointer rests on it.
    static let menuTips: [String: String] = [
        "Open BetterIcon": "Open the BetterIcon window.",
        "Launch an ArtCraft app": "Open one of your installed ArtCraft apps.",
        "Manage Icons…": "Open the Manage Icons tab.",
        "Settings…": "Open at login, the Launcher shortcut, refreshing your apps and icon packs, and more.",
        "Exit BetterIcon": "Quit BetterIcon. Applied icons stay, but they are not put back after app updates until BetterIcon runs again.",
    ]
    private var status = Application.idleStatus, keyStatus = ""
    /// The pack open in the editor, the images of its items, and the items the user cleared there.
    private var editing: Pack?, editingGroup = "apps", files = [String: URL](), cleared = Set<String>()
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
        checkPackUpdates: ((PackUpdateCheck?) throws -> PackUpdateCheck)? = nil,
        loginItem: LoginItem?? = nil, acquirePack: ((String) throws -> [Pack])? = nil,
        currentEvent: @escaping () -> NSAppleEventDescriptor? = { NSAppleEventManager.shared().currentAppleEvent },
        startedBefore: Bool? = nil, prunePack: ((String?) throws -> Void)? = nil,
        releases: ReleaseSource?? = nil, updateInPlace: ((URL, AppUpdate) async throws -> Void)? = nil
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
        // Before anything reads the apps: the further apps of ArtCraft Launcher's catalog and of main's list, which the
        // helper is told too.
        Craft.useKnown(state: install.state, catalog: install.artcraftCatalog)
        library = try PackLibrary(install.state.appendingPathComponent("Packs"), recovering: true)
        icons = AppIcons(install.state.appendingPathComponent("App Icons"))
        keeper = IconKeeper(icons: icons, catalog: install.catalog)
        let catalog = install.catalog
        discoverApps = { catalog.discover(extraFolders: $0) }
        published = try PublishedPacks(resources: install.resources, state: install.state)
        themes = try Themes(resources: install.resources)
        builtins = try published.list()
        self.checkPackUpdates = checkPackUpdates ?? (install.fixture ? nil : published.checkUpdates)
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
        // A new installation offers once to download every pack. An upgraded one never does.
        newInstallation = !upgraded
        if newInstallation { prefs.offerPacks = true }
        super.init()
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
        let before = [prefs.selected, prefs.appliedPack, prefs.fileSelected]
        prefs.selected = current(prefs.selected) ?? prefs.selected
        prefs.appliedPack = current(prefs.appliedPack)
        prefs.fileSelected = current(prefs.fileSelected)
        // An app icon pack saved as the file choice by an earlier version gives way to the original file icons.
        if let id = prefs.fileSelected, packs.contains(where: { $0.id == id && !$0.canFiles }) {
            prefs.fileSelected = nil
        }
        if before != [prefs.selected, prefs.appliedPack, prefs.fileSelected] {
            savePrefs(applied: { $0.appliedPack = current($0.appliedPack) })
        }
    }
    private(set) var keyFilter: Any?
    static func heldReturn(_ event: NSEvent) -> Bool { event.isARepeat && [36, 76].contains(event.keyCode) }
    func applicationDidFinishLaunching(_ notification: Notification) {
        // AppKit calls this while it handles the Apple event that opened BetterIcon.
        launchedAtLogin = LoginLaunch.detected(currentEvent())
        NSApp.setActivationPolicy(.accessory)
        // Return held down on Apply icons… would press the first button of each alert that opens then, through to the end of
        // the review. It answers only what was there as it was pressed.
        keyFilter = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { Self.heldReturn($0) ? nil : $0 }
        guard renewDamagedFiles() else {
            quit()
            return
        }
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
        tellLeftOut(personal: true)
        DistributedNotificationCenter.default().addObserver(
            self, selector: #selector(otherInstance(_:)), name: install.notificationName, object: nil)
        appearanceObserver = NSApp.observe(\.effectiveAppearance, options: [.new]) { [weak self] _, _ in
            DispatchQueue.main.async {
                self?.style()
                if self?.working == false { self?.render() }
            }
        }
        let html = install.resources.appendingPathComponent("Web/index.html")
        web.loadFileURL(html, allowingReadAccessTo: html.deletingLastPathComponent())
        // The offer of a new installation waits in the window until it is answered.
        if newInstallation { savePrefs() }
        startOpenAtLogin()
        // Opened at login, BetterIcon waits in the menu bar. Opened by an update, it says how that went in Manage Icons.
        if !startHidden && !launchedAtLogin { handover == nil ? show() : show(tab: .manage) }
        lookAtDownloadsInUse()
        startKeepingIcons()
        if checkPackUpdates != nil {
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
        for (pack, forFiles) in [(selected, false), (fileSelection, true)] where pack.personal == personal && status == Self.idleStatus {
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
                    if library.builtinsRelisted { info += " Built-in packs you took off the list are listed again." }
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
        if !news.isEmpty { status = ((status == Self.idleStatus ? [] : [status]) + news).joined(separator: " ") }
        return true
    }
    @objc private func otherInstance(_ note: Notification) {
        if note.object as? String == "show" {
            show()
            return
        }
        if !working && !modal && !nativePanel && !trackingStatusMenu { refresh() }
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
        guard keeper.beginQuitting() else { return .terminateNow }
        var answered = false
        let reply = terminateReply
        let answer = {
            guard !answered else { return }
            answered = true
            reply(true)
        }
        keeper.whenIdle(answer)
        DispatchQueue.main.asyncAfter(deadline: .now() + 5, execute: answer)
        return .terminateLater
    }
    func windowShouldClose(_ sender: NSWindow) -> Bool {
        if !modal && !working { sender.orderOut(nil) }
        return false
    }
    func applicationDidResignActive(_ notification: Notification) {
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.18) { [weak self] in
            guard let self, !NSApp.isActive, !self.modal, !self.nativePanel, !self.trackingStatusMenu, !self.working,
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
    private func style() {
        window.appearance = prefs.theme == "System" ? nil : NSAppearance(named: dark ? .darkAqua : .aqua)
        let variant = prefs.variant == "auto" ? (dark ? "dark" : "light") : prefs.variant
        let folder = install.resources.appendingPathComponent("Brand")
        let name = "betterIcon_icon_\(prefs.color)_\(variant).png"
        if let image = NSImage(contentsOf: folder.appendingPathComponent("32px/" + name)) {
            image.size = NSSize(width: 19, height: 19)
            image.isTemplate = false
            item.button?.image = image
        }
        NSApp.applicationIconImage = NSImage(contentsOf: folder.appendingPathComponent(name))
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
    /// The apps in their order, one per copy that opens, with each developer build where its name falls among them. A
    /// build of ArtCraft Launcher stays with it at the head. The others fall among the apps after it. Hidden apps leave:
    /// this is the menu's launch list, and the Launcher while its eye is closed.
    private func launchTiles() -> [LaunchTile] {
        let gone = hiddenKeys()
        return orderedLaunchTiles().filter { !gone.contains(Self.key(of: $0).lowercased()) }
    }
    private func hiddenKeys() -> Set<String> { Set((prefs.hiddenApps ?? []).map { $0.lowercased() }) }
    /// Every tile in the user's order, the hidden ones too. An app the order does not name, such as one installed since,
    /// follows those it names, in its usual place among such.
    private func orderedLaunchTiles() -> [LaunchTile] {
        let all = allLaunchTiles(), order = savedOrder(all)
        guard !order.isEmpty else { return all }
        var place: [String: Int] = [:]
        for (index, key) in order.enumerated() where place[key.lowercased()] == nil { place[key.lowercased()] = index }
        return all.enumerated()
            .sorted { a, b in
                let first = place[Self.key(of: a.element).lowercased()] ?? Int.max
                let second = place[Self.key(of: b.element).lowercased()] ?? Int.max
                return first != second ? first < second : a.offset < b.offset
            }
            .map(\.element)
    }
    /// The saved order. One that 1.36 or earlier saved leaves out the apps that were hidden at the time: each takes its
    /// place after the app that usually comes before it, or the eye would show them all at the end. It is saved along
    /// with the next choice.
    private func savedOrder(_ usual: [LaunchTile]) -> [String] {
        var order = (prefs.appOrder ?? []).filter { !$0.isEmpty }
        guard !order.isEmpty else { return order }
        var named = Set(order.map { $0.lowercased() })
        let hidden = hiddenKeys()
        var before: String?
        for key in usual.map(Self.key(of:)) {
            let lower = key.lowercased()
            if hidden.contains(lower), named.insert(lower).inserted {
                order.insert(key, at: before.flatMap { name in order.firstIndex { $0.lowercased() == name } }.map { $0 + 1 } ?? 0)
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
    /// What an app is hidden and ordered by: its name in the Launcher. A developer build is apart from its stable app.
    private static func key(of tile: LaunchTile) -> String {
        switch tile {
        case .app(let app): return app.name.trimmingCharacters(in: .whitespaces)
        case .build(let build): return "dev:" + build.name.trimmingCharacters(in: .whitespaces)
        }
    }
    private static func title(of key: String) -> String {
        key.hasPrefix("dev:") ? String(key.dropFirst(4)) + " (developer build)" : key
    }
    private func hideApp(_ key: String) {
        guard !key.isEmpty else { return }
        // Where there is an order of the user's own, it names every app: this one keeps the place it has now.
        let tiles = orderedLaunchTiles()
        if !(prefs.appOrder ?? []).isEmpty { prefs.appOrder = Self.placeShown(savedOrder(tiles) + tiles.map(Self.key(of:)), []) }
        var hidden = prefs.hiddenApps ?? []
        if !hidden.contains(where: { $0.lowercased() == key.lowercased() }) { hidden.append(key) }
        prefs.hiddenApps = hidden
        status = Self.title(of: key) + " is hidden from the Launcher. The eye beside Settings still shows it."
        savePrefs()
        render()
    }
    /// One hidden app back in the Launcher.
    private func showApp(_ key: String) {
        guard !key.isEmpty else { return }
        let hidden = prefs.hiddenApps ?? []
        let kept = hidden.filter { $0.lowercased() != key.lowercased() }
        guard kept.count != hidden.count else { return }
        // An order that 1.36 or earlier saved leaves the hidden apps out. They come back at the places the eye shows.
        let tiles = orderedLaunchTiles()
        if !(prefs.appOrder ?? []).isEmpty { prefs.appOrder = Self.placeShown(savedOrder(tiles) + tiles.map(Self.key(of:)), []) }
        prefs.hiddenApps = kept
        status = Self.title(of: key) + " is back in the Launcher."
        savePrefs()
        render()
    }
    /// The page sends the apps it shows, in their new order. The hidden ones keep their places among them.
    private func orderApps(_ keys: [String]) {
        let tiles = orderedLaunchTiles()
        let keys = Self.placeShown(savedOrder(tiles) + tiles.map(Self.key(of:)), keys.filter { !$0.isEmpty })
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
        var tiles = AppCatalog.launchEntries(apps).map { LaunchTile.app($0) }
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
        guard window != nil else { return }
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
        if window.isVisible && !working && !modal && !nativePanel { window.orderOut(nil) }
        else { show(tab: prefs.largerTab) }
    }
    private func call(_ fn: String, _ args: [String: Any] = [:]) {
        guard ready else { return }
        let order: [String: [String]] = [
            "update": ["next"], "reset": ["pageName"], "tab": ["name"], "busy": ["message"], "editor": ["info"],
            "assignment": ["craft", "name"], "hotkey": ["info"], "keyStatus": ["message", "shortcut"], "doneDialog": ["id"],
            "showError": ["id", "message"], "packPreview": ["id", "token", "url"], "packUpdateCount": ["count"],
            "settings": ["from"], "updateDialog": ["state"],
        ]
        guard let keys = order[fn] else { return }
        web.callAsyncJavaScript(
            "window.betterIcon." + fn + "(" + keys.joined(separator: ",") + ")", arguments: args, in: nil,
            in: .page
        ) { result in
            if case .failure(let e) = result { NSLog("BetterIcon interface: %@", e.localizedDescription) }
        }
    }
    /// known: the largest of the chosen pack's icons, when the work that checked them measured it already.
    private func rangeForSelection(largest known: Int? = nil) {
        let largest = known ?? selected.icons.values.map(Artwork.dimension).max() ?? 0
        let originals = originalsLargest ?? apps.map { app -> Int in
            if let file = icons.defaultPreview(app) { return Artwork.dimension(file) }
            return NSWorkspace.shared.icon(forFile: app.url.path).representations.map(\.pixelsWide).filter {
                $0 > 0
            }.max() ?? 0
        }.max() ?? 0
        originalsLargest = originals
        maxSize = min(4096, max(48, largest, originals))
        prefs.size = min(maxSize, max(24, prefs.size))
    }
    private func render() {
        guard ready else { return }
        let pack = selected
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
        func current(_ app: AppEntry) -> String {
            // With no pack applied, as after the preferences were lost, an app can still carry the artwork it was given.
            if (appliedDefault && !icons.keepsIcon(app)) || prefs.defaultPaths.contains(app.url.path) { return original(app) }
            switch icons.launcherArt(app) {
            case .own?:
                // A copy still waiting for its icon, because an update dropped it or macOS refused the change, shows the
                // icon it has, and so does a copy that carries an icon of the user's own.
                return scheme.link(app.url, system: true)
            case .kept(let id, let file)?:
                // Each copy shows the artwork BetterIcon put on it. The artwork applied last keeps the pack's own file,
                // as Manage Icons shows it.
                if let art = appliedFile(app.craft), artDigest(art) == id { return scheme.link(art) }
                return scheme.link(file ?? app.url, system: file == nil)
            case nil:
                // A custom icon BetterIcon holds no record of, such as one a new app arrived with, is the user's.
                if icons.carriesOwnIcon(app) { return scheme.link(app.url, system: true) }
            }
            return appliedFile(app.craft).map { scheme.link($0) } ?? original(app)
        }
        // A developer build looks like its app: the applied pack's artwork for it, or its own icon with the original
        // icons, while every copy of the stable app keeps its original icon, or when the pack has no art for the app.
        func developerArt(_ build: DevBuild) -> String {
            let stable = apps.filter { $0.craft == build.craft }
            let kept = !stable.isEmpty && stable.allSatisfy { prefs.defaultPaths.contains($0.url.path) }
            if !appliedDefault, !build.craft.isEmpty, !kept, let art = appliedFile(build.craft) { return scheme.link(art) }
            return scheme.link(build.bundle, system: true)
        }
        // Every tile, in the user's order. The page shows the hidden ones, faintly, while the Launcher's eye is open.
        let gone = hiddenKeys()
        let tiles: [[String: Any]] = orderedLaunchTiles().map { tile in
            let hidden = gone.contains(Self.key(of: tile).lowercased())
            switch tile {
            case .app(let app):
                var item: [String: Any] = [
                    "id": app.url.path, "name": app.name, "craft": app.craft, "hint": app.name + "\n" + app.url.path,
                    "image": current(app), "key": Self.key(of: tile), "hidden": hidden,
                ]
                // An app the user added: its menu puts its own icon back, and takes it out of BetterIcon.
                if Craft.isCustom(app.craft) { item["added"] = true }
                return item
            case .build(let build):
                return [
                    "id": build.tileID, "name": build.name, "craft": build.craft, "dev": true, "key": Self.key(of: tile),
                    "hint": build.name + "\nDeveloper build " + build.version, "image": developerArt(build), "hidden": hidden,
                ]
            }
        }
        var preview: [[String: String]] = []
        if pack.isDefault {
            var seen = Set<String>()
            for app in apps where seen.insert(app.craft).inserted {
                preview.append(["id": app.craft, "name": Craft.displayName(app.craft), "craft": app.craft, "image": original(app)])
            }
        } else {
            preview = pack.icons.map {
                ["id": $0.key, "name": Craft.displayName($0.key), "craft": $0.key, "image": scheme.link($0.value)]
            }
        }
        for color in Themes.styles {
            for v in ["dark", "light"] {
                let key = color + "_" + v
                brandURLs[key] = scheme.link(
                    install.resources.appendingPathComponent("Brand/32px/betterIcon_icon_" + key + ".png"))
            }
        }
        let settings = (try? JSONSerialization.jsonObject(with: JSONEncoder().encode(prefs))) ?? [:]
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
        var state: [String: Any] = [
            "apps": tiles, "preview": previewed,
            "packs": packs.map(\.model), "filePack": filePack.model,
            "fileCount": published.fileArt(filePack).count, "filePreview": filePreview,
            "fileFolders": (prefs.fileFolders ?? [:]).keys.sorted(),
            "pack": pack.model, "theme": themes.colors(prefs.color, dark: dark),
            "prefs": settings, "maxSize": maxSize, "dark": dark, "brands": brandURLs, "version": version,
            "status": shownStatus, "shortcut": shortcutText, "projectURL": Self.projectURL.absoluteString,
            "packUpdateCount": packUpdates?.count ?? 0,
        ]
        // What the Settings page shows: how many apps and packs there are, the two developer build switches while a
        // developer build is installed, and the row for another apps folder, which a fixture installation leaves out.
        var page: [String: Any] = [
            "apps": AppCatalog.launchEntries(apps).count, "packs": packs.filter { !$0.isDefault }.count,
        ]
        if !devBuilds.isEmpty { page["devBuilds"] = ["shown": devBuildsShown, "tag": devTagShown] }
        page["ordered"] = !(prefs.appOrder ?? []).isEmpty
        if !install.fixture {
            page["folder"] = ["name": "Another apps folder", "hint": "Also look for ArtCraft apps in a folder you choose."]
        }
        // Icons beyond ArtCraft: the switch, and while it is on the apps the user added, each with Remove….
        page["beyond"] = [
            "on": beyondOn, "apps": Craft.custom.map { ["key": $0.key, "name": $0.name] }, "none": Self.beyondNone,
        ] as [String: Any]
        // The Settings rows of BetterIcon's own updates, and Update available beside the version.
        page["updates"] = updateSettings()
        state["settings"] = page
        state["appUpdate"] = ["offered": updateReady && !updateSkipped,
            "tip": String(format: UpdateTexts.tip, appUpdate?.version.description ?? "")]
        // With every app hidden the page says how the eye shows them.
        if !appsSearched { state["emptyMessage"] = "Finding installed apps…" }
        // The Open at login switch shows what macOS says, and is left out where there is no such option. While macOS waits
        // for the user to allow it, a note under the tabs, which both tabs show, says where.
        if loginItem != nil {
            state["loginItem"] = [
                "on": loginState == .enabled, "waiting": loginState == .requiresApproval, "pane": LoginItems.pane,
            ]
        }
        // The count line when the file type pack also draws file types outside the list. The page shows it when present.
        if let summary = published.fileSummary(filePack) { state["fileSummary"] = summary }
        if let offer = downloadOffer() { state["downloadOffer"] = offer }
        // The downloads chosen in the offer: their progress, then how they ended, until the user closes it.
        if let line = downloadProgress ?? downloadSummary {
            state["downloads"] = ["line": line, "done": downloadProgress == nil]
        }
        call("update", ["next": state])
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
    /// other work is under way.
    @discardableResult private func background<T>(
        _ message: String, work: @escaping () throws -> T, done: @escaping (T) -> Void,
        onError: ((Error) -> Void)? = nil
    ) -> Bool {
        guard !working else { return false }
        working = true
        call("busy", ["message": message])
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
                    self.call("busy", ["message": ""])
                    self.render()
                }
            }
        }
        return true
    }
    private func refresh(tell: Bool = false, then: (() -> Void)? = nil) {
        // ArtCraft may have added an app. The pack list reads it as soon as its art is in a pack.
        if Craft.useKnown(state: install.state, catalog: install.artcraftCatalog), let rows = try? published.list() { builtins = rows }
        let folders = prefs.folders
        let discover = discoverApps
        background("Finding installed apps…", work: { discover(folders) }) {
            apps in
            if let stored = try? saved(
                Preferences.self, at: self.install.state.appendingPathComponent("preferences.json"),
                fallback: self.prefs)
            {
                self.prefs.defaultPaths = stored.defaultPaths
                self.prefs.restoredApps = stored.restoredApps
                if stored.appliedPack != nil {
                    self.prefs.appliedPack = stored.appliedPack
                    self.prefs.appliedArt = stored.appliedArt
                    self.prefs.appliedScopes = stored.appliedScopes
                    self.prefs.appliedFolders = stored.appliedFolders
                }
            }
            self.apps = apps
            self.appsSearched = true
            if tell {
                // Asked for on the Settings page, which shows the status line: how many apps the Launcher has now. With
                // apps the user added among them, they are not all ArtCraft's.
                let entries = AppCatalog.launchEntries(apps), found = entries.count
                let kind = entries.contains { Craft.isCustom($0.craft) } ? "" : "ArtCraft "
                self.status = found == 1 ? "1 \(kind)app found." : "\(found) \(kind)apps found."
            }
            self.readDevBuilds()
            self.takeIconsOffDevBuilds()
            self.scheme.reset()
            self.rangeForSelection()
            self.resolveLocations()
            // Apps updated while BetterIcon was closed, or since the last look, get their icons back.
            self.watchAppFolders()
            self.keeper.request(nil)
            self.restoreChosenPacks()
            self.resumeDownloads()
            then?()
        }
    }
    /// Look for apps again without the busy overlay, and check them all: every 30 minutes, and when the folder watcher
    /// missed events. An app that arrived in a folder no one watched yet, such as a first personal Applications folder
    /// that ArtCraft Launcher created to install into, is found this way.
    private func sweep() {
        guard !sweeping else { return }
        guard !working else {
            // An Apply, Restore or refresh under way keeps its own list. Look once it is done.
            DispatchQueue.main.asyncAfter(deadline: .now() + 2) { [weak self] in self?.sweep() }
            return
        }
        sweeping = true
        let folders = prefs.folders, discover = discoverApps
        DispatchQueue.global(qos: .utility).async {
            let found = discover(folders)
            DispatchQueue.main.async {
                self.sweeping = false
                guard !self.working else {
                    DispatchQueue.main.asyncAfter(deadline: .now() + 2) { self.sweep() }
                    return
                }
                if found != self.apps {
                    self.apps = found
                    self.scheme.reset()
                    self.rangeForSelection()
                    self.render()
                }
                // An apps folder that appeared since the last look is watched from now on.
                self.watchAppFolders()
                self.keeper.request(nil)
            }
        }
    }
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
        watchAppFolders()
        let timer = Timer(timeInterval: Self.sweepInterval, repeats: true) { [weak self] _ in self?.sweep() }
        keepTimer = timer
        RunLoop.main.add(timer, forMode: .common)
    }
    /// Watch the folders apps are found in. Watching the same folders again changes nothing.
    private func watchAppFolders() {
        guard keeper.context != nil else { return }
        appsWatcher.watch(install.catalog.roots(extraFolders: prefs.folders))
    }
    /// What the next pass works with, or nil to hold it off while a native panel or alert is open. An Apply or
    /// Restore review pauses the keeper itself.
    private func keepContext() -> IconKeeper.Context? {
        guard !nativePanel else { return nil }
        // The command line changes the same preferences.
        let stored = try? saved(
            Preferences.self, at: install.state.appendingPathComponent("preferences.json"), fallback: prefs)
        let appliedPack = stored?.appliedPack ?? prefs.appliedPack
        let applied = (packs + builtins).first { $0.id == appliedPack && $0.status != "Download" }
        let appliedArt = Self.appliedArtwork(stored?.appliedArt ?? prefs.appliedArt, own: applied?.icons ?? [:])
        return IconKeeper.Context(
            apps: apps, appliedPack: appliedPack, defaultPaths: stored?.defaultPaths ?? prefs.defaultPaths,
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
    /// new; they wait for the next Apply. Nothing is given while the original icons are applied, while the locations are
    /// not known (an Apply made before BetterIcon recorded them, until it works them out after its first look for apps),
    /// or when the applied artwork is no longer on this Mac.
    private func adoption(_ pack: String?, _ art: [String: String]?, _ recorded: Preferences) -> Adoption? {
        guard let pack, pack != Pack.defaults.id, let art, let scopes = recorded.coveredScopes, !scopes.isEmpty else {
            return nil
        }
        let files = art.mapValues { URL(fileURLWithPath: $0) }.filter { Artwork.usable($0.value) }
        guard !files.isEmpty else { return nil }
        let covered = Set(recorded.appliedFolders ?? [])
        let folders = recorded.folders.filter { covered.contains($0.path) }
        return Adoption(
            pack: pack, art: files, scopes: scopes, roots: install.catalog.roots(extraFolders: folders),
            kept: recorded.restoredApps ?? [])
    }
    /// The name the status line uses for an app.
    private func appName(_ path: String) -> String {
        apps.first { $0.url.path == path }?.name ?? URL(fileURLWithPath: path).deletingPathExtension().lastPathComponent
    }
    /// App names for the status line, in order. Copies of one app in both locations are named once.
    private func named(_ names: [String]) -> String {
        var counts = [String: Int]()
        for name in names { counts[name, default: 0] += 1 }
        return counts.keys.sorted { $0.localizedCaseInsensitiveCompare($1) == .orderedAscending }.map { name in
            counts[name, default: 0] > 1 ? "\(name) (\(counts[name, default: 0]) copies)" : name
        }.joined(separator: ", ")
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
        let refused = present.filter { $0.value.isEmpty }.map { appName($0.key) }
        if !refused.isEmpty {
            parts.append(
                (refused.count == 1
                    ? "\(named(refused)) still has its original icon, because macOS didn’t let BetterIcon change it."
                    : "\(named(refused)) still have their original icons, because macOS didn’t let BetterIcon change them.")
                    + " To allow it, turn on BetterIcon in System Settings > Privacy & Security > App Management, then quit and reopen BetterIcon.")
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
    /// Report what a pass did on the status line. Putting icons back never opens an alert.
    private func keptIcons(_ result: Reconciled) {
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
            + result.resized.map(\.url.path) + original + result.yielded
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
            let restored = named(recentlyKept.map(\.name))
            lines.append(
                recentlyKept.count == 1
                    ? "Put your icon back on \(restored) after its update."
                    : "Put your icons back on \(recentlyKept.count) updated apps: \(restored).")
        }
        if !result.finished.isEmpty {
            let done = list(result.finished.map(\.url.path))
            lines.append("Finished applying your \(done.one ? "icon" : "icons") to \(done.text).")
        }
        if !result.resized.isEmpty {
            let done = list(result.resized.map(\.url.path))
            lines.append("Made your \(done.one ? "icon" : "icons") for \(done.text) the same size as the other app icons on this Mac.")
        }
        if news && !recentlyAdopted.isEmpty {
            // New apps in a location the last Apply covered get the applied pack.
            let names = named(recentlyAdopted.map(\.name)), count = recentlyAdopted.count
            lines.append(
                count == 1
                    ? "Gave your \(appliedTitle) icon to the new app \(names)."
                    : "Gave your \(appliedTitle) icons to \(count) new apps: \(names).")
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
        // New addresses make WebKit draw the apps' icons as they are now, and their original icons are measured again.
        scheme.reset()
        originalsLargest = nil
        if working {
            call("showError", ["id": "status", "message": shownStatus])
        } else {
            render()
        }
        // An app that arrived after the last discovery joins the Launcher, once no review, alert or panel is open.
        let arrived = (result.restored + result.adopted).map(\.url.path) + result.leftAlone
        if arrived.contains(where: { path in !apps.contains { $0.url.path == path } }) {
            refreshWhenIdle()
        }
    }
    /// The name of the applied pack, for the status line.
    private var appliedTitle: String {
        let id = prefs.appliedPack ?? ""
        return (packs + builtins).first { $0.id == id }?.title ?? id.split(separator: "/").last.map(String.init) ?? id
    }
    /// Refresh the installed apps now, or once no review, alert, panel or other work is under way. A refresh during an
    /// alert would make the review the alert leads to find BetterIcon busy.
    private func refreshWhenIdle() {
        guard !refreshQueued else { return }
        guard working || modal || nativePanel || reviewing || trackingStatusMenu else {
            refresh()
            return
        }
        refreshQueued = true
        DispatchQueue.main.asyncAfter(deadline: .now() + 1) { [weak self] in
            guard let self else { return }
            self.refreshQueued = false
            self.refreshWhenIdle()
        }
    }
    /// A build that carried every pack kept them inside the app. After an upgrade the chosen packs are still
    /// saved but are no longer on the computer, so they are downloaded once and the app opens as it was left.
    /// A failure is not reported in an alert: the choices stay saved, and the next start or pack refresh tries again.
    private func restoreChosenPacks() {
        guard !triedChosenPacks else { return }
        triedChosenPacks = true
        let wanted = packs.filter { pack in
            pack.status == "Download"
                && ((pack.id == prefs.selected && pack.canApps && pack.id != Preferences.openingPack)
                    || (pack.id == prefs.fileSelected && pack.canFiles))
        }
        guard let first = wanted.first else { return }
        let ids = wanted.map(\.id)
        let started = background(
            "Downloading " + first.title + "…",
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
                    self.status = "Couldn’t download your chosen icon pack. BetterIcon will try again the next time it starts."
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
    /// Show the downloads' progress, which the status line shows beside the latest news, and the banner under the tabs.
    private func showDownloads() {
        if working {
            call("showError", ["id": "status", "message": shownStatus])
        } else {
            render()
        }
    }
    /// Download these packs one after another through the helper's acquire. A pack that fails is skipped and downloads
    /// when it is chosen later. When GitHub cannot be reached at all, the downloads end at once with one plain sentence.
    private func runDownloads(_ ids: [String]) {
        downloadingPacks = true
        downloadSummary = nil
        let titles = Dictionary(packs.map { ($0.id, $0.title) }, uniquingKeysWith: { first, _ in first })
        let acquire = acquirePack, total = ids.count
        if status == Self.idleStatus { status = "" }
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
    private func report(_ message: String) {
        status = message
        _ = alert("BetterIcon", message, buttons: ["OK"])
    }
    /// Remove app pack and Remove file pack. A published pack downloaded to this Mac asks whether to clear only its local
    /// copy, so it stays listed and downloads again when chosen, or also to take it off the list. The copy of a pack that
    /// is applied stays: BetterIcon puts icons back after app updates, gives new apps the pack and keeps folders' file
    /// icons up to date from its files. A personal pack, and a published one with nothing downloaded, has one choice.
    private func removePack(_ p: Pack) {
        guard !p.isDefault, !working else { return }
        let both = p.canApps && p.canFiles
        let local = !p.personal && ["Downloaded", "Update available"].contains(p.status)
        let ids = Set([p.id] + p.previousIDs)
        let applied = ids.contains(prefs.appliedPack ?? "") || (prefs.fileFolders ?? [:]).values.contains { ids.contains($0) }
        let inBoth = both ? " It leaves both the app and the file type list." : ""
        if !local {
            let info = (p.personal
                ? "Remove this personal pack from your library. Applied icons keep their artwork. Its images are deleted from this Mac once nothing uses them. Export the pack first if you want to keep it."
                : "Hide this built-in pack. Restore built-in packs brings it back.") + inBoth
            if alert("Remove " + p.name + "?", info, buttons: ["Remove pack", "Cancel"]) == 0 { hidePack(p, "Pack removed.") }
            return
        }
        if applied {
            let info = p.name + " is applied. BetterIcon keeps its files to put your icons back after app updates and to keep "
                + "file icons up to date, so its local copy can't be cleared. Apply another pack or restore the original icons "
                + "first. You can still take it off the list; its files stay." + inBoth
            if alert("Remove " + p.name + "?", info, buttons: ["Remove from list", "Cancel"],
                tips: ["Take the pack off the list and keep its files. Restore built-in packs brings it back."]) == 0
            {
                hidePack(p, "Pack removed from the list. Its files stay while it is applied.")
            }
            return
        }
        let info = "Clear local copy deletes its downloaded files. The pack stays in the list and downloads again when you "
            + "choose it. Remove from list deletes them too and takes the pack off the list until you choose Restore built-in "
            + "packs. Icons you applied stay as they are." + (both ? " The pack is in both the app and the file type list." : "")
        let choice = alert(
            "Remove " + p.name + "?", info, buttons: ["Clear local copy", "Remove from list", "Cancel"],
            tips: [
                "Delete the pack's downloaded files from this Mac. It stays in the list and downloads again when you choose it.",
                "Delete the pack's downloaded files and take it off the list. Restore built-in packs brings it back.",
            ])
        guard choice == 0 || choice == 1 else { return }
        // A list that shows the pack moves away first: its preview reads the files that go.
        if ids.contains(prefs.selected) { prefs.selected = Pack.defaults.id }
        if ids.contains(prefs.fileSelected ?? "") { prefs.fileSelected = nil }
        let name = p.name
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
                self.render()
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
    @discardableResult private func alert(
        _ title: String, _ info: String, buttons: [String], accessory: NSView? = nil, tips: [String] = []
    ) -> Int {
        nativePanel = true
        defer { nativePanel = false }
        alertsShown += 1
        let a = NSAlert()
        a.messageText = title
        a.informativeText = info
        a.icon = NSApp.applicationIconImage
        for label in buttons { a.addButton(withTitle: label) }
        for (button, tip) in zip(a.buttons, tips) { button.toolTip = tip }
        if buttons.count > 1, ["Cancel", "Quit", "Not now"].contains(buttons.last) { a.buttons.last?.keyEquivalent = "\u{1b}" }
        a.accessoryView = accessory
        a.window.appearance = window?.appearance
        // A question at the start, which may wait unanswered after a login, holds up no logout.
        a.window.preventsApplicationTerminationWhenModal = window != nil
        return a.runModal().rawValue - NSApplication.ModalResponse.alertFirstButtonReturn.rawValue
    }
    private func chooseFile(folder: Bool = false, zip: Bool = false) -> URL? {
        let panel = NSOpenPanel()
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
    private func changeSelection(
        _ id: String, message: String = "App icon pack selected.", group: String = "apps", repairTried: Bool = false,
        failure: DownloadFailure? = nil
    ) {
        library.recheck(id)
        guard let pack = packs.first(where: { $0.id == id }),
              group == "files" ? (pack.canFiles || pack.isDefault) : pack.canApps else { return }
        let needsDownload = ["Download", "Update available"].contains(pack.status)
        if needsDownload {
            let started = background(
                "Downloading " + pack.title + "…", work: { try self.published.list("acquire", id: id) },
                done: { rows in
                    self.builtins = rows
                    self.downloadsEnded([id], inUse: true)
                    self.changeSelection(id, message: message, group: group)
                },
                onError: { error in
                    self.downloadsEnded([id], inUse: false)
                    self.reportDownload("Couldn’t download " + pack.title, error, online: "choose the pack again", retry: "Choose the pack again to retry.")
                })
            if started { downloadsBegan([id]) }
            return
        }
        let artwork = group == "files" ? published.fileArt(pack) : pack.icons
        background("Loading " + pack.title + "…", work: { () -> (largest: Int, damaged: [URL]) in
            let damaged = pack.personal || pack.isDefault || repairTried ? [] : self.published.damaged(pack)
            // The files are measured here, and the largest size is passed on, so the window thread measures none again.
            return (artwork.values.map(Artwork.dimension).max() ?? 0, damaged)
        }, done: { found in
            guard found.damaged.isEmpty else {
                self.repair(pack, found.damaged, message: message, group: group)
                return
            }
            if group == "files" { self.prefs.fileSelected = id }
            else { self.prefs.selected = id; self.rangeForSelection(largest: found.largest) }
            self.status = group != "files" ? message
                : pack.isDefault ? "Original file icons selected." : "File type icon pack selected."
            // Items of this list whose files cannot be used, such as an animated WebP, are named with the reason.
            if let note = pack.leftOutNote(files: group == "files", formats: self.published.formats) {
                self.status += " " + note
                if let failure {
                    self.status += " " + (failure.unreachable ? "Choose the pack again while online to repair it."
                        : failure.told("Couldn’t repair it", online: "choose the pack again", retry: "Choose the pack again to retry."))
                }
            }
            self.savePrefs()
        })
    }
    /// Fetch the damaged files of a downloaded pack again, and only those, then choose it. When that fails, as without a
    /// connection, the pack is chosen without the items they draw.
    private func repair(_ pack: Pack, _ damaged: [URL], message: String, group: String) {
        let id = pack.id
        let started = background("Repairing " + pack.title + "…", work: { () -> (rows: [Pack], failure: DownloadFailure?) in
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
            self.changeSelection(id, message: message, group: group, repairTried: true, failure: result.failure)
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
    private func checkForPackUpdates() {
        guard let checkPackUpdates, !checkingPackUpdates else { return }
        checkingPackUpdates = true
        checkPacksAgain = false
        let generation = packRefreshGeneration, previous = packUpdates
        DispatchQueue.global(qos: .utility).async { [weak self] in
            let result = Result { try checkPackUpdates(previous) }
            DispatchQueue.main.async { [weak self] in
                guard let self else { return }
                self.checkingPackUpdates = false
                // The switch for icons beyond ArtCraft was turned meanwhile, and with it which packs count.
                if self.checkPacksAgain { return self.checkForPackUpdates() }
                // A manual refresh may have acknowledged the changes while this check was running.
                guard generation == self.packRefreshGeneration, case .success(let updates) = result else { return }
                self.packUpdates = updates
                self.call("packUpdateCount", ["count": updates.count])
                // The check keeps main's lists of apps and file types too. A new app is then found without a refresh.
                if Craft.useKnown(state: self.install.state, catalog: self.install.artcraftCatalog) {
                    if let rows = try? self.published.list() { self.builtins = rows }
                    self.refresh()
                }
            }
        }
    }
    private func refreshPacks() {
        let install = self.install
        background("Refreshing available icon packs…", work: {
            // The refresh keeps main's lists of apps and file types. Told of them, the helper lists their art.
            let rows = try self.published.list("refresh")
            return Craft.useKnown(state: install.state, catalog: install.artcraftCatalog) ? try self.published.list() : rows
        }, done: { rows in
            self.packRefreshGeneration += 1
            self.packUpdates = nil
            self.builtins = rows
            self.status = "Available icon packs refreshed."
            self.migratePackSelections()
            self.triedChosenPacks = false
            self.restoreChosenPacks()
        }, onError: { error in
            self.reportDownload("Couldn’t refresh the icon packs", error, online: "refresh again", retry: "Refresh again to retry.")
        })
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
    private func reviewFiles(restore: Bool) {
        let pack = fileSelection
        let artwork = published.fileArt(pack, includeFallbacks: true), lost = published.lostFileArt(pack)
        let formats = published.formats.filter { restore || artwork[$0.Key] != nil }
        // The pack's art for the files of types outside the list, by the ArtCraft app that opens them by default.
        let others = restore ? [:] : pack.unlisted
        guard !formats.isEmpty || !others.isEmpty else { return }
        // macOS keeps a custom icon on each file, so the user chooses files, or folders to cover completely.
        let panel = NSOpenPanel()
        panel.title = restore ? "Choose files or folders to restore" : "Choose files or folders to change"
        panel.message =
            restore
            ? "Choose the files that should show their original icons again. Choose a folder to restore every file in it."
            : "macOS keeps a custom icon on each file. Choose files, or choose a folder to cover every file in it, now and as new ones appear."
        panel.prompt = "Choose"
        panel.allowsMultipleSelection = true
        panel.canChooseDirectories = true
        let store = AppIcons(install.state.appendingPathComponent("Project File Icons"))
        // A file of any type may take its opener's art, or have such an icon taken off or restored. Apps and other
        // packages are never offered.
        let all = published.formats
        panel.allowedContentTypes = filePanelTypes(
            restore: restore, formats: formats,
            catchAll: !others.isEmpty || store.holdsRecords(outside: Set(all.map(\.Key))))
        nativePanel = true
        let response = panel.runModal()
        nativePanel = false
        guard response == .OK else { return }
        // A package or an app is one item to Finder: BetterIcon never walks into it or keeps it up to date.
        let packages = panel.urls.filter { (try? $0.resourceValues(forKeys: [.isPackageKey]).isPackage) == true }
        let chosen = panel.urls.filter { !packages.contains($0) }
        let left = packages.map(\.lastPathComponent)
        let folders = chosen.filter { (try? $0.resourceValues(forKeys: [.isDirectoryKey]).isDirectory) == true }
        if !folders.isEmpty {
            reviewFolders(chosen, folders: folders, pack: pack, artwork: artwork, lost: lost, restore: restore, packages: left)
            return
        }
        let engine = folderIcons, urls = chosen
        let plan = { () -> (plans: [FilePlan], skipped: [(name: String, reason: String)]) in
            var found = store.filePlans(
                urls, pack: pack, artwork: artwork, lost: lost, formats: all, restore: restore, unlisted: engine.unlisted,
                openers: FileOpeners())
            found.skipped += left.map { ($0, "Packages and apps are left alone") }
            return found
        }
        // The plan reads and hashes the artwork for each chosen file, and asks Launch Services which app opens each file
        // of another type: off the main thread, so a large selection leaves the window responsive.
        background("Looking at the chosen files…", work: plan) { self.confirmFiles($0, store: store, restore: restore) }
    }
    /// Show what Apply or Restore file icons does to the chosen files, and do it once the user confirms.
    private func confirmFiles(
        _ found: (plans: [FilePlan], skipped: [(name: String, reason: String)]), store: AppIcons, restore: Bool
    ) {
        let lines = found.plans.flatMap { plan in
            plan.review.rows.map { row in
                row.app.name + " — "
                    + (plan.releasing && row.change ? "Restore original icon • no app this pack has art for opens it now" : row.message)
            }
        } + found.skipped.map { $0.name + " — " + $0.reason }
        let count = found.plans.reduce(0) { $0 + $1.review.rows.filter(\.change).count }
        let details = lines.joined(separator: "\n")
        guard count > 0 else { report(details.isEmpty ? "None of the chosen files is a supported file type." : details); return }
        let verb = restore ? "Restore" : "Apply"
        guard alert(verb + " icons for these files?", details, buttons: [verb, "Cancel"]) == 0 else { return }
        let plans = found.plans
        background("Updating file icons…", work: { () -> (changed: Int, released: Int, errors: [String]) in
            var changed = 0, released = 0, errors = [String]()
            for plan in plans {
                do {
                    let result = try store.perform(plan.review, apps: plan.apps, pack: plan.pack)
                    if plan.releasing { released += result.changed.count } else { changed += result.changed.count }
                    errors += result.errors
                } catch { errors.append(error.localizedDescription) }
            }
            return (changed, released, errors)
        }) { result in
            let noun = result.changed == 1 ? "file icon" : "file icons"
            self.status = "\(result.changed) \(noun) \(restore ? "restored" : "applied")."
            if result.released > 0 {
                self.status += " \(result.released) \(result.released == 1 ? "icon" : "icons") removed from files that no app this pack has art for opens now."
            }
            if !result.errors.isEmpty { self.report(result.errors.joined(separator: "\n")) }
        }
    }
    /// Cover every matching file in the chosen folders, and keep those folders up to date afterwards. Packages chosen with
    /// them are named in the confirmation and left alone.
    private func reviewFolders(
        _ chosen: [URL], folders: [URL], pack: Pack, artwork: [String: URL], lost: Set<String>, restore: Bool,
        packages: [String] = []
    ) {
        let engine = folderIcons
        let others = pack.unlisted
        let names = folders.map(\.lastPathComponent).joined(separator: ", ")
        let these = folders.count == 1 ? "this folder" : "these folders"
        // The chosen items as FSEvents names the files in them, so the passes, the watcher and the kept list agree.
        let items = chosen.map { URL(fileURLWithPath: realFolderPath($0.path)) }
        // Watched folders inside a chosen one keep their own pack, and Apply leaves them to it. Restore covers them too.
        func inner(_ item: URL, _ watched: [String]) -> Set<String> {
            restore ? [] : Set(watched.filter { $0.hasPrefix(item.path + "/") })
        }
        let watched = watchedPrefixes()
        let leftAlone = packages.isEmpty ? "" : "\n\nPackages and apps are left alone: " + packages.joined(separator: ", ") + "."
        background(
            "Looking through \(names)…",
            work: { () -> (covered: Int, removed: Int) in
                let openers = FileOpeners()
                return items.reduce((covered: 0, removed: 0)) { sum, item in
                    if restore { return (sum.covered + engine.marked(in: item).count, 0) }
                    let found = engine.preview(
                        item, art: artwork, unlisted: others, lost: lost, openers: openers, skipping: inner(item, watched))
                    return (sum.covered + found.covered, sum.removed + found.removed)
                }
            }
        ) { count in
            let noun = count.covered == 1 ? "file" : "files"
            let gone = "\(count.removed) \(count.removed == 1 ? "file" : "files")"
            let question =
                restore
                ? "Restore the icons of \(count.covered) \(noun)?"
                : count.covered > 0 ? "Apply icons to \(count.covered) \(noun)?"
                : count.removed > 0 ? "Take BetterIcon’s icons off \(gone)?" : "Keep \(these) up to date?"
            var details =
                restore
                ? "BetterIcon removes the icons it put on the files in \(names), and stops keeping \(these) up to date."
                : "BetterIcon puts this pack’s icons on the matching files in \(names), and on new files in \(these) while it is running. Files that already have an icon of their own are left alone."
            if !restore && count.removed > 0 {
                details += " It also takes its icons off \(gone) of other types that no app this pack has art for opens now."
            }
            guard self.alert(question, details + leftAlone, buttons: [restore ? "Restore" : "Apply", "Cancel"]) == 0 else {
                return
            }
            // Before the pass touches a file, the watcher and the other passes stop working on these items: Restore holds
            // them still, and Apply gives the chosen folders this pack's art at once.
            if restore {
                self.hold(items.map(\.path), true)
            } else {
                for folder in folders { self.applyingFolders[folder.standardizedFileURL.path] = pack.id }
                self.keepFoldersUpToDate(rescan: .none)
            }
            let watchedNow = self.watchedPrefixes()
            let started = self.background(
                "Updating file icons…",
                work: { () -> FolderIconResult in
                    // A file another pass is changing now is done before this pass starts.
                    engine.exclusively {}
                    let openers = FileOpeners()
                    return items.reduce(FolderIconResult()) { sum, item in
                        sum + (restore ? engine.restore(item)
                            : engine.apply(
                                item, art: artwork, unlisted: others, lost: lost, openers: openers, skipping: inner(item, watchedNow)))
                    }
                }
            ) { result in
                var kept = self.prefs.fileFolders ?? [:]
                for folder in folders {
                    // An earlier version, or a link, may have named the same folder another way.
                    let path = folder.standardizedFileURL.path, real = realFolderPath(folder.path)
                    if restore {
                        kept = kept.filter {
                            let key = realFolderPath($0.key)
                            return key != real && !key.hasPrefix(real + "/")
                        }
                    } else {
                        kept = kept.filter { realFolderPath($0.key) != real }
                        kept[path] = pack.id
                    }
                }
                self.prefs.fileFolders = kept.isEmpty ? nil : kept
                self.savePrefs()
                self.applyingFolders = [:]
                self.keepFoldersUpToDate(rescan: .none)
                // A restored folder is no longer watched now, so letting go of it puts nothing back.
                if restore { self.hold(items.map(\.path), false) }
                let done = restore ? result.restored : result.changed
                self.status =
                    "\(done) \(done == 1 ? "file icon" : "file icons") \(restore ? "restored" : "applied")."
                    + (result.kept > 0 ? " \(result.kept) kept their own icon." : "")
                    + (!restore && result.restored > 0
                        ? " \(result.restored) \(result.restored == 1 ? "icon" : "icons") removed from files that no app this pack has art for opens now."
                        : "")
                if !result.errors.isEmpty { self.report(result.errors.prefix(12).joined(separator: "\n")) }
            }
            if !started {
                if restore { self.hold(items.map(\.path), false) }
                self.applyingFolders = [:]
                self.keepFoldersUpToDate(rescan: .none)
            }
        }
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
                _ = try? engine.pass(file, art: job.art, unlisted: job.unlisted, lost: job.lost, openers: openers)
            }
        }
    }
    /// Open a developer build with the launcher's own settings for it.
    private func launch(_ build: DevBuild) {
        guard fm.isExecutableFile(atPath: build.program.path) else {
            report("This developer build is no longer installed. Refresh installed apps.")
            return
        }
        openDevBuild(build) { error in
            if let error { self.report(error.localizedDescription) } else { self.window.orderOut(nil) }
        }
    }
    private func launch(_ app: AppEntry) {
        guard fm.fileExists(atPath: app.launchURL.path) else {
            report("App moved or removed. Refresh installed apps.")
            return
        }
        openApp(app.launchURL) { error in
            DispatchQueue.main.async {
                if let error { self.report(error.localizedDescription) } else { self.window.orderOut(nil) }
            }
        }
    }
    private func review(restore: Bool, only: String?, offered: Bool = false) {
        guard !working else { return }
        // With icons beyond ArtCraft on, the pack's art for other apps on this Mac is offered first. Once they are added,
        // the pack has their art and the review lists them.
        if !restore, only == nil, !offered, beyondOn {
            let pack = selected
            let wanted = pack.beyondApps.subtracting(declinedBeyond), room = Craft.moreCustom - beyondNames.count
            if !wanted.isEmpty, room > 0 {
                let catalog = install.catalog, folders = prefs.folders
                let started = background(
                    "Looking for the pack’s other apps…",
                    work: {
                        // Uninstallers, Setup and Help are left out, as among ArtCraft's own.
                        catalog.bundles(extraFolders: folders) { !Craft.excludes($0) && Craft.beyondKey($0).map(wanted.contains) == true }
                    }
                ) { found in
                    self.offerApps(found, room: room, pack: pack.title) { self.review(restore: false, only: nil, offered: true) }
                }
                if !started {
                    status = "BetterIcon was busy. Try again in a moment."
                    call("showError", ["id": "status", "message": shownStatus])
                }
                return
            }
        }
        let nUser = apps.filter { $0.scope == .personal && (only == nil || $0.craft == only) }.count
        let nShared = apps.filter { $0.scope == .shared && (only == nil || $0.craft == only) }.count
        let scope: Scope?
        if nUser > 0 && nShared > 0 {
            // With apps in both locations, one Apply covers them all unless a single location is chosen.
            let choice = alert(
                restore ? "Restore icons in which location?" : "Apply icons in which location?",
                "Everywhere covers both locations. All users covers the apps in the main Applications folder and elsewhere outside your home folder. Current user covers the apps in your home folder, also on your Desktop. The review lists the exact apps and Finder aliases.",
                buttons: ["Everywhere (\(nUser + nShared))", "All users (\(nShared))", "Current user (\(nUser))", "Cancel"])
            guard (0...2).contains(choice) else { return }
            scope = choice == 0 ? nil : (choice == 1 ? .shared : .personal)
        } else {
            // With apps in one location there is nothing to ask. The review says which one it covers.
            scope = nShared > 0 ? .shared : nUser > 0 ? .personal : nil
        }
        let pack = selected
        let folders = prefs.folders
        let discover = discoverApps
        // Putting icons back after updates pauses until this review is applied or cancelled. The pause first waits
        // for a pass under way, so the review shows the apps as that pass left them and nothing changes them before
        // the reviewed plan is applied.
        reviewing = true
        let keeper = self.keeper
        let finish = {
            self.reviewing = false
            keeper.resume()
        }
        let failed: (Error) -> Void = { error in
            finish()
            self.report(error.localizedDescription)
        }
        let started = background(
            "Reviewing installed apps…",
            work: { () -> Review in
                keeper.pause()
                return self.icons.review(apps: discover(folders), pack: pack, scope: scope, restore: restore, only: only)
            }, done: { plan in
            let count = plan.rows.filter(\.change).count
            let text = plan.rows.map { $0.app.name + "  —  " + $0.message + "\n" + $0.app.url.path }.joined(
                separator: "\n\n")
            let scroll = NSScrollView(
                frame: NSRect(x: 0, y: 0, width: 520, height: min(285, max(74, plan.rows.count * 46))))
            let view = NSTextView(frame: scroll.bounds)
            view.isEditable = false
            view.isSelectable = true
            view.font = NSFont.systemFont(ofSize: 12)
            view.autoresizingMask = [.width]
            view.string = text.isEmpty ? (scope == nil ? "No matching ArtCraft apps found." : "No matching ArtCraft apps in this location.") : text
            scroll.documentView = view
            scroll.hasVerticalScroller = true
            scroll.borderType = .bezelBorder
            let noun = count == 1 ? "icon" : "icons"
            let covered = "This covers " + (only.map(Craft.displayName) ?? "the apps")
            let place = { (scope: Scope) in Self.place(of: plan.rows.map(\.app.url), scope: scope, in: self.install.catalog.locations) }
            let location =
                scope == .shared ? covered + " for all users" + place(.shared) + ". "
                : scope == .personal ? covered + " for the current user" + place(.personal) + ". "
                : plan.rows.isEmpty ? "" : covered + " for all users and the current user. "
            let explanation = location
                + (restore
                ? "Restore the artwork saved before BetterIcon first changed each item."
                : "macOS reads an app’s Finder custom icon across system views. A running app can supply its own Dock icon. Strict signature checks can flag Finder metadata while a custom icon is applied.")
            let canRun = count > 0 || (restore && plan.rows.contains(where: \.alreadyDefault))
            // Apps already at their original icon, with an old record to forget, such as an app updated since
            // BetterIcon changed it.
            let forgetting = plan.rows.filter { $0.alreadyDefault && !$0.record.isEmpty }.count
            let confirm =
                count > 0
                ? (restore ? "Restore \(count) \(noun)" : "Apply \(count) \(noun)")
                : restore && forgetting > 0 ? (forgetting == 1 ? "Keep original icon" : "Keep original icons")
                : "Use original preview"
            let ok = self.alert(
                restore ? "Review original icons" : "Review " + pack.title, explanation,
                buttons: canRun ? [confirm, "Cancel"] : ["Done"], accessory: scroll)
            guard canRun, ok == 0 else {
                finish()
                return
            }
            let applying = self.background(
                restore ? "Restoring original icons…" : "Applying icons to installed apps…",
                // The apps are looked for again afterwards here too, off the main thread: the search reads every
                // bundle in both Applications folders and on the Desktop.
                work: { () -> (IconResult, [AppEntry]) in
                    let result = try self.icons.perform(plan, apps: discover(folders), pack: pack)
                    return (result, discover(folders))
                },
                done: { outcome in
                let (result, found) = outcome
                finish()
                self.apps = found
                self.scheme.reset()
                if restore && result.changed.isEmpty && !result.defaults.isEmpty {
                    // Nothing needed changing: the apps already show their original icons.
                    let names = self.named(result.defaults.map(self.appName))
                    self.status =
                        result.defaults.count == 1
                        ? "\(names) is at its original icon." : "\(names) are at their original icons."
                } else {
                    self.status =
                        "\(result.changed.count) \(result.changed.count == 1 ? "icon" : "icons") \(restore ? "restored" : "applied")."
                }
                // Only now does the Launcher adopt the pack.
                self.savePrefs(
                    adding: restore ? result.defaults : [], removing: restore ? [] : result.changed,
                    applied: { $0.noteApplied(plan, result, pack: pack) })
                // Apps folders that appeared since BetterIcon started are watched from now on.
                self.watchAppFolders()
                if restore {
                    for path in result.changed + result.defaults { self.outstanding[path] = nil }
                } else {
                    // A manual Apply tries again the apps on which macOS refused to put an icon back, now.
                    self.outstanding.removeAll()
                    self.reportedKeepErrors.removeAll()
                    self.keeper.forgetRefusals()
                    self.keeper.request(nil)
                }
                if !result.errors.isEmpty {
                    self.report(self.status + "\n\n" + result.errors.joined(separator: "\n"))
                }
            }, onError: failed)
            if !applying {
                finish()
                self.status = "BetterIcon was busy. Try again in a moment."
            }
        }, onError: failed)
        if !started {
            finish()
            status = "BetterIcon was busy. Try again in a moment."
            call("showError", ["id": "status", "message": shownStatus])
        }
    }
    /// The folder the reviewed apps of a location are in, when one of its standard folders holds them all. Another apps folder
    /// the user included, or an app found in the Dock, can be anywhere: each row has its app's path.
    static func place(of apps: [URL], scope: Scope, in locations: [(URL, Scope)]) -> String {
        let folder = locations.first { folder, its in
            its == scope && !apps.isEmpty && apps.allSatisfy { $0.path.hasPrefix(folder.standardizedFileURL.path + "/") }
        }?.0
        guard let folder else { return "" }
        return scope == .shared ? ", in /Applications"
            : folder.lastPathComponent == "Desktop" ? ", on your Desktop" : ", in your personal Applications folder"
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
        var labels = [String: String](), hints = [String: String]()
        for app in Craft.names { labels[app] = Craft.displayName(app) }
        // An app the user added has a row for its icon and one for the files it opens, which have no list of their own.
        let added = Craft.custom
        for app in added {
            labels[app.key] = app.name
            labels[sharedFileArt + app.key] = app.name + " files"
            hints[sharedFileArt + app.key] = "The files that open in \(app.name) by default"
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
            hints[key] = "File types outside BetterIcon’s list that open in \(app) by default"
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
        guard let source = chooseFile(folder: !zip, zip: zip) else { return }
        background("Importing icon pack…", work: { try self.library.importPack(source) }) { id in
            self.selectSaved(id, "Icon pack imported.")
        }
    }
    // A saved pack becomes the choice in the list it was made from, when it has artwork for that list.
    private func selectSaved(_ id: String, _ message: String, group: String = "apps") {
        let pack = packs.first { $0.id == id }
        let forFiles = pack.map { group == "files" ? $0.canFiles : !$0.canApps } ?? false
        if forFiles { prefs.fileSelected = id } else { prefs.selected = id }
        rangeForSelection()
        // A change to something else leaves what the pack has lost in it.
        status = [message, pack?.leftOutNote(files: forFiles, formats: published.formats)].compactMap { $0 }.joined(separator: " ")
        savePrefs()
        // An edited pack's folders follow its new art at once.
        keepFoldersUpToDate(rescan: .changed)
        removeUnusedArtwork()
    }
    private func exportPack(group: String = "apps") {
        let pack = group == "files" ? fileSelection : selected
        guard pack.personal else { return }
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.zip]
        panel.nameFieldStringValue = pack.name + ".zip"
        nativePanel = true
        let ok = panel.runModal() == .OK
        nativePanel = false
        guard ok, let url = panel.url else { return }
        background("Exporting " + pack.name + "…", work: { try self.library.export(pack, to: url) }) { _ in
            // An item that has lost its image is not in the ZIP either.
            self.status = (["Exported " + url.lastPathComponent + "."]
                + [false, true].compactMap { pack.leftOutNote(files: $0, formats: self.published.formats) }).joined(separator: " ")
        }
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
        guard Craft.names.contains(craft) || Craft.isCustom(craft), let url = chooseFile() else { return }
        library.recheck((now ? appliedBasis : selected).id)
        let pack = now ? appliedBasis : selected
        let name = pack.personal ? pack.name : library.copyName(pack)
        var assignments = storedFiles(pack)
        assignments[craft] = url
        let newFiles = assignments, app = Craft.displayName(craft)
        background(
            "Saving " + app + " artwork…",
            work: {
                try self.library.store(
                    name: name, author: pack.author, files: newFiles, editing: pack.personal ? pack : nil)
            }
        ) { id in
            guard now else {
                self.selectSaved(id, app + " artwork saved. Apply icons to change the installed app.")
                return
            }
            self.selectSaved(id, app + " artwork saved.")
            self.applyToApp(id, craft)
        }
    }
    /// The pack an icon was just saved in goes onto that one app, everywhere, with no review: choosing the icon was the
    /// decision. The other apps stay as they are. The Launcher shows this pack from now on: it is the applied one with the
    /// chosen icon in it.
    private func applyToApp(_ id: String, _ craft: String) {
        guard let pack = packs.first(where: { $0.id == id }) else { return }
        let name = Craft.displayName(craft), folders = prefs.folders, discover = discoverApps, keeper = self.keeper
        // Putting icons back after updates waits, as during a review.
        reviewing = true
        let finish = {
            self.reviewing = false
            keeper.resume()
        }
        let started = background(
            "Changing the icon of \(name)…",
            work: { () -> (Review, IconResult, [AppEntry]) in
                keeper.pause()
                let found = discover(folders)
                let plan = self.icons.review(apps: found, pack: pack, scope: nil, restore: false, only: craft)
                let result = try self.icons.perform(plan, apps: found, pack: pack, wait: 10)
                return (plan, result, discover(folders))
            },
            done: { outcome in
                let (plan, result, found) = outcome
                finish()
                self.apps = found
                self.scheme.reset()
                let done = result.changed.count, left = plan.rows.count - done
                if done > 0 {
                    self.savePrefs(removing: result.changed, applied: { stored in
                        // Only this app changed. What the tiles of the other apps showed until now, they keep showing:
                        // their recorded artwork stays, also where the pack was edited since without an Apply, and an
                        // app with none recorded takes the pack's, as its tile showed it.
                        let earlier = stored.appliedArt ?? [:]
                        stored.noteApplied(plan, result, pack: pack)
                        var art = earlier.merging(pack.icons.mapValues(\.path)) { kept, _ in kept }
                        if let chosen = pack.icons[craft] { art[craft] = chosen.path }
                        stored.appliedArt = art
                    })
                    self.watchAppFolders()
                    for path in result.changed { self.outstanding[path] = nil }
                    self.keeper.request(nil)
                }
                if done == 0 {
                    self.status = "The icon is saved in \(pack.name), but no copy of \(name) could be changed."
                } else {
                    var told = "\(name) now has the icon you chose"
                    told += done == 1 ? "." : ", on \(done) copies."
                    if left == 1 { told += " 1 copy was left as it is." }
                    if left > 1 { told += " \(left) copies were left as they are." }
                    self.status = told
                }
                if !result.errors.isEmpty { self.report(self.status + "\n\n" + result.errors.joined(separator: "\n")) }
                self.removeUnusedArtwork()
            },
            onError: { error in
                finish()
                self.report(error.localizedDescription)
            })
        if !started {
            finish()
            status = "BetterIcon was busy. Try again in a moment."
        }
    }

    // MARK: Icons beyond ArtCraft
    // BetterIcon changes nothing of another app's unless the user turns this on in Settings and adds the app there. An
    // added app is one more app everywhere else: it has a tile in the Launcher, rows in the pack editor and art in packs,
    // under the key Craft.customKey gives its name. Removing it gives the app and its files their own icons back and
    // uninstalls nothing.
    static let beyondNone = "Add any app on this Mac, from any folder. It gets a tile in the Launcher, "
        + "and packs can have an icon for it and one for the files it opens."
    /// Names in a sentence: A, A and B, or A, B and C.
    static func listing(_ names: [String]) -> String {
        names.count < 3 ? names.joined(separator: " and ") : names.dropLast().joined(separator: ", ") + " and " + (names.last ?? "")
    }
    /// Save the setting and the added apps' names, and take them into use: the apps and the packs' art for them come and
    /// go with them. The places of apps outside the folders BetterIcon looks in are `places`, or the ones kept so far;
    /// only those of apps among `names` stay, so an app that leaves is forgotten where it was. The installed apps are
    /// then found again, and `then` runs once they are.
    private func useBeyond(on: Bool, names: [String], places: [String]? = nil, told: String?, then: (() -> Void)? = nil) {
        let keys = Set(names.compactMap(Craft.customKey))
        let kept = (places ?? beyondPlaces).filter {
            Craft.customKey(URL(fileURLWithPath: $0).deletingPathExtension().lastPathComponent).map(keys.contains) == true
        }
        do {
            try Choices.update(install.state) {
                $0.beyondArtCraft = on
                $0.customApps = names.isEmpty ? nil : names
                $0.customAppPlaces = kept.isEmpty ? nil : kept
            }
        } catch {
            report("Could not save this choice: " + error.localizedDescription)
            render()
            return
        }
        let switched = on != beyondOn
        beyondOn = on
        beyondNames = names
        beyondPlaces = kept
        if let told { status = told }
        let changed = Craft.useKnown(state: install.state, catalog: install.artcraftCatalog)
        if switched {
            // Expanded packs come and go with the switch, and so do the new ones among them. A check that is under way
            // counts for the switch as it was, so another follows it.
            packRefreshGeneration += 1
            packUpdates = nil
            checkPacksAgain = checkingPackUpdates
            checkForPackUpdates()
        }
        guard changed else {
            render()
            then?()
            return
        }
        if let rows = try? published.list() { builtins = rows }
        // Folders kept up to date follow at once: an app that left no longer gives its files its art.
        keepFoldersUpToDate(rescan: .changed)
        refresh(then: then)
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
        let question = "BetterIcon gives \(Self.listing(added.map(\.name))), and the files they open, the icons they came with "
            + "and leaves them alone. Nothing is uninstalled, and BetterIcon remembers these apps for when you turn this on again."
        guard alert("Turn off icons beyond ArtCraft?", question, buttons: ["Turn off", "Cancel"]) == 0 else {
            render()
            return
        }
        leaveApps(added.map(\.key), "Giving your added apps their own icons back…") {
            self.useBeyond(on: false, names: self.beyondNames, told: "BetterIcon changes only ArtCraft apps again.")
        }
    }
    /// Why the app at this place can't be added, or nil when it can.
    func addProblem(_ url: URL) -> String? {
        let bundle = url.standardizedFileURL, name = bundle.deletingPathExtension().lastPathComponent
        guard let key = Craft.customKey(name) else {
            return "BetterIcon can’t add “\(name)”. It tells added apps apart by the letters A to Z and the digits in their "
                + "names, and needs between 1 and 40 of them."
        }
        if let own = Craft.names.first(where: { $0.lowercased() == key }) {
            return "\(Craft.displayName(own)) is one of ArtCraft’s apps, which BetterIcon already changes."
        }
        if let known = beyondNames.first(where: { Craft.customKey($0) == key }) { return "\(known) is already one of your apps." }
        if beyondNames.count >= Craft.moreCustom { return "BetterIcon keeps up to \(Craft.moreCustom) added apps. Remove one first." }
        // An app can be in any folder. A link to one is not the app: BetterIcon changes the app itself.
        let link = (try? bundle.resourceValues(forKeys: [.isSymbolicLinkKey]).isSymbolicLink) == true
        guard !link else { return "This is a link to an app. Choose the app itself, then add it." }
        guard AppCatalog.startable(bundle), !DeveloperBuilds.holds(bundle, root: install.developerBuilds) else {
            return "This isn’t an app macOS can start, so BetterIcon can’t give it an icon."
        }
        return nil
    }
    private func addApp() {
        guard beyondOn else { return }
        let panel = NSOpenPanel()
        panel.title = "Add an app"
        panel.message = "Choose the app to add, from any folder. BetterIcon gives it a tile in the Launcher and can change its icon."
        panel.prompt = "Add"
        panel.canChooseFiles = true
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false
        panel.allowedContentTypes = [.applicationBundle]
        panel.directoryURL = install.catalog.locations.last?.0
        nativePanel = true
        let chosen = panel.runModal() == .OK ? panel.url : nil
        nativePanel = false
        guard let chosen else { return }
        if let problem = addProblem(chosen) {
            report(problem)
            return
        }
        let bundle = chosen.standardizedFileURL, name = bundle.deletingPathExtension().lastPathComponent
        // An app outside the folders BetterIcon looks in is found where it was chosen.
        let elsewhere = !install.catalog.holds(bundle, extraFolders: prefs.folders)
        useBeyond(
            on: true, names: beyondNames + [name], places: elsewhere ? beyondPlaces + [bundle.path] : nil,
            told: "Added \(name). Right-click its tile in the Launcher to choose an icon for it.")
    }
    /// The apps a pack has art for that are on this Mac and not added yet: asked once, and added on a yes. A no is
    /// remembered until BetterIcon quits. `then` runs either way, once the added apps are found.
    private func offerApps(_ found: [URL], room: Int, pack: String, then: @escaping () -> Void) {
        var seen = Set<String>()
        let names = found.map { $0.deletingPathExtension().lastPathComponent }
            .filter { name in Craft.beyondKey(name).map { seen.insert($0).inserted } == true }
            .sorted { $0.localizedCaseInsensitiveCompare($1) == .orderedAscending }.prefix(room)
        guard !names.isEmpty else {
            then()
            return
        }
        let listed = Self.listing(Array(names)), one = names.count == 1
        let question = one
            ? "\(pack) also has an icon for \(listed), which is on this Mac.\n\nAdd \(listed) to BetterIcon, so that it gets its "
                + "icon too? You can remove it again in Settings, under Beyond ArtCraft."
            : "\(pack) also has icons for other apps on this Mac: \(listed).\n\nAdd them to BetterIcon, so that they get their "
                + "icons too? You can remove any of them again in Settings, under Beyond ArtCraft."
        guard alert("Icons for more of your apps", question, buttons: [one ? "Add it" : "Add them", "Not now"]) == 0 else {
            declinedBeyond.formUnion(names.compactMap(Craft.beyondKey))
            then()
            return
        }
        useBeyond(on: true, names: beyondNames + names, told: nil, then: then)
    }
    private func removeApp(_ key: String) {
        guard beyondOn, let app = Craft.custom.first(where: { $0.key == key }) else { return }
        let question = "This does not uninstall \(app.name). BetterIcon only stops changing its icons: the app and the files it "
            + "opens get their own icons back, and it leaves BetterIcon’s lists."
        guard alert("Remove \(app.name) from BetterIcon?", question, buttons: ["Remove", "Cancel"]) == 0 else { return }
        leaveApps([key], "Giving \(app.name) its own icon back…") {
            self.useBeyond(
                on: true, names: self.beyondNames.filter { Craft.customKey($0) != key },
                told: "Removed \(app.name) from BetterIcon. The app itself is still installed.")
        }
    }
    /// Give each of these added apps its own icon back, and the files that took its art theirs, with no review: the user
    /// has just said so. The chosen files come first, while BetterIcon still knows which app opens them; the files in
    /// folders kept up to date follow once the app has left. `then` runs when all of it worked. A copy that could not
    /// be restored is told, and the apps stay.
    private func leaveApps(_ keys: [String], _ message: String, then: @escaping () -> Void) {
        let leaving = Set(keys), folders = prefs.folders, discover = discoverApps, keeper = self.keeper, icons = self.icons
        let store = AppIcons(install.state.appendingPathComponent("Project File Icons"))
        let designs = Set(published.formats.map(\.Key))
        reviewing = true
        let finish = {
            self.reviewing = false
            keeper.resume()
        }
        let started = background(
            message,
            work: { () -> (paths: [String], errors: [String]) in
                keeper.pause()
                var errors = [String]()
                let openers = FileOpeners()
                let files = store.documents(outside: designs).filter { openers.craft(for: $0).map(leaving.contains) == true }
                    .map { file in
                        AppEntry(
                            name: file.lastPathComponent, craft: "." + file.pathExtension.lowercased(), url: file, launchURL: file,
                            bundleID: "", scope: .personal, isDocument: true)
                    }
                if !files.isEmpty {
                    let plan = store.review(apps: files, pack: .defaults, scope: .personal, restore: true)
                    errors += try store.perform(plan, apps: files, pack: .defaults, wait: 10).errors
                }
                let found = discover(folders).filter { leaving.contains($0.craft) }
                for key in keys {
                    let plan = icons.review(apps: found, pack: .defaults, scope: nil, restore: true, only: key)
                    // A copy that still carries BetterIcon's icon and can't have its own back now, such as one this account
                    // may not change, keeps the app in BetterIcon: the reason is told, and nothing of the app changes.
                    let stuck = plan.rows.filter { !$0.change && !$0.alreadyDefault && !$0.record.isEmpty && !$0.preserved }
                    guard stuck.isEmpty else {
                        errors += stuck.map { $0.app.name + " — " + $0.message }
                        continue
                    }
                    errors += try icons.perform(plan, apps: found, pack: .defaults, wait: 10).errors
                }
                return (found.map(\.url.path), errors)
            },
            done: { outcome in
                finish()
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
                then()
            },
            onError: { error in
                finish()
                self.report(error.localizedDescription)
            })
        if !started {
            finish()
            status = "BetterIcon was busy. Try again in a moment."
            render()
        }
    }
    /// Another folder to look for ArtCraft apps in, asked for on the Settings page.
    private func addFolder() {
        guard !install.fixture, let url = chooseFile(folder: true), !prefs.folders.contains(url) else { return }
        prefs.folders.append(url)
        savePrefs()
        refresh(tell: true)
    }
    private func unhide() {
        do {
            try library.restoreBuiltins()
            status = "Built-in packs restored."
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
        default: break
        }
        guard !working, !nativePanel else { return }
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
        case "refreshPacks": if !modal { refreshPacks() }
        case "previewPack":
            preview(data["id"] as? String ?? "", token: data["token"] as? Int ?? 0, files: data["group"] as? String == "files")
        case "reviewFiles": reviewFiles(restore: data["restore"] as? Bool ?? false)
        case "names":
            prefs.names = data["value"] as? Bool ?? true
            savePrefs()
            render()
        case "size":
            prefs.size = min(maxSize, max(24, data["value"] as? Int ?? 48))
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
        case "editor": editor(data["mode"] as? String ?? "new", group: data["group"] as? String ?? "apps")
        case "pickAssignment":
            let known = { (app: String) in Craft.names.contains(app) || Craft.isCustom(app) }
            let other = craft.hasPrefix(sharedFileArt) && known(String(craft.dropFirst()))
            if modal, known(craft) || library.projectKeys.contains(craft) || other, let file = chooseFile() {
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
        case "import": importPack(zip: data["zip"] as? Bool ?? true)
        case "export": exportPack(group: data["group"] as? String ?? "apps")
        case "remove": removePack(data["group"] as? String == "files" ? fileSelection : selected)
        case "unhide": unhide()
        // The rows of the Settings page that the menu bar menu held before it.
        case "refreshApps": if !modal { refresh(tell: true) }
        case "addFolder": if !modal { addFolder() }
        case "hideApp": if !modal { hideApp(data["key"] as? String ?? "") }
        case "showApp": if !modal { showApp(data["key"] as? String ?? "") }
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
            if status.isEmpty { status = Self.idleStatus }
            render()
        case "skipPacks":
            guard prefs.offerPacks == true else { return }
            prefs.offerPacks = nil
            status = "Each icon pack downloads when you choose it in Manage Icons."
            savePrefs()
            render()
        case "chooseIcon": chooseIcon(craft, now: data["now"] as? Bool ?? false)
        // Icons beyond ArtCraft, on the Settings page and in an added app's menu.
        case "beyond": if !modal { setBeyond(data["value"] as? Bool ?? false) }
        case "addApp": if !modal { addApp() }
        case "removeApp": if !modal { removeApp(data["key"] as? String ?? "") }
        case "review": review(restore: data["restore"] as? Bool ?? false, only: data["only"] as? String)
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
        let launchMenu = sub("Launch an ArtCraft app")
        let launchable = launchTiles()
        for tile in launchable {
            switch tile {
            case .app(let app):
                _ = add(app.name + (app.scope == .shared ? " (shared)" : ""), to: launchMenu) { self.launch(app) }
            case .build(let build):
                add(build.name, to: launchMenu) { self.launch(build) }.toolTip =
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
    /// What the last check found, as the switch's line ends with it. Empty while the checks are off or none has ended.
    private func updateFound() -> String {
        let v = appUpdate?.version.description ?? ""
        return prefs.checkForUpdates == false || updateReached == nil ? "" : updateReached == false ? UpdateTexts.unreached : appUpdate == nil ? UpdateTexts.latest
            : String(format: appUpdate?.ready != true ? UpdateTexts.notReady : updateSkipped ? UpdateTexts.skipped : UpdateTexts.offered, v)
    }
    /// What the Settings page says about updates. Check now works while the checks are on, and while a question is under
    /// way it says so.
    private func updateSettings() -> [String: Any] {
        let on = prefs.checkForUpdates != false, v = appUpdate?.version.description ?? ""
        var row: [String: Any] = ["on": on, "hint": UpdateTexts.hint + updateFound(),
            "checkNowHint": on ? UpdateTexts.checkNowHint : UpdateTexts.checkNowOff, "checking": updateCheck != nil, "checkable": releases != nil]
        if updateReady {
            row["version"] = "BetterIcon " + v
            row["versionHint"] = updateSkipped ? UpdateTexts.versionSkipped : String(format: UpdateTexts.versionHint, version)
        }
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
            if told { self.status = reached ? self.updateFound().trimmingCharacters(in: .whitespaces) : UpdateTexts.noAnswer }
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
    private func closeUpdate() { call("updateDialog", ["state": NSNull()]) }
    /// The page closed the dialog: Later, Close or Escape. An update under way can't be closed so; it stops all the same.
    private func updateClosed() {
        updateOpen = false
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
        while working || checkingPackUpdates || downloadProgress != nil {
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
