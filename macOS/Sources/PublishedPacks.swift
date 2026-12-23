import AppKit
import CryptoKit

// One entry is one format. Older packs can use the artwork of its fallback format.
struct ProjectFormat: Decodable {
    let Key: String
    let Application: String
    let Aliases: [String]?
    let Fallback: String?
    var extensions: [String] { [Key] + (Aliases ?? []) }
    var label: String {
        let aliases = Aliases ?? []
        if aliases.isEmpty { return Key }
        if aliases.count < 3 { return ([Key] + aliases).joined(separator: ", ") }
        return Key + ", " + aliases[0] + " +\(aliases.count - 1)"
    }
}

struct FileTile {
    let name, hint: String
    let art: URL
}

struct PackUpdateCheck: Decodable {
    let revision, baseline: String
    let count: Int
}

/// The download size of each published pack, from `Catalog/pack-sizes.tsv`. `macOS/pack-sizes.py` writes that table
/// from the pack artwork for the installer's catalog, whose SHA-256 it records on its `#catalog` line. The helper's
/// catalog has no sizes. A pack the table does not list has no known size.
enum PackSizes {
    static func load(_ resources: URL) -> [String: Int] {
        guard let text = try? String(contentsOf: resources.appendingPathComponent("Catalog/pack-sizes.tsv"), encoding: .utf8)
        else { return [:] }
        var sizes = [String: Int]()
        for line in text.split(whereSeparator: \.isNewline) where !line.hasPrefix("#") {
            let fields = line.split(separator: "\t", omittingEmptySubsequences: false)
            guard fields.count >= 2, let bytes = Int(fields[1]), bytes >= 0 else { continue }
            sizes[String(fields[0])] = bytes
        }
        return sizes
    }
}

