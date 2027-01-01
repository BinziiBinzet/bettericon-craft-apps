import AppKit
import BetterIconArchive

private struct SharedPack: Codable {
    var Format = "BetterIcon.IconPack"
    var Version = 1
    var Name: String
    var Author: String?
    /// The listed file types the pack has no artwork for although it carries their app's artwork for all of its files, so
    /// an import leaves them without. Versions up to 1.36.2 ignore the key.
    var ClearedFileTypes: [String]? = nil
}
extension SharedPack {
    init(from decoder: Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        Format = try values.decode(String.self, forKey: .Format)
        Version = try values.decode(Int.self, forKey: .Version)
        Name = try values.decode(String.self, forKey: .Name)
        Author = try values.decodeIfPresent(String.self, forKey: .Author)
        // Anything but a list of texts is ignored, and the pack imports as before.
        ClearedFileTypes = try? values.decode([String].self, forKey: .ClearedFileTypes)
    }
}
private struct Personal: Codable {
    let uuid: UUID, revision: UUID
    let name: String, author: String
    let files: [String: String]
    /// Each app's art for the file types outside BetterIcon's list that it opens by default: app to file. Only art
    /// imported under the name FileTypes/<App>-files, and kept since. Earlier versions store none and ignore the key, so a
    /// pack they stored never starts drawing those types.
    var unlisted: [String: String]? = nil
    /// Art for apps beyond ArtCraft's, whether or not they are added on this Mac: an app's key to its icon's file, and "*"
    /// with the key to its art for the files it opens. Earlier versions ignore the key and the files, whose names they do
    /// not read, so a pack shows them nothing it does not know; a pack they edit loses this art.
    var beyond: [String: String]? = nil
}
private struct LibraryIndex: Codable {
    var hidden = Set<String>()
    var personal = [Personal]()
}
// Marks imported artwork for all of one app's file types until it is expanded per format. A pack's art for the file types
// outside the list goes by the same mark, as "*PhotoCraft", when it is stored or edited.
let sharedFileArt = "*"

