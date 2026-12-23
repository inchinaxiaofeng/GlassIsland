import AppKit
import ApplicationServices
import SQLite3

/// Follow only the application's own sidebar links, never a constructed chat URL.
enum Antigravity {
    enum Failure: String, Error {
        case unavailable = "无法连接 Antigravity，请检查安装或登录"
        case missing = "侧栏未找到会话，请展开项目或显示更多后重试"
        case terminal = "命令行会话，请右键复制恢复命令"
        case unconfirmed = "未能确认会话切换，已保留未读状态"
    }

    struct Destination: Equatable {
        let id: UUID
        let terminal: Bool
    }

    static var databaseURL: URL {
        #if TEST
        let home = URL(fileURLWithPath:ProcessInfo.processInfo.environment["HOME"]!)
        #else
        let home = FileManager.default.homeDirectoryForCurrentUser
        #endif
        return home.appendingPathComponent(".gemini/antigravity/conversation_summaries.db")
    }

    // Reuse one read-only handle and statement across a HUD snapshot. A click
    // gets a fresh handle, so it can detect a changed parent or CLI source.
    final class Index {
        private var db: OpaquePointer?
        private var stmt: OpaquePointer?

        init(database: URL = databaseURL) {
            let flags = SQLITE_OPEN_READONLY | SQLITE_OPEN_URI
            // When the writer closes, its WAL and shared-memory sidecars disappear.
            // Read a short-lived snapshot in that case without creating sidecars.
            let wal = database.path + "-wal"
            let path = FileManager.default.fileExists(atPath:wal)
                ? database.path : database.absoluteString + "?mode=ro&immutable=1"
            guard sqlite3_open_v2(path, &db, flags, nil) == SQLITE_OK else { return }
            // Older indexes have no source column but can still resolve parents.
            let query = " FROM conversation_summaries WHERE conversation_id = ?"
            guard sqlite3_prepare_v2(db, "SELECT parent_conversation_id, source" + query, -1, &stmt, nil) == SQLITE_OK ||
                  sqlite3_prepare_v2(db, "SELECT parent_conversation_id" + query, -1, &stmt, nil) == SQLITE_OK
            else { return }
        }

        deinit {
            sqlite3_finalize(stmt)
            sqlite3_close(db)
        }

        func destination(_ id: UUID, isCLI: Bool = false) -> Destination {
            let fallback = Destination(id:id,terminal:isCLI)
            guard let stmt else { return fallback }
            defer { sqlite3_reset(stmt) }
            var visited: Set<UUID> = [id]
            var current = id
            for _ in 0..<16 {
                sqlite3_reset(stmt)
                sqlite3_bind_text(stmt, 1, current.uuidString.lowercased(), -1, unsafeBitCast(-1, to: sqlite3_destructor_type.self))
                let result = sqlite3_step(stmt)
                guard result == SQLITE_ROW else {
                    // A child may point to a parent not yet present in an older index.
                    guard result == SQLITE_DONE && !isCLI else { return fallback }
                    return Destination(id:current,terminal:false)
                }
                guard let raw = sqlite3_column_text(stmt, 0), let parent = UUID(uuidString:String(cString:raw)) else {
                    let cli = sqlite3_column_count(stmt) > 1 &&
                        sqlite3_column_text(stmt,1).map { String(cString:$0) } == "CORTEX_TRAJECTORY_SOURCE_CLI"
                    // The child’s CLI flag cannot veto a resolved desktop parent.
                    return Destination(id:current,terminal:cli || (current == id && isCLI))
                }
                guard visited.insert(parent).inserted else { return fallback }
                current = parent
            }
            return fallback
        }
    }

    static func conversation(_ url: URL, on page: URL) -> UUID? {
        guard page.scheme == "http", page.host == "127.0.0.1", page.port != nil,
              url.scheme == page.scheme, url.host == page.host, url.port == page.port,
              url.user == nil, url.password == nil else { return nil }
        let parts = url.pathComponents
        guard parts.count == 3, parts[1] == "c" else { return nil }
        return UUID(uuidString:parts[2])
    }

