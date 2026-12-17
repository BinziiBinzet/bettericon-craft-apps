import AppKit
import CryptoKit

// BetterIcon's own updates: which release is the newest, what is new in it, and its disk image. Everything comes from the
// project's release pages on GitHub. GitHub's API is not used: it allows 60 requests an hour for each network address.
// What a copy asks, and what later releases must keep, is in README.md, "Updates in place".

/// A version as a release's tag, a file name or Info.plist writes it: v1.37.0, 1.37.0, or with a fourth part. A missing
/// fourth part counts as 0, so 1.37.0 and 1.37.0.0 are the same.
struct ReleaseVersion: Comparable, CustomStringConvertible {
    let parts: [Int]
    init?(_ text: String?) {
        guard let text,
            let match = try? NSRegularExpression(pattern: #"\Av?(\d{1,5})\.(\d{1,5})\.(\d{1,5})(?:\.(\d{1,5}))?\z"#)
                .firstMatch(in: text, range: NSRange(text.startIndex..., in: text))
        else { return nil }
        parts = (1...4).map { group in
            Range(match.range(at: group), in: text).flatMap { Int(text[$0]) } ?? 0
        }
    }
    var description: String { parts[3] > 0 ? parts.map(String.init).joined(separator: ".") : parts.prefix(3).map(String.init).joined(separator: ".") }
    static func < (a: ReleaseVersion, b: ReleaseVersion) -> Bool { a.parts.lexicographicallyPrecedes(b.parts) }
    static func == (a: ReleaseVersion, b: ReleaseVersion) -> Bool { a.parts == b.parts }
}

/// A piece of a release's notes: a paragraph, a point of a list or a heading, in runs of one style each.
struct NoteRun: Equatable {
    var text: String
    var bold = false, italic = false, code = false
}
struct NoteBlock: Equatable {
    /// 1 to 6 for a heading, as in HTML. 0 for text.
    var heading = 0
    /// How deep in lists a point is, from 1. 0 for a paragraph.
    var level = 0
    var runs: [NoteRun]
    var text: String { runs.map(\.text).joined() }
    var model: [String: Any] {
        ["heading": heading, "level": level, "runs": runs.map { ["text": $0.text, "bold": $0.bold, "italic": $0.italic, "code": $0.code] }]
    }
}
struct ReleaseNote {
    let version: ReleaseVersion
    let blocks: [NoteBlock]
}

/// Reads the notes GitHub shows for a release, which are HTML, into blocks of plain runs.
enum ReleaseNotes {
    private static let token = try! NSRegularExpression(
        pattern: #"<!--.*?-->|<(/?)([A-Za-z][A-Za-z0-9-]*)(?:"[^"]*"|'[^']*'|[^'">])*>|([^<]+|<)"#,
        options: [.dotMatchesLineSeparators])

