import AppKit

/// What the window before an Apply or a Restore says, of apps (IconChanges) or of files (FileChanges). `shared`: the apps all users
/// share change too.
protocol ChangeWords {
    var heading: String { get }
    /// What its list is called for assistive technology.
    var listName: String { get }
    /// Whether the user can leave out the apps all users share.
    var asks: Bool { get }
    func sentence(shared: Bool) -> String
    func lines(shared: Bool) -> [IconChanges.Line]
}

/// What an Apply or a Restore means for the user's apps: the words of its window, and of the line that tells afterwards what became
/// of it. An app counts once, with its copies and aliases, as it has one tile.
struct IconChanges: ChangeWords {
    /// A copy of an app, or an alias of it.
    struct Item {
        let path: String, shared: Bool, alias: Bool
        /// Its icon shows in the Launcher only.
        var launcher = false
        /// Why it stays as it is. Nil for one that changes.
        var stays: Stays?
    }
    struct App {
        let name: String
        var items: [Item]
    }
    /// An app in the list, what becomes of it, and its copies and aliases for the tooltip.
    struct Line: Equatable { let name, what, tip: String }
    static let sharedToo = "Also change the apps all users share"
    static let allow = "To allow it, turn on BetterIcon in System Settings > Privacy & Security > App Management, then quit and reopen BetterIcon."
    /// The name of the pack to apply, or nil for a Restore, and of the one app it is about, if it is.
    let pack: String?, only: String?
    private(set) var apps: [App]
    /// Why an Apply has nothing to do: there is no app, or the pack has an icon for none.
    private let idle: String?

    /// `pack`: the one to apply, or nil for a Restore. A Restore of every app is about those BetterIcon has changed.
    init(_ rows: [ReviewRow], pack: Pack?, only: String? = nil) {
        self.pack = pack?.shortTitle
        self.only = only
        let about = rows.filter { $0.change || $0.stays != nil && (pack != nil || only != nil || !$0.record.isEmpty || $0.stays == .unread) }
        let states = Dictionary(about.map { ($0.app.url.path, $0) }) { first, _ in first }
        // An app has the name of its tile, also where only an alias of it is concerned.
        let all = AppCatalog.named(rows.map(\.app)).compactMap { name, family -> App? in
            let items = family.compactMap { app in
                states[app.url.path].map {
                    Item(path: app.url.path, shared: app.scope == .shared, alias: app.isAlias, launcher: $0.launcher && pack != nil, stays: $0.stays)
                }
            }
            return items.isEmpty ? nil : App(name: name, items: items)
        }.sorted { $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending }
        apps = all
        idle = pack == nil || all.contains { $0.items.contains { $0.stays != .noIcon } } ? nil
            : all.isEmpty ? " BetterIcon found no apps." : " This pack has no icon for your apps."
    }
    // ---- What is said of apps and of files alike ----
    /// "PhotoCraft’s", and "Squares’".
    static func of(_ name: String) -> String { name + (name.lowercased().hasSuffix("s") ? "’" : "’s") }
    /// What is to happen to these, as "PhotoCraft" or "40 files": they get the pack's icons, or with a Restore their own.
    static func soon(_ who: String, one: Bool, apply: Bool) -> String {
        guard apply else { return who + (one ? " gets its own icon back." : " get their own icons back.") }
        return who + (one ? " gets its icon. You can put the original one back at any time."
            : " get its icons. You can put the original ones back at any time.")
    }
    /// The same afterwards. `pack`: the name of the pack, or nil after a Restore.
    static func done(_ who: String, one: Bool, pack: String?) -> String {
        guard let pack else { return who + (one ? " has its own icon back." : " have their own icons back.") }
        return who + (one ? " has \(of(pack)) icon." : " have \(of(pack)) icons.")
    }
    /// What becomes of one that changes, in the list.
    static func gets(_ apply: Bool) -> String { apply ? "Gets the pack’s icon" : "Gets its own icon back" }
    /// How many were left as they are, `noun` by name, and why, as a sentence that follows another.
    static func left(_ count: Int, _ noun: String, _ about: [(name: String, why: Stays)]) -> String {
        guard count > 0 else { return "" }
        var reasons = [Stays](), names = [String: [String]]()
        for (name, why) in about {
            if !reasons.contains(why) { reasons.append(why) }
            names[why.words, default: []].append(name)
        }
        return (count == 1 ? " 1 \(noun) was left as it is: " : " \(count) \(noun) were left as they are: ")
            + reasons.map { "\(PackLibrary.listing(names[$0.words] ?? [], most: 3)) (\($0.words))" }.joined(separator: ", ") + "."
            + (reasons.contains(.refused) ? " " + Self.allow : "")
    }

