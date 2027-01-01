import Foundation

/// Run this on the main thread, also while a question of the app's or a quit that waits is open there: the main queue can stand still then.
func onMain(_ work: @escaping () -> Void) {
    RunLoop.main.perform(inModes: [.common], block: work)
    CFRunLoopWakeUp(CFRunLoopGetMain())
}
private final class Held<T> { var value: T? }
/// What `look` finds, or nil when that takes longer than this, as on a disk that does not answer. Its thread is then left
/// alone.
func within<T>(_ seconds: TimeInterval, _ look: @escaping () -> T) -> T? {
    let found = Held<T>(), done = DispatchSemaphore(value: 0)
    let thread = Thread {
        found.value = autoreleasepool { look() }
        done.signal()
    }
    thread.name = "BetterIcon looks at a disk"
    thread.qualityOfService = .userInitiated
    thread.start()
    return done.wait(timeout: .now() + seconds) == .success ? found.value : nil
}

/// Looks for the installed apps, in each place on a thread of its own.
///
/// Opening a folder can take forever: macOS asks the user whether BetterIcon can open the Desktop, or a disk does not
/// answer. Such a place holds up nothing but itself. The other places' apps show meanwhile, the window names the place and
/// lets the user leave it out, and what changes icons goes on without it.
///
/// A thread that waits in macOS cannot be stopped. A place that is left out keeps its thread, whose answer then counts for
/// nothing, and no second thread goes into a place while one is in it.
///
/// `start`, `skip` and `retry` belong to the main thread, and so do the callbacks. `answer` waits, so it does not.
final class AppSearch {
    typealias Place = AppCatalog.Place
    typealias Found = AppCatalog.Found
    /// Looks into one place. It asks at each item it comes to whether to go on.
    typealias Read = (Place, () -> Bool) -> Found
    /// How the search goes, as the window tells it.
    struct Progress: Equatable {
        /// An answer is still waited for.
        var on = false
        /// The places that keep it waiting, and those left out until the user has them read again.
        var slow = [Place](), skipped = [Place]()
    }
    /// What the places hold, as far as they have answered.
    struct Result {
        let apps: [AppEntry]
        /// Every app bundle in the apps folders, one of BetterIcon's apps or not.
        let bundles: [URL]
        /// Whether the search has ended, and whether only slow places keep it going.
        let over: Bool, settled: Bool
        /// The places whose apps are missing, slow and skipped ones among them.
        let missing: [Place]
    }
    /// The apps for what changes their icons.
    struct Answer {
        let apps: [AppEntry]
        /// Every app bundle in the apps folders once, one of BetterIcon's apps or not.
        let bundles: [URL]
        /// The places these are from, and those that did not answer.
        let places: [Place], left: [Place]
    }
    /// How long a place may come to nothing new before it counts as slow, and how long the others' apps wait for it.
    static var slowAfter: TimeInterval = 2, showAfter: TimeInterval = 0.7
    /// And how long an Apply or Restore waits for it. The checks shorten it.
    static var giveUpAfter: TimeInterval = 10

    /// There is something to show: once when every place has answered, or else a moment after the start and with each place
    /// that answers late. `first` is the first time in this search.
    var found: ((_ first: Bool) -> Void)?
    /// What the window says of the search has changed.
    var told: ((Progress) -> Void)?
    /// Looks into one place. The checks replace it to hold a place up.
    var readPlace: Read {
        get {
            condition.lock()
            defer { condition.unlock() }
            return reader
        }
        set {
            condition.lock()
            reader = newValue
            condition.unlock()
        }
    }

    private struct Slot {
        var place: Place
        /// What the place held when it last answered, and as which place. Nil until then, and while it is slow or skipped.
        var found: Found?, answered: Place?
        /// The look whose answer counts, and the look the thread in the place is at. They differ once the place was skipped.
        var token = 0, inside = 0
        /// A thread is in the place, for good perhaps.
        var busy = false
        /// An answer is still waited for.
        var wanted = false
        var slow = false, skipped = false
        /// Look once more when the thread comes back.
        var again = false
        /// When the thread last came to an item.
        var moved = Date()
        /// How often the place has answered.
        var answers = 0
    }
    /// Guards everything up to `changes`, and wakes what waits in `answer`.
    private let condition = NSCondition()
    private var reader: Read
    private var slots = [String: Slot]()
    /// The places of the search, in the order their answers are merged.
    private var order = [String]()
    /// Grows with each change of what the places hold.
    private var changes = 0

