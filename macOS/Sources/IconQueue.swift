import Foundation

/// An icon chosen for an app on its Launcher tile, or the app's own one asked back there, on its way to the app.
struct IconChange {
    let id = UUID()
    let craft: String, name: String
    /// The chosen image, or nil for the app's own icon. Once it was looked at, this is BetterIcon's own copy of it.
    var image: URL?
    /// The copies of the app that the change is for, by their paths: their tiles show it before they have it. One with an icon that somebody
    /// gave it outside BetterIcon is none of them. Nil until that was looked at, and with an image that can't be used.
    var copies: Set<String>?
    /// Why the image can't be used.
    var problem: String?
    /// It was tried with others before, and now goes by itself.
    var alone = false
    var restores: Bool { image == nil }
}

/// The icon changes of the Launcher in the order they were chosen: which go next, what the tiles show meanwhile, and what is said of them.
/// It knows nothing of the window, nor how an icon is written (IconWriter).
struct IconQueue {
    /// What came of a change.
    struct Outcome {
        let change: IconChange
        /// The copies of its app as they were looked at for it, the paths of those that changed, and why others did not that were to.
        var rows = [ReviewRow](), changed = Set<String>(), failed = [String: Stays]()
        /// The name of the pack that the image was saved in.
        var pack = ""
        /// What went wrong before any copy was tried.
        var trouble: String?
        /// The app has not got what the user chose. One that had its own icon already has.
        var isWrong: Bool { trouble != nil || changed.isEmpty && (!change.restores || !failed.isEmpty || rows.contains { $0.stays != nil }) }
        init(_ change: IconChange, trouble: String? = nil) { (self.change, self.trouble) = (change, trouble) }
        /// What a plan for several apps, and what became of it, mean for the one this change is of.
        init(_ change: IconChange, _ plan: Review, _ result: IconResult, pack: String?) {
            self.change = change
            rows = plan.rows.filter { $0.app.craft == change.craft }
            let mine = Set(rows.map(\.app.url.path))
            changed = mine.intersection(result.changed)
            failed = result.failed.filter { mine.contains($0.key) }
            self.pack = pack ?? ""
        }
    }
    static let finishing = "Finishing your icon changes…"
    /// Those that wait, those that are being written, and what came of the others.
    private(set) var waiting = [IconChange](), writing = [IconChange](), outcomes = [Outcome]()
    var isEmpty: Bool { waiting.isEmpty && writing.isEmpty }

    mutating func add(_ change: IconChange) { waiting.append(change) }
    /// A change was looked at (IconWriter.look). It takes the place of an older one for the same app that hasn't begun, which is then never
    /// written. With an image that can't be used it leaves that one alone, and its own turn says what is wrong.
    mutating func looked(at change: IconChange) {
        guard let place = waiting.firstIndex(where: { $0.id == change.id }) else { return }
        waiting[place] = change
        guard change.problem == nil, let first = waiting[..<place].firstIndex(where: { $0.craft == change.craft }) else { return }
        let older = Set(waiting[..<place].filter { $0.craft == change.craft }.map(\.id))
        waiting[first] = change
        waiting.remove(at: place)
        waiting.removeAll { older.contains($0.id) }
    }
    /// What is written now: the first of those that wait, and all others that can go along. Chosen icons end up in the same pack in one save,
    /// and own icons come back together. Of an app no more than one change can be used, so the end is the same as one after the other.
    /// None while the first was not looked at yet.
    mutating func next() -> [IconChange] {
        guard writing.isEmpty, let first = waiting.first, first.copies != nil || first.problem != nil else { return [] }
        writing = first.alone || first.problem != nil ? [first]
            : waiting.filter { $0.copies != nil && !$0.alone && $0.restores == first.restores }
        let taken = Set(writing.map(\.id))
        waiting.removeAll { taken.contains($0.id) }
        return writing
    }
    /// What was being written is done. Of an app only the last word counts.
    mutating func done(_ all: [Outcome]) {
        let apps = Set(all.map(\.change.craft))
        outcomes.removeAll { apps.contains($0.change.craft) }
        outcomes += all
        writing = []
    }
    /// It could not be done. Several are tried once more, each by itself, so that one that can't be done costs only its own app. `why`: what
    /// is said of one that was by itself.
    mutating func failed(_ why: (IconChange) -> String) {
        if writing.count > 1 {
            // Not where a newer one waits. One that was not looked at yet may turn out to have an image that can't be used.
            let newer = Set(waiting.filter { $0.copies != nil }.map(\.craft))
            waiting = writing.filter { !newer.contains($0.craft) }.map { change in
                var change = change
                change.alone = true
                return change
            } + waiting
        } else {
            for change in writing {
                outcomes.removeAll { $0.change.craft == change.craft && $0.trouble != nil }
                outcomes.append(Outcome(change, trouble: why(change)))
            }
        }
        writing = []
    }
    /// BetterIcon quits: what hasn't begun never does.
    mutating func drop() { waiting = [] }

