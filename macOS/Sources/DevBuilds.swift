import AppKit
import Darwin

/// A developer build: a nightly copy of an ArtCraft app that ArtCraft Launcher unpacked beside the stable one.
struct DevBuild: Hashable {
    /// The launcher's id for the app, such as "photocraft".
    let id: String
    /// How lists name it, such as "PhotoCraft Nightly".
    let name: String
    /// The ArtCraft app it is a build of, or "" for an app BetterIcon has no artwork for.
    let craft: String
    /// The app in its own folder under the launcher's folder.
    let bundle: URL
    let program: URL
    /// That app as the launcher names it, which is how it is opened: the launcher finds a running build by this path.
    let opened: URL
    let arguments: [String]
    let version: String
    /// The Launcher's key for its tile. No app's path starts this way.
    var tileID: String { "dev:" + id }
}

/// ArtCraft Launcher keeps its developer builds under one folder of its own, the root:
///   installed.json                                   what it installed: each app's id, its nightly version and its program
///   apps/<id>/<Name> Nightly.app                     the app. It is in no apps folder, so the search for apps never finds it.
///   profiles/<id>                                    the settings the developer build keeps, apart from the stable app's
/// The launcher starts one by its program with "--launch-profile nightly-v1 --profile-root <profiles/id> --". BetterIcon
/// opens the app with the same arguments, so it opens with the same settings from either place. BetterIcon never gives a
/// developer build an icon: a file added to the app would break the signature the launcher checks before it opens one.
enum DeveloperBuilds {
    static let largestList = 8 * 1024 * 1024
    /// ArtCraft has some twenty apps. Records past this many are not looked at.
    static let mostRecords = 256