    // The main thread's own.
    private var timer: Timer?
    /// When this search began, whether nothing of it has been shown yet, and what was shown and told last.
    private var began = Date(), fresh = false
    private var shown = (changes: 0, over: true, settled: true), last = Progress()

    init(_ read: @escaping Read) { reader = read }

    /// Look into these places, which are the search's from now on. A place that a thread is in answers with what that thread
    /// finds; with `again` it is looked into once more after that, because what counts as an app may have changed meanwhile.
    /// `asked`: the user wants to know, so the places they skipped are looked into too. `quiet`: nobody waits for this.
    func start(_ places: [Place], again: Bool = false, asked: Bool = false, quiet: Bool = false) {
        condition.lock()
        let going = order.contains { waits($0) }
        for id in Array(slots.keys) where !places.contains(where: { $0.id == id }) { drop(id) }
        order = places.map(\.id)
        for place in places {
            if asked { slots[place.id]?.skipped = false }
            want(place, again: again, quiet: quiet)
        }
        condition.broadcast()
        condition.unlock()
        if !going { begin() }
        look()
    }
    /// Go on without a place, until the user has it read again or BetterIcon starts again.
    func skip(_ id: String) {
        condition.lock()
        if var slot = slots[id], !slot.skipped {
            slot.token += 1
            slot.skipped = true
            slot.wanted = false
            slot.again = false
            slot.slow = false
            if slot.found != nil { changes += 1 }
            slot.found = nil
            slots[id] = slot
        }
        condition.broadcast()
        condition.unlock()
        look()
    }
    /// Look into a place again that was skipped.
    func retry(_ id: String) {
        condition.lock()
        let going = order.contains { waits($0) }
        if let slot = slots[id], slot.skipped {
            slots[id]?.skipped = false
            want(slot.place, again: false, quiet: false)
        }
        condition.unlock()
        if !going { begin() }
        look()
    }
    /// How the search goes now.
    var progress: Progress {
        condition.lock()
        defer { condition.unlock() }
        let listed = order.compactMap { slots[$0] }
        return Progress(
            on: listed.contains(where: \.wanted), slow: listed.filter { $0.wanted && $0.slow }.map(\.place),
            skipped: listed.filter(\.skipped).map(\.place))
    }
    var result: Result {
        condition.lock()
        defer { condition.unlock() }
        let listed = order.compactMap { slots[$0] }
        return Result(
            apps: AppCatalog.merge(listed.compactMap(\.found)), bundles: listed.compactMap(\.found).flatMap(\.bundles), over: !listed.contains(where: \.wanted),
            settled: !order.contains { waits($0) }, missing: listed.filter { $0.found == nil }.map(\.place))
    }
    /// The apps in the places no thread is in: a look at one of these waits for nothing.
    var reachable: [AppEntry] {
        condition.lock()
        defer { condition.unlock() }
        return AppCatalog.merge(order.compactMap { slots[$0] }.filter { !$0.busy }.compactMap(\.found))
    }
    /// The apps in these places as they are now, for what changes their icons. A place that comes to nothing new for a while
    /// (`giveUpAfter`) is left out, as is one the user skips: BetterIcon cannot quit while anything waits here.
    func answer(_ places: [Place]) -> Answer {
        condition.lock()
        defer { condition.unlock() }
        let going = order.contains { waits($0) }
        var before = [String: Int]()
        for place in places {
            before[place.id] = slots[place.id]?.answers ?? 0
            want(place, again: false, quiet: false)
        }
        DispatchQueue.main.async { [weak self] in
            if !going { self?.begin() }
            self?.look()
        }
        while true {
            let now = Date()
            var next: Date?
            for place in places {
                guard let slot = slots[place.id], slot.wanted || slot.answers != before[place.id] else { continue }
                if slot.answers != before[place.id] {
                    // Another search may have asked for other apps of the Dock meanwhile. The review and the change that follows
                    // it are about the same ones.
                    guard slot.answered != place else { continue }
                    before[place.id] = slot.answers
                    want(place, again: false, quiet: false)
                }
                let end = (slots[place.id]?.moved ?? now).addingTimeInterval(Self.giveUpAfter)
                if end > now { next = min(next ?? end, end) }
            }
            guard let next else { break }
            condition.wait(until: next)
        }
        let answered = places.filter { slots[$0.id]?.answers != before[$0.id] && slots[$0.id]?.found != nil }
        let found = answered.compactMap { slots[$0.id]?.found }
        var seen = Set<String>()
        return Answer(
            apps: AppCatalog.merge(found), bundles: found.flatMap(\.bundles).filter { seen.insert($0.path).inserted },
            places: answered, left: places.filter { !answered.contains($0) })
    }