    /// The blocks of a page of HTML. Tags that say nothing about text are dropped and what they hold is kept, so a link is
    /// its words. Pictures, scripts and styles leave nothing.
    static func read(_ html: String) -> [NoteBlock] {
        var blocks: [NoteBlock] = [], runs: [NoteRun] = [], words = ""
        var bold = 0, italic = 0, code = 0, lists = 0, silent = 0, heading = 0, level = 0
        var space = false
        // The words read so far become a run before the style changes and before the block ends. A space between two
        // styles belongs to the first.
        func close() {
            guard !words.isEmpty else { return }
            runs.append(NoteRun(text: words, bold: bold > 0, italic: italic > 0, code: code > 0))
            words = ""
        }
        func finish() {
            close()
            if !runs.isEmpty { blocks.append(NoteBlock(heading: heading, level: heading > 0 ? 0 : level, runs: runs)) }
            runs = []
            space = false
            level = 0
        }
        func restyle() {
            if space { words += " "; space = false }
            close()
        }
        let text = html as NSString
        for match in token.matches(in: html, range: NSRange(location: 0, length: text.length)) {
            if match.range(at: 3).location != NSNotFound {
                if silent > 0 { continue }
                // Line breaks and spaces in HTML count as one space, and as none at a block's edges.
                for letter in decode(text.substring(with: match.range(at: 3))) {
                    if letter.isWhitespace { space = !words.isEmpty || !runs.isEmpty; continue }
                    if letter.unicodeScalars.allSatisfy({ CharacterSet.controlCharacters.contains($0) }) { continue }
                    if space { words += " "; space = false }
                    words.append(letter)
                }
                continue
            }
            guard match.range(at: 2).location != NSNotFound else { continue }
            let end = match.range(at: 1).length > 0, step = end ? -1 : 1
            switch text.substring(with: match.range(at: 2)).lowercased() {
            case "strong", "b": restyle(); bold = max(0, bold + step)
            case "em", "i": restyle(); italic = max(0, italic + step)
            case "code", "kbd", "tt", "samp": restyle(); code = max(0, code + step)
            case "script", "style", "svg", "template": silent = max(0, silent + step)
            case "ul", "ol": finish(); lists = max(0, lists + step)
            case "li": finish(); if !end { level = max(1, lists) }
            case let tag where tag.count == 2 && tag.hasPrefix("h") && ("1"..."6").contains(String(tag.last!)):
                finish()
                heading = end ? 0 : Int(String(tag.last!))!
            // A point's own paragraph is still the point.
            case "p":
                let point = level, started = !words.isEmpty || !runs.isEmpty
                finish()
                if !end && !started { level = point }
            case "br", "hr", "div", "pre", "blockquote", "table", "tr", "details", "summary": finish()
            case "td", "th": if end { space = !words.isEmpty || !runs.isEmpty }
            default: break
            }
        }
        finish()
        return blocks
    }
    private static let named: [String: String] = [
        "amp": "&", "lt": "<", "gt": ">", "quot": "\"", "apos": "'", "nbsp": "\u{A0}", "mdash": "—", "ndash": "–", "hellip": "…",
        "lsquo": "‘", "rsquo": "’", "ldquo": "“", "rdquo": "”", "middot": "·", "bull": "•", "copy": "©", "reg": "®", "trade": "™",
        "times": "×", "rarr": "→", "larr": "←", "laquo": "«", "raquo": "»",
    ]
    /// HTML's character references, as far as GitHub writes them in release notes.
    static func decode(_ text: String) -> String {
        guard text.contains("&") else { return text }
        var out = "", rest = Substring(text)
        while let at = rest.firstIndex(of: "&") {
            out += rest[..<at]
            let after = rest[rest.index(after: at)...]
            guard let semicolon = after.prefix(32).firstIndex(of: ";") else { out += "&"; rest = after; continue }
            let name = String(after[..<semicolon])
            var scalar: Unicode.Scalar?
            if name.hasPrefix("#x") || name.hasPrefix("#X") { scalar = UInt32(name.dropFirst(2), radix: 16).flatMap(Unicode.Scalar.init) }
            else if name.hasPrefix("#") { scalar = UInt32(name.dropFirst()).flatMap(Unicode.Scalar.init) }
            if let scalar { out.unicodeScalars.append(scalar) }
            else if let value = named[name] { out += value }
            else { out += "&" + name + ";" }
            rest = after[after.index(after: semicolon)...]
        }
        return out + rest
    }

