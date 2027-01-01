import AppKit
import Darwin
import Security

private func fileError(_ url: URL) -> Problem {
    Problem("\(url.path): \(String(cString: strerror(errno)))")
}
private let finder = "com.apple.FinderInfo"
let resourceFork = "com.apple.ResourceFork"
/// NSWorkspace.setIcon writes through the Carbon Resource Manager, which is not thread-safe: calls from two threads at once
/// corrupt its state, which crashed a probe on macOS 27 and left files without the icon they were given. BetterIcon changes
/// icons from several queues (Apply and Restore, putting app icons back, folder passes and the folder watcher), so every call
/// goes through here, one at a time. Most icons need none: FinderIcon.write puts them on.
private let iconChanges = NSLock()
func setFinderIcon(_ image: NSImage?, _ path: String) -> Bool {
    iconChanges.lock()
    defer { iconChanges.unlock() }
    return NSWorkspace.shared.setIcon(image, forFile: path, options: [])
}
/// The answer for each of these, all worked out at once on every processor.
func together<T, U>(_ items: [T], _ work: (T) -> U) -> [U] {
    var answers = [U?](repeating: nil, count: items.count)
    let lock = NSLock()
    DispatchQueue.concurrentPerform(iterations: items.count) { at in
        let answer = autoreleasepool { work(items[at]) }
        lock.lock()
        answers[at] = answer
        lock.unlock()
    }
    return answers.map { $0! }
}
func attribute(_ name: String, _ file: URL) throws -> Data? {
    let n = getxattr(file.path, name, nil, 0, 0, XATTR_NOFOLLOW)
    if n < 0 && errno == ENOATTR { return nil }
    guard n >= 0 else { throw fileError(file) }
    guard n <= 64 * 1024 * 1024 else { throw Problem("Existing icon metadata exceeds 64 MB at \(file.path).") }
    var bytes = Data(count: n)
    let actual = bytes.withUnsafeMutableBytes { getxattr(file.path, name, $0.baseAddress, n, 0, XATTR_NOFOLLOW) }
    guard actual == n else { throw Problem("Icon metadata changed while reading \(file.lastPathComponent).") }
    return bytes
}
func putAttribute(_ name: String, _ data: Data?, _ file: URL) throws {
    if let data {
        let status = data.withUnsafeBytes {
            setxattr(file.path, name, $0.baseAddress, data.count, 0, XATTR_NOFOLLOW)
        }
        guard status == 0 else { throw fileError(file) }
    } else if removexattr(file.path, name, XATTR_NOFOLLOW) != 0 && errno != ENOATTR {
        throw fileError(file)
    }
}
/// Write a file's whole resource fork, or remove it. setxattr writes a resource fork over the one in place without
/// truncating it, so a shorter fork would keep the tail of the longer one: the old fork goes first.
func putResourceFork(_ fork: Data?, _ file: URL) throws {
    if let fork, getxattr(file.path, resourceFork, nil, 0, 0, XATTR_NOFOLLOW) <= fork.count {
        return try putAttribute(resourceFork, fork, file)
    }
    try putAttribute(resourceFork, nil, file)
    if let fork { try putAttribute(resourceFork, fork, file) }
}
func customFlag(_ file: URL) throws -> Bool {
    guard let info = try attribute(finder, file) else { return false }
    guard info.count == 32 else { throw Problem("Unrecognized Finder metadata at \(file.path).") }
    return info[8] & 4 != 0
}
private func setFlag(_ value: Bool, _ file: URL) throws {
    var info = try attribute(finder, file) ?? Data(count: 32)
    guard info.count == 32 else { throw Problem("Unrecognized Finder metadata.") }
    if value { info[8] |= 4 } else { info[8] &= ~4 }
    try putAttribute(finder, info.allSatisfy { $0 == 0 } ? nil : info, file)
}
/// Whether a resource fork holds nothing but a custom icon: no resources at all, as setIcon leaves one after it removes a
/// custom icon, or only 'icns' resources.
func iconOnlyResourceFork(_ fork: Data) -> Bool {
    let data = [UInt8](fork)
    guard data.count >= 16 else { return data.isEmpty }
    func word(_ p: Int) -> Int { Int(data[p]) << 8 | Int(data[p + 1]) }
    func long(_ p: Int) -> Int { word(p) << 16 | word(p + 2) }
    let map = long(4), length = long(12)
    guard length >= 30, map >= 16, map <= data.count - length else { return false }
    let end = map + length
    let types = map + word(map + 24)
    guard types >= map + 28, types <= end - 2 else { return false }
    // The type list holds the number of types less one, so no type at all reads as 0xFFFF.
    if word(types) == 0xFFFF { return true }
    let count = word(types) + 1
    guard count <= (end - types - 2) / 8 else { return false }
    return (0..<count).allSatisfy { i in
        let type = types + 2 + i * 8
        return Array(data[type..<type + 4]) == Array("icns".utf8)
    }
}
/// The icon family in a resource fork: the data of its first 'icns' resource, as setIcon and Finder store it.
func iconFamily(inFork fork: Data) -> Data? {
    let data = [UInt8](fork)
    guard data.count >= 16 else { return nil }
    func word(_ p: Int) -> Int { Int(data[p]) << 8 | Int(data[p + 1]) }
    func long(_ p: Int) -> Int { word(p) << 16 | word(p + 2) }
    let start = long(0), map = long(4), length = long(12)
    guard start >= 16, length >= 30, map >= 16, map <= data.count - length else { return nil }
    let end = map + length
    let types = map + word(map + 24)
    guard types >= map + 28, types <= end - 2 else { return nil }
    let count = word(types) + 1
    guard count <= (end - types - 2) / 8 else { return nil }
    for i in 0..<count {
        let type = types + 2 + i * 8
        guard Array(data[type..<type + 4]) == Array("icns".utf8) else { continue }
        let refs = types + word(type + 6)
        guard refs >= types, refs <= end - 12 else { return nil }
        let at = start + (Int(data[refs + 5]) << 16 | Int(data[refs + 6]) << 8 | Int(data[refs + 7]))
        guard at <= data.count - 4 else { return nil }
        let size = long(at)
        guard size > 0, size <= data.count - at - 4 else { return nil }
        return Data(data[at + 4..<at + 4 + size])
    }
    return nil
}

// A folder's custom icon lives outside Contents. Finder aliases store it in
// their own resource fork, which can also contain alias information.
struct FinderIcon: Codable, Equatable {
    let custom: Bool
    let file: Data?
    let fork: Data?
    let flags: Data?
    /// No custom icon at all.
    static let none = FinderIcon(custom: false, file: nil, fork: nil, flags: nil)
    /// An app's custom icon: the fork of an empty, invisible Icon\r.
    static func made(_ fork: Data) -> FinderIcon {
        FinderIcon(custom: true, file: Data(), fork: fork, flags: Data(count: 8) + [0x40] + Data(count: 23))
    }
    static func capture(_ target: URL, alias: Bool) throws -> FinderIcon {
        let flag = try customFlag(target)
        if alias {
            return FinderIcon(custom: flag, file: nil, fork: try attribute(resourceFork, target), flags: nil)
        }
        let child = target.appendingPathComponent("Icon\r")
        var st = stat()
        if lstat(child.path, &st) != 0 {
            guard errno == ENOENT else { throw fileError(child) }
            return FinderIcon(custom: flag, file: nil, fork: nil, flags: nil)
        }
        guard st.st_mode & S_IFMT == S_IFREG, st.st_nlink == 1, st.st_size <= 64 * 1024 * 1024 else {
            throw Problem("The existing icon file at \(target.path) cannot be safely changed.")
        }
        return FinderIcon(
            custom: flag, file: try Data(contentsOf: child), fork: try attribute(resourceFork, child),
            flags: try attribute(finder, child))
    }
    // A custom-icon flag with no icon data is a half-finished change. Finder then draws a
    // generic icon, and there is no artwork left to preserve.
    var unfinished: Bool { custom && file == nil && fork == nil }
    /// No custom icon at all, the state in which an update delivers a fresh copy of an app.
    var clean: Bool { !custom && file == nil }
    /// The icon artwork itself, without the bookkeeping around it.
    var family: Data? { fork.flatMap(iconFamily(inFork:)) }
    private func fingerprint(_ resource: Data?) -> String {
        digest(
            Data(
                ([custom ? "1" : "0"] + [file, resource, flags].map { $0.map(digest) ?? "-" }).joined(
                    separator: "/"
                ).utf8))
    }
    var signature: String { fingerprint(fork) }
    var artworkSignature: String {
        // Resource Manager writes process-local handles and file reference
        // numbers into the map. Artwork and every resource payload must match.
        // Originals and post-write conflict checks still use all original bytes.
        guard var data = fork, data.count >= 16 else { return signature }
        func word(_ p: Int) -> Int { Int(data[p]) << 8 | Int(data[p + 1]) }
        func long(_ p: Int) -> Int { word(p) << 16 | word(p + 2) }
        let map = long(4)
        let length = long(12)
        guard length >= 30, map >= 16, map <= data.count - length else { return signature }
        let end = map + length
        let types = map + word(map + 24)
        guard types >= map + 28, types <= end - 2 else { return signature }
        let count = word(types) + 1
        guard count <= (end - types - 2) / 8 else { return signature }
        data.resetBytes(in: map + 16..<map + 22)
        for i in 0..<count {
            let type = types + 2 + i * 8
            let n = word(type + 4) + 1
            let refs = types + word(type + 6)
            guard refs >= types, refs <= end, n <= (end - refs) / 12 else { return signature }
            for k in 0..<n {
                let p = refs + 12 * k + 8
                data.resetBytes(in: p..<p + 4)
            }
        }
        return fingerprint(data)
    }
    /// Where an app's next icon is made. macOS takes an app for a damaged one while there is anything but Icon\r beside its Contents.
    static func aside(_ app: URL) -> URL { app.appendingPathComponent(".BetterIcon-Icon") }
    /// Give an item this icon. When that fails, as on a disk without room, the item keeps the one it had.
    func write(_ target: URL, alias: Bool) throws {
        let before = try Self.capture(target, alias: alias)
        do { try put(target, alias: alias) } catch {
            if (try? Self.capture(target, alias: alias)) != before { try? before.put(target, alias: alias) }
            throw error
        }
    }
    private func put(_ target: URL, alias: Bool) throws {
        if alias {
            // The flag alone is known as the part of a change that was cut short (drift), and an icon alone is not.
            if custom { try setFlag(true, target) }
            // A document's or a Finder alias's own icon is often smaller than the one BetterIcon put there.
            try putResourceFork(fork, target)
        } else {
            // BetterIcon can be ended at any moment. A part of an icon is known as such while the app's flag is off (drift). With the
            // flag on it would seem to be the user's own: the next icon is made whole beside the one that shows, and takes its place.
            let child = target.appendingPathComponent("Icon\r"), aside = Self.aside(target), next = try customFlag(target) ? aside : child
            unlink(aside.path)
            defer { unlink(aside.path) }
            if let file {
                try file.write(to: next)
                try putResourceFork(fork, next)
                try putAttribute(finder, flags, next)
                guard next == child || rename(next.path, child.path) == 0 else { throw fileError(child) }
            } else if fm.fileExists(atPath: child.path) {
                try fm.removeItem(at: child)
            }
        }
        try setFlag(custom, target)
    }
}