/// Why a pack download failed, in a few plain words for the status line. The helper passes on the network library's own
/// errors, which name the whole address of a file, such as: Get "https://raw.githubusercontent.com/…": dial tcp …
struct DownloadFailure {
    /// GitHub could not be reached at all: no connection, a name that does not resolve, a proxy, a firewall or a
    /// certificate in the way, or no answer in time. The other packs would fail the same way.
    let unreachable: Bool
    /// The pack is no longer published, so trying again does not help.
    let withdrawn: Bool
    let cause: String
    init(_ error: Error) {
        var message = error.localizedDescription.trimmingCharacters(in: .whitespacesAndNewlines)
        var request = false
        // Go names the request by its method with a capital first letter: Get "https://…": …
        if let range = message.range(of: #"^[A-Z][A-Za-z]* "[^"]*": "#, options: .regularExpression) {
            message.removeSubrange(range)
            request = true
        }
        let network = #"dial tcp|no such host|connection refused|network is unreachable|no route to host|host is down|"#
            + #"timeout|deadline exceeded|tls|x509|certificate|proxyconnect|connection reset|broken pipe|\beof\b"#
        unreachable = request || message.range(of: network, options: [.regularExpression, .caseInsensitive]) != nil
        withdrawn = message.contains("no longer available to download")
        if unreachable {
            cause = "BetterIcon couldn’t reach GitHub"
        } else if let code = message.range(of: #"HTTP \d{3}"#, options: .regularExpression) {
            cause = "GitHub answered with " + message[code]
        } else if message.lowercased().hasPrefix("artwork checksum differs") {
            cause = "its artwork didn’t match the published checksum"
        } else {
            // Anything else, without addresses, as one short phrase.
            var text = message.replacingOccurrences(of: #"[a-z]+://\S+"#, with: "", options: .regularExpression)
            text = text.split(whereSeparator: \.isNewline).first.map(String.init) ?? ""
            text = text.split(whereSeparator: \.isWhitespace).joined(separator: " ")
            while let last = text.last, ".:;,".contains(last) { text.removeLast() }
            if text.count > 100 { text = String(text.prefix(99)) + "…" }
            if text.isEmpty { text = "the download failed" }
            // A sentence continues after a colon: "The service…" becomes "the service…", "HTTP…" stays.
            if let first = text.first, first.isUppercase, text.dropFirst().first?.isLowercase == true {
                text = first.lowercased() + text.dropFirst()
            }
            cause = text
        }
    }
    /// What the user reads when a pack they chose, or a refresh, failed: what did not work, why, and what to do.
    func told(_ what: String, online: String, retry: String) -> String {
        "\(what): \(cause)." + (unreachable ? " Check your internet connection, then \(online)." : withdrawn ? "" : " " + retry)
    }
    /// How the downloads ended, in a few short sentences: the packs that failed are grouped by cause, with up to three
    /// names for each.
    static func summary(downloaded done: Int, of total: Int, failed: [(title: String, cause: String)], unreachable: Bool)
        -> String
    {
        var parts = [String]()
        if unreachable {
            parts.append(
                done == 0 && failed.isEmpty
                    ? "Couldn’t download the icon packs, because BetterIcon couldn’t reach GitHub."
                    : "Downloaded \(done) of \(total) icon packs, then BetterIcon couldn’t reach GitHub.")
        } else {
            parts.append(
                failed.isEmpty
                    ? "Downloaded \(done) icon \(done == 1 ? "pack" : "packs")." : "Downloaded \(done) of \(total) icon packs.")
        }
        var causes = [String](), titles = [String: [String]]()
        for (title, cause) in failed {
            if titles[cause] == nil { causes.append(cause) }
            titles[cause, default: []].append(title)
        }
        func names(_ list: [String]) -> String {
            switch list.count {
            case 1: return list[0]
            case 2: return list[0] + " and " + list[1]
            case 3: return list[0] + ", " + list[1] + " and " + list[2]
            default: return list.prefix(3).joined(separator: ", ") + " and \(list.count - 3) more"
            }
        }
        for cause in causes.prefix(3) { parts.append("Couldn’t download \(names(titles[cause] ?? [])): \(cause).") }
        let rest = causes.dropFirst(3).reduce(0) { $0 + (titles[$1]?.count ?? 0) }
        if rest > 0 { parts.append("\(rest) more \(rest == 1 ? "pack" : "packs") couldn’t be downloaded.") }
        if unreachable || !failed.isEmpty { parts.append("Choose a pack to try it again.") }
        return parts.joined(separator: " ")
    }
}

struct PublishedPacks {
    let resources: URL
    let state: URL
    let formats: [ProjectFormat]
    init(resources: URL, state: URL) throws {
        self.resources = resources
        self.state = state.appendingPathComponent("pack-cache")
        // BetterIcon's own file types, then those main's list adds, as the pack helper last kept it. They take effect
        // as BetterIcon starts.
        let own = try JSONDecoder().decode([ProjectFormat].self, from: Data(contentsOf:
            resources.appendingPathComponent("Catalog/ProjectFileTypes.json")))
        formats = own + Lists.further(own, Lists.entries(Lists.folder(state).appendingPathComponent("ProjectFileTypes.json")))
    }
    /// The helper's answer. macOS reads WebP (ImageIO, macOS 11 and later), so a download fetches the WebP of an icon's
    /// twins and leaves out its PNG; readsWebP false fetches the PNG twins instead.
    private func run(_ args: [String], readsWebP: Bool = true) throws -> Data {
        let process = Process(), output = Pipe(), errors = Pipe()
        process.executableURL = resources.deletingLastPathComponent().appendingPathComponent("Helpers/packstore")
        process.arguments = [resources.path, state.path] + args
        var environment = ProcessInfo.processInfo.environment
        environment["BETTERICON_WEBP_READABLE"] = readsWebP ? "1" : "0"
        // The helper also gives icons to the further apps ArtCraft Launcher's catalog names.
        environment["BETTERICON_APPS"] = Craft.furtherNames.joined(separator: "\n")
        // And to the apps the user added beyond ArtCraft's. They go by their keys, each of which is the key of itself as a name
        // too: macOS takes the letters of a name apart on the way to another program, an é into an e and its accent, and packs
        // have them whole.
        environment["BETTERICON_CUSTOM_APPS"] = Craft.custom.map(\.key).joined(separator: "\n")
        // The update check counts expanded packs only while the lists show them.
        environment["BETTERICON_EXPANDED"] = Craft.beyondOn ? "1" : "0"
        process.environment = environment
        process.standardOutput = output
        process.standardError = errors
        try process.run()
        let data = output.fileHandleForReading.readDataToEndOfFile()
        let message = errors.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        guard process.terminationStatus == 0 else {
            throw Problem(String(decoding: message, as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines))
        }
        return data
    }
    private struct Entry: Decodable {
        let ID, Name, Author, Status: String
        let Icons, FileIcons, AppFileIcons: [String: String]
        let CanApps, CanFiles, HasPreview: Bool
        let HasFilePreview: Bool?
        let PreviousIDs: [String]?
        /// A chosen file of Icons, FileIcons or AppFileIcons, mapped to the other formats of its item, best first.
        let Fallbacks: [String: [String]]?
        /// The apps whose AppFileIcons art also draws file types outside the list (round S2 of the helper).
        let UnlistedFileIconApps: [String]?
        /// Art for apps beyond ArtCraft's that are not added: key to file, "" while the pack is not on this computer.
        let BeyondIcons, BeyondFileIcons: [String: String]?
        let Expanded: Bool?
    }
    /// The helper's pack list, after an action such as acquire. A download fetches an icon's WebP twin and leaves out its
    /// PNG; with readsWebP false it fetches the PNG twins instead.
    func list(_ action: String = "list", id: String? = nil, readsWebP: Bool = true) throws -> [Pack] {
        let args = [action] + (id.map { [$0] } ?? [])
        let packs = try Self.packs(from: run(args, readsWebP: readsWebP))
        // A WebP twin that can't be read leaves its icon out, because the download left out its PNG twin. Fetch the
        // pack's PNG twins then; the helper keeps the files it has, so only those are fetched. The list is then read
        // again as the Mac reads packs: one made without WebP would show every pack downloaded as WebP alone as not
        // downloaded.
        if readsWebP, action == "acquire", let id, packs.contains(where: { ($0.id == id || $0.previousIDs.contains(id)) && !$0.leftOut.isEmpty }) {
            _ = try run(args, readsWebP: false)
            return try Self.packs(from: run(["list"]))
        }
        return packs
    }
    /// The list as it is on GitHub now. Where only the pictures of the pack lists could not be looked up, it is new all the same.
    func refreshed() throws -> [Pack] {
        do { return try list("refresh") } catch let error as Problem where error.localizedDescription.hasPrefix("Pack list refreshed.") {
            NSLog("BetterIcon: %@", error.localizedDescription)
            return try list()
        }
    }
    /// The packs in the helper's list. The helper names each item's files best first: WebP, PNG, SVG, ICO. An item takes
    /// the first one that can be used, so a damaged or animated WebP gives way to its PNG. An item with no usable file
    /// is left out, with the reason. The apps that opt in to the file types outside the list take their resolved art for
    /// all of their files as that art too.
    static func packs(from data: Data) throws -> [Pack] {
        try JSONDecoder().decode([Entry].self, from: data).map { item in
            var leftOut = [String: String]()
            func resolve(_ files: [String: String], _ name: (String) -> String) -> [String: URL] {
                var chosen = [String: URL]()
                for (key, path) in files {
                    var cause: String?
                    for candidate in [path] + (item.Fallbacks?[path] ?? []) {
                        let url = URL(fileURLWithPath: candidate)
                        guard let problem = Artwork.problem(url) else {
                            chosen[key] = url
                            break
                        }
                        if cause == nil { cause = problem }
                    }
                    if chosen[key] == nil, let cause { leftOut[name(key)] = cause }
                }
                return chosen
            }
            let icons = resolve(item.Icons, Craft.displayName)
            let documents = resolve(item.FileIcons) { $0 }
            let appFiles = resolve(item.AppFileIcons) { Craft.displayName($0) + " files" }
            // The helper may list an app while the pack is not on the computer. Only art that is here counts.
            let opted = Set(item.UnlistedFileIconApps ?? [])
            let lostAppFiles = Set(item.AppFileIcons.keys).subtracting(appFiles.keys)
            var pack = Pack(id: item.ID, name: item.Name, author: item.Author, icons: icons, documents: documents,
                 appFiles: appFiles, status: item.Status, canApps: item.CanApps, canFiles: item.CanFiles,
                 hasPreview: item.HasPreview, hasFilePreview: item.HasFilePreview ?? false,
                 previousIDs: item.PreviousIDs ?? [], unlisted: appFiles.filter { opted.contains($0.key) }, leftOut: leftOut,
                 lost: Pack.Lost(
                    icons: Set(item.Icons.keys).subtracting(icons.keys), documents: Set(item.FileIcons.keys).subtracting(documents.keys),
                    appFiles: lostAppFiles, unlisted: lostAppFiles.intersection(opted)))
            // Art for apps that are not added draws nothing. The pack names the apps, and keeps the art that is here for
            // a personal copy.
            func here(_ files: [String: String]?) -> [String: URL] {
                (files ?? [:]).filter { !$0.value.isEmpty }.mapValues { URL(fileURLWithPath: $0) }.filter { Artwork.usable($0.value) }
            }
            pack.beyondIcons = here(item.BeyondIcons)
            pack.beyondFiles = here(item.BeyondFileIcons)
            pack.beyondIconApps = Set((item.BeyondIcons ?? [:]).keys)
            pack.beyondFileApps = Set((item.BeyondFileIcons ?? [:]).keys)
            pack.expanded = item.Expanded == true
            return pack
        }
    }
    /// Has the helper remove the earlier downloads of a pack, which the download now in use supersedes. An update is a new
    /// download beside the earlier one, and takes the files that did not change from it. The earlier one stays until the
    /// app has taken the update's list into use: its window shows the earlier files until then, and when a WebP of the
    /// update can't be read, list fetches the PNG files, which the helper takes from the earlier download.
    /// Without a pack, the helper removes such downloads of every pack: what updates left behind before BetterIcon removed
    /// them itself. The app asks for that once after it has started.
    func prune(_ id: String? = nil) throws {
        _ = try run(["prune"] + (id.map { [$0] } ?? []))
    }
    /// The files of a downloaded pack that are no longer as they were published: cut short, changed or gone since. The
    /// download's receipt names each file's checksum, the one the helper checks a fetched file with, so acquire fetches just
    /// these again. The files the pack draws with count, and all of the download's while an item is left out.
    func damaged(_ pack: Pack) -> [URL] {
        let drawn = [pack.icons, pack.documents, pack.appFiles].flatMap(\.values)
        let names = Set(drawn.map(\.path))
        var found = drawn.filter { !fm.fileExists(atPath: $0.path) }
        for id in [pack.id] + pack.previousIDs {
            let receipt = state.appendingPathComponent("acquired/" + digest(Data(id.utf8)))
            guard let text = try? String(contentsOf: receipt, encoding: .utf8) else { continue }
            let rows = text.split(separator: "\n").dropFirst().map { $0.components(separatedBy: "\t") }.filter { $0.count == 4 }
            // A download's folder is named by its files and their checksums, as the helper does.
            let folder = digest(Data(rows.map { $0[1] + "\t" + $0[0] }.sorted().joined(separator: "\n").utf8))
            for row in rows {
                let file = state.appendingPathComponent("downloads/" + folder + "/" + row[1])
                guard !pack.leftOut.isEmpty || names.contains(file.path), let data = try? Data(contentsOf: file) else { continue }
                let sum = Insecure.SHA1.hash(data: Data("blob \(data.count)\0".utf8) + data)
                if sum.map({ String(format: "%02x", $0) }).joined() != row[0] { found.append(file) }
            }
        }
        return found
    }
    func checkUpdates(_ previous: PackUpdateCheck?) throws -> PackUpdateCheck {
        var args = ["check-updates"]
        if let previous { args += [previous.revision, previous.baseline, String(previous.count)] }
        return try JSONDecoder().decode(PackUpdateCheck.self, from: run(args))
    }
    /// The hover strip for a pack: its app icons, or in the file type list its file artwork.
    func preview(_ pack: Pack, files fileList: Bool = false) throws -> URL? {
        func published(_ kind: [String]) throws -> URL? {
            let path = try JSONDecoder().decode(String.self, from: run(["preview", pack.id] + kind))
            return path.isEmpty ? nil : URL(fileURLWithPath: path)
        }
        let files: [URL]
        if fileList {
            // A pack of file artwork alone has one published strip. A mixed pack has one for its FileTypes folder.
            // The file type list shows strips only, so the first asks for its strip by name.
            if pack.hasFilePreview || (pack.hasPreview && !pack.canApps) {
                do { return try published([pack.hasFilePreview ? "files" : "strip"]) } catch {
                    // A strip that cannot be fetched gives way to the pack's own artwork when it is here.
                    if pack.documents.isEmpty && pack.appFiles.isEmpty { throw error }
                }
            }
            // Art for apps that are not added here shows what a pack with nothing else holds.
            let tiles = fileTiles(pack).map(\.art)
            files = !tiles.isEmpty ? tiles : pack.beyondFiles.keys.sorted().compactMap { pack.beyondFiles[$0] }
        } else if pack.hasPreview {
            return try published([])
        } else {
            let art = [pack.icons, pack.beyondIcons, pack.documents, pack.appFiles].first { !$0.isEmpty } ?? [:]
            let keys = art.keys.sorted { ($0 == Pack.lead ? "" : $0) < ($1 == Pack.lead ? "" : $1) }
            files = keys.compactMap { art[$0] }
        }
        // The first three that can be drawn: one that cannot does not cost the pack its preview.
        var images = [(file: URL, image: NSImage)]()
        for file in files where images.count < 3 {
            if let image = NSImage(contentsOf: file), image.size.width > 0, image.size.height > 0 { images.append((file, image)) }
        }
        guard !images.isEmpty else { return nil }
        let signature = images.map(\.file).map { file in
            let date = try? file.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate
            return file.path + String(date?.timeIntervalSince1970 ?? 0)
        }.joined(separator: "\n")
        let directory = state.appendingPathComponent("local-previews")
        let dest = directory.appendingPathComponent(digest(Data(signature.utf8)) + ".png")
        if fm.fileExists(atPath: dest.path) { return dest }
        let width = images.count * 70 - 6
        guard let canvas = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: width, pixelsHigh: 64,
                    bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB,
                    bytesPerRow: 0, bitsPerPixel: 0), let context = NSGraphicsContext(bitmapImageRep: canvas)
        else { return nil }
        NSGraphicsContext.saveGraphicsState()
        defer { NSGraphicsContext.restoreGraphicsState() }
        NSGraphicsContext.current = context
        context.imageInterpolation = .high
        for (idx, image) in images.map(\.image).enumerated() {
            let scale = 64 / max(image.size.width, image.size.height)
            let w = image.size.width * scale, h = image.size.height * scale
            image.draw(in: NSRect(x: CGFloat(idx * 70) + (64-w)/2, y: (64-h)/2, width: w, height: h))
        }
        context.flushGraphics()
        guard let bytes = canvas.representation(using: .png, properties: [:]) else { return nil }
        try fm.createDirectory(at: directory, withIntermediateDirectories: true)
        try bytes.write(to: dest, options: .atomic)
        return dest
    }
    /// Everything a pack stores, for an edit or a personal copy: its app icons, the art for each listed format, and each
    /// app's art for the file types outside the list, under "*" and the app's name. Its art for apps beyond ArtCraft's
    /// that are not added here goes along the same way, under each app's key.
    func storedFiles(_ pack: Pack) -> [String: URL] {
        var stored = pack.icons.merging(fileArt(pack)) { _, doc in doc }
        for (app, art) in pack.unlisted { stored[sharedFileArt + app] = art }
        for (app, art) in pack.beyondIcons { stored[app] = art }
        for (app, art) in pack.beyondFiles { stored[sharedFileArt + app] = art }
        return stored
    }
    /// The file type pack's count for Manage Icons when the pack also draws file types outside the list, such as
    /// "27 file types, plus other PhotoCraft files", or when all it has is art for the files of apps that are not added here,
    /// which Apply file icons offers to add. Nil for any other pack.
    func fileSummary(_ pack: Pack) -> String? {
        let apps = pack.unlisted.keys.map(Craft.displayName).sorted { $0.caseInsensitiveCompare($1) == .orderedAscending }
        let count = fileArt(pack).count, beyond = pack.beyondFileApps.count
        guard !apps.isEmpty else { return count > 0 || beyond == 0 ? nil : "Files of \(beyond) other \(beyond == 1 ? "app" : "apps")" }
        let others = apps.count > 2 ? "other files of \(apps.count) apps" : "other " + apps.joined(separator: " and ") + " files"
        if count == 0 { return others.prefix(1).uppercased() + others.dropFirst() }
        return "\(count) file \(count == 1 ? "type" : "types"), plus " + others
    }
    /// The artwork a pack draws a listed format with: its own, then that of its fallback, then its app's for all of its
    /// files. `lost`: the pack has lost the first of these it has, and no other takes its place.
    private enum Design { case art(URL), lost, none }
    private func design(_ format: ProjectFormat, _ pack: Pack, _ includeFallbacks: Bool) -> Design {
        if let own = pack.documents[format.Key] { return .art(own) }
        if pack.lost.documents.contains(format.Key) { return .lost }
        if let fallback = format.Fallback {
            guard includeFallbacks else { return .none }
            if let older = pack.documents[fallback] { return .art(older) }
            if pack.lost.documents.contains(fallback) { return .lost }
        }
        if let shared = pack.appFiles[format.Application] { return .art(shared) }
        return pack.lost.appFiles.contains(format.Application) ? .lost : .none
    }
    // Only Apply needs to expand older artwork to the extensions the design also covers.
    func fileArt(_ pack: Pack, includeFallbacks: Bool = false) -> [String: URL] {
        Dictionary(uniqueKeysWithValues: formats.compactMap { format in
            guard case .art(let file) = design(format, pack, includeFallbacks) else { return nil }
            return (format.Key, file)
        })
    }
    /// The listed formats whose artwork the pack has lost, and "*" and an app's key where it has lost that app's art for the
    /// file types outside the list. Files of these types stay as they are.
    func lostFileArt(_ pack: Pack) -> Set<String> {
        let listed = formats.filter { if case .lost = design($0, pack, true) { return true } else { return false } }
        return Set(listed.map(\.Key) + pack.lost.unlisted.map { sharedFileArt + $0 })
    }
    // The designs in a file type pack, by app: the one for all of an app's files, then each format's own.
    func fileTiles(_ pack: Pack) -> [FileTile] {
        let drawn = formats.filter { pack.documents[$0.Key] != nil }, art = fileArt(pack, includeFallbacks: true)
        let apps = Set(pack.appFiles.keys).union(pack.unlisted.keys).union(drawn.map(\.Application)).sorted {
            $0.caseInsensitiveCompare($1) == .orderedAscending
        }
        return apps.flatMap { app -> [FileTile] in
            let name = Craft.displayName(app)
            var tiles = [FileTile]()
            if let shared = pack.appFiles[app] ?? pack.unlisted[app] {
                // A personal pack keeps its art for each format, so only a published pack's art covers formats.
                let covered = pack.appFiles[app] == nil ? []
                    : formats.filter { $0.Application == app && art[$0.Key] == shared }.map(\.label)
                let others = pack.unlisted[app] == nil ? [] : ["Other file types " + name + " opens"]
                tiles.append(FileTile(name: name, hint: ([name + " files"] + covered + others).joined(separator: "\n"), art: shared))
            }
            for format in drawn where format.Application == app {
                tiles.append(FileTile(name: format.Key, hint: format.label + "\n" + name, art: pack.documents[format.Key]!))
            }
            return tiles
        }
    }
}