    private func items(_ shared: Bool) -> [Item] { apps.flatMap(\.items).filter { $0.stays == nil && $0.shared == shared } }
    /// Whether anything changes, and whether something does both among the user's own apps and among those all users share: the
    /// user can then leave out the latter.
    var any: Bool { apps.contains { $0.items.contains { $0.stays == nil } } }
    var asks: Bool { !items(true).isEmpty && !items(false).isEmpty }

    // ---- The window ----
    let listName = "The apps, and what happens to each"
    var heading: String {
        pack.map { "Apply \($0)?" } ?? only.map { "Restore \(Self.of($0)) icon?" } ?? "Restore the original icons?"
    }
    /// Whether what changes of an app shows in the Launcher only.
    private static func inside(_ app: App, _ shared: Bool) -> Bool {
        app.items.allSatisfy { $0.launcher || $0.stays != nil || $0.shared && !shared }
    }
    /// How many apps change, which of them in the Launcher only, and which stay for want of a right. `shared`: the apps all users
    /// share change too.
    func sentence(shared: Bool) -> String {
        let going = apps.filter { $0.items.contains { $0.stays == nil && (shared || !$0.shared) } }, one = going.count == 1
        let inside = going.filter { Self.inside($0, shared) }
        let what = Self.soon(one ? going[0].name : "\(going.count) \(pack == nil ? "apps" : "of your apps")", one: one, apply: pack != nil)
            + (inside.isEmpty ? "" : inside.count == 1
                ? " \(one ? "It" : Self.of(inside[0].name) + " icon") shows in the Launcher only, because this account can’t change the app itself."
                : " \(inside.count == going.count ? "They" : "\(inside.count) of them") show in the Launcher only, because this account can’t change those apps.")
        let closed = apps.filter { app in
            !app.items.contains { $0.stays == nil } && app.items.contains { $0.stays == .noAccess && (shared || !$0.shared) }
        }
        guard !closed.isEmpty else { return what }
        return what + (closed.count == 1 ? " \(closed[0].name) stays as it is, because this account needs write access to it."
            : " \(closed.count) apps stay as they are, because this account needs write access to them.")
    }
    /// The apps that change, then those that stay as they are, and why.
    func lines(shared: Bool) -> [Line] {
        let what = Self.gets(pack != nil)
        let all = apps.map { app -> (stays: Bool, line: Line) in
            func why(_ item: Item) -> String? { item.stays?.words ?? (item.shared && !shared ? "all users share it" : nil) }
            let left = app.items.filter { why($0) != nil }, stays = left.count == app.items.count
            let first = (left.first { $0.stays != nil } ?? left.first).flatMap(why)
            let some = left.count == 1 ? "1 \(Self.noun(left)) stays" : "\(left.count) \(Self.noun(left)) stay"
            let what = what + (!stays && Self.inside(app, shared) ? " in the Launcher" : "")
            return (stays, Line(
                name: app.name, what: stays ? "Stays: \(first ?? "")" : left.isEmpty ? what : "\(what), but \(some)",
                tip: app.items.map {
                    ($0.path as NSString).abbreviatingWithTildeInPath + ((why($0) ?? ($0.launcher ? "in the Launcher only" : nil)).map { " · " + $0 } ?? "")
                }.joined(separator: "\n")))
        }
        return all.filter { !$0.stays }.map(\.line) + all.filter(\.stays).map(\.line)
    }
    private static func noun(_ items: [Item]) -> String {
        let alias = items.allSatisfy(\.alias)
        return items.count == 1 ? alias ? "alias" : "copy" : alias ? "aliases" : "copies"
    }