/// A record that no longer describes its app: an update replaced the copy it was made for, or the custom
/// icon was removed outside BetterIcon. Apply starts afresh and Restore has nothing left to undo.
enum StaleRecord: Equatable { case updated, removed }
/// Why an Apply or a Restore leaves an app as it is.
enum Stays: Equatable {
    /// The pack has no icon for it. Nobody waits for it to change.
    case noIcon
    /// It has another icon, which stays.
    case ownIcon
    /// This account may not change it.
    case noAccess
    /// macOS declined the change, most often for want of App Management permission.
    case refused
    /// BetterIcon's record of the icon it put there is damaged.
    case unread
    /// Anything else, in words that go on after "Stays: ".
    case because(String)
    var words: String {
        switch self {
        case .noIcon: return "the pack has no icon for it"
        case .ownIcon: return "it has an icon that BetterIcon didn’t give it"
        case .noAccess: return "this account needs write access"
        case .refused: return "macOS didn’t allow it"
        case .unread: return "its record can’t be read"
        case .because(let why): return why
        }
    }
    /// The pack has lost its artwork for it.
    static let lost = because(phrase(Pack.lostReason))
    /// It was chosen as a file and is none that can have an icon of its own type.
    static let noDocument = because("a package, an app or a link")
    /// A file has resource data without an icon, as some programs leave there. An icon goes into the same place.
    static let otherData = because("an icon would replace other data in it")
    /// What an error says, in such words.
    static func of(_ error: Error) -> Stays { .because(phrase(error.localizedDescription)) }
    /// A sentence as a part of another one: "The app was moved." becomes "the app was moved".
    static func phrase(_ sentence: String) -> String {
        var text = sentence.trimmingCharacters(in: .whitespacesAndNewlines)
        while text.hasSuffix(".") { text.removeLast() }
        // A name such as BetterIcon or macOS keeps its letters.
        guard let word = text.split(separator: " ").first, word.dropFirst().allSatisfy({ !$0.isUppercase }) else { return text }
        return text.prefix(1).lowercased() + text.dropFirst()
    }
}
struct ReviewRow: Equatable {
    let app: AppEntry
    var message: String
    var identity = "", before = "", record = "", artHash = ""
    var art: URL?
    var change = false
    /// It has this very icon already, as BetterIcon put it there: a change would make no difference.
    var current = false
    /// Why it does not change, but for an app that has its original icon already.
    var stays: Stays?
    var alreadyDefault = false
    var stale: StaleRecord?
    /// Another icon is in place, so BetterIcon leaves the app alone, now and after its updates.
    var preserved = false
    /// The icon shows in the Launcher only, and nothing changes on the app itself: this account may not change it.
    var launcher = false
    /// Whether a Restore finds an icon of BetterIcon's on it, also one that has to stay for now.
    var isOurs: Bool { change || stays == .unread || stays != nil && !record.isEmpty && !preserved }
    /// Whether the icon it has now becomes its original one, as BetterIcon has no record that describes it.
    var isNew: Bool { record.isEmpty || stale != nil }
}
private struct IconRecord: Codable {
    var identity: String
    let original: String
    var current: String
    var pending: String?
    var intermediate: String?
    let preview: String
    // Where the record belongs and what it applied, so an icon can come back after an update. A record
    // written before these existed has none of them until the first check fills them in.
    var path: String?
    var bundleID: String?
    /// CFBundleVersion, read from the Info.plist file.
    var version: String?
    /// SHA-256 of the artwork BetterIcon put on this copy. A private copy is kept in the artwork folder.
    var art: String?
    /// The icon file as BetterIcon last saw it: inode, size, change times and resource fork length. While the file
    /// is as BetterIcon left it, a check reads no icon data. Another icon, even one pasted over BetterIcon's, changes it.
    var iconFile: String?
    /// BetterIcon gave way on this copy, and why: "icon" when the user gave it another icon, "restore" when they asked
    /// for its original icon and the Restore could not happen. Its icon is never put back by itself, now or after an
    /// update.
    var gaveWay: String?
    /// Whether the artwork was put on at the size of the system's app icons. Versions up to 1.36.1 drew it to the edge of
    /// the icon, and their records do not have this.
    var sized: Bool?
    /// What the pending change does: apply, reapply (after an update) or restore.
    var intent: String?
    /// The artwork shows in the Launcher only. This account may not change the app, as one from the App Store, so nothing of
    /// BetterIcon's is on it.
    var launcher: Bool?
    /// The places the app has left, renamed or moved. A new version that is installed in one of them later gets the icon as after
    /// an update, which versions up to 1.41 did by leaving the record there. None are left once the user gives the app another
    /// icon where it is now: that says nothing of a new version, which is a new app then.
    var former: [String]?
}
/// The app or alias a record of an icon is about.
struct RecordedApp: Equatable {
    /// Where it was, its bundle ID, and which file it was there (fileID).
    let path: String, bundleID: String, file: UInt64?
    /// Whether BetterIcon means it to keep its icon: it has not given way on it, and no Restore of it is pending.
    let keeps: Bool
    var name: String { URL(fileURLWithPath: path, isDirectory: true).deletingPathExtension().lastPathComponent }
    /// An app, and not an alias of one.
    var isApp: Bool { path.lowercased().hasSuffix(".app") }
    /// Whether it is still there, in whatever version. This looks at the disk it is on, which can fail to answer.
    var isThere: Bool {
        isApp ? AppCatalog.appID(URL(fileURLWithPath: path, isDirectory: true)).map { sameID($0, bundleID) } == true : fileID(path) != nil
    }
}
/// Why an app that had BetterIcon's icon keeps its original icon from now on.
enum KeptOriginal: Hashable {
    /// Its custom icon was removed outside BetterIcon, for example in Finder.
    case removed
    /// An update dropped the icon the user had given it in place of BetterIcon's.
    case ownIcon
    /// The user asked for the original icon in a Restore that macOS declined or that could not finish.
    case restore
}
/// What one pass of `AppIcons.reconcile` did.
struct Reconciled {
    /// Apps an update had replaced, now carrying their artwork again.
    var restored = [AppEntry]()
    /// Apps on which a change BetterIcon had prepared never arrived, for example because macOS refused it. They now
    /// carry the icon.
    var finished = [AppEntry]()
    /// Apps that keep their original icon from now on, like an app restored on its own: the caller adds them to the
    /// preferences' defaultPaths. `reasons` says why for each.
    var optedOut = [String]()
    var reasons = [String: KeptOriginal]()
    /// Apps that now carry another custom icon. BetterIcon leaves them alone, also after their updates.
    var yielded = [String]()
    /// Apps in the middle of an update, or missing for the moment. Check them again shortly.
    var waiting = [String]()
    /// macOS refused the icon change: the app's path and the identity of the copy that refused.
    var declined = [String: String]()
    var errors = [String]()
    /// The apps among `errors`, with the message for each.
    var failed = [String: String]()
    /// Those of `declined` and `failed` whose change was an Apply that never reached the app, not an update.
    var applying = Set<String>()
    /// Apps whose icon an earlier version had drawn larger than the system's app icons, now at their size.
    var resized = [AppEntry]()
    /// Apps an update had replaced by a copy that this account may not change. Their icon shows in the Launcher only from now on.
    var narrowed = [AppEntry]()
    /// New apps that got the applied pack by themselves.
    var adopted = [AppEntry]()
    /// New apps that keep their own icon from now on: they arrived with a custom icon BetterIcon did not set, or they are
    /// a renamed, moved or duplicated copy of an app that keeps its original icon. The caller adds them to the
    /// preferences' defaultPaths, as it does `optedOut`, without a word on the status line.
    var leftAlone = [String]()
    /// The copies among `optedOut` and `leftAlone`, with what identifies each, for the preferences' restoredApps.
    var forgotten = [RestoredApp]()
    /// Apps that were renamed or moved, whose records followed them: the path each had, and the one it has now.
    var moved = [String: String]()
}
/// New ArtCraft apps get the applied pack by themselves, the way Apply gives it: an app with no record, in a location
/// the last Apply covered, that carries no custom icon of its own.
struct Adoption {
    /// The applied pack and its artwork, by app.
    let pack: String
    let art: [String: URL]
    /// The locations the last Apply covered.
    let scopes: Set<Scope>
    /// The apps folders the last Apply covered: the standard ones and the folders included then. An app elsewhere, such
    /// as one running from a build folder or one in a folder included since, is left alone.
    let roots: [(url: URL, topLevel: Bool)]
    /// Copies that keep their original icon wherever they go.
    var kept = [RestoredApp]()
    /// Whether the app lies in a covered location, directly inside a top-level folder such as the Desktop.
    func covers(_ app: AppEntry) -> Bool {
        guard !app.isDocument, !app.isAlias, scopes.contains(app.scope), art[app.craft] != nil else { return false }
        let path = app.url.standardizedFileURL.path
        return roots.contains { root in
            let base = root.url.standardizedFileURL.path
            guard path.hasPrefix(base + "/") else { return false }
            return !root.topLevel || !path.dropFirst(base.count + 1).contains("/")
        }
    }
    /// Whether the app is a copy of one that keeps its original icon, as long as no Apply has given that app the pack
    /// since: the same bundle, renamed or moved, or a duplicate of an app the user restored on its own.
    func keepsOriginal(_ app: AppEntry) -> Bool {
        let copy = fileCopy(app.url.path)
        return kept.contains { (copy != nil && $0.copy == copy) || ($0.chosen == true && $0.bundleID == app.bundleID) }
    }
}
/// What the Launcher draws for a copy BetterIcon holds a record of.
enum LauncherArt: Equatable {
    /// The icon the copy has now: BetterIcon means it to carry an icon it does not have yet, or gave way to another icon
    /// on it, or the user asked for its original icon.
    case own
    /// The artwork BetterIcon put on the copy: its SHA-256, and BetterIcon's private copy of it when that is present.
    case kept(String, URL?)
}
struct Review {
    let rows: [ReviewRow]
    /// One location, or every location when nil.
    let scope: Scope?
    let restore: Bool
    /// These apps alone, by their keys, or every app when nil.
    let only: Set<String>?
    /// The places that did not answer when the apps were looked for. The rows have none of their apps.
    var left = [AppCatalog.Place]()
    /// What AppIcons.pictures gives for the rows.
    var pictures = [String: Later<Data?>]()
}
/// The apps or files, or their icons, are not as they were when the user was asked. Nothing was changed.
struct AppsChanged: LocalizedError {
    var errorDescription: String? { "Something changed in the meantime, so no icons changed. Try again." }
}
struct IconResult {
    var changed = [String](), defaults = [String](), errors = [String]()
    /// The apps among `errors`, with why each stays as it was.
    var failed = [String: Stays]()
    /// Apps on which macOS declined the change, usually for lack of App Management permission.
    var declined = [String]()
    /// After a Restore of one location, or one that a place did not answer to: apps elsewhere still carry icons BetterIcon
    /// keeps up, so the applied pack stays in place for them.
    var othersKept = false
}
/// What happened to an app since BetterIcon last changed it.
private enum Drift: Equatable {
    /// BetterIcon's record still describes the app, possibly with an interrupted write.
    case intact
    /// Another copy of the same app still carries BetterIcon's icon, as when a Finder alias's app was updated.
    case moved
    /// A fresh copy of the same app without any custom icon: an update dropped the icon.
    case updated
    /// The same copy with its custom icon removed outside BetterIcon.
    case removed
    /// Another icon is in place now. It is preserved.
    case changed
}
/// What a change BetterIcon prepares does. A record keeps it until the change has arrived.
private enum Intent: String {
    case apply, reapply, restore
}