    private static func plain(_ heading: String) -> String { String(heading.lowercased().filter { $0.isLetter || $0.isNumber }) }
    /// What is new in a release: the section under that heading. Notes without one are taken up to where they go on to
    /// downloading and installing.
    static func whatsNew(_ blocks: [NoteBlock]) -> [NoteBlock] {
        if let start = blocks.firstIndex(where: { $0.heading > 0 && plain($0.text).hasPrefix("whatsnew") }) {
            let depth = blocks[start].heading
            return Array(blocks[(start + 1)...].prefix { $0.heading == 0 || $0.heading > depth })
        }
        let rest = ["download", "install", "checksum", "sha256", "upgrad"]
        return Array(blocks.prefix { block in block.heading == 0 || !rest.contains { plain(block.text).hasPrefix($0) } })
    }
    /// The notes cover three systems. What stands under a heading for another one only, such as "Windows" or "Linux", is
    /// left out. Points that are only about another one come after the rest of their list.
    static func hereFirst(_ blocks: [NoteBlock], here: String) -> [NoteBlock] {
        var ordered: [NoteBlock] = [], later: [NoteBlock] = [], elsewhere = false, skipped = 0
        for block in blocks {
            if block.heading > 0 && (skipped == 0 || block.heading <= skipped) { skipped = otherSystem(block.text, here: here) ? block.heading : 0 }
            if skipped > 0 { continue }
            // A list ends: what was put off follows its other points.
            if block.level == 0 {
                ordered += later
                later = []
                elsewhere = false
            }
            // A point takes the points beneath it along.
            else if block.level == 1 { elsewhere = isElsewhere(block, here: here) }
            if elsewhere { later.append(block) } else { ordered.append(block) }
        }
        return ordered + later
    }
    /// By the words in bold a point starts with, or its first sentence.
    private static func isElsewhere(_ point: NoteBlock, here: String) -> Bool {
        var lead = point.runs.prefix { $0.bold }.map(\.text).joined()
        if lead.isEmpty { lead = point.text.components(separatedBy: ". ").first ?? "" }
        return otherSystem(lead, here: here)
    }
    static let systems = ["mac": #"\b(Mac|Macs|macOS)\b"#, "linux": #"\bLinux\b"#, "windows": #"\bWindows\b"#]
    static func otherSystem(_ text: String, here: String) -> Bool {
        func names(_ pattern: String) -> Bool { text.range(of: pattern, options: .regularExpression) != nil }
        return systems.contains { $0.key != here && names($0.value) } && !names(systems[here] ?? "^$")
    }
}

/// GitHub gave no answer, or none that can be used. Trying again later may help.
struct Unreachable: LocalizedError {
    let message: String
    var errorDescription: String? { message }
}

/// A release newer than the running copy, with its disk image for the Mac and the checksum published beside it.
struct AppUpdate {
    let version: ReleaseVersion
    let fileName: String
    /// Nil while the release has no disk image for the Mac with a checksum, as while its files are still being uploaded.
    /// It is not offered until then.
    let sha256: String?
    var ready: Bool { sha256 != nil }
    /// What is new since the running version, newest release first. Nil until it could be read.
    var notes: [ReleaseNote]?
}

/// Where the releases are read: GitHub, or for the checks a server on this Mac that answers as GitHub does.
protocol ReleaseSource {
    var releasesPage: URL { get }
    func latest() async throws -> ReleaseVersion
    /// The checksum published with a release for a file of it. Nil while the release has none.
    func checksum(_ version: ReleaseVersion, of file: String) async throws -> String?
    /// What is new in each release after one version and up to another, newest first.
    func notes(after: ReleaseVersion, upTo: ReleaseVersion) async throws -> [ReleaseNote]
    /// Copies a release's file to a file and checks it against the published checksum. The file is there only when it is
    /// the published one. Progress: the bytes so far, and all of them, or 0 while that is not known.
    func download(_ update: AppUpdate, to destination: URL, progress: @escaping (Int64, Int64) -> Void) async throws
}

/// The project's release pages. Each method asks once and throws when the answer cannot be used.
final class ReleaseFeed: NSObject, ReleaseSource, URLSessionTaskDelegate {
    static let projectPage = URL(string: "https://github.com/BinziiBinzet/bettericon-craft-apps")!
    static func diskImage(_ version: ReleaseVersion) -> String { "BetterIcon-\(version)-macOS.dmg" }
    private let page: URL
    /// A fixture's own server on this Mac. Such a feed never asks anything else, and the real one only HTTPS.
    private let local: Bool
    private static let pageLimit = 4 * 1024 * 1024, mostPages = 5
    private static let imageLimit: Int64 = 512 * 1024 * 1024
    private lazy var session: URLSession = {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = 40
        configuration.httpAdditionalHeaders = ["User-Agent": "BetterIcon"]
        configuration.requestCachePolicy = .reloadIgnoringLocalCacheData
        return URLSession(configuration: configuration, delegate: self, delegateQueue: nil)
    }()