    private static func attribute(_ node: AXUIElement, _ name: String) -> AnyObject? {
        // AX timeouts apply only to the exact element, not its descendants.
        AXUIElementSetMessagingTimeout(node,0.3)
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(node, name as CFString, &value) == .success else { return nil }
        return value
    }
    private static func children(_ node: AXUIElement) -> [AXUIElement] {
        attribute(node,"AXChildren") as? [AXUIElement] ?? []
    }
    private static func address(_ node: AXUIElement) -> URL? {
        let value = attribute(node,"AXURL")
        return (value as? URL) ?? (value as? String).flatMap(URL.init(string:))
    }
    // One budget covers all windows and all virtualized pages for this click.
    // In-flight synchronous AX calls can finish after the deadline.
    final class Scan {
        private let deadline: ContinuousClock.Instant
        private var remaining: Int

        init(nodes: Int = 2400, duration: Duration = .seconds(4)) {
            remaining = nodes
            deadline = .now + duration
        }
        func check() throws {
            try Task.checkCancellation()
            guard ContinuousClock.now < deadline else { throw Failure.unconfirmed }
        }
        func visit() throws {
            try check()
            guard remaining > 0 else { throw Failure.unconfirmed }
            remaining -= 1
        }
    }

    // Electron has a data: shell and a separate loopback hub. Ignore the
    // shell and never descend into a web page nested inside the hub.
    private static func hub(_ node: AXUIElement, scan: Scan, depth: Int = 14) throws -> (AXUIElement, URL)? {
        try scan.visit()
        guard depth > 0, let role = attribute(node,"AXRole") as? String else { return nil }
        if role == "AXWebArea" {
            guard let page = address(node), page.scheme == "http", page.host == "127.0.0.1",
                  page.port != nil, page.user == nil, page.password == nil else { return nil }
            return (node,page)
        }
        guard ["AXWindow","AXGroup","AXScrollArea","AXSplitGroup"].contains(role) else { return nil }
        for child in children(node).prefix(12) {
            if let result = try hub(child,scan:scan,depth:depth-1) { return result }
        }
        return nil
    }

    // Electron virtualizes the sidebar. Re-read the links after each scroll
    // instead of holding on to stale AX elements or searching the chat body.
    struct SidebarSearch {
        private var down = Set<UUID>()
        private var up = Set<UUID>()
        private var forward = true
        private var initialConversation: UUID?
        private var began = false
        private var retriedEmptyPane = false

        mutating func retryEmptyPane() throws {
            guard !retriedEmptyPane else { throw Failure.missing }
            retriedEmptyPane = true
        }

        mutating func checkPage(_ current: UUID?) throws {
            if began, initialConversation != current { throw Failure.unconfirmed }
            began = true
            initialConversation = current
        }

        mutating func next(first: UUID, last: UUID) -> UUID? {
            guard first != last else { return nil }
            if forward && down.count < 3 && down.insert(last).inserted { return last }
            forward = false
            return up.count < 5 && up.insert(first).inserted ? first : nil
        }
    }

    private static func sidebar(_ node: AXUIElement, scan: Scan, depth: Int = 12) throws -> AXUIElement? {
        try scan.visit()
        guard depth > 0, let role = attribute(node,"AXRole") as? String,
              ["AXGroup","AXList","AXScrollArea","AXLandmarkNavigation"].contains(role) else { return nil }
        if role == "AXLandmarkNavigation" || ["AXTitle","AXDescription"].contains(where: {
            ["Sidebar","侧边栏","側邊欄"].contains(attribute(node,$0) as? String ?? "")
        }) { return node }
        for child in children(node).prefix(12) {
            if let result = try sidebar(child,scan:scan,depth:depth-1) { return result }
        }
        return nil
    }

