import AppKit
import Carbon.HIToolbox
import CryptoKit
import UniformTypeIdentifiers
import WebKit

@main struct Checks {
    static var checks = 0
    /// With --reapply-only and BETTERICON_TEST_SOFT=1, every check is reported and a failure does not stop the
    /// run. That shows which of the re-apply checks fail on another build.
    static var soft = false
    static var softFailures = 0
    static func check(_ value: @autoclosure () throws -> Bool, _ name: String) throws {
        if soft {
            let passed = (try? value()) ?? false
            print((passed ? "PASS: " : "FAIL: ") + name)
            if passed { checks += 1 } else { softFailures += 1 }
            return
        }
        guard try value() else { throw Problem("FAILED: " + name) }
        checks += 1
    }
    static func rejects(_ name: String, _ action: () throws -> Void) throws {
        do { try action() } catch {
            checks += 1
            return
        }
        throw Problem("FAILED: " + name)
    }
    static func run(_ exe: String, _ arguments: [String]) throws -> Int32 {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: exe)
        p.arguments = arguments
        p.standardOutput = FileHandle.nullDevice
        p.standardError = FileHandle.nullDevice
        try p.run()
        p.waitUntilExit()
        return p.terminationStatus
    }
    static func fixtureApp(_ dir: URL, _ name: String, id: String, icon: URL, version: String = "1") throws -> URL {
        let app = dir.appendingPathComponent(name + ".app", isDirectory: true)
        let c = app.appendingPathComponent("Contents")
        try fm.createDirectory(at: c.appendingPathComponent("MacOS"), withIntermediateDirectories: true)
        try fm.createDirectory(at: c.appendingPathComponent("Resources"), withIntermediateDirectories: true)
        try fm.copyItem(at: URL(fileURLWithPath: "/usr/bin/true"), to: c.appendingPathComponent("MacOS/Example"))
        try fm.copyItem(at: icon, to: c.appendingPathComponent("Resources/Original.icns"))
        let plist = [
            "CFBundleIdentifier": id, "CFBundleName": name, "CFBundlePackageType": "APPL",
            "CFBundleExecutable": "Example", "CFBundleIconFile": "Original", "CFBundleVersion": version,
        ]
        try PropertyListSerialization.data(fromPropertyList: plist, format: .xml, options: 0).write(
            to: c.appendingPathComponent("Info.plist"))
        try check(run("/usr/bin/codesign", ["-fs", "-", app.path]) == 0, "sign disposable fixture")
        return app
    }
    static func forkBytes(_ url: URL) throws -> Data {
        try Data(contentsOf: url.appendingPathComponent("Icon\r/..namedfork/rsrc"))
    }
    static func systemImage(_ url: URL) throws -> [UInt8] {
        let png = try Artwork.png(NSWorkspace.shared.icon(forFile: url.path), pixels: 128)
        guard let rep = NSBitmapImageRep(data: png), let bytes = rep.bitmapData else {
            throw Problem("Could not sample the system icon.")
        }
        return Array(UnsafeBufferPointer(start: bytes, count: rep.bytesPerRow * rep.pixelsHigh))
    }
    /// Where an app's icon shows on its canvas, as macOS gives it to Finder, the Dock and Spotlight.
    static func iconShape(_ url: URL) -> NSRect? { Artwork.shape(NSWorkspace.shared.icon(forFile: url.path)) }
    /// Whether a shape's longer side is the system's app icon size and the shape is in the middle, to 4 of 1024 points.
    static func systemSized(_ shape: NSRect?) -> Bool {
        guard let shape else { return false }
        let near: CGFloat = 4.0 / 1024
        return abs(max(shape.width, shape.height) - Artwork.appIconFill) <= near && abs(shape.midX - 0.5) <= near
            && abs(shape.midY - 0.5) <= near
    }
    static func distance(_ a: [UInt8], _ b: [UInt8]) -> Double {
        guard a.count == b.count else { return 1 }
        let total = zip(a, b).reduce(0) { $0 + abs(Int($1.0) - Int($1.1)) }
        return Double(total) / Double(a.count * 255)
    }
    /// A plain test image: a rounded square in one color.
    static func paint(_ url: URL, _ color: NSColor) throws -> URL {
        guard
            let rep = NSBitmapImageRep(
                bitmapDataPlanes: nil, pixelsWide: 256, pixelsHigh: 256, bitsPerSample: 8, samplesPerPixel: 4,
                hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0),
            let context = NSGraphicsContext(bitmapImageRep: rep)
        else { throw Problem("Could not draw test artwork.") }
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = context
        color.setFill()
        NSBezierPath(roundedRect: NSRect(x: 16, y: 16, width: 224, height: 224), xRadius: 48, yRadius: 48).fill()
        NSGraphicsContext.restoreGraphicsState()
        guard let png = rep.representation(using: .png, properties: [:]) else { throw Problem("Could not encode test artwork.") }
        try png.write(to: url)
        return url
    }
    /// What a release disk image holds: the app at another version, outside every apps folder.
    static func release(_ root: URL, _ name: String, id: String, icon: URL, version: String) throws -> URL {
        let folder = root.appendingPathComponent("Releases/\(name)-\(version)-" + UUID().uuidString.prefix(6))
        try fm.createDirectory(at: folder, withIntermediateDirectories: true)
        return try fixtureApp(folder, name, id: id, icon: icon, version: version)
    }
    /// Install a release the way ArtCraft Launcher and the apps' own updaters do: copy it without resource forks,
    /// extended attributes or ACLs into a hidden staging folder beside the app, rename the old copy into a hidden
    /// backup folder, rename the new copy into place and delete the backup. As with the Launcher, another
    /// process makes the changes. `pause` runs after each step.
    static func launcherUpdate(_ app: URL, with release: URL, pause: (String) throws -> Void = { _ in }) throws {
        let parent = app.deletingLastPathComponent()
        let tag = String(UUID().uuidString.prefix(6))
        let staging = parent.appendingPathComponent(".artcraft-launcher-staging-\(getpid())-" + tag)
        try fm.createDirectory(at: staging, withIntermediateDirectories: false)
        try Data().write(to: staging.appendingPathComponent(".artcraft-launcher-staging"))
        let staged = staging.appendingPathComponent(app.lastPathComponent)
        guard try run("/usr/bin/ditto", ["--norsrc", "--noextattr", "--noacl", release.path, staged.path]) == 0 else {
            throw Problem("ditto could not stage the release")
        }
        try pause("staged")
        let backup = parent.appendingPathComponent(".artcraft-launcher-backup-" + tag)
        try fm.createDirectory(at: backup, withIntermediateDirectories: false)
        guard try run("/bin/mv", [app.path, backup.appendingPathComponent("old").path]) == 0 else {
            throw Problem("could not move the old copy aside")
        }
        try pause("moved aside")
        guard try run("/bin/mv", [staged.path, app.path]) == 0 else { throw Problem("could not move the new copy in") }
        try pause("swapped")
        guard try run("/bin/rm", ["-rf", backup.path, staging.path]) == 0 else { throw Problem("could not clean up") }
    }
    /// No custom icon on the bundle: what a Launcher update leaves.
    static func clean(_ app: URL) -> Bool {
        (try? customFlag(app)) == false && !fm.fileExists(atPath: app.appendingPathComponent("Icon\r").path)
    }
    static func recordURL(_ store: URL, _ path: String) -> URL {
        store.appendingPathComponent("records/" + digest(Data(path.utf8)) + ".json")
    }
    static func record(_ store: URL, _ path: String) -> [String: Any]? {
        guard let data = try? Data(contentsOf: recordURL(store, path)) else { return nil }
        return (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
    }
    /// Make a record look as BetterIcon 1.28.0 wrote it, without the fields added for re-applying.
    static func strip(_ store: URL, _ path: String) throws {
        let url = recordURL(store, path)
        guard var json = try JSONSerialization.jsonObject(with: Data(contentsOf: url)) as? [String: Any] else {
            throw Problem("Unreadable fixture record.")
        }
        for key in ["path", "bundleID", "version", "art", "iconFile", "gaveWay", "intent", "sized"] { json.removeValue(forKey: key) }
        try JSONSerialization.data(withJSONObject: json, options: [.prettyPrinted, .sortedKeys]).write(to: url, options: .atomic)
    }
    /// BetterIcon's identity of an app: device, inode, bundle ID and Info.plist digest.
    static func identity(of app: AppEntry) -> String {
        var st = stat()
        guard lstat(app.url.path, &st) == 0,
            let info = try? Data(contentsOf: app.launchURL.appendingPathComponent("Contents/Info.plist"))
        else { return "missing" }
        return "\(st.st_dev)/\(st.st_ino)/\(app.bundleID)/\(digest(info))"
    }
    /// Install a release where no copy is, as ArtCraft Launcher does after an uninstall: copy it into a hidden staging
    /// folder beside the path, rename it into place and remove the staging folder.
    static func launcherInstall(_ app: URL, with release: URL) throws {
        let parent = app.deletingLastPathComponent()
        let staging = parent.appendingPathComponent(".artcraft-launcher-staging-\(getpid())-" + UUID().uuidString.prefix(6))
        try fm.createDirectory(at: staging, withIntermediateDirectories: false)
        let staged = staging.appendingPathComponent(app.lastPathComponent)
        guard try run("/usr/bin/ditto", ["--norsrc", "--noextattr", "--noacl", release.path, staged.path]) == 0,
            try run("/bin/mv", [staged.path, app.path]) == 0, try run("/bin/rm", ["-rf", staging.path]) == 0
        else { throw Problem("could not install the release") }
    }
    /// Change an app's icon from another process, as Finder's Get Info does. BetterIcon's watcher ignores the
    /// icon writes of its own process. Nil removes the custom icon.
    static func setIconElsewhere(_ art: URL?, _ target: URL) throws {
        let me = Bundle.main.executablePath ?? CommandLine.arguments[0]
        guard try run(me, ["--set-icon", art?.path ?? "none", target.path]) == 0 else {
            throw Problem("another process could not change the icon of " + target.lastPathComponent)
        }
    }
    /// An .icns file of test artwork, for a release whose own icon differs.
    static func icns(_ png: URL) throws -> URL {
        let out = png.deletingPathExtension().appendingPathExtension("icns")
        guard try run("/usr/bin/sips", ["-s", "format", "icns", png.path, "--out", out.path]) == 0 else {
            throw Problem("sips could not make an icns file")
        }
        return out
    }
    /// An image file drawn the way `systemImage` draws an app's icon, to compare the two.
    static func look(_ file: URL) throws -> [UInt8] {
        guard let image = NSImage(contentsOf: file), let rep = NSBitmapImageRep(data: try Artwork.png(image, pixels: 128)),
            let bytes = rep.bitmapData
        else { throw Problem("Could not sample " + file.lastPathComponent) }
        return Array(UnsafeBufferPointer(start: bytes, count: rep.bytesPerRow * rep.pixelsHigh))
    }
    /// The address the Launcher grid uses for an artwork file.
    static func artLink(_ file: URL) -> String { "bettericon-art://image/" + digest(Data(("file:" + file.path).utf8)) }
    /// Wait without holding the main thread, so the app's own main-queue work goes on.
    @MainActor static func waitUntil(_ seconds: Double, _ condition: () -> Bool) async -> Bool {
        let end = Date().addingTimeInterval(seconds)
        while !condition() {
            if Date() > end { return false }
            try? await Task.sleep(nanoseconds: 50_000_000)
        }
        return true
    }
    /// Icon Services can take a moment to show a change in a long-running process.
    static func eventually(_ seconds: Double = 3, _ condition: () throws -> Bool) -> Bool {
        let end = Date().addingTimeInterval(seconds)
        while true {
            if (try? condition()) == true { return true }
            if Date() > end { return false }
            Thread.sleep(forTimeInterval: 0.1)
        }
    }
    /// A folder with personal and shared apps, its own BetterIcon state and its own releases.
    struct Scene {
        let root: URL, user: URL, all: URL, state: URL
        let store: AppIcons
        let catalog: AppCatalog
        func apps() -> [AppEntry] { catalog.discover() }
        func path(_ craft: String, _ scope: Scope? = nil) throws -> String {
            guard let app = apps().first(where: { $0.craft == craft && (scope == nil || $0.scope == scope) }) else {
                throw Problem(craft + " was not discovered")
            }
            return app.url.path
        }
        @discardableResult func apply(
            _ pack: Pack, scope: Scope? = nil, restore: Bool = false, only: String? = nil
        ) throws -> IconResult {
            let found = apps()
            let plan = store.review(apps: found, pack: pack, scope: scope, restore: restore, only: only)
            let result = try store.perform(plan, apps: found, pack: pack)
            guard result.errors.isEmpty else { throw Problem("fixture change failed: " + result.errors.joined(separator: " / ")) }
            return result
        }
    }
    static func scene(_ root: URL, _ name: String) throws -> Scene {
        let folder = root.appendingPathComponent(name)
        let user = folder.appendingPathComponent("Applications"), all = folder.appendingPathComponent("Shared")
        for apps in [user, all] { try fm.createDirectory(at: apps, withIntermediateDirectories: true) }
        let state = folder.appendingPathComponent("State/App Icons")
        return Scene(
            root: folder, user: user, all: all, state: state, store: AppIcons(state),
            catalog: AppCatalog(locations: [(user, .personal), (all, .shared)]))
    }
    static func shortcuts() throws {
        let choice = Preferences().hotkey
        try check(choice.enabled && choice.text == "⌃⌥A" && choice.isVoiceOverReadAll, "fresh launcher shortcut")
        let old = Data(#"{"enabled":true,"control":true,"option":true,"shift":true,"command":false,"key":"A"}"#.utf8)
        let stored = try JSONDecoder().decode(KeyChoice.self, from: old)
        try check(stored.text == "⌃⌥⇧A" && !stored.isVoiceOverReadAll, "preserve a previously saved shortcut")
        var presses = 0
        let launcher = GlobalKey { presses += 1 }
        let disabled = KeyChoice(enabled: false)
        try check(try launcher.use(choice, voiceOverEnabled: true).contains("VoiceOver"), "VoiceOver gets Read All")
        try check(choice.displayText(registered: launcher.isRegistered) == "⌃⌥A (unavailable)", "VoiceOver-paused shortcut keeps its combination in the footer")
        try check(try launcher.use(disabled, voiceOverEnabled: true).contains("disabled"), "disabled stays disabled")
        try check(disabled.displayText(registered: launcher.isRegistered) == "Disabled", "disabled shortcut label")

        // Opt in on a Mac where the default is available. All events stay inside this test process.
        guard ProcessInfo.processInfo.environment["BETTERICON_TEST_HOTKEY"] == "1" else { return }
        guard !NSWorkspace.shared.isVoiceOverEnabled else { throw Problem("VoiceOver is using the test shortcut.") }
        let other = GlobalKey {}
        func deliver() throws {
            var event: EventRef?
            guard CreateEvent(nil, OSType(kEventClassKeyboard), UInt32(kEventHotKeyPressed), GetCurrentEventTime(),
                0, &event) == noErr, let event else { throw Problem("Could not create a test hotkey event.") }
            defer { ReleaseEvent(event) }
            var id = EventHotKeyID(signature: 0x4249_434E, id: UInt32(kVK_ANSI_A) + choice.modifiers)
            guard SetEventParameter(event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID),
                MemoryLayout<EventHotKeyID>.size, &id) == noErr else { throw Problem("Could not set test hotkey ID.") }
            SendEventToEventTarget(event, GetApplicationEventTarget())
        }
        _ = try launcher.use(choice, voiceOverEnabled: false)
        try deliver()
        try check(choice.displayText(registered: launcher.isRegistered) == "⌃⌥A", "registered shortcut label")
        try check(presses == 1, "registered hotkey dispatches to the launcher callback")
        try rejects("an occupied shortcut is refused") { _ = try other.use(choice, voiceOverEnabled: false) }
        _ = try launcher.use(choice, voiceOverEnabled: true)
        try deliver()
        try check(presses == 1, "a queued event cannot open the paused launcher")
        _ = try other.use(choice, voiceOverEnabled: false)
        try rejects("another owner can take the released shortcut") { _ = try launcher.use(choice, voiceOverEnabled: false) }
        _ = try other.use(disabled)
        _ = try launcher.use(choice, voiceOverEnabled: false)
        try rejects("an invalid edit preserves the working shortcut") {
            _ = try launcher.use(KeyChoice(control: false, option: false), voiceOverEnabled: false)
        }
        try deliver()
        try check(presses == 2, "launcher resumes after VoiceOver and keeps a working shortcut after an invalid edit")
    }
    static func core(resources: URL, root: URL) throws -> Installation {
        let user = root.appendingPathComponent("Applications")
        let all = root.appendingPathComponent("Shared")
        for folder in [user, all] { try fm.createDirectory(at: folder, withIntermediateDirectories: true) }
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        let photo = try fixtureApp(user, "PhotoCraft", id: "local.bettericon.test.photo", icon: icon)
        let film = try fixtureApp(all, "FilmCraft", id: "local.bettericon.test.film", icon: icon)
        _ = try fixtureApp(user, "Uninstall PhotoCraft", id: "local.bettericon.uninstall", icon: icon)
        _ = try fixtureApp(user, "PhotoCraftBackup", id: "local.bettericon.unrelated", icon: icon)
        let alias = user.appendingPathComponent("My film shortcut")
        let bookmark = try film.bookmarkData(
            options: .suitableForBookmarkFile, includingResourceValuesForKeys: nil, relativeTo: nil)
        try URL.writeBookmarkData(bookmark, to: alias)
        let installed = try Installation(resources: resources, fixture: root)
        let apps = installed.catalog.discover()
        try check(
            apps.count == 3 && apps.contains(where: { $0.isAlias && $0.craft == "FilmCraft" }),
            "real bundles, aliases, and exclusion rules")
        let launchable = AppCatalog.launchEntries(apps)
        try check(
            launchable.count == 2 && launchable.contains(where: { $0.craft == "FilmCraft" && !$0.isAlias })
                && !launchable.contains(where: \.isAlias) && launchable.map(\.url) == apps.filter { !$0.isAlias }.map(\.url),
            "an alias of a listed app shares that app's Launcher entry, and the app itself is the entry, in the same order")
        let elsewhere = URL(fileURLWithPath: "/Volumes/Elsewhere/FilmCraft.app")
        let lone = AppEntry(name: "Film elsewhere", craft: "FilmCraft", url: alias, launchURL: elsewhere, bundleID: "local.bettericon.test.film", scope: .personal)
        try check(
            AppCatalog.launchEntries(apps + [lone]).contains(lone),
            "an alias of an app that is not listed keeps its own Launcher entry")
        // ArtCraft Launcher leads the grid. The other apps follow by name.
        let leadFolder = root.appendingPathComponent("Lead order")
        try fm.createDirectory(at: leadFolder, withIntermediateDirectories: true)
        _ = try fixtureApp(leadFolder, "AniCraft", id: "local.bettericon.test.ani", icon: icon)
        _ = try fixtureApp(leadFolder, "ArtCraft Launcher", id: "local.bettericon.test.launcher", icon: icon)
        let ordered = installed.catalog.discover(extraFolders: [leadFolder]).map(\.craft)
        try check(
            ordered.count == 5 && Array(ordered.prefix(2)) == ["ArtCraftLauncher", "AniCraft"],
            "ArtCraft Launcher leads the app grid and the other apps follow by name")
        let tiles: [[String: Any]] = [
            ["tile-data": ["file-data": ["_CFURLString": film.absoluteString]]],
            ["tile-data": ["file-data": ["_CFURLString": "https://example.invalid"]]],
        ]
        try check(AppCatalog.dockURLs(tiles) == [film], "only local Dock file references enter discovery")
        let published = try PublishedPacks(resources: resources, state: root.appendingPathComponent("test-pack-cache"))
        var packs = try published.list()
        try check(
            packs.count == 68 && packs.allSatisfy { $0.status == "Download" && $0.icons.isEmpty && $0.appFiles.isEmpty }
                && packs.filter { $0.expanded && $0.canApps && !$0.canFiles && $0.beyondApps.count == 90 }.count == 13
                && !fm.fileExists(atPath: resources.appendingPathComponent("Packs").path),
            "the installer lists 68 packs, 13 of them expanded ones with icons for 90 other apps, and carries none of their artwork")
        let komplett = packs.filter { $0.id.hasPrefix("Craft-Icons-Komplett/") }
        let mike = packs.filter { $0.id.hasPrefix("Craft-Icons-Mike22/") }
        try check(komplett.count == 5 && komplett.allSatisfy { !$0.canApps && $0.canFiles && $0.icons.isEmpty }
            && mike.count == 3 && mike.allSatisfy { $0.canApps && $0.canFiles }
            && packs.filter(\.canFiles).count == 19 && packs.filter { $0.canApps && !$0.expanded }.count == 39,
            "Komplett's five packs and Mike22's three file type sets are file type packs")
        // Cardboard's PNG files serve as PNG art in the checks below, so it is fetched without its WebP twins. The others
        // come as the Mac fetches them: an icon's WebP twin alone.
        _ = try published.list("acquire", id: "Craft-Icons-Zach/Cardboard", readsWebP: false)
        _ = try published.list("acquire", id: "Craft-Icons-Komplett/Standard")
        _ = try published.list("acquire", id: "Craft-Icons-Mike22/CraftApps AIO November - Dark")
        packs = try published.list("acquire", id: "Craft-Icons-Zach/Edgework")
        // Remove pack's Clear local copy: the helper deletes the pack's download; the pack stays listed, to download again.
        let edgeFiles = packs.first { $0.name == "Edgework" }!.icons.values.map(\.path)
        let forgotten = try published.list("forget", id: "Craft-Icons-Zach/Edgework").first { $0.name == "Edgework" }
        let cardboardKept = try published.list().first { $0.name == "Cardboard" }?.status == "Downloaded"
        // Counted now: the download below puts the files back at the same paths.
        let edgeLeft = edgeFiles.filter { fm.fileExists(atPath: $0) }.count
        packs = try published.list("acquire", id: "Craft-Icons-Zach/Edgework")
        let edgeAgain = packs.first { $0.name == "Edgework" }?.status
        try check(
            !edgeFiles.isEmpty && forgotten?.status == "Download" && forgotten?.icons.isEmpty == true
                && edgeLeft == 0 && cardboardKept && edgeAgain == "Downloaded",
            "Clear local copy deletes a pack's download and keeps it listed and other packs downloaded, and it downloads again: "
                + "\(edgeFiles.count) files, after \(forgotten?.status ?? "missing") with \(forgotten?.icons.count ?? -1) icons, "
                + "\(edgeLeft) left, Cardboard kept \(cardboardKept), again \(edgeAgain ?? "missing")")
        let cardboard = packs.first { $0.name == "Cardboard" }!
        let edge = packs.first { $0.name == "Edgework" }!
        let photoArt = cardboard.icons["PhotoCraft"]!
        let filmArt = cardboard.icons["FilmCraft"]!
        let standard = packs.first { $0.id == "Craft-Icons-Komplett/Standard" }!
        let standardFiles = (fm.enumerator(at: root.appendingPathComponent("test-pack-cache/pack-cache/downloads"), includingPropertiesForKeys: nil)?
            .compactMap { $0 as? URL } ?? []).filter { $0.path.contains("/Craft-Icons-Komplett/Standard/") && !$0.hasDirectoryPath }
        try check(
            Set(cardboard.icons.values.map(\.pathExtension)) == ["png"] && !standardFiles.isEmpty
                && Set(standardFiles.map(\.pathExtension)) == ["webp"] && Set(standard.appFiles.values.map(\.pathExtension)) == ["webp"],
            "a published pack downloads one file per icon: its WebP twins, or its PNG files when asked for those")
        let standardArt = published.fileArt(standard), standardTiles = published.fileTiles(standard)
        try check(!cardboard.canFiles && published.fileArt(cardboard).isEmpty && standard.appFiles.count == 14
            && standardArt.count == 27 && standardArt[".psd"] == standard.appFiles["PhotoCraft"] && standardArt[".anicraft"] == nil
            && standardTiles.count == 14 && standardTiles.contains {
                $0.name == "PhotoCraft" && $0.hint.contains("\n.png\n") && $0.hint.contains("\n.jpg\n")
            },
            "an app's file artwork covers every file type that app opens, and an app icon pack has none")
        let engine = FolderIcons(formats: published.formats)
        let glb = root.appendingPathComponent("sample.GLB")
        let obj = root.appendingPathComponent("sample.obj")
        var meshes = Pack(id: "meshes", name: "Meshes", author: "", icons: [:], documents: [".obj": photoArt])
        try check(published.fileArt(meshes)[".glb"] == nil
            && engine.artwork(for: glb, in: published.fileArt(meshes, includeFallbacks: true)) == photoArt,
            "a legacy OBJ design still covers a GLB in Apply without adding a stored assignment")
        meshes.documents[".glb"] = filmArt
        let exact = published.fileArt(meshes, includeFallbacks: true)
        try check(engine.artwork(for: glb, in: exact) == filmArt && engine.artwork(for: obj, in: exact) == photoArt,
            "GLB and OBJ use their own artwork when both designs are present")
        let mixedPack = packs.first { $0.id == "Craft-Icons-Mike22/CraftApps AIO November - Dark" }!
        try check(
            mixedPack.status == "Downloaded" && mixedPack.icons.count == 15 && mixedPack.appFiles.count == 14
                && published.fileArt(mixedPack).count == 28,
            "a downloaded Mike22 pack carries both app icons and file type artwork")
        let lib = try PackLibrary(installed.state.appendingPathComponent("Packs"))
        lib.formats = published.formats
        let listed = lib.visible(packs)
        let authors = listed.dropFirst().map { $0.author.lowercased() }
        try check(
            listed.first?.isDefault == true && authors == authors.sorted()
                && zip(listed.dropFirst(), listed.dropFirst(2)).allSatisfy {
                    $0.author != $1.author || $0.name.lowercased() <= $1.name.lowercased()
                }
                && listed.firstIndex { $0.id == "Craft-Icons-Mains/Stained Glass" }! < listed.firstIndex { $0.id.hasPrefix("Craft-Icons-Mike22/") }!
                && listed.lastIndex { $0.id.hasPrefix("Craft-Icons-Mike22/") }! < listed.firstIndex { $0.id == "Craft-Icons-Zach/Cardboard" }!,
            "packs are listed by author, then by name, after the default")
        let sharedFolder = root.appendingPathComponent("Shared file art")
        try fm.createDirectory(at: sharedFolder.appendingPathComponent("FileTypes"), withIntermediateDirectories: true)
        try fm.copyItem(at: photoArt, to: sharedFolder.appendingPathComponent("FileTypes/PhotoCraft-PSD.png"))
        try fm.copyItem(at: filmArt, to: sharedFolder.appendingPathComponent("FileTypes/pcraft.png"))
        let sharedID = try lib.importPack(sharedFolder)
        let shared = lib.visible(packs).first { $0.id == sharedID }!
        try check(!shared.canApps && shared.canFiles && Set(shared.documents.keys) == [".pcraft", ".psd", ".png"]
            && (try Data(contentsOf: shared.documents[".pcraft"]!)) == (try Data(contentsOf: filmArt))
            && (try Data(contentsOf: shared.documents[".psd"]!)) == (try Data(contentsOf: photoArt)),
            "imported app-named file artwork is stored for each of the app's formats without replacing a format's own")
        try fm.copyItem(at: filmArt, to: sharedFolder.appendingPathComponent("FileTypes/PhotoCraft-PNG.png"))
        try rejects("two images for one app's files are refused") { _ = try lib.importPack(sharedFolder) }
        try lib.remove(shared)
        let docID = try lib.store(name: "Project only", author: "Fixture", files: [".pcraft": photoArt])
        let doc = lib.visible(packs).first { $0.id == docID }!
        let localPreview = try published.preview(doc)
        try check(localPreview.flatMap { NSImage(contentsOf: $0) } != nil, "personal file pack produces a local hover preview")
        let archive = root.appendingPathComponent("documents.zip")
        try lib.export(doc, to: archive)
        try lib.remove(doc)
        let roundID = try lib.importPack(archive)
        let round = lib.visible(packs).first { $0.id == roundID }!
        try check(!round.canApps && round.canFiles && round.documents[".pcraft"] != nil, "FileTypes ZIP round trip")
        let file = root.appendingPathComponent("example.pcraft"), contents = Data("project data".utf8)
        try contents.write(to: file)
        let entry = AppEntry(name: "example.pcraft", craft: ".pcraft", url: file, launchURL: file, bundleID: "", scope: .personal, isDocument: true)
        let storeFiles = AppIcons(installed.state.appendingPathComponent("File Test"))
        let filePack = Pack(id: doc.id, name: doc.name, author: doc.author, icons: published.fileArt(round))
        let originalFile = try systemImage(file)
        for restore in [false, true] {
            let plan = storeFiles.review(apps: [entry], pack: filePack, scope: .personal, restore: restore)
            let result = try storeFiles.perform(plan, apps: [entry], pack: filePack)
            try check(result.changed.count == 1 && result.errors.isEmpty, "apply and restore a Finder project icon: " + result.errors.joined())
            let difference = try distance(systemImage(file), originalFile)
            try check(restore ? difference < 0.02 : difference > 0.05, "Finder resolves project file artwork")
            try check(try Data(contentsOf: file) == contents, "project data is preserved")
        }
        let first = try lib.store(
            name: "Mixed", author: "Artist", files: ["PhotoCraft": photoArt, "FilmCraft": filmArt])
        let p = lib.visible(packs).first { $0.id == first }!
        let revision = p.icons["FilmCraft"]!
        let second = try lib.store(
            name: "Mixed", author: "Artist",
            files: ["PhotoCraft": edge.icons["PhotoCraft"]!, "FilmCraft": revision], editing: p)
        try check(
            first == second && fm.fileExists(atPath: revision.path),
            "personal edit retains identity and older revision")
        let edited = lib.visible(packs).first { $0.id == second }!
        try check(
            try Data(contentsOf: edited.icons["FilmCraft"]!) == Data(contentsOf: filmArt),
            "unaltered assignments preserved")
        let zip = root.appendingPathComponent("A renamed export.zip")
        try lib.export(edited, to: zip)
        try lib.remove(edited)
        let importedID = try lib.importPack(zip)
        let imported = lib.visible(packs).first { $0.id == importedID }!
        try check(
            imported.name == "Mixed" && imported.author == "Artist" && imported.icons.count == 2,
            "Windows ZIP metadata and images round trip")
        try check(
            try Data(contentsOf: imported.icons["PhotoCraft"]!) == Data(contentsOf: edge.icons["PhotoCraft"]!),
            "ZIP preserves original artwork")
        try lib.remove(edge)
        try check(!lib.visible(packs).contains { $0.id == edge.id }, "hidden built-in pack")
        try lib.restoreBuiltins()
        try check(lib.visible(packs).contains { $0.id == edge.id }, "restore built-ins")
        let folder = root.appendingPathComponent("Folder pack")
        try fm.createDirectory(at: folder, withIntermediateDirectories: true)
        let svg = Data(
            #"<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 16 16"><defs><linearGradient id="g"><stop stop-color="red"/></linearGradient></defs><rect width="16" height="16" fill="url(#g)"/></svg>"#
                .utf8)
        try svg.write(to: folder.appendingPathComponent("PhotoCraft.svg"))
        try fm.copyItem(at: photoArt, to: folder.appendingPathComponent("PhotoCraft.png"))
        let folderID = try lib.importPack(folder)
        try check(
            lib.visible(packs).first { $0.id == folderID }?.icons["PhotoCraft"]?.pathExtension == "svg",
            "SVG wins over PNG")
        try svg.write(to: folder.appendingPathComponent("PhotoCraft-copy.svg"))
        try rejects("ambiguous preferred artwork is refused") { _ = try lib.importPack(folder) }
        try rejects("invalid image cannot replace an assignment") {
            _ = try Artwork.validate(Data([1, 2, 3]), ext: "png")
        }
        let bad = Data(
            #"<svg xmlns="http://www.w3.org/2000/svg"><image href="https://example.invalid/image.png"/></svg>"#
                .utf8)
        try rejects("external SVG image is refused") { _ = try Artwork.validate(bad, ext: "svg") }
        try check(Artwork.validate(Data(contentsOf: icon), ext: "icns") >= 512, "native ICNS decode")
        // WebP artwork is kept as PNG. The fixture is a 32 pixel square with transparent edges around a red center.
        let lossy = Data(base64Encoded: "UklGRoYAAABXRUJQVlA4WAoAAAAQAAAAHwAAHwAAQUxQSBQAAAABUNq2AZP/nw4sHCwiJoAZGv+td1ZQOCBMAAAA0AMAnQEqIAAgAADAEiWgAgAvwH4AfsB/gDK+UsIF+KQ22wf7OtcAAP7+ex//8gr//H8n//jjOf//azf//7eqPCwi1MICOKos6fgAAA==")!
        let lossless = Data(base64Encoded: "UklGRioAAABXRUJQVlA4TB0AAAAvH8AHEA8wPMM9KPMf8BDTEPqXdpsCEf2fAHq95QA=")!
        let webpFolder = root.appendingPathComponent("WebP pack")
        try fm.createDirectory(at: webpFolder.appendingPathComponent("FileTypes"), withIntermediateDirectories: true)
        try lossy.write(to: webpFolder.appendingPathComponent("PhotoCraft.webp"))
        try lossless.write(to: webpFolder.appendingPathComponent("FileTypes/pcraft.webp"))
        try lossless.write(to: webpFolder.appendingPathComponent("FilmCraft.webp"))
        try fm.copyItem(at: filmArt, to: webpFolder.appendingPathComponent("FilmCraft.png"))
        func square(_ file: URL?) -> Bool {
            guard let file, file.pathExtension == "png", let data = try? Data(contentsOf: file),
                let pixels = NSBitmapImageRep(data: data), pixels.pixelsWide == 32, pixels.pixelsHigh == 32,
                let corner = pixels.colorAt(x: 1, y: 1), let center = pixels.colorAt(x: 16, y: 16)
            else { return false }
            return corner.alphaComponent == 0 && center.alphaComponent == 1 && center.redComponent > 0.75
                && center.greenComponent < 0.4
        }
        let webpID = try lib.importPack(webpFolder)
        let webp = lib.visible(packs).first { $0.id == webpID }!
        // FilmCraft comes as a WebP and a PNG. The WebP, the 32 pixel square, wins.
        try check(
            square(webp.icons["PhotoCraft"]) && square(webp.documents[".pcraft"]) && square(webp.icons["FilmCraft"]),
            "WebP artwork is kept as PNG with its transparency, and WebP is preferred over a PNG of the same icon")
        let chosenWebP = root.appendingPathComponent("chosen.webp")
        try lossless.write(to: chosenWebP)
        let chosenID = try lib.store(name: "WebP choice", author: "", files: ["PhotoCraft": chosenWebP])
        try check(
            square(lib.visible(packs).first { $0.id == chosenID }?.icons["PhotoCraft"]),
            "a chosen WebP icon is stored as PNG")
        try rejects("a PNG named as WebP is refused") {
            _ = try Artwork.validate(Data(contentsOf: photoArt), ext: "webp")
        }
        // File icons for a whole folder: every matching file, new files, and only BetterIcon's own work undone.
        let projects = root.appendingPathComponent("Folder icons/Projects")
        try fm.createDirectory(at: projects.appendingPathComponent("Nested"), withIntermediateDirectories: true)
        let fileA = projects.appendingPathComponent("a.pcraft"), fileB = projects.appendingPathComponent("Nested/b.PCRAFT")
        let own = projects.appendingPathComponent("own.pcraft"), notes = projects.appendingPathComponent("notes.txt")
        let hidden = projects.appendingPathComponent(".hidden.pcraft")
        for file in [fileA, fileB, own, notes, hidden] { try Data("project".utf8).write(to: file) }
        let past = Date(timeIntervalSince1970: 1_700_000_000)
        try fm.setAttributes([.modificationDate: past], ofItemAtPath: fileA.path)
        try check(
            setFinderIcon(NSImage(contentsOf: icon), own.path),
            "a fixture file takes an icon of its own")
        let plainFile = try systemImage(fileA), ownIcon = try systemImage(own)
        let folderIcons = FolderIcons(formats: published.formats)
        func marked(_ file: URL) -> Bool { (try? attribute(FolderIcons.marker, file)) != nil }
        let covered = folderIcons.apply(projects, art: [".pcraft": photoArt])
        try check(
            covered.changed == 2 && covered.kept == 1 && covered.current == 0 && covered.errors.isEmpty
                && marked(fileA) && marked(fileB) && !marked(own) && !marked(notes) && !marked(hidden),
            "a folder's matching files take the pack's icon, and a file with its own icon is left alone: \(covered)")
        try check(
            try distance(systemImage(fileA), plainFile) > 0.05 && distance(systemImage(fileB), plainFile) > 0.05
                && distance(systemImage(own), ownIcon) < 0.02,
            "Finder shows the pack's icon on the covered files only")
        try check(
            try Data(contentsOf: fileA) == Data("project".utf8)
                && fileA.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate == past,
            "a covered file keeps its contents and its modification date")
        let again = folderIcons.apply(projects, art: [".pcraft": photoArt])
        try check(again.changed == 0 && again.current == 2 && again.kept == 1, "a second pass changes nothing: \(again)")
        let fileC = projects.appendingPathComponent("Nested/c.pcraft")
        try Data("project".utf8).write(to: fileC)
        let later = folderIcons.apply(projects, art: [".pcraft": photoArt])
        try check(later.changed == 1 && later.current == 2 && marked(fileC), "a new file in the folder takes the icon: \(later)")
        let coveredIcon = try systemImage(fileA)
        let switched = folderIcons.apply(projects, art: [".pcraft": filmArt])
        try check(
            switched.changed == 3 && switched.kept == 1 && (try distance(systemImage(fileA), coveredIcon)) > 0.02,
            "another pack replaces the icons BetterIcon set: \(switched)")
        let reported = DispatchSemaphore(value: 0)
        let watcher = FolderWatcher { files in
            if files.contains(where: { $0.lastPathComponent == "d.pcraft" }) { reported.signal() }
        }
        watcher.watch([projects])
        Thread.sleep(forTimeInterval: 0.8)
        try Data("project".utf8).write(to: projects.appendingPathComponent("d.pcraft"))
        try check(reported.wait(timeout: .now() + 15) == .success, "a watched folder reports a new file")
        watcher.stop()
        let undone = folderIcons.restore(projects)
        try check(
            undone.restored == 3 && undone.errors.isEmpty && !marked(fileA) && !marked(fileB) && !marked(fileC)
                && (try distance(systemImage(fileA), plainFile)) < 0.02 && (try distance(systemImage(own), ownIcon)) < 0.02,
            "restoring a folder removes only the icons BetterIcon set: \(undone)")
        let store = AppIcons(installed.state.appendingPathComponent("App Icons"))
        func apply(_ pack: Pack, _ scope: Scope, _ restore: Bool = false, _ only: String? = nil) throws
            -> IconResult
        {
            let plan = store.review(apps: apps, pack: pack, scope: scope, restore: restore, only: only)
            let result = try store.perform(plan, apps: apps, pack: pack)
            try check(result.errors.isEmpty, "apply/restore completed: " + result.errors.joined(separator: " / "))
            return result
        }
        let original = try systemImage(film)
        let plan = store.review(apps: apps, pack: cardboard, scope: .shared, restore: false)
        try check(
            plan.rows.count == 1 && plan.rows[0].change
                && !fm.fileExists(atPath: film.appendingPathComponent("Icon\r").path),
            "preview is read-only and respects scope")
        let originalOther = try systemImage(photo)
        try check(try apply(cardboard, .shared).changed.count == 1, "apply to actual shared bundle")
        try check(
            try distance(systemImage(film), original) > 0.05 && distance(systemImage(photo), originalOther) < 0.02,
            "macOS resolves replacement; personal app stays original")
        try check(
            run("/usr/bin/codesign", ["--verify", film.path]) == 0,
            "sealed executable/resources verify while themed")
        try check(try apply(edge, .shared).changed.count == 1, "switch theme without replacing backup")
        try check(try apply(.defaults, .shared, true, "FilmCraft").changed.count == 1, "selective restore")
        try check(
            try distance(systemImage(film), original) < 0.02
                && run("/usr/bin/codesign", ["--verify", "--strict", film.path]) == 0,
            "original system artwork and strict signature restored")
        // An interrupted change can leave the custom-icon flag without its icon. Finder then draws a generic icon.
        let iconFile = film.appendingPathComponent("Icon\r")
        _ = try apply(cardboard, .shared)
        try fm.removeItem(at: iconFile)
        let halfway = store.review(apps: apps, pack: edge, scope: .shared, restore: false)
        try check(halfway.rows.count == 1 && halfway.rows[0].change, "a half-finished icon change is offered again instead of being left alone")
        try check(try apply(edge, .shared).changed.count == 1 && distance(systemImage(film), original) > 0.05,
            "applying a pack repairs an app left with a generic icon")
        try fm.removeItem(at: iconFile)
        try check(try apply(.defaults, .shared, true).changed.count == 1, "a half-finished icon change can be restored")
        try check(
            try distance(systemImage(film), original) < 0.02
                && run("/usr/bin/codesign", ["--verify", "--strict", film.path]) == 0,
            "restoring removes the leftover flag, so the app shows its own icon again")
        let external = NSImage(
            contentsOf: resources.appendingPathComponent("Brand/betterIcon_icon_clay_dark.png"))!
        try check(
            setFinderIcon(external, photo.path), "seed pre-existing Finder icon"
        )
        let custom = try forkBytes(photo)
        let stale = store.review(apps: apps, pack: edge, scope: .personal, restore: false, only: "PhotoCraft")
        _ = try apply(cardboard, .personal, false, "PhotoCraft")
        try rejects("stale review cannot overwrite a newer operation") {
            _ = try store.perform(stale, apps: apps, pack: edge)
        }
        _ = try apply(.defaults, .personal, true, "PhotoCraft")
        try check(try forkBytes(photo) == custom, "restore exact pre-existing custom resource fork")
        _ = try apply(cardboard, .personal, false, "FilmCraft")
        try check(
            (try URL(resolvingAliasFileAt: alias, options: .withoutUI)).resolvingSymlinksInPath().path == film.resolvingSymlinksInPath().path
                && (try distance(systemImage(film), original)) < 0.02,
            "Finder alias keeps launch target and does not alter shared bundle")
        _ = try apply(.defaults, .personal, true, "FilmCraft")
        _ = try apply(cardboard, .personal, false, "PhotoCraft")
        try check(
            setFinderIcon(external, photo.path),
            "simulate user changing an icon after Apply")
        let conflict = store.review(
            apps: apps, pack: .defaults, scope: .personal, restore: true, only: "PhotoCraft")
        try check(
            !conflict.rows[0].change && conflict.rows[0].message.contains("outside BetterIcon"),
            "preserve external icon changes")
        let rect = PopupWindow.placed(
            size: NSSize(width: 900, height: 818), reserving: NSSize(width: 300, height: 240), around: NSPoint(x: 1310, y: 15),
            in: NSRect(x: 20, y: 20, width: 1200, height: 700), belowMenu: false)
        try check(rect.maxX == 1220 && rect.minY == 20 && rect.height == 700, "popup clamped to current display")
        return installed
    }
    @MainActor static func ui(_ install: Installation, out: URL) async throws {
        let flat = "Craft-Icons-VimiummuimiV/Modern Flat"
        let personal = try PackLibrary(install.state.appendingPathComponent("Packs")).visible([])
        guard let appPack = personal.first(where: { $0.personal && $0.canApps }),
              let filePack = personal.first(where: { $0.personal && !$0.documents.isEmpty }) else {
            throw Problem("Missing personal pack fixtures")
        }
        // A new installation has applied nothing. A pack that is only chosen there must not reach the Launcher.
        for upgraded in [false, true] {
            let folder = fm.temporaryDirectory.appendingPathComponent("bettericon-new-" + UUID().uuidString)
            defer { try? fm.removeItem(at: folder) }
            for name in ["Applications", "Shared"] {
                try fm.createDirectory(at: folder.appendingPathComponent(name), withIntermediateDirectories: true)
            }
            let new = try Installation(resources: install.resources, fixture: folder)
            if upgraded { _ = try updatePreferences(new.state) { $0.selected = "Craft-Icons-Zach/Ink" } }
            let applied = try Application(new, hidden: true).prefs.appliedPack
            try check(applied == (upgraded ? "Craft-Icons-Zach/Ink" : Pack.defaults.id), upgraded
                ? "an upgraded installation keeps showing the pack it had chosen"
                : "a new installation starts with the original icons as the applied pack")
        }
        _ = try updatePreferences(install.state) {
            $0.selected = appPack.id
            $0.fileSelected = flat + " - Bolt - Sliders"
        }
        let migrated = try Application(install, hidden: true)
        try check(migrated.prefs.selected == appPack.id && migrated.prefs.fileSelected == nil,
                  "an app icon pack saved as the file choice gives way to the original file icons, keeping the personal app pack")
        _ = try updatePreferences(install.state) {
            $0.selected = flat + " - Spark - Knob"
            $0.fileSelected = filePack.id
        }
        var openedURLs = [URL]()
        let allowPackCheck = DispatchSemaphore(value: 0)
        let host = try Application(install, hidden: true, openProjectURL: { url in
            openedURLs.append(url)
            return true
        }, checkPackUpdates: { previous in
            guard previous == nil, allowPackCheck.wait(timeout: .now() + 60) == .success else {
                throw Problem("Unexpected startup pack update check")
            }
            return PackUpdateCheck(revision: "published", baseline: "seed", count: 2)
        })
        let prefs = try saved(Preferences.self, at: install.state.appendingPathComponent("preferences.json"), fallback: Preferences())
        try check(prefs.selected == flat && prefs.fileSelected == filePack.id, "app selection migrates on disk and preserves personal file choice")
        host.applicationDidFinishLaunching(Notification(name: NSApplication.didFinishLaunchingNotification))
        // Offscreen WebKit and AppKit surface; no input to the desktop.
        let web = host.web!
        func js(_ source: String) async throws -> Any? { try await web.evaluateJavaScript(source) }
        func until(_ source: String) async throws {
            for _ in 0..<600 {
                if let b = try? await js(source) as? Bool, b { return }
                try await Task.sleep(nanoseconds: 100_000_000)
            }
            throw Problem("Interface timed out: " + source)
        }
        try await until("typeof model !== 'undefined' && model && model.apps.length===2 && !working")
        try check(true, "actual app discovers fixture apps and creates its grids")
        let gridNames = try await js("model.apps.map(a => a.name).join('|')") as? String ?? ""
        try check(gridNames == "FilmCraft|PhotoCraft", "the Launcher shows FilmCraft once, not again for its alias: \(gridNames)")
        // In core, the user changed PhotoCraft's icon after Apply. The app notices at its start and leaves it alone.
        try await until("model.status.startsWith('PhotoCraft keeps the icon you gave it.')")
        try check(true, "at its start BetterIcon notices an icon the user gave an app after Apply, leaves it alone and says so")
        try await until("model.packs.filter(p=>p.id.startsWith('\(flat)')).length===1 && model.packs.some(p=>p.id==='\(flat)' && p.canApps && !p.canFiles) && model.filePack.id==='\(filePack.id)'")
        let lists = try await js("""
            (() => {
              const komplett = model.packs.filter(p => p.id.startsWith('Craft-Icons-Komplett/'));
              return komplett.length === 5 && komplett.every(p => !p.canApps && p.canFiles) &&
                model.packs.filter(p => p.canFiles && !p.default && !p.personal).length === 19 &&
                model.packs.find(p => p.default).canFiles;
            })()
            """)
        try check(lists as? Bool == true, "the file type list holds the nineteen file type packs and the original file icons")
        // The menu bar menu, captured instead of shown: opening, launching, Settings and leaving.
        var menuTitles = [String](), untippedItems = [String]()
        host.statusMenu { menu, _ in
            menuTitles = menu.items.map { $0.isSeparatorItem ? "-" : $0.title }
            untippedItems = menu.items.filter { !$0.isSeparatorItem && ($0.toolTip ?? "").isEmpty }.map(\.title)
        }
        try check(
            menuTitles == ["Open BetterIcon", "Launch an ArtCraft app", "Manage Icons…", "Settings…", "-", "Exit BetterIcon"]
                && untippedItems.isEmpty,
            "the menu bar menu holds opening, launching, Manage Icons, Settings and Exit, each with a tip: \(menuTitles) \(untippedItems)")
        let footerStyle = """
            ['fontFamily','fontSize','fontWeight','lineHeight','color'].every(
              key => getComputedStyle(el('launcherShortcut'))[key] === getComputedStyle(el('version'))[key])
            """
        let stylesMatch = try await js(footerStyle)
        try check(stylesMatch as? Bool == true, "shortcut and version share theme color and type")
        let inCorner = try await js("""
            (() => {
              const link = el('launcherShortcut').getBoundingClientRect(), grid = el('apps').getBoundingClientRect();
              return el('launcherShortcut').textContent === 'Launcher shortcut · ⌃⌥A' &&
                Math.abs(link.left - grid.left) < 1 && link.top >= grid.bottom &&
                link.right < innerWidth / 2 && innerHeight - link.bottom < 32;
            })()
            """)
        try check(inCorner as? Bool == true, "shortcut is at the lower left outside the scrolling grid")
        let cache = install.state.appendingPathComponent("pack-cache")
        func acquired() -> Int { ((try? fm.contentsOfDirectory(atPath: cache.appendingPathComponent("acquired").path)) ?? []).count }
        try check(acquired() == 1 && host.prefs.selected == flat, "opening downloads nothing but the app pack that was chosen before")
        let shown = try await js("model.pack.id==='\(flat)' && model.pack.status==='Downloaded'") as? Bool
        try check(shown == true, "a chosen pack that was not on the computer is downloaded again and shown as the choice")
        let packsBeforeCheck = try await js("JSON.stringify(model.packs)") as? String
        let selectionsBeforeCheck = [host.prefs.selected, host.prefs.fileSelected]
        allowPackCheck.signal()
        try await until("model.packUpdateCount === 2 && el('refreshPacks').classList.contains('has-pack-updates')")
        let packBadge = try await js("""
            (() => {
                const button = el('refreshPacks'), dot = getComputedStyle(button, '::after');
                return page === 'launcher' && !working && !button.disabled && dot.width === '7px' &&
                    button.title === 'Check for new icon packs and for updates to the packs you have.' &&
                    button.getAttribute('aria-describedby') === 'packUpdateDescription' &&
                    el('packUpdateDescription').textContent === '2 new or updated icon packs available.';
            })()
            """)
        try check(packBadge as? Bool == true, "startup pack checks show an accessible badge without interrupting the launcher")
        let packsAfterCheck = try await js("JSON.stringify(model.packs)") as? String
        try check(packsBeforeCheck == packsAfterCheck && selectionsBeforeCheck == [host.prefs.selected, host.prefs.fileSelected] &&
                  acquired() == 1,
                  "startup pack checks preserve the displayed catalog and pack choices without downloading artwork")
        // The Settings page's row for the available packs, with the page opened by the gear in Manage Icons.
        _ = try await js("el('manageTab').click(); true")
        try await until("page==='manage' && document.body.dataset.page==='manage'")
        _ = try await js("el('manageSettings').click(); true")
        try await until("document.body.dataset.page==='settings'")
        _ = try await js("el('settingsRefreshPacks').click(); true")
        try await until("model.status==='Available icon packs refreshed.' && !working")
        let toldOnPage = try await js("""
            document.body.dataset.page === 'settings' && el('settingsStatus').textContent === 'Available icon packs refreshed.'
            """)
        _ = try await js("el('settingsBack').click(); true")
        try await until("document.body.dataset.page==='manage'")
        let badgeCleared = try await js("""
            model.packUpdateCount === 0 && !el('refreshPacks').classList.contains('has-pack-updates') &&
                !el('refreshPacks').hasAttribute('aria-describedby')
            """)
        try check(badgeCleared as? Bool == true, "successful manual refresh clears both the dot and its description")
        try check(acquired() == 1 && toldOnPage as? Bool == true, "the Settings page's refresh fetches metadata only and tells on the page")
        try await until("page==='manage'")
        let refreshLayout = try await js("""
            (() => {
                const apps = el('packs').getBoundingClientRect(), picker = el('filePacks'), button = el('refreshPacks');
                const a = picker.getBoundingClientRect(), b = button.getBoundingClientRect();
                return picker.nextElementSibling === button && b.left > a.right && a.left > apps.right &&
                    Math.abs(a.top - b.top) < 1 && Math.abs(a.height - b.height) < 1 &&
                    Math.abs(a.top - apps.top) < 1 && Math.abs(a.height - apps.height) < 1 &&
                    document.querySelectorAll('#refreshPacks').length === 1 &&
                    document.querySelector('label[for=packs]').textContent === 'App icon pack' &&
                    document.querySelector('label[for=filePacks]').textContent === 'File type icon pack' &&
                    button.title === 'Check for new icon packs and for updates to the packs you have.' &&
                    button.getAttribute('aria-label') === 'Refresh available icon packs' &&
                    button.querySelector('svg path') !== null;
            })()
            """)
        try check(refreshLayout as? Bool == true, "the app and file type pickers share one row with a single refresh button at its right")
        let untipped = try await js("""
            [...document.querySelectorAll('button, input, select')]
                .filter(c => !c.closest('#packOptions') && !(c.title || c.closest('[title]')))
                .map(c => c.id || c.textContent.trim()).join(' | ')
            """) as? String ?? "?"
        try check(untipped.isEmpty, "every button, box and field in the window has a tooltip that says what it does: \(untipped)")
        let captions = try await js("""
            (() => {
                const shown = [...document.querySelectorAll('#manage .actions button')].filter(b => !b.hidden);
                return el('remove').textContent === 'Remove app pack' && el('removeFiles').textContent === 'Remove file pack' &&
                    el('restore').textContent === 'Restore app defaults…' &&
                    document.querySelector('label[for=slider]').textContent === 'Launcher icon size' &&
                    el('exact').getAttribute('aria-label') === 'Launcher icon size in pixels' &&
                    shown.every(b => b.scrollWidth <= b.clientWidth && b.getBoundingClientRect().height < 40);
            })()
            """)
        try check(captions as? Bool == true, "pack and apply buttons name the app or file pack they act on, and no caption is cut off")
        let refreshFrame = host.window.frame
        let selections = [host.prefs.selected, host.prefs.fileSelected]
        _ = try await js("""
            (() => {
                const button = el('refreshPacks');
                window.sawInlineRefresh = false;
                const observer = new MutationObserver(() => {
                    if (button.disabled) {
                        window.sawInlineRefresh = true;
                        observer.disconnect();
                    }
                });
                observer.observe(button, {attributes: true, attributeFilter: ['disabled']});
                button.click();
            })()
            """)
        try await until("window.sawInlineRefresh && !working && !el('refreshPacks').disabled && model.status==='Available icon packs refreshed.'")
        try check(acquired() == 1 &&
                  selections == [host.prefs.selected, host.prefs.fileSelected] && host.window.frame == refreshFrame,
                  "inline refresh fetches metadata and preserves pack choices and window position")
        let personalFiles = try await js("""
            !el('filePreview').hidden && el('filePreview').children.length === 1 &&
                el('fileDetail').textContent === '1 file type / Personal pack' &&
                el('applyFiles').textContent === 'Apply file icons…' && el('applyFiles').classList.contains('primary') &&
                !el('restoreFiles').hidden && !el('removeFiles').disabled
            """)
        try check(personalFiles as? Bool == true, "a personal file type pack previews its artwork beside the app pack")
        _ = try await js("el('filePacks').click();true")
        try await until("!el('packOptions').hidden")
        let fileChoices = try await js("""
            (() => {
              const rows = [...el('packOptions').children], ids = rows.map(r => r.dataset.id);
              return rows[0].dataset.id === 'ArtCraft/Default' && rows[0].firstChild.textContent === 'Original file icons' &&
                ids.includes('Craft-Icons-Komplett/Standard') && !ids.includes('Craft-Icons-Zach/Cardboard') &&
                !ids.includes('\(flat)') && el('packOptions').getAttribute('aria-label') === 'File type icon packs';
            })()
            """)
        try check(fileChoices as? Bool == true, "the file type list offers the original file icons and file type packs, without app icon packs")
        _ = try await js("el('packOptions').firstElementChild.click();true")
        try await until("model.filePack.default && !working")
        let originalFiles = try await js("""
            el('filePacks').textContent.startsWith('Original file icons') && el('filePreview').hidden &&
                el('fileDetail').textContent === 'Original file icons from your installed apps.' &&
                el('applyFiles').textContent === 'Restore original file icons…' && !el('applyFiles').classList.contains('primary') &&
                !el('applyFiles').disabled && el('restoreFiles').hidden && el('removeFiles').disabled
            """)
        try check(originalFiles as? Bool == true, "with the original file icons chosen, the one file action is to restore them")
        _ = try await js("el('filePacks').click();true")
        try await until("!el('packOptions').hidden")
        // The preview a row of the open pack list shows: a strip 204 wide, or an app pack's square one 240 wide.
        func hoverStrip(_ pack: String, width: Int = 204) async throws -> String {
            _ = try await js("""
              (()=>{clearPackHover();const row=[...el('packOptions').children].find(r=>r.dataset.id==='\(pack)');
              row.scrollIntoView({block:'nearest'});const r=row.getBoundingClientRect();
              row.dispatchEvent(new MouseEvent('pointerover',{bubbles:true,clientX:r.left+12,clientY:r.top+r.height/2}));return true})()
              """)
            try await until("!el('hoverPreview').hidden && el('hoverPreview').naturalWidth===\(width)")
            return try await js("el('hoverPreview').src") as? String ?? ""
        }
        let both = "Craft-Icons-Mike22/CraftApps AIO November - Dark"
        let fileStrip = try await hoverStrip(both)
        _ = try await js("clearPackHover();true")
        let mouse = """
          (()=>{const row=[...el('packOptions').children].find(r=>r.dataset.id==='Craft-Icons-Komplett/Standard');
          row.scrollIntoView({block:'nearest'});const r=row.getBoundingClientRect();
          row.dispatchEvent(new MouseEvent('pointerover',{bubbles:true,clientX:r.left+12,clientY:r.top+r.height/2}));return true})()
          """
        _ = try await js(mouse)
        try await until("!el('hoverPreview').hidden && el('hoverPreview').naturalWidth===204")
        try check(acquired() == 1, "WebP hover renders without downloading full artwork")
        _ = try await js("hoverRow.click();true")
        try await until("model.filePack.id==='Craft-Icons-Komplett/Standard' && !working")
        let independent = try await js("model.pack.id!==model.filePack.id") as? Bool
        try check(independent == true, "file pack and app pack are independent")
        try await until("[...el('filePreview').querySelectorAll('img')].every(i=>i.complete&&i.naturalWidth>0)")
        let fileTypePack = try await js("""
            (() => {
              const tiles = [...el('filePreview').children], a = el('preview').getBoundingClientRect(), b = el('filePreview').getBoundingClientRect();
              return tiles.length === 14 && tiles.some(t => t.textContent === 'PhotoCraft' && t.title.includes('.psd') && t.title.includes('.psb')) &&
                model.fileCount === 27 && el('fileDetail').textContent === '27 file types / Built-in pack' &&
                b.left >= a.right && Math.abs(a.top - b.top) < 1 && Math.abs(a.width - b.width) <= 1 &&
                el('applyFiles').classList.contains('primary') && !el('restoreFiles').hidden && !el('removeFiles').disabled;
            })()
            """)
        try check(fileTypePack as? Bool == true, "Komplett's document artwork previews as file type icons for the apps it draws")
        _ = try await js("el('packs').click();true")
        try await until("!el('packOptions').hidden")
        let appChoices = try await js("""
            (() => {
              const ids = [...el('packOptions').children].map(r => r.dataset.id);
              return ids[0] === 'ArtCraft/Default' && el('packOptions').firstElementChild.firstChild.textContent === 'ArtCraft default' &&
                ids.includes('Craft-Icons-Zach/Cardboard') && !ids.some(id => id.startsWith('Craft-Icons-Komplett/'));
            })()
            """)
        try check(appChoices as? Bool == true, "the app icon list leaves out packs that only draw file types")
        let appStrip = try await hoverStrip(both, width: 240)
        let strips = try PublishedPacks(resources: install.resources, state: install.state)
        guard let bothPack = try strips.list().first(where: { $0.id == both }),
              let fileArt = try strips.preview(bothPack, files: true), let appArt = try strips.preview(bothPack)
        else { throw Problem("the Mike22 preview strips are missing") }
        func addresses(_ file: URL) -> Set<String> {
            Set([file, file.resolvingSymlinksInPath(), file.standardizedFileURL].map {
                "bettericon-art://image/" + digest(Data(("file:" + $0.path).utf8))
            })
        }
        try check(fileStrip != appStrip && addresses(fileArt).contains(fileStrip) && addresses(appArt).contains(appStrip) &&
                  fileArt.lastPathComponent.hasSuffix("-FileTypes.webp"),
                  "a pack with app icons and file artwork previews each in its own list")
        // In the app list a published pack shows its whole set in a square, as on Windows. The box takes the square's
        // size, stays inside the window and leaves the hovered row in view.
        let squareBox = try await js("""
            (() => {
              const image = el('hoverPreview'), box = image.getBoundingClientRect(), row = hoverRow.getBoundingClientRect();
              return image.naturalHeight === 240 && image.classList.contains('square') &&
                Math.round(box.width) === 250 && Math.round(box.height) === 250 &&
                box.left >= 0 && box.top >= 0 && box.right <= innerWidth && box.bottom <= innerHeight &&
                (box.left >= row.right || box.right <= row.left || box.top >= row.bottom || box.bottom <= row.top);
            })()
            """)
        try check(squareBox as? Bool == true && appArt.deletingLastPathComponent().lastPathComponent == "LargeApps",
                  "an app pack's square preview is shown whole, 240 by 240, inside the window and clear of its row")
        // A strip that follows a square preview gets the strip's box back.
        _ = try await js("packPreview(hoverRow.dataset.id, hoverToken, '\(fileStrip)');true")
        try await until("!el('hoverPreview').hidden && el('hoverPreview').naturalWidth===204")
        let stripBox = try await js("""
            (() => {
              const image = el('hoverPreview'), box = image.getBoundingClientRect();
              return !image.classList.contains('square') && Math.round(box.width) === 214 && Math.round(box.height) === 74 &&
                box.right <= innerWidth && box.bottom <= innerHeight;
            })()
            """)
        try check(stripBox as? Bool == true, "a strip shown after a square preview has the strip's box again")
        _ = try await js("[...el('packOptions').children].find(r=>r.dataset.id==='Craft-Icons-Zach/Cardboard').click();true")
        try await until("model.pack.id==='Craft-Icons-Zach/Cardboard' && !working")
        try await until("model.pack.status==='Downloaded'")
        // Choosing a pack previews it in Manage Icons. The Launcher keeps the last applied pack until Apply.
        let browsing = "model.apps.every(a => !model.preview.some(p => p.image === a.image))"
        // PhotoCraft carries the icon the user gave it in core(). BetterIcon gave way there, so its tile shows that icon.
        let adopted = """
            model.apps.every(a => a.name === 'PhotoCraft' ? !model.preview.some(p => p.image === a.image)
                : a.image === model.preview.find(p => p.craft === a.craft).image)
            """
        let untouched = try await js("model.preview.length === 24 && " + browsing)
        let previewed = try await js("model.preview.length + ' icons of ' + model.pack.id")
        try check(untouched as? Bool == true, "the Launcher does not show a pack that was only selected: \(previewed ?? "?")")
        let leading = try await js("model.preview.slice(0, 3).map(p => p.craft).join()") as? String
        try check(leading == "ArtCraftLauncher,AniCraft,CADCraft", "ArtCraft Launcher leads a pack's icons when the pack draws it")
        let grouped = try await js("""
            (() => {
              const ids = model.packs.map(p => p.id), at = id => ids.indexOf(id);
              const together = prefix => { const places = ids.map((id, i) => id.startsWith(prefix) ? i : -1).filter(i => i >= 0);
                return places.length > 0 && places[places.length - 1] - places[0] === places.length - 1; };
              return ids[0] === 'ArtCraft/Default' && together('Craft-Icons-Zach/') && together('Craft-Icons-Mike22/') &&
                at('Craft-Icons-Mains/Stained Glass') < at('Craft-Icons-Mike22/CraftApps AIO November - Dark') &&
                at('Craft-Icons-Mike22/CraftApps AIO November - Dark') < at('Craft-Icons-Zach/Cardboard') &&
                at('Craft-Icons-Zach/Cardboard') < at('Craft-Icons-Zach/Ink');
            })()
            """)
        try check(grouped as? Bool == true, "packs are listed by author, then by name")
        let iconStore = AppIcons(install.state.appendingPathComponent("App Icons"))
        let listed = try PublishedPacks(resources: install.resources, state: install.state).list()
        guard let cardboard = listed.first(where: { $0.id == "Craft-Icons-Zach/Cardboard" && !$0.icons.isEmpty }) else {
            throw Problem("Cardboard artwork is missing after selection")
        }
        func refreshApps() async throws {
            try await until("!working")
            let before = try await js("(() => { const g = viewGeneration; el('refreshApps').click(); return g; })()") as? Int ?? 0
            try await until("viewGeneration > \(before) && !working")
        }
        for restore in [false, true] {
            // The command line applies with the same store and record as the Apply button.
            let found = install.catalog.discover()
            let plan = iconStore.review(apps: found, pack: cardboard, scope: .shared, restore: restore)
            let result = try iconStore.perform(plan, apps: found, pack: cardboard)
            try check(result.changed.count == 1 && result.errors.isEmpty, "the shared fixture app changes: " + result.errors.joined())
            _ = try updatePreferences(install.state) {
                if restore { $0.defaultPaths.formUnion(result.defaults) } else { $0.defaultPaths.subtract(result.changed) }
                $0.noteApplied(plan, result, pack: cardboard)
            }
            try await refreshApps()
            try await until("!working && " + (restore ? browsing : adopted))
            try check(true, restore
                ? "restoring every default returns the Launcher to the original icons"
                : "the Launcher adopts a pack once it was applied, for every app the pack draws")
        }
        let stored = try saved(Preferences.self, at: install.state.appendingPathComponent("preferences.json"), fallback: Preferences())
        try check(stored.appliedPack == Pack.defaults.id && stored.appliedArt == nil, "the applied pack is remembered across restarts")
        _ = try await js("el('launcherTab').click();true")
        try await until("model.pack.id==='Craft-Icons-Zach/Cardboard' && model.prefs.size===48")
        try check(true, "fresh launch matches the Windows Cardboard preview at 48 pixels")
        if let surface = host.window.contentView {
            let p = NSPoint(x: surface.bounds.width - 18, y: 18)
            try check(surface.hitTest(p) === surface, "rounded corner exposes a diagonal resize handle")
        }
        _ = try await js(
            "el('packs').value='ArtCraft/Default';el('packs').dispatchEvent(new Event('change'));true")
        try await until("model.pack.default && !working")
        try await until("[...el('apps').querySelectorAll('img')].every(i=>i.complete&&i.naturalWidth>0)")
        try check(true, "WebKit loads actual system icon images")
        let feedback = try await js("""
            (() => {
              const tile = el('apps').firstElementChild;
              tile.dispatchEvent(new PointerEvent('pointermove', {bubbles:true}));
              const hover = getComputedStyle(tile.firstChild).filter;
              const clear = getComputedStyle(tile).backgroundColor === 'rgba(0, 0, 0, 0)' &&
                getComputedStyle(tile).outlineStyle === 'none' && selected.apps === '';
              document.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowRight',bubbles:true}));
              const chosen = el('apps').querySelector('[aria-selected=true]');
              return clear && hover !== 'none' && !el('apps').classList.contains('pointer') &&
                getComputedStyle(chosen.firstChild).filter === hover && getComputedStyle(chosen).outlineStyle === 'none';
            })()
            """)
        try check(feedback as? Bool == true, "hover and keyboard selection lighten the same artwork on a clear tile")
        let pressed = try await js("""
            (() => {
              const tile = el('apps').firstElementChild, art = tile.firstChild, look = () => getComputedStyle(art);
              tile.dispatchEvent(new PointerEvent('pointermove', {bubbles:true}));
              const hover = look().filter;
              tile.dispatchEvent(new PointerEvent('pointerdown', {bubbles:true, button:0}));
              const down = look().transform === 'matrix(0.92, 0, 0, 0.92, 0, 0)' && look().filter === 'brightness(0.82)';
              window.dispatchEvent(new PointerEvent('pointerup'));
              const up = look().transform === 'none' && look().filter === hover && hover !== 'none';
              tile.dispatchEvent(new PointerEvent('pointerdown', {bubbles:true, button:2}));
              const other = look().transform === 'none';
              tile.dispatchEvent(new PointerEvent('pointerdown', {bubbles:true, button:0}));
              el('apps').lastElementChild.dispatchEvent(new PointerEvent('pointermove', {bubbles:true}));
              const moved = look().transform === 'none';
              el('apps').dispatchEvent(new PointerEvent('pointerleave'));
              return down && up && other && moved;
            })()
            """)
        try check(pressed as? Bool == true, "a held mouse button draws the Launcher artwork slightly smaller and darker until it is released")
        host.show()
        _ = try await js("el('apps').firstElementChild.click();true")
        for _ in 0..<100 where host.window.isVisible { try await Task.sleep(nanoseconds: 50_000_000) }
        try check(!host.window.isVisible, "one click opens the fixture application through Launch Services")
        host.show()
        try await until("page==='launcher' && !working")
        _ = try await js("document.dispatchEvent(new KeyboardEvent('keydown',{key:'p',bubbles:true}));true")
        try await until(
            "el('apps').children.length===1 && el('apps').firstChild.getAttribute('aria-selected')==='true'")
        _ = try await js(
            "document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}));el('manageTab').click();el('packs').value='Craft-Icons-Zach/Cardboard';el('packs').dispatchEvent(new Event('change'));true"
        )
        try await until(
            "model.pack.id==='Craft-Icons-Zach/Cardboard'&&!working&&el('preview').children.length===24")
        try await until("[...el('preview').querySelectorAll('img')].every(i=>i.complete&&i.naturalWidth>0)")
        try check(true, "pack selection, keyboard search, and full-resolution preview")
        _ = try await js("el('names').click();true")
        try await until("model.prefs.names===false&&document.body.classList.contains('iconOnly')")
        // A new icon size builds the grids again. Every tile keeps the picture it showed until the artwork at the new
        // size is ready: the icons used to vanish for a moment. Each change to a grid is looked at as it happens.
        let tiles = "[...document.querySelectorAll('#apps img, #preview img')]"
        _ = try await js(
            """
            window.blankTiles = 0;
            window.tileWatch = new MutationObserver(() => {
              for (const i of \(tiles)) if (!i.complete || !i.naturalWidth) window.blankTiles++;
            });
            for (const id of ['apps', 'preview']) window.tileWatch.observe(el(id), { childList: true, subtree: true });
            el('names').click();el('exact').focus();el('exact').value='112';el('exact').blur();true
            """)
        try await until("model.prefs.size===112&&model.prefs.names===true")
        try await until(
            "\(tiles).length > 0 && \(tiles).every(i => i.complete && i.naturalWidth > 0 && i.getAttribute('src').endsWith('?size=' + Math.min(4096, Math.round(112 * window.devicePixelRatio))))")
        let blank = try await js("window.tileWatch.disconnect(); window.blankTiles")
        try check(blank as? Int == 0, "a new icon size keeps every tile's picture on screen until its artwork at that size is ready")
        // Control or Command with the wheel changes the icon size anywhere in Manage Icons, as over the Launcher.
        try await until("!working")
        let turned = try await js(
            """
            (() => {
              const turn = (deltaY, ctrlKey) => !el('manage').dispatchEvent(new WheelEvent('wheel', { deltaY, ctrlKey, bubbles: true, cancelable: true }));
              const taken = turn(-120, true), larger = model.prefs.size === 120 && el('exact').value === '120';
              return page === 'manage' && taken && larger && !turn(-120, false) && model.prefs.size === 120;
            })()
            """)
        let sized = "\(tiles).every(i => i.complete && i.naturalWidth > 0 && i.getAttribute('src').endsWith('?size=' + Math.min(4096, Math.round(model.prefs.size * window.devicePixelRatio))))"
        try await until("model.prefs.size===120&&!working&&" + sized)
        try check(turned as? Bool == true, "Control and the wheel enlarge the icons from anywhere in Manage Icons, and the wheel alone leaves the size")
        _ = try await js("el('manage').dispatchEvent(new WheelEvent('wheel', { deltaY: 120, ctrlKey: true, bubbles: true, cancelable: true }));true")
        try await until("model.prefs.size===112&&!working&&" + sized)
        _ = try await js("if(model.prefs.theme==='System')el('appearance').click();true")
        try await until("model.prefs.theme==='Dark'")
        let darkStylesMatch = try await js(footerStyle)
        try check(darkStylesMatch as? Bool == true, "both footer controls follow appearance changes")
        let project = "https://github.com/BinziiBinzet/bettericon-craft-apps"
        let versionLink = try await js("el('version').href === '\(project)' && el('version').textContent === 'Better Icon for ArtCraft version \(host.version)'")
        try check(versionLink as? Bool == true, "the complete version text links to the BetterIcon repository")
        let localPage = web.url
        _ = try await js("""
            (() => {
              const link = el('version'), original = link.href;
              link.href = 'https://example.invalid/'; link.click();
              link.href = original; link.click();
              return true;
            })()
            """)
        for _ in 0..<100 {
            if !openedURLs.isEmpty { break }
            try await Task.sleep(nanoseconds: 20_000_000)
        }
        try check(openedURLs.map(\.absoluteString) == [project] && web.url == localPage,
            "WebKit sends only the project URL to the external opener and keeps the launcher page loaded")
        _ = try await js("el('brand').click();true")
        let allVariants = try await js("""
            el('menu').children.length===21 && !el('menu').hidden &&
                [...el('menu').children].slice(-4).map(b => b.textContent).join('|') ===
                    'Grayscale Dark|Grayscale Light|High contrast Dark|High contrast Light' &&
                [...el('menu').querySelectorAll('img')].length === 21
            """)
        try check(allVariants as? Bool == true, "all 20 icon variants plus match, including Grayscale and High contrast")
        // The app takes its colors from the chosen app icon, and each scheme stays readable.
        let scheme = """
            (() => {
              const css = getComputedStyle(document.documentElement), value = name => css.getPropertyValue('--' + name).trim();
              const rgb = color => color.match(/\\d+/g).slice(0, 3).map(Number);
              const light = hex => [1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16) / 255)
                .map(v => v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4)
                .reduce((sum, v, i) => sum + v * [0.2126, 0.7152, 0.0722][i], 0);
              const ratio = (a, b) => (Math.max(light(a), light(b)) + 0.05) / (Math.min(light(a), light(b)) + 0.05);
              const hex = color => '#' + rgb(color).map(v => v.toString(16).padStart(2, '0')).join('');
              return {
                surface: value('surface'), body: hex(getComputedStyle(document.body).backgroundColor),
                primary: hex(getComputedStyle(el('apply')).backgroundColor), accent: value('accent'),
                text: ratio(value('ink'), value('surface')), muted: ratio(value('muted'), value('surface')),
                action: ratio(value('accent-ink'), value('accent')), tab: ratio(value('muted'), value('inactive')),
                dark: document.documentElement.dataset.dark,
              };
            })()
            """
        func schemeMatches(_ surface: String, dark: Bool) async throws -> Bool {
            guard let seen = try await js(scheme) as? [String: Any], let text = seen["text"] as? Double,
                  let muted = seen["muted"] as? Double, let action = seen["action"] as? Double, let tab = seen["tab"] as? Double
            else { return false }
            let native = host.window.contentView?.layer?.backgroundColor.flatMap { NSColor(cgColor: $0)?.usingColorSpace(.sRGB) }
            let nativeHex = native.map { String(format: "#%02x%02x%02x", Int(round($0.redComponent * 255)), Int(round($0.greenComponent * 255)), Int(round($0.blueComponent * 255))) }
            return seen["surface"] as? String == surface && seen["body"] as? String == surface && nativeHex == surface
                && seen["primary"] as? String == seen["accent"] as? String && seen["dark"] as? String == String(dark)
                && text >= 7 && muted >= 4.5 && action >= 4.5 && tab >= 4.5
        }
        _ = try await js("[...el('menu').children].find(b => b.textContent === 'High contrast Light').click();true")
        try await until("model.prefs.color==='contrast'&&model.prefs.variant==='light'&&model.prefs.theme==='Light'&&model.dark===false")
        let strong = try await schemeMatches("#ffffff", dark: false)
        try check(strong, "High contrast Light draws the app in black on white")
        _ = try await js("el('brand').click();true")
        _ = try await js("el('menu').children[1].click();true")
        try await until("model.prefs.color==='clay'&&model.prefs.variant==='dark'&&model.prefs.theme==='Dark'&&model.dark===true")
        let clay = try await schemeMatches("#4b3832", dark: true)
        try check(clay, "choosing Clay Dark gives the app that icon's dark color scheme with readable text")
        // The loading bars, which the system would draw in its own colors, take the scheme's too, as on Windows: the
        // button gray with an accent chunk a quarter of the bar wide that moves across. With Reduce Motion on, the whole
        // bar takes the accent and fades instead. The chunk is the bar's own background picture, which shows only while
        // the page keeps WebKit's own inner bar transparent; a page loaded from a file can't read its style sheet back,
        // so that rule is looked for in the file. The scroll bars take the scheme's colors where this WebKit can color
        // them.
        let chrome = try await js("""
            (() => {
              const css = getComputedStyle(document.documentElement), value = name => css.getPropertyValue('--' + name).trim();
              const hex = color => '#' + color.match(/\\d+/g).slice(0, 3).map(v => Number(v).toString(16).padStart(2, '0')).join('');
              const stops = image => (image.match(/rgba?\\([^)]*\\)/g) || []).map(hex).join(' ');
              const bars = [el('busy').querySelector('progress'), el('offerBar')].map(bar => getComputedStyle(bar));
              return {
                face: value('control-face'), thumb: value('scroll-thumb'), track: value('scroll-track'), accent: value('accent'),
                bars: bars.map(look => hex(look.backgroundColor) + ' ' + look.animationName).join('|'),
                drawn: bars.map(look => stops(look.backgroundImage) + ' ' + look.backgroundSize + ' ' + look.backgroundRepeat).join('|'),
                still: String(matchMedia('(prefers-reduced-motion: reduce)').matches),
                scroll: CSS.supports('scrollbar-color', 'red blue')
                  ? (css.scrollbarColor.match(/rgba?\\([^)]*\\)/g) || []).map(hex).join(' ') : 'not colored',
              };
            })()
            """) as? [String: String]
        let accent = chrome?["accent"] ?? ""
        let (move, chunk) = chrome?["still"] == "true" ? ("loading-still", "100% 100%") : ("loading", "25% 100%")
        let drawn = "\(accent) \(accent) \(chunk) no-repeat"
        let sheet = try String(contentsOf: install.resources.appendingPathComponent("Web/popup.css"), encoding: .utf8)
        let inner = sheet.range(of: #"progress::-webkit-progress-bar \{\s*background: transparent;\s*\}"#, options: .regularExpression) != nil
        try check(
            chrome?["face"] == "#7f726d" && chrome?["thumb"] == "#7f726d" && chrome?["track"] == "#42312c"
                && chrome?["bars"] == "#7f726d \(move)|#7f726d \(move)" && accent.count == 7 && accent != "#7f726d"
                && chrome?["drawn"] == "\(drawn)|\(drawn)" && inner
                && ["#7f726d #42312c", "not colored"].contains(chrome?["scroll"] ?? ""),
            "the loading bars take Clay Dark's colors too, the button gray with an accent chunk that moves, or fades with Reduce Motion on, and the scroll bars take them where this WebKit can color them")
        _ = try await js("el('new').click();true")
        try await until("el('editor').open&&el('assignments').children.length===128")
        let fileRows = try await js("""
            [...el('assignments').children].some(r => r.firstChild.textContent === '.psb (PhotoCraft)') &&
                [...el('assignments').children].filter(r => r.firstChild.textContent.includes('(')).length === 104
            """)
        try check(fileRows as? Bool == true, "the pack editor lists 24 apps and 104 file formats with their apps")
        _ = try await js("el('editor').close();true")
        try await until("!el('editor').open")
        try check(true, "personal editor lists all canonical ArtCraft apps")
        let snapshot = try await web.takeSnapshot(configuration: nil)
        try Artwork.pngWide(snapshot).write(to: out.appendingPathComponent("manage-icons.png"))
        _ = try await js("el('launcherTab').click();true")
        try await until("page==='launcher'")
        let launcher = try await web.takeSnapshot(configuration: nil)
        try Artwork.pngWide(launcher).write(to: out.appendingPathComponent("launcher.png"))
        _ = try await js("document.dispatchEvent(new KeyboardEvent('keydown',{key:'p',bubbles:true}));true")
        let footerKeys = try await js("""
            (() => {
              const b = el('launcherShortcut'); b.focus();
              return ['Enter', ' '].every(key => b.dispatchEvent(new KeyboardEvent('keydown', {key,bubbles:true,cancelable:true}))) &&
                selected.apps !== '' && prefix === 'p';
            })()
            """)
        try check(footerKeys as? Bool == true, "Return and Space on the focused shortcut keep their native button action")
        let openKey = "el('launcherShortcut').click();true"
        _ = try await js(openKey)
        try await until("el('hotkey').open && page==='launcher'")
        let defaultShown = try await js(
            "el('keyEnabled').checked && el('mod-Control').checked && el('mod-Option').checked && !el('mod-Shift').checked && !el('mod-Command').checked && el('key').value==='A'")
        try check(defaultShown as? Bool == true, "launcher footer opens the existing editor with the saved shortcut")
        _ = try await js("el('key').value='F8';el('hotkey').querySelector('button[value=cancel]').click();true")
        try await until("!el('hotkey').open && page==='launcher' && prefix==='p' && el('launcherShortcut').textContent.endsWith('⌃⌥A')")
        try check(host.prefs.hotkey.text == "⌃⌥A", "cancel preserves the shortcut, tab and current filter")
        _ = try await js(openKey)
        try await until("el('hotkey').open")
        let prefFile = install.state.appendingPathComponent("preferences.json")
        let previousBytes = try Data(contentsOf: prefFile)
        do {
            defer { try? previousBytes.write(to: prefFile, options: .atomic) }
            try Data("incomplete fixture preferences".utf8).write(to: prefFile, options: .atomic)
            _ = try await js("el('key').value='F8';el('saveKey').click();true")
            try await until("el('hotkey').open && el('keyError').textContent.length > 0 && el('launcherShortcut').textContent.endsWith('⌃⌥A')")
            try check(host.prefs.hotkey.text == "⌃⌥A", "a preferences write failure keeps the old shortcut and editor open")
        }
        _ = try await js("el('mod-Control').click();el('mod-Command').click();el('key').value='F8';el('saveKey').click();true")
        try await until("!el('hotkey').open && page==='launcher' && model.prefs.hotkey.key==='F8' && el('launcherShortcut').textContent.endsWith('⌥⌘F8')")
        try check(try Application(install, hidden: true).prefs.hotkey.text == "⌥⌘F8", "custom shortcut survives relaunch")
        _ = try await js(openKey)
        try await until("el('hotkey').open")
        _ = try await js("el('keyEnabled').click();el('saveKey').click();true")
        try await until("!el('hotkey').open && !model.prefs.hotkey.enabled && el('launcherShortcut').textContent.endsWith('Disabled')")
        _ = try await js(openKey)
        try await until("el('hotkey').open && !el('keyEnabled').checked")
        _ = try await js("el('hotkey').close();true")
        try check(true, "the disabled shortcut remains editable from Launcher")
        let reloaded = try Application(install, hidden: true)
        try check(!reloaded.prefs.hotkey.enabled && reloaded.prefs.hotkey.text == "⌥⌘F8", "disabled custom shortcut survives relaunch")
        try check(
            reloaded.prefs.color == "clay" && reloaded.prefs.theme == "Dark" && reloaded.prefs.size == 112,
            "settings survive relaunch")
        // The real app puts icons back after updates by itself, on a fixture of its own.
        try await reapplyUI(resources: install.resources, root: out.appendingPathComponent("reapply-ui"))
    }
    /// BetterIcon puts its icons back after app updates. Each scenario has its own apps, state and releases, and
    /// uses its own artwork, so no network is needed.
    static func reapply(resources: URL, root: URL) throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let teal = try paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1))
        let orange = try paint(root.appendingPathComponent("orange.png"), NSColor(srgbRed: 0.95, green: 0.45, blue: 0.1, alpha: 1))
        let tealHash = digest(try Data(contentsOf: teal))
        let tealPack = Pack(id: "Checks/Teal", name: "Teal", author: "Checks", icons: ["FilmCraft": teal, "PhotoCraft": teal])
        let orangePack = Pack(
            id: "Checks/Orange", name: "Orange", author: "Checks", icons: ["FilmCraft": orange, "PhotoCraft": orange])
        let tealArt = ["FilmCraft": teal.path, "PhotoCraft": teal.path]
        // A release can bring an icon of its own.
        let orangeIcon = try icns(orange)
        let externalFile = resources.appendingPathComponent("Brand/betterIcon_icon_clay_dark.png")
        guard let external = NSImage(contentsOf: externalFile) else { throw Problem("Missing brand artwork") }
        func scenario(_ name: String, _ body: () throws -> Void) throws {
            guard soft else { return try body() }
            do { try body() } catch {
                print("FAIL: the \(name) scenario stopped: " + error.localizedDescription)
                softFailures += 1
            }
        }
        try scenario("icon sizes") {
            // Icons the system draws itself.
            for name in ["Calculator", "TextEdit"] {
                let shape = iconShape(URL(fileURLWithPath: "/System/Applications/\(name).app"))
                try check(systemSized(shape), "\(name)'s own icon has the size BetterIcon gives artwork (\(String(describing: shape)))")
            }
            /// Artwork of a given canvas with one oval or rectangle, and a faint glow around it when asked for.
            func art(_ width: CGFloat, _ height: CGFloat, _ box: NSRect, oval: Bool = false, glow: Bool = false) -> NSImage {
                NSImage(size: NSSize(width: width, height: height), flipped: false) { all in
                    if glow { NSColor(white: 0, alpha: 0.3).setFill(); all.fill() }
                    NSColor.systemTeal.setFill()
                    (oval ? NSBezierPath(ovalIn: box) : NSBezierPath(rect: box)).fill()
                    return true
                }
            }
            func shape(_ image: NSImage, pixels: Int = 1024) throws -> NSRect? {
                try NSImage(data: Artwork.png(image, pixels: pixels, fill: Artwork.appIconFill)).flatMap(Artwork.shape)
            }
            let whole = try shape(art(512, 512, NSRect(x: 0, y: 0, width: 512, height: 512)))
            let glowing = try shape(art(512, 512, NSRect(x: 40, y: 60, width: 420, height: 400), glow: true))
            let aside = try shape(art(512, 512, NSRect(x: 10, y: 120, width: 480, height: 240), oval: true))
            let wide = try shape(art(1000, 500, NSRect(x: 100, y: 0, width: 800, height: 500)))
            let little = try shape(art(1000, 1000, NSRect(x: 110, y: 130, width: 775, height: 700)))
            let small = try shape(art(512, 512, NSRect(x: 0, y: 0, width: 512, height: 512)), pixels: 256)
            try check(
                [whole, glowing, aside, wide, little, small].allSatisfy(systemSized),
                "artwork to the edge, off the middle, wide, small or with a glow takes the system's icon size")
            try check(
                aside.map { abs($0.height / $0.width - 0.5) < 0.01 } == true && wide.map { abs($0.height / $0.width - 0.625) < 0.01 } == true,
                "artwork keeps its proportions at that size")
            let dot = try shape(art(1000, 1000, NSRect(x: 450, y: 450, width: 100, height: 100)))
            let empty = NSImage(size: NSSize(width: 64, height: 64), flipped: false) { _ in true }
            try check(
                dot.map { abs($0.width - 0.125) < 0.004 } == true && Artwork.shape(empty) == nil
                    && (try? Artwork.png(empty, pixels: 64, fill: Artwork.appIconFill)) != nil,
                "artwork that is meant to be small grows by a quarter at most, and artwork with nothing on it still draws")

            let s = try scene(root, "0-sizes")
            let film = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.size.film", icon: icon)
            let photo = try fixtureApp(s.all, "PhotoCraft", id: "local.bettericon.size.photo", icon: icon)
            let original = try systemImage(film), path = try s.path("FilmCraft"), photoPath = try s.path("PhotoCraft")
            // As a version up to 1.36.1 applied it.
            s.store.sizesArtwork = false
            try s.apply(tealPack)
            let before = eventually { iconShape(film).map { $0.width > 0.86 } == true } && record(s.state, path)?["sized"] == nil
            // The user pasted another icon over one of them since.
            guard let other = NSImage(contentsOf: orange), setFinderIcon(other, photo.path) else { throw Problem("could not paste an icon") }
            let pasted = try forkBytes(photo)
            s.store.sizesArtwork = true
            let after = try s.store.reconcile(s.apps(), appliedPack: tealPack.id, defaultPaths: [], appliedArt: nil)
            try check(
                before && after.resized.map(\.url.path) == [path] && after.restored.isEmpty && after.errors.isEmpty
                    && after.yielded == [photoPath] && record(s.state, path)?["sized"] as? Bool == true
                    && eventually { systemSized(iconShape(film)) },
                "an icon an earlier version applied too large goes on again at the system's size (\(String(describing: iconShape(film))))")
            let later = try s.store.reconcile(s.apps(), appliedPack: tealPack.id, defaultPaths: [], appliedArt: nil)
            try check(
                later.resized.isEmpty && later.yielded.isEmpty && later.errors.isEmpty && (try forkBytes(photo)) == pasted,
                "that happens once, and an icon of the user's own stays as it is")
            try s.apply(.defaults, restore: true, only: "FilmCraft")
            try check(clean(film) && eventually { try distance(systemImage(film), original) < 0.01 }, "Restore still brings back the original icon after that")
            try s.apply(orangePack, only: "FilmCraft")
            try check(eventually { systemSized(iconShape(film)) }, "Apply puts artwork on at the system's icon size")
        }
        try scenario("declined icon size") {
            let s = try scene(root, "0-sizes-declined")
            let film = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.size.film2", icon: icon)
            let path = try s.path("FilmCraft")
            s.store.sizesArtwork = false
            try s.apply(tealPack)
            let was = try forkBytes(film)
            s.store.sizesArtwork = true
            s.store.writeIcon = { _, _ in false }
            let refused = try s.store.reconcile(s.apps(), appliedPack: tealPack.id, defaultPaths: [], appliedArt: nil)
            s.store.writeIcon = { setFinderIcon($0, $1) }
            try check(
                refused.resized.isEmpty && refused.errors.isEmpty && refused.failed.isEmpty && refused.declined[path] != nil
                    && (try forkBytes(film)) == was,
                "when macOS refuses the new size the app keeps its icon, and BetterIcon reports the refusal")
        }
        try scenario("update") {
            let s = try scene(root, "1-update")
            let film = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.keep.film1", icon: icon)
            // Version 2 brings an icon of its own, so a backup of the new copy differs from the old one.
            let version2 = try release(s.root, "FilmCraft", id: "local.bettericon.keep.film1", icon: orangeIcon, version: "2")
            let original = try systemImage(version2)
            try s.apply(tealPack)
            let path = try s.path("FilmCraft")
            let applied = record(s.state, path)
            let copy = s.state.appendingPathComponent("artwork/\(tealHash).png")
            try check(
                applied?["path"] as? String == path && applied?["bundleID"] as? String == "local.bettericon.keep.film1"
                    && applied?["version"] as? String == "1" && applied?["art"] as? String == tealHash
                    && (try? Data(contentsOf: copy)) == (try? Data(contentsOf: teal)),
                "an Apply records the app's path, bundle ID and version, and keeps its own copy of the artwork")
            let apps = s.apps()
            try launcherUpdate(film, with: version2)
            guard clean(film) else { throw Problem("the simulated update kept the custom icon") }
            let applyRow = s.store.review(apps: apps, pack: tealPack, scope: nil, restore: false).rows.first
            try check(
                applyRow?.change == true && applyRow?.message.hasPrefix("Change application icon") == true,
                "after a Launcher update the Apply review offers to put the icon back instead of refusing")
            let restoreRow = s.store.review(apps: apps, pack: .defaults, scope: nil, restore: true).rows.first
            try check(
                restoreRow?.alreadyDefault == true && restoreRow?.message.hasPrefix("Already at its original icon") == true,
                "after a Launcher update the Restore review finds the app at its new original")
            let kept = try s.store.reconcile(apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: nil)
            try check(
                kept.restored.map(\.url.path) == [path] && kept.errors.isEmpty && !clean(film)
                    && eventually { try distance(systemImage(film), original) > 0.05 },
                "after a Launcher update BetterIcon puts the app's own artwork back on the new copy")
            let rebased = record(s.state, path)
            let saved = ["original": "plist", "preview": "png"].allSatisfy { key, kind in
                (rebased?[key] as? String).map { fm.fileExists(atPath: s.state.appendingPathComponent("originals/\($0).\(kind)").path) } == true
            }
            // The preview of the new original shows the new copy's own icon, not the one the old copy had.
            let preview = (rebased?["preview"] as? String).flatMap { try? look(s.state.appendingPathComponent("originals/\($0).png")) }
            let newer = preview.map { distance($0, original) < distance($0, (try? look(teal)) ?? []) } == true
            try check(
                rebased?["identity"] as? String == identity(of: apps[0])
                    && rebased?["identity"] as? String != applied?["identity"] as? String
                    && rebased?["version"] as? String == "2" && rebased?["art"] as? String == tealHash && saved
                    && rebased?["preview"] as? String != applied?["preview"] as? String && newer,
                "the record follows the new copy and its version, with a backup of the new copy as its original")
            try s.apply(.defaults, restore: true)
            try check(
                eventually { try distance(systemImage(film), original) < 0.02 }
                    && run("/usr/bin/codesign", ["--verify", "--strict", film.path]) == 0 && record(s.state, path) == nil,
                "Restore after a re-apply gives the original pixels and passes the strict signature check")
        }
        try scenario("manual review") {
            let s = try scene(root, "2-manual")
            let film = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.keep.film2", icon: icon)
            let photo = try fixtureApp(s.user, "PhotoCraft", id: "local.bettericon.keep.photo2", icon: icon)
            let originalPhoto = try systemImage(photo)
            try s.apply(tealPack)
            let filmPath = try s.path("FilmCraft"), photoPath = try s.path("PhotoCraft")
            try launcherUpdate(film, with: release(s.root, "FilmCraft", id: "local.bettericon.keep.film2", icon: icon, version: "2"))
            try launcherUpdate(photo, with: release(s.root, "PhotoCraft", id: "local.bettericon.keep.photo2", icon: icon, version: "2"))
            let restored = try s.apply(.defaults, restore: true, only: "FilmCraft")
            try check(
                restored.defaults == [filmPath] && restored.changed.isEmpty && record(s.state, filmPath) == nil && clean(film),
                "Restore of an updated app forgets the old record and leaves the new copy as it is")
            let applied = try s.apply(tealPack, only: "PhotoCraft")
            try check(
                applied.changed == [photoPath] && !clean(photo)
                    && eventually { try distance(systemImage(photo), originalPhoto) > 0.05 }
                    && record(s.state, photoPath)?["version"] as? String == "2",
                "Apply on an updated app puts the icon on the new copy")
        }
        try scenario("reinstall") {
            let s = try scene(root, "3-reinstall")
            let film = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.keep.film3", icon: icon)
            let photo = try fixtureApp(s.user, "PhotoCraft", id: "local.bettericon.keep.photo3", icon: icon)
            let original = try systemImage(film)
            try s.apply(tealPack)
            let apps = s.apps()
            let filmPath = try s.path("FilmCraft"), photoPath = try s.path("PhotoCraft")
            let before = record(s.state, filmPath)?["identity"] as? String
            try launcherUpdate(film, with: release(s.root, "FilmCraft", id: "local.bettericon.keep.film3", icon: icon, version: "1"))
            try launcherUpdate(photo, with: release(s.root, "PhotoCraft", id: "local.bettericon.keep.photo3", icon: icon, version: "2"))
            guard setFinderIcon(external, photo.path) else {
                throw Problem("could not give the new copy another icon")
            }
            let other = try forkBytes(photo)
            let kept = try s.store.reconcile(apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: tealArt)
            let after = record(s.state, filmPath)?["identity"] as? String
            let now = apps.first(where: { $0.url.path == filmPath }).map(identity(of:))
            try check(
                kept.restored.map(\.url.path) == [filmPath] && kept.errors.isEmpty && after != before && after == now
                    && eventually { try distance(systemImage(film), original) > 0.05 }
                    && (try? forkBytes(photo)) == other && record(s.state, photoPath) != nil,
                "a reinstall of the same version gets its icon back, and a new copy that carries another custom icon is left alone")
        }
        try scenario("removed in Finder") {
            let s = try scene(root, "4-removed")
            let film = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.keep.film4", icon: icon)
            try s.apply(tealPack)
            let apps = s.apps()
            let path = try s.path("FilmCraft")
            guard setFinderIcon(nil, film.path), clean(film) else {
                throw Problem("could not remove the custom icon")
            }
            let restoreRow = s.store.review(apps: apps, pack: .defaults, scope: nil, restore: true).rows.first
            let applyRow = s.store.review(apps: apps, pack: tealPack, scope: nil, restore: false).rows.first
            try check(
                restoreRow?.alreadyDefault == true && restoreRow?.change == false && applyRow?.change == true,
                "after an icon is removed outside BetterIcon, Restore finds the app at its original and Apply offers a new icon")
            let kept = try s.store.reconcile(apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: tealArt)
            try check(
                kept.optedOut == [path] && kept.restored.isEmpty && kept.errors.isEmpty && record(s.state, path) == nil && clean(film),
                "an icon removed outside BetterIcon counts as a restore of that app")
            try launcherUpdate(film, with: release(s.root, "FilmCraft", id: "local.bettericon.keep.film4", icon: icon, version: "2"))
            let later = try s.store.reconcile(apps, appliedPack: tealPack.id, defaultPaths: [path], appliedArt: tealArt)
            try check(
                later.restored.isEmpty && later.errors.isEmpty && clean(film) && record(s.state, path) == nil,
                "an app whose icon was removed outside BetterIcon keeps its original icon after a later update")
        }
        try scenario("mid-update") {
            let s = try scene(root, "5-midway")
            let film = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.keep.film5", icon: icon)
            try s.apply(tealPack)
            // The apps as found before the update, as the running app knows them.
            let apps = s.apps()
            let path = try s.path("FilmCraft")
            var calm = true
            try launcherUpdate(film, with: release(s.root, "FilmCraft", id: "local.bettericon.keep.film5", icon: icon, version: "2")) {
                stage in
                let midway = try s.store.reconcile(apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: nil)
                let quiet = midway.errors.isEmpty && midway.restored.isEmpty && midway.optedOut.isEmpty
                calm = calm && quiet && (stage == "staged" ? !clean(film) : midway.waiting == [path])
            }
            try check(calm, "while an update is staged, moved aside or swapped in, BetterIcon waits without errors")
            let done = try s.store.reconcile(apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: nil)
            try check(
                done.restored.map(\.url.path) == [path] && done.waiting.isEmpty && !clean(film),
                "once the update is in place the app gets its icon back")
        }
        try scenario("both locations") {
            let s = try scene(root, "6-locations")
            let shared = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.keep.film6", icon: icon)
            let personal = try fixtureApp(s.user, "FilmCraft", id: "local.bettericon.keep.film6", icon: icon)
            try s.apply(tealPack, scope: .shared)
            try s.apply(orangePack, scope: .personal)
            let tealLook = try systemImage(shared), orangeLook = try systemImage(personal)
            guard distance(tealLook, orangeLook) > 0.05 else { throw Problem("the two fixture packs look alike") }
            let apps = s.apps()
            let version2 = try release(s.root, "FilmCraft", id: "local.bettericon.keep.film6", icon: icon, version: "2")
            try launcherUpdate(shared, with: version2)
            try launcherUpdate(personal, with: version2)
            // Orange was applied last. The copy in Shared still gets back the teal it carried.
            let kept = try s.store.reconcile(
                apps, appliedPack: orangePack.id, defaultPaths: [], appliedArt: ["FilmCraft": orange.path])
            try check(
                kept.restored.count == 2
                    && eventually {
                        try distance(systemImage(shared), tealLook) < 0.02 && distance(systemImage(personal), orangeLook) < 0.02
                    },
                "copies in both locations each get back the artwork that was applied to them")
        }
        try scenario("restore wins") {
            let s = try scene(root, "7-restore")
            let film = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.keep.film7", icon: icon)
            let photo = try fixtureApp(s.user, "PhotoCraft", id: "local.bettericon.keep.photo7", icon: icon)
            try s.apply(tealPack)
            let apps = s.apps()
            let filmPath = try s.path("FilmCraft"), photoPath = try s.path("PhotoCraft")
            let restored = try s.apply(.defaults, restore: true, only: "FilmCraft")
            try launcherUpdate(film, with: release(s.root, "FilmCraft", id: "local.bettericon.keep.film7", icon: icon, version: "2"))
            try launcherUpdate(photo, with: release(s.root, "PhotoCraft", id: "local.bettericon.keep.photo7", icon: icon, version: "2"))
            let kept = try s.store.reconcile(
                apps, appliedPack: tealPack.id, defaultPaths: Set(restored.defaults), appliedArt: tealArt)
            try check(
                restored.defaults == [filmPath] && clean(film) && record(s.state, filmPath) == nil
                    && kept.restored.map(\.url.path) == [photoPath] && !clean(photo),
                "after a per-app restore an update leaves that app alone while another app gets its icon back")
            try s.apply(.defaults, restore: true)
            try launcherUpdate(photo, with: release(s.root, "PhotoCraft", id: "local.bettericon.keep.photo7", icon: icon, version: "3"))
            let none = try s.store.reconcile(apps, appliedPack: Pack.defaults.id, defaultPaths: [], appliedArt: nil)
            let afterRestore = none.restored.isEmpty && clean(photo) && record(s.state, photoPath) == nil
            try s.apply(tealPack)
            try launcherUpdate(film, with: release(s.root, "FilmCraft", id: "local.bettericon.keep.film7", icon: icon, version: "3"))
            // A record left behind never brings an icon back while the original icons are the applied pack.
            let held = try s.store.reconcile(apps, appliedPack: Pack.defaults.id, defaultPaths: [], appliedArt: tealArt)
            let waited = held.restored.isEmpty && clean(film) && record(s.state, filmPath) != nil
            let resumed = try s.store.reconcile(apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: tealArt)
            try check(
                afterRestore && waited && resumed.restored.map(\.url.path) == [filmPath] && !clean(film),
                "after a full restore nothing is re-applied until a pack is applied again")
        }
        try scenario("operations lock") {
            let s = try scene(root, "8-lock")
            let film = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.keep.film8", icon: icon)
            try s.apply(tealPack)
            let apps = s.apps()
            let path = try s.path("FilmCraft")
            let identity = record(s.state, path)?["identity"] as? String
            try launcherUpdate(film, with: release(s.root, "FilmCraft", id: "local.bettericon.keep.film8", icon: icon, version: "2"))
            let lock = open(s.state.appendingPathComponent("operations.lock").path, O_CREAT | O_RDWR, 0o600)
            guard lock >= 0, flock(lock, LOCK_EX) == 0 else { throw Problem("could not hold the operations lock") }
            var busy = false
            do { _ = try s.store.reconcile(apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: nil) } catch is LockBusy {
                busy = true
            }
            let untouched = clean(film) && record(s.state, path)?["identity"] as? String == identity
            flock(lock, LOCK_UN)
            close(lock)
            try check(busy && untouched, "while another operation holds the lock, a reconcile changes nothing and asks to try again")
            let later = try s.store.reconcile(apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: nil)
            try check(later.restored.map(\.url.path) == [path] && !clean(film), "once the lock is free the update is put back")
        }
        try scenario("older records") {
            let s = try scene(root, "9-older")
            let film = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.keep.film9", icon: icon)
            _ = try fixtureApp(s.user, "PhotoCraft", id: "local.bettericon.keep.photo9", icon: icon)
            // The versions that wrote such records drew artwork to the edge of the icon.
            s.store.sizesArtwork = false
            try s.apply(tealPack)
            s.store.sizesArtwork = true
            let apps = s.apps()
            let filmPath = try s.path("FilmCraft"), photoPath = try s.path("PhotoCraft")
            for app in apps { try strip(s.state, app.url.path) }
            try? fm.removeItem(at: s.state.appendingPathComponent("artwork"))
            let readable = s.store.review(apps: apps, pack: tealPack, scope: nil, restore: false).rows.allSatisfy(\.change)
            // FilmCraft is updated before BetterIcon looks again. PhotoCraft keeps its icon.
            try launcherUpdate(film, with: release(s.root, "FilmCraft", id: "local.bettericon.keep.film9", icon: icon, version: "2"))
            let kept = try s.store.reconcile(apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: tealArt)
            let filled = record(s.state, photoPath)
            try check(
                readable && kept.errors.isEmpty && filled?["path"] as? String == photoPath
                    && filled?["bundleID"] as? String == "local.bettericon.keep.photo9" && filled?["version"] as? String == "1"
                    && filled?["art"] as? String == tealHash
                    && fm.fileExists(atPath: s.state.appendingPathComponent("artwork/\(tealHash).png").path),
                "a record from before this version still reads, and the first look fills in its path, bundle ID, version and artwork")
            try check(
                kept.restored.map(\.url.path) == [filmPath] && !clean(film) && record(s.state, filmPath)?["art"] as? String == tealHash,
                "an app with a record from before this version gets its icon back after an update")
            let next = try s.store.reconcile(apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: tealArt)
            try check(
                next.resized.map(\.url.path) == [photoPath] && next.restored.isEmpty && next.errors.isEmpty
                    && record(s.state, photoPath)?["art"] as? String == tealHash
                    && eventually { systemSized(iconShape(URL(fileURLWithPath: photoPath))) && systemSized(iconShape(film)) },
                "an icon with such a record is put on at the system's icon size at the next look")
        }
        try scenario("refused") {
            let s = try scene(root, "11-refused")
            let film = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.keep.film11", icon: icon)
            try s.apply(tealPack)
            let apps = s.apps()
            let path = try s.path("FilmCraft")
            try launcherUpdate(film, with: release(s.root, "FilmCraft", id: "local.bettericon.keep.film11", icon: icon, version: "2"))
            // macOS refuses the change, as when BetterIcon is not allowed under App Management.
            let write = s.store.writeIcon
            s.store.writeIcon = { _, _ in false }
            let refused = try s.store.reconcile(apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: nil)
            s.store.writeIcon = write
            let again = try s.store.reconcile(
                apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: nil, refused: Set(refused.declined.values))
            try check(
                refused.declined[path] == apps.first.map(identity(of:)) && refused.restored.isEmpty && refused.errors.isEmpty
                    && again.restored.isEmpty && again.declined.isEmpty && again.errors.isEmpty && clean(film),
                "when macOS refuses to put an icon back, that copy is reported and not tried again")
            // A restart forgets the refusal.
            let restarted = try s.store.reconcile(apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: nil)
            try check(
                restarted.restored.map(\.url.path) == [path] && !clean(film),
                "after a restart a copy that macOS refused is tried again and gets its icon back")
        }
        try scenario("watcher") {
            let folder = root.appendingPathComponent("10-watch/Applications")
            try fm.createDirectory(at: folder, withIntermediateDirectories: true)
            let film = try fixtureApp(folder, "FilmCraft", id: "local.bettericon.keep.film10", icon: icon)
            let version2 = try release(
                root.appendingPathComponent("10-watch"), "FilmCraft", id: "local.bettericon.keep.film10", icon: icon, version: "2")
            let lock = NSLock()
            var reports = [String]()
            func seen() -> [String] {
                lock.lock()
                defer { lock.unlock() }
                return reports
            }
            func waitFor(_ seconds: Double, _ condition: () -> Bool) -> Bool {
                let end = Date().addingTimeInterval(seconds)
                while !condition() {
                    if Date() > end { return false }
                    Thread.sleep(forTimeInterval: 0.1)
                }
                return true
            }
            let watcher = AppsWatcher(changed: { paths in
                lock.lock()
                reports += paths
                lock.unlock()
            })
            defer { watcher.stop() }
            watcher.watch([(url: folder, topLevel: false)])
            Thread.sleep(forTimeInterval: 0.8)
            try launcherUpdate(film, with: version2)
            // The watcher names apps the way discovery does.
            let shown = film.standardizedFileURL.path
            let named = waitFor(15) { seen().contains(shown) }
            Thread.sleep(forTimeInterval: 1.5)
            try check(
                named && seen().allSatisfy { $0 == shown },
                "the apps folder watcher reports an app replaced by a directory rename, and no hidden install folders")
            lock.lock()
            reports.removeAll()
            lock.unlock()
            guard setFinderIcon(external, film.path) else {
                throw Problem("could not set a test icon")
            }
            let own = waitFor(3) { !seen().isEmpty }
            guard try run("/usr/bin/touch", [film.path]) == 0 else { throw Problem("could not touch the fixture app") }
            let foreign = waitFor(15) { seen().contains(shown) }
            try check(!own && foreign, "the watcher ignores BetterIcon's own icon writes and still reports other changes")
        }
        try scenario("own icon") {
            let s = try scene(root, "12-own-icon")
            let film = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.keep.film12", icon: icon)
            try s.apply(tealPack)
            let apps = s.apps()
            let path = try s.path("FilmCraft")
            // The user gives FilmCraft an icon of their own, as with a paste in Finder's Get Info.
            guard setFinderIcon(external, film.path) else {
                throw Problem("could not give the app another icon")
            }
            let own = try forkBytes(film)
            let noticed = try s.store.reconcile(apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: tealArt)
            let left = (try? forkBytes(film)) == own
            try launcherUpdate(film, with: release(s.root, "FilmCraft", id: "local.bettericon.keep.film12", icon: icon, version: "2"))
            let later = try s.store.reconcile(apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: tealArt)
            try check(
                noticed.yielded == [path] && noticed.restored.isEmpty && noticed.errors.isEmpty && left
                    && later.restored.isEmpty && later.optedOut == [path] && later.reasons[path] == .ownIcon
                    && later.errors.isEmpty && clean(film) && record(s.state, path) == nil,
                "an icon the user gives an app is left alone, and after the app's next update BetterIcon does not put the pack back")
        }
        try scenario("own icon kept through a Restore") {
            let s = try scene(root, "13-own-restore")
            let film = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.keep.film13", icon: icon)
            _ = try fixtureApp(s.user, "PhotoCraft", id: "local.bettericon.keep.photo13", icon: icon)
            var prefs = Preferences()
            func change(_ pack: Pack, scope: Scope?, restore: Bool) throws {
                let found = s.apps()
                let plan = s.store.review(apps: found, pack: pack, scope: scope, restore: restore)
                let result = try s.store.perform(plan, apps: found, pack: pack)
                if restore { prefs.defaultPaths.formUnion(result.defaults) } else { prefs.defaultPaths.subtract(result.changed) }
                prefs.noteApplied(plan, result, pack: pack)
            }
            try change(tealPack, scope: nil, restore: false)
            guard setFinderIcon(external, film.path) else {
                throw Problem("could not give the app another icon")
            }
            // Restore app defaults everywhere leaves FilmCraft's own icon in place. Then orange goes on the other
            // location only.
            try change(.defaults, scope: nil, restore: true)
            try change(orangePack, scope: .personal, restore: false)
            try launcherUpdate(film, with: release(s.root, "FilmCraft", id: "local.bettericon.keep.film13", icon: icon, version: "2"))
            let kept = try s.store.reconcile(
                s.apps(), appliedPack: prefs.appliedPack, defaultPaths: prefs.defaultPaths, appliedArt: prefs.appliedArt)
            try check(
                prefs.appliedPack == orangePack.id && kept.restored.isEmpty && kept.errors.isEmpty && clean(film),
                "an app left alone by a Restore because it carried the user's own icon does not get the old pack back after its update")
        }
        try scenario("declined restore") {
            let s = try scene(root, "14-declined")
            let film = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.keep.film14", icon: icon)
            let photo = try fixtureApp(s.user, "PhotoCraft", id: "local.bettericon.keep.photo14", icon: icon)
            let grid = try fixtureApp(s.all, "GridCraft", id: "local.bettericon.keep.grid14", icon: icon)
            let pack = Pack(
                id: tealPack.id, name: "Teal", author: "Checks", icons: ["FilmCraft": teal, "PhotoCraft": teal, "GridCraft": teal])
            try s.apply(pack)
            let apps = s.apps()
            let filmPath = try s.path("FilmCraft"), photoPath = try s.path("PhotoCraft"), gridPath = try s.path("GridCraft")
            // macOS declines Restore app defaults, as when BetterIcon is not allowed under App Management.
            var prefs = Preferences()
            prefs.appliedPack = pack.id
            prefs.appliedArt = pack.icons.mapValues(\.path)
            let write = s.store.writeIcon
            s.store.writeIcon = { _, _ in false }
            let plan = s.store.review(apps: apps, pack: .defaults, scope: nil, restore: true)
            let declined = try s.store.perform(plan, apps: apps, pack: .defaults)
            s.store.writeIcon = write
            prefs.noteApplied(plan, declined, pack: .defaults)
            // Writes work again. FilmCraft is updated, and the user removes PhotoCraft's and GridCraft's icons in Finder.
            try launcherUpdate(film, with: release(s.root, "FilmCraft", id: "local.bettericon.keep.film14", icon: icon, version: "2"))
            for app in [photo, grid] {
                guard setFinderIcon(nil, app.path), clean(app) else {
                    throw Problem("could not remove the custom icon")
                }
            }
            // A repeated Restore of GridCraft forgets the record the declined one left behind.
            let again = s.store.review(apps: apps, pack: .defaults, scope: nil, restore: true, only: "GridCraft")
            let repeated = try s.store.perform(again, apps: apps, pack: .defaults)
            prefs.defaultPaths.formUnion(repeated.defaults)
            try check(
                declined.declined.count == 3 && repeated.defaults == [gridPath] && repeated.errors.isEmpty
                    && record(s.state, gridPath) == nil,
                "a repeated Restore of an app at its original icon forgets the record a declined Restore left behind")
            let kept = try s.store.reconcile(apps, appliedPack: prefs.appliedPack, defaultPaths: prefs.defaultPaths, appliedArt: nil)
            prefs.defaultPaths.formUnion(kept.optedOut)
            try launcherUpdate(photo, with: release(s.root, "PhotoCraft", id: "local.bettericon.keep.photo14", icon: icon, version: "2"))
            let later = try s.store.reconcile(apps, appliedPack: prefs.appliedPack, defaultPaths: prefs.defaultPaths, appliedArt: nil)
            try check(
                prefs.appliedPack == pack.id && kept.restored.isEmpty && Set(kept.optedOut) == [filmPath, photoPath]
                    && kept.reasons[filmPath] == .restore && kept.reasons[photoPath] == .restore && later.restored.isEmpty
                    && clean(film) && clean(photo) && record(s.state, filmPath) == nil && record(s.state, photoPath) == nil,
                "a Restore that macOS declined still counts: after the app's update, or after its icon is removed in Finder, the pack is not put back")
        }
        try scenario("cut write") {
            let s = try scene(root, "15-cut")
            let film = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.keep.film15", icon: icon)
            let photo = try fixtureApp(s.user, "PhotoCraft", id: "local.bettericon.keep.photo15", icon: icon)
            try s.apply(tealPack, only: "FilmCraft")
            let apps = s.apps()
            let filmPath = try s.path("FilmCraft"), photoPath = try s.path("PhotoCraft")
            try launcherUpdate(film, with: release(s.root, "FilmCraft", id: "local.bettericon.keep.film15", icon: icon, version: "2"))
            // BetterIcon quits in the middle of putting the icon back: macOS has written the icon file and part of its
            // resource fork, and not yet the folder's custom-icon flag.
            let write = s.store.writeIcon
            s.store.writeIcon = { _, path in
                let file = URL(fileURLWithPath: path).appendingPathComponent("Icon\r")
                guard fm.createFile(atPath: file.path, contents: Data()) else { return false }
                try? putAttribute(resourceFork, Data(repeating: 0, count: 286), file)
                return false
            }
            _ = try s.store.reconcile(apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: tealArt)
            s.store.writeIcon = write
            let cut = fm.fileExists(atPath: film.appendingPathComponent("Icon\r").path) && (try? customFlag(film)) == false
            let applyRow = s.store.review(apps: apps, pack: tealPack, scope: nil, restore: false, only: "FilmCraft").rows.first
            let restoreRow = s.store.review(apps: apps, pack: .defaults, scope: nil, restore: true, only: "FilmCraft").rows.first
            // At the next start BetterIcon finishes it.
            let next = try s.store.reconcile(apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: tealArt)
            try check(
                cut && applyRow?.change == true && restoreRow?.change == true && next.restored.map(\.url.path) == [filmPath]
                    && (try? customFlag(film)) == true && record(s.state, filmPath)?["pending"] == nil,
                "an icon write cut short leaves an app that Apply and Restore can still change, and BetterIcon finishes it at the next look")
            // Cut after macOS wrote the whole icon, before BetterIcon recorded it: the record still names a pending change.
            s.store.writeIcon = { image, path in
                _ = write(image, path)
                return false
            }
            let plan = s.store.review(apps: apps, pack: tealPack, scope: nil, restore: false, only: "PhotoCraft")
            _ = try s.store.perform(plan, apps: apps, pack: tealPack)
            s.store.writeIcon = write
            let written = !clean(photo) && record(s.state, photoPath)?["pending"] != nil
            let settled = try s.store.reconcile(apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: tealArt)
            let recorded = record(s.state, photoPath)?["pending"] == nil
            guard setFinderIcon(nil, photo.path), clean(photo) else {
                throw Problem("could not remove the custom icon")
            }
            let removed = try s.store.reconcile(apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: tealArt)
            try check(
                written && settled.restored.isEmpty && settled.finished.isEmpty && recorded && removed.restored.isEmpty
                    && removed.finished.isEmpty && removed.optedOut == [photoPath] && clean(photo),
                "a change that reached the app before BetterIcon recorded it is settled, so removing that icon in Finder later is honoured")
        }
        try scenario("kept artwork") {
            let s = try scene(root, "16-artwork")
            let shared = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.keep.film16", icon: icon)
            let personal = try fixtureApp(s.user, "FilmCraft", id: "local.bettericon.keep.film16", icon: icon)
            // Orange went on the personal copy, then teal on the shared one, so teal was applied last.
            try s.apply(orangePack, scope: .personal)
            try s.apply(tealPack, scope: .shared)
            let tealLook = try systemImage(shared), orangeLook = try systemImage(personal)
            let apps = s.apps()
            let personalPath = try s.path("FilmCraft", .personal)
            let orangeHash = record(s.state, personalPath)?["art"] as? String ?? ""
            // The personal copy's kept artwork is lost.
            for name in (try? fm.contentsOfDirectory(atPath: s.state.appendingPathComponent("artwork").path)) ?? []
            where name.hasPrefix(orangeHash) {
                try fm.removeItem(at: s.state.appendingPathComponent("artwork/" + name))
            }
            let version2 = try release(s.root, "FilmCraft", id: "local.bettericon.keep.film16", icon: icon, version: "2")
            try launcherUpdate(personal, with: version2)
            let lost = try s.store.reconcile(
                apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: ["FilmCraft": teal.path])
            try check(
                !orangeHash.isEmpty && lost.restored.isEmpty && lost.failed[personalPath] != nil && clean(personal)
                    && record(s.state, personalPath)?["art"] as? String == orangeHash,
                "a copy whose own artwork is gone gets no other pack's artwork in its place")
            // Records from before this version name no artwork. Each copy takes the artwork it carries.
            try s.apply(orangePack, scope: .personal)
            for app in s.apps() { try strip(s.state, app.url.path) }
            try? fm.removeItem(at: s.state.appendingPathComponent("artwork"))
            _ = try s.store.reconcile(s.apps(), appliedPack: tealPack.id, defaultPaths: [], appliedArt: ["FilmCraft": teal.path])
            let personalArt = record(s.state, personalPath)?["art"] as? String
            try launcherUpdate(personal, with: version2)
            let back = try s.store.reconcile(
                s.apps(), appliedPack: tealPack.id, defaultPaths: [], appliedArt: ["FilmCraft": teal.path])
            try check(
                personalArt != nil && personalArt != tealHash && back.restored.map(\.url.path) == [personalPath]
                    && eventually { try distance(systemImage(personal), orangeLook) < 0.02 }
                    && (try distance(systemImage(shared), tealLook)) < 0.02,
                "a record from before this version takes the artwork its copy carries, so a copy that kept another pack gets that pack back")
        }
        try scenario("custom original") {
            let s = try scene(root, "17-custom-original")
            let film = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.keep.film17", icon: icon)
            // The app had an icon of the user's own before BetterIcon changed it.
            guard setFinderIcon(external, film.path) else {
                throw Problem("could not give the app its own icon")
            }
            let own = try forkBytes(film)
            try s.apply(tealPack)
            let apps = s.apps()
            let path = try s.path("FilmCraft")
            guard setFinderIcon(nil, film.path), clean(film) else {
                throw Problem("could not remove the custom icon")
            }
            let row = s.store.review(apps: apps, pack: .defaults, scope: nil, restore: true).rows.first
            let kept = try s.store.reconcile(apps, appliedPack: tealPack.id, defaultPaths: [], appliedArt: tealArt)
            try s.apply(.defaults, restore: true)
            try check(
                row?.change == true && row?.message == "Restore original icon" && kept.optedOut == [path]
                    && (try? forkBytes(film)) == own && record(s.state, path) == nil,
                "after the icon is removed in Finder, the icon an app had before BetterIcon can still be restored byte for byte")
        }
        try scenario("restore one location") {
            let s = try scene(root, "18-one-location")
            let film = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.keep.film18", icon: icon)
            let photo = try fixtureApp(s.user, "PhotoCraft", id: "local.bettericon.keep.photo18", icon: icon)
            let filmPath = try s.path("FilmCraft"), photoPath = try s.path("PhotoCraft")
            var prefs = Preferences()
            func change(_ pack: Pack, scope: Scope?, restore: Bool) throws -> IconResult {
                let found = s.apps()
                let plan = s.store.review(apps: found, pack: pack, scope: scope, restore: restore)
                let result = try s.store.perform(plan, apps: found, pack: pack)
                if restore { prefs.defaultPaths.formUnion(result.defaults) } else { prefs.defaultPaths.subtract(result.changed) }
                prefs.noteApplied(plan, result, pack: pack)
                return result
            }
            _ = try change(tealPack, scope: nil, restore: false)
            // Restore app defaults for the current user only, as the menu's Current user or --scope personal does.
            let restored = try change(.defaults, scope: .personal, restore: true)
            let stillApplied = prefs.appliedPack == tealPack.id && prefs.appliedArt?["FilmCraft"] == teal.path
            try launcherUpdate(film, with: release(s.root, "FilmCraft", id: "local.bettericon.keep.film18", icon: icon, version: "2"))
            let kept = try s.store.reconcile(
                s.apps(), appliedPack: prefs.appliedPack, defaultPaths: prefs.defaultPaths, appliedArt: prefs.appliedArt)
            // Restoring the other location too returns the Launcher to the original icons.
            _ = try change(.defaults, scope: .shared, restore: true)
            try check(
                restored.changed == [photoPath] && stillApplied && kept.restored.map(\.url.path) == [filmPath]
                    && clean(photo) && prefs.appliedPack == Pack.defaults.id && clean(film),
                "a Restore of one location keeps the pack applied for the other, whose apps still get their icons back after updates")
        }
        try scenario("apps folder inside the Desktop") {
            let desk = root.appendingPathComponent("19-desk/Desktop")
            let nested = desk.appendingPathComponent("Apps")
            try fm.createDirectory(at: nested, withIntermediateDirectories: true)
            let top = try fixtureApp(desk, "LightCraft", id: "local.bettericon.keep.light19", icon: icon)
            let inner = try fixtureApp(nested, "FilmCraft", id: "local.bettericon.keep.film19", icon: icon)
            let lock = NSLock()
            var reports = Set<String>()
            let watcher = AppsWatcher(changed: { paths in
                lock.lock()
                reports.formUnion(paths)
                lock.unlock()
            })
            defer { watcher.stop() }
            // Discovery lists the Desktop's top level before an apps folder added inside it.
            watcher.watch([(url: desk, topLevel: true), (url: nested, topLevel: false)])
            Thread.sleep(forTimeInterval: 0.8)
            try launcherUpdate(inner, with: release(root.appendingPathComponent("19-desk"), "FilmCraft", id: "local.bettericon.keep.film19", icon: icon, version: "2"))
            try launcherUpdate(top, with: release(root.appendingPathComponent("19-desk"), "LightCraft", id: "local.bettericon.keep.light19", icon: icon, version: "2"))
            let wanted: Set = [inner.standardizedFileURL.path, top.standardizedFileURL.path]
            let end = Date().addingTimeInterval(15)
            var seen = Set<String>()
            while Date() < end {
                lock.lock()
                seen = reports
                lock.unlock()
                if seen.isSuperset(of: wanted) { break }
                Thread.sleep(forTimeInterval: 0.1)
            }
            try check(seen.isSuperset(of: wanted), "an apps folder inside the Desktop is watched like any other apps folder")
        }
    }
    /// The queue that puts icons back: holding off, pausing for a review, quitting, and retrying apps in the middle of
    /// an update. It calls the app on the main thread, so these checks wait without holding it.
    @MainActor static func keeperChecks(resources: URL, root: URL) async throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let teal = try paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1))
        let s = try scene(root, "keeper")
        let film = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.keep.keeper-film", icon: icon)
        let grid = try fixtureApp(s.all, "GridCraft", id: "local.bettericon.keep.keeper-grid", icon: icon)
        let photo = try fixtureApp(s.user, "PhotoCraft", id: "local.bettericon.keep.keeper-photo", icon: icon)
        let pack = Pack(
            id: "Checks/Teal", name: "Teal", author: "Checks", icons: ["FilmCraft": teal, "GridCraft": teal, "PhotoCraft": teal])
        let art = pack.icons.mapValues(\.path)
        try s.apply(pack)
        let apps = s.apps()
        let filmPath = try s.path("FilmCraft")
        var version = 1
        func update(_ app: URL, _ name: String) throws {
            version += 1
            try launcherUpdate(
                app, with: release(s.root, name, id: "local.bettericon.keep.keeper-" + name.dropLast(5).lowercased(), icon: icon,
                    version: String(version)))
        }
        let context = IconKeeper.Context(apps: apps, appliedPack: pack.id, defaultPaths: [], appliedArt: art)
        let write = s.store.writeIcon

        // While the app holds the keeper off, as it does while an alert or panel is open, nothing is written.
        let keeper = IconKeeper(icons: s.store, catalog: s.catalog)
        var holding = true, asked = 0
        var reports = [Reconciled]()
        keeper.context = {
            asked += 1
            return holding ? nil : context
        }
        keeper.finished = { reports.append($0) }
        try update(film, "FilmCraft")
        keeper.request(nil)
        try await Task.sleep(nanoseconds: 2_500_000_000)
        let held = asked >= 2 && clean(film) && reports.isEmpty
        holding = false
        let resumed = await waitUntil(10) { !clean(film) && reports.contains { $0.restored.map(\.url.path) == [filmPath] } }
        try check(held && resumed, "while the app holds it off, the keeper starts no pass and writes nothing, and it puts the icon back once it may")

        // A review pauses the keeper. The pause waits for a pass under way, and nothing runs until the review ends.
        try update(photo, "PhotoCraft")
        try update(grid, "GridCraft")
        s.store.writeIcon = { image, path in
            Thread.sleep(forTimeInterval: 0.6)
            return write(image, path)
        }
        keeper.request(nil)
        let started = await waitUntil(10) { !clean(photo) || !clean(grid) }
        let partway = clean(photo) || clean(grid)
        // The app pauses the keeper from the thread that computes the review.
        let pausing = Unchecked(keeper)
        let pausedAfterPass: Bool = await withCheckedContinuation { done in
            DispatchQueue.global().async {
                pausing.value.pause()
                done.resume(returning: !clean(photo) && !clean(grid))
            }
        }
        try update(film, "FilmCraft")
        keeper.request([filmPath])
        try await Task.sleep(nanoseconds: 2_000_000_000)
        let quiet = clean(film)
        keeper.resume()
        let afterResume = await waitUntil(10) { !clean(film) }
        s.store.writeIcon = write
        try check(
            started && partway && pausedAfterPass && quiet && afterResume,
            "pausing the keeper waits for the pass under way, starts nothing while paused, and runs what was asked meanwhile on resume")

        // A quit during a pass lets the app being written finish. The other apps wait for the next start.
        let quitter = IconKeeper(icons: s.store, catalog: s.catalog)
        quitter.context = { context }
        try update(photo, "PhotoCraft")
        try update(grid, "GridCraft")
        let entered = DispatchSemaphore(value: 0), proceed = DispatchSemaphore(value: 0)
        let gate = NSLock()
        var first = true
        s.store.writeIcon = { image, path in
            gate.lock()
            let hold = first
            first = false
            gate.unlock()
            if hold {
                entered.signal()
                _ = proceed.wait(timeout: .now() + 20)
            }
            return write(image, path)
        }
        quitter.request(nil)
        let inWrite = await waitUntil(10) { entered.wait(timeout: .now()) == .success }
        let busy = quitter.beginQuitting()
        var idle = false
        quitter.whenIdle { idle = true }
        try await Task.sleep(nanoseconds: 500_000_000)
        let waited = !idle
        proceed.signal()
        let ended = await waitUntil(10) { idle }
        try await Task.sleep(nanoseconds: 1_000_000_000)
        let written = [photo, grid].filter { !clean($0) }.count
        s.store.writeIcon = write
        try check(
            inWrite && busy && waited && ended && written == 1,
            "a quit during a pass lets the app being written finish, and leaves the other apps for the next start")

        // Apps in the middle of an update are looked at again for as long as a hidden install folder beside them can
        // still mean an update under way.
        try check(
            IconKeeper.backoff.reduce(0, +) >= 15 * 60,
            "after its quick retries the keeper keeps looking at an app while a hidden install folder beside it can still mean an update")
        let backoff = IconKeeper.backoff
        IconKeeper.backoff = [0.3, 0.3]
        defer { IconKeeper.backoff = backoff }
        let retrier = IconKeeper(icons: s.store, catalog: s.catalog)
        var looks = 0
        retrier.context = {
            looks += 1
            return context
        }
        // An install that stopped part-way left its hidden folder beside FilmCraft, which is then updated.
        let leftover = s.all.appendingPathComponent(".artcraft-launcher-leftover")
        try fm.createDirectory(at: leftover, withIntermediateDirectories: false)
        try update(film, "FilmCraft")
        retrier.request([filmPath])
        try await Task.sleep(nanoseconds: 2_000_000_000)
        let gaveUp = clean(film) && looks == 3
        // A new event on FilmCraft, such as another install there, starts its retries afresh.
        retrier.request([filmPath], fresh: true)
        let looked = await waitUntil(5) { looks >= 4 }
        try await Task.sleep(nanoseconds: 150_000_000)
        try fm.removeItem(at: leftover)
        let back = await waitUntil(5) { !clean(film) }
        try check(
            gaveUp && looked && back,
            "a new event on an app starts its retries afresh, so an install folder that lingered past them does not leave it without its icon")
    }
    /// The running app puts icons back by itself and says so on the status line, never in an alert.
    @MainActor static func reapplyUI(resources: URL, root: URL) async throws {
        let user = root.appendingPathComponent("Applications"), all = root.appendingPathComponent("Shared")
        for folder in [user, all] { try fm.createDirectory(at: folder, withIntermediateDirectories: true) }
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        let film = try fixtureApp(all, "FilmCraft", id: "local.bettericon.keep.window-film", icon: icon)
        let photo = try fixtureApp(user, "PhotoCraft", id: "local.bettericon.keep.window-photo", icon: icon)
        let grid = try fixtureApp(all, "GridCraft", id: "local.bettericon.keep.window-grid", icon: icon)
        let deck = try fixtureApp(all, "DeckCraft", id: "local.bettericon.keep.window-deck", icon: icon)
        let sound = try fixtureApp(all, "SoundCraft", id: "local.bettericon.keep.window-sound", icon: icon)
        let teal = try paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1))
        let pack = Pack(
            id: "Checks/Teal", name: "Teal", author: "Checks",
            icons: ["FilmCraft": teal, "PhotoCraft": teal, "GridCraft": teal, "DeckCraft": teal, "SoundCraft": teal])
        let install = try Installation(resources: resources, fixture: root)
        let store = AppIcons(install.state.appendingPathComponent("App Icons"))
        let found = install.catalog.discover()
        let plan = store.review(apps: found, pack: pack, scope: nil, restore: false)
        let result = try store.perform(plan, apps: found, pack: pack)
        guard result.changed.count == 5 else { throw Problem("the fixture apps did not take the pack: " + result.errors.joined()) }
        _ = try updatePreferences(install.state) {
            $0.defaultPaths.subtract(result.changed)
            $0.noteApplied(plan, result, pack: pack)
        }
        // The Launcher updates PhotoCraft while BetterIcon is closed.
        try launcherUpdate(photo, with: release(root, "PhotoCraft", id: "local.bettericon.keep.window-photo", icon: icon, version: "2"))
        guard clean(photo) else { throw Problem("the simulated update kept the custom icon") }
        let host = try Application(install, hidden: true, presentWindow: { window in
            window.alphaValue = 0
            window.ignoresMouseEvents = true
            window.orderBack(nil)
        })
        host.applicationDidFinishLaunching(Notification(name: NSApplication.didFinishLaunchingNotification))
        defer { host.window.orderOut(nil) }
        let web = host.web!
        func statusLine() async -> String {
            (try? await web.evaluateJavaScript("el('status').textContent") as? String) ?? ""
        }
        // Apps put back within a short time are named together, as in "Put your icons back on 2 updated apps: …".
        // With `previous`, the line must differ from it: the icon is on the app a moment before the line names it.
        func back(_ app: URL, _ name: String, within seconds: Double, previous: String? = nil) async -> Bool {
            let end = Date().addingTimeInterval(seconds)
            while Date() < end {
                if !clean(app) {
                    let line = await statusLine()
                    if line.hasPrefix("Put your icon") && line.contains(name) && line != previous { return true }
                }
                try? await Task.sleep(nanoseconds: 100_000_000)
            }
            return false
        }
        let started = await back(photo, "PhotoCraft", within: 30)
        try check(started, "an app updated while BetterIcon was closed gets its icon back when BetterIcon starts")
        // While BetterIcon runs, the Launcher updates FilmCraft as another operation holds the lock.
        let lock = open(install.state.appendingPathComponent("App Icons/operations.lock").path, O_CREAT | O_RDWR, 0o600)
        guard lock >= 0, flock(lock, LOCK_EX) == 0 else { throw Problem("could not hold the operations lock") }
        try launcherUpdate(film, with: release(root, "FilmCraft", id: "local.bettericon.keep.window-film", icon: icon, version: "2"))
        try await Task.sleep(nanoseconds: 3_000_000_000)
        let held = clean(film)
        flock(lock, LOCK_UN)
        close(lock)
        let running = await back(film, "FilmCraft", within: 30)
        let together = await statusLine() == "Put your icons back on 2 updated apps: FilmCraft, PhotoCraft."
        try check(
            held && running && together && host.alertsShown == 0 && NSApp.modalWindow == nil,
            "an update while BetterIcon runs is put back once the lock is free and reported on the status line without an alert")
        // macOS refuses the change after the next update of PhotoCraft, as when App Management is not allowed.
        let write = host.icons.writeIcon
        host.icons.writeIcon = { _, _ in false }
        try launcherUpdate(photo, with: release(root, "PhotoCraft", id: "local.bettericon.keep.window-photo", icon: icon, version: "3"))
        var told = false
        for _ in 0..<300 where !told {
            told = await statusLine().contains("Privacy & Security > App Management")
            if !told { try? await Task.sleep(nanoseconds: 100_000_000) }
        }
        // Writes would work again now. A change from another process makes BetterIcon look at PhotoCraft again.
        host.icons.writeIcon = write
        guard try run("/usr/bin/touch", [photo.path]) == 0 else { throw Problem("could not touch the fixture app") }
        try await Task.sleep(nanoseconds: 3_000_000_000)
        try check(
            told && clean(photo) && host.alertsShown == 0 && NSApp.modalWindow == nil,
            "a refusal is explained on the status line with the App Management setting, without an alert, and that copy is not tried again")
        // Discovery names apps by their standardized path, such as /tmp for /private/tmp.
        func shown(_ app: URL) -> String { app.standardizedFileURL.path }
        func tile(_ app: URL) async -> String {
            let image = try? await web.callAsyncJavaScript(
                "return (model.apps.find(a => a.id === id) || {}).image || ''", arguments: ["id": shown(app)],
                contentWorld: .page)
            return image as? String ?? ""
        }
        func says(_ text: String, within seconds: Double = 15) async -> Bool {
            let end = Date().addingTimeInterval(seconds)
            while Date() < end {
                if await statusLine().contains(text) { return true }
                try? await Task.sleep(nanoseconds: 100_000_000)
            }
            return false
        }
        let tealTile = artLink(teal)
        // FilmCraft is updated next and gets its icon back. The status line keeps naming PhotoCraft, which still lacks
        // its icon, and PhotoCraft's tile shows the icon it has.
        let earlier = await statusLine()
        try launcherUpdate(film, with: release(root, "FilmCraft", id: "local.bettericon.keep.window-film", icon: icon, version: "3"))
        let filmBack = await back(film, "FilmCraft", within: 30, previous: earlier)
        let line = await statusLine()
        let photoTile = await tile(photo), filmTile = await tile(film)
        try check(
            filmBack && line.hasPrefix("Put your icon back on FilmCraft after its update.")
                && line.contains("PhotoCraft still has its original icon") && line.contains("Privacy & Security > App Management")
                && !photoTile.isEmpty && photoTile != tealTile && filmTile == tealTile && host.alertsShown == 0,
            "after a refusal the status line keeps naming the app that still lacks its icon while other apps get theirs back, and its tile shows the icon it has")
        // The user gives FilmCraft an icon of their own in Finder, in another process. Its next update leaves it at its
        // original icon.
        let magenta = try paint(root.appendingPathComponent("magenta.png"), NSColor(srgbRed: 0.8, green: 0.1, blue: 0.6, alpha: 1))
        try setIconElsewhere(magenta, film)
        let own = try forkBytes(film)
        let noticed = await says("FilmCraft keeps the icon you gave it")
        let left = (try? forkBytes(film)) == own
        try launcherUpdate(film, with: release(root, "FilmCraft", id: "local.bettericon.keep.window-film", icon: icon, version: "4"))
        let honoured = await says("FilmCraft keeps its original icon after its update")
        try await Task.sleep(nanoseconds: 1_000_000_000)
        let preferences = install.state.appendingPathComponent("preferences.json")
        let afterUpdate = try saved(Preferences.self, at: preferences, fallback: Preferences())
        let filmOwn = await tile(film)
        try check(
            noticed && left && honoured && clean(film) && afterUpdate.defaultPaths.contains(shown(film))
                && filmOwn != tealTile && host.alertsShown == 0,
            "an icon the user gives an app while BetterIcon runs is left alone, also after the app's next update, and the status line says so")
        // The user removes GridCraft's icon in Finder.
        try setIconElsewhere(nil, grid)
        let removedNote = await says("GridCraft keeps its original icon, because its custom icon was removed outside BetterIcon")
        try await Task.sleep(nanoseconds: 500_000_000)
        let afterRemoval = try saved(Preferences.self, at: preferences, fallback: Preferences())
        let gridTile = await tile(grid)
        try check(
            removedNote && afterRemoval.defaultPaths.contains(shown(grid)) && gridTile != tealTile && clean(grid)
                && record(store.root, shown(grid)) == nil && host.alertsShown == 0,
            "an icon removed in Finder while BetterIcon runs counts as a restore of that app, in the preferences, on the status line and in its tile")
        // Quitting while BetterIcon puts icons back waits for the app being written. The others wait for the next start.
        let lock2 = open(install.state.appendingPathComponent("App Icons/operations.lock").path, O_CREAT | O_RDWR, 0o600)
        guard lock2 >= 0, flock(lock2, LOCK_EX) == 0 else { throw Problem("could not hold the operations lock") }
        try launcherUpdate(deck, with: release(root, "DeckCraft", id: "local.bettericon.keep.window-deck", icon: icon, version: "2"))
        try launcherUpdate(sound, with: release(root, "SoundCraft", id: "local.bettericon.keep.window-sound", icon: icon, version: "2"))
        try await Task.sleep(nanoseconds: 3_000_000_000)
        let entered = DispatchSemaphore(value: 0), proceed = DispatchSemaphore(value: 0)
        let gate = NSLock()
        var first = true
        host.icons.writeIcon = { image, path in
            gate.lock()
            let hold = first
            first = false
            gate.unlock()
            if hold {
                entered.signal()
                _ = proceed.wait(timeout: .now() + 20)
            }
            return write(image, path)
        }
        var replied: Bool?
        host.terminateReply = { replied = $0 }
        flock(lock2, LOCK_UN)
        close(lock2)
        let inWrite = await waitUntil(15) { entered.wait(timeout: .now()) == .success }
        let answer = host.applicationShouldTerminate(NSApp)
        try await Task.sleep(nanoseconds: 500_000_000)
        let waited = replied == nil
        proceed.signal()
        let answered = await waitUntil(10) { replied != nil }
        try await Task.sleep(nanoseconds: 500_000_000)
        let finished = [deck, sound].filter { !clean($0) }
        let settled = finished.count == 1 && record(store.root, shown(finished[0])) != nil
            && record(store.root, shown(finished[0]))?["pending"] == nil
            && (try? customFlag(finished[0])) == true
        try check(
            inWrite && answer == .terminateLater && waited && answered && replied == true && settled,
            "quitting while BetterIcon puts icons back waits for the app being written, and leaves the other apps for the next start")
    }
    /// A fixture with the given apps, the teal pack applied to all of them, and the app that runs on it, offscreen.
    @MainActor static func reapplyHost(
        resources: URL, root: URL, shared: [String], personal: [String], tag: String,
        prepare: (Installation) throws -> Void = { _ in }
    ) throws -> (host: Application, apps: [String: URL], teal: URL, install: Installation) {
        let user = root.appendingPathComponent("Applications"), all = root.appendingPathComponent("Shared")
        for folder in [user, all] { try fm.createDirectory(at: folder, withIntermediateDirectories: true) }
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        let teal = try paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1))
        var apps = [String: URL]()
        for (folder, names) in [(all, shared), (user, personal)] {
            for name in names {
                apps[name] = try fixtureApp(folder, name, id: "local.bettericon.keep.\(tag)-" + name.lowercased(), icon: icon)
            }
        }
        let pack = Pack(id: "Checks/Teal", name: "Teal", author: "Checks", icons: apps.mapValues { _ in teal })
        let install = try Installation(resources: resources, fixture: root)
        let store = AppIcons(install.state.appendingPathComponent("App Icons"))
        let found = install.catalog.discover()
        let plan = store.review(apps: found, pack: pack, scope: nil, restore: false)
        let result = try store.perform(plan, apps: found, pack: pack)
        guard result.changed.count == apps.count else {
            throw Problem("the fixture apps did not take the pack: " + result.errors.joined())
        }
        _ = try updatePreferences(install.state) {
            $0.defaultPaths.subtract(result.changed)
            $0.noteApplied(plan, result, pack: pack)
        }
        try prepare(install)
        let host = try Application(install, hidden: true, presentWindow: { window in
            window.alphaValue = 0
            window.ignoresMouseEvents = true
            window.orderBack(nil)
        })
        return (host, apps, teal, install)
    }
    /// A Restore chosen while BetterIcon is putting icons back waits for it, so the reviewed plan still holds.
    @MainActor static func reviewDuringPass(resources: URL, root: URL) async throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        let shared = ["FilmCraft", "GridCraft", "SoundCraft"]
        let fixture = try reapplyHost(resources: resources, root: root, shared: shared, personal: ["PhotoCraft"], tag: "pass")
        let host = fixture.host
        // The Launcher updates the three shared apps while BetterIcon is closed.
        for name in shared {
            try launcherUpdate(
                fixture.apps[name]!,
                with: release(root, name, id: "local.bettericon.keep.pass-" + name.lowercased(), icon: icon, version: "2"))
        }
        // Each icon write takes a moment, so the user's Restore arrives while BetterIcon is putting icons back.
        let write = host.icons.writeIcon
        host.icons.writeIcon = { image, path in
            Thread.sleep(forTimeInterval: 0.7)
            return write(image, path)
        }
        host.applicationDidFinishLaunching(Notification(name: NSApplication.didFinishLaunchingNotification))
        defer { host.window.orderOut(nil) }
        let updated = shared.map { fixture.apps[$0]! }
        let midway = await waitUntil(30) { updated.contains { !clean($0) } }
        let stillWriting = updated.contains(where: clean)
        var offered = [String](), errors = [String]()
        let driver = AlertDriver { alert in
            if alert.text.contains("Restore icons in which location?") { return alert.buttons.first { $0.hasPrefix("Everywhere") } }
            if alert.text.contains("Review original icons") {
                offered = alert.buttons
                return alert.buttons.first
            }
            if alert.buttons == ["OK"] {
                errors.append(alert.text)
                return "OK"
            }
            return nil
        }
        defer { driver.stop() }
        _ = try await host.web.evaluateJavaScript("send('review', {restore: true}); true")
        var line = ""
        let end = Date().addingTimeInterval(40)
        while Date() < end {
            line = (try? await host.web.evaluateJavaScript("el('status').textContent") as? String) ?? ""
            if line.contains("restored") || !errors.isEmpty { break }
            try await Task.sleep(nanoseconds: 100_000_000)
        }
        let records = ((try? fm.contentsOfDirectory(atPath: fixture.install.state.appendingPathComponent("App Icons/records").path)) ?? [])
            .filter { $0.hasSuffix(".json") }
        try check(
            midway && stillWriting && errors.isEmpty && offered.first == "Restore 4 icons" && line == "4 icons restored."
                && fixture.apps.values.allSatisfy(clean) && records.isEmpty,
            "a Restore chosen while BetterIcon puts icons back waits for it, then restores every app without an error")
    }
    /// An app put back while the location alert is open does not drop the review the alert leads to, and icons keep
    /// coming back afterwards.
    @MainActor static func reviewDuringRefresh(resources: URL, root: URL) async throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        let holding = root.appendingPathComponent("Uninstalled")
        var photoHome: URL?
        // GridCraft stays, so there are apps in both locations and the location alert is asked.
        let fixture = try reapplyHost(
            resources: resources, root: root, shared: ["FilmCraft"], personal: ["PhotoCraft", "GridCraft"], tag: "refresh"
        ) { install in
            // PhotoCraft is uninstalled when BetterIcon starts. Its record stays.
            try fm.createDirectory(at: holding, withIntermediateDirectories: true)
            let photo = root.appendingPathComponent("Applications/PhotoCraft.app")
            guard try run("/bin/mv", [photo.path, holding.appendingPathComponent("PhotoCraft.app").path]) == 0 else {
                throw Problem("could not move PhotoCraft aside")
            }
            photoHome = photo
        }
        let host = fixture.host, film = fixture.apps["FilmCraft"]!
        guard let photo = photoHome else { throw Problem("PhotoCraft was not moved aside") }
        host.applicationDidFinishLaunching(Notification(name: NSApplication.didFinishLaunchingNotification))
        defer { host.window.orderOut(nil) }
        var ready = false
        for _ in 0..<300 where !ready {
            ready = (try? await host.web.evaluateJavaScript(
                "typeof model !== 'undefined' && !!model && model.apps.length === 2 && !working") as? Bool) == true
            if !ready { try await Task.sleep(nanoseconds: 100_000_000) }
        }
        // From now on finding the installed apps takes a while, as it can with many apps or a slow disk.
        let discover = host.discoverApps
        host.discoverApps = { folders in
            Thread.sleep(forTimeInterval: 3)
            return discover(folders)
        }
        // The first icon write waits until the location alert is open.
        let entered = DispatchSemaphore(value: 0), proceed = DispatchSemaphore(value: 0)
        let write = host.icons.writeIcon
        let gate = NSLock()
        var first = true
        host.icons.writeIcon = { image, path in
            gate.lock()
            let hold = first
            first = false
            gate.unlock()
            if hold {
                entered.signal()
                _ = proceed.wait(timeout: .now() + 20)
            }
            return write(image, path)
        }
        // ArtCraft Launcher installs PhotoCraft again, and BetterIcon starts putting its icon back.
        try launcherInstall(photo, with: release(root, "PhotoCraft", id: "local.bettericon.keep.refresh-photocraft", icon: icon, version: "2"))
        let writing = await waitUntil(20) { entered.wait(timeout: .now()) == .success }
        var released = false, reviewed = false, backAt: Date?
        var errors = [String]()
        let driver = AlertDriver { alert in
            if alert.text.contains("Restore icons in which location?") {
                if !released {
                    released = true
                    proceed.signal()
                }
                // The user answers just after PhotoCraft has its icon back.
                if backAt == nil && !clean(photo) { backAt = Date() }
                guard let at = backAt, Date().timeIntervalSince(at) > 0.5 else { return nil }
                return alert.buttons.first { $0.hasPrefix("All users") }
            }
            if alert.text.contains("Review original icons") {
                reviewed = true
                return "Cancel"
            }
            if alert.buttons == ["OK"] {
                errors.append(alert.text)
                return "OK"
            }
            return nil
        }
        defer { driver.stop() }
        _ = try await host.web.evaluateJavaScript("send('review', {restore: true}); true")
        _ = await waitUntil(25) { reviewed }
        // Icons keep coming back afterwards.
        try launcherUpdate(film, with: release(root, "FilmCraft", id: "local.bettericon.keep.refresh-filmcraft", icon: icon, version: "2"))
        let filmBack = await waitUntil(25) { !clean(film) }
        try check(
            writing && released && reviewed && errors.isEmpty && filmBack && !clean(photo),
            "a review opened while BetterIcon puts an icon back is not lost, and icons keep coming back afterwards")
    }
    /// The offer's downloads end while an Apply's location alert is open. Work on the main queue goes on under that alert,
    /// as it does under the panel that chooses files for Apply file icons, so the removal of the packs' earlier downloads
    /// could run there. It waits until the Apply is over: here its review, which follows the alert, is closed again.
    /// (Under the review itself nothing on the main queue runs, because that alert is opened from the main queue.)
    @MainActor static func removalWaitsForReview(resources: URL, root: URL) async throws {
        let user = root.appendingPathComponent("Applications"), all = root.appendingPathComponent("Shared")
        // An app in each location, so the location alert is asked.
        for (folder, name) in [(user, "PhotoCraft"), (all, "FilmCraft")] {
            try fm.createDirectory(at: folder, withIntermediateDirectories: true)
            _ = try fixtureApp(
                folder, name, id: "local.bettericon.removal." + name.lowercased(), icon: resources.appendingPathComponent("BetterIcon.icns"))
        }
        // No saved preferences: a new installation, which offers the downloads.
        let install = try Installation(resources: resources, fixture: root)
        let everyPack = try PublishedPacks(resources: resources, state: root.appendingPathComponent("seed-cache")).list()
        // The offer has every pack but the expanded ones.
        let seed = everyPack.filter { !$0.expanded }
        let lock = NSLock()
        var requested = [String](), pruned = [(id: String, at: Date)]()
        var first = true
        // The first download waits until the Apply's alert is open. The others follow at once.
        let entered = DispatchSemaphore(value: 0), proceed = DispatchSemaphore(value: 0)
        let acquire: (String) throws -> [Pack] = { id in
            lock.lock()
            let hold = first
            first = false
            requested.append(id)
            let done = Set(requested)
            lock.unlock()
            if hold {
                entered.signal()
                _ = proceed.wait(timeout: .now() + 60)
            }
            return everyPack.map { pack in
                var copy = pack
                if done.contains(pack.id) { copy.status = "Downloaded" }
                return copy
            }
        }
        let prune: (String?) throws -> Void = { id in
            guard let id else { return }
            lock.lock()
            pruned.append((id, Date()))
            lock.unlock()
        }
        func asked() -> Int {
            lock.lock()
            defer { lock.unlock() }
            return requested.count
        }
        func removed() -> [(id: String, at: Date)] {
            lock.lock()
            defer { lock.unlock() }
            return pruned
        }
        let host = try startHost(install, acquire: acquire, prune: prune)
        defer { host.window.orderOut(nil) }
        let offered = await jsUntil(host, "typeof model !== 'undefined' && !!model && model.apps.length === 2 && !el('offer').hidden && !working")
        _ = await js(host, "el('offerDownload').click(); true")
        let downloading = await waitUntil(20) { entered.wait(timeout: .now()) == .success }
        // The location alert stays open until this check has looked. The review is closed as soon as it opens: this
        // check cannot go on under it.
        var answer = false, location = false
        var closed: Date?
        let driver = AlertDriver { alert in
            if alert.text.contains("in which location?") {
                location = true
                return answer ? alert.buttons.first(where: { $0.hasPrefix("All users") }) : nil
            }
            if alert.text.contains("Review ") {
                closed = Date()
                return alert.buttons.first(where: { ["Cancel", "Done"].contains($0) })
            }
            return alert.buttons == ["OK"] ? "OK" : nil
        }
        defer { driver.stop() }
        _ = try await host.web.evaluateJavaScript("send('review', {restore: false}); true")
        let asking = await waitUntil(20) { location }
        proceed.signal()
        let landed = await waitUntil(60) { asked() == seed.count }
        // Longer than the two seconds after which the app tries a removal again.
        try await Task.sleep(nanoseconds: 2_600_000_000)
        let kept = removed().isEmpty
        answer = true
        let reviewed = await waitUntil(40) { closed != nil }
        let gone = await waitUntil(20) { removed().count >= seed.count }
        try await Task.sleep(nanoseconds: 2_600_000_000)
        let after = closed.map { end in removed().allSatisfy { $0.at >= end } } ?? false
        if !(offered && downloading && asking && landed && kept && reviewed && gone && after) {
            print("  removal during an Apply: offered \(offered), downloading \(downloading), location alert \(asking), "
                + "landed \(landed) (\(asked()) of \(seed.count)), kept under the alert \(kept), review closed \(reviewed), "
                + "removed \(removed().count), all after the review \(after)")
        }
        try check(
            offered && downloading && asking && landed && kept && reviewed && gone && after
                && removed().count == seed.count && Set(removed().map(\.id)) == Set(seed.map(\.id)),
            "while an Apply's location alert is open, the earlier downloads of packs whose download has just ended stay, and they are removed, once each, when the Apply's review is closed")
    }
    /// Right-click > Restore on an app that already shows its original icon, here because macOS refused to put its
    /// icon back after an update: the review offers to keep that icon, and the status line says the app is at it.
    @MainActor static func restoreLabel(resources: URL, root: URL) async throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        let fixture = try reapplyHost(resources: resources, root: root, shared: [], personal: ["PhotoCraft"], tag: "label")
        let host = fixture.host, photo = fixture.apps["PhotoCraft"]!
        host.icons.writeIcon = { _, _ in false }
        try launcherUpdate(photo, with: release(root, "PhotoCraft", id: "local.bettericon.keep.label-photocraft", icon: icon, version: "2"))
        host.applicationDidFinishLaunching(Notification(name: NSApplication.didFinishLaunchingNotification))
        defer { host.window.orderOut(nil) }
        func statusLine() async -> String {
            (try? await host.web.evaluateJavaScript("el('status').textContent") as? String) ?? ""
        }
        func says(_ text: String, within seconds: Double) async -> Bool {
            let end = Date().addingTimeInterval(seconds)
            while Date() < end {
                if await statusLine().contains(text) { return true }
                try? await Task.sleep(nanoseconds: 100_000_000)
            }
            return false
        }
        let refused = await says("PhotoCraft still has its original icon", within: 30)
        var offered = [String]()
        let driver = AlertDriver { alert in
            if alert.text.contains("Restore icons in which location?") { return alert.buttons.first { $0.hasPrefix("Current user") } }
            if alert.text.contains("Review original icons") {
                offered = alert.buttons
                return alert.buttons.first
            }
            return alert.buttons == ["OK"] ? "OK" : nil
        }
        defer { driver.stop() }
        _ = try await host.web.evaluateJavaScript("send('review', {restore: true, only: 'PhotoCraft'}); true")
        let kept = await says("PhotoCraft is at its original icon.", within: 30)
        let line = await statusLine()
        let store = fixture.install.state.appendingPathComponent("App Icons")
        try check(
            refused && kept && offered.first == "Keep original icon" && record(store, photo.standardizedFileURL.path) == nil
                && !line.contains("PhotoCraft still has") && clean(photo),
            "restoring an app that already shows its original icon offers to keep it and says so, instead of 0 icons restored")
    }
    /// An apps folder that appears after BetterIcon started, such as a first personal Applications folder, is watched
    /// from the next sweep on.
    @MainActor static func lateFolder(resources: URL, root: URL) async throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        let late = root.appendingPathComponent("Later apps")
        let fixture = try reapplyHost(resources: resources, root: root, shared: ["FilmCraft"], personal: [], tag: "late") { install in
            _ = try updatePreferences(install.state) { $0.folders = [late] }
        }
        let host = fixture.host
        let sweep = Application.sweepInterval
        Application.sweepInterval = 1.5
        host.applicationDidFinishLaunching(Notification(name: NSApplication.didFinishLaunchingNotification))
        Application.sweepInterval = sweep
        defer { host.window.orderOut(nil) }
        var ready = false
        for _ in 0..<300 where !ready {
            ready = (try? await host.web.evaluateJavaScript(
                "typeof model !== 'undefined' && !!model && model.apps.length === 1 && !working") as? Bool) == true
            if !ready { try await Task.sleep(nanoseconds: 100_000_000) }
        }
        // The folder appears with an app in it, which gets the pack.
        try fm.createDirectory(at: late, withIntermediateDirectories: true)
        let grid = try fixtureApp(late, "GridCraft", id: "local.bettericon.keep.late-gridcraft", icon: icon)
        let pack = Pack(id: "Checks/Teal", name: "Teal", author: "Checks", icons: ["GridCraft": fixture.teal])
        let found = fixture.install.catalog.discover(extraFolders: [late])
        let plan = host.icons.review(apps: found, pack: pack, scope: nil, restore: false, only: "GridCraft")
        guard try host.icons.perform(plan, apps: found, pack: pack).changed.count == 1 else {
            throw Problem("the app in the new folder did not take the pack")
        }
        try await Task.sleep(nanoseconds: 3_500_000_000)
        try launcherUpdate(grid, with: release(root, "GridCraft", id: "local.bettericon.keep.late-gridcraft", icon: icon, version: "2"))
        let back = await waitUntil(10) { !clean(grid) }
        try check(back, "an apps folder created after BetterIcon started is watched from the next sweep on")
    }
    @MainActor static func tabWindows(resources: URL, root: URL) async throws {
        let compact = NSSize(width: 301, height: 261), manage = NSSize(width: 836, height: 606)
        let wide = NSSize(width: 1024, height: 540), legacy = NSSize(width: 870, height: 809)
        for screen in [NSRect(x: -1440, y: -200, width: 1440, height: 850),
                       NSRect(x: 40, y: 60, width: 640, height: 440), NSRect(x: -1, y: -1, width: 1, height: 1)] {
            for edge in [screen.origin, NSPoint(x: screen.maxX, y: screen.maxY)] {
                let a = PopupWindow.placed(size: compact, reserving: manage, around: edge, in: screen, belowMenu: false)
                let divider = PopupWindow.divider(of: a)
                let b = PopupWindow.anchored(size: manage, reserving: compact, at: divider, in: screen)
                try check(screen.contains(a) && screen.contains(b) && PopupWindow.divider(of: b) == divider,
                    "both tabs fit around the same divider on screen \(screen) near \(edge)")
            }
        }
        for name in ["Applications", "Shared"] {
            try fm.createDirectory(at: root.appendingPathComponent(name), withIntermediateDirectories: true)
        }
        let install = try Installation(resources: resources, fixture: root)
        let file = install.state.appendingPathComponent("preferences.json")
        var old = Preferences()
        old.width = Int(legacy.width); old.height = Int(legacy.height); old.color = "copper"
        try save(old, at: file)
        for pass in 0..<2 {
            // Exercise both opening routes without activating a window on the user's desktop.
            let host = try Application(install, hidden: true, presentWindow: { window in
                window.alphaValue = 0; window.ignoresMouseEvents = true; window.orderBack(nil)
            })
            host.applicationDidFinishLaunching(Notification(name: NSApplication.didFinishLaunchingNotification))
            let web = host.web!, window = host.window!
            defer { window.orderOut(nil) }
            func waitFor(_ condition: String) async throws {
                for _ in 0..<150 {
                    if (try? await web.evaluateJavaScript(condition) as? Bool) == true { return }
                    try await Task.sleep(nanoseconds: 50_000_000)
                }
                throw Problem("Tab window timed out: \(condition). AppKit frame \(window.frame)")
            }
            func ready(_ tab: PopupTab, _ size: NSSize) async throws {
                try await waitFor("page === '\(tab.rawValue)' && innerWidth === \(Int(size.width)) && innerHeight === \(Int(size.height)) && el('manageTab').getBoundingClientRect().left === Math.floor(innerWidth / 2)")
                try check(window.frame.size == size && window.minSize == tab.minimum, "\(tab.rawValue) restores its size and minimum on pass \(pass)")
            }
            func clickTab(_ tab: PopupTab, _ size: NSSize) async throws {
                _ = try await web.evaluateJavaScript("el('\(tab.rawValue)Tab').click()")
                try await ready(tab, size)
            }
            func clickMenuBar() throws {
                try check(NSApp.sendAction(NSSelectorFromString("statusClick"), to: host, from: nil),
                    "AppKit delivers the menu bar button action")
            }
            func resize(_ size: NSSize) async throws {
                let grip = try await web.evaluateJavaScript(
                    "(()=>{const r=el('resizeGrip').getBoundingClientRect();return [r.x+r.width/2,r.y+r.height/2]})()")
                guard let xy = grip as? [Double], xy.count == 2 else { throw Problem("Missing window resize grip") }
                let local = NSPoint(x: xy[0], y: web.isFlipped ? xy[1] : web.bounds.height - xy[1])
                let start = window.convertPoint(toScreen: web.convert(local, to: nil))
                let delta = NSPoint(x: size.width - window.frame.width, y: window.frame.height - size.height)
                let events: [(NSEvent.EventType, CGFloat)] = [
                    (.leftMouseDown, 0), (.leftMouseDragged, 0.5), (.leftMouseDragged, 1), (.leftMouseUp, 1),
                ]
                for (type, fraction) in events {
                    let point = NSPoint(x: start.x + fraction * delta.x, y: start.y + fraction * delta.y)
                    guard let event = NSEvent.mouseEvent(with: type, location: window.convertPoint(fromScreen: point),
                        modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: window.windowNumber,
                        context: nil, eventNumber: 1, clickCount: 1, pressure: type == .leftMouseUp ? 0 : 1)
                    else { throw Problem("Could not create the resize event") }
                    window.sendEvent(event)
                }
                try check(window.frame.size == size, "dragging the rendered grip resized the window to \(size)")
            }
            func dividerOnScreen() async throws -> NSPoint {
                guard let point = try await web.evaluateJavaScript(
                    "[el('manageTab').getBoundingClientRect().left, el('manageTab').getBoundingClientRect().top]") as? [Double], point.count == 2
                else { throw Problem("Could not read WebKit's tab divider.") }
                let local = NSPoint(x: point[0], y: web.isFlipped ? point[1] : web.bounds.height - point[1])
                return window.convertPoint(toScreen: web.convert(local, to: nil))
            }
            try await waitFor("!!model && !working")
            try clickMenuBar()
            try await ready(pass == 0 ? .launcher : .manage, pass == 0 ? legacy : manage)
            if pass == 0 {
                try await resize(compact)
                try await ready(.launcher, compact)
                let fits = try await web.evaluateJavaScript("""
                    (() => {
                      const link=el('launcherShortcut').getBoundingClientRect(), grid=el('apps').getBoundingClientRect();
                      return link.left >= 0 && link.right <= innerWidth && link.bottom <= innerHeight && grid.bottom <= link.top;
                    })()
                    """)
                try check(fits as? Bool == true, "the compact Launcher fits its shortcut and grid")
                _ = try await web.evaluateJavaScript("el('launcherShortcut').click()")
                try await waitFor("el('hotkey').open && el('hotkey').getBoundingClientRect().right <= innerWidth")
                _ = try await web.evaluateJavaScript("el('hotkey').close()")
                let join = try await dividerOnScreen()
                try await clickTab(.manage, legacy)
                let expanded = try await dividerOnScreen()
                try check(join == expanded, "switching from odd to even width preserves the rendered divider at \(join), observed \(expanded)")
                try await resize(manage)
            }
            try await ready(.manage, manage)
            let join = try await dividerOnScreen()
            for tab in [PopupTab.launcher, .manage, .launcher, .manage] {
                try await clickTab(tab, tab == .launcher ? compact : manage)
                let rendered = try await dividerOnScreen()
                try check(rendered == join, "tab click keeps the WebKit divider at \(join) in AppKit screen coordinates")
            }
            _ = try await web.evaluateJavaScript("document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}))")
            try await ready(.launcher, compact)
            let escaped = try await dividerOnScreen()
            try check(escaped == join, "Escape switches back around the same divider")
            try clickMenuBar()
            try check(!window.isVisible, "a second menu bar click hides BetterIcon")
            try clickMenuBar()
            try await ready(.manage, manage)
            let menuTop = window.frame.maxY
            try check(window.screen.map { abs($0.visibleFrame.maxY - menuTop) <= 2 } == true,
                "the larger Manage Icons window opens at the menu bar")
            host.show(atCursor: true)
            try await ready(.launcher, compact)
            if pass == 0 {
                try await resize(wide)
                window.orderOut(nil); try clickMenuBar()
                try await ready(.launcher, wide)
                try await resize(compact)
            }
            let stored = try saved(Preferences.self, at: file, fallback: Preferences())
            try check(stored.launcherWindowSize == compact && stored.manageWindowSize == manage && stored.color == "copper",
                "resizing or opening one tab preserves the other tab and unrelated preferences")
        }
    }
    @MainActor static func runQuitMenuApp(resources: URL, fixture: URL) throws {
        let app = NSApplication.shared
        let host = try Application(Installation(resources: resources, fixture: fixture), hidden: true)
        app.delegate = host
        var key: GlobalKey?
        if ProcessInfo.processInfo.environment["BETTERICON_TEST_HOTKEY"] == "1" {
            key = GlobalKey {}
            _ = try key?.use(KeyChoice())
        }
        Task { @MainActor in
            do {
                let ready = "typeof model !== 'undefined' && !!model && !working"
                for _ in 0..<150 {
                    if let web = host.web, let loaded = try? await web.evaluateJavaScript(ready) as? Bool, loaded {
                        host.statusMenu { menu, _ in
                            let index = menu.indexOfItem(withTitle: "Exit BetterIcon")
                            guard index >= 0, menu.item(at: index)?.isEnabled == true else { return }
                            // Record AppKit's termination notification only after selecting the real command.
                            _ = NotificationCenter.default.addObserver(
                                forName: NSApplication.willTerminateNotification, object: app, queue: nil
                            ) { _ in
                                try? Data().write(to: fixture.appendingPathComponent("quit-complete"))
                            }
                            menu.performActionForItem(at: index)
                        }
                        try await Task.sleep(nanoseconds: 1_000_000_000)
                        throw Problem("The Exit BetterIcon menu command returned without terminating the app.")
                    }
                    try await Task.sleep(nanoseconds: 100_000_000)
                }
                throw Problem("The quit test app did not finish loading.")
            } catch {
                FileHandle.standardError.write(Data((error.localizedDescription + "\n").utf8))
                exit(1)
            }
        }
        withExtendedLifetime((host, key)) { app.run() }
    }
    @MainActor static func checkQuitMenu(resources: URL, fixture: URL) async throws {
        let child = Process()
        child.executableURL = URL(fileURLWithPath: CommandLine.arguments[0])
        child.arguments = ["--quit-menu", resources.path, fixture.path]
        try child.run()
        for _ in 0..<250 {
            if !child.isRunning { break }
            try await Task.sleep(nanoseconds: 100_000_000)
        }
        if child.isRunning { child.terminate(); throw Problem("Timed out waiting for the quit test app.") }
        try check(child.terminationReason == .exit && child.terminationStatus == 0 &&
            fm.fileExists(atPath: fixture.appendingPathComponent("quit-complete").path),
            "Exit BetterIcon terminates the menu bar process during menu tracking")
        if ProcessInfo.processInfo.environment["BETTERICON_TEST_HOTKEY"] == "1" {
            let next = GlobalKey {}
            _ = try next.use(KeyChoice())
            try check(next.isRegistered, "a new process can register the launcher's shortcut after Exit BetterIcon")
        }
    }
    // MARK: Open at login, new apps, each copy's artwork in the Launcher, and the downloads a new installation offers

    /// A fixture with empty Applications and Shared folders and no saved preferences: a new installation.
    static func emptyFixture(_ resources: URL, _ root: URL, _ name: String) throws -> Installation {
        let folder = root.appendingPathComponent(name)
        for sub in ["Applications", "Shared"] {
            try fm.createDirectory(at: folder.appendingPathComponent(sub), withIntermediateDirectories: true)
        }
        return try Installation(resources: resources, fixture: folder)
    }
    /// Start the app on a fixture, offscreen. `login` nil stands for a Mac without the Open at Login option. `presented`
    /// counts the times the app shows its window.
    @MainActor static func startHost(
        _ install: Installation, hidden: Bool = true, login: LoginItem? = nil,
        acquire: ((String) throws -> [Pack])? = nil, event: @escaping () -> NSAppleEventDescriptor? = { nil },
        presented: @escaping () -> Void = {}, prune: ((String?) throws -> Void)? = nil
    ) throws -> Application {
        let host = try Application(install, hidden: hidden, presentWindow: { window in
            presented()
            window.alphaValue = 0
            window.ignoresMouseEvents = true
            window.orderBack(nil)
        }, loginItem: .some(login), acquirePack: acquire, currentEvent: event, prunePack: prune)
        host.applicationDidFinishLaunching(Notification(name: NSApplication.didFinishLaunchingNotification))
        return host
    }
    /// Take the menu bar icons of apps a group of checks is done with out of the menu bar, and hide their windows. Every
    /// app started in this process adds an icon, and a full menu bar hides the icon a later check opens the window under.
    /// The hosts already taken out of the menu bar.
    static var retired = Set<ObjectIdentifier>()
    @MainActor static func retire(_ hosts: [Application]) {
        for host in hosts where retired.insert(ObjectIdentifier(host)).inserted {
            if let item = host.menuBarItem { NSStatusBar.system.removeStatusItem(item) }
            host.window?.orderOut(nil)
        }
    }
    @MainActor static func js(_ host: Application, _ source: String) async -> Any? {
        try? await host.web.evaluateJavaScript(source)
    }
    @MainActor static func jsUntil(_ host: Application, _ condition: String, _ seconds: Double = 30) async -> Bool {
        let end = Date().addingTimeInterval(seconds)
        while Date() < end {
            if await js(host, condition) as? Bool == true { return true }
            try? await Task.sleep(nanoseconds: 100_000_000)
        }
        return false
    }
    /// The interface has its model and no work is under way.
    @MainActor static func settled(_ host: Application) async -> Bool {
        await jsUntil(host, "typeof model !== 'undefined' && !!model && !working")
    }
    @MainActor static func statusText(_ host: Application) async -> String {
        await js(host, "el('status').textContent") as? String ?? ""
    }
    @MainActor static func statusUntil(_ host: Application, _ text: String, _ seconds: Double = 30) async -> Bool {
        let end = Date().addingTimeInterval(seconds)
        while Date() < end {
            if await statusText(host).contains(text) { return true }
            try? await Task.sleep(nanoseconds: 100_000_000)
        }
        return false
    }
    static func storedPrefs(_ install: Installation) -> Preferences? {
        try? saved(Preferences.self, at: install.state.appendingPathComponent("preferences.json"), fallback: Preferences())
    }
    /// The saved choice about opening at login.
    static func loginChoice(_ install: Installation) -> Bool? { Choices.load(install.state)?.openAtLogin }
    /// Choose an item of the menu bar icon's menu, as it is built now. False when the menu has no such item to choose.
    @MainActor static func chooseMenu(_ host: Application, _ title: String) -> Bool {
        var chosen = false
        host.statusMenu { menu, _ in
            let index = menu.indexOfItem(withTitle: title)
            guard index >= 0, menu.item(at: index)?.isEnabled == true else { return }
            chosen = true
            menu.performActionForItem(at: index)
        }
        return chosen
    }
    /// The Settings page, opened from the menu bar icon's menu.
    @MainActor static func openSettings(_ host: Application) async -> Bool {
        guard chooseMenu(host, "Settings…") else { return false }
        return await jsUntil(host, "document.body.dataset.page === 'settings'", 10)
    }
    /// The Open at login switch of the Settings page, opened from the menu bar icon's menu, which is when BetterIcon looks
    /// at the login item again: whether the page has the switch, and whether it is on. With `choose` it is also clicked,
    /// and the answer waits until BetterIcon has taken the click.
    @MainActor static func loginSwitch(_ host: Application, choose: Bool = false) async -> (found: Bool, on: Bool) {
        _ = await openSettings(host)
        let seen = await js(host, """
            model.loginItem === undefined || el('loginRow').hidden ? 'none' : el('openAtLogin').checked ? 'on' : 'off'
            """) as? String ?? "none"
        if choose && seen != "none" {
            let before = await js(host, "(() => { const g = viewGeneration; el('openAtLogin').click(); return g; })()") as? Int ?? 0
            _ = await jsUntil(host, "viewGeneration > \(before)", 10)
        }
        return (seen != "none", seen == "on")
    }
    /// The Settings page holds what the menu bar menu held beyond opening, launching and leaving. It takes the tabs' place
    /// at the size of Manage Icons, from the menu or the gear at the lower right of either tab, and Back or Escape returns
    /// to the tab it was opened from.
    @MainActor static func settingsChecks(resources: URL, root: URL) async throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        let user = root.appendingPathComponent("Applications"), all = root.appendingPathComponent("Shared")
        for folder in [user, all] { try fm.createDirectory(at: folder, withIntermediateDirectories: true) }
        _ = try fixtureApp(all, "FilmCraft", id: "local.bettericon.settings.film", icon: icon)
        _ = try fixtureApp(user, "GridCraft", id: "local.bettericon.settings.grid", icon: icon)
        let install = try Installation(resources: resources, fixture: root)
        let host = try startHost(install, login: FakeLoginItem())
        let ready = await settled(host)
        func at(_ page: String, _ seconds: Double = 10) async -> Bool {
            await jsUntil(host, "document.body.dataset.page === '\(page)'", seconds)
        }
        func sized(_ tab: PopupTab) -> Bool { host.window.minSize == tab.minimum }
        let escape = "document.dispatchEvent(new KeyboardEvent('keydown', {key: 'Escape', bubbles: true, cancelable: true})); true"
        let opened = await openSettings(host)
        let over = await js(host, """
            getComputedStyle(document.querySelector('nav')).display === 'none' && !el('settings').hidden && el('manage').hidden
              && el('launcher').hidden && el('settingsTitle').textContent === 'Settings' && document.activeElement === el('settingsBack')
              && !el('loginRow').hidden && el('openAtLogin').getAttribute('role') === 'switch' && !el('shortcutRow').hidden
              && !el('appsRow').hidden && !el('packsRow').hidden && !el('builtInRow').hidden && el('folderRow').hidden
              && el('devBuildsRow').hidden && el('settingsVersion').textContent === el('version').textContent
            """) as? Bool == true
        try check(
            ready && opened && over && sized(.manage),
            "the menu's Settings item opens the Settings page in place of the tabs, at the size of Manage Icons: \(host.window.frame.size)")
        _ = await js(host, "el('settingsBack').click(); true")
        let backToLauncher = await jsUntil(host, """
            document.body.dataset.page === 'launcher' && el('settings').hidden && !el('launcher').hidden
              && getComputedStyle(document.querySelector('nav')).display !== 'none'
            """, 10)
        try check(
            backToLauncher && sized(.launcher),
            "Back returns to the Launcher at its size when the page was opened while the window was closed: \(host.window.frame.size)")
        _ = await js(host, "el('launcherSettings').click(); true")
        let byGear = await at("settings") && sized(.manage)
        _ = await js(host, escape)
        let escaped = await at("launcher") && sized(.launcher)
        try check(byGear && escaped, "the Launcher's gear opens the Settings page, and Escape returns to the Launcher")
        _ = await js(host, "el('manageTab').click(); true")
        let atManage = await at("manage")
        let frame = host.window.frame
        _ = await js(host, "el('manageSettings').click(); true")
        let overManage = await at("settings") && host.window.frame == frame
        _ = await js(host, "el('settingsBack').click(); true")
        let backToManage = await jsUntil(host, "document.body.dataset.page === 'manage' && document.activeElement === el('packs')", 10)
        try check(
            atManage && overManage && backToManage && host.window.frame == frame,
            "the gear in Manage Icons opens the page without moving or resizing the window, and Back returns to Manage Icons")
        let manageFoot = await js(host, """
            (() => {
              const r = (id) => el(id).getBoundingClientRect(), foot = el('version').parentElement.getBoundingClientRect();
              const v = r('version'), a = r('appearance'), b = r('brand'), h = r('manageHelp'), g = r('manageSettings');
              return v.left - foot.left < 30 && v.right < a.left && a.right <= b.left && b.right <= h.left && h.right <= g.left
                && Math.abs((b.left - a.left) - (h.left - b.left)) < 1 && Math.abs((h.left - b.left) - (g.left - h.left)) < 1
                && a.width === b.width && b.width === h.width && h.width === g.width
                && foot.right - g.right < 30 && el('manageSettings').querySelector('svg') !== null
                && el('manageSettings').getAttribute('aria-label') === 'Settings' && el('manageSettings').title.startsWith('Settings: ')
                && el('manageSettings').textContent.trim() === '';
            })()
            """) as? Bool == true
        try check(
            manageFoot,
            "Manage Icons has the version at the left and the appearance button, BetterIcon's icon, Help and the gear at the right, evenly spaced")
        _ = await js(host, "el('launcherTab').click(); true")
        let atLauncher = await at("launcher")
        let launcherFoot = await js(host, """
            (() => {
              const r = (id) => el(id).getBoundingClientRect(), s = r('launcherShortcut'), g = r('launcherSettings'), grid = r('apps');
              const foot = el('launcherShortcut').parentElement.getBoundingClientRect();
              return el('launcherShortcut').textContent === 'Launcher shortcut · ' + model.shortcut && Math.abs(s.left - grid.left) < 1
                && s.top >= grid.bottom && Math.abs(foot.right - g.right - 6) < 1 && g.left > s.right && g.top >= grid.bottom
                && g.bottom <= innerHeight && Math.abs(g.top + g.bottom - s.top - s.bottom) <= 2 && el('launcherSettings').querySelector('svg') !== null
                && el('launcherSettings').getAttribute('aria-label') === 'Settings' && el('launcherSettings').textContent.trim() === '';
            })()
            """) as? Bool == true
        try check(
            atLauncher && launcherFoot,
            "the Launcher writes its shortcut out at the lower left and has the Settings gear at the lower right")
        _ = await js(host, "el('launcherSettings').click(); true")
        let onPage = await at("settings")
        let told = await js(host, """
            (() => {
              const s = model.shortcut;
              const want = s === 'Disabled' ? 'The shortcut is turned off.'
                : s.endsWith(' (unavailable)') ? s.slice(0, -14) + ' is not available right now. Change it to see why, or to choose another combination.'
                : s + ' opens the Launcher.';
              return el('shortcutName').textContent === 'Launcher shortcut' && el('shortcutHint').textContent === want
                && el('shortcutChange').textContent === 'Change…';
            })()
            """) as? Bool == true
        _ = await js(host, "el('shortcutChange').click(); true")
        let editing = await jsUntil(host, "el('hotkey').open", 10)
        _ = await js(host, "el('hotkey').close(); true")
        let closed = await jsUntil(host, "!el('hotkey').open && document.body.dataset.page === 'settings'", 10)
        try await Task.sleep(nanoseconds: 300_000_000)
        try check(onPage && told && editing && closed, "the Settings page tells the shortcut, and Change opens the shortcut editor")
        await refreshApps(host)
        let count = await js(host, "model.settings.apps") as? Int ?? -1
        let said = count == 1 ? "1 ArtCraft app found." : "\(count) ArtCraft apps found."
        let hint = (count == 1 ? "1 app found." : "\(count) apps found.") + " Refresh after you install or remove an ArtCraft app."
        let refreshed = await js(host, """
            el('settingsStatus').textContent === '\(said)' && el('appsHint').textContent === '\(hint)'
              && model.apps.filter(a => !a.dev).length === \(count) && document.body.dataset.page === 'settings'
            """) as? Bool == true
        try check(count == 2 && refreshed, "Refresh on the installed apps row looks again and tells how many apps there are: \(count)")
        let before = await js(host, "(() => { const g = viewGeneration; el('restoreBuiltIn').click(); return g; })()") as? Int ?? 0
        let restored = await jsUntil(host, """
            viewGeneration > \(before) && el('settingsStatus').textContent === 'Built-in packs restored.'
              && document.body.dataset.page === 'settings'
            """, 10)
        let packsTold = await js(host, """
            model.settings.packs === model.packs.filter(p => !p.default).length
              && el('packsHint').textContent.startsWith((model.settings.packs === 1 ? '1 pack' : model.settings.packs + ' packs') + ' in the list. ')
            """) as? Bool == true
        try check(
            restored && packsTold,
            "Restore brings the built-in packs back and tells on the page, and the packs row counts the packs in the lists")
        let waits = await js(host, """
            (() => { busy('Working…'); const inert = el('settings').inert; busy(''); return inert && !el('settings').inert; })()
            """) as? Bool == true
        host.window.orderOut(nil)
        host.show()
        let closedByShow = await jsUntil(host, "document.body.dataset.page === 'launcher' && el('settings').hidden", 10)
        try check(waits && closedByShow, "the page waits while an operation runs, and is closed when the window opens again")
        _ = await js(host, "el('launcherSettings').click(); true")
        let first = await at("settings")
        let again = chooseMenu(host, "Settings…")
        try await Task.sleep(nanoseconds: 300_000_000)
        _ = await js(host, "el('settingsBack').click(); true")
        let kept = await at("launcher")
        try check(first && again && kept, "choosing Settings in the menu again keeps the tab that Back returns to")
        host.window.setFrame(NSRect(origin: host.window.frame.origin, size: PopupTab.launcher.minimum), display: true)
        let small = await jsUntil(host, "innerWidth <= 301 && innerHeight <= 261", 10)
        let fits = await js(host, """
            (() => {
              showShortcut('Ctrl+Alt+Shift+A (unavailable)');
              const r = (id) => el(id).getBoundingClientRect(), s = r('launcherShortcut'), g = r('launcherSettings'), grid = r('apps');
              const foot = el('launcherShortcut').parentElement.getBoundingClientRect(), range = document.createRange();
              range.selectNodeContents(el('launcherShortcut'));
              const lines = [...range.getClientRects()].filter((line) => line.width > 0);
              const beside = lines.filter((line) => line.bottom > g.top + 1 && line.top < g.bottom - 1);
              const ok = Math.abs(foot.right - g.right - 6) < 1 && g.bottom <= innerHeight && g.top >= grid.bottom - 1 && s.left >= 0
                && s.right <= innerWidth && s.bottom <= innerHeight && grid.bottom <= s.top + 1 && beside.length > 0
                && beside.every((line) => line.right + 4 <= g.left);
              showShortcut(model.shortcut);
              return ok;
            })()
            """) as? Bool == true
        try check(small && fits, "the smallest Launcher keeps the gear inside, beside a line of the shortcut's text")
        retire([host])
    }
    /// Icons beyond ArtCraft: off until the switch of the Settings page is turned on. An app the user adds is an app of its
    /// own by its whole name, with a tile, an icon chosen on that tile at once, art in packs and for the files it opens.
    /// It leaves again with its own icons back, and nothing is uninstalled.
    @MainActor static func beyondChecks(resources: URL, root: URL) async throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let red = try paint(root.appendingPathComponent("red.png"), NSColor(srgbRed: 0.85, green: 0.15, blue: 0.15, alpha: 1))
        let teal = try paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1))
        let redPNG = try Data(contentsOf: red), tealPNG = try Data(contentsOf: teal)
        let savedLookup = FileOpeners.lookup
        ModalStub.install()
        defer {
            ModalStub.remove()
            ModalStub.answer = { _, _ in nil }
            ModalStub.response = .cancel
            FileOpeners.lookup = savedLookup
            Craft.useCustom([])
        }

        // The key of an added app, as the pack helper and Windows make it.
        let forty = String(repeating: "a", count: 40)
        let keyed = ["Blender", "blender", "7-Zip File Manager", "PhotoCraft with Roodini", "Notepad++", forty, String(repeating: "é", count: 63) + "a"]
            .map(Craft.customKey)
        let unkeyed = [
            "", "微信", " Blender", "Blender ", "Blen\u{7}der", forty + "a", String(repeating: "é", count: 64) + "a",
            String(repeating: "1", count: 38),
        ].map(Craft.customKey)
        try check(
            keyed == ["blender", "blender", "app7zipfilemanager", "photocraftwithroodini", "notepad", forty, "a"] && unkeyed.allSatisfy { $0 == nil },
            "an added app's key is its name's ASCII letters and digits in lower case, with app before a digit, 1 to 40 of them: \(keyed) \(unkeyed)")
        let changed = Craft.useCustom(["Blender", "blender", "PhotoCraft", "Photo Craft", "微信", "Blender 4"]), again = Craft.useCustom(["Blender", "Blender 4"])
        let took = Craft.custom.map { $0.key + "=" + $0.name }
        let matches = ["Blender", "BLENDER", "Blender 3", "Blender-4", "Blender Launcher", "PhotoCraft"].map { Craft.customMatch($0) ?? "none" }
        let apart = !Craft.names.contains("blender") && Craft.displayName("blender4") == "Blender 4" && Craft.canonical("Blender") == nil
            && Craft.isCustom("blender") && !Craft.isCustom("PhotoCraft") && Craft.beyondKey("Krita") == "krita" && Craft.beyondKey("Photo Craft") == nil
        Craft.useCustom((1...70).map { "Tool \($0)" })
        let most = Craft.custom.count
        Craft.useCustom([])
        try check(
            changed && !again && took == ["blender=Blender", "blender4=Blender 4"] && matches == ["blender", "blender", "none", "blender4", "none", "none"]
                && apart && most == Craft.moreCustom && most == 64 && Craft.custom.isEmpty,
            "the added apps are apart from ArtCraft's: one per key, none with an ArtCraft app's key, at most 64, each matched by its whole name: \(took) \(matches) \(most)")
        let filesNamed = ["Blender-files", "blender_FILES", "PhotoCraft with Roodini files", "7-Zip.files", "Blender-PSD", "Blenderfiles", "PhotoCraft-files", "-files"]
            .map { Craft.beyondFilesApp($0) ?? "none" }
        try check(
            filesNamed == ["blender", "blender", "photocraftwithroodini", "app7zip", "none", "none", "none", "none"],
            "art for all the files of an app beyond ArtCraft's is named for the app and files, as the pack helper reads it: \(filesNamed)")

        // The apps of this Mac: two of ArtCraft's, one that counts as PhotoCraft by its name until it is added, and others.
        let home = root.appendingPathComponent("apps"), user = home.appendingPathComponent("Applications")
        for folder in [user, home.appendingPathComponent("Shared")] { try fm.createDirectory(at: folder, withIntermediateDirectories: true) }
        func app(_ name: String, in folder: URL? = nil) throws -> URL {
            let id = "local.bettericon.beyond." + (Craft.customKey(name) ?? "app\(name.utf16.count)")
            return try fixtureApp(folder ?? user, name, id: id, icon: icon).standardizedFileURL
        }
        let roodiniName = "PhotoCraft with Roodini", roodiniKey = "photocraftwithroodini"
        let photo = try app("PhotoCraft"), film = try app("FilmCraft"), roodini = try app(roodiniName), blender = try app("Blender")
        let krita = try app("Krita"), inkpad = try app("Inkpad"), unnamed = try app("微信")
        let away = try app("Inkscape", in: root.appendingPathComponent("Elsewhere"))
        let asPhoto = AppCatalog.identify(roodini)?.craft
        Craft.useCustom([roodiniName])
        let asItself = AppCatalog.identify(roodini)?.craft, stillPhoto = AppCatalog.identify(photo)?.craft, noApp = AppCatalog.identify(blender)?.craft
        Craft.useCustom([])
        try check(
            asPhoto == "PhotoCraft" && asItself == roodiniKey && stillPhoto == "PhotoCraft" && noApp == nil,
            "an app that is added is itself by its whole name, before ArtCraft's own rule; until then PhotoCraft with Roodini counts as PhotoCraft: \(asPhoto ?? "") \(asItself ?? "")")

        let install = try Installation(resources: resources, fixture: home)
        let store = install.state.appendingPathComponent("App Icons")
        let host = try startHost(install)
        var hosts = [host]
        defer { retire(hosts) }
        let ready = await settled(host)
        host.show()
        _ = await jsUntil(host, "document.body.dataset.page === 'launcher'", 10)
        func tiles() async -> [String] {
            await js(host, "model.apps.map((app) => app.name + ':' + app.craft + ':' + Boolean(app.added))") as? [String] ?? []
        }
        func tilesBecome(_ wanted: [String]) async -> Bool {
            let end = Date().addingTimeInterval(30)
            while Date() < end {
                if await tiles() == wanted, await js(host, "!working") as? Bool == true { return true }
                try? await Task.sleep(nanoseconds: 100_000_000)
            }
            return false
        }
        func menuOf(_ name: String) async -> [String] {
            _ = await js(host, """
                (() => { const tile = [...el('apps').children].find((one) => one.dataset.name === '\(name)'), box = tile.getBoundingClientRect();
                  el('menu').hidden = true;
                  tile.dispatchEvent(new MouseEvent('contextmenu', {bubbles: true, cancelable: true, clientX: box.left + 8, clientY: box.top + 8}));
                  return true; })()
                """)
            return await js(host, "el('menu').hidden ? [] : [...el('menu').querySelectorAll('button')].map((item) => item.textContent.trim())") as? [String] ?? []
        }
        func choose(_ label: String) async {
            _ = await js(host, "[...el('menu').querySelectorAll('button')].find((item) => item.textContent.trim() === '\(label)').click(); true")
        }
        func choices() -> Choices? { Choices.load(install.state) }
        func applied() -> Pack? {
            let id = storedPrefs(install)?.appliedPack
            return host.library.visible(host.builtins).first { $0.id == id }
        }
        let plain = ["FilmCraft:FilmCraft:false", "PhotoCraft:PhotoCraft:false", roodiniName + ":PhotoCraft:false"]
        let offHint = "BetterIcon changes only ArtCraft apps. Turn this on to add other apps and to list the expanded icon packs, which have icons for many of them."
        let onHint = "BetterIcon also changes the icons of the apps you add under Beyond ArtCraft, and lists the expanded icon packs."

        // Off at first.
        let offPage = await js(host, """
            model.settings.beyond.on === false && model.settings.beyond.apps.length === 0 && !el('beyondRow').hidden && el('beyondSettings').hidden
              && !el('beyond').checked && el('beyondHint').textContent === '\(offHint)'
              && document.querySelector('label[for=beyond] .option-name').textContent === 'Customize icons beyond ArtCraft?'
            """) as? Bool == true
        // The Launcher's empty space, by a right-click there and by the keyboard's menu with no tile chosen.
        let emptyMenus = """
            (() => {
              const g = el('apps'), r = g.getBoundingClientRect(), seen = [];
              const look = () => {
                const m = el('menu');
                seen.push(m.hidden ? 'no menu' : 'menu ' + [...m.children].map((b) => b.textContent + (b.title === 'Choose an app for BetterIcon to give an icon to.' ? '' : ' (no tip)')).join('|'));
                closeMenu();
              };
              document.dispatchEvent(new PointerEvent('pointerdown'));
              g.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: r.right - 4, clientY: r.bottom - 4 }));
              look();
              const before = selected.apps;
              pressedLast = -1000; selected.apps = '';
              g.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true }));
              look();
              selected.apps = before;
              return seen.join(', ');
            })()
            """
        let offEmpty = await js(host, emptyMenus) as? String ?? "?"
        try check(offEmpty == "no menu, no menu", "the Launcher's empty space has no menu while apps beyond ArtCraft are off: \(offEmpty)")
        let alertsAtStart = ModalStub.alerts.count
        ModalStub.urls = [blender]
        ModalStub.response = .OK
        _ = await js(host, "send('addApp'); send('removeApp', {key: 'blender'}); true")
        try await Task.sleep(nanoseconds: 500_000_000)
        let first = await tiles()
        try check(
            ready && offPage && first == plain && choices()?.beyondArtCraft != true && !host.beyondOn && Craft.custom.isEmpty
                && ModalStub.alerts.count == alertsAtStart,
            "icons beyond ArtCraft are off at first: Settings has the switch and no section for it, and no app can be added: \(first)")

        // Turned on: the section, and where apps come from on a Mac.
        _ = await js(host, "el('status').textContent = ''; el('beyond').click(); true")
        let turnedOn = await jsUntil(host, "model.settings.beyond.on === true && !working", 20)
        let onLine = await statusUntil(host, "BetterIcon can now change the icons of other apps. Add one under Beyond ArtCraft.", 10)
        let onPage = await js(host, """
            !el('beyondSettings').hidden && el('beyond').checked && el('beyondHint').textContent === '\(onHint)'
              && el('addedAppsHint').textContent === model.settings.beyond.none && el('addedApps').children.length === 0
              && el('addApp').textContent === 'Add app…'
            """) as? Bool == true
        let saved = (try? String(contentsOf: install.state.appendingPathComponent("preferences.json"), encoding: .utf8)) ?? ""
        try check(
            turnedOn && onLine && onPage && choices()?.beyondArtCraft == true && choices()?.customApps == nil && host.beyondOn
                && !saved.contains("beyond") && !saved.contains("customApps")
                && Application.beyondNone.hasPrefix("Add any app on this Mac, from any folder."),
            "turned on, Settings has the Beyond ArtCraft section, and the choice is kept beside the preferences, where an earlier version leaves it")
        let onEmpty = await js(host, emptyMenus) as? String ?? "?"
        try check(onEmpty == "menu Add app…, menu Add app…",
            "turned on, a right-click on the Launcher's empty space, or its menu key with no tile chosen, offers Add app…: \(onEmpty)")

        // An expanded pack, as the helper gives one. It is on this Mac, and the one chosen when the switch goes off.
        let expandedID = "Craft-Icons-Checks/Ink Expanded", listedBefore = host.builtins, chosenBefore = host.prefs.selected
        let expandedArt = root.appendingPathComponent("expanded.png")
        try redPNG.write(to: expandedArt)
        let expandedRow: (String, String) -> [String: Any] = { id, status in
            ["ID": id, "Name": id.components(separatedBy: "/")[1], "Author": "Checks", "Status": status, "Expanded": true,
             "Icons": status == "Download" ? [String: String]() : ["PhotoCraft": expandedArt.path], "FileIcons": [String: String](),
             "AppFileIcons": [String: String](), "BeyondIcons": ["krita": ""], "CanApps": true, "CanFiles": false, "HasPreview": false]
        }
        let expandedPacks = try PublishedPacks.packs(from: JSONSerialization.data(withJSONObject: [
            expandedRow(expandedID, "Downloaded"), expandedRow("Craft-Icons-Checks/Pop Expanded", "Download"),
        ]))
        host.builtins = listedBefore + expandedPacks
        _ = await js(host, "send('select', {id: '\(expandedID)', group: 'apps'}); true")
        let expandedListed = "model.packs.filter((pack) => pack.id.startsWith('Craft-Icons-Checks/')).length"
        let shownOn = await jsUntil(host, "\(expandedListed) === 2 && model.pack.id === '\(expandedID)' && !working", 20)
        let packsOn = await js(host, "model.settings.packs") as? Int ?? -1
        _ = await js(host, "el('beyond').click(); true")
        let goneOff = await jsUntil(host, "model.settings.beyond.on === false && \(expandedListed) === 0 && model.pack.id !== '\(expandedID)' && !working", 20)
        let packsOff = await js(host, "model.settings.packs") as? Int ?? -1, toldOff = Craft.beyondOn
        _ = await js(host, "el('beyond').click(); true")
        let backOn = await jsUntil(host, "model.settings.beyond.on === true && \(expandedListed) === 2 && model.pack.id === '\(expandedID)' && !working", 20)
        let toldOn = Craft.beyondOn
        host.builtins = listedBefore
        host.prefs.selected = chosenBefore
        try check(
            shownOn && goneOff && backOn && packsOn == packsOff + 2 + listedBefore.filter(\.expanded).count && !toldOff && toldOn
                && expandedPacks.allSatisfy(\.expanded),
            "expanded packs are in the lists only while the switch is on, and a chosen one is chosen again when it is back on: \(shownOn) \(goneOff) \(backOn) \(packsOn) \(packsOff)")

        // An app is added by its name, and is an app of its own from then on. A panel that is closed adds nothing.
        ModalStub.response = .cancel
        _ = await js(host, "el('addApp').click(); true")
        try await Task.sleep(nanoseconds: 500_000_000)
        let none = await tiles()
        ModalStub.urls = [roodini]
        ModalStub.response = .OK
        _ = await js(host, "el('status').textContent = ''; el('addApp').click(); true")
        let withRoodini = ["FilmCraft:FilmCraft:false", "PhotoCraft:PhotoCraft:false", roodiniName + ":" + roodiniKey + ":true"]
        let added = await tilesBecome(withRoodini)
        let addedLine = await statusUntil(host, "Added \(roodiniName). Right-click its tile in the Launcher to choose an icon for it.", 10)
        let rows = await js(host, "[...el('addedApps').children].map((row) => row.dataset.key + '|' + row.querySelector('.option-name').textContent)") as? [String] ?? []
        let count = await js(host, "el('addedAppsHint').textContent") as? String ?? ""
        try check(
            none == plain && added && addedLine && choices()?.customApps == [roodiniName] && host.beyondNames == [roodiniName]
                && rows == [roodiniKey + "|" + roodiniName] && count.hasPrefix("1 app. Each has a tile in the Launcher")
                && Craft.custom.map(\.key) == [roodiniKey],
            "Add app… adds the chosen app under its name: it has a tile of its own, and a row in Settings: \(none) \(rows) \(count)")
        await refreshApps(host)
        let foundLine = await statusText(host)
        try check(foundLine.hasPrefix("3 apps found."), "with an added app among them, Refresh no longer calls the apps it found ArtCraft apps: \(foundLine)")
        // What can't be added, and why.
        let broken = user.appendingPathComponent("Broken.app")
        try fm.createDirectory(at: broken.appendingPathComponent("Contents"), withIntermediateDirectories: true)
        // A link to an app is not the app. An app in a folder BetterIcon does not look in can be added all the same.
        let linked = away.deletingLastPathComponent().appendingPathComponent("Linked.app")
        try fm.createSymbolicLink(at: linked, withDestinationURL: krita)
        let problems = [roodini, photo, unnamed, linked, broken, away].map { host.addProblem($0) ?? "none" }
        try fm.removeItem(at: broken)
        try fm.removeItem(at: linked)
        let alertsBefore = ModalStub.alerts.count
        ModalStub.urls = [photo]
        _ = await js(host, "el('addApp').click(); true")
        let refused = await waitUntil(10) { ModalStub.alerts.count == alertsBefore + 1 }
        _ = await settled(host)
        let afterRefusal = await tiles()
        try check(
            problems == [
                "\(roodiniName) is already one of your apps.", "PhotoCraft is one of ArtCraft’s apps, which BetterIcon already changes.",
                "BetterIcon can’t add “微信”. It tells added apps apart by the letters A to Z and the digits in their names, and needs between 1 and 40 of them.",
                "This is a link to an app. Choose the app itself, then add it.",
                "This isn’t an app macOS can start, so BetterIcon can’t give it an icon.",
                "none",
            ] && refused && ModalStub.alerts.last?.info == problems[1] && afterRefusal == withRoodini && choices()?.customApps == [roodiniName],
            "an app that is added already, an ArtCraft app, one without letters in its name, a link to an app and one that can't start are refused, each with its reason; one in any other folder is not: \(problems)")

        // Its tile's menu.
        let mine = await menuOf(roodiniName)
        _ = await js(host, "el('menu').hidden = true; true")
        let theirs = await menuOf("FilmCraft")
        _ = await js(host, "el('menu').hidden = true; true")
        try check(
            mine == ["Choose icon…", "Restore original icon", "Hide from Launcher", "Remove from BetterIcon…"]
                && theirs == ["Choose icon…", "Restore ArtCraft default", "Hide from Launcher"],
            "an added app's tile offers its original icon and Remove from BetterIcon; an ArtCraft app's does not: \(mine) \(theirs)")

        // An icon chosen on the tile goes onto that app at once, and onto no other.
        ModalStub.urls = [red]
        _ = await menuOf(roodiniName)
        _ = await js(host, "el('status').textContent = ''; true")
        await choose("Choose icon…")
        let atOnce = await statusUntil(host, "\(roodiniName) now has the icon you chose.", 30)
        _ = await settled(host)
        let own = applied(), ownArt = own?.icons[roodiniKey]
        let selectedOwn = await js(host, "model.pack.id") as? String
        try check(
            atOnce && !clean(roodini) && clean(photo) && clean(film) && own?.personal == true && own?.name == "My icon pack"
                && own.map { Array($0.icons.keys) } == [roodiniKey] && storedPrefs(install)?.appliedArt?[roodiniKey] == ownArt?.path
                && record(store, roodini.path)?["art"] as? String == contents(ownArt).map(digest) && selectedOwn == own?.id
                && ModalStub.alerts.count == alertsBefore + 1,
            "an icon chosen on a Launcher tile is on that app at once, with no review, in a pack of the user's own that the Launcher then shows, and no other app changes: \(own?.title ?? "no pack")")
        // The next one joins it in the same pack.
        ModalStub.urls = [teal]
        _ = await js(host, "el('status').textContent = ''; send('chooseIcon', {craft: 'FilmCraft', now: true}); true")
        let second = await statusUntil(host, "FilmCraft now has the icon you chose.", 30)
        _ = await settled(host)
        let both = applied(), roodiniArt = record(store, roodini.path)?["art"] as? String
        try check(
            second && both?.id == own?.id && both.map { $0.icons.keys.sorted() } == ["FilmCraft", roodiniKey] && !clean(film) && clean(photo)
                && roodiniArt == digest(redPNG) && storedPrefs(install)?.appliedArt.map { $0.keys.sorted() } == ["FilmCraft", roodiniKey],
            "the next icon chosen on a tile joins the first in the same pack, and each is on its own app: \(both?.icons.keys.sorted() ?? [])")
        // In a pack's preview the icon is saved in that pack, and Apply puts it to use.
        _ = await js(host, "el('status').textContent = ''; send('chooseIcon', {craft: '\(roodiniKey)', now: false}); true")
        let later = await statusUntil(host, "\(roodiniName) artwork saved. Apply icons to change the installed app.", 30)
        _ = await settled(host)
        let previewed = await js(host, "model.preview.map((item) => item.name + ':' + Boolean(item.added))") as? [String] ?? []
        try check(
            later && record(store, roodini.path)?["art"] as? String == roodiniArt && contents(applied()?.icons[roodiniKey]) == tealPNG
                && previewed == ["FilmCraft:false", roodiniName + ":true"],
            "an icon chosen in a pack's preview is saved in that pack and changes no app until Apply; the preview marks the added app: \(previewed)")
        // That edit was not applied. An icon chosen on another tile next joins the same pack, which keeps the edit, and
        // only that app counts as applied: the edited app keeps the artwork it was given.
        let recordedBefore = storedPrefs(install)?.appliedArt?[roodiniKey]
        ModalStub.urls = [red]
        _ = await js(host, "el('status').textContent = ''; send('chooseIcon', {craft: 'FilmCraft', now: true}); true")
        let afterEdit = await statusUntil(host, "FilmCraft now has the icon you chose.", 30)
        _ = await settled(host)
        let recordedAfter = storedPrefs(install)?.appliedArt
        try check(
            afterEdit && recordedBefore != nil && recordedAfter?[roodiniKey] == recordedBefore && applied()?.id == own?.id
                && contents(applied()?.icons[roodiniKey]) == tealPNG && record(store, roodini.path)?["art"] as? String == roodiniArt
                && recordedAfter?["FilmCraft"] == applied()?.icons["FilmCraft"]?.path && contents(applied()?.icons["FilmCraft"]) == redPNG,
            "after the applied pack is edited, an icon chosen on another tile joins it and keeps the edit, and only that app counts as applied: \(recordedAfter?[roodiniKey] ?? "none")")

        // Removing asks, says that nothing is uninstalled, and gives the app its own icon back.
        ModalStub.answer = { title, _ in title.hasPrefix("Remove ") ? "Cancel" : nil }
        let beforeRemove = ModalStub.alerts.count
        _ = await menuOf(roodiniName)
        await choose("Remove from BetterIcon…")
        let asked = await waitUntil(10) { ModalStub.alerts.count == beforeRemove + 1 }
        _ = await settled(host)
        let question = ModalStub.alerts.last
        let kept = !clean(roodini) && choices()?.customApps == [roodiniName]
        let stillThere = await tiles()
        ModalStub.answer = { title, _ in title.hasPrefix("Remove ") ? "Remove" : nil }
        _ = await js(host, "el('status').textContent = ''; send('removeApp', {key: '\(roodiniKey)'}); true")
        let removed = await tilesBecome(plain)
        let removedLine = await statusUntil(host, "Removed \(roodiniName) from BetterIcon. The app itself is still installed.", 10)
        let after = storedPrefs(install)
        try check(
            asked && question?.title == "Remove \(roodiniName) from BetterIcon?" && question?.buttons == ["Remove", "Cancel"]
                && question?.info == "This does not uninstall \(roodiniName). BetterIcon only stops changing its icons: the app and the files it opens get their own icons back, and it leaves BetterIcon’s lists."
                && kept && stillThere == withRoodini && removed && removedLine && clean(roodini) && fm.fileExists(atPath: roodini.path)
                && record(store, roodini.path) == nil && choices()?.customApps == nil && choices()?.beyondArtCraft == true && !clean(film)
                && after?.appliedArt?[roodiniKey] == nil && after?.appliedArt?["FilmCraft"] != nil && after?.defaultPaths.contains(roodini.path) == false
                && (after?.restoredApps ?? []).isEmpty,
            "Remove from BetterIcon asks first, uninstalls nothing, and gives the app the icon it came with; it is not kept as a restored app, and the others keep theirs: \(question?.info ?? "")")

        // Turning it off gives every added app its own icon back, and remembers the apps.
        ModalStub.urls = [blender]
        _ = await js(host, "el('addApp').click(); true")
        let withBlender = ["Blender:blender:true"] + plain
        let blenderAdded = await tilesBecome(withBlender)
        ModalStub.urls = [red]
        _ = await js(host, "el('status').textContent = ''; send('chooseIcon', {craft: 'blender', now: true}); true")
        let dressed = await statusUntil(host, "Blender now has the icon you chose.", 30)
        _ = await settled(host)
        ModalStub.answer = { title, _ in title.hasPrefix("Turn off") ? "Cancel" : nil }
        _ = await js(host, "el('beyond').click(); true")
        _ = await waitUntil(10) { ModalStub.alerts.last?.title == "Turn off icons beyond ArtCraft?" }
        _ = await settled(host)
        let offQuestion = ModalStub.alerts.last
        let stays = await js(host, "el('beyond').checked && model.settings.beyond.on") as? Bool == true && !clean(blender) && host.beyondOn
        ModalStub.answer = { title, _ in title.hasPrefix("Turn off") ? "Turn off" : nil }
        _ = await js(host, "el('status').textContent = ''; el('beyond').click(); true")
        let left = await tilesBecome(plain)
        let offLine = await statusUntil(host, "BetterIcon changes only ArtCraft apps again.", 10)
        let offAgain = await js(host, "!el('beyond').checked && el('beyondSettings').hidden && model.settings.beyond.apps.length === 0") as? Bool == true
        try check(
            blenderAdded && dressed && offQuestion?.buttons == ["Turn off", "Cancel"]
                && offQuestion?.info == "BetterIcon gives Blender, and the files they open, the icons they came with and leaves them alone. Nothing is uninstalled, and BetterIcon remembers these apps for when you turn this on again."
                && stays && left && offLine && offAgain && clean(blender) && choices()?.beyondArtCraft == false && choices()?.customApps == ["Blender"]
                && Craft.custom.isEmpty && storedPrefs(install)?.appliedArt?["blender"] == nil && !clean(film),
            "turned off again, each added app has its own icon back and leaves the Launcher, and BetterIcon remembers it for the next time: \(offQuestion?.info ?? "")")
        _ = await js(host, "el('status').textContent = ''; el('beyond').click(); true")
        let back = await tilesBecome(withBlender)
        let backLine = await statusUntil(host, "Your added apps are back in BetterIcon. Apply your pack again to give them its icons.", 10)
        try await Task.sleep(nanoseconds: 2_000_000_000)
        try check(
            back && backLine && clean(blender) && record(store, blender.path) == nil && Craft.custom.map(\.name) == ["Blender"],
            "turned on once more, the remembered app is back with its own icon until a pack is applied")

        // A pack's art for apps beyond ArtCraft's is in its Beyond folder, under each app's name, and for their files in
        // FileTypes. Blender is added here. PhotoCraft with Roodini and Krita are not: their art stays with the pack.
        let source = try folder(root.appendingPathComponent("Beyond pack"), [
            "PhotoCraft.png": tealPNG, "Beyond/Blender.png": redPNG, "Beyond/\(roodiniName).png": redPNG, "Beyond/Krita.png": redPNG,
            "Beyond/微信.png": redPNG, "Beyond/FilmCraft.png": redPNG, "FileTypes/Blender-files.png": tealPNG,
            "FileTypes/\(roodiniKey)_files.png": tealPNG,
        ])
        let packID = try host.library.importPack(source)
        func pack(_ id: String, in library: PackLibrary? = nil) throws -> Pack {
            guard let found = (library ?? host.library).visible([]).first(where: { $0.id == id }) else { throw Problem("the pack is missing") }
            return found
        }
        let imported = try pack(packID)
        let index = try JSONSerialization.jsonObject(with: Data(contentsOf: install.state.appendingPathComponent("Packs/library.json"))) as? [String: Any]
        let entry = (index?["personal"] as? [[String: Any]])?.first { "User/" + ($0["uuid"] as? String ?? "") == packID }
        let zip = root.appendingPathComponent("beyond-pack.zip")
        try host.library.export(imported, to: zip)
        let zipped = try zipNames(zip)
        try check(
            imported.icons.keys.sorted() == ["PhotoCraft", "blender"] && imported.unlisted.keys.sorted() == ["blender"]
                && imported.beyondIcons.keys.sorted() == ["krita", roodiniKey] && imported.beyondFiles.keys.sorted() == [roodiniKey]
                && imported.beyondApps == ["krita", roodiniKey] && imported.canApps && imported.canFiles
                && contents(imported.icons["blender"]) == redPNG && contents(imported.beyondFiles[roodiniKey]) == tealPNG
                && entry?["files"] as? [String: String] == ["PhotoCraft": "PhotoCraft.png"] && entry?["unlisted"] == nil
                && entry?["beyond"] as? [String: String] == [
                    "blender": "beyond-blender.png", "krita": "beyond-krita.png", roodiniKey: "beyond-\(roodiniKey).png",
                    "*blender": "beyond-blender-files.png", "*" + roodiniKey: "beyond-\(roodiniKey)-files.png",
                ]
                && zipped == [
                    "Beyond/blender.png", "Beyond/krita.png", "Beyond/\(roodiniKey).png", "FileTypes/blender-files.png",
                    "FileTypes/\(roodiniKey)-files.png", "PhotoCraft.png", "bettericon-pack.json",
                ],
            "a personal pack keeps art for apps beyond ArtCraft's apart, where an earlier version reads nothing it does not know: an added app's is its own, another's stays with the pack, and a ZIP has both in Beyond and FileTypes: \(imported.icons.keys.sorted()) \(imported.beyondApps.sorted()) \(zipped)")
        var edit = host.published.storedFiles(imported)
        edit["PhotoCraft"] = red
        let edited = try pack(host.library.store(name: imported.name, author: imported.author, files: edit, editing: imported))
        let elsewhere = try PackLibrary(root.appendingPathComponent("Other library"))
        elsewhere.formats = host.published.formats
        let reimported = try pack(elsewhere.importPack(zip), in: elsewhere)
        try check(
            edited.id == packID && contents(edited.icons["PhotoCraft"]) == redPNG && edited.icons.keys.sorted() == ["PhotoCraft", "blender"]
                && edited.beyondIcons.keys.sorted() == ["krita", roodiniKey] && edited.beyondFiles.keys.sorted() == [roodiniKey]
                && edited.unlisted.keys.sorted() == ["blender"] && reimported.icons.keys.sorted() == ["PhotoCraft", "blender"]
                && reimported.beyondIcons.keys.sorted() == ["krita", roodiniKey] && reimported.beyondFiles.keys.sorted() == [roodiniKey]
                && reimported.unlisted.keys.sorted() == ["blender"],
            "an edit of the pack keeps its art for the apps that are not added here, and the ZIP brings all of it back")
        // A published pack: the helper names the apps beyond ArtCraft's that are not added, with the art that is on this Mac.
        let listed = try PublishedPacks.packs(from: Data("""
            [{"ID": "Craft-Icons-Checks/Beyond", "Name": "Beyond", "Author": "Checks", "Status": "Downloaded", "Icons": {}, "FileIcons": {},
              "AppFileIcons": {}, "CanApps": false, "CanFiles": false, "HasPreview": false,
              "BeyondIcons": {"krita": "\(red.path)", "gimp": ""}, "BeyondFileIcons": {"krita": "\(root.path)/missing.png", "gimp": "\(teal.path)"}}]
            """.utf8)).first
        let copied = listed.map(host.published.storedFiles) ?? [:]
        try check(
            listed?.beyondApps == ["gimp", "krita"] && listed?.beyondIcons.mapValues(\.path) == ["krita": red.path]
                && listed?.beyondFiles.mapValues(\.path) == ["gimp": teal.path] && listed?.icons.isEmpty == true
                && copied.mapValues(\.path) == ["krita": red.path, "*gimp": teal.path],
            "a published pack names the apps beyond ArtCraft's that it has art for, and a personal copy takes the art that is here along: \(copied.keys.sorted())")
        // The pack editor has rows for the added app and its files, and none for apps that are not added.
        _ = await js(host, "send('select', {id: '\(packID)', group: 'apps'}); true")
        _ = await jsUntil(host, "model.pack.id === '\(packID)' && !working")
        _ = await js(host, "send('editor', {mode: 'edit', group: 'apps'}); true")
        _ = await jsUntil(host, "el('editor').open")
        let editorRows = await js(host, "Object.fromEntries([...el('assignments').children].map(r => [r.children[0].textContent, r.children[1].textContent]))") as? [String: String] ?? [:]
        _ = await js(host, "el('editor').close(); true")
        _ = await jsUntil(host, "!el('editor').open", 10)
        let packPreview = await js(host, "model.preview.map((item) => item.name + ':' + Boolean(item.added))") as? [String] ?? []
        try check(
            editorRows["Blender"] == "beyond-blender.png" && editorRows["Blender files"] == "beyond-blender-files.png"
                && editorRows["PhotoCraft"] == "PhotoCraft.png" && !editorRows.keys.contains { $0.lowercased().contains("krita") || $0.lowercased().contains("roodini") }
                && packPreview == ["Blender:true", "PhotoCraft:false"],
            "the pack editor has a row for an added app's icon and one for its files, and the pack's preview marks the added app: \(editorRows.filter { $0.value != "Unassigned" }) \(packPreview)")

        // Apply offers the pack's art for other apps on this Mac first. Not now is remembered until BetterIcon quits.
        func applyPack(_ wait: Int) async -> [(title: String, info: String, buttons: [String])] {
            let before = ModalStub.alerts.count
            _ = await settled(host)
            _ = await js(host, "el('status').textContent = ''; send('review', {restore: false}); true")
            _ = await waitUntil(30) { ModalStub.alerts.count >= before + wait }
            try? await Task.sleep(nanoseconds: 500_000_000)
            _ = await settled(host)
            return Array(ModalStub.alerts.dropFirst(before))
        }
        ModalStub.answer = { title, _ in title == "Icons for more of your apps" ? "Not now" : nil }
        let offered = await applyPack(2)
        let offeredAgain = await applyPack(1)
        let unchanged = await tiles()
        try check(
            offered.map { $0.title } == ["Icons for more of your apps", "Review Beyond pack (personal)"] && offered.first?.buttons == ["Add them", "Not now"]
                && offered.first?.info == "Beyond pack (personal) also has icons for other apps on this Mac: Krita and \(roodiniName).\n\nAdd them to BetterIcon, so that they get their icons too? You can remove any of them again in Settings, under Beyond ArtCraft."
                && offeredAgain.map { $0.title } == ["Review Beyond pack (personal)"] && unchanged == withBlender && choices()?.customApps == ["Blender"]
                && clean(krita) && clean(photo),
            "Apply offers to add the other apps on this Mac that the pack has art for, and Not now is remembered: \(offered.map { $0.title }) \(offeredAgain.map { $0.title }) \(offered.first?.info ?? "")")
        let secondID = try host.library.importPack(folder(
            root.appendingPathComponent("Second pack"), ["FilmCraft.png": tealPNG, "Beyond/Inkpad.png": redPNG, "Beyond/Krita.png": redPNG]))
        let alone = try pack(secondID)
        // A pack with art for apps that are not added and nothing else is still listed among the app icon packs.
        let bare = try pack(host.library.importPack(folder(root.appendingPathComponent("Only beyond"), ["Beyond/Krita.png": redPNG])))
        _ = await js(host, "send('select', {id: '\(secondID)', group: 'apps'}); true")
        let aloneSelected = await jsUntil(host, "model.pack.id === '\(secondID)' && !working")
        ModalStub.answer = { title, buttons in title == "Icons for more of your apps" ? "Add it" : buttons.first }
        let accepted = await applyPack(2)
        let appliedLine = await statusUntil(host, "2 icons applied.", 30)
        let withInkpad = ["Blender:blender:true", "FilmCraft:FilmCraft:false", "Inkpad:inkpad:true"] + plain.dropFirst()
        let inkpadAdded = await tilesBecome(withInkpad)
        try check(
            alone.icons.keys.sorted() == ["FilmCraft"] && alone.beyondApps == ["inkpad", "krita"] && aloneSelected
                && bare.icons.isEmpty && bare.canApps && !bare.canFiles && bare.beyondIcons.keys.sorted() == ["krita"]
                && accepted.map { $0.title } == ["Icons for more of your apps", "Review Second pack (personal)"] && accepted.first?.buttons == ["Add it", "Not now"]
                && accepted.first?.info == "Second pack (personal) also has an icon for Inkpad, which is on this Mac.\n\nAdd Inkpad to BetterIcon, so that it gets its icon too? You can remove it again in Settings, under Beyond ArtCraft."
                && appliedLine && inkpadAdded && !clean(inkpad) && clean(krita) && choices()?.customApps == ["Blender", "Inkpad"]
                && storedPrefs(install)?.appliedPack == secondID,
            "a yes adds the app, and the Apply that follows gives it the pack's icon; an app the user said Not now to is not offered again: \(accepted.map { $0.title }) \(accepted.first?.info ?? "")")

        // An app from a folder BetterIcon does not look in: Add app… takes it, and BetterIcon remembers where it is. A
        // restart finds it there, and Remove forgets the place.
        ModalStub.urls = [away]
        ModalStub.response = .OK
        _ = await js(host, "el('status').textContent = ''; el('addApp').click(); true")
        let withAway = ["Blender:blender:true", "FilmCraft:FilmCraft:false", "Inkpad:inkpad:true", "Inkscape:inkscape:true"] + plain.dropFirst()
        let awayAdded = await tilesBecome(withAway)
        let awayLine = await statusUntil(host, "Added Inkscape. Right-click its tile in the Launcher to choose an icon for it.", 10)
        let awayKept = choices()?.customApps == ["Blender", "Inkpad", "Inkscape"] && choices()?.customAppPlaces == [away.path]
            && host.beyondPlaces == [away.path] && Craft.placed.map(\.path) == [away.path]
        try check(
            awayAdded && awayLine && awayKept && !install.catalog.holds(away),
            "an app in a folder BetterIcon does not look in can be added: it has a tile, and its place is kept beside its name: \(String(describing: choices()?.customAppPlaces))")
        let restarted = try startHost(install)
        hosts.append(restarted)
        _ = await settled(restarted)
        func restartedTiles() async -> [String] {
            await js(restarted, "model.apps.map((app) => app.name + ':' + app.craft + ':' + Boolean(app.added))") as? [String] ?? []
        }
        var afterRestart = [String]()
        let end = Date().addingTimeInterval(30)
        while Date() < end {
            afterRestart = await restartedTiles()
            if afterRestart == withAway { break }
            try? await Task.sleep(nanoseconds: 100_000_000)
        }
        let foundAway = install.catalog.discover().contains { $0.url.path == away.path && $0.craft == "inkscape" }
        try check(
            afterRestart == withAway && foundAway && restarted.beyondPlaces == [away.path],
            "after a restart BetterIcon finds the app where it was chosen, with its tile: \(afterRestart)")
        ModalStub.answer = { title, _ in title.hasPrefix("Remove ") ? "Remove" : nil }
        _ = await js(restarted, "el('status').textContent = ''; send('removeApp', {key: 'inkscape'}); true")
        let awayRemoved = await statusUntil(restarted, "Removed Inkscape from BetterIcon. The app itself is still installed.", 30)
        _ = await settled(restarted)
        let afterRemove = await restartedTiles()
        try check(
            awayRemoved && afterRemove == withInkpad && choices()?.customApps == ["Blender", "Inkpad"] && choices()?.customAppPlaces == nil
                && restarted.beyondPlaces.isEmpty && Craft.placed.isEmpty && !install.catalog.discover().contains { $0.url.path == away.path }
                && fm.fileExists(atPath: away.path),
            "Remove from BetterIcon forgets where the app was, and the app stays where it is: \(afterRemove) \(String(describing: choices()?.customAppPlaces))")
        retire(hosts)

        // The files an added app opens take the pack's art for them, in a folder kept up to date and chosen one by one, as
        // the files of an ArtCraft app's other types do. A type a system runs never does. They get their own icons back
        // when the app leaves BetterIcon.
        let fileHome = root.appendingPathComponent("files")
        let fileApps = fileHome.appendingPathComponent("Applications")
        for folder in [fileApps, fileHome.appendingPathComponent("Shared")] { try fm.createDirectory(at: folder, withIntermediateDirectories: true) }
        let opener = try app("Blender", in: fileApps)
        let fileInstall = try Installation(resources: resources, fixture: fileHome)
        try Choices.update(fileInstall.state) {
            $0.beyondArtCraft = true
            $0.customApps = ["Blender"]
        }
        Craft.useKnown(state: fileInstall.state, catalog: nil)
        let table = OpenerTable()
        table.open("blend", with: opener)
        table.open("sh", with: opener)
        FileOpeners.lookup = { table.opener($0) }
        let filePublished = try PublishedPacks(resources: resources, state: fileInstall.state)
        let fileLibrary = try PackLibrary(fileInstall.state.appendingPathComponent("Packs"))
        fileLibrary.formats = filePublished.formats
        let fileID = try fileLibrary.importPack(folder(root.appendingPathComponent("File pack"), ["Beyond/Blender.png": redPNG, "FileTypes/Blender-files.png": tealPNG]))
        let filePack = try pack(fileID, in: fileLibrary)
        let keptFolder = try folder(root.appendingPathComponent("files/Kept"), ["a.blend": Data("a".utf8), "b.sh": Data("b".utf8), "c.pcraft": Data("c".utf8)])
        let picked = try folder(root.appendingPathComponent("files/Picked"), ["e.blend": Data("e".utf8)])
        let a = keptFolder.appendingPathComponent("a.blend"), b = keptFolder.appendingPathComponent("b.sh"), e = picked.appendingPathComponent("e.blend")
        let engine = FolderIcons(formats: filePublished.formats), fileStoreRoot = fileInstall.state.appendingPathComponent("Project File Icons")
        let fileStore = AppIcons(fileStoreRoot)
        let given = engine.apply(keptFolder, art: [:], unlisted: filePack.unlisted, openers: FileOpeners())
        let plans = fileStore.filePlans(
            [e, b], pack: filePack, artwork: [:], formats: filePublished.formats, restore: false, unlisted: engine.unlisted, openers: FileOpeners())
        for plan in plans.plans { _ = try fileStore.perform(plan.review, apps: plan.apps, pack: plan.pack) }
        try check(
            filePack.unlisted.keys.sorted() == ["blender"] && filePack.canFiles && given.changed == 1 && markedUnlisted(a) && !marked(b)
                && !marked(keptFolder.appendingPathComponent("c.pcraft")) && (try? customFlag(e)) == true && (try? customFlag(b)) != true
                && plans.skipped.map { $0.name } == ["b.sh"] && record(fileStoreRoot, e.path)?["path"] as? String == e.path
                && fileStore.documents(outside: Set(filePublished.formats.map(\.Key))).map(\.path) == [e.path],
            "a file an added app opens takes the pack's art for that app's files, in a folder and chosen by itself; a type a system runs does not: \(given) \(plans.skipped)")
        _ = try updatePreferences(fileInstall.state) {
            $0.fileSelected = fileID
            $0.fileFolders = [keptFolder.path: fileID]
        }
        let fileHost = try startHost(fileInstall)
        hosts.append(fileHost)
        _ = await settled(fileHost)
        let atStart = await jsUntil(fileHost, "model.settings.beyond.on && model.apps.some((app) => app.craft === 'blender' && app.added) && !working", 30)
        let late = keptFolder.appendingPathComponent("late.blend")
        try Data("l".utf8).write(to: late)
        try Data("s".utf8).write(to: keptFolder.appendingPathComponent("late.sh"))
        let reached = await waitUntil(30) { markedUnlisted(late) }
        try check(
            atStart && reached && !marked(keptFolder.appendingPathComponent("late.sh")) && markedUnlisted(a),
            "the setting and the added apps are read at the start, and a new file of the added app's in a folder kept up to date gets its icon")
        ModalStub.answer = { title, _ in title.hasPrefix("Remove ") ? "Remove" : nil }
        _ = await js(fileHost, "el('status').textContent = ''; send('removeApp', {key: 'blender'}); true")
        let fileRemoved = await statusUntil(fileHost, "Removed Blender from BetterIcon. The app itself is still installed.", 30)
        let released = await waitUntil(30) { !marked(a) && !marked(late) }
        try check(
            fileRemoved && released && (try? customFlag(e)) != true && !fileStore.hasRecord(e.path) && fm.fileExists(atPath: opener.path)
                && Choices.load(fileInstall.state)?.customApps == nil && contents(e) == Data("e".utf8),
            "when the app leaves BetterIcon, the files that took its art have their own icons back, in the folder kept up to date and those chosen one by one")
    }
    /// The Launcher's eye: the hidden apps faintly at their places while it is open, Show in Launcher, and that a hidden app
    /// opens like any other. It changes only what the Launcher shows.
    @MainActor static func launcherEyeChecks(resources: URL, root: URL) async throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        let user = root.appendingPathComponent("Applications")
        for folder in [user, root.appendingPathComponent("Shared")] { try fm.createDirectory(at: folder, withIntermediateDirectories: true) }
        for name in ["FilmCraft", "GridCraft", "PhotoCraft"] {
            _ = try fixtureApp(user, name, id: "local.bettericon.eye." + name.lowercased(), icon: icon)
        }
        let install = try Installation(resources: resources, fixture: root)
        let host = try startHost(install)
        let ready = await settled(host)
        let names = "[...el('apps').children].map((tile) => tile.dataset.name)"
        func tiles() async -> [String] { await js(host, names) as? [String] ?? [] }
        func tilesBecome(_ wanted: [String]) async -> Bool {
            let end = Date().addingTimeInterval(10)
            while Date() < end {
                if await tiles() == wanted { return true }
                try? await Task.sleep(nanoseconds: 50_000_000)
            }
            return false
        }
        func faint() async -> [String] {
            await js(host, "[...el('apps').children].filter((tile) => tile.classList.contains('faint')).map((tile) => tile.dataset.name)") as? [String] ?? []
        }
        func eye() async -> [String] {
            await js(host, "[String(el('launcherEye').disabled), el('launcherEye').getAttribute('aria-pressed'), el('launcherEye').title]") as? [String] ?? []
        }
        func launchList() -> [String] {
            var shown: NSMenu?
            host.statusMenu { menu, _ in shown = menu }
            return (shown?.items.first { $0.title == "Launch an ArtCraft app" }?.submenu?.items ?? []).map(\.title)
        }
        func menuOf(_ name: String) async -> [String] {
            _ = await js(host, """
                (() => { const tile = [...el('apps').children].find((one) => one.dataset.name === '\(name)'), box = tile.getBoundingClientRect();
                  el('menu').hidden = true;
                  tile.dispatchEvent(new MouseEvent('contextmenu', {bubbles: true, cancelable: true, clientX: box.left + 8, clientY: box.top + 8}));
                  return true; })()
                """)
            return await js(host, "el('menu').hidden ? [] : [...el('menu').querySelectorAll('button')].map((item) => item.textContent.trim())") as? [String] ?? []
        }
        func choose(_ label: String) async {
            _ = await js(host, "[...el('menu').querySelectorAll('button')].find((item) => item.textContent.trim() === '\(label)').click(); true")
        }
        func idOf(_ name: String) async -> String { await js(host, "model.apps.find((app) => app.key === '\(name)').id") as? String ?? "" }
        host.show()
        let opened = await jsUntil(host, "document.body.dataset.page === 'launcher'", 10)
        let none = await eye()
        try check(ready && opened && none == ["true", "false", "No hidden apps"],
            "with no hidden app the eye beside the gear is closed and can't be pressed: \(none)")

        _ = await js(host, "send('hideApp', {key: 'PhotoCraft'}); true")
        let gone = await tilesBecome(["FilmCraft", "GridCraft"])
        let flags = await js(host, "model.apps.map((app) => app.key + ':' + app.hidden)") as? [String] ?? []
        let closed = await eye()
        try check(gone && flags == ["FilmCraft:false", "GridCraft:false", "PhotoCraft:true"] && closed == ["false", "false", "Show hidden apps"]
            && launchList() == ["FilmCraft", "GridCraft"],
            "a hidden app leaves the Launcher and the menu's launch list, and the eye can show it: \(flags), \(closed), \(launchList())")
        let savedBefore = (storedPrefs(install)?.hiddenApps, storedPrefs(install)?.appOrder)
        _ = await js(host, "el('launcherEye').click(); true")
        let all = await tilesBecome(["FilmCraft", "GridCraft", "PhotoCraft"])
        let fainted = await faint()
        let open = await eye()
        let described = await js(host, "[...el('apps').children].find((tile) => tile.dataset.name === 'PhotoCraft').getAttribute('aria-label')") as? String ?? ""
        try check(all && fainted == ["PhotoCraft"] && open == ["false", "true", "Hide hidden apps again"] && described == "PhotoCraft, hidden"
            && launchList() == ["FilmCraft", "GridCraft"] && storedPrefs(install)?.hiddenApps == savedBefore.0 && storedPrefs(install)?.appOrder == savedBefore.1,
            "the open eye shows the hidden app faintly at its place, and changes nothing saved nor the menu's launch list: \(fainted), \(open), \(described)")

        // A faint tile opens like any other: by a click, which also selects it for its menu, by Return and by a message.
        // Nothing is started here: the app that would open is noted, and the window stays.
        var launched = [String]()
        host.openApp = { app, _ in launched.append(app.deletingPathExtension().lastPathComponent) }
        let faintTip = await js(host, "[...el('apps').children].find((tile) => tile.dataset.name === 'PhotoCraft').title") as? String ?? ""
        _ = await js(host, "[...el('apps').children].find((tile) => tile.dataset.name === 'PhotoCraft').click(); true")
        let chosen = await js(host, "selected.apps === model.apps.find((app) => app.key === 'PhotoCraft').id") as? Bool == true
        let byClick = await waitUntil(10) { launched.count == 1 }
        _ = await js(host, "document.dispatchEvent(new KeyboardEvent('keydown', {key: 'Enter', bubbles: true})); true")
        let byReturn = await waitUntil(10) { launched.count == 2 }
        let hiddenID = await idOf("PhotoCraft")
        _ = await js(host, "send('launch', {id: '\(hiddenID)'}); true")
        let byMessage = await waitUntil(10) { launched.count == 3 }
        try check(chosen && byClick && byReturn && byMessage && launched == ["PhotoCraft", "PhotoCraft", "PhotoCraft"]
            && faintTip.hasSuffix("Click to open. Hidden from the Launcher: right-click and choose Show in Launcher."),
            "a hidden app opens like any other, by a click, by Return and when the page asks for it, and its tile says so: \(chosen), \(launched), \(faintTip)")

        let hiddenMenu = await menuOf("PhotoCraft")
        _ = await js(host, "el('menu').hidden = true; true")
        let shownMenu = await menuOf("GridCraft")
        await choose("Hide from Launcher")
        let both = await waitUntil(10) { storedPrefs(install)?.hiddenApps == ["PhotoCraft", "GridCraft"] }
        let twoFaint = await faint()
        let stillThree = await tiles()
        try check(hiddenMenu.last == "Show in Launcher" && !hiddenMenu.contains("Hide from Launcher") && shownMenu.last == "Hide from Launcher"
            && both && twoFaint == ["GridCraft", "PhotoCraft"] && stillThree == ["FilmCraft", "GridCraft", "PhotoCraft"],
            "a hidden app's menu offers Show in Launcher, and an app hidden while the eye is open stays at its place, faint: \(hiddenMenu), \(shownMenu), \(twoFaint)")
        _ = await menuOf("PhotoCraft")
        await choose("Show in Launcher")
        let back = await waitUntil(10) { storedPrefs(install)?.hiddenApps == ["GridCraft"] }
        let afterShow = await faint()
        let stillOpen = await eye()
        let shownStatus = await statusText(host)
        try check(back && afterShow == ["GridCraft"] && stillOpen[1] == "true" && shownStatus == "PhotoCraft is back in the Launcher."
            && launchList() == ["FilmCraft", "PhotoCraft"],
            "Show in Launcher puts the app back for good, and the eye stays open for the others: \(afterShow), \(stillOpen), \(shownStatus)")

        // No arranging while the eye is open. Closed, the apps shown change places, and the hidden one keeps its own.
        func drag(_ from: String, before to: String) async {
            _ = await js(host, """
                (() => { const tiles = [...el('apps').children], tile = tiles.find((one) => one.dataset.name === '\(from)'),
                  target = tiles.find((one) => one.dataset.name === '\(to)'), a = tile.getBoundingClientRect(), b = target.getBoundingClientRect(),
                  at = {clientX: b.left + b.width * 0.25, clientY: b.top + b.height * 0.5};
                  const event = (type, where) => new PointerEvent(type, {bubbles: true, cancelable: true, pointerId: 7, button: 0, ...where});
                  tile.dispatchEvent(event('pointerdown', {clientX: a.left + a.width / 2, clientY: a.top + a.height / 2}));
                  el('apps').dispatchEvent(event('pointermove', at));
                  el('apps').dispatchEvent(event('pointermove', at));
                  window.dispatchEvent(event('pointerup', at));
                  return true; })()
                """)
        }
        await drag("PhotoCraft", before: "FilmCraft")
        try await Task.sleep(nanoseconds: 400_000_000)
        let unarranged = await tiles()
        try check((storedPrefs(install)?.appOrder ?? []).isEmpty && unarranged == ["FilmCraft", "GridCraft", "PhotoCraft"],
            "while the eye is open the apps can't be arranged")
        _ = await js(host, "el('launcherEye').click(); true")
        _ = await tilesBecome(["FilmCraft", "PhotoCraft"])
        await drag("PhotoCraft", before: "FilmCraft")
        let ordered = await waitUntil(10) { storedPrefs(install)?.appOrder == ["PhotoCraft", "GridCraft", "FilmCraft"] }
        let closedOrder = await tiles()
        _ = await js(host, "el('launcherEye').click(); true")
        let openOrder = await tilesBecome(["PhotoCraft", "GridCraft", "FilmCraft"])
        try check(ordered && closedOrder == ["PhotoCraft", "FilmCraft"] && openOrder && launchList() == ["PhotoCraft", "FilmCraft"],
            "an app moved among those shown leaves the hidden one its place: \(storedPrefs(install)?.appOrder ?? []), \(closedOrder)")
        _ = await js(host, "reset('launcher'); true")
        let reopened = await eye()
        let tucked = await tilesBecome(["PhotoCraft", "FilmCraft"])
        try check(reopened[1] == "false" && tucked,
            "the eye is closed each time the window opens: \(reopened)")

        // Typed letters: the hidden app is found only while the eye is open, and Return opens it.
        _ = await js(host, "el('launcherEye').click(); document.dispatchEvent(new KeyboardEvent('keydown', {key: 'g', bubbles: true})); true")
        let found = await tilesBecome(["GridCraft"])
        _ = await js(host, "document.dispatchEvent(new KeyboardEvent('keydown', {key: 'Enter', bubbles: true})); true")
        let opensFound = await waitUntil(10) { launched.last == "GridCraft" }
        _ = await js(host, "document.dispatchEvent(new KeyboardEvent('keydown', {key: 'Escape', bubbles: true})); el('launcherEye').click(); document.dispatchEvent(new KeyboardEvent('keydown', {key: 'g', bubbles: true})); true")
        let missing = await tilesBecome([])
        let nothing = await js(host, "el('empty').textContent") as? String ?? ""
        _ = await js(host, "document.dispatchEvent(new KeyboardEvent('keydown', {key: 'Escape', bubbles: true})); true")
        try check(found && opensFound && missing && nothing == "No apps match ‘g’. Backspace edits the filter. Escape clears it.",
            "typed letters find a hidden app only while the eye is open, and Return opens it: \(nothing), \(launched)")

        // Every app hidden.
        _ = await js(host, "send('hideApp', {key: 'PhotoCraft'}); send('hideApp', {key: 'FilmCraft'}); true")
        let empty = await tilesBecome([])
        let told = await js(host, "el('empty').hidden ? '' : el('empty').textContent") as? String ?? ""
        let able = await eye()
        try check(empty && told == "All apps are hidden. Click the eye beside Settings to see them." && able[0] == "false" && launchList() == ["All apps are hidden"],
            "with every app hidden the Launcher says how the eye shows them: \(told), \(launchList())")
        _ = await js(host, "send('showApp', {key: 'PhotoCraft'}); send('showApp', {key: 'FilmCraft'}); send('showApp', {key: 'GridCraft'}); true")
        let allBack = await tilesBecome(["PhotoCraft", "GridCraft", "FilmCraft"])
        let off = await eye()
        try check(allBack && off == ["true", "false", "No hidden apps"], "once every hidden app is shown again the eye is closed, with nothing to show: \(off)")
        retire([host])

        // An order 1.36 saved leaves out the apps hidden at the time. Each takes its place after the app before it.
        var stored = storedPrefs(install) ?? Preferences()
        stored.hiddenApps = ["GridCraft"]
        stored.appOrder = ["PhotoCraft", "FilmCraft"]
        try save(stored, at: install.state.appendingPathComponent("preferences.json"))
        let later = try startHost(install)
        _ = await settled(later)
        later.show()
        _ = await jsUntil(later, "document.body.dataset.page === 'launcher'", 10)
        _ = await js(later, "el('launcherEye').click(); true")
        var placed: [String] = []
        let end = Date().addingTimeInterval(10)
        while Date() < end {
            placed = await js(later, names) as? [String] ?? []
            if placed.count == 3 { break }
            try? await Task.sleep(nanoseconds: 50_000_000)
        }
        try check(placed == ["PhotoCraft", "FilmCraft", "GridCraft"],
            "an order saved without the hidden apps gives each its place after the app that usually comes before it: \(placed)")
        _ = await js(later, "send('showApp', {key: 'GridCraft'}); true")
        let kept = await waitUntil(10) { storedPrefs(install)?.hiddenApps == [] }
        try check(kept && storedPrefs(install)?.appOrder == ["PhotoCraft", "FilmCraft", "GridCraft"],
            "Show in Launcher keeps the place that such an order gives the app: \(storedPrefs(install)?.appOrder ?? [])")
        retire([later])
    }

    /// BetterIcon's own updates, from a release source of the checks' own: the note beside the version, the Settings rows,
    /// the dialog, and how an update goes, up to the point where the new version takes this one's place.
    @MainActor static func appUpdateChecks(resources: URL, root: URL) async throws {
        try check(ReleaseVersion("v1.37.0")?.description == "1.37.0" && ReleaseVersion("1.37.0.2")! > ReleaseVersion("1.37.0")!
            && ReleaseVersion("1.37.0") == ReleaseVersion("v1.37.0.0") && ReleaseVersion("v1.37") == nil && ReleaseVersion("mac-1.0.0") == nil,
            "release versions are read from tags, file names and Info.plist")
        let page = """
            <p>BetterIcon 1.37.0 is here.</p><h2>What&#39;s new</h2><ul><li><strong>On the Mac, icons fit.</strong> More.</li>\
            <li><strong>Updates in place.</strong> Click <em>Update available</em> &amp; go.<ul><li>Nested <code>--no-start</code></li></ul></li>\
            <li>The Windows window has a shadow.</li><li>Linux gets the eye. Also Windows.</li></ul><h3>Linux</h3><p>Only Linux things.</p>\
            <h2>Downloads</h2><p>Files</p><script>alert(1)</script><img src="x" onerror="alert(2)">
            """
        let mac = ReleaseNotes.hereFirst(ReleaseNotes.whatsNew(ReleaseNotes.read(page)), here: "mac")
        try check(mac.map(\.text) == ["On the Mac, icons fit. More.", "Updates in place. Click Update available & go.", "Nested --no-start",
            "The Windows window has a shadow.", "Linux gets the eye. Also Windows."] && mac[2].level == 2 && mac[1].runs.first?.bold == true,
            "the notes are what is new, the Mac's points first and another system's part left out: \(mac.map(\.text))")
        let feed = Data("""
            <?xml version="1.0" encoding="UTF-8"?><feed xmlns="http://www.w3.org/2005/Atom"><entry><id>tag:github.com,2008:Repository/1/v1.37.0</id>\
            <content type="html">&lt;h2&gt;What's new&lt;/h2&gt;&lt;ul&gt;&lt;li&gt;One&lt;/li&gt;&lt;/ul&gt;</content></entry>\
            <entry><id>tag:github.com,2008:Repository/1/v1.36.2</id><content type="html">x</content></entry></feed>
            """.utf8)
        let entries = try AtomEntries.read(feed).map { $0.tag + "|" + $0.html }
        try check(entries == ["v1.37.0|<h2>What's new</h2><ul><li>One</li></ul>", "v1.36.2|x"]
            && (try? AtomEntries.read(Data("<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY a \"b\">]><feed xmlns=\"http://www.w3.org/2005/Atom\"/>".utf8))) == nil,
            "GitHub's release feed is read by tag and notes, and one with a document type is not read: \(entries)")
        try check(Preferences.afterDamage.checkForUpdates == false, "after damaged settings the checks stay off until they are turned on")
        // Releases far beyond this one, so the checks hold whatever version is built.
        let running = Bundle(url: resources.deletingLastPathComponent().deletingLastPathComponent())?.infoDictionary?["CFBundleShortVersionString"] as? String ?? ""

        for folder in ["Applications", "Shared"] { try fm.createDirectory(at: root.appendingPathComponent(folder), withIntermediateDirectories: true) }
        let install = try Installation(resources: resources, fixture: root)
        let fake = FakeReleases()
        fake.notesByTag = [("v9.1.0", page), ("v\(running)", "<h2>What's new</h2><ul><li>Old</li></ul>")]
        fake.sumsByFile = [ReleaseFeed.diskImage(ReleaseVersion("9.1.0")!): "0".padding(toLength: 64, withPad: "0", startingAt: 0)]
        var installed: [(URL, String, Data?)] = [], installFailure: Error?
        var opened: [URL] = []
        func host(_ replaces: Bool) throws -> Application {
            let inPlace: ((URL, AppUpdate) async throws -> Void)? = replaces ? { image, update in
                installed.append((image, update.version.description, try? Data(contentsOf: image)))
                if let installFailure { throw installFailure }
            } : nil
            let made = try Application(install, hidden: true, presentWindow: { window in
                window.alphaValue = 0
                window.ignoresMouseEvents = true
                window.orderBack(nil)
            }, openProjectURL: { opened.append($0); return true }, loginItem: .some(nil), releases: .some(fake), updateInPlace: inPlace)
            made.applicationDidFinishLaunching(Notification(name: NSApplication.didFinishLaunchingNotification))
            return made
        }
        let stale = install.state.appendingPathComponent("updates/stale")
        try fm.createDirectory(at: stale, withIntermediateDirectories: true)
        let app = try host(true)
        let cleared = await waitUntil(10) { !fm.fileExists(atPath: stale.path) }
        try check(cleared, "a start with no update under way removes the downloads an earlier one left")
        let ready = await settled(app)
        app.show()
        _ = await js(app, "el('manageTab').click(); true")
        let offered = await jsUntil(app, "!el('updateNote').hidden && document.body.dataset.page === 'manage'", 15)
        let note = await js(app, "[el('updateNote').title, el('updateNote').textContent, el('version').textContent]") as? [String] ?? []
        let rows = await js(app, "[model.settings.updates.on, model.settings.updates.hint, model.settings.updates.version, model.settings.updates.versionHint]") as? [Any] ?? []
        try check(ready && offered && note == ["BetterIcon 9.1.0 is available. Click to see what's new and to update.", "Update available", "Better Icon for ArtCraft version \(running)"]
            && rows.count == 4 && rows[1] as? String == "Look for a newer version when BetterIcon starts and every few hours. Nothing is installed until you choose it. BetterIcon 9.1.0 is available."
            && rows[2] as? String == "BetterIcon 9.1.0" && rows[3] as? String == "You have \(running). See what's new, and update when you like.",
            "a newer release puts Update available beside the version, and the Settings page offers it: \(note), \(rows)")

        func dialog() async -> [String: Any] {
            await js(app, """
                ({ open: el('update').open, heading: el('updateHeading').textContent, since: el('updateSince').textContent,
                   notes: [...el('updateNotes').querySelectorAll('h2, h3, p, li')].map((n) => n.textContent),
                   markup: el('updateNotes').querySelectorAll('script, img').length,
                   now: el('updateNow').hidden ? '' : el('updateNow').textContent, later: el('updateLater').textContent,
                   skip: el('updateSkip').hidden ? '' : el('updateSkip').textContent, message: el('updateMessage').hidden ? '' : el('updateMessage').textContent,
                   working: !el('updateWork').hidden, step: el('updateStep').textContent, focus: document.activeElement.id })
                """) as? [String: Any] ?? [:]
        }
        _ = await js(app, "el('updateNote').click(); true")
        let shown = await jsUntil(app, "el('update').open && el('updateNotes').querySelector('li') !== null", 15)
        let first = await dialog()
        let listed = (first["notes"] as? [String] ?? [])
        try check(shown && first["heading"] as? String == "BetterIcon 9.1.0 is available" && first["since"] as? String == "You have \(running). What's new since your version:"
            && listed.first == "On the Mac, icons fit. More." && !listed.contains("Only Linux things.") && first["markup"] as? Int == 0
            && first["now"] as? String == "Update now" && first["later"] as? String == "Later" && first["skip"] as? String == "Skip this update"
            && first["focus"] as? String == "updateNow",
            "Update available opens what is new since this version, as text, with Update now, Later and Skip this update: \(first)")
        _ = await js(app, "el('updateLater').click(); true")
        let later = await jsUntil(app, "!el('update').open && !el('updateNote').hidden", 10)
        try check(later, "Later closes it, and Update available stays")

        _ = await js(app, "el('updateNote').click(); true")
        _ = await jsUntil(app, "el('update').open", 10)
        _ = await js(app, "el('updateSkip').click(); true")
        let skipped = await jsUntil(app, "!el('update').open && el('updateNote').hidden", 10)
        let skipStatus = await statusText(app)
        let skipRows = await js(app, "[model.settings.updates.hint, model.settings.updates.versionHint]") as? [String] ?? []
        try check(skipped && storedPrefs(install)?.skippedUpdate == "9.1.0" && skipStatus == "Skipped BetterIcon 9.1.0. Settings still offers it."
            && skipRows == ["Look for a newer version when BetterIcon starts and every few hours. Nothing is installed until you choose it. You skipped BetterIcon 9.1.0.",
                "You skipped this one. See what's new, and update when you like."],
            "Skip this update hides Update available, is saved, and Settings still offers the version: \(skipStatus), \(skipRows)")
        _ = await js(app, "el('whatsNew').click(); true")
        _ = await jsUntil(app, "el('update').open", 10)
        let again = await dialog()
        _ = await js(app, "el('updateSkip').click(); true")
        let unskipped = await jsUntil(app, "!el('update').open && !el('updateNote').hidden", 10)
        try check(again["skip"] as? String == "Stop skipping" && again["later"] as? String == "Close" && unskipped && storedPrefs(install)?.skippedUpdate == nil,
            "the version that was skipped opens from Settings with Stop skipping, which offers it again: \(again["skip"] ?? ""), \(again["later"] ?? "")")

        // Update now: the download, then the new version takes this one's place (the checks' own way here).
        let bytes = Data("the disk image".utf8)
        fake.image = bytes
        _ = await js(app, "el('updateNote').click(); true")
        _ = await jsUntil(app, "el('update').open", 10)
        _ = await js(app, "el('updateNow').click(); true")
        let tried = await waitUntil(15) { installed.count == 1 }
        let afterwards = await jsUntil(app, "el('update').open && el('updateWork').hidden", 10)
        let folder = installed.first?.0.deletingLastPathComponent()
        try check(tried && installed[0].1 == "9.1.0" && installed[0].2 == bytes && afterwards && folder.map { !fm.fileExists(atPath: $0.path) } == true
            && installed[0].0.lastPathComponent == "BetterIcon-9.1.0-macOS.dmg",
            "Update now downloads the disk image of the release and hands it on, and the download goes once that is done: \(installed.map(\.0.path))")
        installFailure = Problem("The disk image doesn't hold BetterIcon 9.1.0.")
        _ = await js(app, "el('updateNow').click(); true")
        let failed = await jsUntil(app, "!el('updateMessage').hidden && el('updateWork').hidden", 15)
        let failure = await dialog()
        try check(failed && failure["message"] as? String == "Couldn't install BetterIcon 9.1.0: The disk image doesn't hold BetterIcon 9.1.0. You still have \(running)."
            && failure["focus"] as? String == "updateNow",
            "an update that can't be installed says why, and Update now has the keys again: \(failure["message"] ?? "")")
        installFailure = nil
        fake.failDownload = Unreachable(message: "no answer")
        _ = await js(app, "el('updateNow').click(); true")
        _ = await jsUntil(app, "el('updateMessage').textContent.startsWith('Couldn\\'t download')", 15)
        let unreached = await dialog()
        try check(unreached["message"] as? String == "Couldn't download BetterIcon 9.1.0. Check your connection and try again.",
            "a download that gets no answer asks to check the connection: \(unreached["message"] ?? "")")
        fake.failDownload = nil
        fake.delay = 5_000_000_000
        _ = await js(app, "el('updateNow').click(); true")
        let working = await jsUntil(app, "!el('updateWork').hidden && !el('updateCancel').hidden", 10)
        let during = await dialog()
        _ = await js(app, "el('updateCancel').click(); true")
        let stopped = await jsUntil(app, "el('updateWork').hidden && el('updateMessage').hidden", 4)
        try check(working && (during["step"] as? String ?? "").hasPrefix("Downloading BetterIcon 9.1.0") && stopped && installed.count == 2,
            "Cancel stops the download, and the choices are back with nothing to say: \(during["step"] ?? "")")
        fake.delay = 0

        // The offer changed meanwhile: a newer release, then none.
        fake.latestTag = "9.2.0"
        fake.sumsByFile[ReleaseFeed.diskImage(ReleaseVersion("9.2.0")!)] = String(repeating: "1", count: 64)
        _ = await js(app, "el('updateLater').click(); true")
        _ = await jsUntil(app, "!el('update').open", 10)
        _ = await js(app, "el('updateNote').click(); true")
        let newer = await jsUntil(app, "el('updateHeading').textContent === 'BetterIcon 9.2.0 is available'", 15)
        let newerSaid = await dialog()
        try check(newer && newerSaid["message"] as? String == "BetterIcon 9.2.0 has come out meanwhile, so this now offers that one.",
            "a release that came out meanwhile takes the dialog's place, and it says so: \(newerSaid["message"] ?? "")")
        fake.latestTag = "\(running)"
        _ = await js(app, "el('updateLater').click(); true")
        _ = await jsUntil(app, "!el('update').open", 10)
        _ = await js(app, "el('updateNote').click(); true")
        let goneShown = await jsUntil(app, "el('updateHeading').textContent === 'BetterIcon 9.2.0 is no longer offered'", 15)
        let goneSaid = await dialog()
        _ = await js(app, "el('updateLater').click(); true")
        let noteGone = await jsUntil(app, "!el('update').open && el('updateNote').hidden", 10)
        try check(goneShown && goneSaid["now"] as? String == "" && goneSaid["skip"] as? String == "" && goneSaid["later"] as? String == "Close" && noteGone,
            "a release no longer offered says so, with Close alone, and Update available goes: \(goneSaid)")

        // Not ready yet, and the switch.
        fake.latestTag = "9.3.0"
        _ = await js(app, "send('checkUpdates', {value: false}); true")
        let offStatus = await statusText(app)
        let offRows = await js(app, "[el('checkUpdates').checked, el('updatesHint').textContent, el('updateNote').hidden]") as? [Any] ?? []
        _ = await js(app, "send('checkUpdates', {value: true}); true")
        let notReady = await jsUntil(app, "el('updatesHint').textContent.endsWith(' BetterIcon 9.3.0 is out, but can\\'t be installed yet.')", 15)
        let stillHidden = await js(app, "el('updateNote').hidden") as? Bool == true
        try check(storedPrefs(install)?.checkForUpdates == true && offStatus == "BetterIcon no longer checks for its own updates." && offRows.first as? Bool == false
            && offRows[1] as? String == "Look for a newer version when BetterIcon starts and every few hours. Nothing is installed until you choose it." && notReady && stillHidden,
            "the switch turns the checks off and on, and a release whose files are not all up is not offered: \(offStatus), \(offRows)")

        // Check now, under the switch: GitHub is asked at once, and the status line says what it found.
        let nowRow = await js(app, "[el('checkNowRow').hidden, el('checkNow').disabled, el('checkNow').textContent, el('checkNowHint').textContent, el('checkNowRow').previousElementSibling.id]") as? [Any] ?? []
        fake.latestTag = "\(running)"
        _ = await js(app, "el('checkNow').click(); true")
        let latestSaid = await statusUntil(app, "You have the latest version.", 15)
        fake.failLatest = Unreachable(message: "no answer")
        _ = await js(app, "el('checkNow').click(); true")
        let silentSaid = await statusUntil(app, "GitHub didn't answer. Check your connection and try again.", 15)
        fake.failLatest = nil
        fake.latestTag = "9.1.0"
        _ = await js(app, "el('checkNow').click(); true")
        let foundSaid = await statusUntil(app, "BetterIcon 9.1.0 is available.", 15)
        let nowNoted = await jsUntil(app, "!el('updateNote').hidden", 10)
        try check(nowRow.count == 5 && nowRow[0] as? Bool == false && nowRow[1] as? Bool == false && nowRow[2] as? String == "Check now"
            && nowRow[3] as? String == "Ask GitHub now instead of waiting for the next check." && nowRow[4] as? String == "updatesRow"
            && latestSaid && silentSaid && foundSaid && nowNoted,
            "Check now, under the switch, asks GitHub at once and says on the status line what it found: \(nowRow)")
        // While it asks it says so, and another press asks nothing more. With the checks off it can't be pressed, and says why.
        fake.latestDelay = 3_000_000_000
        fake.asked = 0
        _ = await js(app, "el('checkNow').click(); true")
        let nowWaits = await jsUntil(app, "el('checkNow').textContent === 'Checking…' && !el('checkNow').disabled && el('status').textContent === 'Looking for a newer version of BetterIcon…'", 5)
        _ = await js(app, "el('checkNow').click(); true")
        let nowDone = await jsUntil(app, "el('checkNow').textContent === 'Check now'", 15)
        let questions = fake.asked
        fake.latestDelay = 0
        _ = await js(app, "send('checkUpdates', {value: false}); true")
        let offNow = await jsUntil(app, "el('checkNow').disabled && el('checkNowHint').textContent === 'Turn on Check for BetterIcon updates to use this.'", 10)
        _ = await js(app, "send('checkUpdates', {value: true}); true")
        _ = await jsUntil(app, "!el('updateNote').hidden", 15)
        try check(nowWaits && nowDone && questions == 1 && offNow,
            "while Check now asks it says Checking… and the status line says so, a second press asks nothing more, and with the checks off it can't be pressed and says why: \(questions)")
        // Help beside each gear and at the right of the Settings page's foot: as large as the gears, and it opens the guide.
        let helpPlaced = await js(app, """
            el('launcherSettings').previousElementSibling.id === 'launcherHelp' && el('manageSettings').previousElementSibling.id === 'manageHelp'
              && el('settingsHelp').parentElement.lastElementChild === el('settingsHelp') && el('settingsHelp').parentElement.tagName === 'FOOTER'
              && ['launcherHelp', 'manageHelp', 'settingsHelp'].every((id) => getComputedStyle(el(id)).width === getComputedStyle(el('manageSettings')).width
                && getComputedStyle(el(id).querySelector('svg')).width === getComputedStyle(el('manageSettings').querySelector('svg')).width && el(id).getAttribute('aria-label') === 'Help')
            """) as? Bool == true
        let openedBefore = opened.count
        _ = await js(app, "el('launcherHelp').click(); el('manageHelp').click(); el('settingsHelp').click(); true")
        let helped = await waitUntil(5) { opened.dropFirst(openedBefore).filter { $0 == Application.helpURL }.count == 3 }
        try check(helpPlaced && helped, "Help stands beside the gear in the Launcher and in Manage Icons and at the right of the Settings page's foot, as large as the gears, and opens the guide")
        retire([app])

        // A copy that can't replace itself offers the release's page instead.
        fake.latestTag = "9.1.0"
        let elsewhere = try host(false)
        _ = await settled(elsewhere)
        elsewhere.show()
        _ = await js(elsewhere, "el('manageTab').click(); true")
        _ = await jsUntil(elsewhere, "!el('updateNote').hidden", 15)
        _ = await js(elsewhere, "el('updateNote').click(); true")
        _ = await jsUntil(elsewhere, "el('update').open", 10)
        let page2 = await js(elsewhere, "[el('updateNow').textContent, el('updateMessage').hidden ? '' : el('updateMessage').textContent]") as? [String] ?? []
        _ = await js(elsewhere, "el('updateNow').click(); true")
        let toPage = await jsUntil(elsewhere, "!el('update').open", 10)
        try check(page2 == ["Open download page", "This copy can't replace itself where it is. Keep BetterIcon in a folder you can change, such as Applications, to update it from here."]
            && toPage && opened.last?.absoluteString == "https://example.invalid/releases/tag/v9.1.0",
            "a copy that can't replace itself opens the release's page: \(page2), \(opened.map(\.absoluteString))")
        retire([elsewhere])

        // The start after an update says how it went, once.
        for (to, said) in [("\(running)", "BetterIcon is now version \(running)."), ("9.1.0", "Couldn't install BetterIcon 9.1.0. You still have \(running).")] {
            try UpdateHandover(from: "1.36.0", to: to, old: nil).leave(install.state)
            let next = try host(true)
            let told = await statusUntil(next, said, 15)
            let line = await statusText(next)
            try check(told && !fm.fileExists(atPath: UpdateHandover.path(install.state).path), "the start after an update says how it went: \(line)")
            retire([next])
        }
    }

    /// GitHub's release pages as BetterIcon reads them, served on this computer by the system's Python. What it serves is
    /// in its folder: files/ the downloads, notes/v<version>.html each release's notes, latest the latest version, and slow
    /// how long each piece of a file waits. It prints the port it listens on.
    static let feedServer = """
    import html, http.server, os, sys, time
    root = sys.argv[1]
    def read(name, default=""):
        try:
            with open(os.path.join(root, name)) as f:
                return f.read().strip()
        except OSError:
            return default
    class Answer(http.server.BaseHTTPRequestHandler):
        def do_GET(self):
            if self.path == "/releases/latest":
                self.send_response(302)
                self.send_header("Location", "/releases/tag/v" + read("latest"))
                self.send_header("Content-Length", "0")
                self.end_headers()
                return
            if self.path.startswith("/releases.atom"):
                entries = ""
                for name in sorted(os.listdir(os.path.join(root, "notes")), reverse=True):
                    entries += ("<entry><id>tag:github.com,2008:Repository/1/" + name[:-5] + "</id><content type=\\"html\\">"
                                + html.escape(open(os.path.join(root, "notes", name)).read()) + "</content></entry>")
                body = ('<?xml version="1.0" encoding="UTF-8"?><feed xmlns="http://www.w3.org/2005/Atom">' + entries + "</feed>").encode()
            else:
                try:
                    with open(os.path.join(root, "files") + self.path, "rb") as f:
                        body = f.read()
                except OSError:
                    self.send_error(404)
                    return
            self.send_response(200)
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            for start in range(0, len(body), 1 << 15):
                time.sleep(float(read("slow", "0") or 0))
                try:
                    self.wfile.write(body[start:start + (1 << 15)])
                except OSError:
                    return
        def log_message(self, *args):
            pass
    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Answer)
    server.daemon_threads = True
    print(server.server_address[1], flush=True)
    server.serve_forever()
    """
    /// The real release feed: its answers from a server that answers as GitHub does, an update's download through it, a
    /// download that doesn't match its checksum, and Cancel while the download runs.
    @MainActor static func updateFeedChecks(resources: URL, root: URL) async throws {
        for folder in ["Applications", "Shared"] { try fm.createDirectory(at: root.appendingPathComponent(folder), withIntermediateDirectories: true) }
        let running = Bundle(url: resources.deletingLastPathComponent().deletingLastPathComponent())?.infoDictionary?["CFBundleShortVersionString"] as? String ?? ""
        let served = root.appendingPathComponent("served"), name = ReleaseFeed.diskImage(ReleaseVersion("9.1.0")!)
        func put(_ relative: String, _ data: Data) throws {
            let file = served.appendingPathComponent(relative)
            try fm.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
            try data.write(to: file)
        }
        let image = Data((0..<(1 << 20)).map { _ in UInt8.random(in: 0...255) })
        try put("files/releases/download/v9.1.0/" + name, image)
        try put("files/releases/download/v9.1.0/SHA256SUMS.txt", Data("\(digest(image))  \(name)\n".utf8))
        try put("notes/v9.1.0.html", Data("<h2>What&#39;s new</h2><ul><li><strong>On the Mac, it updates itself.</strong> From its window.</li></ul>".utf8))
        try put("notes/v\(running).html", Data("<h2>What's new</h2><ul><li>Earlier</li></ul>".utf8))
        try put("latest", Data("9.1.0".utf8))
        try put("feed.py", Data(feedServer.utf8))
        let server = Process(), port = Pipe()
        server.executableURL = URL(fileURLWithPath: "/usr/bin/python3")
        server.arguments = [served.appendingPathComponent("feed.py").path, served.path]
        server.standardOutput = port
        server.standardError = FileHandle.nullDevice
        try server.run()
        defer { server.terminate() }
        var said = Data()
        while !said.contains(UInt8(ascii: "\n")) {
            let piece = port.fileHandleForReading.availableData
            if piece.isEmpty { break }
            said.append(piece)
        }
        let address = "http://127.0.0.1:" + String(decoding: said, as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines)
        let feed = try ReleaseFeed(URL(string: address)!)
        let latest = try await feed.latest()
        let sum = try await feed.checksum(latest, of: name)
        let notes = try await feed.notes(after: ReleaseVersion(running)!, upTo: latest)
        try check(latest.description == "9.1.0" && sum == digest(image) && notes.map(\.version.description) == ["9.1.0"]
            && notes.first?.blocks.first?.text == "On the Mac, it updates itself. From its window.",
            "the release feed reads the latest release, its checksum and what is new from pages that answer as GitHub's do: \(latest), \(notes.map(\.version))")

        let install = try Installation(resources: resources, fixture: root)
        var installed: [Data?] = []
        let host = try Application(install, hidden: true, presentWindow: { window in
            window.alphaValue = 0
            window.ignoresMouseEvents = true
            window.orderBack(nil)
        }, loginItem: .some(nil), releases: .some(feed), updateInPlace: { file, _ in installed.append(try? Data(contentsOf: file)) })
        host.applicationDidFinishLaunching(Notification(name: NSApplication.didFinishLaunchingNotification))
        _ = await settled(host)
        host.show()
        _ = await js(host, "el('manageTab').click(); true")
        let offered = await jsUntil(host, "!el('updateNote').hidden", 20)
        _ = await js(host, "el('updateNote').click(); true")
        _ = await jsUntil(host, "el('update').open", 10)
        _ = await js(host, "el('updateNow').click(); true")
        let downloaded = await waitUntil(30) { installed.count == 1 }
        _ = await jsUntil(host, "el('updateWork').hidden", 10)
        try check(offered && downloaded && installed.first == image,
            "Update now downloads the release's disk image through the feed, as published: \(offered), \(installed.count)")

        try put("slow", Data("0.2".utf8))
        _ = await js(host, "el('updateNow').click(); true")
        let working = await jsUntil(host, "!el('updateCancel').hidden && el('updateStep').textContent.startsWith('Downloading BetterIcon 9.1.0: ')", 20)
        _ = await js(host, "el('updateCancel').click(); true")
        let quiet = await jsUntil(host, "el('updateWork').hidden && el('updateMessage').hidden", 6)
        let message = await js(host, "el('updateMessage').textContent") as? String ?? ""
        try check(working && quiet && installed.count == 1,
            "Cancel while the disk image downloads stops it, and the choices are back with nothing to say: \(working), \(message)")

        try put("slow", Data("0".utf8))
        try put("files/releases/download/v9.1.0/" + name, Data("another disk image".utf8))
        _ = await js(host, "el('updateNow').click(); true")
        _ = await jsUntil(host, "!el('updateMessage').hidden", 20)
        let refused = await js(host, "el('updateMessage').textContent") as? String ?? ""
        try check(refused == "Couldn't download BetterIcon 9.1.0. The file doesn't match the checksum published with it." && installed.count == 1,
            "a disk image that doesn't match the published checksum is not used: \(refused)")
        _ = await js(host, "el('updateLater').click(); true")
        retire([host])
    }
    /// The update in place with a real disk image: the new version is checked and copied beside this one, the two change
    /// places, and the new one opens once the old one has ended. Done with copies in a folder of the checks' own.
    @MainActor static func updateInPlaceChecks(resources: URL, root: URL) async throws {
        let built = resources.deletingLastPathComponent().deletingLastPathComponent()
        let identifier = Bundle(url: built)?.bundleIdentifier ?? "com.omegadarling.bettericon"
        let apps = root.appendingPathComponent("Apps"), newer = root.appendingPathComponent("newer"), work = root.appendingPathComponent("work")
        for folder in [apps, newer, work] { try fm.createDirectory(at: folder, withIntermediateDirectories: true) }
        let running = apps.appendingPathComponent("BetterIcon.app"), next = newer.appendingPathComponent("BetterIcon.app")
        try check(run("/usr/bin/ditto", [built.path, running.path]) == 0 && run("/usr/bin/ditto", [built.path, next.path]) == 0, "copy the built app twice")
        try check(run("/usr/libexec/PlistBuddy", ["-c", "Set :CFBundleShortVersionString 1.37.0", next.appendingPathComponent("Contents/Info.plist").path]) == 0
            && run("/usr/bin/codesign", ["--force", "--sign", "-", "--timestamp=none", next.path]) == 0, "make a newer version of it")
        let image = root.appendingPathComponent("BetterIcon-1.37.0-macOS.dmg")
        try check(run("/usr/bin/hdiutil", ["create", "-quiet", "-volname", "BetterIcon", "-fs", "HFS+", "-format", "UDZO", "-srcfolder", newer.path, image.path]) == 0,
            "put it on a disk image as a release does")
        try check(UpdateInPlace.replaceable(running) && !UpdateInPlace.replaceable(URL(fileURLWithPath: "/Volumes/BetterIcon/BetterIcon.app"))
            && !UpdateInPlace.replaceable(URL(fileURLWithPath: "/private/var/folders/x/AppTranslocation/y/d/BetterIcon.app")),
            "a copy in a folder it may change can replace itself, one on a disk image or that macOS runs from elsewhere can't")
        var refused = ""
        do { _ = try UpdateInPlace.stage(image, version: ReleaseVersion("1.38.0")!, beside: running, in: work, identifier: identifier) } catch { refused = error.localizedDescription }
        let picky = root.appendingPathComponent("picky"), pickyImage = root.appendingPathComponent("picky.dmg")
        try fm.createDirectory(at: picky, withIntermediateDirectories: true)
        try check(run("/usr/bin/ditto", [next.path, picky.appendingPathComponent("BetterIcon.app").path]) == 0
            && run("/usr/libexec/PlistBuddy", ["-c", "Set :LSMinimumSystemVersion 99.0", picky.appendingPathComponent("BetterIcon.app/Contents/Info.plist").path]) == 0
            && run("/usr/bin/codesign", ["--force", "--sign", "-", "--timestamp=none", picky.appendingPathComponent("BetterIcon.app").path]) == 0
            && run("/usr/bin/hdiutil", ["create", "-quiet", "-volname", "BetterIcon", "-fs", "HFS+", "-format", "UDZO", "-srcfolder", picky.path, pickyImage.path]) == 0,
            "make a version that needs a later macOS")
        var tooNew = ""
        do { _ = try UpdateInPlace.stage(pickyImage, version: ReleaseVersion("1.37.0")!, beside: running, in: work, identifier: identifier) } catch { tooNew = error.localizedDescription }
        let besideAfter = try fm.contentsOfDirectory(atPath: apps.path)
        try check(tooNew == "BetterIcon 1.37.0 needs macOS 99.0 or later." && besideAfter == ["BetterIcon.app"],
            "a version that this Mac can't run is refused before anything changes: \(tooNew), \(besideAfter)")
        let staged = try UpdateInPlace.stage(image, version: ReleaseVersion("1.37.0")!, beside: running, in: work, identifier: identifier)
        let stagedVersion = NSDictionary(contentsOf: staged.appendingPathComponent("Contents/Info.plist"))?["CFBundleShortVersionString"] as? String
        try check(refused == "The disk image doesn't hold BetterIcon 1.38.0." && stagedVersion == "1.37.0" && staged.lastPathComponent.hasPrefix(".BetterIcon-1.37.0-")
            && staged.deletingLastPathComponent().standardizedFileURL.path == apps.standardizedFileURL.path,
            "the disk image's app is checked for its version and copied, hidden, beside the running one: \(refused), \(stagedVersion ?? "none"), \(staged.path)")
        let old = try UpdateInPlace.exchange(running, with: staged)
        let now = NSDictionary(contentsOf: running.appendingPathComponent("Contents/Info.plist"))?["CFBundleShortVersionString"] as? String
        try check(now == "1.37.0" && fm.fileExists(atPath: old.path) && old.lastPathComponent.hasPrefix(".BetterIcon-old-") && !fm.fileExists(atPath: staged.path),
            "the two change places: the new version under the app's own name, and the old one set aside")

        // What the old version leaves for the new one, which takes it at its start: run here as itself, because the
        // copy of BetterIcon that this Mac runs keeps Launch Services from opening another.
        let fixture = root.appendingPathComponent("fixture")
        for folder in ["Applications", "Shared", "State"] { try fm.createDirectory(at: fixture.appendingPathComponent(folder), withIntermediateDirectories: true) }
        try UpdateHandover(from: "1.36.2", to: "1.37.0", old: old.path).leave(fixture.appendingPathComponent("State"))
        let handover = UpdateHandover.path(fixture.appendingPathComponent("State"))
        let new = Process()
        new.executableURL = running.appendingPathComponent("Contents/MacOS/BetterIcon")
        new.arguments = ["--fixture", fixture.path, "--menu-bar-only"]
        new.standardOutput = FileHandle.nullDevice
        new.standardError = FileHandle.nullDevice
        try new.run()
        let took = await waitUntil(40) { !fm.fileExists(atPath: handover.path) && !fm.fileExists(atPath: old.path) }
        new.terminate()
        _ = await waitUntil(10) { !new.isRunning }
        try check(took, "the new version takes what the old one left at its start, and removes the copy set aside: \(fm.fileExists(atPath: handover.path)), \(fm.fileExists(atPath: old.path))")

        // The new version opens once the old one has ended, with the arguments it is given. A stand-in of its own name
        // shows it: it notes them, and stays a while. The process waited for is not this one's child, as the old version
        // is not the new one's: a child that ended stays until its parent takes its end.
        let stand = root.appendingPathComponent("Apps (old)/Stand-in.app"), noted = root.appendingPathComponent("opened.txt")
        try fm.createDirectory(at: stand.appendingPathComponent("Contents/MacOS"), withIntermediateDirectories: true)
        let script = stand.appendingPathComponent("Contents/MacOS/stand-in")
        try Data("#!/bin/sh\nprintf '%s\\n' \"$@\" > '\(noted.path)'\n/bin/sleep 30\n".utf8).write(to: script)
        try fm.setAttributes([.posixPermissions: 0o755], ofItemAtPath: script.path)
        try PropertyListSerialization.data(fromPropertyList: [
            "CFBundleIdentifier": "local.bettericon.reopen-check", "CFBundleName": "Stand-in", "CFBundlePackageType": "APPL",
            "CFBundleExecutable": "stand-in", "LSUIElement": true,
        ], format: .xml, options: 0).write(to: stand.appendingPathComponent("Contents/Info.plist"))
        try check(run("/usr/bin/codesign", ["-fs", "-", stand.path]) == 0, "sign the stand-in")
        let waiting = Process(), told = Pipe()
        waiting.executableURL = URL(fileURLWithPath: "/bin/sh")
        waiting.arguments = ["-c", "/bin/sleep 2 > /dev/null 2>&1 & echo $!"]
        waiting.standardOutput = told
        try waiting.run()
        waiting.waitUntilExit()
        let away = Int32(String(decoding: told.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines)) ?? 0
        try UpdateInPlace.reopen(stand, after: away, arguments: ["--fixture", "a folder with spaces", "--menu-bar-only"])
        let early = fm.fileExists(atPath: noted.path)
        let opened = await waitUntil(30) { fm.fileExists(atPath: noted.path) }
        try? await Task.sleep(nanoseconds: 300_000_000)
        let given = (try? String(contentsOf: noted, encoding: .utf8)) ?? ""
        _ = try? run("/usr/bin/pkill", ["-f", "Stand-in.app/Contents/MacOS/stand-in"])
        try check(away > 0 && !early && opened && given == "--fixture\na folder with spaces\n--menu-bar-only\n",
            "the new version opens once the old one has ended, with the arguments it is given: \(away), \(early), \(opened), \(given.debugDescription)")
    }

    /// Hiding apps from the Launcher, arranging them by dragging, the Settings rows for both, and the one size of the two
    /// Settings gears.
    @MainActor static func launcherChoiceChecks(resources: URL, root: URL) async throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        let user = root.appendingPathComponent("Applications")
        for folder in [user, root.appendingPathComponent("Shared")] { try fm.createDirectory(at: folder, withIntermediateDirectories: true) }
        for name in ["FilmCraft", "GridCraft", "PhotoCraft"] {
            _ = try fixtureApp(user, name, id: "local.bettericon.choices." + name.lowercased(), icon: icon)
        }
        let install = try Installation(resources: resources, fixture: root)
        let host = try startHost(install)
        let ready = await settled(host)
        func at(_ page: String, _ seconds: Double = 10) async -> Bool {
            await jsUntil(host, "document.body.dataset.page === '\(page)'", seconds)
        }
        let names = "[...el('apps').children].map((tile) => tile.dataset.name)"
        func tiles() async -> [String] { await js(host, names) as? [String] ?? [] }
        func tilesBecome(_ wanted: [String]) async -> Bool {
            let end = Date().addingTimeInterval(10)
            while Date() < end {
                if await tiles() == wanted { return true }
                try? await Task.sleep(nanoseconds: 50_000_000)
            }
            return false
        }
        func launchList() -> [String] {
            var shown: NSMenu?
            host.statusMenu { menu, _ in shown = menu }
            return (shown?.items.first { $0.title == "Launch an ArtCraft app" }?.submenu?.items ?? []).map(\.title)
        }
        func menuOf(_ grid: String, _ index: Int) async -> [String] {
            _ = await js(host, """
                (() => { const tile = el('\(grid)').children[\(index)], box = tile.getBoundingClientRect();
                  el('menu').hidden = true;
                  tile.dispatchEvent(new MouseEvent('contextmenu', {bubbles: true, cancelable: true, clientX: box.left + 8, clientY: box.top + 8}));
                  return true; })()
                """)
            return await js(host, "el('menu').hidden ? [] : [...el('menu').querySelectorAll('button')].map((item) => item.textContent.trim())") as? [String] ?? []
        }
        // Press the tile at an index, carry it to a point of the first tile's box, and let go.
        func drag(_ source: Int, _ x: Double, _ y: Double) async -> [Bool] {
            await js(host, """
                (() => { const tiles = el('apps').children, tile = tiles[\(source)], from = tile.getBoundingClientRect(),
                  to = tiles[0].getBoundingClientRect(), at = {clientX: to.left + to.width * \(x), clientY: to.top + to.height * \(y)};
                  const event = (type, where) => new PointerEvent(type, {bubbles: true, cancelable: true, pointerId: 7, button: 0, ...where});
                  tile.dispatchEvent(event('pointerdown', {clientX: from.left + from.width / 2, clientY: from.top + from.height / 2}));
                  el('apps').dispatchEvent(event('pointermove', at));
                  el('apps').dispatchEvent(event('pointermove', at));
                  const marked = !el('dropMark').hidden, pressed = tile.classList.contains('pressed');
                  window.dispatchEvent(event('pointerup', at));
                  return [marked, pressed, !el('dropMark').hidden]; })()
                """) as? [Bool] ?? []
        }
        host.show()
        let opened = await at("launcher")
        let usual = await tiles()
        try check(ready && opened && usual == ["FilmCraft", "GridCraft", "PhotoCraft"], "the fixture's three apps are in the Launcher in their usual order: \(usual)")
        let labels = await menuOf("apps", 2)
        _ = await js(host, "[...el('menu').querySelectorAll('button')].find((item) => item.textContent.trim() === 'Hide from Launcher').click(); true")
        let hidden = await tilesBecome(["FilmCraft", "GridCraft"])
        let hiddenStatus = await statusText(host)
        try check(
            labels == ["Choose icon…", "Restore ArtCraft default", "Hide from Launcher"] && hidden && storedPrefs(install)?.hiddenApps == ["PhotoCraft"]
                && launchList() == ["FilmCraft", "GridCraft"] && hiddenStatus == "PhotoCraft is hidden from the Launcher. The eye beside Settings still shows it.",
            "Hide from Launcher in an app's menu takes it off the Launcher and the menu's launch list, and is saved: \(labels), \(launchList()), \(hiddenStatus)")
        _ = await js(host, "el('manageTab').click(); true")
        let atManage = await at("manage")
        let preview = await menuOf("preview", 0)
        _ = await js(host, "el('menu').hidden = true; el('launcherTab').click(); true")
        let backAtLauncher = await at("launcher")
        try check(atManage && !preview.isEmpty && !preview.contains("Hide from Launcher") && backAtLauncher,
            "the menu of an icon in a pack's preview does not offer to hide the app: \(preview)")

        _ = await js(host, "el('launcherSettings').click(); true")
        let onPage = await at("settings")
        let noList = await js(host, """
            !el('launcherSettingsGroup').hidden && el('devBuildsRow').hidden && !el('orderRow').hidden
              && ['hiddenRow', 'hiddenApps', 'showAllApps', 'hiddenHint'].every((id) => document.getElementById(id) === null)
            """) as? Bool == true
        try check(onPage && noList, "the Settings page has no row or list of hidden apps: the Launcher's eye shows them")
        _ = await js(host, "send('showApp', {key: 'PhotoCraft'}); true")
        let back = await tilesBecome(usual)
        let backStatus = await js(host, "el('settingsStatus').textContent") as? String ?? ""
        let pageStays = await js(host, "document.body.dataset.page === 'settings'") as? Bool == true
        try check(back && pageStays && backStatus == "PhotoCraft is back in the Launcher." && storedPrefs(install)?.hiddenApps == [] && launchList() == usual,
            "showing the app puts it back at its usual place, with the Settings page still open: \(backStatus)")
        let usualOrder = await js(host, "el('resetOrder').disabled && el('orderHint').textContent === 'Drag an app in the Launcher to put the apps in your own order.'") as? Bool == true
        _ = await js(host, "el('settingsBack').click(); true")
        _ = await at("launcher")

        // A drag: the last app let go on the left half of the first goes in front of it.
        let moved = ["PhotoCraft", "FilmCraft", "GridCraft"]
        let carried = await drag(2, 0.25, 0.5)
        let dropped = await tilesBecome(moved)
        let orderStatus = await statusText(host)
        try check(
            carried == [true, true, false] && dropped && storedPrefs(install)?.appOrder == moved && launchList() == moved
                && orderStatus == "The Launcher keeps your order. Settings resets it.",
            "an app dragged in front of the first is first in the Launcher and in the menu's launch list, with a mark where it would go while it is carried: \(carried), \(launchList()), \(orderStatus)")
        // An order that names only some of the apps, as one saved before an app was installed. The page always sends
        // every app it shows, so the order is set here, and the apps are read again.
        host.prefs.appOrder = ["GridCraft"]
        _ = await js(host, "send('refreshApps'); true")
        let partial = await tilesBecome(["GridCraft", "FilmCraft", "PhotoCraft"])
        try check(partial, "an app the order does not name follows those it names, in its usual place")
        _ = await js(host, "send('orderApps', {keys: ['PhotoCraft', 'FilmCraft', 'GridCraft']}); true")
        _ = await tilesBecome(moved)
        _ = await js(host, "prefix = 'P'; true")
        _ = await drag(2, 0.25, 0.5)
        _ = await js(host, "prefix = ''; true")
        try await Task.sleep(nanoseconds: 300_000_000)
        let unmoved = await tiles()
        let markGone = await js(host, "el('dropMark').hidden") as? Bool == true
        try check(unmoved == moved && storedPrefs(install)?.appOrder == moved && markGone,
            "while a typed filter narrows the Launcher its apps cannot be arranged: \(unmoved)")
        _ = await js(host, "el('launcherSettings').click(); true")
        _ = await at("settings")
        let yours = await js(host, "!el('resetOrder').disabled && el('orderHint').textContent === 'The Launcher shows the apps in the order you gave them.'") as? Bool == true
        _ = await js(host, "el('resetOrder').click(); true")
        let reset = await tilesBecome(usual)
        let resetTold = await js(host, "el('resetOrder').disabled && el('settingsStatus').textContent === \"The Launcher's apps are back in their usual order.\"") as? Bool == true
        try check(usualOrder && yours && reset && resetTold && storedPrefs(install)?.appOrder == [] && launchList() == usual,
            "Reset on the Settings page puts the apps back in their usual order, and is offered only while they are in the user's")
        _ = await js(host, "el('settingsBack').click(); true")
        _ = await at("launcher")

        // Both gears: one size, and equally far from the window's lower right corner.
        let corner = "((id) => { const box = el(id).getBoundingClientRect(); return [Math.round(box.width), Math.round(box.height), Math.round(innerWidth - box.right), Math.round(innerHeight - box.bottom)]; })"
        let atLauncher = await js(host, corner + "('launcherSettings')") as? [Int] ?? []
        _ = await js(host, "el('manageTab').click(); true")
        _ = await at("manage")
        let atManageGear = await js(host, corner + "('manageSettings')") as? [Int] ?? []
        try check(atLauncher.count == 4 && atLauncher == atManageGear && atLauncher[0] == atLauncher[1] && atLauncher[0] >= 36,
            "the Launcher's Settings gear is as large as the one in Manage Icons and as far from the window's corner: \(atLauncher), \(atManageGear)")
        retire([host])
    }
    /// An Apple event that opens or reopens an app, with an optional keyAEPropData value such as a login item launch.
    /// A key pressed and let go in an app's window, as AppKit delivers it.
    /// With `repeats` it is held down, and AppKit sends it again that often.
    @MainActor static func press(
        _ host: Application, _ characters: String, _ code: UInt16, _ flags: NSEvent.ModifierFlags = [], repeats: Int = 0
    ) async {
        host.window.makeFirstResponder(host.web)
        for n in 0...(repeats + 1) {
            guard let event = NSEvent.keyEvent(
                with: n > repeats ? .keyUp : .keyDown, location: .zero, modifierFlags: flags,
                timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: host.window.windowNumber, context: nil,
                characters: characters, charactersIgnoringModifiers: characters, isARepeat: (1...max(1, repeats)).contains(n) && repeats > 0,
                keyCode: code)
            else { continue }
            host.window.sendEvent(event)
            if repeats > 0 { try? await Task.sleep(nanoseconds: 120_000_000) }
        }
        try? await Task.sleep(nanoseconds: 200_000_000)
    }
    /// The left button pressed, moved or let go over an element, as AppKit delivers it: `along` from its left edge, 0 to 1, and
    /// `by` points further.
    @MainActor static func mouse(_ host: Application, _ kind: NSEvent.EventType, _ element: String, along: String = "0.5", by: Double = 0) async {
        let place = "(() => { const r = \(element).getBoundingClientRect(); return [r.left + r.width * (\(along)) + \(by), r.top + r.height / 2]; })()"
        guard let at = await js(host, place) as? [Double], let web = host.web,
            let event = NSEvent.mouseEvent(
                with: kind, location: web.convert(NSPoint(x: at[0].rounded(), y: at[1].rounded()), to: nil), modifierFlags: [],
                timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: host.window.windowNumber, context: nil, eventNumber: 0,
                clickCount: 1, pressure: kind == .leftMouseUp ? 0 : 1)
        else { return }
        // Straight to the page: the window is kept off the screen, and AppKit hands it no clicks.
        switch kind {
        case .leftMouseDown: web.mouseDown(with: event)
        case .leftMouseDragged: web.mouseDragged(with: event)
        default: web.mouseUp(with: event)
        }
        try? await Task.sleep(nanoseconds: 80_000_000)
    }
    /// What keys do on the page: Return and Space belong to the button that has the focus, Return in the pack editor saves,
    /// and the keyboard's menu is the pointer's. The keys are AppKit's, since WebKit treats them differently from events a
    /// script makes.
    @MainActor static func pageKeyChecks(resources: URL, root: URL) async throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        let user = root.appendingPathComponent("Applications")
        for folder in [user, root.appendingPathComponent("Shared")] { try fm.createDirectory(at: folder, withIntermediateDirectories: true) }
        for name in ["FilmCraft", "GridCraft", "PhotoCraft"] {
            _ = try fixtureApp(user, name, id: "local.bettericon.keys." + name.lowercased(), icon: icon)
        }
        var install = try Installation(resources: resources, fixture: root)
        // A new installation, so the window offers the packs. Nothing is downloaded.
        var host = try startHost(install, acquire: { _ in throw Problem("no download expected") })
        defer { retire([host]) }
        let returnKey: UInt16 = 36, space: UInt16 = 49, escape: UInt16 = 53, down: UInt16 = 125, f10: UInt16 = 109
        func text(_ source: String) async -> String { await js(host, source) as? String ?? "?" }
        // Each request the page sends is noted. One that opens an app ends there.
        func noted() async {
            _ = await js(host, """
                (() => { if (window.heldHandler) return true;
                  const handler = window.heldHandler = window.webkit.messageHandlers.betterIcon, real = handler.postMessage.bind(handler);
                  window.asked = []; window.pageErrors = []; addEventListener('error', (e) => pageErrors.push(e.message));
                  Object.defineProperty(handler, 'postMessage', {value: (m) => { asked.push(m.action); if (m.action !== 'launch' && !window.onlyNoted) real(m); }});
                  return true; })()
                """)
        }
        func asked() async -> String { await text("asked.splice(0).join(',')") }
        func menu() async -> [String] {
            await js(host, "el('menu').hidden ? [] : [...el('menu').querySelectorAll('button')].map((item) => item.textContent.trim())") as? [String] ?? []
        }
        func type(_ letters: String) async {
            for letter in letters { await press(host, String(letter), letter == "p" ? 35 : 4) }
        }

        _ = await jsUntil(host, "!el('offer').hidden && model.apps.length === 3 && !working")
        host.show()
        host.window.setFrame(NSRect(origin: host.window.frame.origin, size: PopupTab.launcher.minimum), display: true)
        _ = await jsUntil(host, "innerWidth === 300 && innerHeight === 260 && page === 'launcher'", 10)
        await noted()
        let whole = await text("""
            ['offerChoose', 'offerSlimLater'].map((id) => { const b = el(id), r = b.getBoundingClientRect();
              return b.textContent + ' ' + (r.width > 20 && b.scrollWidth <= b.clientWidth && r.left >= 0 && r.right <= innerWidth); }).join(', ')
            """)
        try check(whole == "Get icon packs… true, Not now true", "a small Launcher shows both answers of the download offer whole: \(whole)")
        _ = await js(host, "el('apps').focus(); true")
        await type("ph")
        let foot = await text("""
            (() => { const f = el('filter').getBoundingClientRect(), g = el('launcherSettings').getBoundingClientRect(), a = el('apps').getBoundingClientRect();
              return [prefix, el('filter').textContent, getComputedStyle(el('filter').lastChild).display, el('launcherShortcut').hidden, Math.abs(f.left - a.left) < 1 && f.right <= g.left && f.bottom <= innerHeight && f.height > 10].join('|'); })()
            """)
        try check(
            foot == "ph|Apps starting with ‘ph’ · Escape shows all|none|true|true",
            "the Launcher's foot shows the letters that were typed in the shortcut's place, and how to clear them where there is room: \(foot)")
        _ = await js(host, "asked.length = 0; el('offerSlimLater').focus(); true")
        await press(host, "\r", returnKey)
        let gone = await jsUntil(host, "el('offer').hidden", 10)
        let first = await asked(), after = await text("[prefix, document.activeElement.id].join('|')")
        try check(
            gone && first == "skipPacks" && after == "ph|apps" && storedPrefs(install)?.offerPacks != true,
            "Return on the offer's Not now answers the offer and opens no app, and the keys then go on in the Launcher: \(first), \(after)")
        await press(host, "\r", returnKey)
        let opened = await asked()
        try check(opened == "launch", "Return opens the app a typed filter has made ready: \(opened)")
        // The larger offer again, as before it was answered.
        host.window.setFrame(NSRect(origin: host.window.frame.origin, size: NSSize(width: 700, height: 560)), display: true)
        _ = await jsUntil(host, "innerWidth === 700", 10)
        _ = await js(host, """
            (() => { const group = (count) => ({count, bytes: count * 1e6, known: true});
              model.downloadOffer = {apps: group(1), files: group(1), both: group(2)}; offer(model.downloadOffer); asked.length = 0; el('offerLater').focus(); return true; })()
            """)
        await press(host, " ", space)
        let spaced = await asked(), kept = await text("prefix")
        _ = await js(host, "offer(null, null); offer(model.downloadOffer); el('offerLater').focus(); true")
        await press(host, "\r", returnKey, repeats: 4)
        let held = await asked()
        try check(held == "skipPacks", "Return held down on the offer's Not now answers the offer once and opens no app: \(held)")
        try check(spaced == "skipPacks" && kept == "ph", "Space on the offer's Not now presses it and leaves the typed letters alone: \(spaced), \(kept)")
        _ = await js(host, "offer(null, null); el('apps').focus(); true")

        await press(host, "\u{F70D}", f10, [.shift, .function])
        let byKey = await menu()
        await press(host, "\u{1B}", escape)
        let back = await text("[el('menu').hidden, document.activeElement.id, prefix].join('|')")
        _ = await js(host, """
            (() => { const box = el('apps').children[0].getBoundingClientRect();
              el('apps').children[0].dispatchEvent(new MouseEvent('contextmenu', {bubbles: true, cancelable: true, clientX: box.left + 8, clientY: box.top + 8})); return true; })()
            """)
        let byPointer = await menu()
        _ = await js(host, "closeMenu(); true")
        try check(
            byKey == ["Choose icon…", "Restore ArtCraft default", "Hide from Launcher"] && byPointer == byKey && back == "true|apps|ph",
            "the keyboard's menu on an app offers what a right-click offers, and Escape gives the keys back to the Launcher: \(byKey), \(byPointer), \(back)")
        // What macOS does for Control-Return, from macOS 15.
        try? await Task.sleep(nanoseconds: 600_000_000)
        let ask = Selector(("showContextMenuForSelection:")), known = host.web.responds(to: ask)
        if known { _ = host.web.perform(ask, with: nil) } else {
            _ = await js(host, "el('apps').dispatchEvent(new MouseEvent('contextmenu', {bubbles: true, cancelable: true})); true")
        }
        _ = await jsUntil(host, "!el('menu').hidden", 5)
        let bySystem = await menu()
        _ = await js(host, "closeMenu(); true")
        try check(bySystem == byKey, "the system's own key for a menu opens that of the app the keys act on (\(known ? "asked as macOS does" : "by script")): \(bySystem)")
        await press(host, "\u{1B}", escape)
        _ = await js(host, "el('launcherShortcut').focus(); true")
        await type("ph")
        let went = await text("[prefix, document.activeElement.id].join('|')")
        await press(host, "\u{1B}", escape)
        let returned = await text("[prefix, document.activeElement.id, el('launcherShortcut').hidden].join('|')")
        try check(
            went == "ph|apps" && returned == "|apps|false",
            "what is typed on another control of the Launcher filters the apps and takes the keys there: \(went), \(returned)")
        _ = await js(host, """
            (() => { window.realModel = model;
              update({...model, apps: ['PdfCraft', 'PhotoCraft'].map((name, n) => ({...model.apps[0], id: 'test' + n, key: name, name}))}); el('apps').focus(); return true; })()
            """)
        let active = "(() => { const id = el('apps').getAttribute('aria-activedescendant'); return id + '|' + document.getElementById(id)?.dataset.name; })()"
        await press(host, "p", 35)
        let one = await text(active)
        await press(host, "h", 4)
        let two = await text(active)
        _ = await js(host, "grids(); true")
        let drawnAgain = await text(active)
        await press(host, "\u{1B}", escape)
        _ = await js(host, "update(realModel); true")
        try check(
            one.hasSuffix("|PdfCraft") && two.hasSuffix("|PhotoCraft") && one.split(separator: "|")[0] != two.split(separator: "|")[0] && drawnAgain == two,
            "assistive technology is told of another app as its name is typed, and of none when the Launcher is only drawn again: \(one), \(two), \(drawnAgain)")

        let earlier = await text("pageErrors.join(' | ')"), alerts = host.alertsShown
        retire([host])

        // The pack editor, in an installation that has a pack of one icon.
        install = try emptyFixture(resources, root, "editor")
        let art = try paint(root.appendingPathComponent("PhotoCraft art.png"), .systemTeal)
        let base = try PackLibrary(install.state.appendingPathComponent("Packs")).store(
            name: "Base", author: "Somebody", files: ["PhotoCraft": art])
        _ = try updatePreferences(install.state) { $0.selected = base }
        host = try startHost(install, acquire: { _ in throw Problem("no download expected") })
        _ = await settled(host)
        host.show(tab: .manage)
        _ = await jsUntil(host, "document.body.dataset.page === 'manage'", 10)
        await noted()
        let single = await text("el('detail').textContent")
        // A pack that arrives draws the page again.
        _ = await js(host, "el('exact').focus(); true")
        await press(host, "1", 18)
        _ = await js(host, "update({...model, prefs: {...model.prefs}}); true")
        await press(host, "2", 19)
        _ = await js(host, "update({...model, prefs: {...model.prefs}}); true")
        await press(host, "8", 28)
        let typedSize = await text("el('exact').value")
        await press(host, "\u{1B}", escape)
        try check(typedSize == "128", "a size that is typed while the page is drawn again stays as it is typed: \(typedSize)")
        let drawAgain = "update({...model, prefs: {...model.prefs, size: 48}}); true"
        _ = await js(host, drawAgain)
        await mouse(host, .leftMouseDown, "el('slider')", along: "24 / (model.maxSize - 24)")
        for step in [4.0, 8, 12] { await mouse(host, .leftMouseDragged, "el('slider')", along: "24 / (model.maxSize - 24)", by: step) }
        let dragged = await js(host, "model.prefs.size") as? Int ?? 0
        _ = await js(host, drawAgain)
        await mouse(host, .leftMouseUp, "el('slider')", along: "24 / (model.maxSize - 24)", by: 12)
        let slid = await waitUntil(8) { storedPrefs(install)?.size == dragged }
        try check(
            dragged > 48 && slid,
            "a size chosen with the slider while the page is drawn again is saved as it was chosen: \(dragged), \(storedPrefs(install)?.size ?? 0)")
        _ = await js(host, "send('size', {value: 48}); true")
        _ = await jsUntil(host, "el('exact').value === '48'", 10)
        // A pack's arrival between a press and its release. What the buttons ask for is only noted.
        _ = await js(host, "window.onlyNoted = true; asked.length = 0; true")
        var works = [String: String]()
        for (element, effect) in [
            ("el('apply')", "asked.splice(0).join(',')"), ("el('applyFiles')", "asked.splice(0).join(',')"), ("el('appearance')", "asked.splice(0).join(',')"),
            ("el('packs').firstChild", "el('packOptions').hidden ? 'nothing' : 'open'"), ("el('filePacks').firstChild", "el('packOptions').hidden ? 'nothing' : 'open'"),
        ] {
            await mouse(host, .leftMouseDown, element)
            _ = await js(host, "update({...model}); true")
            await mouse(host, .leftMouseUp, element)
            works[element] = await text(effect)
            _ = await js(host, "closePackPicker(); asked.length = 0; true")
        }
        _ = await js(host, "window.onlyNoted = false; true")
        try check(
            works == ["el('apply')": "review", "el('applyFiles')": "reviewFiles", "el('appearance')": "appearance", "el('packs').firstChild": "open", "el('filePacks').firstChild": "open"],
            "every button that is pressed while the page is drawn again still does its work: \(works)")
        _ = await js(host, "send('editor', {mode: 'customize', group: 'apps'}); true")
        let editing = await jsUntil(host, "el('editor').open && document.activeElement === el('packName')", 10)
        _ = await js(host, "el('packName').value = ''; asked.length = 0; true")
        await press(host, "\r", returnKey)
        let told = await jsUntil(host, "el('editorError').textContent.length > 0 && !working", 20)
        let refused = await text("[el('editor').open, el('file-PhotoCraft').textContent, document.activeElement.id, asked.splice(0).join(',')].join('|')")
        try check(
            editing && told && refused == "true|PhotoCraft.png|packName|savePack",
            "Return in an empty Pack name keeps the editor open with a message and the chosen artwork, and the keys stay in the field: \(refused)")
        // Work that takes a moment: the page takes no input meanwhile, and WebKit takes the focus away.
        _ = await js(host, "busy('Saving…'); true")
        _ = await jsUntil(host, "document.activeElement === document.body", 3)
        let during = await text("document.activeElement.id || 'nothing'")
        let givenBack = await text("(() => { busy(''); return document.activeElement.id || 'nothing'; })()")
        try check(during == "nothing" && givenBack == "packName", "the keys are back in the field once the work is done: \(during), \(givenBack)")
        _ = await js(host, "el('packName').value = 'Saved by Return'; true")
        await press(host, "\r", returnKey)
        let closed = await jsUntil(host, "!el('editor').open && !working && el('packs').textContent.startsWith('Saved by Return')", 20)
        let saves = await asked(), packs = await text("model.packs.filter((p) => p.personal).map((p) => p.title).join(', ')")
        try check(
            closed && saves == "savePack,dialogClosed" && packs == "Base / Somebody (personal), Saved by Return / Somebody (personal)",
            "Return in Pack name saves the pack once and closes the editor: \(saves), \(packs)")
        try check(single == "1 icon / Personal pack", "a pack with one icon says so in the singular: \(single)")
        _ = await js(host, "send('editor', {mode: 'edit', group: 'apps'}); true")
        _ = await jsUntil(host, "el('editor').open", 10)
        _ = await js(host, "el('packName').value = 'Not this'; el('packName').focus(); asked.length = 0; true")
        await press(host, "\u{1B}", escape)
        let escaped = await jsUntil(host, "!el('editor').open", 10)
        _ = await js(host, "send('editor', {mode: 'edit', group: 'apps'}); true")
        _ = await jsUntil(host, "el('editor').open", 10)
        _ = await js(host, "el('packName').value = 'Nor this'; el('editor').querySelector('button[value=cancel]').focus(); true")
        await press(host, "\r", returnKey)
        let cancelled = await jsUntil(host, "!el('editor').open", 10)
        let left = await text("model.packs.filter((p) => p.personal).map((p) => p.title).join(', ')"), sent = await asked()
        try check(
            escaped && cancelled && left == packs && !sent.contains("savePack"),
            "Escape and Cancel leave the editor without saving: \(left), \(sent)")

        // The shortcut's window.
        host.show(tab: .launcher)
        _ = await jsUntil(host, "page === 'launcher'", 10)
        _ = await js(host, "send('changeHotkey'); true")
        _ = await jsUntil(host, "el('hotkey').open", 10)
        _ = await js(host, "el('key').value = 'J'; el('keyEnabled').focus(); true")
        await press(host, "\r", returnKey)
        let saved = await jsUntil(host, "!el('hotkey').open", 10)
        _ = await js(host, "send('changeHotkey'); true")
        _ = await jsUntil(host, "el('hotkey').open", 10)
        _ = await js(host, "el('key').value = 'K'; el('hotkey').querySelector('button[value=cancel]').click(); true")
        let dismissed = await jsUntil(host, "!el('hotkey').open", 10)
        try check(
            saved && dismissed && storedPrefs(install)?.hotkey.key == "J",
            "Return in the shortcut's window saves, and Cancel does not: \(storedPrefs(install)?.hotkey.key ?? "none")")

        // The pack list.
        host.show(tab: .manage)
        _ = await jsUntil(host, "document.body.dataset.page === 'manage'", 10)
        _ = await js(host, "el('packs').focus(); asked.length = 0; true")
        await press(host, "\u{F701}", down, .function)
        let listed = await jsUntil(host, "!el('packOptions').hidden", 10)
        _ = await js(host, "chooseRow(el('packOptions').firstElementChild); true")
        await press(host, "\u{F701}", down, .function)
        let wanted = await text("el('packOptions').children[1].dataset.id")
        let marked = await text("[...el('packOptions').querySelectorAll('.choice')].map((row) => row.dataset.id).join(',')")
        let current = await text("document.getElementById(el('packOptions').getAttribute('aria-activedescendant')).dataset.id")
        await press(host, "\u{1B}", escape)
        let shut = await text("[el('packOptions').hidden, document.activeElement.id].join('|')")
        try check(
            listed && marked == wanted && current == wanted && shut == "true|packs",
            "the keys move one choice in the open pack list, and Escape closes it: \(marked), \(current), \(wanted), \(shut)")
        await press(host, "\u{F701}", down, .function)
        _ = await jsUntil(host, "!el('packOptions').hidden", 10)
        await press(host, "\u{F729}", 115, .function)
        await press(host, "\r", returnKey)
        let chosen = await jsUntil(host, "model.pack.default && !working", 20), stays = await text("document.activeElement.id")
        try check(chosen && stays == "packs", "after a pack was chosen by key the keys stay on the pack list's button: \(stays)")
        // The window of the shortcut was opened from the Launcher's foot and left before. The Launcher comes up during the work.
        _ = await js(host, "dialogFrom = el('launcherShortcut'); el('packs').focus(); busy('Downloading…'); tab('launcher'); true")
        try await Task.sleep(nanoseconds: 300_000_000)
        let inLauncher = await text("(() => { busy(''); return document.activeElement.id || 'nothing'; })()")
        _ = await js(host, "tab('manage'); dialogFrom = el('new'); el('remove').disabled = false; el('remove').focus(); busy('Removing…'); el('remove').disabled = true; true")
        try await Task.sleep(nanoseconds: 300_000_000)
        let afterRemoval = await text("(() => { busy(''); return document.activeElement.id || 'nothing'; })()")
        try check(
            inLauncher == "apps" && afterRemoval == "packs",
            "after work the keys go to the page that is shown, and not to the button of a window that was left long before: \(inLauncher), \(afterRemoval)")
        // An alert's first button would take each repeated Return that gets through. Other keys repeat as always.
        let dropped = [(returnKey, true), (76, true), (returnKey, false), (down, true)].map { (code: UInt16, again: Bool) -> Bool in
            NSEvent.keyEvent(
                with: .keyDown, location: .zero, modifierFlags: [], timestamp: 0, windowNumber: 0, context: nil, characters: "\r",
                charactersIgnoringModifiers: "\r", isARepeat: again, keyCode: code).map(Application.heldReturn) ?? false
        }
        try check(
            host.keyFilter != nil && dropped == [true, true, false, false],
            "Return held down answers one question, not the next one as well: \(dropped)")
        let errors = await text("pageErrors.join(' | ')")
        try check(
            errors == "" && earlier == "" && alerts + host.alertsShown == 0,
            "none of these keys raised an error on the page or an alert: \(earlier), \(errors), \(alerts + host.alertsShown)")
    }
    static func launchEvent(reopen: Bool = false, as property: OSType? = nil) -> NSAppleEventDescriptor {
        let event = NSAppleEventDescriptor(
            eventClass: AEEventClass(kCoreEventClass), eventID: AEEventID(reopen ? kAEReopenApplication : kAEOpenApplication),
            targetDescriptor: nil, returnID: AEReturnID(kAutoGenerateReturnID), transactionID: AETransactionID(kAnyTransactionID))
        if let property {
            event.setParam(NSAppleEventDescriptor(enumCode: property), forKeyword: AEKeyword(keyAEPropData))
        }
        return event
    }
    /// Opening at login, through a stand-in for macOS's login items: the suite never registers a real one.
    @MainActor static func loginChecks(resources: URL, root: URL) async throws {
        let lgit = OSType(keyAELaunchedAsLogInItem)
        // The first start of this version registers once and saves the choice as on.
        let first = try emptyFixture(resources, root, "first")
        let item = FakeLoginItem()
        let host = try startHost(first, login: item)
        let ready = await settled(host)
        let plain = try Application(emptyFixture(resources, root, "plain"), hidden: true)
        try check(
            ready && item.registrations == 1 && item.state == .enabled && loginChoice(first) == true
                && plain.loginItem == nil,
            "the first start of this version opens BetterIcon at login once and saves that choice, and a fixture installation never uses the system's login items")
        let switchOn = await loginSwitch(host)
        let rowOn = await jsUntil(host, """
            !el('loginRow').hidden && el('openAtLogin').checked && el('openAtLogin').getAttribute('role') === 'switch'
              && el('settings').contains(el('loginRow')) && !el('manage').contains(el('openAtLogin'))
              && el('loginHint').textContent.length > 0
            """, 10)
        item.state = .requiresApproval
        let switchWaiting = await loginSwitch(host)
        let rowWaiting = await jsUntil(host, "!el('loginRow').hidden && !el('openAtLogin').checked", 10)
        item.state = .enabled
        let switchBack = await loginSwitch(host)
        var loginItems = [String]()
        host.statusMenu { menu, _ in loginItems = menu.items.map(\.title).filter { $0.localizedCaseInsensitiveContains("login") } }
        try check(
            switchOn == (true, true) && rowOn && switchWaiting == (true, false) && rowWaiting && switchBack == (true, true)
                && item.registrations == 1 && loginItems.isEmpty,
            "the Open at login switch, on the Settings page and no longer in the menu or in Manage Icons, is on only while macOS really opens BetterIcon at login")
        _ = await loginSwitch(host, choose: true)
        let turnedOff = item.unregistrations == 1 && item.state == .off && loginChoice(first) == false
        let saidOff = await statusUntil(host, "BetterIcon no longer opens at login.", 10)
        let saidOnPage = await js(host, """
            document.body.dataset.page === 'settings' && el('settingsStatus').textContent === el('status').textContent
              && !el('openAtLogin').checked
            """) as? Bool == true
        _ = await loginSwitch(host, choose: true)
        let turnedOn = item.registrations == 2 && item.state == .enabled && loginChoice(first) == true
        let shownOn = await loginSwitch(host)
        try check(
            turnedOff && saidOff && saidOnPage && turnedOn && shownOn == (true, true),
            "the switch turns it off, which unregisters it, saves off and tells on the page, and turns it on again, which registers it and saves on")
        // Turned off in BetterIcon, then BetterIcon starts again.
        _ = await loginSwitch(host, choose: true)
        let again = FakeLoginItem()
        let restarted = try startHost(first, login: again)
        let restartReady = await settled(restarted)
        let restartedMenu = await loginSwitch(restarted)
        try check(
            restartReady && item.state == .off && loginChoice(first) == false && again.registrations == 0
                && restartedMenu == (true, false),
            "after the user turns it off in BetterIcon, it never registers again by itself, also after a restart")
        // The user removed BetterIcon from the login items in System Settings while it was closed, and while it runs.
        let settings = try emptyFixture(resources, root, "settings")
        _ = try Choices.update(settings.state) { $0.openAtLogin = true }
        let removed = FakeLoginItem()
        let noticed = try startHost(settings, login: removed)
        let noticedReady = await settled(noticed)
        noticed.show()
        let menuRemoved = await loginSwitch(noticed)
        let later = FakeLoginItem()
        let third = try startHost(settings, login: later)
        let thirdReady = await settled(third)
        let live = try emptyFixture(resources, root, "settings-live")
        let liveItem = FakeLoginItem()
        let liveHost = try startHost(live, login: liveItem)
        let liveReady = await settled(liveHost)
        liveItem.state = .off
        let liveMenu = await loginSwitch(liveHost)
        try check(
            noticedReady && thirdReady && liveReady && removed.registrations == 0 && later.registrations == 0
                && loginChoice(settings) == false && menuRemoved == (true, false) && liveItem.registrations == 1
                && liveMenu == (true, false) && loginChoice(live) == false,
            "when the user turns it off in System Settings, BetterIcon notices, saves off and never registers it again")
        // macOS asks the user to allow the login item first.
        let approval = try emptyFixture(resources, root, "approval")
        let asking = FakeLoginItem()
        asking.registers = .requiresApproval
        let asked = try startHost(approval, login: asking)
        let askedReady = await settled(asked)
        let told = await statusUntil(asked, "allow it in System Settings > General > Login Items", 10)
        let menuAsked = await loginSwitch(asked)
        let pending = FakeLoginItem()
        pending.state = .requiresApproval
        let next = try startHost(approval, login: pending)
        let nextReady = await settled(next)
        let nextLine = await statusText(next)
        let quiet = !nextLine.contains("Login Items")
        try check(
            askedReady && told && asking.registrations == 1 && loginChoice(approval) == true
                && menuAsked == (true, false) && nextReady && quiet && pending.registrations == 0,
            "when macOS asks for approval, the status line says once where to allow it, and Open at Login stays unchecked until it is allowed")
        // macOS 12 has no option.
        let twelve = try startHost(emptyFixture(resources, root, "twelve"), login: nil)
        let twelveReady = await settled(twelve)
        let noBox = await jsUntil(twelve, "el('loginRow').hidden && model.loginItem === undefined", 10)
        let noSwitch = await loginSwitch(twelve), stillThere = await loginSwitch(host)
        try check(
            twelveReady && noBox && noSwitch == (false, false) && stillThere.found,
            "where macOS has no Open at Login option the Settings page leaves the switch out, and nothing is registered")
        // Opened from the disk image, then from the Applications folder.
        let image = try emptyFixture(resources, root, "disk-image")
        let mounted = FakeLoginItem()
        mounted.unavailable = "To open BetterIcon at login, drag it into your Applications folder and open it from there."
        let fromImage = try startHost(image, login: mounted)
        let imageReady = await settled(fromImage)
        let unset = loginChoice(image) == nil && mounted.registrations == 0
        _ = await loginSwitch(fromImage, choose: true)
        let explained = await statusUntil(fromImage, "drag it into your Applications folder", 10)
        let installed = FakeLoginItem()
        let moved = try startHost(image, login: installed)
        let movedReady = await settled(moved)
        try check(
            imageReady && unset && explained && mounted.registrations == 0 && movedReady && installed.registrations == 1
                && loginChoice(image) == true,
            "a copy opened from the disk image is not registered and says why when asked, and it registers once it runs from Applications")
        // Opened at login, and opened by the user.
        var shownAtLogin = 0, shownByUser = 0
        let atLogin = try startHost(
            emptyFixture(resources, root, "login-launch"), hidden: false, login: FakeLoginItem(),
            event: { launchEvent(as: lgit) }, presented: { shownAtLogin += 1 })
        let byUser = try startHost(
            emptyFixture(resources, root, "user-launch"), hidden: false, login: FakeLoginItem(),
            event: { launchEvent() }, presented: { shownByUser += 1 })
        let launched = await settled(atLogin)
        let opened = await settled(byUser)
        try check(
            launched && opened && atLogin.launchedAtLogin && shownAtLogin == 0 && !atLogin.window.isVisible
                && !byUser.launchedAtLogin && shownByUser == 1,
            "when macOS opens BetterIcon at login it starts in the menu bar without showing its window, while a start by the user shows it")
        var reopen: NSAppleEventDescriptor?
        var shownOnReopen = 0
        let running = try startHost(
            emptyFixture(resources, root, "reopen"), login: FakeLoginItem(), event: { reopen }, presented: { shownOnReopen += 1 })
        _ = await settled(running)
        reopen = launchEvent(reopen: true, as: lgit)
        _ = running.applicationShouldHandleReopen(NSApp, hasVisibleWindows: false)
        let quietReopen = shownOnReopen == 0
        reopen = launchEvent(reopen: true)
        _ = running.applicationShouldHandleReopen(NSApp, hasVisibleWindows: false)
        try check(
            quietReopen && shownOnReopen == 1,
            "macOS reopening the running app as a login item does not show the window, while a reopen by the user does")
        let document = NSAppleEventDescriptor(
            eventClass: AEEventClass(kCoreEventClass), eventID: AEEventID(kAEOpenDocuments), targetDescriptor: nil,
            returnID: AEReturnID(kAutoGenerateReturnID), transactionID: AETransactionID(kAnyTransactionID))
        document.setParam(NSAppleEventDescriptor(enumCode: lgit), forKeyword: AEKeyword(keyAEPropData))
        try check(
            LoginLaunch.detected(launchEvent(as: lgit)) && LoginLaunch.detected(launchEvent(reopen: true, as: lgit))
                && !LoginLaunch.detected(launchEvent()) && !LoginLaunch.detected(launchEvent(as: OSType(keyAELaunchedAsServiceItem)))
                && !LoginLaunch.detected(nil) && !LoginLaunch.detected(document),
            "BetterIcon recognizes the Apple event with which macOS opens a login item, and no other launch")
        retire([host, restarted, noticed, third, liveHost, asked, next, twelve, fromImage, moved, atLogin, byUser, running])
    }
    /// The downloads a new installation offers once, through a stand-in for the helper's acquire, so no network is used.
    @MainActor static func offerChecks(resources: URL, root: URL) async throws {
        let sizes = PackSizes.load(resources)
        let table = (try? String(contentsOf: resources.appendingPathComponent("Catalog/pack-sizes.tsv"), encoding: .utf8)) ?? ""
        let catalog = try String(contentsOf: resources.appendingPathComponent("Catalog/packs.tsv"), encoding: .utf8)
        let everyPack = try PublishedPacks(resources: resources, state: root.appendingPathComponent("size-cache")).list()
        // The offer has every pack but the expanded ones, which are not in the lists either.
        let seed = everyPack.filter { !$0.expanded }
        try check(
            !sizes.isEmpty && Set(sizes.keys) == Set(everyPack.map(\.id)) && sizes.values.allSatisfy { $0 > 0 } && seed.count == everyPack.count - 13
                && table.contains("#catalog\t" + digest(Data(catalog.replacingOccurrences(of: "\r\n", with: "\n").utf8))),
            "the installer knows the download size of every pack in its catalog")
        func size(_ packs: [Pack]) -> String {
            let megabytes = Double(packs.compactMap { sizes[$0.id] }.reduce(0, +)) / 1e6
            return megabytes < 10 ? String(format: "%.1f MB", megabytes) : "\(Int(megabytes.rounded())) MB"
        }
        let apps = seed.filter(\.canApps), files = seed.filter(\.canFiles)
        let appsText = "All app icon packs · \(apps.count) packs · " + size(apps)
        let filesText = "All file type icon packs · \(files.count) packs · " + size(files)
        let lock = NSLock()
        var requested = [String]()
        let failing = "Craft-Icons-Mains/Holographic"
        var downloaded = Set<String>()
        let acquire: (String) throws -> [Pack] = { id in
            Thread.sleep(forTimeInterval: 0.05)
            lock.lock()
            requested.append(id)
            if id != failing { downloaded.insert(id) }
            let done = downloaded
            lock.unlock()
            if id == failing { throw Problem("The artwork service is unreachable.") }
            return everyPack.map { pack in
                var copy = pack
                if done.contains(pack.id) { copy.status = "Downloaded" }
                return copy
            }
        }
        func asked() -> [String] {
            lock.lock()
            defer { lock.unlock() }
            return requested
        }
        // A new installation shows the offer, and an upgraded one never does.
        let fresh = try emptyFixture(resources, root, "offer-new")
        let newHost = try startHost(fresh, acquire: acquire)
        let offered = await jsUntil(newHost, "!el('offer').hidden && !working")
        let labels = await js(newHost, """
            [el('offerAppsText').textContent, el('offerFilesText').textContent, el('offerDownload').textContent,
             el('offerApps').checked && el('offerFiles').checked]
            """) as? [Any]
        let upgraded = try emptyFixture(resources, root, "offer-upgraded")
        _ = try updatePreferences(upgraded.state) { $0.size = 64 }
        let oldHost = try startHost(upgraded, acquire: acquire)
        let oldReady = await settled(oldHost)
        let noOffer = await jsUntil(oldHost, "el('offer').hidden && model.downloadOffer === undefined", 5)
        try check(
            offered && labels?[0] as? String == appsText && labels?[1] as? String == filesText
                && labels?[2] as? String == "Download " + size(seed) && labels?[3] as? Bool == true
                && storedPrefs(fresh)?.offerPacks == true && oldReady && noOffer && storedPrefs(upgraded)?.offerPacks == nil
                && newHost.alertsShown == 0 && NSApp.modalWindow == nil,
            "a new installation offers once in its window to download all app icon packs and all file type icon packs, each with its size, and an upgraded one never does")
        _ = await js(newHost, "el('offerFiles').click(); true")
        let appsOnly = await js(newHost, "el('offerDownload').textContent") as? String == "Download " + size(apps)
        _ = await js(newHost, "el('offerLater').click(); true")
        let declined = await jsUntil(newHost, "el('offer').hidden", 10)
        let explained = await statusUntil(newHost, "Each icon pack downloads when you choose it in Manage Icons.", 10)
        let reopened = try startHost(fresh, acquire: acquire)
        let reopenedReady = await settled(reopened)
        let stillGone = await jsUntil(reopened, "el('offer').hidden && model.downloadOffer === undefined", 5)
        try check(
            appsOnly && declined && explained && storedPrefs(fresh)?.offerPacks == nil && reopenedReady && stillGone
                && asked().isEmpty,
            "unchecking a choice changes the download size, and Not now ends the offer for good without downloading anything")
        // Download both: every pack, one after another, past a pack that fails.
        let downloads = try emptyFixture(resources, root, "offer-download")
        // The packs whose earlier downloads the app asks the helper to remove, in order.
        var pruneCalls = [String]()
        // How many packs had been asked for when the app asked to remove the downloads earlier updates left behind.
        var leftoverCalls = [Int]()
        let pruneFixture: (String?) throws -> Void = { id in
            lock.lock()
            if let id { pruneCalls.append(id) } else { leftoverCalls.append(requested.count) }
            lock.unlock()
        }
        func pruneAsked() -> [String] {
            lock.lock()
            defer { lock.unlock() }
            return pruneCalls
        }
        func leftoversAsked() -> [Int] {
            lock.lock()
            defer { lock.unlock() }
            return leftoverCalls
        }
        // The removal after start is far off in these checks (main), so this one decides when the app first tries it:
        // during the downloads.
        let usualDelay = Application.leftoverDelay
        defer { Application.leftoverDelay = usualDelay }
        let host = try startHost(downloads, acquire: acquire, prune: pruneFixture)
        _ = await jsUntil(host, "!el('offer').hidden && !working")
        let before = asked().count
        _ = await js(host, "el('offerDownload').click(); true")
        let started = await waitUntil(20) { asked().count > before }
        Application.leftoverDelay = 0.2
        host.removeLeftoverDownloads()
        let heldBack = started && leftoversAsked().isEmpty
        var progress = Set<String>(), final = ""
        let end = Date().addingTimeInterval(60)
        while Date() < end {
            let line = await statusText(host)
            if let at = line.range(of: "Downloading icon pack ") { progress.insert(String(line[at.lowerBound...])) }
            if let at = line.range(of: "Downloaded ") {
                final = String(line[at.lowerBound...])
                break
            }
            try await Task.sleep(nanoseconds: 30_000_000)
        }
        let title = seed.first { $0.id == failing }?.title ?? failing
        let statuses = await js(host, "JSON.stringify(model.packs.filter(p => !p.default).map(p => [p.id, p.status]))") as? String
        let rows = (try? JSONSerialization.jsonObject(with: Data((statuses ?? "").utf8))) as? [[String]] ?? []
        let marked = rows.count == seed.count && rows.allSatisfy { $0.count == 2 && $0[1] == ($0[0] == failing ? "Download" : "Downloaded") }
        try check(
            !progress.isEmpty && progress.allSatisfy { $0.contains(" of \(seed.count): ") }
                && final == "Downloaded \(seed.count - 1) of \(seed.count) icon packs. Couldn’t download \(title): the artwork service is unreachable. Choose a pack to try it again."
                && asked().count == seed.count && Set(asked()) == Set(seed.map(\.id)) && marked
                && storedPrefs(downloads)?.offerPacks == nil && host.alertsShown == 0 && NSApp.modalWindow == nil,
            "Download fetches every chosen pack in turn through the helper's acquire, shows its progress and the pack that failed on the status line, and keeps going after a failure")
        let allPruned = await waitUntil(15) { pruneAsked().count >= seed.count - 1 }
        try check(
            allPruned && pruneAsked().count == seed.count - 1 && Set(pruneAsked()) == Set(seed.map(\.id)).subtracting([failing]),
            "once a downloaded pack's list is in use, the app has that pack's earlier downloads removed, once, and never those of a pack whose download failed")
        let afterwards = await waitUntil(15) { !leftoversAsked().isEmpty }
        try await Task.sleep(nanoseconds: 800_000_000)
        try check(
            heldBack && afterwards && leftoversAsked() == [seed.count],
            "while packs download, the app does not ask to remove the downloads earlier updates left behind, and asks once when the downloads have ended")
        retire([newHost, oldHost, reopened, host])
    }
    /// Updates of a downloaded pack through the helper and a local pack source that holds only what an update changes:
    /// which files an update fetches, when the download it supersedes goes, and which artwork stands in for artwork that
    /// was recorded in it.
    @MainActor static func supersededChecks(resources: URL, root: URL) throws {
        let fixture = root.appendingPathComponent("Resources")
        try fm.createDirectory(at: fixture.appendingPathComponent("Catalog"), withIntermediateDirectories: true)
        try fm.createDirectory(at: root.appendingPathComponent("Helpers"), withIntermediateDirectories: true)
        try fm.createSymbolicLink(
            at: root.appendingPathComponent("Helpers/packstore"),
            withDestinationURL: resources.deletingLastPathComponent().appendingPathComponent("Helpers/packstore"))
        for name in ["ProjectFileTypes.json", "previews.tsv"] {
            try fm.copyItem(at: resources.appendingPathComponent("Catalog/" + name), to: fixture.appendingPathComponent("Catalog/" + name))
        }
        func blob(_ data: Data) -> String {
            Insecure.SHA1.hash(data: Data("blob \(data.count)\0".utf8) + data).map { String(format: "%02x", $0) }.joined()
        }
        func catalog(_ revision: String, _ files: [String: String]) -> Data {
            let rows = files.keys.sorted().map { name -> String in
                let data = Data((files[name] ?? "").utf8)
                return "\(blob(data))\t\(name)\t\(name)\t\(digest(data))"
            }
            return Data(([String(repeating: revision, count: 40)] + rows).joined(separator: "\n").utf8)
        }
        let keep = "Craft-Icons-Checks/Keep", twin = "Craft-Icons-Checks/Twin"
        let seed = String(repeating: "1", count: 40)
        let first = [keep + "/PhotoCraft.png": "photo one", keep + "/FilmCraft.png": "film", twin + "/PhotoCraft.png": "png twin"]
        try catalog("1", first).write(to: fixture.appendingPathComponent("Catalog/packs.tsv"))
        let source = root.appendingPathComponent("Source")
        try folder(source, first.mapValues { Data($0.utf8) })
        setenv("BETTERICON_PACK_SOURCE", source.path, 1)
        defer { unsetenv("BETTERICON_PACK_SOURCE") }
        let state = root.appendingPathComponent("State")
        let packs = try PublishedPacks(resources: fixture, state: state)
        let cache = state.appendingPathComponent("pack-cache")
        /// The signature folders that hold a download of a pack.
        func copies(_ id: String) -> [String] {
            let names = (try? fm.contentsOfDirectory(atPath: cache.appendingPathComponent("downloads").path)) ?? []
            return names.filter { fm.fileExists(atPath: cache.appendingPathComponent("downloads/\($0)/\(id)").path) }.sorted()
        }
        func text(_ file: URL?) -> String { file.flatMap { try? String(contentsOf: $0, encoding: .utf8) } ?? "" }
        func listed(_ list: [Pack], _ id: String) -> Pack? { list.first { $0.id == id } }
        _ = try packs.list("acquire", id: keep)
        _ = try packs.list("acquire", id: twin)
        // The pack list after a refresh: Keep has one changed and one new icon, and Twin a WebP twin the Mac can't read.
        try catalog("2", [
            keep + "/PhotoCraft.png": "photo two", keep + "/FilmCraft.png": "film", keep + "/WordCraft.png": "word",
            twin + "/PhotoCraft.png": "png twin", twin + "/PhotoCraft.webp": "not a WebP image",
        ]).write(to: cache.appendingPathComponent("catalog-" + seed))
        // The source has the changed icon and lacks the new one, as when the connection drops midway.
        try fm.removeItem(at: source)
        try folder(source, [keep + "/PhotoCraft.png": Data("photo two".utf8)])
        var interrupted = false
        do { _ = try packs.list("acquire", id: keep) } catch { interrupted = true }
        let held = listed(try packs.list(), keep)
        try check(
            interrupted && held?.status == "Update available" && text(held?.icons["PhotoCraft"]) == "photo one"
                && text(held?.icons["FilmCraft"]) == "film" && copies(keep).count == 1,
            "an interrupted update leaves the earlier download in use")
        // Now the new icon is there too. The icon that did not change is in no source.
        try folder(source, [keep + "/WordCraft.png": Data("word".utf8)])
        let updated = listed(try packs.list("acquire", id: keep), keep)
        let beside = copies(keep)
        try check(
            updated?.status == "Downloaded" && text(updated?.icons["PhotoCraft"]) == "photo two"
                && text(updated?.icons["FilmCraft"]) == "film" && text(updated?.icons["WordCraft"]) == "word",
            "an update takes the files that did not change from the earlier download and fetches only the others")
        try packs.prune(keep)
        let after = listed(try packs.list(), keep)
        try check(
            beside.count == 2 && copies(keep).count == 1 && after?.status == "Downloaded" && text(after?.icons["PhotoCraft"]) == "photo two"
                && copies(twin).count == 1,
            "the earlier download stays until the app asks for its removal, which leaves one download of the pack and other packs alone")
        // The update's WebP twin is all the source has. The Mac can't read it, so the PNG twin is needed: it comes from the
        // earlier download.
        try folder(source, [twin + "/PhotoCraft.webp": Data("not a WebP image".utf8)])
        let fallback = listed(try packs.list("acquire", id: twin), twin)
        try packs.prune(twin)
        try check(
            fallback?.status == "Downloaded" && fallback?.icons["PhotoCraft"]?.pathExtension == "png"
                && text(fallback?.icons["PhotoCraft"]) == "png twin" && fallback?.leftOut.isEmpty == true && copies(twin).count == 1
                && listed(try packs.list(), twin)?.status == "Downloaded",
            "when an update's WebP can't be read, its PNG twin comes from the earlier download without a fetch")
        // Both packs are updated again, as a version that removed nothing left them: the earlier download beside the new one.
        try catalog("3", [
            keep + "/PhotoCraft.png": "photo three", keep + "/FilmCraft.png": "film", keep + "/WordCraft.png": "word",
            twin + "/PhotoCraft.png": "png twin three", twin + "/PhotoCraft.webp": "not a WebP image",
        ]).write(to: cache.appendingPathComponent("catalog-" + seed))
        let image = try paint(root.appendingPathComponent("recorded.png"), NSColor.gray), part = root.appendingPathComponent("part.png")
        try Data(contents(image)!.dropLast(40)).write(to: part)
        try folder(source, [keep + "/PhotoCraft.png": Data("photo three".utf8), twin + "/PhotoCraft.png": Data("png twin three".utf8)])
        _ = try packs.list("acquire", id: keep)
        _ = try packs.list("acquire", id: twin)
        let leftBehind = copies(keep).count == 2 && copies(twin).count == 2
        try packs.prune()
        let swept = try packs.list()
        try check(
            leftBehind && copies(keep).count == 1 && copies(twin).count == 1 && listed(swept, keep)?.status == "Downloaded"
                && text(listed(swept, keep)?.icons["PhotoCraft"]) == "photo three" && listed(swept, twin)?.status == "Downloaded"
                && text(listed(swept, twin)?.icons["PhotoCraft"]) == "png twin three",
            "asked for every pack at once, the helper removes the downloads earlier updates left behind and leaves each pack's download in use")
        // The artwork Apply recorded, by app, and the applied pack's own artwork.
        let own = Dictionary(uniqueKeysWithValues: ["PhotoCraft", "FilmCraft", "GridCraft"].map { ($0, root.appendingPathComponent("own/\($0).png")) })
        let gone = root.appendingPathComponent("removed download")
        let recorded = [
            "PhotoCraft": image.path, "FilmCraft": gone.appendingPathComponent("FilmCraft.png").path, "GridCraft": part.path,
            "WordCraft": gone.appendingPathComponent("WordCraft.png").path,
        ]
        var expected = recorded
        for craft in ["FilmCraft", "GridCraft"] { expected[craft] = own[craft]?.path }
        try check(
            Application.appliedArtwork(recorded, own: own) == expected && Application.appliedArtwork(nil, own: own) == nil,
            "the artwork recorded at Apply stays in use while its file is there, and the applied pack's own artwork stands in for a recorded file that is gone or cut short")
    }
    /// After its start, in the background, the app has the helper remove a download that an update left behind before
    /// updates removed it themselves. The fixture is a pack of the installer's own list as a download and such an update
    /// left it, so nothing is fetched.
    @MainActor static func leftoverChecks(resources: URL, root: URL) async throws {
        let install = try emptyFixture(resources, root, "leftover")
        // Saved preferences: an upgraded installation, which offers no downloads.
        _ = try updatePreferences(install.state) { $0.size = 64 }
        let id = "Craft-Icons-Komplett/Standard"
        let lines = try String(contentsOf: resources.appendingPathComponent("Catalog/packs.tsv"), encoding: .utf8)
            .split(whereSeparator: \.isNewline).map(String.init)
        let rows = lines.dropFirst().filter { $0.components(separatedBy: "\t").dropFirst().first?.hasPrefix(id + "/") == true }
        guard let revision = lines.first, !rows.isEmpty else { throw Problem("the installer's pack list lacks \(id)") }
        let files = rows.map { $0.components(separatedBy: "\t") }.map { (file: $0[1], blob: $0[0]) }
        let signature = digest(Data(files.map { $0.file + "\t" + $0.blob }.sorted().joined(separator: "\n").utf8))
        let cache = install.state.appendingPathComponent("pack-cache")
        var content = ["acquired/" + digest(Data(id.utf8)): Data((([revision] + rows).joined(separator: "\n") + "\n").utf8)]
        for entry in files { content["downloads/\(signature)/\(entry.file)"] = Data("artwork".utf8) }
        // The earlier download: the same pack under another signature, from before the receipt was written.
        let earlier = cache.appendingPathComponent("downloads/" + String(repeating: "e", count: 64))
        content["downloads/" + earlier.lastPathComponent + "/" + files[0].file] = Data("earlier artwork".utf8)
        try folder(cache, content)
        try fm.setAttributes([.modificationDate: Date(timeIntervalSinceNow: -3600)], ofItemAtPath: earlier.path)
        let published = try PublishedPacks(resources: resources, state: install.state)
        let lock = NSLock()
        var asked = [String?]()
        let prune: (String?) throws -> Void = { pack in
            lock.lock()
            asked.append(pack)
            lock.unlock()
            try published.prune(pack)
        }
        func requests() -> [String?] {
            lock.lock()
            defer { lock.unlock() }
            return asked
        }
        let usualDelay = Application.leftoverDelay
        Application.leftoverDelay = 0.5
        defer { Application.leftoverDelay = usualDelay }
        let host = try startHost(install, prune: prune)
        defer { retire([host]) }
        let ready = await settled(host)
        let gone = await waitUntil(30) { !fm.fileExists(atPath: earlier.path) }
        // Several delays later it has still asked once.
        try await Task.sleep(nanoseconds: 2_000_000_000)
        let status = await js(host, "(model.packs.find(p => p.id === '\(id)') || {}).status") as? String
        let kept = files.allSatisfy { fm.fileExists(atPath: cache.appendingPathComponent("downloads/\(signature)/\($0.file)").path) }
        try check(
            ready && gone && requests() == [nil] && kept && status == "Downloaded" && host.alertsShown == 0,
            "after its start, in the background, the app has the download an earlier update left behind removed, once, and the pack stays downloaded")
    }
    /// The Launcher draws for each copy the artwork BetterIcon put on it, and the user's own icon where BetterIcon gave way.
    @MainActor static func gridChecks(resources: URL, root: URL) async throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        let user = root.appendingPathComponent("Applications"), all = root.appendingPathComponent("Shared")
        for folder in [user, all] { try fm.createDirectory(at: folder, withIntermediateDirectories: true) }
        let teal = try paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1))
        let orange = try paint(root.appendingPathComponent("orange.png"), NSColor(srgbRed: 0.95, green: 0.45, blue: 0.1, alpha: 1))
        let magenta = try paint(root.appendingPathComponent("magenta.png"), NSColor(srgbRed: 0.8, green: 0.1, blue: 0.6, alpha: 1))
        let shared = try fixtureApp(all, "FilmCraft", id: "local.bettericon.grid.film", icon: icon)
        let personal = try fixtureApp(user, "FilmCraft", id: "local.bettericon.grid.film", icon: icon)
        let grid = try fixtureApp(all, "GridCraft", id: "local.bettericon.grid.grid", icon: icon)
        let install = try Installation(resources: resources, fixture: root)
        let store = AppIcons(install.state.appendingPathComponent("App Icons"))
        func apply(_ pack: Pack, _ scope: Scope) throws {
            let found = install.catalog.discover()
            let plan = store.review(apps: found, pack: pack, scope: scope, restore: false)
            let result = try store.perform(plan, apps: found, pack: pack)
            guard !result.changed.isEmpty, result.errors.isEmpty else { throw Problem("the grid fixture did not take a pack") }
            _ = try updatePreferences(install.state) {
                $0.defaultPaths.subtract(result.changed)
                $0.noteApplied(plan, result, pack: pack)
            }
        }
        // Teal goes on the apps in Shared, then orange on the copy in Applications, so orange was applied last.
        try apply(Pack(id: "Checks/Teal", name: "Teal", author: "Checks", icons: ["FilmCraft": teal, "GridCraft": teal]), .shared)
        try apply(Pack(id: "Checks/Orange", name: "Orange", author: "Checks", icons: ["FilmCraft": orange]), .personal)
        let host = try startHost(install)
        _ = await settled(host)
        func tile(_ app: URL) async -> String {
            let image = try? await host.web.callAsyncJavaScript(
                "return (model.apps.find(a => a.id === id) || {}).image || ''", arguments: ["id": app.standardizedFileURL.path],
                contentWorld: .page)
            return image as? String ?? ""
        }
        let keptTeal = artLink(install.state.appendingPathComponent("App Icons/artwork/\(digest(try Data(contentsOf: teal))).png"))
        let before = (await tile(shared), await tile(personal))
        try launcherUpdate(shared, with: release(root, "FilmCraft", id: "local.bettericon.grid.film", icon: icon, version: "2"))
        try launcherUpdate(personal, with: release(root, "FilmCraft", id: "local.bettericon.grid.film", icon: icon, version: "2"))
        let back = await waitUntil(30) { !clean(shared) && !clean(personal) }
        var after = ("", "")
        let end = Date().addingTimeInterval(15)
        while Date() < end {
            after = (await tile(shared), await tile(personal))
            if after == (keptTeal, artLink(orange)) { break }
            try await Task.sleep(nanoseconds: 100_000_000)
        }
        try check(
            before == (keptTeal, artLink(orange)) && back && after == (keptTeal, artLink(orange)),
            "each copy of an app shows in the Launcher the artwork BetterIcon put on it, before and after both copies are updated")
        // The user gives GridCraft an icon of their own in Finder.
        try setIconElsewhere(magenta, grid)
        let noticed = await statusUntil(host, "GridCraft keeps the icon you gave it")
        var own = false
        for _ in 0..<50 where !own {
            let drawn = await tile(grid)
            own = host.scheme.source(of: drawn).map { $0.app && $0.url.standardizedFileURL.path == grid.standardizedFileURL.path } == true
            if !own { try await Task.sleep(nanoseconds: 100_000_000) }
        }
        try check(
            noticed && own && host.alertsShown == 0,
            "an app on which BetterIcon gave way to the user's own icon shows that icon in the Launcher, not the pack")
        retire([host])
    }
    /// Developer builds in the Launcher. The folder that stands in for ArtCraft Launcher's is the fixture's own, with
    /// small programs that write down how they were started.
    /// StencilCraft and FontCraft are apps, and so is a further app that ArtCraft Launcher's catalog names.
    static func artcraftAppChecks(root: URL) throws {
        defer { Craft.use([]) }
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let cache = fm.urls(for: .cachesDirectory, in: .userDomainMask).first?.path ?? ""
        try check(
            ArtCraftCatalog.defaultURL()?.path == cache + "/ArtCraft Launcher/launcher-catalog.json"
                && Craft.names.contains("StencilCraft") && Craft.names.contains("FontCraft") && Craft.furtherNames.isEmpty
                && Craft.canonical("fontcraft Beta") == "FontCraft" && Craft.canonical("StencilCraft") == "StencilCraft"
                && Craft.allFilesApp("StencilCraft-files") == "StencilCraft",
            "StencilCraft and FontCraft are apps without ArtCraft Launcher, whose catalog is looked for in the account's caches")
        let toml = """
            [launcher]
            id = "artcraft-launcher"
            name = "ArtCraft Launcher"
            [[apps]]
            id = "photocraft"
            name = "PhotoCraft"
            [apps.releases.stable]
            name = "Not an app"
            [[apps]]
            id = "paperinkcraft"
            name = "Paper Ink Craft" # a further app
            [apps.details]
            name = "Details"
            [[apps]]
            id = "notes"
            name = "Notes"
            [[apps]]
            id = "escaped"
            name = "Odd\\\\Craft"

            """
        let file = root.appendingPathComponent("launcher-catalog.json")
        try JSONSerialization.data(withJSONObject: ["catalog": toml, "signature": "-"]).write(to: file)
        let names = ArtCraftCatalog.names(file)
        let changed = Craft.use(names), again = Craft.use(names)
        try check(
            names == ["PhotoCraft", "Paper Ink Craft", "Notes"] && changed && !again && Craft.furtherNames == ["Paper Ink Craft"]
                && Craft.names.last == "PaperInkCraft" && Craft.displayName("PaperInkCraft") == "Paper Ink Craft"
                && Craft.canonical("paper_ink-craft Dark") == "PaperInkCraft" && Craft.allFilesApp("Paper Ink Craft_files") == "PaperInkCraft"
                && Craft.canonical("Uninstall Paper Ink Craft") == nil,
            "a further app in ArtCraft Launcher's catalog is an app, named as the catalog names it; names \(names)")
        Craft.use(["ArtCraft", "Notes", "photocraft", "Stencil Craft", String(repeating: "A", count: 40) + "Craft"])
        try check(
            Craft.furtherNames == ["ArtCraft"] && Craft.canonical("ArtCraft Launcher") == "ArtCraftLauncher"
                && Craft.canonical("ArtCraft") == "ArtCraft",
            "a name of the wrong form, without Craft or already an app is left out, and the longer of two matching names wins")
        Craft.use((0..<(Craft.moreApps + 10)).map { "Craft\($0)" })
        try check(Craft.furtherNames.count == Craft.moreApps, "no more than \(Craft.moreApps) further apps are taken")
        // BetterIcon's own apps are the names of the app's Catalog/ArtCraftApps.json. Main's lists of apps and file types,
        // as the pack helper keeps them, add what BetterIcon lacks and change nothing it has.
        let appList = URL(fileURLWithPath: CommandLine.arguments[1]).appendingPathComponent("Contents/Resources/Catalog/ArtCraftApps.json")
        let listed = Lists.appEntries(appList).compactMap { $0["Name"] as? String }.sorted()
        let listState = root.appendingPathComponent("lists-state"), lists = Lists.folder(root.appendingPathComponent("lists-state"))
        try fm.createDirectory(at: lists, withIntermediateDirectories: true)
        try JSONSerialization.data(withJSONObject: [
            ["Name": "PhotoCraft"], ["Name": "WidgetCraft", "Id": "widgetcraft", "MacBundleId": "com.example.widgetcraft"],
            ["Name": "Setup Craft"], ["Name": 5], ["Id": "nameless"],
        ]).write(to: lists.appendingPathComponent("ArtCraftApps.json"))
        let published: [[String: Any]] = [
            ["Key": ".pcraft", "Application": "WidgetCraft"],
            ["Key": ".widget", "Application": "WidgetCraft", "ProgIds": ["Widgetcraft.Document"]],
            ["Key": ".command", "Application": "WidgetCraft"], ["Key": ".app", "Application": "WidgetCraft"],
            ["Key": ".exe", "Application": "WidgetCraft"], ["Key": ".class", "Application": "WidgetCraft", "ProgIds": ["txtfile"]],
            ["Key": ".stranger", "Application": "OtherCraft"], ["Key": ".nofall", "Application": "WidgetCraft", "Fallback": ".nowhere"],
            ["Key": ".alias", "Application": "WidgetCraft", "Aliases": [".pcraft"]], ["Key": "WIDE", "Application": "WidgetCraft"],
            ["Key": ".widgetx", "Application": "WidgetCraft", "Fallback": ".widget", "Aliases": [".wdx"]],
        ]
        try JSONSerialization.data(withJSONObject: published).write(to: lists.appendingPathComponent("ProjectFileTypes.json"))
        Craft.use([])
        let added = Craft.useKnown(state: listState, catalog: nil), addedAgain = Craft.useKnown(state: listState, catalog: nil)
        let own = [ProjectFormat(Key: ".pcraft", Application: "PhotoCraft", Aliases: nil, Fallback: nil)]
        let further = Lists.further(own, Lists.entries(lists.appendingPathComponent("ProjectFileTypes.json")))
        try check(
            Craft.builtin == listed && listed.count >= 24 && added && !addedAgain && Craft.furtherNames == ["WidgetCraft"]
                && further.map(\.Key) == [".widget", ".widgetx"] && further[1].Fallback == ".widget" && further[1].Aliases == [".wdx"]
                && Craft.nightlyBundleIDs("widgetcraft") == ["ai.storyteller.widgetcraft.nightly", "com.example.widgetcraft.nightly"]
                && Craft.nightlyBundleIDs("photocraft") == ["ai.storyteller.photocraft.nightly"],
            "BetterIcon's apps are those of its list, and main's lists add an app with its bundle ID and the file types for it "
                + "that no system runs; further apps \(Craft.furtherNames), file types \(further.map(\.Key))")
        try fm.removeItem(at: lists)
        let gone = Craft.useKnown(state: listState, catalog: nil)
        try check(
            gone && Craft.furtherNames.isEmpty && Craft.nightlyBundleIDs("widgetcraft") == ["ai.storyteller.widgetcraft.nightly"]
                && Lists.further(own, Lists.entries(lists.appendingPathComponent("ProjectFileTypes.json"))).isEmpty,
            "without main's lists, BetterIcon has its own apps and file types again")
        let piped = root.appendingPathComponent("piped.json"), linked = root.appendingPathComponent("linked.json")
        guard mkfifo(piped.path, 0o600) == 0 else { throw Problem("the ArtCraft app checks could not make a pipe") }
        try fm.createSymbolicLink(at: linked, withDestinationURL: file)
        try check(
            ArtCraftCatalog.names(piped).isEmpty && ArtCraftCatalog.names(linked).isEmpty
                && ArtCraftCatalog.names(root.appendingPathComponent("missing.json")).isEmpty && ArtCraftCatalog.names(nil).isEmpty,
            "a catalog that is a pipe, a link to another file or missing gives no apps, and BetterIcon does not wait on it")
    }
    @MainActor static func developerBuildChecks(resources: URL, root given: URL) async throws {
        // The launcher records where a folder really is, so the checks name their own folder that way too.
        try fm.createDirectory(at: given, withIntermediateDirectories: true)
        let root = URL(fileURLWithPath: DeveloperBuilds.realPath(given.path) ?? given.path, isDirectory: true)
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        let user = root.appendingPathComponent("Applications"), all = root.appendingPathComponent("Shared")
        for folder in [user, all] { try fm.createDirectory(at: folder, withIntermediateDirectories: true) }
        let teal = try paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1))
        let stable = try fixtureApp(all, "PhotoCraft", id: "local.bettericon.dev.photo", icon: icon)
        let install = try Installation(resources: resources, fixture: root)
        guard let builds = install.developerBuilds else { throw Problem("the fixture has no developer builds folder") }
        try check(
            builds.path == root.appendingPathComponent("Developer Builds").path && DeveloperBuilds.find(builds).isEmpty
                && DeveloperBuilds.stamp(builds) == "" && DeveloperBuilds.find(nil).isEmpty && DeveloperBuilds.stamp(nil) == "",
            "without ArtCraft Launcher's list there are no developer builds, and a fixture looks only in its own folder")
        let photoVersion = "0.23.1-nightly.20261129.46221376645.1.ge0b1d8ff5fe9", filmVersion = "0.21.0-nightly.20261130.1.1.g431d5df1b1d0"
        let script = """
            #!/bin/sh
            { pwd; for a in "$@"; do printf '%s\\n' "$a"; done; } > "$0.started.$$.tmp"
            mv "$0.started.$$.tmp" "$0.started.$$"

            """
        /// A nightly app as the launcher unpacks it: apps/<id>/<Name> Nightly.app, with a program that records its start.
        func nightly(_ base: URL, _ id: String, _ name: String, bundleID: String? = nil, executable: String? = nil) throws -> URL {
            let app = base.appendingPathComponent("apps/\(id)/\(name) Nightly.app")
            let program = app.appendingPathComponent("Contents/MacOS/\(name)")
            try fm.createDirectory(at: program.deletingLastPathComponent(), withIntermediateDirectories: true)
            try fm.createDirectory(at: app.appendingPathComponent("Contents/Resources"), withIntermediateDirectories: true)
            try Data(script.utf8).write(to: program)
            try fm.setAttributes([.posixPermissions: 0o755], ofItemAtPath: program.path)
            try fm.copyItem(at: icon, to: app.appendingPathComponent("Contents/Resources/Original.icns"))
            let plist = [
                "CFBundleIdentifier": bundleID ?? "ai.storyteller.\(id).nightly", "CFBundleName": name + " Nightly",
                "CFBundlePackageType": "APPL", "CFBundleExecutable": executable ?? name, "CFBundleIconFile": "Original",
            ]
            try PropertyListSerialization.data(fromPropertyList: plist, format: .xml, options: 0).write(
                to: app.appendingPathComponent("Contents/Info.plist"))
            return program
        }
        func record(_ version: String, _ kind: String, _ path: String) -> [String: Any] {
            ["version": version, "kind": kind, "path": path, "installed_at": 1_796_046_094, "files": [path], "needs_root": false]
        }
        func list(_ records: [String: Any]) throws {
            try fm.createDirectory(at: builds, withIntermediateDirectories: true)
            try JSONSerialization.data(withJSONObject: ["apps": records]).write(to: builds.appendingPathComponent("installed.json"))
        }
        let photo = try nightly(builds, "photocraft", "PhotoCraft"), film = try nightly(builds, "filmcraft", "FilmCraft")
        let stencil = try nightly(builds, "spindlecraft", "SpindleCraft")
        // Another path to the launcher's folder, through a link, and one that leads into the folder from outside.
        let alias = root.appendingPathComponent("builds-alias")
        try fm.createSymbolicLink(at: alias, withDestinationURL: builds)
        let inside = root.appendingPathComponent("apps-link")
        try fm.createSymbolicLink(at: inside, withDestinationURL: builds.appendingPathComponent("apps"))
        let throughLink = try nightly(builds, "cadcraft", "CADCraft"), rooted = try nightly(builds, "designcraft", "DesignCraft")
        let wrongID = try nightly(builds, "wordcraft", "WordCraft", bundleID: "ai.storyteller.wordcraft")
        let wrongProgram = try nightly(builds, "gridcraft", "GridCraft", executable: "Other")
        let stableVersion = try nightly(builds, "pdfcraft", "PdfCraft")
        let otherKind = try nightly(builds, "soundcraft", "SoundCraft")
        let roundabout = try nightly(builds, "mailcraft", "MailCraft")
        let lineBreak = try nightly(builds, "anicraft", "AniCraft")
        let here = try nightly(builds, "deckcraft", "DeckCraft")
        let elsewhere = try nightly(root.appendingPathComponent("elsewhere"), "deckcraft", "DeckCraft")
        // A link where the app should be.
        let linked = builds.appendingPathComponent("apps/lightcraft/LightCraft Nightly.app")
        try fm.createDirectory(at: linked.deletingLastPathComponent(), withIntermediateDirectories: true)
        try fm.createSymbolicLink(at: linked, withDestinationURL: photo.deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent())
        let good: [String: Any] = [
            "photocraft": record(photoVersion, "PortableZip", photo.path), "filmcraft": record(filmVersion, "PortableZip", film.path),
            "spindlecraft": record("0.1.0-nightly", "PortableZip", stencil.path),
        ]
        let refused: [String: Any] = [
            "wordcraft": record(photoVersion, "PortableZip", wrongID.path), "gridcraft": record(photoVersion, "PortableZip", wrongProgram.path),
            "pdfcraft": record("0.23.0", "PortableZip", stableVersion.path), "soundcraft": record(photoVersion, "Dmg", otherKind.path),
            "mailcraft": record(photoVersion, "PortableZip", builds.path + "/apps/../apps/mailcraft/MailCraft Nightly.app/Contents/MacOS/MailCraft"),
            "anicraft": record("0.3.0-nightly\n", "PortableZip", lineBreak.path), "deckcraft": record(photoVersion, "PortableZip", elsewhere.path),
            "lightcraft": record(photoVersion, "PortableZip", linked.path + "/Contents/MacOS/PhotoCraft"),
            "vectorcraft": record(photoVersion, "PortableZip", builds.path + "/apps/vectorcraft/VectorCraft Nightly.app/Contents/MacOS/VectorCraft"),
            "../photocraft": record(photoVersion, "PortableZip", photo.path), "PhotoCraft": record(photoVersion, "PortableZip", photo.path),
            "effectcraft": "0.26.0-nightly",
            "cadcraft": record(photoVersion, "PortableZip", alias.path + "/apps/cadcraft/CADCraft Nightly.app/Contents/MacOS/CADCraft"),
            "designcraft": record(photoVersion, "PortableZip", rooted.path).merging(["needs_root": true]) { _, marked in marked },
        ]
        _ = (roundabout, here, throughLink)
        try list(good.merging(refused) { first, _ in first })
        let found = DeveloperBuilds.find(builds)
        try check(
            found.map(\.id) == ["filmcraft", "photocraft", "spindlecraft"] && found.map(\.program.path) == [film.path, photo.path, stencil.path]
                && found.map(\.version) == [filmVersion, photoVersion, "0.1.0-nightly"],
            "the developer builds are the nightly versions ArtCraft Launcher unpacked, each the app in its own folder; found \(found.map(\.id))")
        try check(
            found.count == 3,
            "an app with another bundle ID or another program, a stable version, another kind of package, an app recorded by a roundabout path, through a link or as another file, a link, a missing app, a copy marked as installed for the whole computer, an unsafe id and a version that ends in a line break are not developer builds")
        try check(
            found.map(\.name) == ["FilmCraft Nightly", "PhotoCraft Nightly", "SpindleCraft Nightly"]
                && found.map(\.craft) == ["FilmCraft", "PhotoCraft", ""] && found.map(\.tileID) == ["dev:filmcraft", "dev:photocraft", "dev:spindlecraft"],
            "a developer build takes its app's own name, and its app from the launcher's id")
        let profile = ["--launch-profile", "nightly-v1", "--profile-root"]
        try check(
            found[1].arguments == profile + [builds.path + "/profiles/photocraft", "--"]
                && found[0].arguments == profile + [builds.path + "/profiles/filmcraft", "--"]
                && found.map(\.opened.path) == [film, photo, stencil].map { $0.deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent().path },
            "a developer build is opened by the name the launcher recorded, with the launcher's own profile for it")
        // The account's folders reached through a link: the launcher records where the app really is.
        let reached = DeveloperBuilds.find(alias).first { $0.id == "photocraft" }
        try check(
            reached?.bundle.path == alias.path + "/apps/photocraft/PhotoCraft Nightly.app"
                && reached?.opened.path == builds.path + "/apps/photocraft/PhotoCraft Nightly.app"
                && reached?.arguments == profile + [builds.path + "/profiles/photocraft", "--"],
            "when the launcher's folder is reached through a link the build is found, and opened by where the launcher recorded it with the profile beside that")
        // What stands in for the list must be a file of its own: nothing waits on a pipe or follows a link.
        let linkedList = root.appendingPathComponent("Linked List"), piped = root.appendingPathComponent("Piped List")
        for folder in [linkedList, piped] { try fm.createDirectory(at: folder, withIntermediateDirectories: true) }
        try fm.createSymbolicLink(
            at: linkedList.appendingPathComponent("installed.json"), withDestinationURL: builds.appendingPathComponent("installed.json"))
        guard mkfifo(piped.appendingPathComponent("installed.json").path, 0o600) == 0 else {
            throw Problem("the developer build checks could not make a pipe")
        }
        try check(
            DeveloperBuilds.find(linkedList).isEmpty && DeveloperBuilds.find(piped).isEmpty && DeveloperBuilds.find(builds).count == 3,
            "a list that is a link to another file, or a pipe, means no developer builds, and BetterIcon does not wait on it")
        // An app whose name has a space: the launcher's folder leaves the space out, and its id has a hyphen.
        let more = root.appendingPathComponent("More Builds")
        let anything = try nightly(more, "craft-anything", "CraftAnything")
        try JSONSerialization.data(withJSONObject: ["apps": ["craft-anything": record(photoVersion, "PortableZip", anything.path)]])
            .write(to: more.appendingPathComponent("installed.json"))
        let spaced = DeveloperBuilds.find(more)
        try check(
            spaced.map(\.name) == ["Craft Anything Nightly"] && spaced.map(\.craft) == ["CraftAnything"]
                && spaced.first?.arguments == profile + [more.path + "/profiles/craft-anything", "--"],
            "Craft Anything's developer build is named with its space, and takes its profile by the launcher's id; found \(spaced.map(\.name))")
        let stamp = DeveloperBuilds.stamp(builds)
        try Data("{\"apps\":{\"photocraft\":".utf8).write(to: builds.appendingPathComponent("installed.json"))
        let damaged = DeveloperBuilds.find(builds)
        try Data("[1,2,3]".utf8).write(to: builds.appendingPathComponent("installed.json"))
        try check(
            damaged.isEmpty && DeveloperBuilds.find(builds).isEmpty && !stamp.isEmpty && DeveloperBuilds.stamp(builds) != stamp,
            "a damaged list, or one that is not the launcher's, means no developer builds, and a changed list has another stamp")
        try list(good.merging(refused) { first, _ in first })
        // The search for apps never takes a developer build for an app, as it would for one that runs or sits in the Dock.
        let nightlyApp = photo.deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
        try check(
            install.catalog.app(at: nightlyApp) == nil && AppCatalog(locations: []).app(at: nightlyApp)?.craft == "PhotoCraft"
                && install.catalog.discover().map(\.url.path) == [stable.standardizedFileURL.path],
            "an app inside the launcher's folder of developer builds is never an entry for Apply and Restore, though its bundle ID is PhotoCraft's nightly")
        // A running build names its app by where the folder really is, which is another path when a folder on the way is a link.
        let byLink = URL(fileURLWithPath: alias.path + "/apps/photocraft/PhotoCraft Nightly.app")
        let fromOutside = URL(fileURLWithPath: inside.path + "/photocraft/PhotoCraft Nightly.app")
        try check(
            install.catalog.app(at: byLink) == nil && AppCatalog(locations: []).app(at: byLink)?.craft == "PhotoCraft"
                && install.catalog.app(at: fromOutside) == nil && AppCatalog(locations: []).app(at: fromOutside)?.craft == "PhotoCraft",
            "nor is it an entry when its path reaches the launcher's folder through a link, to the folder or into it")
        // A Finder alias to the build in the Applications folder: discovery follows an alias to its app.
        let shortcut = user.appendingPathComponent("PhotoCraft Nightly")
        try URL.writeBookmarkData(
            nightlyApp.bookmarkData(options: .suitableForBookmarkFile, includingResourceValuesForKeys: nil, relativeTo: nil), to: shortcut)
        let unguarded = AppCatalog(locations: [(user, .personal), (all, .shared)]).discover()
        try check(
            unguarded.contains { $0.launchURL.lastPathComponent == "PhotoCraft Nightly.app" }
                && install.catalog.discover().map(\.url.path) == [stable.standardizedFileURL.path],
            "the search for apps follows a Finder alias to its app, and leaves out one that leads to a developer build")
        // The teal pack is applied to the stable PhotoCraft.
        let pack = Pack(id: "Checks/DevTeal", name: "DevTeal", author: "Checks", icons: ["PhotoCraft": teal, "FilmCraft": teal])
        let store = AppIcons(install.state.appendingPathComponent("App Icons"))
        let apps = install.catalog.discover()
        let plan = store.review(apps: apps, pack: pack, scope: .shared, restore: false)
        let result = try store.perform(plan, apps: apps, pack: pack)
        guard !result.changed.isEmpty, result.errors.isEmpty else { throw Problem("the developer build fixture did not take the pack") }
        let iconFile = nightlyApp.appendingPathComponent("Icon\r")
        try check(
            !fm.fileExists(atPath: iconFile.path) && !store.hasRecord(nightlyApp.standardizedFileURL.path),
            "Apply puts no icon on a developer build")
        // An earlier version took an open developer build for an app and gave it the pack's icon.
        let earlier = AppCatalog(locations: [])
        guard let mistaken = earlier.app(at: nightlyApp) else { throw Problem("the developer build fixture is not an app") }
        let mistake = store.review(apps: [mistaken], pack: pack, scope: nil, restore: false)
        let marked = try store.perform(mistake, apps: [mistaken], pack: pack)
        guard marked.errors.isEmpty, fm.fileExists(atPath: iconFile.path), store.hasRecord(mistaken.url.path) else {
            throw Problem("the developer build fixture did not take an icon the way an earlier version gave one")
        }
        _ = try updatePreferences(install.state) {
            $0.defaultPaths.subtract(result.changed)
            $0.noteApplied(plan, result, pack: pack)
        }
        let host = try startHost(install)
        _ = await settled(host)
        let cleaned = await waitUntil(45) { !fm.fileExists(atPath: iconFile.path) && !store.hasRecord(mistaken.url.path) }
        try check(
            cleaned && host.alertsShown == 0,
            "an icon an earlier version put on a developer build is taken off again when BetterIcon starts, so ArtCraft Launcher opens the build again")
        var opened: [DevBuild] = []
        host.openDevBuild = { build, done in
            opened.append(build)
            done(nil)
        }
        func tiles() async -> [[String: Any]] {
            await js(host, "model.apps.map(a => ({name: a.name, dev: Boolean(a.dev), id: a.id, image: a.image, hint: a.hint}))") as? [[String: Any]] ?? []
        }
        func names(_ rows: [[String: Any]], dev: Bool? = nil) -> [String] {
            rows.filter { dev == nil || $0["dev"] as? Bool == dev }.compactMap { $0["name"] as? String }
        }
        _ = await jsUntil(host, "model.apps.filter(a => a.dev).length === 3", 15)
        var rows = await tiles()
        try check(
            names(rows) == ["FilmCraft Nightly", "PhotoCraft", "PhotoCraft Nightly", "SpindleCraft Nightly"]
                && names(rows, dev: true) == ["FilmCraft Nightly", "PhotoCraft Nightly", "SpindleCraft Nightly"] && host.devBuilds.count == 3,
            "the Launcher shows the developer builds among the installed apps, each by its name; tiles \(names(rows))")
        func row(_ name: String) -> [String: Any] { rows.first { $0["name"] as? String == name } ?? [:] }
        let stencilArt = host.scheme.source(of: row("SpindleCraft Nightly")["image"] as? String ?? "")
        try check(
            row("PhotoCraft Nightly")["image"] as? String == artLink(teal) && row("PhotoCraft")["image"] as? String == artLink(teal)
                && row("FilmCraft Nightly")["image"] as? String == artLink(teal)
                && stencilArt?.app == true && stencilArt?.url.lastPathComponent == "SpindleCraft Nightly.app"
                && row("PhotoCraft Nightly")["hint"] as? String == "PhotoCraft Nightly\nDeveloper build " + photoVersion,
            "a developer build shows the applied pack's artwork for its app, its own icon when the pack has none for it, and its tile names its nightly version")
        let pills = await js(host, """
            (() => { const tiles = [...el('apps').children], dev = tiles.filter(t => t.classList.contains('dev'));
              const inside = dev.every(t => { const p = t.querySelector('.devTag').getBoundingClientRect(), i = t.querySelector('img').getBoundingClientRect();
                return p.width > 0 && p.left >= i.left && p.top >= i.top + i.height / 2 - 1 && p.right <= i.right && p.bottom <= i.bottom && p.right > i.left + i.width / 2; });
              return dev.length === 3 && inside && !document.body.classList.contains('noDevTag')
                && tiles.filter(t => !t.classList.contains('dev')).every(t => !t.querySelector('.devTag'))
                && dev.every(t => t.querySelector('.devTag').textContent === 'dev'); })()
            """) as? Bool
        try check(pills == true, "only a developer build's tile has the pill, in its icon's lower right corner, and it is on until turned off")
        _ = await js(host, """
            (() => { const t = [...el('apps').children].find(t => t.getAttribute('aria-label') === 'PhotoCraft Nightly');
              t.dispatchEvent(new MouseEvent('contextmenu', {bubbles: true, cancelable: true, clientX: 5, clientY: 5})); return true; })()
            """)
        let hideOnly = await js(host, """
            !el('menu').hidden && selected.apps === 'dev:photocraft'
              && [...el('menu').querySelectorAll('button')].map((item) => item.textContent.trim()).join() === 'Hide from Launcher'
            """) as? Bool
        _ = await js(host, "el('menu').hidden = true; true")
        try check(hideOnly == true, "a developer build's menu offers to hide it and nothing else: BetterIcon never gives a developer build an icon")
        // The menu bar menu's launch list, captured instead of shown. The two developer build choices are switches on the
        // Settings page: whether each is on, and whether the dev tag can be chosen.
        func launchItems() -> [NSMenuItem] {
            var shown: NSMenu?
            host.statusMenu { menu, _ in shown = menu }
            return shown?.items.first { $0.title == "Launch an ArtCraft app" }?.submenu?.items ?? []
        }
        func choose(_ item: NSMenuItem?) { if let item, let action = item.action { NSApp.sendAction(action, to: item.target, from: item) } }
        func devSwitches() async -> String {
            await js(host, """
                el('devBuildsRow').hidden ? 'none' : [el('devBuilds').checked, el('devTag').checked, el('devTag').disabled].join()
                """) as? String ?? "?"
        }
        func flip(_ id: String) async {
            let before = await js(host, "(() => { const g = viewGeneration; el('\(id)').click(); return g; })()") as? Int ?? 0
            _ = await jsUntil(host, "viewGeneration > \(before)", 10)
        }
        var launch = launchItems()
        let offered = await devSwitches()
        try check(
            launch.map(\.title) == ["FilmCraft Nightly", "PhotoCraft (shared)", "PhotoCraft Nightly", "SpindleCraft Nightly"]
                && offered == "true,true,false" && launch[2].toolTip == "Open this developer build, version \(photoVersion).",
            "the menu bar's launch menu lists the developer builds as the Launcher does, and the Settings page offers the dev tag switch, on: \(offered)")
        await flip("devTag")
        let hidden = await jsUntil(host, "document.body.classList.contains('noDevTag') && [...document.querySelectorAll('.devTag')].every(p => getComputedStyle(p).display === 'none')", 10)
        let offStatus = await statusText(host)
        try check(
            hidden && storedPrefs(install)?.devTag == false && host.prefs.appliedPack == pack.id
                && offStatus == "Developer builds show no dev tag.",
            "turning the dev tag off on the Settings page hides the pill and is saved with the other preferences")
        let unchecked = await devSwitches() == "true,false,false"
        await flip("devTag")
        let back = await jsUntil(host, "!document.body.classList.contains('noDevTag')", 10)
        let onStatus = await statusText(host)
        try check(
            unchecked && back && storedPrefs(install)?.devTag == true && onStatus == "Developer builds show the dev tag.",
            "the switch shows the choice, and turning it on again brings the pill back")
        // Developer builds can leave the Launcher and the launch menu altogether.
        let shownFirst = await devSwitches()
        var devItems = [String]()
        host.statusMenu { menu, _ in devItems = menu.items.map(\.title).filter { $0.localizedCaseInsensitiveContains("developer") } }
        try check(
            shownFirst == "true,true,false" && devItems.isEmpty,
            "the Settings page also offers to show developer builds in the Launcher, on, and the menu has no developer build item")
        await flip("devBuilds")
        let devGone = await jsUntil(host, "model.apps.every(a => !a.dev)", 10)
        let hiddenStatus = await statusText(host)
        launch = launchItems()
        let whileHidden = await devSwitches()
        try check(
            devGone && storedPrefs(install)?.devBuilds == false && hiddenStatus == "Developer builds are hidden from the Launcher."
                && launch.map(\.title) == ["PhotoCraft (shared)"] && whileHidden == "false,true,true" && host.devBuilds.count == 3,
            "turning it off takes the developer builds out of the Launcher and the launch menu and is saved, and the dev tag cannot be chosen meanwhile: \(whileHidden)")
        await flip("devBuilds")
        let devBack = await jsUntil(host, "model.apps.filter(a => a.dev).length === 3", 10)
        let shownStatus = await statusText(host)
        launch = launchItems()
        let backOn = await devSwitches()
        try check(
            devBack && storedPrefs(install)?.devBuilds == true && shownStatus == "Developer builds are shown in the Launcher."
                && launch.map(\.title) == ["FilmCraft Nightly", "PhotoCraft (shared)", "PhotoCraft Nightly", "SpindleCraft Nightly"]
                && backOn == "true,true,false",
            "turning it on again brings the developer builds back where they were")
        func listing() -> [String] {
            (fm.enumerator(atPath: builds.path)?.allObjects as? [String] ?? []).sorted()
        }
        let before = listing()
        _ = await js(host, "send('launch', {id: 'dev:photocraft'}); true")
        let started = await waitUntil(15) { opened.count == 1 }
        let windowHidden = await waitUntil(5) { !host.window.isVisible }
        try check(
            started && windowHidden && opened.first?.opened.path == nightlyApp.path
                && opened.first?.arguments == profile + [builds.path + "/profiles/photocraft", "--"] && host.alertsShown == 0,
            "opening a developer build opens its app, as the launcher names it, with the launcher's profile for it, and hides the window; opened \(opened.map(\.opened.path))")
        choose(launchItems().first { $0.title == "FilmCraft Nightly" })
        let menuStarted = await waitUntil(15) { opened.count == 2 }
        try check(
            menuStarted && opened.last?.id == "filmcraft" && opened.last?.arguments == profile + [builds.path + "/profiles/filmcraft", "--"],
            "the menu bar's launch menu opens a developer build the same way")
        try check(listing() == before, "BetterIcon writes nothing in the launcher's folder: the app makes its own profile")
        // With the original icons, a developer build shows its own.
        _ = try updatePreferences(install.state) { $0.appliedPack = Pack.defaults.id; $0.appliedArt = nil }
        host.prefs.appliedPack = Pack.defaults.id
        host.prefs.appliedArt = nil
        // ArtCraft Launcher removes one while BetterIcon runs.
        try list(good.filter { $0.key != "filmcraft" })
        host.show()
        _ = await jsUntil(host, "model.apps.filter(a => a.dev).length === 2", 15)
        rows = await tiles()
        let ownArt = host.scheme.source(of: row("PhotoCraft Nightly")["image"] as? String ?? "")
        try check(
            names(rows, dev: true) == ["PhotoCraft Nightly", "SpindleCraft Nightly"] && ownArt?.app == true
                && ownArt?.url.lastPathComponent == "PhotoCraft Nightly.app",
            "opening the window shows the developer builds the launcher has now, each with its own icon while the original icons are in the Launcher")
        try list([:])
        launch = launchItems()
        let none = await jsUntil(host, """
            model.apps.every(a => !a.dev) && el('devBuildsRow').hidden && model.settings.devBuilds === undefined
            """, 15)
        try check(
            launch.map(\.title) == ["PhotoCraft (shared)"] && none && host.devBuilds.isEmpty && storedPrefs(install)?.devTag == true,
            "opening the menu does too: with no developer build left the Settings page no longer offers the two switches, and the saved choice stays")
        retire([host])
    }
    /// A copy of a release put into place with its resource forks and extended attributes, as a Finder copy keeps a
    /// custom icon, by another process.
    static func copyInstall(_ app: URL, with release: URL) throws {
        let staging = app.deletingLastPathComponent().appendingPathComponent(".copy-staging-" + UUID().uuidString.prefix(6))
        try fm.createDirectory(at: staging, withIntermediateDirectories: false)
        let staged = staging.appendingPathComponent(app.lastPathComponent)
        guard try run("/usr/bin/ditto", [release.path, staged.path]) == 0, try run("/bin/mv", [staged.path, app.path]) == 0,
            try run("/bin/rm", ["-rf", staging.path]) == 0
        else { throw Problem("could not copy the release into place") }
    }
    /// New ArtCraft apps get the applied pack by themselves, within the locations the last Apply covered.
    @MainActor static func newAppChecks(resources: URL, root: URL) async throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let teal = try paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1))
        let magenta = try paint(root.appendingPathComponent("magenta.png"), NSColor(srgbRed: 0.8, green: 0.1, blue: 0.6, alpha: 1))
        let tealHash = digest(try Data(contentsOf: teal))
        let pack = Pack(
            id: "Checks/Teal", name: "Teal", author: "Checks",
            icons: Dictionary(uniqueKeysWithValues: Craft.names.map { ($0, teal) }))
        struct Fixture {
            let install: Installation, user: URL, all: URL, folder: URL
            var store: URL { install.state.appendingPathComponent("App Icons") }
        }
        /// Apps in each location, the teal pack applied to the given location or everywhere, and its preferences.
        func setup(_ name: String, shared: [String], personal: [String], scope: Scope?) throws -> Fixture {
            let folder = root.appendingPathComponent(name)
            let user = folder.appendingPathComponent("Applications"), all = folder.appendingPathComponent("Shared")
            for apps in [user, all] { try fm.createDirectory(at: apps, withIntermediateDirectories: true) }
            for (apps, names) in [(all, shared), (user, personal)] {
                for app in names {
                    _ = try fixtureApp(apps, app, id: "local.bettericon.adopt.\(name)-\(app.lowercased())", icon: icon)
                }
            }
            let install = try Installation(resources: resources, fixture: folder)
            let store = AppIcons(install.state.appendingPathComponent("App Icons"))
            let found = install.catalog.discover()
            let plan = store.review(apps: found, pack: pack, scope: scope, restore: false)
            let result = try store.perform(plan, apps: found, pack: pack)
            guard !result.changed.isEmpty, result.errors.isEmpty else { throw Problem("the fixture did not take the pack") }
            _ = try updatePreferences(install.state) {
                $0.defaultPaths.subtract(result.changed)
                $0.noteApplied(plan, result, pack: pack)
            }
            return Fixture(install: install, user: user, all: all, folder: folder)
        }
        /// A release of an app, outside the apps folders.
        func build(_ f: Fixture, _ name: String, version: String = "1") throws -> URL {
            try release(f.folder, name, id: "local.bettericon.adopt.\(f.folder.lastPathComponent)-\(name.lowercased())", icon: icon, version: version)
        }
        /// ArtCraft Launcher installs an app where there was none.
        func arrive(_ f: Fixture, _ folder: URL, _ name: String) throws -> URL {
            let app = folder.appendingPathComponent(name + ".app")
            try launcherInstall(app, with: build(f, name))
            return app
        }
        func path(_ app: URL) -> String { app.standardizedFileURL.path }
        // Everywhere: SoundCraft arrives while BetterIcon is closed.
        let one = try setup("1-everywhere", shared: ["FilmCraft"], personal: ["PhotoCraft"], scope: nil)
        let sound = try arrive(one, one.all, "SoundCraft")
        let host = try startHost(one.install)
        let atStart = await statusUntil(host, "Gave your Teal icon to the new app SoundCraft.")
        let rec = record(one.store, path(sound))
        let original = (rec?["original"] as? String).map { one.store.appendingPathComponent("originals/\($0).plist").path }
        try check(
            atStart && !clean(sound) && rec?["art"] as? String == tealHash && rec?["pending"] == nil
                && fm.fileExists(atPath: one.store.appendingPathComponent("artwork/\(tealHash).png").path)
                && original.map { fm.fileExists(atPath: $0) } == true && host.alertsShown == 0,
            "an ArtCraft app installed while BetterIcon was closed gets the applied pack when BetterIcon starts, with a backup of its own icon and a record, and the status line names it")
        // GridCraft and LightCraft arrive while it runs, one in each location, one after the other as the Launcher installs
        // them. One status line names both.
        let gridRelease = try build(one, "GridCraft")
        let gridOriginal = try systemImage(gridRelease)
        let grid = one.all.appendingPathComponent("GridCraft.app")
        try launcherInstall(grid, with: gridRelease)
        let gridFirst = await waitUntil(30) { !clean(grid) }
        let light = try arrive(one, one.user, "LightCraft")
        var together = false
        let end = Date().addingTimeInterval(30)
        while Date() < end {
            let line = await statusText(host)
            together = line.contains("Gave your Teal icons to") && line.contains("GridCraft") && line.contains("LightCraft")
            if together && !clean(light) { break }
            try await Task.sleep(nanoseconds: 100_000_000)
        }
        try check(
            gridFirst && together && !clean(grid) && !clean(light) && record(one.store, path(light))?["art"] as? String == tealHash
                && host.alertsShown == 0 && NSApp.modalWindow == nil,
            "new ArtCraft apps that appear while BetterIcon runs get the applied pack by themselves in both covered locations, and the status line names them without an alert")
        // The user restores GridCraft on its own, as the right-click Restore does.
        let found = one.install.catalog.discover()
        let plan = host.icons.review(apps: found, pack: .defaults, scope: nil, restore: true, only: "GridCraft")
        let restored = try host.icons.perform(plan, apps: found, pack: .defaults, wait: 10)
        _ = try updatePreferences(one.install.state) { $0.defaultPaths.formUnion(restored.defaults) }
        try check(
            plan.rows.first?.message == "Restore original icon" && restored.changed == [path(grid)] && clean(grid)
                && eventually { try distance(systemImage(grid), gridOriginal) < 0.02 } && record(one.store, path(grid)) == nil,
            "Restore brings back the own icon of a new app that BetterIcon gave the pack")
        // DeckCraft arrives with a custom icon of its own, GridCraft is updated after its restore, and TextureCraft arrives.
        let deckRelease = try build(one, "DeckCraft")
        try setIconElsewhere(magenta, deckRelease)
        let deck = one.all.appendingPathComponent("DeckCraft.app")
        try copyInstall(deck, with: deckRelease)
        try launcherUpdate(grid, with: build(one, "GridCraft", version: "2"))
        let texture = try arrive(one, one.all, "TextureCraft")
        let textured = await waitUntil(30) { !clean(texture) }
        try await Task.sleep(nanoseconds: 1_500_000_000)
        try check(
            textured && (try? forkBytes(deck)) != nil && (try? forkBytes(deck)) == (try? forkBytes(deckRelease))
                && record(one.store, path(deck)) == nil,
            "a new app that already carries a custom icon of its own is left alone, while a plain new app beside it gets the pack")
        try check(
            textured && clean(grid) && record(one.store, path(grid)) == nil,
            "an app the user restored on its own keeps its original icon when it is installed again, while another new app gets the pack")
        // Shared only: the location the Apply did not cover is left alone.
        let two = try setup("2-shared", shared: ["FilmCraft"], personal: ["PhotoCraft"], scope: .shared)
        let second = try startHost(two.install)
        _ = await settled(second)
        let pdf = try arrive(two, two.user, "PdfCraft")
        let material = try arrive(two, two.all, "MaterialCraft")
        let covered = await waitUntil(30) { !clean(material) }
        try await Task.sleep(nanoseconds: 1_000_000_000)
        try check(
            storedPrefs(two.install)?.appliedScopes == ["shared"] && covered && clean(pdf) && record(two.store, path(pdf)) == nil,
            "a new app in a location the last Apply did not cover is left alone, while one in the covered location gets the pack")
        // Restore app defaults, then a new app; then Apply again, then another new app.
        let everything = two.install.catalog.discover()
        let restore = second.icons.review(apps: everything, pack: .defaults, scope: nil, restore: true)
        let reverted = try second.icons.perform(restore, apps: everything, pack: .defaults, wait: 10)
        _ = try updatePreferences(two.install.state) {
            $0.defaultPaths.formUnion(reverted.defaults)
            $0.noteApplied(restore, reverted, pack: .defaults)
        }
        let defaults = storedPrefs(two.install)?.appliedPack == Pack.defaults.id
        let effect = try arrive(two, two.all, "EffectCraft")
        try await Task.sleep(nanoseconds: 3_000_000_000)
        let untouched = clean(effect) && record(two.store, path(effect)) == nil
        let again = two.install.catalog.discover()
        let apply = second.icons.review(apps: again, pack: pack, scope: .shared, restore: false)
        let reapplied = try second.icons.perform(apply, apps: again, pack: pack, wait: 10)
        _ = try updatePreferences(two.install.state) {
            $0.defaultPaths.subtract(reapplied.changed)
            $0.noteApplied(apply, reapplied, pack: pack)
        }
        let fig = try arrive(two, two.all, "FigCraft")
        let figged = await waitUntil(30) { !clean(fig) }
        try check(
            defaults && untouched && figged && second.alertsShown == 0,
            "after Restore app defaults no new app gets a pack, until a pack is applied again")
        // An Apply made before BetterIcon recorded its locations: BetterIcon keeps icons in Shared only.
        let three = try setup("3-older", shared: ["FilmCraft"], personal: ["PhotoCraft"], scope: .shared)
        _ = try updatePreferences(three.install.state) { $0.appliedScopes = nil }
        let third = try startHost(three.install)
        _ = await settled(third)
        let solid = try arrive(three, three.user, "SolidCraft")
        let mail = try arrive(three, three.all, "MailCraft")
        let mailed = await waitUntil(30) { !clean(mail) }
        try await Task.sleep(nanoseconds: 1_000_000_000)
        // The locations are worked out once, at the first look for apps, and saved.
        try check(
            storedPrefs(three.install)?.appliedScopes == ["shared"] && mailed && clean(solid)
                && record(three.store, path(solid)) == nil,
            "after an Apply made before BetterIcon recorded its locations, new apps get the pack where BetterIcon keeps icons and nowhere else")
        // The applied pack was updated since its Apply: the artwork Apply recorded was in the download the update removed. A
        // new app then gets the pack's own artwork. The pack is a personal one here, which the app lists without the network.
        let five = try setup("5-updated", shared: ["FilmCraft"], personal: ["PhotoCraft"], scope: nil)
        let fiveLibrary = try PackLibrary(five.install.state.appendingPathComponent("Packs"))
        let fiveArt = try Data(contentsOf: magenta)
        let fivePack = try fiveLibrary.importPack(
            folder(root.appendingPathComponent("5-pack"), ["WordCraft.png": fiveArt, "FilmCraft.png": fiveArt]))
        let fiveLost = root.appendingPathComponent("5-removed-download")
        _ = try updatePreferences(five.install.state) {
            $0.appliedPack = fivePack
            $0.appliedArt = [
                "WordCraft": fiveLost.appendingPathComponent("WordCraft.png").path,
                "FilmCraft": fiveLost.appendingPathComponent("FilmCraft.png").path,
            ]
        }
        let fiveWord = try arrive(five, five.all, "WordCraft")
        let fifth = try startHost(five.install)
        let fiveNamed = await statusUntil(fifth, "to the new app WordCraft.")
        try check(
            fiveNamed && !clean(fiveWord) && record(five.store, path(fiveWord))?["art"] != nil
                && !fm.fileExists(atPath: fiveLost.path) && fifth.alertsShown == 0,
            "when the artwork recorded at Apply is gone with an earlier download, a new app gets the applied pack's own artwork")
        retire([host, second, third, fifth])
        // The store itself: a bundle still being copied, and an app outside the apps folders.
        let s = try scene(root, "4-store")
        _ = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.adopt.store-film", icon: icon)
        try s.apply(pack)
        let copying = try fixtureApp(s.all, "GridCraft", id: "local.bettericon.adopt.store-grid", icon: icon)
        let builds = s.root.appendingPathComponent("Builds")
        try fm.createDirectory(at: builds, withIntermediateDirectories: true)
        let outside = try fixtureApp(builds, "PdfCraft", id: "local.bettericon.adopt.store-pdf", icon: icon)
        guard let outsideEntry = s.catalog.app(at: outside) else { throw Problem("the build folder app was not recognized") }
        // A Finder copy under way has not written every sealed resource yet, so the signature fails.
        let resource = copying.appendingPathComponent("Contents/Resources/Original.icns")
        let aside = s.root.appendingPathComponent("Original.icns")
        try fm.moveItem(at: resource, to: aside)
        let art = pack.icons.mapValues(\.path)
        let adopt = Adoption(pack: pack.id, art: pack.icons, scopes: [.personal, .shared], roots: s.catalog.roots())
        let partway = try s.store.reconcile(
            s.apps() + [outsideEntry], appliedPack: pack.id, defaultPaths: [], appliedArt: art, adopt: adopt)
        let waited = partway.waiting.contains(path(copying)) && partway.adopted.isEmpty && clean(copying)
        try fm.moveItem(at: aside, to: resource)
        let whole = try s.store.reconcile(
            s.apps() + [outsideEntry], appliedPack: pack.id, defaultPaths: [], appliedArt: art, adopt: adopt)
        try check(
            waited && whole.adopted.map(\.url.path) == [path(copying)] && !clean(copying) && clean(outside)
                && record(s.state, path(outside)) == nil,
            "a new app still being copied into its folder gets the pack once its bundle is whole, and an app outside the apps folders is left alone")
        // The locations an Apply covered are recorded with the pack it applied.
        var prefs = Preferences()
        let changed = IconResult(changed: ["/Applications/FilmCraft.app"])
        prefs.noteApplied(Review(rows: [], scope: nil, restore: false, only: nil), changed, pack: pack)
        let everywhere = prefs.appliedScopes
        prefs.noteApplied(
            Review(rows: [], scope: .personal, restore: true, only: nil), IconResult(changed: ["/x"], othersKept: true), pack: .defaults)
        let afterRestore = prefs.appliedScopes
        // An Apply of one app leaves the locations as they are.
        prefs.noteApplied(Review(rows: [], scope: .personal, restore: false, only: "PhotoCraft"), changed, pack: pack)
        let afterOne = prefs.appliedScopes
        prefs.noteApplied(Review(rows: [], scope: .personal, restore: false, only: nil), changed, pack: pack)
        let personalOnly = prefs.appliedScopes
        prefs.noteApplied(Review(rows: [], scope: nil, restore: true, only: nil), IconResult(defaults: ["/x"]), pack: .defaults)
        // Restore app defaults leaves no location: an empty list, which unlike a missing one is never worked out again.
        try check(
            everywhere == ["personal", "shared"] && afterRestore == ["shared"] && afterOne == ["shared"]
                && personalOnly == ["personal"] && prefs.appliedScopes == [] && prefs.appliedPack == Pack.defaults.id,
            "an Apply records the locations it covered, a Restore of one location removes that location, and Restore app defaults clears them")
    }

    // MARK: Fixes after the review of open at login, new apps and the first-start downloads

    /// Run a program in another process without holding the main thread, so the app's own main-queue work goes on.
    @MainActor static func runAside(_ exe: String, _ arguments: [String]) async throws -> Int32 {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: exe)
        process.arguments = arguments
        process.standardOutput = FileHandle.nullDevice
        process.standardError = FileHandle.nullDevice
        try process.run()
        while process.isRunning { try await Task.sleep(nanoseconds: 50_000_000) }
        return process.terminationStatus
    }
    /// Save preferences.json the way an earlier version does: without the keys it does not know.
    static func rewriteAsOlder(_ state: URL) throws {
        let url = state.appendingPathComponent("preferences.json")
        guard var json = try JSONSerialization.jsonObject(with: Data(contentsOf: url)) as? [String: Any] else {
            throw Problem("Unreadable fixture preferences.")
        }
        for key in ["openAtLogin", "appliedScopes", "appliedFolders", "restoredApps", "offerPacks", "pendingPacks"] {
            json.removeValue(forKey: key)
        }
        try JSONSerialization.data(withJSONObject: json, options: [.prettyPrinted, .sortedKeys]).write(to: url, options: .atomic)
    }
    /// Whether an element of the interface is drawn: present, not hidden, with a box on the page.
    @MainActor static func drawn(_ host: Application, _ id: String) async -> Bool {
        await js(host, "(() => { const e = el('\(id)'); return !!e && e.getClientRects().length > 0; })()") as? Bool == true
    }
    /// The Settings page's Refresh of the installed apps, and the look for apps that it starts, until that has ended.
    @MainActor static func refreshApps(_ host: Application) async {
        _ = await jsUntil(host, "!working", 30)
        let before = await js(host, "(() => { const g = viewGeneration; el('refreshApps').click(); return g; })()") as? Int ?? 0
        _ = await jsUntil(host, "viewGeneration > \(before) && !working", 60)
    }
    /// Whether the Launcher draws an app with the icon the app carries now.
    @MainActor static func tileShowsApp(_ host: Application, _ app: URL) async -> Bool {
        let id = app.standardizedFileURL.path
        for _ in 0..<80 {
            let image = try? await host.web.callAsyncJavaScript(
                "return (model.apps.find(a => a.id === id) || {}).image || ''", arguments: ["id": id], contentWorld: .page)
            if let link = image as? String, let source = host.scheme.source(of: link), source.app,
                source.url.standardizedFileURL.path == id
            {
                return true
            }
            try? await Task.sleep(nanoseconds: 100_000_000)
        }
        return false
    }
    /// Keep the calling thread busy, as long work on the app's main thread does.
    static func hold(_ seconds: TimeInterval) { Thread.sleep(forTimeInterval: seconds) }
    /// Wait until the status line holds all these texts at once.
    @MainActor static func statusHolds(_ host: Application, _ texts: [String], _ seconds: Double = 30) async -> Bool {
        let end = Date().addingTimeInterval(seconds)
        while Date() < end {
            let line = await statusText(host)
            if texts.allSatisfy({ line.contains($0) }) { return true }
            try? await Task.sleep(nanoseconds: 50_000_000)
        }
        return false
    }
    /// Open at login after the review: a choice an earlier version cannot drop, news the user can see where it is
    /// needed, the name of the System Settings pane, and a disk image told apart through the volume itself.
    @MainActor static func loginFixChecks(resources: URL, root: URL) async throws {
        var hosts = [Application]()
        defer { retire(hosts) }
        // The user turns Open at Login off. Then an earlier version saves preferences.json, dropping the keys it does not
        // know, and this version starts again.
        let older = try emptyFixture(resources, root, "older-version")
        let item = FakeLoginItem()
        let first = try startHost(older, login: item)
        hosts.append(first)
        _ = await settled(first)
        _ = await loginSwitch(first, choose: true)
        let off = item.registrations == 1 && item.unregistrations == 1 && item.state == .off
        try rewriteAsOlder(older.state)
        let later = FakeLoginItem()
        let second = try startHost(older, login: later)
        hosts.append(second)
        let ready = await settled(second)
        let secondSwitch = await loginSwitch(second)
        try check(
            off && ready && later.registrations == 0 && secondSwitch == (true, false),
            "after an earlier version saves the preferences, the user's Open at Login off stands and BetterIcon registers nothing by itself")
        retire([first, second])
        // macOS asks the user to allow BetterIcon first, at the first start. The window opens on the Launcher.
        let pane = LoginItems.pane
        let approval = try emptyFixture(resources, root, "approval-note")
        let asking = FakeLoginItem()
        asking.registers = .requiresApproval
        var shown = 0
        let asked = try startHost(approval, hidden: false, login: asking, presented: { shown += 1 })
        hosts.append(asked)
        _ = await settled(asked)
        let atStart = shown
        let noted = await jsUntil(asked, """
            page === 'launcher' && !!el('loginNotice') && !el('loginNotice').hidden
              && el('loginNotice').getClientRects().length > 0 && el('loginNoticeText').textContent.includes('\(pane)')
            """, 10)
        let said = await statusUntil(asked, "allow it in \(pane).", 10)
        // Other news comes and goes; the note stays until macOS opens BetterIcon at login.
        _ = await js(asked, "el('offerLater').click(); true")
        let news = await statusUntil(asked, "Each icon pack downloads when you choose it", 10)
        let stays = await drawn(asked, "loginNotice")
        _ = await js(asked, "el('loginSettings').click(); true")
        let opened = await waitUntil(5) { asking.settingsOpened == 1 }
        asking.state = .enabled
        asked.show()
        let gone = await jsUntil(asked, "el('loginNotice').hidden", 10)
        try check(
            atStart == 1 && noted && said && news && stays && opened && gone && asked.alertsShown == 0,
            "while macOS waits for the user to allow BetterIcon at login, a note both tabs show says where until it is allowed, and its button opens System Settings there")
        retire([asked])
        // Open at login turned on on the Settings page: while macOS waits for approval, and in a copy opened from the disk
        // image. The page tells, since it repeats the status line of Manage Icons.
        let waiting = try emptyFixture(resources, root, "approval-menu")
        let pending = FakeLoginItem()
        pending.registers = .requiresApproval
        var waitShown = 0
        let menuHost = try startHost(waiting, login: pending, presented: { waitShown += 1 })
        hosts.append(menuHost)
        _ = await settled(menuHost)
        let before = await loginSwitch(menuHost)
        let shownOnce = waitShown == 1
        _ = await loginSwitch(menuHost, choose: true)
        let revealed = await jsUntil(menuHost, """
            document.body.dataset.page === 'settings' && el('settingsStatus').getClientRects().length > 0
              && el('settingsStatus').textContent.includes('\(pane)')
            """, 10)
        let image = try emptyFixture(resources, root, "image-menu")
        let mounted = FakeLoginItem()
        mounted.unavailable = "To open BetterIcon at login, drag it into your Applications folder and open it from there."
        let imageHost = try startHost(image, login: mounted)
        hosts.append(imageHost)
        _ = await settled(imageHost)
        _ = await loginSwitch(imageHost, choose: true)
        let explained = await jsUntil(imageHost, """
            document.body.dataset.page === 'settings' && el('settingsStatus').getClientRects().length > 0
              && el('settingsStatus').textContent.includes('drag it into your Applications folder')
            """, 10)
        try check(
            before == (true, false) && shownOnce && revealed && pending.registrations == 1 && pending.settingsOpened == 1
                && explained && mounted.registrations == 0,
            "Open at login turned on on the Settings page tells its news there when it needs the user, and opens System Settings where macOS waits for approval")
        retire([menuHost, imageHost])
        // A real read-only disk image holding a copy of an app, and a copy in a writable folder. Only resource values are
        // read: nothing is registered.
        let folder = root.appendingPathComponent("disk-image")
        let content = folder.appendingPathComponent("content")
        try fm.createDirectory(at: content, withIntermediateDirectories: true)
        let bundle = try fixtureApp(
            content, "BetterIcon Copy", id: "local.bettericon.fix.disk-image", icon: resources.appendingPathComponent("BetterIcon.icns"))
        let dmg = folder.appendingPathComponent("BetterIcon-check.dmg"), mount = folder.appendingPathComponent("mount")
        try fm.createDirectory(at: mount, withIntermediateDirectories: true)
        guard
            try await runAside(
                "/usr/bin/hdiutil",
                ["create", "-quiet", "-srcfolder", content.path, "-format", "UDZO", "-volname", "BetterIconCheck", dmg.path]) == 0,
            try await runAside(
                "/usr/bin/hdiutil", ["attach", "-quiet", "-readonly", "-nobrowse", "-noautoopen", "-mountpoint", mount.path, dmg.path])
                == 0
        else { throw Problem("could not make or attach the test disk image") }
        var fromImage: String?, fromFolder: String? = "no ServiceManagement"
        if #available(macOS 13, *) {
            fromImage = SystemLoginItem(bundle: mount.appendingPathComponent("BetterIcon Copy.app")).unavailable
            fromFolder = SystemLoginItem(bundle: bundle).unavailable
        }
        var detached = try await runAside("/usr/bin/hdiutil", ["detach", "-quiet", mount.path]) == 0
        if !detached { detached = try await runAside("/usr/bin/hdiutil", ["detach", "-quiet", "-force", mount.path]) == 0 }
        try check(
            fromImage?.contains("drag it into your Applications folder") == true && fromFolder == nil && detached,
            "a copy opened from a read-only disk image is asked to move to Applications before it opens at login, and a copy in a writable folder is not")
    }
    /// New apps after the review: a folder included after the Apply, copies of apps that keep their original icon, new
    /// apps with an icon of their own, locations no Apply covered, a copy written in listing order, an app only a sweep can
    /// find, an icon removed while a second look is on its way, the copy-finished test, and a pass that should end.
    @MainActor static func newAppFixChecks(resources: URL, root: URL) async throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let teal = try paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1))
        let magenta = try paint(root.appendingPathComponent("magenta.png"), NSColor(srgbRed: 0.8, green: 0.1, blue: 0.6, alpha: 1))
        let pack = Pack(
            id: "Checks/Teal", name: "Teal", author: "Checks",
            icons: Dictionary(uniqueKeysWithValues: Craft.names.map { ($0, teal) }))
        var hosts = [Application]()
        defer { retire(hosts) }
        struct Fixture {
            let install: Installation, user: URL, all: URL, folder: URL
            var store: URL { install.state.appendingPathComponent("App Icons") }
        }
        func appID(_ f: Fixture, _ name: String) -> String {
            "local.bettericon.fix.\(f.folder.lastPathComponent)-\(name.lowercased())"
        }
        /// Apply or restore as the app does: review, perform, then save the result with the preferences.
        @discardableResult func change(
            _ f: Fixture, _ chosen: Pack, scope: Scope?, restore: Bool = false, only: String? = nil, extra: [URL] = []
        ) throws -> IconResult {
            let store = AppIcons(f.store)
            let found = f.install.catalog.discover(extraFolders: extra)
            let plan = store.review(apps: found, pack: chosen, scope: scope, restore: restore, only: only)
            let result = try store.perform(plan, apps: found, pack: chosen, wait: 10)
            guard result.errors.isEmpty else { throw Problem("the fixture change failed: " + result.errors.joined(separator: " / ")) }
            _ = try updatePreferences(f.install.state) {
                if restore { $0.defaultPaths.formUnion(result.defaults) } else { $0.defaultPaths.subtract(result.changed) }
                $0.noteApplied(plan, result, pack: chosen)
            }
            return result
        }
        /// Apps in each location, with the teal pack applied everywhere. `folders` are included before the Apply.
        func setup(_ name: String, shared: [String], personal: [String] = [], folders: [URL] = []) throws -> Fixture {
            let folder = root.appendingPathComponent(name)
            let user = folder.appendingPathComponent("Applications"), all = folder.appendingPathComponent("Shared")
            for apps in [user, all] { try fm.createDirectory(at: apps, withIntermediateDirectories: true) }
            let f = Fixture(install: try Installation(resources: resources, fixture: folder), user: user, all: all, folder: folder)
            for (apps, names) in [(all, shared), (user, personal)] {
                for app in names { _ = try fixtureApp(apps, app, id: appID(f, app), icon: icon) }
            }
            if !folders.isEmpty { _ = try updatePreferences(f.install.state) { $0.folders = folders } }
            try change(f, pack, scope: nil)
            return f
        }
        func build(_ f: Fixture, _ name: String, version: String = "1") throws -> URL {
            try release(f.folder, name, id: appID(f, name), icon: icon, version: version)
        }
        /// A release that carries an icon the user gave it, as a Finder copy of a customised bundle does.
        func own(_ f: Fixture, _ name: String) throws -> URL {
            let made = try build(f, name)
            try setIconElsewhere(magenta, made)
            return made
        }
        func arrive(_ f: Fixture, _ folder: URL, _ name: String) throws -> URL {
            let app = folder.appendingPathComponent(name + ".app")
            try launcherInstall(app, with: build(f, name))
            return app
        }
        func path(_ app: URL) -> String { app.standardizedFileURL.path }
        func untouched(_ f: Fixture, _ apps: [URL]) -> Bool { apps.allSatisfy { clean($0) && record(f.store, path($0)) == nil } }

        // Apply Everywhere, then the user includes a folder that already holds ArtCraft apps, as the Settings page's row
        // for another apps folder does: add it, save it, and look for apps again.
        let one = try setup("1-included", shared: ["FilmCraft"])
        let host = try startHost(one.install)
        hosts.append(host)
        _ = await settled(host)
        let work = one.folder.appendingPathComponent("Work Apps")
        try fm.createDirectory(at: work, withIntermediateDirectories: true)
        let grid = try fixtureApp(work, "GridCraft", id: appID(one, "GridCraft"), icon: icon)
        let light = try fixtureApp(work, "LightCraft", id: appID(one, "LightCraft"), icon: icon)
        host.prefs.folders.append(work)
        _ = try updatePreferences(one.install.state) { $0.folders.append(work) }
        await refreshApps(host)
        let found = await jsUntil(host, "model.apps.some(a => a.name === 'GridCraft') && model.apps.some(a => a.name === 'LightCraft') && !working")
        try await Task.sleep(nanoseconds: 3_000_000_000)
        let quiet = await statusText(host)
        let waited = untouched(one, [grid, light]) && !quiet.contains("Gave your")
        // The next Apply covers that folder: its apps take the pack, and an app installed there afterwards gets it too.
        try change(one, pack, scope: nil, extra: [work])
        await refreshApps(host)
        _ = await settled(host)
        let texture = try arrive(one, work, "TextureCraft")
        let adopted = await waitUntil(30) { !clean(texture) }
        try check(
            found && waited && !clean(grid) && !clean(light) && adopted && host.alertsShown == 0,
            "apps already in a folder included after the last Apply wait for the next Apply, which covers that folder for new apps")
        retire([host])

        // The user restores GridCraft and LightCraft one at a time, as the right-click Restore does. Then they rename
        // GridCraft to keep two versions, duplicate it, and move LightCraft to the other Applications folder.
        let two = try setup("2-restored", shared: ["FilmCraft", "GridCraft", "LightCraft"])
        let second = try startHost(two.install)
        hosts.append(second)
        _ = await settled(second)
        let gridApp = two.all.appendingPathComponent("GridCraft.app"), lightApp = two.all.appendingPathComponent("LightCraft.app")
        try change(two, .defaults, scope: nil, restore: true, only: "GridCraft")
        try change(two, .defaults, scope: nil, restore: true, only: "LightCraft")
        let restored = clean(gridApp) && clean(lightApp)
        let renamed = two.all.appendingPathComponent("GridCraft 0.23.app"), copy = two.all.appendingPathComponent("GridCraft copy.app")
        let moved = two.user.appendingPathComponent("LightCraft.app")
        guard try await runAside("/bin/mv", [gridApp.path, renamed.path]) == 0,
            try await runAside("/usr/bin/ditto", [renamed.path, copy.path]) == 0,
            try await runAside("/bin/mv", [lightApp.path, moved.path]) == 0
        else { throw Problem("could not rename, duplicate or move the restored apps") }
        // A new app beside them still gets the pack.
        let beside = try arrive(two, two.all, "TextureCraft")
        let control = await waitUntil(30) { !clean(beside) }
        try await Task.sleep(nanoseconds: 2_000_000_000)
        try check(
            restored && control && untouched(two, [renamed, copy, moved]) && second.alertsShown == 0,
            "an app the user restored one at a time keeps its original icon when it is renamed, duplicated or moved to the other Applications folder")
        retire([second])

        // DeckCraft and GridCraft arrive with an icon of the user's own. Then ArtCraft Launcher updates DeckCraft, and the
        // user removes GridCraft's icon in Finder.
        let three = try setup("3-own-icon", shared: ["FilmCraft"])
        let third = try startHost(three.install)
        hosts.append(third)
        _ = await settled(third)
        let deck = three.all.appendingPathComponent("DeckCraft.app"), ownGrid = three.all.appendingPathComponent("GridCraft.app")
        try copyInstall(deck, with: own(three, "DeckCraft"))
        try copyInstall(ownGrid, with: own(three, "GridCraft"))
        let noted = await waitUntil(30) {
            (storedPrefs(three.install)?.defaultPaths ?? []).isSuperset(of: [path(deck), path(ownGrid)])
        }
        let drawnOwn = await tileShowsApp(third, deck)
        try launcherUpdate(deck, with: build(three, "DeckCraft", version: "2"))
        try setIconElsewhere(nil, ownGrid)
        let next = try arrive(three, three.all, "TextureCraft")
        let given = await waitUntil(30) { !clean(next) }
        try await Task.sleep(nanoseconds: 2_000_000_000)
        try check(
            noted && drawnOwn && given && untouched(three, [deck, ownGrid]) && third.alertsShown == 0,
            "a new app that arrived with an icon of the user's own keeps its original icon after its next update, or once that icon is removed, and the Launcher draws the icon it carries")
        retire([third])

        // Restore app defaults, then an Apply of one app, as `--apply … --app FilmCraft --scope shared` does. SoundCraft, in
        // the location no Apply covers, carries an icon of the user's own.
        let four = try setup("4-one-app", shared: ["FilmCraft"], personal: ["PhotoCraft"])
        try change(four, .defaults, scope: nil, restore: true)
        try change(four, pack, scope: .shared, only: "FilmCraft")
        let none = storedPrefs(four.install)?.appliedScopes == [] && storedPrefs(four.install)?.appliedPack == pack.id
        let sound = four.user.appendingPathComponent("SoundCraft.app")
        try copyInstall(sound, with: own(four, "SoundCraft"))
        let fourth = try startHost(four.install)
        hosts.append(fourth)
        _ = await settled(fourth)
        let lone = try arrive(four, four.all, "GridCraft")
        try await Task.sleep(nanoseconds: 3_000_000_000)
        let drawnSound = await tileShowsApp(fourth, sound)
        try check(
            none && untouched(four, [lone]) && drawnSound && fourth.alertsShown == 0,
            "after Restore app defaults an Apply of one app gives no new app the pack, and the Launcher draws an icon of the user's own on an app outside the covered locations")
        retire([fourth])

        // An earlier version saves preferences.json without the recorded locations: BetterIcon does not guess them again.
        let five = try setup("5-dropped", shared: ["FilmCraft"], personal: ["PhotoCraft"])
        let fifth = try startHost(five.install)
        hosts.append(fifth)
        _ = await settled(fifth)
        try rewriteAsOlder(five.install.state)
        let after = try arrive(five, five.all, "GridCraft")
        try await Task.sleep(nanoseconds: 3_000_000_000)
        try check(
            untouched(five, [after]) && fifth.alertsShown == 0,
            "once an earlier version has dropped the recorded locations from the preferences, new apps wait for the next Apply instead of a guess")
        retire([fifth])

        // Another process copies GridCraft into place in the order an APFS folder lists a bundle, Info.plist last, after a
        // pause in which BetterIcon looks at the half-copied bundle.
        let six = try setup("6-listing-order", shared: ["FilmCraft"])
        let sixth = try startHost(six.install)
        hosts.append(sixth)
        _ = await settled(sixth)
        let source = try build(six, "GridCraft").appendingPathComponent("Contents").path
        let target = six.all.appendingPathComponent("GridCraft.app")
        let contents = target.appendingPathComponent("Contents").path
        let script = "mkdir -p '\(contents)' && ditto '\(source)/_CodeSignature' '\(contents)/_CodeSignature'"
            + " && ditto '\(source)/MacOS' '\(contents)/MacOS' && ditto '\(source)/Resources' '\(contents)/Resources'"
            + " && sleep 3 && cp '\(source)/Info.plist' '\(contents)/Info.plist'"
        let copied = try await runAside("/bin/sh", ["-c", script]) == 0
        let whole = await waitUntil(20) { !clean(target) }
        let tile = await jsUntil(sixth, "model.apps.some(a => a.name === 'GridCraft')", 10)
        try check(
            copied && whole && tile && record(six.store, path(target))?["art"] != nil,
            "a new app copied in with its Info.plist last gets the pack and joins the Launcher once the copy is whole")
        retire([sixth])

        // An included folder that is missing at the Apply appears later with an app already in it, before anything watches
        // it, as when ArtCraft Launcher creates a first personal Applications folder to install into.
        let late = root.appendingPathComponent("7-sweep/Later apps")
        let seven = try setup("7-sweep", shared: ["FilmCraft"], folders: [late])
        let interval = Application.sweepInterval
        Application.sweepInterval = 1.5
        let seventh = try startHost(seven.install)
        Application.sweepInterval = interval
        hosts.append(seventh)
        _ = await settled(seventh)
        let staging = seven.folder.appendingPathComponent("New folder")
        try fm.createDirectory(at: staging, withIntermediateDirectories: true)
        try launcherInstall(staging.appendingPathComponent("GridCraft.app"), with: build(seven, "GridCraft"))
        guard try await runAside("/bin/mv", [staging.path, late.path]) == 0 else { throw Problem("could not move the folder in") }
        let swept = await waitUntil(20) { !clean(late.appendingPathComponent("GridCraft.app")) }
        let joined = await jsUntil(seventh, "model.apps.some(a => a.name === 'GridCraft')", 10)
        try check(
            swept && joined,
            "an app in an apps folder that appeared with the app already in it is found and given the pack by the next sweep")
        retire([seventh])

        // The user removes FilmCraft's icon in Finder while BetterIcon's main thread is busy for a moment, and another
        // change on the app arrives meanwhile, so a second look is on its way before the first is saved.
        let eight = try setup("8-race", shared: ["FilmCraft"])
        let eighth = try startHost(eight.install)
        hosts.append(eighth)
        _ = await settled(eighth)
        let film = eight.all.appendingPathComponent("FilmCraft.app")
        try await Task.sleep(nanoseconds: 1_000_000_000)
        try setIconElsewhere(nil, film)
        try await Task.sleep(nanoseconds: 800_000_000)
        let filmPath = film.path
        DispatchQueue.global().asyncAfter(deadline: .now() + 0.2) { _ = try? run("/usr/bin/touch", [filmPath]) }
        hold(2)
        let saved = await waitUntil(15) { storedPrefs(eight.install)?.defaultPaths.contains(path(film)) == true }
        try await Task.sleep(nanoseconds: 2_000_000_000)
        let line = await statusText(eighth)
        try check(
            saved && untouched(eight, [film]) && !line.contains("new app FilmCraft"),
            "an icon removed in Finder stays removed while a second look at the app is on its way")
        retire([eighth])

        // A bundle still being copied: its executable exists with no bytes yet, signed or not.
        let store = try scene(root, "9-complete")
        let signed = try fixtureApp(store.root, "GridCraft", id: "local.bettericon.fix.complete-grid", icon: icon)
        let signedExe = signed.appendingPathComponent("Contents/MacOS/Example")
        let unsigned = store.root.appendingPathComponent("PdfCraft.app")
        let unsignedExe = unsigned.appendingPathComponent("Contents/MacOS/Example")
        try fm.createDirectory(at: unsignedExe.deletingLastPathComponent(), withIntermediateDirectories: true)
        try fm.copyItem(at: URL(fileURLWithPath: "/usr/bin/true"), to: unsignedExe)
        guard try run("/usr/bin/codesign", ["--remove-signature", unsignedExe.path]) == 0 else {
            throw Problem("could not make an unsigned executable")
        }
        try PropertyListSerialization.data(
            fromPropertyList: ["CFBundleIdentifier": "local.bettericon.fix.complete-pdf", "CFBundleExecutable": "Example",
                "CFBundlePackageType": "APPL"], format: .xml, options: 0
        ).write(to: unsigned.appendingPathComponent("Contents/Info.plist"))
        func emptied(_ exe: URL, _ body: () -> Bool) throws -> Bool {
            let bytes = try Data(contentsOf: exe)
            let handle = try FileHandle(forWritingTo: exe)
            try handle.truncate(atOffset: 0)
            try handle.close()
            let answer = body()
            let back = try FileHandle(forWritingTo: exe)
            try back.write(contentsOf: bytes)
            try back.close()
            return answer
        }
        let wholeSigned = AppIcons.complete(signed), wholeUnsigned = AppIcons.complete(unsigned)
        let emptySigned = try emptied(signedExe) { AppIcons.complete(signed) }
        let emptyUnsigned = try emptied(unsignedExe) { AppIcons.complete(unsigned) }
        try check(
            wholeSigned && wholeUnsigned && !emptySigned && !emptyUnsigned && AppIcons.complete(signed),
            "a bundle still being copied, whose executable exists with no bytes yet, does not count as whole, signed or not")

        // A pass that should end, as when BetterIcon quits, looks at no further app, not even a new app's signature.
        let p = try scene(root, "10-stop")
        _ = try fixtureApp(p.all, "FilmCraft", id: "local.bettericon.fix.stop-film", icon: icon)
        try p.apply(pack)
        let copying = try fixtureApp(p.all, "GridCraft", id: "local.bettericon.fix.stop-grid", icon: icon)
        try fm.removeItem(at: copying.appendingPathComponent("Contents/Resources/Original.icns"))
        let adopt = Adoption(pack: pack.id, art: pack.icons, scopes: [.personal, .shared], roots: p.catalog.roots())
        let art = pack.icons.mapValues(\.path)
        let looked = try p.store.reconcile(p.apps(), appliedPack: pack.id, defaultPaths: [], appliedArt: art, adopt: adopt)
        let stopped = try p.store.reconcile(
            p.apps(), appliedPack: pack.id, defaultPaths: [], appliedArt: art, adopt: adopt, stop: { true })
        try check(
            looked.waiting == [path(copying)] && stopped.waiting.isEmpty && stopped.adopted.isEmpty && clean(copying),
            "a pass that should end, as when BetterIcon quits, looks at no further new app")
    }
    /// The first-start downloads after the review: an upgrade that never saved preferences, GitHub out of reach, progress
    /// where the offer was answered, a quit midway, news beside the progress, and the smallest Launcher.
    @MainActor static func offerFixChecks(resources: URL, root: URL) async throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let seed = try PublishedPacks(resources: resources, state: root.appendingPathComponent("size-cache")).list()
        let total = seed.filter { !$0.isDefault && !$0.personal && !$0.expanded }.count
        var hosts = [Application]()
        defer { retire(hosts) }
        /// The pack list the helper returns once these packs are downloaded.
        func marked(_ ids: [String]) -> [Pack] {
            seed.map { pack in
                var copy = pack
                if ids.contains(pack.id) { copy.status = "Downloaded" }
                return copy
            }
        }
        func paced(_ delay: TimeInterval, _ tally: Tally) -> (String) throws -> [Pack] {
            { id in
                Thread.sleep(forTimeInterval: delay)
                tally.add(id)
                return marked(tally.all)
            }
        }
        // An upgrade from a version that saved preferences only once something was changed: it left its lock file.
        let quiet = try emptyFixture(resources, root, "lock-only")
        try fm.createDirectory(at: quiet.state.appendingPathComponent("pack-cache"), withIntermediateDirectories: true)
        guard fm.createFile(atPath: quiet.state.appendingPathComponent("launcher.lock").path, contents: nil) else {
            throw Problem("could not create the lock file")
        }
        let quietHost = try startHost(quiet, acquire: { _ in throw Problem("no download expected") })
        hosts.append(quietHost)
        let quietReady = await settled(quietHost)
        let noOffer = await jsUntil(quietHost, "el('offer').hidden && model.downloadOffer === undefined", 5)
        try check(
            quietReady && noOffer && storedPrefs(quiet)?.offerPacks == nil,
            "an upgrade from a version that never saved preferences is not offered the downloads")
        retire([quietHost])
        // No connection to GitHub: the helper's own acquire, through a proxy on this Mac that refuses every connection, so
        // nothing leaves the Mac.
        let offline = try emptyFixture(resources, root, "offline")
        setenv("HTTPS_PROXY", "http://127.0.0.1:9", 1)
        setenv("https_proxy", "http://127.0.0.1:9", 1)
        let offHost = try startHost(offline)
        hosts.append(offHost)
        _ = await jsUntil(offHost, "!el('offer').hidden && !working")
        _ = await js(offHost, "el('offerDownload').click(); true")
        var line = ""
        let end = Date().addingTimeInterval(90)
        while Date() < end {
            line = await statusText(offHost)
            if line.contains("Couldn’t download") { break }
            try await Task.sleep(nanoseconds: 100_000_000)
        }
        unsetenv("HTTPS_PROXY")
        unsetenv("https_proxy")
        let banner = await js(offHost, "el('offerProgressText') ? el('offerProgressText').textContent : ''") as? String ?? ""
        try check(
            line.count < 250 && !line.lowercased().contains("http") && line.components(separatedBy: "reach GitHub").count == 2
                && banner == line && offHost.alertsShown == 0,
            "when GitHub cannot be reached, the downloads end at once with one short sentence that names no address")
        retire([offHost])
        // How failures read: the helper passes on Go's errors, which name whole addresses. The outcome groups packs by
        // cause, with up to three names for each.
        let request = DownloadFailure(
            Problem("Get \"https://raw.githubusercontent.com/o/r/f484f06a/Pack/GridCraft.png\": stream error: stream ID 3; INTERNAL_ERROR"))
        let status = DownloadFailure(Problem("Artwork service returned HTTP 404"))
        let checksum = DownloadFailure(Problem("Artwork checksum differs: Craft-Icons-Example/Pack/GridCraft.png"))
        let failed = (1...5).map { (title: "Pack \($0)", cause: status.cause) } + [(title: "Pack 6", cause: checksum.cause)]
        let outcome = DownloadFailure.summary(downloaded: 26, of: 32, failed: failed, unreachable: false)
        try check(
            request.unreachable && !status.unreachable && status.cause == "GitHub answered with HTTP 404"
                && !checksum.unreachable && checksum.cause == "its artwork didn’t match the published checksum"
                && outcome == "Downloaded 26 of 32 icon packs. Couldn’t download Pack 1, Pack 2, Pack 3 and 2 more: GitHub answered with HTTP 404. Couldn’t download Pack 6: its artwork didn’t match the published checksum. Choose a pack to try it again.",
            "a failed download is told in a few plain words by cause, with at most three pack names for each and no address")
        // Download on the Launcher tab; BetterIcon quits while the fourth pack downloads, then starts again.
        let resumed = try emptyFixture(resources, root, "resume")
        let gate = DispatchSemaphore(value: 0)
        let before = Tally(), after = Tally()
        let quitting: (String) throws -> [Pack] = { id in
            if before.all.count >= 3 {
                _ = gate.wait(timeout: .now() + 120)
                throw Problem("dial tcp: connection refused")
            }
            Thread.sleep(forTimeInterval: 0.3)
            before.add(id)
            return marked(before.all)
        }
        let first = try startHost(resumed, acquire: quitting)
        hosts.append(first)
        _ = await jsUntil(first, "!el('offer').hidden && !working")
        first.show()
        _ = await js(first, "el('offerDownload').click(); true")
        let progress = await jsUntil(first, """
            page === 'launcher' && !el('offerProgress').hidden && el('offerProgress').getClientRects().length > 0
              && el('offerProgressText').textContent.includes('Downloading icon pack')
            """, 10)
        let stuck = await waitUntil(20) { before.all.count == 3 }
        try await Task.sleep(nanoseconds: 1_000_000_000)
        let left = storedPrefs(resumed)?.pendingPacks ?? []
        let second = try startHost(resumed, acquire: paced(0.01, after))
        hosts.append(second)
        let finished = await statusUntil(second, "Downloaded \(total - 3) icon packs.", 60)
        try check(
            progress && stuck && left.count == total - 3 && finished && Set(after.all) == Set(left)
                && Set(after.all + before.all).count == total && storedPrefs(resumed)?.pendingPacks == nil,
            "the downloads show their progress on the tab where Download was chosen, and those a quit interrupted go on at the next start")
        retire([first, second])
        gate.signal()
        // A themed app, and an offer still open from an earlier start: the downloads' progress and other news share the
        // status line, and how the downloads ended stays until it is closed.
        let folder = root.appendingPathComponent("news")
        for name in ["Applications", "Shared"] {
            try fm.createDirectory(at: folder.appendingPathComponent(name), withIntermediateDirectories: true)
        }
        let teal = try paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1))
        let film = try fixtureApp(folder.appendingPathComponent("Shared"), "FilmCraft", id: "local.bettericon.fix.news-film", icon: icon)
        let themed = try Installation(resources: resources, fixture: folder)
        let tealPack = Pack(id: "Checks/Teal", name: "Teal", author: "Checks", icons: ["FilmCraft": teal])
        let store = AppIcons(themed.state.appendingPathComponent("App Icons"))
        let found = themed.catalog.discover()
        let plan = store.review(apps: found, pack: tealPack, scope: nil, restore: false)
        let result = try store.perform(plan, apps: found, pack: tealPack)
        _ = try updatePreferences(themed.state) {
            $0.defaultPaths.subtract(result.changed)
            $0.noteApplied(plan, result, pack: tealPack)
            $0.offerPacks = true
        }
        let newsHost = try startHost(themed, acquire: paced(0.25, Tally()))
        hosts.append(newsHost)
        _ = await jsUntil(newsHost, "!el('offer').hidden && !working")
        _ = await js(newsHost, "el('offerDownload').click(); true")
        _ = await statusUntil(newsHost, "Downloading icon pack", 10)
        try launcherUpdate(film, with: release(folder, "FilmCraft", id: "local.bettericon.fix.news-film", icon: icon, version: "2"))
        let both = await statusHolds(newsHost, ["Put your icon back on FilmCraft", "Downloading icon pack"], 20)
        let ended = await statusUntil(newsHost, "Downloaded \(total) icon packs.", 60)
        try launcherUpdate(film, with: release(folder, "FilmCraft", id: "local.bettericon.fix.news-film", icon: icon, version: "3"))
        let kept = await statusHolds(newsHost, ["Put your icon back on FilmCraft", "Downloaded \(total) icon packs."], 20)
        _ = await js(newsHost, "el('offerClose').click(); true")
        let closed = await jsUntil(newsHost, "el('offer').hidden && !el('status').textContent.includes('Downloaded')", 10)
        try check(
            both && ended && kept && closed && newsHost.alertsShown == 0,
            "the downloads' progress and other news share the status line, and how the downloads ended stays until it is closed")
        retire([newsHost])
        // The offer at the Launcher's smallest size, with an app to launch.
        let small = try emptyFixture(resources, root, "small-launcher")
        _ = try fixtureApp(
            root.appendingPathComponent("small-launcher/Shared"), "FilmCraft", id: "local.bettericon.fix.small-film", icon: icon)
        let smallHost = try startHost(small, acquire: { _ in throw Problem("no download expected") })
        hosts.append(smallHost)
        _ = await jsUntil(smallHost, "!el('offer').hidden && model.apps.length === 1 && !working")
        smallHost.show()
        smallHost.window.setFrame(NSRect(origin: smallHost.window.frame.origin, size: PopupTab.launcher.minimum), display: true)
        let fits = await jsUntil(smallHost, """
            (() => {
              if (innerWidth !== 300 || innerHeight !== 260 || page !== 'launcher' || el('offer').hidden) return false;
              const tile = el('apps').querySelector('.tile'), grid = el('apps').getBoundingClientRect();
              if (!tile) return false;
              const r = tile.getBoundingClientRect();
              return r.height > 0 && r.top >= grid.top - 0.5 && r.bottom <= grid.bottom + 0.5 && r.bottom <= innerHeight;
            })()
            """, 10)
        let choose = await drawn(smallHost, "offerChoose")
        try check(
            fits && choose,
            "at the Launcher's smallest size the offer takes one line and the first row of apps stays in view")
    }
    // MARK: WebP pack artwork, and art for the file types outside BetterIcon's list

    /// The WebP fixtures of the spec (webp-spec.md, Appendix A). All are synthetic. A16 is a 16 pixel blue PNG.
    static let webpFixtures: [String: String] = [
        "A1": "UklGRoYAAABXRUJQVlA4WAoAAAAQAAAAHwAAHwAAQUxQSBQAAAABUNq2AZP/nw4sHCwiJoAZGv+td1ZQOCBMAAAA0AMAnQEqIAAgAADAEiWgAgAvwH4AfsB/gDK+UsIF+KQ22wf7OtcAAP7+ex//8gr//H8n//jjOf//azf//7eqPCwi1MICOKos6fgAAA==",
        "A2": "UklGRioAAABXRUJQVlA4TB0AAAAvH8AHEA8wPMM9KPMf8BDTEPqXdpsCEf2fAHq95QA=",
        "A3": "UklGRogAAABXRUJQVlA4WAoAAAACAAAADwAADwAAQU5JTQYAAAAAAAAAAABBTk1GKgAAAAAAAAAAAA8AAA8AAGQAAAJWUDhMEQAAAC8PwAMAB1Cechel/4GI6H8AAEFOTUYqAAAAAAAAAAAADwAADwAAZAAAAFZQOEwRAAAALw/AAwAHUK2ilLv/gYjofwAA",
        "A4": "UklGRiwAAABXRUJQVlA4TB8AAAAvD8ADECDStpl/00eF5/M//wKCwnTPm4DCiH/GTPwDAA==",
        "A5": "UklGRnQAAABXRUJQVlA4WAoAAAAQAAAADwAADwAAQUxQSBMAAAABINK2ufQ7Hxocj4gJQKc9V7QHAFZQOCA6AAAAcAEAnQEqEAAQAADAEiWgAnQBiEAA/vwu///q+H/8SS//7t1//3nrn/+6iv/q6L/+rnX//5Yh3wAAAA==",
        "A6": "UklGRkAAAABXRUJQVlA4IDQAAAAwAgCdASoQABAAAMASJaACdLoB+AH4AARoAAD++iGX/3easNN39a3/9aOfron+tHP/WVgA",
        "A7": "UklGRlIAAABXRUJQVlA4WAoAAAASAAAAAAAAAAAAQU5JTQYAAAD/////AABBTk1GJgAAAAAAAAAAAAAAAAAAAGQAAABWUDhMDQAAAC8AAAAQBxAREYiI/gcA",
        "A8": "UklGRiwAAABXRUJQVlA4TB8AAAAvD8ADECDStpl/00eF5w==",
        "A9": "UklGRiwAAABXRUJQ",
        "A10": "iVBORw0KGgoAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
        "A11": "UklGRhgAAABXRUJQVlA4TAwAAAAvh9MAAChAAfrf/wA=",
        "A12": "UklGRioAAABXRUJQVlA4TB0AAAAvH8AHEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
        "A13": "UklGRhgAAABXRUJQVlA4TAwAAAAvH8AHAChAAfrf/wA=",
        "A14": "UklGRhgAAABXRUJQVlA4TAwAAAAvH8AHEOh/AQpQwAA=",
        "A15": "UklGRnwAAABXRUJQVlA4WAoAAAASAAAAHwAAHwAAQU5JTQYAAAAAAAAAAABBTk1GJAAAAAAAAAAAAB8AAB8AAGQAAABWUDhMDAAAAC8fwAcAKEAB+t//AEFOTUYkAAAAAAAAAAAAHwAAHwAAZAAAAFZQOEwMAAAALx/ABwAoQP8L0P8A",
        "A16": "iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAYAAAAf8/9hAAAAHUlEQVR42mNkYPj/n4ECwMRAIRg1YNSAUQMGiwEAVm8CHr3k3X0AAAAASUVORK5CYII=",
    ]
    static func webp(_ id: String) -> Data { Data(base64Encoded: webpFixtures[id] ?? "") ?? Data() }
    /// Files under a folder, by path inside it.
    @discardableResult static func folder(_ dir: URL, _ files: [String: Data]) throws -> URL {
        try fm.createDirectory(at: dir, withIntermediateDirectories: true)
        for (path, data) in files {
            let url = dir.appendingPathComponent(path)
            try fm.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            try data.write(to: url)
        }
        return dir
    }
    static func contents(_ file: URL?) -> Data? { file.flatMap { try? Data(contentsOf: $0) } }
    /// The spec's 32 pixel test square kept as PNG: transparent edges around an opaque red centre.
    static func isSquare(_ file: URL?) -> Bool {
        guard let file, file.pathExtension == "png", let data = try? Data(contentsOf: file),
            let pixels = NSBitmapImageRep(data: data), pixels.pixelsWide == 32, pixels.pixelsHigh == 32,
            let corner = pixels.colorAt(x: 1, y: 1), let center = pixels.colorAt(x: 16, y: 16)
        else { return false }
        return corner.alphaComponent == 0 && center.alphaComponent == 1 && center.redComponent > 0.75
            && center.greenComponent < 0.4
    }
    /// The message of the error an action throws, or "" when it throws none.
    static func failure(_ action: () throws -> Void) -> String {
        do { try action() } catch { return error.localizedDescription }
        return ""
    }
    /// What a tool prints.
    static func output(_ exe: String, _ arguments: [String], in dir: URL? = nil) throws -> String {
        let p = Process(), pipe = Pipe()
        p.executableURL = URL(fileURLWithPath: exe)
        p.arguments = arguments
        p.currentDirectoryURL = dir
        p.standardOutput = pipe
        p.standardError = FileHandle.nullDevice
        try p.run()
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        p.waitUntilExit()
        return String(decoding: data, as: UTF8.self)
    }
    /// The names in a ZIP, sorted.
    static func zipNames(_ zip: URL) throws -> [String] {
        try output("/usr/bin/unzip", ["-Z1", zip.path]).split(separator: "\n").map(String.init).sorted()
    }
    static func marked(_ file: URL) -> Bool { (try? attribute(FolderIcons.marker, file)) != nil }
    static func markedUnlisted(_ file: URL) -> Bool { (try? attribute(FolderIcons.unlistedMarker, file)) != nil }
    /// Give a file another app the way Get Info's Open with does, or take that choice away with nil.
    static func openWith(_ file: URL, _ app: URL?, id: String = "") throws {
        guard let app else { return try putAttribute(FileOpeners.openWith, nil, file) }
        let plist: [String: Any] = ["version": 0, "path": app.path, "bundleidentifier": id]
        try putAttribute(
            FileOpeners.openWith, PropertyListSerialization.data(fromPropertyList: plist, format: .binary, options: 0), file)
    }

    /// WebP pack artwork: the byte rule, personal imports and exports, published packs through the helper's list, app
    /// icons and folder icons. No network.
    static func webpChecks(resources: URL, root: URL) throws {
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        let state = root.appendingPathComponent("State")
        let published = try PublishedPacks(resources: resources, state: state)
        let formats = published.formats
        let lib = try PackLibrary(state.appendingPathComponent("Packs"))
        lib.formats = formats
        let blue = try paint(root.appendingPathComponent("blue.png"), NSColor(srgbRed: 0.1, green: 0.2, blue: 0.9, alpha: 1))
        let bluePNG = try Data(contentsOf: blue)
        func imported(_ source: URL) throws -> Pack {
            let id = try lib.importPack(source)
            guard let pack = lib.visible([]).first(where: { $0.id == id }) else { throw Problem("the imported pack is missing") }
            return pack
        }
        let usable = ["A1", "A2", "A4", "A5", "A6", "A12", "A13", "A14"]
        let refused = [
            "A3": Artwork.webpAnimated, "A7": Artwork.webpAnimated, "A15": Artwork.webpAnimated, "A8": Artwork.webpDamaged,
            "A9": Artwork.webpDamaged, "A10": Artwork.webpMislabeled, "A11": Artwork.webpOversized,
        ]
        try check(
            usable.allSatisfy { Artwork.webpProblem(webp($0), length: webp($0).count) == nil }
                && refused.allSatisfy { Artwork.webpProblem(webp($0.key), length: webp($0.key).count) == $0.value },
            "the WebP byte rule passes the usable fixtures and gives each refused one its cause")
        let a12 = try folder(root.appendingPathComponent("A12"), ["damaged.webp": webp("A12")]).appendingPathComponent("damaged.webp")
        try check(
            Artwork.problem(a12) == nil && (try? Artwork.validate(webp("A12"), ext: "webp")) != nil,
            "on the Mac a WebP damaged behind a valid header is not detected: ImageIO reads fixture A12 without an error")
        let damagedTwin = try imported(folder(
            root.appendingPathComponent("Damaged twin"), ["PhotoCraft.webp": webp("A8"), "PhotoCraft.png": bluePNG]))
        try check(contents(damagedTwin.icons["PhotoCraft"]) == bluePNG, "A damaged WebP gives way to the PNG of the same icon")
        let alone = failure { _ = try lib.importPack(folder(root.appendingPathComponent("Damaged alone"), ["PhotoCraft.webp": webp("A8")])) }
        try check(alone.hasPrefix("PhotoCraft: The WebP file is damaged or incomplete."), "A damaged WebP alone is refused")
        let animated = failure { _ = try lib.importPack(folder(root.appendingPathComponent("Animated"), ["PhotoCraft.webp": webp("A15")])) }
        let oneFrame = failure { _ = try lib.importPack(folder(root.appendingPathComponent("One frame"), ["FilmCraft.webp": webp("A7")])) }
        let chosen = failure { _ = try Artwork.validate(webp("A7"), ext: "webp") }
        let animatedTwin = try imported(folder(
            root.appendingPathComponent("Animated twin"), ["PhotoCraft.webp": webp("A15"), "PhotoCraft.png": bluePNG]))
        try check(
            animated == "PhotoCraft: Animated WebP artwork is not supported. Choose a still image."
                && oneFrame == "FilmCraft: Animated WebP artwork is not supported. Choose a still image."
                && chosen == "Animated WebP artwork is not supported. Choose a still image."
                && contents(animatedTwin.icons["PhotoCraft"]) == bluePNG,
            "Animated WebP is refused, including a one-frame animation")
        try rejects("Two WebP files for one icon are refused") {
            _ = try lib.importPack(folder(
                root.appendingPathComponent("Two WebP"), ["PhotoCraft.webp": webp("A2"), "PhotoCraft-copy.webp": webp("A13")]))
        }
        let wide = try imported(folder(
            root.appendingPathComponent("App-wide WebP"), ["FileTypes/PhotoCraft-PSD.webp": webp("A2"), "FileTypes/pcraft.png": bluePNG]))
        try check(
            Set(wide.documents.keys) == [".pcraft", ".psd", ".png"] && isSquare(wide.documents[".psd"])
                && isSquare(wide.documents[".png"]) && contents(wide.documents[".pcraft"]) == bluePNG && wide.unlisted.isEmpty,
            "App-wide WebP file art expands to each format")
        let zipSource = try folder(
            root.appendingPathComponent("ZIP source"), ["PhotoCraft.webp": webp("A1"), "FileTypes/pcraft.webp": webp("A2")])
        let zip = root.appendingPathComponent("WebP pack.zip")
        guard try run("/bin/sh", ["-c", "cd \"$0\" && /usr/bin/zip -q -X -D -r \"$1\" PhotoCraft.webp FileTypes", zipSource.path, zip.path]) == 0
        else { throw Problem("zip could not build the WebP pack") }
        let zipped = try imported(zip)
        let exported = root.appendingPathComponent("WebP export.zip")
        try lib.export(zipped, to: exported)
        let names = try zipNames(exported)
        try check(
            isSquare(zipped.icons["PhotoCraft"]) && isSquare(zipped.documents[".pcraft"])
                && names == ["FileTypes/pcraft.png", "PhotoCraft.png", "bettericon-pack.json"],
            "A ZIP with WebP imports and exports PNG only")
        let oversized = failure { _ = try lib.importPack(folder(root.appendingPathComponent("Oversized"), ["PhotoCraft.webp": webp("A11")])) }
        try check(
            oversized == "PhotoCraft: WebP artwork must be at most 4096 pixels per side."
                && failure({ _ = try Artwork.validate(webp("A11"), ext: "webp") }) == Artwork.webpOversized,
            "Oversized WebP is refused")
        try check(
            Artwork.formats == ["svg", "ico", "webp", "png", "icns"]
                && Artwork.formats.allSatisfy { UTType(filenameExtension: $0) != nil },
            "Every accepted format has a type for the file panel")
        // A published pack, as the helper lists it: each item's files best first, with Fallbacks for the other formats.
        let pub = root.appendingPathComponent("Published")
        let solid = try folder(pub, [
            "PhotoCraft.webp": webp("A13"), "PhotoCraft.png": bluePNG, "FilmCraft.webp": webp("A8"), "FilmCraft.png": bluePNG,
            "GridCraft.webp": webp("A15"), "FileTypes/pcraft.webp": webp("A10"), "Strip/PhotoCraft.webp": webp("A13"),
        ])
        func path(_ name: String) -> String { solid.appendingPathComponent(name).path }
        func entry(_ icons: [String: String], files: [String: String] = [:], fallbacks: [String: [String]] = [:]) -> [String: Any] {
            [
                "ID": "Craft-Icons-Checks/WebP", "Name": "WebP", "Author": "Checks", "Status": "Downloaded", "Icons": icons,
                "FileIcons": files, "AppFileIcons": [String: String](), "CanApps": true, "CanFiles": !files.isEmpty,
                "HasPreview": false, "HasFilePreview": false, "Fallbacks": fallbacks,
            ]
        }
        let listed = try PublishedPacks.packs(from: JSONSerialization.data(withJSONObject: [entry(
            ["PhotoCraft": path("PhotoCraft.webp"), "FilmCraft": path("FilmCraft.webp"), "GridCraft": path("GridCraft.webp")],
            files: [".pcraft": path("FileTypes/pcraft.webp")],
            fallbacks: [path("PhotoCraft.webp"): [path("PhotoCraft.png")], path("FilmCraft.webp"): [path("FilmCraft.png")]])]))
        guard let pack = listed.first else { throw Problem("the published pack is missing") }
        try check(pack.icons["PhotoCraft"]?.path == path("PhotoCraft.webp"), "WebP wins over PNG in a published pack")
        try check(
            pack.icons["FilmCraft"]?.path == path("FilmCraft.png") && pack.leftOut["FilmCraft"] == nil,
            "A damaged WebP in a published pack gives way to its PNG")
        try check(
            pack.icons["GridCraft"] == nil && pack.leftOut["GridCraft"] == Artwork.webpAnimated && pack.documents.isEmpty
                && pack.leftOut[".pcraft"] == Artwork.webpMislabeled
                && pack.leftOutNote(files: false, formats: formats) == "Left out: GridCraft. Animated WebP artwork is not supported."
                && pack.leftOutNote(files: true, formats: formats) == "Left out: .pcraft. The file is named .webp but is not a WebP image.",
            "A WebP-only item that cannot be used is left out with its reason")
        let many = try PublishedPacks.packs(from: JSONSerialization.data(withJSONObject: [entry(
            ["VectorCraft": path("GridCraft.webp"), "ArtCraftLauncher": path("FilmCraft.webp"), "CADCraft": path("GridCraft.webp"),
             "FilmCraft": path("GridCraft.webp")])]))
        try check(
            many.first?.leftOutNote(files: false, formats: formats)
                == "Left out: ArtCraft Launcher, CADCraft, FilmCraft and 1 more. The WebP file is damaged or incomplete.",
            "the status line names at most three left-out items in the order the list draws them, with the first one's reason")
        let twins = try PublishedPacks.packs(from: JSONSerialization.data(withJSONObject: [entry(
            ["PhotoCraft": path("PhotoCraft.webp")], fallbacks: [path("PhotoCraft.webp"): [path("PhotoCraft.png")]])]))
        try check(twins.first?.icons.count == 1 && pack.icons.count == 2, "Twins do not raise the icon count")
        // Real downloads through the helper from a local pack source. macOS reads WebP, so a download fetches an icon's
        // WebP twin alone; a WebP twin the Mac can't read brings its PNG twin, fetched then.
        let twinRoot = root.appendingPathComponent("Twin downloads")
        let twinResources = twinRoot.appendingPathComponent("Resources")
        try fm.createDirectory(at: twinResources.appendingPathComponent("Catalog"), withIntermediateDirectories: true)
        try fm.createDirectory(at: twinRoot.appendingPathComponent("Helpers"), withIntermediateDirectories: true)
        try fm.createSymbolicLink(
            at: twinRoot.appendingPathComponent("Helpers/packstore"),
            withDestinationURL: resources.deletingLastPathComponent().appendingPathComponent("Helpers/packstore"))
        for name in ["ProjectFileTypes.json", "previews.tsv"] {
            try fm.copyItem(
                at: resources.appendingPathComponent("Catalog/" + name), to: twinResources.appendingPathComponent("Catalog/" + name))
        }
        let twinFiles = [
            "Craft-Icons-Checks/Light/PhotoCraft.webp": webp("A13"), "Craft-Icons-Checks/Light/PhotoCraft.png": bluePNG,
            "Craft-Icons-Checks/Unreadable/PhotoCraft.webp": bluePNG, "Craft-Icons-Checks/Unreadable/PhotoCraft.png": bluePNG,
        ]
        let twinSource = try folder(twinRoot.appendingPathComponent("Source"), twinFiles)
        func blob(_ data: Data) -> String {
            Insecure.SHA1.hash(data: Data("blob \(data.count)\0".utf8) + data).map { String(format: "%02x", $0) }.joined()
        }
        let twinRows = twinFiles.keys.sorted().map { "\(blob(twinFiles[$0]!))\t\($0)\t\($0)\t\(digest(twinFiles[$0]!))" }
        try Data(([String(repeating: "1", count: 40)] + twinRows).joined(separator: "\n").utf8)
            .write(to: twinResources.appendingPathComponent("Catalog/packs.tsv"))
        setenv("BETTERICON_PACK_SOURCE", twinSource.path, 1)
        defer { unsetenv("BETTERICON_PACK_SOURCE") }
        let twinState = twinRoot.appendingPathComponent("State")
        let downloads = try PublishedPacks(resources: twinResources, state: twinState)
        func fetched(_ name: String) -> [String] {
            let all = fm.enumerator(at: twinState.appendingPathComponent("pack-cache/downloads"), includingPropertiesForKeys: nil)?
                .compactMap { $0 as? URL } ?? []
            return all.filter { $0.path.contains("/Craft-Icons-Checks/\(name)/") }.map(\.lastPathComponent).sorted()
        }
        let light = try downloads.list("acquire", id: "Craft-Icons-Checks/Light").first { $0.id == "Craft-Icons-Checks/Light" }
        let afterUnreadable = try downloads.list("acquire", id: "Craft-Icons-Checks/Unreadable")
        let unreadable = afterUnreadable.first { $0.id == "Craft-Icons-Checks/Unreadable" }
        let lightAfter = afterUnreadable.first { $0.id == "Craft-Icons-Checks/Light" }
        unsetenv("BETTERICON_PACK_SOURCE")
        try check(
            fetched("Light") == ["PhotoCraft.webp"] && light?.icons["PhotoCraft"]?.pathExtension == "webp"
                && fetched("Unreadable") == ["PhotoCraft.png", "PhotoCraft.webp"]
                && unreadable?.icons["PhotoCraft"]?.pathExtension == "png" && unreadable?.leftOut.isEmpty == true,
            "a download fetches an icon's WebP twin alone, and its PNG twin too when the Mac can't read the WebP")
        try check(
            light?.status == "Downloaded" && lightAfter?.status == "Downloaded" && lightAfter?.icons["PhotoCraft"]?.pathExtension == "webp",
            "after one pack's PNG files were fetched for a WebP the Mac can't read, a pack downloaded as WebP alone still counts as downloaded")
        let stripPack = try PublishedPacks.packs(from: JSONSerialization.data(withJSONObject: [entry(["PhotoCraft": path("Strip/PhotoCraft.webp")])]))
        let strip = try stripPack.first.flatMap { try published.preview($0) }
        let tile = strip.flatMap { NSBitmapImageRep(data: (try? Data(contentsOf: $0)) ?? Data()) }?.colorAt(x: 32, y: 32)?
            .usingColorSpace(.sRGB)
        try check(
            (tile?.blueComponent ?? 0) > 0.6 && (tile?.redComponent ?? 1) < 0.3 && (tile?.alphaComponent ?? 0) > 0.9,
            "The local strip draws WebP artwork")
        // An app icon from WebP art: applied, kept privately as <hash>.webp, and put back after an update.
        let s = try scene(root, "WebP app icon")
        let photo = try fixtureApp(s.user, "PhotoCraft", id: "local.bettericon.webp.photo", icon: icon)
        let version2 = try release(s.root, "PhotoCraft", id: "local.bettericon.webp.photo", icon: icon, version: "2")
        let original = try systemImage(photo)
        let art = solid.appendingPathComponent("Strip/PhotoCraft.webp")
        let webpPack = Pack(id: "Checks/WebP", name: "WebP", author: "Checks", icons: ["PhotoCraft": art])
        try s.apply(webpPack)
        let hash = digest(webp("A13"))
        let applied = eventually { try distance(systemImage(photo), original) > 0.05 }
        let photoPath = try s.path("PhotoCraft")
        let keptCopy = fm.fileExists(atPath: s.state.appendingPathComponent("artwork/\(hash).webp").path)
            && record(s.state, photoPath)?["art"] as? String == hash
        let apps = s.apps()
        try launcherUpdate(photo, with: version2)
        let dropped = clean(photo)
        let back = try s.store.reconcile(apps, appliedPack: webpPack.id, defaultPaths: [], appliedArt: nil)
        try check(
            applied && keptCopy && dropped && back.restored.count == 1 && back.errors.isEmpty
                && eventually { try distance(systemImage(photo), original) > 0.05 },
            "A WebP app icon applies, is kept as <hash>.webp and comes back after an update")
        let projects = try folder(root.appendingPathComponent("WebP folder"), ["a.pcraft": Data("project".utf8)])
        let fileA = projects.appendingPathComponent("a.pcraft")
        let plainFile = try systemImage(fileA)
        let engine = FolderIcons(formats: formats)
        let first = engine.apply(projects, art: [".pcraft": art]), second = engine.apply(projects, art: [".pcraft": art])
        try check(
            first.changed == 1 && first.errors.isEmpty && second.changed == 0 && second.current == 1 && marked(fileA)
                && eventually { try distance(systemImage(fileA), plainFile) > 0.05 },
            "Folder icons apply from WebP art and stay current")
    }
    /// The artwork scheme serves WebP artwork to a page, which WebKit decodes.
    @MainActor static func webpPage(root: URL) async throws {
        let art = try folder(root, ["page.webp": webp("A13")]).appendingPathComponent("page.webp")
        let scheme = ArtScheme()
        let configuration = WKWebViewConfiguration()
        configuration.setURLSchemeHandler(scheme, forURLScheme: "bettericon-art")
        let web = WKWebView(frame: NSRect(x: 0, y: 0, width: 200, height: 200), configuration: configuration)
        web.loadHTMLString("<img id='art' src='\(scheme.link(art))'>", baseURL: nil)
        var width = 0
        for _ in 0..<100 where width != 32 {
            try await Task.sleep(nanoseconds: 100_000_000)
            width = (try? await web.evaluateJavaScript("document.getElementById('art')?.naturalWidth ?? 0")) as? Int ?? 0
        }
        try check(width == 32, "The artwork scheme serves WebP to the page")
    }

    /// Art for the file types outside BetterIcon's list, through stand-ins for Launch Services: which app opens a file, and
    /// which ArtCraft app an app is. No network, and nothing is registered with Launch Services.
    @MainActor static func unlistedChecks(resources: URL, root: URL) async throws {
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let state = root.appendingPathComponent("State")
        let published = try PublishedPacks(resources: resources, state: state)
        let formats = published.formats
        let lib = try PackLibrary(state.appendingPathComponent("Packs"))
        lib.formats = formats
        let orange = try paint(root.appendingPathComponent("orange.png"), NSColor(srgbRed: 0.95, green: 0.45, blue: 0.1, alpha: 1))
        let teal = try paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1))
        let plum = try paint(root.appendingPathComponent("plum.png"), NSColor(srgbRed: 0.5, green: 0.1, blue: 0.5, alpha: 1))
        let orangePNG = try Data(contentsOf: orange), tealPNG = try Data(contentsOf: teal), plumPNG = try Data(contentsOf: plum)
        func imported(_ source: URL, into library: PackLibrary? = nil) throws -> Pack {
            let library = library ?? lib
            let id = try library.importPack(source)
            guard let pack = library.visible([]).first(where: { $0.id == id }) else { throw Problem("the imported pack is missing") }
            return pack
        }
        // Stand-ins for Launch Services. The .xyzp files open with an app called PhotoCraft here, .xyzw files with one called
        // WordCraft, and .xyzo files with another app.
        let table = OpenerTable()
        let photoApp = URL(fileURLWithPath: "/Checks/Photo Opener.app"), wordApp = URL(fileURLWithPath: "/Checks/Word Opener.app")
        let otherApp = URL(fileURLWithPath: "/Checks/Other Opener.app")
        table.open("xyzp", with: photoApp)
        table.open("xyzw", with: wordApp)
        table.open("xyzo", with: otherApp)
        table.name(photoApp, "PhotoCraft")
        table.name(wordApp, "WordCraft")
        let savedLookup = FileOpeners.lookup, savedIdentify = FileOpeners.identify
        defer {
            FileOpeners.lookup = savedLookup
            FileOpeners.identify = savedIdentify
        }
        FileOpeners.lookup = { table.opener($0) }
        FileOpeners.identify = { table.craft($0) }
        func reopen(_ file: URL, _ app: URL?) throws {
            table.open(file, with: app)
            try openWith(file, app)
        }
        let named = [
            "PhotoCraft-files", "PhotoCraft files", "photocraft_FILES", "PhotoCraft.files", "ArtCraft Launcher-files",
            "ArtCraft_Launcher files", "ArtCraftLauncher-files", "Craft-Anything.files", "CraftAnything_files",
        ]
        let apps = [
            "PhotoCraft", "PhotoCraft", "PhotoCraft", "PhotoCraft", "ArtCraftLauncher", "ArtCraftLauncher", "ArtCraftLauncher",
            "CraftAnything", "CraftAnything",
        ]
        let unnamed = [
            "PhotoCraft-PSD", "PhotoCraft - files", "PhotoCraft\u{00A0}files", "PhotoCraft--files", "PhotoCraftfiles",
            "PhotoCraft-files-2", "PhotoCraft\tfiles", "My PhotoCraft-files", "PhotoCraft",
        ]
        try check(
            named.map(Craft.allFilesApp) == apps.map(Optional.some) && unnamed.allSatisfy { Craft.allFilesApp($0) == nil },
            "only art named FileTypes/<App>-files opts an app in to unlisted file types, by the pack helper's names with a literal ASCII space")
        // Personal packs.
        let explicitDir = try folder(
            root.appendingPathComponent("Explicit"), ["FileTypes/PhotoCraft-files.png": orangePNG, "FileTypes/pcraft.png": tealPNG])
        let explicit = try imported(explicitDir)
        try check(
            explicit.unlisted.keys.sorted() == ["PhotoCraft"] && contents(explicit.unlisted["PhotoCraft"]) == orangePNG
                && contents(explicit.documents[".psd"]) == orangePNG && contents(explicit.documents[".png"]) == orangePNG
                && contents(explicit.documents[".pcraft"]) == tealPNG && explicit.canFiles && !explicit.canApps,
            "a personal pack keeps art named FileTypes/<App>-files as that app's art for unlisted file types, besides its listed formats without art of their own")
        let labelled = try imported(folder(root.appendingPathComponent("Format-labelled"), ["FileTypes/PhotoCraft-PSD.png": orangePNG]))
        let mixed = try imported(folder(
            root.appendingPathComponent("Mixed"),
            ["FileTypes/PhotoCraft-files.webp": webp("A2"), "FileTypes/PhotoCraft-PSD.png": orangePNG]))
        let other = try imported(folder(root.appendingPathComponent("Other app"), ["FileTypes/WordCraft-files.png": plumPNG]))
        try check(
            labelled.unlisted.isEmpty && contents(labelled.documents[".psd"]) == orangePNG && mixed.unlisted.isEmpty
                && isSquare(mixed.documents[".psd"]) && other.unlisted.keys.sorted() == ["WordCraft"],
            "art named for a format, as in Mike22's packs, or mixed with art named FileTypes/<App>-files, does not opt a personal pack in")
        let twins = try imported(folder(
            root.appendingPathComponent("Explicit twins"),
            ["FileTypes/PhotoCraft-files.webp": webp("A2"), "FileTypes/PhotoCraft_files.png": orangePNG]))
        try check(
            twins.unlisted.keys.sorted() == ["PhotoCraft"] && isSquare(twins.unlisted["PhotoCraft"]),
            "twins that are all named FileTypes/<App>-files opt in together, with the WebP preferred and kept as PNG")
        let light = try? imported(folder(root.appendingPathComponent("No listed formats"), ["FileTypes/LightCraft-files.png": plumPNG]))
        try check(
            light.map { $0.canFiles && !$0.canApps && $0.documents.isEmpty && $0.unlisted["LightCraft"] != nil } == true
                && light.flatMap(published.fileSummary) == "Other LightCraft files"
                && published.fileSummary(explicit) == "3 file types, plus other PhotoCraft files" && published.fileSummary(labelled) == nil,
            "art for all of an app's files makes a file type pack even for an app without listed formats, and Manage Icons names the other files a pack draws")
        // Edit, export and reimport keep the opt-in. Clearing the art opts out.
        var edit = published.storedFiles(explicit)
        edit[".pcraft"] = plum
        let editedID = try lib.store(name: explicit.name, author: explicit.author, files: edit, editing: explicit)
        guard let edited = lib.visible([]).first(where: { $0.id == editedID }) else { throw Problem("the edited pack is missing") }
        try check(
            editedID == explicit.id && contents(edited.unlisted["PhotoCraft"]) == orangePNG
                && contents(edited.documents[".pcraft"]) == plumPNG && edit["*PhotoCraft"] != nil,
            "editing a personal pack keeps its art for unlisted file types")
        let exportedZip = root.appendingPathComponent("Explicit export.zip")
        try lib.export(edited, to: exportedZip)
        let exportedNames = try zipNames(exportedZip)
        try lib.remove(edited)
        let reimported = try imported(exportedZip)
        try check(
            exportedNames.contains("FileTypes/PhotoCraft-files.png") && exportedNames.contains("FileTypes/psd.png")
                && contents(reimported.unlisted["PhotoCraft"]) == orangePNG && contents(reimported.documents[".pcraft"]) == plumPNG,
            "export writes the art for unlisted file types as FileTypes/<App>-files.png, and a reimport opts the pack in again")
        var cleared = published.storedFiles(reimported)
        cleared["*PhotoCraft"] = nil
        let clearedID = try lib.store(name: reimported.name, author: reimported.author, files: cleared, editing: reimported)
        let afterClear = lib.visible([]).first { $0.id == clearedID }
        try check(
            afterClear?.unlisted.isEmpty == true && afterClear?.documents[".psd"] != nil,
            "clearing that art in the editor opts the personal pack out")
        // A pack stored by an earlier version: library.json without the key.
        let earlierRoot = root.appendingPathComponent("Earlier/Packs")
        let earlierLib = try PackLibrary(earlierRoot)
        earlierLib.formats = formats
        let earlierID = try earlierLib.importPack(explicitDir)
        let index = earlierRoot.appendingPathComponent("library.json")
        guard var json = try JSONSerialization.jsonObject(with: Data(contentsOf: index)) as? [String: Any],
            var personal = json["personal"] as? [[String: Any]]
        else { throw Problem("unreadable library.json") }
        let hadKey = personal.contains { $0["unlisted"] != nil }
        personal = personal.map { var p = $0; p["unlisted"] = nil; return p }
        json["personal"] = personal
        try JSONSerialization.data(withJSONObject: json, options: [.prettyPrinted, .sortedKeys]).write(to: index, options: .atomic)
        let reloaded = try PackLibrary(earlierRoot)
        reloaded.formats = formats
        let earlier = reloaded.visible([]).first { $0.id == earlierID }
        let quiet = try PackLibrary(root.appendingPathComponent("Quiet/Packs"))
        quiet.formats = formats
        _ = try quiet.importPack(root.appendingPathComponent("Format-labelled"))
        let quietIndex = try String(contentsOf: root.appendingPathComponent("Quiet/Packs/library.json"), encoding: .utf8)
        try check(
            hadKey && earlier?.unlisted.isEmpty == true && earlier?.documents.count == 3 && !quietIndex.contains("unlisted"),
            "a pack stored by an earlier version never starts drawing unlisted file types, and a pack without such art stores what earlier versions store")
        // Published packs, as the helper lists them.
        let pub = try folder(root.appendingPathComponent("Published"), [
            "FileTypes/PhotoCraft-files.png": orangePNG, "Damaged/PhotoCraft-files.webp": webp("A8"),
            "Damaged/PhotoCraft-files.png": tealPNG, "Mike22/FileTypes/PhotoCraft-files.png": plumPNG,
        ])
        func pubEntry(_ id: String, _ status: String, appFiles: [String: String], unlisted: [String]?, fallbacks: [String: [String]] = [:])
            -> [String: Any]
        {
            var entry: [String: Any] = [
                "ID": id, "Name": id, "Author": "Checks", "Status": status, "Icons": [String: String](),
                "FileIcons": [String: String](), "AppFileIcons": appFiles, "CanApps": false, "CanFiles": true,
                "HasPreview": false, "HasFilePreview": false, "Fallbacks": fallbacks,
            ]
            if let unlisted { entry["UnlistedFileIconApps"] = unlisted }
            return entry
        }
        let file = { (name: String) in pub.appendingPathComponent(name).path }
        let listedPacks = try PublishedPacks.packs(from: JSONSerialization.data(withJSONObject: [
            pubEntry("Checks/Explicit", "Downloaded", appFiles: ["PhotoCraft": file("FileTypes/PhotoCraft-files.png")], unlisted: ["PhotoCraft"]),
            pubEntry("Checks/Not here", "Download", appFiles: [:], unlisted: ["PhotoCraft"]),
            pubEntry(
                "Checks/Damaged", "Downloaded", appFiles: ["PhotoCraft": file("Damaged/PhotoCraft-files.webp")], unlisted: ["PhotoCraft"],
                fallbacks: [file("Damaged/PhotoCraft-files.webp"): [file("Damaged/PhotoCraft-files.png")]]),
            pubEntry("Checks/Labelled", "Downloaded", appFiles: ["PhotoCraft": file("Mike22/FileTypes/PhotoCraft-files.png")], unlisted: nil),
        ]))
        let byID = Dictionary(listedPacks.map { ($0.id, $0) }, uniquingKeysWith: { first, _ in first })
        try check(
            byID["Checks/Explicit"]?.unlisted["PhotoCraft"]?.path == file("FileTypes/PhotoCraft-files.png")
                && byID["Checks/Not here"]?.unlisted.isEmpty == true
                && byID["Checks/Damaged"]?.unlisted["PhotoCraft"]?.path == file("Damaged/PhotoCraft-files.png")
                && byID["Checks/Labelled"]?.unlisted.isEmpty == true
                && byID["Checks/Labelled"].map({ published.fileArt($0).count }) == 3,
            "a published pack's art draws unlisted file types only for the apps the helper lists, only with that art on this Mac, resolved like any other art")
        // A folder pass.
        let engine = FolderIcons(formats: formats)
        let dir = try folder(root.appendingPathComponent("Unlisted folder"), [
            "a.xyzp": Data("a".utf8), "own.xyzp": Data("own".utf8), "b.xyzw": Data("b".utf8), "c.xyzo": Data("c".utf8),
            "d.xyzp": Data("d".utf8), "e.psd": Data("e".utf8), "f.pcraft": Data("f".utf8), "g": Data("g".utf8),
            "Bundle.app/Contents/Resources/inner.xyzp": Data("inner".utf8), "Hidden/.secret/h.xyzp": Data("h".utf8),
            ".hidden.xyzp": Data("hidden".utf8),
        ])
        func at(_ name: String) -> URL { dir.appendingPathComponent(name) }
        let past = Date(timeIntervalSince1970: 1_700_000_000)
        try fm.setAttributes([.modificationDate: past], ofItemAtPath: at("a.xyzp").path)
        try fm.createSymbolicLink(at: at("link.xyzp"), withDestinationURL: at("a.xyzp"))
        try URL.writeBookmarkData(
            at("a.xyzp").bookmarkData(options: .suitableForBookmarkFile, includingResourceValuesForKeys: nil, relativeTo: nil),
            to: at("alias.xyzp"))
        try check(setFinderIcon(NSImage(contentsOf: plum), at("own.xyzp").path), "an unlisted fixture file takes an icon of its own")
        try reopen(at("d.xyzp"), otherApp)
        let plain = try systemImage(at("a.xyzp")), ownIcon = try systemImage(at("own.xyzp"))
        let artwork = published.fileArt(explicit)
        let openers = FileOpeners()
        let passed = engine.apply(dir, art: artwork, unlisted: explicit.unlisted, openers: openers)
        if !passed.errors.isEmpty || !markedUnlisted(at("a.xyzp")) {
            // Reported only when the checks below are about to fail, to tell macOS refusing the icon from a wrong pass.
            let fork = (try? attribute(resourceFork, at("a.xyzp")))??.count ?? 0
            FileHandle.standardError.write(Data(
                "BetterIcon checks: the first pass gave \(passed); a.xyzp has a \(fork)-byte resource fork\n".utf8))
        }
        try check(
            marked(at("a.xyzp")) && markedUnlisted(at("a.xyzp")) && eventually { try distance(systemImage(at("a.xyzp")), plain) > 0.05 }
                && (try Data(contentsOf: at("a.xyzp"))) == Data("a".utf8)
                && (try at("a.xyzp").resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate) == past,
            "a file of a type outside the list takes the pack's art for the ArtCraft app that opens it by default, keeping its contents and date")
        try check(
            (try? attribute(FolderIcons.marker, at("e.psd"))) == Data(digest(orangePNG).utf8) && !markedUnlisted(at("e.psd"))
                && (try? attribute(FolderIcons.marker, at("f.pcraft"))) == Data(digest(tealPNG).utf8),
            "a listed format keeps its group art and never takes the art for unlisted file types")
        try check(
            !marked(at("b.xyzw")) && !marked(at("c.xyzo")) && !marked(at("d.xyzp")),
            "files another app opens, files an ArtCraft app opens that the pack has no art for, and a file given another app with Open with are left alone")
        try check(
            passed.changed == 3 && passed.kept == 1 && passed.restored == 0 && passed.errors.isEmpty && !marked(at("g"))
                && !marked(at("alias.xyzp")) && !marked(at("Bundle.app/Contents/Resources/inner.xyzp"))
                && !marked(at("Hidden/.secret/h.xyzp")) && !marked(at(".hidden.xyzp")) && !marked(at("own.xyzp"))
                && eventually { try distance(systemImage(at("own.xyzp")), ownIcon) < 0.02 },
            "files without an extension, links, Finder aliases, files in packages or hidden folders, and files with an icon of their own are left alone: \(passed.changed) changed, \(passed.kept) kept")
        try check(openers.lookups == 4, "one pass asks Launch Services once per extension, and once more for each file with an Open with choice of its own")
        let again = engine.apply(dir, art: artwork, unlisted: explicit.unlisted, openers: FileOpeners())
        try check(again.changed == 0 && again.current == 3 && again.kept == 1 && again.restored == 0, "a second pass over unlisted file types changes nothing")
        let switched = engine.apply(dir, art: published.fileArt(labelled), unlisted: labelled.unlisted, openers: FileOpeners())
        try check(
            switched.restored == 1 && !marked(at("a.xyzp")) && !markedUnlisted(at("a.xyzp"))
                && eventually { try distance(systemImage(at("a.xyzp")), plain) < 0.02 } && marked(at("e.psd")) && marked(at("f.pcraft")),
            "with a format-labelled pack, the next pass takes BetterIcon's icon off the file of an unlisted type, and listed formats keep today's rules")
        var gone = [Bool]()
        for pack in [mixed, other] {
            _ = engine.apply(dir, art: artwork, unlisted: explicit.unlisted, openers: FileOpeners())
            let stamped = markedUnlisted(at("a.xyzp"))
            let result = engine.apply(dir, art: published.fileArt(pack), unlisted: pack.unlisted, openers: FileOpeners())
            gone.append(stamped && result.restored == 1 && !marked(at("a.xyzp")))
        }
        try check(gone == [true, true], "a mixed pack and a pack without that app's art also take BetterIcon's icon off it")
        _ = engine.apply(dir, art: artwork, unlisted: explicit.unlisted, openers: FileOpeners())
        let restamped = markedUnlisted(at("a.xyzp"))
        try reopen(at("a.xyzp"), otherApp)
        let moved = engine.apply(dir, art: artwork, unlisted: explicit.unlisted, openers: FileOpeners())
        try check(
            restamped && moved.restored == 1 && !marked(at("a.xyzp"))
                && getxattr(at("a.xyzp").path, resourceFork, nil, 0, 0, XATTR_NOFOLLOW) < 0 && (try? customFlag(at("a.xyzp"))) == false
                && eventually { try distance(systemImage(at("a.xyzp")), plain) < 0.02 },
            "when a file's opener changes, the next pass takes BetterIcon's icon off it")
        try reopen(at("a.xyzp"), nil)
        _ = engine.apply(dir, art: artwork, unlisted: explicit.unlisted, openers: FileOpeners())
        guard setFinderIcon(NSImage(contentsOf: teal), at("a.xyzp").path) else {
            throw Problem("could not give the file an icon of the user's")
        }
        let users = try systemImage(at("a.xyzp"))
        try reopen(at("a.xyzp"), otherApp)
        let kept = engine.apply(dir, art: artwork, unlisted: explicit.unlisted, openers: FileOpeners())
        try reopen(at("a.xyzp"), nil)
        let later = engine.apply(dir, art: artwork, unlisted: explicit.unlisted, openers: FileOpeners())
        try check(
            kept.restored == 0 && !marked(at("a.xyzp")) && later.kept == 2 && !marked(at("a.xyzp"))
                && eventually { try distance(systemImage(at("a.xyzp")), users) < 0.02 },
            "an icon the user put over BetterIcon's stays when the opener changes, and BetterIcon leaves that file alone from then on")
        let restoreDir = try folder(
            root.appendingPathComponent("Restore folder"),
            ["r1.xyzp": Data("1".utf8), "r2.xyzp": Data("2".utf8), "r3.pcraft": Data("3".utf8)])
        let r1 = restoreDir.appendingPathComponent("r1.xyzp"), r2 = restoreDir.appendingPathComponent("r2.xyzp")
        let r3 = restoreDir.appendingPathComponent("r3.pcraft")
        let plainR = try systemImage(r1)
        _ = engine.apply(restoreDir, art: artwork, unlisted: explicit.unlisted, openers: FileOpeners())
        guard setFinderIcon(NSImage(contentsOf: plum), r2.path) else {
            throw Problem("could not give the file an icon of the user's")
        }
        let r2Icon = try systemImage(r2)
        let undone = engine.restore(restoreDir)
        try check(
            undone.restored == 2 && undone.kept == 1 && !marked(r1) && !marked(r2) && !marked(r3)
                && eventually { try distance(systemImage(r1), plainR) < 0.02 } && eventually { try distance(systemImage(r2), r2Icon) < 0.02 },
            "Restore of a folder removes the icons BetterIcon gave files of unlisted types, and keeps an icon the user put over one")
        let reapplied = engine.apply(restoreDir, art: artwork, unlisted: explicit.unlisted, openers: FileOpeners())
        try check(
            reapplied.changed == 2 && reapplied.kept == 1 && marked(r1) && marked(r3) && getxattr(r3.path, resourceFork, nil, 0, 0, XATTR_NOFOLLOW) > 0,
            "after a folder's icons are restored, the next Apply gives its files the pack's icons again: the empty resource fork setIcon leaves is removed")
        // Chosen files, through the file store.
        let store = AppIcons(state.appendingPathComponent("Project File Icons"))
        let chosen = try folder(root.appendingPathComponent("Chosen"), [
            "s1.xyzp": Data("s1".utf8), "s2.xyzw": Data("s2".utf8), "s3.psd": Data("s3".utf8), "s4": Data("s4".utf8),
        ])
        let s1 = chosen.appendingPathComponent("s1.xyzp")
        let plainS1 = try systemImage(s1)
        func plans(_ restore: Bool, _ urls: [URL]) -> (plans: [FilePlan], skipped: [(name: String, reason: String)]) {
            store.filePlans(urls, pack: explicit, artwork: artwork, formats: formats, restore: restore, unlisted: engine.unlisted, openers: FileOpeners())
        }
        func perform(_ found: (plans: [FilePlan], skipped: [(name: String, reason: String)])) throws -> (changed: Int, released: Int) {
            var changed = 0, released = 0
            for plan in found.plans {
                let result = try store.perform(plan.review, apps: plan.apps, pack: plan.pack)
                guard result.errors.isEmpty else { throw Problem(result.errors.joined(separator: " / ")) }
                if plan.releasing { released += result.changed.count } else { changed += result.changed.count }
            }
            return (changed, released)
        }
        let urls = ["s1.xyzp", "s2.xyzw", "s3.psd", "s4"].map(chosen.appendingPathComponent)
        let firstPlans = plans(false, urls)
        let applied = try perform(firstPlans)
        let identity = record(state.appendingPathComponent("Project File Icons"), s1.path)?["identity"] as? String
        try check(
            applied.changed == 2 && firstPlans.skipped.map(\.name) == ["s2.xyzw", "s4"] && firstPlans.plans.count == 2
                && identity?.hasSuffix("/.xyzp") == true && eventually { try distance(systemImage(s1), plainS1) > 0.05 },
            "chosen files of an unlisted type take their opener's art through the file store, recorded under their own extension, and others are named with the reason")
        try reopen(s1, otherApp)
        let restored = try perform(plans(true, [s1]))
        try check(
            restored.changed == 1 && record(state.appendingPathComponent("Project File Icons"), s1.path) == nil
                && eventually { try distance(systemImage(s1), plainS1) < 0.02 },
            "Restore of chosen files gives a file of an unlisted type its own icon back, whatever opens it now")
        try reopen(s1, nil)
        _ = try perform(plans(false, [s1]))
        try reopen(s1, otherApp)
        let releasing = plans(false, [s1])
        let released = try perform(releasing)
        try check(
            releasing.plans.count == 1 && releasing.plans[0].releasing && released.released == 1
                && eventually { try distance(systemImage(s1), plainS1) < 0.02 },
            "Apply on chosen files takes BetterIcon's icon off a file whose opener no longer gets art from the pack")
        // The app itself on a fixture: the catch-up at start, new files in a watched folder, an Open with change, and the
        // pack's art for unlisted types in Manage Icons and the editor.
        let install = try emptyFixture(resources, root, "watched")
        let hostLib = try PackLibrary(install.state.appendingPathComponent("Packs"))
        hostLib.formats = formats
        let hostPack = try hostLib.importPack(explicitDir)
        let watched = try folder(root.appendingPathComponent("watched/Watched"), ["w1.xyzp": Data("w1".utf8), "w0.xyzo": Data("w0".utf8)])
        let w1 = watched.appendingPathComponent("w1.xyzp"), w2 = watched.appendingPathComponent("w2.xyzp")
        let plainW = try systemImage(w1)
        _ = try updatePreferences(install.state) {
            $0.fileFolders = [watched.path: hostPack]
            $0.fileSelected = hostPack
        }
        let host = try startHost(install)
        defer { retire([host]) }
        let caught = await waitUntil(30) { markedUnlisted(w1) }
        try check(caught && !marked(watched.appendingPathComponent("w0.xyzo")), "at start BetterIcon brings a watched folder's files of unlisted types up to date")
        try await Task.sleep(nanoseconds: 1_000_000_000)
        try Data("w2".utf8).write(to: w2)
        let arrived = await waitUntil(30) { markedUnlisted(w2) }
        try check(arrived && eventually { try distance(systemImage(w2), plainW) > 0.05 }, "a new file of an unlisted type in a watched folder takes its opener's art while BetterIcon runs")
        try reopen(w1, otherApp)
        let left = await waitUntil(30) { !marked(w1) }
        try check(left && eventually { try distance(systemImage(w1), plainW) < 0.02 }, "an Open with change on a watched file takes BetterIcon's icon off it while BetterIcon runs")
        let summary = await jsUntil(host, """
            el('fileDetail').textContent === '3 file types, plus other PhotoCraft files / Personal pack · 1 folder kept up to date' &&
                !el('applyFiles').disabled
            """)
        _ = await settled(host)
        _ = await js(host, "send('editor', {mode: 'edit', group: 'files'}); true")
        let row = await jsUntil(host, """
            el('editor').open &&
                [...el('assignments').children].some(r => r.firstChild.textContent === 'Other PhotoCraft files' &&
                    r.children[1].textContent === 'PhotoCraft-files.png')
            """)
        _ = await js(host, "el('editor').close(); true")
        _ = await jsUntil(host, "!el('editor').open", 10)
        try check(summary && row, "Manage Icons names the other files the file type pack draws, and the editor shows that art in a row of its own")
    }

    /// End to end with Launch Services. Runs only when BETTERICON_TEST_OPENER names a private folder outside the temporary
    /// folders: Launch Services never names an app in a temporary folder as a file's opener ("launch-disabled
    /// in-temp-dir"). Two throwaway apps with made-up bundle IDs each own one made-up extension, and only a test seam calls
    /// the first one PhotoCraft. Both are unregistered and deleted at the end, also after a failure.
    @MainActor static func openerEndToEnd(resources: URL, root: URL) async throws {
        guard let given = ProcessInfo.processInfo.environment["BETTERICON_TEST_OPENER"], !given.isEmpty else { return }
        let openerFolder = URL(fileURLWithPath: given, isDirectory: true).resolvingSymlinksInPath()
        guard fm.fileExists(atPath: openerFolder.path),
            !["/private/tmp/", "/tmp/", "/private/var/", "/var/"].contains(where: openerFolder.path.hasPrefix)
        else { throw Problem("BETTERICON_TEST_OPENER must name an existing folder outside the temporary folders") }
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let lsregister = "/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister"
        let tag = "m" + UUID().uuidString.prefix(8).lowercased()
        let extA = "bmt\(tag)a", extB = "bmt\(tag)b"
        let idA = "local.bettericon.roundm.opener.\(tag).a", idB = "local.bettericon.roundm.opener.\(tag).b"
        let appA = try openerApp(openerFolder, "BI Round M Opener A", id: idA, ext: extA)
        let appB = try openerApp(openerFolder, "BI Round M Opener B", id: idB, ext: extB)
        var registered = [appA, appB]
        defer {
            for app in registered { _ = try? run(lsregister, ["-u", app.path]) }
            try? fm.removeItem(at: appA)
            try? fm.removeItem(at: appB)
        }
        for app in registered { guard try run(lsregister, ["-f", app.path]) == 0 else { throw Problem("lsregister refused a throwaway app") } }
        let probe = try self.folder(root, ["probe.\(extA)": Data("probe".utf8)]).appendingPathComponent("probe.\(extA)")
        let pathA = appA.resolvingSymlinksInPath().standardizedFileURL.path
        let ready = eventually(15) { NSWorkspace.shared.urlForApplication(toOpen: probe)?.resolvingSymlinksInPath().standardizedFileURL.path == pathA }
        try check(ready, "end to end: Launch Services names the throwaway app as the opener of its made-up file type")
        let savedIdentify = FileOpeners.identify
        defer { FileOpeners.identify = savedIdentify }
        FileOpeners.identify = { app in app.resolvingSymlinksInPath().standardizedFileURL.path == pathA ? "PhotoCraft" : savedIdentify(app) }
        let formats = try PublishedPacks(resources: resources, state: root.appendingPathComponent("State")).formats
        let orange = try paint(root.appendingPathComponent("orange.png"), NSColor(srgbRed: 0.95, green: 0.45, blue: 0.1, alpha: 1))
        let explicitDir = try self.folder(
            root.appendingPathComponent("Explicit"), ["FileTypes/PhotoCraft-files.png": try Data(contentsOf: orange)])
        let install = try emptyFixture(resources, root, "host")
        let lib = try PackLibrary(install.state.appendingPathComponent("Packs"))
        lib.formats = formats
        let packID = try lib.importPack(explicitDir)
        let watched = try self.folder(root.appendingPathComponent("host/Watched"), [
            "a.\(extA)": Data("a".utf8), "b.\(extB)": Data("b".utf8), "c.\(extA)": Data("c".utf8), "d.pcraft": Data("d".utf8),
        ])
        func at(_ name: String) -> URL { watched.appendingPathComponent(name) }
        try openWith(at("c.\(extA)"), appB, id: idB)
        let plain = try systemImage(at("a.\(extA)"))
        _ = try updatePreferences(install.state) {
            $0.fileFolders = [watched.path: packID]
            $0.fileSelected = packID
        }
        let host = try startHost(install)
        defer { retire([host]) }
        let caught = await waitUntil(30) { markedUnlisted(at("a.\(extA)")) && marked(at("d.pcraft")) }
        try check(
            caught && !marked(at("b.\(extB)")) && !marked(at("c.\(extA)"))
                && eventually { try distance(systemImage(at("a.\(extA)")), plain) > 0.05 },
            "end to end: at start BetterIcon gives a watched file of the made-up type the pack's art for the app Launch Services opens it with, and leaves files other apps open alone")
        try await Task.sleep(nanoseconds: 1_000_000_000)
        try Data("e".utf8).write(to: at("e.\(extA)"))
        let arrived = await waitUntil(30) { markedUnlisted(at("e.\(extA)")) }
        try check(arrived, "end to end: a new file of that type in the watched folder takes the art while BetterIcon runs")
        try openWith(at("a.\(extA)"), appB, id: idB)
        let left = await waitUntil(30) { !marked(at("a.\(extA)")) }
        try check(
            left && eventually { try distance(systemImage(at("a.\(extA)")), plain) < 0.02 },
            "end to end: once Get Info's Open with gives that file another app, BetterIcon takes its icon off")
        // A folder the app does not watch, so nothing puts the icon back while this runs.
        guard let pack = lib.visible([]).first(where: { $0.id == packID }) else { throw Problem("the fixture pack is missing") }
        let engine = FolderIcons(formats: formats)
        let restoreDir = try self.folder(root.appendingPathComponent("Restore"), ["r.\(extA)": Data("r".utf8)])
        let given2 = engine.apply(restoreDir, art: [:], unlisted: pack.unlisted, openers: FileOpeners())
        let undone = engine.restore(restoreDir)
        let r = restoreDir.appendingPathComponent("r.\(extA)")
        try check(
            given2.changed == 1 && undone.restored == 1 && !marked(r) && eventually { try distance(systemImage(r), plain) < 0.02 },
            "end to end: Restore removes the icon BetterIcon gave a file of that type")
        let chosen = try self.folder(root.appendingPathComponent("Chosen"), ["f.\(extA)": Data("f".utf8)]).appendingPathComponent("f.\(extA)")
        let store = AppIcons(install.state.appendingPathComponent("Project File Icons"))
        func choose(_ restore: Bool) throws -> Int {
            let found = store.filePlans(
                [chosen], pack: pack, artwork: [:], formats: formats, restore: restore, unlisted: engine.unlisted, openers: FileOpeners())
            return try found.plans.reduce(0) { $0 + (try store.perform($1.review, apps: $1.apps, pack: $1.pack)).changed.count }
        }
        let applied = try choose(false)
        let changedLook = eventually { try distance(systemImage(chosen), plain) > 0.05 }
        let restored = try choose(true)
        try check(
            applied == 1 && changedLook && restored == 1 && eventually { try distance(systemImage(chosen), plain) < 0.02 },
            "end to end: a chosen file of that type takes the art through the file store, and Restore gives its own icon back")
        for app in registered { _ = try run(lsregister, ["-u", app.path]) }
        registered = []
        try fm.removeItem(at: appA)
        try fm.removeItem(at: appB)
        let unregistered = eventually(15) {
            NSWorkspace.shared.urlsForApplications(withBundleIdentifier: idA).isEmpty
                && NSWorkspace.shared.urlsForApplications(withBundleIdentifier: idB).isEmpty
        }
        let dump = try output(lsregister, ["-dump"])
        try check(
            unregistered && !dump.isEmpty && !dump.contains("local.bettericon.roundm.opener.\(tag)") && !dump.contains("bmt\(tag)"),
            "end to end: the throwaway apps are unregistered and Launch Services keeps no record of them")
    }
    /// A throwaway app that owns one made-up file type.
    static func openerApp(_ dir: URL, _ name: String, id: String, ext: String) throws -> URL {
        let app = dir.appendingPathComponent(name + ".app", isDirectory: true)
        let c = app.appendingPathComponent("Contents")
        try fm.createDirectory(at: c.appendingPathComponent("MacOS"), withIntermediateDirectories: true)
        try fm.copyItem(at: URL(fileURLWithPath: "/usr/bin/true"), to: c.appendingPathComponent("MacOS/Opener"))
        let type = id + ".document"
        let plist: [String: Any] = [
            "CFBundleIdentifier": id, "CFBundleName": name, "CFBundlePackageType": "APPL", "CFBundleExecutable": "Opener",
            "CFBundleVersion": "1", "CFBundleShortVersionString": "1.0", "LSUIElement": true,
            "UTExportedTypeDeclarations": [[
                "UTTypeIdentifier": type, "UTTypeConformsTo": ["public.data", "public.content"],
                "UTTypeTagSpecification": ["public.filename-extension": [ext]],
            ]],
            "CFBundleDocumentTypes": [[
                "CFBundleTypeName": name + " Document", "CFBundleTypeRole": "Editor", "LSHandlerRank": "Owner",
                "LSItemContentTypes": [type],
            ]],
        ]
        try PropertyListSerialization.data(fromPropertyList: plist, format: .xml, options: 0).write(
            to: c.appendingPathComponent("Info.plist"))
        try check(run("/usr/bin/codesign", ["-fs", "-", app.path]) == 0, "sign disposable fixture")
        return app
    }
    /// Icon changes from several threads at once, as Apply, putting app icons back, folder passes and the folder watcher
    /// make them. NSWorkspace.setIcon is not thread-safe; BetterIcon makes them one at a time.
    static func iconChangesTogether(root: URL) throws {
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let colors: [NSColor] = [.orange, .systemTeal, .purple, .systemGreen]
        let images = try colors.enumerated().map { index, color -> NSImage in
            guard let image = NSImage(contentsOf: try paint(root.appendingPathComponent("art\(index).png"), color)) else {
                throw Problem("could not read test artwork")
            }
            return image
        }
        let tally = Tally(), group = DispatchGroup()
        for (index, image) in images.enumerated() {
            let file = root.appendingPathComponent("file\(index).xyzp")
            try Data("x".utf8).write(to: file)
            let work = Unchecked(image)
            group.enter()
            Thread {
                for round in 0..<25 {
                    let set = setFinderIcon(work.value, file.path)
                    let shown = (try? customFlag(file)) == true && getxattr(file.path, resourceFork, nil, 0, 0, XATTR_NOFOLLOW) > 1000
                    let removed = setFinderIcon(nil, file.path)
                    let gone = (try? customFlag(file)) == false
                    if !(set && shown && removed && gone) { tally.add("\(file.lastPathComponent) round \(round)") }
                    removexattr(file.path, resourceFork, XATTR_NOFOLLOW)
                }
                group.leave()
            }.start()
        }
        group.wait()
        try check(tally.all.isEmpty, "icon changes from several threads at once go through one at a time, and each file gets and loses its icon")
    }
    /// A small image, much smaller as an icon than the one BetterIcon puts on a file: what an app writes as a document's own
    /// icon.
    static func tinyIcon(_ url: URL, _ color: NSColor) throws -> NSImage {
        guard
            let rep = NSBitmapImageRep(
                bitmapDataPlanes: nil, pixelsWide: 16, pixelsHigh: 16, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true,
                isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0),
            let context = NSGraphicsContext(bitmapImageRep: rep)
        else { throw Problem("Could not draw a small icon.") }
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = context
        color.setFill()
        NSRect(x: 2, y: 2, width: 12, height: 12).fill()
        NSGraphicsContext.restoreGraphicsState()
        guard let png = rep.representation(using: .png, properties: [:]) else { throw Problem("Could not encode a small icon.") }
        try png.write(to: url)
        guard let image = NSImage(data: png) else { throw Problem("Could not read a small icon.") }
        return image
    }
    /// The fixes after the review of the art for unlisted file types and of folders kept up to date, on the store and the
    /// folder engine without the app. Stand-ins for Launch Services, as in unlistedChecks: .xyzp files open with an app
    /// called PhotoCraft here, .xyzo files with another app, and other made-up types with none.
    @MainActor static func unlistedFixChecks(resources: URL, root: URL) async throws {
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let state = root.appendingPathComponent("State")
        let published = try PublishedPacks(resources: resources, state: state)
        let formats = published.formats
        let lib = try PackLibrary(state.appendingPathComponent("Packs"))
        lib.formats = formats
        let orange = try paint(root.appendingPathComponent("orange.png"), NSColor(srgbRed: 0.95, green: 0.45, blue: 0.1, alpha: 1))
        let teal = try paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1))
        let plum = try paint(root.appendingPathComponent("plum.png"), NSColor(srgbRed: 0.5, green: 0.1, blue: 0.5, alpha: 1))
        let orangePNG = try Data(contentsOf: orange), tealPNG = try Data(contentsOf: teal), plumPNG = try Data(contentsOf: plum)
        let table = OpenerTable()
        let photoApp = URL(fileURLWithPath: "/Checks/Photo Opener.app"), otherApp = URL(fileURLWithPath: "/Checks/Other Opener.app")
        table.open("xyzp", with: photoApp)
        table.open("xyzo", with: otherApp)
        table.name(photoApp, "PhotoCraft")
        let savedLookup = FileOpeners.lookup, savedIdentify = FileOpeners.identify
        defer {
            FileOpeners.lookup = savedLookup
            FileOpeners.identify = savedIdentify
        }
        FileOpeners.lookup = { table.opener($0) }
        FileOpeners.identify = { table.craft($0) }
        func imported(_ name: String, _ files: [String: Data]) throws -> Pack {
            let id = try lib.importPack(folder(root.appendingPathComponent(name), files))
            guard let pack = lib.visible([]).first(where: { $0.id == id }) else { throw Problem("the imported pack is missing") }
            return pack
        }
        let pack = try imported("Explicit", ["FileTypes/PhotoCraft-files.png": orangePNG, "FileTypes/pcraft.png": tealPNG])
        let art = published.fileArt(pack)
        let engine = FolderIcons(formats: formats)
        let storeRoot = state.appendingPathComponent("Project File Icons")
        let store = AppIcons(storeRoot)
        func plans(_ urls: [URL], _ pack: Pack, restore: Bool) -> (plans: [FilePlan], skipped: [(name: String, reason: String)]) {
            store.filePlans(
                urls, pack: pack, artwork: published.fileArt(pack), formats: formats, restore: restore, unlisted: engine.unlisted,
                openers: FileOpeners())
        }
        func perform(_ found: (plans: [FilePlan], skipped: [(name: String, reason: String)])) throws -> (changed: Int, errors: [String]) {
            var changed = 0, errors = [String]()
            for plan in found.plans {
                let result = try store.perform(plan.review, apps: plan.apps, pack: plan.pack)
                changed += result.changed.count
                errors += result.errors
            }
            return (changed, errors)
        }
        // A chosen file with an icon of its own that is smaller than BetterIcon's: setxattr writes a resource fork over the
        // one in place without truncating it, so its Restore kept BetterIcon's tail and failed.
        let own = try folder(root.appendingPathComponent("Own icons"), ["mine.xyzp": Data("m".utf8), "mine.pcraft": Data("p".utf8)])
        let mine = ["mine.xyzp", "mine.pcraft"].map(own.appendingPathComponent)
        let small = try tinyIcon(root.appendingPathComponent("small.png"), .systemRed)
        for file in mine { guard setFinderIcon(small, file.path) else { throw Problem("could not give a file a small icon of its own") } }
        let forks = try mine.map { try attribute(resourceFork, $0) }
        let applied = try perform(plans(mine, pack, restore: false))
        let larger = try zip(mine, forks).allSatisfy { file, fork in (try attribute(resourceFork, file))?.count ?? 0 > fork?.count ?? 0 }
        let restored = try perform(plans(mine, pack, restore: true))
        let back = try mine.map { try attribute(resourceFork, $0) }
        if !restored.errors.isEmpty { FileHandle.standardError.write(Data("BetterIcon checks: \(restored.errors)\n".utf8)) }
        try check(
            applied.changed == 2 && applied.errors.isEmpty && larger && restored.changed == 2 && restored.errors.isEmpty
                && back == forks && forks.allSatisfy { $0 != nil } && mine.allSatisfy { (try? customFlag($0)) == true }
                && mine.allSatisfy { record(storeRoot, $0.path) == nil },
            "Restore of chosen files brings back an icon of their own that is smaller than BetterIcon's, byte for byte, for a listed format and for another type")
        // A file of another type renamed to a listed format in a kept folder, and a type that joins the list.
        let renamed = try folder(root.appendingPathComponent("Renamed"), ["logo.xyzp": Data("l".utf8), "plain.pcraft": Data("p".utf8)])
        let logo = renamed.appendingPathComponent("logo.xyzp"), logoListed = renamed.appendingPathComponent("logo.pcraft")
        _ = engine.apply(renamed, art: art, unlisted: pack.unlisted, openers: FileOpeners())
        let stamped = markedUnlisted(logo)
        try fm.moveItem(at: logo, to: logoListed)
        let afterRename = engine.apply(renamed, art: art, unlisted: pack.unlisted, openers: FileOpeners())
        let design = (try? attribute(FolderIcons.marker, logoListed)) == Data(digest(tealPNG).utf8) && !markedUnlisted(logoListed)
        let undone = engine.restore(renamed)
        try check(
            stamped && afterRename.changed == 1 && design && undone.restored == 2 && undone.kept == 0 && !marked(logoListed)
                && (try? customFlag(logoListed)) == false && getxattr(logoListed.path, resourceFork, nil, 0, 0, XATTR_NOFOLLOW) < 0,
            "a file of another type renamed to a listed format takes that format's design without its old mark, and a folder Restore takes BetterIcon's icon off it")
        let grown = FolderIcons(formats: formats + (try JSONDecoder().decode(
            [ProjectFormat].self, from: Data(#"[{"Key": ".xyzp", "Application": "PhotoCraft"}]"#.utf8))))
        let joined = try folder(root.appendingPathComponent("Joined"), ["later.xyzp": Data("j".utf8)])
        let later = joined.appendingPathComponent("later.xyzp")
        let plainLater = try systemImage(later)
        _ = engine.apply(joined, art: art, unlisted: pack.unlisted, openers: FileOpeners())
        let had = markedUnlisted(later)
        let taken = grown.apply(joined, art: art, unlisted: pack.unlisted, openers: FileOpeners())
        try check(
            had && taken.restored == 1 && !marked(later) && !markedUnlisted(later)
                && eventually { try distance(systemImage(later), plainLater) < 0.02 },
            "once a file's type joins the list, a pass takes off the icon BetterIcon gave it as a file of another type when the pack has no design for that type")
        // A file whose icon comes from a kept folder, chosen in Apply file icons… with another pack.
        let keptDir = try folder(root.appendingPathComponent("Kept"), ["poster.xyzp": Data("p".utf8), "sheet.pcraft": Data("s".utf8)])
        let poster = keptDir.appendingPathComponent("poster.xyzp"), sheet = keptDir.appendingPathComponent("sheet.pcraft")
        _ = engine.apply(keptDir, art: art, unlisted: pack.unlisted, openers: FileOpeners())
        let otherPack = try imported("Other pack", ["FileTypes/PhotoCraft-files.png": plumPNG, "FileTypes/pcraft.png": plumPNG])
        let offered = plans([poster, sheet], otherPack, restore: false)
        // As the app does once the user confirms, then the next pass over the folder, as the watcher runs it.
        let byStore = try perform(offered)
        let folderPass = engine.apply(keptDir, art: art, unlisted: pack.unlisted, openers: FileOpeners())
        let reason = "Its icon comes from a folder BetterIcon keeps up to date"
        try check(
            byStore.changed == 0 && offered.skipped.map(\.name) == ["poster.xyzp", "sheet.pcraft"]
                && offered.skipped.allSatisfy { $0.reason == reason } && marked(poster) && markedUnlisted(poster) && marked(sheet)
                && folderPass.current == 2 && folderPass.kept == 0,
            "Apply on chosen files leaves alone a file whose icon comes from a folder BetterIcon keeps up to date, with the reason, so the folder keeps its marks")
        // Every chosen file that gets nothing is named, with its reason.
        let assorted = try folder(root.appendingPathComponent("Assorted"), [
            "plan.dwg": Data("d".utf8), "README": Data("r".utf8), "notes.qqq": Data("q".utf8), "a.xyzp": Data("a".utf8),
            "other.xyzo": Data("o".utf8),
        ])
        try fm.createSymbolicLink(at: assorted.appendingPathComponent("link.xyzp"), withDestinationURL: assorted.appendingPathComponent("a.xyzp"))
        let offeredNames = ["plan.dwg", "README", "notes.qqq", "a.xyzp", "other.xyzo", "link.xyzp"]
        let named = plans(offeredNames.map(assorted.appendingPathComponent), pack, restore: false).skipped.map { $0.name + ": " + $0.reason }
        try check(
            named == [
                "plan.dwg: No artwork in this pack", "README: Files without an extension are left alone", "notes.qqq: No app opens it",
                "other.xyzo: Opens with an app this pack has no art for",
                "link.xyzp: Folders, packages, links, Finder aliases and apps are left alone",
            ],
            "the confirmation of Apply file icons… names each chosen file that gets nothing, with its reason")
        // The memory of a pass over a large folder of files of other types while no pack has art for them.
        let many = root.appendingPathComponent("Many")
        for group in 0..<150 {
            let sub = many.appendingPathComponent(String(format: "g%03d", group))
            try fm.createDirectory(at: sub, withIntermediateDirectories: true)
            for index in 0..<200 {
                guard fm.createFile(atPath: sub.appendingPathComponent("f\(index).xyzq").path, contents: nil) else {
                    throw Problem("could not create the files of a large folder")
                }
            }
        }
        var growth = [Int64]()
        for _ in 0..<2 { growth.append(footprintGrowth { _ = engine.apply(many, art: [".pcraft": teal]) }) }
        let grownMB = Double(growth.min() ?? 0) / 1_048_576
        if grownMB >= 8 {
            FileHandle.standardError.write(Data("BetterIcon checks: a pass over 30,000 files of other types grew the footprint by \(growth) bytes\n".utf8))
        }
        try check(
            grownMB < 8,
            "a pass over a large folder of files of other types, with no art for them, goes file by file and keeps its memory flat")
    }
    /// How far this process's physical footprint rose above its level before `body`, sampled every millisecond from
    /// another thread while `body` runs.
    static func footprintGrowth(_ body: () -> Void) -> Int64 {
        func footprint() -> Int64 {
            var info = rusage_info_v4()
            let status = withUnsafeMutablePointer(to: &info) { pointer in
                pointer.withMemoryRebound(to: rusage_info_t?.self, capacity: 1) { proc_pid_rusage(getpid(), RUSAGE_INFO_V4, $0) }
            }
            return status == 0 ? Int64(info.ri_phys_footprint) : 0
        }
        let before = footprint()
        let sampler = FootprintPeak(before)
        let finished = DispatchSemaphore(value: 0)
        Thread {
            while sampler.running { sampler.note(footprint()); usleep(1000) }
            finished.signal()
        }.start()
        body()
        sampler.note(footprint())
        sampler.running = false
        finished.wait()
        return sampler.peak - before
    }

    /// The same fixes in the app itself, on fixtures, with the folder watcher running. The file panel and the alerts of
    /// Apply file icons… and Restore file icons… are answered by ModalStub. Stand-ins for Launch Services as above.
    @MainActor static func unlistedFixHostChecks(resources: URL, root: URL) async throws {
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        let formats = try PublishedPacks(resources: resources, state: root.appendingPathComponent("State")).formats
        let orange = try paint(root.appendingPathComponent("orange.png"), NSColor(srgbRed: 0.95, green: 0.45, blue: 0.1, alpha: 1))
        let teal = try paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1))
        let plum = try paint(root.appendingPathComponent("plum.png"), NSColor(srgbRed: 0.5, green: 0.1, blue: 0.5, alpha: 1))
        let orangePNG = try Data(contentsOf: orange), tealPNG = try Data(contentsOf: teal), plumPNG = try Data(contentsOf: plum)
        let table = OpenerTable()
        let photoApp = URL(fileURLWithPath: "/Checks/Photo Opener.app")
        table.open("xyzp", with: photoApp)
        table.name(photoApp, "PhotoCraft")
        let savedLookup = FileOpeners.lookup, savedIdentify = FileOpeners.identify
        ModalStub.install()
        defer {
            ModalStub.remove()
            FileOpeners.lookup = savedLookup
            FileOpeners.identify = savedIdentify
        }
        FileOpeners.lookup = { table.opener($0) }
        FileOpeners.identify = { table.craft($0) }
        /// A fixture app with its own library holding these packs, by folder name and files.
        func fixture(_ name: String, _ packs: [(String, [String: Data])]) throws -> (install: Installation, ids: [String]) {
            let install = try emptyFixture(resources, root, name)
            let lib = try PackLibrary(install.state.appendingPathComponent("Packs"))
            lib.formats = formats
            let ids = try packs.map { try lib.importPack(folder(root.appendingPathComponent(name + "/Pack sources/" + $0.0), $0.1)) }
            return (install, ids)
        }
        func flagged(_ file: URL) -> Bool { (try? customFlag(file)) == true }
        func mark(_ file: URL) -> Data? { (try? attribute(FolderIcons.marker, file)) ?? nil }
        func ctime(_ file: URL) -> String {
            var st = stat()
            guard lstat(file.path, &st) == 0 else { return "missing" }
            return "\(st.st_ctimespec.tv_sec).\(st.st_ctimespec.tv_nsec)"
        }
        /// Choose these items in the file panel of Apply file icons… or Restore file icons…, answer its confirmation with
        /// `button`, and wait for the status line the work ends with.
        func choose(_ host: Application, _ urls: [URL], restore: Bool, button: String, until text: String) async -> Bool {
            ModalStub.urls = urls
            ModalStub.response = .OK
            ModalStub.answer = { _, buttons in buttons.contains(button) ? button : buttons.first }
            _ = await settled(host)
            let before = await statusText(host)
            _ = await js(host, "send('reviewFiles', {restore: \(restore)}); true")
            let end = Date().addingTimeInterval(180)
            while Date() < end {
                let line = await statusText(host)
                if line != before && line.contains(text) { return await settled(host) }
                try? await Task.sleep(nanoseconds: 100_000_000)
            }
            return false
        }
        func admitted(_ item: URL, by types: [UTType]) -> Bool {
            guard let type = try? item.resourceValues(forKeys: [.contentTypeKey]).contentType else { return false }
            return types.contains { type.conforms(to: $0) }
        }
        let explicitFiles = ["FileTypes/PhotoCraft-files.png": orangePNG, "FileTypes/pcraft.png": tealPNG]

        // The file panel, and an app bundle or a document package chosen with a folder.
        let shelfFixture = try fixture("packages", [("Explicit", explicitFiles)])
        let shelf = try folder(root.appendingPathComponent("packages/Shelf"), [
            "Notes.rtfd/TXT.rtf": Data("{\\rtf1}".utf8), "Notes.rtfd/inside.pcraft": Data("n".utf8), "loose.xyzp": Data("l".utf8),
            "Sub/x.pcraft": Data("x".utf8),
        ])
        let viewer = try fixtureApp(shelf, "Viewer", id: "local.bettericon.roundm.viewer", icon: icon)
        for name in ["badge.xyzp", "toolbar.pcraft"] {
            try Data(name.utf8).write(to: viewer.appendingPathComponent("Contents/Resources/" + name))
        }
        guard try run("/usr/bin/codesign", ["-fs", "-", viewer.path]) == 0 else { throw Problem("could not sign the fixture app") }
        let notes = shelf.appendingPathComponent("Notes.rtfd"), sub = shelf.appendingPathComponent("Sub")
        _ = try updatePreferences(shelfFixture.install.state) { $0.fileSelected = shelfFixture.ids[0] }
        let shelfHost = try startHost(shelfFixture.install)
        defer { retire([shelfHost]) }
        _ = await settled(shelfHost)
        ModalStub.response = .cancel
        let panelsBefore = ModalStub.panels.count
        _ = await js(shelfHost, "send('reviewFiles', {restore: false}); true")
        _ = await waitUntil(10) { ModalStub.panels.count == panelsBefore + 1 }
        _ = await js(shelfHost, "send('reviewFiles', {restore: true}); true")
        _ = await waitUntil(10) { ModalStub.panels.count == panelsBefore + 2 }
        let offered = Array(ModalStub.panels.dropFirst(panelsBefore))
        try check(
            offered.count == 2
                && offered.allSatisfy { types in
                    !admitted(viewer, by: types) && !admitted(notes, by: types) && admitted(shelf.appendingPathComponent("loose.xyzp"), by: types)
                        && admitted(sub, by: types)
                },
            "the file panel of Apply file icons… and Restore file icons… offers folders and files but no app or document package, also when the pack draws other file types")
        let alertsBefore = ModalStub.alerts.count
        let chosePackages = await choose(shelfHost, [viewer, notes, sub], restore: false, button: "Apply", until: "applied.")
        let asked = ModalStub.alerts.dropFirst(alertsBefore).map(\.info).joined(separator: "\n")
        let inside = ["Contents/Resources/badge.xyzp", "Contents/Resources/toolbar.pcraft"].map(viewer.appendingPathComponent)
            + [notes.appendingPathComponent("inside.pcraft")]
        let keptFolders = storedPrefs(shelfFixture.install)?.fileFolders ?? [:]
        try check(
            chosePackages && asked.contains("Packages and apps are left alone: Viewer.app, Notes.rtfd.")
                && inside.allSatisfy { !marked($0) && !flagged($0) } && marked(sub.appendingPathComponent("x.pcraft"))
                && keptFolders.keys.map(realFolderPath) == [realFolderPath(sub.path)]
                && (try run("/usr/bin/codesign", ["--verify", "--deep", "--strict", viewer.path])) == 0,
            "an app or a document package chosen with a folder is left alone and named: nothing inside it changes, the app's signature still checks out, and only the folder is kept up to date")

        // A chosen file with BetterIcon's icon for other types, after the file type pack changed to one without such art.
        let released = try fixture("released", [("Explicit", explicitFiles), ("Listed only", ["FileTypes/pcraft.png": plumPNG])])
        let posterDir = try folder(root.appendingPathComponent("released/Chosen"), ["poster.xyzp": Data("p".utf8)])
        let poster = posterDir.appendingPathComponent("poster.xyzp")
        let releasedLib = try PackLibrary(released.install.state.appendingPathComponent("Packs"))
        releasedLib.formats = formats
        guard let explicitPack = releasedLib.visible([]).first(where: { $0.id == released.ids[0] }) else {
            throw Problem("the fixture pack is missing")
        }
        let fileStore = AppIcons(released.install.state.appendingPathComponent("Project File Icons"))
        let engine = FolderIcons(formats: formats)
        let earlier = fileStore.filePlans(
            [poster], pack: explicitPack, artwork: [:], formats: formats, restore: false, unlisted: engine.unlisted, openers: FileOpeners())
        for plan in earlier.plans { _ = try fileStore.perform(plan.review, apps: plan.apps, pack: plan.pack) }
        let given = flagged(poster) && fileStore.hasRecord(poster.path)
        _ = try updatePreferences(released.install.state) { $0.fileSelected = released.ids[1] }
        let releasedHost = try startHost(released.install)
        defer { retire([releasedHost]) }
        let panelsNow = ModalStub.panels.count
        let releasedDone = await choose(
            releasedHost, [poster], restore: false, button: "Apply", until: "removed from files that no app this pack has art for opens now.")
        let releasedTypes = ModalStub.panels.count > panelsNow ? ModalStub.panels[panelsNow] : []
        try check(
            given && admitted(poster, by: releasedTypes) && releasedDone && !flagged(poster)
                && getxattr(poster.path, resourceFork, nil, 0, 0, XATTR_NOFOLLOW) < 0 && !fileStore.hasRecord(poster.path),
            "after a change to a file type pack without art for other types, Apply file icons… still offers a chosen file of another type with BetterIcon's icon, and takes that icon off")

        // Restore of a kept folder while the folder watcher runs.
        let race = try fixture("restore-race", [("Explicit", explicitFiles)])
        var raceFiles = [String: Data]()
        for index in 0..<200 {
            raceFiles[String(format: "f%03d.pcraft", index)] = Data("f\(index)".utf8)
            raceFiles[String(format: "g%03d.xyzp", index)] = Data("g\(index)".utf8)
        }
        let raceDir = try folder(root.appendingPathComponent("restore-race/Watched"), raceFiles)
        let raceURLs = raceFiles.keys.sorted().map(raceDir.appendingPathComponent)
        _ = try updatePreferences(race.install.state) {
            $0.fileFolders = [raceDir.path: race.ids[0]]
            $0.fileSelected = race.ids[0]
        }
        let raceHost = try startHost(race.install)
        defer { retire([raceHost]) }
        let raceCaught = await waitUntil(180) { raceURLs.allSatisfy(marked) }
        try await Task.sleep(nanoseconds: 1_000_000_000)
        let raceRestored = await choose(raceHost, [raceDir], restore: true, button: "Restore", until: "restored.")
        try await Task.sleep(nanoseconds: 5_000_000_000)
        let raceLeft = raceURLs.filter { marked($0) || flagged($0) }
        if !raceLeft.isEmpty { FileHandle.standardError.write(Data("BetterIcon checks: \(raceLeft.count) files kept an icon after Restore\n".utf8)) }
        try check(
            raceCaught && raceRestored && raceLeft.isEmpty && storedPrefs(race.install)?.fileFolders == nil,
            "Restore file icons… on a folder kept up to date takes every icon off while the folder watcher runs, and stops keeping the folder")

        // Apply with another pack on a kept folder while the folder watcher runs, and what its confirmation says.
        let switching = try fixture("reapply-race", [("Explicit", explicitFiles), ("Listed only", ["FileTypes/pcraft.png": plumPNG])])
        var switchFiles = [String: Data]()
        for index in 0..<150 {
            switchFiles[String(format: "f%03d.pcraft", index)] = Data("f\(index)".utf8)
            switchFiles[String(format: "g%03d.xyzp", index)] = Data("g\(index)".utf8)
        }
        let switchDir = try folder(root.appendingPathComponent("reapply-race/Watched"), switchFiles)
        let listedFiles = switchFiles.keys.filter { $0.hasSuffix(".pcraft") }.sorted().map(switchDir.appendingPathComponent)
        let otherFiles = switchFiles.keys.filter { $0.hasSuffix(".xyzp") }.sorted().map(switchDir.appendingPathComponent)
        _ = try updatePreferences(switching.install.state) {
            $0.fileFolders = [switchDir.path: switching.ids[0]]
            $0.fileSelected = switching.ids[0]
        }
        let switchHost = try startHost(switching.install)
        defer { retire([switchHost]) }
        let switchCaught = await waitUntil(180) { (listedFiles + otherFiles).allSatisfy(marked) && otherFiles.allSatisfy(markedUnlisted) }
        _ = await settled(switchHost)
        _ = await js(switchHost, "send('select', {id: '\(switching.ids[1])', group: 'files'}); true")
        let selected = await statusUntil(switchHost, "File type icon pack selected.")
        let switchAlerts = ModalStub.alerts.count
        let switched = await choose(switchHost, [switchDir], restore: false, button: "Apply", until: "applied.")
        try await Task.sleep(nanoseconds: 5_000_000_000)
        let confirmation = ModalStub.alerts.dropFirst(switchAlerts).first
        try check(
            confirmation?.title == "Apply icons to 150 files?"
                && confirmation?.info.contains("It also takes its icons off 150 files of other types that no app this pack has art for opens now.") == true,
            "the confirmation of a folder Apply says how many files lose the icons BetterIcon gave them as files of other types")
        let onNew = listedFiles.filter { mark($0) == Data(digest(plumPNG).utf8) }.count
        let stillOther = otherFiles.filter { marked($0) || markedUnlisted($0) || flagged($0) }.count
        if onNew != listedFiles.count || stillOther > 0 {
            FileHandle.standardError.write(Data("BetterIcon checks: \(onNew) of \(listedFiles.count) on the new pack, \(stillOther) files of other types keep an icon\n".utf8))
        }
        let keptNow = (storedPrefs(switching.install)?.fileFolders ?? [:]).map { (realFolderPath($0.key), $0.value) }
        try check(
            switchCaught && selected && switched && onNew == listedFiles.count && stillOther == 0
                && keptNow.count == 1 && keptNow.first?.0 == realFolderPath(switchDir.path) && keptNow.first?.1 == switching.ids[1],
            "Apply file icons… with another pack on a folder kept up to date leaves every file on the new pack while the folder watcher runs")

        // Restore during the catch-up at start.
        let catchUp = try fixture("catch-up", [("Explicit", explicitFiles)])
        var catchFiles = [String: Data]()
        for index in 0..<1200 { catchFiles[String(format: "c%04d.pcraft", index)] = Data("c\(index)".utf8) }
        let catchDir = try folder(root.appendingPathComponent("catch-up/Watched"), catchFiles)
        let catchURLs = catchFiles.keys.sorted().map(catchDir.appendingPathComponent)
        _ = try updatePreferences(catchUp.install.state) {
            $0.fileFolders = [catchDir.path: catchUp.ids[0]]
            $0.fileSelected = catchUp.ids[0]
        }
        let catchHost = try startHost(catchUp.install)
        defer { retire([catchHost]) }
        let begun = await waitUntil(60) { catchURLs.prefix(400).filter(marked).count >= 20 }
        let themedThen = catchURLs.filter(marked).count
        let catchRestored = await choose(catchHost, [catchDir], restore: true, button: "Restore", until: "restored.")
        var lastCount = -1
        for _ in 0..<60 {
            try await Task.sleep(nanoseconds: 1_000_000_000)
            let count = catchURLs.filter(marked).count
            if count == lastCount { break }
            lastCount = count
        }
        let catchLeft = catchURLs.filter { marked($0) || flagged($0) }.count
        if catchLeft > 0 { FileHandle.standardError.write(Data("BetterIcon checks: \(catchLeft) files kept an icon after a Restore during the catch-up\n".utf8)) }
        try check(
            begun && themedThen < catchURLs.count && catchRestored && catchLeft == 0 && storedPrefs(catchUp.install)?.fileFolders == nil,
            "Restore file icons… during the catch-up at start ends that pass: no file of the folder keeps BetterIcon's icon")

        // One kept folder inside another, on different packs, over two starts.
        let nested = try fixture("nested", [("Outer pack", ["FileTypes/pcraft.png": orangePNG]), ("Inner pack", ["FileTypes/PhotoCraft-files.png": tealPNG])])
        let outer = try folder(root.appendingPathComponent("nested/Outer"), [
            "o.pcraft": Data("o".utf8), "Inner/i.pcraft": Data("i".utf8), "Inner/j.xyzp": Data("j".utf8),
        ])
        let inner = outer.appendingPathComponent("Inner")
        let o = outer.appendingPathComponent("o.pcraft"), i = inner.appendingPathComponent("i.pcraft"), j = inner.appendingPathComponent("j.xyzp")
        let outerMark = Data(digest(orangePNG).utf8), innerMark = Data(digest(tealPNG).utf8)
        _ = try updatePreferences(nested.install.state) {
            $0.fileFolders = [outer.path: nested.ids[0], inner.path: nested.ids[1]]
            $0.fileSelected = nested.ids[1]
        }
        let firstStart = try startHost(nested.install)
        let nestedSettled = await waitUntil(60) {
            mark(o) == outerMark && mark(i) == innerMark && mark(j) == innerMark && markedUnlisted(j)
        }
        try await Task.sleep(nanoseconds: 2_000_000_000)
        let times = [i, j].map(ctime)
        retire([firstStart])
        let sentinel = outer.appendingPathComponent("new.pcraft")
        try Data("n".utf8).write(to: sentinel)
        let secondStart = try startHost(nested.install)
        defer { retire([secondStart]) }
        let reached = await waitUntil(60) { mark(sentinel) == outerMark }
        try await Task.sleep(nanoseconds: 3_000_000_000)
        try check(
            nestedSettled && reached && mark(i) == innerMark && mark(j) == innerMark && markedUnlisted(j) && [i, j].map(ctime) == times,
            "with one kept folder inside another, each keeps its own pack: the catch-up at start leaves the inner folder's icons, those for other file types included, as they are")

        // Files of listed formats inside a package and a hidden folder of a kept folder.
        let tucked = try fixture("tucked", [("Explicit", explicitFiles)])
        let tuckedDir = try folder(root.appendingPathComponent("tucked/Watched"), [
            "Notes.rtfd/TXT.rtf": Data("{\\rtf1}".utf8), ".cache/keep.txt": Data("k".utf8),
        ])
        _ = try updatePreferences(tucked.install.state) {
            $0.fileFolders = [tuckedDir.path: tucked.ids[0]]
            $0.fileSelected = tucked.ids[0]
        }
        let tuckedHost = try startHost(tucked.install)
        defer { retire([tuckedHost]) }
        try await Task.sleep(nanoseconds: 1_500_000_000)
        let insides = [tuckedDir.appendingPathComponent("Notes.rtfd/inside.pcraft"), tuckedDir.appendingPathComponent(".cache/thumb.pcraft")]
        let visible = tuckedDir.appendingPathComponent("visible.pcraft")
        for file in insides + [visible] { try Data("t".utf8).write(to: file) }
        let seen = await waitUntil(30) { marked(visible) }
        try await Task.sleep(nanoseconds: 3_000_000_000)
        try check(
            seen && insides.allSatisfy { !marked($0) && !flagged($0) },
            "the folder watcher leaves alone files of listed formats inside a package or a hidden folder of a kept folder, as the folder pass does")

        // The kept folder's pack, edited while BetterIcon runs.
        let edited = try fixture("edited", [("Explicit", explicitFiles)])
        let editedDir = try folder(root.appendingPathComponent("edited/Watched"), ["w1.xyzp": Data("w1".utf8)])
        let w1 = editedDir.appendingPathComponent("w1.xyzp"), w3 = editedDir.appendingPathComponent("w3.xyzp")
        let plainW = try systemImage(w1)
        _ = try updatePreferences(edited.install.state) {
            $0.fileFolders = [editedDir.path: edited.ids[0]]
            $0.fileSelected = edited.ids[0]
        }
        let editHost = try startHost(edited.install)
        defer { retire([editHost]) }
        let editCaught = await waitUntil(30) { markedUnlisted(w1) }
        _ = await settled(editHost)
        _ = await js(editHost, "send('editor', {mode: 'edit', group: 'files'}); true")
        let opened = await jsUntil(editHost, "el('editor').open")
        _ = await js(editHost, "send('clearAssignment', {craft: '*PhotoCraft'}); send('savePack', {name: 'Explicit', author: ''}); true")
        let saved = await statusUntil(editHost, "Icon pack saved.")
        let off = await waitUntil(30) { !marked(w1) && !markedUnlisted(w1) }
        try Data("w3".utf8).write(to: w3)
        try await Task.sleep(nanoseconds: 4_000_000_000)
        try check(
            editCaught && opened && saved && off && eventually { try distance(systemImage(w1), plainW) < 0.02 } && !marked(w3) && !flagged(w3),
            "after the kept folder's pack is edited to drop its art for other file types, BetterIcon takes that art off the folder's files and gives it to no new file while it runs")

        // The status line after a pack with items that cannot be used is chosen.
        let leftOutFixture = try fixture("left-out", [])
        let solid = try folder(root.appendingPathComponent("left-out/Published"), [
            "PhotoCraft.webp": webp("A13"), "GridCraft.webp": webp("A15"), "FileTypes/pcraft.webp": webp("A10"), "FileTypes/psd.png": tealPNG,
        ])
        let at = { (name: String) in solid.appendingPathComponent(name).path }
        let listed = try PublishedPacks.packs(from: JSONSerialization.data(withJSONObject: [[
            "ID": "Craft-Icons-Checks/Left out", "Name": "Left out", "Author": "Checks", "Status": "Downloaded",
            "Icons": ["PhotoCraft": at("PhotoCraft.webp"), "GridCraft": at("GridCraft.webp")],
            "FileIcons": [".pcraft": at("FileTypes/pcraft.webp"), ".psd": at("FileTypes/psd.png")], "AppFileIcons": [String: String](),
            "CanApps": true, "CanFiles": true, "HasPreview": false, "HasFilePreview": false,
        ] as [String: Any]]))
        let leftOutHost = try startHost(leftOutFixture.install)
        defer { retire([leftOutHost]) }
        _ = await settled(leftOutHost)
        leftOutHost.builtins = listed
        _ = await js(leftOutHost, "send('select', {id: 'Craft-Icons-Checks/Left out', group: 'apps'}); true")
        let appsNote = await statusUntil(leftOutHost, "App icon pack selected. Left out: GridCraft. Animated WebP artwork is not supported.")
        _ = await settled(leftOutHost)
        _ = await js(leftOutHost, "send('select', {id: 'Craft-Icons-Checks/Left out', group: 'files'}); true")
        let filesNote = await statusUntil(
            leftOutHost, "File type icon pack selected. Left out: .pcraft. The file is named .webp but is not a WebP image.")
        try check(
            appsNote && filesNote,
            "choosing a pack with items that cannot be used names them on the status line, in the app list and in the file type list")

        // A file type pack with art only for other file types.
        let lightFixture = try fixture("light-only", [("Light", ["FileTypes/LightCraft-files.png": plumPNG])])
        _ = try updatePreferences(lightFixture.install.state) { $0.fileSelected = lightFixture.ids[0] }
        let lightHost = try startHost(lightFixture.install)
        defer { retire([lightHost]) }
        let lightShown = await jsUntil(
            lightHost, "el('fileDetail').textContent === 'Other LightCraft files / Personal pack' && !el('applyFiles').disabled")
        try check(lightShown, "with a file type pack that draws only other file types, Manage Icons names them and Apply file icons… stays available")
    }
    // MARK: Damaged files, unused artwork, locations, failed downloads, and packs others made

    /// The app's own program on a fixture: how it ended, what it printed, and what it said went wrong.
    static func command(_ resources: URL, _ fixture: URL, _ arguments: [String]) throws -> (status: Int32, out: String, errors: String) {
        let p = Process(), out = Pipe(), errors = Pipe()
        p.executableURL = resources.deletingLastPathComponent().appendingPathComponent("MacOS/BetterIcon")
        p.arguments = ["--fixture", fixture.path] + arguments
        p.standardOutput = out
        p.standardError = errors
        try p.run()
        let printed = out.fileHandleForReading.readDataToEndOfFile(), said = errors.fileHandleForReading.readDataToEndOfFile()
        p.waitUntilExit()
        return (p.terminationStatus, String(decoding: printed, as: UTF8.self), String(decoding: said, as: UTF8.self))
    }
    /// Every file below a folder, by its path there, with the checksum of its bytes.
    static func files(below dir: URL) -> [String: String] {
        var found = [String: String]()
        for path in fm.enumerator(atPath: dir.path)?.allObjects as? [String] ?? [] {
            var isFolder: ObjCBool = false
            let file = dir.appendingPathComponent(path)
            guard fm.fileExists(atPath: file.path, isDirectory: &isFolder), !isFolder.boolValue else { continue }
            found[path] = contents(file).map(digest) ?? "unreadable"
        }
        return found
    }
    /// What can be left of a saved file: a part of it, an empty object, nothing, or bytes that are no text.
    static func damages(_ whole: Data) -> [(name: String, bytes: Data)] {
        [
            ("cut short", Data(whole.prefix(whole.count * 3 / 5))), ("an empty object", Data("{}".utf8)), ("empty", Data()),
            ("no text", Data([0x7b, 0xff, 0x00, 0x80])),
        ]
    }
    /// Whether a process shows a window as large as an alert.
    static func showsAlert(_ process: Int32) -> Bool {
        let windows = CGWindowListCopyWindowInfo([.optionOnScreenOnly], kCGNullWindowID) as? [[String: Any]] ?? []
        return windows.contains { window in
            guard (window[kCGWindowOwnerPID as String] as? NSNumber)?.int32Value == process,
                let box = window[kCGWindowBounds as String] as? [String: Any]
            else { return false }
            return (box["Height"] as? NSNumber)?.doubleValue ?? 0 > 100
        }
    }
    /// A pack's images by item, with the mark of art for all of an app's files as the editor names it.
    static func artwork(_ pack: Pack) -> [String: String] {
        var found = pack.icons.merging(pack.documents) { icon, _ in icon }.mapValues(\.path)
        for (app, art) in pack.unlisted { found["*" + app] = art.path }
        return found
    }
    static func personalPacks(_ library: PackLibrary) -> [String: [String: String]] {
        Dictionary(uniqueKeysWithValues: library.visible([]).filter(\.personal).map { ($0.id, artwork($0)) })
    }
    /// The folders of a personal pack's images, one for each time it was saved, while they are there.
    static func revisions(_ packs: URL, _ id: String) -> [String] {
        ((try? fm.contentsOfDirectory(atPath: packs.appendingPathComponent(String(id.dropFirst("User/".count))).path)) ?? [])
            .filter { UUID(uuidString: $0) != nil }.sorted()
    }
    /// Change a library as versions up to 1.36.2 do: they leave no description beside the images they store, and no mark in the
    /// folder of a pack the user removed.
    @discardableResult static func asEarlier<T>(_ packs: URL, _ change: () throws -> T) throws -> T {
        let before = files(below: packs), result = try change()
        for path in files(below: packs).keys
        where before[path] == nil && ["bettericon-pack.json", "removed", "absent", "recovered"].contains((path as NSString).lastPathComponent) {
            try fm.removeItem(at: packs.appendingPathComponent(path))
        }
        return result
    }
    /// An image as some encoders write it, with its data in chunks of 64 bytes, and where each of these chunks ends.
    /// A PNG whose image data was changed in place, with its length and everything else as it was.
    static func changed(_ png: Data) -> Data {
        guard let kind = png.range(of: Data("IDAT".utf8)) else { return png }
        let size = png[kind.lowerBound - 4..<kind.lowerBound].reduce(0) { $0 << 8 | Int($1) }, middle = kind.upperBound + size / 2
        var bytes = png
        for at in middle..<middle + min(40, size / 4) { bytes[at] ^= 0x5a }
        return bytes
    }
    static func inChunks(_ png: Data) -> (png: Data, ends: [Int]) {
        func number(_ n: UInt32) -> Data { Data([24, 16, 8, 0].map { UInt8(truncatingIfNeeded: n >> $0) }) }
        func chunk(_ kind: String, _ data: Data) -> Data {
            var sum = UInt32.max
            for byte in Data(kind.utf8) + data {
                sum ^= UInt32(byte)
                for _ in 0..<8 { sum = sum & 1 == 1 ? sum >> 1 ^ 0xedb8_8320 : sum >> 1 }
            }
            return number(UInt32(data.count)) + Data(kind.utf8) + data + number(~sum)
        }
        var at = 8, head = Data(), packed = Data()
        while at + 8 <= png.count {
            let size = png[at..<at + 4].reduce(0) { $0 << 8 | Int($1) }, kind = png[at + 4..<at + 8], data = png[at + 8..<at + 8 + size]
            if kind.elementsEqual("IHDR".utf8) { head = Data(data) }
            if kind.elementsEqual("IDAT".utf8) { packed += data }
            at += 12 + size
        }
        var made = png.prefix(8) + chunk("IHDR", head), ends = [Int]()
        for start in stride(from: 0, to: packed.count, by: 64) {
            made += chunk("IDAT", Data(packed[start..<min(start + 64, packed.count)]))
            ends.append(made.count)
        }
        return (Data(made + chunk("IEND", Data())), ends)
    }
    /// What each file of a folder shows: BetterIcon's marks on it, whether it has a custom icon, and the icon itself.
    static func fileIcons(_ dir: URL) -> [String: String] {
        Dictionary(uniqueKeysWithValues: files(below: dir).keys.map { name in
            let file = dir.appendingPathComponent(name)
            let data = [FolderIcons.marker, FolderIcons.unlistedMarker, resourceFork].map { (try? attribute($0, file)) ?? nil }
            return (name, data.map { $0.map { String(digest($0).prefix(12)) } ?? "none" }.joined(separator: "/") + "/\((try? customFlag(file)) == true)")
        })
    }

    /// The command line, run as the built app: one app at a time, also an app only main's list names, and saved files that
    /// cannot be read. And the app itself, which asks about such a file instead of ending.
    static func commandChecks(resources: URL, root: URL) throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        let s = try scene(root, "apps")
        let apps = try [(s.all, "QuasarCraft"), (s.all, "Craft Anything"), (s.all, "PhotoCraft"), (s.user, "PhotoCraft")].map { dir, name in
            try fixtureApp(dir, name, id: "local.bettericon.command.\(dir.lastPathComponent)-\(name.filter { $0 != " " })".lowercased(), icon: icon)
        }
        let state = s.root.appendingPathComponent("State")
        // Main's list of apps, as the pack helper keeps it, names an app BetterIcon does not have.
        try folder(Lists.folder(state), ["ArtCraftApps.json": Data(#"[{"Name": "QuasarCraft", "Id": "quasarcraft"}]"#.utf8)])
        defer { Craft.use([]) }
        Craft.useKnown(state: state, catalog: nil)
        let teal = try paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1))
        let pack = try PackLibrary(state.appendingPathComponent("Packs")).store(
            name: "Teal", author: "", files: ["PhotoCraft": teal, "QuasarCraft": teal, "CraftAnything": teal])
        /// Run one change, then name the apps that carry a custom icon.
        func themed(after arguments: [String]) throws -> String {
            let answer = try command(resources, s.root, arguments + ["--yes"])
            let changed = apps.filter { !clean($0) }.map { $0.deletingLastPathComponent().lastPathComponent + "/" + $0.deletingPathExtension().lastPathComponent }
            return "\(answer.status): " + changed.joined(separator: ", ")
        }
        let steps = [
            try themed(after: ["--apply", pack, "--scope", "shared", "--app", "QuasarCraft"]),
            try themed(after: ["--apply", pack, "--scope", "personal", "--app", "PhotoCraft"]),
            try themed(after: ["--restore", "--scope", "shared", "--app", "QuasarCraft"]),
            try themed(after: ["--apply", pack, "--scope", "all", "--app", "Craft Anything"]),
            try themed(after: ["--restore", "--scope", "all", "--app", "PhotoCraft"]),
            try themed(after: ["--restore", "--scope", "all", "--app", "CraftAnything"]),
        ]
        try check(
            steps == [
                "0: Shared/QuasarCraft", "0: Shared/QuasarCraft, Applications/PhotoCraft", "0: Applications/PhotoCraft",
                "0: Shared/Craft Anything, Applications/PhotoCraft", "0: Shared/Craft Anything", "0: ",
            ],
            "--apply and --restore with --app change that app alone, also an app only main's list names and an app by its name with a space: \(steps)")
        // A copy the user renamed: --list-apps prints its name, and --app takes the app's own.
        let beta = try fixtureApp(s.user, "FilmCraft Beta", id: "local.bettericon.command.beta", icon: icon)
        let before = files(below: s.root)
        let strangers = try [["--apply", pack], ["--restore"]].map { try command(resources, s.root, $0 + ["--scope", "all", "--app", "NotAnApp", "--yes"]) }
        let names = try command(resources, s.root, ["--list-apps"]).out
        let renamed = try command(resources, s.root, ["--restore", "--scope", "all", "--app", "FilmCraft Beta", "--yes"])
        try check(
            strangers.allSatisfy {
                $0.status == 1 && $0.out.isEmpty
                    && $0.errors.contains("Unrecognized app: NotAnApp. Use the app’s own name, such as PhotoCraft, also for a copy with another name.")
            } && names.contains("\tFilmCraft Beta\t") && renamed.status == 1
                && renamed.errors.contains("Unrecognized app: FilmCraft Beta. Use the app’s own name, such as FilmCraft, also for a copy with another name.")
                && files(below: s.root) == before,
            "--app with a name no app has is refused, and nothing changes, and for a renamed copy the message has the app's own name: \(strangers.map(\.errors)) \(renamed.errors)")
        try fm.removeItem(at: beta)

        let list = state.appendingPathComponent("Packs/library.json"), preferences = state.appendingPathComponent("preferences.json")
        var wrong = [String]()
        for (file, flags) in [(list, ["--list-packs", "--restore", "--apply"]), (preferences, ["--list-apps", "--list-packs", "--restore", "--apply"])] {
            guard let whole = contents(file) else { throw Problem("the fixture has no " + file.lastPathComponent) }
            for damage in damages(whole) {
                try damage.bytes.write(to: file)
                let before = files(below: s.root)
                for flag in flags {
                    let answer = try command(resources, s.root, [flag] + (flag == "--apply" ? [pack, "--scope", "all", "--yes"] : []))
                    let told = answer.errors.contains("The file \(file.lastPathComponent) is damaged.") && answer.errors.contains("then open it")
                        && answer.errors.contains(file.path)
                    if answer.status != 1 || !told || !answer.out.isEmpty {
                        wrong.append("\(flag) with \(file.lastPathComponent) \(damage.name): \(answer.status) \(answer.errors)")
                    }
                }
                if files(below: s.root) != before { wrong.append("\(file.lastPathComponent) \(damage.name): files changed") }
            }
            try whole.write(to: file)
        }
        let listed = try command(resources, s.root, ["--list-packs"])
        try check(
            wrong.isEmpty && listed.status == 0 && listed.out.contains("Teal (personal)"),
            "with a damaged list of packs or damaged preferences the command line names the file and what to do, and changes nothing: \(wrong)")

        guard let whole = contents(preferences) else { throw Problem("the fixture has no preferences") }
        let cut = damages(whole)[0].bytes
        try cut.write(to: preferences)
        let app = Process()
        app.executableURL = resources.deletingLastPathComponent().appendingPathComponent("MacOS/BetterIcon")
        app.arguments = ["--fixture", s.root.path, "--menu-bar-only"]
        app.standardOutput = FileHandle.nullDevice
        app.standardError = FileHandle.nullDevice
        try app.run()
        let asks = eventually(30) { showsAlert(app.processIdentifier) }
        let waits = app.isRunning && contents(preferences) == cut
        app.terminate()
        app.waitUntilExit()
        try whole.write(to: preferences)
        try check(asks && waits, "the app itself, started hidden with damaged preferences, asks in a window instead of ending, and leaves the file as it is")
    }
    /// The list of personal packs made again from the packs' folders, a damaged file of choices, and a damaged record.
    static func savedDataChecks(resources: URL, root: URL) throws {
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let published = try PublishedPacks(resources: resources, state: root.appendingPathComponent("State"))
        let teal = try paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1))
        let orange = try paint(root.appendingPathComponent("orange.png"), NSColor(srgbRed: 0.95, green: 0.45, blue: 0.1, alpha: 1))
        let tealPNG = try Data(contentsOf: teal), orangePNG = try Data(contentsOf: orange)
        let packs = root.appendingPathComponent("Packs"), file = packs.appendingPathComponent("library.json")
        func open(recovering: Bool = false) throws -> PackLibrary {
            let library = try PackLibrary(packs, recovering: recovering)
            library.formats = published.formats
            return library
        }
        func titles(_ library: PackLibrary) -> [String] { library.visible([]).filter(\.personal).map(\.title).sorted() }
        let library = try open()
        let firstID = try library.importPack(folder(root.appendingPathComponent("Source"), [
            "PhotoCraft.png": tealPNG, "ArtCraft Launcher.png": tealPNG, "FileTypes/PhotoCraft-files.png": orangePNG,
            "FileTypes/pcraft.png": tealPNG,
        ]))
        guard let first = library.visible([]).first(where: { $0.id == firstID }) else { throw Problem("the fixture pack is missing") }
        // An edit, so the pack's folder holds two revisions.
        var edit = published.storedFiles(first)
        edit["PhotoCraft"] = orange
        _ = try library.store(name: "Aqua", author: "Ann", files: edit, editing: first)
        _ = try library.store(name: "Blue", author: "", files: ["FilmCraft": teal])
        let oldID = try library.store(name: "Old", author: "Olga", files: [".psd": orange])
        let hidden = Pack(id: "Craft-Icons-Checks/Hidden", name: "Hidden", author: "Checks", icons: [:])
        try library.remove(hidden)
        // As versions up to 1.36.2 stored a pack: nothing beside its images.
        let oldFolder = packs.appendingPathComponent(String(oldID.dropFirst("User/".count))).appendingPathComponent(revisions(packs, oldID)[0])
        try fm.removeItem(at: oldFolder.appendingPathComponent("bettericon-pack.json"))
        let before = personalPacks(library)
        guard let whole = contents(file), revisions(packs, firstID).count == 2, before.count == 3 else { throw Problem("the fixture library is incomplete") }
        var wrong = [String](), names = [String]()
        for damage in damages(whole) {
            try damage.bytes.write(to: file)
            let refused = failure { _ = try PackLibrary(packs) }
            let again = try open(recovering: true)
            let made = again.trouble == .damaged && personalPacks(again) == before
                && titles(again) == ["Aqua / Ann (personal)", "Blue (personal)", "Recovered icon pack (personal)"]
            let untouched = contents(file) == damage.bytes
            let kept = try again.renew() ?? "nothing"
            names.append(kept)
            let reread = try open()
            if !refused.contains("library.json") || !made || !untouched || contents(packs.appendingPathComponent(kept)) != damage.bytes
                || personalPacks(reread) != before || reread.trouble != nil
            {
                wrong.append("\(damage.name): \(refused) \(made) \(untouched) \(titles(again))")
            }
        }
        try check(
            wrong.isEmpty && names == ["library.damaged.json", "library.damaged-2.json", "library.damaged-3.json", "library.damaged-4.json"],
            "a damaged list of personal packs is made again from their folders, each pack with its name, author and artwork in use, and every damaged file is kept under a name of its own: \(wrong) \(names)")
        // One entry of the list is damaged.
        guard var json = try JSONSerialization.jsonObject(with: whole) as? [String: Any], var entries = json["personal"] as? [[String: Any]],
            let blue = entries.firstIndex(where: { $0["name"] as? String == "Blue" })
        else { throw Problem("unreadable library.json") }
        entries[blue]["revision"] = 5
        json["personal"] = entries
        try JSONSerialization.data(withJSONObject: json).write(to: file)
        let partly = try open(recovering: true)
        try check(
            partly.trouble == .damaged && personalPacks(partly) == before
                && titles(partly) == ["Aqua / Ann (personal)", "Blue (personal)", "Old / Olga (personal)"]
                && !partly.visible([hidden]).contains(where: { $0.id == hidden.id }),
            "one damaged entry costs no other pack its name, and its own pack is made again from its folder: \(titles(partly))")
        try fm.removeItem(at: file)
        let gone = try open(recovering: true)
        let madeAnew = gone.trouble == .missing && personalPacks(gone) == before
        let noName = try gone.renew()
        try check(
            madeAnew && noName == nil && personalPacks(try open()) == before,
            "a list that is gone while the packs' folders are there is made again too, so nothing takes the artwork for unused")
        // Nothing in an empty folder: no packs, and nothing to tell.
        try check(
            try PackLibrary(root.appendingPathComponent("No packs"), recovering: true).trouble == nil,
            "without a list and without packs there is nothing to make again")

        try packFolderChecks(published, teal: teal, orange: orange, root: root.appendingPathComponent("Folders"))
        let aside = try folder(root.appendingPathComponent("Aside"), Dictionary(uniqueKeysWithValues: [
            "preferences.json", "preferences.lock", "preferences.damaged.json", "old settings.txt", ".DS_Store", "preferences.json.sb-2ebc1421-2ufmHJ",
            "Packs/library.json",
        ].map { ($0, Data("x".utf8)) }))
        let found = setAside(in: aside, own: ["preferences.json", "preferences.lock"]).map(\.lastPathComponent).sorted()
        try check(
            found == ["old settings.txt", "preferences.damaged.json"],
            "a file beside BetterIcon's own counts as set aside under any name, and what a save shows there for a moment does not: \(found)")

        let state = root.appendingPathComponent("Choices")
        try Choices.update(state) { $0.openAtLogin = true }
        let cut = Data("{\"openAtLogin\": tr".utf8)
        try cut.write(to: Choices.url(state))
        let off = Choices.load(state)?.openAtLogin == false && Choices.unreadable(state)
        try Choices.update(state) { $0.locationsKnown = true }
        try check(
            off && !Choices.unreadable(state) && Choices.load(state)?.openAtLogin == false
                && contents(state.appendingPathComponent("choices.damaged.json")) == cut,
            "a damaged file of choices counts as opening at login turned off, and the next choice is saved beside it, not over it")

        let s = try scene(root, "record")
        _ = try fixtureApp(s.all, "FilmCraft", id: "local.bettericon.damaged.record-film", icon: resources.appendingPathComponent("BetterIcon.icns"))
        try s.apply(Pack(id: "Checks/Teal", name: "Teal", author: "Checks", icons: ["FilmCraft": teal]))
        let record = recordURL(s.state, try s.path("FilmCraft"))
        let readable = s.store.recordsReadable()
        try Data("{\"identity\":".utf8).write(to: record)
        let row = s.store.review(apps: s.apps(), pack: .defaults, scope: nil, restore: true).rows.first
        try check(
            readable && !s.store.recordsReadable() && row?.change == false && row?.message == "BetterIcon’s record of this icon is damaged, so it is left as it is.",
            "an app whose record is damaged is left alone, and the review says why: \(row?.message ?? "no row")")
    }
    /// What the folders of personal packs tell once this version and earlier ones have both run on them: which pack a list made
    /// again has, at which revision, and what the clean-up deletes.
    static func packFolderChecks(_ published: PublishedPacks, teal: URL, orange: URL, root: URL) throws {
        let tealPNG = try Data(contentsOf: teal), orangePNG = try Data(contentsOf: orange)
        func open(_ packs: URL, recovering: Bool = false) throws -> PackLibrary {
            let library = try PackLibrary(packs, recovering: recovering)
            library.formats = published.formats
            return library
        }
        /// Each personal pack by its name, with the color of its PhotoCraft icon.
        func shown(_ library: PackLibrary) -> [String: String] {
            Dictionary(uniqueKeysWithValues: library.visible([]).filter(\.personal).map { pack in
                let art = contents(pack.icons["PhotoCraft"])
                return (pack.name, art == tealPNG ? "teal" : art == orangePNG ? "orange" : "nothing")
            })
        }
        func edit(_ library: PackLibrary, _ id: String, _ art: URL) throws {
            guard let pack = library.visible([]).first(where: { $0.id == id }) else { throw Problem("the fixture pack is missing") }
            _ = try library.store(name: pack.name, author: pack.author, files: ["PhotoCraft": art], editing: pack)
        }
        func remove(_ library: PackLibrary, _ id: String) throws {
            guard let pack = library.visible([]).first(where: { $0.id == id }) else { throw Problem("the fixture pack is missing") }
            try library.remove(pack)
        }
        /// The packs' folders by name, each with the number of its revisions that still hold an image.
        func held(_ packs: URL, _ ids: [String: String]) -> [String: Int] {
            ids.mapValues { id in
                let folder = packs.appendingPathComponent(String(id.dropFirst("User/".count)))
                return revisions(packs, id).filter { files(below: folder.appendingPathComponent($0)).keys.contains { $0.hasSuffix(".png") } }.count
            }
        }
        let hidden = Pack(id: "Craft-Icons-Checks/Hidden", name: "Hidden", author: "Checks", icons: [:])

        // This version stored four packs. An earlier one edited a pack then, and removed another. This one removed a third, whose
        // images are still used.
        let packs = root.appendingPathComponent("Packs"), file = packs.appendingPathComponent("library.json")
        let library = try open(packs)
        let names = ["Edited", "Gone", "Keep", "Taken"]
        let ids = try Dictionary(uniqueKeysWithValues: names.map { ($0, try library.store(name: $0, author: "", files: ["PhotoCraft": teal])) })
        try asEarlier(packs) {
            try edit(library, ids["Edited"]!, orange)
            try remove(library, ids["Taken"]!)
        }
        try library.remove(hidden)
        let goneArt = library.visible([]).first { $0.id == ids["Gone"] }.map { Array(artwork($0).values) } ?? []
        try remove(library, ids["Gone"]!)
        guard let whole = contents(file) else { throw Problem("the fixture has no library.json") }
        let half = Data(whole.prefix(whole.count / 2))
        try half.write(to: file)
        let again = try open(packs, recovering: true)
        try check(
            again.trouble == .damaged && shown(again) == ["Edited": "orange", "Keep": "teal", "Taken": "teal"] && again.mayRelist
                && again.visible([hidden]).contains { $0.id == hidden.id },
            "a list that is made again has no pack BetterIcon removed itself, and tells that others taken off the list can be back: \(shown(again))")
        try whole.write(to: file)
        // What a save shows beside the list for a moment is no list that was set aside.
        try Data("{".utf8).write(to: packs.appendingPathComponent("library.json.sb-2ebc1421-2ufmHJ"))
        library.removeUnused(keeping: Set(goneArt))
        let before = personalPacks(library), afterClean = held(packs, ids)
        try check(
            shown(library) == ["Edited": "orange", "Keep": "teal"] && afterClean == ["Edited": 1, "Gone": 1, "Keep": 1, "Taken": 1],
            "the clean-up deletes the revision an earlier version replaced, and leaves the folder of a pack the list does not name, since it can be a lost pack's: \(afterClean)")
        // The clean-up has seen a list without the pack the earlier version removed.
        try half.write(to: file)
        let laterOn = try shown(open(packs, recovering: true))
        try fm.removeItem(at: file)
        let anew = try shown(open(packs, recovering: true))
        try check(
            laterOn == ["Edited": "orange", "Keep": "teal"] && anew == ["Edited": "orange", "Keep": "teal", "Taken": "teal"],
            "a pack that was not in the list at the last clean-up is in none that is made again for a damaged one, and in one for a list that was moved away: \(laterOn) \(anew)")
        // One entry is damaged: the rest of the list still says which packs it has.
        guard var json = try JSONSerialization.jsonObject(with: whole) as? [String: Any], var entries = json["personal"] as? [[String: Any]],
            let keep = entries.firstIndex(where: { $0["name"] as? String == "Keep" })
        else { throw Problem("unreadable library.json") }
        let keepID = entries[keep]["uuid"]
        entries[keep] = ["uuid": keepID as Any, "name": 5]
        json["personal"] = entries
        try JSONSerialization.data(withJSONObject: json).write(to: file)
        let partly = try open(packs, recovering: true), partlyShown = shown(partly)
        entries[keep] = ["name": "Keep"]
        json["personal"] = entries
        try JSONSerialization.data(withJSONObject: json).write(to: file)
        let nameless = try open(packs, recovering: true)
        try check(
            personalPacks(partly) == before && !partly.mayRelist && !partly.visible([hidden]).contains { $0.id == hidden.id }
                && shown(nameless) == ["Edited": "orange", "Keep": "teal"] && nameless.mayRelist,
            "a damaged entry brings back its own pack alone, also when it does not say whose it is: \(partlyShown) \(shown(nameless))")

        // An earlier version edits a pack this one described. Its list is damaged then, and this version makes a new one.
        let mixed = root.appendingPathComponent("Mixed"), first = try open(mixed), list = mixed.appendingPathComponent("library.json")
        let mine = try first.store(name: "Mine", author: "Ann", files: ["PhotoCraft": teal])
        try asEarlier(mixed) { try edit(first, mine, orange) }
        guard let good = contents(list) else { throw Problem("the fixture has no library.json") }
        try Data(good.prefix(good.count / 2)).write(to: list)
        let made = try open(mixed, recovering: true), madeShown = shown(made)
        let kept = try made.renew()
        made.removeUnused(keeping: [])
        let heldNow = held(mixed, ["Mine": mine])
        try good.write(to: list)
        let back = try shown(open(mixed))
        try check(
            madeShown == ["Mine": "orange"] && made.visible([]).last?.title == "Mine / Ann (personal)" && kept == "library.damaged.json"
                && heldNow == ["Mine": 2] && back == ["Mine": "orange"],
            "a pack an earlier version edited is listed again as it was saved last, under its name, and while the damaged list is kept, what it may name stays: \(madeShown) \(heldNow) \(back)")
        // What was made after the damaged list was last written is none of it.
        try fm.removeItem(at: list)
        let next = try open(mixed, recovering: true)
        _ = try next.renew()
        for art in [teal, orange] { try edit(next, mine, art) }
        next.removeUnused(keeping: [])
        let withDamaged = held(mixed, ["Mine": mine])
        try fm.removeItem(at: mixed.appendingPathComponent("library.damaged.json"))
        next.removeUnused(keeping: [])
        try check(
            withDamaged == ["Mine": 3] && held(mixed, ["Mine": mine]) == ["Mine": 1] && shown(next) == ["Mine": "orange"],
            "beside a damaged list the clean-up deletes only what was made later, and the rest once that file is gone: \(withDamaged) \(held(mixed, ["Mine": mine]))")

        // An older list was put back by hand: it names an earlier revision of one pack and lacks another.
        let older = root.appendingPathComponent("Older"), old = try open(older), oldList = older.appendingPathComponent("library.json")
        let one = try old.store(name: "One", author: "", files: ["PhotoCraft": teal])
        guard let earlier = contents(oldList) else { throw Problem("the fixture has no library.json") }
        try edit(old, one, orange)
        let two = try old.store(name: "Two", author: "", files: ["PhotoCraft": teal])
        try earlier.write(to: oldList)
        let reopened = try open(older)
        reopened.removeUnused(keeping: [])
        let oldHeld = held(older, ["One": one, "Two": two])
        try check(
            shown(reopened) == ["One": "teal"] && oldHeld == ["One": 2, "Two": 1],
            "with an older list put back, the clean-up leaves the later revision and the later pack it does not name: \(oldHeld)")
        // A pack this version removed, which an older list names again, in this version and in an earlier one.
        try remove(reopened, one)
        let removedShown = try shown(open(older))
        try earlier.write(to: oldList)
        let relisted = try open(older)
        relisted.removeUnused(keeping: [])
        let relistedShown = shown(relisted)
        try Data("{".utf8).write(to: oldList)
        let lostThen = try shown(open(older, recovering: true))
        try remove(relisted, one)
        try earlier.write(to: oldList)
        let byEarlier = try open(older)
        try asEarlier(older) { try edit(byEarlier, one, orange) }
        try fm.removeItem(at: oldList)
        let found = try open(older, recovering: true)
        _ = try found.renew()
        found.removeUnused(keeping: [])
        try check(
            removedShown.isEmpty && relistedShown == ["One": "teal"] && lostThen == ["One": "orange"]
                && found.mayRelist && shown(found) == ["One": "orange", "Two": "teal"]
                && held(older, ["One": one]) == ["One": 3],
            "the mark of a removed pack counts for nothing once the list names the pack again, or an earlier version saved it since: \(relistedShown) \(lostThen) \(shown(found))")
        // A removed pack's last images go with its mark.
        try remove(found, two)
        found.removeUnused(keeping: [])
        try check(
            !fm.fileExists(atPath: older.appendingPathComponent(String(two.dropFirst("User/".count))).path) && shown(try open(older)) == ["One": "orange"],
            "nothing is left of a removed pack that nothing uses")

        // An image of the revision in use is cut short, and the one before has it whole.
        let twice = root.appendingPathComponent("Twice"), pair = try open(twice)
        let both = try pair.store(name: "Both", author: "", files: ["PhotoCraft": teal, "FilmCraft": orange])
        try edit(pair, both, teal)
        guard let inUseNow = pair.visible([]).first(where: { $0.id == both })?.icons["PhotoCraft"] else { throw Problem("the fixture pack is missing") }
        try Data(tealPNG.dropLast(40)).write(to: inUseNow)
        let cutShort = try open(twice)
        cutShort.removeUnused(keeping: [])
        let heldLost = held(twice, ["Both": both])
        try edit(cutShort, both, orange)
        cutShort.removeUnused(keeping: [])
        try check(
            heldLost == ["Both": 2] && held(twice, ["Both": both]) == ["Both": 1] && shown(cutShort) == ["Both": "orange"],
            "the clean-up keeps the revisions before the one in use while that one has lost an image, and deletes them once nothing is lost: \(heldLost) \(held(twice, ["Both": both]))")
        // A pack that was edited, and whose earlier revision the clean-up has taken images out of since, as it was still in use.
        let home = root.appendingPathComponent("Home"), first2 = try open(home)
        let piece = try first2.store(name: "Piece", author: "Ann", files: ["PhotoCraft": teal, "FilmCraft": teal])
        let inUse = try artwork(first2.visible([]).first { $0.id == piece } ?? .defaults)["PhotoCraft"].map { [$0] } ?? []
        try edit(first2, piece, orange)
        first2.removeUnused(keeping: Set(inUse))
        /// The folder on another disk or Mac, where each folder gets a new date, with its list moved away.
        func copied(_ name: String, oldFirst: Bool = false) throws -> URL {
            let place = root.appendingPathComponent(name)
            try fm.copyItem(at: home, to: place)
            if oldFirst {
                // A copy that keeps no dates at all, with the earlier revision written last.
                for (path, _) in files(below: place) where path.hasSuffix(".png") {
                    let old = contents(place.appendingPathComponent(path)) == tealPNG
                    try fm.setAttributes([.modificationDate: Date().addingTimeInterval(old ? 0 : -60)], ofItemAtPath: place.appendingPathComponent(path).path)
                }
            }
            try fm.moveItem(at: place.appendingPathComponent("library.json"), to: root.appendingPathComponent(name + ".json"))
            return place
        }
        let away = try copied("Away"), moved = try open(away, recovering: true), movedShown = shown(moved)
        _ = try moved.renew()
        moved.removeUnused(keeping: [])
        let movedHeld = held(away, ["Piece": piece])
        try edit(moved, piece, teal)
        moved.removeUnused(keeping: [])
        let blind = try copied("Blind", oldFirst: true), guessed = try open(blind, recovering: true)
        _ = try guessed.renew()
        guessed.removeUnused(keeping: [])
        let guess = shown(guessed)
        try fm.removeItem(at: blind.appendingPathComponent("library.json"))
        try fm.moveItem(at: root.appendingPathComponent("Blind.json"), to: blind.appendingPathComponent("library.json"))
        let listedAgain = try shown(open(blind))
        try check(
            inUse.count == 1 && movedShown == ["Piece": "orange"] && movedHeld == ["Piece": 2] && held(away, ["Piece": piece]) == ["Piece": 1]
                && shown(moved) == ["Piece": "teal"] && guess == ["Piece": "teal"] && listedAgain == ["Piece": "orange"],
            "a pack made again from a copy of its folder has the artwork it was saved with last, its other revisions stay until it is edited, and the old list still works when it is put back: \(movedShown) \(movedHeld) \(guess) \(listedAgain)")
    }
    /// Packs others made: images and descriptions that cannot be read, a pack named Root, and file types its maker cleared.
    static func packFileChecks(resources: URL, root: URL) throws {
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let icon = try Data(contentsOf: resources.appendingPathComponent("BetterIcon.icns"))
        let published = try PublishedPacks(resources: resources, state: root.appendingPathComponent("State"))
        let packs = root.appendingPathComponent("Packs")
        let lib = try PackLibrary(packs)
        lib.formats = published.formats
        let teal = try Data(contentsOf: paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1)))
        let orange = try Data(contentsOf: paint(root.appendingPathComponent("orange.png"), NSColor(srgbRed: 0.95, green: 0.45, blue: 0.1, alpha: 1)))
        let cut = Data(teal.prefix(teal.count * 2 / 3)), brokenSVG = Data(#"<svg xmlns="http://www.w3.org/2000/svg"><rect width="1""#.utf8)
        var sources = 0
        /// The same files as a folder and as a ZIP.
        func sourcesOf(_ files: [String: Data]) throws -> [URL] {
            sources += 1
            // A pack without a description takes the name of its folder or ZIP.
            let dir = try folder(root.appendingPathComponent("Folder \(sources)"), files), zip = root.appendingPathComponent("ZIP \(sources).zip")
            guard try run("/bin/sh", ["-c", "cd \"$0\" && /usr/bin/zip -q -X -D -r \"$1\" .", dir.path, zip.path]) == 0 else { throw Problem("zip failed") }
            return [dir, zip]
        }
        func imported(_ source: URL) throws -> Pack {
            let id = try lib.importPack(source)
            guard let pack = lib.visible([]).first(where: { $0.id == id }) else { throw Problem("the imported pack is missing") }
            return pack
        }
        /// Why each way of importing these files is refused, or what it left behind.
        func refusals(_ files: [String: Data]) throws -> Set<String> {
            let before = self.files(below: packs), folders = try fm.contentsOfDirectory(atPath: packs.path).count
            let said = try sourcesOf(files).map { source in failure { _ = try lib.importPack(source) } }
            let kept = try self.files(below: packs) != before || fm.contentsOfDirectory(atPath: packs.path).count != folders
            return Set(said + (kept ? ["something was kept"] : []))
        }
        let found = try sourcesOf([
            "FilmCraft.svg": brokenSVG, "FilmCraft.png": teal, "PhotoCraft.svg": Data(), "PhotoCraft.png": orange, "GridCraft.png": cut,
            "GridCraft.icns": icon,
        ]).map(imported)
        try check(
            found.count == 2 && found.allSatisfy {
                contents($0.icons["FilmCraft"]) == teal && contents($0.icons["PhotoCraft"]) == orange && contents($0.icons["GridCraft"]) == icon
            },
            "an SVG that does not parse, an empty file and a PNG cut short each give way to the next image of their item, in a folder and in a ZIP")
        let alone = try refusals(["PhotoCraft.png": teal, "Craft Anything.svg": brokenSVG, "Craft Anything.jpg": teal])
        let shared = try refusals(["PhotoCraft.png": teal, "FileTypes/ArtCraft Launcher-files.png": cut])
        try check(
            alone == ["Craft Anything: The SVG must be a self-contained, static image."]
                && shared == ["ArtCraft Launcher files: The PNG file is damaged or incomplete."],
            "when no image of an item can be read the import is refused with the item's name, and nothing of the pack is kept: \(alone) \(shared)")
        // A PNG without its last bytes draws whole while all of its image data is there: its end mark takes the last 12, and the
        // last chunk's checksum the 4 before them.
        let chunks = inChunks(teal), ending = root.appendingPathComponent("ending.png"), tealLook = try look(root.appendingPathComponent("teal.png"))
        func drawsWhole(_ data: Data?) throws -> Bool {
            guard let data else { return false }
            try data.write(to: ending)
            return try look(ending) == tealLook
        }
        var lacking = [String]()
        for (name, image) in [("teal", teal), ("in chunks", chunks.png)] {
            for missing in [0, 1, 5, 11, 12, 13, 16] {
                for source in try sourcesOf(["PhotoCraft.png": Data(image.dropLast(missing))]) {
                    guard let pack = try? imported(source), try drawsWhole(contents(pack.icons["PhotoCraft"])) else {
                        lacking.append("\(name) without \(missing) bytes from \(source.lastPathComponent)")
                        continue
                    }
                    try lib.remove(pack)
                }
            }
        }
        let ends = [chunks.ends[2], chunks.ends[2] - 2, chunks.ends[2] - 4, chunks.ends[2] + 5, chunks.ends[0]]
        let short = try ends.map { try refusals(["PhotoCraft.png": Data(chunks.png.prefix($0))]) }
            + [17, 20, 60].map { try refusals(["PhotoCraft.png": Data(teal.dropLast($0))]) } + [refusals(["PhotoCraft.png": Data(teal.prefix(40))])]
        try check(
            lacking.isEmpty && short.allSatisfy { $0 == ["PhotoCraft: The PNG file is damaged or incomplete."] },
            "a PNG that lacks only what follows its image data is taken and draws whole, and one that lacks image data is refused, also when it ends between two chunks: \(lacking) \(Set(short.joined()))")
        // A piece of the image data whose checksum is wrong ends what ImageIO draws, unless it is the last one: there the data says.
        func wrongSum(_ png: Data, endingAt end: Int) -> Data {
            var bytes = png
            bytes[end - 1] ^= 1
            return bytes
        }
        let lastWrong = wrongSum(chunks.png, endingAt: chunks.ends.last!), firstWrong = wrongSum(chunks.png, endingAt: chunks.ends[0])
        let harmless = try sourcesOf(["PhotoCraft.png": lastWrong]).allSatisfy { source in
            guard let pack = try? imported(source) else { return false }
            defer { try? lib.remove(pack) }
            return try drawsWhole(contents(pack.icons["PhotoCraft"]))
        }
        let inside = try [changed(teal), changed(chunks.png), firstWrong].map { try refusals(["PhotoCraft.png": $0]) }
        // The same in the picture an ICO or an ICNS file holds.
        func little(_ n: Int, _ bytes: Int) -> Data { Data((0..<bytes).map { UInt8(truncatingIfNeeded: n >> ($0 * 8)) }) }
        func ico(_ picture: Data, _ size: Int) -> Data {
            little(0, 2) + little(1, 2) + little(1, 2) + Data([UInt8(size % 256), UInt8(size % 256), 0, 0]) + little(1, 2) + little(32, 2)
                + little(picture.count, 4) + little(22, 4) + picture
        }
        let bitmap = little(40, 4) + little(32, 4) + little(64, 4) + little(1, 2) + little(32, 2) + little(0, 4) + little(0, 4) + Data(count: 16)
            + Data(repeating: 200, count: 32 * 32 * 4) + Data(count: 32 * 4)
        let side = Artwork.dimension(root.appendingPathComponent("teal.png"))
        let soundICO = [("PNG", ico(teal, side)), ("bitmap", ico(bitmap, 32)), ("bitmap without its mask", ico(bitmap.dropLast(32 * 4), 32))]
        let goodTaken = try soundICO.filter { image in
            let pack = try? imported(sourcesOf(["PhotoCraft.ico": image.1])[0])
            if let pack { try lib.remove(pack) }
            return pack != nil
        }.map(\.0)
        let badICO = try [ico(Data(teal.dropLast(40)), side), ico(changed(teal), side), Data(ico(bitmap, 32).prefix(2000))].map { try refusals(["PhotoCraft.ico": $0]) }
        let badICNS = try refusals(["PhotoCraft.icns": Data(icon.prefix(icon.count / 2))])
        let next = try sourcesOf(["PhotoCraft.ico": Data(ico(teal, side).dropLast(40)), "PhotoCraft.png": orange]).map(imported)
        try check(
            harmless && inside.allSatisfy { $0 == ["PhotoCraft: The PNG file is damaged or incomplete."] } && goodTaken == soundICO.map(\.0)
                && badICO.allSatisfy { $0 == ["PhotoCraft: The ICO file is damaged or incomplete."] }
                && badICNS == ["PhotoCraft: The ICNS file is damaged or incomplete."]
                && next.allSatisfy { contents($0.icons["PhotoCraft"]) == orange },
            "image data that was changed or cut is noticed in a PNG, an ICO and an ICNS file, and a wrong checksum that changes nothing is not: \(harmless) \(inside) \(goodTaken) \(badICO) \(badICNS)")
        let whole = try paint(root.appendingPathComponent("whole.png"), NSColor.gray), part = root.appendingPathComponent("part.png")
        try cut.write(to: part)
        let before = try fm.contentsOfDirectory(atPath: packs.path).sorted()
        let unsaved = failure { _ = try lib.store(name: "Unsaved", author: "", files: ["PhotoCraft": whole, "FilmCraft": part]) }
        try check(
            try unsaved == "The PNG file is damaged or incomplete." && fm.contentsOfDirectory(atPath: packs.path).sorted() == before,
            "a pack that cannot be saved because one of its images is damaged leaves no folder behind: \(unsaved)")
        let meta = "bettericon-pack.json"
        func described(_ value: Any) throws -> [String: Data] { [meta: try JSONSerialization.data(withJSONObject: value), "PhotoCraft.png": teal] }
        let good: [String: Any] = ["Format": "BetterIcon.IconPack", "Version": 1, "Name": "Good", "Author": "Ann"]
        let strange = try [
            refusals(described([good])), refusals(described(good.merging(["Author": 7]) { _, new in new })),
            refusals(described(good.merging(["Name": ["Good"]]) { _, new in new })), refusals(described(good.filter { $0.key != "Name" })),
            refusals([meta: Data("{\"Format\":".utf8), "PhotoCraft.png": teal]),
        ]
        let words = "The pack’s description (bettericon-pack.json) can’t be read. Take that file out of the pack to import its icons without it."
        try check(
            strange.allSatisfy { $0 == [words] },
            "a description that is a list, has a field of the wrong type or lacks one, or is cut short, is refused in plain words: \(strange)")
        let broken = root.appendingPathComponent("Broken.zip")
        try Data("not a ZIP".utf8).write(to: broken)
        let noZIP = failure { _ = try lib.importPack(broken) }
        try check(noZIP.hasPrefix("The ZIP can’t be read. It is damaged, has a password,"), "a file that is no ZIP is refused in plain words: \(noZIP)")

        func titled(_ author: String) throws -> String {
            let pack = try imported(sourcesOf(described(good.merging(["Name": "Root", "Author": author]) { _, new in new }))[0])
            defer { try? lib.remove(pack) }
            return pack.title
        }
        let rootTitles = [try titled(""), try titled("Ann"), Pack(id: "Craft-Icons-Ann/Root", name: "Root", author: "Ann", icons: [:]).title]
        try check(
            rootTitles == ["Root (personal)", "Root / Ann (personal)", "Ann"],
            "a personal pack named Root shows its name, while a published pack at the top of its author's folder goes by the author: \(rootTitles)")

        // PhotoCraft's art for all of its files, with .pcraft cleared in the editor.
        let full = try imported(sourcesOf(["FileTypes/PhotoCraft-files.png": teal, "FileTypes/psd.png": orange])[0])
        func export(_ pack: Pack, _ name: String) throws -> (zip: URL, about: [String: Any]) {
            let zip = root.appendingPathComponent(name + ".zip")
            try lib.export(pack, to: zip)
            let text = try output("/usr/bin/unzip", ["-p", zip.path, meta])
            return (zip, try JSONSerialization.jsonObject(with: Data(text.utf8)) as? [String: Any] ?? [:])
        }
        let untouched = try export(full, "Full")
        var edit = published.storedFiles(full)
        edit[".pcraft"] = nil
        let clearedID = try lib.store(name: full.name, author: full.author, files: edit, editing: full)
        guard let cleared = lib.visible([]).first(where: { $0.id == clearedID }) else { throw Problem("the edited pack is missing") }
        let sent = try export(cleared, "Cleared")
        try lib.remove(cleared)
        let back = try imported(sent.zip)
        try check(
            untouched.about["ClearedFileTypes"] == nil && sent.about["ClearedFileTypes"] as? [String] == [".pcraft"] && sent.about["Version"] as? Int == 1
                && back.documents[".pcraft"] == nil && contents(back.documents[".psd"]) == orange && contents(back.documents[".png"]) == teal
                && contents(back.unlisted["PhotoCraft"]) == teal,
            "a ZIP names the file types its maker cleared, only when there are any, and an import leaves them without artwork: \(sent.about)")
        let again = try export(back, "Again")
        try lib.remove(back)
        // Descriptions with a key that says nothing, and one from a version that writes none.
        func filled(_ value: Any?) throws -> Bool {
            var about = good
            about["ClearedFileTypes"] = value
            var files = try described(about)
            files["PhotoCraft.png"] = nil
            files["FileTypes/PhotoCraft-files.png"] = teal
            let pack = try imported(sourcesOf(files)[1])
            defer { try? lib.remove(pack) }
            return pack.documents.count == 3 && contents(pack.documents[".pcraft"]) == teal
        }
        let ignored = try [nil, ".pcraft", [".pcraft", 5] as [Any], ["pcraft": true], NSNull(), [".nothing", "pcraft", ".PCRAFT", ""], [] as [String]].map(filled)
        try check(
            again.about["ClearedFileTypes"] as? [String] == [".pcraft"] && ignored.allSatisfy { $0 },
            "a list of cleared file types of another shape is ignored, as are entries that are no listed file types, and a ZIP without one fills every type as before: \(ignored)")
    }
    /// Apps and file types by the names people know them by, in the pack previews, the editor and the status line.
    @MainActor static func nameChecks(resources: URL, root: URL) async throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        let install = try emptyFixture(resources, root, "names")
        for (dir, name) in [("Shared", "ArtCraft Launcher"), ("Applications", "Craft Anything")] {
            _ = try fixtureApp(
                root.appendingPathComponent("names/" + dir), name, id: "local.bettericon.names." + name.filter { $0 != " " }.lowercased(), icon: icon)
        }
        let teal = try Data(contentsOf: paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1)))
        let lib = try PackLibrary(install.state.appendingPathComponent("Packs"))
        lib.formats = try PublishedPacks(resources: resources, state: install.state).formats
        let pack = try lib.importPack(folder(root.appendingPathComponent("Names"), [
            "ArtCraft Launcher.png": teal, "CraftAnything.png": teal, "AniCraft.png": teal, "DeckCraft.png": teal,
            "FileTypes/ArtCraftLauncher-files.png": teal, "FileTypes/pcraft.png": teal,
        ]))
        _ = try updatePreferences(install.state) {
            $0.selected = pack
            $0.fileSelected = pack
        }
        ModalStub.install()
        defer { ModalStub.remove() }
        let host = try startHost(install)
        defer { retire([host]) }
        _ = await settled(host)
        func names(_ grid: String) async -> [String] {
            await js(host, "[...el('\(grid)').children].map(t => t.querySelector('span').textContent)") as? [String] ?? []
        }
        let drawn = await names("preview"), labels = await js(host, "[...el('preview').children].map(t => t.getAttribute('aria-label')).join()") as? String
        let files = await names("filePreview"), hint = await js(host, "el('filePreview').children[0].title") as? String
        _ = await js(host, "send('select', {id: 'ArtCraft/Default', group: 'apps'}); true")
        _ = await jsUntil(host, "model.pack.default && !working")
        let installed = await names("preview")
        try check(
            drawn == ["ArtCraft Launcher", "AniCraft", "Craft Anything", "DeckCraft"] && labels == drawn.joined(separator: ",")
                && files == ["ArtCraft Launcher", ".pcraft"] && hint == "ArtCraft Launcher files\nOther file types ArtCraft Launcher opens"
                && installed == ["ArtCraft Launcher", "Craft Anything"],
            "the pack previews name ArtCraft Launcher and Craft Anything as people know them, ArtCraft Launcher first: \(drawn) \(files) \(installed)")
        _ = await js(host, "send('select', {id: '\(pack)', group: 'apps'}); true")
        _ = await jsUntil(host, "model.pack.id === '\(pack)' && !working")
        _ = await js(host, "send('editor', {mode: 'edit', group: 'apps'}); true")
        _ = await jsUntil(host, "el('editor').open")
        let rows = await js(host, "[...el('assignments').children].map(r => r.firstChild.textContent)") as? [String] ?? []
        _ = await js(host, "el('editor').close(); true")
        _ = await jsUntil(host, "!el('editor').open", 10)
        ModalStub.urls = [root.appendingPathComponent("teal.png")]
        ModalStub.response = .OK
        _ = await js(host, "send('chooseIcon', {craft: 'CraftAnything'}); true")
        let told = await statusUntil(host, "Craft Anything artwork saved. Apply icons to change the installed app.", 20)
        let line = await statusText(host)
        ModalStub.response = .cancel
        try check(
            rows.contains("ArtCraft Launcher") && rows.contains("Craft Anything") && rows.contains(".pcraft (PhotoCraft)")
                && !rows.contains("ArtCraftLauncher") && !rows.contains("CraftAnything") && told,
            "the pack editor and the status line name the apps the same way: \(rows.prefix(4)) \(line)")
    }

    // The checks from here on answer the app's own alerts, in a process of their own (runAlertApp).

    /// Start the app on a fixture, hidden as at login. `quit` is called in the place of quitting.
    @MainActor static func startHidden(_ install: Installation, login: LoginItem? = nil, quit: @escaping () -> Void = {}) throws -> Application {
        let host = try Application(
            install, hidden: true, presentWindow: { window in
                window.alphaValue = 0
                window.ignoresMouseEvents = true
                window.orderBack(nil)
            }, loginItem: .some(login), currentEvent: { launchEvent(as: OSType(keyAELaunchedAsLogInItem)) })
        host.quit = quit
        host.applicationDidFinishLaunching(Notification(name: NSApplication.didFinishLaunchingNotification))
        return host
    }
    /// A start with damaged files of BetterIcon's own: what is asked, what each answer does, and that the icons applied
    /// before stay as they are and can still be restored.
    @MainActor static func damagedStartChecks(resources: URL, root: URL) async throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let teal = try paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1))
        let tealPNG = try Data(contentsOf: teal)
        struct Fixture {
            let install: Installation, film: URL, photo: URL, kept: URL, pack: String
            /// The artwork the last Apply recorded. The pack was edited since, so it is an earlier revision's.
            let recorded: [String]
            var preferences: URL { install.state.appendingPathComponent("preferences.json") }
            var list: URL { install.state.appendingPathComponent("Packs/library.json") }
        }
        /// An installation in use: a pack of the user's, applied to an app in each location and kept on a folder's files.
        func setup(_ name: String) throws -> Fixture {
            let install = try emptyFixture(resources, root, name), folderURL = root.appendingPathComponent(name)
            let film = try fixtureApp(folderURL.appendingPathComponent("Shared"), "FilmCraft", id: "local.bettericon.damaged.\(name)-film", icon: icon)
            let photo = try fixtureApp(folderURL.appendingPathComponent("Applications"), "PhotoCraft", id: "local.bettericon.damaged.\(name)-photo", icon: icon)
            let lib = try PackLibrary(install.state.appendingPathComponent("Packs"))
            lib.formats = try PublishedPacks(resources: resources, state: install.state).formats
            let all = Dictionary(uniqueKeysWithValues: Craft.names.map { ($0, teal) } + [(".pcraft", teal)])
            let id = try lib.store(name: "Own", author: "Ann", files: all)
            _ = try lib.store(name: "Other", author: "", files: ["FilmCraft": teal])
            guard let pack = lib.visible([]).first(where: { $0.id == id }) else { throw Problem("the fixture pack is missing") }
            let kept = try folder(folderURL.appendingPathComponent("Kept"), ["a.pcraft": Data("a".utf8)])
            _ = FolderIcons(formats: lib.formats).apply(kept, art: [".pcraft": teal])
            let store = AppIcons(install.state.appendingPathComponent("App Icons")), found = install.catalog.discover()
            let plan = store.review(apps: found, pack: pack, scope: nil, restore: false)
            let result = try store.perform(plan, apps: found, pack: pack)
            guard result.changed.count == 2 else { throw Problem("the fixture apps did not take the pack") }
            _ = try updatePreferences(install.state) {
                $0.noteApplied(plan, result, pack: pack)
                $0.selected = id
                $0.fileSelected = id
                $0.fileFolders = [kept.path: id]
                $0.size = 96
            }
            _ = try lib.store(name: "Own", author: "Ann", files: all, editing: pack)
            return Fixture(
                install: install, film: film, photo: photo, kept: kept, pack: id,
                recorded: (storedPrefs(install)?.appliedArt ?? [:]).values.sorted())
        }
        func cut(_ file: URL) throws -> Data {
            guard let whole = contents(file) else { throw Problem("the fixture has no " + file.lastPathComponent) }
            let bytes = damages(whole)[0].bytes
            try bytes.write(to: file)
            return bytes
        }
        // The buttons the user presses where an alert has them. Any other alert is closed with its last one.
        var answers = ["Quit"], quits = 0, freeToQuit = true
        let driver = AlertDriver { alert in
            // The question at the start does not hold up a logout.
            if alert.buttons.contains("Quit") {
                freeToQuit = freeToQuit && NSApp.modalWindow?.preventsApplicationTerminationWhenModal == false
            }
            return answers.first { alert.buttons.contains($0) } ?? alert.buttons.last
        }
        defer { driver.stop() }

        let one = try setup("preferences")
        let damaged = try cut(one.preferences)
        let before = files(below: root.appendingPathComponent("preferences"))
        let refused = try startHidden(one.install, quit: { quits += 1 })
        let asked = driver.seen.first
        try check(
            driver.seen.count == 1 && asked?.text.contains("BetterIcon can’t read its settings") == true
                && asked?.text.contains("The file preferences.json in BetterIcon’s folder") == true && asked?.buttons == ["Start with new settings", "Quit"]
                && quits == 1 && refused.window == nil && refused.applicationShouldTerminate(NSApp) == .terminateNow && freeToQuit
                && files(below: root.appendingPathComponent("preferences")) == before,
            "started hidden with damaged preferences BetterIcon asks, names the file, and Quit leaves every file as it is: \(asked?.text ?? "nothing asked")")

        // The new file cannot be saved: the folder takes no changes.
        answers = ["Start with new settings"]
        chmod(one.install.state.path, 0o500)
        let stuck = try startHidden(one.install, quit: { quits += 1 })
        chmod(one.install.state.path, 0o755)
        try check(
            driver.seen.count == 3 && driver.seen.last?.text.contains("BetterIcon can’t start") == true
                && driver.seen.last?.text.contains("The new files couldn’t be saved.") == true && driver.seen.last?.buttons == ["Quit"]
                && quits == 2 && stuck.window == nil && files(below: root.appendingPathComponent("preferences")) == before,
            "when the new settings cannot be saved BetterIcon says so and quits, with every file as it was: \(driver.seen.last?.text ?? "nothing said")")

        let icons = [one.film, one.photo].map { try? forkBytes($0) }, store = one.install.state.appendingPathComponent("App Icons")
        let records = files(below: store)
        let host = try startHidden(one.install, quit: { quits += 1 })
        let started = await settled(host)
        try await Task.sleep(nanoseconds: 2_500_000_000)
        let line = await statusText(host)
        let fresh = storedPrefs(one.install)
        func tile(_ app: URL) async -> String {
            let image = try? await host.web.callAsyncJavaScript(
                "return (model.apps.find(a => a.id === id) || {}).image || ''", arguments: ["id": app.standardizedFileURL.path], contentWorld: .page)
            return image as? String ?? ""
        }
        let keptArt = artLink(store.appendingPathComponent("artwork/\(digest(tealPNG)).png"))
        let filmTile = await tile(one.film)
        try check(
            started && driver.seen.count == 4 && quits == 2 && line.contains("BetterIcon started with new settings. The damaged file is kept as preferences.damaged.json.")
                && contents(one.install.state.appendingPathComponent("preferences.damaged.json")) == damaged
                && fresh?.size == 48 && fresh?.appliedPack == Pack.defaults.id && fresh?.fileFolders == nil,
            "Start with new settings starts BetterIcon with new ones, and keeps the damaged file under the name the status line gives: \(line)")
        try check(
            [one.film, one.photo].map { try? forkBytes($0) } == icons && files(below: store) == records && filmTile == keptArt
                && marked(one.kept.appendingPathComponent("a.pcraft")),
            "with new settings the icons on apps and files, their records and their backups stay, and the Launcher draws the icons the apps carry")
        // The clean-up: the damaged file may name artwork that was there when it was written. Only an edit since goes.
        guard let other = host.library.visible([]).first(where: { $0.name == "Other" }) else { throw Problem("the fixture pack is missing") }
        for _ in 0..<2 { _ = try host.library.store(name: "Other", author: "", files: ["FilmCraft": teal], editing: other) }
        host.removeLeftoverDownloads()
        let cleaned = await waitUntil(10) { revisions(one.install.state.appendingPathComponent("Packs"), other.id).count == 2 }
        try check(
            cleaned && one.recorded.count == Craft.names.count && one.recorded.allSatisfy { fm.isReadableFile(atPath: $0) },
            "with new settings the artwork recorded at the last Apply stays through the clean-up, while the damaged settings that name it are kept")
        // What BetterIcon would have done by itself with the pack applied: an updated app, a new one, and a new file.
        try launcherUpdate(one.film, with: release(root, "FilmCraft", id: "local.bettericon.damaged.preferences-film", icon: icon, version: "2"))
        let sound = root.appendingPathComponent("preferences/Shared/SoundCraft.app")
        try launcherInstall(sound, with: release(root, "SoundCraft", id: "local.bettericon.damaged.preferences-sound", icon: icon, version: "1"))
        let later = one.kept.appendingPathComponent("b.pcraft")
        try Data("b".utf8).write(to: later)
        try await Task.sleep(nanoseconds: 4_000_000_000)
        try check(
            clean(one.film) && clean(sound) && !marked(later) && !clean(one.photo),
            "with new settings BetterIcon gives no app and no file an icon by itself")
        answers = ["Everywhere (3)", "Restore 1 icon"]
        await refreshApps(host)
        _ = await js(host, "send('review', {restore: true}); true")
        let restored = await statusUntil(host, "1 icon restored.", 30)
        try check(
            restored && clean(one.photo) && record(store, one.photo.standardizedFileURL.path) == nil,
            "with new settings Restore still brings back the original icons: \(driver.seen.suffix(2).map(\.buttons))")
        retire([refused, stuck, host])
        let asks = driver.seen.count
        let next = try startHidden(one.install)
        let nextReady = await settled(next)
        try check(nextReady && driver.seen.count == asks, "the next start has nothing to ask")
        retire([next])

        // The list of personal packs alone, then both files.
        let two = try setup("list")
        let cutList = try cut(two.list)
        let choices = contents(two.preferences)
        answers = ["Start with a new list"]
        let listed = try startHidden(two.install)
        _ = await settled(listed)
        let listAlert = driver.seen.last, listLine = await statusText(listed)
        let shown = await js(listed, "model.pack.id === '\(two.pack)' && model.pack.title === 'Own / Ann (personal)' && model.preview.length === \(Craft.names.count) && model.filePack.id === '\(two.pack)'") as? Bool
        try check(
            driver.seen.count == asks + 1 && listAlert?.text.contains("BetterIcon can’t read the list of your personal packs") == true
                && listAlert?.text.contains("library.json") == true && listAlert?.text.contains("the artwork of 2 personal packs and puts them in the list. Packs you took off the list earlier can be in it again.") == true
                && listAlert?.buttons == ["Start with a new list", "Quit"] && shown == true
                && listLine.contains("The damaged file is kept as library.damaged.json.")
                && contents(two.install.state.appendingPathComponent("Packs/library.damaged.json")) == cutList
                && storedPrefs(two.install)?.appliedPack == two.pack && choices != nil,
            "with a damaged list of packs BetterIcon asks, then lists the packs from their folders again, and the chosen packs stay chosen: \(listLine)")
        retire([listed])
        // Without packs of the user's nothing can be found. Only the built-in ones that were taken off the list are back.
        let bare = try emptyFixture(resources, root, "no packs"), bareList = bare.state.appendingPathComponent("Packs/library.json")
        try folder(bareList.deletingLastPathComponent(), ["library.json": Data(#"{"hidden":["Craft-Icons-Checks/Hidden"],"personal":[]"#.utf8)])
        let bareHost = try startHidden(bare)
        _ = await settled(bareHost)
        let bareText = driver.seen.last?.text ?? "nothing asked"
        try check(
            driver.seen.count == asks + 2 && bareText.contains("so the list starts without any. Built-in packs you took off the list are listed again.")
                && !bareText.contains("can be in it again"),
            "without personal packs the question says what comes back, the built-in packs: \(bareText)")
        retire([bareHost])
        let three = try setup("both")
        _ = try cut(three.list)
        try Data().write(to: three.preferences)
        answers = ["Start with new settings"]
        let both = try startHidden(three.install)
        let bothReady = await settled(both), bothLine = await statusText(both)
        try check(
            bothReady && driver.seen.count == asks + 3 && driver.seen.last?.text.contains("The files preferences.json and library.json") == true
                && bothLine.contains("The damaged files are kept as preferences.damaged.json and library.damaged.json.")
                && both.prefs.appliedPack == Pack.defaults.id,
            "two damaged files are one question: \(driver.seen.last?.text ?? "nothing asked")")
        retire([both])
        // Nothing is lost with these, so nobody is asked.
        try fm.removeItem(at: two.list)
        let loginItem = FakeLoginItem()
        try Choices.update(two.install.state) { $0.openAtLogin = true }
        try Data("{\"open".utf8).write(to: Choices.url(two.install.state))
        let quiet = try startHidden(two.install, login: loginItem)
        let quietReady = await settled(quiet), quietLine = await statusText(quiet)
        let still = await js(quiet, "model.packs.filter(p => p.personal).length === 2 && model.pack.id === '\(two.pack)'") as? Bool
        try check(
            quietReady && driver.seen.count == asks + 3 && quietLine.contains("The list of your personal packs was missing. BetterIcon made a new one from their artwork. Packs you took off the list earlier can be in it again.")
                && quietLine.contains("The damaged file is kept as choices.damaged.json.") && still == true && loginItem.registrations == 0
                && loginChoice(two.install) == false,
            "a missing list of packs and a damaged choices.json are made again without a question, the status line tells, and BetterIcon does not add itself to the login items: \(quietLine)")
        retire([quiet])
    }

    /// The artwork of personal packs that were edited or removed: what goes, what stays, and when.
    @MainActor static func unusedArtChecks(resources: URL, root: URL) async throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let teal = try paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1))
        let orange = try paint(root.appendingPathComponent("orange.png"), NSColor(srgbRed: 0.95, green: 0.45, blue: 0.1, alpha: 1))
        let driver = AlertDriver { alert in alert.buttons.first { $0 != "Cancel" } }
        defer { driver.stop() }
        func save(_ host: Application, clearing item: String, _ name: String) async -> Bool {
            _ = await settled(host)
            _ = await js(host, "send('editor', {mode: 'edit', group: 'apps'}); true")
            let opened = await jsUntil(host, "el('editor').open")
            _ = await js(host, "el('status').textContent = ''; send('clearAssignment', {craft: '\(item)'}); send('savePack', {name: '\(name)', author: ''}); true")
            let saved = await statusUntil(host, "Icon pack saved.")
            return opened && saved
        }
        func remove(_ host: Application) async -> Bool {
            _ = await settled(host)
            _ = await js(host, "send('remove', {group: 'apps'}); true")
            return await statusUntil(host, "Pack removed.")
        }

        // Never applied: an edit, then a removal. Another pack with the same artwork keeps its own.
        let unused = try emptyFixture(resources, root, "unused")
        let packs = unused.state.appendingPathComponent("Packs")
        let lib = try PackLibrary(packs)
        let one = try lib.store(name: "One", author: "", files: ["PhotoCraft": teal, "GridCraft": teal])
        let two = try lib.store(name: "Two", author: "", files: ["PhotoCraft": teal])
        // What versions up to 1.36.2 left: an earlier revision of a pack of the list, and the folder of one that is not in it,
        // with nothing that says whether it was removed or lost. And what is not BetterIcon's.
        guard let saved = lib.visible([]).first(where: { $0.id == one }) else { throw Problem("the fixture pack is missing") }
        _ = try lib.store(name: "One", author: "", files: ["PhotoCraft": teal, "GridCraft": teal], editing: saved)
        for path in files(below: packs).keys where path.hasSuffix("/bettericon-pack.json") { try fm.removeItem(at: packs.appendingPathComponent(path)) }
        let left = UUID().uuidString + "/" + UUID().uuidString, others = UUID().uuidString
        try folder(packs, [
            left + "/PhotoCraft.png": contents(teal)!, left + "/project-pcraft.png": contents(teal)!, left + "/PhotoCraft-files.svg": Data("<svg/>".utf8),
            others + "/" + UUID().uuidString + "/notes.txt": Data("mine".utf8), others + "/" + UUID().uuidString.lowercased() + "/PhotoCraft.png": contents(teal)!,
            "Mine/PhotoCraft.png": contents(teal)!,
        ])
        let linked = packs.appendingPathComponent(UUID().uuidString), outside = try folder(root.appendingPathComponent("outside/" + UUID().uuidString), ["PhotoCraft.png": contents(teal)!])
        try fm.createSymbolicLink(at: linked, withDestinationURL: outside.deletingLastPathComponent())
        let foreign = files(below: packs).filter { $0.key.hasPrefix(others) || $0.key.hasPrefix("Mine") || $0.key.hasPrefix(linked.lastPathComponent) }
        _ = try updatePreferences(unused.state) { $0.selected = one }
        let host = try startHost(unused)
        let first = revisions(packs, one), unnamed = files(below: packs.appendingPathComponent(left))
        let edited = await save(host, clearing: "GridCraft", "One")
        let replaced = await waitUntil(10) { revisions(packs, one).count == 1 && !first.contains(revisions(packs, one)[0]) }
        try check(
            first.count == 2 && edited && replaced && unnamed.count == 3 && files(below: packs.appendingPathComponent(left)) == unnamed,
            "after an edit of a pack that was never applied every revision before it is gone, also one an earlier version left, and the folder of a pack the list does not name stays")
        let secondArt = files(below: packs.appendingPathComponent(String(two.dropFirst("User/".count))))
        let removed = await remove(host)
        let gone = await waitUntil(10) { !fm.fileExists(atPath: packs.appendingPathComponent(String(one.dropFirst("User/".count))).path) }
        try check(
            removed && gone && secondArt.count == 2 && files(below: packs.appendingPathComponent(String(two.dropFirst("User/".count)))) == secondArt
                && !foreign.isEmpty && files(below: packs).filter { foreign[$0.key] != nil } == foreign && contents(outside.appendingPathComponent("PhotoCraft.png")) == contents(teal),
            "a removed pack that was never applied leaves nothing behind, another pack with the same artwork keeps it, and files that are not BetterIcon's stay")
        retire([host])

        // Applied: the recorded artwork stays for the Launcher and for new apps until something else is applied.
        let applied = try emptyFixture(resources, root, "applied"), appliedPacks = applied.state.appendingPathComponent("Packs")
        let film = try fixtureApp(root.appendingPathComponent("applied/Shared"), "FilmCraft", id: "local.bettericon.unused.film", icon: icon)
        let library = try PackLibrary(appliedPacks)
        library.formats = try PublishedPacks(resources: resources, state: applied.state).formats
        let worn = try library.store(name: "Worn", author: "", files: ["FilmCraft": teal, "SoundCraft": teal, "GridCraft": orange, ".pcraft": teal])
        _ = try updatePreferences(applied.state) { $0.selected = worn }
        let wearer = try startHost(applied)
        _ = await settled(wearer)
        _ = await js(wearer, "send('review', {restore: false}); true")
        let put = await statusUntil(wearer, "1 icon applied.")
        let recorded = storedPrefs(applied)?.appliedArt ?? [:]
        // The editor is open on the pack while the clean-up after a start runs.
        _ = await js(wearer, "send('editor', {mode: 'edit', group: 'apps'}); true")
        _ = await jsUntil(wearer, "el('editor').open")
        let whole = files(below: appliedPacks)
        wearer.removeLeftoverDownloads()
        try await Task.sleep(nanoseconds: 1_000_000_000)
        let untouched = files(below: appliedPacks) == whole
        _ = await js(wearer, "el('editor').close(); true")
        _ = await jsUntil(wearer, "!el('editor').open", 10)
        let changed = await save(wearer, clearing: "GridCraft", "Worn")
        let worked = await waitUntil(10) { revisions(appliedPacks, worn).count == 2 && files(below: appliedPacks).keys.filter { $0.hasSuffix("project-pcraft.png") }.count == 1 }
        let dropped = await remove(wearer)
        let trimmed = await waitUntil(10) { files(below: appliedPacks).keys.filter { $0.hasSuffix(".png") }.count == recorded.count }
        let there = recorded.count == 3 && recorded.values.allSatisfy { fm.isReadableFile(atPath: $0) }
        try check(
            put && untouched && changed && worked && dropped && trimmed && there && revisions(appliedPacks, worn).count == 1,
            "an applied pack's recorded artwork stays after the pack is edited and after it is removed, and the rest of it goes; the pack open in the editor keeps everything: \(files(below: appliedPacks).keys.sorted())")
        try launcherUpdate(film, with: release(root, "FilmCraft", id: "local.bettericon.unused.film", icon: icon, version: "2"))
        let sound = root.appendingPathComponent("applied/Shared/SoundCraft.app")
        try launcherInstall(sound, with: release(root, "SoundCraft", id: "local.bettericon.unused.sound", icon: icon, version: "1"))
        let back = await waitUntil(30) { !clean(film) && !clean(sound) }
        _ = await settled(wearer)
        await refreshApps(wearer)
        _ = await js(wearer, "send('review', {restore: true}); true")
        let off = await statusUntil(wearer, "2 icons restored.")
        try check(
            back && off && clean(film) && clean(sound),
            "after the applied pack is removed an updated app gets its icon back, a new app gets the pack, and Restore brings back the original icons")
        retire([wearer])
        let restarted = try startHost(applied)
        _ = await settled(restarted)
        restarted.removeLeftoverDownloads()
        let emptied = await waitUntil(10) { !fm.fileExists(atPath: appliedPacks.appendingPathComponent(String(worn.dropFirst("User/".count))).path) }
        try check(emptied, "once nothing is applied from a removed pack any more, the clean-up after the next start deletes its last artwork and its folder")
        retire([restarted])

        // As 1.36.2 left it once its list was damaged: the person moved the file away, as that version did not start with it, and
        // has saved and edited a pack since. The list reads, and nothing says that three packs are missing in it.
        let upgraded = try emptyFixture(resources, root, "upgraded"), oldPacks = upgraded.state.appendingPathComponent("Packs")
        let later = try asEarlier(oldPacks) { () -> String in
            let old = try PackLibrary(oldPacks)
            for name in ["First", "Second", "Third"] { _ = try old.store(name: name, author: "", files: ["PhotoCraft": teal, "FilmCraft": orange]) }
            try fm.removeItem(at: oldPacks.appendingPathComponent("library.json"))
            let fresh = try PackLibrary(oldPacks), id = try fresh.store(name: "Later", author: "", files: ["PhotoCraft": teal])
            guard let pack = fresh.visible([]).first(where: { $0.id == id }) else { throw Problem("the fixture pack is missing") }
            return try fresh.store(name: "Later", author: "", files: ["PhotoCraft": orange], editing: pack)
        }
        _ = try updatePreferences(upgraded.state) { $0.selected = later }
        let images = files(below: oldPacks).filter { $0.key.hasSuffix(".png") }
        let newer = try startHost(upgraded)
        _ = await settled(newer)
        newer.removeLeftoverDownloads()
        let tidied = await waitUntil(10) { revisions(oldPacks, later).count == 1 }
        let rest = files(below: oldPacks).filter { $0.key.hasSuffix(".png") }
        let laterFolder = String(later.dropFirst("User/".count))
        try check(
            images.count == 8 && tidied && rest.count == 7 && images.filter { !$0.key.hasPrefix(laterFolder) } == rest.filter { !$0.key.hasPrefix(laterFolder) },
            "the first clean-up after an upgrade deletes no artwork of packs whose list was lost under the earlier version: \(rest.count) of \(images.count) images")
        retire([newer])
        try fm.removeItem(at: oldPacks.appendingPathComponent("library.json"))
        let found = try PackLibrary(oldPacks, recovering: true)
        try check(
            found.visible([]).filter(\.personal).map(\.name).sorted() == ["Later", "Recovered icon pack", "Recovered icon pack (2)", "Recovered icon pack (3)"],
            "and a list made anew has them all again: \(found.visible([]).filter(\.personal).map(\.name).sorted())")

        // A folder kept up to date with the pack.
        let kept = try emptyFixture(resources, root, "kept"), keptPacks = kept.state.appendingPathComponent("Packs")
        let keptLib = try PackLibrary(keptPacks)
        keptLib.formats = library.formats
        let drawing = try keptLib.store(name: "Drawing", author: "", files: ["PhotoCraft": teal, ".pcraft": teal, ".psd": orange])
        let dir = try folder(root.appendingPathComponent("kept/Kept"), ["a.pcraft": Data("a".utf8), "b.psd": Data("b".utf8)])
        let a = dir.appendingPathComponent("a.pcraft"), b = dir.appendingPathComponent("b.psd")
        _ = try updatePreferences(kept.state) {
            $0.selected = drawing
            $0.fileSelected = drawing
            $0.fileFolders = [dir.path: drawing]
        }
        let keeper = try startHost(kept)
        let stamped = await waitUntil(30) { marked(a) && marked(b) }
        let draw = revisions(keptPacks, drawing)
        let redrawn = await save(keeper, clearing: "PhotoCraft", "Drawing")
        let swapped = await waitUntil(10) { revisions(keptPacks, drawing).count == 1 && revisions(keptPacks, drawing) != draw }
        let c = dir.appendingPathComponent("c.pcraft")
        try Data("c".utf8).write(to: c)
        let follows = await waitUntil(30) { marked(c) }
        // The icons of files carry their artwork with them. The pack is in the file type list alone now.
        _ = await js(keeper, "send('remove', {group: 'files'}); true")
        _ = await statusUntil(keeper, "Pack removed.")
        let nothing = await waitUntil(10) { revisions(keptPacks, drawing).isEmpty }
        let stay = [a, b, c].allSatisfy { marked($0) && (try? customFlag($0)) == true }
        let undone = FolderIcons(formats: library.formats).restore(dir)
        try check(
            stamped && redrawn && swapped && follows && nothing && stay && undone.restored == 3 && undone.errors.isEmpty,
            "a folder kept up to date follows an edited pack, and after the pack is removed its files keep their icons, which Restore takes off, while the pack's artwork is gone")
        retire([keeper])

        // While something that may name artwork cannot be read, nothing is deleted.
        for damage in ["preferences.json", "App Icons/records/" + String(repeating: "a", count: 64) + ".json", "Project File Icons/records/" + String(repeating: "b", count: 64) + ".json"] {
            let install = try emptyFixture(resources, root, "unread-" + damage.prefix(3)), packs = install.state.appendingPathComponent("Packs")
            let lib = try PackLibrary(packs)
            let id = try lib.store(name: "Some", author: "", files: ["PhotoCraft": teal])
            _ = try updatePreferences(install.state) { $0.selected = id }
            let host = try startHost(install)
            _ = await settled(host)
            let file = install.state.appendingPathComponent(damage), good = contents(file)
            try fm.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
            try Data("{\"identity".utf8).write(to: file)
            _ = await js(host, "send('remove', {group: 'apps'}); true")
            _ = await waitUntil(10) { host.prefs.selected != id }
            try await Task.sleep(nanoseconds: 1_500_000_000)
            let stays = files(below: packs).keys.contains { $0.hasSuffix("/PhotoCraft.png") }
            if let good { try good.write(to: file) } else { try fm.removeItem(at: file) }
            host.removeLeftoverDownloads()
            let goes = await waitUntil(10) { !files(below: packs).keys.contains { $0.hasSuffix("/PhotoCraft.png") } }
            try check(stays && goes, "while \(damage.components(separatedBy: "/").dropLast().last ?? damage) holds a file that cannot be read, a removed pack's artwork stays, and goes once it can")
            retire([host])
        }
    }

    /// Apply and Restore with apps in one location and in both: what is asked, and that the changes stay in the location the
    /// review names.
    @MainActor static func locationChecks(resources: URL, root: URL) async throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let teal = try paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1))
        // The button the user presses is the first one that starts with one of these. Other alerts are closed.
        var picks = [String]()
        let driver = AlertDriver { alert in
            picks.lazy.compactMap { pick in alert.buttons.first { $0.hasPrefix(pick) } }.first ?? alert.buttons.last
        }
        defer { driver.stop() }
        /// The app on a fixture with these apps, `included` in another apps folder the user included, and a pack that draws them all.
        func start(
            _ name: String, shared: [String], personal: [String], included: [String] = []
        ) async throws -> (host: Application, apps: [String: URL]) {
            let install = try emptyFixture(resources, root, name)
            var apps = [String: URL]()
            for (dir, names) in [("Shared", shared), ("Applications", personal), ("Work/Apps", included)] {
                for app in names {
                    apps[app] = try fixtureApp(
                        root.appendingPathComponent("\(name)/\(dir)"), app, id: "local.bettericon.places.\(name)-\(app)".lowercased(), icon: icon)
                }
            }
            let pack = try PackLibrary(install.state.appendingPathComponent("Packs")).store(
                name: "Own", author: "", files: Dictionary(uniqueKeysWithValues: Craft.names.map { ($0, teal) }))
            _ = try updatePreferences(install.state) {
                $0.selected = pack
                if !included.isEmpty { $0.folders = [root.appendingPathComponent("\(name)/Work/Apps")] }
            }
            let host = try startHost(install)
            _ = await settled(host)
            return (host, apps)
        }
        /// Run one Apply or Restore, and return the alerts it showed and the apps that carry a custom icon afterwards.
        func go(
            _ run: (host: Application, apps: [String: URL]), _ arguments: String, _ answers: [String], until status: String? = nil
        ) async -> (alerts: [AlertDriver.Alert], themed: [String]) {
            picks = answers
            let before = driver.seen.count
            _ = await js(run.host, "el('status').textContent = ''; send('review', {\(arguments)}); true")
            if let status {
                _ = await statusUntil(run.host, status)
            } else {
                _ = await waitUntil(20) { driver.seen.count > before && NSApp.modalWindow == nil }
            }
            _ = await settled(run.host)
            return (Array(driver.seen.dropFirst(before)), run.apps.filter { !clean($0.value) }.map(\.key).sorted())
        }
        let sharedOnly = "This covers the apps for all users, in /Applications."
        let personalOnly = "This covers the apps for the current user, in your personal Applications folder."

        let mine = try await start("personal", shared: [], personal: ["FilmCraft", "PhotoCraft"])
        let mineOn = await go(mine, "restore: false", ["Apply"], until: "2 icons applied.")
        let mineOff = await go(mine, "restore: true", ["Restore"], until: "2 icons restored.")
        try check(
            mineOn.alerts.count == 1 && mineOn.alerts[0].text.contains("Review Own (personal)") && mineOn.alerts[0].text.contains(personalOnly)
                && Set(mineOn.alerts[0].buttons) == ["Apply 2 icons", "Cancel"] && mineOn.themed == ["FilmCraft", "PhotoCraft"]
                && mineOff.alerts.count == 1 && mineOff.alerts[0].text.contains("Review original icons") && mineOff.alerts[0].text.contains(personalOnly)
                && mineOff.themed.isEmpty,
            "with personal apps alone, Apply and Restore ask for no location: the review comes at once and names it: \(mineOn.alerts.map(\.buttons)) \(mineOff.alerts.map(\.buttons))")
        retire([mine.host])

        let everyone = try await start("shared", shared: ["FilmCraft", "PhotoCraft"], personal: [])
        let everyoneOn = await go(everyone, "restore: false", ["Apply"], until: "2 icons applied.")
        let everyoneOff = await go(everyone, "restore: true", ["Restore"], until: "2 icons restored.")
        try check(
            everyoneOn.alerts.count == 1 && everyoneOn.alerts[0].text.contains(sharedOnly) && everyoneOn.themed == ["FilmCraft", "PhotoCraft"]
                && everyoneOff.alerts.count == 1 && everyoneOff.alerts[0].text.contains(sharedOnly) && everyoneOff.themed.isEmpty,
            "with apps for all users alone it is the same, and the review names that location: \(everyoneOn.alerts.map(\.buttons)) \(everyoneOff.alerts.map(\.buttons))")
        retire([everyone.host])

        let both = try await start("both", shared: ["FilmCraft", "GridCraft"], personal: ["PhotoCraft"])
        let cancelled = await go(both, "restore: false", [])
        try check(
            cancelled.alerts.count == 1 && cancelled.alerts[0].text.contains("Apply icons in which location?")
                && cancelled.alerts[0].text.contains("All users covers the apps in the main Applications folder and elsewhere outside your home folder. Current user covers the apps in your home folder, also on your Desktop.")
                && cancelled.alerts[0].buttons == ["Everywhere (3)", "All users (2)", "Current user (1)", "Cancel"] && cancelled.themed.isEmpty,
            "with apps in both locations BetterIcon asks, Everywhere first, and Cancel changes nothing: \(cancelled.alerts.map(\.buttons))")
        let forAll = await go(both, "restore: false", ["All users", "Apply"], until: "2 icons applied.")
        let forAllOff = await go(both, "restore: true", ["All users", "Restore"], until: "2 icons restored.")
        let forMe = await go(both, "restore: false", ["Current user", "Apply"], until: "1 icon applied.")
        try check(
            forAll.themed == ["FilmCraft", "GridCraft"] && forAll.alerts.count == 2 && forAll.alerts.last?.text.contains(sharedOnly) == true
                && forAll.alerts.last?.text.contains("PhotoCraft.app") == false && forAllOff.themed.isEmpty
                && forMe.themed == ["PhotoCraft"] && forMe.alerts.last?.text.contains(personalOnly) == true
                && forMe.alerts.last?.text.contains("FilmCraft.app") == false,
            "All users and Current user each change the apps of their own location, which the review names: \(forAll.themed) \(forMe.themed)")
        let everywhere = await go(both, "restore: false", ["Everywhere", "Apply"], until: "icons applied.")
        let one = await go(both, "restore: true, only: 'FilmCraft'", ["Restore"], until: "1 icon restored.")
        let rest = await go(both, "restore: true", ["Everywhere", "Restore"], until: "2 icons restored.")
        try check(
            everywhere.themed == ["FilmCraft", "GridCraft", "PhotoCraft"]
                && everywhere.alerts.last?.text.contains("This covers the apps for all users and the current user.") == true
                && one.alerts.count == 1 && one.alerts[0].text.contains("This covers FilmCraft for all users, in /Applications.") && one.themed == ["GridCraft", "PhotoCraft"] && rest.themed.isEmpty,
            "Everywhere changes the apps of both locations, and one app's own Restore asks for no location when it is in one: \(everywhere.themed) \(one.themed)")
        retire([both.host])

        // An app in a folder the user included: no folder is named that does not hold every app of the review.
        let apart = try await start("included", shared: [], personal: [], included: ["FilmCraft"])
        let apartOn = await go(apart, "restore: false", ["Apply"], until: "1 icon applied.")
        let split = try await start("split", shared: ["PhotoCraft"], personal: [], included: ["FilmCraft"])
        let splitOn = await go(split, "restore: false", [])
        let alone = await go(split, "restore: false, only: 'PhotoCraft'", [])
        try check(
            apartOn.alerts.count == 1 && apartOn.themed == ["FilmCraft"]
                && [apartOn, splitOn].allSatisfy { $0.alerts.last?.text.contains("This covers the apps for all users. macOS reads") == true }
                && splitOn.alerts.last?.text.contains("Work/Apps/FilmCraft.app") == true
                && alone.alerts.last?.text.contains("This covers PhotoCraft for all users, in /Applications.") == true,
            "the review of an app in an included folder names the location and no folder the app is not in: \(apartOn.alerts.map(\.text))")
        retire([apart.host, split.host])
        // The same with the folders BetterIcon looks in outside a fixture.
        let home = fm.homeDirectoryForCurrentUser.path
        func place(_ scope: Scope, _ paths: String...) -> String {
            Application.place(of: paths.map { URL(fileURLWithPath: $0) }, scope: scope, in: AppCatalog().locations)
        }
        let places = [
            place(.personal, home + "/Applications/A.app", home + "/Applications/More/B.app"), place(.personal, home + "/Desktop/A"),
            place(.personal, home + "/Applications/A.app", home + "/Desktop/B"), place(.personal, home + "/Tools/A.app"),
            place(.shared, "/Applications/A.app"), place(.shared, "/Applications/A.app", "/Volumes/Work/B.app"), place(.shared, "/Applications Old/A.app"),
        ]
        try check(
            places == [", in your personal Applications folder", ", on your Desktop", "", "", ", in /Applications", "", ""],
            "the review names a folder only when it holds every app of the review: \(places)")

        let none = try await start("none", shared: [], personal: [])
        let nothing = await go(none, "restore: false", [])
        try check(
            nothing.alerts.count == 1 && nothing.alerts[0].buttons == ["Done"] && nothing.alerts[0].text.contains("No matching ArtCraft apps found."),
            "without any app the review says so: \(nothing.alerts.map(\.text))")
        retire([none.host])
    }

    /// The app's resources with published packs of their own: the artwork these files are, by the packs' folders. Nothing is
    /// downloaded yet. BETTERICON_PACK_SOURCE names the folder the files come from.
    static func smallCatalog(_ resources: URL, _ root: URL, _ files: [String: Data]) throws -> URL {
        let given = resources.deletingLastPathComponent(), copy = root.appendingPathComponent("Contents")
        try fm.createDirectory(at: copy, withIntermediateDirectories: true)
        for name in ["Resources", "Helpers", "Info.plist"] {
            try fm.copyItem(at: given.appendingPathComponent(name), to: copy.appendingPathComponent(name))
        }
        let rows = files.sorted { $0.key < $1.key }.map { name, data -> String in
            let blob = Insecure.SHA1.hash(data: Data("blob \(data.count)\0".utf8) + data).map { String(format: "%02x", $0) }.joined()
            return "\(blob)\t\(name)\t\(name)\t\(digest(data))"
        }
        let made = copy.appendingPathComponent("Resources")
        try Data(([String(repeating: "1", count: 40)] + rows).joined(separator: "\n").utf8)
            .write(to: made.appendingPathComponent("Catalog/packs.tsv"), options: .atomic)
        return made
    }
    /// From now on downloads take their files from this folder, or with nil find no connection: the pack helper goes through
    /// a proxy on this Mac that refuses every connection, so nothing leaves it.
    static func downloads(from source: URL?) {
        if let source { setenv("BETTERICON_PACK_SOURCE", source.path, 1) } else { unsetenv("BETTERICON_PACK_SOURCE") }
        for name in ["HTTPS_PROXY", "https_proxy"] { setenv(name, "http://127.0.0.1:9", 1) }
    }
    static func downloadsAsUsual() {
        for name in ["BETTERICON_PACK_SOURCE", "HTTPS_PROXY", "https_proxy"] { unsetenv(name) }
    }
    /// A pack chosen and the lists refreshed without a connection: the alert and the status line say in plain words what
    /// failed, why and what to do.
    @MainActor static func downloadWordChecks(resources: URL, root: URL) async throws {
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let teal = try Data(contentsOf: paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1)))
        let orange = try Data(contentsOf: paint(root.appendingPathComponent("orange.png"), NSColor(srgbRed: 0.95, green: 0.45, blue: 0.1, alpha: 1)))
        let id = "Craft-Icons-Checks/Small", files = [id + "/PhotoCraft.png": teal, id + "/FilmCraft.png": orange]
        let install = try emptyFixture(smallCatalog(resources, root.appendingPathComponent("App"), files), root, "words")
        // Saved preferences: an upgraded installation, which offers no downloads.
        _ = try updatePreferences(install.state) { $0.size = 64 }
        downloads(from: nil)
        defer { downloadsAsUsual() }
        let driver = AlertDriver { $0.buttons.first }
        defer { driver.stop() }
        let host = try startHost(install)
        defer { retire([host]) }
        _ = await settled(host)
        /// Do something that fails, then compare what the alert and the status line say with these words.
        func told(_ action: String, _ words: String) async -> Bool {
            let packs = "JSON.stringify([model.packs.map(p => [p.id, p.title, p.status]), model.pack.id])"
            let before = driver.seen.count, list = await js(host, packs) as? String
            _ = await js(host, "el('status').textContent = ''; \(action); true")
            let line = await statusUntil(host, words), free = await settled(host)
            let after = await js(host, packs) as? String
            let alerts = Array(driver.seen.dropFirst(before)), shown = await statusText(host)
            let plain = !(alerts.map(\.text) + [shown]).contains { $0.range(of: "://|dial|proxy|[Gg]et \"|checksum differs", options: .regularExpression) != nil }
            let right = line && free && alerts.count == 1 && alerts[0].text.contains(words) && alerts[0].buttons == ["OK"] && shown == words && plain
                && list != nil && after == list
            if !right {
                print("  said: \(alerts.map(\.text)) \(alerts.map(\.buttons)) and \(shown), plain \(plain), idle \(free), list \(list ?? "") then \(after ?? "")")
            }
            return right
        }
        let choose = "send('select', {id: '\(id)', group: 'apps'})"
        let pack = await told(choose, "Couldn’t download Small / Checks: BetterIcon couldn’t reach GitHub. Check your internet connection, then choose the pack again.")
        try check(pack, "a pack chosen without a connection: the alert and the status line say so in plain words, and the choice stays as it was")
        let lists = await told("send('refreshPacks')", "Couldn’t refresh the icon packs: BetterIcon couldn’t reach GitHub. Check your internet connection, then refresh again.")
        try check(lists, "a refresh without a connection says so in plain words, and the list stays as it was")
        // The source has other bytes than the pack list names.
        let source = root.appendingPathComponent("Source")
        try folder(source, files.mapValues { _ in Data("something else".utf8) })
        downloads(from: source)
        let other = await told(choose, "Couldn’t download Small / Checks: its artwork didn’t match the published checksum. Choose the pack again to retry.")
        try check(other, "a download that fails for another reason gives the reason in a few words, and what to do")
        try folder(source, files)
        _ = await js(host, "\(choose); true")
        let worked = await jsUntil(host, "model.pack.id === '\(id)' && model.preview.length === 2 && !working")
        let line = await statusText(host)
        try check(worked && line == "App icon pack selected.", "chosen again once its files can be had, the pack downloads and is chosen: \(line)")
    }

    /// Artwork of a downloaded pack that was damaged since: what choosing the pack again does without and with a connection.
    @MainActor static func damagedArtChecks(resources: URL, root: URL) async throws {
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let teal = try Data(contentsOf: paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1)))
        let orange = try Data(contentsOf: paint(root.appendingPathComponent("orange.png"), NSColor(srgbRed: 0.95, green: 0.45, blue: 0.1, alpha: 1)))
        let id = "Craft-Icons-Checks/Small"
        let published = [
            id + "/PhotoCraft.png": teal, id + "/FilmCraft.png": orange, id + "/GridCraft.webp": webp("A13"), id + "/FileTypes/pcraft.png": orange,
            id + "/FileTypes/psd.png": teal,
        ]
        let made = try smallCatalog(resources, root.appendingPathComponent("App"), published), source = root.appendingPathComponent("Source")
        try folder(source, published)
        defer { downloadsAsUsual() }
        /// An installation that has the pack chosen in both lists and a folder kept up to date with it, where these files of
        /// the pack were cut short in place since. A PNG still draws what there is of it, and the pack still counts as
        /// downloaded.
        func start(_ name: String, cutting items: [String]) throws -> (install: Installation, files: [String: URL], a: URL, b: URL) {
            downloads(from: source)
            let install = try emptyFixture(made, root, name), store = try PublishedPacks(resources: made, state: install.state)
            guard let pack = try store.list("acquire", id: id).first(where: { $0.id == id }), pack.status == "Downloaded" else {
                throw Problem("the fixture pack was not downloaded")
            }
            let files = pack.icons.merging(pack.documents) { icon, _ in icon }
            guard files.count == 5, store.damaged(pack).isEmpty else { throw Problem("the fixture pack is not whole") }
            let kept = try folder(root.appendingPathComponent(name + "/Kept"), ["a.pcraft": Data("a".utf8), "b.psd": Data("b".utf8)])
            _ = try updatePreferences(install.state) {
                $0.selected = id
                $0.fileSelected = id
                $0.fileFolders = [kept.path: id]
            }
            for item in items {
                guard let file = files[item], let bytes = contents(file) else { throw Problem("the fixture pack lacks " + item) }
                // Inside the image data: a PNG without its end mark alone would draw whole.
                try Data(bytes.dropLast(min(40, bytes.count / 3))).write(to: file)
            }
            return (install, files, kept.appendingPathComponent("a.pcraft"), kept.appendingPathComponent("b.psd"))
        }
        func number(_ file: URL?) -> Int { (file.flatMap { try? fm.attributesOfItem(atPath: $0.path)[.systemFileNumber] } as? NSNumber)?.intValue ?? 0 }
        let (install, files, a, b) = try start("damaged", cutting: ["PhotoCraft", "GridCraft", ".pcraft"])
        let whole = ["PhotoCraft": teal, "FilmCraft": orange, "GridCraft": webp("A13"), ".pcraft": orange, ".psd": teal], film = number(files["FilmCraft"])
        downloads(from: nil)
        let host = try startHost(install)
        defer { retire([host]) }
        _ = await settled(host)
        func choose(_ group: String) async -> String {
            _ = await js(host, "el('status').textContent = ''; send('select', {id: '\(id)', group: '\(group)'}); true")
            _ = await statusUntil(host, "pack selected.")
            _ = await settled(host)
            return await statusText(host)
        }
        func drawn() async -> [String: String] {
            await js(host, "Object.fromEntries(model.preview.map(p => [p.name, p.image]))") as? [String: String] ?? [:]
        }
        let status = await js(host, "model.packs.find(p => p.id === '\(id)').status") as? String
        let hint = "Choose the pack again while online to repair it.", webpNote = "Left out: GridCraft and PhotoCraft. The WebP file is damaged or incomplete. "
        let toldAtStart = await statusUntil(host, webpNote), startLine = await statusText(host)
        let before = await drawn(), marks = await waitUntil(10) { marked(b) }
        let offline = await choose("apps"), offlineFiles = await choose("files"), left = await drawn()
        try check(
            status == "Downloaded" && toldAtStart && startLine.hasSuffix(". " + webpNote + hint) && Set(before.keys) == ["FilmCraft"]
                && offline == "App icon pack selected. Left out: GridCraft and PhotoCraft. The WebP file is damaged or incomplete. " + hint
                && offlineFiles == "File type icon pack selected. Left out: .pcraft. The PNG file is damaged or incomplete. " + hint
                && Set(left.keys) == ["FilmCraft"] && host.alertsShown == 0,
            "a downloaded pack with damaged artwork is used without those items from the start, and chosen without a connection, and the status line says how to repair it: \(startLine) \(offline) \(offlineFiles)")
        // A repair that fails for another reason than the connection says why.
        try folder(source, published.mapValues { _ in Data("something else".utf8) })
        downloads(from: source)
        let refused = await choose("files")
        try check(
            refused == "File type icon pack selected. Left out: .pcraft. The PNG file is damaged or incomplete. "
                + "Couldn’t repair it: its artwork didn’t match the published checksum. Choose the pack again to retry." && host.alertsShown == 0,
            "when the damaged files cannot be downloaded again for another reason, the status line gives that reason and not the connection's: \(refused)")
        // The source has the damaged files alone, so a download of any other file would fail.
        try fm.removeItem(at: source)
        try folder(source, published.filter { !$0.key.hasSuffix("/FilmCraft.png") && !$0.key.hasSuffix("/psd.png") })
        downloads(from: source)
        let online = await choose("apps"), after = await drawn(), onlineFiles = await choose("files")
        let loads = await jsUntil(host, "[...el('preview').querySelectorAll('img')].length === 3 && [...el('preview').querySelectorAll('img')].every(i => i.complete && i.naturalWidth > 0)", 15)
        try check(
            online == "App icon pack selected." && onlineFiles == "File type icon pack selected." && files.allSatisfy { contents($0.value) == whole[$0.key] }
                && film != 0 && number(files["FilmCraft"]) == film && Set(after.keys) == ["FilmCraft", "GridCraft", "PhotoCraft"]
                && after["PhotoCraft"] != before["PhotoCraft"] && after["FilmCraft"] == before["FilmCraft"] && loads && host.alertsShown == 0,
            "chosen again with a connection, the pack fetches the damaged files alone and the window draws the repaired ones: \(online) \(onlineFiles)")
        let follows = await waitUntil(20) { (try? attribute(FolderIcons.marker, a)) == Data(digest(orange).utf8) }
        try check(
            marks && follows,
            "a folder kept up to date gets the file icon whose artwork was damaged once the pack is repaired")
        // Nothing is damaged now, so nothing is fetched.
        downloads(from: nil)
        let again = await choose("apps")
        try check(again == "App icon pack selected.", "a whole pack is chosen without a connection as before: \(again)")
        // With a connection at the first choice, the list names the same files before the repair and after it.
        try folder(source, published)
        let second = try start("direct", cutting: [".pcraft"])
        let next = try startHost(second.install)
        defer { retire([next]) }
        _ = await settled(next)
        let passed = await waitUntil(20) { marked(second.b) }, bare = !marked(second.a)
        _ = await js(next, "el('status').textContent = ''; send('select', {id: '\(id)', group: 'files'}); true")
        let chosen = await statusUntil(next, "File type icon pack selected.")
        let reached = await waitUntil(20) { (try? attribute(FolderIcons.marker, second.a)) == Data(digest(orange).utf8) }
        try check(
            passed && bare && chosen && reached && contents(second.files[".pcraft"]) == orange,
            "damaged artwork gives no file an icon, and a repair right after a start reaches the files of a folder kept up to date")

        // Files that show the pack's icons, and a download whose data was changed in place before a later start. Such a file is as
        // long as before, and a WebP of the kind still reads.
        downloads(from: source)
        let worn = try start("worn", cutting: []), wornKept = worn.a.deletingLastPathComponent()
        downloads(from: nil)
        let wornStore = try PublishedPacks(resources: made, state: worn.install.state)
        guard let wornPack = try wornStore.list().first(where: { $0.id == id }) else { throw Problem("the fixture pack is missing") }
        let dressed = FolderIcons(formats: wornStore.formats).apply(wornKept, art: wornStore.fileArt(wornPack, includeFallbacks: true)).changed
        let wornIcons = fileIcons(wornKept)
        for item in [".pcraft", ".psd"] { try changed(contents(worn.files[item])!).write(to: worn.files[item]!) }
        let afterwards = try startHost(worn.install)
        defer { retire([afterwards]) }
        let wornNote = await statusUntil(afterwards, "Left out: .pcraft and .psd. The PNG file is damaged or incomplete. " + hint)
        let fresh = wornKept.appendingPathComponent("c.psd")
        try Data("c".utf8).write(to: fresh)
        try await Task.sleep(nanoseconds: 4_000_000_000)
        let wornLine = await statusText(afterwards)
        try check(
            dressed == 2 && wornNote && fileIcons(wornKept).filter { $0.key != "c.psd" } == wornIcons && !marked(fresh),
            "files keep their icons over a start at which the download they came from was changed in place, and new ones get no damaged icon: \(wornLine)")

        // A pack that is published no more, in the list of a later start, with a damaged file.
        let third = try start("withdrawn", cutting: ["PhotoCraft"])
        let laterOnes = try smallCatalog(resources, root.appendingPathComponent("Later"), ["Craft-Icons-Checks/Other/PhotoCraft.png": orange])
        let withdrawn = try startHost(emptyFixture(laterOnes, root, "withdrawn"))
        defer { retire([withdrawn]) }
        _ = await settled(withdrawn)
        let still = await js(withdrawn, "model.packs.find(p => p.id === '\(id)').status") as? String
        _ = await js(withdrawn, "el('status').textContent = ''; send('select', {id: '\(id)', group: 'apps'}); true")
        _ = await statusUntil(withdrawn, "pack selected.")
        _ = await settled(withdrawn)
        let final = await statusText(withdrawn)
        try check(
            third.files.count == 5 && still == "Downloaded" && withdrawn.alertsShown == 0
                && final == "App icon pack selected. Left out: PhotoCraft. The PNG file is damaged or incomplete. "
                    + "Couldn’t repair it: this pack is no longer available to download.",
            "a damaged pack that is no longer published says so, and nothing that would not help: \(final)")

        try await damagedFileArtChecks(resources: resources, root: root.appendingPathComponent("Files"), teal: teal, orange: orange)
    }
    /// A downloaded pack with damaged artwork for a file type and for PhotoCraft's other files, chosen without a connection: the
    /// files of a folder kept up to date with it stay as they are.
    @MainActor static func damagedFileArtChecks(resources: URL, root: URL, teal: Data, orange: Data) async throws {
        let id = "Craft-Icons-Checks/Files", table = OpenerTable(), photoApp = URL(fileURLWithPath: "/Checks/Photo Opener.app")
        table.open("xyzp", with: photoApp)
        table.name(photoApp, "PhotoCraft")
        let savedLookup = FileOpeners.lookup, savedIdentify = FileOpeners.identify
        defer {
            FileOpeners.lookup = savedLookup
            FileOpeners.identify = savedIdentify
        }
        FileOpeners.lookup = { table.opener($0) }
        FileOpeners.identify = { table.craft($0) }
        let published = [id + "/FileTypes/PhotoCraft-files.png": teal, id + "/FileTypes/pcraft.png": orange, id + "/PhotoCraft.png": teal]
        let made = try smallCatalog(resources, root.appendingPathComponent("App"), published), source = root.appendingPathComponent("Source")
        try folder(source, published)
        downloads(from: source)
        let install = try emptyFixture(made, root, "files"), store = try PublishedPacks(resources: made, state: install.state)
        guard let pack = try store.list("acquire", id: id).first(where: { $0.id == id }), let others = pack.unlisted["PhotoCraft"],
            let own = pack.documents[".pcraft"]
        else { throw Problem("the fixture pack was not downloaded") }
        let kept = try folder(root.appendingPathComponent("files/Kept"), ["a.xyzp": Data("a".utf8), "b.pcraft": Data("b".utf8), "c.psd": Data("c".utf8)])
        let given = FolderIcons(formats: store.formats).apply(
            kept, art: store.fileArt(pack, includeFallbacks: true), unlisted: pack.unlisted, openers: FileOpeners())
        let before = fileIcons(kept)
        _ = try updatePreferences(install.state) {
            $0.fileSelected = id
            $0.fileFolders = [kept.path: id]
        }
        let host = try startHost(install)
        defer { retire([host]) }
        _ = await settled(host)
        /// Choose the pack after these files were cut short, and see what its folder's files show a little later.
        func choose(cutting files: [URL]) async throws -> (line: String, icons: [String: String]) {
            for file in files { try contents(file)?.dropLast(40).write(to: file) }
            _ = await js(host, "el('status').textContent = ''; send('select', {id: '\(id)', group: 'files'}); true")
            _ = await statusUntil(host, "pack selected.")
            _ = await settled(host)
            try await Task.sleep(nanoseconds: 2_500_000_000)
            return (await statusText(host), fileIcons(kept))
        }
        downloads(from: nil)
        let hint = " The PNG file is damaged or incomplete. Choose the pack again while online to repair it."
        // First the type's own artwork: the art for all of the app's files does not take its place.
        let one = try await choose(cutting: [own])
        let hints = await js(host, "model.filePreview.map(tile => tile.name + ': ' + tile.hint.split('\\n').join(', ')).join('; ')") as? String ?? ""
        let both = try await choose(cutting: [others])
        try check(
            given.changed == 3 && one.line == "File type icon pack selected. Left out: .pcraft." + hint && one.icons == before
                && hints.hasPrefix("PhotoCraft: PhotoCraft files, .psd, .psb, .png") && !hints.contains(".pcraft")
                && both.line == "File type icon pack selected. Left out: PhotoCraft files and .pcraft." + hint && both.icons == before,
            "damaged file artwork of a downloaded pack takes no icon off the files of a folder kept up to date, and no other design takes its place: \(both.line) \(hints.prefix(48)) \(one.icons == before) \(both.icons == before)")
        downloads(from: source)
        let repaired = try await choose(cutting: [])
        try check(
            repaired.line == "File type icon pack selected." && repaired.icons == before && contents(others) == teal && contents(own) == orange,
            "and once the pack is repaired they are as before: \(repaired.line)")
    }
    /// Images that cannot be drawn: they cost a pack no hover preview, and a personal pack that has lost some goes on with
    /// the others, while BetterIcon says which ones and what to do.
    @MainActor static func lostImageChecks(resources: URL, root: URL) async throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        let install = try emptyFixture(resources, root, "lost")
        let teal = try paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1))
        let orange = try paint(root.appendingPathComponent("orange.png"), NSColor(srgbRed: 0.95, green: 0.45, blue: 0.1, alpha: 1))
        let drawing = root.appendingPathComponent("drawing.svg")
        try Data(##"<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256"><rect x="16" y="16" width="224" height="224" fill="#1a9999"/></svg>"##.utf8).write(to: drawing)
        let published = try PublishedPacks(resources: resources, state: install.state)
        let packs = install.state.appendingPathComponent("Packs"), lib = try PackLibrary(packs)
        lib.formats = published.formats
        let id = try lib.store(name: "Own", author: "", files: [
            "ArtCraftLauncher": teal, "AniCraft": teal, "FilmCraft": teal, "GridCraft": orange, "PhotoCraft": teal, "WordCraft": drawing,
            "SoundCraft": icon, ".pcraft": teal, ".psd": orange, "*PhotoCraft": teal,
        ])
        func pack(_ library: PackLibrary) throws -> Pack {
            guard let pack = library.visible([]).first(where: { $0.id == id }) else { throw Problem("the fixture pack is missing") }
            return pack
        }
        let kept = try artwork(pack(lib)).mapValues { URL(fileURLWithPath: $0) }
        guard kept.count == 10, try pack(lib).leftOut.isEmpty else { throw Problem("the fixture pack is incomplete: \(kept)") }
        // One image is gone, and each other kind is cut short or emptied. ImageIO would draw the cut PNG with a part missing.
        try fm.removeItem(at: kept["AniCraft"]!)
        for (item, part) in [("WordCraft", 0.7), ("SoundCraft", 0.5), (".pcraft", 0.9), ("*PhotoCraft", 0)] {
            let bytes = contents(kept[item])!
            try Data(bytes.prefix(Int(Double(bytes.count) * part))).write(to: kept[item]!)
        }
        try changed(contents(kept["ArtCraftLauncher"])!).write(to: kept["ArtCraftLauncher"]!)
        // One of them may not be read either.
        try fm.setAttributes([.posixPermissions: 0], ofItemAtPath: kept[".pcraft"]!.path)
        // Versions up to 1.36.2 took an image without its end mark. It draws whole, so it is none of the lost ones.
        try Data(contents(kept["FilmCraft"])!.dropLast(12)).write(to: kept["FilmCraft"]!)
        let lost = try pack(PackLibrary(packs).self), words = "The image is missing or can’t be read. Edit the pack to choose it again."
        let listed = try PackLibrary(packs)
        listed.formats = published.formats
        let partly = try pack(listed)
        let strip = try published.preview(partly).flatMap { NSImage(contentsOf: $0) }
        try check(
            Set(lost.icons.keys) == ["FilmCraft", "GridCraft", "PhotoCraft"] && Set(partly.documents.keys) == [".psd"] && partly.unlisted.isEmpty
                && partly.canApps && partly.canFiles
                && partly.leftOutNote(files: false, formats: published.formats) == "Left out: ArtCraft Launcher, AniCraft, SoundCraft and 1 more. " + words
                && partly.leftOutNote(files: true, formats: published.formats) == "Left out: PhotoCraft files and .pcraft. " + words
                && strip?.size.width == 204,
            "a personal pack with missing and damaged images goes on with the others, also in its preview, and names the lost ones: \(partly.leftOut.keys.sorted())")
        let broken = root.appendingPathComponent("broken.png")
        try Data("no image".utf8).write(to: broken)
        let drawn = try published.preview(Pack(
            id: "Checks/Broken", name: "Broken", author: "Checks", icons: ["AniCraft": broken, "FilmCraft": teal, "GridCraft": orange, "PhotoCraft": teal]))
        try check(
            drawn.flatMap { NSImage(contentsOf: $0) }?.size.width == 204,
            "an image that cannot be drawn does not cost a pack its hover preview, which shows the next ones")
        let zip = root.appendingPathComponent("Partly.zip")
        try listed.export(partly, to: zip)
        let about = try JSONSerialization.jsonObject(with: Data(output("/usr/bin/unzip", ["-p", zip.path, "bettericon-pack.json"]).utf8)) as? [String: Any]
        try check(
            try zipNames(zip) == ["FileTypes/psd.png", "FilmCraft.png", "GridCraft.png", "PhotoCraft.png", "bettericon-pack.json"] && about?["ClearedFileTypes"] == nil,
            "its ZIP holds the other images, and a lost one is no file type its maker cleared")
        // Applying it changes the apps it still draws.
        let s = try scene(root, "lost apps")
        let drawnApp = try fixtureApp(s.all, "GridCraft", id: "local.bettericon.lost.grid", icon: icon)
        let lostApp = try fixtureApp(s.all, "AniCraft", id: "local.bettericon.lost.ani", icon: icon)
        let reasons = s.store.review(apps: s.apps(), pack: partly, scope: nil, restore: false).rows.map { $0.app.craft + ": " + $0.message }
        let applied = try s.apply(partly)
        try check(
            applied.changed.count == 1 && !clean(drawnApp) && clean(lostApp)
                && reasons.sorted() == ["AniCraft: Its artwork in this pack is missing or can’t be read", "GridCraft: Change application icon"],
            "Apply gives the apps their icons where the image is there and leaves the others alone, and the review says why: \(reasons)")
        // An image that was damaged since its pack was listed, for an app and for the files of a folder.
        let half = root.appendingPathComponent("half.png")
        try Data(contents(teal)!.dropLast(40)).write(to: half)
        let late = s.store.review(
            apps: s.apps(), pack: Pack(id: "Checks/Late", name: "Late", author: "Checks", icons: ["AniCraft": half]), scope: nil, restore: false
        ).rows.filter { $0.app.craft == "AniCraft" }
        let photos = try folder(root.appendingPathComponent("photos"), ["mine.pcraft": Data("a".utf8)])
        let folderErrors = FolderIcons(formats: published.formats).apply(photos, art: [".pcraft": half]).errors
        try check(
            late.map(\.message) == ["Its artwork in this pack is missing or can’t be read"] && late.allSatisfy { !$0.change }
                && folderErrors == ["mine.pcraft — The pack’s image for it can’t be used. The PNG file is damaged or incomplete."],
            "artwork that was damaged since its pack was listed goes on no app, and for the files of a folder the pack's image is named as the cause: \(late.map(\.message)) \(folderErrors)")

        _ = try updatePreferences(install.state) { $0.selected = id }
        ModalStub.install()
        defer { ModalStub.remove() }
        let host = try startHost(install)
        defer { retire([host]) }
        _ = await settled(host)
        let started = await statusText(host)
        func choose() async -> String {
            _ = await js(host, "el('status').textContent = ''; send('select', {id: '\(id)', group: 'apps'}); true")
            _ = await statusUntil(host, "pack selected.")
            _ = await settled(host)
            return await statusText(host)
        }
        let chosen = await choose()
        let note = "Left out: ArtCraft Launcher, AniCraft, SoundCraft and 1 more. " + words
        // One image is put back by hand.
        try Data(contentsOf: teal).write(to: kept["AniCraft"]!)
        let back = await choose()
        try check(
            started == "Own (personal). " + note && chosen == "App icon pack selected. " + note
                && back == "App icon pack selected. Left out: ArtCraft Launcher, SoundCraft and WordCraft. " + words && host.alertsShown == 0,
            "the status line names the lost images as BetterIcon starts and when the pack is chosen, and looks at the files again then: \(started) \(chosen) \(back)")
        let sent = root.appendingPathComponent("Sent.zip")
        ModalStub.saveTo = sent
        _ = await js(host, "el('status').textContent = ''; send('export', {group: 'apps'}); true")
        let exported = await statusUntil(host, "Exported Sent.zip."), told = await statusText(host)
        ModalStub.saveTo = nil
        try check(
            exported && fm.fileExists(atPath: sent.path) && told.hasPrefix("Exported Sent.zip. Left out: ArtCraft Launcher, SoundCraft and WordCraft. " + words),
            "an export of the pack says which images the ZIP lacks: \(told)")
        /// Open the pack in the editor, press Choose… or Clear in these rows, and save it: what the status line says then.
        func edit(choosing picked: [String], clearing emptied: [String] = []) async -> (rows: [String: String], line: String) {
            _ = await js(host, "send('editor', {mode: 'edit', group: 'apps'}); true")
            _ = await jsUntil(host, "el('editor').open")
            let rows = await js(host, "Object.fromEntries([...el('assignments').children].map(r => [r.children[0].textContent, r.children[1].textContent]))")
            let press = { (row: String, button: Int) in
                "[...el('assignments').children].find(r => r.children[0].textContent === '\(row)').children[\(button)].click(); true"
            }
            ModalStub.urls = [orange]
            ModalStub.response = .OK
            for row in picked {
                _ = await js(host, press(row, 2))
                _ = await jsUntil(host, "[...el('assignments').children].find(r => r.children[0].textContent === '\(row)').children[1].textContent === 'orange.png'", 10)
            }
            ModalStub.response = .cancel
            for row in emptied { _ = await js(host, press(row, 3)) }
            _ = await js(host, "el('status').textContent = ''; el('savePack').click(); true")
            _ = await statusUntil(host, "Icon pack saved.")
            _ = await settled(host)
            return (rows as? [String: String] ?? [:], await statusText(host))
        }
        // One of them is chosen again. The others stay lost, and an icon chosen from an app's own menu leaves them in the pack too.
        let first = await edit(choosing: ["ArtCraft Launcher"])
        let gone = ["ArtCraft Launcher", "SoundCraft", "WordCraft", ".pcraft (PhotoCraft)", "Other PhotoCraft files"]
        // One more image is lost while BetterIcon runs.
        if let image = try pack(PackLibrary(packs)).icons["PhotoCraft"] { try fm.removeItem(at: image) }
        ModalStub.urls = [orange]
        ModalStub.response = .OK
        _ = await js(host, "el('status').textContent = ''; send('chooseIcon', {craft: 'GridCraft'}); true")
        _ = await statusUntil(host, "GridCraft artwork saved.")
        _ = await settled(host)
        ModalStub.response = .cancel
        let single = await statusText(host), stays = try pack(PackLibrary(packs)).lost.items, left = " Left out: SoundCraft and WordCraft. " + words
        try check(
            gone.allSatisfy { first.rows[$0] == "Missing or damaged" } && first.rows["FilmCraft"] == "FilmCraft.png" && first.rows["CADCraft"] == "Unassigned"
                && first.line == "Icon pack saved." + left && single == "GridCraft artwork saved. Apply icons to change the installed app. Left out: PhotoCraft, SoundCraft and WordCraft. " + words
                && stays == ["PhotoCraft", "SoundCraft", "WordCraft", ".pcraft", "*PhotoCraft"] && host.alertsShown == 0,
            "the editor has a row for every item a pack has lost, and a change to another one leaves them in the pack: \(gone.map { first.rows[$0] ?? "no row" }) \(first.line) \(single) \(stays.sorted())")
        let second = await edit(choosing: ["PhotoCraft", "SoundCraft", "Other PhotoCraft files"], clearing: ["WordCraft", ".pcraft (PhotoCraft)"])
        let repaired = await choose(), icons = await js(host, "model.preview.map(p => p.name)") as? [String] ?? [], end = try pack(PackLibrary(packs))
        try check(
            second.line == "Icon pack saved." && repaired == "App icon pack selected." && end.lost.items.isEmpty
                && contents(end.unlisted["PhotoCraft"]) == contents(orange) && end.documents[".pcraft"] == nil
                && icons == ["ArtCraft Launcher", "AniCraft", "FilmCraft", "GridCraft", "PhotoCraft", "SoundCraft"],
            "once each lost image is chosen again or cleared there is nothing left to name: \(second.line) \(repaired) \(icons)")
        // An image that is lost while BetterIcon runs, in a copy of the pack: its row is there, and the copy has what can be drawn.
        if let image = end.unlisted["PhotoCraft"] { try fm.removeItem(at: image) }
        _ = await js(host, "send('editor', {mode: 'customize', group: 'apps'}); true")
        _ = await jsUntil(host, "el('editor').open")
        let copied = await js(host, "[...el('assignments').children].filter(r => r.children[0].textContent === 'Other PhotoCraft files').map(r => r.children[1].textContent).join()") as? String
        _ = await js(host, "el('status').textContent = ''; el('savePack').click(); true")
        let copy = await statusUntil(host, "Icon pack saved."), copyLine = await statusText(host)
        try check(
            copied == "Unassigned" && copy && copyLine == "Icon pack saved." && host.alertsShown == 0,
            "a customized copy of a pack that has lost an image is saved with the others, and its editor offers the lost one: \(copied ?? "no row") \(copyLine)")
    }

    /// An app that is installed after the artwork the last Apply recorded for it was damaged: it gets the image chosen for the
    /// pack since, and none where the pack has lost it too.
    @MainActor static func lostRecordChecks(resources: URL, root: URL) async throws {
        let icon = resources.appendingPathComponent("BetterIcon.icns")
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let teal = try paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1))
        let orange = try paint(root.appendingPathComponent("orange.png"), NSColor(srgbRed: 0.95, green: 0.45, blue: 0.1, alpha: 1))
        let driver = AlertDriver { alert in alert.buttons.first { $0 != "Cancel" } }
        defer { driver.stop() }
        let install = try emptyFixture(resources, root, "record"), packs = install.state.appendingPathComponent("Packs")
        let shared = root.appendingPathComponent("record/Shared"), store = install.state.appendingPathComponent("App Icons")
        _ = try fixtureApp(shared, "PhotoCraft", id: "local.bettericon.record.photo", icon: icon)
        let lib = try PackLibrary(packs)
        let id = try lib.store(name: "Own", author: "", files: ["PhotoCraft": teal, "FilmCraft": teal, "SoundCraft": teal])
        _ = try updatePreferences(install.state) { $0.selected = id }
        let host = try startHost(install)
        _ = await settled(host)
        _ = await js(host, "send('review', {restore: false}); true")
        let applied = await statusUntil(host, "1 icon applied.")
        retire([host])
        let recorded = storedPrefs(install)?.appliedArt ?? [:]
        for craft in ["FilmCraft", "SoundCraft"] {
            guard let path = recorded[craft], let whole = contents(URL(fileURLWithPath: path)) else { throw Problem("no artwork was recorded for " + craft) }
            try Data(whole.prefix(whole.count / 3)).write(to: URL(fileURLWithPath: path))
        }
        let again = try PackLibrary(packs)
        guard let pack = again.visible([]).first(where: { $0.id == id }) else { throw Problem("the fixture pack is missing") }
        _ = try again.store(name: "Own", author: "", files: ["PhotoCraft": teal, "FilmCraft": orange], editing: pack)
        let next = try startHost(install)
        defer { retire([next]) }
        _ = await settled(next)
        let film = shared.appendingPathComponent("FilmCraft.app"), sound = shared.appendingPathComponent("SoundCraft.app")
        try launcherInstall(sound, with: release(root, "SoundCraft", id: "local.bettericon.record.sound", icon: icon, version: "1"))
        try launcherInstall(film, with: release(root, "FilmCraft", id: "local.bettericon.record.film", icon: icon, version: "1"))
        let given = await waitUntil(30) { !clean(film) }
        try await Task.sleep(nanoseconds: 2_000_000_000)
        let art = record(store, film.standardizedFileURL.path)?["art"] as? String
        try check(
            applied && recorded.count == 3 && given && art == digest(contents(orange)!) && clean(sound) && record(store, sound.standardizedFileURL.path) == nil,
            "a new app gets the image the pack has now where the one recorded at the last Apply is damaged, and none where both are: \(given) \(art == digest(contents(orange)!)) \(clean(sound))")
    }

    /// File icons whose artwork a personal pack has lost: they stay as they are in a folder kept up to date, over two starts, and
    /// in an Apply, no other design takes their place, and the editor brings the artwork back.
    @MainActor static func lostFileArtChecks(resources: URL, root: URL) async throws {
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        let teal = try Data(contentsOf: paint(root.appendingPathComponent("teal.png"), NSColor(srgbRed: 0.1, green: 0.6, blue: 0.6, alpha: 1)))
        let orange = try Data(contentsOf: paint(root.appendingPathComponent("orange.png"), NSColor(srgbRed: 0.95, green: 0.45, blue: 0.1, alpha: 1)))
        let plumFile = try paint(root.appendingPathComponent("plum.png"), NSColor(srgbRed: 0.5, green: 0.1, blue: 0.5, alpha: 1)), plum = try Data(contentsOf: plumFile)
        let table = OpenerTable(), photoApp = URL(fileURLWithPath: "/Checks/Photo Opener.app")
        table.open("xyzp", with: photoApp)
        table.name(photoApp, "PhotoCraft")
        let savedLookup = FileOpeners.lookup, savedIdentify = FileOpeners.identify
        ModalStub.install()
        defer {
            ModalStub.remove()
            FileOpeners.lookup = savedLookup
            FileOpeners.identify = savedIdentify
        }
        FileOpeners.lookup = { table.opener($0) }
        FileOpeners.identify = { table.craft($0) }
        let install = try emptyFixture(resources, root, "lost"), published = try PublishedPacks(resources: resources, state: install.state)
        let engine = FolderIcons(formats: published.formats), packs = install.state.appendingPathComponent("Packs")
        /// What a pack draws GLB, OBJ and TCRAFT files with, or that it has lost it. GLB falls back on the OBJ design, and the
        /// pack has TextureCraft's art for all of its files.
        func designs(_ documents: [String], lost: Pack.Lost) -> String {
            let art = { (name: String) in URL(fileURLWithPath: "/Checks/\(name).png") }
            let pack = Pack(
                id: "Checks/Lost", name: "Lost", author: "Checks", icons: [:], documents: Dictionary(uniqueKeysWithValues: documents.map { ($0, art(String($0.dropFirst()))) }),
                appFiles: lost.appFiles.isEmpty ? ["TextureCraft": art("all")] : [:], lost: lost)
            let drawn = published.fileArt(pack, includeFallbacks: true), gone = published.lostFileArt(pack)
            return [".glb", ".obj", ".tcraft"].map { drawn[$0]?.deletingPathExtension().lastPathComponent ?? (gone.contains($0) ? "lost" : "none") }.joined(separator: " ")
        }
        let chains = [
            designs([".obj"], lost: Pack.Lost()), designs([".obj"], lost: Pack.Lost(documents: [".glb"])), designs([], lost: Pack.Lost(documents: [".obj"])),
            designs([".obj"], lost: Pack.Lost(appFiles: ["TextureCraft"])), designs([], lost: Pack.Lost(appFiles: ["TextureCraft"])),
        ]
        try check(
            chains == ["obj obj all", "lost obj all", "lost lost all", "obj obj lost", "lost lost lost"],
            "a file type keeps its place in a pack that has lost its design: neither its fallback's nor its app's takes over: \(chains)")
        let lib = try PackLibrary(packs)
        lib.formats = published.formats
        // GLB has a design of its own here. A pack without one draws it with its OBJ design.
        let id = try lib.importPack(folder(root.appendingPathComponent("Drawn"), [
            "FileTypes/PhotoCraft-files.png": teal, "FileTypes/glb.png": orange, "FileTypes/obj.png": teal, "FileTypes/psd.png": plum,
        ]))
        func pack() throws -> Pack {
            let library = try PackLibrary(packs)
            library.formats = published.formats
            guard let pack = library.visible([]).first(where: { $0.id == id }) else { throw Problem("the fixture pack is missing") }
            return pack
        }
        let whole = try pack(), store = AppIcons(install.state.appendingPathComponent("Project File Icons"))
        guard let others = whole.unlisted["PhotoCraft"], let glb = whole.documents[".glb"] else { throw Problem("the fixture pack is incomplete") }
        let kept = try folder(root.appendingPathComponent("lost/Kept"), [
            "a.xyzp": Data("a".utf8), "b.glb": Data("b".utf8), "c.obj": Data("c".utf8), "d.psd": Data("d".utf8),
        ])
        let chosen = try folder(root.appendingPathComponent("lost/Chosen"), ["e.xyzp": Data("e".utf8), "f.glb": Data("f".utf8)])
        // As the whole pack left them.
        let given = engine.apply(kept, art: published.fileArt(whole, includeFallbacks: true), unlisted: whole.unlisted, openers: FileOpeners())
        for plan in store.filePlans(
            ["e.xyzp", "f.glb"].map(chosen.appendingPathComponent), pack: whole, artwork: published.fileArt(whole, includeFallbacks: true),
            formats: published.formats, restore: false, unlisted: engine.unlisted, openers: FileOpeners()
        ).plans { _ = try store.perform(plan.review, apps: plan.apps, pack: plan.pack) }
        let before = fileIcons(kept), chosenBefore = fileIcons(chosen)
        guard given.changed == 4, chosenBefore.values.allSatisfy({ $0.hasSuffix("/true") }) else { throw Problem("the fixture files did not take the pack") }
        let moved = try folder(root.appendingPathComponent("lost/Moved"), ["g.xyzp": Data("g".utf8), "h.xyzp": Data("h".utf8), "i.xyzp": Data("i".utf8)])
        let movedGiven = engine.apply(moved, art: [:], unlisted: whole.unlisted, openers: FileOpeners())
        // A pack without any other file artwork, in a folder of its own.
        let alone = try lib.store(name: "Alone", author: "", files: ["PhotoCraft": plumFile, "*PhotoCraft": plumFile])
        let single = try folder(root.appendingPathComponent("lost/Single"), ["j.xyzp": Data("j".utf8)]), j = single.appendingPathComponent("j.xyzp")
        guard let only = lib.visible([]).first(where: { $0.id == alone })?.unlisted["PhotoCraft"],
            engine.apply(single, art: [:], unlisted: ["PhotoCraft": only], openers: FileOpeners()).changed == 1
        else { throw Problem("the fixture file did not take the pack") }
        let cut = Data(contents(others)!.prefix(contents(others)!.count / 2))
        try cut.write(to: others)
        for image in [glb, only] { try fm.removeItem(at: image) }
        // One of these opens with another app since, and one has no extension any more: the art was not for such files.
        let partly = try pack(), otherApp = URL(fileURLWithPath: "/Checks/Other Opener.app"), g = moved.appendingPathComponent("g.xyzp"), h = moved.appendingPathComponent("h")
        table.open(g, with: otherApp)
        try openWith(g, otherApp)
        try fm.moveItem(at: moved.appendingPathComponent("h.xyzp"), to: h)
        let movedNow = engine.apply(
            moved, art: published.fileArt(partly, includeFallbacks: true), unlisted: partly.unlisted, lost: published.lostFileArt(partly), openers: FileOpeners())
        try check(
            movedGiven.changed == 3 && published.lostFileArt(partly) == ["*PhotoCraft", ".glb"] && movedNow.restored == 2 && !marked(g) && !marked(h)
                && marked(moved.appendingPathComponent("i.xyzp")),
            "lost artwork holds only its own files back: a file that another app opens now and one without an extension still lose BetterIcon's icon: \(published.lostFileArt(partly).sorted()) \(movedNow)")
        _ = try updatePreferences(install.state) {
            $0.fileSelected = id
            $0.fileFolders = [kept.path: id, single.path: alone]
        }
        /// What the files that had their icons before show now, where it is not the same.
        func changed() -> [String: String] { fileIcons(kept).filter { before[$0.key] != nil && before[$0.key] != $0.value } }
        func mark(_ name: String) -> Data? { (try? attribute(FolderIcons.marker, kept.appendingPathComponent(name))) ?? nil }
        var hosts = [Application](), seen = [[String: String]]()
        defer { retire(hosts) }
        for start in 1...2 {
            // A file of a type the pack still draws shows when the look at the start has come by.
            let next = "new \(start).obj"
            try Data("n".utf8).write(to: kept.appendingPathComponent(next))
            let host = try startHost(install)
            hosts.append(host)
            _ = await settled(host)
            let reached = await waitUntil(30) { mark(next) != nil }
            try await Task.sleep(nanoseconds: 2_000_000_000)
            seen.append(reached ? changed() : ["not reached": next])
        }
        let host = hosts[1], started = await statusText(host)
        // Two of the files change, and new ones come.
        for name in ["a.xyzp", "b.glb", "late.xyzp", "late.glb", "late.obj"] { try Data("l".utf8).write(to: kept.appendingPathComponent(name)) }
        let arrived = await waitUntil(30) { mark("late.obj") == Data(digest(teal).utf8) }
        try await Task.sleep(nanoseconds: 2_000_000_000)
        let words = "The image is missing or can’t be read. Edit the pack to choose it again.", note = "Left out: PhotoCraft files and .glb. " + words
        try check(
            seen == [[:], [:]] && started == "Drawn (personal). " + note && arrived && mark("late.xyzp") == nil && mark("late.glb") == nil && changed().isEmpty,
            "over two starts with lost file artwork, the files it drew in a folder kept up to date keep their icons, and no other design takes its place: \(seen) \(started)")

        /// Choose these items in Apply file icons…: the first alert that follows, once its first button was pressed.
        func apply(_ urls: [URL], until text: String?) async -> (title: String, info: String) {
            ModalStub.urls = urls
            ModalStub.response = .OK
            ModalStub.answer = { _, buttons in buttons.first }
            let before = ModalStub.alerts.count
            _ = await settled(host)
            _ = await js(host, "el('status').textContent = ''; send('reviewFiles', {restore: false}); true")
            _ = await waitUntil(30) { ModalStub.alerts.count > before }
            if let text { _ = await statusUntil(host, text) }
            _ = await settled(host)
            ModalStub.response = .cancel
            let alert = ModalStub.alerts.dropFirst(before).first
            return (alert?.title ?? "", alert?.info ?? "")
        }
        let folderAsked = await apply([kept], until: "applied.")
        try await Task.sleep(nanoseconds: 1_000_000_000)
        let afterFolder = changed()
        let filesAsked = await apply(["e.xyzp", "f.glb"].map(chosen.appendingPathComponent), until: nil)
        let reason = "Its artwork in this pack is missing or can’t be read"
        try check(
            folderAsked.title == "Apply icons to 5 files?" && !folderAsked.info.contains("takes its icons off") && afterFolder.isEmpty
                && filesAsked.info == "e.xyzp — \(reason)\nf.glb — \(reason)" && fileIcons(chosen) == chosenBefore
                && ["e.xyzp", "f.glb"].allSatisfy { store.hasRecord(chosen.appendingPathComponent($0).path) },
            "Apply file icons… leaves such files as they are, in a folder and chosen one by one, where it says why: \(folderAsked) \(afterFolder) \(filesAsked.info)")

        /// Open the pack in the editor, choose the plum image in these rows or clear them, and save: the rows as they were, and
        /// what the status line says then.
        func edit(choosing picked: [String] = [], clearing emptied: [String]) async -> (rows: [String: String], line: String) {
            _ = await settled(host)
            _ = await js(host, "send('editor', {mode: 'edit', group: 'files'}); true")
            _ = await jsUntil(host, "el('editor').open")
            let rows = await js(host, "Object.fromEntries([...el('assignments').children].map(r => [r.children[0].textContent, r.children[1].textContent]))")
            ModalStub.urls = [plumFile]
            ModalStub.response = .OK
            for (row, button) in picked.map({ ($0, 2) }) + emptied.map({ ($0, 3) }) {
                let find = "[...el('assignments').children].find(r => r.children[0].textContent === '\(row)').children"
                _ = await js(host, find + "[\(button)].click(); true")
                _ = await jsUntil(host, find + "[1].textContent === '\(button == 2 ? "plum.png" : "Unassigned")'", 10)
            }
            ModalStub.response = .cancel
            _ = await js(host, "el('status').textContent = ''; el('savePack').click(); true")
            _ = await statusUntil(host, "Icon pack saved.")
            _ = await settled(host)
            return (rows as? [String: String] ?? [:], await statusText(host))
        }
        // A change to another row.
        let other = await edit(clearing: [".psd (PhotoCraft)"])
        try await Task.sleep(nanoseconds: 2_500_000_000)
        let still = try pack(), stillSame = changed(), copied = still.documents[".obj"].map { files(below: $0.deletingLastPathComponent()) } ?? [:]
        try check(
            other.rows["Other PhotoCraft files"] == "Missing or damaged" && other.rows[".glb (TextureCraft)"] == "Missing or damaged"
                && other.line == "Icon pack saved. " + note && still.lost.items == [".glb", "*PhotoCraft"] && still.documents[".psd"] == nil && stillSame.isEmpty
                && copied["PhotoCraft-files.png"] == digest(cut) && copied["project-glb.png"] == nil,
            "an edit of another row keeps the lost file artwork in the pack, with what is left of its image, and the icons on its files: \(other.line) \(still.lost.items.sorted()) \(stillSame) \(copied.keys.sorted())")
        let back = await edit(choosing: ["Other PhotoCraft files", ".glb (TextureCraft)"], clearing: [])
        let redrawn = await waitUntil(30) { ["a.xyzp", "b.glb", "late.xyzp", "late.glb"].allSatisfy { mark($0) == Data(digest(plum).utf8) } }
        let againWhole = try pack()
        try check(
            back.line == "Icon pack saved." && redrawn && againWhole.lost.items.isEmpty && contents(againWhole.unlisted["PhotoCraft"]) == plum,
            "artwork chosen again in the editor reaches the files of the folder: \(back.line)")
        // Lost once more, and cleared by the user this time: the pack has no such art now.
        if let image = againWhole.unlisted["PhotoCraft"] { try fm.removeItem(at: image) }
        let cleared = await edit(clearing: ["Other PhotoCraft files"])
        let off = await waitUntil(30) { mark("a.xyzp") == nil && mark("late.xyzp") == nil }
        let last = try pack()
        try check(
            cleared.rows["Other PhotoCraft files"] == "Missing or damaged" && cleared.line == "Icon pack saved." && last.unlisted.isEmpty
                && last.lost.items.isEmpty && off && mark("b.glb") == Data(digest(plum).utf8),
            "a lost row that the user clears leaves the pack, and its icons come off: \(cleared.line)")
        let stayed = marked(j)
        _ = await js(host, "send('select', {id: '\(alone)', group: 'files'}); true")
        _ = await statusUntil(host, "pack selected.")
        let bare = await edit(clearing: ["Other PhotoCraft files"])
        let bareOff = await waitUntil(30) { !marked(j) }
        try check(
            stayed && bare.rows["Other PhotoCraft files"] == "Missing or damaged" && bare.line == "Icon pack saved." && bareOff,
            "so they do when the pack has no other file artwork: \(stayed) \(bare.line)")
    }

    /// The checks of BetterIcon's own saved data, of packs others made, of downloads that fail or were damaged since, and of
    /// the locations of an Apply.
    @MainActor static func savedDataApps(resources: URL, out: URL) async throws {
        try await part("command line") { try commandChecks(resources: resources, root: out.appendingPathComponent("command")) }
        try await part("saved data") { try savedDataChecks(resources: resources, root: out.appendingPathComponent("saved")) }
        try await part("pack files") { try packFileChecks(resources: resources, root: out.appendingPathComponent("pack-files")) }
        try await part("app names") { try await nameChecks(resources: resources, root: out.appendingPathComponent("names")) }
        try await part("damaged artwork") { try await damagedArtChecks(resources: resources, root: out.appendingPathComponent("damaged-art")) }
        try await part("lost images") { try await lostImageChecks(resources: resources, root: out.appendingPathComponent("lost-images")) }
        try await part("lost record") { try await lostRecordChecks(resources: resources, root: out.appendingPathComponent("lost-record")) }
        try await part("lost file artwork") { try await lostFileArtChecks(resources: resources, root: out.appendingPathComponent("lost-files")) }
        try await part("data alerts") {
            try await alertChecks(resources: resources, out: out.appendingPathComponent("data-alerts"), mode: "--data-alerts", seconds: 420)
        }
    }
    /// This round's checks: WebP pack artwork and the art for unlisted file types. They need no network.
    @MainActor static func roundM(resources: URL, out: URL) async throws {
        try await part("webp") { try webpChecks(resources: resources, root: out.appendingPathComponent("webp")) }
        try await part("webp page") { try await webpPage(root: out.appendingPathComponent("webp-page")) }
        try await part("unlisted") { try await unlistedChecks(resources: resources, root: out.appendingPathComponent("unlisted")) }
        try await part("unlisted end to end") {
            try await openerEndToEnd(resources: resources, root: out.appendingPathComponent("unlisted-e2e"))
        }
        try await part("icon changes together") { try iconChangesTogether(root: out.appendingPathComponent("icon-changes")) }
        try await roundMFixes(resources: resources, out: out)
    }
    /// The fixes after the review of this round's file icon work.
    @MainActor static func roundMFixes(resources: URL, out: URL) async throws {
        try await part("unlisted fixes") {
            try await unlistedFixChecks(resources: resources, root: out.appendingPathComponent("unlisted-fixes"))
        }
        try await part("folder fixes in the app") {
            try await unlistedFixHostChecks(resources: resources, root: out.appendingPathComponent("folder-fixes"))
        }
    }
    /// The fixes after the review of this round's checks.
    @MainActor static func fixApps(resources: URL, out: URL) async throws {
        try await part("login fixes") { try await loginFixChecks(resources: resources, root: out.appendingPathComponent("fix-login")) }
        try await part("new app fixes") { try await newAppFixChecks(resources: resources, root: out.appendingPathComponent("fix-new-apps")) }
        try await part("download fixes") { try await offerFixChecks(resources: resources, root: out.appendingPathComponent("fix-offer")) }
    }
    /// The checks of this round: open at login, the first-start offer, each copy's artwork and new apps.
    @MainActor static func startupApps(resources: URL, out: URL) async throws {
        try await part("login item") { try await loginChecks(resources: resources, root: out.appendingPathComponent("login")) }
        try await part("settings page") { try await settingsChecks(resources: resources, root: out.appendingPathComponent("settings")) }
        try await part("launcher choices") { try await launcherChoiceChecks(resources: resources, root: out.appendingPathComponent("choices")) }
        try await part("launcher eye") { try await launcherEyeChecks(resources: resources, root: out.appendingPathComponent("eye")) }
        try await part("beyond ArtCraft") { try await beyondChecks(resources: resources, root: out.appendingPathComponent("beyond")) }
        try await part("app updates") { try await appUpdateChecks(resources: resources, root: out.appendingPathComponent("updates")) }
        try await part("update in place") { try await updateInPlaceChecks(resources: resources, root: out.appendingPathComponent("in-place")) }
        try await part("update feed") { try await updateFeedChecks(resources: resources, root: out.appendingPathComponent("feed")) }
        try await part("page keys") { try await pageKeyChecks(resources: resources, root: out.appendingPathComponent("page-keys")) }
        try await part("download offer") { try await offerChecks(resources: resources, root: out.appendingPathComponent("offer")) }
        try await part("superseded downloads") { try supersededChecks(resources: resources, root: out.appendingPathComponent("superseded")) }
        try await part("leftover downloads") { try await leftoverChecks(resources: resources, root: out.appendingPathComponent("leftover")) }
        try await part("launcher artwork") { try await gridChecks(resources: resources, root: out.appendingPathComponent("grid")) }
        try await part("ArtCraft apps") { try artcraftAppChecks(root: out.appendingPathComponent("artcraft-apps")) }
        try await part("developer builds") {
            try await developerBuildChecks(resources: resources, root: out.appendingPathComponent("dev-builds"))
        }
        try await part("new apps") { try await newAppChecks(resources: resources, root: out.appendingPathComponent("new-apps")) }
    }
    /// Run one group of checks. In soft mode a group that stops early is reported and the run goes on. With
    /// BETTERICON_TEST_ONLY set, only the groups whose name contains it run.
    @MainActor static func part(_ name: String, _ body: () async throws -> Void) async throws {
        if let only = ProcessInfo.processInfo.environment["BETTERICON_TEST_ONLY"], !name.contains(only) { return }
        guard soft else { return try await body() }
        do { try await body() } catch {
            print("FAIL: the \(name) checks stopped: " + error.localizedDescription)
            softFailures += 1
        }
    }
    /// The checks that answer the app's modal alerts run in a process of their own around a real application run
    /// loop, as BetterIcon itself runs. This process has no such loop: a modal session ended inside it can end the
    /// whole run.
    @MainActor static func runAlertApp(resources: URL, out: URL, data: Bool = false) {
        let app = NSApplication.shared
        soft = true
        // Each result goes out as a line of its own, so the app's log beside it cuts none in two.
        setvbuf(stdout, nil, _IOLBF, 0)
        Task { @MainActor in
            if data {
                await dataAlerts(resources: resources, out: out)
                print("\(checks) checks passed, \(softFailures) failed.")
                exit(softFailures == 0 ? 0 : 1)
            }
            try? await part("review during a pass") {
                try await reviewDuringPass(resources: resources, root: out.appendingPathComponent("review-pass"))
            }
            try? await part("review during a refresh") {
                try await reviewDuringRefresh(resources: resources, root: out.appendingPathComponent("review-refresh"))
            }
            try? await part("restore label") {
                try await restoreLabel(resources: resources, root: out.appendingPathComponent("restore-label"))
            }
            try? await part("removal during an Apply") {
                try await removalWaitsForReview(resources: resources, root: out.appendingPathComponent("removal-review"))
            }
            print("\(checks) checks passed, \(softFailures) failed.")
            exit(softFailures == 0 ? 0 : 1)
        }
        app.run()
    }
    /// The checks of savedDataApps that answer alerts.
    @MainActor static func dataAlerts(resources: URL, out: URL) async {
        try? await part("damaged files at the start") {
            try await damagedStartChecks(resources: resources, root: out.appendingPathComponent("start"))
        }
        try? await part("unused artwork") { try await unusedArtChecks(resources: resources, root: out.appendingPathComponent("unused")) }
        try? await part("locations") { try await locationChecks(resources: resources, root: out.appendingPathComponent("locations")) }
        try? await part("download words") { try await downloadWordChecks(resources: resources, root: out.appendingPathComponent("words")) }
    }
    /// Runs the alert checks in their own process and counts each of its results here, under the same title.
    @MainActor static func alertChecks(resources: URL, out: URL, mode: String = "--alerts", seconds: Int = 120) async throws {
        try fm.createDirectory(at: out, withIntermediateDirectories: true)
        let log = out.appendingPathComponent("alert-checks.txt")
        guard fm.createFile(atPath: log.path, contents: nil), let output = FileHandle(forWritingAtPath: log.path) else {
            throw Problem("could not create the alert check log")
        }
        let child = Process()
        child.executableURL = URL(fileURLWithPath: Bundle.main.executablePath ?? CommandLine.arguments[0])
        child.arguments = [mode, resources.path, out.path]
        child.standardOutput = output
        child.standardError = output
        try child.run()
        for _ in 0..<seconds * 10 where child.isRunning { try await Task.sleep(nanoseconds: 100_000_000) }
        if child.isRunning {
            child.terminate()
            throw Problem("Timed out waiting for the alert checks.")
        }
        try output.close()
        let lines = String(decoding: try Data(contentsOf: log), as: UTF8.self).split(separator: "\n").map(String.init)
        for line in lines where line.hasPrefix("PASS: ") || line.hasPrefix("FAIL: ") {
            try check(line.hasPrefix("PASS: "), String(line.dropFirst(6)))
        }
        try check(
            child.terminationReason == .exit && child.terminationStatus == 0 && lines.contains { $0.hasSuffix("0 failed.") },
            "the checks that answer the app's alerts ran to the end in their own process")
    }
    /// The checks of putting icons back after updates, after the store's own.
    @MainActor static func reapplyApps(resources: URL, out: URL) async throws {
        try await part("keeper") { try await keeperChecks(resources: resources, root: out.appendingPathComponent("keeper")) }
        try await part("alerts") { try await alertChecks(resources: resources, out: out.appendingPathComponent("alerts")) }
        try await part("late folder") { try await lateFolder(resources: resources, root: out.appendingPathComponent("late-folder")) }
    }
    /// The checks run in a task of their own while the main run loop runs here. This process has no application run loop,
    /// so AppKit can stop the main run loop, as when a modal session ends in it, and the asynchronous main's own loop then
    /// ends the whole process early. That happened in round M while someone used the Mac during a run. This loop runs again
    /// instead, until the checks end the run themselves, and CheckApplication notes what asked for the stop. The helper
    /// processes some checks start (--set-icon, --quit-menu, --alerts and --data-alerts) run as before.
    @MainActor static func main() async {
        _ = CheckApplication.shared
        // BetterIcon removes the downloads that earlier updates left behind half a minute after a start. The checks of
        // that shorten the delay themselves, so no other check has the pack cache change under it.
        Application.leftoverDelay = 3600
        if CommandLine.arguments.count == 4, ["--set-icon", "--quit-menu", "--alerts", "--data-alerts"].contains(CommandLine.arguments[1]) {
            return await run()
        }
        Task { @MainActor in
            await run()
            exit(0)
        }
        keepRunning()
    }
    /// Run the main run loop for good: each time something stops it, it runs again.
    static func keepRunning() -> Never {
        while true {
            if !RunLoop.main.run(mode: .default, before: .distantFuture) { usleep(10_000) }
        }
    }
    @MainActor static func run() async {
        do {
            if CommandLine.arguments.count == 4, CommandLine.arguments[1] == "--set-icon" {
                // Another process changes an app's icon, as Finder's Get Info does. "none" removes the custom icon.
                _ = NSApplication.shared
                let art = CommandLine.arguments[2]
                let image = art == "none" ? nil : NSImage(contentsOfFile: art)
                guard art == "none" || image != nil else { exit(2) }
                exit(NSWorkspace.shared.setIcon(image, forFile: CommandLine.arguments[3], options: []) ? 0 : 1)
            }
            if CommandLine.arguments.count == 4, CommandLine.arguments[1] == "--quit-menu" {
                try runQuitMenuApp(resources: URL(fileURLWithPath: CommandLine.arguments[2], isDirectory: true),
                    fixture: URL(fileURLWithPath: CommandLine.arguments[3], isDirectory: true))
                return
            }
            if CommandLine.arguments.count == 4, ["--alerts", "--data-alerts"].contains(CommandLine.arguments[1]) {
                runAlertApp(resources: URL(fileURLWithPath: CommandLine.arguments[2], isDirectory: true),
                    out: URL(fileURLWithPath: CommandLine.arguments[3], isDirectory: true), data: CommandLine.arguments[1] == "--data-alerts")
                return
            }
            if CommandLine.arguments.count == 4, CommandLine.arguments[1] == "--reapply-only" {
                // Only the checks of putting icons back after updates. They need no network.
                soft = ProcessInfo.processInfo.environment["BETTERICON_TEST_SOFT"] == "1"
                _ = NSApplication.shared
                RunGuard.install()
                let resources = URL(fileURLWithPath: CommandLine.arguments[2], isDirectory: true)
                    .appendingPathComponent("Contents/Resources")
                let out = URL(fileURLWithPath: CommandLine.arguments[3], isDirectory: true).resolvingSymlinksInPath()
                guard !fm.fileExists(atPath: out.path) else { throw Problem("Choose a new fixture directory.") }
                try await part("store") { try reapply(resources: resources, root: out.appendingPathComponent("reapply")) }
                try await part("app on a fixture") {
                    try await reapplyUI(resources: resources, root: out.appendingPathComponent("reapply-ui"))
                }
                try await reapplyApps(resources: resources, out: out)
                print("\(checks) checks passed, \(softFailures) failed. \(out.path)")
                RunGuard.end(softFailures == 0 ? 0 : 1)
            }
            if CommandLine.arguments.count == 4, CommandLine.arguments[1] == "--new-only" {
                // Only this round's checks: open at login, the first-start offer, each copy's artwork and new apps.
                // They need no network.
                soft = ProcessInfo.processInfo.environment["BETTERICON_TEST_SOFT"] == "1"
                _ = NSApplication.shared
                RunGuard.install()
                let resources = URL(fileURLWithPath: CommandLine.arguments[2], isDirectory: true)
                    .appendingPathComponent("Contents/Resources")
                let out = URL(fileURLWithPath: CommandLine.arguments[3], isDirectory: true).resolvingSymlinksInPath()
                guard !fm.fileExists(atPath: out.path) else { throw Problem("Choose a new fixture directory.") }
                try await startupApps(resources: resources, out: out)
                print("\(checks) checks passed, \(softFailures) failed. \(out.path)")
                RunGuard.end(softFailures == 0 ? 0 : 1)
            }
            if CommandLine.arguments.count == 4, CommandLine.arguments[1] == "--round-m-only" {
                // Only the checks of WebP pack artwork and of the art for unlisted file types. They need no network.
                soft = ProcessInfo.processInfo.environment["BETTERICON_TEST_SOFT"] == "1"
                _ = NSApplication.shared
                RunGuard.install()
                let resources = URL(fileURLWithPath: CommandLine.arguments[2], isDirectory: true)
                    .appendingPathComponent("Contents/Resources")
                let out = URL(fileURLWithPath: CommandLine.arguments[3], isDirectory: true).resolvingSymlinksInPath()
                guard !fm.fileExists(atPath: out.path) else { throw Problem("Choose a new fixture directory.") }
                try await roundM(resources: resources, out: out)
                print("\(checks) checks passed, \(softFailures) failed. \(out.path)")
                RunGuard.end(softFailures == 0 ? 0 : 1)
            }
            if CommandLine.arguments.count == 4, CommandLine.arguments[1] == "--m-fix-only" {
                // Only the checks of the fixes after the review of this round's file icon work. They need no network.
                soft = ProcessInfo.processInfo.environment["BETTERICON_TEST_SOFT"] == "1"
                _ = NSApplication.shared
                RunGuard.install()
                let resources = URL(fileURLWithPath: CommandLine.arguments[2], isDirectory: true)
                    .appendingPathComponent("Contents/Resources")
                let out = URL(fileURLWithPath: CommandLine.arguments[3], isDirectory: true).resolvingSymlinksInPath()
                guard !fm.fileExists(atPath: out.path) else { throw Problem("Choose a new fixture directory.") }
                try await roundMFixes(resources: resources, out: out)
                print("\(checks) checks passed, \(softFailures) failed. \(out.path)")
                RunGuard.end(softFailures == 0 ? 0 : 1)
            }
            if CommandLine.arguments.count == 4, CommandLine.arguments[1] == "--data-only" {
                // Only the checks of savedDataApps. They need no network.
                soft = ProcessInfo.processInfo.environment["BETTERICON_TEST_SOFT"] == "1"
                _ = NSApplication.shared
                RunGuard.install()
                let resources = URL(fileURLWithPath: CommandLine.arguments[2], isDirectory: true)
                    .appendingPathComponent("Contents/Resources")
                let out = URL(fileURLWithPath: CommandLine.arguments[3], isDirectory: true).resolvingSymlinksInPath()
                guard !fm.fileExists(atPath: out.path) else { throw Problem("Choose a new fixture directory.") }
                try await savedDataApps(resources: resources, out: out)
                print("\(checks) checks passed, \(softFailures) failed. \(out.path)")
                RunGuard.end(softFailures == 0 ? 0 : 1)
            }
            if CommandLine.arguments.count == 4, CommandLine.arguments[1] == "--core-only" {
                // Only the core checks, which download four packs.
                soft = ProcessInfo.processInfo.environment["BETTERICON_TEST_SOFT"] == "1"
                _ = NSApplication.shared
                RunGuard.install()
                let resources = URL(fileURLWithPath: CommandLine.arguments[2], isDirectory: true)
                    .appendingPathComponent("Contents/Resources")
                let out = URL(fileURLWithPath: CommandLine.arguments[3], isDirectory: true).resolvingSymlinksInPath()
                guard !fm.fileExists(atPath: out.path) else { throw Problem("Choose a new fixture directory.") }
                try await part("core") { _ = try core(resources: resources, root: out) }
                print("\(checks) checks passed, \(softFailures) failed. \(out.path)")
                RunGuard.end(softFailures == 0 ? 0 : 1)
            }
            if CommandLine.arguments.count == 4, CommandLine.arguments[1] == "--fix-only" {
                // Only the checks of the fixes after the review of this round. They need no network.
                soft = ProcessInfo.processInfo.environment["BETTERICON_TEST_SOFT"] == "1"
                _ = NSApplication.shared
                RunGuard.install()
                let resources = URL(fileURLWithPath: CommandLine.arguments[2], isDirectory: true)
                    .appendingPathComponent("Contents/Resources")
                let out = URL(fileURLWithPath: CommandLine.arguments[3], isDirectory: true).resolvingSymlinksInPath()
                guard !fm.fileExists(atPath: out.path) else { throw Problem("Choose a new fixture directory.") }
                try await fixApps(resources: resources, out: out)
                print("\(checks) checks passed, \(softFailures) failed. \(out.path)")
                RunGuard.end(softFailures == 0 ? 0 : 1)
            }
            guard CommandLine.arguments.count == 3 else {
                throw Problem("Usage: Checks /path/to/BetterIcon.app empty-test-directory")
            }
            _ = NSApplication.shared
            RunGuard.install()
            try shortcuts()
            let resources = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)
                .appendingPathComponent("Contents/Resources")
            let out = URL(fileURLWithPath: CommandLine.arguments[2], isDirectory: true).resolvingSymlinksInPath()
            guard !fm.fileExists(atPath: out.path) else { throw Problem("Choose a new fixture directory.") }
            let install = try core(resources: resources, root: out)
            try reapply(resources: resources, root: out.appendingPathComponent("reapply"))
            try await ui(install, out: out)
            try await reapplyApps(resources: resources, out: out)
            try await tabWindows(resources: resources, root: out.appendingPathComponent("tab-sizes"))
            try await checkQuitMenu(resources: resources, fixture: out)
            // Last, so the many apps they start leave the earlier checks' menu bar as it was.
            try await startupApps(resources: resources, out: out)
            try await fixApps(resources: resources, out: out)
            try await roundM(resources: resources, out: out)
            try await savedDataApps(resources: resources, out: out)
            print("\(checks) checks passed. \(out.path)")
            RunGuard.finished = true
        } catch {
            FileHandle.standardError.write(Data((error.localizedDescription + "\n").utf8))
            RunGuard.end(1)
        }
    }
}

/// Stands in for macOS's login items, so the suite never registers a real one. Its state is what macOS would report.
final class FakeLoginItem: LoginItem {
    var state = LoginItemState.off
    var unavailable: String?
    /// What a registration leaves: enabled, or waiting for the user's approval as when macOS asks first.
    var registers = LoginItemState.enabled
    private(set) var registrations = 0, unregistrations = 0
    /// How often BetterIcon opened System Settings at its Login Items.
    private(set) var settingsOpened = 0
    func register() throws {
        registrations += 1
        state = registers
    }
    func unregister() throws {
        unregistrations += 1
        state = .off
    }
    func openSettings() { settingsOpened += 1 }
}

/// Keeps a check run from ending early without a word. Every app the checks start puts its icon in the menu bar, and a
/// click there, such as on Exit BetterIcon in one of their menus, asks AppKit to quit this process. With no delegate AppKit
/// exits with status 0 before the summary is printed, which looks like a pass. The guard refuses the quit, and any other
/// early exit fails the run.
final class RunGuard: NSObject, NSApplicationDelegate {
    static let shared = RunGuard()
    /// Set just before the run ends on purpose.
    static var finished = false
    /// The modal window seen last, so each one is reported once.
    private static weak var modal: NSWindow?
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        FileHandle.standardError.write(Data("BetterIcon checks: a request to quit the check run was refused.\n".utf8))
        return .terminateCancel
    }
    static func install() {
        NSApp.delegate = shared
        // No check in this process shows a modal window. One that appears, as when someone chooses an item in a test
        // app's menu bar menu, is reported with its text.
        let watch = Timer(timeInterval: 0.5, repeats: true) { _ in
            guard let window = NSApp.modalWindow, window !== modal else { return }
            modal = window
            var texts = [String]()
            func walk(_ view: NSView) {
                if let field = view as? NSTextField { texts.append(field.stringValue) }
                if let button = view as? NSButton, !button.title.isEmpty { texts.append("[" + button.title + "]") }
                view.subviews.forEach(walk)
            }
            window.contentView.map(walk)
            FileHandle.standardError.write(Data("BetterIcon checks: a modal window appeared at \(Date()): \(texts.joined(separator: " | "))\n".utf8))
        }
        RunLoop.main.add(watch, forMode: .common)
        atexit {
            guard !RunGuard.finished else { return }
            fflush(stdout)
            // The stack shows what ended the run.
            let message = "FAILED: the check run ended before its last check.\n"
                + Thread.callStackSymbols.joined(separator: "\n") + "\n"
            _ = message.withCString { write(2, $0, strlen($0)) }
            _exit(1)
        }
    }
    /// End the run on purpose with this status.
    static func end(_ status: Int32) -> Never {
        finished = true
        exit(status)
    }
}

/// The application object of the check process. It reports each request to stop the main run loop or a modal session,
/// with what asked for it, so a run that such a stop would have ended says why.
final class CheckApplication: NSApplication {
    static func note(_ what: String) {
        let text = "BetterIcon checks: \(what) at \(Date()).\n" + Thread.callStackSymbols.prefix(14).joined(separator: "\n") + "\n"
        FileHandle.standardError.write(Data(text.utf8))
    }
    override func stop(_ sender: Any?) {
        Self.note("NSApplication.stop")
        super.stop(sender)
    }
    override func stopModal() {
        Self.note("stopModal")
        super.stopModal()
    }
    override func stopModal(withCode returnCode: NSApplication.ModalResponse) {
        Self.note("stopModal(withCode:)")
        super.stopModal(withCode: returnCode)
    }
    override func abortModal() {
        Self.note("abortModal")
        super.abortModal()
    }
}

/// The pack IDs a stand-in for the helper's acquire was asked for, from any thread.
final class Tally: @unchecked Sendable {
    private let lock = NSLock()
    private var items = [String]()
    func add(_ item: String) {
        lock.lock()
        items.append(item)
        lock.unlock()
    }
    var all: [String] {
        lock.lock()
        defer { lock.unlock() }
        return items
    }
}

/// Stands in for Launch Services in the checks of the art for unlisted file types: the app that opens a file, by the
/// file's path or else its extension, and the ArtCraft app an app is. The watcher's queue reads it too.
final class OpenerTable: @unchecked Sendable {
    private let lock = NSLock()
    private var byExtension = [String: URL](), byFile = [String: URL](), crafts = [String: String]()
    func open(_ ext: String, with app: URL) {
        lock.lock()
        byExtension[ext] = app
        lock.unlock()
    }
    /// A choice of one file's own, as with Get Info's Open with. Nil takes it away.
    func open(_ file: URL, with app: URL?) {
        lock.lock()
        byFile[file.path] = app
        lock.unlock()
    }
    func name(_ app: URL, _ craft: String) {
        lock.lock()
        crafts[app.path] = craft
        lock.unlock()
    }
    func opener(_ file: URL) -> URL? {
        lock.lock()
        defer { lock.unlock() }
        return byFile[file.path] ?? byExtension[file.pathExtension.lowercased()]
    }
    func craft(_ app: URL) -> String? {
        lock.lock()
        defer { lock.unlock() }
        return crafts[app.path]
    }
}

/// Answers the file panel and the alerts of the apps in this process while it is installed: NSOpenPanel's runModal and
/// URLs and NSAlert's runModal are replaced, and put back by `remove`. No check in this process can run a modal session,
/// and the file panel and confirmations of Apply file icons… and Restore file icons… are modal. Each panel's allowed types
/// and each alert are kept. Used on the main thread only.
enum ModalStub {
    static var urls = [URL]()
    static var response = NSApplication.ModalResponse.cancel
    /// Where the panel that saves a file puts it, or nil when it is cancelled.
    static var saveTo: URL?
    static var panels = [[UTType]]()
    static var alerts = [(title: String, info: String, buttons: [String])]()
    /// The title of the button to press, from the alert's title and buttons; nil presses the last one.
    static var answer: (String, [String]) -> String? = { _, _ in nil }
    private static var replaced = [(cls: AnyClass, selector: Selector, original: IMP)]()
    static func install() {
        guard replaced.isEmpty else { return }
        let run: @convention(block) (AnyObject) -> Int = { object in
            if let panel = object as? NSSavePanel { ModalStub.panels.append(panel.allowedContentTypes) }
            return ModalStub.response.rawValue
        }
        let chosen: @convention(block) (AnyObject) -> NSArray = { _ in ModalStub.urls.map { $0 as NSURL } as NSArray }
        let one: @convention(block) (AnyObject) -> NSURL? = { _ in ModalStub.urls.first.map { $0 as NSURL } }
        let alert: @convention(block) (AnyObject) -> Int = { object in
            let first = NSApplication.ModalResponse.alertFirstButtonReturn.rawValue
            guard let alert = object as? NSAlert else { return first }
            let buttons = alert.buttons.map(\.title)
            ModalStub.alerts.append((alert.messageText, alert.informativeText, buttons))
            let pick = ModalStub.answer(alert.messageText, buttons).flatMap { buttons.firstIndex(of: $0) } ?? max(0, buttons.count - 1)
            return first + pick
        }
        var targets = [(cls: AnyClass, selector: Selector, block: AnyObject)]()
        var panelClasses: [AnyClass] = [NSOpenPanel.self]
        if let actual = object_getClass(NSOpenPanel()), actual !== NSOpenPanel.self { panelClasses.append(actual) }
        for cls in panelClasses {
            targets.append((cls, #selector(NSSavePanel.runModal), unsafeBitCast(run, to: AnyObject.self)))
            targets.append((cls, #selector(getter: NSOpenPanel.urls), unsafeBitCast(chosen, to: AnyObject.self)))
            targets.append((cls, #selector(getter: NSSavePanel.url), unsafeBitCast(one, to: AnyObject.self)))
        }
        // The panel that saves a ZIP. NSOpenPanel is a kind of it, with the answers above.
        let saves: @convention(block) (AnyObject) -> Int = { _ in
            (ModalStub.saveTo == nil ? NSApplication.ModalResponse.cancel : .OK).rawValue
        }
        let place: @convention(block) (AnyObject) -> NSURL? = { _ in ModalStub.saveTo.map { $0 as NSURL } }
        var saveClasses: [AnyClass] = [NSSavePanel.self]
        if let actual = object_getClass(NSSavePanel()), actual !== NSSavePanel.self { saveClasses.append(actual) }
        for cls in saveClasses {
            targets.append((cls, #selector(NSSavePanel.runModal), unsafeBitCast(saves, to: AnyObject.self)))
            targets.append((cls, #selector(getter: NSSavePanel.url), unsafeBitCast(place, to: AnyObject.self)))
        }
        var alertClasses: [AnyClass] = [NSAlert.self]
        if let actual = object_getClass(NSAlert()), actual !== NSAlert.self { alertClasses.append(actual) }
        for cls in alertClasses { targets.append((cls, #selector(NSAlert.runModal), unsafeBitCast(alert, to: AnyObject.self))) }
        // Every original first: a subclass that inherits a method would otherwise record the replacement as its original.
        let methods = targets.compactMap { target in
            class_getInstanceMethod(target.cls, target.selector).map { (target, $0, method_getImplementation($0)) }
        }
        for (target, method, original) in methods {
            class_replaceMethod(target.cls, target.selector, imp_implementationWithBlock(target.block), method_getTypeEncoding(method))
            replaced.append((target.cls, target.selector, original))
        }
    }
    static func remove() {
        for item in replaced.reversed() {
            if let method = class_getInstanceMethod(item.cls, item.selector) { method_setImplementation(method, item.original) }
        }
        replaced = []
    }
}

/// The largest footprint a sampler thread saw, and whether it should go on sampling.
final class FootprintPeak: @unchecked Sendable {
    private let lock = NSLock()
    private var highest: Int64
    private var going = true
    init(_ start: Int64) { highest = start }
    var running: Bool {
        get {
            lock.lock()
            defer { lock.unlock() }
            return going
        }
        set {
            lock.lock()
            going = newValue
            lock.unlock()
        }
    }
    func note(_ value: Int64) {
        lock.lock()
        highest = max(highest, value)
        lock.unlock()
    }
    var peak: Int64 {
        lock.lock()
        defer { lock.unlock() }
        return highest
    }
}

/// Hands an object that guards its own state to another thread.
struct Unchecked<T>: @unchecked Sendable {
    let value: T
    init(_ value: T) { self.value = value }
}

/// Answers the app's modal alerts from a timer, as a person would. `answer` gets each alert's text and buttons and
/// returns the button to press, or nil to leave the alert open for now. Every alert it sees is kept in `seen`.
final class AlertDriver: NSObject {
    struct Alert {
        let text: String
        let buttons: [String]
    }
    private(set) var seen = [Alert]()
    private let answer: (Alert) -> String?
    private var timer: Timer?
    private weak var current: NSWindow?
    private weak var answered: NSWindow?
    init(_ answer: @escaping (Alert) -> String?) {
        self.answer = answer
        super.init()
        let timer = Timer(timeInterval: 0.05, target: self, selector: #selector(tick), userInfo: nil, repeats: true)
        // Common modes include the one a modal alert runs in.
        RunLoop.main.add(timer, forMode: .common)
        self.timer = timer
    }
    func stop() {
        timer?.invalidate()
        timer = nil
    }
    @objc private func tick() {
        guard let window = NSApp.modalWindow, window !== answered, let content = window.contentView else { return }
        var texts = [String](), buttons = [NSButton]()
        func walk(_ view: NSView) {
            if let button = view as? NSButton {
                if !button.title.isEmpty { buttons.append(button) }
            } else if let field = view as? NSTextField {
                texts.append(field.stringValue)
            } else if let text = view as? NSTextView {
                texts.append(text.string)
            }
            view.subviews.forEach(walk)
        }
        walk(content)
        let alert = Alert(text: texts.joined(separator: "\n"), buttons: buttons.map(\.title))
        if window !== current {
            current = window
            seen.append(alert)
        }
        guard let pick = answer(alert), let button = buttons.first(where: { $0.title == pick }) else { return }
        answered = window
        button.performClick(nil)
    }
}

extension Artwork {
    fileprivate static func pngWide(_ image: NSImage) throws -> Data {
        guard let tiff = image.tiffRepresentation, let rep = NSBitmapImageRep(data: tiff),
            let data = rep.representation(using: .png, properties: [:])
        else { throw Problem("Could not capture the test window.") }
        return data
    }
}

/// A release source for the checks. What it answers can change between asks.
final class FakeReleases: ReleaseSource {
    var latestTag = "9.1.0", sumsByFile: [String: String] = [:], notesByTag: [(String, String)] = []
    var image = Data("disk image".utf8), delay: UInt64 = 0, failDownload: Error?
    /// How long a question for the latest release takes, whether it fails, and how many there were.
    var latestDelay: UInt64 = 0, failLatest: Error?, asked = 0
    var releasesPage: URL { URL(string: "https://example.invalid/releases")! }
    func latest() async throws -> ReleaseVersion {
        asked += 1
        if latestDelay > 0 { try await Task.sleep(nanoseconds: latestDelay) }
        if let failLatest { throw failLatest }
        return ReleaseVersion(latestTag)!
    }
    func checksum(_ version: ReleaseVersion, of file: String) async throws -> String? { sumsByFile[file] }
    func notes(after: ReleaseVersion, upTo: ReleaseVersion) async throws -> [ReleaseNote] {
        notesByTag.compactMap { tag, html in
            ReleaseVersion(tag).flatMap { v in
                v > after && v <= upTo ? ReleaseNote(version: v, blocks: ReleaseNotes.hereFirst(ReleaseNotes.whatsNew(ReleaseNotes.read(html)), here: "mac")) : nil
            }
        }.sorted { $0.version > $1.version }
    }
    func download(_ update: AppUpdate, to destination: URL, progress: @escaping (Int64, Int64) -> Void) async throws {
        progress(0, Int64(image.count))
        if delay > 0 { try await Task.sleep(nanoseconds: delay) }
        if let failDownload { throw failDownload }
        try image.write(to: destination)
        progress(Int64(image.count), Int64(image.count))
    }
}