    // ---- Afterwards ----
    /// The user left out the apps all users share: there is nothing to tell them of these.
    mutating func leaveOutShared() {
        apps = apps.compactMap { app in
            let own = app.items.filter { !$0.shared }
            return own.isEmpty ? nil : App(name: app.name, items: own)
        }
    }
    /// What became of it. `told`: the items that something else on the status line is about.
    mutating func note(_ failed: [String: Stays], told: Set<String> = []) {
        apps = apps.compactMap { app in
            var tried = [Item](), others = [Item]()
            for var item in app.items where !told.contains(item.path) {
                if let why = failed[item.path] {
                    item.stays = why
                    tried.append(item)
                } else {
                    others.append(item)
                }
            }
            // The line gives one reason for each app: why what was to change did not, before why a copy was to stay anyway.
            return tried.isEmpty && others.isEmpty ? nil : App(name: app.name, items: tried + others)
        }
    }
    /// The apps that changed, by name.
    var changed: [String] { apps.filter { $0.items.contains { $0.stays == nil } }.map(\.name) }
    /// The status line: how many apps changed, and how many did not that were to.
    var outcome: String {
        let done = changed, one = done.count == 1
        guard let name = done.first else { return "No icons changed." + (idle ?? left) }
        return Self.done(one ? name : "\(done.count) apps", one: one, pack: pack) + left
    }
    /// What was left as it is, and why, as a sentence that follows another. An app of which only some copies changed is one that did:
    /// its other copies are told of where no app was left.
    var left: String {
        func stay(_ item: Item) -> Bool { item.stays != nil && item.stays != .noIcon }
        let whole = apps.filter { app in !app.items.contains { $0.stays == nil } && app.items.contains(where: stay) }
        let about = whole.isEmpty ? apps.filter { $0.items.contains(where: stay) } : whole, items = about.flatMap { $0.items.filter(stay) }
        return Self.left(
            whole.isEmpty ? items.count : whole.count, whole.isEmpty ? Self.noun(items) : whole.count == 1 ? "app" : "apps",
            about.compactMap { app in app.items.first(where: stay)?.stays.map { (app.name, $0) } })
    }
}

/// The same for the files and folders the user chose. A folder can hold very many files: it has one line, with how many of them change.
struct FileChanges: ChangeWords {
    struct Item {
        let url: URL
        var folder = false
        /// What a pass over it would do.
        var result = FolderIconResult()
        var name: String { url.lastPathComponent }
        /// One that stays as it is.
        static func staying(_ url: URL, _ why: Stays) -> Item { Item(url: url, result: FolderIconResult(left: [(url.lastPathComponent, why)])) }
    }
    /// The name of the pack to apply, or nil for a Restore.
    let pack: String?
    var items = [Item]()
    let listName = "The files, and what happens to each", asks = false
    var heading: String { pack.map { "Apply \($0)?" } ?? "Restore the original file icons?" }
    var total: FolderIconResult { items.reduce(FolderIconResult()) { $0 + $1.result } }
    private static func files(_ count: Int) -> String { count == 1 ? "1 file" : "\(count) files" }

    func sentence(shared: Bool) -> String {
        let all = total, folders = items.filter(\.folder).count, these = folders == 1 ? "this folder" : "these folders", off = all.restored
        var said = [String]()
        if pack == nil { said.append(IconChanges.soon(Self.files(off), one: off == 1, apply: false)) }
        if all.have > 0 { said.append(IconChanges.soon(Self.files(all.have), one: all.have == 1, apply: true)) }
        // A folder is kept up to date from an Apply on, until a Restore.
        if folders > 0 {
            let get = all.have == 0 ? "get its icons" : all.have == 1 ? "get it too" : "get them too"
            said.append("New files in \(these) " + (pack == nil ? "keep theirs." : get + " while BetterIcon runs."))
        }
        if pack != nil, off > 0 {
            said.append("\(Self.files(off)) \(off == 1 ? "gets its own icon" : "get their own icons") back, because no app this pack has artwork for opens "
                + (off == 1 ? "it now." : "them now."))
        }
        return said.joined(separator: " ")
    }
    func lines(shared: Bool) -> [IconChanges.Line] {
        let all = items.map { item -> (stays: Bool, line: IconChanges.Line) in
            let have = item.result.have, off = item.result.restored, left = item.result.left
            var what = [String]()
            if item.folder {
                if have > 0 { what.append("\(Self.files(have)) \(have == 1 ? "gets" : "get") the pack’s icon") }
                if off > 0 { what.append("\(Self.files(off)) \(off == 1 ? "gets its own icon" : "get their own icons") back") }
                if !left.isEmpty { what.append("\(left.count) \(left.count == 1 ? "stays" : "stay")") }
            } else if have + off > 0 { what = [IconChanges.gets(have > 0)] } else if let why = left.first?.why { what = ["Stays: \(why.words)"] }
            if what.isEmpty { what = [pack != nil ? "No file for this pack yet" : item.folder ? "Its files have their own icons already" : "Has its own icon already"] }
            return (have + off == 0, IconChanges.Line(name: item.name, what: what.joined(separator: ", "), tip: (item.url.path as NSString).abbreviatingWithTildeInPath))
        }
        return all.filter { !$0.stays }.map(\.line) + all.filter(\.stays).map(\.line)
    }
    /// The status line afterwards. `done`: what became of it, or what a pass would have done where there was nothing to change.
    func outcome(_ done: FolderIconResult) -> String {
        var said = [String]()
        if done.have > 0 { said.append(IconChanges.done(Self.files(done.have), one: done.have == 1, pack: pack)) }
        if done.restored > 0 { said.append(IconChanges.done(Self.files(done.restored), one: done.restored == 1, pack: nil)) }
        let folders = PackLibrary.listing(items.filter(\.folder).map(\.name), most: 3)
        if said.isEmpty, let pack, !folders.isEmpty { said = ["New files in \(folders) get \(IconChanges.of(pack)) icons."] }
        if said.isEmpty, pack == nil, done.left.isEmpty {
            said = [items.count > 1 ? "The files you chose have their own icons already."
                : folders.isEmpty ? "\(items.first?.name ?? "") has its own icon already." : "The files in \(folders) have their own icons already."]
        }
        return (said.isEmpty ? "No icons changed." : said.joined(separator: " ")) + IconChanges.left(done.left.count, done.left.count == 1 ? "file" : "files", done.left)
    }
}