    init(_ address: URL? = nil) throws {
        page = address ?? Self.projectPage
        local = address != nil
        super.init()
        guard allowed(page) else { throw Problem("A fixture's update feed must be on this Mac (http://127.0.0.1 or http://localhost).") }
    }
    var releasesPage: URL { page.appendingPathComponent("releases") }
    private func allowed(_ url: URL) -> Bool {
        local ? url.scheme == "http" && ["127.0.0.1", "localhost", "::1"].contains(url.host ?? "") : url.scheme == "https"
    }
    /// Redirects are followed here, one at a time, each to an address this feed may ask.
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
        newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void
    ) { completionHandler(nil) }

    private func ask(_ url: URL) async throws -> (Data, HTTPURLResponse) {
        do {
            let (data, response) = try await session.data(for: URLRequest(url: url))
            guard let answer = response as? HTTPURLResponse else { throw Unreachable(message: "GitHub could not be reached.") }
            return (data, answer)
        } catch let error as URLError where error.code != .cancelled {
            throw Unreachable(message: "GitHub could not be reached: " + error.localizedDescription)
        }
    }
    private func next(_ answer: HTTPURLResponse, from url: URL) -> URL? {
        guard (300..<400).contains(answer.statusCode), answer.statusCode != 304,
            let location = answer.value(forHTTPHeaderField: "Location")
        else { return nil }
        return URL(string: location, relativeTo: url)?.absoluteURL
    }
    /// An answer after at most five redirects: 200, or 404 for a file that is not there.
    private func follow(_ start: URL) async throws -> (Data, Int) {
        var url = start
        for _ in 0..<6 {
            let (data, answer) = try await ask(url)
            guard let to = next(answer, from: url) else {
                guard answer.statusCode == 200 || answer.statusCode == 404 else { throw Unreachable(message: "GitHub answered \(answer.statusCode).") }
                guard data.count <= Self.pageLimit else { throw Unreachable(message: "GitHub's answer is too large.") }
                return (data, answer.statusCode)
            }
            guard allowed(to) else { throw Unreachable(message: "GitHub led to an address BetterIcon does not use.") }
            url = to
        }
        throw Unreachable(message: "GitHub led from one address to another without end.")
    }

