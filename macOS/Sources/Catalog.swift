import AppKit
import CryptoKit

struct Problem: LocalizedError {
    let errorDescription: String?
    init(_ message: String) { errorDescription = message }
}

let fm = FileManager.default
func digest(_ data: Data) -> String { SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined() }
/// A file of BetterIcon's own data that is there and cannot be read: cut short, emptied or changed by something else.
/// Nothing writes over it. The app offers at its start to go on with a new one, and keeps it under another name.
struct DamagedFile: LocalizedError {
    let url: URL
    let cause: Error
    var errorDescription: String? {
        "The file \(url.lastPathComponent) is damaged. Quit BetterIcon if it is open, then open it: it offers to start with a new file and keeps the damaged one."
    }
}
func saved<T: Decodable>(_ type: T.Type, at url: URL, fallback: T) throws -> T {
    guard fm.fileExists(atPath: url.path) else { return fallback }
    do { return try JSONDecoder().decode(type, from: Data(contentsOf: url)) } catch { throw DamagedFile(url: url, cause: error) }
}
func save<T: Encodable>(_ value: T, at url: URL) throws {
    try fm.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
    let encoder = JSONEncoder()
    encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
    try encoder.encode(value).write(to: url, options: .atomic)
}
/// Put a new file in the place of a damaged one, which stays beside it under another name, such as
/// preferences.damaged.json: that name. When the new file cannot be written, the damaged one goes back to its place.
func replaceDamaged<T: Encodable>(_ url: URL, with value: T) throws -> String {
    let folder = url.deletingLastPathComponent(), stem = url.deletingPathExtension().lastPathComponent + ".damaged"
    var kept = folder.appendingPathComponent(stem + "." + url.pathExtension)
    var n = 2
    while fm.fileExists(atPath: kept.path) {
        kept = folder.appendingPathComponent(stem + "-\(n)." + url.pathExtension)
        n += 1
    }
    try fm.moveItem(at: url, to: kept)
    do { try save(value, at: url) } catch {
        try? fm.moveItem(at: kept, to: url)
        throw error
    }
    return kept.lastPathComponent
}
/// The files in one of BetterIcon's folders that are not its own: what was set aside there because it was damaged, by
/// BetterIcon as above or by hand under any name. While macOS saves a file of BetterIcon's, the new one is beside it for a
/// moment, as in library.json.sb-2ebc1421-2ufmHJ.
func setAside(in folder: URL, own: Set<String>) -> [URL] {
    let names = ((try? fm.contentsOfDirectory(atPath: folder.path)) ?? []).filter { name in
        !name.hasPrefix(".") && !own.contains { name == $0 || name.hasPrefix($0 + ".sb-") }
    }
    return names.map { folder.appendingPathComponent($0) }.filter {
        var st = stat()
        return lstat($0.path, &st) == 0 && st.st_mode & S_IFMT == S_IFREG
    }
}

