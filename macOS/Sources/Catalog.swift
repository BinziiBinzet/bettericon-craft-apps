import AppKit
import CryptoKit

struct Problem: LocalizedError {
    let errorDescription: String?
    init(_ message: String) { errorDescription = message }
}

let fm = FileManager.default
func digest(_ data: Data) -> String { hexadecimal(SHA256.hash(data: data)) }
func hexadecimal<T: Sequence>(_ bytes: T) -> String where T.Element == UInt8 {
    String(decoding: bytes.flatMap { [hexadecimalDigits[Int($0 >> 4)], hexadecimalDigits[Int($0 & 15)]] }, as: UTF8.self)
}
private let hexadecimalDigits = Array("0123456789abcdef".utf8)
/// BetterIcon can't start: the command line, or the log, says why.
func endStart(_ error: Error) -> Never {
    let place = (error as? DamagedFile).map { "\n" + $0.url.path } ?? ""
    FileHandle.standardError.write(Data(("BetterIcon: " + error.localizedDescription + place + "\n").utf8))
    exit(1)
}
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

/// Which file the item at a path is, or nil when nothing is there. Renamed, or moved on its disk, it stays the same file. The
/// device's number is left out: it can be another one after a restart.
func fileID(_ path: String) -> UInt64? {
    var st = stat()
    return lstat(path, &st) == 0 ? UInt64(st.st_ino) : nil
}
/// Whether what was at a path is gone: its folder is there without it, or has another file than this one in its place. What is
/// there and can't be read, as in Downloads after a no to macOS's question, is not gone.
func isGone(_ path: String, _ file: UInt64? = nil) -> Bool {
    var st = stat()
    if lstat(path, &st) == 0 { return file != nil && UInt64(st.st_ino) != file }
    return errno == ENOENT && fm.fileExists(atPath: (path as NSString).deletingLastPathComponent)
}
/// Whether a path is on a disk that is not plugged in.
func isAway(_ path: String) -> Bool {
    let parts = path.split(separator: "/", maxSplits: 2)
    return parts.count > 1 && parts[0] == "Volumes" && !fm.fileExists(atPath: "/Volumes/" + parts[1])
}
/// Whether a path is this item's, or of something in it.
func isIn(_ path: String, _ item: String) -> Bool { path == item || path.hasPrefix(item + "/") }
/// A folder on whose files BetterIcon put icons, or a file that was chosen beside one: where it is, and which file it is there
/// (fileID) on which disk. By these it is found again once it was renamed or moved.
struct FilePlace: Codable, Equatable {
    var path: String
    /// Nil where BetterIcon has not seen it there. The disk is nil too where disks have no name of their own, as on a network.
    let file: UInt64?, disk: String?
    init(_ path: String) {
        self.path = path
        file = fileID(path)
        disk = file == nil ? nil : Self.disk(path)?.id
    }
    /// The place as it is now: with its new path when it was renamed or moved on its disk, nil once it was deleted or thrown away,
    /// and as it was while that can't be told, as when its disk is not plugged in. Another file where it was has taken its place:
    /// apps save a file as a new one, and a newer copy of a folder replaces it.
    var now: FilePlace? {
        if let there = fileID(path) { return there == file ? self : FilePlace(path) }
        guard let file, let disk, let there = Self.disk(path), there.id == disk else { return self }
        var found = [CChar](repeating: 0, count: Int(MAXPATHLEN)), volume = there.volume
        guard fsgetpath(&found, found.count, &volume, file) > 0 else { return errno == ENOENT ? nil : self }
        let url = URL(fileURLWithPath: String(cString: found)).standardizedFileURL
        guard !AppCatalog.thrownAway(url) else { return nil }
        var place = self
        place.path = url.path
        return place
    }
    /// Whether it is gone from there and nothing says where to: BetterIcon never saw it there, or its disk finds no file by its
    /// number.
    var isLost: Bool { fileID(path) == nil && errno == ENOENT && !isAway(path) && (disk == nil || Self.disk(path)?.id == disk) }
    /// The disk of a path, going by the last folder on the way to it that is there: the name it has for good, and the one macOS
    /// knows it by now.
    private static func disk(_ path: String) -> (id: String?, volume: fsid_t)? {
        var at = path, info = statfs()
        while statfs(at, &info) != 0 {
            guard errno == ENOENT, at != "/" else { return nil }
            at = (at as NSString).deletingLastPathComponent
        }
        let values = try? URL(fileURLWithPath: at, isDirectory: true).resourceValues(forKeys: [.volumeUUIDStringKey])
        return (values?.volumeUUIDString, info.f_fsid)
    }
}
/// Bundle IDs count in any case, as macOS takes them.
func sameID(_ a: String, _ b: String) -> Bool { a.caseInsensitiveCompare(b) == .orderedSame }

/// An app the user added beyond ArtCraft's: which app bundles it is, and what its artwork goes by.
///
/// Its name says which artwork is its own and never which program it is. Two programs' names can have the same letters, as
/// Notepad and Notepad++, or be the same, as those of a stable and a nightly build.
struct AddedApp: Codable, Equatable {
    /// A copy of the app on this Mac, as BetterIcon last saw it.
    struct Copy: Codable, Equatable {
        let bundleID: String
        var path: String?
        /// Which file it is there (fileID).
        var file: UInt64?
    }
    /// What packs, records and preferences call it: the letters of its name (Craft.customKey), or a key of its own while another
    /// app has those (Craft.freeKey). It stays the same for good, since the icons chosen for the app go by it.
    let key: String
    /// The name it was added under, as in Choices.customApps.
    let name: String
    /// None while BetterIcon has not seen an app that an earlier version added: that one goes by exactly its name.
    var copies = [Copy]()
    /// Several programs had the name of an app that an earlier version added, and all of them count as it. The user says which
    /// they mean before the next icon chosen on its tile.
    var ask: Bool?
    /// What lists and messages call it: the name it was added under, or the one its file has once the user renamed it, as its
    /// tile does.
    var title: String {
        let names = copies.compactMap(\.path).map { URL(fileURLWithPath: $0, isDirectory: true).deletingPathExtension().lastPathComponent }
        return names.contains { $0.lowercased() == name.lowercased() } ? name : names.first ?? name
    }