    private struct Links {
        var first: (UUID,AXUIElement)?
        var last: (UUID,AXUIElement)?

        mutating func find(_ wanted: UUID, in node: AXUIElement, page: URL, scan: Scan, depth: Int = 26) throws -> AXUIElement? {
            try scan.visit()
            let role = attribute(node,"AXRole") as? String
            if role == "AXLink", let url = address(node), let id = conversation(url,on:page) {
                if id == wanted { return node }
                if first == nil { first = (id,node) }
                last = (id,node)
            }
            guard depth > 0, ["AXGroup","AXList","AXScrollArea","AXLandmarkNavigation"].contains(role ?? "") else { return nil }
            for item in children(node) {
                if let hit = try find(wanted,in:item,page:page,scan:scan,depth:depth-1) { return hit }
            }
            return nil
        }
    }

    // Bind one click to one window. Finding a matching URL in a background
    // window only authorizes a raise, never a read acknowledgement.
    struct Navigation<Window: Equatable> {
        enum Action: Equatable {
            case wait, raise(Window), search, confirmed
        }
        let target: UUID
        private var selected: Window?
        private var raising = false
        private var origin: URL?
        private var wasFrontmost = false
        var started: Bool { selected != nil }
        var pressed = false

        init(target: UUID) { self.target = target }

        mutating func step(frontmost: Bool, focused: Window?, page: URL?,
                           alreadyOpen: Window?) throws -> Action {
            guard frontmost else {
                if wasFrontmost { throw Failure.unconfirmed }
                return .wait
            }
            wasFrontmost = true
            guard let focused else { return .wait }
            if let selected, selected != focused {
                if raising { return .wait }
                throw Failure.unconfirmed
            }
            guard let page else { return .wait }
            if conversation(page,on:origin ?? page) == target { return .confirmed }
            if raising || pressed { return .wait }
            if selected == nil {
                if let alreadyOpen, alreadyOpen != focused {
                    selected = alreadyOpen
                    raising = true
                    return .raise(alreadyOpen)
                }
                selected = focused
                origin = page
            }
            guard page.port == origin?.port else { throw Failure.unconfirmed }
            return .search
        }
    }

    private static func focusedWindow(_ app: AXUIElement) -> AXUIElement? {
        guard let value = attribute(app,kAXFocusedWindowAttribute),
              CFGetTypeID(value) == AXUIElementGetTypeID() else { return nil }
        return (value as! AXUIElement)
    }

    private static func isFocused(_ window: AXUIElement, in app: AXUIElement) -> Bool {
        attribute(app,kAXFrontmostAttribute) as? Bool == true &&
        focusedWindow(app) == window && attribute(window,kAXMinimizedAttribute) as? Bool != true
    }

