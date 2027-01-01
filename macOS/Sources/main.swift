import AppKit

func startBetterIcon() throws {
    var args = Array(CommandLine.arguments.dropFirst())
    func parameter(_ flag: String) throws -> String? {
        guard let index = args.firstIndex(of: flag) else { return nil }
        guard args.indices.contains(index + 1), !args[index + 1].hasPrefix("--") else {
            throw Problem("Missing value for " + flag)
        }
        let value = args[index + 1]
        args.removeSubrange(index...index + 1)
        return value
    }
    func flag(_ name: String) -> Bool {
        guard let index = args.firstIndex(of: name) else { return false }
        args.remove(at: index)
        return true
    }
    if flag("--help") {
        print(
            """
            BetterIcon [--menu-bar-only]
            BetterIcon --list-apps | --list-packs
            BetterIcon --apply PACK | --restore [--app PhotoCraft] [--scope personal|shared|all] [--yes]
            Apply and restore print a review. Add --yes to perform the reviewed operation.
            --fixture DIRECTORY uses its Applications, Shared and State folders for local testing.
            """)
        return
    }
    let fixture = try parameter("--fixture").map { URL(fileURLWithPath: $0, isDirectory: true) }
    let scopeName = try parameter("--scope") ?? "shared"
    let scope = Scope(rawValue: scopeName)
    guard scope != nil || scopeName == "all" else { throw Problem("Use --scope personal, --scope shared or --scope all.") }
    let packName = try parameter("--apply")
    let app = try parameter("--app")
    let restore = flag("--restore")
    let listApps = flag("--list-apps")
    let listPacks = flag("--list-packs")
    let yes = flag("--yes")
    let hidden = flag("--menu-bar-only")
    // Launch Services can supply this annotation on first launch.
    args.removeAll { $0.hasPrefix("-psn_") }
    guard args.isEmpty, !(restore && packName != nil) else {
        throw Problem("Unrecognized option or app. Use --help.")
    }
    guard let resources = Bundle.main.resourceURL else {
        throw Problem("Run BetterIcon inside its application bundle.")
    }
    let install = try Installation(resources: resources, fixture: fixture)
    // The apps beyond BetterIcon's own: ArtCraft Launcher's catalog's and main's list's.
    Craft.useKnown(state: install.state, catalog: install.artcraftCatalog)
    // With every app known. An app goes by its own name, with or without the spaces. --list-apps prints the names of the
    // copies, which can differ.
    let only = try app.map { name -> String in
        let known = Craft.names + Craft.custom.map(\.key)
        let named = known.contains(name) ? [name] : known.filter { Craft.displayName($0) == name }
        guard let craft = named.first else {
            let own = Craft.displayName(Craft.canonical(name) ?? "PhotoCraft")
            throw Problem("Unrecognized app: \(name). Use the app’s own name, such as \(own), also for a copy with another name.")
        }
        // Two apps the user added can have one name.
        guard named.count == 1 else {
            let keys = named.map { $0 + " is " + (Craft.customTitle($0) ?? name) }.joined(separator: ", ")
            throw Problem("Several of your apps are named \(name). Use a key for one of them: \(keys).")
        }
        return craft
    }
    if listApps || listPacks || restore || packName != nil {
        let p = try saved(
            Preferences.self, at: install.state.appendingPathComponent("preferences.json"), fallback: Preferences()
        )
        let folders = fixture == nil ? p.folders : []
        if listApps {
            for app in install.catalog.discover(extraFolders: folders) {
                print([app.scope.rawValue, app.name, app.url.path].joined(separator: "\t"))
            }
            return
        }
        let lib = try PackLibrary(install.state.appendingPathComponent("Packs"))
        let published = try PublishedPacks(resources: resources, state: install.state)
        lib.formats = published.formats
        // The same packs as in the window, which has the expanded ones only while the setting for icons beyond ArtCraft is on.
        let builtins = try published.list(), packs = lib.visible(builtins, expanded: Craft.beyondOn)
        let apart = Craft.beyondOn ? [] : lib.visible(builtins).filter(\.expanded)
        let turnOn = "Turn on “Customize icons beyond ArtCraft?” in BetterIcon’s Settings to use"
        // What the window shows by a color has a word here.
        func listed(_ pack: Pack) -> String { pack.title + (pack.personal ? " (personal)" : "") }
        if listPacks {
            for pack in packs { print([pack.id, listed(pack), String(pack.icons.count)].joined(separator: "\t")) }
            // Beside the list, so that what reads it finds nothing else in it.
            if !apart.isEmpty {
                let note = "\(apart.count) expanded icon \(apart.count == 1 ? "pack is" : "packs are") not listed. \(turnOn) \(apart.count == 1 ? "it" : "them").\n"
                FileHandle.standardError.write(Data(note.utf8))
            }
            return
        }
        func named(_ pack: Pack) -> Bool {
            guard let packName else { return false }
            return pack.id == packName || pack.title == packName || listed(pack) == packName || pack.name == packName
                || pack.previousIDs.contains { $0 == packName || ($0 as NSString).lastPathComponent == packName }
        }
        // Of packs with one name, the one that --list-packs names just so.
        let called = packs.filter(named), exact = called.filter { listed($0) == packName }, matches = exact.count == 1 ? exact : called
        if matches.isEmpty, let pack = apart.first(where: named) { throw Problem("\(pack.name) is an expanded icon pack. \(turnOn) it.") }
        guard restore || matches.count == 1 else { throw Problem("Specify a pack ID from --list-packs.") }
        let pack = matches.first ?? .defaults
        if !restore && pack.status == "Download" { throw Problem("Select this pack in Manage Icons to download it first.") }
        let backend = AppIcons(install.state.appendingPathComponent("App Icons"))
        // A running BetterIcon may be putting an icon back after an update. The review shows the apps as it leaves them.
        try backend.waitUntilIdle(timeout: 30)
        // A Restore also covers apps that BetterIcon does not know and that have its icon all the same.
        func covered() -> [AppEntry] {
            let places = install.catalog.places(extraFolders: folders), found = places.map { install.catalog.read($0) }, apps = AppCatalog.merge(found)
            return apps + (restore || pack.isDefault ? backend.strays(in: places, beside: apps, bundles: found.flatMap(\.bundles)) : [])
        }
        var apps = covered()
        // The records of renamed and moved apps go along with them.
        let moved = try backend.follow(apps, wait: 10)
        if !moved.isEmpty {
            try updatePreferences(install.state) { $0.follow(moved) }
            apps = covered()
        }
        let plan = backend.review(
            apps: apps, pack: pack, scope: scope, restore: restore || pack.isDefault, only: only.map { [$0] })
        for row in plan.rows { print(row.message + "\t" + row.app.url.path) }
        if yes {
            // A Restore of all apps is noted before the first icon goes back, for a start after it was cut off.
            let noted = plan.restore && only == nil, found = covered()
            if noted { try updatePreferences(install.state) { $0.restoring = Set(plan.rows.map(\.app.scope)).map(\.rawValue).sorted() } }
            let result: IconResult
            do { result = try backend.perform(plan, apps: found, pack: pack, wait: 10) } catch {
                if noted { _ = try? updatePreferences(install.state) { $0.restoring = nil } }
                throw error
            }
            if result.changed.isEmpty && result.defaults.isEmpty {
                if noted { try updatePreferences(install.state) { $0.restoring = nil } }
            } else {
                try updatePreferences(install.state) { value in
                    if plan.restore {
                        value.defaultPaths.formUnion(result.defaults)
                    } else {
                        value.defaultPaths.subtract(result.changed)
                    }
                    value.noteApplied(plan, result, pack: pack)
                }
                DistributedNotificationCenter.default().postNotificationName(
                    install.notificationName, object: "refresh", userInfo: nil, deliverImmediately: true)
            }
            print("\(result.changed.count) changed.")
            if !result.errors.isEmpty { throw Problem(result.errors.joined(separator: "\n")) }
        }
        return
    }
    try fm.createDirectory(at: install.state, withIntermediateDirectories: true)
    let lockPath = install.state.appendingPathComponent("launcher.lock").path
    // Every earlier version leaves its lock file behind at its first start, also when it never saved preferences.
    let startedBefore = fm.fileExists(atPath: lockPath)
    let lock = open(lockPath, O_CREAT | O_RDWR | O_NOFOLLOW, 0o600)
    guard lock >= 0 else { throw Problem("Could not open the launcher lock.") }
    defer { close(lock) }
    if flock(lock, LOCK_EX | LOCK_NB) != 0 {
        DistributedNotificationCenter.default().postNotificationName(
            install.notificationName, object: "show", userInfo: nil, deliverImmediately: true)
        return
    }
    let ns = NSApplication.shared
    let delegate = try Application(install, hidden: hidden, startedBefore: startedBefore)
    ns.delegate = delegate
    withExtendedLifetime(delegate) { ns.run() }
}
do { try startBetterIcon() } catch { endStart(error) }