final class PackLibrary {
    let root: URL
    var formats = [ProjectFormat]() { didSet { projectKeys = Set(formats.map(\.Key)) } }
    private(set) var projectKeys = Set<String>()
    private var list: LibraryIndex
    /// The list as it is now. The window reads it while a pack is saved.
    private var index: LibraryIndex {
        get {
            lock.lock()
            defer { lock.unlock() }
            return list
        }
        set {
            lock.lock()
            list = newValue
            lock.unlock()
        }
    }
    /// What is wrong with the saved list: it cannot be read, or it is gone while packs' folders are there. The packs are
    /// those made again from what is left then, and nothing is saved before `renew`.
    enum Trouble { case damaged, missing }
    private(set) var trouble: Trouble?
    /// Held while the list or a pack's folder changes, which can take a while: a pack is saved, and unused artwork deleted, beside the
    /// user's work.
    private let changes = NSLock()
    /// Held for a moment alone, by whoever reads or sets `list` or `drawable`.
    private let lock = NSLock()
    /// Whether each stored image can be drawn, by path, as first looked at: every look at the list asks.
    private var drawable = [String: Bool]()
    /// Why an item of a personal pack is left out. It follows the item's name.
    private static let lostImage = "The image is missing or can’t be read. Edit the pack to choose it again."
    /// The name of a pack whose own went with the list.
    static let lostName = "Recovered icon pack"
    /// The description a shared pack has. Each stored pack has one beside its images, so the list can be made again with the
    /// packs' names.
    private static let description = "bettericon-pack.json"
    /// Empty files in the folder of a pack that is not in the list. `removedMark`: the user removed it, so its images go once
    /// nothing uses them. `absentMark`: versions up to 1.36.2 leave no mark, so a pack the list did not name at the last
    /// clean-up was removed there or lost with its list. Its images stay. A damaged list that is made again has neither.
    private static let removedMark = "removed", absentMark = "absent"
    /// In the folder of a pack of the list that was made again from it, until the pack is next edited: which of its revisions
    /// was the one in use went with the old list, so all of them stay.
    private static let recoveredMark = "recovered"
    private var recovered = Set<UUID>()
    /// Whether the list that was made again can hold packs the user had taken off it, because what said so is lost, and whether
    /// the built-in ones among them are back.
    private(set) var mayRelist = false, builtinsRelisted = false
    /// With `recovering`, a list that cannot be read, or is gone, is made again as far as the packs' folders allow.
    init(_ root: URL, recovering: Bool = false) throws {
        self.root = root
        let file = root.appendingPathComponent("library.json")
        do { list = try saved(LibraryIndex.self, at: file, fallback: LibraryIndex()) } catch {
            guard recovering else { throw error }
            list = LibraryIndex()
            recover(file)
            trouble = .damaged
        }
        if recovering && !fm.fileExists(atPath: file.path) {
            recover(file)
            if !index.personal.isEmpty { trouble = .missing }
        }
    }
    private func persist(_ next: LibraryIndex) throws {
        try save(next, at: root.appendingPathComponent("library.json"))
        index = next
    }
    /// Save the list that was made again, and give the name a damaged one is kept under.
    func renew() throws -> String? {
        let file = root.appendingPathComponent("library.json")
        var kept: String?
        if trouble == .damaged { kept = try replaceDamaged(file, with: index) } else { try save(index, at: file) }
        trouble = nil
        for uuid in recovered { Self.mark(root.appendingPathComponent(uuid.uuidString), Self.recoveredMark) }
        return kept
    }
    /// What can be made again of a list that cannot be read, or is gone: the entries of the file that still read, so a damaged
    /// entry costs only its own pack, and a pack for each folder that what does not read may have named. Whether these can be
    /// packs the user had taken off the list, see `mayRelist`. A list that is gone can have been moved away to find lost packs,
    /// so a new one has these too.
    private func recover(_ file: URL) {
        var list = LibraryIndex()
        recovered = []
        let left = (try? JSONSerialization.jsonObject(with: Data(contentsOf: file))) as? [String: Any] ?? [:]
        let hidden = left["hidden"] as? [Any], entries = left["personal"] as? [Any]
        list.hidden = Set((hidden ?? []).compactMap { $0 as? String })
        // The packs of the entries that do not read, or nil when it is not known whose one is: then it can be any folder's.
        var unread: Set<String>? = entries == nil ? nil : []
        for entry in entries ?? [] {
            let fields = entry as? [String: Any] ?? [:]
            if let data = try? JSONSerialization.data(withJSONObject: fields),
                let pack = try? JSONDecoder().decode(Personal.self, from: data)
            {
                if !list.personal.contains(where: { $0.uuid == pack.uuid }) { list.personal.append(pack) }
            } else if let uuid = (fields["uuid"] as? String).flatMap(UUID.init(uuidString:)) {
                unread?.insert(uuid.uuidString)
            } else {
                unread = nil
            }
        }
        for folder in Self.folders(in: root)
        where !list.personal.contains(where: { $0.uuid.uuidString == folder.lastPathComponent })
            && (unread?.contains(folder.lastPathComponent)
                ?? !(Self.marked(folder, Self.removedMark) || (Self.marked(folder, Self.absentMark) && fm.fileExists(atPath: file.path))))
        {
            // The last revision made is the one in use. Versions up to 1.36.2 leave no description beside it: the pack then goes
            // by the name an earlier revision has.
            let revisions = Self.folders(in: folder).sorted { Self.made($0) > Self.made($1) }
            guard let uuid = UUID(uuidString: folder.lastPathComponent), let used = revisions.first(where: { !Self.images($0).isEmpty }),
                let revision = UUID(uuidString: used.lastPathComponent)
            else { continue }
            recovered.insert(uuid)
            var files = [String: String](), unlisted = [String: String](), beyond = [String: String]()
            for name in Self.images(used) {
                if let item = Self.beyondItem(name) {
                    beyond[item] = name
                    continue
                }
                guard let item = Self.item(name) else { continue }
                if item.hasPrefix(sharedFileArt) { unlisted[String(item.dropFirst())] = name } else { files[item] = name }
            }
            let about = revisions.lazy.compactMap(Self.described).first
            list.personal.append(Personal(
                uuid: uuid, revision: revision, name: Self.free(about?.Name ?? Self.lostName, in: list.personal), author: about?.Author ?? "",
                files: files, unlisted: unlisted.isEmpty ? nil : unlisted, beyond: beyond.isEmpty ? nil : beyond))
        }
        index = list
        (mayRelist, builtinsRelisted) = (hidden == nil || unread == nil, hidden == nil)
    }
    /// The folders BetterIcon made here, each named by a UUID the way it writes one. A link is none.
    private static func folders(in parent: URL) -> [URL] {
        ((try? fm.contentsOfDirectory(atPath: parent.path)) ?? []).filter { UUID(uuidString: $0)?.uuidString == $0 }.sorted()
            .map { parent.appendingPathComponent($0) }.filter { kind($0) == S_IFDIR }
    }
    private static func kind(_ item: URL) -> mode_t {
        var st = stat()
        return lstat(item.path, &st) == 0 ? st.st_mode & S_IFMT : 0
    }
    /// When a revision was made: its images are all written then. They keep that date when the whole folder is copied to another
    /// disk or Mac, where the folders themselves get dates that say nothing. One without images goes by its description, or by
    /// the folder's own date.
    private static func made(_ revision: URL) -> Double {
        let names = images(revision), dates = (names.isEmpty ? [description] : names).map { written(revision.appendingPathComponent($0)) }
        if let last = dates.max(), last > 0 { return last }
        var st = stat()
        guard lstat(revision.path, &st) == 0 else { return 0 }
        return Double(st.st_birthtimespec.tv_sec) + Double(st.st_birthtimespec.tv_nsec) / 1e9
    }
    private static func written(_ file: URL) -> Double {
        var st = stat()
        guard lstat(file.path, &st) == 0 else { return 0 }
        return Double(st.st_mtimespec.tv_sec) + Double(st.st_mtimespec.tv_nsec) / 1e9
    }
    private static func described(_ revision: URL) -> SharedPack? {
        (try? Data(contentsOf: revision.appendingPathComponent(description))).flatMap { try? JSONDecoder().decode(SharedPack.self, from: $0) }
    }
    /// The names of the images in a revision's folder.
    private static func images(_ revision: URL) -> [String] {
        ((try? fm.contentsOfDirectory(atPath: revision.path)) ?? []).filter { item($0) != nil || beyondItem($0) != nil }
    }
    /// Whether a pack's folder has this mark. A revision made after the mark says that the pack was in the list again since, as
    /// when an earlier version ran with an older list.
    private static func marked(_ pack: URL, _ mark: String) -> Bool {
        let mark = pack.appendingPathComponent(mark)
        return kind(mark) == S_IFREG && folders(in: pack).allSatisfy { made($0) <= written(mark) }
    }
    private static func mark(_ pack: URL, _ mark: String) { fm.createFile(atPath: pack.appendingPathComponent(mark).path, contents: nil) }
    private static func unmark(_ pack: URL) { for mark in [removedMark, absentMark] { unlink(pack.appendingPathComponent(mark).path) } }
    /// The name of an item's image in a pack's folder, without its extension. An item is an app's key, a file type such as
    /// ".pcraft", or "*" and an app's key for that app's art for the file types outside the list.
    private static func imageName(_ item: String) -> String {
        if item.hasPrefix(sharedFileArt) { return String(item.dropFirst()) + "-files" }
        return item.hasPrefix(".") ? "project-" + String(item.dropFirst()) : item
    }
    /// The item an image in a pack's folder is for, by the exact form of the names above, or nil for any other file.
    private static func item(_ file: String) -> String? {
        let stem = (file as NSString).deletingPathExtension
        guard Artwork.formats.contains((file as NSString).pathExtension),
            stem.range(of: #"^(?:project-[a-z0-9][a-z0-9_+-]{0,23}|[A-Za-z][A-Za-z0-9]{0,39}(?:-files)?)$"#, options: .regularExpression) != nil
        else { return nil }
        if stem.hasPrefix("project-") { return "." + stem.dropFirst("project-".count) }
        return stem.hasSuffix("-files") ? sharedFileArt + stem.dropLast("-files".count) : stem
    }
    /// The name of the image of an app beyond ArtCraft's, without its extension: "beyond-" and the app's key, and "-files"
    /// for its art for the files it opens. No earlier version takes a name of this form for an item of its own.
    private static func beyondName(_ item: String) -> String {
        "beyond-" + (item.hasPrefix(sharedFileArt) ? String(item.dropFirst()) + "-files" : item)
    }
    /// The item such an image is for: the app's key, or "*" and the key. Nil for any other file.
    private static func beyondItem(_ file: String) -> String? {
        let stem = (file as NSString).deletingPathExtension
        guard Artwork.formats.contains((file as NSString).pathExtension),
            stem.range(of: #"^beyond-[a-z][a-z0-9]{0,39}(?:-files)?$"#, options: .regularExpression) != nil
        else { return nil }
        let name = stem.dropFirst("beyond-".count)
        return name.hasSuffix("-files") ? sharedFileArt + name.dropLast("-files".count) : String(name)
    }
    private func folder(_ p: Personal) -> URL {
        root.appendingPathComponent(p.uuid.uuidString).appendingPathComponent(p.revision.uuidString)
    }
    /// What the lists show of these published packs and of the personal ones. With `expanded` off, as while the setting for
    /// icons beyond ArtCraft is, they leave out the expanded packs.
    func visible(_ builtins: [Pack], expanded: Bool = true) -> [Pack] {
        let apps = Craft.drawn, index = self.index
        let personal = index.personal.map { p -> Pack in
            let dir = folder(p)
            /// An image that can be drawn. One that can't leaves out its item alone.
            func stored(_ file: String) -> URL? {
                let url = dir.appendingPathComponent(file)
                return file == (file as NSString).lastPathComponent && draws(url) ? url : nil
            }
            var leftOut = [String: String]()
            var urls = [String: URL](), unlisted = [String: URL]()
            let (files, others, beyond) = items(p, apps)
            for (item, file) in files {
                urls[item] = stored(file)
                if urls[item] == nil { leftOut[Craft.displayName(item)] = Self.lostImage }
            }
            for (app, file) in others {
                unlisted[app] = stored(file)
                if unlisted[app] == nil { leftOut[Craft.displayName(app) + " files"] = Self.lostImage }
            }
            let gone = files.keys.filter { urls[$0] == nil }
            let forFiles = beyond.keys.filter { $0.hasPrefix(sharedFileArt) }, icons = beyond.keys.filter { !$0.hasPrefix(sharedFileArt) }
            // The pack is in the list for apps when it has an icon for any app, and in the one for files when it has art for any
            // files, whether or not those apps are added here: Apply offers to add them.
            var pack = Pack(
                id: "User/" + p.uuid.uuidString, name: p.name, author: p.author, icons: urls.filter { !$0.key.hasPrefix(".") }, personal: true,
                documents: urls.filter { $0.key.hasPrefix(".") }, canApps: files.keys.contains { !$0.hasPrefix(".") } || !icons.isEmpty,
                canFiles: files.keys.contains { projectKeys.contains($0) } || !others.isEmpty || !forFiles.isEmpty, unlisted: unlisted, leftOut: leftOut,
                lost: Pack.Lost(
                    icons: Set(gone.filter { !$0.hasPrefix(".") }), documents: Set(gone.filter { $0.hasPrefix(".") }),
                    unlisted: Set(others.keys.filter { unlisted[$0] == nil })))
            for item in icons { pack.beyondIcons[item] = beyond[item].flatMap(stored) }
            for item in forFiles { pack.beyondFiles[String(item.dropFirst())] = beyond[item].flatMap(stored) }
            pack.beyondIconApps = Set(icons)
            pack.beyondFileApps = Set(forFiles.map { String($0.dropFirst()) })
            pack.lost.beyond = Set(icons.filter { pack.beyondIcons[$0] == nil } + forFiles.filter { pack.beyondFiles[String($0.dropFirst())] == nil })
            return pack
        }
        return [.defaults]
            + (builtins.filter { !index.hidden.contains($0.id) && (expanded || !$0.expanded) } + personal).sorted(by: Pack.listed)
    }
    /// How many of these published packs the user took off the lists.
    func removed(_ builtins: [Pack], expanded: Bool = true) -> Int {
        let hidden = index.hidden
        return builtins.filter { hidden.contains($0.id) && (expanded || !$0.expanded) }.count
    }
    /// A personal pack's images by what each is for now: the apps and file types BetterIcon changes, those apps' files of types
    /// outside the list, by app, and the apps that are not added here, by item. `apps` is Craft.drawn. Art for an app beyond
    /// ArtCraft's is that app's once the app is added, and an ArtCraft app's once ArtCraft has one of that name, as far as the
    /// pack has none of its own for it.
    private func items(_ p: Personal, _ apps: [String: String]) -> (files: [String: String], others: [String: String], beyond: [String: String]) {
        var files = p.files, others = (p.unlisted ?? [:]).filter { apps[$0.key.lowercased()] == $0.key }, beyond = [String: String]()
        for (item, file) in p.beyond ?? [:] {
            let forFiles = item.hasPrefix(sharedFileArt)
            guard let app = apps[forFiles ? String(item.dropFirst()) : item] else {
                beyond[item] = file
                continue
            }
            guard forFiles else {
                if files[app] == nil { files[app] = file }
                continue
            }
            guard others[app] == nil else { continue }
            others[app] = file
            // An ArtCraft app's art for all of its files draws the listed ones too, as after an import. Other apps have none.
            for format in formats where format.Application == app && format.Fallback == nil && files[format.Key] == nil { files[format.Key] = file }
        }
        return (files, others, beyond)
    }
    private func draws(_ image: URL) -> Bool {
        lock.lock()
        let known = drawable[image.path]
        lock.unlock()
        if let known { return known }
        let found = Artwork.draws(image)
        lock.lock()
        drawable[image.path] = found
        lock.unlock()
        return found
    }
    /// Look at a pack's stored images again with the next look at the list, as when it is chosen.
    func recheck(_ id: String) {
        guard id.hasPrefix("User/") else { return }
        let folder = root.appendingPathComponent(String(id.dropFirst("User/".count))).path + "/"
        lock.lock()
        drawable = drawable.filter { !$0.key.hasPrefix(folder) }
        lock.unlock()
    }
    /// Delete the artwork that an edit or a removal left behind, as far as that is sure: of a pack of the list, each revision
    /// made before the one in use, and of a pack the user removed, every revision. Any other folder can be a lost pack's: it
    /// stays, with a mark. So does every revision of a pack that was made again from its folder, until its next edit, and so does
    /// a later revision, which an older list that was put back by hand does not name, and so do the
    /// images in `used` and everything made before one of the files in `asides`, or one beside the list, was last written.
    /// Those were set aside as damaged, so what they name is not known. Only what BetterIcon made itself goes, by its exact
    /// form of name, and a folder once nothing is left in it. A pack stored by an earlier version gets its description here.
    func removeUnused(keeping used: Set<String>, asides: [URL] = []) {
        changes.lock()
        defer { changes.unlock() }
        guard trouble == nil else { return }
        let used = Set(used.map(realFolderPath))
        let known = (asides + setAside(in: root, own: ["library.json"])).map(Self.written).max() ?? 0
        for pack in Self.folders(in: root) {
            let current = index.personal.filter { $0.uuid.uuidString == pack.lastPathComponent }.map(folder)
            let removed = current.isEmpty && Self.marked(pack, Self.removedMark)
            if !current.isEmpty { Self.unmark(pack) } else if !removed { Self.mark(pack, Self.absentMark) }
            if !current.isEmpty, Self.kind(pack.appendingPathComponent(Self.recoveredMark)) == S_IFREG { continue }
            // An earlier revision can hold the only good copy of an image that the pack has lost.
            if index.personal.contains(where: { $0.uuid.uuidString == pack.lastPathComponent && !whole($0) }) { continue }
            let end = current.map(Self.made).min() ?? (removed ? .infinity : 0)
            for revision in Self.folders(in: pack) where Self.made(revision) > known && Self.made(revision) < end {
                for name in Self.images(revision) {
                    let file = revision.appendingPathComponent(name)
                    if Self.kind(file) == S_IFREG, !used.contains(realFolderPath(file.path)) { unlink(file.path) }
                }
                if Self.images(revision).isEmpty { unlink(revision.appendingPathComponent(Self.description).path) }
                rmdir(revision.path)
            }
            if Self.folders(in: pack).isEmpty {
                Self.unmark(pack)
                unlink(pack.appendingPathComponent(Self.recoveredMark).path)
                rmdir(pack.path)
            }
        }
        for p in index.personal where Self.kind(folder(p)) == S_IFDIR && Self.described(folder(p)) == nil { describe(p) }
    }
    private func whole(_ p: Personal) -> Bool {
        (Array(p.files.values) + Array((p.unlisted ?? [:]).values) + Array((p.beyond ?? [:]).values))
            .allSatisfy { Artwork.draws(folder(p).appendingPathComponent($0)) }
    }
    private func describe(_ p: Personal) {
        try? save(SharedPack(Name: p.name, Author: p.author), at: folder(p).appendingPathComponent(Self.description))
    }
    func remove(_ pack: Pack) throws {
        changes.lock()
        defer { changes.unlock() }
        guard !pack.isDefault else { throw Problem("Select a personal or built-in pack.") }
        let gone = index.personal.filter { "User/" + $0.uuid.uuidString == pack.id }
        var next = index
        if pack.personal {
            next.personal.removeAll { "User/" + $0.uuid.uuidString == pack.id }
        } else {
            next.hidden.insert(pack.id)
        }
        try persist(next)
        for p in gone { Self.mark(folder(p).deletingLastPathComponent(), Self.removedMark) }
    }
    func restoreBuiltins() throws {
        changes.lock()
        defer { changes.unlock() }
        var next = index
        next.hidden.removeAll()
        try persist(next)
    }
    func copyName(_ pack: Pack) -> String {
        Self.free(pack.isDefault ? "My icon pack" : String(pack.name.prefix(56)) + " custom", in: index.personal)
    }
    /// A name no personal pack has yet, made from this one.
    private static func free(_ base: String, in packs: [Personal]) -> String {
        var name = base
        var n = 2
        while packs.contains(where: { $0.name.caseInsensitiveCompare(name) == .orderedSame }) {
            name = String(base.prefix(56)) + " (\(n))"
            n += 1
        }
        return name
    }
    private func label(_ s: String, required: Bool) throws -> String {
        let text = s.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !required || !text.isEmpty, text.count <= 64, text.rangeOfCharacter(from: .controlCharacters) == nil
        else {
            throw Problem("Use a pack name and author of up to 64 characters. A name is required.")
        }
        return text
    }
    /// What the pack being edited has lost stays in it, and is still named as lost, until it gets another image here or is
    /// among `cleared`, what the user took out.
    func store(name: String, author: String, files: [String: URL], editing: Pack? = nil, cleared: Set<String> = []) throws -> String {
        var items = [String: (String, Data)]()
        for (craft, url) in files { items[craft] = (url.pathExtension.lowercased(), try Artwork.load(url)) }
        let lost = editing?.lost.items.subtracting(files.keys).subtracting(cleared) ?? []
        return try publish(name: name, author: author, items: items, editing: editing, lost: lost)
    }
    private func publish(
        name: String, author: String, items: [String: (String, Data)], editing: Pack?, lost: Set<String> = []
    ) throws -> String {
        changes.lock()
        defer { changes.unlock() }
        let name = try label(name, required: true)
        let author = try label(author, required: false)
        guard !items.isEmpty, items.values.reduce(0, { $0 + $1.1.count }) <= 128 * 1024 * 1024 - 65536 else {
            throw Problem("A pack needs at least one icon and must fit within 128 MB including its description.")
        }
        let existing = index.personal.first { "User/" + $0.uuid.uuidString == editing?.id }
        guard editing == nil || existing != nil else {
            throw Problem("This pack is no longer on your list.")
        }
        guard
            !index.personal.contains(where: {
                $0.uuid != existing?.uuid && $0.name.caseInsensitiveCompare(name) == .orderedSame
            })
        else { throw Problem("A personal pack already has that name.") }
        let uuid = existing?.uuid ?? UUID()
        let revision = UUID()
        let dir = root.appendingPathComponent(uuid.uuidString).appendingPathComponent(revision.uuidString)
        try fm.createDirectory(at: dir, withIntermediateDirectories: true)
        var published = false
        defer {
            if !published {
                try? fm.removeItem(at: dir)
                rmdir(dir.deletingLastPathComponent().path)
            }
        }
        var files = [String: String](), unlisted = [String: String](), beyond = [String: String]()
        let list = Array(items), images = together(list) { item in
            Result { () throws -> (String, Data) in
                try Artwork.validate(item.value.1, ext: item.value.0)
                return try Artwork.stored(item.value.1, ext: item.value.0)
            }
        }
        for ((craft, _), checked) in zip(list, images) {
            // "*PhotoCraft" is PhotoCraft's art for the file types outside the list.
            let app = craft.hasPrefix(sharedFileArt) ? String(craft.dropFirst()) : nil
            // Art for an app beyond ArtCraft's, such as "blender" and "*blender", whether or not the app is added here.
            let apart = Craft.isBeyondKey(app ?? craft)
            guard apart || app.map(Craft.names.contains) ?? (Craft.names.contains(craft) || projectKeys.contains(craft)) else {
                throw Problem("Unknown ArtCraft app.")
            }
            let (kind, image) = try checked.get()
            let file = (apart ? Self.beyondName(craft) : Self.imageName(craft)) + "." + kind
            try image.write(to: dir.appendingPathComponent(file), options: .atomic)
            // On the disk before the list names it: the clean-up after the save deletes the images that this one replaces.
            let written = open(dir.appendingPathComponent(file).path, O_RDONLY)
            if written >= 0 {
                fsync(written)
                close(written)
            }
            if apart { beyond[craft] = file } else if let app { unlisted[app] = file } else { files[craft] = file }
        }
        // What the edited pack has for apps that are not added here, and that came with no image now, stays in it too:
        // such art has no row to clear.
        let had = existing.map { self.items($0, Craft.drawn) }
        let kept = (had?.beyond ?? [:]).keys.filter { items[$0] == nil }
        for item in lost.union(kept) {
            let app = item.hasPrefix(sharedFileArt) ? String(item.dropFirst()) : nil
            let apart = Craft.isBeyondKey(app ?? item)
            guard let existing, let had, let old = had.beyond[item] ?? app.map({ had.others[$0] }) ?? had.files[item] else { continue }
            // What there is of its image goes along: the folder it is in goes with the next clean-up.
            let ext = (old as NSString).pathExtension, image = folder(existing).appendingPathComponent(old)
            let file = (apart ? Self.beyondName(item) : Self.imageName(item)) + "." + (Artwork.formats.contains(ext) ? ext : "png")
            if old == (old as NSString).lastPathComponent, Self.kind(image) == S_IFREG {
                // An image that may not be read cannot be copied, but it can have a second name.
                let kept = dir.appendingPathComponent(file)
                if link(image.path, kept.path) != 0 { try? fm.copyItem(at: image, to: kept) }
            }
            if apart { beyond[item] = file } else if let app { unlisted[app] = file } else { files[item] = file }
        }
        let pack = Personal(
            uuid: uuid, revision: revision, name: name, author: author, files: files, unlisted: unlisted.isEmpty ? nil : unlisted,
            beyond: beyond.isEmpty ? nil : beyond)
        describe(pack)
        var next = index
        next.personal.removeAll { $0.uuid == uuid }
        next.personal.append(pack)
        try persist(next)
        unlink(dir.deletingLastPathComponent().appendingPathComponent(Self.recoveredMark).path)
        published = true
        return "User/" + uuid.uuidString
    }
    /// A file's name without what can stand between its words, to tell one image in several formats from two images.
    private static func words(_ stem: String) -> String { stem.lowercased().filter { !" _.-".contains($0) } }
    /// `report` gets the paths, in the pack, of the images that are used for nothing.
    func importPack(_ url: URL, unused report: ([String]) -> Void = { _ in }) throws -> String {
        var choices = [String: [(ext: String, data: Data, path: String, words: String)]](), unused = [String]()
        // Whether every file of an app's art for all its files is named FileTypes/<App>-files, which opts the app in to
        // the file types outside the list, as the pack helper decides it for a published pack.
        var explicit = [String: Bool]()
        var metadata: SharedPack?
        var count = 0
        var size = 0
        func admit(_ path: String, _ length: Int, isDir: Bool, read: () throws -> Data) throws {
            count += 1
            size += length
            let parts = path.split(separator: "/", omittingEmptySubsequences: false)
            guard count <= 1024, length >= 0, size <= 128 * 1024 * 1024,
                !path.hasPrefix("/"), !path.contains("\\"), !path.contains(":"), !parts.contains("..")
            else { throw Problem("The pack contains an unsafe path or exceeds the import limits.") }
            guard !isDir, !parts.contains(where: { $0.hasPrefix(".") || $0 == "__MACOSX" }) else { return }
            let base = (path as NSString).lastPathComponent
            if base.lowercased() == "bettericon-pack.json" {
                guard metadata == nil, length <= 64 * 1024 else {
                    throw Problem("The pack description is ambiguous or too large.")
                }
                let bytes = try read()
                guard let desc = try? JSONDecoder().decode(SharedPack.self, from: bytes) else {
                    throw Problem("The pack’s description (bettericon-pack.json) can’t be read. Take that file out of the pack to import its icons without it.")
                }
                guard desc.Format == "BetterIcon.IconPack", desc.Version == 1 else {
                    throw Problem("Unrecognized BetterIcon pack format.")
                }
                metadata = desc
                return
            }
            let ext = (base as NSString).pathExtension.lowercased()
            guard Artwork.formats.contains(ext) else { return }
            guard let owner = Craft.artworkOwner(path, formats: projectKeys) else {
                unused.append(path)
                return
            }
            guard length <= Artwork.maxBytes else { throw Problem("One of the icons exceeds 16 MB.") }
            choices[owner.item, default: []].append((ext, try read(), path, Self.words((base as NSString).deletingPathExtension)))
            if owner.item.hasPrefix(sharedFileArt) { explicit[owner.item] = explicit[owner.item, default: true] && owner.all }
        }
        let src = try url.resourceValues(forKeys: [.isDirectoryKey, .isSymbolicLinkKey])
        guard src.isSymbolicLink != true else {
            throw Problem("Choose the original pack instead of a linked path.")
        }
        if src.isDirectory == true {
            var walkError: Error?
            guard
                let it = fm.enumerator(
                    at: url,
                    includingPropertiesForKeys: [
                        .isSymbolicLinkKey, .isRegularFileKey, .isDirectoryKey, .fileSizeKey,
                    ],
                    errorHandler: { _, error in
                        walkError = error
                        return false
                    })
            else { throw Problem("The folder could not be read.") }
            for case let file as URL in it {
                let v = try file.resourceValues(forKeys: [
                    .isSymbolicLinkKey, .isRegularFileKey, .isDirectoryKey, .fileSizeKey,
                ])
                guard v.isSymbolicLink != true, v.isRegularFile == true || v.isDirectory == true else {
                    throw Problem("Linked and special files cannot be imported.")
                }
                let rel = String(file.path.dropFirst(url.path.count + 1))
                try admit(rel, v.isDirectory == true ? 0 : v.fileSize ?? 0, isDir: v.isDirectory == true) {
                    // An empty file gives way to another of its item, as in a ZIP.
                    try v.fileSize == 0 ? Data() : Artwork.load(file)
                }
            }
            if let walkError { throw walkError }
        } else {
            try readZIP(url, visit: admit)
        }
        let list = Array(choices), chosen = together(list) { craft, candidates in
            Result { () throws -> (image: (String, Data), words: Set<String>)? in
                let app = craft.hasPrefix(sharedFileArt) ? String(craft.dropFirst()) : nil
                let name = app.map { Craft.displayName($0) + " files" } ?? Craft.displayName(craft)
                // Where a format has one file with the item's own name, only the formats with that name count: beside PhotoCraft.png,
                // "PhotoCraft with Roodini.svg" was not meant for PhotoCraft, also when PhotoCraft.png is damaged.
                let own = Self.words(app.map { $0 + "-files" } ?? craft)
                let named = Dictionary(grouping: candidates.filter { $0.words == own }, by: \.ext), settled = named.values.contains { $0.count == 1 }
                // The formats in order of preference. The first file that can be used is kept, WebP as PNG.
                var cause: String?
                for ext in Artwork.formats where !settled || named[ext] != nil {
                    let matches = candidates.filter { $0.ext == ext }
                    guard matches.count <= 1 else {
                        // In the pack's own folder PhotoCraft with Roodini.png counts as PhotoCraft's too.
                        let files = Self.listing(matches.map(\.path).sorted(), most: 3)
                        throw Problem(
                            "Multiple \(ext.uppercased()) files match \(name): \(files). Import one pack at a time." + (Craft.names.contains(craft) ? Self.otherIcons : ""))
                    }
                    guard let match = matches.first else { continue }
                    do {
                        try Artwork.validate(match.data, ext: ext)
                        return (try Artwork.stored(match.data, ext: ext), [own, match.words])
                    } catch {
                        if cause == nil { cause = error.localizedDescription }
                    }
                }
                if let cause { throw Problem("\(name): \(cause)") }
                return nil
            }
        }
        // `drew`: the names of the image that each item takes, whatever their formats.
        var items = [String: (String, Data)](), drew = [String: Set<String>]()
        for ((craft, _), one) in zip(list, chosen) {
            let taken = try one.get()
            (items[craft], drew[craft]) = (taken?.image, taken?.words)
        }
        // A personal pack stores one image per format, so each can later be replaced on its own. Art named
        // FileTypes/<App>-files also stays as the app's art for the file types outside the list. A format the pack's maker
        // cleared stays without art.
        let cleared = Set(metadata?.ClearedFileTypes ?? [])
        for (shared, art) in items where shared.hasPrefix(sharedFileArt) {
            var used = explicit[shared] == true
            if !used { items[shared] = nil }
            for format in formats where format.Fallback == nil && !cleared.contains(format.Key)
                && format.Application == String(shared.dropFirst()) && items[format.Key] == nil {
                items[format.Key] = art
                used = true
            }
            // No type was left for it: the app has none in the list, or each has an image of its own.
            if !used { drew[shared] = nil }
        }
        // And what gave way to an image of its item with another name.
        for (craft, candidates) in choices { unused += candidates.filter { drew[craft]?.contains($0.words) != true }.map(\.path) }
        if items.isEmpty, let note = Self.unusedNote(unused) { throw Problem("The pack has no artwork BetterIcon can use. " + note) }
        let id = try publish(
            name: metadata?.Name
                ?? (src.isDirectory == true
                    ? url.lastPathComponent : url.deletingPathExtension().lastPathComponent),
            author: metadata?.Author ?? "", items: items, editing: nil)
        report(unused)
        return id
    }
    /// Names as a sentence has them, so many at most: A, B and 4 more.
    static func listing(_ names: [String], most: Int) -> String {
        let shown = names.count > most ? names.prefix(most) + ["\(names.count - most) more"] : names
        return shown.count < 2 ? shown.joined() : shown.dropLast().joined(separator: ", ") + " and " + shown[shown.count - 1]
    }
    private static let otherIcons = " Icons for other apps go in a folder named Beyond."
    /// The images an import had no use for, by their paths in the pack, as a sentence that names up to two and says where such
    /// an image goes, or nil when there are none.
    static func unusedNote(_ paths: [String]) -> String? {
        guard !paths.isEmpty else { return nil }
        /// The path from the folder on that says what an image in it is for (Craft.artworkOwner). In the pack's own folder that
        /// is the name alone.
        func place(_ path: String) -> [String] {
            let parts = path.components(separatedBy: "/"), folders = parts.dropLast().map { $0.lowercased() }
            return Array(parts[(folders.lastIndex(of: "beyond") ?? folders.lastIndex(of: "filetypes") ?? folders.count)...])
        }
        let places = Set(paths.map(place))
        // An image named for a help file or an uninstaller, such as PhotoCraft Help.png, is of no use in that folder either.
        let others = places.contains { $0.count == 1 && !Craft.excludes($0[0]) }
        return "Not used: " + listing(places.map { $0.joined(separator: "/") }.sorted(), most: 2) + "."
            + (others ? otherIcons
                : places.contains { $0[0].lowercased() == "filetypes" } ? " Artwork for the files of an app is named like Blender-files.png." : "")
    }
    private func readZIP(_ url: URL, visit: (String, Int, Bool, () throws -> Data) throws -> Void) throws {
        guard let archive = archive_read_new() else { throw Problem("Could not open ZIP.") }
        defer { archive_read_free(archive) }
        func failure() -> Problem {
            NSLog("BetterIcon could not read a ZIP: %@", archive_error_string(archive).map { String(cString: $0) } ?? "no reason given")
            return Problem("The ZIP can’t be read. It is damaged, has a password, is packed in a way BetterIcon can’t read, or is not a ZIP file. Get a new copy, or make it again as a normal ZIP without a password.")
        }
        guard archive_read_support_format_zip(archive) == 0,
            archive_read_open_filename(archive, url.path, 65536) == 0
        else { throw failure() }
        var entry: OpaquePointer?
        while true {
            let status = archive_read_next_header(archive, &entry)
            if status == 1 { break }
            guard status == 0, let item = entry, let raw = archive_entry_pathname(item),
                let path = String(validatingUTF8: raw)
            else { throw failure() }
            let type = archive_entry_filetype(item)
            let size = archive_entry_size(item)
            guard type == S_IFDIR || type == S_IFREG, archive_entry_symlink(item) == nil,
                archive_entry_hardlink(item) == nil, archive_entry_is_encrypted(item) == 0,
                size >= 0, size <= 128 * 1024 * 1024
            else { throw Problem("The ZIP contains a linked, encrypted, or oversized entry.") }
            try visit(path, Int(size), type == S_IFDIR) {
                var result = Data()
                var buf = [UInt8](repeating: 0, count: 32768)
                while true {
                    let n = archive_read_data(archive, &buf, buf.count)
                    guard n >= 0, result.count + n <= Int(size) else { throw failure() }
                    if n == 0 { break }
                    result.append(contentsOf: buf.prefix(n))
                }
                guard result.count == size else { throw failure() }
                return result
            }
        }
    }
    func export(_ pack: Pack, to destination: URL) throws {
        guard pack.personal else { throw Problem("Customize a built-in pack before exporting it.") }
        guard pack.canPreview || pack.canFilePreview else { throw Problem("None of the pack’s images can be read, so nothing was exported.") }
        let dir = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try fm.createDirectory(at: dir, withIntermediateDirectories: true)
        defer { try? fm.removeItem(at: dir) }
        let meta = Self.description
        // The formats an import would fill with their app's art for all of its files, and which have none here because the
        // user cleared them. An image that is only missing is no such choice.
        let cleared = formats.filter {
            $0.Fallback == nil && pack.unlisted[$0.Application] != nil && pack.documents[$0.Key] == nil && pack.leftOut[$0.Key] == nil
        }.map(\.Key)
        try save(
            SharedPack(Name: pack.name, Author: pack.author, ClearedFileTypes: cleared.isEmpty ? nil : cleared),
            at: dir.appendingPathComponent(meta))
        var names = [meta]
        var byteCount = try Data(contentsOf: dir.appendingPathComponent(meta)).count
        // An app's art for the file types outside the list goes out as FileTypes/<App>-files, which opts it in again
        // when the ZIP is imported. Its listed formats go out with their own copies. An import also gives that art to the
        // app's listed formats that have no art of their own, apart from the cleared ones the description names.
        // An icon for an app beyond ArtCraft's goes out in the Beyond folder under the app's key, where earlier versions do
        // not look, and its art for the files it opens as FileTypes/<key>-files. Art for apps that are not added here
        // travels on the same way, for whoever has them.
        var entries = pack.icons.merging(pack.documents, uniquingKeysWith: { _, doc in doc }).sorted(by: { $0.key < $1.key })
            .map {
                (stem: $0.key.hasPrefix(".") ? "FileTypes/" + String($0.key.dropFirst()) : Craft.isBeyondKey($0.key) ? "Beyond/" + $0.key : $0.key,
                 craft: $0.key, file: $0.value)
            }
        entries += pack.beyondIcons.sorted(by: { $0.key < $1.key }).map { (stem: "Beyond/" + $0.key, craft: $0.key, file: $0.value) }
        entries += pack.unlisted.merging(pack.beyondFiles, uniquingKeysWith: { own, _ in own }).sorted(by: { $0.key < $1.key }).map {
            (stem: "FileTypes/" + $0.key + "-files", craft: Craft.displayName($0.key) + " files", file: $0.value)
        }
        for (stem, craft, file) in entries {
            // Windows accepts PNG, ICO and SVG. Convert Mac-only sources on export.
            let icns = file.pathExtension == "icns"
            let name = stem + "." + (icns ? "png" : file.pathExtension)
            if let folder = stem.split(separator: "/").dropLast().first {
                try fm.createDirectory(at: dir.appendingPathComponent(String(folder)), withIntermediateDirectories: true)
            }
            if icns {
                guard let image = NSImage(contentsOf: file) else { throw Problem("Unreadable ICNS.") }
                let png = try Artwork.png(image, pixels: max(256, Artwork.dimension(file)))
                guard png.count <= Artwork.maxBytes else {
                    throw Problem("The exported PNG for \(Craft.displayName(craft)) exceeds 16 MB.")
                }
                try png.write(to: dir.appendingPathComponent(name))
            } else {
                try fm.copyItem(at: file, to: dir.appendingPathComponent(name))
            }
            byteCount += try dir.appendingPathComponent(name).resourceValues(forKeys: [.fileSizeKey]).fileSize ?? 0
            guard byteCount <= 128 * 1024 * 1024 else { throw Problem("The exported pack exceeds 128 MB.") }
            names.append(name)
        }
        let tmp = destination.deletingLastPathComponent().appendingPathComponent("." + UUID().uuidString + ".zip")
        defer { try? fm.removeItem(at: tmp) }
        let task = Process()
        task.executableURL = URL(fileURLWithPath: "/usr/bin/zip")
        task.currentDirectoryURL = dir
        // PNG and WebP are packed already: once more would take most of the time and save nothing.
        task.arguments = ["-q", "-X", "-n", ".png:.webp", tmp.path] + names
        try task.runToEnd()
        guard task.terminationStatus == 0, rename(tmp.path, destination.path) == 0 else {
            throw Problem("Could not save the ZIP.")
        }
    }
}