/// The apps or files in the window of an Apply or a Restore: a box for the apps all users share, where there is a choice, and under it
/// what becomes of each.
final class ChangeList: NSView {
    let changes: ChangeWords
    private(set) var share: NSButton?
    private(set) var lines = [IconChanges.Line]()
    private let list = NSScrollView()
    /// Told of each change of the box.
    var changed: () -> Void = {}
    /// Whether the apps all users share change too.
    var shared: Bool { share?.state != .off }
    override var isFlipped: Bool { true }

    init(_ changes: ChangeWords) {
        self.changes = changes
        let width: CGFloat = 520
        super.init(frame: NSRect(x: 0, y: 0, width: width, height: 0))
        var top: CGFloat = 0
        if changes.asks {
            let box = NSButton(checkboxWithTitle: IconChanges.sharedToo, target: self, action: #selector(toggled))
            box.toolTip = "The apps in this Mac’s Applications folder, for everyone who uses it."
            box.state = .on
            box.frame = NSRect(x: 0, y: 0, width: width, height: 20)
            addSubview(box)
            share = box
            top = 28
        }
        fill()
        // Half a row at the end shows that there are more.
        list.frame = NSRect(x: 0, y: top, width: width, height: min(CGFloat(lines.count) * Self.row + 8, Self.row * 9.5 + 4) + 2)
        list.borderType = .bezelBorder
        list.hasVerticalScroller = true
        list.autohidesScrollers = true
        list.setAccessibilityLabel(changes.listName)
        addSubview(list)
        setFrameSize(NSSize(width: width, height: list.frame.maxY))
    }
    required init?(coder: NSCoder) { nil }
    private static let row: CGFloat = 22
    private func fill() {
        lines = changes.lines(shared: shared)
        let width = frame.width - 2, font = NSFont.systemFont(ofSize: NSFont.systemFontSize), at = list.contentView.bounds.origin
        // The names take the room they need, up to two fifths of it.
        let names = min(width * 0.4, (lines.map { ($0.name as NSString).size(withAttributes: [.font: font]).width }.max() ?? 0) + 20)
        let content = TopDown(frame: NSRect(x: 0, y: 0, width: width, height: Self.row * CGFloat(lines.count) + 8))
        for (index, line) in lines.enumerated() {
            let row = NSView(frame: NSRect(x: 0, y: 4 + Self.row * CGFloat(index), width: width, height: Self.row))
            let what = NSTextField(labelWithString: line.what), name = NSTextField(labelWithString: line.name)
            what.textColor = .secondaryLabelColor
            for (label, left, right) in [(name, 8, names), (what, names, width - 16)] as [(NSTextField, CGFloat, CGFloat)] {
                label.font = font
                label.lineBreakMode = .byTruncatingTail
                label.toolTip = line.tip
                label.frame = NSRect(x: left, y: 2, width: right - left, height: Self.row - 4)
                row.addSubview(label)
            }
            row.toolTip = line.tip
            content.addSubview(row)
        }
        list.documentView = content
        content.scroll(at)
    }
    @objc private func toggled() {
        fill()
        changed()
    }
}
