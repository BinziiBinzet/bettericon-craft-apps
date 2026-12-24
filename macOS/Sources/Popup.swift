import AppKit
import WebKit

enum PopupTab: String {
    case launcher, manage
    // The Launcher at its smallest keeps a row of apps in view above its foot, also under the offer's line.
    var minimum: NSSize { self == .launcher ? NSSize(width: 300, height: 260) : NSSize(width: 790, height: 570) }
    var other: PopupTab { self == .launcher ? .manage : .launcher }
}

final class PopupWindow: NSWindow {
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { true }
    static func placed(size: NSSize, reserving other: NSSize, around anchor: NSPoint, in bounds: NSRect, belowMenu: Bool) -> NSRect {
        let top = belowMenu ? anchor.y : anchor.y + min(size.height, bounds.height) / 2
        return anchored(size: size, reserving: other, at: NSPoint(x: anchor.x, y: top), in: bounds)
    }
    // AppKit places windows on whole points. The first WebKit tab uses the same rounding at odd widths.
    static func divider(of frame: NSRect) -> NSPoint {
        NSPoint(x: frame.minX + floor(frame.width / 2), y: frame.maxY)
    }
    static func anchored(size: NSSize, reserving other: NSSize, at divider: NSPoint, in bounds: NSRect) -> NSRect {
        let width = min(floor(size.width), bounds.width), height = min(floor(size.height), bounds.height)
        let widest = min(max(width, floor(other.width)), bounds.width)
        let tallest = min(max(height, floor(other.height)), bounds.height)
        let left = floor(widest / 2)
        let x = min(max(bounds.minX + left, floor(divider.x)), bounds.maxX - (widest - left))
        let top = min(max(bounds.minY + tallest, floor(divider.y)), bounds.maxY)
        return NSRect(x: x - floor(width / 2), y: top - height, width: width, height: height)
    }
}

final class PopupSurface: NSView {
    var resized: (() -> Void)?
    private struct Handle {
        let area: NSRect
        let x: Int
        let y: Int

        var cursor: NSCursor {
            if #available(macOS 15, *) {
                let position: NSCursor.FrameResizePosition
                switch (x, y) {
                case (-1, -1): position = .bottomLeft
                case (1, -1): position = .bottomRight
                case (-1, 1): position = .topLeft
                case (1, 1): position = .topRight
                case (-1, 0): position = .left
                case (1, 0): position = .right
                case (0, -1): position = .bottom
                default: position = .top
                }
                return .frameResize(position: position, directions: .all)
            }
            if x == 0 { return .resizeUpDown }
            if y == 0 { return .resizeLeftRight }
            let symbol = x == y ? "arrow.down.left.and.arrow.up.right" : "arrow.up.left.and.arrow.down.right"
            guard let image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil) else { return .crosshair }
            return NSCursor(image: image, hotSpot: NSPoint(x: image.size.width / 2, y: image.size.height / 2))
        }
    }
    private var drag: (handle: Handle, frame: NSRect, pointer: NSPoint)?
    private var handles: [Handle] {
        let w = bounds.width, h = bounds.height
        let e: CGFloat = 8, c: CGFloat = 28
        return [
            Handle(area: NSMakeRect(0, c, e, h - 2*c), x: -1, y: 0),
            Handle(area: NSMakeRect(w-e, c, e, h - 2*c), x: 1, y: 0),
            Handle(area: NSMakeRect(c, 0, w - 2*c, e), x: 0, y: -1),
            Handle(area: NSMakeRect(c, h-e, w - 2*c, e), x: 0, y: 1),
            Handle(area: NSMakeRect(0, 0, c, c), x: -1, y: -1),
            Handle(area: NSMakeRect(w-c, 0, c, c), x: 1, y: -1),
            Handle(area: NSMakeRect(0, h-c, c, c), x: -1, y: 1),
            Handle(area: NSMakeRect(w-c, h-c, c, c), x: 1, y: 1),
        ]
    }
    override func resetCursorRects() {
        super.resetCursorRects()
        for handle in handles { addCursorRect(handle.area, cursor: handle.cursor) }
    }
    override func hitTest(_ point: NSPoint) -> NSView? {
        let local = convert(point, from: superview)
        if handles.contains(where: { $0.area.contains(local) }) { return self }
        return super.hitTest(point)
    }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func mouseDown(with event: NSEvent) {
        let local = convert(event.locationInWindow, from: nil)
        guard let win = window, let handle = handles.first(where: { $0.area.contains(local) }) else {
            super.mouseDown(with: event)
            return
        }
        drag = (handle, win.frame, win.convertPoint(toScreen: event.locationInWindow))
    }
    override func mouseDragged(with event: NSEvent) {
        guard let win = window, let drag else { return }
        let current = win.convertPoint(toScreen: event.locationInWindow)
        var frame = drag.frame
        let x = drag.handle.x, y = drag.handle.y
        frame.size.width = max(win.minSize.width, frame.width + CGFloat(x) * (current.x - drag.pointer.x))
        frame.size.height = max(win.minSize.height, frame.height + CGFloat(y) * (current.y - drag.pointer.y))
        if x < 0 { frame.origin.x = drag.frame.maxX - frame.width }
        if y < 0 { frame.origin.y = drag.frame.maxY - frame.height }
        if frame != win.frame { win.setFrame(frame, display: true) }
    }
    override func mouseUp(with event: NSEvent) {
        guard drag != nil else { return }
        mouseDragged(with: event)
        drag = nil
        resized?()
    }
}