enum Craft {
    /// BetterIcon's own entry for each app: Catalog/ArtCraftApps.json in the resources, the one list every platform's
    /// build carries, and the one a newer copy on main adds apps to (`useKnown`).
    static let own: [[String: Any]] = {
        let list = Bundle.main.resourceURL.map { Lists.appEntries($0.appendingPathComponent("Catalog/ArtCraftApps.json")) } ?? []
        guard !list.isEmpty, list.count <= 256 else {
            fatalError("The list of ArtCraft apps (Catalog/ArtCraftApps.json) is missing or damaged.")
        }
        return list
    }()
    /// The apps BetterIcon gives icons to, by the names lists show: the apps of ArtCraft Launcher's catalog, ArtCraft
    /// Launcher itself, and FontCraft, which is no ArtCraft app but which BetterIcon also knows: the names of its list,
    /// sorted. `use` adds the further apps ArtCraft Launcher's own catalog and main's list name. An app's key is its name
    /// without spaces, as packs, records and preferences name it.
    static let builtin = own.compactMap { $0["Name"] as? String }.sorted()
    /// The most further apps BetterIcon takes.
    static let moreApps = 64
    private struct App {
        let key: String, name: String
        /// A file of the app's art or an app named for it: the name's words with any spaces, underscores or hyphens
        /// between them, then nothing or a separator and more, in any case.
        let art: NSRegularExpression
        /// The name, without its extension, of FileTypes art that draws every file type the app opens, listed or not:
        /// ignoring case, ^<App>[ _.-]files$. It is the pack helper's rule (craftApp.files in Shared/packstore/catalog.go).
        /// The space is a literal ASCII space: \s would also match the Unicode spaces the helper refuses.
        let files: NSRegularExpression
    }
    private static let lock = NSLock()
    private static var apps = make(builtin)
    private static var further: [String] = []
    /// The most apps beyond ArtCraft's that BetterIcon takes.
    static let moreCustom = 64
    /// The names the user added apps under, as last told (`useCustom`), and the apps among them, each with its key, in
    /// that order. They are apart from ArtCraft's apps: `names` has none of them.
    private static var wanted: [String] = []
    private static var added: [(key: String, name: String)] = []
    /// Where the added apps outside the folders BetterIcon looks in are: their bundles' paths, as last told.
    private static var places: [String] = []
    private static var customizing = false
    /// The apps among these names: a name that can be no app's, one whose key an ArtCraft app or an earlier name has, and
    /// any past the 64th is left out, as the pack helper leaves them out (useCustom in Shared/packstore/catalog.go).
    private static func pick(_ names: [String], beside apps: [App]) -> [(key: String, name: String)] {
        var taken = Set(apps.map { $0.key.lowercased() })
        var chosen: [(key: String, name: String)] = []
        for name in names where chosen.count < moreCustom {
            guard let key = customKey(name), taken.insert(key).inserted else { continue }
            chosen.append((key, name))
        }
        return chosen
    }
    /// The key of an app beyond ArtCraft's, by its name: the name's ASCII letters and digits in lower case, with "app" in
    /// front of a digit, since a key starts with a letter (7-Zip is app7zip). Lower case, so that Blender and a pack's
    /// blender.png name one app. Nil for a name that can be no app's: an empty one, one longer than 64 UTF-16 units, with
    /// a space at either end or a control character, or whose letters and digits are no key (none, or more than 40).
    /// The pack helper and Windows have the same rule (customKey in Shared/packstore/catalog.go, ArtCraftApps.CustomKey).
    static func customKey(_ name: String) -> String? {
        guard !name.isEmpty, name.utf16.count <= 64, name.trimmingCharacters(in: .whitespacesAndNewlines) == name else {
            return nil
        }
        var key = String.UnicodeScalarView()
        for scalar in name.unicodeScalars {
            if scalar.properties.generalCategory == .control { return nil }
            switch scalar.value {
            case 65...90: key.append(Unicode.Scalar(UInt8(scalar.value + 32)))
            case 97...122, 48...57: key.append(scalar)
            default: break
            }
        }
        if let first = key.first, first.value <= 57 { key.insert(contentsOf: "app".unicodeScalars, at: key.startIndex) }
        return (1...40).contains(key.count) ? String(key) : nil
    }
    /// Sets the apps the user added, by the names they were added under, and where those outside the folders BetterIcon
    /// looks in are. Returns whether the apps or their places changed.
    @discardableResult static func useCustom(_ names: [String], places given: [String] = []) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        wanted = names
        let chosen = pick(names, beside: apps)
        let moved = given != places
        places = given
        guard chosen.map(\.name) != added.map(\.name) else { return moved }
        added = chosen
        return true
    }
    /// The added apps that are outside the folders BetterIcon looks in, as discovery finds them: the bundles kept for
    /// apps that are added now. One that is gone, or is no added app's, is no app (AppCatalog.discover).
    static var placed: [URL] {
        lock.lock()
        defer { lock.unlock() }
        let keys = Set(added.map(\.key))
        return places.map { URL(fileURLWithPath: $0).standardizedFileURL }
            .filter { customKey($0.deletingPathExtension().lastPathComponent).map(keys.contains) == true }
    }
    /// Whether the setting for icons beyond ArtCraft is on, as useKnown last found it. The pack helper is told, and then
    /// counts expanded packs among the new ones.
    static var beyondOn: Bool {
        lock.lock()
        defer { lock.unlock() }
        return customizing
    }
    /// The apps the user added, in the order they were added: each key with the name it was added under.
    static var custom: [(key: String, name: String)] {
        lock.lock()
        defer { lock.unlock() }
        return added
    }
    static func isCustom(_ key: String) -> Bool { custom.contains { $0.key == key } }
    /// The key of the added app a name names, or nil: by the whole name, so "PhotoCraft with Roodini" is an app of its own
    /// once it is added and Blender 4 is not Blender.
    static func customMatch(_ name: String) -> String? {
        let apps = custom
        guard !apps.isEmpty, let key = customKey(name) else { return nil }
        return apps.contains { $0.key == key } ? key : nil
    }
    /// The key an app beyond ArtCraft's has by its name, whether or not it is added here, as a pack names its art for it.
    /// Nil for a name that can be no such app's, and for one whose key an ArtCraft app has.
    static func beyondKey(_ name: String) -> String? {
        guard let key = customKey(name), !current.contains(where: { $0.key.lowercased() == key }) else { return nil }
        return key
    }
    /// Whether a name is an uninstaller's, a setup program's or a help file's, which BetterIcon offers as no app.
    static func excludes(_ name: String) -> Bool {
        name.range(of: excluded, options: [.regularExpression, .caseInsensitive]) != nil
    }
    /// Whether this is the key of an app beyond ArtCraft's, added or not.
    static func isBeyondKey(_ key: String) -> Bool { beyondKey(key) == key }
    /// The app beyond ArtCraft's whose art for all of its files a FileTypes file name (without its extension) names: the
    /// app's name, one ASCII space, underscore, dot or hyphen, then "files", in any case, as the pack helper reads it.
    static func beyondFilesApp(_ stem: String) -> String? {
        guard stem.range(of: #"^.+[ _.\-]files$"#, options: [.regularExpression, .caseInsensitive]) != nil else { return nil }
        return beyondKey(String(String.UnicodeScalarView(stem.unicodeScalars.dropLast(6))))
    }
    private static func make(_ names: [String]) -> [App] {
        names.map { name in
            let words = name.split(separator: " ").map { NSRegularExpression.escapedPattern(for: String($0)) }
            return App(
                key: name.replacingOccurrences(of: " ", with: ""), name: name,
                art: try! NSRegularExpression(
                    pattern: "^" + words.joined(separator: "[\\s_-]*") + "(?:[\\s_.-].*)?$", options: .caseInsensitive),
                files: try! NSRegularExpression(
                    pattern: "^" + words.joined(separator: "[ _-]*") + "[ _.-]files$", options: .caseInsensitive))
        }
    }
    private static var current: [App] {
        lock.lock()
        defer { lock.unlock() }
        return apps
    }
    /// The apps' keys, built-in ones first.
    static var names: [String] { current.map(\.key) }
    /// The names of the further apps, for the pack helper (BETTERICON_APPS).
    static var furtherNames: [String] {
        lock.lock()
        defer { lock.unlock() }
        return further
    }
    private static let excluded = #"(?:^|[\W_])(uninstall|uninstaller|remove|setup|help|documentation)(?:[\W_]|$)"#
    /// Sets the apps: the built-in ones, then each further name, as ArtCraft Launcher's catalog names them. A name of the
    /// wrong form, one without "Craft", one with an excluded word and one that is already an app, ignoring case and
    /// spaces, is left out, as is any name past the 64th. The form is up to four words of ASCII letters and digits, the
    /// first starting with a letter, as ArtCraft names its apps; the pack helper checks the same. Returns whether the
    /// apps changed.
    @discardableResult static func use(_ names: [String]) -> Bool {
        var seen = Set(builtin.map { $0.replacingOccurrences(of: " ", with: "").lowercased() })
        var chosen: [String] = []
        for name in names where chosen.count < moreApps && name.utf8.count <= 40 && name.contains("Craft") {
            let key = name.replacingOccurrences(of: " ", with: "").lowercased()
            guard name.range(of: #"^[A-Za-z][A-Za-z0-9]*(?: [A-Za-z0-9]+){0,3}$"#, options: .regularExpression) != nil,
                name.range(of: excluded, options: [.regularExpression, .caseInsensitive]) == nil, seen.insert(key).inserted
            else { continue }
            chosen.append(name)
        }
        lock.lock()
        defer { lock.unlock() }
        guard chosen != further else { return false }
        further = chosen
        apps = make(builtin + chosen)
        // An ArtCraft app that is new may have taken an added app's place.
        added = pick(wanted, beside: apps)
        return true
    }
    /// Each app's own bundle ID in the lists, by ArtCraft Launcher's ID of the app: BetterIcon's own entry first, then the
    /// published one. "" where the entry gives none.
    private static var bundleIDs = ids([own])
    private static func ids(_ lists: [[[String: Any]]]) -> [String: String] {
        var found: [String: String] = [:]
        for list in lists {
            for entry in list {
                guard let id = entry["Id"] as? String, id.range(of: #"^[a-z0-9][a-z0-9._-]{0,63}$"#, options: .regularExpression) != nil,
                    found[id] == nil
                else { continue }
                let given = entry["MacBundleId"] as? String ?? ""
                found[id] = given.utf8.count <= 255 && given.range(of: #"^[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$"#, options: .regularExpression) != nil ? given : ""
            }
        }
        return found
    }
    /// The bundle IDs a developer build of an app may carry: ArtCraft's own, ai.storyteller.<id>.nightly, and the app's own
    /// bundle ID from the lists with .nightly, which an app ArtCraft does not make carries.
    static func nightlyBundleIDs(_ id: String) -> [String] {
        lock.lock()
        defer { lock.unlock() }
        let artcraft = "ai.storyteller.\(id).nightly"
        guard let given = bundleIDs[id], !given.isEmpty, (given + ".nightly").lowercased() != artcraft.lowercased() else { return [artcraft] }
        return [artcraft, given + ".nightly"]
    }
    /// Sets the apps beyond BetterIcon's own: those of ArtCraft Launcher's catalog on this computer, then those of main's
    /// list as the pack helper last kept it in the state folder, which is how a new ArtCraft app arrives without a new
    /// BetterIcon, and the apps the user added. Returns whether they changed.
    @discardableResult static func useKnown(state: URL, catalog: URL?) -> Bool {
        let published = Lists.appEntries(Lists.folder(state).appendingPathComponent("ArtCraftApps.json"))
        let found = ids([own, published])
        lock.lock()
        bundleIDs = found
        lock.unlock()
        let known = use(ArtCraftCatalog.names(catalog) + published.compactMap { $0["Name"] as? String })
        // The apps the user added beyond ArtCraft's count while the setting for them is on. Both are kept beside the
        // preferences, where an earlier version leaves them.
        let choices = Choices.load(state), on = choices?.beyondArtCraft == true
        lock.lock()
        customizing = on
        lock.unlock()
        let more = useCustom(on ? choices?.customApps ?? [] : [], places: on ? choices?.customAppPlaces ?? [] : [])
        return known || more
    }
    /// The key of the app a name names, or nil. When two apps' names match, as a name of one word would within a longer
    /// one, the longer name wins.
    static func canonical(_ name: String) -> String? {
        if name.range(of: excluded, options: [.regularExpression, .caseInsensitive]) != nil {
            return nil
        }
        let range = NSRange(name.startIndex..., in: name)
        return current.filter { $0.art.firstMatch(in: name, range: range) != nil }.max { $0.key.count < $1.key.count }?.key
    }
    /// The app whose art for all of its files a FileTypes file name (without its extension) names explicitly, such as
    /// PhotoCraft-files, or nil. Only such art also draws the file types outside BetterIcon's list: art named for a
    /// format, such as PhotoCraft-PSD, stays with the app's listed formats.
    static func allFilesApp(_ stem: String) -> String? {
        let range = NSRange(stem.startIndex..., in: stem)
        return current.filter { $0.files.firstMatch(in: stem, range: range) != nil }.max { $0.key.count < $1.key.count }?.key
    }
    /// How lists name an app, such as ArtCraft Launcher and Craft Anything with their space. An added app goes by the
    /// name it was added under.
    static func displayName(_ craft: String) -> String {
        lock.lock()
        defer { lock.unlock() }
        return apps.first { $0.key == craft }?.name ?? added.first { $0.key == craft }?.name ?? craft
    }
}

/// The lists of apps and file types: BetterIcon's own, in its resources, and main's at the last refresh or update check,
/// which the pack helper keeps in its state folder (`folder`). BetterIcon adds what its own lists lack, so an app or a file
/// type ArtCraft brings out needs an entry on main and no new BetterIcon. Every app takes the same entries.
enum Lists {
    static let largest = 1024 * 1024
    static let moreFormats = 256
    /// Where the pack helper keeps main's lists: its state folder, published.
    static func folder(_ state: URL) -> URL { state.appendingPathComponent("pack-cache/published", isDirectory: true) }
    /// The entries of a list: a JSON array of objects, in a file of its own of at most 1 MB. None for anything else.
    static func entries(_ url: URL) -> [[String: Any]] {
        guard let values = try? url.resourceValues(forKeys: [.isRegularFileKey, .isSymbolicLinkKey, .fileSizeKey]),
            values.isRegularFile == true, values.isSymbolicLink != true, (values.fileSize ?? .max) <= largest,
            let data = try? Data(contentsOf: url),
            let list = (try? JSONSerialization.jsonObject(with: data)) as? [Any], !list.isEmpty, list.count <= 4096
        else { return [] }
        let objects = list.compactMap { $0 as? [String: Any] }
        return objects.count == list.count ? objects : []
    }
    /// The entries of a list of apps whose name has the form of an app's.
    static func appEntries(_ url: URL) -> [[String: Any]] {
        entries(url).filter { entry in
            guard let name = entry["Name"] as? String else { return false }
            return name.utf8.count <= 40 && name.range(of: #"^[A-Za-z][A-Za-z0-9]*(?: [A-Za-z0-9]+){0,3}$"#, options: .regularExpression) != nil
        }
    }
    /// File types a system runs, installs or follows when one is opened. A published list never adds one: a pack's art on
    /// such a file would make it look like a document.
    static let blocked = Set(
        (".exe .com .scr .pif .cpl .msi .msp .msc .bat .cmd .ps1 .psm1 .psd1 .vbs .vbe .js .jse .wsf .wsh .hta .reg .inf .lnk .url "
            + ".appref-ms .application .gadget .jar .dll .sys .ocx .drv .efi .appx .appxbundle .msix .msixbundle .app .command .tool "
            + ".pkg .mpkg .dmg .workflow .scpt .scptd .applescript .terminal .kext .plugin .prefpane .webloc .inetloc .fileloc .sh "
            + ".bash .zsh .csh .ksh .fish .desktop .run .appimage .flatpakref .flatpakrepo .snap .deb .rpm .service .py .pyw .pl .rb")
            .split(separator: " ").map(String.init))
    /// The file types of a published list that BetterIcon takes, in its order, up to 256: one it does not list yet and that
    /// no system runs, for an app it knows, with file classes of an ArtCraft app's own and a fallback it already lists. An
    /// entry for a listed file type is ignored whole, so nothing of BetterIcon's own changes.
    static func further(_ own: [ProjectFormat], _ entries: [[String: Any]]) -> [ProjectFormat] {
        var seen = Set(own.flatMap { $0.extensions.map { $0.lowercased() } })
        let known = Set(Craft.names)
        func allowed(_ key: String) -> Bool {
            key.range(of: #"^\.[a-z0-9][a-z0-9_+-]{0,23}$"#, options: .regularExpression) != nil && !blocked.contains(key) && !seen.contains(key)
        }
        func owned(_ name: String) -> Bool {
            name.range(of: #"^[A-Za-z0-9][A-Za-z0-9._-]{0,79}$"#, options: .regularExpression) != nil && name.lowercased().contains("craft")
        }
        var taken: [ProjectFormat] = []
        for entry in entries where taken.count < moreFormats {
            func value(_ name: String) -> Any? { entry[name] is NSNull ? nil : entry[name] }
            guard let key = value("Key") as? String, allowed(key), let app = value("Application") as? String, known.contains(app),
                let ids = (value("ProgIds") ?? [String]()) as? [String], let aliases = (value("Aliases") ?? [String]()) as? [String],
                let shared = (value("Shared") ?? [String: String]()) as? [String: String],
                ids.count <= 16, aliases.count <= 16, shared.count <= 16, ids.allSatisfy(owned),
                shared.allSatisfy({ owned($0.key) && known.contains($0.value) })
            else { continue }
            let fallback = value("Fallback")
            if let fallback {
                guard let text = fallback as? String, seen.contains(text.lowercased()) else { continue }
            }
            guard Set(aliases).count == aliases.count, !aliases.contains(key), aliases.allSatisfy(allowed) else { continue }
            seen.insert(key)
            aliases.forEach { seen.insert($0) }
            taken.append(ProjectFormat(Key: key, Application: app, Aliases: aliases, Fallback: fallback as? String))
        }
        return taken
    }
}

/// ArtCraft Launcher keeps its signed catalog of ArtCraft's apps in its cache folder, as JSON that holds the catalog's
/// TOML text. BetterIcon reads only the apps' names from it.
enum ArtCraftCatalog {
    static let largest = 8 * 1024 * 1024
    static func defaultURL() -> URL? {
        fm.urls(for: .cachesDirectory, in: .userDomainMask).first?.appendingPathComponent("ArtCraft Launcher/launcher-catalog.json")
    }
    /// The name of each app in the catalog's TOML, in its order: the name key of each [[apps]] table, a plain string.
    /// Keys of the app's own tables, such as [apps.releases.stable], are not the app's.
    static func appNames(_ text: String) -> [String] {
        var names: [String] = [], current: String?, inside = false
        for raw in text.split(separator: "\n", omittingEmptySubsequences: false).prefix(200_000) {
            let line = raw.trimmingCharacters(in: .whitespaces)
            if line.hasPrefix("[") {
                if let current { names.append(current) }
                current = nil
                inside = line == "[[apps]]"
                continue
            }
            guard inside, current == nil,
                let match = line.range(of: #"^name\s*=\s*"[^"\\]*"\s*(?:#.*)?$"#, options: .regularExpression)
            else { continue }
            let found = line[match]
            if let open = found.firstIndex(of: "\""), let close = found[found.index(after: open)...].firstIndex(of: "\"") {
                current = String(found[found.index(after: open)..<close])
            }
        }
        if let current { names.append(current) }
        return names
    }
    /// The names of the apps in ArtCraft Launcher's catalog, or none when there is none. It is another program's file: it
    /// is opened without following a link or waiting on a pipe, and read no further than its limit, and whatever goes
    /// wrong with it gives no names. Craft.use checks each name.
    static func names(_ url: URL?) -> [String] {
        guard let url else { return [] }
        let descriptor = Darwin.open(url.path, O_RDONLY | O_NOFOLLOW | O_NONBLOCK | O_CLOEXEC)
        guard descriptor >= 0 else { return [] }
        let file = FileHandle(fileDescriptor: descriptor, closeOnDealloc: true)
        var status = stat()
        guard fstat(descriptor, &status) == 0, (status.st_mode & S_IFMT) == S_IFREG, Int(status.st_size) <= largest,
            let data = try? file.read(upToCount: largest + 1), data.count <= largest,
            let document = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any],
            let text = document["catalog"] as? String
        else { return [] }
        return appNames(text)
    }
}

enum Scope: String, Codable { case personal, shared }
struct AppEntry: Hashable {
    let name: String
    let craft: String
    let url: URL
    let launchURL: URL
    let bundleID: String
    let scope: Scope
    var isDocument = false
    var isAlias: Bool { url != launchURL }
    var usesFileFork: Bool { isDocument || isAlias }
}

struct AppCatalog {
    let locations: [(URL, Scope)]
    let includeSystemReferences: Bool
    /// ArtCraft Launcher's folder of developer builds. An app inside it is never an entry, also while it runs or sits in
    /// the Dock: the Launcher shows it as a developer build, and Apply and Restore leave it alone.
    let developerBuilds: URL?
    init(locations: [(URL, Scope)]? = nil, developerBuilds: URL? = nil) {
        self.developerBuilds = developerBuilds
        includeSystemReferences = locations == nil
        self.locations =
            locations ?? [
                (fm.homeDirectoryForCurrentUser.appendingPathComponent("Applications"), .personal),
                (fm.homeDirectoryForCurrentUser.appendingPathComponent("Desktop"), .personal),
                (URL(fileURLWithPath: "/Applications"), .shared),
            ]
    }
    private func entry(_ item: URL, scope: Scope) -> AppEntry? {
        guard let values = try? item.resourceValues(forKeys: [.isAliasFileKey, .isSymbolicLinkKey]),
            values.isSymbolicLink != true
        else { return nil }
        let url = item.standardizedFileURL
        let target: URL
        if values.isAliasFile == true {
            guard let resolved = try? URL(resolvingAliasFileAt: url, options: [.withoutUI, .withoutMounting]),
                resolved.pathExtension.lowercased() == "app"
            else { return nil }
            target = resolved.standardizedFileURL
        } else {
            guard item.pathExtension.lowercased() == "app" else { return nil }
            target = url
        }
        let basename = url.deletingPathExtension().lastPathComponent
        guard let found = Self.identify(target), !DeveloperBuilds.holds(target, root: developerBuilds) else { return nil }
        return AppEntry(name: basename, craft: found.craft, url: url, launchURL: target, bundleID: found.bundleID, scope: scope)
    }
    /// The ArtCraft app an app bundle is, and its bundle ID: by a Storyteller bundle ID, or else by the bundle's name.
    /// The bundle needs a bundle ID and its main executable.
    static func identify(_ bundle: URL) -> (craft: String, bundleID: String)? {
        // Read from the files. Bundle keeps what it read first for the life of the process, so a copy looked at before
        // its Info.plist arrived would never be recognized.
        guard let info = bundleInfo(bundle), let id = info["CFBundleIdentifier"] as? String, !id.isEmpty,
            let exe = executable(bundle, info), fm.isExecutableFile(atPath: exe.path)
        else { return nil }
        let name = bundle.deletingPathExtension().lastPathComponent
        // An app the user added is itself by its whole name, before ArtCraft's own rule: "PhotoCraft with Roodini" is
        // then no copy of PhotoCraft.
        if let added = Craft.customMatch(name) { return (added, id) }
        let official =
            id.lowercased().hasPrefix("ai.storyteller.")
            ? Craft.canonical(String(id.dropFirst("ai.storyteller.".count))) : nil
        guard let craft = official ?? Craft.canonical(name) else {
            return nil
        }
        return (craft, id)
    }
    /// Whether an app bundle can be an app of BetterIcon's: it has a bundle ID and its main executable.
    static func startable(_ bundle: URL) -> Bool {
        guard bundle.pathExtension.lowercased() == "app", let info = bundleInfo(bundle),
            let id = info["CFBundleIdentifier"] as? String, !id.isEmpty, let exe = executable(bundle, info)
        else { return false }
        return fm.isExecutableFile(atPath: exe.path)
    }
    /// Whether the folders discovery looks in hold this item: directly, where discovery reads only the top level.
    func holds(_ item: URL, extraFolders: [URL] = []) -> Bool {
        let path = item.standardizedFileURL.path
        return roots(extraFolders: extraFolders).contains { root in
            let base = root.url.standardizedFileURL.path
            guard path.hasPrefix(base + "/") else { return false }
            return !root.topLevel || !path.dropFirst(base.count + 1).contains("/")
        }
    }
    /// The apps in the folders discovery looks in whose names `wanted` takes: app bundles themselves, no aliases and no
    /// links, and none of ArtCraft Launcher's developer builds. Only a wanted app's Info.plist is read.
    func bundles(extraFolders: [URL] = [], named wanted: (String) -> Bool) -> [URL] {
        var found = [URL]()
        let keys: [URLResourceKey] = [.isAliasFileKey, .isSymbolicLinkKey]
        for root in roots(extraFolders: extraFolders) {
            var options: FileManager.DirectoryEnumerationOptions = [.skipsHiddenFiles, .skipsPackageDescendants]
            if root.topLevel { options.insert(.skipsSubdirectoryDescendants) }
            guard let walker = fm.enumerator(at: root.url, includingPropertiesForKeys: keys, options: options) else { continue }
            for case let item as URL in walker {
                let values = try? item.resourceValues(forKeys: Set(keys))
                if values?.isSymbolicLink == true {
                    walker.skipDescendants()
                    continue
                }
                guard item.pathExtension.lowercased() == "app" else { continue }
                walker.skipDescendants()
                let url = item.standardizedFileURL
                guard values?.isAliasFile != true, wanted(url.deletingPathExtension().lastPathComponent), Self.startable(url),
                    !DeveloperBuilds.holds(url, root: developerBuilds), !found.contains(url)
                else { continue }
                found.append(url)
            }
        }
        return found
    }
    /// An app bundle's Info.plist, read from the file.
    static func bundleInfo(_ bundle: URL) -> [String: Any]? {
        guard let data = try? Data(contentsOf: bundle.appendingPathComponent("Contents/Info.plist")) else { return nil }
        return (try? PropertyListSerialization.propertyList(from: data, options: [], format: nil)) as? [String: Any]
    }
    /// The main executable an app bundle's Info.plist names.
    static func executable(_ bundle: URL, _ info: [String: Any]) -> URL? {
        guard let name = info["CFBundleExecutable"] as? String, !name.isEmpty, !name.contains("/") else { return nil }
        return bundle.appendingPathComponent("Contents/MacOS/" + name)
    }
    /// Whether an .app folder is not whole yet, as while it is copied into place file by file: its Info.plist or its main
    /// executable is not there yet. A whole bundle of another app is not unfinished.
    func unfinished(at url: URL) -> Bool {
        var isFolder: ObjCBool = false
        guard url.pathExtension.lowercased() == "app", fm.fileExists(atPath: url.path, isDirectory: &isFolder),
            isFolder.boolValue
        else { return false }
        guard let info = Self.bundleInfo(url), let exe = Self.executable(url, info) else { return true }
        return !fm.isExecutableFile(atPath: exe.path)
    }
    /// The entry for one app outside a full discovery, such as a copy the folder watcher saw arrive.
    func app(at url: URL) -> AppEntry? {
        let path = url.standardizedFileURL.path
        let home = fm.homeDirectoryForCurrentUser.standardizedFileURL.path + "/"
        let scope =
            locations.first { path.hasPrefix($0.0.standardizedFileURL.path + "/") }?.1
            ?? (path.hasPrefix(home) ? .personal : .shared)
        return entry(url, scope: scope)
    }
    /// The folders discovery looks in. Discovery reads only the top level of the Desktop.
    func roots(extraFolders: [URL] = []) -> [(url: URL, topLevel: Bool)] {
        let desktop = fm.homeDirectoryForCurrentUser.appendingPathComponent("Desktop").path
        return locations.map { (url: $0.0, topLevel: includeSystemReferences && $0.0.path == desktop) }
            + extraFolders.map { (url: $0, topLevel: false) }
    }
    static func dockURLs(_ tiles: [[String: Any]]) -> [URL] {
        tiles.compactMap { tile in
            guard let data = tile["tile-data"] as? [String: Any], let file = data["file-data"] as? [String: Any],
                let string = file["_CFURLString"] as? String, let url = URL(string: string), url.isFileURL
            else { return nil }
            return url
        }
    }
    /// The apps the Launcher and the menu bar's launch menu show: one per app copy that opens. An alias, such as one on
    /// the Desktop, shares the entry of the app it opens when that app is listed too; the app itself is then the entry.
    /// Apply and Restore still work on every entry. The order is kept.
    static func launchEntries(_ apps: [AppEntry]) -> [AppEntry] {
        var best = [String: Int]()
        for (index, app) in apps.enumerated() {
            let key = app.launchURL.standardizedFileURL.path
            guard let held = best[key] else { best[key] = index; continue }
            let current = apps[held]
            func rank(_ entry: AppEntry) -> Int { (entry.isAlias ? 2 : 0) + (entry.scope == .shared ? 1 : 0) }
            if rank(app) < rank(current) { best[key] = index }
        }
        let kept = Set(best.values)
        return apps.enumerated().filter { kept.contains($0.offset) }.map(\.element)
    }
    func discover(extraFolders: [URL] = []) -> [AppEntry] {
        var entries = [String: AppEntry]()
        let home = fm.homeDirectoryForCurrentUser.standardizedFileURL.path + "/"
        let extra: [(URL, Scope)] = extraFolders.map {
            ($0, $0.standardizedFileURL.path.hasPrefix(home) ? .personal : .shared)
        }
        for (root, scope) in locations + extra {
            let keys: [URLResourceKey] = [.isAliasFileKey, .isDirectoryKey, .isPackageKey, .isSymbolicLinkKey]
            var options: FileManager.DirectoryEnumerationOptions = [.skipsHiddenFiles, .skipsPackageDescendants]
            if includeSystemReferences
                && root.path == fm.homeDirectoryForCurrentUser.appendingPathComponent("Desktop").path
            {
                options.insert(.skipsSubdirectoryDescendants)
            }
            guard let walker = fm.enumerator(at: root, includingPropertiesForKeys: keys, options: options) else {
                continue
            }
            for case let item as URL in walker {
                guard let values = try? item.resourceValues(forKeys: Set(keys)) else { continue }
                if values.isSymbolicLink == true {
                    walker.skipDescendants()
                    continue
                }
                let alias = values.isAliasFile == true
                guard alias || item.pathExtension.lowercased() == "app" else { continue }
                walker.skipDescendants()
                if let app = entry(item, scope: scope) { entries[app.url.path] = app }
            }
        }
        // The added apps the user chose in other folders, where they were chosen. One that was moved or deleted is none.
        for url in Craft.placed where entries[url.path] == nil {
            if let app = entry(url, scope: url.path.hasPrefix(home) ? .personal : .shared) { entries[app.url.path] = app }
        }
        if includeSystemReferences {
            let tiles =
                CFPreferencesCopyAppValue("persistent-apps" as CFString, "com.apple.dock" as CFString)
                as? [[String: Any]] ?? []
            let running = NSWorkspace.shared.runningApplications.compactMap(\.bundleURL)
            let aliased = entries.values.filter(\.isAlias).map(\.launchURL)
            for url in Self.dockURLs(tiles) + running + aliased {
                let url = url.standardizedFileURL
                if entries[url.path] != nil || url.path.contains("/AppTranslocation/") { continue }
                if let app = entry(url, scope: url.path.hasPrefix(home) ? .personal : .shared) {
                    entries[app.url.path] = app
                }
            }
        }
        return entries.values.sorted {
            // ArtCraft Launcher leads the grid. The other apps follow by name.
            if ($0.craft == Pack.lead) != ($1.craft == Pack.lead) { return $0.craft == Pack.lead }
            let order = $0.name.localizedCaseInsensitiveCompare($1.name)
            return order == .orderedSame ? $0.url.path < $1.url.path : order == .orderedAscending
        }
    }
}

struct Pack {
    let id: String
    let name: String
    let author: String
    let icons: [String: URL]
    var personal = false
    // documents draws one file format. appFiles draws every file type an app opens.
    var documents = [String: URL]()
    var appFiles = [String: URL]()
    var status = "Local"
    var canApps = true
    var canFiles = false
    var hasPreview = false
    // The artwork in a published pack's FileTypes folder has a strip of its own.
    var hasFilePreview = false
    var previousIDs = [String]()
    /// Art for files of the types outside BetterIcon's list, by the ArtCraft app that opens them by default: a published
    /// pack's art for all of an app's files when the helper says the app opts in (its art is named FileTypes/<App>-files),
    /// or a personal pack's stored art of that kind. Listed formats never take it.
    var unlisted = [String: URL]()
    /// Art for apps beyond ArtCraft's that are not added here, by each app's key: the app's icon, and its art for the files
    /// it opens. It draws nothing until its app is added, and then it is in `icons` and `unlisted`. `beyondApps` names every
    /// such app the pack has art for, also where that art is not on this Mac.
    var beyondIcons = [String: URL](), beyondFiles = [String: URL]()
    var beyondApps = Set<String>()
    /// A published pack for people who customize icons beyond ArtCraft's. The lists show it only while that setting is on.
    var expanded = false
    /// Items none of whose files can be used, so they are left out: how lists name the item, and why.
    var leftOut = [String: String]()
    /// The same items by the keys of the artwork above. The pack has them, so what they drew stays as it is until their
    /// artwork can be used again: nothing is taken off for them, and no other design takes their place.
    struct Lost {
        var icons = Set<String>(), documents = Set<String>(), appFiles = Set<String>(), unlisted = Set<String>()
        /// As a personal pack stores them and the editor names them.
        var items: Set<String> { icons.union(documents).union(unlisted.map { sharedFileArt + $0 }) }
    }
    var lost = Lost()
    /// Why an app or a file gets nothing from a pack that has lost its artwork for it.
    static let lostReason = "Its artwork in this pack is missing or can’t be read"
    var canPreview: Bool { hasPreview || !icons.isEmpty || !documents.isEmpty || !appFiles.isEmpty }
    /// The file type list shows a pack's file artwork. A pack of file artwork alone has one published strip.
    var canFilePreview: Bool {
        hasFilePreview || (hasPreview && !canApps) || !documents.isEmpty || !appFiles.isEmpty || !unlisted.isEmpty
    }
    var model: [String: Any] {
        ["id": id, "title": title, "status": isDefault ? "Default" : status, "default": isDefault,
         "personal": personal, "canApps": canApps, "canFiles": canFiles || isDefault, "hasPreview": canPreview,
         "hasFilePreview": canFilePreview,
         // The apps beyond ArtCraft's that the pack has art for and that are not added here: the page counts them.
         "beyond": beyondApps.count]
    }
    var isDefault: Bool { id == "ArtCraft/Default" }
    var title: String {
        if isDefault { return name }
        let credit = name == "Root" && !personal ? author : name + (author.isEmpty ? "" : " / " + author)
        return credit + (personal ? " (personal)" : "")
    }
    static let defaults = Pack(id: "ArtCraft/Default", name: "ArtCraft default", author: "", icons: [:])
    /// The app whose icon leads every grid of app icons.
    static let lead = "ArtCraftLauncher"
    /// Lists show each author's packs together, by name.
    static func listed(_ a: Pack, _ b: Pack) -> Bool {
        let byAuthor = a.author.localizedCaseInsensitiveCompare(b.author)
        if byAuthor != .orderedSame { return byAuthor == .orderedAscending }
        let byName = a.name.localizedCaseInsensitiveCompare(b.name)
        return byName == .orderedSame ? a.id < b.id : byName == .orderedAscending
    }
    /// What the status line adds after the pack is chosen in the app list or the file type list, when items of that list
    /// were left out: "Left out: {names}. {cause}", with at most three names in the order the list draws them, and the
    /// cause of the first. File items are formats, such as .pcraft, and art for all of an app's files, such as
    /// "PhotoCraft files". Nil when nothing of that list was left out.
    func leftOutNote(files: Bool, formats: [ProjectFormat] = []) -> String? {
        let isFile = { (name: String) in name.hasPrefix(".") || name.hasSuffix(" files") }
        let names = leftOut.keys.filter { isFile($0) == files }
        guard !names.isEmpty else { return nil }
        let order = Dictionary(formats.enumerated().map { ($1.Key, $0) }, uniquingKeysWith: { first, _ in first })
        let owner = Dictionary(formats.map { ($0.Key, $0.Application) }, uniquingKeysWith: { first, _ in first })
        let app = { (name: String) in name.replacingOccurrences(of: " ", with: "") }
        let sorted: [String]
        if files {
            // As the file list draws them: by app, the art for all of an app's files first, then each format.
            let key = { (name: String) -> (String, Int, Int) in
                name.hasPrefix(".")
                    ? ((owner[name] ?? "").lowercased(), 1, order[name] ?? Int.max)
                    : (app(String(name.dropLast(" files".count))).lowercased(), 0, 0)
            }
            sorted = names.sorted { key($0) < key($1) || (key($0) == key($1) && $0 < $1) }
        } else {
            // As the grids draw them: ArtCraft Launcher first, then the other apps.
            let key = { (name: String) -> (Int, String) in (app(name) == Pack.lead ? 0 : 1, app(name)) }
            sorted = names.sorted { key($0) < key($1) }
        }
        let shown: String
        switch sorted.count {
        case 1: shown = sorted[0]
        case 2: shown = sorted[0] + " and " + sorted[1]
        case 3: shown = sorted[0] + ", " + sorted[1] + " and " + sorted[2]
        default: shown = sorted.prefix(3).joined(separator: ", ") + " and \(sorted.count - 3) more"
        }
        return "Left out: \(shown). \(leftOut[sorted[0]] ?? "")"
    }
}

/// One color scheme per BetterIcon app icon, exported from the Windows app.
struct Themes {
    static let styles = ["clay", "copper", "mauve", "ochre", "sage", "slate", "stone", "teal", "grayscale", "contrast"]
    private let schemes: [String: [String: [String: String]]]
    init(resources: URL) throws {
        schemes = try JSONDecoder().decode(
            [String: [String: [String: String]]].self,
            from: Data(contentsOf: resources.appendingPathComponent("Catalog/themes.json")))
        guard Themes.styles.allSatisfy({ style in ["dark", "light"].allSatisfy { Themes.color(schemes[style]?[$0]?["surface"]) != nil } })
        else { throw Problem("The app icon color schemes are incomplete.") }
    }
    func colors(_ style: String, dark: Bool) -> [String: String] {
        let mode = dark ? "dark" : "light"
        return schemes[style]?[mode] ?? schemes["sage"]?[mode] ?? [:]
    }
    static func color(_ hex: String?) -> NSColor? {
        guard let hex, hex.count == 7, hex.hasPrefix("#"), let value = Int(hex.dropFirst(), radix: 16) else { return nil }
        return NSColor(
            srgbRed: CGFloat(value >> 16 & 255) / 255, green: CGFloat(value >> 8 & 255) / 255,
            blue: CGFloat(value & 255) / 255, alpha: 1)
    }
}

/// A copy of an app that keeps its original icon: the user restored it, removed BetterIcon's icon from it, or it carries
/// an icon of the user's own. BetterIcon does not give it the applied pack by itself after a rename or a move, which
/// defaultPaths, a list of paths, cannot follow: both keep the copy's file ID. An app the user restored on its own also
/// keeps its original icon as a duplicate, which keeps its bundle ID.
struct RestoredApp: Codable, Hashable {
    let path: String
    let bundleID: String
    /// The bundle's device and file ID ("st_dev/st_ino") when it was noted.
    let copy: String?
    /// The user restored this app on its own, which covers its duplicates too.
    var chosen: Bool?
}
/// The device and file ID of the item at a path ("st_dev/st_ino"), or nil when nothing is there.
func fileCopy(_ path: String) -> String? {
    var st = stat()
    guard lstat(path, &st) == 0 else { return nil }
    return "\(st.st_dev)/\(st.st_ino)"
}

struct Preferences: Codable {
    var fileSelected: String?
    // The Launcher shows the pack that was last applied, with the artwork it had then.
    var appliedPack: String?
    var appliedArt: [String: String]?
    /// The locations the last Apply covered ("personal", "shared"), less a location restored since. A new ArtCraft app
    /// there gets the applied pack by itself. Empty when no location is covered, as after Restore app defaults. Nil for an
    /// Apply made before BetterIcon recorded it, until BetterIcon works the locations out once.
    var appliedScopes: [String]?
    /// The folders besides the standard apps folders ("Include another apps folder…") that the last Apply covered, as
    /// paths. A folder included later waits for the next Apply: the apps already in it are not new.
    var appliedFolders: [String]?
    /// Copies that keep their original icon wherever they go.
    var restoredApps: [RestoredApp]?
    /// A new installation offers once to download every pack. True until the offer is answered.
    var offerPacks: Bool?
    /// Packs chosen in that offer that have not downloaded yet. A quit midway leaves the rest for the next start.
    var pendingPacks: [String]?
    // Folders whose files keep a file type pack's icons: folder path to pack ID.
    var fileFolders: [String: String]?
    /// The "dev" pill on developer builds in the Launcher. On until it is turned off in the menu bar menu, so nil is on.
    var devTag: Bool?
    /// Developer builds in the Launcher and the menu's launch list. Shown until they are hidden in the menu bar menu, so
    /// nil is shown.
    var devBuilds: Bool?
    /// The apps hidden from the Launcher and the menu's launch list, and the order the user gave the others. An app is
    /// known by its name in the Launcher, with "dev:" in front for a developer build. Nil or empty: none is hidden, and
    /// the apps are in their usual order.
    var hiddenApps: [String]?
    var appOrder: [String]?
    /// Whether BetterIcon looks for a newer version of itself. Nil is on.
    var checkForUpdates: Bool?
    /// A version the user chose to skip. Update available stays away until a later one comes out.
    var skippedUpdate: String?
    /// The pack a build that carried every pack opened with. A saved choice of it may never have been made by the user.
    static let openingPack = "Craft-Icons-Zach/Cardboard"
    var selected = Preferences.openingPack
    var size = 48
    var names = true
    var theme = "System"
    var color = "sage"
    var variant = "auto"
    var hotkey = KeyChoice()
    var defaultPaths = Set<String>()
    var folders = [URL]()
    var width = 900
    var height = 818
    var launcherWindowSize: NSSize?
    var manageWindowSize: NSSize?

    /// What BetterIcon starts with when the saved preferences could not be read. Which pack was applied, and where, is
    /// not known any more, so none counts as applied: until the next Apply, BetterIcon gives no app or file an icon by
    /// itself. The icons applied before stay, with their records and backups, which are all Restore needs.
    static var afterDamage: Preferences {
        var fresh = Preferences()
        fresh.appliedPack = Pack.defaults.id
        fresh.appliedScopes = []
        fresh.appliedFolders = []
        fresh.checkForUpdates = false
        return fresh
    }
    func windowSize(for tab: PopupTab) -> NSSize {
        // On upgrade each tab starts at the user's last shared window size.
        let legacy = NSSize(width: width > 0 ? width : 900, height: height > 0 ? height : 818)
        let saved = (tab == .launcher ? launcherWindowSize : manageWindowSize) ?? legacy
        let size = saved.width > 0 && saved.height > 0 ? saved : legacy
        return NSSize(width: max(tab.minimum.width, size.width), height: max(tab.minimum.height, size.height))
    }
    mutating func setWindowSize(_ size: NSSize, for tab: PopupTab) {
        if tab == .launcher { launcherWindowSize = size } else { manageWindowSize = size }
    }
    // The Launcher adopts a pack once macOS has accepted it for at least one app, and returns to the
    // original icons once every default was asked for. Apps restored one at a time are in defaultPaths.
    // A Restore of one location, while apps elsewhere still carry icons BetterIcon keeps up, keeps the pack
    // applied for them: the restored apps are in defaultPaths, and the others still get their icons back
    // after updates.
    mutating func noteApplied(_ plan: Review, _ result: IconResult, pack: Pack) {
        let every: Set<Scope> = [.personal, .shared]
        if plan.restore {
            guard !result.changed.isEmpty || !result.defaults.isEmpty else { return }
            guard plan.only == nil else {
                // An app restored on its own keeps its original icon, also as a renamed, moved or duplicated copy. A Restore
                // of a location takes that location out of the covered ones instead.
                remember(plan.rows.filter { result.defaults.contains($0.app.url.path) })
                return
            }
            if !result.othersKept {
                appliedPack = Pack.defaults.id
                appliedArt = nil
                // No location gets new apps the pack until the next Apply records its own.
                appliedScopes = []
                appliedFolders = []
            } else if let scope = plan.scope {
                // The restored location no longer gets the pack. New apps elsewhere still do.
                let covered = appliedScopes.map { Set($0.compactMap(Scope.init(rawValue:))) } ?? every
                appliedScopes = covered.subtracting([scope]).map(\.rawValue).sorted()
            }
        } else if !result.changed.isEmpty {
            appliedPack = pack.id
            // Keep the artwork as applied: the pack can later be edited, updated or removed.
            appliedArt = pack.icons.mapValues(\.path)
            if plan.only == nil {
                appliedScopes = (plan.scope.map { [$0] } ?? every).map(\.rawValue).sorted()
                // As saved, not standardized: standardizing drops /private only from a path that exists, and a folder can
                // be missing at the Apply and appear later.
                appliedFolders = folders.map(\.path)
            } else if appliedScopes == nil {
                // An Apply of one app leaves the locations as they were, and where none were recorded it covers none.
                appliedScopes = []
                appliedFolders = []
            }
            // The apps an Apply gave the pack are BetterIcon's to keep up again, and so are new copies of them.
            let changed = plan.rows.filter { result.changed.contains($0.app.url.path) }
            let ids = Set(changed.map(\.app.bundleID)), paths = Set(result.changed)
            let kept = (restoredApps ?? []).filter { !ids.contains($0.bundleID) && !paths.contains($0.path) }
            restoredApps = kept.isEmpty ? nil : kept
        }
    }
    /// Note apps the user restored on their own, with what identifies each copy.
    mutating func remember(_ rows: [ReviewRow]) {
        remember(rows.filter { !$0.app.isDocument && !$0.app.isAlias }.map { row in
            // The identity is "st_dev/st_ino/bundle ID/Info.plist digest".
            let parts = row.identity.split(separator: "/", omittingEmptySubsequences: false)
            return RestoredApp(
                path: row.app.url.path, bundleID: row.app.bundleID,
                copy: parts.count == 4 ? String(parts[0]) + "/" + String(parts[1]) : nil, chosen: true)
        })
    }
    mutating func remember(_ apps: [RestoredApp]) {
        guard !apps.isEmpty else { return }
        var kept = restoredApps ?? []
        for app in apps {
            kept.removeAll { $0.path == app.path }
            kept.append(app)
        }
        restoredApps = kept
    }
    /// The locations where new ArtCraft apps get the applied pack, when they are known.
    var coveredScopes: Set<Scope>? { appliedScopes.map { Set($0.compactMap(Scope.init(rawValue:))) } }
    var largerTab: PopupTab {
        let launcher = windowSize(for: .launcher), manage = windowSize(for: .manage)
        return manage.width * manage.height > launcher.width * launcher.height ? .manage : .launcher
    }
}

/// What this version keeps beside preferences.json. Earlier versions rewrite preferences.json without the keys they do
/// not know, and never touch this file, so a choice kept here survives a run of an earlier version.
struct Choices: Codable {
    /// Whether macOS opens BetterIcon at login, as the user last chose it, or as the first start of a version with the
    /// option set it. Nil until then: only then does BetterIcon register by itself.
    var openAtLogin: Bool?
    /// Set once BetterIcon knows the locations the last Apply covered for new apps. From then on preferences without them
    /// mean that no location is covered: an earlier version dropped them, and BetterIcon does not guess them again.
    var locationsKnown: Bool?
    /// Icons beyond ArtCraft: whether BetterIcon also changes the icons of apps the user added, which is off until they
    /// turn it on, and the names those apps were added under, in that order. The names stay while it is off.
    var beyondArtCraft: Bool?
    var customApps: [String]?
    /// Where the added apps that are outside the folders BetterIcon looks in are: each app's bundle path, from any folder
    /// the user chose it in. An app added from one of those folders has none. A version without this key leaves it out
    /// when it saves its choices: such an app then has no tile until it is added again.
    var customAppPlaces: [String]?
    static func url(_ state: URL) -> URL { state.appendingPathComponent("choices.json") }
    /// The saved choices, or nil when none were saved. A file that cannot be read counts as choices made, with opening at
    /// login off, so it never leads to a registration.
    static func load(_ state: URL) -> Choices? {
        guard fm.fileExists(atPath: url(state).path) else { return nil }
        return (try? saved(Choices.self, at: url(state), fallback: Choices())) ?? Choices(openAtLogin: false, locationsKnown: true)
    }
    @discardableResult static func update(_ state: URL, _ change: (inout Choices) -> Void) throws -> Choices {
        try withStateLock(state.appendingPathComponent("preferences.lock")) {
            var value = load(state) ?? Choices()
            change(&value)
            if unreadable(state) { _ = try replaceDamaged(url(state), with: value) } else { try save(value, at: url(state)) }
            return value
        }
    }
    static func unreadable(_ state: URL) -> Bool {
        (try? saved(Choices.self, at: url(state), fallback: Choices())) == nil
    }
    /// Make a new file of choices when the saved one cannot be read, and give the name the damaged one is kept under. What
    /// `load` makes of it holds, and BetterIcon follows what macOS says about opening at login, so nobody is asked.
    static func renew(_ state: URL) throws -> String? {
        try withStateLock(state.appendingPathComponent("preferences.lock")) {
            guard unreadable(state), let value = load(state) else { return nil }
            return try replaceDamaged(url(state), with: value)
        }
    }
}
/// Another BetterIcon operation holds a state lock: this app, another account's copy or the command line.
struct LockBusy: LocalizedError {
    var errorDescription: String? { "Another BetterIcon operation is in progress." }
}
func withStateLock<T>(_ url: URL, blocking: Bool = true, _ operation: () throws -> T) throws -> T {
    try fm.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
    let fd = open(url.path, O_CREAT | O_RDWR | O_NOFOLLOW, 0o600)
    guard fd >= 0 else { throw Problem("Could not open \(url.lastPathComponent).") }
    defer { close(fd) }
    guard flock(fd, blocking ? LOCK_EX : LOCK_EX | LOCK_NB) == 0 else { throw LockBusy() }
    return try operation()
}
@discardableResult func updatePreferences(_ state: URL, _ update: (inout Preferences) -> Void) throws
    -> Preferences
{
    try withStateLock(state.appendingPathComponent("preferences.lock")) {
        let url = state.appendingPathComponent("preferences.json")
        var prefs = try saved(Preferences.self, at: url, fallback: Preferences())
        update(&prefs)
        try save(prefs, at: url)
        return prefs
    }
}
