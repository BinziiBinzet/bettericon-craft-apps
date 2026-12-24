import AppKit
import Compression
import ImageIO
import zlib

enum Artwork {
    static let maxBytes = 16 * 1024 * 1024
    // In order of preference when a personal pack offers one icon in several formats. WebP goes directly ahead of PNG.
    static let formats = ["svg", "ico", "webp", "png", "icns"]
    /// Why a WebP file cannot be used. The texts are the same on every platform.
    static let webpAnimated = "Animated WebP artwork is not supported."
    static let webpDamaged = "The WebP file is damaged or incomplete."
    static let webpMislabeled = "The file is named .webp but is not a WebP image."
    static let webpOversized = "WebP artwork must be at most 4096 pixels per side."
    /// Follows the animated cause where the user chose the file.
    static let stillImage = " Choose a still image."
    /// The WebP byte rule every platform applies before it decodes: why the file's first bytes (at least 30) and its
    /// length rule it out, or nil when they pass. Integers are little-endian. A file whose damage lies behind a valid
    /// header passes.
    static func webpProblem(_ head: Data, length: Int) -> String? {
        let b = [UInt8](head.prefix(30))
        guard length >= 30, length <= maxBytes, b.count == 30 else { return webpDamaged }
        func u16(_ i: Int) -> Int { Int(b[i]) | Int(b[i + 1]) << 8 }
        func u24(_ i: Int) -> Int { u16(i) | Int(b[i + 2]) << 16 }
        func u32(_ i: Int) -> Int { u24(i) | Int(b[i + 3]) << 24 }
        guard Array(b[0..<4]) == Array("RIFF".utf8), Array(b[8..<12]) == Array("WEBP".utf8) else { return webpMislabeled }
        // Bytes after the RIFF chunk are allowed. A RIFF chunk longer than the file is a truncated file.
        guard u32(4) + 8 <= length else { return webpDamaged }
        let width: Int, height: Int
        switch Array(b[12..<16]) {
        case Array("VP8 ".utf8):
            guard b[23] == 0x9D, b[24] == 0x01, b[25] == 0x2A else { return webpDamaged }
            (width, height) = (u16(26) & 0x3FFF, u16(28) & 0x3FFF)
        case Array("VP8L".utf8):
            guard b[20] == 0x2F else { return webpDamaged }
            let bits = u32(21)
            (width, height) = ((bits & 0x3FFF) + 1, ((bits >> 14) & 0x3FFF) + 1)
        case Array("VP8X".utf8):
            // The animation flag refuses even a one-frame animation, as on every platform.
            if b[20] & 0x02 != 0 { return webpAnimated }
            (width, height) = (u24(24) + 1, u24(27) + 1)
        default: return webpDamaged
        }
        guard (1...4096).contains(width), (1...4096).contains(height) else { return webpOversized }
        return nil
    }
    /// Why a pack's artwork file cannot be used, or nil when it can. Only WebP is checked: the byte rule, then ImageIO's
    /// reading of the header, which costs a fraction of a millisecond. ImageIO does not look at the image data here, and
    /// it decodes image data that was damaged behind a valid header without an error, so such a file is not caught. A file
    /// of any format that `noteDamage` was told of cannot be used either, until another takes its place.
    /// problem's answers in this session, by the file's path, size and modification date. Each listing of the packs
    /// checks every downloaded WebP, at launch and again after each pack a bulk download brings, so a file that has not
    /// changed is checked once. An empty string stands for no problem. NSCache is safe to use from any thread.
    private static let checked = NSCache<NSString, NSString>()
    static func problem(_ url: URL) -> String? {
        let kind = url.pathExtension.lowercased()
        damageLock.lock()
        let noted = damage
        damageLock.unlock()
        guard kind == "webp" || !noted.isEmpty else { return nil }
        guard let (mark, size) = stamp(url) else { return kind == "webp" ? webpDamaged : nil }
        if noted.contains(mark) { return kind == "webp" ? webpDamaged : damaged(kind) }
        guard kind == "webp" else { return nil }
        let key = mark as NSString
        if let known = checked.object(forKey: key) { return known.length == 0 ? nil : known as String }
        let found = examine(url, size: size)
        checked.setObject((found ?? "") as NSString, forKey: key)
        return found
    }
    /// What tells an artwork file from a later one at its path, and its size, or nil when it is no file of a usable size.
    private static func stamp(_ url: URL) -> (String, Int)? {
        guard let values = try? url.resourceValues(forKeys: [.isRegularFileKey, .isSymbolicLinkKey, .fileSizeKey, .contentModificationDateKey]),
            values.isRegularFile == true, values.isSymbolicLink != true, let size = values.fileSize, (1...maxBytes).contains(size)
        else { return nil }
        return ("\(url.path)|\(size)|\(values.contentModificationDate?.timeIntervalSinceReferenceDate ?? 0)", size)
    }
    /// Downloaded files that are no longer as they were published, by their stamps.
    private static var damage = Set<String>()
    private static let damageLock = NSLock()
    static func noteDamage(_ files: [URL]) {
        let stamps = files.compactMap { stamp($0)?.0 }
        damageLock.lock()
        damage.formUnion(stamps)
        damageLock.unlock()
    }
    private static func damaged(_ kind: String) -> String { "The \(kind.uppercased()) file is damaged or incomplete." }
    /// Whether an image a personal pack keeps is there and whole. It was decoded before it was kept, so this is a quick
    /// look: a file of its own with all of its image data, an SVG that parses, and a header ImageIO reads. A file that has not
    /// changed is looked at once.
    static func draws(_ url: URL) -> Bool {
        guard let (mark, _) = stamp(url) else { return false }
        let key = mark as NSString
        if let known = whole.object(forKey: key) { return known.boolValue }
        let kind = url.pathExtension.lowercased(), found: Bool
        if kind == "svg" {
            found = (try? Data(contentsOf: url)).map { XMLParser(data: $0).parse() } ?? false
        } else {
            let data = (try? Data(contentsOf: url, options: .mappedIfSafe)) ?? Data()
            found = !broken(data, kind) && (kind == "png" ? data.starts(with: pngHead) : dimension(url) > 0)
        }
        whole.setObject(NSNumber(value: found), forKey: key)
        return found
    }
    private static let whole = NSCache<NSString, NSNumber>()
    /// Whether an artwork file can be used now: it is there and whole as far as its own data tells, and nothing was noted of it.
    static func usable(_ url: URL) -> Bool { draws(url) && problem(url) == nil }
    private static let pngHead: [UInt8] = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]
    /// Whether a PNG, an ICO or an ICNS file lacks image data, or has data that was changed since it was made. ImageIO does not
    /// say so: it draws what it can of such a file, which would pass for an image with a part missing. A file that is none of
    /// its kind at all is not broken.
    private static func broken(_ data: Data, _ kind: String) -> Bool {
        switch kind {
        case "png": return data.starts(with: pngHead) && brokenPNG(data)
        case "ico": return data.starts(with: [0, 0, 1, 0]) && brokenICO(data)
        case "icns": return data.starts(with: Array("icns".utf8)) && brokenICNS(data)
        default: return false
        }
    }
    /// ImageIO stops drawing at a piece of the image data whose checksum is wrong, unless it is the last one. A file that lacks
    /// only what follows the data, such as its end mark, is drawn whole.
    private static func brokenPNG(_ png: Data) -> Bool {
        var at = png.startIndex + 8, ended = false, pieces = [(data: Range<Int>, right: Bool)]()
        while !ended, at + 8 <= png.endIndex {
            let kind = String(decoding: png[at + 4..<at + 8], as: UTF8.self), end = at + 8 + number(png, at, 4)
            ended = kind == "IEND"
            if ["IHDR", "PLTE", "IDAT"].contains(kind) {
                let right = end + 4 > png.endIndex || checksum(png[at + 4..<end]) == number(png, end, 4)
                if kind == "IDAT" { pieces.append((at + 8..<min(end, png.endIndex), right)) } else if !right { return true }
            }
            at = end + 4
        }
        guard pieces.dropLast().allSatisfy(\.right) else { return true }
        // Without its end mark the file does not say whether more data should follow. The data itself does, and it also tells
        // whether it is the last piece that is wrong or only that piece's checksum.
        guard !ended || pieces.last?.right == false else { return false }
        let packed = pieces.reduce(into: Data()) { $0 += png[$1.data] }
        return !unpacks(packed) || (pieces.last?.right == false && !matches(packed))
    }
    private static func brokenICO(_ ico: Data) -> Bool {
        let start = ico.startIndex
        guard ico.count >= 6 else { return true }
        let count = number(ico, start + 4, 2, little: true)
        guard ico.count >= 6 + count * 16 else { return true }
        return (0..<count).contains { entry in
            let at = start + number(ico, start + 6 + entry * 16 + 12, 4, little: true)
            guard at + 40 <= ico.endIndex else { return true }
            let picture = ico[at...]
            if picture.starts(with: pngHead) { return brokenPNG(picture) }
            // A bitmap: its header, its colors and the rows, twice as many as it has, because the mask's are counted in.
            let width = number(ico, at + 4, 4, little: true), rows = number(ico, at + 8, 4, little: true) / 2
            let bits = number(ico, at + 14, 2, little: true), used = number(ico, at + 32, 4, little: true)
            guard (1...4096).contains(width), (1...4096).contains(rows), [1, 4, 8, 16, 24, 32].contains(bits) else { return false }
            let colors = bits <= 8 ? (1...256).contains(used) ? used : 1 << bits : 0
            return picture.count < number(ico, at, 4, little: true) + colors * 4 + (width * bits + 31) / 32 * 4 * rows
        }
    }
    private static func brokenICNS(_ icns: Data) -> Bool {
        var at = icns.startIndex + 8
        while at + 8 <= icns.endIndex {
            let kind = String(decoding: icns[at..<at + 4], as: UTF8.self), size = number(icns, at + 4, 4)
            guard size >= 8 else { return false }
            // What is no picture draws nothing, so it can be short.
            if at + size > icns.endIndex { return !["TOC ", "icnV", "name", "info"].contains(kind) }
            let picture = icns[at + 8..<at + size]
            if picture.starts(with: pngHead), brokenPNG(picture) { return true }
            at += size
        }
        return false
    }
    private static func number(_ data: Data, _ at: Int, _ bytes: Int, little: Bool = false) -> Int {
        let field = data[at..<at + bytes]
        return little ? field.reversed().reduce(0) { $0 << 8 | Int($1) } : field.reduce(0) { $0 << 8 | Int($1) }
    }
    private static func checksum(_ data: Data) -> Int {
        data.withUnsafeBytes { bytes in Int(crc32(0, bytes.bindMemory(to: UInt8.self).baseAddress, uInt(bytes.count))) }
    }
    /// Whether a zlib stream unpacks to what its own checksum was made of.
    private static func matches(_ stream: Data) -> Bool {
        var state = z_stream(), room = [UInt8](repeating: 0, count: 65536), source = [UInt8](stream)
        guard inflateInit_(&state, ZLIB_VERSION, Int32(MemoryLayout<z_stream>.size)) == Z_OK else { return false }
        defer { inflateEnd(&state) }
        return source.withUnsafeMutableBufferPointer { packed in
            state.next_in = packed.baseAddress
            state.avail_in = uInt(packed.count)
            while true {
                let status = room.withUnsafeMutableBufferPointer { space -> Int32 in
                    state.next_out = space.baseAddress
                    state.avail_out = uInt(space.count)
                    return inflate(&state, Z_NO_FLUSH)
                }
                if status != Z_OK { return status == Z_STREAM_END }
            }
        }
    }
    /// Whether a zlib stream is there to its end: a header of two bytes, the packed data, which says where it ends, and a
    /// checksum of four. Without the whole checksum ImageIO leaves out rows too.
    private static func unpacks(_ stream: Data) -> Bool {
        let packed = [UInt8](stream.dropFirst(2).dropLast(4)), room = 65536
        let state = UnsafeMutablePointer<compression_stream>.allocate(capacity: 1)
        let space = UnsafeMutablePointer<UInt8>.allocate(capacity: room)
        defer {
            state.deallocate()
            space.deallocate()
        }
        guard compression_stream_init(state, COMPRESSION_STREAM_DECODE, COMPRESSION_ZLIB) == COMPRESSION_STATUS_OK else { return false }
        defer { compression_stream_destroy(state) }
        return packed.withUnsafeBufferPointer { source in
            guard let start = source.baseAddress else { return false }
            state.pointee.src_ptr = start
            state.pointee.src_size = source.count
            while true {
                let left = state.pointee.src_size
                state.pointee.dst_ptr = space
                state.pointee.dst_size = room
                let status = compression_stream_process(state, 0)
                if status == COMPRESSION_STATUS_END { return true }
                guard status == COMPRESSION_STATUS_OK, state.pointee.src_size < left || state.pointee.dst_size < room else { return false }
            }
        }
    }
    private static func examine(_ url: URL, size: Int) -> String? {
        guard let handle = try? FileHandle(forReadingFrom: url) else { return webpDamaged }
        let head = (try? handle.read(upToCount: 30)) ?? Data()
        try? handle.close()
        if let problem = webpProblem(head, length: size) { return problem }
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil),
            CGImageSourceGetType(source) as String? == "org.webmproject.webp"
        else { return webpMislabeled }
        let framed = (0..<CGImageSourceGetCount(source)).contains { index in
            let p = CGImageSourceCopyPropertiesAtIndex(source, index, nil) as? [String: Any]
            return p?[kCGImagePropertyPixelWidth as String] as? Int != nil && p?[kCGImagePropertyPixelHeight as String] as? Int != nil
        }
        return framed ? nil : webpDamaged
    }
    static func load(_ file: URL) throws -> Data {
        let values = try file.resourceValues(forKeys: [.isRegularFileKey, .isSymbolicLinkKey, .fileSizeKey])
        guard values.isRegularFile == true, values.isSymbolicLink != true, let size = values.fileSize,
            size > 0, size <= maxBytes
        else { throw Problem("Choose a regular image file up to 16 MB.") }
        let data = try Data(contentsOf: file)
        guard data.count <= maxBytes else { throw Problem("The image exceeds 16 MB.") }
        return data
    }
    @discardableResult static func validate(_ data: Data, ext: String) throws -> Int {
        guard data.count > 0, data.count <= maxBytes, formats.contains(ext) else {
            throw Problem("Choose SVG, ICO, PNG, ICNS or WebP artwork up to 16 MB.")
        }
        if ext == "webp", let cause = webpProblem(data.prefix(30), length: data.count) {
            throw Problem(cause == webpAnimated ? cause + stillImage : cause)
        }
        if broken(data, ext) { throw Problem(damaged(ext)) }
        if ext == "svg" {
            guard let xml = String(data: data, encoding: .utf8),
                !xml.contains("\0"),
                xml.range(of: #"<!\s*(DOCTYPE|ENTITY)"#, options: [.regularExpression, .caseInsensitive]) == nil
            else { throw Problem("Use a self-contained UTF-8 SVG.") }
            let parser = XMLParser(data: data)
            let checks = StaticSVG()
            parser.delegate = checks
            parser.shouldResolveExternalEntities = false
            guard parser.parse(), checks.valid, checks.sawRoot, let image = NSImage(data: data), image.isValid
            else { throw Problem("The SVG must be a self-contained, static image.") }
            return 4096
        }
        guard let source = CGImageSourceCreateWithData(data as CFData, nil),
            let type = CGImageSourceGetType(source) as String?,
            type == ["png": "public.png", "ico": "com.microsoft.ico", "icns": "com.apple.icns", "webp": "org.webmproject.webp"][ext]
        else { throw Problem("The file contents do not match the image extension.") }
        var maximum = 0
        for index in 0..<CGImageSourceGetCount(source) {
            guard let p = CGImageSourceCopyPropertiesAtIndex(source, index, nil) as? [String: Any],
                let w = p[kCGImagePropertyPixelWidth as String] as? Int,
                let h = p[kCGImagePropertyPixelHeight as String] as? Int
            else { throw Problem("The image could not be decoded.") }
            guard (1...4096).contains(w), (1...4096).contains(h) else {
                throw Problem("Artwork must be at most 4096 pixels per side.")
            }
            maximum = max(maximum, w, h)
        }
        guard maximum > 0,
            CGImageSourceCreateThumbnailAtIndex(
                source, 0,
                [
                    kCGImageSourceCreateThumbnailFromImageAlways: true, kCGImageSourceThumbnailMaxPixelSize: 32,
                ] as CFDictionary) != nil
        else { throw Problem("The image could not be decoded.") }
        return maximum
    }
    /// WebP artwork is kept as PNG, which every part of the app and the other platforms read.
    static func stored(_ data: Data, ext: String) throws -> (String, Data) {
        guard ext == "webp" else { return (ext, data) }
        guard let source = CGImageSourceCreateWithData(data as CFData, nil),
            let image = CGImageSourceCreateImageAtIndex(source, 0, nil)
        else { throw Problem("The image could not be decoded.") }
        guard let bytes = png(image), bytes.count <= maxBytes else {
            throw Problem("The WebP image is too large to keep as a PNG of up to 16 MB.")
        }
        return ("png", bytes)
    }
    static func png(_ image: CGImage) -> Data? {
        let png = NSMutableData()
        guard let output = CGImageDestinationCreateWithData(png, "public.png" as CFString, 1, nil) else { return nil }
        CGImageDestinationAddImage(output, image, nil)
        return CGImageDestinationFinalize(output) && png.length > 0 ? png as Data : nil
    }
    /// A PNG of a picture whose longer side is made this many pixels, or nil for one that has no more: no picture is enlarged.
    static func smaller(_ data: Data, pixels: Int) -> Data? {
        guard let source = CGImageSourceCreateWithData(data as CFData, nil),
            let size = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [String: Any],
            let width = size[kCGImagePropertyPixelWidth as String] as? Int, let height = size[kCGImagePropertyPixelHeight as String] as? Int,
            max(width, height) > pixels,
            let image = CGImageSourceCreateThumbnailAtIndex(
                source, 0,
                [
                    kCGImageSourceCreateThumbnailFromImageAlways: true, kCGImageSourceCreateThumbnailWithTransform: true,
                    kCGImageSourceThumbnailMaxPixelSize: pixels,
                ] as CFDictionary)
        else { return nil }
        return png(image)
    }
    static func dimension(_ url: URL) -> Int {
        if url.pathExtension.lowercased() == "svg" { return 4096 }
        guard let s = CGImageSourceCreateWithURL(url as CFURL, nil) else { return 0 }
        return (0..<CGImageSourceGetCount(s)).compactMap { i -> Int? in
            let p = CGImageSourceCopyPropertiesAtIndex(s, i, nil) as? [String: Any]
            return max(
                p?[kCGImagePropertyPixelWidth as String] as? Int ?? 0,
                p?[kCGImagePropertyPixelHeight as String] as? Int ?? 0)
        }.max() ?? 0
    }
    /// How much of its canvas the longer side of an app icon's shape fills on macOS: 824 of 1024 points, for every icon the
    /// system draws. Artwork made for other systems runs to the edge, and looks larger than the icons around it.
    static let appIconFill: CGFloat = 824.0 / 1024
    /// Artwork far smaller than its canvas is meant to be small. It grows by this much at most.
    static let mostGrowth: CGFloat = 1.25
    /// The box around what shows of an image, the pixels at least half opaque, when it is drawn whole on a square canvas
    /// whose sides are 1, from the bottom left. A soft shadow or glow does not count. Nil when nothing shows.
    static func shape(_ image: NSImage) -> NSRect? {
        let size = 1024
        guard let bitmap = try? drawn(image, size: size, in: whole(image, size)), let pixels = bitmap.bitmapData else { return nil }
        var left = size, right = -1, top = size, bottom = -1
        for y in 0..<size {
            let row = pixels + y * bitmap.bytesPerRow
            guard let first = (0..<size).first(where: { row[$0 * 4 + 3] >= 128 }),
                let last = (0..<size).last(where: { row[$0 * 4 + 3] >= 128 })
            else { continue }
            (left, right) = (min(left, first), max(right, last))
            (top, bottom) = (min(top, y), y)
        }
        guard right >= left else { return nil }
        let unit = CGFloat(size)
        return NSRect(
            x: CGFloat(left) / unit, y: CGFloat(size - 1 - bottom) / unit, width: CGFloat(right - left + 1) / unit,
            height: CGFloat(bottom - top + 1) / unit)
    }
    /// The image as large as a square canvas takes it, in the middle.
    private static func whole(_ image: NSImage, _ size: Int) -> NSRect {
        let side = CGFloat(size), scale = min(side / image.size.width, side / image.size.height)
        let w = image.size.width * scale, h = image.size.height * scale
        return NSRect(x: (side - w) / 2, y: (side - h) / 2, width: w, height: h)
    }
    /// A square PNG of the image, as `square` draws it.
    static func png(_ image: NSImage, pixels: Int, fill: CGFloat? = nil) throws -> Data { try png(square(image, pixels: pixels, fill: fill)) }
    static func png(_ bitmap: NSBitmapImageRep) throws -> Data {
        guard let data = bitmap.representation(using: .png, properties: [:]) else { throw Problem("Could not encode artwork.") }
        return data
    }
    /// The image drawn whole on a square canvas. With `fill`, what shows of it is moved to the middle and sized so that its
    /// longer side fills that share of the canvas.
    static func square(_ image: NSImage, pixels: Int, fill: CGFloat? = nil) throws -> NSBitmapImageRep {
        let size = min(4096, max(16, pixels))
        guard image.size.width > 0, image.size.height > 0 else { throw Problem("Could not render artwork.") }
        var frame = whole(image, size)
        if let fill, let shape = shape(image) {
            let side = CGFloat(size), scale = min(fill / max(shape.width, shape.height), mostGrowth)
            frame = NSRect(
                x: side / 2 + (frame.minX - shape.midX * side) * scale, y: side / 2 + (frame.minY - shape.midY * side) * scale,
                width: frame.width * scale, height: frame.height * scale)
        }
        return try drawn(image, size: size, in: frame)
    }
    /// The resource fork that gives a file, or an app's Icon\r, this picture as its icon, as NSWorkspace.setIcon writes it. For
    /// each icon macOS encodes the picture twice in all of its sizes, one icon at a time, in a tenth of a second. What it makes
    /// of 1024 pixels, as every app icon has, is made here to the byte, once and on any thread. Of others it makes other sizes,
    /// so those are left to it.
    static func iconFork(_ picture: NSBitmapImageRep) throws -> Data {
        if picture.pixelsWide == 1024, let space = CGColorSpace(name: CGColorSpace.sRGB), let image = picture.cgImage?.copy(colorSpace: space),
            let family = iconFamily(image)
        {
            // One resource, 'icns' -16455: a header, the resource, and the map, which begins with the header.
            let head = [256, 260 + family.count, 4 + family.count, 50].reduce(Data()) { $0 + long($1) }
            let map: [UInt8] = [
                0, 0, 0, 0, 0, 0, 0, 0, 0, 28, 0, 50, 0, 0, 0x69, 0x63, 0x6E, 0x73, 0, 0, 0, 10, 0xBF, 0xB9, 0xFF, 0xFF, 0, 0, 0, 0, 0, 0, 0, 0,
            ]
            return [Data(count: 240), long(family.count), family, head, Data(map)].reduce(head) { $0 + $1 }
        }
        let stage = fm.temporaryDirectory.appendingPathComponent("BetterIcon-" + UUID().uuidString)
        defer { try? fm.removeItem(at: stage) }
        guard fm.createFile(atPath: stage.path, contents: nil), let image = NSImage(data: try png(picture)), setFinderIcon(image, stage.path),
            let fork = try attribute(resourceFork, stage)
        else { throw Problem("macOS could not prepare this custom icon.") }
        return fork
    }
    private static func long(_ value: Int) -> Data { Data([24, 16, 8, 0].map { UInt8(value >> $0 & 255) }) }
    /// In the order macOS has them in: it does not find the largest one at the end.
    private static func iconFamily(_ image: CGImage) -> Data? {
        var family = Data()
        for (kind, size) in [("ic04", 16), ("ic09", 512), ("ic05", 32), ("ic08", 256), ("ic10", 1024), ("ic07", 128)] {
            var part = size == image.width ? png(image) : nil
            if size != image.width, let canvas = CGContext(
                data: nil, width: size, height: size, bitsPerComponent: 8, bytesPerRow: size * 4, space: CGColorSpaceCreateDeviceRGB(),
                bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
            {
                canvas.interpolationQuality = .high
                canvas.draw(image, in: CGRect(x: 0, y: 0, width: size, height: size))
                part = size > 32 ? canvas.makeImage().flatMap { png($0) } : packed(canvas)
            }
            guard let part else { return nil }
            family += Data(kind.utf8) + long(part.count + 8) + part
        }
        return Data("icns".utf8) + long(family.count + 8) + family
    }
    /// The two smallest sizes: alpha, red, green and blue after each other, each with its runs of equal bytes packed.
    private static func packed(_ canvas: CGContext) -> Data? {
        guard let start = canvas.data?.assumingMemoryBound(to: UInt8.self) else { return nil }
        var out = Data("ARGB".utf8)
        for channel in [3, 0, 1, 2] {
            let bytes = (0..<canvas.width * canvas.height).map { at -> UInt8 in
                let value = Int(start[at * 4 + channel]), alpha = Int(start[at * 4 + 3])
                return channel == 3 || alpha == 0 ? UInt8(value) : UInt8(min(255, (value * 255 + alpha / 2) / alpha))
            }
            var at = 0, plain = 0
            /// What did not repeat, up to 128 bytes at a time.
            func flush() {
                while plain < at {
                    let count = min(128, at - plain)
                    out.append(UInt8(count - 1))
                    out.append(contentsOf: bytes[plain..<plain + count])
                    plain += count
                }
            }
            while at < bytes.count {
                let run = min(130, bytes[at...].prefix { $0 == bytes[at] }.count)
                if run >= 3 {
                    flush()
                    out.append(UInt8(run + 125))
                    out.append(bytes[at])
                    plain = at + run
                }
                at += run
            }
            flush()
        }
        return out
    }
    private static func drawn(_ image: NSImage, size: Int, in frame: NSRect) throws -> NSBitmapImageRep {
        guard image.size.width > 0, image.size.height > 0,
            let bitmap = NSBitmapImageRep(
                bitmapDataPlanes: nil, pixelsWide: size, pixelsHigh: size, bitsPerSample: 8,
                samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0,
                bitsPerPixel: 0),
            let ctx = NSGraphicsContext(bitmapImageRep: bitmap)
        else { throw Problem("Could not render artwork.") }
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = ctx
        NSColor.clear.setFill()
        NSRect(x: 0, y: 0, width: size, height: size).fill(using: .copy)
        ctx.imageInterpolation = .high
        image.draw(in: frame, from: .zero, operation: .sourceOver, fraction: 1)
        NSGraphicsContext.restoreGraphicsState()
        return bitmap
    }
}

private final class StaticSVG: NSObject, XMLParserDelegate {
    var valid = true, sawRoot = false
    private var style: String?
    private let externalCSS = try! NSRegularExpression(
        pattern: #"url\s*\(\s*['"]?\s*(?!\s*#)[^)]*\)"#, options: .caseInsensitive)
    private func safeCSS(_ text: String) -> Bool {
        let clean = text.replacingOccurrences(of: #"/\*[\s\S]*?\*/"#, with: "", options: .regularExpression)
        if clean.contains("\\") || clean.contains("@") { return false }
        // Remove local fragment references first, then any remaining url() is external.
        let localRemoved = clean.replacingOccurrences(
            of: #"(?i)url\s*\(\s*['"]?#[\w:.-]+['"]?\s*\)"#, with: "", options: .regularExpression)
        return externalCSS.firstMatch(
            in: localRemoved, range: NSRange(localRemoved.startIndex..., in: localRemoved)) == nil
    }
    func parser(
        _ parser: XMLParser, didStartElement elementName: String, namespaceURI: String?, qualifiedName: String?,
        attributes: [String: String]
    ) {
        let tag = elementName.lowercased().components(separatedBy: ":").last ?? ""
        if !sawRoot {
            valid = tag == "svg"
            sawRoot = true
        }
        if [
            "script", "foreignobject", "iframe", "object", "embed", "audio", "video", "animate",
            "animatetransform", "animatemotion", "set",
        ].contains(tag) {
            valid = false
        }
        if tag == "style" { style = "" }
        for (key, value) in attributes {
            let attr = key.lowercased()
            let v = value.trimmingCharacters(in: .whitespacesAndNewlines)
            if attr.hasPrefix("on") || attr == "xml:base" { valid = false }
            if attr == "href" || attr.hasSuffix(":href") || attr == "src" {
                if !v.hasPrefix("#")
                    && !(tag == "image"
                        && ["data:image/png;base64,", "data:image/jpeg;base64,"].contains(where: {
                            v.lowercased().hasPrefix($0)
                        }))
                {
                    valid = false
                }
            } else if !safeCSS(value) {
                valid = false
            }
        }
        if !valid { parser.abortParsing() }
    }
    func parser(_ parser: XMLParser, foundCharacters string: String) { if style != nil { style?.append(string) } }
    func parser(_ parser: XMLParser, foundCDATA data: Data) {
        if style != nil { style?.append(String(decoding: data, as: UTF8.self)) }
    }
    func parser(
        _ parser: XMLParser, didEndElement elementName: String, namespaceURI: String?, qualifiedName: String?
    ) {
        if elementName.lowercased() == "style", let text = style {
            if !safeCSS(text) {
                valid = false
                parser.abortParsing()
            }
            style = nil
        }
    }
    func parser(_ parser: XMLParser, foundProcessingInstructionWithTarget target: String, data: String?) {
        valid = false
        parser.abortParsing()
    }
}