final class ArtScheme: NSObject, WKURLSchemeHandler {
    enum Source {
        case file(URL)
        case app(URL)
    }
    private var sources = [String: Source]()
    /// The small copies of the artwork, and what was drawn of it, by address and size.
    private let cache = NSCache<NSString, NSData>()
    private var generation = 0
    /// Makes the pictures beside the main thread, in the order the page asks for them: those in sight come first.
    private let maker = OperationQueue()
    /// What the page waits for. WebKit ends the app over an answer to a request it has given up.
    private var waiting = [ObjectIdentifier: Operation]()
    override init() {
        super.init()
        cache.totalCostLimit = 64 * 1024 * 1024
        maker.maxConcurrentOperationCount = 4
    }
    /// The sizes in pixels the page asks for, so that most new sizes of the icons need no new pictures.
    static func steps(upTo largest: Int) -> [Int] { [64, 96, 128, 256, 512, 1024].filter { $0 < largest } + [largest] }
    func reset() {
        sources.removeAll()
        generation += 1
    }
    /// How often each artwork file was replaced at its path, which only the repair of a damaged download does.
    private var replaced = [String: Int]()
    func replace(_ files: [URL]) {
        for file in files { replaced[file.path, default: 0] += 1 }
    }
    func link(_ url: URL, system: Bool = false) -> String {
        // An app's icon can change in place. A new address after each reset keeps WebKit from reusing the old image.
        let again = system ? nil : replaced[url.path].map { ":\($0)" }
        let key = digest(Data(((system ? "app:\(generation):" : "file:") + url.path + (again ?? "")).utf8))
        sources[key] = system ? .app(url) : .file(url)
        return "bettericon-art://image/" + key
    }
    /// What an address draws: an artwork file, or the icon an app has now.
    func source(of link: String) -> (url: URL, app: Bool)? {
        guard let key = URL(string: link)?.lastPathComponent, let source = sources[key] else { return nil }
        switch source {
        case .file(let url): return (url, false)
        case .app(let url): return (url, true)
        }
    }
    func webView(_ webView: WKWebView, start task: WKURLSchemeTask) {
        guard let url = task.request.url, let source = sources[url.lastPathComponent] else {
            task.didFailWithError(URLError(.fileDoesNotExist))
            return
        }
        let size = URLComponents(url: url, resolvingAgainstBaseURL: false)?.queryItems?.first(where: {
            $0.name == "size"
        })?.value.flatMap(Int.init)
        let pixels = min(4096, max(32, size ?? 128)), key = "\(url.lastPathComponent)-\(pixels)", id = ObjectIdentifier(task)
        // What is there already goes out at once, in the order of the tiles. A sample picture is asked for without a size.
        if size == nil || pixels > Self.small, case .file(let file) = source, Self.shown.contains(file.pathExtension.lowercased()) {
            return answer(task, Result { (try Artwork.load(file), file.pathExtension.lowercased()) })
        }
        if let known = cache.object(forKey: key as NSString) { return answer(task, .success((known as Data, "png"))) }
        let work = BlockOperation { [self] in
            let picture = autoreleasepool { Result { try self.picture(source, pixels, key) } }
            // Also while a question of the app's is open.
            RunLoop.main.perform(inModes: [.common]) {
                if self.waiting.removeValue(forKey: id) != nil { self.answer(task, picture) }
            }
            CFRunLoopWakeUp(CFRunLoopGetMain())
        }
        // While the window is closed, as after a login, nobody waits for it.
        work.qualityOfService = webView.window?.isVisible == true ? .userInitiated : .utility
        waiting[id] = work
        maker.addOperation(work)
    }
    func webView(_ webView: WKWebView, stop task: WKURLSchemeTask) { waiting.removeValue(forKey: ObjectIdentifier(task))?.cancel() }
    private func answer(_ task: WKURLSchemeTask, _ picture: Result<(Data, String), Error>) {
        switch picture {
        case .success(let (bytes, kind)):
            task.didReceive(URLResponse(url: task.request.url!, mimeType: "image/" + kind, expectedContentLength: bytes.count, textEncodingName: nil))
            task.didReceive(bytes)
            task.didFinish()
        case .failure(let error): task.didFailWithError(error)
        }
    }
    /// The kinds of artwork WebKit gets as they are, but for the sizes up to `small`: it draws a copy of that size in a fraction of
    /// the time.
    private static let shown = ["png", "webp"], small = 256
    /// A picture at a size, and its kind. Nothing is drawn at more pixels than it has.
    private func picture(_ source: Source, _ pixels: Int, _ key: String) throws -> (Data, String) {
        let bytes: Data
        switch source {
        case .app(let app): return (try drawn(NSWorkspace.shared.icon(forFile: app.path), pixels), "png")
        case .file(let file):
            let kind = file.pathExtension.lowercased()
            if Self.shown.contains(kind) {
                let whole = try Artwork.load(file)
                guard let copy = Artwork.smaller(whole, pixels: pixels) else { return (whole, kind) }
                bytes = copy
            } else {
                guard let image = NSImage(contentsOf: file) else { throw Problem("Unreadable artwork.") }
                bytes = try kind == "svg" ? Artwork.png(image, pixels: pixels) : drawn(image, pixels)
            }
        }
        cache.setObject(bytes as NSData, forKey: key as NSString, cost: bytes.count)
        return (bytes, "png")
    }
    private func drawn(_ image: NSImage, _ pixels: Int) throws -> Data {
        try Artwork.png(image, pixels: min(pixels, image.representations.map { max($0.pixelsWide, $0.pixelsHigh) }.max() ?? pixels))
    }
}