    static func defaultRoot() -> URL? {
        guard let support = fm.urls(for: .applicationSupportDirectory, in: .userDomainMask).first else { return nil }
        return support.appendingPathComponent("ArtCraft Launcher/pre-release/v1")
    }
    /// Changes when the launcher installs, updates or removes a developer build.
    static func stamp(_ root: URL?) -> String {
        guard let root else { return "" }
        var status = stat()
        guard stat(root.appendingPathComponent("installed.json").path, &status) == 0 else { return "" }
        return "\(status.st_size)|\(status.st_mtimespec.tv_sec).\(status.st_mtimespec.tv_nsec)"
    }
    private static func matches(_ text: String, _ pattern: String) -> Bool {
        text.range(of: #"\A(?:"# + pattern + #")\z"#, options: .regularExpression) != nil
    }
    /// A folder or a file that is itself there, not a link to somewhere else.
    private static func own(_ url: URL, folder: Bool) -> Bool {
        var status = stat()
        guard lstat(url.path, &status) == 0 else { return false }
        return (status.st_mode & S_IFMT) == (folder ? S_IFDIR : S_IFREG)
    }
    /// Where a file or folder really is: its path with every link on the way followed, or nil when it is not there.
    static func realPath(_ path: String) -> String? {
        guard let resolved = realpath(path, nil) else { return nil }
        defer { free(resolved) }
        return String(cString: resolved)
    }
    /// The launcher's list under the root: each app's record by its id. It is opened without following a link and without
    /// waiting on a pipe, and read no further than the limit, so nothing that stands in for the list can hold BetterIcon up.
    private static func records(_ root: URL) -> [String: Any] {
        let descriptor = Darwin.open(
            root.appendingPathComponent("installed.json").path, O_RDONLY | O_NOFOLLOW | O_NONBLOCK | O_CLOEXEC)
        guard descriptor >= 0 else { return [:] }
        let file = FileHandle(fileDescriptor: descriptor, closeOnDealloc: true)
        var status = stat()
        guard fstat(descriptor, &status) == 0, (status.st_mode & S_IFMT) == S_IFREG, Int(status.st_size) <= largestList,
            let data = try? file.read(upToCount: largestList + 1), data.count <= largestList,
            let document = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any],
            let apps = document["apps"] as? [String: Any]
        else { return [:] }
        return apps
    }
    private static func build(_ root: URL, _ id: String, _ record: Any?) -> DevBuild? {
        guard matches(id, "[a-z0-9][a-z0-9._-]{0,63}"), let record = record as? [String: Any],
            let version = record["version"] as? String, version.utf8.count <= 128,
            matches(version, #"\d+\.\d+\.\d+-nightly(?:[.+][0-9A-Za-z.+-]*)?"#),
            // Only a nightly the launcher unpacked into its own folder, for this account, is a developer build.
            record["kind"] as? String == "PortableZip", record["needs_root"] as? Bool != true,
            let recorded = record["path"] as? String
        else { return nil }
        // The record names the program inside the app: a plain absolute path that ends in
        // apps/<id>/<Name> Nightly.app/Contents/MacOS/<program>.
        let parts = recorded.split(separator: "/", omittingEmptySubsequences: false).map(String.init)
        guard recorded.hasPrefix("/"), recorded.utf8.count <= 4096, parts.count >= 7,
            // No roundabout path: every part after the leading slash is a plain name.
            parts.dropFirst().allSatisfy({ !$0.isEmpty && $0 != "." && $0 != ".." && !$0.contains("\0") })
        else { return nil }
        let tail = Array(parts.suffix(6))
        let app = tail[2], program = tail[5]
        guard tail[0] == "apps", tail[1] == id, tail[3] == "Contents", tail[4] == "MacOS", app.hasSuffix(" Nightly.app"),
            !app.hasPrefix("."), !program.isEmpty, !program.hasPrefix(".")
        else { return nil }
        // The app is the one in its own folder under the root. The record must name its program: by the same path, or
        // by the path of where that program really is. The launcher writes where a folder really is, so the two differ
        // when the account's folders are reached through a link. Nothing the list names is looked at to tell: only this
        // account's own program is.
        let folder = root.appendingPathComponent("apps").appendingPathComponent(id)
        let bundle = folder.appendingPathComponent(app)
        let binary = bundle.appendingPathComponent("Contents/MacOS").appendingPathComponent(program)
        guard own(folder, folder: true), own(bundle, folder: true), own(binary, folder: false),
            fm.isExecutableFile(atPath: binary.path), recorded == binary.path || recorded == realPath(binary.path),
            // The app must be the nightly of this app, and the program the one it names as its own.
            let info = AppCatalog.bundleInfo(bundle), let bundleID = info["CFBundleIdentifier"] as? String,
            Craft.nightlyBundleIDs(id).contains(bundleID),
            info["CFBundleExecutable"] as? String == program
        else { return nil }
        let letters = id.filter { $0.isLetter || $0.isNumber }
        let craft = Craft.names.first { $0.lowercased() == letters } ?? ""
        // The launcher names the profile beside the apps folder it recorded, spelled the same way.
        let place = "/" + tail.joined(separator: "/")
        guard recorded.hasSuffix(place) else { return nil }
        let profile = String(recorded.dropLast(place.count)) + "/profiles/" + id
        // Named as lists name its app, so Craft Anything keeps its space: the launcher's folder leaves it out.
        let name = craft.isEmpty ? String(app.dropLast(".app".count)) : Craft.displayName(craft) + " Nightly"
        let opened = URL(fileURLWithPath: String(recorded.dropLast("/Contents/MacOS/".count + program.count)), isDirectory: true)
        return DevBuild(
            id: id, name: name, craft: craft, bundle: bundle, program: binary, opened: opened,
            arguments: ["--launch-profile", "nightly-v1", "--profile-root", profile, "--"], version: version)
    }
    /// The developer builds under the root, by app id. A list that is missing, damaged, too large, not a file of its own
    /// or not the launcher's gives none: these are another program's files, and nothing about them stops BetterIcon's
    /// own apps from showing.
    static func find(_ root: URL?) -> [DevBuild] {
        guard let root else { return [] }
        let apps = records(root)
        return apps.keys.sorted().prefix(mostRecords).compactMap { build(root, $0, apps[$0]) }
    }
    /// Whether an app is inside the launcher's folder of developer builds, by whichever path it is reached: the launcher
    /// starts a build from where its folder really is, and a link may lead into the folder from anywhere. Discovery
    /// leaves those apps to the Launcher's own tiles, so Apply and Restore never touch them.
    static func holds(_ app: URL, root: URL?) -> Bool {
        guard let root else { return false }
        let plain = root.standardizedFileURL.path, path = app.standardizedFileURL.path
        if path.hasPrefix(plain + "/") { return true }
        var place = stat()
        guard stat(plain, &place) == 0 else { return false }
        // Each folder above where the app really is, up to the top: the root is the same folder by any name.
        var folder = ((realPath(path) ?? path) as NSString).deletingLastPathComponent
        while folder.count > 1 {
            var status = stat()
            if stat(folder, &status) == 0, status.st_dev == place.st_dev, status.st_ino == place.st_ino { return true }
            folder = (folder as NSString).deletingLastPathComponent
        }
        return false
    }
    /// Open a developer build with the launcher's profile for it. macOS opens it as it opens any app, so the build asks
    /// for its own permissions under its own name, and one that is already open comes to the front instead.
    static func start(_ build: DevBuild, done: @escaping (Error?) -> Void) {
        let configuration = NSWorkspace.OpenConfiguration()
        configuration.arguments = build.arguments
        NSWorkspace.shared.openApplication(at: build.opened, configuration: configuration) { _, error in
            DispatchQueue.main.async { done(error) }
        }
    }
}