final class AppIcons {
    let root: URL
    /// Writes an icon on the app itself, or on a file, by its path. The checks replace it to stand in for macOS refusing the
    /// change, as it does when BetterIcon is not allowed under App Management.
    var writeIcon: (FinderIcon, String) -> Bool = { icon, path in
        let target = URL(fileURLWithPath: path)
        return (try? icon.write(target, alias: !target.hasDirectoryPath)) != nil
    }
    /// Whether artwork goes on apps at the size of the system's app icons. The checks turn it off to stand in for a
    /// version up to 1.36.1.
    var sizesArtwork = true
    init(_ root: URL) { self.root = root }
    private var lockURL: URL { root.appendingPathComponent("operations.lock") }
    private func key(_ app: AppEntry) -> String { digest(Data(app.url.path.utf8)) }
    private func recordURL(_ app: AppEntry) -> URL { root.appendingPathComponent("records/\(key(app)).json") }
    private func previewURL(_ id: String) -> URL { root.appendingPathComponent("originals/\(id).png") }
    private func stateURL(_ id: String) -> URL { root.appendingPathComponent("originals/\(id).plist") }
    private func readRecord(_ app: AppEntry) throws -> IconRecord? {
        let url = recordURL(app)
        guard fm.fileExists(atPath: url.path) else { return nil }
        func valid(_ hash: String) -> Bool { hash.count == 64 && hash.allSatisfy(\.isHexDigit) }
        guard var r = try? JSONDecoder().decode(IconRecord.self, from: Data(contentsOf: url)),
            [r.original, r.current, r.preview, r.pending, r.intermediate].allSatisfy({ $0.map(valid) ?? true })
        else { throw Problem("BetterIcon’s record of this icon is damaged, so it is left as it is.") }
        // The record goes by the path, where another app can be by now. That one has no record: this is of the app that left,
        // which can turn up in another place.
        if !app.isDocument, let id = Self.bundleID(of: r), !sameID(id, app.bundleID), Self.file(of: r) != fileID(app.url.path) { return nil }
        // The artwork reference only helps after an update. A damaged one is dropped, never fatal.
        if let art = r.art, !valid(art) { r.art = nil }
        if let intent = r.intent, Intent(rawValue: intent) == nil { r.intent = nil }
        if let reason = r.gaveWay, reason != "restore" { r.gaveWay = "icon" }
        return r
    }
    /// Whether BetterIcon holds a record for the app at this path, present or not.
    func hasRecord(_ path: String) -> Bool {
        fm.fileExists(atPath: root.appendingPathComponent("records/\(digest(Data(path.utf8))).json").path)
    }
    /// Whether BetterIcon holds any record here, and when one last came, changed or went.
    var hasRecords: Bool {
        ((try? fm.contentsOfDirectory(atPath: root.appendingPathComponent("records").path)) ?? []).contains { $0.hasSuffix(".json") }
    }
    var recordsChanged: Date? {
        (try? fm.attributesOfItem(atPath: root.appendingPathComponent("records").path))?[.modificationDate] as? Date
    }
    /// Each record that says where its app is, by that path. Only BetterIcon's own files are read. A record from before
    /// BetterIcon noted the path names no app.
    private func records() -> [(app: RecordedApp, record: IconRecord)] {
        let folder = root.appendingPathComponent("records")
        return ((try? fm.contentsOfDirectory(atPath: folder.path)) ?? []).compactMap { name -> (app: RecordedApp, record: IconRecord)? in
            guard name.hasSuffix(".json"), let data = try? Data(contentsOf: folder.appendingPathComponent(name)),
                let rec = try? JSONDecoder().decode(IconRecord.self, from: data), let path = rec.path,
                digest(Data(path.utf8)) + ".json" == name, let id = Self.bundleID(of: rec)
            else { return nil }
            return (RecordedApp(path: path, bundleID: id, file: Self.file(of: rec), keeps: rec.gaveWay == nil && !restoring(rec)), rec)
        }.sorted { $0.app.path < $1.app.path }
    }
    /// Which file the app of a record was (fileID).
    private static func file(of rec: IconRecord) -> UInt64? {
        let parts = rec.identity.split(separator: "/", omittingEmptySubsequences: false)
        return parts.count > 1 ? UInt64(parts[1]) : nil
    }
    /// The apps and aliases this store has a record of.
    func recorded() -> [RecordedApp] { records().map(\.app) }
    /// Whether an app bundle has the very icon on it that BetterIcon put on the app that was at this path.
    func wears(_ bundle: URL, _ path: String) -> Bool {
        guard let rec = records().first(where: { $0.app.path == path })?.record else { return false }
        return Self.wears(bundle, alias: false, rec)
    }
    private static func wears(_ target: URL, alias: Bool, _ rec: IconRecord) -> Bool {
        guard let icon = try? FinderIcon.capture(target, alias: alias), !icon.clean else { return false }
        return rec.current == icon.signature || rec.pending == icon.artworkSignature
    }
    /// An app that was renamed or moved is still the same file, but its record goes by the path it had. Here the records follow
    /// these apps: by the file and the bundle ID, or onto another disk, where a moved app is another file, by the very icon
    /// BetterIcon put on it. `told` is where the user found apps: the path a record has, and the one its app has now. Without
    /// this, the app would seem to have an icon of the user's own, and Apply would take BetterIcon's icon for the original one.
    /// Where another copy is in the place of an app that is none of these, such as a new version, the record goes along with the
    /// one that left to where macOS knows it, so its own icon can still come back. A new version that comes to the place later
    /// gets the record too. Returns the old and the new path of each of these apps that moved.
    @discardableResult func follow(_ apps: [AppEntry], told: [String: String] = [:], wait: TimeInterval = 0) throws -> [String: String] {
        guard !movers(apps, told).isEmpty else { return [:] }
        return try withOperationsLock(wait: wait) {
            let moves = movers(apps, told), left = Set(moves.map(\.from)), taken = Set(moves.map(\.app.url.path))
            // One app can have taken another's place. The record of the one that left is safe first then.
            for move in moves.filter({ !left.contains($0.app.url.path) }) + moves.filter({ left.contains($0.app.url.path) }) {
                var rec = move.record
                rec.path = move.app.url.path
                rec.former = move.stays ? nil : ((rec.former ?? []) + [move.from]).filter { !taken.contains($0) }
                try save(rec, at: recordURL(move.app))
                // A new version in a place this app had left has a record of its own now. Once: a Restore of it holds.
                if move.stays, move.record.former?.contains(move.app.url.path) == true, !taken.contains(move.from) {
                    rec = move.record
                    rec.former?.removeAll(where: taken.contains)
                    try save(rec, at: root.appendingPathComponent("records/\(digest(Data(move.from.utf8))).json"))
                }
            }
            for move in moves where !move.stays && !taken.contains(move.from) {
                try fm.removeItem(at: root.appendingPathComponent("records/\(digest(Data(move.from.utf8))).json"))
            }
            let asked = Set(apps.map(\.url.path))
            return Dictionary(moves.map { ($0.from, $0.app.url.path) }.filter { asked.contains($0.1) }) { first, _ in first }
        }
    }
    /// The apps whose record is still kept under the path they had. `stays`: it is needed there too.
    private func movers(_ apps: [AppEntry], _ told: [String: String]) -> [(app: AppEntry, from: String, record: IconRecord, stays: Bool)] {
        // One that still runs from the Trash was thrown away. Its record stays for a new copy that takes its place.
        let apps = apps.filter { !$0.isDocument && !AppCatalog.thrownAway($0.url) }, all = apps.isEmpty ? [] : records()
        var gone = Set<Int>(), replaced = [(index: Int, stays: Bool)]()
        // A record's place is looked at only when the record can be the app's, and not for long: a disk that does not answer
        // says nothing of an app that left it.
        func isThere(_ index: Int) -> Bool {
            let app = all[index].app
            return within(5) { app.isThere } ?? true
        }
        func holds(_ index: Int, _ file: UInt64?) -> Bool {
            let path = all[index].app.path
            return within(5) { fileID(path) == file } ?? true
        }
        let moves = apps.compactMap { app -> (app: AppEntry, from: String, record: IconRecord, stays: Bool)? in
            let path = app.url.path, own = all.firstIndex { $0.app.path == path }, file = fileID(path)
            // One that can't be read, or that does not say where its app is, stays as it is.
            guard own != nil || !hasRecord(path) else { return nil }
            // Another file is there now: a new copy, which still needs the record, or another program, which does not.
            if let own, all[own].app.isApp, all[own].app.file != file { replaced.append((own, sameID(all[own].app.bundleID, app.bundleID))) }
            let mine = all.indices.filter { index in
                let record = all[index].app
                return index != own && !gone.contains(index) && sameID(record.bundleID, app.bundleID) && record.isApp != app.isAlias
            }
            guard !mine.isEmpty else { return nil }
            // Where only the case of its name changed, most disks still find the app by the old one.
            func isCase(_ index: Int) -> Bool { all[index].app.path.lowercased() == path.lowercased() }
            var stays = false
            var found = mine.first { told[all[$0].app.path] == path }
            if found == nil, file != nil, own.map({ all[$0].app.file == file }) != true {
                found = mine.first { all[$0].app.file == file && (isCase($0) || !holds($0, file)) }
            }
            // Another copy of the app is in the old place by now, as after an install. The icon left with the old one, and
            // comes back there like after an update.
            if let found { stays = !isCase(found) && isThere(found) }
            if found == nil, own == nil {
                found = mine.first { Self.wears(app.url, alias: app.usesFileFork, all[$0].record) && !isThere($0) }
                // The app can still be where it was: on a disk that is away, or where BetterIcon can't read it.
                if let found { stays = !isGone(all[found].app.path, all[found].app.file) }
                // A new version, in a place that an app had left before this one came. The record has gone along with that app.
                if found == nil, let before = mine.first(where: { all[$0].record.former?.contains(path) == true }),
                    (try? FinderIcon.capture(app.url, alias: app.usesFileFork))?.clean == true
                {
                    return (app, all[before].app.path, all[before].record, true)
                }
            }
            guard let found else { return nil }
            gone.insert(found)
            return (app, all[found].app.path, all[found].record, stays)
        }
        return moves + replaced.filter { !gone.contains($0.index) }.compactMap { index, stays in
            let left = all[index].app
            guard let file = left.file, let there = within(5, { AppCatalog.others(left.bundleID).first { fileID($0.path) == file } }) ?? nil,
                !hasRecord(there.path), !moves.contains(where: { $0.app.url.path == there.path }), let app = AppCatalog.entry(of: there)
            else { return nil }
            return (app, left.path, all[index].record, stays)
        }
    }
    /// The app bundles in these places that BetterIcon has a record of and that are not among `apps`, those it found there.
    /// Most are none of its apps: versions up to 1.41 told added apps apart by the letters of their names, and gave Notepad the
    /// icon chosen for Notepad++. Or an ArtCraft app got a name that says nothing of it. A Restore finds such a bundle by its
    /// record, and among `bundles`, all those in these places, by its file. One whose name has the letters of an added app goes
    /// with that app.
    func strays(in places: [AppCatalog.Place], beside apps: [AppEntry], bundles: [URL]) -> [AppEntry] {
        let known = Set(apps.map(\.url.path)), added = Craft.addedApps
        var files: [UInt64: URL]?
        /// The app at this place, when it is the one the record is about.
        func entry(_ bundle: URL, _ record: RecordedApp) -> AppEntry? {
            guard !known.contains(bundle.path), let place = places.first(where: { $0.holds(bundle.path) }) else { return nil }
            let letters = Craft.customKey(record.name)
            let craft = AppCatalog.identify(bundle)?.craft ?? added.first { letters != nil && Craft.customKey($0.name) == letters }?.key
            guard let app = AppCatalog.entry(of: bundle, as: craft ?? ""), sameID(app.bundleID, record.bundleID) else { return nil }
            guard case .folder(_, let scope, _) = place.kind else { return app }
            return AppEntry(name: app.name, craft: app.craft, url: app.url, launchURL: app.launchURL, bundleID: app.bundleID, scope: scope)
        }
        return recorded().filter { $0.isApp && !known.contains($0.path) }.compactMap { record in
            if let app = entry(URL(fileURLWithPath: record.path, isDirectory: true), record) { return app }
            if files == nil { files = Dictionary(bundles.compactMap { bundle in fileID(bundle.path).map { ($0, bundle) } }) { first, _ in first } }
            return record.file.flatMap { files?[$0] }.flatMap { entry($0, record) }
        }
    }
    /// The apps at these paths could not be found to give them their own icons back, and the user went on without. BetterIcon
    /// gives way on them, so it never puts its icon on them again by itself. The records stay: a later Restore can use them.
    func giveUp(_ paths: Set<String>, wait: TimeInterval = 0) throws {
        try withOperationsLock(wait: wait) {
            for (app, record) in records() where paths.contains(app.path) && record.gaveWay == nil {
                var rec = record
                rec.gaveWay = "restore"
                try save(rec, at: root.appendingPathComponent("records/\(digest(Data(app.path.utf8))).json"))
            }
        }
    }
    /// Whether every record of this store can be read. What a damaged one needs is not known.
    func recordsReadable() -> Bool {
        let records = root.appendingPathComponent("records")
        guard fm.fileExists(atPath: records.path) else { return true }
        guard let names = try? fm.contentsOfDirectory(atPath: records.path) else { return false }
        return names.filter { $0.hasSuffix(".json") }.allSatisfy { name in
            (try? JSONDecoder().decode(IconRecord.self, from: Data(contentsOf: records.appendingPathComponent(name)))) != nil
        }
    }
    /// Whether this store of chosen files holds a record of a file of a type outside these designs: an icon BetterIcon gave
    /// it as a file of another type. A document's record names its design, or the file's own extension for such a file.
    func holdsRecords(outside designs: Set<String>) -> Bool {
        let records = root.appendingPathComponent("records")
        for name in (try? fm.contentsOfDirectory(atPath: records.path)) ?? [] where name.hasSuffix(".json") {
            guard let data = try? Data(contentsOf: records.appendingPathComponent(name)),
                let rec = try? JSONDecoder().decode(IconRecord.self, from: data),
                let design = rec.identity.split(separator: "/").last
            else { continue }
            if design.hasPrefix("."), !designs.contains(String(design)) { return true }
        }
        return false
    }
    /// The files in this store of chosen files that took an icon as files of a type outside these designs, where the
    /// record says where the file is and the file is still there.
    func documents(outside designs: Set<String>) -> [URL] {
        let records = root.appendingPathComponent("records")
        var found = [URL]()
        for name in ((try? fm.contentsOfDirectory(atPath: records.path)) ?? []).sorted() where name.hasSuffix(".json") {
            guard let data = try? Data(contentsOf: records.appendingPathComponent(name)),
                let rec = try? JSONDecoder().decode(IconRecord.self, from: data),
                let design = rec.identity.split(separator: "/").last, design.hasPrefix("."), !designs.contains(String(design)),
                let path = rec.path, digest(Data(path.utf8)) + ".json" == name, fm.fileExists(atPath: path)
            else { continue }
            found.append(URL(fileURLWithPath: path))
        }
        return found
    }
    /// Whether there is something to restore for this app, by BetterIcon's record alone. An icon it gave way to stays, and a record
    /// that can't be read says nothing.
    func canRestore(_ app: AppEntry) -> Bool {
        guard hasRecord(app.url.path) else { return false }
        do { return try readRecord(app).map { $0.gaveWay != "icon" } ?? false } catch { return true }
    }
    /// Whether one of these has an icon of BetterIcon's, and whether a Restore could take one off now.
    func left(on apps: [AppEntry]) -> (any: Bool, now: Bool) {
        var any = false
        // The window asks this with each of its states.
        for app in apps where canRestore(app) {
            let rows = review(apps: [app], pack: .defaults, scope: nil, restore: true).rows
            if rows.contains(where: \.change) { return (true, true) }
            any = any || rows.contains(where: \.isOurs)
        }
        return (any, false)
    }
    /// The files this store of chosen files has a record of, or those of them in this folder, by its real path. `unplaced`: how many
    /// records don't say where their file is, as damaged ones and those of versions up to 1.38.0.
    func chosenFiles(in folder: String? = nil) -> (files: [AppEntry], unplaced: Int) {
        let records = root.appendingPathComponent("records")
        var files = [AppEntry](), unplaced = 0
        for name in ((try? fm.contentsOfDirectory(atPath: records.path)) ?? []).sorted() where name.hasSuffix(".json") {
            guard let data = try? Data(contentsOf: records.appendingPathComponent(name)),
                let rec = try? JSONDecoder().decode(IconRecord.self, from: data), let design = rec.identity.split(separator: "/").last,
                let path = rec.path
            else {
                unplaced += 1
                continue
            }
            if let folder, !isIn(realFolderPath(path), folder) { continue }
            let file = URL(fileURLWithPath: path)
            files.append(AppEntry(
                name: file.lastPathComponent, craft: String(design), url: file, launchURL: file, bundleID: "", scope: .personal, isDocument: true))
        }
        return (files, unplaced)
    }
    /// Whether one of these files has an icon of BetterIcon's, or nil where that can't be told.
    func filesLeft() -> Bool? {
        let (files, unplaced) = chosenFiles()
        return left(on: files).any ? true : unplaced > 0 || files.contains { isAway($0.url.path) } ? nil : false
    }
    /// Whether BetterIcon keeps its icon on this copy: it holds a readable record, has not given way on it and has no
    /// Restore of it pending.
    func keepsIcon(_ app: AppEntry) -> Bool {
        guard !app.isDocument, let rec = try? readRecord(app) else { return false }
        return rec.gaveWay == nil && !restoring(rec)
    }
    /// What the Launcher draws for this copy, or nil when BetterIcon holds no record of the artwork on it.
    func launcherArt(_ app: AppEntry) -> LauncherArt? {
        guard !app.isDocument, hasRecord(app.url.path) else { return nil }
        let rec: IconRecord
        do {
            // The record can be of an app that was here before. BetterIcon has put nothing on this one then.
            guard let own = try readRecord(app) else { return .own }
            rec = own
        } catch { return nil }
        if rec.gaveWay != nil || restoring(rec) || rec.launcher != true && !hasCustomIcon(app) { return .own }
        guard let id = rec.art else { return nil }
        // The private copy is named by its checksum and written whole, so the Launcher reads no artwork to find it.
        let file = Artwork.formats.lazy.map { self.artworkFolder.appendingPathComponent(id + "." + $0) }
            .first { fm.isReadableFile(atPath: $0.path) }
        return .kept(id, file)
    }
    /// Whether an app bundle is whole: its code signature checks out, as it does once an install or a copy into the
    /// folder has finished. A Finder copy writes the bundle file by file, so a copy under way fails the check. Its main
    /// executable can exist with no bytes yet, which reads as unsigned: a bundle with a signature folder must check out.
    /// A truly unsigned app is whole once its executable holds a Mach-O header or a script's first line.
    static func complete(_ bundle: URL) -> Bool {
        var code: SecStaticCode?
        guard SecStaticCodeCreateWithPath(bundle as CFURL, [], &code) == errSecSuccess, let code else { return false }
        let status = SecStaticCodeCheckValidity(code, [], nil)
        if status == OSStatus(errSecSuccess) { return true }
        guard status == OSStatus(errSecCSUnsigned),
            !fm.fileExists(atPath: bundle.appendingPathComponent("Contents/_CodeSignature").path),
            let info = AppCatalog.bundleInfo(bundle), let exe = AppCatalog.executable(bundle, info),
            let file = FileHandle(forReadingAtPath: exe.path)
        else { return false }
        defer { try? file.close() }
        let head = [UInt8]((try? file.read(upToCount: 4)) ?? Data())
        guard head.count == 4 else { return false }
        let magic = UInt32(head[0]) << 24 | UInt32(head[1]) << 16 | UInt32(head[2]) << 8 | UInt32(head[3])
        let machO: Set<UInt32> = [0xfeed_face, 0xcefa_edfe, 0xfeed_facf, 0xcffa_edfe, 0xcafe_babe, 0xbeba_feca, 0xcafe_babf]
        return machO.contains(magic) || head.starts(with: Array("#!".utf8))
    }
    /// Whether an app can't take an icon itself. This account may not change it, as one from the App Store or one of Apple's, or it
    /// is an iPhone or iPad app: whether macOS would still open one with an icon beside its wrapped bundle is not known.
    static func isClosed(_ app: AppEntry) -> Bool {
        !app.usesFileFork && (!fm.isWritableFile(atPath: app.url.path) || AppCatalog.isWrapped(app.url))
    }
    /// Whether the app carries a custom icon BetterIcon holds no record of: the user's own, or another tool's.
    func carriesOwnIcon(_ app: AppEntry) -> Bool {
        !app.isDocument && !hasRecord(app.url.path) && hasCustomIcon(app)
    }
    /// The bundle ID a record was made for. Records from before the bundleID field carry it in their identity.
    private static func bundleID(of rec: IconRecord) -> String? {
        if let id = rec.bundleID { return id }
        let parts = rec.identity.split(separator: "/", omittingEmptySubsequences: false)
        return parts.count == 4 ? String(parts[2]) : nil
    }
    /// The app's Info.plist, read from the file. Bundle caches what it read first, even after an update.
    private func bundleInfo(_ app: AppEntry) -> (data: Data, plist: [String: Any])? {
        guard let data = AppCatalog.infoData(app.launchURL),
            let plist = try? PropertyListSerialization.propertyList(from: data, options: [], format: nil)
                as? [String: Any]
        else { return nil }
        return (data, plist)
    }
    private func bundleVersion(_ app: AppEntry) -> String {
        bundleInfo(app)?.plist["CFBundleVersion"] as? String ?? ""
    }
    /// ArtCraft Launcher and the apps' own updaters copy a new version into a hidden .artcraft-launcher-…
    /// folder beside the app, move the old copy into a hidden backup folder, move the new one in and delete
    /// the backup. Such a folder younger than 15 minutes means an update may still be under way. An older one
    /// is a leftover from an update that failed and is ignored.
    static func installing(beside app: URL, now: Date = Date()) -> Bool {
        let folder = app.deletingLastPathComponent()
        guard let names = try? fm.contentsOfDirectory(atPath: folder.path) else { return false }
        for name in names where name.hasPrefix(".artcraft-launcher-") {
            var st = stat()
            guard lstat(folder.appendingPathComponent(name).path, &st) == 0 else { continue }
            let changed = Date(timeIntervalSince1970: TimeInterval(st.st_mtimespec.tv_sec))
            if abs(now.timeIntervalSince(changed)) < 15 * 60 { return true }
        }
        return false
    }
    private var artworkFolder: URL { root.appendingPathComponent("artwork") }
    /// Keep a private copy of artwork applied to an app, so the icon can come back after the pack changes.
    private func keepArtwork(_ data: Data, ext: String) throws -> String {
        let id = digest(data)
        let kind = Artwork.formats.contains(ext.lowercased()) ? ext.lowercased() : "png"
        let url = artworkFolder.appendingPathComponent(id + "." + kind)
        if !fm.fileExists(atPath: url.path) {
            try fm.createDirectory(at: artworkFolder, withIntermediateDirectories: true)
            try data.write(to: url, options: .atomic)
        }
        return id
    }
    /// The private copy of artwork, when it is present and intact.
    private func keptArtwork(_ id: String) -> URL? {
        for kind in Artwork.formats {
            let url = artworkFolder.appendingPathComponent(id + "." + kind)
            if let data = try? Artwork.load(url), digest(data) == id { return url }
        }
        return nil
    }
    /// Remove private artwork copies that no record uses any more. Runs under the operations lock.
    private func pruneArtwork() {
        guard let files = try? fm.contentsOfDirectory(atPath: artworkFolder.path), !files.isEmpty else { return }
        let records = root.appendingPathComponent("records")
        var used = Set<String>()
        for name in (try? fm.contentsOfDirectory(atPath: records.path)) ?? [] where name.hasSuffix(".json") {
            // An unreadable record could still need its artwork. Then nothing is removed.
            guard let data = try? Data(contentsOf: records.appendingPathComponent(name)),
                let rec = try? JSONDecoder().decode(IconRecord.self, from: data)
            else { return }
            if let art = rec.art { used.insert(art) }
        }
        for name in files where !used.contains(String(name.prefix(64))) {
            try? fm.removeItem(at: artworkFolder.appendingPathComponent(name))
        }
    }
    /// The icon file as it is now, to tell cheaply whether it changed: an app's Icon\r, or a Finder alias itself.
    private func iconFileStamp(_ app: AppEntry) -> String? {
        let target = app.usesFileFork ? app.url : app.url.appendingPathComponent("Icon\r")
        var st = stat()
        guard lstat(target.path, &st) == 0 else { return nil }
        let fork = getxattr(target.path, resourceFork, nil, 0, 0, XATTR_NOFOLLOW)
        return "\(st.st_ino)/\(st.st_size)/\(st.st_mtimespec.tv_sec).\(st.st_mtimespec.tv_nsec)/"
            + "\(st.st_ctimespec.tv_sec).\(st.st_ctimespec.tv_nsec)/\(fork)"
    }
    /// Whether Finder draws a custom icon for the app: its custom-icon flag is set.
    private func hasCustomIcon(_ app: AppEntry) -> Bool { (try? customFlag(app.url)) == true }
    /// Compare an app with BetterIcon's record of it. Documents keep the stricter rule that any difference is
    /// preserved, because a project file is often saved as a new file.
    private func drift(_ app: AppEntry, _ rec: IconRecord, identity: String, snapshot: FinderIcon) -> Drift {
        if rec.launcher == true {
            // Nothing of BetterIcon's is on the app, so an icon that came there since is someone else's. An update that dropped that
            // one again leaves the app as it was at first.
            if snapshot.clean ? rec.gaveWay != nil : rec.current != snapshot.signature { return snapshot.clean ? .updated : .changed }
            return rec.identity == identity ? .intact : .moved
        }
        let interrupted =
            rec.pending != nil && [rec.pending, rec.intermediate].contains(snapshot.artworkSignature)
        let ours = rec.current == snapshot.signature || interrupted
        if rec.identity == identity {
            // A write cut short leaves the icon file without the folder's custom-icon flag, and an interrupted change
            // can also leave the flag without its icon. Both can be finished or undone.
            let cut = rec.pending != nil && !app.usesFileFork && !snapshot.custom && snapshot.file != nil
            if ours || cut || snapshot.unfinished { return .intact }
            // Neither BetterIcon's icon, nor the state before or after a change it prepared: the icon was removed.
            return !app.isDocument && snapshot.clean ? .removed : .changed
        }
        guard !app.isDocument, Self.bundleID(of: rec) == app.bundleID else { return .changed }
        if snapshot.clean { return .updated }
        return ours ? .moved : .changed
    }
    private func original(_ rec: IconRecord) throws -> FinderIcon {
        let snapshot = try PropertyListDecoder().decode(
            FinderIcon.self, from: Data(contentsOf: stateURL(rec.original)))
        guard snapshot.signature == rec.original else {
            throw Problem("BetterIcon’s copy of the original icon is damaged.")
        }
        return snapshot
    }
    /// Whether the record's pending change is a Restore. A record from before the intent field compares the change
    /// with the original icon.
    private func restoring(_ rec: IconRecord) -> Bool {
        guard let pending = rec.pending else { return false }
        if let intent = rec.intent { return intent == Intent.restore.rawValue }
        return (try? original(rec))?.artworkSignature == pending
    }
    func defaultPreview(_ app: AppEntry) -> URL? {
        // An app without a custom icon shows its own icon, whatever the backup holds.
        guard let r = try? readRecord(app), (try? identity(app)) == r.identity, hasCustomIcon(app) else { return nil }
        let url = previewURL(r.preview)
        return fm.fileExists(atPath: url.path) ? url : nil
    }
    private func identity(_ app: AppEntry) throws -> String {
        var st = stat()
        guard lstat(app.url.path, &st) == 0, st.st_mode & S_IFMT == (app.usesFileFork ? S_IFREG : S_IFDIR) else {
            throw Problem(app.isDocument ? "The file was moved or removed." : "App removed or moved.")
        }
        if app.isDocument {
            guard st.st_nlink == 1 else { throw Problem("This document has multiple hard links.") }
            return "\(st.st_dev)/\(st.st_ino)/\(app.craft)"
        }
        if app.isAlias {
            guard let resolved = try? URL(resolvingAliasFileAt: app.url, options: [.withoutUI, .withoutMounting]),
                resolved.standardizedFileURL == app.launchURL
            else { throw Problem("The Finder alias now points to a different app.") }
        }
        guard let info = bundleInfo(app), info.plist["CFBundleIdentifier"] as? String == app.bundleID
        else { throw Problem("The app identity changed.") }
        return "\(st.st_dev)/\(st.st_ino)/\(app.bundleID)/\(digest(info.data))"
    }
    /// `left`: the places `apps` has nothing of, because they did not answer.
    func review(
        apps: [AppEntry], pack: Pack, scope: Scope?, restore: Bool, only: Set<String>? = nil, left: [AppCatalog.Place] = []
    ) -> Review {
        let rows = together(apps.filter { (scope == nil || $0.scope == scope) && only?.contains($0.craft) != false }) { app -> ReviewRow in
            var row = ReviewRow(app: app, message: "")
            func stays(_ why: Stays, _ message: String) -> Problem {
                row.stays = why
                return Problem(message)
            }
            do {
                row.identity = try identity(app)
                let snapshot = try FinderIcon.capture(app.url, alias: app.usesFileFork)
                row.before = snapshot.signature
                var rec: IconRecord?
                do { rec = try readRecord(app) } catch { throw stays(.unread, error.localizedDescription) }
                if let found = rec {
                    row.record = [found.identity, found.original, found.current, found.pending ?? ""].joined(
                        separator: "/")
                    let state = drift(app, found, identity: row.identity, snapshot: snapshot)
                    switch state {
                    case .intact, .moved:
                        if found.launcher != true { _ = try original(found) }
                    case .changed:
                        row.preserved = true
                        throw stays(.because("changed outside BetterIcon"), "App or icon changed outside BetterIcon. Preserved.")
                    case .updated, .removed:
                        guard !Self.installing(beside: app.url) else {
                            throw stays(.because("being updated right now"), "This app is being updated. Try again in a moment.")
                        }
                        // A custom icon the app had before BetterIcon is still backed up: Restore brings it back.
                        if state == .removed, (try? original(found))?.custom == true { break }
                        row.stale = state == .updated ? .updated : .removed
                        rec = nil
                    }
                }
                let closed = Self.isClosed(app)
                // By now this account may change the app: it gets the icon itself, as a new version of it does.
                if !restore, rec?.launcher == true, !closed {
                    row.stale = .updated
                    rec = nil
                }
                let note: String
                switch row.stale {
                case .updated?: note = " • updated since BetterIcon changed it"
                case .removed?: note = " • its custom icon was removed outside BetterIcon"
                case nil: note = ""
                }
                if restore {
                    guard let rec, rec.launcher == true || row.before != rec.original else {
                        row.alreadyDefault = rec != nil || !snapshot.custom
                        row.message =
                            row.alreadyDefault
                            ? "Already at its original icon" + note : "Existing custom icon • not from BetterIcon"
                        if !row.alreadyDefault { row.stays = .ownIcon }
                        return row
                    }
                } else {
                    // It can have been damaged since the pack was listed.
                    guard let art = pack.icons[app.craft], Artwork.usable(art) else {
                        let lost = pack.icons[app.craft] != nil || pack.lost.icons.contains(app.craft)
                        row.message = lost ? Pack.lostReason : "No artwork in this pack"
                        row.stays = lost ? .lost : .noIcon
                        return row
                    }
                    row.art = art
                    row.artHash = try digest(Artwork.load(art))
                    row.current = rec.map { rec in
                        rec.art == row.artHash && rec.current == row.before && rec.pending == nil && rec.gaveWay == nil
                            && (rec.sized == true || !sizesArtwork || app.isDocument)
                    } ?? false
                }
                // An icon that BetterIcon put on the app itself, while it could, is still there: that one would show everywhere else.
                row.launcher = rec?.launcher == true || !restore && rec == nil && closed
                guard row.launcher || !closed && fm.isWritableFile(atPath: app.url.path) else {
                    throw stays(.noAccess, "Read-only • this account needs write access to the app.")
                }
                row.change = true
                row.message = restore ? "Restore original icon"
                    : (row.launcher ? "Show the icon in the Launcher only" : app.isAlias ? "Change Finder alias icon" : "Change application icon") + note
            } catch {
                row.message = error.localizedDescription
                if row.stays == nil { row.stays = .of(error) }
                // Whatever else there is with the app, this pack would not change it.
                if !restore, pack.icons[app.craft] == nil, !pack.lost.icons.contains(app.craft) { row.stays = .noIcon }
            }
            return row
        }
        return Review(rows: rows, scope: scope, restore: restore, only: only, left: left)
    }
    /// `picture`: the icon the app has now, as a PNG.
    private func backup(_ snapshot: FinderIcon, _ picture: Data, _ identity: String) throws -> IconRecord {
        let url = stateURL(snapshot.signature)
        try fm.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        let encoder = PropertyListEncoder()
        encoder.outputFormat = .binary
        try encoder.encode(snapshot).write(to: url, options: .atomic)
        let preview = digest(picture)
        try picture.write(to: previewURL(preview), options: .atomic)
        return IconRecord(
            identity: identity, original: snapshot.signature, current: snapshot.signature, preview: preview)
    }
    /// The custom icon an image makes, as it is or, with `sized`, as large as the system's app icons.
    private func stagedIcon(_ data: Data, before: FinderIcon, app: AppEntry, sized: Bool = false) throws -> FinderIcon {
        guard let source = NSImage(data: data) else { throw Problem("Could not render the chosen artwork.") }
        let picture = try Artwork.square(source, pixels: 1024, fill: sized ? Artwork.appIconFill : nil)
        guard app.usesFileFork else { return .made(try Artwork.iconFork(picture)) }
        guard let own = before.fork, !iconOnlyResourceFork(own) else {
            return FinderIcon(custom: true, file: nil, fork: try Artwork.iconFork(picture), flags: nil)
        }
        // A file that has other resources, as a Finder alias does, keeps them. macOS puts the icon among them.
        let stage = fm.temporaryDirectory.appendingPathComponent("BetterIcon-" + UUID().uuidString)
        guard fm.createFile(atPath: stage.path, contents: nil) else { throw Problem("Could not prepare a document icon.") }
        defer { try? fm.removeItem(at: stage) }
        try before.write(stage, alias: true)
        guard setFinderIcon(NSImage(data: try Artwork.png(picture)), stage.path) else {
            throw Problem("macOS could not prepare this custom icon.")
        }
        return try FinderIcon.capture(stage, alias: true)
    }
    /// What an Apply draws for an app before any app changes: its new icon, and a picture of the one it has where BetterIcon
    /// has no record of it. A Restore draws nothing.
    private func drawn(_ row: ReviewRow, _ pictures: [String: Later<Data?>]) throws -> (icon: FinderIcon, picture: Data?) {
        let app = row.app, before = try FinderIcon.capture(app.url, alias: app.usesFileFork)
        guard before.signature == row.before else { throw Problem("It changed in the meantime.") }
        guard let art = row.art else { throw Problem("The pack’s artwork for it is missing.") }
        let data = try Artwork.load(art)
        guard digest(data) == row.artHash else { throw Problem("The pack’s artwork for it changed in the meantime.") }
        let icon = row.launcher ? before : try stagedIcon(data, before: before, app: app, sized: sizesArtwork && !app.isDocument)
        // The app keeps this artwork after an update, whatever happens to the pack.
        if !app.isDocument { _ = try keepArtwork(data, ext: art.pathExtension) }
        return (icon, row.isNew ? try pictures[app.url.path]?.value ?? picture(app) : nil)
    }
    private func picture(_ app: AppEntry) throws -> Data { try Artwork.png(NSWorkspace.shared.icon(forFile: app.url.path), pixels: 1024) }
    /// The pictures an Apply needs of the icons apps have now, by path, each drawn when it is first asked for. macOS draws one after
    /// another, in 40 ms each, so the window asks for them while the user reads what will change.
    func pictures(_ rows: [ReviewRow]) -> [String: Later<Data?>] {
        Dictionary(rows.filter { $0.change && $0.isNew }.map { row in (row.app.url.path, Later { try? self.picture(row.app) }) }) { first, _ in first }
    }
    /// Apply or restore what was reviewed. With `wait`, another operation that holds the lock, such as BetterIcon
    /// putting an icon back after an update, may finish first. `going` is asked before each app, and ends it by saying no.
    func perform(_ plan: Review, apps: [AppEntry], pack: Pack, wait: TimeInterval = 0, going: () -> Bool = { true }) throws -> IconResult {
        try withOperationsLock(wait: wait) { try performLocked(plan, apps: apps, pack: pack, going: going) }
    }
    /// Wait until no other BetterIcon operation holds the lock, for at most `timeout` seconds.
    func waitUntilIdle(timeout: TimeInterval) throws { try withOperationsLock(wait: timeout) {} }
    private func withOperationsLock<T>(wait: TimeInterval, _ body: () throws -> T) throws -> T {
        let deadline = Date().addingTimeInterval(wait)
        while true {
            do { return try withStateLock(lockURL, blocking: false, body) } catch is LockBusy where Date() < deadline {
                Thread.sleep(forTimeInterval: 0.1)
            }
        }
    }
    private func performLocked(
        _ plan: Review, apps: [AppEntry], pack: Pack, intent chosen: Intent? = nil, going: () -> Bool = { true }
    ) throws -> IconResult {
        let fresh = review(apps: apps, pack: pack, scope: plan.scope, restore: plan.restore, only: plan.only)
        guard fresh.rows == plan.rows else { throw AppsChanged() }
        let intent = plan.restore ? Intent.restore : chosen ?? .apply
        var result = IconResult()
        var forgot = false
        var ahead = [Result<(icon: FinderIcon, picture: Data?), Error>?]()
        for (at, row) in plan.rows.enumerated() {
            guard going() else { break }
            // Drawing takes nearly all of the time: it goes ahead for some apps at once.
            if at % 32 == 0 {
                ahead = together(Array(plan.rows[at...].prefix(32))) { row in row.change && !plan.restore ? Result { try self.drawn(row, plan.pictures) } : nil }
            }
            // Another icon is in place: BetterIcon leaves it, also after the app's updates.
            if row.preserved { giveWay(row.app, "icon") }
            if plan.restore && row.alreadyDefault && !row.record.isEmpty {
                // An update, someone outside BetterIcon, or a change that never reached the app already left the app
                // at its original icon. Restoring it only forgets the record that no longer describes it.
                do {
                    let app = row.app
                    let targetLock = open(app.url.path, O_RDONLY | O_NOFOLLOW)
                    guard targetLock >= 0 else { throw Problem("Could not open this app for an icon change.") }
                    defer { close(targetLock) }
                    guard flock(targetLock, LOCK_EX | LOCK_NB) == 0 else {
                        throw Problem("Another account is changing this app’s icon.")
                    }
                    guard try FinderIcon.capture(app.url, alias: app.usesFileFork).signature == row.before,
                        try identity(app) == row.identity
                    else { throw Problem("It changed in the meantime.") }
                    if fm.fileExists(atPath: recordURL(app).path) { try fm.removeItem(at: recordURL(app)) }
                    unlink(FinderIcon.aside(app.url).path)
                    forgot = true
                    result.defaults.append(app.url.path)
                } catch {
                    result.errors.append("\(row.app.name) — \(error.localizedDescription)")
                    result.failed[row.app.url.path] = .of(error)
                }
                continue
            }
            if row.alreadyDefault { result.defaults.append(row.app.url.path) }
            guard row.change else {
                // The original icon was asked for and cannot come back now. The app keeps it after its next update.
                if plan.restore && !row.record.isEmpty && !row.preserved { giveWay(row.app, "restore") }
                continue
            }
            do {
                let app = row.app
                let path = app.url.path
                let ws = NSWorkspace.shared
                let targetLock = open(path, O_RDONLY | O_NOFOLLOW)
                guard targetLock >= 0 else { throw Problem("Could not open this app for an icon change.") }
                defer { close(targetLock) }
                guard flock(targetLock, LOCK_EX | LOCK_NB) == 0 else {
                    throw Problem("Another account is changing this app’s icon.")
                }
                let before = try FinderIcon.capture(app.url, alias: app.usesFileFork)
                guard before.signature == row.before, try identity(app) == row.identity else {
                    throw Problem("It changed in the meantime.")
                }
                // A stale record describes a copy that is gone or a change that was undone. The app as it is
                // now becomes the original, with a new preview of its own icon.
                let new = try ahead[at % 32]?.get()
                var rec = try (row.stale == nil ? readRecord(app) : nil) ?? backup(before, new?.picture ?? picture(app), row.identity)
                // Another copy of the same app may still carry BetterIcon's icon. The record follows it.
                rec.identity = row.identity
                let desired = row.launcher ? before : try new?.icon ?? original(rec)
                // Durably record both sides before touching the application. A
                // restart can recognize a completed or unapplied write.
                rec.current = before.signature
                rec.pending = desired.artworkSignature
                rec.intent = intent.rawValue
                // A chosen file's record says where the file is, so the icon it took as a file of an added app can come
                // off when that app leaves BetterIcon. Records of versions up to 1.38.0 have no path. Those of versions up to
                // 1.41 don't say which artwork the file got.
                if app.isDocument, !plan.restore {
                    rec.path = path
                    rec.art = row.artHash
                }
                if !app.isDocument {
                    rec.path = path
                    rec.bundleID = app.bundleID
                    rec.version = bundleVersion(app)
                    if !plan.restore {
                        // Recorded with the prepared write, so a change macOS refuses can be tried again later.
                        rec.art = row.artHash
                        rec.sized = sizesArtwork ? true : nil
                        // An icon applied on purpose is BetterIcon's to keep up again.
                        rec.gaveWay = nil
                    }
                }
                var actual = before
                if row.launcher {
                    // The record is all there is to change.
                    rec.launcher = true
                } else {
                    try save(rec, at: recordURL(app))
                    guard try identity(app) == row.identity,
                        try FinderIcon.capture(app.url, alias: app.usesFileFork) == before
                    else { throw Problem("It changed in the meantime.") }
                    guard writeIcon(desired, path) else {
                        result.declined.append(path)
                        // App Management is about apps alone.
                        result.failed[path] = app.isDocument ? .because(Stays.refused.words) : .refused
                        throw Problem(
                            "macOS declined the icon change. Check write access and App Management in System Settings."
                        )
                    }
                    ws.noteFileSystemChanged(path)
                    actual = try FinderIcon.capture(app.url, alias: app.usesFileFork)
                    guard plan.restore ? actual == desired : actual.artworkSignature == desired.artworkSignature else {
                        try before.write(app.url, alias: app.usesFileFork)
                        ws.noteFileSystemChanged(path)
                        throw Problem("macOS wrote unexpected icon data. The prior icon was restored.")
                    }
                }
                if plan.restore {
                    try fm.removeItem(at: recordURL(app))
                    result.defaults.append(path)
                } else {
                    rec.current = actual.signature
                    rec.pending = nil
                    rec.intermediate = nil
                    rec.intent = nil
                    if !app.isDocument { rec.iconFile = iconFileStamp(app) }
                    try save(rec, at: recordURL(app))
                }
                result.changed.append(path)
            } catch {
                result.errors.append("\(row.app.name) — \(error.localizedDescription)")
                if result.failed[row.app.url.path] == nil { result.failed[row.app.url.path] = .of(error) }
                // The original icon was asked for: it is not put back over by itself after the app's next update.
                if plan.restore { giveWay(row.app, "restore") }
            }
        }
        if forgot || !result.changed.isEmpty { pruneArtwork() }
        // A Restore of one location leaves the apps elsewhere as they are, and every Restore those in a place that did not
        // answer. While they carry icons BetterIcon keeps up, the applied pack stays in place for them.
        if plan.restore, plan.only == nil {
            result.othersKept = plan.scope.map { keepsIcons(outside: $0, among: apps) } == true || !kept(in: plan.left).isEmpty
        }
        return result
    }
    /// The copies in these places that BetterIcon keeps its icon on. Only its own records are read: these are places that do
    /// not answer.
    func kept(in places: [AppCatalog.Place]) -> [RecordedApp] {
        places.isEmpty ? [] : recorded().filter { app in app.keeps && places.contains { $0.holds(app.path) } }
    }
    /// BetterIcon gives way on this copy: its icon is not put back by itself, now or after an update. The reason is
    /// "icon" (another icon is in place) or "restore" (the original icon was asked for). Runs under the operations lock.
    private func giveWay(_ app: AppEntry, _ reason: String) {
        guard !app.isDocument, var rec = try? readRecord(app), rec.gaveWay == nil else { return }
        rec.gaveWay = reason
        if reason == "icon" { rec.former = nil }
        rec.iconFile = iconFileStamp(app)
        try? save(rec, at: recordURL(app))
    }