    /// The added app that the app bundle at a path is, or nil: the one whose bundle ID it has, when it is also the very file
    /// BetterIcon saw as that app, is where BetterIcon saw it, as after an update, or has a name with the same letters. The
    /// bundle ID alone is not enough: two versions of one program, such as Blender and Blender 4, can share it and are two apps.
    static func owner(among apps: [AddedApp], _ path: String, _ bundleID: String, file: () -> UInt64?) -> AddedApp? {
        let name = URL(fileURLWithPath: path, isDirectory: true).deletingPathExtension().lastPathComponent
        let known = apps.filter { $0.copies.contains { sameID($0.bundleID, bundleID) } }
        func seen(_ match: (Copy) -> Bool) -> AddedApp? {
            known.first { $0.copies.contains { sameID($0.bundleID, bundleID) && match($0) } }
        }
        // The file first: a renamed app can have the letters of another one's name by now, or its place.
        if !known.isEmpty, let file = file(), let app = seen({ $0.file == file }) { return app }
        if let app = seen({ $0.path == path }) { return app }
        if let letters = Craft.customKey(name), let app = known.first(where: { Craft.customKey($0.name) == letters }) { return app }
        return apps.first { $0.copies.isEmpty && $0.name.lowercased() == name.lowercased() }
    }
    /// This app as a search of every place found it: each of its copies where it is now and which file. `moved` says where a
    /// copy went that has another path. A copy that was not found stays, unless another one was and `gone` says that nothing
    /// speaks for this one: it was deleted then, or only ran from there.
    func seen(_ apps: [AppEntry], gone: (Copy) -> Bool) -> (app: AddedApp, moved: [String: String]) {
        var found = [Copy](), paths = Set<String>()
        // An alias stands for the app it opens.
        for entry in apps where entry.craft == key {
            let path = entry.launchURL.standardizedFileURL.path
            if paths.insert(path).inserted { found.append(Copy(bundleID: entry.bundleID, path: path, file: fileID(path))) }
        }
        guard !found.isEmpty else { return (self, [:]) }
        var app = self, moved = [String: String]()
        app.copies = []
        // In the order they had: the copies at their places first, so that a new version there is not taken for the one that left.
        var now = [Int: Copy]()
        for (index, copy) in copies.enumerated() {
            if let at = found.firstIndex(where: { $0.path == copy.path && sameID($0.bundleID, copy.bundleID) }) { now[index] = found.remove(at: at) }
        }
        for (index, copy) in copies.enumerated() where now[index] == nil && copy.file != nil {
            guard let at = found.firstIndex(where: { $0.file == copy.file && sameID($0.bundleID, copy.bundleID) }) else { continue }
            if let path = copy.path, let new = found[at].path { moved[path] = new }
            now[index] = found.remove(at: at)
        }
        let present = now.values.map(\.bundleID) + found.map(\.bundleID)
        for (index, copy) in copies.enumerated() {
            if let there = now[index] {
                app.copies.append(there)
            } else if !(present.contains { sameID($0, copy.bundleID) } && gone(copy)) {
                app.copies.append(copy)
            }
        }
        app.copies += found
        return (app, moved)
    }
    /// Whether this is a place of the app: a copy was seen there, or the bundle there has exactly its name, and none has been
    /// seen yet or one is in the same folder. A new version comes there when the user has renamed the old one.
    func isAt(_ path: String) -> Bool {
        func folder(_ path: String) -> String { (path as NSString).deletingLastPathComponent }
        let named = URL(fileURLWithPath: path, isDirectory: true).deletingPathExtension().lastPathComponent.lowercased() == name.lowercased()
        return named && copies.isEmpty || copies.contains { $0.path == path || named && $0.path.map(folder) == folder(path) }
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
    /// The most apps beyond ArtCraft's that BetterIcon takes. The pack helper takes as many (moreCustom in Shared/packstore/catalog.go).
    static let moreCustom = 500
    /// The names the user added apps under and what identifies those apps, as last told (`useCustom`), and the apps among
    /// them, in the names' order. They are apart from ArtCraft's apps: `names` has none of them.
    private static var wanted: [String] = []
    private static var identified: [AddedApp] = []
    private static var added: [AddedApp] = [] {
        didSet {
            let named = Dictionary(grouping: added) { $0.title.lowercased() }
            titles = Dictionary(added.map { app in
                guard named[app.title.lowercased()]?.count != 1, let path = app.copies.lazy.compactMap(\.path).first else { return (app.key, app.title) }
                return (app.key, app.title + " (" + ((path as NSString).deletingLastPathComponent as NSString).abbreviatingWithTildeInPath + ")")
            }) { first, _ in first }
        }
    }
    /// What customTitle says of each: a state for the page asks for all of them.
    private static var titles = [String: String]()
    /// Where the added apps outside the folders BetterIcon looks in are: their bundles' paths, as last told.
    private static var places: [String] = []
    private static var customizing = false
    /// The apps among these names, each with what is known of it. A name that an earlier version saved has no more than that:
    /// it gets its key here. Left out are a name that can be no app's, one that names an ArtCraft app or repeats an earlier
    /// one, an app whose key an ArtCraft app has got since, and any past the 500th.
    private static func pick(_ names: [String], _ known: [AddedApp], beside apps: [App]) -> [AddedApp] {
        // Two apps can have one name. Which is which goes by the order.
        var left = known
        let held = names.map { name in left.firstIndex { $0.name == name }.map { left.remove(at: $0) } }
        let given = Set(held.compactMap { $0?.key })
        var taken = Set(apps.map { $0.key.lowercased() })
        var chosen: [AddedApp] = []
        for (name, app) in zip(names, held) where chosen.count < moreCustom {
            if let app {
                if isKey(app.key), taken.insert(app.key).inserted { chosen.append(app) }
                continue
            }
            let range = NSRange(name.startIndex..., in: name)
            guard let letters = customKey(name), !chosen.contains(where: { $0.name.lowercased() == name.lowercased() }),
                !apps.contains(where: { $0.key.lowercased() == letters && $0.art.firstMatch(in: name, range: range) != nil })
            else { continue }
            let key = freeKey(letters, beside: taken.union(given))
            taken.insert(key)
            chosen.append(AddedApp(key: key, name: name))
        }
        return chosen
    }
    private static func isKey(_ text: String) -> Bool { text.range(of: "^[a-z][a-z0-9]{0,39}$", options: .regularExpression) != nil }
    /// The key of an app whose name has these letters: the letters, or when another app has them already the letters and also2,
    /// also3 and so on, 40 characters at most. No published pack has artwork under such a key; the user chooses an icon.
    private static func freeKey(_ letters: String, beside taken: Set<String>) -> String {
        var key = letters, n = 2
        while taken.contains(key) {
            let end = "also\(n)"
            key = letters.prefix(40 - end.count) + end
            n += 1
        }
        return key
    }
    /// The key an app with this name gets when it is added now, beside the added ones and those in `others`.
    static func newKey(_ name: String, beside others: [AddedApp] = []) -> String? {
        lock.lock()
        defer { lock.unlock() }
        guard let letters = customKey(name) else { return nil }
        return freeKey(letters, beside: Set(apps.map { $0.key.lowercased() } + (identified + added + others).map(\.key)))
    }
    /// The key of an app beyond ArtCraft's, by its name: the name's ASCII letters and digits in lower case, with "app" in
    /// front of a digit, since a key starts with a letter (7-Zip is app7zip). Lower case, so that Blender and a pack's
    /// blender.png name one app. A name without any goes by its other characters, each as u and its number: 微信 is
    /// u5faeu4fe1. Nil for a name that can be no app's: an empty one, one longer than 64 UTF-16 units, with a space at either
    /// end or a control character, without a letter, a digit or another character past ASCII, or with more than 40 of the
    /// ASCII ones. The pack helper and Windows have the same rule (customKey in Shared/packstore/catalog.go,
    /// ArtCraftApps.CustomKey).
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
        if key.isEmpty {
            // A name can be written in more than one way, as the file system may hand it out. This is the one that others use.
            // Each character is made lower case by itself, as they do: macOS can end a whole word, such as ΟΣ, with another letter.
            let others = name.precomposedStringWithCanonicalMapping.unicodeScalars.flatMap { $0.properties.lowercaseMapping.utf16 }
                .filter { $0 >= 0x80 }
            return others.isEmpty ? nil : others.prefix(8).map { String(format: "u%04x", UInt32($0)) }.joined()
        }
        if let first = key.first, first.value <= 57 { key.insert(contentsOf: "app".unicodeScalars, at: key.startIndex) }
        return key.count <= 40 ? String(key) : nil
    }
    /// Sets the apps the user added, by the names they were added under, what identifies them, and where those outside the
    /// folders BetterIcon looks in are. Returns whether any of it changed.
    @discardableResult static func useCustom(_ names: [String], places given: [String] = [], known: [AddedApp] = []) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        wanted = names
        identified = known
        let chosen = pick(names, known, beside: apps)
        let moved = given != places
        places = given
        guard chosen != added else { return moved }
        added = chosen
        return true
    }
    /// The added apps that are outside the folders BetterIcon looks in, as discovery finds them: the bundles kept for
    /// apps that are added now. One that is gone, or is no added app's, is no app (AppCatalog.discover).
    static var placed: [URL] {
        lock.lock()
        defer { lock.unlock() }
        // As folders, which spares a look at the disk: a folder that does not answer would hold up whoever asks.
        return places.map { URL(fileURLWithPath: $0, isDirectory: true).standardizedFileURL }
            .filter { place in added.contains { $0.isAt(place.path) } }
    }
    /// Whether the setting for icons beyond ArtCraft is on, as useKnown last found it.
    static var beyondOn: Bool {
        lock.lock()
        defer { lock.unlock() }
        return customizing
    }
    /// The apps the user added, in the order they were added, with what identifies each.
    static var addedApps: [AddedApp] {
        lock.lock()
        defer { lock.unlock() }
        return added
    }
    /// The same apps: each key with the name it was added under.
    static var custom: [(key: String, name: String)] { addedApps.map { ($0.key, $0.name) } }
    static func isCustom(_ key: String) -> Bool { addedApps.contains { $0.key == key } }
    /// What a list calls an added app: its name, with the folder it is in while another added app has that name.
    static func customTitle(_ key: String) -> String? {
        lock.lock()
        defer { lock.unlock() }
        return titles[key]
    }
    /// The key an app beyond ArtCraft's has by its name, whether or not it is added here, as a pack names its art for it: by the
    /// whole name, so Blender 4 has not Blender's. Nil for a name that can be no such app's, and for one whose key an ArtCraft
    /// app has.
    static func beyondKey(_ name: String) -> String? {
        guard let key = customKey(name), artcraftApp(key) == nil else { return nil }
        return key
    }
    /// The ArtCraft app that has this key in lower case, as the keys of other apps are, or nil.
    static func artcraftApp(_ key: String) -> String? { current.first { $0.key.lowercased() == key }?.key }
    /// The apps whose art a pack can draw here, by such keys: ArtCraft's, and those the user added.
    static var drawn: [String: String] {
        Dictionary(names.map { ($0.lowercased(), $0) } + custom.map { ($0.key, $0.key) }, uniquingKeysWith: { first, _ in first })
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
    /// What a pack's image is for, by its path in the pack: an app's key for its icon, a listed extension such as .pcraft, or "*"
    /// and an app's key for the files that app opens, where `all` says that it also draws those outside the list. Nil for an
    /// image that is used for nothing.
    ///
    /// BetterIcon reads these names in the same way on every system, and so does the pack helper for published packs. The apps
    /// that are added here don't count, so a pack is the same on each computer. Shared/packstore/testdata/artwork-names.json
    /// has examples.
    static func artworkOwner(_ path: String, formats: Set<String>) -> (item: String, all: Bool)? {
        let folders = path.split(separator: "/").dropLast().map { $0.lowercased() }
        let stem = ((path as NSString).lastPathComponent as NSString).deletingPathExtension
        // A pack's Beyond folder holds its icons for apps beyond ArtCraft's, each named for its app: Beyond/Blender.png.
        if folders.contains("beyond") { return beyondKey(stem).map { ($0, false) } }
        guard folders.contains("filetypes") else { return canonical(stem).map { ($0, false) } }
        // In FileTypes an extension names one format.
        let format = "." + stem.trimmingCharacters(in: CharacterSet(charactersIn: ".")).lowercased()
        if formats.contains(format) { return (format, false) }
        // Art for all of an app's files has the app's whole name and "files": PhotoCraft-files.png and Blender-files.png. What
        // stands before "files" says whose it is, so "PhotoCraft with Roodini-files" is not PhotoCraft's.
        if let app = allFilesApp(stem) ?? beyondFilesApp(stem) { return (sharedFileArt + app, true) }
        // Any other name that starts with an ArtCraft app, such as PhotoCraft-PSD, is for the listed file types of that app.
        return canonical(stem).map { (sharedFileArt + $0, false) }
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
        added = pick(wanted, identified, beside: apps)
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
    /// Held by useKnown from its first look at the files until what they say is in use.
    private static let telling = NSLock()
    /// Sets the apps beyond BetterIcon's own: those of ArtCraft Launcher's catalog on this computer, then those of main's
    /// list as the pack helper last kept it in the state folder, which is how a new ArtCraft app arrives without a new
    /// BetterIcon, and the apps the user added. Returns whether they changed.
    @discardableResult static func useKnown(state: URL, catalog: URL?) -> Bool {
        // One after the other: what a look for packs read before the user added an app must not take the app away again.
        telling.lock()
        defer { telling.unlock() }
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
        let more = useCustom(
            on ? choices?.customApps ?? [] : [], places: on ? choices?.customAppPlaces ?? [] : [], known: on ? choices?.addedApps ?? [] : [])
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
    /// name it was added under, or has since.
    static func displayName(_ craft: String) -> String {
        lock.lock()
        defer { lock.unlock() }
        return apps.first { $0.key == craft }?.name ?? added.first { $0.key == craft }?.title ?? craft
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
    /// `seen` is called with an app bundle itself that can start, whether or not it is one of BetterIcon's apps.
    private func entry(_ item: URL, scope: Scope, seen: (URL) -> Void = { _ in }) -> AppEntry? {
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
        guard let id = Self.startID(target), !DeveloperBuilds.holds(target, root: developerBuilds) else { return nil }
        if target == url { seen(url) }
        guard let found = Self.identify(target, id) else { return nil }
        return AppEntry(name: basename, craft: found.craft, url: url, launchURL: target, bundleID: found.bundleID, scope: scope)
    }
    /// Whether an app bundle is an iPhone or iPad app from the App Store. It has nothing in Contents: macOS wraps a bundle of its own
    /// around the app's.
    static func isWrapped(_ bundle: URL) -> Bool {
        !fm.fileExists(atPath: bundle.appendingPathComponent("Contents/Info.plist").path)
            && fm.fileExists(atPath: bundle.appendingPathComponent("WrappedBundle/Info.plist").path)
    }
    /// The app at a place that the user chose. Safari in Applications is a link of macOS's own, to where it keeps the app.
    static func behind(_ chosen: URL) -> URL {
        let real = chosen.resolvingSymlinksInPath()
        return real.path.hasPrefix("/System/") ? real : chosen
    }
    /// The bundle ID of an app bundle that can start: it has one, and its main executable.
    private static func startID(_ bundle: URL) -> String? {
        // Read from the files. Bundle keeps what it read first for the life of the process, so a copy looked at before
        // its Info.plist arrived would never be recognized.
        guard let info = bundleInfo(bundle), let id = info["CFBundleIdentifier"] as? String, !id.isEmpty,
            let exe = executable(bundle, info), fm.isExecutableFile(atPath: exe.path)
        else { return nil }
        return id
    }
    /// The app an app bundle is, and its bundle ID: one the user added by what identifies that, or an ArtCraft app by a
    /// Storyteller bundle ID, or else by the bundle's name. The bundle needs a bundle ID and its main executable.
    static func identify(_ bundle: URL) -> (craft: String, bundleID: String)? { startID(bundle).flatMap { identify(bundle, $0) } }
    private static func identify(_ bundle: URL, _ id: String) -> (craft: String, bundleID: String)? {
        let name = bundle.deletingPathExtension().lastPathComponent
        // An app the user added comes before ArtCraft's own rule: "PhotoCraft with Roodini" is then no copy of PhotoCraft.
        if let added = AddedApp.owner(among: Craft.addedApps, bundle.path, id, file: { fileID(bundle.path) }) { return (added.key, id) }
        let official =
            id.lowercased().hasPrefix("ai.storyteller.")
            ? Craft.canonical(String(id.dropFirst("ai.storyteller.".count))) : nil
        guard let craft = official ?? Craft.canonical(name) else {
            return nil
        }
        return (craft, id)
    }
    /// The bundle ID of an app bundle that can be an app of BetterIcon's, or nil: it needs one, and its main executable.
    static func appID(_ bundle: URL) -> String? { bundle.pathExtension.lowercased() == "app" ? startID(bundle) : nil }
    static func startable(_ bundle: URL) -> Bool { appID(bundle) != nil }
    /// The app bundles that Launch Services knows by a bundle ID, but for those in passing. The checks replace it.
    static var registered: (String) -> [URL] = { NSWorkspace.shared.urlsForApplications(withBundleIdentifier: $0).filter { !isPassing($0) } }
    /// Where macOS knows apps with this bundle ID, but for those in the Trash.
    static func others(_ bundleID: String) -> [URL] { registered(bundleID).map(\.standardizedFileURL).filter { !thrownAway($0) } }
    static func thrownAway(_ bundle: URL) -> Bool { bundle.pathComponents.contains { $0 == ".Trash" || $0 == ".Trashes" } }
    /// Whether an app is where one only stays for a moment: a temporary, cache or hidden folder, as an update puts the old copy
    /// aside, or where macOS runs an app from that it does not trust yet.
    static func isPassing(_ bundle: URL) -> Bool {
        let path = bundle.standardizedFileURL.path
        return ["/tmp/", "/private/tmp/", "/var/folders/", "/private/var/folders/"].contains { path.hasPrefix($0) }
            || bundle.pathComponents.contains { $0.hasPrefix(".") || $0 == "Caches" }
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
    /// An app bundle's Info.plist, read from the file.
    static func bundleInfo(_ bundle: URL) -> [String: Any]? {
        guard let data = infoData(bundle) else { return nil }
        return (try? PropertyListSerialization.propertyList(from: data, options: [], format: nil)) as? [String: Any]
    }
    static func infoData(_ bundle: URL) -> Data? {
        (try? Data(contentsOf: bundle.appendingPathComponent("Contents/Info.plist")))
            ?? (try? Data(contentsOf: bundle.appendingPathComponent("WrappedBundle/Info.plist")))
    }
    /// The main executable an app bundle's Info.plist names.
    static func executable(_ bundle: URL, _ info: [String: Any]) -> URL? {
        guard let name = info["CFBundleExecutable"] as? String, !name.isEmpty, !name.contains("/") else { return nil }
        return bundle.appendingPathComponent((isWrapped(bundle) ? "WrappedBundle/" : "Contents/MacOS/") + name)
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
        return entry(url, scope: locations.first { path.hasPrefix($0.0.standardizedFileURL.path + "/") }?.1 ?? Self.scope(of: url))
    }
    /// The entry of an app bundle whichever app it is, such as one that is to get its own icon back, or nil when no app is there.
    static func entry(of bundle: URL, as craft: String = "") -> AppEntry? {
        guard let id = appID(bundle) else { return nil }
        let name = bundle.deletingPathExtension().lastPathComponent
        return AppEntry(name: name, craft: craft, url: bundle, launchURL: bundle, bundleID: id, scope: scope(of: bundle))
    }
    /// The location of an item outside the standard apps folders: the user's own within their home folder.
    private static func scope(of url: URL) -> Scope {
        url.standardizedFileURL.path.hasPrefix(fm.homeDirectoryForCurrentUser.standardizedFileURL.path + "/") ? .personal : .shared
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
    /// The apps the Launcher and the menu bar's launch menu show, each once. An alias, such as one on the Desktop, shares the
    /// entry of the app it opens when that app is listed too; the app itself is then the entry. Copies of one app, with one
    /// bundle ID and one name, share an entry too, the user's own copy before one for all users: whichever of them runs, macOS
    /// brings it forward. Apply and Restore still work on every entry. The order is kept.
    static func launchEntries(_ apps: [AppEntry]) -> [AppEntry] { families(apps).map { $0[0] } }
    /// The apps by those entries: each entry's own app first, then the copies and aliases that share it.
    static func families(_ apps: [AppEntry]) -> [[AppEntry]] {
        func rank(_ entry: AppEntry) -> Int { (entry.isAlias ? 2 : 0) + (entry.scope == .shared ? 1 : 0) }
        func joined(_ groups: [[Int]], by same: (AppEntry) -> String) -> [[Int]] {
            var all = [String: [Int]]()
            for group in groups {
                let key = same(apps[group[0]])
                guard let held = all[key] else {
                    all[key] = group
                    continue
                }
                all[key] = rank(apps[held[0]]) <= rank(apps[group[0]]) ? held + group : group + held
            }
            return all.values.sorted { $0[0] < $1[0] }
        }
        let opened = joined(apps.indices.map { [$0] }) { $0.launchURL.standardizedFileURL.path }
        return joined(opened) { $0.bundleID.lowercased() + "\n" + $0.name.trimmingCharacters(in: .whitespaces).lowercased() }.map { $0.map { apps[$0] } }
    }
    /// The same, each with the name of its tile. Two programs can have one name: where each is tells them apart, as on the tiles.
    static func named(_ apps: [AppEntry]) -> [(name: String, family: [AppEntry])] {
        let families = Self.families(apps), tiles = families.map { $0[0] }
        return families.map { family in
            let twins = tiles.filter { $0.name.lowercased() == family[0].name.lowercased() }.map(\.url)
            return (family[0].name + (twins.count > 1 ? " (\(Application.folder(of: family[0].url, beside: twins)))" : ""), family)
        }
    }
    /// What a click on an app's tile opens. Another version of an app can have its bundle ID, such as Blender 4 beside Blender,
    /// and a tile of its own: `exact` then keeps macOS from bringing that one forward instead. What still counts is a copy of
    /// this very version, which can be the one that runs.
    static func opening(_ app: AppEntry, among apps: [AppEntry], running: [URL]) -> (url: URL, exact: Bool) {
        func named(_ entry: AppEntry) -> String { entry.name.trimmingCharacters(in: .whitespaces).lowercased() }
        let family = apps.filter { sameID($0.bundleID, app.bundleID) }
        guard launchEntries(family).contains(where: { named($0) != named(app) && $0.launchURL != app.launchURL }) else { return (app.launchURL, false) }
        let open = Set(running.map(\.standardizedFileURL.path))
        let copy = family.first { named($0) == named(app) && open.contains($0.launchURL.standardizedFileURL.path) }
        return (open.contains(app.launchURL.standardizedFileURL.path) ? app.launchURL : copy?.launchURL ?? app.launchURL, true)
    }
    /// A place apps are looked for in. Each is read by itself, so one that does not answer, as while macOS asks the user whether
    /// BetterIcon can open the Desktop, holds up no other (AppSearch).
    struct Place: Hashable {
        enum Kind: Hashable {
            /// An apps folder. Only the top level of the Desktop is read.
            case folder(URL, Scope, topLevel: Bool)
            /// Nothing but the apps in `known`.
            case apps
        }
        /// The folder's path, after `apart` where only single apps in it count.
        let id: String
        static let apart = "apps in "
        /// What the window calls it: the folder's own name.
        let name: String
        let kind: Kind
        /// Apps here that BetterIcon knows of: added ones, those in the Dock and those that run. A look through the folder can
        /// pass one by, as below the top level of the Desktop.
        var known = [URL]()
        /// Whether an app at this path is this place's to look at.
        func holds(_ path: String) -> Bool {
            switch kind {
            case .folder: return path.hasPrefix(id.hasSuffix("/") ? id : id + "/")
            case .apps: return known.contains { $0.path == path }
            }
        }
    }
    /// What a look into one place found.
    struct Found {
        /// The apps in it, and the aliases of apps.
        var entries = [AppEntry]()
        /// Apps that count only where no place has one at their path: what the aliases open, and the known apps that the look
        /// through the folder passed by.
        var targets = [AppEntry]()
        /// Every app bundle in the folder that can start, one of BetterIcon's apps or not. Aliases are none, and neither are
        /// ArtCraft Launcher's developer builds.
        var bundles = [URL]()
    }
    /// Where apps are looked for: the apps folders, the folders the user added single apps from, and the apps in the Dock with
    /// those that run, wherever they are. One in an apps folder is that folder's, so nothing else waits for the folder.
    func places(extraFolders: [URL] = []) -> [Place] {
        let desktop = fm.homeDirectoryForCurrentUser.appendingPathComponent("Desktop").path
        var places = [Place]()
        for (root, scope) in locations + extraFolders.map({ ($0, Self.scope(of: $0)) }) {
            let id = root.standardizedFileURL.path
            // A folder that is there twice is read once, as the later of the two.
            places.removeAll { $0.id == id }
            let topLevel = includeSystemReferences && root.path == desktop
            places.append(Place(id: id, name: root.lastPathComponent, kind: .folder(root, scope, topLevel: topLevel)))
        }
        let folders = places.indices
        var seen = Set<String>()
        func elsewhere(_ apps: [URL]) -> [URL] {
            apps.map(\.standardizedFileURL).filter { app in
                guard seen.insert(app.path).inserted else { return false }
                guard let folder = folders.first(where: { places[$0].holds(app.path) }) else { return true }
                places[folder].known.append(app)
                return false
            }
        }
        // The added apps the user chose in other folders, where they were chosen. One that was moved or deleted is none.
        let added = Dictionary(grouping: elsewhere(Craft.placed), by: { $0.deletingLastPathComponent().path })
        for (folder, apps) in added.sorted(by: { $0.key < $1.key }) {
            places.append(Place(id: Place.apart + folder, name: (folder as NSString).lastPathComponent, kind: .apps, known: apps))
        }
        if includeSystemReferences {
            let tiles =
                CFPreferencesCopyAppValue("persistent-apps" as CFString, "com.apple.dock" as CFString)
                as? [[String: Any]] ?? []
            let apps = elsewhere(Self.dockURLs(tiles) + NSWorkspace.shared.runningApplications.compactMap(\.bundleURL))
            places.append(Place(id: "the Dock", name: "the Dock", kind: .apps, known: apps))
        }
        return places
    }
    /// What to call these places in one sentence: by their own names, and by where they are where two share a name.
    static func names(_ places: [Place]) -> [String] {
        places.map { place in
            guard places.filter({ $0.name == place.name }).count > 1 else { return place.name }
            return ((place.id.hasPrefix(Place.apart) ? String(place.id.dropFirst(Place.apart.count)) : place.id) as NSString)
                .abbreviatingWithTildeInPath
        }
    }
    /// Look for apps in one place. `going` is asked at each item the look comes to, and ends it by saying no.
    func read(_ place: Place, going: () -> Bool = { true }) -> Found {
        var found = Found()
        /// An app outside the apps folders. macOS runs one it does not trust yet from a temporary place, which is none.
        func further(_ url: URL) -> AppEntry? {
            let url = url.standardizedFileURL
            return url.path.contains("/AppTranslocation/") ? nil : entry(url, scope: Self.scope(of: url))
        }
        switch place.kind {
        case .folder(let root, let scope, let topLevel):
            let keys: Set<URLResourceKey> = [.isAliasFileKey, .isDirectoryKey, .isPackageKey, .isSymbolicLinkKey]
            var options: FileManager.DirectoryEnumerationOptions = [.skipsHiddenFiles, .skipsPackageDescendants]
            if topLevel { options.insert(.skipsSubdirectoryDescendants) }
            guard let walker = fm.enumerator(at: root, includingPropertiesForKeys: Array(keys), options: options) else { break }
            for case let item as URL in walker {
                guard going() else { return found }
                guard let values = try? item.resourceValues(forKeys: keys) else { continue }
                if values.isSymbolicLink == true {
                    walker.skipDescendants()
                    continue
                }
                let alias = values.isAliasFile == true
                guard alias || item.pathExtension.lowercased() == "app" else { continue }
                walker.skipDescendants()
                guard let app = entry(item, scope: scope, seen: { found.bundles.append($0) }) else { continue }
                found.entries.append(app)
                if includeSystemReferences, app.isAlias, let target = further(app.launchURL) { found.targets.append(target) }
            }
        case .apps: break
        }
        let seen = Set((found.bundles + found.entries.map(\.url)).map(\.path))
        for url in place.known where !seen.contains(url.path) {
            guard going() else { break }
            let app = further(url)
            if let app { found.targets.append(app) }
            // An added app that has another name there now. Any other app in its place is none of BetterIcon's.
            if app.map({ Craft.isCustom($0.craft) }) != true, let there = renamed(from: url).flatMap(further) { found.targets.append(there) }
        }
        return found
    }
    /// The app bundle that was at this path when BetterIcon last saw it as an added app, under another name in the same folder:
    /// it is the same file.
    private func renamed(from url: URL) -> URL? {
        let copies = Craft.addedApps.flatMap(\.copies)
        guard let file = copies.first(where: { $0.path == url.path && $0.file != nil })?.file else { return nil }
        let folder = url.deletingLastPathComponent()
        return ((try? fm.contentsOfDirectory(atPath: folder.path)) ?? []).lazy
            .filter { $0.lowercased().hasSuffix(".app") && !$0.hasPrefix(".") }
            .map { folder.appendingPathComponent($0, isDirectory: true) }
            .first { $0.path != url.path && fileID($0.path) == file }
    }
    /// The apps of these places as one list, in the order of the grid. The places come in the order `places` gives them,
    /// whichever answered first: where two folders hold an app at one path, the later one counts.
    static func merge(_ found: [Found]) -> [AppEntry] {
        var entries = [String: AppEntry]()
        for app in found.flatMap(\.entries) { entries[app.url.path] = app }
        for app in found.flatMap(\.targets) where entries[app.url.path] == nil { entries[app.url.path] = app }
        return entries.values.sorted {
            // ArtCraft Launcher leads the grid. The other apps follow by name.
            if ($0.craft == Pack.lead) != ($1.craft == Pack.lead) { return $0.craft == Pack.lead }
            let order = $0.name.localizedCaseInsensitiveCompare($1.name)
            return order == .orderedSame ? $0.url.path < $1.url.path : order == .orderedAscending
        }
    }
    /// Every app at once, one place read after the other. The command line waits for it; the window uses AppSearch.
    func discover(extraFolders: [URL] = []) -> [AppEntry] {
        Self.merge(places(extraFolders: extraFolders).map { read($0) })
    }
}

/// A value that is worked out once, when it is first asked for, on whichever thread that is.
final class Later<T> {
    private let lock = NSLock()
    private var work: (() -> T)?, known: T?
    init(_ work: @escaping () -> T) { self.work = work }
    var value: T {
        lock.lock()
        defer { lock.unlock() }
        if let known { return known }
        let value = work!()
        (known, work) = (value, nil)
        return value
    }
    /// Whether it has been asked for. The checks look at this.
    var isKnown: Bool {
        lock.lock()
        defer { lock.unlock() }
        return known != nil
    }
}
/// What a pack draws with.
struct PackArt {
    var icons = [String: URL]()
    // documents draws one file format. appFiles draws every file type an app opens.
    var documents = [String: URL]()
    var appFiles = [String: URL]()
    /// Art for files of the types outside BetterIcon's list, by the ArtCraft app that opens them by default: a published
    /// pack's art for all of an app's files when the helper says the app opts in (its art is named FileTypes/<App>-files),
    /// or a personal pack's stored art of that kind. Listed formats never take it.
    var unlisted = [String: URL]()
    /// Art for apps beyond ArtCraft's that are not added here, by each app's key: the app's icon, and its art for the files
    /// it opens. It draws nothing until its app is added, and then it is in `icons` and `unlisted`.
    var beyondIcons = [String: URL](), beyondFiles = [String: URL]()
    /// Items none of whose files can be used, so they are left out: how lists name the item, and why.
    var leftOut = [String: String]()
    /// The same items by the keys of the artwork above. The pack has them, so what they drew stays as it is until their
    /// artwork can be used again: nothing is taken off for them, and no other design takes their place.
    struct Lost {
        var icons = Set<String>(), documents = Set<String>(), appFiles = Set<String>(), unlisted = Set<String>()
        /// A personal pack's items for apps that are not added here, by the same names as in `items`. The editor has no rows
        /// for them.
        var beyond = Set<String>()
        /// As a personal pack stores them and the editor names them.
        var items: Set<String> { icons.union(documents).union(unlisted.map { sharedFileArt + $0 }) }
    }
    var lost = Lost()
}
@dynamicMemberLookup struct Pack {
    typealias Lost = PackArt.Lost
    let id: String
    let name: String
    let author: String
    /// The files of a published pack are looked at when something of its art is first asked for: the lists have many packs, and
    /// the window draws two.
    private(set) var art: Later<PackArt>
    subscript<T>(dynamicMember part: WritableKeyPath<PackArt, T>) -> T {
        get { art.value[keyPath: part] }
        set {
            var new = art.value
            new[keyPath: part] = newValue
            art = Later { new }
        }
    }
    var personal = false
    var status = "Local"
    var canApps = true
    var canFiles = false
    var hasPreview = false
    // The artwork in a published pack's FileTypes folder has a strip of its own.
    var hasFilePreview = false
    var previousIDs = [String]()
    /// Every app beyond ArtCraft's that is not added here and that the pack has an icon for, and every one it has file art for,
    /// also where that art is not on this Mac or can't be used.
    var beyondIconApps = Set<String>(), beyondFileApps = Set<String>()
    var beyondApps: Set<String> { beyondIconApps.union(beyondFileApps) }
    /// A published pack for people who customize icons beyond ArtCraft's. The lists show it only while that setting is on.
    var expanded = false
    /// What the helper says of a published pack, as one number.
    var said = 0
    /// Why an app or a file gets nothing from a pack that has lost its artwork for it.
    static let lostReason = "Its artwork in this pack is missing or can’t be read"
    /// Whether the pack has icons for the apps BetterIcon changes here, and art for their files, also where it has lost them.
    /// Without, all it can have is art for apps that are not added.
    var hasIcons: Bool { !self.icons.isEmpty || !self.lost.icons.isEmpty }
    var hasFileArt: Bool {
        let art = art.value, lost = art.lost
        return !art.documents.isEmpty || !art.appFiles.isEmpty || !art.unlisted.isEmpty || !lost.documents.isEmpty || !lost.appFiles.isEmpty || !lost.unlisted.isEmpty
    }
    var canPreview: Bool { hasPreview || !self.icons.isEmpty || !self.documents.isEmpty || !self.appFiles.isEmpty || !self.beyondIcons.isEmpty }
    /// The file type list shows a pack's file artwork. A pack of file artwork alone has one published strip.
    var canFilePreview: Bool {
        hasFilePreview || (hasPreview && !canApps)
            || canFiles && (!self.documents.isEmpty || !self.appFiles.isEmpty || !self.unlisted.isEmpty || !self.beyondFiles.isEmpty)
    }
    var model: [String: Any] {
        ["id": id, "title": title, "name": shortTitle, "author": author, "status": isDefault ? "Default" : status, "default": isDefault,
         "personal": personal, "expanded": expanded, "canApps": canApps, "canFiles": canFiles || isDefault, "hasPreview": canPreview,
         "hasFilePreview": canFilePreview,
         // The apps beyond ArtCraft's that the pack has an icon for and that are not added here: the page counts them.
         "beyond": beyondIconApps.count]
    }
    var isDefault: Bool { id == "ArtCraft/Default" }
    /// The name with its creator's. That a pack is the user's own the lists show by themselves.
    var title: String { isDefault ? name : name == "Root" && !personal ? author : shortTitle + (author.isEmpty ? "" : " / " + author) }
    /// The name alone, for a sentence. The folder of a published file type pack says so, as Skewd_filetypes does. Its list does too.
    var shortTitle: String { personal ? name : name == "Root" ? author : name.hasSuffix("_filetypes") ? String(name.dropLast(10)) : name }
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
        let names = self.leftOut.keys.filter { isFile($0) == files }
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
        return "Left out: \(shown). \(self.leftOut[sorted[0]] ?? "")"
    }
}

extension Pack {
    init(
        id: String, name: String, author: String, icons: [String: URL], personal: Bool = false, documents: [String: URL] = [:],
        appFiles: [String: URL] = [:], status: String = "Local", canApps: Bool = true, canFiles: Bool = false, unlisted: [String: URL] = [:],
        leftOut: [String: String] = [:], lost: Lost = Lost()
    ) {
        let art = PackArt(icons: icons, documents: documents, appFiles: appFiles, unlisted: unlisted, leftOut: leftOut, lost: lost)
        self.init(
            id: id, name: name, author: author, art: Later { art }, personal: personal, status: status, canApps: canApps, canFiles: canFiles)
    }
}

/// One color scheme per BetterIcon app icon, exported from the Windows app.
struct Themes {
    static let styles = ["clay", "copper", "mauve", "ochre", "sage", "slate", "stone", "teal", "cobalt", "crimson", "emerald", "fuchsia", "tangerine", "violet", "grayscale", "contrast"]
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
    /// The apps folders the last Apply left out because they did not answer, as paths. They wait for the next Apply too: its
    /// review had none of their apps.
    var appliedWithout: [String]?
    /// The locations a Restore of all apps has begun in, until it has ended. Where it was cut off, as by a forced quit, what it
    /// restored stays so: no app there gets the pack by itself until the next Apply.
    var restoring: [String]?
    /// Copies that keep their original icon wherever they go.
    var restoredApps: [RestoredApp]?
    /// The pack Apply file icons used last, or the default one once a Restore had left no file with an icon of BetterIcon's that it
    /// knows of. Nil while nothing was applied, and where it is not known.
    var appliedFiles: String?
    /// The folders, and the files chosen beside them, that got icons, until these are off again. The list is there, if empty, from
    /// the first such Apply on: an icon goes along with a file that is moved or copied, so there can be some anywhere after that.
    var filePlaces: [FilePlace]?
    /// The published packs the user has seen in a list, each with whether it had an update then. Others are new to them.
    var seenPacks: [String: Bool]?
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
    /// known by its name in the Launcher, with "dev:" in front for a developer build. Where two apps have one name, each is
    /// known by "at:" and its bundle's path; the name alone then means both. Nil or empty: none is hidden, and the apps are
    /// in their usual order.
    var hiddenApps: [String]?
    var appOrder: [String]?
    /// The names the user gave apps in the Launcher, by the same keys. Nil or empty: each has its own.
    var launcherNames: [String: String]?
    /// Whether BetterIcon looks for a newer version of itself. Nil is on.
    var checkForUpdates: Bool?
    /// A version the user chose to skip. Update available stays away until a later one comes out.
    var skippedUpdate: String?
    /// The pack a build that carried every pack opened with. A saved choice of it may never have been made by the user.
    static let openingPack = "Craft-Icons-Zach/Cardboard"
    var selected = Preferences.openingPack
    var size = 48
    /// The size of the text and the buttons at the bottom of the window, in percent: 70 to 160 in tens. Nil is 100.
    var footerSize: Int?
    static func footer(_ size: Int) -> Int { (min(160, max(70, size)) + 5) / 10 * 10 }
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
        // Folders can have such icons on their files, and nobody knows which.
        fresh.filePlaces = []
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
        if plan.only == nil { restoring = nil }
        if plan.restore {
            guard !result.changed.isEmpty || !result.defaults.isEmpty else { return }
            guard plan.only == nil else {
                // An app restored on its own keeps its original icon, also as a renamed, moved or duplicated copy. A Restore
                // of a location takes that location out of the covered ones instead.
                remember(plan.rows.filter { result.defaults.contains($0.app.url.path) })
                return
            }
            if !result.othersKept {
                useOriginals()
            } else if let scope = plan.scope {
                // The restored location no longer gets the pack. New apps elsewhere still do.
                let covered = appliedScopes.map { Set($0.compactMap(Scope.init(rawValue:))) } ?? every
                appliedScopes = covered.subtracting([scope]).map(\.rawValue).sorted()
            } else {
                // Every location was restored, but for the copies in a place that did not answer. The pack stays applied
                // for these alone.
                appliedScopes = []
                appliedFolders = []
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
                let without = plan.left.filter { $0.kind != .apps }.map(\.id)
                appliedWithout = without.isEmpty ? nil : without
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
    /// Icons chosen for some apps were put on these, from the pack they were saved in. What the tiles of the others showed until now, they
    /// keep showing: their recorded artwork stays, also where the pack was edited since without an Apply, and an app with none recorded
    /// takes the pack's, as its tile showed it.
    mutating func noteChosen(_ plan: Review, _ result: IconResult, pack: Pack) {
        let earlier = appliedArt ?? [:]
        noteApplied(plan, result, pack: pack)
        var art = earlier.merging(pack.icons.mapValues(\.path)) { kept, _ in kept }
        for row in plan.rows where result.changed.contains(row.app.url.path) { art[row.app.craft] = pack.icons[row.app.craft]?.path }
        appliedArt = art
    }
    /// The original icons are in use: no pack is.
    mutating func useOriginals() {
        appliedPack = Pack.defaults.id
        appliedArt = nil
        // No location gets new apps the pack until the next Apply records its own.
        appliedScopes = []
        appliedFolders = []
    }
    /// Records of icons followed renamed and moved apps to other paths (AppIcons.follow), and what is known here by path does too.
    mutating func follow(_ moved: [String: String]) {
        // An earlier version took a renamed app that has BetterIcon's icon for a new one with an icon of the user's, and noted
        // that it keeps its original one.
        let original = Set(moved.filter { defaultPaths.contains($0.key) }.values), ours = Set(moved.values).subtracting(original)
        defaultPaths = defaultPaths.union(original).subtracting(ours)
        let kept = (restoredApps ?? []).filter { !ours.contains($0.path) || $0.chosen == true }
        restoredApps = kept.isEmpty ? nil : kept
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
    var coveredScopes: Set<Scope>? { appliedScopes.map { Set($0.compactMap(Scope.init(rawValue:))).subtracting(cutScopes) } }
    private var cutScopes: Set<Scope> { Set((restoring ?? []).compactMap(Scope.init(rawValue:))) }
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
    /// the user chose it in, and the one it had there before the user renamed it. An app added from one of those folders has
    /// none. A version without this key leaves it out when it saves its choices: such an app then has no tile until it is
    /// added again.
    var customAppPlaces: [String]?
    /// What identifies each of those apps. A name without a record here is one that an earlier version saved, or saved again
    /// without this key, which it does not know: which app it is gets settled anew.
    var addedApps: [AddedApp]?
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