    /// The newest release's version, from the page its "latest" address leads to.
    func latest() async throws -> ReleaseVersion {
        var url = page.appendingPathComponent("releases/latest")
        for _ in 0..<5 {
            let (_, answer) = try await ask(url)
            // Another host's redirect, such as a sign-in page of the network, says nothing about the release.
            guard let to = next(answer, from: url), to.host == url.host, allowed(to) else { break }
            let parts = to.path.split(separator: "/")
            if parts.count >= 2, parts[parts.count - 2] == "tag" {
                // A tag that is no version, such as one for a single system, names no release.
                if let version = ReleaseVersion(parts.last.map(String.init)?.removingPercentEncoding) { return version }
                break
            }
            url = to  // The project moved or was renamed.
        }
        throw Unreachable(message: "GitHub did not say which release is the latest.")
    }
    private func download(_ version: ReleaseVersion, _ file: String) -> URL {
        page.appendingPathComponent("releases/download/v\(version)/" + file)
    }
    func checksum(_ version: ReleaseVersion, of file: String) async throws -> String? {
        let (data, status) = try await follow(download(version, "SHA256SUMS.txt"))
        guard status == 200 else { return nil }
        let row = try! NSRegularExpression(pattern: #"\A([0-9a-fA-F]{64})\s+\*?(\S.*)\z"#)
        for line in String(decoding: data, as: UTF8.self).components(separatedBy: "\n") {
            let line = line.trimmingCharacters(in: .whitespacesAndNewlines)
            guard let match = row.firstMatch(in: line, range: NSRange(line.startIndex..., in: line)),
                let sum = Range(match.range(at: 1), in: line), let name = Range(match.range(at: 2), in: line), line[name] == file
            else { continue }
            return line[sum].lowercased()
        }
        return nil
    }
    func notes(after: ReleaseVersion, upTo: ReleaseVersion) async throws -> [ReleaseNote] {
        var notes: [ReleaseNote] = [], place = page.appendingPathComponent("releases.atom")
        for _ in 0..<Self.mostPages {
            let (data, status) = try await follow(place)
            guard status == 200 else { throw Unreachable(message: "GitHub's release notes could not be read.") }
            let entries = try AtomEntries.read(data)
            var reached = false
            for (tag, html) in entries {
                guard let version = ReleaseVersion(tag) else { continue }
                if version <= after { reached = true; continue }
                if version > upTo || notes.contains(where: { $0.version == version }) { continue }
                notes.append(ReleaseNote(version: version, blocks: ReleaseNotes.hereFirst(ReleaseNotes.whatsNew(ReleaseNotes.read(html)), here: "mac")))
            }
            guard !reached, let oldest = entries.last?.tag,
                var parts = URLComponents(url: page.appendingPathComponent("releases.atom"), resolvingAgainstBaseURL: false)
            else { break }
            parts.queryItems = [URLQueryItem(name: "after", value: oldest)]
            guard let more = parts.url else { break }
            place = more
        }
        return notes.sorted { $0.version > $1.version }
    }

    // ---- Downloads ----
    func download(_ update: AppUpdate, to destination: URL, progress: @escaping (Int64, Int64) -> Void) async throws {
        guard let sha256 = update.sha256 else { throw Problem("The release has no checksum for its disk image.") }
        var url = download(update.version, update.fileName)
        let part = destination.appendingPathExtension("part")
        defer { try? fm.removeItem(at: part) }
        for hop in 0..<6 {
            var request = URLRequest(url: url)
            request.timeoutInterval = 40
            let (bytes, response) = try await session.bytes(for: request)
            guard let answer = response as? HTTPURLResponse else { throw Unreachable(message: "GitHub could not be reached.") }
            if let to = next(answer, from: url) {
                guard allowed(to), hop < 5 else { throw Unreachable(message: "GitHub led to an address BetterIcon does not use.") }
                url = to
                continue
            }
            guard answer.statusCode == 200 else { throw Unreachable(message: "GitHub answered \(answer.statusCode) for \(update.fileName).") }
            let total = answer.expectedContentLength
            guard total <= Self.imageLimit else { throw Problem(Self.tooLarge) }
            fm.createFile(atPath: part.path, contents: nil)
            let output = try FileHandle(forWritingTo: part)
            var done: Int64 = 0, received: Int64 = 0, buffer = Data(capacity: 1 << 20), shown = Date()
            progress(0, max(0, total))
            do {
                for try await byte in bytes {
                    buffer.append(byte)
                    received += 1
                    // What has arrived is told every 64 KB at most ten times a second, also on a slow connection.
                    if received & 0xFFFF == 0, Date().timeIntervalSince(shown) > 0.1 { shown = Date(); progress(received, max(0, total)) }
                    if buffer.count < 1 << 20 { continue }
                    try output.write(contentsOf: buffer)
                    done += Int64(buffer.count)
                    buffer.removeAll(keepingCapacity: true)
                    guard done <= Self.imageLimit else { throw Problem(Self.tooLarge) }
                }
                try output.write(contentsOf: buffer)
                done += Int64(buffer.count)
                try output.synchronize()
                try output.close()
            } catch {
                try? output.close()
                if let error = error as? URLError, error.code != .cancelled { throw Unreachable(message: "The connection to GitHub broke off.") }
                throw error
            }
            progress(done, max(0, total))
            guard total <= 0 || done == total else { throw Unreachable(message: "The download ended early.") }
            guard try Self.checksum(part) == sha256 else { throw Problem(Self.mismatch) }
            try? fm.removeItem(at: destination)
            try fm.moveItem(at: part, to: destination)
            return
        }
        throw Unreachable(message: "GitHub led from one address to another without end.")
    }
    static let mismatch = "The file doesn't match the checksum published with it.", tooLarge = "The file is larger than BetterIcon can be."
    static func checksum(_ file: URL) throws -> String {
        let handle = try FileHandle(forReadingFrom: file)
        defer { try? handle.close() }
        var hash = SHA256()
        while let chunk = try handle.read(upToCount: 1 << 20), !chunk.isEmpty { hash.update(data: chunk) }
        return hash.finalize().map { String(format: "%02x", $0) }.joined()
    }
}

/// Each entry of GitHub's release feed: its tag, from its id (tag:github.com,2008:Repository/1458994419/v1.36.2), and its notes
/// as HTML. A feed with a document type is not read.
final class AtomEntries: NSObject, XMLParserDelegate {
    private var entries: [(tag: String, html: String)] = []
    private var inEntry = false, field: String?, id = "", content = "", depth = 0, feed = false
    static func read(_ data: Data) throws -> [(tag: String, html: String)] {
        if data.range(of: Data("<!DOCTYPE".utf8)) != nil || data.range(of: Data("<!ENTITY".utf8)) != nil {
            throw Unreachable(message: "GitHub's release notes could not be read.")
        }
        let reader = AtomEntries(), parser = XMLParser(data: data)
        parser.shouldResolveExternalEntities = false
        parser.shouldProcessNamespaces = true
        parser.delegate = reader
        guard parser.parse(), reader.feed else { throw Unreachable(message: "GitHub's release notes could not be read.") }
        return reader.entries
    }
    private static let atom = "http://www.w3.org/2005/Atom"
    func parser(_ parser: XMLParser, didStartElement name: String, namespaceURI: String?, qualifiedName: String?, attributes: [String: String] = [:]) {
        depth += 1
        guard namespaceURI == Self.atom else { return }
        if depth == 1 { feed = name == "feed" }
        if depth == 2 && name == "entry" { inEntry = true; id = ""; content = "" }
        if inEntry && depth == 3 && (name == "id" || name == "content") { field = name }
    }
    func parser(_ parser: XMLParser, didEndElement name: String, namespaceURI: String?, qualifiedName: String?) {
        if depth == 3 { field = nil }
        if depth == 2 && inEntry && name == "entry" {
            inEntry = false
            let trimmed = id.trimmingCharacters(in: .whitespacesAndNewlines)
            if let tag = trimmed.split(separator: "/").last, !trimmed.isEmpty { entries.append((String(tag), content)) }
        }
        depth -= 1
    }
    func parser(_ parser: XMLParser, foundCharacters string: String) {
        if field == "id" { id += string } else if field == "content" { content += string }
    }
    func parser(_ parser: XMLParser, foundCDATA block: Data) {
        if field == "content" { content += String(decoding: block, as: UTF8.self) }
    }
}

/// What the running version leaves for the next start while the new one takes its place: State/app-update.json.
struct UpdateHandover: Codable {
    var from: String
    var to: String
    /// The copy that was replaced, kept beside the new one until that one has started.
    var old: String?
    static func path(_ state: URL) -> URL { state.appendingPathComponent("app-update.json") }
    static func take(_ state: URL) -> UpdateHandover? {
        let file = path(state)
        defer { try? fm.removeItem(at: file) }
        guard let attributes = try? fm.attributesOfItem(atPath: file.path), (attributes[.size] as? Int ?? 0) <= 4096,
            let data = try? Data(contentsOf: file)
        else { return nil }
        return try? JSONDecoder().decode(UpdateHandover.self, from: data)
    }
    func leave(_ state: URL) throws { try JSONEncoder().encode(self).write(to: Self.path(state), options: .atomic) }
}

/// The update in place: the new version from its disk image beside the running copy, the two exchanged, and the new one
/// opened once this one has quit. Each step throws with a reason a person can act on.
enum UpdateInPlace {
    /// Whether this copy can put another in its place: a bundle in a folder this account may write to. Not one macOS runs
    /// from a copy of its own (App Translocation), and not one on a disk image.
    static func replaceable(_ bundle: URL) -> Bool {
        let path = bundle.standardizedFileURL.path, parent = bundle.deletingLastPathComponent().path
        guard path.hasSuffix(".app"), !path.contains("/AppTranslocation/"), !path.hasPrefix("/Volumes/") else { return false }
        var volume = statfs()
        guard statfs(parent, &volume) == 0, volume.f_flags & UInt32(MNT_RDONLY) == 0 else { return false }
        return access(parent, W_OK) == 0 && access(path, W_OK) == 0
    }
    @discardableResult
    static func run(_ tool: String, _ arguments: [String]) throws -> String {
        let process = Process(), output = Pipe()
        process.executableURL = URL(fileURLWithPath: tool)
        process.arguments = arguments
        process.standardOutput = output
        process.standardError = output
        try process.run()
        let text = String(decoding: output.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self)
        process.waitUntilExit()
        guard process.terminationStatus == 0 else {
            throw Problem(text.trimmingCharacters(in: .whitespacesAndNewlines).components(separatedBy: "\n").last ?? "\(tool) failed.")
        }
        return text
    }
    /// The new version's app from the disk image, checked, as a hidden copy beside the running one.
    static func stage(_ image: URL, version: ReleaseVersion, beside bundle: URL, in folder: URL, identifier: String) throws -> URL {
        let mount = folder.appendingPathComponent("mount")
        try fm.createDirectory(at: mount, withIntermediateDirectories: true)
        try run("/usr/bin/hdiutil", ["attach", "-nobrowse", "-noautoopen", "-readonly", "-mountpoint", mount.path, image.path])
        defer { _ = try? run("/usr/bin/hdiutil", ["detach", mount.path, "-force"]) }
        let app = mount.appendingPathComponent("BetterIcon.app")
        guard let info = NSDictionary(contentsOf: app.appendingPathComponent("Contents/Info.plist")),
            info["CFBundleIdentifier"] as? String == identifier,
            ReleaseVersion(info["CFBundleShortVersionString"] as? String) == version
        else { throw Problem("The disk image doesn't hold BetterIcon \(version).") }
        if let minimum = info["LSMinimumSystemVersion"] as? String {
            let parts = minimum.split(separator: ".").map { Int($0) ?? 0 } + [0, 0, 0]
            guard ProcessInfo.processInfo.isOperatingSystemAtLeast(
                OperatingSystemVersion(majorVersion: parts[0], minorVersion: parts[1], patchVersion: parts[2]))
            else { throw Problem("BetterIcon \(version) needs macOS \(minimum) or later.") }
        }
        guard runsHere(Bundle(url: app)?.executableArchitectures?.map(\.intValue) ?? []) else {
            throw Problem("BetterIcon \(version) doesn't run on this Mac.")
        }
        try run("/usr/bin/codesign", ["--verify", "--deep", "--strict", app.path])
        let staged = bundle.deletingLastPathComponent().appendingPathComponent(".BetterIcon-\(version)-\(UUID().uuidString).app")
        try run("/usr/bin/ditto", ["--noqtn", app.path, staged.path])
        return staged
    }
    /// The running copy goes aside under a hidden name and the new one takes its place. Returns the old copy.
    static func exchange(_ bundle: URL, with staged: URL) throws -> URL {
        let old = bundle.deletingLastPathComponent().appendingPathComponent(".BetterIcon-old-\(UUID().uuidString).app")
        try fm.moveItem(at: bundle, to: old)
        do { try fm.moveItem(at: staged, to: bundle) } catch {
            try? fm.moveItem(at: old, to: bundle)
            throw error
        }
        return old
    }
    /// After a failure: the copy that was set aside back in its place, and the new one gone.
    static func putBack(_ bundle: URL, _ old: URL) {
        let failed = bundle.deletingLastPathComponent().appendingPathComponent(".BetterIcon-failed-\(UUID().uuidString).app")
        guard (try? fm.moveItem(at: bundle, to: failed)) != nil else { return }
        if (try? fm.moveItem(at: old, to: bundle)) != nil { try? fm.removeItem(at: failed) }
        else { try? fm.moveItem(at: failed, to: bundle) }
    }
    /// Opens the app once the process with this number has ended, with the arguments it had.
    /// Whether a program with these architectures runs on this Mac without a translator.
    static func runsHere(_ architectures: [Int]) -> Bool {
        var arm: Int32 = 0, size = MemoryLayout<Int32>.size
        let appleSilicon = sysctlbyname("hw.optional.arm64", &arm, &size, nil, 0) == 0 && arm == 1
        return architectures.contains(appleSilicon ? NSBundleExecutableArchitectureARM64 : NSBundleExecutableArchitectureX86_64)
    }
    /// What an update that was cut short left: its downloads, a disk image still mounted there, and the copies an update
    /// makes beside this one. Only names BetterIcon gives them, and only beside a copy that can replace itself.
    static func clearLeftovers(_ state: URL, beside bundle: URL?) {
        let updates = state.appendingPathComponent("updates")
        for item in (try? fm.contentsOfDirectory(at: updates, includingPropertiesForKeys: nil)) ?? [] {
            var inside = stat(), outside = stat()
            let mount = item.appendingPathComponent("mount")
            if stat(mount.path, &inside) == 0, stat(item.path, &outside) == 0, inside.st_dev != outside.st_dev {
                _ = try? run("/usr/bin/hdiutil", ["detach", mount.path, "-force"])
            }
        }
        try? fm.removeItem(at: updates)
        guard let bundle, replaceable(bundle) else { return }
        let folder = bundle.deletingLastPathComponent()
        let named = try? NSRegularExpression(pattern: #"^\.BetterIcon-(old|[0-9]+(\.[0-9]+){2,3})-[0-9A-F]{8}(-[0-9A-F]{4}){3}-[0-9A-F]{12}\.app$"#)
        for name in (try? fm.contentsOfDirectory(atPath: folder.path)) ?? []
        where named?.firstMatch(in: name, range: NSRange(name.startIndex..., in: name)) != nil {
            try? fm.removeItem(at: folder.appendingPathComponent(name))
        }
    }
    static func reopen(_ bundle: URL, after process: Int32, arguments: [String]) throws {
        let wait = Process()
        wait.executableURL = URL(fileURLWithPath: "/bin/sh")
        // BetterIcon allows one copy at a time, and Launch Services can count the old one as running for a moment after it
        // has ended: an open then only brings that one forward. So it is opened again until the new one runs.
        wait.arguments = ["-c", #"""
            while /bin/kill -0 "$1" 2>/dev/null; do /bin/sleep 0.2; done
            app=$2; shift 2
            for try in 1 2 3 4 5; do
                /usr/bin/open -n "$app" --args "$@"
                /bin/sleep 2
                /bin/ps -U "$(/usr/bin/id -u)" -o command= | /usr/bin/grep -qF -- "$app/Contents/MacOS/" && exit 0
            done
            """#, "sh", String(process), bundle.path] + arguments
        wait.standardOutput = FileHandle.nullDevice
        wait.standardError = FileHandle.nullDevice
        try wait.run()
    }
    /// The copy a finished update set aside, once the new version runs. Only BetterIcon's own hidden name beside it.
    static func removeOld(_ path: String?, beside bundle: URL) {
        guard let path else { return }
        let old = URL(fileURLWithPath: path)
        guard old.deletingLastPathComponent().standardizedFileURL == bundle.deletingLastPathComponent().standardizedFileURL,
            old.lastPathComponent.hasPrefix(".BetterIcon-old-"), old.pathExtension == "app"
        else { return }
        try? fm.removeItem(at: old)
    }
}
