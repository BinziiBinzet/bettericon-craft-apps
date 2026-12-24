import AppKit
import UniformTypeIdentifiers

/// Which ArtCraft app opens a file by default, for the files of types outside BetterIcon's list (ProjectFileTypes.json).
/// Such a file takes the file type pack's art for that app, when the pack has art for all of that app's files that its
/// artist named FileTypes/<App>-files.
///
/// Launch Services is asked about the file itself, so a file given another app with Get Info's "Open with" counts. A
/// file without such a choice of its own (the com.apple.LaunchServices.OpenWith extended attribute) opens with the
/// default app of its type, which one pass asks once per extension. Each pass makes its own instance, so a default the
/// user changes is seen at the next pass.
final class FileOpeners {
    /// The app Launch Services opens a file with. The checks replace it.
    static var lookup: (URL) -> URL? = { NSWorkspace.shared.urlForApplication(toOpen: $0) }
    /// The ArtCraft app an app bundle is, or the app the user added, told the way BetterIcon tells the apps it finds. The
    /// checks replace it.
    static var identify: (URL) -> String? = { AppCatalog.identify($0)?.craft }
    static let openWith = "com.apple.LaunchServices.OpenWith"
    /// The app that opens a file by default, if any, and the ArtCraft app it is, if it is one.
    struct Opener {
        let app: URL?
        let craft: String?
    }
    private let lock = NSLock()
    private var byExtension = [String: Opener]()
    private var byApp = [String: String?]()
    private var asked = 0
    /// How often this pass asked Launch Services.
    var lookups: Int {
        lock.lock()
        defer { lock.unlock() }
        return asked
    }
    init() {}
    /// The ArtCraft app, or the app the user added, that opens this file by default, or nil. An added app never counts
    /// for a type a system runs, installs or follows when one is opened: its art would make such a file look like a
    /// document.
    func craft(for file: URL) -> String? {
        guard let craft = opener(for: file).craft else { return nil }
        if Craft.isCustom(craft), Lists.blocked.contains("." + file.pathExtension.lowercased()) { return nil }
        return craft
    }
    /// The app that opens this file by default, and which ArtCraft app it is.
    func opener(for file: URL) -> Opener {
        let ext = file.pathExtension.lowercased()
        let own = getxattr(file.path, Self.openWith, nil, 0, 0, XATTR_NOFOLLOW) >= 0
        lock.lock()
        let known = own ? nil : byExtension[ext]
        lock.unlock()
        if let known { return known }
        lock.lock()
        asked += 1
        lock.unlock()
        let found = Self.lookup(file).map { Opener(app: $0, craft: app($0)) } ?? Opener(app: nil, craft: nil)
        if !own {
            lock.lock()
            byExtension[ext] = found
            lock.unlock()
        }
        return found
    }
    private func app(_ bundle: URL) -> String? {
        let key = bundle.standardizedFileURL.path
        lock.lock()
        let known = byApp[key]
        lock.unlock()
        if let known { return known }
        let craft = Self.identify(bundle)
        lock.lock()
        byApp[key] = .some(craft)
        lock.unlock()
        return craft
    }
}

/// One review of files chosen in Apply file icons… or Restore file icons…, with the pack it applies.
struct FilePlan {
    /// A Restore, also as a part of an Apply: files of types outside the list whose opener no longer gets art from the pack have
    /// their own icons back.
    let review: Review
    let apps: [AppEntry]
    let pack: Pack
    /// Its files, each with what becomes of it.
    var files: [FileChanges.Item] {
        review.rows.map { row in
            var item = FileChanges.Item(url: row.app.url)
            if row.change {
                if review.restore { item.result.restored = 1 } else if row.current { item.result.current = 1 } else { item.result.changed = 1 }
            } else if let why = row.stays, !review.restore || !row.record.isEmpty || why == .unread {
                // A Restore has nothing to say of a file that BetterIcon holds no record of.
                item.result.left = [(row.app.name, why)]
            }
            return item
        }
    }
}

/// The kinds of items the file panel of Apply file icons… and Restore file icons… offers. Folders and regular files, and
/// never an app or a document package: its insides belong to the app or document, and changing them breaks an app's
/// signature. Apply offers the listed formats the pack draws, and every file while the pack draws other file types too
/// (`catchAll`) or chosen files carry such an icon from BetterIcon, which the next Apply may take off again.
func filePanelTypes(restore: Bool, formats: [ProjectFormat], catchAll: Bool) -> [UTType] {
    guard !restore && !catchAll else { return [.folder, .data] }
    return [.folder] + formats.flatMap(\.extensions).compactMap { UTType(filenameExtension: String($0.dropFirst())) }
}

