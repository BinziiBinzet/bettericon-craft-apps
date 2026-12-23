import AppKit

/// The apps an alert asks about, each with a check box. All are checked at first, or as many as there is room for.
final class AppChecklist: NSObject {
    struct Row {
        let name: String
        /// Where the app is, when its name alone does not say which one it is.
        var place: String? = nil
    }
    let view = NSScrollView()
    private(set) var boxes = [NSButton]()
    private let rows: [Row], most: Int
    /// Told of each change.
    var changed: () -> Void = {}
    /// The rows that are checked, by their number.
    var checked: [Int] { boxes.indices.filter { boxes[$0].state == .on } }

    /// `most`: how many can be checked at once.
    init(_ rows: [Row], most: Int = .max) {
        self.rows = rows
        self.most = most
        super.init()
        let line: CGFloat = 24, width: CGFloat = 420
        let content = TopDown(frame: NSRect(x: 0, y: 0, width: width - 2, height: line * CGFloat(rows.count) + 8))
        content.autoresizingMask = [.width]
        for (index, row) in rows.enumerated() {
            let box = NSButton(checkboxWithTitle: row.name, target: self, action: #selector(toggled))
            box.toolTip = row.name + (row.place.map { "\n" + $0 } ?? "")
            box.lineBreakMode = .byTruncatingTail
            box.state = index < most ? .on : .off
            box.frame = NSRect(x: 8, y: 4 + line * CGFloat(index), width: width - 18, height: line)
            box.autoresizingMask = [.width]
            content.addSubview(box)
            boxes.append(box)
        }
        // Half a row at the end shows that there are more.
        view.frame = NSRect(x: 0, y: 0, width: width, height: min(content.frame.height, line * 9.5 + 4) + 2)
        view.borderType = .bezelBorder
        view.hasVerticalScroller = true
        view.autohidesScrollers = true
        view.documentView = content
        limit()
    }
    /// With as many checked as there is room for, the others wait until one of those is unchecked.
    private func limit() {
        let full = checked.count >= most
        for (box, row) in zip(boxes, rows) {
            box.isEnabled = box.state == .on || !full
            guard let place = row.place else { continue }
            // The place in small print, beside the name.
            let title = NSMutableAttributedString(string: row.name + "  ", attributes: [
                .font: NSFont.systemFont(ofSize: NSFont.systemFontSize), .foregroundColor: box.isEnabled ? NSColor.labelColor : .disabledControlTextColor,
            ])
            let font = NSFont.systemFont(ofSize: NSFont.smallSystemFontSize), mark: CGFloat = 26
            title.append(NSAttributedString(string: Self.fitted(place, box.frame.width - mark - title.size().width, font), attributes: [
                .font: font, .foregroundColor: box.isEnabled ? NSColor.secondaryLabelColor : .disabledControlTextColor,
            ]))
            box.attributedTitle = title
        }
    }
    /// A path as wide as this. A longer one keeps its last folders, which tell two of them apart.
    static func fitted(_ path: String, _ width: CGFloat, _ font: NSFont) -> String {
        var parts = path.components(separatedBy: "/"), text = path
        while parts.count > 2, (text as NSString).size(withAttributes: [.font: font]).width > width {
            parts.remove(at: 1)
            text = parts[0] + "/…/" + parts.dropFirst().joined(separator: "/")
        }
        return text
    }
    @objc private func toggled() {
        limit()
        changed()
    }
}
final class TopDown: NSView { override var isFlipped: Bool { true } }