    /// What an app with a record needs now.
    private enum Need {
        case none, waiting
        /// The app keeps its original icon from now on. With keep, the record stays, because it holds the backup of a
        /// custom icon the app had before BetterIcon, which Restore can still bring back.
        case optOut(keep: Bool, reason: KeptOriginal)
        /// Another custom icon is in place: BetterIcon gives way. The identity is the app's identity now.
        case yield(String)
        case missing(String)
        /// Record-only work: fill in the fields a record from an earlier version lacks, follow another copy of the
        /// app that still carries BetterIcon's icon, or note the icon file as it is now. The identity is the app's
        /// identity now, and the snapshot the icon it carries when that is BetterIcon's.
        case complete(String, FinderIcon?)
        /// A change that reached the app before BetterIcon could record it: the identity and the icon's signature.
        case settle(String, String)
        /// An update replaced the app: put this artwork on the new copy.
        case reapply(URL)
        /// An earlier version drew this artwork larger than the system's app icons: put it on again at their size.
        case resize(URL)
        /// A change BetterIcon prepared never reached the app, or was cut short: finish it with this artwork.
        case finish(URL)
    }
    private static let lostArtwork = "Its artwork is no longer on this Mac. Apply icons to give it one again."
    private func incomplete(_ rec: IconRecord, _ app: AppEntry) -> Bool {
        rec.path != app.url.path || rec.bundleID == nil || rec.version == nil
    }
    /// What an app that carries BetterIcon's icon, with a record that is up to date, still needs.
    private func settled(_ rec: IconRecord) -> Need {
        guard sizesArtwork, rec.sized != true, rec.gaveWay == nil, let art = rec.art.flatMap(keptArtwork) else { return .none }
        return .resize(art)
    }
    private func need(_ app: AppEntry, _ rec: IconRecord, appliedArt: [String: String]?, refused: Set<String>) -> Need {
        let id: String
        do { id = try identity(app) } catch { return .waiting }
        // macOS refused this copy before. It is tried again after a restart or a manual Apply.
        if refused.contains(id) { return .none }
        // This account may change the app by now, as a copy that the user installed themselves in its place.
        if rec.launcher == true, rec.gaveWay == nil, !Self.isClosed(app) {
            if Self.installing(beside: app.url) { return .waiting }
            return artwork(rec, app, appliedArt).map { .reapply($0) } ?? .missing(Self.lostArtwork)
        }
        // Cheap first: the same copy, with its custom-icon flag set and its icon file as BetterIcon last saw it. Only
        // otherwise is the icon data read. A pasted icon replaces the file, so it is never mistaken for BetterIcon's.
        if !app.isAlias, id == rec.identity, rec.pending == nil, let seen = rec.iconFile, hasCustomIcon(app),
            iconFileStamp(app) == seen
        {
            if !incomplete(rec, app) { return settled(rec) }
            // A record that names no artwork reads the icon below, so the artwork the copy carries can be kept.
            if rec.art != nil || rec.gaveWay != nil { return .complete(id, nil) }
        }
        guard let snapshot = try? FinderIcon.capture(app.url, alias: app.usesFileFork) else { return .waiting }
        let state = drift(app, rec, identity: id, snapshot: snapshot)
        switch state {
        case .intact:
            if let pending = rec.pending {
                if restoring(rec) {
                    // A Restore that macOS declined or that was cut short. Once the app shows its original icon, by
                    // whatever means, it keeps it.
                    return snapshot.artworkSignature == pending ? .optOut(keep: false, reason: .restore) : .none
                }
                // The change reached the app before BetterIcon could record it.
                if snapshot.artworkSignature == pending { return .settle(id, snapshot.signature) }
                // A change that was prepared but never reached the app, or was cut short: macOS refused it, or
                // BetterIcon stopped first. It is tried again, unless macOS refused this copy since the last start or
                // manual Apply.
                if snapshot.clean && rec.current == snapshot.signature || !snapshot.custom && snapshot.file != nil {
                    guard let art = artwork(rec, app, appliedArt) else { return .missing(Self.lostArtwork) }
                    return rec.intent == Intent.apply.rawValue ? .finish(art) : .reapply(art)
                }
                return .none
            }
            let ours = rec.current == snapshot.signature
            if incomplete(rec, app) || ours && rec.iconFile != iconFileStamp(app) {
                return .complete(id, ours ? snapshot : nil)
            }
            return ours ? settled(rec) : .none
        case .moved: return .complete(id, snapshot)
        case .changed:
            // Another icon is in place, chosen by the user or another tool. BetterIcon gives way, and keeps doing so
            // after the app's updates.
            guard rec.gaveWay != nil else { return .yield(id) }
            return rec.identity != id || rec.iconFile != iconFileStamp(app) ? .complete(id, nil) : .none
        case .updated, .removed:
            if Self.installing(beside: app.url) { return .waiting }
            if state == .removed {
                // A custom icon the app had before BetterIcon stays backed up, so Restore can still bring it back.
                let custom = (try? original(rec))?.custom == true
                return custom && rec.gaveWay != nil ? .none : .optOut(keep: custom, reason: .removed)
            }
            // BetterIcon gave way on the copy the update replaced, or its original icon was asked for.
            if rec.gaveWay == "icon" { return .optOut(keep: false, reason: .ownIcon) }
            if rec.gaveWay != nil || restoring(rec) { return .optOut(keep: false, reason: .restore) }
            guard let art = artwork(rec, app, appliedArt) else { return .missing(Self.lostArtwork) }
            return .reapply(art)
        }
    }
    /// The artwork an app should carry: its private copy. A record from an earlier version names no artwork, and
    /// then the artwork applied last is the best guess. A record that names artwork takes the artwork applied last
    /// only when it is that very artwork.
    private func artwork(_ rec: IconRecord, _ app: AppEntry, _ appliedArt: [String: String]?) -> URL? {
        if let id = rec.art, let kept = keptArtwork(id) { return kept }
        guard let url = appliedArt?[app.craft].map({ URL(fileURLWithPath: $0) }), Artwork.usable(url) else { return nil }
        if let id = rec.art, (try? digest(Artwork.load(url))) != id { return nil }
        return url
    }
    private func complete(
        _ rec: inout IconRecord, _ app: AppEntry, identity: String, snapshot: FinderIcon?, appliedArt: [String: String]?
    ) {
        rec.identity = identity
        rec.path = app.url.path
        rec.bundleID = app.bundleID
        rec.version = bundleVersion(app)
        rec.iconFile = iconFileStamp(app)
        // A record from an earlier version names no artwork. It takes the artwork its copy carries: the artwork applied
        // last when the copy shows exactly that, and otherwise the copy's own icon, so a copy that kept an older pack
        // gets that pack back after an update.
        guard rec.art == nil, let snapshot, let family = snapshot.family else { return }
        if let path = appliedArt?[app.craft], let data = try? Artwork.load(URL(fileURLWithPath: path)),
            (try? stagedIcon(data, before: .none, app: app))?.family == family
        {
            rec.art = try? keepArtwork(data, ext: URL(fileURLWithPath: path).pathExtension)
        } else {
            rec.art = try? keepArtwork(family, ext: "icns")
        }
    }