    @concurrent static func select(pid: pid_t, target: UUID) async throws {
        let app = AXUIElementCreateApplication(pid)
        let scan = Scan()
        AXUIElementSetMessagingTimeout(app,0.3)
        // Electron lazily creates its accessibility tree.
        AXUIElementSetAttributeValue(app,"AXManualAccessibility" as CFString,kCFBooleanTrue)
        var navigation = Navigation<AXUIElement>(target:target)
        var search = SidebarSearch()
        while true {
            try scan.check()
            let frontmost = attribute(app,kAXFrontmostAttribute) as? Bool == true
            let window = frontmost ? focusedWindow(app) : nil
            let current = try window.flatMap { try hub($0,scan:scan) }
            var other: AXUIElement?
            if !navigation.started, let (_,page) = current, conversation(page,on:page) != target {
                let windows = attribute(app,kAXWindowsAttribute) as? [AXUIElement] ?? []
                other = try windows.first {
                    try scan.check()
                    guard $0 != window, attribute($0,kAXMinimizedAttribute) as? Bool != true,
                          let (_,url) = try hub($0,scan:scan) else { return false }
                    return conversation(url,on:url) == target
                }
            }
            try scan.check()
            let action = try navigation.step(frontmost:frontmost,focused:window,page:current?.1,alreadyOpen:other)
            var scrolled = false
            switch action {
            case .wait: break
            case .confirmed:
                guard let window, isFocused(window,in:app),
                      let (_,url) = try hub(window,scan:scan), let page = current?.1,
                      conversation(url,on:page) == target, isFocused(window,in:app) else {
                    throw Failure.unconfirmed
                }
                try scan.check()
                return
            case .raise(let other):
                guard let window, isFocused(window,in:app) else { throw Failure.unconfirmed }
                try scan.check()
                guard AXUIElementPerformAction(other,kAXRaiseAction as CFString) == .success else {
                    throw Failure.unconfirmed
                }
            case .search:
                guard let window, let (web,page) = current else { throw Failure.unconfirmed }
                try search.checkPage(conversation(page,on:page))
                if let root = children(web).first, let pane = children(root).first {
                    let sidebarRoot = try sidebar(pane,scan:scan)
                    var links = Links()
                    // Older builds have an unlabelled pane. Only scroll an
                    // identified sidebar and recheck focus after traversing it.
                    let link = try links.find(target,in:sidebarRoot ?? pane,page:page,scan:scan)
                    guard isFocused(window,in:app), let fresh = address(web), fresh.port == page.port else {
                        throw Failure.unconfirmed
                    }
                    try search.checkPage(conversation(fresh,on:page))
                    try scan.check()
                    if let link {
                        guard AXUIElementPerformAction(link,kAXPressAction as CFString) == .success else {
                            throw Failure.unconfirmed
                        }
                        navigation.pressed = true
                    } else if let first = links.first, let last = links.last {
                        guard sidebarRoot != nil,
                              let edge = search.next(first:first.0,last:last.0) else { throw Failure.missing }
                        let anchor = edge == last.0 ? last.1 : first.1
                        guard AXUIElementPerformAction(anchor,"AXScrollToVisible" as CFString) == .success
                        else { throw Failure.missing }
                        scrolled = true
                    }
                }
                // Allow one retry for a still-loading tree, never for exhausted edges.
                if !navigation.pressed && !scrolled {
                    try search.retryEmptyPane()
                }
            }
            try await Task.sleep(for:.milliseconds(scrolled ? 240 : 150))
        }
    }

    static let bundleID = "com.google.antigravity"

    @MainActor static func launchStandalone() async throws -> pid_t {
        let desktop = NSWorkspace.shared
        // Reopening an already active Electron app can move focus to its
        // first window while the panel is releasing the keyboard.
        if let front = desktop.frontmostApplication, front.bundleIdentifier == bundleID {
            return front.processIdentifier
        }
        let standard = URL(fileURLWithPath:"/Applications/Antigravity.app",isDirectory:true)
        let installed = Bundle(url:standard)?.bundleIdentifier == bundleID
            ? standard : desktop.urlForApplication(withBundleIdentifier:bundleID)
        guard let installed, Bundle(url:installed)?.bundleIdentifier == bundleID else {
            throw Failure.unavailable
        }
        let configuration = NSWorkspace.OpenConfiguration()
        configuration.activates = true
        let client = try await desktop.openApplication(at:installed,configuration:configuration)
        guard client.bundleIdentifier == bundleID else { throw Failure.unavailable }
        return client.processIdentifier
    }

    // Activation succeeds independently of optional sidebar navigation.
    // A nil result means the visible conversation could not be verified.
    @MainActor static func selectIfAllowed(_ id: UUID, pid: pid_t,
                                          trusted: @MainActor () -> Bool = { AXIsProcessTrusted() }) async throws -> UUID? {
        guard trusted() else { return nil }
        try await select(pid:pid,target:id)
        return id
    }
}
