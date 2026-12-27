import AppKit

/// ArtCraft Launcher shows a picture of the user's choice for an app where there is one (its Settings, Appearance, App icons).
/// BetterIcon puts the icons there that ArtCraft's apps have here. The Launcher reads them as it starts. On a Mac it changes no app
/// with them.
struct LauncherIcons {
    /// What a PNG of BetterIcon's has after its header, a text that names the program. A picture without it is the user's own.
    static let mark = Data(base64Encoded: "AAAAE3RFWHRTb2Z0d2FyZQBCZXR0ZXJJY29uuAljsA==")!
    private static let header = 33, side = 256
    /// The Launcher's own folder, and which artwork each picture was made from, by the app's ID.
    let folder: URL, record: URL
    private var pictures: URL { folder.appendingPathComponent("app-icon-overrides") }

    /// The Launcher's ID of an app: craft-anything for Craft Anything.
    static func id(_ name: String) -> String { name.replacingOccurrences(of: " ", with: "-").lowercased() }
    static func isOurs(_ picture: URL) -> Bool {
        guard let file = try? FileHandle(forReadingFrom: picture) else { return false }
        defer { try? file.close() }
        return (try? file.read(upToCount: header + mark.count))?.dropFirst(header) == mark
    }
    /// `icons`: the artwork of each app that shows some of BetterIcon's now, and its checksum, by the app's ID. A picture that the user
    /// chose in the Launcher stays, and one that they took away there comes back only when the app gets another icon.
    func give(_ icons: [String: (art: URL, digest: String)]) {
        // The Launcher has never run here.
        guard fm.fileExists(atPath: folder.appendingPathComponent("app.ron").path) else { return }
        let before = fm.fileExists(atPath: pictures.path) ? (try? saved([String: String].self, at: record, fallback: [:])) ?? [:] : [:]
        var given = before
        for id in Set(before.keys).union(icons.keys) where icons[id]?.digest != before[id] {
            let picture = pictures.appendingPathComponent(id + ".png"), there = fm.fileExists(atPath: picture.path), own = there && !Self.isOurs(picture)
            do {
                if let icon = icons[id] {
                    if own { continue }
                    guard let image = NSImage(contentsOf: icon.art) else { throw Problem("Unreadable artwork.") }
                    var png = try Artwork.png(image, pixels: Self.side)
                    png.insert(contentsOf: Self.mark, at: Self.header)
                    try fm.createDirectory(at: pictures, withIntermediateDirectories: true)
                    try png.write(to: picture, options: .atomic)
                } else if there, !own {
                    try fm.removeItem(at: picture)
                }
                given[id] = icons[id]?.digest
            } catch { NSLog("BetterIcon icons for ArtCraft Launcher: %@", error.localizedDescription) }
        }
        guard given != before else { return }
        do { try save(given, at: record) } catch { NSLog("BetterIcon icons for ArtCraft Launcher: %@", error.localizedDescription) }
    }
}