    /// Bring app icons back in line with BetterIcon's records after app updates.
    ///
    /// An update installs a fresh copy of an app, which drops its custom icon. For each app with a record that
    /// is not restored (the applied pack is not the original icons and the app is not in defaultPaths):
    /// - updated (another copy of the same app, without any custom icon): the record is rebuilt for the new
    ///   copy, with its own clean icon as the original, and the record's artwork goes back on through the same
    ///   review and perform as an Apply. A copy on which BetterIcon gave way, or whose original icon was asked
    ///   for, keeps its original icon instead and is reported in `optedOut`;
    /// - its custom icon removed outside BetterIcon: reported in `optedOut`, so it stays at its original icon like
    ///   an app restored on its own. The record is dropped, unless it backs up a custom icon from before BetterIcon;
    /// - another custom icon in place: left alone, and BetterIcon gives way after later updates too;
    /// - a change BetterIcon prepared that never arrived or was cut short: finished, or recorded as done;
    /// - its icon drawn larger than the system's app icons by an earlier version: put on again at their size, and reported
    ///   in `resized`;
    /// - updated by a copy that this account may not change: the Launcher alone shows its artwork, and it is reported in
    ///   `narrowed`. The app itself gets it once this account may change it;
    /// - missing, unreadable or being updated: reported in `waiting`.
    /// First of all the records of apps that were renamed or moved follow them, reported in `moved`.
    /// With `adopt`, a new app that BetterIcon holds no record of gets the applied pack's artwork the way Apply gives
    /// it, with a backup of its own icon and a record, so Restore works on it. It is reported in `adopted`. Only an app
    /// in a location the last Apply covered counts. An app that carries a custom icon of its own, or that is a copy of an
    /// app that keeps its original icon, is left alone from now on and reported in `leftAlone`. An app in the middle of
    /// an install or a copy is reported in `waiting`. One that this account may not change shows the artwork in the Launcher,
    /// which is not reported: nothing changes on the app.
    /// A pass that finds every icon of a recorded app as BetterIcon last saw it reads no icon data for it and takes no
    /// lock; a new app that may get the pack costs a look at its icon and its signature. Otherwise the pass takes the
    /// operations lock without waiting and throws `LockBusy` when another operation holds it. `stop` is asked before each
    /// app: a pass that should end leaves the remaining apps for the next one.
    func reconcile(
        _ apps: [AppEntry], appliedPack: String?, defaultPaths: Set<String>, appliedArt: [String: String]?,
        refused: Set<String> = [], adopt: Adoption? = nil, stop: () -> Bool = { false }
    ) throws -> Reconciled {
        var result = Reconciled()
        if !stop() { result.moved = try follow(apps) }
        // Restore wins: after Restore app defaults nothing comes back, nor for an app restored on its own.
        guard let appliedPack, appliedPack != Pack.defaults.id else { return result }
        var seen = Set<String>()
        let candidates = apps.filter {
            !$0.isDocument && !defaultPaths.contains($0.url.path) && seen.insert($0.url.path).inserted
        }
        var work = [AppEntry]()
        var newcomers = [(app: AppEntry, art: URL)]()
        for app in candidates {
            if stop() { break }
            if let adopt, adopt.pack == appliedPack, adopt.covers(app), !hasRecord(app.url.path),
                let art = adopt.art[app.craft]
            {
                switch arrival(app, adopt) {
                case .ready: newcomers.append((app, art))
                case .waiting: result.waiting.append(app.url.path)
                case .own:
                    // Remembered, so the app keeps its own icon after its next update, or once that icon is removed.
                    result.leftAlone.append(app.url.path)
                    result.forgotten.append(
                        RestoredApp(path: app.url.path, bundleID: app.bundleID, copy: fileCopy(app.url.path)))
                case .leave: break
                }
                continue
            }
            // A record that cannot be read is left for Apply or Restore to report.
            guard let rec = try? readRecord(app) else { continue }
            switch need(app, rec, appliedArt: appliedArt, refused: refused) {
            case .none: continue
            case .waiting: result.waiting.append(app.url.path)
            case .missing(let message):
                result.errors.append("\(app.name) — \(message)")
                result.failed[app.url.path] = message
            default: work.append(app)
            }
        }
        guard !work.isEmpty || !newcomers.isEmpty else { return result }
        try withStateLock(lockURL, blocking: false) {
            for app in work {
                if stop() { break }
                let path = app.url.path
                // Look again under the lock. The app, or its record, may have changed meanwhile.
                guard var rec = try? readRecord(app) else { continue }
                func store(_ record: IconRecord) -> Bool {
                    do {
                        try save(record, at: recordURL(app))
                        return true
                    } catch {
                        result.errors.append("\(app.name) — \(error.localizedDescription)")
                        result.failed[path] = error.localizedDescription
                        return false
                    }
                }
                switch need(app, rec, appliedArt: appliedArt, refused: refused) {
                case .none: continue
                case .waiting: result.waiting.append(path)
                case .missing(let message):
                    result.errors.append("\(app.name) — \(message)")
                    result.failed[path] = message
                case .complete(let identity, let snapshot):
                    complete(&rec, app, identity: identity, snapshot: snapshot, appliedArt: appliedArt)
                    _ = store(rec)
                case .settle(let identity, let current):
                    rec.identity = identity
                    rec.current = current
                    rec.pending = nil
                    rec.intermediate = nil
                    rec.intent = nil
                    rec.iconFile = iconFileStamp(app)
                    _ = store(rec)
                case .yield(let identity):
                    rec.identity = identity
                    rec.gaveWay = "icon"
                    rec.former = nil
                    rec.iconFile = iconFileStamp(app)
                    if store(rec) { result.yielded.append(path) }
                case .optOut(let keep, let reason):
                    do {
                        if keep {
                            rec.gaveWay = "restore"
                            rec.iconFile = iconFileStamp(app)
                            try save(rec, at: recordURL(app))
                        } else {
                            try fm.removeItem(at: recordURL(app))
                        }
                        result.optedOut.append(path)
                        result.reasons[path] = reason
                        result.forgotten.append(RestoredApp(path: path, bundleID: app.bundleID, copy: fileCopy(path)))
                    } catch {
                        result.errors.append("\(app.name) — \(error.localizedDescription)")
                        result.failed[path] = error.localizedDescription
                    }
                case .reapply(let art):
                    reapply(app, art, intent: .reapply, into: &result)
                case .finish(let art):
                    reapply(app, art, intent: .apply, into: &result)
                case .resize(let art):
                    // The app has its icon already. Only a refusal by macOS is reported, which also keeps the next
                    // passes from asking again; anything else is tried again later without a word.
                    var done = Reconciled()
                    reapply(app, art, intent: .reapply, into: &done)
                    result.resized += done.restored
                    result.waiting += done.waiting
                    result.declined.merge(done.declined) { first, _ in first }
                }
            }
            for (app, art) in newcomers {
                if stop() { break }
                // Look again under the lock: another operation may have changed the app meanwhile.
                guard !hasRecord(app.url.path), (try? FinderIcon.capture(app.url, alias: false))?.clean == true else {
                    continue
                }
                adoptNew(app, art, pack: appliedPack, into: &result)
            }
            pruneArtwork()
        }
        return result
    }
    /// Whether a new app can take the applied pack now. `own`: it keeps its own icon from now on. `leave`: not now.
    private enum Arrival { case ready, waiting, own, leave }
    private func arrival(_ app: AppEntry, _ adopt: Adoption) -> Arrival {
        // A renamed, moved or duplicated copy of an app the user restored, or that keeps its original icon otherwise.
        if adopt.keepsOriginal(app) { return .own }
        guard let snapshot = try? FinderIcon.capture(app.url, alias: false) else { return .waiting }
        // A custom icon BetterIcon did not set is the user's, or another tool's. A custom-icon flag without any icon is a
        // change someone left unfinished, and is looked at again later.
        if !snapshot.clean { return snapshot.unfinished ? .leave : .own }
        // Still being installed, or still being copied into the folder. Where only the Launcher shows the icon, the app need not be
        // whole for it, and checking one as large as Xcode takes minutes.
        if Self.installing(beside: app.url) || !Self.isClosed(app) && !Self.complete(app.launchURL) { return .waiting }
        return .ready
    }
    /// Give a new app the applied pack's artwork, through the same review and perform as an Apply.
    private func adoptNew(_ app: AppEntry, _ art: URL, pack id: String, into result: inout Reconciled) {
        let path = app.url.path
        let pack = Pack(id: id, name: "Applied pack", author: "", icons: [app.craft: art])
        let plan = review(apps: [app], pack: pack, scope: nil, restore: false)
        guard let row = plan.rows.first, row.change, row.stale == nil else {
            // Gone or replaced for a moment. Anything else is left alone.
            if (try? identity(app)) == nil || Self.installing(beside: app.url) { result.waiting.append(path) }
            return
        }
        do {
            let done = try performLocked(plan, apps: [app], pack: pack, intent: .apply)
            if done.changed.contains(path) {
                if !row.launcher { result.adopted.append(app) }
            } else if done.declined.contains(path) {
                result.declined[path] = row.identity
                result.applying.insert(path)
            } else if (try? identity(app)) != row.identity {
                result.waiting.append(path)
            } else {
                result.errors += done.errors
                result.failed[path] = done.errors.first.map { String($0.dropFirst(app.name.count + 3)) }
                    ?? "The pack’s icon could not be applied."
                result.applying.insert(path)
            }
        } catch {
            result.errors.append("\(app.name) — \(error.localizedDescription)")
            result.failed[path] = error.localizedDescription
        }
    }
    /// Put artwork back on an updated app, or finish a change that never reached it, through the same review
    /// and perform as an Apply.
    private func reapply(_ app: AppEntry, _ art: URL, intent: Intent, into result: inout Reconciled) {
        let path = app.url.path
        if intent == .apply { result.applying.insert(path) }
        let kept = Pack(id: "BetterIcon/Kept", name: "Kept icons", author: "", icons: [app.craft: art])
        let plan = review(apps: [app], pack: kept, scope: nil, restore: false)
        guard let row = plan.rows.first, row.change, row.stale != .removed else {
            if Self.installing(beside: app.url) || (try? identity(app)) == nil {
                result.waiting.append(path)
            } else {
                let message = plan.rows.first?.message ?? "App removed or moved."
                result.errors.append("\(app.name) — " + message)
                result.failed[path] = message
            }
            return
        }
        do {
            let done = try performLocked(plan, apps: [app], pack: kept, intent: intent)
            if done.changed.contains(path) {
                // A second swap during the write could have taken the icon away with it. Check the copy in place.
                if (try? identity(app)) == row.identity, (try? readRecord(app))?.identity == row.identity {
                    if row.launcher { result.narrowed.append(app) } else if intent == .reapply { result.restored.append(app) } else { result.finished.append(app) }
                } else {
                    result.waiting.append(path)
                }
            } else if done.declined.contains(path) {
                result.declined[path] = row.identity
            } else if (try? identity(app)) != row.identity {
                // The app was replaced again while BetterIcon worked on it.
                result.waiting.append(path)
            } else {
                result.errors += done.errors
                result.failed[path] = done.errors.first ?? "The icon could not be put back."
            }
        } catch {
            result.errors.append("\(app.name) — \(error.localizedDescription)")
            result.failed[path] = error.localizedDescription
        }
    }