extension AppIcons {
    /// The reviews for files the user chose, and the chosen files that none is about, each with a reason. A listed format
    /// takes the artwork for its design, as always. With Apply, a file of a type outside the list takes the pack's art for
    /// the ArtCraft app that opens it by default, asked file by file; a file whose icon BetterIcon set that way, and whose
    /// opener no longer gets art, has its saved icon back. With Restore, every chosen file has its saved icon back. Such a
    /// file is recorded under its own extension, so Restore finds it whatever opens it now. A file whose icon comes from a
    /// folder BetterIcon keeps up to date is that folder's: two owners of one icon would undo each other's work. A file whose
    /// artwork the pack has lost (`lost`, see PublishedPacks.lostFileArt) stays as it is.
    func filePlans(
        _ urls: [URL], pack: Pack, artwork: [String: URL], lost: Set<String> = [], formats: [ProjectFormat], restore: Bool,
        unlisted: (URL) -> Bool, openers: FileOpeners
    ) -> (plans: [FilePlan], skipped: [FileChanges.Item]) {
        func entry(_ file: URL, _ craft: String) -> AppEntry {
            AppEntry(name: file.lastPathComponent, craft: craft, url: file, launchURL: file, bundleID: "", scope: .personal,
                isDocument: true)
        }
        var listed = [AppEntry](), releasing = [AppEntry]()
        var groups = [(art: URL, apps: [AppEntry])]()
        var skipped = [FileChanges.Item]()
        for file in urls {
            let ext = "." + file.pathExtension.lowercased(), type = formats.first { $0.extensions.contains(ext) }
            let target = entry(file, type?.Key ?? ext)
            if FolderIcons.isMarked(file), !(restore && hasRecord(file.path)) {
                skipped.append(.staying(file, .because("in a folder BetterIcon keeps up to date")))
            } else if restore {
                listed.append(target)
            } else if let type {
                if artwork[type.Key] != nil { listed.append(target) } else { skipped.append(.staying(file, lost.contains(type.Key) ? .lost : .noIcon)) }
            } else if !unlisted(file) {
                skipped.append(.staying(file, ext == "." ? .because("no extension") : .noDocument))
            } else {
                let craft = openers.craft(for: file)
                if let art = craft.flatMap({ pack.unlisted[$0] }) {
                    if let index = groups.firstIndex(where: { $0.art == art }) { groups[index].apps.append(target) }
                    else { groups.append((art, [target])) }
                } else if let craft, lost.contains(sharedFileArt + craft) {
                    skipped.append(.staying(file, .lost))
                } else if hasRecord(file.path) {
                    releasing.append(target)
                } else {
                    skipped.append(.staying(file, .noIcon))
                }
            }
        }
        var plans = [FilePlan]()
        if !listed.isEmpty {
            let filePack = Pack(id: pack.id, name: pack.name, author: pack.author, icons: artwork)
            plans.append(FilePlan(review: review(apps: listed, pack: filePack, scope: .personal, restore: restore),
                apps: listed, pack: filePack))
        }
        for group in groups {
            // The files of one app's art, under their own extensions.
            let art = Dictionary(group.apps.map { ($0.craft, group.art) }, uniquingKeysWith: { first, _ in first })
            let filePack = Pack(id: pack.id, name: pack.name, author: pack.author, icons: art)
            plans.append(FilePlan(review: review(apps: group.apps, pack: filePack, scope: .personal, restore: false),
                apps: group.apps, pack: filePack))
        }
        if !releasing.isEmpty {
            plans.append(FilePlan(review: review(apps: releasing, pack: .defaults, scope: .personal, restore: true),
                apps: releasing, pack: .defaults))
        }
        return (plans, skipped)
    }
    /// The Restore of those of these files that are in a folder, or of this one file.
    func restorePlan(in item: URL) -> FilePlan {
        let files = chosenFiles(in: item.path).files
        return FilePlan(review: review(apps: files, pack: .defaults, scope: .personal, restore: true), apps: files, pack: .defaults)
    }
}