    // Under the condition's lock.
    /// Whether a place is waited for that still comes to new items, or was only just asked.
    private func waits(_ id: String) -> Bool { slots[id].map { $0.wanted && !$0.slow } == true }
    private func want(_ place: Place, again: Bool, quiet: Bool) {
        var slot = slots[place.id] ?? Slot(place: place)
        let other = slot.place != place
        slot.place = place
        slot.wanted = !slot.skipped
        if slot.wanted, slot.busy, again || other || slot.inside != slot.token { slot.again = true }
        slots[place.id] = slot
        if slot.wanted, !slot.busy { enter(place.id, quiet: quiet) }
    }
    private func enter(_ id: String, quiet: Bool) {
        guard var slot = slots[id] else { return }
        slot.token += 1
        slot.inside = slot.token
        slot.busy = true
        slot.slow = false
        slot.again = false
        slot.moved = Date()
        slots[id] = slot
        let place = slot.place, token = slot.token, read = reader
        let thread = Thread { [self] in
            autoreleasepool { ended(place, token, read(place) { self.goes(place.id, token) }) }
        }
        thread.name = "BetterIcon looks for apps in " + place.name
        thread.qualityOfService = quiet ? .utility : .userInitiated
        thread.start()
    }
    /// A place that is none of the search's any more.
    private func drop(_ id: String) {
        guard let slot = slots[id] else { return }
        if slot.found != nil { changes += 1 }
        slots[id] = slot.busy
            ? Slot(place: slot.place, token: slot.token + 1, inside: slot.inside, busy: true, answers: slot.answers) : nil
    }

    // On the threads in the places.
    /// A thread came to its next item. Whether it goes on: not once its answer counts for nothing.
    private func goes(_ id: String, _ token: Int) -> Bool {
        condition.lock()
        defer { condition.unlock() }
        guard slots[id]?.token == token else { return false }
        slots[id]?.moved = Date()
        return true
    }
    private func ended(_ place: Place, _ token: Int, _ found: Found) {
        condition.lock()
        if var slot = slots[place.id] {
            slot.busy = false
            if slot.token == token {
                slot.found = found
                slot.answered = place
                slot.slow = false
                changes += 1
                if !slot.again {
                    slot.wanted = false
                    slot.answers += 1
                }
            }
            slots[place.id] = slot
            if slot.wanted { enter(place.id, quiet: false) }
        }
        condition.broadcast()
        condition.unlock()
        DispatchQueue.main.async { [weak self] in self?.look() }
    }

    // On the main thread.
    private func begin() {
        began = Date()
        fresh = true
    }
    /// See how the places get on, and show and tell what is new.
    func look() {
        condition.lock()
        let now = Date()
        for id in order {
            guard var slot = slots[id], slot.wanted, slot.busy, !slot.slow, now.timeIntervalSince(slot.moved) >= Self.slowAfter
            else { continue }
            slot.slow = true
            // What it held before is not shown on: drawing those apps would wait for the same disk, on the main thread.
            if slot.found != nil { changes += 1 }
            slot.found = nil
            slots[id] = slot
        }
        let listed = order.compactMap { slots[$0] }
        let state = (changes: changes, over: !listed.contains(where: \.wanted), settled: !order.contains { waits($0) })
        // For the same reason the apps of a place that is looked into again are drawn anew only after that look.
        let held = listed.contains { $0.wanted && !$0.slow && $0.found != nil }
        condition.unlock()
        let news = state.settled ? state != shown
            : !held && state.changes != shown.changes && now.timeIntervalSince(began) >= Self.showAfter
        if news || fresh && (state.settled || !held && now.timeIntervalSince(began) >= Self.showAfter) {
            let first = fresh
            fresh = false
            shown = state
            found?(first)
        }
        let progress = self.progress
        if progress != last {
            last = progress
            told?(progress)
        }
        // Asked anew: what was called may have begun another search.
        condition.lock()
        let settled = !order.contains { waits($0) }
        condition.unlock()
        if settled {
            timer?.invalidate()
            timer = nil
        } else if timer == nil {
            let timer = Timer(timeInterval: 0.1, repeats: true) { [weak self] timer in
                if let self { self.look() } else { timer.invalidate() }
            }
            self.timer = timer
            RunLoop.main.add(timer, forMode: .common)
        }
    }
}