    /// Whether an app outside this location still has an icon BetterIcon keeps up: a record BetterIcon has not given
    /// way on, for a copy that carries BetterIcon's icon, is waiting for it, or is being updated. A Restore of one
    /// location then leaves the applied pack in place for the others.
    private func keepsIcons(outside scope: Scope, among apps: [AppEntry]) -> Bool {
        apps.contains { app in
            guard app.scope != scope, !app.isDocument, let rec = try? readRecord(app), rec.gaveWay == nil,
                !restoring(rec)
            else { return false }
            // Moved aside for a moment by an update: it comes back.
            guard let id = try? identity(app) else { return true }
            // BetterIcon's icon as it was left, read without the icon data.
            if !app.isAlias, id == rec.identity, rec.pending == nil, let seen = rec.iconFile, hasCustomIcon(app),
                iconFileStamp(app) == seen
            {
                return true
            }
            guard let snapshot = try? FinderIcon.capture(app.url, alias: app.usesFileFork) else { return true }
            switch drift(app, rec, identity: id, snapshot: snapshot) {
            case .changed, .removed: return false
            case .intact, .moved, .updated: return true
            }
        }
    }
    /// Whether BetterIcon means this copy to carry its icon while it has none: an update dropped it, macOS refused
    /// it, or a change was cut short. The Launcher then draws the icon the app has, not the pack's.
    func awaitsIcon(_ app: AppEntry) -> Bool {
        guard !app.isDocument, let rec = try? readRecord(app), rec.gaveWay == nil, !restoring(rec), rec.launcher != true else { return false }
        return !hasCustomIcon(app)
    }
}