    /// Whether it still has to be looked at.
    func isNew(_ change: IconChange) -> Bool { waiting.contains { $0.id == change.id && $0.copies == nil && $0.problem == nil } }
    /// What the tiles of an app show before the app has it: its newest change.
    func shown(_ craft: String) -> IconChange? { (writing + waiting).last { $0.craft == craft && $0.copies?.isEmpty == false } }
    /// The apps that show one, each with whether that is its own icon.
    var restores: [String: Bool] { Dictionary((writing + waiting).filter { $0.copies?.isEmpty == false }.map { ($0.craft, $0.restores) }) { _, last in last } }

    // ---- What is said ----
    /// What goes on, which has the name of the first app, or nothing.
    var words: String {
        let all = writing + waiting
        return all.first.map { "Changing the icon of \($0.name)" + (all.count > 1 ? ", then \(all.count - 1) more…" : "…") } ?? ""
    }
    /// What came of it, in one line. For one app that has the words of an Apply or a Restore. Several are counted, and each that went wrong is
    /// named. `told`: the copies that something else on the status line is about.
    func line(told: Set<String> = []) -> String {
        /// These as the window of an Apply or a Restore has them.
        func changes(_ of: [Outcome]) -> IconChanges {
            var all = IconChanges(of.flatMap(\.rows), pack: nil, only: "")
            all.note(of.reduce(into: [:]) { $0.merge($1.failed) { first, _ in first } }, told: told)
            return all
        }
        let done = outcomes.filter { $0.trouble == nil }, icons = done.filter { !$0.change.restores }, own = done.filter(\.change.restores)
        let given = icons.filter { !$0.changed.isEmpty }, back = changes(own).changed, wrong = outcomes.compactMap(\.trouble)
        var said = [String]()
        if given.count > 1 { said.append("\(given.count) apps now have the icons you chose.") } else if let one = given.first {
            // Of an app that can't be changed only the Launcher shows it.
            let inside = one.rows.allSatisfy { $0.launcher || !$0.change }
            said.append(
                "\(one.change.name) now has the icon you chose" + (inside ? " in the Launcher." : one.changed.count == 1 ? "." : ", on \(one.changed.count) copies."))
        }
        said += icons.filter(\.changed.isEmpty).map { "The icon is saved in \($0.pack), but no copy of \($0.change.name) could be changed." }
        if let one = back.first { said.append(IconChanges.done(back.count > 1 ? "\(back.count) apps" : one, one: back.count == 1, pack: nil)) }
        said += own.filter { $0.changed.isEmpty && !$0.isWrong && !$0.rows.isEmpty }.map { "\($0.change.name) has its own icon already." }
        if said.isEmpty, wrong.isEmpty { said = ["No icons changed."] }
        return ([said.joined(separator: " ") + changes(done).left] + wrong).map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }.joined(separator: " ")
    }
}

/// Writes icon changes: the chosen images into the pack, and these or the apps' own icons onto the apps. It works away from the window's
/// thread, and has of the window only what it is given.
final class IconWriter {
    private let library: PackLibrary, published: PublishedPacks, icons: AppIcons, keeper: IconKeeper, search: AppSearch
    private let lock = NSLock()
    private var ending = false
    init(library: PackLibrary, published: PublishedPacks, icons: AppIcons, keeper: IconKeeper, search: AppSearch) {
        (self.library, self.published, self.icons, self.keeper, self.search) = (library, published, icons, keeper, search)
    }
    /// BetterIcon quits and can wait no longer: the app that is being written is finished, and no other begins.
    func end() {
        lock.lock()
        ending = true
        lock.unlock()
    }
    private func goes() -> Bool {
        lock.lock()
        defer { lock.unlock() }
        return !ending
    }
    /// See whether the image of a change can be used, and which copies of its app among these the change is for, unless that is known
    /// (`copies`). The chosen file can change or go before its turn, so from here on the change has a copy of it in `folder`.
    func look(at change: IconChange, among apps: [AppEntry], copies: Set<String>?, _ folder: URL) -> IconChange {
        var change = change
        do {
            if let image = change.image {
                let data = try Artwork.load(image), kind = image.pathExtension.lowercased(), copy = folder.appendingPathComponent(change.id.uuidString + "." + kind)
                try Artwork.validate(data, ext: kind)
                try fm.createDirectory(at: folder, withIntermediateDirectories: true)
                try data.write(to: copy)
                change.image = copy
            }
            let pack = Pack(id: "BetterIcon/Chosen", name: "Chosen icon", author: "", icons: change.image.map { [change.craft: $0] } ?? [:])
            let rows = copies == nil ? icons.review(apps: apps, pack: pack, scope: nil, restore: change.restores, only: [change.craft]).rows : []
            change.copies = copies ?? Set(rows.filter { $0.change || $0.alreadyDefault }.map(\.app.url.path))
        } catch { change.problem = error.localizedDescription }
        return change
    }
    /// What was written of a step, also where it ended early.
    struct Written {
        /// The pack with the images in it, and the largest of its icons.
        var pack: Pack?, largest = 0
        /// Where records of icons went with apps that were renamed or moved.
        var moved = [String: String]()
        /// The places that did not answer, the copies as they were looked at, and what became of them.
        var left = [AppCatalog.Place](), plan: Review?, result: IconResult?
        var problem: Error?
    }
    /// Write changes of one kind in one go. The images go into the pack `basis`, or into a copy of it with this name where it is no pack of
    /// the user's own. `places`: where to look for the apps.
    func write(_ changes: [IconChange], into basis: Pack, named name: String, places: [AppCatalog.Place]) -> Written {
        var done = Written()
        do {
            let restore = changes.allSatisfy(\.restores)
            if !restore {
                // Its images are looked at again: one that was lost since is left out, as in every edit.
                library.recheck(basis.id)
                let basis = library.visible([]).first { $0.id == basis.id } ?? basis
                var files = published.storedFiles(basis)
                for change in changes { files[change.craft] = change.image }
                let id = try library.store(name: name, author: basis.author, files: files, editing: basis.personal ? basis : nil)
                guard let pack = library.visible([]).first(where: { $0.id == id }) else { throw Problem("The pack is no longer on your list.") }
                done.pack = pack
                done.largest = pack.icons.values.map(Artwork.dimension).max() ?? 0
            }
            // No icon is put back after an update while one is written here.
            keeper.pause()
            let found = search.answer(places), pack = done.pack ?? .defaults
            let apps = found.apps + (restore ? icons.strays(in: found.places, beside: found.apps, bundles: found.bundles) : [])
            done.left = found.left
            done.moved = try icons.follow(apps, wait: 10)
            let plan = icons.review(apps: apps, pack: pack, scope: nil, restore: restore, only: Set(changes.map(\.craft)), left: found.left)
            done.plan = plan
            done.result = try icons.perform(plan, apps: apps, pack: pack, wait: 10, going: goes)
        } catch { done.problem = error }
        return done
    }
}
